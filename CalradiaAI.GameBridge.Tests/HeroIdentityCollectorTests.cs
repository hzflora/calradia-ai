using System.Text;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;

internal static class HeroIdentityCollectorTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("V4 Hero: regular Hero preserves runtime name while non-Hero keeps null runtime name", CheckRegularHeroAndNonHeroIdentity),
        ("V4 Hero: multiple distinct runtime Heroes preserve Turkish names and wounded counts", CheckMultipleHeroesAndWoundedCounts),
        ("V4 Hero: duplicate stacks with matching Hero identity aggregate cleanly", CheckDuplicateMatchingHeroIdentity),
        ("V4 Hero: duplicate StringIds with conflicting runtime names or IsHero flags do NOT silently pick one", CheckConflictingHeroIdentitySafeHandling),
        ("V4 Hero: missing runtime Hero name does not corrupt numeric totals or degrade Complete", CheckMissingHeroNamePreservesCompleteTotals),
        ("V4 Hero: prisoner Hero preserves runtime name while non-Hero prisoners stay unaffected", CheckPrisonerHeroIdentity),
        ("V4 Hero: unknown runtime Hero StringId (CharacterObject_9001) remains valid", CheckUnknownRuntimeHeroStringId),
        ("V4 E2E: SnapshotPublisher delivers V4 active snapshot with regular & prisoner Heroes and clears on mainMenu", CheckEndToEndV4LoopbackWithWebApi)
    ];

    private static void CheckRegularHeroAndNonHeroIdentity()
    {
        var raw = new[]
        {
            new RawRosterElement("main_hero", 1, 0, true, isHero: true, runtimeDisplayName: "Komutan Demir"),
            new RawRosterElement("imperial_legionary", 15, 3, true, isHero: false, runtimeDisplayName: "Ignored If Non-Hero")
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 16);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Expected Complete.");
        var byId = result.Roster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["main_hero"].IsHero && byId["main_hero"].RuntimeDisplayName == "Komutan Demir",
            "Regular Hero runtimeDisplayName not preserved.");
        Require(!byId["imperial_legionary"].IsHero && byId["imperial_legionary"].RuntimeDisplayName == null,
            "Regular non-Hero must never emit runtimeDisplayName.");
    }

    private static void CheckMultipleHeroesAndWoundedCounts()
    {
        var raw = new[]
        {
            new RawRosterElement("main_hero", 1, 0, true, isHero: true, runtimeDisplayName: "Komutan Demir"),
            new RawRosterElement("CharacterObject_9001", 1, 1, true, isHero: true, runtimeDisplayName: "Kâşif Selin Şahin"),
            new RawRosterElement("CharacterObject_9002", 1, 0, true, isHero: true, runtimeDisplayName: "Tüccar Kerem Öztürk")
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 3);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Expected Complete.");
        Require(result.Roster.CapturedTotalCount == 3 && result.Roster.CapturedWoundedCount == 1, "Hero wounded counts mismatch.");

        var byId = result.Roster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["CharacterObject_9001"].RuntimeDisplayName == "Kâşif Selin Şahin" && byId["CharacterObject_9001"].WoundedCount == 1,
            "Wounded Hero identity mismatch.");
        Require(byId["CharacterObject_9002"].RuntimeDisplayName == "Tüccar Kerem Öztürk" && byId["CharacterObject_9002"].WoundedCount == 0,
            "Healthy Hero identity mismatch.");
    }

    private static void CheckDuplicateMatchingHeroIdentity()
    {
        var raw = new[]
        {
            new RawRosterElement("hero_dup", 1, 0, true, isHero: true, runtimeDisplayName: "Komutan Demir"),
            new RawRosterElement("hero_dup", 1, 1, true, isHero: true, runtimeDisplayName: "Komutan Demir")
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 2);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Matching duplicate Hero identity must remain Complete.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.Entries[0].Count == 2 &&
                result.Roster.Entries[0].WoundedCount == 1 && result.Roster.Entries[0].IsHero &&
                result.Roster.Entries[0].RuntimeDisplayName == "Komutan Demir",
            "Matching duplicate Hero aggregation mismatch.");
    }

    private static void CheckConflictingHeroIdentitySafeHandling()
    {
        // Conflicting runtime names on same canonical Hero StringId (regular roster)
        var conflictingNames = new[]
        {
            new RawRosterElement("hero_conflict", 1, 0, true, isHero: true, runtimeDisplayName: "İsim Bir"),
            new RawRosterElement("hero_conflict", 1, 0, true, isHero: true, runtimeDisplayName: "İsim İki")
        };
        var resReg = PartyRosterCollector.BuildRosterSnapshot(conflictingNames, expectedParentTroopCount: 2);
        Require(resReg.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial,
            "Conflicting runtime Hero names must mark Partial rather than silently choosing one.");
        Require(resReg.Roster.Entries.Count == 1 && resReg.Roster.Entries[0].Count == 2,
            "Numeric aggregation must remain intact.");
        Require(resReg.Roster.Entries[0].IsHero && resReg.Roster.Entries[0].RuntimeDisplayName == null,
            "Conflicting runtimeDisplayName must be cleared to null.");
        Require(resReg.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterHeroIdentityConflict),
            "Expected RosterHeroIdentityConflict diagnostic.");

        // Inconsistent IsHero flag on same canonical StringId (prisoner roster)
        var conflictingFlags = new[]
        {
            new RawPrisonerElement("pris_conflict", 1, true, isHero: true, runtimeDisplayName: "Tutsak Bey"),
            new RawPrisonerElement("pris_conflict", 2, true, isHero: false, runtimeDisplayName: null)
        };
        var resPris = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(conflictingFlags, expectedTotalPrisoners: 3);
        Require(resPris.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial,
            "Inconsistent prisoner IsHero flags must mark Partial.");
        Require(resPris.PrisonerRoster.Entries[0].Count == 3 &&
                !resPris.PrisonerRoster.Entries[0].IsHero &&
                resPris.PrisonerRoster.Entries[0].RuntimeDisplayName == null,
            "Inconsistent IsHero flag must clear runtimeDisplayName and keep count=3.");
        Require(resPris.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict),
            "Expected PrisonerHeroIdentityConflict diagnostic.");
    }

    private static void CheckMissingHeroNamePreservesCompleteTotals()
    {
        var raw = new[]
        {
            new RawRosterElement("CharacterObject_9010", 1, 0, true, isHero: true, runtimeDisplayName: "   "),
            new RawRosterElement("imperial_recruit", 9, 2, true, isHero: false, runtimeDisplayName: null)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 10);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete,
            "Missing optional Hero runtime name must NOT degrade mathematically complete numeric roster to Partial.");
        Require(result.Roster.CapturedTotalCount == 10 && result.Roster.CapturedWoundedCount == 2, "Numeric totals corrupted.");
        var hero = result.Roster.Entries.First(e => e.TroopStringId == "CharacterObject_9010");
        Require(hero.IsHero && hero.RuntimeDisplayName == null, "Expected IsHero=true with null runtimeDisplayName.");
    }

    private static void CheckPrisonerHeroIdentity()
    {
        var raw = new[]
        {
            new RawPrisonerElement("CharacterObject_9020", 1, true, isHero: true, runtimeDisplayName: "Tutsak Bey Kaya"),
            new RawPrisonerElement("looter", 11, true, isHero: false, runtimeDisplayName: "MustBeIgnored")
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 12);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Expected Complete.");
        var byId = result.PrisonerRoster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["CharacterObject_9020"].IsHero && byId["CharacterObject_9020"].RuntimeDisplayName == "Tutsak Bey Kaya",
            "Prisoner Hero runtime name not preserved.");
        Require(!byId["looter"].IsHero && byId["looter"].RuntimeDisplayName == null,
            "Non-Hero prisoner must keep IsHero=false and RuntimeDisplayName=null.");
    }

    private static void CheckUnknownRuntimeHeroStringId()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 19, 10, 0, TimeSpan.Zero);
        var reg = PartyRosterCollector.BuildRosterSnapshot(
            new[] { new RawRosterElement("CharacterObject_9988", 1, 0, true, isHero: true, runtimeDisplayName: "Yoldaş Alp") }, 1).Roster;
        var pris = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(Array.Empty<RawPrisonerElement>(), 0).PrisonerRoster;

        var v4 = CampaignSnapshotFactory.CreateActiveV4Snapshot(
            "v4-hero-id", nowUtc, SnapshotConstants.GameStateCampaign, "Yoldaş Alp", "Bozkır", null, 500, 1, reg, pris);
        var val = SnapshotValidator.Validate(v4, nowUtc);
        Require(val.IsValid, "V4 snapshot with runtime CharacterObject_9988 Hero failed validation: " + string.Join("; ", val.Errors));
    }

    private static void CheckEndToEndV4LoopbackWithWebApi()
    {
        using var temp = new TempDir();
        var app = WebDashboardApp.Create(args: ["--logging:loglevel:default=Warning"], portOverride: 0);
        app.StartAsync().GetAwaiter().GetResult();
        try
        {
            var server = (Microsoft.AspNetCore.Hosting.Server.IServer)app.Services.GetService(typeof(Microsoft.AspNetCore.Hosting.Server.IServer))!;
            var address = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
            var endpoint = address.TrimEnd('/') + "/api/snapshots";
            var store = (SnapshotStore)app.Services.GetService(typeof(SnapshotStore))!;

            using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 7001);
            using var transport = new LoopbackHttpSnapshotTransport(endpoint, TimeSpan.FromSeconds(3));
            using var publisher = new SnapshotPublisher(transport, logger);

            var reg = PartyRosterCollector.BuildRosterSnapshot(new[]
            {
                new RawRosterElement("main_hero", 1, 0, true, isHero: true, runtimeDisplayName: "Komutan Demir"),
                new RawRosterElement("CharacterObject_9001", 1, 1, true, isHero: true, runtimeDisplayName: "Kâşif Selin Şahin"),
                new RawRosterElement("imperial_legionary", 10, 2, true, isHero: false, runtimeDisplayName: null)
            }, 12).Roster;

            var pris = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(new[]
            {
                new RawPrisonerElement("CharacterObject_9002", 1, true, isHero: true, runtimeDisplayName: "Tutsak Bey Kaya"),
                new RawPrisonerElement("looter", 7, true, isHero: false, runtimeDisplayName: null)
            }, 8).PrisonerRoster;

            var v4 = CampaignSnapshotFactory.CreateActiveV4Snapshot(
                "v4-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Komutan Demir", "Bozkır", null, 45_000, 12, reg, pris);

            publisher.Enqueue(v4);
            WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "V4 snapshot was not delivered.");

            var state = store.GetCurrentState();
            Require(state.Snapshot != null && state.Snapshot.SchemaVersion == 4 && state.Snapshot.TroopCount == 12,
                "Web store did not persist V4 snapshot cleanly.");
            var regHero = state.Snapshot.Roster!.Entries.First(e => e.TroopStringId == "CharacterObject_9001");
            Require(regHero.IsHero && regHero.RuntimeDisplayName == "Kâşif Selin Şahin" && regHero.WoundedCount == 1,
                "Regular Hero identity lost in Web store.");
            var prisHero = state.Snapshot.PrisonerRoster!.Entries.First(e => e.TroopStringId == "CharacterObject_9002");
            Require(prisHero.IsHero && prisHero.RuntimeDisplayName == "Tutsak Bey Kaya",
                "Prisoner Hero identity lost in Web store.");

            // V1 mainMenu clears active V4 snapshot cleanly
            publisher.Enqueue(CampaignSnapshotFactory.CreateSessionEndedSnapshot("v4-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateMainMenu));
            WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(4), "mainMenu clearing snapshot not delivered.");
            var cleared = store.GetCurrentState();
            Require(cleared.ConnectionStatus == "waiting" && !cleared.HasSnapshot && cleared.Snapshot == null,
                "mainMenu did not clear active V4 snapshot.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void WaitUntil(Func<bool> predicate, TimeSpan timeout, string failureMessage)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (predicate()) return;
            Thread.Sleep(15);
        }

        throw new InvalidOperationException(failureMessage);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
