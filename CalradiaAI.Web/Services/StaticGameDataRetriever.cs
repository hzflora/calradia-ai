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
    private static readonly Regex CanonicalTokenRegex = new(@"[A-Za-z0-9_.-]+", RegexOptions.Compiled);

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
        "sonraki seviye",
        "sonraki birli",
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
    private readonly TroopEntityResolver? _entityResolver;
    private readonly IReadOnlyList<IndexedNameGroup> _indexedNameGroups;
    private readonly IReadOnlyList<IndexedCultureTerm> _indexedCultureTerms;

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
            _entityResolver = new TroopEntityResolver(repo, id => _metadataProvider.ResolveCultureDisplayName(id));
            _indexedNameGroups = BuildNormalizedNameIndex(repo);
            _indexedCultureTerms = BuildNormalizedCultureIndex(repo, _metadataProvider);
        }
        else
        {
            _upgradeTreeService = null;
            _entityResolver = null;
            _indexedNameGroups = Array.Empty<IndexedNameGroup>();
            _indexedCultureTerms = Array.Empty<IndexedCultureTerm>();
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
                IsTruncated: false,
                MatchedCultures: Array.Empty<AdvisorMatchedCultureGroup>());
        }

        var normalizedQuestion = question?.Trim() ?? string.Empty;
        var hasUpgradeIntent = DetectUpgradeIntent(normalizedQuestion);

        var matchedTroops = new List<TroopDefinition>();
        var matchedIds = new HashSet<string>(StringComparer.Ordinal);
        var ambiguousMatches = new List<AdvisorAmbiguousTroopMatch>();
        var ambiguousTerms = new HashSet<string>(StringComparer.Ordinal);
        var matchedCultures = new List<AdvisorMatchedCultureGroup>();
        var matchedCultureIds = new HashSet<string>(StringComparer.Ordinal);
        var entityTraces = new List<AdvisorEntityResolutionTrace>();
        string? normalizedInterpretation = null;
        var isTruncated = false;

        // Build regular-roster lookup early ONLY as informational metadata (NEVER to restrict or filter catalog lookup!).
        var rosterById = BuildRegularRosterLookup(regularRoster);

        // Pass 1: Exact canonical StringId tokens (case-sensitive).
        // Mask matched StringId spans in the text passed to Pass 2/3 so fragments like "raider" inside
        // "mountain_bandits_raider" cannot falsely match unrelated English fallback names (e.g., steppe_bandits_chief).
        var phrasePassBuffer = normalizedQuestion.ToCharArray();
        var explicitCultureIdTokens = new List<(string CultureId, string Term)>();

        foreach (Match tokenMatch in CanonicalTokenRegex.Matches(normalizedQuestion))
        {
            var token = tokenMatch.Value;
            if (token.Length < 3)
            {
                continue;
            }

            if (repository.TryGetById(token, out var byId) && byId is not null)
            {
                MaskRange(phrasePassBuffer, tokenMatch.Index, tokenMatch.Length);

                if (matchedIds.Contains(byId.StringId))
                {
                    continue;
                }

                if (matchedTroops.Count >= MaxMatchedTroops)
                {
                    isTruncated = true;
                    continue;
                }

                matchedIds.Add(byId.StringId);
                matchedTroops.Add(byId);
                entityTraces.Add(new AdvisorEntityResolutionTrace(
                    RawExpression: token,
                    MatchKind: nameof(EntityMatchKind.Exact),
                    EntityType: nameof(ResolvedEntityType.Troop),
                    Confidence: 1.0,
                    ResolvedStringId: byId.StringId,
                    ResolvedDisplayNameTr: repository.GetLocalizedName(byId.StringId, "tr"),
                    CandidateSummariesTr: Array.Empty<string>(),
                    ClarificationMessageTr: null));
                continue;
            }

            var exactCulture = repository.GetCultureById(token);
            if (exactCulture is not null)
            {
                MaskRange(phrasePassBuffer, tokenMatch.Index, tokenMatch.Length);
                explicitCultureIdTokens.Add((exactCulture.StringId, token));
            }
        }

        // Pass 2: Deterministic phrase matching over normalized Turkish & English localized troop names.
        var normalizedLowerTr = NormalizeTurkishText(new string(phrasePassBuffer));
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

        // Pass 3: Culture-level resolution (e.g., "Dağ Haydutları hangi birliklere yükseltilebilir?").
        // Only matches culture terms outside spans already claimed by exact individual troops or StringIds.
        void AddCultureGroup(string cultureId, string matchedTerm)
        {
            if (!matchedCultureIds.Add(cultureId))
            {
                return;
            }

            var activeCombatTroops = repository.GetByCulture(cultureId)
                .Where(t => t.TroopKind == TroopKind.CombatTroop)
                .OrderByDescending(t => rosterById.TryGetValue(t.StringId, out var r) ? r.Count : 0)
                .ThenBy(t => t.DerivedBaseTier ?? int.MaxValue)
                .ThenBy(t => repository.GetLocalizedName(t.StringId, "tr"), StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.StringId, StringComparer.Ordinal)
                .ToArray();

            var includedForCulture = 0;
            var cultureTruncated = false;

            foreach (var troop in activeCombatTroops)
            {
                if (matchedIds.Contains(troop.StringId))
                {
                    includedForCulture++;
                    continue;
                }

                if (matchedTroops.Count >= MaxMatchedTroops)
                {
                    cultureTruncated = true;
                    isTruncated = true;
                    break;
                }

                matchedIds.Add(troop.StringId);
                matchedTroops.Add(troop);
                includedForCulture++;
            }

            if (activeCombatTroops.Length > includedForCulture)
            {
                cultureTruncated = true;
                isTruncated = true;
            }

            var cultureDisplayTr = _metadataProvider.ResolveCultureDisplayName(cultureId) ?? cultureId;
            var noticeTr = activeCombatTroops.Length == 0
                ? $"'{cultureDisplayTr}' kültürü için statik veride aktif savaşçı birlik tanımı bulunamadı."
                : cultureTruncated
                    ? $"'{cultureDisplayTr}' tek bir birlik değil, birden fazla birlik türü içeren bir kültürdür (toplam {activeCombatTroops.Length} aktif savaşçı birlik türünden ilk {includedForCulture} tanesi dahil edildi; oyuncu ordusundaki birliklere öncelik verildi)."
                    : $"'{cultureDisplayTr}' tek bir birlik değil, {activeCombatTroops.Length} farklı aktif savaşçı birlik türü içeren bir kültürdür.";

            matchedCultures.Add(new AdvisorMatchedCultureGroup(
                CultureId: cultureId,
                CultureDisplayNameTr: cultureDisplayTr,
                MatchedTerm: matchedTerm,
                TotalActiveCombatTroopCount: activeCombatTroops.Length,
                IncludedTroopCount: includedForCulture,
                IsTruncated: cultureTruncated,
                NoticeTr: noticeTr));
        }

        foreach (var (cultureId, term) in explicitCultureIdTokens)
        {
            AddCultureGroup(cultureId, term);
        }

        // Pass 3: Multi-stage Turkish/diacritic/alias/fuzzy & multi-entity resolution over the COMPLETE GameData catalog
        // via TroopEntityResolver BEFORE broad culture-group expansion so misrecognized troop phrases like
        // "valandiya öncüsü" or "vlandiya öncü" resolve to the exact troop instead of flooding with culture defaults.
        var maskedQuestion = new string(phrasePassBuffer).Trim();
        if (_entityResolver is not null && maskedQuestion.Length >= 3)
        {
            var resolvedQuery = _entityResolver.ResolveQuestion(maskedQuestion);
            normalizedInterpretation = resolvedQuery.NormalizedInterpretation;

            foreach (var item in resolvedQuery.Items)
            {
                if (item.MatchKind == EntityMatchKind.Ambiguous && item.AmbiguousCandidates.Count > 0)
                {
                    var ambKey = item.RawExpression;
                    var candidateInfos = item.AmbiguousCandidates
                        .Take(MaxAmbiguousCandidates)
                        .Select(t => new AdvisorAmbiguousTroopCandidate(
                            StringId: t.StringId,
                            LocalizedName: repository.GetLocalizedName(t.StringId, "tr"),
                            KindLabelTr: FormatTurkishKind(t.TroopKind),
                            RoleLabelTr: FormatTurkishRole(t.TroopRole),
                            DerivedBaseTier: t.DerivedBaseTier))
                        .ToArray();

                    if (item.AmbiguousCandidates.Count > MaxAmbiguousCandidates)
                    {
                        isTruncated = true;
                    }

                    var candidateIdSig = string.Join('|', candidateInfos.Select(c => c.StringId));
                    var alreadyAdded = ambiguousMatches.Any(a =>
                        string.Equals(string.Join('|', a.Candidates.Select(c => c.StringId)), candidateIdSig, StringComparison.Ordinal));
                    if (!alreadyAdded && ambiguousTerms.Add(ambKey))
                    {
                        ambiguousMatches.Add(new AdvisorAmbiguousTroopMatch(
                            MatchedTerm: ambKey,
                            Candidates: Array.AsReadOnly(candidateInfos)));
                    }

                    var summaries = candidateInfos.Select(c =>
                    {
                        var cultureTr = repository.TryGetById(c.StringId, out var def) && def is not null
                            ? (_metadataProvider.ResolveCultureDisplayName(def.CultureId) ?? def.CultureId ?? "Genel")
                            : "Genel";
                        return $"{c.LocalizedName} ({c.StringId}, {cultureTr}, {c.RoleLabelTr}, T{c.DerivedBaseTier?.ToString(CultureInfo.InvariantCulture) ?? "?"})";
                    }).ToArray();

                    entityTraces.Add(new AdvisorEntityResolutionTrace(
                        RawExpression: item.RawExpression,
                        MatchKind: item.MatchKind.ToString(),
                        EntityType: item.EntityType.ToString(),
                        Confidence: item.Confidence,
                        ResolvedStringId: null,
                        ResolvedDisplayNameTr: null,
                        CandidateSummariesTr: Array.AsReadOnly(summaries),
                        ClarificationMessageTr: $"\"{item.RawExpression}\" ifadesi birden fazla birliğe karşılık geliyor. Şunlardan hangisini kastediyorsun?"));
                    continue;
                }

                if (item.EntityType == ResolvedEntityType.Troop && item.ResolvedTroop is not null)
                {
                    var troop = item.ResolvedTroop;
                    if (!matchedIds.Contains(troop.StringId))
                    {
                        if (matchedTroops.Count >= MaxMatchedTroops)
                        {
                            isTruncated = true;
                        }
                        else
                        {
                            matchedIds.Add(troop.StringId);
                            matchedTroops.Add(troop);
                        }
                    }

                    if (!entityTraces.Any(t => string.Equals(t.ResolvedStringId, troop.StringId, StringComparison.Ordinal)))
                    {
                        entityTraces.Add(new AdvisorEntityResolutionTrace(
                            RawExpression: item.RawExpression,
                            MatchKind: item.MatchKind.ToString(),
                            EntityType: item.EntityType.ToString(),
                            Confidence: item.Confidence,
                            ResolvedStringId: troop.StringId,
                            ResolvedDisplayNameTr: item.ResolvedDisplayNameTr ?? repository.GetLocalizedName(troop.StringId, "tr"),
                            CandidateSummariesTr: Array.Empty<string>(),
                            ClarificationMessageTr: null));
                    }
                    continue;
                }

                if (item.EntityType == ResolvedEntityType.Culture && !string.IsNullOrWhiteSpace(item.ResolvedCultureId))
                {
                    var hasTroopFromSameCulture = matchedTroops.Any(t =>
                        string.Equals(t.CultureId, item.ResolvedCultureId, StringComparison.Ordinal));
                    if (!hasTroopFromSameCulture || resolvedQuery.HasMultipleEntityExpressions)
                    {
                        AddCultureGroup(item.ResolvedCultureId!, item.RawExpression);
                        entityTraces.Add(new AdvisorEntityResolutionTrace(
                            RawExpression: item.RawExpression,
                            MatchKind: item.MatchKind.ToString(),
                            EntityType: item.EntityType.ToString(),
                            Confidence: item.Confidence,
                            ResolvedStringId: item.ResolvedCultureId,
                            ResolvedDisplayNameTr: item.ResolvedDisplayNameTr ?? (_metadataProvider.ResolveCultureDisplayName(item.ResolvedCultureId) ?? item.ResolvedCultureId),
                            CandidateSummariesTr: Array.Empty<string>(),
                            ClarificationMessageTr: null));
                    }
                    continue;
                }

                if (item.MatchKind == EntityMatchKind.NoMatch && hasUpgradeIntent && !string.IsNullOrWhiteSpace(item.RawExpression))
                {
                    entityTraces.Add(new AdvisorEntityResolutionTrace(
                        RawExpression: item.RawExpression,
                        MatchKind: nameof(EntityMatchKind.NoMatch),
                        EntityType: nameof(ResolvedEntityType.Unknown),
                        Confidence: 0.0,
                        ResolvedStringId: null,
                        ResolvedDisplayNameTr: null,
                        CandidateSummariesTr: Array.Empty<string>(),
                        ClarificationMessageTr: $"\"{item.RawExpression}\" ifadesi statik GameData kataloğunda hiçbir birlikle eşleştirilemedi."));
                }
            }
        }

        // Pass 4: Fallback culture-group resolution for uncovered culture phrases (only when Pass 2/3 did not already
        // match a specific troop from that culture inside the question).
        if (normalizedLowerTr.Length >= 3)
        {
            foreach (var cultureTerm in _indexedCultureTerms)
            {
                if (!TryFindBoundedPhrase(normalizedLowerTr, cultureTerm.NormalizedTerm, out var spanStart, out var spanEnd, allowShortTurkishSuffix: true))
                {
                    continue;
                }

                if (IsCoveredByExistingSpan(coveredSpans, spanStart, spanEnd))
                {
                    continue;
                }

                if (matchedTroops.Any(t => string.Equals(t.CultureId, cultureTerm.CultureId, StringComparison.Ordinal)))
                {
                    continue;
                }

                coveredSpans.Add((spanStart, spanEnd));
                AddCultureGroup(cultureTerm.CultureId, cultureTerm.DisplayTerm);
            }
        }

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
            IsTruncated: isTruncated,
            MatchedCultures: Array.AsReadOnly(matchedCultures.ToArray()),
            EntityResolutions: Array.AsReadOnly(entityTraces.ToArray()),
            NormalizedInterpretation: normalizedInterpretation);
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

    private static bool TryFindBoundedPhrase(
        string text,
        string phrase,
        out int start,
        out int end,
        bool allowShortTurkishSuffix = false)
    {
        var searchFrom = 0;
        var allowTurkishSuffix = allowShortTurkishSuffix || (phrase.Contains(' ') && phrase.Length >= 8);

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

                // Allow short agglutinative Turkish suffix (e.g., "vlandiya öncüsünü", "dağ haydutu", "dağ haydutlarının").
                if (allowTurkishSuffix)
                {
                    var suffixEnd = phraseEnd;
                    while (suffixEnd < text.Length && char.IsLetter(text[suffixEnd]) && (suffixEnd - phraseEnd) <= 7)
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

    private static void MaskRange(char[] buffer, int start, int length)
    {
        var end = Math.Min(buffer.Length, start + length);
        for (var i = Math.Max(0, start); i < end; i++)
        {
            buffer[i] = ' ';
        }
    }

    private static IReadOnlyList<IndexedCultureTerm> BuildNormalizedCultureIndex(
        ITroopRepository repository,
        IGameDataMetadataProvider metadataProvider)
    {
        var seen = new Dictionary<string, IndexedCultureTerm>(StringComparer.Ordinal);

        void AddTerm(string? rawTerm, string cultureId, string displayTerm)
        {
            if (string.IsNullOrWhiteSpace(rawTerm))
            {
                return;
            }

            var norm = NormalizeTurkishText(rawTerm);
            if (norm.Length < 4 || seen.ContainsKey(norm))
            {
                return;
            }

            seen[norm] = new IndexedCultureTerm(norm, cultureId, displayTerm);
        }

        foreach (var culture in repository.GetAllCultures())
        {
            var displayTr = metadataProvider.ResolveCultureDisplayName(culture.StringId) ?? culture.FallbackNameEn;
            AddTerm(displayTr, culture.StringId, displayTr);
            AddTerm(culture.FallbackNameEn, culture.StringId, displayTr);

            // Derive Turkish singular stem for plural culture labels (e.g., "Dağ Haydutları" -> "Dağ Haydut",
            // "Deniz Yağmacıları" -> "Deniz Yağmacı", "Çapulcular" -> "Çapulcu") so inflected forms like
            // "Dağ Haydutu" cleanly resolve to mountain_bandits without hardcoding per-troop exceptions.
            var normTr = NormalizeTurkishText(displayTr);
            foreach (var pluralSuffix in new[] { "ları", "leri", "lar", "ler" })
            {
                if (normTr.EndsWith(pluralSuffix, StringComparison.Ordinal) && normTr.Length - pluralSuffix.Length >= 5)
                {
                    var stem = normTr[..^pluralSuffix.Length];
                    AddTerm(stem, culture.StringId, displayTr);
                    break;
                }
            }
        }

        var ordered = seen.Values
            .OrderByDescending(t => t.NormalizedTerm.Length)
            .ThenBy(t => t.NormalizedTerm, StringComparer.Ordinal)
            .ToArray();

        return Array.AsReadOnly(ordered);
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

    private sealed record IndexedCultureTerm(
        string NormalizedTerm,
        string CultureId,
        string DisplayTerm);
}
