import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import { BridgeClient, discoverBridge, BridgeError } from "../src/bridge/client.js";
import { createPmxMcpServer } from "../src/mcp/server.js";
import { runCli } from "../src/cli.js";
import { buildSyntheticPmx21 } from "./helpers/pmxBuilder.js";

// Valid 1x1 PNG pixel (base64)
const TINY_PNG_BASE64 =
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==";

interface MockBridgeHandle {
  url: string;
  port: number;
  token: string;
  calls: Array<{ method: string; path: string; body?: unknown }>;
  setBusy: (busy: boolean) => void;
  close: () => Promise<void>;
}

async function startMockBridge(): Promise<MockBridgeHandle> {
  const token = "test-secret-token-1234";
  const calls: Array<{ method: string; path: string; body?: unknown }> = [];
  let isBusy = false;

  const server = http.createServer((req, res) => {
    const chunks: Buffer[] = [];
    req.on("data", (c) => chunks.push(c));
    req.on("end", () => {
      const raw = Buffer.concat(chunks).toString("utf8");
      const body = raw ? JSON.parse(raw) : undefined;
      calls.push({ method: req.method || "GET", path: req.url || "/", body });

      res.setHeader("Content-Type", "application/json");

      if (req.method === "GET" && req.url === "/health") {
        if (isBusy) {
          res.end(
            JSON.stringify({
              ok: true,
              bridgeVersion: "1.0.0",
              peVersion: "0.2.5.4",
              arch: "x64",
              pid: process.pid,
              port: (server.address() as { port: number }).port,
              currentFile: null,
              filePath: null,
              dirty: null,
              uiResponsive: false,
              uiBusy: true,
              uptimeMs: 1234,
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
            pid: process.pid,
            port: (server.address() as { port: number }).port,
            currentFile: "C:\\models\\live.pmx",
            filePath: "C:\\models\\live.pmx",
            dirty: false,
            uiResponsive: true,
            uiBusy: false,
            uptimeMs: 1234,
            handlersCount: 19,
          })
        );
        return;
      }

      if (req.headers["x-pmx-token"] !== token) {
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
                originalWidth: 800,
                originalHeight: 600,
                base64: TINY_PNG_BASE64,
                preset: rpc.params?.preset ?? "current",
              },
              meta: { op: rpc.op, durationMs: 8.5, synced: false },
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
                filePath: "C:\\models\\live.pmx",
                counts: { vertices: 100, faces: 50, materials: 2, bones: 10 },
              },
              meta: { op: rpc.op, durationMs: 2.1, synced: false },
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
                total: 3,
                offset: 0,
                limit: 50,
                hasMore: false,
                nextOffset: null,
                items: [
                  { index: 0, name: "全ての親", position: [0, 0, 0] },
                  { index: 1, name: "センター", position: [0, 8, 0] },
                  { index: 2, name: "頭", position: [0, 15, 0] },
                ],
              },
              meta: { op: rpc.op, durationMs: 1.0, synced: false },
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
                items: [{ id: "pe:0", kind: "pe", menuText: "UV Editor", cleanMenuText: "UV Editor" }],
              },
              meta: { op: rpc.op, durationMs: 1.5 },
            })
          );
          return;
        }
        if (rpc.op === "plugin.gui_list") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                installedGuiCount: 2,
                openWindowCount: 1,
                enabledAdapters: [
                  { adapterId: "surface_editor", pluginId: "pe:25", isOpen: true, dedicatedOp: "plugin.surface_control" },
                  { adapterId: "uv_editor", pluginId: "pe:20", isOpen: false },
                ],
                items: [
                  { id: "pe:25", adapterId: "surface_editor", isOpen: true },
                  { id: "pe:20", adapterId: "uv_editor", isOpen: false },
                ],
              },
              meta: { op: rpc.op, durationMs: 1.8 },
            })
          );
          return;
        }
        if (rpc.op === "plugin.surface_control") {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                adapterId: "surface_editor",
                alreadyOpen: false,
                executedSteps: ["mode=pmx (radioPMXModel)", "click btnSelVertices", "splitH=6 (nudSplitH)", "splitC=8 (nudSplitC)"],
                state: {
                  mode: rpc.params?.mode ?? "pmx",
                  splitH: rpc.params?.splitH ?? 6,
                  splitC: rpc.params?.splitC ?? 8,
                  selectedVertexCount: 128,
                },
                verified: true,
                mismatches: [],
              },
              meta: { op: rpc.op, durationMs: 6.4 },
            })
          );
          return;
        }
        if (rpc.op === "plugin.ui_interact" && rpc.params?.captureAfter) {
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: true,
              data: {
                ok: true,
                completedCount: 1,
                totalCount: 1,
                mimeType: "image/png",
                width: 1,
                height: 1,
                base64: TINY_PNG_BASE64,
              },
              meta: { op: rpc.op, durationMs: 5.0 },
            })
          );
          return;
        }
        if (rpc.op === "model.undo") {
          res.statusCode = 400;
          res.end(
            JSON.stringify({
              id: rpc.id,
              ok: false,
              error: { code: "UNDO_EMPTY", message: "Nothing to undo" },
            })
          );
          return;
        }

        res.end(
          JSON.stringify({
            id: rpc.id,
            ok: true,
            data: { echoedOp: rpc.op, params: rpc.params },
            meta: { op: rpc.op, durationMs: 1.2 },
          })
        );
        return;
      }

      if (req.method === "POST" && req.url === "/batch") {
        const batch = body as { id: string; atomicUndo: boolean; steps: Array<{ op: string; params: Record<string, unknown>; as?: string }> };
        const hasCaptureStep = batch.steps.some((s) => s.op === "view.capture" || s.op === "view.capture_multiview");
        if (hasCaptureStep) {
          // Simulate realistic large valid base64 images (~28KB each) in bridge `steps` envelope
          const bigImg1 = Buffer.concat([Buffer.from(TINY_PNG_BASE64, "base64"), Buffer.alloc(21000, 1)]).toString("base64");
          const bigImg2 = Buffer.concat([Buffer.from(TINY_PNG_BASE64, "base64"), Buffer.alloc(21000, 2)]).toString("base64");
          const bigImg3 = Buffer.concat([Buffer.from(TINY_PNG_BASE64, "base64"), Buffer.alloc(21000, 3)]).toString("base64");
          const imgs = [bigImg1, bigImg2, bigImg3];
          res.end(
            JSON.stringify({
              id: batch.id,
              ok: true,
              data: {
                completedCount: batch.steps.length,
                totalCount: batch.steps.length,
                atomicUndo: batch.atomicUndo,
                synced: false,
                steps: batch.steps.map((s, idx) => {
                  if (s.op === "view.capture" || s.op === "view.capture_multiview") {
                    return {
                      index: idx,
                      op: s.op,
                      ok: true,
                      durationMs: 10.2,
                      ...(s.as ? { as: s.as } : {}),
                      data: {
                        mimeType: s.params?.format === "jpeg" ? "image/jpeg" : "image/png",
                        width: 512,
                        height: 512,
                        preset: s.params?.preset ?? "multiview",
                        base64: imgs[idx % imgs.length],
                      },
                    };
                  }
                  return { index: idx, op: s.op, ok: true, durationMs: 1.5, data: { index: idx + 10 } };
                }),
              },
              meta: { op: "batch", durationMs: 32.0, synced: false, truncated: false },
            })
          );
          return;
        }
        res.end(
          JSON.stringify({
            id: batch.id,
            ok: true,
            data: {
              atomicUndo: batch.atomicUndo,
              completedSteps: batch.steps.length,
              results: batch.steps.map((s, idx) => ({ step: idx, op: s.op, as: s.as, data: { index: idx + 10 } })),
            },
            meta: { op: "batch", durationMs: 4.5, synced: true },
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
    url: `http://127.0.0.1:${port}`,
    port,
    token,
    calls,
    setBusy: (busy: boolean) => {
      isBusy = busy;
    },
    close: () => new Promise<void>((resolve, reject) => server.close((err) => (err ? reject(err) : resolve()))),
  };
}

test("bridge discovery reads instance.json and rejects stale PIDs with exitCode 3", () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-disc-"));
  try {
    // Live PID (current process)
    fs.writeFileSync(
      path.join(tmpDir, "instance.json"),
      JSON.stringify({ pid: process.pid, port: 19842, token: "abc123" })
    );
    const live = discoverBridge({ discoveryDir: tmpDir });
    assert.equal(live.baseUrl, "http://127.0.0.1:19842");
    assert.equal(live.token, "abc123");

    // Stale PID (guaranteed non-existent very high PID)
    fs.writeFileSync(
      path.join(tmpDir, "instance.json"),
      JSON.stringify({ pid: 999999, port: 19842, token: "abc123" })
    );
    assert.throws(
      () => discoverBridge({ discoveryDir: tmpDir }),
      (err: unknown) => err instanceof BridgeError && err.code === "BRIDGE_UNREACHABLE" && err.exitCode === 3
    );
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("MCP E2E: 8 compact tools (< 5 KB) with explicit annotations, live mock bridge, native image blocks, offline query, and batch", async () => {
  const mock = await startMockBridge();
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-mcp-e2e-"));
  const pmxPath = path.join(tmpDir, "sample.pmx");
  fs.writeFileSync(pmxPath, buildSyntheticPmx21());

  const bridge = new BridgeClient({ url: mock.url, token: mock.token });
  const server = createPmxMcpServer({ bridgeClient: bridge });
  const client = new Client({ name: "test-client", version: "1.0.0" });
  const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();

  await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);

  try {
    // 1. Verify tools/list has EXACTLY 8 tools, explicit boolean annotations, and compact JSON schema footprint
    const listRes = await client.listTools();
    assert.equal(listRes.tools.length, 8);
    const names = listRes.tools.map((t) => t.name);
    assert.deepEqual(names, [
      "pe_status",
      "pe_catalog",
      "pe_help",
      "pe_query",
      "pe_view",
      "pe_call",
      "pe_batch",
      "pe_plugin",
    ]);

    const expectedAnnotations: Record<
      string,
      { readOnlyHint: boolean; destructiveHint: boolean; idempotentHint: boolean; openWorldHint: boolean }
    > = {
      pe_status: { readOnlyHint: false, destructiveHint: false, idempotentHint: true, openWorldHint: false },
      pe_catalog: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
      pe_help: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
      pe_query: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
      pe_view: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
      pe_call: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: false },
      pe_batch: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: false },
      pe_plugin: { readOnlyHint: false, destructiveHint: true, idempotentHint: false, openWorldHint: true },
    };

    for (const tool of listRes.tools) {
      assert.ok(tool.annotations, `Expected explicit annotations on tool '${tool.name}'`);
      assert.equal(typeof tool.annotations.readOnlyHint, "boolean", `${tool.name}.annotations.readOnlyHint must be boolean`);
      assert.equal(typeof tool.annotations.destructiveHint, "boolean", `${tool.name}.annotations.destructiveHint must be boolean`);
      assert.equal(typeof tool.annotations.idempotentHint, "boolean", `${tool.name}.annotations.idempotentHint must be boolean`);
      assert.equal(typeof tool.annotations.openWorldHint, "boolean", `${tool.name}.annotations.openWorldHint must be boolean`);
      assert.deepEqual(tool.annotations, expectedAnnotations[tool.name], `Annotations mismatch on '${tool.name}'`);
    }

    const schemaBytes = Buffer.byteLength(JSON.stringify(listRes.tools), "utf8");
    assert.ok(schemaBytes < 5000, `Expected tools/list schema < 5000 bytes, got ${schemaBytes} bytes`);

    // 2. pe_status (including bridge/client version consistency check)
    const statusRes = await client.callTool({ name: "pe_status", arguments: { includeSnapshot: true } });
    const statusJson = JSON.parse((statusRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(statusJson.ok, true);
    assert.equal(statusJson.bridge.peVersion, "0.2.5.4");
    assert.equal(statusJson.snapshot.source, "live");
    assert.equal(statusJson.versionCheck.clientVersion, "1.1.0");
    assert.equal(statusJson.versionCheck.bridgeVersion, "1.0.0");
    assert.equal(statusJson.versionCheck.status, "bridge_outdated");
    assert.equal(statusJson.versionCheck.compatible, false);
    assert.ok(typeof statusJson.versionCheck.warning === "string" && statusJson.versionCheck.warning.length > 0);

    // 3. pe_catalog & pe_help
    const catRes = await client.callTool({ name: "pe_catalog", arguments: {} });
    const catJson = JSON.parse((catRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(catJson.domainCount, 19);
    assert.ok(catJson.operationCount >= 175);

    const helpRes = await client.callTool({ name: "pe_help", arguments: { operations: ["bone.create", "view.capture"] } });
    const helpJson = JSON.parse((helpRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(helpJson.operations.length, 2);

    // 4. pe_query (live + offline filePath)
    const qLive = await client.callTool({ name: "pe_query", arguments: { kind: "snapshot" } });
    const qLiveJson = JSON.parse((qLive.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(qLiveJson.data.source, "live");

    const qOffline = await client.callTool({
      name: "pe_query",
      arguments: { kind: "bone_tree", filters: { format: "outline" }, filePath: pmxPath },
    });
    const qOffJson = JSON.parse((qOffline.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(qOffJson.meta.source, "file");
    assert.ok(String(qOffJson.data.outline).includes("全ての親"));

    // 5. pe_view returns compact metadata + native MCP image block (and strips base64 from JSON text)
    const viewRes = await client.callTool({ name: "pe_view", arguments: { preset: "front", maxWidth: 512 } });
    const viewContent = viewRes.content as Array<{ type: string; text?: string; data?: string; mimeType?: string }>;
    assert.equal(viewContent.length, 2);
    assert.equal(viewContent[0].type, "text");
    const viewMeta = JSON.parse(viewContent[0].text!);
    assert.equal("base64" in viewMeta.data, false);
    assert.equal(viewMeta.data.preset, "front");
    assert.equal(viewContent[1].type, "image");
    assert.equal(viewContent[1].mimeType, "image/png");
    assert.equal(viewContent[1].data, TINY_PNG_BASE64);

    // 6. pe_call with folding & validation
    const callRes = await client.callTool({
      name: "pe_call",
      arguments: { operation: "bone.list", fold: { fields: ["index", "name"] } },
    });
    const callJson = JSON.parse((callRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.deepEqual(callJson.data.items[0], { index: 0, name: "全ての親" });

    const badCall = await client.callTool({ name: "pe_call", arguments: { operation: "bone.create", params: {} } });
    assert.equal(badCall.isError, true);

    // 7. pe_batch with $alias.field / ${alias.field} refs, when/continueOnError/syncNow orchestration, + captureAfter image block
    const batchRes = await client.callTool({
      name: "pe_batch",
      arguments: {
        atomicUndo: true,
        steps: [
          { operation: "bone.create", params: { name: "AccRoot", position: [0, 10, 0] }, as: "root", syncNow: true },
          { operation: "body.create", params: { name: "AccBody_${root.index}", bone: "$root.index" }, as: "body" },
          {
            operation: "plugin.surface_control",
            params: { mode: "pmx", readSelection: true, splitH: 6, splitC: 8 },
            as: "surf",
            when: { ref: "$root.index", truthy: true },
          },
          { operation: "meta.wait", params: { ms: 50 }, continueOnError: true },
        ],
        captureAfter: { preset: "iso_fr" },
      },
    });
    assert.notEqual(batchRes.isError, true);
    const batchContent = batchRes.content as Array<{ type: string; text?: string; data?: string; mimeType?: string }>;
    assert.equal(batchContent.length, 2);
    assert.equal(batchContent[1].type, "image");
    assert.equal(batchContent[1].data, TINY_PNG_BASE64);
    const lastBatchCall = mock.calls.filter((c) => c.path === "/batch").pop();
    const sentSteps = (lastBatchCall?.body as { steps: Array<Record<string, unknown>> }).steps;
    assert.equal(sentSteps.length, 4);
    assert.equal(sentSteps[0].syncNow, true);
    assert.deepEqual(sentSteps[2].when, { ref: "$root.index", truthy: true });
    assert.equal(sentSteps[3].continueOnError, true);

    // 8. pe_plugin (list, gui_list, surface_control, controls, set_value, preset_save/load, ui_interact image)
    const plugRes = await client.callTool({ name: "pe_plugin", arguments: { action: "list" } });
    const plugJson = JSON.parse((plugRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(plugJson.data.total, 1);

    const guiRes = await client.callTool({ name: "pe_plugin", arguments: { action: "gui_list" } });
    const guiJson = JSON.parse((guiRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(guiJson.data.installedGuiCount, 2);
    assert.equal(guiJson.data.enabledAdapters[0].adapterId, "surface_editor");

    const surfRes = await client.callTool({
      name: "pe_plugin",
      arguments: {
        action: "surface_control",
        params: { mode: "pmx", readSelection: true, splitH: 6, splitC: 8 },
      },
    });
    assert.notEqual(surfRes.isError, true);
    const surfJson = JSON.parse((surfRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(surfJson.data.verified, true);
    assert.equal(surfJson.data.state.mode, "pmx");
    assert.equal(surfJson.data.state.splitH, 6);
    assert.equal(surfJson.data.state.splitC, 8);
    assert.equal(surfJson.data.state.selectedVertexCount, 128);

    const setRes = await client.callTool({
      name: "pe_plugin",
      arguments: { action: "set_value", window: "surface_editor", control: "nudSplitH", value: 10 },
    });
    assert.notEqual(setRes.isError, true);
    const setJson = JSON.parse((setRes.content as Array<{ type: string; text: string }>)[0].text);
    assert.equal(setJson.data.echoedOp, "plugin.set_value");
    assert.equal(setJson.data.params.control, "nudSplitH");
    assert.equal(setJson.data.params.value, 10);

    const presetSaveRes = await client.callTool({
      name: "pe_plugin",
      arguments: { action: "preset_save", window: "surface_editor", name: "skirt_v1", part: "skirt" },
    });
    assert.notEqual(presetSaveRes.isError, true);
    assert.equal(JSON.parse((presetSaveRes.content as Array<{ type: string; text: string }>)[0].text).data.echoedOp, "plugin.preset_save");

    const presetLoadRes = await client.callTool({
      name: "pe_plugin",
      arguments: { action: "preset_load", window: "surface_editor", part: "skirt" },
    });
    assert.notEqual(presetLoadRes.isError, true);
    assert.equal(JSON.parse((presetLoadRes.content as Array<{ type: string; text: string }>)[0].text).data.echoedOp, "plugin.preset_load");

    const interactRes = await client.callTool({
      name: "pe_plugin",
      arguments: {
        action: "ui_interact",
        window: "surface_editor",
        steps: [{ action: "set", control: "nudSplitH", value: 8 }],
        params: { captureAfter: true },
      },
    });
    const interactBlocks = interactRes.content as Array<{ type: string; text?: string; data?: string; mimeType?: string }>;
    assert.equal(interactBlocks.length, 2);
    assert.equal(interactBlocks[1].type, "image");
    assert.equal(interactBlocks[1].data, TINY_PNG_BASE64);
  } finally {
    await client.close();
    await server.close();
    await mock.close();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("CLI invocations and exit codes (0, 1, 2, 3)", async () => {
  const mock = await startMockBridge();
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "pmx-cli-e2e-"));
  const pmxPath = path.join(tmpDir, "sample.pmx");
  const outPng = path.join(tmpDir, "shot.png");
  fs.writeFileSync(pmxPath, buildSyntheticPmx21());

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
    // pe catalog
    const cat = await run(["catalog"]);
    assert.equal(cat.code, 0);
    assert.equal(JSON.parse(cat.stdout).domainCount, 19);

    // pe help bone.create
    const help = await run(["help", "bone.create"]);
    assert.equal(help.code, 0);
    assert.equal(JSON.parse(help.stdout).operations[0].operation, "bone.create");

    // pe query snapshot --file <path>
    const offline = await run(["query", "snapshot", "--file", pmxPath]);
    assert.equal(offline.code, 0);
    assert.equal(JSON.parse(offline.stdout).data.counts.bones, 5);

    // pe status --url ... --token ...
    const status = await run(["status", "--url", mock.url, "--token", mock.token]);
    assert.equal(status.code, 0);
    assert.equal(JSON.parse(status.stdout).bridge.peVersion, "0.2.5.4");

    // pe view capture --out shot.png
    const view = await run(["view", "capture", "--preset", "front", "--out", outPng, "--url", mock.url, "--token", mock.token]);
    assert.equal(view.code, 0);
    assert.ok(fs.existsSync(outPng));
    assert.equal(fs.readFileSync(outPng).toString("base64"), TINY_PNG_BASE64);

    // pe plugin list + surface_control + set_value
    const plug = await run(["plugin", "list", "--url", mock.url, "--token", mock.token]);
    assert.equal(plug.code, 0);
    assert.equal(JSON.parse(plug.stdout).data.total, 1);

    const cliSurf = await run([
      "plugin", "surface_control", "--mode", "pmx", "--read-selection", "true", "--split-h", "6", "--split-c", "8",
      "--url", mock.url, "--token", mock.token,
    ]);
    assert.equal(cliSurf.code, 0, cliSurf.stderr);
    assert.equal(JSON.parse(cliSurf.stdout).data.verified, true);

    const cliSet = await run([
      "plugin", "set_value", "surface_editor", "nudSplitH", "12",
      "--url", mock.url, "--token", mock.token,
    ]);
    assert.equal(cliSet.code, 0, cliSet.stderr);
    assert.equal(JSON.parse(cliSet.stdout).data.params.value, 12);

    // pe batch --json [...]
    const batch = await run([
      "batch",
      "--json",
      JSON.stringify([{ operation: "bone.create", params: { name: "B1" } }]),
      "--url",
      mock.url,
      "--token",
      mock.token,
    ]);
    assert.equal(batch.code, 0);
    assert.equal(JSON.parse(batch.stdout).data.completedSteps, 1);

    // pe bone list --fields index,name
    const bones = await run(["bone", "list", "--fields", "index,name", "--url", mock.url, "--token", mock.token]);
    assert.equal(bones.code, 0);
    assert.deepEqual(JSON.parse(bones.stdout).data.items[0], { index: 0, name: "全ての親" });

    // Exit code 1: RPC error from bridge
    const rpcErr = await run(["model", "undo", "--url", mock.url, "--token", mock.token]);
    assert.equal(rpcErr.code, 1);
    assert.equal(JSON.parse(rpcErr.stderr).error.code, "UNDO_EMPTY");

    // Exit code 2: CLI usage / validation error
    const usageErr = await run(["bone", "create", "--url", mock.url, "--token", mock.token]);
    assert.equal(usageErr.code, 2);

    // Exit code 3: bridge unreachable
    const unreachable = await run(["status", "--url", "http://127.0.0.1:1", "--timeout", "1000"]);
    assert.equal(unreachable.code, 3);
  } finally {
    await mock.close();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("pe_batch with 3 screenshot steps preserves all 3 steps, returns 3 native MCP image blocks, and sets truncated=false", async () => {
  const mock = await startMockBridge();
  const bridge = new BridgeClient({ url: mock.url, token: mock.token });
  const server = createPmxMcpServer({ bridgeClient: bridge });
  const client = new Client({ name: "test-batch-imgs", version: "1.0.0" });
  const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();

  await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);

  try {
    const res = await client.callTool({
      name: "pe_batch",
      arguments: {
        steps: [
          { operation: "view.capture", params: { preset: "front", format: "png" }, as: "shot1" },
          { operation: "view.capture", params: { preset: "side", format: "jpeg" }, as: "shot2" },
          { operation: "view.capture_multiview", params: { angles: ["front", "back"] }, as: "shot3" },
        ],
      },
    });
    // Wait: "side" is not a valid preset enum; use "left"
    assert.equal(res.isError, true);

    const okRes = await client.callTool({
      name: "pe_batch",
      arguments: {
        steps: [
          { operation: "view.capture", params: { preset: "front", format: "png" }, as: "shot1" },
          { operation: "view.capture", params: { preset: "left", format: "jpeg" }, as: "shot2" },
          { operation: "view.capture_multiview", params: { angles: ["front", "back"] }, as: "shot3" },
        ],
      },
    });
    assert.notEqual(okRes.isError, true);

    const blocks = okRes.content as Array<{ type: string; text?: string; data?: string; mimeType?: string }>;
    assert.equal(blocks.length, 4, `Expected 1 text block + 3 image blocks, got ${blocks.length}`);
    assert.equal(blocks[0].type, "text");

    const parsed = JSON.parse(blocks[0].text!) as {
      data: {
        completedCount: number;
        steps: Array<{ index: number; op: string; data: { base64: string; preset: string } }>;
      };
      meta: { truncated: boolean };
    };
    assert.equal(parsed.meta.truncated, false);
    assert.equal(parsed.data.completedCount, 3);
    assert.equal(parsed.data.steps.length, 3);
    assert.equal(parsed.data.steps[0].data.base64, "[image attached as content block #1]");
    assert.equal(parsed.data.steps[1].data.base64, "[image attached as content block #2]");
    assert.equal(parsed.data.steps[2].data.base64, "[image attached as content block #3]");

    assert.equal(blocks[1].type, "image");
    assert.equal(blocks[1].mimeType, "image/png");
    assert.ok(blocks[1].data!.length > 28000);

    assert.equal(blocks[2].type, "image");
    assert.equal(blocks[2].mimeType, "image/jpeg");
    assert.ok(blocks[2].data!.length > 28000);
    assert.notEqual(blocks[2].data, blocks[1].data);

    assert.equal(blocks[3].type, "image");
    assert.equal(blocks[3].mimeType, "image/png");
    assert.ok(blocks[3].data!.length > 28000);
    assert.notEqual(blocks[3].data, blocks[2].data);

    // Also verify CLI `pe batch` preserves all 3 screenshot steps without dumping huge base64
    const stdout: string[] = [];
    const stderr: string[] = [];
    const code = await runCli(
      [
        "batch",
        "--json",
        JSON.stringify([
          { operation: "view.capture", params: { preset: "front" } },
          { operation: "view.capture", params: { preset: "left" } },
          { operation: "view.capture", params: { preset: "back" } },
        ]),
        "--url",
        mock.url,
        "--token",
        mock.token,
      ],
      { stdout: (s) => stdout.push(s), stderr: (s) => stderr.push(s) }
    );
    assert.equal(code, 0, stderr.join("\n"));
    const cliOut = JSON.parse(stdout.join("\n")) as {
      data: { steps: Array<{ data: { base64?: string; base64Length?: number } }> };
    };
    assert.equal(cliOut.data.steps.length, 3);
    for (const s of cliOut.data.steps) {
      assert.equal("base64" in s.data, false);
      assert.ok((s.data.base64Length ?? 0) > 28000);
    }
  } finally {
    await client.close();
    await server.close();
    await mock.close();
  }
});

test("pe_status preserves uiBusy=true and null currentFile/filePath/dirty without coercion", async () => {
  const mock = await startMockBridge();
  mock.setBusy(true);
  const bridge = new BridgeClient({ url: mock.url, token: mock.token });
  const server = createPmxMcpServer({ bridgeClient: bridge });
  const client = new Client({ name: "test-busy-status", version: "1.0.0" });
  const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();

  await Promise.all([server.connect(serverTransport), client.connect(clientTransport)]);

  try {
    const statusRes = await client.callTool({ name: "pe_status", arguments: { includeSnapshot: true } });
    assert.notEqual(statusRes.isError, true);
    const body = JSON.parse((statusRes.content as Array<{ type: string; text: string }>)[0].text) as {
      ok: boolean;
      bridge: {
        uiBusy: boolean;
        uiResponsive: boolean;
        currentFile: string | null;
        filePath: string | null;
        dirty: boolean | null;
      };
      snapshot: unknown;
      snapshotError?: string;
    };
    assert.equal(body.ok, true);
    assert.equal(body.bridge.uiBusy, true);
    assert.equal(body.bridge.uiResponsive, false);
    assert.strictEqual(body.bridge.currentFile, null);
    assert.strictEqual(body.bridge.filePath, null);
    assert.strictEqual(body.bridge.dirty, null);
    assert.strictEqual(body.snapshot, null);
    assert.ok(typeof body.snapshotError === "string" && body.snapshotError.length > 0);

    // Also verify CLI `pe status --snapshot` handles busy bridge gracefully
    const stdout: string[] = [];
    const stderr: string[] = [];
    const code = await runCli(["status", "--snapshot", "--url", mock.url, "--token", mock.token], {
      stdout: (s) => stdout.push(s),
      stderr: (s) => stderr.push(s),
    });
    assert.equal(code, 0, stderr.join("\n"));
    const cliStatus = JSON.parse(stdout.join("\n"));
    assert.equal(cliStatus.bridge.uiBusy, true);
    assert.strictEqual(cliStatus.bridge.currentFile, null);
    assert.strictEqual(cliStatus.bridge.dirty, null);
    assert.strictEqual(cliStatus.snapshot, null);
  } finally {
    await client.close();
    await server.close();
    await mock.close();
  }
});
