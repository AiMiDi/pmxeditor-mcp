using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using PEPlugin;
using PmxAgentBridge.Handlers;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Core
{
    /// <summary>
    /// General-purpose WinForms automation engine for third-party PmxEditor plugins,
    /// including automatic detection of installed GUI plugins, adapter profiles for
    /// popular PE GUI plugins (Surface Editor, UVEditor, HighPoly, MamboSode, MetroFramework, etc.),
    /// control tree inspection, verified read/write/click operations, and per-part parameter presets.
    /// </summary>
    public static class PluginUiAutomation
    {
        private static readonly BindingFlags AnyInstance =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, AssemblyGuiProbe> AssemblyGuiCache =
            new Dictionary<string, AssemblyGuiProbe>(StringComparer.OrdinalIgnoreCase);

        private sealed class AssemblyGuiProbe
        {
            public bool HasGui;
            public string[] FormTypes;
        }

        public sealed class PluginAdapterDef
        {
            public string Id;
            public string DisplayName;
            public string Category;
            public string Summary;
            public string[] AssemblyFileHints;
            public string[] ClassNameHints;
            public string[] MenuTextHints;
            public string[] FormTypeHints;
            public string[] KeyControls;
            public string[] ModelSpecificControls;
            public bool HasDedicatedOp;
            public string DedicatedOp;
        }

        private static readonly PluginAdapterDef[] BuiltinAdapters = new[]
        {
            new PluginAdapterDef
            {
                Id = "surface_editor",
                DisplayName = "曲面自动设定插件 (PMDESurfaceEditor)",
                Category = "physics",
                Summary = "曲面骨骼/刚体/Joint自动生成与参数调整（支持专用 plugin.surface_control 与全控件读写/预设）",
                AssemblyFileHints = new[] { "曲线自动设定插件.dll", "PMDESurfaceEditor.dll", "SurfaceEditor.dll" },
                ClassNameHints = new[] { "PMDESurfaceEditor." },
                MenuTextHints = new[] { "曲面自动设定", "曲面自動設定" },
                FormTypeHints = new[] { "PMDESurfaceEditor.GUI.MainForm" },
                KeyControls = new[]
                {
                    "radioPMXModel", "radioPMDModel", "btnGetModel",
                    "radioSVGetView", "radioSVShowView", "btnSelVertices",
                    "nudSplitH", "nudSplitC",
                    "radioSurfaceOpen", "radioSurfaceClose",
                    "cbCurveHeight", "cbCurveCircle",
                    "comboBoxJBone", "comboBoxJBody", "checkJointedWeight",
                    "listEnableSideJoint", "btnInit", "btnAnchor", "btnParameter"
                },
                ModelSpecificControls = new[]
                {
                    "comboBoxJBone", "comboBoxJBody", "boneControl/comboBoxFrameBone",
                    "nswtBone/nudFrom", "nswtBone/nudTo",
                    "nswtBody/nudFrom", "nswtBody/nudTo",
                    "nswtJoint/nudFrom", "nswtJoint/nudTo",
                    "nswtSideJoint/nudFrom", "nswtSideJoint/nudTo"
                },
                HasDedicatedOp = true,
                DedicatedOp = "plugin.surface_control"
            },
            new PluginAdapterDef
            {
                Id = "high_poly",
                DisplayName = "曲面细分插件 (HighPoly)",
                Category = "mesh",
                Summary = "选区曲面细分/高模化插件",
                AssemblyFileHints = new[] { "HighPoly_12.dll", "HighPoly.dll" },
                ClassNameHints = new[] { "HighPoly" },
                MenuTextHints = new[] { "ハイポリ化", "曲面细分" },
                FormTypeHints = new[] { "PECSScriptPlugin.myForm" },
                KeyControls = new[] { "ChBx", "ChBx2" }
            },
            new PluginAdapterDef
            {
                Id = "spherical_normal",
                DisplayName = "法线球面化插件 (SphericalNormal)",
                Category = "mesh",
                Summary = "将选定顶点法线按球心重新计算",
                AssemblyFileHints = new[] { "SphericalNormal.dll" },
                ClassNameHints = new[] { "SphericalNormal" },
                MenuTextHints = new[] { "法線球面化", "法线球面化" },
                FormTypeHints = new[] { "PECSScriptPlugin.myForm" }
            },
            new PluginAdapterDef
            {
                Id = "uv_editor",
                DisplayName = "UV エディタ (UVEditor)",
                Category = "uv",
                Summary = "UV 视图编辑、接收/发送模型与选区、旋转/缩放/平移 UV",
                AssemblyFileHints = new[] { "UVEditor.dll" },
                ClassNameHints = new[] { "MyUVEditor." },
                MenuTextHints = new[] { "UVエディタ", "UVEditor" },
                FormTypeHints = new[] { "MyUVEditor.Form1" },
                KeyControls = new[]
                {
                    "_recievemodel", "_sendmodel", "_selectrecieve", "_selectsend",
                    "_materialSelectbox", "Angle", "button_rot", "ScaleX", "ScaleY", "button_scale",
                    "ValueTextX", "ValueTextY", "button_move"
                },
                ModelSpecificControls = new[] { "_materialSelectbox", "morph_comboBox" }
            },
            new PluginAdapterDef
            {
                Id = "uv_layout",
                DisplayName = "UV 展開図",
                Category = "uv",
                Summary = "导出材质 UV 展开图",
                AssemblyFileHints = new[] { "UV展開図.dll" },
                MenuTextHints = new[] { "UV展開図" },
                FormTypeHints = new[] { "PECSScriptPlugin.Form1" }
            },
            new PluginAdapterDef
            {
                Id = "semi_standard_bones",
                DisplayName = "准标准骨骼添加 (PMX)",
                Category = "rigging",
                Summary = "自动添加上半身2、手臂捩、手腕捩、足IK亲等准标准骨骼",
                AssemblyFileHints = new[] { "准标准骨骼添加 PMX.dll", "SemiStandardBonesPMX.dll" },
                ClassNameHints = new[] { "SemiStandardBonesPMX." },
                MenuTextHints = new[] { "准标准骨骼添加", "準標準ボーン追加" },
                FormTypeHints = new[] { "SemiStandardBonesPMX.Form1" },
                KeyControls = new[] { "checkAllParent", "checkAutoBoneList", "checkElbowPosOffset", "checkLegDControll", "checkThumbLocalAxis", "listMaterials" },
                ModelSpecificControls = new[] { "listMaterials" }
            },
            new PluginAdapterDef
            {
                Id = "mambo_sode",
                DisplayName = "manbo 袖子制作器 (MamboSode)",
                Category = "physics",
                Summary = "袖筒/荷叶边骨骼与物理自动生成",
                AssemblyFileHints = new[] { "MamboSode.dll" },
                ClassNameHints = new[] { "MamboSode." },
                MenuTextHints = new[] { "manbo袖子", "MamboSode" },
                FormTypeHints = new[] { "MamboSode.frmMamboSode" },
                KeyControls = new[] { "tabControlMamboSode", "buttonTubeRun", "buttonFrillRun" }
            },
            new PluginAdapterDef
            {
                Id = "multi_param",
                DisplayName = "多功能信息处理 (PMXE Multi-Param / Metro)",
                Category = "physics",
                Summary = "骨骼/刚体/Joint 批量参数与贝塞尔曲线插值（MetroFramework 控件适配）",
                AssemblyFileHints = new[] { "PMXE用の多機能パラメータの処理.dll" },
                ClassNameHints = new[] { "PE多功能信息处理插件." },
                MenuTextHints = new[] { "多功能信息处理" },
                FormTypeHints = new[] { "PE多功能信息处理插件.Metroform", "PE多功能信息处理插件.JointBezierMode", "PE多功能信息处理插件.BodyBezierMode", "PE多功能信息处理插件.JointBezierModeSetAll" },
                KeyControls = new[] { "ALLTAB", "AutomaticRadioButton", "ManualRadioButton", "AnalyseBone" }
            },
            new PluginAdapterDef
            {
                Id = "round_zero",
                DisplayName = "向0取整 (Sevrunear)",
                Category = "mesh",
                Summary = "按精度将顶点/材质/骨骼/刚体/关节坐标数值向 0 取整",
                AssemblyFileHints = new[] { "向0取整.dll" },
                MenuTextHints = new[] { "向0取整" },
                FormTypeHints = new[] { "PECSScriptPlugin.SevrunearPEPluginMarukunaruForm" },
                KeyControls = new[] { "vertexButton", "vertexRoundBox", "boneButton", "boneRoundBox", "selectOnlyButton", "nearZeroOnlyButton", "processButton" }
            },
            new PluginAdapterDef
            {
                Id = "grips",
                DisplayName = "Grips 手势骨骼",
                Category = "rigging",
                Summary = "手指握拳/控制骨骼生成",
                AssemblyFileHints = new[] { "Grips.dll" },
                ClassNameHints = new[] { "PalmNFist." },
                MenuTextHints = new[] { "Grips" },
                FormTypeHints = new[] { "PalmNFist.Form1" },
                KeyControls = new[] { "btnrRun", "btnCancel", "chBoneFrame_L" }
            },
            new PluginAdapterDef
            {
                Id = "conversation_set",
                DisplayName = "会話仕様プラグイン NEO",
                Category = "morph",
                Summary = "对话口型与表情批量设置",
                AssemblyFileHints = new[] { "M_ConversationSet_NEO.dll" },
                ClassNameHints = new[] { "M_ConversationSet_NEO2." },
                MenuTextHints = new[] { "会話仕様プラグインNEO" },
                FormTypeHints = new[] { "M_ConversationSet_NEO2.MainForm" },
                KeyControls = new[] { "exec" }
            },
            new PluginAdapterDef
            {
                Id = "weight_bone_convert",
                DisplayName = "ウェイトボーン番号変換",
                Category = "rigging",
                Summary = "批量替换顶点权重关联的骨骼编号",
                AssemblyFileHints = new[] { "sh5PmdEditorPlugin.dll" },
                ClassNameHints = new[] { "sh5PmdEditorPlugin." },
                MenuTextHints = new[] { "ウェイトボーン番号変換" },
                FormTypeHints = new[] { "sh5PmdEditorPlugin.Form1" }
            },
            new PluginAdapterDef
            {
                Id = "size_change",
                DisplayName = "サイズ変更 (SizeChangeUI)",
                Category = "transform",
                Summary = "按比例整体缩放模型与描边",
                AssemblyFileHints = new[] { "SizeChangeUI.dll" },
                ClassNameHints = new[] { "SystemPlugin.SizeChange" },
                MenuTextHints = new[] { "サイズ変更" },
                FormTypeHints = new[] { "SystemPlugin.SizeChangeForm" },
                KeyControls = new[] { "txtScale", "trkScale", "chkEdge", "chkEnableUIM", "btnRun" }
            },
            new PluginAdapterDef
            {
                Id = "position_offset",
                DisplayName = "位置オフセット (PositionOffset)",
                Category = "transform",
                Summary = "按 XYZ 偏移顶点/骨骼/刚体/关节",
                AssemblyFileHints = new[] { "PositionOffset.dll" },
                ClassNameHints = new[] { "PositionOffset." },
                MenuTextHints = new[] { "位置オフセット" },
                FormTypeHints = new[] { "PositionOffset.PosForm" },
                KeyControls = new[] { "txtX", "txtY", "txtZ", "chkVertex", "chkBone", "chkBody", "chkJoint", "btnOK", "btnCancel" }
            },
            new PluginAdapterDef
            {
                Id = "position_fit",
                DisplayName = "位置揃え／等配置 (PositionFit)",
                Category = "transform",
                Summary = "选中对象按轴对齐与等距排列",
                AssemblyFileHints = new[] { "PositionFit.dll" },
                ClassNameHints = new[] { "PEPluginLib.PosFit" },
                MenuTextHints = new[] { "位置揃え" },
                FormTypeHints = new[] { "PEPluginLib.PosFitForm" },
                KeyControls = new[] { "btnFitX", "btnFitY", "btnFitZ", "btnPostX", "btnPostY", "btnPostZ", "chkManual", "txtPosX", "txtPosY", "txtPosZ" }
            },
            new PluginAdapterDef
            {
                Id = "body_group",
                DisplayName = "剛体グループ一括設定 (BodyGroup)",
                Category = "physics",
                Summary = "批量查看和修改刚体碰撞组与非碰撞组",
                AssemblyFileHints = new[] { "BodyGroup.dll" },
                ClassNameHints = new[] { "PEPluginTest.BodyGroup" },
                MenuTextHints = new[] { "剛体グループ一括設定" },
                FormTypeHints = new[] { "PEPluginTest.BodyGroupForm" },
                KeyControls = new[] { "tabControl1", "clPassGroup", "btnOK", "btnCancel" },
                ModelSpecificControls = new[] { "lstBody", "lstPassBody", "lstHitBody" }
            },
            new PluginAdapterDef
            {
                Id = "bj_control",
                DisplayName = "簡易剛体／Joint操作パネル (BJControl)",
                Category = "physics",
                Summary = "刚体与 Joint 快捷参数微调面板",
                AssemblyFileHints = new[] { "BJControl.dll" },
                ClassNameHints = new[] { "PEPluginTest.BJControl" },
                MenuTextHints = new[] { "簡易剛体／Joint操作パネル" },
                FormTypeHints = new[] { "PEPluginTest.BJControlForm" },
                KeyControls = new[] { "rdKind1_Body", "rdKind2_Joint", "btnGetParameter", "txtSizeMove", "txtSizeRotate", "txtSizeScale", "chkDataUpdate" },
                ModelSpecificControls = new[] { "lstObject" }
            },
            new PluginAdapterDef
            {
                Id = "color_change",
                DisplayName = "色操作補助 (ColorChange)",
                Category = "material",
                Summary = "材质 RGBA/HSV 实时调色面板",
                AssemblyFileHints = new[] { "ColorChange.dll" },
                ClassNameHints = new[] { "PEPluginTest.ColorChange" },
                MenuTextHints = new[] { "色操作補助" },
                FormTypeHints = new[] { "PEPluginTest.ColorChangeForm" },
                KeyControls = new[] { "lstMaterial", "txtR", "txtG", "txtB", "txtA", "txtH", "txtS", "txtV" },
                ModelSpecificControls = new[] { "lstMaterial" }
            },
            new PluginAdapterDef
            {
                Id = "body_joint_selector",
                DisplayName = "剛体／Joint 選択表示",
                Category = "physics",
                Summary = "按条件筛选并高亮显示刚体与 Joint",
                AssemblyFileHints = new[] { "BodyJointSelector.dll" },
                ClassNameHints = new[] { "PEPluginTest.BodyJointSelector" },
                MenuTextHints = new[] { "剛体／Joint 選択表示" },
                FormTypeHints = new[] { "PEPluginTest.BodyJointSelectorForm" }
            },
            new PluginAdapterDef
            {
                Id = "image_board",
                DisplayName = "画像ボード追加 (ImageBoard)",
                Category = "visual",
                Summary = "在 3D 视口添加参考图像板",
                AssemblyFileHints = new[] { "ImageBoard.dll" },
                ClassNameHints = new[] { "PluginApp.ImageBoard" },
                MenuTextHints = new[] { "画像ボード追加" },
                FormTypeHints = new[] { "PluginApp.SettingForm" }
            },
            new PluginAdapterDef
            {
                Id = "list_insert",
                DisplayName = "リスト要素の順序入れ替え",
                Category = "utility",
                Summary = "批量调整列表条目顺序",
                AssemblyFileHints = new[] { "ListInsert.dll" },
                ClassNameHints = new[] { "PEPluginTest.ListInsert" },
                MenuTextHints = new[] { "リスト要素の順序入れ替え" },
                FormTypeHints = new[] { "PEPluginTest.ListInsertForm" }
            },
            new PluginAdapterDef
            {
                Id = "measure",
                DisplayName = "簡易ものさし (Measure)",
                Category = "utility",
                Summary = "视口距离测量工具",
                AssemblyFileHints = new[] { "Measure.dll" },
                ClassNameHints = new[] { "PluginApp.MeasureClass" },
                MenuTextHints = new[] { "簡易ものさし" },
                FormTypeHints = new[] { "Measure.MenuForm" }
            },
            new PluginAdapterDef
            {
                Id = "auto_backup",
                DisplayName = "自動バックアップ (AutoBackup)",
                Category = "utility",
                Summary = "定时自动备份设置",
                AssemblyFileHints = new[] { "AutoBackup.dll" },
                ClassNameHints = new[] { "PEPluginTest.AutoBackup" },
                MenuTextHints = new[] { "自動バックアップ" },
                FormTypeHints = new[] { "PEPluginTest.AutoBackupForm" }
            },
            new PluginAdapterDef
            {
                Id = "view_state_save",
                DisplayName = "終了時View状態保存",
                Category = "utility",
                Summary = "退出时保存视口状态设置",
                AssemblyFileHints = new[] { "ViewStateSave.dll" },
                ClassNameHints = new[] { "PEPluginTest.StateSave" },
                MenuTextHints = new[] { "終了時View状態保存" },
                FormTypeHints = new[] { "PEPluginTest.StateSaveForm" }
            },
            new PluginAdapterDef
            {
                Id = "csscript",
                DisplayName = "C# スクリプト (CSScript)",
                Category = "scripting",
                Summary = "PmxEditor 内置 C# 脚本编辑器",
                AssemblyFileHints = new[] { "CSScript.dll" },
                ClassNameHints = new[] { "PESystemPlugin.CSScript." },
                MenuTextHints = new[] { "C#スクリプト" },
                FormTypeHints = new[] { "PESystemPlugin.CSScript.CSScriptForm" }
            },
            new PluginAdapterDef
            {
                Id = "kigi_bone_splitter",
                DisplayName = "ボーン分割・ウェイト分配 (KigiHair)",
                Category = "rigging",
                Summary = "头发骨骼链分段与权重自动分配",
                AssemblyFileHints = new[] { "BoneSplitter.dll" },
                ClassNameHints = new[] { "BoneSplitterPlugin." },
                MenuTextHints = new[] { "ボーン分割" },
                FormTypeHints = new[] { "BoneSplitterPlugin.InputForm" },
                KeyControls = new[] { "numSplit", "chkEnableIK", "chkEnablePhysics", "chkAlignRotation", "numGroup", "txtParentBody", "numStartMass", "numEndMass", "numStartPosDamp", "numEndPosDamp", "numStartRotDamp", "numEndRotDamp" }
            },
            new PluginAdapterDef
            {
                Id = "kigi_semi_circle",
                DisplayName = "ボーン半円配置 (KigiHair)",
                Category = "rigging",
                Summary = "沿半圆弧自动排布头发骨骼",
                AssemblyFileHints = new[] { "SemiCircleBonePlugin.dll" },
                ClassNameHints = new[] { "SemiCircleBonePlugin." },
                MenuTextHints = new[] { "ボーン半円配置" },
                FormTypeHints = new[] { "SemiCircleBonePlugin.PluginForm" },
                KeyControls = new[] { "numCount", "numRadius", "numYOffset", "numStartAngle", "numEndAngle", "numChildLength", "txtBoneName", "chkHideChild" }
            },
            new PluginAdapterDef
            {
                Id = "kigi_ik_skirt",
                DisplayName = "IK制御スカート組み込み (KigiIKSkirt)",
                Category = "rigging",
                Summary = "骨骼 IK 跟随腿部运动的裙摆自动装配插件（多步向导窗体）",
                AssemblyFileHints = new[] { "IKSkirtRigPlugin.dll" },
                ClassNameHints = new[] { "IKSkirtRigPlugin." },
                MenuTextHints = new[] { "IK制御スカート" },
                FormTypeHints = new[] { "IKSkirtRigPlugin.ModeChoiceDialog", "IKSkirtRigPlugin.SetupDialog", "IKSkirtRigPlugin.GenDialog", "IKSkirtRigPlugin.BonePickerDialog", "IKSkirtRigPlugin.SelectionWaitForm", "IKSkirtRigPlugin.UninstallDialog" },
                KeyControls = new[] { "listColumns", "numIkLoop", "numDamp", "numLimitDeg", "numDepth", "chkDepthAuto", "chkMultiSeg", "numPairs", "numRows", "cmbNaming", "txtPrefix" }
            },
            new PluginAdapterDef
            {
                Id = "loopcut",
                DisplayName = "LoopCut 环线切割",
                Category = "mesh",
                Summary = "在选中面/边上插入环线切割",
                AssemblyFileHints = new[] { "loopcut.dll" },
                ClassNameHints = new[] { "loopcut." },
                MenuTextHints = new[] { "loopcut" },
                FormTypeHints = new[] { "loopcut.CtrlForm" },
                KeyControls = new[] { "ButtonSelectFace", "ButtonSelectVertexAB", "TrackBarRatioVA", "TextRatioVA", "TrackBarRatioWA", "TextRatioWA", "CheckSyncRatioVW", "ButtonLoopCut" }
            },
            new PluginAdapterDef
            {
                Id = "physics_chain_adjuster",
                DisplayName = "[Kafuji式] 物理チェーン自動調整",
                Category = "physics",
                Summary = "物理骨骼链刚体/Joint 梯度参数自动调优",
                AssemblyFileHints = new[] { "PhysicsChainAdjuster.dll" },
                ClassNameHints = new[] { "PhysicsChainAdjuster." },
                MenuTextHints = new[] { "物理チェーン自動調整" },
                FormTypeHints = new[] { "PhysicsChainAdjuster.SettingDialog" },
                KeyControls = new[] { "_massStart", "_massEnd", "_springStart", "_springEnd", "_springAxisScaleX", "_springAxisScaleY", "_springAxisScaleZ", "_rbLinear", "_rbLog" }
            },
            new PluginAdapterDef
            {
                Id = "wplugins_morph_scale",
                DisplayName = "Morph Scale (WPlugins)",
                Category = "morph",
                Summary = "批量缩放表情 Morph 偏移量",
                AssemblyFileHints = new[] { "WPlugins.MorphScale.dll" },
                ClassNameHints = new[] { "WPlugins.MorphScale." },
                MenuTextHints = new[] { "Morph Scale" },
                FormTypeHints = new[] { "WPlugins.MorphScale.MorphScaleForm" },
                KeyControls = new[] { "morphList", "scaleX", "scaleY", "scaleZ", "uniformCheck", "createNewCheck", "refreshButton", "applyButton" },
                ModelSpecificControls = new[] { "morphList" }
            },
            new PluginAdapterDef
            {
                Id = "wplugins_selection_storage",
                DisplayName = "Selection Storage (WPlugins)",
                Category = "utility",
                Summary = "保存与恢复顶点/面选区集合（含 TrimForm 子窗体）",
                AssemblyFileHints = new[] { "WPlugins.SelectionStorage.dll" },
                ClassNameHints = new[] { "WPlugins.SelectionStorage." },
                MenuTextHints = new[] { "Selection Storage" },
                FormTypeHints = new[] { "WPlugins.SelectionStorage.SelectionStorageForm", "WPlugins.SelectionStorage.TrimForm" },
                KeyControls = new[] { "storedList", "nameText", "storeCurrentButton", "restoreButton", "renameButton", "deleteButton" },
                ModelSpecificControls = new[] { "storedList" }
            },
            new PluginAdapterDef
            {
                Id = "wplugins_obj_export",
                DisplayName = "WPlugins OBJ Export",
                Category = "io",
                Summary = "WPlugins OBJ 导出选项对话框",
                AssemblyFileHints = new[] { "WPlugins.ObjExport.dll" },
                ClassNameHints = new[] { "WPlugins.ObjExport." },
                FormTypeHints = new[] { "WPlugins.ObjExport.ObjExportForm" },
                KeyControls = new[] { "scaleXNumber", "scaleYNumber", "scaleZNumber", "flipFacesCheck", "swapAxesCheck", "exportButton", "cancelButton" }
            },
            new PluginAdapterDef
            {
                Id = "wplugins_obj_import",
                DisplayName = "WPlugins OBJ Import",
                Category = "io",
                Summary = "WPlugins OBJ 导入选项对话框",
                AssemblyFileHints = new[] { "WPlugins.ObjImport.dll" },
                ClassNameHints = new[] { "WPlugins.ObjImport." },
                FormTypeHints = new[] { "WPlugins.ObjImport.ObjImportForm" },
                KeyControls = new[] { "metricRadio", "imperialRadio", "scaleXNumber", "scaleYNumber", "scaleZNumber", "boneActionSelect" }
            }
        };

        public sealed class RegisteredPluginEntry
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
            public bool Bootup;
            public bool RegisterMenu;
            public bool IsSelf;
            public bool HasGui;
            public string[] FormTypes;
            public PluginAdapterDef Adapter;
        }

        public sealed class ControlEntry
        {
            public Control Control;
            public ToolStripItem ToolItem;
            public string Name;
            public string SemanticPath;
            public string FullPath;
            public string TypeName;
            public string FullTypeName;
            public string Kind;
            public string Label;
            public string Group;
            public string TabPage;
            public bool InActiveTab;
            public int Depth;
            public bool IsInteractive;
            public bool IsEditable;
        }

        // =====================================================================
        // Auto-detection of Installed / Enabled GUI Plugins
        // =====================================================================

        public static List<RegisteredPluginEntry> ScanRegisteredPlugins(BridgeContext ctx, bool includeSelf = false)
        {
            var list = new List<RegisteredPluginEntry>();
            var sys = ctx.Connector?.System;
            if (sys == null) return list;

            string pluginRoot = sys.DefaultPluginFolderPath ?? "";
            string selfPath = ctx.ModulePath ?? "";

            int peCount = sys.RegisteredPluginCount;
            for (int i = 0; i < peCount; i++)
            {
                var info = sys.GetPluginInfo(i);
                if (info == null) continue;
                var entry = BuildPluginEntry("pe", i, info, pluginRoot, selfPath);
                if (!includeSelf && entry.IsSelf) continue;
                list.Add(entry);
            }

            int cCount = sys.RegisteredCPluginCount;
            for (int i = 0; i < cCount; i++)
            {
                var info = sys.GetCPluginInfo(i);
                if (info == null) continue;
                var entry = BuildPluginEntry("c", i, info, pluginRoot, selfPath);
                if (!includeSelf && entry.IsSelf) continue;
                list.Add(entry);
            }

            return list;
        }

        public static List<Dictionary<string, object>> GetEnabledAdaptersSummary(BridgeContext ctx)
        {
            var all = ScanRegisteredPlugins(ctx, false);
            var openForms = CollectPluginForms(ctx, includeBuiltin: false, allPlugins: all);
            var result = new List<Dictionary<string, object>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p.Adapter == null) continue;
                if (!seen.Add(p.Adapter.Id)) continue;

                bool isOpen = false;
                for (int w = 0; w < openForms.Count; w++)
                {
                    if (openForms[w].Adapter != null &&
                        string.Equals(openForms[w].Adapter.Id, p.Adapter.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        isOpen = true;
                        break;
                    }
                }

                var d = new Dictionary<string, object>
                {
                    ["adapterId"] = p.Adapter.Id,
                    ["displayName"] = p.Adapter.DisplayName,
                    ["category"] = p.Adapter.Category,
                    ["pluginId"] = p.Id,
                    ["menuText"] = p.CleanMenuText,
                    ["relativePath"] = p.RelativePath,
                    ["isOpen"] = isOpen
                };
                if (p.Adapter.HasDedicatedOp && !string.IsNullOrEmpty(p.Adapter.DedicatedOp))
                    d["dedicatedOp"] = p.Adapter.DedicatedOp;
                result.Add(d);
            }
            return result;
        }

        private static RegisteredPluginEntry BuildPluginEntry(
            string kind,
            int index,
            IPERegisteredPluginInfo info,
            string pluginRoot,
            string selfPath)
        {
            string menuText = info.Option?.RegisterMenuText ?? "";
            string cleanMenu = MetaFileModelHandlers.CleanMenuText(menuText);
            string asmPath = info.AssemblyPath ?? "";
            string className = info.ClassName ?? "";
            string relPath = MakeRelative(asmPath, pluginRoot);
            bool isSelf = IsSelfPlugin(asmPath, className, selfPath);

            var probe = ProbeAssemblyGui(asmPath);
            var adapter = MatchAdapter(asmPath, relPath, className, cleanMenu, null);

            return new RegisteredPluginEntry
            {
                Id = kind + ":" + index,
                Kind = kind,
                Index = index,
                MenuText = menuText,
                CleanMenuText = cleanMenu,
                Name = info.Name ?? "",
                Version = info.Version ?? "",
                Description = info.Description ?? "",
                AssemblyPath = asmPath,
                RelativePath = relPath,
                ClassName = className,
                Bootup = info.Option?.Bootup ?? false,
                RegisterMenu = info.Option?.RegisterMenu ?? false,
                IsSelf = isSelf,
                HasGui = probe.HasGui || adapter != null,
                FormTypes = probe.FormTypes ?? new string[0],
                Adapter = adapter
            };
        }

        private static AssemblyGuiProbe ProbeAssemblyGui(string assemblyPath)
        {
            if (string.IsNullOrWhiteSpace(assemblyPath))
                return new AssemblyGuiProbe { HasGui = false, FormTypes = new string[0] };

            string normPath;
            try { normPath = Path.GetFullPath(assemblyPath); }
            catch { normPath = assemblyPath; }

            lock (CacheLock)
            {
                if (AssemblyGuiCache.TryGetValue(normPath, out AssemblyGuiProbe cached))
                    return cached;
            }

            var formTypes = new List<string>();
            try
            {
                Assembly targetAsm = null;
                var loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    var a = loaded[i];
                    if (a.IsDynamic) continue;
                    string loc = null;
                    try { loc = a.Location; } catch { continue; }
                    if (!string.IsNullOrEmpty(loc))
                    {
                        try
                        {
                            if (string.Equals(Path.GetFullPath(loc), normPath, StringComparison.OrdinalIgnoreCase))
                            {
                                targetAsm = a;
                                break;
                            }
                        }
                        catch { }
                    }
                }

                if (targetAsm != null)
                {
                    Type[] types;
                    try { types = targetAsm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }

                    if (types != null)
                    {
                        for (int i = 0; i < types.Length; i++)
                        {
                            var t = types[i];
                            if (t == null || t.IsAbstract) continue;
                            if (t.Namespace != null && t.Namespace.StartsWith("MetroFramework", StringComparison.Ordinal))
                                continue;
                            try
                            {
                                if (typeof(Form).IsAssignableFrom(t))
                                    formTypes.Add(t.FullName);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            var probe = new AssemblyGuiProbe
            {
                HasGui = formTypes.Count > 0,
                FormTypes = formTypes.ToArray()
            };

            lock (CacheLock)
            {
                AssemblyGuiCache[normPath] = probe;
            }

            return probe;
        }

        public static PluginAdapterDef FindAdapterById(string adapterId)
        {
            if (string.IsNullOrWhiteSpace(adapterId)) return null;
            string s = adapterId.Trim();
            for (int i = 0; i < BuiltinAdapters.Length; i++)
            {
                if (string.Equals(BuiltinAdapters[i].Id, s, StringComparison.OrdinalIgnoreCase))
                    return BuiltinAdapters[i];
            }
            return null;
        }

        private static PluginAdapterDef MatchAdapter(
            string assemblyPath,
            string relativePath,
            string className,
            string cleanMenuText,
            string formTypeName)
        {
            string fileName = "";
            try { fileName = string.IsNullOrEmpty(assemblyPath) ? "" : Path.GetFileName(assemblyPath); }
            catch { }

            for (int i = 0; i < BuiltinAdapters.Length; i++)
            {
                var ad = BuiltinAdapters[i];
                if (ad.AssemblyFileHints != null && !string.IsNullOrEmpty(fileName))
                {
                    for (int j = 0; j < ad.AssemblyFileHints.Length; j++)
                    {
                        if (string.Equals(fileName, ad.AssemblyFileHints[j], StringComparison.OrdinalIgnoreCase))
                            return ad;
                    }
                }
                if (ad.ClassNameHints != null && !string.IsNullOrEmpty(className))
                {
                    for (int j = 0; j < ad.ClassNameHints.Length; j++)
                    {
                        if (className.IndexOf(ad.ClassNameHints[j], StringComparison.OrdinalIgnoreCase) >= 0)
                            return ad;
                    }
                }
                if (ad.MenuTextHints != null && !string.IsNullOrEmpty(cleanMenuText))
                {
                    for (int j = 0; j < ad.MenuTextHints.Length; j++)
                    {
                        if (cleanMenuText.IndexOf(ad.MenuTextHints[j], StringComparison.OrdinalIgnoreCase) >= 0)
                            return ad;
                    }
                }
                if (ad.FormTypeHints != null && !string.IsNullOrEmpty(formTypeName))
                {
                    for (int j = 0; j < ad.FormTypeHints.Length; j++)
                    {
                        if (string.Equals(formTypeName, ad.FormTypeHints[j], StringComparison.OrdinalIgnoreCase))
                        {
                            // Disambiguate shared PECSScriptPlugin.myForm via assembly/menu if available
                            if (string.Equals(ad.FormTypeHints[j], "PECSScriptPlugin.myForm", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrEmpty(fileName))
                                continue;
                            return ad;
                        }
                    }
                }
            }
            return null;
        }

        // =====================================================================
        // Open Plugin Windows Enumeration & Resolution
        // =====================================================================

        public sealed class OpenPluginWindow
        {
            public Form Form;
            public int OpenFormsIndex;
            public long Handle;
            public string HandleHex;
            public string Title;
            public string TypeName;
            public string AssemblyPath;
            public bool IsBuiltin;
            public RegisteredPluginEntry Plugin;
            public PluginAdapterDef Adapter;
        }

        public static List<OpenPluginWindow> CollectPluginForms(
            BridgeContext ctx,
            bool includeBuiltin,
            List<RegisteredPluginEntry> allPlugins = null)
        {
            if (allPlugins == null)
                allPlugins = ScanRegisteredPlugins(ctx, false);

            var pmxView = ctx.Connector?.View?.PmxView as Form;
            var transformView = ctx.Connector?.View?.TransformView as Form;
            var subView = ctx.Connector?.View?.PmxViewHelper?.SubView as Form;

            var list = new List<OpenPluginWindow>();
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f == null || f.IsDisposed) continue;

                string typeName = f.GetType().FullName ?? f.GetType().Name;
                if (typeName.StartsWith("PmxAgentBridge.", StringComparison.Ordinal))
                    continue;
                if (typeName.StartsWith("MetroFramework.Forms.MetroForm+", StringComparison.Ordinal))
                    continue; // Metro shadow helper window

                bool isBuiltin =
                    ReferenceEquals(f, ctx.MainForm) ||
                    ReferenceEquals(f, pmxView) ||
                    ReferenceEquals(f, transformView) ||
                    ReferenceEquals(f, subView) ||
                    typeName.StartsWith("PmxEditor.", StringComparison.Ordinal);

                if (!includeBuiltin && isBuiltin)
                    continue;

                string asmPath = "";
                try
                {
                    if (!f.GetType().Assembly.IsDynamic)
                        asmPath = f.GetType().Assembly.Location ?? "";
                }
                catch { }

                RegisteredPluginEntry matchedPlugin = null;
                if (!string.IsNullOrEmpty(asmPath))
                {
                    string normFormAsm = SafeFullPath(asmPath);
                    for (int p = 0; p < allPlugins.Count; p++)
                    {
                        if (!string.IsNullOrEmpty(allPlugins[p].AssemblyPath) &&
                            string.Equals(SafeFullPath(allPlugins[p].AssemblyPath), normFormAsm, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedPlugin = allPlugins[p];
                            break;
                        }
                    }
                }

                PluginAdapterDef adapter = matchedPlugin?.Adapter ?? MatchAdapter(asmPath, "", "", "", typeName);

                long hwnd = 0;
                try { if (f.IsHandleCreated) hwnd = f.Handle.ToInt64(); } catch { }

                list.Add(new OpenPluginWindow
                {
                    Form = f,
                    OpenFormsIndex = i,
                    Handle = hwnd,
                    HandleHex = hwnd != 0 ? ("0x" + hwnd.ToString("X")) : "",
                    Title = f.Text ?? "",
                    TypeName = typeName,
                    AssemblyPath = asmPath,
                    IsBuiltin = isBuiltin,
                    Plugin = matchedPlugin,
                    Adapter = adapter
                });
            }

            return list;
        }

        public static Dictionary<string, object> DescribeOpenWindow(OpenPluginWindow w, bool includeStatus = true)
        {
            var b = w.Form.Bounds;
            var d = new Dictionary<string, object>
            {
                ["handle"] = w.HandleHex,
                ["title"] = w.Title,
                ["name"] = w.Form.Name ?? "",
                ["typeName"] = w.TypeName,
                ["visible"] = w.Form.Visible,
                ["enabled"] = w.Form.Enabled,
                ["modal"] = w.Form.Modal,
                ["windowState"] = w.Form.WindowState.ToString(),
                ["isBuiltin"] = w.IsBuiltin,
                ["bounds"] = new Dictionary<string, object>
                {
                    ["x"] = b.X,
                    ["y"] = b.Y,
                    ["width"] = b.Width,
                    ["height"] = b.Height
                }
            };
            if (w.Plugin != null)
            {
                d["pluginId"] = w.Plugin.Id;
                d["pluginMenuText"] = w.Plugin.CleanMenuText;
                d["pluginRelativePath"] = w.Plugin.RelativePath;
            }
            if (w.Adapter != null)
            {
                d["adapterId"] = w.Adapter.Id;
                d["adapterName"] = w.Adapter.DisplayName;
                if (w.Adapter.HasDedicatedOp && !string.IsNullOrEmpty(w.Adapter.DedicatedOp))
                    d["dedicatedOp"] = w.Adapter.DedicatedOp;
            }
            if (includeStatus)
            {
                var status = ReadStatusStrip(w.Form);
                if (status.Count > 0)
                    d["statusBar"] = status;
            }
            return d;
        }

        public static RegisteredPluginEntry ResolvePluginTarget(
            List<RegisteredPluginEntry> all,
            object target,
            string kindHint = null)
        {
            if (target == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'target' or 'window'.");

            string kind = string.IsNullOrWhiteSpace(kindHint) ? null : kindHint.Trim().ToLowerInvariant();
            string str = target.ToString().Trim();
            if (string.IsNullOrEmpty(str))
                throw new BridgeException("INVALID_PARAMS", "Empty plugin/window target.");

            // 1. Adapter ID exact match
            var adapterDef = FindAdapterById(str);
            if (adapterDef != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Adapter != null &&
                        string.Equals(all[i].Adapter.Id, adapterDef.Id, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
                throw new BridgeException(
                    "PLUGIN_NOT_INSTALLED",
                    "Plugin for adapter '" + adapterDef.Id + "' (" + adapterDef.DisplayName + ") is not installed or enabled in this PmxEditor instance.",
                    new Dictionary<string, object>
                    {
                        ["adapterId"] = adapterDef.Id,
                        ["expectedFiles"] = adapterDef.AssemblyFileHints
                    });
            }

            // 2. Composite ID (pe:25, c:3)
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Id, str, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            }

            // 3. Numeric index with optional kind
            if (JsonCodec.TryToInt(str, out int numIdx))
            {
                string useKind = kind ?? "pe";
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Kind == useKind && all[i].Index == numIdx)
                        return all[i];
                }
            }

            string cleanStr = MetaFileModelHandlers.CleanMenuText(str);

            // 4. Exact match on menu/path/class/form type
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (kind != null && p.Kind != kind) continue;
                if (string.Equals(p.CleanMenuText, cleanStr, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.MenuText, str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.RelativePath, str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(p.AssemblyPath ?? ""), str, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.ClassName, str, StringComparison.OrdinalIgnoreCase))
                    return p;
            }

            // 5. Substring match
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (kind != null && p.Kind != kind) continue;
                if ((!string.IsNullOrEmpty(p.CleanMenuText) && p.CleanMenuText.IndexOf(cleanStr, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.RelativePath) && p.RelativePath.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.Name) && p.Name.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.ClassName) && p.ClassName.IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0))
                    return p;
                if (p.FormTypes != null)
                {
                    for (int f = 0; f < p.FormTypes.Length; f++)
                    {
                        if (p.FormTypes[f].IndexOf(str, StringComparison.OrdinalIgnoreCase) >= 0)
                            return p;
                    }
                }
            }

            return null;
        }

        public static OpenPluginWindow FindOpenPluginWindow(
            BridgeContext ctx,
            object windowKey,
            bool includeBuiltin = false,
            List<RegisteredPluginEntry> allPlugins = null)
        {
            if (allPlugins == null)
                allPlugins = ScanRegisteredPlugins(ctx, false);

            var open = CollectPluginForms(ctx, includeBuiltin, allPlugins);
            if (open.Count == 0)
                return null;

            if (windowKey == null || string.IsNullOrWhiteSpace(windowKey.ToString()))
            {
                // If only one third-party plugin window is open, return it automatically
                if (open.Count == 1)
                    return open[0];
                return null;
            }

            string key = windowKey.ToString().Trim();

            // 1. Handle match (0x... or decimal)
            if (TryParseHandle(key, out long wantHandle))
            {
                for (int i = 0; i < open.Count; i++)
                {
                    if (open[i].Handle == wantHandle)
                        return open[i];
                }
            }

            // 2. Adapter ID match (prefer newest visible/enabled modal or top-most wizard child form)
            OpenPluginWindow adapterFallback = null;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                if (open[i].Adapter != null &&
                    string.Equals(open[i].Adapter.Id, key, StringComparison.OrdinalIgnoreCase))
                {
                    if (open[i].Form.Visible && open[i].Form.Enabled)
                        return open[i];
                    if (adapterFallback == null)
                        adapterFallback = open[i];
                }
            }
            if (adapterFallback != null)
                return adapterFallback;

            // 3. Plugin composite ID match (prefer newest visible/enabled window)
            OpenPluginWindow pluginFallback = null;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                if (open[i].Plugin != null &&
                    string.Equals(open[i].Plugin.Id, key, StringComparison.OrdinalIgnoreCase))
                {
                    if (open[i].Form.Visible && open[i].Form.Enabled)
                        return open[i];
                    if (pluginFallback == null)
                        pluginFallback = open[i];
                }
            }
            if (pluginFallback != null)
                return pluginFallback;

            // 4. Exact match on Form.Name, TypeName, Title, or plugin menu text (newest first)
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var w = open[i];
                if (string.Equals(w.Form.Name, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(w.TypeName, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(w.Form.GetType().Name, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(w.Title, key, StringComparison.OrdinalIgnoreCase) ||
                    (w.Plugin != null && string.Equals(w.Plugin.CleanMenuText, key, StringComparison.OrdinalIgnoreCase)))
                    return w;
            }

            // 5. Substring match on Title, TypeName, plugin menu/path (newest first)
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var w = open[i];
                if (w.Title.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    w.TypeName.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (w.Plugin != null && (
                        w.Plugin.CleanMenuText.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        w.Plugin.RelativePath.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)))
                    return w;
            }

            return null;
        }

        /// <summary>
        /// Resolves an open plugin window, optionally launching the plugin automatically
        /// (non-blocking BeginInvoke + polling so both modeless Show() and modal ShowDialog() work).
        /// </summary>
        public static OpenPluginWindow EnsurePluginWindow(
            BridgeContext ctx,
            object windowKey,
            bool ensureOpen,
            bool focus,
            int timeoutMs,
            bool includeBuiltin,
            out bool alreadyOpen,
            out RegisteredPluginEntry launchedPlugin)
        {
            alreadyOpen = false;
            launchedPlugin = null;

            OpenPluginWindow existing = ctx.RunOnUi(() =>
            {
                var all = ScanRegisteredPlugins(ctx, false);
                var found = FindOpenPluginWindow(ctx, windowKey, includeBuiltin, all);
                if (found != null)
                {
                    if (focus)
                        ctx.Reflection.FocusWindow(found.Form);
                    else
                        ctx.Reflection.RestoreWindowNoActivate(found.Form);
                }
                return found;
            });

            if (existing != null)
            {
                alreadyOpen = true;
                launchedPlugin = existing.Plugin;
                return existing;
            }

            if (!ensureOpen)
            {
                var openNow = ctx.RunOnUi(() =>
                {
                    var forms = CollectPluginForms(ctx, includeBuiltin);
                    var titles = new List<string>(forms.Count);
                    for (int i = 0; i < forms.Count; i++)
                    {
                        string label = !string.IsNullOrEmpty(forms[i].Title) ? forms[i].Title : forms[i].TypeName;
                        if (forms[i].Adapter != null) label += " [" + forms[i].Adapter.Id + "]";
                        titles.Add(label);
                    }
                    return titles;
                });

                throw new BridgeException(
                    "PLUGIN_WINDOW_NOT_OPEN",
                    "No open plugin window matched '" + (windowKey ?? "") + "'. Pass ensureOpen=true or call plugin.ui_open first.",
                    new Dictionary<string, object> { ["openPluginWindows"] = openNow });
            }

            if (windowKey == null || string.IsNullOrWhiteSpace(windowKey.ToString()))
                throw new BridgeException("INVALID_PARAMS", "Provide 'window' or 'target' (adapterId, plugin ID, menu name, or title) when ensureOpen=true.");

            // Resolve plugin to launch & snapshot currently open form handles
            HashSet<long> beforeHandles = null;
            RegisteredPluginEntry toLaunch = null;

            ctx.RunOnUi(() =>
            {
                var all = ScanRegisteredPlugins(ctx, true);
                toLaunch = ResolvePluginTarget(all, windowKey, null);
                if (toLaunch == null)
                {
                    throw new BridgeException(
                        "PLUGIN_NOT_INSTALLED",
                        "No installed PmxEditor plugin matched '" + windowKey + "'.");
                }
                if (toLaunch.IsSelf)
                {
                    throw new BridgeException(
                        "SELF_INVOCATION_BLOCKED",
                        "Refusing to invoke PmxAgentBridge itself (" + toLaunch.Id + ").");
                }

                beforeHandles = new HashSet<long>();
                for (int i = 0; i < Application.OpenForms.Count; i++)
                {
                    var f = Application.OpenForms[i];
                    if (f != null && !f.IsDisposed && f.IsHandleCreated)
                        beforeHandles.Add(f.Handle.ToInt64());
                }
            });

            launchedPlugin = toLaunch;

            var beforeNativeDialogs = new HashSet<long>();
            var existingDlgs = EnumerateProcessDialogs(null);
            for (int i = 0; i < existingDlgs.Count; i++)
                beforeNativeDialogs.Add(existingDlgs[i].Handle.ToInt64());

            // Launch asynchronously on UI thread so modal ShowDialog() plugins do not deadlock the caller
            ctx.BeginOnUi(() =>
            {
                if (toLaunch.Kind == "pe")
                    ctx.Connector.System.RunPlugin(toLaunch.Index);
                else
                    ctx.Connector.System.RunCPlugin(toLaunch.Index);
            });

            int waitTotal = Math.Max(500, Math.Min(30000, timeoutMs <= 0 ? 5000 : timeoutMs));
            int deadline = Environment.TickCount + waitTotal;

            while (Environment.TickCount < deadline)
            {
                Thread.Sleep(60);

                // Early-detect native Win32 MessageBox (#32770) spawned by the plugin so caller doesn't wait for timeout
                var nowDlgs = EnumerateProcessDialogs(null);
                var newDlgs = new List<Dictionary<string, object>>();
                for (int i = 0; i < nowDlgs.Count; i++)
                {
                    if (!beforeNativeDialogs.Contains(nowDlgs[i].Handle.ToInt64()))
                        newDlgs.Add(DescribeNativeDialog(nowDlgs[i]));
                }
                if (newDlgs.Count > 0)
                {
                    throw new BridgeException(
                        "PLUGIN_DIALOG_OPENED",
                        "Launched plugin '" + toLaunch.CleanMenuText + "' (" + toLaunch.Id + "), which opened a native MessageBox dialog instead of a WinForms window. Use plugin.dialog to inspect or click a button.",
                        new Dictionary<string, object>
                        {
                            ["pluginId"] = toLaunch.Id,
                            ["pluginMenuText"] = toLaunch.CleanMenuText,
                            ["dialogs"] = newDlgs
                        });
                }

                OpenPluginWindow candidate = null;
                try
                {
                    candidate = ctx.RunOnUi(() =>
                    {
                        var all = ScanRegisteredPlugins(ctx, false);
                        var open = CollectPluginForms(ctx, includeBuiltin, all);

                        // Prefer newly opened window from the launched plugin's assembly
                        string normLaunchAsm = SafeFullPath(toLaunch.AssemblyPath);
                        for (int i = open.Count - 1; i >= 0; i--)
                        {
                            var w = open[i];
                            if (w.Handle != 0 && beforeHandles != null && !beforeHandles.Contains(w.Handle))
                            {
                                if (!string.IsNullOrEmpty(normLaunchAsm) &&
                                    string.Equals(SafeFullPath(w.AssemblyPath), normLaunchAsm, StringComparison.OrdinalIgnoreCase))
                                    return w;
                            }
                        }

                        // Next: any newly opened non-builtin form
                        for (int i = open.Count - 1; i >= 0; i--)
                        {
                            var w = open[i];
                            if (w.Handle != 0 && beforeHandles != null && !beforeHandles.Contains(w.Handle))
                                return w;
                        }

                        // Fallback: existing window that matches key/adapter (e.g. plugin showed a previously hidden form)
                        return FindOpenPluginWindow(ctx, windowKey, includeBuiltin, all);
                    }, 2000);
                }
                catch
                {
                    // UI may be initializing form; retry until deadline
                }

                if (candidate != null)
                {
                    Thread.Sleep(60); // let InitializeComponent/Load settle
                    if (focus)
                    {
                        try { ctx.RunOnUi(() => ctx.Reflection.FocusWindow(candidate.Form), 2000); } catch { }
                    }
                    return candidate;
                }
            }

            throw new BridgeException(
                "PLUGIN_WINDOW_TIMEOUT",
                "Launched plugin '" + toLaunch.CleanMenuText + "' (" + toLaunch.Id + "), but no plugin window appeared within " + waitTotal + "ms.");
        }

        // =====================================================================
        // Control Tree Enumeration, Semantic Paths & Label Inference
        // =====================================================================

        public static List<ControlEntry> EnumerateControls(
            Form form,
            bool interactiveOnly,
            bool includeHidden,
            bool includeMenus,
            bool includeStatus,
            int maxDepth = 16,
            string filter = null)
        {
            var rawEntries = new List<ControlEntry>();
            if (form == null || form.IsDisposed)
                return rawEntries;

            var fieldNameMap = BuildControlFieldNameMap(form);

            WalkControls(
                form,
                fieldNameMap: fieldNameMap,
                fullPrefix: "",
                semanticPrefix: "",
                currentGroup: "",
                currentTabPage: "",
                inActiveTab: true,
                depth: 0,
                maxDepth: Math.Max(1, maxDepth),
                includeHidden: includeHidden,
                includeMenus: includeMenus,
                includeStatus: includeStatus,
                output: rawEntries);

            // Deduplicate semantic paths if multiple controls share the same short semantic path
            var semanticCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawEntries.Count; i++)
            {
                string sp = rawEntries[i].SemanticPath;
                if (string.IsNullOrEmpty(sp)) continue;
                semanticCounts.TryGetValue(sp, out int c);
                semanticCounts[sp] = c + 1;
            }
            var semanticSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawEntries.Count; i++)
            {
                string sp = rawEntries[i].SemanticPath;
                if (string.IsNullOrEmpty(sp))
                {
                    rawEntries[i].SemanticPath = rawEntries[i].FullPath;
                    continue;
                }
                if (semanticCounts.TryGetValue(sp, out int total) && total > 1)
                {
                    semanticSeen.TryGetValue(sp, out int idx);
                    semanticSeen[sp] = idx + 1;
                    rawEntries[i].SemanticPath = sp + "#" + idx;
                }
            }

            if (!interactiveOnly && string.IsNullOrWhiteSpace(filter))
                return rawEntries;

            string fLow = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim().ToLowerInvariant();
            var filtered = new List<ControlEntry>(rawEntries.Count);
            for (int i = 0; i < rawEntries.Count; i++)
            {
                var e = rawEntries[i];
                if (interactiveOnly && !e.IsInteractive)
                    continue;
                if (fLow != null)
                {
                    bool hit =
                        (e.Name != null && e.Name.ToLowerInvariant().Contains(fLow)) ||
                        (e.SemanticPath != null && e.SemanticPath.ToLowerInvariant().Contains(fLow)) ||
                        (e.TypeName != null && e.TypeName.ToLowerInvariant().Contains(fLow)) ||
                        (e.Kind != null && e.Kind.ToLowerInvariant().Contains(fLow)) ||
                        (e.Label != null && e.Label.ToLowerInvariant().Contains(fLow)) ||
                        (e.Group != null && e.Group.ToLowerInvariant().Contains(fLow)) ||
                        (e.TabPage != null && e.TabPage.ToLowerInvariant().Contains(fLow)) ||
                        (e.Control != null && (e.Control.Text ?? "").ToLowerInvariant().Contains(fLow)) ||
                        (e.ToolItem != null && (e.ToolItem.Text ?? "").ToLowerInvariant().Contains(fLow));
                    if (!hit) continue;
                }
                filtered.Add(e);
            }
            return filtered;
        }

        private static Dictionary<Control, string> BuildControlFieldNameMap(Control root)
        {
            var map = new Dictionary<Control, string>(ReferenceEqualityComparer<Control>.Instance);
            CollectFieldNamesFromOwner(root, map);
            return map;
        }

        private static void CollectFieldNamesFromOwner(Control owner, Dictionary<Control, string> map)
        {
            if (owner == null || owner.IsDisposed) return;
            try
            {
                Type t = owner.GetType();
                while (t != null && t != typeof(Form) && t != typeof(UserControl) && t != typeof(Control) && t != typeof(object))
                {
                    var fields = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    for (int i = 0; i < fields.Length; i++)
                    {
                        if (!typeof(Control).IsAssignableFrom(fields[i].FieldType)) continue;
                        var ctrl = fields[i].GetValue(owner) as Control;
                        if (ctrl != null && !ctrl.IsDisposed && !map.ContainsKey(ctrl))
                            map[ctrl] = fields[i].Name;
                    }
                    t = t.BaseType;
                }
            }
            catch { }
        }

        private static string GetEffectiveControlName(Control c, Dictionary<Control, string> fieldNameMap)
        {
            if (c == null) return "";
            if (!string.IsNullOrWhiteSpace(c.Name))
                return c.Name.Trim();
            if (fieldNameMap != null && fieldNameMap.TryGetValue(c, out string fn) && !string.IsNullOrWhiteSpace(fn))
                return fn;
            return "";
        }

        private static void WalkControls(
            Control parent,
            Dictionary<Control, string> fieldNameMap,
            string fullPrefix,
            string semanticPrefix,
            string currentGroup,
            string currentTabPage,
            bool inActiveTab,
            int depth,
            int maxDepth,
            bool includeHidden,
            bool includeMenus,
            bool includeStatus,
            List<ControlEntry> output)
        {
            if (parent == null || parent.IsDisposed || depth > maxDepth)
                return;

            if (parent is UserControl)
                CollectFieldNamesFromOwner(parent, fieldNameMap);

            // Collect children in stable order
            var children = new List<Control>(parent.Controls.Count);
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                var c = parent.Controls[i];
                if (c != null && !c.IsDisposed)
                    children.Add(c);
            }

            // Count duplicate names among siblings for fullPath disambiguation
            var siblingNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < children.Count; i++)
            {
                string eff = GetEffectiveControlName(children[i], fieldNameMap);
                string seg = !string.IsNullOrWhiteSpace(eff) ? eff : children[i].GetType().Name;
                siblingNames.TryGetValue(seg, out int cnt);
                siblingNames[seg] = cnt + 1;
            }
            var siblingSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < children.Count; i++)
            {
                var c = children[i];
                // Skip internal child TextBox/Button of NumericUpDown or MetroTextBox
                if (parent is NumericUpDown)
                    continue;
                if (IsMetroTextBox(parent))
                    continue;

                string effName = GetEffectiveControlName(c, fieldNameMap);
                string segBase = !string.IsNullOrWhiteSpace(effName) ? effName : c.GetType().Name;
                siblingSeen.TryGetValue(segBase, out int sibIdx);
                siblingSeen[segBase] = sibIdx + 1;
                string fullSeg = siblingNames[segBase] > 1 ? (segBase + "#" + sibIdx) : segBase;
                string fullPath = string.IsNullOrEmpty(fullPrefix) ? fullSeg : (fullPrefix + "/" + fullSeg);

                bool isLayout = IsPureLayoutContainer(c);
                bool isScopeContainer = (c is UserControl) || (c is TabPage);
                string nextSemanticPrefix = semanticPrefix;
                if (c is UserControl && !string.IsNullOrWhiteSpace(effName))
                    nextSemanticPrefix = string.IsNullOrEmpty(semanticPrefix) ? effName : (semanticPrefix + "/" + effName);

                string semanticPath = !string.IsNullOrWhiteSpace(effName)
                    ? (string.IsNullOrEmpty(semanticPrefix) ? effName : (semanticPrefix + "/" + effName))
                    : fullPath;

                string nextGroup = currentGroup;
                if (c is GroupBox gb && !string.IsNullOrWhiteSpace(gb.Text))
                    nextGroup = MetaFileModelHandlers.CleanMenuText(gb.Text);

                string nextTabPage = currentTabPage;
                bool nextInActiveTab = inActiveTab;
                if (c is TabPage tp)
                {
                    nextTabPage = MetaFileModelHandlers.CleanMenuText(tp.Text);
                    if (parent is TabControl tc)
                        nextInActiveTab = inActiveTab && ReferenceEquals(tc.SelectedTab, tp);
                }

                // Handle MenuStrip / ToolStrip / StatusStrip items
                if (c is StatusStrip ss)
                {
                    if (includeStatus)
                        CollectToolStripItems(ss.Items, "status", fullPath, semanticPrefix, currentGroup, currentTabPage, inActiveTab, depth + 1, isStatus: true, output: output);
                    continue;
                }
                if (c is ToolStrip ts)
                {
                    if (includeMenus)
                        CollectToolStripItems(ts.Items, "menu", fullPath, "", currentGroup, currentTabPage, inActiveTab, depth + 1, isStatus: false, output: output);
                    continue;
                }

                // Always allow controls inside inactive TabPages to be enumerated!
                bool skipHidden = !includeHidden && !c.Visible && inActiveTab && !(c is TabPage);
                if (!skipHidden)
                {
                    ClassifyControl(c, out string kind, out bool isInteractive, out bool isEditable);
                    string label = InferControlLabel(c, parent);

                    output.Add(new ControlEntry
                    {
                        Control = c,
                        Name = effName,
                        SemanticPath = semanticPath,
                        FullPath = fullPath,
                        TypeName = c.GetType().Name,
                        FullTypeName = c.GetType().FullName ?? c.GetType().Name,
                        Kind = kind,
                        Label = label,
                        Group = nextGroup,
                        TabPage = nextTabPage,
                        InActiveTab = nextInActiveTab,
                        Depth = depth,
                        IsInteractive = isInteractive,
                        IsEditable = isEditable
                    });
                }

                // Recurse into children (even for inactive TabPages!)
                if (c.HasChildren && (!skipHidden || c is TabPage || c is TabControl || isScopeContainer || isLayout))
                {
                    WalkControls(
                        c,
                        fieldNameMap,
                        fullPath,
                        nextSemanticPrefix,
                        nextGroup,
                        nextTabPage,
                        nextInActiveTab,
                        depth + 1,
                        maxDepth,
                        includeHidden,
                        includeMenus,
                        includeStatus,
                        output);
                }
            }
        }

        private static void CollectToolStripItems(
            ToolStripItemCollection items,
            string prefix,
            string parentFullPath,
            string menuTextPrefix,
            string currentGroup,
            string currentTabPage,
            bool inActiveTab,
            int depth,
            bool isStatus,
            List<ControlEntry> output)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || item is ToolStripSeparator) continue;

                string cleanText = MetaFileModelHandlers.CleanMenuText(item.Text);
                string textPath = string.IsNullOrEmpty(menuTextPrefix)
                    ? cleanText
                    : (menuTextPrefix + "/" + cleanText);
                string itemName = !string.IsNullOrWhiteSpace(item.Name) ? item.Name : cleanText;
                string fullPath = parentFullPath + "/" + itemName;
                string semPath = prefix + ":" + (!string.IsNullOrWhiteSpace(item.Name) ? item.Name : textPath);

                bool hasDropDown = item is ToolStripDropDownItem dd && dd.DropDownItems != null && dd.DropDownItems.Count > 0;

                if (isStatus)
                {
                    output.Add(new ControlEntry
                    {
                        ToolItem = item,
                        Name = item.Name ?? "",
                        SemanticPath = semPath,
                        FullPath = fullPath,
                        TypeName = item.GetType().Name,
                        FullTypeName = item.GetType().FullName ?? item.GetType().Name,
                        Kind = "status_label",
                        Label = cleanText,
                        Group = currentGroup,
                        TabPage = currentTabPage,
                        InActiveTab = inActiveTab,
                        Depth = depth,
                        IsInteractive = false,
                        IsEditable = false
                    });
                }
                else
                {
                    if (!hasDropDown || item is ToolStripButton)
                    {
                        output.Add(new ControlEntry
                        {
                            ToolItem = item,
                            Name = item.Name ?? "",
                            SemanticPath = semPath,
                            FullPath = fullPath,
                            TypeName = item.GetType().Name,
                            FullTypeName = item.GetType().FullName ?? item.GetType().Name,
                            Kind = "menu_item",
                            Label = textPath,
                            Group = currentGroup,
                            TabPage = currentTabPage,
                            InActiveTab = inActiveTab,
                            Depth = depth,
                            IsInteractive = true,
                            IsEditable = false
                        });
                    }

                    if (item is ToolStripDropDownItem ddi && ddi.DropDownItems != null && ddi.DropDownItems.Count > 0)
                    {
                        CollectToolStripItems(ddi.DropDownItems, prefix, fullPath, textPath, currentGroup, currentTabPage, inActiveTab, depth + 1, false, output);
                    }
                }
            }
        }

        private static bool IsPureLayoutContainer(Control c)
        {
            if (c is TableLayoutPanel || c is FlowLayoutPanel || c is SplitContainer || c is SplitterPanel)
                return true;
            if (c.GetType() == typeof(Panel))
                return true;
            string n = c.GetType().Name;
            return n == "MetroPanel" || n == "SlidePanel";
        }

        private static bool IsMetroTextBox(Control c)
        {
            return c != null && string.Equals(c.GetType().FullName, "MetroFramework.Controls.MetroTextBox", StringComparison.Ordinal);
        }

        private static bool IsMetroTrackLike(Control c)
        {
            if (c == null) return false;
            string fn = c.GetType().FullName ?? "";
            return fn == "MetroFramework.Controls.MetroTrackBar" || fn == "MetroFramework.Controls.MetroScrollBar";
        }

        private static void ClassifyControl(Control c, out string kind, out bool isInteractive, out bool isEditable)
        {
            if (c is RadioButton) { kind = "radio"; isInteractive = true; isEditable = true; return; }
            if (c is CheckBox) { kind = "checkbox"; isInteractive = true; isEditable = true; return; }
            if (c is ButtonBase) { kind = "button"; isInteractive = true; isEditable = false; return; }
            if (c is NumericUpDown) { kind = "numeric"; isInteractive = true; isEditable = true; return; }
            if (c is ComboBox) { kind = "combobox"; isInteractive = true; isEditable = true; return; }
            if (c is CheckedListBox) { kind = "checked_listbox"; isInteractive = true; isEditable = true; return; }
            if (c is ListBox) { kind = "listbox"; isInteractive = true; isEditable = true; return; }
            if (c is TabControl) { kind = "tab"; isInteractive = true; isEditable = true; return; }
            if (c is TrackBar || IsMetroTrackLike(c)) { kind = "trackbar"; isInteractive = true; isEditable = true; return; }
            if (c is TextBoxBase || IsMetroTextBox(c)) { kind = "text"; isInteractive = true; isEditable = true; return; }
            if (c is ListView) { kind = "listview"; isInteractive = true; isEditable = true; return; }
            if (c is TreeView) { kind = "treeview"; isInteractive = true; isEditable = false; return; }
            if (c is DataGridView) { kind = "grid"; isInteractive = true; isEditable = true; return; }
            if (c is ProgressBar) { kind = "progressbar"; isInteractive = false; isEditable = false; return; }
            if (c is Label) { kind = "label"; isInteractive = false; isEditable = false; return; }
            if (c is GroupBox || c is TabPage || c is UserControl || IsPureLayoutContainer(c))
            {
                kind = "container";
                isInteractive = false;
                isEditable = false;
                return;
            }

            // Duck-typing fallback for custom third-party controls
            var t = c.GetType();
            var valProp = t.GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
            if (valProp != null && valProp.CanRead && valProp.CanWrite && IsNumericType(valProp.PropertyType))
            {
                kind = "numeric";
                isInteractive = true;
                isEditable = true;
                return;
            }
            var chkProp = t.GetProperty("Checked", BindingFlags.Public | BindingFlags.Instance);
            if (chkProp != null && chkProp.PropertyType == typeof(bool) && chkProp.CanRead && chkProp.CanWrite)
            {
                kind = "checkbox";
                isInteractive = true;
                isEditable = true;
                return;
            }

            kind = "other";
            isInteractive = false;
            isEditable = false;
        }

        private static string InferControlLabel(Control c, Control parent)
        {
            if (c is ButtonBase || c is CheckBox || c is RadioButton || c is GroupBox || c is TabPage)
            {
                string own = MetaFileModelHandlers.CleanMenuText(c.Text);
                if (!string.IsNullOrEmpty(own)) return own;
            }

            if (parent is TableLayoutPanel tlp)
            {
                try
                {
                    var pos = tlp.GetPositionFromControl(c);
                    if (pos.Column > 0)
                    {
                        var left = tlp.GetControlFromPosition(pos.Column - 1, pos.Row);
                        if (left is Label lbl && !string.IsNullOrWhiteSpace(lbl.Text))
                            return MetaFileModelHandlers.CleanMenuText(lbl.Text);
                    }
                    if (pos.Row > 0)
                    {
                        var top = tlp.GetControlFromPosition(pos.Column, pos.Row - 1);
                        if (top is Label lbl && !string.IsNullOrWhiteSpace(lbl.Text))
                            return MetaFileModelHandlers.CleanMenuText(lbl.Text);
                    }
                }
                catch { }
            }

            // Nearest left/above Label sibling in the same container
            if (parent != null && !(c is Label))
            {
                Label best = null;
                double bestScore = double.MaxValue;
                int cy = c.Top + c.Height / 2;
                for (int i = 0; i < parent.Controls.Count; i++)
                {
                    if (parent.Controls[i] is Label lbl && !string.IsNullOrWhiteSpace(lbl.Text))
                    {
                        int dy = Math.Abs((lbl.Top + lbl.Height / 2) - cy);
                        if (lbl.Right <= c.Left + 8 && dy <= Math.Max(20, c.Height))
                        {
                            double dist = (c.Left - lbl.Right) + dy * 2.0;
                            if (dist < bestScore)
                            {
                                bestScore = dist;
                                best = lbl;
                            }
                        }
                    }
                }
                if (best != null)
                    return MetaFileModelHandlers.CleanMenuText(best.Text);
            }

            // Check if inside a UserControl that exposes lblName/lblText (e.g. NudSetWithText)
            if (parent != null && parent.Parent is UserControl uc)
            {
                string ucText = TryReadStringProp(uc, "UName") ?? TryReadStringProp(uc, "UText");
                if (!string.IsNullOrWhiteSpace(ucText))
                    return ucText.Trim();
            }

            return "";
        }

        // =====================================================================
        // Control Lookup (Flexible & Unambiguous)
        // =====================================================================

        public static ControlEntry ResolveControl(Form form, object selectorObj, bool includeHidden = true)
        {
            if (selectorObj == null)
                throw new BridgeException("INVALID_PARAMS", "Missing required parameter 'control'.");

            string rawKey = null;
            string wantName = null;
            string wantPath = null;
            string wantText = null;
            string wantType = null;
            string wantContainer = null;
            string wantDialogResult = null;
            int? wantIndex = null;

            if (selectorObj is IDictionary<string, object> dict)
            {
                var sa = new JsonArgs(dict);
                wantName = sa.GetString("name");
                wantPath = sa.GetString("path") ?? sa.GetString("semanticPath");
                wantText = sa.GetString("text") ?? sa.GetString("label");
                wantType = sa.GetString("type") ?? sa.GetString("kind");
                wantContainer = sa.GetString("container") ?? sa.GetString("parent") ?? sa.GetString("group") ?? sa.GetString("tab");
                wantDialogResult = sa.GetString("dialogResult");
                wantIndex = sa.GetNullableInt("index");
                rawKey = wantPath ?? wantName ?? wantText;
            }
            else
            {
                rawKey = selectorObj.ToString().Trim();
            }

            if (string.IsNullOrWhiteSpace(rawKey) && string.IsNullOrWhiteSpace(wantType) && string.IsNullOrWhiteSpace(wantDialogResult))
                throw new BridgeException("INVALID_PARAMS", "Control selector cannot be empty.");

            var all = EnumerateControls(
                form,
                interactiveOnly: false,
                includeHidden: includeHidden,
                includeMenus: true,
                includeStatus: true,
                maxDepth: 24,
                filter: null);

            // Filter by container and type first if specified
            var pool = new List<ControlEntry>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (!string.IsNullOrWhiteSpace(wantType))
                {
                    if (!string.Equals(e.TypeName, wantType, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(e.Kind, wantType, StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                if (!string.IsNullOrWhiteSpace(wantContainer))
                {
                    bool inCont =
                        (e.FullPath != null && e.FullPath.IndexOf(wantContainer, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (e.SemanticPath != null && e.SemanticPath.IndexOf(wantContainer, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (e.Group != null && e.Group.IndexOf(wantContainer, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (e.TabPage != null && e.TabPage.IndexOf(wantContainer, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!inCont) continue;
                }
                pool.Add(e);
            }

            var matches = new List<ControlEntry>();

            // Priority 0: Explicit dialogResult match on Button controls (e.g. { dialogResult: "OK" })
            if (!string.IsNullOrWhiteSpace(wantDialogResult))
            {
                string dr = wantDialogResult.Trim();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i].Control is Button btn &&
                        string.Equals(btn.DialogResult.ToString(), dr, StringComparison.OrdinalIgnoreCase))
                        matches.Add(pool[i]);
                }
            }

            // Priority 1: Exact semanticPath or fullPath
            if (matches.Count == 0 && (!string.IsNullOrWhiteSpace(wantPath) || (!string.IsNullOrWhiteSpace(rawKey) && (rawKey.Contains("/") || rawKey.Contains(":") || rawKey.Contains("#")))))
            {
                string p = (wantPath ?? rawKey).Trim();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (string.Equals(pool[i].SemanticPath, p, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pool[i].FullPath, p, StringComparison.OrdinalIgnoreCase))
                        matches.Add(pool[i]);
                }
                if (matches.Count == 0 && p.Contains("/"))
                {
                    // Flexible suffix/segment path match (e.g. "jointControl/nudMoveUpperX" or "アンカー/円形に初期化")
                    string normP = p.Replace('\\', '/');
                    for (int i = 0; i < pool.Count; i++)
                    {
                        var e = pool[i];
                        if (MatchesSegmentedPath(e.SemanticPath, normP) ||
                            MatchesSegmentedPath(e.FullPath, normP) ||
                            (e.Kind == "menu_item" && !string.IsNullOrEmpty(e.Label) &&
                             string.Equals(e.Label, normP, StringComparison.OrdinalIgnoreCase)))
                            matches.Add(e);
                    }
                }
            }

            // Priority 2: Exact Name match
            if (matches.Count == 0 && !string.IsNullOrWhiteSpace(wantName ?? rawKey))
            {
                string n = (wantName ?? rawKey).Trim();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (!string.IsNullOrEmpty(pool[i].Name) &&
                        string.Equals(pool[i].Name, n, StringComparison.OrdinalIgnoreCase))
                        matches.Add(pool[i]);
                }
            }

            // Priority 3: Exact clean Text / Label match (prefer interactive controls)
            if (matches.Count == 0 && !string.IsNullOrWhiteSpace(wantText ?? rawKey))
            {
                string tx = MetaFileModelHandlers.CleanMenuText(wantText ?? rawKey);
                for (int i = 0; i < pool.Count; i++)
                {
                    var e = pool[i];
                    string cText = e.Control != null
                        ? MetaFileModelHandlers.CleanMenuText(e.Control.Text)
                        : MetaFileModelHandlers.CleanMenuText(e.ToolItem?.Text);
                    if (string.Equals(cText, tx, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(e.Label) && string.Equals(e.Label, tx, StringComparison.OrdinalIgnoreCase)))
                        matches.Add(e);
                }
                matches = PreferInteractive(matches);
            }

            // Priority 4: Substring match on Name / SemanticPath / Text / Label
            if (matches.Count == 0 && !string.IsNullOrWhiteSpace(rawKey))
            {
                string q = rawKey.Trim();
                for (int i = 0; i < pool.Count; i++)
                {
                    var e = pool[i];
                    string cText = e.Control != null
                        ? MetaFileModelHandlers.CleanMenuText(e.Control.Text)
                        : MetaFileModelHandlers.CleanMenuText(e.ToolItem?.Text);
                    if ((!string.IsNullOrEmpty(e.Name) && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(e.SemanticPath) && e.SemanticPath.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(cText) && cText.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(e.Label) && e.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                        matches.Add(e);
                }
                matches = PreferInteractive(matches);
            }

            // Priority 5: Type-only selection with index
            if (matches.Count == 0 && string.IsNullOrWhiteSpace(rawKey) && !string.IsNullOrWhiteSpace(wantType))
            {
                matches.AddRange(pool);
            }

            if (matches.Count == 0)
            {
                throw new BridgeException(
                    "CONTROL_NOT_FOUND",
                    "Control '" + (rawKey ?? wantType) + "' was not found in window '" + (form.Text ?? form.GetType().Name) + "'.");
            }

            if (wantIndex.HasValue)
            {
                if (wantIndex.Value < 0 || wantIndex.Value >= matches.Count)
                    throw new BridgeException("OUT_OF_RANGE", "Control match index " + wantIndex.Value + " out of range [0.." + (matches.Count - 1) + "].");
                return matches[wantIndex.Value];
            }

            if (matches.Count > 1)
            {
                var cands = new List<Dictionary<string, object>>();
                for (int i = 0; i < Math.Min(matches.Count, 12); i++)
                {
                    cands.Add(new Dictionary<string, object>
                    {
                        ["semanticPath"] = matches[i].SemanticPath,
                        ["fullPath"] = matches[i].FullPath,
                        ["name"] = matches[i].Name,
                        ["type"] = matches[i].TypeName,
                        ["label"] = matches[i].Label,
                        ["tabPage"] = matches[i].TabPage
                    });
                }
                throw new BridgeException(
                    "AMBIGUOUS_CONTROL",
                    "Multiple controls (" + matches.Count + ") matched '" + rawKey + "'. Use a specific semanticPath (e.g. '" + matches[0].SemanticPath + "') or pass { name, container, index }.",
                    new Dictionary<string, object> { ["candidates"] = cands });
            }

            return matches[0];
        }

        private static List<ControlEntry> PreferInteractive(List<ControlEntry> list)
        {
            if (list.Count <= 1) return list;
            var inter = new List<ControlEntry>();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].IsInteractive) inter.Add(list[i]);
            }
            return inter.Count > 0 ? inter : list;
        }

        private static bool MatchesSegmentedPath(string candidate, string wanted)
        {
            if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(wanted))
                return false;
            var candParts = candidate.Split('/');
            var wantParts = wanted.Split('/');
            if (wantParts.Length > candParts.Length)
                return false;
            int wi = wantParts.Length - 1;
            for (int ci = candParts.Length - 1; ci >= 0 && wi >= 0; ci--)
            {
                if (string.Equals(candParts[ci], wantParts[wi], StringComparison.OrdinalIgnoreCase))
                    wi--;
            }
            return wi < 0;
        }

        // =====================================================================
        // Control State Serialization (Read)
        // =====================================================================

        public static Dictionary<string, object> DescribeControl(ControlEntry entry, bool compact = false)
        {
            var d = new Dictionary<string, object>
            {
                ["semanticPath"] = entry.SemanticPath,
                ["name"] = entry.Name,
                ["type"] = entry.TypeName,
                ["kind"] = entry.Kind
            };

            if (!compact)
                d["fullPath"] = entry.FullPath;
            if (!string.IsNullOrEmpty(entry.Label))
                d["label"] = entry.Label;
            if (!string.IsNullOrEmpty(entry.Group))
                d["group"] = entry.Group;
            if (!string.IsNullOrEmpty(entry.TabPage))
            {
                d["tabPage"] = entry.TabPage;
                d["inActiveTab"] = entry.InActiveTab;
            }

            if (entry.ToolItem != null)
            {
                d["text"] = MetaFileModelHandlers.CleanMenuText(entry.ToolItem.Text);
                d["enabled"] = entry.ToolItem.Enabled;
                d["visible"] = entry.ToolItem.Visible;
                if (entry.ToolItem is ToolStripMenuItem tsmi && tsmi.CheckOnClick)
                    d["checked"] = tsmi.Checked;
                if (entry.Kind == "status_label")
                    d["value"] = entry.ToolItem.Text ?? "";
                return d;
            }

            var c = entry.Control;
            d["enabled"] = c.Enabled;
            d["visible"] = c.Visible;

            if (c is NumericUpDown nud)
            {
                d["value"] = (double)nud.Value;
                d["min"] = (double)nud.Minimum;
                d["max"] = (double)nud.Maximum;
                if (!compact)
                {
                    d["increment"] = (double)nud.Increment;
                    d["decimalPlaces"] = nud.DecimalPlaces;
                }
            }
            else if (c is RadioButton rb)
            {
                d["text"] = MetaFileModelHandlers.CleanMenuText(rb.Text);
                d["checked"] = rb.Checked;
                d["value"] = rb.Checked;
            }
            else if (c is CheckBox cb)
            {
                d["text"] = MetaFileModelHandlers.CleanMenuText(cb.Text);
                d["checked"] = cb.Checked;
                d["value"] = cb.Checked;
            }
            else if (c is ButtonBase btn)
            {
                d["text"] = MetaFileModelHandlers.CleanMenuText(btn.Text);
                if (btn is Button stdBtn && stdBtn.DialogResult != DialogResult.None)
                    d["dialogResult"] = stdBtn.DialogResult.ToString();
            }
            else if (c is ComboBox cmb)
            {
                d["selectedIndex"] = cmb.SelectedIndex;
                string selText = cmb.SelectedItem != null ? cmb.GetItemText(cmb.SelectedItem) : (cmb.Text ?? "");
                d["selectedText"] = selText;
                d["value"] = selText;
                d["itemCount"] = cmb.Items.Count;
                if (!compact)
                {
                    var items = new List<string>(Math.Min(cmb.Items.Count, 50));
                    for (int i = 0; i < Math.Min(cmb.Items.Count, 50); i++)
                        items.Add(cmb.GetItemText(cmb.Items[i]) ?? "");
                    d["items"] = items;
                }
            }
            else if (c is CheckedListBox clb)
            {
                var chkIdx = new List<int>();
                var chkTexts = new List<string>();
                for (int i = 0; i < clb.CheckedIndices.Count; i++)
                {
                    int idx = clb.CheckedIndices[i];
                    chkIdx.Add(idx);
                    if (idx >= 0 && idx < clb.Items.Count)
                        chkTexts.Add(clb.GetItemText(clb.Items[idx]) ?? "");
                }
                d["itemCount"] = clb.Items.Count;
                d["checkedIndices"] = chkIdx;
                d["checkedItems"] = chkTexts;
                d["value"] = chkIdx;
                if (!compact)
                {
                    var items = new List<string>(Math.Min(clb.Items.Count, 50));
                    for (int i = 0; i < Math.Min(clb.Items.Count, 50); i++)
                        items.Add(clb.GetItemText(clb.Items[i]) ?? "");
                    d["items"] = items;
                }
            }
            else if (c is ListBox lb)
            {
                d["selectedIndex"] = lb.SelectedIndex;
                string selText = lb.SelectedItem != null ? lb.GetItemText(lb.SelectedItem) : "";
                d["selectedText"] = selText;
                d["value"] = selText;
                d["itemCount"] = lb.Items.Count;
                if (lb.SelectionMode != SelectionMode.One)
                {
                    var selIdx = new List<int>();
                    for (int i = 0; i < lb.SelectedIndices.Count; i++)
                        selIdx.Add(lb.SelectedIndices[i]);
                    d["selectedIndices"] = selIdx;
                }
                if (!compact)
                {
                    var items = new List<string>(Math.Min(lb.Items.Count, 50));
                    for (int i = 0; i < Math.Min(lb.Items.Count, 50); i++)
                        items.Add(lb.GetItemText(lb.Items[i]) ?? "");
                    d["items"] = items;
                }
            }
            else if (c is TabControl tc)
            {
                d["selectedIndex"] = tc.SelectedIndex;
                string selTab = tc.SelectedTab != null ? MetaFileModelHandlers.CleanMenuText(tc.SelectedTab.Text) : "";
                d["selectedTab"] = selTab;
                d["value"] = selTab;
                var tabs = new List<Dictionary<string, object>>(tc.TabPages.Count);
                for (int i = 0; i < tc.TabPages.Count; i++)
                {
                    tabs.Add(new Dictionary<string, object>
                    {
                        ["index"] = i,
                        ["name"] = tc.TabPages[i].Name ?? "",
                        ["text"] = MetaFileModelHandlers.CleanMenuText(tc.TabPages[i].Text)
                    });
                }
                d["tabs"] = tabs;
            }
            else if (c is TrackBar tb)
            {
                d["value"] = tb.Value;
                d["min"] = tb.Minimum;
                d["max"] = tb.Maximum;
            }
            else if (IsMetroTrackLike(c))
            {
                object v = TryGetProp(c, "Value");
                object mn = TryGetProp(c, "Minimum");
                object mx = TryGetProp(c, "Maximum");
                if (v != null) d["value"] = v;
                if (mn != null) d["min"] = mn;
                if (mx != null) d["max"] = mx;
            }
            else if (c is TextBoxBase txb)
            {
                d["text"] = txb.Text ?? "";
                d["value"] = txb.Text ?? "";
                d["readOnly"] = txb.ReadOnly;
            }
            else if (IsMetroTextBox(c))
            {
                d["text"] = c.Text ?? "";
                d["value"] = c.Text ?? "";
                object ro = TryGetProp(c, "ReadOnly");
                if (ro is bool bro) d["readOnly"] = bro;
            }
            else if (c is ListView lv)
            {
                d["itemCount"] = lv.Items.Count;
                d["checkBoxes"] = lv.CheckBoxes;
                if (lv.Columns.Count > 0)
                {
                    var cols = new List<string>(lv.Columns.Count);
                    for (int i = 0; i < lv.Columns.Count; i++)
                        cols.Add(lv.Columns[i].Text ?? "");
                    d["columns"] = cols;
                }
                var sel = new List<int>();
                var selTexts = new List<string>();
                for (int i = 0; i < lv.SelectedIndices.Count; i++)
                {
                    int idx = lv.SelectedIndices[i];
                    sel.Add(idx);
                    if (idx >= 0 && idx < lv.Items.Count)
                        selTexts.Add(lv.Items[idx].Text ?? "");
                }
                d["selectedIndices"] = sel;
                d["selectedTexts"] = selTexts;
                if (lv.CheckBoxes)
                {
                    var chk = new List<int>();
                    var chkTexts = new List<string>();
                    for (int i = 0; i < lv.CheckedIndices.Count; i++)
                    {
                        int idx = lv.CheckedIndices[i];
                        chk.Add(idx);
                        if (idx >= 0 && idx < lv.Items.Count)
                            chkTexts.Add(lv.Items[idx].Text ?? "");
                    }
                    d["checkedIndices"] = chk;
                    d["checkedTexts"] = chkTexts;
                }
                if (!compact)
                {
                    int cap = Math.Min(lv.Items.Count, 50);
                    var items = new List<Dictionary<string, object>>(cap);
                    for (int i = 0; i < cap; i++)
                    {
                        var it = lv.Items[i];
                        var row = new Dictionary<string, object>
                        {
                            ["index"] = i,
                            ["text"] = it.Text ?? "",
                            ["selected"] = it.Selected
                        };
                        if (lv.CheckBoxes) row["checked"] = it.Checked;
                        if (it.SubItems.Count > 1)
                        {
                            var subs = new List<string>(it.SubItems.Count);
                            for (int s = 0; s < it.SubItems.Count; s++)
                                subs.Add(it.SubItems[s].Text ?? "");
                            row["subItems"] = subs;
                        }
                        items.Add(row);
                    }
                    d["items"] = items;
                }
                d["value"] = sel;
            }
            else if (c is DataGridView dgv)
            {
                d["rowCount"] = dgv.Rows.Count;
                d["columnCount"] = dgv.Columns.Count;
                var cols = new List<string>(dgv.Columns.Count);
                for (int i = 0; i < dgv.Columns.Count; i++)
                    cols.Add(dgv.Columns[i].HeaderText ?? dgv.Columns[i].Name ?? ("col" + i));
                d["columns"] = cols;
                var selRows = new List<int>();
                for (int i = 0; i < dgv.SelectedRows.Count; i++)
                    selRows.Add(dgv.SelectedRows[i].Index);
                d["selectedRows"] = selRows;
                d["value"] = selRows;
            }
            else if (c is ProgressBar pb)
            {
                d["value"] = pb.Value;
                d["min"] = pb.Minimum;
                d["max"] = pb.Maximum;
            }
            else
            {
                d["text"] = MetaFileModelHandlers.CleanMenuText(c.Text);
                if (entry.Kind == "numeric")
                {
                    object v = TryGetProp(c, "Value");
                    if (v != null) d["value"] = v;
                }
                else if (entry.Kind == "checkbox")
                {
                    object v = TryGetProp(c, "Checked");
                    if (v != null) { d["checked"] = v; d["value"] = v; }
                }
            }

            return d;
        }

        public static Dictionary<string, string> ReadStatusStrip(Form form)
        {
            var status = new Dictionary<string, string>();
            if (form == null || form.IsDisposed) return status;
            CollectStatusRec(form, status);
            return status;
        }

        private static void CollectStatusRec(Control parent, Dictionary<string, string> status)
        {
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                var c = parent.Controls[i];
                if (c == null || c.IsDisposed) continue;
                if (c is StatusStrip ss)
                {
                    for (int j = 0; j < ss.Items.Count; j++)
                    {
                        var it = ss.Items[j];
                        if (it == null || it is ToolStripSeparator) continue;
                        string key = !string.IsNullOrWhiteSpace(it.Name) ? it.Name : ("item_" + j);
                        status[key] = it.Text ?? "";
                    }
                }
                else if (c.HasChildren)
                {
                    CollectStatusRec(c, status);
                }
            }
        }

        // =====================================================================
        // Control Mutation with Automatic Read-Back Verification
        // =====================================================================

        public static Dictionary<string, object> SetControlValue(
            ControlEntry entry,
            JsonArgs valueArgs,
            bool activateTab = true,
            bool clamp = false,
            bool forceDisabled = false,
            bool verify = true,
            bool pumpEvents = true)
        {
            if (entry.ToolItem != null)
                throw new BridgeException("INVALID_CONTROL", "ToolStrip/Menu item '" + entry.SemanticPath + "' cannot be assigned a value; use plugin.click instead.");

            var c = entry.Control;
            if (c == null || c.IsDisposed)
                throw new BridgeException("CONTROL_DISPOSED", "Target control '" + entry.SemanticPath + "' has been disposed.");

            if (activateTab)
                ActivateAncestorTabs(c, pumpEvents);

            if (!c.Enabled && !forceDisabled)
            {
                throw new BridgeException(
                    "CONTROL_DISABLED",
                    "Control '" + entry.SemanticPath + "' (" + entry.TypeName + ") is currently disabled.",
                    DescribeControl(entry, compact: true));
            }

            var before = DescribeControl(entry, compact: true);
            string mismatchReason = null;

            object rawVal = valueArgs.GetRaw("value");

            if (c is NumericUpDown nud)
            {
                object numRaw = rawVal;
                if (numRaw == null)
                    throw new BridgeException("INVALID_PARAMS", "NumericUpDown '" + entry.SemanticPath + "' requires a numeric 'value'.");
                if (!JsonCodec.TryToDouble(numRaw, out double dv))
                    throw new BridgeException("INVALID_PARAMS", "Invalid numeric value '" + numRaw + "' for '" + entry.SemanticPath + "'.");

                decimal dec = Convert.ToDecimal(dv, CultureInfo.InvariantCulture);
                if (dec < nud.Minimum || dec > nud.Maximum)
                {
                    if (clamp)
                        dec = Math.Max(nud.Minimum, Math.Min(nud.Maximum, dec));
                    else
                        throw new BridgeException(
                            "OUT_OF_RANGE",
                            "Value " + dec + " for '" + entry.SemanticPath + "' is out of range [" + nud.Minimum + ", " + nud.Maximum + "].");
                }
                if (nud.Value != dec)
                {
                    nud.Value = dec;
                    if (pumpEvents) Application.DoEvents();
                }

                decimal actual = nud.Value;
                if (Math.Abs((double)(actual - dec)) > 1e-4)
                    mismatchReason = "Expected " + dec + ", read back " + actual;
            }
            else if (c is RadioButton rb)
            {
                bool want = valueArgs.Has("checked")
                    ? valueArgs.GetBool("checked", true)
                    : (rawVal == null ? true : (JsonCodec.TryToBool(rawVal, out bool b) ? b : true));
                if (rb.Checked != want)
                {
                    rb.Checked = want;
                    if (pumpEvents) Application.DoEvents();
                }
                if (rb.Checked != want)
                    mismatchReason = "Expected checked=" + want + ", read back " + rb.Checked;
            }
            else if (c is CheckBox cb)
            {
                bool want;
                if (valueArgs.Has("checked"))
                    want = valueArgs.GetBool("checked");
                else if (rawVal != null && JsonCodec.TryToBool(rawVal, out bool b))
                    want = b;
                else
                    throw new BridgeException("INVALID_PARAMS", "CheckBox '" + entry.SemanticPath + "' requires boolean 'value' or 'checked'.");

                if (cb.Checked != want)
                {
                    cb.Checked = want;
                    if (pumpEvents) Application.DoEvents();
                }
                if (cb.Checked != want)
                    mismatchReason = "Expected checked=" + want + ", read back " + cb.Checked;
            }
            else if (c is ComboBox cmb)
            {
                int targetIdx = ResolveComboBoxTarget(cmb, valueArgs, rawVal);
                if (targetIdx < 0 || targetIdx >= cmb.Items.Count)
                {
                    if (cmb.DropDownStyle != ComboBoxStyle.DropDownList && rawVal is string freeText)
                    {
                        if (!string.Equals(cmb.Text, freeText, StringComparison.Ordinal))
                        {
                            cmb.Text = freeText;
                            if (pumpEvents) Application.DoEvents();
                        }
                        if (!string.Equals(cmb.Text, freeText, StringComparison.Ordinal))
                            mismatchReason = "Expected text='" + freeText + "', read back '" + cmb.Text + "'";
                    }
                    else
                    {
                        throw new BridgeException("NOT_FOUND", "Item '" + (valueArgs.GetString("selectedText") ?? rawVal) + "' not found in ComboBox '" + entry.SemanticPath + "' (" + cmb.Items.Count + " items).");
                    }
                }
                else
                {
                    if (cmb.SelectedIndex != targetIdx)
                    {
                        cmb.SelectedIndex = targetIdx;
                        if (pumpEvents) Application.DoEvents();
                    }
                    if (cmb.SelectedIndex != targetIdx)
                        mismatchReason = "Expected selectedIndex=" + targetIdx + ", read back " + cmb.SelectedIndex;
                }
            }
            else if (c is CheckedListBox clb)
            {
                ApplyCheckedListBox(clb, valueArgs, rawVal, out mismatchReason);
                if (pumpEvents) Application.DoEvents();
            }
            else if (c is ListBox lb)
            {
                int targetIdx = ResolveListBoxTarget(lb, valueArgs, rawVal);
                if (targetIdx < 0 || targetIdx >= lb.Items.Count)
                    throw new BridgeException("NOT_FOUND", "Item not found in ListBox '" + entry.SemanticPath + "'.");
                if (lb.SelectedIndex != targetIdx)
                {
                    lb.SelectedIndex = targetIdx;
                    if (pumpEvents) Application.DoEvents();
                }
                if (lb.SelectedIndex != targetIdx)
                    mismatchReason = "Expected selectedIndex=" + targetIdx + ", read back " + lb.SelectedIndex;
            }
            else if (c is TabControl tc)
            {
                object tabTarget = valueArgs.GetRaw("tab") ?? valueArgs.GetRaw("selectedIndex") ?? valueArgs.GetRaw("selectedText") ?? rawVal;
                int tabIdx = ResolveTabPageIndex(tc, tabTarget);
                if (tc.SelectedIndex != tabIdx)
                {
                    tc.SelectedIndex = tabIdx;
                    if (pumpEvents) Application.DoEvents();
                }
                if (tc.SelectedIndex != tabIdx)
                    mismatchReason = "Expected selectedIndex=" + tabIdx + ", read back " + tc.SelectedIndex;
            }
            else if (c is TrackBar tb)
            {
                if (rawVal == null || !JsonCodec.TryToInt(rawVal, out int iv))
                    throw new BridgeException("INVALID_PARAMS", "TrackBar '" + entry.SemanticPath + "' requires an integer 'value'.");
                if (iv < tb.Minimum || iv > tb.Maximum)
                {
                    if (clamp) iv = Math.Max(tb.Minimum, Math.Min(tb.Maximum, iv));
                    else throw new BridgeException("OUT_OF_RANGE", "Value " + iv + " out of range [" + tb.Minimum + ", " + tb.Maximum + "].");
                }
                if (tb.Value != iv)
                {
                    tb.Value = iv;
                    TryInvokeProtectedMethod(tb, "OnScroll", EventArgs.Empty);
                    if (pumpEvents) Application.DoEvents();
                }
                if (tb.Value != iv)
                    mismatchReason = "Expected " + iv + ", read back " + tb.Value;
            }
            else if (IsMetroTrackLike(c))
            {
                if (rawVal == null || !JsonCodec.TryToInt(rawVal, out int iv))
                    throw new BridgeException("INVALID_PARAMS", "Track control '" + entry.SemanticPath + "' requires an integer 'value'.");
                int mn = Convert.ToInt32(TryGetProp(c, "Minimum") ?? int.MinValue);
                int mx = Convert.ToInt32(TryGetProp(c, "Maximum") ?? int.MaxValue);
                if (iv < mn || iv > mx)
                {
                    if (clamp) iv = Math.Max(mn, Math.Min(mx, iv));
                    else throw new BridgeException("OUT_OF_RANGE", "Value " + iv + " out of range [" + mn + ", " + mx + "].");
                }
                TrySetProp(c, "Value", iv);
                if (pumpEvents) Application.DoEvents();
                int actual = Convert.ToInt32(TryGetProp(c, "Value") ?? iv);
                if (actual != iv)
                    mismatchReason = "Expected " + iv + ", read back " + actual;
            }
            else if (c is TextBoxBase txb)
            {
                if (txb.ReadOnly && !forceDisabled)
                    throw new BridgeException("CONTROL_READONLY", "TextBox '" + entry.SemanticPath + "' is read-only.");
                string str = rawVal == null ? "" : Convert.ToString(rawVal, CultureInfo.InvariantCulture);
                if (!string.Equals(txb.Text, str, StringComparison.Ordinal))
                {
                    txb.Text = str;
                    TryInvokeProtectedMethod(txb, "OnValidated", EventArgs.Empty);
                    if (pumpEvents) Application.DoEvents();
                }
                if (!string.Equals(txb.Text, str, StringComparison.Ordinal))
                    mismatchReason = "Expected '" + str + "', read back '" + txb.Text + "'";
            }
            else if (IsMetroTextBox(c))
            {
                string str = rawVal == null ? "" : Convert.ToString(rawVal, CultureInfo.InvariantCulture);
                if (!string.Equals(c.Text, str, StringComparison.Ordinal))
                {
                    c.Text = str;
                    TryInvokeProtectedMethod(c, "OnValidated", EventArgs.Empty);
                    if (pumpEvents) Application.DoEvents();
                }
                if (!string.Equals(c.Text, str, StringComparison.Ordinal))
                    mismatchReason = "Expected '" + str + "', read back '" + c.Text + "'";
            }
            else if (c is DataGridView dgv)
            {
                ApplyDataGridView(dgv, valueArgs, rawVal);
                if (pumpEvents) Application.DoEvents();
            }
            else if (c is ListView lv)
            {
                ApplyListView(lv, valueArgs, rawVal);
                if (pumpEvents) Application.DoEvents();
            }
            else
            {
                // Generic reflection fallback for custom controls
                var valProp = c.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
                var chkProp = c.GetType().GetProperty("Checked", BindingFlags.Public | BindingFlags.Instance);
                if (valProp != null && valProp.CanWrite && rawVal != null)
                {
                    object coerced = Convert.ChangeType(rawVal, valProp.PropertyType, CultureInfo.InvariantCulture);
                    valProp.SetValue(c, coerced, null);
                    if (pumpEvents) Application.DoEvents();
                }
                else if (chkProp != null && chkProp.PropertyType == typeof(bool) && chkProp.CanWrite &&
                         JsonCodec.TryToBool(valueArgs.Has("checked") ? valueArgs.GetRaw("checked") : rawVal, out bool b))
                {
                    chkProp.SetValue(c, b, null);
                    if (pumpEvents) Application.DoEvents();
                }
                else
                {
                    throw new BridgeException("UNSUPPORTED_CONTROL", "Control '" + entry.SemanticPath + "' of type '" + entry.TypeName + "' does not support value assignment.");
                }
            }

            var after = DescribeControl(entry, compact: true);
            bool verified = verify ? string.IsNullOrEmpty(mismatchReason) : true;

            var res = new Dictionary<string, object>
            {
                ["semanticPath"] = entry.SemanticPath,
                ["name"] = entry.Name,
                ["type"] = entry.TypeName,
                ["kind"] = entry.Kind,
                ["before"] = before,
                ["after"] = after,
                ["verified"] = verified
            };
            if (!string.IsNullOrEmpty(mismatchReason))
                res["mismatch"] = mismatchReason;
            return res;
        }

        private static int ResolveComboBoxTarget(ComboBox cmb, JsonArgs args, object rawVal)
        {
            if (args.Has("selectedIndex"))
            {
                int idx = args.RequireInt("selectedIndex");
                return (idx >= 0 && idx < cmb.Items.Count) ? idx : -1;
            }
            string wantText = args.GetString("selectedText");
            if (wantText == null && rawVal != null)
            {
                if (!(rawVal is string) && JsonCodec.TryToInt(rawVal, out int idx))
                    return (idx >= 0 && idx < cmb.Items.Count) ? idx : -1;
                wantText = rawVal.ToString();
            }
            if (wantText == null) return -1;

            string trimmed = wantText.Trim();
            for (int i = 0; i < cmb.Items.Count; i++)
            {
                if (string.Equals(cmb.GetItemText(cmb.Items[i]), trimmed, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            for (int i = 0; i < cmb.Items.Count; i++)
            {
                string it = cmb.GetItemText(cmb.Items[i]) ?? "";
                if (it.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            }
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int strIdx) &&
                strIdx >= 0 && strIdx < cmb.Items.Count)
                return strIdx;
            return -1;
        }

        private static int ResolveListBoxTarget(ListBox lb, JsonArgs args, object rawVal)
        {
            if (args.Has("selectedIndex"))
            {
                int idx = args.RequireInt("selectedIndex");
                return (idx >= 0 && idx < lb.Items.Count) ? idx : -1;
            }
            string wantText = args.GetString("selectedText");
            if (wantText == null && rawVal != null)
            {
                if (!(rawVal is string) && JsonCodec.TryToInt(rawVal, out int idx))
                    return (idx >= 0 && idx < lb.Items.Count) ? idx : -1;
                wantText = rawVal.ToString();
            }
            if (wantText == null) return -1;

            string trimmed = wantText.Trim();
            for (int i = 0; i < lb.Items.Count; i++)
            {
                if (string.Equals(lb.GetItemText(lb.Items[i]), trimmed, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            for (int i = 0; i < lb.Items.Count; i++)
            {
                string it = lb.GetItemText(lb.Items[i]) ?? "";
                if (it.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            }
            return -1;
        }

        private static int ResolveTabPageIndex(TabControl tc, object rawTarget)
        {
            if (rawTarget == null)
                throw new BridgeException("INVALID_PARAMS", "Missing target tab index or name.");
            if (!(rawTarget is string) && JsonCodec.TryToInt(rawTarget, out int idx))
            {
                if (idx < 0 || idx >= tc.TabPages.Count)
                    throw new BridgeException("OUT_OF_RANGE", "Tab index " + idx + " out of range [0.." + (tc.TabPages.Count - 1) + "].");
                return idx;
            }
            string s = MetaFileModelHandlers.CleanMenuText(rawTarget.ToString());
            for (int i = 0; i < tc.TabPages.Count; i++)
            {
                if (string.Equals(tc.TabPages[i].Name, s, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(MetaFileModelHandlers.CleanMenuText(tc.TabPages[i].Text), s, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            for (int i = 0; i < tc.TabPages.Count; i++)
            {
                if (MetaFileModelHandlers.CleanMenuText(tc.TabPages[i].Text).IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            }
            if (int.TryParse(s, out int strIdx) && strIdx >= 0 && strIdx < tc.TabPages.Count)
                return strIdx;

            throw new BridgeException("NOT_FOUND", "Tab page '" + s + "' not found in '" + tc.Name + "'.");
        }

        private static void ApplyCheckedListBox(CheckedListBox clb, JsonArgs args, object rawVal, out string mismatchReason)
        {
            mismatchReason = null;
            var targetSet = new HashSet<int>();

            if (rawVal is string sv)
            {
                string low = sv.Trim().ToLowerInvariant();
                if (low == "all")
                {
                    for (int i = 0; i < clb.Items.Count; i++) targetSet.Add(i);
                }
                else if (low == "none" || low == "clear")
                {
                    // empty set
                }
                else
                {
                    for (int i = 0; i < clb.Items.Count; i++)
                    {
                        if (string.Equals(clb.GetItemText(clb.Items[i]), sv.Trim(), StringComparison.OrdinalIgnoreCase))
                            targetSet.Add(i);
                    }
                }
            }
            else if (args.Has("checkedIndices") || (rawVal is IEnumerable && !(rawVal is string) && !(rawVal is IDictionary)))
            {
                var rawList = args.Has("checkedIndices") ? args.GetRaw("checkedIndices") : rawVal;
                foreach (var item in (IEnumerable)rawList)
                {
                    if (item == null) continue;
                    if (JsonCodec.TryToInt(item, out int idx))
                    {
                        if (idx >= 0 && idx < clb.Items.Count) targetSet.Add(idx);
                    }
                    else
                    {
                        string text = item.ToString().Trim();
                        for (int i = 0; i < clb.Items.Count; i++)
                        {
                            if (string.Equals(clb.GetItemText(clb.Items[i]), text, StringComparison.OrdinalIgnoreCase))
                                targetSet.Add(i);
                        }
                    }
                }
            }
            else if (args.Has("checkedItems"))
            {
                var names = args.GetStringArray("checkedItems") ?? new string[0];
                for (int n = 0; n < names.Length; n++)
                {
                    for (int i = 0; i < clb.Items.Count; i++)
                    {
                        if (string.Equals(clb.GetItemText(clb.Items[i]), names[n], StringComparison.OrdinalIgnoreCase))
                            targetSet.Add(i);
                    }
                }
            }
            else
            {
                throw new BridgeException("INVALID_PARAMS", "CheckedListBox requires 'value' ('all'|'none'|int[]|string[]), 'checkedIndices', or 'checkedItems'.");
            }

            for (int i = 0; i < clb.Items.Count; i++)
            {
                bool want = targetSet.Contains(i);
                if (clb.GetItemChecked(i) != want)
                    clb.SetItemChecked(i, want);
            }

            for (int i = 0; i < clb.Items.Count; i++)
            {
                bool want = targetSet.Contains(i);
                if (clb.GetItemChecked(i) != want)
                {
                    mismatchReason = "Item " + i + " expected checked=" + want + ", read back " + clb.GetItemChecked(i);
                    break;
                }
            }
        }

        private static void ApplyDataGridView(DataGridView dgv, JsonArgs args, object rawVal)
        {
            if (rawVal is IDictionary<string, object> cellObj)
            {
                var ca = new JsonArgs(cellObj);
                int row = ca.RequireInt("row");
                object colKey = ca.GetRaw("column");
                object cellVal = ca.GetRaw("value");
                if (row < 0 || row >= dgv.Rows.Count)
                    throw new BridgeException("OUT_OF_RANGE", "DataGridView row " + row + " out of range.");
                int col = 0;
                if (colKey != null && JsonCodec.TryToInt(colKey, out int ci))
                    col = ci;
                else if (colKey is string colName)
                {
                    col = -1;
                    for (int i = 0; i < dgv.Columns.Count; i++)
                    {
                        if (string.Equals(dgv.Columns[i].Name, colName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(dgv.Columns[i].HeaderText, colName, StringComparison.OrdinalIgnoreCase))
                        {
                            col = i;
                            break;
                        }
                    }
                }
                if (col < 0 || col >= dgv.Columns.Count)
                    throw new BridgeException("OUT_OF_RANGE", "DataGridView column '" + colKey + "' not found.");
                dgv.Rows[row].Cells[col].Value = cellVal;
                return;
            }

            int[] rows = args.GetIntArray("selectedRows") ?? (rawVal != null ? new JsonArgs(new Dictionary<string, object> { ["v"] = rawVal }).GetIntArray("v") : null);
            if (rows != null)
            {
                dgv.ClearSelection();
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i] >= 0 && rows[i] < dgv.Rows.Count)
                        dgv.Rows[rows[i]].Selected = true;
                }
                return;
            }
            throw new BridgeException("INVALID_PARAMS", "DataGridView requires 'selectedRows' (int[]) or value={ row, column, value }.");
        }

        private static void ApplyListView(ListView lv, JsonArgs args, object rawVal)
        {
            var selSet = ResolveListViewTargetSet(lv, args.Has("selectedIndices") ? args.GetRaw("selectedIndices") : null, args.GetStringArray("selectedTexts"), rawVal);
            if (selSet != null)
            {
                for (int i = 0; i < lv.Items.Count; i++)
                    lv.Items[i].Selected = selSet.Contains(i);
            }
            if (lv.CheckBoxes && (args.Has("checkedIndices") || args.Has("checkedTexts")))
            {
                var cset = ResolveListViewTargetSet(lv, args.Has("checkedIndices") ? args.GetRaw("checkedIndices") : null, args.GetStringArray("checkedTexts"), null) ?? new HashSet<int>();
                for (int i = 0; i < lv.Items.Count; i++)
                    lv.Items[i].Checked = cset.Contains(i);
            }
        }

        private static HashSet<int> ResolveListViewTargetSet(ListView lv, object rawIndices, string[] texts, object fallbackVal)
        {
            var set = new HashSet<int>();
            bool touched = false;

            object src = rawIndices ?? (texts == null ? fallbackVal : null);
            if (src is string sv)
            {
                touched = true;
                string low = sv.Trim().ToLowerInvariant();
                if (low == "all")
                {
                    for (int i = 0; i < lv.Items.Count; i++) set.Add(i);
                }
                else if (low != "none" && low != "clear")
                {
                    MatchListViewText(lv, sv.Trim(), set);
                }
            }
            else if (src is IEnumerable en && !(src is string) && !(src is IDictionary))
            {
                touched = true;
                foreach (var item in en)
                {
                    if (item == null) continue;
                    if (!(item is string) && JsonCodec.TryToInt(item, out int idx))
                    {
                        if (idx >= 0 && idx < lv.Items.Count) set.Add(idx);
                    }
                    else
                    {
                        string s = item.ToString().Trim();
                        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int strIdx) && strIdx >= 0 && strIdx < lv.Items.Count)
                            set.Add(strIdx);
                        else
                            MatchListViewText(lv, s, set);
                    }
                }
            }
            else if (src != null && JsonCodec.TryToInt(src, out int singleIdx))
            {
                touched = true;
                if (singleIdx >= 0 && singleIdx < lv.Items.Count) set.Add(singleIdx);
            }

            if (texts != null)
            {
                touched = true;
                for (int i = 0; i < texts.Length; i++)
                    MatchListViewText(lv, texts[i], set);
            }

            return touched ? set : null;
        }

        private static void MatchListViewText(ListView lv, string query, HashSet<int> set)
        {
            if (string.IsNullOrWhiteSpace(query)) return;
            string q = query.Trim();
            bool exactHit = false;
            for (int i = 0; i < lv.Items.Count; i++)
            {
                if (string.Equals(lv.Items[i].Text, q, StringComparison.OrdinalIgnoreCase))
                {
                    set.Add(i);
                    exactHit = true;
                }
            }
            if (exactHit) return;
            for (int i = 0; i < lv.Items.Count; i++)
            {
                var it = lv.Items[i];
                if ((it.Text ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    set.Add(i);
                    continue;
                }
                for (int s = 1; s < it.SubItems.Count; s++)
                {
                    if ((it.SubItems[s].Text ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        set.Add(i);
                        break;
                    }
                }
            }
        }

        // =====================================================================
        // Control Click (Button / Menu Item / ToolStrip)
        // =====================================================================

        public static Dictionary<string, object> ClickControl(
            BridgeContext ctx,
            Form form,
            ControlEntry entry,
            bool activateTab,
            bool isAsync,
            string[] readBackControls,
            bool invalidateModel,
            int timeoutMs)
        {
            if (entry.ToolItem != null)
            {
                if (!entry.ToolItem.Enabled)
                    throw new BridgeException("CONTROL_DISABLED", "Menu/ToolStrip item '" + entry.SemanticPath + "' is disabled.");

                if (isAsync)
                {
                    var item = entry.ToolItem;
                    ctx.BeginOnUi(() => { item.PerformClick(); });
                    return new Dictionary<string, object>
                    {
                        ["clicked"] = true,
                        ["async"] = true,
                        ["control"] = entry.SemanticPath,
                        ["type"] = entry.TypeName
                    };
                }

                var beforeForms = SnapshotOpenForms();
                entry.ToolItem.PerformClick();
                Application.DoEvents();
                if (invalidateModel) ctx.InvalidateBatchPmx();

                return BuildClickResult(ctx, form, entry, beforeForms, readBackControls);
            }

            var c = entry.Control;
            if (c == null || c.IsDisposed)
                throw new BridgeException("CONTROL_DISPOSED", "Control '" + entry.SemanticPath + "' has been disposed.");

            if (activateTab)
                ActivateAncestorTabs(c);

            if (!c.Enabled)
                throw new BridgeException("CONTROL_DISABLED", "Control '" + entry.SemanticPath + "' (" + entry.TypeName + ") is currently disabled.");

            Action invokeClick = () =>
            {
                if (c is Button btn)
                    btn.PerformClick();
                else if (c is RadioButton rb)
                    rb.Checked = true;
                else if (c is CheckBox cb)
                    cb.Checked = !cb.Checked;
                else
                {
                    var pc = c.GetType().GetMethod("PerformClick", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (pc != null)
                        pc.Invoke(c, null);
                    else if (!TryInvokeProtectedMethod(c, "OnClick", EventArgs.Empty))
                        throw new BridgeException("UNSUPPORTED_CONTROL", "Control '" + entry.SemanticPath + "' (" + entry.TypeName + ") does not support click.");
                }
            };

            if (isAsync)
            {
                ctx.BeginOnUi(() =>
                {
                    if (!c.IsDisposed && c.Enabled)
                        invokeClick();
                });
                return new Dictionary<string, object>
                {
                    ["clicked"] = true,
                    ["async"] = true,
                    ["control"] = entry.SemanticPath,
                    ["type"] = entry.TypeName
                };
            }

            var before = SnapshotOpenForms();
            invokeClick();
            Application.DoEvents();
            if (invalidateModel) ctx.InvalidateBatchPmx();

            return BuildClickResult(ctx, form, entry, before, readBackControls);
        }

        private static Dictionary<string, object> BuildClickResult(
            BridgeContext ctx,
            Form form,
            ControlEntry entry,
            HashSet<Form> beforeForms,
            string[] readBackControls)
        {
            var opened = new List<Dictionary<string, object>>();
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f == null || f.IsDisposed || beforeForms.Contains(f)) continue;
                opened.Add(new Dictionary<string, object>
                {
                    ["title"] = f.Text ?? "",
                    ["typeName"] = f.GetType().FullName,
                    ["visible"] = f.Visible
                });
            }

            bool formStillOpen = form != null && !form.IsDisposed && form.Visible;
            var res = new Dictionary<string, object>
            {
                ["clicked"] = true,
                ["async"] = false,
                ["control"] = entry.SemanticPath,
                ["name"] = entry.Name,
                ["type"] = entry.TypeName,
                ["windowStillOpen"] = formStillOpen,
                ["openedWindows"] = opened
            };

            if (formStillOpen)
            {
                var status = ReadStatusStrip(form);
                if (status.Count > 0)
                    res["statusBar"] = status;

                if (readBackControls != null && readBackControls.Length > 0)
                {
                    var rb = new Dictionary<string, object>();
                    for (int i = 0; i < readBackControls.Length; i++)
                    {
                        try
                        {
                            var ce = ResolveControl(form, readBackControls[i], includeHidden: true);
                            rb[readBackControls[i]] = DescribeControl(ce, compact: true);
                        }
                        catch (Exception ex)
                        {
                            rb[readBackControls[i]] = new Dictionary<string, object> { ["error"] = ex.Message };
                        }
                    }
                    res["readBack"] = rb;
                }
            }

            return res;
        }

        // =====================================================================
        // Per-Part Parameter Presets (preset_save / preset_load / presets)
        // =====================================================================

        public static string GetPresetRootDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "PmxAgentBridge", "plugin-presets");
        }

        public static Dictionary<string, object> SavePreset(
            OpenPluginWindow win,
            string presetName,
            string part,
            string description,
            string explicitPath,
            string[] includeControls,
            string[] excludeControls,
            bool skipModelSpecific)
        {
            string pluginKey = ResolvePresetPluginKey(win);
            string safeName = SanitizeFileToken(!string.IsNullOrWhiteSpace(presetName) ? presetName : part);
            if (string.IsNullOrWhiteSpace(safeName))
                throw new BridgeException("INVALID_PARAMS", "Provide 'name' or 'part' for the preset.");

            string outPath;
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                outPath = Path.GetFullPath(explicitPath);
            }
            else
            {
                string dir = Path.Combine(GetPresetRootDir(), SanitizeFileToken(pluginKey));
                outPath = Path.Combine(dir, safeName + ".json");
            }

            var includeSet = includeControls != null && includeControls.Length > 0
                ? new HashSet<string>(includeControls, StringComparer.OrdinalIgnoreCase)
                : null;
            var excludeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (excludeControls != null)
            {
                for (int i = 0; i < excludeControls.Length; i++)
                    excludeSet.Add(excludeControls[i]);
            }
            if (skipModelSpecific && win.Adapter?.ModelSpecificControls != null)
            {
                for (int i = 0; i < win.Adapter.ModelSpecificControls.Length; i++)
                    excludeSet.Add(win.Adapter.ModelSpecificControls[i]);
            }

            var allControls = EnumerateControls(
                win.Form,
                interactiveOnly: true,
                includeHidden: true,
                includeMenus: false,
                includeStatus: false,
                maxDepth: 24,
                filter: null);

            var savedItems = new List<Dictionary<string, object>>();
            for (int i = 0; i < allControls.Count; i++)
            {
                var e = allControls[i];
                if (!e.IsEditable || e.Control == null) continue;
                if (e.Kind == "tab" || e.Kind == "grid" || e.Kind == "listview") continue;

                // Only save checked RadioButtons to keep preset clean & avoid unchecking conflicts
                if (e.Control is RadioButton rb && !rb.Checked)
                    continue;

                // Skip read-only TextBoxes
                if (e.Control is TextBoxBase txb && txb.ReadOnly)
                    continue;

                if (includeSet != null &&
                    !includeSet.Contains(e.SemanticPath) &&
                    !includeSet.Contains(e.Name))
                    continue;

                if (excludeSet.Contains(e.SemanticPath) || excludeSet.Contains(e.Name))
                    continue;

                var desc = DescribeControl(e, compact: true);
                var item = new Dictionary<string, object>
                {
                    ["semanticPath"] = e.SemanticPath,
                    ["name"] = e.Name,
                    ["type"] = e.TypeName,
                    ["kind"] = e.Kind,
                    ["value"] = desc.TryGetValue("value", out object v) ? v : null
                };
                if (!string.IsNullOrEmpty(e.Label)) item["label"] = e.Label;
                if (!string.IsNullOrEmpty(e.TabPage)) item["tabPage"] = e.TabPage;
                if (desc.TryGetValue("selectedIndex", out object si)) item["selectedIndex"] = si;
                if (desc.TryGetValue("selectedText", out object st)) item["selectedText"] = st;
                if (desc.TryGetValue("checkedIndices", out object ci)) item["checkedIndices"] = ci;
                savedItems.Add(item);
            }

            var payload = new Dictionary<string, object>
            {
                ["schemaVersion"] = 1,
                ["name"] = presetName ?? safeName,
                ["part"] = part ?? "",
                ["description"] = description ?? "",
                ["savedAtUtc"] = DateTime.UtcNow.ToString("o"),
                ["plugin"] = new Dictionary<string, object>
                {
                    ["key"] = pluginKey,
                    ["adapterId"] = win.Adapter?.Id ?? "",
                    ["pluginId"] = win.Plugin?.Id ?? "",
                    ["menuText"] = win.Plugin?.CleanMenuText ?? "",
                    ["relativePath"] = win.Plugin?.RelativePath ?? "",
                    ["formType"] = win.TypeName,
                    ["windowTitle"] = win.Title
                },
                ["controlCount"] = savedItems.Count,
                ["controls"] = savedItems
            };

            string outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                Directory.CreateDirectory(outDir);

            File.WriteAllText(outPath, JsonCodec.Serialize(payload), new UTF8Encoding(false));

            return new Dictionary<string, object>
            {
                ["saved"] = true,
                ["name"] = payload["name"],
                ["part"] = payload["part"],
                ["pluginKey"] = pluginKey,
                ["path"] = outPath,
                ["controlCount"] = savedItems.Count
            };
        }

        public static Dictionary<string, object> LoadPreset(
            BridgeContext ctx,
            object windowKey,
            string presetName,
            string part,
            string explicitPath,
            bool ensureOpen,
            string[] onlyControls,
            string[] excludeControls,
            bool skipModelSpecific,
            int timeoutMs)
        {
            // 1. Locate preset JSON file
            string presetPath = ResolvePresetFilePath(windowKey, presetName, part, explicitPath);
            if (string.IsNullOrEmpty(presetPath) || !File.Exists(presetPath))
            {
                throw new BridgeException(
                    "PRESET_NOT_FOUND",
                    "Preset file not found for name='" + (presetName ?? "") + "', part='" + (part ?? "") + "', path='" + (explicitPath ?? "") + "'.");
            }

            var doc = JsonCodec.DeserializeObject(File.ReadAllText(presetPath, Encoding.UTF8));
            var docArgs = new JsonArgs(doc);
            var pluginMeta = docArgs.GetArgs("plugin");
            var controlsList = docArgs.GetArgsList("controls") ?? new List<JsonArgs>();

            // 2. Determine target window/plugin (auto-detect from preset metadata if windowKey omitted)
            object effectiveTarget = windowKey;
            if (effectiveTarget == null || string.IsNullOrWhiteSpace(effectiveTarget.ToString()))
            {
                if (pluginMeta != null)
                {
                    effectiveTarget =
                        NonEmpty(pluginMeta.GetString("adapterId")) ??
                        NonEmpty(pluginMeta.GetString("menuText")) ??
                        NonEmpty(pluginMeta.GetString("relativePath")) ??
                        NonEmpty(pluginMeta.GetString("formType")) ??
                        NonEmpty(pluginMeta.GetString("pluginId"));
                }
            }

            var win = EnsurePluginWindow(
                ctx,
                effectiveTarget,
                ensureOpen: ensureOpen,
                focus: false,
                timeoutMs: timeoutMs,
                includeBuiltin: false,
                out bool alreadyOpen,
                out _);

            return ctx.RunOnUi(() =>
            {
                var onlySet = onlyControls != null && onlyControls.Length > 0
                    ? new HashSet<string>(onlyControls, StringComparer.OrdinalIgnoreCase)
                    : null;
                var excludeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (excludeControls != null)
                {
                    for (int i = 0; i < excludeControls.Length; i++)
                        excludeSet.Add(excludeControls[i]);
                }
                if (skipModelSpecific && win.Adapter?.ModelSpecificControls != null)
                {
                    for (int i = 0; i < win.Adapter.ModelSpecificControls.Length; i++)
                        excludeSet.Add(win.Adapter.ModelSpecificControls[i]);
                }

                // Build O(1) lookup index once instead of walking the full control tree per preset item
                var allEntries = EnumerateControls(win.Form, interactiveOnly: false, includeHidden: true, includeMenus: false, includeStatus: false, maxDepth: 24, filter: null);
                var bySemantic = new Dictionary<string, ControlEntry>(StringComparer.OrdinalIgnoreCase);
                var byName = new Dictionary<string, ControlEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < allEntries.Count; i++)
                {
                    var e = allEntries[i];
                    if (!string.IsNullOrEmpty(e.SemanticPath) && !bySemantic.ContainsKey(e.SemanticPath))
                        bySemantic[e.SemanticPath] = e;
                    if (!string.IsNullOrEmpty(e.Name) && !byName.ContainsKey(e.Name))
                        byName[e.Name] = e;
                }

                // Dependency-safe ordering:
                // 0: tab -> 1: radio -> 2: checkbox -> 3: combobox/listbox -> 4: numeric/trackbar/text -> 5: checked_listbox/other
                var ordered = new List<JsonArgs>(controlsList);
                ordered.Sort((a, b) => GetLoadOrderPriority(a.GetString("kind")).CompareTo(GetLoadOrderPriority(b.GetString("kind"))));

                var applied = new List<string>();
                var skipped = new List<Dictionary<string, object>>();
                var mismatches = new List<Dictionary<string, object>>();
                var retryQueue = new List<JsonArgs>();

                Action<JsonArgs, bool> applyOne = (item, allowDefer) =>
                {
                    string sp = item.GetString("semanticPath") ?? item.GetString("name");
                    string name = item.GetString("name") ?? "";
                    if (string.IsNullOrEmpty(sp)) return;

                    if (onlySet != null && !onlySet.Contains(sp) && !onlySet.Contains(name))
                        return;
                    if (excludeSet.Contains(sp) || excludeSet.Contains(name))
                        return;

                    ControlEntry ce = null;
                    if (!bySemantic.TryGetValue(sp, out ce) && !string.IsNullOrEmpty(name))
                        byName.TryGetValue(name, out ce);

                    if (ce == null)
                    {
                        skipped.Add(new Dictionary<string, object> { ["control"] = sp, ["reason"] = "Control not found" });
                        return;
                    }

                    if (ce.Control != null && !ce.Control.Enabled)
                    {
                        if (allowDefer)
                        {
                            retryQueue.Add(item);
                            return;
                        }
                        skipped.Add(new Dictionary<string, object> { ["control"] = sp, ["reason"] = "Control disabled" });
                        return;
                    }

                    try
                    {
                        var valDict = new Dictionary<string, object>();
                        if (item.ContainsKey("value")) valDict["value"] = item.GetRaw("value");
                        if (item.ContainsKey("selectedText") && item.GetString("kind") == "combobox")
                            valDict["selectedText"] = item.GetString("selectedText");
                        else if (item.ContainsKey("selectedIndex") && item.GetString("kind") == "combobox")
                            valDict["selectedIndex"] = item.GetRaw("selectedIndex");
                        if (item.ContainsKey("checkedIndices"))
                            valDict["checkedIndices"] = item.GetRaw("checkedIndices");

                        // Fast path: do not switch tabs or pump DoEvents for every single control (prevents 160x TabPage repaint stalls)
                        var setRes = SetControlValue(ce, new JsonArgs(valDict), activateTab: false, clamp: true, forceDisabled: false, verify: true, pumpEvents: false);
                        applied.Add(sp);
                        if (setRes.TryGetValue("verified", out object verObj) && verObj is bool vb && !vb)
                        {
                            mismatches.Add(new Dictionary<string, object>
                            {
                                ["control"] = sp,
                                ["mismatch"] = setRes.TryGetValue("mismatch", out object m) ? m : "Verification mismatch",
                                ["after"] = setRes.TryGetValue("after", out object af) ? af : null
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        skipped.Add(new Dictionary<string, object> { ["control"] = sp, ["reason"] = ex.Message });
                    }
                };

                // Pass 1
                for (int i = 0; i < ordered.Count; i++)
                    applyOne(ordered[i], true);

                Application.DoEvents();

                // Pass 2 (for controls enabled after Pass 1 checkboxes/radios/nudSplitH)
                for (int i = 0; i < retryQueue.Count; i++)
                    applyOne(retryQueue[i], false);

                Application.DoEvents();

                return new Dictionary<string, object>
                {
                    ["loaded"] = true,
                    ["presetPath"] = presetPath,
                    ["name"] = docArgs.GetString("name", ""),
                    ["part"] = docArgs.GetString("part", ""),
                    ["alreadyOpen"] = alreadyOpen,
                    ["window"] = DescribeOpenWindow(win, includeStatus: true),
                    ["totalInPreset"] = controlsList.Count,
                    ["appliedCount"] = applied.Count,
                    ["skippedCount"] = skipped.Count,
                    ["mismatchCount"] = mismatches.Count,
                    ["verified"] = mismatches.Count == 0,
                    ["skipped"] = skipped,
                    ["mismatches"] = mismatches
                };
            }, 25000);
        }

        public static Dictionary<string, object> ListPresets(string pluginFilter, string partFilter)
        {
            string root = GetPresetRootDir();
            var items = new List<Dictionary<string, object>>();
            if (Directory.Exists(root))
            {
                var files = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        var doc = JsonCodec.DeserializeObject(File.ReadAllText(files[i], Encoding.UTF8));
                        var a = new JsonArgs(doc);
                        var pm = a.GetArgs("plugin");
                        string pKey = pm?.GetString("key") ?? Path.GetFileName(Path.GetDirectoryName(files[i]));
                        string adapterId = pm?.GetString("adapterId") ?? "";
                        string part = a.GetString("part", "");
                        string name = a.GetString("name", Path.GetFileNameWithoutExtension(files[i]));

                        if (!string.IsNullOrWhiteSpace(pluginFilter))
                        {
                            string pf = pluginFilter.Trim();
                            if (pKey.IndexOf(pf, StringComparison.OrdinalIgnoreCase) < 0 &&
                                adapterId.IndexOf(pf, StringComparison.OrdinalIgnoreCase) < 0 &&
                                (pm?.GetString("menuText") ?? "").IndexOf(pf, StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                        }
                        if (!string.IsNullOrWhiteSpace(partFilter))
                        {
                            string ptf = partFilter.Trim();
                            if (part.IndexOf(ptf, StringComparison.OrdinalIgnoreCase) < 0 &&
                                name.IndexOf(ptf, StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                        }

                        items.Add(new Dictionary<string, object>
                        {
                            ["name"] = name,
                            ["part"] = part,
                            ["description"] = a.GetString("description", ""),
                            ["pluginKey"] = pKey,
                            ["adapterId"] = adapterId,
                            ["controlCount"] = a.GetInt("controlCount", 0),
                            ["savedAtUtc"] = a.GetString("savedAtUtc", ""),
                            ["path"] = files[i]
                        });
                    }
                    catch { }
                }
            }
            return new Dictionary<string, object>
            {
                ["presetRoot"] = root,
                ["count"] = items.Count,
                ["presets"] = items
            };
        }

        private static string ResolvePresetFilePath(object windowKey, string presetName, string part, string explicitPath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
                return Path.GetFullPath(explicitPath);

            string root = GetPresetRootDir();
            if (!Directory.Exists(root)) return null;

            string pluginHint = windowKey != null ? windowKey.ToString().Trim() : "";
            string safeName = SanitizeFileToken(!string.IsNullOrWhiteSpace(presetName) ? presetName : part);

            // Direct lookup in plugin subfolder
            if (!string.IsNullOrWhiteSpace(pluginHint) && !string.IsNullOrWhiteSpace(safeName))
            {
                string direct = Path.Combine(root, SanitizeFileToken(pluginHint), safeName + ".json");
                if (File.Exists(direct)) return direct;
            }

            // Scan all presets for matching name/part (+ optional plugin hint)
            var files = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories);
            string fallback = null;
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    var doc = JsonCodec.DeserializeObject(File.ReadAllText(files[i], Encoding.UTF8));
                    var a = new JsonArgs(doc);
                    var pm = a.GetArgs("plugin");
                    string fName = a.GetString("name", Path.GetFileNameWithoutExtension(files[i]));
                    string fPart = a.GetString("part", "");
                    string pKey = pm?.GetString("key") ?? "";
                    string adId = pm?.GetString("adapterId") ?? "";

                    if (!string.IsNullOrWhiteSpace(pluginHint))
                    {
                        bool pMatch =
                            string.Equals(pKey, pluginHint, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(adId, pluginHint, StringComparison.OrdinalIgnoreCase) ||
                            pKey.IndexOf(pluginHint, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            (pm?.GetString("menuText") ?? "").IndexOf(pluginHint, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!pMatch) continue;
                    }

                    bool nameMatch = !string.IsNullOrWhiteSpace(presetName) &&
                        (string.Equals(fName, presetName, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(Path.GetFileNameWithoutExtension(files[i]), safeName, StringComparison.OrdinalIgnoreCase));
                    bool partMatch = !string.IsNullOrWhiteSpace(part) &&
                        string.Equals(fPart, part, StringComparison.OrdinalIgnoreCase);

                    if (nameMatch && (string.IsNullOrWhiteSpace(part) || partMatch))
                        return files[i];
                    if (string.IsNullOrWhiteSpace(presetName) && partMatch)
                        return files[i];
                    if (fallback == null && !string.IsNullOrWhiteSpace(part) &&
                        (fPart.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0 ||
                         fName.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0))
                        fallback = files[i];
                }
                catch { }
            }
            return fallback;
        }

        private static string ResolvePresetPluginKey(OpenPluginWindow win)
        {
            if (win.Adapter != null && !string.IsNullOrEmpty(win.Adapter.Id))
                return win.Adapter.Id;
            if (win.Plugin != null && !string.IsNullOrEmpty(win.Plugin.CleanMenuText))
                return win.Plugin.CleanMenuText;
            return win.Form.GetType().Name;
        }

        private static int GetLoadOrderPriority(string kind)
        {
            switch ((kind ?? "").ToLowerInvariant())
            {
                case "tab": return 0;
                case "radio": return 1;
                case "checkbox": return 2;
                case "combobox":
                case "listbox": return 3;
                case "numeric":
                case "trackbar":
                case "text": return 4;
                case "checked_listbox": return 5;
                default: return 6;
            }
        }

        // =====================================================================
        // Dedicated Surface Auto-Setting Plugin (PMDESurfaceEditor) Interface
        // =====================================================================

        public static Dictionary<string, object> ExecuteSurfaceControl(BridgeContext ctx, JsonArgs args)
        {
            bool ensureOpen = args.GetBool("ensureOpen", true);
            int timeoutMs = Math.Max(1000, args.GetInt("timeoutMs", 8000));

            // 1. Auto-detect installed surface_editor plugin & ensure window is open
            var win = EnsurePluginWindow(
                ctx,
                "surface_editor",
                ensureOpen: ensureOpen,
                focus: args.GetBool("focus", false),
                timeoutMs: timeoutMs,
                includeBuiltin: false,
                out bool alreadyOpen,
                out _);

            return ctx.RunOnUi(() =>
            {
                var form = win.Form;
                var executedSteps = new List<string>();
                var expectations = new Dictionary<string, object>();

                // Helper to set a named control cleanly
                Action<string, object, string> setNamed = (ctrlName, val, label) =>
                {
                    var ce = ResolveControl(form, ctrlName, includeHidden: true);
                    var valDict = new Dictionary<string, object> { ["value"] = val };
                    SetControlValue(ce, new JsonArgs(valDict), activateTab: true, clamp: false, forceDisabled: false, verify: true);
                    executedSteps.Add(label);
                };

                // Step A: Switch PMX / PMD mode
                string mode = args.GetString("mode");
                if (!string.IsNullOrWhiteSpace(mode))
                {
                    string m = mode.Trim().ToLowerInvariant();
                    if (m == "pmx")
                    {
                        setNamed("radioPMXModel", true, "mode=pmx (radioPMXModel)");
                        expectations["mode"] = "pmx";
                    }
                    else if (m == "pmd")
                    {
                        setNamed("radioPMDModel", true, "mode=pmd (radioPMDModel)");
                        expectations["mode"] = "pmd";
                    }
                    else
                    {
                        throw new BridgeException("INVALID_PARAMS", "Parameter 'mode' must be 'pmx' or 'pmd'.");
                    }
                }

                string retryMode = args.GetString("retryMode");
                if (!string.IsNullOrWhiteSpace(retryMode))
                {
                    string rm = retryMode.Trim().ToLowerInvariant();
                    if (rm == "pmx") { setNamed("radioRPmx", true, "retryMode=pmx (radioRPmx)"); expectations["retryMode"] = "pmx"; }
                    else if (rm == "pmd") { setNamed("radioRPmd", true, "retryMode=pmd (radioRPmd)"); expectations["retryMode"] = "pmd"; }
                    else throw new BridgeException("INVALID_PARAMS", "Parameter 'retryMode' must be 'pmx' or 'pmd'.");
                }

                // Step B & C: Get model and read selected vertices from PmxView
                // Note: In PMDESurfaceEditor, btnGetModel reads BOTH the model AND the current PmxView
                // selected vertices (updating tslblNumVertices & tslblNumSelVertices), but it also
                // resets splitH/splitC/surfaceType/curve settings to defaults. When the window was
                // already open and preserveSettings=true (default), snapshot & restore those settings.
                bool preserveSettings = args.GetBool("preserveSettings", true);
                bool wantGetModel = args.GetBool("getModel", false);
                object rawReadSel = args.GetRaw("readSelection");
                bool wantReadSel = false;
                string selSource = "get_view";
                if (rawReadSel != null)
                {
                    if (rawReadSel is bool bSel) wantReadSel = bSel;
                    else
                    {
                        string s = rawReadSel.ToString().Trim().ToLowerInvariant();
                        if (s == "true" || s == "view" || s == "get_view" || s == "get") { wantReadSel = true; selSource = "get_view"; }
                        else if (s == "show" || s == "show_view") { wantReadSel = true; selSource = "show_view"; }
                        else if (s == "false" || s == "none") { wantReadSel = false; }
                        else throw new BridgeException("INVALID_PARAMS", "Parameter 'readSelection' must be boolean, 'get_view', or 'show_view'.");
                    }
                }

                string surfaceAction = (args.GetString("action", "none") ?? "none").Trim().ToLowerInvariant();
                if (surfaceAction == "read_selection")
                {
                    wantReadSel = true;
                    surfaceAction = "none"; // handled unified below with btnSelVertices -> btnGetModel fallback
                }

                Dictionary<string, object> preservedSnapshot = null;
                bool willClickGetModel = wantGetModel || (wantReadSel && selSource == "get_view");
                if (alreadyOpen && preserveSettings && willClickGetModel)
                {
                    preservedSnapshot = CaptureSurfaceSettingsSnapshot(form);
                }

                bool clickedGetModel = false;
                if (wantGetModel)
                {
                    var btnGm = ResolveControl(form, "btnGetModel", includeHidden: true);
                    if (btnGm.Control != null && btnGm.Control.Enabled)
                    {
                        ClickControl(ctx, form, btnGm, activateTab: true, isAsync: false, readBackControls: null, invalidateModel: false, timeoutMs: timeoutMs);
                        executedSteps.Add("click btnGetModel (reads active model & current selection)");
                        clickedGetModel = true;
                    }
                    else
                    {
                        throw new BridgeException("CONTROL_DISABLED", "Button 'btnGetModel' is currently disabled.");
                    }
                }

                if (wantReadSel)
                {
                    var btnSel = ResolveControl(form, "btnSelVertices", includeHidden: true);
                    if (btnSel.Control != null && btnSel.Control.Enabled)
                    {
                        string radioName = selSource == "show_view" ? "radioSVShowView" : "radioSVGetView";
                        setNamed(radioName, true, "selectionMode=" + selSource + " (" + radioName + ")");
                        ClickControl(ctx, form, btnSel, activateTab: true, isAsync: false, readBackControls: null, invalidateModel: false, timeoutMs: timeoutMs);
                        executedSteps.Add("click btnSelVertices");
                    }
                    else if (!clickedGetModel)
                    {
                        var btnGm = ResolveControl(form, "btnGetModel", includeHidden: true);
                        if (btnGm.Control != null && btnGm.Control.Enabled)
                        {
                            ClickControl(ctx, form, btnGm, activateTab: true, isAsync: false, readBackControls: null, invalidateModel: false, timeoutMs: timeoutMs);
                            executedSteps.Add("click btnGetModel (btnSelVertices disabled; fallback reads active model & current selection)");
                            clickedGetModel = true;
                        }
                        else
                        {
                            throw new BridgeException(
                                "CONTROL_DISABLED",
                                "Both 'btnGetModel' and 'btnSelVertices' are disabled in the current editor state.");
                        }
                    }
                }

                // Restore previously configured Surface Editor settings if btnGetModel reset them
                if (clickedGetModel && preservedSnapshot != null)
                {
                    RestoreSurfaceSettingsSnapshot(form, preservedSnapshot);
                    executedSteps.Add("restore preserved surface settings (splitH/splitC/surfaceType/curves/prefix)");
                }

                // Step D: Set divisions (splitH / splitC)
                int? splitH = args.GetNullableInt("splitH") ?? args.GetNullableInt("verticalDivisions");
                int? splitC = args.GetNullableInt("splitC") ?? args.GetNullableInt("horizontalDivisions");
                if (splitH.HasValue)
                {
                    setNamed("nudSplitH", splitH.Value, "splitH=" + splitH.Value + " (nudSplitH)");
                    expectations["splitH"] = splitH.Value;
                }
                if (splitC.HasValue)
                {
                    setNamed("nudSplitC", splitC.Value, "splitC=" + splitC.Value + " (nudSplitC)");
                    expectations["splitC"] = splitC.Value;
                }

                // Step E: Surface open/close, curves, joint bone/body, prefixes, side joints
                string surfType = args.GetString("surfaceType");
                if (!string.IsNullOrWhiteSpace(surfType))
                {
                    string st = surfType.Trim().ToLowerInvariant();
                    if (st == "open") { setNamed("radioSurfaceOpen", true, "surfaceType=open"); expectations["surfaceType"] = "open"; }
                    else if (st == "close" || st == "closed") { setNamed("radioSurfaceClose", true, "surfaceType=close"); expectations["surfaceType"] = "close"; }
                    else throw new BridgeException("INVALID_PARAMS", "Parameter 'surfaceType' must be 'open' or 'close'.");
                }

                if (args.Has("curveHeight"))
                {
                    setNamed("cbCurveHeight", args.GetRaw("curveHeight"), "cbCurveHeight");
                }
                if (args.Has("curveCircle"))
                {
                    setNamed("cbCurveCircle", args.GetRaw("curveCircle"), "cbCurveCircle");
                }
                if (args.Has("jointBone"))
                {
                    setNamed("comboBoxJBone", args.GetRaw("jointBone"), "comboBoxJBone");
                }
                if (args.Has("jointBody"))
                {
                    setNamed("comboBoxJBody", args.GetRaw("jointBody"), "comboBoxJBody");
                }
                if (args.Has("jointedWeight"))
                {
                    bool jw = args.GetBool("jointedWeight");
                    setNamed("checkJointedWeight", jw, "checkJointedWeight=" + jw);
                    expectations["jointedWeight"] = jw;
                }

                var prefix = args.GetArgs("prefix");
                if (prefix != null)
                {
                    if (prefix.ContainsKey("bone")) setNamed("textBoxHBone", prefix.GetString("bone", ""), "textBoxHBone");
                    if (prefix.ContainsKey("body")) setNamed("textBoxHBody", prefix.GetString("body", ""), "textBoxHBody");
                    if (prefix.ContainsKey("joint")) setNamed("textBoxHJoint", prefix.GetString("joint", ""), "textBoxHJoint");
                    if (prefix.ContainsKey("sideJoint")) setNamed("textBoxHSideJoint", prefix.GetString("sideJoint", ""), "textBoxHSideJoint");
                }

                if (args.Has("enableSideJoints"))
                {
                    setNamed("listEnableSideJoint", args.GetRaw("enableSideJoints"), "listEnableSideJoint");
                }

                // Step F: Optional extra controls (e.g. boneControl/*, bodyControl/*, jointControl/*, sideJointControl/*)
                var extraControls = args.GetDict("controls");
                if (extraControls != null)
                {
                    foreach (var kv in extraControls)
                    {
                        var ce = ResolveControl(form, kv.Key, includeHidden: true);
                        var vd = kv.Value is IDictionary<string, object> subDict
                            ? new Dictionary<string, object>(subDict)
                            : new Dictionary<string, object> { ["value"] = kv.Value };
                        SetControlValue(ce, new JsonArgs(vd), activateTab: true, clamp: false, forceDisabled: false, verify: true);
                        executedSteps.Add("set " + kv.Key);
                    }
                }

                // Step G: Optional tab switch
                if (args.Has("tab"))
                {
                    setNamed("tabControl1", args.GetRaw("tab"), "tabControl1");
                }

                // Step H: Optional action button / menu item
                bool asyncAction = args.GetBool("asyncAction", false);
                Dictionary<string, object> actionResult = null;
                if (surfaceAction != "none" && !string.IsNullOrEmpty(surfaceAction))
                {
                    string actionTarget = MapSurfaceAction(surfaceAction);
                    var ce = ResolveControl(form, actionTarget, includeHidden: true);
                    actionResult = ClickControl(ctx, form, ce, activateTab: true, isAsync: asyncAction, readBackControls: null, invalidateModel: true, timeoutMs: timeoutMs);
                    executedSteps.Add("action:" + surfaceAction + " (" + actionTarget + ")");
                }

                // Step I: Mandatory read-back verification of full Surface Editor state
                var readBack = ReadSurfaceEditorState(form);
                var mismatches = new List<Dictionary<string, object>>();
                foreach (var kv in expectations)
                {
                    if (!readBack.TryGetValue(kv.Key, out object actual) || !ValuesEqual(kv.Value, actual))
                    {
                        mismatches.Add(new Dictionary<string, object>
                        {
                            ["field"] = kv.Key,
                            ["expected"] = kv.Value,
                            ["actual"] = actual
                        });
                    }
                }

                bool closed = false;
                if (args.GetBool("closeAfter", false) && !form.IsDisposed)
                {
                    form.Close();
                    closed = true;
                    executedSteps.Add("close window");
                }

                var result = new Dictionary<string, object>
                {
                    ["adapterId"] = "surface_editor",
                    ["alreadyOpen"] = alreadyOpen,
                    ["windowClosed"] = closed,
                    ["executedSteps"] = executedSteps,
                    ["state"] = readBack,
                    ["verified"] = mismatches.Count == 0,
                    ["mismatches"] = mismatches
                };
                if (actionResult != null)
                    result["actionResult"] = actionResult;
                return result;
            }, Math.Max(timeoutMs, 15000));
        }

        private static Dictionary<string, object> CaptureSurfaceSettingsSnapshot(Form form)
        {
            var snap = new Dictionary<string, object>();
            if (form == null || form.IsDisposed) return snap;

            snap["mode"] = ReadBoolCtrl(form, "radioPMXModel") ? "pmx" : (ReadBoolCtrl(form, "radioPMDModel") ? "pmd" : null);
            if (FindControlByName(form, "nudSplitH") is NumericUpDown nudH) snap["splitH"] = nudH.Value;
            if (FindControlByName(form, "nudSplitC") is NumericUpDown nudC) snap["splitC"] = nudC.Value;
            snap["surfaceType"] = ReadBoolCtrl(form, "radioSurfaceOpen") ? "open" : (ReadBoolCtrl(form, "radioSurfaceClose") ? "close" : null);
            if (FindControlByName(form, "cbCurveHeight") is ComboBox cbH) snap["curveHeightIndex"] = cbH.SelectedIndex;
            if (FindControlByName(form, "cbCurveCircle") is ComboBox cbC) snap["curveCircleIndex"] = cbC.SelectedIndex;
            snap["jointedWeight"] = ReadBoolCtrl(form, "checkJointedWeight");
            snap["textBoxHBone"] = ReadTextCtrl(form, "textBoxHBone");
            snap["textBoxHBody"] = ReadTextCtrl(form, "textBoxHBody");
            snap["textBoxHJoint"] = ReadTextCtrl(form, "textBoxHJoint");
            snap["textBoxHSideJoint"] = ReadTextCtrl(form, "textBoxHSideJoint");

            if (FindControlByName(form, "listEnableSideJoint") is CheckedListBox clb)
            {
                var rows = new List<int>();
                for (int i = 0; i < clb.CheckedIndices.Count; i++)
                    rows.Add(clb.CheckedIndices[i]);
                snap["sideJointRows"] = rows;
            }
            if (FindControlByName(form, "tabControl1") is TabControl tc)
                snap["activeTabIndex"] = tc.SelectedIndex;

            return snap;
        }

        private static void RestoreSurfaceSettingsSnapshot(Form form, Dictionary<string, object> snap)
        {
            if (form == null || form.IsDisposed || snap == null) return;

            if (snap.TryGetValue("mode", out object modeObj) && modeObj is string modeStr)
            {
                if (modeStr == "pmx" && FindControlByName(form, "radioPMXModel") is RadioButton rbPmx && rbPmx.Enabled && !rbPmx.Checked)
                    rbPmx.Checked = true;
                else if (modeStr == "pmd" && FindControlByName(form, "radioPMDModel") is RadioButton rbPmd && rbPmd.Enabled && !rbPmd.Checked)
                    rbPmd.Checked = true;
            }

            if (snap.TryGetValue("surfaceType", out object stObj) && stObj is string stStr)
            {
                if (stStr == "open" && FindControlByName(form, "radioSurfaceOpen") is RadioButton rbOpen && rbOpen.Enabled && !rbOpen.Checked)
                    rbOpen.Checked = true;
                else if (stStr == "close" && FindControlByName(form, "radioSurfaceClose") is RadioButton rbClose && rbClose.Enabled && !rbClose.Checked)
                    rbClose.Checked = true;
            }

            if (snap.TryGetValue("splitH", out object shObj) && shObj is decimal shDec && FindControlByName(form, "nudSplitH") is NumericUpDown nudH && nudH.Enabled)
            {
                decimal clamped = Math.Max(nudH.Minimum, Math.Min(nudH.Maximum, shDec));
                if (nudH.Value != clamped) nudH.Value = clamped;
            }
            if (snap.TryGetValue("splitC", out object scObj) && scObj is decimal scDec && FindControlByName(form, "nudSplitC") is NumericUpDown nudC && nudC.Enabled)
            {
                decimal clamped = Math.Max(nudC.Minimum, Math.Min(nudC.Maximum, scDec));
                if (nudC.Value != clamped) nudC.Value = clamped;
            }

            if (snap.TryGetValue("curveHeightIndex", out object chiObj) && chiObj is int chi && FindControlByName(form, "cbCurveHeight") is ComboBox cbH && cbH.Enabled && chi >= 0 && chi < cbH.Items.Count)
            {
                if (cbH.SelectedIndex != chi) cbH.SelectedIndex = chi;
            }
            if (snap.TryGetValue("curveCircleIndex", out object cciObj) && cciObj is int cci && FindControlByName(form, "cbCurveCircle") is ComboBox cbC && cbC.Enabled && cci >= 0 && cci < cbC.Items.Count)
            {
                if (cbC.SelectedIndex != cci) cbC.SelectedIndex = cci;
            }
            if (snap.TryGetValue("jointedWeight", out object jwObj) && jwObj is bool jw && FindControlByName(form, "checkJointedWeight") is CheckBox cbJw && cbJw.Enabled)
            {
                if (cbJw.Checked != jw) cbJw.Checked = jw;
            }

            string[] txtNames = { "textBoxHBone", "textBoxHBody", "textBoxHJoint", "textBoxHSideJoint" };
            for (int i = 0; i < txtNames.Length; i++)
            {
                if (snap.TryGetValue(txtNames[i], out object tv) && tv is string ts && FindControlByName(form, txtNames[i]) is TextBox tb && tb.Enabled && !tb.ReadOnly)
                {
                    if (!string.Equals(tb.Text, ts, StringComparison.Ordinal)) tb.Text = ts;
                }
            }

            if (snap.TryGetValue("sideJointRows", out object sjObj) && sjObj is List<int> sjRows && FindControlByName(form, "listEnableSideJoint") is CheckedListBox clb && clb.Enabled)
            {
                var set = new HashSet<int>(sjRows);
                for (int i = 0; i < clb.Items.Count; i++)
                {
                    bool want = set.Contains(i);
                    if (clb.GetItemChecked(i) != want) clb.SetItemChecked(i, want);
                }
            }

            if (snap.TryGetValue("activeTabIndex", out object tabObj) && tabObj is int tabIdx && FindControlByName(form, "tabControl1") is TabControl tc && tabIdx >= 0 && tabIdx < tc.TabPages.Count)
            {
                if (tc.SelectedIndex != tabIdx) tc.SelectedIndex = tabIdx;
            }

            Application.DoEvents();
        }

        private static string MapSurfaceAction(string action)
        {
            switch (action)
            {
                case "get_model": return "btnGetModel";
                case "read_selection": return "btnSelVertices";
                case "init": return "btnInit";
                case "anchor": return "btnAnchor";
                case "parameter": return "btnParameter";
                case "retry_begin": return "btnRetryBegin";
                case "retry_end": return "btnRetryEnd";
                case "retry_index_model": return "btnRetryIndexModel";
                case "anchor_init_circle": return "menu:mitemAnchorInitCircle";
                case "anchor_init_plate": return "menu:mitemAnchorInitPlate";
                case "anchor_realign": return "menu:mitemAnchorRealign";
                case "anchor_mirror_l2r": return "menu:mitemAnchorMirrorL2R";
                case "anchor_mirror_r2l": return "menu:mitemAnchorMirrorR2L";
                case "anchor_mirror_f2b": return "menu:mitemAnchorMirrorF2B";
                case "anchor_mirror_b2f": return "menu:mitemAnchorMirrorB2F";
                case "clear_all": return "menu:mitemEditClearAll";
                default:
                    throw new BridgeException(
                        "INVALID_PARAMS",
                        "Unknown surface_control action '" + action + "'. Expected none, get_model, read_selection, init, anchor, parameter, retry_begin, retry_end, anchor_init_circle, anchor_init_plate, anchor_realign, or clear_all.");
            }
        }

        public static Dictionary<string, object> ReadSurfaceEditorState(Form form)
        {
            var state = new Dictionary<string, object>();
            if (form == null || form.IsDisposed) return state;

            bool pmxChecked = ReadBoolCtrl(form, "radioPMXModel");
            bool pmdChecked = ReadBoolCtrl(form, "radioPMDModel");
            state["mode"] = pmxChecked ? "pmx" : (pmdChecked ? "pmd" : "unknown");
            state["radioPMXModel"] = pmxChecked;
            state["radioPMDModel"] = pmdChecked;

            bool rPmx = ReadBoolCtrl(form, "radioRPmx");
            bool rPmd = ReadBoolCtrl(form, "radioRPmd");
            state["retryMode"] = rPmx ? "pmx" : (rPmd ? "pmd" : "unknown");

            var nudH = FindControlByName(form, "nudSplitH") as NumericUpDown;
            var nudC = FindControlByName(form, "nudSplitC") as NumericUpDown;
            if (nudH != null)
            {
                state["splitH"] = (int)nudH.Value;
                state["splitHRange"] = new[] { (int)nudH.Minimum, (int)nudH.Maximum };
            }
            if (nudC != null)
            {
                state["splitC"] = (int)nudC.Value;
                state["splitCRange"] = new[] { (int)nudC.Minimum, (int)nudC.Maximum };
            }

            bool openSurf = ReadBoolCtrl(form, "radioSurfaceOpen");
            bool closeSurf = ReadBoolCtrl(form, "radioSurfaceClose");
            state["surfaceType"] = closeSurf ? "close" : (openSurf ? "open" : "unknown");

            state["curveHeight"] = ReadComboSummary(form, "cbCurveHeight");
            state["curveCircle"] = ReadComboSummary(form, "cbCurveCircle");
            state["jointBone"] = ReadComboSummary(form, "comboBoxJBone");
            state["jointBody"] = ReadComboSummary(form, "comboBoxJBody");
            state["jointedWeight"] = ReadBoolCtrl(form, "checkJointedWeight");

            state["prefix"] = new Dictionary<string, object>
            {
                ["bone"] = ReadTextCtrl(form, "textBoxHBone"),
                ["body"] = ReadTextCtrl(form, "textBoxHBody"),
                ["joint"] = ReadTextCtrl(form, "textBoxHJoint"),
                ["sideJoint"] = ReadTextCtrl(form, "textBoxHSideJoint")
            };

            if (FindControlByName(form, "listEnableSideJoint") is CheckedListBox clb)
            {
                var checkedRows = new List<int>();
                for (int i = 0; i < clb.CheckedIndices.Count; i++)
                    checkedRows.Add(clb.CheckedIndices[i]);
                state["sideJointRowsTotal"] = clb.Items.Count;
                state["sideJointEnabledRows"] = checkedRows;
            }

            if (FindControlByName(form, "tabControl1") is TabControl tc)
            {
                state["activeTabIndex"] = tc.SelectedIndex;
                state["activeTab"] = tc.SelectedTab != null ? MetaFileModelHandlers.CleanMenuText(tc.SelectedTab.Text) : "";
            }

            // Read SelectedVertices directly from MainForm property + status strip
            int? selectedCountProp = null;
            try
            {
                var selObj = TryGetProp(form, "SelectedVertices");
                if (selObj is int[] arr)
                    selectedCountProp = arr.Length;
            }
            catch { }

            var statusBar = ReadStatusStrip(form);
            state["selectedVertexCount"] = selectedCountProp;
            state["statusBar"] = statusBar;
            if (statusBar.TryGetValue("tslblNumVertices", out string totalV))
                state["statusVerticesText"] = totalV;
            if (statusBar.TryGetValue("tslblNumSelVertices", out string selV))
                state["statusSelectedVerticesText"] = selV;
            if (statusBar.TryGetValue("tslbFileName", out string fn))
                state["statusFileNameText"] = fn;

            state["buttonStates"] = new Dictionary<string, object>
            {
                ["btnGetModel"] = ReadEnabledCtrl(form, "btnGetModel"),
                ["btnSelVertices"] = ReadEnabledCtrl(form, "btnSelVertices"),
                ["btnInit"] = ReadEnabledCtrl(form, "btnInit"),
                ["btnAnchor"] = ReadEnabledCtrl(form, "btnAnchor"),
                ["btnParameter"] = ReadEnabledCtrl(form, "btnParameter"),
                ["btnRetryBegin"] = ReadEnabledCtrl(form, "btnRetryBegin"),
                ["btnRetryEnd"] = ReadEnabledCtrl(form, "btnRetryEnd")
            };

            return state;
        }

        // =====================================================================
        // Multi-Step UI Interaction Pipeline (plugin.ui_interact)
        // =====================================================================

        public static Dictionary<string, object> ExecuteInteract(BridgeContext ctx, JsonArgs args)
        {
            object windowKey = args.GetRaw("window") ?? args.GetRaw("target");
            bool ensureOpen = args.GetBool("ensureOpen", true);
            bool focus = args.GetBool("focus", false);
            bool stopOnError = args.GetBool("stopOnError", true);
            int timeoutMs = Math.Max(1000, args.GetInt("timeoutMs", 15000));
            var steps = args.GetArgsList("steps");
            if (steps == null || steps.Count == 0)
                throw new BridgeException("INVALID_PARAMS", "plugin.ui_interact requires a non-empty 'steps' array.");

            var win = EnsurePluginWindow(
                ctx,
                windowKey,
                ensureOpen: ensureOpen,
                focus: focus,
                timeoutMs: timeoutMs,
                includeBuiltin: args.GetBool("includeBuiltin", false),
                out bool alreadyOpen,
                out _);

            var stepResults = new List<Dictionary<string, object>>(steps.Count);
            bool allOk = true;
            int completed = 0;

            for (int i = 0; i < steps.Count; i++)
            {
                var st = steps[i];
                string act = (st.GetString("action") ?? st.GetString("op") ?? "").Trim().ToLowerInvariant();
                if (act == "wait")
                {
                    int ms = Math.Max(10, Math.Min(10000, st.GetInt("ms", 100)));
                    Thread.Sleep(ms);
                    completed++;
                    stepResults.Add(new Dictionary<string, object> { ["index"] = i, ["action"] = "wait", ["ok"] = true, ["ms"] = ms });
                    continue;
                }

                try
                {
                    object stepData = ctx.RunOnUi(() =>
                    {
                        if (win.Form == null || win.Form.IsDisposed)
                            throw new BridgeException("WINDOW_CLOSED", "Plugin window was closed before step " + i + ".");

                        switch (act)
                        {
                            case "set":
                            case "set_value":
                            {
                                var ce = ResolveControl(win.Form, st.GetRaw("control"), includeHidden: true);
                                return (object)SetControlValue(ce, st, st.GetBool("activateTab", true), st.GetBool("clamp", false), st.GetBool("forceDisabled", false), st.GetBool("verify", true));
                            }
                            case "get":
                            case "get_value":
                            {
                                var ce = ResolveControl(win.Form, st.GetRaw("control"), includeHidden: true);
                                return DescribeControl(ce, compact: false);
                            }
                            case "click":
                            {
                                var ce = ResolveControl(win.Form, st.GetRaw("control"), includeHidden: true);
                                return ClickControl(ctx, win.Form, ce, st.GetBool("activateTab", true), st.GetBool("async", false), st.GetStringArray("readBack"), st.GetBool("invalidateModel", true), timeoutMs);
                            }
                            case "select_tab":
                            {
                                var ctrlKey = st.GetRaw("control") ?? (object)new Dictionary<string, object> { ["type"] = "tab", ["index"] = 0 };
                                var ce = ResolveControl(win.Form, ctrlKey, includeHidden: true);
                                return SetControlValue(ce, st, activateTab: true, clamp: false, forceDisabled: false, verify: true);
                            }
                            case "assert":
                            {
                                var ce = ResolveControl(win.Form, st.GetRaw("control"), includeHidden: true);
                                var desc = DescribeControl(ce, compact: true);
                                object actual = desc.TryGetValue("value", out object av) ? av : null;
                                if (st.ContainsKey("equals"))
                                {
                                    object expected = st.GetRaw("equals");
                                    if (!ValuesEqual(expected, actual))
                                        throw new BridgeException("ASSERTION_FAILED", "Control '" + ce.SemanticPath + "' expected '" + expected + "', got '" + actual + "'.", desc);
                                }
                                if (st.Has("enabled"))
                                {
                                    bool wantEnabled = st.GetBool("enabled");
                                    bool isEnabled = desc.TryGetValue("enabled", out object eo) && eo is bool eb && eb;
                                    if (isEnabled != wantEnabled)
                                        throw new BridgeException("ASSERTION_FAILED", "Control '" + ce.SemanticPath + "' expected enabled=" + wantEnabled + ", got " + isEnabled + ".", desc);
                                }
                                return new Dictionary<string, object> { ["asserted"] = true, ["control"] = desc };
                            }
                            case "preset_save":
                            {
                                return SavePreset(
                                    win,
                                    st.GetString("name"),
                                    st.GetString("part"),
                                    st.GetString("description", ""),
                                    st.GetString("path"),
                                    st.GetStringArray("includeControls"),
                                    st.GetStringArray("excludeControls"),
                                    st.GetBool("skipModelSpecific", false));
                            }
                            case "preset_load":
                            {
                                return LoadPreset(
                                    ctx,
                                    win.Adapter?.Id ?? win.Plugin?.Id ?? win.HandleHex,
                                    st.GetString("name"),
                                    st.GetString("part"),
                                    st.GetString("path"),
                                    ensureOpen: false,
                                    onlyControls: st.GetStringArray("onlyControls"),
                                    excludeControls: st.GetStringArray("excludeControls"),
                                    skipModelSpecific: st.GetBool("skipModelSpecific", true),
                                    timeoutMs: timeoutMs);
                            }
                            case "close":
                            {
                                win.Form.Close();
                                return new Dictionary<string, object> { ["closed"] = true };
                            }
                            default:
                                throw new BridgeException("INVALID_PARAMS", "Unknown interact step action '" + act + "'. Expected set, get, click, select_tab, assert, preset_save, preset_load, wait, or close.");
                        }
                    }, timeoutMs);

                    completed++;
                    stepResults.Add(new Dictionary<string, object>
                    {
                        ["index"] = i,
                        ["action"] = act,
                        ["ok"] = true,
                        ["data"] = stepData
                    });
                }
                catch (Exception ex)
                {
                    bool stepContinue = st.GetBool("continueOnError", false);
                    stepResults.Add(new Dictionary<string, object>
                    {
                        ["index"] = i,
                        ["action"] = act,
                        ["ok"] = false,
                        ["continuedOnError"] = stepContinue,
                        ["error"] = ex.Message
                    });
                    if (!stepContinue)
                    {
                        allOk = false;
                        if (stopOnError) break;
                    }
                }
            }

            // Read back requested controls + status bar + optional screenshot
            string[] readBackControls = args.GetStringArray("readBack");
            bool captureAfter = args.GetBool("captureAfter", false);

            return ctx.RunOnUi(() =>
            {
                bool stillOpen = win.Form != null && !win.Form.IsDisposed && win.Form.Visible;
                var result = new Dictionary<string, object>
                {
                    ["ok"] = allOk,
                    ["alreadyOpen"] = alreadyOpen,
                    ["windowStillOpen"] = stillOpen,
                    ["completedCount"] = completed,
                    ["totalCount"] = steps.Count,
                    ["steps"] = stepResults
                };

                if (stillOpen)
                {
                    result["window"] = DescribeOpenWindow(win, includeStatus: true);
                    if (readBackControls != null && readBackControls.Length > 0)
                    {
                        var rb = new Dictionary<string, object>();
                        for (int i = 0; i < readBackControls.Length; i++)
                        {
                            try
                            {
                                var ce = ResolveControl(win.Form, readBackControls[i], includeHidden: true);
                                rb[readBackControls[i]] = DescribeControl(ce, compact: true);
                            }
                            catch (Exception ex)
                            {
                                rb[readBackControls[i]] = new Dictionary<string, object> { ["error"] = ex.Message };
                            }
                        }
                        result["readBack"] = rb;
                    }

                    if (captureAfter)
                    {
                        using (var bmp = ctx.Reflection.CaptureWindowBitmap(win.Form))
                        {
                            if (bmp != null)
                            {
                                using (var ms = new MemoryStream())
                                {
                                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                    result["mimeType"] = "image/png";
                                    result["width"] = bmp.Width;
                                    result["height"] = bmp.Height;
                                    result["base64"] = Convert.ToBase64String(ms.ToArray());
                                }
                            }
                        }
                    }
                }
                return result;
            }, 15000);
        }

        // =====================================================================
        // Native Win32 Dialog / MessageBox (#32770) Inspection & Dismissal
        // Runs on HTTP worker thread (does NOT block on UI thread when a modal
        // MessageBox is halting PmxEditor's UI message pump!)
        // =====================================================================

        private const uint BM_CLICK = 0x00F5;
        private const uint WM_CLOSE = 0x0010;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetDlgCtrlID(IntPtr hWndCtl);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private sealed class NativeDialogInfo
        {
            public IntPtr Handle;
            public string Title;
            public string Text;
            public List<NativeButtonInfo> Buttons = new List<NativeButtonInfo>();
        }

        private sealed class NativeButtonInfo
        {
            public IntPtr Handle;
            public int ControlId;
            public string Text;
            public string CleanText;
        }

        public static Dictionary<string, object> HandleNativeDialog(JsonArgs args)
        {
            string titleFilter = args.GetString("title");
            string clickTarget = args.GetString("click");
            bool closeDialog = args.GetBool("close", false);
            int waitMs = Math.Max(0, Math.Min(10000, args.GetInt("waitMs", 0)));

            List<NativeDialogInfo> dialogs = EnumerateProcessDialogs(titleFilter);
            if (dialogs.Count == 0 && waitMs > 0)
            {
                int deadline = Environment.TickCount + waitMs;
                while (Environment.TickCount < deadline)
                {
                    Thread.Sleep(50);
                    dialogs = EnumerateProcessDialogs(titleFilter);
                    if (dialogs.Count > 0) break;
                }
            }

            var dialogDicts = new List<Dictionary<string, object>>(dialogs.Count);
            for (int i = 0; i < dialogs.Count; i++)
                dialogDicts.Add(DescribeNativeDialog(dialogs[i]));

            var result = new Dictionary<string, object>
            {
                ["count"] = dialogDicts.Count,
                ["dialogs"] = dialogDicts
            };

            if (string.IsNullOrWhiteSpace(clickTarget) && !closeDialog)
                return result;

            if (dialogs.Count == 0)
            {
                result["dismissed"] = false;
                result["message"] = "No matching native dialog (#32770) is currently open.";
                return result;
            }

            var targetDlg = dialogs[0];
            if (closeDialog && string.IsNullOrWhiteSpace(clickTarget))
            {
                bool posted = PostMessage(targetDlg.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                Thread.Sleep(80);
                result["dismissed"] = posted;
                result["closedHandle"] = "0x" + targetDlg.Handle.ToInt64().ToString("X");
                result["dialog"] = DescribeNativeDialog(targetDlg);
                return result;
            }

            NativeButtonInfo chosen = MatchNativeButton(targetDlg.Buttons, clickTarget);
            if (chosen == null)
            {
                var avail = new List<string>(targetDlg.Buttons.Count);
                for (int i = 0; i < targetDlg.Buttons.Count; i++)
                    avail.Add(targetDlg.Buttons[i].CleanText + " (id=" + targetDlg.Buttons[i].ControlId + ")");
                throw new BridgeException(
                    "BUTTON_NOT_FOUND",
                    "Button '" + clickTarget + "' not found in native dialog '" + targetDlg.Title + "'.",
                    new Dictionary<string, object> { ["availableButtons"] = avail, ["dialog"] = DescribeNativeDialog(targetDlg) });
            }

            bool clicked = PostMessage(chosen.Handle, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(80);
            result["dismissed"] = clicked;
            result["clickedButton"] = chosen.CleanText;
            result["clickedControlId"] = chosen.ControlId;
            result["dialog"] = DescribeNativeDialog(targetDlg);
            return result;
        }

        private static List<NativeDialogInfo> EnumerateProcessDialogs(string titleFilter)
        {
            uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            var dialogs = new List<NativeDialogInfo>();

            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid != myPid) return true;

                string cls = ReadWin32Class(hWnd);
                if (!string.Equals(cls, "#32770", StringComparison.Ordinal))
                    return true;

                string title = ReadWin32Text(hWnd);
                if (!string.IsNullOrWhiteSpace(titleFilter) &&
                    title.IndexOf(titleFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                    return true;

                var info = new NativeDialogInfo { Handle = hWnd, Title = title };
                var textParts = new List<string>();

                EnumChildWindows(hWnd, (child, cp) =>
                {
                    string cCls = ReadWin32Class(child);
                    string cTxt = ReadWin32Text(child);
                    if (string.Equals(cCls, "Button", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(cTxt))
                        {
                            info.Buttons.Add(new NativeButtonInfo
                            {
                                Handle = child,
                                ControlId = GetDlgCtrlID(child),
                                Text = cTxt,
                                CleanText = MetaFileModelHandlers.CleanMenuText(cTxt)
                            });
                        }
                    }
                    else if (string.Equals(cCls, "Static", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(cTxt))
                            textParts.Add(cTxt.Trim());
                    }
                    return true;
                }, IntPtr.Zero);

                info.Text = string.Join("\n", textParts);
                dialogs.Add(info);
                return true;
            }, IntPtr.Zero);

            return dialogs;
        }

        private static NativeButtonInfo MatchNativeButton(List<NativeButtonInfo> buttons, string selector)
        {
            if (buttons == null || buttons.Count == 0 || string.IsNullOrWhiteSpace(selector))
                return null;

            string s = MetaFileModelHandlers.CleanMenuText(selector);
            string low = s.ToLowerInvariant();

            // Standard Win32 dialog control IDs: IDOK=1, IDCANCEL=2, IDABORT=3, IDRETRY=4, IDIGNORE=5, IDYES=6, IDNO=7
            int? aliasId = null;
            if (low == "ok" || low == "确定" || low == "確認") aliasId = 1;
            else if (low == "cancel" || low == "取消" || low == "キャンセル") aliasId = 2;
            else if (low == "retry" || low == "重试" || low == "再試行") aliasId = 4;
            else if (low == "yes" || low == "是" || low == "はい") aliasId = 6;
            else if (low == "no" || low == "否" || low == "いいえ") aliasId = 7;

            if (aliasId.HasValue)
            {
                for (int i = 0; i < buttons.Count; i++)
                    if (buttons[i].ControlId == aliasId.Value) return buttons[i];
            }

            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numId))
            {
                for (int i = 0; i < buttons.Count; i++)
                    if (buttons[i].ControlId == numId) return buttons[i];
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                if (string.Equals(buttons[i].CleanText, s, StringComparison.OrdinalIgnoreCase))
                    return buttons[i];
            }
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].CleanText.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)
                    return buttons[i];
            }
            return null;
        }

        private static Dictionary<string, object> DescribeNativeDialog(NativeDialogInfo dlg)
        {
            var btns = new List<Dictionary<string, object>>(dlg.Buttons.Count);
            for (int i = 0; i < dlg.Buttons.Count; i++)
            {
                btns.Add(new Dictionary<string, object>
                {
                    ["text"] = dlg.Buttons[i].CleanText,
                    ["controlId"] = dlg.Buttons[i].ControlId,
                    ["handle"] = "0x" + dlg.Buttons[i].Handle.ToInt64().ToString("X")
                });
            }
            return new Dictionary<string, object>
            {
                ["handle"] = "0x" + dlg.Handle.ToInt64().ToString("X"),
                ["title"] = dlg.Title ?? "",
                ["text"] = dlg.Text ?? "",
                ["buttons"] = btns
            };
        }

        private static string ReadWin32Class(IntPtr hWnd)
        {
            var sb = new StringBuilder(128);
            int n = GetClassName(hWnd, sb, sb.Capacity);
            return n > 0 ? sb.ToString(0, n) : "";
        }

        private static string ReadWin32Text(IntPtr hWnd)
        {
            var sb = new StringBuilder(2048);
            int n = GetWindowText(hWnd, sb, sb.Capacity);
            return n > 0 ? sb.ToString(0, n) : "";
        }

        // =====================================================================
        // Internal Helpers
        // =====================================================================

        private static void ActivateAncestorTabs(Control c, bool pumpEvents = true)
        {
            var chain = new List<Tuple<TabControl, TabPage>>();
            Control cur = c;
            while (cur != null)
            {
                if (cur is TabPage tp && tp.Parent is TabControl tc)
                    chain.Add(Tuple.Create(tc, tp));
                cur = cur.Parent;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var tc = chain[i].Item1;
                var tp = chain[i].Item2;
                if (!ReferenceEquals(tc.SelectedTab, tp))
                {
                    tc.SelectedTab = tp;
                    if (pumpEvents) Application.DoEvents();
                }
            }
        }

        private static Control FindControlByName(Control root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            var found = root.Controls.Find(name, searchAllChildren: true);
            return (found != null && found.Length > 0) ? found[0] : null;
        }

        private static bool ReadBoolCtrl(Form form, string name)
        {
            var c = FindControlByName(form, name);
            if (c is RadioButton rb) return rb.Checked;
            if (c is CheckBox cb) return cb.Checked;
            return false;
        }

        private static string ReadTextCtrl(Form form, string name)
        {
            var c = FindControlByName(form, name);
            return c != null ? (c.Text ?? "") : "";
        }

        private static bool ReadEnabledCtrl(Form form, string name)
        {
            var c = FindControlByName(form, name);
            return c != null && !c.IsDisposed && c.Enabled;
        }

        private static Dictionary<string, object> ReadComboSummary(Form form, string name)
        {
            if (FindControlByName(form, name) is ComboBox cmb)
            {
                return new Dictionary<string, object>
                {
                    ["selectedIndex"] = cmb.SelectedIndex,
                    ["selectedText"] = cmb.SelectedItem != null ? cmb.GetItemText(cmb.SelectedItem) : (cmb.Text ?? ""),
                    ["itemCount"] = cmb.Items.Count
                };
            }
            return null;
        }

        private static HashSet<Form> SnapshotOpenForms()
        {
            var set = new HashSet<Form>(ReferenceEqualityComparer<Form>.Instance);
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                var f = Application.OpenForms[i];
                if (f != null && !f.IsDisposed) set.Add(f);
            }
            return set;
        }

        private static bool TryParseHandle(string text, out long handle)
        {
            handle = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out handle) && handle != 0;
            return false;
        }

        private static bool ValuesEqual(object expected, object actual)
        {
            if (expected == null && actual == null) return true;
            if (expected == null || actual == null) return false;
            if (expected is string es && actual is string asStr)
                return string.Equals(es, asStr, StringComparison.OrdinalIgnoreCase);
            if (JsonCodec.TryToDouble(expected, out double ed) && JsonCodec.TryToDouble(actual, out double ad))
                return Math.Abs(ed - ad) < 1e-4;
            return expected.Equals(actual);
        }

        private static object TryGetProp(object obj, string propName)
        {
            if (obj == null) return null;
            try
            {
                var p = obj.GetType().GetProperty(propName, AnyInstance);
                return p != null && p.CanRead ? p.GetValue(obj, null) : null;
            }
            catch { return null; }
        }

        private static string TryReadStringProp(object obj, string propName)
        {
            return TryGetProp(obj, propName) as string;
        }

        private static bool TrySetProp(object obj, string propName, object val)
        {
            if (obj == null) return false;
            try
            {
                var p = obj.GetType().GetProperty(propName, AnyInstance);
                if (p != null && p.CanWrite)
                {
                    p.SetValue(obj, Convert.ChangeType(val, p.PropertyType, CultureInfo.InvariantCulture), null);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool TryInvokeProtectedMethod(object obj, string methodName, EventArgs e)
        {
            if (obj == null) return false;
            try
            {
                var m = obj.GetType().GetMethod(methodName, AnyInstance, null, new[] { typeof(EventArgs) }, null);
                if (m != null)
                {
                    m.Invoke(obj, new object[] { e });
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsNumericType(Type t)
        {
            return t == typeof(int) || t == typeof(long) || t == typeof(float) ||
                   t == typeof(double) || t == typeof(decimal) || t == typeof(short);
        }

        private static bool IsSelfPlugin(string asmPath, string className, string selfPath)
        {
            if (!string.IsNullOrEmpty(className) &&
                className.StartsWith("PmxAgentBridge.", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrEmpty(selfPath) && !string.IsNullOrEmpty(asmPath))
            {
                if (string.Equals(SafeFullPath(asmPath), SafeFullPath(selfPath), StringComparison.OrdinalIgnoreCase))
                    return true;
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

        private static string SafeFullPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { return Path.GetFullPath(p); }
            catch { return p; }
        }

        private static string NonEmpty(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        private static string SanitizeFileToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw.Trim())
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
    }
}
