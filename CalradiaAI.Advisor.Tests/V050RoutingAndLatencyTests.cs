using System.Net;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;

internal static class V050RoutingAndLatencyTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("v0.5.0.0 Routing Matrix (30+ sorular): Flash-Lite vs Gemma ayrımı, belirsizlik, savaş/yükseltme/esir ve yapışkan olmayan geçiş", Check30PlusQuestionRoutingMatrix);
        yield return ("v0.5.0.0 Gemma Latency Optimization: varsayılan MINIMAL düşünme, yalnızca savaş/krallık/kuşatma/görselde HIGH, ve gecikme telemetrisi", CheckGemmaThinkingPolicyAndLatencyTelemetry);
        yield return ("v0.5.0.0 Odaklı bağlam profilleri (PartyUpgrade/Prisoner/Battle Minimal vs Strategic) ve Helium yasağı", CheckFocusedContextProfilesAndNoHeliumFallback);
    }

    private static void Check30PlusQuestionRoutingMatrix()
    {
        var liveCampaign = BuildRichV8Envelope(hasActiveBattle: true);
        var singleTroop = BuildEnvelopeWithTroops(1, ambiguous: false, cultureGroup: false);
        var multiTroop = BuildEnvelopeWithTroops(2, ambiguous: false, cultureGroup: false);
        var ambigTroop = BuildEnvelopeWithTroops(1, ambiguous: true, cultureGroup: false);
        var cultureTroop = BuildEnvelopeWithTroops(3, ambiguous: false, cultureGroup: true);
        var porosCtx = BuildEnvelopeWithSettlement("Poros", "town_ES4");

        // 18 Flash-Lite cases
        var flashLiteCases = new (string Question, AdvisorContextEnvelope? Context, AdvisorIntentType ExpectedIntent)[]
        {
            ("Kalkan Duvarı nedir?", liveCampaign, AdvisorIntentType.GameMechanic),
            ("Bannerlord'da kuşatma kulesi nasıl yapılır?", liveCampaign, AdvisorIntentType.GameMechanic),
            ("Ün nasıl kazanılır?", liveCampaign, AdvisorIntentType.GameMechanic),
            ("Kervan nasıl kurulur?", liveCampaign, AdvisorIntentType.GameMechanic),
            ("Demircilik nasıl gelişir?", liveCampaign, AdvisorIntentType.GameMechanic),
            ("Vlandiya Acemisi hangi birliklere yükselir?", singleTroop, AdvisorIntentType.TroopUpgrade),
            ("Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?", ambigTroop, AdvisorIntentType.TroopUpgrade),
            ("Dağ Haydutları hangi birliklere yükseltilebilir?", cultureTroop, AdvisorIntentType.TroopUpgrade),
            ("İmparatorluk Lejyoneri ve Batanya Fian Şampiyonu hangi birliklerden gelir?", multiTroop, AdvisorIntentType.TroopUpgrade),
            ("Kaç altınım var?", liveCampaign, AdvisorIntentType.LiveCampaignFact),
            ("Poros'un garnizonu kaç asker?", porosCtx, AdvisorIntentType.LiveCampaignFact),
            ("Şu an hangi askerlerimi yükseltebilirim?", liveCampaign, AdvisorIntentType.PartyUpgradeAvailability),
            ("Yükseltmeye hazır askerim var mı?", liveCampaign, AdvisorIntentType.PartyUpgradeAvailability),
            ("Hangi esirler şu an orduma katılabilir?", liveCampaign, AdvisorIntentType.PrisonerRecruitment),
            ("Kaç esir hemen katılmaya hazır?", liveCampaign, AdvisorIntentType.PrisonerRecruitment),
            ("Şu an sahada kaç askerim var?", liveCampaign, AdvisorIntentType.BattleTacticalAnalysis),
            ("Düşmanın sahada kaç askeri kaldı?", liveCampaign, AdvisorIntentType.BattleTacticalAnalysis),
            ("Bugün hava güzel görünüyor.", liveCampaign, AdvisorIntentType.Unknown)
        };

        foreach (var (q, ctx, expectedIntent) in flashLiteCases)
        {
            var c = AdvisorIntentClassifier.Classify(q, ctx);
            Require(!AdvisorIntentClassifier.ShouldRouteToStrategicModel(c),
                $"Expected Flash-Lite for '{q}', got Gemma (Intent={c.IntentType}, Reason={c.RoutingReason}).");
            Require(c.IntentType == expectedIntent,
                $"Intent mismatch for '{q}': expected {expectedIntent}, got {c.IntentType}.");
        }

        // 13 Gemma 4 26B strategic cases
        var gemmaCases = new (string Question, AdvisorContextEnvelope? Context, AdvisorIntentType ExpectedIntent, bool ExpectHighThinking)[]
        {
            ("Ordumun dengesi için önce hangi askerleri yükseltmeliyim?", liveCampaign, AdvisorIntentType.PartyUpgradeAvailability, false),
            ("Yükseltme önceliğim ne olmalı?", liveCampaign, AdvisorIntentType.PartyUpgradeAvailability, false),
            ("Piyade eksiğim için hangi esirleri orduma almalıyım?", liveCampaign, AdvisorIntentType.PrisonerRecruitment, false),
            ("Hangi esirleri alıp hangilerini bekletmeliyim?", liveCampaign, AdvisorIntentType.PrisonerRecruitment, false),
            ("Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?", liveCampaign, AdvisorIntentType.BattleTacticalAnalysis, true),
            ("Düşman atlı okçularına karşı hangi taktiği uygulamalıyım?", liveCampaign, AdvisorIntentType.BattleTacticalAnalysis, true),
            ("Şu an hücum mu etmeliyim yoksa savunmada mı kalmalıyım?", liveCampaign, AdvisorIntentType.BattleTacticalAnalysis, true),
            ("Lageta şehrine saldırmalı mıyım?", BuildEnvelopeWithSettlement("Lageta", "town_EW2"), AdvisorIntentType.SiegeFeasibility, true),
            ("Poros'a mevcut ordumla saldırsam alabilir miyim?", porosCtx, AdvisorIntentType.SiegeFeasibility, true),
            ("Batı İmparatorluğu'na savaş açmalı mıyım?", liveCampaign, AdvisorIntentType.KingdomWarDecision, true),
            ("Kuzait ile barış yapmalı mıyız?", liveCampaign, AdvisorIntentType.KingdomWarDecision, true),
            ("Ordumun en büyük zayıflıkları neler?", liveCampaign, AdvisorIntentType.ArmyAnalysis, false),
            ("Vlandiya birlik ağacını incele ve hangi askerleri orduma katmam gerektiğini söyle.", liveCampaign, AdvisorIntentType.MultiEntityAnalysis, false)
        };

        foreach (var (q, ctx, expectedIntent, expectHigh) in gemmaCases)
        {
            var c = AdvisorIntentClassifier.Classify(q, ctx);
            Require(AdvisorIntentClassifier.ShouldRouteToStrategicModel(c),
                $"Expected Gemma for '{q}', got Flash-Lite (Intent={c.IntentType}, Reason={c.RoutingReason}).");
            Require(c.IntentType == expectedIntent,
                $"Intent mismatch for '{q}': expected {expectedIntent}, got {c.IntentType}.");
            var high = AdvisorIntentClassifier.ShouldUseHighGemmaThinking(c, hasScreenshot: false);
            Require(high == expectHigh,
                $"Thinking policy mismatch for '{q}': expected High={expectHigh}, got High={high}.");
        }

        // Non-sticky turn transition: "Kalkan Duvarı nedir?" right after a Gemma BattleTacticalAnalysis turn MUST switch to Flash-Lite!
        var battleTurn = AdvisorIntentClassifier.Classify("Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?", liveCampaign);
        Require(AdvisorIntentClassifier.ShouldRouteToStrategicModel(battleTurn), "Battle turn must be Gemma.");
        var nextSimple = AdvisorIntentClassifier.Classify("Kalkan Duvarı nedir?", liveCampaign, previousTurnIntent: battleTurn);
        Require(nextSimple.IntentType == AdvisorIntentType.GameMechanic &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(nextSimple),
            "Simple terminology question immediately after a Gemma battle turn must switch cleanly to Flash-Lite.");

        // Summary follow-up after battle turn -> Flash-Lite
        var summaryTurn = AdvisorIntentClassifier.Classify("Kısaca özetler misin?", liveCampaign, previousTurnIntent: battleTurn);
        Require(summaryTurn.IntentType == AdvisorIntentType.FollowUp &&
                !AdvisorIntentClassifier.ShouldRouteToStrategicModel(summaryTurn),
            "Summary follow-up after Gemma battle turn must route to Flash-Lite.");

        // Contextual tactical follow-up after battle turn -> Gemma
        var tacticalFollowUp = AdvisorIntentClassifier.Classify("Peki ya okçular?", liveCampaign, previousTurnIntent: battleTurn);
        Require(tacticalFollowUp.IntentType == AdvisorIntentType.FollowUp &&
                AdvisorIntentClassifier.ShouldRouteToStrategicModel(tacticalFollowUp),
            "Contextual tactical follow-up after battle turn must stay on Gemma.");
    }

    private static void CheckGemmaThinkingPolicyAndLatencyTelemetry()
    {
        var gemma = new RecordingModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, Gemma26BOptions.DefaultMinimalThinkingLevel);
        var flash = new RecordingModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL");
        using var router = new AdvisorModelRouter(gemma, flash);

        var env = BuildRichV8Envelope(hasActiveBattle: true);

        // 1. Standard strategic Gemma turn (ArmyAnalysis) -> MINIMAL thinking!
        var armyRes = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", null, env).GetAwaiter().GetResult();
        Require(armyRes.ModelId == Gemma26BOptions.DefaultModelId, "ArmyAnalysis must route to Gemma.");
        Require(armyRes.ThinkingLevel == "MINIMAL" && gemma.LastThinkingOverride == "MINIMAL",
            $"Standard Gemma strategic turn must use MINIMAL thinking, got {armyRes.ThinkingLevel}.");
        Require(armyRes.LatencyTelemetry is not null &&
                armyRes.LatencyTelemetry.TotalElapsedMilliseconds >= 0 &&
                armyRes.LatencyTelemetry.ProviderRequestMilliseconds >= 0 &&
                armyRes.ThinkingLevel == "MINIMAL",
            "Latency telemetry missing on ArmyAnalysis turn.");

        // 2. Complex BattleTacticalAnalysis -> HIGH thinking!
        var battleRes = router.AskDetailedAsync("Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?", null, env).GetAwaiter().GetResult();
        Require(battleRes.ModelId == Gemma26BOptions.DefaultModelId, "BattleTacticalAnalysis must route to Gemma.");
        Require(battleRes.ThinkingLevel == "HIGH" && gemma.LastThinkingOverride == "HIGH",
            $"Active battle tactical strategy must escalate Gemma to HIGH thinking, got {battleRes.ThinkingLevel}.");
        Require(battleRes.LatencyTelemetry is not null && battleRes.ThinkingLevel == "HIGH",
            "Latency telemetry must accompany HIGH thinking turn.");

        // 3. Screenshot turn -> HIGH thinking!
        var shotRes = router.AskDetailedAsync("Ordumun en büyük zayıflıkları neler?", new byte[] { 1, 2, 3 }, env).GetAwaiter().GetResult();
        Require(shotRes.ModelId == Gemma26BOptions.DefaultModelId && shotRes.ThinkingLevel == "HIGH",
            "Screenshot turn must use Gemma HIGH thinking.");

        // 4. Factual party upgrade list -> Flash-Lite MINIMAL!
        var upgFact = router.AskDetailedAsync("Şu an hangi askerlerimi yükseltebilirim?", null, env).GetAwaiter().GetResult();
        Require(upgFact.ModelId == GeminiFlashLiteOptions.DefaultModelId && upgFact.ThinkingLevel == "MINIMAL",
            "Factual upgrade list must route to Flash-Lite MINIMAL.");
    }

    private static void CheckFocusedContextProfilesAndNoHeliumFallback()
    {
        var env = BuildRichV8Envelope(hasActiveBattle: true);

        // PartyUpgradeMinimal includes upgrades and omits unrelated battle/prisoner/kingdom details
        var upgIntent = AdvisorIntentClassifier.Classify("Şu an hangi askerlerimi yükseltebilirim?", env);
        var upgMin = AdvisorPromptBuilder.BuildForIntent(env, upgIntent, hasScreenshot: false);
        Require(upgMin.Breakdown?.ContextProfile == "PartyUpgradeMinimal" &&
                upgMin.ContextBlock.Contains("CANLI BIRLIK YUKSELTME UYGUNLUGU", StringComparison.Ordinal) &&
                !upgMin.ContextBlock.Contains("CANLI MUHAREBE", StringComparison.Ordinal) &&
                !upgMin.ContextBlock.Contains("CANLI ESIR KATILIM", StringComparison.Ordinal),
            "PartyUpgradeMinimal must focus on upgrades and omit unrelated battle/prisoner blocks.");

        // BattleStrategicFocused includes battle block and campaign vs deployed separation rules
        var batIntent = AdvisorIntentClassifier.Classify("Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?", env);
        var batStrat = AdvisorPromptBuilder.BuildForIntent(env, batIntent, hasScreenshot: false);
        Require(batStrat.Breakdown?.ContextProfile == "BattleStrategicFocused" &&
                batStrat.ContextBlock.Contains("CANLI MUHAREBE", StringComparison.Ordinal) &&
                batStrat.ContextBlock.Contains("GuncelSeferToplam=82", StringComparison.Ordinal) &&
                batStrat.ContextBlock.Contains("AktifSahada=54", StringComparison.Ordinal),
            "BattleStrategicFocused must include live battlefield counts distinctly from campaign totals.");

        // PrisonerRecruitmentMinimal includes prisoner recruitment and omits battle
        var prisIntent = AdvisorIntentClassifier.Classify("Hangi esirler şu an orduma katılabilir?", env);
        var prisMin = AdvisorPromptBuilder.BuildForIntent(env, prisIntent, hasScreenshot: false);
        Require(prisMin.Breakdown?.ContextProfile == "PrisonerRecruitmentMinimal" &&
                prisMin.ContextBlock.Contains("CANLI ESIR KATILIM UYGUNLUGU", StringComparison.Ordinal) &&
                !prisMin.ContextBlock.Contains("CANLI MUHAREBE", StringComparison.Ordinal),
            "PrisonerRecruitmentMinimal must focus on prisoner recruitment.");

        // Double 503 fails cleanly without ever invoking dormant gemini-helium
        var gemmaFail = new RecordingModelProvider(Gemma26BOptions.DefaultModelId, Gemma26BAdvisor.LabelTr, Gemma26BAdvisor.FallbackLabelTr, "MINIMAL")
        {
            NextException = new AdvisorProviderException("503", Gemma26BOptions.DefaultModelId, HttpStatusCode.ServiceUnavailable, isRetryableCapacityError: true)
        };
        var flashFail = new RecordingModelProvider(GeminiFlashLiteOptions.DefaultModelId, GeminiFlashLiteAdvisor.LabelTr, GeminiFlashLiteAdvisor.FallbackLabelTr, "MINIMAL")
        {
            NextException = new AdvisorProviderException("503", GeminiFlashLiteOptions.DefaultModelId, HttpStatusCode.ServiceUnavailable, isRetryableCapacityError: true)
        };
        using var router = new AdvisorModelRouter(gemmaFail, flashFail);
        var threw = false;
        try
        {
            router.AskDetailedAsync("Bu savaşta düşman süvarisine karşı ne yapmalıyım?", null, env).GetAwaiter().GetResult();
        }
        catch (AdvisorProviderException)
        {
            threw = true;
        }
        Require(threw && gemmaFail.CallCount == 1 && flashFail.CallCount == 1,
            "Double 503 must stop after 1 primary + 1 alternate attempt and never invoke dormant Helium.");
    }

    private static AdvisorContextEnvelope BuildRichV8Envelope(bool hasActiveBattle)
    {
        var now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        return new AdvisorContextEnvelope(
            ContractVersion: AdvisorContextConstants.ContractVersion,
            GeneratedAtUtc: now,
            Campaign: new AdvisorCampaignContext(
                true, 8, "v8-sess", "campaign", "gameBridge", "Geralt", "of Rivia", "Vlandiya", 45000, 42,
                now.AddSeconds(-1), now, 1.0, "connected", AdvisorDataFreshness.Live, false, false, false, "Canlı veri."),
            ArmyAnalysis: new AdvisorArmyAnalysisContext(
                AdvisorSectionAvailability.Available, "Hazır", "complete", 42, 2, 42, false, null, 42, 41, 1, 42, 0, 0, 0, 0, 3.8m, 0, 100m,
                [new AdvisorRoleMetric("Infantry", "Piyade", 21, 51.2m), new AdvisorRoleMetric("Cavalry", "Süvari", 20, 48.8m)],
                [new AdvisorTierMetric(3, 21, 51.2m), new AdvisorTierMetric(4, 20, 48.8m)],
                [new AdvisorCultureMetric("vlandia", "Vlandiya", false, 42, 41, 100m, 100m)],
                [new AdvisorCapabilityMetric("Shield", "Kalkanlı", 21, 51.2m)],
                "Kategoriler örtüşebilir.", Array.Empty<AdvisorContextDiagnostic>()),
            Heroes: new AdvisorHeroContext(AdvisorSectionAvailability.Available, 1,
                [new AdvisorHeroEntry("main_hero", "Geralt", "vlandia", "Vlandiya", false, true, 1, 0)], false, "1 kahraman."),
            Prisoners: new AdvisorPrisonerContext(AdvisorSectionAvailability.Available, "complete", 6, 2,
                [new AdvisorPrisonerHeroEntry("lord_1_1", "Lucon", "empire", "İmparatorluk", false, 1)], false, "6 esir."),
            GameData: new AdvisorGameDataContext(true, null, "Hazır", "v1.4.8.119303", false, false,
                Array.Empty<AdvisorStaticTroopFact>(), Array.Empty<AdvisorAmbiguousTroopMatch>(), Array.Empty<AdvisorUpgradeTreeSummary>(), "Statik sınır.", false),
            Diagnostics: Array.Empty<AdvisorContextDiagnostic>(),
            IsTruncated: false,
            TruncationNotes: Array.Empty<string>(),
            PartyUpgrades: new AdvisorPartyUpgradeContext(
                HasPartyUpgradeIntent: false,
                IsStrategicUpgradeRecommendation: false,
                IsAvailable: true,
                CaptureStatus: "complete",
                PlayerGold: 45000,
                TotalUpgradeReadyCount: 7,
                EligibleEntries:
                [
                    new AdvisorPartyUpgradeEntryItem("vlandian_footman", "Vlandiya Yayası", "Vlandiya", 2, "Piyade", 21, 2, 4200, "EligibleNow", 7,
                        [new AdvisorPartyUpgradeTargetItem("vlandian_infantry", "Vlandiya Piyadesi", "Piyade", 3, 600, 50, null, null, null, true, true, null, 7, 7, "EligibleNow")])
                ],
                IneligibleEntries: Array.Empty<AdvisorPartyUpgradeEntryItem>(),
                CompositionPriorityHintsTr: ["Piyade hattını güçlendirmek için Vlandiya Yayası -> Vlandiya Piyadesi (7 hazır)."],
                MissingFieldsTr: Array.Empty<string>(),
                StatusMessageTr: "7 asker hemen yükseltilebilir.",
                TransparencySummaryTr: "Yükseltme: 7 asker hazır."),
            PrisonerRecruitment: new AdvisorPrisonerRecruitmentContext(
                HasPrisonerRecruitmentIntent: false,
                IsStrategicRecruitmentRecommendation: false,
                IsAvailable: true,
                CaptureStatus: "complete",
                TotalPrisonerCount: 6,
                TotalRecruitableNowCount: 2,
                RecruitableNowEntries:
                [
                    new AdvisorPrisonerRecruitmentItem("imperial_legionary", "İmparatorluk Lejyoneri", "İmparatorluk", 5, "Piyade", 5, false, "RecruitableNow", 2, 640, 300, 12.5f, 20.8f, -2, null)
                ],
                NotYetRecruitableEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                RestrictedEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                UnknownEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                CompositionRecommendationHintsTr: Array.Empty<string>(),
                MissingFieldsTr: Array.Empty<string>(),
                StatusMessageTr: "2 esir hemen katılabilir.",
                TransparencySummaryTr: "Esirler: 2 hemen katılabilir."),
            Battle: hasActiveBattle
                ? new AdvisorBattleContext(
                    HasBattleIntent: false,
                    IsStrategicBattleQuestion: false,
                    IsActiveBattle: true,
                    CaptureStatus: "complete",
                    BattleId: "b1",
                    SnapshotCapturedAtUtc: now.AddSeconds(-1),
                    SnapshotAgeSeconds: 1.0,
                    IsSnapshotStale: false,
                    MissionMode: "Battle",
                    BattleType: "FieldBattle",
                    SceneName: "battle_terrain_plain",
                    TerrainType: "Plain",
                    SettlementName: null,
                    PlayerSide: "Defender",
                    BattleSize: 400,
                    IsDeploymentOver: true,
                    MissionTimeSeconds: 84.5f,
                    FriendlySide: new AdvisorBattleSideSummary("Defender", "Geralt", "Vlandiya", 1, 42, 39, 0.48f, 39, 0, true, false, 21, 0, 18, 0, 0, 1, 2, 0, 3,
                        [new AdvisorBattleFormationSummary("Infantry", "Piyade", 21, "ArrangementOrderShieldWall", "MovementOrderMove", "FiringOrderFireAtWill", 0.85f, 45f, 0.05f, false, true)]),
                    EnemySide: new AdvisorBattleSideSummary("Attacker", "Garios", "Batı İmparatorluğu", 2, 95, 82, 0.52f, 54, 28, true, false, 20, 10, 24, 0, 0, 6, 7, 0, 13,
                        [new AdvisorBattleFormationSummary("Cavalry", "Süvari", 24, "ArrangementOrderSkein", "MovementOrderCharge", null, null, 70f, 0.1f, false, false)]),
                    MissingFieldsTr: Array.Empty<string>(),
                    StatusMessageTr: "Aktif savaş verisi güncel.",
                    TransparencySummaryTr: "Canlı Savaş: Dost 39 / Düşman 54 sahada.")
                : null);
    }

    private static AdvisorContextEnvelope BuildEnvelopeWithTroops(int resolvedCount, bool ambiguous, bool cultureGroup)
    {
        var baseEnv = BuildRichV8Envelope(hasActiveBattle: false);
        var troops = Enumerable.Range(0, resolvedCount)
            .Select(i => new AdvisorStaticTroopFact($"troop_{i}", $"Birlik {i}", "CombatTroop", "Savaşçı Birlik", "Infantry", "Piyade", "vlandia", "Vlandiya", 2,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), false, 0, 0))
            .ToArray();
        return baseEnv with
        {
            GameData = baseEnv.GameData with
            {
                HasUpgradeIntent = true,
                HasAmbiguousMatches = ambiguous,
                MatchedTroops = troops,
                MatchedCultures = cultureGroup
                    ? [new AdvisorMatchedCultureGroup("mountain_bandits", "Dağ Haydutları", "Dağ Haydutları", 3, 3, false, "Kültür grubu")]
                    : Array.Empty<AdvisorMatchedCultureGroup>(),
                AmbiguousMatches = ambiguous
                    ? [new AdvisorAmbiguousTroopMatch("eşkıya", [new AdvisorAmbiguousTroopCandidate("mountain_bandits_chief", "Eşkıya", "CombatTroop", "Süvari", 4)])]
                    : Array.Empty<AdvisorAmbiguousTroopMatch>()
            }
        };
    }

    private static AdvisorContextEnvelope BuildEnvelopeWithSettlement(string name, string id)
    {
        var baseEnv = BuildRichV8Envelope(hasActiveBattle: false);
        return baseEnv with
        {
            Settlement = new AdvisorSettlementContext(
                HasSettlementIntent: true,
                ResolutionStatus: "Resolved",
                RawTargetExpression: name,
                CanonicalSettlementId: id,
                CanonicalSettlementName: name,
                SettlementType: "Town",
                ResolvedFromCurrentLocation: false,
                IsWorldContextAvailable: true,
                SnapshotCapturedAtUtc: baseEnv.Campaign.CapturedAtUtc,
                SnapshotAgeSeconds: 1.0,
                IsSnapshotStale: false,
                OwnerClanName: "Comnos",
                OwnerFactionName: "Batı İmparatorluğu",
                IsAtWarWithPlayer: true,
                IsPlayerOwned: false,
                GarrisonCount: 180,
                GarrisonWoundedCount: 0,
                GarrisonStrength: 210f,
                MilitiaCount: 150,
                MilitiaStrength: 100f,
                StationedLordPartyCount: 0,
                StationedLordTroopCount: 0,
                StationedLordStrength: 0f,
                WallLevel: 2,
                FoodStocks: 250f,
                IsUnderSiege: false,
                SiegeAttackerCount: null,
                SiegeDefenderCount: null,
                SiegeAttackerStrength: null,
                SiegeDefenderStrength: null,
                AttackerSiegeEnginesCount: null,
                DefenderSiegeEnginesCount: null,
                PlayerTotalTroopCount: 42,
                PlayerHealthyTroopCount: 40,
                PlayerWoundedTroopCount: 2,
                PlayerPartyStrength: 65f,
                PlayerFactionName: "Vlandiya",
                CurrentPlayerSettlementId: null,
                CurrentPlayerSettlementName: null,
                AttachedArmyName: null,
                AttachedArmyPartyCount: null,
                AttachedArmyTotalManCount: null,
                AttachedArmyHealthyManCount: null,
                AttachedArmyStrength: null,
                RiskAssessmentCategory: "Unfavorable",
                RiskAssessmentSummaryTr: "Savunma gücü yüksek.",
                MissingFieldsTr: Array.Empty<string>(),
                AmbiguousCandidateNamesTr: Array.Empty<string>(),
                StatusMessageTr: "Doğrulandı.")
        };
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class RecordingModelProvider : IModelInvocationProvider
    {
        public string ProviderName { get; }
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public string FallbackDisplayLabelTr { get; }
        public string DefaultThinkingLevel { get; }
        public Exception? NextException { get; set; }
        public int CallCount { get; private set; }
        public string? LastThinkingOverride { get; private set; }

        public RecordingModelProvider(string modelId, string label, string fallbackLabel, string defaultThinking)
        {
            ProviderName = label;
            ModelId = modelId;
            DisplayLabelTr = label;
            FallbackDisplayLabelTr = fallbackLabel;
            DefaultThinkingLevel = defaultThinking;
        }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastThinkingOverride = request.ThinkingLevelOverride ?? DefaultThinkingLevel;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(new ModelInvocationResult(
                AnswerText: $"Yanıt ({ModelId}, {LastThinkingOverride})",
                RawUserText: request.CurrentQuestion,
                ModelId: ModelId,
                ThinkingLevel: LastThinkingOverride,
                FinishReason: "STOP",
                IsTruncatedByMaxTokens: false,
                Usage: new AdvisorUsageMetadata(250, 60, LastThinkingOverride == "HIGH" ? 180 : 12, 322),
                FunctionCalls: Array.Empty<AdvisorFunctionCall>(),
                ElapsedMilliseconds: 15));
        }

        public void Dispose() { }
    }
}
