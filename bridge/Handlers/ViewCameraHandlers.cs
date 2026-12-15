using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PEPlugin.SDX;
using PEPlugin.View;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Handlers
{
    public sealed class ViewCameraHandlers : IOperationHandler
    {
        public string[] Domains => new[] { "view", "camera" };

        public object Handle(string domain, string action, BridgeContext ctx, JsonArgs args)
        {
            switch (domain)
            {
                case "view": return HandleView(action, ctx, args);
                case "camera": return HandleCamera(action, ctx, args);
                default:
                    throw new BridgeException("UNKNOWN_DOMAIN", "Unsupported domain '" + domain + "'.");
            }
        }

        // =====================================================================
        // view.*
        // =====================================================================

        private object HandleView(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "capture": return CaptureSingle(ctx, args);
                case "capture_multiview": return CaptureMultiview(ctx, args);
                case "get_settings": return ctx.RunOnUi(() => ReadViewSettings(ctx));
                case "set_settings": return ctx.RunOnUi(() => ApplyViewSettings(ctx, args));
                case "set_overlays": return ctx.RunOnUi(() => ApplyOverlays(ctx, args));
                case "set_parts_visibility": return ctx.RunOnUi(() => ApplyPartsVisibility(ctx, args));
                case "reset_settings":
                    return ctx.RunOnUi(() =>
                    {
                        ctx.Connector.View.PmxViewSetting.InitializeViewSetting();
                        ctx.Connector.View.PmxView.UpdateView();
                        return ReadViewSettings(ctx);
                    });
                case "reset_light":
                    return ctx.RunOnUi(() =>
                    {
                        ctx.Connector.View.PmxViewSetting.InitializeLight();
                        ctx.Connector.View.PmxView.UpdateView();
                        return ReadViewSettings(ctx);
                    });
                case "load_settings":
                {
                    string path = args.RequireString("path");
                    if (!File.Exists(path))
                        throw new BridgeException("FILE_NOT_FOUND", "View settings file not found: " + path);
                    return ctx.RunOnUi(() =>
                    {
                        bool ok = ctx.Connector.View.PmxViewSetting.LoadViewSetting(path);
                        ctx.Connector.View.PmxView.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["loaded"] = ok,
                            ["path"] = path,
                            ["settings"] = ReadViewSettings(ctx)
                        };
                    });
                }
                case "save_settings":
                {
                    string path = args.RequireString("path");
                    return ctx.RunOnUi(() =>
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);
                        ctx.Connector.View.PmxViewSetting.SaveViewSetting(path);
                        return new Dictionary<string, object>
                        {
                            ["saved"] = true,
                            ["path"] = path
                        };
                    });
                }
                case "update":
                {
                    bool refreshModel = args.GetBool("refreshModel", false);
                    return ctx.RunOnUi(() =>
                    {
                        if (refreshModel)
                            ctx.Connector.View.PmxView.UpdateModel();
                        ctx.Connector.View.PmxView.UpdateView();
                        return new Dictionary<string, object>
                        {
                            ["updated"] = true,
                            ["refreshedModel"] = refreshModel
                        };
                    });
                }
                case "split_mode":
                {
                    string mode = args.GetString("mode");
                    return ctx.RunOnUi(() =>
                    {
                        var pmxView = ctx.Connector.View.PmxView;
                        if (!string.IsNullOrWhiteSpace(mode))
                        {
                            string m = mode.Trim().ToLowerInvariant();
                            bool wantMulti = m != "single";
                            ctx.Reflection.SetMultiViewMode(pmxView, wantMulti);
                            pmxView.UpdateView();
                        }
                        bool? isMulti = ctx.Reflection.GetMultiViewMode(pmxView);
                        return new Dictionary<string, object>
                        {
                            ["multiView"] = isMulti,
                            ["mode"] = isMulti.HasValue ? (isMulti.Value ? "quad" : "single") : "unknown"
                        };
                    });
                }
                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'view." + action + "'.");
            }
        }

        private object CaptureSingle(BridgeContext ctx, JsonArgs args)
        {
            string target = (args.GetString("target", "pmxview") ?? "pmxview").Trim().ToLowerInvariant();
            int pane = args.GetInt("pane", 0);
            string title = args.GetString("title");
            string preset = args.GetString("preset");
            bool restoreCamera = args.GetBool("restoreCamera", true);
            int maxWidth = Math.Max(64, args.GetInt("maxWidth", 1024));
            int maxHeight = Math.Max(64, args.GetInt("maxHeight", 1024));
            string format = (args.GetString("format", "png") ?? "png").Trim().ToLowerInvariant();
            if (format != "jpeg" && format != "jpg") format = "png";
            else format = "jpeg";
            int quality = Math.Max(1, Math.Min(100, args.GetInt("quality", 85)));
            bool autoShow = args.GetBool("autoShow", true);
            bool autoRestore = args.GetBool("autoRestore", true);
            string savePath = args.GetString("savePath");
            float padding = args.GetFloat("padding", 1.2f);

            return ctx.RunOnUi(() =>
            {
                CameraSnapshot savedCam = null;
                bool presetApplied = false;
                var pmxView = ctx.Connector.View.PmxView;

                try
                {
                    if (!string.IsNullOrWhiteSpace(preset) && (target == "pmxview" || target == "pmxview_pane"))
                    {
                        savedCam = SaveCamera(pmxView);
                        ApplyPresetOnPmxView(ctx, preset.Trim().ToLowerInvariant(), "model", null, padding);
                        presetApplied = true;
                    }

                    Bitmap raw = CaptureTargetBitmap(ctx, target, pane, title, autoShow, autoRestore);
                    if (raw == null)
                        throw new BridgeException("CAPTURE_FAILED", "Failed to capture image for target '" + target + "'.");

                    using (raw)
                    {
                        int origW = raw.Width;
                        int origH = raw.Height;

                        Bitmap finalBmp = ResizeIfNeeded(raw, maxWidth, maxHeight);
                        bool ownsFinal = !ReferenceEquals(finalBmp, raw);
                        try
                        {
                            byte[] bytes = EncodeBitmap(finalBmp, format, quality, out string mimeType);
                            string writtenPath = null;
                            if (!string.IsNullOrWhiteSpace(savePath))
                            {
                                string dir = Path.GetDirectoryName(savePath);
                                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                                    Directory.CreateDirectory(dir);
                                File.WriteAllBytes(savePath, bytes);
                                writtenPath = savePath;
                            }

                            var result = new Dictionary<string, object>
                            {
                                ["target"] = target,
                                ["mimeType"] = mimeType,
                                ["format"] = format,
                                ["width"] = finalBmp.Width,
                                ["height"] = finalBmp.Height,
                                ["originalWidth"] = origW,
                                ["originalHeight"] = origH,
                                ["byteLength"] = bytes.Length,
                                ["base64"] = Convert.ToBase64String(bytes),
                                ["camera"] = ReadCameraForTarget(ctx, target)
                            };
                            if (writtenPath != null)
                                result["savedPath"] = writtenPath;
                            if (!string.IsNullOrWhiteSpace(preset))
                                result["preset"] = preset;
                            return result;
                        }
                        finally
                        {
                            if (ownsFinal)
                                finalBmp.Dispose();
                        }
                    }
                }
                finally
                {
                    if (presetApplied && restoreCamera && savedCam != null)
                    {
                        RestoreCamera(ctx, pmxView, savedCam);
                    }
                }
            }, 25000);
        }

        private object CaptureMultiview(BridgeContext ctx, JsonArgs args)
        {
            string[] angles = args.GetStringArray("angles");
            if (angles == null || angles.Length == 0)
                angles = new[] { "front", "back", "left", "right" };
            if (angles.Length > 6)
            {
                var trimmed = new string[6];
                Array.Copy(angles, trimmed, 6);
                angles = trimmed;
            }

            string target = (args.GetString("target", "pmxview") ?? "pmxview").Trim().ToLowerInvariant();
            float padding = args.GetFloat("padding", 1.2f);
            int cellWidth = Math.Max(128, Math.Min(1024, args.GetInt("cellWidth", 512)));
            int cellHeight = Math.Max(128, Math.Min(1024, args.GetInt("cellHeight", 512)));
            int maxWidth = Math.Max(256, args.GetInt("maxWidth", 1536));
            int maxHeight = Math.Max(256, args.GetInt("maxHeight", 1536));
            string format = (args.GetString("format", "png") ?? "png").Trim().ToLowerInvariant();
            if (format != "jpeg" && format != "jpg") format = "png";
            else format = "jpeg";
            int quality = Math.Max(1, Math.Min(100, args.GetInt("quality", 85)));
            bool restoreCamera = args.GetBool("restoreCamera", true);
            string savePath = args.GetString("savePath");

            return ctx.RunOnUi(() =>
            {
                var pmxView = ctx.Connector.View.PmxView;
                var form = pmxView as Form;
                EnsureFormCapturable(ctx, form, "pmxview", true, true);

                CameraSnapshot savedCam = SaveCamera(pmxView);
                var shots = new List<Bitmap>(angles.Length);

                try
                {
                    for (int i = 0; i < angles.Length; i++)
                    {
                        string angle = (angles[i] ?? "front").Trim().ToLowerInvariant();
                        ApplyPresetOnPmxView(ctx, angle, "model", null, padding);
                        Bitmap shot = (target == "transformview")
                            ? CaptureTargetBitmap(ctx, "transformview", 0, null, true, true)
                            : pmxView.GetClientImage();

                        if (shot == null)
                            throw new BridgeException("CAPTURE_FAILED", "Failed to capture multiview angle '" + angle + "'.");
                        shots.Add(shot);
                    }

                    int n = shots.Count;
                    int cols = n <= 1 ? 1 : (n <= 4 ? 2 : 3);
                    int rows = (int)Math.Ceiling(n / (double)cols);
                    int sheetW = cols * cellWidth;
                    int sheetH = rows * cellHeight;

                    using (var sheet = new Bitmap(sheetW, sheetH, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(sheet))
                        {
                            g.Clear(Color.FromArgb(24, 24, 28));
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                            using (var labelBg = new SolidBrush(Color.FromArgb(180, 16, 18, 24)))
                            using (var textBrush = new SolidBrush(Color.White))
                            using (var borderPen = new Pen(Color.FromArgb(80, 255, 255, 255), 1f))
                            using (var font = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel))
                            {
                                const int bannerH = 24;
                                for (int i = 0; i < n; i++)
                                {
                                    int col = i % cols;
                                    int row = i / cols;
                                    int cx = col * cellWidth;
                                    int cy = row * cellHeight;

                                    var shot = shots[i];
                                    DrawAspectFit(g, shot, new Rectangle(cx, cy + bannerH, cellWidth, cellHeight - bannerH));
                                    g.FillRectangle(labelBg, cx, cy, cellWidth, bannerH);
                                    g.DrawString(angles[i].ToUpperInvariant(), font, textBrush, cx + 8, cy + 4);
                                    g.DrawRectangle(borderPen, cx, cy, cellWidth - 1, cellHeight - 1);
                                }
                            }
                        }

                        int origW = sheet.Width;
                        int origH = sheet.Height;
                        Bitmap finalBmp = ResizeIfNeeded(sheet, maxWidth, maxHeight);
                        bool ownsFinal = !ReferenceEquals(finalBmp, sheet);
                        try
                        {
                            byte[] bytes = EncodeBitmap(finalBmp, format, quality, out string mimeType);
                            string writtenPath = null;
                            if (!string.IsNullOrWhiteSpace(savePath))
                            {
                                string dir = Path.GetDirectoryName(savePath);
                                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                                    Directory.CreateDirectory(dir);
                                File.WriteAllBytes(savePath, bytes);
                                writtenPath = savePath;
                            }

                            var result = new Dictionary<string, object>
                            {
                                ["target"] = target,
                                ["angles"] = angles,
                                ["cols"] = cols,
                                ["rows"] = rows,
                                ["mimeType"] = mimeType,
                                ["format"] = format,
                                ["width"] = finalBmp.Width,
                                ["height"] = finalBmp.Height,
                                ["originalWidth"] = origW,
                                ["originalHeight"] = origH,
                                ["byteLength"] = bytes.Length,
                                ["base64"] = Convert.ToBase64String(bytes)
                            };
                            if (writtenPath != null)
                                result["savedPath"] = writtenPath;
                            return result;
                        }
                        finally
                        {
                            if (ownsFinal)
                                finalBmp.Dispose();
                        }
                    }
                }
                finally
                {
                    for (int i = 0; i < shots.Count; i++)
                        shots[i]?.Dispose();
                    if (restoreCamera && savedCam != null)
                        RestoreCamera(ctx, pmxView, savedCam);
                }
            }, 40000);
        }

        private Bitmap CaptureTargetBitmap(BridgeContext ctx, string target, int pane, string title, bool autoShow, bool autoRestore)
        {
            switch (target)
            {
                case "pmxview":
                {
                    var view = ctx.Connector.View.PmxView;
                    EnsureFormCapturable(ctx, view as Form, "pmxview", autoShow, autoRestore);
                    view.UpdateView();
                    return view.GetClientImage();
                }

                case "pmxview_pane":
                {
                    if (pane < 0 || pane > 3)
                        throw new BridgeException("INVALID_PARAMS", "pane must be between 0 and 3.");
                    var view = ctx.Connector.View.PmxView;
                    EnsureFormCapturable(ctx, view as Form, "pmxview_pane", autoShow, autoRestore);
                    view.UpdateView();
                    var bmp = ctx.Reflection.GetPmxViewPaneImage(view, pane, true);
                    if (bmp == null && pane == 0)
                        bmp = view.GetClientImage();
                    return bmp;
                }

                case "transformview":
                {
                    var tv = ctx.Connector.View.TransformView;
                    var tvForm = tv as Form;
                    EnsureFormCapturable(ctx, tvForm, "transformview", autoShow, autoRestore);
                    tv.UpdateView();
                    return tv.GetClientImage();
                }

                case "subview":
                {
                    var sv = ctx.Connector.View.PmxViewHelper?.SubView;
                    if (sv == null)
                        throw new BridgeException("UNAVAILABLE", "SubView connector is not available.");
                    EnsureFormCapturable(ctx, sv as Form, "subview", autoShow, autoRestore);
                    sv.UpdateView();
                    return sv.GetClientImage();
                }

                case "mainform":
                {
                    EnsureFormCapturable(ctx, ctx.MainForm, "mainform", autoShow, autoRestore);
                    return ctx.Reflection.CaptureWindowBitmap(ctx.MainForm);
                }

                case "window":
                {
                    var form = !string.IsNullOrWhiteSpace(title)
                        ? MetaFileModelHandlers.ResolveWindow(ctx, title)
                        : ctx.MainForm;
                    if (form == null)
                        throw new BridgeException("NOT_FOUND", "No open window matches title '" + title + "'.");
                    EnsureFormCapturable(ctx, form, "window", autoShow, autoRestore);
                    return ctx.Reflection.CaptureWindowBitmap(form);
                }

                default:
                    throw new BridgeException("INVALID_PARAMS", "Unsupported capture target '" + target + "'.");
            }
        }

        private static void EnsureFormCapturable(BridgeContext ctx, Form form, string label, bool autoShow, bool autoRestore)
        {
            if (form == null || form.IsDisposed)
                return;

            if (!form.Visible)
            {
                if (autoShow)
                {
                    form.Visible = true;
                }
                else
                {
                    throw new BridgeException("WINDOW_HIDDEN", "Target window '" + label + "' is hidden. Pass autoShow=true to show it.");
                }
            }

            if (form.WindowState == FormWindowState.Minimized)
            {
                if (autoRestore)
                {
                    ctx.Reflection.RestoreWindowNoActivate(form);
                }
                else
                {
                    throw new BridgeException("WINDOW_MINIMIZED", "Target window '" + label + "' is minimized. Pass autoRestore=true to restore it.");
                }
            }
        }

        private static Bitmap ResizeIfNeeded(Bitmap src, int maxWidth, int maxHeight)
        {
            if (src.Width <= maxWidth && src.Height <= maxHeight)
                return src;

            double scale = Math.Min(maxWidth / (double)src.Width, maxHeight / (double)src.Height);
            int nw = Math.Max(1, (int)Math.Round(src.Width * scale));
            int nh = Math.Max(1, (int)Math.Round(src.Height * scale));

            var dst = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, 0, 0, nw, nh);
            }
            return dst;
        }

        private static void DrawAspectFit(Graphics g, Bitmap src, Rectangle dest)
        {
            if (src == null || dest.Width <= 0 || dest.Height <= 0) return;
            double scale = Math.Min(dest.Width / (double)src.Width, dest.Height / (double)src.Height);
            int w = Math.Max(1, (int)Math.Round(src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(src.Height * scale));
            int x = dest.X + (dest.Width - w) / 2;
            int y = dest.Y + (dest.Height - h) / 2;
            g.DrawImage(src, new Rectangle(x, y, w, h));
        }

        private static byte[] EncodeBitmap(Bitmap bmp, string format, int quality, out string mimeType)
        {
            using (var ms = new MemoryStream())
            {
                if (format == "jpeg")
                {
                    mimeType = "image/jpeg";
                    ImageCodecInfo jpegCodec = FindEncoder(ImageFormat.Jpeg);
                    if (jpegCodec != null)
                    {
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                            bmp.Save(ms, jpegCodec, ep);
                        }
                    }
                    else
                    {
                        bmp.Save(ms, ImageFormat.Jpeg);
                    }
                }
                else
                {
                    mimeType = "image/png";
                    bmp.Save(ms, ImageFormat.Png);
                }
                return ms.ToArray();
            }
        }

        private static ImageCodecInfo FindEncoder(ImageFormat fmt)
        {
            var codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == fmt.Guid)
                    return codecs[i];
            }
            return null;
        }

        private static Dictionary<string, object> ReadViewSettings(BridgeContext ctx)
        {
            var s = ctx.Connector.View.PmxViewSetting;
            return new Dictionary<string, object>
            {
                ["fillMode"] = s.FillMode.ToString(),
                ["aaType"] = s.AAType.ToString(),
                ["toonType"] = s.ToonType.ToString(),
                ["colorBlending"] = s.ColorBlending,
                ["edge"] = s.Edge,
                ["edgeSize"] = s.EdgeSize,
                ["perspective"] = s.Perspective,
                ["modelSize"] = s.ModelSize,
                ["backColor"] = ColorToArray(s.BackColor),
                ["ambientColor"] = ColorToArray(s.AmbientColor),
                ["lightColor"] = ColorToArray(s.LightColor),
                ["lightDirection"] = JsonCodec.V3ToArray(s.LightDirection),
                ["vertexPointSize"] = s.VertexPointSize,
                ["normalLength"] = s.NormalLength,
                ["jointPointSize"] = s.JointPointSize,
                ["overlays"] = new Dictionary<string, object>
                {
                    ["vertices"] = s.Visible_Vertex,
                    ["selectedVertices"] = s.Visible_SelectedVertex,
                    ["unvisibleVertices"] = s.Visible_UnvisibleVertex,
                    ["selectedFaces"] = s.Visible_SelectedFace,
                    ["normals"] = s.Visible_Normal,
                    ["selectedNormals"] = s.Visible_SelectedNormal,
                    ["bones"] = s.Visible_Bone,
                    ["bodies"] = s.Visible_Body,
                    ["solidBodies"] = s.Visible_SolidBody,
                    ["joints"] = s.Visible_Joint,
                    ["weightMap"] = s.Visible_WeightMap,
                    ["onlyWeighting"] = s.OnlyWeighting
                }
            };
        }

        private static Dictionary<string, object> ApplyViewSettings(BridgeContext ctx, JsonArgs args)
        {
            var s = ctx.Connector.View.PmxViewSetting;

            if (args.Has("fillMode"))
            {
                string fm = args.GetString("fillMode", "").Trim().ToLowerInvariant();
                switch (fm)
                {
                    case "solid": s.FillMode = PEPlugin.View.FillMode.Solid; break;
                    case "flat": s.FillMode = PEPlugin.View.FillMode.Flat; break;
                    case "wireframe": case "wire": s.FillMode = PEPlugin.View.FillMode.WireFrame; break;
                    case "wireplus": s.FillMode = PEPlugin.View.FillMode.WirePlus; break;
                    case "wire2": case "point": s.FillMode = PEPlugin.View.FillMode.Wire2; break;
                    default:
                        if (Enum.TryParse(fm, true, out PEPlugin.View.FillMode parsedFm)) s.FillMode = parsedFm;
                        break;
                }
            }
            if (args.Has("wireframeOverlay"))
            {
                bool wo = args.GetBool("wireframeOverlay", false);
                s.FillMode = wo ? PEPlugin.View.FillMode.WirePlus : PEPlugin.View.FillMode.Solid;
            }
            if (args.Has("aaType"))
            {
                if (Enum.TryParse(args.GetString("aaType", ""), true, out AntiAliasingType aa))
                    s.AAType = aa;
            }
            if (args.Has("toonType"))
            {
                if (Enum.TryParse(args.GetString("toonType", ""), true, out ToonType tt))
                    s.ToonType = tt;
            }
            if (args.Has("colorBlending")) s.ColorBlending = args.GetBool("colorBlending", s.ColorBlending);
            if (args.Has("edge")) s.Edge = args.GetBool("edge", s.Edge);
            if (args.Has("edgeSize")) s.EdgeSize = args.GetFloat("edgeSize", s.EdgeSize);
            if (args.Has("perspective")) s.Perspective = args.GetFloat("perspective", s.Perspective);
            if (args.Has("modelSize")) s.ModelSize = args.GetFloat("modelSize", s.ModelSize);
            if (args.Has("vertexPointSize")) s.VertexPointSize = args.GetFloat("vertexPointSize", s.VertexPointSize);
            if (args.Has("normalLength")) s.NormalLength = args.GetFloat("normalLength", s.NormalLength);
            if (args.Has("jointPointSize")) s.JointPointSize = args.GetFloat("jointPointSize", s.JointPointSize);

            if (args.Has("lightDirection"))
            {
                var ld = args.GetV3("lightDirection");
                if (ld != null)
                    s.LightDirection = ctx.Host.Builder.SC.V3(ld.X, ld.Y, ld.Z);
            }
            if (args.Has("backColor")) s.BackColor = ParseColor(args.GetRaw("backColor"), s.BackColor);
            if (args.Has("ambientColor")) s.AmbientColor = ParseColor(args.GetRaw("ambientColor"), s.AmbientColor);
            if (args.Has("lightColor")) s.LightColor = ParseColor(args.GetRaw("lightColor"), s.LightColor);

            // Best-effort reflection for grid / axis / culling on internal PmxDraw
            var pmxDraw = ctx.Reflection.GetPropOrField(ctx.Connector.View.PmxView, "PmxDraw");
            if (pmxDraw != null)
            {
                if (args.Has("grid"))
                {
                    bool g = args.GetBool("grid");
                    ctx.Reflection.SetPropOrField(pmxDraw, "DrawGrid", g);
                    ctx.Reflection.SetPropOrField(pmxDraw, "VisibleGrid", g);
                }
                if (args.Has("axis"))
                {
                    bool a = args.GetBool("axis");
                    ctx.Reflection.SetPropOrField(pmxDraw, "DrawAxis", a);
                    ctx.Reflection.SetPropOrField(pmxDraw, "VisibleAxis", a);
                }
                if (args.Has("culling"))
                {
                    bool c = args.GetBool("culling");
                    ctx.Reflection.SetPropOrField(pmxDraw, "Culling", c);
                }
            }

            ctx.Connector.View.PmxView.UpdateView();
            return ReadViewSettings(ctx);
        }

        private static Dictionary<string, object> ApplyOverlays(BridgeContext ctx, JsonArgs args)
        {
            var s = ctx.Connector.View.PmxViewSetting;
            if (args.Has("vertices")) s.Visible_Vertex = args.GetBool("vertices");
            if (args.Has("selectedVertices")) s.Visible_SelectedVertex = args.GetBool("selectedVertices");
            if (args.Has("unvisibleVertices")) s.Visible_UnvisibleVertex = args.GetBool("unvisibleVertices");
            if (args.Has("selectedFaces")) s.Visible_SelectedFace = args.GetBool("selectedFaces");
            if (args.Has("normals")) s.Visible_Normal = args.GetBool("normals");
            if (args.Has("selectedNormals")) s.Visible_SelectedNormal = args.GetBool("selectedNormals");
            if (args.Has("bones")) s.Visible_Bone = args.GetBool("bones");
            if (args.Has("bodies")) s.Visible_Body = args.GetBool("bodies");
            if (args.Has("solidBodies")) s.Visible_SolidBody = args.GetBool("solidBodies");
            if (args.Has("joints")) s.Visible_Joint = args.GetBool("joints");
            if (args.Has("weightColor")) s.Visible_WeightMap = args.GetBool("weightColor");
            if (args.Has("weightMap")) s.Visible_WeightMap = args.GetBool("weightMap");
            if (args.Has("onlyWeighting")) s.OnlyWeighting = args.GetBool("onlyWeighting");

            ctx.Connector.View.PmxView.UpdateView();
            return ReadViewSettings(ctx);
        }

        private static Dictionary<string, object> ApplyPartsVisibility(BridgeContext ctx, JsonArgs args)
        {
            var ps = ctx.Connector.View.PmxViewHelper?.PartsSelect;
            if (ps == null)
                throw new BridgeException("UNAVAILABLE", "PartsSelect connector is not available.");

            bool showAll = args.GetBool("showAll", false);
            bool isolate = args.GetBool("isolate", false);
            bool visible = args.GetBool("visible", true);
            int[] matIndices = args.GetIntArray("materialIndices");
            int[] boneIndices = args.GetIntArray("boneIndices");

            if (showAll)
            {
                int mc = ps.MaterialItemsCount;
                var all = new int[mc];
                for (int i = 0; i < mc; i++) all[i] = i;
                ps.SelectObject = PartsSelectObject.Material;
                ps.SetCheckedMaterialIndices(all);
                ps.SelectedPartsVisible = false;
            }
            else if (matIndices != null)
            {
                ps.SelectObject = PartsSelectObject.Material;
                int mc = ps.MaterialItemsCount;
                var set = new HashSet<int>();
                if (!isolate)
                {
                    var cur = ps.GetCheckedMaterialIndices();
                    if (cur != null && cur.Length > 0)
                    {
                        for (int i = 0; i < cur.Length; i++) set.Add(cur[i]);
                    }
                    else
                    {
                        for (int i = 0; i < mc; i++) set.Add(i);
                    }
                }

                for (int i = 0; i < matIndices.Length; i++)
                {
                    int idx = matIndices[i];
                    if (idx < 0 || idx >= mc) continue;
                    if (visible || isolate) set.Add(idx);
                    else set.Remove(idx);
                }

                var updated = new int[set.Count];
                set.CopyTo(updated);
                Array.Sort(updated);
                ps.SetCheckedMaterialIndices(updated);
                ps.SelectedPartsVisible = true;
            }
            else if (boneIndices != null)
            {
                ps.SelectObject = PartsSelectObject.Bone;
                ps.SetCheckedBoneIndices(boneIndices);
                ps.SelectedPartsVisible = true;
            }

            ctx.Connector.View.PmxView.UpdateView();
            return new Dictionary<string, object>
            {
                ["selectObject"] = ps.SelectObject.ToString(),
                ["selectedPartsVisible"] = ps.SelectedPartsVisible,
                ["checkedMaterialIndices"] = ps.GetCheckedMaterialIndices() ?? new int[0],
                ["checkedBoneIndices"] = ps.GetCheckedBoneIndices() ?? new int[0]
            };
        }

        // =====================================================================
        // camera.*
        // =====================================================================

        private object HandleCamera(string action, BridgeContext ctx, JsonArgs args)
        {
            switch (action)
            {
                case "get":
                {
                    string target = (args.GetString("target", "pmxview") ?? "pmxview").Trim().ToLowerInvariant();
                    return ctx.RunOnUi(() => ReadCameraForTarget(ctx, target));
                }

                case "set":
                {
                    V3 pos = args.GetV3("position");
                    if (pos == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameter 'position'.");

                    V3 lookAt = args.GetV3("lookAt");
                    if (lookAt == null)
                    {
                        // Also accept 'target' if passed as a vec3 instead of viewport target name
                        object rawTarget = args.GetRaw("target");
                        if (rawTarget != null && !(rawTarget is string))
                            lookAt = JsonCodec.ParseV3(rawTarget, null);
                    }
                    if (lookAt == null)
                        throw new BridgeException("INVALID_PARAMS", "Missing required vec3 parameter 'lookAt'.");

                    V3 up = args.GetV3("up", new V3(0f, 1f, 0f));

                    return ctx.RunOnUi(() =>
                    {
                        SetCamera(ctx, ctx.Connector.View.PmxView, lookAt, pos, up);
                        return ReadCamera(ctx);
                    });
                }

                case "preset":
                {
                    string preset = args.RequireString("preset").Trim().ToLowerInvariant();
                    string scope = (args.GetString("scope", "model") ?? "model").Trim().ToLowerInvariant();
                    object scopeTarget = args.GetRaw("scopeTarget");
                    float padding = args.GetFloat("padding", 1.2f);

                    return ctx.RunOnUi(() =>
                    {
                        ApplyPresetOnPmxView(ctx, preset, scope, scopeTarget, padding);
                        return ReadCamera(ctx);
                    });
                }

                case "fit":
                {
                    string scope = (args.GetString("scope", "model") ?? "model").Trim().ToLowerInvariant();
                    object scopeTarget = args.GetRaw("scopeTarget");
                    float padding = args.GetFloat("padding", 1.2f);

                    return ctx.RunOnUi(() =>
                    {
                        ApplyPresetOnPmxView(ctx, "fit", scope, scopeTarget, padding);
                        return ReadCamera(ctx);
                    });
                }

                case "orbit":
                {
                    float yawDeg = args.GetFloat("yawDeg", 0f);
                    float pitchDeg = args.GetFloat("pitchDeg", 0f);

                    return ctx.RunOnUi(() =>
                    {
                        var view = ctx.Connector.View.PmxView;
                        V3 pos = ToV3(view.CameraPosition);
                        V3 tgt = ToV3(view.CameraTarget);
                        V3 offset = new V3(pos.X - tgt.X, pos.Y - tgt.Y, pos.Z - tgt.Z);
                        double r = Math.Sqrt(offset.X * offset.X + offset.Y * offset.Y + offset.Z * offset.Z);
                        if (r < 1e-4) r = 10.0;

                        double curPitch = Math.Asin(Math.Max(-1.0, Math.Min(1.0, offset.Y / r)));
                        double curYaw = Math.Atan2(offset.X, offset.Z);

                        double newYaw = curYaw + yawDeg * Math.PI / 180.0;
                        double newPitch = curPitch + pitchDeg * Math.PI / 180.0;
                        double maxPitch = 89.0 * Math.PI / 180.0;
                        if (newPitch > maxPitch) newPitch = maxPitch;
                        if (newPitch < -maxPitch) newPitch = -maxPitch;

                        double cosP = Math.Cos(newPitch);
                        var newPos = new V3(
                            tgt.X + (float)(r * cosP * Math.Sin(newYaw)),
                            tgt.Y + (float)(r * Math.Sin(newPitch)),
                            tgt.Z + (float)(r * cosP * Math.Cos(newYaw)));

                        SetCamera(ctx, view, tgt, newPos, new V3(0f, 1f, 0f));
                        return ReadCamera(ctx);
                    });
                }

                case "pan":
                {
                    float dx = args.GetFloat("dx", 0f);
                    float dy = args.GetFloat("dy", 0f);
                    float dz = args.GetFloat("dz", 0f);

                    return ctx.RunOnUi(() =>
                    {
                        var view = ctx.Connector.View.PmxView;
                        V3 pos = ToV3(view.CameraPosition);
                        V3 tgt = ToV3(view.CameraTarget);
                        V3 up = NormalizeOr(ToV3(view.CameraUpVector), new V3(0f, 1f, 0f));
                        V3 forward = NormalizeOr(new V3(tgt.X - pos.X, tgt.Y - pos.Y, tgt.Z - pos.Z), new V3(0f, 0f, 1f));
                        // Left-handed: right = up x forward
                        V3 right = NormalizeOr(Cross(up, forward), new V3(1f, 0f, 0f));
                        V3 camUp = NormalizeOr(Cross(forward, right), up);

                        V3 shift = new V3(
                            right.X * dx + camUp.X * dy + forward.X * dz,
                            right.Y * dx + camUp.Y * dy + forward.Y * dz,
                            right.Z * dx + camUp.Z * dy + forward.Z * dz);

                        SetCamera(ctx, view,
                            new V3(tgt.X + shift.X, tgt.Y + shift.Y, tgt.Z + shift.Z),
                            new V3(pos.X + shift.X, pos.Y + shift.Y, pos.Z + shift.Z),
                            up);
                        return ReadCamera(ctx);
                    });
                }

                case "zoom":
                {
                    float? delta = args.GetNullableFloat("delta");
                    float factor = args.GetFloat("factor", 0.8f);

                    return ctx.RunOnUi(() =>
                    {
                        var view = ctx.Connector.View.PmxView;
                        V3 pos = ToV3(view.CameraPosition);
                        V3 tgt = ToV3(view.CameraTarget);
                        V3 up = NormalizeOr(ToV3(view.CameraUpVector), new V3(0f, 1f, 0f));

                        V3 offset = new V3(pos.X - tgt.X, pos.Y - tgt.Y, pos.Z - tgt.Z);
                        float dist = offset.Length();
                        if (dist < 1e-4f)
                        {
                            offset = new V3(0f, 0f, -10f);
                            dist = 10f;
                        }
                        V3 dir = new V3(offset.X / dist, offset.Y / dist, offset.Z / dist);
                        float newDist = delta.HasValue
                            ? Math.Max(0.05f, dist + delta.Value)
                            : Math.Max(0.05f, dist * Math.Max(0.05f, factor));

                        var newPos = new V3(tgt.X + dir.X * newDist, tgt.Y + dir.Y * newDist, tgt.Z + dir.Z * newDist);
                        SetCamera(ctx, view, tgt, newPos, up);
                        return ReadCamera(ctx);
                    });
                }

                case "reset":
                    return ctx.RunOnUi(() =>
                    {
                        var view = ctx.Connector.View.PmxView;
                        bool ok = ctx.Reflection.ResetCameraController(view, true);
                        if (!ok)
                            ApplyPresetOnPmxView(ctx, "front", "model", null, 1.2f);
                        return ReadCamera(ctx);
                    });

                default:
                    throw new BridgeException("UNKNOWN_ACTION", "Unknown action 'camera." + action + "'.");
            }
        }

        // =====================================================================
        // Camera Math & Presets (MMD Left-Handed Y-Up: +Y up, -Z front)
        // =====================================================================

        private sealed class CameraSnapshot
        {
            public V3 Position;
            public V3 Target;
            public V3 RotateCenter;
            public V3 Up;
        }

        private static CameraSnapshot SaveCamera(IPXPmxViewConnector view)
        {
            return new CameraSnapshot
            {
                Position = ToV3(view.CameraPosition),
                Target = ToV3(view.CameraTarget),
                RotateCenter = ToV3(view.CameraRotateCenter),
                Up = ToV3(view.CameraUpVector)
            };
        }

        private static void RestoreCamera(BridgeContext ctx, IPXPmxViewConnector view, CameraSnapshot snap)
        {
            var sc = ctx.Host.Builder.SC;
            view.SetCameraView(
                sc.V3(snap.Target.X, snap.Target.Y, snap.Target.Z),
                sc.V3(snap.Position.X, snap.Position.Y, snap.Position.Z),
                sc.V3(snap.Up.X, snap.Up.Y, snap.Up.Z));
            view.CameraRotateCenter = sc.V3(snap.RotateCenter.X, snap.RotateCenter.Y, snap.RotateCenter.Z);
            view.UpdateView();
        }

        private static void SetCamera(BridgeContext ctx, IPXPmxViewConnector view, V3 target, V3 position, V3 up)
        {
            var sc = ctx.Host.Builder.SC;
            view.SetCameraView(
                sc.V3(target.X, target.Y, target.Z),
                sc.V3(position.X, position.Y, position.Z),
                sc.V3(up.X, up.Y, up.Z));
            view.CameraRotateCenter = sc.V3(target.X, target.Y, target.Z);
            view.UpdateView();
        }

        private static Dictionary<string, object> ReadCamera(BridgeContext ctx)
        {
            var view = ctx.Connector.View.PmxView;
            var s = ctx.Connector.View.PmxViewSetting;
            return new Dictionary<string, object>
            {
                ["position"] = JsonCodec.V3ToArray(view.CameraPosition),
                ["lookAt"] = JsonCodec.V3ToArray(view.CameraTarget),
                ["target"] = JsonCodec.V3ToArray(view.CameraTarget),
                ["rotateCenter"] = JsonCodec.V3ToArray(view.CameraRotateCenter),
                ["up"] = JsonCodec.V3ToArray(view.CameraUpVector),
                ["fov"] = s != null ? s.Perspective : 30f
            };
        }

        private static Dictionary<string, object> ReadCameraForTarget(BridgeContext ctx, string target)
        {
            if (string.Equals(target, "transformview", StringComparison.OrdinalIgnoreCase))
            {
                var tvCam = TryReadTransformViewCamera(ctx);
                if (tvCam != null)
                    return tvCam;
            }
            return ReadCamera(ctx);
        }

        private static Dictionary<string, object> TryReadTransformViewCamera(BridgeContext ctx)
        {
            try
            {
                var tv = ctx.Connector.View.TransformView;
                if (tv == null) return null;

                var td = ctx.Reflection.GetTransformDraw(tv);
                if (td == null) return null;

                var cc = ctx.Reflection.GetPropOrField(td, "PrimaryCC")
                         ?? ctx.Reflection.GetPropOrField(td, "CC");
                if (cc == null) return null;

                var cam = ctx.Reflection.GetPropOrField(cc, "Camera");
                if (cam == null) return null;

                if (!TryReadReflectedV3(ctx, ctx.Reflection.GetPropOrField(cam, "CameraPosition"), out V3 pos) ||
                    !TryReadReflectedV3(ctx, ctx.Reflection.GetPropOrField(cam, "CameraTarget"), out V3 tgt))
                {
                    return null;
                }

                if (!TryReadReflectedV3(ctx, ctx.Reflection.GetPropOrField(cam, "CameraUpVector"), out V3 up))
                    up = new V3(0f, 1f, 0f);

                if (!TryReadReflectedV3(ctx, ctx.Reflection.GetPropOrField(cc, "RotateOrg"), out V3 rotCenter))
                    rotCenter = new V3(tgt.X, tgt.Y, tgt.Z);

                float fov = 30f;
                var tvSetting = ctx.Connector.View.TransformViewSetting;
                if (tvSetting != null)
                {
                    fov = JsonCodec.SanitizeFloat(tvSetting.Perspective);
                }
                else
                {
                    object rawFov = ctx.Reflection.GetPropOrField(cam, "FOV");
                    if (JsonCodec.TryToFloat(rawFov, out float camFov) && camFov > 0f)
                    {
                        fov = camFov <= 3.5f ? (float)(camFov * 180.0 / Math.PI) : camFov;
                        fov = JsonCodec.SanitizeFloat(fov);
                    }
                }

                return new Dictionary<string, object>
                {
                    ["position"] = JsonCodec.V3ToArray(pos),
                    ["lookAt"] = JsonCodec.V3ToArray(tgt),
                    ["target"] = JsonCodec.V3ToArray(tgt),
                    ["rotateCenter"] = JsonCodec.V3ToArray(rotCenter),
                    ["up"] = JsonCodec.V3ToArray(up),
                    ["fov"] = fov
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool TryReadReflectedV3(BridgeContext ctx, object vecObj, out V3 result)
        {
            result = null;
            if (vecObj == null) return false;
            if (vecObj is V3 v3)
            {
                result = new V3(JsonCodec.SanitizeFloat(v3.X), JsonCodec.SanitizeFloat(v3.Y), JsonCodec.SanitizeFloat(v3.Z));
                return true;
            }
            if (vecObj is IPEVector3 iv3)
            {
                result = ToV3(iv3);
                return true;
            }
            object ox = ctx.Reflection.GetPropOrField(vecObj, "X");
            object oy = ctx.Reflection.GetPropOrField(vecObj, "Y");
            object oz = ctx.Reflection.GetPropOrField(vecObj, "Z");
            if (JsonCodec.TryToFloat(ox, out float x) &&
                JsonCodec.TryToFloat(oy, out float y) &&
                JsonCodec.TryToFloat(oz, out float z))
            {
                result = new V3(JsonCodec.SanitizeFloat(x), JsonCodec.SanitizeFloat(y), JsonCodec.SanitizeFloat(z));
                return true;
            }
            return false;
        }

        private static void ApplyPresetOnPmxView(BridgeContext ctx, string preset, string scope, object scopeTarget, float padding)
        {
            var view = ctx.Connector.View.PmxView;
            var pmx = ctx.GetWorkingPmx();
            ComputeScopeBounds(ctx, pmx, scope, scopeTarget, out V3 min, out V3 max, out bool valid);

            V3 center = valid
                ? new V3((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, (min.Z + max.Z) * 0.5f)
                : new V3(0f, 10f, 0f);

            float dx = valid ? (max.X - min.X) : 10f;
            float dy = valid ? (max.Y - min.Y) : 20f;
            float dz = valid ? (max.Z - min.Z) : 10f;
            float radius = Math.Max(0.5f * (float)Math.Sqrt(dx * dx + dy * dy + dz * dz), 0.5f);

            float fovDeg = ctx.Connector.View.PmxViewSetting != null ? ctx.Connector.View.PmxViewSetting.Perspective : 30f;
            if (fovDeg < 5f || fovDeg > 120f) fovDeg = 30f;
            float halfFovRad = (fovDeg * 0.5f) * (float)(Math.PI / 180.0);
            float dist = (radius / (float)Math.Tan(halfFovRad)) * Math.Max(0.2f, padding);

            V3 dir;
            V3 up = new V3(0f, 1f, 0f);

            switch (preset)
            {
                case "front":
                    dir = new V3(0f, 0f, -1f);
                    break;
                case "back":
                    dir = new V3(0f, 0f, 1f);
                    break;
                case "left":
                    dir = new V3(1f, 0f, 0f);
                    break;
                case "right":
                    dir = new V3(-1f, 0f, 0f);
                    break;
                case "top":
                    dir = NormalizeOr(new V3(0f, 1f, -0.001f), new V3(0f, 1f, 0f));
                    up = new V3(0f, 0f, 1f);
                    break;
                case "bottom":
                    dir = NormalizeOr(new V3(0f, -1f, -0.001f), new V3(0f, -1f, 0f));
                    up = new V3(0f, 0f, -1f);
                    break;
                case "iso_fl":
                    dir = NormalizeOr(new V3(0.6f, 0.35f, -0.75f), new V3(0f, 0f, -1f));
                    break;
                case "iso_fr":
                    dir = NormalizeOr(new V3(-0.6f, 0.35f, -0.75f), new V3(0f, 0f, -1f));
                    break;
                case "iso_bl":
                    dir = NormalizeOr(new V3(0.6f, 0.35f, 0.75f), new V3(0f, 0f, 1f));
                    break;
                case "iso_br":
                    dir = NormalizeOr(new V3(-0.6f, 0.35f, 0.75f), new V3(0f, 0f, 1f));
                    break;
                case "fit":
                {
                    V3 curPos = ToV3(view.CameraPosition);
                    V3 curTgt = ToV3(view.CameraTarget);
                    dir = NormalizeOr(new V3(curPos.X - curTgt.X, curPos.Y - curTgt.Y, curPos.Z - curTgt.Z), new V3(0f, 0f, -1f));
                    up = NormalizeOr(ToV3(view.CameraUpVector), new V3(0f, 1f, 0f));
                    break;
                }
                default:
                    throw new BridgeException("INVALID_PARAMS", "Unknown camera preset '" + preset + "'.");
            }

            V3 pos = new V3(center.X + dir.X * dist, center.Y + dir.Y * dist, center.Z + dir.Z * dist);
            SetCamera(ctx, view, center, pos, up);
        }

        internal static void ComputeScopeBounds(BridgeContext ctx, IPXPmx pmx, string scope, object scopeTarget, out V3 min, out V3 max, out bool valid)
        {
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            int count = 0;

            Action<V3> include = p =>
            {
                if (p == null || float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z)) return;
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
                count++;
            };

            var map = PmxIndexMap.Build(pmx);

            if (scope == "selection")
            {
                var vSel = ctx.Connector.View.PmxView.GetSelectedVertexIndices();
                if (vSel != null && vSel.Length > 0)
                {
                    for (int i = 0; i < vSel.Length; i++)
                    {
                        int vi = vSel[i];
                        if (vi >= 0 && vi < pmx.Vertex.Count) include(pmx.Vertex[vi].Position);
                    }
                }
                if (count == 0)
                {
                    var bSel = ctx.Connector.View.PmxView.GetSelectedBoneIndices();
                    if (bSel != null)
                    {
                        for (int i = 0; i < bSel.Length; i++)
                        {
                            int bi = bSel[i];
                            if (bi >= 0 && bi < pmx.Bone.Count) include(pmx.Bone[bi].Position);
                        }
                    }
                }
            }
            else if (scope == "material" && scopeTarget != null)
            {
                var mat = map.ResolveMaterialObj(scopeTarget, true);
                for (int fi = 0; fi < mat.Faces.Count; fi++)
                {
                    var f = mat.Faces[fi];
                    if (f.Vertex1 != null) include(f.Vertex1.Position);
                    if (f.Vertex2 != null) include(f.Vertex2.Position);
                    if (f.Vertex3 != null) include(f.Vertex3.Position);
                }
            }
            else if (scope == "bone" && scopeTarget != null)
            {
                var bone = map.ResolveBoneObj(scopeTarget, true);
                for (int i = 0; i < pmx.Vertex.Count; i++)
                {
                    var v = pmx.Vertex[i];
                    if ((ReferenceEquals(v.Bone1, bone) && v.Weight1 >= 0.05f) ||
                        (ReferenceEquals(v.Bone2, bone) && v.Weight2 >= 0.05f) ||
                        (ReferenceEquals(v.Bone3, bone) && v.Weight3 >= 0.05f) ||
                        (ReferenceEquals(v.Bone4, bone) && v.Weight4 >= 0.05f))
                    {
                        include(v.Position);
                    }
                }
                if (count == 0)
                    include(bone.Position);
            }

            if (count == 0)
            {
                for (int i = 0; i < pmx.Vertex.Count; i++)
                    include(pmx.Vertex[i].Position);
            }
            if (count == 0)
            {
                for (int i = 0; i < pmx.Bone.Count; i++)
                    include(pmx.Bone[i].Position);
            }

            valid = count > 0;
            min = valid ? new V3(minX, minY, minZ) : new V3(0f, 0f, 0f);
            max = valid ? new V3(maxX, maxY, maxZ) : new V3(0f, 0f, 0f);
        }

        private static V3 ToV3(IPEVector3 v)
        {
            return v == null ? new V3(0f, 0f, 0f) : new V3(JsonCodec.SanitizeFloat(v.X), JsonCodec.SanitizeFloat(v.Y), JsonCodec.SanitizeFloat(v.Z));
        }

        private static V3 NormalizeOr(V3 v, V3 fallback)
        {
            if (v == null) return fallback;
            float len = v.Length();
            if (len < 1e-6f || float.IsNaN(len) || float.IsInfinity(len))
                return fallback;
            return new V3(v.X / len, v.Y / len, v.Z / len);
        }

        private static V3 Cross(V3 a, V3 b)
        {
            return new V3(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);
        }

        private static int[] ColorToArray(Color c)
        {
            return new[] { (int)c.R, (int)c.G, (int)c.B, (int)c.A };
        }

        private static Color ParseColor(object raw, Color fallback)
        {
            if (raw == null) return fallback;
            if (raw is string s)
            {
                try { return ColorTranslator.FromHtml(s); } catch { return fallback; }
            }
            var v4 = JsonCodec.ParseV4(raw, null);
            if (v4 != null)
            {
                bool unit = v4.X <= 1f && v4.Y <= 1f && v4.Z <= 1f && v4.W <= 1f;
                int r = ClampByte(unit ? v4.X * 255f : v4.X);
                int g = ClampByte(unit ? v4.Y * 255f : v4.Y);
                int b = ClampByte(unit ? v4.Z * 255f : v4.Z);
                int a = ClampByte(unit ? v4.W * 255f : v4.W);
                return Color.FromArgb(a, r, g, b);
            }
            return fallback;
        }

        private static int ClampByte(float v)
        {
            int i = (int)Math.Round(v);
            if (i < 0) return 0;
            if (i > 255) return 255;
            return i;
        }
    }
}
