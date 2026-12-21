using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Serialization;
using CalradiaAI.Services;
using CalradiaAI.Speech;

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

if (args.Contains("--gemini-live"))
{
    await RunOptInGeminiLiveSmokeTestAsync();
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
    ("Gemini Helium yerel yapılandırma, API anahtarı gizliliği ve başlangıç sıfır-istek doğrulaması", CheckGeminiLocalConfigAndStartupZeroCalls),
    ("Gemini Helium GenerateContent şeması, ekran görüntüsü, düşünce filtreleme ve MAX_TOKENS tespiti", CheckGeminiPayloadThoughtsAndTruncation),
    ("Gemini Helium bağlamlı sistem istemi, oturum geçmişi yalıtımı ve 4-tur sınırlandırması", CheckGeminiSessionIsolationAndHistoryBounds),
    ("Gemini Helium HTTP 400/401/403/404/429/5xx, güvenlik bloğu, bozuk JSON ve sıfır yeniden deneme", CheckGeminiErrorsSafetyAndNoRetries),
    ("Gemini Helium HTTP gövdesi iptali, zaman aşımı ve sonrasında temiz kurtarma", CheckGeminiCancellationAndTimeout),
    ("Yerel yardımcı işlem iptalde kapanır", CheckProcessCancellation),
    ("Faz 7 AdvisorContextClient loopback, proxy/redirect, hata, zaman aşımı, iptal ve bozuk JSON testleri", CheckAdvisorContextClient),
    ("Piper TTS Markdown temizleme biçimlendiricisi (SpeechTextFormatter)", CheckSpeechTextFormatter),
    ("Whisper CLI argüman üretimi, CPU varsayılanı, VAD geri dönüşü, SHA256 doğrulama ve WER/CER", CheckWhisperConfigBackendsIntegrityAndMetrics),
    ("Bannerlord Türkçe Whisper sözlük sağlayıcısı, uzunluk sınırı, 1583 birlik koruması, ham transkript ve desteklenmeyen --prompt geri dönüşü", CheckBannerlordWhisperVocabularyAndFallback),
    ("Ses yakalama tanıları, mikrofon kimliği ve F8 bağlam korumalı inceleme akışı", CheckAudioDiagnosticsMicAndReviewWorkflow),
    ("v0.5.0.0 Konuşma tanıları: PcmSpeechDetector kırpma/sessiz/baş-son kesilme, Whisper -ojf JSON güven ayrıştırma ve 2. geçiş sözlüğü", CheckV050SpeechDiagnosticsAndWhisperJsonParsing)
};
foreach (var test in tests)
{
    await test.Run();
    Console.WriteLine($"GEÇTİ  {test.Name}");
}

if (args.Contains("--local"))
{
    using var wav = new TemporaryFile("test", ".wav");
    var defaults = new LocalSettings();
    var project = Path.GetFullPath("CalradiaAI");
    defaults.WhisperExe = Path.Combine(project, defaults.WhisperExe);
    defaults.WhisperModel = Path.Combine(project, defaults.WhisperModel);
    defaults.PiperExe = Path.Combine(project, defaults.PiperExe);
    defaults.PiperVoice = Path.Combine(project, defaults.PiperVoice);
    var speech = new SpeechServices(defaults.ToSpeechSettings());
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

static async Task CheckGeminiLocalConfigAndStartupZeroCalls()
{
    // 1. Default settings & no API key property on LocalSettings
    var defaults = new LocalSettings();
    Require(defaults.GeminiModel == "gemini-helium", $"Varsayılan GeminiModel 'gemini-helium' olmalı: {defaults.GeminiModel}");
    Require(defaults.GeminiThinkingLevel == "LOW", $"Varsayılan GeminiThinkingLevel 'LOW' olmalı: {defaults.GeminiThinkingLevel}");
    Require(defaults.GeminiTimeoutSeconds == 120, $"Varsayılan GeminiTimeoutSeconds 120 olmalı: {defaults.GeminiTimeoutSeconds}");
    Require(defaults.GeminiMaxOutputTokens == 2048, $"Varsayılan GeminiMaxOutputTokens 2048 olmalı: {defaults.GeminiMaxOutputTokens}");
    Require(!GeminiHeliumAdvisor.DefaultAllowsAutoRedirect, "Gemini HttpClient otomatik yönlendirmeyi kapatmalıdır.");

    var propNames = typeof(LocalSettings).GetProperties().Select(p => p.Name).ToArray();
    Require(!propNames.Any(n => n.Contains("ApiKey", StringComparison.OrdinalIgnoreCase)),
        "LocalSettings hiçbir API anahtarı özelliği barındırmamalıdır.");
    Require(!propNames.Any(n => n.Contains("Ollama", StringComparison.OrdinalIgnoreCase)),
        "LocalSettings aktif Ollama ayarı barındırmamalıdır.");

    var serializedDefaults = JsonSerializer.Serialize(defaults);
    Require(!serializedDefaults.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
            !serializedDefaults.Contains("AIza", StringComparison.Ordinal),
        "Serileştirilen LocalSettings gizli anahtar alanı içermemelidir.");

    // 2. Legacy settings.json containing old Ollama* keys must still deserialize cleanly without crashing
    const string legacySettingsJson = """
        {
          "OllamaUrl": "http://127.0.0.1:11434",
          "OllamaModel": "qwen3.5:9b",
          "OllamaKeepAlive": "0",
          "OllamaTimeoutSeconds": 90,
          "OllamaMaxOutputTokens": 320,
          "OllamaTemperature": 0.3,
          "MicDeviceNumber": 0,
          "WhisperModel": "models/ggml-small.bin"
        }
        """;
    var loadedLegacy = JsonSerializer.Deserialize<LocalSettings>(legacySettingsJson);
    Require(loadedLegacy is not null &&
            loadedLegacy.GeminiModel == "gemini-helium" &&
            loadedLegacy.GeminiThinkingLevel == "LOW" &&
            loadedLegacy.GeminiTimeoutSeconds == 120 &&
            loadedLegacy.GeminiMaxOutputTokens == 2048 &&
            loadedLegacy.MicDeviceNumber == 0,
        "Eski Ollama alanlarını içeren yerel settings.json sorunsuz okunmalıdır.");

    // 3. Zero remote HTTP calls during CheckAsync (missing key -> fail clearly; present key -> succeed)
    var httpCalls = 0;
    using var http = new HttpClient(new StubHandler((_, _) =>
    {
        httpCalls++;
        throw new InvalidOperationException("CheckAsync sırasında HTTP isteği yapılmamalıdır!");
    }));

    IAdvisorProvider missingKeyAdvisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => null);
    var missingEx = await ExpectAndReturn<InvalidOperationException>(() => missingKeyAdvisor.CheckAsync());
    Require(missingEx.Message.Contains("GEMINI_API_KEY", StringComparison.Ordinal),
        "Eksik anahtar hatası GEMINI_API_KEY adını belirtmelidir.");
    await Expect<InvalidOperationException>(() => missingKeyAdvisor.AskAsync("Test", null, null));
    Require(httpCalls == 0, "Eksik API anahtarında ağ isteği yapılmamalıdır.");

    IAdvisorProvider presentKeyAdvisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => "TEST_FAKE_SECRET_KEY_VALUE_12345");
    await presentKeyAdvisor.CheckAsync();
    Require(httpCalls == 0, "CheckAsync kota harcamamak için ağ isteği atmamalıdır.");

    // 4. Allowed thinking levels and invalid config rejection
    foreach (var validLevel in new[] { "MINIMAL", "LOW", "MEDIUM", "HIGH", "XHIGH", "low", "High" })
    {
        var okAdvisor = new GeminiHeliumAdvisor(new LocalSettings { GeminiThinkingLevel = validLevel }.ToGeminiOptions(), http, () => "TEST_KEY");
        await okAdvisor.CheckAsync();
    }

    var badLevelAdvisor = new GeminiHeliumAdvisor(new LocalSettings { GeminiThinkingLevel = "TURBO" }.ToGeminiOptions(), http, () => "TEST_KEY");
    await Expect<InvalidOperationException>(() => badLevelAdvisor.CheckAsync());

    var badModelAdvisor = new GeminiHeliumAdvisor(new LocalSettings { GeminiModel = "gemini-helium?key=evil" }.ToGeminiOptions(), http, () => "TEST_KEY");
    await Expect<InvalidOperationException>(() => badModelAdvisor.CheckAsync());
    Require(httpCalls == 0, "Geçersiz ayar doğrulaması ağ isteği atmamalıdır.");
}

static async Task CheckGeminiPayloadThoughtsAndTruncation()
{
    const string testSecret = "TEST_HEADER_ONLY_SECRET_987654321";
    byte[] frame = [0xff, 0xd8, 0x42, 0x10, 0xff, 0xd9];
    var callIndex = 0;

    using var http = new HttpClient(new StubHandler(async (request, token) =>
    {
        Require(request.Method == HttpMethod.Post, "HTTP metodu POST olmalıdır.");
        Require(request.RequestUri?.AbsoluteUri ==
                "https://generativelanguage.googleapis.com/v1beta/models/gemini-helium:generateContent",
            $"Sabit Gemini Helium uç noktası yanlış: {request.RequestUri?.AbsoluteUri}");
        Require(string.IsNullOrEmpty(request.RequestUri?.Query), "URL sorgu dizisi boş olmalıdır (API anahtarı URL'ye konmamalı).");
        Require(!request.RequestUri!.AbsoluteUri.Contains(testSecret, StringComparison.Ordinal),
            "API anahtarı URL'de bulunmamalıdır.");

        Require(request.Headers.TryGetValues("x-goog-api-key", out var keyValues) &&
                keyValues.Single() == testSecret,
            "API anahtarı yalnızca x-goog-api-key başlığında gönderilmelidir.");

        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root = body.RootElement;

        // systemInstruction check
        var sysText = root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString();
        Require(sysText == AdvisorPromptBuilder.GenericSystemPrompt, "systemInstruction AdvisorPromptBuilder çıktısı olmalıdır.");

        // generationConfig check (maxOutputTokens + thinkingConfig.thinkingLevel ONLY; no thinkingBudget/temperature/topK/topP)
        var gen = root.GetProperty("generationConfig");
        Require(gen.GetProperty("maxOutputTokens").GetInt32() == 2048, "maxOutputTokens 2048 olmalıdır.");
        Require(!gen.TryGetProperty("temperature", out _) &&
                !gen.TryGetProperty("topK", out _) &&
                !gen.TryGetProperty("topP", out _),
            "Gereksiz temperature/topK/topP parametreleri gönderilmemelidir.");
        var thinking = gen.GetProperty("thinkingConfig");
        Require(thinking.GetProperty("thinkingLevel").GetString() == "LOW", "thinkingLevel LOW olmalıdır.");
        Require(!thinking.TryGetProperty("thinkingBudget", out _), "thinkingBudget gönderilmemelidir.");

        var contents = root.GetProperty("contents");
        if (callIndex == 0)
        {
            Require(contents.GetArrayLength() == 1, "İlk soruda tek user turu olmalıdır.");
            var turn0 = contents[0];
            Require(turn0.GetProperty("role").GetString() == "user", "İlk tur rolü 'user' olmalıdır.");
            var parts = turn0.GetProperty("parts");
            Require(parts.GetArrayLength() == 2, "Görüntülü soruda metin + inlineData olmalıdır.");
            Require(parts[0].GetProperty("text").GetString() == "Ekranda ne var?", "Soru metni yanlış.");
            var inline = parts[1].GetProperty("inlineData");
            Require(inline.GetProperty("mimeType").GetString() == "image/jpeg", "MIME türü image/jpeg olmalıdır.");
            Require(inline.GetProperty("data").GetBytesFromBase64().SequenceEqual(frame), "JPEG baytları uyuşmuyor.");
        }
        else if (callIndex == 1)
        {
            // Follow-up turn without screenshot: prior user + model + current user = 3 turns, ZERO inlineData!
            Require(contents.GetArrayLength() == 3, "İkinci soruda 3 tur (user/model/user) olmalıdır.");
            Require(contents[0].GetProperty("role").GetString() == "user" &&
                    contents[1].GetProperty("role").GetString() == "model" &&
                    contents[2].GetProperty("role").GetString() == "user",
                "Önceki turlar user/model rollerini korumalıdır.");
            Require(contents[1].GetProperty("parts")[0].GetProperty("text").GetString() == "Birinci parça. İkinci parça.",
                "Model geçmişine yalnızca kullanıcıya dönük metin kaydedilmelidir (düşünce parçası değil).");
            foreach (var c in contents.EnumerateArray())
            {
                foreach (var p in c.GetProperty("parts").EnumerateArray())
                {
                    Require(!p.TryGetProperty("inlineData", out _), "Önceki ekran görüntüsü tekrar gönderilmemelidir.");
                }
            }
        }

        return (callIndex++) switch
        {
            // Turn 0: Thought part MUST be ignored; multiple visible text parts joined in order; usageMetadata parsed
            0 => Json("""
                {
                  "candidates": [
                    {
                      "content": {
                        "role": "model",
                        "parts": [
                          { "text": "GIZLI_DAHILI_DUSUNCE_123", "thought": true },
                          { "text": "Birinci parça. " },
                          { "text": "İkinci parça." }
                        ]
                      },
                      "finishReason": "STOP"
                    }
                  ],
                  "usageMetadata": {
                    "promptTokenCount": 42,
                    "candidatesTokenCount": 12,
                    "thoughtsTokenCount": 19,
                    "totalTokenCount": 73
                  }
                }
                """),
            // Turn 1: MAX_TOKENS finishReason MUST append truncation notice
            _ => Json("""
                {
                  "candidates": [
                    {
                      "content": {
                        "role": "model",
                        "parts": [
                          { "text": "Yarım kalan öneri" }
                        ]
                      },
                      "finishReason": "MAX_TOKENS"
                    }
                  ]
                }
                """)
        };
    }));

    var advisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => testSecret);

    var reply1 = await advisor.AskAsync("Ekranda ne var?", frame, context: null);
    Require(reply1 == "Birinci parça. İkinci parça.", $"Düşünce parçası filtrelenmedi veya metin birleşmedi: {reply1}");
    Require(!reply1.Contains("GIZLI_DAHILI_DUSUNCE", StringComparison.Ordinal), "Dahili düşünce dışa sızdı!");
    Require(advisor.LastFinishReason == "STOP" && !advisor.LastResponseWasTruncatedByMaxTokens, "STOP yanlış işaretlendi.");
    Require(advisor.LastUsageMetadata is { PromptTokenCount: 42, CandidatesTokenCount: 12, ThoughtsTokenCount: 19, TotalTokenCount: 73 },
        "usageMetadata doğru ayrıştırılmadı.");

    var reply2 = await advisor.AskAsync("Devam et", screenshot: null, context: null);
    Require(advisor.LastFinishReason == "MAX_TOKENS" && advisor.LastResponseWasTruncatedByMaxTokens,
        "MAX_TOKENS tespit edilmedi.");
    Require(reply2.Contains(GeminiHeliumAdvisor.MaxTokensTruncationNoticeTr, StringComparison.Ordinal),
        "MAX_TOKENS kesilme uyarısı yanıta eklenmedi.");
    Require(callIndex == 2, "Beklenmeyen istek sayısı.");
}

static async Task CheckGeminiSessionIsolationAndHistoryBounds()
{
    var capturedPayloads = new List<JsonDocument>();
    byte[] frame = [0xff, 0xd8, 0x11, 0xff, 0xd9];

    using var http = new HttpClient(new StubHandler(async (request, token) =>
    {
        var body = await request.Content!.ReadAsStringAsync(token);
        capturedPayloads.Add(JsonDocument.Parse(body));
        return GeminiAnswer("Hazır.");
    }));

    try
    {
        var advisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => "TEST_KEY_SESSION");
        var sessionA = BuildSampleAdvisorEnvelope("campaign-A");
        var sessionB = BuildSampleAdvisorEnvelope("campaign-B");

        // Turn 1: Session A with screenshot
        await advisor.AskAsync("Ordum nasıl?", frame, sessionA);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "campaign:gameBridge:campaign-A",
            "Oturum A geçmişi kaydedilmedi.");

        // Turns 2..6 in same Session A -> history stays bounded at max 4 turns (8 entries)
        for (var i = 2; i <= 6; i++)
        {
            await advisor.AskAsync($"Soru {i}", null, sessionA);
        }
        Require(advisor.HistoryTurnCount == 4, $"Sohbet geçmişi 4 turla sınırlı olmalıdır, bulunan: {advisor.HistoryTurnCount}");

        // Turn 7: Switch to Session B -> Session A history MUST be cleared!
        await advisor.AskAsync("Yeni kayıtta durum ne?", null, sessionB);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "campaign:gameBridge:campaign-B",
            "Oturum değişikliğinde eski kampanya geçmişi temizlenmedi.");

        // Turn 8: Switch to generic (context: null) -> Session B history MUST be cleared!
        await advisor.AskAsync("Genel soru", null, context: null);
        Require(advisor.HistoryTurnCount == 1 && advisor.ActiveSessionPartitionKey == "generic",
            "Genel moda geçişte eski kampanya geçmişi temizlenmedi.");

        // Verify Turn 1 systemInstruction has context + screenshot rule and NO user question
        var p1Sys = capturedPayloads[0].RootElement
            .GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        Require(p1Sys.Contains("[VERI_BASLANGIC]", StringComparison.Ordinal) &&
                p1Sys.Contains("campaign-A", StringComparison.Ordinal) &&
                p1Sys.Contains("Ekli oyun ekran görüntüsü", StringComparison.Ordinal) &&
                !p1Sys.Contains("Ordum nasıl?", StringComparison.Ordinal),
            "systemInstruction bağlam/görüntü/soru yalıtımı kurallarına uymuyor.");

        // Verify Turn 6 (6th turn in Session A) sent exactly 4 prior turns (8 entries) + 1 current = 9 contents
        var p6Contents = capturedPayloads[5].RootElement.GetProperty("contents");
        Require(p6Contents.GetArrayLength() == 9, $"6. soruda en fazla 4 önceki tur + 1 yeni soru (9) olmalı, bulunan: {p6Contents.GetArrayLength()}");

        // Verify Turn 7 (Session B) has only 1 content (no leaked Session A history)
        var p7Root = capturedPayloads[6].RootElement;
        Require(p7Root.GetProperty("contents").GetArrayLength() == 1, "Oturum B'ye geçince eski geçmiş silinmeli.");
        var p7Sys = p7Root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        Require(p7Sys.Contains("campaign-B", StringComparison.Ordinal) && !p7Sys.Contains("campaign-A", StringComparison.Ordinal),
            "Oturum B isteminde Oturum A sızıntısı olmamalı.");

        // Verify Turn 8 (generic) has only 1 content and exact GenericSystemPrompt
        var p8Root = capturedPayloads[7].RootElement;
        Require(p8Root.GetProperty("contents").GetArrayLength() == 1, "Genel moda geçince eski geçmiş silinmeli.");
        var p8Sys = p8Root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        Require(p8Sys == AdvisorPromptBuilder.GenericSystemPrompt, "Genel mod GenericSystemPrompt kullanmalıdır.");
    }
    finally
    {
        foreach (var doc in capturedPayloads) doc.Dispose();
    }
}

static async Task CheckGeminiErrorsSafetyAndNoRetries()
{
    const string secret = "TOP_SECRET_NEVER_LEAK_KEY_XYZ999";

    // HTTP error matrix: every error must produce clear Turkish guidance, ZERO retries, and NEVER leak API key
    var httpCases = new (HttpStatusCode Code, string ExpectedFragment)[]
    {
        (HttpStatusCode.BadRequest, "400"),
        (HttpStatusCode.Unauthorized, "401"),
        (HttpStatusCode.Forbidden, "403"),
        (HttpStatusCode.NotFound, "404"),
        (HttpStatusCode.TooManyRequests, "AI Studio"),
        (HttpStatusCode.InternalServerError, "500"),
        (HttpStatusCode.ServiceUnavailable, "503")
    };

    foreach (var (statusCode, expectedFragment) in httpCases)
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            attempts++;
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("""{"error":{"message":"upstream error"}}""", Encoding.UTF8, "application/json")
            });
        }));

        var advisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => secret);
        var ex = await ExpectAndReturn<InvalidOperationException>(() => advisor.AskAsync("Test", null, null));
        Require(attempts == 1, $"HTTP {(int)statusCode} için otomatik yeniden deneme yapılmamalıdır (deneme={attempts}).");
        Require(ex.Message.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase),
            $"HTTP {(int)statusCode} hata mesajı beklenen ifadeyi içermiyor: {ex.Message}");
        Require(!ex.Message.Contains(secret, StringComparison.Ordinal),
            $"HTTP {(int)statusCode} hata mesajında API anahtarı sızdı!");
    }

    // Response parsing edge cases: malformed JSON, empty candidates, promptFeedback safety block, thought-only response
    var malformedPayloads = new[]
    {
        "{not-valid-json",
        "{}",
        """{"candidates":[]}""",
        """{"promptFeedback":{"blockReason":"SAFETY"}}""",
        """{"candidates":[{"finishReason":"SAFETY","content":{"parts":[]}}]}""",
        """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Sadece düşünce","thought":true}]}}]}"""
    };

    foreach (var payload in malformedPayloads)
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            attempts++;
            return Task.FromResult(Json(payload));
        }));

        var advisor = new GeminiHeliumAdvisor(new LocalSettings().ToGeminiOptions(), http, () => secret);
        var ex = await ExpectAndReturn<InvalidDataException>(() => advisor.AskAsync("Test", null, null));
        Require(attempts == 1, "Bozuk veya engellenmiş yanıtta yeniden deneme yapılmamalıdır.");
        Require(!ex.Message.Contains(secret, StringComparison.Ordinal), "Ayrıştırma hatasında API anahtarı sızdı!");
    }
}

static async Task CheckGeminiCancellationAndTimeout()
{
    for (int scenario = 0; scenario < 2; scenario++)
    {
        using var cancel = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            return Task.FromResult(calls++ == 0
                ? new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StreamContent(new WaitingBody(entered, exited)) }
                : GeminiAnswer("Hazır."));
        }));
        var advisor = new GeminiHeliumAdvisor(
            new LocalSettings { GeminiTimeoutSeconds = scenario == 0 ? 10 : 1 }.ToGeminiOptions(),
            http,
            () => "TEST_CANCEL_KEY");
        var requestTask = advisor.AskAsync("Yavaş istek", null, null, cancel.Token);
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
        Require(await advisor.AskAsync("Yeni istek", null, null) == "Hazır.", "İptalden sonra yeni istek çalışmadı.");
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

    // 1. Default CLI arguments: CPU-only (-ng), Turkish (-l tr), bounded domain prompt by default, no VAD;
    // disabling WhisperUseDomainVocabulary omits --prompt when WhisperPrompt is empty.
    var builtDefault = SpeechServices.BuildWhisperArguments(defaults.ToSpeechSettings(), "sample.wav", "out_prefix");
    Require(builtDefault.CpuOnlyMode && builtDefault.Arguments.Contains("-ng"), "CPU-only -ng bayrağı eksik.");
    Require(HasPair(builtDefault.Arguments, "-l", "tr"), "Türkçe -l tr eksik.");
    Require(HasPair(builtDefault.Arguments, "-t", "6"), "Varsayılan 6 iş parçacığı eksik.");
    Require(HasPair(builtDefault.Arguments, "-bs", "5") && HasPair(builtDefault.Arguments, "-bo", "5"), "Varsayılan beam/best-of eksik.");
    Require(HasPair(builtDefault.Arguments, "-nth", "0.60"), "Varsayılan no-speech-thold eksik.");
    Require(builtDefault.PromptApplied && builtDefault.UsedDomainVocabulary && builtDefault.Arguments.Contains("--prompt"),
        "Varsayılan Türkçe Bannerlord alan sözlüğü --prompt ile eklenmelidir.");
    Require(!builtDefault.Arguments.Contains("--vad"), "Varsayılan olarak --vad eklenmemeli.");

    var noVocabSettings = defaults.ToSpeechSettings();
    noVocabSettings.WhisperUseDomainVocabulary = false;
    var builtNoPrompt = SpeechServices.BuildWhisperArguments(noVocabSettings, "sample.wav", "out_prefix");
    Require(!builtNoPrompt.Arguments.Contains("--prompt"), "Alan sözlüğü kapalı ve prompt boşken --prompt eklenmemeli.");

    // 2. Prompt + missing VAD model graceful fallback
    var custom = new LocalSettings
    {
        WhisperModel = WhisperModelCatalog.CandidateTurboModelRelativePath,
        WhisperPrompt = WhisperModelCatalog.ShortTurkishDomainPrompt,
        WhisperCarryInitialPrompt = true,
        WhisperEnableVad = true,
        WhisperVadModel = "models/nonexistent_silero_vad.bin"
    };
    var builtMissingVad = SpeechServices.BuildWhisperArguments(custom.ToSpeechSettings(), "sample.wav", "out_prefix");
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
    var builtWithVad = SpeechServices.BuildWhisperArguments(custom.ToSpeechSettings(), "sample.wav", "out_prefix");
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

    // 3. F8 direct-send and reviewed paths MUST preserve the captured ContextCheck choice (true AND false)
    var review = new VoiceTranscriptionReviewState();

    // 3a. Direct-send with ContextCheck = true
    var directWithContext = review.HandleTranscribedSpeech("Ordum nasıl?", frame: null, useCampaignContext: true, reviewEnabled: false);
    Require(directWithContext is not null && directWithContext.UseCampaignContext && !review.HasPendingReview,
        "Doğrudan F8 gönderimi ContextCheck=true seçimini korumalıdır.");

    // 3b. Direct-send with ContextCheck = false
    var directWithoutContext = review.HandleTranscribedSpeech("Kuşatma tavsiyesi ver", frame: null, useCampaignContext: false, reviewEnabled: false);
    Require(directWithoutContext is not null && !directWithoutContext.UseCampaignContext && !review.HasPendingReview,
        "Doğrudan F8 gönderimi ContextCheck=false seçimini korumalıdır.");

    // 3c. Reviewed send with ContextCheck = true: held until confirm, editing preserves useCampaignContext = true
    var heldWithContext = review.HandleTranscribedSpeech("Vlandiya öncü", frame: null, useCampaignContext: true, reviewEnabled: true);
    Require(heldWithContext is null && review.HasPendingReview && review.PendingUseCampaignContext &&
            review.PendingTranscript == "Vlandiya öncü",
        "İnceleme modu açıkken onaydan önce gönderim yapılmamalı ve bağlam seçimi saklanmalıdır.");
    Require(!review.TryConfirm("   ", out _), "Boş metin onaylanmamalı.");
    Require(review.TryConfirm("Vlandiya Öncüsü hangi birliklere yükseltilebilir?", out var confirmedWithContext) &&
            confirmedWithContext is not null &&
            confirmedWithContext.Question == "Vlandiya Öncüsü hangi birliklere yükseltilebilir?" &&
            confirmedWithContext.UseCampaignContext &&
            !review.HasPendingReview,
        "Onaylanan F8 transkripsiyonu düzeltilmiş metni ve yakalanan ContextCheck=true seçimini korumalıdır.");

    // 3d. Reviewed send with ContextCheck = false: editing preserves useCampaignContext = false
    var heldWithoutContext = review.HandleTranscribedSpeech("genel soru", frame: null, useCampaignContext: false, reviewEnabled: true);
    Require(heldWithoutContext is null && review.HasPendingReview && !review.PendingUseCampaignContext,
        "İnceleme modunda ContextCheck=false seçimi saklanmalıdır.");
    Require(review.TryConfirm("Genel kuşatma taktiği nedir?", out var confirmedWithoutContext) &&
            confirmedWithoutContext is not null &&
            !confirmedWithoutContext.UseCampaignContext &&
            !review.HasPendingReview,
        "Onaylanan F8 transkripsiyonu yakalanan ContextCheck=false seçimini korumalıdır.");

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
    var results = await SpeechBenchmarkRunner.RunAsync(settings.ToSpeechSettings(), wavPath, suite, reference);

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

/// <summary>
/// Explicit opt-in live smoke test against Google Gemini Helium.
/// WARNING: Consumes 1 Gemini API request from the account's quota per invocation.
/// Never executed by default offline test runs.
/// </summary>
static async Task RunOptInGeminiLiveSmokeTestAsync()
{
    Console.WriteLine("=== İsteğe Bağlı Canlı Gemini Helium Duman Testi (1 API isteği harcar) ===");
    var settings = new LocalSettings();
    var advisor = new GeminiHeliumAdvisor(settings.ToGeminiOptions());
    await advisor.CheckAsync();

    Console.WriteLine($"Model={settings.GeminiModel} | ThinkingLevel={settings.GeminiThinkingLevel} | MaxOutputTokens={settings.GeminiMaxOutputTokens} | Timeout={settings.GeminiTimeoutSeconds}s");
    var answer = await Measure("Gemini", () => advisor.AskAsync(
        "Bannerlord'da süvarilere karşı piyade dizilişi için tek kısa Türkçe tavsiye ver.",
        screenshot: null,
        context: null));
    Console.WriteLine($"finishReason={advisor.LastFinishReason ?? "none"} | truncated={advisor.LastResponseWasTruncatedByMaxTokens}");
    if (advisor.LastUsageMetadata is { } u)
    {
        Console.WriteLine($"usage: prompt={u.PromptTokenCount}, candidates={u.CandidatesTokenCount}, thoughts={u.ThoughtsTokenCount}, total={u.TotalTokenCount}");
    }
    Console.WriteLine($"Yanıt: {answer}");
}

static HttpResponseMessage GeminiAnswer(string text) => Json($$"""
    {
      "candidates": [
        {
          "content": {
            "role": "model",
            "parts": [{ "text": "{{text}}" }]
          },
          "finishReason": "STOP"
        }
      ]
    }
    """);

static HttpResponseMessage Json(string value) =>
    new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

static async Task<T> Measure<T>(string stage, Func<Task<T>> action)
{
    var watch = Stopwatch.StartNew();
    try { return await action(); }
    finally { Console.WriteLine($"{stage}: {watch.Elapsed.TotalSeconds:F2} sn"); }
}

static async Task Expect<T>(Func<Task> action) where T : Exception
{
    _ = await ExpectAndReturn<T>(action);
}

static async Task<T> ExpectAndReturn<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T ex) { return ex; }
    throw new InvalidOperationException($"Beklenen hata oluşmadı: {typeof(T).Name}");
}

static async Task CheckBannerlordWhisperVocabularyAndFallback()
{
    // 1. Default Turkish Bannerlord domain vocabulary activates automatically when WhisperPrompt is empty.
    var hugeDynamicTerms = Enumerable.Range(1, 1600).Select(i => $"Birlik_{i}").ToArray();
    var vocab = new BannerlordTurkishVocabularyProvider(dynamicDomainTerms: hugeDynamicTerms);
    var prompt = vocab.BuildInitialPrompt(SpeechServices.MaxWhisperPromptLength);

    Require(prompt.Length > 0 && prompt.Length <= SpeechServices.MaxWhisperPromptLength,
        $"Domain prompt must stay within {SpeechServices.MaxWhisperPromptLength} chars, got {prompt.Length}.");
    Require(prompt.Contains("Vlandiya", StringComparison.Ordinal) &&
            prompt.Contains("İmparatorluk", StringComparison.Ordinal) &&
            prompt.Contains("eşkıya", StringComparison.Ordinal) &&
            prompt.Contains("öncü", StringComparison.Ordinal) &&
            prompt.Contains("yükseltme", StringComparison.Ordinal),
        "Core Turkish Bannerlord terminology or UTF-8 characters missing from prompt.");
    Require(!prompt.Contains("Birlik_50", StringComparison.Ordinal) && !prompt.Contains("Birlik_1583", StringComparison.Ordinal),
        "Full 1,583-troop catalog must NEVER leak into Whisper initial prompt.");

    var settings = new SpeechSettings { WhisperPrompt = "", WhisperLanguage = "tr" };
    var built = SpeechServices.BuildWhisperArguments(settings, "in.wav", "out", vocabularyProvider: vocab);
    Require(built.PromptApplied && built.UsedDomainVocabulary && built.EffectivePrompt == prompt,
        "Default empty WhisperPrompt must automatically apply bounded Bannerlord domain vocabulary.");
    Require(built.Arguments.Contains("-l") && built.Arguments[built.Arguments.ToList().IndexOf("-l") + 1] == "tr",
        "Turkish language flag (-l tr) must be set explicitly.");
    Require(built.Arguments.Contains("--prompt") && built.Arguments.Contains(prompt),
        "Whisper arguments must include --prompt with bounded Turkish Bannerlord vocabulary.");

    // 2. Fake process runner verifying unsupported --prompt safe fallback + raw transcript preservation.
    var tempDir = Path.Combine(Path.GetTempPath(), "calradia-speech-test-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(tempDir);
    try
    {
        var fakeExe = Path.Combine(tempDir, "whisper-cli.exe");
        var fakeModel = Path.Combine(tempDir, "ggml-small.bin");
        var fakeWav = Path.Combine(tempDir, "sample.wav");
        File.WriteAllText(fakeExe, "fake");
        File.WriteAllText(fakeModel, "fake");
        File.WriteAllText(fakeWav, "fake");

        var runner = new FakeWhisperFallbackRunner();
        var runSettings = new SpeechSettings
        {
            BaseDirectory = tempDir,
            WhisperExe = fakeExe,
            WhisperModel = fakeModel,
            WhisperPrompt = ""
        };
        var speech = new SpeechServices(runSettings, vocab, runner);
        var rawTranscript = await speech.TranscribeAsync(fakeWav);

        Require(runner.Invocations.Count == 2, $"Expected 2 invocations (prompt rejected -> safe fallback), got {runner.Invocations.Count}.");
        Require(runner.Invocations[0].Contains("--prompt"), "First attempt should include --prompt.");
        Require(!runner.Invocations[1].Contains("--prompt"), "Fallback attempt must omit --prompt.");
        Require(!string.IsNullOrWhiteSpace(speech.LastPromptFallbackNote), "Fallback note must be recorded.");
        // Raw transcript MUST NOT be silently autocorrected ("valandiya" and "eşkiya" preserved verbatim!).
        Require(rawTranscript == "valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?",
            $"Raw transcript must be preserved unmodified, got '{rawTranscript}'.");
    }
    finally
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static Task CheckV050SpeechDiagnosticsAndWhisperJsonParsing()
{
    // 1. PcmSpeechDetector start-truncation, end-truncation, quiet recording, and severe clipping checks
    var startTrunc = new PcmSpeechDetector();
    var buf1 = new byte[16000 * 2]; // 1s
    for (var i = 0; i < 8000; i++) BinaryPrimitives.WriteInt16LittleEndian(buf1.AsSpan(i * 2), 4000);
    startTrunc.Add(buf1);
    Require(startTrunc.IsLikelyStartTruncated && !startTrunc.IsLikelyEndTruncated,
        "Speech beginning immediately at sample 0 must be flagged IsLikelyStartTruncated.");

    var endTrunc = new PcmSpeechDetector();
    var buf2 = new byte[16000 * 2];
    for (var i = 8000; i < 16000; i++) BinaryPrimitives.WriteInt16LittleEndian(buf2.AsSpan(i * 2), 4000);
    endTrunc.Add(buf2);
    Require(!endTrunc.IsLikelyStartTruncated && endTrunc.IsLikelyEndTruncated,
        "Speech ending at final sample must be flagged IsLikelyEndTruncated.");

    var clipped = new PcmSpeechDetector();
    var buf3 = new byte[16000 * 2];
    for (var i = 2000; i < 12000; i++) BinaryPrimitives.WriteInt16LittleEndian(buf3.AsSpan(i * 2), short.MaxValue);
    clipped.Add(buf3);
    Require(clipped.IsSeverelyClipped && clipped.ClippingPercentage > 1.5,
        "Hard-clipped PCM must be flagged IsSeverelyClipped.");

    var quiet = new PcmSpeechDetector();
    var buf4 = new byte[16000 * 2];
    for (var i = 2000; i < 12000; i++) BinaryPrimitives.WriteInt16LittleEndian(buf4.AsSpan(i * 2), 250);
    quiet.Add(buf4);
    Require(quiet.IsQuietRecording && !quiet.IsSeverelyClipped,
        "Very low-amplitude audible speech must be flagged IsQuietRecording.");

    // 2. Whisper -ojf full JSON parsing (token probabilities + no_speech_prob + low-confidence token count)
    const string sampleOjf = """
    {
      "transcription": [
        {
          "text": " Legeda şeyhini salalım mı?",
          "no_speech_prob": 0.08,
          "tokens": [
            { "text": " Leg", "p": 0.41 },
            { "text": "eda", "p": 0.38 },
            { "text": " şeyhini", "p": 0.44 },
            { "text": " salalım", "p": 0.52 },
            { "text": " mı?", "p": 0.89 },
            { "text": "[_BEG_]", "p": 0.99 }
          ]
        }
      ]
    }
    """;

    var parsed = SpeechServices.ParseWhisperJsonFull(sampleOjf);
    Require(parsed is not null, "Valid -ojf JSON must parse cleanly.");
    Require(parsed!.RawTranscript == "Legeda şeyhini salalım mı?", $"Transcript mismatch: '{parsed.RawTranscript}'");
    Require(parsed.UsedJsonOutput && parsed.SegmentCount == 1, "Expected UsedJsonOutput=true and SegmentCount=1.");
    Require(parsed.AverageTokenProbability.HasValue && parsed.AverageTokenProbability.Value > 0.40 && parsed.AverageTokenProbability.Value < 0.65,
        $"Unexpected avg token prob: {parsed.AverageTokenProbability}");
    Require(parsed.MinTokenProbability.HasValue && parsed.MinTokenProbability.Value <= 0.40,
        $"Unexpected min token prob: {parsed.MinTokenProbability}");
    Require(parsed.NoSpeechProbability.HasValue && Math.Abs(parsed.NoSpeechProbability.Value - 0.08) < 0.001,
        $"NoSpeechProbability mismatch: {parsed.NoSpeechProbability}");

    // Malformed JSON never throws
    var bad = SpeechServices.ParseWhisperJsonFull("{broken json");
    Require(bad is null, "Malformed JSON must degrade safely to null.");

    // 3. Targeted second-pass prompt is bounded <= 400 chars and includes candidates
    var secondPassPrompt = BannerlordTurkishVocabularyProvider.BuildTargetedSecondPassPrompt(
        ["Lageta", "Poros", "Vlandiya Öncüsü", "Eşkıya"],
        maxLength: 400);
    Require(secondPassPrompt.Length <= 400 &&
            secondPassPrompt.Contains("Lageta", StringComparison.Ordinal) &&
            secondPassPrompt.Contains("Poros", StringComparison.Ordinal),
        "Targeted second-pass prompt must be bounded and contain candidate terms.");

    return Task.CompletedTask;
}

sealed class FakeWhisperFallbackRunner : ISpeechProcessRunner
{
    public List<IReadOnlyList<string>> Invocations { get; } = new();

    public Task<ProcessRunResult> RunAsync(ProcessStartInfo start, string? stdin = null, CancellationToken cancellationToken = default)
    {
        var args = start.ArgumentList.ToArray();
        Invocations.Add(args);

        if (args.Contains("--prompt"))
        {
            throw new SpeechProcessException(
                "Whisper başarısız",
                exitCode: 1,
                elapsedMilliseconds: 15,
                stderrSummary: "error: unknown argument: --prompt");
        }

        var ofIndex = Array.IndexOf(args, "-of");
        if (ofIndex >= 0 && ofIndex + 1 < args.Length)
        {
            File.WriteAllText(args[ofIndex + 1] + ".txt", "valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?", Encoding.UTF8);
        }

        return Task.FromResult(new ProcessRunResult(0, 22, string.Empty));
    }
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
