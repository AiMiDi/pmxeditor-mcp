import fs from "node:fs";
import path from "node:path";

export type Vec2 = [number, number];
export type Vec3 = [number, number, number];
export type Vec4 = [number, number, number, number];

export type WeightTypeName = "BDEF1" | "BDEF2" | "BDEF4" | "SDEF" | "QDEF";
export type MorphKindName =
  | "group"
  | "vertex"
  | "bone"
  | "uv"
  | "uva1"
  | "uva2"
  | "uva3"
  | "uva4"
  | "material"
  | "flip"
  | "impulse";
export type MorphPanelName = "system" | "eyebrow" | "eye" | "lip" | "other";
export type BodyShapeName = "sphere" | "box" | "capsule";
export type BodyModeName = "Static" | "Dynamic" | "DynamicWithBone";
export type SphereModeName = "none" | "mul" | "add" | "subtex";
export type SoftBodyShapeName = "TriMesh" | "Rope";

export interface PmxHeader {
  version: number;
  encoding: "UTF16" | "UTF8";
  uvaCount: number;
  vertexIndexSize: number;
  textureIndexSize: number;
  materialIndexSize: number;
  boneIndexSize: number;
  morphIndexSize: number;
  bodyIndexSize: number;
}

export interface PmxModelInfo {
  name: string;
  nameE: string;
  comment: string;
  commentE: string;
}

export interface PmxVertex {
  index: number;
  position: Vec3;
  normal: Vec3;
  uv: Vec2;
  uva: Vec4[];
  weightType: WeightTypeName;
  bones: number[];
  weights: number[];
  sdefC?: Vec3;
  sdefR0?: Vec3;
  sdefR1?: Vec3;
  edgeScale: number;
}

export interface PmxFace {
  index: number;
  materialIndex: number;
  v1: number;
  v2: number;
  v3: number;
}

export interface PmxMaterial {
  index: number;
  name: string;
  nameE: string;
  diffuse: Vec4;
  specular: Vec3;
  power: number;
  ambient: Vec3;
  drawFlags: number;
  bothDraw: boolean;
  groundShadow: boolean;
  selfShadowMap: boolean;
  selfShadow: boolean;
  edge: boolean;
  vertexColor: boolean;
  pointDraw: boolean;
  lineDraw: boolean;
  primitiveType: "Triangle" | "Point" | "Line";
  edgeColor: Vec4;
  edgeSize: number;
  texIndex: number;
  tex: string;
  sphereIndex: number;
  sphere: string;
  sphereMode: SphereModeName;
  toonShare: boolean;
  toonIndex: number;
  toon: string;
  memo: string;
  faceStart: number;
  faceCount: number;
}

export interface PmxIKLink {
  boneIndex: number;
  hasLimit: boolean;
  low?: Vec3;
  high?: Vec3;
}

export interface PmxBoneIK {
  targetIndex: number;
  loopCount: number;
  angleLimit: number;
  links: PmxIKLink[];
}

export interface PmxBone {
  index: number;
  name: string;
  nameE: string;
  position: Vec3;
  parentIndex: number;
  level: number;
  flags: number;
  toBone: boolean;
  toOffset?: Vec3;
  toBoneIndex?: number;
  canRotate: boolean;
  canMove: boolean;
  visible: boolean;
  controllable: boolean;
  isIK: boolean;
  localAppend: boolean;
  appendRotate: boolean;
  appendMove: boolean;
  fixAxis: boolean;
  localAxis: boolean;
  afterPhysics: boolean;
  externalParent: boolean;
  appendParentIndex: number;
  appendRatio: number;
  axis?: Vec3;
  localX?: Vec3;
  localZ?: Vec3;
  externalKey?: number;
  ik?: PmxBoneIK;
}

export type PmxMorphOffset =
  | { type: "group"; morphIndex: number; weight: number }
  | { type: "vertex"; vertexIndex: number; offset: Vec3 }
  | { type: "bone"; boneIndex: number; translation: Vec3; rotation: Vec4 }
  | { type: "uv"; vertexIndex: number; offset: Vec4 }
  | {
      type: "material";
      materialIndex: number;
      op: number;
      diffuse: Vec4;
      specular: Vec3;
      power: number;
      ambient: Vec3;
      edgeColor: Vec4;
      edgeSize: number;
      texCoeff: Vec4;
      sphereCoeff: Vec4;
      toonCoeff: Vec4;
    }
  | { type: "flip"; morphIndex: number; weight: number }
  | { type: "impulse"; bodyIndex: number; isLocal: boolean; velocity: Vec3; torque: Vec3 };

export interface PmxMorph {
  index: number;
  name: string;
  nameE: string;
  panelId: number;
  panel: MorphPanelName;
  kindId: number;
  kind: MorphKindName;
  offsets: PmxMorphOffset[];
}

export interface PmxDisplayItem {
  type: "bone" | "morph";
  index: number;
}

export interface PmxDisplayFrame {
  index: number;
  name: string;
  nameE: string;
  isSpecial: boolean;
  items: PmxDisplayItem[];
}

export interface PmxRigidBody {
  index: number;
  name: string;
  nameE: string;
  boneIndex: number;
  group: number;
  nonCollisionMask: number;
  boxKind: BodyShapeName;
  size: Vec3;
  position: Vec3;
  rotation: Vec3;
  mass: number;
  linearDamping: number;
  angularDamping: number;
  restitution: number;
  friction: number;
  mode: BodyModeName;
}

export interface PmxJoint {
  index: number;
  name: string;
  nameE: string;
  kind: number;
  bodyA: number;
  bodyB: number;
  position: Vec3;
  rotation: Vec3;
  limitMoveLow: Vec3;
  limitMoveHigh: Vec3;
  limitAngleLow: Vec3;
  limitAngleHigh: Vec3;
  springMove: Vec3;
  springRotate: Vec3;
}

export interface PmxSoftBodyAnchor {
  bodyIndex: number;
  vertexIndex: number;
  isNear: boolean;
}

export interface PmxSoftBody {
  index: number;
  name: string;
  nameE: string;
  shape: SoftBodyShapeName;
  materialIndex: number;
  group: number;
  nonCollisionMask: number;
  flags: number;
  bLinkDistance: number;
  clusterCount: number;
  totalMass: number;
  margin: number;
  aeroModel: number;
  config: Record<string, number>;
  cluster: Record<string, number>;
  iterations: Record<string, number>;
  materialParams: Record<string, number>;
  anchors: PmxSoftBodyAnchor[];
  pins: number[];
}

export interface PmxModel {
  filePath?: string;
  header: PmxHeader;
  modelInfo: PmxModelInfo;
  vertices: PmxVertex[];
  faces: PmxFace[];
  textures: string[];
  materials: PmxMaterial[];
  bones: PmxBone[];
  morphs: PmxMorph[];
  displayFrames: PmxDisplayFrame[];
  bodies: PmxRigidBody[];
  joints: PmxJoint[];
  softBodies: PmxSoftBody[];
}

const WEIGHT_TYPES: WeightTypeName[] = ["BDEF1", "BDEF2", "BDEF4", "SDEF", "QDEF"];
const SPHERE_MODES: SphereModeName[] = ["none", "mul", "add", "subtex"];
const PANEL_NAMES: MorphPanelName[] = ["system", "eyebrow", "eye", "lip", "other"];
const MORPH_KINDS: MorphKindName[] = [
  "group",
  "vertex",
  "bone",
  "uv",
  "uva1",
  "uva2",
  "uva3",
  "uva4",
  "material",
  "flip",
  "impulse",
];
const BODY_SHAPES: BodyShapeName[] = ["sphere", "box", "capsule"];
const BODY_MODES: BodyModeName[] = ["Static", "Dynamic", "DynamicWithBone"];

class BinaryReader {
  private readonly view: DataView;
  private readonly buf: Buffer;
  offset = 0;

  constructor(buf: Buffer) {
    this.buf = buf;
    this.view = new DataView(buf.buffer, buf.byteOffset, buf.byteLength);
  }

  get remaining(): number {
    return this.buf.byteLength - this.offset;
  }

  private ensure(bytes: number): void {
    if (this.offset + bytes > this.buf.byteLength) {
      throw new Error(`Unexpected EOF reading PMX at byte ${this.offset} (needed ${bytes}, remaining ${this.remaining})`);
    }
  }

  u8(): number {
    this.ensure(1);
    const v = this.view.getUint8(this.offset);
    this.offset += 1;
    return v;
  }

  i8(): number {
    this.ensure(1);
    const v = this.view.getInt8(this.offset);
    this.offset += 1;
    return v;
  }

  u16(): number {
    this.ensure(2);
    const v = this.view.getUint16(this.offset, true);
    this.offset += 2;
    return v;
  }

  i16(): number {
    this.ensure(2);
    const v = this.view.getInt16(this.offset, true);
    this.offset += 2;
    return v;
  }

  i32(): number {
    this.ensure(4);
    const v = this.view.getInt32(this.offset, true);
    this.offset += 4;
    return v;
  }

  f32(): number {
    this.ensure(4);
    const v = this.view.getFloat32(this.offset, true);
    this.offset += 4;
    return v;
  }

  vec2(): Vec2 {
    return [this.f32(), this.f32()];
  }

  vec3(): Vec3 {
    return [this.f32(), this.f32(), this.f32()];
  }

  vec4(): Vec4 {
    return [this.f32(), this.f32(), this.f32(), this.f32()];
  }

  bytes(len: number): Buffer {
    this.ensure(len);
    const slice = this.buf.subarray(this.offset, this.offset + len);
    this.offset += len;
    return slice;
  }

  text(encoding: "UTF16" | "UTF8"): string {
    const byteLen = this.i32();
    if (byteLen < 0) throw new Error(`Invalid PMX string byte length ${byteLen} at offset ${this.offset - 4}`);
    if (byteLen === 0) return "";
    const slice = this.bytes(byteLen);
    return encoding === "UTF16" ? slice.toString("utf16le") : slice.toString("utf8");
  }

  vertexIndex(size: number): number {
    if (size === 1) return this.u8();
    if (size === 2) return this.u16();
    if (size === 4) return this.i32();
    throw new Error(`Invalid PMX vertex index size: ${size}`);
  }

  signedIndex(size: number): number {
    if (size === 1) return this.i8();
    if (size === 2) return this.i16();
    if (size === 4) return this.i32();
    throw new Error(`Invalid PMX signed index size: ${size}`);
  }
}

export function parsePmxBuffer(buffer: Buffer, filePath?: string): PmxModel {
  const r = new BinaryReader(buffer);

  // 1. Header
  const sig = r.bytes(4).toString("ascii");
  if (sig !== "PMX ") {
    throw new Error(`Invalid PMX signature '${sig}' (expected 'PMX ')`);
  }
  const versionRaw = r.f32();
  const version = Math.round(versionRaw * 10) / 10;
  if (version < 2.0 || version > 2.15) {
    throw new Error(`Unsupported PMX version ${versionRaw}`);
  }

  const globalsCount = r.u8();
  const globals = r.bytes(globalsCount);
  if (globalsCount < 8) {
    throw new Error(`Invalid PMX globals length ${globalsCount} (expected >= 8)`);
  }

  const encoding: "UTF16" | "UTF8" = globals[0] === 1 ? "UTF8" : "UTF16";
  const header: PmxHeader = {
    version,
    encoding,
    uvaCount: globals[1],
    vertexIndexSize: globals[2],
    textureIndexSize: globals[3],
    materialIndexSize: globals[4],
    boneIndexSize: globals[5],
    morphIndexSize: globals[6],
    bodyIndexSize: globals[7],
  };

  // 2. Model Info
  const modelInfo: PmxModelInfo = {
    name: r.text(encoding),
    nameE: r.text(encoding),
    comment: r.text(encoding),
    commentE: r.text(encoding),
  };

  // 3. Vertices
  const vertexCount = r.i32();
  const vertices: PmxVertex[] = new Array(vertexCount);
  for (let i = 0; i < vertexCount; i++) {
    const position = r.vec3();
    const normal = r.vec3();
    const uv = r.vec2();
    const uva: Vec4[] = [];
    for (let u = 0; u < header.uvaCount; u++) {
      uva.push(r.vec4());
    }
    const wt = r.u8();
    const weightType: WeightTypeName = WEIGHT_TYPES[wt] ?? "BDEF1";
    let bones: number[];
    let weights: number[];
    let sdefC: Vec3 | undefined;
    let sdefR0: Vec3 | undefined;
    let sdefR1: Vec3 | undefined;

    if (wt === 0) {
      // BDEF1
      bones = [r.signedIndex(header.boneIndexSize)];
      weights = [1.0];
    } else if (wt === 1) {
      // BDEF2
      const b0 = r.signedIndex(header.boneIndexSize);
      const b1 = r.signedIndex(header.boneIndexSize);
      const w0 = r.f32();
      bones = [b0, b1];
      weights = [w0, 1.0 - w0];
    } else if (wt === 2 || wt === 4) {
      // BDEF4 or QDEF
      bones = [
        r.signedIndex(header.boneIndexSize),
        r.signedIndex(header.boneIndexSize),
        r.signedIndex(header.boneIndexSize),
        r.signedIndex(header.boneIndexSize),
      ];
      weights = [r.f32(), r.f32(), r.f32(), r.f32()];
    } else if (wt === 3) {
      // SDEF
      const b0 = r.signedIndex(header.boneIndexSize);
      const b1 = r.signedIndex(header.boneIndexSize);
      const w0 = r.f32();
      sdefC = r.vec3();
      sdefR0 = r.vec3();
      sdefR1 = r.vec3();
      bones = [b0, b1];
      weights = [w0, 1.0 - w0];
    } else {
      throw new Error(`Unsupported vertex weight type ${wt} at vertex ${i}`);
    }
    const edgeScale = r.f32();

    vertices[i] = {
      index: i,
      position,
      normal,
      uv,
      uva,
      weightType,
      bones,
      weights,
      ...(sdefC ? { sdefC, sdefR0, sdefR1 } : {}),
      edgeScale,
    };
  }

  // 4. Surfaces / Faces
  const surfaceIndexCount = r.i32();
  const faceCount = Math.floor(surfaceIndexCount / 3);
  const faces: PmxFace[] = new Array(faceCount);
  for (let i = 0; i < faceCount; i++) {
    faces[i] = {
      index: i,
      materialIndex: -1,
      v1: r.vertexIndex(header.vertexIndexSize),
      v2: r.vertexIndex(header.vertexIndexSize),
      v3: r.vertexIndex(header.vertexIndexSize),
    };
  }
  const trailingIndices = surfaceIndexCount % 3;
  for (let i = 0; i < trailingIndices; i++) {
    r.vertexIndex(header.vertexIndexSize);
  }

  // 5. Textures
  const textureCount = r.i32();
  const textures: string[] = new Array(textureCount);
  for (let i = 0; i < textureCount; i++) {
    textures[i] = r.text(encoding);
  }

  // 6. Materials
  const materialCount = r.i32();
  const materials: PmxMaterial[] = new Array(materialCount);
  let faceCursor = 0;
  for (let i = 0; i < materialCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const diffuse = r.vec4();
    const specular = r.vec3();
    const power = r.f32();
    const ambient = r.vec3();
    const drawFlags = r.u8();
    const edgeColor = r.vec4();
    const edgeSize = r.f32();
    const texIndex = r.signedIndex(header.textureIndexSize);
    const sphereIndex = r.signedIndex(header.textureIndexSize);
    const sphereModeId = r.u8();
    const toonShare = r.u8() !== 0;
    const toonIndex = toonShare ? r.u8() : r.signedIndex(header.textureIndexSize);
    const memo = r.text(encoding);
    const matVertexIndexCount = r.i32();
    const matFaceCount = Math.floor(matVertexIndexCount / 3);

    const tex = texIndex >= 0 && texIndex < textures.length ? textures[texIndex] : "";
    const sphere = sphereIndex >= 0 && sphereIndex < textures.length ? textures[sphereIndex] : "";
    const toon = toonShare
      ? `toon${String(toonIndex + 1).padStart(2, "0")}.bmp`
      : toonIndex >= 0 && toonIndex < textures.length
        ? textures[toonIndex]
        : "";

    const pointDraw = (drawFlags & 0x40) !== 0;
    const lineDraw = (drawFlags & 0x80) !== 0;
    const primitiveType: "Triangle" | "Point" | "Line" = pointDraw ? "Point" : lineDraw ? "Line" : "Triangle";

    const faceStart = faceCursor;
    for (let f = 0; f < matFaceCount && faceCursor < faces.length; f++, faceCursor++) {
      faces[faceCursor].materialIndex = i;
    }

    materials[i] = {
      index: i,
      name,
      nameE,
      diffuse,
      specular,
      power,
      ambient,
      drawFlags,
      bothDraw: (drawFlags & 0x01) !== 0,
      groundShadow: (drawFlags & 0x02) !== 0,
      selfShadowMap: (drawFlags & 0x04) !== 0,
      selfShadow: (drawFlags & 0x08) !== 0,
      edge: (drawFlags & 0x10) !== 0,
      vertexColor: (drawFlags & 0x20) !== 0,
      pointDraw,
      lineDraw,
      primitiveType,
      edgeColor,
      edgeSize,
      texIndex,
      tex,
      sphereIndex,
      sphere,
      sphereMode: SPHERE_MODES[sphereModeId] ?? "none",
      toonShare,
      toonIndex,
      toon,
      memo,
      faceStart,
      faceCount: matFaceCount,
    };
  }

  // 7. Bones
  const boneCount = r.i32();
  const bones: PmxBone[] = new Array(boneCount);
  for (let i = 0; i < boneCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const position = r.vec3();
    const parentIndex = r.signedIndex(header.boneIndexSize);
    const level = r.i32();
    const flags = r.u16();

    const toBone = (flags & 0x0001) !== 0;
    const toBoneIndex = toBone ? r.signedIndex(header.boneIndexSize) : undefined;
    const toOffset = toBone ? undefined : r.vec3();

    const canRotate = (flags & 0x0002) !== 0;
    const canMove = (flags & 0x0004) !== 0;
    const visible = (flags & 0x0008) !== 0;
    const controllable = (flags & 0x0010) !== 0;
    const isIK = (flags & 0x0020) !== 0;
    const localAppend = (flags & 0x0080) !== 0;
    const appendRotate = (flags & 0x0100) !== 0;
    const appendMove = (flags & 0x0200) !== 0;
    const fixAxis = (flags & 0x0400) !== 0;
    const localAxis = (flags & 0x0800) !== 0;
    const afterPhysics = (flags & 0x1000) !== 0;
    const externalParent = (flags & 0x2000) !== 0;

    let appendParentIndex = -1;
    let appendRatio = 0;
    if (appendRotate || appendMove) {
      appendParentIndex = r.signedIndex(header.boneIndexSize);
      appendRatio = r.f32();
    }

    const axis = fixAxis ? r.vec3() : undefined;
    const localX = localAxis ? r.vec3() : undefined;
    const localZ = localAxis ? r.vec3() : undefined;
    const externalKey = externalParent ? r.i32() : undefined;

    let ik: PmxBoneIK | undefined;
    if (isIK) {
      const targetIndex = r.signedIndex(header.boneIndexSize);
      const loopCount = r.i32();
      const angleLimit = r.f32();
      const linkCount = r.i32();
      const links: PmxIKLink[] = new Array(linkCount);
      for (let l = 0; l < linkCount; l++) {
        const boneIndex = r.signedIndex(header.boneIndexSize);
        const hasLimit = r.u8() !== 0;
        const low = hasLimit ? r.vec3() : undefined;
        const high = hasLimit ? r.vec3() : undefined;
        links[l] = { boneIndex, hasLimit, ...(hasLimit ? { low, high } : {}) };
      }
      ik = { targetIndex, loopCount, angleLimit, links };
    }

    bones[i] = {
      index: i,
      name,
      nameE,
      position,
      parentIndex,
      level,
      flags,
      toBone,
      ...(toBone ? { toBoneIndex } : { toOffset }),
      canRotate,
      canMove,
      visible,
      controllable,
      isIK,
      localAppend,
      appendRotate,
      appendMove,
      fixAxis,
      localAxis,
      afterPhysics,
      externalParent,
      appendParentIndex,
      appendRatio,
      ...(axis ? { axis } : {}),
      ...(localX ? { localX, localZ } : {}),
      ...(externalKey !== undefined ? { externalKey } : {}),
      ...(ik ? { ik } : {}),
    };
  }

  // 8. Morphs
  const morphCount = r.i32();
  const morphs: PmxMorph[] = new Array(morphCount);
  for (let i = 0; i < morphCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const panelId = r.u8();
    const kindId = r.u8();
    const offsetCount = r.i32();
    const kind: MorphKindName = MORPH_KINDS[kindId] ?? "vertex";
    const offsets: PmxMorphOffset[] = new Array(offsetCount);

    for (let o = 0; o < offsetCount; o++) {
      if (kindId === 0) {
        offsets[o] = { type: "group", morphIndex: r.signedIndex(header.morphIndexSize), weight: r.f32() };
      } else if (kindId === 1) {
        offsets[o] = { type: "vertex", vertexIndex: r.vertexIndex(header.vertexIndexSize), offset: r.vec3() };
      } else if (kindId === 2) {
        offsets[o] = {
          type: "bone",
          boneIndex: r.signedIndex(header.boneIndexSize),
          translation: r.vec3(),
          rotation: r.vec4(),
        };
      } else if (kindId >= 3 && kindId <= 7) {
        offsets[o] = { type: "uv", vertexIndex: r.vertexIndex(header.vertexIndexSize), offset: r.vec4() };
      } else if (kindId === 8) {
        offsets[o] = {
          type: "material",
          materialIndex: r.signedIndex(header.materialIndexSize),
          op: r.u8(),
          diffuse: r.vec4(),
          specular: r.vec3(),
          power: r.f32(),
          ambient: r.vec3(),
          edgeColor: r.vec4(),
          edgeSize: r.f32(),
          texCoeff: r.vec4(),
          sphereCoeff: r.vec4(),
          toonCoeff: r.vec4(),
        };
      } else if (kindId === 9) {
        offsets[o] = { type: "flip", morphIndex: r.signedIndex(header.morphIndexSize), weight: r.f32() };
      } else if (kindId === 10) {
        offsets[o] = {
          type: "impulse",
          bodyIndex: r.signedIndex(header.bodyIndexSize),
          isLocal: r.u8() !== 0,
          velocity: r.vec3(),
          torque: r.vec3(),
        };
      } else {
        throw new Error(`Unsupported morph kind ${kindId} at morph ${i}`);
      }
    }

    morphs[i] = {
      index: i,
      name,
      nameE,
      panelId,
      panel: PANEL_NAMES[panelId] ?? "other",
      kindId,
      kind,
      offsets,
    };
  }

  // 9. Display Frames
  const displayCount = r.i32();
  const displayFrames: PmxDisplayFrame[] = new Array(displayCount);
  for (let i = 0; i < displayCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const isSpecial = r.u8() !== 0;
    const itemCount = r.i32();
    const items: PmxDisplayItem[] = new Array(itemCount);
    for (let j = 0; j < itemCount; j++) {
      const itemType = r.u8();
      if (itemType === 0) {
        items[j] = { type: "bone", index: r.signedIndex(header.boneIndexSize) };
      } else {
        items[j] = { type: "morph", index: r.signedIndex(header.morphIndexSize) };
      }
    }
    displayFrames[i] = { index: i, name, nameE, isSpecial, items };
  }

  // 10. Rigid Bodies
  const bodyCount = r.i32();
  const bodies: PmxRigidBody[] = new Array(bodyCount);
  for (let i = 0; i < bodyCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const boneIndex = r.signedIndex(header.boneIndexSize);
    const group = r.u8();
    const nonCollisionMask = r.u16();
    const shapeId = r.u8();
    const size = r.vec3();
    const position = r.vec3();
    const rotation = r.vec3();
    const mass = r.f32();
    const linearDamping = r.f32();
    const angularDamping = r.f32();
    const restitution = r.f32();
    const friction = r.f32();
    const modeId = r.u8();

    bodies[i] = {
      index: i,
      name,
      nameE,
      boneIndex,
      group,
      nonCollisionMask,
      boxKind: BODY_SHAPES[shapeId] ?? "sphere",
      size,
      position,
      rotation,
      mass,
      linearDamping,
      angularDamping,
      restitution,
      friction,
      mode: BODY_MODES[modeId] ?? "Static",
    };
  }

  // 11. Joints
  const jointCount = r.i32();
  const joints: PmxJoint[] = new Array(jointCount);
  for (let i = 0; i < jointCount; i++) {
    const name = r.text(encoding);
    const nameE = r.text(encoding);
    const kind = r.u8();
    const bodyA = r.signedIndex(header.bodyIndexSize);
    const bodyB = r.signedIndex(header.bodyIndexSize);
    const position = r.vec3();
    const rotation = r.vec3();
    const limitMoveLow = r.vec3();
    const limitMoveHigh = r.vec3();
    const limitAngleLow = r.vec3();
    const limitAngleHigh = r.vec3();
    const springMove = r.vec3();
    const springRotate = r.vec3();

    joints[i] = {
      index: i,
      name,
      nameE,
      kind,
      bodyA,
      bodyB,
      position,
      rotation,
      limitMoveLow,
      limitMoveHigh,
      limitAngleLow,
      limitAngleHigh,
      springMove,
      springRotate,
    };
  }

  // 12. Soft Bodies (PMX 2.1 optional section)
  const softBodies: PmxSoftBody[] = [];
  if (version >= 2.1 && r.remaining >= 4) {
    const sbCount = r.i32();
    for (let i = 0; i < sbCount; i++) {
      const name = r.text(encoding);
      const nameE = r.text(encoding);
      const shapeId = r.u8();
      const materialIndex = r.signedIndex(header.materialIndexSize);
      const group = r.u8();
      const nonCollisionMask = r.u16();
      const flags = r.u8();
      const bLinkDistance = r.i32();
      const clusterCount = r.i32();
      const totalMass = r.f32();
      const margin = r.f32();
      const aeroModel = r.i32();
      const config = {
        VCF: r.f32(),
        DP: r.f32(),
        DG: r.f32(),
        LF: r.f32(),
        PR: r.f32(),
        VC: r.f32(),
        DF: r.f32(),
        MT: r.f32(),
        CHR: r.f32(),
        KHR: r.f32(),
        SHR: r.f32(),
        AHR: r.f32(),
      };
      const cluster = {
        SRHR_CL: r.f32(),
        SKHR_CL: r.f32(),
        SSHR_CL: r.f32(),
        SR_SPLT_CL: r.f32(),
        SK_SPLT_CL: r.f32(),
        SS_SPLT_CL: r.f32(),
      };
      const iterations = {
        V_IT: r.i32(),
        P_IT: r.i32(),
        D_IT: r.i32(),
        C_IT: r.i32(),
      };
      const materialParams = {
        LST: r.f32(),
        AST: r.f32(),
        VST: r.f32(),
      };
      const anchorCount = r.i32();
      const anchors: PmxSoftBodyAnchor[] = new Array(anchorCount);
      for (let a = 0; a < anchorCount; a++) {
        anchors[a] = {
          bodyIndex: r.signedIndex(header.bodyIndexSize),
          vertexIndex: r.vertexIndex(header.vertexIndexSize),
          isNear: r.u8() !== 0,
        };
      }
      const pinCount = r.i32();
      const pins: number[] = new Array(pinCount);
      for (let p = 0; p < pinCount; p++) {
        pins[p] = r.vertexIndex(header.vertexIndexSize);
      }

      softBodies.push({
        index: i,
        name,
        nameE,
        shape: shapeId === 1 ? "Rope" : "TriMesh",
        materialIndex,
        group,
        nonCollisionMask,
        flags,
        bLinkDistance,
        clusterCount,
        totalMass,
        margin,
        aeroModel,
        config,
        cluster,
        iterations,
        materialParams,
        anchors,
        pins,
      });
    }
  }

  return {
    filePath,
    header,
    modelInfo,
    vertices,
    faces,
    textures,
    materials,
    bones,
    morphs,
    displayFrames,
    bodies,
    joints,
    softBodies,
  };
}

interface CacheEntry {
  mtimeMs: number;
  size: number;
  model: PmxModel;
}

const fileCache = new Map<string, CacheEntry>();

export function parsePmxFile(filePath: string): PmxModel {
  const resolved = path.resolve(filePath);
  const stat = fs.statSync(resolved);
  const cached = fileCache.get(resolved);
  if (cached && cached.mtimeMs === stat.mtimeMs && cached.size === stat.size) {
    return cached.model;
  }
  const buf = fs.readFileSync(resolved);
  const model = parsePmxBuffer(buf, resolved);
  if (fileCache.size >= 8) {
    const oldestKey = fileCache.keys().next().value;
    if (oldestKey) fileCache.delete(oldestKey);
  }
  fileCache.set(resolved, { mtimeMs: stat.mtimeMs, size: stat.size, model });
  return model;
}
