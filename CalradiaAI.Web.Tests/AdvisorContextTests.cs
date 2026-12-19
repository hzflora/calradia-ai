using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.Extensions.DependencyInjection;

internal static class AdvisorContextTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 17, 16, 0, 0, TimeSpan.Zero));
        var repoProvider = SharedGameDataRepositoryProvider.FromDataset(BuildPhase7Dataset());
        var options = new DashboardOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            MonitorPollInterval = TimeSpan.FromSeconds(1)
        };

        await using var server = await RunningDashboard.StartAsync(
            webContentRoot,
            clock,
            options,
            repositoryProviderOverride: repoProvider);

        // 1. Verify ONE shared singleton ITroopRepository across metadata, analysis, AND static retriever (LoadCount == 1)
        var diRepo = server.Services.GetRequiredService<IGameDataRepositoryProvider>();
        var diMeta = (GameDataMetadataProvider)server.Services.GetRequiredService<IGameDataMetadataProvider>();
        var diAnalysis = (LiveArmyAnalysisService)server.Services.GetRequiredService<ILiveArmyAnalysisService>();
        var diRetriever = (StaticGameDataRetriever)server.Services.GetRequiredService<IStaticGameDataRetriever>();

        Require(ReferenceEquals(diRepo, repoProvider) && diRepo.LoadCount == 1, "SharedGameDataRepositoryProvider must load once.");
        Require(ReferenceEquals(diMeta.SharedRepository, diAnalysis.SharedRepository) &&
                ReferenceEquals(diAnalysis.SharedRepository, diRetriever.SharedRepository),
            "Metadata, LiveArmyAnalysis, and StaticGameDataRetriever must share the exact same ITroopRepository instance.");

        using var http = server.CreateHttpClient();

        // 2. Request validation, bounds, Host/Origin guard, Cache-Control: no-store, no stack traces
        using (var emptyResp = await http.PostAsync("/api/advisor/context", new StringContent("", Encoding.UTF8, "application/json")))
        {
            Require(emptyResp.StatusCode == HttpStatusCode.BadRequest, "Empty body must return 400.");
            Require(emptyResp.Headers.CacheControl?.NoStore == true, "no-store required on error responses.");
        }

        using (var badJsonResp = await http.PostAsync("/api/advisor/context", new StringContent("{invalid", Encoding.UTF8, "application/json")))
        {
            var body = await badJsonResp.Content.ReadAsStringAsync();
            Require(badJsonResp.StatusCode == HttpStatusCode.BadRequest && !body.Contains("Exception", StringComparison.OrdinalIgnoreCase),
                "Malformed JSON must return 400 without stack trace.");
        }

        using (var emptyQuestionResp = await PostRawContextAsync(http, "{\"question\":\"   \"}"))
        {
            Require(emptyQuestionResp.StatusCode == HttpStatusCode.BadRequest, "Whitespace question must return 400.");
        }

        var tooLongQuestion = new string('a', AdvisorContextConstants.MaxQuestionLength + 1);
        using (var longResp = await PostRawContextAsync(http, AdvisorJsonSerializer.SerializeRequest(new AdvisorContextRequest(tooLongQuestion))))
        {
            Require(longResp.StatusCode == HttpStatusCode.BadRequest, "Overlong question must return 400.");
        }

        var hugePayload = "{\"question\":\"" + new string('x', AdvisorContextConstants.MaxRequestBodyBytes + 64) + "\"}";
        using (var hugeResp = await PostRawContextAsync(http, hugePayload))
        {
            Require(hugeResp.StatusCode == HttpStatusCode.RequestEntityTooLarge, "Payload > 8192 bytes must return 413.");
        }

        using (var badOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/advisor/context")
        {
            Content = new StringContent("{\"question\":\"Test\"}", Encoding.UTF8, "application/json")
        })
        {
            badOriginReq.Headers.Add("Origin", "https://evil.example");
            using var badOriginResp = await http.SendAsync(badOriginReq);
            Require(badOriginResp.StatusCode == HttpStatusCode.Forbidden, "External Origin must return 403.");
        }

        // 3. No active campaign -> static GameData questions STILL work (including branching upgrade tree & horse vs war_horse)
        var (noCampResp, noCampEnv) = await PostContextAsync(http, "Vlandiya Silahtarı hangi birliklere yükseltilebilir?");
        Require(noCampResp.Headers.CacheControl?.NoStore == true, "Successful context response must set Cache-Control: no-store.");
        Require(!noCampEnv.Campaign.HasActiveCampaign &&
                noCampEnv.Campaign.DataFreshness == AdvisorDataFreshness.Waiting &&
                noCampEnv.ArmyAnalysis.Availability == AdvisorSectionAvailability.NoActiveCampaign &&
                noCampEnv.GameData.IsAvailable &&
                noCampEnv.GameData.HasUpgradeIntent &&
                noCampEnv.GameData.MatchedTroops.Count == 1 &&
                noCampEnv.GameData.MatchedTroops[0].StringId == "vlandian_squire" &&
                noCampEnv.GameData.UpgradeTrees.Count == 1 &&
                noCampEnv.GameData.UpgradeTrees[0].DirectUpgrades.Count == 2 &&
                noCampEnv.GameData.UpgradeTrees[0].DirectUpgrades.Any(d => d.RequiredItemCategory == "horse") &&
                noCampEnv.GameData.UpgradeTrees[0].DirectUpgrades.Any(d => d.RequiredItemCategory == "war_horse"),
            "No-campaign static branching upgrade tree (horse vs war_horse) failed.");

        // 4. Shortest path when both source and target troop appear in question
        var (_, pathEnv) = await PostContextAsync(http, "vlandian_recruit biriminden vlandian_vanguard birimine yükseltme yolu nedir?");
        var recruitTree = pathEnv.GameData.UpgradeTrees.FirstOrDefault(t => t.SourceStringId == "vlandian_recruit");
        Require(recruitTree is not null &&
                recruitTree.ShortestPath is not null &&
                recruitTree.ShortestPath.TargetStringId == "vlandian_vanguard" &&
                recruitTree.ShortestPath.StepCount == 3 &&
                recruitTree.ShortestPath.PerSoldierItemCategoryRequirements.TryGetValue("horse", out var horses) && horses == 1 &&
                recruitTree.ShortestPath.PerSoldierItemCategoryRequirements.TryGetValue("war_horse", out var warHorses) && warHorses == 1,
            "Shortest upgrade path with distinct horse/war_horse requirements failed.");

        // 5. Ambiguous localized name ("Muhafız" matches 2 active troops -> must NOT pick arbitrarily)
        var (_, ambEnv) = await PostContextAsync(http, "Muhafız birliğinin özellikleri nedir?");
        Require(ambEnv.GameData.HasAmbiguousMatches &&
                ambEnv.GameData.AmbiguousMatches.Count == 1 &&
                ambEnv.GameData.AmbiguousMatches[0].Candidates.Count == 2 &&
                ambEnv.GameData.MatchedTroops.Count == 0,
            "Ambiguous troop name must be preserved without arbitrarily picking one candidate.");

        // 6. Unknown StringId & unrelated question -> zero fabricated matches
        var (_, unknownEnv) = await PostContextAsync(http, "modded_super_knight_999 ne kadar güçlü?");
        Require(unknownEnv.GameData.MatchedTroops.Count == 0 && !unknownEnv.GameData.HasAmbiguousMatches,
            "Unknown troop ID must not fabricate a static match.");

        var (_, unrelatedEnv) = await PostContextAsync(http, "Bir kaleyi kuşatmadan önce nelere dikkat etmeliyim?");
        Require(unrelatedEnv.GameData.MatchedTroops.Count == 0 && !unrelatedEnv.GameData.HasUpgradeIntent,
            "Unrelated question must not fabricate troop matches.");

        // 7. V1 snapshot (no roster) -> campaign summary present, army analysis notIncludedInSchema, prisoners notIncludedInSchema
        await PostSnapshotOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "p7-v1",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Gold = 12345,
            TroopCount = 29
        });
        var (_, v1Env) = await PostContextAsync(http, "Ordum nasıl?");
        Require(v1Env.Campaign.HasActiveCampaign &&
                v1Env.Campaign.SchemaVersion == 1 &&
                v1Env.Campaign.Gold == 12345 &&
                v1Env.ArmyAnalysis.Availability == AdvisorSectionAvailability.NotIncludedInSchema &&
                v1Env.Heroes.Availability == AdvisorSectionAvailability.NotIncludedInSchema &&
                v1Env.Prisoners.Availability == AdvisorSectionAvailability.NotIncludedInSchema &&
                v1Env.Prisoners.CapturedTotalCount is null,
            "V1 snapshot must report notIncludedInSchema for roster/heroes/prisoners and null prisoner count.");

        // 8. Complete empty roster -> genuine 0 (NOT unavailable)
        await PostSnapshotOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p7-empty",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 0,
            TroopCount = 0,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = Array.Empty<PartyRosterEntry>(),
                CapturedTotalCount = 0,
                CapturedWoundedCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            }
        });
        var (_, emptyRosterEnv) = await PostContextAsync(http, "Kaç askerim ve esirim var?");
        Require(emptyRosterEnv.Campaign.Gold == 0 &&
                emptyRosterEnv.ArmyAnalysis.Availability == AdvisorSectionAvailability.Available &&
                emptyRosterEnv.ArmyAnalysis.TotalReportedMembers == 0 &&
                emptyRosterEnv.Prisoners.CapturedTotalCount == 0,
            "Genuine zero gold/troops/prisoners must remain 0.");

        // 9. Unavailable regular roster -> rosterUnavailable, null totals
        await PostSnapshotOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p7-unavail",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 29,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PartyRosterEntry>(),
                CapturedTotalCount = 0,
                CapturedWoundedCount = 0,
                DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
            }
        });
        var (_, unavailEnv) = await PostContextAsync(http, "Ordum nasıl?");
        Require(unavailEnv.ArmyAnalysis.Availability == AdvisorSectionAvailability.RosterUnavailable &&
                unavailEnv.ArmyAnalysis.TotalReportedMembers is null &&
                unavailEnv.Prisoners.Availability == AdvisorSectionAvailability.RosterUnavailable &&
                unavailEnv.Prisoners.CapturedTotalCount is null,
            "Unavailable regular/prisoner rosters must report null counts.");

        // 10. Full Live V5 29-member verified campaign fixture (prisoners separate, runtime Hero cultures authoritative)
        await PostSnapshotOkAsync(http, BuildVerified29MemberV5Snapshot(clock.GetUtcNow(), SnapshotConstants.SourceGameBridge, "p7-live-29"));
        var (_, liveEnv) = await PostContextAsync(http, "Vlandiya Öncüsü hakkında bilgi ver ve ordumu özetle");
        Require(liveEnv.Campaign.HasActiveCampaign &&
                liveEnv.Campaign.SessionId == "p7-live-29" &&
                liveEnv.Campaign.DataFreshness == AdvisorDataFreshness.Live &&
                !liveEnv.Campaign.IsDemo &&
                !liveEnv.Campaign.IsStale &&
                !liveEnv.Campaign.IsPartial &&
                liveEnv.ArmyAnalysis.TotalReportedMembers == 29 &&
                liveEnv.ArmyAnalysis.CombatTroopCount == 26 &&
                liveEnv.ArmyAnalysis.HeroCount == 3 &&
                liveEnv.ArmyAnalysis.WeightedAverageCombatTier == 4.62m &&
                liveEnv.ArmyAnalysis.RoleDistribution.First(r => r.Role == "Infantry").Count == 9 &&
                liveEnv.ArmyAnalysis.RoleDistribution.First(r => r.Role == "Cavalry").Count == 17 &&
                liveEnv.ArmyAnalysis.CultureDistribution.First(c => c.CultureId == "vlandia") is
                {
                    TotalResolvedCount: 20,
                    CombatTroopCount: 19,
                    PercentageOfResolvedMembers: 68.97m,
                    PercentageOfCombatTroops: 73.08m
                } &&
                liveEnv.ArmyAnalysis.CultureDistribution.First(c => c.CultureId == "mountain_bandits") is
                {
                    TotalResolvedCount: 7,
                    CombatTroopCount: 7,
                    PercentageOfResolvedMembers: 24.14m,
                    PercentageOfCombatTroops: 26.92m
                } &&
                liveEnv.ArmyAnalysis.CultureDistribution.First(c => c.CultureId == "aserai") is
                {
                    TotalResolvedCount: 1,
                    CombatTroopCount: 0,
                    PercentageOfResolvedMembers: 3.45m,
                    PercentageOfCombatTroops: 0.00m
                } &&
                liveEnv.ArmyAnalysis.CultureDistribution.First(c => c.CultureId == "khuzait") is
                {
                    TotalResolvedCount: 1,
                    CombatTroopCount: 0,
                    PercentageOfResolvedMembers: 3.45m,
                    PercentageOfCombatTroops: 0.00m
                } &&
                liveEnv.Heroes.TotalHeroCount == 3 &&
                liveEnv.Heroes.Entries.First(h => h.StringId == "main_hero").CultureId == "vlandia" &&
                liveEnv.Heroes.Entries.First(h => h.StringId == "main_hero").CultureDisplayNameTr == "Vlandiya" &&
                liveEnv.Heroes.Entries.First(h => h.StringId == "CharacterObject_2931").CultureDisplayNameTr == "Kuzait" &&
                liveEnv.Heroes.Entries.First(h => h.StringId == "CharacterObject_3766").CultureDisplayNameTr == "Aseray" &&
                liveEnv.Prisoners.CapturedTotalCount == 4 &&
                liveEnv.Prisoners.HeroPrisoners.Count == 1 &&
                liveEnv.Prisoners.HeroPrisoners[0].DisplayName == "Esir Lord" &&
                liveEnv.GameData.MatchedTroops.Count == 1 &&
                liveEnv.GameData.MatchedTroops[0].IsInPlayerRegularRoster &&
                liveEnv.GameData.MatchedTroops[0].PlayerRosterCount == 10,
            "Live 29-member V5 advisor context verification failed.");

        // 11. Stale transition after 11 seconds -> IsStale=true, DataFreshness=stale, static GameData still works
        clock.Advance(TimeSpan.FromSeconds(11));
        var (_, staleEnv) = await PostContextAsync(http, "Şu anda kaç askerim var? Vlandiya Öncüsü nedir?");
        Require(staleEnv.Campaign.IsStale &&
                staleEnv.Campaign.DataFreshness == AdvisorDataFreshness.Stale &&
                staleEnv.Campaign.SnapshotAgeSeconds >= 11.0 &&
                staleEnv.ArmyAnalysis.TotalReportedMembers == 29 &&
                staleEnv.GameData.MatchedTroops.Count == 1 &&
                staleEnv.Diagnostics.Any(d => d.Code == "CampaignSnapshotStale"),
            "Stale transition with static GameData failed.");

        // 12. Demo + Partial snapshot -> IsDemo=true, IsPartial=true
        await PostSnapshotOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p7-demo-partial",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceDemo,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 5000,
            TroopCount = 29,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Partial,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = null },
                    new PartyRosterEntry { TroopStringId = "vlandian_vanguard", Count = 5, WoundedCount = 1 }
                },
                CapturedTotalCount = 6,
                CapturedWoundedCount = 1,
                DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureIncomplete }
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            }
        });
        var (_, partialDemoEnv) = await PostContextAsync(http, "Ordum ne durumda?");
        var missingCultureHero = partialDemoEnv.Heroes.Entries.First(h => h.StringId == "main_hero");
        Require(partialDemoEnv.Campaign.IsDemo &&
                partialDemoEnv.Campaign.IsPartial &&
                partialDemoEnv.Campaign.DataFreshness == AdvisorDataFreshness.Demo &&
                missingCultureHero.IsCultureUnknownOrMissing &&
                missingCultureHero.CultureId is null &&
                partialDemoEnv.Diagnostics.Any(d => d.Code == "PartyRosterPartial") &&
                partialDemoEnv.Diagnostics.Any(d => d.Code == "CampaignSnapshotDemo"),
            "Demo + Partial + missing runtime Hero culture (no static battania fallback) check failed.");

        // 13. Exact canonical StringId bug regression: mountain_bandits_raider must NOT falsely match steppe_bandits_chief ("Raider" / "Akıncı")
        var (_, exactRaiderEnv) = await PostContextAsync(http, "mountain_bandits_raider hangi birliklere yükseltilebilir?");
        Require(exactRaiderEnv.GameData.MatchedTroops.Count == 1 &&
                exactRaiderEnv.GameData.MatchedTroops[0].StringId == "mountain_bandits_raider" &&
                !exactRaiderEnv.GameData.MatchedTroops.Any(t => t.StringId == "steppe_bandits_chief") &&
                (exactRaiderEnv.GameData.MatchedCultures is null || exactRaiderEnv.GameData.MatchedCultures.Count == 0) &&
                exactRaiderEnv.GameData.UpgradeTrees.Count == 1 &&
                exactRaiderEnv.GameData.UpgradeTrees[0].DirectUpgrades.Any(d => d.TargetStringId == "mountain_bandits_chief" && d.RequiredItemCategory == "horse") &&
                exactRaiderEnv.GameData.UpgradeTrees[0].DirectUpgrades.Any(d => d.TargetStringId == "vlandian_billman" && d.RequiredItemCategory is null),
            "Exact mountain_bandits_raider query matched unexpected troop (e.g. steppe_bandits_chief) or missed direct upgrades.");

        // 14. Exact StringId + separate named troop in same question preserves BOTH without spurious steppe_bandits_chief
        var (_, multiEntityEnv) = await PostContextAsync(http, "mountain_bandits_raider ile Vlandiya Öncüsü farkı nedir?");
        Require(multiEntityEnv.GameData.MatchedTroops.Count == 2 &&
                multiEntityEnv.GameData.MatchedTroops.Any(t => t.StringId == "mountain_bandits_raider") &&
                multiEntityEnv.GameData.MatchedTroops.Any(t => t.StringId == "vlandian_vanguard") &&
                !multiEntityEnv.GameData.MatchedTroops.Any(t => t.StringId == "steppe_bandits_chief"),
            "Separate named troop alongside exact canonical StringId was lost or produced false positive.");

        // 15. Culture-level query ("Dağ Haydutları" & singular "Dağ Haydutu") resolves mountain_bandits, prioritizes live roster troops, includes both upgrade trees, excludes obsolete
        await PostSnapshotOkAsync(http, BuildVerified29MemberV5Snapshot(clock.GetUtcNow(), SnapshotConstants.SourceGameBridge, "p7-culture-live"));
        foreach (var cultureQuestion in new[]
        {
            "Dağ Haydutları hangi birliklere yükseltilebilir?",
            "Dağ Haydutu hangi birliklere yükseltilebilir?"
        })
        {
            var (_, cultureEnv) = await PostContextAsync(http, cultureQuestion);
            Require(cultureEnv.GameData.MatchedCultures is { Count: 1 } &&
                    cultureEnv.GameData.MatchedCultures[0].CultureId == "mountain_bandits" &&
                    cultureEnv.GameData.MatchedCultures[0].TotalActiveCombatTroopCount == 2 &&
                    cultureEnv.GameData.MatchedTroops.Count == 2 &&
                    cultureEnv.GameData.MatchedTroops[0].StringId == "mountain_bandits_chief" && // count 4 in live roster prioritized before count 3
                    cultureEnv.GameData.MatchedTroops[1].StringId == "mountain_bandits_raider" &&
                    !cultureEnv.GameData.MatchedTroops.Any(t => t.StringId == "mountain_bandits_obsolete") &&
                    cultureEnv.GameData.UpgradeTrees.Count == 2 &&
                    cultureEnv.GameData.UpgradeTrees.Any(t => t.SourceStringId == "mountain_bandits_chief" &&
                        t.DirectUpgrades.Any(d => d.TargetStringId == "vlandian_champion")) &&
                    cultureEnv.GameData.UpgradeTrees.Any(t => t.SourceStringId == "mountain_bandits_raider" &&
                        t.DirectUpgrades.Any(d => d.TargetStringId == "mountain_bandits_chief" && d.RequiredItemCategory == "horse") &&
                        t.DirectUpgrades.Any(d => d.TargetStringId == "vlandian_billman")),
                $"Culture-level query failed for: {cultureQuestion}");
        }

        // 16. Individual troop containing a culture word ("Vlandiya Öncüsü") must NOT falsely trigger a culture-wide vlandia match
        var (_, singleVlandiaEnv) = await PostContextAsync(http, "Vlandiya Öncüsü hangi birliklere yükseltilebilir?");
        Require(singleVlandiaEnv.GameData.MatchedTroops.Count == 1 &&
                singleVlandiaEnv.GameData.MatchedTroops[0].StringId == "vlandian_vanguard" &&
                (singleVlandiaEnv.GameData.MatchedCultures is null || singleVlandiaEnv.GameData.MatchedCultures.Count == 0),
            "Individual troop query 'Vlandiya Öncüsü' must not trigger a culture-wide Vlandia dump.");

        // 17. GameData unavailable server -> graceful degraded context (no startup crash, explicit unavailable status)
        var unavailProvider = SharedGameDataRepositoryProvider.CreateUnavailable("GameDataDatasetNotFound");
        await using var noGdServer = await RunningDashboard.StartAsync(
            webContentRoot,
            clock,
            options,
            repositoryProviderOverride: unavailProvider);
        using var noGdHttp = noGdServer.CreateHttpClient();
        var (_, noGdEnv) = await PostContextAsync(noGdHttp, "Vlandiya Öncüsü nedir?");
        Require(!noGdEnv.GameData.IsAvailable &&
                noGdEnv.GameData.StatusCode == "GameDataDatasetNotFound" &&
                noGdEnv.GameData.MatchedTroops.Count == 0 &&
                noGdEnv.Diagnostics.Any(d => d.Code == "GameDataDatasetNotFound"),
            "Unavailable GameData must degrade cleanly with explicit status.");
    }

    private static async Task<HttpResponseMessage> PostRawContextAsync(HttpClient http, string json) =>
        await http.PostAsync("/api/advisor/context", new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<(HttpResponseMessage Response, AdvisorContextEnvelope Envelope)> PostContextAsync(
        HttpClient http,
        string question)
    {
        var json = AdvisorJsonSerializer.SerializeRequest(new AdvisorContextRequest(question));
        var resp = await PostRawContextAsync(http, json);
        var body = await resp.Content.ReadAsStringAsync();
        Require(resp.StatusCode == HttpStatusCode.OK, $"Expected 200 on /api/advisor/context, got {(int)resp.StatusCode}: {body}");
        Require(body.Length < 65536, $"Advisor context response unexpectedly large: {body.Length} chars.");
        var env = AdvisorJsonSerializer.DeserializeEnvelope(body);
        Require(env is not null, "Failed to deserialize AdvisorContextEnvelope.");
        return (resp, env!);
    }

    private static async Task PostSnapshotOkAsync(HttpClient http, CampaignSnapshot snapshot)
    {
        var json = CampaignSnapshotSerializer.Serialize(snapshot);
        using var resp = await http.PostAsync("/api/snapshots", new StringContent(json, Encoding.UTF8, "application/json"));
        Require(resp.StatusCode == HttpStatusCode.OK, $"Snapshot POST failed with {(int)resp.StatusCode}.");
    }

    private static CampaignSnapshot BuildVerified29MemberV5Snapshot(DateTimeOffset capturedAtUtc, string source, string sessionId) =>
        new()
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = sessionId,
            CapturedAtUtc = capturedAtUtc,
            Source = source,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = "vlandia",
            Gold = 1500000000,
            TroopCount = 29,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                    new PartyRosterEntry { TroopStringId = "CharacterObject_2931", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Bilgiç Arshul", RuntimeCultureId = "khuzait" },
                    new PartyRosterEntry { TroopStringId = "CharacterObject_3766", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Baharat Tüccarı Janab", RuntimeCultureId = "aserai" },
                    new PartyRosterEntry { TroopStringId = "vlandian_vanguard", Count = 10, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "vlandian_sergeant", Count = 5, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "mountain_bandits_chief", Count = 4, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "mountain_bandits_raider", Count = 3, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "vlandian_champion", Count = 3, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "vlandian_pikeman", Count = 1, WoundedCount = 0 }
                },
                CapturedTotalCount = 29,
                CapturedWoundedCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PrisonerRosterEntry { TroopStringId = "mountain_bandits_raider", Count = 3 },
                    new PrisonerRosterEntry { TroopStringId = "lord_prisoner_1", Count = 1, IsHero = true, RuntimeDisplayName = "Esir Lord", RuntimeCultureId = "empire" }
                },
                CapturedTotalCount = 4,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

    private static GameDataDataset BuildPhase7Dataset()
    {
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();

        TroopDefinition Troop(
            string id,
            string en,
            TroopKind kind,
            TroopRole role,
            string culture,
            int level,
            int? tier,
            bool mounted = false,
            bool shield = false,
            bool polearm = false,
            string? req = null,
            params (string Target, string? Req)[] upgrades) =>
            new(
                StringId: id,
                SourceModule: "SandBoxCore",
                SourceFile: "spnpccharacters.xml",
                GameScope: "Singleplayer",
                RawName: en,
                LocalizationKey: $"loc_{id}",
                FallbackNameEn: en,
                CultureId: culture,
                Occupation: kind == TroopKind.Hero ? "Lord" : "Soldier",
                DefaultFormationGroup: role.ToString(),
                TroopKind: kind,
                TroopRole: role,
                ClassificationNote: null,
                Level: level,
                DerivedBaseTier: tier,
                IsHero: kind == TroopKind.Hero,
                IsTemplate: false,
                IsBasicTroop: level <= 6,
                IsFemale: false,
                IsObsolete: false,
                IsMercenary: false,
                IsHiddenInEncyclopedia: false,
                UpgradeRequiresItemCategory: req,
                Capabilities: new TroopCapabilities(mounted, mounted ? "Horse" : null, false, false, shield, polearm, false, false, 2),
                Skills: emptySkills,
                EquipmentSets: emptyEquip,
                UpgradeTargets: upgrades.Select(u => new TroopUpgradeTarget(u.Target, u.Req)).ToArray());

        var troops = new[]
        {
            Troop("main_hero", "Player", TroopKind.Hero, TroopRole.Special, "battania", 1, null),
            Troop("vlandian_recruit", "Vlandian Recruit", TroopKind.CombatTroop, TroopRole.Infantry, "vlandia", 6, 1,
                upgrades: ("vlandian_squire", null)),
            Troop("vlandian_squire", "Vlandian Squire", TroopKind.CombatTroop, TroopRole.Infantry, "vlandia", 11, 2,
                upgrades: new (string, string?)[] { ("vlandian_gallant", "horse"), ("vlandian_champion", "war_horse") }),
            Troop("vlandian_gallant", "Vlandian Gallant", TroopKind.CombatTroop, TroopRole.Cavalry, "vlandia", 16, 3,
                mounted: true, shield: true, req: "horse",
                upgrades: ("vlandian_vanguard", "war_horse")),
            Troop("vlandian_vanguard", "Vlandian Vanguard", TroopKind.CombatTroop, TroopRole.Cavalry, "vlandia", 26, 5,
                mounted: true, shield: true, polearm: true, req: "war_horse"),
            Troop("vlandian_champion", "Vlandian Champion", TroopKind.CombatTroop, TroopRole.Cavalry, "vlandia", 26, 5,
                mounted: true, shield: true, polearm: true, req: "war_horse",
                upgrades: ("vlandian_banner_knight", null)),
            Troop("vlandian_banner_knight", "Vlandian Banner Knight", TroopKind.CombatTroop, TroopRole.Cavalry, "vlandia", 31, 6,
                mounted: true, shield: true, polearm: true),
            Troop("vlandian_billman", "Vlandian Billman", TroopKind.CombatTroop, TroopRole.Infantry, "vlandia", 21, 4,
                polearm: true),
            Troop("vlandian_sergeant", "Vlandian Sergeant", TroopKind.CombatTroop, TroopRole.Infantry, "vlandia", 26, 5,
                shield: true),
            Troop("vlandian_pikeman", "Vlandian Pikeman", TroopKind.CombatTroop, TroopRole.Infantry, "vlandia", 26, 5,
                polearm: true),
            Troop("mountain_bandits_chief", "Highwayman", TroopKind.CombatTroop, TroopRole.Cavalry, "mountain_bandits", 21, 4,
                mounted: true, shield: true,
                upgrades: ("vlandian_champion", null)),
            Troop("mountain_bandits_raider", "Brigand", TroopKind.CombatTroop, TroopRole.Infantry, "mountain_bandits", 16, 3,
                shield: true,
                upgrades: new (string, string?)[] { ("mountain_bandits_chief", "horse"), ("vlandian_billman", null) }),
            Troop("mountain_bandits_obsolete", "Old Bandit", TroopKind.Obsolete, TroopRole.Infantry, "mountain_bandits", 11, 2),
            // Exact real Bannerlord English fallback name "Raider" on steppe_bandits_chief that previously caused false positive on "mountain_bandits_raider":
            Troop("steppe_bandits_chief", "Raider", TroopKind.CombatTroop, TroopRole.HorseArcher, "steppe_bandits", 21, 4,
                mounted: true),
            // Two distinct active troops sharing the exact same localized Turkish name to verify ambiguity preservation:
            Troop("guard_infantry_a", "Guard A", TroopKind.CombatTroop, TroopRole.Infantry, "empire", 16, 3, shield: true),
            Troop("guard_cavalry_b", "Guard B", TroopKind.CombatTroop, TroopRole.Cavalry, "empire", 21, 4, mounted: true)
        };

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "Vlandia", null, "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("battania", "SandBoxCore", "spcultures.xml", "Battania", null, "Battania", true, false, null, null, null, null),
            new CultureDefinition("khuzait", "SandBoxCore", "spcultures.xml", "Khuzait", null, "Khuzait", true, false, null, null, null, null),
            new CultureDefinition("aserai", "SandBoxCore", "spcultures.xml", "Aserai", null, "Aserai", true, false, null, null, null, null),
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null),
            new CultureDefinition("mountain_bandits", "SandBox", "spcultures.xml", "Mountain Bandits", null, "Mountain Bandits", false, true, null, null, null, null),
            new CultureDefinition("steppe_bandits", "SandBox", "spcultures.xml", "Steppe Bandits", null, "Steppe Bandits", false, true, null, null, null, null)
        };

        var localizations = new[]
        {
            new TroopLocalization("main_hero", "loc_main_hero", "tr", "Oyuncu", "SandBoxCore"),
            new TroopLocalization("vlandian_recruit", "loc_vlandian_recruit", "tr", "Vlandiya Acemisi", "SandBoxCore"),
            new TroopLocalization("vlandian_squire", "loc_vlandian_squire", "tr", "Vlandiya Silahtarı", "SandBoxCore"),
            new TroopLocalization("vlandian_gallant", "loc_vlandian_gallant", "tr", "Vlandiya Yiğidi", "SandBoxCore"),
            new TroopLocalization("vlandian_vanguard", "loc_vlandian_vanguard", "tr", "Vlandiya Öncüsü", "SandBoxCore"),
            new TroopLocalization("vlandian_champion", "loc_vlandian_champion", "tr", "Vlandiya Şampiyonu", "SandBoxCore"),
            new TroopLocalization("vlandian_banner_knight", "loc_vlandian_banner_knight", "tr", "Vlandiya Sancak Şövalyesi", "SandBoxCore"),
            new TroopLocalization("vlandian_billman", "loc_vlandian_billman", "tr", "Vlandiya Baltalısı", "SandBoxCore"),
            new TroopLocalization("vlandian_sergeant", "loc_vlandian_sergeant", "tr", "Vlandiya Çavuşu", "SandBoxCore"),
            new TroopLocalization("vlandian_pikeman", "loc_vlandian_pikeman", "tr", "Vlandiya Mızraklısı", "SandBoxCore"),
            new TroopLocalization("mountain_bandits_chief", "loc_mountain_bandits_chief", "tr", "Eşkıya", "SandBox"),
            new TroopLocalization("mountain_bandits_raider", "loc_mountain_bandits_raider", "tr", "Soyguncu", "SandBox"),
            new TroopLocalization("steppe_bandits_chief", "loc_steppe_bandits_chief", "tr", "Akıncı", "SandBox"),
            new TroopLocalization("guard_infantry_a", "loc_guard_infantry_a", "tr", "Muhafız", "SandBoxCore"),
            new TroopLocalization("guard_cavalry_b", "loc_guard_cavalry_b", "tr", "Muhafız", "SandBoxCore")
        };

        var stats = new ExtractionStatistics(16, 16, 0, 0, 14, 1, 0, 1, 7, 0, 0, 0, 16, 15, 15, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "phase7-test-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
        return new GameDataDataset(manifest, cultures, Array.Empty<ItemDefinition>(), Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(), troops, localizations);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
