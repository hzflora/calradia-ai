using System.Globalization;
using System.Text.RegularExpressions;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface ISettlementIntelligenceService
{
    AdvisorSettlementContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow);
}

/// <summary>
/// Deterministic settlement entity resolver and qualitative assault-feasibility evaluator.
/// Operates directly on the atomic live V6 <see cref="CampaignSnapshot.WorldContext"/> snapshot
/// (never caches stale world state separately, never substitutes current settlement for an
/// explicitly named city, and never conflates unavailable/null metrics with numeric zero).
/// </summary>
public sealed class SettlementIntelligenceService : ISettlementIntelligenceService
{
    private static readonly string[] SettlementIntentKeywords =
    [
        "saldır", "saldir",
        "kuşat", "kusat",
        "ele geçir", "ele gecir",
        "alabilir mi", "alabilirmi",
        "fethedebilir", "feth",
        "garnizon", "milis",
        "savunma", "savunması", "savunmasi",
        "sur seviyesi", "surları", "surlari",
        "şehir", "sehir", "şehri", "sehri", "şehrine", "sehrine", "şehrin", "sehrin",
        "kale", "kaleyi", "kaleye", "kalenin",
        "yerleşim", "yerlesim"
    ];

    private static readonly string[] LocationRelativePhrases =
    [
        "şu an bulunduğum", "su an bulundugum",
        "bulunduğum şehir", "bulundugum sehir",
        "bulunduğum şehri", "bulundugum sehri",
        "bulunduğum kale", "bulundugum kale",
        "bulunduğum kaleyi", "bulundugum kaleyi",
        "bulunduğum yerleşim", "bulundugum yerlesim",
        "içinde bulunduğum", "icinde bulundugum",
        "buradaki şehir", "buradaki sehir",
        "buradaki kale",
        "bu şehri", "bu sehri", "bu şehre", "bu sehre", "bu şehir", "bu sehir",
        "bu kaleyi", "bu kaleye", "bu kale"
    ];

    private static readonly Regex NamedSettlementBeforeNounRegex = new(
        @"(?:^|[\s,;.!?])([A-Za-zÇĞİÖŞÜçğıöşü][A-Za-zÇĞİÖŞÜçğıöşü'-]{2,32}(?:\s+[A-Za-zÇĞİÖŞÜçğıöşü][A-Za-zÇĞİÖŞÜçğıöşü'-]{2,24})?)\s+(?:şehrine|şehrini|şehrin|şehri|şehir|sehrine|sehrini|sehrin|sehri|sehir|kalesine|kalesini|kalesi|kaleye|kaleyi|kalenin|kale)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ApostropheProperNounRegex = new(
        @"\b([A-Za-zÇĞİÖŞÜçğıöşü]{3,28})['’](?:u|ü|ı|i|a|e|un|ün|ın|in|nu|nü|nı|ni|na|ne|ta|te|da|de|tan|ten|dan|den)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> NonSettlementTargetWords = new(StringComparer.Ordinal)
    {
        "bu", "su", "bir", "hangi", "bulundugum", "icinde", "buradaki", "mevcut", "en", "yakin",
        "ordum", "ordunun", "birlik", "asker", "kahraman", "geralt", "arshul", "janab", "kale", "sehir",
        "vlandiya", "batanya", "sturgiya", "kuzait", "aseray", "imparatorluk", "kalradya", "bannerlord",
        "eskiya", "haydut", "oncu", "piyade", "suvari", "okcu", "arbaletci", "mizrakli"
    };

    public AdvisorSettlementContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return null;
        }

        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        var world = snapshot?.WorldContext;
        var settlements = world?.Settlements ?? Array.Empty<SettlementStatusSnapshot>();

        var hasKeywordIntent = HasSettlementIntentKeyword(question);
        var isLocationRelative = IsLocationRelativeQuery(question);

        // Try matching a known settlement directly against live settlements even if the user didn't say "şehir/kale".
        var explicitMatch = TryResolveExplicitSettlement(question, settlements, out var explicitNameCandidate);

        if (!hasKeywordIntent && !isLocationRelative && explicitMatch.Status == SettlementMatchStatus.None)
        {
            return null;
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
            return BuildNonResolvedResult(
                resolutionStatus: "NoActiveCampaign",
                rawTarget: explicitNameCandidate,
                resolvedFromCurrent: isLocationRelative,
                worldAvailable: false,
                capturedAtUtc: null,
                ageSeconds: null,
                isStale: false,
                playerTotalTroops: null,
                playerHealthy: null,
                playerWounded: null,
                world: null,
                riskCategory: "InsufficientLiveData",
                riskSummaryTr: "Aktif kampanya verisi yok; yerleşim saldırı veya savunma değerlendirmesi yapılamaz.",
                missingFieldsTr: ["Aktif kampanya oturumu", "Yerleşim savunma verileri", "Oyuncu ordu verisi"],
                ambiguousNamesTr: Array.Empty<string>(),
                statusMessageTr: "Aktif kampanya bağlantısı olmadığı için canlı yerleşim verisi alınamadı.");
        }

        // Case 2: Active campaign exists, but V1-V5 snapshot (or Unavailable worldContext) lacks live world/settlement data.
        if (world is null || world.CaptureStatus == WorldContextCaptureStatus.Unavailable)
        {
            return BuildNonResolvedResult(
                resolutionStatus: "WorldContextUnavailable",
                rawTarget: explicitNameCandidate,
                resolvedFromCurrent: isLocationRelative,
                worldAvailable: false,
                capturedAtUtc: capturedAtUtc,
                ageSeconds: ageSeconds,
                isStale: state.IsStale,
                playerTotalTroops: playerTotalTroops,
                playerHealthy: playerHealthy,
                playerWounded: playerWounded,
                world: world,
                riskCategory: "InsufficientLiveData",
                riskSummaryTr: "Mevcut kampanya snapshot'ı canlı yerleşim/garnizon/diplomasi verisini (V6) içermiyor; güvenilir saldırı değerlendirmesi yapılamaz.",
                missingFieldsTr: ["Yerleşim kataloğu (V6 worldContext)", "Garnizon ve milis sayıları", "Sur seviyesi ve kuşatma durumu", "Diplomasi/savaş durumu"],
                ambiguousNamesTr: Array.Empty<string>(),
                statusMessageTr: $"Canlı yerleşim verisi mevcut değil (snapshot sürümü V{snapshot.SchemaVersion}; GameBridge V6 gerekir).");
        }

        // Case 3: Ambiguous explicit settlement name.
        if (explicitMatch.Status == SettlementMatchStatus.Ambiguous)
        {
            var candidateNames = explicitMatch.Candidates
                .Select(c => $"{c.Name} ({c.SettlementId}, {TranslateSettlementTypeTr(c.SettlementType)})")
                .ToArray();

            return BuildNonResolvedResult(
                resolutionStatus: "Ambiguous",
                rawTarget: explicitMatch.MatchedExpression ?? explicitNameCandidate,
                resolvedFromCurrent: false,
                worldAvailable: true,
                capturedAtUtc: capturedAtUtc,
                ageSeconds: ageSeconds,
                isStale: state.IsStale,
                playerTotalTroops: playerTotalTroops,
                playerHealthy: playerHealthy,
                playerWounded: playerWounded,
                world: world,
                riskCategory: "InvalidOrUnresolvedTarget",
                riskSummaryTr: "Hedef yerleşim adı birden fazla yerleşimle eşleşiyor; netleştirme gerekiyor.",
                missingFieldsTr: Array.Empty<string>(),
                ambiguousNamesTr: candidateNames,
                statusMessageTr: $"\"{explicitMatch.MatchedExpression ?? explicitNameCandidate}\" ifadesi birden fazla yerleşime karşılık geliyor. Şunlardan hangisini kastediyorsun: {string.Join(", ", candidateNames)}?");
        }

        // Case 4: Resolved explicit settlement — NEVER overridden by CurrentSettlement!
        SettlementStatusSnapshot? target = null;
        var resolvedFromCurrent = false;
        var resolutionStatus = "NotFound";
        var rawTarget = explicitMatch.MatchedExpression ?? explicitNameCandidate;

        if (explicitMatch.Status is SettlementMatchStatus.Exact or SettlementMatchStatus.Normalized or SettlementMatchStatus.Fuzzy
            && explicitMatch.Resolved is not null)
        {
            target = explicitMatch.Resolved;
            resolutionStatus = explicitMatch.Status.ToString();
            resolvedFromCurrent = false;
        }
        else if (!string.IsNullOrWhiteSpace(explicitNameCandidate))
        {
            // User explicitly named a city/castle that does NOT exist in the live settlement registry -> NEVER substitute CurrentSettlement!
            return BuildNonResolvedResult(
                resolutionStatus: "NotFound",
                rawTarget: explicitNameCandidate,
                resolvedFromCurrent: false,
                worldAvailable: true,
                capturedAtUtc: capturedAtUtc,
                ageSeconds: ageSeconds,
                isStale: state.IsStale,
                playerTotalTroops: playerTotalTroops,
                playerHealthy: playerHealthy,
                playerWounded: playerWounded,
                world: world,
                riskCategory: "InvalidOrUnresolvedTarget",
                riskSummaryTr: $"\"{explicitNameCandidate}\" adlı yerleşim canlı kampanya yerleşim listesinde bulunamadı.",
                missingFieldsTr: Array.Empty<string>(),
                ambiguousNamesTr: Array.Empty<string>(),
                statusMessageTr: $"\"{explicitNameCandidate}\" yerleşimi doğrulanamadı; adını kontrol edip tekrar sor.");
        }
        else if (isLocationRelative)
        {
            // Location-relative query ("Şu an bulunduğum şehri...", "Bu kaleyi...") -> resolve from CurrentSettlementId!
            resolvedFromCurrent = true;
            if (!string.IsNullOrWhiteSpace(world.CurrentSettlementId))
            {
                target = settlements.FirstOrDefault(s =>
                    string.Equals(s.SettlementId, world.CurrentSettlementId, StringComparison.Ordinal));
                if (target is not null)
                {
                    resolutionStatus = "CurrentSettlement";
                    rawTarget = target.Name;
                }
            }

            if (target is null)
            {
                return BuildNonResolvedResult(
                    resolutionStatus: "CurrentSettlementUnavailable",
                    rawTarget: world.CurrentSettlementName,
                    resolvedFromCurrent: true,
                    worldAvailable: true,
                    capturedAtUtc: capturedAtUtc,
                    ageSeconds: ageSeconds,
                    isStale: state.IsStale,
                    playerTotalTroops: playerTotalTroops,
                    playerHealthy: playerHealthy,
                    playerWounded: playerWounded,
                    world: world,
                    riskCategory: "InvalidOrUnresolvedTarget",
                    riskSummaryTr: "Oyuncu şu anda bir şehir veya kale içinde değil; hedef yerleşim adını belirtmelisin.",
                    missingFieldsTr: ["Mevcut yerleşim (oyuncu sefer haritasında)"],
                    ambiguousNamesTr: Array.Empty<string>(),
                    statusMessageTr: "Şu an bir şehir veya kale içinde görünmüyorsun; değerlendirmek istediğin yerleşimin adını belirt.");
            }
        }
        else
        {
            // Generic settlement keyword with no identifiable target name and not location-relative.
            return null;
        }

        // Case 5: Resolved live settlement — build grounded military & diplomatic evaluation!
        return BuildResolvedAssessment(
            target,
            resolutionStatus,
            rawTarget,
            resolvedFromCurrent,
            world,
            capturedAtUtc,
            ageSeconds,
            state.IsStale,
            playerTotalTroops,
            playerHealthy,
            playerWounded);
    }

    private static AdvisorSettlementContext BuildResolvedAssessment(
        SettlementStatusSnapshot target,
        string resolutionStatus,
        string? rawTarget,
        bool resolvedFromCurrent,
        WorldContextSnapshot world,
        DateTimeOffset? capturedAtUtc,
        double? ageSeconds,
        bool isStale,
        int? playerTotalTroops,
        int? playerHealthy,
        int? playerWounded)
    {
        var missingFields = new List<string>();
        if (!target.GarrisonCount.HasValue) missingFields.Add("Garnizon asker sayısı");
        if (!target.MilitiaCount.HasValue) missingFields.Add("Milis sayısı");
        if (!target.WallLevel.HasValue) missingFields.Add("Sur seviyesi");
        if (!target.IsAtWarWithPlayer.HasValue && !target.IsPlayerOwned) missingFields.Add("Diplomasi/savaş durumu");
        if (!playerTotalTroops.HasValue && !world.PlayerPartyStrength.HasValue) missingFields.Add("Oyuncu birlik gücü");
        if (!target.GarrisonStrength.HasValue && !target.MilitiaStrength.HasValue) missingFields.Add("Savunma muharebe gücü puanı");

        // Evaluate qualitative risk strictly from verified numbers without fabricating win percentages.
        var (riskCategory, riskSummaryTr) = EvaluateQualitativeRisk(
            target,
            world,
            playerTotalTroops,
            playerHealthy,
            isStale);

        var freshnessNote = isStale
            ? $" (DİKKAT: veri güncel değil, {ageSeconds?.ToString("F1", CultureInfo.InvariantCulture) ?? "?"} sn önce)"
            : (ageSeconds.HasValue ? $" ({ageSeconds.Value.ToString("F1", CultureInfo.InvariantCulture)} sn önce)" : string.Empty);

        var statusMsg = resolvedFromCurrent
            ? $"Mevcut konumundaki yerleşim eşleştirildi: {target.Name} ({target.SettlementId}){freshnessNote}."
            : $"Hedef yerleşim eşleştirildi: {target.Name} ({target.SettlementId}){freshnessNote}.";

        return new AdvisorSettlementContext(
            HasSettlementIntent: true,
            ResolutionStatus: resolutionStatus,
            RawTargetExpression: rawTarget,
            CanonicalSettlementId: target.SettlementId,
            CanonicalSettlementName: target.Name,
            SettlementType: TranslateSettlementTypeTr(target.SettlementType),
            ResolvedFromCurrentLocation: resolvedFromCurrent,
            IsWorldContextAvailable: true,
            SnapshotCapturedAtUtc: capturedAtUtc,
            SnapshotAgeSeconds: ageSeconds,
            IsSnapshotStale: isStale,
            OwnerClanName: target.OwnerClanName,
            OwnerFactionName: target.OwnerFactionName,
            IsAtWarWithPlayer: target.IsAtWarWithPlayer,
            IsPlayerOwned: target.IsPlayerOwned,
            GarrisonCount: target.GarrisonCount,
            GarrisonWoundedCount: target.GarrisonWoundedCount,
            GarrisonStrength: target.GarrisonStrength,
            MilitiaCount: target.MilitiaCount,
            MilitiaStrength: target.MilitiaStrength,
            StationedLordPartyCount: target.StationedLordPartyCount,
            StationedLordTroopCount: target.StationedLordTroopCount,
            StationedLordStrength: target.StationedLordStrength,
            WallLevel: target.WallLevel,
            FoodStocks: target.FoodStocks,
            IsUnderSiege: target.IsUnderSiege,
            SiegeAttackerCount: target.SiegeAttackerCount,
            SiegeDefenderCount: target.SiegeDefenderCount,
            SiegeAttackerStrength: target.SiegeAttackerStrength,
            SiegeDefenderStrength: target.SiegeDefenderStrength,
            AttackerSiegeEnginesCount: target.AttackerSiegeEnginesCount,
            DefenderSiegeEnginesCount: target.DefenderSiegeEnginesCount,
            PlayerTotalTroopCount: playerTotalTroops,
            PlayerHealthyTroopCount: playerHealthy,
            PlayerWoundedTroopCount: playerWounded,
            PlayerPartyStrength: world.PlayerPartyStrength,
            PlayerFactionName: world.PlayerFactionName,
            CurrentPlayerSettlementId: world.CurrentSettlementId,
            CurrentPlayerSettlementName: world.CurrentSettlementName,
            AttachedArmyName: world.AttachedArmy?.ArmyName,
            AttachedArmyPartyCount: world.AttachedArmy?.PartyCount,
            AttachedArmyTotalManCount: world.AttachedArmy?.TotalManCount,
            AttachedArmyHealthyManCount: world.AttachedArmy?.TotalHealthyMembers,
            AttachedArmyStrength: world.AttachedArmy?.TotalStrength,
            RiskAssessmentCategory: riskCategory,
            RiskAssessmentSummaryTr: riskSummaryTr,
            MissingFieldsTr: Array.AsReadOnly(missingFields.ToArray()),
            AmbiguousCandidateNamesTr: Array.Empty<string>(),
            StatusMessageTr: statusMsg);
    }

    private static (string Category, string SummaryTr) EvaluateQualitativeRisk(
        SettlementStatusSnapshot target,
        WorldContextSnapshot world,
        int? playerTotalTroops,
        int? playerHealthy,
        bool isStale)
    {
        if (target.IsPlayerOwned)
        {
            return ("DiplomaticRestriction",
                $"{target.Name} zaten senin klanına veya krallığına ait; kendi yerleşimine saldıramazsın.");
        }

        // Critical defense data check: if BOTH garrison AND militia are null, we cannot assess defense honestly.
        if (!target.GarrisonCount.HasValue && !target.MilitiaCount.HasValue)
        {
            return ("InsufficientLiveData",
                $"{target.Name} için garnizon ve milis verileri alınamadığından güvenilir saldırı değerlendirmesi yapılamıyor.");
        }

        var attackingHealthy = world.AttachedArmy is not null && world.AttachedArmy.TotalHealthyMembers > 0
            ? world.AttachedArmy.TotalHealthyMembers
            : (playerHealthy ?? playerTotalTroops);

        if (!attackingHealthy.HasValue)
        {
            return ("InsufficientLiveData",
                "Oyuncu birlik sayısı alınamadığı için saldıran ve savunan güç karşılaştırılamıyor.");
        }

        var defendingMen = (target.GarrisonCount ?? 0) + (target.MilitiaCount ?? 0) + (target.StationedLordTroopCount ?? 0);
        var hasStrengthComparison =
            (world.AttachedArmy?.TotalStrength ?? world.PlayerPartyStrength).HasValue &&
            (target.GarrisonStrength.HasValue || target.MilitiaStrength.HasValue);

        var attackerStrength = world.AttachedArmy?.TotalStrength ?? world.PlayerPartyStrength;
        var defenderStrength = (target.GarrisonStrength ?? 0f) + (target.MilitiaStrength ?? 0f) + (target.StationedLordStrength ?? 0f);

        // Wall level adds siege defensive multiplier qualitatively.
        var wallLevel = target.WallLevel ?? 1;
        var wallFactor = wallLevel >= 3 ? 1.45 : (wallLevel == 2 ? 1.25 : 1.10);

        var diplomacyNote = target.IsAtWarWithPlayer == false
            ? $" Dikkat: {target.OwnerFactionName ?? "sahip krallık"} ile şu an savaş halinde değilsin; kuşatma öncesi savaş ilanı gerekir."
            : string.Empty;
        var staleNote = isStale ? " Veri güncel değil (son bilinen snapshot)." : string.Empty;
        var partialDefenseNote = (!target.GarrisonCount.HasValue || !target.MilitiaCount.HasValue)
            ? " Savunma verilerinin bir kısmı eksik olduğu için değerlendirme temkinlidir."
            : string.Empty;

        // If garrison == 0 and militia == 0 and stationed lords == 0 (verified empty defense):
        if (defendingMen == 0 && target.GarrisonCount == 0 && target.MilitiaCount == 0)
        {
            var cat = target.IsAtWarWithPlayer == false ? "DiplomaticRestriction" : "Favorable";
            return (cat,
                $"{target.Name} doğrulanmış olarak boş savunmaya (0 garnizon, 0 milis) sahip; askeri açıdan elverişli.{diplomacyNote}{staleNote}");
        }

        var effectiveDefenseRatio = hasStrengthComparison && defenderStrength > 0f && attackerStrength.HasValue
            ? (double)attackerStrength.Value / (defenderStrength * wallFactor)
            : (defendingMen > 0 ? attackingHealthy.Value / (defendingMen * wallFactor) : 2.0);

        string militaryCategory;
        string militaryText;
        if (effectiveDefenseRatio >= 1.35 && (!target.IsUnderSiege || target.IsPlayerSiege == true))
        {
            militaryCategory = "Favorable";
            militaryText = $"Mevcut saldıran güç, {target.Name} savunmasına ({defendingMen} savunmacı, Sur Seviye {target.WallLevel?.ToString(CultureInfo.InvariantCulture) ?? "?"}) göre askeri açıdan elverişli görünüyor.";
        }
        else if (effectiveDefenseRatio >= 0.85)
        {
            militaryCategory = "HighRisk";
            militaryText = $"Kuvvet dengesi yakın (saldıran sağlam {attackingHealthy.Value} vs. savunan {defendingMen}, Sur Seviye {target.WallLevel?.ToString(CultureInfo.InvariantCulture) ?? "?"}); kuşatma mümkün ancak yüksek riskli.";
        }
        else
        {
            militaryCategory = "Unfavorable";
            militaryText = $"Savunma gücü ({defendingMen} savunmacı, Sur Seviye {target.WallLevel?.ToString(CultureInfo.InvariantCulture) ?? "?"}) mevcut saldıran kuvvete ({attackingHealthy.Value} sağlam asker) göre belirgin biçimde üstün; mevcut güçle saldırı elverişsiz.";
        }

        if (target.IsAtWarWithPlayer == false)
        {
            return ("DiplomaticRestriction", $"{militaryText}{diplomacyNote}{partialDefenseNote}{staleNote}");
        }

        return (militaryCategory, $"{militaryText}{partialDefenseNote}{staleNote}");
    }

    private static AdvisorSettlementContext BuildNonResolvedResult(
        string resolutionStatus,
        string? rawTarget,
        bool resolvedFromCurrent,
        bool worldAvailable,
        DateTimeOffset? capturedAtUtc,
        double? ageSeconds,
        bool isStale,
        int? playerTotalTroops,
        int? playerHealthy,
        int? playerWounded,
        WorldContextSnapshot? world,
        string riskCategory,
        string riskSummaryTr,
        IReadOnlyList<string> missingFieldsTr,
        IReadOnlyList<string> ambiguousNamesTr,
        string statusMessageTr)
    {
        return new AdvisorSettlementContext(
            HasSettlementIntent: true,
            ResolutionStatus: resolutionStatus,
            RawTargetExpression: rawTarget,
            CanonicalSettlementId: null,
            CanonicalSettlementName: null,
            SettlementType: null,
            ResolvedFromCurrentLocation: resolvedFromCurrent,
            IsWorldContextAvailable: worldAvailable,
            SnapshotCapturedAtUtc: capturedAtUtc,
            SnapshotAgeSeconds: ageSeconds,
            IsSnapshotStale: isStale,
            OwnerClanName: null,
            OwnerFactionName: null,
            IsAtWarWithPlayer: null,
            IsPlayerOwned: null,
            GarrisonCount: null,
            GarrisonWoundedCount: null,
            GarrisonStrength: null,
            MilitiaCount: null,
            MilitiaStrength: null,
            StationedLordPartyCount: null,
            StationedLordTroopCount: null,
            StationedLordStrength: null,
            WallLevel: null,
            FoodStocks: null,
            IsUnderSiege: null,
            SiegeAttackerCount: null,
            SiegeDefenderCount: null,
            SiegeAttackerStrength: null,
            SiegeDefenderStrength: null,
            AttackerSiegeEnginesCount: null,
            DefenderSiegeEnginesCount: null,
            PlayerTotalTroopCount: playerTotalTroops,
            PlayerHealthyTroopCount: playerHealthy,
            PlayerWoundedTroopCount: playerWounded,
            PlayerPartyStrength: world?.PlayerPartyStrength,
            PlayerFactionName: world?.PlayerFactionName,
            CurrentPlayerSettlementId: world?.CurrentSettlementId,
            CurrentPlayerSettlementName: world?.CurrentSettlementName,
            AttachedArmyName: world?.AttachedArmy?.ArmyName,
            AttachedArmyPartyCount: world?.AttachedArmy?.PartyCount,
            AttachedArmyTotalManCount: world?.AttachedArmy?.TotalManCount,
            AttachedArmyHealthyManCount: world?.AttachedArmy?.TotalHealthyMembers,
            AttachedArmyStrength: world?.AttachedArmy?.TotalStrength,
            RiskAssessmentCategory: riskCategory,
            RiskAssessmentSummaryTr: riskSummaryTr,
            MissingFieldsTr: missingFieldsTr,
            AmbiguousCandidateNamesTr: ambiguousNamesTr,
            StatusMessageTr: statusMessageTr);
    }

    private static bool HasSettlementIntentKeyword(string question)
    {
        var lower = TurkishTextNormalizer.NormalizeTurkish(question);
        foreach (var kw in SettlementIntentKeywords)
        {
            if (lower.Contains(kw, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsLocationRelativeQuery(string question)
    {
        var folded = TurkishTextNormalizer.FoldWithApostropheStem(question);
        foreach (var phrase in LocationRelativePhrases)
        {
            if (folded.Contains(TurkishTextNormalizer.FoldDiacritics(phrase), StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private enum SettlementMatchStatus
    {
        None,
        Exact,
        Normalized,
        Fuzzy,
        Ambiguous
    }

    private sealed record SettlementMatchResult(
        SettlementMatchStatus Status,
        SettlementStatusSnapshot? Resolved,
        string? MatchedExpression,
        IReadOnlyList<SettlementStatusSnapshot> Candidates);

    private static SettlementMatchResult TryResolveExplicitSettlement(
        string question,
        IReadOnlyList<SettlementStatusSnapshot> settlements,
        out string? extractedNameCandidate)
    {
        extractedNameCandidate = ExtractExplicitSettlementNameCandidate(question);

        if (settlements.Count == 0)
        {
            return new SettlementMatchResult(SettlementMatchStatus.None, null, extractedNameCandidate, Array.Empty<SettlementStatusSnapshot>());
        }

        // Pass 1: Direct canonical SettlementId token in question.
        var rawTokens = question.Split(new[] { ' ', '\t', ',', '.', '?', '!', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in rawTokens)
        {
            var exactById = settlements.FirstOrDefault(s => string.Equals(s.SettlementId, token, StringComparison.Ordinal));
            if (exactById is not null)
            {
                return new SettlementMatchResult(SettlementMatchStatus.Exact, exactById, token, Array.Empty<SettlementStatusSnapshot>());
            }
        }

        // Build folded settlement index (ordered longest name first so multi-word names match before single words).
        var indexed = settlements
            .Select(s => (Settlement: s, FoldedName: TurkishTextNormalizer.FoldDiacritics(s.Name)))
            .Where(x => x.FoldedName.Length >= 3)
            .OrderByDescending(x => x.FoldedName.Length)
            .ThenBy(x => x.Settlement.SettlementId, StringComparer.Ordinal)
            .ToArray();

        // Pass 2: If an explicit candidate phrase was extracted (e.g. "Poros" from "Poros'u" or "Poros şehrine"), resolve it first!
        if (!string.IsNullOrWhiteSpace(extractedNameCandidate))
        {
            var candidateFolded = TurkishTextNormalizer.FoldWithApostropheStem(extractedNameCandidate);
            var exactMatches = indexed.Where(x => string.Equals(x.FoldedName, candidateFolded, StringComparison.Ordinal)).ToArray();
            if (exactMatches.Length == 1)
            {
                var isExactCase = string.Equals(exactMatches[0].Settlement.Name, extractedNameCandidate.Trim(), StringComparison.Ordinal);
                return new SettlementMatchResult(
                    isExactCase ? SettlementMatchStatus.Exact : SettlementMatchStatus.Normalized,
                    exactMatches[0].Settlement,
                    extractedNameCandidate,
                    Array.Empty<SettlementStatusSnapshot>());
            }
            if (exactMatches.Length > 1)
            {
                return new SettlementMatchResult(
                    SettlementMatchStatus.Ambiguous,
                    null,
                    extractedNameCandidate,
                    exactMatches.Select(x => x.Settlement).ToArray());
            }

            // Prefix/stem match for ambiguous short prefixes (e.g., "Por" or multi-match castle prefix) or fuzzy spelling variant (e.g., "Poroz" -> "Poros").
            var fuzzyScored = new List<(SettlementStatusSnapshot Settlement, double Score)>();
            foreach (var item in indexed)
            {
                if (candidateFolded.Length >= 4 &&
                    item.FoldedName.StartsWith(candidateFolded, StringComparison.Ordinal) &&
                    item.FoldedName.Length - candidateFolded.Length <= 8)
                {
                    fuzzyScored.Add((item.Settlement, 0.86));
                    continue;
                }

                if (Math.Abs(item.FoldedName.Length - candidateFolded.Length) <= 2)
                {
                    var dist = TurkishTextNormalizer.ComputeDamerauLevenshteinDistance(candidateFolded, item.FoldedName);
                    var maxEdits = candidateFolded.Length >= 6 ? 2 : 1;
                    if (dist <= maxEdits)
                    {
                        var sim = TurkishTextNormalizer.ComputeSimilarity(candidateFolded, item.FoldedName);
                        if (sim >= 0.78)
                        {
                            fuzzyScored.Add((item.Settlement, sim));
                        }
                    }
                }
            }

            if (fuzzyScored.Count > 0)
            {
                fuzzyScored.Sort((a, b) => b.Score.CompareTo(a.Score));
                var topScore = fuzzyScored[0].Score;
                var close = fuzzyScored.Where(x => (topScore - x.Score) < 0.08).Select(x => x.Settlement).ToArray();
                if (close.Length > 1)
                {
                    return new SettlementMatchResult(SettlementMatchStatus.Ambiguous, null, extractedNameCandidate, close);
                }

                return new SettlementMatchResult(SettlementMatchStatus.Fuzzy, close[0], extractedNameCandidate, Array.Empty<SettlementStatusSnapshot>());
            }
        }

        // Pass 3: Scan the full folded question for any exact bounded settlement name (e.g. "Poros" inside "Poros şehrine saldırsam...").
        var foldedQuestion = TurkishTextNormalizer.FoldWithApostropheStem(question);
        var hits = new List<SettlementStatusSnapshot>();
        foreach (var item in indexed)
        {
            if (ContainsBoundedPhrase(foldedQuestion, item.FoldedName))
            {
                if (!hits.Any(h => string.Equals(h.SettlementId, item.Settlement.SettlementId, StringComparison.Ordinal)))
                {
                    hits.Add(item.Settlement);
                }
            }
        }

        if (hits.Count == 1)
        {
            var isExactCase = question.Contains(hits[0].Name, StringComparison.Ordinal);
            return new SettlementMatchResult(
                isExactCase ? SettlementMatchStatus.Exact : SettlementMatchStatus.Normalized,
                hits[0],
                hits[0].Name,
                Array.Empty<SettlementStatusSnapshot>());
        }

        if (hits.Count > 1)
        {
            // If all hits share the same name (duplicate name in modded/test data), report Ambiguous.
            var sameName = hits.Where(h => string.Equals(
                TurkishTextNormalizer.FoldDiacritics(h.Name),
                TurkishTextNormalizer.FoldDiacritics(hits[0].Name),
                StringComparison.Ordinal)).ToArray();
            if (sameName.Length > 1)
            {
                return new SettlementMatchResult(SettlementMatchStatus.Ambiguous, null, hits[0].Name, sameName);
            }

            return new SettlementMatchResult(SettlementMatchStatus.Ambiguous, null, string.Join(" / ", hits.Select(h => h.Name)), hits.ToArray());
        }

        return new SettlementMatchResult(SettlementMatchStatus.None, null, extractedNameCandidate, Array.Empty<SettlementStatusSnapshot>());
    }

    private static string? ExtractExplicitSettlementNameCandidate(string question)
    {
        var m1 = NamedSettlementBeforeNounRegex.Match(question);
        if (m1.Success)
        {
            var candidate = m1.Groups[1].Value.Trim();
            var tokens = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            while (tokens.Count > 1 && NonSettlementTargetWords.Contains(TurkishTextNormalizer.FoldWithApostropheStem(tokens[0])))
            {
                tokens.RemoveAt(0);
            }
            var cleaned = string.Join(' ', tokens).Trim();
            var folded = TurkishTextNormalizer.FoldWithApostropheStem(cleaned);
            if (folded.Length >= 3 && !NonSettlementTargetWords.Contains(folded))
            {
                return cleaned;
            }
        }

        foreach (Match m2 in ApostropheProperNounRegex.Matches(question))
        {
            var candidate = m2.Groups[1].Value.Trim();
            var folded = TurkishTextNormalizer.FoldDiacritics(candidate);
            if (folded.Length >= 3 && !NonSettlementTargetWords.Contains(folded))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool ContainsBoundedPhrase(string text, string phrase)
    {
        var searchFrom = 0;
        while (searchFrom <= text.Length - phrase.Length)
        {
            var idx = text.IndexOf(phrase, searchFrom, StringComparison.Ordinal);
            if (idx < 0) return false;
            var end = idx + phrase.Length;
            var startOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            if (startOk)
            {
                if (end == text.Length || !char.IsLetterOrDigit(text[end]))
                {
                    return true;
                }

                // Allow short Turkish case suffix attached without apostrophe (e.g., "porosa", "porosu", "porosun").
                var suffixEnd = end;
                while (suffixEnd < text.Length && char.IsLetter(text[suffixEnd]) && (suffixEnd - end) <= 3)
                {
                    suffixEnd++;
                }
                if (suffixEnd == text.Length || !char.IsLetterOrDigit(text[suffixEnd]))
                {
                    return true;
                }
            }
            searchFrom = idx + 1;
        }
        return false;
    }

    private static string TranslateSettlementTypeTr(string? type) => type switch
    {
        SettlementTypes.Town => "Şehir",
        SettlementTypes.Castle => "Kale",
        SettlementTypes.Village => "Köy",
        _ => "Yerleşim"
    };
}
