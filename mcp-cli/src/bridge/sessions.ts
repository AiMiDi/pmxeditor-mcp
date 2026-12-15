import fs from "node:fs";
import path from "node:path";
import os from "node:os";
import { BridgeError, DiscoveryInfo, HealthResponse } from "./client.js";
import { HttpTimeoutError, httpRequest } from "./http.js";

export const HEALTH_PROBE_TIMEOUT_MS = 1500;

export interface SessionInfo {
  sessionId: string;
  pid: number;
  port: number;
  arch: string | null;
  currentFile: string | null;
  filePath: string | null;
  modelName: string | null;
  windowTitle: string | null;
  dirty: boolean | null;
  uiBusy: boolean;
  uiResponsive: boolean;
  status: "ready" | "busy";
  active: boolean;
  startedAt: string | null;
}

export interface ActiveSessionSummary {
  sessionId: string;
  pid: number;
  port: number;
  currentFile: string | null;
  modelName: string | null;
  pinned: boolean;
}

export interface PinnedSessionRecord {
  pid: number;
  port: number;
  selector?: string;
  updatedAt: string;
}

export interface LiveSessionRecord {
  discovery: DiscoveryInfo;
  info: SessionInfo;
  health?: HealthResponse;
  baseUrl: string;
}

export interface SessionListResult {
  count: number;
  activeSession: ActiveSessionSummary | null;
  sessions: SessionInfo[];
  records: LiveSessionRecord[];
  activeRecord: LiveSessionRecord | null;
}

export interface ScannedDiscovery {
  entries: DiscoveryInfo[];
  primary: DiscoveryInfo | null;
  primaryAlive: boolean;
  primaryPath: string;
  prunedStaleCount: number;
}

export function getDefaultDiscoveryDir(): string {
  const envDir = process.env.PMX_AGENT_DISCOVERY_DIR?.trim();
  if (envDir) {
    return envDir;
  }
  const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), "AppData", "Local");
  return path.join(localAppData, "PmxAgentBridge");
}

export function isProcessAlive(pid: number): boolean {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (err: unknown) {
    const code = (err as NodeJS.ErrnoException)?.code;
    // EPERM means the process exists but we lack signal permission
    return code === "EPERM";
  }
}

export function readDiscoveryFile(filePath: string): DiscoveryInfo | null {
  try {
    if (!fs.existsSync(filePath)) return null;
    const raw = fs.readFileSync(filePath, "utf8");
    const parsed = JSON.parse(raw) as Partial<DiscoveryInfo>;
    if (typeof parsed.port !== "number" || !Number.isFinite(parsed.port)) return null;
    return {
      pid: typeof parsed.pid === "number" ? parsed.pid : -1,
      port: parsed.port,
      token: typeof parsed.token === "string" ? parsed.token : undefined,
      bridgeVersion: parsed.bridgeVersion,
      peVersion: parsed.peVersion,
      arch: parsed.arch,
      exePath: parsed.exePath,
      startedAt: parsed.startedAt,
    };
  } catch {
    return null;
  }
}

function tryUnlink(filePath: string): boolean {
  try {
    if (fs.existsSync(filePath)) {
      fs.unlinkSync(filePath);
      return true;
    }
  } catch {
    // Ignore permission/race errors
  }
  return false;
}

/**
 * Scans `instances/*.json` and fallback `instance.json`, prunes stale dead-PID
 * files in `instances/`, and deduplicates live entries by port.
 */
export function scanDiscoveryEntries(discoveryDir: string): ScannedDiscovery {
  const primaryPath = path.join(discoveryDir, "instance.json");
  const primary = readDiscoveryFile(primaryPath);
  const primaryAlive = Boolean(primary && (primary.pid <= 0 || isProcessAlive(primary.pid)));

  let prunedStaleCount = 0;
  const byPort = new Map<number, { info: DiscoveryInfo; fromInstancesDir: boolean }>();

  const instancesDir = path.join(discoveryDir, "instances");
  if (fs.existsSync(instancesDir)) {
    try {
      const files = fs.readdirSync(instancesDir).filter((f) => f.endsWith(".json"));
      for (const f of files) {
        const fullPath = path.join(instancesDir, f);
        const info = readDiscoveryFile(fullPath);
        if (!info) continue;
        if (info.pid > 0 && !isProcessAlive(info.pid)) {
          if (tryUnlink(fullPath)) prunedStaleCount += 1;
          continue;
        }
        const existing = byPort.get(info.port);
        if (!existing || (info.startedAt || "") >= (existing.info.startedAt || "")) {
          byPort.set(info.port, { info, fromInstancesDir: true });
        }
      }
    } catch {
      // Ignore directory read errors
    }
  }

  if (primary && primaryAlive) {
    const existing = byPort.get(primary.port);
    if (!existing) {
      byPort.set(primary.port, { info: primary, fromInstancesDir: false });
    } else if (!existing.info.token && primary.token) {
      existing.info = { ...existing.info, token: primary.token };
    }
  }

  const entries = Array.from(byPort.values())
    .map((v) => v.info)
    .sort((a, b) => a.port - b.port);

  return {
    entries,
    primary,
    primaryAlive,
    primaryPath,
    prunedStaleCount,
  };
}

export function getActiveSessionFilePath(discoveryDir: string): string {
  return path.join(discoveryDir, "active_session.json");
}

export function readActiveSessionFile(discoveryDir: string): PinnedSessionRecord | null {
  try {
    const p = getActiveSessionFilePath(discoveryDir);
    if (!fs.existsSync(p)) return null;
    const raw = fs.readFileSync(p, "utf8");
    const parsed = JSON.parse(raw) as Partial<PinnedSessionRecord>;
    if (typeof parsed.port !== "number" || !Number.isFinite(parsed.port)) return null;
    return {
      pid: typeof parsed.pid === "number" ? parsed.pid : -1,
      port: parsed.port,
      selector: typeof parsed.selector === "string" ? parsed.selector : undefined,
      updatedAt: typeof parsed.updatedAt === "string" ? parsed.updatedAt : "",
    };
  } catch {
    return null;
  }
}

export function writeActiveSessionFile(discoveryDir: string, record: PinnedSessionRecord): void {
  fs.mkdirSync(discoveryDir, { recursive: true });
  const targetPath = getActiveSessionFilePath(discoveryDir);
  const tmpPath = `${targetPath}.${process.pid}.${Date.now()}.tmp`;
  fs.writeFileSync(tmpPath, JSON.stringify(record, null, 2), "utf8");
  try {
    fs.renameSync(tmpPath, targetPath);
  } catch {
    // Fallback copy + unlink on Windows if rename collides
    fs.writeFileSync(targetPath, JSON.stringify(record, null, 2), "utf8");
    tryUnlink(tmpPath);
  }
}

export function clearActiveSessionFile(discoveryDir: string): boolean {
  return tryUnlink(getActiveSessionFilePath(discoveryDir));
}

function matchesPin(record: { pid: number; port: number }, pin: PinnedSessionRecord): boolean {
  if (pin.pid > 0 && record.pid > 0) {
    return record.pid === pin.pid && record.port === pin.port;
  }
  return record.port === pin.port;
}

export function matchPinnedEntry(entries: DiscoveryInfo[], pin: PinnedSessionRecord): DiscoveryInfo | null {
  return entries.find((e) => matchesPin(e, pin)) ?? null;
}

function nullableString(v: unknown): string | null {
  return typeof v === "string" && v.length > 0 ? v : null;
}

function nullableBoolean(v: unknown): boolean | null {
  return typeof v === "boolean" ? v : null;
}

/**
 * Probes GET /health on a discovered bridge endpoint with a short timeout.
 * - Healthy/busy response -> returns LiveSessionRecord.
 * - Timeout on a live PID -> keeps session listed with uiBusy=true, status="busy".
 * - Connection refused / unreachable -> returns null (not listening).
 */
export async function probeSessionHealth(
  entry: DiscoveryInfo,
  timeoutMs = HEALTH_PROBE_TIMEOUT_MS
): Promise<LiveSessionRecord | null> {
  const baseUrl = `http://127.0.0.1:${entry.port}`;
  const serverUiTimeout = Math.max(200, Math.min(10000, Math.floor(timeoutMs * 0.7)));
  const url = `${baseUrl}/health?timeoutMs=${serverUiTimeout}`;

  try {
    const res = await httpRequest(url, {
      method: "GET",
      headers: { Accept: "application/json" },
      timeoutMs,
    });

    if (!res.ok) {
      return null;
    }

    const data = (res.text ? JSON.parse(res.text) : {}) as HealthResponse;
    const pid = typeof data.pid === "number" && data.pid > 0 ? data.pid : entry.pid;
    const port = typeof data.port === "number" && data.port > 0 ? data.port : entry.port;
    const uiBusy = data.uiBusy === true || data.uiResponsive === false;
    const uiResponsive = typeof data.uiResponsive === "boolean" ? data.uiResponsive : !uiBusy;
    const currentFile = nullableString(data.currentFile) ?? nullableString(data.filePath);
    const filePath = nullableString(data.filePath) ?? currentFile;

    const info: SessionInfo = {
      sessionId: String(port),
      pid,
      port,
      arch: nullableString(data.arch) ?? nullableString(entry.arch),
      currentFile,
      filePath,
      modelName: nullableString(data.modelName),
      windowTitle: nullableString(data.windowTitle),
      dirty: nullableBoolean(data.dirty),
      uiBusy,
      uiResponsive,
      status: uiBusy ? "busy" : "ready",
      active: false,
      startedAt: nullableString(entry.startedAt),
    };

    return {
      discovery: { ...entry, pid, port },
      info,
      health: {
        ...data,
        uiBusy,
        uiResponsive,
      },
      baseUrl,
    };
  } catch (err: unknown) {
    const isTimeout =
      err instanceof HttpTimeoutError ||
      (err instanceof Error && (err.name === "TimeoutError" || err.name === "AbortError"));
    if (isTimeout && (entry.pid <= 0 || isProcessAlive(entry.pid))) {
      const info: SessionInfo = {
        sessionId: String(entry.port),
        pid: entry.pid,
        port: entry.port,
        arch: nullableString(entry.arch),
        currentFile: null,
        filePath: null,
        modelName: null,
        windowTitle: null,
        dirty: null,
        uiBusy: true,
        uiResponsive: false,
        status: "busy",
        active: false,
        startedAt: nullableString(entry.startedAt),
      };
      return {
        discovery: entry,
        info,
        baseUrl,
      };
    }
    return null;
  }
}

export function buildActiveSummary(record: LiveSessionRecord, pinned: boolean): ActiveSessionSummary {
  return {
    sessionId: record.info.sessionId,
    pid: record.info.pid,
    port: record.info.port,
    currentFile: record.info.currentFile,
    modelName: record.info.modelName,
    pinned,
  };
}

/**
 * Discovers all live PmxEditor bridge sessions in `discoveryDir`, probes their
 * `/health` endpoints in parallel, and determines the active default session.
 */
export async function discoverLiveSessions(
  discoveryDir: string,
  options: {
    inMemoryPin?: PinnedSessionRecord | "auto" | null;
    probeTimeoutMs?: number;
  } = {}
): Promise<SessionListResult> {
  const scanned = scanDiscoveryEntries(discoveryDir);
  const probed = await Promise.all(
    scanned.entries.map((entry) => probeSessionHealth(entry, options.probeTimeoutMs ?? HEALTH_PROBE_TIMEOUT_MS))
  );

  const records = probed
    .filter((r): r is LiveSessionRecord => r !== null)
    .sort((a, b) => a.info.port - b.info.port);

  if (records.length === 0) {
    return {
      count: 0,
      activeSession: null,
      sessions: [],
      records: [],
      activeRecord: null,
    };
  }

  let activeRecord: LiveSessionRecord | null = null;
  let pinned = false;

  // 1. In-memory pin (MCP process override)
  if (options.inMemoryPin && options.inMemoryPin !== "auto") {
    const hit = records.find((r) => matchesPin(r.info, options.inMemoryPin as PinnedSessionRecord));
    if (hit) {
      activeRecord = hit;
      pinned = true;
    }
  }

  // 2. Persisted active_session.json (unless MCP explicitly reset to "auto")
  if (!activeRecord && options.inMemoryPin !== "auto") {
    const filePin = readActiveSessionFile(discoveryDir);
    if (filePin) {
      const hit = records.find((r) => matchesPin(r.info, filePin));
      if (hit) {
        activeRecord = hit;
        pinned = true;
      } else {
        // Stale pinned session (PE was closed) — clean it up so auto-latest takes over
        clearActiveSessionFile(discoveryDir);
      }
    }
  }

  // 3. Auto-latest: prefer live instance.json target, else newest startedAt (fallback highest port)
  if (!activeRecord) {
    if (scanned.primary && scanned.primaryAlive) {
      const primaryHit = records.find(
        (r) =>
          r.info.port === scanned.primary!.port &&
          (scanned.primary!.pid <= 0 || r.info.pid === scanned.primary!.pid)
      );
      if (primaryHit) {
        activeRecord = primaryHit;
      }
    }
    if (!activeRecord) {
      const sortedNewest = [...records].sort((a, b) => {
        const cmp = (b.info.startedAt || "").localeCompare(a.info.startedAt || "");
        if (cmp !== 0) return cmp;
        return b.info.port - a.info.port;
      });
      activeRecord = sortedNewest[0];
    }
  }

  for (const r of records) {
    r.info.active = activeRecord !== null && r.info.port === activeRecord.info.port && r.info.pid === activeRecord.info.pid;
  }

  return {
    count: records.length,
    activeSession: activeRecord ? buildActiveSummary(activeRecord, pinned) : null,
    sessions: records.map((r) => r.info),
    records,
    activeRecord,
  };
}

function formatCandidateBrief(s: SessionInfo): string {
  const parts = [`port=${s.port}`, `pid=${s.pid}`];
  if (s.modelName) parts.push(`model="${s.modelName}"`);
  if (s.currentFile) parts.push(`file="${s.currentFile}"`);
  else if (s.windowTitle) parts.push(`window="${s.windowTitle}"`);
  return `{${parts.join(", ")}}`;
}

function candidateDetails(s: SessionInfo): Record<string, unknown> {
  return {
    sessionId: s.sessionId,
    port: s.port,
    pid: s.pid,
    currentFile: s.currentFile,
    modelName: s.modelName,
    windowTitle: s.windowTitle,
    status: s.status,
  };
}

/**
 * Resolves a session selector (port, `pid:<n>`, numeric PID, sessionId, or
 * case-insensitive substring of `currentFile` / `modelName` / `windowTitle`).
 * Throws `AMBIGUOUS_SESSION` or `SESSION_NOT_FOUND` with rich candidate details.
 */
export function resolveSessionSelector(
  selectorRaw: string | number,
  records: LiveSessionRecord[]
): LiveSessionRecord {
  const sel = String(selectorRaw).trim();
  if (!sel) {
    throw new BridgeError("SESSION_NOT_FOUND", "Empty session selector.", 1, {
      selector: sel,
      liveSessions: records.map((r) => candidateDetails(r.info)),
    });
  }

  if (records.length === 0) {
    throw new BridgeError(
      "SESSION_NOT_FOUND",
      `Session '${sel}' not found: no live PmxEditor bridge sessions are currently running.`,
      3,
      { selector: sel, liveSessions: [] }
    );
  }

  // 1. Explicit `pid:<n>` syntax
  if (/^pid:/i.test(sel)) {
    const pidStr = sel.slice(4).trim();
    const pidNum = Number(pidStr);
    if (!Number.isInteger(pidNum) || pidNum <= 0) {
      throw new BridgeError(
        "SESSION_NOT_FOUND",
        `Invalid PID selector '${sel}'. Live sessions: ${records.map((r) => formatCandidateBrief(r.info)).join("; ")}`,
        1,
        { selector: sel, liveSessions: records.map((r) => candidateDetails(r.info)) }
      );
    }
    const hits = records.filter((r) => r.info.pid === pidNum);
    if (hits.length === 1) return hits[0];
    if (hits.length > 1) {
      throw new BridgeError(
        "AMBIGUOUS_SESSION",
        `Session selector '${sel}' matched ${hits.length} live sessions: ${hits.map((h) => formatCandidateBrief(h.info)).join("; ")}. Specify port to disambiguate.`,
        1,
        { selector: sel, candidates: hits.map((h) => candidateDetails(h.info)) }
      );
    }
    throw new BridgeError(
      "SESSION_NOT_FOUND",
      `No live PmxEditor session with PID ${pidNum}. Live sessions: ${records.map((r) => formatCandidateBrief(r.info)).join("; ")}`,
      1,
      { selector: sel, liveSessions: records.map((r) => candidateDetails(r.info)) }
    );
  }

  // 2. Pure integer: exact port first, then exact PID
  if (/^\d+$/.test(sel)) {
    const num = Number(sel);
    const portHit = records.find((r) => r.info.port === num);
    if (portHit) return portHit;

    const pidHits = records.filter((r) => r.info.pid === num);
    if (pidHits.length === 1) return pidHits[0];
    if (pidHits.length > 1) {
      throw new BridgeError(
        "AMBIGUOUS_SESSION",
        `Session selector '${sel}' matched ${pidHits.length} live sessions by PID: ${pidHits.map((h) => formatCandidateBrief(h.info)).join("; ")}. Specify port to disambiguate.`,
        1,
        { selector: sel, candidates: pidHits.map((h) => candidateDetails(h.info)) }
      );
    }
  }

  // 3. Exact sessionId match
  const exactId = records.find((r) => r.info.sessionId.toLowerCase() === sel.toLowerCase());
  if (exactId) return exactId;

  // 4. Case-insensitive substring match against currentFile, filePath, modelName, windowTitle
  const lower = sel.toLowerCase();
  const matches = records.filter((r) => {
    const fields = [r.info.currentFile, r.info.filePath, r.info.modelName, r.info.windowTitle];
    return fields.some((f) => typeof f === "string" && f.toLowerCase().includes(lower));
  });

  if (matches.length === 1) {
    return matches[0];
  }

  if (matches.length > 1) {
    throw new BridgeError(
      "AMBIGUOUS_SESSION",
      `Session selector '${sel}' matched ${matches.length} live PmxEditor sessions: ${matches.map((m) => formatCandidateBrief(m.info)).join("; ")}. Narrow the query or select by port/pid.`,
      1,
      {
        selector: sel,
        candidates: matches.map((m) => candidateDetails(m.info)),
      }
    );
  }

  throw new BridgeError(
    "SESSION_NOT_FOUND",
    `No live PmxEditor session matched '${sel}'. Live sessions: ${records.map((r) => formatCandidateBrief(r.info)).join("; ")}`,
    1,
    {
      selector: sel,
      liveSessions: records.map((r) => candidateDetails(r.info)),
    }
  );
}
