---
name: pmxeditor
description: Inspect, diagnose, render, and edit MMD/PMX 2.0 & 2.1 models via PmxAgent's folded MCP server or CLI (`pe`), supporting live PmxEditor windows (including multi-PE sessions) and offline `.pmx` files.
---

# PmxEditor Agent Skill (PmxAgent)

Use this skill whenever the user wants to inspect, diagnose, visualize, batch-edit, rig, or check MMD `.pmx` models through **PmxEditor** or PmxAgent's offline PMX query engine.

## Setup (Portable Template)

- **Preferred**: Configure the `pmxeditor` MCP server in your client (Codex, Cursor, Claude Desktop, or Antigravity) pointing to `<PmxAgent路径>/mcp-cli/dist/cli.js` with argument `mcp`.
- **CLI fallback**: Run `<PmxAgent路径>\scripts\pe.cmd ...` (or `pe ...` if `<PmxAgent路径>\scripts` is on `PATH`).
- **Offline mode**: All `pe_query` / `pe query` commands work without PmxEditor running when you pass `filePath` (MCP) or `--file "<model.pmx>"` (CLI).

---

## Core Tool Surface (8 Folded MCP Tools, 185 Ops across 19 Domains)

| MCP Tool | CLI Equivalent | Purpose |
|---|---|---|
| `pe_status` | `pe status` / `pe sessions` / `pe session use` | Check live bridge health, list or switch active PmxEditor windows, optionally grab an L0 snapshot |
| `pe_catalog` | `pe catalog [domain] [--search ...] [--tag ...]` | Progressive discovery across 19 domains (`meta`, `file`, `model`, `ui`, `view`, `camera`, `selection`, `transform`, `plugin`, `query`, `vertex`, `face`, `material`, `bone`, `morph`, `display`, `body`, `joint`, `softbody`) |
| `pe_help` | `pe help <op1> [op2...]` | Fetch exact parameter schema, types, defaults, and examples for 1..N `domain.action` ops |
| `pe_query` | `pe query <kind> [--file <pmx>]` | L0–L3 PMX query suite (`snapshot`, `bone_tree`, `materials`, `morphs`, `display_frames`, `physics`, `search`, `bounds`, `weights`, `morph_impact`, `physics_graph`, `assets`, `diagnostics`) |
| `pe_view` | `pe view capture` / `pe view multiview` | Capture `pmxview`, `pmxview_pane`, `transformview`, `subview`, `mainform`, `window`, or a labeled `multiview` contact sheet |
| `pe_call` | `pe <domain> <action> [flags]` | Execute any single `<domain>.<action>` operation |
| `pe_batch` | `pe batch --json '[...]'` | Execute multi-step atomic edits as **1 Undo entry**, with `$alias.field` output chaining and optional `captureAfter` |
| `pe_plugin` | `pe plugin list\|search\|info\|run` | Discover, inspect, and invoke other installed PE/C/Import/Export/Checker plugins |

---

## Recommended Workflow

### 1. Check Session & Orient First (L0 + Visual)
1. Call `pe_status(includeSnapshot=true)` (or `pe_status(action="list_sessions")` if multiple PmxEditor windows might be open).
   - If multiple PE windows are active, select the right one with `pe_status(action="select_session", session="<port|pid:N|filename substring>")` or pass `session` per call.
   - If PmxEditor is not open and the task is read-only inspection, use `pe_query(..., filePath="<path.pmx>")` offline.
2. For visual tasks (layout, clipping, proportions, material appearance, pose/rig check), capture a compact contact sheet first:
   - `pe_view(action="multiview", angles=["front", "back", "left", "right"])`

### 2. Drill Down with Context Folding (L1 -> L2 -> L3)
- **Never dump raw vertex/face arrays** into context. Always start with L1 summaries (`bone_tree`, `materials`, `morphs`, `physics`, `display_frames`) and use `search`, `fields`, `offset`, `limit`, `detail: "compact" | "standard"`, and `maxChars`.
- Run `pe_query(kind="diagnostics")` and `pe_query(kind="assets")` early when debugging broken textures, unnormalized weights, orphan bones, invalid physics links, or missing display frame entries.

### 3. Discover Before Mutating
- Before calling any unfamiliar write operation, call `pe_catalog(domain="...")` -> `pe_help(operation="domain.action")` to verify exact parameter names and defaults.
- Group related edits into `pe_batch(steps=[...], atomicUndo=true, captureAfter={"preset": "iso_fr"})` so the user can revert cleanly with a single `Ctrl+Z` in PmxEditor.

### 4. Verify & Report
- After rigging, weight, material, or physics edits:
  1. Re-run `pe_query(kind="diagnostics")` (and `weights` / `physics_graph` as relevant) to ensure no regressions were introduced.
  2. Capture a visual check (`pe_view`) when geometry, materials, or transforms changed.
- When saving changes, prefer saving to a new filename or confirming with the user before overwriting an original `.pmx` file.

---

## Multi-PE Session Targeting Rules

- Selectors accept:
  - Port number (e.g. `"19841"`)
  - Process ID (`"pid:12345"` or `"12345"`)
  - Case-insensitive substring of the open `.pmx` filename, model name, or window title
- Pass `session` on `pe_query`, `pe_view`, `pe_call`, `pe_batch`, or `pe_plugin` for single-call targeting without changing the default active session.
- On CLI:
  ```powershell
  <PmxAgent路径>\scripts\pe.cmd sessions --format table
  <PmxAgent路径>\scripts\pe.cmd session use <selector>
  <PmxAgent路径>\scripts\pe.cmd query snapshot --session 19841
  ```

---

## Guardrails

- **Protect source models**: Do not overwrite a user's source `.pmx` without explicit approval; prefer saving to a copy or leaving changes unsaved in PmxEditor for user review.
- **Keep Undo atomic**: Prefer `pe_batch` with `atomicUndo: true` for multi-step modifications.
- **Modal plugins**: When invoking GUI-heavy third-party plugins via `pe_plugin`, prefer `async: true` (`--async`) so the bridge HTTP call does not block waiting on a modal dialog.
- **Live status feedback**: PmxAgentBridge renders a native bottom status bar on PmxEditor's main `PmxForm` showing live connection state, running/last op, call count, and a `[详情]` button for inspecting the full bridge log.
