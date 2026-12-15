using System.Xml.Linq;
using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public sealed record LocalizedStringEntry(
    string Key,
    string Text,
    string SourceModule,
    string SourceFile);

public static class LocalizationExtractor
{
    public static Dictionary<string, LocalizedStringEntry> ExtractTurkishStrings(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var result = new Dictionary<string, LocalizedStringEntry>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            var langFiles = DiscoverLanguageFiles(module, "TR", diagnostics);
            foreach (var filePath in langFiles)
            {
                var relPath = XmlParsingHelpers.NormalizeRelativePath(module.ModuleDirectory, filePath);
                RegisterParsedFile(parsedFilesByModule, module.ModuleId, filePath);

                var doc = XmlParsingHelpers.LoadXmlSafe(filePath, module.ModuleId, relPath, diagnostics);
                if (doc?.Root is null)
                {
                    continue;
                }

                var stringsContainer = doc.Root.Elements().FirstOrDefault(e =>
                    string.Equals(e.Name.LocalName, "strings", StringComparison.OrdinalIgnoreCase));
                if (stringsContainer is null)
                {
                    continue;
                }

                foreach (var strEl in stringsContainer.Elements().Where(e =>
                             string.Equals(e.Name.LocalName, "string", StringComparison.OrdinalIgnoreCase)))
                {
                    var key = XmlParsingHelpers.GetAttributeValue(strEl, "id");
                    var rawText = strEl.Attributes().FirstOrDefault(a =>
                        string.Equals(a.Name.LocalName, "text", StringComparison.OrdinalIgnoreCase))?.Value;

                    if (string.IsNullOrWhiteSpace(key) || rawText is null)
                    {
                        continue;
                    }

                    var cleaned = XmlParsingHelpers.CleanBannerlordDisplayText(rawText);
                    result[key] = new LocalizedStringEntry(key, cleaned, module.ModuleId, relPath);
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<string> DiscoverLanguageFiles(
        DiscoveredModule module,
        string languageFolder,
        List<DataDiagnostic> diagnostics)
    {
        var languagesRoot = Path.Combine(module.ModuleDirectory, "ModuleData", "Languages");
        var langDir = Path.Combine(languagesRoot, languageFolder);
        if (!Directory.Exists(langDir))
        {
            return Array.Empty<string>();
        }

        var manifestPath = Path.Combine(langDir, "language_data.xml");
        if (File.Exists(manifestPath))
        {
            var relManifest = XmlParsingHelpers.NormalizeRelativePath(module.ModuleDirectory, manifestPath);
            var doc = XmlParsingHelpers.LoadXmlSafe(manifestPath, module.ModuleId, relManifest, diagnostics);
            if (doc?.Root is not null)
            {
                var files = new List<string>();
                foreach (var lf in doc.Root.Elements().Where(e =>
                             string.Equals(e.Name.LocalName, "LanguageFile", StringComparison.OrdinalIgnoreCase)))
                {
                    var xmlPath = XmlParsingHelpers.GetAttributeValue(lf, "xml_path");
                    if (string.IsNullOrWhiteSpace(xmlPath))
                    {
                        continue;
                    }

                    var candidate = Path.Combine(languagesRoot, xmlPath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(candidate))
                    {
                        files.Add(candidate);
                    }
                    else
                    {
                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "MissingLanguageFile",
                            $"Declared language file '{xmlPath}' in '{relManifest}' does not exist.",
                            module.ModuleId,
                            relManifest));
                    }
                }

                if (files.Count > 0)
                {
                    return files.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                }
            }
        }

        return Directory.GetFiles(langDir, "*.xml", SearchOption.TopDirectoryOnly)
            .Where(p => !string.Equals(Path.GetFileName(p), "language_data.xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
