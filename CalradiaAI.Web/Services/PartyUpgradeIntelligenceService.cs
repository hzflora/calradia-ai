using System.Globalization;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IPartyUpgradeIntelligenceService
{
    AdvisorPartyUpgradeContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        ArmyAnalysisResponse armyAnalysis);
}

/// <summary>
/// Deterministic current-party troop upgrade intelligence service.
/// Uses live V8 <see cref="PartyUpgradeSnapshot"/> eligibility data enriched with canonical
/// Turkish display names, roles, tiers, and cultures from the single shared <see cref="IGameDataMetadataProvider"/>.
/// Never marks troops as upgrade-ready merely because static GameData defines upgrade targets.
/// </summary>
public sealed class PartyUpgradeIntelligenceService : IPartyUpgradeIntelligenceService
{
    private static readonly string[] PartyUpgradeKeywords =
    [
        "yukseltmeye hazir", "terfiye hazir", "yukseltebilirim", "yukseltebilecegim",
        "terfi ettirebilirim", "yukseltme seceneklerim", "yukseltme onceli", "yukseltmeye oncelik",
        "hangi askerleri yukselt", "hangi birliklerim", "birligimde hangi asker", "ordumda hangi asker",
        "yukseltmeliyim"
    ];

    private static readonly string[] StrategicPriorityKeywords =
    [
        "oncelik", "guclendir", "piyade hatt", "okcu deste", "suvari", "dengeli",
        "kompozisyon", "nasil gelistir", "zayiflik", "hangilerine oncelik", "yukseltmeliyim"
    ];

    private readonly IGameDataMetadataProvider _metadataProvider;

    public PartyUpgradeIntelligenceService(IGameDataMetadataProvider metadataProvider)
    {
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
    }

    public AdvisorPartyUpgradeContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        ArmyAnalysisResponse armyAnalysis)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return null;
        }

        var folded = TurkishTextNormalizer.FoldDiacritics(question);
        var hasUpgradeIntent = ContainsAny(folded, PartyUpgradeKeywords) ||
                               ((folded.Contains("birligim", StringComparison.Ordinal) ||
                                 folded.Contains("ordum", StringComparison.Ordinal) ||
                                 folded.Contains("askerlerim", StringComparison.Ordinal)) &&
                                (folded.Contains("yuksel", StringComparison.Ordinal) ||
                                 folded.Contains("terfi", StringComparison.Ordinal)));

        if (!hasUpgradeIntent)
        {
            return null;
        }

        var isStrategic = ContainsAny(folded, StrategicPriorityKeywords);
        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        if (snapshot is null)
        {
            return new AdvisorPartyUpgradeContext(
                HasPartyUpgradeIntent: true,
                IsStrategicUpgradeRecommendation: isStrategic,
                IsAvailable: false,
                CaptureStatus: "noActiveCampaign",
                PlayerGold: null,
                TotalUpgradeReadyCount: 0,
                EligibleEntries: Array.Empty<AdvisorPartyUpgradeEntryItem>(),
                IneligibleEntries: Array.Empty<AdvisorPartyUpgradeEntryItem>(),
                CompositionPriorityHintsTr: Array.Empty<string>(),
                MissingFieldsTr: ["Aktif kampanya oturumu"],
                StatusMessageTr: "Aktif kampanya bağlantısı yok; birliğindeki askerlerin yükseltme durumu okunamıyor.",
                TransparencySummaryTr: "Birlik yükseltme: Aktif kampanya yok.");
        }

        var upgrades = snapshot.PartyUpgrades;
        if (upgrades is null || upgrades.CaptureStatus == WorldContextCaptureStatus.Unavailable)
        {
            return new AdvisorPartyUpgradeContext(
                HasPartyUpgradeIntent: true,
                IsStrategicUpgradeRecommendation: isStrategic,
                IsAvailable: false,
                CaptureStatus: "unavailable",
                PlayerGold: snapshot.Gold,
                TotalUpgradeReadyCount: 0,
                EligibleEntries: Array.Empty<AdvisorPartyUpgradeEntryItem>(),
                IneligibleEntries: Array.Empty<AdvisorPartyUpgradeEntryItem>(),
                CompositionPriorityHintsTr: Array.Empty<string>(),
                MissingFieldsTr: ["Canlı asker XP ve yükseltme uygunluğu (GameBridge V8 gerekli)"],
                StatusMessageTr: $"Canlı birlik yükseltme uygunluğu bu snapshot sürümünde (V{snapshot.SchemaVersion}) mevcut değil; statik katalogdan canlı uygunluk tahmin edilmez.",
                TransparencySummaryTr: $"Birlik yükseltme: Canlı V8 verisi yok (snapshot V{snapshot.SchemaVersion}).");
        }

        var eligibleList = new List<AdvisorPartyUpgradeEntryItem>();
        var ineligibleList = new List<AdvisorPartyUpgradeEntryItem>();
        var missingFields = new List<string>();
        var hasUnknown = false;

        foreach (var entry in upgrades.Entries)
        {
            var meta = _metadataProvider.ResolveTroop(entry.TroopStringId);
            var cultureTr = !string.IsNullOrWhiteSpace(meta.CultureId)
                ? (_metadataProvider.ResolveCultureDisplayName(meta.CultureId) ?? meta.CultureDisplayName)
                : meta.CultureDisplayName;

            var targetItems = new List<AdvisorPartyUpgradeTargetItem>(entry.Targets.Count);
            foreach (var tgt in entry.Targets)
            {
                var tgtMeta = _metadataProvider.ResolveTroop(tgt.TargetStringId);
                var targetNameTr = !string.IsNullOrWhiteSpace(tgtMeta.DisplayName) && !string.Equals(tgtMeta.DisplayName, tgt.TargetStringId, StringComparison.Ordinal)
                    ? tgtMeta.DisplayName
                    : (tgt.TargetDisplayName ?? tgt.TargetStringId);

                targetItems.Add(new AdvisorPartyUpgradeTargetItem(
                    TargetStringId: tgt.TargetStringId,
                    TargetNameTr: targetNameTr,
                    TargetRoleLabelTr: TranslateRoleLabelTr(tgtMeta.TroopRole),
                    TargetTier: tgtMeta.Tier,
                    RequiredXpPerTroop: tgt.RequiredXpPerTroop,
                    RequiredGoldPerTroop: tgt.RequiredGoldPerTroop,
                    RequiredItemCategoryId: tgt.RequiredItemCategoryId,
                    RequiredItemCategoryNameTr: TranslateItemCategoryTr(tgt.RequiredItemCategoryId, tgt.RequiredItemCategoryName),
                    AvailableRequiredItemCount: tgt.AvailableRequiredItemCount,
                    HasRequiredItems: tgt.HasRequiredItems,
                    HasRequiredPerks: tgt.HasRequiredPerks,
                    RequiredPerkName: tgt.RequiredPerkName,
                    XpReadyCount: tgt.XpReadyCount,
                    EligibleCount: tgt.EligibleCount,
                    EligibilityState: tgt.EligibilityState));
            }

            if (entry.EligibilityState == PartyUpgradeEligibilityStates.UnknownEligibility)
            {
                hasUnknown = true;
            }

            var item = new AdvisorPartyUpgradeEntryItem(
                TroopStringId: entry.TroopStringId,
                TroopNameTr: meta.DisplayName,
                CultureDisplayNameTr: cultureTr,
                Tier: meta.Tier,
                RoleLabelTr: TranslateRoleLabelTr(meta.TroopRole),
                Count: entry.Count,
                WoundedCount: entry.WoundedCount,
                CurrentXp: entry.CurrentXp,
                EligibilityState: entry.EligibilityState,
                TotalEligibleCount: entry.TotalEligibleCount,
                Targets: Array.AsReadOnly(targetItems.ToArray()));

            if (entry.EligibilityState == PartyUpgradeEligibilityStates.EligibleNow && (entry.TotalEligibleCount ?? 0) > 0)
            {
                eligibleList.Add(item);
            }
            else if (entry.Targets.Count > 0 || entry.EligibilityState == PartyUpgradeEligibilityStates.UnknownEligibility)
            {
                ineligibleList.Add(item);
            }
        }

        if (hasUnknown)
        {
            missingFields.Add("Bazı birliklerin yükseltme uygunluğu doğrulanamadı");
        }

        var hints = BuildCompositionHints(eligibleList, ineligibleList, armyAnalysis);
        var statusMsg = eligibleList.Count > 0
            ? $"Birliğinde şu anda yükseltmeye hazır {upgrades.TotalUpgradeReadyCount} asker ({eligibleList.Count} birlik türü) bulunuyor."
            : (ineligibleList.Any(x => x.EligibilityState == PartyUpgradeEligibilityStates.MissingResources)
                ? "Şu anda hemen yükseltilebilecek asker yok; bazı birliklerde XP yeterli ancak binek, altın veya yetenek eksik."
                : "Şu anda yükseltmeye hazır asker bulunmuyor.");

        var topNames = eligibleList.Take(3).Select(e => $"{e.TroopNameTr} ({e.TotalEligibleCount ?? 0})").ToArray();
        var transparency = eligibleList.Count > 0
            ? $"Yükseltmeye hazır: {upgrades.TotalUpgradeReadyCount} asker ({string.Join(", ", topNames)})"
            : $"Yükseltmeye hazır: 0 asker ({ineligibleList.Count} geliştirilebilir tür izleniyor)";

        return new AdvisorPartyUpgradeContext(
            HasPartyUpgradeIntent: true,
            IsStrategicUpgradeRecommendation: isStrategic,
            IsAvailable: true,
            CaptureStatus: WorldContextCaptureStatuses.ToWireString(upgrades.CaptureStatus),
            PlayerGold: upgrades.PlayerGold ?? snapshot.Gold,
            TotalUpgradeReadyCount: upgrades.TotalUpgradeReadyCount,
            EligibleEntries: Array.AsReadOnly(eligibleList.ToArray()),
            IneligibleEntries: Array.AsReadOnly(ineligibleList.ToArray()),
            CompositionPriorityHintsTr: Array.AsReadOnly(hints.ToArray()),
            MissingFieldsTr: Array.AsReadOnly(missingFields.ToArray()),
            StatusMessageTr: statusMsg,
            TransparencySummaryTr: transparency);
    }

    private static List<string> BuildCompositionHints(
        List<AdvisorPartyUpgradeEntryItem> eligible,
        List<AdvisorPartyUpgradeEntryItem> ineligible,
        ArmyAnalysisResponse armyAnalysis)
    {
        var hints = new List<string>();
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
        var haPct = GetRolePct("HorseArcher");

        if (infPct < 35m)
        {
            var infOptions = eligible
                .SelectMany(e => e.Targets.Where(t => t.EligibilityState == PartyUpgradeEligibilityStates.EligibleNow &&
                                                      string.Equals(t.TargetRoleLabelTr, "Piyade", StringComparison.OrdinalIgnoreCase))
                    .Select(t => $"{e.TroopNameTr} → {t.TargetNameTr} ({t.EligibleCount ?? 0} hazır)"))
                .Take(3)
                .ToArray();
            if (infOptions.Length > 0)
            {
                hints.Add($"Piyade oranı düşük (%{infPct.ToString("0.#", CultureInfo.InvariantCulture)}); piyade hattını güçlendirmek için hazır seçenekler: {string.Join(", ", infOptions)}.");
            }
        }

        if (rngPct < 20m)
        {
            var rngOptions = eligible
                .SelectMany(e => e.Targets.Where(t => t.EligibilityState == PartyUpgradeEligibilityStates.EligibleNow &&
                                                      string.Equals(t.TargetRoleLabelTr, "Okçu", StringComparison.OrdinalIgnoreCase))
                    .Select(t => $"{e.TroopNameTr} → {t.TargetNameTr} ({t.EligibleCount ?? 0} hazır)"))
                .Take(3)
                .ToArray();
            if (rngOptions.Length > 0)
            {
                hints.Add($"Okçu/menzilli desteği düşük (%{rngPct.ToString("0.#", CultureInfo.InvariantCulture)}); hazır menzilli seçenekler: {string.Join(", ", rngOptions)}.");
            }
        }

        if (cavPct + haPct < 15m)
        {
            var cavOptions = eligible
                .SelectMany(e => e.Targets.Where(t => t.EligibilityState == PartyUpgradeEligibilityStates.EligibleNow &&
                                                      (string.Equals(t.TargetRoleLabelTr, "Süvari", StringComparison.OrdinalIgnoreCase) ||
                                                       string.Equals(t.TargetRoleLabelTr, "Atlı Okçu", StringComparison.OrdinalIgnoreCase)))
                    .Select(t => $"{e.TroopNameTr} → {t.TargetNameTr} ({t.EligibleCount ?? 0} hazır)"))
                .Take(3)
                .ToArray();
            if (cavOptions.Length > 0)
            {
                hints.Add($"Süvari hareketliliği düşük (%{(cavPct + haPct).ToString("0.#", CultureInfo.InvariantCulture)}); hazır süvari yükseltmeleri: {string.Join(", ", cavOptions)}.");
            }
        }

        var missingItemEntries = ineligible
            .Where(e => e.EligibilityState == PartyUpgradeEligibilityStates.MissingResources)
            .Take(3)
            .Select(e =>
            {
                var t = e.Targets.FirstOrDefault(x => x.EligibilityState == PartyUpgradeEligibilityStates.MissingResources);
                var req = t?.RequiredItemCategoryNameTr ?? t?.RequiredItemCategoryId ?? "kaynak/yetenek";
                return $"{e.TroopNameTr} → {t?.TargetNameTr ?? "?"} ({req} eksik)";
            })
            .ToArray();
        if (missingItemEntries.Length > 0)
        {
            hints.Add($"XP hazır olup kaynak/yetenek bekleyenler: {string.Join(", ", missingItemEntries)}.");
        }

        return hints;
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

    private static string? TranslateItemCategoryTr(string? categoryId, string? runtimeName)
    {
        if (string.IsNullOrWhiteSpace(categoryId)) return runtimeName;
        return categoryId.ToLowerInvariant() switch
        {
            "horse" => "Binek Atı (horse)",
            "war_horse" => "Savaş Atı (war_horse)",
            "noble_horse" => "Soyluların Atı (noble_horse)",
            _ => !string.IsNullOrWhiteSpace(runtimeName) ? $"{runtimeName} ({categoryId})" : categoryId
        };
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
