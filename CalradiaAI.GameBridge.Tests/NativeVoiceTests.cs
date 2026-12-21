using System.Net;
using System.Net.Http;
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

internal static class NativeVoiceTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests() =>
    [
        ("Phase 10 AdvisorOverlayConfig supports configurable F8 PTT, collision fallback, duration clamp, and TTS flag", CheckVoiceConfig),
        ("Phase 10 PushToTalkStateMachine handles hold/release, duplicate key-down, missed key-up, max duration, and forced cancel", CheckPushToTalkStateMachine),
        ("Phase 10 VoiceSessionService runs full local Whisper -> Gemini -> Piper pipeline, cleans WAVs, and never sends audio to Gemini", CheckVoiceServiceHappyPathAndCleanup),
        ("Phase 10 VoiceSessionService deduplicates start, enforces max duration auto-stop, and captures context/TTS options atomically", CheckVoiceServiceGuardsAndAtomicOptions),
        ("Phase 10 VoiceSessionService cancels cleanly across Recording, Transcribing, Thinking, and Speaking stages", CheckVoiceServiceCancellationAcrossAllStages),
        ("Phase 10 VoiceSessionService degrades gracefully for missing mic, Whisper, Piper, silent audio, and Gemini errors", CheckVoiceServiceFailuresAndPiperFallback),
        ("Phase 10 AdvisorOverlayStateMachine & Gauntlet XML support Turkish voice labels, Piper toggle, offline fallback, and typed-question regression", CheckOverlayVoiceStateAndXml),
        ("Phase 10 End-to-End synthetic PTT -> CompanionAdvisorClient -> CalradiaAI.Web /api/voice/* -> VoiceSessionService (0 Gemini quota)", CheckSyntheticEndToEndVoicePipeline)
    ];

    private static void CheckVoiceConfig()
    {
        var defaults = new AdvisorOverlayConfig();
        Require(defaults.ToggleKeyName == "F10", "Varsayılan panel tuşu F10 olmalı.");
        Require(defaults.PushToTalkKeyName == "F8", "Varsayılan bas-konuş tuşu F8 olmalı.");
        Require(defaults.FormatPushToTalkShortcutLabel() == "F8", "Bas-konuş etiketi F8 olmalı.");
        Require(defaults.MaxRecordingSeconds == 30, "Varsayılan azami kayıt süresi 30 sn olmalı.");
        Require(defaults.VoiceOutputEnabled, "Sesli yanıt varsayılan olarak açık olmalı.");

        var custom = AdvisorOverlayConfig.ParseJson(
            """{"toggleKey":"F10","pushToTalkKey":"F9","pushToTalkRequireAlt":true,"maxRecordingSeconds":45,"voiceOutputEnabled":false}""");
        Require(custom.PushToTalkKeyName == "F9" && custom.PushToTalkRequireAlt, "Özel PTT tuşu okunamadı.");
        Require(custom.FormatPushToTalkShortcutLabel() == "Alt+F9", "Özel PTT etiketi yanlış: " + custom.FormatPushToTalkShortcutLabel());
        Require(custom.MaxRecordingSeconds == 45, "Özel kayıt süresi okunamadı.");
        Require(!custom.VoiceOutputEnabled, "voiceOutputEnabled=false okunamadı.");

        // Collision with toggleKey must fall back to F8 safely.
        var colliding = AdvisorOverlayConfig.ParseJson("""{"toggleKey":"F10","pushToTalkKey":"F10"}""");
        Require(colliding.ToggleKeyName == "F10" && colliding.PushToTalkKeyName == "F8",
            "Çakışan panel ve bas-konuş tuşları ayrıştırılmadı.");

        // Out-of-range duration clamped cleanly.
        var clampedHigh = AdvisorOverlayConfig.ParseJson("""{"maxRecordingSeconds":999}""");
        Require(clampedHigh.MaxRecordingSeconds == AdvisorOverlayConfig.MaxAllowedRecordingSeconds,
            "Üst kayıt süresi sınırı uygulanmadı.");
        var clampedLow = AdvisorOverlayConfig.ParseJson("""{"maxRecordingSeconds":1}""");
        Require(clampedLow.MaxRecordingSeconds == AdvisorOverlayConfig.DefaultMaxRecordingSeconds,
            "Alt kayıt süresi varsayılana dönmedi.");
    }

    private static void CheckPushToTalkStateMachine()
    {
        var ptt = new PushToTalkStateMachine(maxRecordingSeconds: 10);
        var t0 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

        // 1. Key down starts recording once; duplicate key-down repeats return None.
        Require(ptt.EvaluateTick(true, true, false, true, true, false, t0) == PushToTalkAction.StartRecording,
            "İlk basış kayıt başlatmalı.");
        Require(ptt.IsRecording && ptt.IsHoldingKey, "Kayıt bayrakları ayarlanmadı.");
        Require(ptt.EvaluateTick(true, true, false, true, true, false, t0.AddMilliseconds(100)) == PushToTalkAction.None,
            "Yinelenen key-down ikinci kayıt açmamalı.");
        Require(ptt.EvaluateTick(true, false, false, true, true, false, t0.AddSeconds(2)) == PushToTalkAction.None,
            "Basılı tutma sırasında kayıt sürmeli.");

        // 2. Normal release stops recording.
        Require(ptt.EvaluateTick(false, false, true, true, true, false, t0.AddSeconds(3)) == PushToTalkAction.StopRecording,
            "Tuş bırakılınca kayıt durmalı.");
        Require(!ptt.IsRecording && !ptt.IsHoldingKey, "Bırakma sonrası bayraklar temizlenmeli.");

        // 3. Missed key-up recovery (!isKeyDown even when isKeyReleased == false).
        Require(ptt.EvaluateTick(true, true, false, true, true, false, t0.AddSeconds(5)) == PushToTalkAction.StartRecording,
            "İkinci kayıt başlamalı.");
        Require(ptt.EvaluateTick(false, false, false, true, true, false, t0.AddSeconds(6)) == PushToTalkAction.StopRecording,
            "Kaçırılan key-up olayı !isKeyDown ile toparlanmalı.");

        // 4. Hard max recording duration stops recording AND does not re-trigger while key stays held.
        Require(ptt.EvaluateTick(true, true, false, true, true, false, t0.AddSeconds(10)) == PushToTalkAction.StartRecording,
            "Üçüncü kayıt başlamalı.");
        Require(ptt.EvaluateTick(true, false, false, true, true, false, t0.AddSeconds(20)) == PushToTalkAction.StopRecording,
            "Azami kayıt süresinde otomatik durmalı.");
        Require(!ptt.IsRecording && ptt.IsHoldingKey, "Süre dolunca tuş bırakılana kadar yeniden başlatma kilitlenmeli.");
        Require(ptt.EvaluateTick(true, false, false, true, true, false, t0.AddSeconds(21)) == PushToTalkAction.None,
            "Süre dolduktan sonra tuş basılıyken yeni kayıt başlamamalı.");
        Require(ptt.EvaluateTick(false, false, true, true, true, false, t0.AddSeconds(22)) == PushToTalkAction.None,
            "Tuş bırakılınca kilit temizlenmeli.");
        Require(!ptt.IsHoldingKey, "Tuş bırakıldıktan sonra IsHoldingKey false olmalı.");

        // 5. Forced cancel (ESC / overlay close / campaign end / unload).
        Require(ptt.EvaluateTick(true, true, false, true, true, false, t0.AddSeconds(25)) == PushToTalkAction.StartRecording,
            "Dördüncü kayıt başlamalı.");
        Require(ptt.EvaluateTick(true, false, false, true, true, forceCancel: true, t0.AddSeconds(26)) == PushToTalkAction.Cancel,
            "Zorunlu iptal Cancel döndürmeli.");
        Require(!ptt.IsRecording, "İptal sonrası IsRecording false olmalı.");
    }

    private static void CheckVoiceServiceHappyPathAndCleanup()
    {
        var harness = CreateServiceHarness();
        harness.AdvisorProvider.NextAnswer = "## Özet\n- **Vlandiya** süvarileri güçlü (`vlandian_vanguard`).";

        var start = harness.Service.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
        Require(start.Accepted && !start.AlreadyRecording && start.State == "Recording" && start.StatusLabelTr == "Dinleniyor",
            "Kayıt başlangıcı beklenen durumda değil: " + start.StatusLabelTr);
        Require(!string.IsNullOrWhiteSpace(harness.CaptureFactory.LastOutputWavPath) && File.Exists(harness.CaptureFactory.LastOutputWavPath),
            "Geçici mikrofon WAV dosyası oluşturulmadı.");

        var micWavPath = harness.CaptureFactory.LastOutputWavPath;

        var stop = harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
        Require(stop.Accepted && stop.State == "Stopping" && stop.StatusLabelTr == "Kayıt durduruluyor",
            "Durdurma aşaması beklenen durumda değil.");

        harness.Service.CurrentPipelineTask.GetAwaiter().GetResult();

        var finalStatus = harness.Service.GetStatus();
        Require(finalStatus.State == "Idle" && finalStatus.StatusLabelTr == "Hazır" && !finalStatus.IsBusy,
            "Tamamlanan oturum Hazır durumuna dönmedi: " + finalStatus.State + " / " + finalStatus.StatusLabelTr);
        Require(finalStatus.Transcript == "Ordumun mevcut kompozisyonu nasıl?", "Transkript korunmadı.");
        Require(finalStatus.Answer == "## Özet\n- **Vlandiya** süvarileri güçlü (`vlandian_vanguard`).",
            "Ham Markdown yanıt Gauntlet için korunmadı.");
        Require(string.IsNullOrWhiteSpace(finalStatus.TtsWarningTr), "Piper hazırken uyarı oluşmamalı.");

        // Zero microphone bytes ever sent to Gemini!
        Require(harness.AdvisorProvider.AskCalls == 1 && harness.AdvisorProvider.LastScreenshot == null,
            "Gemini'ye ses/ekran baytı gönderilmemeliydi.");
        Require(harness.AdvisorProvider.LastQuestion == "Ordumun mevcut kompozisyonu nasıl?",
            "Gemini yalnızca Whisper metnini almalıydı.");
        Require(harness.AdvisorProvider.LastContext != null && harness.AdvisorProvider.LastContext.Campaign.PlayerName == "Geralt",
            "Canlı kampanya bağlamı Gemini'ye iletilmedi.");

        // Piper received Markdown-stripped speech text and played it.
        Require(harness.Synthesizer.SynthesizeCalls == 1 && harness.AudioPlayer.PlayCalls == 1,
            "Piper sentezi ve oynatımı çalışmadı.");
        Require(!harness.Synthesizer.LastSpokenInput.Contains("**", StringComparison.Ordinal) &&
                !harness.Synthesizer.LastSpokenInput.Contains("##", StringComparison.Ordinal),
            "Piper metnindeki Markdown temizlenmedi: " + harness.Synthesizer.LastSpokenInput);

        // Both temp WAV files MUST be cleaned up in finally blocks.
        Require(!File.Exists(micWavPath), "Geçici mikrofon WAV dosyası silinmedi: " + micWavPath);
        Require(!string.IsNullOrWhiteSpace(harness.Synthesizer.LastWavePath) && !File.Exists(harness.Synthesizer.LastWavePath),
            "Geçici Piper TTS WAV dosyası silinmedi: " + harness.Synthesizer.LastWavePath);
    }

    private static void CheckVoiceServiceGuardsAndAtomicOptions()
    {
        var delayTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = CreateServiceHarness(delayAsync: (_, ct) =>
        {
            ct.Register(() => delayTcs.TrySetCanceled(ct));
            return delayTcs.Task;
        });

        // 1. Context OFF + Speak OFF captured atomically at start.
        var start1 = harness.Service.StartRecording(new VoiceStartRequest(UseCampaignContext: false, SpeakAnswer: false, MaxDurationSeconds: 5));
        Require(start1.Accepted && !start1.AlreadyRecording, "İlk kayıt başlamadı.");

        // 2. Duplicate start while already recording must be idempotent and NOT open a second mic stream.
        var dup = harness.Service.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
        Require(dup.Accepted && dup.AlreadyRecording && dup.SessionId == start1.SessionId,
            "Yinelenen start aynı oturumu korumalı.");
        Require(harness.CaptureFactory.CreateCalls == 1, "İkinci mikrofon akışı açılmamalıydı.");

        // 3. Max-duration timer fires automatically -> stops recording & runs pipeline with captured OFF flags.
        delayTcs.TrySetResult();
        WaitUntil(() => harness.Service.GetStatus().State == "Idle" && harness.AdvisorProvider.AskCalls == 1,
            TimeSpan.FromSeconds(3), "Azami kayıt süresi otomatik durdurması çalışmadı.");
        harness.Service.CurrentPipelineTask.GetAwaiter().GetResult();

        Require(harness.AdvisorProvider.LastContext == null,
            "Kayıt başlangıcındaki useCampaignContext=false korunmadı (bağlam sızdı).");
        Require(harness.Synthesizer.SynthesizeCalls == 0 && harness.AudioPlayer.PlayCalls == 0,
            "Kayıt başlangıcındaki speakAnswer=false korunmadı (Piper çağrıldı).");
    }

    private static void CheckVoiceServiceCancellationAcrossAllStages()
    {
        // Stage 1: Cancel while Recording
        {
            var harness = CreateServiceHarness();
            var start = harness.Service.StartRecording();
            Require(start.Accepted, "Kayıt başlamadı.");
            var wavPath = harness.CaptureFactory.LastOutputWavPath;

            var cancel = harness.Service.CancelAsync().GetAwaiter().GetResult();
            Require(cancel.Accepted && cancel.State == "Cancelled" && cancel.StatusLabelTr == "İptal edildi",
                "Kayıt iptali başarısız: " + cancel.StatusLabelTr);
            Require(harness.CaptureFactory.LastSession.Disposed, "Kayıt oturumu serbest bırakılmadı.");
            Require(!File.Exists(wavPath), "İptal edilen kaydın geçici WAV dosyası silinmedi.");
            Require(harness.Transcriber.TranscribeCalls == 0 && harness.AdvisorProvider.AskCalls == 0,
                "İptal sonrası Whisper/Gemini çalışmamalı.");
        }

        // Stage 2: Cancel while Transcribing (Whisper)
        {
            var enteredWhisper = new ManualResetEventSlim(false);
            var harness = CreateServiceHarness();
            harness.Transcriber.OnTranscribeAsync = async (_, ct) =>
            {
                enteredWhisper.Set();
                await Task.Delay(Timeout.Infinite, ct);
                return "asla";
            };

            var start = harness.Service.StartRecording();
            var wavPath = harness.CaptureFactory.LastOutputWavPath;
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            Require(enteredWhisper.Wait(TimeSpan.FromSeconds(3)), "Whisper aşamasına girilmedi.");
            Require(harness.Service.GetStatus().StatusLabelTr == "Konuşma metne dönüştürülüyor",
                "Whisper durum etiketi yanlış.");

            var cancel = harness.Service.CancelAsync().GetAwaiter().GetResult();
            Require(cancel.State == "Cancelled" && cancel.StatusLabelTr == "İptal edildi",
                "Whisper iptal durumu yanlış.");
            Require(!File.Exists(wavPath), "Whisper iptalinde geçici WAV silinmedi.");
            Require(harness.AdvisorProvider.AskCalls == 0, "Whisper iptalinde Gemini çağrılmamalı.");
        }

        // Stage 3: Cancel while Thinking (Gemini)
        {
            var enteredGemini = new ManualResetEventSlim(false);
            var harness = CreateServiceHarness();
            harness.AdvisorProvider.OnAskAsync = async (_, _, _, ct) =>
            {
                enteredGemini.Set();
                await Task.Delay(Timeout.Infinite, ct);
                return "asla";
            };

            var start = harness.Service.StartRecording();
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            Require(enteredGemini.Wait(TimeSpan.FromSeconds(3)), "Gemini aşamasına girilmedi.");
            Require(harness.Service.GetStatus().StatusLabelTr == VoiceSessionService.LabelThinking,
                "Danışman düşünme durum etiketi yanlış.");

            var cancel = harness.Service.CancelAsync().GetAwaiter().GetResult();
            Require(cancel.State == "Cancelled" && cancel.StatusLabelTr == "İptal edildi",
                "Gemini iptal durumu yanlış.");
            Require(harness.Synthesizer.SynthesizeCalls == 0, "Gemini iptalinde Piper çağrılmamalı.");
        }

        // Stage 4: Cancel while Speaking (Piper playback)
        {
            var enteredPlay = new ManualResetEventSlim(false);
            var harness = CreateServiceHarness();
            harness.AudioPlayer.OnPlayAsync = async (_, ct) =>
            {
                enteredPlay.Set();
                await Task.Delay(Timeout.Infinite, ct);
            };

            var start = harness.Service.StartRecording();
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            Require(enteredPlay.Wait(TimeSpan.FromSeconds(3)), "Piper oynatma aşamasına girilmedi.");
            Require(harness.Service.GetStatus().StatusLabelTr == "Yanıt seslendiriliyor",
                "Oynatma durum etiketi yanlış.");
            var ttsPath = harness.Synthesizer.LastWavePath;

            var cancel = harness.Service.CancelAsync().GetAwaiter().GetResult();
            Require(cancel.State == "Cancelled" && cancel.StatusLabelTr == "İptal edildi",
                "Oynatma iptal durumu yanlış.");
            Require(!string.IsNullOrWhiteSpace(ttsPath) && !File.Exists(ttsPath),
                "Oynatma iptalinde geçici TTS WAV silinmedi.");
        }
    }

    private static void CheckVoiceServiceFailuresAndPiperFallback()
    {
        // 1. Whisper missing
        {
            var harness = CreateServiceHarness();
            harness.Transcriber.IsWhisperAvailable = false;
            var start = harness.Service.StartRecording();
            Require(!start.Accepted && start.StatusLabelTr == "Whisper modeli bulunamadı",
                "Eksik Whisper mesajı yanlış: " + start.StatusLabelTr);
        }

        // 2. Microphone unavailable
        {
            var harness = CreateServiceHarness();
            harness.CaptureFactory.MicAvailable = false;
            var start = harness.Service.StartRecording();
            Require(!start.Accepted && start.StatusLabelTr == "Mikrofon kullanılamıyor",
                "Eksik mikrofon mesajı yanlış: " + start.StatusLabelTr);
        }

        // 3. Piper missing -> text answer STILL succeeds + Piper warning surfaced!
        {
            var harness = CreateServiceHarness();
            harness.Synthesizer.IsPiperAvailable = false;
            var start = harness.Service.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: true));
            Require(start.Accepted, "Piper eksik olsa bile sesli soru başlamalı.");
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            harness.Service.CurrentPipelineTask.GetAwaiter().GetResult();

            var status = harness.Service.GetStatus();
            Require(status.State == "Idle" && !string.IsNullOrWhiteSpace(status.Answer),
                "Piper eksikken metin yanıtı korunmalıydı.");
            Require(status.TtsWarningTr == "Piper kullanılamıyor",
                "Piper eksik uyarısı beklenen metni içermiyor: " + status.TtsWarningTr);
            Require(harness.AudioPlayer.PlayCalls == 0, "Piper eksikken oynatma çağrılmamalı.");
        }

        // 4. Silent / too-short audio -> clean error, temp WAV deleted, zero Whisper/Gemini calls
        {
            var harness = CreateServiceHarness();
            harness.CaptureFactory.ProduceSilentAudio = true;
            var start = harness.Service.StartRecording();
            var wavPath = harness.CaptureFactory.LastOutputWavPath;
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            harness.Service.CurrentPipelineTask.GetAwaiter().GetResult();

            var status = harness.Service.GetStatus();
            Require(status.State == "Error" && status.ErrorMessageTr.Contains("kısa veya ses algılanmadı", StringComparison.OrdinalIgnoreCase),
                "Sessiz kayıt hata mesajı yanlış: " + status.ErrorMessageTr);
            Require(!File.Exists(wavPath), "Sessiz kaydın geçici WAV dosyası silinmedi.");
            Require(harness.Transcriber.TranscribeCalls == 0 && harness.AdvisorProvider.AskCalls == 0,
                "Sessiz kayıtta Whisper veya Gemini çağrılmamalı.");
        }

        // 5. Gemini HTTP 429 quota error -> clean Turkish error, no Piper playback
        {
            var harness = CreateServiceHarness();
            harness.AdvisorProvider.NextException = new InvalidOperationException(
                "Gemini API istek sınırı veya ücretsiz kota dolmuş olabilir (HTTP 429).");
            var start = harness.Service.StartRecording();
            harness.Service.StopRecordingAsync(start.SessionId).GetAwaiter().GetResult();
            harness.Service.CurrentPipelineTask.GetAwaiter().GetResult();

            var status = harness.Service.GetStatus();
            Require(status.State == "Error" && status.ErrorMessageTr.Contains("429", StringComparison.Ordinal),
                "Gemini 429 hatası doğru iletilmedi: " + status.ErrorMessageTr);
            Require(harness.Synthesizer.SynthesizeCalls == 0, "Hata durumunda Piper çalışmamalı.");
        }
    }

    private static void CheckOverlayVoiceStateAndXml()
    {
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(sm.VoiceOutputEnabled && sm.VoiceStatusText == "Ses: Hazır", "Başlangıç ses durumu yanlış.");
        Require(sm.SubtitleText.Contains("F10", StringComparison.Ordinal) && sm.SubtitleText.Contains("F8", StringComparison.Ordinal),
            "Alt başlık F10 ve F8 bilgilerini içermeli.");

        // Toggle Piper off and back on while idle
        sm.ToggleVoiceOutput();
        Require(!sm.VoiceOutputEnabled, "Piper anahtarı kapanmadı.");
        sm.ToggleVoiceOutput();
        Require(sm.VoiceOutputEnabled, "Piper anahtarı açılmadı.");

        // Offline voice status -> Web bağlantısı yok
        sm.ApplyVoiceStatusResult(new CompanionVoiceStatusResult(
            backendReachable: false, "Error", "Web bağlantısı yok", "", 0, false, false,
            false, "", false, false, 30, true, true, "", "", "", "Warning", 0, "Web bağlantısı yok", "", ""));
        Require(sm.VoiceStatusText == "Ses: Web bağlantısı yok", "Çevrimdışı ses etiketi yanlış: " + sm.VoiceStatusText);

        // Missing Whisper & Piper status does NOT break typed questions!
        sm.ApplyVoiceStatusResult(new CompanionVoiceStatusResult(
            backendReachable: true, "Idle", "Hazır", "", 1, false, false,
            true, "Mic", whisperAvailable: false, piperAvailable: false, 30, true, true, "", "", "", "Neutral", 0, "", "", ""));
        Require(sm.VoiceStatusText == "Ses: Whisper modeli bulunamadı", "Eksik Whisper etiketi yanlış: " + sm.VoiceStatusText);

        sm.QuestionText = "Yazılı soru çalışıyor mu?";
        Require(sm.TryBeginAsk(out var q, out _, out _) && q == "Yazılı soru çalışıyor mu?",
            "Whisper/Piper yokken yazılı soru çalışmaya devam etmeli.");
        sm.ApplyAskResult(q, new CompanionAdvisorAskResult(
            true, "Evet, yazılı soru **sorunsuz** çalışır.", "", "Canlı bağlam", "Live", 800,
            CompanionAdvisorClient.DefaultPrivacyNoticeTr));
        Require(sm.ResponseText.Contains("Evet, yazılı soru sorunsuz çalışır.", StringComparison.Ordinal),
            "Yazılı soru yanıtı biçimlenmedi.");

        // Gauntlet XML bindings check
        var repoRoot = FindRepoRoot();
        var prefabPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml");
        var prefabText = File.ReadAllText(prefabPath, Encoding.UTF8);
        var prefabDoc = XDocument.Parse(prefabText);
        Require(prefabDoc.Root?.Name.LocalName == "Prefab", "Prefab XML geçersiz.");

        foreach (var token in new[]
        {
            "@VoiceStatusText",
            "@VoiceOutputEnabled",
            "@VoiceOutputToggleLabel",
            "@PushToTalkHintText",
            "ExecuteToggleVoiceOutput"
        })
        {
            Require(prefabText.Contains(token, StringComparison.Ordinal), "Gauntlet prefab yeni ses bağlamasını içermiyor: " + token);
        }

        Require(!prefabText.Contains("Ollama", StringComparison.OrdinalIgnoreCase),
            "Gauntlet XML Ollama referansı içermemelidir.");
    }

    private static void CheckSyntheticEndToEndVoicePipeline()
    {
        var fakeAdvisor = new FakeVoiceAdvisorProvider();
        var captureFactory = new FakeAudioCaptureFactory();
        var transcriber = new FakeSpeechTranscriber { NextTranscript = "Geralt'ın ordusu nasıl?" };
        var synthesizer = new FakeSpeechSynthesizer();
        var player = new FakeAudioPlayer();
        var speechSettings = new SpeechSettings { MaxSpeechSeconds = 30 };

        var options = new DashboardOptions();
        var store = new SnapshotStore(TimeProvider.System, options);
        store.ApplyValidatedSnapshot(new CampaignSnapshot
        {
            SchemaVersion = 5,
            SessionId = "voice-e2e-session",
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = "Vlandiya",
            Gold = 350000,
            TroopCount = 29
        });

        var repoProvider = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
        var metadataProvider = new GameDataMetadataProvider(repoProvider);
        var staticRetriever = new StaticGameDataRetriever(repoProvider, metadataProvider);
        var armyAnalysis = new LiveArmyAnalysisService(store, repoProvider, metadataProvider);
        var contextService = new AdvisorContextService(store, armyAnalysis, metadataProvider, staticRetriever, TimeProvider.System);
        var inGameAdvisor = new InGameAdvisorService(contextService, fakeAdvisor);
        var voiceService = new VoiceSessionService(
            speechSettings,
            captureFactory,
            transcriber,
            synthesizer,
            player,
            inGameAdvisor);

        var liveApp = WebDashboardApp.Create(
            args: ["--logging:loglevel:default=Warning"],
            portOverride: 0,
            advisorProviderOverride: fakeAdvisor,
            voiceSessionServiceOverride: voiceService);

        liveApp.StartAsync().GetAwaiter().GetResult();
        try
        {
            var server = (Microsoft.AspNetCore.Hosting.Server.IServer)liveApp.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer));
            var address = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>().Addresses.First();

            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var client = new CompanionAdvisorClient(http, new Uri(address, UriKind.Absolute));
            var ptt = new PushToTalkStateMachine(30);
            var overlayState = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());

            // 1. Initial readiness check (0 Gemini calls)
            var initVoiceStatus = client.GetVoiceStatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(initVoiceStatus.BackendReachable && initVoiceStatus.State == "Idle" &&
                    initVoiceStatus.MicrophoneAvailable && initVoiceStatus.WhisperAvailable && initVoiceStatus.PiperAvailable,
                "Başlangıç ses durumu hazır değil.");
            Require(fakeAdvisor.AskCalls == 0, "Durum sorgusu Gemini kotası harcamamalı.");

            // 2. Simulate F8 press -> start voice recording -> release -> stop -> poll until Idle
            var t0 = DateTimeOffset.UtcNow;
            Require(ptt.EvaluateTick(true, true, false, true, true, false, t0) == PushToTalkAction.StartRecording,
                "PTT başlangıç aksiyonu yanlış.");
            Require(overlayState.TryBeginVoiceRecording(out var useCtx, out var speakAns) && useCtx && speakAns,
                "Overlay ses kaydı başlatamadı.");

            var startResp = client.StartVoiceRecordingAsync(useCtx, speakAns, 30, CancellationToken.None).GetAwaiter().GetResult();
            overlayState.ApplyVoiceStartResult(startResp);
            Require(startResp.BackendReachable && startResp.Accepted && overlayState.IsVoiceRecording &&
                    overlayState.VoiceStatusText == "Ses: Dinleniyor",
                "Uçtan uca ses kaydı başlamadı.");

            Require(ptt.EvaluateTick(false, false, true, true, true, false, t0.AddSeconds(2)) == PushToTalkAction.StopRecording,
                "PTT bırakma aksiyonu yanlış.");
            overlayState.MarkVoiceStopping();

            var stopResp = client.StopVoiceRecordingAsync(startResp.SessionId, CancellationToken.None).GetAwaiter().GetResult();
            Require(stopResp.BackendReachable && stopResp.Accepted, "Stop isteği reddedildi.");

            voiceService.CurrentPipelineTask.GetAwaiter().GetResult();

            var finalVoiceStatus = client.GetVoiceStatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            overlayState.ApplyVoiceStatusResult(finalVoiceStatus);

            Require(!overlayState.IsBusy && overlayState.VoiceStatusText == "Ses: Hazır",
                "Uçtan uca sesli tur sonrası overlay Hazır değil: " + overlayState.VoiceStatusText);
            Require(overlayState.ResponseText.Contains("Sesli Soru:\nGeralt'ın ordusu nasıl?", StringComparison.Ordinal),
                "Sesli soru metni overlay yanıtında yok: " + overlayState.ResponseText);
            Require(overlayState.ResponseText.Contains("Geralt için canlı bağlamlı sesli yanıt hazır.", StringComparison.Ordinal),
                "Gemini yanıtı overlay'de görünmüyor: " + overlayState.ResponseText);
            Require(fakeAdvisor.LastScreenshot == null && fakeAdvisor.LastContext?.Campaign.PlayerName == "Geralt",
                "Uçtan uca ses turunda canlı bağlam veya ses sınırı ihlal edildi.");
            Require(synthesizer.SynthesizeCalls == 1 && player.PlayCalls == 1, "Piper TTS uçtan uca çalışmadı.");

            // 3. Context OFF voice turn
            transcriber.NextTranscript = "Genel süvari taktiği nedir?";
            var startOff = client.StartVoiceRecordingAsync(false, false, 30, CancellationToken.None).GetAwaiter().GetResult();
            Require(startOff.Accepted, "Bağlamsız ses kaydı başlamadı.");
            client.StopVoiceRecordingAsync(startOff.SessionId, CancellationToken.None).GetAwaiter().GetResult();
            voiceService.CurrentPipelineTask.GetAwaiter().GetResult();
            Require(fakeAdvisor.LastContext == null, "Bağlam kapalı ses turunda context null olmalıydı.");
            Require(synthesizer.SynthesizeCalls == 1, "speakAnswer=false iken Piper tekrar çağrılmamalıydı.");

            // 4. Shared history clear endpoint clears shared IAdvisorProvider history
            Require(client.ClearHistoryAsync(CancellationToken.None).GetAwaiter().GetResult() && fakeAdvisor.ClearHistoryCalls == 1,
                "Geçmiş temizleme ortak sağlayıcıya ulaşmadı.");

            // 5. Validation guards: malformed JSON -> 400, oversized body -> 413
            var badReq = http.PostAsync(
                new Uri(new Uri(address), "/api/voice/start"),
                new StringContent("{invalid-json", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Require(badReq.StatusCode == HttpStatusCode.BadRequest, "Bozuk JSON 400 döndürmeli.");

            var hugeReq = http.PostAsync(
                new Uri(new Uri(address), "/api/voice/start"),
                new StringContent("{\"x\":\"" + new string('a', 5000) + "\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Require(hugeReq.StatusCode == HttpStatusCode.RequestEntityTooLarge, "Büyük gövde 413 döndürmeli.");

            // 6. Offline client returns clean "Web bağlantısı yok"
            using var offlineHttp = new HttpClient(new StubFailingHandler());
            var offlineClient = new CompanionAdvisorClient(offlineHttp, new Uri("http://127.0.0.1:5187"));
            var offlineStart = offlineClient.StartVoiceRecordingAsync(true, true, 30, CancellationToken.None).GetAwaiter().GetResult();
            Require(!offlineStart.BackendReachable && offlineStart.StatusLabelTr == "Web bağlantısı yok",
                "Çevrimdışı hata mesajı yanlış: " + offlineStart.StatusLabelTr);
        }
        finally
        {
            liveApp.StopAsync().GetAwaiter().GetResult();
            liveApp.DisposeAsync().AsTask().GetAwaiter().GetResult();
            voiceService.Dispose();
        }
    }

    private static VoiceServiceHarness CreateServiceHarness(
        Func<TimeSpan, CancellationToken, Task> delayAsync = null)
    {
        var options = new DashboardOptions();
        var store = new SnapshotStore(TimeProvider.System, options);
        store.ApplyValidatedSnapshot(new CampaignSnapshot
        {
            SchemaVersion = 5,
            SessionId = "voice-unit-session",
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = "Vlandiya",
            Gold = 125000,
            TroopCount = 29
        });

        var repoProvider = new SharedGameDataRepositoryProvider(options, NullLogger<SharedGameDataRepositoryProvider>.Instance);
        var metadataProvider = new GameDataMetadataProvider(repoProvider);
        var staticRetriever = new StaticGameDataRetriever(repoProvider, metadataProvider);
        var armyAnalysis = new LiveArmyAnalysisService(store, repoProvider, metadataProvider);
        var contextService = new AdvisorContextService(store, armyAnalysis, metadataProvider, staticRetriever, TimeProvider.System);
        var advisorProvider = new FakeVoiceAdvisorProvider();
        var advisorService = new InGameAdvisorService(contextService, advisorProvider);
        var captureFactory = new FakeAudioCaptureFactory();
        var transcriber = new FakeSpeechTranscriber();
        var synthesizer = new FakeSpeechSynthesizer();
        var audioPlayer = new FakeAudioPlayer();
        var settings = new SpeechSettings { MaxSpeechSeconds = 30 };

        var service = new VoiceSessionService(
            settings,
            captureFactory,
            transcriber,
            synthesizer,
            audioPlayer,
            advisorService,
            delayAsync);

        return new VoiceServiceHarness(service, captureFactory, transcriber, synthesizer, audioPlayer, advisorProvider);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ROADMAP.md")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private static void WaitUntil(Func<bool> predicate, TimeSpan timeout, string message)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (predicate()) return;
            Thread.Sleep(15);
        }

        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class VoiceServiceHarness(
        VoiceSessionService service,
        FakeAudioCaptureFactory captureFactory,
        FakeSpeechTranscriber transcriber,
        FakeSpeechSynthesizer synthesizer,
        FakeAudioPlayer audioPlayer,
        FakeVoiceAdvisorProvider advisorProvider)
    {
        public VoiceSessionService Service { get; } = service;
        public FakeAudioCaptureFactory CaptureFactory { get; } = captureFactory;
        public FakeSpeechTranscriber Transcriber { get; } = transcriber;
        public FakeSpeechSynthesizer Synthesizer { get; } = synthesizer;
        public FakeAudioPlayer AudioPlayer { get; } = audioPlayer;
        public FakeVoiceAdvisorProvider AdvisorProvider { get; } = advisorProvider;
    }

    private sealed class FakeAudioCaptureFactory : IAudioCaptureFactory
    {
        public bool MicAvailable { get; set; } = true;
        public bool ProduceSilentAudio { get; set; }
        public int CreateCalls { get; private set; }
        public string LastOutputWavPath { get; private set; }
        public FakeAudioCaptureSession LastSession { get; private set; }

        public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() =>
            MicAvailable
                ? [new MicrophoneDeviceInfo(0, "Synthetic Test Mic", 1)]
                : Array.Empty<MicrophoneDeviceInfo>();

        public SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex)
        {
            return new SelectedMicrophoneStatus(
                IsValid: MicAvailable,
                DeviceIndex: MicAvailable ? 0 : -1,
                DeviceName: MicAvailable ? "Synthetic Test Mic" : "Bulunamadı",
                DisplayLabelTr: MicAvailable ? "Mikrofon: Synthetic Test Mic (0)" : "Mikrofon kullanılamıyor");
        }

        public IAudioCaptureSession Create(string outputWavPath, int deviceNumber)
        {
            CreateCalls++;
            LastOutputWavPath = outputWavPath;
            File.WriteAllBytes(outputWavPath, Encoding.ASCII.GetBytes("RIFF0000WAVE"));
            LastSession = new FakeAudioCaptureSession(ProduceSilentAudio);
            return LastSession;
        }
    }

    private sealed class FakeAudioCaptureSession : IAudioCaptureSession
    {
        private readonly bool _silent;
        private readonly TaskCompletionSource<Exception> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Started { get; private set; }
        public bool Disposed { get; private set; }
        public Task<Exception> Stopped => _stopped.Task;

        public FakeAudioCaptureSession(bool silent)
        {
            _silent = silent;
        }

        public void Start()
        {
            Started = true;
        }

        public Task<PcmSpeechDetector> StopAsync()
        {
            var detector = new PcmSpeechDetector();
            if (!_silent)
            {
                // 1 second of clearly audible 16kHz 16-bit mono PCM (32,000 bytes)
                var pcm = new byte[32000];
                for (var i = 0; i < pcm.Length; i += 2)
                {
                    short sample = (short)((i % 4 == 0) ? 12000 : -12000);
                    pcm[i] = (byte)(sample & 0xFF);
                    pcm[i + 1] = (byte)((sample >> 8) & 0xFF);
                }

                detector.Add(pcm);
            }

            _stopped.TrySetResult(null);
            return Task.FromResult(detector);
        }

        public void Dispose()
        {
            Disposed = true;
            _stopped.TrySetResult(null);
        }
    }

    private sealed class FakeSpeechTranscriber : ISpeechTranscriber
    {
        public bool IsWhisperAvailable { get; set; } = true;
        public string LastVadFallbackNote => null;
        public int TranscribeCalls { get; private set; }
        public string NextTranscript { get; set; } = "Ordumun mevcut kompozisyonu nasıl?";
        public Func<string, CancellationToken, Task<string>> OnTranscribeAsync { get; set; }

        public SpeechAvailabilitySnapshot GetAvailabilitySnapshot() => new(
            ResolvedSpeechRoot: "synthetic-root",
            WhisperCode: IsWhisperAvailable ? WhisperAvailabilityCode.Ready : WhisperAvailabilityCode.ModelMissing,
            WhisperStatusTr: IsWhisperAvailable ? "Whisper çalışmaya hazır" : "Whisper modeli bulunamadı",
            WhisperExePath: "tools/whisper/whisper-cli.exe",
            WhisperExeExists: true,
            WhisperModelPath: "models/ggml-small.bin",
            WhisperModelExists: IsWhisperAvailable,
            PiperCode: PiperAvailabilityCode.Ready,
            PiperStatusTr: "Piper hazır",
            PiperExePath: "tools/piper/piper.exe",
            PiperExeExists: true,
            PiperVoicePath: "models/tr_TR-dfki-medium.onnx",
            PiperVoiceExists: true,
            PiperVoiceConfigExists: true);

        public async Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
        {
            TranscribeCalls++;
            if (OnTranscribeAsync != null)
            {
                return await OnTranscribeAsync(wavPath, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return NextTranscript;
        }
    }

    private sealed class FakeSpeechSynthesizer : ISpeechSynthesizer
    {
        public bool IsPiperAvailable { get; set; } = true;
        public int SynthesizeCalls { get; private set; }
        public string LastSpokenInput { get; private set; }
        public string LastWavePath { get; private set; }

        public Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default)
        {
            SynthesizeCalls++;
            cancellationToken.ThrowIfCancellationRequested();
            LastSpokenInput = SpeechTextFormatter.FormatForSpeech(text);
            LastWavePath = wavePath;
            File.WriteAllBytes(wavePath, Encoding.ASCII.GetBytes("RIFF0000WAVE"));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAudioPlayer : IAudioPlayer
    {
        public int PlayCalls { get; private set; }
        public Func<string, CancellationToken, Task> OnPlayAsync { get; set; }

        public async Task PlayAsync(string wavePath, CancellationToken cancellationToken = default)
        {
            PlayCalls++;
            if (OnPlayAsync != null)
            {
                await OnPlayAsync(wavePath, cancellationToken).ConfigureAwait(false);
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private sealed class FakeVoiceAdvisorProvider : IAdvisorProvider
    {
        public string ProviderDisplayName => "Gemini Helium";
        public string ModelName => "gemini-helium";
        public int AskCalls { get; private set; }
        public int ClearHistoryCalls { get; private set; }
        public string LastQuestion { get; private set; }
        public byte[] LastScreenshot { get; private set; }
        public AdvisorContextEnvelope LastContext { get; private set; }
        public string NextAnswer { get; set; }
        public Exception NextException { get; set; }
        public Func<string, byte[], AdvisorContextEnvelope, CancellationToken, Task<string>> OnAskAsync { get; set; }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task<string> AskAsync(
            string question,
            byte[] screenshot,
            AdvisorContextEnvelope context,
            CancellationToken cancellationToken = default)
        {
            AskCalls++;
            LastQuestion = question;
            LastScreenshot = screenshot;
            LastContext = context;

            if (OnAskAsync != null)
            {
                return await OnAskAsync(question, screenshot, context, cancellationToken).ConfigureAwait(false);
            }

            if (NextException != null)
            {
                throw NextException;
            }

            if (!string.IsNullOrWhiteSpace(NextAnswer))
            {
                return NextAnswer;
            }

            return context != null
                ? $"**{context.Campaign.PlayerName}** için canlı bağlamlı sesli yanıt hazır."
                : "Genel Bannerlord sesli önerisi hazır.";
        }

        public void ClearHistory()
        {
            ClearHistoryCalls++;
        }
    }

    private sealed class StubFailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Connection refused");
    }
}
