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
        ("CompanionAdvisorClient: ApplyAdvisorConfigAsync ve model rozetli /api/advisor/history uçtan uca uyumu", CheckCompanionClientConfigAndHistorySync)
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
