using System.Globalization;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IKingdomIntelligenceService
{
    AdvisorKingdomContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow);
}

/// <summary>
/// Deterministic kingdom entity resolver and strategic war-decision context builder.
/// Operates strictly on the atomic live V7 <see cref="CampaignSnapshot.WorldContext"/> snapshot,
/// reuses <see cref="TurkishTextNormalizer"/> (no duplicate normalizers), resolves explicitly named
/// kingdoms independently of player location, preserves null vs verified zero, and emits a compact
/// focused strategic context instead of dumping the entire world registry.
/// </summary>
public sealed class KingdomIntelligenceService : IKingdomIntelligenceService
{
    private sealed record CanonicalKingdomAlias(
        string KingdomId,
        string CanonicalTurkishName,
        string[] NormalizedAliases);

    private static readonly CanonicalKingdomAlias[] KnownKingdomAliases =
    [
        new("empire_w", "Batı İmparatorluğu",
            ["bati imparatorlugu kralligi", "bati imparatorlugu", "bati imparatorluk", "western empire", "empire_w"]),
        new("empire_n", "Kuzey İmparatorluğu",
            ["kuzey imparatorlugu kralligi", "kuzey imparatorlugu", "kuzey imparatorluk", "northern empire", "empire_n"]),
        new("empire_s", "Güney İmparatorluğu",
            ["guney imparatorlugu kralligi", "guney imparatorlugu", "guney imparatorluk", "southern empire", "empire_s"]),
        new("vlandia", "Vlandiya",
            ["vlandiya kralligi", "vlandiya", "vlandia"]),
        new("battania", "Batanya",
            ["batanya kralligi", "batanya", "battania"]),
        new("sturgia", "Sturgiya",
            ["sturgiya kralligi", "sturgiya", "sturgia"]),
        new("khuzait", "Kuzait",
            ["kuzait hanligi", "kuzait kralligi", "kuzait", "khuzait"]),
        new("aserai", "Aseray",
            ["aseray sultanligi", "aseray kralligi", "aseray", "aserai"])
    ];

    private static readonly string[] StrategicWarDecisionKeywords =
    [
        "savas acmali", "savas acayim", "savas ac", "savas ilan",
        "savasa girersek", "savasa girmeli", "savasa gir",
        "hangi krallikla savas", "savasmak daha mantikli", "savasmak mantikli",
        "dusmanlarimizla savasmaya devam", "savasmaya devam", "savasi surdur",
        "baris yapmali", "baris imzalamali", "ateskes",
        "ikinci cephe", "yeni cephe",
        "kralligimizin toplam askeri gucu", "kralligimizin askeri gucu",
        "kralligimiz guclu mu", "guclu muyuz", "askeri gucu ne durumda",
        "diplomatik durum"
    ];

    private static readonly string[] GeneralKingdomKeywords =
    [
        "krallik", "kralligi", "kralligim", "kralligimiz", "kralliginin", "krallikla",
        "imparatorluk", "imparatorlugu", "imparatorluga", "imparatorlugun",
        "savasta", "savaslar", "dusmanlarimiz", "muttefik", "diplomasi",
        "hanlik", "sultanlik"
    ];

    private static readonly string[] ComparativeOrOwnKingdomPhrases =
    [
        "hangi krallikla", "hangi kralliga", "dusmanlarimiz", "kralligimizin",
        "kralligim", "hangi kralliktayim", "bizim krallik", "savasmaya devam"
    ];

    public AdvisorKingdomContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return null;
        }

        var normalizedQuestion = TurkishTextNormalizer.FoldWithApostropheStem(question);
        if (string.IsNullOrWhiteSpace(normalizedQuestion))
        {
            return null;
        }

        // Do not intercept standalone troop-upgrade queries ("Vlandiya Acemisi hangi birliklere yükselir?").
        var isStrategicWarDecision = ContainsAny(normalizedQuestion, StrategicWarDecisionKeywords);
        var hasGeneralKingdomKeyword = ContainsAny(normalizedQuestion, GeneralKingdomKeywords);
        var isComparativeOrOwn = ContainsAny(normalizedQuestion, ComparativeOrOwnKingdomPhrases);

        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        var world = snapshot?.WorldContext;
        var kingdoms = world?.Kingdoms ?? Array.Empty<KingdomStatusSnapshot>();

        // Detect explicit named kingdom reference (both against live kingdoms AND canonical aliases when live registry is missing).
        var matchResult = ResolveNamedKingdom(normalizedQuestion, kingdoms, out var rawTargetExpr, out var isAmbiguousEmpire);

        // If the question mentions a kingdom/culture name purely in a troop-upgrade or settlement-siege context
        // without war-decision/diplomacy/kingdom keywords (e.g. "Vlandiya Öncüsü hangi birliklere yükselir?"),
        // do NOT activate kingdom intelligence so simple/troop prompts stay ultra-lean!
        if (!isStrategicWarDecision && !hasGeneralKingdomKeyword && !isComparativeOrOwn)
        {
            var isFactualKingdomMetric =
                matchResult.Status != KingdomMatchStatus.None &&
                (normalizedQuestion.Contains("kac sehri", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("kac kalesi", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("kac ordusu", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("kac klani", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("kiminle savasta", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("lideri kim", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("hukumdari kim", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("gucu ne", StringComparison.Ordinal) ||
                 normalizedQuestion.Contains("gucu kac", StringComparison.Ordinal));

            if (!isFactualKingdomMetric)
            {
                return null;
            }
        }

        var capturedAtUtc = snapshot?.CapturedAtUtc;
        var ageSeconds = capturedAtUtc.HasValue
            ? Math.Max(0.0, Math.Round((utcNow - capturedAtUtc.Value).TotalSeconds, 1))
            : (double?)null;

        var playerTotalTroops = snapshot?.TroopCount;
        var playerWounded = snapshot?.Roster?.CapturedWoundedCount;
        var playerHealthy = world?.PlayerHealthyTroopCount ??
                            (playerTotalTroops.HasValue && playerWounded.HasValue
                                ? Math.Max(0, playerTotalTroops.Value - playerWounded.Value)
                                : (int?)null);

        // Case 1: No active campaign snapshot at all.
        if (snapshot is null)
        {
            return new AdvisorKingdomContext(
                HasKingdomIntent: true,
                IsStrategicWarDecision: isStrategicWarDecision,
                ResolutionStatus: "NoActiveCampaign",
                RawTargetExpression: rawTargetExpr,
                IsKingdomDataAvailable: false,
                SnapshotCapturedAtUtc: null,
                SnapshotAgeSeconds: null,
                IsSnapshotStale: false,
                PlayerKingdomId: null,
                PlayerKingdomName: null,
                IsPlayerMercenary: null,
                IsPlayerKingdomRuler: null,
                PlayerClanStrength: null,
                PlayerPartyTroopCount: null,
                PlayerPartyHealthyCount: null,
                PlayerPartyStrength: null,
                AttachedArmyName: null,
                AttachedArmyTotalManCount: null,
                AttachedArmyStrength: null,
                PlayerKingdom: null,
                TargetKingdom: null,
                RelevantKingdoms: Array.Empty<AdvisorKingdomSummary>(),
                AmbiguousCandidateNamesTr: Array.Empty<string>(),
                MissingFieldsTr: ["Aktif kampanya oturumu", "Krallık askeri ve diplomasi verileri (V7)"],
                StatusMessageTr: "Aktif kampanya bağlantısı olmadığı için canlı krallık ve diplomasi verisi alınamadı.",
                TransparencySummaryTr: "Krallık verisi: Aktif kampanya bağlantısı yok");
        }

        // Case 2: Active campaign exists, but snapshot is V1-V6 or V7 kingdom registry is unavailable.
        var hasV7Kingdoms = snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV7 &&
                            world is not null &&
                            world.KingdomCaptureStatus != WorldContextCaptureStatus.Unavailable &&
                            world.Kingdoms is not null;

        if (!hasV7Kingdoms)
        {
            var reasonTr = snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV7
                ? $"Mevcut kampanya snapshot'ı V{snapshot.SchemaVersion}; canlı krallık/diplomasi verisi için GameBridge V7 gerekir."
                : "Canlı krallık kayıt defteri (Kingdom.All) şu an alınamadı; krallık askeri ve diplomasi verisi mevcut değil.";

            return new AdvisorKingdomContext(
                HasKingdomIntent: true,
                IsStrategicWarDecision: isStrategicWarDecision,
                ResolutionStatus: "KingdomDataUnavailable",
                RawTargetExpression: rawTargetExpr,
                IsKingdomDataAvailable: false,
                SnapshotCapturedAtUtc: capturedAtUtc,
                SnapshotAgeSeconds: ageSeconds,
                IsSnapshotStale: state.IsStale,
                PlayerKingdomId: world?.PlayerKingdomId,
                PlayerKingdomName: world?.PlayerKingdomName,
                IsPlayerMercenary: world?.IsPlayerMercenary,
                IsPlayerKingdomRuler: world?.IsPlayerKingdomRuler,
                PlayerClanStrength: world?.PlayerClanStrength,
                PlayerPartyTroopCount: playerTotalTroops,
                PlayerPartyHealthyCount: playerHealthy,
                PlayerPartyStrength: world?.PlayerPartyStrength,
                AttachedArmyName: world?.AttachedArmy?.ArmyName,
                AttachedArmyTotalManCount: world?.AttachedArmy?.TotalManCount,
                AttachedArmyStrength: world?.AttachedArmy?.TotalStrength,
                PlayerKingdom: null,
                TargetKingdom: null,
                RelevantKingdoms: Array.Empty<AdvisorKingdomSummary>(),
                AmbiguousCandidateNamesTr: Array.Empty<string>(),
                MissingFieldsTr: ["Krallık askeri güç ve ordu kayıtları (V7)", "Krallık diplomasi/savaş/ittifak kayıtları", "Krallık toprak dengesi"],
                StatusMessageTr: reasonTr,
                TransparencySummaryTr: $"Krallık verisi: Mevcut değil (V{snapshot.SchemaVersion})");
        }

        // Identify player's own kingdom (independent clan if null).
        var playerKingdomRaw = kingdoms.FirstOrDefault(k => k.IsPlayerKingdom)
            ?? (!string.IsNullOrWhiteSpace(world!.PlayerKingdomId)
                ? kingdoms.FirstOrDefault(k => string.Equals(k.KingdomId, world.PlayerKingdomId, StringComparison.Ordinal))
                : null);

        var playerKingdomSummary = playerKingdomRaw is not null ? MapSummary(playerKingdomRaw) : null;

        // Case 3: Ambiguous target kingdom (e.g. "İmparatorluğa savaş açmalı mıyım?").
        if (matchResult.Status == KingdomMatchStatus.Ambiguous || isAmbiguousEmpire)
        {
            var candidates = matchResult.Candidates.Count > 0
                ? matchResult.Candidates
                : kingdoms.Where(k => !k.IsEliminated &&
                    (k.KingdomId.StartsWith("empire", StringComparison.OrdinalIgnoreCase) ||
                     TurkishTextNormalizer.FoldDiacritics(k.Name).Contains("imparator", StringComparison.Ordinal))).ToList();

            var candidateLabels = candidates
                .Select(c => $"{c.Name} ({c.KingdomId})")
                .ToArray();

            return new AdvisorKingdomContext(
                HasKingdomIntent: true,
                IsStrategicWarDecision: isStrategicWarDecision,
                ResolutionStatus: "Ambiguous",
                RawTargetExpression: rawTargetExpr ?? "İmparatorluk",
                IsKingdomDataAvailable: true,
                SnapshotCapturedAtUtc: capturedAtUtc,
                SnapshotAgeSeconds: ageSeconds,
                IsSnapshotStale: state.IsStale,
                PlayerKingdomId: world!.PlayerKingdomId ?? playerKingdomRaw?.KingdomId,
                PlayerKingdomName: world.PlayerKingdomName ?? playerKingdomRaw?.Name,
                IsPlayerMercenary: world.IsPlayerMercenary,
                IsPlayerKingdomRuler: world.IsPlayerKingdomRuler,
                PlayerClanStrength: world.PlayerClanStrength,
                PlayerPartyTroopCount: playerTotalTroops,
                PlayerPartyHealthyCount: playerHealthy,
                PlayerPartyStrength: world.PlayerPartyStrength,
                AttachedArmyName: world.AttachedArmy?.ArmyName,
                AttachedArmyTotalManCount: world.AttachedArmy?.TotalManCount,
                AttachedArmyStrength: world.AttachedArmy?.TotalStrength,
                PlayerKingdom: playerKingdomSummary,
                TargetKingdom: null,
                RelevantKingdoms: Array.Empty<AdvisorKingdomSummary>(),
                AmbiguousCandidateNamesTr: candidateLabels,
                MissingFieldsTr: Array.Empty<string>(),
                StatusMessageTr: $"\"{rawTargetExpr ?? "İmparatorluk"}\" birden fazla krallıkla eşleşiyor; hangisini kastediyorsun: {string.Join(", ", candidateLabels)}?",
                TransparencySummaryTr: $"Belirsiz krallık: {string.Join(", ", candidateLabels.Take(4))}");
        }

        // Case 4: Resolved specific target kingdom OR own/comparative strategic query.
        var targetRaw = matchResult.Resolved;
        var targetSummary = targetRaw is not null ? MapSummary(targetRaw) : null;

        var relevantList = new List<AdvisorKingdomSummary>();
        if (targetSummary is null)
        {
            // Comparative or own-kingdom query ("Hangi krallıkla savaşmak daha mantıklı?", "Şu anki düşmanlarımızla..."):
            // include ONLY active non-eliminated opponent kingdoms, prioritizing current enemies first, capped at 6.
            var opponents = kingdoms
                .Where(k => !k.IsEliminated && (playerKingdomRaw is null || !string.Equals(k.KingdomId, playerKingdomRaw.KingdomId, StringComparison.Ordinal)))
                .OrderByDescending(k => k.IsAtWarWithPlayer == true)
                .ThenByDescending(k => k.CurrentTotalStrength ?? -1f)
                .Take(6)
                .Select(MapSummary);
            relevantList.AddRange(opponents);
        }
        else if (playerKingdomRaw is not null && !string.Equals(targetRaw!.KingdomId, playerKingdomRaw.KingdomId, StringComparison.Ordinal))
        {
            // For a targeted war-declaration decision, also include compact summaries ONLY for kingdoms currently at war with
            // either the player's kingdom or the target kingdom (up to 4) so multi-front context is accurate without world bloat.
            var warRelatedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in playerKingdomRaw.AtWarWithKingdomIds) warRelatedIds.Add(id);
            foreach (var id in targetRaw.AtWarWithKingdomIds) warRelatedIds.Add(id);
            foreach (var id in targetRaw.AlliedKingdomIds) warRelatedIds.Add(id);
            warRelatedIds.Remove(playerKingdomRaw.KingdomId);
            warRelatedIds.Remove(targetRaw.KingdomId);

            foreach (var k in kingdoms)
            {
                if (!k.IsEliminated && warRelatedIds.Contains(k.KingdomId) && relevantList.Count < 4)
                {
                    relevantList.Add(MapSummary(k));
                }
            }
        }

        var missing = new List<string>();
        if (playerKingdomSummary is not null)
        {
            foreach (var m in playerKingdomSummary.MissingFieldsTr)
            {
                missing.Add($"Oyuncu krallığı: {m}");
            }
        }
        if (targetSummary is not null)
        {
            foreach (var m in targetSummary.MissingFieldsTr)
            {
                missing.Add($"{targetSummary.Name}: {m}");
            }
        }
        if (world!.DiagnosticCodes.Contains(WorldContextDiagnosticCodes.DiplomacyUnavailable, StringComparer.Ordinal))
        {
            missing.Add("Oyuncu diplomasi bağlamı");
        }

        var resolutionStatus = targetSummary is not null
            ? matchResult.Status.ToString()
            : (isComparativeOrOwn ? "ComparativeOverview" : "PlayerKingdomOverview");

        var freshnessText = ageSeconds.HasValue
            ? $"{ageSeconds.Value.ToString("F1", CultureInfo.InvariantCulture)} sn önce{(state.IsStale ? " [güncel değil]" : string.Empty)}"
            : "zaman yok";

        var playerLabel = playerKingdomSummary is not null
            ? playerKingdomSummary.Name
            : (string.IsNullOrWhiteSpace(world!.PlayerFactionName) ? "Bağımsız klan" : $"{world!.PlayerFactionName} (bağımsız)");

        string statusMsg;
        string transparencySummary;
        if (targetSummary is not null)
        {
            var armyText = targetSummary.ActiveArmyCount.HasValue
                ? $"{targetSummary.ActiveArmyCount.Value} aktif ordu"
                : "ordu kaydı yok";
            var warText = targetSummary.MissingFieldsTr.Any(m => m.Contains("diplomasi", StringComparison.OrdinalIgnoreCase))
                ? "savaş kaydı yok"
                : $"{targetSummary.AtWarWithKingdomNames.Count} savaş";
            var terrText = targetSummary.TownCount.HasValue && targetSummary.CastleCount.HasValue
                ? $"{targetSummary.TownCount.Value} şehir/{targetSummary.CastleCount.Value} kale"
                : "toprak yok";
            var missingNote = missing.Count > 0 ? $" · Eksik: {string.Join(", ", missing.Take(2))}" : string.Empty;

            statusMsg = $"Hedef krallık eşleştirildi: {targetSummary.Name} ({targetSummary.KingdomId}) · Oyuncu: {playerLabel} ({freshnessText}).";
            transparencySummary = $"Krallık: {targetSummary.Name} · Oyuncu: {playerLabel} · {armyText} · {warText} · {terrText} · {freshnessText}{missingNote}";
        }
        else
        {
            var playerWars = playerKingdomSummary is not null
                ? $"{playerKingdomSummary.AtWarWithKingdomNames.Count} savaş"
                : "bağımsız";
            var playerArmies = playerKingdomSummary?.ActiveArmyCount.HasValue == true
                ? $"{playerKingdomSummary.ActiveArmyCount.Value} aktif ordu"
                : "ordu kaydı yok";
            statusMsg = $"Oyuncu krallığı ve aktif komşu/düşman krallıklar ({relevantList.Count}) yüklendi ({freshnessText}).";
            transparencySummary = $"Krallık: {playerLabel} · {playerArmies} · {playerWars} · {relevantList.Count} krallık özeti · {freshnessText}";
        }

        return new AdvisorKingdomContext(
            HasKingdomIntent: true,
            IsStrategicWarDecision: isStrategicWarDecision,
            ResolutionStatus: resolutionStatus,
            RawTargetExpression: rawTargetExpr,
            IsKingdomDataAvailable: true,
            SnapshotCapturedAtUtc: capturedAtUtc,
            SnapshotAgeSeconds: ageSeconds,
            IsSnapshotStale: state.IsStale,
            PlayerKingdomId: world!.PlayerKingdomId ?? playerKingdomRaw?.KingdomId,
            PlayerKingdomName: world!.PlayerKingdomName ?? playerKingdomRaw?.Name,
            IsPlayerMercenary: world!.IsPlayerMercenary,
            IsPlayerKingdomRuler: world!.IsPlayerKingdomRuler,
            PlayerClanStrength: world!.PlayerClanStrength,
            PlayerPartyTroopCount: playerTotalTroops,
            PlayerPartyHealthyCount: playerHealthy,
            PlayerPartyStrength: world!.PlayerPartyStrength,
            AttachedArmyName: world!.AttachedArmy?.ArmyName,
            AttachedArmyTotalManCount: world!.AttachedArmy?.TotalManCount,
            AttachedArmyStrength: world!.AttachedArmy?.TotalStrength,
            PlayerKingdom: playerKingdomSummary,
            TargetKingdom: targetSummary,
            RelevantKingdoms: relevantList.ToArray(),
            AmbiguousCandidateNamesTr: Array.Empty<string>(),
            MissingFieldsTr: missing.Distinct(StringComparer.Ordinal).ToArray(),
            StatusMessageTr: statusMsg,
            TransparencySummaryTr: transparencySummary);
    }

    private enum KingdomMatchStatus
    {
        None,
        Exact,
        Alias,
        Ambiguous
    }

    private sealed record KingdomMatchResult(
        KingdomMatchStatus Status,
        KingdomStatusSnapshot? Resolved,
        IReadOnlyList<KingdomStatusSnapshot> Candidates);

    private static KingdomMatchResult ResolveNamedKingdom(
        string normalizedQuestion,
        IReadOnlyList<KingdomStatusSnapshot> liveKingdoms,
        out string? rawTargetExpr,
        out bool isAmbiguousEmpire)
    {
        rawTargetExpr = null;
        isAmbiguousEmpire = false;

        var matched = new List<(KingdomStatusSnapshot Kingdom, int Priority, string Label)>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        // 1. Direct match against every live kingdom's Name, InformalName, and KingdomId (covers custom/player kingdoms too).
        for (var i = 0; i < liveKingdoms.Count; i++)
        {
            var k = liveKingdoms[i];
            var normName = TurkishTextNormalizer.FoldDiacritics(k.Name);
            var normInformal = !string.IsNullOrWhiteSpace(k.InformalName)
                ? TurkishTextNormalizer.FoldDiacritics(k.InformalName)
                : string.Empty;
            var normId = TurkishTextNormalizer.FoldDiacritics(k.KingdomId);

            if (MatchesPhraseOrPrefixStem(normalizedQuestion, normName))
            {
                if (seenIds.Add(k.KingdomId))
                {
                    matched.Add((k, normName.Length + 20, k.Name));
                }
                continue;
            }

            if (!string.IsNullOrEmpty(normInformal) && MatchesPhraseOrPrefixStem(normalizedQuestion, normInformal))
            {
                if (seenIds.Add(k.KingdomId))
                {
                    matched.Add((k, normInformal.Length + 15, k.Name));
                }
                continue;
            }

            if (!string.IsNullOrEmpty(normId) && ContainsWholeWord(normalizedQuestion, normId))
            {
                if (seenIds.Add(k.KingdomId))
                {
                    matched.Add((k, normId.Length + 10, k.Name));
                }
            }
        }

        // 2. Canonical Turkish alias table (handles "Batı İmparatorluğu Krallığı", "Vlandiya", "Kuzait", "Aseray", etc.).
        for (var i = 0; i < KnownKingdomAliases.Length; i++)
        {
            var alias = KnownKingdomAliases[i];
            for (var a = 0; a < alias.NormalizedAliases.Length; a++)
            {
                var term = alias.NormalizedAliases[a];
                if (!MatchesPhraseOrPrefixStem(normalizedQuestion, term))
                {
                    continue;
                }

                rawTargetExpr ??= alias.CanonicalTurkishName;
                var live = liveKingdoms.FirstOrDefault(k =>
                    string.Equals(k.KingdomId, alias.KingdomId, StringComparison.OrdinalIgnoreCase));
                if (live is not null && seenIds.Add(live.KingdomId))
                {
                    matched.Add((live, term.Length + 12, alias.CanonicalTurkishName));
                }
                break;
            }
        }

        if (matched.Count == 1)
        {
            rawTargetExpr = matched[0].Label;
            return new KingdomMatchResult(KingdomMatchStatus.Exact, matched[0].Kingdom, Array.Empty<KingdomStatusSnapshot>());
        }

        if (matched.Count > 1)
        {
            // If one match is strictly more specific (e.g. "bati imparatorlugu" vs a substring), prefer longest specific match
            // ONLY when one strictly contains the other; otherwise report genuine ambiguity!
            matched.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            if (matched[0].Priority >= matched[1].Priority + 6)
            {
                rawTargetExpr = matched[0].Label;
                return new KingdomMatchResult(KingdomMatchStatus.Alias, matched[0].Kingdom, Array.Empty<KingdomStatusSnapshot>());
            }

            rawTargetExpr = string.Join(" / ", matched.Select(m => m.Label));
            return new KingdomMatchResult(
                KingdomMatchStatus.Ambiguous,
                null,
                matched.Select(m => m.Kingdom).ToArray());
        }

        // 3. Check generic unqualified "imparatorluk/imparatorluğa" when multiple imperial kingdoms exist -> Ambiguous!
        if (normalizedQuestion.Contains("imparatorlu", StringComparison.Ordinal) &&
            !normalizedQuestion.Contains("bati", StringComparison.Ordinal) &&
            !normalizedQuestion.Contains("kuzey", StringComparison.Ordinal) &&
            !normalizedQuestion.Contains("guney", StringComparison.Ordinal))
        {
            var empires = liveKingdoms
                .Where(k => !k.IsEliminated &&
                            (k.KingdomId.StartsWith("empire", StringComparison.OrdinalIgnoreCase) ||
                             TurkishTextNormalizer.FoldDiacritics(k.Name).Contains("imparator", StringComparison.Ordinal)))
                .ToArray();
            if (empires.Length > 1)
            {
                rawTargetExpr = "İmparatorluk";
                isAmbiguousEmpire = true;
                return new KingdomMatchResult(KingdomMatchStatus.Ambiguous, null, empires);
            }
        }

        return new KingdomMatchResult(KingdomMatchStatus.None, null, Array.Empty<KingdomStatusSnapshot>());
    }

    private static bool MatchesPhraseOrPrefixStem(string normalizedQuestion, string normalizedTerm)
    {
        if (string.IsNullOrWhiteSpace(normalizedTerm) || normalizedTerm.Length < 4)
        {
            return false;
        }

        if (ContainsWholePhraseOrTurkishSuffix(normalizedQuestion, normalizedTerm))
        {
            return true;
        }

        // Handle Turkish consonant mutation on "krallık/krallığı" or "imparatorluk/imparatorluğu" stems.
        if (normalizedTerm.EndsWith("lugu", StringComparison.Ordinal) && normalizedTerm.Length > 6)
        {
            var stem = normalizedTerm[..^1]; // "bati imparatorlug" matches "bati imparatorluguna", "bati imparatorlugunu"
            if (ContainsWholePhraseOrTurkishSuffix(normalizedQuestion, stem))
            {
                return true;
            }
        }

        if (normalizedTerm.EndsWith("luk", StringComparison.Ordinal) && normalizedTerm.Length > 5)
        {
            var stem = normalizedTerm[..^1] + "g"; // "bati imparatorluk" -> "bati imparatorlug"
            if (ContainsWholePhraseOrTurkishSuffix(normalizedQuestion, stem))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsWholePhraseOrTurkishSuffix(string haystack, string phrase)
    {
        var idx = haystack.IndexOf(phrase, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var boundaryBefore = idx == 0 || haystack[idx - 1] == ' ';
            if (boundaryBefore)
            {
                var afterIdx = idx + phrase.Length;
                if (afterIdx >= haystack.Length || haystack[afterIdx] == ' ')
                {
                    return true;
                }

                // Allow Turkish agglutinative case/possessive suffixes directly attached to the proper noun
                // (e.g., "vlandiyaya", "vlandiyanin", "bati imparatorluguna", "kuzaitte", "aserayla").
                var suffixLen = 0;
                while (afterIdx + suffixLen < haystack.Length && haystack[afterIdx + suffixLen] != ' ')
                {
                    suffixLen++;
                }

                if (suffixLen <= 6)
                {
                    return true;
                }
            }

            idx = haystack.IndexOf(phrase, idx + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool ContainsWholeWord(string haystack, string word)
    {
        var idx = haystack.IndexOf(word, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var beforeOk = idx == 0 || haystack[idx - 1] == ' ';
            var afterIdx = idx + word.Length;
            var afterOk = afterIdx >= haystack.Length || haystack[afterIdx] == ' ';
            if (beforeOk && afterOk)
            {
                return true;
            }

            idx = haystack.IndexOf(word, idx + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static AdvisorKingdomSummary MapSummary(KingdomStatusSnapshot k)
    {
        var missingTr = new List<string>();
        if (!k.CurrentTotalStrength.HasValue) missingTr.Add("toplam askeri güç");
        if (!k.ActiveArmyCount.HasValue) missingTr.Add("aktif ordu kayıtları");
        if (!k.ActiveLordPartyCount.HasValue) missingTr.Add("lord birlik kayıtları");
        if (!k.TownCount.HasValue || !k.CastleCount.HasValue) missingTr.Add("toprak (şehir/kale) kayıtları");
        if (k.MissingFields.Any(m => string.Equals(m, "diplomacy", StringComparison.OrdinalIgnoreCase)))
        {
            missingTr.Add("diplomasi/savaş kayıtları");
        }
        if (k.MissingFields.Any(m => string.Equals(m, "alliances", StringComparison.OrdinalIgnoreCase)))
        {
            missingTr.Add("ittifak kayıtları");
        }

        var armies = k.Armies
            .Take(8)
            .Select(a => new AdvisorKingdomArmySummary(
                a.ArmyName,
                a.LeaderName,
                a.PartyCount,
                a.TotalManCount,
                a.TotalHealthyMembers,
                a.TotalStrength,
                a.Cohesion,
                a.TargetName))
            .ToArray();

        AdvisorKingdomWarStance? stance = k.PlayerStance is null
            ? null
            : new AdvisorKingdomWarStance(
                k.PlayerStance.PlayerSideCasualties,
                k.PlayerStance.TargetSideCasualties,
                k.PlayerStance.PlayerSideSuccessfulSieges,
                k.PlayerStance.TargetSideSuccessfulSieges,
                k.PlayerStance.DailyTributePaidByPlayer);

        return new AdvisorKingdomSummary(
            KingdomId: k.KingdomId,
            Name: k.Name,
            InformalName: k.InformalName,
            CultureId: k.CultureId,
            LeaderName: k.LeaderName,
            RulingClanName: k.RulingClanName,
            IsEliminated: k.IsEliminated,
            IsPlayerKingdom: k.IsPlayerKingdom,
            CurrentTotalStrength: k.CurrentTotalStrength,
            ClanCount: k.ClanCount,
            ActiveLordPartyCount: k.ActiveLordPartyCount,
            ActiveLordPartyTroopCount: k.ActiveLordPartyTroopCount,
            ActiveArmyCount: k.ActiveArmyCount,
            ActiveArmyTotalTroopCount: k.ActiveArmyTotalTroopCount,
            ActiveArmyTotalHealthyCount: k.ActiveArmyTotalHealthyCount,
            ActiveArmyTotalStrength: k.ActiveArmyTotalStrength,
            Armies: armies,
            TownCount: k.TownCount,
            CastleCount: k.CastleCount,
            SettlementNamesSample: k.SettlementNamesSample.ToArray(),
            AtWarWithKingdomIds: k.AtWarWithKingdomIds.ToArray(),
            AtWarWithKingdomNames: k.AtWarWithKingdomNames.ToArray(),
            AtWarWithMinorFactionCount: k.AtWarWithMinorFactionCount,
            AlliedKingdomIds: k.AlliedKingdomIds.ToArray(),
            AlliedKingdomNames: k.AlliedKingdomNames.ToArray(),
            IsAtWarWithPlayer: k.IsAtWarWithPlayer,
            IsAlliedWithPlayer: k.IsAlliedWithPlayer,
            PlayerStance: stance,
            MissingFieldsTr: missingTr.Distinct(StringComparer.Ordinal).ToArray());
    }
}
