using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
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
    Require(SnapshotConstants.SupportedSchemaVersion == 1, "Desteklenen şema sürümü 1 olmalıdır.");
    Require(SnapshotConstants.MaxPayloadBytes == 16 * 1024, "Maksimum gövde boyutu 16 KiB olmalıdır.");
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
    Require(healthDoc.RootElement.GetProperty("supportedSchemaVersion").GetInt32() == 1, "Şema sürümü yanlış.");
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

    private RunningDashboard(Microsoft.AspNetCore.Builder.WebApplication app, Uri baseUri)
    {
        _app = app;
        BaseUri = baseUri;
    }

    public static async Task<RunningDashboard> StartAsync(
        string contentRoot,
        TimeProvider timeProvider,
        DashboardOptions? options = null,
        int portOverride = 0)
    {
        var app = WebDashboardApp.Create(
            args: ["--logging:loglevel:default=Warning"],
            options: options ?? new DashboardOptions(),
            timeProvider: timeProvider,
            portOverride: portOverride,
            contentRootOverride: contentRoot);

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
