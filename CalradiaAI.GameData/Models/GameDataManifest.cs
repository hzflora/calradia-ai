namespace CalradiaAI.GameData.Models;

public static class GameDataSchema
{
    public const int CurrentVersion = 1;
    public const string SupportedGameVersion = "v1.4.8.119303";
    public const string SupportedCompileChangeset = "119303";
    public const string DefaultGameDirectory = @"D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord";
    public const string DatasetFileName = "gamedata.json";
}

public sealed record GameDataManifest(
    int SchemaVersion,
    string GameVersion,
    string? CompileChangeset,
    DateTimeOffset GeneratedAtUtc,
    string ContentHashSha256,
    bool IncludesCustomBattle,
    IReadOnlyList<SourceModuleInfo> Modules,
    ExtractionStatistics Statistics,
    IReadOnlyList<DataDiagnostic> Diagnostics);

public sealed record SourceModuleInfo(
    string ModuleId,
    string FolderName,
    string Version,
    string ModuleType,
    string? ModuleCategory,
    string ContentHashSha256,
    int ParsedXmlFileCount);

public sealed record DataDiagnostic(
    DiagnosticSeverity Severity,
    string Code,
    string Message,
    string? SourceModule = null,
    string? SourceFile = null,
    string? EntityId = null);

public sealed record ExtractionStatistics(
    int TotalCharacters,
    int ActiveSingleplayerCharacters,
    int ObsoleteCharacters,
    int CustomBattleCharacters,
    int ActiveCombatTroops,
    int ActiveHeroes,
    int ActiveTemplates,
    int ActiveNonCombatCharacters,
    int CultureCount,
    int ItemCount,
    int EquipmentRosterCount,
    int SkillSetCount,
    int LocalizationEntryCount,
    int ActiveTurkishKeysTotal,
    int ActiveTurkishKeysResolved,
    int UnresolvedActiveCombatCultureRefs,
    int UnresolvedActiveCombatUpgradeRefs,
    int UnresolvedActiveCombatItemRefs,
    int UnresolvedEquipmentSetRefs,
    IReadOnlyDictionary<string, int> CombatRoleDistribution);
