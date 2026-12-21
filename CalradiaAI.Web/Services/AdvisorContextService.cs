using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IAdvisorContextService
{
    AdvisorContextEnvelope BuildContext(string question);
}

/// <summary>
/// Read-only Web-side aggregator producing an atomic, single-snapshot <see cref="AdvisorContextEnvelope"/>
/// from the existing <see cref="SnapshotStore"/>, <see cref="ILiveArmyAnalysisService"/>,
/// <see cref="IGameDataMetadataProvider"/>, and <see cref="IStaticGameDataRetriever"/>.
/// Never caches snapshots separately and never calls any LLM provider directly.
/// </summary>
public sealed class AdvisorContextService : IAdvisorContextService
{
    public const int MaxHeroEntries = 12;
    public const int MaxPrisonerHeroEntries = 10;

    private readonly SnapshotStore _snapshotStore;
    private readonly ILiveArmyAnalysisService _armyAnalysisService;
    private readonly IGameDataMetadataProvider _metadataProvider;
    private readonly IStaticGameDataRetriever _staticRetriever;
    private readonly ISettlementIntelligenceService _settlementService;
    private readonly IKingdomIntelligenceService _kingdomService;
    private readonly IPartyUpgradeIntelligenceService _partyUpgradeService;
    private readonly IPrisonerRecruitmentIntelligenceService _prisonerRecruitmentService;
    private readonly IBattleIntelligenceService _battleService;
    private readonly TimeProvider _timeProvider;

    public AdvisorContextService(
        SnapshotStore snapshotStore,
        ILiveArmyAnalysisService armyAnalysisService,
        IGameDataMetadataProvider metadataProvider,
        IStaticGameDataRetriever staticRetriever,
        TimeProvider timeProvider,
        ISettlementIntelligenceService? settlementService = null,
        IKingdomIntelligenceService? kingdomService = null,
        IPartyUpgradeIntelligenceService? partyUpgradeService = null,
        IPrisonerRecruitmentIntelligenceService? prisonerRecruitmentService = null,
        IBattleIntelligenceService? battleService = null)
    {
        _snapshotStore = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
        _armyAnalysisService = armyAnalysisService ?? throw new ArgumentNullException(nameof(armyAnalysisService));
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _staticRetriever = staticRetriever ?? throw new ArgumentNullException(nameof(staticRetriever));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _settlementService = settlementService ?? new SettlementIntelligenceService();
        _kingdomService = kingdomService ?? new KingdomIntelligenceService();
        _partyUpgradeService = partyUpgradeService ?? new PartyUpgradeIntelligenceService(metadataProvider);
        _prisonerRecruitmentService = prisonerRecruitmentService ?? new PrisonerRecruitmentIntelligenceService(metadataProvider);
        _battleService = battleService ?? new BattleIntelligenceService();
    }

    public AdvisorContextEnvelope BuildContext(string question)
    {
        // Capture ONE consistent DashboardState + timestamp so every live section describes the exact same snapshot/session.
        var now = _timeProvider.GetUtcNow();
        var state = _snapshotStore.GetCurrentState();
        var snapshot = state.HasSnapshot ? state.Snapshot : null;

        var analysisResponse = _armyAnalysisService.GetArmyAnalysis(state);
        var campaignContext = BuildCampaignContext(state, snapshot, analysisResponse, now);
        var armyAnalysisContext = BuildArmyAnalysisContext(analysisResponse);
        var heroContext = BuildHeroContext(snapshot);
        var prisonerContext = BuildPrisonerContext(snapshot);
        var gameDataContext = _staticRetriever.RetrieveForQuestion(question, snapshot?.Roster);
        var settlementContext = _settlementService.AnalyzeForQuestion(question, state, now);
        var kingdomContext = _kingdomService.AnalyzeForQuestion(question, state, now);
        var partyUpgradeContext = _partyUpgradeService.AnalyzeForQuestion(question, state, analysisResponse);
        var prisonerRecruitmentContext = _prisonerRecruitmentService.AnalyzeForQuestion(question, state, analysisResponse);
        var battleContext = _battleService.AnalyzeForQuestion(question, state, now);

        var diagnostics = new List<AdvisorContextDiagnostic>();
        var truncationNotes = new List<string>();
        var isTruncated = heroContext.IsTruncated || prisonerContext.IsTruncated || gameDataContext.IsTruncated;

        if (heroContext.IsTruncated)
        {
            truncationNotes.Add($"Kahraman listesi ilk {MaxHeroEntries} kayıtla sınırlandırıldı.");
        }

        if (prisonerContext.IsTruncated)
        {
            truncationNotes.Add($"Esir kahraman listesi ilk {MaxPrisonerHeroEntries} kayıtla sınırlandırıldı.");
        }

        if (gameDataContext.IsTruncated)
        {
            truncationNotes.Add("Statik GameData eşleşmeleri veya yükseltme dalları boyut sınırına göre kısaltıldı.");
        }

        if (campaignContext.IsStale)
        {
            diagnostics.Add(new AdvisorContextDiagnostic(
                "Warning",
                "CampaignSnapshotStale",
                "Kampanya verisi güncel değil (10 saniye eşiği aşıldı); son bilinen değerler kullanılıyor."));
        }

        if (campaignContext.IsDemo)
        {
            diagnostics.Add(new AdvisorContextDiagnostic(
                "Info",
                "CampaignSnapshotDemo",
                "Mevcut kampanya verisi sentetik/demo kaynağından geliyor."));
        }

        if (campaignContext.IsPartial)
        {
            diagnostics.Add(new AdvisorContextDiagnostic(
                "Warning",
                "PartyRosterPartial",
                "Yakalanan birlik listesi kısmi; tüm düzenli orduyu kapsamayabilir."));
        }

        if (!gameDataContext.IsAvailable)
        {
            diagnostics.Add(new AdvisorContextDiagnostic(
                "Warning",
                gameDataContext.StatusCode ?? "GameDataUnavailable",
                gameDataContext.StatusMessageTr));
        }

        return new AdvisorContextEnvelope(
            ContractVersion: AdvisorContextConstants.ContractVersion,
            GeneratedAtUtc: now,
            Campaign: campaignContext,
            ArmyAnalysis: armyAnalysisContext,
            Heroes: heroContext,
            Prisoners: prisonerContext,
            GameData: gameDataContext,
            Diagnostics: Array.AsReadOnly(diagnostics.ToArray()),
            IsTruncated: isTruncated,
            TruncationNotes: Array.AsReadOnly(truncationNotes.ToArray()),
            Settlement: settlementContext,
            Kingdom: kingdomContext,
            PartyUpgrades: partyUpgradeContext,
            PrisonerRecruitment: prisonerRecruitmentContext,
            Battle: battleContext);
    }

    private AdvisorCampaignContext BuildCampaignContext(
        DashboardState state,
        CampaignSnapshot? snapshot,
        ArmyAnalysisResponse analysis,
        DateTimeOffset now)
    {
        if (snapshot is null)
        {
            var freshness = string.Equals(state.ConnectionStatus, ConnectionStatuses.Disconnected, StringComparison.Ordinal)
                ? AdvisorDataFreshness.Disconnected
                : AdvisorDataFreshness.Waiting;

            var statusTr = string.Equals(state.ConnectionStatus, ConnectionStatuses.Disconnected, StringComparison.Ordinal)
                ? "Oyun bağlantısı kesildi; aktif kampanya yok."
                : "Aktif kampanya yok; oyun bağlantısı bekleniyor.";

            return new AdvisorCampaignContext(
                HasActiveCampaign: false,
                SchemaVersion: null,
                SessionId: null,
                GameState: null,
                Source: null,
                PlayerName: null,
                ClanName: null,
                PlayerCulture: null,
                Gold: null,
                ParentTroopCount: null,
                CapturedAtUtc: null,
                ReceivedAtUtc: state.ReceivedAtUtc,
                SnapshotAgeSeconds: null,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: freshness,
                IsDemo: false,
                IsStale: false,
                IsPartial: false,
                StatusMessageTr: statusTr);
        }

        var ageSeconds = Math.Max(0.0, Math.Round((now - snapshot.CapturedAtUtc).TotalSeconds, 1));
        var playerCulture = string.IsNullOrWhiteSpace(snapshot.Culture)
            ? null
            : (_metadataProvider.ResolveCultureDisplayName(snapshot.Culture) ?? snapshot.Culture);

        string statusMessageTr;
        if (state.IsStale && analysis.IsPartial)
        {
            statusMessageTr = "Son bilinen kısmi kampanya verisi; veri güncel değil.";
        }
        else if (state.IsStale)
        {
            statusMessageTr = "Son bilinen kampanya verisi; veri güncel değil.";
        }
        else if (analysis.IsDemo)
        {
            statusMessageTr = "Demo kampanya verisi kullanılıyor (gerçek oyun kaydı değil).";
        }
        else if (analysis.IsPartial)
        {
            statusMessageTr = "Canlı ancak kısmi birlik verisi.";
        }
        else
        {
            statusMessageTr = "Canlı ve güncel kampanya verisi.";
        }

        return new AdvisorCampaignContext(
            HasActiveCampaign: true,
            SchemaVersion: snapshot.SchemaVersion,
            SessionId: snapshot.SessionId,
            GameState: snapshot.GameState,
            Source: snapshot.Source,
            PlayerName: snapshot.PlayerName,
            ClanName: snapshot.ClanName,
            PlayerCulture: playerCulture,
            Gold: snapshot.Gold,
            ParentTroopCount: snapshot.TroopCount,
            CapturedAtUtc: snapshot.CapturedAtUtc,
            ReceivedAtUtc: state.ReceivedAtUtc,
            SnapshotAgeSeconds: ageSeconds,
            ConnectionStatus: state.ConnectionStatus,
            DataFreshness: analysis.DataFreshness,
            IsDemo: analysis.IsDemo,
            IsStale: state.IsStale,
            IsPartial: analysis.IsPartial,
            StatusMessageTr: statusMessageTr);
    }

    private static AdvisorArmyAnalysisContext BuildArmyAnalysisContext(ArmyAnalysisResponse response)
    {
        var report = response.Report;
        var rc = response.RosterContext;

        if (report is null)
        {
            var captureDiags = rc.CaptureDiagnostics
                .Select(d => new AdvisorContextDiagnostic("Warning", d.Code, d.DescriptionTr))
                .ToArray();

            return new AdvisorArmyAnalysisContext(
                Availability: response.Availability,
                AvailabilityMessageTr: response.AvailabilityMessageTr,
                CaptureStatus: rc.CaptureStatus,
                CapturedTotalCount: rc.CapturedTotalCount,
                CapturedWoundedCount: rc.CapturedWoundedCount,
                AnalyzedMemberCount: rc.AnalyzedMemberCount,
                HasCaptureDiscrepancy: rc.HasCaptureDiscrepancy,
                CaptureDiscrepancyMessageTr: rc.CaptureDiscrepancyMessageTr,
                TotalReportedMembers: null,
                CombatTroopCount: null,
                HeroCount: null,
                ResolvedCount: null,
                UnresolvedCount: null,
                TemplateCount: null,
                NonCombatCount: null,
                ObsoleteCount: null,
                WeightedAverageCombatTier: null,
                MissingTierCombatTroopCount: null,
                TierCoveragePercentage: null,
                RoleDistribution: Array.Empty<AdvisorRoleMetric>(),
                TierDistribution: Array.Empty<AdvisorTierMetric>(),
                CultureDistribution: Array.Empty<AdvisorCultureMetric>(),
                EquipmentCapabilities: Array.Empty<AdvisorCapabilityMetric>(),
                CapabilityOverlapNoticeTr: null,
                Diagnostics: Array.AsReadOnly(captureDiags));
        }

        var roles = report.RoleDistribution.Entries
            .Select(r => new AdvisorRoleMetric(r.Role, r.RoleLabelTr, r.Count, r.Percentage))
            .ToArray();

        var tiers = report.TierDistribution.CountsByTier
            .Select(t => new AdvisorTierMetric(t.Tier, t.Count, t.PercentageOfCombatTroops))
            .ToArray();

        var cultures = report.CultureDistribution.Entries
            .Select(c => new AdvisorCultureMetric(
                c.CultureId,
                c.DisplayNameTr,
                c.IsUnknownOrMissing,
                c.TotalResolvedCount,
                c.CombatTroopCount,
                c.PercentageOfResolvedMembers,
                c.PercentageOfCombatTroops))
            .ToArray();

        var caps = report.EquipmentCapabilities.Items
            .Select(c => new AdvisorCapabilityMetric(c.Key, c.LabelTr, c.Count, c.Percentage))
            .ToArray();

        var diags = new List<AdvisorContextDiagnostic>(rc.CaptureDiagnostics.Count + report.Diagnostics.Count);
        foreach (var cd in rc.CaptureDiagnostics)
        {
            diags.Add(new AdvisorContextDiagnostic("Warning", cd.Code, cd.DescriptionTr));
        }
        foreach (var rd in report.Diagnostics)
        {
            diags.Add(new AdvisorContextDiagnostic(rd.Severity, rd.Code, rd.DescriptionTr));
        }

        return new AdvisorArmyAnalysisContext(
            Availability: response.Availability,
            AvailabilityMessageTr: response.AvailabilityMessageTr,
            CaptureStatus: rc.CaptureStatus,
            CapturedTotalCount: rc.CapturedTotalCount,
            CapturedWoundedCount: rc.CapturedWoundedCount,
            AnalyzedMemberCount: rc.AnalyzedMemberCount,
            HasCaptureDiscrepancy: rc.HasCaptureDiscrepancy,
            CaptureDiscrepancyMessageTr: rc.CaptureDiscrepancyMessageTr,
            TotalReportedMembers: report.Totals.TotalReportedMembers,
            CombatTroopCount: report.Totals.CombatTroopCount,
            HeroCount: report.Totals.HeroCount,
            ResolvedCount: report.Totals.ResolvedCount,
            UnresolvedCount: report.Totals.UnresolvedCount,
            TemplateCount: report.Totals.TemplateCount,
            NonCombatCount: report.Totals.NonCombatCount,
            ObsoleteCount: report.Totals.ObsoleteCount,
            WeightedAverageCombatTier: report.TierDistribution.WeightedAverageCombatTier,
            MissingTierCombatTroopCount: report.TierDistribution.MissingTierCombatTroopCount,
            TierCoveragePercentage: report.TierDistribution.TierCoveragePercentage,
            RoleDistribution: Array.AsReadOnly(roles),
            TierDistribution: Array.AsReadOnly(tiers),
            CultureDistribution: Array.AsReadOnly(cultures),
            EquipmentCapabilities: Array.AsReadOnly(caps),
            CapabilityOverlapNoticeTr: report.EquipmentCapabilities.OverlapNoticeTr,
            Diagnostics: Array.AsReadOnly(diags.ToArray()));
    }

    private AdvisorHeroContext BuildHeroContext(CampaignSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new AdvisorHeroContext(
                Availability: AdvisorSectionAvailability.NoActiveCampaign,
                TotalHeroCount: null,
                Entries: Array.Empty<AdvisorHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Aktif kampanya yok.");
        }

        if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV2 || snapshot.Roster is null)
        {
            return new AdvisorHeroContext(
                Availability: AdvisorSectionAvailability.NotIncludedInSchema,
                TotalHeroCount: null,
                Entries: Array.Empty<AdvisorHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Kahraman listesi bu snapshot sürümünde bulunmuyor.");
        }

        if (snapshot.Roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable)
        {
            return new AdvisorHeroContext(
                Availability: AdvisorSectionAvailability.RosterUnavailable,
                TotalHeroCount: null,
                Entries: Array.Empty<AdvisorHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Birlik verisi alınamıyor.");
        }

        var allHeroes = new List<AdvisorHeroEntry>();
        var totalHeroCount = 0;

        foreach (var entry in snapshot.Roster.Entries)
        {
            var isHero = entry.IsHero;
            if (!isHero)
            {
                // For V2/V3 snapshots lacking runtime IsHero flag, identify static Hero records safely.
                if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV4)
                {
                    var meta = _metadataProvider.ResolveTroop(entry.TroopStringId);
                    if (string.Equals(meta.TroopKind, "Hero", StringComparison.Ordinal))
                    {
                        totalHeroCount += entry.Count;
                        allHeroes.Add(new AdvisorHeroEntry(
                            StringId: entry.TroopStringId,
                            DisplayName: meta.DisplayName,
                            CultureId: null,
                            CultureDisplayNameTr: null,
                            IsCultureUnknownOrMissing: true,
                            IsRuntimeNameResolved: false,
                            Count: entry.Count,
                            WoundedCount: entry.WoundedCount));
                    }
                }
                continue;
            }

            totalHeroCount += entry.Count;
            var hasRuntimeName = !string.IsNullOrWhiteSpace(entry.RuntimeDisplayName);
            var displayName = hasRuntimeName
                ? entry.RuntimeDisplayName!
                : _metadataProvider.ResolveTroop(entry.TroopStringId).DisplayName;

            // Runtime Hero culture strictly overrides static culture with ZERO static fallback.
            string? cultureId = null;
            string? cultureDisplayTr = null;
            var isUnknownCulture = true;

            if (!string.IsNullOrWhiteSpace(entry.RuntimeCultureId))
            {
                cultureId = entry.RuntimeCultureId;
                cultureDisplayTr = _metadataProvider.ResolveCultureDisplayName(entry.RuntimeCultureId) ?? entry.RuntimeCultureId;
                isUnknownCulture = false;
            }

            allHeroes.Add(new AdvisorHeroEntry(
                StringId: entry.TroopStringId,
                DisplayName: displayName,
                CultureId: cultureId,
                CultureDisplayNameTr: cultureDisplayTr,
                IsCultureUnknownOrMissing: isUnknownCulture,
                IsRuntimeNameResolved: hasRuntimeName,
                Count: entry.Count,
                WoundedCount: entry.WoundedCount));
        }

        var ordered = allHeroes
            .OrderByDescending(h => string.Equals(h.StringId, "main_hero", StringComparison.Ordinal))
            .ThenBy(h => h.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.StringId, StringComparer.Ordinal)
            .ToArray();

        var isTruncated = ordered.Length > MaxHeroEntries;
        var bounded = isTruncated ? ordered.Take(MaxHeroEntries).ToArray() : ordered;

        var statusTr = totalHeroCount == 0
            ? "Düzenli birlikte kahraman bulunmuyor."
            : $"Düzenli birlikte {totalHeroCount} kahraman bulunuyor.";

        return new AdvisorHeroContext(
            Availability: AdvisorSectionAvailability.Available,
            TotalHeroCount: totalHeroCount,
            Entries: Array.AsReadOnly(bounded),
            IsTruncated: isTruncated,
            StatusMessageTr: statusTr);
    }

    private AdvisorPrisonerContext BuildPrisonerContext(CampaignSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new AdvisorPrisonerContext(
                Availability: AdvisorSectionAvailability.NoActiveCampaign,
                CaptureStatus: null,
                CapturedTotalCount: null,
                DistinctPrisonerTypeCount: null,
                HeroPrisoners: Array.Empty<AdvisorPrisonerHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Aktif kampanya yok.");
        }

        if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV3 || snapshot.PrisonerRoster is null)
        {
            return new AdvisorPrisonerContext(
                Availability: AdvisorSectionAvailability.NotIncludedInSchema,
                CaptureStatus: null,
                CapturedTotalCount: null,
                DistinctPrisonerTypeCount: null,
                HeroPrisoners: Array.Empty<AdvisorPrisonerHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Esir verisi bu snapshot sürümünde bulunmuyor.");
        }

        var prisoners = snapshot.PrisonerRoster;
        var captureWire = PrisonerRosterCaptureStatuses.ToWireString(prisoners.CaptureStatus);

        if (prisoners.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable)
        {
            return new AdvisorPrisonerContext(
                Availability: AdvisorSectionAvailability.RosterUnavailable,
                CaptureStatus: captureWire,
                CapturedTotalCount: null,
                DistinctPrisonerTypeCount: null,
                HeroPrisoners: Array.Empty<AdvisorPrisonerHeroEntry>(),
                IsTruncated: false,
                StatusMessageTr: "Esir verisi şu anda alınamıyor.");
        }

        var heroPrisoners = new List<AdvisorPrisonerHeroEntry>();
        foreach (var entry in prisoners.Entries)
        {
            if (!entry.IsHero)
            {
                continue;
            }

            var displayName = !string.IsNullOrWhiteSpace(entry.RuntimeDisplayName)
                ? entry.RuntimeDisplayName!
                : _metadataProvider.ResolveTroop(entry.TroopStringId).DisplayName;

            string? cultureId = null;
            string? cultureDisplayTr = null;
            var isUnknownCulture = true;
            if (!string.IsNullOrWhiteSpace(entry.RuntimeCultureId))
            {
                cultureId = entry.RuntimeCultureId;
                cultureDisplayTr = _metadataProvider.ResolveCultureDisplayName(entry.RuntimeCultureId) ?? entry.RuntimeCultureId;
                isUnknownCulture = false;
            }

            heroPrisoners.Add(new AdvisorPrisonerHeroEntry(
                StringId: entry.TroopStringId,
                DisplayName: displayName,
                CultureId: cultureId,
                CultureDisplayNameTr: cultureDisplayTr,
                IsCultureUnknownOrMissing: isUnknownCulture,
                Count: entry.Count));
        }

        var orderedHeroPrisoners = heroPrisoners
            .OrderBy(h => h.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.StringId, StringComparer.Ordinal)
            .ToArray();

        var isTruncated = orderedHeroPrisoners.Length > MaxPrisonerHeroEntries;
        var bounded = isTruncated ? orderedHeroPrisoners.Take(MaxPrisonerHeroEntries).ToArray() : orderedHeroPrisoners;

        var statusTr = prisoners.CapturedTotalCount == 0
            ? "Esir bulunmuyor."
            : prisoners.CaptureStatus == PrisonerRosterCaptureStatus.Partial
                ? $"Kısmi esir verisi: {prisoners.CapturedTotalCount} esir yakalandı."
                : $"{prisoners.CapturedTotalCount} esir bulunuyor ({prisoners.Entries.Count} tür).";

        return new AdvisorPrisonerContext(
            Availability: AdvisorSectionAvailability.Available,
            CaptureStatus: captureWire,
            CapturedTotalCount: prisoners.CapturedTotalCount,
            DistinctPrisonerTypeCount: prisoners.Entries.Count,
            HeroPrisoners: Array.AsReadOnly(bounded),
            IsTruncated: isTruncated,
            StatusMessageTr: statusTr);
    }
}
