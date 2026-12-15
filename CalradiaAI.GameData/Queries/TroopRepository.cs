using System.Collections.ObjectModel;
using CalradiaAI.GameData.Extraction;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Indexed, read-only in-memory implementation of <see cref="ITroopRepository"/>.
/// All indexes are built once on construction without mutating the source <see cref="GameDataDataset"/>.
/// </summary>
public sealed class TroopRepository : ITroopRepository
{
    private static readonly IReadOnlyList<TroopDefinition> EmptyTroops = Array.AsReadOnly(Array.Empty<TroopDefinition>());

    private static readonly TroopCapabilityFilter[] SingleCapabilityBits =
    {
        TroopCapabilityFilter.Mount,
        TroopCapabilityFilter.Bow,
        TroopCapabilityFilter.Crossbow,
        TroopCapabilityFilter.Shield,
        TroopCapabilityFilter.Polearm,
        TroopCapabilityFilter.TwoHandedWeapon,
        TroopCapabilityFilter.ThrowingWeapon
    };

    private readonly string _defaultSortLanguage;
    private readonly Dictionary<string, TroopDefinition> _byId;
    private readonly Dictionary<string, CultureDefinition> _culturesById;
    private readonly IReadOnlyList<CultureDefinition> _allCultures;
    private readonly IReadOnlyList<TroopDefinition> _allTroops;
    private readonly Dictionary<string, Dictionary<string, string>> _localizationsByTroop;
    private readonly Dictionary<string, Dictionary<string, IReadOnlyList<TroopDefinition>>> _byNamePerLanguage;
    private readonly Dictionary<string, IReadOnlyList<TroopDefinition>> _byAnyName;
    private readonly Dictionary<TroopKind, IReadOnlyList<TroopDefinition>> _byKind;
    private readonly Dictionary<TroopRole, IReadOnlyList<TroopDefinition>> _byRole;
    private readonly Dictionary<string, IReadOnlyList<TroopDefinition>> _byCulture;
    private readonly Dictionary<int, IReadOnlyList<TroopDefinition>> _byTier;
    private readonly Dictionary<TroopCapabilityFilter, IReadOnlyList<TroopDefinition>> _byCapability;

    public GameDataManifest Manifest { get; }
    public int Count => _byId.Count;

    public TroopRepository(GameDataDataset dataset, string defaultSortLanguage = "tr")
    {
        ArgumentNullException.ThrowIfNull(dataset);

        _defaultSortLanguage = string.IsNullOrWhiteSpace(defaultSortLanguage) ? "tr" : defaultSortLanguage.Trim().ToLowerInvariant();
        Manifest = dataset.Manifest;

        // 1. Index localizations by StringId -> LanguageCode -> DisplayName
        _localizationsByTroop = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var loc in dataset.Localizations)
        {
            if (string.IsNullOrWhiteSpace(loc.StringId) || string.IsNullOrWhiteSpace(loc.LanguageCode))
            {
                continue;
            }

            if (!_localizationsByTroop.TryGetValue(loc.StringId, out var langMap))
            {
                langMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _localizationsByTroop[loc.StringId] = langMap;
            }

            langMap[loc.LanguageCode] = loc.DisplayName;
        }

        // 2. Index cultures canonically
        _culturesById = new Dictionary<string, CultureDefinition>(dataset.Cultures.Count, StringComparer.Ordinal);
        foreach (var culture in dataset.Cultures)
        {
            _culturesById[culture.StringId] = culture;
        }

        _allCultures = Array.AsReadOnly(
            _culturesById.Values
                .OrderBy(c => c.FallbackNameEn, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.StringId, StringComparer.Ordinal)
                .ToArray());

        // 3. Index troops by canonical case-sensitive StringId
        _byId = new Dictionary<string, TroopDefinition>(dataset.Troops.Count, StringComparer.Ordinal);
        foreach (var troop in dataset.Troops)
        {
            _byId[troop.StringId] = troop;
        }

        // 4. Deterministic canonical ordering: localized display name (default sort language), then StringId
        var sortedTroops = _byId.Values
            .OrderBy(t => ResolveNameForSort(t, _defaultSortLanguage), StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.StringId, StringComparer.Ordinal)
            .ToArray();
        _allTroops = Array.AsReadOnly(sortedTroops);

        // 5. Build secondary read-only indexes once
        _byKind = BuildGroupIndex(sortedTroops, t => t.TroopKind);
        _byRole = BuildGroupIndex(sortedTroops, t => t.TroopRole);
        _byCulture = BuildNullableGroupIndex(sortedTroops, t => t.CultureId, StringComparer.Ordinal);
        _byTier = BuildNullableStructGroupIndex(sortedTroops, t => t.DerivedBaseTier);
        _byCapability = BuildCapabilityIndex(sortedTroops);

        // 6. Build display-name indexes (language-scoped + combined)
        (_byNamePerLanguage, _byAnyName) = BuildNameIndexes(sortedTroops);
    }

    public IReadOnlyList<TroopDefinition> GetAll() => _allTroops;

    public TroopDefinition? GetById(string? stringId) =>
        string.IsNullOrEmpty(stringId)
            ? null
            : (_byId.TryGetValue(stringId, out var troop) ? troop : null);

    public bool TryGetById(string? stringId, out TroopDefinition? troop)
    {
        if (string.IsNullOrEmpty(stringId))
        {
            troop = null;
            return false;
        }

        return _byId.TryGetValue(stringId, out troop);
    }

    public bool ContainsId(string? stringId) =>
        !string.IsNullOrEmpty(stringId) && _byId.ContainsKey(stringId);

    public CultureDefinition? GetCultureById(string? cultureId) =>
        string.IsNullOrEmpty(cultureId)
            ? null
            : (_culturesById.TryGetValue(cultureId, out var culture) ? culture : null);

    public IReadOnlyList<CultureDefinition> GetAllCultures() => _allCultures;

    public string? TryGetLocalizedName(string? stringId, string languageCode = "tr")
    {
        if (string.IsNullOrEmpty(stringId) || !_byId.TryGetValue(stringId, out var troop))
        {
            return null;
        }

        return ResolveDisplayName(troop, languageCode);
    }

    public string GetLocalizedName(string stringId, string languageCode = "tr")
    {
        ArgumentNullException.ThrowIfNull(stringId);
        return TryGetLocalizedName(stringId, languageCode) ?? stringId;
    }

    public TroopNameLookupResult FindByName(string? displayName, string? languageCode = null)
    {
        var trimmed = displayName?.Trim() ?? string.Empty;
        var normalizedLang = string.IsNullOrWhiteSpace(languageCode) ? null : languageCode.Trim().ToLowerInvariant();

        if (trimmed.Length == 0)
        {
            return new TroopNameLookupResult(trimmed, normalizedLang, EmptyTroops);
        }

        if (normalizedLang is not null)
        {
            if (_byNamePerLanguage.TryGetValue(normalizedLang, out var langIndex) &&
                langIndex.TryGetValue(trimmed, out var langMatches))
            {
                return new TroopNameLookupResult(trimmed, normalizedLang, langMatches);
            }

            return new TroopNameLookupResult(trimmed, normalizedLang, EmptyTroops);
        }

        if (_byAnyName.TryGetValue(trimmed, out var anyMatches))
        {
            return new TroopNameLookupResult(trimmed, null, anyMatches);
        }

        return new TroopNameLookupResult(trimmed, null, EmptyTroops);
    }

    public IReadOnlyList<TroopDefinition> SearchByNameContains(string? query, string? languageCode = null)
    {
        var trimmed = query?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return EmptyTroops;
        }

        var normalizedLang = string.IsNullOrWhiteSpace(languageCode) ? null : languageCode.Trim().ToLowerInvariant();
        var matches = new List<TroopDefinition>();

        foreach (var troop in _allTroops)
        {
            if (normalizedLang is not null)
            {
                var name = ResolveDisplayName(troop, normalizedLang);
                if (name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(troop);
                }
            }
            else if (MatchesAnyKnownName(troop, trimmed))
            {
                matches.Add(troop);
            }
        }

        return matches.Count == 0 ? EmptyTroops : Array.AsReadOnly(matches.ToArray());
    }

    public IReadOnlyList<TroopDefinition> GetByKind(TroopKind kind) =>
        _byKind.TryGetValue(kind, out var list) ? list : EmptyTroops;

    public IReadOnlyList<TroopDefinition> GetByRole(TroopRole role) =>
        _byRole.TryGetValue(role, out var list) ? list : EmptyTroops;

    public IReadOnlyList<TroopDefinition> GetByCulture(string? cultureId) =>
        !string.IsNullOrEmpty(cultureId) && _byCulture.TryGetValue(cultureId, out var list)
            ? list
            : EmptyTroops;

    public IReadOnlyList<TroopDefinition> GetByTier(int tier) =>
        _byTier.TryGetValue(tier, out var list) ? list : EmptyTroops;

    public IReadOnlyList<TroopDefinition> GetByCapability(TroopCapabilityFilter capability)
    {
        if (capability == TroopCapabilityFilter.None)
        {
            return _allTroops;
        }

        if (_byCapability.TryGetValue(capability, out var direct))
        {
            return direct;
        }

        // Composite bitmask: start from the smallest single-bit index
        IReadOnlyList<TroopDefinition>? smallest = null;
        foreach (var bit in SingleCapabilityBits)
        {
            if ((capability & bit) == 0)
            {
                continue;
            }

            var candidate = _byCapability.TryGetValue(bit, out var list) ? list : EmptyTroops;
            if (candidate.Count == 0)
            {
                return EmptyTroops;
            }

            if (smallest is null || candidate.Count < smallest.Count)
            {
                smallest = candidate;
            }
        }

        if (smallest is null)
        {
            return EmptyTroops;
        }

        var filtered = smallest.Where(t => HasAllCapabilities(t.Capabilities, capability)).ToArray();
        return filtered.Length == 0 ? EmptyTroops : Array.AsReadOnly(filtered);
    }

    public IReadOnlyList<TroopDefinition> Query(TroopFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        // Pick the smallest indexed candidate list to avoid full-dataset scans when possible
        IReadOnlyList<TroopDefinition> candidates = _allTroops;

        void NarrowTo(IReadOnlyList<TroopDefinition> indexList)
        {
            if (indexList.Count < candidates.Count)
            {
                candidates = indexList;
            }
        }

        if (criteria.Kind.HasValue)
        {
            NarrowTo(GetByKind(criteria.Kind.Value));
        }

        if (criteria.Role.HasValue)
        {
            NarrowTo(GetByRole(criteria.Role.Value));
        }

        if (criteria.CultureId is not null)
        {
            NarrowTo(GetByCulture(criteria.CultureId));
        }

        if (criteria.Tier.HasValue)
        {
            NarrowTo(GetByTier(criteria.Tier.Value));
        }

        if (criteria.RequiredCapabilities != TroopCapabilityFilter.None)
        {
            foreach (var bit in SingleCapabilityBits)
            {
                if ((criteria.RequiredCapabilities & bit) != 0)
                {
                    NarrowTo(_byCapability.TryGetValue(bit, out var list) ? list : EmptyTroops);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return EmptyTroops;
        }

        var results = new List<TroopDefinition>(candidates.Count);
        foreach (var troop in candidates)
        {
            if (!criteria.IncludeObsolete && troop.IsObsolete && criteria.Kind != TroopKind.Obsolete)
            {
                continue;
            }

            if (criteria.Kind.HasValue && troop.TroopKind != criteria.Kind.Value)
            {
                continue;
            }

            if (criteria.Role.HasValue && troop.TroopRole != criteria.Role.Value)
            {
                continue;
            }

            if (criteria.CultureId is not null &&
                !string.Equals(troop.CultureId, criteria.CultureId, StringComparison.Ordinal))
            {
                continue;
            }

            if (criteria.Tier.HasValue && troop.DerivedBaseTier != criteria.Tier.Value)
            {
                continue;
            }

            if (criteria.RequiredCapabilities != TroopCapabilityFilter.None &&
                !HasAllCapabilities(troop.Capabilities, criteria.RequiredCapabilities))
            {
                continue;
            }

            results.Add(troop);
        }

        return results.Count == 0 ? EmptyTroops : Array.AsReadOnly(results.ToArray());
    }

    private string ResolveDisplayName(TroopDefinition troop, string languageCode)
    {
        if (_localizationsByTroop.TryGetValue(troop.StringId, out var langMap))
        {
            if (!string.IsNullOrWhiteSpace(languageCode) &&
                langMap.TryGetValue(languageCode, out var localized) &&
                !string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }

            if (langMap.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english))
            {
                return english;
            }
        }

        if (!string.IsNullOrWhiteSpace(troop.FallbackNameEn))
        {
            return troop.FallbackNameEn;
        }

        return troop.StringId;
    }

    private string ResolveNameForSort(TroopDefinition troop, string languageCode) =>
        ResolveDisplayName(troop, languageCode);

    private bool MatchesAnyKnownName(TroopDefinition troop, string query)
    {
        if (_localizationsByTroop.TryGetValue(troop.StringId, out var langMap))
        {
            foreach (var name in langMap.Values)
            {
                if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(troop.FallbackNameEn) &&
            troop.FallbackNameEn.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(troop.RawName) &&
            troop.RawName.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private (Dictionary<string, Dictionary<string, IReadOnlyList<TroopDefinition>>> PerLanguage,
             Dictionary<string, IReadOnlyList<TroopDefinition>> AnyName) BuildNameIndexes(
        TroopDefinition[] sortedTroops)
    {
        var perLangBuilder = new Dictionary<string, Dictionary<string, List<TroopDefinition>>>(StringComparer.OrdinalIgnoreCase);
        var anyBuilder = new Dictionary<string, List<TroopDefinition>>(StringComparer.OrdinalIgnoreCase);

        static void AddTo(Dictionary<string, List<TroopDefinition>> map, string key, TroopDefinition troop)
        {
            var trimmed = key.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            if (!map.TryGetValue(trimmed, out var list))
            {
                list = new List<TroopDefinition>();
                map[trimmed] = list;
            }

            if (!list.Any(existing => string.Equals(existing.StringId, troop.StringId, StringComparison.Ordinal)))
            {
                list.Add(troop);
            }
        }

        foreach (var troop in sortedTroops)
        {
            // Collect all known language entries for this troop
            if (_localizationsByTroop.TryGetValue(troop.StringId, out var langMap))
            {
                foreach (var kv in langMap)
                {
                    var langKey = kv.Key.ToLowerInvariant();
                    if (!perLangBuilder.TryGetValue(langKey, out var nameMap))
                    {
                        nameMap = new Dictionary<string, List<TroopDefinition>>(StringComparer.OrdinalIgnoreCase);
                        perLangBuilder[langKey] = nameMap;
                    }

                    AddTo(nameMap, kv.Value, troop);
                    AddTo(anyBuilder, kv.Value, troop);
                }
            }

            // Always ensure English fallback is searchable under "en" and any-name index
            if (!string.IsNullOrWhiteSpace(troop.FallbackNameEn))
            {
                if (!perLangBuilder.TryGetValue("en", out var enMap))
                {
                    enMap = new Dictionary<string, List<TroopDefinition>>(StringComparer.OrdinalIgnoreCase);
                    perLangBuilder["en"] = enMap;
                }

                AddTo(enMap, troop.FallbackNameEn, troop);
                AddTo(anyBuilder, troop.FallbackNameEn, troop);
            }

            // Also support Turkish fallback lookup when a troop has no TR entry (falls back to EN)
            var resolvedTr = ResolveDisplayName(troop, "tr");
            if (!string.IsNullOrWhiteSpace(resolvedTr))
            {
                if (!perLangBuilder.TryGetValue("tr", out var trMap))
                {
                    trMap = new Dictionary<string, List<TroopDefinition>>(StringComparer.OrdinalIgnoreCase);
                    perLangBuilder["tr"] = trMap;
                }

                AddTo(trMap, resolvedTr, troop);
            }

            // Support raw XML name if it differs from cleaned fallback
            var cleanedRaw = XmlParsingHelpers.CleanBannerlordDisplayText(troop.RawName);
            if (!string.IsNullOrWhiteSpace(cleanedRaw))
            {
                AddTo(anyBuilder, cleanedRaw, troop);
            }
        }

        var perLangReadOnly = new Dictionary<string, Dictionary<string, IReadOnlyList<TroopDefinition>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var langPair in perLangBuilder)
        {
            var frozen = new Dictionary<string, IReadOnlyList<TroopDefinition>>(langPair.Value.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var namePair in langPair.Value)
            {
                frozen[namePair.Key] = Array.AsReadOnly(namePair.Value.ToArray());
            }

            perLangReadOnly[langPair.Key] = frozen;
        }

        var anyReadOnly = new Dictionary<string, IReadOnlyList<TroopDefinition>>(anyBuilder.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in anyBuilder)
        {
            anyReadOnly[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());
        }

        return (perLangReadOnly, anyReadOnly);
    }

    private static Dictionary<TKey, IReadOnlyList<TroopDefinition>> BuildGroupIndex<TKey>(
        TroopDefinition[] sortedTroops,
        Func<TroopDefinition, TKey> keySelector) where TKey : notnull
    {
        var map = new Dictionary<TKey, List<TroopDefinition>>();
        foreach (var troop in sortedTroops)
        {
            var key = keySelector(troop);
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<TroopDefinition>();
                map[key] = list;
            }

            list.Add(troop);
        }

        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TroopDefinition>)Array.AsReadOnly(kv.Value.ToArray()));
    }

    private static Dictionary<string, IReadOnlyList<TroopDefinition>> BuildNullableGroupIndex(
        TroopDefinition[] sortedTroops,
        Func<TroopDefinition, string?> keySelector,
        IEqualityComparer<string> comparer)
    {
        var map = new Dictionary<string, List<TroopDefinition>>(comparer);
        foreach (var troop in sortedTroops)
        {
            var key = keySelector(troop);
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            if (!map.TryGetValue(key, out var list))
            {
                list = new List<TroopDefinition>();
                map[key] = list;
            }

            list.Add(troop);
        }

        var result = new Dictionary<string, IReadOnlyList<TroopDefinition>>(map.Count, comparer);
        foreach (var kv in map)
        {
            result[kv.Key] = Array.AsReadOnly(kv.Value.ToArray());
        }

        return result;
    }

    private static Dictionary<int, IReadOnlyList<TroopDefinition>> BuildNullableStructGroupIndex(
        TroopDefinition[] sortedTroops,
        Func<TroopDefinition, int?> keySelector)
    {
        var map = new Dictionary<int, List<TroopDefinition>>();
        foreach (var troop in sortedTroops)
        {
            var key = keySelector(troop);
            if (!key.HasValue)
            {
                continue;
            }

            if (!map.TryGetValue(key.Value, out var list))
            {
                list = new List<TroopDefinition>();
                map[key.Value] = list;
            }

            list.Add(troop);
        }

        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TroopDefinition>)Array.AsReadOnly(kv.Value.ToArray()));
    }

    private static Dictionary<TroopCapabilityFilter, IReadOnlyList<TroopDefinition>> BuildCapabilityIndex(
        TroopDefinition[] sortedTroops)
    {
        var map = new Dictionary<TroopCapabilityFilter, List<TroopDefinition>>();
        foreach (var bit in SingleCapabilityBits)
        {
            map[bit] = new List<TroopDefinition>();
        }

        foreach (var troop in sortedTroops)
        {
            var c = troop.Capabilities;
            if (c.HasMount) map[TroopCapabilityFilter.Mount].Add(troop);
            if (c.HasBow) map[TroopCapabilityFilter.Bow].Add(troop);
            if (c.HasCrossbow) map[TroopCapabilityFilter.Crossbow].Add(troop);
            if (c.HasShield) map[TroopCapabilityFilter.Shield].Add(troop);
            if (c.HasPolearm) map[TroopCapabilityFilter.Polearm].Add(troop);
            if (c.HasTwoHandedWeapon) map[TroopCapabilityFilter.TwoHandedWeapon].Add(troop);
            if (c.HasThrowingWeapon) map[TroopCapabilityFilter.ThrowingWeapon].Add(troop);
        }

        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TroopDefinition>)Array.AsReadOnly(kv.Value.ToArray()));
    }

    private static bool HasAllCapabilities(TroopCapabilities caps, TroopCapabilityFilter filter)
    {
        if ((filter & TroopCapabilityFilter.Mount) != 0 && !caps.HasMount) return false;
        if ((filter & TroopCapabilityFilter.Bow) != 0 && !caps.HasBow) return false;
        if ((filter & TroopCapabilityFilter.Crossbow) != 0 && !caps.HasCrossbow) return false;
        if ((filter & TroopCapabilityFilter.Shield) != 0 && !caps.HasShield) return false;
        if ((filter & TroopCapabilityFilter.Polearm) != 0 && !caps.HasPolearm) return false;
        if ((filter & TroopCapabilityFilter.TwoHandedWeapon) != 0 && !caps.HasTwoHandedWeapon) return false;
        if ((filter & TroopCapabilityFilter.ThrowingWeapon) != 0 && !caps.HasThrowingWeapon) return false;
        return true;
    }
}
