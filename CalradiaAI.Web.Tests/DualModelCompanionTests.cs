using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class DualModelCompanionTests
{
    public static async Task RunAllAsync(string contentRoot)
    {
        // 1. Default production wiring uses AdvisorModelRouter (NOT dormant legacy GeminiHeliumAdvisor!)
        {
            var defaultApp = WebDashboardApp.Create(
                portOverride: 0,
                contentRootOverride: contentRoot);
            try
            {
                var provider = defaultApp.Services.GetRequiredService<IAdvisorProvider>();
                Require(provider is AdvisorModelRouter,
                    $"Production default IAdvisorProvider must be AdvisorModelRouter, got {provider.GetType().Name}.");
                Require(provider is not GeminiHeliumAdvisor,
                    "Dormant legacy GeminiHeliumAdvisor must NOT be wired as default production provider.");
                Require(provider.ModelName.Contains(Gemma26BOptions.DefaultModelId, StringComparison.Ordinal) &&
                        provider.ModelName.Contains(GeminiFlashLiteOptions.DefaultModelId, StringComparison.Ordinal),
                    $"Unexpected default ModelName: {provider.ModelName}");
            }
            finally
            {
                await defaultApp.DisposeAsync();
            }
        }

        // 2. End-to-end loopback HTTP test with fake Gemma + Flash-Lite providers (0 Gemini quota spent!)
        var fakeGemma = new StubModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var fakeFlash = new StubModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(fakeGemma, fakeFlash);

        var app = WebDashboardApp.Create(
            portOverride: 0,
            contentRootOverride: contentRoot,
            advisorProviderOverride: router);

        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };

            // 2a. GET /api/advisor/status checks locally with 0 generation calls and reports Auto mode.
            var statusRes = await http.GetAsync("/api/advisor/status");
            Require(statusRes.StatusCode == HttpStatusCode.OK, "/api/advisor/status failed.");
            using (var doc = JsonDocument.Parse(await statusRes.Content.ReadAsStringAsync()))
            {
                Require(doc.RootElement.GetProperty("isReady").GetBoolean(), "Status should be ready.");
                Require(doc.RootElement.GetProperty("routingMode").GetString() == "Auto", "Default routingMode must be Auto.");
                Require(doc.RootElement.GetProperty("routingModeLabelTr").GetString() == "Otomatik", "Default label must be Otomatik.");
                Require(fakeGemma.CallCount == 0 && fakeFlash.CallCount == 0, "/api/advisor/status must make 0 model calls.");
            }

            // 2b. POST /api/advisor/ask simple game mechanic -> Flash-Lite + modelLabelTr in ask and history.
            var askFast = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent("""{"question":"Bannerlord'da kuşatma kulesi nasıl yapılır?","useCampaignContext":false}""", Encoding.UTF8, "application/json"));
            Require(askFast.StatusCode == HttpStatusCode.OK, "Fast ask failed.");
            using (var doc = JsonDocument.Parse(await askFast.Content.ReadAsStringAsync()))
            {
                Require(doc.RootElement.GetProperty("succeeded").GetBoolean(), "Fast ask not succeeded.");
                Require(doc.RootElement.GetProperty("modelName").GetString() == GeminiFlashLiteOptions.DefaultModelId, "Fast ask should use Flash-Lite.");
                Require(doc.RootElement.GetProperty("modelLabelTr").GetString() == "Flash-Lite", "Fast ask badge mismatch.");
                Require(!doc.RootElement.GetProperty("usedFallback").GetBoolean(), "Fast ask should not be fallback.");
            }

            // 2c. POST /api/advisor/ask strategic army weakness -> Gemma 4 26B.
            var askStrategic = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent("""{"question":"Ordumun en büyük zayıflıkları neler?","useCampaignContext":true}""", Encoding.UTF8, "application/json"));
            Require(askStrategic.StatusCode == HttpStatusCode.OK, "Strategic ask failed.");
            using (var doc = JsonDocument.Parse(await askStrategic.Content.ReadAsStringAsync()))
            {
                Require(doc.RootElement.GetProperty("succeeded").GetBoolean(), "Strategic ask not succeeded.");
                Require(doc.RootElement.GetProperty("modelName").GetString() == Gemma26BOptions.DefaultModelId, "Strategic ask should use Gemma 4 26B.");
                Require(doc.RootElement.GetProperty("modelLabelTr").GetString() == "Gemma 4 26B", "Strategic ask badge mismatch.");
                Require(!doc.RootElement.GetProperty("usedFallback").GetBoolean(), "Strategic ask should not be fallback.");
            }

            // 2d. Simulate Gemma 429 capacity error -> single bounded fallback to Flash-Lite (Yedek).
            fakeGemma.NextException = new AdvisorProviderException("429", Gemma26BOptions.DefaultModelId, HttpStatusCode.TooManyRequests, isRetryableCapacityError: true);
            var askFallback = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent("""{"question":"Ordumu nasıl güçlendirebilirim?","useCampaignContext":true}""", Encoding.UTF8, "application/json"));
            fakeGemma.NextException = null;
            Require(askFallback.StatusCode == HttpStatusCode.OK, "Fallback ask failed.");
            using (var doc = JsonDocument.Parse(await askFallback.Content.ReadAsStringAsync()))
            {
                Require(doc.RootElement.GetProperty("succeeded").GetBoolean(), "Fallback ask not succeeded.");
                Require(doc.RootElement.GetProperty("modelName").GetString() == GeminiFlashLiteOptions.DefaultModelId, "Fallback should use Flash-Lite.");
                Require(doc.RootElement.GetProperty("modelLabelTr").GetString() == "Flash-Lite (Yedek)", "Fallback badge mismatch.");
                Require(doc.RootElement.GetProperty("usedFallback").GetBoolean(), "usedFallback must be true.");
            }

            // 2e. GET /api/advisor/history preserves modelLabelTr and usedFallback across all 3 entries.
            var historyJson = await http.GetStringAsync("/api/advisor/history");
            using (var doc = JsonDocument.Parse(historyJson))
            {
                var entries = doc.RootElement.GetProperty("entries");
                Require(entries.GetArrayLength() == 3, $"Expected 3 history entries, got {entries.GetArrayLength()}.");
                Require(entries[0].GetProperty("modelLabelTr").GetString() == "Flash-Lite", "Entry 0 label mismatch.");
                Require(entries[1].GetProperty("modelLabelTr").GetString() == "Gemma 4 26B", "Entry 1 label mismatch.");
                Require(entries[2].GetProperty("modelLabelTr").GetString() == "Flash-Lite (Yedek)" &&
                        entries[2].GetProperty("usedFallback").GetBoolean(), "Entry 2 fallback metadata mismatch.");
            }

            // 2f. POST /api/advisor/config switches routing mode & rejects invalid/Helium values with 400.
            var cfgGemma = await http.PostAsync(
                "/api/advisor/config",
                new StringContent("""{"routingMode":"Gemma26BOnly"}""", Encoding.UTF8, "application/json"));
            Require(cfgGemma.StatusCode == HttpStatusCode.OK, "Gemma26BOnly config update failed.");
            Require(router.RoutingMode == AdvisorRoutingMode.Gemma26BOnly, "Router did not apply Gemma26BOnly.");

            var cfgInvalid = await http.PostAsync(
                "/api/advisor/config",
                new StringContent("""{"routingMode":"GeminiHelium"}""", Encoding.UTF8, "application/json"));
            Require(cfgInvalid.StatusCode == HttpStatusCode.BadRequest, "Dormant legacy Helium must be rejected by /api/advisor/config.");

            var cfgAuto = await http.PostAsync(
                "/api/advisor/config",
                new StringContent("""{"routingMode":"Auto"}""", Encoding.UTF8, "application/json"));
            Require(cfgAuto.StatusCode == HttpStatusCode.OK && router.RoutingMode == AdvisorRoutingMode.Auto, "Failed to restore Auto mode.");

            // 2g. GET /api/advisor/usage exposes local estimate notice, separate per-model counters, and context-size diagnostics.
            var usageJson = await http.GetStringAsync("/api/advisor/usage");
            using (var doc = JsonDocument.Parse(usageJson))
            {
                Require(doc.RootElement.GetProperty("isLocalApplicationEstimate").GetBoolean(), "Usage report must be marked as local estimate.");
                var models = doc.RootElement.GetProperty("models");
                Require(models.GetArrayLength() == 2, "Usage report must include both Gemma 4 26B and Flash-Lite.");
                var flashModel = models.EnumerateArray().Single(m => m.GetProperty("modelId").GetString() == GeminiFlashLiteOptions.DefaultModelId);
                Require(flashModel.GetProperty("averageEstimatedPromptChars").GetInt64() > 0, "AverageEstimatedPromptChars missing in usage report.");
                var ctxDiag = flashModel.GetProperty("lastContextSizeDiagnostics");
                Require(ctxDiag.GetProperty("isLocalSizeEstimate").GetBoolean() &&
                        ctxDiag.GetProperty("totalEstimatedPromptChars").GetInt32() > 0,
                    "LastContextSizeDiagnostics missing in /api/advisor/usage.");
            }

            // 2h. Turkish Unicode integrity end-to-end through POST /api/advisor/ask + GET /api/advisor/history (raw UTF-8 JSON!)
            const string turkishQuestion = "Vlandiya Öncüsü hangi birliklere yükseltilebilir?";
            var askTr = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent(JsonSerializer.Serialize(new { question = turkishQuestion, useCampaignContext = true }), Encoding.UTF8, "application/json"));
            Require(askTr.StatusCode == HttpStatusCode.OK, "Turkish ask failed.");
            var histAfterTrRaw = await http.GetStringAsync("/api/advisor/history");
            Require(histAfterTrRaw.Contains("Vlandiya Öncüsü", StringComparison.Ordinal),
                "Web JSON response should emit clean native UTF-8 'Vlandiya Öncüsü' without corrupting or over-escaping.");
            Require(!histAfterTrRaw.Contains("Vlandiya ?ncüsü", StringComparison.Ordinal),
                "Corrupted 'Vlandiya ?ncüsü' detected in history JSON.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class StubModelProvider : IModelInvocationProvider
    {
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public string FallbackDisplayLabelTr { get; }
        public string DefaultThinkingLevel { get; }
        public int CallCount { get; private set; }
        public Exception? NextException { get; set; }

        public StubModelProvider(string modelId, string displayLabelTr, string fallbackDisplayLabelTr, string defaultThinkingLevel)
        {
            ModelId = modelId;
            DisplayLabelTr = displayLabelTr;
            FallbackDisplayLabelTr = fallbackDisplayLabelTr;
            DefaultThinkingLevel = defaultThinkingLevel;
        }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (NextException is not null)
            {
                throw NextException;
            }

            var answer = $"{DisplayLabelTr} cevabı: {request.CurrentQuestion}";
            return Task.FromResult(new ModelInvocationResult(
                AnswerText: answer,
                RawUserText: answer,
                ModelId: ModelId,
                ThinkingLevel: request.ThinkingLevelOverride ?? DefaultThinkingLevel,
                FinishReason: "STOP",
                IsTruncatedByMaxTokens: false,
                Usage: new AdvisorUsageMetadata(120, 45, null, 165),
                FunctionCalls: Array.Empty<AdvisorFunctionCall>(),
                ElapsedMilliseconds: 25));
        }
    }
}
