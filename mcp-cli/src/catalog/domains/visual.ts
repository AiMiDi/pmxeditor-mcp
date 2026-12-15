import { DomainSpec, op } from "../types.js";

export const visualDomains: DomainSpec[] = [
  {
    name: "view",
    description: "Direct3D9 viewport screenshots, multiview contact sheets, render settings, overlays, and split mode",
    operations: [
      op("view", "capture", "Capture Direct3D9 viewport or WinForms window image (returns base64 PNG/JPEG + metadata)", ["read", "visual"], {
        target: { type: "string", enum: ["pmxview", "pmxview_pane", "transformview", "subview", "mainform", "window"], default: "pmxview", description: "Capture target" },
        pane: { type: "integer", enum: [0, 1, 2, 3], default: 0, description: "Split-view pane index (for pmxview_pane)" },
        title: { type: "string", description: "Window title substring (for target='window')" },
        preset: { type: "string", enum: ["front", "back", "left", "right", "top", "bottom", "iso_fl", "iso_fr", "iso_bl", "iso_br", "fit"], description: "Optional temporary camera preset before capture" },
        restoreCamera: { type: "boolean", default: true, description: "Restore previous camera if preset was applied" },
        maxWidth: { type: "integer", default: 1024, description: "Max output image width in pixels" },
        maxHeight: { type: "integer", default: 1024, description: "Max output image height in pixels" },
        format: { type: "string", enum: ["png", "jpeg"], default: "png", description: "Image format" },
        quality: { type: "integer", default: 85, description: "JPEG quality (1..100)" },
        autoShow: { type: "boolean", default: true, description: "Auto-show TransformView/SubView if hidden" },
        autoRestore: { type: "boolean", default: true, description: "Non-intrusively restore minimized window" },
        savePath: { type: "string", description: "Optional file path to save captured image" },
      }, { target: "pmxview", preset: "front", maxWidth: 1024 }),
      op("view", "capture_multiview", "Capture 2-6 camera presets stitched into a single labeled contact sheet", ["read", "visual"], {
        angles: { type: "array", default: ["front", "back", "left", "right"], description: "List of camera presets (2..6)" },
        target: { type: "string", enum: ["pmxview", "transformview"], default: "pmxview", description: "Viewport target" },
        padding: { type: "number", default: 1.2, description: "Framing padding multiplier" },
        cellWidth: { type: "integer", default: 512, description: "Width of each grid cell" },
        cellHeight: { type: "integer", default: 512, description: "Height of each grid cell" },
        maxWidth: { type: "integer", default: 1536, description: "Max stitched width" },
        maxHeight: { type: "integer", default: 1536, description: "Max stitched height" },
        format: { type: "string", enum: ["png", "jpeg"], default: "png", description: "Output format" },
        quality: { type: "integer", default: 85, description: "JPEG quality" },
        restoreCamera: { type: "boolean", default: true, description: "Restore camera after capture" },
        savePath: { type: "string", description: "Optional output file path" },
      }, { angles: ["front", "back", "left", "right"] }),
      op("view", "get_settings", "Get current PmxView rendering, shading, grid, and overlay settings", ["read", "visual"], {}),
      op("view", "set_settings", "Modify PmxView rendering settings (fillMode, culling, edge, grid, etc.)", ["write", "visual"], {
        fillMode: { type: "string", enum: ["solid", "wireframe", "point"], description: "Polygon fill mode" },
        wireframeOverlay: { type: "boolean", description: "Draw wireframe overlay on solid mesh" },
        culling: { type: "boolean", description: "Backface culling" },
        edge: { type: "boolean", description: "Draw toon edge outline" },
        grid: { type: "boolean", description: "Show ground grid" },
        axis: { type: "boolean", description: "Show XYZ axes" },
        lightDirection: { type: "vec3", description: "Directional light vector [x,y,z]" },
      }),
      op("view", "set_overlays", "Toggle viewport display overlays (vertices, bones, bodies, joints, anchors, weights)", ["write", "visual"], {
        vertices: { type: "boolean", description: "Show vertices" },
        bones: { type: "boolean", description: "Show bones" },
        bodies: { type: "boolean", description: "Show rigid bodies" },
        joints: { type: "boolean", description: "Show physics joints" },
        softBodies: { type: "boolean", description: "Show soft bodies" },
        anchors: { type: "boolean", description: "Show anchors" },
        weightColor: { type: "boolean", description: "Show weight heatmap colors" },
      }, { bones: true, bodies: false }),
      op("view", "set_parts_visibility", "Show or hide specific materials/parts in the viewport", ["write", "visual"], {
        materialIndices: { type: "array", description: "Material indices to show/hide" },
        visible: { type: "boolean", default: true, description: "Visibility state" },
        isolate: { type: "boolean", default: false, description: "Hide all other materials when true" },
        showAll: { type: "boolean", default: false, description: "Reset all materials to visible" },
      }),
      op("view", "reset_settings", "Reset PmxView display settings to defaults", ["write", "visual"], {}),
      op("view", "reset_light", "Reset viewport lighting direction and color to defaults", ["write", "visual"], {}),
      op("view", "load_settings", "Load PmxView display settings from a file", ["write", "visual"], {
        path: { type: "string", required: true, description: "Settings file path" },
      }),
      op("view", "save_settings", "Save current PmxView display settings to a file", ["read", "visual"], {
        path: { type: "string", required: true, description: "Destination settings file path" },
      }),
      op("view", "update", "Force GPU model buffer refresh and Direct3D9 viewport repaint", ["write", "visual"], {
        refreshModel: { type: "boolean", default: false, description: "Also call UpdateModel() before UpdateView()" },
      }),
      op("view", "split_mode", "Get or set single vs 4-way split viewport mode", ["write", "visual"], {
        mode: { type: "string", enum: ["single", "quad", "vertical", "horizontal"], description: "Split layout mode" },
      }),
    ],
  },
  {
    name: "camera",
    description: "3D viewport camera state, MMD presets, framing/fit, orbit, pan, zoom, and reset",
    operations: [
      op("camera", "get", "Get current camera position, target, rotateCenter, up vector, and FOV", ["read", "visual"], {
        target: { type: "string", enum: ["pmxview", "transformview"], default: "pmxview", description: "Viewport target" },
      }),
      op("camera", "set", "Set explicit camera position, target, and up vector", ["write", "visual"], {
        position: { type: "vec3", required: true, description: "Camera eye position [x,y,z]" },
        lookAt: { type: "vec3", required: true, description: "Camera look-at target [x,y,z]" },
        up: { type: "vec3", default: [0, 1, 0], description: "Up vector [x,y,z]" },
        target: { type: "string", enum: ["pmxview", "transformview"], default: "pmxview", description: "Viewport target" },
      }, { position: [0, 12, -30], lookAt: [0, 10, 0] }),
      op("camera", "preset", "Frame the model or selection from a standard MMD camera angle", ["write", "visual"], {
        preset: { type: "string", required: true, enum: ["front", "back", "left", "right", "top", "bottom", "iso_fl", "iso_fr", "iso_bl", "iso_br"], description: "Angle preset" },
        scope: { type: "string", enum: ["model", "selection", "material", "bone"], default: "model", description: "What to frame" },
        scopeTarget: { type: "indexOrName", description: "Material or bone index/name when scope is material/bone" },
        padding: { type: "number", default: 1.2, description: "Distance padding multiplier" },
      }, { preset: "iso_fr", padding: 1.2 }),
      op("camera", "fit", "Fit camera distance to frame the entire model, selection, material, or bone", ["write", "visual"], {
        scope: { type: "string", enum: ["model", "selection", "material", "bone"], default: "model", description: "Framing scope" },
        scopeTarget: { type: "indexOrName", description: "Specific material or bone index/name" },
        padding: { type: "number", default: 1.2, description: "Distance padding multiplier" },
      }),
      op("camera", "orbit", "Orbit the camera around its target by yaw and pitch degrees", ["write", "visual"], {
        yawDeg: { type: "number", default: 0, description: "Horizontal orbit degrees" },
        pitchDeg: { type: "number", default: 0, description: "Vertical orbit degrees" },
      }, { yawDeg: 45, pitchDeg: 15 }),
      op("camera", "pan", "Pan camera position and target along camera right/up/world axes", ["write", "visual"], {
        dx: { type: "number", default: 0, description: "Horizontal pan offset" },
        dy: { type: "number", default: 0, description: "Vertical pan offset" },
        dz: { type: "number", default: 0, description: "Depth pan offset" },
      }),
      op("camera", "zoom", "Zoom camera closer or farther from its target", ["write", "visual"], {
        factor: { type: "number", default: 0.8, description: "Distance multiplier (<1 zooms in, >1 zooms out)" },
        delta: { type: "number", description: "Explicit signed distance delta" },
      }),
      op("camera", "reset", "Reset viewport camera to default front view", ["write", "visual"], {}),
    ],
  },
  {
    name: "selection",
    description: "Inspect and manipulate vertex, face, material, bone, morph, body, and joint selections",
    operations: [
      op("selection", "get", "Get currently selected indices (with counts and pagination)", ["read"], {
        entity: { type: "string", enum: ["all", "vertex", "face", "material", "bone", "morph", "body", "joint"], default: "all", description: "Which selection set to return" },
      }),
      op("selection", "set", "Set selected indices for one or more entity types", ["write"], {
        entity: { type: "string", required: true, enum: ["vertex", "face", "material", "bone", "morph", "body", "joint"], description: "Entity type" },
        indices: { type: "array", required: true, description: "Array of integer indices" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Selection combine mode" },
      }, { entity: "bone", indices: [0, 1], mode: "replace" }),
      op("selection", "clear", "Clear selection for an entity type or all entities", ["write"], {
        entity: { type: "string", enum: ["all", "vertex", "face", "material", "bone", "morph", "body", "joint"], default: "all", description: "Entity type to clear" },
      }),
      op("selection", "invert", "Invert current selection for an entity type", ["write"], {
        entity: { type: "string", required: true, enum: ["vertex", "face", "material", "bone", "body", "joint"], description: "Entity type" },
      }),
      op("selection", "by_material", "Select all vertices and faces belonging to a material", ["write"], {
        material: { type: "indexOrName", required: true, description: "Material index or name" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Combine mode" },
      }, { material: 0 }),
      op("selection", "by_bone", "Select vertices weighted to a bone (above minWeight)", ["write"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
        minWeight: { type: "number", default: 0.001, description: "Minimum bone weight threshold" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Combine mode" },
      }),
      op("selection", "by_morph", "Select vertices, bones, or materials affected by a morph", ["write"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Combine mode" },
      }),
      op("selection", "by_aabb", "Select entities whose positions fall within a 3D bounding box", ["write"], {
        entity: { type: "string", enum: ["vertex", "bone", "body", "joint"], default: "vertex", description: "Entity type" },
        min: { type: "vec3", required: true, description: "AABB min [x,y,z]" },
        max: { type: "vec3", required: true, description: "AABB max [x,y,z]" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Combine mode" },
      }),
      op("selection", "by_name", "Select bones, materials, morphs, bodies, or joints matching a name pattern", ["write"], {
        entity: { type: "string", required: true, enum: ["material", "bone", "morph", "body", "joint"], description: "Entity type" },
        pattern: { type: "string", required: true, description: "Case-insensitive substring or regex" },
        regex: { type: "boolean", default: false, description: "Treat pattern as regex" },
        mode: { type: "string", enum: ["replace", "add", "remove"], default: "replace", description: "Combine mode" },
      }),
      op("selection", "mask_vertices", "Get or set vertex mask/hidden state in PmxView", ["write"], {
        action: { type: "string", enum: ["hide_selected", "hide_unselected", "unhide_all"], default: "unhide_all", description: "Mask action" },
      }),
    ],
  },
  {
    name: "transform",
    description: "Geometric transforms (move, rotate, scale, mirror, align) and TransformView pose/morph/VPD/VMD controls",
    operations: [
      op("transform", "move", "Translate selected or indexed vertices, bones, bodies, and/or joints", ["write", "undoable"], {
        delta: { type: "vec3", required: true, description: "Translation offset [dx,dy,dz]" },
        entities: { type: "array", default: ["vertex"], description: "Entity types to move (vertex, bone, body, joint)" },
        indices: { type: "array", description: "Optional explicit indices (defaults to current selection)" },
      }, { delta: [0, 1.5, 0], entities: ["vertex"] }),
      op("transform", "rotate", "Rotate selected or indexed entities around a pivot using Euler degrees", ["write", "undoable"], {
        eulerDeg: { type: "vec3", required: true, description: "Rotation [rx,ry,rz] in degrees" },
        pivot: { type: "vec3", description: "Pivot point [x,y,z] (defaults to selection center)" },
        entities: { type: "array", default: ["vertex"], description: "Entity types to rotate" },
        indices: { type: "array", description: "Optional explicit indices" },
        rotateNormals: { type: "boolean", default: true, description: "Also rotate vertex normals" },
      }, { eulerDeg: [0, 90, 0] }),
      op("transform", "scale", "Scale selected or indexed entities relative to a pivot", ["write", "undoable"], {
        scale: { type: "vec3", required: true, description: "Scale factors [sx,sy,sz]" },
        pivot: { type: "vec3", description: "Pivot point [x,y,z] (defaults to selection center)" },
        entities: { type: "array", default: ["vertex"], description: "Entity types to scale" },
        indices: { type: "array", description: "Optional explicit indices" },
      }, { scale: [1.1, 1.1, 1.1] }),
      op("transform", "mirror_selection", "Mirror currently selected vertices across an axis plane", ["write", "undoable"], {
        axis: { type: "string", enum: ["x", "y", "z"], default: "x", description: "Mirror axis" },
        planeOffset: { type: "number", default: 0, description: "Axis plane offset" },
        flipFaces: { type: "boolean", default: true, description: "Flip faces whose vertices are all selected" },
      }),
      op("transform", "move_along_normal", "Inflate or deflate selected vertices along their vertex normals", ["write", "undoable"], {
        distance: { type: "number", required: true, description: "Signed distance along normal" },
        indices: { type: "array", description: "Optional explicit vertex indices" },
      }, { distance: 0.05 }),
      op("transform", "align", "Align selected vertices to min, max, center, or explicit coordinate on an axis", ["write", "undoable"], {
        axis: { type: "string", required: true, enum: ["x", "y", "z"], description: "Axis to align" },
        mode: { type: "string", enum: ["min", "max", "center", "value"], default: "center", description: "Alignment target" },
        value: { type: "number", description: "Target coordinate when mode='value'" },
        indices: { type: "array", description: "Optional explicit vertex indices" },
      }),
      op("transform", "pose_set_bone", "Set a bone translation/rotation in TransformView for pose preview", ["write", "visual"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
        translation: { type: "vec3", description: "Local translation [x,y,z]" },
        rotationDeg: { type: "vec3", description: "Local Euler rotation [rx,ry,rz] in degrees" },
        rotationQuat: { type: "vec4", description: "Local quaternion [x,y,z,w]" },
      }, { bone: "右腕", rotationDeg: [0, 0, -30] }),
      op("transform", "pose_set_morph", "Set a morph weight (0..1) in TransformView for expression/shape preview", ["write", "visual"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        weight: { type: "number", required: true, description: "Morph weight (typically 0.0..1.0)" },
      }, { morph: "あ", weight: 0.8 }),
      op("transform", "pose_load_vpd", "Load a .vpd pose file into TransformView", ["write", "visual"], {
        path: { type: "string", required: true, description: "Absolute path to .vpd file" },
      }),
      op("transform", "pose_load_vmd", "Load a .vmd motion file into TransformView at an optional 30fps VMD frame", ["write", "visual"], {
        path: { type: "string", required: true, description: "Absolute path to .vmd file" },
        frame: { type: "integer", default: 0, description: "Standard 30fps VMD frame number to evaluate (auto-scaled to TransformView internal timeline)" },
      }),
      op("transform", "pose_reset", "Reset all TransformView bone poses and morph weights to rest state", ["write", "visual"], {}),
      op("transform", "pose_bake_mesh", "Bake the current TransformView deformed mesh back into model rest geometry", ["write", "undoable"], {
        updateNormals: { type: "boolean", default: true, description: "Bake transformed normals too" },
      }),
    ],
  },
];
