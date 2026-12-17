using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;

namespace CalradiaAI.Web.Services;

public interface IStaticGameDataRetriever
{
    AdvisorGameDataContext RetrieveForQuestion(string question, PartyRosterSnapshot? regularRoster);
}

/// <summary>
/// Bounded, deterministic static GameData and UpgradeTreeService retriever backed by the
/// shared singleton <see cref="IGameDataRepositoryProvider"/> (never reloads gamedata.json).
/// </summary>
public sealed class StaticGameDataRetriever : IStaticGameDataRetriever
{
    public const int MaxMatchedTroops = 5;
    public const int MaxAmbiguousCandidates = 5;
    public const int MaxUpgradeDirectOptions = 8;
    public const int MaxReachableSample = 6;

    public const string StaticBoundaryNoticeTr =
        "Statik GameData XML tanımlarını ve yükseltme yollarını gösterir; canlı asker XP'si, envanterdeki at/eşya miktarı ve anlık yükseltme hazırlığını kanıtlamaz.";

    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly Regex TokenSplitRegex = new(@"[^A-Za-z0-9_.-]+", RegexOptions.Compiled);

    private static readonly string[] UpgradeKeywords =
    [
        "yükselt",
        "yukselt",
        "terfi",
        "geliştir",
        "gelistir",
        "dönüş",
        "donus",
        "ağaç",
        "ağacı",
        "agac",
        "agaci",
        "dallan",
        "upgrade",
        "branch",
        "hangi birliğe",
        "hangi birliklere",
        "neye yükselir",
        "neye dönüşür",
        "ne gerekir",
        "ne lazım",
        "hangi at",
        "savaş atı",
        "savas ati",
        "war_horse",
        "horse"
    ];

    private readonly IGameDataRepositoryProvider _repositoryProvider;
    private readonly IGameDataMetadataProvider _metadataProvider;
    private readonly IUpgradeTreeService? _upgradeTreeService;
    private readonly IReadOnlyList<IndexedNameGroup> _indexedNameGroups;

    internal ITroopRepository? SharedRepository => _repositoryProvider.Repository;

    public StaticGameDataRetriever(
        IGameDataRepositoryProvider repositoryProvider,
        IGameDataMetadataProvider metadataProvider)
    {
        _repositoryProvider = repositoryProvider ?? throw new ArgumentNullException(nameof(repositoryProvider));
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));

        var repo = _repositoryProvider.Repository;
        if (repo is not null)
        {
            _upgradeTreeService = new UpgradeTreeService(repo);
            _indexedNameGroups = BuildNormalizedNameIndex(repo);
        }
        else
        {
            _upgradeTreeService = null;
            _indexedNameGroups = Array.Empty<IndexedNameGroup>();
        }
    }

    public AdvisorGameDataContext RetrieveForQuestion(string question, PartyRosterSnapshot? regularRoster)
    {
        var repository = _repositoryProvider.Repository;
        if (repository is null || _upgradeTreeService is null || !_repositoryProvider.IsAvailable)
        {
            var statusMessage = _repositoryProvider.StatusCode switch
            {
                "GameDataDatasetLoadFailed" => "Yerel GameData veri dosyası okunamadı.",
                _ => "Yerel GameData veri dosyası bulunamadı."
            };

            return new AdvisorGameDataContext(
                IsAvailable: false,
                StatusCode: _repositoryProvider.StatusCode ?? "GameDataDatasetNotFound",
                StatusMessageTr: statusMessage,
                GameDataVersion: null,
                HasUpgradeIntent: DetectUpgradeIntent(question),
                HasAmbiguousMatches: false,
                MatchedTroops: Array.Empty<AdvisorStaticTroopFact>(),
                AmbiguousMatches: Array.Empty<AdvisorAmbiguousTroopMatch>(),
                UpgradeTrees: Array.Empty<AdvisorUpgradeTreeSummary>(),
                StaticBoundaryNoticeTr: StaticBoundaryNoticeTr,
                IsTruncated: false);
        }

        var normalizedQuestion = question?.Trim() ?? string.Empty;
        var hasUpgradeIntent = DetectUpgradeIntent(normalizedQuestion);

        var matchedTroops = new List<TroopDefinition>();
        var matchedIds = new HashSet<string>(StringComparer.Ordinal);
        var ambiguousMatches = new List<AdvisorAmbiguousTroopMatch>();
        var ambiguousTerms = new HashSet<string>(StringComparer.Ordinal);
        var isTruncated = false;

        // Pass 1: Exact canonical StringId tokens (case-sensitive).
        foreach (var token in TokenSplitRegex.Split(normalizedQuestion))
        {
            if (token.Length < 3)
            {
                continue;
            }

            if (repository.TryGetById(token, out var byId) && byId is not null)
            {
                if (matchedIds.Contains(byId.StringId))
                {
                    continue;
                }

                if (matchedTroops.Count >= MaxMatchedTroops)
                {
                    isTruncated = true;
                    break;
                }

                matchedIds.Add(byId.StringId);
                matchedTroops.Add(byId);
            }
        }

        // Pass 2: Deterministic phrase matching over normalized Turkish & English localized names.
        var normalizedLowerTr = NormalizeTurkishText(normalizedQuestion);
        var coveredSpans = new List<(int Start, int End)>();

        if (normalizedLowerTr.Length >= 3)
        {
            foreach (var group in _indexedNameGroups)
            {
                if (group.NormalizedName.Length < 4)
                {
                    continue;
                }

                if (!TryFindBoundedPhrase(normalizedLowerTr, group.NormalizedName, out var spanStart, out var spanEnd))
                {
                    continue;
                }

                if (IsCoveredByExistingSpan(coveredSpans, spanStart, spanEnd))
                {
                    continue;
                }

                coveredSpans.Add((spanStart, spanEnd));

                var resolvedGroup = ResolveGroupCandidates(group.Troops);
                if (resolvedGroup.IsAmbiguous)
                {
                    if (ambiguousTerms.Add(group.DisplayTerm))
                    {
                        var candidates = resolvedGroup.Candidates
                            .Take(MaxAmbiguousCandidates)
                            .Select(t => new AdvisorAmbiguousTroopCandidate(
                                StringId: t.StringId,
                                LocalizedName: repository.GetLocalizedName(t.StringId, "tr"),
                                KindLabelTr: FormatTurkishKind(t.TroopKind),
                                RoleLabelTr: FormatTurkishRole(t.TroopRole),
                                DerivedBaseTier: t.DerivedBaseTier))
                            .ToArray();

                        if (resolvedGroup.Candidates.Count > MaxAmbiguousCandidates)
                        {
                            isTruncated = true;
                        }

                        ambiguousMatches.Add(new AdvisorAmbiguousTroopMatch(
                            MatchedTerm: group.DisplayTerm,
                            Candidates: Array.AsReadOnly(candidates)));
                    }

                    continue;
                }

                var single = resolvedGroup.Candidates[0];
                if (matchedIds.Contains(single.StringId))
                {
                    continue;
                }

                if (matchedTroops.Count >= MaxMatchedTroops)
                {
                    isTruncated = true;
                    continue;
                }

                matchedIds.Add(single.StringId);
                matchedTroops.Add(single);
            }
        }

        // Build regular-roster lookup to cross-reference counts without conflating static & live data.
        var rosterById = BuildRegularRosterLookup(regularRoster);

        var troopFacts = new List<AdvisorStaticTroopFact>(matchedTroops.Count);
        foreach (var troop in matchedTroops)
        {
            var direct = _upgradeTreeService.GetDirectUpgrades(troop.StringId, "tr");
            var directIds = direct.Targets.Select(t => t.TargetStringId).ToArray();
            var directNames = direct.Targets.Select(t => t.LocalizedName).ToArray();

            var inRoster = rosterById.TryGetValue(troop.StringId, out var rosterCounts);
            troopFacts.Add(new AdvisorStaticTroopFact(
                StringId: troop.StringId,
                LocalizedName: repository.GetLocalizedName(troop.StringId, "tr"),
                Kind: troop.TroopKind.ToString(),
                KindLabelTr: FormatTurkishKind(troop.TroopKind),
                Role: troop.TroopRole.ToString(),
                RoleLabelTr: FormatTurkishRole(troop.TroopRole),
                CultureId: troop.CultureId,
                CultureDisplayNameTr: _metadataProvider.ResolveCultureDisplayName(troop.CultureId),
                DerivedBaseTier: troop.DerivedBaseTier,
                CapabilitiesTr: BuildCapabilitiesTr(troop.Capabilities),
                DirectUpgradeTargetIds: Array.AsReadOnly(directIds),
                DirectUpgradeTargetNames: Array.AsReadOnly(directNames),
                IsInPlayerRegularRoster: inRoster,
                PlayerRosterCount: inRoster ? rosterCounts.Count : null,
                PlayerRosterWoundedCount: inRoster ? rosterCounts.WoundedCount : null));
        }

        // Build upgrade trees when upgrade intent is present and troops were matched.
        var upgradeTrees = new List<AdvisorUpgradeTreeSummary>();
        if (hasUpgradeIntent && matchedTroops.Count > 0)
        {
            foreach (var source in matchedTroops)
            {
                var tree = BuildUpgradeTreeSummary(repository, source, matchedTroops);
                if (tree.IsTruncated)
                {
                    isTruncated = true;
                }
                upgradeTrees.Add(tree);
            }
        }

        return new AdvisorGameDataContext(
            IsAvailable: true,
            StatusCode: null,
            StatusMessageTr: "Yerel GameData bilgi tabanı hazır.",
            GameDataVersion: _repositoryProvider.GameDataVersion,
            HasUpgradeIntent: hasUpgradeIntent,
            HasAmbiguousMatches: ambiguousMatches.Count > 0,
            MatchedTroops: Array.AsReadOnly(troopFacts.ToArray()),
            AmbiguousMatches: Array.AsReadOnly(ambiguousMatches.ToArray()),
            UpgradeTrees: Array.AsReadOnly(upgradeTrees.ToArray()),
            StaticBoundaryNoticeTr: StaticBoundaryNoticeTr,
            IsTruncated: isTruncated);
    }

    private AdvisorUpgradeTreeSummary BuildUpgradeTreeSummary(
        ITroopRepository repository,
        TroopDefinition source,
        IReadOnlyList<TroopDefinition> allMatchedTroops)
    {
        var treeTruncated = false;
        var directResult = _upgradeTreeService!.GetDirectUpgrades(source.StringId, "tr");
        var directOptions = directResult.Targets
            .Take(MaxUpgradeDirectOptions)
            .Select(t => new AdvisorDirectUpgradeOption(
                TargetStringId: t.TargetStringId,
                TargetName: t.LocalizedName,
                TargetRoleLabelTr: FormatTurkishRole(t.TargetRole),
                TargetTier: t.TargetTier,
                RequiredItemCategory: t.RequiredItemCategory,
                IsResolved: t.IsResolved))
            .ToArray();

        if (directResult.Targets.Count > MaxUpgradeDirectOptions)
        {
            treeTruncated = true;
        }

        var diagnostics = new List<string>();
        foreach (var d in directResult.Diagnostics)
        {
            diagnostics.Add(d.Code);
        }

        // If another distinct troop was also matched in the question, check shortest path from source -> target.
        AdvisorUpgradePathSummary? shortestPathSummary = null;
        if (allMatchedTroops.Count >= 2)
        {
            foreach (var candidateTarget in allMatchedTroops)
            {
                if (string.Equals(candidateTarget.StringId, source.StringId, StringComparison.Ordinal))
                {
                    continue;
                }

                var pathResult = _upgradeTreeService.FindShortestPath(
                    source.StringId,
                    candidateTarget.StringId,
                    new UpgradeTraversalOptions { MaxDepth = 8, MaxResults = 1, LanguageCode = "tr" });

                foreach (var d in pathResult.Diagnostics)
                {
                    if (!diagnostics.Contains(d.Code, StringComparer.Ordinal))
                    {
                        diagnostics.Add(d.Code);
                    }
                }

                if (pathResult.Paths.Count > 0)
                {
                    var path = pathResult.Paths[0];
                    shortestPathSummary = new AdvisorUpgradePathSummary(
                        TargetStringId: candidateTarget.StringId,
                        TargetName: repository.GetLocalizedName(candidateTarget.StringId, "tr"),
                        StepCount: path.StepCount,
                        NodeNames: Array.AsReadOnly(path.Nodes.Select(n => n.LocalizedName).ToArray()),
                        PerSoldierItemCategoryRequirements: new ReadOnlyDictionary<string, int>(
                            new Dictionary<string, int>(path.PerSoldierItemCategoryRequirements, StringComparer.Ordinal)));
                    break;
                }
            }
        }

        var reachableResult = _upgradeTreeService.GetReachableTroops(
            source.StringId,
            new UpgradeTraversalOptions { MaxDepth = 6, MaxResults = MaxReachableSample + 1, LanguageCode = "tr" });

        if (reachableResult.ResultLimitReached || reachableResult.ReachableTroops.Count > MaxReachableSample)
        {
            treeTruncated = true;
        }

        foreach (var d in reachableResult.Diagnostics)
        {
            if (!diagnostics.Contains(d.Code, StringComparer.Ordinal))
            {
                diagnostics.Add(d.Code);
            }
        }

        var reachableSample = reachableResult.ReachableTroops
            .Take(MaxReachableSample)
            .Select(r => new AdvisorReachableTroopSummary(
                StringId: r.Troop.StringId,
                Name: r.Troop.LocalizedName,
                RoleLabelTr: FormatTurkishRole(r.Troop.Role),
                Tier: r.Troop.Tier,
                MinDepth: r.MinDepth,
                PerSoldierItemCategoryRequirements: new ReadOnlyDictionary<string, int>(
                    new Dictionary<string, int>(r.ShortestPath.PerSoldierItemCategoryRequirements, StringComparer.Ordinal))))
            .ToArray();

        return new AdvisorUpgradeTreeSummary(
            SourceStringId: source.StringId,
            SourceName: repository.GetLocalizedName(source.StringId, "tr"),
            DirectUpgrades: Array.AsReadOnly(directOptions),
            ShortestPath: shortestPathSummary,
            ReachableTroopCount: reachableResult.ReachableTroops.Count,
            ReachableSample: Array.AsReadOnly(reachableSample),
            Diagnostics: Array.AsReadOnly(diagnostics.ToArray()),
            IsTruncated: treeTruncated);
    }

    internal static bool DetectUpgradeIntent(string? question)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return false;
        }

        var lower = NormalizeTurkishText(question);
        foreach (var keyword in UpgradeKeywords)
        {
            if (lower.Contains(keyword, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<IndexedNameGroup> BuildNormalizedNameIndex(ITroopRepository repository)
    {
        var map = new Dictionary<string, (string DisplayTerm, List<TroopDefinition> Troops, HashSet<string> Ids)>(StringComparer.Ordinal);

        void Register(string? rawName, TroopDefinition troop)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return;
            }

            var norm = NormalizeTurkishText(rawName);
            if (norm.Length < 4)
            {
                return;
            }

            if (!map.TryGetValue(norm, out var bucket))
            {
                bucket = (rawName.Trim(), new List<TroopDefinition>(), new HashSet<string>(StringComparer.Ordinal));
                map[norm] = bucket;
            }

            if (bucket.Ids.Add(troop.StringId))
            {
                bucket.Troops.Add(troop);
            }
        }

        foreach (var troop in repository.GetAll())
        {
            var trName = repository.TryGetLocalizedName(troop.StringId, "tr");
            Register(trName, troop);
            if (!string.IsNullOrWhiteSpace(troop.FallbackNameEn) &&
                !string.Equals(troop.FallbackNameEn, trName, StringComparison.OrdinalIgnoreCase))
            {
                Register(troop.FallbackNameEn, troop);
            }
        }

        // Longest phrases first so "Vlandiya Fian Şampiyonu" matches before shorter sub-names.
        var groups = map
            .Select(kv => new IndexedNameGroup(
                NormalizedName: kv.Key,
                DisplayTerm: kv.Value.DisplayTerm,
                Troops: Array.AsReadOnly(kv.Value.Troops
                    .OrderBy(t => t.StringId, StringComparer.Ordinal)
                    .ToArray())))
            .OrderByDescending(g => g.NormalizedName.Length)
            .ThenBy(g => g.NormalizedName, StringComparer.Ordinal)
            .ToArray();

        return Array.AsReadOnly(groups);
    }

    private static (bool IsAmbiguous, IReadOnlyList<TroopDefinition> Candidates) ResolveGroupCandidates(
        IReadOnlyList<TroopDefinition> troops)
    {
        if (troops.Count <= 1)
        {
            return (false, troops);
        }

        // Filter out obsolete/template entries when exactly one active non-obsolete character exists
        // so XML legacy leftovers do not cause false ambiguity on active campaign troops.
        var active = troops
            .Where(t => t.TroopKind != TroopKind.Obsolete && t.TroopKind != TroopKind.Template)
            .ToArray();

        if (active.Length == 1)
        {
            return (false, Array.AsReadOnly(active));
        }

        return (true, active.Length > 1 ? Array.AsReadOnly(active) : troops);
    }

    private static bool TryFindBoundedPhrase(string text, string phrase, out int start, out int end)
    {
        var searchFrom = 0;
        var allowTurkishSuffix = phrase.Contains(' ') && phrase.Length >= 8;

        while (searchFrom <= text.Length - phrase.Length)
        {
            var idx = text.IndexOf(phrase, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                break;
            }

            var phraseEnd = idx + phrase.Length;
            var startOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            if (startOk)
            {
                if (phraseEnd == text.Length || !char.IsLetterOrDigit(text[phraseEnd]))
                {
                    start = idx;
                    end = phraseEnd;
                    return true;
                }

                // Allow short agglutinative Turkish suffix on multi-word troop names (e.g., "vlandiya öncüsünü").
                if (allowTurkishSuffix)
                {
                    var suffixEnd = phraseEnd;
                    while (suffixEnd < text.Length && char.IsLetter(text[suffixEnd]) && (suffixEnd - phraseEnd) <= 5)
                    {
                        suffixEnd++;
                    }

                    if (suffixEnd == text.Length || !char.IsLetterOrDigit(text[suffixEnd]))
                    {
                        start = idx;
                        end = suffixEnd;
                        return true;
                    }
                }
            }

            searchFrom = idx + 1;
        }

        start = -1;
        end = -1;
        return false;
    }

    private static bool IsCoveredByExistingSpan(List<(int Start, int End)> spans, int start, int end)
    {
        foreach (var span in spans)
        {
            if (start >= span.Start && end <= span.End)
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeTurkishText(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var lower = input.ToLower(TurkishCulture);
        var sb = new StringBuilder(lower.Length);
        var prevSpace = false;

        foreach (var ch in lower)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevSpace = false;
            }
            else if (ch is '\'' or '’')
            {
                // Keep apostrophe as non-letter boundary marker.
                sb.Append('\'');
                prevSpace = false;
            }
            else if (!prevSpace && sb.Length > 0)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static Dictionary<string, (int Count, int WoundedCount)> BuildRegularRosterLookup(PartyRosterSnapshot? roster)
    {
        var map = new Dictionary<string, (int Count, int WoundedCount)>(StringComparer.Ordinal);
        if (roster is null || roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable || roster.Entries is null)
        {
            return map;
        }

        foreach (var entry in roster.Entries)
        {
            if (entry.IsHero || string.IsNullOrWhiteSpace(entry.TroopStringId))
            {
                continue;
            }

            if (map.TryGetValue(entry.TroopStringId, out var existing))
            {
                map[entry.TroopStringId] = (existing.Count + entry.Count, existing.WoundedCount + entry.WoundedCount);
            }
            else
            {
                map[entry.TroopStringId] = (entry.Count, entry.WoundedCount);
            }
        }

        return map;
    }

    private static IReadOnlyList<string> BuildCapabilitiesTr(TroopCapabilities? summary)
    {
        if (summary is null)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        if (summary.HasMount) list.Add("Atlı / Binekli");
        if (summary.HasMount && string.Equals(summary.MountKind, "Camel", StringComparison.OrdinalIgnoreCase)) list.Add("Develi");
        if (summary.HasBow) list.Add("Yaylı");
        if (summary.HasCrossbow) list.Add("Arbaletli");
        if (summary.HasShield) list.Add("Kalkanlı");
        if (summary.HasPolearm) list.Add("Gönderli Silah");
        if (summary.HasTwoHandedWeapon) list.Add("Çift Elli Silah");
        if (summary.HasThrowingWeapon) list.Add("Fırlatma Silahı");
        return Array.AsReadOnly(list.ToArray());
    }

    private static string FormatTurkishRole(TroopRole role) => role switch
    {
        TroopRole.Infantry => "Piyade",
        TroopRole.Archer => "Okçu",
        TroopRole.Crossbowman => "Arbaletçi",
        TroopRole.Cavalry => "Süvari",
        TroopRole.HorseArcher => "Atlı Okçu",
        TroopRole.MountedCrossbowman => "Atlı Arbaletçi",
        TroopRole.Special => "Özel",
        TroopRole.Unknown => "Bilinmiyor",
        _ => role.ToString()
    };

    private static string FormatTurkishKind(TroopKind kind) => kind switch
    {
        TroopKind.CombatTroop => "Savaşçı Birlik",
        TroopKind.Hero => "Kahraman",
        TroopKind.NonCombat => "Savaş Dışı",
        TroopKind.Template => "Şablon",
        TroopKind.Obsolete => "Eski",
        _ => kind.ToString()
    };

    private sealed record IndexedNameGroup(
        string NormalizedName,
        string DisplayTerm,
        IReadOnlyList<TroopDefinition> Troops);
}
