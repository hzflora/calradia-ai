namespace CalradiaAI.GameData.Models;

public sealed record TroopLocalization(
    string StringId,
    string? LocalizationKey,
    string LanguageCode,
    string DisplayName,
    string SourceModule);

public sealed record CultureDefinition(
    string StringId,
    string SourceModule,
    string SourceFile,
    string RawName,
    string? LocalizationKey,
    string FallbackNameEn,
    bool? IsMainCulture,
    bool? IsBandit,
    string? BasicTroopId,
    string? EliteBasicTroopId,
    string? MeleeMilitiaTroopId,
    string? RangedMilitiaTroopId);

public sealed record ItemPieceReference(
    string PieceId,
    string? PieceType,
    int? ScaleFactor);

public sealed record ItemDefinition(
    string StringId,
    string SourceModule,
    string SourceFile,
    string ElementKind,
    string RawName,
    string? LocalizationKey,
    string FallbackNameEn,
    string? ItemType,
    string? Subtype,
    string? ItemCategory,
    string? CraftingTemplate,
    string? WeaponClass,
    string? MountMonster,
    string? CultureId,
    int? HeadArmor,
    int? BodyArmor,
    int? LegArmor,
    int? ArmArmor,
    double? Weight,
    IReadOnlyList<ItemPieceReference> CraftedPieces);

public sealed record EquipmentRosterVariant(
    int VariantIndex,
    EquipmentCategory Category,
    IReadOnlyList<TroopEquipmentSlot> Slots);

public sealed record EquipmentRosterDefinition(
    string StringId,
    string SourceModule,
    string SourceFile,
    string? CultureId,
    IReadOnlyList<EquipmentRosterVariant> Variants);

public sealed record SkillSetDefinition(
    string StringId,
    string SourceModule,
    string SourceFile,
    IReadOnlyDictionary<string, int> Skills);
