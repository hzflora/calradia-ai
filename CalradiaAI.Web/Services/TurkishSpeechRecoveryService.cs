using System.Globalization;
using System.Text.RegularExpressions;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Speech;

namespace CalradiaAI.Web.Services;

public enum SpeechRecoveryAction
{
    ProceedAutomatically = 0,
    RequireConfirmation = 1,
    RejectLowConfidence = 2
}

public sealed record RecoveredSpeechEntity(
    string Category,
    string CanonicalId,
    string CanonicalName,
    string RawToken,
    double Confidence,
    bool WasCorrected);

public sealed record SpeechConfidenceDetails(
    double? AcousticConfidence,
    double EntityConfidence,
    double IntentConfidence,
    double? NoSpeechProbability,
    string SummaryTr);

public sealed record SpeechRecoveryResult(
    string RawTranscript,
    string? NormalizedInterpretation,
    string EffectiveQuestion,
    string DetectedIntent,
    IReadOnlyList<RecoveredSpeechEntity> ResolvedEntities,
    IReadOnlyList<string> AmbiguousCandidates,
    SpeechConfidenceDetails Confidence,
    SpeechRecoveryAction Action,
    string? ConfirmationPromptTr,
    string? UserMessageTr,
    bool ShouldAttemptSecondPass,
    IReadOnlyList<string> SecondPassVocabularyCandidates,
    bool WasSemanticallyRecovered);

public interface ITurkishSpeechRecoveryService
{
    SpeechRecoveryResult Analyze(
        WhisperTranscriptionResult transcription,
        bool isSecondPass = false);
}

/// <summary>
/// Domain-aware, zero-LLM Turkish speech recovery, phonetic entity matcher, and semantic intent verifier.
/// Reuses the single <see cref="SnapshotStore"/> (settlements/kingdoms) and <see cref="IGameDataRepositoryProvider"/>
/// (troops/cultures) without creating duplicate catalogs.
/// Strictly separates acoustic confidence, entity confidence, and intent confidence, and pauses for user
/// confirmation (or rejects) before spending any Gemini API quota on uncertain transcripts.
/// </summary>
public sealed class TurkishSpeechRecoveryService : ITurkishSpeechRecoveryService
{
    public const string LowConfidenceMessageTr =
        "Sorunu tam anlayamadım. Bir kez daha konuşabilir veya yazabilirsin.";

    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "bu", "su", "bir", "ve", "veya", "ya", "da", "de", "mi", "mu", "miyim", "muyum",
        "mıyım", "mı", "ne", "nedir", "nasil", "nasıl", "hangi", "hangileri", "hangilerini",
        "kac", "kaç", "icin", "için", "ile", "olarak", "gore", "göre", "simdi", "şimdi",
        "suan", "anda", "mevcut", "icinde", "içinde", "bulundugum", "bulunduğum",
        "sehir", "sehri", "sehrine", "sehrini", "kale", "kaleyi", "kaleye",
        "ordu", "ordum", "ordumun", "ordumu", "birlik", "birligim", "birligime", "birligimde",
        "asker", "askerler", "askerlerim", "esir", "esirler", "esirlerim", "esirlerden",
        "savas", "savasi", "savasta", "yuksel", "yukseltilebilir", "yukseltebilirim",
        "katabilirim", "alabilirim", "kazanirim", "saldirmali", "salalim", "seyhini", "sehre",
        "durumu", "durum", "var", "yok", "neler", "kim", "kimin", "daha", "cok", "az"
    };

    // Bounded known Turkish phonetic confusions strictly within Bannerlord domain frames (never global autocorrect).
    private static readonly string[] CorruptedCityNouns = ["seyhini", "seyhine", "seyhi", "sehini", "sehine", "serini", "serine"];
    private static readonly string[] IntactCityNouns = ["sehrine", "sehrini", "sehri", "sehre", "sehir", "kalesine", "kalesini", "kalesi", "kaleye", "kale"];
    private static readonly string[] CorruptedAssaultVerbs = ["salalim", "salali", "saldirim", "saldirali", "saldirma", "sallalim", "sadalim"];
    private static readonly string[] IntactAssaultVerbs = ["saldirmali", "saldirsam", "saldirabilir", "kusatmali", "kusatsam", "kusatabilir", "alabilir miyim", "ele gecirebilir", "fethedebilir"];

    // Fallback well-known Calradia town/castle names used ONLY when live V6/V7 snapshot has not arrived yet.
    private static readonly (string Id, string Name)[] FallbackMajorSettlements =
    [
        ("town_EW2", "Lageta"),
        ("town_ES2", "Poros"),
        ("town_EW1", "Jalmarys"),
        ("town_EW3", "Rhotae"),
        ("town_EW4", "Zeonica"),
        ("town_EW5", "Amitatys"),
        ("town_EN1", "Epicrotea"),
        ("town_EN2", "Diathma"),
        ("town_EN3", "Saneopa"),
        ("town_ES1", "Lycaron"),
        ("town_ES3", "Vostrum"),
        ("town_V1", "Sargot"),
        ("town_V2", "Charas"),
        ("town_V3", "Pravend"),
        ("town_V4", "Ocs Hall"),
        ("town_V5", "Rovalt"),
        ("town_V6", "Galend"),
        ("town_B1", "Marunath"),
        ("town_B2", "Dunglanys"),
        ("town_B3", "Pen Cannoc"),
        ("town_B4", "Seonon"),
        ("town_S1", "Revyl"),
        ("town_S2", "Varcheg"),
        ("town_S3", "Balgard"),
        ("town_S4", "Omor"),
        ("town_K1", "Makeb"),
        ("town_K2", "Chaikand"),
        ("town_K3", "Baltakhand"),
        ("town_A1", "Quyaz"),
        ("town_A2", "Sanala"),
        ("town_A3", "Hubyar")
    ];

    private static readonly (string Id, string Name)[] FallbackKingdoms =
    [
        ("empire_w", "Batı İmparatorluğu"),
        ("empire", "Kuzey İmparatorluğu"),
        ("empire_s", "Güney İmparatorluğu"),
        ("vlandia", "Vlandiya"),
        ("battania", "Batanya"),
        ("sturgia", "Sturgiya"),
        ("khuzait", "Kuzait"),
        ("aserai", "Aseray")
    ];

    private readonly SnapshotStore _snapshotStore;
    private readonly IGameDataRepositoryProvider _repositoryProvider;
    private readonly object _resolverGate = new();
    private ITroopRepository? _cachedResolverRepo;
    private TroopEntityResolver? _cachedResolver;

    public TurkishSpeechRecoveryService(
        SnapshotStore snapshotStore,
        IGameDataRepositoryProvider repositoryProvider)
    {
        _snapshotStore = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
        _repositoryProvider = repositoryProvider ?? throw new ArgumentNullException(nameof(repositoryProvider));
    }

    private TroopEntityResolver? GetOrCreateResolver(ITroopRepository? repo)
    {
        if (repo is null)
        {
            return null;
        }

        lock (_resolverGate)
        {
            if (_cachedResolver is not null && ReferenceEquals(_cachedResolverRepo, repo))
            {
                return _cachedResolver;
            }

            _cachedResolverRepo = repo;
            _cachedResolver = new TroopEntityResolver(repo);
            return _cachedResolver;
        }
    }

    public SpeechRecoveryResult Analyze(
        WhisperTranscriptionResult transcription,
        bool isSecondPass = false)
    {
        ArgumentNullException.ThrowIfNull(transcription);

        var raw = transcription.RawTranscript?.Trim() ?? string.Empty;
        var acoustic = transcription.AverageTokenProbability;
        var noSpeech = transcription.NoSpeechProbability;

        // 1. Immediate rejection for empty or overwhelmingly non-speech / ultra-low acoustic gibberish.
        if (raw.Length < 3 ||
            (noSpeech.HasValue && noSpeech.Value >= 0.82 && (!acoustic.HasValue || acoustic.Value < 0.45)))
        {
            return BuildReject(raw, acoustic, noSpeech, "Unknown", Array.Empty<RecoveredSpeechEntity>(), Array.Empty<string>(), LowConfidenceMessageTr);
        }

        var folded = TurkishTextNormalizer.FoldWithApostropheStem(raw);
        var tokens = TurkishTextNormalizer.Tokenize(folded);
        if (tokens.Length == 0)
        {
            return BuildReject(raw, acoustic, noSpeech, "Unknown", Array.Empty<RecoveredSpeechEntity>(), Array.Empty<string>(), LowConfidenceMessageTr);
        }

        // Gather authoritative entity registries (live V6/V7 snapshot first; fallback major settlements/kingdoms if waiting).
        var settlements = GetSettlementRegistry();
        var kingdoms = GetKingdomRegistry();
        var troopRepo = _repositoryProvider.Repository;

        var resolvedEntities = new List<RecoveredSpeechEntity>();
        var ambiguousCandidates = new List<string>();
        var secondPassCandidates = new List<string>();

        // 2. Domain entity & phonetic matching (settlements, factions/kingdoms, troops).
        var settlementMatch = MatchSettlement(raw, tokens, settlements, ambiguousCandidates, secondPassCandidates);
        if (settlementMatch is not null)
        {
            resolvedEntities.Add(settlementMatch);
        }

        var troopRecovery = MatchTroopsAndAliases(raw, tokens, troopRepo, ambiguousCandidates, secondPassCandidates);
        resolvedEntities.AddRange(troopRecovery.Entities);

        var kingdomMatch = MatchKingdom(folded, tokens, kingdoms);
        if (kingdomMatch is not null)
        {
            resolvedEntities.Add(kingdomMatch);
        }

        // If genuine ambiguity was discovered across multiple plausible entities, do NOT guess or call Gemini!
        if (ambiguousCandidates.Count > 1 && resolvedEntities.Count == 0)
        {
            var uniqueAmb = ambiguousCandidates.Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            var ambMsg = $"Söylediğin ifade birden fazla aday ile eşleşiyor: {string.Join(", ", uniqueAmb)}. Hangisini kastediyorsun?";
            return new SpeechRecoveryResult(
                RawTranscript: raw,
                NormalizedInterpretation: null,
                EffectiveQuestion: raw,
                DetectedIntent: "Unknown",
                ResolvedEntities: Array.Empty<RecoveredSpeechEntity>(),
                AmbiguousCandidates: uniqueAmb,
                Confidence: new SpeechConfidenceDetails(acoustic, 0.40, 0.35, noSpeech, "Belirsiz varlık adayları"),
                Action: SpeechRecoveryAction.RejectLowConfidence,
                ConfirmationPromptTr: null,
                UserMessageTr: ambMsg,
                ShouldAttemptSecondPass: !isSecondPass && secondPassCandidates.Count > 0,
                SecondPassVocabularyCandidates: secondPassCandidates.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray(),
                WasSemanticallyRecovered: false);
        }

        // 3. Semantic Intent & Verb-Frame Recovery (Workstream F3).
        var (detectedIntent, intentConfidence, proposedInterpretation, wasSemanticallyRecovered, hadCorruptedVerbOrNoun) =
            RecoverSemanticIntent(raw, folded, tokens, settlementMatch, troopRecovery, kingdomMatch);

        var entityConfidence = resolvedEntities.Count > 0
            ? resolvedEntities.Max(e => e.Confidence)
            : (intentConfidence >= 0.78 ? 0.85 : 0.40);

        var hasAnyCorrection = wasSemanticallyRecovered || resolvedEntities.Any(e => e.WasCorrected);
        var effectiveQuestion = !string.IsNullOrWhiteSpace(proposedInterpretation) ? proposedInterpretation! : raw;

        // 4. Separate confidence & confirmation policy (Workstream F4).
        // Very low acoustic probability with weak domain support -> reject cleanly.
        if (acoustic.HasValue && acoustic.Value < 0.32 && intentConfidence < 0.70)
        {
            return BuildReject(raw, acoustic, noSpeech, detectedIntent, resolvedEntities, ambiguousCandidates, LowConfidenceMessageTr,
                shouldSecondPass: !isSecondPass && secondPassCandidates.Count > 0,
                secondPassCandidates: secondPassCandidates);
        }

        // Unintelligible non-domain noise with zero recognized intent and very short/garbled tokens -> reject cleanly.
        if (detectedIntent == "Unknown" && resolvedEntities.Count == 0 &&
            ((acoustic.HasValue && acoustic.Value < 0.50) || IsLikelyGarbledTranscript(folded, tokens)))
        {
            return BuildReject(raw, acoustic, noSpeech, "Unknown", resolvedEntities, ambiguousCandidates, LowConfidenceMessageTr,
                shouldSecondPass: !isSecondPass && secondPassCandidates.Count > 0,
                secondPassCandidates: secondPassCandidates);
        }

        // Medium confidence OR semantic/verb corruption recovery (e.g. "Legeda şeyhini salalım mı?" -> "Lageta şehrine saldırmalı mıyım?")
        // MUST ask user confirmation BEFORE calling Gemini!
        var requiresConfirmation =
            (hadCorruptedVerbOrNoun && !string.IsNullOrWhiteSpace(proposedInterpretation)) ||
            (hasAnyCorrection && (entityConfidence < 0.88 || intentConfidence < 0.85 || (acoustic.HasValue && acoustic.Value < 0.65))) ||
            (acoustic.HasValue && acoustic.Value >= 0.32 && acoustic.Value < 0.52 && intentConfidence >= 0.65);

        if (requiresConfirmation && !string.IsNullOrWhiteSpace(proposedInterpretation))
        {
            var confirmPrompt = $"Bunu mu demek istediniz: \"{proposedInterpretation}\"";
            var shouldSecondPass = !isSecondPass &&
                                   (secondPassCandidates.Count > 0 || (acoustic.HasValue && acoustic.Value < 0.60));
            return new SpeechRecoveryResult(
                RawTranscript: raw,
                NormalizedInterpretation: proposedInterpretation,
                EffectiveQuestion: proposedInterpretation,
                DetectedIntent: detectedIntent,
                ResolvedEntities: Array.AsReadOnly(resolvedEntities.ToArray()),
                AmbiguousCandidates: Array.AsReadOnly(ambiguousCandidates.ToArray()),
                Confidence: new SpeechConfidenceDetails(acoustic, Math.Round(entityConfidence, 2), Math.Round(intentConfidence, 2), noSpeech, "Orta güven — onay gerekli"),
                Action: SpeechRecoveryAction.RequireConfirmation,
                ConfirmationPromptTr: confirmPrompt,
                UserMessageTr: confirmPrompt,
                ShouldAttemptSecondPass: shouldSecondPass,
                SecondPassVocabularyCandidates: secondPassCandidates.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray(),
                WasSemanticallyRecovered: wasSemanticallyRecovered);
        }

        // High confidence -> proceed automatically while keeping RawTranscript and NormalizedInterpretation distinct.
        var autoInterpretation = hasAnyCorrection && !string.Equals(effectiveQuestion, raw, StringComparison.Ordinal)
            ? effectiveQuestion
            : null;
        var secondPassNeededOnWeakAcoustic = !isSecondPass &&
                                             acoustic.HasValue &&
                                             acoustic.Value < 0.55 &&
                                             secondPassCandidates.Count > 0;

        return new SpeechRecoveryResult(
            RawTranscript: raw,
            NormalizedInterpretation: autoInterpretation,
            EffectiveQuestion: effectiveQuestion,
            DetectedIntent: detectedIntent,
            ResolvedEntities: Array.AsReadOnly(resolvedEntities.ToArray()),
            AmbiguousCandidates: Array.AsReadOnly(ambiguousCandidates.ToArray()),
            Confidence: new SpeechConfidenceDetails(acoustic, Math.Round(entityConfidence, 2), Math.Round(intentConfidence, 2), noSpeech, "Yüksek güven"),
            Action: SpeechRecoveryAction.ProceedAutomatically,
            ConfirmationPromptTr: null,
            UserMessageTr: null,
            ShouldAttemptSecondPass: secondPassNeededOnWeakAcoustic,
            SecondPassVocabularyCandidates: secondPassCandidates.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray(),
            WasSemanticallyRecovered: wasSemanticallyRecovered);
    }

    private IReadOnlyList<(string Id, string Name)> GetSettlementRegistry()
    {
        var state = _snapshotStore.GetCurrentState();
        var live = state.Snapshot?.WorldContext?.Settlements;
        if (live is { Count: > 0 })
        {
            return live.Select(s => (s.SettlementId, s.Name)).ToArray();
        }
        return FallbackMajorSettlements;
    }

    private IReadOnlyList<(string Id, string Name)> GetKingdomRegistry()
    {
        var state = _snapshotStore.GetCurrentState();
        var live = state.Snapshot?.WorldContext?.Kingdoms;
        if (live is { Count: > 0 })
        {
            return live.Select(k => (k.KingdomId, k.Name)).ToArray();
        }
        return FallbackKingdoms;
    }

    private static RecoveredSpeechEntity? MatchSettlement(
        string raw,
        string[] foldedTokens,
        IReadOnlyList<(string Id, string Name)> settlements,
        List<string> ambiguousCandidates,
        List<string> secondPassCandidates)
    {
        var foldedFull = TurkishTextNormalizer.FoldWithApostropheStem(raw);

        // Pass 1: Exact / normalized settlement name in transcript.
        foreach (var s in settlements)
        {
            var sFolded = TurkishTextNormalizer.FoldDiacritics(s.Name);
            if (sFolded.Length < 3) continue;
            foreach (var tok in foldedTokens)
            {
                var stems = TurkishTextNormalizer.GetConservativeStemVariants(tok);
                if (stems.Any(st => string.Equals(st, sFolded, StringComparison.Ordinal)))
                {
                    return new RecoveredSpeechEntity("Settlement", s.Id, s.Name, tok, 0.98, WasCorrected: !string.Equals(tok, sFolded, StringComparison.Ordinal));
                }
            }
            if (sFolded.Contains(' ') && foldedFull.Contains(sFolded, StringComparison.Ordinal))
            {
                return new RecoveredSpeechEntity("Settlement", s.Id, s.Name, s.Name, 0.98, WasCorrected: false);
            }
        }

        // Pass 2: Bounded Turkish phonetic + Damerau-Levenshtein matching against candidate tokens
        // (evaluating BOTH raw token and conservative stems so names ending in -da/-de like "Legeda" are never over-stripped!).
        var bestMatches = new List<(string Id, string Name, string RawToken, double Score)>();
        foreach (var tok in foldedTokens)
        {
            if (tok.Length < 4 || StopWords.Contains(tok)) continue;
            var variants = TurkishTextNormalizer.GetConservativeStemVariants(tok);

            foreach (var s in settlements)
            {
                var sFolded = TurkishTextNormalizer.FoldDiacritics(s.Name);
                if (sFolded.Length < 4 || sFolded.Contains(' ')) continue;

                double bestVariantScore = 0.0;
                foreach (var variant in variants)
                {
                    if (variant.Length < 4 || StopWords.Contains(variant)) continue;
                    if (Math.Abs(sFolded.Length - variant.Length) > 2) continue;

                    var phoneticSim = TurkishTextNormalizer.ComputeTurkishPhoneticSimilarity(variant, sFolded);
                    var editDist = TurkishTextNormalizer.ComputeDamerauLevenshteinDistance(variant, sFolded);
                    if (phoneticSim >= 0.72 && editDist <= 3 && phoneticSim > bestVariantScore)
                    {
                        bestVariantScore = phoneticSim;
                    }
                }

                if (bestVariantScore >= 0.72)
                {
                    bestMatches.Add((s.Id, s.Name, tok, bestVariantScore));
                }
            }
        }

        if (bestMatches.Count == 0)
        {
            return null;
        }

        bestMatches.Sort((a, b) => b.Score.CompareTo(a.Score));
        foreach (var c in bestMatches.Take(4))
        {
            secondPassCandidates.Add(c.Name);
        }

        var top = bestMatches[0];
        var closeContenders = bestMatches
            .Where(m => !string.Equals(m.Id, top.Id, StringComparison.Ordinal) && (top.Score - m.Score) < 0.08)
            .ToArray();

        if (closeContenders.Length > 0)
        {
            ambiguousCandidates.Add(top.Name);
            foreach (var c in closeContenders.Take(3))
            {
                ambiguousCandidates.Add(c.Name);
            }
            return null;
        }

        return new RecoveredSpeechEntity(
            Category: "Settlement",
            CanonicalId: top.Id,
            CanonicalName: top.Name,
            RawToken: top.RawToken,
            Confidence: Math.Min(0.92, top.Score),
            WasCorrected: true);
    }

    private sealed record TroopMatchBundle(
        IReadOnlyList<RecoveredSpeechEntity> Entities,
        string? RewrittenPhrase,
        bool AppliedCorrection);

    private TroopMatchBundle MatchTroopsAndAliases(
        string raw,
        string[] foldedTokens,
        ITroopRepository? repo,
        List<string> ambiguousCandidates,
        List<string> secondPassCandidates)
    {
        var entities = new List<RecoveredSpeechEntity>();
        var applied = false;
        var rewritten = raw;

        // Check centralized domain aliases (e.g. "valandiya" -> "Vlandiya", "eskiya" -> "eşkıya").
        var rawTokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < rawTokens.Length; i++)
        {
            var cleanTok = rawTokens[i].Trim(',', '.', '?', '!', ';', ':');
            var tokFolded = TurkishTextNormalizer.FoldWithApostropheStem(cleanTok);
            if (TurkishTextNormalizer.DomainTokenAliases.TryGetValue(tokFolded, out var aliased))
            {
                var trDisplay = MapAliasedFactionOrTermTr(aliased);
                if (!string.IsNullOrWhiteSpace(trDisplay))
                {
                    rewritten = ReplaceTokenPreservePunctuation(rewritten, cleanTok, trDisplay);
                    applied = true;
                    secondPassCandidates.Add(trDisplay);
                }
            }
        }

        var resolver = GetOrCreateResolver(repo);
        if (resolver is not null)
        {
            var resolverResult = resolver.ResolveQuestion(rewritten);
            foreach (var res in resolverResult.Items)
            {
                if (res.MatchKind is EntityMatchKind.Exact or EntityMatchKind.StrongNormalized or EntityMatchKind.Alias or EntityMatchKind.ProbableFuzzy &&
                    res.ResolvedTroop is not null)
                {
                    var wasCorr = applied || res.MatchKind is EntityMatchKind.Alias or EntityMatchKind.ProbableFuzzy;
                    var canonicalName = !string.IsNullOrWhiteSpace(res.ResolvedDisplayNameTr)
                        ? res.ResolvedDisplayNameTr!
                        : (res.ResolvedTroop.FallbackNameEn ?? res.ResolvedTroop.StringId);
                    entities.Add(new RecoveredSpeechEntity(
                        Category: "Troop",
                        CanonicalId: res.ResolvedTroop.StringId,
                        CanonicalName: canonicalName,
                        RawToken: res.RawExpression,
                        Confidence: res.Confidence,
                        WasCorrected: wasCorr));
                    secondPassCandidates.Add(canonicalName);
                }
                else if (res.MatchKind == EntityMatchKind.Ambiguous)
                {
                    foreach (var cand in res.AmbiguousCandidates.Take(4))
                    {
                        var label = repo!.TryGetLocalizedName(cand.StringId, "tr") ?? cand.FallbackNameEn ?? cand.StringId;
                        ambiguousCandidates.Add(label);
                        secondPassCandidates.Add(label);
                    }
                }
            }
        }

        return new TroopMatchBundle(entities, applied ? rewritten : null, applied);
    }

    private static RecoveredSpeechEntity? MatchKingdom(
        string folded,
        string[] tokens,
        IReadOnlyList<(string Id, string Name)> kingdoms)
    {
        foreach (var k in kingdoms)
        {
            var kf = TurkishTextNormalizer.FoldDiacritics(k.Name);
            if (kf.Length >= 4 && folded.Contains(kf, StringComparison.Ordinal))
            {
                return new RecoveredSpeechEntity("Kingdom", k.Id, k.Name, k.Name, 0.95, WasCorrected: false);
            }
        }
        return null;
    }

    private static (string Intent, double IntentConfidence, string? ProposedInterpretation, bool WasSemanticallyRecovered, bool HadCorruptedVerbOrNoun)
        RecoverSemanticIntent(
            string raw,
            string folded,
            string[] tokens,
            RecoveredSpeechEntity? settlement,
            TroopMatchBundle troopBundle,
            RecoveredSpeechEntity? kingdom)
    {
        var hasCorruptedCityNoun = ContainsAnyTokenOrPhrase(folded, CorruptedCityNouns);
        var hasIntactCityNoun = ContainsAnyTokenOrPhrase(folded, IntactCityNouns);
        var hasCorruptedAssaultVerb = ContainsAnyTokenOrPhrase(folded, CorruptedAssaultVerbs);
        var hasIntactAssaultVerb = ContainsAnyTokenOrPhrase(folded, IntactAssaultVerbs);

        // 1. Settlement Assault Feasibility recovery (covers "Legeda şeyhini salalım mı?" -> "Lageta şehrine saldırmalı mıyım?"
        //    and "Poroz'a saldırmalı mıyım?" -> "Poros'a saldırmalı mıyım?").
        if (settlement is not null && (hasIntactAssaultVerb || hasCorruptedAssaultVerb))
        {
            var corruptedAction = hasCorruptedCityNoun || hasCorruptedAssaultVerb;
            string proposed;
            if (hasCorruptedCityNoun || hasIntactCityNoun || hasCorruptedAssaultVerb)
            {
                proposed = $"{settlement.CanonicalName} şehrine saldırmalı mıyım?";
            }
            else
            {
                // Preserve intact question wording, substituting only the canonical settlement name.
                proposed = ReplaceSettlementToken(raw, settlement);
            }

            var intentConf = corruptedAction ? 0.78 : 0.94;
            return ("SettlementAssaultFeasibility", intentConf, proposed, WasSemanticallyRecovered: corruptedAction || settlement.WasCorrected, HadCorruptedVerbOrNoun: corruptedAction);
        }

        // 2. Settlement status (e.g., "Poros'un garnizonu kaç asker?")
        if (settlement is not null && (hasIntactCityNoun || hasCorruptedCityNoun || folded.Contains("garnizon", StringComparison.Ordinal) || folded.Contains("milis", StringComparison.Ordinal) || folded.Contains("sur", StringComparison.Ordinal)))
        {
            var proposed = settlement.WasCorrected ? ReplaceSettlementToken(raw, settlement) : null;
            return ("SettlementStatus", hasCorruptedCityNoun ? 0.76 : 0.92, proposed, WasSemanticallyRecovered: settlement.WasCorrected || hasCorruptedCityNoun, HadCorruptedVerbOrNoun: hasCorruptedCityNoun);
        }

        // 3. Battle tactical analysis (e.g., "Şu anda içinde bulunduğum savaşı nasıl kazanırım?")
        if (folded.Contains("savas", StringComparison.Ordinal) &&
            (folded.Contains("kazan", StringComparison.Ordinal) || folded.Contains("icinde bulundugum", StringComparison.Ordinal) ||
             folded.Contains("bu savas", StringComparison.Ordinal) || folded.Contains("dusman", StringComparison.Ordinal) ||
             folded.Contains("formasyon", StringComparison.Ordinal) || folded.Contains("suvari", StringComparison.Ordinal)))
        {
            return ("BattleTacticalAnalysis", 0.92, null, false, false);
        }

        // 4. Prisoner recruitment (e.g., "Esirlerimden hangilerini birliğime katabilirim?")
        if (folded.Contains("esir", StringComparison.Ordinal) || folded.Contains("tutsak", StringComparison.Ordinal))
        {
            return ("PrisonerRecruitment", 0.92, null, false, false);
        }

        // 5. Party upgrade availability (e.g., "Birliğimde hangi askerleri yükseltebilirim?")
        if ((folded.Contains("birligim", StringComparison.Ordinal) || folded.Contains("ordum", StringComparison.Ordinal) || folded.Contains("yukseltmeye hazir", StringComparison.Ordinal)) &&
            (folded.Contains("yuksel", StringComparison.Ordinal) || folded.Contains("terfi", StringComparison.Ordinal)))
        {
            return ("PartyUpgradeAvailability", 0.92, null, false, false);
        }

        // 6. Troop upgrade (covers "Valandiya öncüsü hangi birliklere yükseltilebilir?" -> "Vlandiya Öncüsü hangi birliklere yükseltilebilir?")
        if (folded.Contains("yuksel", StringComparison.Ordinal) || folded.Contains("terfi", StringComparison.Ordinal) ||
            folded.Contains("hangi birliklere", StringComparison.Ordinal) || folded.Contains("birlik agac", StringComparison.Ordinal))
        {
            var proposed = troopBundle.RewrittenPhrase;
            if (troopBundle.Entities.Count == 1 && troopBundle.Entities[0].WasCorrected)
            {
                var troopName = troopBundle.Entities[0].CanonicalName;
                if (proposed is null)
                {
                    proposed = ReplaceTokenPreservePunctuation(raw, troopBundle.Entities[0].RawToken, troopName);
                }
                else
                {
                    // Capitalize canonical troop name cleanly if present folded.
                    proposed = NormalizeTroopCasing(proposed, troopName);
                }
            }
            var hadMissingVerb = !folded.Contains("yuksel", StringComparison.Ordinal) && !folded.Contains("terfi", StringComparison.Ordinal);
            if (hadMissingVerb && proposed is not null && !proposed.Contains("yükselt", StringComparison.OrdinalIgnoreCase))
            {
                proposed = proposed.TrimEnd('.', '?', ' ') + " yükseltilebilir?";
            }

            return ("TroopUpgrade", hadMissingVerb ? 0.78 : 0.93, proposed, WasSemanticallyRecovered: troopBundle.AppliedCorrection || hadMissingVerb, HadCorruptedVerbOrNoun: hadMissingVerb);
        }

        // 7. Kingdom war decision
        if (kingdom is not null && (folded.Contains("savas", StringComparison.Ordinal) || folded.Contains("baris", StringComparison.Ordinal) || folded.Contains("diploma", StringComparison.Ordinal)))
        {
            return ("KingdomWarDecision", 0.92, null, false, false);
        }

        // 8. Army analysis (e.g., "Ordumun mevcut durumu nasıl?")
        if (folded.Contains("ordum", StringComparison.Ordinal) || folded.Contains("birligim", StringComparison.Ordinal) || folded.Contains("kompozisyon", StringComparison.Ordinal))
        {
            return ("ArmyAnalysis", 0.90, null, false, false);
        }

        // 9. Game mechanic
        if (folded.Contains("nedir", StringComparison.Ordinal) || folded.Contains("nasil yapilir", StringComparison.Ordinal) || folded.Contains("nasil calisir", StringComparison.Ordinal) || folded.Contains("kalkan duvari", StringComparison.Ordinal))
        {
            return ("GameMechanic", 0.92, null, false, false);
        }

        return ("Unknown", 0.45, troopBundle.RewrittenPhrase, troopBundle.AppliedCorrection, false);
    }

    private static SpeechRecoveryResult BuildReject(
        string raw,
        double? acoustic,
        double? noSpeech,
        string intent,
        IReadOnlyList<RecoveredSpeechEntity> entities,
        IReadOnlyList<string> ambiguous,
        string userMessageTr,
        bool shouldSecondPass = false,
        IReadOnlyList<string>? secondPassCandidates = null)
    {
        return new SpeechRecoveryResult(
            RawTranscript: raw,
            NormalizedInterpretation: null,
            EffectiveQuestion: raw,
            DetectedIntent: intent,
            ResolvedEntities: entities,
            AmbiguousCandidates: ambiguous,
            Confidence: new SpeechConfidenceDetails(acoustic, entities.Count > 0 ? entities.Max(e => e.Confidence) : 0.0, 0.20, noSpeech, "Düşük güven — reddedildi"),
            Action: SpeechRecoveryAction.RejectLowConfidence,
            ConfirmationPromptTr: null,
            UserMessageTr: userMessageTr,
            ShouldAttemptSecondPass: shouldSecondPass,
            SecondPassVocabularyCandidates: secondPassCandidates?.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray() ?? Array.Empty<string>(),
            WasSemanticallyRecovered: false);
    }

    private static bool IsLikelyGarbledTranscript(string folded, string[] tokens)
    {
        if (tokens.Length == 1 && tokens[0].Length <= 3) return true;
        // Single short phrase with no question words, no Bannerlord terms, and repeated characters/nonsense.
        var hasQuestionSignal = folded.Contains("mi", StringComparison.Ordinal) ||
                                folded.Contains("mu", StringComparison.Ordinal) ||
                                folded.Contains("ne", StringComparison.Ordinal) ||
                                folded.Contains("nasil", StringComparison.Ordinal) ||
                                folded.Contains("hangi", StringComparison.Ordinal) ||
                                folded.Contains("kac", StringComparison.Ordinal) ||
                                folded.Contains("kim", StringComparison.Ordinal);
        return !hasQuestionSignal && tokens.Length <= 2;
    }

    private static bool ContainsAnyTokenOrPhrase(string folded, string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (folded.Contains(needles[i], StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string ReplaceSettlementToken(string raw, RecoveredSpeechEntity settlement)
    {
        if (string.IsNullOrWhiteSpace(settlement.RawToken)) return raw;
        var pattern = $@"\b{Regex.Escape(settlement.RawToken)}";
        var replaced = Regex.Replace(raw, pattern, settlement.CanonicalName, RegexOptions.IgnoreCase);
        if (!string.Equals(replaced, raw, StringComparison.Ordinal)) return replaced;

        // Also try matching with diacritics / apostrophe prefix.
        var words = raw.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var wf = TurkishTextNormalizer.FoldWithApostropheStem(words[i]);
            if (string.Equals(wf, settlement.RawToken, StringComparison.Ordinal))
            {
                var aposIdx = words[i].IndexOf('\'');
                if (aposIdx < 0) aposIdx = words[i].IndexOf('’');
                words[i] = aposIdx > 0
                    ? settlement.CanonicalName + words[i][aposIdx..]
                    : settlement.CanonicalName;
                break;
            }
        }
        return string.Join(' ', words);
    }

    private static string ReplaceTokenPreservePunctuation(string text, string oldToken, string newToken)
    {
        if (string.IsNullOrWhiteSpace(oldToken)) return text;
        var idx = text.IndexOf(oldToken, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return text;
        return text[..idx] + newToken + text[(idx + oldToken.Length)..];
    }

    private static string NormalizeTroopCasing(string text, string canonicalTroopName)
    {
        var idx = text.IndexOf(canonicalTroopName, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            return text[..idx] + canonicalTroopName + text[(idx + canonicalTroopName.Length)..];
        }
        return text;
    }

    private static string? MapAliasedFactionOrTermTr(string aliasedFolded) => aliasedFolded switch
    {
        "vlandiya" => "Vlandiya",
        "batanya" => "Batanya",
        "sturgiya" => "Sturgiya",
        "kuzait" => "Kuzait",
        "aseray" => "Aseray",
        "imparatorluk" => "İmparatorluk",
        "eskiya" => "eşkıya",
        "oncusu" => "Öncüsü",
        "haydut" => "haydut",
        "capulcu" => "çapulcu",
        _ => null
    };
}
