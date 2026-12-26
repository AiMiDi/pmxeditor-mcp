using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PEPlugin;
using PmxAgentBridge.Core;

namespace PmxAgentBridge.Server
{
    public sealed class OperationRouter
    {
        private static readonly Regex InlineAliasPattern = new Regex(@"\$\{([A-Za-z0-9_\-]+(?:\.[A-Za-z0-9_\-]+)*)\}", RegexOptions.Compiled);

        private readonly IPEPluginHost _host;
        private readonly Form _mainForm;
        private readonly string _modulePath;
        private readonly InternalReflection _reflection;
        private readonly UiDispatcher _ui;
        private readonly Dictionary<string, IOperationHandler> _handlers =
            new Dictionary<string, IOperationHandler>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _discoveryErrors = new List<string>();

        public DateTime StartedAtUtc { get; } = DateTime.UtcNow;
        public string BridgeVersion { get; }

        public event Action<string> OperationStarted;
        public event Action<string, bool, string, double> OperationFinished;

        public OperationRouter(
            IPEPluginHost host,
            Form mainForm,
            string modulePath,
            InternalReflection reflection,
            UiDispatcher ui,
            string bridgeVersion = "1.0.0")
        {
            _host = host;
            _mainForm = mainForm;
            _modulePath = modulePath;
            _reflection = reflection;
            _ui = ui;
            BridgeVersion = bridgeVersion;

            DiscoverHandlers();
        }

        public int HandlerCount => _handlers.Count;

        public string[] RegisteredDomains
        {
            get
            {
                var keys = new string[_handlers.Count];
                _handlers.Keys.CopyTo(keys, 0);
                Array.Sort(keys, StringComparer.OrdinalIgnoreCase);
                return keys;
            }
        }

        public IReadOnlyList<string> DiscoveryErrors => _discoveryErrors;

        public void DiscoverHandlers()
        {
            _handlers.Clear();
            _discoveryErrors.Clear();

            var asm = Assembly.GetExecutingAssembly();
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
                if (ex.LoaderExceptions != null)
                {
                    foreach (var le in ex.LoaderExceptions)
                    {
                        if (le != null) _discoveryErrors.Add(le.Message);
                    }
                }
            }

            if (types == null) return;

            var iface = typeof(IOperationHandler);
            foreach (var t in types)
            {
                if (t == null || t.IsInterface || t.IsAbstract || !iface.IsAssignableFrom(t))
                    continue;
                try
                {
                    var instance = Activator.CreateInstance(t) as IOperationHandler;
                    if (instance == null || instance.Domains == null)
                        continue;
                    foreach (var domain in instance.Domains)
                    {
                        if (!string.IsNullOrWhiteSpace(domain))
                            _handlers[domain.Trim()] = instance;
                    }
                }
                catch (Exception ex)
                {
                    _discoveryErrors.Add(t.FullName + ": " + ex.Message);
                }
            }
        }

        public void RegisterHandler(IOperationHandler handler)
        {
            if (handler?.Domains == null) return;
            foreach (var d in handler.Domains)
            {
                if (!string.IsNullOrWhiteSpace(d))
                    _handlers[d.Trim()] = handler;
            }
        }

        public Dictionary<string, object> BuildHealthPayload(int port, int uiProbeTimeoutMs = 2500)
        {
            string currentFile = null;
            bool? dirty = null;
            string modelName = null;
            string windowTitle = null;
            string peVersion = "";
            bool uiResponsive = true;
            bool uiBusy = false;
            string busyReason = null;

            int effectiveTimeoutMs = Math.Max(200, Math.Min(10000, uiProbeTimeoutMs));

            try
            {
                peVersion = _host?.Version ?? "";
                _ui.RunOnUi(() =>
                {
                    currentFile = _host?.Connector?.Pmx?.CurrentPath ?? "";
                    dirty = _reflection.GetIsDirty(_mainForm);
                    modelName = ReadModelNameFast();
                    windowTitle = (_mainForm != null && !_mainForm.IsDisposed) ? (_mainForm.Text ?? "") : "";
                }, timeoutMs: effectiveTimeoutMs);
            }
            catch (BridgeException be)
            {
                uiResponsive = false;
                uiBusy = true;
                busyReason = be.Message;
                currentFile = null;
                dirty = null;
                modelName = null;
                windowTitle = null;
            }
            catch (Exception ex)
            {
                uiResponsive = false;
                uiBusy = true;
                busyReason = ex.Message;
                currentFile = null;
                dirty = null;
                modelName = null;
                windowTitle = null;
            }

            long uptimeMs = (long)(DateTime.UtcNow - StartedAtUtc).TotalMilliseconds;

            return new Dictionary<string, object>
            {
                ["ok"] = true,
                ["bridgeVersion"] = BridgeVersion,
                ["peVersion"] = peVersion,
                ["arch"] = Environment.Is64BitProcess ? "x64" : "x86",
                ["pid"] = Process.GetCurrentProcess().Id,
                ["port"] = port,
                ["currentFile"] = currentFile,
                ["filePath"] = currentFile,
                ["modelName"] = modelName,
                ["windowTitle"] = windowTitle,
                ["dirty"] = dirty,
                ["uiResponsive"] = uiResponsive,
                ["uiBusy"] = uiBusy,
                ["busyReason"] = busyReason,
                ["uptimeMs"] = uptimeMs,
                ["handlersCount"] = _handlers.Count,
                ["domains"] = RegisteredDomains
            };
        }

        private string ReadModelNameFast()
        {
            if (_mainForm == null || _mainForm.IsDisposed)
                return "";
            try
            {
                // Lightweight reflection directly on PmxForm.Pmx / m_pmx -> ModelInfo.ModelName.
                // Never calls IPXPmxConnector.GetCurrentState(), which clones all vertices/faces/bones.
                var internalPmx = _reflection.GetInternalPmx(_mainForm);
                if (internalPmx != null)
                {
                    var modelInfo = _reflection.GetPropOrField(internalPmx, "ModelInfo");
                    if (modelInfo != null)
                    {
                        string name = _reflection.GetPropOrField(modelInfo, "ModelName") as string;
                        if (string.IsNullOrWhiteSpace(name))
                            name = _reflection.GetPropOrField(modelInfo, "ModelNameE") as string;
                        if (string.IsNullOrWhiteSpace(name))
                            name = _reflection.GetPropOrField(modelInfo, "Name") as string;
                        if (!string.IsNullOrWhiteSpace(name))
                            return name.Trim();
                    }
                }

                // Fallback: read the Model Info tab textbox if PmxForm exposes it
                var txtCtrl = _reflection.GetPropOrField(_mainForm, "txtInfo_ModelName") as Control;
                if (txtCtrl != null && !txtCtrl.IsDisposed && !string.IsNullOrWhiteSpace(txtCtrl.Text))
                    return txtCtrl.Text.Trim();
            }
            catch { }
            return "";
        }

        public Dictionary<string, object> ExecuteRpc(Dictionary<string, object> req, int port)
        {
            var sw = Stopwatch.StartNew();
            var reqArgs = new JsonArgs(req);
            string id = reqArgs.GetString("id", null);
            string op = reqArgs.GetString("op", null) ?? reqArgs.GetString("operation", null);
            string displayOp = string.IsNullOrWhiteSpace(op) ? "rpc" : op.Trim();

            NotifyOperationStarted(displayOp);
            try
            {
                if (string.IsNullOrWhiteSpace(op))
                    throw new BridgeException("INVALID_REQUEST", "Missing required field 'op'.");

                ParseOperation(op, out string domain, out string action);
                string canonicalOp = domain + "." + action;
                var handler = ResolveHandler(domain);

                var paramArgs = reqArgs.GetArgs("params") ?? new JsonArgs();
                var foldArgs = reqArgs.GetArgs("fold");
                var fold = FoldOptions.FromArgs(foldArgs, paramArgs);

                var ctx = CreateContext(fold, inBatch: false, port: port);
                object rawData = InvokeHandler(handler, domain, action, ctx, paramArgs);

                if (fold.Fields != null && fold.Fields.Length > 0)
                    rawData = ResponseShaper.ProjectData(rawData, fold.Fields);

                object shaped = ResponseShaper.EnforceMaxChars(rawData, fold.MaxChars, out bool truncated, out string hint);

                sw.Stop();
                double elapsedMs = sw.Elapsed.TotalMilliseconds;
                NotifyOperationFinished(canonicalOp, true, null, elapsedMs);

                var meta = new Dictionary<string, object>
                {
                    ["op"] = canonicalOp,
                    ["durationMs"] = Math.Round(elapsedMs, 2),
                    ["synced"] = ctx.Synced,
                    ["truncated"] = truncated
                };
                if (!string.IsNullOrEmpty(hint))
                    meta["hint"] = hint;

                return new Dictionary<string, object>
                {
                    ["id"] = id,
                    ["ok"] = true,
                    ["data"] = shaped,
                    ["meta"] = meta
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                NotifyOperationFinished(displayOp, false, ExtractErrorCode(ex), sw.Elapsed.TotalMilliseconds);
                return BuildErrorEnvelope(id, op, sw.Elapsed.TotalMilliseconds, ex);
            }
        }

        public Dictionary<string, object> ExecuteBatch(Dictionary<string, object> req, int port)
        {
            var sw = Stopwatch.StartNew();
            var reqArgs = new JsonArgs(req);
            string id = reqArgs.GetString("id", null);
            bool atomicUndo = reqArgs.GetBool("atomicUndo", true);
            bool stopOnError = reqArgs.GetBool("stopOnError", true);
            var stepsList = reqArgs.GetList("steps");
            int stepCount = stepsList != null ? stepsList.Count : 0;
            string batchLabel = stepCount > 0 ? string.Format("batch ({0}\u6b65)", stepCount) : "batch";

            NotifyOperationStarted(batchLabel);
            try
            {
                if (stepsList == null || stepsList.Count == 0)
                    throw new BridgeException("INVALID_REQUEST", "Batch requires a non-empty 'steps' array.");

                var batchFold = FoldOptions.FromArgs(reqArgs.GetArgs("fold"), null);
                var ctx = CreateContext(batchFold, inBatch: atomicUndo, port: port);
                var aliases = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                var stepResults = new List<Dictionary<string, object>>(stepsList.Count);
                bool allOk = true;
                int completedCount = 0;

                for (int i = 0; i < stepsList.Count; i++)
                {
                    var stepSw = Stopwatch.StartNew();
                    var stepDict = stepsList[i] as IDictionary<string, object>;
                    if (stepDict == null)
                    {
                        allOk = false;
                        stepResults.Add(new Dictionary<string, object>
                        {
                            ["index"] = i,
                            ["ok"] = false,
                            ["error"] = new Dictionary<string, object>
                            {
                                ["code"] = "INVALID_STEP",
                                ["message"] = "Batch step " + i + " must be a JSON object."
                            }
                        });
                        if (stopOnError) break;
                        continue;
                    }

                    var stepArgs = new JsonArgs(stepDict);
                    string stepOp = stepArgs.GetString("op", null) ?? stepArgs.GetString("operation", null);
                    string alias = stepArgs.GetString("as", null);
                    bool syncNow = stepArgs.GetBool("syncNow", false);
                    bool stepContinueOnError = stepArgs.GetBool("continueOnError", false);
                    var whenCond = stepArgs.GetArgs("when");

                    try
                    {
                        if (string.IsNullOrWhiteSpace(stepOp))
                            throw new BridgeException("INVALID_STEP", "Batch step " + i + " is missing 'op'.");

                        if (whenCond != null && !EvaluateWhenCondition(whenCond, aliases, out string skipReason))
                        {
                            stepSw.Stop();
                            completedCount++;
                            var skippedEntry = new Dictionary<string, object>
                            {
                                ["index"] = i,
                                ["op"] = stepOp.Trim().ToLowerInvariant(),
                                ["ok"] = true,
                                ["skipped"] = true,
                                ["skipReason"] = skipReason,
                                ["durationMs"] = Math.Round(stepSw.Elapsed.TotalMilliseconds, 2)
                            };
                            if (!string.IsNullOrWhiteSpace(alias))
                            {
                                skippedEntry["as"] = alias;
                                aliases[alias.Trim()] = new Dictionary<string, object> { ["skipped"] = true };
                            }
                            stepResults.Add(skippedEntry);
                            continue;
                        }

                        ParseOperation(stepOp, out string domain, out string action);
                        var handler = ResolveHandler(domain);

                        // Flush deferred working PMX before viewport capture, selection, plugin UI ops, or explicit syncNow
                        if (atomicUndo && ctx.HasPendingBatchCommit &&
                            (syncNow || IsViewCaptureOp(domain, action) || IsDirectSceneOp(domain, action) || NeedsLiveSceneFlush(domain, action)))
                        {
                            // Intermediate sync without pushing extra undo entries
                            FlushBatchSilentUndo(ctx);
                        }

                        var rawParams = stepArgs.GetDict("params") ?? new Dictionary<string, object>();
                        var resolvedParams = ResolveAliasDict(rawParams, aliases);
                        var paramArgs = new JsonArgs(resolvedParams);

                        var stepFold = FoldOptions.FromArgs(stepArgs.GetArgs("fold"), paramArgs);
                        ctx.Fold.Offset = stepFold.Offset;
                        ctx.Fold.Limit = stepFold.Limit;
                        ctx.Fold.Fields = stepFold.Fields;
                        ctx.Fold.Detail = stepFold.Detail;
                        ctx.Fold.MaxChars = stepFold.MaxChars;

                        object stepData = InvokeHandler(handler, domain, action, ctx, paramArgs);
                        stepData = ResponseShaper.Sanitize(stepData);

                        if (stepFold.Fields != null && stepFold.Fields.Length > 0)
                            stepData = ResponseShaper.ProjectData(stepData, stepFold.Fields);

                        if (!string.IsNullOrWhiteSpace(alias))
                            aliases[alias.Trim()] = stepData;

                        // If a step modified PE directly (e.g. file.open / model.undo), invalidate cached working PMX
                        if (atomicUndo && IsDirectSceneOp(domain, action))
                            ctx.InvalidateBatchPmx();

                        stepSw.Stop();
                        completedCount++;
                        var entry = new Dictionary<string, object>
                        {
                            ["index"] = i,
                            ["op"] = domain + "." + action,
                            ["ok"] = true,
                            ["durationMs"] = Math.Round(stepSw.Elapsed.TotalMilliseconds, 2),
                            ["data"] = stepData
                        };
                        if (!string.IsNullOrWhiteSpace(alias))
                            entry["as"] = alias;
                        stepResults.Add(entry);
                    }
                    catch (Exception stepEx)
                    {
                        stepSw.Stop();
                        allOk = false;
                        var errObj = ExtractError(stepEx);
                        var entry = new Dictionary<string, object>
                        {
                            ["index"] = i,
                            ["op"] = stepOp ?? "",
                            ["ok"] = false,
                            ["durationMs"] = Math.Round(stepSw.Elapsed.TotalMilliseconds, 2),
                            ["error"] = errObj
                        };
                        if (!string.IsNullOrWhiteSpace(alias))
                            entry["as"] = alias;
                        if (stepContinueOnError)
                        {
                            entry["continuedOnError"] = true;
                            stepResults.Add(entry);
                            continue;
                        }
                        stepResults.Add(entry);

                        if (stopOnError)
                            break;
                    }
                }

                // Commit once at end of atomic batch (single Undo step!)
                if (atomicUndo && ctx.HasPendingBatchCommit && (allOk || !stopOnError))
                {
                    ctx.FlushBatchCommit();
                }

                sw.Stop();
                double elapsedMs = sw.Elapsed.TotalMilliseconds;
                string firstErrorCode = null;
                if (!allOk)
                {
                    for (int i = 0; i < stepResults.Count; i++)
                    {
                        var sr = stepResults[i];
                        if (sr.TryGetValue("error", out object errObj) && errObj is IDictionary<string, object> errDict &&
                            errDict.TryGetValue("code", out object codeObj))
                        {
                            firstErrorCode = Convert.ToString(codeObj);
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(firstErrorCode))
                        firstErrorCode = "BATCH_ERROR";
                }
                NotifyOperationFinished(batchLabel, allOk, firstErrorCode, elapsedMs);

                var payload = new Dictionary<string, object>
                {
                    ["completedCount"] = completedCount,
                    ["totalCount"] = stepsList.Count,
                    ["atomicUndo"] = atomicUndo,
                    ["synced"] = ctx.Synced,
                    ["steps"] = stepResults
                };

                object shaped = ResponseShaper.EnforceMaxChars(payload, batchFold.MaxChars, out bool truncated, out string hint);
                var meta = new Dictionary<string, object>
                {
                    ["op"] = "batch",
                    ["durationMs"] = Math.Round(elapsedMs, 2),
                    ["synced"] = ctx.Synced,
                    ["atomicUndo"] = atomicUndo,
                    ["truncated"] = truncated
                };
                if (!string.IsNullOrEmpty(hint))
                    meta["hint"] = hint;

                return new Dictionary<string, object>
                {
                    ["id"] = id,
                    ["ok"] = allOk,
                    ["data"] = shaped,
                    ["meta"] = meta
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                NotifyOperationFinished(batchLabel, false, ExtractErrorCode(ex), sw.Elapsed.TotalMilliseconds);
                return BuildErrorEnvelope(id, "batch", sw.Elapsed.TotalMilliseconds, ex);
            }
        }

        private void FlushBatchSilentUndo(BridgeContext ctx)
        {
            ctx.RunOnUi(() =>
            {
                _host.Connector.Pmx.LockUndo();
                try
                {
                    ctx.FlushBatchCommit();
                }
                finally
                {
                    _host.Connector.Pmx.UnlockUndo();
                }
            });
        }

        private static bool IsViewCaptureOp(string domain, string action)
        {
            return string.Equals(domain, "view", StringComparison.OrdinalIgnoreCase) &&
                   (string.Equals(action, "capture", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(action, "capture_multiview", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsDirectSceneOp(string domain, string action)
        {
            if (string.Equals(domain, "file", StringComparison.OrdinalIgnoreCase))
                return action == "new" || action == "open" || action == "append" || action == "import";
            if (string.Equals(domain, "model", StringComparison.OrdinalIgnoreCase))
                return action == "undo" || action == "redo";
            if (string.Equals(domain, "plugin", StringComparison.OrdinalIgnoreCase))
                return action == "run" || action == "import_ext" || action == "click" || action == "ui_interact" || action == "surface_control";
            return false;
        }

        private static bool NeedsLiveSceneFlush(string domain, string action)
        {
            if (string.Equals(domain, "selection", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(domain, "plugin", StringComparison.OrdinalIgnoreCase))
                return action == "ui_open" || action == "set_value" || action == "preset_load" || action == "controls";
            return false;
        }

        private static bool EvaluateWhenCondition(JsonArgs whenCond, Dictionary<string, object> aliases, out string reason)
        {
            reason = null;
            string refExpr = whenCond.GetString("ref");
            if (string.IsNullOrWhiteSpace(refExpr))
                return true;

            string path = refExpr.Trim();
            if (path.StartsWith("$")) path = path.Substring(1);
            object val;
            try
            {
                val = LookupAliasPath(path, aliases);
            }
            catch
            {
                reason = "Reference '$" + path + "' not found";
                return false;
            }

            if (whenCond.ContainsKey("equals"))
            {
                object expected = whenCond.GetRaw("equals");
                if (!ConditionValuesEqual(val, expected))
                {
                    reason = "$" + path + " (" + Convert.ToString(val, CultureInfo.InvariantCulture) + ") != " + Convert.ToString(expected, CultureInfo.InvariantCulture);
                    return false;
                }
            }
            if (whenCond.ContainsKey("notEquals"))
            {
                object unexpected = whenCond.GetRaw("notEquals");
                if (ConditionValuesEqual(val, unexpected))
                {
                    reason = "$" + path + " == " + Convert.ToString(unexpected, CultureInfo.InvariantCulture);
                    return false;
                }
            }
            if (whenCond.Has("truthy"))
            {
                bool wantTruthy = whenCond.GetBool("truthy", true);
                bool isTruthy = IsTruthyValue(val);
                if (isTruthy != wantTruthy)
                {
                    reason = "$" + path + " truthy=" + isTruthy + " (expected " + wantTruthy + ")";
                    return false;
                }
            }
            return true;
        }

        private static bool ConditionValuesEqual(object a, object b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a is bool ba && JsonCodec.TryToBool(b, out bool bb)) return ba == bb;
            if (JsonCodec.TryToDouble(a, out double da) && JsonCodec.TryToDouble(b, out double db))
                return Math.Abs(da - db) < 1e-6;
            return string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTruthyValue(object v)
        {
            if (v == null) return false;
            if (v is bool b) return b;
            if (v is string s) return !string.IsNullOrEmpty(s);
            if (JsonCodec.TryToDouble(v, out double d)) return Math.Abs(d) > 1e-12;
            if (v is ICollection col) return col.Count > 0;
            return true;
        }

        private BridgeContext CreateContext(FoldOptions fold, bool inBatch, int port)
        {
            return new BridgeContext(_host, _mainForm, _modulePath, _reflection, _ui, fold, inBatch)
            {
                RegisteredDomains = RegisteredDomains,
                ServerStartedUtc = StartedAtUtc,
                ServerPort = port,
                BridgeVersion = BridgeVersion
            };
        }

        private static void ParseOperation(string op, out string domain, out string action)
        {
            var trimmed = op.Trim();
            int dot = trimmed.IndexOf('.');
            if (dot <= 0 || dot >= trimmed.Length - 1)
                throw new BridgeException("INVALID_OPERATION", "Operation must be formatted as '<domain>.<action>', got '" + op + "'.");
            domain = trimmed.Substring(0, dot).Trim().ToLowerInvariant();
            action = trimmed.Substring(dot + 1).Trim().ToLowerInvariant();
        }

        private IOperationHandler ResolveHandler(string domain)
        {
            if (!_handlers.TryGetValue(domain, out IOperationHandler handler) || handler == null)
                throw new BridgeException(
                    "UNKNOWN_DOMAIN",
                    "No handler registered for domain '" + domain + "'.",
                    new Dictionary<string, object> { ["registeredDomains"] = RegisteredDomains });
            return handler;
        }

        private static object InvokeHandler(IOperationHandler handler, string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            try
            {
                return handler.Handle(domain, action, ctx, args);
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                throw tie.InnerException;
            }
        }

        private static Dictionary<string, object> ResolveAliasDict(
            IDictionary<string, object> input,
            Dictionary<string, object> aliases)
        {
            var output = new Dictionary<string, object>(input.Count);
            foreach (var kv in input)
                output[kv.Key] = ResolveAliasValue(kv.Value, aliases);
            return output;
        }

        private static object ResolveAliasValue(object value, Dictionary<string, object> aliases)
        {
            if (value == null || aliases == null || aliases.Count == 0)
                return value;

            if (value is string s)
            {
                // Exact full reference: "$alias.path.to.field"
                if (s.Length > 1 && s[0] == '$' && s[1] != '{' && !s.Contains(" "))
                {
                    return LookupAliasPath(s.Substring(1), aliases);
                }

                // Interpolated reference(s): "prefix_${alias.field}_suffix"
                if (s.Contains("${"))
                {
                    return InlineAliasPattern.Replace(s, m =>
                    {
                        var resolved = LookupAliasPath(m.Groups[1].Value, aliases);
                        return resolved == null ? "" : Convert.ToString(resolved, CultureInfo.InvariantCulture);
                    });
                }

                return s;
            }

            if (value is IDictionary<string, object> dict)
                return ResolveAliasDict(dict, aliases);

            if (value is IList list)
            {
                var arr = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    arr.Add(ResolveAliasValue(list[i], aliases));
                return arr;
            }

            return value;
        }

        private static object LookupAliasPath(string path, Dictionary<string, object> aliases)
        {
            var parts = path.Split('.');
            if (parts.Length == 0 || !aliases.TryGetValue(parts[0], out object current))
                throw new BridgeException("INVALID_BATCH_REF", "Unknown batch step alias '$" + parts[0] + "' in reference '$" + path + "'.");

            for (int i = 1; i < parts.Length; i++)
            {
                if (current == null)
                    throw new BridgeException("INVALID_BATCH_REF", "Cannot traverse '" + parts[i] + "' on null in reference '$" + path + "'.");

                string seg = parts[i];
                if (current is IDictionary<string, object> dict)
                {
                    if (!TryGetCaseInsensitive(dict, seg, out current))
                        throw new BridgeException("INVALID_BATCH_REF", "Field '" + seg + "' not found in reference '$" + path + "'.");
                }
                else if (current is IList list && int.TryParse(seg, out int idx))
                {
                    if (idx < 0 || idx >= list.Count)
                        throw new BridgeException("INVALID_BATCH_REF", "Index " + idx + " out of range in reference '$" + path + "'.");
                    current = list[idx];
                }
                else
                {
                    throw new BridgeException("INVALID_BATCH_REF", "Cannot traverse '" + seg + "' in reference '$" + path + "'.");
                }
            }

            return current;
        }

        private static bool TryGetCaseInsensitive(IDictionary<string, object> dict, string key, out object value)
        {
            if (dict.TryGetValue(key, out value))
                return true;
            foreach (var kv in dict)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }
            value = null;
            return false;
        }

        private void NotifyOperationStarted(string opName)
        {
            try { OperationStarted?.Invoke(opName); } catch { }
        }

        private void NotifyOperationFinished(string opName, bool ok, string errorCode, double durationMs)
        {
            try { OperationFinished?.Invoke(opName, ok, errorCode, durationMs); } catch { }
        }

        private static string ExtractErrorCode(Exception ex)
        {
            if (ex is TargetInvocationException tie && tie.InnerException != null)
                ex = tie.InnerException;
            if (ex is BridgeException be && !string.IsNullOrWhiteSpace(be.Code))
                return be.Code;
            return "INTERNAL_ERROR";
        }

        private static Dictionary<string, object> BuildErrorEnvelope(string id, string op, double durationMs, Exception ex)
        {
            return new Dictionary<string, object>
            {
                ["id"] = id,
                ["ok"] = false,
                ["error"] = ExtractError(ex),
                ["meta"] = new Dictionary<string, object>
                {
                    ["op"] = op ?? "",
                    ["durationMs"] = Math.Round(durationMs, 2),
                    ["synced"] = false,
                    ["truncated"] = false
                }
            };
        }

        private static Dictionary<string, object> ExtractError(Exception ex)
        {
            if (ex is TargetInvocationException tie && tie.InnerException != null)
                ex = tie.InnerException;

            if (ex is BridgeException be)
            {
                return new Dictionary<string, object>
                {
                    ["code"] = be.Code,
                    ["message"] = be.Message,
                    ["details"] = ResponseShaper.Sanitize(be.Details)
                };
            }

            return new Dictionary<string, object>
            {
                ["code"] = "INTERNAL_ERROR",
                ["message"] = ex?.Message ?? "Unknown error",
                ["details"] = ex?.GetType().Name
            };
        }
    }
}
