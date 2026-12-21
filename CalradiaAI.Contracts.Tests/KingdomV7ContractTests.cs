using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class KingdomV7ContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("V7.1. Valid V7 kingdom telemetry snapshot round-trips via Contracts serializer and Web parser", TestV7ValidRoundTrip);
        yield return ("V7.2. V7 strictly preserves null (unavailable armies/diplomacy) vs verified numeric zero", TestV7NullVsZeroPreservation);
        yield return ("V7.3. V6 compatibility preserved and V6 rejects V7 kingdom fields", TestV6BackwardCompatibilityAndRejection);
        yield return ("V7.4. V7 payload limit (768 KiB) and Unavailable kingdoms validation", TestV7LimitsAndUnavailableValidation);
    }

    private static void TestV7ValidRoundTrip()
    {
        Require(SnapshotConstants.LatestSchemaVersion == 7, "LatestSchemaVersion must be 7.");
        Require(SnapshotConstants.MaxV7PayloadBytes == 768 * 1024, "MaxV7PayloadBytes must be 768 KiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(SnapshotConstants.SchemaVersionV7) == SnapshotConstants.MaxV7PayloadBytes,
            "V7 payload cap mismatch.");

        var snapshot = CreateValidV7Snapshot();
        var validation = SnapshotValidator.Validate(snapshot, FixedUtcNow);
        Require(validation.IsValid, "Valid V7 snapshot failed validation: " + string.Join("; ", validation.Errors));

        var json = CampaignSnapshotSerializer.Serialize(snapshot);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot is not null, "Web parser rejected valid V7 JSON: " + string.Join("; ", parsed.Errors));

        var round = parsed.Snapshot!;
        Require(round.SchemaVersion == 7, "SchemaVersion mismatch.");
        Require(round.WorldContext?.PlayerKingdomId == "vlandia", "PlayerKingdomId mismatch.");
        Require(round.WorldContext?.PlayerKingdomName == "Vlandiya", "PlayerKingdomName mismatch.");
        Require(round.WorldContext?.IsPlayerMercenary == false, "IsPlayerMercenary mismatch.");
        Require(round.WorldContext?.Kingdoms?.Count == 2, "Kingdom count mismatch.");

        var west = round.WorldContext!.Kingdoms!.First(k => k.KingdomId == "empire_w");
        Require(west.Name == "Batı İmparatorluğu", "Turkish Unicode kingdom name corrupted.");
        Require(west.ActiveArmyCount == 2, "ActiveArmyCount mismatch.");
        Require(west.Armies.Count == 1 && west.Armies[0].LeaderName == "Garios", "Army detail mismatch.");
        Require(west.TownCount == 5 && west.CastleCount == 7, "Territorial counts mismatch.");
        Require(west.AtWarWithKingdomIds.Contains("battania"), "Wars mismatch.");
        Require(west.AlliedKingdomIds.Contains("empire_s"), "Alliances mismatch.");
        Require(west.PlayerStance?.DailyTributePaidByPlayer == -400, "Negative tribute (receiving) mismatch.");

        // Verify ASP.NET Core JsonConverter round-trip as well.
        var webOpts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.Never };
        webOpts.Converters.Add(new CampaignSnapshotJsonConverter());
        var webJson = JsonSerializer.Serialize(round, webOpts);
        var parsed2 = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(webJson), FixedUtcNow);
        Require(parsed2.IsValid, "Web converter output failed re-parsing: " + string.Join("; ", parsed2.Errors));
    }

    private static void TestV7NullVsZeroPreservation()
    {
        var snapshot = CreateValidV7Snapshot();
        var updatedKingdoms = new[]
        {
            new KingdomStatusSnapshot
            {
                KingdomId = "empire_w",
                Name = "Batı İmparatorluğu",
                CurrentTotalStrength = null,
                ActiveArmyCount = null, // Unavailable army registry -> MUST stay null
                ActiveArmyTotalTroopCount = null,
                Armies = Array.Empty<KingdomArmySnapshot>(),
                TownCount = 0, // Verified genuine zero towns!
                CastleCount = 0,
                MissingFields = new[] { "armies", "currentTotalStrength" }
            },
            new KingdomStatusSnapshot
            {
                KingdomId = "vlandia",
                Name = "Vlandiya",
                IsPlayerKingdom = true,
                CurrentTotalStrength = 4800f,
                ActiveArmyCount = 0, // Verified genuine zero active armies!
                ActiveArmyTotalTroopCount = 0,
                ActiveArmyTotalHealthyCount = 0,
                ActiveArmyTotalStrength = 0f,
                Armies = Array.Empty<KingdomArmySnapshot>(),
                TownCount = 6,
                CastleCount = 8
            }
        };
        snapshot.WorldContext!.Kingdoms = updatedKingdoms;
        snapshot.WorldContext.KingdomCaptureStatus = WorldContextCaptureStatus.Partial;

        var json = CampaignSnapshotSerializer.Serialize(snapshot);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot is not null, "Partial V7 failed: " + string.Join("; ", parsed.Errors));

        var west = parsed.Snapshot!.WorldContext!.Kingdoms!.First(k => k.KingdomId == "empire_w");
        var vlandia = parsed.Snapshot.WorldContext.Kingdoms!.First(k => k.KingdomId == "vlandia");

        Require(west.ActiveArmyCount is null, "Unavailable army count must remain null.");
        Require(west.TownCount == 0 && west.CastleCount == 0, "Verified zero towns/castles must remain 0.");
        Require(vlandia.ActiveArmyCount == 0 && vlandia.ActiveArmyTotalTroopCount == 0, "Verified zero active armies must remain 0.");
    }

    private static void TestV6BackwardCompatibilityAndRejection()
    {
        var v6 = CreateValidV7Snapshot();
        v6.SchemaVersion = SnapshotConstants.SchemaVersionV6;
        v6.WorldContext!.PlayerKingdomId = null;
        v6.WorldContext.PlayerKingdomName = null;
        v6.WorldContext.IsPlayerMercenary = null;
        v6.WorldContext.IsPlayerKingdomRuler = null;
        v6.WorldContext.PlayerClanStrength = null;
        v6.WorldContext.KingdomCaptureStatus = null;
        v6.WorldContext.Kingdoms = null;

        var v6Json = CampaignSnapshotSerializer.Serialize(v6);
        Require(!v6Json.Contains("\"kingdoms\"", StringComparison.Ordinal), "V6 JSON must omit kingdoms property.");
        var parsedV6 = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v6Json), FixedUtcNow);
        Require(parsedV6.IsValid, "Valid V6 snapshot must remain accepted.");

        // Injecting a V7 field into a V6 snapshot must be rejected by both validator and strict JSON parser.
        v6.WorldContext.PlayerKingdomId = "vlandia";
        var badVal = SnapshotValidator.Validate(v6, FixedUtcNow);
        Require(!badVal.IsValid, "Validator must reject V7 kingdom fields on V6 snapshot.");

        var badV6Json = v6Json.Replace("\"diagnosticCodes\":[]", "\"diagnosticCodes\":[],\"kingdoms\":[]");
        var badParsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badV6Json), FixedUtcNow);
        Require(!badParsed.IsValid, "Parser must reject V7 kingdoms property on V6 snapshot.");
    }

    private static void TestV7LimitsAndUnavailableValidation()
    {
        var snapshot = CreateValidV7Snapshot();
        snapshot.WorldContext!.KingdomCaptureStatus = WorldContextCaptureStatus.Unavailable;
        // Non-empty kingdoms with Unavailable capture status must be rejected.
        var bad = SnapshotValidator.Validate(snapshot, FixedUtcNow);
        Require(!bad.IsValid, "Unavailable kingdomCaptureStatus with non-empty kingdoms must be rejected.");

        snapshot.WorldContext.Kingdoms = Array.Empty<KingdomStatusSnapshot>();
        snapshot.WorldContext.DiagnosticCodes = new[] { WorldContextDiagnosticCodes.KingdomsUnavailable };
        var ok = SnapshotValidator.Validate(snapshot, FixedUtcNow);
        Require(ok.IsValid, "Unavailable kingdomCaptureStatus with empty kingdoms must be valid: " + string.Join("; ", ok.Errors));
    }

    private static CampaignSnapshot CreateValidV7Snapshot() => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV7,
        SessionId = "gb-v7-test",
        CapturedAtUtc = FixedUtcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 45000,
        TroopCount = 120,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "vlandian_sergeant", Count = 119, WoundedCount = 4, IsHero = false }
            },
            CapturedTotalCount = 120,
            CapturedWoundedCount = 4,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        },
        WorldContext = new WorldContextSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerPartyStrength = 185.5f,
            PlayerHealthyTroopCount = 116,
            CurrentSettlementId = "town_V1",
            CurrentSettlementName = "Pravend",
            Settlements = Array.Empty<SettlementStatusSnapshot>(),
            DiagnosticCodes = Array.Empty<string>(),
            PlayerKingdomId = "vlandia",
            PlayerKingdomName = "Vlandiya",
            IsPlayerMercenary = false,
            IsPlayerKingdomRuler = false,
            PlayerClanStrength = 410.0f,
            KingdomCaptureStatus = WorldContextCaptureStatus.Complete,
            Kingdoms = new[]
            {
                new KingdomStatusSnapshot
                {
                    KingdomId = "vlandia",
                    Name = "Vlandiya",
                    CultureId = "vlandia",
                    LeaderName = "Derthert",
                    RulingClanName = "dey Meroc",
                    IsPlayerKingdom = true,
                    CurrentTotalStrength = 6400.5f,
                    ClanCount = 11,
                    ActiveLordPartyCount = 24,
                    ActiveLordPartyTroopCount = 2900,
                    ActiveArmyCount = 1,
                    ActiveArmyTotalTroopCount = 850,
                    ActiveArmyTotalHealthyCount = 810,
                    ActiveArmyTotalStrength = 1240f,
                    Armies = new[]
                    {
                        new KingdomArmySnapshot { ArmyName = "Derthert Ordusu", LeaderName = "Derthert", PartyCount = 6, TotalManCount = 850, TotalHealthyMembers = 810, TotalStrength = 1240f, Cohesion = 78f, TargetName = "Pen Cannoc" }
                    },
                    TownCount = 8,
                    CastleCount = 9,
                    SettlementNamesSample = new[] { "Pravend", "Sargot", "Ocs Hall" },
                    AtWarWithKingdomIds = new[] { "battania" },
                    AtWarWithKingdomNames = new[] { "Batanya" },
                    AtWarWithMinorFactionCount = 0,
                    IsAtWarWithPlayer = false,
                    IsAlliedWithPlayer = false
                },
                new KingdomStatusSnapshot
                {
                    KingdomId = "empire_w",
                    Name = "Batı İmparatorluğu",
                    InformalName = "Batı İmparatorluğu Krallığı",
                    CultureId = "empire",
                    LeaderName = "Garios",
                    RulingClanName = "Comnos",
                    IsPlayerKingdom = false,
                    CurrentTotalStrength = 7200f,
                    ClanCount = 12,
                    ActiveLordPartyCount = 26,
                    ActiveLordPartyTroopCount = 3150,
                    ActiveArmyCount = 2,
                    ActiveArmyTotalTroopCount = 1400,
                    ActiveArmyTotalHealthyCount = 1320,
                    ActiveArmyTotalStrength = 2100f,
                    Armies = new[]
                    {
                        new KingdomArmySnapshot { ArmyName = "Garios Ordusu", LeaderName = "Garios", PartyCount = 8, TotalManCount = 920, TotalHealthyMembers = 880, TotalStrength = 1410f, Cohesion = 82f, TargetName = "Lageta" }
                    },
                    TownCount = 5,
                    CastleCount = 7,
                    SettlementNamesSample = new[] { "Lageta", "Jalmarys", "Rhotae" },
                    AtWarWithKingdomIds = new[] { "battania" },
                    AtWarWithKingdomNames = new[] { "Batanya" },
                    AtWarWithMinorFactionCount = 1,
                    AlliedKingdomIds = new[] { "empire_s" },
                    AlliedKingdomNames = new[] { "Güney İmparatorluğu" },
                    IsAtWarWithPlayer = false,
                    IsAlliedWithPlayer = false,
                    PlayerStance = new KingdomWarStanceSnapshot
                    {
                        PlayerSideCasualties = 0,
                        TargetSideCasualties = 0,
                        PlayerSideSuccessfulSieges = 0,
                        TargetSideSuccessfulSieges = 0,
                        DailyTributePaidByPlayer = -400
                    }
                }
            }
        }
    };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
