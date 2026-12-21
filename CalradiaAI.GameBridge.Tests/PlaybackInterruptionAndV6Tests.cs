using System.Text;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Speech;
using CalradiaAI.Web.Services;

internal static class PlaybackInterruptionAndV6Tests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("Kesilebilir seslendirme: F8 konuşmayı durdurur, kayıt başlatmaz; sonraki ayrı F8 normal kayıt başlatır (Test 1-3, 6)", TestF8InterruptsSpeechWithoutRecording),
        ("Kesilebilir seslendirme: ESC konuşurken sesi keser ve oyun menüsünü tüketir; sessizken normal ESC korunur (Test 4-6)", TestEscInterruptsSpeechAndPreservesIdleEsc),
        ("Kesilebilir seslendirme: StopPlaybackAsync çalmayı anında iptal eder, kaynağı serbest bırakır, F10 metnini korur ve eski oturumu engeller (Test 7-9)", TestVoiceServicePlaybackCancellationPreservesF10AndBlocksStaleSession),
        ("F10 zaman çizelgesi ham Whisper metnini koruyarak çözümlenen birlik/yerleşim özetini gösterir", TestF10TimelinePreservesRawTranscriptWithResolutionSummary),
        ("WorldContextCollector V6 null-vs-0 garnizonu korur ve SnapshotJsonParser ile tam uyumludur", TestWorldContextCollectorAndV6RoundTrip)
    ];

    private static void TestF8InterruptsSpeechWithoutRecording()
    {
        var t0 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var coordinator = new PlaybackInterruptCoordinator();
        var ptt = new PushToTalkStateMachine(30);

        // 1. F8 pressed while Piper is actively speaking -> InterruptViaF8, NO recording!
        var d1 = coordinator.EvaluateTick(isSpeaking: true, activeSessionId: "v-1", f8Pressed: true, f8Down: true, escPressed: false, escDown: false);
        Require(d1 == PlaybackInterruptAction.InterruptViaF8, "F8 during playback must return InterruptViaF8.");
        ptt.SuppressUntilKeyRelease();

        // 2 & 6. Repeated polling ticks while F8 stays held must NOT fire duplicate stops OR start recording!
        var d2 = coordinator.EvaluateTick(isSpeaking: true, activeSessionId: "v-1", f8Pressed: true, f8Down: true, escPressed: false, escDown: false);
        Require(d2 == PlaybackInterruptAction.None, "Repeated polling must not execute multiple stop operations.");
        var pttWhileHeld = ptt.EvaluateTick(isKeyDown: true, isKeyPressed: false, isKeyReleased: false, modifiersMatch: true, allowStart: true, forceCancel: false, utcNow: t0.AddMilliseconds(50));
        Require(pttWhileHeld == PushToTalkAction.None && !ptt.IsRecording, "F8 during playback must NOT start microphone recording.");

        // F8 release after interruption must NOT trigger StopRecording or StartRecording!
        coordinator.NotifyStopCompleted();
        var dRelease = coordinator.EvaluateTick(isSpeaking: false, activeSessionId: "", f8Pressed: false, f8Down: false, escPressed: false, escDown: false);
        Require(dRelease == PlaybackInterruptAction.None, "Release after stop should be None.");
        var pttRelease = ptt.EvaluateTick(isKeyDown: false, isKeyPressed: false, isKeyReleased: true, modifiersMatch: true, allowStart: true, forceCancel: false, utcNow: t0.AddMilliseconds(100));
        Require(pttRelease == PushToTalkAction.None && !ptt.IsRecording, "F8 key release must not trigger any recording lifecycle action.");

        // 3. Subsequent SEPARATE F8 press after playback stopped starts normal push-to-talk recording!
        var pttNext = ptt.EvaluateTick(isKeyDown: true, isKeyPressed: true, isKeyReleased: false, modifiersMatch: true, allowStart: true, forceCancel: false, utcNow: t0.AddMilliseconds(300));
        Require(pttNext == PushToTalkAction.StartRecording && ptt.IsRecording, "Subsequent separate F8 press must start normal recording.");
    }

    private static void TestEscInterruptsSpeechAndPreservesIdleEsc()
    {
        var coordinator = new PlaybackInterruptCoordinator();

        // 5. ESC when playback is INACTIVE returns None -> normal Bannerlord menu behavior preserved!
        var idleEsc = coordinator.EvaluateTick(isSpeaking: false, activeSessionId: "", f8Pressed: false, f8Down: false, escPressed: true, escDown: true);
        Require(idleEsc == PlaybackInterruptAction.None, "ESC when playback is inactive must preserve normal game behavior.");

        // Release ESC, then start speaking.
        coordinator.EvaluateTick(isSpeaking: true, activeSessionId: "v-2", f8Pressed: false, f8Down: false, escPressed: false, escDown: false);

        // 4. ESC while speaking -> InterruptViaEsc (consumed before Bannerlord menu!).
        var speakingEsc = coordinator.EvaluateTick(isSpeaking: true, activeSessionId: "v-2", f8Pressed: false, f8Down: false, escPressed: true, escDown: true);
        Require(speakingEsc == PlaybackInterruptAction.InterruptViaEsc, "ESC during playback must stop audio and consume ESC.");

        // 6. Repeated ticks for the same session/press never duplicate stop.
        var dupEsc = coordinator.EvaluateTick(isSpeaking: true, activeSessionId: "v-2", f8Pressed: false, f8Down: false, escPressed: true, escDown: true);
        Require(dupEsc == PlaybackInterruptAction.None, "Repeated ESC polling must not execute duplicate stops.");
    }

    private static void TestVoiceServicePlaybackCancellationPreservesF10AndBlocksStaleSession()
    {
        var history = new ConversationHistoryStore();
        var player = new BlockingFakeAudioPlayer();
        var captureFactory = new FakeAudibleCaptureFactory();
        var transcriber = new FakeRawTranscriber("valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?");
        var synthesizer = new FakeWaveSynthesizer();
        var advisor = new FakeInGameAdvisor("Vlandiya Öncüsü için statik doğrudan yükseltme yolu bulunamadı.");

        using var service = new VoiceSessionService(
            new SpeechSettings { MaxSpeechSeconds = 10 },
            captureFactory,
            transcriber,
            synthesizer,
            player,
            advisor,
            historyStore: history);

        var start = service.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
        Require(start.Accepted, "Voice recording start failed.");

        var stopRec = service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
        Require(stopRec.Accepted, "StopRecording failed.");

        // Wait until audio player actively enters PlayAsync.
        Require(player.PlaybackStarted.Wait(TimeSpan.FromSeconds(5)), "Fake audio player did not start playback.");
        var duringStatus = service.GetStatus();
        Require(string.Equals(duringStatus.State, "Speaking", StringComparison.Ordinal), "Expected Speaking state during playback.");

        // 7. Stop playback immediately -> cancels PlayAsync token & releases resources!
        var stopPlay = service.StopPlaybackAsync().GetAwaiter().GetResult();
        Require(stopPlay.Accepted && stopPlay.StatusLabelTr == VoiceSessionService.LabelPlaybackStopped,
            $"StopPlaybackAsync must succeed with 'Seslendirme durduruldu.', got Accepted={stopPlay.Accepted}, Label={stopPlay.StatusLabelTr}");
        Require(player.PlaybackCancelled.Wait(TimeSpan.FromSeconds(3)), "PlayAsync token was not cancelled immediately.");
        Require(player.ResourcesReleased, "Audio playback resources must be released on cancellation.");

        // Repeated StopPlaybackAsync when already stopped is a safe idempotent no-op.
        var secondStop = service.StopPlaybackAsync().GetAwaiter().GetResult();
        Require(!secondStop.Accepted, "Repeated StopPlaybackAsync when idle must not execute another stop.");

        // 8. Completed Gemini text response MUST remain visible in F10 ConversationHistoryStore & VoiceStatus!
        var afterStatus = service.GetStatus();
        Require(!afterStatus.IsBusy && afterStatus.Answer == "Vlandiya Öncüsü için statik doğrudan yükseltme yolu bulunamadı.",
            "Completed Gemini text response must remain preserved in VoiceStatus after speech interruption.");
        var snapshot = history.GetSnapshot();
        Require(snapshot.Entries.Count == 1 &&
                snapshot.Entries[0].Stage == ConversationStage.Completed &&
                snapshot.Entries[0].UserQuestion == "valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?" &&
                snapshot.Entries[0].AssistantResponse == "Vlandiya Öncüsü için statik doğrudan yükseltme yolu bulunamadı.",
            "Interrupting Piper playback must preserve raw transcript and completed answer in F10 history.");

        // 9. Older cancelled playback session cannot continue; new interaction works cleanly!
        Require(player.CompletedNormallyCount == 0 && player.CancelledCount == 1,
            "Cancelled older playback session must not complete normally.");

        var nextStart = service.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: false));
        Require(nextStart.Accepted && !string.Equals(nextStart.SessionId, start.SessionId, StringComparison.Ordinal),
            "New voice interaction after playback interruption must start cleanly.");
        service.CancelAsync().GetAwaiter().GetResult();
    }

    private static void TestF10TimelinePreservesRawTranscriptWithResolutionSummary()
    {
        var entries = new[]
        {
            new CompanionConversationEntry(
                interactionId: "v-raw-01",
                source: "Sesli",
                stage: "Completed",
                statusLabelTr: "Yanıt hazır.",
                userQuestion: "valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?",
                assistantResponse: "Vlandiya Öncüsü için doğrudan yükseltme yolu bulunamadı. Eşkıya için adayları netleştir.",
                errorStage: "",
                errorMessageTr: "",
                ttsWarningTr: "",
                contextStatusLabelTr: "Canlı kampanya bağlamı kullanılıyor.",
                elapsedMilliseconds: 1420,
                resolutionSummaryTr: "Tespit edilen birlik: Vlandiya Öncüsü (vlandian_vanguard)\nBelirsiz birlik: \"eşkiya\" (4 aday)")
        };

        var formatted = AdvisorOverlayStateMachine.FormatConversationTimeline(entries);
        Require(formatted.Contains("Sen: valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?", StringComparison.Ordinal),
            "F10 timeline must preserve raw Whisper transcript verbatim.");
        Require(formatted.Contains("Tespit edilen birlik: Vlandiya Öncüsü (vlandian_vanguard)", StringComparison.Ordinal),
            "F10 timeline must display resolved canonical entity summary.");
        Require(formatted.Contains("Belirsiz birlik: \"eşkiya\" (4 aday)", StringComparison.Ordinal),
            "F10 timeline must display ambiguity notice.");
    }

    private static void TestWorldContextCollectorAndV6RoundTrip()
    {
        var raw = new RawWorldContextData
        {
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerPartyStrength = 160.4f,
            PlayerHealthyTroopCount = 72,
            CurrentSettlementId = "town_ES3",
            CurrentSettlementName = "Poros",
            Settlements = new[]
            {
                new RawSettlementInfo
                {
                    SettlementId = "town_ES3",
                    Name = "Poros",
                    SettlementType = SettlementTypes.Town,
                    OwnerFactionName = "Güney İmparatorluğu",
                    IsAtWarWithPlayer = true,
                    GarrisonCount = 0,
                    MilitiaCount = 150,
                    WallLevel = 2
                },
                new RawSettlementInfo
                {
                    SettlementId = "castle_unk",
                    Name = "Bilinmeyen Kale",
                    SettlementType = SettlementTypes.Castle,
                    GarrisonCount = null,
                    MilitiaCount = null
                }
            }
        };

        var world = WorldContextCollector.BuildWorldContextSnapshot(raw, sourceAvailable: true);
        Require(world.CaptureStatus == WorldContextCaptureStatus.Complete && world.Settlements.Count == 2,
            "WorldContextCollector failed to build Complete snapshot.");

        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var snap = CampaignSnapshotFactory.CreateActiveV6Snapshot(
            sessionId: "gb-v6-col",
            capturedAtUtc: now,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: 10000,
            troopCount: 0,
            roster: new PartyRosterSnapshot { CaptureStatus = PartyRosterCaptureStatus.Complete, Entries = Array.Empty<PartyRosterEntry>(), CapturedTotalCount = 0, CapturedWoundedCount = 0, DiagnosticCodes = Array.Empty<string>() },
            prisonerRoster: new PrisonerRosterSnapshot { CaptureStatus = PrisonerRosterCaptureStatus.Complete, Entries = Array.Empty<PrisonerRosterEntry>(), CapturedTotalCount = 0, DiagnosticCodes = Array.Empty<string>() },
            worldContext: world);

        var json = SnapshotJsonSerializer.Serialize(snap);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), now);
        Require(parsed.IsValid && parsed.Snapshot != null && parsed.Snapshot.WorldContext != null,
            "V6 snapshot from WorldContextCollector failed Web SnapshotJsonParser: " + string.Join("; ", parsed.Errors));

        var poros = parsed.Snapshot.WorldContext.Settlements.Single(s => s.SettlementId == "town_ES3");
        var unk = parsed.Snapshot.WorldContext.Settlements.Single(s => s.SettlementId == "castle_unk");
        Require(poros.GarrisonCount == 0 && poros.MilitiaCount == 150, "Genuine 0 garrison lost in V6 collector round-trip.");
        Require(unk.GarrisonCount == null && unk.MilitiaCount == null, "Null garrison lost in V6 collector round-trip.");
    }

    private sealed class BlockingFakeAudioPlayer : IAudioPlayer
    {
        public ManualResetEventSlim PlaybackStarted { get; } = new(false);
        public ManualResetEventSlim PlaybackCancelled { get; } = new(false);
        public bool ResourcesReleased { get; private set; }
        public int CancelledCount { get; private set; }
        public int CompletedNormallyCount { get; private set; }

        public async Task PlayAsync(string wavePath, CancellationToken cancellationToken = default)
        {
            PlaybackStarted.Set();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                CompletedNormallyCount++;
            }
            catch (OperationCanceledException)
            {
                CancelledCount++;
                PlaybackCancelled.Set();
                throw;
            }
            finally
            {
                ResourcesReleased = true;
            }
        }
    }

    private sealed class FakeAudibleCaptureFactory : IAudioCaptureFactory
    {
        public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() =>
            new[] { new MicrophoneDeviceInfo(0, "Test Mic", 1) };

        public SelectedMicrophoneStatus DescribeSelectedDevice(int deviceNumber) =>
            new(true, 0, "Test Mic", "Mikrofon: Test Mic (0)");

        public IAudioCaptureSession Create(string wavePath, int deviceNumber) =>
            new FakeAudibleCaptureSession(wavePath);
    }

    private sealed class FakeAudibleCaptureSession : IAudioCaptureSession
    {
        private readonly string _wavePath;
        public Task<Exception> Stopped => Task.FromResult<Exception>(null);
        public FakeAudibleCaptureSession(string wavePath) => _wavePath = wavePath;
        public void Start() => File.WriteAllBytes(_wavePath, new byte[64]);
        public Task<PcmSpeechDetector> StopAsync()
        {
            var detector = new PcmSpeechDetector();
            var pcm = new byte[16000]; // 0.5 sec @ 16kHz 16-bit mono
            for (var i = 0; i < pcm.Length; i += 2)
            {
                pcm[i] = 0x00;
                pcm[i + 1] = 0x40;
            }
            detector.Add(pcm);
            return Task.FromResult(detector);
        }
        public void Dispose() { }
    }

    private sealed class FakeRawTranscriber : ISpeechTranscriber
    {
        private readonly string _raw;
        public FakeRawTranscriber(string raw) => _raw = raw;
        public bool IsWhisperAvailable => true;
        public string LastVadFallbackNote => null;
        public SpeechAvailabilitySnapshot GetAvailabilitySnapshot() =>
            new("root", WhisperAvailabilityCode.Ready, "Hazır", "w.exe", true, "m.bin", true, PiperAvailabilityCode.Ready, "Hazır", "p.exe", true, "v.onnx", true, true);
        public Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(_raw);
    }

    private sealed class FakeWaveSynthesizer : ISpeechSynthesizer
    {
        public bool IsPiperAvailable => true;
        public Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default)
        {
            File.WriteAllBytes(wavePath, new byte[64]);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeInGameAdvisor : IInGameAdvisorService
    {
        private readonly string _answer;
        private CalradiaAI.Advisor.Providers.AdvisorRoutingMode _mode = CalradiaAI.Advisor.Providers.AdvisorRoutingMode.Auto;
        public FakeInGameAdvisor(string answer) => _answer = answer;
        public Task<InGameAdvisorStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new InGameAdvisorStatusResponse(true, "Fake", "fake", "ok", "ok", "Live", true, false, false, "connected", "notice"));
        public Task<InGameAdvisorAskResponse> AskAsync(string question, bool useCampaignContext, CancellationToken cancellationToken = default, string interactionId = null, bool recordInHistory = true) =>
            Task.FromResult(new InGameAdvisorAskResponse(true, _answer, null, "Fake", "fake", "ok", "Live", 120, "notice", interactionId, 1, "Tespit edilen birlik: Vlandiya Öncüsü (vlandian_vanguard)", "Gemma 4 26B", false));
        public CalradiaAI.Advisor.Providers.AdvisorRoutingMode GetRoutingMode() => _mode;
        public CalradiaAI.Advisor.Providers.AdvisorRoutingMode SetRoutingMode(CalradiaAI.Advisor.Providers.AdvisorRoutingMode mode) => _mode = mode;
        public CalradiaAI.Advisor.Providers.AdvisorUsageReport GetUsageReport() => null;
        public Task<(bool Succeeded, string MessageTr)> TestApiKeyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult((true, "Tamam"));
        public void ClearHistory() { }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
