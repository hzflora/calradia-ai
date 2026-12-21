using CalradiaAI.GameBridge;

internal static class CompanionLifecycleAndMaskedUiTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("v0.5.1.0 CompanionProcessManager: mevcut servisi yeniden kullanır ve çıkışta kapatmaz", CheckReuseExternalCompanionDoesNotTerminate);
        yield return ("v0.5.1.0 CompanionProcessManager: 5187 port çakışması ve eksik exe durumlarını Türkçe raporlar", CheckPortOccupiedAndMissingExeDiagnostics);
        yield return ("v0.5.1.0 CompanionProcessManager: tek seferlik otomatik başlatma, sağlık bekleme ve yalnızca kendi sürecini kapatma", CheckAutoLaunchSingleFlightAndOwnedShutdown);
        yield return ("v0.5.1.0 CalradiaAISettingsOverlay.xml: maskeli API anahtarı girişi (IsObfuscationEnabled=true) ve yol çözümleme", CheckMaskedSettingsPrefabAndExePathResolution);
    }

    private static void CheckReuseExternalCompanionDoesNotTerminate()
    {
        var launchCount = 0;
        using var mgr = new CompanionProcessManager(
            companionExecutablePath: @"C:\Fake\Companion\CalradiaAI.Companion.exe",
            healthProbe: _ => Task.FromResult(new CompanionHealthProbeResult(true, true, "0.5.1.0")),
            processStarter: _ => { launchCount++; return new FakeProcessHandle(999); },
            fileExistsCheck: _ => true);

        var state = mgr.EnsureRunningAsync().GetAwaiter().GetResult();
        Require(state == CompanionLifecycleState.RunningExternal, "External running companion must yield RunningExternal.");
        Require(!mgr.StartedByGameBridge, "StartedByGameBridge must be false for external companion.");
        Require(launchCount == 0, "External companion must not trigger a duplicate launch.");
    }

    private static void CheckPortOccupiedAndMissingExeDiagnostics()
    {
        var launchCount = 0;
        using (var portBusy = new CompanionProcessManager(
            companionExecutablePath: @"C:\Fake\Companion\CalradiaAI.Companion.exe",
            healthProbe: _ => Task.FromResult(new CompanionHealthProbeResult(true, false, "", "HTTP 200 other")),
            processStarter: _ => { launchCount++; return new FakeProcessHandle(100); },
            fileExistsCheck: _ => true))
        {
            var state = portBusy.EnsureRunningAsync().GetAwaiter().GetResult();
            Require(state == CompanionLifecycleState.PortOccupiedByOtherService, "Non-CalradiaAI service on 5187 must report PortOccupiedByOtherService.");
            Require(portBusy.StatusMessageTr.Contains("5187", StringComparison.Ordinal), "Turkish diagnostic must mention port 5187.");
            Require(launchCount == 0, "Must not launch companion when port 5187 is occupied.");
        }

        using (var missingExe = new CompanionProcessManager(
            companionExecutablePath: @"C:\Missing\Companion\CalradiaAI.Companion.exe",
            healthProbe: _ => Task.FromResult(new CompanionHealthProbeResult(false, false)),
            processStarter: _ => { launchCount++; return new FakeProcessHandle(101); },
            fileExistsCheck: _ => false))
        {
            var state = missingExe.EnsureRunningAsync().GetAwaiter().GetResult();
            Require(state == CompanionLifecycleState.MissingExecutable, "Missing executable must report MissingExecutable.");
            Require(missingExe.StatusMessageTr.Contains("CalradiaAI.Companion.exe", StringComparison.Ordinal), "Diagnostic must mention CalradiaAI.Companion.exe.");
            Require(launchCount == 0, "Must not call starter when executable is missing.");
        }
    }

    private static void CheckAutoLaunchSingleFlightAndOwnedShutdown()
    {
        var launchCount = 0;
        var probeCount = 0;
        FakeProcessHandle spawned = null;

        var mgr = new CompanionProcessManager(
            companionExecutablePath: @"C:\Game\Modules\CalradiaAI.GameBridge\Companion\CalradiaAI.Companion.exe",
            healthProbe: async _ =>
            {
                var n = Interlocked.Increment(ref probeCount);
                await Task.Delay(20);
                // First probe: not running; second+ probe: healthy!
                return n >= 2
                    ? new CompanionHealthProbeResult(true, true, "0.5.1.0")
                    : new CompanionHealthProbeResult(false, false);
            },
            processStarter: _ =>
            {
                Interlocked.Increment(ref launchCount);
                spawned = new FakeProcessHandle(4242);
                return spawned;
            },
            fileExistsCheck: _ => true,
            startupTimeoutMs: 5000,
            pollIntervalMs: 30);

        // Concurrent EnsureRunningAsync calls must share one single-flight launch!
        var t1 = mgr.EnsureRunningAsync();
        var t2 = mgr.EnsureRunningAsync();
        var states = Task.WhenAll(t1, t2).GetAwaiter().GetResult();

        Require(states[0] == CompanionLifecycleState.RunningManaged && states[1] == CompanionLifecycleState.RunningManaged,
            "Auto-launched companion must reach RunningManaged.");
        Require(launchCount == 1, "Single-flight guard must prevent duplicate companion launches.");
        Require(mgr.StartedByGameBridge, "StartedByGameBridge must be true when launched by manager.");
        Require(spawned != null && !spawned.Terminated, "Owned process must remain running before Dispose.");

        mgr.Dispose();
        Require(spawned!.Terminated, "Dispose must terminate the companion process owned by GameBridge.");
    }

    private static void CheckMaskedSettingsPrefabAndExePathResolution()
    {
        var resolved = CompanionProcessManager.ResolveDefaultExecutablePath(
            @"D:\Games\Bannerlord\Modules\CalradiaAI.GameBridge\bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll");
        var expectedEnd = Path.Combine("Modules", "CalradiaAI.GameBridge", "Companion", "CalradiaAI.Companion.exe");
        Require(resolved.EndsWith(expectedEnd, StringComparison.OrdinalIgnoreCase),
            "Unexpected companion executable resolution: " + resolved);

        var repoRoot = FindRepoRoot();
        var settingsXmlPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAISettingsOverlay.xml");
        var xml = File.ReadAllText(settingsXmlPath);
        Require(xml.Contains("IsObfuscationEnabled=\"true\"", StringComparison.Ordinal),
            "Settings prefab must mask Gemini API key input with IsObfuscationEnabled=\"true\".");
        Require(xml.Contains("RealText=\"@ApiKeyInput\"", StringComparison.Ordinal),
            "Settings prefab must bind masked input to @ApiKeyInput.");
        Require(xml.Contains("Command.Click=\"ExecuteSaveApiKey\"", StringComparison.Ordinal) &&
                xml.Contains("Command.Click=\"ExecuteTestApiKey\"", StringComparison.Ordinal) &&
                xml.Contains("Command.Click=\"ExecuteDeleteApiKey\"", StringComparison.Ordinal),
            "Settings prefab must wire Save, Test, and Delete API key commands.");
    }

    private sealed class FakeProcessHandle : ICompanionProcessHandle
    {
        public int ProcessId { get; }
        public bool HasExited { get; private set; }
        public bool Terminated { get; private set; }
        public FakeProcessHandle(int pid) => ProcessId = pid;
        public void TryTerminate() { Terminated = true; HasExited = true; }
        public void Dispose() { }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Repo root not found.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
