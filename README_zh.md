# pmxeditor-mcp

[English](README.md) | **简体中文**

[![M8ven Score](https://m8ven.ai/badge/mcp/aimidi/pmxeditor-mcp)](https://m8ven.ai/mcp/aimidi/pmxeditor-mcp?s=readme)

面向 **PmxEditor** 的开源 **MCP（Model Context Protocol）** 与 **CLI** 智能体桥接插件，由 C# `.NET 4.8` AnyCPU 原生插件（`PmxAgentBridge.dll`）和 Node.js / TypeScript 服务端与离线 PMX 查询引擎（`mcp-cli`）组成。

<p align="center">
  <img src="docs/media/demo_preview.gif" alt="pmxeditor-mcp 实时 Direct3D9 演示：相机环绕、骨骼物理叠加、TransformView 表情演示、四视图拼图与 PmxForm 状态说明栏" width="760" />
</p>

## 关于

`pmxeditor-mcp` 将 PmxEditor 的建模、检查与渲染能力以极低上下文开销开放给 AI 智能体和命令行工作流：

- **视口画面回读与四视图**：通过 PmxEditor 内部 Direct3D9 直接回读 `PmxView`（含四分屏）、`TransformView` 与 `SubView` 画面（窗口被遮挡时也可截图），支持预设视角、按材质/骨骼自动聚焦与四视图拼图。
- **全量操作、上下文折叠与多步编排**：覆盖 PmxEditor 19 个域共 200 项操作，对外折叠为 8 个核心 MCP 工具（工具定义总计 < 4.5 KB），支持按需拉取参数说明（`pe_catalog` -> `pe_help` -> `pe_call` / `pe_batch`）以及跨域流水线编排（原子单步 `Ctrl+Z` 撤销、`$alias.field`/`${alias.field}` 参数引用、`when` 条件执行、`continueOnError` 单步容错、`meta.wait` 等待与 `captureAfter` 自动截屏）。
- **四层粒度 PMX 查询（L0–L3）**：支持全局概览、骨骼树大纲、材质/表情/物理清单、条件筛选分页，以及权重反查、表情影响统计、物理连接图、贴图缺失审计和 55+ 项模型体检；内置零依赖 PMX 2.0 / 2.1 二进制解析器，无需启动 PmxEditor 即可离线查询。
- **第三方插件控件自动化、预设、原生弹窗处理与曲面专控**：自动检测当前 PE 已安装/启用的有界面插件（支持标准 WinForms、`ListView` 多列项、多步向导窗体与 `MetroFramework` 控件，内置 34 个常见插件适配器），支持控件枚举、读写回读确认、点击、多步交互（`controls` / `get_value` / `set_value` / `click` / `ui_interact`）、免 UI 线程阻塞读取/点击原生 Win32 `MessageBox` 弹窗（`plugin.dialog`）、按部件保存/恢复参数预设（`preset_save` / `preset_load`）以及曲面自动设定插件专控接口（`plugin.surface_control`）。
- **多 PE 会话协同、版本校验与原生状态栏**：支持同时运行多个 PmxEditor 窗口（`19840..19859`）并按端口、PID 或模型名称切换；`pe_status` 自动核对桥接与客户端版本一致性；`PmxForm` 主窗口底部嵌入原生状态说明栏，实时显示连接与操作状态。

## 发行版（预编译下载，免装 .NET SDK）

- **支持环境**：`PmxEditor 0.2.5.4`（单文件 AnyCPU `.NET 4.8` 插件，同时兼容 `PmxEditor.exe` x86 与 `PmxEditor_x64.exe` x64，零第三方 DLL 依赖）；MCP / CLI 需 `Node.js 20+`。
- **下载地址**：[GitHub Releases `v1.0.0`](https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0)
  - [`PmxAgentBridge.dll`](https://github.com/AiMiDi/pmxeditor-mcp/releases/download/v1.0.0/PmxAgentBridge.dll) — 单文件 PE 原生插件本体。
  - [`pmxeditor-mcp-v1.0.0-win.zip`](https://github.com/AiMiDi/pmxeditor-mcp/releases/download/v1.0.0/pmxeditor-mcp-v1.0.0-win.zip) — 完整预编译压缩包，包含 `PmxAgentBridge.dll`、已编译的 `mcp-cli/dist/`、命令行入口 `scripts/pe.cmd` 与技能模板 `skills/pmxeditor/SKILL.md`。

## 使用方法

### 1. 安装 PE 插件

从 [Releases `v1.0.0`](https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0) 下载 `PmxAgentBridge.dll`，复制到：

```text
<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll
```

*（如 Windows 拦截了下载的 DLL，右键 `PmxAgentBridge.dll` -> 属性 -> 勾选“解除锁定”，或执行 `Unblock-File "<PmxEditorDir>\_plugin\User\PmxAgentBridge.dll"`。）*

重启 PmxEditor。插件会在启动时自动运行本地鉴权桥接服务（`127.0.0.1:19840..19859`），并在 `PmxForm` 主窗口底部显示状态说明栏。

- **菜单入口**：`[編集] -> [プラグイン] -> [User] -> PmxAgentBridge (MCP/CLI)`

### 2. 配置 MCP 客户端

解压 `pmxeditor-mcp-v1.0.0-win.zip`，在 `mcp-cli` 目录安装运行依赖：

```powershell
cd mcp-cli
npm install --omit=dev
```

在 MCP 客户端配置中添加 `pmxeditor` 服务（将 `<PmxAgentDir>` 替换为实际解压或克隆路径，建议使用正斜杠 `/`）：

**Claude Desktop / Cursor / Antigravity（`mcp_config.json` / `.cursor/mcp.json`）**：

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

**Codex（`~/.codex/config.toml`）**：

```toml
[mcp_servers.pmxeditor]
command = "node"
args = ["<PmxAgentDir>/mcp-cli/dist/cli.js", "mcp"]
```

桥接客户端会通过 `%LOCALAPPDATA%\PmxAgentBridge\instance.json`（及 `instances\<pid>.json`）自动发现本地运行中的 PE 实例，无需手动配置端口与 Token。

### 3. CLI 与 Agent 技能模板

可直接使用 `scripts\pe.cmd`（或将 `<PmxAgentDir>\scripts` 加入 `PATH`）进行离线体检或操作实时 PE：

```powershell
pe status --snapshot
pe sessions
pe query diagnostics --file "path\to\model.pmx"
pe query assets --file "path\to\model.pmx"
pe view multiview --angles front,back,left,right --out sheet.png
```

仓库内附带 [`skills/pmxeditor/SKILL.md`](skills/pmxeditor/SKILL.md)，复制到智能体的技能目录（如 `~/.codex/skills/pmxeditor/SKILL.md`、`.cursor/skills/pmxeditor/SKILL.md` 或 `~/.gemini/config/skills/pmxeditor/SKILL.md`）后即可按 L0–L3 分层查询与非破坏式工作流调用。

## 界面与功能介绍

### 主窗口状态说明栏

![PmxForm 底部状态说明栏](docs/media/demo_pe_mainform_statusbar.png)

- **连接状态**：区分待连接（`● MCP待连接`）、已连接（`● MCP已连接`）、执行中（`⚡ 执行中`）与已停止（`● 已停止`），实时显示当前监听端口。
- **最近操作**：实时显示正在执行的命令、最近一次操作结果（成功/错误码）、耗时与累计调用次数。
- **详情与历史**：点击最右侧 `[详情]` 打开完整控制与日志窗口，鼠标悬停可查看最近 5 条操作记录。

### 状态与日志窗口

![PmxAgentBridge 状态与实时日志窗口](docs/media/demo_pe_statusform.png)

- **服务信息**：显示当前端口、PID、监听地址、已注册操作域数量与运行状态。
- **实时日志与控制**：按时间记录每次 RPC / Batch 调用与耗时，支持一键复制配置/Token、启停桥接服务以及开关主窗口底部状态栏。

### 视口渲染与四视图

![Direct3D9 四视图拼图](docs/media/demo_multiview_clean.png)

- **`pe_view`**：支持 `pmxview`、四分屏 `pmxview_pane`、`transformview`、`subview` 与 `mainform` 截图，内置前/后/左/右/顶/底/等轴测预设及带标注的四视图拼图，直接作为原生 MCP 图像返回。

### 自动聚焦与 TransformView 姿态 / 表情 / VMD

![自动聚焦面部特写与 TransformView 实时表情姿态](docs/media/demo_face_closeup_morph.png)

- **构图与预览**：支持按指定材质或骨骼自动调整镜头构图（`camera.fit`），支持在 `TransformView` 中设置骨骼姿态、表情滑条与加载 VMD 动作（自动按 30fps VMD 帧号换算）。

### 骨骼物理叠加与 L0–L3 查询

![骨骼与刚体物理叠加视图](docs/media/demo_overlays_bones_bodies.png)

- **视图叠加开关**：可一键切换骨骼、刚体、Joint、线框与顶点显示，配合 L0–L3 结构化查询核对权重分布与物理链。
- **L0–L3 查询套件（`pe_query`）**：
  - **L0（`snapshot`）**：模型元信息、元素计数、全局包围盒、选区摘要与健康统计。
  - **L1（`bone_tree` / `materials` / `morphs` / `display_frames` / `physics`）**：骨骼树大纲、材质、表情、显示框与物理摘要。
  - **L2（`search`）**：支持全部 9 类元素的组合条件筛选、分页、字段投影与 `compact` / `standard` / `full` 档位。
  - **L3（`bounds` / `weights` / `morph_impact` / `physics_graph` / `assets` / `diagnostics`）**：精确包围盒、权重正反向分布、表情位移统计、物理子树关系图、贴图缺失审计与 55+ 项模型体检。

## 核心 MCP 工具与多会话协同

### 8 个核心 MCP 工具

| 工具 | 用途 |
|---|---|
| `pe_status` | 查看连接与模型状态、自动核对桥接/客户端版本一致性（`versionCheck`）、列出多个 PE 会话（`list_sessions`）或切换默认会话（`select_session`）。 |
| `pe_catalog` | 按域、关键词或标签按需浏览全部 19 个操作域 / 200 项操作。 |
| `pe_help` | 按需拉取指定 `domain.action` 操作的参数 Schema、默认值与示例。 |
| `pe_query` | 执行 L0–L3 实时或离线 PMX 信息查询（传入 `filePath` 即走离线解析）。 |
| `pe_view` | Direct3D9 视口截屏、相机预设与多视角拼图，直接返回原生图像。 |
| `pe_call` | 执行任意 `<domain>.<action>` 操作并执行参数校验与响应折叠。 |
| `pe_batch` | 多步跨域流水线编排（原子单步 `Ctrl+Z` 撤销、`$alias.field`/`${alias.field}` 引用传递、`when` 条件跳过、`continueOnError` 单步容错、`syncNow`、`meta.wait` 与 `captureAfter` 自动截图）。 |
| `pe_plugin` | 自动检测有界面插件、操控第三方 WinForms/Metro 控件（`controls`/`get_value`/`set_value`/`click`/`ui_interact`）、按部件保存/恢复参数预设（`preset_save`/`preset_load`）、曲面插件专控（`surface_control`）及传统插件调用。 |

**全部 19 个操作域（200 项操作）**：`meta` (5) · `file` (10) · `model` (11) · `ui` (8) · `view` (12) · `camera` (8) · `selection` (10) · `transform` (12) · `plugin` (21) · `query` (13) · `vertex` (12) · `face` (8) · `material` (12) · `bone` (13) · `morph` (12) · `display` (8) · `body` (9) · `joint` (8) · `softbody` (8)

### 多 PE 会话切换

同时打开多个 PmxEditor 窗口时：

- **MCP**：
  - 列出全部实时会话：`pe_status(action="list_sessions")`
  - 切换默认会话：`pe_status(action="select_session", session="19841" | "pid:12345" | "模型名")`（传 `"auto"` 或 `"clear"` 恢复自动选最新）
  - 单次定向调用：在 `pe_query`、`pe_view`、`pe_call`、`pe_batch`、`pe_plugin` 中传入 `session` 参数，不修改默认会话
- **CLI**：
  ```powershell
  pe sessions --format table
  pe session use 模型名
  pe session clear
  pe query snapshot --session 19841
  ```

会话选择器支持按端口、`pid:<n>`，或文件名 / 模型名 / 窗口标题子串匹配，并自动清理已退出的残留 PID 记录。

## 从源码构建

### 环境要求

- Windows + **.NET SDK**（支持 `net48` AnyCPU 编译）与 **Node.js 20+**
- **PmxEditor 0.2.5.4**（x86 或 x64）

### 编译与部署

```powershell
git clone https://github.com/AiMiDi/pmxeditor-mcp.git PmxAgent
cd PmxAgent

# 编译 C# 原生插件与 TypeScript MCP / CLI
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1 -PmxEditorDir "C:\path\to\PmxEditor"

# 部署 PmxAgentBridge.dll -> <PmxEditorDir>\_plugin\User\（请先关闭 PmxEditor）
powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1 -PmxEditorDir "C:\path\to\PmxEditor"
```

也可提前设置环境变量 `$env:PMX_EDITOR_DIR = "C:\path\to\PmxEditor"` 以省去每次传入 `-PmxEditorDir`。若仓库直接位于 `<PmxEditorDir>\PmxAgent` 下，`-PmxEditorDir` 会自动回退为 `..\..`。

### 运行测试

```powershell
cd .\mcp-cli
npm install
npm run build
npm test
```

### 仓库目录结构

```text
pmxeditor-mcp/
├── bridge/                  # C# .NET 4.8 AnyCPU 原生 PE 桥接插件（0 NuGet 依赖）
│   ├── Core/                # 协议契约、反射工具、模型同步与响应折叠
│   ├── Handlers/            # 19 个操作域处理器（185 项操作）
│   ├── Server/              # 本地 HttpListener（127.0.0.1:19840..19859）、路由与 UI 调度器
│   ├── UI/                  # PmxForm 底部状态栏 StatusBarController 与 StatusForm 窗口
│   ├── PluginEntry.cs       # PEPluginClass 入口
│   └── PmxAgentBridge.csproj
├── mcp-cli/                 # TypeScript 折叠 MCP 服务端、CLI 与离线 PMX 2.0/2.1 引擎
│   ├── src/
│   │   ├── bridge/          # 自动发现、多 PE 会话管理、HTTP 客户端与响应折叠
│   │   ├── catalog/         # 19 域 / 185 操作目录与参数 Schema
│   │   ├── mcp/             # Stdio MCP 服务端与 8 个核心工具处理器
│   │   ├── pmx/             # 零依赖二进制 PMX 2.0/2.1 解析器与离线查询引擎
│   │   └── cli.ts           # `pe` CLI 入口
│   └── test/                # 单元测试与端到端测试
├── docs/media/              # 演示动图与界面/视口截图
├── scripts/                 # build.ps1、deploy.ps1、pe.cmd
├── skills/pmxeditor/        # 可移植 Agent 技能模板（SKILL.md）
├── LICENSE                  # MIT 许可证
├── README.md
└── README_zh.md
```

## 版本更新

- **`v1.0.0`** — 初版发布
  - 实现 19 个操作域 / 185 项 PE 操作与 8 工具上下文折叠 MCP / CLI
  - 实现 L0–L3 实时与离线 PMX 2.0 / 2.1 查询与 55+ 项模型体检
  - 支持多 PE 会话自动发现、按端口 / PID / 模型名切换及关闭补位
  - 主窗口底部新增原生状态说明栏与实时日志弹窗
  - 统一双精度退化面判定阈值与 `TransformView` VMD 30fps / 60fps 帧号换算

## 作者与许可证

- **作者**：AiMiDi
- **GitHub**：https://github.com/AiMiDi/pmxeditor-mcp
- **Releases**：https://github.com/AiMiDi/pmxeditor-mcp/releases/tag/v1.0.0
- **许可证**：[MIT License](LICENSE)
