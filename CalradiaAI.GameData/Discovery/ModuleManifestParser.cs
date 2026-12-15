using System.Text;
using System.Xml.Linq;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Discovery;

public static class ModuleManifestParser
{
    public static DiscoveredModule? Parse(
        string moduleDirectory,
        List<DataDiagnostic> diagnostics)
    {
        var folderName = Path.GetFileName(moduleDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var subModulePath = Path.Combine(moduleDirectory, "SubModule.xml");
        if (!File.Exists(subModulePath))
        {
            return null;
        }

        XDocument doc;
        try
        {
            using var reader = new StreamReader(subModulePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            doc = XDocument.Load(reader, LoadOptions.None);
        }
        catch (Exception ex)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "MalformedSubModuleXml",
                $"Failed to parse SubModule.xml for folder '{folderName}': {ex.Message}",
                folderName,
                "SubModule.xml"));
            return null;
        }

        var moduleEl = doc.Root;
        if (moduleEl is null || !string.Equals(moduleEl.Name.LocalName, "Module", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "InvalidSubModuleRoot",
                $"SubModule.xml in folder '{folderName}' does not have a <Module> root element.",
                folderName,
                "SubModule.xml"));
            return null;
        }

        var moduleId = ReadValueAttribute(moduleEl, "Id");
        var version = ReadValueAttribute(moduleEl, "Version");
        var moduleType = ReadValueAttribute(moduleEl, "ModuleType");
        var moduleCategory = ReadValueAttribute(moduleEl, "ModuleCategory");

        if (string.IsNullOrWhiteSpace(moduleId) || string.IsNullOrWhiteSpace(version))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "IncompleteSubModuleMetadata",
                $"SubModule.xml in folder '{folderName}' is missing Id or Version.",
                moduleId ?? folderName,
                "SubModule.xml"));
            return null;
        }

        var moduleDataDir = Path.Combine(moduleDirectory, "ModuleData");
        var xmlEntries = new List<DeclaredXmlEntry>();

        var xmlsEl = moduleEl.Elements().FirstOrDefault(e =>
            string.Equals(e.Name.LocalName, "Xmls", StringComparison.OrdinalIgnoreCase));

        if (xmlsEl is not null)
        {
            foreach (var xmlNode in xmlsEl.Elements().Where(e =>
                         string.Equals(e.Name.LocalName, "XmlNode", StringComparison.OrdinalIgnoreCase)))
            {
                var xmlNameEl = xmlNode.Elements().FirstOrDefault(e =>
                    string.Equals(e.Name.LocalName, "XmlName", StringComparison.OrdinalIgnoreCase));

                if (xmlNameEl is null)
                {
                    continue;
                }

                var registryId = xmlNameEl.Attribute("id")?.Value?.Trim();
                var logicalPath = xmlNameEl.Attribute("path")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(registryId) || string.IsNullOrWhiteSpace(logicalPath))
                {
                    continue;
                }

                var includedTypes = xmlNode.Elements()
                    .Where(e => string.Equals(e.Name.LocalName, "IncludedGameTypes", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(gt => gt.Elements())
                    .Where(e => string.Equals(e.Name.LocalName, "GameType", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Attribute("value")?.Value?.Trim())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => v!)
                    .ToList();

                var resolvedFiles = ResolveXmlPath(moduleDataDir, logicalPath);
                xmlEntries.Add(new DeclaredXmlEntry(registryId, logicalPath, includedTypes, resolvedFiles));
            }
        }

        return new DiscoveredModule(
            ModuleId: moduleId,
            FolderName: folderName,
            ModuleDirectory: moduleDirectory,
            SubModuleXmlPath: subModulePath,
            Version: version,
            ModuleType: moduleType ?? string.Empty,
            ModuleCategory: moduleCategory,
            XmlEntries: xmlEntries);
    }

    private static string? ReadValueAttribute(XElement parent, string elementName)
    {
        var el = parent.Elements().FirstOrDefault(e =>
            string.Equals(e.Name.LocalName, elementName, StringComparison.OrdinalIgnoreCase));
        var value = el?.Attribute("value")?.Value?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static IReadOnlyList<string> ResolveXmlPath(string moduleDataDir, string logicalPath)
    {
        if (!Directory.Exists(moduleDataDir))
        {
            return Array.Empty<string>();
        }

        var normalizedRelative = logicalPath.Replace('/', Path.DirectorySeparatorChar);
        var candidateDir = Path.Combine(moduleDataDir, normalizedRelative);
        if (Directory.Exists(candidateDir))
        {
            return Directory.GetFiles(candidateDir, "*.xml", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var candidateFile = normalizedRelative.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(moduleDataDir, normalizedRelative)
            : Path.Combine(moduleDataDir, normalizedRelative + ".xml");

        if (File.Exists(candidateFile))
        {
            return new[] { candidateFile };
        }

        return Array.Empty<string>();
    }
}
