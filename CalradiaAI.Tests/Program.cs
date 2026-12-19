using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Serialization;
using CalradiaAI.Services;

if (args.Contains("--child"))
{
    File.WriteAllText(args[1], Environment.ProcessId.ToString());
    await Task.Delay(Timeout.Infinite);
    return;
}

if (args.Contains("--speech-benchmark"))
{
    await RunSpeechBenchmarkCliAsync(args);
    return;
}

if (args.Contains("--advisor-local"))
{
    await RunLiveAdvisorOllamaScenariosAsync();
    return;
}

if (args.Contains("--foreground"))
{
    Console.WriteLine("Bannerlord'u öne almak için 7 saniyen var.");
    await Task.Delay(TimeSpan.FromSeconds(7));
    var window = ScreenReader.ReadForeground();
    try
    {
        var result = await ScreenReader.CaptureJpegAsync(window, CancellationToken.None);
        Console.WriteLine(window.Describe());
        Console.WriteLine(result.Details);
        using var jpeg = new MemoryStream(result.Jpeg);
        using var image = Image.FromStream(jpeg);
        Require(image.Width == result.Width && image.Height == result.Height, "JPEG boyutları uyuşmadı.");
        if (args.Contains("--local"))
        {
            var advisor = new OllamaAdvisor(new LocalSettings());
            var answer = await Measure("Ollama oyun görüntüsü", () => advisor.AskAsync(
                "Bu görüntüde açıkça görünen bir öğeyi Türkçe, tek kısa cümleyle betimle.", result.Jpeg));
            Console.WriteLine($"JPEG ekli isteğin yanıtı: {answer}");
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var tests = new (string Name, Func<Task> Run)[]
{
    ("Sessizlik, PCM ve Whisper metni", CheckSpeech),
    ("Oyun penceresini başlatıcıdan ayırma", CheckWindowIdentity),
    ("Görüntü baytları ve yalnızca yerel Ollama isteği", CheckImageRequest),
    ("HTTP gövdesi iptali, zaman aşımı ve yeni istek", CheckCancellation),
    ("Yerel yardımcı işlem iptalde kapanır", CheckProcessCancellation),
    ("Faz 7 AdvisorContextClient loopback, proxy/redirect, hata, zaman aşımı, iptal ve bozuk JSON testleri", CheckAdvisorContextClient),
    ("Faz 7 OllamaAdvisor bağlamlı sistem istemi, oturum geçmişi yalıtımı, ekran görüntüsü ve ses yolu sınırı", CheckContextualOllamaAdvisor),
    ("Faz 7 çıktı belirteç sınırı (varsayılan 320, yapılandırılabilirlik) ve done_reason kesilme tespiti", CheckOutputTokenConfigAndTruncationDetection),
    ("Piper TTS Markdown temizleme biçimlendiricisi (SpeechTextFormatter)", CheckSpeechTextFormatter),
    ("Whisper CLI argüman üretimi, CPU varsayılanı, VAD geri dönüşü, SHA256 doğrulama ve WER/CER", CheckWhisperConfigBackendsIntegrityAndMetrics),
    ("Ses yakalama tanıları, mikrofon kimliği ve F8 transkripsiyon inceleme akışı", CheckAudioDiagnosticsMicAndReviewWorkflow)
};
foreach (var test in tests)
{
    await test.Run();
    Console.WriteLine($"GEÇTİ  {test.Name}");
}

if (args.Contains("--local"))
{
    using var bitmap = new Bitmap(384, 384);
    using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.Magenta);
    using var jpeg = new MemoryStream();
    bitmap.Save(jpeg, ImageFormat.Jpeg);
    var advisor = new OllamaAdvisor(new LocalSettings());
    var vision = await Measure("Ollama görüntü", () => advisor.AskAsync(
        "Görüntünün baskın rengi ne? Yalnızca rengi Türkçe yaz.", jpeg.ToArray()));
    Console.WriteLine($"Görsel yanıt: {vision}");
    Require(new[] { "pembe", "mor", "morumsu", "fuşya", "magenta", "eflatun" }
        .Any(color => vision.Contains(color, StringComparison.OrdinalIgnoreCase)),
        "Modelin sentetik görseldeki rengi okuduğu doğrulanamadı.");

    using var wav = new TemporaryFile("test", ".wav");
    var defaults = new LocalSettings();
    var project = Path.GetFullPath("CalradiaAI");
    defaults.WhisperExe = Path.Combine(project, defaults.WhisperExe);
    defaults.WhisperModel = Path.Combine(project, defaults.WhisperModel);
    defaults.PiperExe = Path.Combine(project, defaults.PiperExe);
    defaults.PiperVoice = Path.Combine(project, defaults.PiperVoice);
    var speech = new SpeechServices(defaults);
    await Measure("Piper", async () =>
    {
        await speech.SynthesizeAsync("Merhaba. Bugün hava çok güzel.", wav.Path);
        return true;
    });
    var transcript = await Measure("Whisper", () => speech.TranscribeAsync(wav.Path));
    Console.WriteLine($"Sentetik WAV transkripsiyonu: {transcript}");
    Require(transcript.Contains("hava", StringComparison.OrdinalIgnoreCase), "Beklenen sözcük okunamadı.");
    await Measure("Oynatma", async () => { await SpeechServices.PlayAsync(wav.Path); return true; });
}

static Task CheckSpeech()
{
    var signal = new PcmSpeechDetector();
    Require(signal.SampleCount == 0 && !signal.HasAudibleInput, "Boş PCM konuşma sayıldı.");
    signal.Add(new byte[16000]);
    Require(signal.SampleCount == 8000 && !signal.HasAudibleInput, "Sessiz PCM konuşma sayıldı.");
    var samples = new byte[640];
    for (var i = 0; i < samples.Length; i += 2)
        BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(i), short.MinValue);
    signal.Add(samples);
    Require(signal.HasAudibleInput, "İşaretli PCM örnekleri okunamadı.");
    Require(SpeechServices.CleanTranscript("[Müzik] (sessizlik)…") == "", "Sadece ses işareti gönderildi.");
    Require(SpeechServices.CleanTranscript("[Gürültü] Kaleye ne zaman gidelim?") ==
        "Kaleye ne zaman gidelim?", "Türkçe metin kayboldu.");
    return Task.CompletedTask;
}

static async Task CheckWindowIdentity()
{
    const string verifiedHost = @"D:\Game\TaleWorlds.MountAndBlade.Launcher.exe";
    Require(ScreenReader.IsGameWindowClass("TWApplication") &&
        ScreenReader.IsGameEngine(verifiedHost, @"D:\Game\TaleWorlds.Native.dll"), "Doğrulanan oyun kimliği reddedildi.");
    Require(!ScreenReader.IsGameEngine(verifiedHost, @"D:\Game\TaleWorlds.Library.dll") &&
        !ScreenReader.IsGameEngine(verifiedHost, @"D:\Other\TaleWorlds.Native.dll"), "Oyun motoru kimliği yanlış kabul edildi.");
    Require(!ScreenReader.IsGameWindowClass("Launcher"), "Başlatıcı penceresi kabul edildi.");
    var impostor = new WindowSnapshot(new IntPtr(123), 456, "Launcher", "Mount and Blade II Bannerlord");
    await Expect<InvalidOperationException>(() => ScreenReader.CaptureJpegAsync(impostor, CancellationToken.None));
}

static async Task CheckImageRequest()
{
    byte[] frame = [0xff, 0xd8, 0x42, 0xff, 0xd9];
    var chats = 0;
    using var http = new HttpClient(new StubHandler(async (request, token) =>
    {
        Require(request.RequestUri?.Authority == "127.0.0.1:11434", "İstek yerel değil.");
        if (request.RequestUri?.AbsolutePath == "/api/tags") return Tags();
        Require(request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/api/chat", "Sohbet isteği hatalı.");
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root = body.RootElement;
        Require(root.GetProperty("model").GetString() == "qwen3.5:9b", "Model yanlış.");
        Require(!root.GetProperty("think").GetBoolean() && !root.GetProperty("stream").GetBoolean(), "Model ayarları yanlış.");
        Require(root.GetProperty("keep_alive").GetString() == "0" &&
            root.GetProperty("options").GetProperty("num_predict").GetInt32() == 320, "Kısa yanıt ayarları yanlış.");
        var messages = root.GetProperty("messages");
        if (chats++ == 0)
        {
            var bytes = messages[1].GetProperty("images")[0].GetBytesFromBase64();
            Require(bytes.SequenceEqual(frame), "Görüntü baytları HTTP isteğinde eksik veya farklı.");
        }
        else
        {
            Require(!messages.EnumerateArray().Any(m => m.TryGetProperty("images", out _)),
                "Önceki görüntü tekrar gönderildi.");
        }
        return Answer();
    }));
    var advisor = new OllamaAdvisor(new LocalSettings(), http);
    Require(await advisor.AskAsync("Görüntü", frame) == "Hazır.", "Sohbet yanıtı okunamadı.");
    await advisor.AskAsync("Metin", null);
    var remote = new OllamaAdvisor(new LocalSettings { OllamaUrl = "https://example.invalid" }, http);
    await Expect<InvalidDataException>(() => remote.AskAsync("Metin", frame));
    Require(chats == 2, "Beklenmeyen sohbet isteği.");
}

static async Task CheckCancellation()
{
    for (int scenario = 0; scenario < 2; scenario++)
    {
        using var cancel = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int chats = 0;
        using var http = new HttpClient(new StubHandler((request, _) =>
        {
            if (request.RequestUri?.AbsolutePath == "/api/tags") return Task.FromResult(Tags());
            return Task.FromResult(chats++ == 0
                ? new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StreamContent(new WaitingBody(entered, exited)) }
                : Answer());
        }));
        var advisor = new OllamaAdvisor(new LocalSettings { OllamaTimeoutSeconds = scenario == 0 ? 10 : 1 }, http);
        var requestTask = advisor.AskAsync("Yavaş istek", null, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (scenario == 0)
        {
            cancel.Cancel();
            await Expect<OperationCanceledException>(() => requestTask);
        }
        else
        {
            await Expect<TimeoutException>(() => requestTask.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        Require(exited.Task.IsCompleted, "Gövde okuma iptal edilmedi.");
        Require(await advisor.AskAsync("Yeni istek", null) == "Hazır.", "İptalden sonra yeni istek çalışmadı.");
    }
}

static async Task CheckProcessCancellation()
{
    using var marker = new TemporaryFile("test", ".txt");
    var start = new ProcessStartInfo(Environment.ProcessPath!);
    if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(typeof(StubHandler).Assembly.Location);
    start.ArgumentList.Add("--child");
    start.ArgumentList.Add(marker.Path);
    using var cancel = new CancellationTokenSource();
    var run = ProcessRunner.RunAsync(start, "deneme", cancel.Token);
    try
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        int pid = 0;
        while (!File.Exists(marker.Path) || !int.TryParse(await File.ReadAllTextAsync(marker.Path), out pid))
            await Task.Delay(30, deadline.Token);
        using var child = Process.GetProcessById(pid);
        cancel.Cancel();
        await Expect<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(8)));
        Require(child.HasExited, "Yardımcı süreç iptalden sonra açık kaldı.");
    }
    finally
    {
        cancel.Cancel();
        try { await run; } catch (OperationCanceledException) { }
    }
}

static async Task CheckAdvisorContextClient()
{
    Require(AdvisorContextClient.FixedContextEndpoint.AbsoluteUri == "http://127.0.0.1:5187/api/advisor/context",
        "AdvisorContextClient sabit yerel adresi yanlış.");
    Require(!AdvisorContextClient.DefaultUsesProxy, "AdvisorContextClient proxy kapalı olmalıdır.");
    Require(!AdvisorContextClient.DefaultAllowsAutoRedirect, "AdvisorContextClient yönlendirme kapalı olmalıdır.");

    var sample = BuildSampleAdvisorEnvelope("wpf-session-1");
    var sampleJson = AdvisorJsonSerializer.SerializeEnvelope(sample);

    // 1. Success path
    using (var http = new HttpClient(new StubHandler(async (req, token) =>
    {
        Require(req.Method == HttpMethod.Post &&
                req.RequestUri?.AbsoluteUri == "http://127.0.0.1:5187/api/advisor/context",
            "Beklenmeyen bağlam isteği hedefi.");
        var body = await req.Content!.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(body);
        Require(doc.RootElement.GetProperty("question").GetString() == "Ordum nasıl?", "Soru gövdesi yanlış.");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sampleJson, Encoding.UTF8, "application/json")
        };
    })))
    {
        var client = new AdvisorContextClient(http);
        var res = await client.TryGetContextAsync("  Ordum nasıl?  ");
        Require(res.Succeeded && !res.WebUnreachable && res.Envelope is not null &&
                res.Envelope.Campaign.SessionId == "wpf-session-1",
            "Başarılı bağlam alımı başarısız.");
    }

    // 2. Web unreachable (HttpRequestException) -> graceful fallback
    using (var http = new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("Connection refused"))))
    {
        var client = new AdvisorContextClient(http);
        var res = await client.TryGetContextAsync("Ordum nasıl?");
        Require(!res.Succeeded && res.WebUnreachable && res.Envelope is null,
            "Ulaşılamayan Web sunucusu güvenli geri dönüş sağlamalı.");
    }

    // 3. HTTP 500 -> graceful fallback
    using (var http = new HttpClient(new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)))))
    {
        var client = new AdvisorContextClient(http);
        var res = await client.TryGetContextAsync("Ordum nasıl?");
        Require(!res.Succeeded && res.WebUnreachable && res.Envelope is null, "HTTP 500 güvenli geri dönüş sağlamalı.");
    }

    // 4. Malformed JSON -> graceful fallback
    using (var http = new HttpClient(new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent("{not-json", Encoding.UTF8, "application/json")
    }))))
    {
        var client = new AdvisorContextClient(http);
        var res = await client.TryGetContextAsync("Ordum nasıl?");
        Require(!res.Succeeded && res.WebUnreachable && res.Envelope is null, "Bozuk JSON güvenli geri dönüş sağlamalı.");
    }

    // 5. Internal timeout -> graceful fallback
    using (var http = new HttpClient(new StubHandler(async (_, token) =>
    {
        await Task.Delay(TimeSpan.FromSeconds(5), token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    })))
    {
        var client = new AdvisorContextClient(http, TimeSpan.FromMilliseconds(120));
        var res = await client.TryGetContextAsync("Ordum nasıl?");
        Require(!res.Succeeded && res.WebUnreachable && res.FailureReason == "Timeout",
            "Zaman aşımı güvenli geri dönüş sağlamalı.");
    }

    // 6. Caller cancellation -> propagates OperationCanceledException
    using (var http = new HttpClient(new StubHandler(async (_, token) =>
    {
        await Task.Delay(TimeSpan.FromSeconds(5), token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    })))
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
        var client = new AdvisorContextClient(http, TimeSpan.FromSeconds(5));
        await Expect<OperationCanceledException>(() => client.TryGetContextAsync("Ordum nasıl?", cts.Token));
    }
}

static async Task CheckContextualOllamaAdvisor()
{
    var capturedPayloads = new List<JsonDocument>();
    byte[] frame = [0xff, 0xd8, 0x11, 0xff, 0xd9];

    using var http = new HttpClient(new StubHandler(async (request, token) =>
    {
        Require(request.RequestUri?.Authority == "127.0.0.1:11434", "Ollama isteği yerel değil.");
        if (request.RequestUri?.AbsolutePath == "/api/tags") return Tags();
        var body = await request.Content!.ReadAsStringAsync(token);
        capturedPayloads.Add(JsonDocument.Parse(body));
        return Answer();
    }));

    try
    {
        var advisor = new OllamaAdvisor(new LocalSettings(), http);
        var sessionA = BuildSampleAdvisorEnvelope("campaign-A");
        var sessionB = BuildSampleAdvisorEnvelope("campaign-B");

        // Turn 1: Typed question with Session A context + screenshot
        await advisor.AskAsync("Ordum nasıl?", frame, sessionA);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "campaign:gameBridge:campaign-A",
            "Oturum A geçmişi kaydedilmedi.");

        // Turn 2: Follow-up in SAME Session A keeps history (system + 2 history + 1 user = 4 messages)
        await advisor.AskAsync("Peki süvariler?", null, sessionA);
        Require(advisor.HistoryTurnCount == 2, "Aynı oturumda sohbet geçmişi korunmadı.");

        // Turn 3: Switch to NEW campaign Session B -> previous Session A history MUST be cleared! (system + 1 user = 2 messages)
        await advisor.AskAsync("Yeni kayıtta durum ne?", null, sessionB);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "campaign:gameBridge:campaign-B",
            "Oturum değişikliğinde eski kampanya geçmişi temizlenmedi.");

        // Turn 4: Generic / voice-path / Web-unavailable call (context: null) -> clears Session B history & uses GenericSystemPrompt
        await advisor.AskAsync("Genel soru", null);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "generic",
            "Genel moda geçişte eski kampanya geçmişi temizlenmedi.");

        Require(capturedPayloads.Count == 4, "4 sohbet isteği bekleniyordu.");

        // Inspect Turn 1 payload
        var p1 = capturedPayloads[0].RootElement;
        Require(!p1.GetProperty("think").GetBoolean() && !p1.GetProperty("stream").GetBoolean(), "think/stream ayarları bozuldu.");
        var p1Msgs = p1.GetProperty("messages");
        Require(p1Msgs.GetArrayLength() == 2, "İlk istekte 2 mesaj olmalı.");
        var p1System = p1Msgs[0].GetProperty("content").GetString()!;
        Require(p1System.Contains("[VERI_BASLANGIC]", StringComparison.Ordinal) &&
                p1System.Contains("campaign-A", StringComparison.Ordinal) &&
                p1System.Contains("Ekli oyun ekran görüntüsü", StringComparison.Ordinal) &&
                !p1System.Contains("Ordum nasıl?", StringComparison.Ordinal),
            "Sistem istemi bağlam/görüntü/soru yalıtımı kurallarına uymuyor.");
        Require(p1Msgs[1].GetProperty("images")[0].GetBytesFromBase64().SequenceEqual(frame), "Ekran görüntüsü baytları eksik.");

        // Inspect Turn 2 payload (history preserved in same session, screenshot not re-sent)
        var p2Msgs = capturedPayloads[1].RootElement.GetProperty("messages");
        Require(p2Msgs.GetArrayLength() == 4, "Aynı oturum ikinci soruda 4 mesaj olmalı.");
        Require(!p2Msgs.EnumerateArray().Any(m => m.TryGetProperty("images", out _)), "Önceki görüntü tekrar gönderilmemeli.");

        // Inspect Turn 3 payload (Session B isolated from Session A!)
        var p3Msgs = capturedPayloads[2].RootElement.GetProperty("messages");
        Require(p3Msgs.GetArrayLength() == 2, "Oturum B'ye geçince eski geçmiş silinmeli (yalnızca 2 mesaj).");
        Require(p3Msgs[0].GetProperty("content").GetString()!.Contains("campaign-B", StringComparison.Ordinal),
            "Oturum B bağlamı eksik.");

        // Inspect Turn 4 payload (generic / voice path uses exact GenericSystemPrompt and cleared Session B history)
        var p4Msgs = capturedPayloads[3].RootElement.GetProperty("messages");
        Require(p4Msgs.GetArrayLength() == 2 &&
                p4Msgs[0].GetProperty("content").GetString() == AdvisorPromptBuilder.GenericSystemPrompt,
            "Genel/ses yolu GenericSystemPrompt ile ve eski kampanya geçmişi olmadan çalışmalı.");
    }
    finally
    {
        foreach (var doc in capturedPayloads) doc.Dispose();
    }
}

static AdvisorContextEnvelope BuildSampleAdvisorEnvelope(string sessionId)
{
    var now = new DateTimeOffset(2026, 12, 17, 16, 0, 0, TimeSpan.Zero);
    return new AdvisorContextEnvelope(
        ContractVersion: AdvisorContextConstants.ContractVersion,
        GeneratedAtUtc: now,
        Campaign: new AdvisorCampaignContext(
            HasActiveCampaign: true,
            SchemaVersion: 5,
            SessionId: sessionId,
            GameState: "campaign",
            Source: "gameBridge",
            PlayerName: "Geralt",
            ClanName: "of Rivia",
            PlayerCulture: "Vlandiya",
            Gold: 100000,
            ParentTroopCount: 29,
            CapturedAtUtc: now,
            ReceivedAtUtc: now,
            SnapshotAgeSeconds: 0.5,
            ConnectionStatus: "connected",
            DataFreshness: AdvisorDataFreshness.Live,
            IsDemo: false,
            IsStale: false,
            IsPartial: false,
            StatusMessageTr: "Canlı ve güncel kampanya verisi."),
        ArmyAnalysis: new AdvisorArmyAnalysisContext(
            Availability: AdvisorSectionAvailability.Available,
            AvailabilityMessageTr: "Tam ve güncel veri.",
            CaptureStatus: "complete",
            CapturedTotalCount: 29,
            CapturedWoundedCount: 0,
            AnalyzedMemberCount: 29,
            HasCaptureDiscrepancy: false,
            CaptureDiscrepancyMessageTr: null,
            TotalReportedMembers: 29,
            CombatTroopCount: 26,
            HeroCount: 3,
            ResolvedCount: 29,
            UnresolvedCount: 0,
            TemplateCount: 0,
            NonCombatCount: 0,
            ObsoleteCount: 0,
            WeightedAverageCombatTier: 4.62m,
            MissingTierCombatTroopCount: 0,
            TierCoveragePercentage: 100m,
            RoleDistribution: new[] { new AdvisorRoleMetric("Cavalry", "Süvari", 17, 65.38m) },
            TierDistribution: Array.Empty<AdvisorTierMetric>(),
            CultureDistribution: new[] { new AdvisorCultureMetric("vlandia", "Vlandiya", false, 20, 19, 68.97m, 73.08m) },
            EquipmentCapabilities: Array.Empty<AdvisorCapabilityMetric>(),
            CapabilityOverlapNoticeTr: null,
            Diagnostics: Array.Empty<AdvisorContextDiagnostic>()),
        Heroes: new AdvisorHeroContext(
            AdvisorSectionAvailability.Available, 3,
            new[] { new AdvisorHeroEntry("main_hero", "Geralt", "vlandia", "Vlandiya", false, true, 1, 0) },
            false, "3 kahraman"),
        Prisoners: new AdvisorPrisonerContext(
            AdvisorSectionAvailability.Available, "complete", 0, 0, Array.Empty<AdvisorPrisonerHeroEntry>(), false, "Esir bulunmuyor."),
        GameData: new AdvisorGameDataContext(
            true, null, "Hazır", "v1.4.8.119303", false, false,
            Array.Empty<AdvisorStaticTroopFact>(), Array.Empty<AdvisorAmbiguousTroopMatch>(), Array.Empty<AdvisorUpgradeTreeSummary>(),
            "Statik bilgi canlı XP kanıtlamaz.", false),
        Diagnostics: Array.Empty<AdvisorContextDiagnostic>(),
        IsTruncated: false,
        TruncationNotes: Array.Empty<string>());
}

static async Task CheckOutputTokenConfigAndTruncationDetection()
{
    var defaults = new LocalSettings();
    Require(defaults.OllamaMaxOutputTokens == 320, $"Varsayılan OllamaMaxOutputTokens 320 olmalı, bulunan: {defaults.OllamaMaxOutputTokens}.");

    var seenNumPredict = new List<int>();
    var callIndex = 0;
    using var http = new HttpClient(new StubHandler(async (request, token) =>
    {
        if (request.RequestUri?.AbsolutePath == "/api/tags") return Tags();
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root = body.RootElement;
        Require(!root.GetProperty("think").GetBoolean() && !root.GetProperty("stream").GetBoolean(), "think/stream ayarları yanlış.");
        seenNumPredict.Add(root.GetProperty("options").GetProperty("num_predict").GetInt32());

        return (callIndex++) switch
        {
            0 => Json("""{"message":{"content":"Kısmi yanıt"},"done_reason":"length"}"""),
            1 => Json("""{"message":{"content":"Tam yanıt."},"done_reason":"stop"}"""),
            _ => Json("""{"message":{"content":"Alan yok."}}""")
        };
    }));

    // 1. Default 320 + done_reason: "length" -> explicit truncation notice, never silent
    var defaultAdvisor = new OllamaAdvisor(new LocalSettings(), http);
    var truncatedReply = await defaultAdvisor.AskAsync("Ordum nasıl?", null);
    Require(seenNumPredict[0] == 320, $"Varsayılan num_predict 320 iletilmedi: {seenNumPredict[0]}.");
    Require(defaultAdvisor.LastDoneReason == "length" && defaultAdvisor.LastResponseWasTruncatedByLength,
        "done_reason='length' tespit edilmedi.");
    Require(truncatedReply.Contains(OllamaAdvisor.LengthTruncationNoticeTr, StringComparison.Ordinal),
        "Uzunluk kesilme uyarısı yanıta eklenmedi.");

    // 2. Custom configured limit (400) + done_reason: "stop" -> no truncation notice
    var customAdvisor = new OllamaAdvisor(new LocalSettings { OllamaMaxOutputTokens = 400 }, http);
    var completeReply = await customAdvisor.AskAsync("Geralt'ın kültürü ne?", null);
    Require(seenNumPredict[1] == 400, $"Özel num_predict 400 iletilmedi: {seenNumPredict[1]}.");
    Require(customAdvisor.LastDoneReason == "stop" && !customAdvisor.LastResponseWasTruncatedByLength,
        "done_reason='stop' yanlış kesilme olarak işaretlendi.");
    Require(completeReply == "Tam yanıt.", "Tamamlanan yanıta beklenmeyen metin eklendi.");

    // 3. Missing done_reason -> never invent a completion status
    var noReasonReply = await customAdvisor.AskAsync("Genel soru", null);
    Require(customAdvisor.LastDoneReason is null && !customAdvisor.LastResponseWasTruncatedByLength,
        "API done_reason vermediğinde tamamlanma durumu uydurulmamalı.");
    Require(noReasonReply == "Alan yok.", "done_reason olmadan gelen yanıt bozuldu.");
}

static Task CheckSpeechTextFormatter()
{
    Require(SpeechTextFormatter.FormatForSpeech("**Vlandiya**") == "Vlandiya", "Bold cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("*Süvari*") == "Süvari", "Italic asterisk cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("_Eşkıya_") == "Eşkıya", "Italic underscore cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("## Ordu Analizi") == "Ordu Analizi.", "Heading cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("- Piyade") == "Piyade.", "Unordered list cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("1. Süvari\n2. Piyade") == "Süvari. Piyade.", "Ordered list cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("`mountain_bandits_raider`") == "mountain_bandits_raider",
        "Inline code and snake_case preservation failed.");
    Require(SpeechTextFormatter.FormatForSpeech("[Vlandiya](https://example.com)") == "Vlandiya", "Markdown link cleanup failed.");
    Require(SpeechTextFormatter.FormatForSpeech("![Simge](https://example.com/a.png)") == "Simge", "Image alt cleanup failed.");

    var tableMd = """
        | Kültür | Sayı |
        |---|---:|
        | **Vlandiya** | 20 |
        | Dağ Haydutları | 7 |
        """;
    var tableSpoken = SpeechTextFormatter.FormatForSpeech(tableMd);
    Require(tableSpoken == "Kültür, Sayı. Vlandiya, 20. Dağ Haydutları, 7.",
        $"Table formatting mismatch: {tableSpoken}");

    var fencedMd = "Örnek:\n```text\nmountain_bandits_chief -> vlandian_champion\n```\n---\nTamamlandı!";
    var fencedSpoken = SpeechTextFormatter.FormatForSpeech(fencedMd);
    Require(!fencedSpoken.Contains("```", StringComparison.Ordinal) &&
            !fencedSpoken.Contains("---", StringComparison.Ordinal) &&
            fencedSpoken.Contains("mountain_bandits_chief", StringComparison.Ordinal) &&
            fencedSpoken.EndsWith("Tamamlandı!", StringComparison.Ordinal),
        $"Fenced code / horizontal rule cleanup failed: {fencedSpoken}");

    Require(SpeechTextFormatter.FormatForSpeech("   \n---\n***\n   ") == string.Empty, "Non-speakable Markdown must return empty string.");
    Require(SpeechTextFormatter.FormatForSpeech(null) == string.Empty, "Null input must return empty string.");

    var turkishSentence = "**Geralt'ın** çalışma zamanı kültürü *Vlandiya*'dır; esirler hariçtir?";
    var turkishSpoken = SpeechTextFormatter.FormatForSpeech(turkishSentence);
    Require(turkishSpoken == "Geralt'ın çalışma zamanı kültürü Vlandiya'dır; esirler hariçtir?",
        $"Turkish punctuation/character preservation failed: {turkishSpoken}");
    return Task.CompletedTask;
}

static Task CheckWhisperConfigBackendsIntegrityAndMetrics()
{
    var defaults = new LocalSettings();
    Require(defaults.MicDeviceNumber == 0, "Varsayılan MicDeviceNumber 0 korunmalıdır.");
    Require(!defaults.WhisperUseGpu, "Varsayılan WhisperUseGpu false (CPU-only) olmalıdır.");
    Require(defaults.WhisperLanguage == "tr", "Varsayılan WhisperLanguage 'tr' olmalıdır.");
    Require(!defaults.WhisperCarryInitialPrompt, "Varsayılan WhisperCarryInitialPrompt false olmalıdır.");
    Require(!defaults.ReviewTranscriptionBeforeSend, "Varsayılan ReviewTranscriptionBeforeSend false olmalıdır.");

    // 1. Default CLI arguments: CPU-only (-ng), Turkish (-l tr), no prompt, no VAD
    var builtDefault = SpeechServices.BuildWhisperArguments(defaults, "sample.wav", "out_prefix");
    Require(builtDefault.CpuOnlyMode && builtDefault.Arguments.Contains("-ng"), "CPU-only -ng bayrağı eksik.");
    Require(HasPair(builtDefault.Arguments, "-l", "tr"), "Türkçe -l tr eksik.");
    Require(HasPair(builtDefault.Arguments, "-t", "6"), "Varsayılan 6 iş parçacığı eksik.");
    Require(HasPair(builtDefault.Arguments, "-bs", "5") && HasPair(builtDefault.Arguments, "-bo", "5"), "Varsayılan beam/best-of eksik.");
    Require(HasPair(builtDefault.Arguments, "-nth", "0.60"), "Varsayılan no-speech-thold eksik.");
    Require(!builtDefault.Arguments.Contains("--prompt"), "Boş prompt ile --prompt eklenmemeli.");
    Require(!builtDefault.Arguments.Contains("--vad"), "Varsayılan olarak --vad eklenmemeli.");

    // 2. Prompt + missing VAD model graceful fallback
    var custom = new LocalSettings
    {
        WhisperModel = WhisperModelCatalog.CandidateTurboModelRelativePath,
        WhisperPrompt = WhisperModelCatalog.ShortTurkishDomainPrompt,
        WhisperCarryInitialPrompt = true,
        WhisperEnableVad = true,
        WhisperVadModel = "models/nonexistent_silero_vad.bin"
    };
    var builtMissingVad = SpeechServices.BuildWhisperArguments(custom, "sample.wav", "out_prefix");
    Require(builtMissingVad.Arguments.Any(a => a.EndsWith("ggml-large-v3-turbo-q5_0.bin", StringComparison.OrdinalIgnoreCase)),
        "Aday model yolu argümana yansımadı.");
    Require(HasPair(builtMissingVad.Arguments, "--prompt", WhisperModelCatalog.ShortTurkishDomainPrompt), "Domain prompt eklenmedi.");
    Require(builtMissingVad.Arguments.Contains("--carry-initial-prompt"), "--carry-initial-prompt eklenmedi.");
    Require(!builtMissingVad.VadApplied && !builtMissingVad.Arguments.Contains("--vad") &&
            !string.IsNullOrWhiteSpace(builtMissingVad.VadFallbackNote),
        "Eksik VAD modelinde güvenli geri dönüş çalışmadı.");

    // 3. Existing VAD model file enables verified VAD flags
    using var fakeVad = new TemporaryFile("vad", ".bin");
    File.WriteAllBytes(fakeVad.Path, [1, 2, 3, 4]);
    custom.WhisperVadModel = fakeVad.Path;
    var builtWithVad = SpeechServices.BuildWhisperArguments(custom, "sample.wav", "out_prefix");
    Require(builtWithVad.VadApplied && builtWithVad.Arguments.Contains("--vad") &&
            HasPair(builtWithVad.Arguments, "-vm", fakeVad.Path) &&
            HasPair(builtWithVad.Arguments, "-vt", "0.50") &&
            HasPair(builtWithVad.Arguments, "-vspd", "250") &&
            HasPair(builtWithVad.Arguments, "-vsd", "100") &&
            HasPair(builtWithVad.Arguments, "-vp", "30"),
        "Geçerli VAD modeli ile VAD argümanları doğru üretilmedi.");

    // 4. SHA-256 & model integrity validation
    var expectedSha = SpeechServices.ComputeFileSha256(fakeVad.Path);
    var okCheck = SpeechServices.ValidateModelIntegrity(fakeVad.Path, expectedSha, 4);
    Require(okCheck.Exists && okCheck.IsVerified && okCheck.SizeMatches == true && okCheck.Sha256Matches == true,
        "Geçerli model bütünlük kontrolü başarısız.");
    var badCheck = SpeechServices.ValidateModelIntegrity(fakeVad.Path, "0000000000000000", 99);
    Require(badCheck.Exists && !badCheck.IsVerified && badCheck.SizeMatches == false && badCheck.Sha256Matches == false,
        "Bozuk model bütünlük kontrolü yakalanmadı.");
    var missingCheck = SpeechServices.ValidateModelIntegrity(fakeVad.Path + ".missing");
    Require(!missingCheck.Exists && !missingCheck.IsVerified, "Eksik dosya var gibi raporlandı.");

    // 5. Backend DLL detection (must never assume CUDA when only CPU DLLs exist)
    var projectWhisperExe = Path.GetFullPath(Path.Combine("CalradiaAI", "tools", "whisper", "whisper-cli.exe"));
    if (File.Exists(projectWhisperExe))
    {
        var backends = SpeechServices.DetectWhisperBackends(projectWhisperExe);
        Require(backends.CpuBackends.Count > 0 && !backends.HasGpuBackend,
            "Kurulu whisper.cpp dizininde CPU-only backend tespiti beklenenle uyuşmadı.");
    }

    // 6. Turkish-preserving WER/CER scoring
    var exact = SpeechMetrics.ComputeWerAndCer(
        "Vlandiya Öncüsü hangi birliklere yükseltilebilir?",
        "vlandiya öncüsü hangi birliklere yükseltilebilir");
    Require(exact.WordErrorRate == 0.0 && exact.CharacterErrorRate == 0.0, "Eşdeğer Türkçe metinde WER/CER 0 olmalı.");

    var turkishDiff = SpeechMetrics.ComputeWerAndCer("Işık ve İğne", "Isik ve Igne");
    Require(turkishDiff.WordErrorRate > 0.0 && turkishDiff.CharacterErrorRate > 0.0,
        "Türkçe harf farkları WER/CER skorunda korunmalıdır.");
    return Task.CompletedTask;
}

static Task CheckAudioDiagnosticsMicAndReviewWorkflow()
{
    // 1. PCM audio diagnostics (RMS, peak, clipping, duration, no raw transcript in summary)
    var detector = new PcmSpeechDetector();
    var pcm = new byte[32000]; // 16000 samples = 1.00 s at 16 kHz
    for (var i = 0; i < pcm.Length; i += 2)
    {
        short sample = (i / 2) < 1600 ? short.MaxValue : (short)1000;
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i), sample);
    }
    detector.Add(pcm);
    Require(detector.SampleCount == 16000 && Math.Abs(detector.DurationSeconds - 1.0) < 0.001, "Süre/örnek hesabı yanlış.");
    Require(detector.HasAudibleInput && detector.ClippedSampleCount == 1600 && Math.Abs(detector.ClippingPercentage - 10.0) < 0.01,
        $"Kırpılma hesabı yanlış: {detector.ClippedSampleCount} ({detector.ClippingPercentage:F2}%)");
    Require(detector.PeakLevel > 0.99 && detector.RmsLevel > 0.1 && detector.RmsDbfs > -25.0, "RMS/Tepe düzeyi yanlış.");
    var summary = detector.FormatDiagnosticsSummary(0, "Mikrofon (ATK N9 PRO dongle)", TimeSpan.FromSeconds(1.25));
    Require(summary.Contains("1.00 sn", StringComparison.Ordinal) &&
            summary.Contains("ATK N9 PRO dongle", StringComparison.Ordinal) &&
            summary.Contains("STT 1.25 sn", StringComparison.Ordinal),
        $"Tanı özeti bekleneni içermiyor: {summary}");

    // 2. Microphone selection preserves index 0 and flags invalid index without silent switching
    var mockMics = new[]
    {
        new MicrophoneDeviceInfo(0, "Mikrofon (ATK N9 PRO dongle)", 2),
        new MicrophoneDeviceInfo(1, "Mikrofon (High Definition Audio)", 2)
    };
    var validMic = MicrophoneCatalog.DescribeSelectedDevice(0, mockMics);
    Require(validMic.IsValid && validMic.DeviceIndex == 0 && validMic.DisplayLabelTr.Contains("ATK N9 PRO dongle", StringComparison.Ordinal),
        "Mikrofon 0 seçimi doğrulanamadı.");
    var invalidMic = MicrophoneCatalog.DescribeSelectedDevice(9, mockMics);
    Require(!invalidMic.IsValid && invalidMic.DeviceIndex == 9, "Geçersiz mikrofon dizini yakalanmadı.");
    var negativeMic = MicrophoneCatalog.DescribeSelectedDevice(-1, mockMics);
    Require(!negativeMic.IsValid && negativeMic.DeviceIndex == -1, "Negatif mikrofon dizini yakalanmadı.");

    // 3. Optional F8 transcription review workflow: never dispatches before confirm & always keeps useCampaignContext = false
    var review = new VoiceTranscriptionReviewState();
    var beforeConfirm = review.HandleTranscribedSpeech("Vlandiya öncü", frame: null, reviewEnabled: true);
    Require(beforeConfirm is null && review.HasPendingReview && review.PendingTranscript == "Vlandiya öncü",
        "İnceleme modu açıkken onaydan önce gönderim yapılmamalı.");
    Require(!review.TryConfirm("   ", out _), "Boş metin onaylanmamalı.");
    Require(review.TryConfirm("Vlandiya Öncüsü hangi birliklere yükseltilebilir?", out var confirmed) &&
            confirmed is not null &&
            confirmed.Question == "Vlandiya Öncüsü hangi birliklere yükseltilebilir?" &&
            !confirmed.UseCampaignContext &&
            !review.HasPendingReview,
        "Onaylanan F8 transkripsiyonu düzeltilmiş metni korumalı ve useCampaignContext=false kalmalıdır.");

    // Direct-send mode (reviewEnabled = false) still preserves useCampaignContext = false
    var direct = review.HandleTranscribedSpeech("Ordum nasıl?", frame: null, reviewEnabled: false);
    Require(direct is not null && !direct.UseCampaignContext && !review.HasPendingReview,
        "Doğrudan F8 gönderimi useCampaignContext=false kalmalıdır.");

    // Explicit sample export preserves original WAV untouched
    using var tempSrc = new TemporaryFile("src_f8", ".wav");
    var sampleBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00 };
    File.WriteAllBytes(tempSrc.Path, sampleBytes);
    var exportDir = Path.Combine(Path.GetTempPath(), $"calradia_sample_test_{Guid.NewGuid():N}");
    try
    {
        var exported = VoiceTranscriptionReviewState.ExportSampleWav(tempSrc.Path, exportDir);
        Require(File.Exists(exported) && File.ReadAllBytes(exported).SequenceEqual(sampleBytes) &&
                File.ReadAllBytes(tempSrc.Path).SequenceEqual(sampleBytes),
            "Örnek WAV dışa aktarımı orijinali bozmadan kopyalamalıdır.");
    }
    finally
    {
        if (Directory.Exists(exportDir)) Directory.Delete(exportDir, recursive: true);
    }
    return Task.CompletedTask;
}

static bool HasPair(IReadOnlyList<string> args, string flag, string value)
{
    for (var i = 0; i + 1 < args.Count; i++)
    {
        if (string.Equals(args[i], flag, StringComparison.Ordinal) &&
            string.Equals(args[i + 1], value, StringComparison.Ordinal))
        {
            return true;
        }
    }
    return false;
}

static async Task RunSpeechBenchmarkCliAsync(string[] cliArgs)
{
    string? GetArg(string name)
    {
        for (var i = 0; i + 1 < cliArgs.Length; i++)
        {
            if (string.Equals(cliArgs[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return cliArgs[i + 1];
            }
        }
        return null;
    }

    var wavPath = GetArg("--wav");
    if (string.IsNullOrWhiteSpace(wavPath))
    {
        Console.Error.WriteLine("Kullanım: --speech-benchmark --wav <dosya.wav> [--reference <referans metin>] [--vad-model <vad.bin>] [--include-gpu]");
        Environment.ExitCode = 1;
        return;
    }

    var reference = GetArg("--reference");
    var vadModel = GetArg("--vad-model");
    var includeGpu = cliArgs.Contains("--include-gpu", StringComparer.OrdinalIgnoreCase);

    var projectDir = Path.GetFullPath("CalradiaAI");
    var settings = new LocalSettings
    {
        WhisperExe = Path.Combine(projectDir, "tools", "whisper", "whisper-cli.exe"),
        WhisperModel = Path.Combine(projectDir, WhisperModelCatalog.BaselineModelRelativePath),
        WhisperVadModel = vadModel ?? string.Empty
    };

    var backends = SpeechServices.DetectWhisperBackends(settings.WhisperExe);
    Console.WriteLine("=== CalradiaAI Yerel Çevrimdışı Konuşma Tanıma Kıyaslaması ===");
    Console.WriteLine($"WAV: {wavPath}");
    Console.WriteLine($"Whisper CPU DLL: {(backends.CpuBackends.Count > 0 ? string.Join(", ", backends.CpuBackends) : "yok")}");
    Console.WriteLine($"Whisper GPU DLL: {(backends.GpuBackends.Count > 0 ? string.Join(", ", backends.GpuBackends) : "yok (yalnızca CPU)")}");
    if (!string.IsNullOrWhiteSpace(reference))
    {
        Console.WriteLine($"Referans: {reference}");
    }

    var suite = SpeechBenchmarkRunner.BuildDefaultComparisonSuite(projectDir, vadModel, includeGpu);
    var results = await SpeechBenchmarkRunner.RunAsync(settings, wavPath, suite, reference);

    foreach (var r in results)
    {
        Console.WriteLine($"--- {r.Label} ---");
        Console.WriteLine($"  Model: {r.ModelName} | Size={r.ModelSizeBytes?.ToString() ?? "n/a"} | SHA256={r.ModelSha256 ?? "n/a"}");
        if (!r.Executed)
        {
            Console.WriteLine($"  ATLANDI / HATA: {r.SkipOrErrorReason}");
            continue;
        }
        Console.WriteLine($"  Süre: {r.ElapsedMilliseconds:F1} ms | Argümanlar: {string.Join(" ", r.CommandLineArguments)}");
        Console.WriteLine($"  Transkripsiyon: {r.Transcript}");
        if (r.Accuracy is not null)
        {
            Console.WriteLine($"  WER: {r.Accuracy.WordErrorRate:P2} ({r.Accuracy.WordEdits}/{r.Accuracy.ReferenceWordCount}) | CER: {r.Accuracy.CharacterErrorRate:P2} ({r.Accuracy.CharacterEdits}/{r.Accuracy.ReferenceCharacterCount})");
        }
    }
}

static async Task RunLiveAdvisorOllamaScenariosAsync()
{
    Console.WriteLine("=== Faz 7 Yerel Ollama (qwen3.5:9b) Entegrasyon Senaryoları (A-F) ===");
    var settings = new LocalSettings();
    Console.WriteLine($"Model={settings.OllamaModel} | num_predict={settings.OllamaMaxOutputTokens} | temp={settings.OllamaTemperature}");
    var advisor = new OllamaAdvisor(settings);
    await advisor.CheckAsync();

    var webClient = new AdvisorContextClient();

    // Scenarios A-D use live/demo context from CalradiaAI.Web (http://127.0.0.1:5187)
    var scenarios = new (string Code, string Question)[]
    {
        ("A", "Ordumun mevcut kompozisyonu nasıl?"),
        ("B", "Geralt'ın kültürü ne?"),
        ("C", "Ordumda hangi kültürler var?"),
        ("D", "Vlandiya Öncüsü hangi birliklere yükseltilebilir?")
    };

    foreach (var (code, question) in scenarios)
    {
        advisor.ClearHistory();
        var fetch = await webClient.TryGetContextAsync(question);
        Require(fetch.Succeeded && fetch.Envelope is not null,
            $"Senaryo {code} için CalradiaAI.Web (http://127.0.0.1:5187) bağlamı alınamadı ({fetch.FailureReason}).");
        var answer = await Measure($"Senaryo {code}", () => advisor.AskAsync(question, null, fetch.Envelope));
        Console.WriteLine($"[{code}] Soru: {question}");
        Console.WriteLine($"[{code}] done_reason={advisor.LastDoneReason ?? "none"} | truncated={advisor.LastResponseWasTruncatedByLength}");
        Console.WriteLine($"[{code}] Yanıt: {answer}");
    }

    // Scenario E: Stale context
    advisor.ClearHistory();
    var staleEnv = BuildSampleAdvisorEnvelope("stale-live-check");
    staleEnv = staleEnv with
    {
        Campaign = staleEnv.Campaign with
        {
            DataFreshness = AdvisorDataFreshness.Stale,
            ConnectionStatus = "stale",
            IsStale = true,
            SnapshotAgeSeconds = 45.0,
            StatusMessageTr = "Son bilinen kampanya verisi; veri güncel değil."
        }
    };
    var staleAnswer = await Measure("Senaryo E (Stale)", () => advisor.AskAsync("Şu anda kaç askerim var?", null, staleEnv));
    Console.WriteLine($"[E] done_reason={advisor.LastDoneReason ?? "none"} | truncated={advisor.LastResponseWasTruncatedByLength}");
    Console.WriteLine($"[E] Yanıt (Stale): {staleAnswer}");

    // Scenario F: Web unreachable / generic fallback (no old campaign values)
    advisor.ClearHistory();
    var genericAnswer = await Measure("Senaryo F (Genel)", () => advisor.AskAsync("Kuşatma öncesi genel olarak nelere dikkat etmeliyim?", null, context: null));
    Console.WriteLine($"[F] done_reason={advisor.LastDoneReason ?? "none"} | truncated={advisor.LastResponseWasTruncatedByLength}");
    Console.WriteLine($"[F] Yanıt (Genel): {genericAnswer}");
    Console.WriteLine("TÜM YEREL OLLAMA SENARYOLARI TAMAMLANDI.");
}

static HttpResponseMessage Tags() => Json("""{"models":[{"name":"qwen3.5:9b"}]}""");
static HttpResponseMessage Answer() => Json("""{"message":{"content":"Hazır."}}""");
static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value) };

static async Task<T> Measure<T>(string stage, Func<Task<T>> action)
{
    var watch = Stopwatch.StartNew();
    try { return await action(); }
    finally { Console.WriteLine($"{stage}: {watch.Elapsed.TotalSeconds:F2} sn"); }
}

static async Task Expect<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Beklenen hata oluşmadı: {typeof(T).Name}");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
}

sealed class WaitingBody(TaskCompletionSource entered, TaskCompletionSource exited) : MemoryStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
        entered.TrySetResult();
        try { await Task.Delay(Timeout.Infinite, token); return 0; }
        finally { exited.TrySetResult(); }
    }
}
