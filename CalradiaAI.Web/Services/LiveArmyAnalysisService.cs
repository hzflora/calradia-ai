using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Intelligence.Analysis;
using CalradiaAI.Intelligence.Models;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface ILiveArmyAnalysisService
{
    ArmyAnalysisResponse GetLatestArmyAnalysis();
    ArmyAnalysisResponse GetArmyAnalysis(DashboardState state);
}

/// <summary>
/// Read-only presentation service connecting the single in-memory <see cref="SnapshotStore"/>
/// and the shared singleton <see cref="ITroopRepository"/> to <see cref="PartyCompositionAnalyzer"/>.
/// Computes deterministic army analysis on demand from the latest validated regular roster
/// without creating a second snapshot cache or loading GameData a second time.
/// </summary>
public sealed class LiveArmyAnalysisService : ILiveArmyAnalysisService
{
    public const int ResponseContractVersion = 1;
    public const string CapabilityOverlapNoticeTr =
        "Bu kategoriler birbirini dışlamaz. Bir asker birden fazla ekipman yeteneğine dahil olabilir.";

    private const string UnknownCultureLabelTr = "Bilinmiyor / Eksik";
    private const string NoActiveProfileDescriptionTr = "Özel kompozisyon profili etkin değil.";

    private readonly SnapshotStore _snapshotStore;
    private readonly IGameDataRepositoryProvider _repositoryProvider;
    private readonly IGameDataMetadataProvider _metadataProvider;
    private readonly IArmyCompositionAnalyzer? _analyzer;

    internal ITroopRepository? SharedRepository => _repositoryProvider.Repository;

    public LiveArmyAnalysisService(
        SnapshotStore snapshotStore,
        IGameDataRepositoryProvider repositoryProvider,
        IGameDataMetadataProvider metadataProvider)
    {
        _snapshotStore = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
        _repositoryProvider = repositoryProvider ?? throw new ArgumentNullException(nameof(repositoryProvider));
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _analyzer = _repositoryProvider.Repository is not null
            ? new PartyCompositionAnalyzer(_repositoryProvider.Repository)
            : null;
    }

    public ArmyAnalysisResponse GetLatestArmyAnalysis() =>
        GetArmyAnalysis(_snapshotStore.GetCurrentState());

    public ArmyAnalysisResponse GetArmyAnalysis(DashboardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        var gameDataContext = BuildGameDataContext();

        if (snapshot is null)
        {
            var emptyFreshness = string.Equals(state.ConnectionStatus, ConnectionStatuses.Disconnected, StringComparison.Ordinal)
                ? RosterDataFreshness.Disconnected
                : RosterDataFreshness.Waiting;

            return new ArmyAnalysisResponse(
                ContractVersion: ResponseContractVersion,
                Availability: ArmyAnalysisAvailability.NoActiveCampaign,
                AvailabilityMessageTr: "Aktif kampanya yok.",
                HasActiveCampaign: false,
                SchemaVersion: null,
                SessionId: null,
                GameState: null,
                Source: null,
                CapturedAtUtc: null,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: emptyFreshness,
                IsStale: false,
                IsDemo: false,
                IsPartial: false,
                RosterContext: EmptyRosterContext(parentTroopCount: null),
                GameDataContext: gameDataContext,
                Report: null);
        }

        var isDemo = string.Equals(snapshot.Source, SnapshotConstants.SourceDemo, StringComparison.Ordinal);
        var freshness = ResolveFreshness(state, isDemo);

        if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV2 || snapshot.Roster is null)
        {
            return new ArmyAnalysisResponse(
                ContractVersion: ResponseContractVersion,
                Availability: ArmyAnalysisAvailability.NotIncludedInSchema,
                AvailabilityMessageTr: "Veri bu snapshot sürümünde bulunmuyor.",
                HasActiveCampaign: true,
                SchemaVersion: snapshot.SchemaVersion,
                SessionId: snapshot.SessionId,
                GameState: snapshot.GameState,
                Source: snapshot.Source,
                CapturedAtUtc: snapshot.CapturedAtUtc,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: freshness,
                IsStale: state.IsStale,
                IsDemo: isDemo,
                IsPartial: false,
                RosterContext: EmptyRosterContext(snapshot.TroopCount),
                GameDataContext: gameDataContext,
                Report: null);
        }

        var roster = snapshot.Roster;
        var captureStatusWire = PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus);
        var captureDiagnostics = MapCaptureDiagnostics(roster.DiagnosticCodes);

        if (roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable)
        {
            var unavailableContext = new ArmyAnalysisRosterContext(
                CaptureStatus: captureStatusWire,
                CapturedTotalCount: null,
                CapturedWoundedCount: null,
                ParentTroopCount: snapshot.TroopCount,
                DistinctEntryCount: 0,
                AnalyzedMemberCount: null,
                HasCaptureDiscrepancy: false,
                CaptureDiscrepancyMessageTr: null,
                CaptureDiagnostics: captureDiagnostics);

            return new ArmyAnalysisResponse(
                ContractVersion: ResponseContractVersion,
                Availability: ArmyAnalysisAvailability.RosterUnavailable,
                AvailabilityMessageTr: "Birlik verisi alınamıyor.",
                HasActiveCampaign: true,
                SchemaVersion: snapshot.SchemaVersion,
                SessionId: snapshot.SessionId,
                GameState: snapshot.GameState,
                Source: snapshot.Source,
                CapturedAtUtc: snapshot.CapturedAtUtc,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: freshness,
                IsStale: state.IsStale,
                IsDemo: isDemo,
                IsPartial: false,
                RosterContext: unavailableContext,
                GameDataContext: gameDataContext,
                Report: null);
        }

        var isPartial = roster.CaptureStatus == PartyRosterCaptureStatus.Partial;
        var adaptation = LiveSnapshotRosterAdapter.AdaptRegularRoster(roster);
        var rosterContext = new ArmyAnalysisRosterContext(
            CaptureStatus: captureStatusWire,
            CapturedTotalCount: roster.CapturedTotalCount,
            CapturedWoundedCount: roster.CapturedWoundedCount,
            ParentTroopCount: snapshot.TroopCount,
            DistinctEntryCount: adaptation.DistinctEntryCount,
            AnalyzedMemberCount: adaptation.AnalyzedMemberCount,
            HasCaptureDiscrepancy: adaptation.HasCaptureDiscrepancy,
            CaptureDiscrepancyMessageTr: adaptation.CaptureDiscrepancyMessageTr,
            CaptureDiagnostics: captureDiagnostics);

        if (_analyzer is null || !_repositoryProvider.IsAvailable)
        {
            return new ArmyAnalysisResponse(
                ContractVersion: ResponseContractVersion,
                Availability: ArmyAnalysisAvailability.GameDataUnavailable,
                AvailabilityMessageTr: "GameData kullanılamıyor.",
                HasActiveCampaign: true,
                SchemaVersion: snapshot.SchemaVersion,
                SessionId: snapshot.SessionId,
                GameState: snapshot.GameState,
                Source: snapshot.Source,
                CapturedAtUtc: snapshot.CapturedAtUtc,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: freshness,
                IsStale: state.IsStale,
                IsDemo: isDemo,
                IsPartial: isPartial,
                RosterContext: rosterContext,
                GameDataContext: gameDataContext,
                Report: null);
        }

        // Always execute with profile: null (no default/ideal universal profile).
        var report = _analyzer.Analyze(adaptation.Entries, profile: null, languageCode: "tr");
        if (!report.IsInputValid)
        {
            return new ArmyAnalysisResponse(
                ContractVersion: ResponseContractVersion,
                Availability: ArmyAnalysisAvailability.InvalidInput,
                AvailabilityMessageTr: "Analiz hazırlanamadı.",
                HasActiveCampaign: true,
                SchemaVersion: snapshot.SchemaVersion,
                SessionId: snapshot.SessionId,
                GameState: snapshot.GameState,
                Source: snapshot.Source,
                CapturedAtUtc: snapshot.CapturedAtUtc,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: freshness,
                IsStale: state.IsStale,
                IsDemo: isDemo,
                IsPartial: isPartial,
                RosterContext: rosterContext,
                GameDataContext: gameDataContext,
                Report: null);
        }

        var presentation = ProjectReport(report, adaptation);
        var availabilityMessageTr = BuildAvailableMessage(isPartial, state.IsStale, report.Totals.TotalReportedRosterCount);

        return new ArmyAnalysisResponse(
            ContractVersion: ResponseContractVersion,
            Availability: ArmyAnalysisAvailability.Available,
            AvailabilityMessageTr: availabilityMessageTr,
            HasActiveCampaign: true,
            SchemaVersion: snapshot.SchemaVersion,
            SessionId: snapshot.SessionId,
            GameState: snapshot.GameState,
            Source: snapshot.Source,
            CapturedAtUtc: snapshot.CapturedAtUtc,
            ReceivedAtUtc: state.ReceivedAtUtc,
            ConnectionStatus: state.ConnectionStatus,
            DataFreshness: freshness,
            IsStale: state.IsStale,
            IsDemo: isDemo,
            IsPartial: isPartial,
            RosterContext: rosterContext,
            GameDataContext: gameDataContext,
            Report: presentation);
    }

    private ArmyAnalysisReportPresentation ProjectReport(
        ArmyCompositionReport report,
        LiveRosterAdaptationResult adaptation)
    {
        var totals = new ArmyTotalsPresentation(
            TotalReportedMembers: report.Totals.TotalReportedRosterCount,
            CombatTroopCount: report.Totals.CombatTroopCount,
            HeroCount: report.Totals.HeroCount,
            ResolvedCount: report.Totals.ResolvedTroopCount,
            UnresolvedCount: report.Totals.UnresolvedTroopCount,
            TemplateCount: report.Totals.TemplateCount,
            NonCombatCount: report.Totals.NonCombatCount,
            ObsoleteCount: report.Totals.ObsoleteCount);

        var roles = report.RoleDistribution.Entries
            .Select(r => new ArmyRoleDistributionItem(
                Role: r.Role.ToString(),
                RoleLabelTr: FormatTurkishRole(r.Role),
                Count: r.Count,
                Percentage: r.Percentage))
            .ToArray();

        var rolePresentation = new ArmyRoleDistributionPresentation(
            CombatDenominator: report.RoleDistribution.Denominator,
            DenominatorLabelTr: $"Savaşçı birlik paydası: {report.RoleDistribution.Denominator} (Kahramanlar hariç)",
            Entries: Array.AsReadOnly(roles));

        var tierBuckets = report.TierDistribution.CountsByTier
            .Select(b => new ArmyTierBucketItem(b.Tier, b.Count, b.PercentageOfCombatTroops))
            .ToArray();

        var tierPresentation = new ArmyTierDistributionPresentation(
            CombatTroopDenominator: report.TierDistribution.CombatTroopDenominator,
            KnownTierCombatTroopCount: report.TierDistribution.KnownTierCombatTroopCount,
            MissingTierCombatTroopCount: report.TierDistribution.MissingTierCombatTroopCount,
            WeightedAverageCombatTier: report.TierDistribution.WeightedAverageCombatTier,
            TierCoveragePercentage: report.TierDistribution.TierCoveragePercentage,
            CountsByTier: Array.AsReadOnly(tierBuckets));

        var cultures = report.CultureDistribution
            .Select(c =>
            {
                var displayTr = string.IsNullOrWhiteSpace(c.CultureId)
                    ? UnknownCultureLabelTr
                    : (_metadataProvider.ResolveCultureDisplayName(c.CultureId) ?? c.CultureId);
                return new ArmyCultureDistributionItem(
                    CultureId: c.CultureId,
                    DisplayNameTr: displayTr,
                    IsUnknownOrMissing: c.IsUnknownOrMissing,
                    TotalResolvedCount: c.TotalResolvedCount,
                    CombatTroopCount: c.CombatTroopCount,
                    PercentageOfResolvedMembers: c.PercentageOfResolvedTroops,
                    PercentageOfCombatTroops: c.PercentageOfCombatTroops);
            })
            .ToArray();

        var culturePresentation = new ArmyCultureDistributionPresentation(
            ResolvedDenominator: report.Totals.ResolvedTroopCount,
            CombatDenominator: report.Totals.CombatTroopCount,
            PrimaryDenominatorLabelTr: $"Tüm çözümlenen üyeler paydası: {report.Totals.ResolvedTroopCount} (Kahramanlar dahil)",
            Entries: Array.AsReadOnly(cultures));

        var cap = report.CapabilityDistribution;
        var capItems = new ArmyCapabilityItem[]
        {
            new("Mounted", "Atlı / Binekli", cap.MountedCount, cap.MountedPercentage),
            new("CamelMounted", "Develi", cap.CamelMountedCount, cap.CamelMountedPercentage),
            new("Bow", "Yaylı", cap.BowUsersCount, cap.BowUsersPercentage),
            new("Crossbow", "Arbaletli", cap.CrossbowUsersCount, cap.CrossbowUsersPercentage),
            new("Shield", "Kalkanlı", cap.ShieldUsersCount, cap.ShieldUsersPercentage),
            new("Polearm", "Gönderli Silah", cap.PolearmUsersCount, cap.PolearmUsersPercentage),
            new("TwoHandedWeapon", "Çift Elli Silah", cap.TwoHandedWeaponUsersCount, cap.TwoHandedWeaponUsersPercentage),
            new("ThrowingWeapon", "Fırlatma Silahı", cap.ThrowingWeaponUsersCount, cap.ThrowingWeaponUsersPercentage)
        };

        var capabilityPresentation = new ArmyCapabilityDistributionPresentation(
            CombatTroopDenominator: cap.CombatTroopDenominator,
            OverlapNoticeTr: CapabilityOverlapNoticeTr,
            Items: Array.AsReadOnly(capItems));

        var breakdown = report.TroopBreakdown
            .Select(b =>
            {
                var cultureDisplayTr = string.IsNullOrWhiteSpace(b.CultureId)
                    ? null
                    : (_metadataProvider.ResolveCultureDisplayName(b.CultureId) ?? b.CultureId);

                return new ArmyTroopBreakdownItem(
                    StringId: b.StringId,
                    DisplayName: string.IsNullOrWhiteSpace(b.LocalizedName) ? b.StringId : b.LocalizedName,
                    Count: b.Count,
                    IsResolved: b.IsResolved,
                    Kind: b.Kind?.ToString(),
                    KindLabelTr: b.Kind.HasValue ? FormatTurkishKind(b.Kind.Value) : null,
                    Role: b.Role?.ToString(),
                    RoleLabelTr: b.Role.HasValue ? FormatTurkishRole(b.Role.Value) : null,
                    CultureId: b.CultureId,
                    CultureDisplayNameTr: cultureDisplayTr,
                    Tier: b.Tier);
            })
            .ToArray();

        var diagnostics = new List<ArmyAnalysisDiagnosticItem>(report.DataQualityDiagnostics.Count + 1);
        foreach (var d in report.DataQualityDiagnostics)
        {
            diagnostics.Add(new ArmyAnalysisDiagnosticItem(
                Severity: d.Severity.ToString(),
                Code: d.Code,
                DescriptionTr: DescribeAnalysisDiagnostic(d),
                AffectedCount: d.AffectedCount,
                TroopStringId: d.TroopStringId));
        }

        if (adaptation.HasCaptureDiscrepancy && adaptation.CaptureDiscrepancyMessageTr is not null)
        {
            diagnostics.Add(new ArmyAnalysisDiagnosticItem(
                Severity: AnalysisDiagnosticSeverity.Warning.ToString(),
                Code: "CaptureCountDiscrepancy",
                DescriptionTr: adaptation.CaptureDiscrepancyMessageTr,
                AffectedCount: adaptation.AnalyzedMemberCount,
                TroopStringId: null));
        }

        var validationErrors = report.InputValidationErrors
            .Select(e => new ArmyAnalysisDiagnosticItem(
                Severity: AnalysisDiagnosticSeverity.Error.ToString(),
                Code: e.Code,
                DescriptionTr: DescribeInputValidationError(e),
                AffectedCount: 0,
                TroopStringId: e.TroopStringId))
            .ToArray();

        return new ArmyAnalysisReportPresentation(
            LanguageCode: report.LanguageCode,
            ProfileState: new ArmyAnalysisProfileState(
                IsActive: !string.IsNullOrWhiteSpace(report.ProfileName),
                ProfileName: report.ProfileName,
                DescriptionTr: string.IsNullOrWhiteSpace(report.ProfileName)
                    ? NoActiveProfileDescriptionTr
                    : $"Etkin kompozisyon profili: {report.ProfileName}"),
            Totals: totals,
            RoleDistribution: rolePresentation,
            TierDistribution: tierPresentation,
            CultureDistribution: culturePresentation,
            EquipmentCapabilities: capabilityPresentation,
            TroopBreakdown: Array.AsReadOnly(breakdown),
            Diagnostics: Array.AsReadOnly(diagnostics.ToArray()),
            InputValidationErrors: Array.AsReadOnly(validationErrors));
    }

    private ArmyAnalysisGameDataContext BuildGameDataContext()
    {
        if (_repositoryProvider.IsAvailable)
        {
            return new ArmyAnalysisGameDataContext(
                IsAvailable: true,
                StatusCode: null,
                StatusMessageTr: "Yerel GameData bilgi tabanı hazır.",
                GameDataVersion: _repositoryProvider.GameDataVersion,
                ContentHashSha256: _repositoryProvider.DatasetContentHashSha256);
        }

        var message = _repositoryProvider.StatusCode switch
        {
            "GameDataDatasetLoadFailed" => "Yerel GameData veri dosyası okunamadı.",
            _ => "Yerel GameData veri dosyası bulunamadı."
        };

        return new ArmyAnalysisGameDataContext(
            IsAvailable: false,
            StatusCode: _repositoryProvider.StatusCode ?? "GameDataDatasetNotFound",
            StatusMessageTr: message,
            GameDataVersion: null,
            ContentHashSha256: null);
    }

    private static string BuildAvailableMessage(bool isPartial, bool isStale, int totalReportedMembers)
    {
        if (totalReportedMembers == 0 && !isPartial)
        {
            return isStale
                ? "Veri güncel değil. Son bilinen ordu boş görünüyor."
                : "Gerçekten boş ordu.";
        }

        if (isPartial && isStale)
        {
            return "Kısmi birlik verisi ve veri güncel değil.";
        }

        if (isPartial)
        {
            return "Kısmi birlik verisi.";
        }

        if (isStale)
        {
            return "Veri güncel değil.";
        }

        return "Tam ve güncel veri.";
    }

    private static ArmyAnalysisRosterContext EmptyRosterContext(int? parentTroopCount) =>
        new(
            CaptureStatus: null,
            CapturedTotalCount: null,
            CapturedWoundedCount: null,
            ParentTroopCount: parentTroopCount,
            DistinctEntryCount: 0,
            AnalyzedMemberCount: null,
            HasCaptureDiscrepancy: false,
            CaptureDiscrepancyMessageTr: null,
            CaptureDiagnostics: Array.Empty<ArmyAnalysisDiagnosticCodeItem>());

    private static IReadOnlyList<ArmyAnalysisDiagnosticCodeItem> MapCaptureDiagnostics(IReadOnlyList<string>? codes)
    {
        if (codes is null || codes.Count == 0)
        {
            return Array.Empty<ArmyAnalysisDiagnosticCodeItem>();
        }

        var list = new ArmyAnalysisDiagnosticCodeItem[codes.Count];
        for (var i = 0; i < codes.Count; i++)
        {
            var code = codes[i];
            list[i] = new ArmyAnalysisDiagnosticCodeItem(code, DescribeCaptureDiagnosticCode(code));
        }
        return Array.AsReadOnly(list);
    }

    private static string DescribeCaptureDiagnosticCode(string code) => code switch
    {
        PartyRosterDiagnosticCodes.RosterEntryStringIdMissing => "Bazı birlik kayıtlarında geçerli StringId bulunamadığı için atlandı.",
        PartyRosterDiagnosticCodes.RosterEntryCountInvalid => "Bazı birlik kayıtlarında geçersiz sayısal değer saptandığı için atlandı.",
        PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow => "Birlik toplama sırasında sayısal taşma saptandı.",
        PartyRosterDiagnosticCodes.RosterEntrySkipped => "Bazı birlik türleri sınır veya biçim nedeniyle atlandı.",
        PartyRosterDiagnosticCodes.RosterCaptureIncomplete => "Yakalanan birlik listesi toplam üye sayısından düşük (kısmi yakalama).",
        PartyRosterDiagnosticCodes.RosterCaptureUnavailable => "Ana birlik listesi okunamadı.",
        PartyRosterDiagnosticCodes.RosterHeroIdentityConflict => "Aynı kimlikli kahraman kayıtlarında ad veya kültür çakışması saptandı.",
        _ => $"Yakalama tanı kodu bildirildi ({code})."
    };

    private static string DescribeAnalysisDiagnostic(DataQualityDiagnostic diag)
    {
        var idSuffix = string.IsNullOrWhiteSpace(diag.TroopStringId) ? string.Empty : $" ({diag.TroopStringId})";
        return diag.Code switch
        {
            "UnresolvedTroopId" => $"Bilinmeyen birlik kimliği{idSuffix} GameData içinde bulunamadı ({diag.AffectedCount} üye savaşçı toplamı dışında bırakıldı).",
            "UnknownCombatRole" => $"Savaşçı birliğin rolü belirsiz{idSuffix} ({diag.AffectedCount} asker).",
            "MissingCombatTroopTier" => $"Savaşçı birliğin seviye (tier) bilgisi eksik{idSuffix} ({diag.AffectedCount} asker ortalama seviye hesabına katılmadı).",
            "TemplateCharacterInRoster" => $"Şablon karakter{idSuffix} birlikte yer alıyor ({diag.AffectedCount} üye savaşçı toplamı dışında bırakıldı).",
            "NonCombatCharacterInRoster" => $"Savaş dışı karakter{idSuffix} birlikte yer alıyor ({diag.AffectedCount} üye savaşçı toplamı dışında bırakıldı).",
            "ObsoleteCharacterInRoster" => $"Eski (obsolete) karakter{idSuffix} birlikte yer alıyor ({diag.AffectedCount} üye savaşçı toplamı dışında bırakıldı).",
            "MissingRuntimeHeroCulture" => $"Kahraman için çalışma zamanı kültür bilgisi alınamadı{idSuffix}; statik kültür yerine 'Bilinmiyor / Eksik' grubuna ayrıldı.",
            "RuntimeHeroNameConflict" => $"Aynı kimlikli kahraman kayıtlarında çakışan çalışma zamanı adları bulundu{idSuffix}; rastgele seçim yapılmadı.",
            "RuntimeHeroCultureConflict" => $"Aynı kimlikli kahraman kayıtlarında çakışan kültür kimlikleri bulundu{idSuffix}; kültür 'Bilinmiyor / Eksik' olarak işaretlendi.",
            "MixedRuntimeHeroAndNonHeroStringId" => $"Aynı kimlik{idSuffix} hem kahraman hem normal birlik olarak geldi; kayıtlar birbirine karıştırılmadan ayrı işlendi.",
            _ => $"Veri kalitesi tanısı ({diag.Code}){idSuffix}."
        };
    }

    private static string DescribeInputValidationError(InputValidationError err) => err.Code switch
    {
        "NullRosterEntries" => "Birlik kayıt listesi boş referans içeriyor.",
        "NullRosterEntry" => "Birlik listesinde geçersiz boş kayıt bulundu.",
        "EmptyTroopStringId" => "Birlik kaydında boş StringId bulundu.",
        "NegativeTroopCount" => "Birlik kaydında negatif asker sayısı bulundu.",
        "TroopCountOverflow" => "Yinelenen birlik kayıtları toplanırken sayısal taşma oluştu.",
        "RosterTotalOverflow" => "Toplam birlik sayısı hesaplanırken sayısal taşma oluştu.",
        _ => $"Analiz giriş doğrulama hatası ({err.Code})."
    };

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

    private static string ResolveFreshness(DashboardState state, bool isDemo)
    {
        if (state.IsStale || string.Equals(state.ConnectionStatus, ConnectionStatuses.Stale, StringComparison.Ordinal))
        {
            return RosterDataFreshness.Stale;
        }

        if (string.Equals(state.ConnectionStatus, ConnectionStatuses.Disconnected, StringComparison.Ordinal))
        {
            return RosterDataFreshness.Disconnected;
        }

        if (!state.HasSnapshot || string.Equals(state.ConnectionStatus, ConnectionStatuses.Waiting, StringComparison.Ordinal))
        {
            return RosterDataFreshness.Waiting;
        }

        return isDemo ? RosterDataFreshness.Demo : RosterDataFreshness.Live;
    }
}
