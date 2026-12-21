using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class HeroCultureV5ContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 16, 20, 0, 0, TimeSpan.Zero);

    public static (string Name, Action Run)[] GetTests() =>
    [
        ("46. V1, V2, V3, and V4 JSON shapes remain unchanged without runtimeCultureId and reject runtimeCultureId", TestOlderVersionsUnchangedAndRejectRuntimeCulture),
        ("47. V5 regular and prisoner Hero/non-Hero runtimeCultureId serialization and round-trip", TestV5SerializationAndRoundTrip),
        ("48. V5 runtimeCultureId validation rules (Hero vs non-Hero, null, length, identifier charset)", TestV5RuntimeCultureValidationRules),
        ("49. V5 strict duplicate-key, unknown-property, and unsupported schemaVersion validation", TestV5StrictParserValidation),
        ("50. V1-V5 per-version payload size enforcement and realistic V5 payload measurements", TestV5PayloadLimitsAndMeasurements)
    ];

    private static CampaignSnapshot MakeV5Snapshot(
        IReadOnlyList<PartyRosterEntry>? regularEntries = null,
        IReadOnlyList<PrisonerRosterEntry>? prisonerEntries = null)
    {
        var reg = regularEntries ?? new[]
        {
            new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
            new PartyRosterEntry { TroopStringId = "CharacterObject_2931", Count = 1, WoundedCount = 1, IsHero = true, RuntimeDisplayName = "Bilgeç Arshul", RuntimeCultureId = "khuzait" },
            new PartyRosterEntry { TroopStringId = "CharacterObject_3766", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Baharat Tüccarı Janab", RuntimeCultureId = "aserai" },
            new PartyRosterEntry { TroopStringId = "CharacterObject_9100", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Bilinmeyen Kahraman", RuntimeCultureId = null },
            new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 3, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null }
        };

        var pris = prisonerEntries ?? new[]
        {
            new PrisonerRosterEntry { TroopStringId = "lord_pris_1", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Lord", RuntimeCultureId = "vlandia" },
            new PrisonerRosterEntry { TroopStringId = "CharacterObject_9200", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Yabancı", RuntimeCultureId = null },
            new PrisonerRosterEntry { TroopStringId = "looter", Count = 12, IsHero = false, RuntimeDisplayName = null, RuntimeCultureId = null }
        };

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV5,
            SessionId = "gb-v5-session",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            ClanName = "of Rivia",
            Culture = null,
            Gold = 1_500_000_000,
            TroopCount = reg.Sum(e => e.Count),
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = reg,
                CapturedTotalCount = reg.Sum(e => e.Count),
                CapturedWoundedCount = reg.Sum(e => e.WoundedCount),
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = pris,
                CapturedTotalCount = pris.Sum(e => e.Count),
                DiagnosticCodes = Array.Empty<string>()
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

    private static void TestOlderVersionsUnchangedAndRejectRuntimeCulture()
    {
        Require(SnapshotConstants.LatestSchemaVersion == 8, "LatestSchemaVersion must be 8.");
        Require(SnapshotConstants.SupportedSchemaVersions.SequenceEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
            "SupportedSchemaVersions must be [1, 2, 3, 4, 5, 6, 7, 8].");

        var v4 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV4,
            SessionId = "v4-compat",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 2,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[]
                {
                    new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt" },
                    new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 1, WoundedCount = 0, IsHero = false, RuntimeDisplayName = null }
                },
                CapturedTotalCount = 2,
                CapturedWoundedCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 2, IsHero = false, RuntimeDisplayName = null } },
                CapturedTotalCount = 2,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        var v4Wire = CampaignSnapshotSerializer.Serialize(v4);
        var v4Web = JsonSerializer.Serialize(v4, CreateWebJsonOptions());
        Require(!v4Wire.Contains("runtimeCultureId", StringComparison.Ordinal),
            "V4 Contracts wire JSON must omit runtimeCultureId.");
        Require(!v4Web.Contains("runtimeCultureId", StringComparison.Ordinal),
            "V4 Web converter JSON must omit runtimeCultureId.");

        // V4 DTO carrying RuntimeCultureId must fail validation
        v4.Roster.Entries[0].RuntimeCultureId = "vlandia";
        Require(!SnapshotValidator.Validate(v4, FixedUtcNow).IsValid,
            "V4 DTO with regular RuntimeCultureId must be rejected.");
        v4.Roster.Entries[0].RuntimeCultureId = null;

        v4.PrisonerRoster.Entries[0].IsHero = true;
        v4.PrisonerRoster.Entries[0].RuntimeCultureId = "aserai";
        Require(!SnapshotValidator.Validate(v4, FixedUtcNow).IsValid,
            "V4 DTO with prisoner RuntimeCultureId must be rejected.");

        // V4 JSON carrying runtimeCultureId must be rejected by strict parser
        var badV4RegJson = $$$"""{"schemaVersion":4,"sessionId":"v4-bad","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Geralt","runtimeCultureId":"vlandia"}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV4RegJson), FixedUtcNow).IsValid,
            "V4 JSON with runtimeCultureId in regular entry must be rejected.");

        var badV4PrisJson = $$$"""{"schemaVersion":4,"sessionId":"v4-bad","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"lord_1","count":1,"isHero":true,"runtimeDisplayName":"Lord","runtimeCultureId":"vlandia"}],"capturedTotalCount":1,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV4PrisJson), FixedUtcNow).IsValid,
            "V4 JSON with runtimeCultureId in prisoner entry must be rejected.");

        // V3 JSON carrying runtimeCultureId must also be rejected
        var badV3Json = $$$"""{"schemaVersion":3,"sessionId":"v3-bad","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"runtimeCultureId":"vlandia"}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV3Json), FixedUtcNow).IsValid,
            "V3 JSON with runtimeCultureId must be rejected.");
    }

    private static void TestV5SerializationAndRoundTrip()
    {
        var v5 = MakeV5Snapshot();
        var validation = SnapshotValidator.Validate(v5, FixedUtcNow);
        Require(validation.IsValid, "Valid V5 snapshot failed validation: " + string.Join("; ", validation.Errors));

        var wireJson = CampaignSnapshotSerializer.Serialize(v5);
        var webJson = JsonSerializer.Serialize(v5, CreateWebJsonOptions());

        foreach (var json in new[] { wireJson, webJson })
        {
            var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
            Require(parsed.IsValid && parsed.Snapshot is not null,
                "V5 serialized JSON failed Web parser: " + string.Join("; ", parsed.Errors));

            var snap = parsed.Snapshot!;
            Require(snap.SchemaVersion == 5, "Round-tripped V5 schemaVersion mismatch.");
            Require(snap.Roster!.Entries.Count == 5, "Round-tripped V5 regular count mismatch.");
            Require(snap.Roster.Entries[0].IsHero &&
                    snap.Roster.Entries[0].RuntimeDisplayName == "Geralt" &&
                    snap.Roster.Entries[0].RuntimeCultureId == "vlandia",
                "main_hero V5 runtimeCultureId did not round-trip.");
            Require(snap.Roster.Entries[1].RuntimeDisplayName == "Bilgeç Arshul" &&
                    snap.Roster.Entries[1].RuntimeCultureId == "khuzait",
                "Bilgeç Arshul V5 runtimeCultureId did not round-trip.");
            Require(snap.Roster.Entries[2].RuntimeDisplayName == "Baharat Tüccarı Janab" &&
                    snap.Roster.Entries[2].RuntimeCultureId == "aserai",
                "Baharat Tüccarı Janab V5 runtimeCultureId did not round-trip.");
            Require(snap.Roster.Entries[3].IsHero &&
                    snap.Roster.Entries[3].RuntimeCultureId == null,
                "Hero with null runtimeCultureId did not preserve null.");
            Require(!snap.Roster.Entries[4].IsHero &&
                    snap.Roster.Entries[4].RuntimeDisplayName == null &&
                    snap.Roster.Entries[4].RuntimeCultureId == null,
                "Non-Hero regular entry did not preserve null runtimeCultureId.");

            Require(snap.PrisonerRoster!.Entries.Count == 3, "Round-tripped V5 prisoner count mismatch.");
            Require(snap.PrisonerRoster.Entries[0].IsHero &&
                    snap.PrisonerRoster.Entries[0].RuntimeCultureId == "vlandia",
                "Prisoner Hero runtimeCultureId did not round-trip.");
            Require(snap.PrisonerRoster.Entries[1].IsHero &&
                    snap.PrisonerRoster.Entries[1].RuntimeCultureId == null,
                "Prisoner Hero null runtimeCultureId did not round-trip.");
            Require(!snap.PrisonerRoster.Entries[2].IsHero &&
                    snap.PrisonerRoster.Entries[2].RuntimeCultureId == null,
                "Non-Hero prisoner entry did not preserve null runtimeCultureId.");
        }

        // V5 JSON where runtimeCultureId is omitted on an entry is also valid (treated as null)
        var omittedCultureJson = $$$"""{"schemaVersion":5,"sessionId":"v5-omit","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Geralt"}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"lord_1","count":1,"isHero":true,"runtimeDisplayName":"Lord"}],"capturedTotalCount":1,"diagnosticCodes":[]}}""";
        var omittedParsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(omittedCultureJson), FixedUtcNow);
        Require(omittedParsed.IsValid &&
                omittedParsed.Snapshot!.Roster!.Entries[0].RuntimeCultureId == null &&
                omittedParsed.Snapshot.PrisonerRoster!.Entries[0].RuntimeCultureId == null,
            "V5 JSON omitting optional runtimeCultureId must parse cleanly as null.");
    }

    private static void TestV5RuntimeCultureValidationRules()
    {
        // 1. Non-Hero with runtimeCultureId must be rejected (regular and prisoner)
        var nonHeroReg = MakeV5Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 5, WoundedCount = 0, IsHero = false, RuntimeCultureId = "empire" } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(!SnapshotValidator.Validate(nonHeroReg, FixedUtcNow).IsValid,
            "V5 non-Hero regular entry with RuntimeCultureId must be rejected.");

        var nonHeroPris = MakeV5Snapshot(
            regularEntries: Array.Empty<PartyRosterEntry>(),
            prisonerEntries: new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 3, IsHero = false, RuntimeCultureId = "looters" } });
        Require(!SnapshotValidator.Validate(nonHeroPris, FixedUtcNow).IsValid,
            "V5 non-Hero prisoner entry with RuntimeCultureId must be rejected.");

        // 2. Exact max length (128) valid ASCII culture ID accepted
        var maxCulture = new string('a', SnapshotConstants.MaxRuntimeCultureIdLength);
        var maxOk = MakeV5Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = maxCulture } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(SnapshotValidator.Validate(maxOk, FixedUtcNow).IsValid,
            "V5 Hero with 128-char ASCII runtimeCultureId must be accepted.");

        // 3. Modded culture ID with dots, dashes, underscores accepted
        var moddedOk = MakeV5Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "mod.custom-culture_01" } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(SnapshotValidator.Validate(moddedOk, FixedUtcNow).IsValid,
            "V5 Hero with modded identifier runtimeCultureId must be accepted.");

        // 4. Invalid culture IDs rejected (empty, whitespace, too long, spaces, non-ASCII, control chars)
        var invalidCultures = new[]
        {
            "",
            "   ",
            new string('a', SnapshotConstants.MaxRuntimeCultureIdLength + 1),
            "vlandia empire",
            "vlandiya_ş",
            "vlandia\n",
            "vlandia/sub"
        };

        foreach (var bad in invalidCultures)
        {
            var badReg = MakeV5Snapshot(
                regularEntries: new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = bad } },
                prisonerEntries: Array.Empty<PrisonerRosterEntry>());
            Require(!SnapshotValidator.Validate(badReg, FixedUtcNow).IsValid,
                $"V5 regular Hero with invalid runtimeCultureId '{bad}' must be rejected.");

            var badPris = MakeV5Snapshot(
                regularEntries: Array.Empty<PartyRosterEntry>(),
                prisonerEntries: new[] { new PrisonerRosterEntry { TroopStringId = "lord_1", Count = 1, IsHero = true, RuntimeDisplayName = "Lord", RuntimeCultureId = bad } });
            Require(!SnapshotValidator.Validate(badPris, FixedUtcNow).IsValid,
                $"V5 prisoner Hero with invalid runtimeCultureId '{bad}' must be rejected.");
        }
    }

    private static void TestV5StrictParserValidation()
    {
        // Unsupported schemaVersion 6
        var v6Json = $$$"""{"schemaVersion":6,"sessionId":"v6","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v6Json), FixedUtcNow).IsValid,
            "Unsupported schemaVersion 6 must be rejected.");

        // Duplicate runtimeCultureId key in regular entry
        var dupReg = $$$"""{"schemaVersion":5,"sessionId":"v5-dup","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Geralt","runtimeCultureId":"vlandia","runtimeCultureId":"empire"}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(dupReg), FixedUtcNow).IsValid,
            "Duplicate runtimeCultureId key in regular entry must be rejected.");

        // Duplicate runtimeCultureId key in prisoner entry
        var dupPris = $$$"""{"schemaVersion":5,"sessionId":"v5-dup-p","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"lord_1","count":1,"isHero":true,"runtimeDisplayName":"Lord","runtimeCultureId":"vlandia","runtimeCultureId":"battania"}],"capturedTotalCount":1,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(dupPris), FixedUtcNow).IsValid,
            "Duplicate runtimeCultureId key in prisoner entry must be rejected.");

        // Unknown property in V5 regular and prisoner entry
        var unkReg = $$$"""{"schemaVersion":5,"sessionId":"v5-unk","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Geralt","runtimeCultureId":"vlandia","clanCultureId":"battania"}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unkReg), FixedUtcNow).IsValid,
            "Unknown property in V5 regular entry must be rejected.");

        var unkPris = $$$"""{"schemaVersion":5,"sessionId":"v5-unk-p","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"lord_1","count":1,"isHero":true,"runtimeDisplayName":"Lord","runtimeCultureId":"vlandia","extraFlag":true}],"capturedTotalCount":1,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unkPris), FixedUtcNow).IsValid,
            "Unknown property in V5 prisoner entry must be rejected.");

        // Non-string runtimeCultureId (number/bool) rejected
        var badType = $$$"""{"schemaVersion":5,"sessionId":"v5-type","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Geralt","runtimeCultureId":123}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badType), FixedUtcNow).IsValid,
            "Non-string runtimeCultureId must be rejected.");
    }

    private static void TestV5PayloadLimitsAndMeasurements()
    {
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(1) == 16 * 1024, "V1 limit must remain 16 KiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(2) == 64 * 1024, "V2 limit must remain 64 KiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(3) == 128 * 1024, "V3 limit must remain 128 KiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(4) == 256 * 1024, "V4 limit must remain 256 KiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(5) == 384 * 1024, "V5 limit must be 384 KiB.");

        // V4 payload > 256 KiB must still be rejected as PayloadTooLarge even though V5 ceiling is 384 KiB
        var overV4 = $$$"""{"schemaVersion":4,"sessionId":"v4-over","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV4PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        var overV4Res = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(overV4), FixedUtcNow);
        Require(overV4Res.PayloadTooLarge && !overV4Res.IsValid,
            "V4 payload exceeding 256 KiB must still return PayloadTooLarge.");

        // V5 payload > 384 KiB must return PayloadTooLarge
        var overV5 = $$$"""{"schemaVersion":5,"sessionId":"v5-over","capturedAtUtc":"{{{FixedUtcNow:O}}}","source":"gameBridge","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV5PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        var overV5Res = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(overV5), FixedUtcNow);
        Require(overV5Res.PayloadTooLarge && !overV5Res.IsValid,
            "V5 payload exceeding 384 KiB must return PayloadTooLarge.");

        // Realistic large V5 snapshot (100 regular + 100 prisoner entries, including heroes with runtime cultures)
        var reg100 = Enumerable.Range(0, 100).Select(i => new PartyRosterEntry
        {
            TroopStringId = i < 20 ? $"CharacterObject_{2000 + i}" : $"imperial_troop_type_{i:D3}",
            Count = i < 20 ? 1 : 5,
            WoundedCount = i % 3 == 0 ? 1 : 0,
            IsHero = i < 20,
            RuntimeDisplayName = i < 20 ? $"Baharat Tüccarı Kahraman {i}" : null,
            RuntimeCultureId = i < 20 ? "vlandia" : null
        }).ToArray();

        var pris100 = Enumerable.Range(0, 100).Select(i => new PrisonerRosterEntry
        {
            TroopStringId = i < 15 ? $"CharacterObject_{5000 + i}" : $"bandit_prisoner_type_{i:D3}",
            Count = i < 15 ? 1 : 3,
            IsHero = i < 15,
            RuntimeDisplayName = i < 15 ? $"Tutsak Lord {i}" : null,
            RuntimeCultureId = i < 15 ? "aserai" : null
        }).ToArray();

        var largeV5 = MakeV5Snapshot(reg100, pris100);
        var largeJson = CampaignSnapshotSerializer.Serialize(largeV5);
        var largeBytes = Encoding.UTF8.GetByteCount(largeJson);
        Require(largeBytes < SnapshotConstants.MaxV5PayloadBytes,
            $"Large 100+100 V5 snapshot ({largeBytes} bytes) exceeded 384 KiB limit.");
        Require(SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(largeJson), FixedUtcNow).IsValid,
            "Large 100+100 V5 snapshot failed strict parser/validator.");
        Console.WriteLine($"  [Info] V5 100 regular + 100 prisoner payload size = {largeBytes} bytes (limit: {SnapshotConstants.MaxV5PayloadBytes} bytes)");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
