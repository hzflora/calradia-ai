using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Intelligence.Models;

namespace CalradiaAI.Intelligence.Analysis;

/// <summary>
/// Deterministic army-composition analyzer backed by an indexed <see cref="ITroopRepository"/>.
/// </summary>
public sealed class PartyCompositionAnalyzer : IArmyCompositionAnalyzer
{
    private const string MissingCultureDisplayName = "Unknown / Missing";
    private readonly ITroopRepository _repository;

    public PartyCompositionAnalyzer(ITroopRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public ArmyCompositionReport Analyze(
        IReadOnlyList<PartyRosterEntry>? entries,
        ArmyCompositionProfile? profile = null,
        string languageCode = "tr") =>
        Analyze(new ArmyAnalysisRequest(entries, profile, languageCode));

    public ArmyCompositionReport Analyze(ArmyAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        request.Profile?.Validate();

        var languageCode = string.IsNullOrWhiteSpace(request.LanguageCode)
            ? "tr"
            : request.LanguageCode.Trim().ToLowerInvariant();

        var validationErrors = new List<InputValidationError>();
        var dataQualityDiagnostics = new List<DataQualityDiagnostic>();
        var profileDiagnostics = new List<ProfileDiagnostic>();

        // 1. Validate & aggregate duplicate canonical StringIds with checked arithmetic.
        // Separate runtime Hero entries from non-Hero entries sharing the same StringId so
        // mixed inputs never silently contaminate one another.
        var aggregatedBuckets = new Dictionary<AggregationKey, AggregatedEntry>(AggregationKeyComparer.Instance);
        var seenStringIdModes = new Dictionary<string, (bool HasHero, bool HasNonHero)>(StringComparer.Ordinal);
        if (request.Entries is null)
        {
            validationErrors.Add(new InputValidationError(
                Code: "NullRosterEntries",
                Message: "Roster entries collection cannot be null."));
        }
        else
        {
            for (var i = 0; i < request.Entries.Count; i++)
            {
                var entry = request.Entries[i];
                if (entry is null)
                {
                    validationErrors.Add(new InputValidationError(
                        Code: "NullRosterEntry",
                        Message: $"Roster entry at index {i} is null.",
                        EntryIndex: i));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.TroopStringId))
                {
                    validationErrors.Add(new InputValidationError(
                        Code: "EmptyTroopStringId",
                        Message: $"Roster entry at index {i} has a null or empty TroopStringId.",
                        EntryIndex: i,
                        TroopStringId: entry.TroopStringId));
                    continue;
                }

                if (entry.Count < 0)
                {
                    validationErrors.Add(new InputValidationError(
                        Code: "NegativeTroopCount",
                        Message: $"Roster entry '{entry.TroopStringId}' at index {i} has negative count {entry.Count}.",
                        EntryIndex: i,
                        TroopStringId: entry.TroopStringId));
                    continue;
                }

                if (entry.Count == 0)
                {
                    // Valid zero-count entry must not inflate totals or breakdown
                    continue;
                }

                var id = entry.TroopStringId;
                var isRuntimeHero = entry.IsRuntimeHero;
                var normalizedName = isRuntimeHero ? NormalizeOptionalText(entry.RuntimeDisplayName) : null;
                var normalizedCulture = isRuntimeHero ? NormalizeOptionalText(entry.RuntimeCultureId) : null;

                seenStringIdModes.TryGetValue(id, out var mode);
                seenStringIdModes[id] = (mode.HasHero || isRuntimeHero, mode.HasNonHero || !isRuntimeHero);

                var key = new AggregationKey(id, isRuntimeHero);
                if (aggregatedBuckets.TryGetValue(key, out var existing))
                {
                    int mergedCount;
                    try
                    {
                        mergedCount = checked(existing.Count + entry.Count);
                    }
                    catch (OverflowException)
                    {
                        validationErrors.Add(new InputValidationError(
                            Code: "TroopCountOverflow",
                            Message: $"Aggregating duplicate roster entries for '{id}' exceeded Int32.MaxValue.",
                            EntryIndex: i,
                            TroopStringId: id));
                        continue;
                    }

                    var mergedName = existing.RuntimeDisplayName;
                    var mergedCulture = existing.RuntimeCultureId;
                    var hasNameConflict = existing.HasNameConflict;
                    var hasCultureConflict = existing.HasCultureConflict;

                    if (isRuntimeHero)
                    {
                        if (!hasNameConflict)
                        {
                            if (existing.RuntimeDisplayName is not null &&
                                normalizedName is not null &&
                                !string.Equals(existing.RuntimeDisplayName, normalizedName, StringComparison.Ordinal))
                            {
                                hasNameConflict = true;
                                mergedName = null;
                            }
                            else if (existing.RuntimeDisplayName is null && normalizedName is not null)
                            {
                                mergedName = normalizedName;
                            }
                        }

                        if (!hasCultureConflict)
                        {
                            if (existing.RuntimeCultureId is not null &&
                                normalizedCulture is not null &&
                                !string.Equals(existing.RuntimeCultureId, normalizedCulture, StringComparison.Ordinal))
                            {
                                hasCultureConflict = true;
                                mergedCulture = null;
                            }
                            else if (existing.RuntimeCultureId is null && normalizedCulture is not null)
                            {
                                mergedCulture = normalizedCulture;
                            }
                        }
                    }

                    aggregatedBuckets[key] = new AggregatedEntry(
                        Count: mergedCount,
                        RuntimeDisplayName: mergedName,
                        RuntimeCultureId: mergedCulture,
                        HasNameConflict: hasNameConflict,
                        HasCultureConflict: hasCultureConflict);
                }
                else
                {
                    aggregatedBuckets[key] = new AggregatedEntry(
                        Count: entry.Count,
                        RuntimeDisplayName: normalizedName,
                        RuntimeCultureId: normalizedCulture,
                        HasNameConflict: false,
                        HasCultureConflict: false);
                }
            }
        }

        // Record explicit diagnostics when mixed runtime Hero and non-Hero entries share a StringId.
        foreach (var mixedId in seenStringIdModes
                     .Where(kv => kv.Value.HasHero && kv.Value.HasNonHero)
                     .Select(kv => kv.Key)
                     .OrderBy(id => id, StringComparer.Ordinal))
        {
            var heroBucketCount = aggregatedBuckets.TryGetValue(new AggregationKey(mixedId, true), out var hb) ? hb.Count : 0;
            var nonHeroBucketCount = aggregatedBuckets.TryGetValue(new AggregationKey(mixedId, false), out var nhb) ? nhb.Count : 0;
            var affected = TryCheckedAdd(ref heroBucketCount, nonHeroBucketCount) ? heroBucketCount : int.MaxValue;
            dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                Severity: AnalysisDiagnosticSeverity.Warning,
                Code: "MixedRuntimeHeroAndNonHeroStringId",
                Message: $"Troop StringId '{mixedId}' appeared as both a runtime Hero and a non-Hero entry; buckets were kept separate to avoid metadata contamination.",
                AffectedCount: affected,
                TroopStringId: mixedId));
        }

        // 2. Accumulate totals, distributions, and breakdowns with checked arithmetic
        var totalReported = 0;
        var resolvedCount = 0;
        var unresolvedCount = 0;
        var combatCount = 0;
        var heroCount = 0;
        var templateCount = 0;
        var nonCombatCount = 0;
        var obsoleteCount = 0;

        var roleCounts = new Dictionary<TroopRole, int>
        {
            [TroopRole.Infantry] = 0,
            [TroopRole.Archer] = 0,
            [TroopRole.Crossbowman] = 0,
            [TroopRole.Cavalry] = 0,
            [TroopRole.HorseArcher] = 0,
            [TroopRole.MountedCrossbowman] = 0,
            [TroopRole.Special] = 0,
            [TroopRole.Unknown] = 0
        };

        var tierCounts = new Dictionary<int, int>();
        var knownTierCombatCount = 0;
        var missingTierCombatCount = 0;
        long weightedTierSum = 0;

        var cultureTotals = new Dictionary<string, (int Resolved, int Combat)>(StringComparer.Ordinal);
        var missingCultureResolved = 0;
        var missingCultureCombat = 0;

        var mountedCount = 0;
        var camelMountedCount = 0;
        var bowCount = 0;
        var crossbowCount = 0;
        var shieldCount = 0;
        var polearmCount = 0;
        var twoHandedCount = 0;
        var throwingCount = 0;

        var breakdown = new List<TroopBreakdownEntry>(aggregatedBuckets.Count);

        foreach (var pair in aggregatedBuckets
                     .OrderBy(kv => kv.Key.TroopStringId, StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key.IsRuntimeHero ? 0 : 1))
        {
            var stringId = pair.Key.TroopStringId;
            var isRuntimeHero = pair.Key.IsRuntimeHero;
            var bucket = pair.Value;
            var count = bucket.Count;

            if (!TryCheckedAdd(ref totalReported, count))
            {
                validationErrors.Add(new InputValidationError(
                    Code: "RosterTotalOverflow",
                    Message: $"Total reported roster count exceeded Int32.MaxValue while adding '{stringId}' (count={count}).",
                    TroopStringId: stringId));
                continue;
            }

            if (isRuntimeHero)
            {
                // Runtime Heroes are always resolved as Heroes regardless of static GameData presence,
                // never enter combat role/tier/capability denominators, and strictly use RuntimeCultureId
                // with zero fallback to static GameData Hero culture.
                resolvedCount = checked(resolvedCount + count);
                heroCount = checked(heroCount + count);

                if (bucket.HasNameConflict)
                {
                    dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                        Severity: AnalysisDiagnosticSeverity.Warning,
                        Code: "RuntimeHeroNameConflict",
                        Message: $"Duplicate runtime Hero entries for '{stringId}' had conflicting runtime display names; fell back deterministically without selecting an arbitrary name.",
                        AffectedCount: count,
                        TroopStringId: stringId));
                }

                if (bucket.HasCultureConflict)
                {
                    dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                        Severity: AnalysisDiagnosticSeverity.Warning,
                        Code: "RuntimeHeroCultureConflict",
                        Message: $"Duplicate runtime Hero entries for '{stringId}' had conflicting runtime culture IDs; culture marked unknown/missing without falling back to static GameData.",
                        AffectedCount: count,
                        TroopStringId: stringId));
                }

                var staticHero = _repository.GetById(stringId);
                string resolvedHeroName;
                if (!string.IsNullOrWhiteSpace(bucket.RuntimeDisplayName))
                {
                    resolvedHeroName = bucket.RuntimeDisplayName;
                }
                else if (staticHero is not null)
                {
                    resolvedHeroName = _repository.GetLocalizedName(staticHero.StringId, languageCode);
                }
                else
                {
                    resolvedHeroName = stringId;
                }

                var heroCultureId = bucket.RuntimeCultureId;
                if (string.IsNullOrWhiteSpace(heroCultureId))
                {
                    missingCultureResolved = checked(missingCultureResolved + count);
                    if (!bucket.HasCultureConflict)
                    {
                        dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                            Severity: AnalysisDiagnosticSeverity.Info,
                            Code: "MissingRuntimeHeroCulture",
                            Message: $"Runtime Hero '{stringId}' (count={count}) had no runtime culture ID and was placed in the unknown/missing culture bucket without static fallback.",
                            AffectedCount: count,
                            TroopStringId: stringId));
                    }
                }
                else
                {
                    cultureTotals.TryGetValue(heroCultureId, out var cur);
                    cultureTotals[heroCultureId] = (
                        checked(cur.Resolved + count),
                        cur.Combat);
                }

                breakdown.Add(new TroopBreakdownEntry(
                    StringId: stringId,
                    LocalizedName: resolvedHeroName,
                    Count: count,
                    IsResolved: true,
                    Kind: TroopKind.Hero,
                    Role: TroopRole.Special,
                    CultureId: heroCultureId,
                    Tier: null));
                continue;
            }

            var troop = _repository.GetById(stringId);
            if (troop is null)
            {
                unresolvedCount = checked(unresolvedCount + count);
                dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                    Severity: AnalysisDiagnosticSeverity.Warning,
                    Code: "UnresolvedTroopId",
                    Message: $"Troop StringId '{stringId}' (count={count}) was not found in the loaded GameData repository and was excluded from combat totals.",
                    AffectedCount: count,
                    TroopStringId: stringId));

                breakdown.Add(new TroopBreakdownEntry(
                    StringId: stringId,
                    LocalizedName: null,
                    Count: count,
                    IsResolved: false,
                    Kind: null,
                    Role: null,
                    CultureId: null,
                    Tier: null));
                continue;
            }

            resolvedCount = checked(resolvedCount + count);
            var localizedName = _repository.GetLocalizedName(troop.StringId, languageCode);

            switch (troop.TroopKind)
            {
                case TroopKind.CombatTroop:
                    combatCount = checked(combatCount + count);
                    roleCounts[troop.TroopRole] = checked(roleCounts[troop.TroopRole] + count);

                    if (troop.TroopRole == TroopRole.Unknown)
                    {
                        dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                            Severity: AnalysisDiagnosticSeverity.Warning,
                            Code: "UnknownCombatRole",
                            Message: $"Combat troop '{troop.StringId}' (count={count}) has TroopRole.Unknown.",
                            AffectedCount: count,
                            TroopStringId: troop.StringId));
                    }

                    if (troop.DerivedBaseTier.HasValue)
                    {
                        var tier = troop.DerivedBaseTier.Value;
                        knownTierCombatCount = checked(knownTierCombatCount + count);
                        tierCounts.TryGetValue(tier, out var existingTierCount);
                        tierCounts[tier] = checked(existingTierCount + count);
                        weightedTierSum = checked(weightedTierSum + ((long)tier * count));
                    }
                    else
                    {
                        missingTierCombatCount = checked(missingTierCombatCount + count);
                        dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                            Severity: AnalysisDiagnosticSeverity.Warning,
                            Code: "MissingCombatTroopTier",
                            Message: $"Combat troop '{troop.StringId}' (count={count}) has no DerivedBaseTier and was excluded from the weighted average tier.",
                            AffectedCount: count,
                            TroopStringId: troop.StringId));
                    }

                    var caps = troop.Capabilities;
                    if (caps.HasMount)
                    {
                        mountedCount = checked(mountedCount + count);
                        if (string.Equals(caps.MountKind, "Camel", StringComparison.OrdinalIgnoreCase))
                        {
                            camelMountedCount = checked(camelMountedCount + count);
                        }
                    }
                    if (caps.HasBow) bowCount = checked(bowCount + count);
                    if (caps.HasCrossbow) crossbowCount = checked(crossbowCount + count);
                    if (caps.HasShield) shieldCount = checked(shieldCount + count);
                    if (caps.HasPolearm) polearmCount = checked(polearmCount + count);
                    if (caps.HasTwoHandedWeapon) twoHandedCount = checked(twoHandedCount + count);
                    if (caps.HasThrowingWeapon) throwingCount = checked(throwingCount + count);
                    break;

                case TroopKind.Hero:
                    heroCount = checked(heroCount + count);
                    break;

                case TroopKind.Template:
                    templateCount = checked(templateCount + count);
                    dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                        Severity: AnalysisDiagnosticSeverity.Warning,
                        Code: "TemplateCharacterInRoster",
                        Message: $"Template character '{troop.StringId}' (count={count}) appeared in roster and was excluded from combat totals.",
                        AffectedCount: count,
                        TroopStringId: troop.StringId));
                    break;

                case TroopKind.NonCombat:
                    nonCombatCount = checked(nonCombatCount + count);
                    dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                        Severity: AnalysisDiagnosticSeverity.Info,
                        Code: "NonCombatCharacterInRoster",
                        Message: $"Non-combat character '{troop.StringId}' (count={count}) appeared in roster and was excluded from combat totals.",
                        AffectedCount: count,
                        TroopStringId: troop.StringId));
                    break;

                case TroopKind.Obsolete:
                    obsoleteCount = checked(obsoleteCount + count);
                    dataQualityDiagnostics.Add(new DataQualityDiagnostic(
                        Severity: AnalysisDiagnosticSeverity.Warning,
                        Code: "ObsoleteCharacterInRoster",
                        Message: $"Obsolete character '{troop.StringId}' (count={count}) appeared in roster and was excluded from combat totals.",
                        AffectedCount: count,
                        TroopStringId: troop.StringId));
                    break;
            }

            // Culture accumulation (all resolved troops + combat subset)
            var combatIncrement = troop.TroopKind == TroopKind.CombatTroop ? count : 0;
            if (string.IsNullOrWhiteSpace(troop.CultureId))
            {
                missingCultureResolved = checked(missingCultureResolved + count);
                missingCultureCombat = checked(missingCultureCombat + combatIncrement);
            }
            else
            {
                cultureTotals.TryGetValue(troop.CultureId, out var cur);
                cultureTotals[troop.CultureId] = (
                    checked(cur.Resolved + count),
                    checked(cur.Combat + combatIncrement));
            }

            breakdown.Add(new TroopBreakdownEntry(
                StringId: troop.StringId,
                LocalizedName: localizedName,
                Count: count,
                IsResolved: true,
                Kind: troop.TroopKind,
                Role: troop.TroopRole,
                CultureId: troop.CultureId,
                Tier: troop.DerivedBaseTier));
        }

        // 3. Build immutable summaries
        var totals = new ArmyRosterTotals(
            TotalReportedRosterCount: totalReported,
            ResolvedTroopCount: resolvedCount,
            UnresolvedTroopCount: unresolvedCount,
            CombatTroopCount: combatCount,
            HeroCount: heroCount,
            TemplateCount: templateCount,
            NonCombatCount: nonCombatCount,
            ObsoleteCount: obsoleteCount);

        var roleInfantry = MakeRoleEntry(TroopRole.Infantry, roleCounts[TroopRole.Infantry], combatCount);
        var roleArcher = MakeRoleEntry(TroopRole.Archer, roleCounts[TroopRole.Archer], combatCount);
        var roleCrossbow = MakeRoleEntry(TroopRole.Crossbowman, roleCounts[TroopRole.Crossbowman], combatCount);
        var roleCavalry = MakeRoleEntry(TroopRole.Cavalry, roleCounts[TroopRole.Cavalry], combatCount);
        var roleHorseArcher = MakeRoleEntry(TroopRole.HorseArcher, roleCounts[TroopRole.HorseArcher], combatCount);
        var roleMountedXbow = MakeRoleEntry(TroopRole.MountedCrossbowman, roleCounts[TroopRole.MountedCrossbowman], combatCount);
        var roleSpecial = MakeRoleEntry(TroopRole.Special, roleCounts[TroopRole.Special], combatCount);
        var roleUnknown = MakeRoleEntry(TroopRole.Unknown, roleCounts[TroopRole.Unknown], combatCount);

        var roleEntries = Array.AsReadOnly(new[]
        {
            roleInfantry,
            roleArcher,
            roleCrossbow,
            roleCavalry,
            roleHorseArcher,
            roleMountedXbow,
            roleSpecial,
            roleUnknown
        });

        var roleSummary = new RoleDistributionSummary(
            Denominator: combatCount,
            Infantry: roleInfantry,
            Archer: roleArcher,
            Crossbowman: roleCrossbow,
            Cavalry: roleCavalry,
            HorseArcher: roleHorseArcher,
            MountedCrossbowman: roleMountedXbow,
            Special: roleSpecial,
            Unknown: roleUnknown,
            Entries: roleEntries);

        var tierBuckets = tierCounts
            .OrderBy(kv => kv.Key)
            .Select(kv => new TierBucket(
                Tier: kv.Key,
                Count: kv.Value,
                PercentageOfCombatTroops: ComputePercentage(kv.Value, combatCount)))
            .ToArray();

        decimal? weightedAverageTier = knownTierCombatCount > 0
            ? Math.Round((decimal)weightedTierSum / knownTierCombatCount, 2, MidpointRounding.AwayFromZero)
            : null;

        var tierSummary = new TierDistributionSummary(
            CombatTroopDenominator: combatCount,
            KnownTierCombatTroopCount: knownTierCombatCount,
            MissingTierCombatTroopCount: missingTierCombatCount,
            WeightedAverageCombatTier: weightedAverageTier,
            TierCoveragePercentage: ComputePercentage(knownTierCombatCount, combatCount),
            CountsByTier: Array.AsReadOnly(tierBuckets));

        var cultureEntriesList = new List<CultureDistributionEntry>(cultureTotals.Count + (missingCultureResolved > 0 ? 1 : 0));
        foreach (var kv in cultureTotals)
        {
            var cultureDef = _repository.GetCultureById(kv.Key);
            var displayName = cultureDef is not null && !string.IsNullOrWhiteSpace(cultureDef.FallbackNameEn)
                ? cultureDef.FallbackNameEn
                : kv.Key;

            cultureEntriesList.Add(new CultureDistributionEntry(
                CultureId: kv.Key,
                DisplayName: displayName,
                IsUnknownOrMissing: cultureDef is null,
                TotalResolvedCount: kv.Value.Resolved,
                CombatTroopCount: kv.Value.Combat,
                PercentageOfResolvedTroops: ComputePercentage(kv.Value.Resolved, resolvedCount),
                PercentageOfCombatTroops: ComputePercentage(kv.Value.Combat, combatCount)));
        }

        if (missingCultureResolved > 0)
        {
            cultureEntriesList.Add(new CultureDistributionEntry(
                CultureId: null,
                DisplayName: MissingCultureDisplayName,
                IsUnknownOrMissing: true,
                TotalResolvedCount: missingCultureResolved,
                CombatTroopCount: missingCultureCombat,
                PercentageOfResolvedTroops: ComputePercentage(missingCultureResolved, resolvedCount),
                PercentageOfCombatTroops: ComputePercentage(missingCultureCombat, combatCount)));
        }

        var orderedCultures = cultureEntriesList
            .OrderByDescending(c => c.TotalResolvedCount)
            .ThenBy(c => c.IsUnknownOrMissing ? 1 : 0)
            .ThenBy(c => c.CultureId ?? string.Empty, StringComparer.Ordinal)
            .ToArray();

        var capabilitySummary = new EquipmentCapabilitySummary(
            CombatTroopDenominator: combatCount,
            MountedCount: mountedCount,
            MountedPercentage: ComputePercentage(mountedCount, combatCount),
            CamelMountedCount: camelMountedCount,
            CamelMountedPercentage: ComputePercentage(camelMountedCount, combatCount),
            BowUsersCount: bowCount,
            BowUsersPercentage: ComputePercentage(bowCount, combatCount),
            CrossbowUsersCount: crossbowCount,
            CrossbowUsersPercentage: ComputePercentage(crossbowCount, combatCount),
            ShieldUsersCount: shieldCount,
            ShieldUsersPercentage: ComputePercentage(shieldCount, combatCount),
            PolearmUsersCount: polearmCount,
            PolearmUsersPercentage: ComputePercentage(polearmCount, combatCount),
            TwoHandedWeaponUsersCount: twoHandedCount,
            TwoHandedWeaponUsersPercentage: ComputePercentage(twoHandedCount, combatCount),
            ThrowingWeaponUsersCount: throwingCount,
            ThrowingWeaponUsersPercentage: ComputePercentage(throwingCount, combatCount));

        var orderedBreakdown = breakdown
            .OrderByDescending(b => b.IsResolved)
            .ThenByDescending(b => b.Count)
            .ThenByDescending(b => b.Tier ?? int.MinValue)
            .ThenBy(b => b.LocalizedName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(b => b.StringId, StringComparer.Ordinal)
            .ThenBy(b => b.Kind == TroopKind.Hero ? 0 : 1)
            .ToArray();

        // 4. Optional configurable profile evaluation
        if (request.Profile is not null)
        {
            EvaluateProfile(request.Profile, roleSummary, tierSummary, profileDiagnostics);
        }

        return new ArmyCompositionReport(
            GameVersion: _repository.Manifest.GameVersion,
            DatasetContentHashSha256: _repository.Manifest.ContentHashSha256,
            LanguageCode: languageCode,
            ProfileName: request.Profile?.ProfileName,
            Totals: totals,
            RoleDistribution: roleSummary,
            TierDistribution: tierSummary,
            CultureDistribution: Array.AsReadOnly(orderedCultures),
            CapabilityDistribution: capabilitySummary,
            TroopBreakdown: Array.AsReadOnly(orderedBreakdown),
            InputValidationErrors: Array.AsReadOnly(validationErrors.ToArray()),
            DataQualityDiagnostics: Array.AsReadOnly(dataQualityDiagnostics.ToArray()),
            ProfileDiagnostics: Array.AsReadOnly(profileDiagnostics.ToArray()));
    }

    private static void EvaluateProfile(
        ArmyCompositionProfile profile,
        RoleDistributionSummary roles,
        TierDistributionSummary tiers,
        List<ProfileDiagnostic> diagnostics)
    {
        if (roles.Denominator < profile.MinCombatTroopsForEvaluation)
        {
            diagnostics.Add(new ProfileDiagnostic(
                RuleId: "PROFILE_INSUFFICIENT_COMBAT_TROOPS",
                Severity: AnalysisDiagnosticSeverity.Info,
                ActualValue: roles.Denominator,
                ThresholdValue: profile.MinCombatTroopsForEvaluation,
                RelevantCount: roles.Denominator,
                Denominator: roles.Denominator,
                Message: $"Profile '{profile.ProfileName}' requires at least {profile.MinCombatTroopsForEvaluation} combat troop(s) before evaluating composition thresholds (actual: {roles.Denominator})."));
            return;
        }

        if (profile.MinInfantryPercentage.HasValue && roles.Infantry.Percentage < profile.MinInfantryPercentage.Value)
        {
            diagnostics.Add(new ProfileDiagnostic(
                RuleId: "PROFILE_MIN_INFANTRY_PCT",
                Severity: AnalysisDiagnosticSeverity.Warning,
                ActualValue: roles.Infantry.Percentage,
                ThresholdValue: profile.MinInfantryPercentage.Value,
                RelevantCount: roles.Infantry.Count,
                Denominator: roles.Denominator,
                Message: $"Infantry share is {roles.Infantry.Percentage:F2}% ({roles.Infantry.Count}/{roles.Denominator}), below configured threshold {profile.MinInfantryPercentage.Value:F2}%."));
        }

        if (profile.MinArcherPercentage.HasValue && roles.Archer.Percentage < profile.MinArcherPercentage.Value)
        {
            diagnostics.Add(new ProfileDiagnostic(
                RuleId: "PROFILE_MIN_ARCHER_PCT",
                Severity: AnalysisDiagnosticSeverity.Warning,
                ActualValue: roles.Archer.Percentage,
                ThresholdValue: profile.MinArcherPercentage.Value,
                RelevantCount: roles.Archer.Count,
                Denominator: roles.Denominator,
                Message: $"Archer share is {roles.Archer.Percentage:F2}% ({roles.Archer.Count}/{roles.Denominator}), below configured threshold {profile.MinArcherPercentage.Value:F2}%."));
        }

        if (profile.MinCrossbowmanPercentage.HasValue && roles.Crossbowman.Percentage < profile.MinCrossbowmanPercentage.Value)
        {
            diagnostics.Add(new ProfileDiagnostic(
                RuleId: "PROFILE_MIN_CROSSBOWMAN_PCT",
                Severity: AnalysisDiagnosticSeverity.Warning,
                ActualValue: roles.Crossbowman.Percentage,
                ThresholdValue: profile.MinCrossbowmanPercentage.Value,
                RelevantCount: roles.Crossbowman.Count,
                Denominator: roles.Denominator,
                Message: $"Crossbowman share is {roles.Crossbowman.Percentage:F2}% ({roles.Crossbowman.Count}/{roles.Denominator}), below configured threshold {profile.MinCrossbowmanPercentage.Value:F2}%."));
        }

        if (profile.MinRangedPercentage.HasValue)
        {
            var rangedPct = ComputePercentage(roles.RangedCombatCount, roles.Denominator);
            if (rangedPct < profile.MinRangedPercentage.Value)
            {
                diagnostics.Add(new ProfileDiagnostic(
                    RuleId: "PROFILE_MIN_RANGED_PCT",
                    Severity: AnalysisDiagnosticSeverity.Warning,
                    ActualValue: rangedPct,
                    ThresholdValue: profile.MinRangedPercentage.Value,
                    RelevantCount: roles.RangedCombatCount,
                    Denominator: roles.Denominator,
                    Message: $"Total ranged combat share is {rangedPct:F2}% ({roles.RangedCombatCount}/{roles.Denominator}), below configured threshold {profile.MinRangedPercentage.Value:F2}%."));
            }
        }

        if (profile.MinMountedPercentage.HasValue)
        {
            var mountedPct = ComputePercentage(roles.MountedCombatCount, roles.Denominator);
            if (mountedPct < profile.MinMountedPercentage.Value)
            {
                diagnostics.Add(new ProfileDiagnostic(
                    RuleId: "PROFILE_MIN_MOUNTED_PCT",
                    Severity: AnalysisDiagnosticSeverity.Warning,
                    ActualValue: mountedPct,
                    ThresholdValue: profile.MinMountedPercentage.Value,
                    RelevantCount: roles.MountedCombatCount,
                    Denominator: roles.Denominator,
                    Message: $"Mounted combat share is {mountedPct:F2}% ({roles.MountedCombatCount}/{roles.Denominator}), below configured threshold {profile.MinMountedPercentage.Value:F2}%."));
            }
        }

        if (profile.MaxUnknownRolePercentage.HasValue && roles.Unknown.Percentage > profile.MaxUnknownRolePercentage.Value)
        {
            diagnostics.Add(new ProfileDiagnostic(
                RuleId: "PROFILE_MAX_UNKNOWN_ROLE_PCT",
                Severity: AnalysisDiagnosticSeverity.Warning,
                ActualValue: roles.Unknown.Percentage,
                ThresholdValue: profile.MaxUnknownRolePercentage.Value,
                RelevantCount: roles.Unknown.Count,
                Denominator: roles.Denominator,
                Message: $"Unknown combat role share is {roles.Unknown.Percentage:F2}% ({roles.Unknown.Count}/{roles.Denominator}), exceeding configured maximum {profile.MaxUnknownRolePercentage.Value:F2}%."));
        }

        if (profile.MinAverageCombatTier.HasValue)
        {
            if (!tiers.WeightedAverageCombatTier.HasValue)
            {
                diagnostics.Add(new ProfileDiagnostic(
                    RuleId: "PROFILE_MIN_AVG_COMBAT_TIER",
                    Severity: AnalysisDiagnosticSeverity.Warning,
                    ActualValue: null,
                    ThresholdValue: profile.MinAverageCombatTier.Value,
                    RelevantCount: tiers.KnownTierCombatTroopCount,
                    Denominator: tiers.CombatTroopDenominator,
                    Message: $"Weighted average combat tier could not be computed (0/{tiers.CombatTroopDenominator} combat troops have known tiers); configured minimum is {profile.MinAverageCombatTier.Value:F2}."));
            }
            else if (tiers.WeightedAverageCombatTier.Value < profile.MinAverageCombatTier.Value)
            {
                diagnostics.Add(new ProfileDiagnostic(
                    RuleId: "PROFILE_MIN_AVG_COMBAT_TIER",
                    Severity: AnalysisDiagnosticSeverity.Warning,
                    ActualValue: tiers.WeightedAverageCombatTier.Value,
                    ThresholdValue: profile.MinAverageCombatTier.Value,
                    RelevantCount: tiers.KnownTierCombatTroopCount,
                    Denominator: tiers.CombatTroopDenominator,
                    Message: $"Weighted average combat tier is {tiers.WeightedAverageCombatTier.Value:F2} (across {tiers.KnownTierCombatTroopCount}/{tiers.CombatTroopDenominator} troops with known tiers), below configured minimum {profile.MinAverageCombatTier.Value:F2}."));
            }
        }
    }

    private static RoleDistributionEntry MakeRoleEntry(TroopRole role, int count, int denominator) =>
        new(role, count, ComputePercentage(count, denominator));

    private static decimal ComputePercentage(int count, int denominator)
    {
        if (denominator <= 0 || count <= 0)
        {
            return 0m;
        }

        return Math.Round((decimal)count * 100m / denominator, 2, MidpointRounding.AwayFromZero);
    }

    private static string? NormalizeOptionalText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > 0 ? trimmed : null;
    }

    private readonly record struct AggregationKey(string TroopStringId, bool IsRuntimeHero);

    private sealed class AggregationKeyComparer : IEqualityComparer<AggregationKey>
    {
        public static readonly AggregationKeyComparer Instance = new();

        public bool Equals(AggregationKey x, AggregationKey y) =>
            x.IsRuntimeHero == y.IsRuntimeHero &&
            string.Equals(x.TroopStringId, y.TroopStringId, StringComparison.Ordinal);

        public int GetHashCode(AggregationKey obj) =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(obj.TroopStringId), obj.IsRuntimeHero);
    }

    private readonly record struct AggregatedEntry(
        int Count,
        string? RuntimeDisplayName,
        string? RuntimeCultureId,
        bool HasNameConflict,
        bool HasCultureConflict);

    private static bool TryCheckedAdd(ref int accumulator, int delta)
    {
        try
        {
            accumulator = checked(accumulator + delta);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
