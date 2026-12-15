using System;
using System.Windows.Forms;
using PEPlugin;
using PEPlugin.Pmd;
using PEPlugin.Pmx;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.Core
{
    public enum ModelRefreshKind
    {
        None,
        All,
        Vertex,
        Weight,
        Bone,
        Body,
        Joint,
        Material
    }

    public sealed class FoldOptions
    {
        public int Offset { get; set; } = 0;
        public int Limit { get; set; } = ResponseShaper.DefaultLimit;
        public string[] Fields { get; set; }
        public string Detail { get; set; } = "compact";
        public int MaxChars { get; set; } = ResponseShaper.DefaultMaxChars;

        public void Normalize()
        {
            if (Offset < 0) Offset = 0;
            if (Limit <= 0) Limit = ResponseShaper.DefaultLimit;
            if (Limit > ResponseShaper.MaxLimit) Limit = ResponseShaper.MaxLimit;
            if (string.IsNullOrWhiteSpace(Detail))
                Detail = "compact";
            else
            {
                var d = Detail.Trim().ToLowerInvariant();
                if (d != "compact" && d != "standard" && d != "full")
                    d = "compact";
                Detail = d;
            }
            if (MaxChars <= 0) MaxChars = ResponseShaper.DefaultMaxChars;
            if (MaxChars > ResponseShaper.HardMaxChars) MaxChars = ResponseShaper.HardMaxChars;
        }

        public static FoldOptions FromArgs(JsonArgs foldArgs, JsonArgs paramArgs = null)
        {
            var opts = new FoldOptions();
            if (paramArgs != null)
                ApplyFrom(opts, paramArgs);
            if (foldArgs != null)
                ApplyFrom(opts, foldArgs);
            opts.Normalize();
            return opts;
        }

        private static void ApplyFrom(FoldOptions opts, JsonArgs args)
        {
            if (args.Has("offset")) opts.Offset = args.GetInt("offset", opts.Offset);
            if (args.Has("limit")) opts.Limit = args.GetInt("limit", opts.Limit);
            if (args.Has("fields")) opts.Fields = args.GetStringArray("fields");
            if (args.Has("detail")) opts.Detail = args.GetString("detail", opts.Detail);
            if (args.Has("maxChars")) opts.MaxChars = args.GetInt("maxChars", opts.MaxChars);
        }
    }

    public sealed class BridgeException : Exception
    {
        public string Code { get; }
        public object Details { get; }

        public BridgeException(string code, string message, object details = null)
            : base(message)
        {
            Code = string.IsNullOrEmpty(code) ? "INTERNAL_ERROR" : code;
            Details = details;
        }
    }

    public interface IOperationHandler
    {
        string[] Domains { get; }
        object Handle(string domain, string action, BridgeContext ctx, JsonArgs args);
    }

    public sealed class BridgeContext
    {
        private IPXPmx _batchPmx;
        private bool _batchDirty;
        private PmxUpdateObject _batchUpdateObj = PmxUpdateObject.None;
        private int[] _batchIndices;
        private UpdateObject _batchListObj = UpdateObject.None;
        private ModelRefreshKind _batchViewRefresh = ModelRefreshKind.None;

        public IPEPluginHost Host { get; }
        public IPEConnector Connector { get; }
        public IPXPmxBuilder Builder { get; }
        public Form MainForm { get; }
        public string ModulePath { get; }
        public InternalReflection Reflection { get; }
        public UiDispatcher Ui { get; }
        public FoldOptions Fold { get; }
        public bool InBatch { get; }
        public bool Synced { get; set; }

        // Optional metadata exposed to meta.* handlers
        public string[] RegisteredDomains { get; set; }
        public DateTime ServerStartedUtc { get; set; }
        public int ServerPort { get; set; }
        public string BridgeVersion { get; set; }

        public BridgeContext(
            IPEPluginHost host,
            Form mainForm,
            string modulePath,
            InternalReflection reflection,
            UiDispatcher ui,
            FoldOptions fold = null,
            bool inBatch = false)
        {
            Host = host;
            Connector = host?.Connector;
            Builder = host?.Builder?.Pmx;
            MainForm = mainForm;
            ModulePath = modulePath;
            Reflection = reflection;
            Ui = ui;
            Fold = fold ?? new FoldOptions();
            Fold.Normalize();
            InBatch = inBatch;
        }

        public bool HasPendingBatchCommit => _batchDirty;

        public IPXPmx GetWorkingPmx()
        {
            if (InBatch && _batchPmx != null)
                return _batchPmx;

            var pmx = RunOnUi(() => Connector.Pmx.GetCurrentState());
            if (InBatch)
                _batchPmx = pmx;
            return pmx;
        }

        public void InvalidateBatchPmx()
        {
            _batchPmx = null;
            _batchDirty = false;
            _batchUpdateObj = PmxUpdateObject.None;
            _batchIndices = null;
            _batchListObj = UpdateObject.None;
            _batchViewRefresh = ModelRefreshKind.None;
        }

        public void CommitPmx(
            IPXPmx pmx,
            PmxUpdateObject updateObj = PmxUpdateObject.All,
            int[] indices = null,
            UpdateObject listObj = UpdateObject.All,
            ModelRefreshKind viewRefresh = ModelRefreshKind.All)
        {
            if (pmx == null)
                throw new BridgeException("INVALID_STATE", "Cannot commit a null IPXPmx.");

            if (InBatch)
            {
                _batchPmx = pmx;
                if (!_batchDirty)
                {
                    _batchDirty = true;
                    _batchUpdateObj = updateObj;
                    _batchIndices = indices;
                    _batchListObj = listObj;
                    _batchViewRefresh = viewRefresh;
                }
                else
                {
                    if (_batchUpdateObj != updateObj || _batchIndices != null || indices != null)
                    {
                        _batchUpdateObj = PmxUpdateObject.All;
                        _batchIndices = null;
                    }
                    if (_batchListObj != listObj)
                        _batchListObj = UpdateObject.All;
                    if (_batchViewRefresh != viewRefresh)
                        _batchViewRefresh = ModelRefreshKind.All;
                }
                return;
            }

            RunOnUi(() => ModelSync.Commit(Connector, pmx, updateObj, indices, listObj, viewRefresh));
            Synced = true;
        }

        public void FlushBatchCommit()
        {
            if (!_batchDirty || _batchPmx == null)
                return;

            var pmx = _batchPmx;
            var uo = _batchUpdateObj == PmxUpdateObject.None ? PmxUpdateObject.All : _batchUpdateObj;
            var idx = _batchIndices;
            var lo = _batchListObj == UpdateObject.None ? UpdateObject.All : _batchListObj;
            var vr = _batchViewRefresh == ModelRefreshKind.None ? ModelRefreshKind.All : _batchViewRefresh;

            _batchDirty = false;
            _batchUpdateObj = PmxUpdateObject.None;
            _batchIndices = null;
            _batchListObj = UpdateObject.None;
            _batchViewRefresh = ModelRefreshKind.None;

            RunOnUi(() => ModelSync.Commit(Connector, pmx, uo, idx, lo, vr));
            Synced = true;
        }

        public void RunOnUi(Action action, int timeoutMs = 15000)
        {
            Ui.RunOnUi(action, timeoutMs);
        }

        public T RunOnUi<T>(Func<T> func, int timeoutMs = 15000)
        {
            return Ui.RunOnUi(func, timeoutMs);
        }

        public void BeginOnUi(Action action)
        {
            Ui.BeginOnUi(action);
        }
    }
}
