using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class KingdomIntelligenceV7Tests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var baseTime = new DateTimeOffset(2026, 12, 21, 14, 0, 0, TimeSpan.Zero);
        var service = new KingdomIntelligenceService();

        // Build rich synthetic V7 campaign snapshot where player is in Vlandia (currently standing in Pravend)
        // asking about Western Empire, Khuzait, Aserai, incomplete diplomacy, null vs 0 armies, etc.
        var v7Snapshot = BuildRichV7Snapshot(baseTime);
        var liveState = new DashboardState(
            ConnectionStatuses.Connected,
            StatusLabel: "Bağlı",
            HasSnapshot: true,
            IsStale: false,
            ReceivedAtUtc: baseTime.AddSeconds(2),
            Snapshot: v7Snapshot);

        // 1 & 2 & 3. Target kingdom resolution + Player kingdom resolution + Location independence (standing in Pravend!)
        var westWar = service.AnalyzeForQuestion("Batı İmparatorluğu'na savaş açmalı mıyım?", liveState, baseTime.AddSeconds(3));
        Require(westWar is not null && westWar.HasKingdomIntent && westWar.IsStrategicWarDecision, "War-decision intent not detected.");
        Require(westWar!.TargetKingdom?.KingdomId == "empire_w", "Western Empire not resolved canonically.");
        Require(westWar.PlayerKingdom?.KingdomId == "vlandia", "Player kingdom Vlandia not resolved.");
        Require(westWar.TargetKingdom!.TownCount == 5 && westWar.TargetKingdom.CastleCount == 7, "Territorial counts mismatch.");
        Require(westWar.TargetKingdom.AtWarWithKingdomNames.Contains("Batanya") && westWar.TargetKingdom.AtWarWithKingdomNames.Contains("Kuzait"),
            "Multiple active wars not preserved.");
        Require(westWar.TargetKingdom.AlliedKingdomNames.Contains("Güney İmparatorluğu"), "Alliance not preserved.");
        Require(!string.IsNullOrWhiteSpace(westWar.TransparencySummaryTr) && westWar.TransparencySummaryTr.Contains("Batı İmparatorluğu", StringComparison.Ordinal),
            "F10 transparency summary missing.");

        // Alias resolution ("Batı İmparatorluğu Krallığı", "Kuzait", "Aseray")
        var aliasRes = service.AnalyzeForQuestion("Batı İmparatorluğu Krallığı ile savaşa girersek güçlü müyüz?", liveState, baseTime.AddSeconds(3));
        Require(aliasRes?.TargetKingdom?.KingdomId == "empire_w", "Informal kingdom alias failed.");
        var khuzaitRes = service.AnalyzeForQuestion("Kuzait'e savaş açmalı mıyım?", liveState, baseTime.AddSeconds(3));
        Require(khuzaitRes?.TargetKingdom?.KingdomId == "khuzait", "Khuzait resolution failed.");
        var aseraiRes = service.AnalyzeForQuestion("Aseray'a savaş açmalı mıyım?", liveState, baseTime.AddSeconds(3));
        Require(aseraiRes?.TargetKingdom?.KingdomId == "aserai", "Aserai resolution failed.");

        // 5, 6, 9, 10. Null vs zero armies & incomplete diplomacy data
        Require(khuzaitRes!.TargetKingdom!.ActiveArmyCount is null, "Unavailable Khuzait army registry must remain null (not 0).");
        Require(khuzaitRes.TargetKingdom.MissingFieldsTr.Any(m => m.Contains("ordu", StringComparison.OrdinalIgnoreCase)),
            "Missing army field must be reported.");
        Require(aseraiRes!.TargetKingdom!.ActiveArmyCount == 0, "Verified zero Aserai active armies must remain 0.");
        Require(aseraiRes.TargetKingdom.MissingFieldsTr.Any(m => m.Contains("diplomasi", StringComparison.OrdinalIgnoreCase)),
            "Missing diplomacy field must be reported.");

        // Ambiguous empire query ("İmparatorluğa savaş açmalı mıyım?") -> asks clarification!
        var ambig = service.AnalyzeForQuestion("İmparatorluğa savaş açmalı mıyım?", liveState, baseTime.AddSeconds(3));
        Require(ambig is not null && ambig.ResolutionStatus == "Ambiguous" && ambig.AmbiguousCandidateNamesTr.Count >= 2,
            "Ambiguous empire query must return Ambiguous with candidates.");

        // 11. Stale snapshot freshness propagation
        var staleState = liveState with { IsStale = true };
        var staleRes = service.AnalyzeForQuestion("Batı İmparatorluğu'na savaş açmalı mıyım?", staleState, baseTime.AddSeconds(25));
        Require(staleRes is not null && staleRes.IsSnapshotStale && staleRes.SnapshotAgeSeconds >= 24.0,
            "Stale flag and age must propagate accurately.");

        // 14. Unrelated simple queries do NOT trigger kingdom context (zero world bloat!)
        var unrelated = service.AnalyzeForQuestion("Altınım ne kadar?", liveState, baseTime.AddSeconds(3));
        Require(unrelated is null, "Unrelated gold query must return null KingdomContext.");
        var troopUpgrade = service.AnalyzeForQuestion("Vlandiya Acemisi hangi birliklere yükselir?", liveState, baseTime.AddSeconds(3));
        Require(troopUpgrade is null, "Troop upgrade query must NOT activate KingdomContext.");

        // 15. V6 compatibility: V6 snapshot produces honest KingdomDataUnavailable without fabricating!
        var v6Snapshot = BuildRichV7Snapshot(baseTime);
        v6Snapshot.SchemaVersion = SnapshotConstants.SchemaVersionV6;
        v6Snapshot.WorldContext!.Kingdoms = null;
        v6Snapshot.WorldContext.KingdomCaptureStatus = null;
        v6Snapshot.WorldContext.PlayerKingdomId = null;
        v6Snapshot.WorldContext.PlayerKingdomName = null;
        v6Snapshot.WorldContext.IsPlayerMercenary = null;
        v6Snapshot.WorldContext.IsPlayerKingdomRuler = null;
        v6Snapshot.WorldContext.PlayerClanStrength = null;
        var v6State = liveState with { Snapshot = v6Snapshot };
        var v6Res = service.AnalyzeForQuestion("Batı İmparatorluğu'na savaş açmalı mıyım?", v6State, baseTime.AddSeconds(3));
        Require(v6Res is not null && !v6Res.IsKingdomDataAvailable && v6Res.ResolutionStatus == "KingdomDataUnavailable",
            "V6 snapshot must report KingdomDataUnavailable honestly.");

        // 12 & 13. Full offline HTTP integration test: POST V7 -> /api/advisor/in-game/ask
        // Verify Gemma 4 26B handles war decision AND Flash-Lite handles simple kingdom city count (0 real Gemini calls!).
        var clock = new ManualTimeProvider(baseTime.AddSeconds(2));
        var fakeGemma = new StubModelProvider(Gemma26BOptions.DefaultModelId, "Gemma 4 26B", "Gemma 4 26B (Yedek)", "LOW");
        var fakeFlash = new StubModelProvider(GeminiFlashLiteOptions.DefaultModelId, "Flash-Lite", "Flash-Lite (Yedek)", "LOW");
        using var router = new AdvisorModelRouter(fakeGemma, fakeFlash);

        var app = WebDashboardApp.Create(
            portOverride: 0,
            contentRootOverride: webContentRoot,
            timeProvider: clock,
            advisorProviderOverride: router);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };

            var v7Payload = CampaignSnapshotSerializer.Serialize(v7Snapshot);
            using var snapResp = await http.PostAsync("/api/snapshots", new StringContent(v7Payload, Encoding.UTF8, "application/json"));
            Require(snapResp.StatusCode == HttpStatusCode.OK, "POST /api/snapshots failed for V7: " + await snapResp.Content.ReadAsStringAsync());

            // Strategic war decision -> MUST route to Gemma 4 26B!
            using var askWarResp = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent(JsonSerializer.Serialize(new { question = "Batı İmparatorluğu'na savaş açmalı mıyım?", useCampaignContext = true }), Encoding.UTF8, "application/json"));
            Require(askWarResp.StatusCode == HttpStatusCode.OK, "War ask HTTP failed.");
            using var warDoc = JsonDocument.Parse(await askWarResp.Content.ReadAsStringAsync());
            Require(warDoc.RootElement.GetProperty("modelName").GetString() == Gemma26BOptions.DefaultModelId,
                "War-declaration decision MUST route to Gemma 4 26B.");
            Require(warDoc.RootElement.GetProperty("intentType").GetString() == "KingdomWarDecision",
                "Expected KingdomWarDecision intentType.");
            Require(fakeGemma.LastSystemPrompt.Contains("Batı İmparatorluğu", StringComparison.Ordinal) &&
                    fakeGemma.LastSystemPrompt.Contains("Vlandiya", StringComparison.Ordinal),
                "Gemma prompt must contain grounded player and target kingdom data.");

            // Simple factual kingdom query -> routes to Flash-Lite!
            using var askFactResp = await http.PostAsync(
                "/api/advisor/ask",
                new StringContent(JsonSerializer.Serialize(new { question = "Vlandiya'nın kaç şehri var?", useCampaignContext = true }), Encoding.UTF8, "application/json"));
            Require(askFactResp.StatusCode == HttpStatusCode.OK, "Fact ask HTTP failed.");
            using var factDoc = JsonDocument.Parse(await askFactResp.Content.ReadAsStringAsync());
            Require(factDoc.RootElement.GetProperty("modelName").GetString() == GeminiFlashLiteOptions.DefaultModelId,
                "Simple factual kingdom query should route to Flash-Lite.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class StubModelProvider : IModelInvocationProvider
    {
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public string FallbackDisplayLabelTr { get; }
        public string DefaultThinkingLevel { get; }
        public string LastSystemPrompt { get; private set; } = string.Empty;

        public StubModelProvider(string modelId, string label, string fallbackLabel, string thinking)
        {
            ModelId = modelId;
            DisplayLabelTr = label;
            FallbackDisplayLabelTr = fallbackLabel;
            DefaultThinkingLevel = thinking;
        }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default)
        {
            LastSystemPrompt = request.SystemPrompt;
            return Task.FromResult(new ModelInvocationResult(
                AnswerText: $"Test yanıtı ({DisplayLabelTr})",
                RawUserText: request.CurrentQuestion,
                ModelId: ModelId,
                ThinkingLevel: request.ThinkingLevelOverride ?? DefaultThinkingLevel,
                FinishReason: "STOP",
                IsTruncatedByMaxTokens: false,
                Usage: new AdvisorUsageMetadata(220, 45, 10, 275),
                FunctionCalls: Array.Empty<AdvisorFunctionCall>(),
                ElapsedMilliseconds: 12));
        }
    }

    private static CampaignSnapshot BuildRichV7Snapshot(DateTimeOffset capturedAtUtc) => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV7,
        SessionId = "v7-kingdom-session",
        CapturedAtUtc = capturedAtUtc,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 65000,
        TroopCount = 120,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "vlandian_sergeant", Count = 119, WoundedCount = 3, IsHero = false }
            },
            CapturedTotalCount = 120,
            CapturedWoundedCount = 3,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        },
        WorldContext = new WorldContextSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerPartyStrength = 190f,
            PlayerHealthyTroopCount = 117,
            CurrentSettlementId = "town_V1",
            CurrentSettlementName = "Pravend",
            Settlements = Array.Empty<SettlementStatusSnapshot>(),
            DiagnosticCodes = Array.Empty<string>(),
            PlayerKingdomId = "vlandia",
            PlayerKingdomName = "Vlandiya",
            IsPlayerMercenary = false,
            IsPlayerKingdomRuler = false,
            PlayerClanStrength = 420f,
            KingdomCaptureStatus = WorldContextCaptureStatus.Partial,
            Kingdoms = new[]
            {
                new KingdomStatusSnapshot
                {
                    KingdomId = "vlandia",
                    Name = "Vlandiya",
                    CultureId = "vlandia",
                    LeaderName = "Derthert",
                    IsPlayerKingdom = true,
                    CurrentTotalStrength = 6400f,
                    ClanCount = 11,
                    ActiveLordPartyCount = 24,
                    ActiveLordPartyTroopCount = 2900,
                    ActiveArmyCount = 1,
                    ActiveArmyTotalTroopCount = 850,
                    ActiveArmyTotalHealthyCount = 810,
                    ActiveArmyTotalStrength = 1240f,
                    TownCount = 8,
                    CastleCount = 9,
                    SettlementNamesSample = new[] { "Pravend", "Sargot" },
                    AtWarWithKingdomIds = new[] { "battania" },
                    AtWarWithKingdomNames = new[] { "Batanya" },
                    IsAtWarWithPlayer = false
                },
                new KingdomStatusSnapshot
                {
                    KingdomId = "empire_w",
                    Name = "Batı İmparatorluğu",
                    InformalName = "Batı İmparatorluğu Krallığı",
                    CultureId = "empire",
                    LeaderName = "Garios",
                    CurrentTotalStrength = 7200f,
                    ClanCount = 12,
                    ActiveLordPartyCount = 26,
                    ActiveLordPartyTroopCount = 3150,
                    ActiveArmyCount = 2,
                    ActiveArmyTotalTroopCount = 1400,
                    ActiveArmyTotalHealthyCount = 1320,
                    ActiveArmyTotalStrength = 2100f,
                    TownCount = 5,
                    CastleCount = 7,
                    SettlementNamesSample = new[] { "Lageta", "Jalmarys" },
                    AtWarWithKingdomIds = new[] { "battania", "khuzait" },
                    AtWarWithKingdomNames = new[] { "Batanya", "Kuzait" },
                    AlliedKingdomIds = new[] { "empire_s" },
                    AlliedKingdomNames = new[] { "Güney İmparatorluğu" },
                    IsAtWarWithPlayer = false,
                    IsAlliedWithPlayer = false
                },
                new KingdomStatusSnapshot
                {
                    KingdomId = "empire_s",
                    Name = "Güney İmparatorluğu",
                    CultureId = "empire",
                    LeaderName = "Rhagaea",
                    CurrentTotalStrength = 5800f,
                    ActiveArmyCount = 1,
                    TownCount = 6,
                    CastleCount = 6,
                    IsAtWarWithPlayer = false
                },
                new KingdomStatusSnapshot
                {
                    KingdomId = "khuzait",
                    Name = "Kuzait",
                    CultureId = "khuzait",
                    LeaderName = "Monchug",
                    CurrentTotalStrength = 6900f,
                    ActiveArmyCount = null, // Unavailable army registry!
                    TownCount = 6,
                    CastleCount = 8,
                    MissingFields = new[] { "armies" },
                    IsAtWarWithPlayer = false
                },
                new KingdomStatusSnapshot
                {
                    KingdomId = "aserai",
                    Name = "Aseray",
                    CultureId = "aserai",
                    LeaderName = "Unqid",
                    CurrentTotalStrength = 5300f,
                    ActiveArmyCount = 0, // Verified zero active armies!
                    ActiveArmyTotalTroopCount = 0,
                    TownCount = 7,
                    CastleCount = 5,
                    MissingFields = new[] { "diplomacy" },
                    IsAtWarWithPlayer = null
                }
            }
        }
    };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
