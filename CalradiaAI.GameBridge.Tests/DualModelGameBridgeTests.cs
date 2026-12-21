using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;
using CalradiaAI.GameBridge;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class DualModelGameBridgeTests
{
    public static (string Name, Action Run)[] GetTests() => new (string, Action)[]
    {
        ("AdvisorOverlayConfig: AdvisorRoutingMode JSON gidiş-dönüşü, ValuesEqual ve Helium reddi", CheckConfigRoutingModePersistence),
        ("F10 zaman çizelgesi kompakt model rozetlerini (Gemma 4 26B, Flash-Lite, Flash-Lite (Yedek)) ve alt başlığı gösterir", CheckF10ModelBadgesAndSubtitle),
        ("CompanionAdvisorClient: ApplyAdvisorConfigAsync ve model rozetli /api/advisor/history uçtan uca uyumu", CheckCompanionClientConfigAndHistorySync),
        ("Türkçe Unicode bütünlüğü: 12 Türkçe harf GameBridge -> Web -> ConversationHistoryStore -> GameBridge tam turda korunur", CheckTurkishUnicodeEndToEndRoundTrip),
        ("UnicodeIntegrityDiagnostics: geçerli Türkçe, kelime içi '?' (U+003F) ve U+FFFD ayrımını metin sızdırmadan raporlar", CheckUnicodeBoundaryDiagnostics),
        ("ChatScrollCoordinator: en altta otomatik kaydırır, geçmiş okurken zıplatmaz ve temizlemede sıfırlar", CheckChatScrollCoordinatorBehavior),
        ("Yenilenen F10 Gauntlet XML/fırçalar ve AdvisorChatTimelineBuilder: sohbet baloncukları, UTF-8 başlık, model rozeti ve uzun sarma", CheckRedesignedF10ChatUiAndXml)
    };

    private static void CheckConfigRoutingModePersistence()
    {
        var def = new AdvisorOverlayConfig();
        Require(def.AdvisorRoutingMode == "Auto", "Default AdvisorRoutingMode must be Auto.");
        Require(def.FormatAdvisorRoutingModeLabelTr() == "Otomatik", "Default Turkish label must be Otomatik.");

        // Ensure dormant legacy Helium is NEVER in ordered mode choices.
        Require(!AdvisorOverlayConfig.OrderedAdvisorRoutingModes.Any(m => m.Contains("Helium", StringComparison.OrdinalIgnoreCase)),
            "Legacy Helium must not appear in AdvisorOverlayConfig choices.");
        Require(AdvisorOverlayConfig.NormalizeAdvisorRoutingMode("GeminiHelium") == "Auto",
            "Unknown/legacy Helium string must normalize safely to Auto.");

        var gemmaCfg = def.WithUpdates(advisorRoutingMode: "Gemma26BOnly");
        Require(!def.ValuesEqual(gemmaCfg), "ValuesEqual must detect AdvisorRoutingMode change.");
        var parsedGemma = AdvisorOverlayConfig.ParseJson(gemmaCfg.ToJson());
        Require(parsedGemma.AdvisorRoutingMode == "Gemma26BOnly" && parsedGemma.FormatAdvisorRoutingModeLabelTr() == "Gemma 4 26B",
            "Gemma26BOnly round-trip failed.");

        var flashCfg = def.WithUpdates(advisorRoutingMode: "FlashLiteOnly");
        var parsedFlash = AdvisorOverlayConfig.ParseJson(flashCfg.ToJson());
        Require(parsedFlash.AdvisorRoutingMode == "FlashLiteOnly" && parsedFlash.FormatAdvisorRoutingModeLabelTr() == "Flash-Lite",
            "FlashLiteOnly round-trip failed.");
    }

    private static void CheckF10ModelBadgesAndSubtitle()
    {
        var smAuto = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(smAuto.SubtitleText.Contains("Gemma 4 26B + Flash-Lite", StringComparison.Ordinal),
            "Auto subtitle should show dual-model label: " + smAuto.SubtitleText);
        Require(!smAuto.SubtitleText.Contains("Gemini Helium", StringComparison.Ordinal),
            "Active F10 subtitle must not say Gemini Helium.");

        smAuto.ApplyConfigUpdate(new AdvisorOverlayConfig(advisorRoutingMode: "Gemma26BOnly"));
        Require(smAuto.SubtitleText.StartsWith("Gemma 4 26B ·", StringComparison.Ordinal),
            "Gemma26BOnly subtitle mismatch: " + smAuto.SubtitleText);

        var entries = new[]
        {
            new CompanionConversationEntry("v-1", "Sesli", "Completed", "Yanıt hazır.", "Poros'a saldırsam alabilir miyim?", "Riskli.", "", "", "", "Canlı", 1420, "", "Gemma 4 26B", false),
            new CompanionConversationEntry("t-2", "Yazılı", "Completed", "Yanıt hazır.", "Kuşatma kulesi nasıl yapılır?", "Mühendislik gerekir.", "", "", "", "Kapalı", 650, "", "Flash-Lite (Yedek)", true)
        };

        var timeline = AdvisorOverlayStateMachine.FormatConversationTimeline(entries);
        Require(timeline.Contains("[Sesli · Gemma 4 26B · 1.42 sn]", StringComparison.Ordinal),
            "Timeline missing Gemma 4 26B badge: " + timeline);
        Require(timeline.Contains("[Yazılı · Flash-Lite (Yedek) · 0.65 sn]", StringComparison.Ordinal),
            "Timeline missing Flash-Lite (Yedek) badge: " + timeline);
    }

    private static void CheckCompanionClientConfigAndHistorySync()
    {
        var fakeGemma = new LocalStubModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var fakeFlash = new LocalStubModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(fakeGemma, fakeFlash);

        var app = WebDashboardApp.Create(portOverride: 0, advisorProviderOverride: router);
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.First();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var client = new CompanionAdvisorClient(http, new Uri(address, UriKind.Absolute));

            // Switch routing mode via CompanionAdvisorClient -> /api/advisor/config
            var applied = client.ApplyAdvisorConfigAsync("Gemma26BOnly", CancellationToken.None).GetAwaiter().GetResult();
            Require(applied && router.RoutingMode == AdvisorRoutingMode.Gemma26BOnly, "ApplyAdvisorConfigAsync failed.");

            var askRes = client.AskAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", false, CancellationToken.None).GetAwaiter().GetResult();
            Require(askRes.Succeeded && askRes.ModelLabelTr == "Gemma 4 26B" && !askRes.UsedFallback,
                "AskAsync did not parse modelLabelTr from dual-model router.");

            var hist = client.GetConversationHistoryAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(hist.BackendReachable && hist.Entries.Length == 1 && hist.Entries[0].ModelLabelTr == "Gemma 4 26B",
                "GetConversationHistoryAsync did not parse modelLabelTr.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckTurkishUnicodeEndToEndRoundTrip()
    {
        var fakeGemma = new LocalStubModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var fakeFlash = new LocalStubModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(fakeGemma, fakeFlash);

        var app = WebDashboardApp.Create(portOverride: 0, advisorProviderOverride: router);
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.First();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var client = new CompanionAdvisorClient(http, new Uri(address, UriKind.Absolute));

            var queries = new[]
            {
                "Vlandiya Öncüsü hangi birliklere yükseltilebilir?",
                "Vlandiya öncüsü, Eşkıya, İmparatorluk, Kuzait, Aseray — ÇÖĞÜŞ çöğüş ıİ",
                "Imperial Legionary ve Vlandiya Şampiyonu karşılaştır"
            };

            foreach (var q in queries)
            {
                var ask = client.AskAsync(q, useCampaignContext: false, CancellationToken.None).GetAwaiter().GetResult();
                Require(ask.Succeeded, "Ask failed for Turkish query: " + q);
                Require(ask.Answer.Contains(q, StringComparison.Ordinal) || !string.IsNullOrWhiteSpace(ask.Answer),
                    "Empty answer for Turkish query.");
            }

            var history = client.GetConversationHistoryAsync(CancellationToken.None).GetAwaiter().GetResult();
            Require(history.BackendReachable && history.Entries.Length == queries.Length,
                "History entry count mismatch after Turkish Unicode round trips.");

            for (var i = 0; i < queries.Length; i++)
            {
                var saved = history.Entries[i].UserQuestion;
                Require(string.Equals(saved, queries[i], StringComparison.Ordinal),
                    $"Turkish Unicode corrupted in round trip #{i}: expected '{queries[i]}', got '{saved}'.");
                Require(!saved.Contains('\uFFFD'), "Replacement char U+FFFD found in round-tripped history.");
            }

            // Ensure F10 chat bubble builder also preserves exact "Vlandiya Öncüsü" verbatim.
            var bubbles = AdvisorChatTimelineBuilder.BuildMessages(history.Entries);
            Require(bubbles.Length == queries.Length * 2, "Expected 2 bubbles per turn.");
            Require(bubbles[0].IsUserMessage && bubbles[0].BodyText == "Vlandiya Öncüsü hangi birliklere yükseltilebilir?",
                "User chat bubble corrupted Turkish characters: " + bubbles[0].BodyText);
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckUnicodeBoundaryDiagnostics()
    {
        var clean = UnicodeIntegrityDiagnostics.Inspect("Vlandiya Öncüsü hangi birliklere yükseltilebilir?");
        Require(clean.TurkishLetterCount == 4 && !clean.HasSuspectedCorruption && clean.MidWordQuestionMarkCount == 0,
            "Valid Turkish question with trailing '?' should not flag corruption.");

        var midWordQ = UnicodeIntegrityDiagnostics.Inspect("Vlandiya ?ncüsü hangi birliklere yükseltilebilir?");
        Require(midWordQ.HasSuspectedCorruption && midWordQ.MidWordQuestionMarkCount == 1 && midWordQ.ReplacementCharCount == 0,
            "Mid-word '?' in 'Vlandiya ?ncüsü' must be flagged.");

        var repChar = UnicodeIntegrityDiagnostics.Inspect("Vlandiya \uFFFDncüsü");
        Require(repChar.HasSuspectedCorruption && repChar.ReplacementCharCount == 1,
            "U+FFFD replacement char must be flagged.");

        var summary = midWordQ.FormatSafeSummary("GameBridgeInput");
        Require(summary.Contains("Stage=GameBridgeInput", StringComparison.Ordinal) || summary.Contains("UnicodeCheck(GameBridgeInput)", StringComparison.Ordinal),
            "Safe summary missing stage tag.");
        Require(!summary.Contains("Vlandiya", StringComparison.Ordinal), "Safe summary must never leak raw user prose.");
    }

    private static void CheckChatScrollCoordinatorBehavior()
    {
        var coord = new ChatScrollCoordinator(bottomStickThreshold: 48f);

        // 1. User at bottom -> new message auto-scrolls smoothly to bottom after layout settle.
        coord.ObserveScrollState(currentValue: 400f, maxValue: 410f);
        Require(coord.IsNearBottom && !coord.IsUserReadingHistory, "User near bottom should follow bottom.");
        coord.NotifyContentChanged(revision: 1, forceFollowBottom: false);
        Require(coord.TryConsumeScrollTarget(currentMaxValue: 520f, out var t1) && Math.Abs(t1 - 520f) < 0.01f,
            "Expected auto-scroll to new bottom (frame 1).");
        Require(coord.TryConsumeScrollTarget(currentMaxValue: 540f, out var t2) && Math.Abs(t2 - 540f) < 0.01f,
            "Expected auto-scroll settle to final bottom (frame 2).");
        Require(!coord.TryConsumeScrollTarget(currentMaxValue: 540f, out _), "Auto-scroll should complete after settling.");

        // 2. User scrolls up to read older messages -> background update MUST NOT jump them to bottom!
        coord.ObserveScrollState(currentValue: 120f, maxValue: 540f);
        Require(coord.IsUserReadingHistory && !coord.IsNearBottom, "Scrolled-up user must be marked as reading history.");
        coord.NotifyContentChanged(revision: 2, forceFollowBottom: false);
        Require(!coord.TryConsumeScrollTarget(currentMaxValue: 680f, out _),
            "Background update must NOT force-scroll while user is reading older messages.");

        // 3. Explicit user submit forces follow-bottom cleanly.
        coord.NotifyContentChanged(revision: 3, forceFollowBottom: true);
        Require(coord.TryConsumeScrollTarget(currentMaxValue: 740f, out var t3) && Math.Abs(t3 - 740f) < 0.01f,
            "Explicit new message submit must scroll to bottom.");

        // 4. History clear resets scroll state to 0 cleanly.
        coord.ResetForClear();
        Require(coord.TryConsumeScrollTarget(currentMaxValue: 0f, out var tClear) && Math.Abs(tClear) < 0.01f && coord.IsNearBottom,
            "Clear must reset scroll target cleanly to 0 and restore bottom-follow.");
    }

    private static void CheckRedesignedF10ChatUiAndXml()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "ROADMAP.md")))
        {
            dir = dir.Parent;
        }
        Require(dir != null, "Repo root not found.");

        var overlayPath = System.IO.Path.Combine(dir.FullName, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml");
        var brushesPath = System.IO.Path.Combine(dir.FullName, "CalradiaAI.GameBridge", "GUI", "Brushes", "CalradiaAIAdvisorBrushes.xml");
        var overlayText = System.IO.File.ReadAllText(overlayPath, System.Text.Encoding.UTF8);
        var brushesText = System.IO.File.ReadAllText(brushesPath, System.Text.Encoding.UTF8);

        // Verify explicit UTF-8 XML declarations and native chat ListPanel + ItemTemplate bindings.
        Require(overlayText.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.OrdinalIgnoreCase),
            "CalradiaAIAdvisorOverlay.xml must declare UTF-8 encoding.");
        Require(brushesText.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.OrdinalIgnoreCase),
            "CalradiaAIAdvisorBrushes.xml must declare UTF-8 encoding.");
        Require(overlayText.Contains("Id=\"ChatMessageList\"", StringComparison.Ordinal) &&
                overlayText.Contains("DataSource=\"{Messages}\"", StringComparison.Ordinal) &&
                overlayText.Contains("<ItemTemplate>", StringComparison.Ordinal) &&
                overlayText.Contains("@IsUserMessage", StringComparison.Ordinal) &&
                overlayText.Contains("@IsAssistantMessage", StringComparison.Ordinal) &&
                overlayText.Contains("@ActiveModePillText", StringComparison.Ordinal) &&
                overlayText.Contains("@ShowWelcomeState", StringComparison.Ordinal),
            "Redesigned F10 XML missing required native chat bubble bindings.");

        // Verify structured chat bubbles handle consecutive turns, long multiline markdown, Turkish chars, and voice/error states.
        var longMarkdown = "## Ordu Analizi\n- **Vlandiya Öncüsü** (vlandian_vanguard): 10 asker\n- **Eşkıya**: 4 asker\n1. Piyade sayısını artır.\n2. Kuşatma kulesi hazırla.";
        var entries = new[]
        {
            new CompanionConversationEntry("t-1", "Yazılı", "Completed", "Yanıt hazır.", "Vlandiya Öncüsü hangi birliklere yükseltilebilir?", longMarkdown, "", "", "", "Canlı", 1250, "Tespit edilen birlik: Vlandiya Öncüsü (vlandian_vanguard)", "Gemma 4 26B", false),
            new CompanionConversationEntry("v-2", "Sesli", "Thinking", "Düşünüyor", "Poros'un garnizonu kaç asker?", "", "", "", "", "Canlı", 0, "", "", false)
        };

        var bubbles = AdvisorChatTimelineBuilder.BuildMessages(entries);
        Require(bubbles.Length == 4, "Expected 4 bubbles (2 turns x user+assistant), got " + bubbles.Length);
        Require(bubbles[0].IsUserMessage && bubbles[0].BodyText == "Vlandiya Öncüsü hangi birliklere yükseltilebilir?", "User bubble 0 mismatch.");
        Require(bubbles[1].IsAssistantMessage && bubbles[1].BadgeText == "Gemma 4 26B" && bubbles[1].TimingText == "1.25 sn", "Assistant bubble 1 metadata mismatch.");
        Require(bubbles[1].BodyText.Contains("Ordu Analizi", StringComparison.Ordinal) &&
                bubbles[1].BodyText.Contains("• Vlandiya Öncüsü (vlandian_vanguard): 10 asker", StringComparison.Ordinal) &&
                bubbles[1].BodyText.Contains("1. Piyade sayısını artır.", StringComparison.Ordinal) &&
                !bubbles[1].BodyText.Contains("**", StringComparison.Ordinal),
            "Chat markdown formatting failed: " + bubbles[1].BodyText);
        Require(bubbles[1].HasMetaNote && bubbles[1].MetaNoteText.Contains("Vlandiya Öncüsü", StringComparison.Ordinal), "Meta note missing.");
        Require(bubbles[3].IsAssistantMessage && bubbles[3].IsPending && bubbles[3].BadgeText == "Danışman düşünüyor",
            "Restrained pending stage bubble mismatch: " + bubbles[3].BadgeText);

        // Verify state machine tracks ActiveModePillText, ActiveModelBadgeText, MessagesRevision, and cleans up on clear.
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(sm.ShowWelcomeState && !sm.HasMessages && sm.ActiveModePillText == "Mod: Otomatik", "Initial F10 state mismatch.");
        sm.ApplyConversationHistory(new CompanionConversationHistoryResult(true, 1, entries));
        Require(sm.HasMessages && !sm.ShowWelcomeState && sm.ActiveModelBadgeText == "Gemma 4 26B", "History apply did not update model pill.");
        sm.MarkHistoryCleared(true);
        Require(sm.ShowWelcomeState && !sm.HasMessages && !sm.HasActiveModelBadge, "History clear left stale F10 message state.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class LocalStubModelProvider : IModelInvocationProvider
    {
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public string FallbackDisplayLabelTr { get; }
        public string DefaultThinkingLevel { get; }

        public LocalStubModelProvider(string modelId, string displayLabelTr, string fallbackDisplayLabelTr, string defaultThinkingLevel)
        {
            ModelId = modelId;
            DisplayLabelTr = displayLabelTr;
            FallbackDisplayLabelTr = fallbackDisplayLabelTr;
            DefaultThinkingLevel = defaultThinkingLevel;
        }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default)
        {
            var answer = DisplayLabelTr + " yanıtı.";
            return Task.FromResult(new ModelInvocationResult(
                answer,
                answer,
                ModelId,
                request.ThinkingLevelOverride ?? DefaultThinkingLevel,
                "STOP",
                false,
                new AdvisorUsageMetadata(100, 30, null, 130),
                Array.Empty<AdvisorFunctionCall>(),
                20));
        }
    }
}
