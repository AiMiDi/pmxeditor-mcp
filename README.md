# PmxAgent — PmxEditor Folded MCP Server, CLI & PMX Query Suite

A native **PmxEditor 0.2.5.4** bridge plugin (`PmxAgentBridge.dll`) paired with a fast Node.js / TypeScript **Folded MCP Server**, **CLI (`pe`)**, **Portable Agent Skill**, and **Zero-Dependency Offline PMX 2.0/2.1 Query Engine**.

## Showcase

<p align="center">
  <img src="docs/media/demo_preview.gif" alt="PmxAgent live Direct3D9 demo: 360° camera orbit, rig/physics overlays, TransformView live facial morphs, 4-way turnaround, and live PmxForm MCP status bar" width="760" />
  <br />
  <sub><em>Live Direct3D9 demo driven by PmxAgent: 360° <code>camera.orbit</code> → bones/bodies/wireframe overlays → <code>camera.fit</code> face zoom + <code>TransformView</code> live blink/smile morphs → 4-way <code>multiview</code> turnaround, with real-time <code>PmxForm</code> status bar telemetry.</em></sub>
</p>

| Live `PmxForm` Status Bar | Bridge Diagnostics & Live Log (`[详情]`) |
| :---: | :---: |
| ![Live PmxForm Status Bar](docs/media/demo_pe_mainform_statusbar.png) | ![PmxAgentBridge StatusForm Dialog](docs/media/demo_pe_statusform.png) |
| Native 24px `StatusStrip` embedded at the bottom of `PmxForm` showing connection state, port, last op + timing, and call count. | One-click `[详情]` dialog with Start/Stop controls, token copy, status bar toggle, and real-time RPC log. |

| 4-Way Multi-View Turnaround (`view.capture_multiview`) | Rig & Physics Overlay Inspection (`bones` + `bodies`) |
| :---: | :---: |
| ![4-Way Multi-View Turnaround](docs/media/demo_multiview_clean.png) | ![Rig and Physics Overlay](docs/media/demo_overlays_bones_bodies.png) |
| Single-image labeled `FRONT / BACK / LEFT / RIGHT` studio contact sheet delivered directly as a native MCP `image` block. | Isometric viewport with live Direct3D9 readback of bones and rigid-body physics capsules. |

<p align="center">
  <img src="docs/media/demo_face_closeup_morph.png" alt="Auto-fit face close-up and TransformView live smile morph and bone pose" width="760" />
  <br />
  <sub><em>Left: automatic <code>camera.fit</code> targeting the face material. Right: live <code>TransformView</code> facial morph (<code>笑い=1.0</code>) and bone pose manipulation with 3D gizmo.</em></sub>
</p>

## Highlights

- **Live PmxForm Status Bar & Diagnostics Dialog**: Embeds a lightweight native 24px `StatusStrip` at the bottom of PmxEditor's main window (`PmxForm`) showing live bridge state (`● MCP待连接` / `● MCP已连接` / `⚡ 执行中` / `● 已停止`), port/PID, width-aware last operation + timing + error code, cumulative call count & recency, and a one-click **`[详情]`** button that opens the full `StatusForm` (Start/Stop, token copy, status bar toggle, and live operation log).
- **100% PmxEditor Coverage with Context Folding (8 MCP Tools / 185 Ops)**: All **185 operations** across **19 domains** are folded into **8 compact MCP tools** (~3.5 KB total `tools/list` schema) so initial LLM context stays minimal while every capability remains discoverable on demand (`pe_catalog` → `pe_help` → `pe_call` / `pe_batch`).
- **First-Class Multi-PE Session Support**: Run multiple PmxEditor instances side by side (`19840..19859`), auto-discover live instances with stale-PID pruning, list/switch active sessions (`pe_status` / `pe sessions` / `pe session use`), or target any window per call via `session` / `--session` by port, `pid:<n>`, or filename/model/window substring.
- **L0–L3 Live & Offline PMX 2.0/2.1 Query Suite**: 13 structured query kinds (`snapshot`, `bone_tree`, `materials`, `morphs`, `display_frames`, `physics`, `search`, `bounds`, `weights`, `morph_impact`, `physics_graph`, `assets`, `diagnostics`) that work **live** against PmxEditor or **offline** directly on any `.pmx` file (`filePath` / `--file`) without launching PmxEditor.
- **Direct3D9 Visual Perception & Multi-View Contact Sheets**: GPU readback of `PmxView` (including 4-way split panes), `TransformView`, `SubView`, and WinForms `PrintWindow` fallback, plus MMD camera presets (`front`, `back`, `left`, `right`, `top`, `bottom`, `iso_*`, `fit`) and single-image labeled `multiview` contact sheets returned as native MCP `image` blocks.
- **Other Plugin Orchestration**: Discover, inspect, and invoke other installed PE, C-Plugin, Import, Export, and Checker plugins with self-invocation guards, window diffing, and non-blocking `async` dispatch for modal GUI plugins.
- **Atomic Undo Batches & Response Folding**: `pe_batch` commits multi-step edits as a single PmxEditor Undo entry (with `$alias.field` output chaining and optional `captureAfter` screenshot). Both bridge and client enforce pagination, field projection, detail tiers, and hard `maxChars` JSON-safe truncation guards.

---

## Repository Layout

```text
PmxAgent/
├── bridge/                         # C# .NET 4.8 AnyCPU PE Native Bridge (0 NuGet deps)
│   ├── Core/                       # Contracts, reflection helpers, model sync, response shaper
│   ├── Handlers/                   # 19 domain handlers (185 operations)
│   ├── Server/                     # Local HttpListener (127.0.0.1:19840..19859), router, UI dispatcher
│   ├── UI/                         # Live PmxForm StatusBarController + StatusForm dialog
│   ├── PluginEntry.cs              # PEPluginClass entry point (auto-starts on PmxEditor boot)
│   └── PmxAgentBridge.csproj       # Portable via -p:PmxEditorDir / $env:PMX_EDITOR_DIR (fallback: ..\..)
├── mcp-cli/                        # TypeScript Folded MCP Server + CLI + Offline PMX 2.0/2.1 Engine
│   ├── src/
│   │   ├── bridge/                 # Auto-discovery, multi-PE session manager, HTTP client, response folding
│   │   ├── catalog/                # 19-domain / 185-op catalog & parameter schemas
│   │   ├── mcp/                    # Stdio MCP server & 8 folded tool handlers
│   │   ├── pmx/                    # Zero-dependency binary PMX 2.0/2.1 parser & offline query engine
│   │   └── cli.ts                  # `pe` CLI entry point
│   └── test/                       # Unit & E2E tests (catalog, folding, PMX parser, multi-session, MCP E2E)
├── docs/
│   └── media/                      # Showcase GIF & UI/viewport screenshots
├── scripts/
│   ├── build.ps1                   # Build C# bridge + TypeScript mcp-cli (supports -PmxEditorDir)
│   ├── deploy.ps1                  # Deploy PmxAgentBridge.dll -> <PmxEditorDir>\_plugin\User\
│   └── pe.cmd                      # Windows CLI launcher
├── skills/
│   └── pmxeditor/SKILL.md          # Portable agent skill template for Codex / Cursor / Antigravity
├── LICENSE                         # MIT License
└── README.md
```

- **Bridge Auto-Discovery & Multi-Instance**: On startup, `PmxAgentBridge.dll` binds `http://127.0.0.1:19840..19859`, generates a per-session bearer token, and writes `%LOCALAPPDATA%\PmxAgentBridge\instances\<pid>.json` + `instance.json`. Both MCP and CLI auto-discover all live instances, prune dead-PID entries, and support pinning a default session in `%LOCALAPPDATA%\PmxAgentBridge\active_session.json` (override via `--session`, `--url`, `--port`, `--token`, or `PMX_AGENT_SESSION` / `PMX_AGENT_URL` / `PMX_AGENT_PORT` / `PMX_AGENT_TOKEN` / `PMX_AGENT_DISCOVERY_DIR`).

---

## Quick Install from GitHub Releases (No .NET SDK Needed)

Prebuilt binaries are published on [**GitHub Releases**](https://github.com/AiMiDi/pmxeditor-mcp/releases/latest) — you only need **PmxEditor 0.2.5.4** (`PmxEditor.exe` or `PmxEditor_x64.exe`) and **Node.js 20+** (no .NET SDK required):

1. **Install the PmxEditor plugin (`PmxAgentBridge.dll`)**:
   - Download **`PmxAgentBridge.dll`** from the [latest release](https://github.com/AiMiDi/pmxeditor-mcp/releases/latest) and copy it into `<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll`.
   - *(If Windows blocks downloaded DLLs, right-click `PmxAgentBridge.dll` → **Properties** → **Unblock**, or run `Unblock-File "<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll"`.)*
   - Launch `PmxEditor.exe` or `PmxEditor_x64.exe` — the bridge auto-starts on `127.0.0.1:19840..19859` and attaches the live status bar to the bottom of `PmxForm`.
2. **Install the prebuilt MCP Server & CLI (`pmxeditor-mcp-v1.0.0-win.zip`)**:
   - Download **`pmxeditor-mcp-v1.0.0-win.zip`** from the [latest release](https://github.com/AiMiDi/pmxeditor-mcp/releases/latest) (also includes `_plugin/User/PmxAgentBridge.dll`, prebuilt `mcp-cli/dist/`, `scripts/pe.cmd`, and `skills/pmxeditor/SKILL.md`).
   - Extract it anywhere (for example `C:\Tools\PmxAgent`) and install the lightweight Node.js runtime dependencies:
     ```powershell
     cd C:\Tools\PmxAgent\mcp-cli
     npm install --omit=dev
     ```
   - Wire your MCP client (`Codex`, `Claude Desktop`, `Cursor`, `Antigravity`) in [MCP Client & Agent Skill Configuration](#mcp-client--agent-skill-configuration) below, or test directly with `..\scripts\pe.cmd status --snapshot`.

---

## Build & Deploy from Source

### Prerequisites
- Windows with **.NET SDK** (supporting `net48` AnyCPU builds) and **Node.js 20+** (verified on Node 24)
- **PmxEditor 0.2.5.4** (works with both `PmxEditor.exe` x86 and `PmxEditor_x64.exe` x64)

### Option A: Clone Anywhere & Build with `-PmxEditorDir`
```powershell
git clone https://github.com/AiMiDi/pmxeditor-mcp.git PmxAgent
cd PmxAgent

# Build both C# bridge and TypeScript MCP/CLI by pointing to your PmxEditor installation
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1 -PmxEditorDir "C:\path\to\PmxEditor"

# Deploy PmxAgentBridge.dll into <PmxEditorDir>\_plugin\User\ (close PmxEditor first)
powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -PmxEditorDir "C:\path\to\PmxEditor"
```
You can also set `$env:PMX_EDITOR_DIR = "C:\path\to\PmxEditor"` once in your shell or environment variables instead of passing `-PmxEditorDir` each time.

### Option B: In-Place Inside `<PmxEditorDir>\PmxAgent`
If the repository lives directly inside `<PmxEditorDir>\PmxAgent`, `-PmxEditorDir` defaults automatically to the parent directory (`..\..`):
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1
```

### Build & Test Components Individually
```powershell
# 1. C# Native Bridge (single self-contained DLL)
dotnet build .\bridge\PmxAgentBridge.csproj -c Release -p:PmxEditorDir="C:\path\to\PmxEditor"

# 2. TypeScript MCP Server, CLI & Test Suite
cd .\mcp-cli
npm install
npm run build
npm test
```

Once `PmxAgentBridge.dll` is deployed to `<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll`, launch `PmxEditor.exe` or `PmxEditor_x64.exe`:
- The bridge auto-starts on bootup and attaches the live status bar to the bottom of `PmxForm`.
- You can also open the full status/log window via `[編集] -> [プラグイン] -> [User] -> PmxAgentBridge (MCP/CLI)` or by clicking **`[详情]`** on the status bar.

---

## MCP Client & Agent Skill Configuration

Replace `<PmxAgentDir>` below with your local clone path (using forward slashes `/` in JSON/TOML, e.g. `C:/Tools/PmxAgent`).

### Codex (`~/.codex/config.toml`)
```toml
[mcp_servers.pmxeditor]
command = "node"
args = ["<PmxAgentDir>/mcp-cli/dist/cli.js", "mcp"]
```

### Claude Desktop (`%APPDATA%\Claude\claude_desktop_config.json`)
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

### Cursor (`.cursor/mcp.json`) / Antigravity (`mcp_config.json`)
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
*(Auto-discovery via `%LOCALAPPDATA%\PmxAgentBridge\instances\` works out of the box with zero `env` settings. Optionally add `"env": { "PMX_AGENT_PORT": "19840" }` or `"PMX_AGENT_SESSION": "19840"` to pin a specific instance.)*

### Installing the Portable Agent Skill
Copy [`skills/pmxeditor/SKILL.md`](skills/pmxeditor/SKILL.md) into your agent's skills directory (for example `~/.codex/skills/pmxeditor/SKILL.md`, `.cursor/skills/pmxeditor/SKILL.md`, or `~/.gemini/config/skills/pmxeditor/SKILL.md`) and replace `<PmxAgent路径>` with your local `PmxAgent` path if you also use the CLI fallback.

---

## Folded MCP Tool Surface (8 Tools Only)

| Tool | Purpose |
|---|---|
| `pe_status` | Bridge health, multi-PE `list_sessions` / `select_session`, PE version/arch, current file, dirty flag, optional L0 snapshot |
| `pe_catalog` | Progressive discovery: list 19 domains → filter by `domain`, `search`, or `tag` |
| `pe_help` | Fetch full parameter schemas, types, defaults, and examples for 1..N `domain.action` ops |
| `pe_query` | Dedicated L0–L3 PMX Information Query Suite (live PE scene with optional `session`, OR offline `.pmx` via `filePath`) |
| `pe_view` | Capture `pmxview`, `pmxview_pane`, `transformview`, `subview`, `mainform`, `window`, or `multiview` sheet as native MCP `image` (optional `session`) |
| `pe_call` | Execute any `<domain>.<action>` with catalog validation, response folding, and optional `session` |
| `pe_batch` | Multi-step atomic pipeline (1 Undo step, `$alias.field` refs, optional `captureAfter` screenshot and `session`) |
| `pe_plugin` | List, search, inspect, or run other installed PE/C/Import/Export/Checker plugins (optional `session`) |

### Multi-PE Session Targeting (MCP)
When multiple PmxEditor windows are open simultaneously:
- **List all live sessions**: `pe_status(action="list_sessions")` returns `{ count, activeSession, sessions }` with `port`, `pid`, `currentFile`, `modelName`, `windowTitle`, `dirty`, `uiBusy`, `active`. (Default `pe_status()` also includes `sessions` + `activeSession` automatically when >1 PE window is live.)
- **Switch default session**: `pe_status(action="select_session", session="19841" | "pid:12345" | "MyModel")` sets the MCP server's active session; pass `"auto"` or `"clear"` to return to auto-latest.
- **Per-call override**: Pass `session` on `pe_query`, `pe_view`, `pe_call`, `pe_batch`, or `pe_plugin` to target another PE window for that single call without changing the default. Whenever >1 session is live (or `session` is explicitly set), responses include `meta.session: { pid, port, currentFile }`.
- Selectors match exact port, `pid:<n>` / numeric PID, or case-insensitive substring of `currentFile` / `modelName` / `windowTitle` (ambiguous matches fail fast with `AMBIGUOUS_SESSION`; unknown matches fail with `SESSION_NOT_FOUND` listing all live sessions).

### Recommended Agent Workflow
1. **Orient (L0 + Visual)**: Call `pe_query(kind="snapshot")` and `pe_view(action="multiview", angles=["front","back","left","right"])`.
2. **Drill Down (L1 → L2 → L3)**: Inspect structure via `pe_query(kind="bone_tree"|"materials"|"morphs"|"physics")`, filter via `pe_query(kind="search", entity="...", filters={...})`, or diagnose via `pe_query(kind="weights"|"assets"|"diagnostics")`.
3. **Discover & Edit**: Call `pe_catalog(domain="bone")` → `pe_help(operation="bone.create")` → `pe_call(...)` or `pe_batch(steps=[...], atomicUndo=true, captureAfter={preset:"iso_fr"})`.

---

## CLI Cheat Sheet (`pe`)

Add `<PmxAgentDir>\scripts` to your `PATH` (or invoke `scripts\pe.cmd` directly):

```powershell
# Health, Multi-PE Sessions & Catalog
pe status --snapshot
pe sessions --format table          # alias: pe session list
pe session use MyModel              # pin default active session (port | pid:<n> | substring)
pe session clear                    # clear pinned default session (revert to auto-latest)
pe query snapshot --session 19841   # target a specific PE window for one command
pe catalog
pe catalog bone
pe catalog --search weight
pe help bone.create bone.set_ik

# L0-L3 Queries (live PmxEditor OR offline with --file)
pe query snapshot --file "C:\models\avatar.pmx"
pe query bone_tree --format outline --max-depth 4 --file "C:\models\avatar.pmx"
pe query materials --file "C:\models\avatar.pmx"
pe query search bone --has-ik true --detail standard --file "C:\models\avatar.pmx"
pe query weights --mode unnormalized --file "C:\models\avatar.pmx"
pe query assets --file "C:\models\avatar.pmx"
pe query diagnostics --severity warning --file "C:\models\avatar.pmx"

# Visual Capture
pe view capture --preset front --max-width 1024 --out front.png
pe view multiview --angles front,back,left,right --out sheet.png

# Other Installed PE Plugins
pe plugin list
pe plugin search weight
pe plugin run pe:5 --async

# Atomic Batches & Any Domain Operation
pe batch --json '[{"operation":"bone.create","params":{"name":"AccRoot","position":[0,10,0]},"as":"root"},{"operation":"body.create","params":{"name":"AccBody","bone":"$root.index"}}]'
pe material list --fields index,name,faceCount --format table
pe vertex normalize_weights --selected-only true

# Start Stdio MCP Server
pe mcp
```

### Exit Codes
- `0`: Success
- `1`: Bridge RPC / operation error
- `2`: CLI usage or parameter validation error
- `3`: PmxEditor bridge unreachable (launch PmxEditor or pass `--file` for offline `.pmx` queries)

---

## All 19 Domains (185 Operations)

`meta` (4) · `file` (10) · `model` (11) · `ui` (8) · `view` (12) · `camera` (8) · `selection` (10) · `transform` (12) · `plugin` (7) · `query` (13) · `vertex` (12) · `face` (8) · `material` (12) · `bone` (13) · `morph` (12) · `display` (8) · `body` (9) · `joint` (8) · `softbody` (8)

---

## License

Licensed under the [MIT License](LICENSE).
