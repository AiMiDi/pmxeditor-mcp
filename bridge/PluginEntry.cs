using System;
using System.Windows.Forms;
using PEPlugin;
using PmxAgentBridge.Core;
using PmxAgentBridge.Server;
using PmxAgentBridge.UI;

namespace PmxAgentBridge
{
    public class PluginEntry : PEPluginClass
    {
        public const string BridgeVersion = "1.0.0";

        private IPEPluginHost _host;
        private string _modulePath;
        private Form _mainForm;
        private InternalReflection _reflection;
        private UiDispatcher _ui;
        private OperationRouter _router;
        private BridgeServer _server;
        private StatusBarController _statusBar;
        private StatusForm _statusForm;
        private bool _initialized;

        public PluginEntry()
        {
            m_option = new PEPluginOption(true, true, "PmxAgentBridge (MCP/CLI)");
        }

        public override string Name => "PmxAgentBridge";

        public override string Version => BridgeVersion;

        public override string Description => "Local HTTP/JSON-RPC bridge for PmxEditor MCP & CLI agents.";

        public override void Run(IPERunArgs args)
        {
            try
            {
                if (args == null || args.Host == null)
                    return;

                EnsureInitialized(args);

                if (!args.IsBootup)
                {
                    ShowStatusWindow();
                }
            }
            catch (Exception ex)
            {
                if (args != null && !args.IsBootup)
                {
                    try
                    {
                        MessageBox.Show(
                            "PmxAgentBridge failed to start:\n" + ex.Message,
                            "PmxAgentBridge",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                    catch { }
                }
            }
        }

        private void EnsureInitialized(IPERunArgs args)
        {
            if (_initialized)
            {
                if (_server != null && !_server.IsRunning)
                    _server.Start();
                return;
            }

            _host = args.Host;
            _modulePath = args.ModulePath ?? "";
            _mainForm = _host.Connector?.Form as Form;
            _reflection = new InternalReflection();
            _ui = new UiDispatcher(_mainForm);
            _router = new OperationRouter(_host, _mainForm, _modulePath, _reflection, _ui, BridgeVersion);
            _server = new BridgeServer(_router, _host.Version);
            _server.Start();

            try
            {
                if (_mainForm != null && !_mainForm.IsDisposed)
                {
                    _statusBar = new StatusBarController(_mainForm, _server, ShowStatusWindow);
                    _statusBar.Attach();
                }
            }
            catch { }

            _initialized = true;
        }

        private void ShowStatusWindow()
        {
            if (_server == null) return;

            if (_statusForm == null || _statusForm.IsDisposed)
                _statusForm = new StatusForm(_server, _statusBar);

            if (!_statusForm.Visible)
                _statusForm.Show(_mainForm);

            if (_statusForm.WindowState == FormWindowState.Minimized)
                _statusForm.WindowState = FormWindowState.Normal;

            _statusForm.Activate();
        }

        public override void Dispose()
        {
            try
            {
                if (_statusBar != null)
                {
                    _statusBar.Dispose();
                    _statusBar = null;
                }
            }
            catch { }

            try
            {
                if (_statusForm != null)
                {
                    _statusForm.ForceClose();
                    _statusForm.Dispose();
                    _statusForm = null;
                }
            }
            catch { }

            try
            {
                if (_server != null)
                {
                    _server.Dispose();
                    _server = null;
                }
            }
            catch { }

            _initialized = false;
            base.Dispose();
        }
    }
}
