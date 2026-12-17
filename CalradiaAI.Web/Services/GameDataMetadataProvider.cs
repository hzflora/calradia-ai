using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;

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
/// Singleton in-memory troop and culture metadata resolver backed by the shared
/// <see cref="IGameDataRepositoryProvider"/> singleton. Never performs its own disk load
/// and shares the exact same <see cref="ITroopRepository"/> instance with live army analysis.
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

    private readonly IGameDataRepositoryProvider _repositoryProvider;

    internal IGameDataRepositoryProvider RepositoryProvider => _repositoryProvider;
    internal ITroopRepository? SharedRepository => _repositoryProvider.Repository;

    public bool IsAvailable => _repositoryProvider.IsAvailable;
    public string? StatusCode => _repositoryProvider.StatusCode;
    public string? GameDataVersion => _repositoryProvider.GameDataVersion;

    public GameDataMetadataProvider(IGameDataRepositoryProvider repositoryProvider)
    {
        _repositoryProvider = repositoryProvider ?? throw new ArgumentNullException(nameof(repositoryProvider));
    }

    public static GameDataMetadataProvider FromDataset(GameDataDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return new GameDataMetadataProvider(SharedGameDataRepositoryProvider.FromDataset(dataset));
    }

    public ResolvedTroopMetadata ResolveTroop(string troopStringId)
    {
        var repository = _repositoryProvider.Repository;
        if (repository is null || string.IsNullOrEmpty(troopStringId))
        {
            return CreateUnresolved(troopStringId ?? string.Empty);
        }

        if (!repository.TryGetById(troopStringId, out var troop) || troop is null)
        {
            return CreateUnresolved(troopStringId);
        }

        var displayName = repository.TryGetLocalizedName(troopStringId, "tr");
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = !string.IsNullOrWhiteSpace(troop.FallbackNameEn)
                ? troop.FallbackNameEn
                : troop.StringId;
        }

        var hasTr = _repositoryProvider.HasTurkishLocalization(troop.StringId);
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

        var cultureDef = _repositoryProvider.Repository?.GetCultureById(cultureId);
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
