using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class Program
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("1. Existing V1 JSON remains accepted", TestV1JsonAccepted),
            ("2. Existing V1 serialized output remains compatible across serializers", TestV1SerializedCompatibility),
            ("3. V1 does not emit a null roster property and rejects roster on V1", TestV1DoesNotEmitRoster),
            ("4. Valid Complete V2 roster", TestValidCompleteV2),
            ("5. Valid Partial V2 roster", TestValidPartialV2),
            ("6. Valid Unavailable V2 roster (with and without parent TroopCount)", TestValidUnavailableV2),
            ("7. Empty Complete V2 roster with zero TroopCount", TestEmptyCompleteWithZeroTroops),
            ("8. Missing TroopStringId rejected", TestMissingTroopStringId),
            ("9. Whitespace TroopStringId rejected", TestWhitespaceTroopStringId),
            ("10. Negative Count rejected", TestNegativeCount),
            ("11. Zero Count entry rejected", TestZeroCountEntry),
            ("12. Negative WoundedCount rejected", TestNegativeWoundedCount),
            ("13. WoundedCount greater than Count rejected", TestWoundedGreaterThanCount),
            ("14. Duplicate TroopStringIds rejected (ordinal case-sensitive)", TestDuplicateTroopStringIds),
            ("15. Complete roster total mismatch or null TroopCount rejected", TestCompleteTotalMismatch),
            ("16. Partial roster count exceeding parent TroopCount rejected", TestPartialExceedsParentTroopCount),
            ("17. Captured totals mismatch (total and wounded) rejected", TestCapturedTotalsMismatch),
            ("18. Invalid CaptureStatus (enum value and JSON string) rejected", TestInvalidCaptureStatus),
            ("19. Missing diagnostics for Partial roster rejected", TestMissingDiagnosticsForPartial),
            ("20. Missing diagnostics and non-empty data for Unavailable roster rejected", TestInvalidUnavailableRoster),
            ("21. Integer overflow detection on Count and WoundedCount sums", TestIntegerOverflowDetection),
            ("22. Unknown but well-formed modded troop StringId accepted", TestUnknownWellFormedModdedStringId),
            ("23. Too many roster entries rejected", TestTooManyEntries),
            ("24. Excessively long, malformed, duplicate, or excessive diagnostic codes rejected", TestInvalidDiagnosticCodes),
            ("25. Unknown JSON properties rejected at root, roster, and entry levels + payload size measurements", TestUnknownJsonPropertiesAndMeasureSizes)
        }
        .Concat(PrisonerRosterContractTests.GetTests())
        .Concat(HeroIdentityContractTests.GetTests())
        .Concat(HeroCultureV5ContractTests.GetTests())
        .Concat(WorldContextV6ContractTests.GetTests())
        .Concat(KingdomV7ContractTests.GetTests())
        .Concat(PartyBattleV8ContractTests.GetTests())
        .ToArray();

        foreach (var (name, run) in tests)
        {
            run();
            Console.WriteLine($"PASS  {name}");
        }

        Console.WriteLine($"ALL {tests.Length} CONTRACTS TESTS PASSED");
        return 0;
    }

    private static CampaignSnapshot MakeV1Snapshot() => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV1,
        SessionId = "gb-v1-compat",
        CapturedAtUtc = FixedUtcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = null,
        Gold = 1_500_000_000,
        TroopCount = 29,
        Roster = null
    };

    private static CampaignSnapshot MakeV2CompleteSnapshot(
        int? troopCount = 29,
        IReadOnlyList<PartyRosterEntry>? entries = null,
        int? capturedTotal = null,
        int? capturedWounded = null,
        IReadOnlyList<string>? diagnostics = null)
    {
        var list = entries ?? new[]
        {
            new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 },
            new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 3 },
            new PartyRosterEntry { TroopStringId = "battanian_fian_champion", Count = 10, WoundedCount = 1 }
        };

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "gb-v2-session",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = "empire",
            Gold = 1_500_000_000,
            TroopCount = troopCount,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = list,
                CapturedTotalCount = capturedTotal ?? list.Sum(e => e.Count),
                CapturedWoundedCount = capturedWounded ?? list.Sum(e => e.WoundedCount),
                DiagnosticCodes = diagnostics ?? Array.Empty<string>()
            }
        };
    }

    private static JsonSerializerOptions CreateWebJsonOptions()
    {
        var opts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        opts.Converters.Add(new CampaignSnapshotJsonConverter());
        return opts;
    }

    private static void TestV1JsonAccepted()
    {
        var v1Json = """{"schemaVersion":1,"sessionId":"gb-legacy-1","capturedAtUtc":"2026-12-16T12:00:00.0000000Z","source":"gameBridge","gameState":"campaign","playerName":"Geralt","clanName":"of Rivia","culture":null,"gold":1500000000,"troopCount":29}""";
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v1Json), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot is not null, $"V1 JSON rejected: {string.Join("; ", parsed.Errors)}");
        Require(parsed.Snapshot!.SchemaVersion == 1 && parsed.Snapshot.Roster is null, "Parsed V1 must keep SchemaVersion=1 and Roster=null.");
        Require(parsed.Snapshot.Gold == 1_500_000_000 && parsed.Snapshot.TroopCount == 29, "Parsed V1 metrics mismatch.");
    }

    private static void TestV1SerializedCompatibility()
    {
        var v1 = MakeV1Snapshot();
        var wireContracts = CampaignSnapshotSerializer.Serialize(v1);
        var wireWeb = JsonSerializer.Serialize(v1, CreateWebJsonOptions());

        Require(!wireWeb.Contains("\\u002B", StringComparison.Ordinal), "Web converter must not HTML-escape UTC timestamp offset.");

        var parsedContracts = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireContracts), FixedUtcNow);
        var parsedWeb = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireWeb), FixedUtcNow);
        Require(parsedContracts.IsValid && parsedWeb.IsValid, "Serialized V1 failed round-trip parsing.");
        Require(parsedContracts.Snapshot!.SchemaVersion == 1 && parsedWeb.Snapshot!.SchemaVersion == 1, "V1 schemaVersion mismatch.");
        Require(parsedContracts.Snapshot.CapturedAtUtc == parsedWeb.Snapshot!.CapturedAtUtc &&
                parsedContracts.Snapshot.Gold == parsedWeb.Snapshot!.Gold &&
                parsedContracts.Snapshot.TroopCount == parsedWeb.Snapshot!.TroopCount,
            "Contracts serializer and Web JsonConverter diverged semantically on V1.");
    }

    private static void TestV1DoesNotEmitRoster()
    {
        var v1 = MakeV1Snapshot();
        var wireContracts = CampaignSnapshotSerializer.Serialize(v1);
        var wireWeb = JsonSerializer.Serialize(v1, CreateWebJsonOptions());

        using (var doc = JsonDocument.Parse(wireContracts))
        {
            Require(!doc.RootElement.TryGetProperty("roster", out _), "Contracts serializer must NOT emit 'roster' on V1.");
            Require(doc.RootElement.EnumerateObject().Count() == 10, "V1 must contain exactly 10 properties.");
        }

        using (var doc = JsonDocument.Parse(wireWeb))
        {
            Require(!doc.RootElement.TryGetProperty("roster", out _), "Web JsonConverter must NOT emit 'roster' on V1.");
            Require(doc.RootElement.GetProperty("culture").ValueKind == JsonValueKind.Null, "V1 nullable fields must remain explicit null.");
        }

        // V1 DTO with non-null Roster rejected by validator
        v1.Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Unavailable,
            DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
        };
        Require(!SnapshotValidator.Validate(v1, FixedUtcNow).IsValid, "V1 DTO with non-null Roster must fail validation.");

        // V1 JSON containing "roster": null must be rejected (do not reinterpret V1 as V2)
        var badV1Json = """{"schemaVersion":1,"sessionId":"s1","capturedAtUtc":"2026-12-16T12:00:00Z","source":"demo","gameState":"campaign","roster":null}""";
        var parsedBad = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV1Json), FixedUtcNow);
        Require(!parsedBad.IsValid, "V1 JSON with 'roster' field must be rejected.");
    }

    private static void TestValidCompleteV2()
    {
        var v2 = MakeV2CompleteSnapshot();
        var validation = SnapshotValidator.Validate(v2, FixedUtcNow);
        Require(validation.IsValid, $"Valid Complete V2 rejected: {string.Join("; ", validation.Errors)}");
        Require(v2.Roster!.Entries[1].GetHealthyCount() == 15, "GetHealthyCount() must equal Count - WoundedCount.");

        var wireContracts = CampaignSnapshotSerializer.Serialize(v2);
        var wireWeb = JsonSerializer.Serialize(v2, CreateWebJsonOptions());
        Require(!wireWeb.Contains("\\u002B", StringComparison.Ordinal), "Web converter must not HTML-escape UTC timestamp offset on V2.");

        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireContracts), FixedUtcNow);
        var parsedWeb = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireWeb), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot?.Roster is not null && parsedWeb.IsValid && parsedWeb.Snapshot?.Roster is not null, "V2 JSON round-trip failed.");
        Require(parsed.Snapshot!.Roster!.CaptureStatus == PartyRosterCaptureStatus.Complete &&
                parsed.Snapshot.Roster.Entries.Count == 3 &&
                parsed.Snapshot.Roster.CapturedTotalCount == 29 &&
                parsed.Snapshot.Roster.CapturedWoundedCount == 4 &&
                parsedWeb.Snapshot!.Roster!.Entries.Count == 3,
            "Round-tripped V2 roster values mismatch.");
    }

    private static void TestValidPartialV2()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 35,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 20, WoundedCount = 2 }
            },
            capturedTotal: 20,
            capturedWounded: 2,
            diagnostics: new[] { PartyRosterDiagnosticCodes.RosterEntrySkipped, PartyRosterDiagnosticCodes.RosterCaptureIncomplete });
        v2.Roster!.CaptureStatus = PartyRosterCaptureStatus.Partial;

        var validation = SnapshotValidator.Validate(v2, FixedUtcNow);
        Require(validation.IsValid, $"Valid Partial V2 rejected: {string.Join("; ", validation.Errors)}");

        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(CampaignSnapshotSerializer.Serialize(v2)), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot!.Roster!.CaptureStatus == PartyRosterCaptureStatus.Partial &&
                parsed.Snapshot.Roster.DiagnosticCodes.Count == 2,
            "Partial V2 round-trip failed.");
    }

    private static void TestValidUnavailableV2()
    {
        // Unavailable with parent TroopCount preserved
        var v2WithCount = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "gb-v2-unavail",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Gold = 5000,
            TroopCount = 42,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PartyRosterEntry>(),
                CapturedTotalCount = 0,
                CapturedWoundedCount = 0,
                DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
            }
        };
        Require(SnapshotValidator.Validate(v2WithCount, FixedUtcNow).IsValid, "Unavailable V2 with parent TroopCount=42 should be valid.");

        // Unavailable on mainMenu with TroopCount=null
        var v2MainMenu = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "gb-v2-menu",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateMainMenu,
            TroopCount = null,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PartyRosterEntry>(),
                CapturedTotalCount = 0,
                CapturedWoundedCount = 0,
                DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
            }
        };
        Require(SnapshotValidator.Validate(v2MainMenu, FixedUtcNow).IsValid, "Unavailable V2 on mainMenu with null TroopCount should be valid.");
    }

    private static void TestEmptyCompleteWithZeroTroops()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 0,
            entries: Array.Empty<PartyRosterEntry>(),
            capturedTotal: 0,
            capturedWounded: 0);
        Require(SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Empty Complete roster with TroopCount=0 must be valid.");
    }

    private static void TestMissingTroopStringId()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 5,
            entries: new[] { new PartyRosterEntry { TroopStringId = "", Count = 5, WoundedCount = 0 } });
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Empty TroopStringId must fail validation.");
    }

    private static void TestWhitespaceTroopStringId()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 5,
            entries: new[] { new PartyRosterEntry { TroopStringId = "   ", Count = 5, WoundedCount = 0 } });
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Whitespace TroopStringId must fail validation.");
    }

    private static void TestNegativeCount()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 5,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = -1, WoundedCount = 0 } },
            capturedTotal: 0,
            capturedWounded: 0);
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Negative Count must fail validation.");
    }

    private static void TestZeroCountEntry()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 0,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 0, WoundedCount = 0 } },
            capturedTotal: 0,
            capturedWounded: 0);
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Zero Count entry must fail validation.");
    }

    private static void TestNegativeWoundedCount()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 5,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = -1 } },
            capturedTotal: 5,
            capturedWounded: 0);
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Negative WoundedCount must fail validation.");
    }

    private static void TestWoundedGreaterThanCount()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 5,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 6 } },
            capturedTotal: 5,
            capturedWounded: 6);
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "WoundedCount > Count must fail validation.");
    }

    private static void TestDuplicateTroopStringIds()
    {
        var dup = MakeV2CompleteSnapshot(
            troopCount: 10,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 6, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 4, WoundedCount = 1 }
            });
        Require(!SnapshotValidator.Validate(dup, FixedUtcNow).IsValid, "Duplicate TroopStringId must fail validation.");

        // Ordinal case-sensitive check: different case is distinct canonically
        var distinctCase = MakeV2CompleteSnapshot(
            troopCount: 10,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 6, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "Imperial_Recruit", Count = 4, WoundedCount = 0 }
            });
        Require(SnapshotValidator.Validate(distinctCase, FixedUtcNow).IsValid, "Distinct-case TroopStringIds must be treated as ordinal case-sensitive.");
    }

    private static void TestCompleteTotalMismatch()
    {
        var mismatch = MakeV2CompleteSnapshot(troopCount: 30);
        Require(!SnapshotValidator.Validate(mismatch, FixedUtcNow).IsValid, "Complete roster with capturedTotalCount != TroopCount must fail.");

        var nullParent = MakeV2CompleteSnapshot(troopCount: null);
        Require(!SnapshotValidator.Validate(nullParent, FixedUtcNow).IsValid, "Complete roster with null parent TroopCount must fail.");
    }

    private static void TestPartialExceedsParentTroopCount()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 10,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 15, WoundedCount = 0 } },
            capturedTotal: 15,
            capturedWounded: 0,
            diagnostics: new[] { PartyRosterDiagnosticCodes.RosterCaptureIncomplete });
        v2.Roster!.CaptureStatus = PartyRosterCaptureStatus.Partial;

        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Partial roster with capturedTotalCount > parent TroopCount must fail.");
    }

    private static void TestCapturedTotalsMismatch()
    {
        var badTotal = MakeV2CompleteSnapshot(troopCount: 29, capturedTotal: 28, capturedWounded: 4);
        Require(!SnapshotValidator.Validate(badTotal, FixedUtcNow).IsValid, "capturedTotalCount != sum(entries.count) must fail.");

        var badWounded = MakeV2CompleteSnapshot(troopCount: 29, capturedTotal: 29, capturedWounded: 3);
        Require(!SnapshotValidator.Validate(badWounded, FixedUtcNow).IsValid, "capturedWoundedCount != sum(entries.woundedCount) must fail.");
    }

    private static void TestInvalidCaptureStatus()
    {
        var badEnum = MakeV2CompleteSnapshot();
        badEnum.Roster!.CaptureStatus = (PartyRosterCaptureStatus)99;
        Require(!SnapshotValidator.Validate(badEnum, FixedUtcNow).IsValid, "Undefined PartyRosterCaptureStatus enum value must fail.");

        foreach (var badStatus in new[] { "\"complete\"", "\"Unknown\"", "0", "null" })
        {
            var json = $$$"""{"schemaVersion":2,"sessionId":"s1","capturedAtUtc":"2026-12-16T12:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":{{{badStatus}}},"entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
            var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
            Require(!parsed.IsValid, $"Invalid JSON captureStatus {badStatus} should be rejected.");
        }
    }

    private static void TestMissingDiagnosticsForPartial()
    {
        var v2 = MakeV2CompleteSnapshot(
            troopCount: 30,
            entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 20, WoundedCount = 0 } },
            capturedTotal: 20,
            capturedWounded: 0,
            diagnostics: Array.Empty<string>());
        v2.Roster!.CaptureStatus = PartyRosterCaptureStatus.Partial;

        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Partial roster with empty diagnostics must fail.");
    }

    private static void TestInvalidUnavailableRoster()
    {
        var missingDiag = MakeV2CompleteSnapshot(troopCount: 10, entries: Array.Empty<PartyRosterEntry>(), capturedTotal: 0, capturedWounded: 0, diagnostics: Array.Empty<string>());
        missingDiag.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(missingDiag, FixedUtcNow).IsValid, "Unavailable roster without diagnostics must fail.");

        var nonEmptyEntries = MakeV2CompleteSnapshot(troopCount: 10, entries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 0 } }, capturedTotal: 5, capturedWounded: 0, diagnostics: new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable });
        nonEmptyEntries.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(nonEmptyEntries, FixedUtcNow).IsValid, "Unavailable roster with non-empty entries must fail.");
    }

    private static void TestIntegerOverflowDetection()
    {
        var countOverflow = MakeV2CompleteSnapshot(
            troopCount: 100,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "troop_a", Count = int.MaxValue, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "troop_b", Count = 1, WoundedCount = 0 }
            },
            capturedTotal: 100,
            capturedWounded: 0);
        var resCount = SnapshotValidator.Validate(countOverflow, FixedUtcNow);
        Require(!resCount.IsValid && resCount.Errors.Any(e => e.Contains("overflowed", StringComparison.OrdinalIgnoreCase)),
            "Count sum Int32 overflow must be explicitly detected.");

        var woundedOverflow = MakeV2CompleteSnapshot(
            troopCount: 100,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "troop_a", Count = 10, WoundedCount = int.MaxValue },
                new PartyRosterEntry { TroopStringId = "troop_b", Count = 10, WoundedCount = 1 }
            },
            capturedTotal: 20,
            capturedWounded: 10);
        var resWounded = SnapshotValidator.Validate(woundedOverflow, FixedUtcNow);
        Require(!resWounded.IsValid && resWounded.Errors.Any(e => e.Contains("overflowed", StringComparison.OrdinalIgnoreCase)),
            "WoundedCount sum Int32 overflow must be explicitly detected.");
    }

    private static void TestUnknownWellFormedModdedStringId()
    {
        var modded = MakeV2CompleteSnapshot(
            troopCount: 12,
            entries: new[]
            {
                new PartyRosterEntry { TroopStringId = "custom_mod.paladin-knight_t7", Count = 12, WoundedCount = 2 }
            });
        var res = SnapshotValidator.Validate(modded, FixedUtcNow);
        Require(res.IsValid, $"Well-formed unknown modded StringId should be valid in Contracts: {string.Join("; ", res.Errors)}");
    }

    private static void TestTooManyEntries()
    {
        var entries = Enumerable.Range(1, SnapshotConstants.MaxRosterEntries + 1)
            .Select(i => new PartyRosterEntry { TroopStringId = $"troop_{i:D3}", Count = 1, WoundedCount = 0 })
            .ToArray();

        var v2 = MakeV2CompleteSnapshot(troopCount: entries.Length, entries: entries);
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "Exceeding MaxRosterEntries must fail validation.");
    }

    private static void TestInvalidDiagnosticCodes()
    {
        var tooLong = MakeV2CompleteSnapshot(troopCount: 30, entries: Array.Empty<PartyRosterEntry>(), capturedTotal: 0, capturedWounded: 0,
            diagnostics: new[] { new string('A', SnapshotConstants.MaxDiagnosticCodeLength + 1) });
        tooLong.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(tooLong, FixedUtcNow).IsValid, "Excessively long diagnostic code must fail.");

        var prose = MakeV2CompleteSnapshot(troopCount: 30, entries: Array.Empty<PartyRosterEntry>(), capturedTotal: 0, capturedWounded: 0,
            diagnostics: new[] { "NullReferenceException at Campaign.cs:42" });
        prose.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(prose, FixedUtcNow).IsValid, "Arbitrary prose/stacktrace diagnostic code must fail.");

        var duplicateCode = MakeV2CompleteSnapshot(troopCount: 30, entries: Array.Empty<PartyRosterEntry>(), capturedTotal: 0, capturedWounded: 0,
            diagnostics: new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable, PartyRosterDiagnosticCodes.RosterCaptureUnavailable });
        duplicateCode.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(duplicateCode, FixedUtcNow).IsValid, "Duplicate diagnostic code must fail.");

        var tooManyCodes = MakeV2CompleteSnapshot(troopCount: 30, entries: Array.Empty<PartyRosterEntry>(), capturedTotal: 0, capturedWounded: 0,
            diagnostics: Enumerable.Range(1, SnapshotConstants.MaxRosterDiagnosticCodes + 1).Select(i => $"DiagCode_{i}").ToArray());
        tooManyCodes.Roster!.CaptureStatus = PartyRosterCaptureStatus.Unavailable;
        Require(!SnapshotValidator.Validate(tooManyCodes, FixedUtcNow).IsValid, "Exceeding MaxRosterDiagnosticCodes must fail.");
    }

    private static void TestUnknownJsonPropertiesAndMeasureSizes()
    {
        var unknownRoot = """{"schemaVersion":2,"sessionId":"s1","capturedAtUtc":"2026-12-16T12:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"extra":1,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownRoot), FixedUtcNow).IsValid, "Unknown root property must be rejected.");

        var unknownRoster = """{"schemaVersion":2,"sessionId":"s1","capturedAtUtc":"2026-12-16T12:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[],"extraRoster":true}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownRoster), FixedUtcNow).IsValid, "Unknown roster property must be rejected.");

        var unknownEntry = """{"schemaVersion":2,"sessionId":"s1","capturedAtUtc":"2026-12-16T12:00:00Z","source":"demo","gameState":"campaign","troopCount":5,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"imperial_recruit","count":5,"woundedCount":0,"displayName":"Recruit"}],"capturedTotalCount":5,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownEntry), FixedUtcNow).IsValid, "Unknown entry property (e.g. displayName) must be rejected.");

        // Measure representative V2 serialized payload sizes
        var typical10 = BuildSizedSnapshot(10, 25, 0, 0);
        var typical50 = BuildSizedSnapshot(50, 28, 2, 24);
        var typical100 = BuildSizedSnapshot(100, 30, 2, 24);
        var maxValid = BuildSizedSnapshot(
            SnapshotConstants.MaxRosterEntries,
            SnapshotConstants.MaxTroopStringIdLength,
            SnapshotConstants.MaxRosterDiagnosticCodes,
            SnapshotConstants.MaxDiagnosticCodeLength);

        var bytes10 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typical10));
        var bytes50 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typical50));
        var bytes100 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typical100));
        var bytesMax = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(maxValid));

        Require(SnapshotValidator.Validate(maxValid, FixedUtcNow).IsValid, "Max-bound V2 snapshot must validate.");
        Require(bytesMax < SnapshotConstants.MaxV2PayloadBytes, $"Max-bound V2 payload ({bytesMax} B) must fit under MaxV2PayloadBytes ({SnapshotConstants.MaxV2PayloadBytes} B).");

        Console.WriteLine($"SIZE  V2 Payloads: 10-entry={bytes10} B | 50-entry={bytes50} B | 100-entry={bytes100} B | max-bound(256x128id+16x64diag)={bytesMax} B (limit={SnapshotConstants.MaxV2PayloadBytes} B)");
    }

    private static CampaignSnapshot BuildSizedSnapshot(int entryCount, int idLength, int diagCount, int diagLength)
    {
        var entries = new List<PartyRosterEntry>(entryCount);
        for (var i = 0; i < entryCount; i++)
        {
            var prefix = $"troop_{i:D3}_";
            var id = prefix + new string('a', Math.Max(0, idLength - prefix.Length));
            entries.Add(new PartyRosterEntry { TroopStringId = id, Count = 10, WoundedCount = 2 });
        }

        var diags = new List<string>(diagCount);
        for (var i = 0; i < diagCount; i++)
        {
            var prefix = $"DIAG_{i:D2}_";
            diags.Add(prefix + new string('X', Math.Max(0, diagLength - prefix.Length)));
        }

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = new string('s', SnapshotConstants.MaxSessionIdLength),
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = new string('P', SnapshotConstants.MaxNameLength),
            ClanName = new string('C', SnapshotConstants.MaxNameLength),
            Culture = new string('K', SnapshotConstants.MaxCultureLength),
            Gold = int.MaxValue,
            TroopCount = entryCount * 10,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = entries,
                CapturedTotalCount = entryCount * 10,
                CapturedWoundedCount = entryCount * 2,
                DiagnosticCodes = diags
            }
        };
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
