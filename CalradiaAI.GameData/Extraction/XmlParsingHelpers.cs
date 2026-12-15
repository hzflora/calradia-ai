using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static partial class XmlParsingHelpers
{
    [GeneratedRegex(@"^\{=([^}]+)\}(.*)$", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex LocalizationPrefixRegex();

    [GeneratedRegex(@"\{@[A-Za-z0-9_]+\}.*?\{\\@\}", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex BannerlordTagBlockRegex();

    public static string? GetAttributeValue(XElement element, string attributeName)
    {
        var attr = element.Attributes().FirstOrDefault(a =>
            string.Equals(a.Name.LocalName, attributeName, StringComparison.OrdinalIgnoreCase));
        var val = attr?.Value?.Trim();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    public static int? GetNullableInt(XElement element, string attributeName)
    {
        var raw = GetAttributeValue(element, attributeName);
        if (raw is null)
        {
            return null;
        }

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    public static double? GetNullableDouble(XElement element, string attributeName)
    {
        var raw = GetAttributeValue(element, attributeName);
        if (raw is null)
        {
            return null;
        }

        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    public static bool? GetNullableBool(XElement element, string attributeName)
    {
        var raw = GetAttributeValue(element, attributeName);
        if (raw is null)
        {
            return null;
        }

        return bool.TryParse(raw, out var parsed) ? parsed : null;
    }

    public static bool GetBoolDefaultFalse(XElement element, string attributeName) =>
        GetNullableBool(element, attributeName) ?? false;

    public static string? StripReferencePrefix(string? value, string expectedPrefix)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var prefixWithDot = expectedPrefix + ".";
        return trimmed.StartsWith(prefixWithDot, StringComparison.OrdinalIgnoreCase)
            ? trimmed[prefixWithDot.Length..]
            : trimmed;
    }

    public static (string? LocalizationKey, string FallbackNameEn, bool IsExplicitlyNonLocalized) ParseLocalizedText(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return (null, string.Empty, false);
        }

        var match = LocalizationPrefixRegex().Match(rawText);
        if (!match.Success)
        {
            return (null, CleanBannerlordDisplayText(rawText), false);
        }

        var key = match.Groups[1].Value;
        var fallback = CleanBannerlordDisplayText(match.Groups[2].Value);

        if (string.Equals(key, "!", StringComparison.Ordinal))
        {
            return (null, fallback, true);
        }

        return (key, fallback, false);
    }

    public static string CleanBannerlordDisplayText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var cleaned = BannerlordTagBlockRegex().Replace(raw, string.Empty);
        return cleaned.Trim();
    }

    public static EquipmentCategory ResolveEquipmentCategory(XElement element)
    {
        var equipType = GetAttributeValue(element, "equipmentType");
        if (string.Equals(equipType, "Civilian", StringComparison.OrdinalIgnoreCase))
        {
            return EquipmentCategory.Civilian;
        }

        if (string.Equals(equipType, "Stealth", StringComparison.OrdinalIgnoreCase))
        {
            return EquipmentCategory.Stealth;
        }

        if (GetBoolDefaultFalse(element, "civilian"))
        {
            return EquipmentCategory.Civilian;
        }

        return EquipmentCategory.Battle;
    }

    public static string NormalizeRelativePath(string rootDirectory, string fullPath) =>
        Path.GetRelativePath(rootDirectory, fullPath).Replace('\\', '/');

    public static XDocument? LoadXmlSafe(
        string filePath,
        string moduleId,
        string relativePath,
        List<DataDiagnostic> diagnostics)
    {
        try
        {
            // Bannerlord's official localization XML files are UTF-8 encoded on disk
            // even though their XML prolog declares encoding="utf-16". Loading via
            // StreamReader with BOM detection respects true UTF-16/UTF-8 BOMs while
            // safely reading UTF-8 files with mismatched encoding declarations.
            using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (Exception ex)
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "MalformedXml",
                $"Failed to parse XML file '{relativePath}': {ex.Message}",
                moduleId,
                relativePath));
            return null;
        }
    }
}
