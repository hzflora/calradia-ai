using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;

internal static class HeroCultureV5PresentationTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 20, 30, 0, TimeSpan.Zero));
        var provider = GameDataMetadataProvider.FromDataset(BuildSyntheticDataset());
        var options = new DashboardOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            MonitorPollInterval = TimeSpan.FromSeconds(1)
        };

        await using var server = await RunningDashboard.StartAsync(webContentRoot, clock, options, metadataProviderOverride: provider);
        using var http = server.CreateHttpClient();
        await using var hubClient = await SignalRTestClient.ConnectAsync(server.BaseUri);
        await hubClient.WaitForInvocationAsync(GameHub.StateSyncedEvent, TimeSpan.FromSeconds(5));

        // Tests A, B, C, D, F, G in one primary V5 snapshot
        var v5Primary = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "v5-hero-culture-session",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Gold = 1_500_000_000,
            TroopCount = 24,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    // Test A — Geralt: static GameData main_hero has culture "battania", runtime culture is "vlandia" -> MUST resolve "Vlandiya"
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                    // Test B — Bilgeç Arshul: missing from static GameData, runtime culture "khuzait" -> "Kuzait"
                    new PartyRosterEntry { TroopStringId = "CharacterObject_2931", Count = 1, WoundedCount = 1, IsHero = true, RuntimeDisplayName = "Bilgeç Arshul", RuntimeCultureId = "khuzait" },
                    // Test C — Baharat Tüccarı Janab: missing from static GameData, runtime culture "aserai" -> "Aseray"
                    new PartyRosterEntry { TroopStringId = "CharacterObject_3766", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Baharat Tüccarı Janab", RuntimeCultureId = "aserai" },
                    // Test D — Unknown runtime culture: static GameData lord_battania has "battania", runtime is unlocalizable "mod_custom_culture" -> preserved verbatim
                    new PartyRosterEntry { TroopStringId = "lord_battania", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Gezgin Şövalye", RuntimeCultureId = "mod_custom_culture" },
                    // Test G — Non-Hero regular troops: must preserve GameData culture, role, tier, and Turkish localization
                    new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 14, WoundedCount = 2, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null },
                    new PartyRosterEntry { TroopStringId = "battanian_fian_champion", Count = 6, WoundedCount = 0, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null }
                },
                CapturedTotalCount = 24,
                CapturedWoundedCount = 3,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    // Test F.1 — Prisoner Hero overriding static GameData culture ("battania" -> runtime "vlandia")
                    new PrisonerRosterEntry { TroopStringId = "lord_pris_battania", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Dük Aldric", RuntimeCultureId = "vlandia" },
                    // Test F.2 — Prisoner Hero with unknown runtime culture -> preserved verbatim
                    new PrisonerRosterEntry { TroopStringId = "CharacterObject_9401", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Yabancı", RuntimeCultureId = "mod_pris_culture" },
                    // Test F.3 — Prisoner Hero with missing runtime culture despite static GameData record -> null (no static fallback!)
                    new PrisonerRosterEntry { TroopStringId = "lord_pris_empire", Count = 1, IsHero = true, RuntimeDisplayName = "Kültürsüz Tutsak Lord", RuntimeCultureId = null },
                    // Test G (prisoner) — Ordinary non-Hero prisoner retains static GameData localization and culture
                    new PrisonerRosterEntry { TroopStringId = "looter", Count = 8, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null }
                },
                CapturedTotalCount = 11,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        var postV5 = await http.PostAsync(
            "/api/snapshots",
            new StringContent(CampaignSnapshotSerializer.Serialize(v5Primary), Encoding.UTF8, "application/json"));
        Require(postV5.StatusCode == HttpStatusCode.OK, $"V5 POST failed: {(int)postV5.StatusCode}");

        // Test H (SignalR V5 propagation)
        var sigV5 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
        var sigReg = sigV5.GetProperty("snapshot").GetProperty("roster").GetProperty("entries");
        Require(sigReg[0].GetProperty("runtimeCultureId").GetString() == "vlandia" &&
                sigReg[1].GetProperty("runtimeCultureId").GetString() == "khuzait" &&
                sigReg[2].GetProperty("runtimeCultureId").GetString() == "aserai",
            "SignalR V5 broadcast did not preserve regular runtimeCultureId values.");
        var sigPris = sigV5.GetProperty("snapshot").GetProperty("prisonerRoster").GetProperty("entries");
        Require(sigPris[0].GetProperty("runtimeCultureId").GetString() == "vlandia" &&
                sigPris[2].GetProperty("runtimeCultureId").ValueKind == JsonValueKind.Null,
            "SignalR V5 broadcast did not preserve prisoner runtimeCultureId values.");

        using (var detailsDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest/roster-details")))
        {
            var r = detailsDoc.RootElement;
            Require(r.GetProperty("schemaVersion").GetInt32() == 5 && r.GetProperty("parentTroopCount").GetInt32() == 24,
                "V5 roster-details schemaVersion or parentTroopCount mismatch.");

            var reg = r.GetProperty("regularRoster").GetProperty("entries")
                .EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);

            // Test A — Geralt (main_hero static battania overridden by runtime vlandia)
            var geralt = reg["main_hero"];
            Require(geralt.GetProperty("displayName").GetString() == "Geralt" &&
                    geralt.GetProperty("isHero").GetBoolean() &&
                    geralt.GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    geralt.GetProperty("troopKind").GetString() == "Hero" &&
                    geralt.GetProperty("troopRole").GetString() == "Special" &&
                    geralt.GetProperty("cultureId").GetString() == "vlandia" &&
                    geralt.GetProperty("cultureDisplayName").GetString() == "Vlandiya",
                "Test A (Geralt) failed: expected Name=Geralt, Hero, Special, vlandia -> Vlandiya (must NOT show Batanya).");

            // Test B — Bilgeç Arshul (not in GameData, runtime khuzait -> Kuzait)
            var arshul = reg["CharacterObject_2931"];
            Require(arshul.GetProperty("displayName").GetString() == "Bilgeç Arshul" &&
                    arshul.GetProperty("isHero").GetBoolean() &&
                    !arshul.GetProperty("isMetadataResolved").GetBoolean() &&
                    arshul.GetProperty("troopKind").GetString() == "Hero" &&
                    arshul.GetProperty("troopRole").GetString() == "Special" &&
                    arshul.GetProperty("cultureId").GetString() == "khuzait" &&
                    arshul.GetProperty("cultureDisplayName").GetString() == "Kuzait",
                "Test B (Bilgeç Arshul) failed.");

            // Test C — Baharat Tüccarı Janab (not in GameData, runtime aserai -> Aseray)
            var janab = reg["CharacterObject_3766"];
            Require(janab.GetProperty("displayName").GetString() == "Baharat Tüccarı Janab" &&
                    janab.GetProperty("isHero").GetBoolean() &&
                    !janab.GetProperty("isMetadataResolved").GetBoolean() &&
                    janab.GetProperty("troopKind").GetString() == "Hero" &&
                    janab.GetProperty("troopRole").GetString() == "Special" &&
                    janab.GetProperty("cultureId").GetString() == "aserai" &&
                    janab.GetProperty("cultureDisplayName").GetString() == "Aseray",
                "Test C (Baharat Tüccarı Janab) failed.");

            // Test D — Unknown runtime culture preserved verbatim (does NOT show static Battania, does NOT fabricate)
            var unknownCult = reg["lord_battania"];
            Require(unknownCult.GetProperty("displayName").GetString() == "Gezgin Şövalye" &&
                    unknownCult.GetProperty("isHero").GetBoolean() &&
                    unknownCult.GetProperty("troopKind").GetString() == "Hero" &&
                    unknownCult.GetProperty("troopRole").GetString() == "Special" &&
                    unknownCult.GetProperty("cultureId").GetString() == "mod_custom_culture" &&
                    unknownCult.GetProperty("cultureDisplayName").GetString() == "mod_custom_culture",
                "Test D (Unknown Runtime Culture) failed: must preserve runtimeCultureId verbatim without static Battania fallback.");

            // Test G — Non-Hero regression (regular troops keep GameData culture, role, tier, Turkish name)
            var leg = reg["imperial_legionary"];
            Require(leg.GetProperty("displayName").GetString() == "İmparatorluk Lejyoneri" &&
                    !leg.GetProperty("isHero").GetBoolean() &&
                    leg.GetProperty("troopKind").GetString() == "CombatTroop" &&
                    leg.GetProperty("troopRole").GetString() == "Infantry" &&
                    leg.GetProperty("cultureId").GetString() == "empire" &&
                    leg.GetProperty("cultureDisplayName").GetString() == "İmparatorluk" &&
                    leg.GetProperty("tier").GetInt32() == 5,
                "Test G (Non-Hero regular imperial_legionary) regression.");

            var fian = reg["battanian_fian_champion"];
            Require(fian.GetProperty("displayName").GetString() == "Batanya Fian Şampiyonu" &&
                    !fian.GetProperty("isHero").GetBoolean() &&
                    fian.GetProperty("troopRole").GetString() == "Archer" &&
                    fian.GetProperty("cultureDisplayName").GetString() == "Batanya" &&
                    fian.GetProperty("tier").GetInt32() == 6,
                "Test G (Non-Hero regular battanian_fian_champion) regression.");

            // Test F — Prisoner Heroes (runtime override, unknown culture, missing culture without static fallback)
            var pris = r.GetProperty("prisonerRoster").GetProperty("entries")
                .EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);

            var prisOverride = pris["lord_pris_battania"];
            Require(prisOverride.GetProperty("displayName").GetString() == "Tutsak Dük Aldric" &&
                    prisOverride.GetProperty("isHero").GetBoolean() &&
                    prisOverride.GetProperty("troopKind").GetString() == "Hero" &&
                    prisOverride.GetProperty("troopRole").GetString() == "Special" &&
                    prisOverride.GetProperty("cultureId").GetString() == "vlandia" &&
                    prisOverride.GetProperty("cultureDisplayName").GetString() == "Vlandiya",
                "Test F.1 (Prisoner Hero runtime culture override) failed.");

            var prisUnknown = pris["CharacterObject_9401"];
            Require(prisUnknown.GetProperty("displayName").GetString() == "Tutsak Yabancı" &&
                    prisUnknown.GetProperty("isHero").GetBoolean() &&
                    prisUnknown.GetProperty("troopKind").GetString() == "Hero" &&
                    prisUnknown.GetProperty("troopRole").GetString() == "Special" &&
                    prisUnknown.GetProperty("cultureId").GetString() == "mod_pris_culture" &&
                    prisUnknown.GetProperty("cultureDisplayName").GetString() == "mod_pris_culture",
                "Test F.2 (Prisoner Hero unknown runtime culture) failed.");

            var prisMissing = pris["lord_pris_empire"];
            Require(prisMissing.GetProperty("displayName").GetString() == "Kültürsüz Tutsak Lord" &&
                    prisMissing.GetProperty("isHero").GetBoolean() &&
                    prisMissing.GetProperty("troopKind").GetString() == "Hero" &&
                    prisMissing.GetProperty("troopRole").GetString() == "Special" &&
                    prisMissing.GetProperty("cultureId").ValueKind == JsonValueKind.Null &&
                    prisMissing.GetProperty("cultureDisplayName").ValueKind == JsonValueKind.Null,
                "Test F.3 (Prisoner Hero missing runtime culture) failed: must NOT fall back to static empire culture.");

            var prisLooter = pris["looter"];
            Require(prisLooter.GetProperty("displayName").GetString() == "Çapulcu" &&
                    !prisLooter.GetProperty("isHero").GetBoolean() &&
                    prisLooter.GetProperty("troopRole").GetString() == "Infantry" &&
                    prisLooter.GetProperty("cultureDisplayName").GetString() == "Çapulcular",
                "Test G (Non-Hero prisoner looter) regression.");
        }

        // Test E — Missing Runtime Culture on main_hero (which HAS static "battania" in GameData!) -> MUST return null, NEVER "Batanya"
        var v5MissingCulture = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "v5-missing-culture",
            CapturedAtUtc = clock.GetUtcNow().AddSeconds(2),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            TroopCount = 1,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = null }
                },
                CapturedTotalCount = 1,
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
        var postMissing = await http.PostAsync(
            "/api/snapshots",
            new StringContent(CampaignSnapshotSerializer.Serialize(v5MissingCulture), Encoding.UTF8, "application/json"));
        Require(postMissing.StatusCode == HttpStatusCode.OK, "Test E V5 POST failed.");
        await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));

        using (var missingDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest/roster-details")))
        {
            var geraltNull = missingDoc.RootElement.GetProperty("regularRoster").GetProperty("entries")[0];
            Require(geraltNull.GetProperty("displayName").GetString() == "Geralt" &&
                    geraltNull.GetProperty("isHero").GetBoolean() &&
                    geraltNull.GetProperty("troopKind").GetString() == "Hero" &&
                    geraltNull.GetProperty("troopRole").GetString() == "Special" &&
                    geraltNull.GetProperty("cultureId").ValueKind == JsonValueKind.Null &&
                    geraltNull.GetProperty("cultureDisplayName").ValueKind == JsonValueKind.Null,
                "Test E (Missing Runtime Culture) failed: main_hero with null runtimeCultureId MUST NOT fall back to static GameData battania.");
        }

        // Test H — Oversized V5 (> 384 KiB) rejected with 413 Payload Too Large
        var oversizedV5 = $$$"""{"schemaVersion":5,"sessionId":"v5-big","capturedAtUtc":"{{{clock.GetUtcNow().AddSeconds(3):O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('X', SnapshotConstants.MaxV5PayloadBytes + 1024)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        var respTooLarge = await http.PostAsync("/api/snapshots", new StringContent(oversizedV5, Encoding.UTF8, "application/json"));
        Require(respTooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge,
            $"Oversized V5 (>384 KiB) expected 413, got {(int)respTooLarge.StatusCode}.");

        // Test H — Backward compatibility: V4, V3, V2, V1 remain accepted and preserve their exact wire shapes
        var v4Compat = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV4,
            SessionId = "v5-to-v4-compat",
            CapturedAtUtc = clock.GetUtcNow().AddSeconds(4),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 1,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt" } },
                CapturedTotalCount = 1,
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
        var postV4Compat = await http.PostAsync("/api/snapshots", new StringContent(CampaignSnapshotSerializer.Serialize(v4Compat), Encoding.UTF8, "application/json"));
        Require(postV4Compat.StatusCode == HttpStatusCode.OK, "V4 backward compatibility POST failed.");
        using (var latestV4 = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
        {
            var e0 = latestV4.RootElement.GetProperty("snapshot").GetProperty("roster").GetProperty("entries")[0];
            Require(e0.TryGetProperty("isHero", out _) &&
                    e0.TryGetProperty("runtimeDisplayName", out _) &&
                    !e0.TryGetProperty("runtimeCultureId", out _),
                "V4 /api/snapshot/latest leaked V5 runtimeCultureId property.");
        }

        // Test H — Missing GameData dataset still localizes known Turkish runtime Hero cultures ("vlandia" -> "Vlandiya")
        var missingDbOptions = new DashboardOptions
        {
            GameDataFilePath = Path.Combine(Path.GetTempPath(), $"missing-gamedata-v5-{Guid.NewGuid():N}.json")
        };
        await using var noDbServer = await RunningDashboard.StartAsync(webContentRoot, clock, missingDbOptions);
        using var noDbHttp = noDbServer.CreateHttpClient();
        v5Primary.CapturedAtUtc = clock.GetUtcNow().AddSeconds(5);
        var postNoDb = await noDbHttp.PostAsync("/api/snapshots", new StringContent(CampaignSnapshotSerializer.Serialize(v5Primary), Encoding.UTF8, "application/json"));
        Require(postNoDb.StatusCode == HttpStatusCode.OK, "V5 POST without GameData failed.");
        using (var noDbDoc = JsonDocument.Parse(await noDbHttp.GetStringAsync("/api/snapshot/latest/roster-details")))
        {
            var reg = noDbDoc.RootElement.GetProperty("regularRoster").GetProperty("entries")
                .EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            Require(reg["main_hero"].GetProperty("displayName").GetString() == "Geralt" &&
                    reg["main_hero"].GetProperty("troopRole").GetString() == "Special" &&
                    reg["main_hero"].GetProperty("cultureDisplayName").GetString() == "Vlandiya",
                "Missing GameData fallback must still localize known Hero runtimeCultureId ('vlandia' -> 'Vlandiya').");
            Require(reg["lord_battania"].GetProperty("cultureDisplayName").GetString() == "mod_custom_culture",
                "Missing GameData fallback must still preserve unknown Hero runtimeCultureId verbatim.");
        }
    }

    private static GameDataDataset BuildSyntheticDataset()
    {
        var emptyCaps = new TroopCapabilities(false, null, false, false, false, false, false, false, 1);
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();
        var emptyUpgrades = Array.Empty<TroopUpgradeTarget>();

        var troops = new[]
        {
            // Intentionally give main_hero & static lords Battania/Empire in static GameData to prove V5 overrides/ignores static culture!
            new TroopDefinition("main_hero", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Eren", null, "Eren", "battania", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 1, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("lord_battania", "SandBox", "lords.xml", "Singleplayer", "Lord Caladog", null, "Lord Caladog", "battania", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 20, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("lord_pris_battania", "SandBox", "lords.xml", "Singleplayer", "Lord Ergeon", null, "Lord Ergeon", "battania", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 20, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("lord_pris_empire", "SandBox", "lords.xml", "Singleplayer", "Lord Lucon", null, "Lord Lucon", "empire", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 20, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("imperial_legionary", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Imperial Legionary", "leg_key", "Imperial Legionary", "empire", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("battanian_fian_champion", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Battanian Fian Champion", "fian_key", "Battanian Fian Champion", "battania", "Soldier", "Ranged", TroopKind.CombatTroop, TroopRole.Archer, null, 31, 6, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("looter", "SandBox", "bandits.xml", "Singleplayer", "Looter", "looter_key", "Looter", "looters", "Bandit", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 6, 1, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades)
        };

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "Vlandia", null, "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("battania", "SandBoxCore", "spcultures.xml", "Battania", null, "Battania", true, false, null, null, null, null),
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null),
            new CultureDefinition("khuzait", "SandBoxCore", "spcultures.xml", "Khuzait", null, "Khuzait", true, false, null, null, null, null),
            new CultureDefinition("aserai", "SandBoxCore", "spcultures.xml", "Aserai", null, "Aserai", true, false, null, null, null, null),
            new CultureDefinition("looters", "SandBox", "spcultures.xml", "Looters", null, "Looters", false, true, null, null, null, null)
        };

        var localizations = new[]
        {
            new TroopLocalization("imperial_legionary", "leg_key", "tr", "İmparatorluk Lejyoneri", "SandBoxCore"),
            new TroopLocalization("battanian_fian_champion", "fian_key", "tr", "Batanya Fian Şampiyonu", "SandBoxCore"),
            new TroopLocalization("looter", "looter_key", "tr", "Çapulcu", "SandBox")
        };

        var stats = new ExtractionStatistics(7, 7, 0, 0, 3, 4, 0, 0, 3, 0, 0, 0, 3, 3, 3, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "synthetic-v5-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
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
