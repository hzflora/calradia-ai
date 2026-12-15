namespace CalradiaAI.Intelligence.Models;

/// <summary>
/// Minimal, live-source-independent representation of a troop stack in a party roster.
/// Future Contracts v2 / GameBridge-5 adapters map live roster items into this boundary
/// without modifying analyzer internals.
/// </summary>
public sealed record PartyRosterEntry(
    string TroopStringId,
    int Count);

/// <summary>
/// Analysis input containing caller-owned roster entries, an optional configurable profile,
/// and the preferred display language for resolved troop and culture names.
/// </summary>
public sealed record ArmyAnalysisRequest(
    IReadOnlyList<PartyRosterEntry>? Entries,
    ArmyCompositionProfile? Profile = null,
    string LanguageCode = "tr");
