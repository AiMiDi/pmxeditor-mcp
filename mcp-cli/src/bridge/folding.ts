export type DetailTier = "compact" | "standard" | "full";

export interface FoldOptions {
  offset?: number;
  limit?: number;
  fields?: string[];
  detail?: DetailTier;
  maxChars?: number;
}

export interface SessionMeta {
  pid: number;
  port: number;
  currentFile: string | null;
}

export interface ResponseMeta {
  op?: string;
  source?: "live" | "file" | "local";
  durationMs?: number;
  synced?: boolean;
  truncated?: boolean;
  hint?: string;
  session?: SessionMeta;
  [key: string]: unknown;
}

export interface FoldedEnvelope<T = unknown> {
  data: T;
  meta: ResponseMeta;
}

export const DEFAULT_LIMIT = 50;
export const MAX_LIMIT = 500;
export const DEFAULT_MAX_CHARS = 24000;
export const MAX_ALLOWED_CHARS = 100000;

export function normalizeFoldOptions(opts?: FoldOptions): Required<Pick<FoldOptions, "offset" | "limit" | "detail" | "maxChars">> & { fields: string[] } {
  const offset = typeof opts?.offset === "number" && Number.isFinite(opts.offset) && opts.offset > 0
    ? Math.floor(opts.offset)
    : 0;
  let limit = typeof opts?.limit === "number" && Number.isFinite(opts.limit) && opts.limit > 0
    ? Math.floor(opts.limit)
    : DEFAULT_LIMIT;
  if (limit > MAX_LIMIT) limit = MAX_LIMIT;

  const detail: DetailTier =
    opts?.detail === "standard" || opts?.detail === "full" ? opts.detail : "compact";

  let maxChars = typeof opts?.maxChars === "number" && Number.isFinite(opts.maxChars) && opts.maxChars > 0
    ? Math.floor(opts.maxChars)
    : DEFAULT_MAX_CHARS;
  if (maxChars > MAX_ALLOWED_CHARS) maxChars = MAX_ALLOWED_CHARS;
  if (maxChars < 256) maxChars = 256;

  const fields = Array.isArray(opts?.fields)
    ? opts.fields.map((f) => String(f).trim()).filter(Boolean)
    : [];

  return { offset, limit, fields, detail, maxChars };
}

function projectRecord(record: Record<string, unknown>, fields: string[]): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const field of fields) {
    if (field in record) {
      out[field] = record[field];
    } else if (field.includes(".")) {
      const parts = field.split(".");
      let cur: unknown = record;
      let found = true;
      for (const p of parts) {
        if (cur !== null && typeof cur === "object" && p in (cur as Record<string, unknown>)) {
          cur = (cur as Record<string, unknown>)[p];
        } else {
          found = false;
          break;
        }
      }
      if (found) out[field] = cur;
    }
  }
  return out;
}

export function projectFields<T>(value: T, fields?: string[]): T {
  if (!fields || fields.length === 0 || value === null || value === undefined) {
    return value;
  }
  if (Array.isArray(value)) {
    return value.map((item) =>
      item !== null && typeof item === "object" && !Array.isArray(item)
        ? projectRecord(item as Record<string, unknown>, fields)
        : item
    ) as unknown as T;
  }
  if (typeof value === "object") {
    const obj = value as Record<string, unknown>;
    if (Array.isArray(obj.items)) {
      return {
        ...obj,
        items: projectFields(obj.items, fields),
      } as unknown as T;
    }
    return projectRecord(obj, fields) as unknown as T;
  }
  return value;
}

export function paginateArray<T>(
  items: T[],
  offset = 0,
  limit = DEFAULT_LIMIT
): {
  total: number;
  offset: number;
  limit: number;
  hasMore: boolean;
  nextOffset: number | null;
  items: T[];
} {
  const safeOffset = Math.max(0, Math.floor(offset));
  const safeLimit = Math.min(MAX_LIMIT, Math.max(1, Math.floor(limit || DEFAULT_LIMIT)));
  const total = items.length;
  const sliced = items.slice(safeOffset, safeOffset + safeLimit);
  const next = safeOffset + sliced.length;
  const hasMore = next < total;
  return {
    total,
    offset: safeOffset,
    limit: safeLimit,
    hasMore,
    nextOffset: hasMore ? next : null,
    items: sliced,
  };
}

function deepClone<T>(value: T): T {
  if (value === null || typeof value !== "object") return value;
  if (Array.isArray(value)) return value.map((v) => deepClone(v)) as unknown as T;
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(value as Record<string, unknown>)) {
    out[k] = deepClone(v);
  }
  return out as T;
}

interface ArrayRef {
  parent: Record<string, unknown>;
  key: string;
  arr: unknown[];
}

function collectArrays(obj: unknown, out: ArrayRef[] = [], depth = 0): ArrayRef[] {
  if (depth > 4 || obj === null || typeof obj !== "object") return out;
  if (Array.isArray(obj)) return out;
  const rec = obj as Record<string, unknown>;
  for (const [k, v] of Object.entries(rec)) {
    if (Array.isArray(v)) {
      out.push({ parent: rec, key: k, arr: v });
    } else if (v !== null && typeof v === "object") {
      collectArrays(v, out, depth + 1);
    }
  }
  return out;
}

function hasBase64Payload(obj: unknown, depth = 0): boolean {
  if (depth > 6 || obj === null || typeof obj !== "object") return false;
  if (Array.isArray(obj)) {
    for (let i = 0; i < obj.length; i++) {
      if (hasBase64Payload(obj[i], depth + 1)) return true;
    }
    return false;
  }
  const rec = obj as Record<string, unknown>;
  if (typeof rec.base64 === "string" && rec.base64.length > 0) return true;
  for (const v of Object.values(rec)) {
    if (v !== null && typeof v === "object" && hasBase64Payload(v, depth + 1)) return true;
  }
  return false;
}

function measureSizeExcludingBase64(value: unknown): number {
  return JSON.stringify(value, (key, val) =>
    key === "base64" && typeof val === "string" && val.length > 0 ? "" : val
  ).length;
}

function trimLongStrings(obj: unknown, maxLen: number, depth = 0): boolean {
  if (depth > 6 || obj === null || typeof obj !== "object") return false;
  let changed = false;
  if (Array.isArray(obj)) {
    for (let i = 0; i < obj.length; i++) {
      const v = obj[i];
      if (typeof v === "string" && v.length > maxLen) {
        obj[i] = v.slice(0, Math.max(16, maxLen - 15)) + "...[truncated]";
        changed = true;
      } else if (v !== null && typeof v === "object") {
        if (trimLongStrings(v, maxLen, depth + 1)) changed = true;
      }
    }
    return changed;
  }
  const rec = obj as Record<string, unknown>;
  for (const k of Object.keys(rec)) {
    if (k === "base64") continue;
    const v = rec[k];
    if (typeof v === "string" && v.length > maxLen) {
      rec[k] = v.slice(0, Math.max(16, maxLen - 15)) + "...[truncated]";
      changed = true;
    } else if (v !== null && typeof v === "object") {
      if (trimLongStrings(v, maxLen, depth + 1)) changed = true;
    }
  }
  return changed;
}

/**
 * Applies client-side response folding: optional pagination for raw arrays,
 * field projection, and a strict JSON-preserving maxChars truncation guard.
 */
export function foldResponse<T = unknown>(
  rawData: T,
  rawMeta: ResponseMeta = {},
  options?: FoldOptions
): FoldedEnvelope<unknown> {
  const norm = normalizeFoldOptions(options);
  const meta: ResponseMeta = { ...rawMeta, truncated: Boolean(rawMeta.truncated) };
  let data: unknown = deepClone(rawData);

  // Paginate plain arrays if caller passed offset/limit or array exceeds limit
  if (Array.isArray(data)) {
    const hasExplicitPage = options?.offset !== undefined || options?.limit !== undefined;
    if (hasExplicitPage || data.length > norm.limit) {
      data = paginateArray(data, norm.offset, norm.limit);
    }
  } else if (
    data !== null &&
    typeof data === "object" &&
    Array.isArray((data as Record<string, unknown>).items)
  ) {
    const rec = data as Record<string, unknown>;
    const items = rec.items as unknown[];
    // Only re-slice if the server did not already paginate OR items exceed requested limit
    const alreadyPaged = typeof rec.total === "number" && typeof rec.offset === "number";
    if (!alreadyPaged && (options?.offset !== undefined || options?.limit !== undefined || items.length > norm.limit)) {
      const paged = paginateArray(items, norm.offset, norm.limit);
      data = { ...rec, ...paged };
    } else if (alreadyPaged && items.length > norm.limit) {
      const sliced = items.slice(0, norm.limit);
      const offsetVal = Number(rec.offset) || 0;
      const totalVal = Number(rec.total) || items.length;
      const next = offsetVal + sliced.length;
      data = {
        ...rec,
        limit: norm.limit,
        items: sliced,
        hasMore: next < totalVal,
        nextOffset: next < totalVal ? next : null,
      };
    }
  }

  // Apply field projection
  if (norm.fields.length > 0) {
    data = projectFields(data, norm.fields);
  }

  // Hard maxChars truncation guard (guarantees valid JSON <= maxChars, excluding raw base64 image blobs)
  const hint = `Response truncated at ${norm.maxChars} chars. Re-run with smaller limit, detail='compact', or fields=[...].`;
  const envelopeSize = () => measureSizeExcludingBase64({ data, meta });

  if (envelopeSize() > norm.maxChars) {
    meta.truncated = true;
    meta.hint = hint;

    // 1. If root data is an array, binary-search the largest prefix that fits
    if (Array.isArray(data)) {
      const orig = data;
      let lo = 0;
      let hi = orig.length;
      while (lo < hi) {
        const mid = Math.ceil((lo + hi) / 2);
        data = orig.slice(0, mid);
        if (envelopeSize() <= norm.maxChars) {
          lo = mid;
        } else {
          hi = mid - 1;
        }
      }
      data = orig.slice(0, lo);
    } else if (data !== null && typeof data === "object") {
      // 2. Iteratively shrink the largest array property inside data (never slicing batch steps/results carrying base64 images)
      let guard = 0;
      while (envelopeSize() > norm.maxChars && guard < 32) {
        guard++;
        const refs = collectArrays(data);
        const nonEmpty = refs.filter(
          (r) =>
            r.arr.length > 0 &&
            !((r.key === "steps" || r.key === "results") && hasBase64Payload(r.arr))
        );
        if (nonEmpty.length === 0) break;

        // Choose array with largest non-base64 serialized footprint
        let target = nonEmpty[0];
        let targetSize = measureSizeExcludingBase64(target.arr);
        for (let i = 1; i < nonEmpty.length; i++) {
          const sz = measureSizeExcludingBase64(nonEmpty[i].arr);
          if (sz > targetSize) {
            target = nonEmpty[i];
            targetSize = sz;
          }
        }

        const origArr = target.arr;
        // Binary search on this array
        let lo = 0;
        let hi = origArr.length - 1;
        while (lo < hi) {
          const mid = Math.ceil((lo + hi) / 2);
          target.parent[target.key] = origArr.slice(0, mid);
          if (envelopeSize() <= norm.maxChars) {
            lo = mid;
          } else {
            hi = mid - 1;
          }
        }
        target.parent[target.key] = origArr.slice(0, lo);

        // Update pagination fields if we trimmed `items`
        if (target.key === "items" && typeof target.parent.offset === "number") {
          const total = typeof target.parent.total === "number" ? target.parent.total : origArr.length;
          const next = (target.parent.offset as number) + lo;
          target.parent.hasMore = next < total;
          target.parent.nextOffset = next < total ? next : null;
          target.parent.truncatedCount = origArr.length - lo;
        } else {
          target.parent[`${target.key}Truncated`] = origArr.length - lo;
        }

        if (lo === 0 && origArr.length === 0) break;
      }

      // 3. If still over budget (e.g. giant string field like comment or outline), trim strings progressively
      let strMax = Math.max(128, Math.floor(norm.maxChars / 2));
      while (envelopeSize() > norm.maxChars && strMax >= 32) {
        const changed = trimLongStrings(data, strMax);
        if (!changed) break;
        strMax = Math.floor(strMax / 2);
      }

      // 4. Last-resort fallback if an object still exceeds maxChars
      if (envelopeSize() > norm.maxChars) {
        data = {
          truncated: true,
          summary: "Payload exceeded maxChars even after array/string trimming.",
        };
      }
    } else if (typeof data === "string") {
      const overhead = JSON.stringify({ data: "", meta }).length + 24;
      const keep = Math.max(16, norm.maxChars - overhead);
      data = data.slice(0, keep) + "...[truncated]";
    }
  }

  return { data, meta };
}
