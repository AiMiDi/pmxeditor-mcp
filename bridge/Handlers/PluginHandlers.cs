using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PEPlugin;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class PluginHandlers : IOperationHandler
    {
        public string[] Domains => new[] { "plugin" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "list": return HandleList(ctx, args);
                case "search": return HandleSearch(ctx, args);
                case "info": return HandleInfo(ctx, args);
                case "run": return HandleRun(ctx, args);
                case "import_ext": return HandleImportExt(ctx, args);
                case "export_ext": return HandleExportExt(ctx, args);
                case "check": return HandleCheck(ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'plugin." + action + "'.");
            }
        }

        private object HandleList(BridgeContext ctx, JsonArgs args)
        {
            string kind = (args.GetString("kind", "all") ?? "all").Trim().ToLowerInvariant();
            bool includeSelf = args.GetBool("includeSelf", false);

            return ctx.RunOnUi(() =>
            {
                var all = CollectPlugins(ctx, kind, includeSelf);
                var result = ResponseShaper.Paginate(all, ctx.Fold, (p, i) => p.ToDict(), "plugin");
                result["kind"] = kind;
                return result;
            });
        }

        private object HandleSearch(BridgeContext ctx, JsonArgs args)
        {
            string query = args.RequireString("query");
            string kind = (args.GetString("kind", "all") ?? "all").Trim().ToLowerInvariant();
            bool includeSelf = args.GetBool("includeSelf", false);

            Regex rx = null;
            try { rx = new Regex(query, RegexOptions.IgnoreCase); }
            catch { rx = null; }

            return ctx.RunOnUi(() =>
            {
                var all = CollectPlugins(ctx, kind, includeSelf);
                var matched = new List<PluginRecord>();
                for (int i = 0; i < all.Count; i++)
                {
                    var p = all[i];
                    if (MatchesQuery(p, query, rx))
                        matched.Add(p);
                }

                var result = ResponseShaper.Paginate(matched, ctx.Fold, (p, i) => p.ToDict(), "plugin");
                result["query"] = query;
                result["kind"] = kind;
                return result;
            });
        }

        private object HandleInfo(BridgeContext ctx, JsonArgs args)
        {
            object target = args.GetRaw("target");
            if (target == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'target'.");
            string kind = args.GetString("kind");

            return ctx.RunOnUi(() =>
            {
                var all = CollectPlugins(ctx, "all", true);
                var found = ResolvePlugin(all, target, kind);
                return found.ToDict();
            });
        }

        private object HandleRun(BridgeContext ctx, JsonArgs args)
        {
            object target = args.GetRaw("target");
            if (target == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'target'.");
            string kind = args.GetString("kind");
            bool isAsync = args.GetBool("async", false);
            int timeoutMs = Math.Max(1000, args.GetInt("timeoutMs", 15000));

            PluginRecord chosen = ctx.RunOnUi(() =>
            {
                var all = CollectPlugins(ctx, "all", true);
                return ResolvePlugin(all, target, kind);
            });

            if (chosen.IsSelf)
            {
                throw new BridgeException(
                    "SELF_INVOCATION_BLOCKED",
                    "Refusing to invoke PmxAgentBridge itself (" + chosen.Id + ").");
            }

            if (chosen.Kind != "pe" && chosen.Kind != "c")
            {
                throw new BridgeException(
                    "INVALID_PLUGIN_KIND",
                    "Plugin '" + chosen.Id + "' is of kind '" + chosen.Kind + "'. Use plugin.import_ext, plugin.export_ext, or plugin.check instead.");
            }

            if (isAsync)
            {
                ctx.BeginOnUi(() =>
                {
                    if (chosen.Kind == "pe")
                        ctx.Connector.System.RunPlugin(chosen.Index);
                    else
                        ctx.Connector.System.RunCPlugin(chosen.Index);
                });

                return new Dictionary<string, object>
                {
                    ["invoked"] = true,
                    ["async"] = true,
                    ["plugin"] = chosen.ToDict(),
                    ["openedWindows"] = new List<object>()
                };
            }

            return ctx.RunOnUi(() =>
            {
                var before = new HashSet<Form>(ReferenceEqualityComparer<Form>.Instance);
                for (int i = 0; i < Application.OpenForms.Count; i++)
                {
                    var f = Application.OpenForms[i];
                    if (f != null && !f.IsDisposed) before.Add(f);
                }

                if (chosen.Kind == "pe")
                    ctx.Connector.System.RunPlugin(chosen.Index);
                else
                    ctx.Connector.System.RunCPlugin(chosen.Index);

                ctx.InvalidateBatchPmx();

                var opened = new List<Dictionary<string, object>>();
                for (int i = 0; i < Application.OpenForms.Count; i++)
                {
                    var f = Application.OpenForms[i];
                    if (f == null || f.IsDisposed || before.Contains(f)) continue;
                    opened.Add(new Dictionary<string, object>
                    {
                        ["title"] = f.Text ?? "",
                        ["typeName"] = f.GetType().FullName,
                        ["visible"] = f.Visible
                    });
                }

                return new Dictionary<string, object>
                {
                    ["invoked"] = true,
                    ["async"] = false,
                    ["plugin"] = chosen.ToDict(),
                    ["openedWindows"] = opened
                };
            }, timeoutMs);
        }

        private object HandleImportExt(BridgeContext ctx, JsonArgs args)
        {
            string path = args.RequireString("path");
            if (!File.Exists(path))
                throw new BridgeException("FILE_NOT_FOUND", "Import file does not exist: " + path);

            string ext = args.GetString("ext");
            if (string.IsNullOrWhiteSpace(ext))
                ext = Path.GetExtension(path);
            if (string.IsNullOrWhiteSpace(ext))
                throw new BridgeException("INVALID_PARAMS", "Could not determine file extension; pass 'ext' explicitly.");

            string dotExt = ext.StartsWith(".") ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
            string bareExt = dotExt.TrimStart('.');

            return ctx.RunOnUi(() =>
            {
                string useExt = ctx.Reflection.CanImportExt(ctx.MainForm, dotExt)
                    ? dotExt
                    : (ctx.Reflection.CanImportExt(ctx.MainForm, bareExt) ? bareExt : dotExt);

                IPXPmx imported = ctx.Reflection.ImportAtExt(ctx.MainForm, useExt, path);
                if (imported == null)
                    throw new BridgeException("IMPORT_FAILED", "No import plugin handled extension '" + dotExt + "' or import returned null.");

                ctx.CommitPmx(imported, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
                return new Dictionary<string, object>
                {
                    ["imported"] = true,
                    ["path"] = path,
                    ["ext"] = dotExt,
                    ["vertices"] = imported.Vertex.Count,
                    ["materials"] = imported.Material.Count,
                    ["bones"] = imported.Bone.Count
                };
            }, 30000);
        }

        private object HandleExportExt(BridgeContext ctx, JsonArgs args)
        {
            string path = args.RequireString("path");
            string ext = args.GetString("ext");
            if (string.IsNullOrWhiteSpace(ext))
                ext = Path.GetExtension(path);
            if (string.IsNullOrWhiteSpace(ext))
                throw new BridgeException("INVALID_PARAMS", "Could not determine file extension; pass 'ext' explicitly.");

            string dotExt = ext.StartsWith(".") ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
            string bareExt = dotExt.TrimStart('.');

            return ctx.RunOnUi(() =>
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var pmx = ctx.GetWorkingPmx();
                string useExt = ctx.Reflection.CanExportExt(ctx.MainForm, dotExt)
                    ? dotExt
                    : (ctx.Reflection.CanExportExt(ctx.MainForm, bareExt) ? bareExt : dotExt);

                bool ok = ctx.Reflection.ExportAtExt(ctx.MainForm, useExt, pmx, path);
                if (!ok)
                    throw new BridgeException("EXPORT_FAILED", "No export plugin handled extension '" + dotExt + "' or export failed.");

                long sizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0;
                return new Dictionary<string, object>
                {
                    ["exported"] = true,
                    ["path"] = path,
                    ["ext"] = dotExt,
                    ["sizeBytes"] = sizeBytes
                };
            }, 30000);
        }

        private object HandleCheck(BridgeContext ctx, JsonArgs args)
        {
            string filter = args.GetString("filter");
            bool includeOk = args.GetBool("includeOk", false);
            bool includeWarn = args.GetBool("includeWarn", true);
            bool includeError = args.GetBool("includeError", true);

            return ctx.RunOnUi(() =>
            {
                var checkers = ctx.Reflection.GetCheckerPlugins(ctx.MainForm);
                string rawText = ctx.Reflection.RunPluginCheckers(ctx.MainForm, includeOk, includeWarn, includeError) ?? "";

                var items = new List<Dictionary<string, object>>();
                var lines = rawText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrEmpty(line)) continue;
                    if (!string.IsNullOrWhiteSpace(filter) &&
                        line.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    string sev = "info";
                    if (line.StartsWith("×") || line.IndexOf("[×]", StringComparison.Ordinal) >= 0) sev = "error";
                    else if (line.StartsWith("△") || line.IndexOf("[△]", StringComparison.Ordinal) >= 0) sev = "warning";
                    else if (line.StartsWith("○") || line.IndexOf("[○]", StringComparison.Ordinal) >= 0) sev = "ok";

                    items.Add(new Dictionary<string, object>
                    {
                        ["severity"] = sev,
                        ["text"] = line
                    });
                }

                return new Dictionary<string, object>
                {
                    ["checkerCount"] = checkers.Count,
                    ["checkers"] = checkers,
                    ["resultCount"] = items.Count,
                    ["results"] = items,
                    ["rawText"] = rawText
                };
            });
        }

        // =====================================================================
        // Plugin Enumeration & Matching
        // =====================================================================

        private sealed class PluginRecord
        {
            public string Id;
            public string Kind;
            public int Index;
            public string MenuText;
            public string CleanMenuText;
            public string Name;
            public string Version;
            public string Description;
            public string AssemblyPath;
            public string RelativePath;
            public string ClassName;
            public string Ext;
            public string Caption;
            public bool Bootup;
            public bool RegisterMenu;
            public bool IsSelf;

            public Dictionary<string, object> ToDict()
            {
                var d = new Dictionary<string, object>
                {
                    ["id"] = Id,
                    ["kind"] = Kind,
                    ["index"] = Index,
                    ["menuText"] = MenuText ?? "",
                    ["cleanMenuText"] = CleanMenuText ?? "",
                    ["name"] = Name ?? "",
                    ["version"] = Version ?? "",
                    ["description"] = Description ?? "",
                    ["relativePath"] = RelativePath ?? "",
                    ["className"] = ClassName ?? "",
                    ["bootup"] = Bootup,
                    ["registerMenu"] = RegisterMenu,
                    ["isSelf"] = IsSelf
                };
                if (!string.IsNullOrEmpty(Ext)) d["ext"] = Ext;
                if (!string.IsNullOrEmpty(Caption)) d["caption"] = Caption;
                return d;
            }
        }

        private static List<PluginRecord> CollectPlugins(BridgeContext ctx, string kindFilter, bool includeSelf)
        {
            var list = new List<PluginRecord>();
            var sys = ctx.Connector.System;
            string pluginRoot = sys?.DefaultPluginFolderPath ?? "";
            string selfPath = ctx.ModulePath ?? "";

            // 1. PE Plugins
            if (kindFilter == "all" || kindFilter == "pe")
            {
                int count = sys.RegisteredPluginCount;
                for (int i = 0; i < count; i++)
                {
                    var info = sys.GetPluginInfo(i);
                    if (info == null) continue;
                    var rec = FromRegisteredInfo("pe", i, info, pluginRoot, selfPath);
                    if (!includeSelf && rec.IsSelf) continue;
                    list.Add(rec);
                }
            }

            // 2. C-Plugins
            if (kindFilter == "all" || kindFilter == "c")
            {
                int count = sys.RegisteredCPluginCount;
                for (int i = 0; i < count; i++)
                {
                    var info = sys.GetCPluginInfo(i);
                    if (info == null) continue;
                    var rec = FromRegisteredInfo("c", i, info, pluginRoot, selfPath);
                    if (!includeSelf && rec.IsSelf) continue;
                    list.Add(rec);
                }
            }

            // 3. Import Plugins
            if (kindFilter == "all" || kindFilter == "import")
            {
                var imports = ctx.Reflection.GetImportPlugins(ctx.MainForm);
                for (int i = 0; i < imports.Count; i++)
                    list.Add(FromReflectionDict(imports[i], pluginRoot, selfPath));
            }

            // 4. Export Plugins
            if (kindFilter == "all" || kindFilter == "export")
            {
                var exports = ctx.Reflection.GetExportPlugins(ctx.MainForm);
                for (int i = 0; i < exports.Count; i++)
                    list.Add(FromReflectionDict(exports[i], pluginRoot, selfPath));
            }

            // 5. Checker Plugins
            if (kindFilter == "all" || kindFilter == "checker")
            {
                var checkers = ctx.Reflection.GetCheckerPlugins(ctx.MainForm);
                for (int i = 0; i < checkers.Count; i++)
                    list.Add(FromReflectionDict(checkers[i], pluginRoot, selfPath));
            }

            return list;
        }

        private static PluginRecord FromRegisteredInfo(string kind, int index, IPERegisteredPluginInfo info, string pluginRoot, string selfPath)
        {
            string menuText = info.Option?.RegisterMenuText ?? "";
            string asmPath = info.AssemblyPath ?? "";
            string className = info.ClassName ?? "";
            bool isSelf = IsSelfPlugin(asmPath, className, selfPath);

            return new PluginRecord
            {
                Id = kind + ":" + index,
                Kind = kind,
                Index = index,
                MenuText = menuText,
                CleanMenuText = MetaFileModelHandlers.CleanMenuText(menuText),
                Name = info.Name ?? "",
                Version = info.Version ?? "",
                Description = info.Description ?? "",
                AssemblyPath = asmPath,
                RelativePath = MakeRelative(asmPath, pluginRoot),
                ClassName = className,
                Bootup = info.Option?.Bootup ?? false,
                RegisterMenu = info.Option?.RegisterMenu ?? false,
                IsSelf = isSelf
            };
        }

        private static PluginRecord FromReflectionDict(Dictionary<string, object> d, string pluginRoot, string selfPath)
        {
            string Str(string k) => d.TryGetValue(k, out object v) && v != null ? v.ToString() : "";
            int idx = d.TryGetValue("index", out object iv) && JsonCodec.TryToInt(iv, out int n) ? n : 0;
            string asmPath = Str("assemblyPath");
            string className = Str("className");
            string menuText = Str("menuText");
            if (string.IsNullOrEmpty(menuText)) menuText = Str("name");

            return new PluginRecord
            {
                Id = Str("id"),
                Kind = Str("kind"),
                Index = idx,
                MenuText = menuText,
                CleanMenuText = MetaFileModelHandlers.CleanMenuText(menuText),
                Name = Str("name"),
                Version = Str("version"),
                Description = Str("description"),
                AssemblyPath = asmPath,
                RelativePath = MakeRelative(asmPath, pluginRoot),
                ClassName = className,
                Ext = Str("ext"),
                Caption = Str("caption"),
                Bootup = false,
                RegisterMenu = false,
                IsSelf = IsSelfPlugin(asmPath, className, selfPath)
            };
        }

        private static bool IsSelfPlugin(string asmPath, string className, string selfPath)
        {
            if (!string.IsNullOrEmpty(className) &&
                className.StartsWith("PmxAgentBridge.", StringComparison.OrdinalIgnoreCase))
                return true;

            if (!string.IsNullOrEmpty(selfPath) && !string.IsNullOrEmpty(asmPath))
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(asmPath), Path.GetFullPath(selfPath), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(asmPath) &&
                string.Equals(Path.GetFileName(asmPath), "PmxAgentBridge.dll", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static string MakeRelative(string fullPath, string rootDir)
        {
            if (string.IsNullOrEmpty(fullPath)) return "";
            if (string.IsNullOrEmpty(rootDir)) return fullPath;
            try
            {
                string normFull = Path.GetFullPath(fullPath);
                string normRoot = Path.GetFullPath(rootDir).TrimEnd('\\', '/') + "\\";
                if (normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                    return normFull.Substring(normRoot.Length);
            }
            catch { }
            return fullPath;
        }

        private static bool MatchesQuery(PluginRecord p, string query, Regex rx)
        {
            string[] fields = { p.Id, p.MenuText, p.CleanMenuText, p.Name, p.Description, p.RelativePath, p.ClassName, p.Ext, p.Caption };
            for (int i = 0; i < fields.Length; i++)
            {
                string f = fields[i];
                if (string.IsNullOrEmpty(f)) continue;
                if (f.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (rx != null && rx.IsMatch(f)) return true;
            }
            return false;
        }

        private static PluginRecord ResolvePlugin(List<PluginRecord> all, object target, string kindHint)
        {
            string kind = string.IsNullOrWhiteSpace(kindHint) ? null : kindHint.Trim().ToLowerInvariant();

            // 1. Plain integer target with kind
            if (!(target is string) && JsonCodec.TryToInt(target, out int numIdx))
            {
                string useKind = kind ?? "pe";
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Kind == useKind && all[i].Index == numIdx)
                        return all[i];
                }
                throw new BridgeException("NOT_FOUND", "Plugin " + useKind + ":" + numIdx + " not found.");
            }

            string str = target.ToString().Trim();
            if (string.IsNullOrEmpty(str))
                throw new BridgeException("INVALID_PARAMS", "Empty plugin target.");

            // 2. Exact composite ID (e.g. "pe:12", "c:3")
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Id, str, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            }

            // 3. Numeric string with kind hint
            if (JsonCodec.TryToInt(str, out int parsedIdx))
            {
                string useKind = kind ?? "pe";
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Kind == useKind && all[i].Index == parsedIdx)
                        return all[i];
                }
            }

            string cleanStr = MetaFileModelHandlers.CleanMenuText(str);

            // 4. Exact match on cleanMenuText / menuText / relativePath / className
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (kind != null && p.Kind != kind) continue;
                if (string.Equals(p.CleanMenuText, cleanStr, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.MenuText, str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.RelativePath, str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.ClassName, str, StringComparison.OrdinalIgnoreCase))
                    return p;
            }

            // 5. Substring match on cleanMenuText / relativePath / name / className
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (kind != null && p.Kind != kind) continue;
                if ((!string.IsNullOrEmpty(p.CleanMenuText) && p.CleanMenuText.IndexOf(cleanStr, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.RelativePath) && p.RelativePath.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.Name) && p.Name.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.ClassName) && p.ClassName.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0))
                    return p;
            }

            throw new BridgeException("NOT_FOUND", "Could not find installed plugin matching '" + str + "'.");
        }
    }
}
