using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PEPlugin.Pmx;

namespace PmxAgentBridge.Core
{
    /// <summary>
    /// Defensive, cached reflection & Win32 P/Invoke helper for PmxEditor internals
    /// (PmxForm, PMXView, TransformView, D3DManager, PluginManager, PmxAnalyzeData).
    /// All reflection lookups are null-safe so version differences degrade gracefully.
    /// </summary>
    public sealed class InternalReflection
    {
        private const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags AnyMember = AnyInstance | AnyStatic;

        private const uint PW_RENDERFULLCONTENT = 0x00000002;
        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_RESTORE = 9;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private readonly Dictionary<string, Type> _typeCache = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly Dictionary<string, MemberInfo> _memberCache = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);

        // ---------------------------------------------------------------------
        // Win32 Window Helpers
        // ---------------------------------------------------------------------

        public bool RestoreWindowNoActivate(Form form)
        {
            if (form == null || form.IsDisposed) return false;
            try
            {
                if (!form.Visible)
                    form.Visible = true;
                if (form.WindowState == FormWindowState.Minimized)
                {
                    ShowWindow(form.Handle, SW_SHOWNOACTIVATE);
                    if (form.WindowState == FormWindowState.Minimized)
                        ShowWindow(form.Handle, SW_RESTORE);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool FocusWindow(Form form)
        {
            if (form == null || form.IsDisposed) return false;
            try
            {
                if (!form.Visible) form.Visible = true;
                if (form.WindowState == FormWindowState.Minimized)
                    ShowWindow(form.Handle, SW_RESTORE);
                form.Activate();
                SetForegroundWindow(form.Handle);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public Bitmap CaptureWindowBitmap(Form form)
        {
            if (form == null || form.IsDisposed)
                return null;

            int w = Math.Max(1, form.Width);
            int h = Math.Max(1, form.Height);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            try
            {
                bool ok = false;
                if (form.IsHandleCreated)
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            ok = PrintWindow(form.Handle, hdc, PW_RENDERFULLCONTENT);
                            if (!ok)
                                ok = PrintWindow(form.Handle, hdc, 0);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                    }
                }
                if (!ok)
                {
                    form.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                return null;
            }
        }

        // ---------------------------------------------------------------------
        // Generic Type & Member Lookup
        // ---------------------------------------------------------------------

        public Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            if (_typeCache.TryGetValue(fullName, out Type cached))
                return cached;

            Type found = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    found = asm.GetType(fullName, false);
                    if (found != null) break;
                }
                catch { }
            }
            _typeCache[fullName] = found;
            return found;
        }

        public object GetPropOrField(object instance, string name)
        {
            if (instance == null || string.IsNullOrEmpty(name)) return null;
            var t = instance.GetType();
            var key = t.FullName + "::PF::" + name;
            if (!_memberCache.TryGetValue(key, out MemberInfo m))
            {
                m = (MemberInfo)t.GetProperty(name, AnyInstance) ?? t.GetField(name, AnyInstance);
                _memberCache[key] = m;
            }
            if (m is PropertyInfo pi) return pi.GetValue(instance, null);
            if (m is FieldInfo fi) return fi.GetValue(instance);
            return null;
        }

        public bool SetPropOrField(object instance, string name, object value)
        {
            if (instance == null || string.IsNullOrEmpty(name)) return false;
            var t = instance.GetType();
            var key = t.FullName + "::PF::" + name;
            if (!_memberCache.TryGetValue(key, out MemberInfo m))
            {
                m = (MemberInfo)t.GetProperty(name, AnyInstance) ?? t.GetField(name, AnyInstance);
                _memberCache[key] = m;
            }
            try
            {
                if (m is PropertyInfo pi && pi.CanWrite)
                {
                    pi.SetValue(instance, value, null);
                    return true;
                }
                if (m is FieldInfo fi)
                {
                    fi.SetValue(instance, value);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public object InvokeMethod(object instance, string methodName, params object[] args)
        {
            if (instance == null || string.IsNullOrEmpty(methodName)) return null;
            var t = instance.GetType();
            var method = FindMatchingMethod(t, methodName, AnyInstance, args);
            if (method == null) return null;
            return method.Invoke(instance, args);
        }

        public object InvokeStatic(string typeFullName, string methodName, params object[] args)
        {
            var t = FindType(typeFullName);
            if (t == null) return null;
            var method = FindMatchingMethod(t, methodName, AnyStatic, args);
            if (method == null) return null;
            return method.Invoke(null, args);
        }

        private static MethodInfo FindMatchingMethod(Type type, string name, BindingFlags flags, object[] args)
        {
            int argCount = args?.Length ?? 0;
            var methods = type.GetMethods(flags);
            MethodInfo fallback = null;
            for (int i = 0; i < methods.Length; i++)
            {
                var m = methods[i];
                if (!string.Equals(m.Name, name, StringComparison.Ordinal))
                    continue;
                var ps = m.GetParameters();
                if (ps.Length != argCount)
                    continue;
                bool exact = true;
                for (int j = 0; j < argCount; j++)
                {
                    if (args[j] == null)
                    {
                        if (ps[j].ParameterType.IsValueType && Nullable.GetUnderlyingType(ps[j].ParameterType) == null)
                        {
                            exact = false;
                            break;
                        }
                    }
                    else if (!ps[j].ParameterType.IsInstanceOfType(args[j]))
                    {
                        exact = false;
                        break;
                    }
                }
                if (exact) return m;
                if (fallback == null) fallback = m;
            }
            return fallback;
        }

        // ---------------------------------------------------------------------
        // PmxForm Helpers
        // ---------------------------------------------------------------------

        /// <summary>
        /// Reads PmxForm.IsEditValue, which is PmxEditor's actual unsaved-changes (dirty) flag:
        ///   UndoManager.IsCutDown || (UndoManager.UndoCount != UndoCountOnSave).
        /// Note: PmxForm.IsSaved only tracks whether SavePMX has been invoked since OpenPMX (it is
        /// reset to false on OpenPMX so Ctrl+S knows whether to prompt Save As), NOT whether the
        /// model has unsaved edits.
        /// Returns null if the property cannot be read reliably.
        /// </summary>
        public bool? GetIsDirty(Form mainForm)
        {
            if (mainForm == null || mainForm.IsDisposed) return null;
            try
            {
                var v = GetPropOrField(mainForm, "IsEditValue");
                if (v is bool b) return b;
            }
            catch { }
            return null;
        }

        public bool? GetIsSaved(Form mainForm)
        {
            bool? dirty = GetIsDirty(mainForm);
            return dirty.HasValue ? (bool?)(!dirty.Value) : null;
        }

        /// <summary>
        /// Synchronizes PmxForm's saved-state bookkeeping after Connector.Form.SavePMXFile/SavePMDFile
        /// (which only writes m_pmx.ToFile without updating UndoCountOnSave / IsCutDown / IsSaved).
        /// </summary>
        public void MarkSaved(Form mainForm)
        {
            if (mainForm == null || mainForm.IsDisposed) return;
            try
            {
                var undoMgr = GetPropOrField(mainForm, "UndoManager");
                if (undoMgr != null)
                {
                    var undoCountObj = GetPropOrField(undoMgr, "UndoCount");
                    if (undoCountObj is int undoCount)
                        SetPropOrField(mainForm, "UndoCountOnSave", undoCount);
                    SetPropOrField(undoMgr, "IsCutDown", false);
                }
                SetPropOrField(mainForm, "IsSaved", true);
            }
            catch { }
        }

        public int? GetUndoCountOnSave(Form mainForm)
        {
            try
            {
                var v = GetPropOrField(mainForm, "UndoCountOnSave");
                return v is int i ? (int?)i : null;
            }
            catch { return null; }
        }

        public object GetInternalPmx(Form mainForm)
        {
            try
            {
                return GetPropOrField(mainForm, "Pmx") ?? GetPropOrField(mainForm, "m_pmx");
            }
            catch { return null; }
        }

        public bool OpenFile(Form mainForm, string path, float scale = 1f, bool fixEdge = false, bool emiAmb = false, bool formChange = false)
        {
            var res = InvokeMethod(mainForm, "OpenFile", path, scale, fixEdge, emiAmb, formChange);
            return res is bool b && b;
        }

        public bool JoinFile(Form mainForm, string path, float scale = 1f, bool fixEdge = false, bool emiAmb = false, bool autoBone = true, bool calcBonePos = false, bool mergeBone = true)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "JoinFile", AnyInstance,
                new object[] { path, scale, fixEdge, emiAmb, autoBone, calcBonePos, mergeBone });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { path, scale, fixEdge, emiAmb, autoBone, calcBonePos, mergeBone });
            return true;
        }

        public bool ExportFile(Form mainForm, string path)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "ExportFile", AnyInstance, new object[] { path });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { path });
            return true;
        }

        public bool JoinMaterials(Form mainForm, int[] indices)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "JoinMaterials", AnyInstance, new object[] { indices });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { indices });
            return true;
        }

        public bool JoinSameMaterial(Form mainForm, float colorTolerance = 0f, bool showMessage = false)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "JoinSameMaterial", AnyInstance, new object[] { colorTolerance, showMessage });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { colorTolerance, showMessage });
            return true;
        }

        public bool DuplicateMaterialParts(Form mainForm, int[] indices, bool copyVertex = true, bool copyMorph = true)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "DuplicateMaterialParts", AnyInstance, new object[] { indices, copyVertex, copyMorph });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { indices, copyVertex, copyMorph });
            return true;
        }

        public int? JoinMorph(Form mainForm, int[] indices, bool addMode = true)
        {
            var res = InvokeMethod(mainForm, "JoinMorph", indices, addMode);
            return res is int idx ? (int?)idx : null;
        }

        public bool JoinToGroupMorph(Form mainForm, int[] indices, bool flip = false)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "JoinToGroupMorph", AnyInstance, new object[] { indices, flip });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { indices, flip });
            return true;
        }

        public bool RemoveBones(Form mainForm, int[] indices, bool transWeight = true, bool recordUndo = true)
        {
            if (mainForm == null) return false;
            var m = FindMatchingMethod(mainForm.GetType(), "RemoveBones", AnyInstance, new object[] { indices, transWeight, recordUndo });
            if (m == null) return false;
            m.Invoke(mainForm, new object[] { indices, transWeight, recordUndo });
            return true;
        }

        public bool InvokeMenuAction(object formOrView, string actionName)
        {
            if (formOrView == null || string.IsNullOrWhiteSpace(actionName))
                return false;

            var t = formOrView.GetType();
            var normalized = actionName.Trim();

            // 1. Try ToolStripItem field (e.g. "MenuItem_Vertex_Normalize")
            var field = t.GetField(normalized, AnyInstance) ?? t.GetField("MenuItem_" + normalized, AnyInstance);
            if (field != null && field.GetValue(formOrView) is ToolStripItem tsi)
            {
                tsi.PerformClick();
                return true;
            }

            // 2. Try Click handler method (e.g. "MenuItem_Vertex_Normalize_Click")
            string[] candidates =
            {
                normalized,
                normalized + "_Click",
                "MenuItem_" + normalized + "_Click"
            };
            foreach (var cand in candidates)
            {
                var m = t.GetMethod(cand, AnyInstance);
                if (m != null)
                {
                    var ps = m.GetParameters();
                    if (ps.Length == 0)
                    {
                        m.Invoke(formOrView, null);
                        return true;
                    }
                    if (ps.Length == 2)
                    {
                        m.Invoke(formOrView, new object[] { formOrView, EventArgs.Empty });
                        return true;
                    }
                }
            }

            return false;
        }

        public string[] ListMenuActions(object formOrView)
        {
            if (formOrView == null) return new string[0];
            var names = new SortedSet<string>(StringComparer.Ordinal);
            var t = formOrView.GetType();
            foreach (var f in t.GetFields(AnyInstance))
            {
                if (typeof(ToolStripItem).IsAssignableFrom(f.FieldType))
                    names.Add(f.Name);
            }
            foreach (var m in t.GetMethods(AnyInstance))
            {
                if (m.Name.StartsWith("MenuItem_", StringComparison.Ordinal) && m.Name.EndsWith("_Click", StringComparison.Ordinal))
                    names.Add(m.Name);
            }
            var arr = new string[names.Count];
            names.CopyTo(arr);
            return arr;
        }

        // ---------------------------------------------------------------------
        // PMXView / D3DManager / TransformView Helpers
        // ---------------------------------------------------------------------

        public Bitmap GetPmxViewPaneImage(object pmxView, int paneIndex, bool render = true)
        {
            try
            {
                var pmxDraw = GetPropOrField(pmxView, "PmxDraw");
                var manager = GetPropOrField(pmxDraw, "Manager");
                if (manager == null) return null;
                return InvokeMethod(manager, "GetRenderImage", paneIndex, render) as Bitmap;
            }
            catch
            {
                return null;
            }
        }

        public bool? GetMultiViewMode(object pmxView)
        {
            try
            {
                var pmxDraw = GetPropOrField(pmxView, "PmxDraw");
                var manager = GetPropOrField(pmxDraw, "Manager");
                var val = GetPropOrField(manager, "IsMultiRender");
                return val is bool b ? (bool?)b : null;
            }
            catch { return null; }
        }

        public bool SetMultiViewMode(object pmxView, bool enabled)
        {
            try
            {
                var current = GetMultiViewMode(pmxView);
                if (current.HasValue && current.Value == enabled)
                    return true;
                return InvokeMenuAction(pmxView, "MenuItem_MultiView");
            }
            catch { return false; }
        }

        public bool ResetCameraController(object pmxView, bool render = true)
        {
            try
            {
                var pmxDraw = GetPropOrField(pmxView, "PmxDraw");
                var cc = GetPropOrField(pmxDraw, "CC");
                if (cc == null) return false;
                InvokeMethod(cc, "Reset", render);
                return true;
            }
            catch { return false; }
        }

        public bool FitCameraSelectedFace(object pmxView)
        {
            try
            {
                var pmxDraw = GetPropOrField(pmxView, "PmxDraw");
                if (pmxDraw == null) return false;
                var m = pmxDraw.GetType().GetMethod("FitCamera_SelectedFace", AnyInstance);
                if (m == null) return false;
                m.Invoke(pmxDraw, null);
                return true;
            }
            catch { return false; }
        }

        public object GetTransformDraw(object transformView)
        {
            return GetPropOrField(transformView, "TransDraw");
        }

        public bool TransformViewLoadVmd(object transformView, string path)
        {
            var td = GetTransformDraw(transformView);
            if (td == null) return false;
            var m = FindMatchingMethod(td.GetType(), "SetVmd", AnyInstance, new object[] { path });
            if (m == null) return false;
            m.Invoke(td, new object[] { path });
            return true;
        }

        public bool TransformViewUpdateMotionFrame(object transformView, int vmdFrame)
        {
            return TransformViewUpdateMotionFrame(transformView, vmdFrame, out _, out _, out _);
        }

        /// <summary>
        /// Seeks TransformView's loaded VMD motion to a standard 30fps VMD frame index.
        /// PmxEditor's VmdMotionFrameBase initializes m_baseFrameCount = 30 and m_fps = 60, and
        /// VmdModelMotion.SetVmd(Vmd) multiplies every loaded bone/morph/IK keyframe's FrameIndex
        /// by (m_fps / m_baseFrameCount) = 2 so internal playback runs in 60fps half-frame ticks.
        /// PMXDrawTransform.UpdateMotionState(int frame) takes that internal scaled tick index,
        /// NOT the raw 30fps VMD frame number.
        /// </summary>
        public bool TransformViewUpdateMotionFrame(
            object transformView,
            int vmdFrame,
            out int appliedInternalFrame,
            out int frameScale,
            out int lastVmdFrame)
        {
            appliedInternalFrame = 0;
            frameScale = 2;
            lastVmdFrame = 0;

            var td = GetTransformDraw(transformView);
            if (td == null) return false;

            // Read actual scale factor (m_fps / m_baseFrameCount, normally 60 / 30 = 2) from TransDraw.Motion
            var motion = GetPropOrField(td, "Motion");
            if (motion != null)
            {
                int fps = TryReadIntMember(motion, "FPS", "m_fps", 60);
                int baseFps = TryReadIntMember(motion, "m_baseFrameCount", null, 30);
                frameScale = (baseFps > 0 && fps >= baseFps) ? Math.Max(1, fps / baseFps) : 2;
                int rawLast = TryReadIntMember(motion, "LastFrame", "m_lastFrame", 0);
                lastVmdFrame = rawLast > 0 ? (rawLast / frameScale) : 0;
            }

            int requestedInternal = Math.Max(0, vmdFrame) * frameScale;
            var m = FindMatchingMethod(td.GetType(), "UpdateMotionState", AnyInstance, new object[] { requestedInternal });
            if (m == null) return false;

            object res = m.Invoke(td, new object[] { requestedInternal });
            appliedInternalFrame = res is int norm && norm >= 0 ? norm : requestedInternal;

            // Keep TransDraw.CurrentFrame synchronized so subsequent UpdateTransform() calls stay on this frame
            SetPropOrField(td, "CurrentFrame", appliedInternalFrame);

            // Also sync VMD morph weights into TransDraw.MorphRate so TransformView.UpdateView()
            // (which invokes UpdateTransform -> UpdateMorphValue(MorphRate) when EnableMotion is false)
            // preserves facial/morph keys at the sought frame.
            if (motion != null)
            {
                try
                {
                    if (InvokeMethod(motion, "GetMorphState", appliedInternalFrame) is float[] vmdMorphs &&
                        GetPropOrField(td, "MorphRate") is float[] morphRate &&
                        vmdMorphs.Length == morphRate.Length)
                    {
                        Array.Copy(vmdMorphs, morphRate, vmdMorphs.Length);
                    }
                }
                catch { }
            }

            return true;
        }

        private int TryReadIntMember(object instance, string primaryName, string fallbackName, int defaultValue)
        {
            try
            {
                object val = GetPropOrField(instance, primaryName);
                if (val == null && !string.IsNullOrEmpty(fallbackName))
                    val = GetPropOrField(instance, fallbackName);
                if (val is int i) return i;
            }
            catch { }
            return defaultValue;
        }

        public bool TransformViewSetPhysics(object transformView, bool enabled)
        {
            var td = GetTransformDraw(transformView);
            if (td == null) return false;
            return SetPropOrField(td, "EnablePhysics", enabled);
        }

        public object TransformViewGetTransformedShapePmx(object transformView)
        {
            var td = GetTransformDraw(transformView);
            if (td == null) return null;
            return InvokeMethod(td, "GetTransformedShapePmx");
        }

        // ---------------------------------------------------------------------
        // PluginManager Helpers (Import / Export / Checker Plugins)
        // ---------------------------------------------------------------------

        public object GetPluginManager(Form mainForm)
        {
            var pm = GetPropOrField(mainForm, "PluginManager");
            if (pm != null) return pm;
            var t = FindType("PmxEditor.PluginManager");
            if (t == null) return null;
            var prop = t.GetProperty("PluginManagerS", AnyStatic);
            return prop?.GetValue(null, null);
        }

        public List<Dictionary<string, object>> GetImportPlugins(Form mainForm)
        {
            return ReadPluginTable(GetPluginManager(mainForm), "ImportTable", "import");
        }

        public List<Dictionary<string, object>> GetExportPlugins(Form mainForm)
        {
            return ReadPluginTable(GetPluginManager(mainForm), "ExportTable", "export");
        }

        public List<Dictionary<string, object>> GetCheckerPlugins(Form mainForm)
        {
            var list = new List<Dictionary<string, object>>();
            try
            {
                var pm = GetPluginManager(mainForm);
                if (pm == null) return list;
                var arr = GetPropOrField(pm, "m_checkerInfos") as IEnumerable;
                if (arr == null) return list;

                int idx = 0;
                foreach (var info in arr)
                {
                    if (info == null) { idx++; continue; }
                    var plugin = GetPropOrField(info, "Plugin");
                    string name = GetPropOrField(plugin, "Name") as string ?? GetPropOrField(info, "Name") as string ?? "";
                    string version = GetPropOrField(plugin, "Version") as string ?? "";
                    string desc = GetPropOrField(plugin, "Description") as string ?? "";
                    string asmPath = GetPropOrField(info, "AssemblyPath") as string ?? GetPropOrField(info, "Path") as string ?? "";
                    string className = plugin != null ? plugin.GetType().FullName : (GetPropOrField(info, "ClassName") as string ?? "");

                    list.Add(new Dictionary<string, object>
                    {
                        ["id"] = "checker:" + idx,
                        ["kind"] = "checker",
                        ["index"] = idx,
                        ["name"] = name,
                        ["version"] = version,
                        ["description"] = desc,
                        ["assemblyPath"] = asmPath,
                        ["className"] = className
                    });
                    idx++;
                }
            }
            catch { }
            return list;
        }

        private List<Dictionary<string, object>> ReadPluginTable(object pm, string propName, string kind)
        {
            var list = new List<Dictionary<string, object>>();
            if (pm == null) return list;
            try
            {
                var table = GetPropOrField(pm, propName) as IDictionary;
                if (table == null) return list;
                int idx = 0;
                foreach (DictionaryEntry entry in table)
                {
                    string ext = entry.Key != null ? entry.Key.ToString() : "";
                    var val = entry.Value;
                    if (val is IEnumerable infos && !(val is string))
                    {
                        foreach (var info in infos)
                        {
                            AddExtPluginInfo(list, kind, ext, info, idx++);
                        }
                    }
                    else if (val != null)
                    {
                        AddExtPluginInfo(list, kind, ext, val, idx++);
                    }
                }
            }
            catch { }
            return list;
        }

        private void AddExtPluginInfo(List<Dictionary<string, object>> list, string kind, string ext, object info, int idx)
        {
            var plugin = GetPropOrField(info, "Plugin");
            string caption = GetPropOrField(plugin, "Caption") as string ?? "";
            string pluginExt = GetPropOrField(plugin, "Ext") as string ?? ext;
            string name = GetPropOrField(plugin, "Name") as string ?? caption;
            string version = GetPropOrField(plugin, "Version") as string ?? "";
            string desc = GetPropOrField(plugin, "Description") as string ?? "";
            string asmPath = GetPropOrField(info, "AssemblyPath") as string ?? GetPropOrField(info, "Path") as string ?? "";
            string className = plugin != null ? plugin.GetType().FullName : "";

            list.Add(new Dictionary<string, object>
            {
                ["id"] = kind + ":" + idx,
                ["kind"] = kind,
                ["index"] = idx,
                ["ext"] = pluginExt,
                ["caption"] = caption,
                ["menuText"] = !string.IsNullOrEmpty(caption) ? caption : pluginExt,
                ["cleanMenuText"] = !string.IsNullOrEmpty(caption) ? caption : pluginExt,
                ["name"] = name,
                ["version"] = version,
                ["description"] = desc,
                ["assemblyPath"] = asmPath,
                ["className"] = className
            });
        }

        public bool CanImportExt(Form mainForm, string ext)
        {
            var pm = GetPluginManager(mainForm);
            var res = InvokeMethod(pm, "CanImportExt", ext);
            return res is bool b && b;
        }

        public IPXPmx ImportAtExt(Form mainForm, string ext, string path)
        {
            var pm = GetPluginManager(mainForm);
            return InvokeMethod(pm, "ImportAtExt", ext, path) as IPXPmx;
        }

        public bool CanExportExt(Form mainForm, string ext)
        {
            var pm = GetPluginManager(mainForm);
            var res = InvokeMethod(pm, "CanExportExt", ext);
            return res is bool b && b;
        }

        public bool ExportAtExt(Form mainForm, string ext, IPXPmx pmx, string path)
        {
            var pm = GetPluginManager(mainForm);
            if (pm == null) return false;
            var m = FindMatchingMethod(pm.GetType(), "ExportAtExt", AnyInstance, new object[] { ext, pmx, path });
            if (m == null) return false;
            m.Invoke(pm, new object[] { ext, pmx, path });
            return true;
        }

        public string RunPluginCheckers(Form mainForm, bool includeOk = false, bool includeWarn = true, bool includeError = true)
        {
            try
            {
                var pm = GetPluginManager(mainForm);
                var pmxS = GetInternalPmx(mainForm);
                if (pm == null || pmxS == null) return null;
                return InvokeMethod(pm, "CheckPmx", pmxS, includeOk, includeWarn, includeError) as string;
            }
            catch
            {
                return null;
            }
        }

        // ---------------------------------------------------------------------
        // PmxAnalyzeData & PmxAnalyzeText (55+ Official Integrity Checks)
        // ---------------------------------------------------------------------

        public Dictionary<string, object> RunPmxAnalyze(Form mainForm)
        {
            var pmxS = GetInternalPmx(mainForm);
            if (pmxS == null) return null;

            var analyzeType = FindType("PmxEditor.PmxAnalyzeData");
            if (analyzeType == null) return null;

            try
            {
                var data = Activator.CreateInstance(analyzeType);
                InvokeMethod(data, "Update", pmxS);

                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var prop in analyzeType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!prop.CanRead || prop.Name == "AnalyzePmx")
                        continue;
                    try
                    {
                        var val = prop.GetValue(data, null);
                        if (val is bool || val is int || val is int[] || val is string)
                            result[prop.Name] = val;
                    }
                    catch { }
                }
                return result;
            }
            catch
            {
                return null;
            }
        }

        public string GetPmxAnalyzeText(Form mainForm, int filterValue = 0)
        {
            var pmxS = GetInternalPmx(mainForm);
            if (pmxS == null) return null;
            var textType = FindType("PmxEditor.PmxAnalyzeText");
            if (textType == null) return null;
            try
            {
                foreach (var m in textType.GetMethods(AnyStatic))
                {
                    if (m.Name != "InfoText") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType.IsInstanceOfType(pmxS))
                    {
                        object enumVal = ps[1].ParameterType.IsEnum
                            ? Enum.ToObject(ps[1].ParameterType, filterValue)
                            : (object)filterValue;
                        return m.Invoke(null, new[] { pmxS, enumVal }) as string;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
