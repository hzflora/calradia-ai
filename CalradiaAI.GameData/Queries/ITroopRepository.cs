using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Read-only indexed in-memory repository over a loaded <see cref="GameDataDataset"/>.
/// All returned collections are immutable and deterministically ordered.
/// </summary>
public interface ITroopRepository
{
    /// <summary>
    /// Manifest metadata of the underlying game dataset.
    /// </summary>
    GameDataManifest Manifest { get; }

    /// <summary>
    /// Total number of indexed character definitions in the dataset.
    /// </summary>
    int Count { get; }

    /// <summary>
    /// Returns all indexed character definitions in deterministic order.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetAll();

    /// <summary>
    /// Looks up a troop by its canonical case-sensitive <c>StringId</c>.
    /// Returns <see langword="null"/> when <paramref name="stringId"/> is null, empty, or unknown.
    /// </summary>
    TroopDefinition? GetById(string? stringId);

    /// <summary>
    /// Attempts to look up a troop by its canonical case-sensitive <c>StringId</c>.
    /// </summary>
    bool TryGetById(string? stringId, out TroopDefinition? troop);

    /// <summary>
    /// Returns <see langword="true"/> when the canonical case-sensitive <c>StringId</c> exists.
    /// </summary>
    bool ContainsId(string? stringId);

    /// <summary>
    /// Looks up a culture definition by its canonical case-sensitive <c>StringId</c>.
    /// </summary>
    CultureDefinition? GetCultureById(string? cultureId);

    /// <summary>
    /// Returns all culture definitions in deterministic order.
    /// </summary>
    IReadOnlyList<CultureDefinition> GetAllCultures();

    /// <summary>
    /// Resolves the localized display name for <paramref name="stringId"/> using
    /// <paramref name="languageCode"/> with fallback to English and XML fallback name.
    /// Returns <see langword="null"/> when <paramref name="stringId"/> does not exist.
    /// </summary>
    string? TryGetLocalizedName(string? stringId, string languageCode = "tr");

    /// <summary>
    /// Resolves the localized display name for <paramref name="stringId"/>, falling back
    /// to <paramref name="stringId"/> itself when not found.
    /// </summary>
    string GetLocalizedName(string stringId, string languageCode = "tr");

    /// <summary>
    /// Performs an exact case-insensitive lookup by localized or fallback display name.
    /// Never discards duplicate matches; callers inspect <see cref="TroopNameLookupResult.IsAmbiguous"/>.
    /// </summary>
    TroopNameLookupResult FindByName(string? displayName, string? languageCode = null);

    /// <summary>
    /// Performs a deterministic case-insensitive substring search across localized or fallback names.
    /// </summary>
    IReadOnlyList<TroopDefinition> SearchByNameContains(string? query, string? languageCode = null);

    /// <summary>
    /// Returns all characters matching the specified <see cref="TroopKind"/> via pre-built index.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetByKind(TroopKind kind);

    /// <summary>
    /// Returns all characters matching the specified <see cref="TroopRole"/> via pre-built index.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetByRole(TroopRole role);

    /// <summary>
    /// Returns all characters belonging to the canonical <paramref name="cultureId"/> via pre-built index.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetByCulture(string? cultureId);

    /// <summary>
    /// Returns all characters with the specified derived base <paramref name="tier"/> via pre-built index.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetByTier(int tier);

    /// <summary>
    /// Returns all characters whose battle equipment has all specified capability flags.
    /// </summary>
    IReadOnlyList<TroopDefinition> GetByCapability(TroopCapabilityFilter capability);

    /// <summary>
    /// Executes a composite filter query using the most selective available pre-built index.
    /// </summary>
    IReadOnlyList<TroopDefinition> Query(TroopFilterCriteria criteria);
}
