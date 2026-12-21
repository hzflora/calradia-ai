using System.Globalization;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IPrisonerRecruitmentIntelligenceService
{
    AdvisorPrisonerRecruitmentContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        ArmyAnalysisResponse armyAnalysis);
}

/// <summary>
/// Deterministic prisoner recruitment intelligence service.
/// Uses live V8 <see cref="PrisonerRecruitmentSnapshot"/> enriched with canonical Turkish metadata
/// from the single shared <see cref="IGameDataMetadataProvider"/>.
/// Strictly distinguishes RecruitableNow, NotYetRecruitable, Restricted, and Unknown states,
/// never fabricates recruitment probabilities, and never mutates game state.
/// </summary>
public sealed class PrisonerRecruitmentIntelligenceService : IPrisonerRecruitmentIntelligenceService
{
    private static readonly string[] PrisonerKeywords =
    [
        "esir", "tutsak"
    ];

    private static readonly string[] StrategicKeywords =
    [
        "piyade", "okcu", "suvari", "atli okcu", "dengeli", "guclendir", "kompozisyon",
        "oncelik", "hangilerini almaliyim", "hangilerini katmaliyim", "bekletmeliyim", "tavsiye", "oner"
    ];

    private readonly IGameDataMetadataProvider _metadataProvider;

    public PrisonerRecruitmentIntelligenceService(IGameDataMetadataProvider metadataProvider)
    {
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
    }

    public AdvisorPrisonerRecruitmentContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        ArmyAnalysisResponse armyAnalysis)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return null;
        }

        var folded = TurkishTextNormalizer.FoldDiacritics(question);
        if (!ContainsAny(folded, PrisonerKeywords))
        {
            return null;
        }

        var isStrategic = ContainsAny(folded, StrategicKeywords);
        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        if (snapshot is null)
        {
            return new AdvisorPrisonerRecruitmentContext(
                HasPrisonerRecruitmentIntent: true,
                IsStrategicRecruitmentRecommendation: isStrategic,
                IsAvailable: false,
                CaptureStatus: "noActiveCampaign",
                TotalPrisonerCount: null,
                TotalRecruitableNowCount: 0,
                RecruitableNowEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                NotYetRecruitableEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                RestrictedEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                UnknownEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                CompositionRecommendationHintsTr: Array.Empty<string>(),
                MissingFieldsTr: ["Aktif kampanya oturumu"],
                StatusMessageTr: "Aktif kampanya bağlantısı yok; esirlerin katılım uygunluğu okunamıyor.",
                TransparencySummaryTr: "Esir katılımı: Aktif kampanya yok.");
        }

        var totalPrisoners = snapshot.PrisonerRoster?.CapturedTotalCount;
        var recruitment = snapshot.PrisonerRecruitment;

        // If V8 prisonerRecruitment is absent, fall back honestly to PrisonerRoster inventory with Unknown recruitment state (NEVER assume recruitable!).
        if (recruitment is null || recruitment.CaptureStatus == WorldContextCaptureStatus.Unavailable)
        {
            var unknownFromRoster = new List<AdvisorPrisonerRecruitmentItem>();
            if (snapshot.PrisonerRoster is not null)
            {
                foreach (var p in snapshot.PrisonerRoster.Entries)
                {
                    var meta = _metadataProvider.ResolveTroop(p.TroopStringId);
                    var display = p.IsHero && !string.IsNullOrWhiteSpace(p.RuntimeDisplayName) ? p.RuntimeDisplayName! : meta.DisplayName;
                    var culture = p.IsHero
                        ? (!string.IsNullOrWhiteSpace(p.RuntimeCultureId) ? _metadataProvider.ResolveCultureDisplayName(p.RuntimeCultureId) ?? p.RuntimeCultureId : null)
                        : meta.CultureDisplayName;
                    unknownFromRoster.Add(new AdvisorPrisonerRecruitmentItem(
                        TroopStringId: p.TroopStringId,
                        DisplayNameTr: display,
                        CultureDisplayNameTr: culture,
                        Tier: p.IsHero ? null : meta.Tier,
                        RoleLabelTr: p.IsHero ? "Özel" : TranslateRoleLabelTr(meta.TroopRole),
                        Count: p.Count,
                        IsHero: p.IsHero,
                        RecruitmentState: p.IsHero ? PrisonerRecruitmentStates.Restricted : PrisonerRecruitmentStates.Unknown,
                        RecruitableNowCount: p.IsHero ? 0 : (int?)null,
                        CurrentConformity: null,
                        ConformityNeededPerPrisoner: null,
                        ConformityGainPerHour: null,
                        EstimatedHoursToNextRecruitable: null,
                        MoraleEffectPerRecruit: null,
                        RestrictionReasonTr: p.IsHero ? "Esir kahramanlar normal esir alımıyla katılamaz." : null));
                }
            }

            return new AdvisorPrisonerRecruitmentContext(
                HasPrisonerRecruitmentIntent: true,
                IsStrategicRecruitmentRecommendation: isStrategic,
                IsAvailable: false,
                CaptureStatus: "unavailable",
                TotalPrisonerCount: totalPrisoners,
                TotalRecruitableNowCount: 0,
                RecruitableNowEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                NotYetRecruitableEntries: Array.Empty<AdvisorPrisonerRecruitmentItem>(),
                RestrictedEntries: Array.AsReadOnly(unknownFromRoster.Where(x => x.RecruitmentState == PrisonerRecruitmentStates.Restricted).ToArray()),
                UnknownEntries: Array.AsReadOnly(unknownFromRoster.Where(x => x.RecruitmentState == PrisonerRecruitmentStates.Unknown).ToArray()),
                CompositionRecommendationHintsTr: Array.Empty<string>(),
                MissingFieldsTr: ["Canlı esir katılım uygunluğu (GameBridge V8 gerekli)"],
                StatusMessageTr: $"Canlı esir katılım uygunluğu bu snapshot sürümünde (V{snapshot.SchemaVersion}) yok; esirler listelenebilir ancak şu an kimin katılabileceği doğrulanamadı.",
                TransparencySummaryTr: $"Esirler: Toplam {totalPrisoners?.ToString(CultureInfo.InvariantCulture) ?? "?"} (katılım uygunluğu V8 gerektirir).");
        }

        var recruitableNow = new List<AdvisorPrisonerRecruitmentItem>();
        var notYet = new List<AdvisorPrisonerRecruitmentItem>();
        var restricted = new List<AdvisorPrisonerRecruitmentItem>();
        var unknown = new List<AdvisorPrisonerRecruitmentItem>();
        var missingFields = new List<string>();

        foreach (var e in recruitment.Entries)
        {
            var meta = _metadataProvider.ResolveTroop(e.TroopStringId);
            var displayName = e.IsHero && !string.IsNullOrWhiteSpace(e.RuntimeDisplayName)
                ? e.RuntimeDisplayName!
                : meta.DisplayName;
            var culture = e.IsHero
                ? (!string.IsNullOrWhiteSpace(e.RuntimeCultureId) ? _metadataProvider.ResolveCultureDisplayName(e.RuntimeCultureId) ?? e.RuntimeCultureId : null)
                : (!string.IsNullOrWhiteSpace(meta.CultureId) ? _metadataProvider.ResolveCultureDisplayName(meta.CultureId) ?? meta.CultureDisplayName : meta.CultureDisplayName);

            var item = new AdvisorPrisonerRecruitmentItem(
                TroopStringId: e.TroopStringId,
                DisplayNameTr: displayName,
                CultureDisplayNameTr: culture,
                Tier: e.IsHero ? null : meta.Tier,
                RoleLabelTr: e.IsHero ? "Özel" : TranslateRoleLabelTr(meta.TroopRole),
                Count: e.Count,
                IsHero: e.IsHero,
                RecruitmentState: e.RecruitmentState,
                RecruitableNowCount: e.RecruitableNowCount,
                CurrentConformity: e.CurrentConformity,
                ConformityNeededPerPrisoner: e.ConformityNeededPerPrisoner,
                ConformityGainPerHour: e.ConformityGainPerHour,
                EstimatedHoursToNextRecruitable: e.EstimatedHoursToNextRecruitable,
                MoraleEffectPerRecruit: e.MoraleEffectPerRecruit,
                RestrictionReasonTr: e.RestrictionReason);

            switch (e.RecruitmentState)
            {
                case PrisonerRecruitmentStates.RecruitableNow:
                    recruitableNow.Add(item);
                    break;
                case PrisonerRecruitmentStates.NotYetRecruitable:
                    notYet.Add(item);
                    break;
                case PrisonerRecruitmentStates.Restricted:
                    restricted.Add(item);
                    break;
                default:
                    unknown.Add(item);
                    break;
            }
        }

        if (unknown.Count > 0)
        {
            missingFields.Add("Bazı esirlerin katılım durumu doğrulanamadı");
        }

        var hints = BuildCompositionHints(recruitableNow, armyAnalysis);
        var effectiveTotal = totalPrisoners ?? recruitment.Entries.Sum(x => x.Count);
        var statusMsg = effectiveTotal == 0
            ? "Birliğinde şu anda hiç esir bulunmuyor."
            : recruitment.TotalRecruitableNowCount > 0
                ? $"Toplam {effectiveTotal} esirden {recruitment.TotalRecruitableNowCount} tanesi şu anda birliğine katılmaya hazır ({notYet.Sum(x => x.Count)} henüz hazır değil, {restricted.Sum(x => x.Count)} kısıtlı)."
                : $"Toplam {effectiveTotal} esir var ancak şu anda hemen katılmaya hazır esir bulunmuyor ({notYet.Sum(x => x.Count)} beklemede, {restricted.Sum(x => x.Count)} kısıtlı).";

        var transparency = $"Esirler: {effectiveTotal} toplam · Hemen katılabilir: {recruitment.TotalRecruitableNowCount} · Beklemede: {notYet.Sum(x => x.Count)} · Kısıtlı: {restricted.Sum(x => x.Count)}";

        return new AdvisorPrisonerRecruitmentContext(
            HasPrisonerRecruitmentIntent: true,
            IsStrategicRecruitmentRecommendation: isStrategic,
            IsAvailable: true,
            CaptureStatus: WorldContextCaptureStatuses.ToWireString(recruitment.CaptureStatus),
            TotalPrisonerCount: effectiveTotal,
            TotalRecruitableNowCount: recruitment.TotalRecruitableNowCount,
            RecruitableNowEntries: Array.AsReadOnly(recruitableNow.ToArray()),
            NotYetRecruitableEntries: Array.AsReadOnly(notYet.ToArray()),
            RestrictedEntries: Array.AsReadOnly(restricted.ToArray()),
            UnknownEntries: Array.AsReadOnly(unknown.ToArray()),
            CompositionRecommendationHintsTr: Array.AsReadOnly(hints.ToArray()),
            MissingFieldsTr: Array.AsReadOnly(missingFields.ToArray()),
            StatusMessageTr: statusMsg,
            TransparencySummaryTr: transparency);
    }

    private static string TranslateRoleLabelTr(string? troopRole)
    {
        if (string.IsNullOrWhiteSpace(troopRole))
        {
            return "Bilinmiyor";
        }

        return troopRole.Trim() switch
        {
            "Infantry" => "Piyade",
            "Ranged" => "Okçu",
            "Cavalry" => "Süvari",
            "HorseArcher" => "Atlı Okçu",
            "Special" => "Özel",
            _ => troopRole
        };
    }

    private static List<string> BuildCompositionHints(
        List<AdvisorPrisonerRecruitmentItem> recruitableNow,
        ArmyAnalysisResponse armyAnalysis)
    {
        var hints = new List<string>();
        if (recruitableNow.Count == 0)
        {
            return hints;
        }

        var report = armyAnalysis?.Report;
        if (report is null || report.Totals.CombatTroopCount <= 0)
        {
            return hints;
        }

        decimal GetRolePct(string role) =>
            report.RoleDistribution.Entries.FirstOrDefault(r => string.Equals(r.Role, role, StringComparison.OrdinalIgnoreCase))?.Percentage ?? 0m;

        var infPct = GetRolePct("Infantry");
        var rngPct = GetRolePct("Ranged");
        var cavPct = GetRolePct("Cavalry");

        var infCands = recruitableNow.Where(e => string.Equals(e.RoleLabelTr, "Piyade", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Tier ?? 0).ThenByDescending(e => e.RecruitableNowCount ?? 0).Take(3).ToArray();
        if (infCands.Length > 0 && infPct < 40m)
        {
            hints.Add($"Piyade desteği için hemen alınabilecek adaylar (mevcut piyade %{infPct.ToString("0.#", CultureInfo.InvariantCulture)}): {string.Join(", ", infCands.Select(c => $"{c.DisplayNameTr} x{c.RecruitableNowCount} (T{c.Tier?.ToString(CultureInfo.InvariantCulture) ?? "?"})"))}.");
        }

        var rngCands = recruitableNow.Where(e => string.Equals(e.RoleLabelTr, "Okçu", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Tier ?? 0).ThenByDescending(e => e.RecruitableNowCount ?? 0).Take(3).ToArray();
        if (rngCands.Length > 0 && rngPct < 25m)
        {
            hints.Add($"Menzilli desteği için hemen alınabilecek adaylar (mevcut okçu %{rngPct.ToString("0.#", CultureInfo.InvariantCulture)}): {string.Join(", ", rngCands.Select(c => $"{c.DisplayNameTr} x{c.RecruitableNowCount} (T{c.Tier?.ToString(CultureInfo.InvariantCulture) ?? "?"})"))}.");
        }

        var cavCands = recruitableNow.Where(e => string.Equals(e.RoleLabelTr, "Süvari", StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals(e.RoleLabelTr, "Atlı Okçu", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Tier ?? 0).ThenByDescending(e => e.RecruitableNowCount ?? 0).Take(3).ToArray();
        if (cavCands.Length > 0 && cavPct < 20m)
        {
            hints.Add($"Süvari kanadı için hemen alınabilecek adaylar: {string.Join(", ", cavCands.Select(c => $"{c.DisplayNameTr} x{c.RecruitableNowCount} ({c.RoleLabelTr}, T{c.Tier?.ToString(CultureInfo.InvariantCulture) ?? "?"})"))}.");
        }

        return hints;
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
