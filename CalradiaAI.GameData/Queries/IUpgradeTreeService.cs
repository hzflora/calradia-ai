namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Deterministic static upgrade-tree query service backed by <see cref="ITroopRepository"/>.
/// Supports direct upgrades, BFS shortest paths, cycle-safe all-path enumeration,
/// reachable-troop discovery, and static item-category requirement aggregation.
/// </summary>
public interface IUpgradeTreeService
{
    /// <summary>
    /// Returns direct upgrade targets for <paramref name="sourceStringId"/>.
    /// </summary>
    DirectUpgradeResult GetDirectUpgrades(string? sourceStringId, string languageCode = "tr");

    /// <summary>
    /// Finds a deterministic shortest upgrade path (minimum transitions) from
    /// <paramref name="sourceStringId"/> to <paramref name="targetStringId"/> using BFS.
    /// </summary>
    UpgradePathQueryResult FindShortestPath(
        string? sourceStringId,
        string? targetStringId,
        UpgradeTraversalOptions? options = null);

    /// <summary>
    /// Enumerates all cycle-free upgrade paths from <paramref name="sourceStringId"/> to
    /// <paramref name="targetStringId"/> subject to depth and result limits.
    /// </summary>
    UpgradePathQueryResult FindAllPaths(
        string? sourceStringId,
        string? targetStringId,
        UpgradeTraversalOptions? options = null);

    /// <summary>
    /// Finds all distinct troops reachable from <paramref name="sourceStringId"/> within
    /// <see cref="UpgradeTraversalOptions.MaxDepth"/> transitions using BFS.
    /// </summary>
    ReachableTroopsResult GetReachableTroops(
        string? sourceStringId,
        UpgradeTraversalOptions? options = null);

    /// <summary>
    /// Scales a path's per-soldier static item-category requirements by <paramref name="soldierCount"/>
    /// using checked arithmetic.
    /// </summary>
    IReadOnlyDictionary<string, int> AggregateRequirementsForQuantity(UpgradePath path, int soldierCount);
}
