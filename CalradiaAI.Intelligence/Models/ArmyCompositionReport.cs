using CalradiaAI.GameData.Models;

namespace CalradiaAI.Intelligence.Models;

/// <summary>
/// Exact headcount breakdown separating combat troops from heroes, templates,
/// non-combat NPCs, obsolete entries, and unresolved StringIds.
/// </summary>
public sealed record ArmyRosterTotals(
    int TotalReportedRosterCount,
    int ResolvedTroopCount,
    int UnresolvedTroopCount,
    int CombatTroopCount,
    int HeroCount,
    int TemplateCount,
    int NonCombatCount,
    int ObsoleteCount);

/// <summary>
/// Count and percentage for a single <see cref="TroopRole"/> using
/// <see cref="RoleDistributionSummary.Denominator"/> (<c>CombatTroopCount</c>) as denominator.
/// </summary>
public sealed record RoleDistributionEntry(
    TroopRole Role,
    int Count,
    decimal Percentage);

/// <summary>
/// Combat-role distribution scoped strictly to <see cref="TroopKind.CombatTroop"/> entries.
/// All percentages use <see cref="Denominator"/> (<c>CombatTroopCount</c>) and evaluate to <c>0</c>
/// when <see cref="Denominator"/> is zero.
/// </summary>
public sealed record RoleDistributionSummary(
    int Denominator,
    RoleDistributionEntry Infantry,
    RoleDistributionEntry Archer,
    RoleDistributionEntry Crossbowman,
    RoleDistributionEntry Cavalry,
    RoleDistributionEntry HorseArcher,
    RoleDistributionEntry MountedCrossbowman,
    RoleDistributionEntry Special,
    RoleDistributionEntry Unknown,
    IReadOnlyList<RoleDistributionEntry> Entries)
{
    public int RangedCombatCount => Archer.Count + Crossbowman.Count + HorseArcher.Count + MountedCrossbowman.Count;
    public int MountedCombatCount => Cavalry.Count + HorseArcher.Count + MountedCrossbowman.Count;
}

/// <summary>
/// Single combat-tier bucket within <see cref="TierDistributionSummary"/>.
/// </summary>
public sealed record TierBucket(
    int Tier,
    int Count,
    decimal PercentageOfCombatTroops);

/// <summary>
/// Combat-troop tier distribution excluding heroes, templates, non-combat, obsolete, and unresolved entries.
/// Missing tiers are never converted to zero.
/// </summary>
public sealed record TierDistributionSummary(
    int CombatTroopDenominator,
    int KnownTierCombatTroopCount,
    int MissingTierCombatTroopCount,
    decimal? WeightedAverageCombatTier,
    decimal TierCoveragePercentage,
    IReadOnlyList<TierBucket> CountsByTier);

/// <summary>
/// Troop counts grouped by canonical culture identifier. Missing cultures on resolved troops
/// are represented explicitly with <see cref="CultureId"/> set to <see langword="null"/>.
/// </summary>
public sealed record CultureDistributionEntry(
    string? CultureId,
    string DisplayName,
    bool IsUnknownOrMissing,
    int TotalResolvedCount,
    int CombatTroopCount,
    decimal PercentageOfResolvedTroops,
    decimal PercentageOfCombatTroops);

/// <summary>
/// Overlapping (non-mutually-exclusive) static equipment capability counts for active combat troops.
/// A single troop may be counted in multiple categories (e.g., Mounted + Shield + Polearm).
/// </summary>
public sealed record EquipmentCapabilitySummary(
    int CombatTroopDenominator,
    int MountedCount,
    decimal MountedPercentage,
    int CamelMountedCount,
    decimal CamelMountedPercentage,
    int BowUsersCount,
    decimal BowUsersPercentage,
    int CrossbowUsersCount,
    decimal CrossbowUsersPercentage,
    int ShieldUsersCount,
    decimal ShieldUsersPercentage,
    int PolearmUsersCount,
    decimal PolearmUsersPercentage,
    int TwoHandedWeaponUsersCount,
    decimal TwoHandedWeaponUsersPercentage,
    int ThrowingWeaponUsersCount,
    decimal ThrowingWeaponUsersPercentage);

/// <summary>
/// Deterministically sorted per-troop summary entry ready for downstream UI or advisor presentation.
/// </summary>
public sealed record TroopBreakdownEntry(
    string StringId,
    string? LocalizedName,
    int Count,
    bool IsResolved,
    TroopKind? Kind,
    TroopRole? Role,
    string? CultureId,
    int? Tier);

/// <summary>
/// Complete immutable result produced by <see cref="Analysis.IArmyCompositionAnalyzer"/>.
/// </summary>
public sealed record ArmyCompositionReport(
    string GameVersion,
    string DatasetContentHashSha256,
    string LanguageCode,
    string? ProfileName,
    ArmyRosterTotals Totals,
    RoleDistributionSummary RoleDistribution,
    TierDistributionSummary TierDistribution,
    IReadOnlyList<CultureDistributionEntry> CultureDistribution,
    EquipmentCapabilitySummary CapabilityDistribution,
    IReadOnlyList<TroopBreakdownEntry> TroopBreakdown,
    IReadOnlyList<InputValidationError> InputValidationErrors,
    IReadOnlyList<DataQualityDiagnostic> DataQualityDiagnostics,
    IReadOnlyList<ProfileDiagnostic> ProfileDiagnostics)
{
    public bool IsInputValid => InputValidationErrors.Count == 0;
}
