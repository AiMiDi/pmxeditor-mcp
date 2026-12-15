using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using PmxAgentBridge.Core;

namespace PmxAgentBridge.Server
{
    public sealed class UiDispatcher
    {
        private readonly Form _mainForm;

        public UiDispatcher(Form mainForm)
        {
            _mainForm = mainForm;
        }

        public Form MainForm => _mainForm;

        public bool IsAvailable => _mainForm != null && !_mainForm.IsDisposed && _mainForm.IsHandleCreated;

        public bool IsUiThread => _mainForm != null && !_mainForm.IsDisposed && !_mainForm.InvokeRequired;

        public void RunOnUi(Action action, int timeoutMs = 15000)
        {
            if (action == null) return;
            RunOnUi<object>(() =>
            {
                action();
                return null;
            }, timeoutMs);
        }

        public T RunOnUi<T>(Func<T> func, int timeoutMs = 15000)
        {
            if (func == null) throw new ArgumentNullException(nameof(func));
            if (_mainForm == null || _mainForm.IsDisposed)
                throw new BridgeException("UI_UNAVAILABLE", "PmxEditor main form is not available or has been disposed.");

            if (!_mainForm.InvokeRequired)
                return func();

            if (!_mainForm.IsHandleCreated)
                throw new BridgeException("UI_UNAVAILABLE", "PmxEditor main form handle is not yet created.");

            T result = default(T);
            Exception caught = null;
            bool timedOut = false;

            using (var done = new ManualResetEventSlim(false))
            {
                try
                {
                    _mainForm.BeginInvoke(new Action(() =>
                    {
                        if (Volatile.Read(ref timedOut))
                            return;
                        try
                        {
                            result = func();
                        }
                        catch (Exception ex)
                        {
                            caught = ex;
                        }
                        finally
                        {
                            try { done.Set(); } catch (ObjectDisposedException) { }
                        }
                    }));
                }
                catch (ObjectDisposedException)
                {
                    throw new BridgeException("UI_UNAVAILABLE", "PmxEditor main form was disposed during UI dispatch.");
                }
                catch (InvalidOperationException ex)
                {
                    throw new BridgeException("UI_UNAVAILABLE", "Failed to marshal to UI thread: " + ex.Message);
                }

                int effectiveTimeout = timeoutMs <= 0 ? 15000 : timeoutMs;
                if (!done.Wait(effectiveTimeout))
                {
                    Volatile.Write(ref timedOut, true);
                    throw new BridgeException(
                        "UI_TIMEOUT",
                        "UI thread did not respond within " + effectiveTimeout + "ms (a modal dialog or busy operation may be blocking PmxEditor).");
                }
            }

            if (caught != null)
            {
                ExceptionDispatchInfo.Capture(caught).Throw();
            }

            return result;
        }

        public void BeginOnUi(Action action)
        {
            if (action == null) return;
            if (_mainForm == null || _mainForm.IsDisposed || !_mainForm.IsHandleCreated)
                throw new BridgeException("UI_UNAVAILABLE", "PmxEditor main form is not available.");

            _mainForm.BeginInvoke(new Action(() =>
            {
                try
                {
                    action();
                }
                catch
                {
                    // Prevent unhandled async exception from crashing PmxEditor UI loop
                }
            }));
        }
    }
}
