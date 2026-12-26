using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class MetaFileModelHandlers : IOperationHandler
    {
        private static readonly string[] TabNames =
        {
            "info", "vertex", "face", "material", "bone", "morph", "display", "body", "joint", "softbody"
        };

        private static readonly Regex MnemonicRegex = new Regex(@"\(&[A-Za-z0-9]\)", RegexOptions.Compiled);

        public string[] Domains => new[] { "meta", "file", "model", "ui" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "meta": return HandleMeta(action, ctx, args);
                case "file": return HandleFile(action, ctx, args);
                case "model": return HandleModel(action, ctx, args);
                case "ui": return HandleUi(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "Unsupported domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // meta.*
        // =====================================================================

        private object HandleMeta(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "ping":
                    return new Dictionary<string, object>
                    {
                        ["pong"] = true,
                        ["timestampUtc"] = DateTime.UtcNow.ToString("o")
                    };

                case "status":
                {
                    int probeTimeoutMs = Math.Max(500, Math.Min(15000, args.GetInt("timeoutMs", 2500)));
                    long uptimeMs = ctx.ServerStartedUtc != default(DateTime)
                        ? (long)(DateTime.UtcNow - ctx.ServerStartedUtc).TotalMilliseconds
                        : 0;
                    string peName = ctx.Host?.Name ?? "PmxEditor";
                    string peVersion = ctx.Host?.Version ?? "";

                    try
                    {
                        return ctx.RunOnUi(() =>
                        {
                            bool? isDirty = ctx.Reflection.GetIsDirty(ctx.MainForm);
                            bool? isSaved = isDirty.HasValue ? (bool?)(!isDirty.Value) : null;
                            string currentPath = ctx.Connector?.Pmx?.CurrentPath ?? "";
                            int? undoCount = ctx.Connector?.Form != null ? (int?)ctx.Connector.Form.UndoCount : null;
                            int? redoCount = ctx.Connector?.Form != null ? (int?)ctx.Connector.Form.RedoCount : null;

                            return new Dictionary<string, object>
                            {
                                ["ok"] = true,
                                ["bridgeVersion"] = ctx.BridgeVersion ?? "1.0.0",
                                ["peName"] = peName,
                                ["peVersion"] = peVersion,
                                ["arch"] = Environment.Is64BitProcess ? "x64" : "x86",
                                ["pid"] = Process.GetCurrentProcess().Id,
                                ["port"] = ctx.ServerPort,
                                ["currentFile"] = currentPath,
                                ["filePath"] = currentPath,
                                ["dirty"] = isDirty,
                                ["isSaved"] = isSaved,
                                ["uiResponsive"] = true,
                                ["uiBusy"] = false,
                                ["busyReason"] = null,
                                ["undoCount"] = undoCount,
                                ["redoCount"] = redoCount,
                                ["uptimeMs"] = uptimeMs,
                                ["domainsCount"] = ctx.RegisteredDomains?.Length ?? 0
                            };
                        }, probeTimeoutMs);
                    }
                    catch (BridgeException be) when (
                        string.Equals(be.Code, "UI_TIMEOUT", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(be.Code, "UI_BUSY", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(be.Code, "UI_UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
                    {
                        return new Dictionary<string, object>
                        {
                            ["ok"] = true,
                            ["bridgeVersion"] = ctx.BridgeVersion ?? "1.0.0",
                            ["peName"] = peName,
                            ["peVersion"] = peVersion,
                            ["arch"] = Environment.Is64BitProcess ? "x64" : "x86",
                            ["pid"] = Process.GetCurrentProcess().Id,
                            ["port"] = ctx.ServerPort,
                            ["currentFile"] = null,
                            ["filePath"] = null,
                            ["dirty"] = null,
                            ["isSaved"] = null,
                            ["uiResponsive"] = false,
                            ["uiBusy"] = true,
                            ["busyReason"] = be.Message,
                            ["undoCount"] = null,
                            ["redoCount"] = null,
                            ["uptimeMs"] = uptimeMs,
                            ["domainsCount"] = ctx.RegisteredDomains?.Length ?? 0
                        };
                    }
                }

                case "capabilities":
                    return ctx.RunOnUi(() => new Dictionary<string, object>
                    {
                        ["bridgeVersion"] = ctx.BridgeVersion ?? "1.0.0",
                        ["peName"] = ctx.Host?.Name ?? "PmxEditor",
                        ["peVersion"] = ctx.Host?.Version ?? "",
                        ["arch"] = Environment.Is64BitProcess ? "x64" : "x86",
                        ["domains"] = ctx.RegisteredDomains ?? new string[0],
                        ["features"] = new Dictionary<string, object>
                        {
                            ["atomicBatch"] = true,
                            ["refSubstitution"] = true,
                            ["gpuCapture"] = true,
                            ["multiviewCapture"] = true,
                            ["splitPaneCapture"] = true,
                            ["pluginOrchestration"] = true,
                            ["pluginUiAutomation"] = true,
                            ["pluginPresets"] = true,
                            ["querySuite"] = new[] { "L0", "L1", "L2", "L3" },
                            ["pmxAnalyzeData"] = true
                        },
                        ["enabledPluginAdapters"] = PluginUiAutomation.GetEnabledAdaptersSummary(ctx)
                    });

                case "windows":
                {
                    bool includeHidden = args.GetBool("includeHidden", false);
                    return ctx.RunOnUi(() =>
                    {
                        var list = EnumerateWindows(ctx, includeHidden);
                        return new Dictionary<string, object>
                        {
                            ["count"] = list.Count,
                            ["windows"] = list
                        };
                    });
                }

                case "wait":
                {
                    int ms = Math.Max(10, Math.Min(30000, args.GetInt("ms", 200)));
                    System.Threading.Thread.Sleep(ms);
                    return new Dictionary<string, object>
                    {
                        ["waited"] = true,
                        ["ms"] = ms
                    };
                }

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'meta." + action + "'.");
            }
        }

        // =====================================================================
        // file.*
        // =====================================================================

        private object HandleFile(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "new":
                {
                    bool force = args.GetBool("force", false);
                    return ctx.RunOnUi(() =>
                    {
                        bool? isSaved = ctx.Reflection.GetIsSaved(ctx.MainForm);
                        if (!force && isSaved.HasValue && !isSaved.Value)
                        {
                            throw new BridgeException(
                                "UNSAVED_CHANGES",
                                "Active model has unsaved modifications. Pass force=true to discard changes and create a new model.");
                        }

                        ctx.Connector.Form.InitializePMX();
                        ctx.InvalidateBatchPmx();
                        ModelSync.RefreshView(ctx.Connector, ModelRefreshKind.All);
                        return new Dictionary<string, object>
                        {
                            ["initialized"] = true,
                            ["path"] = ctx.Connector.Pmx.CurrentPath ?? ""
                        };
                    });
                }

                case "open":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "File does not exist: " + path);

                    return ctx.RunOnUi(() =>
                    {
                        string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                        bool ok;
                        if (ext == ".pmx")
                            ok = ctx.Connector.Form.OpenPMXFile(path);
                        else if (ext == ".pmd")
                            ok = ctx.Connector.Form.OpenPMDFile(path);
                        else if (ext == ".x")
                            ok = ctx.Connector.Form.ImportXFile(path);
                        else
                            ok = ctx.Reflection.OpenFile(ctx.MainForm, path);

                        ctx.InvalidateBatchPmx();
                        if (ok)
                            ModelSync.RefreshView(ctx.Connector, ModelRefreshKind.All);

                        return new Dictionary<string, object>
                        {
                            ["opened"] = ok,
                            ["path"] = ctx.Connector.Pmx.CurrentPath ?? path
                        };
                    }, 30000);
                }

                case "save":
                {
                    string path = args.GetString("path");
                    float? version = args.GetNullableFloat("version");

                    return ctx.RunOnUi(() =>
                    {
                        if (string.IsNullOrWhiteSpace(path))
                            path = ctx.Connector.Pmx.CurrentPath;
                        if (string.IsNullOrWhiteSpace(path))
                            throw new BridgeException("INVALID_PARAMS", "No current file path set. Provide an explicit 'path' parameter.");

                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);

                        if (version.HasValue)
                        {
                            var pmx = ctx.Connector.Pmx.GetCurrentState();
                            pmx.Header.Version = version.Value;
                            ModelSync.Commit(ctx.Connector, pmx, PmxUpdateObject.Header, null, UpdateObject.Header, ModelRefreshKind.None);
                        }

                        string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                        if (ext == ".pmd")
                            ctx.Connector.Form.SavePMDFile(path);
                        else
                            ctx.Connector.Form.SavePMXFile(path);

                        if (string.IsNullOrEmpty(ctx.Connector.Pmx.CurrentPath) && ext == ".pmx")
                            ctx.Connector.Pmx.CurrentPath = path;

                        // Connector.Form.SavePMXFile only calls m_pmx.ToFile(path); sync PmxForm's
                        // UndoCountOnSave/IsCutDown/IsSaved so IsEditValue (dirty) resets to false.
                        ctx.Reflection.MarkSaved(ctx.MainForm);

                        long sizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0;
                        return new Dictionary<string, object>
                        {
                            ["saved"] = true,
                            ["path"] = path,
                            ["sizeBytes"] = sizeBytes
                        };
                    }, 30000);
                }

                case "append":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "File does not exist: " + path);

                    bool mergeSameBones = args.Has("mergeSameBones")
                        ? args.GetBool("mergeSameBones", true)
                        : args.GetBool("mergeBone", true);
                    float scale = args.GetFloat("scale", 1f);
                    bool fixEdge = args.GetBool("fixEdge", false);
                    bool emiAmb = args.GetBool("emiAmb", false);
                    bool autoBone = args.GetBool("autoBone", true);
                    bool calcBonePos = args.GetBool("calcBonePos", false);

                    return ctx.RunOnUi(() =>
                    {
                        bool ok = ctx.Reflection.JoinFile(ctx.MainForm, path, scale, fixEdge, emiAmb, autoBone, calcBonePos, mergeSameBones);
                        if (!ok)
                        {
                            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                            if (ext == ".pmd")
                                ok = ctx.Connector.Form.AppendPMDFile(path);
                            else if (ext == ".x")
                                ok = ctx.Connector.Form.AppendXFile(path);
                        }
                        if (!ok)
                            throw new BridgeException("OPERATION_FAILED", "Could not append file '" + path + "' via PmxEditor.");

                        ctx.InvalidateBatchPmx();
                        ModelSync.RefreshListAndView(ctx.Connector, UpdateObject.All, ModelRefreshKind.All);
                        return new Dictionary<string, object>
                        {
                            ["appended"] = true,
                            ["path"] = path,
                            ["mergeSameBones"] = mergeSameBones
                        };
                    }, 30000);
                }

                case "import":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "File does not exist: " + path);

                    string mode = (args.GetString("mode", "replace") ?? "replace").ToLowerInvariant();
                    if (mode == "append")
                    {
                        return HandleFile("append", ctx, args);
                    }

                    return ctx.RunOnUi(() =>
                    {
                        string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                        bool ok = false;

                        if (ext == ".pmx")
                            ok = ctx.Connector.Form.OpenPMXFile(path);
                        else if (ext == ".pmd")
                            ok = ctx.Connector.Form.OpenPMDFile(path);
                        else if (ext == ".x")
                            ok = ctx.Connector.Form.ImportXFile(path);
                        else
                        {
                            ok = ctx.Reflection.OpenFile(ctx.MainForm, path);
                            if (!ok && ctx.Reflection.CanImportExt(ctx.MainForm, ext))
                            {
                                var imported = ctx.Reflection.ImportAtExt(ctx.MainForm, ext, path);
                                if (imported != null)
                                {
                                    ModelSync.Commit(ctx.Connector, imported, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
                                    ok = true;
                                }
                            }
                        }

                        ctx.InvalidateBatchPmx();
                        if (ok)
                            ModelSync.RefreshView(ctx.Connector, ModelRefreshKind.All);

                        return new Dictionary<string, object>
                        {
                            ["imported"] = ok,
                            ["path"] = path,
                            ["mode"] = mode
                        };
                    }, 30000);
                }

                case "export":
                {
                    string path = args.RequireString("path");
                    string format = args.GetString("format");
                    string ext = !string.IsNullOrWhiteSpace(format)
                        ? (format.StartsWith(".") ? format.ToLowerInvariant() : "." + format.ToLowerInvariant())
                        : (Path.GetExtension(path) ?? "").ToLowerInvariant();

                    return ctx.RunOnUi(() =>
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);

                        bool ok = false;
                        if (ext == ".pmx")
                        {
                            ctx.Connector.Form.SavePMXFile(path);
                            ok = true;
                        }
                        else if (ext == ".pmd")
                        {
                            ctx.Connector.Form.SavePMDFile(path);
                            ok = true;
                        }
                        else if (!string.IsNullOrEmpty(ext) && ctx.Reflection.CanExportExt(ctx.MainForm, ext))
                        {
                            var pmx = ctx.Connector.Pmx.GetCurrentState();
                            ok = ctx.Reflection.ExportAtExt(ctx.MainForm, ext, pmx, path);
                        }
                        else
                        {
                            ok = ctx.Reflection.ExportFile(ctx.MainForm, path);
                        }

                        if (!ok)
                            throw new BridgeException("EXPORT_FAILED", "No exporter available or export failed for '" + path + "'.");

                        long sizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0;
                        return new Dictionary<string, object>
                        {
                            ["exported"] = true,
                            ["path"] = path,
                            ["format"] = ext.TrimStart('.'),
                            ["sizeBytes"] = sizeBytes
                        };
                    }, 30000);
                }

                case "save_material_names":
                {
                    string path = args.GetString("path");
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var lines = new List<string>(pmx.Material.Count);
                        for (int i = 0; i < pmx.Material.Count; i++)
                        {
                            lines.Add(i + ": " + (pmx.Material[i].Name ?? ""));
                        }

                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            string dir = Path.GetDirectoryName(path);
                            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                                Directory.CreateDirectory(dir);
                            ctx.Connector.Form.SaveMaterialName(path);
                        }

                        return new Dictionary<string, object>
                        {
                            ["count"] = lines.Count,
                            ["path"] = path,
                            ["lines"] = lines,
                            ["text"] = string.Join(Environment.NewLine, lines)
                        };
                    });
                }

                case "backup_snapshot":
                {
                    string dir = args.GetString("dir");
                    string label = args.GetString("label", "snapshot");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        string currentPath = ctx.Connector.Pmx.CurrentPath ?? pmx.FilePath ?? "";
                        if (string.IsNullOrWhiteSpace(dir))
                        {
                            string hostDir = Path.GetDirectoryName(ctx.Connector.System.HostApplicationPath ?? "");
                            dir = !string.IsNullOrEmpty(hostDir)
                                ? Path.Combine(hostDir, "Backup")
                                : Path.GetTempPath();
                        }

                        if (!Directory.Exists(dir))
                            Directory.CreateDirectory(dir);

                        string baseName = !string.IsNullOrWhiteSpace(currentPath)
                            ? Path.GetFileNameWithoutExtension(currentPath)
                            : (!string.IsNullOrWhiteSpace(pmx.ModelInfo?.ModelName) ? pmx.ModelInfo.ModelName : "model");

                        baseName = SanitizeFileName(baseName);
                        string safeLabel = SanitizeFileName(label);
                        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        string fileName = string.IsNullOrEmpty(safeLabel)
                            ? baseName + "_" + stamp + ".pmx"
                            : baseName + "_" + safeLabel + "_" + stamp + ".pmx";
                        string outPath = Path.Combine(dir, fileName);

                        pmx.ToFile(outPath);
                        long sizeBytes = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;

                        return new Dictionary<string, object>
                        {
                            ["backupPath"] = outPath,
                            ["sizeBytes"] = sizeBytes,
                            ["activePath"] = currentPath
                        };
                    }, 30000);
                }

                case "get_path":
                    return ctx.RunOnUi(() =>
                    {
                        if (ctx.Connector?.Pmx == null)
                            throw new BridgeException("UI_UNAVAILABLE", "PmxEditor PMX connector is not available.");
                        string path = ctx.Connector.Pmx.CurrentPath ?? "";
                        return new Dictionary<string, object>
                        {
                            ["path"] = path,
                            ["directory"] = string.IsNullOrEmpty(path) ? "" : (Path.GetDirectoryName(path) ?? ""),
                            ["fileName"] = string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path),
                            ["exists"] = !string.IsNullOrEmpty(path) && File.Exists(path)
                        };
                    });

                case "is_dirty":
                    return ctx.RunOnUi(() =>
                    {
                        if (ctx.Connector?.Form == null)
                            throw new BridgeException("UI_UNAVAILABLE", "PmxEditor form connector is not available.");
                        bool? isDirty = ctx.Reflection.GetIsDirty(ctx.MainForm);
                        bool? isSaved = isDirty.HasValue ? (bool?)(!isDirty.Value) : null;
                        int? undoOnSave = ctx.Reflection.GetUndoCountOnSave(ctx.MainForm);
                        int undoCount = ctx.Connector.Form.UndoCount;
                        int redoCount = ctx.Connector.Form.RedoCount;
                        return new Dictionary<string, object>
                        {
                            ["dirty"] = isDirty,
                            ["isSaved"] = isSaved,
                            ["undoCount"] = undoCount,
                            ["redoCount"] = redoCount,
                            ["undoCountOnSave"] = undoOnSave
                        };
                    });

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'file." + action + "'.");
            }
        }

        // =====================================================================
        // model.*
        // =====================================================================

        private object HandleModel(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "get_info":
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var info = pmx.ModelInfo;
                        return new Dictionary<string, object>
                        {
                            ["name"] = info?.ModelName ?? "",
                            ["nameE"] = info?.ModelNameE ?? "",
                            ["comment"] = info?.Comment ?? "",
                            ["commentE"] = info?.CommentE ?? ""
                        };
                    });

                case "set_info":
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var info = pmx.ModelInfo;
                        if (args.ContainsKey("name")) info.ModelName = args.GetString("name", "");
                        if (args.ContainsKey("nameE")) info.ModelNameE = args.GetString("nameE", "");
                        if (args.ContainsKey("comment")) info.Comment = args.GetString("comment", "");
                        if (args.ContainsKey("commentE")) info.CommentE = args.GetString("commentE", "");

                        ctx.CommitPmx(pmx, PmxUpdateObject.ModelInfo, null, UpdateObject.Header, ModelRefreshKind.None);

                        return new Dictionary<string, object>
                        {
                            ["name"] = info.ModelName ?? "",
                            ["nameE"] = info.ModelNameE ?? "",
                            ["comment"] = info.Comment ?? "",
                            ["commentE"] = info.CommentE ?? ""
                        };
                    });

                case "get_header":
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var h = pmx.Header;
                        return new Dictionary<string, object>
                        {
                            ["version"] = h.Version,
                            ["stringEncode"] = h.StringEncode,
                            ["encoding"] = h.StringEncode == 1 ? "UTF8" : "UTF16",
                            ["uvaCount"] = h.UVACount
                        };
                    });

                case "set_header":
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var h = pmx.Header;
                        if (args.Has("version"))
                        {
                            float ver = args.GetFloat("version", h.Version);
                            if (Math.Abs(ver - 2.0f) < 0.05f) h.Version = 2.0f;
                            else if (Math.Abs(ver - 2.1f) < 0.05f) h.Version = 2.1f;
                            else throw new BridgeException("INVALID_PARAMS", "PMX version must be 2.0 or 2.1.");
                        }
                        if (args.Has("encoding"))
                        {
                            string enc = args.GetString("encoding", "").ToUpperInvariant();
                            if (enc == "UTF8" || enc == "UTF-8") h.StringEncode = 1;
                            else if (enc == "UTF16" || enc == "UTF-16" || enc == "UTF16LE") h.StringEncode = 0;
                            else throw new BridgeException("INVALID_PARAMS", "Encoding must be 'UTF16' or 'UTF8'.");
                        }
                        else if (args.Has("stringEncode"))
                        {
                            int encInt = args.GetInt("stringEncode", h.StringEncode);
                            h.StringEncode = encInt == 1 ? 1 : 0;
                        }
                        if (args.Has("uvaCount"))
                        {
                            int uva = args.GetInt("uvaCount", h.UVACount);
                            if (uva < 0 || uva > 4)
                                throw new BridgeException("INVALID_PARAMS", "uvaCount must be between 0 and 4.");
                            h.UVACount = uva;
                        }

                        ctx.CommitPmx(pmx, PmxUpdateObject.Header, null, UpdateObject.Header, ModelRefreshKind.None);

                        return new Dictionary<string, object>
                        {
                            ["version"] = h.Version,
                            ["stringEncode"] = h.StringEncode,
                            ["encoding"] = h.StringEncode == 1 ? "UTF8" : "UTF16",
                            ["uvaCount"] = h.UVACount
                        };
                    });

                case "normalize":
                {
                    bool doWeights = args.GetBool("weights", true);
                    bool doNormals = args.GetBool("normals", false);
                    bool doSdef = args.GetBool("sdef", true);

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        pmx.Normalize();

                        int normalizedWeights = 0;
                        int repairedNormals = 0;
                        int fixedSdef = 0;

                        for (int i = 0; i < pmx.Vertex.Count; i++)
                        {
                            var v = pmx.Vertex[i];
                            if (doWeights)
                            {
                                float w1 = v.Bone1 != null ? Math.Max(0f, JsonCodec.SanitizeFloat(v.Weight1)) : 0f;
                                float w2 = v.Bone2 != null ? Math.Max(0f, JsonCodec.SanitizeFloat(v.Weight2)) : 0f;
                                float w3 = v.Bone3 != null ? Math.Max(0f, JsonCodec.SanitizeFloat(v.Weight3)) : 0f;
                                float w4 = v.Bone4 != null ? Math.Max(0f, JsonCodec.SanitizeFloat(v.Weight4)) : 0f;
                                float sum = w1 + w2 + w3 + w4;
                                if (sum > 1e-6f && Math.Abs(sum - 1f) > 1e-5f)
                                {
                                    v.Weight1 = w1 / sum;
                                    v.Weight2 = w2 / sum;
                                    v.Weight3 = w3 / sum;
                                    v.Weight4 = w4 / sum;
                                    normalizedWeights++;
                                }
                                else if (sum <= 1e-6f && pmx.Bone.Count > 0)
                                {
                                    v.Bone1 = pmx.Bone[0];
                                    v.Weight1 = 1f;
                                    v.Bone2 = null; v.Weight2 = 0f;
                                    v.Bone3 = null; v.Weight3 = 0f;
                                    v.Bone4 = null; v.Weight4 = 0f;
                                    normalizedWeights++;
                                }
                            }

                            if (doNormals)
                            {
                                var n = v.Normal;
                                if (n == null || float.IsNaN(n.X) || float.IsNaN(n.Y) || float.IsNaN(n.Z) || n.LengthSq() < 1e-8f)
                                {
                                    v.Normal = new V3(0f, 1f, 0f);
                                    repairedNormals++;
                                }
                                else if (Math.Abs(n.LengthSq() - 1f) > 1e-4f)
                                {
                                    n.Normalize();
                                    repairedNormals++;
                                }
                            }

                            if (doSdef && v.SDEF)
                            {
                                if (v.Bone1 == null || v.Bone2 == null || v.Bone3 != null || v.Bone4 != null)
                                {
                                    v.SDEF = false;
                                    fixedSdef++;
                                }
                            }
                        }

                        ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
                        return new Dictionary<string, object>
                        {
                            ["normalized"] = true,
                            ["normalizedWeights"] = normalizedWeights,
                            ["repairedNormals"] = repairedNormals,
                            ["fixedSdef"] = fixedSdef
                        };
                    });
                }

                case "validate":
                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        return QueryHandlers.RunDiagnosticsCore(ctx, pmx, args);
                    });

                case "mirror":
                {
                    string axis = (args.GetString("axis", "x") ?? "x").ToLowerInvariant();
                    if (axis != "x" && axis != "y" && axis != "z")
                        throw new BridgeException("INVALID_PARAMS", "axis must be 'x', 'y', or 'z'.");

                    bool flipFaces = args.GetBool("flipFaces", true);
                    bool swapLRNames = args.GetBool("swapLRNames", true);

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        Func<V3, V3> mirrorVec = v => MirrorV3(v, axis);
                        Func<V3, V3> mirrorRot = r => MirrorEulerRad(r, axis);

                        for (int i = 0; i < pmx.Vertex.Count; i++)
                        {
                            var v = pmx.Vertex[i];
                            v.Position = mirrorVec(v.Position);
                            v.Normal = mirrorVec(v.Normal);
                            if (v.SDEF)
                            {
                                v.SDEF_C = mirrorVec(v.SDEF_C);
                                v.SDEF_R0 = mirrorVec(v.SDEF_R0);
                                v.SDEF_R1 = mirrorVec(v.SDEF_R1);
                            }
                        }

                        if (flipFaces)
                        {
                            for (int mi = 0; mi < pmx.Material.Count; mi++)
                            {
                                var faces = pmx.Material[mi].Faces;
                                for (int fi = 0; fi < faces.Count; fi++)
                                {
                                    var f = faces[fi];
                                    var tmp = f.Vertex2;
                                    f.Vertex2 = f.Vertex3;
                                    f.Vertex3 = tmp;
                                }
                            }
                        }

                        for (int i = 0; i < pmx.Bone.Count; i++)
                        {
                            var b = pmx.Bone[i];
                            b.Position = mirrorVec(b.Position);
                            if (b.ToBone == null)
                                b.ToOffset = mirrorVec(b.ToOffset);
                            if (b.IsFixAxis)
                                b.FixAxis = mirrorVec(b.FixAxis);
                            if (swapLRNames)
                            {
                                b.Name = SwapLR(b.Name);
                                b.NameE = SwapLR(b.NameE);
                            }
                        }

                        for (int i = 0; i < pmx.Morph.Count; i++)
                        {
                            var mo = pmx.Morph[i];
                            for (int oi = 0; oi < mo.Offsets.Count; oi++)
                            {
                                var off = mo.Offsets[oi];
                                if (off is IPXVertexMorphOffset vmo)
                                    vmo.Offset = mirrorVec(vmo.Offset);
                                else if (off is IPXBoneMorphOffset bmo)
                                {
                                    bmo.Translation = mirrorVec(bmo.Translation);
                                    if (bmo.Rotation != null)
                                    {
                                        var euler = bmo.Rotation.ToRad();
                                        var mr = mirrorRot(euler);
                                        var q = new Q();
                                        q.FromRad(mr.X, mr.Y, mr.Z);
                                        bmo.Rotation = q;
                                    }
                                }
                            }
                            if (swapLRNames)
                            {
                                mo.Name = SwapLR(mo.Name);
                                mo.NameE = SwapLR(mo.NameE);
                            }
                        }

                        for (int i = 0; i < pmx.Body.Count; i++)
                        {
                            var rb = pmx.Body[i];
                            rb.Position = mirrorVec(rb.Position);
                            rb.Rotation = mirrorRot(rb.Rotation);
                            if (swapLRNames)
                            {
                                rb.Name = SwapLR(rb.Name);
                                rb.NameE = SwapLR(rb.NameE);
                            }
                        }

                        for (int i = 0; i < pmx.Joint.Count; i++)
                        {
                            var j = pmx.Joint[i];
                            j.Position = mirrorVec(j.Position);
                            j.Rotation = mirrorRot(j.Rotation);
                            if (swapLRNames)
                            {
                                j.Name = SwapLR(j.Name);
                                j.NameE = SwapLR(j.NameE);
                            }
                        }

                        if (swapLRNames)
                        {
                            for (int i = 0; i < pmx.Material.Count; i++)
                            {
                                pmx.Material[i].Name = SwapLR(pmx.Material[i].Name);
                                pmx.Material[i].NameE = SwapLR(pmx.Material[i].NameE);
                            }
                        }

                        ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);
                        return new Dictionary<string, object>
                        {
                            ["mirrored"] = true,
                            ["axis"] = axis,
                            ["flipFaces"] = flipFaces,
                            ["swapLRNames"] = swapLRNames
                        };
                    });
                }

                case "add_primitive":
                {
                    string kind = (args.GetString("kind", "cube") ?? "cube").ToLowerInvariant();
                    string name = args.GetString("name");
                    V3 pos = args.GetV3("position", new V3(0f, 0f, 0f));
                    V3 size = args.GetV3("size", new V3(1f, 1f, 1f));
                    int segments = Math.Max(3, args.GetInt("segments", 16));
                    object boneKey = args.GetRaw("bone");

                    return ctx.RunOnUi(() =>
                    {
                        var pmx = ctx.GetWorkingPmx();
                        var map = PmxIndexMap.Build(pmx);

                        IPXBone bone = null;
                        if (boneKey != null)
                            bone = map.ResolveBoneObj(boneKey, true);
                        else if (pmx.Bone.Count > 0)
                            bone = pmx.Bone[0];

                        int beforeVerts = pmx.Vertex.Count;
                        int beforeFaces = map.TotalFaceCount;

                        var mat = ctx.Builder.Material();
                        mat.Name = !string.IsNullOrWhiteSpace(name) ? name : ("Primitive_" + kind);
                        mat.NameE = mat.Name;
                        mat.Diffuse = new V4(0.8f, 0.8f, 0.8f, 1f);
                        mat.Specular = new V3(0.2f, 0.2f, 0.2f);
                        mat.Power = 5f;
                        mat.Ambient = new V3(0.4f, 0.4f, 0.4f);
                        mat.Edge = true;
                        mat.EdgeSize = 1f;
                        mat.EdgeColor = new V4(0f, 0f, 0f, 1f);
                        mat.Shadow = true;
                        mat.SelfShadowMap = true;
                        mat.SelfShadow = true;
                        pmx.Material.Add(mat);
                        int matIdx = pmx.Material.Count - 1;

                        switch (kind)
                        {
                            case "cube":
                            case "box":
                                pmx.Primitive.AddBox(matIdx, pos, Math.Max(1e-4f, size.X), Math.Max(1e-4f, size.Y), Math.Max(1e-4f, size.Z), bone);
                                break;
                            case "sphere":
                                pmx.Primitive.AddSphere(matIdx, pos, Math.Max(1e-4f, size.X * 0.5f), segments, Math.Max(3, segments / 2), bone);
                                break;
                            case "plane":
                                pmx.Primitive.AddPlane(matIdx, pos, Math.Max(1e-4f, size.X), Math.Max(1e-4f, size.Z > 1e-4f ? size.Z : size.Y), Math.Max(1, args.GetInt("uDiv", 1)), Math.Max(1, args.GetInt("vDiv", 1)), args.GetInt("dir", 0), true, bone);
                                break;
                            case "cylinder":
                                pmx.Primitive.AddCylinder(matIdx, pos, Math.Max(1e-4f, size.X * 0.5f), Math.Max(1e-4f, size.Z > 1e-4f ? size.Z * 0.5f : size.X * 0.5f), Math.Max(1e-4f, size.Y), segments, 1, bone);
                                break;
                            case "cone":
                                pmx.Primitive.AddCylinder(matIdx, pos, Math.Max(1e-4f, size.X * 0.5f), 0.0001f, Math.Max(1e-4f, size.Y), segments, 1, bone);
                                break;
                            case "torus":
                                pmx.Primitive.AddTorus(matIdx, pos, Math.Max(1e-4f, size.Y * 0.25f), Math.Max(1e-4f, size.X * 0.5f), segments, segments, bone);
                                break;
                            default:
                                pmx.Material.RemoveAt(matIdx);
                                throw new BridgeException("INVALID_PARAMS", "Unsupported primitive kind '" + kind + "'. Expected cube, sphere, plane, cylinder, cone, or torus.");
                        }

                        ctx.CommitPmx(pmx, PmxUpdateObject.All, null, UpdateObject.All, ModelRefreshKind.All);

                        int addedVerts = pmx.Vertex.Count - beforeVerts;
                        int addedFaces = mat.Faces.Count;
                        return new Dictionary<string, object>
                        {
                            ["kind"] = kind,
                            ["materialIndex"] = matIdx,
                            ["materialName"] = mat.Name,
                            ["addedVertices"] = addedVerts,
                            ["addedFaces"] = addedFaces,
                            ["vertexStartIndex"] = beforeVerts
                        };
                    });
                }

                case "undo":
                {
                    int steps = Math.Max(1, args.GetInt("steps", 1));
                    return ctx.RunOnUi(() =>
                    {
                        int done = 0;
                        while (done < steps && ctx.Connector.Form.UndoCount > 0)
                        {
                            ctx.Connector.Form.Undo();
                            done++;
                        }
                        ctx.InvalidateBatchPmx();
                        if (done > 0)
                            ModelSync.RefreshView(ctx.Connector, ModelRefreshKind.All);

                        return new Dictionary<string, object>
                        {
                            ["undone"] = done,
                            ["undoCount"] = ctx.Connector.Form.UndoCount,
                            ["redoCount"] = ctx.Connector.Form.RedoCount
                        };
                    });
                }

                case "redo":
                {
                    int steps = Math.Max(1, args.GetInt("steps", 1));
                    return ctx.RunOnUi(() =>
                    {
                        int done = 0;
                        while (done < steps && ctx.Connector.Form.RedoCount > 0)
                        {
                            ctx.Connector.Form.Redo();
                            done++;
                        }
                        ctx.InvalidateBatchPmx();
                        if (done > 0)
                            ModelSync.RefreshView(ctx.Connector, ModelRefreshKind.All);

                        return new Dictionary<string, object>
                        {
                            ["redone"] = done,
                            ["undoCount"] = ctx.Connector.Form.UndoCount,
                            ["redoCount"] = ctx.Connector.Form.RedoCount
                        };
                    });
                }

                case "undo_state":
                    return ctx.RunOnUi(() =>
                    {
                        bool? isSaved = ctx.Reflection.GetIsSaved(ctx.MainForm);
                        int? undoOnSave = ctx.Reflection.GetUndoCountOnSave(ctx.MainForm);
                        return new Dictionary<string, object>
                        {
                            ["undoCount"] = ctx.Connector.Form.UndoCount,
                            ["redoCount"] = ctx.Connector.Form.RedoCount,
                            ["dirty"] = isSaved.HasValue ? !isSaved.Value : (object)null,
                            ["isSaved"] = isSaved,
                            ["undoCountOnSave"] = undoOnSave
                        };
                    });

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'model." + action + "'.");
            }
        }

        // =====================================================================
        // ui.*
        // =====================================================================

        private object HandleUi(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "get_state":
                    return ctx.RunOnUi(() =>
                    {
                        var form = ctx.Connector.Form;
                        int tab = form.SelectedTabPage;
                        string tabName = (tab >= 0 && tab < TabNames.Length) ? TabNames[tab] : tab.ToString();
                        var loc = form.Location;
                        return new Dictionary<string, object>
                        {
                            ["selectedTabIndex"] = tab,
                            ["selectedTabName"] = tabName,
                            ["topMost"] = form.TopMost,
                            ["location"] = new[] { loc.X, loc.Y },
                            ["enableFacePage"] = form.EnableFacePage,
                            ["enableTexUpdateWatch"] = form.EnableTexUpdateWatch,
                            ["windows"] = EnumerateWindows(ctx, false)
                        };
                    });

                case "set_tab":
                {
                    object rawTab = args.GetRaw("tab");
                    if (rawTab == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'tab'.");

                    int tabIdx = ResolveTabIndex(rawTab);
                    return ctx.RunOnUi(() =>
                    {
                        ctx.Connector.Form.SelectedTabPage = tabIdx;
                        int actual = ctx.Connector.Form.SelectedTabPage;
                        string tabName = (actual >= 0 && actual < TabNames.Length) ? TabNames[actual] : actual.ToString();
                        return new Dictionary<string, object>
                        {
                            ["selectedTabIndex"] = actual,
                            ["selectedTabName"] = tabName
                        };
                    });
                }

                case "show_window":
                {
                    string key = args.RequireString("window");
                    return ctx.RunOnUi(() =>
                    {
                        var form = ResolveWindow(ctx, key);
                        if (form == null)
                            throw new BridgeException("NOT_FOUND", "Window '" + key + "' was not found.");

                        ctx.Reflection.RestoreWindowNoActivate(form);
                        return DescribeWindow(ctx, form, -1);
                    });
                }

                case "hide_window":
                {
                    string key = args.RequireString("window");
                    return ctx.RunOnUi(() =>
                    {
                        var form = ResolveWindow(ctx, key);
                        if (form == null)
                            throw new BridgeException("NOT_FOUND", "Window '" + key + "' was not found.");
                        if (ReferenceEquals(form, ctx.MainForm))
                            throw new BridgeException("INVALID_OPERATION", "Cannot hide PmxEditor MainForm.");

                        form.Visible = false;
                        return DescribeWindow(ctx, form, -1);
                    });
                }

                case "set_window_bounds":
                {
                    string key = args.RequireString("window");
                    int? x = args.GetNullableInt("x");
                    int? y = args.GetNullableInt("y");
                    int? w = args.GetNullableInt("width");
                    int? h = args.GetNullableInt("height");

                    return ctx.RunOnUi(() =>
                    {
                        var form = ResolveWindow(ctx, key);
                        if (form == null)
                            throw new BridgeException("NOT_FOUND", "Window '" + key + "' was not found.");

                        if (form.WindowState != FormWindowState.Normal)
                            form.WindowState = FormWindowState.Normal;

                        int nx = x ?? form.Left;
                        int ny = y ?? form.Top;
                        int nw = w.HasValue ? Math.Max(100, w.Value) : form.Width;
                        int nh = h.HasValue ? Math.Max(80, h.Value) : form.Height;
                        form.SetBounds(nx, ny, nw, nh);
                        return DescribeWindow(ctx, form, -1);
                    });
                }

                case "focus_window":
                {
                    string key = args.RequireString("window");
                    return ctx.RunOnUi(() =>
                    {
                        var form = ResolveWindow(ctx, key);
                        if (form == null)
                            throw new BridgeException("NOT_FOUND", "Window '" + key + "' was not found.");

                        bool focused = ctx.Reflection.FocusWindow(form);
                        var info = DescribeWindow(ctx, form, -1);
                        info["focused"] = focused;
                        return info;
                    });
                }

                case "close_dialog":
                {
                    string title = args.GetString("title");
                    return ctx.RunOnUi(() =>
                    {
                        var pmxViewForm = ctx.Connector?.View?.PmxView as Form;
                        Form target = null;

                        for (int i = Application.OpenForms.Count - 1; i >= 0; i--)
                        {
                            var f = Application.OpenForms[i];
                            if (f == null || f.IsDisposed) continue;
                            if (ReferenceEquals(f, ctx.MainForm) || ReferenceEquals(f, pmxViewForm))
                                continue;

                            if (string.IsNullOrWhiteSpace(title))
                            {
                                if (f.Visible)
                                {
                                    target = f;
                                    break;
                                }
                            }
                            else if ((f.Text ?? "").IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     f.GetType().Name.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                target = f;
                                break;
                            }
                        }

                        if (target == null)
                            throw new BridgeException("NOT_FOUND", "No matching dialog window found to close.");

                        string closedTitle = target.Text ?? "";
                        string closedType = target.GetType().FullName;
                        target.Close();

                        return new Dictionary<string, object>
                        {
                            ["closed"] = true,
                            ["title"] = closedTitle,
                            ["typeName"] = closedType
                        };
                    });
                }

                case "run_menu_action":
                {
                    string path = args.RequireString("path");
                    string winKey = args.GetString("window", "mainform");
                    bool isAsync = args.GetBool("async", false);

                    if (isAsync)
                    {
                        ctx.BeginOnUi(() =>
                        {
                            var form = ResolveWindow(ctx, winKey) ?? ctx.MainForm;
                            ExecuteMenuAction(ctx, form, path);
                        });
                        return new Dictionary<string, object>
                        {
                            ["dispatched"] = true,
                            ["async"] = true,
                            ["window"] = winKey,
                            ["path"] = path
                        };
                    }

                    return ctx.RunOnUi(() =>
                    {
                        var form = ResolveWindow(ctx, winKey) ?? ctx.MainForm;
                        bool ok = ExecuteMenuAction(ctx, form, path);
                        if (!ok)
                            throw new BridgeException("NOT_FOUND", "Menu action '" + path + "' not found on window '" + winKey + "'.");

                        return new Dictionary<string, object>
                        {
                            ["dispatched"] = true,
                            ["async"] = false,
                            ["window"] = winKey,
                            ["path"] = path
                        };
                    }, 20000);
                }

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'ui." + action + "'.");
            }
        }

        // =====================================================================
        // Shared Helpers
        // =====================================================================

        internal static List<Dictionary<string, object>> EnumerateWindows(BridgeContext ctx, bool includeHidden)
        {
            var list = new List<Dictionary<string, object>>();
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f == null || f.IsDisposed) continue;
                if (!includeHidden && !f.Visible) continue;
                list.Add(DescribeWindow(ctx, f, i));
            }
            return list;
        }

        internal static Dictionary<string, object> DescribeWindow(BridgeContext ctx, Form f, int index)
        {
            var b = f.Bounds;
            return new Dictionary<string, object>
            {
                ["index"] = index,
                ["title"] = f.Text ?? "",
                ["typeName"] = f.GetType().FullName,
                ["visible"] = f.Visible,
                ["windowState"] = f.WindowState.ToString(),
                ["isMainForm"] = ReferenceEquals(f, ctx.MainForm),
                ["bounds"] = new Dictionary<string, object>
                {
                    ["x"] = b.X,
                    ["y"] = b.Y,
                    ["width"] = b.Width,
                    ["height"] = b.Height
                }
            };
        }

        internal static Form ResolveWindow(BridgeContext ctx, string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return ctx.MainForm;

            string lower = key.Trim().ToLowerInvariant();
            if (lower == "mainform" || lower == "main" || lower == "pmxform")
                return ctx.MainForm;
            if (lower == "pmxview" || lower == "view")
                return ctx.Connector?.View?.PmxView as Form;
            if (lower == "transformview" || lower == "transform")
                return ctx.Connector?.View?.TransformView as Form;
            if (lower == "subview" || lower == "sub")
                return ctx.Connector?.View?.PmxViewHelper?.SubView as Form;

            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f == null || f.IsDisposed) continue;
                if (string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f.GetType().Name, key, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f == null || f.IsDisposed) continue;
                if ((f.Text ?? "").IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    f.GetType().FullName.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return f;
            }
            var plugWin = PluginUiAutomation.FindOpenPluginWindow(ctx, key, includeBuiltin: true);
            if (plugWin != null && plugWin.Form != null && !plugWin.Form.IsDisposed)
                return plugWin.Form;
            return null;
        }

        private static int ResolveTabIndex(object rawTab)
        {
            if (JsonCodec.TryToInt(rawTab, out int idx))
            {
                if (idx >= 0 && idx < TabNames.Length)
                    return idx;
                throw new BridgeException("OUT_OF_RANGE", "Tab index " + idx + " out of range [0.." + (TabNames.Length - 1) + "].");
            }

            string name = rawTab.ToString().Trim().ToLowerInvariant();
            switch (name)
            {
                case "info": case "model": case "modelinfo": return 0;
                case "vertex": case "vertices": return 1;
                case "face": case "faces": return 2;
                case "material": case "materials": return 3;
                case "bone": case "bones": return 4;
                case "morph": case "morphs": case "expression": return 5;
                case "display": case "node": case "nodes": case "frame": case "display_frame": return 6;
                case "body": case "bodies": case "rigidbody": return 7;
                case "joint": case "joints": return 8;
                case "softbody": case "softbodies": return 9;
                default:
                    throw new BridgeException("INVALID_PARAMS", "Unknown tab name '" + name + "'.");
            }
        }

        private static bool ExecuteMenuAction(BridgeContext ctx, Form form, string path)
        {
            if (form == null || string.IsNullOrWhiteSpace(path))
                return false;

            // 1. Search ToolStripMenuItems by slash-separated text path (e.g. "編集/モデル検証")
            string[] parts = path.Split(new[] { '/', '>' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                parts[i] = CleanMenuText(parts[i]);

            var strips = new List<ToolStrip>();
            if (form.MainMenuStrip != null)
                strips.Add(form.MainMenuStrip);
            CollectToolStrips(form, strips);

            foreach (var strip in strips)
            {
                var found = FindMenuItemByPath(strip.Items, parts, 0);
                if (found != null)
                {
                    found.PerformClick();
                    return true;
                }
            }

            // 2. Fallback: exact single-label search across entire menu tree
            if (parts.Length == 1)
            {
                foreach (var strip in strips)
                {
                    var found = FindMenuItemAnywhere(strip.Items, parts[0]);
                    if (found != null)
                    {
                        found.PerformClick();
                        return true;
                    }
                }
            }

            // 3. Fallback: InternalReflection field/method name (e.g. "MenuItem_Vertex_Normalize")
            return ctx.Reflection.InvokeMenuAction(form, path);
        }

        private static void CollectToolStrips(Control parent, List<ToolStrip> result)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is ToolStrip ts && !result.Contains(ts))
                    result.Add(ts);
                if (c.HasChildren)
                    CollectToolStrips(c, result);
            }
        }

        private static ToolStripItem FindMenuItemByPath(ToolStripItemCollection items, string[] parts, int depth)
        {
            if (items == null || depth >= parts.Length) return null;
            string target = parts[depth];
            foreach (ToolStripItem item in items)
            {
                string clean = CleanMenuText(item.Text);
                bool match = string.Equals(clean, target, StringComparison.OrdinalIgnoreCase) ||
                             clean.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!match) continue;

                if (depth == parts.Length - 1)
                    return item;

                if (item is ToolStripDropDownItem dd)
                {
                    var sub = FindMenuItemByPath(dd.DropDownItems, parts, depth + 1);
                    if (sub != null) return sub;
                }
            }
            return null;
        }

        private static ToolStripItem FindMenuItemAnywhere(ToolStripItemCollection items, string target)
        {
            if (items == null) return null;
            foreach (ToolStripItem item in items)
            {
                string clean = CleanMenuText(item.Text);
                if (string.Equals(clean, target, StringComparison.OrdinalIgnoreCase))
                    return item;
                if (item is ToolStripDropDownItem dd)
                {
                    var sub = FindMenuItemAnywhere(dd.DropDownItems, target);
                    if (sub != null) return sub;
                }
            }
            return null;
        }

        internal static string CleanMenuText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = MnemonicRegex.Replace(text, "");
            s = s.Replace("&", "").Trim();
            return s;
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name.Trim())
            {
                bool bad = false;
                for (int i = 0; i < invalid.Length; i++)
                {
                    if (c == invalid[i]) { bad = true; break; }
                }
                sb.Append(bad ? '_' : c);
            }
            return sb.ToString();
        }

        internal static V3 MirrorV3(V3 v, string axis)
        {
            if (v == null) return new V3(0f, 0f, 0f);
            switch (axis)
            {
                case "y": return new V3(v.X, -v.Y, v.Z);
                case "z": return new V3(v.X, v.Y, -v.Z);
                default: return new V3(-v.X, v.Y, v.Z);
            }
        }

        private static V3 MirrorEulerRad(V3 r, string axis)
        {
            if (r == null) return new V3(0f, 0f, 0f);
            switch (axis)
            {
                case "y": return new V3(-r.X, r.Y, -r.Z);
                case "z": return new V3(-r.X, -r.Y, r.Z);
                default: return new V3(r.X, -r.Y, -r.Z);
            }
        }

        private static string SwapLR(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            const string tmp = "\uE001";
            string res = s.Replace("左", tmp).Replace("右", "左").Replace(tmp, "右");
            res = Regex.Replace(res, @"(^|[_\-\s\.])L($|[_\-\s\.])", "$1" + tmp + "$2");
            res = Regex.Replace(res, @"(^|[_\-\s\.])R($|[_\-\s\.])", "$1L$2");
            res = res.Replace(tmp, "R");
            res = Regex.Replace(res, @"(^|[_\-\s\.])left($|[_\-\s\.])", "$1" + tmp + "$2", RegexOptions.IgnoreCase);
            res = Regex.Replace(res, @"(^|[_\-\s\.])right($|[_\-\s\.])", "$1left$2", RegexOptions.IgnoreCase);
            res = res.Replace(tmp, "right");
            return res;
        }
    }
}
