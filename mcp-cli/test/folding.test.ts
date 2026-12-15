import test from "node:test";
import assert from "node:assert/strict";
import { foldResponse, paginateArray, projectFields, MAX_LIMIT } from "../src/bridge/folding.js";

test("paginateArray slices accurately and enforces MAX_LIMIT cap", () => {
  const items = Array.from({ length: 600 }, (_, i) => ({ index: i, name: `item_${i}` }));
  const page1 = paginateArray(items, 0, 20);
  assert.equal(page1.total, 600);
  assert.equal(page1.items.length, 20);
  assert.equal(page1.hasMore, true);
  assert.equal(page1.nextOffset, 20);

  const capped = paginateArray(items, 0, 9999);
  assert.equal(capped.limit, MAX_LIMIT);
  assert.equal(capped.items.length, MAX_LIMIT);
  assert.equal(capped.hasMore, true);

  const last = paginateArray(items, 580, 50);
  assert.equal(last.items.length, 20);
  assert.equal(last.hasMore, false);
  assert.equal(last.nextOffset, null);
});

test("projectFields strips unselected keys on arrays, paged objects, and dot paths", () => {
  const paged = {
    total: 2,
    offset: 0,
    limit: 50,
    items: [
      { index: 0, name: "Root", position: [0, 0, 0], extra: { flag: true } },
      { index: 1, name: "Center", position: [0, 8, 0], extra: { flag: false } },
    ],
  };

  const projected = projectFields(paged, ["index", "name", "extra.flag"]) as typeof paged & {
    items: Array<Record<string, unknown>>;
  };
  assert.equal(projected.total, 2);
  assert.deepEqual(projected.items[0], { index: 0, name: "Root", "extra.flag": true });
  assert.equal("position" in projected.items[0], false);
});

test("foldResponse enforces maxChars without breaking JSON and sets truncated + hint", () => {
  const bigItems = Array.from({ length: 200 }, (_, i) => ({
    index: i,
    name: `Bone_${i}_${"X".repeat(80)}`,
    position: [i, i * 0.5, -i],
  }));

  const folded = foldResponse(
    { entity: "bone", total: 200, offset: 0, limit: 200, hasMore: false, nextOffset: null, items: bigItems },
    { op: "query.search" },
    { limit: 200, maxChars: 1200 }
  );

  const serialized = JSON.stringify(folded);
  assert.ok(serialized.length <= 1200, `Expected <= 1200 chars, got ${serialized.length}`);
  assert.doesNotThrow(() => JSON.parse(serialized));
  assert.equal(folded.meta.truncated, true);
  assert.ok(typeof folded.meta.hint === "string" && folded.meta.hint.includes("1200"));

  const dataObj = folded.data as { items: unknown[]; hasMore: boolean; nextOffset: number | null };
  assert.ok(Array.isArray(dataObj.items));
  assert.ok(dataObj.items.length > 0 && dataObj.items.length < 200);
  assert.equal(dataObj.hasMore, true);
  assert.equal(dataObj.nextOffset, dataObj.items.length);
});

test("foldResponse safely truncates huge string payloads within maxChars", () => {
  const folded = foldResponse(
    { outline: "A".repeat(10000), totalBones: 500 },
    { op: "query.bone_tree" },
    { maxChars: 600 }
  );

  const serialized = JSON.stringify(folded);
  assert.ok(serialized.length <= 600, `Expected <= 600 chars, got ${serialized.length}`);
  assert.equal(folded.meta.truncated, true);
});

test("foldResponse never truncates batch steps/results due to base64 image payloads", () => {
  const bigBase64 = "A".repeat(30000);
  const stepsPayload = {
    completedCount: 3,
    totalCount: 3,
    atomicUndo: true,
    steps: [
      { index: 0, op: "view.capture", ok: true, data: { mimeType: "image/png", width: 800, height: 600, base64: bigBase64 } },
      { index: 1, op: "view.capture", ok: true, data: { mimeType: "image/png", width: 800, height: 600, base64: bigBase64 } },
      { index: 2, op: "view.capture_multiview", ok: true, data: { mimeType: "image/png", width: 1024, height: 1024, base64: bigBase64 } },
    ],
  };

  const foldedSteps = foldResponse(stepsPayload, { op: "batch" }, { maxChars: 24000 });
  assert.equal(foldedSteps.meta.truncated, false);
  const dataSteps = foldedSteps.data as { steps: Array<{ data: { base64: string } }> };
  assert.equal(dataSteps.steps.length, 3);
  assert.equal(dataSteps.steps[0].data.base64.length, 30000);
  assert.equal(dataSteps.steps[1].data.base64.length, 30000);
  assert.equal(dataSteps.steps[2].data.base64.length, 30000);

  const resultsPayload = {
    completedSteps: 3,
    results: [
      { step: 0, op: "view.capture", data: { mimeType: "image/png", base64: bigBase64 } },
      { step: 1, op: "view.capture", data: { mimeType: "image/png", base64: bigBase64 } },
      { step: 2, op: "view.capture", data: { mimeType: "image/png", base64: bigBase64 } },
    ],
  };
  const foldedResults = foldResponse(resultsPayload, { op: "batch" }, { maxChars: 24000 });
  assert.equal(foldedResults.meta.truncated, false);
  const dataResults = foldedResults.data as { results: Array<{ data: { base64: string } }> };
  assert.equal(dataResults.results.length, 3);
  assert.equal(dataResults.results[2].data.base64.length, 30000);
});
