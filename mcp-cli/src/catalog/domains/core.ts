import { DomainSpec, op } from "../types.js";

export const coreDomains: DomainSpec[] = [
  {
    name: "meta",
    description: "Bridge health, runtime capabilities, and open PmxEditor windows",
    operations: [
      op("meta", "ping", "Ping the bridge and return timestamp", ["read"], {}),
      op("meta", "status", "Get bridge version, PE version/arch, current file, dirty flag, and uptime", ["read"], {}),
      op("meta", "capabilities", "List registered C# handler domains and supported bridge features", ["read"], {}),
      op("meta", "windows", "Enumerate all open WinForms windows in PmxEditor with titles, bounds, and visibility", ["read"], {
        includeHidden: { type: "boolean", default: false, description: "Include hidden forms" },
      }),
    ],
  },
  {
    name: "file",
    description: "Open, save, create, append, import/export PMX/PMD/X files and backups",
    operations: [
      op("file", "new", "Create a new empty PMX model in PmxEditor", ["write"], {
        force: { type: "boolean", default: false, description: "Discard unsaved changes without warning" },
      }),
      op("file", "open", "Open a .pmx or .pmd model file in PmxEditor", ["write"], {
        path: { type: "string", required: true, description: "Absolute path to model file" },
      }, { path: "C:\\models\\sample.pmx" }),
      op("file", "save", "Save the current model to its current path or Save As to a new path", ["write"], {
        path: { type: "string", description: "Target .pmx path (pass a new path for Save As; omit to overwrite current file)" },
        version: { type: "number", enum: [2.0, 2.1], description: "Optional PMX version override" },
      }, { path: "C:\\models\\out.pmx" }),
      op("file", "append", "Join/append another model file into the active model", ["write", "undoable"], {
        path: { type: "string", required: true, description: "Model file to append" },
        mergeSameBones: { type: "boolean", default: true, description: "Merge bones with identical names" },
      }),
      op("file", "import", "Import a model or mesh file (PMD/PMX/X/MQO/OBJ via PE importer)", ["write"], {
        path: { type: "string", required: true, description: "Source file path" },
        mode: { type: "string", enum: ["replace", "append"], default: "replace", description: "Replace or append" },
      }),
      op("file", "export", "Export the active model via PmxEditor exporter", ["read"], {
        path: { type: "string", required: true, description: "Destination file path" },
        format: { type: "string", description: "Optional format hint (pmx, pmd, x, obj)" },
      }),
      op("file", "save_material_names", "Write material index/name list to a text file or return as text", ["read"], {
        path: { type: "string", description: "Optional output text path" },
      }),
      op("file", "backup_snapshot", "Save a timestamped backup copy of the active PMX without changing active path", ["read"], {
        dir: { type: "string", description: "Optional backup directory (defaults to PE Backup folder)" },
        label: { type: "string", description: "Optional filename label" },
      }),
      op("file", "get_path", "Get the current active model file path and directory", ["read"], {}),
      op("file", "is_dirty", "Check whether the active model has unsaved modifications", ["read"], {}),
    ],
  },
  {
    name: "model",
    description: "Model metadata, PMX header, normalization, validation, mirror, primitives, and undo/redo",
    operations: [
      op("model", "get_info", "Get model name and comment (JP and EN)", ["read"], {}),
      op("model", "set_info", "Update model name and/or comment (JP and EN)", ["write", "undoable"], {
        name: { type: "string", description: "Japanese model name" },
        nameE: { type: "string", description: "English model name" },
        comment: { type: "string", description: "Japanese comment" },
        commentE: { type: "string", description: "English comment" },
      }, { name: "SampleModel", nameE: "Sample Model" }),
      op("model", "get_header", "Get PMX header settings (version, encoding, UV add count)", ["read"], {}),
      op("model", "set_header", "Modify PMX header settings (version, encoding, UV add count)", ["write", "undoable"], {
        version: { type: "number", enum: [2.0, 2.1], description: "PMX version" },
        encoding: { type: "string", enum: ["UTF16", "UTF8"], description: "Text encoding" },
        uvaCount: { type: "integer", enum: [0, 1, 2, 3, 4], description: "Additional UV count (0..4)" },
      }),
      op("model", "normalize", "Normalize model data (weights, normals, empty refs)", ["write", "undoable"], {
        weights: { type: "boolean", default: true, description: "Normalize vertex weights" },
        normals: { type: "boolean", default: false, description: "Repair zero/invalid normals" },
        sdef: { type: "boolean", default: true, description: "Validate/normalize SDEF parameters" },
      }),
      op("model", "validate", "Run PmxEditor model verification checks (PmxAnalyzeData)", ["read"], {
        severity: { type: "string", enum: ["all", "error", "warning", "info"], default: "all", description: "Filter severity" },
        maxSamples: { type: "integer", default: 20, description: "Max sample indices per issue" },
      }),
      op("model", "mirror", "Mirror the entire model across an axis (default X)", ["write", "undoable"], {
        axis: { type: "string", enum: ["x", "y", "z"], default: "x", description: "Mirror axis" },
        flipFaces: { type: "boolean", default: true, description: "Flip face winding order" },
        swapLRNames: { type: "boolean", default: true, description: "Swap 左/右 and L/R names" },
      }),
      op("model", "add_primitive", "Add a geometric primitive (cube, sphere, plane, cylinder, cone) as a new material", ["write", "undoable"], {
        kind: { type: "string", enum: ["cube", "sphere", "plane", "cylinder", "cone"], default: "cube", description: "Primitive shape" },
        name: { type: "string", description: "Material name for the primitive" },
        position: { type: "vec3", default: [0, 0, 0], description: "Center position [x,y,z]" },
        size: { type: "vec3", default: [1, 1, 1], description: "Dimensions [w,h,d] or radius" },
        segments: { type: "integer", default: 16, description: "Subdivision segments for curved shapes" },
        bone: { type: "indexOrName", description: "Bone index or name to weight vertices to (default 0)" },
      }, { kind: "cube", name: "DebugCube", position: [0, 10, 0], size: [2, 2, 2] }),
      op("model", "undo", "Perform one or more Undo steps in PmxEditor", ["write"], {
        steps: { type: "integer", default: 1, description: "Number of undo steps" },
      }),
      op("model", "redo", "Perform one or more Redo steps in PmxEditor", ["write"], {
        steps: { type: "integer", default: 1, description: "Number of redo steps" },
      }),
      op("model", "undo_state", "Get current undo/redo stack depth and dirty status", ["read"], {}),
    ],
  },
  {
    name: "ui",
    description: "PmxEditor main window tabs, sub-windows, bounds, focus, and menu actions",
    operations: [
      op("ui", "get_state", "Get active tab, visible windows, and UI state", ["read"], {}),
      op("ui", "set_tab", "Switch the active tab in PmxEditor main form", ["write"], {
        tab: { type: "indexOrName", required: true, description: "Tab index or name (info, vertex, material, bone, morph, display, body, joint, softbody)" },
      }, { tab: "bone" }),
      op("ui", "show_window", "Show a PmxEditor window (pmxview, transformview, subview, mainform, etc.)", ["write"], {
        window: { type: "string", required: true, description: "Window key or title substring" },
      }, { window: "transformview" }),
      op("ui", "hide_window", "Hide a PmxEditor auxiliary window", ["write"], {
        window: { type: "string", required: true, description: "Window key or title substring" },
      }),
      op("ui", "set_window_bounds", "Move or resize a PmxEditor window", ["write"], {
        window: { type: "string", required: true, description: "Window key or title substring" },
        x: { type: "integer", description: "Left coordinate in pixels" },
        y: { type: "integer", description: "Top coordinate in pixels" },
        width: { type: "integer", description: "Width in pixels" },
        height: { type: "integer", description: "Height in pixels" },
      }),
      op("ui", "focus_window", "Bring a PmxEditor window to foreground/focus", ["write"], {
        window: { type: "string", required: true, description: "Window key or title substring" },
      }),
      op("ui", "close_dialog", "Close a non-main open dialog window by title or handle", ["write"], {
        title: { type: "string", description: "Window title substring to close" },
      }),
      op("ui", "run_menu_action", "Trigger a main menu or view menu ToolStripMenuItem by text path", ["write"], {
        path: { type: "string", required: true, description: "Menu path or item text (e.g. '編集/モデル検証')" },
        window: { type: "string", enum: ["mainform", "pmxview", "transformview"], default: "mainform", description: "Target form menu strip" },
        async: { type: "boolean", default: false, description: "Dispatch asynchronously via BeginInvoke for modal dialogs" },
      }),
    ],
  },
  {
    name: "plugin",
    description: "Discover, inspect, and invoke OTHER installed PmxEditor plugins (PE, C, Import, Export, Checker)",
    operations: [
      op("plugin", "list", "List installed PmxEditor plugins across all 5 plugin kinds", ["read", "plugin"], {
        kind: { type: "string", enum: ["all", "pe", "c", "import", "export", "checker"], default: "all", description: "Filter by plugin kind" },
        includeSelf: { type: "boolean", default: false, description: "Include PmxAgentBridge itself" },
      }),
      op("plugin", "search", "Search installed plugins by menu text, name, path, or class name", ["read", "plugin"], {
        query: { type: "string", required: true, description: "Case-insensitive substring or regex query" },
        kind: { type: "string", enum: ["all", "pe", "c", "import", "export", "checker"], default: "all", description: "Plugin kind filter" },
      }, { query: "weight" }),
      op("plugin", "info", "Get full metadata for a specific installed plugin", ["read", "plugin"], {
        target: { type: "indexOrName", required: true, description: "Composite ID (e.g. 'pe:12'), menu text, relativePath, or className" },
        kind: { type: "string", enum: ["pe", "c", "import", "export", "checker"], description: "Disambiguate numeric index" },
      }, { target: "pe:0" }),
      op("plugin", "run", "Invoke another installed PE or C-Plugin (with self-invocation guard and window diff)", ["write", "plugin"], {
        target: { type: "indexOrName", required: true, description: "Composite ID ('pe:12'/'c:3'), menuText, relativePath, or className" },
        kind: { type: "string", enum: ["pe", "c"], description: "Required if target is a plain integer" },
        async: { type: "boolean", default: false, description: "Use BeginInvoke for interactive/modal GUI plugins" },
        timeoutMs: { type: "integer", default: 15000, description: "Sync execution timeout in ms" },
      }, { target: "pe:5", async: true }),
      op("plugin", "import_ext", "Run a registered Import plugin for a file extension", ["write", "plugin"], {
        path: { type: "string", required: true, description: "File path to import" },
        ext: { type: "string", description: "Optional extension override (e.g. '.obj')" },
      }),
      op("plugin", "export_ext", "Run a registered Export plugin for a file extension", ["read", "plugin"], {
        path: { type: "string", required: true, description: "Output file path to export" },
        ext: { type: "string", description: "Optional extension override" },
      }),
      op("plugin", "check", "Run installed IPECheckerPlugin validators against the active model", ["read", "plugin"], {
        filter: { type: "string", description: "Optional checker name filter" },
      }),
    ],
  },
];
