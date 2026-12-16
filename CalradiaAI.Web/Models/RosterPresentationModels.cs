namespace CalradiaAI.Web.Models;

public static class RosterDataAvailability
{
    public const string Included = "included";
    public const string NotIncludedInSchema = "notIncludedInSchema";
    public const string NoActiveCampaign = "noActiveCampaign";
}

public static class RosterDataFreshness
{
    public const string Live = "live";
    public const string Demo = "demo";
    public const string Stale = "stale";
    public const string Waiting = "waiting";
    public const string Disconnected = "disconnected";
}

public sealed record PartyRosterPresentationResponse(
    bool HasActiveCampaign,
    int? SchemaVersion,
    string? GameState,
    string? Source,
    DateTimeOffset? CapturedAtUtc,
    DateTimeOffset? ReceivedAtUtc,
    string ConnectionStatus,
    string DataFreshness,
    bool IsStale,
    bool IsDemo,
    bool MetadataAvailable,
    string? MetadataStatusCode,
    string? GameDataVersion,
    int? ParentTroopCount,
    RegularRosterPresentation RegularRoster,
    PrisonerRosterPresentation PrisonerRoster);

public sealed record RegularRosterPresentation(
    string DataAvailability,
    string? CaptureStatus,
    int? CapturedTotalCount,
    int? CapturedWoundedCount,
    int? CapturedNonWoundedCount,
    int DistinctTroopTypeCount,
    int WoundedTroopTypeCount,
    IReadOnlyList<string> DiagnosticCodes,
    IReadOnlyList<RegularRosterEntryPresentation> Entries);

public sealed record RegularRosterEntryPresentation(
    string TroopStringId,
    string DisplayName,
    bool IsHero,
    bool IsRuntimeNameResolved,
    bool IsMetadataResolved,
    bool HasTurkishLocalization,
    string? TroopKind,
    string? TroopRole,
    string? CultureId,
    string? CultureDisplayName,
    int? Tier,
    int Count,
    int WoundedCount,
    int NonWoundedCount);

public sealed record PrisonerRosterPresentation(
    string DataAvailability,
    string? CaptureStatus,
    int? CapturedTotalCount,
    int DistinctPrisonerTypeCount,
    IReadOnlyList<string> DiagnosticCodes,
    IReadOnlyList<PrisonerRosterEntryPresentation> Entries);

public sealed record PrisonerRosterEntryPresentation(
    string TroopStringId,
    string DisplayName,
    bool IsHero,
    bool IsRuntimeNameResolved,
    bool IsMetadataResolved,
    bool HasTurkishLocalization,
    string? TroopKind,
    string? TroopRole,
    string? CultureId,
    string? CultureDisplayName,
    int? Tier,
    int Count);
