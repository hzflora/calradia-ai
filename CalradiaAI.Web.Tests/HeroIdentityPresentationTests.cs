using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;

internal static class HeroIdentityPresentationTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 16, 19, 15, 0, TimeSpan.Zero));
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

        // 1. V4 snapshot covering all hero/non-hero precedence cases
        var v4 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV4,
            SessionId = "w41-hero-session",
            CapturedAtUtc = clock.GetUtcNow(),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Komutan Demir",
            ClanName = "Bozkır",
            Gold = 80_000,
            TroopCount = 19,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    // Static Hero in GameData ("Eren"), overridden by runtime name "Komutan Demir"
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Komutan Demir" },
                    // Runtime-only companion missing from GameData -> runtime Turkish name + Hero kind, null role/tier/culture
                    new PartyRosterEntry { TroopStringId = "CharacterObject_9001", Count = 1, WoundedCount = 1, IsHero = true, RuntimeDisplayName = "Kâşif Selin Şahin" },
                    // Runtime-only Hero with missing runtime name -> StringId fallback + Hero kind
                    new PartyRosterEntry { TroopStringId = "CharacterObject_9003", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = null },
                    // Static Hero with missing runtime name -> static GameData fallback name + Hero kind
                    new PartyRosterEntry { TroopStringId = "lord_static_1", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = null },
                    // Ordinary non-Hero troop -> Turkish GameData localization
                    new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 12, WoundedCount = 2, IsHero = false, RuntimeDisplayName = null },
                    // Unknown non-Hero modded troop -> StringId fallback, IsHero=false, IsMetadataResolved=false
                    new PartyRosterEntry { TroopStringId = "mod_custom.spearman", Count = 3, WoundedCount = 0, IsHero = false, RuntimeDisplayName = null }
                },
                CapturedTotalCount = 19,
                CapturedWoundedCount = 3,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PrisonerRosterEntry { TroopStringId = "CharacterObject_9002", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Bey Çetin" },
                    new PrisonerRosterEntry { TroopStringId = "looter", Count = 9, IsHero = false, RuntimeDisplayName = null }
                },
                CapturedTotalCount = 10,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        var postV4 = await http.PostAsync(
            "/api/snapshots",
            new StringContent(CampaignSnapshotSerializer.Serialize(v4), Encoding.UTF8, "application/json"));
        Require(postV4.StatusCode == HttpStatusCode.OK, $"V4 POST failed: {(int)postV4.StatusCode}");

        // Verify SignalR SnapshotUpdated carries V4 isHero and runtimeDisplayName accurately
        var sigV4 = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
        var sigEntries = sigV4.GetProperty("snapshot").GetProperty("roster").GetProperty("entries");
        Require(sigEntries[1].GetProperty("isHero").GetBoolean() &&
                sigEntries[1].GetProperty("runtimeDisplayName").GetString() == "Kâşif Selin Şahin",
            "SignalR V4 broadcast did not preserve runtime Hero identity.");

        using (var detailsDoc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest/roster-details")))
        {
            var r = detailsDoc.RootElement;
            Require(r.GetProperty("schemaVersion").GetInt32() == 4 && r.GetProperty("parentTroopCount").GetInt32() == 19,
                "V4 roster-details schemaVersion or parentTroopCount mismatch.");

            var reg = r.GetProperty("regularRoster").GetProperty("entries")
                .EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);

            // Runtime Hero name takes precedence over static GameData fallback ("Eren"); role is Special and culture has no static fallback
            var mainHero = reg["main_hero"];
            Require(mainHero.GetProperty("displayName").GetString() == "Komutan Demir" &&
                    mainHero.GetProperty("isHero").GetBoolean() &&
                    mainHero.GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    mainHero.GetProperty("troopKind").GetString() == "Hero" &&
                    mainHero.GetProperty("troopRole").GetString() == "Special" &&
                    mainHero.GetProperty("cultureId").ValueKind == JsonValueKind.Null &&
                    mainHero.GetProperty("cultureDisplayName").ValueKind == JsonValueKind.Null,
                "main_hero runtime identity/role/culture precedence failed.");

            // Runtime companion missing from GameData gets runtime name + Hero kind + Special role, null tier/culture
            var comp = reg["CharacterObject_9001"];
            Require(comp.GetProperty("displayName").GetString() == "Kâşif Selin Şahin" &&
                    comp.GetProperty("isHero").GetBoolean() &&
                    comp.GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    !comp.GetProperty("isMetadataResolved").GetBoolean() &&
                    comp.GetProperty("troopKind").GetString() == "Hero" &&
                    comp.GetProperty("troopRole").GetString() == "Special" &&
                    comp.GetProperty("cultureDisplayName").ValueKind == JsonValueKind.Null &&
                    comp.GetProperty("tier").ValueKind == JsonValueKind.Null &&
                    comp.GetProperty("woundedCount").GetInt32() == 1,
                "Runtime companion Hero identity or Special role / null metadata handling failed.");

            // Hero with missing runtime name & no static record -> StringId fallback + Hero kind
            var missingHero = reg["CharacterObject_9003"];
            Require(missingHero.GetProperty("displayName").GetString() == "CharacterObject_9003" &&
                    missingHero.GetProperty("isHero").GetBoolean() &&
                    !missingHero.GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    missingHero.GetProperty("troopKind").GetString() == "Hero",
                "Runtime Hero with missing name fallback failed.");

            // Static Hero with missing runtime name -> static GameData name fallback + Hero kind
            var staticHero = reg["lord_static_1"];
            Require(staticHero.GetProperty("displayName").GetString() == "Soylubey Alparslan" &&
                    staticHero.GetProperty("isHero").GetBoolean() &&
                    !staticHero.GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    staticHero.GetProperty("isMetadataResolved").GetBoolean() &&
                    staticHero.GetProperty("troopKind").GetString() == "Hero",
                "Static Hero with null runtime name did not fall back to GameData name.");

            // Non-Hero uses Turkish GameData localization
            var regular = reg["imperial_legionary"];
            Require(regular.GetProperty("displayName").GetString() == "İmparatorluk Lejyoneri" &&
                    !regular.GetProperty("isHero").GetBoolean() &&
                    regular.GetProperty("isMetadataResolved").GetBoolean(),
                "V4 non-Hero localization regression.");

            // Unknown non-Hero keeps StringId fallback, IsHero=false
            var unknown = reg["mod_custom.spearman"];
            Require(unknown.GetProperty("displayName").GetString() == "mod_custom.spearman" &&
                    !unknown.GetProperty("isHero").GetBoolean() &&
                    !unknown.GetProperty("isMetadataResolved").GetBoolean() &&
                    unknown.GetProperty("troopKind").ValueKind == JsonValueKind.Null,
                "Unknown non-Hero regression.");

            // Prisoner Hero runtime name takes precedence; prisoner total stays independent (10)
            var pr = r.GetProperty("prisonerRoster");
            Require(pr.GetProperty("capturedTotalCount").GetInt32() == 10, "Prisoner total mismatch.");
            var pris = pr.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            Require(pris["CharacterObject_9002"].GetProperty("displayName").GetString() == "Tutsak Bey Çetin" &&
                    pris["CharacterObject_9002"].GetProperty("isHero").GetBoolean() &&
                    pris["CharacterObject_9002"].GetProperty("isRuntimeNameResolved").GetBoolean() &&
                    pris["CharacterObject_9002"].GetProperty("troopKind").GetString() == "Hero",
                "Prisoner Hero runtime identity failed.");
            Require(pris["looter"].GetProperty("displayName").GetString() == "Çapulcu" &&
                    !pris["looter"].GetProperty("isHero").GetBoolean(),
                "Non-Hero prisoner localization regression.");
        }

        // 2. Updated V4 Hero name propagates over SignalR and updates roster-details
        v4.CapturedAtUtc = clock.GetUtcNow().AddSeconds(4);
        v4.Roster.Entries[1].RuntimeDisplayName = "Usta Kâşif Selin";
        var postUpdated = await http.PostAsync(
            "/api/snapshots",
            new StringContent(CampaignSnapshotSerializer.Serialize(v4), Encoding.UTF8, "application/json"));
        Require(postUpdated.StatusCode == HttpStatusCode.OK, "Updated V4 POST failed.");
        var sigUpdated = await hubClient.WaitForInvocationAsync(GameHub.SnapshotUpdatedEvent, TimeSpan.FromSeconds(5));
        Require(sigUpdated.GetProperty("snapshot").GetProperty("roster").GetProperty("entries")[1].GetProperty("runtimeDisplayName").GetString() == "Usta Kâşif Selin",
            "SignalR did not propagate updated Hero runtime name.");

        // 3. Oversized V4 (> 256 KiB) rejected with 413 Payload Too Large
        var oversizedV4 = $$$"""{"schemaVersion":4,"sessionId":"w41-big","capturedAtUtc":"{{{clock.GetUtcNow():O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('X', SnapshotConstants.MaxV4PayloadBytes + 1024)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        var respTooLarge = await http.PostAsync("/api/snapshots", new StringContent(oversizedV4, Encoding.UTF8, "application/json"));
        Require(respTooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge,
            $"Oversized V4 (>256 KiB) expected 413, got {(int)respTooLarge.StatusCode}.");

        // 4. V3 fallback still works cleanly (omits isHero & runtimeDisplayName)
        var v3 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "w41-v3-back",
            CapturedAtUtc = clock.GetUtcNow().AddSeconds(5),
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 1,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 } },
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
        var postV3 = await http.PostAsync("/api/snapshots", new StringContent(CampaignSnapshotSerializer.Serialize(v3), Encoding.UTF8, "application/json"));
        Require(postV3.StatusCode == HttpStatusCode.OK, "V4 -> V3 fallback POST failed.");
        using (var latestV3Doc = JsonDocument.Parse(await http.GetStringAsync("/api/snapshot/latest")))
        {
            var e0 = latestV3Doc.RootElement.GetProperty("snapshot").GetProperty("roster").GetProperty("entries")[0];
            Require(!e0.TryGetProperty("isHero", out _) && !e0.TryGetProperty("runtimeDisplayName", out _),
                "V3 response leaked V4 identity properties.");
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
            new TroopDefinition("main_hero", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Eren", null, "Eren", "empire", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 1, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("lord_static_1", "SandBox", "lords.xml", "Singleplayer", "Lord Alparslan", "lord_1_key", "Lord Alparslan", "empire", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 20, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("imperial_legionary", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Imperial Legionary", "leg_key", "Imperial Legionary", "empire", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("looter", "SandBox", "bandits.xml", "Singleplayer", "Looter", "looter_key", "Looter", "looters", "Bandit", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 6, 1, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades)
        };

        var cultures = new[]
        {
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null),
            new CultureDefinition("looters", "SandBox", "spcultures.xml", "Looters", null, "Looters", false, true, null, null, null, null)
        };

        var localizations = new[]
        {
            new TroopLocalization("lord_static_1", "lord_1_key", "tr", "Soylubey Alparslan", "SandBox"),
            new TroopLocalization("imperial_legionary", "leg_key", "tr", "İmparatorluk Lejyoneri", "SandBoxCore"),
            new TroopLocalization("looter", "looter_key", "tr", "Çapulcu", "SandBox")
        };

        var stats = new ExtractionStatistics(4, 4, 0, 0, 2, 2, 0, 0, 2, 0, 0, 0, 3, 3, 3, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "synthetic-v4-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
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
