using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

public enum EntityMatchKind
{
    Exact = 0,
    StrongNormalized = 1,
    Alias = 2,
    ProbableFuzzy = 3,
    Ambiguous = 4,
    NoMatch = 5
}

public enum ResolvedEntityType
{
    Unknown = 0,
    Troop = 1,
    Culture = 2
}

public sealed record TroopEntityResolutionItem(
    string RawExpression,
    string NormalizedExpression,
    EntityMatchKind MatchKind,
    ResolvedEntityType EntityType,
    double Confidence,
    TroopDefinition? ResolvedTroop,
    string? ResolvedCultureId,
    string? ResolvedDisplayNameTr,
    IReadOnlyList<TroopDefinition> AmbiguousCandidates);

public sealed record TroopQueryResolutionResult(
    string RawQuestion,
    string? NormalizedInterpretation,
    bool HasMultipleEntityExpressions,
    IReadOnlyList<TroopEntityResolutionItem> Items);

/// <summary>
/// Cached, deterministic, multi-stage Turkish &amp; English game-entity resolver operating directly
/// over the shared singleton <see cref="ITroopRepository"/> (zero duplicate troop database).
/// Resolves single and multi-entity troop/culture queries against the full catalog regardless
/// of whether a troop exists in the player's current party.
/// </summary>
public sealed class TroopEntityResolver
{
    public const double MinFuzzyConfidence = 0.78;
    public const double MinFuzzyDisambiguationMargin = 0.08;
    public const int MaxAllowedEditDistance = 2;

    private static readonly Regex QueryIntentTailRegex = new(
        @"\b(hangi\s+birliklere|hangi\s+birliğe|hangi\s+birlik|neye\s+yükselt|neye\s+yukselt|neye\s+dönüş|neye\s+donus|yükseltilebilir|yukseltilebilir|yükseltilir|yukseltilir|yükseltme\s+seçenekleri|yukseltme\s+secenekleri|yükseltme\s+ağacı|yukseltme\s+agaci|yükseltme\s+yolları|yukseltme\s+yollari|yükseltme|yukseltme|birlik\s+ağacı|birlik\s+agaci|dönüşür|donusur|terfi\s+eder|terfi|sonraki\s+seviyesi|sonraki\s+birliği|ne\s+gerekir|ne\s+lazım|nasıl\s+yükseltilir|neler|nedir|göster|goster|hakkında|hakkinda)\b.*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LeadingFillerRegex = new(
        @"^(peki|lütfen|lutfen|bana|söyle|soyle|bir|bu|şu|su|acaba|oyunda|bannerlordda|bannerlord'da)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> NonEntityStopWords = new(StringComparer.Ordinal)
    {
        "bu", "su", "bir", "birlik", "birligi", "birligin", "birlikler", "asker", "askeri", "askerin",
        "askerler", "askerlerin", "ordu", "ordum", "ordumda", "ordumun", "ordunun", "kadro",
        "hangi", "neler", "nedir", "nasil", "kac", "var", "mi", "mu", "mı", "mü", "ve", "veya", "ya", "da", "ile",
        "icin", "goster", "soyle", "hakkinda", "seviye", "seviyesi", "sonraki", "yukseltme", "terfi",
        "agaci", "agacini", "yollari", "secenekleri", "kultur", "kulturu", "kulturundeki", "sehir", "kale",
        "garnizon", "milis", "saldirsam", "alabilir", "kusatmak", "savunmasi", "guclu", "gucum", "yeter",
        "durum", "ozet", "kompozisyon", "kompozisyonu", "mevcut", "canli", "yarali", "esir", "esirler",
        "kahraman", "kahramanlar", "calisma", "zamani"
    };

    private readonly ITroopRepository _repository;
    private readonly Func<string, string?> _cultureDisplayNameResolver;

    private readonly Dictionary<string, IReadOnlyList<TroopDefinition>> _exactTrLower;
    private readonly Dictionary<string, IReadOnlyList<TroopDefinition>> _exactFolded;
    private readonly IReadOnlyList<IndexedTroopNameEntry> _foldedEntries;
    private readonly Dictionary<string, CultureIndexEntry> _cultureByFoldedKey;
    private readonly IReadOnlyList<CultureIndexEntry> _cultureEntries;

    public TroopEntityResolver(
        ITroopRepository repository,
        Func<string, string?>? cultureDisplayNameResolver = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _cultureDisplayNameResolver = cultureDisplayNameResolver ?? (id =>
        {
            var c = _repository.GetCultureById(id);
            return c?.FallbackNameEn ?? id;
        });

        (_exactTrLower, _exactFolded, _foldedEntries) = BuildTroopIndexes(_repository);
        (_cultureByFoldedKey, _cultureEntries) = BuildCultureIndexes(_repository, _cultureDisplayNameResolver);
    }

    /// <summary>
    /// Resolves a single entity expression (e.g., "valandiya öncüsü", "eşkiya", "vlandian_vanguard")
    /// through the 5 controlled matching stages against the complete GameData catalog.
    /// </summary>
    public TroopEntityResolutionItem ResolveExpression(string rawExpression)
    {
        var raw = rawExpression?.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return NoMatch(raw, string.Empty);
        }

        // Stage 1a: Exact canonical StringId (case-sensitive).
        if (_repository.TryGetById(raw, out var exactById) && exactById is not null)
        {
            return new TroopEntityResolutionItem(
                RawExpression: raw,
                NormalizedExpression: raw,
                MatchKind: EntityMatchKind.Exact,
                EntityType: ResolvedEntityType.Troop,
                Confidence: 1.0,
                ResolvedTroop: exactById,
                ResolvedCultureId: exactById.CultureId,
                ResolvedDisplayNameTr: _repository.GetLocalizedName(exactById.StringId, "tr"),
                AmbiguousCandidates: Array.Empty<TroopDefinition>());
        }

        var exactCultureById = _repository.GetCultureById(raw);
        if (exactCultureById is not null)
        {
            var disp = _cultureDisplayNameResolver(exactCultureById.StringId) ?? exactCultureById.FallbackNameEn;
            return new TroopEntityResolutionItem(
                RawExpression: raw,
                NormalizedExpression: raw,
                MatchKind: EntityMatchKind.Exact,
                EntityType: ResolvedEntityType.Culture,
                Confidence: 1.0,
                ResolvedTroop: null,
                ResolvedCultureId: exactCultureById.StringId,
                ResolvedDisplayNameTr: disp,
                AmbiguousCandidates: Array.Empty<TroopDefinition>());
        }

        var normTr = TurkishTextNormalizer.NormalizeTurkish(raw);
        var folded = TurkishTextNormalizer.FoldWithApostropheStem(raw);
        if (folded.Length < 2)
        {
            return NoMatch(raw, folded);
        }

        // Stage 1b & 2: Exact / Turkish case-insensitive canonical name match.
        if (_exactTrLower.TryGetValue(normTr, out var trMatches))
        {
            var isExactCasing = trMatches.Any(t =>
                string.Equals(_repository.TryGetLocalizedName(t.StringId, "tr"), raw, StringComparison.Ordinal) ||
                string.Equals(t.FallbackNameEn, raw, StringComparison.Ordinal));
            return BuildTroopMatchResult(
                raw,
                normTr,
                isExactCasing ? EntityMatchKind.Exact : EntityMatchKind.StrongNormalized,
                confidence: isExactCasing ? 1.0 : 0.98,
                trMatches);
        }

        // Stage 3: Diacritic-normalized exact match (e.g., "eşkiya" -> "Eşkıya", "vlandiya oncusu" -> "Vlandiya Öncüsü").
        if (_exactFolded.TryGetValue(folded, out var foldedMatches))
        {
            return BuildTroopMatchResult(
                raw,
                folded,
                EntityMatchKind.StrongNormalized,
                confidence: 0.96,
                foldedMatches);
        }

        // Stage 3b: Exact culture match before alias/fuzzy (e.g., "Vlandiya", "Dağ Haydutları").
        if (_cultureByFoldedKey.TryGetValue(folded, out var exactCulture))
        {
            return BuildCultureMatchResult(raw, folded, EntityMatchKind.StrongNormalized, 0.96, exactCulture);
        }

        // Stage 4: Centralized domain aliases + Turkish inflection stem normalization.
        var (aliased, appliedAlias) = TurkishTextNormalizer.ApplyDomainAliases(folded);
        if (appliedAlias)
        {
            if (_exactFolded.TryGetValue(aliased, out var aliasTroopMatches))
            {
                return BuildTroopMatchResult(raw, aliased, EntityMatchKind.Alias, 0.93, aliasTroopMatches);
            }

            if (_cultureByFoldedKey.TryGetValue(aliased, out var aliasCulture))
            {
                return BuildCultureMatchResult(raw, aliased, EntityMatchKind.Alias, 0.93, aliasCulture);
            }
        }

        // Try stemming the last token for Turkish case suffixes (e.g., "vlandiya oncusunun" -> "vlandiya oncusu", "eskiyanin" -> "eskiya").
        var candidateBasis = appliedAlias ? aliased : folded;
        var stemmedMatch = TryResolveByLastTokenStem(raw, candidateBasis, appliedAlias);
        if (stemmedMatch is not null)
        {
            return stemmedMatch;
        }

        // Stage 4b: Narrowly bounded intra-word corrupted-character recovery (e.g. "Vlandiya ?ncüsü",
        // "Vlandiya \uFFFDncüsü", or "E?kıya") ONLY when '?' or U+FFFD appears adjacent to a letter.
        // Never modifies raw user text and never maps arbitrary question marks to arbitrary entities.
        if (ContainsIntraWordCorruption(raw))
        {
            var recovered = TryResolveIntraWordCorruptedCandidate(raw);
            if (recovered is not null)
            {
                return recovered;
            }
        }

        // Stage 5: Bounded token-based & Damerau-Levenshtein fuzzy match with strict confidence thresholds.
        return TryResolveFuzzy(raw, candidateBasis, appliedAlias);
    }

    /// <summary>
    /// Extracts and resolves one or more entity expressions from a natural-language question,
    /// supporting unambiguous separators (`/`, `,`, and `ve`) without mangling ordinary sentences.
    /// </summary>
    public TroopQueryResolutionResult ResolveQuestion(string? question)
    {
        var rawQuestion = question?.Trim() ?? string.Empty;
        if (rawQuestion.Length == 0)
        {
            return new TroopQueryResolutionResult(rawQuestion, null, false, Array.Empty<TroopEntityResolutionItem>());
        }

        var segments = ExtractCandidateEntitySegments(rawQuestion);
        if (segments.Count == 0)
        {
            return new TroopQueryResolutionResult(rawQuestion, null, false, Array.Empty<TroopEntityResolutionItem>());
        }

        var items = new List<TroopEntityResolutionItem>(segments.Count);
        var seenResolvedKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var segment in segments)
        {
            var resolved = ResolveExpression(segment);
            if (resolved.MatchKind == EntityMatchKind.NoMatch)
            {
                // If the full segment had extra surrounding words (e.g., "vlandiya öncüsü için"),
                // try scanning meaningful n-grams inside this segment before concluding NoMatch.
                var subMatches = ScanSegmentSubphrases(segment);
                if (subMatches.Count > 0)
                {
                    foreach (var sub in subMatches)
                    {
                        var key = BuildDedupKey(sub);
                        if (key is null || seenResolvedKeys.Add(key))
                        {
                            items.Add(sub);
                        }
                    }
                    continue;
                }
            }

            var itemKey = BuildDedupKey(resolved);
            if (itemKey is null || seenResolvedKeys.Add(itemKey))
            {
                items.Add(resolved);
            }
        }

        // Build optional normalized interpretation only when at least one entity resolved cleanly.
        var resolvedNames = items
            .Where(i => i.MatchKind is EntityMatchKind.Exact or EntityMatchKind.StrongNormalized or EntityMatchKind.Alias or EntityMatchKind.ProbableFuzzy)
            .Select(i => i.ResolvedDisplayNameTr)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToArray();

        var normalizedInterpretation = resolvedNames.Length > 0
            ? string.Join(" / ", resolvedNames)
            : null;

        return new TroopQueryResolutionResult(
            RawQuestion: rawQuestion,
            NormalizedInterpretation: normalizedInterpretation,
            HasMultipleEntityExpressions: segments.Count > 1,
            Items: Array.AsReadOnly(items.ToArray()));
    }

    /// <summary>
    /// Extracts candidate entity segments from a question using unambiguous separators (`/`, `,`, `ve`)
    /// after stripping trailing upgrade/tree query clauses ONLY on a temporary working copy.
    /// </summary>
    internal List<string> ExtractCandidateEntitySegments(string question)
    {
        var working = question.Trim().TrimEnd('?', '!', '.', ':', ';');
        working = QueryIntentTailRegex.Replace(working, string.Empty).Trim();
        working = LeadingFillerRegex.Replace(working, string.Empty).Trim();

        if (working.Length == 0)
        {
            working = question.Trim().TrimEnd('?', '!', '.', ':', ';');
        }

        // Check if the trimmed head itself is a direct known entity or multi-entity expression.
        var segments = new List<string>();
        var rawParts = SplitOnUnambiguousSeparators(working);

        foreach (var part in rawParts)
        {
            var cleaned = CleanEntitySegment(part);
            if (cleaned.Length >= 3 && !IsPureStopWordPhrase(cleaned))
            {
                segments.Add(cleaned);
            }
        }

        return segments;
    }

    private List<string> SplitOnUnambiguousSeparators(string text)
    {
        // Step 1: Slash and comma are clear entity-list separators in troop questions.
        var primary = text.Split(new[] { '/', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(primary.Length);

        foreach (var chunk in primary)
        {
            var trimmed = chunk.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            // Step 2: Split on standalone Turkish conjunction " ve " ONLY if the whole chunk is NOT itself
            // a known troop name AND both sides contain non-stop-word entity tokens.
            var foldedWhole = TurkishTextNormalizer.FoldWithApostropheStem(trimmed);
            if (_exactFolded.ContainsKey(foldedWhole))
            {
                result.Add(trimmed);
                continue;
            }

            var veParts = Regex.Split(trimmed, @"\s+ve\s+", RegexOptions.IgnoreCase);
            if (veParts.Length > 1 && veParts.All(p =>
                {
                    var c = CleanEntitySegment(p);
                    return c.Length >= 3 && !IsPureStopWordPhrase(c);
                }))
            {
                foreach (var vp in veParts)
                {
                    result.Add(vp.Trim());
                }
            }
            else
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    private List<TroopEntityResolutionItem> ScanSegmentSubphrases(string segment)
    {
        var matches = new List<TroopEntityResolutionItem>();
        var folded = TurkishTextNormalizer.FoldWithApostropheStem(segment);
        var tokens = TurkishTextNormalizer.Tokenize(folded);
        if (tokens.Length <= 1)
        {
            return matches;
        }

        var used = new bool[tokens.Length];
        // Scan longest contiguous n-grams (up to 4 tokens) down to 1 token.
        var maxN = Math.Min(4, tokens.Length);
        for (var n = maxN; n >= 1; n--)
        {
            for (var start = 0; start <= tokens.Length - n; start++)
            {
                var overlaps = false;
                for (var k = start; k < start + n; k++)
                {
                    if (used[k])
                    {
                        overlaps = true;
                        break;
                    }
                }
                if (overlaps) continue;

                var phraseTokens = new string[n];
                Array.Copy(tokens, start, phraseTokens, 0, n);
                var phrase = string.Join(' ', phraseTokens);
                if (phrase.Length < 4 || IsPureStopWordPhrase(phrase))
                {
                    continue;
                }

                // Skip single-token fuzzy matching inside long prose to avoid false positives;
                // require exact, normalized, alias, or multi-token fuzzy.
                var res = ResolveExpression(phrase);
                if (res.MatchKind is EntityMatchKind.Exact or EntityMatchKind.StrongNormalized or EntityMatchKind.Alias or EntityMatchKind.Ambiguous ||
                    (res.MatchKind == EntityMatchKind.ProbableFuzzy && (n >= 2 || res.Confidence >= 0.85)))
                {
                    matches.Add(res);
                    for (var k = start; k < start + n; k++)
                    {
                        used[k] = true;
                    }
                }
            }
        }

        return matches;
    }

    private TroopEntityResolutionItem? TryResolveByLastTokenStem(string raw, string foldedQuery, bool appliedAlias)
    {
        var tokens = TurkishTextNormalizer.Tokenize(foldedQuery);
        if (tokens.Length == 0)
        {
            return null;
        }

        var lastToken = tokens[^1];
        var stemVariants = TurkishTextNormalizer.GetConservativeStemVariants(lastToken);
        var matchKind = appliedAlias ? EntityMatchKind.Alias : EntityMatchKind.StrongNormalized;

        for (var i = 1; i < stemVariants.Count; i++)
        {
            var candidateTokens = (string[])tokens.Clone();
            candidateTokens[^1] = stemVariants[i];
            var candidatePhrase = string.Join(' ', candidateTokens);

            if (_exactFolded.TryGetValue(candidatePhrase, out var troopMatches))
            {
                return BuildTroopMatchResult(raw, candidatePhrase, matchKind, 0.92, troopMatches);
            }

            if (_cultureByFoldedKey.TryGetValue(candidatePhrase, out var cultureMatch))
            {
                return BuildCultureMatchResult(raw, candidatePhrase, matchKind, 0.92, cultureMatch);
            }

            var (reAliased, reApplied) = TurkishTextNormalizer.ApplyDomainAliases(candidatePhrase);
            if (reApplied)
            {
                if (_exactFolded.TryGetValue(reAliased, out var aliasTroopMatches))
                {
                    return BuildTroopMatchResult(raw, reAliased, EntityMatchKind.Alias, 0.90, aliasTroopMatches);
                }

                if (_cultureByFoldedKey.TryGetValue(reAliased, out var aliasCultureMatch))
                {
                    return BuildCultureMatchResult(raw, reAliased, EntityMatchKind.Alias, 0.90, aliasCultureMatch);
                }
            }
        }

        // Also handle Turkish possessive suffix lost on troop name (e.g., "vlandiya oncu" -> "vlandiya oncusu").
        if (tokens.Length >= 2)
        {
            var prefixMatches = _foldedEntries
                .Where(e => e.Tokens.Length == tokens.Length &&
                            e.Tokens[0] == tokens[0] &&
                            e.Tokens[^1].StartsWith(lastToken, StringComparison.Ordinal) &&
                            e.Tokens[^1].Length - lastToken.Length <= 3)
                .ToArray();

            if (prefixMatches.Length == 1)
            {
                return BuildTroopMatchResult(raw, prefixMatches[0].FoldedName, matchKind, 0.91, prefixMatches[0].Troops);
            }
        }

        return null;
    }

    internal static bool ContainsIntraWordCorruption(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch == '\uFFFD')
            {
                return true;
            }

            if (ch == '?')
            {
                var nextIsLetter = i + 1 < raw.Length && char.IsLetter(raw[i + 1]);
                if (nextIsLetter)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private TroopEntityResolutionItem? TryResolveIntraWordCorruptedCandidate(string raw)
    {
        const char Wildcard = '\u001A';
        var lower = raw.ToLower(TurkishTextNormalizer.TurkishCulture);
        var sb = new System.Text.StringBuilder(lower.Length);
        var prevSpace = false;
        var totalWildcards = 0;

        for (var i = 0; i < lower.Length; i++)
        {
            var ch = lower[i];
            if (ch == '\uFFFD' || (ch == '?' && i + 1 < lower.Length && char.IsLetter(lower[i + 1])))
            {
                sb.Append(Wildcard);
                prevSpace = false;
                totalWildcards++;
            }
            else if (char.IsLetterOrDigit(ch))
            {
                sb.Append(FoldSingleTurkishChar(ch));
                prevSpace = false;
            }
            else if (!prevSpace && sb.Length > 0)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        if (totalWildcards == 0 || totalWildcards > 2)
        {
            return null;
        }

        var patternTokens = sb.ToString().Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (patternTokens.Length == 0)
        {
            return null;
        }

        // Guard: every token containing a wildcard must have at least 3 non-wildcard characters
        // so short arbitrary wildcards like "??" or "a?" can never match arbitrarily.
        foreach (var pt in patternTokens)
        {
            var wc = 0;
            foreach (var c in pt)
            {
                if (c == Wildcard) wc++;
            }

            if (wc > 0 && (pt.Length - wc) < 3)
            {
                return null;
            }
        }

        var matchingEntries = new List<IndexedTroopNameEntry>();
        foreach (var entry in _foldedEntries)
        {
            if (entry.Tokens.Length != patternTokens.Length)
            {
                continue;
            }

            var allTokensMatch = true;
            for (var t = 0; t < patternTokens.Length; t++)
            {
                var pt = patternTokens[t];
                var et = entry.Tokens[t];
                if (pt.Length != et.Length)
                {
                    allTokensMatch = false;
                    break;
                }

                for (var c = 0; c < pt.Length; c++)
                {
                    if (pt[c] != Wildcard && pt[c] != et[c])
                    {
                        allTokensMatch = false;
                        break;
                    }
                }

                if (!allTokensMatch)
                {
                    break;
                }
            }

            if (allTokensMatch)
            {
                matchingEntries.Add(entry);
            }
        }

        if (matchingEntries.Count == 0)
        {
            return null;
        }

        // Require a single canonical folded name match (e.g., "vlandiya oncusu" -> 1 troop,
        // or "eskiya" -> exact ambiguous Eşkıya group). Never pick arbitrarily across different troop names!
        if (matchingEntries.Count > 1)
        {
            return null;
        }

        var matched = matchingEntries[0];
        return BuildTroopMatchResult(
            raw,
            matched.FoldedName,
            EntityMatchKind.ProbableFuzzy,
            confidence: 0.90,
            matched.Troops);
    }

    private static char FoldSingleTurkishChar(char ch) => ch switch
    {
        'ı' or 'î' or 'ï' or 'í' or 'ì' => 'i',
        'ş' => 's',
        'ğ' => 'g',
        'ü' or 'û' or 'ú' or 'ù' => 'u',
        'ö' or 'ô' or 'ó' or 'ò' => 'o',
        'ç' => 'c',
        'â' or 'á' or 'à' or 'ä' => 'a',
        'ê' or 'é' or 'è' or 'ë' => 'e',
        _ => ch
    };

    private TroopEntityResolutionItem TryResolveFuzzy(string raw, string queryFolded, bool appliedAlias)
    {
        var queryTokens = TurkishTextNormalizer.Tokenize(queryFolded);
        if (queryTokens.Length == 0 || queryFolded.Length < 4 || IsPureStopWordPhrase(queryFolded))
        {
            return NoMatch(raw, queryFolded);
        }

        // First check fuzzy culture match ONLY for single-token or culture-like phrases where no troop is closer.
        CultureIndexEntry? bestCulture = null;
        double bestCultureScore = 0.0;
        foreach (var culture in _cultureEntries)
        {
            if (Math.Abs(culture.FoldedKey.Length - queryFolded.Length) > MaxAllowedEditDistance)
            {
                continue;
            }

            var dist = TurkishTextNormalizer.ComputeDamerauLevenshteinDistance(queryFolded, culture.FoldedKey);
            if (dist <= MaxAllowedEditDistance)
            {
                var sim = TurkishTextNormalizer.ComputeSimilarity(queryFolded, culture.FoldedKey);
                if (sim > bestCultureScore)
                {
                    bestCultureScore = sim;
                    bestCulture = culture;
                }
            }
        }

        // Evaluate troop candidates with strict token-count & edit-distance bounds.
        var scored = new List<(IndexedTroopNameEntry Entry, double Score)>();
        foreach (var entry in _foldedEntries)
        {
            if (entry.FoldedName.Length < 4)
            {
                continue;
            }

            // Require close token counts to prevent wild cross-length matches.
            if (Math.Abs(entry.Tokens.Length - queryTokens.Length) > 1)
            {
                continue;
            }

            double score;
            if (queryTokens.Length == 1 && entry.Tokens.Length == 1)
            {
                if (Math.Abs(entry.FoldedName.Length - queryFolded.Length) > MaxAllowedEditDistance)
                {
                    continue;
                }

                var dist = TurkishTextNormalizer.ComputeDamerauLevenshteinDistance(queryFolded, entry.FoldedName);
                if (dist > MaxAllowedEditDistance)
                {
                    continue;
                }

                score = TurkishTextNormalizer.ComputeSimilarity(queryFolded, entry.FoldedName);
            }
            else
            {
                score = ComputeMultiTokenSimilarity(queryTokens, entry.Tokens, queryFolded, entry.FoldedName);
            }

            if (score >= MinFuzzyConfidence)
            {
                scored.Add((entry, score));
            }
        }

        if (scored.Count == 0)
        {
            if (bestCulture is not null && bestCultureScore >= 0.80)
            {
                return BuildCultureMatchResult(
                    raw,
                    bestCulture.FoldedKey,
                    appliedAlias ? EntityMatchKind.Alias : EntityMatchKind.ProbableFuzzy,
                    bestCultureScore,
                    bestCulture);
            }

            return NoMatch(raw, queryFolded);
        }

        // Prefer active combat troops over obsolete/template/non-combat if scores tie.
        scored.Sort((a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            if (cmp != 0) return cmp;
            var aCombat = a.Entry.Troops.Any(t => t.TroopKind == TroopKind.CombatTroop) ? 1 : 0;
            var bCombat = b.Entry.Troops.Any(t => t.TroopKind == TroopKind.CombatTroop) ? 1 : 0;
            cmp = bCombat.CompareTo(aCombat);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Entry.FoldedName, b.Entry.FoldedName);
        });

        var top = scored[0];

        // If culture is a distinctly stronger match than any troop (e.g., "valandiya" alone -> Vlandiya culture), prefer culture.
        if (bestCulture is not null && bestCultureScore >= 0.84 && bestCultureScore > top.Score + 0.04)
        {
            return BuildCultureMatchResult(
                raw,
                bestCulture.FoldedKey,
                appliedAlias ? EntityMatchKind.Alias : EntityMatchKind.ProbableFuzzy,
                bestCultureScore,
                bestCulture);
        }

        // Check if runner-up troop entry is within disambiguation margin -> Ambiguous!
        var closeEntries = scored
            .Where(s => (top.Score - s.Score) < MinFuzzyDisambiguationMargin)
            .ToList();

        var distinctCandidates = CollectPreferredTroopCandidates(closeEntries.SelectMany(c => c.Entry.Troops));
        if (distinctCandidates.Count > 1)
        {
            return new TroopEntityResolutionItem(
                RawExpression: raw,
                NormalizedExpression: queryFolded,
                MatchKind: EntityMatchKind.Ambiguous,
                EntityType: ResolvedEntityType.Troop,
                Confidence: Math.Round(top.Score, 3),
                ResolvedTroop: null,
                ResolvedCultureId: null,
                ResolvedDisplayNameTr: null,
                AmbiguousCandidates: Array.AsReadOnly(distinctCandidates.ToArray()));
        }

        var winner = distinctCandidates[0];
        return new TroopEntityResolutionItem(
            RawExpression: raw,
            NormalizedExpression: top.Entry.FoldedName,
            MatchKind: EntityMatchKind.ProbableFuzzy,
            EntityType: ResolvedEntityType.Troop,
            Confidence: Math.Round(top.Score, 3),
            ResolvedTroop: winner,
            ResolvedCultureId: winner.CultureId,
            ResolvedDisplayNameTr: _repository.GetLocalizedName(winner.StringId, "tr"),
            AmbiguousCandidates: Array.Empty<TroopDefinition>());
    }

    private static double ComputeMultiTokenSimilarity(
        string[] queryTokens,
        string[] entryTokens,
        string queryFull,
        string entryFull)
    {
        var matchedSum = 0.0;
        var matchedCount = 0;

        foreach (var qt in queryTokens)
        {
            var bestTokenSim = 0.0;
            foreach (var et in entryTokens)
            {
                if (qt == et)
                {
                    bestTokenSim = 1.0;
                    break;
                }

                // Stem prefix tolerance (e.g. "oncu" vs "oncusu")
                if (qt.Length >= 4 && et.Length >= 4 &&
                    (et.StartsWith(qt, StringComparison.Ordinal) || qt.StartsWith(et, StringComparison.Ordinal)) &&
                    Math.Abs(et.Length - qt.Length) <= 3)
                {
                    bestTokenSim = Math.Max(bestTokenSim, 0.90);
                    continue;
                }

                if (Math.Abs(qt.Length - et.Length) <= MaxAllowedEditDistance)
                {
                    var dist = TurkishTextNormalizer.ComputeDamerauLevenshteinDistance(qt, et);
                    if (dist <= MaxAllowedEditDistance)
                    {
                        var sim = TurkishTextNormalizer.ComputeSimilarity(qt, et);
                        if (sim > bestTokenSim)
                        {
                            bestTokenSim = sim;
                        }
                    }
                }
            }

            if (bestTokenSim >= 0.72)
            {
                matchedCount++;
                matchedSum += bestTokenSim;
            }
        }

        if (matchedCount == 0)
        {
            return 0.0;
        }

        var denominator = Math.Max(queryTokens.Length, entryTokens.Length);
        var tokenScore = matchedSum / denominator;
        var fullScore = TurkishTextNormalizer.ComputeSimilarity(queryFull, entryFull);
        return (tokenScore * 0.70) + (fullScore * 0.30);
    }

    private TroopEntityResolutionItem BuildTroopMatchResult(
        string raw,
        string normalizedExpr,
        EntityMatchKind matchKind,
        double confidence,
        IReadOnlyList<TroopDefinition> troops)
    {
        var preferred = CollectPreferredTroopCandidates(troops);
        if (preferred.Count == 0)
        {
            return NoMatch(raw, normalizedExpr);
        }

        if (preferred.Count > 1)
        {
            return new TroopEntityResolutionItem(
                RawExpression: raw,
                NormalizedExpression: normalizedExpr,
                MatchKind: EntityMatchKind.Ambiguous,
                EntityType: ResolvedEntityType.Troop,
                Confidence: confidence,
                ResolvedTroop: null,
                ResolvedCultureId: null,
                ResolvedDisplayNameTr: null,
                AmbiguousCandidates: Array.AsReadOnly(preferred.ToArray()));
        }

        var single = preferred[0];
        return new TroopEntityResolutionItem(
            RawExpression: raw,
            NormalizedExpression: normalizedExpr,
            MatchKind: matchKind,
            EntityType: ResolvedEntityType.Troop,
            Confidence: confidence,
            ResolvedTroop: single,
            ResolvedCultureId: single.CultureId,
            ResolvedDisplayNameTr: _repository.GetLocalizedName(single.StringId, "tr"),
            AmbiguousCandidates: Array.Empty<TroopDefinition>());
    }

    private static TroopEntityResolutionItem BuildCultureMatchResult(
        string raw,
        string normalizedExpr,
        EntityMatchKind matchKind,
        double confidence,
        CultureIndexEntry culture)
    {
        return new TroopEntityResolutionItem(
            RawExpression: raw,
            NormalizedExpression: normalizedExpr,
            MatchKind: matchKind,
            EntityType: ResolvedEntityType.Culture,
            Confidence: confidence,
            ResolvedTroop: null,
            ResolvedCultureId: culture.CultureId,
            ResolvedDisplayNameTr: culture.DisplayNameTr,
            AmbiguousCandidates: Array.Empty<TroopDefinition>());
    }

    private static TroopEntityResolutionItem NoMatch(string raw, string normalized) =>
        new(
            RawExpression: raw,
            NormalizedExpression: normalized,
            MatchKind: EntityMatchKind.NoMatch,
            EntityType: ResolvedEntityType.Unknown,
            Confidence: 0.0,
            ResolvedTroop: null,
            ResolvedCultureId: null,
            ResolvedDisplayNameTr: null,
            AmbiguousCandidates: Array.Empty<TroopDefinition>());

    private static List<TroopDefinition> CollectPreferredTroopCandidates(IEnumerable<TroopDefinition> troops)
    {
        var dedup = new Dictionary<string, TroopDefinition>(StringComparer.Ordinal);
        foreach (var t in troops)
        {
            dedup[t.StringId] = t;
        }

        var all = dedup.Values.OrderBy(t => t.StringId, StringComparer.Ordinal).ToList();
        if (all.Count <= 1)
        {
            return all;
        }

        var active = all
            .Where(t => t.TroopKind != TroopKind.Obsolete && t.TroopKind != TroopKind.Template)
            .ToList();

        if (active.Count == 1)
        {
            return active;
        }

        var pool = active.Count > 1 ? active : all;

        // If combat troops exist alongside non-combat NPCs sharing the same name, prioritize combat troops,
        // while keeping ALL distinct active combat troops (e.g., all 4 "Eşkıya" combat units remain Ambiguous!).
        var combat = pool.Where(t => t.TroopKind == TroopKind.CombatTroop).ToList();
        return combat.Count > 0 ? combat : pool;
    }

    private static string CleanEntitySegment(string part)
    {
        var trimmed = part.Trim().Trim('?', '!', '.', ':', ';', '"', '\'', '(', ')');
        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        while (tokens.Count > 1 && NonEntityStopWords.Contains(TurkishTextNormalizer.FoldWithApostropheStem(tokens[0])))
        {
            tokens.RemoveAt(0);
        }

        while (tokens.Count > 1 && NonEntityStopWords.Contains(TurkishTextNormalizer.FoldWithApostropheStem(tokens[^1])))
        {
            tokens.RemoveAt(tokens.Count - 1);
        }

        return string.Join(' ', tokens).Trim();
    }

    private static bool IsPureStopWordPhrase(string phrase)
    {
        var folded = TurkishTextNormalizer.FoldWithApostropheStem(phrase);
        var tokens = TurkishTextNormalizer.Tokenize(folded);
        if (tokens.Length == 0)
        {
            return true;
        }

        foreach (var token in tokens)
        {
            if (!NonEntityStopWords.Contains(token))
            {
                return false;
            }
        }

        return true;
    }

    private static string? BuildDedupKey(TroopEntityResolutionItem item) => item.MatchKind switch
    {
        EntityMatchKind.NoMatch => "nomatch:" + item.NormalizedExpression,
        EntityMatchKind.Ambiguous => "amb:" + string.Join('|', item.AmbiguousCandidates.Select(c => c.StringId)),
        _ when item.EntityType == ResolvedEntityType.Troop && item.ResolvedTroop is not null => "troop:" + item.ResolvedTroop.StringId,
        _ when item.EntityType == ResolvedEntityType.Culture && item.ResolvedCultureId is not null => "culture:" + item.ResolvedCultureId,
        _ => null
    };

    private static (
        Dictionary<string, IReadOnlyList<TroopDefinition>> ExactTrLower,
        Dictionary<string, IReadOnlyList<TroopDefinition>> ExactFolded,
        IReadOnlyList<IndexedTroopNameEntry> FoldedEntries) BuildTroopIndexes(ITroopRepository repository)
    {
        var trMap = new Dictionary<string, List<TroopDefinition>>(StringComparer.Ordinal);
        var foldedMap = new Dictionary<string, List<TroopDefinition>>(StringComparer.Ordinal);

        void Register(string? name, TroopDefinition troop)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var normTr = TurkishTextNormalizer.NormalizeTurkish(name);
            if (normTr.Length >= 3)
            {
                if (!trMap.TryGetValue(normTr, out var trList))
                {
                    trList = new List<TroopDefinition>();
                    trMap[normTr] = trList;
                }
                if (!trList.Any(x => string.Equals(x.StringId, troop.StringId, StringComparison.Ordinal)))
                {
                    trList.Add(troop);
                }
            }

            var folded = TurkishTextNormalizer.FoldDiacritics(name);
            if (folded.Length >= 3)
            {
                if (!foldedMap.TryGetValue(folded, out var fList))
                {
                    fList = new List<TroopDefinition>();
                    foldedMap[folded] = fList;
                }
                if (!fList.Any(x => string.Equals(x.StringId, troop.StringId, StringComparison.Ordinal)))
                {
                    fList.Add(troop);
                }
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

        var exactTrRo = trMap.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<TroopDefinition>)Array.AsReadOnly(kv.Value.OrderBy(t => t.StringId, StringComparer.Ordinal).ToArray()),
            StringComparer.Ordinal);

        var exactFoldedRo = foldedMap.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<TroopDefinition>)Array.AsReadOnly(kv.Value.OrderBy(t => t.StringId, StringComparer.Ordinal).ToArray()),
            StringComparer.Ordinal);

        var foldedEntries = exactFoldedRo
            .Select(kv => new IndexedTroopNameEntry(kv.Key, TurkishTextNormalizer.Tokenize(kv.Key), kv.Value))
            .OrderByDescending(e => e.FoldedName.Length)
            .ThenBy(e => e.FoldedName, StringComparer.Ordinal)
            .ToArray();

        return (exactTrRo, exactFoldedRo, Array.AsReadOnly(foldedEntries));
    }

    private static (
        Dictionary<string, CultureIndexEntry> ByFolded,
        IReadOnlyList<CultureIndexEntry> Entries) BuildCultureIndexes(
        ITroopRepository repository,
        Func<string, string?> cultureDisplayNameResolver)
    {
        var map = new Dictionary<string, CultureIndexEntry>(StringComparer.Ordinal);

        void Add(string? term, string cultureId, string displayNameTr)
        {
            var folded = TurkishTextNormalizer.FoldDiacritics(term);
            if (folded.Length < 4 || map.ContainsKey(folded))
            {
                return;
            }

            map[folded] = new CultureIndexEntry(folded, cultureId, displayNameTr);
        }

        foreach (var culture in repository.GetAllCultures())
        {
            var disp = cultureDisplayNameResolver(culture.StringId) ?? culture.FallbackNameEn;
            Add(disp, culture.StringId, disp);
            Add(culture.FallbackNameEn, culture.StringId, disp);
            Add(culture.StringId, culture.StringId, disp);

            var foldedTr = TurkishTextNormalizer.FoldDiacritics(disp);
            foreach (var plural in new[] { "lari", "leri", "lar", "ler" })
            {
                if (foldedTr.EndsWith(plural, StringComparison.Ordinal) && foldedTr.Length - plural.Length >= 5)
                {
                    Add(foldedTr[..^plural.Length], culture.StringId, disp);
                    break;
                }
            }
        }

        var entries = map.Values
            .OrderByDescending(c => c.FoldedKey.Length)
            .ThenBy(c => c.FoldedKey, StringComparer.Ordinal)
            .ToArray();

        return (map, Array.AsReadOnly(entries));
    }

    private sealed record IndexedTroopNameEntry(
        string FoldedName,
        string[] Tokens,
        IReadOnlyList<TroopDefinition> Troops);

    private sealed record CultureIndexEntry(
        string FoldedKey,
        string CultureId,
        string DisplayNameTr);
}
