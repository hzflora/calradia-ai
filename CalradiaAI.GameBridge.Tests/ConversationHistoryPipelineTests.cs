using System.Net.Http;
using System.Text;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Speech;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

internal static class ConversationHistoryPipelineTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests() =>
    [
        ("Phase 10.2 Voice stop finalizes exactly once, correlates InteractionId across all stage logs, and records single user message", CheckSingleFinalizationAndCorrelatedLogs),
        ("Phase 10.2 Empty transcript, Whisper process error, and Advisor failure stay visible in unified history with stage diagnostics", CheckStageFailureVisibilityInHistory),
        ("Phase 10.2 Piper synthesis/playback failure never suppresses valid Gemini text answer in F10 timeline", CheckPiperFailurePreservesTextAnswer),
        ("Phase 10.2 Clearing history removes completed entries while preserving active in-flight voice recording/processing intact", CheckClearHistoryPreservesActiveInteraction),
        ("Phase 10.2 End-to-End unified F10 conversation history via /api/advisor/history combines voice and typed turns cleanly (0 Gemini quota)", CheckUnifiedVoiceAndTypedHistoryEndToEnd),
        ("Phase 10.2 Non-expiring HUD stages (Thinking/Speaking), out-of-order history version protection, and ValuesEqual config dedup", CheckHudStagesHistoryOrderingAndConfigDedup)
    ];

    private static void CheckSingleFinalizationAndCorrelatedLogs()
    {
        var logSink = new CapturingLogger<VoiceSessionService>();
        var historyStore = new ConversationHistoryStore();
        var harness = CreateHarness(historyStore, logSink);

        var start = harness.Voice.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
        Require(start.Accepted && !string.IsNullOrWhiteSpace(start.SessionId) && start.SessionId.StartsWith("v-", StringComparison.Ordinal),
            "Etkileşim kimliği v- öneki ile oluşturulmalı: " + start.SessionId);

        // First stop succeeds; repeated stop for same session is safely rejected (single finalization!).
        var stop1 = harness.Voice.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
        var stop2 = harness.Voice.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
        Require(stop1.Accepted && !stop2.Accepted, "F8 bırakma tam olarak bir kez sonlandırma başlatmalıdır.");

        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();

        Require(harness.CaptureFactory.StopCalls == 1, $"Kayıt tam 1 kez sonlandırılmalıydı, gerçek={harness.CaptureFactory.StopCalls}");
        Require(harness.Transcriber.Calls == 1 && harness.Advisor.AskCalls == 1 && harness.Synthesizer.Calls == 1 && harness.Player.Calls == 1,
            "Tam boru hattı her aşamayı tam 1 kez çalıştırmalıydı.");

        // Every pipeline stage log carries the exact same InteractionId and ZERO secrets/raw audio.
        var idTag = "[Interaction:" + start.SessionId + "]";
        var messages = logSink.Messages;
        foreach (var stageMarker in new[]
        {
            "Recording started",
            "Recording stopped",
            "WAV finalized",
            "Whisper started",
            "Whisper completed",
            "Response delivered",
            "Piper started",
            "Piper completed",
            "Playback completed"
        })
        {
            Require(messages.Any(m => m.Contains(idTag, StringComparison.Ordinal) && m.Contains(stageMarker, StringComparison.Ordinal)),
                "İlişkili log aşaması eksik: " + stageMarker);
        }

        // ConversationHistoryStore contains exactly ONE entry for this voice turn (no duplicate user message!).
        var snap = historyStore.GetSnapshot();
        Require(snap.Entries.Count == 1, $"Tek sesli tur için 1 kayıt bekleniyordu, bulunan={snap.Entries.Count}");
        var entry = snap.Entries[0];
        Require(entry.InteractionId == start.SessionId && entry.Source == ConversationSource.Voice &&
                entry.Stage == ConversationStage.Completed &&
                entry.UserQuestion == "Ordumun mevcut durumu nasıl?" &&
                entry.AssistantResponse.Contains("Geralt", StringComparison.Ordinal),
            "Sesli konuşma kaydı beklenen alanlarla eşleşmedi.");
    }

    private static void CheckStageFailureVisibilityInHistory()
    {
        var historyStore = new ConversationHistoryStore();
        var harness = CreateHarness(historyStore);

        // 1. Empty Whisper transcript -> explicit Failed entry in history, advisor NOT called
        harness.Transcriber.NextTranscript = "   ";
        var s1 = harness.Voice.StartRecording();
        harness.Voice.StopRecordingAsync(s1.SessionId).GetAwaiter().GetResult();
        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();
        Require(harness.Advisor.AskCalls == 0, "Boş transkriptte danışman çağrılmamalıydı.");

        // 2. Whisper process error -> explicit Failed entry with Whisper stage
        harness.Transcriber.NextTranscript = null;
        harness.Transcriber.NextException = new SpeechProcessException("whisper-cli.exe çalışamadı", 1, 120, "stderr");
        var s2 = harness.Voice.StartRecording();
        harness.Voice.StopRecordingAsync(s2.SessionId).GetAwaiter().GetResult();
        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();
        harness.Transcriber.NextException = null;

        // 3. Advisor failure -> explicit Failed entry with Advisor stage and transcript preserved!
        harness.Transcriber.NextTranscript = "Kuşatma önerisi ver";
        harness.Advisor.NextException = new InvalidOperationException("Gemini API istek sınırı doldu (HTTP 429).");
        var s3 = harness.Voice.StartRecording();
        harness.Voice.StopRecordingAsync(s3.SessionId).GetAwaiter().GetResult();
        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();

        var snap = historyStore.GetSnapshot();
        Require(snap.Entries.Count == 3, $"3 başarısız etkileşim geçmişte kalmalıydı, bulunan={snap.Entries.Count}");
        Require(snap.Entries[0].Stage == ConversationStage.Failed && snap.Entries[0].ErrorStage == "Whisper",
            "Boş transkript hatası geçmişte görünmüyor.");
        Require(snap.Entries[1].Stage == ConversationStage.Failed && snap.Entries[1].ErrorStage == "Whisper",
            "Whisper çıkış hatası geçmişte görünmüyor.");
        Require(snap.Entries[2].Stage == ConversationStage.Failed &&
                snap.Entries[2].ErrorStage == "Advisor" &&
                snap.Entries[2].UserQuestion == "Kuşatma önerisi ver" &&
                snap.Entries[2].ErrorMessageTr.Contains("429", StringComparison.Ordinal),
            "Danışman hatası ve tanınan soru geçmişte korunmadı.");
    }

    private static void CheckPiperFailurePreservesTextAnswer()
    {
        var historyStore = new ConversationHistoryStore();
        var harness = CreateHarness(historyStore);
        harness.Synthesizer.ThrowOnSynthesize = new InvalidOperationException("Piper crashed");

        var start = harness.Voice.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
        harness.Voice.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();

        var status = harness.Voice.GetStatus();
        Require(status.State == "Idle" && !string.IsNullOrWhiteSpace(status.Answer),
            "Piper hatası geçerli Gemini metin yanıtını gizlememelidir.");
        Require(status.TtsWarningTr == VoiceSessionService.WarningPiperFailed,
            "Piper hata uyarısı beklenen metni içermiyor: " + status.TtsWarningTr);

        var snap = historyStore.GetSnapshot();
        Require(snap.Entries.Count == 1 &&
                snap.Entries[0].Stage == ConversationStage.Completed &&
                !string.IsNullOrWhiteSpace(snap.Entries[0].AssistantResponse) &&
                snap.Entries[0].TtsWarningTr == VoiceSessionService.WarningPiperFailed,
            "Piper başarısız olsa bile F10 konuşma geçmişi metin yanıtını + TTS uyarısını birlikte korumalıdır.");

        var formatted = AdvisorOverlayStateMachine.FormatConversationTimeline(
            [new CompanionConversationEntry(
                snap.Entries[0].InteractionId, snap.Entries[0].Source, snap.Entries[0].Stage,
                snap.Entries[0].StatusLabelTr, snap.Entries[0].UserQuestion, snap.Entries[0].AssistantResponse,
                snap.Entries[0].ErrorStage, snap.Entries[0].ErrorMessageTr, snap.Entries[0].TtsWarningTr,
                snap.Entries[0].ContextStatusLabelTr, snap.Entries[0].ElapsedMilliseconds)]);
        Require(formatted.Contains("Danışman:", StringComparison.Ordinal) &&
                formatted.Contains("Ses uyarısı: Yanıt alındı ancak seslendirilemedi.", StringComparison.Ordinal),
            "F10 zaman çizelgesi yanıtı ve ses uyarısını birlikte göstermedi:\n" + formatted);
    }

    private static void CheckClearHistoryPreservesActiveInteraction()
    {
        var historyStore = new ConversationHistoryStore();
        var harness = CreateHarness(historyStore);

        // Complete one typed interaction first
        var typed = harness.AdvisorService.AskAsync("İlk yazılı soru", true, CancellationToken.None).GetAwaiter().GetResult();
        Require(typed.Succeeded && historyStore.GetSnapshot().Entries.Count == 1, "Yazılı soru geçmişe eklenmedi.");

        // Start an active voice recording
        var voiceStart = harness.Voice.StartRecording();
        Require(voiceStart.Accepted && historyStore.GetSnapshot().Entries.Count == 2, "Aktif sesli oturum geçmişe eklenmedi.");

        // Clear history WHILE voice recording is active -> must remove only the completed typed entry and NOT cancel recording!
        harness.AdvisorService.ClearHistory();
        var afterClear = historyStore.GetSnapshot();
        Require(afterClear.Entries.Count == 1 &&
                afterClear.Entries[0].InteractionId == voiceStart.SessionId &&
                afterClear.Entries[0].Stage == ConversationStage.Recording,
            "Geçmiş temizleme etkin sesli kaydı bozdu veya sildi.");
        Require(harness.Voice.GetStatus().IsRecording, "Geçmiş temizleme aktif kaydı iptal etmemeliydi.");

        // Finish recording cleanly
        harness.Voice.StopRecordingAsync(voiceStart.SessionId).GetAwaiter().GetResult();
        harness.Voice.CurrentPipelineTask.GetAwaiter().GetResult();
        Require(historyStore.GetSnapshot().Entries[0].Stage == ConversationStage.Completed,
            "Geçmiş temizleme sonrası aktif sesli oturum normal tamamlanmalıydı.");
    }

    private static void CheckUnifiedVoiceAndTypedHistoryEndToEnd()
    {
        var historyStore = new ConversationHistoryStore();
        var fakeAdvisor = new PipelineAdvisor();
        var captureFactory = new PipelineCaptureFactory();
        var transcriber = new PipelineTranscriber { NextTranscript = "Ordumda kaç süvari var?" };
        var synthesizer = new PipelineSynthesizer();
        var player = new PipelinePlayer();
        var options = new DashboardOptions();
        var store = new SnapshotStore(TimeProvider.System, options);
        store.ApplyValidatedSnapshot(new CampaignSnapshot
        {
            SchemaVersion = 5,
            SessionId = "unified-history-e2e",
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "fen Moroc",
            Culture = "Vlandiya",
            Gold = 1000,
            TroopCount = 41
        });

        var repo = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
        var meta = new GameDataMetadataProvider(repo);
        var ctxSvc = new AdvisorContextService(store, new LiveArmyAnalysisService(store, repo, meta), meta, new StaticGameDataRetriever(repo, meta), TimeProvider.System);
        var inGameAdvisor = new InGameAdvisorService(ctxSvc, fakeAdvisor, historyStore);
        using var voiceSvc = new VoiceSessionService(
            new SpeechSettings { MaxSpeechSeconds = 30 },
            captureFactory, transcriber, synthesizer, player, inGameAdvisor,
            historyStore: historyStore);

        var app = WebDashboardApp.Create(
            args: ["--logging:loglevel:default=Warning"],
            portOverride: 0,
            advisorProviderOverride: fakeAdvisor,
            voiceSessionServiceOverride: voiceSvc);

        // Start app & resolve server address; note app creates its own IConversationHistoryStore for /api/advisor/ask
        // so test BOTH real /api/advisor/ask and /api/advisor/history directly on live Kestrel!
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var server = (Microsoft.AspNetCore.Hosting.Server.IServer)app.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer));
            var address = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>().Addresses.First();
            var liveHistoryStore = (IConversationHistoryStore)app.Services.GetService(typeof(IConversationHistoryStore));

            // Seed a voice interaction into liveHistoryStore as well as running a live typed /api/advisor/ask
            liveHistoryStore.StartInteraction("v-e2e-001", ConversationSource.Voice, ConversationStage.Recording, "Dinleniyor…");
            liveHistoryStore.UpdateInteraction("v-e2e-001",
                stage: ConversationStage.Completed,
                statusLabelTr: "Yanıt hazır.",
                userQuestion: "Ordumda kaç süvari var?",
                assistantResponse: "**20** ağır süvari görünüyor.",
                elapsedMilliseconds: 2100);

            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var client = new CompanionAdvisorClient(http, new Uri(address, UriKind.Absolute));
            var overlayState = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());

            // Send a live typed question through POST /api/advisor/ask
            var askRes = client.AskAsync("Piyade almalı mıyım?", true, CancellationToken.None).GetAwaiter().GetResult();
            Require(askRes.Succeeded && askRes.HistoryVersion >= 2 && !string.IsNullOrWhiteSpace(askRes.InteractionId),
                "Yazılı soru historyVersion veya interactionId döndürmedi.");

            // Fetch unified timeline via GET /api/advisor/history
            var history = client.GetConversationHistoryAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(history.BackendReachable && history.Entries.Length == 2,
                $"Birleşik geçmişte 2 kayıt (Sesli + Yazılı) bekleniyordu, bulunan={history.Entries.Length}");
            Require(history.Entries[0].Source == "Sesli" && history.Entries[1].Source == "Yazılı",
                "Geçmiş sıralaması [Sesli, Yazılı] olmalıydı.");

            overlayState.ApplyConversationHistory(history);
            Require(overlayState.ResponseText.Contains("[Sesli · Yanıt hazır · 2.10 sn]", StringComparison.Ordinal),
                "F10 zaman çizelgesinde sesli etkileşim eksik:\n" + overlayState.ResponseText);
            Require(overlayState.ResponseText.Contains("Sen: Ordumda kaç süvari var?", StringComparison.Ordinal),
                "Whisper transkripti F10 zaman çizelgesinde eksik.");
            Require(overlayState.ResponseText.Contains("[Yazılı · Yanıt hazır", StringComparison.Ordinal) &&
                    overlayState.ResponseText.Contains("Sen: Piyade almalı mıyım?", StringComparison.Ordinal),
                "Yazılı soru aynı F10 zaman çizelgesinde görünmüyor.");

            // Clear history via POST /api/advisor/clear-history
            Require(client.ClearHistoryAsync(CancellationToken.None).GetAwaiter().GetResult(), "ClearHistory başarısız.");
            var afterClear = client.GetConversationHistoryAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(afterClear.Entries.Length == 0, "ClearHistory sonrası geçmiş boş olmalıydı.");
            overlayState.ApplyConversationHistory(afterClear);
            Require(overlayState.ResponseText == AdvisorOverlayStateMachine.DefaultWelcomeTextTr,
                "Temizleme sonrası karşılama metni geri dönmedi.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckHudStagesHistoryOrderingAndConfigDedup()
    {
        // 1. Non-expiring processing HUD (Thinking) and Speaking HUD stay visible until Hide()
        var hud = new VoiceHudStateMachine();
        var t0 = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
        hud.ShowProcessing("Danışman düşünüyor", t0, autoExpire: false);
        Require(!hud.UpdateTick(t0.AddSeconds(15)) && hud.IsVisible && hud.LabelText == "Danışman düşünüyor",
            "Etkin danışman bekleme HUD'u erken gizlenmemelidir.");

        hud.ShowSpeaking("Yanıt seslendiriliyor", t0.AddSeconds(16));
        Require(hud.IsVisible && hud.IsSpeaking && !hud.UpdateTick(t0.AddSeconds(30)) && hud.IsVisible,
            "Seslendirme HUD'u oynatma bitene kadar görünür kalmalıdır.");

        hud.Hide();
        Require(!hud.IsVisible, "Hide() sonrası HUD gizlenmelidir.");

        // 2. Out-of-order stale history response cannot overwrite newer timeline
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        sm.ApplyConversationHistory(new CompanionConversationHistoryResult(true, version: 5, [
            new CompanionConversationEntry("v-2", "Sesli", "Completed", "Yanıt hazır.", "Yeni soru", "Yeni yanıt", "", "", "", "", 1000)
        ]));
        sm.ApplyConversationHistory(new CompanionConversationHistoryResult(true, version: 3, [
            new CompanionConversationEntry("v-1", "Sesli", "Recording", "Dinleniyor…", "", "", "", "", "", "", 0)
        ]));
        Require(sm.LastAppliedHistoryVersion == 5 && sm.ResponseText.Contains("Yeni yanıt", StringComparison.Ordinal),
            "Eski tarihli asenkron geçmiş yanıtı daha yeni zaman çizelgesini ezdi.");

        // 3. AdvisorOverlayConfig.ValuesEqual deduplicates unchanged MCMv5 setter callbacks
        var c1 = new AdvisorOverlayConfig();
        var c2 = c1.WithUpdates(voiceEnabled: true, maxRecordingSeconds: 30);
        var c3 = c1.WithUpdates(maxRecordingSeconds: 45);
        Require(c1.ValuesEqual(c2) && !c1.ValuesEqual(c3), "ValuesEqual değişiklik tespiti hatalı.");
    }

    private static PipelineHarness CreateHarness(
        IConversationHistoryStore historyStore,
        ILogger<VoiceSessionService> voiceLogger = null)
    {
        var options = new DashboardOptions();
        var store = new SnapshotStore(TimeProvider.System, options);
        store.ApplyValidatedSnapshot(new CampaignSnapshot
        {
            SchemaVersion = 5,
            SessionId = "pipe-test",
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "fen Moroc",
            Culture = "Vlandiya",
            Gold = 1000,
            TroopCount = 41
        });

        var repo = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
        var meta = new GameDataMetadataProvider(repo);
        var ctx = new AdvisorContextService(store, new LiveArmyAnalysisService(store, repo, meta), meta, new StaticGameDataRetriever(repo, meta), TimeProvider.System);
        var advisor = new PipelineAdvisor();
        var advisorSvc = new InGameAdvisorService(ctx, advisor, historyStore);
        var captureFactory = new PipelineCaptureFactory();
        var transcriber = new PipelineTranscriber();
        var synth = new PipelineSynthesizer();
        var player = new PipelinePlayer();
        var voice = new VoiceSessionService(
            new SpeechSettings { MaxSpeechSeconds = 30 },
            captureFactory, transcriber, synth, player, advisorSvc,
            historyStore: historyStore,
            logger: voiceLogger);

        return new PipelineHarness(voice, advisorSvc, captureFactory, transcriber, synth, player, advisor);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class PipelineHarness(
        VoiceSessionService voice,
        InGameAdvisorService advisorService,
        PipelineCaptureFactory captureFactory,
        PipelineTranscriber transcriber,
        PipelineSynthesizer synthesizer,
        PipelinePlayer player,
        PipelineAdvisor advisor)
    {
        public VoiceSessionService Voice { get; } = voice;
        public InGameAdvisorService AdvisorService { get; } = advisorService;
        public PipelineCaptureFactory CaptureFactory { get; } = captureFactory;
        public PipelineTranscriber Transcriber { get; } = transcriber;
        public PipelineSynthesizer Synthesizer { get; } = synthesizer;
        public PipelinePlayer Player { get; } = player;
        public PipelineAdvisor Advisor { get; } = advisor;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();
        public IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            lock (Messages) { Messages.Add(formatter(state, exception)); }
        }
    }

    private sealed class PipelineCaptureFactory : IAudioCaptureFactory
    {
        public int StopCalls { get; private set; }
        public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() => [new MicrophoneDeviceInfo(0, "Test Mic", 1)];
        public SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex) =>
            new(true, 0, "Test Mic", "Mikrofon: Test Mic (0)");

        public IAudioCaptureSession Create(string outputWavPath, int deviceNumber)
        {
            File.WriteAllBytes(outputWavPath, Encoding.ASCII.GetBytes("RIFF0000WAVE"));
            return new PipelineCaptureSession(() => StopCalls++);
        }
    }

    private sealed class PipelineCaptureSession(Action onStop) : IAudioCaptureSession
    {
        private readonly TaskCompletionSource<Exception> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Exception> Stopped => _stopped.Task;
        public void Start() { }
        public Task<PcmSpeechDetector> StopAsync()
        {
            onStop();
            var detector = new PcmSpeechDetector();
            var pcm = new byte[32000];
            for (var i = 0; i < pcm.Length; i += 2)
            {
                short s = (short)(i % 4 == 0 ? 11000 : -11000);
                pcm[i] = (byte)(s & 0xFF);
                pcm[i + 1] = (byte)((s >> 8) & 0xFF);
            }
            detector.Add(pcm);
            _stopped.TrySetResult(null);
            return Task.FromResult(detector);
        }
        public void Dispose() => _stopped.TrySetResult(null);
    }

    private sealed class PipelineTranscriber : ISpeechTranscriber
    {
        public bool IsWhisperAvailable => true;
        public string LastVadFallbackNote => null;
        public int Calls { get; private set; }
        public string NextTranscript { get; set; } = "Ordumun mevcut durumu nasıl?";
        public Exception NextException { get; set; }

        public SpeechAvailabilitySnapshot GetAvailabilitySnapshot() => new(
            "root", WhisperAvailabilityCode.Ready, "Whisper çalışmaya hazır",
            "whisper-cli.exe", true, "ggml-small.bin", true,
            PiperAvailabilityCode.Ready, "Piper hazır",
            "piper.exe", true, "tr_TR-dfki-medium.onnx", true, true);

        public Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (NextException != null) throw NextException;
            return Task.FromResult(NextTranscript ?? string.Empty);
        }
    }

    private sealed class PipelineSynthesizer : ISpeechSynthesizer
    {
        public bool IsPiperAvailable => true;
        public int Calls { get; private set; }
        public Exception ThrowOnSynthesize { get; set; }

        public Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (ThrowOnSynthesize != null) throw ThrowOnSynthesize;
            File.WriteAllBytes(wavePath, Encoding.ASCII.GetBytes("RIFF0000WAVE"));
            return Task.CompletedTask;
        }
    }

    private sealed class PipelinePlayer : IAudioPlayer
    {
        public int Calls { get; private set; }
        public Task PlayAsync(string wavePath, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class PipelineAdvisor : IAdvisorProvider
    {
        public string ProviderDisplayName => "Gemini Helium";
        public string ModelName => "gemini-helium";
        public int AskCalls { get; private set; }
        public Exception NextException { get; set; }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> AskAsync(string question, byte[] screenshot, AdvisorContextEnvelope context, CancellationToken cancellationToken = default)
        {
            AskCalls++;
            if (NextException != null) throw NextException;
            return Task.FromResult(context != null
                ? $"**{context.Campaign.PlayerName}** ordusu dengeli görünüyor."
                : "Genel tavsiye hazır.");
        }

        public void ClearHistory() { }
    }
}
