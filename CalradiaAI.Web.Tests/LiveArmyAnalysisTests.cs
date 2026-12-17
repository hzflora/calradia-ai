using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.Extensions.DependencyInjection;

internal static class LiveArmyAnalysisTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 17, 14, 0, 0, TimeSpan.Zero));
        var repoProvider = SharedGameDataRepositoryProvider.FromDataset(BuildPhase6Dataset());
        var options = new DashboardOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            MonitorPollInterval = TimeSpan.FromSeconds(1)
        };

        // 1. Verify DI wires ONE shared singleton ITroopRepository for both GameDataMetadataProvider and LiveArmyAnalysisService
        await using var server = await RunningDashboard.StartAsync(
            webContentRoot,
            clock,
            options,
            repositoryProviderOverride: repoProvider);

        var diRepoProvider = server.Services.GetRequiredService<IGameDataRepositoryProvider>();
        var diMeta = (GameDataMetadataProvider)server.Services.GetRequiredService<IGameDataMetadataProvider>();
        var diAnalysis = (LiveArmyAnalysisService)server.Services.GetRequiredService<ILiveArmyAnalysisService>();

        Require(ReferenceEquals(diRepoProvider, repoProvider), "DI did not use the singleton IGameDataRepositoryProvider.");
        Require(diRepoProvider.LoadCount == 1, $"Expected LoadCount=1, got {diRepoProvider.LoadCount}.");
        Require(diMeta.SharedRepository is not null && ReferenceEquals(diMeta.SharedRepository, diAnalysis.SharedRepository),
            "GameDataMetadataProvider and LiveArmyAnalysisService must share the exact same ITroopRepository instance.");

        using var http = server.CreateHttpClient();

        // 2. Security & Cache-Control: no-store + loopback Host/Origin guard
        using (var initResp = await http.GetAsync("/api/snapshot/latest/army-analysis"))
        {
            Require(initResp.StatusCode == HttpStatusCode.OK, $"Initial army-analysis expected 200, got {(int)initResp.StatusCode}.");
            Require(initResp.Headers.CacheControl?.NoStore == true, "army-analysis must return Cache-Control: no-store.");
            using var doc = JsonDocument.Parse(await initResp.Content.ReadAsStringAsync());
            var r = doc.RootElement;
            Require(r.GetProperty("contractVersion").GetInt32() == 1 &&
                    r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.NoActiveCampaign &&
                    !r.GetProperty("hasActiveCampaign").GetBoolean() &&
                    r.GetProperty("report").ValueKind == JsonValueKind.Null &&
                    r.GetProperty("gameDataContext").GetProperty("isAvailable").GetBoolean(),
                "Initial noActiveCampaign response mismatch.");
        }

        using (var badOriginReq = new HttpRequestMessage(HttpMethod.Get, "/api/snapshot/latest/army-analysis"))
        {
            badOriginReq.Headers.Add("Origin", "https://evil.example");
            var badOriginResp = await http.SendAsync(badOriginReq);
            Require(badOriginResp.StatusCode == HttpStatusCode.Forbidden, "External Origin must receive 403 on army-analysis.");
        }

        // 3. V1 snapshot -> notIncludedInSchema, report = null
        await PostOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "p6-v1",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 5000,
            TroopCount = 29
        });
        using (var v1Doc = await GetAnalysisDocAsync(http))
        {
            var r = v1Doc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.NotIncludedInSchema &&
                    r.GetProperty("schemaVersion").GetInt32() == 1 &&
                    r.GetProperty("report").ValueKind == JsonValueKind.Null,
                "V1 snapshot must return notIncludedInSchema with null report.");
        }

        // 4. Unavailable roster -> rosterUnavailable, report = null (never fabricated zero)
        await PostOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p6-unavail",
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
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            }
        });
        using (var unavailDoc = await GetAnalysisDocAsync(http))
        {
            var r = unavailDoc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.RosterUnavailable &&
                    r.GetProperty("report").ValueKind == JsonValueKind.Null &&
                    r.GetProperty("rosterContext").GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null &&
                    r.GetProperty("rosterContext").GetProperty("captureDiagnostics").GetArrayLength() == 1,
                "Unavailable roster must return rosterUnavailable with null report and null counts.");
        }

        // 5. Complete empty roster -> available with genuine zero report (NOT unavailable)
        await PostOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p6-empty",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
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
        using (var emptyDoc = await GetAnalysisDocAsync(http))
        {
            var r = emptyDoc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.Available &&
                    r.GetProperty("report").ValueKind == JsonValueKind.Object &&
                    r.GetProperty("report").GetProperty("totals").GetProperty("totalReportedMembers").GetInt32() == 0 &&
                    r.GetProperty("report").GetProperty("totals").GetProperty("combatTroopCount").GetInt32() == 0 &&
                    r.GetProperty("report").GetProperty("tierDistribution").GetProperty("weightedAverageCombatTier").ValueKind == JsonValueKind.Null,
                "Complete empty roster must return available genuine-zero analysis with null weighted average tier.");
        }

        // 6. Real-save 29-member V5 fixture (WITH wounded members + 15 separate prisoners to prove wounded inclusion & prisoner exclusion!)
        var realSaveV5 = BuildRealSave29V5Snapshot(clock.GetUtcNow());
        await PostOkAsync(http, realSaveV5);
        using (var doc = await GetAnalysisDocAsync(http))
        {
            var r = doc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.Available &&
                    r.GetProperty("schemaVersion").GetInt32() == 5 &&
                    !r.GetProperty("isPartial").GetBoolean() &&
                    !r.GetProperty("isStale").GetBoolean() &&
                    r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Live,
                "Real-save V5 analysis envelope mismatch.");

            // Roster context preserves wounded count (6) while analyzedMemberCount includes wounded (29, NEVER 23 and NEVER 44 with prisoners!)
            var rc = r.GetProperty("rosterContext");
            Require(rc.GetProperty("capturedTotalCount").GetInt32() == 29 &&
                    rc.GetProperty("capturedWoundedCount").GetInt32() == 6 &&
                    rc.GetProperty("analyzedMemberCount").GetInt32() == 29 &&
                    !rc.GetProperty("hasCaptureDiscrepancy").GetBoolean(),
                "Wounded members must stay included in analyzedMemberCount (29) and prisoners (15) must stay excluded.");

            var rep = r.GetProperty("report");
            Require(!rep.GetProperty("profileState").GetProperty("isActive").GetBoolean(),
                "No default profile may be active.");

            var totals = rep.GetProperty("totals");
            Require(totals.GetProperty("totalReportedMembers").GetInt32() == 29 &&
                    totals.GetProperty("combatTroopCount").GetInt32() == 26 &&
                    totals.GetProperty("heroCount").GetInt32() == 3 &&
                    totals.GetProperty("resolvedCount").GetInt32() == 29 &&
                    totals.GetProperty("unresolvedCount").GetInt32() == 0,
                "Real-save 29-member totals mismatch.");

            var roles = rep.GetProperty("roleDistribution");
            Require(roles.GetProperty("combatDenominator").GetInt32() == 26, "Combat role denominator must be 26.");
            var roleByKey = roles.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("role").GetString()!);
            Require(roleByKey["Infantry"].GetProperty("count").GetInt32() == 9 &&
                    roleByKey["Infantry"].GetProperty("percentage").GetDecimal() == 34.62m &&
                    roleByKey["Cavalry"].GetProperty("count").GetInt32() == 17 &&
                    roleByKey["Cavalry"].GetProperty("percentage").GetDecimal() == 65.38m &&
                    roleByKey["Special"].GetProperty("count").GetInt32() == 0,
                "Real-save combat role distribution mismatch (Heroes must not enter Special combat count).");

            var tiers = rep.GetProperty("tierDistribution");
            Require(tiers.GetProperty("combatTroopDenominator").GetInt32() == 26 &&
                    tiers.GetProperty("weightedAverageCombatTier").GetDecimal() == 4.62m &&
                    tiers.GetProperty("missingTierCombatTroopCount").GetInt32() == 0,
                "Real-save weighted average combat tier must be 4.62.");

            var cultures = rep.GetProperty("cultureDistribution");
            Require(cultures.GetProperty("resolvedDenominator").GetInt32() == 29, "Culture resolvedDenominator must be 29.");
            var cultById = cultures.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("cultureId").GetString() ?? "<null>");
            Require(cultById["vlandia"].GetProperty("displayNameTr").GetString() == "Vlandiya" &&
                    cultById["vlandia"].GetProperty("totalResolvedCount").GetInt32() == 20 &&
                    cultById["vlandia"].GetProperty("percentageOfResolvedMembers").GetDecimal() == 68.97m &&
                    cultById["mountain_bandits"].GetProperty("displayNameTr").GetString() == "Dağ Haydutları" &&
                    cultById["mountain_bandits"].GetProperty("totalResolvedCount").GetInt32() == 7 &&
                    cultById["mountain_bandits"].GetProperty("percentageOfResolvedMembers").GetDecimal() == 24.14m &&
                    cultById["aserai"].GetProperty("displayNameTr").GetString() == "Aseray" &&
                    cultById["aserai"].GetProperty("totalResolvedCount").GetInt32() == 1 &&
                    cultById["aserai"].GetProperty("percentageOfResolvedMembers").GetDecimal() == 3.45m &&
                    cultById["khuzait"].GetProperty("displayNameTr").GetString() == "Kuzait" &&
                    cultById["khuzait"].GetProperty("totalResolvedCount").GetInt32() == 1 &&
                    cultById["khuzait"].GetProperty("percentageOfResolvedMembers").GetDecimal() == 3.45m,
                "Real-save Turkish culture distribution mismatch (Geralt must override static battania with Vlandiya).");

            var caps = rep.GetProperty("equipmentCapabilities");
            Require(caps.GetProperty("overlapNoticeTr").GetString() == LiveArmyAnalysisService.CapabilityOverlapNoticeTr &&
                    caps.GetProperty("combatTroopDenominator").GetInt32() == 26,
                "Equipment capabilities overlap notice or denominator mismatch.");
        }

        // 7. Missing Hero culture, custom unknown Hero culture, unknown non-Hero troop, and Partial capture
        var edgeV5 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "p6-partial-edge",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 12,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Partial,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = null },
                    new PartyRosterEntry { TroopStringId = "CharacterObject_9501", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Gezgin", RuntimeCultureId = "mod_custom_culture" },
                    new PartyRosterEntry { TroopStringId = "mod_unknown.pikeman", Count = 4, WoundedCount = 1, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null },
                    new PartyRosterEntry { TroopStringId = "vlandian_sergeant", Count = 3, WoundedCount = 0, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null }
                },
                CapturedTotalCount = 9,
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
        };
        await PostOkAsync(http, edgeV5);
        using (var edgeDoc = await GetAnalysisDocAsync(http))
        {
            var r = edgeDoc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.Available &&
                    r.GetProperty("isPartial").GetBoolean() &&
                    r.GetProperty("rosterContext").GetProperty("parentTroopCount").GetInt32() == 12 &&
                    r.GetProperty("rosterContext").GetProperty("capturedTotalCount").GetInt32() == 9,
                "Partial roster flags or totals mismatch.");

            var rep = r.GetProperty("report");
            Require(rep.GetProperty("totals").GetProperty("unresolvedCount").GetInt32() == 4 &&
                    rep.GetProperty("totals").GetProperty("heroCount").GetInt32() == 2 &&
                    rep.GetProperty("totals").GetProperty("combatTroopCount").GetInt32() == 3,
                "Edge totals mismatch.");

            var cultById = rep.GetProperty("cultureDistribution").GetProperty("entries").EnumerateArray()
                .ToDictionary(e => e.GetProperty("cultureId").GetString() ?? "<null>");
            Require(cultById.ContainsKey("<null>") && cultById["<null>"].GetProperty("displayNameTr").GetString() == "Bilinmiyor / Eksik",
                "Missing runtime Hero culture must map to Bilinmiyor / Eksik without falling back to static battania.");
            Require(cultById.ContainsKey("mod_custom_culture") && cultById["mod_custom_culture"].GetProperty("displayNameTr").GetString() == "mod_custom_culture",
                "Unknown custom runtime culture must be preserved verbatim.");

            var diags = rep.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("code").GetString()).ToHashSet();
            Require(diags.Contains("UnresolvedTroopId") && diags.Contains("MissingRuntimeHeroCulture"),
                "Expected UnresolvedTroopId and MissingRuntimeHeroCulture diagnostics.");
        }

        // 8. Stale snapshot preserves analysis and marks isStale = true
        clock.Advance(TimeSpan.FromSeconds(11));
        using (var staleDoc = await GetAnalysisDocAsync(http))
        {
            var r = staleDoc.RootElement;
            Require(r.GetProperty("availability").GetString() == ArmyAnalysisAvailability.Available &&
                    r.GetProperty("isStale").GetBoolean() &&
                    r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Stale &&
                    r.GetProperty("report").ValueKind == JsonValueKind.Object,
                "Stale snapshot must preserve analysis and mark isStale=true.");
        }

        // 9. Main-menu clearing immediately clears analysis (proves zero secondary snapshot cache)
        await PostOkAsync(http, new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "p6-partial-edge",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateMainMenu
        });
        using (var clearedDoc = await GetAnalysisDocAsync(http))
        {
            Require(clearedDoc.RootElement.GetProperty("availability").GetString() == ArmyAnalysisAvailability.NoActiveCampaign &&
                    clearedDoc.RootElement.GetProperty("report").ValueKind == JsonValueKind.Null,
                "Main-menu clearing must immediately clear army analysis.");
        }

        // 10. Verify repository was STILL only loaded once across all requests
        Require(diRepoProvider.LoadCount == 1, "GameData repository LoadCount changed after requests.");

        // 11. Unavailable GameData must NOT crash startup and must return explicit gameDataUnavailable without stack trace
        var missingPathOptions = new DashboardOptions
        {
            GameDataFilePath = Path.Combine(Path.GetTempPath(), $"missing-p6-gamedata-{Guid.NewGuid():N}.json")
        };
        await using var noDbServer = await RunningDashboard.StartAsync(webContentRoot, clock, missingPathOptions);
        var noDbRepoProvider = noDbServer.Services.GetRequiredService<IGameDataRepositoryProvider>();
        Require(!noDbRepoProvider.IsAvailable && noDbRepoProvider.LoadCount == 0,
            "Unavailable GameData server must report IsAvailable=false and LoadCount=0.");

        using var noDbHttp = noDbServer.CreateHttpClient();
        await PostOkAsync(noDbHttp, BuildRealSave29V5Snapshot(clock.GetUtcNow()));
        var noDbRaw = await noDbHttp.GetStringAsync("/api/snapshot/latest/army-analysis");
        Require(!noDbRaw.Contains("Exception", StringComparison.OrdinalIgnoreCase) &&
                !noDbRaw.Contains("missing-p6-gamedata", StringComparison.OrdinalIgnoreCase),
            "Unavailable GameData response must never leak exception details or file paths.");
        using var noDbDoc = JsonDocument.Parse(noDbRaw);
        Require(noDbDoc.RootElement.GetProperty("availability").GetString() == ArmyAnalysisAvailability.GameDataUnavailable &&
                noDbDoc.RootElement.GetProperty("report").ValueKind == JsonValueKind.Null &&
                !noDbDoc.RootElement.GetProperty("gameDataContext").GetProperty("isAvailable").GetBoolean(),
            "Unavailable GameData must return availability=gameDataUnavailable and null report.");
    }

    private static CampaignSnapshot BuildRealSave29V5Snapshot(DateTimeOffset utcNow) => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV5,
        SessionId = "p6-realsave-29",
        CapturedAtUtc = utcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 1_500_000_000,
        TroopCount = 29,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "vlandian_vanguard", Count = 10, WoundedCount = 2, IsHero = false },
                new PartyRosterEntry { TroopStringId = "vlandian_sergeant", Count = 5, WoundedCount = 1, IsHero = false },
                new PartyRosterEntry { TroopStringId = "mountain_bandits_chief", Count = 4, WoundedCount = 1, IsHero = false },
                new PartyRosterEntry { TroopStringId = "mountain_bandits_raider", Count = 3, WoundedCount = 1, IsHero = false },
                new PartyRosterEntry { TroopStringId = "vlandian_champion", Count = 3, WoundedCount = 0, IsHero = false },
                new PartyRosterEntry { TroopStringId = "vlandian_pikeman", Count = 1, WoundedCount = 0, IsHero = false },
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "CharacterObject_2931", Count = 1, WoundedCount = 1, IsHero = true, RuntimeDisplayName = "Bilgiç Arshul", RuntimeCultureId = "khuzait" },
                new PartyRosterEntry { TroopStringId = "CharacterObject_3766", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Baharat Tüccarı Janab", RuntimeCultureId = "aserai" }
            },
            CapturedTotalCount = 29,
            CapturedWoundedCount = 6,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "vlandian_sergeant", Count = 14, IsHero = false },
                new PrisonerRosterEntry { TroopStringId = "CharacterObject_9900", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Lord", RuntimeCultureId = "empire" }
            },
            CapturedTotalCount = 15,
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    private static GameDataDataset BuildPhase6Dataset()
    {
        var emptyCaps = new TroopCapabilities(false, null, false, false, false, false, false, false, 1);
        var cavCaps = new TroopCapabilities(true, "Horse", false, false, true, true, false, false, 3);
        var infCaps = new TroopCapabilities(false, null, false, false, true, true, false, false, 3);
        var pikeCaps = new TroopCapabilities(false, null, false, false, false, true, true, false, 2);
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();
        var emptyUpgrades = Array.Empty<TroopUpgradeTarget>();

        var troops = new[]
        {
            new TroopDefinition("main_hero", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Eren", null, "Eren", "battania", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 1, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_vanguard", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Vanguard", "vv_k", "Vlandian Vanguard", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 26, 5, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_sergeant", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Sergeant", "vs_k", "Vlandian Sergeant", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, infCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("mountain_bandits_chief", "SandBox", "bandits.xml", "Singleplayer", "Highwayman", "mbc_k", "Highwayman", "mountain_bandits", "Bandit", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 21, 4, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("mountain_bandits_raider", "SandBox", "bandits.xml", "Singleplayer", "Brigand", "mbr_k", "Brigand", "mountain_bandits", "Bandit", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 16, 3, false, false, false, false, false, false, false, null, infCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_champion", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Champion", "vc_k", "Vlandian Champion", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 26, 5, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_pikeman", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Pikeman", "vp_k", "Vlandian Pikeman", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, pikeCaps, emptySkills, emptyEquip, emptyUpgrades)
        };

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "Vlandia", null, "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("battania", "SandBoxCore", "spcultures.xml", "Battania", null, "Battania", true, false, null, null, null, null),
            new CultureDefinition("mountain_bandits", "SandBox", "spcultures.xml", "Mountain Bandits", null, "Mountain Bandits", false, true, null, null, null, null),
            new CultureDefinition("khuzait", "SandBoxCore", "spcultures.xml", "Khuzait", null, "Khuzait", true, false, null, null, null, null),
            new CultureDefinition("aserai", "SandBoxCore", "spcultures.xml", "Aserai", null, "Aserai", true, false, null, null, null, null)
        };

        var locs = new[]
        {
            new TroopLocalization("vlandian_vanguard", "vv_k", "tr", "Vlandiya Öncüsü", "SandBoxCore"),
            new TroopLocalization("vlandian_sergeant", "vs_k", "tr", "Vlandiya Çavuşu", "SandBoxCore"),
            new TroopLocalization("mountain_bandits_chief", "mbc_k", "tr", "Eşkıya", "SandBox"),
            new TroopLocalization("mountain_bandits_raider", "mbr_k", "tr", "Soyguncu", "SandBox"),
            new TroopLocalization("vlandian_champion", "vc_k", "tr", "Vlandiya Şampiyonu", "SandBoxCore"),
            new TroopLocalization("vlandian_pikeman", "vp_k", "tr", "Vlandiya Mızraklısı", "SandBoxCore")
        };

        var stats = new ExtractionStatistics(7, 7, 0, 0, 6, 1, 0, 0, 5, 0, 0, 0, 6, 6, 6, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "phase6-web-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
        return new GameDataDataset(manifest, cultures, Array.Empty<ItemDefinition>(), Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(), troops, locs);
    }

    private static async Task PostOkAsync(HttpClient http, CampaignSnapshot snapshot)
    {
        var resp = await http.PostAsync("/api/snapshots", new StringContent(CampaignSnapshotSerializer.Serialize(snapshot), Encoding.UTF8, "application/json"));
        Require(resp.StatusCode == HttpStatusCode.OK, $"Snapshot POST failed with HTTP {(int)resp.StatusCode}.");
    }

    private static async Task<JsonDocument> GetAnalysisDocAsync(HttpClient http)
    {
        var resp = await http.GetAsync("/api/snapshot/latest/army-analysis");
        Require(resp.StatusCode == HttpStatusCode.OK, $"GET /api/snapshot/latest/army-analysis failed: {(int)resp.StatusCode}.");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
