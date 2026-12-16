using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;
using CalradiaAI.Web.Services;

internal static class PartyRosterCollectorTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        // A. Roster aggregation tests
        ("V2 Roster: empty roster with TroopCount=0 produces Complete empty snapshot", CheckEmptyRosterWithZeroTroops),
        ("V2 Roster: single troop stack captured accurately", CheckSingleTroopStack),
        ("V2 Roster: multiple distinct troop stacks captured accurately", CheckMultipleDistinctTroopStacks),
        ("V2 Roster: duplicate troop StringIds are merged for Count and WoundedCount", CheckDuplicateTroopStringIdsMerged),
        ("V2 Roster: case-sensitive ordinal StringIds are preserved without merging", CheckCaseSensitiveOrdinalStringIds),
        ("V2 Roster: output entries are deterministically sorted by ordinal StringId", CheckDeterministicOrdinalSorting),
        ("V2 Roster: zero-count source entry is ignored and does not degrade Complete", CheckZeroCountSourceEntryIgnored),
        ("V2 Roster: missing or empty StringId is skipped safely with Partial status", CheckMissingStringIdSkippedSafely),
        ("V2 Roster: invalid StringId format or excessive length is skipped with Partial status", CheckInvalidStringIdFormatSkipped),
        ("V2 Roster: negative troop count is rejected with RosterEntryCountInvalid", CheckNegativeTroopCountRejected),
        ("V2 Roster: negative wounded count is rejected with RosterEntryCountInvalid", CheckNegativeWoundedCountRejected),
        ("V2 Roster: wounded count exceeding total count is rejected safely", CheckWoundedExceedingCountRejected),
        ("V2 Roster: duplicate aggregation overflow produces Unavailable + RosterEntryAggregationOverflow", CheckDuplicateAggregationOverflow),
        ("V2 Roster: total sum overflow across stacks produces Unavailable + RosterEntryAggregationOverflow", CheckTotalCountOverflow),
        ("V2 Roster: >256 unique troop types deterministically truncated to 256 with Partial + diagnostics", CheckMoreThan256TroopTypesTruncated),
        ("V2 Roster: unknown well-formed modded StringIds are preserved cleanly", CheckUnknownModdedStringIdsPreserved),

        // B. Count semantics tests
        ("V2 Roster: Number maps to Count (includes wounded) and WoundedNumber maps to WoundedCount", CheckCountAndWoundedSemantics),
        ("V2 Roster: Complete capture satisfies sum(Count) == CapturedTotalCount == parent TroopCount", CheckCompleteSumMatchesParentTroopCount),
        ("V2 Roster: capturedTotal < parentTotal produces Partial + RosterCaptureIncomplete", CheckCountMismatchLowerThanParent),
        ("V2 Roster: capturedTotal > parentTotal produces Unavailable + RosterCaptureUnavailable", CheckCountMismatchHigherThanParent),
        ("V2 Roster: unavailable source or missing parent TroopCount produces Unavailable empty roster", CheckUnavailableRosterSemantics),

        // C. Contracts V2 & Web-3 integration tests
        ("V2 Contracts: Complete, Partial, and Unavailable V2 snapshots pass SnapshotValidator", CheckContractsValidationForAllCaptureStatuses),
        ("V2 Contracts: invalid V2 snapshots are blocked by SnapshotPublisher and never sent", CheckInvalidV2BlockedByPublisher),
        ("V2 Contracts: serialized V2 JSON contains roster while V1 JSON omits roster", CheckV2ContainsRosterAndV1OmitsRoster),
        ("V2 Contracts: JSON serialization and Web parser round-trip preserves WoundedCount and diagnostics", CheckV2JsonWebParserRoundTrip),
        ("V2 Web-3 E2E: SnapshotPublisher delivers V2 Complete, Partial, Unavailable, and modded rosters to live Web API", CheckEndToEndV2LoopbackWithWebApi),
        ("V2 Publisher: enforces 64 KiB payload limit for V2 (accepting >16 KiB 256-entry roster) and 16 KiB for V1", CheckVersionAwarePayloadSizeLimits),

        // D. Lifecycle, regression & threading isolation tests
        ("V2 Regression: V1 active factory and serialization remain backward compatible", CheckV1BackwardCompatibility),
        ("V2 Regression: active V2 snapshot preserves real 0/int.MaxValue gold and never overwrites parent TroopCount", CheckActiveV2PreservesParentFields),
        ("V2 Regression: mainMenu V1 transition clears an active V2 campaign snapshot in live Web SnapshotStore", CheckMainMenuClearsActiveV2Snapshot),
        ("V2 Regression: capacity-1 latest-snapshot-wins queue works with V2 snapshots", CheckLatestSnapshotWinsWithV2),
        ("V2 Regression: retry/recovery and Dispose cancellation work identically with V2 snapshots", CheckRetryAndDisposeWithV2),
        ("V2 Architecture: collector, factory, serializer, and publisher hold zero TaleWorlds type references", CheckZeroTaleWorldsReferencesInNonAdapterTypes),
        ("V2 Diagnostics: measure payload byte sizes (10/50/100/256 types) and aggregation throughput", CheckPayloadSizesAndPerformanceBudget)
    ];

    private static void CheckEmptyRosterWithZeroTroops()
    {
        var result = PartyRosterCollector.BuildRosterSnapshot(Array.Empty<RawRosterElement>(), expectedParentTroopCount: 0);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Empty roster with TroopCount=0 must be Complete.");
        Require(result.Roster.Entries.Count == 0, "Entries must be empty.");
        Require(result.Roster.CapturedTotalCount == 0 && result.Roster.CapturedWoundedCount == 0, "Captured totals must be 0.");
        Require(result.Roster.DiagnosticCodes.Count == 0, "DiagnosticCodes must be empty for Complete.");
        Require(result.WarningSignature == null, "WarningSignature must be null for Complete.");
    }

    private static void CheckSingleTroopStack()
    {
        var raw = new[] { new RawRosterElement("imperial_legionary", totalCount: 12, woundedCount: 3) };
        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 12);

        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Single valid stack must be Complete.");
        Require(result.Roster.Entries.Count == 1, "Expected 1 entry.");
        Require(result.Roster.Entries[0].TroopStringId == "imperial_legionary", "TroopStringId mismatch.");
        Require(result.Roster.Entries[0].Count == 12, "Count mismatch.");
        Require(result.Roster.Entries[0].WoundedCount == 3, "WoundedCount mismatch.");
        Require(result.Roster.Entries[0].GetHealthyCount() == 9, "HealthyCount derivation mismatch.");
        Require(result.Roster.CapturedTotalCount == 12 && result.Roster.CapturedWoundedCount == 3, "Roster totals mismatch.");
    }

    private static void CheckMultipleDistinctTroopStacks()
    {
        var raw = new[]
        {
            new RawRosterElement("main_hero", 1, 0),
            new RawRosterElement("battanian_fian_champion", 18, 4),
            new RawRosterElement("vlandian_banner_knight", 10, 2)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 29);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Expected Complete.");
        Require(result.Roster.Entries.Count == 3, "Expected 3 entries.");
        Require(result.Roster.CapturedTotalCount == 29, "Expected CapturedTotalCount=29.");
        Require(result.Roster.CapturedWoundedCount == 6, "Expected CapturedWoundedCount=6.");
    }

    private static void CheckDuplicateTroopStringIdsMerged()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 5, 1),
            new RawRosterElement("battanian_volunteer", 4, 0),
            new RawRosterElement("imperial_recruit", 7, 3)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 16);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Duplicate merge must remain Complete.");
        Require(result.Roster.Entries.Count == 2, $"Expected 2 merged entries, got {result.Roster.Entries.Count}.");
        Require(result.Roster.Entries[0].TroopStringId == "battanian_volunteer" && result.Roster.Entries[0].Count == 4, "First sorted entry mismatch.");
        Require(result.Roster.Entries[1].TroopStringId == "imperial_recruit", "Merged entry id mismatch.");
        Require(result.Roster.Entries[1].Count == 12, $"Merged Count must be 12, got {result.Roster.Entries[1].Count}.");
        Require(result.Roster.Entries[1].WoundedCount == 4, $"Merged WoundedCount must be 4, got {result.Roster.Entries[1].WoundedCount}.");
        Require(result.Roster.CapturedTotalCount == 16 && result.Roster.CapturedWoundedCount == 4, "Merged totals mismatch.");
    }

    private static void CheckCaseSensitiveOrdinalStringIds()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 6, 1),
            new RawRosterElement("Imperial_Recruit", 4, 2)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 10);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Distinct-case ordinal IDs must both be kept.");
        Require(result.Roster.Entries.Count == 2, "Ordinal case-sensitive IDs must NOT be merged.");
        // Ordinal order: 'I' (0x49) precedes 'i' (0x69)
        Require(result.Roster.Entries[0].TroopStringId == "Imperial_Recruit" && result.Roster.Entries[0].Count == 4,
            "Uppercase 'Imperial_Recruit' must precede lowercase 'imperial_recruit' in ordinal sort.");
        Require(result.Roster.Entries[1].TroopStringId == "imperial_recruit" && result.Roster.Entries[1].Count == 6,
            "Lowercase 'imperial_recruit' must be second.");
    }

    private static void CheckDeterministicOrdinalSorting()
    {
        var orderA = new[]
        {
            new RawRosterElement("z_troop", 3, 0),
            new RawRosterElement("A_troop", 2, 1),
            new RawRosterElement("m_troop", 5, 2),
            new RawRosterElement("a_troop", 4, 0)
        };
        var orderB = new[]
        {
            new RawRosterElement("a_troop", 4, 0),
            new RawRosterElement("m_troop", 5, 2),
            new RawRosterElement("A_troop", 2, 1),
            new RawRosterElement("z_troop", 3, 0)
        };

        var resA = PartyRosterCollector.BuildRosterSnapshot(orderA, 14);
        var resB = PartyRosterCollector.BuildRosterSnapshot(orderB, 14);
        var expectedOrder = new[] { "A_troop", "a_troop", "m_troop", "z_troop" };

        for (var i = 0; i < expectedOrder.Length; i++)
        {
            Require(resA.Roster.Entries[i].TroopStringId == expectedOrder[i], $"Order A mismatch at {i}.");
            Require(resB.Roster.Entries[i].TroopStringId == expectedOrder[i], $"Order B mismatch at {i}.");
        }
    }

    private static void CheckZeroCountSourceEntryIgnored()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 0, 0),
            new RawRosterElement("battanian_fian", 5, 1)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 5);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Zero-count slot should not degrade Complete.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.Entries[0].TroopStringId == "battanian_fian",
            "Zero-count entry must not be emitted.");
        Require(result.Roster.CapturedTotalCount == 5 && result.Roster.CapturedWoundedCount == 1, "Totals mismatch.");
    }

    private static void CheckMissingStringIdSkippedSafely()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 8, 1),
            new RawRosterElement(null, 2, 0, hasCharacter: false),
            new RawRosterElement("   ", 1, 0, hasCharacter: true)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 11);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, "Missing StringId must produce Partial.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.CapturedTotalCount == 8, "Valid entries must be preserved.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryStringIdMissing),
            "Expected RosterEntryStringIdMissing diagnostic.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterCaptureIncomplete),
            "Expected RosterCaptureIncomplete diagnostic when capturedTotal < parentTotal.");
    }

    private static void CheckInvalidStringIdFormatSkipped()
    {
        var tooLong = new string('x', SnapshotConstants.MaxTroopStringIdLength + 1);
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 5, 0),
            new RawRosterElement("invalid id with spaces", 2, 0),
            new RawRosterElement(tooLong, 3, 0)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 10);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, "Invalid StringIds must produce Partial.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.CapturedTotalCount == 5, "Only valid entry must remain.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntrySkipped),
            "Expected RosterEntrySkipped diagnostic.");
    }

    private static void CheckNegativeTroopCountRejected()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 5, 0),
            new RawRosterElement("khuzait_nomad", -2, 0)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 5);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, "Negative count must produce Partial.");
        Require(result.Roster.Entries.Count == 1, "Invalid entry must be skipped.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryCountInvalid),
            "Expected RosterEntryCountInvalid diagnostic.");
    }

    private static void CheckNegativeWoundedCountRejected()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 5, 0),
            new RawRosterElement("khuzait_nomad", 4, -1)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 9);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, "Negative wounded count must produce Partial.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.CapturedTotalCount == 5, "Invalid wounded entry must be skipped.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryCountInvalid),
            "Expected RosterEntryCountInvalid diagnostic.");
    }

    private static void CheckWoundedExceedingCountRejected()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 6, 2),
            new RawRosterElement("sturgian_warrior", 3, 5)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 9);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, "Wounded > Count must produce Partial.");
        Require(result.Roster.Entries.Count == 1 && result.Roster.Entries[0].TroopStringId == "imperial_recruit",
            "Only valid entry must remain.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryCountInvalid),
            "Expected RosterEntryCountInvalid diagnostic.");
    }

    private static void CheckDuplicateAggregationOverflow()
    {
        var raw = new[]
        {
            new RawRosterElement("imperial_recruit", 60_000, 10),
            new RawRosterElement("imperial_recruit", 60_000, 20)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: SnapshotConstants.MaxTroopCount);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable, "Duplicate aggregation overflow must produce Unavailable.");
        Require(result.Roster.Entries.Count == 0 && result.Roster.CapturedTotalCount == 0, "Unavailable must have empty entries and 0 totals.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow),
            "Expected RosterEntryAggregationOverflow diagnostic.");
    }

    private static void CheckTotalCountOverflow()
    {
        var raw = new[]
        {
            new RawRosterElement("troop_alpha", 60_000, 0),
            new RawRosterElement("troop_beta", 60_000, 0)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: SnapshotConstants.MaxTroopCount);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable, "Total sum overflow must produce Unavailable.");
        Require(result.Roster.Entries.Count == 0 && result.Roster.CapturedTotalCount == 0, "Unavailable must have empty entries and 0 totals.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow),
            "Expected RosterEntryAggregationOverflow diagnostic.");
    }

    private static void CheckMoreThan256TroopTypesTruncated()
    {
        const int totalTypes = 265;
        var raw = new List<RawRosterElement>(totalTypes);
        // Add in reverse order to prove deterministic ordinal truncation (keeps 000..255, drops 256..264).
        for (var i = totalTypes - 1; i >= 0; i--)
        {
            raw.Add(new RawRosterElement($"troop_{i:D3}", totalCount: 2, woundedCount: i % 2));
        }

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: totalTypes * 2);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial, ">256 unique troop types must be Partial.");
        Require(result.Roster.Entries.Count == SnapshotConstants.MaxRosterEntries,
            $"Expected exactly {SnapshotConstants.MaxRosterEntries} entries, got {result.Roster.Entries.Count}.");
        Require(result.Roster.Entries[0].TroopStringId == "troop_000", "First retained entry must be troop_000.");
        Require(result.Roster.Entries[255].TroopStringId == "troop_255", "Last retained entry must be troop_255.");
        Require(result.Roster.CapturedTotalCount == 256 * 2, "CapturedTotalCount must reflect included entries only.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntrySkipped),
            "Expected RosterEntrySkipped diagnostic.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterCaptureIncomplete),
            "Expected RosterCaptureIncomplete diagnostic.");
    }

    private static void CheckUnknownModdedStringIdsPreserved()
    {
        var raw = new[]
        {
            new RawRosterElement("mod_my_kingdom.heavy_lancer-t6", 14, 2),
            new RawRosterElement("custom_hero_01", 1, 1)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 15);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Well-formed modded StringIds must produce Complete.");
        Require(result.Roster.Entries.Count == 2, "Both modded entries must be preserved.");
        Require(result.Roster.Entries[0].TroopStringId == "custom_hero_01" && result.Roster.Entries[0].WoundedCount == 1,
            "Modded hero entry mismatch.");
        Require(result.Roster.Entries[1].TroopStringId == "mod_my_kingdom.heavy_lancer-t6" && result.Roster.Entries[1].Count == 14,
            "Modded troop entry mismatch.");
    }

    private static void CheckCountAndWoundedSemantics()
    {
        // Mirrors verified Bannerlord v1.4.8.119303 TroopRoster semantics:
        // Number = total members INCLUDING wounded, WoundedNumber = wounded subset.
        var raw = new[]
        {
            new RawRosterElement("imperial_legionary", totalCount: 10, woundedCount: 5), // 5 healthy + 5 wounded
            new RawRosterElement("battanian_fian_champion", totalCount: 5, woundedCount: 5), // all wounded
            new RawRosterElement("vlandian_sergeant", totalCount: 7, woundedCount: 0) // all healthy
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 22);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Expected Complete.");

        var byId = result.Roster.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["imperial_legionary"].Count == 10 && byId["imperial_legionary"].WoundedCount == 5 && byId["imperial_legionary"].GetHealthyCount() == 5,
            "Partial wounded semantics mismatch.");
        Require(byId["battanian_fian_champion"].Count == 5 && byId["battanian_fian_champion"].WoundedCount == 5 && byId["battanian_fian_champion"].GetHealthyCount() == 0,
            "All-wounded semantics mismatch.");
        Require(byId["vlandian_sergeant"].Count == 7 && byId["vlandian_sergeant"].WoundedCount == 0 && byId["vlandian_sergeant"].GetHealthyCount() == 7,
            "All-healthy semantics mismatch.");
        Require(result.Roster.CapturedTotalCount == 22 && result.Roster.CapturedWoundedCount == 10,
            "Aggregated total/wounded semantics mismatch.");
    }

    private static void CheckCompleteSumMatchesParentTroopCount()
    {
        var raw = new[]
        {
            new RawRosterElement("main_hero", 1, 0),
            new RawRosterElement("imperial_recruit", 15, 2),
            new RawRosterElement("aserai_mameluke_soldier", 8, 1)
        };

        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 24);
        var entrySum = result.Roster.Entries.Sum(e => e.Count);
        var woundedSum = result.Roster.Entries.Sum(e => e.WoundedCount);
        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete, "Expected Complete.");
        Require(entrySum == 24 && result.Roster.CapturedTotalCount == 24, "Entry sum must equal CapturedTotalCount and parent TroopCount.");
        Require(woundedSum == 3 && result.Roster.CapturedWoundedCount == 3, "Wounded sum must equal CapturedWoundedCount.");
    }

    private static void CheckCountMismatchLowerThanParent()
    {
        var raw = new[] { new RawRosterElement("imperial_recruit", 10, 1) };
        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 15);

        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial,
            "Captured total < parent TroopCount must be Partial, never Complete.");
        Require(result.Roster.CapturedTotalCount == 10, "CapturedTotalCount must remain 10 (not fabricated to 15).");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterCaptureIncomplete),
            "Expected RosterCaptureIncomplete diagnostic.");
    }

    private static void CheckCountMismatchHigherThanParent()
    {
        var raw = new[] { new RawRosterElement("imperial_recruit", 20, 2) };
        var result = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 15);

        Require(result.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable,
            "Captured total > parent TroopCount cannot be Complete or Partial and must degrade to Unavailable.");
        Require(result.Roster.Entries.Count == 0 && result.Roster.CapturedTotalCount == 0 && result.Roster.CapturedWoundedCount == 0,
            "Unavailable roster must be empty with zero totals.");
        Require(result.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterCaptureUnavailable),
            "Expected RosterCaptureUnavailable diagnostic.");
    }

    private static void CheckUnavailableRosterSemantics()
    {
        var nullSource = PartyRosterCollector.BuildRosterSnapshot(null, expectedParentTroopCount: 10, sourceRosterAvailable: false, unavailableReason: "MemberRoster is null.");
        Require(nullSource.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable, "Null source must be Unavailable.");
        Require(nullSource.Roster.Entries.Count == 0 && nullSource.Roster.CapturedTotalCount == 0 && nullSource.Roster.CapturedWoundedCount == 0,
            "Unavailable must have empty entries and 0 totals.");
        Require(nullSource.Roster.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterCaptureUnavailable),
            "Expected RosterCaptureUnavailable.");

        var nullParent = PartyRosterCollector.BuildRosterSnapshot(new[] { new RawRosterElement("imperial_recruit", 5, 0) }, expectedParentTroopCount: null);
        Require(nullParent.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable, "Missing parent TroopCount must produce Unavailable.");
        Require(nullParent.Roster.Entries.Count == 0 && nullParent.Roster.CapturedTotalCount == 0, "Unavailable must be empty.");
    }

    private static void CheckContractsValidationForAllCaptureStatuses()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 0, 0, TimeSpan.Zero);

        var completeRoster = PartyRosterCollector.BuildRosterSnapshot(
            new[] { new RawRosterElement("imperial_recruit", 10, 2) }, 10).Roster;
        var completeSnap = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-val-1", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 5000, 10, completeRoster);
        var completeVal = SnapshotValidator.Validate(completeSnap, nowUtc);
        Require(completeVal.IsValid, "Complete V2 failed validation: " + string.Join("; ", completeVal.Errors));

        var partialRoster = PartyRosterCollector.BuildRosterSnapshot(
            new[] { new RawRosterElement("imperial_recruit", 8, 1), new RawRosterElement(null, 2, 0, false) }, 10).Roster;
        var partialSnap = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-val-2", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 5000, 10, partialRoster);
        var partialVal = SnapshotValidator.Validate(partialSnap, nowUtc);
        Require(partialVal.IsValid, "Partial V2 failed validation: " + string.Join("; ", partialVal.Errors));

        var unavailRoster = PartyRosterCollector.BuildRosterSnapshot(null, 10, sourceRosterAvailable: false).Roster;
        var unavailSnap = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-val-3", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 5000, 10, unavailRoster);
        var unavailVal = SnapshotValidator.Validate(unavailSnap, nowUtc);
        Require(unavailVal.IsValid, "Unavailable V2 failed validation: " + string.Join("; ", unavailVal.Errors));
    }

    private static void CheckInvalidV2BlockedByPublisher()
    {
        using var temp = new TempDir();
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 5, 0, TimeSpan.Zero);
        var rgl = new ConcurrentQueue<string>();
        var transportCalls = 0;

        using var logger = new GameBridgeLogger(temp.Path, rgl.Enqueue, () => nowUtc, 5001);
        using var transport = new FakeSnapshotTransport((_, __) =>
        {
            Interlocked.Increment(ref transportCalls);
            return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
        });
        using var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);

        // Intentionally broken V2 snapshot (Complete with mismatched total)
        var brokenV2 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "bad-v2",
            CapturedAtUtc = nowUtc,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 100,
            TroopCount = 10,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 0 } },
                CapturedTotalCount = 5,
                CapturedWoundedCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        publisher.Enqueue(brokenV2);
        WaitUntil(() => rgl.Any(l => l.Contains("yerel doğrulamadan geçemedi", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(3), "Publisher did not log validation rejection for invalid V2 snapshot.");
        Thread.Sleep(80);
        Require(Volatile.Read(ref transportCalls) == 0, "Invalid V2 snapshot must NEVER be sent to transport.");
    }

    private static void CheckV2ContainsRosterAndV1OmitsRoster()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 10, 0, TimeSpan.Zero);
        var v1 = CampaignSnapshotFactory.CreateActiveSnapshot("s-v1", nowUtc, SnapshotConstants.GameStateCampaign, "Ayla", "Bozkır", null, 100, 5);
        var v1Json = SnapshotJsonSerializer.Serialize(v1);
        Require(v1Json.Contains("\"schemaVersion\":1", StringComparison.Ordinal), "V1 schemaVersion missing.");
        Require(!v1Json.Contains("\"roster\"", StringComparison.Ordinal), "V1 JSON must omit 'roster' completely.");

        var roster = PartyRosterCollector.BuildRosterSnapshot(new[] { new RawRosterElement("khuzait_nomad", 5, 1) }, 5).Roster;
        var v2 = CampaignSnapshotFactory.CreateActiveV2Snapshot("s-v2", nowUtc, SnapshotConstants.GameStateCampaign, "Ayla", "Bozkır", null, 100, 5, roster);
        var v2Json = SnapshotJsonSerializer.Serialize(v2);
        Require(v2Json.Contains("\"schemaVersion\":2", StringComparison.Ordinal), "V2 schemaVersion missing.");
        Require(v2Json.Contains("\"roster\":{", StringComparison.Ordinal), "V2 JSON must contain 'roster' object.");
        Require(v2Json.Contains("\"troopStringId\":\"khuzait_nomad\"", StringComparison.Ordinal), "V2 JSON missing troopStringId.");
        Require(v2Json.Contains("\"woundedCount\":1", StringComparison.Ordinal), "V2 JSON missing woundedCount.");
    }

    private static void CheckV2JsonWebParserRoundTrip()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 15, 0, TimeSpan.Zero);
        var roster = PartyRosterCollector.BuildRosterSnapshot(
            new[]
            {
                new RawRosterElement("imperial_legionary", 12, 4),
                new RawRosterElement("battanian_fian_champion", 6, 6),
                new RawRosterElement(null, 2, 0, hasCharacter: false)
            },
            expectedParentTroopCount: 20).Roster;

        var v2 = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-rt-1", nowUtc, SnapshotConstants.GameStateCampaign, "Tunric", "dey Corvand", null, 42000, 20, roster);

        var json = SnapshotJsonSerializer.Serialize(v2);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), nowUtc.AddSeconds(1));
        Require(parsed.IsValid && parsed.Snapshot != null && parsed.Snapshot.Roster != null,
            "Web SnapshotJsonParser rejected V2 JSON: " + string.Join("; ", parsed.Errors));

        var r = parsed.Snapshot.Roster;
        Require(parsed.Snapshot.SchemaVersion == 2, "SchemaVersion must be 2.");
        Require(parsed.Snapshot.TroopCount == 20, "Parent TroopCount must remain 20.");
        Require(r.CaptureStatus == PartyRosterCaptureStatus.Partial, "CaptureStatus must round-trip as Partial.");
        Require(r.CapturedTotalCount == 18 && r.CapturedWoundedCount == 10, "Captured totals must round-trip.");
        Require(r.Entries.Count == 2, "Entries count mismatch.");
        Require(r.Entries[0].TroopStringId == "battanian_fian_champion" && r.Entries[0].Count == 6 && r.Entries[0].WoundedCount == 6,
            "Entry[0] round-trip mismatch.");
        Require(r.Entries[1].TroopStringId == "imperial_legionary" && r.Entries[1].Count == 12 && r.Entries[1].WoundedCount == 4,
            "Entry[1] round-trip mismatch.");
        Require(r.DiagnosticCodes.Contains(PartyRosterDiagnosticCodes.RosterEntryStringIdMissing),
            "DiagnosticCode missing after round-trip.");
    }

    private static void CheckEndToEndV2LoopbackWithWebApi()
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

            using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 5002);
            using var transport = new LoopbackHttpSnapshotTransport(endpoint, TimeSpan.FromSeconds(2));
            using var publisher = new SnapshotPublisher(transport, logger);

            // 1) Complete V2 with modded troop + wounded troops
            var completeRoster = PartyRosterCollector.BuildRosterSnapshot(
                new[]
                {
                    new RawRosterElement("main_hero", 1, 0),
                    new RawRosterElement("imperial_legionary", 15, 4),
                    new RawRosterElement("mod_my_mod.royal_guard", 13, 2)
                },
                expectedParentTroopCount: 29).Roster;

            publisher.Enqueue(CampaignSnapshotFactory.CreateActiveV2Snapshot(
                "v2-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 1_500_000_000, 29, completeRoster));
            WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "V2 Complete snapshot was not delivered.");

            var state1 = store.GetCurrentState();
            Require(state1.ConnectionStatus == "connected" && state1.Snapshot != null && state1.Snapshot.SchemaVersion == 2,
                "Web store did not persist V2 snapshot.");
            Require(state1.Snapshot.Roster != null && state1.Snapshot.Roster.CaptureStatus == PartyRosterCaptureStatus.Complete,
                "Web store did not persist Complete roster.");
            Require(state1.Snapshot.Roster.Entries.Count == 3 && state1.Snapshot.Roster.CapturedTotalCount == 29 && state1.Snapshot.Roster.CapturedWoundedCount == 6,
                "Web store did not preserve V2 roster counts.");
            Require(state1.Snapshot.Roster.Entries.Any(e => e.TroopStringId == "mod_my_mod.royal_guard" && e.Count == 13 && e.WoundedCount == 2),
                "Web store did not preserve modded troop entry.");

            // 2) Partial V2
            var partialRoster = PartyRosterCollector.BuildRosterSnapshot(
                new[] { new RawRosterElement("imperial_legionary", 20, 5) }, expectedParentTroopCount: 25).Roster;
            publisher.Enqueue(CampaignSnapshotFactory.CreateActiveV2Snapshot(
                "v2-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 1_500_000_000, 25, partialRoster));
            WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(4), "V2 Partial snapshot was not delivered.");

            var state2 = store.GetCurrentState();
            Require(state2.Snapshot != null && state2.Snapshot.TroopCount == 25, "Parent TroopCount must stay 25 on Partial.");
            Require(state2.Snapshot.Roster != null && state2.Snapshot.Roster.CaptureStatus == PartyRosterCaptureStatus.Partial && state2.Snapshot.Roster.CapturedTotalCount == 20,
                "Web store did not persist Partial roster accurately.");

            // 3) Unavailable V2
            var unavailRoster = PartyRosterCollector.BuildRosterSnapshot(null, 25, sourceRosterAvailable: false).Roster;
            publisher.Enqueue(CampaignSnapshotFactory.CreateActiveV2Snapshot(
                "v2-e2e", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 1_500_000_000, 25, unavailRoster));
            WaitUntil(() => publisher.SentSuccessCount == 3, TimeSpan.FromSeconds(4), "V2 Unavailable snapshot was not delivered.");

            var state3 = store.GetCurrentState();
            Require(state3.Snapshot != null && state3.Snapshot.Roster != null && state3.Snapshot.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable,
                "Web store did not persist Unavailable roster.");
            Require(state3.Snapshot.TroopCount == 25 && state3.Snapshot.Roster.Entries.Count == 0,
                "Unavailable roster must keep parent TroopCount=25 and empty entries.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckVersionAwarePayloadSizeLimits()
    {
        using var temp = new TempDir();
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 20, 0, TimeSpan.Zero);
        var sentLengths = new ConcurrentQueue<int>();

        using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => nowUtc, 5003);
        using var transport = new FakeSnapshotTransport((json, _) =>
        {
            sentLengths.Enqueue(Encoding.UTF8.GetByteCount(json));
            return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
        });
        using var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);

        // Build a 256-entry V2 roster whose JSON exceeds 16 KiB (V1 cap) while staying well within 64 KiB (V2 cap).
        var raw = new List<RawRosterElement>(SnapshotConstants.MaxRosterEntries);
        for (var i = 0; i < SnapshotConstants.MaxRosterEntries; i++)
        {
            raw.Add(new RawRosterElement($"custom_mod_faction_long_troop_identifier_unit_{i:D3}", totalCount: 3, woundedCount: 1));
        }

        var roster = PartyRosterCollector.BuildRosterSnapshot(raw, expectedParentTroopCount: 256 * 3).Roster;
        var largeV2 = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-size", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 1000, 256 * 3, roster);

        publisher.Enqueue(largeV2);
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(3),
            "Publisher rejected a valid >16 KiB V2 snapshot that fits within the 64 KiB V2 cap.");

        Require(sentLengths.TryDequeue(out var bytes), "Expected recorded payload byte count.");
        Require(bytes > SnapshotConstants.MaxPayloadBytes && bytes <= SnapshotConstants.MaxV2PayloadBytes,
            $"Expected payload size between 16 KiB and 64 KiB, observed {bytes} bytes.");
    }

    private static void CheckV1BackwardCompatibility()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 25, 0, TimeSpan.Zero);
        var v1 = CampaignSnapshotFactory.CreateActiveSnapshot(
            "v1-compat", nowUtc, SnapshotConstants.GameStateCampaign, "Tunric", "dey Corvand", null, 1000, 25);

        Require(v1.SchemaVersion == 1 && v1.Roster == null, "CreateActiveSnapshot must remain V1 with null Roster.");
        var val = SnapshotValidator.Validate(v1, nowUtc);
        Require(val.IsValid, "V1 snapshot must pass SnapshotValidator.");
        var json = SnapshotJsonSerializer.Serialize(v1);
        Require(!json.Contains("\"roster\"", StringComparison.Ordinal), "Serialized V1 must omit roster.");
    }

    private static void CheckActiveV2PreservesParentFields()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 30, 0, TimeSpan.Zero);
        var partialRoster = PartyRosterCollector.BuildRosterSnapshot(
            new[] { new RawRosterElement("imperial_recruit", 5, 0) }, expectedParentTroopCount: 12).Roster;

        var zeroGold = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-fields", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 0, 12, partialRoster);
        Require(zeroGold.SchemaVersion == 2, "SchemaVersion must be 2.");
        Require(zeroGold.Gold == 0, "Real zero gold must be preserved.");
        Require(zeroGold.TroopCount == 12 && zeroGold.Roster.CapturedTotalCount == 5,
            "Parent TroopCount must NOT be overwritten by Partial CapturedTotalCount.");

        var maxGold = CampaignSnapshotFactory.CreateActiveV2Snapshot(
            "v2-fields", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, int.MaxValue, 0,
            PartyRosterCollector.BuildRosterSnapshot(Array.Empty<RawRosterElement>(), 0).Roster);
        Require(maxGold.Gold == int.MaxValue && maxGold.TroopCount == 0, "int.MaxValue gold and 0 TroopCount must be preserved.");
    }

    private static void CheckMainMenuClearsActiveV2Snapshot()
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

            using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 5004);
            using var transport = new LoopbackHttpSnapshotTransport(endpoint, TimeSpan.FromSeconds(2));
            using var publisher = new SnapshotPublisher(transport, logger);

            var roster = PartyRosterCollector.BuildRosterSnapshot(new[] { new RawRosterElement("main_hero", 1, 0) }, 1).Roster;
            publisher.Enqueue(CampaignSnapshotFactory.CreateActiveV2Snapshot(
                "v2-clear", DateTimeOffset.UtcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 500, 1, roster));
            WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "Active V2 snapshot not sent.");
            Require(store.GetCurrentState().Snapshot?.SchemaVersion == 2, "Expected active V2 snapshot in store.");

            var menu = CampaignSnapshotFactory.CreateSessionEndedSnapshot("v2-clear", DateTimeOffset.UtcNow, SnapshotConstants.GameStateMainMenu);
            Require(menu.SchemaVersion == 1 && menu.Roster == null, "mainMenu lifecycle snapshot remains V1.");
            publisher.Enqueue(menu);
            WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(4), "mainMenu snapshot not sent.");

            var cleared = store.GetCurrentState();
            Require(cleared.ConnectionStatus == "waiting" && !cleared.HasSnapshot && cleared.Snapshot == null,
                "mainMenu transition did not clear active V2 snapshot state.");
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckLatestSnapshotWinsWithV2()
    {
        using var temp = new TempDir();
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 35, 0, TimeSpan.Zero);
        using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => nowUtc, 5005);

        var firstEntered = new ManualResetEventSlim(false);
        var releaseFirst = new ManualResetEventSlim(false);
        var sentPayloads = new ConcurrentQueue<string>();
        var callCount = 0;

        using var transport = new FakeSnapshotTransport((json, ct) =>
        {
            var n = Interlocked.Increment(ref callCount);
            sentPayloads.Enqueue(json);
            if (n == 1)
            {
                firstEntered.Set();
                releaseFirst.Wait(ct);
            }
            return Task.FromResult(new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK"));
        });
        using var publisher = new SnapshotPublisher(transport, logger, utcNowProvider: () => nowUtc);

        publisher.Enqueue(MakeV2("s-v2-q", nowUtc, "troop_1", 10));
        Require(firstEntered.Wait(TimeSpan.FromSeconds(3)), "First V2 send did not start.");

        publisher.Enqueue(MakeV2("s-v2-q", nowUtc, "troop_2", 20));
        publisher.Enqueue(MakeV2("s-v2-q", nowUtc, "troop_3", 30));
        publisher.Enqueue(MakeV2("s-v2-q", nowUtc, "troop_4", 40));

        Require(publisher.ReplacedSnapshotCount == 2, $"Expected 2 replaced V2 snapshots, got {publisher.ReplacedSnapshotCount}.");
        releaseFirst.Set();

        WaitUntil(() => publisher.SentSuccessCount == 2, TimeSpan.FromSeconds(3), "Latest V2 snapshot was not delivered.");
        var payloads = sentPayloads.ToArray();
        Require(payloads.Length == 2, "Expected 2 payloads.");
        Require(payloads[0].Contains("\"troop_1\"", StringComparison.Ordinal), "First payload must contain troop_1.");
        Require(payloads[1].Contains("\"troop_4\"", StringComparison.Ordinal), "Second payload must contain latest troop_4.");
    }

    private static void CheckRetryAndDisposeWithV2()
    {
        using var temp = new TempDir();
        var attempts = 0;
        var cancelObserved = new ManualResetEventSlim(false);
        var holdEntered = new ManualResetEventSlim(false);

        using var logger = new GameBridgeLogger(temp.Path, _ => { }, () => DateTimeOffset.Now, 5006);
        var transport = new FakeSnapshotTransport(async (_, ct) =>
        {
            var n = Interlocked.Increment(ref attempts);
            if (n == 1) return new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: "Connection refused");
            if (n == 2) return new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK");
            holdEntered.Set();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelObserved.Set(); throw; }
            return new SnapshotSendResult(SnapshotSendStatus.Success, 200, "OK");
        });

        var options = new SnapshotPublisherOptions
        {
            InitialRetryDelay = TimeSpan.FromMilliseconds(30),
            MaxRetryDelay = TimeSpan.FromMilliseconds(80)
        };
        var publisher = new SnapshotPublisher(transport, logger, options);

        publisher.Enqueue(MakeV2("s-v2-retry", DateTimeOffset.UtcNow, "imperial_recruit", 5));
        WaitUntil(() => publisher.SentSuccessCount == 1, TimeSpan.FromSeconds(4), "V2 retry recovery failed.");

        publisher.Enqueue(MakeV2("s-v2-retry", DateTimeOffset.UtcNow, "imperial_legionary", 8));
        Require(holdEntered.Wait(TimeSpan.FromSeconds(3)), "In-flight V2 request did not start.");

        publisher.Dispose();
        Require(cancelObserved.Wait(TimeSpan.FromSeconds(2)), "Dispose did not cancel in-flight V2 request.");
        Require(transport.Disposed, "Transport not disposed.");
    }

    private static void CheckZeroTaleWorldsReferencesInNonAdapterTypes()
    {
        var nonAdapterTypes = new[]
        {
            typeof(PartyRosterCollector),
            typeof(RawRosterElement),
            typeof(PartyRosterCollectionResult),
            typeof(CampaignSnapshotFactory),
            typeof(SnapshotJsonSerializer),
            typeof(SnapshotPublisher),
            typeof(LoopbackHttpSnapshotTransport),
            typeof(GameBridgeLogger)
        };

        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var type in nonAdapterTypes)
        {
            foreach (var field in type.GetFields(flags))
            {
                Require(!IsTaleWorldsType(field.FieldType), $"{type.Name} field {field.Name} references TaleWorlds type {field.FieldType.FullName}.");
            }

            foreach (var method in type.GetMethods(flags))
            {
                Require(!IsTaleWorldsType(method.ReturnType), $"{type.Name}.{method.Name} returns TaleWorlds type {method.ReturnType.FullName}.");
                foreach (var param in method.GetParameters())
                {
                    Require(!IsTaleWorldsType(param.ParameterType), $"{type.Name}.{method.Name} param {param.Name} uses TaleWorlds type {param.ParameterType.FullName}.");
                }
            }
        }
    }

    private static void CheckPayloadSizesAndPerformanceBudget()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 16, 18, 40, 0, TimeSpan.Zero);
        var sizes = new[] { 10, 50, 100, 256 };
        var summaryParts = new List<string>();

        foreach (var count in sizes)
        {
            var raw = new RawRosterElement[count];
            for (var i = 0; i < count; i++)
            {
                raw[i] = new RawRosterElement($"imperial_elite_cataphract_{i:D3}", totalCount: 4, woundedCount: 1);
            }

            var roster = PartyRosterCollector.BuildRosterSnapshot(raw, count * 4).Roster;
            var snap = CampaignSnapshotFactory.CreateActiveV2Snapshot(
                "perf-01", nowUtc, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 125000, count * 4, roster);
            var json = CampaignSnapshotSerializer.Serialize(snap);
            var bytes = Encoding.UTF8.GetByteCount(json);
            Require(bytes <= SnapshotConstants.MaxV2PayloadBytes, $"V2 payload for {count} entries exceeded 64 KiB ({bytes} bytes).");
            summaryParts.Add($"{count} types={bytes} B");
        }

        // Measure 1,000 iterations of PartyRosterCollector on a 50-type and 256-type party.
        var raw50 = Enumerable.Range(0, 50).Select(i => new RawRosterElement($"imperial_troop_{i:D3}", 3, i % 2)).ToArray();
        var raw256 = Enumerable.Range(0, 256).Select(i => new RawRosterElement($"imperial_troop_{i:D3}", 3, i % 2)).ToArray();

        // Warmup
        _ = PartyRosterCollector.BuildRosterSnapshot(raw50, 150);
        _ = PartyRosterCollector.BuildRosterSnapshot(raw256, 768);

        const int iterations = 1000;
        var sw50 = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            _ = PartyRosterCollector.BuildRosterSnapshot(raw50, 150);
        }
        sw50.Stop();

        var sw256 = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            _ = PartyRosterCollector.BuildRosterSnapshot(raw256, 768);
        }
        sw256.Stop();

        var avg50Us = sw50.Elapsed.TotalMilliseconds * 1000.0 / iterations;
        var avg256Us = sw256.Elapsed.TotalMilliseconds * 1000.0 / iterations;
        Console.WriteLine($"  [METRICS] V2 UTF-8 payload sizes: {string.Join(", ", summaryParts)}");
        Console.WriteLine($"  [METRICS] PartyRosterCollector avg latency (1000 runs): 50 types={avg50Us:0.0} us, 256 types={avg256Us:0.0} us");
        Require(avg256Us < 2000.0, $"Expected 256-type aggregation well below 2 ms, observed {avg256Us:0.0} us.");
    }

    private static bool IsTaleWorldsType(Type type) =>
        type?.FullName != null && type.FullName.StartsWith("TaleWorlds.", StringComparison.Ordinal);

    private static CampaignSnapshot MakeV2(string sessionId, DateTimeOffset utcNow, string troopId, int count)
    {
        var roster = PartyRosterCollector.BuildRosterSnapshot(new[] { new RawRosterElement(troopId, count, 0) }, count).Roster;
        return CampaignSnapshotFactory.CreateActiveV2Snapshot(
            sessionId, utcNow, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 1000, count, roster);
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
