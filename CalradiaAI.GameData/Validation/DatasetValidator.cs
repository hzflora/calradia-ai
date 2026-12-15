using CalradiaAI.GameData.Extraction;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Validation;

public sealed record ValidationSummary(
    int UnresolvedActiveCombatCultureRefs,
    int UnresolvedActiveCombatUpgradeRefs,
    int UnresolvedActiveCombatItemRefs,
    int UnresolvedEquipmentSetRefs);

public static class DatasetValidator
{
    public static ValidationSummary ValidateReferences(
        IReadOnlyDictionary<string, RawCharacterRecord> rawCharacters,
        IReadOnlyList<TroopDefinition> troops,
        IReadOnlyDictionary<string, CultureDefinition> cultures,
        IReadOnlyDictionary<string, ItemDefinition> items,
        IReadOnlyDictionary<string, EquipmentRosterDefinition> equipmentRosters,
        IReadOnlyDictionary<string, SkillSetDefinition> skillSets,
        List<DataDiagnostic> diagnostics)
    {
        var unresolvedActiveCombatCulture = 0;
        var unresolvedActiveCombatUpgrade = 0;
        var unresolvedActiveCombatItem = 0;
        var unresolvedEquipmentSet = 0;

        foreach (var troop in troops)
        {
            var isActiveCombat = troop.TroopKind == TroopKind.CombatTroop && !troop.IsObsolete;
            var raw = rawCharacters[troop.StringId];

            if (!string.IsNullOrWhiteSpace(troop.CultureId) && !cultures.ContainsKey(troop.CultureId))
            {
                if (isActiveCombat)
                {
                    unresolvedActiveCombatCulture++;
                }

                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "UnresolvedCultureReference",
                    $"Character '{troop.StringId}' references missing Culture '{troop.CultureId}'.",
                    troop.SourceModule,
                    troop.SourceFile,
                    troop.StringId));
            }

            if (!string.IsNullOrWhiteSpace(raw.SkillTemplateId) && !skillSets.ContainsKey(raw.SkillTemplateId))
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "UnresolvedSkillSetReference",
                    $"Character '{troop.StringId}' references missing SkillSet '{raw.SkillTemplateId}'.",
                    troop.SourceModule,
                    troop.SourceFile,
                    troop.StringId));
            }

            foreach (var target in troop.UpgradeTargets)
            {
                if (!rawCharacters.ContainsKey(target.TargetTroopId))
                {
                    if (isActiveCombat)
                    {
                        unresolvedActiveCombatUpgrade++;
                    }

                    diagnostics.Add(new DataDiagnostic(
                        DiagnosticSeverity.Warning,
                        "UnresolvedUpgradeTargetReference",
                        $"Character '{troop.StringId}' references missing upgrade target '{target.TargetTroopId}'.",
                        troop.SourceModule,
                        troop.SourceFile,
                        troop.StringId));
                }
            }

            foreach (var setRef in raw.EquipmentSetReferences)
            {
                if (!equipmentRosters.ContainsKey(setRef.EquipmentSetId))
                {
                    unresolvedEquipmentSet++;
                    diagnostics.Add(new DataDiagnostic(
                        DiagnosticSeverity.Warning,
                        "UnresolvedEquipmentSetReference",
                        $"Character '{troop.StringId}' references missing EquipmentRoster '{setRef.EquipmentSetId}'.",
                        troop.SourceModule,
                        troop.SourceFile,
                        troop.StringId));
                }
            }

            var seenMissingItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var set in troop.EquipmentSets)
            {
                foreach (var slot in set.Slots)
                {
                    if (!items.ContainsKey(slot.ItemId) && seenMissingItems.Add(slot.ItemId))
                    {
                        if (isActiveCombat)
                        {
                            unresolvedActiveCombatItem++;
                        }

                        diagnostics.Add(new DataDiagnostic(
                            DiagnosticSeverity.Warning,
                            "UnresolvedItemReference",
                            $"Character '{troop.StringId}' references missing Item '{slot.ItemId}' in slot '{slot.SlotName}'.",
                            troop.SourceModule,
                            troop.SourceFile,
                            troop.StringId));
                    }
                }
            }
        }

        // Validate culture troop-root pointers as non-fatal warnings
        foreach (var culture in cultures.Values)
        {
            CheckCultureTroopRef(culture, "basic_troop", culture.BasicTroopId, rawCharacters, diagnostics);
            CheckCultureTroopRef(culture, "elite_basic_troop", culture.EliteBasicTroopId, rawCharacters, diagnostics);
            CheckCultureTroopRef(culture, "melee_militia_troop", culture.MeleeMilitiaTroopId, rawCharacters, diagnostics);
            CheckCultureTroopRef(culture, "ranged_militia_troop", culture.RangedMilitiaTroopId, rawCharacters, diagnostics);
        }

        return new ValidationSummary(
            UnresolvedActiveCombatCultureRefs: unresolvedActiveCombatCulture,
            UnresolvedActiveCombatUpgradeRefs: unresolvedActiveCombatUpgrade,
            UnresolvedActiveCombatItemRefs: unresolvedActiveCombatItem,
            UnresolvedEquipmentSetRefs: unresolvedEquipmentSet);
    }

    public static void ValidateLoadedDataset(GameDataDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        if (dataset.Manifest is null)
        {
            throw new InvalidDataException("Dataset manifest is missing.");
        }

        if (dataset.Manifest.SchemaVersion != GameDataSchema.CurrentVersion)
        {
            throw new InvalidDataException(
                $"Unsupported GameData schema version {dataset.Manifest.SchemaVersion}; expected {GameDataSchema.CurrentVersion}.");
        }

        if (string.IsNullOrWhiteSpace(dataset.Manifest.GameVersion))
        {
            throw new InvalidDataException("Dataset manifest GameVersion is missing.");
        }

        if (string.IsNullOrWhiteSpace(dataset.Manifest.ContentHashSha256))
        {
            throw new InvalidDataException("Dataset manifest ContentHashSha256 is missing.");
        }

        if (dataset.Troops is null || dataset.Cultures is null || dataset.Items is null || dataset.Localizations is null)
        {
            throw new InvalidDataException("Dataset collections are incomplete.");
        }
    }

    private static void CheckCultureTroopRef(
        CultureDefinition culture,
        string attrName,
        string? targetId,
        IReadOnlyDictionary<string, RawCharacterRecord> rawCharacters,
        List<DataDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(targetId) && !rawCharacters.ContainsKey(targetId))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "UnresolvedCultureTroopPointer",
                $"Culture '{culture.StringId}' attribute '{attrName}' references missing NPCCharacter '{targetId}'.",
                culture.SourceModule,
                culture.SourceFile,
                culture.StringId));
        }
    }
}
