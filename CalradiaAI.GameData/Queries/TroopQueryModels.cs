using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Bitmask of static combat equipment capabilities extracted from battle rosters.
/// </summary>
[Flags]
public enum TroopCapabilityFilter
{
    None = 0,
    Mount = 1 << 0,
    Bow = 1 << 1,
    Crossbow = 1 << 2,
    Shield = 1 << 3,
    Polearm = 1 << 4,
    TwoHandedWeapon = 1 << 5,
    ThrowingWeapon = 1 << 6
}

/// <summary>
/// Explicit result for display-name lookups so callers can distinguish
/// a unique match from ambiguous multi-troop matches.
/// </summary>
public sealed record TroopNameLookupResult(
    string Query,
    string? LanguageCode,
    IReadOnlyList<TroopDefinition> Matches)
{
    public bool IsNotFound => Matches.Count == 0;
    public bool IsUniqueMatch => Matches.Count == 1;
    public bool IsAmbiguous => Matches.Count > 1;
}

/// <summary>
/// Composable filter criteria evaluated against pre-built repository indexes.
/// </summary>
public sealed record TroopFilterCriteria(
    TroopKind? Kind = null,
    TroopRole? Role = null,
    string? CultureId = null,
    int? Tier = null,
    TroopCapabilityFilter RequiredCapabilities = TroopCapabilityFilter.None,
    bool IncludeObsolete = false);
