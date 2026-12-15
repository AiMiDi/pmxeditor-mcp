using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
using PEPlugin.Pmd;
using PEPlugin.SDX;
using PmxAgentBridge.Core;

namespace PmxAgentBridge.Server
{
    public static class JsonCodec
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue,
                RecursionLimit = 128
            };
        }

        public static string Serialize(object obj)
        {
            var sanitized = SanitizeForJson(obj);
            return CreateSerializer().Serialize(sanitized);
        }

        public static object Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                return CreateSerializer().DeserializeObject(json);
            }
            catch (Exception ex)
            {
                throw new BridgeException("INVALID_JSON", "Failed to parse JSON payload: " + ex.Message);
            }
        }

        public static Dictionary<string, object> DeserializeObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<string, object>();
            var raw = Deserialize(json);
            if (raw == null)
                return new Dictionary<string, object>();
            var dict = raw as Dictionary<string, object>;
            if (dict == null)
                throw new BridgeException("INVALID_JSON", "Expected a JSON object at top level.");
            return dict;
        }

        public static float SanitizeFloat(float v, float fallback = 0f)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
                return fallback;
            return v;
        }

        public static double SanitizeDouble(double v, double fallback = 0.0)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                return fallback;
            return v;
        }

        public static float[] V2ToArray(V2 v)
        {
            if (v == null) return new[] { 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y) };
        }

        public static float[] V2ToArray(IPEVector2 v)
        {
            if (v == null) return new[] { 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y) };
        }

        public static float[] V3ToArray(V3 v)
        {
            if (v == null) return new[] { 0f, 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y), SanitizeFloat(v.Z) };
        }

        public static float[] V3ToArray(IPEVector3 v)
        {
            if (v == null) return new[] { 0f, 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y), SanitizeFloat(v.Z) };
        }

        public static float[] V4ToArray(V4 v)
        {
            if (v == null) return new[] { 0f, 0f, 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y), SanitizeFloat(v.Z), SanitizeFloat(v.W) };
        }

        public static float[] V4ToArray(IPEVector4 v)
        {
            if (v == null) return new[] { 0f, 0f, 0f, 0f };
            return new[] { SanitizeFloat(v.X), SanitizeFloat(v.Y), SanitizeFloat(v.Z), SanitizeFloat(v.W) };
        }

        public static float[] QToArray(Q q)
        {
            if (q == null) return new[] { 0f, 0f, 0f, 1f };
            return new[] { SanitizeFloat(q.X), SanitizeFloat(q.Y), SanitizeFloat(q.Z), SanitizeFloat(q.W) };
        }

        public static object SanitizeForJson(object value)
        {
            if (value == null) return null;

            if (value is float f)
                return (float.IsNaN(f) || float.IsInfinity(f)) ? (object)null : f;
            if (value is double d)
                return (double.IsNaN(d) || double.IsInfinity(d)) ? (object)null : d;
            if (value is string || value is bool || value is int || value is long || value is short || value is byte || value is decimal)
                return value;
            if (value is Enum)
                return value.ToString();
            if (value is V2 v2)
                return V2ToArray(v2);
            if (value is V3 v3)
                return V3ToArray(v3);
            if (value is V4 v4)
                return V4ToArray(v4);
            if (value is Q q)
                return QToArray(q);
            if (value is IPEVector2 iv2)
                return V2ToArray(iv2);
            if (value is IPEVector3 iv3)
                return V3ToArray(iv3);
            if (value is IPEVector4 iv4)
                return V4ToArray(iv4);

            if (value is float[] fa)
            {
                var res = new object[fa.Length];
                for (int i = 0; i < fa.Length; i++)
                    res[i] = (float.IsNaN(fa[i]) || float.IsInfinity(fa[i])) ? (object)null : fa[i];
                return res;
            }
            if (value is double[] da)
            {
                var res = new object[da.Length];
                for (int i = 0; i < da.Length; i++)
                    res[i] = (double.IsNaN(da[i]) || double.IsInfinity(da[i])) ? (object)null : da[i];
                return res;
            }
            if (value is int[] || value is bool[] || value is string[])
                return value;

            if (value is IDictionary dict)
            {
                var copy = new Dictionary<string, object>(dict.Count);
                foreach (DictionaryEntry entry in dict)
                {
                    var key = entry.Key != null ? entry.Key.ToString() : string.Empty;
                    copy[key] = SanitizeForJson(entry.Value);
                }
                return copy;
            }

            if (value is IEnumerable enumerable)
            {
                var list = new List<object>();
                foreach (var item in enumerable)
                    list.Add(SanitizeForJson(item));
                return list;
            }

            return value;
        }

        public static bool TryToFloat(object raw, out float result)
        {
            result = 0f;
            if (raw == null) return false;
            if (raw is float f) { result = f; return true; }
            if (raw is double d) { result = (float)d; return true; }
            if (raw is decimal m) { result = (float)m; return true; }
            if (raw is int i) { result = i; return true; }
            if (raw is long l) { result = l; return true; }
            if (raw is short s) { result = s; return true; }
            if (raw is byte b) { result = b; return true; }
            if (raw is string str)
                return float.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
            try
            {
                result = Convert.ToSingle(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryToDouble(object raw, out double result)
        {
            result = 0.0;
            if (raw == null) return false;
            if (raw is double d) { result = d; return true; }
            if (raw is float f) { result = f; return true; }
            if (raw is decimal m) { result = (double)m; return true; }
            if (raw is int i) { result = i; return true; }
            if (raw is long l) { result = l; return true; }
            if (raw is string str)
                return double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
            try
            {
                result = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryToInt(object raw, out int result)
        {
            result = 0;
            if (raw == null) return false;
            if (raw is int i) { result = i; return true; }
            if (raw is long l) { result = checked((int)l); return true; }
            if (raw is short s) { result = s; return true; }
            if (raw is byte b) { result = b; return true; }
            if (raw is double d) { result = (int)Math.Round(d); return true; }
            if (raw is float f) { result = (int)Math.Round(f); return true; }
            if (raw is decimal m) { result = (int)Math.Round(m); return true; }
            if (raw is string str)
                return int.TryParse(str.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
            try
            {
                result = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryToBool(object raw, out bool result)
        {
            result = false;
            if (raw == null) return false;
            if (raw is bool b) { result = b; return true; }
            if (raw is int i) { result = i != 0; return true; }
            if (raw is long l) { result = l != 0; return true; }
            if (raw is string s)
            {
                var trimmed = s.Trim();
                if (bool.TryParse(trimmed, out result)) return true;
                if (trimmed == "1") { result = true; return true; }
                if (trimmed == "0") { result = false; return true; }
            }
            return false;
        }

        public static V2 ParseV2(object raw, V2 def = null)
        {
            if (raw == null) return def;
            if (raw is V2 existing) return new V2(existing.X, existing.Y);
            if (raw is IList list && list.Count >= 2)
            {
                TryToFloat(list[0], out float x);
                TryToFloat(list[1], out float y);
                return new V2(x, y);
            }
            if (raw is IDictionary<string, object> dict)
            {
                var args = new JsonArgs(dict);
                float x = args.Has("x") ? args.GetFloat("x") : args.GetFloat("u");
                float y = args.Has("y") ? args.GetFloat("y") : args.GetFloat("v");
                return new V2(x, y);
            }
            return def;
        }

        public static V3 ParseV3(object raw, V3 def = null)
        {
            if (raw == null) return def;
            if (raw is V3 existing) return new V3(existing.X, existing.Y, existing.Z);
            if (raw is IList list && list.Count >= 3)
            {
                TryToFloat(list[0], out float x);
                TryToFloat(list[1], out float y);
                TryToFloat(list[2], out float z);
                return new V3(x, y, z);
            }
            if (raw is IDictionary<string, object> dict)
            {
                var args = new JsonArgs(dict);
                float x = args.Has("x") ? args.GetFloat("x") : args.GetFloat("r");
                float y = args.Has("y") ? args.GetFloat("y") : args.GetFloat("g");
                float z = args.Has("z") ? args.GetFloat("z") : args.GetFloat("b");
                return new V3(x, y, z);
            }
            return def;
        }

        public static V4 ParseV4(object raw, V4 def = null)
        {
            if (raw == null) return def;
            if (raw is V4 existing) return new V4(existing.X, existing.Y, existing.Z, existing.W);
            if (raw is IList list && list.Count >= 3)
            {
                TryToFloat(list[0], out float x);
                TryToFloat(list[1], out float y);
                TryToFloat(list[2], out float z);
                float w = 1f;
                if (list.Count >= 4) TryToFloat(list[3], out w);
                return new V4(x, y, z, w);
            }
            if (raw is IDictionary<string, object> dict)
            {
                var args = new JsonArgs(dict);
                float x = args.Has("x") ? args.GetFloat("x") : args.GetFloat("r");
                float y = args.Has("y") ? args.GetFloat("y") : args.GetFloat("g");
                float z = args.Has("z") ? args.GetFloat("z") : args.GetFloat("b");
                float w = args.Has("w") ? args.GetFloat("w", 1f) : args.GetFloat("a", 1f);
                return new V4(x, y, z, w);
            }
            return def;
        }
    }

    public sealed class JsonArgs
    {
        private readonly IDictionary<string, object> _raw;

        public JsonArgs(IDictionary<string, object> raw = null)
        {
            _raw = raw ?? new Dictionary<string, object>();
        }

        public IDictionary<string, object> Raw => _raw;

        public bool ContainsKey(string key)
        {
            return TryGetRaw(key, out _);
        }

        public bool Has(string key)
        {
            return TryGetRaw(key, out object val) && val != null;
        }

        public object GetRaw(string key)
        {
            return TryGetRaw(key, out object val) ? val : null;
        }

        private bool TryGetRaw(string key, out object value)
        {
            value = null;
            if (string.IsNullOrEmpty(key) || _raw == null)
                return false;
            if (_raw.TryGetValue(key, out value))
                return true;
            foreach (var kv in _raw)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }
            return false;
        }

        public string GetString(string key, string def = null)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return def;
            if (val is string s) return s;
            return Convert.ToString(val, CultureInfo.InvariantCulture);
        }

        public string RequireString(string key)
        {
            var s = GetString(key, null);
            if (string.IsNullOrEmpty(s))
                throw new BridgeException("INVALID_PARAMS", "Missing required string parameter '" + key + "'.");
            return s;
        }

        public int GetInt(string key, int def = 0)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return def;
            return JsonCodec.TryToInt(val, out int res) ? res : def;
        }

        public int? GetNullableInt(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (JsonCodec.TryToInt(val, out int res))
                return res;
            throw new BridgeException("INVALID_PARAMS", "Parameter '" + key + "' must be an integer.");
        }

        public int RequireInt(string key)
        {
            var val = GetNullableInt(key);
            if (!val.HasValue)
                throw new BridgeException("INVALID_PARAMS", "Missing required integer parameter '" + key + "'.");
            return val.Value;
        }

        public float GetFloat(string key, float def = 0f)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return def;
            return JsonCodec.TryToFloat(val, out float res) ? res : def;
        }

        public float? GetNullableFloat(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (JsonCodec.TryToFloat(val, out float res))
                return res;
            throw new BridgeException("INVALID_PARAMS", "Parameter '" + key + "' must be a number.");
        }

        public float RequireFloat(string key)
        {
            var val = GetNullableFloat(key);
            if (!val.HasValue)
                throw new BridgeException("INVALID_PARAMS", "Missing required numeric parameter '" + key + "'.");
            return val.Value;
        }

        public double GetDouble(string key, double def = 0.0)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return def;
            return JsonCodec.TryToDouble(val, out double res) ? res : def;
        }

        public double? GetNullableDouble(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (JsonCodec.TryToDouble(val, out double res))
                return res;
            throw new BridgeException("INVALID_PARAMS", "Parameter '" + key + "' must be a number.");
        }

        public bool GetBool(string key, bool def = false)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return def;
            return JsonCodec.TryToBool(val, out bool res) ? res : def;
        }

        public bool? GetNullableBool(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (JsonCodec.TryToBool(val, out bool res))
                return res;
            throw new BridgeException("INVALID_PARAMS", "Parameter '" + key + "' must be a boolean.");
        }

        public int[] GetIntArray(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is int[] arr) return arr;
            if (val is IEnumerable en && !(val is string))
            {
                var list = new List<int>();
                foreach (var item in en)
                {
                    if (JsonCodec.TryToInt(item, out int n))
                        list.Add(n);
                }
                return list.ToArray();
            }
            if (JsonCodec.TryToInt(val, out int single))
                return new[] { single };
            return null;
        }

        public string[] GetStringArray(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is string[] arr) return arr;
            if (val is string single) return new[] { single };
            if (val is IEnumerable en)
            {
                var list = new List<string>();
                foreach (var item in en)
                {
                    if (item != null)
                        list.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
                }
                return list.ToArray();
            }
            return null;
        }

        public float[] GetFloatArray(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is float[] arr) return arr;
            if (val is IEnumerable en && !(val is string))
            {
                var list = new List<float>();
                foreach (var item in en)
                {
                    if (JsonCodec.TryToFloat(item, out float f))
                        list.Add(f);
                }
                return list.ToArray();
            }
            return null;
        }

        public bool[] GetBoolArray(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is bool[] arr) return arr;
            if (val is IEnumerable en && !(val is string))
            {
                var list = new List<bool>();
                foreach (var item in en)
                {
                    JsonCodec.TryToBool(item, out bool b);
                    list.Add(b);
                }
                return list.ToArray();
            }
            return null;
        }

        public V2 GetV2(string key)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV2(val, null) : null;
        }

        public V2 GetV2(string key, V2 def)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV2(val, def) : def;
        }

        public V3 GetV3(string key)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV3(val, null) : null;
        }

        public V3 GetV3(string key, V3 def)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV3(val, def) : def;
        }

        public V4 GetV4(string key)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV4(val, null) : null;
        }

        public V4 GetV4(string key, V4 def)
        {
            return TryGetRaw(key, out object val) ? JsonCodec.ParseV4(val, def) : def;
        }

        public Dictionary<string, object> GetDict(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is Dictionary<string, object> dict)
                return dict;
            if (val is IDictionary<string, object> idict)
                return new Dictionary<string, object>(idict);
            return null;
        }

        public JsonArgs GetArgs(string key)
        {
            var dict = GetDict(key);
            return dict != null ? new JsonArgs(dict) : null;
        }

        public IList<object> GetList(string key)
        {
            if (!TryGetRaw(key, out object val) || val == null)
                return null;
            if (val is IList<object> typed)
                return typed;
            if (val is IEnumerable en && !(val is string) && !(val is IDictionary))
            {
                var list = new List<object>();
                foreach (var item in en)
                    list.Add(item);
                return list;
            }
            return null;
        }

        public List<JsonArgs> GetArgsList(string key)
        {
            var list = GetList(key);
            if (list == null) return null;
            var result = new List<JsonArgs>(list.Count);
            foreach (var item in list)
            {
                if (item is IDictionary<string, object> dict)
                    result.Add(new JsonArgs(dict));
            }
            return result;
        }
    }
}
