using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class WorldContextV6ContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    public static (string Name, Action Run)[] GetTests() =>
    [
        ("V6-1. V6 worldContext round-trips across CampaignSnapshotSerializer, SnapshotJsonParser, and ASP.NET JsonConverter", TestV6RoundTrip),
        ("V6-2. V6 preserves null vs numeric 0 garrison/militia and validates bounds strictly", TestV6NullVsZeroAndBounds),
        ("V6-3. V1-V5 strictly reject worldContext and preserve their payload size caps", TestOlderVersionsRejectWorldContext)
    ];

    private static void TestV6RoundTrip()
    {
        var snapshot = MakeValidV6Snapshot();
        var validation = SnapshotValidator.Validate(snapshot, FixedUtcNow);
        Require(validation.IsValid, "Valid V6 snapshot failed validation: " + string.Join("; ", validation.Errors));

        var json = CampaignSnapshotSerializer.Serialize(snapshot);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot?.WorldContext is not null,
            "Serialized V6 snapshot failed SnapshotJsonParser: " + string.Join("; ", parsed.Errors));

        var world = parsed.Snapshot!.WorldContext!;
        Require(world.CaptureStatus == WorldContextCaptureStatus.Complete, "CaptureStatus mismatch.");
        Require(world.CurrentSettlementId == "town_ES3" && world.CurrentSettlementName == "Poros", "CurrentSettlement mismatch.");
        Require(world.AttachedArmy is { PartyCount: 3, TotalManCount: 310, TotalHealthyMembers: 295 }, "AttachedArmy mismatch.");
        Require(world.Settlements.Count == 2, "Expected 2 settlements.");

        var poros = world.Settlements.Single(s => s.SettlementId == "town_ES3");
        Require(poros.GarrisonCount == 120 && poros.MilitiaCount == 210 && poros.WallLevel == 2, "Poros metrics mismatch.");
        Require(poros.IsAtWarWithPlayer == true && !poros.IsPlayerOwned, "Poros diplomacy mismatch.");
        Require(poros.IsUnderSiege && poros.SiegeAttackerCount == 450 && poros.AttackerSiegeEnginesCount == 2, "Poros siege mismatch.");

        var opts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        opts.Converters.Add(new CampaignSnapshotJsonConverter());
        var converterJson = JsonSerializer.Serialize(snapshot, opts);
        var converterParsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(converterJson), FixedUtcNow);
        Require(converterParsed.IsValid && converterParsed.Snapshot?.WorldContext?.Settlements.Count == 2,
            "CampaignSnapshotJsonConverter V6 round-trip failed.");
    }

    private static void TestV6NullVsZeroAndBounds()
    {
        var snap = MakeValidV6Snapshot();
        snap.WorldContext!.Settlements = new[]
        {
            new SettlementStatusSnapshot
            {
                SettlementId = "town_zero",
                Name = "Boş Şehir",
                SettlementType = SettlementTypes.Town,
                GarrisonCount = 0,
                MilitiaCount = 0,
                IsUnderSiege = false
            },
            new SettlementStatusSnapshot
            {
                SettlementId = "town_null",
                Name = "Bilinmeyen Şehir",
                SettlementType = SettlementTypes.Town,
                GarrisonCount = null,
                MilitiaCount = null,
                WallLevel = null,
                IsAtWarWithPlayer = null,
                IsUnderSiege = false
            }
        };

        var json = CampaignSnapshotSerializer.Serialize(snap);
        var parsed = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(json), FixedUtcNow);
        Require(parsed.IsValid, "Null/zero V6 snapshot failed.");

        var zeroCity = parsed.Snapshot!.WorldContext!.Settlements.Single(s => s.SettlementId == "town_zero");
        var nullCity = parsed.Snapshot!.WorldContext!.Settlements.Single(s => s.SettlementId == "town_null");
        Require(zeroCity.GarrisonCount == 0 && zeroCity.MilitiaCount == 0, "Genuine numeric 0 must stay 0.");
        Require(nullCity.GarrisonCount is null && nullCity.MilitiaCount is null && nullCity.WallLevel is null && nullCity.IsAtWarWithPlayer is null,
            "Unavailable null metrics must stay null.");

        // Negative garrison must be rejected
        snap.WorldContext.Settlements = new[]
        {
            new SettlementStatusSnapshot
            {
                SettlementId = "town_bad",
                Name = "Hatalı",
                SettlementType = SettlementTypes.Town,
                GarrisonCount = -5
            }
        };
        Require(!SnapshotValidator.Validate(snap, FixedUtcNow).IsValid, "Negative garrisonCount must be rejected.");
    }

    private static void TestOlderVersionsRejectWorldContext()
    {
        var v5WithWorld = MakeValidV6Snapshot();
        v5WithWorld.SchemaVersion = SnapshotConstants.SchemaVersionV5;
        Require(!SnapshotValidator.Validate(v5WithWorld, FixedUtcNow).IsValid, "V5 with WorldContext must fail validation.");

        var v5Clean = MakeValidV6Snapshot();
        v5Clean.SchemaVersion = SnapshotConstants.SchemaVersionV5;
        v5Clean.WorldContext = null;
        var v5Json = CampaignSnapshotSerializer.Serialize(v5Clean);
        Require(!v5Json.Contains("worldContext", StringComparison.Ordinal), "V5 wire JSON must omit worldContext.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(SnapshotConstants.SchemaVersionV5) == SnapshotConstants.MaxV5PayloadBytes, "V5 cap unchanged.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(SnapshotConstants.SchemaVersionV6) == SnapshotConstants.MaxV6PayloadBytes, "V6 cap must be 512 KiB.");
    }

    private static CampaignSnapshot MakeValidV6Snapshot() => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV6,
        SessionId = "gb-v6-test",
        CapturedAtUtc = FixedUtcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 50000,
        TroopCount = 80,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "vlandian_vanguard", Count = 79, WoundedCount = 5, IsHero = false }
            },
            CapturedTotalCount = 80,
            CapturedWoundedCount = 5,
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
            PlayerPartyStrength = 145.5f,
            PlayerHealthyTroopCount = 75,
            CurrentSettlementId = "town_ES3",
            CurrentSettlementName = "Poros",
            AttachedArmy = new AttachedArmySnapshot
            {
                ArmyName = "Vlandiya Ordusu",
                LeaderName = "Geralt",
                PartyCount = 3,
                TotalManCount = 310,
                TotalHealthyMembers = 295,
                TotalStrength = 520.0f,
                IsPlayerLeader = true
            },
            Settlements = new[]
            {
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_ES3",
                    Name = "Poros",
                    SettlementType = SettlementTypes.Town,
                    CultureId = "empire",
                    OwnerClanName = "Pethros",
                    OwnerFactionId = "empire_s",
                    OwnerFactionName = "Güney İmparatorluğu",
                    IsAtWarWithPlayer = true,
                    IsPlayerOwned = false,
                    GarrisonCount = 120,
                    GarrisonWoundedCount = 10,
                    GarrisonStrength = 180.5f,
                    MilitiaCount = 210,
                    MilitiaStrength = 140.0f,
                    StationedLordPartyCount = 1,
                    StationedLordTroopCount = 45,
                    StationedLordStrength = 62.0f,
                    WallLevel = 2,
                    FoodStocks = 320.5f,
                    IsUnderSiege = true,
                    SiegeAttackerCount = 450,
                    SiegeDefenderCount = 375,
                    SiegeAttackerStrength = 610.0f,
                    SiegeDefenderStrength = 382.5f,
                    AttackerSiegeEnginesCount = 2,
                    DefenderSiegeEnginesCount = 1,
                    IsPlayerSiege = true
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_V1",
                    Name = "Sargot",
                    SettlementType = SettlementTypes.Town,
                    CultureId = "vlandia",
                    OwnerClanName = "dey Meroc",
                    OwnerFactionId = "vlandia",
                    OwnerFactionName = "Vlandiya",
                    IsAtWarWithPlayer = false,
                    IsPlayerOwned = true,
                    GarrisonCount = 240,
                    MilitiaCount = 310,
                    WallLevel = 3,
                    IsUnderSiege = false
                }
            },
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
