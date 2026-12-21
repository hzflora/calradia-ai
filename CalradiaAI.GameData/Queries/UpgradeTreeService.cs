using System.Collections.ObjectModel;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Cycle-safe, deterministic upgrade-tree query engine operating on an <see cref="ITroopRepository"/>.
/// </summary>
public sealed class UpgradeTreeService : IUpgradeTreeService
{
    private static readonly IReadOnlyList<DirectUpgradeOption> EmptyDirectTargets = Array.AsReadOnly(Array.Empty<DirectUpgradeOption>());
    private static readonly IReadOnlyList<UpgradePath> EmptyPaths = Array.AsReadOnly(Array.Empty<UpgradePath>());
    private static readonly IReadOnlyList<ReachableTroopEntry> EmptyReachable = Array.AsReadOnly(Array.Empty<ReachableTroopEntry>());

    private readonly ITroopRepository _repository;

    public UpgradeTreeService(ITroopRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public DirectUpgradeResult GetDirectUpgrades(string? sourceStringId, string languageCode = "tr")
    {
        var normalizedSource = sourceStringId ?? string.Empty;
        var diagnostics = new List<DataDiagnostic>();

        var source = _repository.GetById(sourceStringId);
        if (source is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "SourceTroopNotFound",
                $"Source troop StringId '{normalizedSource}' was not found in repository.",
                EntityId: normalizedSource));
            return new DirectUpgradeResult(normalizedSource, false, EmptyDirectTargets, Array.AsReadOnly(diagnostics.ToArray()));
        }

        if (source.UpgradeTargets.Count == 0)
        {
            return new DirectUpgradeResult(source.StringId, true, EmptyDirectTargets, Array.AsReadOnly(diagnostics.ToArray()));
        }

        var options = new List<DirectUpgradeOption>(source.UpgradeTargets.Count);
        var seenTargets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in source.UpgradeTargets.OrderBy(u => u.TargetTroopId, StringComparer.Ordinal))
        {
            if (!seenTargets.Add(edge.TargetTroopId))
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "DuplicateUpgradeTargetReference",
                    $"Troop '{source.StringId}' contains duplicate direct upgrade edge to '{edge.TargetTroopId}'.",
                    source.SourceModule,
                    source.SourceFile,
                    source.StringId));
                continue;
            }

            var target = _repository.GetById(edge.TargetTroopId);
            if (target is null)
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "UnresolvedUpgradeTargetReference",
                    $"Troop '{source.StringId}' references unresolved upgrade target '{edge.TargetTroopId}'.",
                    source.SourceModule,
                    source.SourceFile,
                    source.StringId));

                options.Add(new DirectUpgradeOption(
                    TargetStringId: edge.TargetTroopId,
                    LocalizedName: edge.TargetTroopId,
                    TargetTier: null,
                    TargetRole: TroopRole.Unknown,
                    TargetKind: null,
                    RequiredItemCategory: edge.RequiredItemCategory,
                    IsResolved: false));
                continue;
            }

            var reqCategory = edge.RequiredItemCategory ?? target.UpgradeRequiresItemCategory;
            options.Add(new DirectUpgradeOption(
                TargetStringId: target.StringId,
                LocalizedName: _repository.GetLocalizedName(target.StringId, languageCode),
                TargetTier: target.DerivedBaseTier,
                TargetRole: target.TroopRole,
                TargetKind: target.TroopKind,
                RequiredItemCategory: reqCategory,
                IsResolved: true));
        }

        var ordered = options
            .OrderBy(o => o.LocalizedName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.TargetStringId, StringComparer.Ordinal)
            .ToArray();

        return new DirectUpgradeResult(
            source.StringId,
            true,
            Array.AsReadOnly(ordered),
            Array.AsReadOnly(diagnostics.ToArray()));
    }

    public UpgradePathQueryResult FindShortestPath(
        string? sourceStringId,
        string? targetStringId,
        UpgradeTraversalOptions? options = null)
    {
        var opts = options ?? new UpgradeTraversalOptions();
        opts.Validate();

        var srcKey = sourceStringId ?? string.Empty;
        var dstKey = targetStringId ?? string.Empty;
        var diagnostics = new List<DataDiagnostic>();

        var source = _repository.GetById(sourceStringId);
        var target = _repository.GetById(targetStringId);

        if (source is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "SourceTroopNotFound",
                $"Source troop StringId '{srcKey}' was not found in repository.",
                EntityId: srcKey));
        }

        if (target is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "TargetTroopNotFound",
                $"Target troop StringId '{dstKey}' was not found in repository.",
                EntityId: dstKey));
        }

        if (source is null || target is null)
        {
            return new UpgradePathQueryResult(
                srcKey, dstKey, source is not null, target is not null,
                EmptyPaths, false, false, false, Array.AsReadOnly(diagnostics.ToArray()));
        }

        if (string.Equals(source.StringId, target.StringId, StringComparison.Ordinal))
        {
            var selfPath = BuildPath(new[] { source }, Array.Empty<UpgradeTransition>(), opts.LanguageCode);
            return new UpgradePathQueryResult(
                source.StringId, target.StringId, true, true,
                Array.AsReadOnly(new[] { selfPath }), false, false, false, Array.AsReadOnly(diagnostics.ToArray()));
        }

        var cycleDetected = false;
        var depthLimitReached = false;
        var reportedUnresolved = new HashSet<string>(StringComparer.Ordinal);
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

        // BFS state: track per-branch ancestors to detect cycles cleanly while pruning globally visited nodes for shortest path
        var globallyVisited = new HashSet<string>(StringComparer.Ordinal) { source.StringId };
        var queue = new Queue<BfsState>();
        queue.Enqueue(new BfsState(
            source,
            new List<TroopDefinition> { source },
            new List<UpgradeTransition>(),
            new HashSet<string>(StringComparer.Ordinal) { source.StringId }));

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var depth = current.Transitions.Count;

            var orderedEdges = current.Troop.UpgradeTargets
                .OrderBy(e => e.TargetTroopId, StringComparer.Ordinal)
                .ToList();

            if (depth >= opts.MaxDepth)
            {
                if (orderedEdges.Count > 0)
                {
                    depthLimitReached = true;
                }
                continue;
            }

            foreach (var edge in orderedEdges)
            {
                if (current.BranchVisited.Contains(edge.TargetTroopId))
                {
                    cycleDetected = true;
                    var cycleKey = $"{current.Troop.StringId}->{edge.TargetTroopId}";
                    if (reportedCycles.Add(cycleKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UpgradeCycleDetected",
                            $"Cyclic upgrade transition detected: '{current.Troop.StringId}' -> '{edge.TargetTroopId}'.",
                            current.Troop.SourceModule,
                            current.Troop.SourceFile,
                            current.Troop.StringId));
                    }
                    continue;
                }

                var nextTroop = _repository.GetById(edge.TargetTroopId);
                if (nextTroop is null)
                {
                    var unresolvedKey = $"{current.Troop.StringId}->{edge.TargetTroopId}";
                    if (reportedUnresolved.Add(unresolvedKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UnresolvedUpgradeTargetReference",
                            $"Troop '{current.Troop.StringId}' references unresolved upgrade target '{edge.TargetTroopId}'.",
                            current.Troop.SourceModule,
                            current.Troop.SourceFile,
                            current.Troop.StringId));
                    }
                    continue;
                }

                var req = edge.RequiredItemCategory ?? nextTroop.UpgradeRequiresItemCategory;
                var nextTransition = new UpgradeTransition(current.Troop.StringId, nextTroop.StringId, req);

                var nextNodes = new List<TroopDefinition>(current.Nodes.Count + 1);
                nextNodes.AddRange(current.Nodes);
                nextNodes.Add(nextTroop);

                var nextTransitions = new List<UpgradeTransition>(current.Transitions.Count + 1);
                nextTransitions.AddRange(current.Transitions);
                nextTransitions.Add(nextTransition);

                if (string.Equals(nextTroop.StringId, target.StringId, StringComparison.Ordinal))
                {
                    var found = BuildPath(nextNodes, nextTransitions, opts.LanguageCode);
                    return new UpgradePathQueryResult(
                        source.StringId, target.StringId, true, true,
                        Array.AsReadOnly(new[] { found }),
                        cycleDetected, depthLimitReached, false,
                        Array.AsReadOnly(diagnostics.ToArray()));
                }

                if (globallyVisited.Add(nextTroop.StringId))
                {
                    var nextBranch = new HashSet<string>(current.BranchVisited, StringComparer.Ordinal) { nextTroop.StringId };
                    queue.Enqueue(new BfsState(nextTroop, nextNodes, nextTransitions, nextBranch));
                }
            }
        }

        return new UpgradePathQueryResult(
            source.StringId, target.StringId, true, true,
            EmptyPaths, cycleDetected, depthLimitReached, false,
            Array.AsReadOnly(diagnostics.ToArray()));
    }

    public UpgradePathQueryResult FindAllPaths(
        string? sourceStringId,
        string? targetStringId,
        UpgradeTraversalOptions? options = null)
    {
        var opts = options ?? new UpgradeTraversalOptions();
        opts.Validate();

        var srcKey = sourceStringId ?? string.Empty;
        var dstKey = targetStringId ?? string.Empty;
        var diagnostics = new List<DataDiagnostic>();

        var source = _repository.GetById(sourceStringId);
        var target = _repository.GetById(targetStringId);

        if (source is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "SourceTroopNotFound",
                $"Source troop StringId '{srcKey}' was not found in repository.",
                EntityId: srcKey));
        }

        if (target is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "TargetTroopNotFound",
                $"Target troop StringId '{dstKey}' was not found in repository.",
                EntityId: dstKey));
        }

        if (source is null || target is null)
        {
            return new UpgradePathQueryResult(
                srcKey, dstKey, source is not null, target is not null,
                EmptyPaths, false, false, false, Array.AsReadOnly(diagnostics.ToArray()));
        }

        var results = new List<UpgradePath>();
        var cycleDetected = false;
        var depthLimitReached = false;
        var resultLimitReached = false;
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);
        var reportedUnresolved = new HashSet<string>(StringComparer.Ordinal);

        var activeNodes = new List<TroopDefinition> { source };
        var activeTransitions = new List<UpgradeTransition>();
        var activeVisited = new HashSet<string>(StringComparer.Ordinal) { source.StringId };

        void Explore(TroopDefinition current)
        {
            if (string.Equals(current.StringId, target.StringId, StringComparison.Ordinal))
            {
                if (results.Count >= opts.MaxResults)
                {
                    resultLimitReached = true;
                    return;
                }

                results.Add(BuildPath(activeNodes, activeTransitions, opts.LanguageCode));
                return;
            }

            var orderedEdges = current.UpgradeTargets
                .OrderBy(e => e.TargetTroopId, StringComparer.Ordinal)
                .ToList();

            if (activeTransitions.Count >= opts.MaxDepth)
            {
                if (orderedEdges.Count > 0)
                {
                    depthLimitReached = true;
                }
                return;
            }

            foreach (var edge in orderedEdges)
            {
                if (resultLimitReached)
                {
                    return;
                }

                if (activeVisited.Contains(edge.TargetTroopId))
                {
                    cycleDetected = true;
                    var cycleKey = $"{current.StringId}->{edge.TargetTroopId}";
                    if (reportedCycles.Add(cycleKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UpgradeCycleDetected",
                            $"Cyclic upgrade transition detected: '{current.StringId}' -> '{edge.TargetTroopId}'.",
                            current.SourceModule,
                            current.SourceFile,
                            current.StringId));
                    }
                    continue;
                }

                var next = _repository.GetById(edge.TargetTroopId);
                if (next is null)
                {
                    var unresolvedKey = $"{current.StringId}->{edge.TargetTroopId}";
                    if (reportedUnresolved.Add(unresolvedKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UnresolvedUpgradeTargetReference",
                            $"Troop '{current.StringId}' references unresolved upgrade target '{edge.TargetTroopId}'.",
                            current.SourceModule,
                            current.SourceFile,
                            current.StringId));
                    }
                    continue;
                }

                var req = edge.RequiredItemCategory ?? next.UpgradeRequiresItemCategory;
                activeNodes.Add(next);
                activeTransitions.Add(new UpgradeTransition(current.StringId, next.StringId, req));
                activeVisited.Add(next.StringId);

                Explore(next);

                activeVisited.Remove(next.StringId);
                activeTransitions.RemoveAt(activeTransitions.Count - 1);
                activeNodes.RemoveAt(activeNodes.Count - 1);
            }
        }

        Explore(source);

        var orderedResults = results
            .OrderBy(p => p.StepCount)
            .ThenBy(p => string.Join("->", p.Nodes.Select(n => n.StringId)), StringComparer.Ordinal)
            .ToArray();

        return new UpgradePathQueryResult(
            source.StringId, target.StringId, true, true,
            Array.AsReadOnly(orderedResults),
            cycleDetected, depthLimitReached, resultLimitReached,
            Array.AsReadOnly(diagnostics.ToArray()));
    }

    public ReachableTroopsResult GetReachableTroops(
        string? sourceStringId,
        UpgradeTraversalOptions? options = null)
    {
        var opts = options ?? new UpgradeTraversalOptions();
        opts.Validate();

        var srcKey = sourceStringId ?? string.Empty;
        var diagnostics = new List<DataDiagnostic>();

        var source = _repository.GetById(sourceStringId);
        if (source is null)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "SourceTroopNotFound",
                $"Source troop StringId '{srcKey}' was not found in repository.",
                EntityId: srcKey));
            return new ReachableTroopsResult(srcKey, false, EmptyReachable, false, false, false, Array.AsReadOnly(diagnostics.ToArray()));
        }

        var reachable = new List<ReachableTroopEntry>();
        var cycleDetected = false;
        var depthLimitReached = false;
        var resultLimitReached = false;
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);
        var reportedUnresolved = new HashSet<string>(StringComparer.Ordinal);

        var globallyVisited = new HashSet<string>(StringComparer.Ordinal) { source.StringId };
        var queue = new Queue<BfsState>();
        queue.Enqueue(new BfsState(
            source,
            new List<TroopDefinition> { source },
            new List<UpgradeTransition>(),
            new HashSet<string>(StringComparer.Ordinal) { source.StringId }));

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var depth = current.Transitions.Count;

            var orderedEdges = current.Troop.UpgradeTargets
                .OrderBy(e => e.TargetTroopId, StringComparer.Ordinal)
                .ToList();

            if (depth >= opts.MaxDepth)
            {
                if (orderedEdges.Count > 0)
                {
                    depthLimitReached = true;
                }
                continue;
            }

            foreach (var edge in orderedEdges)
            {
                if (current.BranchVisited.Contains(edge.TargetTroopId))
                {
                    cycleDetected = true;
                    var cycleKey = $"{current.Troop.StringId}->{edge.TargetTroopId}";
                    if (reportedCycles.Add(cycleKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UpgradeCycleDetected",
                            $"Cyclic upgrade transition detected: '{current.Troop.StringId}' -> '{edge.TargetTroopId}'.",
                            current.Troop.SourceModule,
                            current.Troop.SourceFile,
                            current.Troop.StringId));
                    }
                    continue;
                }

                var nextTroop = _repository.GetById(edge.TargetTroopId);
                if (nextTroop is null)
                {
                    var unresolvedKey = $"{current.Troop.StringId}->{edge.TargetTroopId}";
                    if (reportedUnresolved.Add(unresolvedKey))
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UnresolvedUpgradeTargetReference",
                            $"Troop '{current.Troop.StringId}' references unresolved upgrade target '{edge.TargetTroopId}'.",
                            current.Troop.SourceModule,
                            current.Troop.SourceFile,
                            current.Troop.StringId));
                    }
                    continue;
                }

                if (!globallyVisited.Add(nextTroop.StringId))
                {
                    continue;
                }

                if (reachable.Count >= opts.MaxResults)
                {
                    resultLimitReached = true;
                    continue;
                }

                var req = edge.RequiredItemCategory ?? nextTroop.UpgradeRequiresItemCategory;
                var nextNodes = new List<TroopDefinition>(current.Nodes.Count + 1);
                nextNodes.AddRange(current.Nodes);
                nextNodes.Add(nextTroop);

                var nextTransitions = new List<UpgradeTransition>(current.Transitions.Count + 1);
                nextTransitions.AddRange(current.Transitions);
                nextTransitions.Add(new UpgradeTransition(current.Troop.StringId, nextTroop.StringId, req));

                var path = BuildPath(nextNodes, nextTransitions, opts.LanguageCode);
                reachable.Add(new ReachableTroopEntry(
                    Troop: path.Nodes[^1],
                    MinDepth: nextTransitions.Count,
                    ShortestPath: path));

                var nextBranch = new HashSet<string>(current.BranchVisited, StringComparer.Ordinal) { nextTroop.StringId };
                queue.Enqueue(new BfsState(nextTroop, nextNodes, nextTransitions, nextBranch));
            }
        }

        var ordered = reachable
            .OrderBy(r => r.MinDepth)
            .ThenBy(r => r.Troop.LocalizedName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Troop.StringId, StringComparer.Ordinal)
            .ToArray();

        return new ReachableTroopsResult(
            source.StringId,
            true,
            Array.AsReadOnly(ordered),
            cycleDetected,
            depthLimitReached,
            resultLimitReached,
            Array.AsReadOnly(diagnostics.ToArray()));
    }

    public IReadOnlyDictionary<string, int> AggregateRequirementsForQuantity(UpgradePath path, int soldierCount)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.GetRequirementsForQuantity(soldierCount);
    }

    private UpgradePath BuildPath(
        IReadOnlyList<TroopDefinition> nodes,
        IReadOnlyList<UpgradeTransition> transitions,
        string languageCode)
    {
        var summaries = nodes
            .Select(n => new UpgradeNodeSummary(
                StringId: n.StringId,
                LocalizedName: _repository.GetLocalizedName(n.StringId, languageCode),
                Tier: n.DerivedBaseTier,
                Role: n.TroopRole,
                Kind: n.TroopKind))
            .ToArray();

        var reqCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in transitions)
        {
            if (string.IsNullOrWhiteSpace(t.RequiredItemCategory))
            {
                continue;
            }

            reqCounts.TryGetValue(t.RequiredItemCategory, out var existing);
            reqCounts[t.RequiredItemCategory] = checked(existing + 1);
        }

        var orderedReqs = new Dictionary<string, int>(reqCounts.Count, StringComparer.Ordinal);
        foreach (var kv in reqCounts.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            orderedReqs[kv.Key] = kv.Value;
        }

        return new UpgradePath(
            Nodes: Array.AsReadOnly(summaries),
            Transitions: Array.AsReadOnly(transitions.ToArray()),
            PerSoldierItemCategoryRequirements: new ReadOnlyDictionary<string, int>(orderedReqs));
    }

    private sealed record BfsState(
        TroopDefinition Troop,
        List<TroopDefinition> Nodes,
        List<UpgradeTransition> Transitions,
        HashSet<string> BranchVisited);
}
