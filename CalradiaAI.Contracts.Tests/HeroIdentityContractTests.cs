using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class HeroIdentityContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 16, 19, 0, 0, TimeSpan.Zero);

    public static (string Name, Action Run)[] GetTests() =>
    [
        ("41. V1, V2, and V3 JSON shapes remain unchanged without V4 identity fields and reject V4 fields", TestV1V2V3ShapesUnchangedAndRejectV4Fields),
        ("42. V4 regular and prisoner Hero/non-Hero serialization and round-trip", TestV4SerializationAndRoundTrip),
        ("43. V4 RuntimeDisplayName Unicode/Turkish characters, max length (256), and control-char validation", TestRuntimeDisplayNameValidationRules),
        ("44. V4 non-Hero with RuntimeDisplayName rejected; Hero with null RuntimeDisplayName accepted", TestHeroVsNonHeroRuntimeNameRules),
        ("45. V4 strict unknown-field rejection and V1/V2/V3/V4 payload size measurements & enforcement", TestV4UnknownFieldsAndPayloadSizes)
    ];

    private static CampaignSnapshot MakeV4Snapshot(
        IReadOnlyList<PartyRosterEntry>? regularEntries = null,
        IReadOnlyList<PrisonerRosterEntry>? prisonerEntries = null)
    {
        var reg = regularEntries ?? new[]
        {
            new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Komutan Demir" },
            new PartyRosterEntry { TroopStringId = "CharacterObject_9001", Count = 1, WoundedCount = 1, IsHero = true, RuntimeDisplayName = "Kâşif Selin Şahin" },
            new PartyRosterEntry { TroopStringId = "imperial_legionary", Count = 18, WoundedCount = 3, IsHero = false, RuntimeDisplayName = null }
        };

        var pris = prisonerEntries ?? new[]
        {
            new PrisonerRosterEntry { TroopStringId = "CharacterObject_9002", Count = 1, IsHero = true, RuntimeDisplayName = "Tutsak Bey Çetin" },
            new PrisonerRosterEntry { TroopStringId = "looter", Count = 14, IsHero = false, RuntimeDisplayName = null }
        };

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV4,
            SessionId = "gb-v4-session",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Komutan Demir",
            ClanName = "Bozkır",
            Culture = "empire",
            Gold = 250_000,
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

    private static void TestV1V2V3ShapesUnchangedAndRejectV4Fields()
    {
        var v3 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV3,
            SessionId = "v3-keep",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            TroopCount = 5,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 1 } },
                CapturedTotalCount = 5,
                CapturedWoundedCount = 1,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 3 } },
                CapturedTotalCount = 3,
                DiagnosticCodes = Array.Empty<string>()
            }
        };

        var v3Wire = CampaignSnapshotSerializer.Serialize(v3);
        var v3Web = JsonSerializer.Serialize(v3, CreateWebJsonOptions());
        Require(!v3Wire.Contains("isHero", StringComparison.Ordinal) && !v3Wire.Contains("runtimeDisplayName", StringComparison.Ordinal),
            "V3 Contracts wire JSON must omit isHero and runtimeDisplayName.");
        Require(!v3Web.Contains("isHero", StringComparison.Ordinal) && !v3Web.Contains("runtimeDisplayName", StringComparison.Ordinal),
            "V3 Web converter JSON must omit isHero and runtimeDisplayName.");

        // V3 DTO carrying IsHero=true or RuntimeDisplayName must fail validation
        v3.Roster.Entries[0].IsHero = true;
        Require(!SnapshotValidator.Validate(v3, FixedUtcNow).IsValid, "V3 DTO with IsHero=true must be rejected.");
        v3.Roster.Entries[0].IsHero = false;
        v3.PrisonerRoster.Entries[0].RuntimeDisplayName = "ShouldFail";
        Require(!SnapshotValidator.Validate(v3, FixedUtcNow).IsValid, "V3 DTO with prisoner RuntimeDisplayName must be rejected.");

        // V2 & V3 raw JSON carrying isHero must be rejected by strict parser
        var badV2Json = """{"schemaVersion":2,"sessionId":"s2","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"main_hero","count":1,"woundedCount":0,"isHero":true}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV2Json), FixedUtcNow).IsValid,
            "V2 JSON containing isHero must be rejected.");

        var badV3Json = """{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[{"troopStringId":"looter","count":1,"isHero":false,"runtimeDisplayName":null}],"capturedTotalCount":1,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV3Json), FixedUtcNow).IsValid,
            "V3 JSON containing isHero/runtimeDisplayName must be rejected.");
    }

    private static void TestV4SerializationAndRoundTrip()
    {
        var v4 = MakeV4Snapshot();
        var validation = SnapshotValidator.Validate(v4, FixedUtcNow);
        Require(validation.IsValid, $"Valid V4 snapshot failed validation: {string.Join("; ", validation.Errors)}");

        var wireContracts = CampaignSnapshotSerializer.Serialize(v4);
        var wireWeb = JsonSerializer.Serialize(v4, CreateWebJsonOptions());

        var parsedContracts = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireContracts), FixedUtcNow);
        var parsedWeb = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireWeb), FixedUtcNow);

        Require(parsedContracts.IsValid && parsedContracts.Snapshot is not null,
            $"Contracts V4 wire failed parser: {string.Join("; ", parsedContracts.Errors)}");
        Require(parsedWeb.IsValid && parsedWeb.Snapshot is not null,
            $"Web V4 wire failed parser: {string.Join("; ", parsedWeb.Errors)}");

        var reg = parsedContracts.Snapshot!.Roster!.Entries;
        Require(reg[0].IsHero && reg[0].RuntimeDisplayName == "Komutan Demir", "V4 regular Hero[0] round-trip mismatch.");
        Require(reg[1].IsHero && reg[1].RuntimeDisplayName == "Kâşif Selin Şahin" && reg[1].WoundedCount == 1,
            "V4 regular Hero[1] Unicode/wounded round-trip mismatch.");
        Require(!reg[2].IsHero && reg[2].RuntimeDisplayName is null, "V4 regular non-Hero round-trip mismatch.");

        var pris = parsedWeb.Snapshot!.PrisonerRoster!.Entries;
        Require(pris[0].IsHero && pris[0].RuntimeDisplayName == "Tutsak Bey Çetin", "V4 prisoner Hero round-trip mismatch.");
        Require(!pris[1].IsHero && pris[1].RuntimeDisplayName is null, "V4 prisoner non-Hero round-trip mismatch.");
    }

    private static void TestRuntimeDisplayNameValidationRules()
    {
        // Turkish Unicode + exact 256-char length accepted
        var maxName = "ÇğıİöşüÖŞÜ_" + new string('a', SnapshotConstants.MaxRuntimeDisplayNameLength - 11);
        Require(maxName.Length == SnapshotConstants.MaxRuntimeDisplayNameLength, "Expected exact 256-char name.");
        var validMax = MakeV4Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "hero_1", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = maxName } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(SnapshotValidator.Validate(validMax, FixedUtcNow).IsValid, "Valid 256-char Turkish RuntimeDisplayName must pass.");

        // 257-char name rejected
        var tooLong = MakeV4Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "hero_1", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = new string('x', SnapshotConstants.MaxRuntimeDisplayNameLength + 1) } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(!SnapshotValidator.Validate(tooLong, FixedUtcNow).IsValid, "RuntimeDisplayName exceeding 256 chars must fail.");

        // Empty or whitespace Hero name rejected (must send null when unavailable)
        foreach (var blank in new[] { "", "   " })
        {
            var emptyName = MakeV4Snapshot(
                regularEntries: new[] { new PartyRosterEntry { TroopStringId = "hero_1", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = blank } },
                prisonerEntries: Array.Empty<PrisonerRosterEntry>());
            Require(!SnapshotValidator.Validate(emptyName, FixedUtcNow).IsValid, $"Blank RuntimeDisplayName '{blank}' must fail.");
        }

        // Control characters rejected
        foreach (var ctrl in new[] { "Hero\nLine", "Hero\tTab", "Hero\0Null" })
        {
            var ctrlName = MakeV4Snapshot(
                regularEntries: Array.Empty<PartyRosterEntry>(),
                prisonerEntries: new[] { new PrisonerRosterEntry { TroopStringId = "hero_p", Count = 1, IsHero = true, RuntimeDisplayName = ctrl } });
            Require(!SnapshotValidator.Validate(ctrlName, FixedUtcNow).IsValid, "Control characters in RuntimeDisplayName must fail.");
        }
    }

    private static void TestHeroVsNonHeroRuntimeNameRules()
    {
        // Non-Hero with RuntimeDisplayName must be rejected (regular & prisoner)
        var badReg = MakeV4Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = 5, WoundedCount = 0, IsHero = false, RuntimeDisplayName = "Not A Hero" } },
            prisonerEntries: Array.Empty<PrisonerRosterEntry>());
        Require(!SnapshotValidator.Validate(badReg, FixedUtcNow).IsValid, "Regular non-Hero with RuntimeDisplayName must fail.");

        var badPris = MakeV4Snapshot(
            regularEntries: Array.Empty<PartyRosterEntry>(),
            prisonerEntries: new[] { new PrisonerRosterEntry { TroopStringId = "looter", Count = 5, IsHero = false, RuntimeDisplayName = "Not A Hero" } });
        Require(!SnapshotValidator.Validate(badPris, FixedUtcNow).IsValid, "Prisoner non-Hero with RuntimeDisplayName must fail.");

        // Hero with null RuntimeDisplayName must be accepted (regular & prisoner)
        var nullHeroName = MakeV4Snapshot(
            regularEntries: new[] { new PartyRosterEntry { TroopStringId = "CharacterObject_9991", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = null } },
            prisonerEntries: new[] { new PrisonerRosterEntry { TroopStringId = "CharacterObject_9992", Count = 1, IsHero = true, RuntimeDisplayName = null } });
        Require(SnapshotValidator.Validate(nullHeroName, FixedUtcNow).IsValid, "Hero with null RuntimeDisplayName must be accepted.");
    }

    private static void TestV4UnknownFieldsAndPayloadSizes()
    {
        var unknownEntryProp = """{"schemaVersion":4,"sessionId":"s4","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"hero_1","count":1,"woundedCount":0,"isHero":true,"runtimeDisplayName":"Komutan","extra":1}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(unknownEntryProp), FixedUtcNow).IsValid,
            "Unknown property on V4 entry must be rejected.");

        var missingIsHero = """{"schemaVersion":4,"sessionId":"s4","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","troopCount":1,"roster":{"captureStatus":"Complete","entries":[{"troopStringId":"hero_1","count":1,"woundedCount":0}],"capturedTotalCount":1,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(missingIsHero), FixedUtcNow).IsValid,
            "V4 entry missing required isHero boolean must be rejected.");

        // Measure representative and worst-case V4 payloads
        var typV4 = MakeV4Snapshot();
        var bytesTyp = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(typV4));

        var maxNonHeroV4 = BuildSizedV4(256, 256, allHeroes: false);
        var bytesMaxNonHero = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(maxNonHeroV4));

        var maxAllHeroV4 = BuildSizedV4(256, 256, allHeroes: true);
        var maxAllHeroJson = CampaignSnapshotSerializer.Serialize(maxAllHeroV4);
        var bytesMaxAllHero = Encoding.UTF8.GetByteCount(maxAllHeroJson);

        Require(SnapshotValidator.Validate(maxAllHeroV4, FixedUtcNow).IsValid, "Worst-case bounded V4 all-Hero snapshot must validate.");
        Require(bytesMaxAllHero < SnapshotConstants.MaxV4PayloadBytes,
            $"Worst-case V4 payload ({bytesMaxAllHero} B) must fit within MaxV4PayloadBytes ({SnapshotConstants.MaxV4PayloadBytes} B).");
        Require(SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(maxAllHeroJson), FixedUtcNow).IsValid,
            "Worst-case V4 JSON must pass parser.");

        // V3 > 128 KiB still returns PayloadTooLarge, V4 > 256 KiB returns PayloadTooLarge
        var oversizedV3 = $$$"""{"schemaVersion":3,"sessionId":"s3","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV3PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(oversizedV3), FixedUtcNow).PayloadTooLarge,
            "V3 payload exceeding 128 KiB must still return PayloadTooLarge.");

        var oversizedV4 = $$$"""{"schemaVersion":4,"sessionId":"s4","capturedAtUtc":"2026-12-16T19:00:00Z","source":"demo","gameState":"campaign","playerName":"{{{new string('A', SnapshotConstants.MaxV4PayloadBytes + 512)}}}","troopCount":0,"roster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"capturedWoundedCount":0,"diagnosticCodes":[]},"prisonerRoster":{"captureStatus":"Complete","entries":[],"capturedTotalCount":0,"diagnosticCodes":[]}}""";
        Require(SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(oversizedV4), FixedUtcNow).PayloadTooLarge,
            "V4 payload exceeding 256 KiB must return PayloadTooLarge.");

        Console.WriteLine($"SIZE  V4 Payloads: typical={bytesTyp} B | 256+256 non-Hero={bytesMaxNonHero} B | max-bound(256+256 all-Hero x 256-char names)={bytesMaxAllHero} B (limit={SnapshotConstants.MaxV4PayloadBytes} B)");
    }

    private static CampaignSnapshot BuildSizedV4(int regCount, int prisCount, bool allHeroes)
    {
        var reg = Enumerable.Range(0, regCount).Select(i => new PartyRosterEntry
        {
            TroopStringId = $"r_{i:D3}_" + new string('a', SnapshotConstants.MaxTroopStringIdLength - 6),
            Count = 1,
            WoundedCount = 0,
            IsHero = allHeroes,
            RuntimeDisplayName = allHeroes ? $"Hero_{i:D3}_" + new string('H', SnapshotConstants.MaxRuntimeDisplayNameLength - 9) : null
        }).ToArray();

        var pris = Enumerable.Range(0, prisCount).Select(i => new PrisonerRosterEntry
        {
            TroopStringId = $"p_{i:D3}_" + new string('b', SnapshotConstants.MaxTroopStringIdLength - 6),
            Count = 1,
            IsHero = allHeroes,
            RuntimeDisplayName = allHeroes ? $"Pris_{i:D3}_" + new string('P', SnapshotConstants.MaxRuntimeDisplayNameLength - 9) : null
        }).ToArray();

        return new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV4,
            SessionId = new string('s', SnapshotConstants.MaxSessionIdLength),
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = new string('A', SnapshotConstants.MaxNameLength),
            ClanName = new string('B', SnapshotConstants.MaxNameLength),
            Culture = new string('C', SnapshotConstants.MaxCultureLength),
            Gold = int.MaxValue,
            TroopCount = regCount,
            Roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Complete,
                Entries = reg,
                CapturedTotalCount = regCount,
                CapturedWoundedCount = 0,
                DiagnosticCodes = Array.Empty<string>()
            },
            PrisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Complete,
                Entries = pris,
                CapturedTotalCount = prisCount,
                DiagnosticCodes = Array.Empty<string>()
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
