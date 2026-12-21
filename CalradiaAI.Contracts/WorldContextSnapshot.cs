using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    public enum WorldContextCaptureStatus
    {
        Complete = 0,
        Partial = 1,
        Unavailable = 2
    }

    public static class WorldContextCaptureStatuses
    {
        public const string Complete = "complete";
        public const string Partial = "partial";
        public const string Unavailable = "unavailable";

        public static bool IsDefined(WorldContextCaptureStatus status) =>
            status == WorldContextCaptureStatus.Complete ||
            status == WorldContextCaptureStatus.Partial ||
            status == WorldContextCaptureStatus.Unavailable;

        public static string ToWireString(WorldContextCaptureStatus status)
        {
            switch (status)
            {
                case WorldContextCaptureStatus.Complete: return Complete;
                case WorldContextCaptureStatus.Partial: return Partial;
                case WorldContextCaptureStatus.Unavailable: return Unavailable;
                default: return Unavailable;
            }
        }

        public static bool TryParseWireString(string? raw, out WorldContextCaptureStatus status)
        {
            if (string.Equals(raw, Complete, StringComparison.Ordinal))
            {
                status = WorldContextCaptureStatus.Complete;
                return true;
            }

            if (string.Equals(raw, Partial, StringComparison.Ordinal))
            {
                status = WorldContextCaptureStatus.Partial;
                return true;
            }

            if (string.Equals(raw, Unavailable, StringComparison.Ordinal))
            {
                status = WorldContextCaptureStatus.Unavailable;
                return true;
            }

            status = WorldContextCaptureStatus.Unavailable;
            return false;
        }
    }

    public static class WorldContextDiagnosticCodes
    {
        public const string WorldContextUnavailable = "WorldContextUnavailable";
        public const string SettlementsTruncated = "SettlementsTruncated";
        public const string SettlementReadPartial = "SettlementReadPartial";
        public const string DiplomacyUnavailable = "DiplomacyUnavailable";
        public const string KingdomsUnavailable = "KingdomsUnavailable";
        public const string KingdomReadPartial = "KingdomReadPartial";
        public const string KingdomsTruncated = "KingdomsTruncated";
        public const string KingdomArmiesUnavailable = "KingdomArmiesUnavailable";
        public const string KingdomDiplomacyUnavailable = "KingdomDiplomacyUnavailable";
    }

    public static class SettlementTypes
    {
        public const string Town = "town";
        public const string Castle = "castle";
        public const string Village = "village";

        public static bool IsValid(string? value) =>
            string.Equals(value, Town, StringComparison.Ordinal) ||
            string.Equals(value, Castle, StringComparison.Ordinal) ||
            string.Equals(value, Village, StringComparison.Ordinal);
    }

    public sealed class AttachedArmySnapshot
    {
        public string? ArmyName { get; set; }
        public string? LeaderName { get; set; }
        public int PartyCount { get; set; }
        public int TotalManCount { get; set; }
        public int TotalHealthyMembers { get; set; }
        public float? TotalStrength { get; set; }
        public bool IsPlayerLeader { get; set; }
    }

    public sealed class SettlementStatusSnapshot
    {
        public string SettlementId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string SettlementType { get; set; } = SettlementTypes.Town;
        public string? CultureId { get; set; }
        public string? OwnerClanName { get; set; }
        public string? OwnerFactionId { get; set; }
        public string? OwnerFactionName { get; set; }
        public bool? IsAtWarWithPlayer { get; set; }
        public bool IsPlayerOwned { get; set; }
        public int? GarrisonCount { get; set; }
        public int? GarrisonWoundedCount { get; set; }
        public float? GarrisonStrength { get; set; }
        public int? MilitiaCount { get; set; }
        public float? MilitiaStrength { get; set; }
        public int? StationedLordPartyCount { get; set; }
        public int? StationedLordTroopCount { get; set; }
        public float? StationedLordStrength { get; set; }
        public int? WallLevel { get; set; }
        public float? FoodStocks { get; set; }
        public bool IsUnderSiege { get; set; }
        public int? SiegeAttackerCount { get; set; }
        public int? SiegeDefenderCount { get; set; }
        public float? SiegeAttackerStrength { get; set; }
        public float? SiegeDefenderStrength { get; set; }
        public int? AttackerSiegeEnginesCount { get; set; }
        public int? DefenderSiegeEnginesCount { get; set; }
        public bool? IsPlayerSiege { get; set; }
    }

    /// <summary>
    /// Snapshot of an active Bannerlord <c>Army</c> belonging to a kingdom (Schema V7+).
    /// </summary>
    public sealed class KingdomArmySnapshot
    {
        public string? ArmyName { get; set; }
        public string? LeaderName { get; set; }
        public int PartyCount { get; set; }
        public int TotalManCount { get; set; }
        public int TotalHealthyMembers { get; set; }
        public float? TotalStrength { get; set; }
        public float? Cohesion { get; set; }
        public string? TargetName { get; set; }
    }

    /// <summary>
    /// Verified war/peace stance summary from Bannerlord <c>StanceLink</c> between the player's faction
    /// and a target kingdom (Schema V7+). Null fields indicate unavailable values, never fabricated zeros.
    /// </summary>
    public sealed class KingdomWarStanceSnapshot
    {
        public int? PlayerSideCasualties { get; set; }
        public int? TargetSideCasualties { get; set; }
        public int? PlayerSideSuccessfulSieges { get; set; }
        public int? TargetSideSuccessfulSieges { get; set; }
        public int? DailyTributePaidByPlayer { get; set; }
    }

    /// <summary>
    /// Live Bannerlord <c>Kingdom</c> military, territorial, and diplomatic summary (Schema V7+).
    /// Strictly distinguishes null (unavailable/inaccessible runtime registry) from genuine numeric 0.
    /// </summary>
    public sealed class KingdomStatusSnapshot
    {
        public string KingdomId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? InformalName { get; set; }
        public string? CultureId { get; set; }
        public string? LeaderName { get; set; }
        public string? RulingClanName { get; set; }
        public bool IsEliminated { get; set; }
        public bool IsPlayerKingdom { get; set; }
        public float? CurrentTotalStrength { get; set; }
        public int? ClanCount { get; set; }
        public int? ActiveLordPartyCount { get; set; }
        public int? ActiveLordPartyTroopCount { get; set; }
        public int? ActiveArmyCount { get; set; }
        public int? ActiveArmyTotalTroopCount { get; set; }
        public int? ActiveArmyTotalHealthyCount { get; set; }
        public float? ActiveArmyTotalStrength { get; set; }
        public IReadOnlyList<KingdomArmySnapshot> Armies { get; set; } = Array.Empty<KingdomArmySnapshot>();
        public int? TownCount { get; set; }
        public int? CastleCount { get; set; }
        public IReadOnlyList<string> SettlementNamesSample { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> AtWarWithKingdomIds { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> AtWarWithKingdomNames { get; set; } = Array.Empty<string>();
        public int? AtWarWithMinorFactionCount { get; set; }
        public IReadOnlyList<string> AlliedKingdomIds { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> AlliedKingdomNames { get; set; } = Array.Empty<string>();
        public bool? IsAtWarWithPlayer { get; set; }
        public bool? IsAlliedWithPlayer { get; set; }
        public KingdomWarStanceSnapshot? PlayerStance { get; set; }
        public IReadOnlyList<string> MissingFields { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Live campaign world, diplomacy, player/allied army strength, global fortified settlement state (V6+),
    /// and kingdom-level military/territorial/diplomatic intelligence (V7+).
    /// Null metrics strictly indicate unavailable/uncollected data; real numeric 0 remains 0.
    /// </summary>
    public sealed class WorldContextSnapshot
    {
        public WorldContextCaptureStatus CaptureStatus { get; set; } = WorldContextCaptureStatus.Unavailable;
        public string? PlayerFactionId { get; set; }
        public string? PlayerFactionName { get; set; }
        public float? PlayerPartyStrength { get; set; }
        public int? PlayerHealthyTroopCount { get; set; }
        public string? CurrentSettlementId { get; set; }
        public string? CurrentSettlementName { get; set; }
        public AttachedArmySnapshot? AttachedArmy { get; set; }
        public IReadOnlyList<SettlementStatusSnapshot> Settlements { get; set; } = Array.Empty<SettlementStatusSnapshot>();
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();

        // Schema V7+ kingdom-level strategic telemetry (must remain null and omitted from JSON for V6).
        public string? PlayerKingdomId { get; set; }
        public string? PlayerKingdomName { get; set; }
        public bool? IsPlayerMercenary { get; set; }
        public bool? IsPlayerKingdomRuler { get; set; }
        public float? PlayerClanStrength { get; set; }
        public WorldContextCaptureStatus? KingdomCaptureStatus { get; set; }
        public IReadOnlyList<KingdomStatusSnapshot>? Kingdoms { get; set; }
    }
}
