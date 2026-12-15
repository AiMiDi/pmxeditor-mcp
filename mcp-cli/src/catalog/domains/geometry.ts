import { DomainSpec, op } from "../types.js";

export const geometryDomains: DomainSpec[] = [
  {
    name: "vertex",
    description: "Vertex CRUD, bone weights (BDEF1/2/4/SDEF/QDEF), weight/SDEF normalization, normals, merge & split",
    operations: [
      op("vertex", "list", "List vertices with pagination, optional material/bone filter, and detail tier", ["read"], {
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items (cap 500)" },
        detail: { type: "string", enum: ["compact", "standard", "full"], default: "compact", description: "Detail level" },
        material: { type: "indexOrName", description: "Filter by material index or name" },
        bone: { type: "indexOrName", description: "Filter by driving bone" },
        selectedOnly: { type: "boolean", default: false, description: "Only return selected vertices" },
      }),
      op("vertex", "get", "Get full details of one or more vertices by index", ["read"], {
        index: { type: "integer", description: "Single vertex index" },
        indices: { type: "array", description: "Array of vertex indices" },
        detail: { type: "string", enum: ["compact", "standard", "full"], default: "full", description: "Detail level" },
      }, { index: 0 }),
      op("vertex", "create", "Create one or more vertices with position, normal, UV, edge scale, and bone weights", ["write", "undoable"], {
        position: { type: "vec3", description: "Vertex position [x,y,z] (for single create)" },
        normal: { type: "vec3", default: [0, 1, 0], description: "Vertex normal [nx,ny,nz]" },
        uv: { type: "vec2", default: [0, 0], description: "Texture UV [u,v]" },
        uva: { type: "array", description: "Additional vec4 UV arrays" },
        edgeScale: { type: "number", default: 1.0, description: "Edge outline thickness scale" },
        weights: { type: "array", description: "Array of { bone, weight } entries" },
        items: { type: "array", description: "Batch array of vertex definitions to append" },
      }, { position: [0, 10, 0], normal: [0, 1, 0], uv: [0.5, 0.5] }),
      op("vertex", "update", "Update vertex attributes (position, normal, uv, uva, edgeScale) by index or batch", ["write", "undoable"], {
        index: { type: "integer", description: "Target vertex index" },
        position: { type: "vec3", description: "New position [x,y,z]" },
        normal: { type: "vec3", description: "New normal [nx,ny,nz]" },
        uv: { type: "vec2", description: "New UV [u,v]" },
        uva: { type: "array", description: "Additional UV vec4 array" },
        edgeScale: { type: "number", description: "Edge thickness scale" },
        items: { type: "array", description: "Batch array of { index, ...fields }" },
      }),
      op("vertex", "delete", "Delete vertices by index (also cleans up referencing faces and morph offsets)", ["write", "undoable"], {
        indices: { type: "array", required: true, description: "Vertex indices to delete" },
      }),
      op("vertex", "get_weights", "Inspect bone weights and SDEF/QDEF parameters for one or more vertices", ["read"], {
        index: { type: "integer", description: "Single vertex index" },
        indices: { type: "array", description: "Array of vertex indices" },
      }, { indices: [0, 1, 2] }),
      op("vertex", "set_weights", "Assign BDEF1/BDEF2/BDEF4/SDEF/QDEF bone weights to one or more vertices", ["write", "undoable"], {
        index: { type: "integer", description: "Single vertex index" },
        indices: { type: "array", description: "Multiple vertex indices sharing the same weights" },
        weightType: { type: "string", enum: ["BDEF1", "BDEF2", "BDEF4", "SDEF", "QDEF"], description: "Explicit weight mode" },
        weights: { type: "array", required: true, description: "Array of { bone: indexOrName, weight: number } (1..4)" },
        sdefC: { type: "vec3", description: "SDEF center C [x,y,z]" },
        sdefR0: { type: "vec3", description: "SDEF R0 [x,y,z]" },
        sdefR1: { type: "vec3", description: "SDEF R1 [x,y,z]" },
        normalize: { type: "boolean", default: true, description: "Auto-normalize weights to sum 1.0" },
      }, { indices: [0, 1], weights: [{ bone: 0, weight: 1.0 }] }),
      op("vertex", "normalize_weights", "Normalize bone weights across all or selected vertices so weights sum to 1.0", ["write", "undoable"], {
        indices: { type: "array", description: "Optional subset of vertex indices (omit for all)" },
        selectedOnly: { type: "boolean", default: false, description: "Only normalize selected vertices" },
      }),
      op("vertex", "normalize_sdef", "Validate and repair SDEF parameters (or convert invalid SDEF to BDEF2)", ["write", "undoable"], {
        indices: { type: "array", description: "Optional subset of vertex indices" },
      }),
      op("vertex", "repair_normals", "Recompute smooth/area-weighted normals for zero-length or targeted vertices", ["write", "undoable"], {
        indices: { type: "array", description: "Optional vertex indices (omit to repair all invalid normals)" },
        recomputeAll: { type: "boolean", default: false, description: "Recompute normals even for non-zero vertices" },
      }),
      op("vertex", "merge_near", "Weld vertices closer than a distance threshold", ["write", "undoable"], {
        threshold: { type: "number", default: 0.0001, description: "Maximum merge distance" },
        selectedOnly: { type: "boolean", default: false, description: "Restrict to selected vertices" },
        sameMaterialOnly: { type: "boolean", default: true, description: "Only merge within the same material" },
      }, { threshold: 0.0005 }),
      op("vertex", "split_shared", "Duplicate vertices shared across multiple materials or UV seams", ["write", "undoable"], {
        indices: { type: "array", description: "Optional vertex indices to split" },
        byMaterial: { type: "boolean", default: true, description: "Split vertices shared between different materials" },
      }),
    ],
  },
  {
    name: "face",
    description: "Triangle face CRUD, winding reversal, material reassignment, and degenerate/duplicate cleanup",
    operations: [
      op("face", "list", "List faces globally or within a specific material with pagination", ["read"], {
        material: { type: "indexOrName", description: "Filter faces by material index or name" },
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items (cap 500)" },
      }),
      op("face", "get", "Get vertex indices and material ownership for a face", ["read"], {
        index: { type: "integer", required: true, description: "Global or material-local face index" },
        material: { type: "indexOrName", description: "If provided, index is local to this material" },
      }),
      op("face", "create", "Add one or more triangular faces to a material", ["write", "undoable"], {
        material: { type: "indexOrName", required: true, description: "Target material index or name" },
        vertices: { type: "array", description: "Single face [v1, v2, v3]" },
        faces: { type: "array", description: "Batch array of [v1, v2, v3] tuples" },
      }, { material: 0, vertices: [0, 1, 2] }),
      op("face", "delete", "Delete faces by global index or material-local index", ["write", "undoable"], {
        indices: { type: "array", required: true, description: "Face indices to delete" },
        material: { type: "indexOrName", description: "If provided, indices are local to this material" },
      }),
      op("face", "reverse", "Reverse triangle winding order (flip normals) for faces or a material", ["write", "undoable"], {
        indices: { type: "array", description: "Global face indices (omit to use material or selection)" },
        material: { type: "indexOrName", description: "Flip all faces in this material" },
        flipVertexNormals: { type: "boolean", default: false, description: "Also negate normals of affected vertices" },
      }),
      op("face", "reassign_material", "Move faces from their current material(s) into a target material", ["write", "undoable"], {
        indices: { type: "array", required: true, description: "Global face indices to reassign" },
        targetMaterial: { type: "indexOrName", required: true, description: "Destination material index or name" },
      }),
      op("face", "delete_degenerate", "Delete zero-area or duplicate-vertex degenerate triangles", ["write", "undoable"], {
        areaEpsilon: { type: "number", default: 1e-10, description: "Area threshold below or equal to which faces are removed" },
        material: { type: "indexOrName", description: "Optional material scope" },
      }),
      op("face", "delete_duplicate", "Delete duplicate triangles sharing the same 3 vertex indices", ["write", "undoable"], {
        ignoreWinding: { type: "boolean", default: false, description: "Treat reversed winding as duplicate" },
        material: { type: "indexOrName", description: "Optional material scope" },
      }),
    ],
  },
  {
    name: "material",
    description: "Material CRUD, ordering, merging, splitting, duplicating parts, textures, and shading flags",
    operations: [
      op("material", "list", "List materials with pagination and detail tier", ["read"], {
        offset: { type: "integer", default: 0, description: "Start index" },
        limit: { type: "integer", default: 50, description: "Max items" },
        detail: { type: "string", enum: ["compact", "standard", "full"], default: "compact", description: "Detail tier" },
      }),
      op("material", "get", "Get full details of a material by index or name", ["read"], {
        material: { type: "indexOrName", required: true, description: "Material index or name" },
      }, { material: 0 }),
      op("material", "create", "Create a new material with colors, flags, and texture paths", ["write", "undoable"], {
        name: { type: "string", required: true, description: "Japanese material name" },
        nameE: { type: "string", description: "English material name" },
        diffuse: { type: "vec4", default: [1, 1, 1, 1], description: "Diffuse RGBA [r,g,b,a]" },
        specular: { type: "vec3", default: [0, 0, 0], description: "Specular RGB [r,g,b]" },
        power: { type: "number", default: 5.0, description: "Specular shininess power" },
        ambient: { type: "vec3", default: [0.5, 0.5, 0.5], description: "Ambient RGB [r,g,b]" },
        bothDraw: { type: "boolean", default: false, description: "Double-sided rendering" },
        edge: { type: "boolean", default: true, description: "Draw toon edge" },
        edgeColor: { type: "vec4", default: [0, 0, 0, 1], description: "Edge RGBA" },
        edgeSize: { type: "number", default: 1.0, description: "Edge thickness" },
        tex: { type: "string", description: "Diffuse texture path" },
        toon: { type: "string", description: "Toon texture path or builtin name" },
        sphere: { type: "string", description: "Sphere map texture path" },
        sphereMode: { type: "string", enum: ["none", "mul", "add", "subtex"], default: "none", description: "Sphere blend mode" },
        memo: { type: "string", description: "Material memo text" },
      }, { name: "NewMat", diffuse: [0.9, 0.9, 0.9, 1] }),
      op("material", "update", "Update properties of an existing material", ["write", "undoable"], {
        material: { type: "indexOrName", required: true, description: "Material index or name" },
        name: { type: "string", description: "New JP name" },
        nameE: { type: "string", description: "New EN name" },
        diffuse: { type: "vec4", description: "Diffuse RGBA" },
        specular: { type: "vec3", description: "Specular RGB" },
        power: { type: "number", description: "Specular power" },
        ambient: { type: "vec3", description: "Ambient RGB" },
        bothDraw: { type: "boolean", description: "Double-sided flag" },
        shadow: { type: "boolean", description: "Ground shadow flag" },
        selfShadowMap: { type: "boolean", description: "Cast self-shadow map" },
        selfShadow: { type: "boolean", description: "Receive self-shadow" },
        edge: { type: "boolean", description: "Edge outline flag" },
        edgeColor: { type: "vec4", description: "Edge RGBA" },
        edgeSize: { type: "number", description: "Edge thickness" },
        tex: { type: "string", description: "Diffuse texture path" },
        toon: { type: "string", description: "Toon texture path" },
        sphere: { type: "string", description: "Sphere texture path" },
        sphereMode: { type: "string", enum: ["none", "mul", "add", "subtex"], description: "Sphere mode" },
        memo: { type: "string", description: "Material memo" },
      }),
      op("material", "delete", "Delete a material (optionally removing orphaned vertices)", ["write", "undoable"], {
        material: { type: "indexOrName", required: true, description: "Material index or name" },
        deleteOrphanVertices: { type: "boolean", default: true, description: "Delete vertices no longer used by any face" },
      }),
      op("material", "reorder", "Move a material to a new index in the material draw order", ["write", "undoable"], {
        material: { type: "indexOrName", required: true, description: "Material index or name" },
        toIndex: { type: "integer", required: true, description: "Target 0-based index" },
      }),
      op("material", "merge", "Merge multiple materials into the first/target material", ["write", "undoable"], {
        materials: { type: "array", required: true, description: "List of material indices/names to merge" },
        target: { type: "indexOrName", description: "Optional target material (defaults to first in list)" },
      }),
      op("material", "merge_same", "Automatically merge materials with identical properties and textures", ["write", "undoable"], {
        ignoreName: { type: "boolean", default: false, description: "Merge even if names differ" },
      }),
      op("material", "duplicate_parts", "Duplicate a material along with its vertices and faces", ["write", "undoable"], {
        material: { type: "indexOrName", required: true, description: "Source material index or name" },
        newName: { type: "string", description: "Name for duplicated material" },
        offset: { type: "vec3", default: [0, 0, 0], description: "Optional translation offset for copied vertices" },
      }),
      op("material", "split_by_selection", "Extract currently selected faces into a new material", ["write", "undoable"], {
        name: { type: "string", required: true, description: "New material name" },
        sourceMaterial: { type: "indexOrName", description: "Optional source material to clone shader settings from" },
      }),
      op("material", "set_textures", "Set tex, toon, and/or sphere texture paths on one or more materials", ["write", "undoable"], {
        material: { type: "indexOrName", description: "Single material index or name" },
        materials: { type: "array", description: "Multiple materials to update" },
        tex: { type: "string", description: "Diffuse texture path" },
        toon: { type: "string", description: "Toon texture path" },
        sphere: { type: "string", description: "Sphere map path" },
        sphereMode: { type: "string", enum: ["none", "mul", "add", "subtex"], description: "Sphere mode" },
      }),
      op("material", "set_both_sided", "Batch toggle double-sided rendering on selected or specified materials", ["write", "undoable"], {
        materials: { type: "array", description: "Material indices/names (omit for all)" },
        bothDraw: { type: "boolean", required: true, description: "Enable or disable double-sided rendering" },
      }),
    ],
  },
];
