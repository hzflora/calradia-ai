namespace CalradiaAI.Advisor.Models;

public static class AdvisorContextConstants
{
    public const int ContractVersion = 1;
    public const int MaxQuestionLength = 1000;
    public const int MaxRequestBodyBytes = 8192;
    public const string LoopbackContextEndpoint = "http://127.0.0.1:5187/api/advisor/context";
}

public static class AdvisorDataFreshness
{
    public const string Live = "live";
    public const string Demo = "demo";
    public const string Stale = "stale";
    public const string Waiting = "waiting";
    public const string Disconnected = "disconnected";
}

public static class AdvisorSectionAvailability
{
    public const string Available = "available";
    public const string NoActiveCampaign = "noActiveCampaign";
    public const string NotIncludedInSchema = "notIncludedInSchema";
    public const string RosterUnavailable = "rosterUnavailable";
    public const string GameDataUnavailable = "gameDataUnavailable";
    public const string InvalidInput = "invalidInput";
}

public sealed record AdvisorContextRequest(string Question);

public sealed record AdvisorContextEnvelope(
    int ContractVersion,
    DateTimeOffset GeneratedAtUtc,
    AdvisorCampaignContext Campaign,
    AdvisorArmyAnalysisContext ArmyAnalysis,
    AdvisorHeroContext Heroes,
    AdvisorPrisonerContext Prisoners,
    AdvisorGameDataContext GameData,
    IReadOnlyList<AdvisorContextDiagnostic> Diagnostics,
    bool IsTruncated,
    IReadOnlyList<string> TruncationNotes,
    AdvisorSettlementContext? Settlement = null,
    AdvisorKingdomContext? Kingdom = null,
    AdvisorPartyUpgradeContext? PartyUpgrades = null,
    AdvisorPrisonerRecruitmentContext? PrisonerRecruitment = null,
    AdvisorBattleContext? Battle = null);

public sealed record AdvisorCampaignContext(
    bool HasActiveCampaign,
    int? SchemaVersion,
    string? SessionId,
    string? GameState,
    string? Source,
    string? PlayerName,
    string? ClanName,
    string? PlayerCulture,
    int? Gold,
    int? ParentTroopCount,
    DateTimeOffset? CapturedAtUtc,
    DateTimeOffset? ReceivedAtUtc,
    double? SnapshotAgeSeconds,
    string ConnectionStatus,
    string DataFreshness,
    bool IsDemo,
    bool IsStale,
    bool IsPartial,
    string StatusMessageTr);

public sealed record AdvisorArmyAnalysisContext(
    string Availability,
    string AvailabilityMessageTr,
    string? CaptureStatus,
    int? CapturedTotalCount,
    int? CapturedWoundedCount,
    int? AnalyzedMemberCount,
    bool HasCaptureDiscrepancy,
    string? CaptureDiscrepancyMessageTr,
    int? TotalReportedMembers,
    int? CombatTroopCount,
    int? HeroCount,
    int? ResolvedCount,
    int? UnresolvedCount,
    int? TemplateCount,
    int? NonCombatCount,
    int? ObsoleteCount,
    decimal? WeightedAverageCombatTier,
    int? MissingTierCombatTroopCount,
    decimal? TierCoveragePercentage,
    IReadOnlyList<AdvisorRoleMetric> RoleDistribution,
    IReadOnlyList<AdvisorTierMetric> TierDistribution,
    IReadOnlyList<AdvisorCultureMetric> CultureDistribution,
    IReadOnlyList<AdvisorCapabilityMetric> EquipmentCapabilities,
    string? CapabilityOverlapNoticeTr,
    IReadOnlyList<AdvisorContextDiagnostic> Diagnostics);

public sealed record AdvisorRoleMetric(
    string Role,
    string RoleLabelTr,
    int Count,
    decimal Percentage);

public sealed record AdvisorTierMetric(
    int Tier,
    int Count,
    decimal PercentageOfCombatTroops);

public sealed record AdvisorCultureMetric(
    string? CultureId,
    string DisplayNameTr,
    bool IsUnknownOrMissing,
    int TotalResolvedCount,
    int CombatTroopCount,
    decimal PercentageOfResolvedMembers,
    decimal PercentageOfCombatTroops);

public sealed record AdvisorCapabilityMetric(
    string Key,
    string LabelTr,
    int Count,
    decimal Percentage);

public sealed record AdvisorHeroContext(
    string Availability,
    int? TotalHeroCount,
    IReadOnlyList<AdvisorHeroEntry> Entries,
    bool IsTruncated,
    string StatusMessageTr);

public sealed record AdvisorHeroEntry(
    string StringId,
    string DisplayName,
    string? CultureId,
    string? CultureDisplayNameTr,
    bool IsCultureUnknownOrMissing,
    bool IsRuntimeNameResolved,
    int Count,
    int WoundedCount);

public sealed record AdvisorPrisonerContext(
    string Availability,
    string? CaptureStatus,
    int? CapturedTotalCount,
    int? DistinctPrisonerTypeCount,
    IReadOnlyList<AdvisorPrisonerHeroEntry> HeroPrisoners,
    bool IsTruncated,
    string StatusMessageTr);

public sealed record AdvisorPrisonerHeroEntry(
    string StringId,
    string DisplayName,
    string? CultureId,
    string? CultureDisplayNameTr,
    bool IsCultureUnknownOrMissing,
    int Count);

public sealed record AdvisorGameDataContext(
    bool IsAvailable,
    string? StatusCode,
    string StatusMessageTr,
    string? GameDataVersion,
    bool HasUpgradeIntent,
    bool HasAmbiguousMatches,
    IReadOnlyList<AdvisorStaticTroopFact> MatchedTroops,
    IReadOnlyList<AdvisorAmbiguousTroopMatch> AmbiguousMatches,
    IReadOnlyList<AdvisorUpgradeTreeSummary> UpgradeTrees,
    string StaticBoundaryNoticeTr,
    bool IsTruncated,
    IReadOnlyList<AdvisorMatchedCultureGroup>? MatchedCultures = null,
    IReadOnlyList<AdvisorEntityResolutionTrace>? EntityResolutions = null,
    string? NormalizedInterpretation = null);

public sealed record AdvisorEntityResolutionTrace(
    string RawExpression,
    string MatchKind,
    string EntityType,
    double Confidence,
    string? ResolvedStringId,
    string? ResolvedDisplayNameTr,
    IReadOnlyList<string> CandidateSummariesTr,
    string? ClarificationMessageTr);

public sealed record AdvisorMatchedCultureGroup(
    string CultureId,
    string CultureDisplayNameTr,
    string MatchedTerm,
    int TotalActiveCombatTroopCount,
    int IncludedTroopCount,
    bool IsTruncated,
    string NoticeTr);

public sealed record AdvisorStaticTroopFact(
    string StringId,
    string LocalizedName,
    string Kind,
    string KindLabelTr,
    string Role,
    string RoleLabelTr,
    string? CultureId,
    string? CultureDisplayNameTr,
    int? DerivedBaseTier,
    IReadOnlyList<string> CapabilitiesTr,
    IReadOnlyList<string> DirectUpgradeTargetIds,
    IReadOnlyList<string> DirectUpgradeTargetNames,
    bool IsInPlayerRegularRoster,
    int? PlayerRosterCount,
    int? PlayerRosterWoundedCount);

public sealed record AdvisorAmbiguousTroopMatch(
    string MatchedTerm,
    IReadOnlyList<AdvisorAmbiguousTroopCandidate> Candidates);

public sealed record AdvisorAmbiguousTroopCandidate(
    string StringId,
    string LocalizedName,
    string KindLabelTr,
    string RoleLabelTr,
    int? DerivedBaseTier);

public sealed record AdvisorUpgradeTreeSummary(
    string SourceStringId,
    string SourceName,
    IReadOnlyList<AdvisorDirectUpgradeOption> DirectUpgrades,
    AdvisorUpgradePathSummary? ShortestPath,
    int ReachableTroopCount,
    IReadOnlyList<AdvisorReachableTroopSummary> ReachableSample,
    IReadOnlyList<string> Diagnostics,
    bool IsTruncated);

public sealed record AdvisorDirectUpgradeOption(
    string TargetStringId,
    string TargetName,
    string TargetRoleLabelTr,
    int? TargetTier,
    string? RequiredItemCategory,
    bool IsResolved);

public sealed record AdvisorUpgradePathSummary(
    string TargetStringId,
    string TargetName,
    int StepCount,
    IReadOnlyList<string> NodeNames,
    IReadOnlyDictionary<string, int> PerSoldierItemCategoryRequirements);

public sealed record AdvisorReachableTroopSummary(
    string StringId,
    string Name,
    string RoleLabelTr,
    int? Tier,
    int MinDepth,
    IReadOnlyDictionary<string, int> PerSoldierItemCategoryRequirements);

public sealed record AdvisorContextDiagnostic(
    string Severity,
    string Code,
    string DescriptionTr);

public sealed record AdvisorSettlementContext(
    bool HasSettlementIntent,
    string ResolutionStatus,
    string? RawTargetExpression,
    string? CanonicalSettlementId,
    string? CanonicalSettlementName,
    string? SettlementType,
    bool ResolvedFromCurrentLocation,
    bool IsWorldContextAvailable,
    DateTimeOffset? SnapshotCapturedAtUtc,
    double? SnapshotAgeSeconds,
    bool IsSnapshotStale,
    string? OwnerClanName,
    string? OwnerFactionName,
    bool? IsAtWarWithPlayer,
    bool? IsPlayerOwned,
    int? GarrisonCount,
    int? GarrisonWoundedCount,
    float? GarrisonStrength,
    int? MilitiaCount,
    float? MilitiaStrength,
    int? StationedLordPartyCount,
    int? StationedLordTroopCount,
    float? StationedLordStrength,
    int? WallLevel,
    float? FoodStocks,
    bool? IsUnderSiege,
    int? SiegeAttackerCount,
    int? SiegeDefenderCount,
    float? SiegeAttackerStrength,
    float? SiegeDefenderStrength,
    int? AttackerSiegeEnginesCount,
    int? DefenderSiegeEnginesCount,
    int? PlayerTotalTroopCount,
    int? PlayerHealthyTroopCount,
    int? PlayerWoundedTroopCount,
    float? PlayerPartyStrength,
    string? PlayerFactionName,
    string? CurrentPlayerSettlementId,
    string? CurrentPlayerSettlementName,
    string? AttachedArmyName,
    int? AttachedArmyPartyCount,
    int? AttachedArmyTotalManCount,
    int? AttachedArmyHealthyManCount,
    float? AttachedArmyStrength,
    string RiskAssessmentCategory,
    string RiskAssessmentSummaryTr,
    IReadOnlyList<string> MissingFieldsTr,
    IReadOnlyList<string> AmbiguousCandidateNamesTr,
    string StatusMessageTr);

public sealed record AdvisorKingdomArmySummary(
    string? ArmyName,
    string? LeaderName,
    int PartyCount,
    int TotalManCount,
    int TotalHealthyMembers,
    float? TotalStrength,
    float? Cohesion,
    string? TargetName);

public sealed record AdvisorKingdomWarStance(
    int? PlayerSideCasualties,
    int? TargetSideCasualties,
    int? PlayerSideSuccessfulSieges,
    int? TargetSideSuccessfulSieges,
    int? DailyTributePaidByPlayer);

public sealed record AdvisorKingdomSummary(
    string KingdomId,
    string Name,
    string? InformalName,
    string? CultureId,
    string? LeaderName,
    string? RulingClanName,
    bool IsEliminated,
    bool IsPlayerKingdom,
    float? CurrentTotalStrength,
    int? ClanCount,
    int? ActiveLordPartyCount,
    int? ActiveLordPartyTroopCount,
    int? ActiveArmyCount,
    int? ActiveArmyTotalTroopCount,
    int? ActiveArmyTotalHealthyCount,
    float? ActiveArmyTotalStrength,
    IReadOnlyList<AdvisorKingdomArmySummary> Armies,
    int? TownCount,
    int? CastleCount,
    IReadOnlyList<string> SettlementNamesSample,
    IReadOnlyList<string> AtWarWithKingdomIds,
    IReadOnlyList<string> AtWarWithKingdomNames,
    int? AtWarWithMinorFactionCount,
    IReadOnlyList<string> AlliedKingdomIds,
    IReadOnlyList<string> AlliedKingdomNames,
    bool? IsAtWarWithPlayer,
    bool? IsAlliedWithPlayer,
    AdvisorKingdomWarStance? PlayerStance,
    IReadOnlyList<string> MissingFieldsTr);

public sealed record AdvisorKingdomContext(
    bool HasKingdomIntent,
    bool IsStrategicWarDecision,
    string ResolutionStatus,
    string? RawTargetExpression,
    bool IsKingdomDataAvailable,
    DateTimeOffset? SnapshotCapturedAtUtc,
    double? SnapshotAgeSeconds,
    bool IsSnapshotStale,
    string? PlayerKingdomId,
    string? PlayerKingdomName,
    bool? IsPlayerMercenary,
    bool? IsPlayerKingdomRuler,
    float? PlayerClanStrength,
    int? PlayerPartyTroopCount,
    int? PlayerPartyHealthyCount,
    float? PlayerPartyStrength,
    string? AttachedArmyName,
    int? AttachedArmyTotalManCount,
    float? AttachedArmyStrength,
    AdvisorKingdomSummary? PlayerKingdom,
    AdvisorKingdomSummary? TargetKingdom,
    IReadOnlyList<AdvisorKingdomSummary> RelevantKingdoms,
    IReadOnlyList<string> AmbiguousCandidateNamesTr,
    IReadOnlyList<string> MissingFieldsTr,
    string StatusMessageTr,
    string? TransparencySummaryTr = null);

public sealed record AdvisorPartyUpgradeTargetItem(
    string TargetStringId,
    string TargetNameTr,
    string TargetRoleLabelTr,
    int? TargetTier,
    int? RequiredXpPerTroop,
    int? RequiredGoldPerTroop,
    string? RequiredItemCategoryId,
    string? RequiredItemCategoryNameTr,
    int? AvailableRequiredItemCount,
    bool? HasRequiredItems,
    bool? HasRequiredPerks,
    string? RequiredPerkName,
    int? XpReadyCount,
    int? EligibleCount,
    string EligibilityState);

public sealed record AdvisorPartyUpgradeEntryItem(
    string TroopStringId,
    string TroopNameTr,
    string? CultureDisplayNameTr,
    int? Tier,
    string RoleLabelTr,
    int Count,
    int WoundedCount,
    int? CurrentXp,
    string EligibilityState,
    int? TotalEligibleCount,
    IReadOnlyList<AdvisorPartyUpgradeTargetItem> Targets);

public sealed record AdvisorPartyUpgradeContext(
    bool HasPartyUpgradeIntent,
    bool IsStrategicUpgradeRecommendation,
    bool IsAvailable,
    string CaptureStatus,
    int? PlayerGold,
    int TotalUpgradeReadyCount,
    IReadOnlyList<AdvisorPartyUpgradeEntryItem> EligibleEntries,
    IReadOnlyList<AdvisorPartyUpgradeEntryItem> IneligibleEntries,
    IReadOnlyList<string> CompositionPriorityHintsTr,
    IReadOnlyList<string> MissingFieldsTr,
    string StatusMessageTr,
    string? TransparencySummaryTr = null);

public sealed record AdvisorPrisonerRecruitmentItem(
    string TroopStringId,
    string DisplayNameTr,
    string? CultureDisplayNameTr,
    int? Tier,
    string RoleLabelTr,
    int Count,
    bool IsHero,
    string RecruitmentState,
    int? RecruitableNowCount,
    int? CurrentConformity,
    int? ConformityNeededPerPrisoner,
    float? ConformityGainPerHour,
    float? EstimatedHoursToNextRecruitable,
    int? MoraleEffectPerRecruit,
    string? RestrictionReasonTr);

public sealed record AdvisorPrisonerRecruitmentContext(
    bool HasPrisonerRecruitmentIntent,
    bool IsStrategicRecruitmentRecommendation,
    bool IsAvailable,
    string CaptureStatus,
    int? TotalPrisonerCount,
    int TotalRecruitableNowCount,
    IReadOnlyList<AdvisorPrisonerRecruitmentItem> RecruitableNowEntries,
    IReadOnlyList<AdvisorPrisonerRecruitmentItem> NotYetRecruitableEntries,
    IReadOnlyList<AdvisorPrisonerRecruitmentItem> RestrictedEntries,
    IReadOnlyList<AdvisorPrisonerRecruitmentItem> UnknownEntries,
    IReadOnlyList<string> CompositionRecommendationHintsTr,
    IReadOnlyList<string> MissingFieldsTr,
    string StatusMessageTr,
    string? TransparencySummaryTr = null);

public sealed record AdvisorBattleFormationSummary(
    string FormationClass,
    string FormationClassTr,
    int UnitCount,
    string? ArrangementOrder,
    string? MovementOrder,
    string? FiringOrder,
    float? ShieldRatio,
    float? FormationPower,
    float? CasualtyRatio,
    bool? IsUnderRangedAttack,
    bool? IsUnderCavalryCharge);

public sealed record AdvisorBattleSideSummary(
    string SideRole,
    string? CommanderName,
    string? FactionName,
    int? ParticipatingPartyCount,
    int? CampaignStartingHealthyCount,
    int? CampaignCurrentTroopCount,
    float? CampaignStrengthRatio,
    int? DeployedActiveCount,
    int? RemainingReinforcementsCount,
    bool? IsReinforcementEnabled,
    bool? IsSideDepleted,
    int? DeployedInfantryCount,
    int? DeployedRangedCount,
    int? DeployedCavalryCount,
    int? DeployedHorseArcherCount,
    int? DeployedOtherCount,
    int? KilledCount,
    int? WoundedCount,
    int? RoutedCount,
    int? TotalCasualtiesCount,
    IReadOnlyList<AdvisorBattleFormationSummary> Formations);

public sealed record AdvisorBattleContext(
    bool HasBattleIntent,
    bool IsStrategicBattleQuestion,
    bool IsActiveBattle,
    string CaptureStatus,
    string? BattleId,
    DateTimeOffset? SnapshotCapturedAtUtc,
    double? SnapshotAgeSeconds,
    bool IsSnapshotStale,
    string? MissionMode,
    string? BattleType,
    string? SceneName,
    string? TerrainType,
    string? SettlementName,
    string PlayerSide,
    int? BattleSize,
    bool? IsDeploymentOver,
    float? MissionTimeSeconds,
    AdvisorBattleSideSummary? FriendlySide,
    AdvisorBattleSideSummary? EnemySide,
    IReadOnlyList<string> MissingFieldsTr,
    string StatusMessageTr,
    string? TransparencySummaryTr = null);
