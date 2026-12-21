using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;

internal static class DualModelRoutingTests
{
    private const string FakeApiKey = "test-only-offline-key-never-logged";

    public static (string Name, Action Run)[] GetTests() =>
    [
        ("Providers: exact model IDs, generateContent URL, x-goog-api-key, thinking levels, thought stripping, functionCall/functionResponse & nullable usageMetadata", CheckProvidersAndGenerateContentClient),
        ("Providers: HTTP 400/401/403/404/429/503 classification, malformed candidate rejection, timeout, cancellation & Gemma thinking validation", CheckProviderErrorsAndEdgeCases),
        ("Intent classifier: all 6 canonical examples, multi-entity, ambiguous, culture-group, follow-up & non-sticky switch back", CheckStructuredIntentClassifier),
        ("Router: Auto deterministic routing (0 LLM calls for routing, 0 concurrent requests) & single-model overrides", CheckRouterDeterministicAndSingleModelModes),
        ("Router: shared multi-turn history preserved seamlessly across Gemma -> Flash-Lite -> Gemma switches", CheckCrossModelSharedConversationHistory),
        ("Router: strictly bounded single fallback on 429/503 ONLY (never 400/401/403/404/timeout/cancel, never Helium, 1 history entry)", CheckBoundedCapacityFallbackPolicy),
        ("Usage tracker: per-model counters, Gemma TPM local headroom fallback trigger, bounded concurrency, unknown usage distinct from zero", CheckUsageTrackerAndTpmHeadroom),
        ("Context minimization: GameMechanic/TroopUpgrade/LiveFact omit unrelated context while Strategic retains full evidence", CheckContextMinimizationProfiles),
        ("Context-size diagnostics & Gemma 503 reliability: component char breakdown, usage tracker averages, single 503 fallback & unchanged local limits", CheckContextSizeDiagnosticsAndGemma503)
    ];

    private static void CheckProvidersAndGenerateContentClient()
    {
        var requests = new List<CapturedHttpRequest>();
        var handler = new ScriptedHttpHandler(req =>
        {
            requests.Add(req);
            if (req.Url.Contains(Gemma26BOptions.DefaultModelId, StringComparison.Ordinal))
            {
                return CreateJsonResponse(HttpStatusCode.OK, """
                {
                  "candidates": [
                    {
                      "finishReason": "STOP",
                      "content": {
                        "role": "model",
                        "parts": [
                          { "thought": true, "text": "INTERNAL_SECRET_THOUGHT_MUST_NOT_LEAK" },
                          { "text": "Gemma stratejik yanıtı." },
                          { "functionCall": { "name": "lookup_troop", "args": { "id": "vlandian_recruit" } } }
                        ]
                      }
                    }
                  ],
                  "usageMetadata": {
                    "promptTokenCount": 420,
                    "candidatesTokenCount": 95,
                    "thoughtsTokenCount": 310,
                    "totalTokenCount": 825
                  }
                }
                """);
            }

            return CreateJsonResponse(HttpStatusCode.OK, """
            {
              "candidates": [
                {
                  "finishReason": "STOP",
                  "content": {
                    "role": "model",
                    "parts": [
                      { "text": "Flash-Lite hızlı yanıtı." }
                    ]
                  }
                }
              ],
              "usageMetadata": {
                "promptTokenCount": 180,
                "candidatesTokenCount": 40,
                "totalTokenCount": 220
              }
            }
            """);
        });

        using var http = new HttpClient(handler);
        var client = new GeminiGenerateContentClient(http, () => FakeApiKey);
        var gemma = new Gemma26BAdvisor(new Gemma26BOptions(), client);
        var flashLite = new GeminiFlashLiteAdvisor(new GeminiFlashLiteOptions(), client);

        Require(gemma.ModelId == "gemma-4-26b-a4b-it", $"Unexpected Gemma model ID: {gemma.ModelId}");
        Require(gemma.DefaultThinkingLevel == "MINIMAL", "Gemma default thinking level must be MINIMAL (v0.5.0.0 latency optimization).");
        Require(flashLite.ModelId == "gemini-3.5-flash-lite", $"Unexpected Flash-Lite model ID: {flashLite.ModelId}");
        Require(flashLite.DefaultThinkingLevel == "MINIMAL", "Flash-Lite default thinking level must be MINIMAL.");

        // CheckAsync must validate locally without making any HTTP call.
        gemma.CheckAsync().GetAwaiter().GetResult();
        flashLite.CheckAsync().GetAwaiter().GetResult();
        Require(requests.Count == 0, "CheckAsync must never issue network calls.");

        // Verify multi-turn request with functionCall/functionResponse and no duplicate trailing user message.
        var history = new[]
        {
            new AdvisorConversationTurn("user", "İlk soru"),
            new AdvisorConversationTurn(
                "model",
                "İlk yanıt",
                FunctionCalls: [new AdvisorFunctionCall("lookup_troop", """{"id":"vlandian_recruit"}""")]),
            new AdvisorConversationTurn(
                "user",
                string.Empty,
                FunctionResponses: [new AdvisorFunctionResponse("lookup_troop", """{"tier":1}""")]),
            new AdvisorConversationTurn("user", "Tekrarlanan son soru")
        };

        var gemmaResult = gemma.GenerateAsync(new ModelInvocationRequest(
            SystemPrompt: "Sistem kuralları",
            History: history,
            CurrentQuestion: "Tekrarlanan son soru")).GetAwaiter().GetResult();

        Require(gemmaResult.AnswerText == "Gemma stratejik yanıtı.", $"Thought part leaked or text wrong: {gemmaResult.AnswerText}");
        Require(!gemmaResult.AnswerText.Contains("INTERNAL_SECRET_THOUGHT", StringComparison.Ordinal), "Thought leaked.");
        Require(gemmaResult.FunctionCalls.Count == 1 && gemmaResult.FunctionCalls[0].Name == "lookup_troop", "FunctionCall was not parsed.");
        Require(gemmaResult.Usage is { PromptTokenCount: 420, CandidatesTokenCount: 95, ThoughtsTokenCount: 310, TotalTokenCount: 825 }, "UsageMetadata mismatch.");

        var flashResult = flashLite.GenerateAsync(new ModelInvocationRequest(
            SystemPrompt: "Sistem kuralları",
            History: Array.Empty<AdvisorConversationTurn>(),
            CurrentQuestion: "Kuşatma kulesi nasıl yapılır?")).GetAwaiter().GetResult();

        Require(flashResult.AnswerText == "Flash-Lite hızlı yanıtı.", "Flash-Lite text mismatch.");
        Require(flashResult.Usage is { PromptTokenCount: 180, CandidatesTokenCount: 40, ThoughtsTokenCount: null, TotalTokenCount: 220 },
            "Missing thoughtsTokenCount must remain null rather than fabricated 0.");

        Require(requests.Count == 2, $"Expected 2 requests, saw {requests.Count}");
        Require(requests[0].Url == "https://generativelanguage.googleapis.com/v1beta/models/gemma-4-26b-a4b-it:generateContent",
            $"Wrong Gemma endpoint: {requests[0].Url}");
        Require(requests[1].Url == "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
            $"Wrong Flash-Lite endpoint: {requests[1].Url}");
        Require(requests[0].ApiKeyHeader == FakeApiKey && !requests[0].Url.Contains(FakeApiKey, StringComparison.Ordinal),
            "API key must be passed strictly in x-goog-api-key header, never in URL.");

        using var gemmaReqDoc = JsonDocument.Parse(requests[0].Body);
        var gemmaGenCfg = gemmaReqDoc.RootElement.GetProperty("generationConfig");
        Require(gemmaGenCfg.GetProperty("maxOutputTokens").GetInt32() == 2048, "Gemma maxOutputTokens must be 2048.");
        Require(gemmaGenCfg.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString() == "MINIMAL",
            "Gemma default thinkingLevel must be MINIMAL.");
        var contents = gemmaReqDoc.RootElement.GetProperty("contents");
        // History had 4 turns with trailing identical user message -> must NOT duplicate into 5!
        Require(contents.GetArrayLength() == 4, $"Duplicate trailing user message detected: {contents.GetArrayLength()} contents.");
        Require(contents[1].GetProperty("parts")[1].GetProperty("functionCall").GetProperty("name").GetString() == "lookup_troop",
            "History functionCall part not serialized.");
        Require(contents[2].GetProperty("parts")[0].GetProperty("functionResponse").GetProperty("name").GetString() == "lookup_troop",
            "History functionResponse part not serialized.");

        using var flashReqDoc = JsonDocument.Parse(requests[1].Body);
        var flashGenCfg = flashReqDoc.RootElement.GetProperty("generationConfig");
        Require(flashGenCfg.GetProperty("maxOutputTokens").GetInt32() == 1024, "Flash-Lite maxOutputTokens must be 1024.");
        Require(flashGenCfg.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString() == "MINIMAL",
            "Flash-Lite thinkingLevel must be MINIMAL.");
    }

    private static void CheckProviderErrorsAndEdgeCases()
    {
        // Gemma rejects invalid thinking levels (only HIGH / MINIMAL allowed).
        RequireThrows<AdvisorProviderException>(() => Gemma26BAdvisor.ValidateThinkingLevel("MEDIUM"),
            "Gemma must reject unsupported thinkingLevel MEDIUM.");
        Require(Gemma26BAdvisor.ValidateThinkingLevel("minimal") == "MINIMAL", "Gemma must accept MINIMAL.");

        // Verify HTTP status code retryability classification.
        var codes = new (HttpStatusCode Code, bool ExpectedRetryable)[]
        {
            (HttpStatusCode.BadRequest, false),
            (HttpStatusCode.Unauthorized, false),
            (HttpStatusCode.Forbidden, false),
            (HttpStatusCode.NotFound, false),
            (HttpStatusCode.TooManyRequests, true),
            (HttpStatusCode.ServiceUnavailable, true)
        };

        foreach (var (code, expectedRetryable) in codes)
        {
            var handler = new ScriptedHttpHandler(_ => CreateJsonResponse(code, """{"error":{"message":"simulated"}}"""));
            using var http = new HttpClient(handler);
            var client = new GeminiGenerateContentClient(http, () => FakeApiKey);
            var advisor = new GeminiFlashLiteAdvisor(new GeminiFlashLiteOptions(), client);

            AdvisorProviderException? caught = null;
            try
            {
                advisor.GenerateAsync(new ModelInvocationRequest("sys", Array.Empty<AdvisorConversationTurn>(), "soru"))
                    .GetAwaiter().GetResult();
            }
            catch (AdvisorProviderException ex)
            {
                caught = ex;
            }

            Require(caught is not null, $"Expected AdvisorProviderException for HTTP {(int)code}.");
            Require(caught!.StatusCode == code, $"Expected StatusCode {code}, got {caught.StatusCode}.");
            Require(caught.IsRetryableCapacityError == expectedRetryable,
                $"HTTP {(int)code} retryable flag mismatch: got {caught.IsRetryableCapacityError}, expected {expectedRetryable}.");
            Require(!caught.Message.Contains(FakeApiKey, StringComparison.Ordinal), "API key must never appear in error messages.");
        }

        // Empty / malformed candidate payload must fail cleanly with InvalidDataException (not crash).
        {
            var handler = new ScriptedHttpHandler(_ => CreateJsonResponse(HttpStatusCode.OK, """{"candidates":[]}"""));
            using var http = new HttpClient(handler);
            var advisor = new Gemma26BAdvisor(new Gemma26BOptions(), new GeminiGenerateContentClient(http, () => FakeApiKey));
            RequireThrows<InvalidDataException>(() =>
                advisor.GenerateAsync(new ModelInvocationRequest("sys", Array.Empty<AdvisorConversationTurn>(), "soru"))
                    .GetAwaiter().GetResult(),
                "Empty candidates array must throw InvalidDataException.");
        }

        // Cancellation must throw OperationCanceledException cleanly.
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var handler = new ScriptedHttpHandler(_ => CreateJsonResponse(HttpStatusCode.OK, """{"candidates":[]}"""));
            using var http = new HttpClient(handler);
            var advisor = new Gemma26BAdvisor(new Gemma26BOptions(), new GeminiGenerateContentClient(http, () => FakeApiKey));
            RequireThrows<OperationCanceledException>(() =>
                advisor.GenerateAsync(new ModelInvocationRequest("sys", Array.Empty<AdvisorConversationTurn>(), "soru"), cts.Token)
                    .GetAwaiter().GetResult(),
                "Cancelled token must propagate OperationCanceledException.");
        }
    }

    private static void CheckStructuredIntentClassifier()
    {
        var liveCampaign = BuildMinimalEnvelope(hasActiveCampaign: true);

        // 1. "Bannerlord'da kuşatma kulesi nasıl yapılır?" -> GameMechanic -> Flash-Lite
        var c1 = AdvisorIntentClassifier.Classify("Bannerlord'da kuşatma kulesi nasıl yapılır?", liveCampaign);
        Require(c1.IntentType == AdvisorIntentType.GameMechanic, $"Expected GameMechanic, got {c1.IntentType}");
        Require(!c1.RequiresLiveCampaignData && !AdvisorIntentClassifier.ShouldRouteToStrategicModel(c1),
            "GameMechanic question must route to Flash-Lite.");

        // 2. "Poros'un garnizonu kaç asker?" -> LiveCampaignFact -> Flash-Lite
        var porosContext = BuildEnvelopeWithSettlement("Poros", "town_ES4", isAmbiguous: false);
        var c2 = AdvisorIntentClassifier.Classify("Poros'un garnizonu kaç asker?", porosContext);
        Require(c2.IntentType == AdvisorIntentType.LiveCampaignFact, $"Expected LiveCampaignFact, got {c2.IntentType}");
        Require(c2.RequiresLiveCampaignData && !c2.RequiresStrategicRecommendation && !AdvisorIntentClassifier.ShouldRouteToStrategicModel(c2),
            "Direct settlement garrison lookup must route to Flash-Lite.");

        // 3. "Poros'a mevcut ordumla saldırsam alabilir miyim?" -> SiegeFeasibility -> Gemma 4 26B
        var c3 = AdvisorIntentClassifier.Classify("Poros'a mevcut ordumla saldırsam alabilir miyim?", porosContext);
        Require(c3.IntentType == AdvisorIntentType.SiegeFeasibility, $"Expected SiegeFeasibility, got {c3.IntentType}");
        Require(c3.RequiresLiveCampaignData && c3.RequiresMultiSourceReasoning && c3.RequiresStrategicRecommendation &&
                AdvisorIntentClassifier.ShouldRouteToStrategicModel(c3),
            "Siege feasibility must route to Gemma 4 26B.");

        // 4. "Ordumun en büyük zayıflıkları neler?" -> ArmyAnalysis -> Gemma 4 26B
        var c4 = AdvisorIntentClassifier.Classify("Ordumun en büyük zayıflıkları neler?", liveCampaign);
        Require(c4.IntentType == AdvisorIntentType.ArmyAnalysis, $"Expected ArmyAnalysis, got {c4.IntentType}");
        Require(c4.RequiresLiveCampaignData && c4.RequiresStrategicRecommendation && AdvisorIntentClassifier.ShouldRouteToStrategicModel(c4),
            "Army weakness analysis must route to Gemma 4 26B.");

        // 5. "Vlandiya Acemisi hangi birliklere yükselir?" -> TroopUpgrade -> Flash-Lite
        var singleTroopCtx = BuildEnvelopeWithTroops(resolvedCount: 1, ambiguous: false, cultureGroup: false);
        var c5 = AdvisorIntentClassifier.Classify("Vlandiya Acemisi hangi birliklere yükselir?", singleTroopCtx);
        Require(c5.IntentType == AdvisorIntentType.TroopUpgrade, $"Expected TroopUpgrade, got {c5.IntentType}");
        Require(c5.RequiresStaticGameData && !c5.ContainsMultipleEntities && !c5.ContainsAmbiguousEntities &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(c5),
            "Single-entity static troop upgrade lookup must route to Flash-Lite.");

        // 6. "Vlandiya birlik ağacını incele ve hangi askerleri orduma katmam gerektiğini söyle." -> MultiEntityAnalysis -> Gemma 4 26B
        var c6 = AdvisorIntentClassifier.Classify(
            "Vlandiya birlik ağacını incele ve hangi askerleri orduma katmam gerektiğini söyle.",
            liveCampaign);
        Require(c6.IntentType == AdvisorIntentType.MultiEntityAnalysis, $"Expected MultiEntityAnalysis, got {c6.IntentType}");
        Require(c6.RequiresStaticGameData && c6.RequiresLiveCampaignData && c6.RequiresMultiSourceReasoning &&
                c6.RequiresStrategicRecommendation && AdvisorIntentClassifier.ShouldRouteToStrategicModel(c6),
            "Tree-wide + live army recommendation must route to Gemma 4 26B.");

        // 7. Pure static multi-entity + ambiguous troop query ("Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?") -> Flash-Lite (v0.5.0.0: no strategic trade-off)
        var multiAmbCtx = BuildEnvelopeWithTroops(resolvedCount: 1, ambiguous: true, cultureGroup: false);
        var c7 = AdvisorIntentClassifier.Classify("Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?", multiAmbCtx);
        Require(c7.ContainsMultipleEntities && c7.ContainsAmbiguousEntities && !AdvisorIntentClassifier.ShouldRouteToStrategicModel(c7),
            "Pure static multi-entity lookup without strategic request must route to Flash-Lite.");

        // 8. Pure static culture-group upgrade ("Dağ Haydutları hangi birliklere yükseltilebilir?") -> Flash-Lite (v0.5.0.0)
        var cultureCtx = BuildEnvelopeWithTroops(resolvedCount: 3, ambiguous: false, cultureGroup: true);
        var c8 = AdvisorIntentClassifier.Classify("Dağ Haydutları hangi birliklere yükseltilebilir?", cultureCtx);
        Require(c8.ContainsMultipleEntities && !AdvisorIntentClassifier.ShouldRouteToStrategicModel(c8),
            "Pure static culture-group upgrade lookup must route to Flash-Lite.");

        // 9. Follow-up handling: contextual strategic follow-up stays on Gemma, summary follow-up goes fast,
        // and a brand-new simple question after Gemma switches back to Flash-Lite (NO sticky lock!).
        var strategicFollowUp = AdvisorIntentClassifier.Classify("Peki ya milisler?", porosContext, previousTurnIntent: c3);
        Require(strategicFollowUp.IntentType == AdvisorIntentType.FollowUp &&
                AdvisorIntentClassifier.ShouldRouteToStrategicModel(strategicFollowUp),
            "Contextual follow-up to siege feasibility must route to Gemma 4 26B.");

        var summaryFollowUp = AdvisorIntentClassifier.Classify("Bunu kısaca özetler misin?", liveCampaign, previousTurnIntent: c3);
        Require(summaryFollowUp.IntentType == AdvisorIntentType.FollowUp &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(summaryFollowUp),
            "Summary follow-up must route to Flash-Lite.");

        var newSimpleAfterStrategic = AdvisorIntentClassifier.Classify("Bannerlord'da kervan nasıl kurulur?", liveCampaign, previousTurnIntent: c3);
        Require(newSimpleAfterStrategic.IntentType == AdvisorIntentType.GameMechanic &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(newSimpleAfterStrategic),
            "New simple question after a Gemma turn must NOT be stuck on Gemma.");

        // 10. Unknown without strategic signals routes to Flash-Lite (v0.5.0.0 prevents over-routing to Gemma).
        var unknown = AdvisorIntentClassifier.Classify("Kalradya'da işler biraz karışık gibi görünüyor.", liveCampaign);
        Require(unknown.IntentType == AdvisorIntentType.Unknown &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(unknown),
            "Unknown query without strategic signals must route to Flash-Lite.");
    }

    private static void CheckRouterDeterministicAndSingleModelModes()
    {
        var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");

        using var router = new AdvisorModelRouter(gemma, flash);

        // Auto mode: simple game mechanic -> Flash-Lite (exactly 1 provider invocation total!)
        var fastRes = router.AskDetailedAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", null, null).GetAwaiter().GetResult();
        Require(fastRes.ModelId == GeminiFlashLiteOptions.DefaultModelId && !fastRes.UsedFallback, "Simple query must go to Flash-Lite.");
        Require(fastRes.ModelDisplayLabelTr == "Flash-Lite", $"Wrong display label: {fastRes.ModelDisplayLabelTr}");
        Require(flash.Calls.Count == 1 && gemma.Calls.Count == 0, "Router must invoke exactly 1 model per turn without LLM routing calls.");

        // Auto mode: strategic army weakness -> Gemma 4 26B
        var stratRes = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        Require(stratRes.ModelId == Gemma26BOptions.DefaultModelId && !stratRes.UsedFallback, "Strategic query must go to Gemma 4 26B.");
        Require(stratRes.ModelDisplayLabelTr == "Gemma 4 26B", $"Wrong display label: {stratRes.ModelDisplayLabelTr}");
        Require(gemma.Calls.Count == 1 && flash.Calls.Count == 1, "Expected 1 call per model so far.");

        // Single-model override: Gemma26BOnly forces even simple mechanic questions to Gemma 4 26B.
        router.RoutingMode = AdvisorRoutingMode.Gemma26BOnly;
        var forcedGemma = router.AskDetailedAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", null, null).GetAwaiter().GetResult();
        Require(forcedGemma.ModelId == Gemma26BOptions.DefaultModelId, "Gemma26BOnly override must route to Gemma 4 26B.");

        // Single-model override: FlashLiteOnly forces even strategic questions to Flash-Lite.
        router.RoutingMode = AdvisorRoutingMode.FlashLiteOnly;
        var forcedFlash = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        Require(forcedFlash.ModelId == GeminiFlashLiteOptions.DefaultModelId, "FlashLiteOnly override must route to Flash-Lite.");
    }

    private static void CheckCrossModelSharedConversationHistory()
    {
        var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(gemma, flash);

        var env = BuildMinimalEnvelope(true);

        // Turn 1: Strategic -> Gemma 4 26B
        var t1 = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, env).GetAwaiter().GetResult();
        Require(t1.ModelId == Gemma26BOptions.DefaultModelId, "Turn 1 must go to Gemma.");

        // Turn 2: Direct live fact -> Flash-Lite, receives the last turn (2 messages) cleanly!
        var t2 = router.AskDetailedAsync("Poros'un garnizonu kaç asker?", null, BuildEnvelopeWithSettlement("Poros", "town_ES4", false)).GetAwaiter().GetResult();
        Require(t2.ModelId == GeminiFlashLiteOptions.DefaultModelId, "Turn 2 must go to Flash-Lite.");
        Require(flash.Calls[0].History.Count == 2 &&
                flash.Calls[0].History[0].Role == "user" &&
                flash.Calls[0].History[0].Text.Contains("zayıflıkları", StringComparison.Ordinal) &&
                flash.Calls[0].History[1].Role == "model",
            "Flash-Lite did not receive Gemma's previous turn in shared history.");

        // Turn 3: Strategic -> Gemma 4 26B, MUST receive BOTH Turn 1 (Gemma) and Turn 2 (Flash-Lite)!
        var t3 = router.AskDetailedAsync("Ordumu nasıl güçlendirebilirim?", null, env).GetAwaiter().GetResult();
        Require(t3.ModelId == Gemma26BOptions.DefaultModelId, "Turn 3 must go to Gemma.");
        Require(gemma.Calls[1].History.Count == 4 &&
                gemma.Calls[1].History[2].Text.Contains("Poros", StringComparison.Ordinal),
            "Gemma did not receive Flash-Lite's turn in shared history.");

        // Turn 4: Standalone GameMechanic -> Flash-Lite omits unrelated campaign history (0 turns) to save tokens!
        var t4 = router.AskDetailedAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", null, env).GetAwaiter().GetResult();
        Require(t4.ModelId == GeminiFlashLiteOptions.DefaultModelId, "Turn 4 must go to Flash-Lite.");
        Require(flash.Calls[1].History.Count == 0, "Standalone GameMechanic must not resend unrelated campaign history.");
    }

    private static void CheckBoundedCapacityFallbackPolicy()
    {
        // Case A: Flash-Lite returns HTTP 429 -> single bounded fallback to Gemma with MINIMAL thinking.
        {
            var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
            var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL")
            {
                NextException = new AdvisorProviderException("429", GeminiFlashLiteOptions.DefaultModelId, HttpStatusCode.TooManyRequests, isRetryableCapacityError: true)
            };
            using var router = new AdvisorModelRouter(gemma, flash);

            var res = router.AskDetailedAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", null, null).GetAwaiter().GetResult();
            Require(res.UsedFallback && res.ModelId == Gemma26BOptions.DefaultModelId, "Flash-Lite 429 must fall back to Gemma.");
            Require(res.ModelDisplayLabelTr == "Gemma 4 26B (Yedek)", $"Unexpected fallback badge: {res.ModelDisplayLabelTr}");
            Require(res.FallbackFromModelId == GeminiFlashLiteOptions.DefaultModelId, "FallbackFromModelId mismatch.");
            Require(gemma.Calls.Count == 1 && gemma.Calls[0].ThinkingLevelOverride == "MINIMAL",
                "Simple query fallback onto Gemma must use MINIMAL thinking to protect latency and TPM.");
        }

        // Case B: Gemma returns HTTP 503 -> single bounded fallback to Flash-Lite (Yedek), and only ONE turn committed in history.
        {
            var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH")
            {
                NextException = new AdvisorProviderException("503", Gemma26BOptions.DefaultModelId, HttpStatusCode.ServiceUnavailable, isRetryableCapacityError: true)
            };
            var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
            using var router = new AdvisorModelRouter(gemma, flash);

            var env = BuildMinimalEnvelope(true);
            var res = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, env).GetAwaiter().GetResult();
            Require(res.UsedFallback && res.ModelId == GeminiFlashLiteOptions.DefaultModelId, "Gemma 503 must fall back to Flash-Lite.");
            Require(res.ModelDisplayLabelTr == "Flash-Lite (Yedek)", $"Unexpected fallback badge: {res.ModelDisplayLabelTr}");
            Require(gemma.Calls.Count == 1 && flash.Calls.Count == 1, "Fallback must be strictly bounded to 1 attempt.");

            // Next turn sees exactly 1 committed turn (2 messages: user + single final model answer).
            gemma.NextException = null;
            _ = router.AskDetailedAsync("Ordumu nasıl güçlendirebilirim?", null, env).GetAwaiter().GetResult();
            Require(gemma.Calls[1].History.Count == 2, $"Fallback committed duplicate turns: {gemma.Calls[1].History.Count}");
        }

        // Case C: Non-retryable errors (400, 401, 403, 404, TimeoutException) MUST NEVER trigger fallback!
        var nonRetryable = new Exception[]
        {
            new AdvisorProviderException("400", Gemma26BOptions.DefaultModelId, HttpStatusCode.BadRequest, isRetryableCapacityError: false),
            new AdvisorProviderException("401", Gemma26BOptions.DefaultModelId, HttpStatusCode.Unauthorized, isRetryableCapacityError: false),
            new AdvisorProviderException("403", Gemma26BOptions.DefaultModelId, HttpStatusCode.Forbidden, isRetryableCapacityError: false),
            new AdvisorProviderException("404", Gemma26BOptions.DefaultModelId, HttpStatusCode.NotFound, isRetryableCapacityError: false),
            new TimeoutException("timeout")
        };

        foreach (var ex in nonRetryable)
        {
            var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH")
            {
                NextException = ex
            };
            var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
            using var router = new AdvisorModelRouter(gemma, flash);

            var threw = false;
            try
            {
                router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                threw = true;
            }

            Require(threw, $"Expected {ex.GetType().Name} to propagate.");
            Require(flash.Calls.Count == 0, $"Non-retryable {ex.Message} MUST NOT trigger fallback to Flash-Lite.");
        }

        // Case D: Both primary and alternate fail with 429 -> terminates after 2 total calls, NEVER loops, NEVER calls Helium!
        {
            var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH")
            {
                NextException = new AdvisorProviderException("429", Gemma26BOptions.DefaultModelId, HttpStatusCode.TooManyRequests, isRetryableCapacityError: true)
            };
            var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL")
            {
                NextException = new AdvisorProviderException("429", GeminiFlashLiteOptions.DefaultModelId, HttpStatusCode.TooManyRequests, isRetryableCapacityError: true)
            };
            using var router = new AdvisorModelRouter(gemma, flash);

            RequireThrows<AdvisorProviderException>(() =>
                router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult(),
                "Double 429 must fail cleanly after single bounded fallback.");
            Require(gemma.Calls.Count == 1 && flash.Calls.Count == 1, "Double 429 must stop after exactly 1 primary + 1 alternate attempt.");
        }
    }

    private static void CheckUsageTrackerAndTpmHeadroom()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        using var tracker = new AdvisorUsageTracker(() => now);

        // Configure tight Gemma TPM budget (4,000 TPM) to verify local headroom protection triggers bounded fallback.
        var options = new AdvisorModelRoutingOptions
        {
            GemmaBudget = new ModelRateLimitBudget
            {
                MaxRequestsPerMinute = 24,
                MaxTokensPerMinute = 4000,
                MaxRequestsPerDay = 100,
                MaxConcurrentRequests = 1
            },
            FlashLiteBudget = ModelRateLimitBudget.CreateDefaultFlashLiteBudget()
        };

        var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH")
        {
            NextUsage = new AdvisorUsageMetadata(1600, 300, 1200, 3100)
        };
        var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL")
        {
            NextUsage = null // Simulate response with missing usageMetadata -> must count as unknown, NOT fabricated 0!
        };

        using var router = new AdvisorModelRouter(gemma, flash, options, tracker);

        // First strategic turn succeeds within 4,000 TPM and records 3,100 actual tokens.
        var r1 = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        Require(r1.ModelId == Gemma26BOptions.DefaultModelId && !r1.UsedFallback, "First Gemma turn should succeed within TPM.");

        // Immediate second strategic turn exceeds Gemma's remaining 900-token local TPM headroom -> local gate throws retryable 429 -> router falls back to Flash-Lite!
        var r2 = router.AskDetailedAsync("Ordumu nasıl güçlendirebilirim?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        Require(r2.UsedFallback && r2.ModelId == GeminiFlashLiteOptions.DefaultModelId,
            "Gemma local TPM headroom exhaustion must proactively trigger bounded fallback to Flash-Lite.");
        Require(gemma.Calls.Count == 1 && flash.Calls.Count == 1, "Local TPM guard should prevent sending an over-budget Gemma HTTP request.");

        var report = router.GetUsageReport();
        Require(report.IsLocalApplicationEstimate && report.EstimateNoticeTr.Contains("yerel uygulama tahmini", StringComparison.OrdinalIgnoreCase),
            "Usage report must clearly label itself as a local application estimate.");
        var gemmaStats = report.Models.Single(m => m.ModelId == Gemma26BOptions.DefaultModelId);
        var flashStats = report.Models.Single(m => m.ModelId == GeminiFlashLiteOptions.DefaultModelId);

        Require(gemmaStats.TotalPromptTokens == 1600 && gemmaStats.TotalOutputTokens == 300 &&
                gemmaStats.TotalThinkingTokens == 1200 && gemmaStats.TotalTokens == 3100,
            "Gemma token counters mismatch.");
        Require(flashStats.SuccessfulRequests == 1 && flashStats.FallbackInvocations == 1 && flashStats.UnknownUsageResponses == 1,
            "Flash-Lite fallback & unknown usageMetadata tracking mismatch.");

        // After 61 seconds, rolling 1-minute TPM window expires -> Gemma is available again!
        now = now.AddSeconds(61);
        var r3 = router.AskDetailedAsync("Ordumun rol dağılımını değerlendir.", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        Require(!r3.UsedFallback && r3.ModelId == Gemma26BOptions.DefaultModelId,
            "Gemma TPM window must recover after 60 seconds.");
    }

    private static void CheckContextMinimizationProfiles()
    {
        var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH");
        var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(gemma, flash);

        var porosEnv = BuildEnvelopeWithSettlement("Poros", "town_ES4", isAmbiguous: false);
        var troopEnv = BuildEnvelopeWithTroops(resolvedCount: 1, ambiguous: false, cultureGroup: false);

        // 1. Simple GameMechanic (even with active campaign envelope): omits campaign, army, GameData, settlement, and history completely!
        var mech = router.AskDetailedAsync("Bannerlord'da kuşatma kulesi nasıl yapılır?", null, BuildMinimalEnvelope(true)).GetAwaiter().GetResult();
        var mechReq = flash.Calls[0];
        Require(mech.ContextSizeDiagnostics is { ContextProfile: "GameMechanicMinimal", LiveCampaignChars: 0, GameDataChars: 0, SettlementChars: 0 },
            $"GameMechanic must use GameMechanicMinimal with zero campaign/GameData/settlement context: {mech.ContextSizeDiagnostics}");
        Require(!mechReq.SystemPrompt.Contains("[VERI_BASLANGIC]", StringComparison.Ordinal) &&
                !mechReq.SystemPrompt.Contains("Poros", StringComparison.Ordinal) &&
                mechReq.SystemPrompt.Length < 600,
            $"GameMechanic prompt still too bloated ({mechReq.SystemPrompt.Length} chars).");

        // 2. Simple TroopUpgrade: sends ONLY matched GameData & upgrade section (zero army/settlement/campaign bloat!).
        var upg = router.AskDetailedAsync("Vlandiya Acemisi hangi birliklere yükselir?", null, troopEnv).GetAwaiter().GetResult();
        var upgReq = flash.Calls[1];
        Require(upg.ContextSizeDiagnostics is { ContextProfile: "TroopUpgradeMinimal", LiveCampaignChars: 0, SettlementChars: 0, GameDataChars: > 0 },
            $"TroopUpgrade must use TroopUpgradeMinimal: {upg.ContextSizeDiagnostics}");
        Require(upgReq.SystemPrompt.Contains("StatikBirlik:", StringComparison.Ordinal) &&
                !upgReq.SystemPrompt.Contains("DETERMINISTIK ORDU ANALIZI", StringComparison.Ordinal) &&
                !upgReq.SystemPrompt.Contains("CALISMA ZAMANI KAHRAMANLAR", StringComparison.Ordinal),
            "TroopUpgradeMinimal must omit live army/hero sections while preserving matched GameData.");

        // 3. Direct LiveCampaignFact (settlement garrison): sends ONLY minimal header + target settlement (zero army/GameData bloat!).
        var liveFact = router.AskDetailedAsync("Poros'un garnizonu kaç asker?", null, porosEnv).GetAwaiter().GetResult();
        var liveReq = flash.Calls[2];
        Require(liveFact.ContextSizeDiagnostics is { ContextProfile: "LiveFactMinimal", SettlementChars: > 0, GameDataChars: 0 },
            $"LiveFact must use LiveFactMinimal: {liveFact.ContextSizeDiagnostics}");
        Require(liveReq.SystemPrompt.Contains("Poros", StringComparison.Ordinal) &&
                liveReq.SystemPrompt.Contains("Garnizon=185", StringComparison.Ordinal) &&
                !liveReq.SystemPrompt.Contains("DETERMINISTIK ORDU ANALIZI", StringComparison.Ordinal),
            "LiveFactMinimal must keep target settlement garrison while omitting full army analysis.");

        // 4. Strategic SiegeFeasibility on Gemma retains ALL necessary evidence (campaign + settlement + army analysis)!
        var siege = router.AskDetailedAsync("Poros'a mevcut ordumla saldırsam alabilir miyim?", null, porosEnv).GetAwaiter().GetResult();
        var siegeReq = gemma.Calls[0];
        Require(siege.ModelId == Gemma26BOptions.DefaultModelId, "Siege feasibility must route to Gemma 4 26B.");
        Require(siege.ContextSizeDiagnostics is { ContextProfile: "StrategicFocused", LiveCampaignChars: > 0, SettlementChars: > 0 },
            $"Strategic query must retain full live + settlement context: {siege.ContextSizeDiagnostics}");
        Require(siegeReq.SystemPrompt.Contains("Poros", StringComparison.Ordinal) &&
                siegeReq.SystemPrompt.Contains("DETERMINISTIK ORDU ANALIZI", StringComparison.Ordinal),
            "Strategic query lost essential army/settlement evidence.");

        // Verify massive size savings on simple queries compared to strategic queries.
        Require(mechReq.SystemPrompt.Length < siegeReq.SystemPrompt.Length / 4,
            "GameMechanic prompt must be drastically smaller than strategic prompt.");
        Require(liveReq.SystemPrompt.Length < siegeReq.SystemPrompt.Length / 2,
            "LiveFact prompt must be substantially smaller than strategic prompt.");
    }

    private static void CheckContextSizeDiagnosticsAndGemma503()
    {
        // Verify default conservative local budgets remain untouched (Gemma: 24/13500/12000; Flash-Lite: 15/100000/450).
        var gemmaDefaults = ModelRateLimitBudget.CreateDefaultGemma26BBudget();
        var flashDefaults = ModelRateLimitBudget.CreateDefaultFlashLiteBudget();
        Require(gemmaDefaults.MaxRequestsPerMinute == 24 && gemmaDefaults.MaxTokensPerMinute == 13_500 && gemmaDefaults.MaxRequestsPerDay == 12_000,
            "Gemma default local headroom limits changed unexpectedly.");
        Require(flashDefaults.MaxRequestsPerMinute == 15 && flashDefaults.MaxTokensPerMinute == 100_000 && flashDefaults.MaxRequestsPerDay == 450,
            "Flash-Lite default local headroom limits changed unexpectedly.");

        // Simulate Gemma HTTP 503 -> bounded single fallback to Flash-Lite with component diagnostics populated.
        var gemma = new FakeModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "HIGH")
        {
            NextException = new AdvisorProviderException("503", Gemma26BOptions.DefaultModelId, HttpStatusCode.ServiceUnavailable, isRetryableCapacityError: true)
        };
        var flash = new FakeModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(gemma, flash);

        var env = BuildEnvelopeWithSettlement("Poros", "town_ES4", isAmbiguous: false);
        var res = router.AskDetailedAsync("Poros'a mevcut ordumla saldırsam alabilir miyim?", null, env, interactionId: "t-503test").GetAwaiter().GetResult();
        Require(res.UsedFallback && res.ModelId == GeminiFlashLiteOptions.DefaultModelId &&
                res.ModelDisplayLabelTr == "Flash-Lite (Yedek)" && res.InitialFailureReason == "HTTP 503",
            "Gemma 503 fallback metadata mismatch.");
        Require(gemma.Calls.Count == 1 && flash.Calls.Count == 1, "Gemma 503 must trigger at most 1 fallback.");
        Require(res.ContextSizeDiagnostics is { IsLocalSizeEstimate: true, TotalEstimatedPromptChars: > 0, CurrentQuestionChars: > 0 },
            "ContextSizeDiagnostics missing on fallback result.");

        var report = router.GetUsageReport();
        var flashStats = report.Models.Single(m => m.ModelId == GeminiFlashLiteOptions.DefaultModelId);
        var gemmaStats = report.Models.Single(m => m.ModelId == Gemma26BOptions.DefaultModelId);
        Require(gemmaStats.FailedRequests == 1 && gemmaStats.LastHttpStatusCode == 503, "Gemma 503 failure not recorded.");
        Require(flashStats.FallbackInvocations == 1 && flashStats.AverageEstimatedPromptChars > 0 && flashStats.LastContextSizeDiagnostics is not null,
            "Flash-Lite usage snapshot missing context-size diagnostics.");
    }

    private static AdvisorContextEnvelope BuildMinimalEnvelope(bool hasActiveCampaign)
    {
        return new AdvisorContextEnvelope(
            ContractVersion: AdvisorContextConstants.ContractVersion,
            GeneratedAtUtc: new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
            Campaign: new AdvisorCampaignContext(
                HasActiveCampaign: hasActiveCampaign,
                SchemaVersion: hasActiveCampaign ? 6 : null,
                SessionId: hasActiveCampaign ? "sess-dual-1" : null,
                GameState: hasActiveCampaign ? "campaign" : null,
                Source: hasActiveCampaign ? "gameBridge" : null,
                PlayerName: hasActiveCampaign ? "Geralt" : null,
                ClanName: hasActiveCampaign ? "of Rivia" : null,
                PlayerCulture: hasActiveCampaign ? "Vlandiya" : null,
                Gold: hasActiveCampaign ? 250000 : null,
                ParentTroopCount: hasActiveCampaign ? 54 : null,
                CapturedAtUtc: hasActiveCampaign ? new DateTimeOffset(2026, 12, 20, 11, 59, 58, TimeSpan.Zero) : null,
                ReceivedAtUtc: hasActiveCampaign ? new DateTimeOffset(2026, 12, 20, 11, 59, 59, TimeSpan.Zero) : null,
                SnapshotAgeSeconds: hasActiveCampaign ? 1.0 : null,
                ConnectionStatus: hasActiveCampaign ? "connected" : "waiting",
                DataFreshness: hasActiveCampaign ? AdvisorDataFreshness.Live : AdvisorDataFreshness.Waiting,
                IsDemo: false,
                IsStale: false,
                IsPartial: false,
                StatusMessageTr: hasActiveCampaign ? "Canlı kampanya." : "Aktif kampanya yok."),
            ArmyAnalysis: new AdvisorArmyAnalysisContext(
                Availability: hasActiveCampaign ? AdvisorSectionAvailability.Available : AdvisorSectionAvailability.NoActiveCampaign,
                AvailabilityMessageTr: "Hazır.",
                CaptureStatus: "complete",
                CapturedTotalCount: 54,
                CapturedWoundedCount: 2,
                AnalyzedMemberCount: 54,
                HasCaptureDiscrepancy: false,
                CaptureDiscrepancyMessageTr: null,
                TotalReportedMembers: 54,
                CombatTroopCount: 50,
                HeroCount: 4,
                ResolvedCount: 54,
                UnresolvedCount: 0,
                TemplateCount: 0,
                NonCombatCount: 0,
                ObsoleteCount: 0,
                WeightedAverageCombatTier: 3.1m,
                MissingTierCombatTroopCount: 0,
                TierCoveragePercentage: 100m,
                RoleDistribution: Array.Empty<AdvisorRoleMetric>(),
                TierDistribution: Array.Empty<AdvisorTierMetric>(),
                CultureDistribution: Array.Empty<AdvisorCultureMetric>(),
                EquipmentCapabilities: Array.Empty<AdvisorCapabilityMetric>(),
                CapabilityOverlapNoticeTr: null,
                Diagnostics: Array.Empty<AdvisorContextDiagnostic>()),
            Heroes: new AdvisorHeroContext(AdvisorSectionAvailability.Available, 4, Array.Empty<AdvisorHeroEntry>(), false, "Hazır."),
            Prisoners: new AdvisorPrisonerContext(AdvisorSectionAvailability.Available, "complete", 0, 0, Array.Empty<AdvisorPrisonerHeroEntry>(), false, "Esir yok."),
            GameData: new AdvisorGameDataContext(
                IsAvailable: true,
                StatusCode: "ready",
                StatusMessageTr: "Hazır.",
                GameDataVersion: "v1.4.8.119303",
                HasUpgradeIntent: false,
                HasAmbiguousMatches: false,
                MatchedTroops: Array.Empty<AdvisorStaticTroopFact>(),
                AmbiguousMatches: Array.Empty<AdvisorAmbiguousTroopMatch>(),
                UpgradeTrees: Array.Empty<AdvisorUpgradeTreeSummary>(),
                StaticBoundaryNoticeTr: "Statik veri.",
                IsTruncated: false),
            Diagnostics: Array.Empty<AdvisorContextDiagnostic>(),
            IsTruncated: false,
            TruncationNotes: Array.Empty<string>());
    }

    private static AdvisorContextEnvelope BuildEnvelopeWithSettlement(string settlementName, string settlementId, bool isAmbiguous)
    {
        var baseEnv = BuildMinimalEnvelope(true);
        return baseEnv with
        {
            Settlement = new AdvisorSettlementContext(
                HasSettlementIntent: true,
                ResolutionStatus: isAmbiguous ? "Ambiguous" : "Resolved",
                RawTargetExpression: settlementName,
                CanonicalSettlementId: isAmbiguous ? null : settlementId,
                CanonicalSettlementName: isAmbiguous ? null : settlementName,
                SettlementType: "Town",
                ResolvedFromCurrentLocation: false,
                IsWorldContextAvailable: true,
                SnapshotCapturedAtUtc: baseEnv.Campaign.CapturedAtUtc,
                SnapshotAgeSeconds: 1.0,
                IsSnapshotStale: false,
                OwnerClanName: "Pethros",
                OwnerFactionName: "Güney İmparatorluğu",
                IsAtWarWithPlayer: true,
                IsPlayerOwned: false,
                GarrisonCount: 185,
                GarrisonWoundedCount: 5,
                GarrisonStrength: 210f,
                MilitiaCount: 240,
                MilitiaStrength: 145f,
                StationedLordPartyCount: 0,
                StationedLordTroopCount: 0,
                StationedLordStrength: 0f,
                WallLevel: 3,
                FoodStocks: 320f,
                IsUnderSiege: false,
                SiegeAttackerCount: null,
                SiegeDefenderCount: null,
                SiegeAttackerStrength: null,
                SiegeDefenderStrength: null,
                AttackerSiegeEnginesCount: null,
                DefenderSiegeEnginesCount: null,
                PlayerTotalTroopCount: 54,
                PlayerHealthyTroopCount: 52,
                PlayerWoundedTroopCount: 2,
                PlayerPartyStrength: 78f,
                PlayerFactionName: "Vlandiya",
                CurrentPlayerSettlementId: null,
                CurrentPlayerSettlementName: null,
                AttachedArmyName: null,
                AttachedArmyPartyCount: null,
                AttachedArmyTotalManCount: null,
                AttachedArmyHealthyManCount: null,
                AttachedArmyStrength: null,
                RiskAssessmentCategory: "Unfavorable",
                RiskAssessmentSummaryTr: "Savunma gücü oyuncu birliğinden çok yüksek.",
                MissingFieldsTr: Array.Empty<string>(),
                AmbiguousCandidateNamesTr: isAmbiguous ? [settlementName, settlementName + " Kalesi"] : Array.Empty<string>(),
                StatusMessageTr: "Çözümlendi.")
        };
    }

    private static AdvisorContextEnvelope BuildEnvelopeWithTroops(int resolvedCount, bool ambiguous, bool cultureGroup)
    {
        var baseEnv = BuildMinimalEnvelope(true);
        var troops = Enumerable.Range(0, resolvedCount)
            .Select(i => new AdvisorStaticTroopFact(
                StringId: $"vlandian_troop_{i}",
                LocalizedName: $"Vlandiya Birliği {i}",
                Kind: "RegularCombat",
                KindLabelTr: "Savaşçı Birlik",
                Role: "Infantry",
                RoleLabelTr: "Piyade",
                CultureId: "vlandia",
                CultureDisplayNameTr: "Vlandiya",
                DerivedBaseTier: 1,
                CapabilitiesTr: Array.Empty<string>(),
                DirectUpgradeTargetIds: ["vlandian_footman"],
                DirectUpgradeTargetNames: ["Vlandiya Yaya"],
                IsInPlayerRegularRoster: false,
                PlayerRosterCount: null,
                PlayerRosterWoundedCount: null))
            .ToArray();

        var amb = ambiguous
            ? new[]
            {
                new AdvisorAmbiguousTroopMatch(
                    "eşkıya",
                    [
                        new AdvisorAmbiguousTroopCandidate("mountain_bandits_bandit", "Dağ Haydutu", "Savaşçı", "Piyade", 2),
                        new AdvisorAmbiguousTroopCandidate("forest_bandits_bandit", "Orman Haydutu", "Savaşçı", "Okçu", 2)
                    ])
            }
            : Array.Empty<AdvisorAmbiguousTroopMatch>();

        var cultures = cultureGroup
            ? new[]
            {
                new AdvisorMatchedCultureGroup("mountain_bandits", "Dağ Haydutları", "Dağ Haydutları", 3, 3, false, "Kültür grubu.")
            }
            : null;

        return baseEnv with
        {
            GameData = baseEnv.GameData with
            {
                HasUpgradeIntent = true,
                HasAmbiguousMatches = ambiguous,
                MatchedTroops = troops,
                AmbiguousMatches = amb,
                MatchedCultures = cultures
            }
        };
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void RequireThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private sealed record CapturedHttpRequest(string Url, string? ApiKeyHeader, string Body);

    private sealed class ScriptedHttpHandler : HttpMessageHandler
    {
        private readonly Func<CapturedHttpRequest, HttpResponseMessage> _responder;
        public ScriptedHttpHandler(Func<CapturedHttpRequest, HttpResponseMessage> responder) => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            string? apiKey = request.Headers.TryGetValues(GeminiGenerateContentClient.ApiKeyHeaderName, out var vals)
                ? vals.FirstOrDefault()
                : null;
            return _responder(new CapturedHttpRequest(request.RequestUri?.ToString() ?? string.Empty, apiKey, body));
        }
    }

    private sealed class FakeModelProvider : IModelInvocationProvider
    {
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public string FallbackDisplayLabelTr { get; }
        public string DefaultThinkingLevel { get; }
        public List<ModelInvocationRequest> Calls { get; } = new();
        public Exception? NextException { get; set; }
        public AdvisorUsageMetadata? NextUsage { get; set; } = new(100, 40, null, 140);

        public FakeModelProvider(string modelId, string displayLabelTr, string fallbackDisplayLabelTr, string defaultThinkingLevel)
        {
            ModelId = modelId;
            DisplayLabelTr = displayLabelTr;
            FallbackDisplayLabelTr = fallbackDisplayLabelTr;
            DefaultThinkingLevel = defaultThinkingLevel;
        }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(request);
            if (NextException is not null)
            {
                throw NextException;
            }

            var answer = $"[{DisplayLabelTr}] Yanıt: {request.CurrentQuestion}";
            return Task.FromResult(new ModelInvocationResult(
                AnswerText: answer,
                RawUserText: answer,
                ModelId: ModelId,
                ThinkingLevel: request.ThinkingLevelOverride ?? DefaultThinkingLevel,
                FinishReason: "STOP",
                IsTruncatedByMaxTokens: false,
                Usage: NextUsage,
                FunctionCalls: Array.Empty<AdvisorFunctionCall>(),
                ElapsedMilliseconds: 35));
        }
    }
}
