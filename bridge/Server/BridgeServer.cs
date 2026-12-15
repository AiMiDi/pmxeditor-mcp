using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using PmxAgentBridge.Core;

namespace PmxAgentBridge.Server
{
    public sealed class OperationActivityRecord
    {
        public string Operation { get; }
        public bool Ok { get; }
        public string ErrorCode { get; }
        public double DurationMs { get; }
        public DateTime CompletedUtc { get; }

        public OperationActivityRecord(string operation, bool ok, string errorCode, double durationMs, DateTime completedUtc)
        {
            Operation = operation ?? "";
            Ok = ok;
            ErrorCode = errorCode;
            DurationMs = durationMs;
            CompletedUtc = completedUtc;
        }
    }

    public sealed class BridgeActivitySnapshot
    {
        public bool IsRunning { get; }
        public int Port { get; }
        public int Pid { get; }
        public long TotalRequests { get; }
        public long OperationRequests { get; }
        public long FailedRequests { get; }
        public int InFlightCount { get; }
        public string CurrentOperation { get; }
        public string LastOperation { get; }
        public bool LastOk { get; }
        public string LastErrorCode { get; }
        public double LastDurationMs { get; }
        public DateTime? LastActivityUtc { get; }
        public DateTime? LastOperationUtc { get; }
        public DateTime? LastClientPingUtc { get; }
        public OperationActivityRecord[] RecentOperations { get; }

        public BridgeActivitySnapshot(
            bool isRunning,
            int port,
            int pid,
            long totalRequests,
            long operationRequests,
            long failedRequests,
            int inFlightCount,
            string currentOperation,
            string lastOperation,
            bool lastOk,
            string lastErrorCode,
            double lastDurationMs,
            DateTime? lastActivityUtc,
            DateTime? lastOperationUtc,
            DateTime? lastClientPingUtc,
            OperationActivityRecord[] recentOperations)
        {
            IsRunning = isRunning;
            Port = port;
            Pid = pid;
            TotalRequests = totalRequests;
            OperationRequests = operationRequests;
            FailedRequests = failedRequests;
            InFlightCount = inFlightCount;
            CurrentOperation = currentOperation;
            LastOperation = lastOperation;
            LastOk = lastOk;
            LastErrorCode = lastErrorCode;
            LastDurationMs = lastDurationMs;
            LastActivityUtc = lastActivityUtc;
            LastOperationUtc = lastOperationUtc;
            LastClientPingUtc = lastClientPingUtc;
            RecentOperations = recentOperations ?? new OperationActivityRecord[0];
        }
    }

    public sealed class BridgeServer : IDisposable
    {
        public const int DefaultPortStart = 19840;
        public const int DefaultPortEnd = 19859;
        private const int MaxRecentOperations = 5;

        private readonly OperationRouter _router;
        private readonly string _peVersion;
        private readonly object _stateLock = new object();
        private readonly object _telemetryLock = new object();
        private readonly LinkedList<string> _recentLogs = new LinkedList<string>();
        private readonly List<string> _inFlightOps = new List<string>();
        private readonly List<OperationActivityRecord> _recentOperations = new List<OperationActivityRecord>(MaxRecentOperations);
        private const int MaxLogEntries = 200;

        private HttpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private volatile int _port;
        private long _totalRequests;
        private long _operationRequests;
        private long _failedRequests;

        private int _inFlightCount;
        private string _currentOperation;
        private string _lastOperation;
        private bool _lastOk;
        private string _lastErrorCode;
        private double _lastDurationMs;
        private DateTime? _lastActivityUtc;
        private DateTime? _lastOperationUtc;
        private DateTime? _lastClientPingUtc;

        public int Port => _port;
        public int Pid { get; }
        public string Token { get; private set; }
        public bool AuthEnabled { get; private set; }
        public bool IsRunning => _running;
        public long TotalRequests => Interlocked.Read(ref _totalRequests);
        public long OperationRequests => Interlocked.Read(ref _operationRequests);
        public long FailedRequests => Interlocked.Read(ref _failedRequests);
        public string BaseUrl => _port > 0 ? "http://127.0.0.1:" + _port + "/" : "";
        public string DiscoveryDir { get; }
        public OperationRouter Router => _router;

        public event Action<string> LogAdded;
        public event Action<BridgeActivitySnapshot> ActivityChanged;

        public BridgeServer(OperationRouter router, string peVersion)
        {
            _router = router ?? throw new ArgumentNullException(nameof(router));
            _peVersion = peVersion ?? "";
            Pid = Process.GetCurrentProcess().Id;
            var envDiscovery = Environment.GetEnvironmentVariable("PMX_AGENT_DISCOVERY_DIR");
            DiscoveryDir = !string.IsNullOrWhiteSpace(envDiscovery)
                ? envDiscovery.Trim()
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PmxAgentBridge");

            ConfigureAuth();
            _router.OperationStarted += OnRouterOperationStarted;
            _router.OperationFinished += OnRouterOperationFinished;
        }

        private void ConfigureAuth()
        {
            var noAuth = Environment.GetEnvironmentVariable("PMX_AGENT_NO_AUTH");
            AuthEnabled = !(string.Equals(noAuth, "1", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(noAuth, "true", StringComparison.OrdinalIgnoreCase));

            var envToken = Environment.GetEnvironmentVariable("PMX_AGENT_TOKEN");
            Token = !string.IsNullOrWhiteSpace(envToken) ? envToken.Trim() : GenerateToken();
        }

        private static string GenerateToken()
        {
            var bytes = new byte[16];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            var sb = new StringBuilder(32);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        public void Start()
        {
            bool started = false;
            lock (_stateLock)
            {
                if (_running) return;

                var candidatePorts = BuildPortCandidates();
                Exception lastError = null;
                HttpListener boundListener = null;
                int boundPort = 0;

                foreach (int port in candidatePorts)
                {
                    var candidate = new HttpListener();
                    candidate.Prefixes.Add("http://127.0.0.1:" + port + "/");
                    try
                    {
                        candidate.Start();
                        boundListener = candidate;
                        boundPort = port;
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        try { candidate.Close(); } catch { }
                    }
                }

                if (boundListener == null)
                {
                    AppendLog("ERROR: Failed to bind loopback port: " + (lastError?.Message ?? "unknown"));
                    throw new InvalidOperationException("Could not bind PmxAgentBridge HttpListener.", lastError);
                }

                _listener = boundListener;
                _port = boundPort;
                _running = true;
                started = true;

                WriteDiscoveryFiles();

                _acceptThread = new Thread(AcceptLoop)
                {
                    Name = "PmxAgentBridge.HttpAccept",
                    IsBackground = true
                };
                _acceptThread.Start();

                AppendLog("Server listening on http://127.0.0.1:" + Port + "/ (domains=" + _router.HandlerCount + ", auth=" + (AuthEnabled ? "on" : "off") + ")");
            }

            if (started)
                NotifyActivityChanged();
        }

        public void Stop()
        {
            bool stopped = false;
            lock (_stateLock)
            {
                if (!_running) return;
                _running = false;
                stopped = true;
                try { _listener?.Stop(); } catch { }
                try { _listener?.Close(); } catch { }
                _listener = null;
                CleanupDiscoveryFiles();
                AppendLog("Server stopped.");
            }

            if (stopped)
                NotifyActivityChanged();
        }

        public void Restart()
        {
            Stop();
            Start();
        }

        public string[] GetRecentLogs()
        {
            lock (_recentLogs)
            {
                var arr = new string[_recentLogs.Count];
                _recentLogs.CopyTo(arr, 0);
                return arr;
            }
        }

        public void ClearLogs()
        {
            lock (_recentLogs)
                _recentLogs.Clear();
        }

        private List<int> BuildPortCandidates()
        {
            var ports = new List<int>();
            var envPort = Environment.GetEnvironmentVariable("PMX_AGENT_PORT");
            if (!string.IsNullOrWhiteSpace(envPort) &&
                int.TryParse(envPort.Trim(), out int requested) &&
                requested >= 1024 && requested <= 65535)
            {
                ports.Add(requested);
            }
            for (int p = DefaultPortStart; p <= DefaultPortEnd; p++)
            {
                if (!ports.Contains(p))
                    ports.Add(p);
            }
            return ports;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                HttpListenerContext ctx = null;
                try
                {
                    var listener = _listener;
                    if (listener == null || !listener.IsListening)
                        break;
                    ctx = listener.GetContext();
                }
                catch (HttpListenerException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (!_running) break;
                    continue;
                }

                if (ctx != null)
                {
                    ThreadPool.QueueUserWorkItem(HandleRequestSafe, ctx);
                }
            }
        }

        private void HandleRequestSafe(object state)
        {
            var http = (HttpListenerContext)state;
            try
            {
                HandleRequest(http);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedRequests);
                AppendLog("ERR unhandled: " + ex.Message);
                try
                {
                    WriteJsonResponse(http.Response, 500, new Dictionary<string, object>
                    {
                        ["ok"] = false,
                        ["error"] = new Dictionary<string, object>
                        {
                            ["code"] = "INTERNAL_ERROR",
                            ["message"] = ex.Message
                        }
                    });
                }
                catch { }
            }
        }

        private void HandleRequest(HttpListenerContext http)
        {
            var req = http.Request;
            var resp = http.Response;
            string method = req.HttpMethod?.ToUpperInvariant() ?? "GET";
            string path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            if (string.IsNullOrEmpty(path)) path = "/";

            AddCorsHeaders(resp);

            if (method == "OPTIONS")
            {
                resp.StatusCode = 204;
                resp.Close();
                return;
            }

            if (method == "GET" && (path == "/health" || path == "/"))
            {
                Interlocked.Increment(ref _totalRequests);
                RecordClientPing();
                int probeTimeoutMs = ParseHealthTimeoutMs(req.QueryString != null ? req.QueryString["timeoutMs"] : null);
                var health = _router.BuildHealthPayload(Port, probeTimeoutMs);
                WriteJsonResponse(resp, 200, health);
                return;
            }

            if (method == "POST" && (path == "/rpc" || path == "/batch"))
            {
                Interlocked.Increment(ref _totalRequests);

                if (AuthEnabled && !IsAuthorized(req))
                {
                    Interlocked.Increment(ref _failedRequests);
                    RecordRejectedOperation(path == "/batch" ? "batch" : "rpc", "UNAUTHORIZED");
                    AppendLog("401 Unauthorized " + path);
                    WriteJsonResponse(resp, 401, new Dictionary<string, object>
                    {
                        ["ok"] = false,
                        ["error"] = new Dictionary<string, object>
                        {
                            ["code"] = "UNAUTHORIZED",
                            ["message"] = "Missing or invalid X-Pmx-Token header."
                        }
                    });
                    return;
                }

                string body;
                using (var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8))
                    body = reader.ReadToEnd();

                Dictionary<string, object> payload;
                try
                {
                    payload = JsonCodec.DeserializeObject(body);
                }
                catch (BridgeException be)
                {
                    Interlocked.Increment(ref _failedRequests);
                    RecordRejectedOperation(path == "/batch" ? "batch" : "rpc", be.Code);
                    WriteJsonResponse(resp, 400, new Dictionary<string, object>
                    {
                        ["ok"] = false,
                        ["error"] = new Dictionary<string, object>
                        {
                            ["code"] = be.Code,
                            ["message"] = be.Message
                        }
                    });
                    return;
                }

                var result = (path == "/batch")
                    ? _router.ExecuteBatch(payload, Port)
                    : _router.ExecuteRpc(payload, Port);

                bool ok = result.TryGetValue("ok", out object okObj) && okObj is bool b && b;
                if (!ok)
                    Interlocked.Increment(ref _failedRequests);

                string opLabel = path == "/batch"
                    ? "batch"
                    : (payload.TryGetValue("op", out object opVal) ? Convert.ToString(opVal) : "rpc");
                AppendLog((ok ? "OK  " : "ERR ") + opLabel);

                WriteJsonResponse(resp, 200, result);
                return;
            }

            WriteJsonResponse(resp, 404, new Dictionary<string, object>
            {
                ["ok"] = false,
                ["error"] = new Dictionary<string, object>
                {
                    ["code"] = "NOT_FOUND",
                    ["message"] = "Unknown endpoint: " + method + " " + path
                }
            });
        }

        private bool IsAuthorized(HttpListenerRequest req)
        {
            string headerToken = req.Headers["X-Pmx-Token"];
            if (!string.IsNullOrEmpty(headerToken) && FixedTimeEquals(headerToken.Trim(), Token))
                return true;

            string auth = req.Headers["Authorization"];
            if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var bearer = auth.Substring(7).Trim();
                if (FixedTimeEquals(bearer, Token))
                    return true;
            }
            return false;
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static void AddCorsHeaders(HttpListenerResponse resp)
        {
            resp.Headers["Access-Control-Allow-Origin"] = "http://127.0.0.1";
            resp.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-Pmx-Token, Authorization";
            resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        }

        private static void WriteJsonResponse(HttpListenerResponse resp, int statusCode, object payload)
        {
            string json = JsonCodec.Serialize(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            resp.StatusCode = statusCode;
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentEncoding = Encoding.UTF8;
            resp.ContentLength64 = bytes.Length;
            using (var output = resp.OutputStream)
                output.Write(bytes, 0, bytes.Length);
        }

        private static int ParseHealthTimeoutMs(string raw)
        {
            const int defaultTimeoutMs = 2500;
            if (string.IsNullOrWhiteSpace(raw))
                return defaultTimeoutMs;
            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                return Math.Max(200, Math.Min(10000, parsed));
            return defaultTimeoutMs;
        }

        private void WriteDiscoveryFiles()
        {
            try
            {
                int pid = Process.GetCurrentProcess().Id;
                string exePath = "";
                try { exePath = Process.GetCurrentProcess().MainModule?.FileName ?? ""; } catch { }

                string instancesDir = Path.Combine(DiscoveryDir, "instances");
                Directory.CreateDirectory(instancesDir);

                SweepStaleInstanceFiles(instancesDir, pid);

                var info = new Dictionary<string, object>
                {
                    ["pid"] = pid,
                    ["port"] = Port,
                    ["token"] = AuthEnabled ? Token : "",
                    ["bridgeVersion"] = _router.BridgeVersion,
                    ["peVersion"] = _peVersion,
                    ["arch"] = Environment.Is64BitProcess ? "x64" : "x86",
                    ["exePath"] = exePath,
                    ["startedAt"] = _router.StartedAtUtc.ToString("o")
                };

                string json = JsonCodec.Serialize(info);

                WriteTextAtomic(Path.Combine(instancesDir, pid + ".json"), json);
                WriteTextAtomic(Path.Combine(DiscoveryDir, "instance.json"), json);
            }
            catch (Exception ex)
            {
                AppendLog("WARN discovery file write failed: " + ex.Message);
            }
        }

        private static void WriteTextAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var encoding = new UTF8Encoding(false);
            int currentPid = Process.GetCurrentProcess().Id;
            string tmp = path + ".tmp." + currentPid + "." + Guid.NewGuid().ToString("N");
            Exception lastError = null;

            try
            {
                File.WriteAllText(tmp, content, encoding);

                const int maxAttempts = 8;
                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            try
                            {
                                File.Replace(tmp, path, null, true);
                                return;
                            }
                            catch (FileNotFoundException)
                            {
                                // Target vanished between Exists and Replace; fall through to Move.
                            }
                        }

                        File.Move(tmp, path);
                        return;
                    }
                    catch (IOException ex)
                    {
                        lastError = ex;
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        lastError = ex;
                    }

                    if (attempt < maxAttempts)
                    {
                        if (!File.Exists(tmp))
                            File.WriteAllText(tmp, content, encoding);
                        Thread.Sleep(15 * attempt + (currentPid % 13));
                    }
                }

                throw new IOException("Atomic write failed for '" + path + "' after retries.", lastError);
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp))
                        File.Delete(tmp);
                }
                catch { }
            }
        }

        private void SweepStaleInstanceFiles(string instancesDir, int currentPid)
        {
            int removed = 0;
            try
            {
                if (!Directory.Exists(instancesDir))
                    return;

                foreach (string file in Directory.GetFiles(instancesDir, "*.json"))
                {
                    try
                    {
                        if (!TryReadInstanceEntry(file, out int filePid, out DateTime? startedAtUtc, out _, out bool ioLocked))
                        {
                            if (ioLocked)
                                continue;

                            // Corrupt/unparseable file: delete if filename is a dead PID (or not a valid live PID)
                            if (TryParsePidFromFilename(file, out int namePid) && namePid != currentPid && !IsProcessAlive(namePid, null))
                            {
                                TryDeleteFile(file);
                                removed++;
                            }
                            continue;
                        }

                        if (filePid == currentPid)
                            continue;

                        if (!IsProcessAlive(filePid, startedAtUtc))
                        {
                            if (TryDeleteFile(file))
                                removed++;
                        }
                    }
                    catch { }
                }

                // Also prune orphaned .tmp.* files older than 2 minutes
                PruneOrphanedTempFiles(instancesDir);
                PruneOrphanedTempFiles(DiscoveryDir);
            }
            catch { }

            if (removed > 0)
                AppendLog("Cleaned " + removed + " stale discovery instance file(s).");
        }

        private static void PruneOrphanedTempFiles(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                DateTime cutoff = DateTime.UtcNow.AddMinutes(-2);
                foreach (string tmp in Directory.GetFiles(dir, "*.tmp.*"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(tmp) < cutoff)
                            File.Delete(tmp);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private void CleanupDiscoveryFiles()
        {
            try
            {
                int currentPid = Process.GetCurrentProcess().Id;
                string instancesDir = Path.Combine(DiscoveryDir, "instances");
                string pidFile = Path.Combine(instancesDir, currentPid + ".json");
                TryDeleteFile(pidFile);

                string latestFile = Path.Combine(DiscoveryDir, "instance.json");
                if (!File.Exists(latestFile))
                    return;

                bool shouldUpdateLatest = false;
                if (TryReadInstanceEntry(latestFile, out int latestPid, out DateTime? latestStartedAtUtc, out _, out bool ioLocked))
                {
                    if (latestPid == currentPid || !IsProcessAlive(latestPid, latestStartedAtUtc))
                        shouldUpdateLatest = true;
                }
                else if (!ioLocked)
                {
                    shouldUpdateLatest = true;
                }

                if (!shouldUpdateLatest)
                    return;

                if (TryFindNewestAliveInstance(instancesDir, currentPid, out string bestJson, out int bestPid, out int bestPort))
                {
                    try
                    {
                        WriteTextAtomic(latestFile, bestJson);
                        AppendLog("Promoted live instance PID " + bestPid + " (port " + bestPort + ") to instance.json.");
                        return;
                    }
                    catch { }
                }

                TryDeleteFile(latestFile);
            }
            catch { }
        }

        private static bool TryFindNewestAliveInstance(
            string instancesDir,
            int excludePid,
            out string bestJson,
            out int bestPid,
            out int bestPort)
        {
            bestJson = null;
            bestPid = 0;
            bestPort = 0;

            if (!Directory.Exists(instancesDir))
                return false;

            DateTime bestTimestamp = DateTime.MinValue;
            DateTime bestFileWrite = DateTime.MinValue;

            foreach (string file in Directory.GetFiles(instancesDir, "*.json"))
            {
                try
                {
                    if (!TryReadInstanceEntry(file, out int candPid, out DateTime? startedAtUtc, out string rawJson, out bool ioLocked))
                        continue;

                    if (candPid == excludePid)
                        continue;

                    if (!IsProcessAlive(candPid, startedAtUtc))
                    {
                        TryDeleteFile(file);
                        continue;
                    }

                    DateTime fileWriteUtc = DateTime.MinValue;
                    try { fileWriteUtc = File.GetLastWriteTimeUtc(file); } catch { }
                    DateTime effectiveTs = startedAtUtc ?? fileWriteUtc;

                    bool isBetter = bestJson == null
                        || effectiveTs > bestTimestamp
                        || (effectiveTs == bestTimestamp && fileWriteUtc > bestFileWrite)
                        || (effectiveTs == bestTimestamp && fileWriteUtc == bestFileWrite && candPid > bestPid);

                    if (isBetter)
                    {
                        bestJson = rawJson;
                        bestPid = candPid;
                        bestTimestamp = effectiveTs;
                        bestFileWrite = fileWriteUtc;

                        try
                        {
                            var dict = JsonCodec.DeserializeObject(rawJson);
                            if (dict.TryGetValue("port", out object portObj))
                                JsonCodec.TryToInt(portObj, out bestPort);
                        }
                        catch { bestPort = 0; }
                    }
                }
                catch { }
            }

            return bestJson != null;
        }

        private static bool TryReadInstanceEntry(
            string path,
            out int pid,
            out DateTime? startedAtUtc,
            out string rawJson,
            out bool ioLocked)
        {
            pid = 0;
            startedAtUtc = null;
            rawJson = null;
            ioLocked = false;

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    rawJson = File.ReadAllText(path, Encoding.UTF8);
                    ioLocked = false;
                    break;
                }
                catch (FileNotFoundException)
                {
                    return false;
                }
                catch (IOException)
                {
                    ioLocked = true;
                    if (attempt < 3) Thread.Sleep(15 * attempt);
                }
                catch (UnauthorizedAccessException)
                {
                    ioLocked = true;
                    if (attempt < 3) Thread.Sleep(15 * attempt);
                }
                catch
                {
                    return false;
                }
            }

            if (ioLocked || string.IsNullOrWhiteSpace(rawJson))
                return false;

            try
            {
                var dict = JsonCodec.DeserializeObject(rawJson);
                if (dict == null)
                    return false;

                if (!dict.TryGetValue("pid", out object pidObj) || !JsonCodec.TryToInt(pidObj, out pid) || pid <= 0)
                {
                    if (!TryParsePidFromFilename(path, out pid))
                        return false;
                }

                if (dict.TryGetValue("startedAt", out object startedObj) && startedObj is string startedStr && !string.IsNullOrWhiteSpace(startedStr))
                {
                    if (DateTime.TryParse(startedStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed))
                        startedAtUtc = parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryParsePidFromFilename(string path, out int pid)
        {
            pid = 0;
            string name = Path.GetFileNameWithoutExtension(path);
            return !string.IsNullOrEmpty(name) &&
                   int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) &&
                   pid > 0;
        }

        private static bool IsProcessAlive(int pid, DateTime? recordedStartedAtUtc)
        {
            if (pid <= 0) return false;
            if (pid == Process.GetCurrentProcess().Id) return true;

            try
            {
                using (var proc = Process.GetProcessById(pid))
                {
                    try
                    {
                        if (proc.HasExited)
                            return false;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                    catch (Win32Exception)
                    {
                        // Cross-bitness or elevated process: process exists even if handle query is restricted.
                        return true;
                    }

                    if (recordedStartedAtUtc.HasValue)
                    {
                        try
                        {
                            // Guard against OS PID reuse after an earlier PE instance crashed.
                            if (proc.StartTime.ToUniversalTime() > recordedStartedAtUtc.Value.AddSeconds(30))
                                return false;
                        }
                        catch { }
                    }

                    return true;
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public BridgeActivitySnapshot GetActivitySnapshot()
        {
            lock (_telemetryLock)
            {
                return new BridgeActivitySnapshot(
                    isRunning: _running,
                    port: _port,
                    pid: Pid,
                    totalRequests: Interlocked.Read(ref _totalRequests),
                    operationRequests: Interlocked.Read(ref _operationRequests),
                    failedRequests: Interlocked.Read(ref _failedRequests),
                    inFlightCount: _inFlightCount,
                    currentOperation: _currentOperation,
                    lastOperation: _lastOperation,
                    lastOk: _lastOk,
                    lastErrorCode: _lastErrorCode,
                    lastDurationMs: _lastDurationMs,
                    lastActivityUtc: _lastActivityUtc,
                    lastOperationUtc: _lastOperationUtc,
                    lastClientPingUtc: _lastClientPingUtc,
                    recentOperations: _recentOperations.ToArray());
            }
        }

        private void RecordClientPing()
        {
            DateTime now = DateTime.UtcNow;
            lock (_telemetryLock)
            {
                _lastClientPingUtc = now;
                _lastActivityUtc = now;
            }
            NotifyActivityChanged();
        }

        private void RecordRejectedOperation(string opName, string errorCode)
        {
            DateTime now = DateTime.UtcNow;
            Interlocked.Increment(ref _operationRequests);
            lock (_telemetryLock)
            {
                _lastOperation = opName ?? "rpc";
                _lastOk = false;
                _lastErrorCode = string.IsNullOrWhiteSpace(errorCode) ? "ERROR" : errorCode;
                _lastDurationMs = 0;
                _lastActivityUtc = now;
                _lastOperationUtc = now;
                _lastClientPingUtc = now;
                PushRecentOperationLocked(new OperationActivityRecord(_lastOperation, false, _lastErrorCode, 0, now));
            }
            NotifyActivityChanged();
        }

        private void OnRouterOperationStarted(string opName)
        {
            string label = string.IsNullOrWhiteSpace(opName) ? "rpc" : opName.Trim();
            DateTime now = DateTime.UtcNow;
            lock (_telemetryLock)
            {
                _inFlightCount++;
                _inFlightOps.Add(label);
                _currentOperation = label;
                _lastActivityUtc = now;
                _lastClientPingUtc = now;
            }
            NotifyActivityChanged();
        }

        private void OnRouterOperationFinished(string opName, bool ok, string errorCode, double durationMs)
        {
            string label = string.IsNullOrWhiteSpace(opName) ? "rpc" : opName.Trim();
            DateTime now = DateTime.UtcNow;
            Interlocked.Increment(ref _operationRequests);
            lock (_telemetryLock)
            {
                if (_inFlightCount > 0)
                    _inFlightCount--;

                int removeIdx = -1;
                for (int i = _inFlightOps.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_inFlightOps[i], label, StringComparison.OrdinalIgnoreCase))
                    {
                        removeIdx = i;
                        break;
                    }
                }
                if (removeIdx >= 0)
                    _inFlightOps.RemoveAt(removeIdx);
                else if (_inFlightOps.Count > 0)
                    _inFlightOps.RemoveAt(_inFlightOps.Count - 1);

                _currentOperation = _inFlightOps.Count > 0 ? _inFlightOps[_inFlightOps.Count - 1] : null;
                _lastOperation = label;
                _lastOk = ok;
                _lastErrorCode = ok ? null : (string.IsNullOrWhiteSpace(errorCode) ? "ERROR" : errorCode);
                _lastDurationMs = durationMs;
                _lastActivityUtc = now;
                _lastOperationUtc = now;
                _lastClientPingUtc = now;
                PushRecentOperationLocked(new OperationActivityRecord(label, ok, _lastErrorCode, durationMs, now));
            }
            NotifyActivityChanged();
        }

        private void PushRecentOperationLocked(OperationActivityRecord record)
        {
            _recentOperations.Insert(0, record);
            while (_recentOperations.Count > MaxRecentOperations)
                _recentOperations.RemoveAt(_recentOperations.Count - 1);
        }

        private void NotifyActivityChanged()
        {
            var handler = ActivityChanged;
            if (handler == null) return;
            try
            {
                var snapshot = GetActivitySnapshot();
                handler.Invoke(snapshot);
            }
            catch { }
        }

        private void AppendLog(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            lock (_recentLogs)
            {
                _recentLogs.AddLast(line);
                while (_recentLogs.Count > MaxLogEntries)
                    _recentLogs.RemoveFirst();
            }
            try { LogAdded?.Invoke(line); } catch { }
        }

        public void Dispose()
        {
            try
            {
                _router.OperationStarted -= OnRouterOperationStarted;
                _router.OperationFinished -= OnRouterOperationFinished;
            }
            catch { }
            Stop();
        }
    }
}
