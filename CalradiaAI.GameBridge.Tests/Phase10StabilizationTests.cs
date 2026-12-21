using System.ComponentModel;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Speech;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

internal static class Phase10StabilizationTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests() =>
    [
        ("Phase 10.1 SpeechAssetLocator ignores misleading Web/Models folder, resolves sibling CalradiaAI across CWDs, and preserves settings.json", CheckSpeechAssetLocatorAndMisleadingFolders),
        ("Phase 10.1 SpeechServices distinguishes Whisper executable missing, model missing, launch failure, and ready diagnostics", CheckWhisperGranularAvailabilityAndLaunchFailure),
        ("Phase 10.1 VoiceSessionService runtime config defers during active recording, validates paths, and mic test never calls Whisper/Gemini", CheckRuntimeConfigDeferralAndLocalMicTest),
        ("Phase 10.1 VoiceHudStateMachine & CalradiaAIVoiceHud.xml enforce truthful recording timer, error badge, auto-hide, and zero input capture", CheckVoiceHudLifecycleAndXml),
        ("Phase 10.1 ModuleLoadNotifier emits v0.4.0.0 notification once safely, and SubModule.xml declares v0.4.0.0 + optional MCM", CheckModuleIdentityAndSingleNotification),
        ("Phase 10.1 AdvisorOverlayConfig v2 atomic persistence, v1 migration, unknown-field preservation, secret stripping, and missing-MCM fallback", CheckConfigPersistenceAndOptionalMcm)
    ];

    private static void CheckSpeechAssetLocatorAndMisleadingFolders()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "calradia-locator-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            // Simulate exact repo layout that triggered the real bug:
            //   <repo>\CalradiaAI.Web\Models\ (C# DTO folder — misleading case-insensitive "models"!)
            //   <repo>\CalradiaAI\tools\whisper\whisper-cli.exe
            //   <repo>\CalradiaAI\models\ggml-small.bin
            //   <repo>\CalradiaAI\tools\piper\piper.exe
            //   <repo>\CalradiaAI\models\tr_TR-dfki-medium.onnx + .json
            //   <repo>\CalradiaAI\settings.json (MicDeviceNumber: 2 — must be preserved untouched!)
            var webDir = Path.Combine(tempRoot, "CalradiaAI.Web");
            var webModelsDir = Path.Combine(webDir, "Models");
            var webBinDir = Path.Combine(webDir, "bin", "Release", "net10.0");
            var appDir = Path.Combine(tempRoot, "CalradiaAI");
            Directory.CreateDirectory(webModelsDir);
            Directory.CreateDirectory(webBinDir);
            Directory.CreateDirectory(Path.Combine(appDir, "tools", "whisper"));
            Directory.CreateDirectory(Path.Combine(appDir, "tools", "piper"));
            Directory.CreateDirectory(Path.Combine(appDir, "models"));

            File.WriteAllText(Path.Combine(webModelsDir, "DashboardState.cs"), "// misleading C# DTO folder");
            File.WriteAllBytes(Path.Combine(appDir, "tools", "whisper", "whisper-cli.exe"), [0x4D, 0x5A]);
            File.WriteAllBytes(Path.Combine(appDir, "models", "ggml-small.bin"), [0x01, 0x02]);
            File.WriteAllBytes(Path.Combine(appDir, "tools", "piper", "piper.exe"), [0x4D, 0x5A]);
            File.WriteAllBytes(Path.Combine(appDir, "models", "tr_TR-dfki-medium.onnx"), [0x03, 0x04]);
            File.WriteAllText(Path.Combine(appDir, "models", "tr_TR-dfki-medium.onnx.json"), "{}");

            var settingsPath = Path.Combine(appDir, "settings.json");
            var originalSettingsText = """{"WhisperExe":"tools/whisper/whisper-cli.exe","WhisperModel":"models/ggml-small.bin","MicDeviceNumber":2}""";
            File.WriteAllText(settingsPath, originalSettingsText, Encoding.UTF8);

            // Case 1: dotnet run from repo root with contentRoot = CalradiaAI.Web
            var (s1, r1) = SpeechAssetLocator.LoadForCompanionWithReport(
                contentRoot: webDir,
                baseDirectoryOverride: webBinDir,
                workingDirectoryOverride: tempRoot);
            Require(string.Equals(r1.ResolvedRoot, appDir, StringComparison.OrdinalIgnoreCase),
                "CalradiaAI.Web/Models yanıltıcı klasörü yerine CalradiaAI seçilmeliydi: " + r1.ResolvedRoot);
            Require(s1.MicDeviceNumber == 2, "settings.json içindeki MicDeviceNumber=2 korunmadı.");
            var svc1 = new SpeechServices(s1);
            Require(svc1.IsWhisperAvailable && svc1.IsPiperAvailable, "Çözümlenen kökte Whisper ve Piper hazır olmalıydı.");

            // Case 2: launched directly from published bin\Release\net10.0 working directory
            var (s2, r2) = SpeechAssetLocator.LoadForCompanionWithReport(
                contentRoot: webBinDir,
                baseDirectoryOverride: webBinDir,
                workingDirectoryOverride: webBinDir);
            Require(string.Equals(r2.ResolvedRoot, appDir, StringComparison.OrdinalIgnoreCase),
                "bin/Release dizininden başlatmada CalradiaAI bulunamadı: " + r2.ResolvedRoot);
            Require(s2.MicDeviceNumber == 2, "bin/Release başlatmada MicDeviceNumber korunmadı.");

            // Case 3: explicit override root wins cleanly
            var customDir = Path.Combine(tempRoot, "CustomRoot");
            Directory.CreateDirectory(customDir);
            var (_, r3) = SpeechAssetLocator.LoadForCompanionWithReport(
                contentRoot: webDir,
                baseDirectoryOverride: webBinDir,
                workingDirectoryOverride: tempRoot,
                explicitRootOverride: customDir);
            Require(string.Equals(r3.ResolvedRoot, customDir, StringComparison.OrdinalIgnoreCase),
                "Açık kök geçersiz kılma (explicitRootOverride) uygulanmadı: " + r3.ResolvedRoot);

            // Case 4: invalid settings.json in an isolated root falls back safely without crashing
            var badSettingsDir = Path.Combine(Path.GetTempPath(), "calradia-broken-json-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(badSettingsDir, "tools", "whisper"));
                Directory.CreateDirectory(Path.Combine(badSettingsDir, "models"));
                File.WriteAllBytes(Path.Combine(badSettingsDir, "tools", "whisper", "whisper-cli.exe"), [0x4D, 0x5A]);
                File.WriteAllBytes(Path.Combine(badSettingsDir, "models", "ggml-small.bin"), [0x01]);
                File.WriteAllText(Path.Combine(badSettingsDir, "settings.json"), "{broken-json", Encoding.UTF8);

                var (sBad, rBad) = SpeechAssetLocator.LoadForCompanionWithReport(
                    contentRoot: badSettingsDir,
                    baseDirectoryOverride: badSettingsDir,
                    workingDirectoryOverride: badSettingsDir);
                Require(rBad.SettingsFileInvalid && new SpeechServices(sBad).IsWhisperAvailable,
                    "Bozuk settings.json varsayılan yollarla güvenli biçimde toparlanmalıydı.");
            }
            finally
            {
                try { Directory.Delete(badSettingsDir, recursive: true); } catch { }
            }

            // Verify user's settings.json was NEVER modified.
            Require(File.ReadAllText(settingsPath, Encoding.UTF8) == originalSettingsText,
                "Kullanıcının settings.json dosyası asla değiştirilmemelidir.");
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void CheckWhisperGranularAvailabilityAndLaunchFailure()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "calradia-avail-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempRoot, "tools", "whisper"));
        Directory.CreateDirectory(Path.Combine(tempRoot, "models"));
        try
        {
            // 1. Missing executable -> "Whisper uygulaması bulunamadı"
            var modelPath = Path.Combine(tempRoot, "models", "ggml-small.bin");
            File.WriteAllBytes(modelPath, [0x01, 0x02]);
            var settings = new SpeechSettings { BaseDirectory = tempRoot };
            var snapNoExe = new SpeechServices(settings).GetAvailabilitySnapshot();
            Require(snapNoExe.WhisperCode == WhisperAvailabilityCode.ExecutableMissing &&
                    snapNoExe.WhisperStatusTr == "Whisper uygulaması bulunamadı" &&
                    !snapNoExe.WhisperExeExists && snapNoExe.WhisperModelExists,
                "Eksik Whisper yürütülebilir dosyası yanlış sınıflandırıldı: " + snapNoExe.WhisperStatusTr);

            // 2. Executable exists, model missing -> "Whisper modeli bulunamadı"
            var exePath = Path.Combine(tempRoot, "tools", "whisper", "whisper-cli.exe");
            File.WriteAllBytes(exePath, [0x4D, 0x5A]);
            File.Delete(modelPath);
            var snapNoModel = new SpeechServices(settings).GetAvailabilitySnapshot();
            Require(snapNoModel.WhisperCode == WhisperAvailabilityCode.ModelMissing &&
                    snapNoModel.WhisperStatusTr == "Whisper modeli bulunamadı" &&
                    snapNoModel.WhisperExeExists && !snapNoModel.WhisperModelExists,
                "Eksik Whisper modeli yanlış sınıflandırıldı: " + snapNoModel.WhisperStatusTr);

            // 3. Both exist -> "Whisper çalışmaya hazır"
            File.WriteAllBytes(modelPath, [0x01, 0x02]);
            var snapReady = new SpeechServices(settings).GetAvailabilitySnapshot();
            Require(snapReady.WhisperCode == WhisperAvailabilityCode.Ready &&
                    snapReady.WhisperStatusTr == "Whisper çalışmaya hazır" &&
                    snapReady.IsWhisperReady,
                "Hazır Whisper durumu yanlış: " + snapReady.WhisperStatusTr);

            // 4. Process launch failure (Win32Exception) inside VoiceSessionService -> "Whisper başlatılamadı"
            var options = new DashboardOptions();
            var store = new SnapshotStore(TimeProvider.System, options);
            var repo = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
            var meta = new GameDataMetadataProvider(repo);
            var advisorSvc = new InGameAdvisorService(
                new AdvisorContextService(store, new LiveArmyAnalysisService(store, repo, meta), meta, new StaticGameDataRetriever(repo, meta), TimeProvider.System),
                new DummyAdvisor());
            var captureFactory = new StabCaptureFactory();
            var failingTranscriber = new StabTranscriber { LaunchFailure = true };
            using var voiceSvc = new VoiceSessionService(
                settings, captureFactory, failingTranscriber, new StabSynth(), new StabPlayer(), advisorSvc,
                micTestDuration: TimeSpan.FromMilliseconds(20));

            var start = voiceSvc.StartRecording();
            Require(start.Accepted, "Kayıt başlamalıydı.");
            voiceSvc.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            voiceSvc.CurrentPipelineTask.GetAwaiter().GetResult();

            var st = voiceSvc.GetStatus();
            Require(st.State == "Error" && st.StatusLabelTr == "Whisper başlatılamadı",
                "Whisper başlatma hatası doğru raporlanmadı: " + st.StatusLabelTr);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void CheckRuntimeConfigDeferralAndLocalMicTest()
    {
        var options = new DashboardOptions();
        var store = new SnapshotStore(TimeProvider.System, options);
        var repo = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
        var meta = new GameDataMetadataProvider(repo);
        var advisor = new DummyAdvisor();
        var advisorSvc = new InGameAdvisorService(
            new AdvisorContextService(store, new LiveArmyAnalysisService(store, repo, meta), meta, new StaticGameDataRetriever(repo, meta), TimeProvider.System),
            advisor);
        var captureFactory = new StabCaptureFactory();
        var transcriber = new StabTranscriber();
        var settings = new SpeechSettings { MicDeviceNumber = 0, MaxSpeechSeconds = 30 };

        using var voiceSvc = new VoiceSessionService(
            settings, captureFactory, transcriber, new StabSynth(), new StabPlayer(), advisorSvc,
            micTestDuration: TimeSpan.FromMilliseconds(25));

        // 1. Local mic test runs NAudio capture, deletes temp WAV, and NEVER calls Whisper or Gemini!
        var micTest = voiceSvc.TestMicrophoneAsync(CancellationToken.None).GetAwaiter().GetResult();
        Require(micTest.Succeeded && micTest.HasAudibleInput && micTest.PeakPercent > 0,
            "Yerel mikrofon testi başarısız: " + micTest.MessageTr);
        Require(!File.Exists(captureFactory.LastWavPath), "Mikrofon testinin geçici WAV dosyası silinmedi.");
        Require(transcriber.Calls == 0 && advisor.AskCalls == 0,
            "Mikrofon testi asla Whisper veya Gemini çağırmamalıdır.");

        // 2. Invalid path characters rejected safely
        var invalidCfg = voiceSvc.ApplyRuntimeConfig(new VoiceRuntimeConfigRequest(WhisperModel: "bad|path?.bin"));
        Require(!invalidCfg.Applied, "Geçersiz dosya yolu karakteri reddedilmelidir.");

        // 3. Config update while recording is DEFERRED until idle (never mutates active recording)
        var start = voiceSvc.StartRecording();
        Require(start.Accepted && voiceSvc.GetStatus().IsRecording, "Kayıt başlamadı.");
        var deferredResp = voiceSvc.ApplyRuntimeConfig(new VoiceRuntimeConfigRequest(
            MicDeviceNumber: 1,
            PreferredMicDeviceName: "Second Test Mic",
            MaxSpeechSeconds: 45));
        Require(deferredResp.Applied && deferredResp.DeferredUntilIdle,
            "Kayıt sırasında gelen yapılandırma bekletilmelidir.");
        Require(voiceSvc.GetStatus().SelectedMicIndex == 0 && voiceSvc.GetStatus().MaxDurationSeconds == 30,
            "Etkin kaydın parametreleri çalışma ortasında değişmemelidir.");

        // Cancel recording -> deferred settings now take effect cleanly for the next session!
        voiceSvc.CancelAsync().GetAwaiter().GetResult();
        var afterIdle = voiceSvc.GetStatus();
        Require(afterIdle.SelectedMicIndex == 1 && afterIdle.MicrophoneName == "Second Test Mic" && afterIdle.MaxDurationSeconds == 45,
            "Bekletilen yapılandırma oturum bitince uygulanmadı.");

        // 4. Reset paths to defaults restores baseline cleanly
        var resetResp = voiceSvc.ApplyRuntimeConfig(new VoiceRuntimeConfigRequest(
            MicDeviceNumber: -1,
            PreferredMicDeviceName: "",
            ResetPathsToDefaults: true));
        Require(resetResp.Applied && resetResp.Status.SelectedMicIndex == 0,
            "Varsayılana sıfırlama orijinal mikrofon dizinini geri yüklemedi.");
    }

    private static void CheckVoiceHudLifecycleAndXml()
    {
        var hud = new VoiceHudStateMachine();
        var t0 = new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero);

        Require(!hud.IsVisible && !hud.IsRecordingActive, "HUD başlangıçta gizli olmalı.");

        // 1. Active recording shows Dinleniyor + elapsed timer
        hud.ShowRecordingStarted(t0);
        Require(hud.IsVisible && hud.IsRecordingActive && hud.LabelText == "Dinleniyor" && hud.DetailText == "00:00",
            "Kayıt HUD başlangıcı yanlış.");
        Require(hud.UpdateTick(t0.AddSeconds(7)) && hud.DetailText == "00:07",
            "Kayıt süresi sayacı güncellenmedi: " + hud.DetailText);

        // 2. Stop recording switches to brief processing state and auto-hides
        hud.ShowProcessing("Kayıt durduruluyor", t0.AddSeconds(8));
        Require(hud.IsVisible && !hud.IsRecordingActive && hud.IsProcessing && hud.LabelText == "Kayıt durduruluyor",
            "İşleme HUD durumu yanlış.");
        Require(hud.UpdateTick(t0.AddSeconds(11)) && !hud.IsVisible,
            "İşleme HUD göstergesi süre sonunda gizlenmedi.");

        // 3. Rejected start NEVER shows active recording; shows error and auto-hides after 4s
        hud.ShowError("Whisper modeli bulunamadı", t0.AddSeconds(15));
        Require(hud.IsVisible && !hud.IsRecordingActive && hud.IsError && hud.LabelText == "Whisper modeli bulunamadı",
            "Reddedilen başlangıç yanlış HUD gösterdi.");
        Require(!hud.UpdateTick(t0.AddSeconds(17)) && hud.IsVisible, "Hata bildirimi erken kayboldu.");
        Require(hud.UpdateTick(t0.AddSeconds(20)) && !hud.IsVisible, "Hata bildirimi 4 sn sonra gizlenmedi.");

        // 4. Hide() resets cleanly (overlay close / campaign end)
        hud.ShowRecordingStarted(t0.AddSeconds(25));
        hud.Hide();
        Require(!hud.IsVisible && !hud.IsRecordingActive, "Hide() HUD durumunu sıfırlamadı.");

        // 5. CalradiaAIVoiceHud.xml verifies upper-right non-interactive layout
        var repoRoot = FindRepoRoot();
        var hudXmlPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIVoiceHud.xml");
        Require(File.Exists(hudXmlPath), "CalradiaAIVoiceHud.xml bulunamadı.");
        var hudText = File.ReadAllText(hudXmlPath, Encoding.UTF8);
        var hudDoc = XDocument.Parse(hudText);
        Require(hudDoc.Root?.Name.LocalName == "Prefab", "HUD XML geçersiz.");
        Require(hudText.Contains("HorizontalAlignment=\"Right\"", StringComparison.Ordinal) &&
                hudText.Contains("VerticalAlignment=\"Top\"", StringComparison.Ordinal),
            "HUD sağ üst köşeye hizalanmamış.");
        Require(hudText.Contains("DoNotAcceptEvents=\"true\"", StringComparison.Ordinal) &&
                hudText.Contains("DoNotPassEventsToChildren=\"true\"", StringComparison.Ordinal),
            "HUD olay engelleme (giriş çalmama) özniteliklerini içermelidir.");
        foreach (var token in new[] { "@IsVisible", "@IsRecordingActive", "@IsError", "@BadgeText", "@LabelText", "@DetailText" })
        {
            Require(hudText.Contains(token, StringComparison.Ordinal), "HUD XML eksik bağlama: " + token);
        }
    }

    private static void CheckModuleIdentityAndSingleNotification()
    {
        Require(ModIdentity.Version == "0.4.0.0" && ModIdentity.VersionTag == "v0.4.0.0",
            "Mod sürüm kimliği 0.4.0.0 olmalıdır.");
        Require(ModIdentity.DisplayName == "CalradiaAI — Sefer Danışmanı",
            "Mod görünen adı güncellenmemiş.");

        // Single-shot notification guarantee
        var notifier = new ModuleLoadNotifier();
        var emitted = new List<string>();
        Require(notifier.TryNotifyOnce(emitted.Add), "İlk bildirim başarısız.");
        Require(!notifier.TryNotifyOnce(emitted.Add), "İkinci bildirim tekrar edilmemeliydi.");
        Require(emitted.Count == 1 && emitted[0].Contains("v0.4.0.0", StringComparison.Ordinal),
            "Bildirim tam 1 kez ve v0.4.0.0 içerecek şekilde gönderilmeliydi.");

        // Safe when display sink throws
        var throwingNotifier = new ModuleLoadNotifier();
        Require(!throwingNotifier.TryNotifyOnce(_ => throw new InvalidOperationException("UI hazır değil")),
            "Hata fırlatan bildirim güvenli biçimde false dönmelidir.");
        Require(throwingNotifier.HasNotified, "Hatalı deneme sonrası tekrarlı spam önlenmelidir.");

        // SubModule.xml verification
        var repoRoot = FindRepoRoot();
        var subModulePath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "SubModule.xml");
        var doc = XDocument.Load(subModulePath);
        var moduleEl = doc.Root;
        Require(moduleEl != null, "SubModule.xml kök öğesi yok.");
        Require(moduleEl.Element("Name")?.Attribute("value")?.Value == "CalradiaAI — Sefer Danışmanı",
            "SubModule.xml Name değeri yanlış.");
        Require(moduleEl.Element("Id")?.Attribute("value")?.Value == "CalradiaAI.GameBridge",
            "SubModule.xml Id sabit kalmalıdır.");
        Require(moduleEl.Element("Version")?.Attribute("value")?.Value == "v0.4.0.0",
            "SubModule.xml Version v0.4.0.0 olmalıdır.");

        var deps = moduleEl.Element("DependedModules")?.Elements("DependedModule").ToList() ?? [];
        var nativeDep = deps.FirstOrDefault(e => e.Attribute("Id")?.Value == "Native");
        Require(nativeDep?.Attribute("DependentVersion")?.Value == "v1.4.8" &&
                nativeDep?.Attribute("Optional")?.Value == "false",
            "Native v1.4.8 zorunlu bağımlılığı korunmalıdır.");
        var mcmDep = deps.FirstOrDefault(e => e.Attribute("Id")?.Value == "Bannerlord.MBOptionScreen");
        Require(mcmDep?.Attribute("Optional")?.Value == "true",
            "MCM bağımlılığı kesinlikle Optional=\"true\" olmalıdır.");
    }

    private static void CheckConfigPersistenceAndOptionalMcm()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "calradia-cfg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var cfgPath = Path.Combine(tempDir, "ui-config.json");

            // 1. V1 migration preserves toggleKey, pushToTalkKey, and unknown compatible fields, while stripping secret-named keys
            var v1Json = """{"toggleKey":"F11","pushToTalkKey":"F9","customFlag":true,"apiKey":"LEAK_SHOULD_DROP"}""";
            var migrated = AdvisorOverlayConfig.ParseJson(v1Json);
            Require(migrated.ConfigVersion == 2 && migrated.ToggleKeyName == "F11" && migrated.PushToTalkKeyName == "F9",
                "v1 -> v2 geçişi mevcut kısayolları korumadı.");
            Require(migrated.VoiceEnabled && migrated.VoiceOutputEnabled && migrated.DefaultUseCampaignContext,
                "v2 yeni varsayılanları ayarlanmadı.");

            // 2. Atomic write + round-trip + zero leftover .tmp files + zero leaked secret
            var updated = migrated.WithUpdates(
                voiceEnabled: false,
                voiceOutputEnabled: false,
                defaultUseCampaignContext: false,
                maxRecordingSeconds: 45,
                preferredMicDeviceName: "Mikrofon (ATK N9 PRO dongle)",
                preferredMicDeviceIndex: 0,
                whisperModelPath: "models/ggml-large-v3-turbo-q5_0.bin");
            Require(updated.SaveAtomic(cfgPath), "SaveAtomic başarısız.");
            Require(Directory.GetFiles(tempDir, "*.tmp").Length == 0, "Geçici .tmp dosyası temizlenmedi.");

            var savedRaw = File.ReadAllText(cfgPath, Encoding.UTF8);
            Require(!savedRaw.Contains("LEAK_SHOULD_DROP", StringComparison.Ordinal), "Gizli alan config'e yazılmamalıydı.");
            Require(savedRaw.Contains("\"customFlag\": true", StringComparison.Ordinal), "Uyumlu bilinmeyen alan korunmadı.");

            var reloaded = AdvisorOverlayConfig.LoadOrDefault(cfgPath);
            Require(!reloaded.VoiceEnabled && !reloaded.VoiceOutputEnabled && !reloaded.DefaultUseCampaignContext &&
                    reloaded.MaxRecordingSeconds == 45 &&
                    reloaded.PreferredMicDeviceName == "Mikrofon (ATK N9 PRO dongle)" &&
                    reloaded.WhisperModelPath == "models/ggml-large-v3-turbo-q5_0.bin",
                "Atomic kayıt sonrası okuma değerleri uyuşmadı.");

            // 3. Invalid path characters sanitized safely
            var badPathCfg = reloaded.WithUpdates(whisperExePath: "C:\\bad|path\\*.exe");
            Require(string.IsNullOrEmpty(badPathCfg.WhisperExePath), "Geçersiz dosya yolu temizlenmedi.");

            // 4. Optional MCM bridge returns false safely when MCMv5 assembly is absent
            using var bridge = new McmSettingsBridge(
                () => reloaded, (_, _) => { }, () => { }, () => { }, () => Array.Empty<string>(), null);
            Require(!bridge.TryRegister(Array.Empty<Assembly>()) && !bridge.IsRegistered,
                "MCMv5 yokken köprü hatasız biçimde false döndürmelidir.");

            // 5. CalradiaAISettingsOverlay.xml parses cleanly with all settings bindings and zero secrets/Ollama
            var repoRoot = FindRepoRoot();
            var settingsXmlPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAISettingsOverlay.xml");
            var settingsXml = File.ReadAllText(settingsXmlPath, Encoding.UTF8);
            var settingsDoc = XDocument.Parse(settingsXml);
            Require(settingsDoc.Root?.Name.LocalName == "Prefab", "Ayarlar prefab XML geçersiz.");
            foreach (var token in new[]
            {
                "@VoiceEnabled", "@VoiceOutputEnabled", "@DefaultUseCampaignContext",
                "@PushToTalkKeyLabel", "@MaxDurationLabel", "@SelectedMicLabel",
                "@WhisperExePath", "@WhisperModelPath", "@PiperExePath", "@PiperVoicePath",
                "ExecuteTestMic", "ExecuteRefreshDependencies", "ExecuteResetPaths", "ExecuteSave", "ExecuteClose"
            })
            {
                Require(settingsXml.Contains(token, StringComparison.Ordinal), "Ayarlar XML eksik bağlama: " + token);
            }
            Require(!settingsXml.Contains("Ollama", StringComparison.OrdinalIgnoreCase),
                "Ayarlar XML Ollama referansı içermemelidir.");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ROADMAP.md"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class StabCaptureFactory : IAudioCaptureFactory
    {
        public string LastWavPath { get; private set; }

        public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() =>
        [
            new MicrophoneDeviceInfo(0, "First Test Mic", 1),
            new MicrophoneDeviceInfo(1, "Second Test Mic", 2)
        ];

        public SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex)
        {
            var match = EnumerateDevices().FirstOrDefault(d => d.Index == configuredIndex);
            return match is null
                ? new SelectedMicrophoneStatus(false, configuredIndex, "Bulunamadı", "Mikrofon kullanılamıyor")
                : new SelectedMicrophoneStatus(true, match.Index, match.Name, match.Name);
        }

        public IAudioCaptureSession Create(string outputWavPath, int deviceNumber)
        {
            LastWavPath = outputWavPath;
            File.WriteAllBytes(outputWavPath, Encoding.ASCII.GetBytes("RIFF0000WAVE"));
            return new StabCaptureSession();
        }
    }

    private sealed class StabCaptureSession : IAudioCaptureSession
    {
        private readonly TaskCompletionSource<Exception> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Exception> Stopped => _stopped.Task;
        public void Start() { }
        public Task<PcmSpeechDetector> StopAsync()
        {
            var detector = new PcmSpeechDetector();
            var pcm = new byte[32000];
            for (var i = 0; i < pcm.Length; i += 2)
            {
                short sample = (short)((i % 4 == 0) ? 10000 : -10000);
                pcm[i] = (byte)(sample & 0xFF);
                pcm[i + 1] = (byte)((sample >> 8) & 0xFF);
            }
            detector.Add(pcm);
            _stopped.TrySetResult(null);
            return Task.FromResult(detector);
        }
        public void Dispose() => _stopped.TrySetResult(null);
    }

    private sealed class StabTranscriber : ISpeechTranscriber
    {
        public bool IsWhisperAvailable => true;
        public string LastVadFallbackNote => null;
        public bool LaunchFailure { get; set; }
        public int Calls { get; private set; }

        public SpeechAvailabilitySnapshot GetAvailabilitySnapshot() => new(
            "root", WhisperAvailabilityCode.Ready, "Whisper çalışmaya hazır",
            "whisper-cli.exe", true, "ggml-small.bin", true,
            PiperAvailabilityCode.Ready, "Piper hazır",
            "piper.exe", true, "tr_TR-dfki-medium.onnx", true, true);

        public Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (LaunchFailure) throw new Win32Exception("Access denied");
            return Task.FromResult("Ordum nasıl?");
        }
    }

    private sealed class StabSynth : ISpeechSynthesizer
    {
        public bool IsPiperAvailable => true;
        public Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StabPlayer : IAudioPlayer
    {
        public Task PlayAsync(string wavePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class DummyAdvisor : IAdvisorProvider
    {
        public string ProviderDisplayName => "Gemini Helium";
        public string ModelName => "gemini-helium";
        public int AskCalls { get; private set; }
        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string> AskAsync(string question, byte[] screenshot, AdvisorContextEnvelope context, CancellationToken cancellationToken = default)
        {
            AskCalls++;
            return Task.FromResult("Hazır.");
        }
        public void ClearHistory() { }
    }
}
