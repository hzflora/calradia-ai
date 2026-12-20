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
    /// Live campaign world, diplomacy, player/allied army strength, and global fortified settlement state
    /// introduced in Schema V6 (present only when schemaVersion &gt;= 6; omitted/rejected for V1-V5).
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
    }
}
