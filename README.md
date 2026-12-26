# pmxeditor-mcp

**English** | [简体中文](README_zh.md)

[![M8ven Score](https://m8ven.ai/badge/mcp/aimidi/pmxeditor-mcp)](https://m8ven.ai/mcp/aimidi/pmxeditor-mcp?s=readme)

An open-source **MCP (Model Context Protocol)** & **CLI** bridge plugin for **PmxEditor**, combining a native C# `.NET 4.8` AnyCPU plugin (`PmxAgentBridge.dll`) with a Node.js / TypeScript server and offline PMX query engine (`mcp-cli`).

<p align="center">
  <img src="docs/media/demo_preview.gif" alt="pmxeditor-mcp live Direct3D9 demo: camera orbit, rig/physics overlays, TransformView facial morphs, 4-way multiview, and PmxForm live status bar" width="760" />
</p>

## About

`pmxeditor-mcp` exposes PmxEditor to AI agents and command-line workflows without bloating LLM context:

- **Direct3D9 Viewport Readback & 4-Way Multiview**: Captures `PmxView` (including 4-way split panes), `TransformView`, and `SubView` directly from PmxEditor's internal Direct3D9 pipeline (works even when the window is occluded), with camera presets, material/bone auto-fit framing, and single-image 4-way turnaround sheets.
- **19 Domains / 200 Operations Folded into 8 MCP Tools**: All 200 PmxEditor operations are folded into 8 compact MCP tools (< 4.5 KB total `tools/list` schema) with on-demand schema discovery (`pe_catalog` -> `pe_help` -> `pe_call` / `pe_batch`) and multi-step pipeline orchestration (`pe_batch` with atomic undo, `$alias.field` / `${alias.field}` chaining, `when` conditions, `continueOnError`, `meta.wait`, and `captureAfter`).
- **L0–L3 Live & Offline PMX 2.0/2.1 Query Engine**: Progressive inspection from global snapshot and bone-tree outline to filtered search, weight reverse-lookup, morph displacement stats, physics connectivity graphs, missing-texture audits, and 55+ model diagnostics. Powered by a zero-dependency binary PMX 2.0/2.1 parser that also runs offline without launching PmxEditor.
- **Third-Party PE Plugin UI Automation, Presets, Native Dialogs & Surface Editor**: Auto-detects installed GUI plugins (WinForms & `MetroFramework`) and 34 built-in adapters (`plugin.gui_list`), inspects/edits internal controls including `ListView` items and multi-step wizard dialogs with read-back verification (`controls`, `get_value`, `set_value`, `click`, `ui_interact`), handles native Win32 `MessageBox` dialogs off the UI thread (`plugin.dialog`), saves/loads per-part parameter presets (`preset_save`, `preset_load`), and provides a dedicated Surface Auto-Setting controller (`plugin.surface_control`).
- **Multi-PE Session Routing, Version Check & Native Status Bar**: Runs alongside multiple PmxEditor windows simultaneously (`19840..19859`), routing by port, PID, or model/window name, checks bridge/client version consistency in `pe_status`, and embeds a native bottom status bar in `PmxForm`.

## Releases (Prebuilt Download — No .NET SDK Needed)

- **Supported Environment**: `PmxEditor 0.2.5.4` (single-file AnyCPU `.NET 4.8` plugin supporting both `PmxEditor.exe` x86 and `PmxEditor_x64.exe` x64, zero third-party DLL dependencies); `Node.js 20+` for MCP / CLI.
- **Download**: [GitHub Releases `v1.0.0`](https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0)
  - [`PmxAgentBridge.dll`](https://github.com/AiMiDi/pmxeditor-mcp/releases/download/v1.0.0/PmxAgentBridge.dll) — Standalone native PmxEditor plugin.
  - [`pmxeditor-mcp-v1.0.0-win.zip`](https://github.com/AiMiDi/pmxeditor-mcp/releases/download/v1.0.0/pmxeditor-mcp-v1.0.0-win.zip) — Full bundle containing `PmxAgentBridge.dll`, prebuilt `mcp-cli/dist/`, `scripts/pe.cmd`, and `skills/pmxeditor/SKILL.md`.

## Quick Start

### 1. Install the PE Plugin

Download `PmxAgentBridge.dll` from [Releases `v1.0.0`](https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0) and copy it to:

```text
<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll
```

*(If Windows blocks the downloaded DLL, right-click `PmxAgentBridge.dll` -> Properties -> Unblock, or run `Unblock-File "<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll"`.)*

Restart PmxEditor. The plugin auto-starts its local authenticated bridge (`127.0.0.1:19840..19859`) on boot and attaches the status bar to the bottom of `PmxForm`.

- **Menu Entry**: `[編集] -> [プラグイン] -> [User] -> PmxAgentBridge (MCP/CLI)`

### 2. Configure Your MCP Client

Extract `pmxeditor-mcp-v1.0.0-win.zip` and install the Node.js runtime dependencies inside `mcp-cli`:

```powershell
cd mcp-cli
npm install --omit=dev
```

Add the `pmxeditor` server to your MCP client configuration (replace `<PmxAgentDir>` with your extracted or cloned directory using forward slashes `/`):

**Claude Desktop / Cursor / Antigravity (`mcp_config.json` / `.cursor/mcp.json`)**:

```json
{
  "mcpServers": {
    "pmxeditor": {
      "command": "node",
      "args": ["<PmxAgentDir>/mcp-cli/dist/cli.js", "mcp"]
    }
  }
}
```

**Codex (`~/.codex/config.toml`)**:

```toml
[mcp_servers.pmxeditor]
command = "node"
args = ["<PmxAgentDir>/mcp-cli/dist/cli.js", "mcp"]
```

The MCP client automatically discovers running PmxEditor instances via `%LOCALAPPDATA%\PmxAgentBridge\instance.json` (and `instances\<pid>.json`) with zero manual port or token setup.

### 3. CLI & Agent Skill

Use `scripts\pe.cmd` directly (or add `<PmxAgentDir>\scripts` to `PATH`) for live PmxEditor control or offline `.pmx` inspection:

```powershell
pe status --snapshot
pe sessions
pe query diagnostics --file "path\to\model.pmx"
pe query assets --file "path\to\model.pmx"
pe view multiview --angles front,back,left,right --out sheet.png
```

Copy [`skills/pmxeditor/SKILL.md`](skills/pmxeditor/SKILL.md) into your agent's skills directory (e.g., `~/.codex/skills/pmxeditor/SKILL.md`, `.cursor/skills/pmxeditor/SKILL.md`, or `~/.gemini/config/skills/pmxeditor/SKILL.md`) to guide agents through progressive L0–L3 querying and non-destructive editing.

## UI & Feature Showcase

### Main Window Status Bar

![PmxForm Bottom Status Bar](docs/media/demo_pe_mainform_statusbar.png)

- **Connection State**: Distinguishes waiting (`● MCP待连接`), connected (`● MCP已连接`), running (`⚡ 执行中`), and stopped (`● 已停止`), alongside the active local port.
- **Last Operation**: Shows the currently executing command, latest result or error code, elapsed time, and cumulative call count.
- **Details & History**: Click `[详情]` on the right to open the full status/log dialog, or hover to inspect the last 5 calls.

### Status & Live RPC Log Dialog

![PmxAgentBridge Status and Log Dialog](docs/media/demo_pe_statusform.png)

- **Service Info**: Displays active port, PID, listen URL, registered domain count, and bridge state.
- **Live Log & Controls**: Streams timestamped RPC and batch calls with timings, plus one-click config/token copy, Start/Stop toggle, and bottom status bar visibility toggle.

### Direct3D9 Viewport & 4-Way Multiview

![Direct3D9 4-Way Multiview Turnaround](docs/media/demo_multiview_clean.png)

- **`pe_view`**: Captures `pmxview`, 4-way split `pmxview_pane`, `transformview`, `subview`, and `mainform`, with built-in `front` / `back` / `left` / `right` / `top` / `bottom` / `iso_*` camera presets and labeled 4-way multiview contact sheets delivered as native MCP image blocks.

### Auto-Fit Focus & TransformView Pose / Morph / VMD

![Auto-Fit Face Close-Up and TransformView Live Morph](docs/media/demo_face_closeup_morph.png)

- **Framing & Preview**: Automatically frames cameras to any material or bone (`camera.fit`), and drives `TransformView` bone poses, facial morph sliders, and VMD motion playback (with automatic 30fps VMD frame conversion).

### Bones / Bodies Overlay & L0–L3 PMX Query Suite

![Bones and Rigid Bodies Overlay](docs/media/demo_overlays_bones_bodies.png)

- **Viewport Overlays**: Toggle bones, rigid bodies, joints, wireframe, and vertices on demand to cross-check rigging and physics visually alongside structured queries.
- **L0–L3 Query Suite (`pe_query`)**:
  - **L0 (`snapshot`)**: Model metadata, element counts, global bounding box, selection summary, and health overview.
  - **L1 (`bone_tree` / `materials` / `morphs` / `display_frames` / `physics`)**: Compact hierarchy and inventory tables.
  - **L2 (`search`)**: Multi-criteria filtering across all 9 entity types with pagination, field projection, and `compact` / `standard` / `full` detail tiers.
  - **L3 (`bounds` / `weights` / `morph_impact` / `physics_graph` / `assets` / `diagnostics`)**: Exact bounding boxes, forward/reverse weight distributions, morph displacement stats, physics subtrees, missing-texture audits, and 55+ diagnostic checks.

## Folded MCP Tools & Multi-Session Usage

### 8 Folded MCP Tools

| Tool | Purpose |
|---|---|
| `pe_status` | Bridge health, bridge/client `versionCheck`, model state, multi-PE session listing (`list_sessions`), and default session switching (`select_session`). |
| `pe_catalog` | Progressive discovery across all 19 domains / 200 operations by domain, search term, or tag. |
| `pe_help` | On-demand parameter schemas, types, defaults, and examples for specific `domain.action` operations. |
| `pe_query` | L0–L3 PMX query suite against live PmxEditor or offline `.pmx` files (`filePath`). |
| `pe_view` | Direct3D9 viewport capture, camera presets, and multiview sheets returned as native MCP images. |
| `pe_call` | Execute any `<domain>.<action>` operation with schema validation and response folding. |
| `pe_batch` | Multi-step pipeline orchestration (single `Ctrl+Z` atomic undo, `$alias.field` / `${alias.field}` chaining, `when` conditions, `continueOnError`, `syncNow`, `meta.wait`, optional `captureAfter`). |
| `pe_plugin` | Auto-detect installed GUI plugins, inspect/edit third-party WinForms/Metro controls (`controls`, `get_value`, `set_value`, `click`, `ui_interact`), save/load per-part presets (`preset_save`, `preset_load`), control Surface Editor (`surface_control`), and invoke PE/C/Import/Export/Checker plugins. |

**All 19 Domains (200 Operations)**: `meta` (5) · `file` (10) · `model` (11) · `ui` (8) · `view` (12) · `camera` (8) · `selection` (10) · `transform` (12) · `plugin` (21) · `query` (13) · `vertex` (12) · `face` (8) · `material` (12) · `bone` (13) · `morph` (12) · `display` (8) · `body` (9) · `joint` (8) · `softbody` (8)

### Multi-Session Routing

When multiple PmxEditor windows are open simultaneously:

- **MCP**:
  - List live windows: `pe_status(action="list_sessions")`
  - Switch default active window: `pe_status(action="select_session", session="19841" | "pid:12345" | "ModelName")` (pass `"auto"` or `"clear"` to return to auto-latest)
  - Target a single call without switching default: pass `session` on `pe_query`, `pe_view`, `pe_call`, `pe_batch`, or `pe_plugin`
- **CLI**:
  ```powershell
  pe sessions --format table
  pe session use ModelName
  pe session clear
  pe query snapshot --session 19841
  ```

Selectors match by port, `pid:<n>`, or case-insensitive substring of filename, model name, or window title. Stale PIDs are pruned automatically on discovery.

## Build from Source

### Prerequisites

- Windows with **.NET SDK** (targeting `net48` AnyCPU) and **Node.js 20+**
- **PmxEditor 0.2.5.4** (x86 or x64)

### Build & Deploy

```powershell
git clone https://github.com/AiMiDi/pmxeditor-mcp.git PmxAgent
cd PmxAgent

# Build both the C# native bridge and TypeScript MCP/CLI
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1 -PmxEditorDir "C:\path\to\PmxEditor"

# Deploy PmxAgentBridge.dll -> <PmxEditorDir>\_plugin\User\ (close PmxEditor first)
powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -PmxEditorDir "C:\path\to\PmxEditor"
```

You can also set `$env:PMX_EDITOR_DIR = "C:\path\to\PmxEditor"` instead of passing `-PmxEditorDir`. If the repo is placed directly inside `<PmxEditorDir>\PmxAgent`, `-PmxEditorDir` defaults to `..\..`.

### Run Tests

```powershell
cd .\mcp-cli
npm install
npm run build
npm test
```

### Repository Layout

```text
pmxeditor-mcp/
├── bridge/                  # C# .NET 4.8 AnyCPU native PE bridge (0 NuGet deps)
│   ├── Core/                # Contracts, reflection helpers, model sync, response shaper
│   ├── Handlers/            # 19 domain handlers (185 operations)
│   ├── Server/              # Local HttpListener (127.0.0.1:19840..19859), router, UI dispatcher
│   ├── UI/                  # PmxForm StatusBarController & StatusForm dialog
│   ├── PluginEntry.cs       # PEPluginClass entry point
│   └── PmxAgentBridge.csproj
├── mcp-cli/                 # TypeScript Folded MCP Server, CLI & offline PMX 2.0/2.1 engine
│   ├── src/
│   │   ├── bridge/          # Auto-discovery, multi-PE session manager, HTTP client, response folding
│   │   ├── catalog/         # 19-domain / 185-op catalog & parameter schemas
│   │   ├── mcp/             # Stdio MCP server & 8 folded tool handlers
│   │   ├── pmx/             # Zero-dependency binary PMX 2.0/2.1 parser & offline query engine
│   │   └── cli.ts           # `pe` CLI entry point
│   └── test/                # Unit & E2E tests
├── docs/media/              # Demo GIF & UI/viewport screenshots
├── scripts/                 # build.ps1, deploy.ps1, pe.cmd
├── skills/pmxeditor/        # Portable agent skill (SKILL.md)
├── LICENSE                  # MIT License
├── README.md
└── README_zh.md
```

## Changelog

- **`v1.0.0`** — Initial release
  - 19 PmxEditor domains / 185 operations folded into 8 MCP tools and `pe` CLI
  - L0–L3 live & offline PMX 2.0/2.1 query suite and 55+ model diagnostics
  - Multi-PE session auto-discovery, switching by port/PID/model name, and stale-PID pruning
  - Native `PmxForm` bottom status bar and live RPC log dialog
  - Unified double-precision degenerate-face threshold and `TransformView` 30fps/60fps VMD frame conversion

## Author & License

- **Author**: AiMiDi
- **Repository**: https://github.com/AiMiDi/pmxeditor-mcp
- **Releases**: https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0
- **License**: [MIT License](LICENSE)
