using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;

internal static class KingdomRoutingAndContextTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("KingdomWarDecision intent always routes war-declaration & kingdom-strength queries to Gemma 4 26B", CheckKingdomWarDecisionRoutesToGemma),
        ("KingdomStrategicFocused profile stays lean and excludes unrelated static GameData / settlements", CheckKingdomPromptEfficiencyAndIsolation),
        ("Simple factual kingdom lookup routes to Flash-Lite with LiveFactMinimal and unrelated simple queries carry zero kingdom chars", CheckSimpleKingdomFactAndZeroBloat)
    ];

    private static void CheckKingdomWarDecisionRoutesToGemma()
    {
        var env = BuildKingdomEnvelope(isStrategicWarDecision: true);
        var strategicQuestions = new[]
        {
            "Batı İmparatorluğu'na savaş açmalı mıyım?",
            "Vlandiya ile savaşa girersek güçlü müyüz?",
            "Hangi krallıkla savaşmak daha mantıklı?",
            "Şu anki düşmanlarımızla savaşmaya devam etmeli miyiz?",
            "Krallığımızın toplam askeri gücü ne durumda?"
        };

        foreach (var q in strategicQuestions)
        {
            var cls = AdvisorIntentClassifier.Classify(q, env);
            Require(cls.IntentType == AdvisorIntentType.KingdomWarDecision,
                $"Expected KingdomWarDecision for '{q}', got {cls.IntentType}.");
            Require(AdvisorIntentClassifier.ShouldRouteToStrategicModel(cls),
                $"'{q}' MUST route to Gemma 4 26B (never Flash-Lite).");
        }
    }

    private static void CheckKingdomPromptEfficiencyAndIsolation()
    {
        var env = BuildKingdomEnvelope(isStrategicWarDecision: true);
        var cls = AdvisorIntentClassifier.Classify("Batı İmparatorluğu'na savaş açmalı mıyım?", env);
        var prompt = AdvisorPromptBuilder.BuildForIntent(env, cls);

        Require(prompt.Breakdown?.ContextProfile == "KingdomStrategicFocused",
            $"Expected KingdomStrategicFocused profile, got {prompt.Breakdown?.ContextProfile}.");
        Require(prompt.Breakdown!.KingdomChars > 200, "Kingdom section must be populated.");
        Require(prompt.Breakdown.GameDataChars == 0, "Unrelated static GameData must be omitted.");
        Require(prompt.Breakdown.SettlementChars == 0, "Unrelated settlement block must be omitted.");
        Require(prompt.ContextBlock.Contains("Batı İmparatorluğu", StringComparison.Ordinal), "Target kingdom missing.");
        Require(prompt.ContextBlock.Contains("Vlandiya", StringComparison.Ordinal), "Player kingdom missing.");
        Require(prompt.ContextBlock.Contains("AktifOrdu=yok", StringComparison.Ordinal) || prompt.ContextBlock.Contains("AktifOrdu=2", StringComparison.Ordinal),
            "Army summary missing.");
        Require(prompt.SystemPrompt.Contains("uydurma kazanma yüzdesi", StringComparison.OrdinalIgnoreCase),
            "No-fake-probability guardrail missing.");
    }

    private static void CheckSimpleKingdomFactAndZeroBloat()
    {
        var simpleKingdomEnv = BuildKingdomEnvelope(isStrategicWarDecision: false);
        var factCls = AdvisorIntentClassifier.Classify("Vlandiya'nın kaç şehri var?", simpleKingdomEnv);
        Require(factCls.IntentType == AdvisorIntentType.LiveCampaignFact,
            $"Expected LiveCampaignFact for simple kingdom fact, got {factCls.IntentType}.");
        Require(!AdvisorIntentClassifier.ShouldRouteToStrategicModel(factCls),
            "Simple factual kingdom query should route to Flash-Lite.");

        var factPrompt = AdvisorPromptBuilder.BuildForIntent(simpleKingdomEnv, factCls);
        Require(factPrompt.Breakdown?.ContextProfile == "LiveFactMinimal", "Expected LiveFactMinimal profile.");
        Require(factPrompt.Breakdown!.KingdomChars > 0, "Simple kingdom fact must include compact kingdom block.");

        // Unrelated GameMechanic query must carry ZERO kingdom chars.
        var mechCls = AdvisorIntentClassifier.Classify("Bannerlord'da kuşatma kulesi nasıl yapılır?", BuildKingdomEnvelope(isStrategicWarDecision: false) with { Kingdom = null });
        var mechPrompt = AdvisorPromptBuilder.BuildForIntent(BuildKingdomEnvelope(false) with { Kingdom = null }, mechCls);
        Require(mechPrompt.Breakdown?.ContextProfile == "GameMechanicMinimal", "Expected GameMechanicMinimal.");
        Require(mechPrompt.Breakdown!.KingdomChars == 0 && mechPrompt.Breakdown.LiveCampaignChars == 0,
            "GameMechanic query must not carry kingdom or live campaign data.");
    }

    private static AdvisorContextEnvelope BuildKingdomEnvelope(bool isStrategicWarDecision)
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var playerK = new AdvisorKingdomSummary(
            "vlandia", "Vlandiya", null, "vlandia", "Derthert", "dey Meroc", false, true,
            6400f, 11, 24, 2900, 1, 850, 810, 1240f,
            [new AdvisorKingdomArmySummary("Derthert Ordusu", "Derthert", 6, 850, 810, 1240f, 78f, "Pen Cannoc")],
            8, 9, ["Pravend", "Sargot"], ["battania"], ["Batanya"], 0, [], [], false, false, null, []);

        var targetK = new AdvisorKingdomSummary(
            "empire_w", "Batı İmparatorluğu", null, "empire", "Garios", "Comnos", false, false,
            7200f, 12, 26, 3150, 2, 1400, 1320, 2100f,
            [new AdvisorKingdomArmySummary("Garios Ordusu", "Garios", 8, 920, 880, 1410f, 82f, "Lageta")],
            5, 7, ["Lageta", "Jalmarys"], ["battania"], ["Batanya"], 1, ["empire_s"], ["Güney İmparatorluğu"], false, false, null, []);

        return new AdvisorContextEnvelope(
            ContractVersion: AdvisorContextConstants.ContractVersion,
            GeneratedAtUtc: now,
            Campaign: new AdvisorCampaignContext(true, 7, "sess-k", "campaign", "gameBridge", "Geralt", "of Rivia", "Vlandiya", 50000, 120, now, now, 1.5, "connected", "live", false, false, false, "Canlı."),
            ArmyAnalysis: new AdvisorArmyAnalysisContext("available", "Hazır", "Complete", 120, 4, 120, false, null, 120, 117, 3, 120, 0, 0, 0, 0, 4.1m, 0, 100m, [], [], [], [], null, []),
            Heroes: new AdvisorHeroContext("available", 3, [], false, "OK"),
            Prisoners: new AdvisorPrisonerContext("available", "Complete", 0, 0, [], false, "OK"),
            GameData: new AdvisorGameDataContext(true, "Ready", "OK", "v1.4.8", false, false, [], [], [], "Statik", false),
            Diagnostics: [],
            IsTruncated: false,
            TruncationNotes: [],
            Settlement: null,
            Kingdom: new AdvisorKingdomContext(
                HasKingdomIntent: true,
                IsStrategicWarDecision: isStrategicWarDecision,
                ResolutionStatus: "Exact",
                RawTargetExpression: "Batı İmparatorluğu",
                IsKingdomDataAvailable: true,
                SnapshotCapturedAtUtc: now,
                SnapshotAgeSeconds: 1.5,
                IsSnapshotStale: false,
                PlayerKingdomId: "vlandia",
                PlayerKingdomName: "Vlandiya",
                IsPlayerMercenary: false,
                IsPlayerKingdomRuler: false,
                PlayerClanStrength: 410f,
                PlayerPartyTroopCount: 120,
                PlayerPartyHealthyCount: 116,
                PlayerPartyStrength: 185.5f,
                AttachedArmyName: null,
                AttachedArmyTotalManCount: null,
                AttachedArmyStrength: null,
                PlayerKingdom: playerK,
                TargetKingdom: targetK,
                RelevantKingdoms: [],
                AmbiguousCandidateNamesTr: [],
                MissingFieldsTr: [],
                StatusMessageTr: "Hedef krallık eşleştirildi: Batı İmparatorluğu (empire_w).",
                TransparencySummaryTr: "Krallık: Batı İmparatorluğu · Oyuncu: Vlandiya · 2 aktif ordu · 1 savaş · 1.5 sn önce"));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
