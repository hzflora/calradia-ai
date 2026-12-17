namespace CalradiaAI.Web.Models;

public static class ArmyAnalysisAvailability
{
    public const string Available = "available";
    public const string NoActiveCampaign = "noActiveCampaign";
    public const string NotIncludedInSchema = "notIncludedInSchema";
    public const string RosterUnavailable = "rosterUnavailable";
    public const string GameDataUnavailable = "gameDataUnavailable";
    public const string InvalidInput = "invalidInput";
}

public sealed record ArmyAnalysisResponse(
    int ContractVersion,
    string Availability,
    string AvailabilityMessageTr,
    bool HasActiveCampaign,
    int? SchemaVersion,
    string? SessionId,
    string? GameState,
    string? Source,
    DateTimeOffset? CapturedAtUtc,
    DateTimeOffset? ReceivedAtUtc,
    string ConnectionStatus,
    string DataFreshness,
    bool IsStale,
    bool IsDemo,
    bool IsPartial,
    ArmyAnalysisRosterContext RosterContext,
    ArmyAnalysisGameDataContext GameDataContext,
    ArmyAnalysisReportPresentation? Report);

public sealed record ArmyAnalysisRosterContext(
    string? CaptureStatus,
    int? CapturedTotalCount,
    int? CapturedWoundedCount,
    int? ParentTroopCount,
    int DistinctEntryCount,
    int? AnalyzedMemberCount,
    bool HasCaptureDiscrepancy,
    string? CaptureDiscrepancyMessageTr,
    IReadOnlyList<ArmyAnalysisDiagnosticCodeItem> CaptureDiagnostics);

public sealed record ArmyAnalysisDiagnosticCodeItem(
    string Code,
    string DescriptionTr);

public sealed record ArmyAnalysisGameDataContext(
    bool IsAvailable,
    string? StatusCode,
    string StatusMessageTr,
    string? GameDataVersion,
    string? ContentHashSha256);

public sealed record ArmyAnalysisProfileState(
    bool IsActive,
    string? ProfileName,
    string DescriptionTr);

public sealed record ArmyTotalsPresentation(
    int TotalReportedMembers,
    int CombatTroopCount,
    int HeroCount,
    int ResolvedCount,
    int UnresolvedCount,
    int TemplateCount,
    int NonCombatCount,
    int ObsoleteCount);

public sealed record ArmyRoleDistributionItem(
    string Role,
    string RoleLabelTr,
    int Count,
    decimal Percentage);

public sealed record ArmyRoleDistributionPresentation(
    int CombatDenominator,
    string DenominatorLabelTr,
    IReadOnlyList<ArmyRoleDistributionItem> Entries);

public sealed record ArmyTierBucketItem(
    int Tier,
    int Count,
    decimal PercentageOfCombatTroops);

public sealed record ArmyTierDistributionPresentation(
    int CombatTroopDenominator,
    int KnownTierCombatTroopCount,
    int MissingTierCombatTroopCount,
    decimal? WeightedAverageCombatTier,
    decimal TierCoveragePercentage,
    IReadOnlyList<ArmyTierBucketItem> CountsByTier);

public sealed record ArmyCultureDistributionItem(
    string? CultureId,
    string DisplayNameTr,
    bool IsUnknownOrMissing,
    int TotalResolvedCount,
    int CombatTroopCount,
    decimal PercentageOfResolvedMembers,
    decimal PercentageOfCombatTroops);

public sealed record ArmyCultureDistributionPresentation(
    int ResolvedDenominator,
    int CombatDenominator,
    string PrimaryDenominatorLabelTr,
    IReadOnlyList<ArmyCultureDistributionItem> Entries);

public sealed record ArmyCapabilityItem(
    string Key,
    string LabelTr,
    int Count,
    decimal Percentage);

public sealed record ArmyCapabilityDistributionPresentation(
    int CombatTroopDenominator,
    string OverlapNoticeTr,
    IReadOnlyList<ArmyCapabilityItem> Items);

public sealed record ArmyTroopBreakdownItem(
    string StringId,
    string DisplayName,
    int Count,
    bool IsResolved,
    string? Kind,
    string? KindLabelTr,
    string? Role,
    string? RoleLabelTr,
    string? CultureId,
    string? CultureDisplayNameTr,
    int? Tier);

public sealed record ArmyAnalysisDiagnosticItem(
    string Severity,
    string Code,
    string DescriptionTr,
    int AffectedCount,
    string? TroopStringId);

public sealed record ArmyAnalysisReportPresentation(
    string LanguageCode,
    ArmyAnalysisProfileState ProfileState,
    ArmyTotalsPresentation Totals,
    ArmyRoleDistributionPresentation RoleDistribution,
    ArmyTierDistributionPresentation TierDistribution,
    ArmyCultureDistributionPresentation CultureDistribution,
    ArmyCapabilityDistributionPresentation EquipmentCapabilities,
    IReadOnlyList<ArmyTroopBreakdownItem> TroopBreakdown,
    IReadOnlyList<ArmyAnalysisDiagnosticItem> Diagnostics,
    IReadOnlyList<ArmyAnalysisDiagnosticItem> InputValidationErrors);
