using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;

namespace CalradiaAI.Contracts.Tests;

internal static class PartyBattleV8ContractTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("V8.1. Valid V8 party upgrades, prisoner recruitment, and live battle snapshot round-trips & deep-clones", TestV8ValidRoundTripAndDeepClone);
        yield return ("V8.2. V1-V7 backward compatibility preserved and V1-V7 strictly reject V8 fields", TestV1ToV7BackwardCompatibilityAndRejection);
        yield return ("V8.3. V8 null vs zero preservation, unavailable states, duplicate/negative rejection, and unknown JSON keys", TestV8NullVsZeroAndStrictValidation);
        yield return ("V8.4. V8 payload limit (1 MiB) enforcement and realistic V8 payload byte-size measurement", TestV8PayloadLimits);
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

    private static CampaignSnapshot CreateValidV8Snapshot() => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV8,
        SessionId = "v8-battle-party-test",
        CapturedAtUtc = FixedUtcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = "vlandia",
        Gold = 45000,
        TroopCount = 42,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries =
            [
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "vlandian_footman", Count = 21, WoundedCount = 2, IsHero = false },
                new PartyRosterEntry { TroopStringId = "vlandian_squire", Count = 20, WoundedCount = 0, IsHero = false }
            ],
            CapturedTotalCount = 42,
            CapturedWoundedCount = 2,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries =
            [
                new PrisonerRosterEntry { TroopStringId = "imperial_legionary", Count = 5, IsHero = false },
                new PrisonerRosterEntry { TroopStringId = "lord_1_1", Count = 1, IsHero = true, RuntimeDisplayName = "Lucon", RuntimeCultureId = "empire" }
            ],
            CapturedTotalCount = 6,
            DiagnosticCodes = Array.Empty<string>()
        },
        WorldContext = new WorldContextSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerKingdomId = "vlandia",
            PlayerKingdomName = "Vlandiya",
            Settlements =
            [
                new SettlementStatusSnapshot { SettlementId = "town_EW2", Name = "Lageta", SettlementType = SettlementTypes.Town, OwnerFactionName = "Batı İmparatorluğu", GarrisonCount = 180, MilitiaCount = 140 }
            ],
            Kingdoms = Array.Empty<KingdomStatusSnapshot>(),
            DiagnosticCodes = Array.Empty<string>()
        },
        PartyUpgrades = new PartyUpgradeSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerGold = 45000,
            TotalUpgradeReadyCount = 7,
            Entries =
            [
                new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = "vlandian_footman",
                    Count = 21,
                    WoundedCount = 2,
                    CurrentXp = 4200,
                    EligibilityState = PartyUpgradeEligibilityStates.EligibleNow,
                    TotalEligibleCount = 7,
                    Targets =
                    [
                        new PartyTroopUpgradeTargetSnapshot
                        {
                            TargetStringId = "vlandian_infantry",
                            TargetDisplayName = "Vlandiya Piyadesi",
                            RequiredXpPerTroop = 600,
                            RequiredGoldPerTroop = 50,
                            RequiredItemCategoryId = null,
                            RequiredItemCategoryName = null,
                            AvailableRequiredItemCount = null,
                            HasRequiredItems = true,
                            HasRequiredPerks = true,
                            RequiredPerkName = null,
                            XpReadyCount = 7,
                            EligibleCount = 7,
                            EligibilityState = PartyUpgradeEligibilityStates.EligibleNow
                        }
                    ]
                },
                new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = "vlandian_squire",
                    Count = 20,
                    WoundedCount = 0,
                    CurrentXp = 1800,
                    EligibilityState = PartyUpgradeEligibilityStates.MissingResources,
                    TotalEligibleCount = 0,
                    Targets =
                    [
                        new PartyTroopUpgradeTargetSnapshot
                        {
                            TargetStringId = "vlandian_gallant",
                            TargetDisplayName = "Vlandiya Yiğidi",
                            RequiredXpPerTroop = 900,
                            RequiredGoldPerTroop = 100,
                            RequiredItemCategoryId = "war_horse",
                            RequiredItemCategoryName = "Savaş Atı",
                            AvailableRequiredItemCount = 0,
                            HasRequiredItems = false,
                            HasRequiredPerks = true,
                            RequiredPerkName = null,
                            XpReadyCount = 2,
                            EligibleCount = 0,
                            EligibilityState = PartyUpgradeEligibilityStates.MissingResources
                        }
                    ]
                }
            ],
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRecruitment = new PrisonerRecruitmentSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            TotalRecruitableNowCount = 2,
            Entries =
            [
                new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = "imperial_legionary",
                    Count = 5,
                    IsHero = false,
                    RecruitmentState = PrisonerRecruitmentStates.RecruitableNow,
                    RecruitableNowCount = 2,
                    CurrentConformity = 640,
                    ConformityNeededPerPrisoner = 300,
                    ConformityGainPerHour = 12.5f,
                    EstimatedHoursToNextRecruitable = 20.8f,
                    MoraleEffectPerRecruit = -2
                },
                new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = "lord_1_1",
                    Count = 1,
                    IsHero = true,
                    RuntimeDisplayName = "Lucon",
                    RuntimeCultureId = "empire",
                    RecruitmentState = PrisonerRecruitmentStates.Restricted,
                    RecruitableNowCount = 0,
                    CurrentConformity = null,
                    ConformityNeededPerPrisoner = null,
                    ConformityGainPerHour = null,
                    EstimatedHoursToNextRecruitable = null,
                    MoraleEffectPerRecruit = null,
                    RestrictionReason = "Esir kahramanlar normal esir alımıyla katılamaz."
                }
            ],
            DiagnosticCodes = Array.Empty<string>()
        },
        BattleContext = new LiveBattleSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            BattleId = "battle_lageta_01",
            CapturedAtUtc = FixedUtcNow,
            MissionMode = "Battle",
            BattleType = "FieldBattle",
            SceneName = "battle_terrain_empire_04",
            TerrainType = "Plain",
            SettlementName = null,
            PlayerSide = BattleSides.Defender,
            BattleSize = 400,
            IsDeploymentOver = true,
            MissionTimeSeconds = 84.5f,
            FriendlySide = new BattleSideSnapshot
            {
                SideRole = BattleSides.Defender,
                CommanderName = "Geralt",
                FactionName = "Vlandiya",
                ParticipatingPartyCount = 1,
                CampaignStartingHealthyCount = 42,
                CampaignCurrentTroopCount = 39,
                CampaignStrengthRatio = 0.48f,
                DeployedActiveCount = 39,
                RemainingReinforcementsCount = 0,
                IsReinforcementEnabled = true,
                IsSideDepleted = false,
                KilledCount = 1,
                WoundedCount = 2,
                RoutedCount = 0,
                TotalCasualtiesCount = 3,
                Formations =
                [
                    new BattleFormationSnapshot
                    {
                        FormationClass = "Infantry",
                        UnitCount = 21,
                        ArrangementOrder = "ArrangementOrderShieldWall",
                        MovementOrder = "MovementOrderMove",
                        FiringOrder = "FiringOrderFireAtWill",
                        InfantryRatio = 1.0f,
                        ShieldRatio = 0.85f,
                        IsUnderCavalryCharge = true
                    }
                ]
            },
            EnemySide = new BattleSideSnapshot
            {
                SideRole = BattleSides.Attacker,
                CommanderName = "Garios",
                FactionName = "Batı İmparatorluğu",
                ParticipatingPartyCount = 2,
                CampaignStartingHealthyCount = 95,
                CampaignCurrentTroopCount = 82,
                CampaignStrengthRatio = 0.52f,
                DeployedActiveCount = 54,
                RemainingReinforcementsCount = 28,
                IsReinforcementEnabled = true,
                IsSideDepleted = false,
                KilledCount = 6,
                WoundedCount = 7,
                RoutedCount = 0,
                TotalCasualtiesCount = 13,
                Formations =
                [
                    new BattleFormationSnapshot
                    {
                        FormationClass = "Cavalry",
                        UnitCount = 24,
                        ArrangementOrder = "ArrangementOrderSkein",
                        MovementOrder = "MovementOrderCharge",
                        CavalryRatio = 1.0f
                    }
                ]
            },
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    private static void TestV8ValidRoundTripAndDeepClone()
    {
        Require(SnapshotConstants.LatestSchemaVersion == 8, "LatestSchemaVersion must be 8.");
        Require(SnapshotConstants.MaxV8PayloadBytes == 1024 * 1024, "MaxV8PayloadBytes must be 1 MiB.");

        var snapshot = CreateValidV8Snapshot();
        var validation = SnapshotValidator.Validate(snapshot, FixedUtcNow);
        Require(validation.IsValid, "Valid V8 snapshot failed validation: " + string.Join("; ", validation.Errors));

        var wireContracts = CampaignSnapshotSerializer.Serialize(snapshot);
        var wireWeb = JsonSerializer.Serialize(snapshot, CreateWebJsonOptions());

        var parsedContracts = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireContracts), FixedUtcNow);
        var parsedWeb = SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(wireWeb), FixedUtcNow);
        Require(parsedContracts.IsValid && parsedContracts.Snapshot is not null,
            "Contracts wire V8 rejected by Web parser: " + string.Join("; ", parsedContracts.Errors));
        Require(parsedWeb.IsValid && parsedWeb.Snapshot is not null,
            "Web JsonConverter V8 rejected by Web parser: " + string.Join("; ", parsedWeb.Errors));

        var round = parsedContracts.Snapshot!;
        Require(round.SchemaVersion == 8, "SchemaVersion mismatch.");
        Require(round.PartyUpgrades?.TotalUpgradeReadyCount == 7 && round.PartyUpgrades.Entries.Count == 2,
            "PartyUpgrades round-trip mismatch.");
        Require(round.PartyUpgrades!.Entries[1].Targets[0].AvailableRequiredItemCount == 0 &&
                round.PartyUpgrades.Entries[1].Targets[0].HasRequiredItems == false,
            "Zero available war_horse must stay 0.");
        Require(round.PrisonerRecruitment?.TotalRecruitableNowCount == 2 && round.PrisonerRecruitment.Entries.Count == 2,
            "PrisonerRecruitment round-trip mismatch.");
        Require(round.PrisonerRecruitment!.Entries[1].RuntimeDisplayName == "Lucon" &&
                round.PrisonerRecruitment.Entries[1].CurrentConformity == null,
            "Hero prisoner null conformity must be preserved.");
        Require(round.BattleContext?.BattleId == "battle_lageta_01" &&
                round.BattleContext.FriendlySide?.DeployedActiveCount == 39 &&
                round.BattleContext.EnemySide?.CampaignCurrentTroopCount == 82 &&
                round.BattleContext.EnemySide.DeployedActiveCount == 54 &&
                round.BattleContext.EnemySide.RemainingReinforcementsCount == 28,
            "BattleContext campaign vs deployed counts mismatch.");

        // SnapshotStore deep-clone isolation
        var store = new SnapshotStore(TimeProvider.System, new DashboardOptions());
        store.ApplyValidatedSnapshot(snapshot);
        snapshot.PartyUpgrades!.TotalUpgradeReadyCount = 999;
        snapshot.BattleContext!.EnemySide!.DeployedActiveCount = 999;

        var stored = store.GetCurrentState().Snapshot!;
        Require(stored.PartyUpgrades?.TotalUpgradeReadyCount == 7 &&
                stored.BattleContext?.EnemySide?.DeployedActiveCount == 54,
            "SnapshotStore must deep-clone V8 sections so caller mutations cannot corrupt stored state.");
    }

    private static void TestV1ToV7BackwardCompatibilityAndRejection()
    {
        var v7 = new CampaignSnapshot
        {
            SchemaVersion = SnapshotConstants.SchemaVersionV7,
            SessionId = "v7-compat-check",
            CapturedAtUtc = FixedUtcNow,
            Source = SnapshotConstants.SourceGameBridge,
            GameState = SnapshotConstants.GameStateCampaign,
            PlayerName = "Geralt",
            Gold = 1000,
            TroopCount = 10
        };

        var v7Json = CampaignSnapshotSerializer.Serialize(v7);
        Require(!v7Json.Contains("partyUpgrades", StringComparison.Ordinal) &&
                !v7Json.Contains("prisonerRecruitment", StringComparison.Ordinal) &&
                !v7Json.Contains("battleContext", StringComparison.Ordinal),
            "V7 serializer must never emit V8 fields.");

        var v7WithUpgrades = """{"schemaVersion":7,"sessionId":"s7","capturedAtUtc":"2026-12-21T10:00:00Z","source":"gameBridge","gameState":"campaign","partyUpgrades":null}""";
        var v7WithPrisoners = """{"schemaVersion":7,"sessionId":"s7","capturedAtUtc":"2026-12-21T10:00:00Z","source":"gameBridge","gameState":"campaign","prisonerRecruitment":null}""";
        var v7WithBattle = """{"schemaVersion":7,"sessionId":"s7","capturedAtUtc":"2026-12-21T10:00:00Z","source":"gameBridge","gameState":"campaign","battleContext":null}""";

        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v7WithUpgrades), FixedUtcNow).IsValid, "V7 must reject partyUpgrades.");
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v7WithPrisoners), FixedUtcNow).IsValid, "V7 must reject prisonerRecruitment.");
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(v7WithBattle), FixedUtcNow).IsValid, "V7 must reject battleContext.");
    }

    private static void TestV8NullVsZeroAndStrictValidation()
    {
        // Null enemy side details vs genuine 0 casualties
        var partialBattle = CreateValidV8Snapshot();
        partialBattle.BattleContext!.CaptureStatus = WorldContextCaptureStatus.Partial;
        partialBattle.BattleContext.DiagnosticCodes = [BattleDiagnosticCodes.EnemyFormationsUnavailable];
        partialBattle.BattleContext.EnemySide = new BattleSideSnapshot
        {
            SideRole = BattleSides.Attacker,
            DeployedActiveCount = null,
            CampaignCurrentTroopCount = null,
            KilledCount = null,
            Formations = Array.Empty<BattleFormationSnapshot>()
        };
        partialBattle.BattleContext.FriendlySide!.KilledCount = 0;

        var parsed = SnapshotJsonParser.ParseAndValidate(
            Encoding.UTF8.GetBytes(CampaignSnapshotSerializer.Serialize(partialBattle)),
            FixedUtcNow);
        Require(parsed.IsValid && parsed.Snapshot?.BattleContext?.EnemySide?.DeployedActiveCount == null &&
                parsed.Snapshot?.BattleContext?.FriendlySide?.KilledCount == 0,
            "V8 must strictly preserve null enemy counts vs genuine 0 friendly casualties.");

        // Negative values rejected
        var badNeg = CreateValidV8Snapshot();
        badNeg.PartyUpgrades!.TotalUpgradeReadyCount = -1;
        Require(!SnapshotValidator.Validate(badNeg, FixedUtcNow).IsValid, "Negative TotalUpgradeReadyCount must be rejected.");

        // Duplicate upgrade StringId rejected
        var dupUpg = CreateValidV8Snapshot();
        dupUpg.PartyUpgrades!.Entries = [dupUpg.PartyUpgrades.Entries[0], dupUpg.PartyUpgrades.Entries[0]];
        Require(!SnapshotValidator.Validate(dupUpg, FixedUtcNow).IsValid, "Duplicate party upgrade TroopStringId must be rejected.");

        // Unknown JSON key inside battleContext rejected
        var badProp = """{"schemaVersion":8,"sessionId":"s8","capturedAtUtc":"2026-12-21T10:00:00Z","source":"gameBridge","gameState":"campaign","battleContext":{"captureStatus":"Complete","capturedAtUtc":"2026-12-21T10:00:00Z","playerSide":"Attacker","unknownBattleField":123,"diagnosticCodes":[]}}""";
        Require(!SnapshotJsonParser.ParseAndValidate(Encoding.UTF8.GetBytes(badProp), FixedUtcNow).IsValid,
            "Unknown property inside battleContext must be rejected.");
    }

    private static void TestV8PayloadLimits()
    {
        var snap = CreateValidV8Snapshot();
        var bytes = Encoding.UTF8.GetByteCount(CampaignSnapshotSerializer.Serialize(snap));
        Require(bytes > 0 && bytes < SnapshotConstants.MaxV8PayloadBytes, $"Typical V8 payload ({bytes} B) must fit easily under 1 MiB.");
        Require(SnapshotConstants.GetMaxPayloadBytesForVersion(SnapshotConstants.SchemaVersionV8) == SnapshotConstants.MaxV8PayloadBytes,
            "Version-to-payload-cap mapping for V8 mismatch.");

        var oversized = new byte[SnapshotConstants.MaxV8PayloadBytes + 128];
        Array.Fill(oversized, (byte)' ');
        Require(!SnapshotJsonParser.ParseAndValidate(oversized, FixedUtcNow).IsValid,
            "Payload exceeding MaxV8PayloadBytes must be rejected.");
        Console.WriteLine($"SIZE  V8 typical full snapshot (party upgrades + prisoner recruitment + live battle) = {bytes} B (limit={SnapshotConstants.MaxV8PayloadBytes} B)");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
