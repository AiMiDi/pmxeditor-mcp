import { DomainSpec, op } from "../types.js";

export const riggingDomains: DomainSpec[] = [
  {
    name: "bone",
    description: "Bone hierarchy CRUD, tree view, ordering, deformation level sort, reparenting, IK setup, and merging",
    operations: [
      op("bone", "list", "List bones with pagination and detail tier", ["read"], {
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items" },
        detail: { type: "string", enum: ["compact", "standard", "full"], default: "compact", description: "Detail tier" },
      }),
      op("bone", "get", "Get full bone properties including flags, append parent, local axes, and IK links", ["read"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
      }, { bone: "センター" }),
      op("bone", "tree", "Return hierarchical bone tree (alias of query.bone_tree)", ["read"], {
        rootBone: { type: "indexOrName", description: "Optional root bone index or name" },
        maxDepth: { type: "integer", description: "Optional max depth" },
        format: { type: "string", enum: ["outline", "tree"], default: "outline", description: "Output format" },
      }),
      op("bone", "create", "Create a new bone with position, parent, flags, and optional append/IK config", ["write", "undoable"], {
        name: { type: "string", required: true, description: "Japanese bone name" },
        nameE: { type: "string", description: "English bone name" },
        position: { type: "vec3", default: [0, 0, 0], description: "World position [x,y,z]" },
        parent: { type: "indexOrName", description: "Parent bone index or name (-1 for root)" },
        level: { type: "integer", default: 0, description: "Deformation hierarchy level" },
        toOffset: { type: "vec3", default: [0, 1, 0], description: "Tail offset [x,y,z]" },
        toBone: { type: "indexOrName", description: "Tail target bone (enables ToBone mode)" },
        canRotate: { type: "boolean", default: true, description: "Allow rotation" },
        canMove: { type: "boolean", default: false, description: "Allow translation" },
        visible: { type: "boolean", default: true, description: "Display in viewport" },
        controllable: { type: "boolean", default: true, description: "Allow user manipulation" },
        afterPhysics: { type: "boolean", default: false, description: "Deform after physics" },
        appendParent: { type: "indexOrName", description: "Append/grant parent bone" },
        appendRatio: { type: "number", default: 0, description: "Append ratio (-1..1)" },
        appendRotate: { type: "boolean", default: false, description: "Inherit rotation from appendParent" },
        appendMove: { type: "boolean", default: false, description: "Inherit translation from appendParent" },
      }, { name: "AccessoryRoot", position: [0, 10, 0], parent: 0 }),
      op("bone", "update", "Update properties and flags of an existing bone", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
        name: { type: "string", description: "New JP name" },
        nameE: { type: "string", description: "New EN name" },
        position: { type: "vec3", description: "New position [x,y,z]" },
        parent: { type: "indexOrName", description: "New parent bone" },
        level: { type: "integer", description: "Deformation level" },
        toOffset: { type: "vec3", description: "Tail offset" },
        toBone: { type: "indexOrName", description: "Tail target bone" },
        canRotate: { type: "boolean", description: "Allow rotation" },
        canMove: { type: "boolean", description: "Allow translation" },
        visible: { type: "boolean", description: "Visible flag" },
        controllable: { type: "boolean", description: "Controllable flag" },
        afterPhysics: { type: "boolean", description: "After-physics flag" },
        appendParent: { type: "indexOrName", description: "Append parent bone" },
        appendRatio: { type: "number", description: "Append ratio" },
        appendRotate: { type: "boolean", description: "Append rotate flag" },
        appendMove: { type: "boolean", description: "Append move flag" },
      }),
      op("bone", "delete", "Delete a bone (optionally remapping vertex weights and child parents)", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
        remapTo: { type: "indexOrName", description: "Bone to receive weights/children (defaults to deleted bone's parent)" },
      }),
      op("bone", "reorder", "Move a bone to a new index in the bone list", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "Bone index or name" },
        toIndex: { type: "integer", required: true, description: "Target 0-based index" },
      }),
      op("bone", "sort_by_level", "Topologically sort bones by parent order and deformation level", ["write", "undoable"], {}),
      op("bone", "reparent", "Change the parent of one or more bones (with cycle prevention)", ["write", "undoable"], {
        bone: { type: "indexOrName", description: "Single bone to reparent" },
        bones: { type: "array", description: "Multiple bones to reparent" },
        parent: { type: "indexOrName", required: true, description: "New parent bone (-1 for no parent)" },
      }, { bone: "Hair1", parent: "頭" }),
      op("bone", "set_ik", "Enable/disable and configure IK solver parameters on a bone", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "IK bone index or name" },
        enabled: { type: "boolean", default: true, description: "Enable or disable IK" },
        target: { type: "indexOrName", description: "IK effector/target bone" },
        loopCount: { type: "integer", default: 40, description: "IK solver iteration count" },
        angleLimitDeg: { type: "number", default: 114.59, description: "Per-iteration angle limit in degrees" },
        links: { type: "array", description: "Optional full replacement list of { bone, hasLimit?, lowDeg?, highDeg? }" },
      }),
      op("bone", "add_ik_link", "Append an IK link bone with optional angle limits", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "IK bone index or name" },
        linkBone: { type: "indexOrName", required: true, description: "Chain bone to add" },
        hasLimit: { type: "boolean", default: false, description: "Enable Euler angle limit" },
        lowDeg: { type: "vec3", description: "Lower limit [x,y,z] degrees" },
        highDeg: { type: "vec3", description: "Upper limit [x,y,z] degrees" },
      }),
      op("bone", "remove_ik_link", "Remove an IK link from an IK bone by link index or bone name", ["write", "undoable"], {
        bone: { type: "indexOrName", required: true, description: "IK bone index or name" },
        linkBone: { type: "indexOrName", description: "Link bone index or name" },
        linkIndex: { type: "integer", description: "0-based index within IK links array" },
      }),
      op("bone", "merge", "Merge source bone(s) into a target bone (transferring weights and reparenting children)", ["write", "undoable"], {
        source: { type: "indexOrName", required: true, description: "Source bone to absorb and remove" },
        target: { type: "indexOrName", required: true, description: "Destination bone" },
      }),
    ],
  },
  {
    name: "morph",
    description: "Morph CRUD, ordering, offset editing (vertex/bone/UV/material/group/flip/impulse), merging, and grouping",
    operations: [
      op("morph", "list", "List morphs with pagination, panel/kind filter, and detail tier", ["read"], {
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items" },
        panel: { type: "indexOrName", description: "Filter by panel (0..4 or eyebrow/eye/lip/other/system)" },
        kind: { type: "string", enum: ["group", "vertex", "bone", "uv", "uva1", "uva2", "uva3", "uva4", "material", "flip", "impulse"], description: "Filter by morph kind" },
        detail: { type: "string", enum: ["compact", "standard", "full"], default: "compact", description: "Detail tier" },
      }),
      op("morph", "get", "Get morph metadata and offset summary (use get_offsets for paginated offsets)", ["read"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
      }, { morph: 0 }),
      op("morph", "create", "Create a new morph of any PMX 2.0/2.1 kind", ["write", "undoable"], {
        name: { type: "string", required: true, description: "Japanese morph name" },
        nameE: { type: "string", description: "English morph name" },
        panel: { type: "indexOrName", default: "other", description: "Panel (0..4 or system/eyebrow/eye/lip/other)" },
        kind: { type: "string", required: true, enum: ["group", "vertex", "bone", "uv", "uva1", "uva2", "uva3", "uva4", "material", "flip", "impulse"], description: "Morph type" },
        offsets: { type: "array", description: "Optional initial offsets matching kind" },
      }, { name: "Smile", panel: "lip", kind: "vertex" }),
      op("morph", "update", "Update morph name or panel", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        name: { type: "string", description: "New JP name" },
        nameE: { type: "string", description: "New EN name" },
        panel: { type: "indexOrName", description: "New panel" },
      }),
      op("morph", "delete", "Delete a morph and clean up display frame / group references", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
      }),
      op("morph", "reorder", "Move a morph to a new index in the morph list", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        toIndex: { type: "integer", required: true, description: "Target 0-based index" },
      }),
      op("morph", "get_offsets", "Read paginated offset entries for a morph", ["read"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items (cap 500)" },
      }, { morph: 0, offset: 0, limit: 50 }),
      op("morph", "add_offsets", "Append offset entries to a morph", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        offsets: { type: "array", required: true, description: "Offset objects matching the morph's kind" },
      }),
      op("morph", "update_offsets", "Update existing offsets in a morph by offset index or target entity", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        offsets: { type: "array", required: true, description: "Array of { offsetIndex, ...fields } updates" },
      }),
      op("morph", "remove_offsets", "Remove offsets from a morph by offset indices or clear all", ["write", "undoable"], {
        morph: { type: "indexOrName", required: true, description: "Morph index or name" },
        indices: { type: "array", description: "Offset indices to remove" },
        clearAll: { type: "boolean", default: false, description: "Remove all offsets" },
      }),
      op("morph", "merge", "Merge multiple same-kind morphs into one target morph", ["write", "undoable"], {
        morphs: { type: "array", required: true, description: "Source morph indices/names" },
        target: { type: "indexOrName", description: "Target morph (defaults to first)" },
        scale: { type: "number", default: 1.0, description: "Optional offset multiplier" },
      }),
      op("morph", "create_group", "Create a Group morph combining multiple existing morphs with weights", ["write", "undoable"], {
        name: { type: "string", required: true, description: "Group morph name" },
        nameE: { type: "string", description: "English name" },
        panel: { type: "indexOrName", default: "other", description: "Panel" },
        members: { type: "array", required: true, description: "Array of { morph: indexOrName, weight: number }" },
      }, { name: "HappyFace", panel: "other", members: [{ morph: "笑い", weight: 1.0 }] }),
    ],
  },
  {
    name: "display",
    description: "Display frame (表示枠) CRUD, bone/morph item assignment, and auto-registration",
    operations: [
      op("display", "list", "List display frames (including Root and Expression system frames)", ["read"], {
        includeItems: { type: "boolean", default: false, description: "Include frame items" },
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max frames" },
      }),
      op("display", "get", "Get a display frame and its registered bone/morph items", ["read"], {
        frame: { type: "indexOrName", required: true, description: "Display frame index or name" },
      }),
      op("display", "create", "Create a new custom display frame", ["write", "undoable"], {
        name: { type: "string", required: true, description: "Japanese frame name" },
        nameE: { type: "string", description: "English frame name" },
        items: { type: "array", description: "Optional initial [{ type: 'bone'|'morph', target: indexOrName }]" },
      }, { name: "Accessories" }),
      op("display", "update", "Rename a custom display frame", ["write", "undoable"], {
        frame: { type: "indexOrName", required: true, description: "Frame index or name" },
        name: { type: "string", description: "New JP name" },
        nameE: { type: "string", description: "New EN name" },
      }),
      op("display", "delete", "Delete a custom display frame (system frames cannot be deleted)", ["write", "undoable"], {
        frame: { type: "indexOrName", required: true, description: "Frame index or name" },
      }),
      op("display", "add_items", "Register bones or morphs into a display frame", ["write", "undoable"], {
        frame: { type: "indexOrName", required: true, description: "Target display frame" },
        items: { type: "array", required: true, description: "Array of { type: 'bone'|'morph', target: indexOrName }" },
        deduplicate: { type: "boolean", default: true, description: "Skip items already present in the frame" },
      }),
      op("display", "remove_items", "Remove items from a display frame by item index or target", ["write", "undoable"], {
        frame: { type: "indexOrName", required: true, description: "Target display frame" },
        indices: { type: "array", description: "0-based item indices inside the frame" },
        items: { type: "array", description: "Specific [{ type, target }] items to remove" },
      }),
      op("display", "auto_register_unregistered", "Automatically register any unregistered bones/morphs into display frames", ["write", "undoable"], {
        boneFrame: { type: "indexOrName", description: "Target frame for unregistered bones (creates 'Unregistered' if omitted)" },
        includeMorphs: { type: "boolean", default: true, description: "Also register unregistered morphs to Expression frame" },
      }),
    ],
  },
];
