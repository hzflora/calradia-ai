using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;
using CalradiaAI.Web.Models;
using Microsoft.Extensions.Logging;

namespace CalradiaAI.Web.Services;

public sealed record ResolvedTroopMetadata(
    string DisplayName,
    bool IsMetadataResolved,
    bool HasTurkishLocalization,
    string? TroopKind,
    string? TroopRole,
    string? CultureId,
    string? CultureDisplayName,
    int? Tier);

public interface IGameDataMetadataProvider
{
    bool IsAvailable { get; }
    string? StatusCode { get; }
    string? GameDataVersion { get; }
    ResolvedTroopMetadata ResolveTroop(string troopStringId);
    string? ResolveCultureDisplayName(string? cultureId);
}

/// <summary>
/// Singleton in-memory troop metadata resolver backed by a single load of the generated
/// <c>gamedata.json</c> dataset and <see cref="ITroopRepository"/>.
/// Never invokes extraction, never exposes the raw JSON file, and degrades gracefully
/// if the dataset is missing or unreadable.
/// </summary>
public sealed class GameDataMetadataProvider : IGameDataMetadataProvider
{
    private static readonly Dictionary<string, string> TurkishCultureNames = new(StringComparer.Ordinal)
    {
        ["aserai"] = "Aseray",
        ["battania"] = "Batanya",
        ["darshi"] = "Darşi",
        ["desert_bandits"] = "Çöl Haydutları",
        ["empire"] = "İmparatorluk",
        ["forest_bandits"] = "Orman Haydutları",
        ["khuzait"] = "Kuzait",
        ["looters"] = "Çapulcular",
        ["mountain_bandits"] = "Dağ Haydutları",
        ["neutral_culture"] = "Kalradyalı",
        ["nord"] = "Nord",
        ["sea_raiders"] = "Deniz Yağmacıları",
        ["steppe_bandits"] = "Bozkır Haydutları",
        ["sturgia"] = "Sturgiya",
        ["vakken"] = "Vakken",
        ["vlandia"] = "Vlandiya"
    };

    private readonly ITroopRepository? _repository;
    private readonly HashSet<string> _turkishLocalizedIds;

    public bool IsAvailable => _repository is not null;
    public string? StatusCode { get; }
    public string? GameDataVersion => _repository?.Manifest.GameVersion;

    public GameDataMetadataProvider(
        DashboardOptions options,
        ILogger<GameDataMetadataProvider> logger)
    {
        _turkishLocalizedIds = new HashSet<string>(StringComparer.Ordinal);

        var datasetPath = ResolveDatasetPath(options);
        if (string.IsNullOrWhiteSpace(datasetPath) || !File.Exists(datasetPath))
        {
            StatusCode = "GameDataDatasetNotFound";
            logger.LogWarning(
                "GameData dataset was not found at expected local path. Roster viewer will fall back to canonical StringIds without troop metadata.");
            return;
        }

        try
        {
            var dataset = GameDataStore.Load(datasetPath);
            _repository = new TroopRepository(dataset, defaultSortLanguage: "tr");
            IndexTurkishLocalizationPresence(dataset);
            StatusCode = null;

            logger.LogInformation(
                "Loaded GameData metadata repository once ({TroopCount} troops, {CultureCount} cultures, gameVersion={GameVersion}).",
                _repository.Count,
                _repository.GetAllCultures().Count,
                _repository.Manifest.GameVersion);
        }
        catch (Exception ex)
        {
            _repository = null;
            StatusCode = "GameDataDatasetLoadFailed";
            logger.LogWarning(
                ex,
                "Failed to load local GameData dataset. Roster viewer will run in fallback mode with unresolved metadata.");
        }
    }

    internal GameDataMetadataProvider(
        ITroopRepository? repository,
        IEnumerable<string>? turkishLocalizedTroopIds = null,
        string? statusCode = null)
    {
        _repository = repository;
        StatusCode = repository is null ? (statusCode ?? "GameDataDatasetNotFound") : null;
        _turkishLocalizedIds = turkishLocalizedTroopIds is not null
            ? new HashSet<string>(turkishLocalizedTroopIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
    }

    public static GameDataMetadataProvider FromDataset(GameDataDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var repo = new TroopRepository(dataset, defaultSortLanguage: "tr");
        var trIds = dataset.Localizations
            .Where(l => string.Equals(l.LanguageCode, "tr", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(l.DisplayName))
            .Select(l => l.StringId);
        return new GameDataMetadataProvider(repo, trIds);
    }

    public ResolvedTroopMetadata ResolveTroop(string troopStringId)
    {
        if (_repository is null || string.IsNullOrEmpty(troopStringId))
        {
            return CreateUnresolved(troopStringId ?? string.Empty);
        }

        if (!_repository.TryGetById(troopStringId, out var troop) || troop is null)
        {
            return CreateUnresolved(troopStringId);
        }

        var displayName = _repository.TryGetLocalizedName(troopStringId, "tr");
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = !string.IsNullOrWhiteSpace(troop.FallbackNameEn)
                ? troop.FallbackNameEn
                : troop.StringId;
        }

        var hasTr = _turkishLocalizedIds.Contains(troop.StringId);
        var cultureDisplayName = ResolveCultureDisplayName(troop.CultureId);

        return new ResolvedTroopMetadata(
            DisplayName: displayName,
            IsMetadataResolved: true,
            HasTurkishLocalization: hasTr,
            TroopKind: troop.TroopKind.ToString(),
            TroopRole: troop.TroopRole.ToString(),
            CultureId: troop.CultureId,
            CultureDisplayName: cultureDisplayName,
            Tier: troop.DerivedBaseTier);
    }

    private void IndexTurkishLocalizationPresence(GameDataDataset dataset)
    {
        foreach (var loc in dataset.Localizations)
        {
            if (!string.IsNullOrWhiteSpace(loc.StringId) &&
                string.Equals(loc.LanguageCode, "tr", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(loc.DisplayName))
            {
                _turkishLocalizedIds.Add(loc.StringId);
            }
        }
    }

    private static string? ResolveDatasetPath(DashboardOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.GameDataFilePath))
        {
            return options.GameDataFilePath;
        }

        var defaultDir = GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion);
        return GameDataStore.GetDatasetFilePath(defaultDir);
    }

    public string? ResolveCultureDisplayName(string? cultureId)
    {
        if (string.IsNullOrWhiteSpace(cultureId))
        {
            return null;
        }

        if (TurkishCultureNames.TryGetValue(cultureId, out var turkishName))
        {
            return turkishName;
        }

        var cultureDef = _repository?.GetCultureById(cultureId);
        if (cultureDef is not null && !string.IsNullOrWhiteSpace(cultureDef.FallbackNameEn))
        {
            return cultureDef.FallbackNameEn;
        }

        return cultureId;
    }

    private static ResolvedTroopMetadata CreateUnresolved(string troopStringId) =>
        new(
            DisplayName: troopStringId,
            IsMetadataResolved: false,
            HasTurkishLocalization: false,
            TroopKind: null,
            TroopRole: null,
            CultureId: null,
            CultureDisplayName: null,
            Tier: null);
}
