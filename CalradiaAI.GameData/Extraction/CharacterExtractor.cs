using System.Xml.Linq;
using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Extraction;

public sealed record RawEquipmentSetReference(
    string EquipmentSetId,
    EquipmentCategory? CategoryOverride);

public sealed record RawCharacterRecord(
    string StringId,
    string SourceModule,
    string SourceFile,
    string GameScope,
    string RawName,
    string? LocalizationKey,
    string FallbackNameEn,
    bool IsExplicitlyNonLocalized,
    string? CultureId,
    string? Occupation,
    string? DefaultFormationGroup,
    int? Level,
    bool IsHero,
    bool IsTemplate,
    bool IsBasicTroop,
    bool IsFemale,
    bool IsObsolete,
    bool IsMercenary,
    bool IsHiddenInEncyclopedia,
    string? UpgradeRequiresItemCategory,
    string? SkillTemplateId,
    IReadOnlyDictionary<string, int> InlineSkills,
    IReadOnlyList<TroopEquipmentSet> InlineEquipmentRosters,
    IReadOnlyList<RawEquipmentSetReference> EquipmentSetReferences,
    IReadOnlyList<TroopEquipmentSlot> SharedDirectEquipmentSlots,
    IReadOnlyList<string> UpgradeTargetIds);

public static class CharacterExtractor
{
    public static Dictionary<string, RawCharacterRecord> Extract(
        IReadOnlyList<DiscoveredModule> modules,
        Dictionary<string, HashSet<string>> parsedFilesByModule,
        List<DataDiagnostic> diagnostics)
    {
        var characters = new Dictionary<string, RawCharacterRecord>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var entry in module.XmlEntries.Where(e =>
                         string.Equals(e.RegistryId, "NPCCharacters", StringComparison.OrdinalIgnoreCase) &&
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

                    var fileName = Path.GetFileName(filePath);
                    var isObsoleteFile = string.Equals(fileName, "obsolete_characters.xml", StringComparison.OrdinalIgnoreCase);
                    var gameScope = ResolveGameScope(module.ModuleId, isObsoleteFile);

                    foreach (var el in doc.Root.Elements().Where(e =>
                                 string.Equals(e.Name.LocalName, "NPCCharacter", StringComparison.OrdinalIgnoreCase)))
                    {
                        var id = XmlParsingHelpers.GetAttributeValue(el, "id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "CharacterMissingId",
                                $"Skipped <NPCCharacter> without an id attribute in '{relPath}'.",
                                module.ModuleId,
                                relPath));
                            continue;
                        }

                        var record = ParseCharacterElement(el, id, module.ModuleId, relPath, gameScope, isObsoleteFile);

                        if (characters.TryGetValue(id, out var existing))
                        {
                            diagnostics.Add(new DataDiagnostic(
                                DiagnosticSeverity.Warning,
                                "DuplicateCharacterId",
                                $"Duplicate NPCCharacter StringId '{id}' in '{module.ModuleId}/{relPath}' overrides earlier definition from '{existing.SourceModule}/{existing.SourceFile}'.",
                                module.ModuleId,
                                relPath,
                                id));
                        }

                        characters[id] = record;
                    }
                }
            }
        }

        return characters;
    }

    private static RawCharacterRecord ParseCharacterElement(
        XElement el,
        string id,
        string moduleId,
        string relPath,
        string gameScope,
        bool isObsoleteFile)
    {
        var rawName = XmlParsingHelpers.GetAttributeValue(el, "name") ?? string.Empty;
        var (locKey, fallbackEn, isExplicitNonLoc) = XmlParsingHelpers.ParseLocalizedText(rawName);

        var cultureId = XmlParsingHelpers.StripReferencePrefix(
            XmlParsingHelpers.GetAttributeValue(el, "culture"),
            "Culture");
        var occupation = XmlParsingHelpers.GetAttributeValue(el, "occupation");
        var defaultGroup = NormalizeFormationGroup(XmlParsingHelpers.GetAttributeValue(el, "default_group"));
        var level = XmlParsingHelpers.GetNullableInt(el, "level");
        var isHero = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_hero");
        var isTemplate = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_template");
        var isBasicTroop = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_basic_troop");
        var isFemale = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_female");
        var isObsolete = isObsoleteFile || XmlParsingHelpers.GetBoolDefaultFalse(el, "is_obsolete");
        var isMercenary = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_mercenary");
        var isHidden = XmlParsingHelpers.GetBoolDefaultFalse(el, "is_hidden_encyclopedia");
        var upgradeRequires = XmlParsingHelpers.StripReferencePrefix(
            XmlParsingHelpers.GetAttributeValue(el, "upgrade_requires"),
            "ItemCategory");
        var skillTemplateId = XmlParsingHelpers.StripReferencePrefix(
            XmlParsingHelpers.GetAttributeValue(el, "skill_template"),
            "SkillSet");

        var inlineSkills = new Dictionary<string, int>(StringComparer.Ordinal);
        var skillsEl = el.Elements().FirstOrDefault(c =>
            string.Equals(c.Name.LocalName, "skills", StringComparison.OrdinalIgnoreCase));
        if (skillsEl is not null)
        {
            foreach (var skillEl in skillsEl.Elements().Where(c =>
                         string.Equals(c.Name.LocalName, "skill", StringComparison.OrdinalIgnoreCase)))
            {
                var skillId = XmlParsingHelpers.GetAttributeValue(skillEl, "id");
                var skillVal = XmlParsingHelpers.GetNullableInt(skillEl, "value");
                if (!string.IsNullOrWhiteSpace(skillId) && skillVal.HasValue)
                {
                    inlineSkills[skillId] = skillVal.Value;
                }
            }
        }

        var inlineRosters = new List<TroopEquipmentSet>();
        var equipmentSetRefs = new List<RawEquipmentSetReference>();
        var sharedDirectSlots = new List<TroopEquipmentSlot>();

        var equipmentsEl = el.Elements().FirstOrDefault(c =>
            string.Equals(c.Name.LocalName, "Equipments", StringComparison.OrdinalIgnoreCase));
        if (equipmentsEl is not null)
        {
            var rosterIndex = 0;
            foreach (var child in equipmentsEl.Elements())
            {
                var localName = child.Name.LocalName;
                if (string.Equals(localName, "EquipmentRoster", StringComparison.OrdinalIgnoreCase))
                {
                    var category = XmlParsingHelpers.ResolveEquipmentCategory(child);
                    var slots = ParseEquipmentSlots(child, isSharedAcrossRosters: false);
                    inlineRosters.Add(new TroopEquipmentSet(rosterIndex++, category, null, slots));
                }
                else if (string.Equals(localName, "EquipmentSet", StringComparison.OrdinalIgnoreCase))
                {
                    var refId = XmlParsingHelpers.GetAttributeValue(child, "id");
                    if (!string.IsNullOrWhiteSpace(refId))
                    {
                        var hasExplicitCategory =
                            XmlParsingHelpers.GetAttributeValue(child, "equipmentType") is not null ||
                            XmlParsingHelpers.GetNullableBool(child, "civilian").HasValue;
                        var categoryOverride = hasExplicitCategory
                            ? XmlParsingHelpers.ResolveEquipmentCategory(child)
                            : (EquipmentCategory?)null;
                        equipmentSetRefs.Add(new RawEquipmentSetReference(refId, categoryOverride));
                    }
                }
                else if (string.Equals(localName, "equipment", StringComparison.OrdinalIgnoreCase))
                {
                    var slotName = XmlParsingHelpers.GetAttributeValue(child, "slot");
                    var itemId = XmlParsingHelpers.StripReferencePrefix(
                        XmlParsingHelpers.GetAttributeValue(child, "id"),
                        "Item");
                    if (!string.IsNullOrWhiteSpace(slotName) && !string.IsNullOrWhiteSpace(itemId))
                    {
                        sharedDirectSlots.Add(new TroopEquipmentSlot(slotName, itemId, IsSharedAcrossRosters: true));
                    }
                }
            }
        }

        var upgradeTargets = new List<string>();
        var upgradesEl = el.Elements().FirstOrDefault(c =>
            string.Equals(c.Name.LocalName, "upgrade_targets", StringComparison.OrdinalIgnoreCase));
        if (upgradesEl is not null)
        {
            foreach (var targetEl in upgradesEl.Elements().Where(c =>
                         string.Equals(c.Name.LocalName, "upgrade_target", StringComparison.OrdinalIgnoreCase)))
            {
                var targetId = XmlParsingHelpers.StripReferencePrefix(
                    XmlParsingHelpers.GetAttributeValue(targetEl, "id"),
                    "NPCCharacter");
                if (!string.IsNullOrWhiteSpace(targetId))
                {
                    upgradeTargets.Add(targetId);
                }
            }
        }

        return new RawCharacterRecord(
            StringId: id,
            SourceModule: moduleId,
            SourceFile: relPath,
            GameScope: gameScope,
            RawName: rawName,
            LocalizationKey: locKey,
            FallbackNameEn: fallbackEn,
            IsExplicitlyNonLocalized: isExplicitNonLoc,
            CultureId: cultureId,
            Occupation: occupation,
            DefaultFormationGroup: defaultGroup,
            Level: level,
            IsHero: isHero,
            IsTemplate: isTemplate,
            IsBasicTroop: isBasicTroop,
            IsFemale: isFemale,
            IsObsolete: isObsolete,
            IsMercenary: isMercenary,
            IsHiddenInEncyclopedia: isHidden,
            UpgradeRequiresItemCategory: upgradeRequires,
            SkillTemplateId: skillTemplateId,
            InlineSkills: inlineSkills,
            InlineEquipmentRosters: inlineRosters,
            EquipmentSetReferences: equipmentSetRefs,
            SharedDirectEquipmentSlots: sharedDirectSlots,
            UpgradeTargetIds: upgradeTargets);
    }

    private static List<TroopEquipmentSlot> ParseEquipmentSlots(XElement parent, bool isSharedAcrossRosters)
    {
        var slots = new List<TroopEquipmentSlot>();
        foreach (var eqEl in parent.Elements().Where(c =>
                     string.Equals(c.Name.LocalName, "equipment", StringComparison.OrdinalIgnoreCase)))
        {
            var slotName = XmlParsingHelpers.GetAttributeValue(eqEl, "slot");
            var itemId = XmlParsingHelpers.StripReferencePrefix(
                XmlParsingHelpers.GetAttributeValue(eqEl, "id"),
                "Item");
            if (!string.IsNullOrWhiteSpace(slotName) && !string.IsNullOrWhiteSpace(itemId))
            {
                slots.Add(new TroopEquipmentSlot(slotName, itemId, isSharedAcrossRosters));
            }
        }

        return slots;
    }

    private static string? NormalizeFormationGroup(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Trim() switch
        {
            var s when s.Equals("Infantry", StringComparison.OrdinalIgnoreCase) => "Infantry",
            var s when s.Equals("Ranged", StringComparison.OrdinalIgnoreCase) => "Ranged",
            var s when s.Equals("Cavalry", StringComparison.OrdinalIgnoreCase) => "Cavalry",
            var s when s.Equals("HorseArcher", StringComparison.OrdinalIgnoreCase) => "HorseArcher",
            var s when s.Equals("Skirmisher", StringComparison.OrdinalIgnoreCase) => "Skirmisher",
            var s when s.Equals("HeavyInfantry", StringComparison.OrdinalIgnoreCase) => "HeavyInfantry",
            var s when s.Equals("LightCavalry", StringComparison.OrdinalIgnoreCase) => "LightCavalry",
            var s when s.Equals("HeavyCavalry", StringComparison.OrdinalIgnoreCase) => "HeavyCavalry",
            var s => s
        };
    }

    private static string ResolveGameScope(string moduleId, bool isObsoleteFile)
    {
        if (isObsoleteFile)
        {
            return "Obsolete";
        }

        if (string.Equals(moduleId, "StoryMode", StringComparison.OrdinalIgnoreCase))
        {
            return "StoryMode";
        }

        if (string.Equals(moduleId, "CustomBattle", StringComparison.OrdinalIgnoreCase))
        {
            return "CustomBattle";
        }

        return "Singleplayer";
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
