using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class PrisonerRosterContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);

    public static (string Name, Action Run)[] GetTests() =>
    [
        ("26. V1 and V2 reject prisonerRoster and keep unchanged serialized outputs", TestV1AndV2RejectPrisonerRosterAndStayUnchanged),
        ("27. Valid V3 with empty Complete prisoner roster (TroopCount unaffected)", TestValidV3WithEmptyPrisonerRoster),
        ("28. Valid V3 with multiple prisoner types independent from regular roster", TestValidV3WithMultiplePrisonerTypes),
        ("29. Duplicate prisoner StringIds rejected (ordinal case-sensitive)", TestDuplicatePrisonerStringIds),
        ("30. Invalid prisoner StringId (empty, whitespace, bad char, too long) rejected", TestInvalidPrisonerStringId),
        ("31. Zero or negative prisoner count rejected", TestZeroAndNegativePrisonerCount),
        ("32. Invalid prisoner captureStatus (enum and JSON string) rejected", TestInvalidPrisonerCaptureStatus),
        ("33. Complete prisoner total mismatch rejected and prisoner total stays independent from TroopCount", TestPrisonerTotalMismatchAndIndependence),
        ("34. Partial prisoner roster requires diagnostics and validates when provided", TestPartialPrisonerDiagnostics),
        ("35. Unavailable prisoner roster consistency enforced", TestUnavailablePrisonerConsistency),
        ("36. Unknown but well-formed modded troop StringId accepted in prisonerRoster", TestUnknownModdedPrisonerStringId),
        ("37. Prisoner count Int32 overflow detected explicitly", TestPrisonerArithmeticOverflow),
        ("38. Prisoner entry count limit (>256) rejected", TestPrisonerEntryLimit),
        ("39. V3 serialization round-trip across Contracts serializer, Web JsonConverter, and SnapshotJsonParser", TestV3SerializationRoundTrip),
        ("40. V3 unknown JSON properties rejected + V1/V2/V3 payload size measurements and limits", TestV3UnknownPropertiesAndPayloadSizes)
    ];

    private static CampaignSnapshot MakeV3Snapshot(
        int? troopCount = 29,
        PartyRosterSnapshot? roster = null,
        PrisonerRosterSnapshot? prisonerRoster = null)
    {
        var regularRoster = roster ?? new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0 },
                new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 3 },
                new PartyRosterEntry { TroopStringId = "battanian_fian_champion", Count = 10, WoundedCount = 1 }
            },
            CapturedTotalCount = 29,
            CapturedWoundedCount = 4,
            DiagnosticCodes = Array.Empty<string>()
        };

        var prisoners = prisonerRoster ?? new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "looter", Count = 7 },
                new PrisonerRosterEntry { TroopStringId = "sea_raider", Count = 4 }
            },
            CapturedTotalCount = 11,
            DiagnosticCodes = Array.Empty<string>()
        };

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "gb-v3-session",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = "empire",
            Gold = 1_500_000_000,
            TroopCount = troopCount,
            Roster = regularRoster,
            PrisonerRoster = prisoners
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

    private static void TestV1AndV2RejectPrisonerRosterAndStayUnchanged()
    {
        var v1 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV1,
            SessionId = "v1-check",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 100,
            TroopCount = 5
        };

        var v1Wire = CampaignSnapshotSerializer.Serialize(v1);
        var v1Web = JsonSerializer.Serialize(v1, CreateWebJsonOptions());
        using (var d1 = JsonDocument.Parse(v1Wire))
        using (var d1Web = JsonDocument.Parse(v1Web))
        {
            Require(!d1.RootElement.TryGetProperty("prisonerRoster", out _) && !d1.RootElement.TryGetProperty("roster", out _),
                "V1 Contracts wire JSON must omit roster and prisonerRoster.");
            Require(d1.RootElement.EnumerateObject().Count() == 10, "V1 must have exactly 10 properties.");
            Require(!d1Web.RootElement.TryGetProperty("prisonerRoster", out _) && d1Web.RootElement.EnumerateObject().Count() == 10,
                "V1 Web JsonConverter must emit exactly 10 properties.");
        }

        v1.PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        };
        Require(!SnapshotValidator.Validate(v1, FixedUtcNow).IsValid, "V1 DTO with PrisonerRoster must be rejected.");

        var v2 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV2,
            SessionId = "v2-check",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 100,
            TroopCount = 5,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 1 } },
                CapturedTotalCount = 5,
                CapturedWoundedCount = 1,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        var v2Wire = CampaignSnapshotSerializer.Serialize(v2);
        var v2Web = JsonSerializer.Serialize(v2, CreateWebJsonOptions());
        using (var d2 = JsonDocument.Parse(v2Wire))
        using (var d2Web = JsonDocument.Parse(v2Web))
        {
            Require(d2.RootElement.TryGetProperty("roster", out _) && !d2.RootElement.TryGetProperty("prisonerRoster", out _),
                "V2 Contracts wire JSON must include roster and omit prisonerRoster.");
            Require(d2.RootElement.EnumerateObject().Count() == 11, "V2 must have exactly 11 properties.");
            Require(d2Web.RootElement.TryGetProperty("roster", out _) && !d2Web.RootElement.TryGetProperty("prisonerRoster", out _),
                "V2 Web JsonConverter must include roster and omit prisonerRoster.");
        }

        v2.PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        };
        Require(!SnapshotValidator.Validate(v2, FixedUtcNow).IsValid, "V2 DTO with PrisonerRoster must be rejected.");

        var v2JsonWithPrisoners = """{"schemaVersion":2,"sessionId":"s2","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v2JsonWithPrisoners), FixedUtcNow).IsValid,
            "V2 JSON containing prisonerRoster must be rejected.");
    }

    private static void TestValidV3WithEmptyPrisonerRoster()
    {
        var v3 = MakeV3Snapshot(
            troopCount: 29,
            prisonerRoster: new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            });

        var val = SnapshotValidator.Validate(v3, FixedUtcNow);
        Require(val.IsValid, $"Valid V3 with empty Complete prisoner roster failed: {string.Join("; ", val.Errors)}");
        Require(v3.TroopCount == 29 && v3.PrisonerRoster!.CapturedTotalCount == 0, "Regular TroopCount must stay 29 when prisoners = 0.");
    }

    private static void TestValidV3WithMultiplePrisonerTypes()
    {
        // Same TroopStringId ("imperial_legionary") appears in BOTH regular Roster and PrisonerRoster independently.
        var v3 = MakeV3Snapshot(
            troopCount: 29,
            prisonerRoster: new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PrisonerRosterEntry { TroopStringId = "imperial_legionary", Count = 6 },
                    new PrisonerRosterEntry { TroopStringId = "looter", Count = 12 },
                    new PrisonerRosterEntry { TroopStringId = "vlandian_knight", Count = 2 }
                },
                CapturedTotalCount = 20,
                DiagnosticCodes = Array.Empty<string>()
            });

        var val = SnapshotValidator.Validate(v3, FixedUtcNow);
        Require(val.IsValid, $"Valid V3 with multiple prisoner types failed: {string.Join("; ", val.Errors)}");
        Require(v3.TroopCount == 29 && v3.Roster!.CapturedTotalCount == 29 && v3.PrisonerRoster!.CapturedTotalCount == 20,
            "Regular and prisoner totals must stay independent.");
    }

    private static void TestDuplicatePrisonerStringIds()
    {
        var dup = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "looter", Count = 4 },
                new PrisonerRosterEntry { TroopStringId = "looter", Count = 3 }
            },
            CapturedTotalCount = 7,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(dup, FixedUtcNow).IsValid, "Duplicate prisoner TroopStringId must be rejected.");

        var distinctCase = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "looter", Count = 4 },
                new PrisonerRosterEntry { TroopStringId = "Looter", Count = 3 }
            },
            CapturedTotalCount = 7,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(SnapshotValidator.Validate(distinctCase, FixedUtcNow).IsValid, "Distinct-case ordinal prisoner TroopStringIds must be allowed.");
    }

    private static void TestInvalidPrisonerStringId()
    {
        var badIds = new[] { "", "   ", "bad id", new string('x', SnapshotConstants.MaxTroopStringIdLength + 1) };
        foreach (var bad in badIds)
        {
            var v3 = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[] { new PrisonerRosterEntry { TroopStringId = bad, Count = 2 } },
                CapturedTotalCount = 2,
                DiagnosticCodes = Array.Empty<string>()
            });
            Require(!SnapshotValidator.Validate(v3, FixedUtcNow).IsValid, $"Invalid prisoner StringId '{bad}' must fail validation.");
        }
    }

    private static void TestZeroAndNegativePrisonerCount()
    {
        var zero = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 0 } },
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(zero, FixedUtcNow).IsValid, "Zero-count prisoner entry must be rejected.");

        var neg = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = -3 } },
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(neg, FixedUtcNow).IsValid, "Negative prisoner count must be rejected.");
    }

    private static void TestInvalidPrisonerCaptureStatus()
    {
        var badEnum = MakeV3Snapshot();
        badEnum.PrisonerRoster!.CaptureStatus = (PrisonerRosterCaptureStatus)77;
        Require(!SnapshotValidator.Validate(badEnum, FixedUtcNow).IsValid, "Undefined PrisonerRosterCaptureStatus enum value must fail.");

        foreach (var badStatus in new[] { "\"complete\"", "\"Unknown\"", "0", "null" })
        {
            var json = $$$"""{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":{{{badStatus}}},"entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
            Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow).IsValid,
                $"Invalid JSON prisonerRoster.captureStatus {badStatus} must be rejected.");
        }
    }

    private static void TestPrisonerTotalMismatchAndIndependence()
    {
        var mismatch = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 5 } },
            CapturedTotalCount = 6,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(mismatch, FixedUtcNow).IsValid, "prisonerRoster.capturedTotalCount != sum(entries.count) must fail.");

        // Prisoners exceeding regular TroopCount (e.g. 50 prisoners while party has 29 troops) MUST be valid.
        var morePrisonersThanTroops = MakeV3Snapshot(
            troopCount: 29,
            prisonerRoster: new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 50 } },
                CapturedTotalCount = 50,
                DiagnosticCodes = Array.Empty<string>()
            });
        Require(SnapshotValidator.Validate(morePrisonersThanTroops, FixedUtcNow).IsValid,
            "Prisoner total exceeding regular TroopCount must be valid (the two totals are independent).");
    }

    private static void TestPartialPrisonerDiagnostics()
    {
        var missingDiag = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Partial,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 3 } },
            CapturedTotalCount = 3,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(missingDiag, FixedUtcNow).IsValid, "Partial prisonerRoster without diagnosticCodes must fail.");

        var validPartial = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Partial,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 3 } },
            CapturedTotalCount = 3,
            DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped, PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete }
        });
        Require(SnapshotValidator.Validate(validPartial, FixedUtcNow).IsValid, "Valid Partial prisonerRoster with diagnostics must pass.");
    }

    private static void TestUnavailablePrisonerConsistency()
    {
        var validUnavail = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
        });
        Require(SnapshotValidator.Validate(validUnavail, FixedUtcNow).IsValid, "Valid Unavailable prisonerRoster must pass.");

        var missingDiag = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(!SnapshotValidator.Validate(missingDiag, FixedUtcNow).IsValid, "Unavailable prisonerRoster without diagnostics must fail.");

        var nonEmptyEntries = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 2 } },
            CapturedTotalCount = 2,
            DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
        });
        Require(!SnapshotValidator.Validate(nonEmptyEntries, FixedUtcNow).IsValid, "Unavailable prisonerRoster with entries must fail.");

        var nonZeroTotal = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 5,
            DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
        });
        Require(!SnapshotValidator.Validate(nonZeroTotal, FixedUtcNow).IsValid, "Unavailable prisonerRoster with non-zero total must fail.");
    }

    private static void TestUnknownModdedPrisonerStringId()
    {
        var v3 = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[] { new PrisonerRosterEntry { TroopStringId = "mod_custom_faction.bandit_lord-v2", Count = 3 } },
            CapturedTotalCount = 3,
            DiagnosticCodes = Array.Empty<string>()
        });
        Require(SnapshotValidator.Validate(v3, FixedUtcNow).IsValid, "Unknown well-formed modded StringId must be valid in prisonerRoster.");
    }

    private static void TestPrisonerArithmeticOverflow()
    {
        var overflow = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PrisonerRosterEntry { TroopStringId = "p_a", Count = int.MaxValue },
                new PrisonerRosterEntry { TroopStringId = "p_b", Count = 1 }
            },
            CapturedTotalCount = 10,
            DiagnosticCodes = Array.Empty<string>()
        });

        var res = SnapshotValidator.Validate(overflow, FixedUtcNow);
        Require(!res.IsValid && res.Errors.Any(e => e.Contains("overflowed", StringComparison.OrdinalIgnoreCase)),
            "Prisoner count sum Int32 overflow must be explicitly detected.");
    }

    private static void TestPrisonerEntryLimit()
    {
        var entries = Enumerable.Range(0, SnapshotConstants.MaxPrisonerRosterEntries + 1)
            .Select(i => new PrisonerRosterEntry { TroopStringId = $"prisoner_{i:D3}", Count = 1 })
            .ToArray();

        var v3 = MakeV3Snapshot(prisonerRoster: new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = entries,
            CapturedTotalCount = entries.Length,
            DiagnosticCodes = Array.Empty<string>()
        });

        Require(!SnapshotValidator.Validate(v3, FixedUtcNow).IsValid, "Exceeding MaxPrisonerRosterEntries must fail.");
    }

    private static void TestV3SerializationRoundTrip()
    {
        var v3 = MakeV3Snapshot();
        var wireContracts = CampaignSnapshotSerializer.Serialize(v3);
        var wireWeb = JsonSerializer.Serialize(v3, CreateWebJsonOptions());

        var parsedContracts = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireContracts), FixedUtcNow);
        var parsedWeb = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireWeb), FixedUtcNow);

        Require(parsedContracts.IsValid && parsedContracts.Snapshot?.PrisonerRoster is not null,
            $"Contracts serialized V3 failed round-trip: {string.Join("; ", parsedContracts.Errors)}");
        Require(parsedWeb.IsValid && parsedWeb.Snapshot?.PrisonerRoster is not null,
            $"Web JsonConverter serialized V3 failed round-trip: {string.Join("; ", parsedWeb.Errors)}");

        var p1 = parsedContracts.Snapshot!.PrisonerRoster!;
        var p2 = parsedWeb.Snapshot!.PrisonerRoster!;
        Require(parsedContracts.Snapshot.SchemaVersion == 3 &&
                parsedContracts.Snapshot.TroopCount == 29 &&
                parsedContracts.Snapshot.Roster!.CapturedTotalCount == 29 &&
                parsedContracts.Snapshot.Roster.CapturedWoundedCount == 4 &&
                p1.CaptureStatus == PrisonerRosterCaptureStatus.Complete &&
                p1.Entries.Count == 2 &&
                p1.CapturedTotalCount == 11 &&
                p2.Entries.Count == 2 &&
                p2.CapturedTotalCount == 11,
            "Round-tripped V3 regular and prisoner rosters mismatch.");
    }

    private static void TestV3UnknownPropertiesAndPayloadSizes()
    {
        var unknownPrisonerField = """{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[],"extra":1}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownPrisonerField), FixedUtcNow).IsValid,
            "Unknown property inside prisonerRoster must be rejected.");

        var unknownPrisonerEntryField = """{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"looter","count":2,"woundedCount":0}],"capturedTotalCount":2,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownPrisonerEntryField), FixedUtcNow).IsValid,
            "Unknown property (e.g. woundedCount) inside prisonerRoster.entries must be rejected.");

        var missingPrisonerObj = """{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(missingPrisonerObj), FixedUtcNow).IsValid,
            "V3 JSON missing prisonerRoster must be rejected.");

        // Measure representative and worst-case V3 payload sizes
        var typ10 = BuildSizedV3(10, 10, 25, 0, 0);
        var typ50 = BuildSizedV3(50, 25, 28, 2, 24);
        var typ100 = BuildSizedV3(100, 100, 30, 2, 24);
        var maxV3 = BuildSizedV3(
            SnapshotConstants.MaxRosterEntries,
            SnapshotConstants.MaxPrisonerRosterEntries,
            SnapshotConstants.MaxTroopStringIdLength,
            SnapshotConstants.MaxRosterDiagnosticCodes,
            SnapshotConstants.MaxDiagnosticCodeLength);

        var bytes10 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typ10));
        var bytes50 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typ50));
        var bytes100 = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typ100));
        var maxV3Json = CampaignSnapshotSerializer.Serialize(maxV3);
        var bytesMaxV3 = Encoding.UTF8.GetByteCount(maxV3Json);

        Require(SnapshotValidator.Validate(maxV3, FixedUtcNow).IsValid, "Worst-case bounded V3 snapshot must pass SnapshotValidator.");
        Require(bytesMaxV3 < SnapshotConstants.MaxV3PayloadBytes,
            $"Worst-case V3 payload ({bytesMaxV3} B) must fit under MaxV3PayloadBytes ({SnapshotConstants.MaxV3PayloadBytes} B).");
        var parsedMaxV3 = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(maxV3Json), FixedUtcNow);
        Require(parsedMaxV3.IsValid, $"Worst-case V3 failed parser: {string.Join("; ", parsedMaxV3.Errors)}");

        // Enforce per-version limits: >64 KiB V2 returns PayloadTooLarge, >128 KiB V3 returns PayloadTooLarge
        var oversizedV2 = $$$"""{"schemaVersion":2,"sessionId":"s2","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV2PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
        var resV2TooBig = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(oversizedV2), FixedUtcNow);
        Require(resV2TooBig.PayloadTooLarge, "V2 payload exceeding 64 KiB must still return PayloadTooLarge even when V3 cap is 128 KiB.");

        var oversizedV3 = $$$"""{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T15:00:00Z","source":"demo","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV3PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        var resV3TooBig = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(oversizedV3), FixedUtcNow);
        Require(resV3TooBig.PayloadTooLarge, "V3 payload exceeding 128 KiB must return PayloadTooLarge.");

        Console.WriteLine($"SIZE  V3 Payloads: 10+10={bytes10} B | 50+25={bytes50} B | 100+100={bytes100} B | max-bound(256+256x128id+16+16x64diag)={bytesMaxV3} B (limit={SnapshotConstants.MaxV3PayloadBytes} B)");
    }

    private static CampaignSnapshot BuildSizedV3(int regularCount, int prisonerCount, int idLength, int diagCount, int diagLength)
    {
        var regularEntries = new List<PartyRosterEntry>(regularCount);
        for (var i = 0; i < regularCount; i++)
        {
            var prefix = $"troop_{i:D3}_";
            regularEntries.Add(new PartyRosterEntry
            {
                TroopStringId = prefix + new string('a', Math.Max(0, idLength - prefix.Length)),
                Count = 10,
                WoundedCount = 2
            });
        }

        var prisonerEntries = new List<PrisonerRosterEntry>(prisonerCount);
        for (var i = 0; i < prisonerCount; i++)
        {
            var prefix = $"pris_{i:D3}_";
            prisonerEntries.Add(new PrisonerRosterEntry
            {
                TroopStringId = prefix + new string('b', Math.Max(0, idLength - prefix.Length)),
                Count = 5
            });
        }

        var diags = new List<string>(diagCount);
        for (var i = 0; i < diagCount; i++)
        {
            var prefix = $"DIAG_{i:D2}_";
            diags.Add(prefix + new string('X', Math.Max(0, diagLength - prefix.Length)));
        }

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = new string('s', SnapshotConstants.MaxSessionIdLength),
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = new string('P', SnapshotConstants.MaxNameLength),
            ClanName = new string('C', SnapshotConstants.MaxNameLength),
            Culture = new string('K', SnapshotConstants.MaxCultureLength),
            Gold = int.MaxValue,
            TroopCount = regularCount * 10,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = regularEntries,
                CapturedTotalCount = regularCount * 10,
                CapturedWoundedCount = regularCount * 2,
                DiagnosticCodes = diags
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = prisonerEntries,
                CapturedTotalCount = prisonerCount * 5,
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
