using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using PmxAgentBridge.Server;

namespace PmxAgentBridge.UI
{
    public sealed class StatusForm : Form
    {
        private readonly BridgeServer _server;
        private readonly StatusBarController _statusBar;
        private readonly int _pid;
        private readonly Label _lblStatus;
        private readonly Label _lblMeta;
        private readonly TextBox _txtUrl;
        private readonly TextBox _txtToken;
        private readonly TextBox _txtLog;
        private readonly Button _btnToggle;
        private readonly CheckBox _chkShowStatusBar;
        private readonly Timer _refreshTimer;
        private bool _syncingStatusBarCheck;
        private bool _allowClose;

        public StatusForm(BridgeServer server, StatusBarController statusBar = null)
        {
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _statusBar = statusBar;
            _pid = Process.GetCurrentProcess().Id;

            Text = string.Format("PmxAgentBridge \u2014 Port {0} (PID {1})", _server.Port, _pid);
            Size = new Size(560, 420);
            MinimumSize = new Size(480, 340);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.Sizable;

            var topPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 3,
                Padding = new Padding(10, 10, 10, 6)
            };
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 85));
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));

            _lblStatus = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 4, 0, 4) };
            _lblMeta = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 6) };

            _txtUrl = new TextBox { ReadOnly = true, Dock = DockStyle.Fill };
            var btnCopyUrl = new Button { Text = "Copy URL", Dock = DockStyle.Fill };
            btnCopyUrl.Click += (s, e) => CopyToClipboard(_txtUrl.Text);

            _txtToken = new TextBox { ReadOnly = true, Dock = DockStyle.Fill };
            var btnCopyToken = new Button { Text = "Copy Token", Dock = DockStyle.Fill };
            btnCopyToken.Click += (s, e) => CopyToClipboard(_txtToken.Text);

            topPanel.Controls.Add(new Label { Text = "Status:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            topPanel.Controls.Add(_lblStatus, 1, 0);
            _btnToggle = new Button { Text = "Restart", Dock = DockStyle.Fill };
            _btnToggle.Click += OnRestartClicked;
            topPanel.Controls.Add(_btnToggle, 2, 0);

            topPanel.Controls.Add(new Label { Text = "Endpoint:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            topPanel.Controls.Add(_txtUrl, 1, 1);
            topPanel.Controls.Add(btnCopyUrl, 2, 1);

            topPanel.Controls.Add(new Label { Text = "Auth Token:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            topPanel.Controls.Add(_txtToken, 1, 2);
            topPanel.Controls.Add(btnCopyToken, 2, 2);

            topPanel.Controls.Add(new Label { Text = "Info:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            topPanel.Controls.Add(_lblMeta, 1, 3);
            topPanel.SetColumnSpan(_lblMeta, 2);

            var bottomBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                Padding = new Padding(10, 6, 8, 6)
            };

            _chkShowStatusBar = new CheckBox
            {
                Text = "\u663e\u793a\u4e3b\u7a97\u53e3\u72b6\u6001\u680f",
                AutoSize = true,
                Dock = DockStyle.Left,
                Padding = new Padding(0, 4, 0, 0),
                Checked = _statusBar == null || _statusBar.IsBarVisible,
                Enabled = _statusBar != null
            };
            _chkShowStatusBar.CheckedChanged += OnShowStatusBarCheckedChanged;

            var actionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            var btnHide = new Button { Text = "Hide", Width = 80 };
            btnHide.Click += (s, e) => Hide();

            var btnClear = new Button { Text = "Clear Log", Width = 90 };
            btnClear.Click += (s, e) =>
            {
                _server.ClearLogs();
                _txtLog.Clear();
            };

            var btnCopyEnv = new Button { Text = "Copy Env Vars", Width = 110 };
            btnCopyEnv.Click += (s, e) =>
            {
                string envText = "PMX_AGENT_PORT=" + _server.Port + Environment.NewLine +
                                 "PMX_AGENT_TOKEN=" + (_server.AuthEnabled ? _server.Token : "");
                CopyToClipboard(envText);
            };

            actionBar.Controls.Add(btnHide);
            actionBar.Controls.Add(btnClear);
            actionBar.Controls.Add(btnCopyEnv);

            bottomBar.Controls.Add(actionBar);
            bottomBar.Controls.Add(_chkShowStatusBar);

            _txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BackColor = Color.FromArgb(24, 24, 28),
                ForeColor = Color.FromArgb(220, 224, 232)
            };

            var logWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 4) };
            logWrap.Controls.Add(_txtLog);

            Controls.Add(logWrap);
            Controls.Add(topPanel);
            Controls.Add(bottomBar);

            _server.LogAdded += OnServerLogAdded;
            if (_statusBar != null)
                _statusBar.VisibilityChanged += OnStatusBarVisibilityChanged;

            _refreshTimer = new Timer { Interval = 1000 };
            _refreshTimer.Tick += (s, e) => RefreshStatus();
            _refreshTimer.Start();

            RefreshStatus();
            LoadInitialLogs();
        }

        public void ForceClose()
        {
            _allowClose = true;
            _server.LogAdded -= OnServerLogAdded;
            if (_statusBar != null)
                _statusBar.VisibilityChanged -= OnStatusBarVisibilityChanged;
            try { _refreshTimer.Stop(); _refreshTimer.Dispose(); } catch { }
            if (!IsDisposed)
                Close();
        }

        private void OnShowStatusBarCheckedChanged(object sender, EventArgs e)
        {
            if (_syncingStatusBarCheck || _statusBar == null)
                return;
            try
            {
                _statusBar.SetVisible(_chkShowStatusBar.Checked);
            }
            catch { }
        }

        private void OnStatusBarVisibilityChanged(bool visible)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || _chkShowStatusBar.Checked == visible) return;
                    _syncingStatusBarCheck = true;
                    try { _chkShowStatusBar.Checked = visible; }
                    finally { _syncingStatusBarCheck = false; }
                }));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        private void OnRestartClicked(object sender, EventArgs e)
        {
            try
            {
                _server.Restart();
                RefreshStatus();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to restart bridge server:\n" + ex.Message, "PmxAgentBridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnServerLogAdded(string line)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    if (_txtLog.TextLength > 32000)
                        _txtLog.Clear();
                    _txtLog.AppendText(line + Environment.NewLine);
                }));
            }
            catch { }
        }

        private void LoadInitialLogs()
        {
            var logs = _server.GetRecentLogs();
            if (logs.Length > 0)
                _txtLog.Text = string.Join(Environment.NewLine, logs) + Environment.NewLine;
        }

        private void RefreshStatus()
        {
            if (IsDisposed) return;
            bool running = _server.IsRunning;
            int port = _server.Port;
            Text = running
                ? string.Format("PmxAgentBridge \u2014 Port {0} (PID {1})", port, _pid)
                : string.Format("PmxAgentBridge \u2014 Stopped (PID {0})", _pid);
            _lblStatus.Text = running
                ? string.Format("Running \u2014 Port {0} (PID {1})", port, _pid)
                : string.Format("Stopped (PID {0})", _pid);
            _lblStatus.ForeColor = running ? Color.ForestGreen : Color.Firebrick;
            _txtUrl.Text = running ? _server.BaseUrl : "(stopped)";
            _txtToken.Text = _server.AuthEnabled ? _server.Token : "(disabled via PMX_AGENT_NO_AUTH)";
            _lblMeta.Text = string.Format(
                "Port: {0}  |  PID: {1} ({2})  |  Domains: {3}  |  Requests: {4} (Errors: {5})",
                running ? port.ToString() : "-",
                _pid,
                Environment.Is64BitProcess ? "x64" : "x86",
                _server.Router.HandlerCount,
                _server.TotalRequests,
                _server.FailedRequests);
        }

        private static void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); } catch { }
        }
    }
}
