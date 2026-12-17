namespace CalradiaAI.Intelligence.Models;

/// <summary>
/// Minimal, live-source-independent representation of a troop stack in a party roster.
/// Callers with live runtime Hero identity may populate <see cref="IsRuntimeHero"/>,
/// <see cref="RuntimeDisplayName"/>, and <see cref="RuntimeCultureId"/> while keeping
/// the two-argument positional constructor backward compatible.
/// </summary>
public sealed record PartyRosterEntry(
    string TroopStringId,
    int Count)
{
    public bool IsRuntimeHero { get; init; }
    public string? RuntimeDisplayName { get; init; }
    public string? RuntimeCultureId { get; init; }
}

/// <summary>
/// Analysis input containing caller-owned roster entries, an optional configurable profile,
/// and the preferred display language for resolved troop and culture names.
/// </summary>
public sealed record ArmyAnalysisRequest(
    IReadOnlyList<PartyRosterEntry>? Entries,
    ArmyCompositionProfile? Profile = null,
    string LanguageCode = "tr");
