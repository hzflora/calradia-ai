namespace CalradiaAI.GameData.Models;

public sealed record TroopDefinition(
    string StringId,
    string SourceModule,
    string SourceFile,
    string GameScope,
    string RawName,
    string? LocalizationKey,
    string FallbackNameEn,
    string? CultureId,
    string? Occupation,
    string? DefaultFormationGroup,
    TroopKind TroopKind,
    TroopRole TroopRole,
    string? ClassificationNote,
    int? Level,
    int? DerivedBaseTier,
    bool IsHero,
    bool IsTemplate,
    bool IsBasicTroop,
    bool IsFemale,
    bool IsObsolete,
    bool IsMercenary,
    bool IsHiddenInEncyclopedia,
    string? UpgradeRequiresItemCategory,
    TroopCapabilities Capabilities,
    TroopSkills Skills,
    IReadOnlyList<TroopEquipmentSet> EquipmentSets,
    IReadOnlyList<TroopUpgradeTarget> UpgradeTargets);

public sealed record TroopCapabilities(
    bool HasMount,
    string? MountKind,
    bool HasBow,
    bool HasCrossbow,
    bool HasShield,
    bool HasPolearm,
    bool HasTwoHandedWeapon,
    bool HasThrowingWeapon,
    int BattleRosterCount);

public sealed record TroopSkills(
    string? SkillTemplateId,
    IReadOnlyDictionary<string, int> TemplateValues,
    IReadOnlyDictionary<string, int> InlineValues,
    IReadOnlyDictionary<string, int> MergedValues);

public sealed record TroopEquipmentSet(
    int RosterIndex,
    EquipmentCategory Category,
    string? ReferencedEquipmentSetId,
    IReadOnlyList<TroopEquipmentSlot> Slots);

public sealed record TroopEquipmentSlot(
    string SlotName,
    string ItemId,
    bool IsSharedAcrossRosters);

public sealed record TroopUpgradeTarget(
    string TargetTroopId,
    string? RequiredItemCategory);
