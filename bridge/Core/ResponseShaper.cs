using System;
using System.Collections;
using System.Collections.Generic;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Core
{
    public static class ResponseShaper
    {
        public const int DefaultLimit = 50;
        public const int MaxLimit = 500;
        public const int DefaultMaxChars = 24000;
        public const int HardMaxChars = 100000;

        public static List<T> Slice<T>(
            IList<T> items,
            FoldOptions fold,
            out int total,
            out int offset,
            out int limit,
            out bool hasMore,
            out int? nextOffset)
        {
            var opts = fold ?? new FoldOptions();
            opts.Normalize();

            total = items?.Count ?? 0;
            offset = Math.Min(opts.Offset, total);
            limit = opts.Limit;

            int count = Math.Min(limit, Math.Max(0, total - offset));
            var slice = new List<T>(count);
            for (int i = 0; i < count; i++)
                slice.Add(items[offset + i]);

            hasMore = (offset + count) < total;
            nextOffset = hasMore ? (int?)(offset + count) : null;
            return slice;
        }

        public static Dictionary<string, object> Paginate<T>(
            IList<T> allItems,
            FoldOptions fold,
            Func<T, int, Dictionary<string, object>> projector,
            string entityName = null)
        {
            var opts = fold ?? new FoldOptions();
            opts.Normalize();

            int total = allItems?.Count ?? 0;
            int offset = Math.Min(opts.Offset, total);
            int limit = opts.Limit;
            int count = Math.Min(limit, Math.Max(0, total - offset));

            var projected = new List<object>(count);
            for (int i = 0; i < count; i++)
            {
                int idx = offset + i;
                var row = projector(allItems[idx], idx);
                if (opts.Fields != null && opts.Fields.Length > 0)
                    row = Project(row, opts.Fields);
                projected.Add(row);
            }

            bool hasMore = (offset + count) < total;
            int? nextOffset = hasMore ? (int?)(offset + count) : null;

            var result = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(entityName))
                result["entity"] = entityName;
            result["total"] = total;
            result["offset"] = offset;
            result["limit"] = limit;
            result["hasMore"] = hasMore;
            result["nextOffset"] = nextOffset;
            result["items"] = projected;
            return result;
        }

        public static Dictionary<string, object> PaginateIndexed<T>(
            IList<KeyValuePair<int, T>> filteredItems,
            FoldOptions fold,
            Func<T, int, Dictionary<string, object>> projector,
            string entityName = null)
        {
            var opts = fold ?? new FoldOptions();
            opts.Normalize();

            int total = filteredItems?.Count ?? 0;
            int offset = Math.Min(opts.Offset, total);
            int limit = opts.Limit;
            int count = Math.Min(limit, Math.Max(0, total - offset));

            var projected = new List<object>(count);
            for (int i = 0; i < count; i++)
            {
                var pair = filteredItems[offset + i];
                var row = projector(pair.Value, pair.Key);
                if (opts.Fields != null && opts.Fields.Length > 0)
                    row = Project(row, opts.Fields);
                projected.Add(row);
            }

            bool hasMore = (offset + count) < total;
            int? nextOffset = hasMore ? (int?)(offset + count) : null;

            var result = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(entityName))
                result["entity"] = entityName;
            result["total"] = total;
            result["offset"] = offset;
            result["limit"] = limit;
            result["hasMore"] = hasMore;
            result["nextOffset"] = nextOffset;
            result["items"] = projected;
            return result;
        }

        public static Dictionary<string, object> Project(IDictionary<string, object> item, string[] fields)
        {
            if (item == null) return null;
            if (fields == null || fields.Length == 0)
            {
                return item as Dictionary<string, object> ?? new Dictionary<string, object>(item);
            }

            var wanted = new HashSet<string>(fields, StringComparer.OrdinalIgnoreCase);
            var projected = new Dictionary<string, object>(wanted.Count);
            foreach (var kv in item)
            {
                if (wanted.Contains(kv.Key))
                    projected[kv.Key] = kv.Value;
            }
            return projected;
        }

        public static object ProjectData(object data, string[] fields)
        {
            if (data == null || fields == null || fields.Length == 0)
                return data;

            if (data is IDictionary<string, object> dict)
            {
                if (dict.TryGetValue("items", out object itemsObj) && itemsObj is IEnumerable itemsEnum && !(itemsObj is string))
                {
                    var copy = new Dictionary<string, object>(dict);
                    var projectedItems = new List<object>();
                    foreach (var it in itemsEnum)
                    {
                        if (it is IDictionary<string, object> row)
                            projectedItems.Add(Project(row, fields));
                        else
                            projectedItems.Add(it);
                    }
                    copy["items"] = projectedItems;
                    return copy;
                }
                return Project(dict, fields);
            }

            return data;
        }

        public static object Sanitize(object value)
        {
            return JsonCodec.SanitizeForJson(value);
        }

        /// <summary>
        /// Ensures the serialized JSON representation of <paramref name="data"/> does not exceed
        /// <paramref name="maxChars"/>. Never cuts mid-JSON: instead trims the largest array/list
        /// cleanly via binary search and returns an actionable truncation hint.
        /// </summary>
        public static object EnforceMaxChars(object data, int maxChars, out bool truncated, out string hint)
        {
            truncated = false;
            hint = null;

            if (data == null)
                return null;

            int budget = maxChars <= 0 ? DefaultMaxChars : Math.Min(maxChars, HardMaxChars);
            var sanitized = Sanitize(data);

            // Measure serialized JSON length excluding binary image base64 payloads
            // (both top-level view.capture and nested batch steps[*].data / results[*]).
            bool hasImages = ContainsImagePayload(sanitized);
            if (IsImagePayloadDict(sanitized))
            {
                return sanitized;
            }

            int effectiveLen = hasImages
                ? MeasureNonImageJsonLength(sanitized)
                : JsonCodec.Serialize(sanitized).Length;
            if (effectiveLen <= budget)
                return sanitized;

            // Attempt clean structural array trimming on top-level dict
            if (sanitized is Dictionary<string, object> dict)
            {
                string targetKey = FindLargestListKey(dict, hasImages);
                if (targetKey != null && dict[targetKey] is IList list && list.Count > 1)
                {
                    int origCount = list.Count;
                    int lo = 0;
                    int hi = origCount;
                    int best = 0;

                    while (lo <= hi)
                    {
                        int mid = (lo + hi) >> 1;
                        dict[targetKey] = TakePrefix(list, mid);
                        int len = hasImages
                            ? MeasureNonImageJsonLength(dict)
                            : JsonCodec.Serialize(dict).Length;
                        if (len <= budget)
                        {
                            best = mid;
                            lo = mid + 1;
                        }
                        else
                        {
                            hi = mid - 1;
                        }
                    }

                    dict[targetKey] = TakePrefix(list, best);
                    if (dict.ContainsKey("hasMore"))
                        dict["hasMore"] = true;
                    if (dict.ContainsKey("offset") && JsonCodec.TryToInt(dict["offset"], out int off))
                        dict["nextOffset"] = off + best;

                    truncated = true;
                    hint = "Response truncated at " + budget + " chars (" + targetKey + " reduced from " + origCount + " to " + best + "). Re-run with smaller limit, detail='compact', or fields=[...].";
                    return dict;
                }

                // Fallback: trim long string fields (e.g. outline text or comment), never image base64
                string strKey = FindLargestStringKey(dict);
                if (strKey != null && dict[strKey] is string longStr && longStr.Length > 256)
                {
                    int keep = Math.Max(256, budget - (effectiveLen - longStr.Length) - 128);
                    if (keep < longStr.Length)
                    {
                        dict[strKey] = longStr.Substring(0, keep) + "\n... [truncated]";
                        truncated = true;
                        hint = "Response text field '" + strKey + "' truncated at " + budget + " chars. Use narrower filters or maxDepth/limit.";
                        return dict;
                    }
                }
            }
            else if (sanitized is IList topList && topList.Count > 1)
            {
                int origCount = topList.Count;
                int lo = 0;
                int hi = origCount;
                int best = 0;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    var prefix = TakePrefix(topList, mid);
                    int len = hasImages
                        ? MeasureNonImageJsonLength(prefix)
                        : JsonCodec.Serialize(prefix).Length;
                    if (len <= budget)
                    {
                        best = mid;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }
                truncated = true;
                hint = "Response list truncated at " + budget + " chars (reduced from " + origCount + " to " + best + "). Re-run with smaller limit or fields=[...].";
                return TakePrefix(topList, best);
            }

            // Final safe summary fallback if single object still exceeds budget
            string rawJson = JsonCodec.Serialize(sanitized);
            truncated = true;
            hint = "Response exceeded " + budget + " chars (" + effectiveLen + " chars) and could not be cleanly sliced. Re-run with detail='compact', smaller limit, or fields=[...].";
            return new Dictionary<string, object>
            {
                ["truncated"] = true,
                ["originalChars"] = effectiveLen,
                ["budgetChars"] = budget,
                ["preview"] = rawJson.Substring(0, Math.Min(512, rawJson.Length))
            };
        }

        private static bool IsImagePayloadDict(object value)
        {
            return value is IDictionary<string, object> d &&
                   d.TryGetValue("base64", out object b64) && b64 is string &&
                   d.TryGetValue("mimeType", out object mime) && mime is string;
        }

        private static bool ContainsImagePayload(object value)
        {
            if (value == null || value is string) return false;
            if (IsImagePayloadDict(value)) return true;

            if (value is IDictionary<string, object> dict)
            {
                foreach (var kv in dict)
                {
                    if (ContainsImagePayload(kv.Value)) return true;
                }
                return false;
            }

            if (value is IList list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (ContainsImagePayload(list[i])) return true;
                }
            }
            return false;
        }

        private static int MeasureNonImageJsonLength(object value)
        {
            var stripped = StripImageBase64ForMeasure(value);
            return JsonCodec.Serialize(stripped).Length;
        }

        private static object StripImageBase64ForMeasure(object value)
        {
            if (value == null || value is string) return value;

            if (value is IDictionary<string, object> dict)
            {
                bool isImage = IsImagePayloadDict(dict);
                var copy = new Dictionary<string, object>(dict.Count);
                foreach (var kv in dict)
                {
                    if (isImage && string.Equals(kv.Key, "base64", StringComparison.Ordinal))
                        copy[kv.Key] = "";
                    else
                        copy[kv.Key] = StripImageBase64ForMeasure(kv.Value);
                }
                return copy;
            }

            if (value is IList list)
            {
                var copy = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    copy.Add(StripImageBase64ForMeasure(list[i]));
                return copy;
            }

            return value;
        }

        private static string FindLargestListKey(Dictionary<string, object> dict, bool excludeImageBase64)
        {
            string bestKey = null;
            int bestSize = 0;
            foreach (var kv in dict)
            {
                if (kv.Value is IList list && list.Count > 0)
                {
                    int sz = excludeImageBase64
                        ? MeasureNonImageJsonLength(list)
                        : JsonCodec.Serialize(list).Length;
                    if (sz > bestSize)
                    {
                        bestSize = sz;
                        bestKey = kv.Key;
                    }
                }
            }
            return bestKey;
        }

        private static string FindLargestStringKey(Dictionary<string, object> dict)
        {
            bool isImage = IsImagePayloadDict(dict);
            string bestKey = null;
            int bestLen = 0;
            foreach (var kv in dict)
            {
                if (isImage && string.Equals(kv.Key, "base64", StringComparison.Ordinal))
                    continue;
                if (kv.Value is string s && s.Length > bestLen)
                {
                    bestLen = s.Length;
                    bestKey = kv.Key;
                }
            }
            return bestKey;
        }

        private static List<object> TakePrefix(IList list, int count)
        {
            var result = new List<object>(count);
            for (int i = 0; i < count && i < list.Count; i++)
                result.Add(list[i]);
            return result;
        }
    }
}
