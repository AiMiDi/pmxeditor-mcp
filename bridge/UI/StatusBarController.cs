using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.UI
{
    public sealed class StatusBarController : IDisposable
    {
        public const string StatusStripName = "PmxAgentBridgeStatusStrip";
        private const int StatusBarHeight = 24;
        private const double ActiveClientWindowSeconds = 300.0;

        private static readonly Color BarBackColor = Color.FromArgb(245, 246, 248);
        private static readonly Color BarTopBorderColor = Color.FromArgb(212, 216, 222);
        private static readonly Color SeparatorColor = Color.FromArgb(212, 216, 222);

        private static readonly Color ColorStopped = Color.FromArgb(185, 45, 45);
        private static readonly Color ColorListening = Color.FromArgb(38, 112, 122);
        private static readonly Color ColorConnected = Color.FromArgb(22, 130, 62);
        private static readonly Color ColorExecuting = Color.FromArgb(15, 98, 200);
        private static readonly Color ColorIdleText = Color.FromArgb(110, 118, 128);
        private static readonly Color ColorNormalText = Color.FromArgb(45, 55, 68);
        private static readonly Color ColorErrorText = Color.FromArgb(185, 45, 45);
        private static readonly Color ColorStatsText = Color.FromArgb(90, 98, 110);
        private static readonly Color ColorLink = Color.FromArgb(15, 98, 200);
        private static readonly Color ColorLinkActive = Color.FromArgb(0, 70, 160);

        private readonly Form _mainForm;
        private readonly BridgeServer _server;
        private readonly Action _openStatusWindow;
        private readonly object _snapshotLock = new object();

        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _lblState;
        private ToolStripStatusLabel _lblActivity;
        private ToolStripStatusLabel _lblStats;
        private ToolStripStatusLabel _btnDetails;
        private Font _regularFont;
        private Font _boldFont;
        private System.Windows.Forms.Timer _tickTimer;

        private BridgeActivitySnapshot _latestSnapshot;
        private string _lastTooltipText;
        private int _uiUpdatePending;
        private int _heightExpanded;
        private bool _expandedMinHeight;
        private bool _attached;
        private bool _isVisible = true;
        private volatile bool _disposed;

        public bool IsBarVisible => _isVisible;
        public event Action<bool> VisibilityChanged;

        public StatusBarController(Form mainForm, BridgeServer server, Action openStatusWindow)
        {
            _mainForm = mainForm;
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _openStatusWindow = openStatusWindow;
            _latestSnapshot = _server.GetActivitySnapshot();
        }

        public void Attach()
        {
            if (_disposed || _mainForm == null || _mainForm.IsDisposed)
                return;

            try
            {
                if (_mainForm.InvokeRequired)
                {
                    _mainForm.Invoke(new Action(AttachOnUi));
                }
                else
                {
                    AttachOnUi();
                }
            }
            catch { }
        }

        public void SetVisible(bool visible)
        {
            if (_disposed) return;

            if (_mainForm != null && !_mainForm.IsDisposed && _mainForm.InvokeRequired)
            {
                try { _mainForm.BeginInvoke(new Action(() => SetVisibleOnUi(visible))); } catch { }
                return;
            }

            SetVisibleOnUi(visible);
        }

        private void AttachOnUi()
        {
            if (_disposed || _attached || _mainForm == null || _mainForm.IsDisposed)
                return;

            RemoveExistingStatusStripIfAny();

            _regularFont = CreateUiFont(FontStyle.Regular);
            _boldFont = CreateUiFont(FontStyle.Bold);

            _statusStrip = new StatusStrip
            {
                Name = StatusStripName,
                Dock = DockStyle.Bottom,
                SizingGrip = false,
                ShowItemToolTips = true,
                AutoSize = false,
                Height = StatusBarHeight,
                BackColor = BarBackColor,
                Padding = new Padding(3, 0, 3, 0),
                LayoutStyle = ToolStripLayoutStyle.Table,
                Font = _regularFont,
                Renderer = new SubtleStatusBarRenderer(),
                Visible = _isVisible
            };
            _statusStrip.SizeChanged += OnStatusStripSizeChanged;

            _lblState = new ToolStripStatusLabel
            {
                Name = "lblBridgeState",
                Font = _boldFont,
                AutoSize = true,
                Margin = new Padding(2, 2, 1, 1),
                TextAlign = ContentAlignment.MiddleLeft,
                DoubleClickEnabled = true
            };
            _lblState.DoubleClick += OnOpenDetailsClicked;

            var sep1 = new ToolStripSeparator
            {
                Margin = new Padding(2, 4, 2, 4)
            };

            _lblActivity = new ToolStripStatusLabel
            {
                Name = "lblBridgeActivity",
                Font = _regularFont,
                Spring = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(1, 2, 1, 1),
                DoubleClickEnabled = true
            };
            _lblActivity.DoubleClick += OnOpenDetailsClicked;

            var sep2 = new ToolStripSeparator
            {
                Margin = new Padding(2, 4, 2, 4)
            };

            _lblStats = new ToolStripStatusLabel
            {
                Name = "lblBridgeStats",
                Font = _regularFont,
                AutoSize = true,
                ForeColor = ColorStatsText,
                Margin = new Padding(1, 2, 1, 1),
                TextAlign = ContentAlignment.MiddleRight
            };

            _btnDetails = new ToolStripStatusLabel
            {
                Name = "btnBridgeDetails",
                Text = "[\u8be6\u60c5]",
                Font = _regularFont,
                AutoSize = true,
                IsLink = true,
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = ColorLink,
                ActiveLinkColor = ColorLinkActive,
                VisitedLinkColor = ColorLink,
                Margin = new Padding(4, 2, 1, 1),
                ToolTipText = "\u6253\u5f00 PmxAgentBridge \u72b6\u6001\u4e0e\u65e5\u5fd7\u7a97\u53e3"
            };
            _btnDetails.Click += OnOpenDetailsClicked;

            _statusStrip.Items.AddRange(new ToolStripItem[]
            {
                _lblState,
                sep1,
                _lblActivity,
                sep2,
                _lblStats,
                _btnDetails
            });

            _mainForm.SuspendLayout();
            try
            {
                _mainForm.Controls.Add(_statusStrip);
                // Place at the back of Z-order so Dock=Bottom reserves space before
                // PmxForm's Dock=Fill TabControl (tabPmxData) lays out above it.
                _statusStrip.SendToBack();
                if (_isVisible)
                    ExpandFormHeight(_statusStrip.Height);
            }
            finally
            {
                _mainForm.ResumeLayout(true);
            }

            _attached = true;

            _server.ActivityChanged += OnServerActivityChanged;
            lock (_snapshotLock)
            {
                _latestSnapshot = _server.GetActivitySnapshot();
            }

            _tickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _tickTimer.Tick += OnTickTimer;
            if (_isVisible)
                _tickTimer.Start();

            RefreshDisplay();
        }

        private void SetVisibleOnUi(bool visible)
        {
            if (_disposed) return;

            bool changed = _isVisible != visible;
            _isVisible = visible;

            if (_attached && _statusStrip != null && !_statusStrip.IsDisposed && _mainForm != null && !_mainForm.IsDisposed)
            {
                _mainForm.SuspendLayout();
                try
                {
                    if (visible)
                    {
                        _statusStrip.Visible = true;
                        _statusStrip.SendToBack();
                        ExpandFormHeight(_statusStrip.Height);
                    }
                    else
                    {
                        _statusStrip.Visible = false;
                        RestoreFormHeight();
                    }
                }
                finally
                {
                    _mainForm.ResumeLayout(true);
                }

                if (_tickTimer != null)
                {
                    if (visible)
                    {
                        _tickTimer.Start();
                        RefreshDisplay();
                    }
                    else
                    {
                        _tickTimer.Stop();
                    }
                }
            }

            if (changed)
            {
                try { VisibilityChanged?.Invoke(_isVisible); } catch { }
            }
        }

        private void RemoveExistingStatusStripIfAny()
        {
            try
            {
                for (int i = _mainForm.Controls.Count - 1; i >= 0; i--)
                {
                    var ctrl = _mainForm.Controls[i];
                    if (ctrl != null && string.Equals(ctrl.Name, StatusStripName, StringComparison.Ordinal))
                    {
                        _mainForm.Controls.RemoveAt(i);
                        try { ctrl.Dispose(); } catch { }
                    }
                }
            }
            catch { }
        }

        private void ExpandFormHeight(int delta)
        {
            if (_heightExpanded > 0 || delta <= 0 || _mainForm == null || _mainForm.IsDisposed)
                return;

            try
            {
                int prevHeight = _mainForm.Height;
                Size prevMin = _mainForm.MinimumSize;
                bool hadMinHeight = prevMin.Height > 0;

                if (hadMinHeight)
                    _mainForm.MinimumSize = new Size(prevMin.Width, prevMin.Height + delta);

                if (_mainForm.WindowState == FormWindowState.Normal)
                    _mainForm.Height = prevHeight + delta;

                _heightExpanded = delta;
                _expandedMinHeight = hadMinHeight;
            }
            catch { }
        }

        private void RestoreFormHeight()
        {
            if (_heightExpanded <= 0 || _mainForm == null || _mainForm.IsDisposed)
                return;

            int delta = _heightExpanded;
            bool shrinkMin = _expandedMinHeight;
            _heightExpanded = 0;
            _expandedMinHeight = false;

            try
            {
                int curHeight = _mainForm.Height;
                if (shrinkMin && _mainForm.MinimumSize.Height > delta)
                {
                    _mainForm.MinimumSize = new Size(_mainForm.MinimumSize.Width, _mainForm.MinimumSize.Height - delta);
                }

                if (_mainForm.WindowState == FormWindowState.Normal)
                {
                    int target = curHeight - delta;
                    if (_mainForm.MinimumSize.Height > 0 && target < _mainForm.MinimumSize.Height)
                        target = _mainForm.MinimumSize.Height;
                    _mainForm.Height = target;
                }
            }
            catch { }
        }

        private void OnOpenDetailsClicked(object sender, EventArgs e)
        {
            try
            {
                _openStatusWindow?.Invoke();
            }
            catch { }
        }

        private void OnServerActivityChanged(BridgeActivitySnapshot snapshot)
        {
            if (_disposed || snapshot == null) return;

            lock (_snapshotLock)
            {
                _latestSnapshot = snapshot;
            }

            ScheduleUiRefresh();
        }

        private void ScheduleUiRefresh()
        {
            if (_disposed || !_isVisible) return;
            if (Interlocked.Exchange(ref _uiUpdatePending, 1) != 0)
                return;

            var form = _mainForm;
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
            {
                Interlocked.Exchange(ref _uiUpdatePending, 0);
                return;
            }

            try
            {
                form.BeginInvoke(new Action(() =>
                {
                    Interlocked.Exchange(ref _uiUpdatePending, 0);
                    if (_disposed || form.IsDisposed || !_isVisible) return;
                    RefreshDisplay();
                }));
            }
            catch
            {
                Interlocked.Exchange(ref _uiUpdatePending, 0);
            }
        }

        private void OnTickTimer(object sender, EventArgs e)
        {
            if (_disposed || !_isVisible) return;
            RefreshDisplay();
        }

        private void OnStatusStripSizeChanged(object sender, EventArgs e)
        {
            if (_disposed || !_isVisible) return;
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            if (_disposed || !_attached || _statusStrip == null || _statusStrip.IsDisposed)
                return;

            BridgeActivitySnapshot snap;
            lock (_snapshotLock)
            {
                snap = _latestSnapshot;
            }
            if (snap == null)
                snap = _server.GetActivitySnapshot();

            DateTime nowUtc = DateTime.UtcNow;
            bool isRecentClient = snap.LastClientPingUtc.HasValue &&
                (nowUtc - snap.LastClientPingUtc.Value).TotalSeconds <= ActiveClientWindowSeconds;

            // 1. Left badge: connection & execution state
            string stateText;
            Color stateColor;
            string statusDesc;
            if (!snap.IsRunning)
            {
                stateText = "\u25cf MCP\u672a\u542f\u52a8";
                stateColor = ColorStopped;
                statusDesc = "\u672a\u542f\u52a8";
            }
            else if (snap.InFlightCount > 0)
            {
                stateText = string.Format("\u26a1 \u6267\u884c\u4e2d :{0}", snap.Port);
                stateColor = ColorExecuting;
                statusDesc = "\u8fd0\u884c\u4e2d (\u6267\u884c\u4e2d)";
            }
            else if (isRecentClient)
            {
                stateText = string.Format("\u25cf MCP\u5df2\u8fde\u63a5 :{0}", snap.Port);
                stateColor = ColorConnected;
                statusDesc = "\u8fd0\u884c\u4e2d (\u5df2\u8fde\u63a5)";
            }
            else
            {
                stateText = string.Format("\u25cf MCP\u5f85\u8fde\u63a5 :{0} (PID {1})", snap.Port, snap.Pid);
                stateColor = ColorListening;
                statusDesc = "\u8fd0\u884c\u4e2d (\u5f85\u8fde\u63a5)";
            }

            SetLabelIfChanged(_lblState, stateText, stateColor);

            // 2. Right stats (update before middle label so _lblActivity's spring width reflects current layout)
            string statsText;
            if (snap.LastActivityUtc.HasValue)
            {
                string recency = FormatRecency(nowUtc - snap.LastActivityUtc.Value, snap.OperationRequests == 0);
                statsText = string.Format("\u8c03\u7528 {0} \u6b21 \u00b7 {1}", snap.OperationRequests, recency);
            }
            else
            {
                statsText = string.Format("\u8c03\u7528 {0} \u6b21", snap.OperationRequests);
            }

            SetLabelIfChanged(_lblStats, statsText, ColorStatsText);

            // 3. Middle spring label: live / recent operation activity (width-aware to avoid mid-token clipping)
            int availActivityWidth = EstimateActivityAvailableWidth();
            string activityText;
            Color activityColor;
            if (!snap.IsRunning)
            {
                activityText = "\u6865\u63a5\u670d\u52a1\u5df2\u505c\u6b62";
                activityColor = ColorIdleText;
            }
            else if (snap.InFlightCount > 0)
            {
                string curOp = string.IsNullOrEmpty(snap.CurrentOperation) ? "rpc" : snap.CurrentOperation;
                string full = snap.InFlightCount > 1
                    ? string.Format("\u6b63\u5728\u6267\u884c: {0} (+{1}) ...", curOp, snap.InFlightCount - 1)
                    : string.Format("\u6b63\u5728\u6267\u884c: {0} ...", curOp);
                string compact = snap.InFlightCount > 1
                    ? string.Format("\u6267\u884c: {0} (+{1}) ...", curOp, snap.InFlightCount - 1)
                    : string.Format("\u6267\u884c: {0} ...", curOp);
                activityText = PickFittingText(availActivityWidth, full, compact);
                activityColor = ColorExecuting;
            }
            else if (!string.IsNullOrEmpty(snap.LastOperation))
            {
                long ms = (long)Math.Round(snap.LastDurationMs);
                string timeStr = snap.LastOperationUtc.HasValue
                    ? snap.LastOperationUtc.Value.ToLocalTime().ToString("HH:mm:ss")
                    : "";
                if (snap.LastOk)
                {
                    string full = string.Format("\u6700\u8fd1\u64cd\u4f5c: \u2713 {0} ({1}ms) \u00b7 {2}",
                        snap.LastOperation, ms, timeStr);
                    string noTime = string.Format("\u6700\u8fd1\u64cd\u4f5c: \u2713 {0} ({1}ms)",
                        snap.LastOperation, ms);
                    string compact = string.Format("\u2713 {0} ({1}ms)",
                        snap.LastOperation, ms);
                    activityText = PickFittingText(availActivityWidth, full, noTime, compact);
                    activityColor = ColorNormalText;
                }
                else
                {
                    string err = string.IsNullOrEmpty(snap.LastErrorCode) ? "ERROR" : snap.LastErrorCode;
                    string full = string.Format("\u6700\u8fd1\u64cd\u4f5c: \u2717 {0} [{1}] ({2}ms) \u00b7 {3}",
                        snap.LastOperation, err, ms, timeStr);
                    string noTime = string.Format("\u6700\u8fd1\u64cd\u4f5c: \u2717 {0} [{1}] ({2}ms)",
                        snap.LastOperation, err, ms);
                    string compact = string.Format("\u2717 {0} [{1}] ({2}ms)",
                        snap.LastOperation, err, ms);
                    activityText = PickFittingText(availActivityWidth, full, noTime, compact);
                    activityColor = ColorErrorText;
                }
            }
            else
            {
                activityText = "\u7b49\u5f85\u667a\u80fd\u4f53\u8fde\u63a5\u6216\u64cd\u4f5c...";
                activityColor = ColorIdleText;
            }

            SetLabelIfChanged(_lblActivity, activityText, activityColor);

            // 4. Rich tooltip (stable across timer ticks unless status/history changes)
            string tooltip = BuildTooltip(snap, statusDesc);
            if (!string.Equals(_lastTooltipText, tooltip, StringComparison.Ordinal))
            {
                _lastTooltipText = tooltip;
                _lblState.ToolTipText = tooltip;
                _lblActivity.ToolTipText = tooltip;
                _lblStats.ToolTipText = tooltip;
            }
        }

        private int EstimateActivityAvailableWidth()
        {
            if (_statusStrip == null || _statusStrip.IsDisposed)
                return 320;

            int stripWidth = _statusStrip.ClientSize.Width;
            if (stripWidth <= 0 && _mainForm != null && !_mainForm.IsDisposed)
                stripWidth = _mainForm.ClientSize.Width;
            if (stripWidth <= 0)
                return 320;

            int used = _statusStrip.Padding.Horizontal + 12;
            for (int i = 0; i < _statusStrip.Items.Count; i++)
            {
                var item = _statusStrip.Items[i];
                if (item == null || item == _lblActivity) continue;
                int itemW = item.Width;
                if (item is ToolStripStatusLabel lbl && !string.IsNullOrEmpty(lbl.Text))
                {
                    int measured = TextRenderer.MeasureText(
                        lbl.Text,
                        lbl.Font ?? _regularFont,
                        Size.Empty,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 4;
                    if (measured > itemW)
                        itemW = measured;
                }
                used += itemW + item.Margin.Horizontal;
            }

            return Math.Max(80, stripWidth - used - _lblActivity.Margin.Horizontal);
        }

        private string PickFittingText(int maxWidth, params string[] candidates)
        {
            if (candidates == null || candidates.Length == 0)
                return "";
            if (_regularFont == null || maxWidth <= 0)
                return candidates[0];

            for (int i = 0; i < candidates.Length; i++)
            {
                string cand = candidates[i];
                if (string.IsNullOrEmpty(cand)) continue;
                int w = TextRenderer.MeasureText(
                    cand,
                    _regularFont,
                    Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                if (w <= maxWidth)
                    return cand;
            }

            return candidates[candidates.Length - 1];
        }

        private static void SetLabelIfChanged(ToolStripStatusLabel label, string text, Color color)
        {
            if (label == null) return;
            if (!string.Equals(label.Text, text, StringComparison.Ordinal))
                label.Text = text;
            if (label.ForeColor != color)
                label.ForeColor = color;
        }

        private static string FormatRecency(TimeSpan elapsed, bool onlyPingSoFar)
        {
            double sec = elapsed.TotalSeconds;
            if (sec < 0) sec = 0;
            if (sec < 5)
                return onlyPingSoFar ? "\u521a\u8fde\u63a5" : "\u521a\u521a";
            if (sec < 60)
                return ((int)sec) + "\u79d2\u524d";
            if (sec < 3600)
                return ((int)(sec / 60)) + "\u5206\u524d";
            return ((int)(sec / 3600)) + "\u5c0f\u65f6\u524d";
        }

        private static string BuildTooltip(BridgeActivitySnapshot snap, string statusDesc)
        {
            var sb = new StringBuilder(256);
            sb.AppendLine("PmxAgentBridge (MCP/CLI)");
            sb.Append("\u72b6\u6001: ").AppendLine(statusDesc);
            sb.Append("\u5730\u5740: ").AppendLine(snap.IsRunning && snap.Port > 0
                ? "http://127.0.0.1:" + snap.Port + "/"
                : "(\u672a\u542f\u52a8)");
            sb.Append("\u8fdb\u7a0b: PID ").Append(snap.Pid)
              .Append(Environment.Is64BitProcess ? " (x64)" : " (x86)")
              .AppendLine();
            sb.Append("\u7edf\u8ba1: \u64cd\u4f5c ").Append(snap.OperationRequests)
              .Append(" \u6b21 (\u5931\u8d25 ").Append(snap.FailedRequests)
              .Append(") / \u603b\u8bf7\u6c42 ").Append(snap.TotalRequests).AppendLine(" \u6b21");

            if (snap.InFlightCount > 0 && !string.IsNullOrEmpty(snap.CurrentOperation))
            {
                sb.Append("\u5f53\u524d\u6267\u884c: ").AppendLine(snap.CurrentOperation);
            }

            if (snap.RecentOperations != null && snap.RecentOperations.Length > 0)
            {
                sb.AppendLine("\u6700\u8fd1\u64cd\u4f5c:");
                for (int i = 0; i < snap.RecentOperations.Length; i++)
                {
                    var rec = snap.RecentOperations[i];
                    string ts = rec.CompletedUtc.ToLocalTime().ToString("HH:mm:ss");
                    long ms = (long)Math.Round(rec.DurationMs);
                    if (rec.Ok)
                    {
                        sb.Append("  ").Append(ts).Append("  \u2713 ").Append(rec.Operation)
                          .Append(" (").Append(ms).AppendLine("ms)");
                    }
                    else
                    {
                        string err = string.IsNullOrEmpty(rec.ErrorCode) ? "ERROR" : rec.ErrorCode;
                        sb.Append("  ").Append(ts).Append("  \u2717 ").Append(rec.Operation)
                          .Append(" [").Append(err).Append("] (").Append(ms).AppendLine("ms)");
                    }
                }
            }
            else
            {
                sb.AppendLine("\u6700\u8fd1\u64cd\u4f5c: (\u6682\u65e0)");
            }

            sb.Append("\u63d0\u793a: \u70b9\u51fb\u53f3\u4fa7 [\u8be6\u60c5] \u6253\u5f00\u6865\u63a5\u63a7\u5236\u4e0e\u65e5\u5fd7\u7a97\u53e3");
            return sb.ToString();
        }

        private static Font CreateUiFont(FontStyle style)
        {
            try
            {
                return new Font("Microsoft YaHei UI", 8.5f, style);
            }
            catch
            {
                try
                {
                    return new Font(SystemFonts.StatusFont.FontFamily, 8.5f, style);
                }
                catch
                {
                    return new Font(Control.DefaultFont.FontFamily, 8.5f, style);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { _server.ActivityChanged -= OnServerActivityChanged; } catch { }

            if (_mainForm != null && !_mainForm.IsDisposed && _mainForm.InvokeRequired)
            {
                try { _mainForm.Invoke(new Action(DisposeOnUi)); } catch { }
            }
            else
            {
                DisposeOnUi();
            }
        }

        private void DisposeOnUi()
        {
            try
            {
                if (_tickTimer != null)
                {
                    _tickTimer.Stop();
                    _tickTimer.Tick -= OnTickTimer;
                    _tickTimer.Dispose();
                    _tickTimer = null;
                }
            }
            catch { }

            try
            {
                if (_statusStrip != null)
                {
                    _statusStrip.SizeChanged -= OnStatusStripSizeChanged;
                    if (_mainForm != null && !_mainForm.IsDisposed)
                    {
                        _mainForm.SuspendLayout();
                        try
                        {
                            if (_mainForm.Controls.Contains(_statusStrip))
                                _mainForm.Controls.Remove(_statusStrip);
                            RestoreFormHeight();
                        }
                        finally
                        {
                            _mainForm.ResumeLayout(true);
                        }
                    }

                    _statusStrip.Dispose();
                    _statusStrip = null;
                }
            }
            catch { }

            try { _regularFont?.Dispose(); _regularFont = null; } catch { }
            try { _boldFont?.Dispose(); _boldFont = null; } catch { }

            _attached = false;
        }

        private sealed class SubtleStatusBarRenderer : ToolStripSystemRenderer
        {
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var pen = new Pen(BarTopBorderColor))
                {
                    e.Graphics.DrawLine(pen, 0, 0, e.ToolStrip.Width, 0);
                }
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (var brush = new SolidBrush(BarBackColor))
                {
                    e.Graphics.FillRectangle(brush, e.AffectedBounds);
                }
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int x = e.Item.Width / 2;
                using (var pen = new Pen(SeparatorColor))
                {
                    e.Graphics.DrawLine(pen, x, 4, x, e.Item.Height - 5);
                }
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e != null && e.Item != null &&
                    string.Equals(e.Item.Name, "lblBridgeActivity", StringComparison.Ordinal))
                {
                    var content = e.Item.ContentRectangle;
                    int x = Math.Max(content.X, e.TextRectangle.X);
                    int maxW = Math.Max(0, content.Right - x);
                    e.TextRectangle = new Rectangle(x, content.Y, maxW, content.Height);
                    e.TextFormat = TextFormatFlags.Left
                        | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.SingleLine
                        | TextFormatFlags.EndEllipsis
                        | TextFormatFlags.NoPrefix;
                }
                base.OnRenderItemText(e);
            }
        }
    }
}
