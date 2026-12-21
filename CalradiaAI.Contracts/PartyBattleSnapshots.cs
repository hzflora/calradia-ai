using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    /// <summary>
    /// Explicit runtime eligibility state for a regular party troop stack or individual upgrade target (Schema V8+).
    /// Never conflates static GameData upgrade targets with actual live XP/resource/perk readiness.
    /// </summary>
    public static class PartyUpgradeEligibilityStates
    {
        public const string EligibleNow = "EligibleNow";
        public const string InsufficientExperience = "InsufficientExperience";
        public const string MissingResources = "MissingResources";
        public const string NoUpgradeTargets = "NoUpgradeTargets";
        public const string UnknownEligibility = "UnknownEligibility";

        public static bool IsValid(string? value) =>
            string.Equals(value, EligibleNow, StringComparison.Ordinal) ||
            string.Equals(value, InsufficientExperience, StringComparison.Ordinal) ||
            string.Equals(value, MissingResources, StringComparison.Ordinal) ||
            string.Equals(value, NoUpgradeTargets, StringComparison.Ordinal) ||
            string.Equals(value, UnknownEligibility, StringComparison.Ordinal);
    }

    /// <summary>
    /// Explicit runtime recruitment state for a prisoner stack in the player's main party (Schema V8+).
    /// </summary>
    public static class PrisonerRecruitmentStates
    {
        public const string RecruitableNow = "RecruitableNow";
        public const string NotYetRecruitable = "NotYetRecruitable";
        public const string Restricted = "Restricted";
        public const string Unknown = "Unknown";

        public static bool IsValid(string? value) =>
            string.Equals(value, RecruitableNow, StringComparison.Ordinal) ||
            string.Equals(value, NotYetRecruitable, StringComparison.Ordinal) ||
            string.Equals(value, Restricted, StringComparison.Ordinal) ||
            string.Equals(value, Unknown, StringComparison.Ordinal);
    }

    public static class BattleSides
    {
        public const string Attacker = "Attacker";
        public const string Defender = "Defender";
        public const string Unknown = "Unknown";

        public static bool IsValid(string? value) =>
            string.Equals(value, Attacker, StringComparison.Ordinal) ||
            string.Equals(value, Defender, StringComparison.Ordinal) ||
            string.Equals(value, Unknown, StringComparison.Ordinal);
    }

    public static class PartyUpgradeDiagnosticCodes
    {
        public const string UpgradeModelUnavailable = "UpgradeModelUnavailable";
        public const string MemberRosterUnavailable = "MemberRosterUnavailable";
        public const string ItemInventoryUnavailable = "ItemInventoryUnavailable";
        public const string UpgradeReadPartial = "UpgradeReadPartial";
        public const string UpgradeEntriesTruncated = "UpgradeEntriesTruncated";
    }

    public static class PrisonerRecruitmentDiagnosticCodes
    {
        public const string RecruitmentModelUnavailable = "RecruitmentModelUnavailable";
        public const string PrisonRosterUnavailable = "PrisonRosterUnavailable";
        public const string RecruitmentReadPartial = "RecruitmentReadPartial";
        public const string RecruitmentEntriesTruncated = "RecruitmentEntriesTruncated";
    }

    public static class BattleDiagnosticCodes
    {
        public const string BattleCaptureUnavailable = "BattleCaptureUnavailable";
        public const string BattleCapturePartial = "BattleCapturePartial";
        public const string SpawnLogicUnavailable = "SpawnLogicUnavailable";
        public const string MapEventUnavailable = "MapEventUnavailable";
        public const string EnemyFormationsUnavailable = "EnemyFormationsUnavailable";
        public const string FormationsTruncated = "FormationsTruncated";
    }

    /// <summary>
    /// Single direct upgrade target evaluated against the player's live party state (Schema V8+).
    /// </summary>
    public sealed class PartyTroopUpgradeTargetSnapshot
    {
        public string TargetStringId { get; set; } = string.Empty;
        public string? TargetDisplayName { get; set; }
        public int? RequiredXpPerTroop { get; set; }
        public int? RequiredGoldPerTroop { get; set; }
        public string? RequiredItemCategoryId { get; set; }
        public string? RequiredItemCategoryName { get; set; }
        public int? AvailableRequiredItemCount { get; set; }
        public bool? HasRequiredItems { get; set; }
        public bool? HasRequiredPerks { get; set; }
        public string? RequiredPerkName { get; set; }
        public int? XpReadyCount { get; set; }
        public int? EligibleCount { get; set; }
        public string EligibilityState { get; set; } = PartyUpgradeEligibilityStates.UnknownEligibility;
    }

    /// <summary>
    /// Runtime upgrade availability for one regular party troop stack (Schema V8+).
    /// Null metrics strictly indicate unavailable data; real numeric 0 remains 0.
    /// </summary>
    public sealed class PartyTroopUpgradeEntrySnapshot
    {
        public string TroopStringId { get; set; } = string.Empty;
        public int Count { get; set; }
        public int WoundedCount { get; set; }
        public int? CurrentXp { get; set; }
        public string EligibilityState { get; set; } = PartyUpgradeEligibilityStates.UnknownEligibility;
        public int? TotalEligibleCount { get; set; }
        public IReadOnlyList<PartyTroopUpgradeTargetSnapshot> Targets { get; set; } = Array.Empty<PartyTroopUpgradeTargetSnapshot>();
    }

    /// <summary>
    /// Snapshot of current player party troop upgrade eligibility (Schema V8+).
    /// </summary>
    public sealed class PartyUpgradeSnapshot
    {
        public WorldContextCaptureStatus CaptureStatus { get; set; } = WorldContextCaptureStatus.Unavailable;
        public int? PlayerGold { get; set; }
        public int TotalUpgradeReadyCount { get; set; }
        public IReadOnlyList<PartyTroopUpgradeEntrySnapshot> Entries { get; set; } = Array.Empty<PartyTroopUpgradeEntrySnapshot>();
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Runtime recruitment readiness for one prisoner stack held by the player's main party (Schema V8+).
    /// </summary>
    public sealed class PrisonerRecruitmentEntrySnapshot
    {
        public string TroopStringId { get; set; } = string.Empty;
        public int Count { get; set; }
        public bool IsHero { get; set; }
        public string? RuntimeDisplayName { get; set; }
        public string? RuntimeCultureId { get; set; }
        public string RecruitmentState { get; set; } = PrisonerRecruitmentStates.Unknown;
        public int? RecruitableNowCount { get; set; }
        public int? CurrentConformity { get; set; }
        public int? ConformityNeededPerPrisoner { get; set; }
        public float? ConformityGainPerHour { get; set; }
        public float? EstimatedHoursToNextRecruitable { get; set; }
        public int? MoraleEffectPerRecruit { get; set; }
        public string? RestrictionReason { get; set; }
    }

    /// <summary>
    /// Snapshot of prisoner recruitment readiness for the player's main party (Schema V8+).
    /// </summary>
    public sealed class PrisonerRecruitmentSnapshot
    {
        public WorldContextCaptureStatus CaptureStatus { get; set; } = WorldContextCaptureStatus.Unavailable;
        public int TotalRecruitableNowCount { get; set; }
        public IReadOnlyList<PrisonerRecruitmentEntrySnapshot> Entries { get; set; } = Array.Empty<PrisonerRecruitmentEntrySnapshot>();
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Aggregated formation state for one side of an active Bannerlord battle mission (Schema V8+).
    /// </summary>
    public sealed class BattleFormationSnapshot
    {
        public string FormationClass { get; set; } = string.Empty;
        public int UnitCount { get; set; }
        public string? ArrangementOrder { get; set; }
        public string? MovementOrder { get; set; }
        public string? FiringOrder { get; set; }
        public float? InfantryRatio { get; set; }
        public float? RangedRatio { get; set; }
        public float? CavalryRatio { get; set; }
        public float? HorseArcherRatio { get; set; }
        public float? ShieldRatio { get; set; }
        public float? FormationPower { get; set; }
        public float? CasualtyRatio { get; set; }
        public bool? IsUnderRangedAttack { get; set; }
        public bool? IsUnderCavalryCharge { get; set; }
    }

    /// <summary>
    /// Force snapshot for one side (friendly or enemy) of an active Bannerlord battle (Schema V8+).
    /// Strictly separates campaign-level total force from currently deployed battlefield agents.
    /// </summary>
    public sealed class BattleSideSnapshot
    {
        public string SideRole { get; set; } = BattleSides.Unknown;
        public string? CommanderName { get; set; }
        public string? FactionName { get; set; }
        public int? ParticipatingPartyCount { get; set; }

        // Campaign-level totals (MapEventSide — never conflated with deployed agents)
        public int? CampaignStartingHealthyCount { get; set; }
        public int? CampaignCurrentTroopCount { get; set; }
        public float? CampaignStrengthRatio { get; set; }

        // Mission-level currently deployed battlefield counts
        public int? DeployedActiveCount { get; set; }
        public int? RemainingReinforcementsCount { get; set; }
        public bool? IsReinforcementEnabled { get; set; }
        public bool? IsSideDepleted { get; set; }
        public int? DeployedInfantryCount { get; set; }
        public int? DeployedRangedCount { get; set; }
        public int? DeployedCavalryCount { get; set; }
        public int? DeployedHorseArcherCount { get; set; }
        public int? DeployedOtherCount { get; set; }

        // Observed casualties during the active battle
        public int? KilledCount { get; set; }
        public int? WoundedCount { get; set; }
        public int? RoutedCount { get; set; }
        public int? TotalCasualtiesCount { get; set; }

        public IReadOnlyList<BattleFormationSnapshot> Formations { get; set; } = Array.Empty<BattleFormationSnapshot>();
    }

    /// <summary>
    /// Immutable live active-battle telemetry captured on Bannerlord's main thread (Schema V8+).
    /// Present and non-null only while the player is inside an active combat battle mission;
    /// null on the campaign map. Never contains live TaleWorlds object references.
    /// </summary>
    public sealed class LiveBattleSnapshot
    {
        public WorldContextCaptureStatus CaptureStatus { get; set; } = WorldContextCaptureStatus.Unavailable;
        public string? BattleId { get; set; }
        public DateTimeOffset CapturedAtUtc { get; set; }
        public string? MissionMode { get; set; }
        public string? BattleType { get; set; }
        public string? SceneName { get; set; }
        public string? TerrainType { get; set; }
        public string? SettlementName { get; set; }
        public string PlayerSide { get; set; } = BattleSides.Unknown;
        public int? BattleSize { get; set; }
        public bool? IsDeploymentOver { get; set; }
        public float? MissionTimeSeconds { get; set; }
        public BattleSideSnapshot? FriendlySide { get; set; }
        public BattleSideSnapshot? EnemySide { get; set; }
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();
    }
}
