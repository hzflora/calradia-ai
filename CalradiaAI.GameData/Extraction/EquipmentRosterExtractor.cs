using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static class EquipmentRosterExtractor
{
    public static Dictionary<string, EquipmentRosterDefinition> Extract(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var rosters = new Dictionary<string, EquipmentRosterDefinition>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var entry in module.XmlEntries.Where(e =>
                         string.Equals(e.RegistryId, "EquipmentRosters", StringComparison.OrdinalIgnoreCase) &&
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

                    foreach (var rosterEl in doc.Root.Elements().Where(e =>
                                 string.Equals(e.Name.LocalName, "EquipmentRoster", StringComparison.OrdinalIgnoreCase)))
                    {
                        var id = XmlParsingHelpers.GetAttributeValue(rosterEl, "id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "EquipmentRosterMissingId",
                                $"Skipped <EquipmentRoster> without an id attribute in '{relPath}'.",
                                module.ModuleId,
                                relPath));
                            continue;
                        }

                        var cultureId = XmlParsingHelpers.StripReferencePrefix(
                            XmlParsingHelpers.GetAttributeValue(rosterEl, "culture"),
                            "Culture");

                        var variants = new List<EquipmentRosterVariant>();
                        var idx = 0;

                        foreach (var setEl in rosterEl.Elements().Where(e =>
                                     string.Equals(e.Name.LocalName, "EquipmentSet", StringComparison.OrdinalIgnoreCase)))
                        {
                            var category = XmlParsingHelpers.ResolveEquipmentCategory(setEl);
                            var slots = new List<TroopEquipmentSlot>();

                            foreach (var eqEl in setEl.Elements().Where(e =>
                                         string.Equals(e.Name.LocalName, "Equipment", StringComparison.OrdinalIgnoreCase)))
                            {
                                var slotName = XmlParsingHelpers.GetAttributeValue(eqEl, "slot");
                                var itemId = XmlParsingHelpers.StripReferencePrefix(
                                    XmlParsingHelpers.GetAttributeValue(eqEl, "id"),
                                    "Item");

                                if (string.IsNullOrWhiteSpace(slotName) || string.IsNullOrWhiteSpace(itemId))
                                {
                                    continue;
                                }

                                slots.Add(new TroopEquipmentSlot(slotName, itemId, IsSharedAcrossRosters: false));
                            }

                            variants.Add(new EquipmentRosterVariant(idx++, category, slots));
                        }

                        if (rosters.TryGetValue(id, out var existing))
                        {
                            var severity = string.Equals(existing.SourceModule, module.ModuleId, StringComparison.OrdinalIgnoreCase)
                                ? DiagnosticSeverity.Warning
                                : DiagnosticSeverity.Info;
                            diagnostics.Add(new DataDiagnostic(
                                severity,
                                "DuplicateEquipmentRosterId",
                                $"EquipmentRoster '{id}' in '{module.ModuleId}/{relPath}' overrides earlier definition from '{existing.SourceModule}/{existing.SourceFile}'.",
                                module.ModuleId,
                                relPath,
                                id));
                        }

                        rosters[id] = new EquipmentRosterDefinition(id, module.ModuleId, relPath, cultureId, variants);
                    }
                }
            }
        }

        return rosters;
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
