using System.Collections.ObjectModel;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Configurable limits and language preferences for upgrade-tree traversal.
/// </summary>
public sealed record UpgradeTraversalOptions(
    int MaxDepth = 10,
    int MaxResults = 256,
    string LanguageCode = "tr")
{
    public void Validate()
    {
        if (MaxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDepth), "MaxDepth cannot be negative.");
        }

        if (MaxResults < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxResults), "MaxResults must be at least 1.");
        }
    }
}

/// <summary>
/// A single direct upgrade edge originating from a troop definition.
/// </summary>
public sealed record DirectUpgradeOption(
    string TargetStringId,
    string LocalizedName,
    int? TargetTier,
    TroopRole TargetRole,
    TroopKind? TargetKind,
    string? RequiredItemCategory,
    bool IsResolved);

/// <summary>
/// Result of querying direct upgrade targets for a source troop.
/// </summary>
public sealed record DirectUpgradeResult(
    string SourceStringId,
    bool SourceExists,
    IReadOnlyList<DirectUpgradeOption> Targets,
    IReadOnlyList<DataDiagnostic> Diagnostics);

/// <summary>
/// Compact immutable summary of a troop node along an upgrade path.
/// </summary>
public sealed record UpgradeNodeSummary(
    string StringId,
    string LocalizedName,
    int? Tier,
    TroopRole Role,
    TroopKind Kind);

/// <summary>
/// A directed single-step upgrade transition along a path, preserving its static item category requirement.
/// </summary>
public sealed record UpgradeTransition(
    string FromStringId,
    string ToStringId,
    string? RequiredItemCategory);

/// <summary>
/// A deterministic upgrade path from a source troop to a destination troop.
/// <see cref="PerSoldierItemCategoryRequirements"/> aggregates static item-category requirements
/// along the transitions for a single soldier (keeping e.g. <c>horse</c> and <c>war_horse</c> distinct).
/// Runtime-calculated XP, gold, perk, and wage costs are intentionally excluded.
/// </summary>
public sealed record UpgradePath(
    IReadOnlyList<UpgradeNodeSummary> Nodes,
    IReadOnlyList<UpgradeTransition> Transitions,
    IReadOnlyDictionary<string, int> PerSoldierItemCategoryRequirements)
{
    public int StepCount => Transitions.Count;

    /// <summary>
    /// Multiplies per-soldier static category requirements by <paramref name="soldierCount"/> using checked arithmetic.
    /// </summary>
    public IReadOnlyDictionary<string, int> GetRequirementsForQuantity(int soldierCount)
    {
        if (soldierCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(soldierCount), "Soldier quantity cannot be negative.");
        }

        if (soldierCount == 0 || PerSoldierItemCategoryRequirements.Count == 0)
        {
            return new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(StringComparer.Ordinal));
        }

        var scaled = new Dictionary<string, int>(PerSoldierItemCategoryRequirements.Count, StringComparer.Ordinal);
        foreach (var kv in PerSoldierItemCategoryRequirements.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            scaled[kv.Key] = checked(kv.Value * soldierCount);
        }

        return new ReadOnlyDictionary<string, int>(scaled);
    }
}

/// <summary>
/// Result of shortest-path or full-path upgrade queries between two troops.
/// </summary>
public sealed record UpgradePathQueryResult(
    string SourceStringId,
    string TargetStringId,
    bool SourceExists,
    bool TargetExists,
    IReadOnlyList<UpgradePath> Paths,
    bool CycleDetected,
    bool DepthLimitReached,
    bool ResultLimitReached,
    IReadOnlyList<DataDiagnostic> Diagnostics)
{
    public bool PathFound => Paths.Count > 0;
}

/// <summary>
/// A troop reachable from a source troop together with its minimum upgrade step depth and shortest path.
/// </summary>
public sealed record ReachableTroopEntry(
    UpgradeNodeSummary Troop,
    int MinDepth,
    UpgradePath ShortestPath);

/// <summary>
/// Result of enumerating all troops reachable from a source troop within a maximum depth.
/// </summary>
public sealed record ReachableTroopsResult(
    string SourceStringId,
    bool SourceExists,
    IReadOnlyList<ReachableTroopEntry> ReachableTroops,
    bool CycleDetected,
    bool DepthLimitReached,
    bool ResultLimitReached,
    IReadOnlyList<DataDiagnostic> Diagnostics);
