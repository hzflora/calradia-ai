namespace CalradiaAI.GameData.Models;

public sealed record GameDataDataset(
    GameDataManifest Manifest,
    IReadOnlyList<CultureDefinition> Cultures,
    IReadOnlyList<ItemDefinition> Items,
    IReadOnlyList<EquipmentRosterDefinition> EquipmentRosters,
    IReadOnlyList<SkillSetDefinition> SkillSets,
    IReadOnlyList<TroopDefinition> Troops,
    IReadOnlyList<TroopLocalization> Localizations)
{
    public TroopDefinition? FindTroop(string stringId) =>
        Troops.FirstOrDefault(t => string.Equals(t.StringId, stringId, StringComparison.Ordinal));

    public string? GetLocalizedTroopName(string stringId, string preferredLanguage = "tr")
    {
        var preferred = Localizations.FirstOrDefault(l =>
            string.Equals(l.StringId, stringId, StringComparison.Ordinal) &&
            string.Equals(l.LanguageCode, preferredLanguage, StringComparison.OrdinalIgnoreCase));

        if (preferred is not null)
        {
            return preferred.DisplayName;
        }

        var english = Localizations.FirstOrDefault(l =>
            string.Equals(l.StringId, stringId, StringComparison.Ordinal) &&
            string.Equals(l.LanguageCode, "en", StringComparison.OrdinalIgnoreCase));

        return english?.DisplayName ?? FindTroop(stringId)?.FallbackNameEn;
    }
}
