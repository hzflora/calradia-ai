using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CalradiaAI.GameBridge
{
    public enum CompanionLifecycleState
    {
        Idle,
        Checking,
        Starting,
        RunningExternal,
        RunningManaged,
        PortOccupiedByOtherService,
        MissingExecutable,
        StartFailed,
        Stopped
    }

    public sealed class CompanionHealthProbeResult
    {
        public bool IsReachable { get; }
        public bool IsCalradiaCompanion { get; }
        public string Version { get; }
        public string RawError { get; }

        public CompanionHealthProbeResult(
            bool isReachable,
            bool isCalradiaCompanion,
            string version = "",
            string rawError = "")
        {
            IsReachable = isReachable;
            IsCalradiaCompanion = isCalradiaCompanion;
            Version = version ?? string.Empty;
            RawError = rawError ?? string.Empty;
        }
    }

    public interface ICompanionProcessHandle : IDisposable
    {
        int ProcessId { get; }
        bool HasExited { get; }
        void TryTerminate();
    }

    internal sealed class SystemCompanionProcessHandle : ICompanionProcessHandle
    {
        private readonly Process _process;

        public SystemCompanionProcessHandle(Process process)
        {
            _process = process ?? throw new ArgumentNullException(nameof(process));
        }

        public int ProcessId
        {
            get
            {
                try { return _process.Id; }
                catch { return -1; }
            }
        }

        public bool HasExited
        {
            get
            {
                try { return _process.HasExited; }
                catch { return true; }
            }
        }

        public void TryTerminate()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill();
                    _process.WaitForExit(3000);
                }
            }
            catch
            {
                // Shutdown must never throw.
            }
        }

        public void Dispose()
        {
            try { _process.Dispose(); }
            catch { }
        }
    }

    /// <summary>
    /// Automatically detects or launches the self-contained <c>CalradiaAI.Companion.exe</c>
    /// relative to the installed Bannerlord module directory without blocking the game main thread
    /// and without opening a console window.
    /// Shuts down ONLY a companion process that this manager itself launched.
    /// </summary>
    internal sealed class CompanionProcessManager : IDisposable
    {
        public const string CompanionDirectoryName = "Companion";
        public const string CompanionExecutableName = "CalradiaAI.Companion.exe";
        public const string DefaultHealthEndpoint = "http://127.0.0.1:5187/api/health";

        private readonly object _gate = new object();
        private readonly string _executablePath;
        private readonly Func<CancellationToken, Task<CompanionHealthProbeResult>> _healthProbe;
        private readonly Func<string, ICompanionProcessHandle> _processStarter;
        private readonly Func<string, bool> _fileExistsCheck;
        private readonly GameBridgeLogger _logger;
        private readonly int _startupTimeoutMs;
        private readonly int _pollIntervalMs;
        private readonly HttpClient _ownedHttpClient;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();

        private Task<CompanionLifecycleState> _inFlightEnsureTask;
        private ICompanionProcessHandle _ownedProcess;
        private CompanionLifecycleState _state = CompanionLifecycleState.Idle;
        private string _statusMessageTr = "CalradiaAI arka plan servisi kontrol ediliyor…";
        private bool _startedByGameBridge;
        private bool _disposed;

        public CompanionLifecycleState State
        {
            get { lock (_gate) { return _state; } }
        }

        public bool StartedByGameBridge
        {
            get { lock (_gate) { return _startedByGameBridge; } }
        }

        public string StatusMessageTr
        {
            get { lock (_gate) { return _statusMessageTr; } }
        }

        public string ExecutablePath => _executablePath;

        public CompanionProcessManager(
            string companionExecutablePath = null,
            Func<CancellationToken, Task<CompanionHealthProbeResult>> healthProbe = null,
            Func<string, ICompanionProcessHandle> processStarter = null,
            Func<string, bool> fileExistsCheck = null,
            GameBridgeLogger logger = null,
            int startupTimeoutMs = 15000,
            int pollIntervalMs = 250)
        {
            _executablePath = string.IsNullOrWhiteSpace(companionExecutablePath)
                ? ResolveDefaultExecutablePath()
                : companionExecutablePath.Trim();
            _logger = logger;
            _startupTimeoutMs = Math.Max(500, startupTimeoutMs);
            _pollIntervalMs = Math.Max(25, pollIntervalMs);
            _fileExistsCheck = fileExistsCheck ?? File.Exists;
            _processStarter = processStarter ?? StartHiddenCompanionProcess;

            if (healthProbe != null)
            {
                _healthProbe = healthProbe;
            }
            else
            {
                _ownedHttpClient = new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(2)
                };
                _healthProbe = ct => ProbeLoopbackHealthAsync(_ownedHttpClient, ct);
            }
        }

        public static string ResolveDefaultExecutablePath(string assemblyLocation = null)
        {
            try
            {
                var location = string.IsNullOrWhiteSpace(assemblyLocation)
                    ? typeof(CompanionProcessManager).Assembly.Location
                    : assemblyLocation;

                if (string.IsNullOrWhiteSpace(location))
                {
                    return string.Empty;
                }

                var dllDir = Path.GetDirectoryName(location);
                if (string.IsNullOrWhiteSpace(dllDir))
                {
                    return string.Empty;
                }

                // Standard Bannerlord layout:
                // Modules\CalradiaAI.GameBridge\bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll
                // -> Modules\CalradiaAI.GameBridge\Companion\CalradiaAI.Companion.exe
                var moduleRoot = Path.GetFullPath(Path.Combine(dllDir, "..", ".."));
                var standardPath = Path.Combine(moduleRoot, CompanionDirectoryName, CompanionExecutableName);
                if (File.Exists(standardPath))
                {
                    return standardPath;
                }

                var siblingPath = Path.Combine(dllDir, CompanionDirectoryName, CompanionExecutableName);
                if (File.Exists(siblingPath))
                {
                    return siblingPath;
                }

                return standardPath;
            }
            catch
            {
                return string.Empty;
            }
        }

        public void StartBackgroundEnsure()
        {
            if (_disposed)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await EnsureRunningAsync(_disposeCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Never crash background lifecycle task.
                }
            });
        }

        public Task<CompanionLifecycleState> EnsureRunningAsync(CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return Task.FromResult(CompanionLifecycleState.Stopped);
                }

                if (_state == CompanionLifecycleState.RunningExternal)
                {
                    return Task.FromResult(CompanionLifecycleState.RunningExternal);
                }

                if (_state == CompanionLifecycleState.RunningManaged && _ownedProcess != null && !_ownedProcess.HasExited)
                {
                    return Task.FromResult(CompanionLifecycleState.RunningManaged);
                }

                if (_inFlightEnsureTask != null && !_inFlightEnsureTask.IsCompleted)
                {
                    return _inFlightEnsureTask;
                }

                _state = CompanionLifecycleState.Checking;
                _statusMessageTr = "CalradiaAI arka plan servisi kontrol ediliyor…";
                _inFlightEnsureTask = EnsureRunningCoreAsync(cancellationToken);
                return _inFlightEnsureTask;
            }
        }

        private async Task<CompanionLifecycleState> EnsureRunningCoreAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken))
            {
                var ct = linked.Token;

                // 1. Check whether companion is already listening on 127.0.0.1:5187.
                var initialProbe = await SafeProbeAsync(ct).ConfigureAwait(false);
                if (initialProbe.IsReachable)
                {
                    if (initialProbe.IsCalradiaCompanion)
                    {
                        SetState(
                            CompanionLifecycleState.RunningExternal,
                            "CalradiaAI arka plan servisi zaten çalışıyor.",
                            startedByGameBridge: false);
                        _logger?.Info("Mevcut CalradiaAI arka plan servisi algılandı (v" + initialProbe.Version + "); yeniden kullanılıyor.");
                        return CompanionLifecycleState.RunningExternal;
                    }

                    SetState(
                        CompanionLifecycleState.PortOccupiedByOtherService,
                        "127.0.0.1:5187 portu başka bir uygulama tarafından kullanılıyor. Çakışan uygulamayı kapatıp Bannerlord'u yeniden başlat.",
                        startedByGameBridge: false);
                    _logger?.Warn("127.0.0.1:5187 portu başka bir servis tarafından kullanılıyor; CalradiaAI.Companion başlatılamadı.");
                    return CompanionLifecycleState.PortOccupiedByOtherService;
                }

                // 2. Verify packaged companion executable exists.
                if (string.IsNullOrWhiteSpace(_executablePath) || !_fileExistsCheck(_executablePath))
                {
                    SetState(
                        CompanionLifecycleState.MissingExecutable,
                        "CalradiaAI.Companion.exe bulunamadı. Mod klasöründeki Companion dosyalarının eksiksiz kurulduğundan emin ol.",
                        startedByGameBridge: false);
                    _logger?.Warn("CalradiaAI.Companion.exe bulunamadı: " + _executablePath);
                    return CompanionLifecycleState.MissingExecutable;
                }

                // 3. Launch hidden self-contained companion process.
                SetState(
                    CompanionLifecycleState.Starting,
                    "CalradiaAI arka plan servisi başlatılıyor…",
                    startedByGameBridge: false);

                ICompanionProcessHandle process;
                try
                {
                    process = _processStarter(_executablePath);
                    if (process == null)
                    {
                        throw new InvalidOperationException("Companion process handle is null.");
                    }
                }
                catch (Exception ex)
                {
                    SetState(
                        CompanionLifecycleState.StartFailed,
                        "CalradiaAI arka plan servisi başlatılamadı: " + ex.Message,
                        startedByGameBridge: false);
                    _logger?.Error("CalradiaAI.Companion.exe başlatılamadı.", ex);
                    return CompanionLifecycleState.StartFailed;
                }

                lock (_gate)
                {
                    if (_disposed)
                    {
                        process.TryTerminate();
                        process.Dispose();
                        return CompanionLifecycleState.Stopped;
                    }

                    _ownedProcess = process;
                    _startedByGameBridge = true;
                }

                _logger?.Info("CalradiaAI.Companion.exe arka planda başlatıldı. PID=" + process.ProcessId);

                // 4. Poll health asynchronously until ready or timeout.
                var deadline = Stopwatch.StartNew();
                while (deadline.ElapsedMilliseconds < _startupTimeoutMs && !ct.IsCancellationRequested)
                {
                    if (process.HasExited)
                    {
                        SetState(
                            CompanionLifecycleState.StartFailed,
                            "CalradiaAI arka plan servisi başlatılamadı (beklenmedik şekilde kapandı). 5187 portunun boş olduğunu kontrol et.",
                            startedByGameBridge: true);
                        _logger?.Warn("CalradiaAI.Companion.exe başlatıldıktan hemen sonra kapandı.");
                        return CompanionLifecycleState.StartFailed;
                    }

                    var probe = await SafeProbeAsync(ct).ConfigureAwait(false);
                    if (probe.IsReachable && probe.IsCalradiaCompanion)
                    {
                        SetState(
                            CompanionLifecycleState.RunningManaged,
                            "CalradiaAI arka plan servisi hazır.",
                            startedByGameBridge: true);
                        _logger?.Info("CalradiaAI.Companion.exe hazır (v" + probe.Version + ", " + deadline.ElapsedMilliseconds + " ms).");
                        return CompanionLifecycleState.RunningManaged;
                    }

                    try
                    {
                        await Task.Delay(_pollIntervalMs, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }

                SetState(
                    CompanionLifecycleState.StartFailed,
                    "CalradiaAI arka plan servisi zamanında yanıt vermedi (127.0.0.1:5187).",
                    startedByGameBridge: true);
                _logger?.Warn("CalradiaAI.Companion.exe " + _startupTimeoutMs + " ms içinde /api/health yanıtı vermedi.");
                return CompanionLifecycleState.StartFailed;
            }
        }

        private async Task<CompanionHealthProbeResult> SafeProbeAsync(CancellationToken ct)
        {
            try
            {
                return await _healthProbe(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new CompanionHealthProbeResult(false, false, string.Empty, ex.Message);
            }
        }

        private void SetState(CompanionLifecycleState state, string messageTr, bool startedByGameBridge)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _state = state;
                _statusMessageTr = messageTr ?? string.Empty;
                _startedByGameBridge = startedByGameBridge;
            }
        }

        private static async Task<CompanionHealthProbeResult> ProbeLoopbackHealthAsync(HttpClient http, CancellationToken ct)
        {
            try
            {
                using (var response = await http.GetAsync(DefaultHealthEndpoint, ct).ConfigureAwait(false))
                {
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        return new CompanionHealthProbeResult(true, false, string.Empty, "HTTP " + (int)response.StatusCode);
                    }

                    var fields = SimpleJsonObjectParser.ParseFlatObject(body);
                    object serviceObj;
                    object statusObj;
                    object versionObj;
                    fields.TryGetValue("service", out serviceObj);
                    fields.TryGetValue("status", out statusObj);
                    fields.TryGetValue("version", out versionObj);

                    var service = serviceObj as string;
                    var status = statusObj as string;
                    var version = versionObj as string;

                    var isCalradia =
                        string.Equals(service, "CalradiaAI.Web", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase);

                    return new CompanionHealthProbeResult(true, isCalradia, version ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                return new CompanionHealthProbeResult(false, false, string.Empty, ex.Message);
            }
        }

        private static ICompanionProcessHandle StartHiddenCompanionProcess(string executablePath)
        {
            var workingDirectory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory;
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            var proc = Process.Start(startInfo);
            if (proc == null)
            {
                throw new InvalidOperationException("Process.Start returned null.");
            }

            return new SystemCompanionProcessHandle(proc);
        }

        public void Dispose()
        {
            ICompanionProcessHandle processToStop = null;
            bool shouldStop = false;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _state = CompanionLifecycleState.Stopped;
                shouldStop = _startedByGameBridge;
                processToStop = _ownedProcess;
                _ownedProcess = null;
            }

            try { _disposeCts.Cancel(); } catch { }
            try { _disposeCts.Dispose(); } catch { }

            if (shouldStop && processToStop != null)
            {
                _logger?.Info("GameBridge tarafından başlatılan CalradiaAI.Companion.exe kapatılıyor. PID=" + processToStop.ProcessId);
                processToStop.TryTerminate();
                processToStop.Dispose();
            }

            if (_ownedHttpClient != null)
            {
                try { _ownedHttpClient.Dispose(); } catch { }
            }
        }
    }
}
