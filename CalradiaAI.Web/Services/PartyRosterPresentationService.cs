using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IPartyRosterPresentationService
{
    PartyRosterPresentationResponse GetLatestRosterDetails();
}

/// <summary>
/// Read-only presentation service that projects the latest validated snapshot from <see cref="SnapshotStore"/>
/// into compact, localized regular-member and prisoner-roster DTOs using <see cref="IGameDataMetadataProvider"/>.
/// Strictly keeps regular party members and prisoners independent and never fabricates zero totals when absent.
/// </summary>
public sealed class PartyRosterPresentationService : IPartyRosterPresentationService
{
    private readonly SnapshotStore _snapshotStore;
    private readonly IGameDataMetadataProvider _metadataProvider;

    public PartyRosterPresentationService(
        SnapshotStore snapshotStore,
        IGameDataMetadataProvider metadataProvider)
    {
        _snapshotStore = snapshotStore;
        _metadataProvider = metadataProvider;
    }

    public PartyRosterPresentationResponse GetLatestRosterDetails()
    {
        var state = _snapshotStore.GetCurrentState();
        var snapshot = state.HasSnapshot ? state.Snapshot : null;

        if (snapshot is null)
        {
            var emptyFreshness = string.Equals(state.ConnectionStatus, ConnectionStatuses.Disconnected, StringComparison.Ordinal)
                ? RosterDataFreshness.Disconnected
                : RosterDataFreshness.Waiting;

            return new PartyRosterPresentationResponse(
                HasActiveCampaign: false,
                SchemaVersion: null,
                GameState: null,
                Source: null,
                CapturedAtUtc: null,
                ReceivedAtUtc: state.ReceivedAtUtc,
                ConnectionStatus: state.ConnectionStatus,
                DataFreshness: emptyFreshness,
                IsStale: false,
                IsDemo: false,
                MetadataAvailable: _metadataProvider.IsAvailable,
                MetadataStatusCode: _metadataProvider.StatusCode,
                GameDataVersion: _metadataProvider.GameDataVersion,
                ParentTroopCount: null,
                RegularRoster: CreateEmptyRegular(RosterDataAvailability.NoActiveCampaign),
                PrisonerRoster: CreateEmptyPrisoner(RosterDataAvailability.NoActiveCampaign));
        }

        var isDemo = string.Equals(snapshot.Source, SnapshotConstants.SourceDemo, StringComparison.Ordinal);
        var freshness = ResolveFreshness(state, isDemo);

        var regularRoster = BuildRegularRoster(snapshot);
        var prisonerRoster = BuildPrisonerRoster(snapshot);

        return new PartyRosterPresentationResponse(
            HasActiveCampaign: true,
            SchemaVersion: snapshot.SchemaVersion,
            GameState: snapshot.GameState,
            Source: snapshot.Source,
            CapturedAtUtc: snapshot.CapturedAtUtc,
            ReceivedAtUtc: state.ReceivedAtUtc,
            ConnectionStatus: state.ConnectionStatus,
            DataFreshness: freshness,
            IsStale: state.IsStale,
            IsDemo: isDemo,
            MetadataAvailable: _metadataProvider.IsAvailable,
            MetadataStatusCode: _metadataProvider.StatusCode,
            GameDataVersion: _metadataProvider.GameDataVersion,
            ParentTroopCount: snapshot.TroopCount,
            RegularRoster: regularRoster,
            PrisonerRoster: prisonerRoster);
    }

    private RegularRosterPresentation BuildRegularRoster(CampaignSnapshot snapshot)
    {
        if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV2 || snapshot.Roster is null)
        {
            return CreateEmptyRegular(RosterDataAvailability.NotIncludedInSchema);
        }

        var roster = snapshot.Roster;
        var entries = new List<RegularRosterEntryPresentation>(roster.Entries.Count);
        var woundedTypeCount = 0;

        for (var i = 0; i < roster.Entries.Count; i++)
        {
            var entry = roster.Entries[i];
            var meta = _metadataProvider.ResolveTroop(entry.TroopStringId);
            var resolved = ResolveHeroAwarePresentation(
                entry.TroopStringId,
                entry.IsHero,
                entry.RuntimeDisplayName,
                entry.RuntimeCultureId,
                meta);
            var nonWounded = entry.GetHealthyCount();
            if (entry.WoundedCount > 0)
            {
                woundedTypeCount++;
            }

            entries.Add(new RegularRosterEntryPresentation(
                TroopStringId: entry.TroopStringId,
                DisplayName: resolved.DisplayName,
                IsHero: resolved.IsHero,
                IsRuntimeNameResolved: resolved.IsRuntimeNameResolved,
                IsMetadataResolved: meta.IsMetadataResolved,
                HasTurkishLocalization: meta.HasTurkishLocalization,
                TroopKind: resolved.TroopKind,
                TroopRole: resolved.TroopRole,
                CultureId: resolved.CultureId,
                CultureDisplayName: resolved.CultureDisplayName,
                Tier: meta.Tier,
                Count: entry.Count,
                WoundedCount: entry.WoundedCount,
                NonWoundedCount: nonWounded));
        }

        var isUnavailable = roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable;
        int? capturedTotal = isUnavailable ? null : roster.CapturedTotalCount;
        int? capturedWounded = isUnavailable ? null : roster.CapturedWoundedCount;
        int? capturedNonWounded = isUnavailable ? null : (roster.CapturedTotalCount - roster.CapturedWoundedCount);

        return new RegularRosterPresentation(
            DataAvailability: RosterDataAvailability.Included,
            CaptureStatus: PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus),
            CapturedTotalCount: capturedTotal,
            CapturedWoundedCount: capturedWounded,
            CapturedNonWoundedCount: capturedNonWounded,
            DistinctTroopTypeCount: entries.Count,
            WoundedTroopTypeCount: woundedTypeCount,
            DiagnosticCodes: roster.DiagnosticCodes,
            Entries: Array.AsReadOnly(entries.ToArray()));
    }

    private PrisonerRosterPresentation BuildPrisonerRoster(CampaignSnapshot snapshot)
    {
        if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV3 || snapshot.PrisonerRoster is null)
        {
            return CreateEmptyPrisoner(RosterDataAvailability.NotIncludedInSchema);
        }

        var prisoners = snapshot.PrisonerRoster;
        var entries = new List<PrisonerRosterEntryPresentation>(prisoners.Entries.Count);

        for (var i = 0; i < prisoners.Entries.Count; i++)
        {
            var entry = prisoners.Entries[i];
            var meta = _metadataProvider.ResolveTroop(entry.TroopStringId);
            var resolved = ResolveHeroAwarePresentation(
                entry.TroopStringId,
                entry.IsHero,
                entry.RuntimeDisplayName,
                entry.RuntimeCultureId,
                meta);

            entries.Add(new PrisonerRosterEntryPresentation(
                TroopStringId: entry.TroopStringId,
                DisplayName: resolved.DisplayName,
                IsHero: resolved.IsHero,
                IsRuntimeNameResolved: resolved.IsRuntimeNameResolved,
                IsMetadataResolved: meta.IsMetadataResolved,
                HasTurkishLocalization: meta.HasTurkishLocalization,
                TroopKind: resolved.TroopKind,
                TroopRole: resolved.TroopRole,
                CultureId: resolved.CultureId,
                CultureDisplayName: resolved.CultureDisplayName,
                Tier: meta.Tier,
                Count: entry.Count));
        }

        var isUnavailable = prisoners.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable;
        int? capturedTotal = isUnavailable ? null : prisoners.CapturedTotalCount;

        return new PrisonerRosterPresentation(
            DataAvailability: RosterDataAvailability.Included,
            CaptureStatus: PrisonerRosterCaptureStatuses.ToWireString(prisoners.CaptureStatus),
            CapturedTotalCount: capturedTotal,
            DistinctPrisonerTypeCount: entries.Count,
            DiagnosticCodes: prisoners.DiagnosticCodes,
            Entries: Array.AsReadOnly(entries.ToArray()));
    }

    private (string DisplayName, bool IsHero, bool IsRuntimeNameResolved, string? TroopKind, string? TroopRole, string? CultureId, string? CultureDisplayName) ResolveHeroAwarePresentation(
        string troopStringId,
        bool runtimeIsHero,
        string? runtimeDisplayName,
        string? runtimeCultureId,
        ResolvedTroopMetadata meta)
    {
        if (runtimeIsHero)
        {
            var hasRuntimeName = !string.IsNullOrWhiteSpace(runtimeDisplayName);
            var resolvedName = hasRuntimeName
                ? runtimeDisplayName!
                : (meta.IsMetadataResolved ? meta.DisplayName : troopStringId);

            // Runtime Hero culture strictly takes precedence with NO static GameData fallback:
            // - Present and localizable -> Turkish localized culture name (e.g., "vlandia" -> "Vlandiya").
            // - Present and unlocalizable -> runtimeCultureId preserved verbatim (never fabricated).
            // - Missing/null -> null (UI renders placeholder "—"), never falling back to static GameData culture.
            string? resolvedCultureId = null;
            string? resolvedCultureDisplayName = null;
            if (!string.IsNullOrWhiteSpace(runtimeCultureId))
            {
                resolvedCultureId = runtimeCultureId;
                resolvedCultureDisplayName = _metadataProvider.ResolveCultureDisplayName(runtimeCultureId);
            }

            return (
                DisplayName: resolvedName,
                IsHero: true,
                IsRuntimeNameResolved: hasRuntimeName,
                TroopKind: nameof(TroopKind.Hero),
                TroopRole: nameof(TroopRole.Special),
                CultureId: resolvedCultureId,
                CultureDisplayName: resolvedCultureDisplayName);
        }

        var isStaticHero = string.Equals(meta.TroopKind, nameof(TroopKind.Hero), StringComparison.Ordinal);
        return (
            DisplayName: meta.DisplayName,
            IsHero: isStaticHero,
            IsRuntimeNameResolved: false,
            TroopKind: meta.TroopKind,
            TroopRole: meta.TroopRole,
            CultureId: meta.CultureId,
            CultureDisplayName: meta.CultureDisplayName);
    }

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

    private static RegularRosterPresentation CreateEmptyRegular(string availability) =>
        new(
            DataAvailability: availability,
            CaptureStatus: null,
            CapturedTotalCount: null,
            CapturedWoundedCount: null,
            CapturedNonWoundedCount: null,
            DistinctTroopTypeCount: 0,
            WoundedTroopTypeCount: 0,
            DiagnosticCodes: Array.Empty<string>(),
            Entries: Array.Empty<RegularRosterEntryPresentation>());

    private static PrisonerRosterPresentation CreateEmptyPrisoner(string availability) =>
        new(
            DataAvailability: availability,
            CaptureStatus: null,
            CapturedTotalCount: null,
            DistinctPrisonerTypeCount: 0,
            DiagnosticCodes: Array.Empty<string>(),
            Entries: Array.Empty<PrisonerRosterEntryPresentation>());
}
