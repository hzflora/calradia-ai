using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Text.Json;
using CalradiaAI.Services;

if (args.Contains("--child"))
{
    File.WriteAllText(args[1], Environment.ProcessId.ToString());
    await Task.Delay(Timeout.Infinite);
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
    ("Yerel yardımcı işlem iptalde kapanır", CheckProcessCancellation)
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
            root.GetProperty("options").GetProperty("num_predict").GetInt32() == 220, "Kısa yanıt ayarları yanlış.");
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
