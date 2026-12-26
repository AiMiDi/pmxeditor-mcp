import { BridgeClient, BridgeError, checkVersionConsistency } from "../bridge/client.js";
import { FoldOptions, foldResponse } from "../bridge/folding.js";
import { OperationCatalog, defaultCatalog } from "../catalog/registry.js";
import { runOfflineQuery } from "../pmx/queryEngine.js";

export interface McpToolAnnotations {
  readOnlyHint: boolean;
  destructiveHint: boolean;
  idempotentHint: boolean;
  openWorldHint: boolean;
}

export interface McpToolDefinition {
  name: string;
  description: string;
  inputSchema: {
    type: "object";
    properties: Record<string, unknown>;
    required?: string[];
  };
  annotations: McpToolAnnotations;
}

export type McpContentBlock =
  | { type: "text"; text: string }
  | { type: "image"; data: string; mimeType: string };

export interface McpToolResult {
  content: McpContentBlock[];
  isError?: boolean;
}

/**
 * Exactly 8 compact folded MCP tools covering 100% of PmxEditor capabilities
 * while keeping total tools/list JSON schema compact (< 5 KB).
 */
export const MCP_TOOLS: McpToolDefinition[] = [
  {
    name: "pe_status",
    description: "Bridge health, multi-PE session list/select, and optional L0 snapshot.",
    inputSchema: {
      type: "object",
      properties: {
        action: { type: "string", enum: ["status", "list_sessions", "select_session"] },
        session: { type: "string" },
        includeSnapshot: { type: "boolean" },
      },
    },
    annotations: {
      readOnlyHint: false,
      destructiveHint: false,
      idempotentHint: true,
      openWorldHint: false,
    },
  },
  {
    name: "pe_catalog",
    description: "Browse 19 PE domains (200 ops). Omit args for domains; filter by domain/search/tag.",
    inputSchema: {
      type: "object",
      properties: {
        domain: { type: "string" },
        search: { type: "string" },
        tag: { type: "string", enum: ["read", "write", "undoable", "visual", "plugin"] },
      },
    },
    annotations: {
      readOnlyHint: true,
      destructiveHint: false,
      idempotentHint: true,
      openWorldHint: false,
    },
  },
  {
    name: "pe_help",
    description: "Get exact parameter schema, defaults, and examples for 1..N 'domain.action' ops.",
    inputSchema: {
      type: "object",
      properties: {
        operation: { type: "string" },
        operations: { type: "array", items: { type: "string" } },
      },
    },
    annotations: {
      readOnlyHint: true,
      destructiveHint: false,
      idempotentHint: true,
      openWorldHint: false,
    },
  },
  {
    name: "pe_query",
    description: "L0-L3 PMX query suite (live PE scene, or offline .pmx when filePath is set).",
    inputSchema: {
      type: "object",
      properties: {
        kind: {
          type: "string",
          enum: [
            "snapshot",
            "bone_tree",
            "materials",
            "morphs",
            "display_frames",
            "physics",
            "search",
            "bounds",
            "weights",
            "morph_impact",
            "physics_graph",
            "assets",
            "diagnostics",
          ],
        },
        entity: { type: "string" },
        filters: { type: "object" },
        offset: { type: "integer" },
        limit: { type: "integer" },
        fields: { type: "array", items: { type: "string" } },
        detail: { type: "string", enum: ["compact", "standard", "full"] },
        maxChars: { type: "integer" },
        filePath: { type: "string" },
        session: { type: "string" },
      },
      required: ["kind"],
    },
    annotations: {
      readOnlyHint: true,
      destructiveHint: false,
      idempotentHint: true,
      openWorldHint: false,
    },
  },
  {
    name: "pe_view",
    description: "Capture PmxView/TransformView/SubView/window or labeled multiview sheet as MCP image.",
    inputSchema: {
      type: "object",
      properties: {
        action: { type: "string", enum: ["capture", "multiview"] },
        target: { type: "string", enum: ["pmxview", "pmxview_pane", "transformview", "subview", "mainform", "window"] },
        pane: { type: "integer" },
        title: { type: "string" },
        preset: { type: "string" },
        angles: { type: "array", items: { type: "string" } },
        maxWidth: { type: "integer" },
        maxHeight: { type: "integer" },
        format: { type: "string", enum: ["png", "jpeg"] },
        quality: { type: "integer" },
        restoreCamera: { type: "boolean" },
        savePath: { type: "string" },
        session: { type: "string" },
      },
    },
    annotations: {
      readOnlyHint: false,
      destructiveHint: false,
      idempotentHint: false,
      openWorldHint: false,
    },
  },
  {
    name: "pe_call",
    description: "Run any '<domain>.<action>' operation with catalog validation and response folding.",
    inputSchema: {
      type: "object",
      properties: {
        operation: { type: "string" },
        params: { type: "object" },
        fold: { type: "object" },
        session: { type: "string" },
      },
      required: ["operation"],
    },
    annotations: {
      readOnlyHint: false,
      destructiveHint: true,
      idempotentHint: false,
      openWorldHint: false,
    },
  },
  {
    name: "pe_batch",
    description: "Atomic multi-step pipeline (1 Undo, $alias.field refs, optional captureAfter image).",
    inputSchema: {
      type: "object",
      properties: {
        steps: {
          type: "array",
          items: {
            type: "object",
            properties: {
              operation: { type: "string" },
              params: { type: "object" },
              as: { type: "string" },
            },
            required: ["operation"],
          },
        },
        atomicUndo: { type: "boolean" },
        stopOnError: { type: "boolean" },
        captureAfter: { type: "object" },
        session: { type: "string" },
      },
      required: ["steps"],
    },
    annotations: {
      readOnlyHint: false,
      destructiveHint: true,
      idempotentHint: false,
      openWorldHint: false,
    },
  },
  {
    name: "pe_plugin",
    description: "Discover, run, and control PE plugins, GUI widgets, presets, and Surface Editor.",
    inputSchema: {
      type: "object",
      properties: {
        action: {
          type: "string",
          enum: [
            "list",
            "search",
            "info",
            "run",
            "import",
            "export",
            "check",
            "gui_list",
            "ui_windows",
            "ui_open",
            "ui_close",
            "controls",
            "get_value",
            "set_value",
            "click",
            "ui_interact",
            "preset_save",
            "preset_load",
            "presets",
            "surface_control",
            "dialog",
          ],
        },
        target: {},
        window: {},
        control: {},
        value: {},
        async: { type: "boolean" },
        path: { type: "string" },
        params: { type: "object" },
        session: { type: "string" },
      },
      required: ["action"],
    },
    annotations: {
      readOnlyHint: false,
      destructiveHint: true,
      idempotentHint: false,
      openWorldHint: true,
    },
  },
];

function jsonBlock(obj: unknown): McpContentBlock {
  return { type: "text", text: JSON.stringify(obj) };
}

function errorResult(code: string, message: string, details?: unknown): McpToolResult {
  return {
    isError: true,
    content: [jsonBlock({ ok: false, error: { code, message, ...(details !== undefined ? { details } : {}) } })],
  };
}

function extractImageBlocks(data: unknown): { cleaned: unknown; imageBlock: McpContentBlock | null } {
  if (data !== null && typeof data === "object" && !Array.isArray(data)) {
    const rec = data as Record<string, unknown>;
    if (typeof rec.base64 === "string" && rec.base64.length > 0) {
      const mimeType = typeof rec.mimeType === "string" && rec.mimeType ? rec.mimeType : "image/png";
      const { base64: _removed, ...rest } = rec;
      return {
        cleaned: rest,
        imageBlock: { type: "image", data: rec.base64, mimeType },
      };
    }
  }
  return { cleaned: data, imageBlock: null };
}

function extractBatchStepImages(data: unknown): { cleaned: unknown; imageBlocks: McpContentBlock[] } {
  const imageBlocks: McpContentBlock[] = [];
  if (data === null || typeof data !== "object" || Array.isArray(data)) {
    return { cleaned: data, imageBlocks };
  }
  const rec = { ...(data as Record<string, unknown>) };
  for (const listKey of ["steps", "results"] as const) {
    if (!Array.isArray(rec[listKey])) continue;
    rec[listKey] = (rec[listKey] as unknown[]).map((rawStep) => {
      if (rawStep === null || typeof rawStep !== "object" || Array.isArray(rawStep)) {
        return rawStep;
      }
      const step = { ...(rawStep as Record<string, unknown>) };
      if (step.data !== null && typeof step.data === "object" && !Array.isArray(step.data)) {
        const stepData = step.data as Record<string, unknown>;
        if (typeof stepData.base64 === "string" && stepData.base64.length > 0) {
          const mimeType =
            typeof stepData.mimeType === "string" && stepData.mimeType ? stepData.mimeType : "image/png";
          imageBlocks.push({ type: "image", data: stepData.base64, mimeType });
          step.data = {
            ...stepData,
            base64: `[image attached as content block #${imageBlocks.length}]`,
          };
        }
      } else if (typeof step.base64 === "string" && step.base64.length > 0) {
        const mimeType = typeof step.mimeType === "string" && step.mimeType ? step.mimeType : "image/png";
        imageBlocks.push({ type: "image", data: step.base64, mimeType });
        step.base64 = `[image attached as content block #${imageBlocks.length}]`;
      }
      return step;
    });
  }
  return { cleaned: rec, imageBlocks };
}

function hasDollarRef(val: unknown): boolean {
  if (typeof val === "string") {
    return val.startsWith("$") || val.includes("${");
  }
  if (Array.isArray(val)) {
    return val.some((item) => hasDollarRef(item));
  }
  if (val !== null && typeof val === "object") {
    return Object.values(val as Record<string, unknown>).some((v) => hasDollarRef(v));
  }
  return false;
}

function stripDollarRefs(params: Record<string, unknown>): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(params)) {
    if (hasDollarRef(v)) continue;
    out[k] = v;
  }
  return out;
}

function extractSessionArg(args: Record<string, unknown>): string | undefined {
  const raw = args.session;
  if (typeof raw === "string") {
    const trimmed = raw.trim();
    return trimmed.length > 0 ? trimmed : undefined;
  }
  if (typeof raw === "number" && Number.isFinite(raw)) {
    return String(raw);
  }
  return undefined;
}

export class McpToolDispatcher {
  private readonly bridge: BridgeClient;
  private readonly catalog: OperationCatalog;

  constructor(bridge: BridgeClient, catalog: OperationCatalog = defaultCatalog) {
    this.bridge = bridge;
    this.catalog = catalog;
  }

  async dispatch(name: string, rawArgs: Record<string, unknown> = {}): Promise<McpToolResult> {
    try {
      switch (name) {
        case "pe_status":
          return await this.handleStatus(rawArgs);
        case "pe_catalog":
          return this.handleCatalog(rawArgs);
        case "pe_help":
          return this.handleHelp(rawArgs);
        case "pe_query":
          return await this.handleQuery(rawArgs);
        case "pe_view":
          return await this.handleView(rawArgs);
        case "pe_call":
          return await this.handleCall(rawArgs);
        case "pe_batch":
          return await this.handleBatch(rawArgs);
        case "pe_plugin":
          return await this.handlePlugin(rawArgs);
        default:
          return errorResult("UNKNOWN_TOOL", `Unknown MCP tool '${name}'`);
      }
    } catch (err: unknown) {
      if (err instanceof BridgeError) {
        return errorResult(err.code, err.message, err.details);
      }
      const msg = err instanceof Error ? err.message : String(err);
      return errorResult("TOOL_ERROR", msg);
    }
  }

  private async handleStatus(args: Record<string, unknown>): Promise<McpToolResult> {
    const action =
      typeof args.action === "string" && args.action.trim()
        ? args.action.trim().toLowerCase()
        : "status";
    const session = extractSessionArg(args);

    if (action === "list_sessions") {
      const list = await this.bridge.listSessions();
      return {
        content: [
          jsonBlock({
            ok: true,
            count: list.count,
            activeSession: list.activeSession,
            sessions: list.sessions,
          }),
        ],
      };
    }

    if (action === "select_session") {
      if (!session) {
        return errorResult(
          "INVALID_PARAMS",
          "Provide 'session' (port, pid:<n>, filename/modelName/windowTitle substring, or 'auto'/'clear')."
        );
      }
      const selRes = await this.bridge.selectSession(session, { persist: false });
      return {
        content: [jsonBlock({ ok: true, ...selRes })],
      };
    }

    if (action !== "status") {
      return errorResult(
        "INVALID_PARAMS",
        `Invalid pe_status action '${action}'. Use 'status', 'list_sessions', or 'select_session'.`
      );
    }

    const summary = await this.bridge.statusSummary(session);
    const health = summary.health;
    const isBusy = health.uiBusy === true || health.uiResponsive === false;
    const versionCheck = checkVersionConsistency(health.bridgeVersion);
    const out: Record<string, unknown> = { ok: true, bridge: health, versionCheck };
    if (summary.sessions && summary.sessions.length > 1) {
      out.activeSession = summary.activeSession;
      out.sessions = summary.sessions;
    }
    if (args.includeSnapshot) {
      if (isBusy) {
        out.snapshot = null;
        out.snapshotError = "PmxEditor UI is currently busy/unresponsive; live snapshot skipped.";
      } else {
        try {
          const snap = await this.bridge.rpc(
            "query.snapshot",
            {},
            undefined,
            undefined,
            session ?? summary.resolvedSession
          );
          out.snapshot = snap.data;
        } catch (err: unknown) {
          out.snapshotError = err instanceof Error ? err.message : String(err);
        }
      }
    }
    return { content: [jsonBlock(out)] };
  }

  private handleCatalog(args: Record<string, unknown>): McpToolResult {
    const domain = typeof args.domain === "string" ? args.domain.trim() : undefined;
    const search = typeof args.search === "string" ? args.search.trim() : undefined;
    const tag = typeof args.tag === "string" ? args.tag.trim() : undefined;

    if (!domain && !search && !tag) {
      return {
        content: [
          jsonBlock({
            domainCount: this.catalog.domainCount,
            operationCount: this.catalog.operationCount,
            domains: this.catalog.listDomains(),
            hint: "Pass domain='<name>' or search='<keyword>' to list operations, then pe_help for exact params.",
          }),
        ],
      };
    }

    if (domain && !this.catalog.getDomain(domain)) {
      return errorResult(
        "UNKNOWN_DOMAIN",
        `Unknown domain '${domain}'. Available domains: ${this.catalog.listDomains().map((d) => d.domain).join(", ")}`
      );
    }

    const operations = this.catalog.listOperations({ domain, search, tag });
    return {
      content: [
        jsonBlock({
          filter: { ...(domain ? { domain } : {}), ...(search ? { search } : {}), ...(tag ? { tag } : {}) },
          count: operations.length,
          operations,
        }),
      ],
    };
  }

  private handleHelp(args: Record<string, unknown>): McpToolResult {
    const list: string[] = [];
    if (typeof args.operation === "string" && args.operation.trim()) {
      list.push(args.operation.trim());
    }
    if (Array.isArray(args.operations)) {
      for (const opName of args.operations) {
        if (typeof opName === "string" && opName.trim()) list.push(opName.trim());
      }
    }
    if (list.length === 0) {
      return errorResult("INVALID_PARAMS", "Provide 'operation' or 'operations' (e.g. 'bone.create').");
    }
    const help = this.catalog.getHelp(list);
    return { content: [jsonBlock(help)] };
  }

  private async handleQuery(args: Record<string, unknown>): Promise<McpToolResult> {
    const kind = typeof args.kind === "string" ? args.kind.trim().toLowerCase() : "";
    if (!kind) {
      return errorResult("INVALID_PARAMS", "Missing required parameter 'kind'.");
    }

    const filters =
      args.filters && typeof args.filters === "object" && !Array.isArray(args.filters)
        ? (args.filters as Record<string, unknown>)
        : {};

    const params: Record<string, unknown> = { ...filters };
    if (args.entity !== undefined) params.entity = args.entity;
    if (args.offset !== undefined) params.offset = args.offset;
    if (args.limit !== undefined) params.limit = args.limit;
    if (args.fields !== undefined) params.fields = args.fields;
    if (args.detail !== undefined) params.detail = args.detail;

    const fold: FoldOptions = {
      ...(typeof args.offset === "number" ? { offset: args.offset } : {}),
      ...(typeof args.limit === "number" ? { limit: args.limit } : {}),
      ...(Array.isArray(args.fields) ? { fields: args.fields.map(String) } : {}),
      ...(args.detail === "compact" || args.detail === "standard" || args.detail === "full"
        ? { detail: args.detail }
        : {}),
      ...(typeof args.maxChars === "number" ? { maxChars: args.maxChars } : {}),
    };

    const opName = `query.${kind}`;
    const validation = this.catalog.validateParams(opName, params);
    if (!validation.valid) {
      return errorResult("INVALID_PARAMS", validation.errors.map((e) => e.message).join("; "), validation.errors);
    }

    const filePath = typeof args.filePath === "string" && args.filePath.trim() ? args.filePath.trim() : undefined;
    if (filePath) {
      const offline = runOfflineQuery(filePath, kind, params, fold);
      return { content: [jsonBlock(offline)] };
    }

    const session = extractSessionArg(args);
    const res = await this.bridge.rpc(opName, params, fold, undefined, session);
    return { content: [jsonBlock(res)] };
  }

  private async handleView(args: Record<string, unknown>): Promise<McpToolResult> {
    const action = args.action === "multiview" ? "capture_multiview" : "capture";
    const session = extractSessionArg(args);
    const { action: _ignored, session: _ignoredSession, ...rest } = args;
    const opName = `view.${action}`;
    const validation = this.catalog.validateParams(opName, rest);
    if (!validation.valid) {
      return errorResult("INVALID_PARAMS", validation.errors.map((e) => e.message).join("; "), validation.errors);
    }

    const res = await this.bridge.rpc(opName, rest, undefined, undefined, session);
    const { cleaned, imageBlock } = extractImageBlocks(res.data);
    const blocks: McpContentBlock[] = [jsonBlock({ data: cleaned, meta: res.meta })];
    if (imageBlock) blocks.push(imageBlock);
    return { content: blocks };
  }

  private async handleCall(args: Record<string, unknown>): Promise<McpToolResult> {
    const operation = typeof args.operation === "string" ? args.operation.trim().toLowerCase() : "";
    if (!operation) {
      return errorResult("INVALID_PARAMS", "Missing required parameter 'operation' (format '<domain>.<action>').");
    }
    const session = extractSessionArg(args);
    const params =
      args.params && typeof args.params === "object" && !Array.isArray(args.params)
        ? (args.params as Record<string, unknown>)
        : {};
    const fold =
      args.fold && typeof args.fold === "object" && !Array.isArray(args.fold)
        ? (args.fold as FoldOptions)
        : undefined;

    const validation = this.catalog.validateParams(operation, params);
    if (!validation.valid) {
      return errorResult("INVALID_PARAMS", validation.errors.map((e) => e.message).join("; "), validation.errors);
    }

    // Route offline query.* calls directly if filePath is passed
    if (operation.startsWith("query.") && typeof params.filePath === "string" && params.filePath.trim()) {
      const kind = operation.slice("query.".length);
      const offline = runOfflineQuery(params.filePath.trim(), kind, params, fold);
      return { content: [jsonBlock(offline)] };
    }

    const res = await this.bridge.rpc(operation, params, fold, undefined, session);
    const { cleaned, imageBlock } = extractImageBlocks(res.data);
    const blocks: McpContentBlock[] = [jsonBlock({ data: cleaned, meta: res.meta })];
    if (imageBlock) blocks.push(imageBlock);
    return { content: blocks };
  }

  private async handleBatch(args: Record<string, unknown>): Promise<McpToolResult> {
    if (!Array.isArray(args.steps) || args.steps.length === 0) {
      return errorResult("INVALID_PARAMS", "'steps' must be a non-empty array of { operation, params?, as? }.");
    }

    const normalizedSteps: Array<{
      operation: string;
      params: Record<string, unknown>;
      as?: string;
      syncNow?: boolean;
      continueOnError?: boolean;
      when?: Record<string, unknown>;
    }> = [];
    for (let i = 0; i < args.steps.length; i++) {
      const rawStep = args.steps[i] as Record<string, unknown>;
      const opName = String(rawStep?.operation ?? rawStep?.op ?? "").trim().toLowerCase();
      if (!opName) {
        return errorResult("INVALID_PARAMS", `Step ${i} is missing 'operation'.`);
      }
      const stepParams =
        rawStep.params && typeof rawStep.params === "object" && !Array.isArray(rawStep.params)
          ? (rawStep.params as Record<string, unknown>)
          : {};
      // Validate non-$ref parameters against catalog
      const checkParams = stripDollarRefs(stepParams);
      const spec = this.catalog.getOperation(opName);
      if (!spec) {
        return errorResult("INVALID_PARAMS", `Step ${i}: unknown operation '${opName}'.`);
      }
      // Check types of supplied concrete params (don't fail required check if supplied via $ref / ${ref})
      const val = this.catalog.validateParams(opName, checkParams);
      const realErrors = val.errors.filter((e) => !(e.param in stepParams && hasDollarRef(stepParams[e.param])));
      if (realErrors.length > 0) {
        return errorResult("INVALID_PARAMS", `Step ${i} (${opName}): ${realErrors.map((e) => e.message).join("; ")}`, realErrors);
      }

      normalizedSteps.push({
        operation: opName,
        params: stepParams,
        ...(typeof rawStep.as === "string" && rawStep.as ? { as: rawStep.as } : {}),
        ...(typeof rawStep.syncNow === "boolean" ? { syncNow: rawStep.syncNow } : {}),
        ...(typeof rawStep.continueOnError === "boolean" ? { continueOnError: rawStep.continueOnError } : {}),
        ...(rawStep.when && typeof rawStep.when === "object" && !Array.isArray(rawStep.when)
          ? { when: rawStep.when as Record<string, unknown> }
          : {}),
      });
    }

    const session = extractSessionArg(args);
    const res = await this.bridge.batch(normalizedSteps, {
      atomicUndo: args.atomicUndo !== false,
      stopOnError: args.stopOnError !== false,
      session,
    });

    const { cleaned: cleanedBatchData, imageBlocks } = extractBatchStepImages(res.data);
    const folded = foldResponse(cleanedBatchData, res.meta);
    const payload: Record<string, unknown> = { data: folded.data, meta: folded.meta };

    if (args.captureAfter && typeof args.captureAfter === "object" && !Array.isArray(args.captureAfter)) {
      const capArgs = args.captureAfter as Record<string, unknown>;
      const capOp = Array.isArray(capArgs.angles) ? "view.capture_multiview" : "view.capture";
      const capRes = await this.bridge.rpc(capOp, capArgs, undefined, undefined, session);
      const { cleaned, imageBlock } = extractImageBlocks(capRes.data);
      payload.capture = cleaned;
      if (imageBlock) imageBlocks.push(imageBlock);
    }

    return { content: [jsonBlock(payload), ...imageBlocks] };
  }

  private async handlePlugin(args: Record<string, unknown>): Promise<McpToolResult> {
    const rawAction = typeof args.action === "string" ? args.action.trim().toLowerCase() : "";
    const actionMap: Record<string, string> = {
      list: "list",
      search: "search",
      info: "info",
      run: "run",
      import: "import_ext",
      import_ext: "import_ext",
      export: "export_ext",
      export_ext: "export_ext",
      check: "check",
      gui_list: "gui_list",
      ui_windows: "ui_windows",
      ui_open: "ui_open",
      ui_close: "ui_close",
      controls: "controls",
      get_value: "get_value",
      set_value: "set_value",
      click: "click",
      ui_interact: "ui_interact",
      preset_save: "preset_save",
      preset_load: "preset_load",
      presets: "presets",
      surface_control: "surface_control",
      dialog: "dialog",
    };
    const mapped = actionMap[rawAction];
    if (!mapped) {
      return errorResult(
        "INVALID_PARAMS",
        `Invalid plugin action '${rawAction}'. Use list, search, info, run, import, export, check, gui_list, ui_windows, ui_open, ui_close, controls, get_value, set_value, click, ui_interact, preset_save, preset_load, presets, surface_control, or dialog.`
      );
    }

    const session = extractSessionArg(args);
    const { action: _ignored, session: _ignoredSession, params: nestedParams, ...flatRest } = args;
    const extraObj =
      nestedParams && typeof nestedParams === "object" && !Array.isArray(nestedParams)
        ? (nestedParams as Record<string, unknown>)
        : {};
    const params: Record<string, unknown> = { ...extraObj, ...flatRest };
    const opName = `plugin.${mapped}`;
    const validation = this.catalog.validateParams(opName, params);
    if (!validation.valid) {
      return errorResult("INVALID_PARAMS", validation.errors.map((e) => e.message).join("; "), validation.errors);
    }

    const res = await this.bridge.rpc(opName, params, undefined, undefined, session);
    const { cleaned, imageBlock } = extractImageBlocks(res.data);
    const blocks: McpContentBlock[] = [jsonBlock({ data: cleaned, meta: res.meta })];
    if (imageBlock) blocks.push(imageBlock);
    return { content: blocks };
  }
}
