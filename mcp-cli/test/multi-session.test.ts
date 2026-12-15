import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn, ChildProcess } from "node:child_process";
import { fileURLToPath } from "node:url";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import {
  BridgeClient,
  discoverLiveSessions,
  getActiveSessionFilePath,
} from "../src/bridge/client.js";
import { createPmxMcpServer } from "../src/mcp/server.js";
import { runCli } from "../src/cli.js";

const TINY_PNG_BASE64 =
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==";

interface NamedMockConfig {
  label: string;
  pid: number;
  token: string;
  currentFile: string | null;
  modelName: string | null;
  windowTitle: string | null;
  dirty?: boolean | null;
  busy?: boolean;
  stallHealthMs?: number;
}

interface NamedMockHandle {
  label: string;
  pid: number;
  port: number;
  token: string;
  url: string;
  calls: Array<{ method: string; path: string; op?: string }>;
  close: () => Promise<void>;
}

async function startNamedMockBridge(cfg: NamedMockConfig): Promise<NamedMockHandle> {
  const calls: Array<{ method: string; path: string; op?: string }> = [];

  const server = http.createServer((req, res) => {
    const chunks: Buffer[] = [];
    req.on("data", (c) => chunks.push(c));
    req.on("end", () => {
      const raw = Buffer.concat(chunks).toString("utf8");
      const body = raw ? JSON.parse(raw) : undefined;
      const op = typeof body?.op === "string" ? body.op : undefined;
      calls.push({ method: req.method || "GET", path: req.url || "/", op });

      const port = (server.address() as { port: number }).port;
      res.setHeader("Content-Type", "application/json");

      if (req.method === "GET" && (req.url === "/health" || req.url?.startsWith("/health?"))) {
        const respond = () => {
          if (res.writableEnded || res.destroyed) return;
          if (cfg.busy) {
            res.end(
              JSON.stringify({
                ok: true,
                bridgeVersion: "1.0.0",
                peVersion: "0.2.5.4",
                arch: "x64",
                pid: cfg.pid,
                port,
                currentFile: null,
                filePath: null,
                modelName: null,
                windowTitle: null,
                dirty: null,
                uiResponsive: false,
                uiBusy: true,
                busyReason: "Modal dialog open",
                uptimeMs: 500,
                handlersCount: 19,
              })
            );
            return;
          }
          res.end(
            JSON.stringify({
              ok: true,
              bridgeVersion: "1.0.0",
              peVersion: "0.2.5.4",
              arch: "x64",
              pid: cfg.pid,
              port,
              currentFile: cfg.currentFile,
              filePath: cfg.currentFile,
              modelName: cfg.modelName,
              windowTitle: cfg.windowTitle,
              dirty: cfg.dirty ?? false,
              uiResponsive: true,
              uiBusy: false,
              uptimeMs: 1200,
              handlersCount: 19,
            })
          );
        };

        if (cfg.stallHealthMs && cfg.stallHealthMs > 0) {
          const timer = setTimeout(respond, cfg.stallHealthMs);
          timer.unref();
          return;
        }
        respond();
        return;
      }

      if (req.headers["x-pmx-token"] !== cfg.token) {
        res.statusCode = 401;
        res.end(JSON.stringify({ ok: false, error: { code: "UNAUTHORIZED", message: "Bad token" } }));
        return;
      }

      if (req.method === "POST" && req.url === "/rpc") {
        const rpc = body as { id: string; op: string; params: Record<string, unknown> };
        if (rpc.op === "view.capture" || rpc.op === "view.capture_multiview") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                mimeType: "image/png",
                width: 1,
                height: 1,
                base64: TINY_PNG_BASE64,
                preset: rpc.params?.preset ?? "current",
                serverLabel: cfg.label,
              },
              meta: { op: rpc.op, durationMs: 3.0 },
            })
          );
          return;
        }
        if (rpc.op === "query.snapshot") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                source: "live",
                serverLabel: cfg.label,
                filePath: cfg.currentFile,
                modelName: cfg.modelName,
                counts: { vertices: cfg.label === "A" ? 111 : 222, bones: cfg.label === "A" ? 11 : 22 },
              },
              meta: { op: rpc.op, durationMs: 1.5 },
            })
          );
          return;
        }
        if (rpc.op === "bone.list") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                total: 1,
                offset: 0,
                limit: 50,
                hasMore: false,
                nextOffset: null,
                items: [{ index: 0, name: `Root_${cfg.label}` }],
              },
              meta: { op: rpc.op, durationMs: 1.0 },
            })
          );
          return;
        }
        if (rpc.op === "plugin.list") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                total: 1,
                items: [{ id: `pe:${cfg.label}`, kind: "pe", cleanMenuText: `Plugin_${cfg.label}` }],
              },
              meta: { op: rpc.op, durationMs: 1.0 },
            })
          );
          return;
        }
        res.end(
          JSON.stringify({
            id: rpc.id,
            ok: true,
            data: { serverLabel: cfg.label, echoedOp: rpc.op, params: rpc.params },
            meta: { op: rpc.op, durationMs: 1.0 },
          })
        );
        return;
      }

      if (req.method === "POST" && req.url === "/batch") {
        const batch = body as {
          id: string;
          atomicUndo: boolean;
          steps: Array<{ op: string; params: Record<string, unknown>; as?: string }>;
        };
        res.end(
          JSON.stringify({
            id: batch.id,
            ok: true,
            data: {
              serverLabel: cfg.label,
              atomicUndo: batch.atomicUndo,
              completedSteps: batch.steps.length,
              results: batch.steps.map((s, idx) => ({
                step: idx,
                op: s.op,
                as: s.as,
                data: { serverLabel: cfg.label, index: idx },
              })),
            },
            meta: { op: "batch", durationMs: 2.0 },
          })
        );
        return;
      }

      res.statusCode = 404;
      res.end(JSON.stringify({ ok: false, error: { code: "NOT_FOUND", message: "Unknown endpoint" } }));
    });
  });

  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  const port = (server.address() as { port: number }).port;
  return {
    label: cfg.label,
    pid: cfg.pid,
    port,
    token: cfg.token,
    url: `http://127.0.0.1:${port}`,
    calls,
    close: () =>
      new Promise<void>((resolve) => {
        server.close(() => resolve());
        server.closeAllConnections?.();
      }),
  };
}

function spawnIdleHelperProcess(): ChildProcess {
  const child = spawn(process.execPath, ["-e", "setInterval(() => {}, 60000);"], {
    stdio: "ignore",
    windowsHide: true,
  });
  return child;
}

function writeInstanceFiles(
  discoveryDir: string,
  entries: Array<{ pid: number; port: number; token: string; startedAt: string; arch?: string }>,
  primaryIndex: number
): void {
  const instancesDir = path.join(discoveryDir, "instances");
  fs.mkdirSync(instancesDir, { recursive: true });
  for (const e of entries) {
    const payload = {
      pid: e.pid,
      port: e.port,
      token: e.token,
      bridgeVersion: "1.0.0",
      peVersion: "0.2.5.4",
      arch: e.arch ?? "x64",
      startedAt: e.startedAt,
    };
    fs.writeFileSync(path.join(instancesDir, `${e.pid}.json`), JSON.stringify(payload), "utf8");
  }
  if (primaryIndex >= 0 && primaryIndex < entries.length) {
    const p = entries[primaryIndex];
    fs.writeFileSync(
      path.join(discoveryDir, "instance.json"),
      JSON.stringify({
        pid: p.pid,
        port: p.port,
        token: p.token,
        bridgeVersion: "1.0.0",
        peVersion: "0.2.5.4",
        arch: p.arch ?? "x64",
        startedAt: p.startedAt,
      }),
      "utf8"
    );
  }
}

test("Multi-session MCP E2E: 2 concurrent PE bridges, 8 tools (<4.5KB), per-call targeting, select_session, errors, stale PID prune", async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-multi-mcp-"));
  const helperProc = spawnIdleHelperProcess();
  assert.ok(helperProc.pid && helperProc.pid !== process.pid, "Expected distinct helper PID");

  const pidA = process.pid;
  const pidB = helperProc.pid;

  const mockA = await startNamedMockBridge({
    label: "A",
    pid: pidA,
    token: "token-A",
    currentFile: "F:\\models\\Anchorage_Moon_v1.pmx",
    modelName: "Anchorage",
    windowTitle: "PmxEditor - Anchorage_Moon_v1.pmx",
    dirty: true,
  });
  const mockB = await startNamedMockBridge({
    label: "B",
    pid: pidB,
    token: "token-B",
    currentFile: "F:\\models\\Kokona_v2.pmx",
    modelName: "Kokona",
    windowTitle: "PmxEditor - Kokona_v2.pmx",
    dirty: false,
  });

  // Write live instances + primary pointing to B + stale dead-PID entry
  writeInstanceFiles(
    tmpDir,
    [
      { pid: pidA, port: mockA.port, token: mockA.token, startedAt: "2026-12-15T10:00:00Z" },
      { pid: pidB, port: mockB.port, token: mockB.token, startedAt: "2026-12-15T10:05:00Z" },
    ],
    1
  );
  const stalePath = path.join(tmpDir, "instances", "999999.json");
  fs.writeFileSync(
    stalePath,
    JSON.stringify({ pid: 999999, port: 19855, token: "dead", startedAt: "2026-12-15T09:00:00Z" }),
    "utf8"
  );

  const bridge = new BridgeClient({ discoveryDir: tmpDir });
  const server = createPmxMcpServer({ bridgeClient: bridge });
  const client = new Client({ name: "test-multi-mcp", version: "1.0.0" });
  const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();

  await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);

  try {
    // 1. Verify tools/list STILL has EXACTLY 8 tools and < 4,500 bytes
    const listTools = await client.listTools();
    assert.equal(listTools.tools.length, 8);
    assert.deepEqual(
      listTools.tools.map((t) => t.name),
      ["pe_status", "pe_catalog", "pe_help", "pe_query", "pe_view", "pe_call", "pe_batch", "pe_plugin"]
    );
    const schemaBytes = Buffer.byteLength(JSON.stringify(listTools.tools), "utf8");
    assert.ok(schemaBytes < 4500, `Expected schema < 4500 bytes, got ${schemaBytes} bytes`);

    // 2. pe_status(action="list_sessions") lists both sessions and auto-prunes stale dead-PID file
    const listRes = await client.callTool({
      name: "pe_status",
      arguments: { action: "list_sessions" },
    });
    assert.notEqual(listRes.isError, true);
    const listJson = JSON.parse((listRes.content as Array<{ text: string }>)[0].text);
    assert.equal(listJson.ok, true);
    assert.equal(listJson.count, 2);
    assert.equal(listJson.sessions.length, 2);
    assert.equal(listJson.activeSession.port, mockB.port);
    assert.equal(listJson.activeSession.pid, pidB);
    assert.equal(listJson.activeSession.pinned, false);
    assert.equal(fs.existsSync(stalePath), false, "Stale dead-PID file should be auto-pruned");

    const sessA = listJson.sessions.find((s: { port: number }) => s.port === mockA.port);
    const sessB = listJson.sessions.find((s: { port: number }) => s.port === mockB.port);
    assert.equal(sessA.modelName, "Anchorage");
    assert.equal(sessA.windowTitle, "PmxEditor - Anchorage_Moon_v1.pmx");
    assert.equal(sessA.active, false);
    assert.equal(sessB.modelName, "Kokona");
    assert.equal(sessB.active, true);

    // 3. Default pe_status automatically includes sessions summary + activeSession when >1 live session
    const statusRes = await client.callTool({ name: "pe_status", arguments: {} });
    const statusJson = JSON.parse((statusRes.content as Array<{ text: string }>)[0].text);
    assert.equal(statusJson.ok, true);
    assert.equal(statusJson.bridge.port, mockB.port);
    assert.equal(statusJson.bridge.modelName, "Kokona");
    assert.equal(statusJson.sessions.length, 2);
    assert.equal(statusJson.activeSession.port, mockB.port);

    // 4. Target session A independently by port, pid:<n>, numeric PID, and substring across tools
    // 4a. pe_query by port
    const qPort = await client.callTool({
      name: "pe_query",
      arguments: { kind: "snapshot", session: String(mockA.port) },
    });
    const qPortJson = JSON.parse((qPort.content as Array<{ text: string }>)[0].text);
    assert.equal(qPortJson.data.serverLabel, "A");
    assert.deepEqual(qPortJson.meta.session, {
      pid: pidA,
      port: mockA.port,
      currentFile: "F:\\models\\Anchorage_Moon_v1.pmx",
    });

    // 4b. pe_call by pid:<n>
    const callPid = await client.callTool({
      name: "pe_call",
      arguments: { operation: "bone.list", session: `pid:${pidA}` },
    });
    const callPidJson = JSON.parse((callPid.content as Array<{ text: string }>)[0].text);
    assert.equal(callPidJson.data.items[0].name, "Root_A");
    assert.equal(callPidJson.meta.session.port, mockA.port);
    assert.equal(callPidJson.meta.session.pid, pidA);

    // 4c. pe_view by modelName / filename substring (case-insensitive)
    const viewSub = await client.callTool({
      name: "pe_view",
      arguments: { preset: "front", session: "anchorage" },
    });
    const viewBlocks = viewSub.content as Array<{ type: string; text?: string; data?: string }>;
    assert.equal(viewBlocks.length, 2);
    const viewJson = JSON.parse(viewBlocks[0].text!);
    assert.equal(viewJson.data.serverLabel, "A");
    assert.equal(viewJson.meta.session.port, mockA.port);
    assert.equal(viewBlocks[1].type, "image");
    assert.equal(viewBlocks[1].data, TINY_PNG_BASE64);

    // 4d. pe_batch + captureAfter by substring
    const batchSub = await client.callTool({
      name: "pe_batch",
      arguments: {
        steps: [{ operation: "bone.create", params: { name: "TestBone" } }],
        captureAfter: { preset: "front" },
        session: "Anchorage_Moon",
      },
    });
    const batchBlocks = batchSub.content as Array<{ type: string; text?: string; data?: string }>;
    assert.equal(batchBlocks.length, 2);
    const batchJson = JSON.parse(batchBlocks[0].text!);
    assert.equal(batchJson.data.serverLabel, "A");
    assert.equal(batchJson.capture.serverLabel, "A");
    assert.equal(batchJson.meta.session.port, mockA.port);

    // 4e. pe_plugin by numeric PID
    const plugPid = await client.callTool({
      name: "pe_plugin",
      arguments: { action: "list", session: String(pidA) },
    });
    const plugJson = JSON.parse((plugPid.content as Array<{ text: string }>)[0].text);
    assert.equal(plugJson.data.items[0].cleanMenuText, "Plugin_A");
    assert.equal(plugJson.meta.session.port, mockA.port);

    // 5. Verify default active session is STILL B after per-call overrides!
    const defaultQ = await client.callTool({ name: "pe_query", arguments: { kind: "snapshot" } });
    const defaultQJson = JSON.parse((defaultQ.content as Array<{ text: string }>)[0].text);
    assert.equal(defaultQJson.data.serverLabel, "B");
    assert.equal(defaultQJson.meta.session.port, mockB.port);

    // 6. pe_status(action="select_session") switches default across subsequent calls
    const selRes = await client.callTool({
      name: "pe_status",
      arguments: { action: "select_session", session: "Anchorage" },
    });
    assert.notEqual(selRes.isError, true);
    const selJson = JSON.parse((selRes.content as Array<{ text: string }>)[0].text);
    assert.equal(selJson.ok, true);
    assert.equal(selJson.mode, "pinned");
    assert.equal(selJson.selected.port, mockA.port);
    assert.equal(selJson.activeSession.port, mockA.port);
    assert.equal(selJson.activeSession.pinned, true);
    assert.equal(selJson.sessions.length, 2);

    const afterSelQ = await client.callTool({ name: "pe_query", arguments: { kind: "snapshot" } });
    const afterSelJson = JSON.parse((afterSelQ.content as Array<{ text: string }>)[0].text);
    assert.equal(afterSelJson.data.serverLabel, "A");
    assert.equal(afterSelJson.meta.session.port, mockA.port);

    // Reset back to auto-latest with "auto"
    const resetRes = await client.callTool({
      name: "pe_status",
      arguments: { action: "select_session", session: "auto" },
    });
    const resetJson = JSON.parse((resetRes.content as Array<{ text: string }>)[0].text);
    assert.equal(resetJson.mode, "auto");
    assert.equal(resetJson.cleared, true);
    assert.equal(resetJson.activeSession.port, mockB.port);

    const afterResetQ = await client.callTool({ name: "pe_query", arguments: { kind: "snapshot" } });
    assert.equal(JSON.parse((afterResetQ.content as Array<{ text: string }>)[0].text).data.serverLabel, "B");

    // 7. AMBIGUOUS_SESSION error lists all matching candidates
    const ambRes = await client.callTool({
      name: "pe_query",
      arguments: { kind: "snapshot", session: "PmxEditor" },
    });
    assert.equal(ambRes.isError, true);
    const ambJson = JSON.parse((ambRes.content as Array<{ text: string }>)[0].text);
    assert.equal(ambJson.error.code, "AMBIGUOUS_SESSION");
    assert.equal(ambJson.error.details.candidates.length, 2);
    assert.ok(ambJson.error.message.includes(String(mockA.port)));
    assert.ok(ambJson.error.message.includes(String(mockB.port)));

    // 8. SESSION_NOT_FOUND error lists all currently live sessions
    const notFoundRes = await client.callTool({
      name: "pe_query",
      arguments: { kind: "snapshot", session: "DoesNotExist" },
    });
    assert.equal(notFoundRes.isError, true);
    const nfJson = JSON.parse((notFoundRes.content as Array<{ text: string }>)[0].text);
    assert.equal(nfJson.error.code, "SESSION_NOT_FOUND");
    assert.equal(nfJson.error.details.liveSessions.length, 2);
    assert.ok(nfJson.error.message.includes("Anchorage"));
    assert.ok(nfJson.error.message.includes("Kokona"));
  } finally {
    await client.close();
    await server.close();
    await mockA.close();
    await mockB.close();
    helperProc.kill();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Multi-session CLI E2E: pe sessions, pe session use/clear, --session, PMX_AGENT_SESSION", async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-multi-cli-"));
  const helperProc = spawnIdleHelperProcess();
  assert.ok(helperProc.pid && helperProc.pid !== process.pid);

  const pidA = process.pid;
  const pidB = helperProc.pid;

  const mockA = await startNamedMockBridge({
    label: "A",
    pid: pidA,
    token: "cli-token-A",
    currentFile: "C:\\work\\Anchorage_v1.pmx",
    modelName: "Anchorage",
    windowTitle: "PmxEditor - Anchorage_v1.pmx",
  });
  const mockB = await startNamedMockBridge({
    label: "B",
    pid: pidB,
    token: "cli-token-B",
    currentFile: "C:\\work\\Kokona_v2.pmx",
    modelName: "Kokona",
    windowTitle: "PmxEditor - Kokona_v2.pmx",
  });

  writeInstanceFiles(
    tmpDir,
    [
      { pid: pidA, port: mockA.port, token: mockA.token, startedAt: "2026-12-15T11:00:00Z" },
      { pid: pidB, port: mockB.port, token: mockB.token, startedAt: "2026-12-15T11:05:00Z" },
    ],
    1
  );

  const prevDiscDir = process.env.PMX_AGENT_DISCOVERY_DIR;
  const prevEnvSession = process.env.PMX_AGENT_SESSION;
  process.env.PMX_AGENT_DISCOVERY_DIR = tmpDir;
  delete process.env.PMX_AGENT_SESSION;

  const run = async (args: string[]) => {
    const stdout: string[] = [];
    const stderr: string[] = [];
    const code = await runCli(args, {
      stdout: (s) => stdout.push(s),
      stderr: (s) => stderr.push(s),
    });
    return { code, stdout: stdout.join("\n"), stderr: stderr.join("\n") };
  };

  try {
    // pe sessions (json + table) & alias pe session list
    const listJsonRes = await run(["sessions", "--format", "json"]);
    assert.equal(listJsonRes.code, 0, listJsonRes.stderr);
    const listData = JSON.parse(listJsonRes.stdout);
    assert.equal(listData.count, 2);
    assert.equal(listData.activeSession.port, mockB.port);

    const listTableRes = await run(["sessions", "--format", "table"]);
    assert.equal(listTableRes.code, 0, listTableRes.stderr);
    assert.ok(listTableRes.stdout.includes("Anchorage"));
    assert.ok(listTableRes.stdout.includes("Kokona"));

    const aliasRes = await run(["session", "list"]);
    assert.equal(aliasRes.code, 0, aliasRes.stderr);
    assert.equal(JSON.parse(aliasRes.stdout).count, 2);

    // --session works with query, view, plugin, batch, domain action, and status
    const qA = await run(["query", "snapshot", "--session", String(mockA.port)]);
    assert.equal(qA.code, 0, qA.stderr);
    assert.equal(JSON.parse(qA.stdout).data.serverLabel, "A");
    assert.equal(JSON.parse(qA.stdout).meta.session.port, mockA.port);

    const boneA = await run(["bone", "list", "--session", "Anchorage"]);
    assert.equal(boneA.code, 0, boneA.stderr);
    assert.equal(JSON.parse(boneA.stdout).data.items[0].name, "Root_A");

    const viewA = await run(["view", "capture", "--preset", "front", "--session", `pid:${pidA}`]);
    assert.equal(viewA.code, 0, viewA.stderr);
    assert.equal(JSON.parse(viewA.stdout).data.serverLabel, "A");

    const plugA = await run(["plugin", "list", "--session", "Anchorage"]);
    assert.equal(plugA.code, 0, plugA.stderr);
    assert.equal(JSON.parse(plugA.stdout).data.items[0].cleanMenuText, "Plugin_A");

    const batchA = await run([
      "batch",
      "--json",
      JSON.stringify([{ operation: "bone.create", params: { name: "B1" } }]),
      "--session",
      "Anchorage",
    ]);
    assert.equal(batchA.code, 0, batchA.stderr);
    assert.equal(JSON.parse(batchA.stdout).data.serverLabel, "A");

    // pe session use <name> persists active_session.json
    const useA = await run(["session", "use", "Anchorage"]);
    assert.equal(useA.code, 0, useA.stderr);
    assert.equal(JSON.parse(useA.stdout).activeSession.port, mockA.port);
    assert.ok(fs.existsSync(getActiveSessionFilePath(tmpDir)));

    // Subsequent default CLI commands hit A without --session
    const defaultStatus = await run(["status"]);
    assert.equal(defaultStatus.code, 0, defaultStatus.stderr);
    const defaultStatusJson = JSON.parse(defaultStatus.stdout);
    assert.equal(defaultStatusJson.bridge.port, mockA.port);
    assert.equal(defaultStatusJson.activeSession.pinned, true);
    assert.equal(defaultStatusJson.sessions.length, 2);

    const defaultQuery = await run(["query", "snapshot"]);
    assert.equal(defaultQuery.code, 0, defaultQuery.stderr);
    assert.equal(JSON.parse(defaultQuery.stdout).data.serverLabel, "A");

    // pe session clear removes active_session.json and reverts to auto-latest (B)
    const clearRes = await run(["session", "clear"]);
    assert.equal(clearRes.code, 0, clearRes.stderr);
    assert.equal(JSON.parse(clearRes.stdout).cleared, true);
    assert.equal(fs.existsSync(getActiveSessionFilePath(tmpDir)), false);

    const revertedQuery = await run(["query", "snapshot"]);
    assert.equal(revertedQuery.code, 0, revertedQuery.stderr);
    assert.equal(JSON.parse(revertedQuery.stdout).data.serverLabel, "B");

    // PMX_AGENT_SESSION env var overrides default
    process.env.PMX_AGENT_SESSION = "Anchorage";
    const envQuery = await run(["query", "snapshot"]);
    assert.equal(envQuery.code, 0, envQuery.stderr);
    assert.equal(JSON.parse(envQuery.stdout).data.serverLabel, "A");
    delete process.env.PMX_AGENT_SESSION;

    // CLI error handling: AMBIGUOUS_SESSION & SESSION_NOT_FOUND
    const amb = await run(["query", "snapshot", "--session", ".pmx"]);
    assert.equal(amb.code, 1);
    assert.equal(JSON.parse(amb.stderr).error.code, "AMBIGUOUS_SESSION");

    const nf = await run(["session", "use", "NoSuchModel"]);
    assert.equal(nf.code, 1);
    assert.equal(JSON.parse(nf.stderr).error.code, "SESSION_NOT_FOUND");
  } finally {
    if (prevDiscDir === undefined) delete process.env.PMX_AGENT_DISCOVERY_DIR;
    else process.env.PMX_AGENT_DISCOVERY_DIR = prevDiscDir;
    if (prevEnvSession === undefined) delete process.env.PMX_AGENT_SESSION;
    else process.env.PMX_AGENT_SESSION = prevEnvSession;

    await mockA.close();
    await mockB.close();
    helperProc.kill();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Multi-session discovery keeps busy/slow-health live PE listed as status='busy' without blocking healthy PE", async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-multi-busy-"));
  const helperProc = spawnIdleHelperProcess();
  assert.ok(helperProc.pid && helperProc.pid !== process.pid);

  const mockReady = await startNamedMockBridge({
    label: "Ready",
    pid: process.pid,
    token: "t1",
    currentFile: "C:\\models\\Ready.pmx",
    modelName: "ReadyModel",
    windowTitle: "PmxEditor - Ready.pmx",
  });
  // Simulates a PE whose /health stalls past the short probe timeout (e.g. heavy load / modal block)
  const mockStalled = await startNamedMockBridge({
    label: "Stalled",
    pid: helperProc.pid,
    token: "t2",
    currentFile: null,
    modelName: null,
    windowTitle: null,
    busy: true,
    stallHealthMs: 3000,
  });

  writeInstanceFiles(
    tmpDir,
    [
      { pid: process.pid, port: mockReady.port, token: mockReady.token, startedAt: "2026-12-15T12:00:00Z" },
      { pid: helperProc.pid, port: mockStalled.port, token: mockStalled.token, startedAt: "2026-12-15T12:01:00Z" },
    ],
    0
  );

  try {
    const res = await discoverLiveSessions(tmpDir, { probeTimeoutMs: 250 });
    assert.equal(res.count, 2);

    const ready = res.sessions.find((s) => s.port === mockReady.port)!;
    const stalled = res.sessions.find((s) => s.port === mockStalled.port)!;

    assert.equal(ready.status, "ready");
    assert.equal(ready.uiBusy, false);
    assert.equal(ready.uiResponsive, true);
    assert.equal(ready.modelName, "ReadyModel");

    assert.equal(stalled.status, "busy");
    assert.equal(stalled.uiBusy, true);
    assert.equal(stalled.uiResponsive, false);
    assert.strictEqual(stalled.currentFile, null);
    assert.strictEqual(stalled.modelName, null);
    assert.strictEqual(stalled.windowTitle, null);
  } finally {
    await mockReady.close();
    await mockStalled.close();
    helperProc.kill();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("CLI subprocess exits cleanly (code 0, no UV_HANDLE_CLOSING assertion) across multi-session commands on Windows Node 24", async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-multi-subproc-"));
  const helperProc = spawnIdleHelperProcess();
  assert.ok(helperProc.pid && helperProc.pid !== process.pid);

  const mockA = await startNamedMockBridge({
    label: "A",
    pid: process.pid,
    token: "sub-token-A",
    currentFile: "C:\\work\\Kokona_1.0.pmx",
    modelName: "Kokona",
    windowTitle: "PmxEditor - Kokona_1.0.pmx",
  });
  const mockB = await startNamedMockBridge({
    label: "B",
    pid: helperProc.pid,
    token: "sub-token-B",
    currentFile: "C:\\work\\Anchorage.pmx",
    modelName: "Anchorage",
    windowTitle: "PmxEditor - Anchorage.pmx",
  });

  writeInstanceFiles(
    tmpDir,
    [
      { pid: process.pid, port: mockA.port, token: mockA.token, startedAt: "2026-12-15T13:00:00Z" },
      { pid: helperProc.pid, port: mockB.port, token: mockB.token, startedAt: "2026-12-15T13:05:00Z" },
    ],
    1
  );

  // Locate compiled dist/cli.js relative to project root
  const thisDir = path.dirname(fileURLToPath(import.meta.url));
  const cliJs = path.resolve(thisDir, "..", "..", "dist", "cli.js");
  assert.ok(fs.existsSync(cliJs), `Expected compiled CLI at ${cliJs}`);

  const execSubproc = (args: string[]) =>
    new Promise<{ code: number | null; signal: NodeJS.Signals | null; stdout: string; stderr: string }>(
      (resolve, reject) => {
        const child = spawn(process.execPath, [cliJs, ...args], {
          env: { ...process.env, PMX_AGENT_DISCOVERY_DIR: tmpDir },
          windowsHide: true,
        });
        let stdout = "";
        let stderr = "";
        child.stdout.on("data", (d) => (stdout += d.toString("utf8")));
        child.stderr.on("data", (d) => (stderr += d.toString("utf8")));
        child.on("error", reject);
        child.on("close", (code, signal) => resolve({ code, signal, stdout, stderr }));
      }
    );

  try {
    const cmds: string[][] = [
      ["sessions", "--format", "table"],
      ["sessions", "--format", "json"],
      ["session", "use", "Kokona"],
      ["query", "snapshot", "--session", String(mockA.port)],
      ["file", "new", "--force", "true", "--session", String(mockA.port)],
      ["session", "clear"],
    ];

    for (const args of cmds) {
      const res = await execSubproc(args);
      assert.equal(
        res.code,
        0,
        `CLI subprocess [${args.join(" ")}] exited with code=${res.code} signal=${res.signal} stderr=${res.stderr}`
      );
      assert.equal(res.signal, null);
      assert.ok(
        !res.stderr.includes("UV_HANDLE_CLOSING") && !res.stderr.includes("Assertion failed"),
        `Unexpected libuv assertion on stderr: ${res.stderr}`
      );
    }
  } finally {
    await mockA.close();
    await mockB.close();
    helperProc.kill();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
