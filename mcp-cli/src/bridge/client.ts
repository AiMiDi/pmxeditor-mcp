import { FoldOptions, ResponseMeta, SessionMeta, foldResponse } from "./folding.js";
import { HttpResponseData, HttpTimeoutError, httpRequest } from "./http.js";
import {
  ActiveSessionSummary,
  HEALTH_PROBE_TIMEOUT_MS,
  LiveSessionRecord,
  PinnedSessionRecord,
  SessionInfo,
  SessionListResult,
  buildActiveSummary,
  clearActiveSessionFile,
  discoverLiveSessions,
  getActiveSessionFilePath,
  getDefaultDiscoveryDir,
  isProcessAlive,
  matchPinnedEntry,
  probeSessionHealth,
  readActiveSessionFile,
  readDiscoveryFile,
  resolveSessionSelector,
  scanDiscoveryEntries,
  writeActiveSessionFile,
} from "./sessions.js";

export {
  ActiveSessionSummary,
  HEALTH_PROBE_TIMEOUT_MS,
  LiveSessionRecord,
  PinnedSessionRecord,
  SessionInfo,
  SessionListResult,
  clearActiveSessionFile,
  discoverLiveSessions,
  getActiveSessionFilePath,
  getDefaultDiscoveryDir,
  isProcessAlive,
  probeSessionHealth,
  readActiveSessionFile,
  readDiscoveryFile,
  resolveSessionSelector,
  scanDiscoveryEntries,
  writeActiveSessionFile,
};

export const CLIENT_VERSION = "1.1.0";

export interface VersionCheckResult {
  clientVersion: string;
  bridgeVersion: string | null;
  compatible: boolean;
  status: "ok" | "bridge_outdated" | "client_outdated" | "unknown";
  warning?: string;
}

function parseSemverTuple(v: string): [number, number, number] | null {
  const m = v.trim().match(/^(\d+)\.(\d+)(?:\.(\d+))?/);
  if (!m) return null;
  return [Number(m[1]), Number(m[2]), Number(m[3] ?? "0")];
}

export function checkVersionConsistency(bridgeVersion?: string | null): VersionCheckResult {
  if (!bridgeVersion || !bridgeVersion.trim()) {
    return {
      clientVersion: CLIENT_VERSION,
      bridgeVersion: null,
      compatible: false,
      status: "unknown",
      warning: `Bridge did not report bridgeVersion (expected ${CLIENT_VERSION}). Restart PmxEditor after deploying PmxAgentBridge.dll.`,
    };
  }
  const bv = bridgeVersion.trim();
  const cVer = parseSemverTuple(CLIENT_VERSION);
  const bVer = parseSemverTuple(bv);
  if (!cVer || !bVer) {
    const eq = bv === CLIENT_VERSION;
    return {
      clientVersion: CLIENT_VERSION,
      bridgeVersion: bv,
      compatible: eq,
      status: eq ? "ok" : "bridge_outdated",
      ...(eq ? {} : { warning: `Bridge version (${bv}) differs from MCP/CLI client version (${CLIENT_VERSION}).` }),
    };
  }
  for (let i = 0; i < 3; i++) {
    if (bVer[i] < cVer[i]) {
      return {
        clientVersion: CLIENT_VERSION,
        bridgeVersion: bv,
        compatible: false,
        status: "bridge_outdated",
        warning: `PmxAgentBridge (${bv}) is older than MCP/CLI client (${CLIENT_VERSION}). Close PmxEditor, run scripts/deploy.ps1, and restart PmxEditor so new RPC operations are available.`,
      };
    }
    if (bVer[i] > cVer[i]) {
      return {
        clientVersion: CLIENT_VERSION,
        bridgeVersion: bv,
        compatible: false,
        status: "client_outdated",
        warning: `MCP/CLI client (${CLIENT_VERSION}) is older than PmxAgentBridge (${bv}). Rebuild mcp-cli and reconnect/restart the MCP server so new tools/actions appear.`,
      };
    }
  }
  return {
    clientVersion: CLIENT_VERSION,
    bridgeVersion: bv,
    compatible: true,
    status: "ok",
  };
}

export interface BridgeConfig {
  url?: string;
  port?: number;
  token?: string;
  timeoutMs?: number;
  discoveryDir?: string;
  session?: string;
}

export interface DiscoveryInfo {
  pid: number;
  port: number;
  token?: string;
  bridgeVersion?: string;
  peVersion?: string;
  arch?: string;
  exePath?: string;
  startedAt?: string;
}

export interface ResolvedBridgeEndpoint {
  baseUrl: string;
  token?: string;
  source: "explicit-url" | "explicit-port" | "env-url" | "env-port" | "discovery" | "session";
  discovery?: DiscoveryInfo;
  sessionInfo?: SessionInfo;
  liveSessionCount?: number;
  explicitSession?: boolean;
}

export interface HealthResponse {
  ok: boolean;
  bridgeVersion?: string;
  peVersion?: string;
  arch?: string;
  pid?: number;
  port?: number;
  currentFile?: string | null;
  filePath?: string | null;
  modelName?: string | null;
  windowTitle?: string | null;
  dirty?: boolean | null;
  uiResponsive?: boolean;
  uiBusy?: boolean;
  busyReason?: string | null;
  uptimeMs?: number;
  handlersCount?: number;
  [key: string]: unknown;
}

export interface RpcErrorBody {
  code: string;
  message: string;
  details?: unknown;
}

export interface RpcResponse<T = unknown> {
  id?: string;
  ok: boolean;
  data?: T;
  meta?: ResponseMeta;
  error?: RpcErrorBody;
}

export interface BatchStepInput {
  operation?: string;
  op?: string;
  params?: Record<string, unknown>;
  as?: string;
  syncNow?: boolean;
  continueOnError?: boolean;
  when?: Record<string, unknown>;
}

export interface BatchOptions {
  atomicUndo?: boolean;
  stopOnError?: boolean;
  timeoutMs?: number;
  session?: string;
}

export interface SelectSessionResult {
  mode: "pinned" | "auto";
  cleared?: boolean;
  selected: SessionInfo | null;
  activeSession: ActiveSessionSummary | null;
  count: number;
  sessions: SessionInfo[];
}

export interface StatusSummaryResult {
  health: HealthResponse & { endpoint: string };
  activeSession?: ActiveSessionSummary | null;
  sessions?: SessionInfo[];
  resolvedSession?: string;
}

export class BridgeError extends Error {
  readonly code: string;
  readonly exitCode: number;
  readonly details?: unknown;

  constructor(code: string, message: string, exitCode = 1, details?: unknown) {
    super(message);
    this.name = "BridgeError";
    this.code = code;
    this.exitCode = exitCode;
    this.details = details;
  }
}

function buildUnreachableError(primary: DiscoveryInfo | null, primaryPath: string): BridgeError {
  const staleHint = primary
    ? ` Found stale instance.json (PID ${primary.pid} is no longer running).`
    : ` Discovery file not found at ${primaryPath}.`;

  return new BridgeError(
    "BRIDGE_UNREACHABLE",
    `PmxEditor Agent Bridge is not running.${staleHint} Launch PmxEditor (with PmxAgentBridge.dll in _plugin\\User), pass --url/--port, or pass --file / filePath for offline .pmx queries.`,
    3
  );
}

export function discoverBridge(config: BridgeConfig = {}): ResolvedBridgeEndpoint {
  const tokenOverride = config.token || process.env.PMX_AGENT_TOKEN || undefined;

  if (config.url) {
    return {
      baseUrl: config.url.replace(/\/+$/, ""),
      token: tokenOverride,
      source: "explicit-url",
    };
  }

  if (config.port) {
    return {
      baseUrl: `http://127.0.0.1:${config.port}`,
      token: tokenOverride,
      source: "explicit-port",
    };
  }

  if (process.env.PMX_AGENT_URL) {
    return {
      baseUrl: process.env.PMX_AGENT_URL.replace(/\/+$/, ""),
      token: tokenOverride,
      source: "env-url",
    };
  }

  if (process.env.PMX_AGENT_PORT) {
    const envPort = Number(process.env.PMX_AGENT_PORT);
    if (Number.isInteger(envPort) && envPort > 0 && envPort < 65536) {
      return {
        baseUrl: `http://127.0.0.1:${envPort}`,
        token: tokenOverride,
        source: "env-port",
      };
    }
  }

  const dir = config.discoveryDir || getDefaultDiscoveryDir();
  const scanned = scanDiscoveryEntries(dir);

  if (scanned.entries.length > 0) {
    // Respect persisted active_session.json if it matches a live entry
    const filePin = readActiveSessionFile(dir);
    if (filePin) {
      const pinned = matchPinnedEntry(scanned.entries, filePin);
      if (pinned) {
        return {
          baseUrl: `http://127.0.0.1:${pinned.port}`,
          token: tokenOverride ?? pinned.token,
          source: "discovery",
          discovery: pinned,
        };
      }
    }

    // Prefer live instance.json target
    if (scanned.primary && scanned.primaryAlive) {
      const primaryEntry =
        scanned.entries.find((e) => e.port === scanned.primary!.port) ?? scanned.primary;
      return {
        baseUrl: `http://127.0.0.1:${primaryEntry.port}`,
        token: tokenOverride ?? primaryEntry.token,
        source: "discovery",
        discovery: primaryEntry,
      };
    }

    // Fallback: newest live entry in instances/
    const sorted = [...scanned.entries].sort((a, b) =>
      (b.startedAt || "").localeCompare(a.startedAt || "")
    );
    const chosen = sorted[0];
    return {
      baseUrl: `http://127.0.0.1:${chosen.port}`,
      token: tokenOverride ?? chosen.token,
      source: "discovery",
      discovery: chosen,
    };
  }

  throw buildUnreachableError(scanned.primary, scanned.primaryPath);
}

let reqCounter = 0;
function nextRequestId(prefix: string): string {
  reqCounter += 1;
  return `${prefix}-${Date.now().toString(36)}-${reqCounter}`;
}

function extractPortFromUrl(url: string): number {
  try {
    const u = new URL(url);
    return u.port ? Number(u.port) : u.protocol === "https:" ? 443 : 80;
  } catch {
    return -1;
  }
}

function buildSessionMeta(resolved: ResolvedBridgeEndpoint): SessionMeta | undefined {
  if (!resolved.explicitSession && !(resolved.liveSessionCount && resolved.liveSessionCount > 1)) {
    return undefined;
  }
  return {
    pid: resolved.sessionInfo?.pid ?? resolved.discovery?.pid ?? -1,
    port: resolved.sessionInfo?.port ?? resolved.discovery?.port ?? extractPortFromUrl(resolved.baseUrl),
    currentFile: resolved.sessionInfo?.currentFile ?? null,
  };
}

export class BridgeClient {
  private readonly config: BridgeConfig;
  private inMemoryPin: PinnedSessionRecord | "auto" | null = null;

  constructor(config: BridgeConfig = {}) {
    this.config = config;
  }

  getDiscoveryDir(): string {
    return this.config.discoveryDir || getDefaultDiscoveryDir();
  }

  private hasExplicitEndpoint(): boolean {
    return Boolean(this.config.url || this.config.port);
  }

  resolve(): ResolvedBridgeEndpoint {
    return discoverBridge(this.config);
  }

  async listSessions(): Promise<SessionListResult> {
    const dir = this.getDiscoveryDir();
    const result = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });

    // Graceful fallback when user configured explicit --url/--port without discovery files
    if (
      result.count === 0 &&
      !this.config.discoveryDir &&
      !process.env.PMX_AGENT_DISCOVERY_DIR &&
      (this.config.url || this.config.port || process.env.PMX_AGENT_URL || process.env.PMX_AGENT_PORT)
    ) {
      const explicit = discoverBridge(this.config);
      const port = extractPortFromUrl(explicit.baseUrl);
      if (port > 0) {
        const probed = await probeSessionHealth(
          { pid: -1, port, token: explicit.token },
          HEALTH_PROBE_TIMEOUT_MS
        );
        if (probed) {
          probed.info.active = true;
          return {
            count: 1,
            activeSession: buildActiveSummary(probed, false),
            sessions: [probed.info],
            records: [probed],
            activeRecord: probed,
          };
        }
      }
    }

    return result;
  }

  async selectSession(
    selector: string,
    options: { persist?: boolean } = {}
  ): Promise<SelectSessionResult> {
    const sel = selector.trim();
    if (sel.toLowerCase() === "auto" || sel.toLowerCase() === "clear") {
      return this.clearActiveSession(options);
    }

    const dir = this.getDiscoveryDir();
    const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
    const chosen = resolveSessionSelector(sel, list.records);

    const pin: PinnedSessionRecord = {
      pid: chosen.info.pid,
      port: chosen.info.port,
      selector: sel,
      updatedAt: new Date().toISOString(),
    };
    this.inMemoryPin = pin;
    if (options.persist) {
      writeActiveSessionFile(dir, pin);
    }

    for (const r of list.records) {
      r.info.active = r.info.port === chosen.info.port && r.info.pid === chosen.info.pid;
    }

    return {
      mode: "pinned",
      selected: chosen.info,
      activeSession: buildActiveSummary(chosen, true),
      count: list.count,
      sessions: list.sessions,
    };
  }

  async clearActiveSession(options: { persist?: boolean } = {}): Promise<SelectSessionResult> {
    const dir = this.getDiscoveryDir();
    this.inMemoryPin = "auto";
    if (options.persist !== false) {
      clearActiveSessionFile(dir);
    }
    const list = await discoverLiveSessions(dir, { inMemoryPin: "auto" });
    if (options.persist !== false) {
      this.inMemoryPin = null;
    }
    return {
      mode: "auto",
      cleared: true,
      selected: list.activeRecord?.info ?? null,
      activeSession: list.activeSession,
      count: list.count,
      sessions: list.sessions,
    };
  }

  async resolveAsync(sessionOverride?: string): Promise<ResolvedBridgeEndpoint> {
    const tokenOverride = this.config.token || process.env.PMX_AGENT_TOKEN || undefined;
    const dir = this.getDiscoveryDir();
    const explicitSession = sessionOverride?.trim() || this.config.session?.trim() || undefined;

    if (explicitSession) {
      const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
      const chosen = resolveSessionSelector(explicitSession, list.records);
      return {
        baseUrl: chosen.baseUrl,
        token: tokenOverride ?? chosen.discovery.token,
        source: "session",
        discovery: chosen.discovery,
        sessionInfo: chosen.info,
        liveSessionCount: list.count,
        explicitSession: true,
      };
    }

    if (this.config.url) {
      return {
        baseUrl: this.config.url.replace(/\/+$/, ""),
        token: tokenOverride,
        source: "explicit-url",
      };
    }

    if (this.config.port) {
      return {
        baseUrl: `http://127.0.0.1:${this.config.port}`,
        token: tokenOverride,
        source: "explicit-port",
      };
    }

    // Respect in-memory selected session (MCP process override)
    if (this.inMemoryPin && this.inMemoryPin !== "auto") {
      const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
      if (list.activeRecord) {
        return {
          baseUrl: list.activeRecord.baseUrl,
          token: tokenOverride ?? list.activeRecord.discovery.token,
          source: "discovery",
          discovery: list.activeRecord.discovery,
          sessionInfo: list.activeRecord.info,
          liveSessionCount: list.count,
          explicitSession: false,
        };
      }
      const scanned = scanDiscoveryEntries(dir);
      throw buildUnreachableError(scanned.primary, scanned.primaryPath);
    }

    // Env PMX_AGENT_SESSION
    const envSession = process.env.PMX_AGENT_SESSION?.trim();
    if (envSession) {
      const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
      const chosen = resolveSessionSelector(envSession, list.records);
      return {
        baseUrl: chosen.baseUrl,
        token: tokenOverride ?? chosen.discovery.token,
        source: "session",
        discovery: chosen.discovery,
        sessionInfo: chosen.info,
        liveSessionCount: list.count,
        explicitSession: true,
      };
    }

    if (process.env.PMX_AGENT_URL) {
      return {
        baseUrl: process.env.PMX_AGENT_URL.replace(/\/+$/, ""),
        token: tokenOverride,
        source: "env-url",
      };
    }

    if (process.env.PMX_AGENT_PORT) {
      const envPort = Number(process.env.PMX_AGENT_PORT);
      if (Number.isInteger(envPort) && envPort > 0 && envPort < 65536) {
        return {
          baseUrl: `http://127.0.0.1:${envPort}`,
          token: tokenOverride,
          source: "env-port",
        };
      }
    }

    // Discovery mode: fast path for 1 entry, parallel health probe for >1 entries
    const scanned = scanDiscoveryEntries(dir);
    if (scanned.entries.length === 0) {
      throw buildUnreachableError(scanned.primary, scanned.primaryPath);
    }

    if (scanned.entries.length === 1) {
      const only = scanned.entries[0];
      return {
        baseUrl: `http://127.0.0.1:${only.port}`,
        token: tokenOverride ?? only.token,
        source: "discovery",
        discovery: only,
        liveSessionCount: 1,
        explicitSession: false,
      };
    }

    const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
    if (list.activeRecord) {
      return {
        baseUrl: list.activeRecord.baseUrl,
        token: tokenOverride ?? list.activeRecord.discovery.token,
        source: "discovery",
        discovery: list.activeRecord.discovery,
        sessionInfo: list.activeRecord.info,
        liveSessionCount: list.count,
        explicitSession: false,
      };
    }

    throw buildUnreachableError(scanned.primary, scanned.primaryPath);
  }

  private getTimeout(override?: number): number {
    return override ?? this.config.timeoutMs ?? 20000;
  }

  private async requestJsonWithEndpoint<T>(
    resolved: ResolvedBridgeEndpoint,
    method: "GET" | "POST",
    endpointPath: string,
    body?: unknown,
    timeoutMs?: number
  ): Promise<T> {
    const url = `${resolved.baseUrl}${endpointPath}`;
    const headers: Record<string, string> = {
      Accept: "application/json",
    };
    if (body !== undefined) {
      headers["Content-Type"] = "application/json; charset=utf-8";
    }
    if (resolved.token) {
      headers["X-Pmx-Token"] = resolved.token;
    }

    let res: HttpResponseData;
    try {
      res = await httpRequest(url, {
        method,
        headers,
        body: body !== undefined ? JSON.stringify(body) : undefined,
        timeoutMs: this.getTimeout(timeoutMs),
      });
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : String(err);
      const isTimeout =
        err instanceof HttpTimeoutError ||
        (err instanceof Error && (err.name === "TimeoutError" || err.name === "AbortError"));
      if (isTimeout) {
        throw new BridgeError(
          "BRIDGE_TIMEOUT",
          `Timed out waiting for PmxEditor bridge at ${url} (${msg}). Check if a modal dialog is open in PmxEditor.`,
          3
        );
      }
      throw new BridgeError(
        "BRIDGE_UNREACHABLE",
        `Cannot connect to PmxEditor bridge at ${url} (${msg}). Ensure PmxEditor is running with PmxAgentBridge.dll deployed, or use --file / filePath for offline .pmx queries.`,
        3
      );
    }

    const text = res.text;
    let parsed: unknown;
    try {
      parsed = text ? JSON.parse(text) : {};
    } catch {
      throw new BridgeError(
        "INVALID_BRIDGE_RESPONSE",
        `Bridge returned non-JSON HTTP ${res.status}: ${text.slice(0, 200)}`,
        1
      );
    }

    if (!res.ok) {
      const rpcErr = (parsed as Partial<RpcResponse>)?.error;
      if (rpcErr && typeof rpcErr.message === "string") {
        throw new BridgeError(rpcErr.code || `HTTP_${res.status}`, rpcErr.message, 1, rpcErr.details);
      }
      throw new BridgeError(`HTTP_${res.status}`, `Bridge returned HTTP ${res.status}`, 1, parsed);
    }

    return parsed as T;
  }

  async health(timeoutMs?: number, sessionOverride?: string): Promise<HealthResponse & { endpoint: string }> {
    const resolved = await this.resolveAsync(sessionOverride);
    const data = await this.requestJsonWithEndpoint<HealthResponse>(
      resolved,
      "GET",
      "/health",
      undefined,
      timeoutMs ?? 5000
    );
    const out: HealthResponse & { endpoint: string } = { ...data, endpoint: resolved.baseUrl };
    if (out.uiResponsive === false && out.uiBusy === undefined) {
      out.uiBusy = true;
    }
    return out;
  }

  /**
   * Fetches health for the targeted/active session AND automatically includes
   * `sessions` + `activeSession` whenever >1 live PE session is detected.
   */
  async statusSummary(sessionOverride?: string, timeoutMs?: number): Promise<StatusSummaryResult> {
    const explicitSession =
      sessionOverride?.trim() ||
      this.config.session?.trim() ||
      (!this.hasExplicitEndpoint() ? process.env.PMX_AGENT_SESSION?.trim() : undefined) ||
      undefined;

    // Preserve complete isolation when explicit --url/--port is used without discoveryDir or session selector
    if (this.hasExplicitEndpoint() && !explicitSession && !this.config.discoveryDir) {
      const health = await this.health(timeoutMs);
      return { health };
    }

    const dir = this.getDiscoveryDir();
    const scanned = scanDiscoveryEntries(dir);

    // If no discovery entries and no explicit session, fall back to env URL/port or throw unreachable
    if (scanned.entries.length === 0 && !explicitSession) {
      const health = await this.health(timeoutMs);
      return { health };
    }

    const list = await discoverLiveSessions(dir, { inMemoryPin: this.inMemoryPin });
    let target: LiveSessionRecord | null = null;
    if (explicitSession) {
      target = resolveSessionSelector(explicitSession, list.records);
    } else {
      target = list.activeRecord;
    }

    if (!target) {
      // Fallback to env URL/port if configured, else standard unreachable error
      if (!explicitSession && (process.env.PMX_AGENT_URL || process.env.PMX_AGENT_PORT)) {
        const health = await this.health(timeoutMs);
        return { health };
      }
      throw buildUnreachableError(scanned.primary, scanned.primaryPath);
    }

    const health: HealthResponse & { endpoint: string } = target.health
      ? { ...target.health, endpoint: target.baseUrl }
      : {
          ok: true,
          pid: target.info.pid,
          port: target.info.port,
          arch: target.info.arch ?? undefined,
          currentFile: null,
          filePath: null,
          modelName: null,
          windowTitle: null,
          dirty: null,
          uiResponsive: false,
          uiBusy: true,
          busyReason: "Health probe timed out",
          endpoint: target.baseUrl,
        };

    if (health.uiResponsive === false && health.uiBusy === undefined) {
      health.uiBusy = true;
    }

    const result: StatusSummaryResult = {
      health,
      resolvedSession: String(target.info.port),
    };

    if (list.count > 1) {
      result.activeSession = list.activeSession;
      result.sessions = list.sessions;
    }

    return result;
  }

  async rpc<T = unknown>(
    op: string,
    params: Record<string, unknown> = {},
    fold?: FoldOptions,
    timeoutMs?: number,
    sessionOverride?: string
  ): Promise<{ data: T; meta: ResponseMeta }> {
    const resolved = await this.resolveAsync(sessionOverride);
    const payload: Record<string, unknown> = {
      id: nextRequestId("rpc"),
      op,
      params,
    };
    if (fold) {
      payload.fold = fold;
    }

    const res = await this.requestJsonWithEndpoint<RpcResponse<T>>(
      resolved,
      "POST",
      "/rpc",
      payload,
      timeoutMs
    );
    if (!res.ok) {
      const err = res.error;
      throw new BridgeError(
        err?.code || "RPC_ERROR",
        err?.message || `Operation '${op}' failed`,
        1,
        err?.details
      );
    }

    const sessionMeta = buildSessionMeta(resolved);
    const meta: ResponseMeta = {
      op,
      source: "live",
      ...(res.meta ?? {}),
      ...(sessionMeta ? { session: sessionMeta } : {}),
    };

    // Never truncate raw image base64 payloads inside rpc() — caller extracts image block first
    const isImagePayload =
      res.data !== null &&
      typeof res.data === "object" &&
      typeof (res.data as Record<string, unknown>).base64 === "string" &&
      typeof (res.data as Record<string, unknown>).mimeType === "string";

    if (isImagePayload) {
      return { data: res.data as T, meta };
    }

    const folded = foldResponse(res.data, meta, fold);
    return { data: folded.data as T, meta: folded.meta };
  }

  async batch(
    steps: BatchStepInput[],
    options: BatchOptions = {}
  ): Promise<{ data: unknown; meta: ResponseMeta }> {
    const resolved = await this.resolveAsync(options.session);
    const normalizedSteps = steps.map((s) => ({
      op: s.op ?? s.operation,
      params: s.params ?? {},
      ...(s.as ? { as: s.as } : {}),
      ...(s.syncNow !== undefined ? { syncNow: s.syncNow } : {}),
      ...(s.continueOnError !== undefined ? { continueOnError: s.continueOnError } : {}),
      ...(s.when !== undefined ? { when: s.when } : {}),
    }));

    const payload = {
      id: nextRequestId("batch"),
      atomicUndo: options.atomicUndo ?? true,
      stopOnError: options.stopOnError ?? true,
      steps: normalizedSteps,
    };

    const res = await this.requestJsonWithEndpoint<RpcResponse>(
      resolved,
      "POST",
      "/batch",
      payload,
      options.timeoutMs ?? 60000
    );
    if (!res.ok) {
      const err = res.error;
      throw new BridgeError(
        err?.code || "BATCH_ERROR",
        err?.message || "Batch execution failed",
        1,
        err?.details
      );
    }

    const sessionMeta = buildSessionMeta(resolved);
    return {
      data: res.data,
      meta: {
        op: "batch",
        source: "live",
        ...(res.meta ?? {}),
        ...(sessionMeta ? { session: sessionMeta } : {}),
      },
    };
  }
}
