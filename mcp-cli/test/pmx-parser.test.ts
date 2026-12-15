import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { parsePmxBuffer } from "../src/pmx/parser.js";
import { executeOfflineQueryOnModel, runOfflineQuery } from "../src/pmx/queryEngine.js";
import { runCli } from "../src/cli.js";
import { buildSyntheticPmx21 } from "./helpers/pmxBuilder.js";

test("parsePmxBuffer parses UTF-16LE and UTF-8 with index sizes 1, 2, and 4", () => {
  for (const encoding of ["UTF16", "UTF8"] as const) {
    for (const indexSize of [1, 2, 4] as const) {
      const buf = buildSyntheticPmx21({ encoding, indexSize });
      const model = parsePmxBuffer(buf);

      assert.equal(model.header.version, 2.1);
      assert.equal(model.header.encoding, encoding);
      assert.equal(model.header.uvaCount, 1);
      assert.equal(model.modelInfo.name, "テストモデル");
      assert.equal(model.modelInfo.nameE, "TestModel");

      assert.equal(model.vertices.length, 6);
      assert.equal(model.vertices[0].weightType, "BDEF1");
      assert.equal(model.vertices[1].weightType, "BDEF2");
      assert.equal(model.vertices[2].weightType, "BDEF4");
      assert.equal(model.vertices[3].weightType, "SDEF");
      assert.ok(model.vertices[3].sdefC);
      assert.equal(model.vertices[4].weightType, "QDEF");

      assert.equal(model.faces.length, 3);
      assert.equal(model.materials.length, 2);
      assert.equal(model.bones.length, 5);
      assert.equal(model.bones[3].isIK, true);
      assert.equal(model.bones[3].ik?.links.length, 1);
      assert.equal(model.morphs.length, 4);
      assert.equal(model.displayFrames.length, 3);
      assert.equal(model.bodies.length, 3);
      assert.equal(model.joints.length, 2);
      assert.equal(model.softBodies.length, 1);
      assert.equal(model.softBodies[0].anchors.length, 1);
      assert.equal(model.softBodies[0].pins.length, 2);
    }
  }
});

test("offline L0, L1, L2, and L3 queries run with full schema parity", () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-agent-test-"));
  const pmxPath = path.join(tmpDir, "fixture.pmx");
  fs.writeFileSync(pmxPath, buildSyntheticPmx21());
  fs.writeFileSync(path.join(tmpDir, "body.png"), Buffer.from([137, 80, 78, 71]));
  fs.writeFileSync(path.join(tmpDir, "unused_extra.png"), Buffer.from([137, 80, 78, 71]));

  try {
    // L0: snapshot
    const snap = runOfflineQuery(pmxPath, "snapshot").data as Record<string, unknown>;
    assert.equal(snap.source, "file");
    assert.equal(snap.version, 2.1);
    const counts = snap.counts as Record<string, number>;
    assert.equal(counts.vertices, 6);
    assert.equal(counts.faces, 3);
    assert.equal(counts.materials, 2);
    assert.equal(counts.bones, 5);
    assert.equal(counts.morphs, 4);
    assert.equal(counts.displayFrames, 1); // excludes system Root & Exp frames to match live pmx.Node.Count
    assert.equal(counts.bodies, 3);
    assert.equal(counts.joints, 2);
    assert.equal(counts.softBodies, 1);

    // L1: bone_tree (outline & tree)
    const btOutline = runOfflineQuery(pmxPath, "bone_tree", { format: "outline" }).data as Record<string, unknown>;
    assert.equal(btOutline.format, "outline");
    assert.equal(btOutline.totalBones, 5);
    assert.equal(btOutline.shownBones, 5);
    assert.equal("shownCount" in btOutline, false);
    assert.ok(String(btOutline.outline).includes("[0] 全ての親 (R,T,V,C)"));
    assert.ok(String(btOutline.outline).includes("[3] 左足ＩＫ (R,T,V,C,IK)"));
    assert.ok(String(btOutline.outline).includes("[4] 髪先 (R,V,AP)"));

    const btTree = runOfflineQuery(pmxPath, "bone_tree", { format: "tree", rootBone: "頭" }).data as Record<string, unknown>;
    assert.equal(btTree.format, "tree");
    assert.equal(btTree.shownBones, 2);
    const treeArr = btTree.roots as Array<{
      name: string;
      parentIndex: number;
      depth: number;
      position: number[];
      flags?: string;
      children: Array<{ name: string; depth: number; flags?: string }>;
    }>;
    assert.equal(treeArr[0].name, "頭");
    assert.equal(treeArr[0].depth, 0);
    assert.equal(treeArr[0].flags, "R,V,C");
    assert.equal(treeArr[0].children[0].name, "髪先");
    assert.equal(treeArr[0].children[0].depth, 1);
    assert.equal(treeArr[0].children[0].flags, "R,V,AP");

    // L1: materials
    const mats = runOfflineQuery(pmxPath, "materials").data as { total: number; items: Array<{ name: string; faceCount: number }> };
    assert.equal(mats.total, 2);
    assert.equal(mats.items[0].name, "体");
    assert.equal(mats.items[1].faceCount, 2);

    // L1: morphs
    const morphs = runOfflineQuery(pmxPath, "morphs", { groupBy: "kind" }).data as { total: number; groups: Record<string, unknown[]> };
    assert.equal(morphs.total, 4);
    assert.equal(morphs.groups.vertex.length, 1);
    assert.equal(morphs.groups.group.length, 1);

    // L1: display_frames
    const dfs = runOfflineQuery(pmxPath, "display_frames").data as { rootNode: { name: string }; expressionNode: { name: string }; nodes: unknown[] };
    assert.equal(dfs.rootNode.name, "Root");
    assert.equal(dfs.expressionNode.name, "表情");
    assert.equal(dfs.nodes.length, 1);

    // L1: physics
    const phys = runOfflineQuery(pmxPath, "physics").data as { bodyCount: number; jointCount: number; softBodyCount: number; bodiesByMode: Record<string, number> };
    assert.equal(phys.bodyCount, 3);
    assert.equal(phys.jointCount, 2);
    assert.equal(phys.softBodyCount, 1);
    assert.equal(phys.bodiesByMode.Static, 1);
    assert.equal(phys.bodiesByMode.Dynamic, 1);
    assert.equal(phys.bodiesByMode.DynamicWithBone, 1);

    // L2: search across all 9 entity types
    const sVertSdef = runOfflineQuery(pmxPath, "search", { entity: "vertex", weightType: "SDEF", detail: "full" }).data as { total: number; items: Array<{ index: number; sdefC?: number[] }> };
    assert.equal(sVertSdef.total, 1);
    assert.equal(sVertSdef.items[0].index, 3);
    assert.ok(Array.isArray(sVertSdef.items[0].sdefC));

    const sFaceMat = runOfflineQuery(pmxPath, "search", { entity: "face", material: "Hair" }).data as { total: number };
    assert.equal(sFaceMat.total, 2);

    const sMatBoth = runOfflineQuery(pmxPath, "search", { entity: "material", bothDraw: true }).data as { total: number };
    assert.equal(sMatBoth.total, 1);

    const sBoneIk = runOfflineQuery(pmxPath, "search", { entity: "bone", hasIK: true, detail: "full" }).data as { total: number; items: Array<{ name: string }> };
    assert.equal(sBoneIk.total, 1);
    assert.equal(sBoneIk.items[0].name, "左足ＩＫ");

    const sMorph = runOfflineQuery(pmxPath, "search", { entity: "morph", morphKind: "bone" }).data as { total: number };
    assert.equal(sMorph.total, 1);

    const sDisplay = runOfflineQuery(pmxPath, "search", { entity: "display", name: "Hair" }).data as { total: number };
    assert.equal(sDisplay.total, 1);

    const sBody = runOfflineQuery(pmxPath, "search", { entity: "body", bodyMode: "Dynamic" }).data as { total: number };
    assert.equal(sBody.total, 1);

    const sJoint = runOfflineQuery(pmxPath, "search", { entity: "joint", regex: "Orphan" }).data as { total: number };
    assert.equal(sJoint.total, 1);

    const sSoft = runOfflineQuery(pmxPath, "search", { entity: "softbody", detail: "full" }).data as { total: number; items: Array<{ name: string }> };
    assert.equal(sSoft.total, 1);
    assert.equal(sSoft.items[0].name, "髪ソフト");

    // L3: bounds
    const boundsMat = runOfflineQuery(pmxPath, "bounds", { groupBy: "material" }).data as { groups: Array<{ name: string; vertexCount: number }> };
    assert.equal(boundsMat.groups.length, 2);
    assert.equal(boundsMat.groups[0].vertexCount, 3);

    const boundsBone = runOfflineQuery(pmxPath, "bounds", { groupBy: "bone", target: "髪先" }).data as { groups: Array<{ vertexCount: number }> };
    assert.equal(boundsBone.groups[0].vertexCount, 3);

    // L3: weights
    const wUnnorm = runOfflineQuery(pmxPath, "weights", { mode: "unnormalized" }).data as { unnormalizedCount: number; samples: Array<{ index: number }> };
    assert.equal(wUnnorm.unnormalizedCount, 1);
    assert.equal(wUnnorm.samples[0].index, 5);

    const wByBone = runOfflineQuery(pmxPath, "weights", { mode: "by_bone", target: "髪先" }).data as {
      boneIndex: number;
      boneName: string;
      affectedVertexCount: number;
      materials: Array<{ materialIndex: number; materialName: string; vertexCount: number }>;
      sampleVertexIndices: number[];
    };
    assert.equal(wByBone.boneIndex, 4);
    assert.equal(wByBone.boneName, "髪先");
    assert.equal(wByBone.affectedVertexCount, 3);
    assert.ok(Array.isArray(wByBone.materials));
    assert.ok(Array.isArray(wByBone.sampleVertexIndices));

    const wByMat = runOfflineQuery(pmxPath, "weights", { mode: "by_material", target: "Hair" }).data as {
      materialIndex: number;
      materialName: string;
      vertexCount: number;
      drivingBoneCount: number;
      drivingBones: Array<{ boneIndex: number; boneName: string; vertexCount: number; weightSum: number }>;
    };
    assert.equal(wByMat.materialIndex, 1);
    assert.equal(wByMat.materialName, "髪");
    assert.equal(wByMat.vertexCount, 3);
    assert.equal(wByMat.drivingBoneCount, wByMat.drivingBones.length);
    assert.ok(wByMat.drivingBones.some((b) => b.boneIndex === 4 && b.boneName === "髪先"));

    // L3: morph_impact
    const mi = runOfflineQuery(pmxPath, "morph_impact", { morph: "笑い" }).data as {
      offsetCount: number;
      affectedVertices: number;
      affectedBones: number;
      affectedMaterialsCount: number;
      affectedGroups: number;
      affectedBodies: number;
      displacement: { min: number; max: number; mean: number; p95: number };
      materials: Array<{ index: number; name: string }>;
    };
    assert.equal(mi.offsetCount, 2);
    assert.equal(mi.affectedVertices, 2);
    assert.equal(mi.affectedBones, 0);
    assert.equal(mi.affectedMaterialsCount, 1);
    assert.equal(mi.affectedGroups, 0);
    assert.equal(mi.affectedBodies, 0);
    assert.ok(Math.abs(mi.displacement.max - 0.5) < 1e-4);
    assert.equal(mi.materials[0].name, "髪");
    assert.equal("displacementStats" in mi, false);
    assert.equal("affectedCounts" in mi, false);
    assert.equal("affectedMaterials" in mi, false);

    const miSummary = runOfflineQuery(pmxPath, "morph_impact", { limit: 2 }).data as {
      totalMorphs: number;
      returned: number;
      items: unknown[];
    };
    assert.equal(miSummary.totalMorphs, 4);
    assert.equal(miSummary.returned, 2);
    assert.equal(miSummary.items.length, 2);

    // L3: physics_graph
    const pg = runOfflineQuery(pmxPath, "physics_graph").data as { chainCount: number; orphanBodies: unknown[]; orphanJoints: unknown[] };
    assert.equal(pg.chainCount, 2); // {Body0,Body1} and {Body2}
    assert.equal(pg.orphanBodies.length, 1);
    assert.equal(pg.orphanJoints.length, 1);

    // L3: assets
    const assets = runOfflineQuery(pmxPath, "assets", { scanUnused: true }).data as {
      totalReferenced: number;
      missingCount: number;
      unusedCount: number;
      unusedFiles: string[];
    };
    assert.equal(assets.totalReferenced, 2);
    assert.equal(assets.missingCount, 1);
    assert.equal(assets.unusedCount, 1);
    assert.equal(assets.unusedFiles[0], "unused_extra.png");

    // L3: diagnostics
    const diag = runOfflineQuery(pmxPath, "diagnostics").data as { summary: { errors: number; warnings: number }; checks: Array<{ id: string }> };
    const ids = new Set(diag.checks.map((c) => c.id));
    assert.ok(ids.has("vertex_unnormalized_weight"));
    assert.ok(ids.has("face_degenerate"));
    assert.ok(ids.has("physics_orphan_body"));
    assert.ok(ids.has("physics_orphan_joint"));
    assert.ok(diag.summary.errors >= 1);
    assert.ok(diag.summary.warnings >= 3);

    // Direct model execution check
    const model = parsePmxBuffer(buildSyntheticPmx21());
    const direct = executeOfflineQueryOnModel(model, "snapshot");
    assert.equal((direct.data as Record<string, unknown>).version, 2.1);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Bug #1 regression: CLI --has-ik kebab-case flag normalization and offline hasIk/hasIK alias", async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-bug1-test-"));
  const pmxPath = path.join(tmpDir, "fixture.pmx");
  fs.writeFileSync(pmxPath, buildSyntheticPmx21());

  const run = async (args: string[]) => {
    const stdout: string[] = [];
    const stderr: string[] = [];
    const code = await runCli(args, {
      stdout: (s) => stdout.push(s),
      stderr: (s) => stderr.push(s),
    });
    return { code, stdout: stdout.join("\n"), stderr: stderr.join("\n") };
  };

  try {
    // CLI: --has-ik true should filter to ONLY the 1 IK bone (not all 5 bones)
    const cliIkTrue = await run(["query", "search", "bone", "--has-ik", "true", "--limit", "5", "--file", pmxPath]);
    assert.equal(cliIkTrue.code, 0, cliIkTrue.stderr);
    const ikTrueData = JSON.parse(cliIkTrue.stdout).data as { total: number; items: Array<{ index: number; name: string }> };
    assert.equal(ikTrueData.total, 1);
    assert.equal(ikTrueData.items[0].index, 3);
    assert.equal(ikTrueData.items[0].name, "左足ＩＫ");

    // CLI: --has-ik false and --no-has-ik should return the 4 non-IK bones
    const cliIkFalse = await run(["query", "search", "bone", "--has-ik", "false", "--file", pmxPath]);
    assert.equal(cliIkFalse.code, 0, cliIkFalse.stderr);
    assert.equal(JSON.parse(cliIkFalse.stdout).data.total, 4);

    const cliNoHasIk = await run(["query", "search", "bone", "--no-has-ik", "--file", pmxPath]);
    assert.equal(cliNoHasIk.code, 0, cliNoHasIk.stderr);
    assert.equal(JSON.parse(cliNoHasIk.stdout).data.total, 4);

    // CLI: --is-after-physics true should filter to ONLY HairTip
    const cliAfterPhy = await run(["query", "search", "bone", "--is-after-physics", "true", "--file", pmxPath]);
    assert.equal(cliAfterPhy.code, 0, cliAfterPhy.stderr);
    const afterPhyData = JSON.parse(cliAfterPhy.stdout).data as { total: number; items: Array<{ name: string }> };
    assert.equal(afterPhyData.total, 1);
    assert.equal(afterPhyData.items[0].name, "髪先");

    // Direct JS/MCP queryEngine call with lowercase-k `hasIk` alias
    const directAlias = runOfflineQuery(pmxPath, "search", { entity: "bone", hasIk: true }).data as {
      total: number;
      items: Array<{ name: string }>;
    };
    assert.equal(directAlias.total, 1);
    assert.equal(directAlias.items[0].name, "左足ＩＫ");
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Bug #2 regression: BDEF4 vertex with sub-threshold weights summing to 1.0 is NOT flagged unnormalized in by_material/by_selection", () => {
  const model = parsePmxBuffer(buildSyntheticPmx21());
  // Replace vertex 2 (in Material 0 "Body") with a BDEF4 vertex whose 3 small weights are each < minWeight (0.001)
  // yet together exceed eps (0.001) and sum cleanly to 1.0: 0.9985 + 0.0005 + 0.0005 + 0.0005 = 1.0
  model.vertices[2] = {
    ...model.vertices[2],
    weightType: "BDEF4",
    bones: [0, 1, 2, 3],
    weights: [0.9985, 0.0005, 0.0005, 0.0005],
  };

  // Material 0 has vertices 0, 1, 2 (all normalized to 1.0)
  const byMat = executeOfflineQueryOnModel(model, "weights", {
    mode: "by_material",
    target: 0,
    minWeight: 0.001,
    eps: 0.001,
  }).data as {
    unnormalizedCount: number;
    drivingBones: Array<{ boneIndex: number; boneName: string; vertexCount: number; weightSum: number }>;
  };
  assert.equal(byMat.unnormalizedCount, 0);
  // Bone 3 only had sub-threshold weight 0.0005 (< minWeight 0.001), so it should NOT appear in drivingBones
  assert.equal(byMat.drivingBones.some((b) => b.boneIndex === 3), false);

  // Entire model has only vertex 5 intentionally unnormalized (sum = 0.7) -> both unnormalized & by_selection must agree on 1
  const unnorm = executeOfflineQueryOnModel(model, "weights", { mode: "unnormalized", eps: 0.001 }).data as {
    unnormalizedCount: number;
  };
  const bySel = executeOfflineQueryOnModel(model, "weights", { mode: "by_selection", minWeight: 0.001, eps: 0.001 }).data as {
    unnormalizedCount: number;
  };
  assert.equal(unnorm.unnormalizedCount, 1);
  assert.equal(bySel.unnormalizedCount, 1);
});

test("Bug #4 regression: live-vs-offline schema parity across snapshot, weights, morph_impact, and bone_tree", () => {
  const model = parsePmxBuffer(buildSyntheticPmx21());

  // 1. snapshot.counts.displayFrames excludes system Root & Expression frames (matches pmx.Node.Count)
  const snap = executeOfflineQueryOnModel(model, "snapshot").data as {
    counts: { displayFrames: number };
    modelInfo: { commentELength: number };
  };
  assert.equal(model.displayFrames.length, 3);
  assert.equal(snap.counts.displayFrames, 1);
  assert.equal(snap.modelInfo.commentELength, model.modelInfo.commentE.length);

  // 2. weights.drivingBones matches C# key names (boneIndex/boneName, vertexCount, drivingBoneCount, materialIndex/materialName)
  const wMat = executeOfflineQueryOnModel(model, "weights", { mode: "by_material", target: 0 }).data as Record<string, unknown>;
  assert.equal(wMat.materialIndex, 0);
  assert.equal(wMat.materialName, "体");
  assert.equal(wMat.vertexCount, 3);
  assert.equal(typeof wMat.drivingBoneCount, "number");
  assert.equal("totalVertices" in wMat, false);
  const firstBone = (wMat.drivingBones as Array<Record<string, unknown>>)[0];
  assert.ok("boneIndex" in firstBone);
  assert.ok("boneName" in firstBone);
  assert.equal("index" in firstBone, false);
  assert.equal("name" in firstBone, false);

  // 3. morph_impact matches C# flat keys (displacement, affectedVertices/Bones/MaterialsCount/Groups/Bodies, materials)
  const impact = executeOfflineQueryOnModel(model, "morph_impact", { morph: 0 }).data as Record<string, unknown>;
  assert.ok("displacement" in impact);
  assert.ok("materials" in impact);
  assert.ok("affectedVertices" in impact);
  assert.ok("affectedBones" in impact);
  assert.ok("affectedMaterialsCount" in impact);
  assert.ok("affectedGroups" in impact);
  assert.ok("affectedBodies" in impact);
  assert.equal("displacementStats" in impact, false);
  assert.equal("affectedCounts" in impact, false);
  assert.equal("affectedMaterials" in impact, false);

  // 4. bone_tree matches C# keys (shownBones, roots) and flag parity (C for controllable, AP for afterPhysics)
  const btOutline = executeOfflineQueryOnModel(model, "bone_tree", { format: "outline" }).data as Record<string, unknown>;
  assert.equal(btOutline.shownBones, 5);
  assert.equal("shownCount" in btOutline, false);
  assert.ok(String(btOutline.outline).includes("(R,T,V,C)"));
  assert.ok(String(btOutline.outline).includes("(R,T,V,C,IK)"));
  assert.ok(String(btOutline.outline).includes("(R,V,AP)"));

  const btTree = executeOfflineQueryOnModel(model, "bone_tree", { format: "tree" }).data as Record<string, unknown>;
  assert.equal(btTree.shownBones, 5);
  assert.ok(Array.isArray(btTree.roots));
  assert.equal("tree" in btTree, false);
});

test("Bug #5 regression: physics_graph rootBone & single-body filtering scopes counts and reports cross-subtree joints", () => {
  const model = parsePmxBuffer(buildSyntheticPmx21());

  // 1. Unfiltered: full schema + modelTotals + collisionGroups array
  const full = executeOfflineQueryOnModel(model, "physics_graph").data as {
    filtered: boolean;
    bodyCount: number;
    totalBodies: number;
    jointCount: number;
    totalJoints: number;
    internalJointCount: number;
    crossSubtreeJointCount: number;
    crossSubtreeJoints: unknown[];
    modelTotals: { bodies: number; joints: number };
    chainCount: number;
    chains: Array<{ chainId: number; bodyCount: number; jointCount: number; boneCount: number; jointIndices: number[] }>;
    collisionGroups: Array<{ group: number; bodyCount: number; passMaskHex: string }>;
    orphanBodies: unknown[];
    orphanJoints: unknown[];
  };
  assert.equal(full.filtered, false);
  assert.equal(full.bodyCount, 3);
  assert.equal(full.totalBodies, 3);
  assert.equal(full.jointCount, 2);
  assert.equal(full.totalJoints, 2);
  assert.equal(full.internalJointCount, 1);
  assert.equal(full.crossSubtreeJointCount, 0);
  assert.deepEqual(full.modelTotals, { bodies: 3, joints: 2 });
  assert.equal(full.chainCount, 2);
  assert.equal(full.chains[0].chainId, 0);
  assert.equal(full.chains[1].chainId, 1);
  assert.equal(full.chains[0].boneCount, 2);
  assert.deepEqual(full.chains[0].jointIndices, [0]);
  assert.ok(Array.isArray(full.collisionGroups));
  const grp2 = full.collisionGroups.find((g) => g.group === 2);
  assert.ok(grp2);
  assert.equal(grp2!.passMaskHex, "0x0001"); // 0xfffe -> bit 0 is pass-through

  // 2. Filter by rootBone="髪先" (only Body 1 in subtree; Joint 0 crosses from Body 0; Joint 1 is orphan outside scope)
  const hairSub = executeOfflineQueryOnModel(model, "physics_graph", { rootBone: "髪先" }).data as {
    filtered: boolean;
    bodyCount: number;
    jointCount: number;
    internalJointCount: number;
    crossSubtreeJointCount: number;
    crossSubtreeJoints: Array<{ index: number; bodyA: number; bodyAInScope: boolean; bodyB: number; bodyBInScope: boolean }>;
    modelTotals: { bodies: number; joints: number };
    chainCount: number;
    chains: Array<{ bodyCount: number; bodies: Array<{ index: number }> }>;
    orphanBodies: unknown[];
    orphanJoints: unknown[];
  };
  assert.equal(hairSub.filtered, true);
  assert.equal(hairSub.bodyCount, 1);
  assert.equal(hairSub.internalJointCount, 0);
  assert.equal(hairSub.crossSubtreeJointCount, 1);
  assert.equal(hairSub.jointCount, 1);
  assert.equal(hairSub.crossSubtreeJoints[0].index, 0);
  assert.equal(hairSub.crossSubtreeJoints[0].bodyA, 0);
  assert.equal(hairSub.crossSubtreeJoints[0].bodyAInScope, false);
  assert.equal(hairSub.crossSubtreeJoints[0].bodyB, 1);
  assert.equal(hairSub.crossSubtreeJoints[0].bodyBInScope, true);
  assert.equal(hairSub.orphanBodies.length, 0);
  assert.equal(hairSub.orphanJoints.length, 0);
  assert.deepEqual(hairSub.modelTotals, { bodies: 3, joints: 2 });
  assert.equal(hairSub.chainCount, 1);
  assert.equal(hairSub.chains[0].bodyCount, 1);
  assert.equal(hairSub.chains[0].bodies[0].index, 1); // must NOT pull outside Body 0 into chain

  // 3. Filter by single Static body="頭剛体" (Body 0)
  const singleBody = executeOfflineQueryOnModel(model, "physics_graph", { body: "頭剛体" }).data as {
    filtered: boolean;
    bodyCount: number;
    jointCount: number;
    internalJointCount: number;
    crossSubtreeJointCount: number;
    orphanJoints: Array<{ index: number }>;
    chainCount: number;
  };
  assert.equal(singleBody.filtered, true);
  assert.equal(singleBody.bodyCount, 1);
  assert.equal(singleBody.internalJointCount, 0);
  assert.equal(singleBody.crossSubtreeJointCount, 1);
  assert.equal(singleBody.orphanJoints.length, 1);
  assert.equal(singleBody.orphanJoints[0].index, 1);
  assert.equal(singleBody.jointCount, 2); // 1 cross-subtree + 1 scoped orphan
  assert.equal(singleBody.chainCount, 1); // standalone Static body kept when explicit `body` filter is set

  // 4. Intersection of rootBone="髪先" and body="頭剛体" -> empty scope
  const emptyScope = executeOfflineQueryOnModel(model, "physics_graph", { rootBone: "髪先", body: "頭剛体" }).data as {
    filtered: boolean;
    bodyCount: number;
    jointCount: number;
    chainCount: number;
  };
  assert.equal(emptyScope.filtered, true);
  assert.equal(emptyScope.bodyCount, 0);
  assert.equal(emptyScope.jointCount, 0);
  assert.equal(emptyScope.chainCount, 0);
});

test("Bug #6 & Bug #1 regression: unified physics field names and double-precision degenerate face threshold (area <= 1e-10)", () => {
  const model = parsePmxBuffer(buildSyntheticPmx21());

  // 1. Unified rigid body fields (size, linearDamping, angularDamping, passGroupIndices, lowercase boxKind)
  const bodyFull = executeOfflineQueryOnModel(model, "search", { entity: "body", indices: [1], detail: "full" }).data as {
    items: Array<Record<string, unknown>>;
  };
  const b1 = bodyFull.items[0];
  assert.equal(b1.nameE, "HairDyn");
  assert.equal(b1.boneName, "髪先");
  assert.equal(b1.boxKind, "capsule");
  assert.ok(Array.isArray(b1.size));
  assert.equal("boxSize" in b1, false);
  assert.equal(b1.linearDamping, 0.6);
  assert.equal(b1.angularDamping, 0.6);
  assert.equal("positionDamping" in b1, false);
  assert.equal("rotationDamping" in b1, false);
  assert.equal(b1.nonCollisionMask, 0xfffe);
  assert.deepEqual(b1.passGroupIndices, [0]);

  // 2. Unified joint fields (string kind "Sp6DOF", bodyAName/bodyBName) in both search and physics
  const jointFull = executeOfflineQueryOnModel(model, "search", { entity: "joint", indices: [0], detail: "full" }).data as {
    items: Array<Record<string, unknown>>;
  };
  const j0 = jointFull.items[0];
  assert.equal(j0.nameE, "HairJoint");
  assert.equal(j0.kind, "Sp6DOF");
  assert.equal(j0.bodyAName, "頭剛体");
  assert.equal(j0.bodyBName, "髪剛体");

  const phys = executeOfflineQueryOnModel(model, "physics").data as { joints: Array<{ kind: string }> };
  assert.equal(phys.joints[0].kind, "Sp6DOF");

  // 3. Unified softbody fields
  const sbFull = executeOfflineQueryOnModel(model, "search", { entity: "softbody", detail: "full" }).data as {
    items: Array<Record<string, unknown>>;
  };
  const sb0 = sbFull.items[0];
  assert.equal(sb0.nameE, "HairSoft");
  assert.equal(sb0.materialName, "髪");
  assert.equal(sb0.aeroModel, 0);
  assert.deepEqual(sb0.passGroupIndices, []);

  // 4. Degenerate face threshold parity: area <= 1e-10 (no false positives on valid small triangles!)
  // Replace face 0 vertices with a tiny valid micro-triangle: base=1e-4, height=2e-5 -> area = 1e-9 (> 1e-10, valid!)
  model.vertices[0].position = [0, 0, 0];
  model.vertices[1].position = [1e-4, 0, 0];
  model.vertices[2].position = [0, 2e-5, 0];
  // Face 1: valid 1e-3 micro-triangle (area = 5e-7, previously false positive under C# 1e-12f)
  model.vertices[3].position = [0, 15, 0];
  model.vertices[4].position = [1e-3, 15, 0];
  model.vertices[5].position = [0, 15 + 1e-3, 0];
  // Face 2 remains duplicate-vertex degenerate (v3, v3, v4)
  const diag1 = executeOfflineQueryOnModel(model, "diagnostics").data as {
    checks: Array<{ id: string; count: number; sampleIndices: number[] }>;
  };
  const degen1 = diag1.checks.find((c) => c.id === "face_degenerate");
  assert.ok(degen1);
  assert.equal(degen1!.count, 1);
  assert.deepEqual(degen1!.sampleIndices, [2]);

  // Now shrink face 0 to area = 5e-11 (<= 1e-10 -> MUST be flagged as degenerate!)
  model.vertices[1].position = [1e-5, 0, 0];
  model.vertices[2].position = [0, 1e-5, 0]; // area = 0.5 * 1e-10 = 5e-11
  const diag2 = executeOfflineQueryOnModel(model, "diagnostics").data as {
    checks: Array<{ id: string; count: number; sampleIndices: number[] }>;
  };
  const degen2 = diag2.checks.find((c) => c.id === "face_degenerate");
  assert.ok(degen2);
  assert.equal(degen2!.count, 2);
  assert.deepEqual(degen2!.sampleIndices, [0, 2]);
});
