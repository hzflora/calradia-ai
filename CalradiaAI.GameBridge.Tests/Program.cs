using System.Collections.Concurrent;
using System.Text;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;

var tests = new (string Name, Action Run)[]
{
    ("İlk oturum -1, aynı gün ikinci -2, yeni gün -1 oluşturur", CheckDailySequencing),
    ("Var olan dosyanın üzerine yazılmaz (CreateNew koruması)", CheckNoOverwrite),
    ("INFO, WARN, ERROR ve DEBUG çift kanal yönlendirmesi", CheckDualChannelLevels),
    ("Kampanya özeti RGL ve özel loga birebir yazılır, roster tanısı yalnızca özel logda kalır", CheckSnapshotAndRosterRouting),
    ("Unicode Türkçe karakterler UTF-8 olarak korunur", CheckTurkishUnicode),
    ("Exception mesajı ve stack trace özel loga yazılır, RGL kısa tutulur", CheckExceptionLogging),
    ("Log dizini erişim hatasında çökmez ve RGL'ye tek uyarı yazar", CheckDirectoryFailureResilience),
    ("Hatalı RGL sink veya dosya hatasında sonsuz döngü oluşmaz", CheckNoInfiniteRecursion),
    ("CampaignSnapshotFactory geçerli Contracts v1 DTO üretir (gerçek 0 ve null korunur)", CheckSnapshotFactory),
    ("Altın sınır değerleri (0..int.MaxValue) factory, validator, JSON ve Web parser boyunca kayıpsız korunur", CheckGoldRangeLosslessRoundTrip),
    ("SnapshotJsonSerializer çıktısı Web API SnapshotJsonParser ile tam uyumludur", CheckJsonCompatibilityWithWebParser),
    ("LoopbackHttpSnapshotTransport yalnızca yerel loopback uç noktalarını kabul eder", CheckTransportEndpointGuard),
    ("Publisher kapasite-1 kuyruğu latest-snapshot-wins davranışı uygular", CheckLatestSnapshotWins),
    ("Başarılı HTTP gönderimleri RGL'yi doldurmaz (ilk başarı INFO, sonrakiler DEBUG)", CheckSuccessAndNonSpammyLogging),
    ("HTTP 4xx reddi sonsuz retry yapmaz, RGL'de tek WARN yazar ve başarı sonrası seriyi sıfırlar", CheckHttp4xxStreakDeduplicationAndNoRetry),
    ("Timeout ve geçici ağ hatasında kontrollü retry ve otomatik toparlanma çalışır", CheckRetryAndRecovery),
    ("Publisher Dispose sırasında bekleyen isteği iptal eder ve kaynakları temizler", CheckCleanShutdownAndCancellation),
    ("LoopbackHttpSnapshotTransport gerçek CalradiaAI.Web /api/snapshots ile uçtan uca çalışır", CheckEndToEndLoopbackWithWebApi)
}
.Concat(PartyRosterCollectorTests.GetTests())
.Concat(PrisonerRosterCollectorTests.GetTests())
.Concat(HeroIdentityCollectorTests.GetTests())
.Concat(HeroCultureV5CollectorTests.GetTests())
.Concat(NativeOverlayTests.GetTests())
.Concat(NativeVoiceTests.GetTests())
.Concat(Phase10StabilizationTests.GetTests())
.Concat(ConversationHistoryPipelineTests.GetTests())
.Concat(PlaybackInterruptionAndV6Tests.GetTests())
.Concat(DualModelGameBridgeTests.GetTests())
.Concat(PopupDrawerAndKingdomV7Tests.GetTests())
.Concat(V050CollectorsAndConfirmationUiTests.GetTests())
.Concat(CompanionLifecycleAndMaskedUiTests.GetTests())
.ToArray();

foreach (var test in tests)
{
    test.Run();
    Console.WriteLine($"GEÇTİ  {test.Name}");
}

Console.WriteLine($"TOPLAM {tests.Length}/{tests.Length} test geçti.");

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
    var blockingFile = Path.Combine(temp.Path, "not-a-directory");
    File.WriteAllText(blockingFile, "blocker", Encoding.UTF8);

    var rgl = new List<string>();
    using var logger = new GameBridgeLogger(blockingFile, rgl.Add, () => DateTimeOffset.Now, 7777);

    Require(!logger.IsFileLoggingEnabled, "Hatalı dizinde dosya loglaması kapalı olmalı.");
    Require(rgl.Count == 1 && rgl[0].Contains("Özel log dosyası başlatılamadı", StringComparison.Ordinal),
        "Başlatma hatası RGL'ye bildirilmedi.");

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

    using var logger = new GameBridgeLogger(blockingFile, throwingSink, () => DateTimeOffset.Now, 8888);
    logger.Info("Test");
    logger.Warn("Uyarı");
    logger.Error("Hata", new Exception("iç hata"));
    logger.Debug("Debug");

    Require(rglCalls == 4, $"Beklenen RGL çağrı sayısı 4 (1 başlatma uyarısı + 3 log), alınan: {rglCalls}");
}

static void CheckSnapshotFactory()
{
    var localTime = new DateTimeOffset(2026, 12, 15, 23, 10, 0, TimeSpan.FromHours(3));
    var active = CampaignSnapshotFactory.CreateActiveSnapshot(
        sessionId: "sess-abc123",
        capturedAtUtc: localTime,
        gameState: SnapshotConstants.GameStateCampaign,
        playerName: "  Tunric\n",
        clanName: "   ",
        culture: null,
        gold: 0,
        troopCount: 0);

    Require(active.SchemaVersion == 1, "SchemaVersion 1 olmalı.");
    Require(active.SessionId == "sess-abc123", "SessionId korunmadı.");
    Require(active.CapturedAtUtc.Offset == TimeSpan.Zero, "CapturedAtUtc UTC'ye çevrilmedi.");
    Require(active.Source == SnapshotConstants.SourceGameBridge, "Source gameBridge olmalı.");
    Require(active.GameState == SnapshotConstants.GameStateCampaign, "GameState campaign olmalı.");
    Require(active.PlayerName == "Tunric", "PlayerName temizlenmedi.");
    Require(active.ClanName == null, "Boşluklu klan null olmalı.");
    Require(active.Culture == null, "Culture null kalmalı.");
    Require(active.Gold == 0, "Gerçek 0 altın korunmalı.");
    Require(active.TroopCount == 0, "Gerçek 0 birlik korunmalı.");

    var validation = SnapshotValidator.Validate(active, localTime.ToUniversalTime());
    Require(validation.IsValid, "Factory çıktısı validator'dan geçemedi: " + string.Join("; ", validation.Errors));

    var cleared = CampaignSnapshotFactory.CreateSessionEndedSnapshot(
        sessionId: "sess-abc123",
        capturedAtUtc: localTime,
        gameState: SnapshotConstants.GameStateMainMenu);
    Require(cleared.GameState == SnapshotConstants.GameStateMainMenu, "Cleared state mainMenu olmalı.");
    Require(cleared.PlayerName == null && cleared.Gold == null && cleared.TroopCount == null,
        "Oturum sonu snapshot alanları null olmalı.");
}

static void CheckGoldRangeLosslessRoundTrip()
{
    Require(SnapshotConstants.MaxGold == int.MaxValue,
        $"SnapshotConstants.MaxGold int.MaxValue olmalı, bulunan: {SnapshotConstants.MaxGold}");

    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 45, 0, TimeSpan.Zero);
    var values = new[] { 0, 999_999_999, 1_000_000_000, 1_500_000_000, int.MaxValue };

    foreach (var gold in values)
    {
        var snapshot = CampaignSnapshotFactory.CreateActiveSnapshot(
            sessionId: "gold-check",
            capturedAtUtc: nowUtc,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: gold,
            troopCount: 29);

        Require(snapshot.Gold == gold, $"Factory altın değerini değiştirdi: beklenen={gold}, alınan={snapshot.Gold}");

        var validation = SnapshotValidator.Validate(snapshot, nowUtc);
        Require(validation.IsValid, $"Validator {gold} altını reddetti: " + string.Join("; ", validation.Errors));

        var json = SnapshotJsonSerializer.Serialize(snapshot);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), nowUtc.AddSeconds(1));
        Require(parsed.IsValid && parsed.Snapshot != null,
            $"Web SnapshotJsonParser {gold} altını reddetti: " + string.Join("; ", parsed.Errors));
        Require(parsed.Snapshot.Gold == gold,
            $"Web SnapshotJsonParser altın değerini koruyamadı: beklenen={gold}, alınan={parsed.Snapshot.Gold}");
    }

    // Negative gold must still be treated as unavailable (null) by factory and rejected by validator.
    var negFromFactory = CampaignSnapshotFactory.CreateActiveSnapshot(
        "gold-check", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, -5, 29);
    Require(negFromFactory.Gold == null, "Negatif altın factory'de null'a çevrilmeliydi.");

    var invalidNegative = new CampaignSnapshot
    {
        SchemaVersion = 1,
        SessionId = "gold-check",
        CapturedAtUtc = nowUtc,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        Gold = -1,
        TroopCount = 29
    };
    Require(!SnapshotValidator.Validate(invalidNegative, nowUtc).IsValid, "Validator negatif altını reddetmeliydi.");
}

static void CheckJsonCompatibilityWithWebParser()
{
    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 15, 30, 123, TimeSpan.Zero);
    var snapshot = CampaignSnapshotFactory.CreateActiveSnapshot(
        sessionId: "gb-session-42",
        capturedAtUtc: nowUtc,
        gameState: SnapshotConstants.GameStateCampaign,
        playerName: "Börü \"Kılıç\" \\ Şahin",
        clanName: "dey Corvand",
        culture: null,
        gold: 0,
        troopCount: 2);

    var json = SnapshotJsonSerializer.Serialize(snapshot);
    var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), nowUtc.AddSeconds(1));

    Require(parsed.IsValid && parsed.Snapshot != null,
        "GameBridge JSON çıktısı Web SnapshotJsonParser'dan geçemedi: " + string.Join("; ", parsed.Errors));
    Require(parsed.Snapshot.SchemaVersion == 1, "SchemaVersion eşleşmedi.");
    Require(parsed.Snapshot.SessionId == "gb-session-42", "SessionId eşleşmedi.");
    Require(parsed.Snapshot.Source == "gameBridge", "Source eşleşmedi.");
    Require(parsed.Snapshot.GameState == "campaign", "GameState eşleşmedi.");
    Require(parsed.Snapshot.PlayerName == "Börü \"Kılıç\" \\ Şahin", "Özel karakterli ad bozuldu.");
    Require(parsed.Snapshot.ClanName == "dey Corvand", "Klan adı eşleşmedi.");
    Require(parsed.Snapshot.Culture == null, "Null kültür bozuldu.");
    Require(parsed.Snapshot.Gold == 0, "Gerçek 0 altın bozuldu.");
    Require(parsed.Snapshot.TroopCount == 2, "Birlik sayısı eşleşmedi.");

    var ended = CampaignSnapshotFactory.CreateSessionEndedSnapshot("gb-session-42", nowUtc, SnapshotConstants.GameStateDisconnected);
    var endedJson = SnapshotJsonSerializer.Serialize(ended);
    var endedParsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(endedJson), nowUtc.AddSeconds(1));
    Require(endedParsed.IsValid && endedParsed.Snapshot.GameState == "disconnected" && endedParsed.Snapshot.Gold == null,
        "Disconnected JSON Web parser'dan geçemedi.");
}

static void CheckTransportEndpointGuard()
{
    using (var local1 = new LoopbackHttpSnapshotTransport("http://127.0.0.1:5187/api/snapshots"))
    using (var local2 = new LoopbackHttpSnapshotTransport("http://localhost:5187/api/snapshots"))
    {
        Require(local1.Endpoint.Host == "127.0.0.1", "Loopback IP reddedildi.");
        Require(local2.Endpoint.Host == "localhost", "Localhost reddedildi.");
    }

    ExpectThrows<ArgumentException>(() => new LoopbackHttpSnapshotTransport("https://example.com/api/snapshots"));
    ExpectThrows<ArgumentException>(() => new LoopbackHttpSnapshotTransport("http://192.168.1.10:5187/api/snapshots"));
}

static void CheckLatestSnapshotWins()
{
    using var temp = new TempDir();
    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 20, 0, TimeSpan.Zero);
    using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => nowUtc, 3001);

    var firstEntered = new ManualResetEventSlim(false);
    var releaseFirst = new ManualResetEventSlim(false);
    var sentPayloads = new ConcurrentQueue<string>();
    var callNumber = 0;

    using var transport = new FakeSnapshotTransport((json, ct) =>
    {
        var n = Interlocked.Increment(ref callNumber);
        sentPayloads.Enqueue(json);
        if (n == 1)
        {
            firstEntered.Set();
            releaseFirst.Wait(ct);
        }

        return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
    });

    using var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);

    // Enqueue #1 and wait until worker is blocked sending it.
    publisher.Enqueue(MakeSnapshot("s-queue", nowUtc, gold: 100));
    Require(firstEntered.Wait(TimeSpan.FromSeconds(3)), "İlk gönderim başlamadı.");

    // While #1 is in flight, enqueue #2, #3, #4, #5 -> only #5 should survive in the capacity-1 slot.
    publisher.Enqueue(MakeSnapshot("s-queue", nowUtc, gold: 200));
    publisher.Enqueue(MakeSnapshot("s-queue", nowUtc, gold: 300));
    publisher.Enqueue(MakeSnapshot("s-queue", nowUtc, gold: 400));
    publisher.Enqueue(MakeSnapshot("s-queue", nowUtc, gold: 500));

    Require(publisher.ReplacedSnapshotCount == 3,
        $"3 ara snapshot değiştirilmiş olmalıydı, gözlemlenen: {publisher.ReplacedSnapshotCount}");

    releaseFirst.Set();
    WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(3), "İkinci (en güncel) snapshot gönderilmedi.");

    var payloads = sentPayloads.ToArray();
    Require(payloads.Length == 2, $"Toplam 2 gönderim bekleniyordu, alınan: {payloads.Length}");
    Require(payloads[0].Contains("\"gold\":100", StringComparison.Ordinal), "İlk gönderim 100 altın olmalıydı.");
    Require(payloads[1].Contains("\"gold\":500", StringComparison.Ordinal), "İkinci gönderim en güncel 500 altın olmalıydı.");
}

static void CheckSuccessAndNonSpammyLogging()
{
    using var temp = new TempDir();
    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 25, 0, TimeSpan.Zero);
    var rgl = new ConcurrentQueue<string>();
    string logPath;

    using (var logger = new GameBridgeLogger(temp.Path, rgl.Enqueue, () => nowUtc, 3002))
    {
        logPath = logger.LogFilePath;
        using var transport = new FakeSnapshotTransport((_, __) =>
            Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK")));
        using var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);

        publisher.Enqueue(MakeSnapshot("s-ok", nowUtc, gold: 1000));
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(3), "1. snapshot gönderilmedi.");

        publisher.Enqueue(MakeSnapshot("s-ok", nowUtc, gold: 1100));
        WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(3), "2. snapshot gönderilmedi.");

        publisher.Enqueue(MakeSnapshot("s-ok", nowUtc, gold: 1200));
        WaitUntil(() => publisher.SentSuccessCount == 3, TimeSpan.FromSeconds(3), "3. snapshot gönderilmedi.");

        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Logger flush başarısız.");
    }

    var rglList = rgl.ToArray();
    // RGL should have startup, first snapshot milestone, and shutdown — NOT routine 2nd/3rd HTTP 200 logs.
    Require(rglList.Count(l => l.Contains("İlk canlı snapshot", StringComparison.Ordinal)) == 1,
        "İlk canlı snapshot RGL'ye tam 1 kez yazılmalıydı.");
    Require(!rglList.Any(l => l.Contains("gold=1100", StringComparison.Ordinal) || l.Contains("gold=1200", StringComparison.Ordinal)),
        "Rutin başarılı HTTP yanıtları RGL'ye yazılmamalıydı.");

    var fileText = File.ReadAllText(logPath, Encoding.UTF8);
    Require(fileText.Contains("gold=1100", StringComparison.Ordinal) && fileText.Contains("gold=1200", StringComparison.Ordinal),
        "Rutin başarılı HTTP yanıtları özel loga DEBUG olarak yazılmalıydı.");
}

static void CheckHttp4xxStreakDeduplicationAndNoRetry()
{
    using var temp = new TempDir();
    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 30, 0, TimeSpan.Zero);
    var rgl = new ConcurrentQueue<string>();
    string logPath;

    var attempts = 0;
    using (var logger = new GameBridgeLogger(temp.Path, rgl.Enqueue, () => nowUtc, 3003))
    {
        logPath = logger.LogFilePath;
        using var transport = new FakeSnapshotTransport((_, __) =>
        {
            var n = Interlocked.Increment(ref attempts);
            // Streak 1: attempts 1, 2, 3 -> HTTP 400
            // Recovery: attempt 4 -> HTTP 200
            // Streak 2: attempt 5 -> HTTP 400 (must warn RGL again), attempt 6 -> HTTP 400 (DEBUG only)
            // Final recovery: attempt 7 -> HTTP 200
            return Task.FromResult(n switch
            {
                1 => new SnapshotSendResult(SnapshotSendStatus.Rejected, 400, "HTTP 400: Bad Request #1"),
                2 => new SnapshotSendResult(SnapshotSendStatus.Rejected, 400, "HTTP 400: Bad Request #2"),
                3 => new SnapshotSendResult(SnapshotSendStatus.Rejected, 400, "HTTP 400: Bad Request #3"),
                4 => new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"),
                5 => new SnapshotSendResult(SnapshotSendStatus.Rejected, 400, "HTTP 400: New Streak #1"),
                6 => new SnapshotSendResult(SnapshotSendStatus.Rejected, 400, "HTTP 400: New Streak #2"),
                _ => new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK")
            });
        });

        var options = new SnapshotPublisherOptions
        {
            InitialRetryDelay = TimeSpan.FromMilliseconds(25),
            MaxRetryDelay = TimeSpan.FromMilliseconds(80)
        };

        using var publisher = new SnapshotPublisher(transport, logger, options, () => nowUtc);

        // 1st 400 -> must NOT be retried automatically.
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 10));
        WaitUntil(() => Volatile.Read(ref attempts) == 1, TimeSpan.FromSeconds(2), "1. 400 isteği yapılmadı.");
        Thread.Sleep(120);
        Require(Volatile.Read(ref attempts) == 1, $"HTTP 400 otomatik yeniden denenmemeliydi, deneme sayısı: {attempts}");

        // 2nd and 3rd 400 in the same streak -> still no retry, no extra RGL WARN.
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 20));
        WaitUntil(() => Volatile.Read(ref attempts) == 2, TimeSpan.FromSeconds(2), "2. 400 isteği yapılmadı.");
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 30));
        WaitUntil(() => Volatile.Read(ref attempts) == 3, TimeSpan.FromSeconds(2), "3. 400 isteği yapılmadı.");

        // 4th attempt succeeds -> resets 4xx streak.
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 40));
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(2), "4xx serisi sonrası başarılı snapshot gönderilemedi.");

        // 5th & 6th attempts -> new 400 streak (5th must write a new RGL WARN; 6th DEBUG only).
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 50));
        WaitUntil(() => Volatile.Read(ref attempts) == 5, TimeSpan.FromSeconds(2), "5. 400 isteği yapılmadı.");
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 60));
        WaitUntil(() => Volatile.Read(ref attempts) == 6, TimeSpan.FromSeconds(2), "6. 400 isteği yapılmadı.");

        // 7th attempt succeeds cleanly.
        publisher.Enqueue(MakeSnapshot("s-400", nowUtc, gold: 70));
        WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(2), "İkinci 4xx serisi sonrası snapshot gönderilemedi.");

        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Logger flush başarısız.");
    }

    var rglRejectWarns = rgl.ToArray().Where(l => l.Contains("[WARN]", StringComparison.Ordinal) && l.Contains("reddetti", StringComparison.Ordinal)).ToArray();
    Require(rglRejectWarns.Length == 2,
        $"İki ayrı 4xx serisi için RGL'de tam 2 WARN bekleniyordu, bulunan: {rglRejectWarns.Length}");
    Require(rglRejectWarns[0].Contains("Bad Request #1", StringComparison.Ordinal), "1. seri RGL WARN detayı eksik.");
    Require(rglRejectWarns[1].Contains("New Streak #1", StringComparison.Ordinal), "2. seri RGL WARN detayı eksik.");

    var fileText = File.ReadAllText(logPath, Encoding.UTF8);
    Require(fileText.Contains("[DEBUG]", StringComparison.Ordinal) && fileText.Contains("red #2, HTTP 400: Bad Request #2", StringComparison.Ordinal),
        "1. serideki 2. 400 özel logda DEBUG olarak bulunamadı.");
    Require(fileText.Contains("red #3, HTTP 400: Bad Request #3", StringComparison.Ordinal),
        "1. serideki 3. 400 özel logda DEBUG olarak bulunamadı.");
    Require(fileText.Contains("red #2, HTTP 400: New Streak #2", StringComparison.Ordinal),
        "2. serideki 2. 400 özel logda DEBUG olarak bulunamadı.");
}

static void CheckRetryAndRecovery()
{
    using var temp = new TempDir();
    var rgl = new ConcurrentQueue<string>();
    string logPath;
    var attempts = 0;

    using (var logger = new GameBridgeLogger(temp.Path, rgl.Enqueue, () => DateTimeOffset.Now, 3004))
    {
        logPath = logger.LogFilePath;
        using var transport = new FakeSnapshotTransport((_, __) =>
        {
            var n = Interlocked.Increment(ref attempts);
            if (n == 1) return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
            if (n == 2) return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Timeout, detail: "HTTP zaman aşımı"));
            if (n == 3) return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: "Bağlantı reddedildi"));
            return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
        });

        var options = new SnapshotPublisherOptions
        {
            InitialRetryDelay = TimeSpan.FromMilliseconds(40),
            MaxRetryDelay = TimeSpan.FromMilliseconds(120)
        };

        using var publisher = new SnapshotPublisher(transport, logger, options);
        publisher.Enqueue(MakeSnapshot("s-retry", DateTimeOffset.UtcNow, gold: 800));
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(3), "İlk başarılı gönderim tamamlanmadı.");

        publisher.Enqueue(MakeSnapshot("s-retry", DateTimeOffset.UtcNow, gold: 900));
        WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(5),
            "Timeout ve geçici hata sonrası retry toparlanmadı.");

        Require(Volatile.Read(ref attempts) == 4, $"4 deneme (OK -> Timeout -> Fail -> OK) bekleniyordu, alınan: {attempts}");
        Require(logger.Flush(TimeSpan.FromSeconds(2)), "Flush başarısız.");
    }

    var rglList = rgl.ToArray();
    Require(rglList.Count(l => l.Contains("ulaşılamadı", StringComparison.Ordinal)) == 1,
        "Tekrarlanan bağlantı hataları RGL'yi doldurmamalıydı.");
    Require(rglList.Any(l => l.Contains("bağlantısı yeniden kuruldu", StringComparison.Ordinal)),
        "Yeniden bağlanma olayı loglanmadı.");

    var fileText = File.ReadAllText(logPath, Encoding.UTF8);
    Require(fileText.Contains("Yeniden deneme başarısız (deneme #2", StringComparison.Ordinal),
        "İkinci deneme hatası özel logda DEBUG olarak kaydedilmedi.");
}

static void CheckCleanShutdownAndCancellation()
{
    using var temp = new TempDir();
    var nowUtc = new DateTimeOffset(2026, 12, 15, 20, 40, 0, TimeSpan.Zero);
    using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => nowUtc, 3005);

    var sendStarted = new ManualResetEventSlim(false);
    var cancelObserved = new ManualResetEventSlim(false);

    var transport = new FakeSnapshotTransport(async (_, ct) =>
    {
        sendStarted.Set();
        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException)
        {
            cancelObserved.Set();
            throw;
        }

        return new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK");
    });

    var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);
    publisher.Enqueue(MakeSnapshot("s-cancel", nowUtc, gold: 50));
    Require(sendStarted.Wait(TimeSpan.FromSeconds(3)), "Gönderim başlamadı.");

    publisher.Dispose();

    Require(cancelObserved.Wait(TimeSpan.FromSeconds(2)), "Dispose sırasında devam eden HTTP isteği iptal edilmedi.");
    Require(transport.Disposed, "Dispose sırasında transport serbest bırakılmadı.");
    Require(!publisher.Enqueue(MakeSnapshot("s-cancel", nowUtc, gold: 60)), "Kapanmış publisher yeni öğe kabul etmemeli.");
}

static void CheckEndToEndLoopbackWithWebApi()
{
    using var temp = new TempDir();
    var app = WebDashboardApp.Create(
        args: ["--logging:loglevel:default=Warning"],
        portOverride: 0);

    app.StartAsync().GetAwaiter().GetResult();
    try
    {
        var server = (Microsoft.AspNetCore.Hosting.Server.IServer)app.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer))!;
        var address = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
        var endpoint = address.TrimEnd('/') + "/api/snapshots";

        using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 4040);
        using var transport = new LoopbackHttpSnapshotTransport(endpoint, TimeSpan.FromSeconds(2));
        using var publisher = new SnapshotPublisher(transport, logger);

        var liveSnap = CampaignSnapshotFactory.CreateActiveSnapshot(
            sessionId: "live-e2e-1",
            capturedAtUtc: DateTimeOffset.UtcNow,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: 1_500_000_000,
            troopCount: 29);

        publisher.Enqueue(liveSnap);
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "Gerçek Web API'ye live snapshot gönderilemedi.");

        var store = (SnapshotStore)app.Services.GetService(typeof(SnapshotStore))!;
        var state = store.GetCurrentState();
        Require(state.ConnectionStatus == "connected" && state.HasSnapshot && state.Snapshot != null,
            "Web API canlı GameBridge snapshot'ını kabul etmedi.");
        Require(state.Snapshot.Source == "gameBridge", "Web API source=gameBridge olarak kaydetmedi.");
        Require(state.Snapshot.PlayerName == "Geralt" && state.Snapshot.Gold == 1_500_000_000 && state.Snapshot.TroopCount == 29,
            "Web API 1.5 milyar altın snapshot değerini koruyamadı.");

        var maxGoldSnap = CampaignSnapshotFactory.CreateActiveSnapshot(
            sessionId: "live-e2e-1",
            capturedAtUtc: DateTimeOffset.UtcNow,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: int.MaxValue,
            troopCount: 29);
        publisher.Enqueue(maxGoldSnap);
        WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(4), "int.MaxValue altın snapshot gönderilemedi.");
        Require(store.GetCurrentState().Snapshot?.Gold == int.MaxValue, "Web API int.MaxValue altın değerini koruyamadı.");

        var ended = CampaignSnapshotFactory.CreateSessionEndedSnapshot("live-e2e-1", DateTimeOffset.UtcNow, SnapshotConstants.GameStateMainMenu);
        publisher.Enqueue(ended);
        WaitUntil(() => publisher.SentSuccessCount == 3, TimeSpan.FromSeconds(4), "MainMenu snapshot gönderilemedi.");

        var clearedState = store.GetCurrentState();
        Require(clearedState.ConnectionStatus == "waiting" && !clearedState.HasSnapshot && clearedState.Snapshot == null,
            "MainMenu sonrası Web API durumu temizlenmedi.");
    }
    finally
    {
        app.StopAsync().GetAwaiter().GetResult();
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}

static CampaignSnapshot MakeSnapshot(string sessionId, DateTimeOffset utcNow, int gold) =>
    CampaignSnapshotFactory.CreateActiveSnapshot(
        sessionId: sessionId,
        capturedAtUtc: utcNow,
        gameState: SnapshotConstants.GameStateCampaign,
        playerName: "Tunric",
        clanName: "dey Corvand",
        culture: null,
        gold: gold,
        troopCount: 1);

static void WaitUntil(Func<bool> predicate, TimeSpan timeout, string failureMessage)
{
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
        if (predicate()) return;
        Thread.Sleep(15);
    }

    throw new InvalidOperationException(failureMessage);
}

static void ExpectThrows<TException>(Action action) where TException : Exception
{
    try { action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Beklenen istisna oluşmadı: {typeof(TException).Name}");
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class FakeSnapshotTransport : ISnapshotTransport
{
    private readonly Func<string, CancellationToken, Task<SnapshotSendResult>> _handler;
    public Uri Endpoint { get; } = new Uri(LoopbackHttpSnapshotTransport.DefaultEndpointUrl);
    public bool Disposed { get; private set; }

    public FakeSnapshotTransport(Func<string, CancellationToken, Task<SnapshotSendResult>> handler)
    {
        _handler = handler;
    }

    public Task<SnapshotSendResult> SendAsync(string jsonPayload, CancellationToken cancellationToken) =>
        _handler(jsonPayload, cancellationToken);

    public void Dispose()
    {
        Disposed = true;
    }
}

sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "calradia-gb-test-" + Guid.NewGuid().ToString("N"));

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
