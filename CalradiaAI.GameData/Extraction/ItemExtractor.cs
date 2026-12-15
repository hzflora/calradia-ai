using System.Xml.Linq;
using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public static class ItemExtractor
{
    public static Dictionary<string, ItemDefinition> Extract(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var items = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var entry in module.XmlEntries.Where(e =>
                         string.Equals(e.RegistryId, "Items", StringComparison.OrdinalIgnoreCase) &&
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

                    foreach (var el in doc.Root.Elements())
                    {
                        var kind = el.Name.LocalName;
                        if (!string.Equals(kind, "Item", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(kind, "CraftedItem", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var id = XmlParsingHelpers.GetAttributeValue(el, "id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "ItemMissingId",
                                $"Skipped <{kind}> without an id attribute in '{relPath}'.",
                                module.ModuleId,
                                relPath));
                            continue;
                        }

                        var item = ParseItemElement(el, id, kind, module.ModuleId, relPath);
                        if (items.TryGetValue(id, out var existing))
                        {
                            var severity = string.Equals(existing.SourceModule, module.ModuleId, StringComparison.OrdinalIgnoreCase)
                                ? DiagnosticSeverity.Warning
                                : DiagnosticSeverity.Info;
                            diagnostics.Add(new DataDiagnostic(
                                severity,
                                "DuplicateItemId",
                                $"Item '{id}' in '{module.ModuleId}/{relPath}' overrides earlier definition from '{existing.SourceModule}/{existing.SourceFile}'.",
                                module.ModuleId,
                                relPath,
                                id));
                        }

                        items[id] = item;
                    }
                }
            }
        }

        return items;
    }

    private static ItemDefinition ParseItemElement(
        XElement el,
        string id,
        string elementKind,
        string moduleId,
        string relPath)
    {
        var rawName = XmlParsingHelpers.GetAttributeValue(el, "name") ?? string.Empty;
        var (locKey, fallbackEn, _) = XmlParsingHelpers.ParseLocalizedText(rawName);
        var isCrafted = string.Equals(elementKind, "CraftedItem", StringComparison.OrdinalIgnoreCase);

        var itemType = XmlParsingHelpers.GetAttributeValue(el, "Type");
        var subtype = XmlParsingHelpers.GetAttributeValue(el, "subtype");
        var itemCategory = XmlParsingHelpers.GetAttributeValue(el, "item_category");
        var craftingTemplate = isCrafted ? XmlParsingHelpers.GetAttributeValue(el, "crafting_template") : null;
        var cultureId = XmlParsingHelpers.StripReferencePrefix(XmlParsingHelpers.GetAttributeValue(el, "culture"), "Culture");
        var weight = XmlParsingHelpers.GetNullableDouble(el, "weight");

        string? weaponClass = null;
        string? mountMonster = null;
        int? headArmor = null;
        int? bodyArmor = null;
        int? legArmor = null;
        int? armArmor = null;

        var componentEl = el.Elements().FirstOrDefault(c =>
            string.Equals(c.Name.LocalName, "ItemComponent", StringComparison.OrdinalIgnoreCase));

        if (componentEl is not null)
        {
            var weaponEl = componentEl.Elements().FirstOrDefault(c =>
                string.Equals(c.Name.LocalName, "Weapon", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Name.LocalName, "Banner", StringComparison.OrdinalIgnoreCase));
            if (weaponEl is not null)
            {
                weaponClass = XmlParsingHelpers.GetAttributeValue(weaponEl, "weapon_class");
                bodyArmor ??= XmlParsingHelpers.GetNullableInt(weaponEl, "body_armor");
            }

            var horseEl = componentEl.Elements().FirstOrDefault(c =>
                string.Equals(c.Name.LocalName, "Horse", StringComparison.OrdinalIgnoreCase));
            if (horseEl is not null)
            {
                mountMonster = XmlParsingHelpers.StripReferencePrefix(
                    XmlParsingHelpers.GetAttributeValue(horseEl, "monster"),
                    "Monster");
            }

            var armorEl = componentEl.Elements().FirstOrDefault(c =>
                string.Equals(c.Name.LocalName, "Armor", StringComparison.OrdinalIgnoreCase));
            if (armorEl is not null)
            {
                headArmor = XmlParsingHelpers.GetNullableInt(armorEl, "head_armor");
                bodyArmor = XmlParsingHelpers.GetNullableInt(armorEl, "body_armor");
                legArmor = XmlParsingHelpers.GetNullableInt(armorEl, "leg_armor");
                armArmor = XmlParsingHelpers.GetNullableInt(armorEl, "arm_armor");
            }
        }

        var pieces = new List<ItemPieceReference>();
        if (isCrafted)
        {
            var piecesEl = el.Elements().FirstOrDefault(c =>
                string.Equals(c.Name.LocalName, "Pieces", StringComparison.OrdinalIgnoreCase));
            if (piecesEl is not null)
            {
                foreach (var pieceEl in piecesEl.Elements().Where(c =>
                             string.Equals(c.Name.LocalName, "Piece", StringComparison.OrdinalIgnoreCase)))
                {
                    var pieceId = XmlParsingHelpers.GetAttributeValue(pieceEl, "id");
                    if (string.IsNullOrWhiteSpace(pieceId))
                    {
                        continue;
                    }

                    pieces.Add(new ItemPieceReference(
                        PieceId: pieceId,
                        PieceType: XmlParsingHelpers.GetAttributeValue(pieceEl, "Type"),
                        ScaleFactor: XmlParsingHelpers.GetNullableInt(pieceEl, "scale_factor")));
                }
            }
        }

        return new ItemDefinition(
            StringId: id,
            SourceModule: moduleId,
            SourceFile: relPath,
            ElementKind: isCrafted ? "CraftedItem" : "Item",
            RawName: rawName,
            LocalizationKey: locKey,
            FallbackNameEn: fallbackEn,
            ItemType: itemType,
            Subtype: subtype,
            ItemCategory: itemCategory,
            CraftingTemplate: craftingTemplate,
            WeaponClass: weaponClass,
            MountMonster: mountMonster,
            CultureId: cultureId,
            HeadArmor: headArmor,
            BodyArmor: bodyArmor,
            LegArmor: legArmor,
            ArmArmor: armArmor,
            Weight: weight,
            CraftedPieces: pieces);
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
