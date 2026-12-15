namespace CalradiaAI.GameData.Discovery;

public sealed record DeclaredXmlEntry(
    string RegistryId,
    string LogicalPath,
    IReadOnlyList<string> IncludedGameTypes,
    IReadOnlyList<string> ResolvedFiles);

public sealed record DiscoveredModule(
    string ModuleId,
    string FolderName,
    string ModuleDirectory,
    string SubModuleXmlPath,
    string Version,
    string ModuleType,
    string? ModuleCategory,
    IReadOnlyList<DeclaredXmlEntry> XmlEntries);

public sealed record GameInstallationInfo(
    string GameDirectory,
    string NativeVersion,
    string? CompileChangeset,
    string GameVersion,
    IReadOnlyList<DiscoveredModule> Modules);
