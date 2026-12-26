#!/usr/bin/env node
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { BridgeClient, BridgeConfig, BridgeError, checkVersionConsistency } from "./bridge/client.js";
import { DetailTier, FoldOptions } from "./bridge/folding.js";
import { defaultCatalog } from "./catalog/registry.js";
import { ParamSpec } from "./catalog/types.js";
import { startStdioMcpServer } from "./mcp/server.js";
import { runOfflineQuery } from "./pmx/queryEngine.js";

type OutputFormat = "compact" | "json" | "table";

class CliUsageError extends Error {
  readonly exitCode = 2;
  constructor(message: string) {
    super(message);
    this.name = "CliUsageError";
  }
}

interface ParsedArgs {
  positionals: string[];
  flags: Record<string, string | boolean>;
}

function kebabToCamel(s: string): string {
  return s.replace(/-([a-z0-9])/gi, (_, ch: string) => ch.toUpperCase());
}

function parseArgv(argv: string[]): ParsedArgs {
  const positionals: string[] = [];
  const flags: Record<string, string | boolean> = {};

  for (let i = 0; i < argv.length; i++) {
    const tok = argv[i];
    if (tok === "--") {
      positionals.push(...argv.slice(i + 1));
      break;
    }
    if (tok.startsWith("--") && tok.length > 2) {
      const eqIdx = tok.indexOf("=");
      if (eqIdx !== -1) {
        const rawKey = tok.slice(2, eqIdx);
        const val = tok.slice(eqIdx + 1);
        flags[kebabToCamel(rawKey)] = val;
      } else {
        const rawKey = tok.slice(2);
        if (rawKey.startsWith("no-") && rawKey.length > 3) {
          flags[kebabToCamel(rawKey.slice(3))] = false;
        } else {
          const next = argv[i + 1];
          if (next !== undefined && !(next.startsWith("--") && next.length > 2)) {
            // Check if next looks like a negative number e.g. -10 or -1,0,0 -> treat as value
            flags[kebabToCamel(rawKey)] = next;
            i++;
          } else {
            flags[kebabToCamel(rawKey)] = true;
          }
        }
      }
    } else if (tok === "-h") {
      flags.help = true;
    } else {
      positionals.push(tok);
    }
  }
  return { positionals, flags };
}

function coerceParamValue(raw: string | boolean, spec?: ParamSpec): unknown {
  if (typeof raw === "boolean") return raw;
  const trimmed = raw.trim();

  if (!spec) {
    if (trimmed === "true") return true;
    if (trimmed === "false") return false;
    if (/^-?\d+(\.\d+)?$/.test(trimmed)) return Number(trimmed);
    if ((trimmed.startsWith("{") && trimmed.endsWith("}")) || (trimmed.startsWith("[") && trimmed.endsWith("]"))) {
      try {
        return JSON.parse(trimmed);
      } catch {
        return raw;
      }
    }
    return raw;
  }

  switch (spec.type) {
    case "boolean":
      if (trimmed.toLowerCase() === "true" || trimmed === "1") return true;
      if (trimmed.toLowerCase() === "false" || trimmed === "0") return false;
      throw new CliUsageError(`Expected boolean value, got '${raw}'`);
    case "integer": {
      const n = Number(trimmed);
      if (!Number.isInteger(n)) throw new CliUsageError(`Expected integer value, got '${raw}'`);
      return n;
    }
    case "number": {
      const n = Number(trimmed);
      if (!Number.isFinite(n)) throw new CliUsageError(`Expected number value, got '${raw}'`);
      return n;
    }
    case "indexOrName":
      return /^-?\d+$/.test(trimmed) ? Number(trimmed) : raw;
    case "vec2":
    case "vec3":
    case "vec4": {
      if (trimmed.startsWith("[") || trimmed.startsWith("{")) {
        return JSON.parse(trimmed);
      }
      const parts = trimmed.split(",").map((p) => Number(p.trim()));
      if (parts.some((n) => !Number.isFinite(n))) {
        throw new CliUsageError(`Expected numeric vector, got '${raw}'`);
      }
      return parts;
    }
    case "array": {
      if (trimmed.startsWith("[")) {
        return JSON.parse(trimmed);
      }
      return trimmed
        .split(",")
        .map((p) => p.trim())
        .filter(Boolean)
        .map((p) => (/^-?\d+$/.test(p) ? Number(p) : p));
    }
    case "object":
      return JSON.parse(trimmed);
    case "any":
      if (trimmed === "true") return true;
      if (trimmed === "false") return false;
      if (/^-?\d+(\.\d+)?$/.test(trimmed)) return Number(trimmed);
      if ((trimmed.startsWith("{") && trimmed.endsWith("}")) || (trimmed.startsWith("[") && trimmed.endsWith("]"))) {
        try {
          return JSON.parse(trimmed);
        } catch {
          return raw;
        }
      }
      return raw;
    case "string":
    default:
      return raw;
  }
}

function formatTable(rows: Array<Record<string, unknown>>): string {
  if (rows.length === 0) return "(no rows)";
  const keys = Array.from(new Set(rows.flatMap((r) => Object.keys(r))));
  const strRows = rows.map((r) =>
    keys.map((k) => {
      const v = r[k];
      if (v === null || v === undefined) return "";
      if (typeof v === "object") return JSON.stringify(v);
      return String(v);
    })
  );
  const widths = keys.map((k, idx) =>
    Math.min(48, Math.max(k.length, ...strRows.map((row) => row[idx].length)))
  );
  const pad = (s: string, w: number) => (s.length > w ? s.slice(0, Math.max(1, w - 1)) + "…" : s.padEnd(w));
  const header = keys.map((k, i) => pad(k, widths[i])).join(" | ");
  const sep = widths.map((w) => "-".repeat(w)).join("-+-");
  const body = strRows.map((row) => row.map((cell, i) => pad(cell, widths[i])).join(" | "));
  return [header, sep, ...body].join("\n");
}

function renderOutput(payload: unknown, format: OutputFormat): string {
  if (format === "json") {
    return JSON.stringify(payload, null, 2);
  }
  if (format === "table") {
    if (Array.isArray(payload) && payload.every((x) => x && typeof x === "object")) {
      return formatTable(payload as Array<Record<string, unknown>>);
    }
    if (payload && typeof payload === "object") {
      const rec = payload as Record<string, unknown>;
      const dataObj = (rec.data && typeof rec.data === "object" ? rec.data : rec) as Record<string, unknown>;
      for (const k of ["items", "domains", "operations", "bodies", "checks", "sessions", "windows", "controls", "presets"]) {
        if (Array.isArray(dataObj[k]) && (dataObj[k] as unknown[]).every((x) => x && typeof x === "object")) {
          return formatTable(dataObj[k] as Array<Record<string, unknown>>);
        }
      }
    }
  }
  return JSON.stringify(payload);
}

function extractGlobalConfig(flags: Record<string, string | boolean>): {
  bridgeConfig: BridgeConfig;
  format: OutputFormat;
  fold: FoldOptions;
  jsonParam?: Record<string, unknown>;
  remainingFlags: Record<string, string | boolean>;
} {
  const remaining = { ...flags };
  const bridgeConfig: BridgeConfig = {};

  if (typeof remaining.url === "string") {
    bridgeConfig.url = remaining.url;
    delete remaining.url;
  }
  if (remaining.port !== undefined) {
    const p = Number(remaining.port);
    if (!Number.isInteger(p) || p <= 0 || p > 65535) {
      throw new CliUsageError(`Invalid --port '${remaining.port}'`);
    }
    bridgeConfig.port = p;
    delete remaining.port;
  }
  if (typeof remaining.token === "string") {
    bridgeConfig.token = remaining.token;
    delete remaining.token;
  }
  if (remaining.session !== undefined) {
    if (typeof remaining.session !== "string" || !remaining.session.trim()) {
      throw new CliUsageError("Invalid --session value; pass a port, pid:<n>, or filename/model substring");
    }
    bridgeConfig.session = remaining.session.trim();
    delete remaining.session;
  }
  if (remaining.timeout !== undefined) {
    const t = Number(remaining.timeout);
    if (!Number.isFinite(t) || t <= 0) {
      throw new CliUsageError(`Invalid --timeout '${remaining.timeout}'`);
    }
    bridgeConfig.timeoutMs = t;
    delete remaining.timeout;
  }

  let format: OutputFormat = "compact";
  if (typeof remaining.format === "string") {
    const f = remaining.format.toLowerCase();
    if (f === "json" || f === "compact" || f === "table") {
      format = f;
      delete remaining.format;
    }
  }

  const fold: FoldOptions = {};
  if (remaining.offset !== undefined) {
    fold.offset = Number(remaining.offset);
  }
  if (remaining.limit !== undefined) {
    fold.limit = Number(remaining.limit);
  }
  if (typeof remaining.fields === "string") {
    fold.fields = remaining.fields.split(",").map((s) => s.trim()).filter(Boolean);
    delete remaining.fields;
  }
  if (typeof remaining.detail === "string") {
    const d = remaining.detail.toLowerCase();
    if (d === "compact" || d === "standard" || d === "full") {
      fold.detail = d as DetailTier;
    }
  }
  if (remaining.maxChars !== undefined) {
    fold.maxChars = Number(remaining.maxChars);
    delete remaining.maxChars;
  }

  let jsonParam: Record<string, unknown> | undefined;
  if (typeof remaining.json === "string") {
    try {
      const parsed = JSON.parse(remaining.json);
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        jsonParam = parsed as Record<string, unknown>;
      } else {
        throw new CliUsageError("--json must be a JSON object for domain/action calls");
      }
    } catch (err) {
      if (err instanceof CliUsageError) throw err;
      throw new CliUsageError(`Invalid --json payload: ${err instanceof Error ? err.message : String(err)}`);
    }
    delete remaining.json;
  } else if (remaining.json === true) {
    format = "json";
    delete remaining.json;
  }

  return { bridgeConfig, format, fold, jsonParam, remainingFlags: remaining };
}

const KNOWN_QUERY_KEYS = [
  "hasIK",
  "isAfterPhysics",
  "bothDraw",
  "hasTexture",
  "selectedOnly",
  "minWeight",
  "morphKind",
  "bodyMode",
  "bodyGroup",
  "boxKind",
  "weightType",
  "indexRange",
  "maxDepth",
  "includeFlags",
  "groupBy",
  "includeItems",
  "maxItemsPerFrame",
  "includeJoints",
  "includeSoftBodies",
  "rootBone",
  "includeOrphans",
  "scanUnused",
  "maxSamples",
  "runPluginCheckers",
] as const;

const KNOWN_QUERY_KEY_MAP = new Map<string, string>(
  KNOWN_QUERY_KEYS.map((k) => [k.toLowerCase(), k])
);

function buildParamsForOp(
  opName: string,
  flags: Record<string, string | boolean>,
  jsonParam?: Record<string, unknown>
): Record<string, unknown> {
  const spec = defaultCatalog.getOperation(opName);
  const specKeyMap = new Map<string, string>();
  if (spec) {
    for (const paramKey of Object.keys(spec.params)) {
      specKeyMap.set(paramKey.toLowerCase(), paramKey);
    }
  }
  const isQueryOp = opName.toLowerCase().startsWith("query.");
  const resolveCanonicalKey = (rawKey: string): string => {
    const lower = rawKey.toLowerCase();
    return specKeyMap.get(lower) ?? (isQueryOp ? KNOWN_QUERY_KEY_MAP.get(lower) : undefined) ?? rawKey;
  };

  const params: Record<string, unknown> = {};
  if (jsonParam) {
    for (const [key, val] of Object.entries(jsonParam)) {
      params[resolveCanonicalKey(key)] = val;
    }
  }

  for (const [key, val] of Object.entries(flags)) {
    const canonicalKey = resolveCanonicalKey(key);
    const paramSpec = spec?.params[canonicalKey];
    params[canonicalKey] = coerceParamValue(val, paramSpec);
  }
  return params;
}

function printUsage(): string {
  return [
    "PmxEditor Agent CLI (pe)",
    "",
    "Usage:",
    "  pe status [--snapshot] [--session <port|pid|name>] [--json]",
    "  pe sessions [--format table|json|compact]",
    "  pe session list|use <port|pid|name>|clear",
    "  pe catalog [domain] [--search <q>] [--tag read|write|undoable|visual|plugin]",
    "  pe help <domain.action> [...]",
    "  pe query <kind> [flags] [--file <path.pmx>]",
    "  pe view capture [--target pmxview|transformview|subview|mainform|window] [--preset front|...] [--out shot.png]",
    "  pe view multiview [--angles front,back,left,right] [--out sheet.png]",
    "  pe plugin list|search|info|run|import|export|check|gui_list|ui_windows|ui_open|ui_close|controls|get_value|set_value|click|ui_interact|preset_save|preset_load|presets|surface_control|dialog [...]",
    "  pe batch <file.json | --json '[...]'> [--atomic-undo]",
    "  pe <domain> <action> [--param value ...] [--json '{...}'] [--limit 50] [--offset 0] [--fields a,b]",
    "  pe mcp",
    "",
    "Global Flags:",
    "  --session <port|pid|name>  --url <http://...>  --port <n>  --token <t>  --timeout <ms>  --format compact|json|table",
  ].join("\n");
}

function sanitizeBatchImagesForCli(data: unknown, includeBase64: boolean): unknown {
  if (includeBase64 || data === null || typeof data !== "object" || Array.isArray(data)) {
    return data;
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
          const { base64: rawB64, ...restData } = stepData;
          step.data = {
            ...restData,
            base64Length: rawB64.length,
          };
        }
      }
      return step;
    });
  }
  return rec;
}

export interface CliIo {
  stdout: (s: string) => void;
  stderr: (s: string) => void;
}

export async function runCli(
  argv: string[],
  io: CliIo = {
    stdout: (s) => process.stdout.write(s + "\n"),
    stderr: (s) => process.stderr.write(s + "\n"),
  }
): Promise<number> {
  try {
    if (argv.length === 0 || argv[0] === "--help" || argv[0] === "-h" || argv[0] === "help" && argv.length === 1) {
      io.stdout(printUsage());
      return 0;
    }

    const parsed = parseArgv(argv);
    const cmd = parsed.positionals[0]?.toLowerCase();

    if (!cmd || parsed.flags.help) {
      io.stdout(printUsage());
      return 0;
    }

    // Special handling for `pe batch` because `--json` may be a JSON array of steps
    if (cmd === "batch") {
      const rawJsonFlag = parsed.flags.json;
      const flagsWithoutJson = { ...parsed.flags };
      delete flagsWithoutJson.json;
      const { bridgeConfig, format, remainingFlags } = extractGlobalConfig(flagsWithoutJson);

      let steps: unknown;
      let atomicUndo = remainingFlags.atomicUndo !== false;
      let stopOnError = remainingFlags.stopOnError !== false;

      if (typeof rawJsonFlag === "string") {
        const parsedBatch = JSON.parse(rawJsonFlag);
        if (Array.isArray(parsedBatch)) {
          steps = parsedBatch;
        } else if (parsedBatch && typeof parsedBatch === "object" && Array.isArray((parsedBatch as Record<string, unknown>).steps)) {
          const obj = parsedBatch as Record<string, unknown>;
          steps = obj.steps;
          if (typeof obj.atomicUndo === "boolean") atomicUndo = obj.atomicUndo;
          if (typeof obj.stopOnError === "boolean") stopOnError = obj.stopOnError;
        } else {
          throw new CliUsageError("Batch --json must be an array of steps or { steps: [...] }");
        }
      } else if (parsed.positionals[1]) {
        const rawFile = fs.readFileSync(parsed.positionals[1], "utf8").replace(/^\uFEFF/, "");
        const parsedBatch = JSON.parse(rawFile);
        if (Array.isArray(parsedBatch)) {
          steps = parsedBatch;
        } else if (parsedBatch && typeof parsedBatch === "object" && Array.isArray((parsedBatch as Record<string, unknown>).steps)) {
          const obj = parsedBatch as Record<string, unknown>;
          steps = obj.steps;
          if (typeof obj.atomicUndo === "boolean") atomicUndo = obj.atomicUndo;
          if (typeof obj.stopOnError === "boolean") stopOnError = obj.stopOnError;
        } else {
          throw new CliUsageError("Batch file must contain an array of steps or { steps: [...] }");
        }
      } else {
        throw new CliUsageError("Usage: pe batch <file.json | --json '[...]'> [--atomic-undo]");
      }

      const client = new BridgeClient(bridgeConfig);
      const res = await client.batch(steps as Array<{ operation?: string; op?: string; params?: Record<string, unknown>; as?: string }>, {
        atomicUndo,
        stopOnError,
      });
      const includeBase64 = remainingFlags.includeBase64 === true;
      const sanitized = {
        ...res,
        data: sanitizeBatchImagesForCli(res.data, includeBase64),
      };
      io.stdout(renderOutput(sanitized, format));
      return 0;
    }

    const { bridgeConfig, format, fold, jsonParam, remainingFlags } = extractGlobalConfig(parsed.flags);

    if (cmd === "mcp") {
      await startStdioMcpServer({ bridgeConfig });
      return 0;
    }

    if (cmd === "catalog") {
      const domain = parsed.positionals[1] || (typeof remainingFlags.domain === "string" ? remainingFlags.domain : undefined);
      const search = typeof remainingFlags.search === "string" ? remainingFlags.search : undefined;
      const tag = typeof remainingFlags.tag === "string" ? remainingFlags.tag : undefined;

      if (!domain && !search && !tag) {
        const out = {
          domainCount: defaultCatalog.domainCount,
          operationCount: defaultCatalog.operationCount,
          domains: defaultCatalog.listDomains(),
        };
        io.stdout(renderOutput(out, format));
        return 0;
      }
      if (domain && !defaultCatalog.getDomain(domain)) {
        throw new CliUsageError(`Unknown domain '${domain}'`);
      }
      const ops = defaultCatalog.listOperations({ domain, search, tag });
      io.stdout(renderOutput({ count: ops.length, operations: ops }, format));
      return 0;
    }

    if (cmd === "help") {
      const targets = parsed.positionals.slice(1);
      if (targets.length === 0) {
        io.stdout(printUsage());
        return 0;
      }
      const help = defaultCatalog.getHelp(targets);
      if (help.operations.length === 0 && help.unknown.length > 0) {
        throw new CliUsageError(`Unknown operation(s): ${help.unknown.join(", ")}`);
      }
      io.stdout(renderOutput(help, format === "compact" ? "json" : format));
      return 0;
    }

    if (cmd === "sessions") {
      const client = new BridgeClient(bridgeConfig);
      const list = await client.listSessions();
      const out = {
        ok: true,
        count: list.count,
        activeSession: list.activeSession,
        sessions: list.sessions,
      };
      io.stdout(renderOutput(out, format));
      return 0;
    }

    if (cmd === "session") {
      const sub = parsed.positionals[1]?.toLowerCase();
      const client = new BridgeClient(bridgeConfig);
      if (sub === "list") {
        const list = await client.listSessions();
        const out = {
          ok: true,
          count: list.count,
          activeSession: list.activeSession,
          sessions: list.sessions,
        };
        io.stdout(renderOutput(out, format));
        return 0;
      }
      if (sub === "use") {
        const selector = parsed.positionals[2];
        if (!selector || !selector.trim()) {
          throw new CliUsageError("Usage: pe session use <port|pid|name>");
        }
        const selRes = await client.selectSession(selector, { persist: true });
        io.stdout(renderOutput({ ok: true, ...selRes }, format));
        return 0;
      }
      if (sub === "clear") {
        const clearRes = await client.clearActiveSession({ persist: true });
        io.stdout(renderOutput({ ok: true, ...clearRes }, format));
        return 0;
      }
      throw new CliUsageError("Usage: pe session <list|use <port|pid|name>|clear>");
    }

    if (cmd === "status") {
      const client = new BridgeClient(bridgeConfig);
      const summary = await client.statusSummary();
      const health = summary.health;
      const isBusy = health.uiBusy === true || health.uiResponsive === false;
      const versionCheck = checkVersionConsistency(health.bridgeVersion);
      const out: Record<string, unknown> = { ok: true, bridge: health, versionCheck };
      if (summary.sessions && summary.sessions.length > 1) {
        out.activeSession = summary.activeSession;
        out.sessions = summary.sessions;
      }
      if (remainingFlags.snapshot || remainingFlags.includeSnapshot) {
        if (isBusy) {
          out.snapshot = null;
          out.snapshotError = "PmxEditor UI is currently busy/unresponsive; live snapshot skipped.";
        } else {
          try {
            const snap = await client.rpc(
              "query.snapshot",
              {},
              undefined,
              undefined,
              summary.resolvedSession
            );
            out.snapshot = snap.data;
          } catch (err: unknown) {
            out.snapshotError = err instanceof Error ? err.message : String(err);
          }
        }
      }
      io.stdout(renderOutput(out, format));
      return 0;
    }

    if (cmd === "query") {
      const kind = parsed.positionals[1]?.toLowerCase();
      if (!kind) {
        throw new CliUsageError(
          "Usage: pe query <snapshot|bone_tree|materials|morphs|display_frames|physics|search|bounds|weights|morph_impact|physics_graph|assets|diagnostics> [flags] [--file <path.pmx>]"
        );
      }
      const fileFlag =
        typeof remainingFlags.file === "string"
          ? remainingFlags.file
          : typeof remainingFlags.filePath === "string"
            ? remainingFlags.filePath
            : undefined;
      delete remainingFlags.file;
      delete remainingFlags.filePath;

      const opName = `query.${kind}`;
      if (!defaultCatalog.getOperation(opName)) {
        throw new CliUsageError(`Unknown query kind '${kind}'`);
      }

      // Allow positional entity for `pe query search bone ...`
      if (kind === "search" && parsed.positionals[2] && !remainingFlags.entity) {
        remainingFlags.entity = parsed.positionals[2];
      }

      const params = buildParamsForOp(opName, remainingFlags, jsonParam);
      const validation = defaultCatalog.validateParams(opName, params);
      if (!validation.valid) {
        throw new CliUsageError(validation.errors.map((e) => e.message).join("; "));
      }

      if (fileFlag) {
        const offline = runOfflineQuery(fileFlag, kind, params, fold);
        io.stdout(renderOutput(offline, format));
        return 0;
      }

      const client = new BridgeClient(bridgeConfig);
      const res = await client.rpc(opName, params, fold);
      io.stdout(renderOutput(res, format));
      return 0;
    }

    if (cmd === "view") {
      const sub = parsed.positionals[1]?.toLowerCase();
      if (!sub) {
        throw new CliUsageError("Usage: pe view <capture|multiview|get_settings|set_settings|...> [flags]");
      }
      const action = sub === "multiview" ? "capture_multiview" : sub;
      const outPath = typeof remainingFlags.out === "string" ? remainingFlags.out : undefined;
      delete remainingFlags.out;
      if (outPath && !remainingFlags.savePath) {
        remainingFlags.savePath = path.resolve(outPath);
      }

      // Preserve image format flag (--img-format or --format png|jpeg was already kept if not compact/json/table)
      const opName = `view.${action}`;
      const params = buildParamsForOp(opName, remainingFlags, jsonParam);
      const validation = defaultCatalog.validateParams(opName, params);
      if (!validation.valid) {
        throw new CliUsageError(validation.errors.map((e) => e.message).join("; "));
      }

      const client = new BridgeClient(bridgeConfig);
      const res = await client.rpc<Record<string, unknown>>(opName, params, fold);
      const data = res.data;
      if (data && typeof data === "object" && typeof data.base64 === "string") {
        const b64 = data.base64;
        if (outPath) {
          const resolvedOut = path.resolve(outPath);
          fs.mkdirSync(path.dirname(resolvedOut), { recursive: true });
          fs.writeFileSync(resolvedOut, Buffer.from(b64, "base64"));
        }
        const { base64: _stripped, ...rest } = data;
        io.stdout(
          renderOutput(
            {
              data: {
                ...rest,
                base64Length: b64.length,
                ...(outPath ? { writtenTo: path.resolve(outPath) } : {}),
              },
              meta: res.meta,
            },
            format
          )
        );
        return 0;
      }

      io.stdout(renderOutput(res, format));
      return 0;
    }

    if (cmd === "plugin") {
      const rawSub = parsed.positionals[1]?.toLowerCase();
      if (!rawSub) {
        throw new CliUsageError(
          "Usage: pe plugin <list|search|info|run|import|export|check|gui_list|ui_windows|ui_open|ui_close|controls|get_value|set_value|click|ui_interact|preset_save|preset_load|presets|surface_control> [args]"
        );
      }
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
        "gui-list": "gui_list",
        ui_windows: "ui_windows",
        "ui-windows": "ui_windows",
        ui_open: "ui_open",
        "ui-open": "ui_open",
        ui_close: "ui_close",
        "ui-close": "ui_close",
        controls: "controls",
        get_value: "get_value",
        "get-value": "get_value",
        set_value: "set_value",
        "set-value": "set_value",
        click: "click",
        ui_interact: "ui_interact",
        "ui-interact": "ui_interact",
        preset_save: "preset_save",
        "preset-save": "preset_save",
        preset_load: "preset_load",
        "preset-load": "preset_load",
        presets: "presets",
        surface_control: "surface_control",
        "surface-control": "surface_control",
        dialog: "dialog",
      };
      const action = actionMap[rawSub];
      if (!action) {
        throw new CliUsageError(`Unknown plugin action '${rawSub}'`);
      }

      // Positional convenience
      if (parsed.positionals[2]) {
        if (action === "search" && !remainingFlags.query) remainingFlags.query = parsed.positionals[2];
        else if ((action === "info" || action === "run" || action === "ui_open") && !remainingFlags.target) remainingFlags.target = parsed.positionals[2];
        else if ((action === "import_ext" || action === "export_ext") && !remainingFlags.path) remainingFlags.path = parsed.positionals[2];
        else if ((action === "ui_close" || action === "controls" || action === "get_value" || action === "set_value" || action === "click" || action === "ui_interact" || action === "preset_save") && !remainingFlags.window) {
          remainingFlags.window = parsed.positionals[2];
        } else if (action === "preset_load" && !remainingFlags.name && !remainingFlags.part && !remainingFlags.path) {
          remainingFlags.name = parsed.positionals[2];
        }
      }
      if (parsed.positionals[3]) {
        if ((action === "get_value" || action === "set_value" || action === "click") && !remainingFlags.control) {
          remainingFlags.control = parsed.positionals[3];
        } else if (action === "preset_save" && !remainingFlags.name) {
          remainingFlags.name = parsed.positionals[3];
        }
      }
      if (parsed.positionals[4] && action === "set_value" && remainingFlags.value === undefined) {
        remainingFlags.value = parsed.positionals[4];
      }

      const outPath = typeof remainingFlags.out === "string" ? remainingFlags.out : undefined;
      delete remainingFlags.out;

      const opName = `plugin.${action}`;
      const params = buildParamsForOp(opName, remainingFlags, jsonParam);
      const validation = defaultCatalog.validateParams(opName, params);
      if (!validation.valid) {
        throw new CliUsageError(validation.errors.map((e) => e.message).join("; "));
      }

      const client = new BridgeClient(bridgeConfig);
      const res = await client.rpc<Record<string, unknown>>(opName, params, fold);
      const data = res.data;
      if (data && typeof data === "object" && typeof data.base64 === "string") {
        const b64 = data.base64;
        if (outPath) {
          const resolvedOut = path.resolve(outPath);
          fs.mkdirSync(path.dirname(resolvedOut), { recursive: true });
          fs.writeFileSync(resolvedOut, Buffer.from(b64, "base64"));
        }
        const { base64: _stripped, ...rest } = data;
        io.stdout(
          renderOutput(
            {
              data: {
                ...rest,
                base64Length: b64.length,
                ...(outPath ? { writtenTo: path.resolve(outPath) } : {}),
              },
              meta: res.meta,
            },
            format
          )
        );
        return 0;
      }

      io.stdout(renderOutput(res, format));
      return 0;
    }

    // Generic `pe <domain> <action>` or `pe <domain.action>`
    let domain = cmd;
    let action = parsed.positionals[1]?.toLowerCase();
    if (cmd.includes(".") && !action) {
      const parts = cmd.split(".");
      domain = parts[0];
      action = parts.slice(1).join(".");
    }
    if (!action) {
      throw new CliUsageError(`Missing action for domain '${domain}'. Run 'pe catalog ${domain}' to list actions.`);
    }

    const opName = `${domain}.${action}`;
    if (!defaultCatalog.getOperation(opName)) {
      throw new CliUsageError(`Unknown operation '${opName}'. Run 'pe catalog' to list domains and actions.`);
    }

    const params = buildParamsForOp(opName, remainingFlags, jsonParam);
    const validation = defaultCatalog.validateParams(opName, params);
    if (!validation.valid) {
      throw new CliUsageError(validation.errors.map((e) => e.message).join("; "));
    }

    const client = new BridgeClient(bridgeConfig);
    const res = await client.rpc(opName, params, fold);
    io.stdout(renderOutput(res, format));
    return 0;
  } catch (err: unknown) {
    if (err instanceof CliUsageError) {
      io.stderr(JSON.stringify({ ok: false, error: { code: "CLI_USAGE_ERROR", message: err.message } }));
      return 2;
    }
    if (err instanceof BridgeError) {
      io.stderr(
        JSON.stringify({
          ok: false,
          error: {
            code: err.code,
            message: err.message,
            ...(err.details !== undefined ? { details: err.details } : {}),
          },
        })
      );
      return err.exitCode;
    }
    const msg = err instanceof Error ? err.message : String(err);
    io.stderr(JSON.stringify({ ok: false, error: { code: "ERROR", message: msg } }));
    return 1;
  }
}

// Execute when invoked as entry point
const isDirectEntry =
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));

if (isDirectEntry) {
  runCli(process.argv.slice(2)).then((code) => {
    if (process.argv[2]?.toLowerCase() !== "mcp" || code !== 0) {
      process.exitCode = code;
    }
  });
}
