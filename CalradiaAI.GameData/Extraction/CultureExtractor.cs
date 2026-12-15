using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static class CultureExtractor
{
    public static Dictionary<string, CultureDefinition> Extract(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var cultures = new Dictionary<string, CultureDefinition>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var entry in module.XmlEntries.Where(e =>
                         string.Equals(e.RegistryId, "SPCultures", StringComparison.OrdinalIgnoreCase) &&
                         GameInstallationDiscovery.IsEntryInScope(module, e)))
            {
                foreach (var filePath in entry.ResolvedFiles)
                {
                    var relPath = XmlParsingHelpers.NormalizeRelativePath(module.ModuleDirectory, filePath);
                    RegisterParsedFile(parsedFilesByModule, module.ModuleId, filePath);

                    var doc = XmlParsingHelpers.LoadXmlSafe(filePath, module.ModuleId, relPath, diagnostics);
                    if (doc?.Root is null)
                    {
                        continue;
                    }

                    foreach (var el in doc.Root.Elements().Where(e =>
                                 string.Equals(e.Name.LocalName, "Culture", StringComparison.OrdinalIgnoreCase)))
                    {
                        var id = XmlParsingHelpers.GetAttributeValue(el, "id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "CultureMissingId",
                                $"Skipped <Culture> without an id attribute in '{relPath}'.",
                                module.ModuleId,
                                relPath));
                            continue;
                        }

                        var rawName = XmlParsingHelpers.GetAttributeValue(el, "name") ?? string.Empty;
                        var (locKey, fallbackEn, _) = XmlParsingHelpers.ParseLocalizedText(rawName);

                        var culture = new CultureDefinition(
                            StringId: id,
                            SourceModule: module.ModuleId,
                            SourceFile: relPath,
                            RawName: rawName,
                            LocalizationKey: locKey,
                            FallbackNameEn: fallbackEn,
                            IsMainCulture: XmlParsingHelpers.GetNullableBool(el, "is_main_culture"),
                            IsBandit: XmlParsingHelpers.GetNullableBool(el, "is_bandit"),
                            BasicTroopId: XmlParsingHelpers.StripReferencePrefix(XmlParsingHelpers.GetAttributeValue(el, "basic_troop"), "NPCCharacter"),
                            EliteBasicTroopId: XmlParsingHelpers.StripReferencePrefix(XmlParsingHelpers.GetAttributeValue(el, "elite_basic_troop"), "NPCCharacter"),
                            MeleeMilitiaTroopId: XmlParsingHelpers.StripReferencePrefix(XmlParsingHelpers.GetAttributeValue(el, "melee_militia_troop"), "NPCCharacter"),
                            RangedMilitiaTroopId: XmlParsingHelpers.StripReferencePrefix(XmlParsingHelpers.GetAttributeValue(el, "ranged_militia_troop"), "NPCCharacter"));

                        if (cultures.TryGetValue(id, out var existing))
                        {
                            var severity = string.Equals(existing.SourceModule, module.ModuleId, StringComparison.OrdinalIgnoreCase)
                                ? DiagnosticSeverity.Warning
                                : DiagnosticSeverity.Info;
                            diagnostics.Add(new DataDiagnostic(
                                severity,
                                "DuplicateCultureId",
                                $"Culture '{id}' in '{module.ModuleId}/{relPath}' overrides earlier definition from '{existing.SourceModule}/{existing.SourceFile}'.",
                                module.ModuleId,
                                relPath,
                                id));
                        }

                        cultures[id] = culture;
                    }
                }
            }
        }

        return cultures;
    }

    private static void RegisterParsedFile(
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        string moduleId,
        string filePath)
    {
        if (!parsedFilesByModule.TryGetValue(moduleId, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            parsedFilesByModule[moduleId] = set;
        }

        set.Add(filePath);
    }
}
