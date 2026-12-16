using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class HeroCultureV5CollectorTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("V5 regular roster collector captures Hero runtimeCultureId, preserves null, strips non-Hero, and normalizes invalid IDs", CheckRegularHeroRuntimeCulture),
        ("V5 regular roster collector merges duplicate Hero stacks and flags conflicting runtimeCultureIds as Partial", CheckRegularHeroCultureConflicts),
        ("V5 prisoner roster collector captures Hero runtimeCultureId, preserves null, strips non-Hero, and flags conflicts", CheckPrisonerHeroRuntimeCulture),
        ("V5 CampaignSnapshotFactory creates valid V5 snapshots and transmits end-to-end to CalradiaAI.Web", CheckV5FactoryAndLiveLoopbackEndToEnd)
    ];

    private static void CheckRegularHeroRuntimeCulture()
    {
        var raw = new[]
        {
            new RawRosterElement("main_hero", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "vlandia"),
            new RawRosterElement("CharacterObject_2931", 1, 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Bilgeç Arshul", runtimeCultureId: "khuzait"),
            new RawRosterElement("CharacterObject_3766", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Baharat Tüccarı Janab", runtimeCultureId: "aserai"),
            new RawRosterElement("CharacterObject_9101", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Modded Hero", runtimeCultureId: "mod_custom.culture-1"),
            new RawRosterElement("CharacterObject_9102", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Cultureless Hero", runtimeCultureId: null),
            new RawRosterElement("CharacterObject_9103", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Bad Culture Hero", runtimeCultureId: "bad culture/id!"),
            // Non-Hero carrying stray culture ID must be stripped to null
            new RawRosterElement("imperial_legionary", 10, 2, hasCharacter: true, isHero: false, runtimeDisplayName: "ShouldBeIgnored", runtimeCultureId: "empire")
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 16);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete,
            "Missing or invalid Hero runtimeCultureId must not degrade Complete capture status.");
        Require(result.Roster.Entries.Count == 7, "Expected 7 entries.");

        var byId = result.Roster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["main_hero"].IsHero && byId["main_hero"].RuntimeCultureId == "vlandia", "main_hero runtimeCultureId mismatch.");
        Require(byId["CharacterObject_2931"].IsHero && byId["CharacterObject_2931"].RuntimeCultureId == "khuzait", "Bilgeç Arshul runtimeCultureId mismatch.");
        Require(byId["CharacterObject_3766"].IsHero && byId["CharacterObject_3766"].RuntimeCultureId == "aserai", "Baharat Tüccarı Janab runtimeCultureId mismatch.");
        Require(byId["CharacterObject_9101"].IsHero && byId["CharacterObject_9101"].RuntimeCultureId == "mod_custom.culture-1", "Modded runtimeCultureId mismatch.");
        Require(byId["CharacterObject_9102"].IsHero && byId["CharacterObject_9102"].RuntimeCultureId == null, "Null runtimeCultureId must stay null.");
        Require(byId["CharacterObject_9103"].IsHero && byId["CharacterObject_9103"].RuntimeCultureId == null, "Invalid runtimeCultureId must normalize to null.");
        Require(!byId["imperial_legionary"].IsHero &&
                byId["imperial_legionary"].RuntimeDisplayName == null &&
                byId["imperial_legionary"].RuntimeCultureId == null,
            "Non-Hero must always have null RuntimeDisplayName and null RuntimeCultureId.");
    }

    private static void CheckRegularHeroCultureConflicts()
    {
        // Matching or null+present culture merges cleanly into Complete
        var cleanMerge = new[]
        {
            new RawRosterElement("hero_merge", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: null),
            new RawRosterElement("hero_merge", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "vlandia")
        };
        var cleanRes = PartyRosterCollector.BuildRosterSnapshot(cleanMerge, expectedParentTroopCount: 2);
        Require(cleanRes.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete &&
                cleanRes.Roster.Entries[0].RuntimeCultureId == "vlandia",
            "Null + non-null Hero culture merge should keep non-null culture and Complete status.");

        // Conflicting cultures clear RuntimeCultureId and mark Partial + RosterHeroIdentityConflict
        var conflict = new[]
        {
            new RawRosterElement("hero_conflict", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "vlandia"),
            new RawRosterElement("hero_conflict", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "battania")
        };
        var conflictRes = PartyRosterCollector.BuildRosterSnapshot(conflict, expectedParentTroopCount: 2);
        Require(conflictRes.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial &&
                conflictRes.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterHeroIdentityConflict) &&
                conflictRes.Roster.Entries[0].IsHero &&
                conflictRes.Roster.Entries[0].RuntimeDisplayName == "Geralt" &&
                conflictRes.Roster.Entries[0].RuntimeCultureId == null,
            "Conflicting Hero runtimeCultureIds must clear RuntimeCultureId and mark Partial with RosterHeroIdentityConflict.");

        // Mixed IsHero flags clear both display name and culture
        var mixed = new[]
        {
            new RawRosterElement("hero_mixed", 1, 0, hasCharacter: true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "vlandia"),
            new RawRosterElement("hero_mixed", 1, 0, hasCharacter: true, isHero: false, runtimeDisplayName: null, runtimeCultureId: null)
        };
        var mixedRes = PartyRosterCollector.BuildRosterSnapshot(mixed, expectedParentTroopCount: 2);
        Require(mixedRes.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial &&
                !mixedRes.Roster.Entries[0].IsHero &&
                mixedRes.Roster.Entries[0].RuntimeDisplayName == null &&
                mixedRes.Roster.Entries[0].RuntimeCultureId == null,
            "Mixed IsHero flags must clear IsHero, RuntimeDisplayName, and RuntimeCultureId.");
    }

    private static void CheckPrisonerHeroRuntimeCulture()
    {
        var raw = new[]
        {
            new RawPrisonerElement("lord_pris_1", 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Tutsak Lord", runtimeCultureId: "vlandia"),
            new RawPrisonerElement("CharacterObject_9201", 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Tutsak Mod", runtimeCultureId: "mod_pris_culture"),
            new RawPrisonerElement("CharacterObject_9202", 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Kültürsüz Tutsak", runtimeCultureId: null),
            new RawPrisonerElement("looter", 7, hasCharacter: true, isHero: false, runtimeDisplayName: "Ignored", runtimeCultureId: "looters")
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 10);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete,
            "Prisoner Hero runtimeCultureId capture should remain Complete.");

        var byId = result.PrisonerRoster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["lord_pris_1"].IsHero && byId["lord_pris_1"].RuntimeCultureId == "vlandia", "Prisoner lord runtimeCultureId mismatch.");
        Require(byId["CharacterObject_9201"].IsHero && byId["CharacterObject_9201"].RuntimeCultureId == "mod_pris_culture", "Prisoner modded runtimeCultureId mismatch.");
        Require(byId["CharacterObject_9202"].IsHero && byId["CharacterObject_9202"].RuntimeCultureId == null, "Prisoner null runtimeCultureId mismatch.");
        Require(!byId["looter"].IsHero && byId["looter"].RuntimeCultureId == null, "Non-Hero prisoner must strip RuntimeCultureId.");

        // Conflicting prisoner Hero cultures
        var conflict = new[]
        {
            new RawPrisonerElement("pris_conflict", 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Tutsak", runtimeCultureId: "aserai"),
            new RawPrisonerElement("pris_conflict", 1, hasCharacter: true, isHero: true, runtimeDisplayName: "Tutsak", runtimeCultureId: "sturgia")
        };
        var conflictRes = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(conflict, expectedTotalPrisoners: 2);
        Require(conflictRes.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial &&
                conflictRes.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict) &&
                conflictRes.PrisonerRoster.Entries[0].RuntimeCultureId == null,
            "Conflicting prisoner Hero cultures must clear RuntimeCultureId and emit PrisonerHeroIdentityConflict.");
    }

    private static void CheckV5FactoryAndLiveLoopbackEndToEnd()
    {
        var now = DateTimeOffset.UtcNow;
        var regularResult = PartyRosterCollector.BuildRosterSnapshot(
            new[]
            {
                new RawRosterElement("main_hero", 1, 0, true, isHero: true, runtimeDisplayName: "Geralt", runtimeCultureId: "vlandia"),
                new RawRosterElement("CharacterObject_2931", 1, 1, true, isHero: true, runtimeDisplayName: "Bilgeç Arshul", runtimeCultureId: "khuzait"),
                new RawRosterElement("imperial_legionary", 8, 2, true, isHero: false)
            },
            expectedParentTroopCount: 10);

        var prisonerResult = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[]
            {
                new RawPrisonerElement("CharacterObject_9300", 1, true, isHero: true, runtimeDisplayName: "Tutsak Bey", runtimeCultureId: "aserai"),
                new RawPrisonerElement("looter", 4, true, isHero: false)
            },
            expectedTotalPrisoners: 5);

        var snapshot = CampaignSnapshotFactory.CreateActiveV5Snapshot(
            sessionId: "gb-v5-e2e",
            capturedAtUtc: now,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: 1_500_000_000,
            troopCount: 10,
            roster: regularResult.Roster,
            prisonerRoster: prisonerResult.PrisonerRoster);

        Require(snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV5, "Factory must emit SchemaVersion=5.");
        var validation = SnapshotValidator.Validate(snapshot, now);
        Require(validation.IsValid, "V5 factory snapshot failed validation: " + string.Join("; ", validation.Errors));

        var app = WebDashboardApp.Create(portOverride: 0);
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var endpoint = new Uri(new Uri(address), "/api/snapshots");

            using var transport = new LoopbackHttpSnapshotTransport(endpoint.ToString());
            using var publisher = new SnapshotPublisher(transport, logger: null);

            Require(publisher.Enqueue(snapshot), "Publisher enqueue failed.");

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (publisher.SentSuccessCount < 1 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(25);
            }
            Require(publisher.SentSuccessCount == 1, "V5 snapshot was not delivered to CalradiaAI.Web.");

            using var http = new HttpClient { BaseAddress = new Uri(address) };
            using var latestDoc = JsonDocument.Parse(http.GetStringAsync("/api/snapshot/latest").GetAwaiter().GetResult());
            var latestSnap = latestDoc.RootElement.GetProperty("snapshot");
            Require(latestSnap.GetProperty("schemaVersion").GetInt32() == 5, "Web /api/snapshot/latest did not store V5.");
            var regEntries = latestSnap.GetProperty("roster").GetProperty("entries").EnumerateArray()
                .ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            Require(regEntries["main_hero"].GetProperty("runtimeCultureId").GetString() == "vlandia",
                "main_hero runtimeCultureId not persisted in Web store.");
            Require(regEntries["CharacterObject_2931"].GetProperty("runtimeCultureId").GetString() == "khuzait",
                "Companion runtimeCultureId not persisted in Web store.");

            var prisEntries = latestSnap.GetProperty("prisonerRoster").GetProperty("entries").EnumerateArray()
                .ToDictionary(e => e.GetProperty("troopStringId").GetString()!);
            Require(prisEntries["CharacterObject_9300"].GetProperty("runtimeCultureId").GetString() == "aserai",
                "Prisoner Hero runtimeCultureId not persisted in Web store.");

            // Session-ended V1 mainMenu clears the V5 snapshot cleanly
            var cleared = CampaignSnapshotFactory.CreateSessionEndedSnapshot("gb-v5-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateMainMenu);
            Require(publisher.Enqueue(cleared), "Failed to enqueue V1 mainMenu clearing snapshot.");
            deadline = DateTime.UtcNow.AddSeconds(5);
            while (publisher.SentSuccessCount < 2 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(25);
            }
            Require(publisher.SentSuccessCount == 2, "V1 mainMenu clearing snapshot was not delivered.");

            using var afterClear = JsonDocument.Parse(http.GetStringAsync("/api/snapshot/latest").GetAwaiter().GetResult());
            Require(!afterClear.RootElement.GetProperty("hasSnapshot").GetBoolean(),
                "V1 mainMenu did not clear V5 snapshot.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
