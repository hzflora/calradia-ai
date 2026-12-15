using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static class SkillSetExtractor
{
    public static Dictionary<string, SkillSetDefinition> Extract(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var skillSets = new Dictionary<string, SkillSetDefinition>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var entry in module.XmlEntries.Where(e =>
                         string.Equals(e.RegistryId, "SkillSets", StringComparison.OrdinalIgnoreCase) &&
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

                    foreach (var setEl in doc.Root.Elements().Where(e =>
                                 string.Equals(e.Name.LocalName, "SkillSet", StringComparison.OrdinalIgnoreCase)))
                    {
                        var id = XmlParsingHelpers.GetAttributeValue(setEl, "id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "SkillSetMissingId",
                                $"Skipped <SkillSet> without an id attribute in '{relPath}'.",
                                module.ModuleId,
                                relPath));
                            continue;
                        }

                        var skills = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var skillEl in setEl.Elements().Where(e =>
                                     string.Equals(e.Name.LocalName, "skill", StringComparison.OrdinalIgnoreCase)))
                        {
                            var skillId = XmlParsingHelpers.GetAttributeValue(skillEl, "id");
                            var val = XmlParsingHelpers.GetNullableInt(skillEl, "value");
                            if (!string.IsNullOrWhiteSpace(skillId) && val.HasValue)
                            {
                                skills[skillId] = val.Value;
                            }
                        }

                        if (skillSets.TryGetValue(id, out var existing))
                        {
                            var severity = string.Equals(existing.SourceModule, module.ModuleId, StringComparison.OrdinalIgnoreCase)
                                ? DiagnosticSeverity.Warning
                                : DiagnosticSeverity.Info;
                            diagnostics.Add(new DataDiagnostic(
                                severity,
                                "DuplicateSkillSetId",
                                $"SkillSet '{id}' in '{module.ModuleId}/{relPath}' overrides earlier definition from '{existing.SourceModule}/{existing.SourceFile}'.",
                                module.ModuleId,
                                relPath,
                                id));
                        }

                        skillSets[id] = new SkillSetDefinition(id, module.ModuleId, relPath, skills);
                    }
                }
            }
        }

        return skillSets;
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
