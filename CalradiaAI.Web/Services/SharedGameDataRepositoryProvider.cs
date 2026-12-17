using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;
using CalradiaAI.Web.Models;
using Microsoft.Extensions.Logging;

namespace CalradiaAI.Web.Services;

/// <summary>
/// Singleton owner of the locally loaded <see cref="ITroopRepository"/> instance shared by
/// both <see cref="GameDataMetadataProvider"/> and <see cref="LiveArmyAnalysisService"/>.
/// Guarantees <c>gamedata.json</c> is loaded at most once per Web application lifetime,
/// never invokes extraction, never exposes raw dataset files, and degrades gracefully
/// when the local dataset is missing or unreadable.
/// </summary>
public interface IGameDataRepositoryProvider
{
    bool IsAvailable { get; }
    string? StatusCode { get; }
    string? GameDataVersion { get; }
    string? DatasetContentHashSha256 { get; }
    ITroopRepository? Repository { get; }
    int LoadCount { get; }
    bool HasTurkishLocalization(string troopStringId);
}

public sealed class SharedGameDataRepositoryProvider : IGameDataRepositoryProvider
{
    private readonly ITroopRepository? _repository;
    private readonly HashSet<string> _turkishLocalizedIds;

    public bool IsAvailable => _repository is not null;
    public string? StatusCode { get; }
    public string? GameDataVersion => _repository?.Manifest.GameVersion;
    public string? DatasetContentHashSha256 => _repository?.Manifest.ContentHashSha256;
    public ITroopRepository? Repository => _repository;
    public int LoadCount { get; }

    public SharedGameDataRepositoryProvider(
        DashboardOptions options,
        ILogger<SharedGameDataRepositoryProvider> logger)
    {
        _turkishLocalizedIds = new HashSet<string>(StringComparer.Ordinal);

        var datasetPath = ResolveDatasetPath(options);
        if (string.IsNullOrWhiteSpace(datasetPath) || !File.Exists(datasetPath))
        {
            StatusCode = "GameDataDatasetNotFound";
            LoadCount = 0;
            logger.LogWarning(
                "GameData dataset was not found at expected local path. Roster viewer will fall back to canonical StringIds and live army analysis will report unavailable.");
            return;
        }

        try
        {
            var dataset = GameDataStore.Load(datasetPath);
            _repository = new TroopRepository(dataset, defaultSortLanguage: "tr");
            IndexTurkishLocalizationPresence(dataset);
            StatusCode = null;
            LoadCount = 1;

            logger.LogInformation(
                "Loaded shared GameData repository once ({TroopCount} troops, {CultureCount} cultures, gameVersion={GameVersion}).",
                _repository.Count,
                _repository.GetAllCultures().Count,
                _repository.Manifest.GameVersion);
        }
        catch (Exception ex)
        {
            _repository = null;
            StatusCode = "GameDataDatasetLoadFailed";
            LoadCount = 0;
            logger.LogWarning(
                ex,
                "Failed to load local GameData dataset. Roster viewer will run in fallback mode and live army analysis will report unavailable.");
        }
    }

    internal SharedGameDataRepositoryProvider(
        ITroopRepository? repository,
        IEnumerable<string>? turkishLocalizedTroopIds = null,
        string? statusCode = null,
        int? loadCountOverride = null)
    {
        _repository = repository;
        StatusCode = repository is null ? (statusCode ?? "GameDataDatasetNotFound") : null;
        LoadCount = loadCountOverride ?? (repository is null ? 0 : 1);
        _turkishLocalizedIds = turkishLocalizedTroopIds is not null
            ? new HashSet<string>(turkishLocalizedTroopIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
    }

    public static SharedGameDataRepositoryProvider FromDataset(GameDataDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var repo = new TroopRepository(dataset, defaultSortLanguage: "tr");
        var trIds = dataset.Localizations
            .Where(l => string.Equals(l.LanguageCode, "tr", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(l.DisplayName))
            .Select(l => l.StringId);
        return new SharedGameDataRepositoryProvider(repo, trIds, statusCode: null, loadCountOverride: 1);
    }

    public static SharedGameDataRepositoryProvider CreateUnavailable(string statusCode = "GameDataDatasetNotFound") =>
        new(repository: null, turkishLocalizedTroopIds: null, statusCode: statusCode, loadCountOverride: 0);

    public bool HasTurkishLocalization(string troopStringId) =>
        !string.IsNullOrEmpty(troopStringId) && _turkishLocalizedIds.Contains(troopStringId);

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
}
