import fs from "node:fs";
import path from "node:path";
import {
  PmxBone,
  PmxDisplayFrame,
  PmxFace,
  PmxJoint,
  PmxMaterial,
  PmxModel,
  PmxMorph,
  PmxRigidBody,
  PmxSoftBody,
  PmxVertex,
  Vec3,
  parsePmxFile,
} from "./parser.js";
import {
  DetailTier,
  FoldOptions,
  FoldedEnvelope,
  foldResponse,
  paginateArray,
  projectFields,
} from "../bridge/folding.js";

export interface AabbResult {
  min: Vec3;
  max: Vec3;
  size: Vec3;
  center: Vec3;
  vertexCount: number;
  faceCount?: number;
}

export interface DiagnosticCheck {
  id: string;
  severity: "error" | "warning" | "info";
  category: "mesh" | "material" | "bone" | "morph" | "display" | "physics" | "naming";
  count: number;
  message: string;
  sampleIndices: number[];
}

function roundNum(n: number, digits = 5): number {
  if (!Number.isFinite(n)) return 0;
  const f = 10 ** digits;
  return Math.round(n * f) / f;
}

function roundVec3(v: Vec3): Vec3 {
  return [roundNum(v[0]), roundNum(v[1]), roundNum(v[2])];
}

function isFiniteVec3(v: Vec3): boolean {
  return Number.isFinite(v[0]) && Number.isFinite(v[1]) && Number.isFinite(v[2]);
}

function computeAabbFromVertices(vertices: PmxVertex[], indices?: Iterable<number>, faceCount?: number): AabbResult {
  let minX = Infinity, minY = Infinity, minZ = Infinity;
  let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
  let count = 0;

  const visit = (v: PmxVertex | undefined) => {
    if (!v || !isFiniteVec3(v.position)) return;
    const [x, y, z] = v.position;
    if (x < minX) minX = x;
    if (y < minY) minY = y;
    if (z < minZ) minZ = z;
    if (x > maxX) maxX = x;
    if (y > maxY) maxY = y;
    if (z > maxZ) maxZ = z;
    count++;
  };

  if (indices) {
    for (const idx of indices) visit(vertices[idx]);
  } else {
    for (let i = 0; i < vertices.length; i++) visit(vertices[i]);
  }

  if (count === 0) {
    return {
      min: [0, 0, 0],
      max: [0, 0, 0],
      size: [0, 0, 0],
      center: [0, 0, 0],
      vertexCount: 0,
      ...(faceCount !== undefined ? { faceCount } : {}),
    };
  }

  const min: Vec3 = [roundNum(minX), roundNum(minY), roundNum(minZ)];
  const max: Vec3 = [roundNum(maxX), roundNum(maxY), roundNum(maxZ)];
  const size: Vec3 = [roundNum(maxX - minX), roundNum(maxY - minY), roundNum(maxZ - minZ)];
  const center: Vec3 = [
    roundNum((minX + maxX) * 0.5),
    roundNum((minY + maxY) * 0.5),
    roundNum((minZ + maxZ) * 0.5),
  ];

  return {
    min,
    max,
    size,
    center,
    vertexCount: count,
    ...(faceCount !== undefined ? { faceCount } : {}),
  };
}

function resolveIndex<T extends { index: number; name: string; nameE?: string }>(
  list: T[],
  ref: unknown,
  label: string
): number {
  if (typeof ref === "number" && Number.isInteger(ref)) {
    if (ref >= 0 && ref < list.length) return ref;
    throw new Error(`${label} index ${ref} out of range (0..${list.length - 1})`);
  }
  if (typeof ref === "string") {
    const trimmed = ref.trim();
    if (/^-?\d+$/.test(trimmed)) {
      const n = Number(trimmed);
      if (n >= 0 && n < list.length) return n;
    }
    const lower = trimmed.toLowerCase();
    const exact = list.find((item) => item.name === trimmed || item.nameE === trimmed);
    if (exact) return exact.index;
    const ci = list.find(
      (item) => item.name.toLowerCase() === lower || (item.nameE && item.nameE.toLowerCase() === lower)
    );
    if (ci) return ci.index;
    throw new Error(`${label} '${ref}' not found`);
  }
  throw new Error(`Invalid ${label} specifier: ${String(ref)}`);
}

function getMaterialVertexSet(model: PmxModel, matIndex: number): Set<number> {
  const mat = model.materials[matIndex];
  const set = new Set<number>();
  if (!mat) return set;
  const end = Math.min(model.faces.length, mat.faceStart + mat.faceCount);
  for (let f = mat.faceStart; f < end; f++) {
    const face = model.faces[f];
    set.add(face.v1);
    set.add(face.v2);
    set.add(face.v3);
  }
  return set;
}

function getVertexMaterialMap(model: PmxModel): Map<number, Set<number>> {
  const map = new Map<number, Set<number>>();
  for (const face of model.faces) {
    if (face.materialIndex < 0) continue;
    for (const vIdx of [face.v1, face.v2, face.v3]) {
      let s = map.get(vIdx);
      if (!s) {
        s = new Set<number>();
        map.set(vIdx, s);
      }
      s.add(face.materialIndex);
    }
  }
  return map;
}

function computeAabbFromPoints(points: Vec3[]): { min: Vec3; max: Vec3; size: Vec3; center: Vec3 } | null {
  let minX = Infinity, minY = Infinity, minZ = Infinity;
  let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
  let count = 0;

  for (const p of points) {
    if (!isFiniteVec3(p)) continue;
    const [x, y, z] = p;
    if (x < minX) minX = x;
    if (y < minY) minY = y;
    if (z < minZ) minZ = z;
    if (x > maxX) maxX = x;
    if (y > maxY) maxY = y;
    if (z > maxZ) maxZ = z;
    count++;
  }

  if (count === 0) return null;

  return {
    min: [roundNum(minX), roundNum(minY), roundNum(minZ)],
    max: [roundNum(maxX), roundNum(maxY), roundNum(maxZ)],
    size: [roundNum(maxX - minX), roundNum(maxY - minY), roundNum(maxZ - minZ)],
    center: [
      roundNum((minX + maxX) * 0.5),
      roundNum((minY + maxY) * 0.5),
      roundNum((minZ + maxZ) * 0.5),
    ],
  };
}

function getParamCI(params: Record<string, unknown>, key: string): unknown {
  if (key in params) return params[key];
  const lower = key.toLowerCase();
  for (const [k, v] of Object.entries(params)) {
    if (k.toLowerCase() === lower) return v;
  }
  return undefined;
}

function isRootDisplayFrame(df: PmxDisplayFrame): boolean {
  return df.isSpecial && (df.name === "Root" || df.index === 0);
}

function isExpressionDisplayFrame(df: PmxDisplayFrame): boolean {
  return df.isSpecial && (df.name === "表情" || df.nameE === "Exp" || df.index === 1);
}

function countCustomDisplayFrames(frames: PmxDisplayFrame[]): number {
  let count = 0;
  for (const df of frames) {
    if (!isRootDisplayFrame(df) && !isExpressionDisplayFrame(df)) {
      count++;
    }
  }
  return count;
}

const JOINT_KIND_NAMES = ["Sp6DOF", "G6DOF", "P2P", "ConeTwist", "Slider", "Hinge"] as const;

function jointKindName(kind: number): string {
  return JOINT_KIND_NAMES[kind] ?? String(kind);
}

function nonCollisionMaskToPassGroupIndices(mask: number): number[] {
  const out: number[] = [];
  const u16 = mask & 0xffff;
  for (let g = 0; g < 16; g++) {
    if ((u16 & (1 << g)) === 0) out.push(g);
  }
  return out;
}

function formatBoneFlags(b: PmxBone): string {
  const f: string[] = [];
  if (b.canRotate) f.push("R");
  if (b.canMove) f.push("T");
  if (b.visible) f.push("V");
  if (b.controllable) f.push("C");
  if (b.isIK) f.push("IK");
  if (b.afterPhysics) f.push("AP");
  if (b.appendRotate) f.push("AR");
  if (b.appendMove) f.push("AT");
  if (b.fixAxis) f.push("FA");
  if (b.localAxis) f.push("LF");
  return f.join(",");
}

function parsePanelFilter(panel: unknown): string | null {
  if (panel === undefined || panel === null || panel === "") return null;
  if (typeof panel === "number") {
    const names = ["system", "eyebrow", "eye", "lip", "other"];
    return names[panel] ?? null;
  }
  const s = String(panel).trim().toLowerCase();
  if (/^\d+$/.test(s)) {
    const names = ["system", "eyebrow", "eye", "lip", "other"];
    return names[Number(s)] ?? null;
  }
  return s;
}

// ---------- L0: snapshot ----------
export function querySnapshot(model: PmxModel): Record<string, unknown> {
  const bounds = computeAabbFromVertices(model.vertices, undefined, model.faces.length);
  const diag = queryDiagnostics(model, { maxSamples: 5 });
  const diagSummary = diag.summary as { errors: number; warnings: number; infos: number };
  const checks = diag.checks as DiagnosticCheck[];
  const topIssues = checks.slice(0, 8).map((c) => ({
    id: c.id,
    severity: c.severity,
    count: c.count,
    message: c.message,
  }));

  const commentPreview =
    model.modelInfo.comment.length > 400
      ? model.modelInfo.comment.slice(0, 400) + "..."
      : model.modelInfo.comment;
  const commentEPreview =
    model.modelInfo.commentE.length > 400
      ? model.modelInfo.commentE.slice(0, 400) + "..."
      : model.modelInfo.commentE;

  return {
    source: "file",
    filePath: model.filePath ?? null,
    version: model.header.version,
    encoding: model.header.encoding,
    uvaCount: model.header.uvaCount,
    dirty: false,
    undo: null,
    modelInfo: {
      name: model.modelInfo.name,
      nameE: model.modelInfo.nameE,
      commentPreview,
      commentLength: model.modelInfo.comment.length,
      commentEPreview,
      commentELength: model.modelInfo.commentE.length,
    },
    counts: {
      vertices: model.vertices.length,
      faces: model.faces.length,
      materials: model.materials.length,
      bones: model.bones.length,
      morphs: model.morphs.length,
      displayFrames: countCustomDisplayFrames(model.displayFrames),
      bodies: model.bodies.length,
      joints: model.joints.length,
      softBodies: model.softBodies.length,
    },
    bounds: {
      min: bounds.min,
      max: bounds.max,
      size: bounds.size,
      center: bounds.center,
    },
    selection: null,
    health: {
      errors: diagSummary.errors,
      warnings: diagSummary.warnings,
      infos: diagSummary.infos,
      topIssues,
    },
  };
}

// ---------- L1: bone_tree ----------
export function queryBoneTree(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const includeFlags = params.includeFlags !== false;
  const format = params.format === "tree" ? "tree" : "outline";
  const maxDepth = typeof params.maxDepth === "number" && params.maxDepth >= 0 ? Math.floor(params.maxDepth) : Infinity;
  const filterStr = typeof params.filter === "string" && params.filter.trim() ? params.filter.trim().toLowerCase() : null;

  const childrenMap = new Map<number, number[]>();
  const roots: number[] = [];

  for (const b of model.bones) {
    if (b.parentIndex >= 0 && b.parentIndex < model.bones.length && b.parentIndex !== b.index) {
      let arr = childrenMap.get(b.parentIndex);
      if (!arr) {
        arr = [];
        childrenMap.set(b.parentIndex, arr);
      }
      arr.push(b.index);
    } else {
      roots.push(b.index);
    }
  }

  let startRoots = roots;
  if (params.rootBone !== undefined && params.rootBone !== null && params.rootBone !== "") {
    const rIdx = resolveIndex(model.bones, params.rootBone, "Bone");
    startRoots = [rIdx];
  }

  const visited = new Set<number>();

  interface BoneTreeNode {
    index: number;
    name: string;
    nameE: string;
    parentIndex: number;
    depth: number;
    position: Vec3;
    flags?: string;
    children: BoneTreeNode[];
  }

  let filterRx: RegExp | null = null;
  if (filterStr) {
    try {
      filterRx = new RegExp(filterStr, "i");
    } catch {
      filterRx = null;
    }
  }

  const matchesFilter = (b: PmxBone): boolean => {
    if (!filterStr) return true;
    return (
      b.name.toLowerCase().includes(filterStr) ||
      b.nameE.toLowerCase().includes(filterStr) ||
      (filterRx !== null && (filterRx.test(b.name) || filterRx.test(b.nameE)))
    );
  };

  let shownBones = 0;

  const buildNode = (idx: number, depth: number): { node: BoneTreeNode; matched: boolean } | null => {
    if (visited.has(idx) || depth > maxDepth) return null;
    visited.add(idx);
    const b = model.bones[idx];
    const directMatch = matchesFilter(b);

    const childNodes: BoneTreeNode[] = [];
    let anyChildMatched = false;
    if (depth < maxDepth) {
      for (const cIdx of childrenMap.get(idx) ?? []) {
        const res = buildNode(cIdx, depth + 1);
        if (res && res.matched) {
          childNodes.push(res.node);
          anyChildMatched = true;
        }
      }
    }

    const matched = directMatch || anyChildMatched;
    if (!matched) {
      return {
        node: {
          index: b.index,
          name: b.name,
          nameE: b.nameE,
          parentIndex: b.parentIndex,
          depth,
          position: roundVec3(b.position),
          children: [],
        },
        matched: false,
      };
    }

    shownBones++;
    const node: BoneTreeNode = {
      index: b.index,
      name: b.name,
      nameE: b.nameE,
      parentIndex: b.parentIndex,
      depth,
      position: roundVec3(b.position),
      children: childNodes,
      ...(includeFlags ? { flags: formatBoneFlags(b) } : {}),
    };
    return { node, matched: true };
  };

  const tree: BoneTreeNode[] = [];
  for (const r of startRoots) {
    const res = buildNode(r, 0);
    if (res && res.matched) tree.push(res.node);
  }

  if (format === "tree") {
    return {
      format: "tree",
      totalBones: model.bones.length,
      shownBones,
      roots: tree,
    };
  }

  const lines: string[] = [];
  const emitLines = (nodes: BoneTreeNode[], depth: number) => {
    const indent = "  ".repeat(depth);
    for (const n of nodes) {
      const flagSuffix = includeFlags && n.flags ? ` (${n.flags})` : "";
      lines.push(`${indent}[${n.index}] ${n.name}${flagSuffix}`);
      if (n.children.length > 0) emitLines(n.children, depth + 1);
    }
  };
  emitLines(tree, 0);

  return {
    format: "outline",
    totalBones: model.bones.length,
    shownBones: lines.length,
    outline: lines.join("\n"),
  };
}

// ---------- L1: materials ----------
export function queryMaterials(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const filterStr = typeof params.filter === "string" && params.filter.trim() ? params.filter.trim().toLowerCase() : null;
  const offset = typeof params.offset === "number" ? params.offset : 0;
  const limit = typeof params.limit === "number" ? params.limit : 200;

  const rows = model.materials
    .filter((m) => !filterStr || m.name.toLowerCase().includes(filterStr) || m.nameE.toLowerCase().includes(filterStr))
    .map((m) => {
      const vSet = getMaterialVertexSet(model, m.index);
      return {
        index: m.index,
        name: m.name,
        nameE: m.nameE,
        faceCount: m.faceCount,
        vertexCount: vSet.size,
        alpha: roundNum(m.diffuse[3], 4),
        bothDraw: m.bothDraw,
        edge: m.edge,
        primitiveType: m.primitiveType,
        tex: m.tex,
        toon: m.toon,
        sphere: m.sphere,
        sphereMode: m.sphereMode,
      };
    });

  return paginateArray(rows, offset, limit);
}

// ---------- L1: morphs ----------
export function queryMorphs(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const panelFilter = parsePanelFilter(params.panel);
  const kindFilter = typeof params.kind === "string" && params.kind.trim() ? params.kind.trim().toLowerCase() : null;
  const filterStr = typeof params.filter === "string" && params.filter.trim() ? params.filter.trim().toLowerCase() : null;
  const groupBy = params.groupBy === "kind" || params.groupBy === "none" ? params.groupBy : "panel";

  const items = model.morphs
    .filter((m) => {
      if (panelFilter && m.panel !== panelFilter) return false;
      if (kindFilter && m.kind !== kindFilter) return false;
      if (filterStr && !m.name.toLowerCase().includes(filterStr) && !m.nameE.toLowerCase().includes(filterStr)) {
        return false;
      }
      return true;
    })
    .map((m) => ({
      index: m.index,
      name: m.name,
      nameE: m.nameE,
      panel: m.panel,
      kind: m.kind,
      offsetCount: m.offsets.length,
    }));

  if (groupBy === "none") {
    return { total: items.length, groupBy, items };
  }

  const groups: Record<string, typeof items> = {};
  for (const item of items) {
    const key = groupBy === "kind" ? item.kind : item.panel;
    if (!groups[key]) groups[key] = [];
    groups[key].push(item);
  }
  return { total: items.length, groupBy, groups };
}

// ---------- L1: display_frames ----------
export function queryDisplayFrames(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const includeItems = params.includeItems !== false;
  const maxItems = typeof params.maxItemsPerFrame === "number" && params.maxItemsPerFrame > 0
    ? Math.floor(params.maxItemsPerFrame)
    : 50;

  const mapFrame = (df: PmxDisplayFrame) => {
    const mappedItems = includeItems
      ? df.items.slice(0, maxItems).map((it) => ({
          type: it.type,
          index: it.index,
          name:
            it.type === "bone"
              ? model.bones[it.index]?.name ?? null
              : model.morphs[it.index]?.name ?? null,
        }))
      : undefined;

    return {
      index: df.index,
      name: df.name,
      nameE: df.nameE,
      isSpecial: df.isSpecial,
      itemCount: df.items.length,
      ...(includeItems ? { items: mappedItems, itemsTruncated: Math.max(0, df.items.length - maxItems) } : {}),
    };
  };

  let rootNode: Record<string, unknown> | null = null;
  let expressionNode: Record<string, unknown> | null = null;
  const nodes: Array<Record<string, unknown>> = [];

  for (const df of model.displayFrames) {
    const mapped = mapFrame(df);
    if (isRootDisplayFrame(df)) {
      rootNode = mapped;
    } else if (isExpressionDisplayFrame(df)) {
      expressionNode = mapped;
    } else {
      nodes.push(mapped);
    }
  }

  return {
    totalFrames: model.displayFrames.length,
    customCount: nodes.length,
    rootNode,
    expressionNode,
    nodes,
  };
}

// ---------- L1: physics ----------
export function queryPhysics(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const includeJoints = params.includeJoints !== false;
  const includeSoftBodies = params.includeSoftBodies !== false;

  const bodiesByMode: Record<string, number> = { Static: 0, Dynamic: 0, DynamicWithBone: 0 };
  const bodiesByGroup: Record<string, number> = {};

  const bodies = model.bodies.map((b) => {
    bodiesByMode[b.mode] = (bodiesByMode[b.mode] ?? 0) + 1;
    const gk = String(b.group);
    bodiesByGroup[gk] = (bodiesByGroup[gk] ?? 0) + 1;
    return {
      index: b.index,
      name: b.name,
      boneIndex: b.boneIndex,
      boneName: b.boneIndex >= 0 ? model.bones[b.boneIndex]?.name ?? "" : "",
      mode: b.mode,
      group: b.group,
      boxKind: b.boxKind,
      mass: roundNum(b.mass, 4),
    };
  });

  const result: Record<string, unknown> = {
    bodyCount: model.bodies.length,
    jointCount: model.joints.length,
    softBodyCount: model.softBodies.length,
    bodiesByMode,
    bodiesByGroup,
    bodies,
  };

  if (includeJoints) {
    result.joints = model.joints.map((j) => ({
      index: j.index,
      name: j.name,
      kind: jointKindName(j.kind),
      bodyA: j.bodyA,
      bodyAName: j.bodyA >= 0 ? model.bodies[j.bodyA]?.name ?? "" : "",
      bodyB: j.bodyB,
      bodyBName: j.bodyB >= 0 ? model.bodies[j.bodyB]?.name ?? "" : "",
    }));
  }

  if (includeSoftBodies) {
    result.softBodies = model.softBodies.map((sb) => ({
      index: sb.index,
      name: sb.name,
      shape: sb.shape,
      materialIndex: sb.materialIndex,
      materialName: sb.materialIndex >= 0 ? model.materials[sb.materialIndex]?.name ?? "" : "",
      group: sb.group,
      totalMass: roundNum(sb.totalMass, 4),
      anchorCount: sb.anchors.length,
      pinCount: sb.pins.length,
    }));
  }

  return result;
}

// ---------- L2: search ----------
function inAabb(pos: Vec3, aabb: { min: Vec3; max: Vec3 }): boolean {
  return (
    pos[0] >= aabb.min[0] &&
    pos[0] <= aabb.max[0] &&
    pos[1] >= aabb.min[1] &&
    pos[1] <= aabb.max[1] &&
    pos[2] >= aabb.min[2] &&
    pos[2] <= aabb.max[2]
  );
}

function shapeVertex(v: PmxVertex, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return { index: v.index, position: roundVec3(v.position), weightType: v.weightType, bones: v.bones };
  }
  const std: Record<string, unknown> = {
    index: v.index,
    position: roundVec3(v.position),
    normal: roundVec3(v.normal),
    uv: [roundNum(v.uv[0]), roundNum(v.uv[1])],
    weightType: v.weightType,
    bones: v.bones,
    weights: v.weights.map((w) => roundNum(w, 5)),
    edgeScale: roundNum(v.edgeScale, 4),
  };
  if (detail === "full") {
    std.uva = v.uva;
    if (v.sdefC) {
      std.sdefC = roundVec3(v.sdefC);
      std.sdefR0 = v.sdefR0 ? roundVec3(v.sdefR0) : undefined;
      std.sdefR1 = v.sdefR1 ? roundVec3(v.sdefR1) : undefined;
    }
  }
  return std;
}

function shapeFace(f: PmxFace, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return { index: f.index, materialIndex: f.materialIndex, vertices: [f.v1, f.v2, f.v3] };
  }
  return { index: f.index, materialIndex: f.materialIndex, v1: f.v1, v2: f.v2, v3: f.v3 };
}

function shapeMaterial(m: PmxMaterial, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return {
      index: m.index,
      name: m.name,
      faceCount: m.faceCount,
      alpha: roundNum(m.diffuse[3], 4),
      bothDraw: m.bothDraw,
      tex: m.tex,
    };
  }
  const std: Record<string, unknown> = {
    index: m.index,
    name: m.name,
    nameE: m.nameE,
    faceStart: m.faceStart,
    faceCount: m.faceCount,
    diffuse: m.diffuse.map((x) => roundNum(x, 4)),
    specular: roundVec3(m.specular),
    power: roundNum(m.power, 4),
    ambient: roundVec3(m.ambient),
    bothDraw: m.bothDraw,
    edge: m.edge,
    tex: m.tex,
    toon: m.toon,
    sphere: m.sphere,
    sphereMode: m.sphereMode,
  };
  if (detail === "full") {
    std.drawFlags = m.drawFlags;
    std.groundShadow = m.groundShadow;
    std.selfShadowMap = m.selfShadowMap;
    std.selfShadow = m.selfShadow;
    std.vertexColor = m.vertexColor;
    std.primitiveType = m.primitiveType;
    std.edgeColor = m.edgeColor.map((x) => roundNum(x, 4));
    std.edgeSize = roundNum(m.edgeSize, 4);
    std.memo = m.memo;
  }
  return std;
}

function shapeBone(b: PmxBone, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return {
      index: b.index,
      name: b.name,
      parentIndex: b.parentIndex,
      position: roundVec3(b.position),
      flags: formatBoneFlags(b),
    };
  }
  const std: Record<string, unknown> = {
    index: b.index,
    name: b.name,
    nameE: b.nameE,
    position: roundVec3(b.position),
    parentIndex: b.parentIndex,
    level: b.level,
    canRotate: b.canRotate,
    canMove: b.canMove,
    visible: b.visible,
    controllable: b.controllable,
    isIK: b.isIK,
    afterPhysics: b.afterPhysics,
    appendParentIndex: b.appendParentIndex,
    appendRatio: roundNum(b.appendRatio, 4),
  };
  if (detail === "full") {
    std.flagsRaw = b.flags;
    std.toBone = b.toBone;
    if (b.toBone) std.toBoneIndex = b.toBoneIndex;
    else if (b.toOffset) std.toOffset = roundVec3(b.toOffset);
    std.localAppend = b.localAppend;
    std.appendRotate = b.appendRotate;
    std.appendMove = b.appendMove;
    if (b.axis) std.axis = roundVec3(b.axis);
    if (b.localX) std.localX = roundVec3(b.localX);
    if (b.localZ) std.localZ = roundVec3(b.localZ);
    if (b.ik) std.ik = b.ik;
  }
  return std;
}

function shapeMorph(m: PmxMorph, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return { index: m.index, name: m.name, panel: m.panel, kind: m.kind, offsetCount: m.offsets.length };
  }
  const std: Record<string, unknown> = {
    index: m.index,
    name: m.name,
    nameE: m.nameE,
    panel: m.panel,
    kind: m.kind,
    offsetCount: m.offsets.length,
  };
  if (detail === "full") {
    std.offsets = m.offsets.slice(0, 100);
    if (m.offsets.length > 100) std.offsetsTruncated = m.offsets.length - 100;
  }
  return std;
}

function shapeDisplay(df: PmxDisplayFrame, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return { index: df.index, name: df.name, isSpecial: df.isSpecial, itemCount: df.items.length };
  }
  return {
    index: df.index,
    name: df.name,
    nameE: df.nameE,
    isSpecial: df.isSpecial,
    itemCount: df.items.length,
    ...(detail === "full" ? { items: df.items } : {}),
  };
}

function shapeBody(model: PmxModel, b: PmxRigidBody, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return {
      index: b.index,
      name: b.name,
      nameE: b.nameE,
      boneIndex: b.boneIndex,
      mode: b.mode,
      group: b.group,
      boxKind: b.boxKind,
    };
  }
  const std: Record<string, unknown> = {
    index: b.index,
    name: b.name,
    nameE: b.nameE,
    boneIndex: b.boneIndex,
    boneName: b.boneIndex >= 0 && b.boneIndex < model.bones.length ? model.bones[b.boneIndex].name : "",
    mode: b.mode,
    group: b.group,
    boxKind: b.boxKind,
    position: roundVec3(b.position),
    rotation: roundVec3(b.rotation),
    size: roundVec3(b.size),
    mass: roundNum(b.mass, 4),
  };
  if (detail === "full") {
    std.linearDamping = roundNum(b.linearDamping, 4);
    std.angularDamping = roundNum(b.angularDamping, 4);
    std.restitution = roundNum(b.restitution, 4);
    std.friction = roundNum(b.friction, 4);
    std.nonCollisionMask = b.nonCollisionMask & 0xffff;
    std.passGroupIndices = nonCollisionMaskToPassGroupIndices(b.nonCollisionMask);
  }
  return std;
}

function shapeJoint(model: PmxModel, j: PmxJoint, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return {
      index: j.index,
      name: j.name,
      nameE: j.nameE,
      kind: jointKindName(j.kind),
      bodyA: j.bodyA,
      bodyB: j.bodyB,
    };
  }
  const std: Record<string, unknown> = {
    index: j.index,
    name: j.name,
    nameE: j.nameE,
    kind: jointKindName(j.kind),
    bodyA: j.bodyA,
    bodyAName: j.bodyA >= 0 && j.bodyA < model.bodies.length ? model.bodies[j.bodyA].name : "",
    bodyB: j.bodyB,
    bodyBName: j.bodyB >= 0 && j.bodyB < model.bodies.length ? model.bodies[j.bodyB].name : "",
    position: roundVec3(j.position),
    rotation: roundVec3(j.rotation),
  };
  if (detail === "full") {
    std.limitMoveLow = roundVec3(j.limitMoveLow);
    std.limitMoveHigh = roundVec3(j.limitMoveHigh);
    std.limitAngleLow = roundVec3(j.limitAngleLow);
    std.limitAngleHigh = roundVec3(j.limitAngleHigh);
    std.springMove = roundVec3(j.springMove);
    std.springRotate = roundVec3(j.springRotate);
  }
  return std;
}

function shapeSoftBody(model: PmxModel, sb: PmxSoftBody, detail: DetailTier): Record<string, unknown> {
  if (detail === "compact") {
    return {
      index: sb.index,
      name: sb.name,
      nameE: sb.nameE,
      shape: sb.shape,
      materialIndex: sb.materialIndex,
      group: sb.group,
      anchorCount: sb.anchors.length,
      pinCount: sb.pins.length,
    };
  }
  const std: Record<string, unknown> = {
    index: sb.index,
    name: sb.name,
    nameE: sb.nameE,
    shape: sb.shape,
    materialIndex: sb.materialIndex,
    materialName:
      sb.materialIndex >= 0 && sb.materialIndex < model.materials.length ? model.materials[sb.materialIndex].name : "",
    group: sb.group,
    totalMass: roundNum(sb.totalMass, 4),
    margin: roundNum(sb.margin, 4),
    aeroModel: sb.aeroModel,
    anchorCount: sb.anchors.length,
    pinCount: sb.pins.length,
  };
  if (detail === "full") {
    std.nonCollisionMask = sb.nonCollisionMask & 0xffff;
    std.passGroupIndices = nonCollisionMaskToPassGroupIndices(sb.nonCollisionMask);
    std.config = sb.config;
    std.cluster = sb.cluster;
    std.iterations = sb.iterations;
    std.materialParams = sb.materialParams;
    std.anchors = sb.anchors;
    std.pins = sb.pins;
  }
  return std;
}

export function querySearch(model: PmxModel, params: Record<string, unknown>): Record<string, unknown> {
  const entity = String(params.entity ?? "").toLowerCase();
  const detail: DetailTier =
    params.detail === "standard" || params.detail === "full" ? params.detail : "compact";
  const offset = typeof params.offset === "number" ? params.offset : 0;
  const limit = typeof params.limit === "number" ? params.limit : 50;
  const fields = Array.isArray(params.fields) ? params.fields.map(String) : undefined;

  const nameSub = typeof params.name === "string" && params.name.trim() ? params.name.trim().toLowerCase() : null;
  const regex = typeof params.regex === "string" && params.regex ? new RegExp(params.regex, "i") : null;
  const indicesSet = Array.isArray(params.indices)
    ? new Set<number>(params.indices.map(Number).filter(Number.isInteger))
    : null;
  const indexRange =
    Array.isArray(params.indexRange) && params.indexRange.length === 2
      ? ([Number(params.indexRange[0]), Number(params.indexRange[1])] as [number, number])
      : null;

  const aabbRaw = params.aabb as { min?: Vec3; max?: Vec3 } | undefined;
  const aabb =
    aabbRaw && Array.isArray(aabbRaw.min) && Array.isArray(aabbRaw.max)
      ? { min: aabbRaw.min as Vec3, max: aabbRaw.max as Vec3 }
      : null;

  const matchIndex = (idx: number): boolean => {
    if (indicesSet && !indicesSet.has(idx)) return false;
    if (indexRange && (idx < indexRange[0] || idx > indexRange[1])) return false;
    return true;
  };

  const matchName = (name: string, nameE = ""): boolean => {
    if (nameSub && !name.toLowerCase().includes(nameSub) && !nameE.toLowerCase().includes(nameSub)) {
      return false;
    }
    if (regex && !regex.test(name) && !regex.test(nameE)) return false;
    return true;
  };

  let matched: Array<Record<string, unknown>> = [];

  if (entity === "vertex") {
    let matVerts: Set<number> | null = null;
    if (params.material !== undefined && params.material !== null) {
      matVerts = getMaterialVertexSet(model, resolveIndex(model.materials, params.material, "Material"));
    }
    let boneIdx: number | null = null;
    if (params.bone !== undefined && params.bone !== null) {
      boneIdx = resolveIndex(model.bones, params.bone, "Bone");
    }
    const minWeight = typeof params.minWeight === "number" ? params.minWeight : 0.001;

    let morphVerts: Set<number> | null = null;
    if (params.morph !== undefined && params.morph !== null) {
      const mIdx = resolveIndex(model.morphs, params.morph, "Morph");
      morphVerts = new Set<number>();
      for (const off of model.morphs[mIdx].offsets) {
        if (off.type === "vertex" || off.type === "uv") morphVerts.add(off.vertexIndex);
      }
    }

    const wtFilter = typeof params.weightType === "string" ? params.weightType.toUpperCase() : null;

    const filtered: PmxVertex[] = [];
    for (const v of model.vertices) {
      if (!matchIndex(v.index)) continue;
      if (matVerts && !matVerts.has(v.index)) continue;
      if (morphVerts && !morphVerts.has(v.index)) continue;
      if (wtFilter && v.weightType !== wtFilter) continue;
      if (aabb && !inAabb(v.position, aabb)) continue;
      if (boneIdx !== null) {
        let w = 0;
        for (let i = 0; i < v.bones.length; i++) {
          if (v.bones[i] === boneIdx) w += v.weights[i] ?? 0;
        }
        if (w < minWeight) continue;
      }
      filtered.push(v);
    }
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((v) => shapeVertex(v, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "face") {
    let matIdx: number | null = null;
    if (params.material !== undefined && params.material !== null) {
      matIdx = resolveIndex(model.materials, params.material, "Material");
    }
    const filtered: PmxFace[] = [];
    for (const f of model.faces) {
      if (!matchIndex(f.index)) continue;
      if (matIdx !== null && f.materialIndex !== matIdx) continue;
      if (aabb) {
        const v1 = model.vertices[f.v1];
        const v2 = model.vertices[f.v2];
        const v3 = model.vertices[f.v3];
        if (!v1 || !v2 || !v3) continue;
        if (!inAabb(v1.position, aabb) && !inAabb(v2.position, aabb) && !inAabb(v3.position, aabb)) continue;
      }
      filtered.push(f);
    }
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((f) => shapeFace(f, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "material") {
    let morphMats: Set<number> | null = null;
    if (params.morph !== undefined && params.morph !== null) {
      const mIdx = resolveIndex(model.morphs, params.morph, "Morph");
      morphMats = new Set<number>();
      for (const off of model.morphs[mIdx].offsets) {
        if (off.type === "material") {
          if (off.materialIndex === -1) {
            for (const m of model.materials) morphMats.add(m.index);
          } else {
            morphMats.add(off.materialIndex);
          }
        }
      }
    }
    const filtered = model.materials.filter((m) => {
      if (!matchIndex(m.index)) return false;
      if (!matchName(m.name, m.nameE)) return false;
      if (morphMats && !morphMats.has(m.index)) return false;
      if (typeof params.bothDraw === "boolean" && m.bothDraw !== params.bothDraw) return false;
      if (typeof params.hasTexture === "boolean" && Boolean(m.tex) !== params.hasTexture) return false;
      return true;
    });
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((m) => shapeMaterial(m, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "bone") {
    let parentFilter: number | null = null;
    if (params.bone !== undefined && params.bone !== null) {
      parentFilter = resolveIndex(model.bones, params.bone, "Bone");
    }
    let morphBones: Set<number> | null = null;
    if (params.morph !== undefined && params.morph !== null) {
      const mIdx = resolveIndex(model.morphs, params.morph, "Morph");
      morphBones = new Set<number>();
      for (const off of model.morphs[mIdx].offsets) {
        if (off.type === "bone") morphBones.add(off.boneIndex);
      }
    }
    const hasIKParam = getParamCI(params, "hasIK");
    const isAfterPhysicsParam = getParamCI(params, "isAfterPhysics");
    const filtered = model.bones.filter((b) => {
      if (!matchIndex(b.index)) return false;
      if (!matchName(b.name, b.nameE)) return false;
      if (parentFilter !== null && b.parentIndex !== parentFilter) return false;
      if (morphBones && !morphBones.has(b.index)) return false;
      if (aabb && !inAabb(b.position, aabb)) return false;
      if (typeof hasIKParam === "boolean" && b.isIK !== hasIKParam) return false;
      if (typeof isAfterPhysicsParam === "boolean" && b.afterPhysics !== isAfterPhysicsParam) return false;
      return true;
    });
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((b) => shapeBone(b, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "morph") {
    const kindFilter = typeof params.morphKind === "string" ? params.morphKind.toLowerCase() : null;
    const panelFilter = parsePanelFilter(params.panel);
    const filtered = model.morphs.filter((m) => {
      if (!matchIndex(m.index)) return false;
      if (!matchName(m.name, m.nameE)) return false;
      if (kindFilter && m.kind !== kindFilter) return false;
      if (panelFilter && m.panel !== panelFilter) return false;
      return true;
    });
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((m) => shapeMorph(m, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "display") {
    const filtered = model.displayFrames.filter((df) => matchIndex(df.index) && matchName(df.name, df.nameE));
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((df) => shapeDisplay(df, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "body") {
    let boneIdx: number | null = null;
    if (params.bone !== undefined && params.bone !== null) {
      boneIdx = resolveIndex(model.bones, params.bone, "Bone");
    }
    const modeFilter = typeof params.bodyMode === "string" ? params.bodyMode.toLowerCase() : null;
    const shapeFilter = typeof params.boxKind === "string" ? params.boxKind.toLowerCase() : null;
    const filtered = model.bodies.filter((b) => {
      if (!matchIndex(b.index)) return false;
      if (!matchName(b.name, b.nameE)) return false;
      if (boneIdx !== null && b.boneIndex !== boneIdx) return false;
      if (modeFilter && b.mode.toLowerCase() !== modeFilter) return false;
      if (typeof params.bodyGroup === "number" && b.group !== params.bodyGroup) return false;
      if (shapeFilter && b.boxKind.toLowerCase() !== shapeFilter) return false;
      if (aabb && !inAabb(b.position, aabb)) return false;
      return true;
    });
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((b) => shapeBody(model, b, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "joint") {
    const filtered = model.joints.filter((j) => {
      if (!matchIndex(j.index)) return false;
      if (!matchName(j.name, j.nameE)) return false;
      if (aabb && !inAabb(j.position, aabb)) return false;
      return true;
    });
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((j) => shapeJoint(model, j, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  if (entity === "softbody") {
    const filtered = model.softBodies.filter((sb) => matchIndex(sb.index) && matchName(sb.name, sb.nameE));
    const page = paginateArray(filtered, offset, limit);
    const items = page.items.map((sb) => shapeSoftBody(model, sb, detail));
    return { entity, ...page, items: fields ? projectFields(items, fields) : items };
  }

  throw new Error(`Unsupported search entity '${entity}'. Expected one of: vertex, face, material, bone, morph, display, body, joint, softbody.`);
}

// ---------- L3: bounds ----------
export function queryBounds(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const groupBy = String(params.groupBy ?? "global").toLowerCase();
  const minWeight = typeof params.minWeight === "number" ? params.minWeight : 0.05;

  if (groupBy === "global" || groupBy === "selection") {
    return {
      groupBy,
      global: computeAabbFromVertices(model.vertices, undefined, model.faces.length),
      ...(groupBy === "selection" ? { note: "Offline mode has no live selection; returning global bounds." } : {}),
    };
  }

  if (groupBy === "material") {
    const targets =
      params.target !== undefined && params.target !== null
        ? [model.materials[resolveIndex(model.materials, params.target, "Material")]]
        : model.materials;
    const groups = targets.map((m) => {
      const vSet = getMaterialVertexSet(model, m.index);
      return {
        index: m.index,
        name: m.name,
        ...computeAabbFromVertices(model.vertices, vSet, m.faceCount),
      };
    });
    return { groupBy: "material", groups };
  }

  if (groupBy === "bone") {
    const targetBone =
      params.target !== undefined && params.target !== null
        ? resolveIndex(model.bones, params.target, "Bone")
        : null;

    const boneVerts = new Map<number, number[]>();
    for (const v of model.vertices) {
      for (let i = 0; i < v.bones.length; i++) {
        const bIdx = v.bones[i];
        const w = v.weights[i] ?? 0;
        if (bIdx < 0 || w < minWeight) continue;
        if (targetBone !== null && bIdx !== targetBone) continue;
        let arr = boneVerts.get(bIdx);
        if (!arr) {
          arr = [];
          boneVerts.set(bIdx, arr);
        }
        arr.push(v.index);
      }
    }

    const keys = targetBone !== null ? [targetBone] : Array.from(boneVerts.keys()).sort((a, b) => a - b);
    const groups = keys.map((bIdx) => {
      const b = model.bones[bIdx];
      return {
        index: bIdx,
        name: b?.name ?? null,
        ...computeAabbFromVertices(model.vertices, boneVerts.get(bIdx) ?? []),
      };
    });
    return { groupBy: "bone", minWeight, groups };
  }

  throw new Error(`Unsupported groupBy '${groupBy}'. Expected global, material, bone, or selection.`);
}

// ---------- L3: weights ----------
export function queryWeights(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const mode = String(params.mode ?? "unnormalized").toLowerCase();
  const minWeight = typeof params.minWeight === "number" ? params.minWeight : 0.001;
  const eps = typeof params.eps === "number" ? params.eps : 1e-3;
  const sampleLimit = typeof params.sampleLimit === "number" && params.sampleLimit > 0 ? Math.floor(params.sampleLimit) : 20;

  if (mode === "unnormalized") {
    const samples: Array<{ index: number; weightType: string; sum: number; weights: number[] }> = [];
    let count = 0;
    let maxDeviation = 0;
    for (const v of model.vertices) {
      let sum = 0;
      for (let i = 0; i < v.weights.length; i++) {
        if (v.bones[i] >= 0) sum += v.weights[i];
      }
      const dev = Math.abs(sum - 1.0);
      if (!Number.isFinite(sum) || dev > eps) {
        count++;
        if (Number.isFinite(dev) && dev > maxDeviation) maxDeviation = dev;
        if (samples.length < sampleLimit) {
          samples.push({
            index: v.index,
            weightType: v.weightType,
            sum: roundNum(sum, 6),
            weights: v.weights.map((w) => roundNum(w, 6)),
          });
        }
      }
    }
    return {
      mode: "unnormalized",
      eps,
      totalVertices: model.vertices.length,
      unnormalizedCount: count,
      maxDeviation: roundNum(maxDeviation, 6),
      samples,
    };
  }

  if (mode === "by_bone") {
    if (params.target === undefined || params.target === null) {
      throw new Error("query.weights mode='by_bone' requires 'target' (bone index or name)");
    }
    const boneIdx = resolveIndex(model.bones, params.target, "Bone");
    const vertMatMap = getVertexMaterialMap(model);
    const histogram = {
      "0_to_0.25": 0,
      "0.25_to_0.5": 0,
      "0.5_to_0.75": 0,
      "0.75_to_1.0": 0,
      "1.0": 0,
    };
    const perMaterial = new Map<number, number>();
    const affected: number[] = [];
    let totalWeightSum = 0;

    for (const v of model.vertices) {
      let w = 0;
      for (let i = 0; i < v.bones.length; i++) {
        if (v.bones[i] === boneIdx) w += v.weights[i] ?? 0;
      }
      if (w < minWeight) continue;
      affected.push(v.index);
      totalWeightSum += w;
      if (w >= 0.9999) histogram["1.0"]++;
      else if (w >= 0.75) histogram["0.75_to_1.0"]++;
      else if (w >= 0.5) histogram["0.5_to_0.75"]++;
      else if (w >= 0.25) histogram["0.25_to_0.5"]++;
      else histogram["0_to_0.25"]++;

      const mats = vertMatMap.get(v.index);
      if (mats) {
        for (const mIdx of mats) {
          perMaterial.set(mIdx, (perMaterial.get(mIdx) ?? 0) + 1);
        }
      }
    }

    const aabb = computeAabbFromVertices(model.vertices, affected);
    return {
      mode: "by_bone",
      boneIndex: boneIdx,
      boneName: model.bones[boneIdx].name,
      minWeight,
      affectedVertexCount: affected.length,
      weightSum: roundNum(totalWeightSum, 4),
      histogram,
      bounds: {
        min: aabb.min,
        max: aabb.max,
        size: aabb.size,
        center: aabb.center,
      },
      materials: Array.from(perMaterial.entries())
        .sort((a, b) => b[1] - a[1])
        .map(([mIdx, count]) => ({
          materialIndex: mIdx,
          materialName: model.materials[mIdx]?.name ?? "",
          vertexCount: count,
        })),
      sampleVertexIndices: affected.slice(0, sampleLimit),
    };
  }

  if (mode === "by_material" || mode === "by_selection") {
    let vertIndices: Iterable<number>;
    let materialInfo: { index: number; name: string } | null = null;
    if (mode === "by_material") {
      if (params.target === undefined || params.target === null) {
        throw new Error("query.weights mode='by_material' requires 'target' (material index or name)");
      }
      const mIdx = resolveIndex(model.materials, params.target, "Material");
      materialInfo = { index: mIdx, name: model.materials[mIdx].name };
      vertIndices = getMaterialVertexSet(model, mIdx);
    } else {
      vertIndices = model.vertices.map((v) => v.index);
    }

    const boneStats = new Map<number, { vertexCount: number; weightSum: number }>();
    const weightTypes: Record<string, number> = { BDEF1: 0, BDEF2: 0, BDEF4: 0, SDEF: 0, QDEF: 0 };
    let vertexCount = 0;
    let unnormalizedCount = 0;

    for (const vIdx of vertIndices) {
      const v = model.vertices[vIdx];
      if (!v) continue;
      vertexCount++;
      weightTypes[v.weightType] = (weightTypes[v.weightType] ?? 0) + 1;
      let sum = 0;
      const seenBones = new Set<number>();
      for (let i = 0; i < v.bones.length; i++) {
        const bIdx = v.bones[i];
        const w = v.weights[i] ?? 0;
        if (bIdx < 0) continue;
        sum += w;
        if (w < minWeight) continue;
        let st = boneStats.get(bIdx);
        if (!st) {
          st = { vertexCount: 0, weightSum: 0 };
          boneStats.set(bIdx, st);
        }
        if (!seenBones.has(bIdx)) {
          st.vertexCount++;
          seenBones.add(bIdx);
        }
        st.weightSum += w;
      }
      if (!Number.isFinite(sum) || Math.abs(sum - 1.0) > eps) unnormalizedCount++;
    }

    const drivingBones = Array.from(boneStats.entries())
      .sort((a, b) => b[1].vertexCount - a[1].vertexCount || b[1].weightSum - a[1].weightSum)
      .map(([bIdx, st]) => ({
        boneIndex: bIdx,
        boneName: bIdx >= 0 && bIdx < model.bones.length ? model.bones[bIdx].name : "",
        vertexCount: st.vertexCount,
        weightSum: roundNum(st.weightSum, 4),
      }));

    return {
      mode,
      ...(materialInfo ? { materialIndex: materialInfo.index, materialName: materialInfo.name } : {}),
      vertexCount,
      unnormalizedCount,
      weightTypes,
      drivingBoneCount: drivingBones.length,
      drivingBones,
    };
  }

  throw new Error(`Unsupported weights mode '${mode}'. Expected by_bone, by_material, by_selection, or unnormalized.`);
}

// ---------- L3: morph_impact ----------
function analyzeSingleMorph(model: PmxModel, morph: PmxMorph, vertMatMap: Map<number, Set<number>>): Record<string, unknown> {
  const mags: number[] = [];
  const aabbPoints: Vec3[] = [];
  const affectedMaterials = new Set<number>();
  let vCount = 0;
  let bCount = 0;
  let mCount = 0;
  let gCount = 0;
  let rbCount = 0;

  for (const off of morph.offsets) {
    if (off.type === "vertex") {
      vCount++;
      const [dx, dy, dz] = off.offset;
      mags.push(Math.hypot(dx, dy, dz));
      const v = model.vertices[off.vertexIndex];
      if (v) aabbPoints.push(v.position);
      const mats = vertMatMap.get(off.vertexIndex);
      if (mats) for (const m of mats) affectedMaterials.add(m);
    } else if (off.type === "uv") {
      vCount++;
      const [du, dv, dw, dz] = off.offset;
      mags.push(Math.hypot(du, dv, dw, dz));
      const v = model.vertices[off.vertexIndex];
      if (v) aabbPoints.push(v.position);
      const mats = vertMatMap.get(off.vertexIndex);
      if (mats) for (const m of mats) affectedMaterials.add(m);
    } else if (off.type === "bone") {
      bCount++;
      const [tx, ty, tz] = off.translation;
      mags.push(Math.hypot(tx, ty, tz));
      const b = model.bones[off.boneIndex];
      if (b) aabbPoints.push(b.position);
    } else if (off.type === "material") {
      mCount++;
      if (off.materialIndex === -1) {
        for (const m of model.materials) affectedMaterials.add(m.index);
      } else if (off.materialIndex >= 0) {
        affectedMaterials.add(off.materialIndex);
      }
    } else if (off.type === "group" || off.type === "flip") {
      gCount++;
    } else if (off.type === "impulse") {
      rbCount++;
    }
  }

  let displacement: { min: number; max: number; mean: number; p95: number } | null = null;
  if (mags.length > 0) {
    mags.sort((a, b) => a - b);
    const sum = mags.reduce((acc, v) => acc + v, 0);
    const p95Idx = Math.min(mags.length - 1, Math.floor(0.95 * (mags.length - 1)));
    displacement = {
      min: roundNum(mags[0], 5),
      max: roundNum(mags[mags.length - 1], 5),
      mean: roundNum(sum / mags.length, 5),
      p95: roundNum(mags[p95Idx], 5),
    };
  }

  const materials = Array.from(affectedMaterials)
    .sort((a, b) => a - b)
    .map((mIdx) => ({ index: mIdx, name: model.materials[mIdx]?.name ?? "" }));

  return {
    index: morph.index,
    name: morph.name,
    nameE: morph.nameE,
    panel: morph.panel,
    kind: morph.kind,
    offsetCount: morph.offsets.length,
    affectedVertices: vCount,
    affectedBones: bCount,
    affectedMaterialsCount: mCount > 0 ? mCount : materials.length,
    affectedGroups: gCount,
    affectedBodies: rbCount,
    displacement,
    bounds: computeAabbFromPoints(aabbPoints),
    materials,
  };
}

export function queryMorphImpact(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const vertMatMap = getVertexMaterialMap(model);
  if (params.morph !== undefined && params.morph !== null && params.morph !== "") {
    const mIdx = resolveIndex(model.morphs, params.morph, "Morph");
    return analyzeSingleMorph(model, model.morphs[mIdx], vertMatMap);
  }
  const limit = typeof params.limit === "number" && params.limit > 0 ? Math.min(200, Math.floor(params.limit)) : 20;
  const sorted = [...model.morphs].sort((a, b) => b.offsets.length - a.offsets.length).slice(0, limit);
  const items = sorted.map((m) => analyzeSingleMorph(model, m, vertMatMap));
  return {
    totalMorphs: model.morphs.length,
    returned: items.length,
    items,
  };
}

// ---------- L3: physics_graph ----------
export function queryPhysicsGraph(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const includeOrphans = params.includeOrphans !== false;
  const hasRootBone = params.rootBone !== undefined && params.rootBone !== null && params.rootBone !== "";
  const hasBody = params.body !== undefined && params.body !== null && params.body !== "";
  const filtered = hasRootBone || hasBody;

  let allowedBones: Set<number> | null = null;
  if (hasRootBone) {
    const rootIdx = resolveIndex(model.bones, params.rootBone, "Bone");
    allowedBones = new Set<number>([rootIdx]);
    let grew = true;
    while (grew) {
      grew = false;
      for (const b of model.bones) {
        if (!allowedBones.has(b.index) && allowedBones.has(b.parentIndex)) {
          allowedBones.add(b.index);
          grew = true;
        }
      }
    }
  }

  let targetBodyIdx: number | null = null;
  if (hasBody) {
    targetBodyIdx = resolveIndex(model.bodies, params.body, "Body");
  }

  const scopedBodies = model.bodies.filter((b) => {
    if (allowedBones && (b.boneIndex < 0 || !allowedBones.has(b.boneIndex))) return false;
    if (targetBodyIdx !== null && b.index !== targetBodyIdx) return false;
    return true;
  });
  const scopedBodySet = new Set<number>(scopedBodies.map((b) => b.index));

  const adj = new Map<number, Set<number>>();
  const bodyJoints = new Map<number, number[]>();
  for (const b of scopedBodies) {
    adj.set(b.index, new Set<number>());
    bodyJoints.set(b.index, []);
  }

  let internalJointCount = 0;
  let scopedOrphanJointCount = 0;
  const orphanJoints: Array<{ index: number; name: string; bodyA: number; bodyB: number }> = [];
  const crossSubtreeJoints: Array<{
    index: number;
    name: string;
    bodyA: number;
    bodyAName: string;
    bodyAInScope: boolean;
    bodyB: number;
    bodyBName: string;
    bodyBInScope: boolean;
  }> = [];

  for (const j of model.joints) {
    const validA = j.bodyA >= 0 && j.bodyA < model.bodies.length;
    const validB = j.bodyB >= 0 && j.bodyB < model.bodies.length;
    if (!validA || !validB) {
      const inScope = !filtered || (validA && scopedBodySet.has(j.bodyA)) || (validB && scopedBodySet.has(j.bodyB));
      if (inScope) {
        scopedOrphanJointCount++;
        if (includeOrphans) {
          orphanJoints.push({ index: j.index, name: j.name, bodyA: j.bodyA, bodyB: j.bodyB });
        }
      }
      continue;
    }

    const inA = scopedBodySet.has(j.bodyA);
    const inB = scopedBodySet.has(j.bodyB);
    if (inA && inB) {
      internalJointCount++;
      adj.get(j.bodyA)!.add(j.bodyB);
      adj.get(j.bodyB)!.add(j.bodyA);
      bodyJoints.get(j.bodyA)!.push(j.index);
      bodyJoints.get(j.bodyB)!.push(j.index);
    } else if (inA || inB) {
      crossSubtreeJoints.push({
        index: j.index,
        name: j.name,
        bodyA: j.bodyA,
        bodyAName: model.bodies[j.bodyA]?.name ?? "",
        bodyAInScope: inA,
        bodyB: j.bodyB,
        bodyBName: model.bodies[j.bodyB]?.name ?? "",
        bodyBInScope: inB,
      });
    }
  }

  const visited = new Set<number>();
  const chains: Array<{
    chainId: number;
    bodyCount: number;
    jointCount: number;
    boneCount: number;
    bodies: Array<{ index: number; name: string; boneIndex: number; boneName: string; mode: string }>;
    jointIndices: number[];
  }> = [];

  for (const b of scopedBodies) {
    if (visited.has(b.index)) continue;
    const queue = [b.index];
    visited.add(b.index);
    const compBodies: number[] = [];
    const compJointSet = new Set<number>();
    const compBoneSet = new Set<number>();

    while (queue.length > 0) {
      const cur = queue.shift()!;
      compBodies.push(cur);
      const bi = model.bodies[cur].boneIndex;
      if (bi >= 0 && bi < model.bones.length) compBoneSet.add(bi);
      for (const ji of bodyJoints.get(cur) ?? []) compJointSet.add(ji);
      for (const next of adj.get(cur) ?? []) {
        if (!visited.has(next)) {
          visited.add(next);
          queue.push(next);
        }
      }
    }

    if (!hasBody && compBodies.length === 1 && compJointSet.size === 0 && model.bodies[compBodies[0]].mode === "Static") {
      continue; // omit standalone static collider unless explicit single-body filter is active
    }

    chains.push({
      chainId: chains.length,
      bodyCount: compBodies.length,
      jointCount: compJointSet.size,
      boneCount: compBoneSet.size,
      bodies: compBodies.map((id) => {
        const rb = model.bodies[id];
        return {
          index: rb.index,
          name: rb.name,
          boneIndex: rb.boneIndex,
          boneName: rb.boneIndex >= 0 && rb.boneIndex < model.bones.length ? model.bones[rb.boneIndex].name : "",
          mode: rb.mode,
        };
      }),
      jointIndices: Array.from(compJointSet).sort((a, b) => a - b),
    });
  }
  chains.sort((a, b) => {
    if (b.bodyCount !== a.bodyCount) return b.bodyCount - a.bodyCount;
    if (b.jointCount !== a.jointCount) return b.jointCount - a.jointCount;
    return (a.bodies[0]?.index ?? -1) - (b.bodies[0]?.index ?? -1);
  });
  for (let i = 0; i < chains.length; i++) {
    chains[i].chainId = i;
  }

  const orphanBodies = scopedBodies
    .filter((b) => b.boneIndex < 0 || b.boneIndex >= model.bones.length)
    .map((b) => ({ index: b.index, name: b.name, boneIndex: b.boneIndex, mode: b.mode }));

  const distanceAnomalies: Array<{ bodyIndex: number; bodyName: string; boneIndex: number; boneName: string; distance: number }> = [];
  for (const b of scopedBodies) {
    if (b.boneIndex >= 0 && b.boneIndex < model.bones.length) {
      const bone = model.bones[b.boneIndex];
      const d = Math.hypot(
        b.position[0] - bone.position[0],
        b.position[1] - bone.position[1],
        b.position[2] - bone.position[2]
      );
      const sz = Math.max(b.size[0], b.size[1], b.size[2]);
      if (d > Math.max(3.0, sz * 4.0)) {
        distanceAnomalies.push({
          bodyIndex: b.index,
          bodyName: b.name,
          boneIndex: bone.index,
          boneName: bone.name,
          distance: roundNum(d, 3),
        });
      }
    }
  }

  const groupCounts = new Array<number>(16).fill(0);
  const groupPassMasks = new Array<number>(16).fill(0);
  for (const b of scopedBodies) {
    if (b.group >= 0 && b.group < 16) {
      groupCounts[b.group]++;
      groupPassMasks[b.group] |= (~b.nonCollisionMask) & 0xffff;
    }
  }
  const collisionGroups: Array<{ group: number; bodyCount: number; passMaskHex: string }> = [];
  for (let g = 0; g < 16; g++) {
    if (groupCounts[g] === 0) continue;
    collisionGroups.push({
      group: g,
      bodyCount: groupCounts[g],
      passMaskHex: "0x" + groupPassMasks[g].toString(16).toUpperCase().padStart(4, "0"),
    });
  }

  const bodyCount = scopedBodies.length;
  const crossSubtreeJointCount = crossSubtreeJoints.length;
  const jointCount = internalJointCount + crossSubtreeJointCount + scopedOrphanJointCount;

  return {
    filtered,
    bodyCount,
    totalBodies: bodyCount,
    jointCount,
    totalJoints: jointCount,
    internalJointCount,
    crossSubtreeJointCount,
    crossSubtreeJoints,
    modelTotals: {
      bodies: model.bodies.length,
      joints: model.joints.length,
    },
    chainCount: chains.length,
    chains,
    collisionGroups,
    ...(includeOrphans ? { orphanBodies, orphanJoints } : {}),
    distanceAnomalies,
  };
}

// ---------- L3: assets ----------
const IMAGE_EXTS = new Set([".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".sph", ".spa", ".gif", ".webp"]);

function scanImageFiles(rootDir: string, maxFiles = 500): string[] {
  const results: string[] = [];
  const walk = (dir: string, depth: number) => {
    if (depth > 4 || results.length >= maxFiles) return;
    let entries: fs.Dirent[];
    try {
      entries = fs.readdirSync(dir, { withFileTypes: true });
    } catch {
      return;
    }
    for (const ent of entries) {
      if (results.length >= maxFiles) break;
      const full = path.join(dir, ent.name);
      if (ent.isDirectory()) {
        walk(full, depth + 1);
      } else if (ent.isFile()) {
        const ext = path.extname(ent.name).toLowerCase();
        if (IMAGE_EXTS.has(ext)) results.push(full);
      }
    }
  };
  walk(rootDir, 0);
  return results;
}

export function queryAssets(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const scanUnused = params.scanUnused !== false;
  const baseDir = model.filePath ? path.dirname(path.resolve(model.filePath)) : null;

  interface AssetRecord {
    path: string;
    resolvedPath: string | null;
    exists: boolean;
    sizeBytes?: number;
    kind: "tex" | "toon" | "sphere";
    usedByMaterials: Array<{ index: number; name: string }>;
  }

  const assetMap = new Map<string, AssetRecord>();
  const referencedResolved = new Set<string>();

  const register = (rawPath: string, kind: "tex" | "toon" | "sphere", mat: PmxMaterial) => {
    if (!rawPath) return;
    const normalized = rawPath.replace(/\//g, "\\");
    const key = `${kind}:${normalized.toLowerCase()}`;
    let rec = assetMap.get(key);
    if (!rec) {
      const isBuiltinToon = kind === "toon" && /^toon(0[1-9]|10)\.bmp$/i.test(normalized) && mat.toonShare;
      const resolvedPath = baseDir && !isBuiltinToon ? path.resolve(baseDir, rawPath) : null;
      let exists = isBuiltinToon;
      let sizeBytes: number | undefined;
      if (resolvedPath) {
        try {
          const st = fs.statSync(resolvedPath);
          exists = st.isFile();
          if (exists) sizeBytes = st.size;
        } catch {
          exists = false;
        }
        referencedResolved.add(resolvedPath.toLowerCase());
      }
      rec = {
        path: rawPath,
        resolvedPath,
        exists,
        ...(sizeBytes !== undefined ? { sizeBytes } : {}),
        kind,
        usedByMaterials: [],
      };
      assetMap.set(key, rec);
    }
    rec.usedByMaterials.push({ index: mat.index, name: mat.name });
  };

  for (const m of model.materials) {
    if (m.tex) register(m.tex, "tex", m);
    if (m.toon && !m.toonShare) register(m.toon, "toon", m);
    if (m.sphere) register(m.sphere, "sphere", m);
  }

  const assets = Array.from(assetMap.values());
  const missingAssets = assets.filter((a) => !a.exists).map((a) => ({ path: a.path, kind: a.kind, usedByMaterials: a.usedByMaterials }));

  let unusedFiles: string[] = [];
  if (scanUnused && baseDir && fs.existsSync(baseDir)) {
    const allImages = scanImageFiles(baseDir);
    unusedFiles = allImages
      .filter((f) => !referencedResolved.has(path.resolve(f).toLowerCase()))
      .map((f) => path.relative(baseDir, f));
  }

  return {
    baseDir,
    totalReferenced: assets.length,
    missingCount: missingAssets.length,
    unusedCount: unusedFiles.length,
    assets,
    missingAssets,
    unusedFiles,
  };
}

// ---------- L3: diagnostics ----------
export function queryDiagnostics(model: PmxModel, params: Record<string, unknown> = {}): Record<string, unknown> {
  const severityFilter = typeof params.severity === "string" ? params.severity.toLowerCase() : "all";
  const categoryFilter = typeof params.category === "string" ? params.category.toLowerCase() : null;
  const maxSamples = typeof params.maxSamples === "number" && params.maxSamples > 0 ? Math.floor(params.maxSamples) : 20;

  const checks: DiagnosticCheck[] = [];
  const pushCheck = (
    id: string,
    severity: DiagnosticCheck["severity"],
    category: DiagnosticCheck["category"],
    indices: number[],
    message: string
  ) => {
    if (indices.length === 0) return;
    checks.push({
      id,
      severity,
      category,
      count: indices.length,
      message,
      sampleIndices: indices.slice(0, maxSamples),
    });
  };

  // 1. Mesh checks: NaN/Inf coords, zero normals, unnormalized weights, invalid bone refs
  const badPos: number[] = [];
  const badNorm: number[] = [];
  const unnormWeights: number[] = [];
  const badBoneRefs: number[] = [];

  for (const v of model.vertices) {
    if (!isFiniteVec3(v.position)) badPos.push(v.index);
    const nLen = Math.hypot(v.normal[0], v.normal[1], v.normal[2]);
    if (!Number.isFinite(nLen) || nLen < 1e-5) badNorm.push(v.index);

    let sum = 0;
    let hasBadBone = false;
    for (let i = 0; i < v.bones.length; i++) {
      const b = v.bones[i];
      const w = v.weights[i] ?? 0;
      if (w > 0 && (b < 0 || b >= model.bones.length)) hasBadBone = true;
      if (b >= 0) sum += w;
    }
    if (hasBadBone) badBoneRefs.push(v.index);
    if (!Number.isFinite(sum) || Math.abs(sum - 1.0) > 1e-3) unnormWeights.push(v.index);
  }
  pushCheck("vertex_nan_position", "error", "mesh", badPos, "Vertices with NaN/Infinity coordinates");
  pushCheck("vertex_zero_normal", "warning", "mesh", badNorm, "Vertices with zero or invalid normal length");
  pushCheck("vertex_unnormalized_weight", "warning", "mesh", unnormWeights, "Vertices whose bone weights do not sum to 1.0");
  pushCheck("vertex_invalid_bone_ref", "error", "mesh", badBoneRefs, "Vertices weighted to out-of-range bone indices");

  // 2. Face checks: out-of-range vertex index, degenerate triangle
  const badFaceVerts: number[] = [];
  const degenFaces: number[] = [];
  for (const f of model.faces) {
    if (
      f.v1 < 0 || f.v1 >= model.vertices.length ||
      f.v2 < 0 || f.v2 >= model.vertices.length ||
      f.v3 < 0 || f.v3 >= model.vertices.length
    ) {
      badFaceVerts.push(f.index);
      continue;
    }
    if (f.v1 === f.v2 || f.v2 === f.v3 || f.v3 === f.v1) {
      degenFaces.push(f.index);
      continue;
    }
    const p1 = model.vertices[f.v1].position;
    const p2 = model.vertices[f.v2].position;
    const p3 = model.vertices[f.v3].position;
    if (!isFiniteVec3(p1) || !isFiniteVec3(p2) || !isFiniteVec3(p3)) {
      degenFaces.push(f.index);
      continue;
    }
    const ux = p2[0] - p1[0], uy = p2[1] - p1[1], uz = p2[2] - p1[2];
    const vx = p3[0] - p1[0], vy = p3[1] - p1[1], vz = p3[2] - p1[2];
    const cx = uy * vz - uz * vy;
    const cy = uz * vx - ux * vz;
    const cz = ux * vy - uy * vx;
    const area = 0.5 * Math.hypot(cx, cy, cz);
    if (!Number.isFinite(area) || area <= 1e-10) degenFaces.push(f.index);
  }
  pushCheck("face_invalid_vertex", "error", "mesh", badFaceVerts, "Faces referencing out-of-range vertices");
  pushCheck("face_degenerate", "warning", "mesh", degenFaces, "Degenerate / zero-area triangles");

  // 3. Material checks
  const emptyMats: number[] = [];
  const dupMatNames: number[] = [];
  const matNameSeen = new Set<string>();
  for (const m of model.materials) {
    if (m.faceCount === 0) emptyMats.push(m.index);
    if (m.name && matNameSeen.has(m.name)) dupMatNames.push(m.index);
    else if (m.name) matNameSeen.add(m.name);
  }
  pushCheck("material_empty", "info", "material", emptyMats, "Materials with 0 faces");
  pushCheck("material_duplicate_name", "warning", "naming", dupMatNames, "Materials with duplicate names");

  // 4. Bone checks: invalid parent, cyclic parent, duplicate names, invalid IK target
  const badBoneParent: number[] = [];
  const cyclicBones: number[] = [];
  const dupBoneNames: number[] = [];
  const badIkTarget: number[] = [];
  const boneNameSeen = new Set<string>();
  for (const b of model.bones) {
    if (b.parentIndex >= model.bones.length || b.parentIndex < -1) badBoneParent.push(b.index);
    if (b.name && boneNameSeen.has(b.name)) dupBoneNames.push(b.index);
    else if (b.name) boneNameSeen.add(b.name);
    if (b.isIK && (!b.ik || b.ik.targetIndex < 0 || b.ik.targetIndex >= model.bones.length)) {
      badIkTarget.push(b.index);
    }
    // Cycle detection
    const seen = new Set<number>([b.index]);
    let cur = b.parentIndex;
    while (cur >= 0 && cur < model.bones.length) {
      if (seen.has(cur)) {
        cyclicBones.push(b.index);
        break;
      }
      seen.add(cur);
      cur = model.bones[cur].parentIndex;
    }
  }
  pushCheck("bone_invalid_parent", "error", "bone", badBoneParent, "Bones with out-of-range parent index");
  pushCheck("bone_cycle", "error", "bone", cyclicBones, "Bones participating in a parent cycle");
  pushCheck("bone_duplicate_name", "warning", "naming", dupBoneNames, "Bones with duplicate names");
  pushCheck("bone_invalid_ik_target", "error", "bone", badIkTarget, "IK bones with invalid target bone index");

  // 5. Morph checks: empty morphs, out-of-range offset targets
  const emptyMorphs: number[] = [];
  const badMorphOffsets: number[] = [];
  for (const m of model.morphs) {
    if (m.offsets.length === 0) emptyMorphs.push(m.index);
    let bad = false;
    for (const o of m.offsets) {
      if ((o.type === "vertex" || o.type === "uv") && (o.vertexIndex < 0 || o.vertexIndex >= model.vertices.length)) bad = true;
      else if (o.type === "bone" && (o.boneIndex < 0 || o.boneIndex >= model.bones.length)) bad = true;
      else if (o.type === "material" && (o.materialIndex < -1 || o.materialIndex >= model.materials.length)) bad = true;
      else if ((o.type === "group" || o.type === "flip") && (o.morphIndex < 0 || o.morphIndex >= model.morphs.length)) bad = true;
      else if (o.type === "impulse" && (o.bodyIndex < 0 || o.bodyIndex >= model.bodies.length)) bad = true;
      if (bad) break;
    }
    if (bad) badMorphOffsets.push(m.index);
  }
  pushCheck("morph_empty", "info", "morph", emptyMorphs, "Morphs with 0 offsets");
  pushCheck("morph_invalid_offset_ref", "error", "morph", badMorphOffsets, "Morphs with out-of-range target references");

  // 6. Display frame checks: unregistered visible bones & morphs
  const regBones = new Set<number>();
  const regMorphs = new Set<number>();
  for (const df of model.displayFrames) {
    for (const it of df.items) {
      if (it.type === "bone") regBones.add(it.index);
      else regMorphs.add(it.index);
    }
  }
  const unregBones = model.bones.filter((b) => b.visible && !regBones.has(b.index)).map((b) => b.index);
  const unregMorphs = model.morphs.filter((m) => !regMorphs.has(m.index)).map((m) => m.index);
  pushCheck("display_unregistered_bones", "info", "display", unregBones, "Visible bones not registered in any display frame");
  pushCheck("display_unregistered_morphs", "info", "display", unregMorphs, "Morphs not registered in any display frame");

  // 7. Physics checks: orphan bodies, orphan joints, zero mass on dynamic body
  const orphanBodies: number[] = [];
  const zeroMassDynamic: number[] = [];
  for (const rb of model.bodies) {
    if (rb.boneIndex < 0 || rb.boneIndex >= model.bones.length) orphanBodies.push(rb.index);
    if (rb.mode !== "Static" && rb.mass <= 0) zeroMassDynamic.push(rb.index);
  }
  const orphanJoints: number[] = [];
  for (const j of model.joints) {
    if (j.bodyA < 0 || j.bodyA >= model.bodies.length || j.bodyB < 0 || j.bodyB >= model.bodies.length) {
      orphanJoints.push(j.index);
    }
  }
  pushCheck("physics_orphan_body", "warning", "physics", orphanBodies, "Rigid bodies not attached to a valid bone");
  pushCheck("physics_zero_mass_dynamic", "warning", "physics", zeroMassDynamic, "Dynamic rigid bodies with mass <= 0");
  pushCheck("physics_orphan_joint", "error", "physics", orphanJoints, "Joints with invalid BodyA or BodyB references");

  const filtered = checks.filter((c) => {
    if (severityFilter !== "all" && c.severity !== severityFilter) return false;
    if (categoryFilter && c.category !== categoryFilter) return false;
    return true;
  });

  const summary = {
    errors: filtered.filter((c) => c.severity === "error").length,
    warnings: filtered.filter((c) => c.severity === "warning").length,
    infos: filtered.filter((c) => c.severity === "info").length,
  };

  return { summary, checks: filtered };
}

// ---------- Unified Offline Query Dispatcher ----------
export function executeOfflineQueryOnModel(
  model: PmxModel,
  kind: string,
  params: Record<string, unknown> = {},
  fold?: FoldOptions
): FoldedEnvelope<unknown> {
  const start = Date.now();
  const k = kind.trim().toLowerCase();
  let data: unknown;

  switch (k) {
    case "snapshot":
      data = querySnapshot(model);
      break;
    case "bone_tree":
      data = queryBoneTree(model, params);
      break;
    case "materials":
      data = queryMaterials(model, params);
      break;
    case "morphs":
      data = queryMorphs(model, params);
      break;
    case "display_frames":
      data = queryDisplayFrames(model, params);
      break;
    case "physics":
      data = queryPhysics(model, params);
      break;
    case "search":
      data = querySearch(model, params);
      break;
    case "bounds":
      data = queryBounds(model, params);
      break;
    case "weights":
      data = queryWeights(model, params);
      break;
    case "morph_impact":
      data = queryMorphImpact(model, params);
      break;
    case "physics_graph":
      data = queryPhysicsGraph(model, params);
      break;
    case "assets":
      data = queryAssets(model, params);
      break;
    case "diagnostics":
      data = queryDiagnostics(model, params);
      break;
    default:
      throw new Error(
        `Unknown query kind '${kind}'. Valid kinds: snapshot, bone_tree, materials, morphs, display_frames, physics, search, bounds, weights, morph_impact, physics_graph, assets, diagnostics.`
      );
  }

  const durationMs = Date.now() - start;
  return foldResponse(
    data,
    { op: `query.${k}`, source: "file", durationMs, synced: false },
    fold
  );
}

export function runOfflineQuery(
  filePath: string,
  kind: string,
  params: Record<string, unknown> = {},
  fold?: FoldOptions
): FoldedEnvelope<unknown> {
  const model = parsePmxFile(filePath);
  return executeOfflineQueryOnModel(model, kind, params, fold);
}
