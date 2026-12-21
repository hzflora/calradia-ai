using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

var repoRoot = FindRepoRoot();
var webContentRoot = Path.Combine(repoRoot, "CalradiaAI.Web");

var tests = new (string Name, Func<Task> Run)[]
{
    ("Varsayılan güncellik eşiği ve şema sabitleri", CheckDefaults),
    ("Sağlık uç noktası ve yerel statik panel dosyaları (CDN yok)", () => CheckHealthAndDashboardAssets(webContentRoot)),
    ("Geçerli demo snapshot, gerçek sıfır ve null alan koruması", () => CheckValidSnapshotsAndNullZeroSemantics(webContentRoot)),
    ("Geçersiz snapshot reddi, 16 KiB sınırı ve üzerine yazma koruması", () => CheckInvalidSnapshotsNeverOverwrite(webContentRoot)),
    ("SignalR canlı güncelleme, 10 sn güncellik geçişi ve oturum temizleme", () => CheckSignalRLiveUpdatesStaleAndDisconnect(webContentRoot)),
    ("GameBridge canlı → stale (veri koruması) → mainMenu (temizleme) geçişleri", () => CheckGameBridgeLiveStaleAndMainMenuTransitions(webContentRoot)),
    ("V1 ve V2 ingestion, store, SignalR, V1↔V2 geçişi, stale, temizleme ve maksimum boyut testleri", () => CheckV2RosterIngestionStoreSignalRAndLimits(webContentRoot)),
    ("V3 prisonerRoster ingestion, store, SignalR, V2↔V3 geçişi, stale, mainMenu temizleme ve 128 KiB boyut testleri", () => CheckV3PrisonerRosterIngestionStoreSignalRAndLimits(webContentRoot)),
    ("Web-4 roster-details sunum API'si, GameData metadata çözümleme, V1/V2/V3 uyumluluğu ve güvenlik kontrolleri", () => RosterPresentationTests.RunAllAsync(webContentRoot)),
    ("Web-4.1 V4 çalışma zamanı kahraman kimliği, öncelik sırası, SignalR ve geriye dönük uyumluluk testleri", () => HeroIdentityPresentationTests.RunAllAsync(webContentRoot)),
    ("V5 çalışma zamanı kahraman kültürü, Özel rol kuralı, statik fallback yokluğu, SignalR ve V1-V4 uyumluluk testleri (A-H)", () => HeroCultureV5PresentationTests.RunAllAsync(webContentRoot)),
    ("Faz 6 canlı ordu analizi, paylaşılan singleton GameData repository, 29 kişilik gerçek kayıt fikstürü, Partial/Stale/Unavailable ve güvenlik testleri", () => LiveArmyAnalysisTests.RunAllAsync(webContentRoot)),
    ("Faz 7 POST /api/advisor/context, statik GameData eşleme/yükseltme ağacı, belirsizlik, tekil snapshot atomikliği ve güvenlik testleri", () => AdvisorContextTests.RunAllAsync(webContentRoot)),
    ("Faz 10 takip: çoklu birlik çözümleme, tam GameData yönlendirme, yerleşim/saldırı fizibilitesi (18 senaryo) ve F10 özet testleri", () => Phase10FollowUpIntegrationTests.RunAllAsync()),
    ("Faz 10 çift model: Gemma 4 26B + Flash-Lite varsayılan bağlantı, /api/advisor/config, /api/advisor/usage, yedek geçişi ve F10 geçmişi", () => DualModelCompanionTests.RunAllAsync(webContentRoot)),
    ("Faz 10 V7 krallık stratejik istihbaratı: hedef/oyuncu çözümleme, null vs 0, belirsizlik, V6 uyumluluk, Gemma & Flash-Lite yönlendirme", () => KingdomIntelligenceV7Tests.RunAllAsync(webContentRoot)),
    ("v0.5.0.0 Birlik yükseltme, esir katılım, canlı savaş istihbaratı ve Türkçe ses kurtarma/onay uçtan uca testleri", () => V050IntelligenceAndSpeechTests.RunAllAsync(webContentRoot)),
    ("v0.5.1.0 Dağıtım API anahtarı uç noktaları (kaydet/test/sil/sıfır sızıntı/Origin koruması)", () => DistributionApiKeyEndpointsTests.RunAllAsync(webContentRoot)),
    ("Sunucu yeniden başlatmada SignalR kopma ve yeniden bağlanma", () => CheckSignalRDisconnectAndReconnect(webContentRoot)),
    ("Yerel olmayan Host ve Origin başlıklarının reddedilmesi", () => CheckLoopbackHostAndOriginGuards(webContentRoot))
};

foreach (var test in tests)
{
    await test.Run();
    Console.WriteLine($"GEÇTİ  {test.Name}");
}

static Task CheckDefaults()
{
    var defaults = new DashboardOptions();
    Require(defaults.StaleAfter == TimeSpan.FromSeconds(10), "Varsayılan güncellik eşiği 10 saniye olmalıdır.");
    Require(SnapshotConstants.SupportedSchemaVersion == 1, "Varsayılan V1 uyumlu şema sürümü 1 olmalıdır.");
    Require(SnapshotConstants.LatestSchemaVersion == 8, "En güncel şema sürümü 8 olmalıdır.");
    Require(SnapshotConstants.MaxPayloadBytes == 16 * 1024, "V1 maksimum gövde boyutu 16 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV2PayloadBytes == 64 * 1024, "V2 maksimum gövde boyutu 64 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV3PayloadBytes == 128 * 1024, "V3 maksimum gövde boyutu 128 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV4PayloadBytes == 256 * 1024, "V4 maksimum gövde boyutu 256 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV5PayloadBytes == 384 * 1024, "V5 maksimum gövde boyutu 384 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV6PayloadBytes == 512 * 1024, "V6 maksimum gövde boyutu 512 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV7PayloadBytes == 768 * 1024, "V7 maksimum gövde boyutu 768 KiB olmalıdır.");
    Require(SnapshotConstants.MaxV8PayloadBytes == 1024 * 1024, "V8 maksimum gövde boyutu 1 MiB olmalıdır.");
    Require(WebDashboardApp.DefaultHost == "127.0.0.1" && WebDashboardApp.DefaultPort == 5187,
        "Varsayılan yerel adres 127.0.0.1:5187 olmalıdır.");
    return Task.CompletedTask;
}

static async Task CheckHealthAndDashboardAssets(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    await using var server = await RunningDashboard.StartAsync(contentRoot, clock);
    using var http = server.CreateHttpClient();

    var health = await http.GetAsync("/api/health");
    Require(health.StatusCode == HttpStatusCode.OK, "Sağlık uç noktası 200 döndürmedi.");
    using var healthDoc = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
    Require(healthDoc.RootElement.GetProperty("status").GetString() == "ok", "Health status ok değil.");
    Require(healthDoc.RootElement.GetProperty("version").GetString() == "0.5.1.0", "Web sürümü 0.5.1.0 değil.");
    Require(healthDoc.RootElement.GetProperty("supportedSchemaVersion").GetInt32() == 1, "Şema sürümü yanlış.");
    Require(healthDoc.RootElement.GetProperty("latestSchemaVersion").GetInt32() == 8, "Latest şema sürümü 8 değil.");
    Require(healthDoc.RootElement.GetProperty("maxV1PayloadBytes").GetInt32() == 16 * 1024, "maxV1PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV2PayloadBytes").GetInt32() == 64 * 1024, "maxV2PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV3PayloadBytes").GetInt32() == 128 * 1024, "maxV3PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV4PayloadBytes").GetInt32() == 256 * 1024, "maxV4PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV5PayloadBytes").GetInt32() == 384 * 1024, "maxV5PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV6PayloadBytes").GetInt32() == 512 * 1024, "maxV6PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV7PayloadBytes").GetInt32() == 768 * 1024, "maxV7PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("maxV8PayloadBytes").GetInt32() == 1024 * 1024, "maxV8PayloadBytes yanlış.");
    Require(healthDoc.RootElement.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting,
        "Başlangıç bağlantı durumu waiting olmalıdır.");

    var html = await http.GetStringAsync("/");
    Require(html.Contains("Oyun bağlantısı bekleniyor.", StringComparison.Ordinal), "Türkçe başlangıç durumu HTML içinde yok.");
    Require(html.Contains("BAĞLANTI BEKLENİYOR", StringComparison.Ordinal), "Başlangıç rozeti BAĞLANTI BEKLENİYOR değil.");
    Require(!html.Contains("VERİ YOK", StringComparison.Ordinal), "Eski VERİ YOK metni HTML içinde kalmamalı.");
    Require(!html.Contains("CANLI OYUN", StringComparison.Ordinal), "Başlangıç HTML'i sahte CANLI OYUN rozeti içermemeli.");
    Require(html.Contains("/lib/signalr/signalr.min.js", StringComparison.Ordinal), "Yerel SignalR istemcisi referansı yok.");
    Require(!html.Contains("https://", StringComparison.OrdinalIgnoreCase) &&
            !html.Contains("cdn.", StringComparison.OrdinalIgnoreCase), "HTML içinde harici CDN referansı bulundu.");

    var css = await http.GetStringAsync("/styles.css");
    Require(!css.Contains("https://", StringComparison.OrdinalIgnoreCase), "CSS içinde harici URL bulundu.");
    Require(css.Contains("prefers-reduced-motion: reduce", StringComparison.Ordinal), "CSS erişilebilirlik için prefers-reduced-motion içermelidir.");

    var js = await http.GetStringAsync("/app.js");
    Require(js.Contains("/hubs/game", StringComparison.Ordinal), "app.js /hubs/game adresini kullanmıyor.");
    Require(js.Contains("withAutomaticReconnect", StringComparison.Ordinal), "app.js otomatik yeniden bağlanma içermiyor.");
    Require(js.Contains("function resolveDashboardPresentation", StringComparison.Ordinal), "Merkezi resolveDashboardPresentation fonksiyonu bulunamadı.");
    Require(!js.Contains("innerHTML", StringComparison.Ordinal), "app.js güvensiz innerHTML kullanmamalı.");
    Require(js.Contains("CANLI OYUN", StringComparison.Ordinal) &&
            js.Contains("BAĞLANTI BEKLENİYOR", StringComparison.Ordinal) &&
            js.Contains("VERİ AKIŞI KESİLDİ", StringComparison.Ordinal) &&
            js.Contains("Oyun bağlantısı kesildi. Son veriler gösteriliyor.", StringComparison.Ordinal) &&
            js.Contains("BAĞLANTI KESİLDİ", StringComparison.Ordinal) &&
            js.Contains("DEMO VERİSİ", StringComparison.Ordinal) &&
            js.Contains("PANEL BAĞLANTISI KESİLDİ", StringComparison.Ordinal) &&
            js.Contains("Son bilinen değer · güncel değil", StringComparison.Ordinal) &&
            js.Contains("Geçerli oyun verisi bekleniyor.", StringComparison.Ordinal),
        "app.js beklenen Web-2 durum metinlerinden birini içermiyor.");
    Require(!js.Contains("https://", StringComparison.OrdinalIgnoreCase), "JS içinde harici URL bulundu.");

    var signalrResponse = await http.GetAsync("/lib/signalr/signalr.min.js");
    Require(signalrResponse.StatusCode == HttpStatusCode.OK, "Yerel signalr.min.js sunulamadı.");
    var signalrBody = await signalrResponse.Content.ReadAsStringAsync();
    Require(signalrBody.Length > 10_000 && signalrBody.Contains("HubConnectionBuilder", StringComparison.Ordinal),
        "Yerel signalr.min.js geçerli bir SignalR istemcisi değil.");

    var latest = await http.GetAsync("/api/snapshot/latest");
    Require(latest.StatusCode == HttpStatusCode.OK, "latest uç noktası 200 döndürmedi.");
    using var latestDoc = JsonDocument.Parse(await latest.Content.ReadAsStringAsync());
    Require(latestDoc.RootElement.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting, "İlk durum waiting değil.");
    Require(!latestDoc.RootElement.GetProperty("hasSnapshot").GetBoolean(), "Başlangıçta sahte snapshot olmamalı.");
    Require(latestDoc.RootElement.GetProperty("snapshot").ValueKind == JsonValueKind.Null, "Başlangıç snapshot null olmalı.");
}

static async Task CheckValidSnapshotsAndNullZeroSemantics(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    await using var server = await RunningDashboard.StartAsync(contentRoot, clock);
    using var http = server.CreateHttpClient();

    var zeroPayload = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "demo-zero-1",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "demo",
        gameState = "campaign",
        playerName = "Ayla",
        clanName = (string?)null,
        culture = (string?)null,
        gold = 0,
        troopCount = 0
    });

    var postZero = await PostJsonAsync(http, "/api/snapshots", zeroPayload);
    Require(postZero.StatusCode == HttpStatusCode.OK, $"Geçerli sıfır snapshot reddedildi: {(int)postZero.StatusCode}");

    using var doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest"));
    var root = doc.RootElement;
    Require(root.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Connected, "Durum connected olmadı.");
    Require(root.GetProperty("statusLabel").GetString() == "Bağlı.", "Durum etiketi yanlış.");
    Require(root.GetProperty("hasSnapshot").GetBoolean(), "hasSnapshot true olmalı.");
    Require(!root.GetProperty("isStale").GetBoolean(), "Yeni veri stale olmamalı.");

    var snap = root.GetProperty("snapshot");
    Require(snap.GetProperty("source").GetString() == "demo", "Kaynak demo olarak korunmalı.");
    Require(snap.GetProperty("playerName").GetString() == "Ayla", "Karakter adı korunmadı.");
    Require(snap.GetProperty("clanName").ValueKind == JsonValueKind.Null, "Null klan uydurulmamalı.");
    Require(snap.GetProperty("culture").ValueKind == JsonValueKind.Null, "Null kültür uydurulmamalı.");
    Require(snap.GetProperty("gold").ValueKind == JsonValueKind.Number && snap.GetProperty("gold").GetInt32() == 0,
        "Gerçek 0 altın korunmadı.");
    Require(snap.GetProperty("troopCount").ValueKind == JsonValueKind.Number && snap.GetProperty("troopCount").GetInt32() == 0,
        "Gerçek 0 birlik korunmadı.");

    foreach (var highGold in new[] { 999_999_999, 1_000_000_000, 1_500_000_000, int.MaxValue })
    {
        var highPayload = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            sessionId = "demo-high-gold",
            capturedAtUtc = clock.GetUtcNow().ToString("O"),
            source = "gameBridge",
            gameState = "campaign",
            playerName = "Geralt",
            clanName = "of Rivia",
            culture = (string?)null,
            gold = highGold,
            troopCount = 29
        });
        var postHigh = await PostJsonAsync(http, "/api/snapshots", highPayload);
        Require(postHigh.StatusCode == HttpStatusCode.OK, $"Yüksek altın ({highGold}) reddedildi: {(int)postHigh.StatusCode}");
        using var highDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest"));
        Require(highDoc.RootElement.GetProperty("snapshot").GetProperty("gold").GetInt32() == highGold,
            $"Web API {highGold} altın değerini koruyamadı.");
    }
}

static async Task CheckInvalidSnapshotsNeverOverwrite(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    await using var server = await RunningDashboard.StartAsync(contentRoot, clock);
    using var http = server.CreateHttpClient();

    var valid = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "demo-valid-1",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "demo",
        gameState = "campaign",
        playerName = "Börü",
        clanName = "Kurt",
        culture = "Sturgia",
        gold = 5400,
        troopCount = 63
    });

    var ok = await PostJsonAsync(http, "/api/snapshots", valid);
    Require(ok.StatusCode == HttpStatusCode.OK, "Temel geçerli snapshot kabul edilmedi.");

    var nowIso = clock.GetUtcNow().ToString("O");
    var invalidCases = new (string Label, string Body, HttpStatusCode Expected)[]
    {
        ("Bozuk JSON", "{bozuk", HttpStatusCode.BadRequest),
        ("Dizi kökü", "[]", HttpStatusCode.BadRequest),
        ("Boş gövde", "", HttpStatusCode.BadRequest),
        ("Desteklenmeyen şema sürümü", $$"""{"schemaVersion":2,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("Negatif altın", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","gold":-1}""", HttpStatusCode.BadRequest),
        ("Negatif birlik", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","troopCount":-5}""", HttpStatusCode.BadRequest),
        ("Ondalıklı altın", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","gold":12.5}""", HttpStatusCode.BadRequest),
        ("Metin birlik", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","troopCount":"10"}""", HttpStatusCode.BadRequest),
        ("Bilinmeyen source", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"live","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("Bilinmeyen gameState", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"unknown"}""", HttpStatusCode.BadRequest),
        ("Bilinmeyen alan", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","extraField":1}""", HttpStatusCode.BadRequest),
        ("Yinelenen alan", $$"""{"schemaVersion":1,"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("Boşluklu karakter adı", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","playerName":"   "}""", HttpStatusCode.BadRequest),
        ("Kontrol karakterli klan", "{\"schemaVersion\":1,\"sessionId\":\"s1\",\"capturedAtUtc\":\"" + nowIso + "\",\"source\":\"demo\",\"gameState\":\"campaign\",\"clanName\":\"Klan\\nSatir\"}", HttpStatusCode.BadRequest),
        ("Zaman dilimsiz tarih", """{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"2026-12-14T12:00:00","source":"demo","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("Gelecek zaman damgası", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{clock.GetUtcNow().AddMinutes(10):O}}","source":"demo","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("24 saatten eski zaman", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{clock.GetUtcNow().AddHours(-30):O}}","source":"demo","gameState":"campaign"}""", HttpStatusCode.BadRequest),
        ("16 KiB aşan gövde", $$"""{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"{{nowIso}}","source":"demo","gameState":"campaign","playerName":"{{new string('X', 17000)}}"}""", HttpStatusCode.RequestEntityTooLarge)
    };

    foreach (var testCase in invalidCases)
    {
        var response = await PostJsonAsync(http, "/api/snapshots", testCase.Body);
        Require(response.StatusCode == testCase.Expected,
            $"'{testCase.Label}' için beklenen HTTP {(int)testCase.Expected}, alınan {(int)response.StatusCode}.");
    }

    using var latestDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest"));
    var snap = latestDoc.RootElement.GetProperty("snapshot");
    Require(snap.GetProperty("playerName").GetString() == "Börü" &&
            snap.GetProperty("gold").GetInt32() == 5400 &&
            snap.GetProperty("troopCount").GetInt32() == 63,
        "Geçersiz snapshot son geçerli verinin üzerine yazdı.");
}

static async Task CheckSignalRLiveUpdatesStaleAndDisconnect(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    var options = new DashboardOptions
    {
        StaleAfter = TimeSpan.FromSeconds(10),
        MonitorPollInterval = TimeSpan.FromSeconds(1)
    };

    await using var server = await RunningDashboard.StartAsync(contentRoot, clock, options);
    using var http = server.CreateHttpClient();
    await using var hubClient = await SignalRTestClient.ConnectAsync(server.BaseUri);

    var synced = await hubClient.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));
    Require(synced.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting,
        "SignalR ilk eşitleme waiting olmadı.");

    var snapshot1 = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "demo-live-1",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "demo",
        gameState = "campaign",
        playerName = "Ayla",
        clanName = "Bozkır",
        culture = "Khuzaits",
        gold = 1450,
        troopCount = 24
    });

    var resp1 = await PostJsonAsync(http, "/api/snapshots", snapshot1);
    Require(resp1.StatusCode == HttpStatusCode.OK, "Snapshot 1 kabul edilmedi.");

    var updated = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(updated.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Connected, "SignalR güncellemesi connected değil.");
    Require(updated.GetProperty("snapshot").GetProperty("gold").GetInt32() == 1450, "SignalR altın değerini iletmedi.");

    var connectedChanged = await hubClient.WaitForInvocationAsync(GameHub.ConnectionStateChangedEvent, TimeSpan.FromSeconds(5));
    Require(connectedChanged.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Connected,
        "ConnectionStateChanged connected yayınlanmadı.");

    // Advance clock past 10 seconds to trigger automatic stale transition via background monitor.
    clock.Advance(TimeSpan.FromSeconds(11));

    var staleEvent = await hubClient.WaitForInvocationAsync(GameHub.StaleStateChangedEvent, TimeSpan.FromSeconds(5));
    Require(staleEvent.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Stale, "StaleStateChanged stale değil.");
    Require(staleEvent.GetProperty("statusLabel").GetString() == "Veri güncel değil.", "Stale etiketi yanlış.");
    Require(staleEvent.GetProperty("isStale").GetBoolean(), "isStale true değil.");

    // Send disconnected state -> clears active campaign snapshot.
    var disconnectPayload = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "demo-live-1",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "demo",
        gameState = "disconnected",
        playerName = (string?)null,
        clanName = (string?)null,
        culture = (string?)null,
        gold = (int?)null,
        troopCount = (int?)null
    });

    var respDisc = await PostJsonAsync(http, "/api/snapshots", disconnectPayload);
    Require(respDisc.StatusCode == HttpStatusCode.OK, "Disconnected snapshot kabul edilmedi.");

    var clearedEvent = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(clearedEvent.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Disconnected,
        "Disconnected durumu yayınlanmadı.");
    Require(!clearedEvent.GetProperty("hasSnapshot").GetBoolean() &&
            clearedEvent.GetProperty("snapshot").ValueKind == JsonValueKind.Null,
        "Geçerli oturum yokken oyun durumu temizlenmedi.");
}

static async Task CheckGameBridgeLiveStaleAndMainMenuTransitions(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
    var options = new DashboardOptions
    {
        StaleAfter = TimeSpan.FromSeconds(10),
        MonitorPollInterval = TimeSpan.FromSeconds(1)
    };

    await using var server = await RunningDashboard.StartAsync(contentRoot, clock, options);
    using var http = server.CreateHttpClient();
    await using var hubClient = await SignalRTestClient.ConnectAsync(server.BaseUri);

    await hubClient.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));

    // 1. Live GameBridge campaign snapshot
    var livePayload = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "gb-session-42",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "gameBridge",
        gameState = "campaign",
        playerName = "Geralt",
        clanName = "of Rivia",
        culture = (string?)null,
        gold = 1_500_000_000,
        troopCount = 29
    });

    var postLive = await PostJsonAsync(http, "/api/snapshots", livePayload);
    Require(postLive.StatusCode == HttpStatusCode.OK, "Canlı GameBridge snapshot kabul edilmedi.");

    var liveEvent = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(liveEvent.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Connected, "GameBridge durumu connected olmadı.");
    Require(!liveEvent.GetProperty("isStale").GetBoolean(), "Canlı GameBridge verisi stale olmamalı.");
    Require(liveEvent.GetProperty("snapshot").GetProperty("source").GetString() == "gameBridge", "Kaynak gameBridge korunmadı.");
    Require(liveEvent.GetProperty("snapshot").GetProperty("gold").GetInt32() == 1_500_000_000, "Yüksek altın değeri korunmadı.");

    // 2. Sudden process stop -> after 10s backend enters stale while preserving last GameBridge snapshot
    clock.Advance(TimeSpan.FromSeconds(11));

    var staleEvent = await hubClient.WaitForInvocationAsync(GameHub.StaleStateChangedEvent, TimeSpan.FromSeconds(5));
    Require(staleEvent.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Stale, "GameBridge 10 sn sonra stale olmadı.");
    Require(staleEvent.GetProperty("isStale").GetBoolean(), "Stale durumunda isStale true olmalı.");
    Require(staleEvent.GetProperty("hasSnapshot").GetBoolean(), "Stale durumunda son snapshot silinmemeli.");
    var preserved = staleEvent.GetProperty("snapshot");
    Require(preserved.GetProperty("source").GetString() == "gameBridge" &&
            preserved.GetProperty("playerName").GetString() == "Geralt" &&
            preserved.GetProperty("clanName").GetString() == "of Rivia" &&
            preserved.GetProperty("gold").GetInt32() == 1_500_000_000 &&
            preserved.GetProperty("troopCount").GetInt32() == 29,
        "Stale geçişinde son bilinen GameBridge verileri korunmadı.");

    using var staleLatestDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest"));
    Require(staleLatestDoc.RootElement.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Stale &&
            staleLatestDoc.RootElement.GetProperty("hasSnapshot").GetBoolean(),
        "/api/snapshot/latest stale durumunda son snapshot'ı korumalı.");

    // 3. Return to mainMenu -> clears snapshot and transitions to waiting
    var mainMenuPayload = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "gb-session-42",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "gameBridge",
        gameState = "mainMenu",
        playerName = (string?)null,
        clanName = (string?)null,
        culture = (string?)null,
        gold = (int?)null,
        troopCount = (int?)null
    });

    var postMainMenu = await PostJsonAsync(http, "/api/snapshots", mainMenuPayload);
    Require(postMainMenu.StatusCode == HttpStatusCode.OK, "mainMenu snapshot kabul edilmedi.");

    var waitingEvent = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(waitingEvent.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting, "mainMenu sonrası waiting durumuna geçilmedi.");
    Require(!waitingEvent.GetProperty("isStale").GetBoolean(), "mainMenu sonrası isStale false olmalı.");
    Require(!waitingEvent.GetProperty("hasSnapshot").GetBoolean() &&
            waitingEvent.GetProperty("snapshot").ValueKind == JsonValueKind.Null,
        "mainMenu sonrası eski kampanya snapshot'ı temizlenmedi.");
}

static async Task CheckV2RosterIngestionStoreSignalRAndLimits(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
    var options = new DashboardOptions
    {
        StaleAfter = TimeSpan.FromSeconds(10),
        MonitorPollInterval = TimeSpan.FromSeconds(1)
    };

    await using var server = await RunningDashboard.StartAsync(contentRoot, clock, options);
    using var http = server.CreateHttpClient();
    await using var hubClient = await SignalRTestClient.ConnectAsync(server.BaseUri);

    await hubClient.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));

    // 1. V1 POST accepted and retrievable WITHOUT emitting "roster"
    var v1 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV1,
        SessionId = "gb-v1-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = null,
        Gold = 12000,
        TroopCount = 29
    };
    var postV1 = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v1));
    Require(postV1.StatusCode == HttpStatusCode.OK, "V1 POST kabul edilmedi.");

    var sigV1 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(!sigV1.GetProperty("snapshot").TryGetProperty("roster", out _), "SignalR V1 yayını 'roster' alanı içermemeli.");

    using (var latestV1Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snapV1 = latestV1Doc.RootElement.GetProperty("snapshot");
        Require(snapV1.GetProperty("schemaVersion").GetInt32() == 1, "V1 schemaVersion korunmadı.");
        Require(!snapV1.TryGetProperty("roster", out _), "/api/snapshot/latest V1 yanıtı 'roster' alanı içermemeli.");
    }

    // 2. V1 -> V2 replacement: V2 Complete POST accepted, survives store, retrieval, SignalR SnapshotUpdated, and fresh StateSynced
    var v2 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV2,
        SessionId = "gb-v2-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = "empire",
        Gold = 250_000,
        TroopCount = 29,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 3 },
                new PartyRosterEntry { TroopStringId = "battanian_fian_champion", Count = 10, WoundedCount = 1 }
            },
            CapturedTotalCount = 29,
            CapturedWoundedCount = 4,
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    var postV2 = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2));
    Require(postV2.StatusCode == HttpStatusCode.OK, $"V2 POST kabul edilmedi: {(int)postV2.StatusCode}");

    var sigV2 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    var sigV2Snap = sigV2.GetProperty("snapshot");
    Require(sigV2Snap.GetProperty("schemaVersion").GetInt32() == 2, "SignalR V2 schemaVersion=2 değil.");
    var sigV2Roster = sigV2Snap.GetProperty("roster");
    Require(sigV2Roster.GetProperty("captureStatus").GetString() == "Complete" &&
            sigV2Roster.GetProperty("entries").GetArrayLength() == 3 &&
            sigV2Roster.GetProperty("capturedTotalCount").GetInt32() == 29 &&
            sigV2Roster.GetProperty("capturedWoundedCount").GetInt32() == 4,
        "SignalR V2 roster verisi bozuldu.");

    // Fresh SignalR subscriber receives StateSynced with intact V2 roster
    await using (var lateSubscriber = await SignalRTestClient.ConnectAsync(server.BaseUri))
    {
        var syncedV2 = await lateSubscriber.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));
        Require(syncedV2.GetProperty("snapshot").GetProperty("roster").GetProperty("entries").GetArrayLength() == 3,
            "Yeni SignalR istemcisi StateSynced içinde V2 roster almadı.");
    }

    // 3. Invalid V2 payloads rejected & must NOT overwrite last valid V2 snapshot
    var nowIso = clock.GetUtcNow().ToString("O");
    var invalidV2Payloads = new (string Name, string Body)[]
    {
        ("Duplicate TroopStringId", $$$"""{"schemaVersion":2,"sessionId":"gb-v2-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":10,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"imperial_recruit","count":5,"woundedCount":0},{"troopStringId":"imperial_recruit","count":5,"woundedCount":0}],"capturedTotalCount":10,"capturedWoundedCount":0,"diagnosticCodes":[]}}"""),
        ("Complete total mismatch", $$$"""{"schemaVersion":2,"sessionId":"gb-v2-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":12,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"imperial_recruit","count":10,"woundedCount":0}],"capturedTotalCount":10,"capturedWoundedCount":0,"diagnosticCodes":[]}}"""),
        ("Partial missing diagnostics", $$$"""{"schemaVersion":2,"sessionId":"gb-v2-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":12,"roster":{"captureStatus":"Partial","entries":[{"troopStringId":"imperial_recruit","count":10,"woundedCount":0}],"capturedTotalCount":10,"capturedWoundedCount":0,"diagnosticCodes":[]}}"""),
        ("Unsupported schemaVersion 5", $$$"""{"schemaVersion":5,"sessionId":"gb-v2-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""")
    };

    foreach (var (name, body) in invalidV2Payloads)
    {
        var resp = await PostJsonAsync(http, "/api/snapshots", body);
        Require(resp.StatusCode == HttpStatusCode.BadRequest, $"Geçersiz V2 '{name}' için 400 bekleniyordu, alınan: {(int)resp.StatusCode}");
    }

    // Confirm last valid V2 snapshot is untouched
    using (var latestV2Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snap = latestV2Doc.RootElement.GetProperty("snapshot");
        Require(snap.GetProperty("schemaVersion").GetInt32() == 2 &&
                snap.GetProperty("roster").GetProperty("entries").GetArrayLength() == 3 &&
                snap.GetProperty("gold").GetInt32() == 250_000,
            "Geçersiz V2 son geçerli V2 snapshot'ı bozdu.");
    }

    // 4. Stale detection preserves V2 roster
    clock.Advance(TimeSpan.FromSeconds(11));
    var staleV2 = await hubClient.WaitForInvocationAsync(GameHub.StaleStateChangedEvent, TimeSpan.FromSeconds(5));
    Require(staleV2.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Stale &&
            staleV2.GetProperty("isStale").GetBoolean() &&
            staleV2.GetProperty("snapshot").GetProperty("roster").GetProperty("entries").GetArrayLength() == 3,
        "V2 stale geçişinde roster verisi korunmadı.");

    // 5. Maximum valid V2 roster payload (256 entries x 128-char IDs + 16 x 64-char diagnostics) accepted
    var maxEntries = Enumerable.Range(0, SnapshotConstants.MaxRosterEntries)
        .Select(i => new PartyRosterEntry
        {
            TroopStringId = $"t_{i:D3}_" + new string('x', SnapshotConstants.MaxTroopStringIdLength - 6),
            Count = 2,
            WoundedCount = 1
        })
        .ToArray();
    var maxDiags = Enumerable.Range(0, SnapshotConstants.MaxRosterDiagnosticCodes)
        .Select(i => $"D_{i:D2}_" + new string('Z', SnapshotConstants.MaxDiagnosticCodeLength - 5))
        .ToArray();
    var maxV2 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV2,
        SessionId = "gb-v2-max",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 999,
        TroopCount = maxEntries.Length * 2,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = maxEntries,
            CapturedTotalCount = maxEntries.Length * 2,
            CapturedWoundedCount = maxEntries.Length,
            DiagnosticCodes = maxDiags
        }
    };
    var maxV2Json = CampaignSnapshotSerializer.Serialize(maxV2);
    var postMaxV2 = await PostJsonAsync(http, "/api/snapshots", maxV2Json);
    Require(postMaxV2.StatusCode == HttpStatusCode.OK, $"Maksimum geçerli V2 gövdesi ({Encoding.UTF8.GetByteCount(maxV2Json)} B) reddedildi: {(int)postMaxV2.StatusCode}");
    var sigMaxV2 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(sigMaxV2.GetProperty("snapshot").GetProperty("roster").GetProperty("entries").GetArrayLength() == SnapshotConstants.MaxRosterEntries,
        "Maksimum V2 roster SignalR üzerinden tam iletilmedi.");

    // 6. Oversized V2 payload (> 64 KiB) rejected with 413 Payload Too Large
    var oversizedV2 = $$$"""{"schemaVersion":2,"sessionId":"gb-v2-big","capturedAtUtc":"{{{clock.GetUtcNow():O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('Y', SnapshotConstants.MaxV2PayloadBytes + 1024)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
    var respTooLarge = await PostJsonAsync(http, "/api/snapshots", oversizedV2);
    Require(respTooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge,
        $"64 KiB aşan V2 isteği için 413 bekleniyordu, alınan: {(int)respTooLarge.StatusCode}");

    // 7. V2 -> V1 replacement clears roster and omits "roster" property again
    v1.CapturedAtUtc = clock.GetUtcNow();
    v1.Gold = 7777;
    var postV1Again = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v1));
    Require(postV1Again.StatusCode == HttpStatusCode.OK, "V2 -> V1 geçişi başarısız.");
    await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    using (var backToV1Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snap = backToV1Doc.RootElement.GetProperty("snapshot");
        Require(snap.GetProperty("schemaVersion").GetInt32() == 1 &&
                snap.GetProperty("gold").GetInt32() == 7777 &&
                !snap.TryGetProperty("roster", out _),
            "V2 -> V1 geçişinde eski roster temizlenmedi veya 'roster' alanı sızdı.");
    }

    // 8. V2 mainMenu clearing & explicit V2 disconnected behavior
    v2.CapturedAtUtc = clock.GetUtcNow();
    await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2));
    await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));

    var v2MainMenu = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV2,
        SessionId = "gb-v2-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateMainMenu,
        TroopCount = null,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Unavailable,
            Entries = Array.Empty<PartyRosterEntry>(),
            CapturedTotalCount = 0,
            CapturedWoundedCount = 0,
            DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
        }
    };
    var respMenu = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2MainMenu));
    Require(respMenu.StatusCode == HttpStatusCode.OK, "V2 mainMenu kabul edilmedi.");
    var menuEv = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(menuEv.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting &&
            !menuEv.GetProperty("hasSnapshot").GetBoolean(),
        "V2 mainMenu aktif oturumu waiting durumuna temizlemedi.");

    var v2Disconnected = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV2,
        SessionId = "gb-v2-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateDisconnected,
        TroopCount = null,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Unavailable,
            Entries = Array.Empty<PartyRosterEntry>(),
            CapturedTotalCount = 0,
            CapturedWoundedCount = 0,
            DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
        }
    };
    var respDisc = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2Disconnected));
    Require(respDisc.StatusCode == HttpStatusCode.OK, "V2 disconnected kabul edilmedi.");
    var discEv = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(discEv.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Disconnected &&
            !discEv.GetProperty("hasSnapshot").GetBoolean(),
        "V2 disconnected durumu yayınlanmadı.");
}

static async Task CheckV3PrisonerRosterIngestionStoreSignalRAndLimits(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 16, 0, 0, TimeSpan.Zero));
    var options = new DashboardOptions
    {
        StaleAfter = TimeSpan.FromSeconds(10),
        MonitorPollInterval = TimeSpan.FromSeconds(1)
    };

    await using var server = await RunningDashboard.StartAsync(contentRoot, clock, options);
    using var http = server.CreateHttpClient();
    await using var hubClient = await SignalRTestClient.ConnectAsync(server.BaseUri);

    await hubClient.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));

    // 1. Start with V2 snapshot (must omit prisonerRoster)
    var v2 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV2,
        SessionId = "gb-v2-start",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 100_000,
        TroopCount = 29,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 28, WoundedCount = 4 }
            },
            CapturedTotalCount = 29,
            CapturedWoundedCount = 4,
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    var postV2 = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2));
    Require(postV2.StatusCode == HttpStatusCode.OK, "Initial V2 POST failed.");
    var sigV2 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(!sigV2.GetProperty("snapshot").TryGetProperty("prisonerRoster", out _), "V2 SignalR payload must omit prisonerRoster.");

    // 2. V2 -> V3 replacement: V3 with separate regular roster + prisoner roster (overlapping TroopStringId kept independent!)
    var v3 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV3,
        SessionId = "gb-v3-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = "empire",
        Gold = 1_500_000_000,
        TroopCount = 29,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 28, WoundedCount = 4 }
            },
            CapturedTotalCount = 29,
            CapturedWoundedCount = 4,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "imperial_legionary", Count = 6 },
                new PrisonerRosterEntry { TroopStringId = "looter", Count = 14 }
            },
            CapturedTotalCount = 20,
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    var postV3 = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v3));
    Require(postV3.StatusCode == HttpStatusCode.OK, $"V3 POST failed: {(int)postV3.StatusCode}");

    // Verify SignalR SnapshotUpdated carries both rosters independently without merging
    var sigV3 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    var sigV3Snap = sigV3.GetProperty("snapshot");
    Require(sigV3Snap.GetProperty("schemaVersion").GetInt32() == 3 &&
            sigV3Snap.GetProperty("troopCount").GetInt32() == 29,
        "SignalR V3 schemaVersion or regular TroopCount corrupted.");
    Require(sigV3Snap.GetProperty("roster").GetProperty("capturedTotalCount").GetInt32() == 29 &&
            sigV3Snap.GetProperty("roster").GetProperty("entries").GetArrayLength() == 2,
        "SignalR V3 regular roster was altered or merged with prisoners.");
    var sigV3Pris = sigV3Snap.GetProperty("prisonerRoster");
    Require(sigV3Pris.GetProperty("captureStatus").GetString() == "Complete" &&
            sigV3Pris.GetProperty("capturedTotalCount").GetInt32() == 20 &&
            sigV3Pris.GetProperty("entries").GetArrayLength() == 2,
        "SignalR V3 prisonerRoster not preserved.");

    // Verify /api/snapshot/latest and late-subscriber StateSynced preserve PrisonerRoster
    using (var latestV3Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snap = latestV3Doc.RootElement.GetProperty("snapshot");
        Require(snap.GetProperty("troopCount").GetInt32() == 29 &&
                snap.GetProperty("roster").GetProperty("capturedTotalCount").GetInt32() == 29 &&
                snap.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").GetInt32() == 20,
            "/api/snapshot/latest did not preserve independent V3 regular and prisoner totals.");
    }

    await using (var lateSubscriber = await SignalRTestClient.ConnectAsync(server.BaseUri))
    {
        var syncedV3 = await lateSubscriber.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));
        Require(syncedV3.GetProperty("snapshot").GetProperty("prisonerRoster").GetProperty("capturedTotalCount").GetInt32() == 20,
            "Late SignalR subscriber StateSynced did not receive V3 prisonerRoster.");
    }

    // 3. Invalid V3 payloads rejected and must NOT overwrite last valid V3 snapshot
    var nowIso = clock.GetUtcNow().ToString("O");
    var invalidV3Cases = new (string Label, string Body)[]
    {
        ("Missing prisonerRoster", $$$"""{"schemaVersion":3,"sessionId":"gb-v3-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}"""),
        ("Duplicate prisoner StringId", $$$"""{"schemaVersion":3,"sessionId":"gb-v3-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"looter","count":2},{"troopStringId":"looter","count":3}],"capturedTotalCount":5,"diagnosticCodes":[]}}"""),
        ("Partial prisoner missing diagnostics", $$$"""{"schemaVersion":3,"sessionId":"gb-v3-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Partial","entries":[{"troopStringId":"looter","count":2}],"capturedTotalCount":2,"diagnosticCodes":[]}}"""),
        ("Unknown field in prisoner entry", $$$"""{"schemaVersion":3,"sessionId":"gb-v3-live","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"looter","count":2,"woundedCount":0}],"capturedTotalCount":2,"diagnosticCodes":[]}}"""),
        ("V2 carrying prisonerRoster", $$$"""{"schemaVersion":2,"sessionId":"gb-v2-bad","capturedAtUtc":"{{{nowIso}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""")
    };

    foreach (var (label, body) in invalidV3Cases)
    {
        var resp = await PostJsonAsync(http, "/api/snapshots", body);
        Require(resp.StatusCode == HttpStatusCode.BadRequest, $"Invalid V3 case '{label}' expected 400, got {(int)resp.StatusCode}.");
    }

    using (var afterInvalidDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snap = afterInvalidDoc.RootElement.GetProperty("snapshot");
        Require(snap.GetProperty("schemaVersion").GetInt32() == 3 &&
                snap.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").GetInt32() == 20,
            "Invalid V3 payload overwrote last valid V3 snapshot.");
    }

    // 4. Stale V3 preserves both regular roster and prisoner roster
    clock.Advance(TimeSpan.FromSeconds(11));
    var staleV3 = await hubClient.WaitForInvocationAsync(GameHub.StaleStateChangedEvent, TimeSpan.FromSeconds(5));
    Require(staleV3.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Stale &&
            staleV3.GetProperty("isStale").GetBoolean() &&
            staleV3.GetProperty("snapshot").GetProperty("roster").GetProperty("capturedTotalCount").GetInt32() == 29 &&
            staleV3.GetProperty("snapshot").GetProperty("prisonerRoster").GetProperty("capturedTotalCount").GetInt32() == 20,
        "Stale V3 transition failed to preserve regular and prisoner rosters.");

    // 5. Maximum valid V3 dual-roster payload (256+256 x 128-char IDs + 16+16 x 64-char diagnostics, ~90 KiB) accepted
    var maxRegEntries = Enumerable.Range(0, SnapshotConstants.MaxRosterEntries)
        .Select(i => new PartyRosterEntry
        {
            TroopStringId = $"r_{i:D3}_" + new string('x', SnapshotConstants.MaxTroopStringIdLength - 6),
            Count = 2,
            WoundedCount = 1
        }).ToArray();
    var maxPrisEntries = Enumerable.Range(0, SnapshotConstants.MaxPrisonerRosterEntries)
        .Select(i => new PrisonerRosterEntry
        {
            TroopStringId = $"p_{i:D3}_" + new string('y', SnapshotConstants.MaxTroopStringIdLength - 6),
            Count = 3
        }).ToArray();
    var maxDiags = Enumerable.Range(0, SnapshotConstants.MaxRosterDiagnosticCodes)
        .Select(i => $"D_{i:D2}_" + new string('Z', SnapshotConstants.MaxDiagnosticCodeLength - 5))
        .ToArray();

    var maxV3 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV3,
        SessionId = "gb-v3-max",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 500,
        TroopCount = maxRegEntries.Length * 2,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = maxRegEntries,
            CapturedTotalCount = maxRegEntries.Length * 2,
            CapturedWoundedCount = maxRegEntries.Length,
            DiagnosticCodes = maxDiags
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = maxPrisEntries,
            CapturedTotalCount = maxPrisEntries.Length * 3,
            DiagnosticCodes = maxDiags
        }
    };
    var maxV3Json = CampaignSnapshotSerializer.Serialize(maxV3);
    var postMaxV3 = await PostJsonAsync(http, "/api/snapshots", maxV3Json);
    Require(postMaxV3.StatusCode == HttpStatusCode.OK,
        $"Max valid V3 payload ({Encoding.UTF8.GetByteCount(maxV3Json)} B) rejected: {(int)postMaxV3.StatusCode}");
    var sigMaxV3 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(sigMaxV3.GetProperty("snapshot").GetProperty("prisonerRoster").GetProperty("entries").GetArrayLength() == SnapshotConstants.MaxPrisonerRosterEntries,
        "Max V3 prisonerRoster did not propagate over SignalR.");

    // 6. Oversized V3 payload (> 128 KiB) rejected with 413 Payload Too Large
    var oversizedV3 = $$$"""{"schemaVersion":3,"sessionId":"gb-v3-big","capturedAtUtc":"{{{clock.GetUtcNow():O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('Y', SnapshotConstants.MaxV3PayloadBytes + 1024)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
    var respV3TooLarge = await PostJsonAsync(http, "/api/snapshots", oversizedV3);
    Require(respV3TooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge,
        $"V3 payload > 128 KiB expected 413, got {(int)respV3TooLarge.StatusCode}.");

    // 7. V3 -> V2 replacement clears prisonerRoster and omits "prisonerRoster" from output JSON
    v2.CapturedAtUtc = clock.GetUtcNow();
    v2.Gold = 8888;
    var postBackV2 = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v2));
    Require(postBackV2.StatusCode == HttpStatusCode.OK, "V3 -> V2 replacement failed.");
    await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    using (var backV2Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
    {
        var snap = backV2Doc.RootElement.GetProperty("snapshot");
        Require(snap.GetProperty("schemaVersion").GetInt32() == 2 &&
                snap.GetProperty("gold").GetInt32() == 8888 &&
                snap.TryGetProperty("roster", out _) &&
                !snap.TryGetProperty("prisonerRoster", out _),
            "V3 -> V2 replacement leaked prisonerRoster.");
    }

    // 8. Re-post V3 then clear with V1 mainMenu -> active V3 including prisonerRoster must be cleared completely
    v3.CapturedAtUtc = clock.GetUtcNow();
    await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(v3));
    await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));

    var mainMenuV1 = new CampaignSnapshot
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV1,
        SessionId = "gb-v3-live",
        CapturedAtUtc = clock.GetUtcNow(),
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateMainMenu
    };
    var respMenu = await PostJsonAsync(http, "/api/snapshots", CampaignSnapshotSerializer.Serialize(mainMenuV1));
    Require(respMenu.StatusCode == HttpStatusCode.OK, "V1 mainMenu clear after V3 failed.");
    var menuEv = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(menuEv.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting &&
            !menuEv.GetProperty("hasSnapshot").GetBoolean() &&
            menuEv.GetProperty("snapshot").ValueKind == JsonValueKind.Null,
        "mainMenu did not clear active V3 snapshot and prisonerRoster.");
}

static async Task CheckSignalRDisconnectAndReconnect(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    var server1 = await RunningDashboard.StartAsync(contentRoot, clock);
    var port = server1.BaseUri.Port;

    var client1 = await SignalRTestClient.ConnectAsync(server1.BaseUri);
    await client1.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));

    // Stop server -> client must observe disconnect.
    await server1.DisposeAsync();
    var closed = await client1.WaitForCloseAsync(TimeSpan.FromSeconds(5));
    Require(closed, "Sunucu kapandığında SignalR bağlantısının kesildiği algılanmadı.");
    await client1.DisposeAsync();

    // Restart server on the same loopback port -> reconnect and receive live updates.
    await using var server2 = await RunningDashboard.StartAsync(contentRoot, clock, portOverride: port);
    await using var client2 = await SignalRTestClient.ConnectAsync(server2.BaseUri);
    var resynced = await client2.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));
    Require(resynced.GetProperty("connectionStatus").GetString() == ConnectionStatuses.Waiting,
        "Yeniden bağlanmada ilk durum eşitlenmedi.");

    using var http = server2.CreateHttpClient();
    var payload = JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        sessionId = "demo-reconnect",
        capturedAtUtc = clock.GetUtcNow().ToString("O"),
        source = "demo",
        gameState = "sandbox",
        playerName = "Tarkan",
        clanName = "Altay",
        gold = 777,
        troopCount = 12
    });

    var resp = await PostJsonAsync(http, "/api/snapshots", payload);
    Require(resp.StatusCode == HttpStatusCode.OK, "Yeniden bağlanma sonrası snapshot reddedildi.");
    var updated = await client2.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
    Require(updated.GetProperty("snapshot").GetProperty("gold").GetInt32() == 777,
        "Yeniden bağlanma sonrası canlı güncelleme alınmadı.");
}

static async Task CheckLoopbackHostAndOriginGuards(string contentRoot)
{
    var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    await using var server = await RunningDashboard.StartAsync(contentRoot, clock);
    using var http = server.CreateHttpClient();

    using var badHost = new HttpRequestMessage(HttpMethod.Get, "/api/health");
    badHost.Headers.Host = "evil.example:5187";
    var badHostResp = await http.SendAsync(badHost);
    Require(badHostResp.StatusCode == HttpStatusCode.Forbidden, "Geçersiz Host başlığı reddedilmedi.");

    using var badOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/snapshots")
    {
        Content = new StringContent("{}", Encoding.UTF8, "application/json")
    };
    badOrigin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
    var badOriginResp = await http.SendAsync(badOrigin);
    Require(badOriginResp.StatusCode == HttpStatusCode.Forbidden, "Harici Origin başlığı reddedilmedi.");

    Require(!badOriginResp.Headers.Contains("Access-Control-Allow-Origin"),
        "İzin verici CORS başlığı döndürülmemeli.");
}

static Task<HttpResponseMessage> PostJsonAsync(HttpClient http, string path, string body) =>
    http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "CalradiaAI.Web")) &&
            File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }

    throw new DirectoryNotFoundException("Depo kök dizini bulunamadı.");
}

sealed class RunningDashboard : IAsyncDisposable
{
    private readonly Microsoft.AspNetCore.Builder.WebApplication _app;
    public Uri BaseUri { get; }
    public IServiceProvider Services => _app.Services;

    private RunningDashboard(Microsoft.AspNetCore.Builder.WebApplication app, Uri baseUri)
    {
        _app = app;
        BaseUri = baseUri;
    }

    public static async Task<RunningDashboard> StartAsync(
        string contentRoot,
        TimeProvider timeProvider,
        DashboardOptions? options = null,
        int portOverride = 0,
        IGameDataMetadataProvider? metadataProviderOverride = null,
        IGameDataRepositoryProvider? repositoryProviderOverride = null)
    {
        var app = WebDashboardApp.Create(
            args: ["--logging:loglevel:default=Warning"],
            options: options ?? new DashboardOptions(),
            timeProvider: timeProvider,
            portOverride: portOverride,
            contentRootOverride: contentRoot,
            metadataProviderOverride: metadataProviderOverride,
            repositoryProviderOverride: repositoryProviderOverride);

        await app.StartAsync();
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var baseUri = new Uri(addresses.First());
        return new RunningDashboard(app, baseUri);
    }

    public HttpClient CreateHttpClient() => new() { BaseAddress = BaseUri };

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
{
    private readonly Lock _gate = new();
    private DateTimeOffset _utcNow = startUtc;
    private readonly List<ManualTimer> _timers = [];

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) return _utcNow;
    }

    public void Advance(TimeSpan delta)
    {
        List<ManualTimer> due;
        lock (_gate)
        {
            _utcNow = _utcNow.Add(delta);
            due = _timers.Where(t => !t.Disposed && t.DueAtUtc <= _utcNow).ToList();
        }

        foreach (var timer in due)
        {
            timer.Fire(_utcNow);
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            var timer = new ManualTimer(this, callback, state, _utcNow, dueTime, period);
            _timers.Add(timer);
            return timer;
        }
    }

    private void Remove(ManualTimer timer)
    {
        lock (_gate) _timers.Remove(timer);
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private TimeSpan _period;
        public DateTimeOffset DueAtUtc { get; private set; }
        public bool Disposed { get; private set; }

        public ManualTimer(
            ManualTimeProvider owner,
            TimerCallback callback,
            object? state,
            DateTimeOffset now,
            TimeSpan dueTime,
            TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            _period = period;
            DueAtUtc = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : now.Add(dueTime);
        }

        public void Fire(DateTimeOffset now)
        {
            if (Disposed) return;
            DueAtUtc = _period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero
                ? DateTimeOffset.MaxValue
                : now.Add(_period);
            _callback(_state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (Disposed) return false;
            _period = period;
            DueAtUtc = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : _owner.GetUtcNow().Add(dueTime);
            return true;
        }

        public void Dispose()
        {
            Disposed = true;
            _owner.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

sealed class SignalRTestClient : IAsyncDisposable
{
    private const char RecordSeparator = '\x1e';
    private readonly ClientWebSocket _socket;
    private readonly CancellationTokenSource _cts = new();
    private readonly Queue<(string Target, JsonElement Payload)> _events = new();
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _readerLoop;

    private SignalRTestClient(ClientWebSocket socket)
    {
        _socket = socket;
        _readerLoop = Task.Run(ReadLoopAsync);
    }

    public static async Task<SignalRTestClient> ConnectAsync(Uri baseUri)
    {
        var wsUri = new Uri($"ws://{baseUri.Host}:{baseUri.Port}/hubs/game");
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(wsUri, CancellationToken.None);

        var handshake = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}" + RecordSeparator);
        await socket.SendAsync(handshake, WebSocketMessageType.Text, true, CancellationToken.None);

        var client = new SignalRTestClient(socket);
        await client.WaitForHandshakeAckAsync(TimeSpan.FromSeconds(5));
        return client;
    }

    private readonly TaskCompletionSource _handshakeAck = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task WaitForHandshakeAckAsync(TimeSpan timeout) => _handshakeAck.Task.WaitAsync(timeout);

    public async Task<JsonElement> WaitForInvocationAsync(string target, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        while (true)
        {
            Task waitTask;
            lock (_gate)
            {
                while (_events.Count > 0)
                {
                    var item = _events.Dequeue();
                    if (string.Equals(item.Target, target, StringComparison.Ordinal))
                    {
                        return item.Payload;
                    }
                }
                waitTask = _signal.Task;
            }

            await waitTask.WaitAsync(deadline.Token);
        }
    }

    public async Task<bool> WaitForCloseAsync(TimeSpan timeout)
    {
        try
        {
            await _closed.Task.WaitAsync(timeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[8192];
        var pending = new StringBuilder();
        var handshakeCompleted = false;

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var result = await _socket.ReceiveAsync(buffer, _cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                pending.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                while (true)
                {
                    var current = pending.ToString();
                    var sep = current.IndexOf(RecordSeparator);
                    if (sep < 0) break;

                    var frame = current[..sep];
                    pending.Remove(0, sep + 1);
                    if (string.IsNullOrWhiteSpace(frame)) continue;

                    using var doc = JsonDocument.Parse(frame);
                    if (!handshakeCompleted)
                    {
                        handshakeCompleted = true;
                        _handshakeAck.TrySetResult();
                        continue;
                    }

                    if (doc.RootElement.TryGetProperty("type", out var typeEl) && typeEl.GetInt32() == 1)
                    {
                        var target = doc.RootElement.GetProperty("target").GetString() ?? "";
                        var arg = doc.RootElement.GetProperty("arguments")[0].Clone();
                        lock (_gate)
                        {
                            _events.Enqueue((target, arg));
                            _signal.TrySetResult();
                            _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            _closed.TrySetResult();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_socket.State == WebSocketState.Open)
        {
            try { await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "test done", CancellationToken.None); }
            catch { }
        }
        _socket.Dispose();
        try { await _readerLoop; } catch { }
        _cts.Dispose();
    }
}
