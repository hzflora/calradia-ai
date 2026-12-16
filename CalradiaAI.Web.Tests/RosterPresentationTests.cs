using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;

internal static class RosterPresentationTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 18, 0, 0, TimeSpan.Zero));
        var provider = GameDataMetadataProvider.FromDataset(BuildSyntheticDataset());
        var options = new DashboardOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            MonitorPollInterval = TimeSpan.FromSeconds(1)
        };

        await using var server = await RunningDashboard.StartAsync(webContentRoot, clock, options, metadataProviderOverride: provider);
        using var http = server.CreateHttpClient();

        // 0. Static hosting security: gamedata.json must never be served statically
        var staticLeak = await http.GetAsync("/gamedata.json");
        Require(staticLeak.StatusCode == HttpStatusCode.NotFound, "Raw gamedata.json must never be exposed via static file hosting.");

        // 1. Initial no-active-campaign state
        using (var initDoc = await GetRosterDetailsDocAsync(http))
        {
            var r = initDoc.RootElement;
            Require(!r.GetProperty("hasActiveCampaign").GetBoolean(), "Initial state must have hasActiveCampaign=false.");
            Require(r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Waiting, "Initial freshness must be waiting.");
            Require(r.GetProperty("metadataAvailable").GetBoolean(), "Synthetic metadata provider should report metadataAvailable=true.");
            Require(r.GetProperty("regularRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.NoActiveCampaign,
                "Initial regularRoster availability must be noActiveCampaign.");
            Require(r.GetProperty("prisonerRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.NoActiveCampaign,
                "Initial prisonerRoster availability must be noActiveCampaign.");
            Require(r.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null,
                "Initial prisoner capturedTotalCount must be null (never false 0).");
        }

        // 2. V1 snapshot: neither detailed regular roster nor prisoner roster included; NO false 0 prisoners
        var v1 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "w4-v1",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 5000,
            TroopCount = 29
        };
        await PostSnapshotOkAsync(http, v1);
        using (var v1Doc = await GetRosterDetailsDocAsync(http))
        {
            var r = v1Doc.RootElement;
            Require(r.GetProperty("hasActiveCampaign").GetBoolean() && r.GetProperty("schemaVersion").GetInt32() == 1, "V1 metadata mismatch.");
            Require(r.GetProperty("parentTroopCount").GetInt32() == 29, "V1 parentTroopCount mismatch.");
            Require(r.GetProperty("regularRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.NotIncludedInSchema,
                "V1 regularRoster must be notIncludedInSchema.");
            Require(r.GetProperty("prisonerRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.NotIncludedInSchema,
                "V1 prisonerRoster must be notIncludedInSchema.");
            Require(r.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null,
                "V1 prisonerRoster.capturedTotalCount must be null (never false 0).");
        }

        // 3. V2 snapshot: regular roster included, prisoner roster NOT included (NO false 0 prisoners)
        var v2 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "w4-v2",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceDemo,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Demo Komutan",
            Gold = 1200,
            TroopCount = 15,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 10, WoundedCount = 3 },
                    new PartyRosterEntry { TroopStringId = "battanian_fian_champion", Count = 5, WoundedCount = 0 }
                },
                CapturedTotalCount = 15,
                CapturedWoundedCount = 3,
                DiagnosticCodes = Array.Empty<string>()
            }
        };
        await PostSnapshotOkAsync(http, v2);
        using (var v2Doc = await GetRosterDetailsDocAsync(http))
        {
            var r = v2Doc.RootElement;
            Require(r.GetProperty("schemaVersion").GetInt32() == 2 && r.GetProperty("isDemo").GetBoolean() && r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Demo,
                "V2 demo labeling mismatch.");
            Require(r.GetProperty("regularRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.Included &&
                    r.GetProperty("regularRoster").GetProperty("capturedTotalCount").GetInt32() == 15 &&
                    r.GetProperty("regularRoster").GetProperty("capturedWoundedCount").GetInt32() == 3 &&
                    r.GetProperty("regularRoster").GetProperty("capturedNonWoundedCount").GetInt32() == 12,
                "V2 regularRoster totals mismatch.");
            Require(r.GetProperty("prisonerRoster").GetProperty("dataAvailability").GetString() == RosterDataAvailability.NotIncludedInSchema &&
                    r.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null,
                "V2 prisonerRoster must be notIncludedInSchema with null count (never false 0).");
        }

        // 4. Valid V3 Complete regular + Complete prisoner rosters (overlapping TroopStringId, unknown modded troop, missing TR, missing tier/role)
        var v3Complete = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "w4-v3-complete",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Gold = 1_500_000_000,
            TroopCount = 30,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 15, WoundedCount = 4 },
                    new PartyRosterEntry { TroopStringId = "no_tr_archer", Count = 6, WoundedCount = 2 },
                    new PartyRosterEntry { TroopStringId = "missing_tier_unit", Count = 4, WoundedCount = 0 },
                    new PartyRosterEntry { TroopStringId = "mod_custom.royal_guard", Count = 5, WoundedCount = 1 }
                },
                CapturedTotalCount = 30,
                CapturedWoundedCount = 7,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PrisonerRosterEntry { TroopStringId = "imperial_legionary", Count = 3 },
                    new PrisonerRosterEntry { TroopStringId = "looter", Count = 14 },
                    new PrisonerRosterEntry { TroopStringId = "mod_custom.bandit_chief", Count = 2 }
                },
                CapturedTotalCount = 19,
                DiagnosticCodes = Array.Empty<string>()
            }
        };
        await PostSnapshotOkAsync(http, v3Complete);
        using (var v3Doc = await GetRosterDetailsDocAsync(http))
        {
            var r = v3Doc.RootElement;
            Require(r.GetProperty("schemaVersion").GetInt32() == 3 &&
                    r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Live &&
                    !r.GetProperty("isStale").GetBoolean() &&
                    !r.GetProperty("isDemo").GetBoolean(),
                "V3 live freshness mismatch.");
            // Prisoners (19) NEVER included in regular parentTroopCount (30) or regularRoster.capturedTotalCount (30)
            Require(r.GetProperty("parentTroopCount").GetInt32() == 30, "Prisoners polluted parentTroopCount.");

            var rr = r.GetProperty("regularRoster");
            Require(rr.GetProperty("captureStatus").GetString() == "Complete" &&
                    rr.GetProperty("capturedTotalCount").GetInt32() == 30 &&
                    rr.GetProperty("capturedWoundedCount").GetInt32() == 7 &&
                    rr.GetProperty("capturedNonWoundedCount").GetInt32() == 23 &&
                    rr.GetProperty("distinctTroopTypeCount").GetInt32() == 4 &&
                    rr.GetProperty("woundedTroopTypeCount").GetInt32() == 3,
                "V3 regularRoster summary mismatch.");

            var regEntries = rr.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            // Known Turkish troop + Turkish culture localization
            var leg = regEntries["imperial_legionary"];
            Require(leg.GetProperty("displayName").GetString() == "İmparatorluk Lejyoneri" &&
                    leg.GetProperty("isMetadataResolved").GetBoolean() &&
                    leg.GetProperty("hasTurkishLocalization").GetBoolean() &&
                    leg.GetProperty("troopKind").GetString() == "CombatTroop" &&
                    leg.GetProperty("troopRole").GetString() == "Infantry" &&
                    leg.GetProperty("cultureDisplayName").GetString() == "İmparatorluk" &&
                    leg.GetProperty("tier").GetInt32() == 5 &&
                    leg.GetProperty("count").GetInt32() == 15 &&
                    leg.GetProperty("woundedCount").GetInt32() == 4 &&
                    leg.GetProperty("nonWoundedCount").GetInt32() == 11,
                "Known troop metadata resolution failed for imperial_legionary.");

            // Missing Turkish localization -> English fallback, hasTurkishLocalization=false
            var noTr = regEntries["no_tr_archer"];
            Require(noTr.GetProperty("displayName").GetString() == "Western Bowman" &&
                    noTr.GetProperty("isMetadataResolved").GetBoolean() &&
                    !noTr.GetProperty("hasTurkishLocalization").GetBoolean() &&
                    noTr.GetProperty("cultureDisplayName").GetString() == "Batanya",
                "Missing Turkish localization fallback failed.");

            // Missing tier / Unknown role -> tier=null (not 0), troopRole="Unknown"
            var noTier = regEntries["missing_tier_unit"];
            Require(noTier.GetProperty("tier").ValueKind == JsonValueKind.Null &&
                    noTier.GetProperty("troopRole").GetString() == "Unknown" &&
                    noTier.GetProperty("cultureDisplayName").GetString() == "Custom Realm",
                "Missing tier/role/custom-culture handling failed.");

            // Unknown modded troop -> StringId fallback, isMetadataResolved=false, null metadata, intact counts
            var modded = regEntries["mod_custom.royal_guard"];
            Require(modded.GetProperty("displayName").GetString() == "mod_custom.royal_guard" &&
                    !modded.GetProperty("isMetadataResolved").GetBoolean() &&
                    modded.GetProperty("troopKind").ValueKind == JsonValueKind.Null &&
                    modded.GetProperty("troopRole").ValueKind == JsonValueKind.Null &&
                    modded.GetProperty("cultureDisplayName").ValueKind == JsonValueKind.Null &&
                    modded.GetProperty("tier").ValueKind == JsonValueKind.Null &&
                    modded.GetProperty("count").GetInt32() == 5 &&
                    modded.GetProperty("woundedCount").GetInt32() == 1 &&
                    modded.GetProperty("nonWoundedCount").GetInt32() == 4,
                "Unknown modded troop fallback failed.");

            // Separate prisoner roster
            var pr = r.GetProperty("prisonerRoster");
            Require(pr.GetProperty("dataAvailability").GetString() == RosterDataAvailability.Included &&
                    pr.GetProperty("captureStatus").GetString() == "Complete" &&
                    pr.GetProperty("capturedTotalCount").GetInt32() == 19 &&
                    pr.GetProperty("distinctPrisonerTypeCount").GetInt32() == 3,
                "V3 prisonerRoster totals mismatch.");
            var prisEntries = pr.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            Require(prisEntries["looter"].GetProperty("displayName").GetString() == "Çapulcu" &&
                    prisEntries["looter"].GetProperty("cultureDisplayName").GetString() == "Çapulcular" &&
                    prisEntries["looter"].GetProperty("count").GetInt32() == 14 &&
                    !prisEntries["looter"].TryGetProperty("woundedCount", out _),
                "Prisoner entry localization or schema separation failed.");
            Require(prisEntries["imperial_legionary"].GetProperty("count").GetInt32() == 3,
                "Overlapping prisoner TroopStringId must stay separate from regular roster count.");
            Require(prisEntries["mod_custom.bandit_chief"].GetProperty("displayName").GetString() == "mod_custom.bandit_chief" &&
                    !prisEntries["mod_custom.bandit_chief"].GetProperty("isMetadataResolved").GetBoolean(),
                "Unknown modded prisoner fallback failed.");
        }

        // 5. Empty Complete V3 prisoner roster -> genuine verified 0 prisoners
        var v3EmptyPrisoners = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "w4-v3-empty-pris",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 10,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 10, WoundedCount = 0 } },
                CapturedTotalCount = 10,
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
        };
        await PostSnapshotOkAsync(http, v3EmptyPrisoners);
        using (var emptyPrisDoc = await GetRosterDetailsDocAsync(http))
        {
            var pr = emptyPrisDoc.RootElement.GetProperty("prisonerRoster");
            Require(pr.GetProperty("dataAvailability").GetString() == RosterDataAvailability.Included &&
                    pr.GetProperty("captureStatus").GetString() == "Complete" &&
                    pr.GetProperty("capturedTotalCount").GetInt32() == 0 &&
                    pr.GetProperty("entries").GetArrayLength() == 0,
                "Empty Complete prisoner roster must expose genuine capturedTotalCount=0.");
        }

        // 6. Partial regular + Partial prisoner rosters
        var v3Partial = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "w4-v3-partial",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 25,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Partial,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 2 } },
                CapturedTotalCount = 18,
                CapturedWoundedCount = 2,
                DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureIncomplete }
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Partial,
                Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 4 } },
                CapturedTotalCount = 4,
                DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped, PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete }
            }
        };
        await PostSnapshotOkAsync(http, v3Partial);
        using (var partialDoc = await GetRosterDetailsDocAsync(http))
        {
            var r = partialDoc.RootElement;
            Require(r.GetProperty("parentTroopCount").GetInt32() == 25, "Partial parentTroopCount mismatch.");
            Require(r.GetProperty("regularRoster").GetProperty("captureStatus").GetString() == "Partial" &&
                    r.GetProperty("regularRoster").GetProperty("capturedTotalCount").GetInt32() == 18 &&
                    r.GetProperty("regularRoster").GetProperty("diagnosticCodes").GetArrayLength() == 1,
                "Partial regularRoster mismatch.");
            Require(r.GetProperty("prisonerRoster").GetProperty("captureStatus").GetString() == "Partial" &&
                    r.GetProperty("prisonerRoster").GetProperty("capturedTotalCount").GetInt32() == 4 &&
                    r.GetProperty("prisonerRoster").GetProperty("diagnosticCodes").GetArrayLength() == 2,
                "Partial prisonerRoster mismatch.");
        }

        // 7. Unavailable regular + Unavailable prisoner rosters (must NOT expose false 0 totals)
        var v3Unavailable = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "w4-v3-unavail",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 25,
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
        };
        await PostSnapshotOkAsync(http, v3Unavailable);
        using (var unavailDoc = await GetRosterDetailsDocAsync(http))
        {
            var rr = unavailDoc.RootElement.GetProperty("regularRoster");
            var pr = unavailDoc.RootElement.GetProperty("prisonerRoster");
            Require(rr.GetProperty("captureStatus").GetString() == "Unavailable" &&
                    rr.GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null &&
                    rr.GetProperty("capturedWoundedCount").ValueKind == JsonValueKind.Null,
                "Unavailable regularRoster must return null totals.");
            Require(pr.GetProperty("captureStatus").GetString() == "Unavailable" &&
                    pr.GetProperty("capturedTotalCount").ValueKind == JsonValueKind.Null,
                "Unavailable prisonerRoster must return null total.");
        }

        // 8. Snapshot replacement + Stale freshness (retains original timestamp, never labeled live)
        v3Complete.CapturedAtUtc = clock.GetUtcNow();
        await PostSnapshotOkAsync(http, v3Complete);
        clock.Advance(TimeSpan.FromSeconds(11));
        using (var staleDoc = await GetRosterDetailsDocAsync(http))
        {
            var r = staleDoc.RootElement;
            Require(r.GetProperty("isStale").GetBoolean() &&
                    r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Stale &&
                    r.GetProperty("regularRoster").GetProperty("entries").GetArrayLength() == 4 &&
                    r.GetProperty("prisonerRoster").GetProperty("entries").GetArrayLength() == 3,
                "Stale V3 roster-details must preserve retained entries and mark dataFreshness=stale.");
        }

        // 9. Main-menu clearing removes all previous campaign regular and prisoner data
        var mainMenu = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "w4-v3-complete",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateMainMenu
        };
        await PostSnapshotOkAsync(http, mainMenu);
        using (var clearedDoc = await GetRosterDetailsDocAsync(http))
        {
            var r = clearedDoc.RootElement;
            Require(!r.GetProperty("hasActiveCampaign").GetBoolean() &&
                    r.GetProperty("dataFreshness").GetString() == RosterDataFreshness.Waiting &&
                    r.GetProperty("regularRoster").GetProperty("entries").GetArrayLength() == 0 &&
                    r.GetProperty("prisonerRoster").GetProperty("entries").GetArrayLength() == 0 &&
                    r.GetProperty("parentTroopCount").ValueKind == JsonValueKind.Null,
                "Main-menu clearing must discard all prior regular and prisoner roster data.");
        }

        // 10. Missing GameData dataset graceful degradation (app does NOT crash; returns metadataAvailable=false + StringId fallback)
        var missingPathOptions = new DashboardOptions
        {
            GameDataFilePath = Path.Combine(Path.GetTempPath(), $"missing-gamedata-{Guid.NewGuid():N}.json")
        };
        await using var fallbackServer = await RunningDashboard.StartAsync(webContentRoot, clock, missingPathOptions);
        using var fallbackHttp = fallbackServer.CreateHttpClient();
        v3Complete.CapturedAtUtc = clock.GetUtcNow();
        await PostSnapshotOkAsync(fallbackHttp, v3Complete);
        using (var fallbackDoc = await GetRosterDetailsDocAsync(fallbackHttp))
        {
            var r = fallbackDoc.RootElement;
            Require(!r.GetProperty("metadataAvailable").GetBoolean() &&
                    r.GetProperty("metadataStatusCode").GetString() == "GameDataDatasetNotFound",
                "Missing GameData must report metadataAvailable=false and GameDataDatasetNotFound.");
            var firstReg = r.GetProperty("regularRoster").GetProperty("entries")[0];
            Require(firstReg.GetProperty("displayName").GetString() == "imperial_legionary" &&
                    !firstReg.GetProperty("isMetadataResolved").GetBoolean() &&
                    firstReg.GetProperty("count").GetInt32() == 15,
                "Missing GameData must preserve counts and fall back to StringId.");
        }
    }

    private static async Task PostSnapshotOkAsync(HttpClient http, CampaignSnapshot snapshot)
    {
        var json = CampaignSnapshotSerializer.Serialize(snapshot);
        var resp = await http.PostAsync("/api/snapshots", new StringContent(json, Encoding.UTF8, "application/json"));
        Require(resp.StatusCode == HttpStatusCode.OK, $"Snapshot POST failed with HTTP {(int)resp.StatusCode}.");
    }

    private static async Task<JsonDocument> GetRosterDetailsDocAsync(HttpClient http)
    {
        var resp = await http.GetAsync("/api/snapshot/latest/roster-details");
        Require(resp.StatusCode == HttpStatusCode.OK, $"GET /api/snapshot/latest/roster-details failed: {(int)resp.StatusCode}");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    private static GameDataDataset BuildSyntheticDataset()
    {
        var emptyCaps = new TroopCapabilities(false, null, false, false, false, false, false, false, 1);
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();
        var emptyUpgrades = Array.Empty<TroopUpgradeTarget>();

        var troops = new[]
        {
            new TroopDefinition("imperial_legionary", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Imperial Legionary", "leg_key", "Imperial Legionary", "empire", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("battanian_fian_champion", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Battanian Fian Champion", "fian_key", "Battanian Fian Champion", "battania", "Soldier", "Ranged", TroopKind.CombatTroop, TroopRole.Archer, null, 31, 6, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("no_tr_archer", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Western Bowman", null, "Western Bowman", "battania", "Soldier", "Ranged", TroopKind.CombatTroop, TroopRole.Archer, null, 16, 3, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("missing_tier_unit", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Mysterious Unit", null, "Mysterious Unit", "custom_realm", "Soldier", null, TroopKind.CombatTroop, TroopRole.Unknown, null, null, null, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("looter", "SandBox", "bandits.xml", "Singleplayer", "Looter", "looter_key", "Looter", "looters", "Bandit", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 6, 1, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades)
        };

        var cultures = new[]
        {
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null),
            new CultureDefinition("battania", "SandBoxCore", "spcultures.xml", "Battania", null, "Battania", true, false, null, null, null, null),
            new CultureDefinition("looters", "SandBoxCore", "spcultures.xml", "Looters", null, "Looters", false, true, null, null, null, null),
            new CultureDefinition("custom_realm", "Custom", "cultures.xml", "Custom Realm", null, "Custom Realm", false, false, null, null, null, null)
        };

        var localizations = new[]
        {
            new TroopLocalization("imperial_legionary", "leg_key", "tr", "İmparatorluk Lejyoneri", "SandBoxCore"),
            new TroopLocalization("battanian_fian_champion", "fian_key", "tr", "Batanya Fian Şampiyonu", "SandBoxCore"),
            new TroopLocalization("looter", "looter_key", "tr", "Çapulcu", "SandBox")
        };

        var stats = new ExtractionStatistics(5, 5, 0, 0, 5, 0, 0, 0, 4, 0, 0, 0, 3, 3, 3, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "synthetic-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());

        return new GameDataDataset(manifest, cultures, Array.Empty<ItemDefinition>(), Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(), troops, localizations);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
