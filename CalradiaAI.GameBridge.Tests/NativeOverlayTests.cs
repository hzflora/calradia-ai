using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;

internal static class NativeOverlayTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests() =>
    [
        ("Phase 8 AdvisorOverlayConfig defaults to F10 (never F8), parses custom hotkeys, and falls back safely", CheckOverlayConfig),
        ("Phase 8 InGameMarkdownFormatter formats Turkish Markdown and neutralizes Gauntlet angle brackets", CheckMarkdownFormatter),
        ("Phase 8 AdvisorOverlayStateMachine enforces Turkish UX, validation, context toggle, busy/cancel, and privacy disclosure", CheckStateMachine),
        ("Phase 8 CompanionAdvisorClient enforces loopback-only endpoint and handles unreachable backend gracefully", CheckClientGuardsAndOfflineFallback),
        ("Phase 8 End-to-End GameBridge CompanionAdvisorClient <-> CalradiaAI.Web /api/advisor/* with fake IAdvisorProvider (zero quota)", CheckEndToEndCompanionAdvisorEndpoints),
        ("Phase 8 Native Gauntlet XML prefab & brush assets parse cleanly with all required ViewModel bindings", CheckGauntletXmlAssets)
    ];

    private static void CheckOverlayConfig()
    {
        var defaults = new AdvisorOverlayConfig();
        Require(defaults.ToggleKeyName == "F10", "Varsayılan kısayol F10 olmalıdır.");
        Require(defaults.ToggleKeyName != "F8", "F8 bas-konuş ile çakışmamalıdır.");
        Require(!defaults.RequireAlt && !defaults.RequireControl && !defaults.RequireShift, "Varsayılan değiştirici tuş olmamalıdır.");
        Require(defaults.FormatShortcutLabel() == "F10", "Kısayol etiketi F10 olmalıdır.");

        var custom = AdvisorOverlayConfig.ParseJson("""{"toggleKey":"F11","requireAlt":true,"requireControl":false,"requireShift":true}""");
        Require(custom.ToggleKeyName == "F11" && custom.RequireAlt && !custom.RequireControl && custom.RequireShift,
            "Özel kısayol JSON doğru okunmadı.");
        Require(custom.FormatShortcutLabel() == "Alt+Shift+F11", "Özel kısayol etiketi yanlış: " + custom.FormatShortcutLabel());

        // Unsupported keys (including F8 push-to-talk or F5 quicksave) must fall back to safe F10.
        var rejectedF8 = AdvisorOverlayConfig.ParseJson("""{"toggleKey":"F8"}""");
        Require(rejectedF8.ToggleKeyName == "F10", "F8 varsayılan F10'a düşmelidir.");

        var malformed = AdvisorOverlayConfig.ParseJson("{bad-json");
        Require(malformed.ToggleKeyName == "F10", "Bozuk JSON güvenli biçimde F10'a dönmelidir.");
    }

    private static void CheckMarkdownFormatter()
    {
        var md = "## Ordu Özeti\n- **Vlandiya**: 20 üye (`vlandian_vanguard`)\n- *Dağ Haydutları*: 7 üye\n| Rol | Sayı |\n|---|---:|\n| Süvari | 17 |\nNot: <script> ve <span style=\"bad\"> korunmalıdır.";
        var formatted = InGameMarkdownFormatter.FormatForOverlay(md);

        Require(formatted.Contains("— Ordu Özeti —", StringComparison.Ordinal), "Başlık biçimlenmedi.");
        Require(formatted.Contains("• Vlandiya: 20 üye (vlandian_vanguard)", StringComparison.Ordinal),
            "Madde ve snake_case ID korunmadı: " + formatted);
        Require(formatted.Contains("• Dağ Haydutları: 7 üye", StringComparison.Ordinal), "İtalik temizlenmedi.");
        Require(formatted.Contains("• Süvari — 17", StringComparison.Ordinal), "Tablo satırı biçimlenmedi.");
        Require(!formatted.Contains('<') && !formatted.Contains('>'),
            "Ham açısal parantezler Gauntlet RichTextWidget için nötrleştirilmelidir: " + formatted);
        Require(formatted.Contains("‹script›", StringComparison.Ordinal), "Açısal parantez dönüşümü beklenenle uyuşmadı.");
    }

    private static void CheckStateMachine()
    {
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig("F10"));
        Require(sm.TitleText.Contains("CALRADIA AI", StringComparison.Ordinal), "Başlık eksik.");
        Require(sm.SubtitleText.Contains("F10", StringComparison.Ordinal) && sm.SubtitleText.Contains("ESC", StringComparison.Ordinal),
            "Alt başlık kısayol bilgisini içermeli.");
        Require(sm.UseCampaignContext && sm.CanSend && !sm.CanCancel, "Başlangıç durumu yanlış.");
        Require(sm.PrivacyDisclosureText.Contains("Ücretsiz Gemini API", StringComparison.Ordinal), "Ücretsiz katman gizlilik bildirimi eksik.");

        // Empty question validation
        sm.QuestionText = "   ";
        Require(!sm.TryBeginAsk(out _, out _, out var emptyErr) && !string.IsNullOrWhiteSpace(emptyErr) && !sm.IsBusy,
            "Boş soru reddedilmelidir.");

        // Toggle context off
        sm.ToggleCampaignContext();
        Require(!sm.UseCampaignContext && sm.ContextStatusText.Contains("kapalı", StringComparison.OrdinalIgnoreCase),
            "Bağlam anahtarı kapanmadı.");

        // Begin ask enters busy state and prevents context toggling while in flight
        sm.QuestionText = "Kuşatma tavsiyesi ver";
        Require(sm.TryBeginAsk(out var q, out var useCtx, out _) && q == "Kuşatma tavsiyesi ver" && !useCtx && sm.IsBusy && sm.CanCancel && !sm.CanSend,
            "Soru gönderimi busy durumuna geçmedi.");
        sm.ToggleCampaignContext();
        Require(!sm.UseCampaignContext, "İşlem sürerken bağlam anahtarı değişmemelidir.");

        // Cancel cleanly exits busy state
        sm.MarkCancelled();
        Require(!sm.IsBusy && sm.CanSend && sm.ProgressStatusText.Contains("iptal", StringComparison.OrdinalIgnoreCase),
            "İptal durumu temizlenmedi.");

        // Apply successful result formats Markdown and clears input box
        sm.ToggleCampaignContext();
        sm.QuestionText = "Ordum nasıl?";
        Require(sm.TryBeginAsk(out q, out useCtx, out _) && useCtx, "İkinci gönderim başlamadı.");
        sm.ApplyAskResult(q, new CompanionAdvisorAskResult(
            succeeded: true,
            answer: "**Vlandiya** ağırlıklı ordu (`vlandian_vanguard`).",
            errorMessageTr: string.Empty,
            contextStatusLabelTr: "Canlı kampanya bağlamı kullanılıyor.",
            contextStatusKind: "Live",
            elapsedMilliseconds: 1450,
            privacyNoticeTr: CompanionAdvisorClient.DefaultPrivacyNoticeTr));
        Require(!sm.IsBusy && sm.QuestionText.Length == 0, "Başarılı yanıt sonrası giriş kutusu temizlenmedi.");
        Require(sm.ResponseText.Contains("Vlandiya ağırlıklı ordu (vlandian_vanguard).", StringComparison.Ordinal),
            "Yanıt biçimlenmedi: " + sm.ResponseText);
        Require(sm.ProgressStatusText.Contains("1.45 sn", StringComparison.Ordinal), "Süre bilgisi eksik.");
    }

    private static void CheckClientGuardsAndOfflineFallback()
    {
        ExpectThrows<InvalidOperationException>(() => CompanionAdvisorClient.ValidateLoopbackUri(new Uri("https://example.com")));
        ExpectThrows<InvalidOperationException>(() => CompanionAdvisorClient.ValidateLoopbackUri(new Uri("http://192.168.1.25:5187")));

        // Deterministic offline backend test (HttpRequestException -> graceful Turkish error)
        using var offlineHttp = new HttpClient(new FailingStubHandler((_, _) => throw new HttpRequestException("Connection refused")));
        var offlineClient = new CompanionAdvisorClient(
            offlineHttp,
            new Uri("http://127.0.0.1:5187"),
            statusTimeout: TimeSpan.FromSeconds(2),
            askTimeout: TimeSpan.FromSeconds(2));

        var status = offlineClient.GetStatusAsync(CancellationToken.None).GetAwaiter().GetResult();
        Require(!status.BackendReachable && !status.IsReady && status.StatusMessageTr.Contains("127.0.0.1:5187", StringComparison.Ordinal),
            "Çevrimdışı durum mesajı anlaşılır değil: " + status.StatusMessageTr);

        var ask = offlineClient.AskAsync("Ordum nasıl?", true, CancellationToken.None).GetAwaiter().GetResult();
        Require(!ask.Succeeded && ask.ErrorMessageTr.Contains("127.0.0.1:5187", StringComparison.Ordinal),
            "Çevrimdışı soru hata mesajı anlaşılır değil: " + ask.ErrorMessageTr);

        // Deterministic timeout test
        using var slowHttp = new HttpClient(new FailingStubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }));
        var slowClient = new CompanionAdvisorClient(
            slowHttp,
            new Uri("http://127.0.0.1:5187"),
            statusTimeout: TimeSpan.FromMilliseconds(100),
            askTimeout: TimeSpan.FromMilliseconds(100));

        var timedOutAsk = slowClient.AskAsync("Yavaş soru", true, CancellationToken.None).GetAwaiter().GetResult();
        Require(!timedOutAsk.Succeeded && timedOutAsk.ErrorMessageTr.Contains("zaman aşımına", StringComparison.OrdinalIgnoreCase),
            "Zaman aşımı hata mesajı bekleneni içermiyor: " + timedOutAsk.ErrorMessageTr);
    }

    private static void CheckEndToEndCompanionAdvisorEndpoints()
    {
        var fakeProvider = new FakeInGameAdvisorProvider();
        var app = WebDashboardApp.Create(
            args: ["--logging:loglevel:default=Warning"],
            portOverride: 0,
            advisorProviderOverride: fakeProvider);

        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var server = (Microsoft.AspNetCore.Hosting.Server.IServer)app.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer))!;
            var address = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();

            // Seed a valid live V5 campaign snapshot via existing SnapshotStore
            var store = (SnapshotStore)app.Services.GetService(typeof(SnapshotStore))!;
            store.ApplyValidatedSnapshot(new CampaignSnapshot
            {
                SchemaVersion = 5,
                SessionId = "ingame-ui-session",
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Source = SnapshotConstants.SourceGameBridge,
                GameState = SnapshotConstants.GameStateCampaign,
                PlayerName = "Geralt",
                ClanName = "of Rivia",
                Culture = "Vlandiya",
                Gold = 250000,
                TroopCount = 29
            });

            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var client = new CompanionAdvisorClient(http, new Uri(address, UriKind.Absolute));

            // 1. GET /api/advisor/status: checks local config only (0 AskAsync calls!)
            var status = client.GetStatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(status.BackendReachable && status.IsReady && status.HasActiveCampaign && !status.IsStale,
                "Hazır durum yanıtı beklenenle uyuşmadı.");
            Require(status.ProviderName == "Gemini Helium" && status.ModelName == "gemini-helium", "Sağlayıcı adı yanlış.");
            Require(fakeProvider.CheckCalls == 1 && fakeProvider.AskCalls == 0, "Status uç noktası Gemini sorusu harcamamalıdır.");

            // 2. Missing GEMINI_API_KEY reflected cleanly in /api/advisor/status
            fakeProvider.FailCheckWithMessage = "GEMINI_API_KEY ortam değişkeni tanımlı değil.";
            var missingKeyStatus = client.GetStatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(missingKeyStatus.BackendReachable && !missingKeyStatus.IsReady &&
                    missingKeyStatus.StatusMessageTr.Contains("GEMINI_API_KEY", StringComparison.Ordinal),
                "Eksik API anahtarı durumu doğru bildirilmedi.");
            fakeProvider.FailCheckWithMessage = null;

            // 3. POST /api/advisor/ask with useCampaignContext = true receives live campaign envelope
            var askWithCtx = client.AskAsync("Ordumun durumu nasıl?", true, CancellationToken.None).GetAwaiter().GetResult();
            Require(askWithCtx.Succeeded && askWithCtx.Answer.Contains("Geralt", StringComparison.Ordinal),
                "Bağlamlı soru yanıtı başarısız: " + askWithCtx.ErrorMessageTr);
            Require(fakeProvider.LastReceivedContext != null &&
                    fakeProvider.LastReceivedContext.Campaign.PlayerName == "Geralt",
                "Canlı kampanya bağlamı sağlayıcıya iletilmedi.");

            // 4. POST /api/advisor/ask with useCampaignContext = false passes context = null (zero leak)
            var askNoCtx = client.AskAsync("Genel kuşatma taktiği nedir?", false, CancellationToken.None).GetAwaiter().GetResult();
            Require(askNoCtx.Succeeded && fakeProvider.LastReceivedContext == null,
                "Bağlam kapalıyken sağlayıcıya bağlam gönderilmemelidir.");

            // 5. Simulated Gemini HTTP 429 quota error propagates clean Turkish message
            fakeProvider.NextAskException = new InvalidOperationException(
                "Gemini API istek sınırı veya ücretsiz kota dolmuş olabilir (HTTP 429). Google AI Studio Rate Limits / Usage sayfasını kontrol et.");
            var quotaErr = client.AskAsync("Kota testi", true, CancellationToken.None).GetAwaiter().GetResult();
            Require(!quotaErr.Succeeded && quotaErr.ErrorMessageTr.Contains("429", StringComparison.Ordinal) &&
                    quotaErr.ErrorMessageTr.Contains("AI Studio", StringComparison.Ordinal),
                "HTTP 429 kota hatası doğru iletilmedi: " + quotaErr.ErrorMessageTr);
            fakeProvider.NextAskException = null;

            // 6. Simulated TimeoutException propagates clean Turkish timeout error
            fakeProvider.NextAskException = new TimeoutException("Gemini 120 saniye içinde yanıt veremedi.");
            var timeoutErr = client.AskAsync("Zaman aşımı testi", true, CancellationToken.None).GetAwaiter().GetResult();
            Require(!timeoutErr.Succeeded && timeoutErr.ErrorMessageTr.Contains("120 saniye", StringComparison.Ordinal),
                "Zaman aşımı hatası doğru iletilmedi: " + timeoutErr.ErrorMessageTr);
            fakeProvider.NextAskException = null;

            // 7. Cancellation propagates cleanly
            fakeProvider.BlockUntilCancelled = true;
            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(120)))
            {
                ExpectThrows<OperationCanceledException>(() =>
                    client.AskAsync("İptal testi", true, cts.Token).GetAwaiter().GetResult());
            }
            fakeProvider.BlockUntilCancelled = false;

            // 8. Clear history invokes IAdvisorProvider.ClearHistory
            var cleared = client.ClearHistoryAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(cleared && fakeProvider.ClearHistoryCalls == 1, "Geçmiş temizleme uç noktası çalışmadı.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckGauntletXmlAssets()
    {
        var repoRoot = FindRepoRoot();
        var prefabPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml");
        var brushesPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Brushes", "CalradiaAIAdvisorBrushes.xml");

        Require(File.Exists(prefabPath), "Gauntlet prefab XML bulunamadı: " + prefabPath);
        Require(File.Exists(brushesPath), "Gauntlet brushes XML bulunamadı: " + brushesPath);

        var prefabText = File.ReadAllText(prefabPath, Encoding.UTF8);
        var brushesText = File.ReadAllText(brushesPath, Encoding.UTF8);

        var prefabDoc = XDocument.Parse(prefabText);
        var brushesDoc = XDocument.Parse(brushesText);
        Require(prefabDoc.Root?.Name.LocalName == "Prefab", "Prefab kök öğesi <Prefab> olmalıdır.");
        Require(brushesDoc.Root?.Name.LocalName == "Brushes", "Brushes kök öğesi <Brushes> olmalıdır.");

        var requiredTokens = new[]
        {
            "@TitleText",
            "@SubtitleText",
            "@ConnectionStatusText",
            "@ContextStatusText",
            "@ProgressStatusText",
            "@UseCampaignContext",
            "@ResponseText",
            "@QuestionText",
            "@PrivacyDisclosureText",
            "ExecuteSend",
            "ExecuteCancel",
            "ExecuteClose",
            "ExecuteToggleCampaignContext",
            "ExecuteRefreshStatus",
            "ExecuteClearHistory",
            "EditableTextWidget",
            "ScrollablePanel",
            "ScrollbarWidget"
        };

        foreach (var token in requiredTokens)
        {
            Require(prefabText.Contains(token, StringComparison.Ordinal), "Gauntlet prefab gerekli bağlamayı içermiyor: " + token);
        }

        Require(!prefabText.Contains("Ollama", StringComparison.OrdinalIgnoreCase) &&
                !brushesText.Contains("Ollama", StringComparison.OrdinalIgnoreCase),
            "Gauntlet XML dosyaları Ollama referansı içermemelidir.");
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

    private static void ExpectThrows<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Beklenen istisna oluşmadı: {typeof(TException).Name}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class FakeInGameAdvisorProvider : IAdvisorProvider
    {
        public string ProviderDisplayName => "Gemini Helium";
        public string ModelName => "gemini-helium";

        public int CheckCalls { get; private set; }
        public int AskCalls { get; private set; }
        public int ClearHistoryCalls { get; private set; }
        public AdvisorContextEnvelope LastReceivedContext { get; private set; }
        public string FailCheckWithMessage { get; set; }
        public Exception NextAskException { get; set; }
        public bool BlockUntilCancelled { get; set; }

        public Task CheckAsync(CancellationToken cancellationToken = default)
        {
            CheckCalls++;
            if (!string.IsNullOrEmpty(FailCheckWithMessage))
            {
                throw new InvalidOperationException(FailCheckWithMessage);
            }

            return Task.CompletedTask;
        }

        public async Task<string> AskAsync(
            string question,
            byte[] screenshot,
            AdvisorContextEnvelope context,
            CancellationToken cancellationToken = default)
        {
            AskCalls++;
            LastReceivedContext = context;

            if (BlockUntilCancelled)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (NextAskException != null)
            {
                throw NextAskException;
            }

            return context != null
                ? $"**{context.Campaign.PlayerName}** için canlı bağlamlı yanıt hazır."
                : "Genel Bannerlord önerisi hazır.";
        }

        public void ClearHistory()
        {
            ClearHistoryCalls++;
        }
    }

    private sealed class FailingStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
