using System.Text;
using CalradiaAI.GameBridge;

var tests = new (string Name, Action Run)[]
{
    ("İlk oturum -1, aynı gün ikinci -2, yeni gün -1 oluşturur", CheckDailySequencing),
    ("Var olan dosyanın üzerine yazılmaz (CreateNew koruması)", CheckNoOverwrite),
    ("INFO, WARN, ERROR ve DEBUG çift kanal yönlendirmesi", CheckDualChannelLevels),
    ("Kampanya özeti RGL ve özel loga birebir yazılır, roster tanısı yalnızca özel logda kalır", CheckSnapshotAndRosterRouting),
    ("Unicode Türkçe karakterler UTF-8 olarak korunur", CheckTurkishUnicode),
    ("Exception mesajı ve stack trace özel loga yazılır, RGL kısa tutulur", CheckExceptionLogging),
    ("Log dizini erişim hatasında çökmez ve RGL'ye tek uyarı yazar", CheckDirectoryFailureResilience),
    ("Hatalı RGL sink veya dosya hatasında sonsuz döngü oluşmaz", CheckNoInfiniteRecursion)
};

foreach (var test in tests)
{
    test.Run();
    Console.WriteLine($"GEÇTİ  {test.Name}");
}

static void CheckDailySequencing()
{
    using var temp = new TempDir();
    var day1 = new DateTimeOffset(2026, 12, 15, 21, 40, 31, 358, TimeSpan.FromHours(3));
    var day2 = new DateTimeOffset(2026, 12, 16, 0, 5, 10, 100, TimeSpan.FromHours(3));
    var rgl = new List<string>();

    string file1, file2, file3;
    using (var logger1 = new GameBridgeLogger(temp.Path, rgl.Add, () => day1, 10852))
    {
        Require(logger1.IsFileLoggingEnabled, "İlk oturumda dosya logu açılamadı.");
        file1 = logger1.LogFilePath;
        Require(Path.GetFileName(file1) == "gamebridge_15-12-26-1.log", "İlk dosya adı -1 değil: " + file1);
        logger1.Info("Oturum 1");
        Require(logger1.Flush(TimeSpan.FromSeconds(2)), "Flush 1 zaman aşımına uğradı.");
    }

    using (var logger2 = new GameBridgeLogger(temp.Path, rgl.Add, () => day1.AddMinutes(5), 10853))
    {
        Require(logger2.IsFileLoggingEnabled, "İkinci oturumda dosya logu açılamadı.");
        file2 = logger2.LogFilePath;
        Require(Path.GetFileName(file2) == "gamebridge_15-12-26-2.log", "İkinci dosya adı -2 değil: " + file2);
        logger2.Info("Oturum 2");
        Require(logger2.Flush(TimeSpan.FromSeconds(2)), "Flush 2 zaman aşımına uğradı.");
    }

    using (var logger3 = new GameBridgeLogger(temp.Path, rgl.Add, () => day2, 10854))
    {
        Require(logger3.IsFileLoggingEnabled, "Yeni günde dosya logu açılamadı.");
        file3 = logger3.LogFilePath;
        Require(Path.GetFileName(file3) == "gamebridge_16-12-26-1.log", "Yeni gün dosya adı -1 değil: " + file3);
        logger3.Info("Yeni gün");
        Require(logger3.Flush(TimeSpan.FromSeconds(2)), "Flush 3 zaman aşımına uğradı.");
    }

    Require(File.ReadAllText(file1, Encoding.UTF8).Contains("Oturum 1", StringComparison.Ordinal), "Dosya 1 içeriği bozuldu.");
    Require(File.ReadAllText(file2, Encoding.UTF8).Contains("Oturum 2", StringComparison.Ordinal), "Dosya 2 içeriği eksik.");
    Require(File.ReadAllText(file3, Encoding.UTF8).Contains("Yeni gün", StringComparison.Ordinal), "Dosya 3 içeriği eksik.");
}

static void CheckNoOverwrite()
{
    using var temp = new TempDir();
    var now = new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.FromHours(3));
    var existing1 = Path.Combine(temp.Path, "gamebridge_15-12-26-1.log");
    var existing5 = Path.Combine(temp.Path, "gamebridge_15-12-26-5.log");
    File.WriteAllText(existing1, "KORUNAN_ICERIK_1", Encoding.UTF8);
    File.WriteAllText(existing5, "KORUNAN_ICERIK_5", Encoding.UTF8);

    using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => now, 2001);
    Require(Path.GetFileName(logger.LogFilePath) == "gamebridge_15-12-26-6.log",
        "En yüksek sıra + 1 seçilmedi: " + logger.LogFilePath);
    logger.Info("Altıncı oturum");
    Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");

    Require(File.ReadAllText(existing1, Encoding.UTF8) == "KORUNAN_ICERIK_1", "Var olan -1 dosyasının üzerine yazıldı.");
    Require(File.ReadAllText(existing5, Encoding.UTF8) == "KORUNAN_ICERIK_5", "Var olan -5 dosyasının üzerine yazıldı.");
}

static void CheckDualChannelLevels()
{
    using var temp = new TempDir();
    var now = new DateTimeOffset(2026, 12, 15, 21, 40, 31, 358, TimeSpan.FromHours(3));
    var rgl = new List<string>();
    string logPath;

    using (var logger = new GameBridgeLogger(temp.Path, rgl.Add, () => now, 10852))
    {
        logPath = logger.LogFilePath;
        logger.Info("Modül hazır.", "sess01");
        logger.Warn("Eksik klan verisi.", "sess01");
        logger.Error("Beklenmeyen hata.", null, "sess01");
        logger.Debug("Yalnızca özel loga gitmeli.", "sess01");
        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");
    }

    Require(rgl.Count == 3, $"RGL'ye yalnızca INFO/WARN/ERROR gitmeliydi, alınan: {rgl.Count}");
    Require(rgl[0] == "[CalradiaAI.GameBridge] Modül hazır.", "INFO RGL biçimi yanlış: " + rgl[0]);
    Require(rgl[1] == "[CalradiaAI.GameBridge] [WARN] Eksik klan verisi.", "WARN RGL biçimi yanlış: " + rgl[1]);
    Require(rgl[2] == "[CalradiaAI.GameBridge] [ERROR] Beklenmeyen hata.", "ERROR RGL biçimi yanlış: " + rgl[2]);
    Require(!rgl.Any(line => line.Contains("Yalnızca özel loga gitmeli.", StringComparison.Ordinal)),
        "DEBUG kaydı RGL'ye sızdı.");

    var lines = File.ReadAllLines(logPath, Encoding.UTF8);
    Require(lines.Length == 4, $"Özel logda 4 satır bekleniyordu, bulunan: {lines.Length}");
    Require(lines[0].Contains("[2026-12-15 21:40:31.358]", StringComparison.Ordinal), "Yerel tarih/saat eksik.");
    Require(lines[0].Contains("[UTC:2026-12-15T18:40:31.3580000+00:00]", StringComparison.Ordinal), "UTC damgası eksik.");
    Require(lines[0].Contains("[INFO] [PID:10852] [Session:sess01]", StringComparison.Ordinal), "INFO/PID/Session başlığı eksik.");
    Require(lines[1].Contains("[WARN] [PID:10852] [Session:sess01]", StringComparison.Ordinal), "WARN başlığı eksik.");
    Require(lines[2].Contains("[ERROR] [PID:10852] [Session:sess01]", StringComparison.Ordinal), "ERROR başlığı eksik.");
    Require(lines[3].Contains("[DEBUG] [PID:10852] [Session:sess01] Yalnızca özel loga gitmeli.", StringComparison.Ordinal), "DEBUG satırı özel logda yok.");
}

static void CheckSnapshotAndRosterRouting()
{
    using var temp = new TempDir();
    var now = new DateTimeOffset(2026, 12, 15, 21, 45, 0, TimeSpan.FromHours(3));
    var rgl = new List<string>();
    var summary = "[CalradiaAI.GameBridge] Kampanya özeti | utc=2026-12-15T18:45:00.0000000+00:00 | karakter=Tunric | klan=dey Corvand | altın=1000 | birlik=2";
    string logPath;

    using (var logger = new GameBridgeLogger(temp.Path, rgl.Add, () => now, 10852))
    {
        logPath = logger.LogFilePath;
        logger.Debug("Roster özeti | TotalManCount=2 | TotalRegulars=0 | TotalHeroes=2 | Count=2", "abcd1234");
        logger.Debug("Roster elemanları (adet=2): [0] Ad=Tunric, IsHero=True, Number=1; [1] Ad=Nathanos, IsHero=True, Number=1", "abcd1234");
        logger.Info(summary, "abcd1234", rglMessage: summary);
        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");
    }

    Require(rgl.Count == 1 && rgl[0] == summary, "RGL'de yalnızca birebir kampanya özeti satırı olmalıydı.");
    var content = File.ReadAllText(logPath, Encoding.UTF8);
    Require(content.Contains("TotalManCount=2 | TotalRegulars=0 | TotalHeroes=2 | Count=2", StringComparison.Ordinal),
        "Roster özeti özel loga yazılmadı.");
    Require(content.Contains("Ad=Nathanos, IsHero=True, Number=1", StringComparison.Ordinal),
        "Roster eleman listesi özel loga yazılmadı.");
    Require(content.Contains(summary, StringComparison.Ordinal), "Kampanya özeti özel loga yazılmadı.");
}

static void CheckTurkishUnicode()
{
    using var temp = new TempDir();
    var now = new DateTimeOffset(2026, 12, 15, 21, 50, 0, TimeSpan.FromHours(3));
    const string text = "Özel Türkçe metin: Şğüöçı İŞĞÜÖÇI · Bozkır Kılıcı · altın=0 · birlik=1";
    string logPath;

    using (var logger = new GameBridgeLogger(temp.Path, _ => { }, () => now, 5555))
    {
        logPath = logger.LogFilePath;
        logger.Info(text, "tr-01");
        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");
    }

    var rawBytes = File.ReadAllBytes(logPath);
    Require(!(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF),
        "UTF-8 BOM yazılmamalıydı.");
    var content = Encoding.UTF8.GetString(rawBytes);
    Require(content.Contains(text, StringComparison.Ordinal), "Türkçe karakterler UTF-8 olarak korunmadı.");
}

static void CheckExceptionLogging()
{
    using var temp = new TempDir();
    var now = new DateTimeOffset(2026, 12, 15, 21, 55, 0, TimeSpan.FromHours(3));
    var rgl = new List<string>();
    string logPath;

    Exception captured;
    try { throw new InvalidOperationException("Örnek test istisnası"); }
    catch (Exception ex) { captured = ex; }

    using (var logger = new GameBridgeLogger(temp.Path, rgl.Add, () => now, 9999))
    {
        logPath = logger.LogFilePath;
        logger.Error("Snapshot alınamadı.", captured, "err01");
        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");
    }

    Require(rgl.Count == 1 && rgl[0].Contains("InvalidOperationException: Örnek test istisnası", StringComparison.Ordinal),
        "RGL hata özeti beklenen biçimde değil.");
    Require(!rgl[0].Contains('\n'), "RGL çıktısı tek satır kalmalı.");

    var content = File.ReadAllText(logPath, Encoding.UTF8);
    Require(content.Contains("System.InvalidOperationException: Örnek test istisnası", StringComparison.Ordinal),
        "Exception mesajı özel logda yok.");
    Require(content.Contains("CheckExceptionLogging", StringComparison.Ordinal),
        "Stack trace özel loga yazılmadı.");
}

static void CheckDirectoryFailureResilience()
{
    using var temp = new TempDir();
    // Create a regular file where the logger expects a directory -> Directory.CreateDirectory must fail safely.
    var blockingFile = Path.Combine(temp.Path, "not-a-directory");
    File.WriteAllText(blockingFile, "blocker", Encoding.UTF8);

    var rgl = new List<string>();
    using var logger = new GameBridgeLogger(blockingFile, rgl.Add, () => DateTimeOffset.Now, 7777);

    Require(!logger.IsFileLoggingEnabled, "Hatalı dizinde dosya loglaması kapalı olmalı.");
    Require(rgl.Count == 1 && rgl[0].Contains("Özel log dosyası başlatılamadı", StringComparison.Ordinal),
        "Başlatma hatası RGL'ye bildirilmedi.");

    // Subsequent calls must still not throw and must continue forwarding INFO/WARN/ERROR to RGL.
    logger.Info("RGL üzerinden devam.", "s1");
    logger.Debug("Sessizce atlanmalı.", "s1");
    Require(rgl.Count == 2 && rgl[1] == "[CalradiaAI.GameBridge] RGL üzerinden devam.",
        "Dosya hatasından sonra RGL akışı bozuldu.");
}

static void CheckNoInfiniteRecursion()
{
    using var temp = new TempDir();
    var blockingFile = Path.Combine(temp.Path, "blocked");
    File.WriteAllText(blockingFile, "x", Encoding.UTF8);

    var rglCalls = 0;
    Action<string> throwingSink = _ =>
    {
        rglCalls++;
        throw new InvalidOperationException("RGL sink hatası");
    };

    // Even when BOTH directory creation and RGL sink throw, logger must never crash or recurse infinitely.
    using var logger = new GameBridgeLogger(blockingFile, throwingSink, () => DateTimeOffset.Now, 8888);
    logger.Info("Test");
    logger.Warn("Uyarı");
    logger.Error("Hata", new Exception("iç hata"));
    logger.Debug("Debug");

    Require(rglCalls == 4, $"Beklenen RGL çağrı sayısı 4 (1 başlatma uyarısı + 3 log), alınan: {rglCalls}");
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "calradia-gb-logtest-" + Guid.NewGuid().ToString("N"));

    public TempDir()
    {
        Directory.CreateDirectory(Path);
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch { }
    }
}
