import test from "node:test";
import assert from "node:assert/strict";
import { defaultCatalog } from "../src/catalog/registry.js";

const EXPECTED_DOMAINS: Record<string, string[]> = {
  meta: ["ping", "status", "capabilities", "windows", "wait"],
  file: ["new", "open", "save", "append", "import", "export", "save_material_names", "backup_snapshot", "get_path", "is_dirty"],
  model: ["get_info", "set_info", "get_header", "set_header", "normalize", "validate", "mirror", "add_primitive", "undo", "redo", "undo_state"],
  ui: ["get_state", "set_tab", "show_window", "hide_window", "set_window_bounds", "focus_window", "close_dialog", "run_menu_action"],
  view: ["capture", "capture_multiview", "get_settings", "set_settings", "set_overlays", "set_parts_visibility", "reset_settings", "reset_light", "load_settings", "save_settings", "update", "split_mode"],
  camera: ["get", "set", "preset", "fit", "orbit", "pan", "zoom", "reset"],
  selection: ["get", "set", "clear", "invert", "by_material", "by_bone", "by_morph", "by_aabb", "by_name", "mask_vertices"],
  transform: ["move", "rotate", "scale", "mirror_selection", "move_along_normal", "align", "pose_set_bone", "pose_set_morph", "pose_load_vpd", "pose_load_vmd", "pose_reset", "pose_bake_mesh"],
  plugin: [
    "list", "search", "info", "run", "import_ext", "export_ext", "check",
    "gui_list", "ui_windows", "ui_open", "ui_close",
    "controls", "get_value", "set_value", "click", "ui_interact",
    "preset_save", "preset_load", "presets", "surface_control", "dialog",
  ],
  query: ["snapshot", "bone_tree", "materials", "morphs", "display_frames", "physics", "search", "bounds", "weights", "morph_impact", "physics_graph", "assets", "diagnostics"],
  vertex: ["list", "get", "create", "update", "delete", "get_weights", "set_weights", "normalize_weights", "normalize_sdef", "repair_normals", "merge_near", "split_shared"],
  face: ["list", "get", "create", "delete", "reverse", "reassign_material", "delete_degenerate", "delete_duplicate"],
  material: ["list", "get", "create", "update", "delete", "reorder", "merge", "merge_same", "duplicate_parts", "split_by_selection", "set_textures", "set_both_sided"],
  bone: ["list", "get", "tree", "create", "update", "delete", "reorder", "sort_by_level", "reparent", "set_ik", "add_ik_link", "remove_ik_link", "merge"],
  morph: ["list", "get", "create", "update", "delete", "reorder", "get_offsets", "add_offsets", "update_offsets", "remove_offsets", "merge", "create_group"],
  display: ["list", "get", "create", "update", "delete", "add_items", "remove_items", "auto_register_unregistered"],
  body: ["list", "get", "create", "update", "delete", "reorder", "set_group_batch", "set_visibility", "align_to_bone"],
  joint: ["list", "get", "create", "update", "delete", "reorder", "set_visibility", "reset_limits"],
  softbody: ["list", "get", "create", "update", "delete", "set_anchors", "set_pins", "clear_anchors_pins"],
};

test("catalog covers all 19 domains and every operation from architecture.md", () => {
  const domains = defaultCatalog.listDomains();
  assert.equal(domains.length, 19);
  assert.equal(defaultCatalog.domainCount, 19);

  let expectedTotal = 0;
  for (const [domain, actions] of Object.entries(EXPECTED_DOMAINS)) {
    const domSpec = defaultCatalog.getDomain(domain);
    assert.ok(domSpec, `Missing domain '${domain}'`);
    expectedTotal += actions.length;
    for (const action of actions) {
      const op = defaultCatalog.getOperation(`${domain}.${action}`);
      assert.ok(op, `Missing operation '${domain}.${action}'`);
      assert.ok(op.summary.length > 5, `Empty summary on ${domain}.${action}`);
      assert.ok(op.tags.length > 0, `No tags on ${domain}.${action}`);
    }
  }
  assert.equal(defaultCatalog.operationCount, expectedTotal);
  assert.ok(defaultCatalog.operationCount >= 175, `Expected >= 175 ops, got ${defaultCatalog.operationCount}`);
});

test("catalog progressive disclosure: domain filter, keyword search, tag filter, and help", () => {
  const boneOps = defaultCatalog.listOperations({ domain: "bone" });
  assert.equal(boneOps.length, 13);
  assert.ok(boneOps.some((o) => o.operation === "bone.set_ik"));

  const weightHits = defaultCatalog.listOperations({ search: "weight" });
  assert.ok(weightHits.some((o) => o.operation === "vertex.set_weights"));
  assert.ok(weightHits.some((o) => o.operation === "query.weights"));

  const pluginOps = defaultCatalog.listOperations({ tag: "plugin" });
  assert.equal(pluginOps.length, 21);

  const help = defaultCatalog.getHelp(["bone.create", "view.capture", "does.not_exist"]);
  assert.equal(help.operations.length, 2);
  assert.deepEqual(help.unknown, ["does.not_exist"]);
  assert.ok(help.operations[0].params.name.required);
});

test("catalog parameter validation catches missing required params, wrong types, and invalid enums", () => {
  // Missing required param
  const missing = defaultCatalog.validateParams("bone.create", {});
  assert.equal(missing.valid, false);
  assert.ok(missing.errors.some((e) => e.param === "name"));

  // Valid params with vec3 as array or object
  const okArr = defaultCatalog.validateParams("bone.create", {
    name: "Hair1",
    position: [0, 12.5, 1],
    parent: "頭",
  });
  assert.equal(okArr.valid, true);

  const okObj = defaultCatalog.validateParams("bone.create", {
    name: "Hair2",
    position: { x: 0, y: 12.5, z: 1 },
    parent: 0,
  });
  assert.equal(okObj.valid, true);

  // Invalid vec3
  const badVec = defaultCatalog.validateParams("bone.create", {
    name: "Hair3",
    position: [0, 1],
  });
  assert.equal(badVec.valid, false);
  assert.ok(badVec.errors.some((e) => e.param === "position"));

  // Invalid enum
  const badEnum = defaultCatalog.validateParams("camera.preset", {
    preset: "upside_down",
  });
  assert.equal(badEnum.valid, false);
  assert.ok(badEnum.errors.some((e) => e.param === "preset"));

  // Unknown op
  const unknown = defaultCatalog.validateParams("nope.nope", {});
  assert.equal(unknown.valid, false);

  // Plugin UI & surface_control validation
  const okSurf = defaultCatalog.validateParams("plugin.surface_control", {
    mode: "pmx",
    readSelection: true,
    splitH: 6,
    splitC: 8,
  });
  assert.equal(okSurf.valid, true);

  const badSurfMode = defaultCatalog.validateParams("plugin.surface_control", { mode: "fbx" });
  assert.equal(badSurfMode.valid, false);
  assert.ok(badSurfMode.errors.some((e) => e.param === "mode"));

  const missingClickCtrl = defaultCatalog.validateParams("plugin.click", { window: "surface_editor" });
  assert.equal(missingClickCtrl.valid, false);
  assert.ok(missingClickCtrl.errors.some((e) => e.param === "control"));
});
