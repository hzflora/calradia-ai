using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;

internal static class PrisonerRosterCollectorTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("V3 Prisoners: empty prisoner roster with expectedTotal=0 produces Complete (not Unavailable)", CheckEmptyPrisonerRoster),
        ("V3 Prisoners: single prisoner type captured accurately", CheckSinglePrisonerType),
        ("V3 Prisoners: multiple prisoner types captured accurately", CheckMultiplePrisonerTypes),
        ("V3 Prisoners: duplicate StringId aggregation merges counts accurately (ordinal case-sensitive)", CheckDuplicatePrisonerAggregation),
        ("V3 Prisoners: stable ordinal ordering independent of input order", CheckStableOrdinalOrdering),
        ("V3 Prisoners: zero-count prisoner slot is ignored without degrading Complete", CheckZeroCountPrisonerSlotIgnored),
        ("V3 Prisoners: missing or invalid StringId produces Partial + diagnostics", CheckInvalidPrisonerStringId),
        ("V3 Prisoners: negative or out-of-range prisoner counts rejected with Partial + PrisonerEntryCountInvalid", CheckInvalidPrisonerCounts),
        ("V3 Prisoners: duplicate and total prisoner count overflow produces Unavailable + PrisonerEntryAggregationOverflow", CheckPrisonerOverflow),
        ("V3 Prisoners: >256 unique prisoner types deterministically truncated to 256 with Partial + diagnostics", CheckPrisonerEntryLimit),
        ("V3 Prisoners: Complete total reconciliation, Partial mismatch (<expected), and Unavailable mismatch (>expected)", CheckPrisonerTotalReconciliation),
        ("V3 Prisoners: unavailable source or missing expected total produces Unavailable empty roster", CheckUnavailablePrisonerCapture),
        ("V3 Prisoners: unknown well-formed modded troop StringId preserved cleanly", CheckUnknownModdedPrisonerStringId),
        ("V3 Snapshot: CreateActiveV3Snapshot preserves regular Roster and never adds prisoners to TroopCount", CheckV3SnapshotCreationAndTroopCountIndependence),
        ("V3 Architecture: PrisonerRosterCollector and RawPrisonerElement hold zero TaleWorlds references", CheckZeroTaleWorldsReferences),
        ("V3 Web-3.1 E2E: SnapshotPublisher delivers V3 Complete, Partial, Unavailable, >64 KiB dual-roster, and mainMenu clear", CheckEndToEndV3LoopbackWithWebApi)
    ];

    private static void CheckEmptyPrisonerRoster()
    {
        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(Array.Empty<RawPrisonerElement>(), expectedTotalPrisoners: 0);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Empty prisoner roster with 0 prisoners must be Complete.");
        Require(result.PrisonerRoster.Entries.Count == 0 && result.PrisonerRoster.CapturedTotalCount == 0, "Empty prisoner roster must have 0 entries and 0 total.");
        Require(result.PrisonerRoster.DiagnosticCodes.Count == 0, "Complete empty prisoner roster must have empty diagnostics.");
        Require(result.WarningSignature == null, "WarningSignature must be null for Complete.");
    }

    private static void CheckSinglePrisonerType()
    {
        var raw = new[] { new RawPrisonerElement("looter", 9) };
        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 9);

        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Single valid prisoner stack must be Complete.");
        Require(result.PrisonerRoster.Entries.Count == 1, "Expected 1 entry.");
        Require(result.PrisonerRoster.Entries[0].TroopStringId == "looter" && result.PrisonerRoster.Entries[0].Count == 9, "Prisoner entry mismatch.");
        Require(result.PrisonerRoster.CapturedTotalCount == 9, "CapturedTotalCount mismatch.");
    }

    private static void CheckMultiplePrisonerTypes()
    {
        var raw = new[]
        {
            new RawPrisonerElement("sea_raider", 4),
            new RawPrisonerElement("looter", 11),
            new RawPrisonerElement("lord_1_1", 1)
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 16);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Expected Complete.");
        Require(result.PrisonerRoster.Entries.Count == 3 && result.PrisonerRoster.CapturedTotalCount == 16, "Totals mismatch.");
    }

    private static void CheckDuplicatePrisonerAggregation()
    {
        var raw = new[]
        {
            new RawPrisonerElement("looter", 5),
            new RawPrisonerElement("Looter", 2),
            new RawPrisonerElement("looter", 8)
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 15);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Duplicate merge must remain Complete.");
        Require(result.PrisonerRoster.Entries.Count == 2, "Ordinal case-sensitive distinct IDs must NOT merge.");
        Require(result.PrisonerRoster.Entries[0].TroopStringId == "Looter" && result.PrisonerRoster.Entries[0].Count == 2, "Uppercase 'Looter' must sort first.");
        Require(result.PrisonerRoster.Entries[1].TroopStringId == "looter" && result.PrisonerRoster.Entries[1].Count == 13, "Lowercase 'looter' must merge to 13.");
        Require(result.PrisonerRoster.CapturedTotalCount == 15, "Merged total mismatch.");
    }

    private static void CheckStableOrdinalOrdering()
    {
        var orderA = new[]
        {
            new RawPrisonerElement("z_bandit", 2),
            new RawPrisonerElement("A_lord", 1),
            new RawPrisonerElement("m_raider", 4),
            new RawPrisonerElement("a_looter", 3)
        };
        var orderB = orderA.Reverse().ToArray();

        var resA = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(orderA, 10);
        var resB = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(orderB, 10);
        var expected = new[] { "A_lord", "a_looter", "m_raider", "z_bandit" };

        for (var i = 0; i < expected.Length; i++)
        {
            Require(resA.PrisonerRoster.Entries[i].TroopStringId == expected[i], $"Order A mismatch at {i}.");
            Require(resB.PrisonerRoster.Entries[i].TroopStringId == expected[i], $"Order B mismatch at {i}.");
        }
    }

    private static void CheckZeroCountPrisonerSlotIgnored()
    {
        var raw = new[]
        {
            new RawPrisonerElement("looter", 0),
            new RawPrisonerElement("sea_raider", 6)
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 6);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Zero-count slot must not degrade Complete.");
        Require(result.PrisonerRoster.Entries.Count == 1 && result.PrisonerRoster.Entries[0].TroopStringId == "sea_raider", "Zero-count slot must not be emitted.");
    }

    private static void CheckInvalidPrisonerStringId()
    {
        var tooLong = new string('p', SnapshotConstants.MaxTroopStringIdLength + 1);
        var raw = new[]
        {
            new RawPrisonerElement("looter", 5),
            new RawPrisonerElement(null, 2, hasCharacter: false),
            new RawPrisonerElement("invalid id", 1),
            new RawPrisonerElement(tooLong, 1)
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 9);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial, "Invalid StringIds must produce Partial.");
        Require(result.PrisonerRoster.Entries.Count == 1 && result.PrisonerRoster.CapturedTotalCount == 5, "Only valid prisoner entry must remain.");
        Require(result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntryStringIdMissing), "Expected PrisonerEntryStringIdMissing.");
        Require(result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped), "Expected PrisonerEntrySkipped.");
        Require(result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete), "Expected PrisonerCaptureIncomplete.");
    }

    private static void CheckInvalidPrisonerCounts()
    {
        var raw = new[]
        {
            new RawPrisonerElement("looter", 5),
            new RawPrisonerElement("bandit_a", -2),
            new RawPrisonerElement("bandit_b", SnapshotConstants.MaxPrisonerCount + 1)
        };

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 5);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial, "Invalid counts must produce Partial.");
        Require(result.PrisonerRoster.Entries.Count == 1 && result.PrisonerRoster.CapturedTotalCount == 5, "Valid prisoner entry must remain.");
        Require(result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntryCountInvalid), "Expected PrisonerEntryCountInvalid.");
    }

    private static void CheckPrisonerOverflow()
    {
        var dupOverflow = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[] { new RawPrisonerElement("looter", 60_000), new RawPrisonerElement("looter", 60_000) },
            expectedTotalPrisoners: SnapshotConstants.MaxPrisonerCount);
        Require(dupOverflow.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable &&
                dupOverflow.PrisonerRoster.Entries.Count == 0 &&
                dupOverflow.PrisonerRoster.CapturedTotalCount == 0 &&
                dupOverflow.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow),
            "Duplicate prisoner overflow must produce Unavailable + PrisonerEntryAggregationOverflow.");

        var sumOverflow = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[] { new RawPrisonerElement("p_a", 60_000), new RawPrisonerElement("p_b", 60_000) },
            expectedTotalPrisoners: SnapshotConstants.MaxPrisonerCount);
        Require(sumOverflow.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable &&
                sumOverflow.PrisonerRoster.Entries.Count == 0 &&
                sumOverflow.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow),
            "Total prisoner sum overflow must produce Unavailable + PrisonerEntryAggregationOverflow.");
    }

    private static void CheckPrisonerEntryLimit()
    {
        const int totalTypes = 270;
        var raw = Enumerable.Range(0, totalTypes)
            .Reverse()
            .Select(i => new RawPrisonerElement($"prisoner_{i:D3}", 2))
            .ToArray();

        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: totalTypes * 2);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial, ">256 prisoner types must produce Partial.");
        Require(result.PrisonerRoster.Entries.Count == SnapshotConstants.MaxPrisonerRosterEntries, "Must keep exactly 256 prisoner entries.");
        Require(result.PrisonerRoster.Entries[0].TroopStringId == "prisoner_000" &&
                result.PrisonerRoster.Entries[255].TroopStringId == "prisoner_255",
            "Deterministic ordinal truncation must keep prisoner_000..prisoner_255.");
        Require(result.PrisonerRoster.CapturedTotalCount == 256 * 2, "CapturedTotalCount must reflect included entries.");
        Require(result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped) &&
                result.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete),
            "Expected PrisonerEntrySkipped and PrisonerCaptureIncomplete diagnostics.");
    }

    private static void CheckPrisonerTotalReconciliation()
    {
        var complete = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[] { new RawPrisonerElement("looter", 10) }, expectedTotalPrisoners: 10);
        Require(complete.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete, "Matching totals must be Complete.");

        var lower = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[] { new RawPrisonerElement("looter", 7) }, expectedTotalPrisoners: 10);
        Require(lower.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial &&
                lower.PrisonerRoster.CapturedTotalCount == 7 &&
                lower.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete),
            "capturedTotal < expectedTotal must produce Partial + PrisonerCaptureIncomplete.");

        var higher = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[] { new RawPrisonerElement("looter", 12) }, expectedTotalPrisoners: 10);
        Require(higher.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable &&
                higher.PrisonerRoster.Entries.Count == 0 &&
                higher.PrisonerRoster.CapturedTotalCount == 0 &&
                higher.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable),
            "capturedTotal > expectedTotal must produce Unavailable + PrisonerCaptureUnavailable.");
    }

    private static void CheckUnavailablePrisonerCapture()
    {
        var unavailSource = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(null, expectedTotalPrisoners: 5, sourceRosterAvailable: false, unavailableReason: "PrisonRoster is null.");
        Require(unavailSource.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable &&
                unavailSource.PrisonerRoster.Entries.Count == 0 &&
                unavailSource.PrisonerRoster.CapturedTotalCount == 0 &&
                unavailSource.PrisonerRoster.DiagnosticCodes.Contains(PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable),
            "Unavailable source must produce Unavailable empty prisoner roster.");

        var nullExpected = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(new[] { new RawPrisonerElement("looter", 4) }, expectedTotalPrisoners: null);
        Require(nullExpected.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable &&
                nullExpected.PrisonerRoster.Entries.Count == 0,
            "Null expected prisoner total must produce Unavailable.");
    }

    private static void CheckUnknownModdedPrisonerStringId()
    {
        var raw = new[] { new RawPrisonerElement("mod_my_world.corsair_captain-t5", 3) };
        var result = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(raw, expectedTotalPrisoners: 3);
        Require(result.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete &&
                result.PrisonerRoster.Entries.Count == 1 &&
                result.PrisonerRoster.Entries[0].TroopStringId == "mod_my_world.corsair_captain-t5",
            "Unknown well-formed modded prisoner StringId must be preserved.");
    }

    private static void CheckV3SnapshotCreationAndTroopCountIndependence()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 16, 0, 0, TimeSpan.Zero);
        var regular = PartyRosterCollector.BuildRosterSnapshot(
            new[]
            {
                new RawRosterElement("main_hero", 1, 0),
                new RawRosterElement("imperial_legionary", 20, 4)
            },
            expectedParentTroopCount: 21).Roster;

        var prisoners = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
            new[]
            {
                new RawPrisonerElement("imperial_legionary", 7),
                new RawPrisonerElement("looter", 15)
            },
            expectedTotalPrisoners: 22).PrisonerRoster;

        var v3 = CampaignSnapshotFactory.CreateActiveV3Snapshot(
            sessionId: "v3-factory-1",
            capturedAtUtc: nowUtc,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: null,
            gold: 1_500_000_000,
            troopCount: 21,
            roster: regular,
            prisonerRoster: prisoners);

        Require(v3.SchemaVersion == SnapshotConstants.SchemaVersionV3, "SchemaVersion must be 3.");
        Require(v3.TroopCount == 21, "Prisoners MUST NEVER alter CampaignSnapshot.TroopCount (must stay 21, not 43).");
        Require(v3.Roster != null && v3.Roster.CapturedTotalCount == 21 && v3.Roster.CapturedWoundedCount == 4,
            "Regular roster must remain unchanged with wounded count preserved.");
        Require(v3.PrisonerRoster != null && v3.PrisonerRoster.CapturedTotalCount == 22 && v3.PrisonerRoster.Entries.Count == 2,
            "Prisoner roster must remain separate with its own total.");

        var validation = SnapshotValidator.Validate(v3, nowUtc);
        Require(validation.IsValid, "V3 snapshot failed SnapshotValidator: " + string.Join("; ", validation.Errors));
    }

    private static void CheckZeroTaleWorldsReferences()
    {
        var types = new[] { typeof(PrisonerRosterCollector), typeof(RawPrisonerElement), typeof(PrisonerRosterCollectionResult) };
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var type in types)
        {
            foreach (var field in type.GetFields(flags))
            {
                Require(!(field.FieldType.FullName?.StartsWith("TaleWorlds.", StringComparison.Ordinal) ?? false),
                    $"{type.Name}.{field.Name} must not reference TaleWorlds.");
            }
            foreach (var method in type.GetMethods(flags))
            {
                Require(!(method.ReturnType.FullName?.StartsWith("TaleWorlds.", StringComparison.Ordinal) ?? false),
                    $"{type.Name}.{method.Name} must not return TaleWorlds type.");
            }
        }
    }

    private static void CheckEndToEndV3LoopbackWithWebApi()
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

            using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 6001);
            using var transport = new LoopbackHttpSnapshotTransport(endpoint, TimeSpan.FromSeconds(3));
            using var publisher = new SnapshotPublisher(transport, logger);

            // 1) V3 with empty Complete prisoner roster
            var reg1 = PartyRosterCollector.BuildRosterSnapshot(new[] { new RawRosterElement("imperial_legionary", 10, 2) }, 10).Roster;
            var prisEmpty = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(Array.Empty<RawPrisonerElement>(), 0).PrisonerRoster;
            publisher.Enqueue(CampaignSnapshotFactory.CreateActiveV3Snapshot(
                "v3-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 5000, 10, reg1, prisEmpty));
            WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "V3 empty-prisoner snapshot not delivered.");

            var s1 = store.GetCurrentState();
            Require(s1.Snapshot != null && s1.Snapshot.SchemaVersion == 3 && s1.Snapshot.TroopCount == 10 &&
                    s1.Snapshot.PrisonerRoster != null &&
                    s1.Snapshot.PrisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Complete &&
                    s1.Snapshot.PrisonerRoster.CapturedTotalCount == 0 &&
                    s1.Snapshot.PrisonerRoster.Entries.Count == 0,
                "Web store did not preserve V3 empty Complete prisoner roster.");

            // 2) V3 with large dual roster (> 64 KiB V2 limit, <= 128 KiB V3 limit)
            var largeReg = PartyRosterCollector.BuildRosterSnapshot(
                Enumerable.Range(0, 256).Select(i => new RawRosterElement($"regular_long_unit_id_{i:D3}_" + new string('r', 80), 2, 1)).ToArray(),
                512).Roster;
            var largePris = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
                Enumerable.Range(0, 256).Select(i => new RawPrisonerElement($"prisoner_long_unit_id_{i:D3}_" + new string('p', 80), 3)).ToArray(),
                768).PrisonerRoster;

            var largeV3 = CampaignSnapshotFactory.CreateActiveV3Snapshot(
                "v3-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 9999, 512, largeReg, largePris);
            var largeV3Bytes = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(largeV3));
            Require(largeV3Bytes > SnapshotConstants.MaxV2PayloadBytes && largeV3Bytes <= SnapshotConstants.MaxV3PayloadBytes,
                $"Expected large dual-roster V3 between 64 KiB and 128 KiB, got {largeV3Bytes} B.");

            publisher.Enqueue(largeV3);
            WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(4), "Large V3 (>64 KiB) snapshot not delivered.");
            var s2 = store.GetCurrentState();
            Require(s2.Snapshot != null && s2.Snapshot.TroopCount == 512 &&
                    s2.Snapshot.Roster!.Entries.Count == 256 &&
                    s2.Snapshot.PrisonerRoster!.Entries.Count == 256 &&
                    s2.Snapshot.PrisonerRoster.CapturedTotalCount == 768,
                "Large V3 dual-roster snapshot not preserved accurately in Web SnapshotStore.");

            // 3) mainMenu clears V3 including PrisonerRoster
            publisher.Enqueue(CampaignSnapshotFactory.CreateSessionEndedSnapshot("v3-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateMainMenu));
            WaitUntil(() => publisher.SentSuccessCount == 3, TimeSpan.FromSeconds(4), "mainMenu clearing snapshot not delivered.");
            var s3 = store.GetCurrentState();
            Require(s3.ConnectionStatus == "waiting" && !s3.HasSnapshot && s3.Snapshot == null,
                "mainMenu did not clear active V3 snapshot.");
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
