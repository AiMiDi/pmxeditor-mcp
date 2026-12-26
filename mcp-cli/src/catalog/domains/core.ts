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
      op("meta", "wait", "Pause execution between orchestrated pipeline steps without blocking PmxEditor UI", ["read"], {
        ms: { type: "integer", default: 200, description: "Wait duration in milliseconds (10..30000)" },
      }, { ms: 300 }),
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
    description: "Discover, inspect, invoke, and control UI widgets & presets of installed PmxEditor plugins (including auto-detected GUI adapters & Surface Editor)",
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
      op("plugin", "gui_list", "Auto-detect installed/enabled GUI plugins, their open windows, and active built-in adapters", ["read", "plugin"], {
        openOnly: { type: "boolean", default: false, description: "Only return GUI plugins that currently have an open window" },
        adaptedOnly: { type: "boolean", default: false, description: "Only return plugins with a built-in semantic adapter" },
        includeSystem: { type: "boolean", default: true, description: "Include built-in System\\ GUI plugins" },
        query: { type: "string", description: "Optional substring filter on adapter/menu/path/category" },
      }),
      op("plugin", "ui_windows", "List currently open third-party plugin WinForms windows with handles, adapters, and status bars", ["read", "plugin"], {
        includeBuiltin: { type: "boolean", default: false, description: "Include built-in PmxEditor forms" },
      }),
      op("plugin", "ui_open", "Auto-detect an installed GUI plugin and open (or reuse) its window safely (supports modeless & modal forms)", ["write", "plugin"], {
        target: { type: "indexOrName", required: true, description: "Adapter ID (e.g. 'surface_editor', 'uv_editor', 'mambo_sode'), plugin ID ('pe:25'), menuText, or path" },
        focus: { type: "boolean", default: false, description: "Focus/activate the plugin window" },
        includeControls: { type: "boolean", default: false, description: "Return compact interactive controls summary immediately" },
        timeoutMs: { type: "integer", default: 6000, description: "Timeout waiting for the plugin window to appear (ms)" },
      }, { target: "surface_editor" }),
      op("plugin", "ui_close", "Close an open third-party plugin window", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName (omittable if only one plugin window is open)" },
      }, { window: "surface_editor" }),
      op("plugin", "controls", "Enumerate internal WinForms/Metro controls, menus, and status labels of a plugin window", ["read", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        ensureOpen: { type: "boolean", default: false, description: "Automatically open the plugin if not currently open" },
        interactiveOnly: { type: "boolean", default: true, description: "Only list interactive controls & menu items (omit layout panels/labels)" },
        includeHidden: { type: "boolean", default: false, description: "Include hidden controls (inactive TabPages are always enumerated)" },
        includeMenus: { type: "boolean", default: true, description: "Include MenuStrip/ToolStrip items" },
        includeStatus: { type: "boolean", default: true, description: "Include StatusStrip labels" },
        includeBuiltin: { type: "boolean", default: false, description: "Allow inspecting built-in PmxEditor windows" },
        filter: { type: "string", description: "Filter controls by name, semanticPath, type, kind, label, or tabPage" },
        maxDepth: { type: "integer", default: 16, description: "Max control tree recursion depth" },
      }, { window: "surface_editor", ensureOpen: true }),
      op("plugin", "get_value", "Read current value(s) and metadata of one or more controls inside a plugin window", ["read", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        control: { type: "any", description: "Single control selector (semanticPath, name, text, or { name, path, text, type, container, index })" },
        controls: { type: "array", description: "Batch array of control selectors to read together" },
        ensureOpen: { type: "boolean", default: false, description: "Automatically open the plugin if not open" },
        includeStatus: { type: "boolean", default: true, description: "Include window statusBar read-back" },
      }, { window: "surface_editor", controls: ["radioPMXModel", "nudSplitH", "nudSplitC"] }),
      op("plugin", "set_value", "Modify numeric, combo, radio, checkbox, checked_listbox, trackbar, text, or tab control(s) with read-back verification", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        control: { type: "any", description: "Control selector (semanticPath, name, text, or selector object)" },
        value: { type: "any", description: "Target value (number, boolean, string, index, or array for CheckedListBox)" },
        values: { type: "object", description: "Batch map of { controlSelector: value } to set multiple controls at once" },
        checked: { type: "boolean", description: "Explicit checked flag for CheckBox/RadioButton" },
        selectedIndex: { type: "integer", description: "Explicit index for ComboBox/ListBox/TabControl" },
        selectedText: { type: "string", description: "Explicit item text for ComboBox/ListBox/TabControl" },
        checkedIndices: { type: "array", description: "Explicit checked indices for CheckedListBox/ListView" },
        ensureOpen: { type: "boolean", default: false, description: "Automatically open the plugin if not open" },
        activateTab: { type: "boolean", default: true, description: "Automatically switch ancestor TabControl to control's TabPage" },
        clamp: { type: "boolean", default: false, description: "Clamp out-of-range numeric values to [min, max] instead of erroring" },
        verify: { type: "boolean", default: true, description: "Read back after setting and report verified/mismatch" },
      }, { window: "surface_editor", control: "nudSplitH", value: 8 }),
      op("plugin", "click", "Trigger a button or menu item inside a plugin window with optional read-back", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        control: { type: "any", required: true, description: "Button or menu selector (e.g. 'btnGetModel', 'menu:mitemAnchorInitCircle', or button text)" },
        ensureOpen: { type: "boolean", default: false, description: "Automatically open the plugin if not open" },
        activateTab: { type: "boolean", default: true, description: "Switch ancestor TabControl before clicking" },
        async: { type: "boolean", default: false, description: "Dispatch click asynchronously when it opens a modal MessageBox/FileDialog" },
        readBack: { type: "array", description: "Optional control selectors to read back immediately after click" },
        invalidateModel: { type: "boolean", default: true, description: "Invalidate cached bridge PMX after click" },
        timeoutMs: { type: "integer", default: 15000, description: "Click execution timeout in ms" },
      }, { window: "surface_editor", control: "btnGetModel" }),
      op("plugin", "ui_interact", "Execute a multi-step sequence of plugin UI actions (set/get/click/select_tab/assert/preset_save/preset_load/wait/close) with unified read-back and optional window capture", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        steps: { type: "array", required: true, description: "Steps: [{ action: 'set'|'get'|'click'|'select_tab'|'assert'|'preset_save'|'preset_load'|'wait'|'close', control?, value?, equals?, tab?, name?, part?, ms?, async?, continueOnError? }]" },
        ensureOpen: { type: "boolean", default: true, description: "Automatically open the plugin if not open" },
        stopOnError: { type: "boolean", default: true, description: "Abort sequence on first step error" },
        readBack: { type: "array", description: "Controls to read back at the end of the sequence" },
        captureAfter: { type: "boolean", default: false, description: "Capture the plugin window screenshot after interaction" },
        timeoutMs: { type: "integer", default: 15000, description: "Per-step timeout in ms" },
      }),
      op("plugin", "preset_save", "Save all editable control values of a plugin window as a named / per-part JSON preset", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Window handle, adapterId, plugin ID, title, or typeName" },
        name: { type: "string", description: "Preset name (defaults to 'part' if omitted)" },
        part: { type: "string", description: "Body/garment part tag (e.g. 'skirt', 'hair_back', 'sleeve', 'ribbon')" },
        description: { type: "string", description: "Optional human-readable preset notes" },
        path: { type: "string", description: "Optional custom JSON output path (defaults to %LOCALAPPDATA%\\PmxAgentBridge\\plugin-presets\\...)" },
        ensureOpen: { type: "boolean", default: false, description: "Open plugin window if not already open" },
        skipModelSpecific: { type: "boolean", default: false, description: "Exclude model-specific bone/body index selectors" },
        includeControls: { type: "array", description: "Optional whitelist of control names/semanticPaths to save" },
        excludeControls: { type: "array", description: "Optional blacklist of control names/semanticPaths to skip" },
      }, { window: "surface_editor", name: "skirt_long_v1", part: "skirt" }),
      op("plugin", "preset_load", "Restore a saved plugin parameter preset by part/name/path in dependency-safe order with read-back verification", ["write", "plugin"], {
        window: { type: "indexOrName", description: "Optional target plugin/window (auto-detected from preset metadata when omitted)" },
        name: { type: "string", description: "Preset name to load" },
        part: { type: "string", description: "Part tag to match (e.g. 'skirt', 'hair_back')" },
        path: { type: "string", description: "Explicit preset JSON file path" },
        ensureOpen: { type: "boolean", default: true, description: "Automatically open the target plugin window if closed" },
        skipModelSpecific: { type: "boolean", default: true, description: "Skip model-specific bone/body index selectors when restoring across models" },
        onlyControls: { type: "array", description: "Optional whitelist of controls to restore" },
        excludeControls: { type: "array", description: "Optional blacklist of controls to skip" },
      }, { window: "surface_editor", part: "skirt" }),
      op("plugin", "presets", "List saved plugin parameter presets (filterable by plugin or part)", ["read", "plugin"], {
        plugin: { type: "string", description: "Optional plugin/adapter filter" },
        part: { type: "string", description: "Optional part tag filter" },
      }),
      op("plugin", "surface_control", "Dedicated controller for Surface Auto-Setting plugin (PMDESurfaceEditor): switch PMX/PMD, read selection, set splitH/splitC & options, trigger actions, and read back verified state", ["write", "plugin"], {
        ensureOpen: { type: "boolean", default: true, description: "Auto-detect & open Surface Editor window if not open" },
        mode: { type: "string", enum: ["pmx", "pmd"], description: "Switch target model mode (radioPMXModel / radioPMDModel)" },
        retryMode: { type: "string", enum: ["pmx", "pmd"], description: "Switch retry tab model mode (radioRPmx / radioRPmd)" },
        getModel: { type: "boolean", default: false, description: "Click btnGetModel to refresh model data from PmxEditor" },
        readSelection: { type: "any", description: "Read selected vertices from PmxView (true / 'get_view' / 'show_view')" },
        preserveSettings: { type: "boolean", default: true, description: "Preserve existing splitH/splitC/surfaceType/curve/prefix settings when re-reading selection via btnGetModel" },
        splitH: { type: "integer", description: "Vertical divisions (nudSplitH)" },
        splitC: { type: "integer", description: "Horizontal/circumferential divisions (nudSplitC)" },
        surfaceType: { type: "string", enum: ["open", "close"], description: "Open or closed surface (radioSurfaceOpen / radioSurfaceClose)" },
        curveHeight: { type: "indexOrName", description: "Vertical curve algorithm (cbCurveHeight)" },
        curveCircle: { type: "indexOrName", description: "Horizontal curve algorithm (cbCurveCircle)" },
        jointBone: { type: "indexOrName", description: "Parent attachment bone (comboBoxJBone)" },
        jointBody: { type: "indexOrName", description: "Parent attachment rigid body (comboBoxJBody)" },
        jointedWeight: { type: "boolean", description: "Include joint bone weight (checkJointedWeight)" },
        prefix: { type: "object", description: "Naming prefixes: { bone?, body?, joint?, sideJoint? }" },
        enableSideJoints: { type: "any", description: "Side-joint rows to enable ('all', 'none', or int[])" },
        tab: { type: "indexOrName", description: "Switch active tabPage in tabControl1" },
        controls: { type: "object", description: "Optional extra control values map (e.g. bodyControl/nudBodyMass, jointControl/nudSpringRotX)" },
        action: { type: "string", enum: ["none", "get_model", "read_selection", "init", "anchor", "parameter", "retry_begin", "retry_end", "retry_index_model", "anchor_init_circle", "anchor_init_plate", "anchor_realign", "anchor_mirror_l2r", "anchor_mirror_r2l", "anchor_mirror_f2b", "anchor_mirror_b2f", "clear_all"], default: "none", description: "Optional button/menu action to click after setting parameters" },
        asyncAction: { type: "boolean", default: false, description: "Dispatch action asynchronously" },
        closeAfter: { type: "boolean", default: false, description: "Close Surface Editor window after read-back" },
      }, { mode: "pmx", readSelection: true, splitH: 6, splitC: 8 }),
      op("plugin", "dialog", "Inspect or dismiss native Win32 MessageBox (#32770) dialogs owned by PmxEditor off the UI thread (works even when a modal popup blocks PE)", ["write", "plugin"], {
        title: { type: "string", description: "Optional dialog title substring filter" },
        click: { type: "string", description: "Button label or alias to click ('ok', 'cancel', 'yes', 'no', '确定', 'はい', or controlId)" },
        close: { type: "boolean", default: false, description: "Send WM_CLOSE to the first matching dialog" },
        waitMs: { type: "integer", default: 0, description: "Optional wait up to N ms (0..10000) for a dialog to appear" },
      }, { click: "ok", waitMs: 1000 }),
    ],
  },
];
