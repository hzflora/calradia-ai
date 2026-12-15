using CalradiaAI.GameData.Extraction;
using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Classification;

public sealed record TroopClassificationOutcome(
    TroopKind TroopKind,
    TroopRole TroopRole,
    string? ClassificationNote,
    TroopCapabilities Capabilities,
    IReadOnlyList<TroopEquipmentSet> ResolvedEquipmentSets);

public static class TroopClassifier
{
    private static readonly HashSet<string> CombatOccupations = new(StringComparer.OrdinalIgnoreCase)
    {
        "Soldier",
        "Mercenary",
        "Bandit",
        "CaravanGuard",
        "Guard",
        "PrisonGuard",
        "Outlaw",
        "Gangster"
    };

    private static readonly HashSet<string> ThrowingCraftTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Javelin",
        "ThrowingAxe",
        "ThrowingKnife"
    };

    private static readonly HashSet<string> ThrowingWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Javelin",
        "ThrowingAxe",
        "ThrowingKnife",
        "Stone",
        "Boulder",
        "Sling"
    };

    private static readonly HashSet<string> PolearmCraftTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "TwoHandedPolearm",
        "Pike"
    };

    private static readonly HashSet<string> TwoHandedCraftTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "TwoHandedSword",
        "TwoHandedAxe",
        "TwoHandedMace"
    };

    private static readonly HashSet<string> TwoHandedWeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TwoHandedSword",
        "TwoHandedAxe",
        "TwoHandedMace"
    };

    public static TroopKind DetermineKind(RawCharacterRecord character)
    {
        if (character.IsObsolete)
        {
            return TroopKind.Obsolete;
        }

        if (character.IsHero)
        {
            return TroopKind.Hero;
        }

        if (character.IsTemplate)
        {
            return TroopKind.Template;
        }

        if (!string.IsNullOrWhiteSpace(character.Occupation) &&
            CombatOccupations.Contains(character.Occupation))
        {
            return TroopKind.CombatTroop;
        }

        return TroopKind.NonCombat;
    }

    public static TroopClassificationOutcome Classify(
        RawCharacterRecord character,
        IReadOnlyDictionary<string, ItemDefinition> items,
        IReadOnlyDictionary<string, EquipmentRosterDefinition> equipmentRosters,
        List<DataDiagnostic> diagnostics)
    {
        var kind = DetermineKind(character);
        var resolvedSets = ResolveEquipmentSets(character, equipmentRosters);
        var battleSets = resolvedSets.Where(s => s.Category == EquipmentCategory.Battle).ToList();

        var rosterFlags = battleSets.Select(s => InspectRoster(s, items)).ToList();

        var hasAnyMount = rosterFlags.Any(r => r.HasMount);
        var mountKind = rosterFlags.Select(r => r.MountKind).FirstOrDefault(m => m is not null);
        var capabilities = new TroopCapabilities(
            HasMount: hasAnyMount,
            MountKind: mountKind,
            HasBow: rosterFlags.Any(r => r.HasBow),
            HasCrossbow: rosterFlags.Any(r => r.HasCrossbow),
            HasShield: rosterFlags.Any(r => r.HasShield),
            HasPolearm: rosterFlags.Any(r => r.HasPolearm),
            HasTwoHandedWeapon: rosterFlags.Any(r => r.HasTwoHandedWeapon),
            HasThrowingWeapon: rosterFlags.Any(r => r.HasThrowingWeapon),
            BattleRosterCount: battleSets.Count);

        if (kind == TroopKind.Hero)
        {
            return new TroopClassificationOutcome(kind, TroopRole.Special, null, capabilities, resolvedSets);
        }

        if (kind != TroopKind.CombatTroop)
        {
            return new TroopClassificationOutcome(kind, TroopRole.Unknown, null, capabilities, resolvedSets);
        }

        // CombatTroop deterministic classification
        if (battleSets.Count == 0)
        {
            var note = $"Combat troop has no battle equipment rosters (default_group='{character.DefaultFormationGroup ?? "(none)"}', occupation='{character.Occupation ?? "(none)"}').";
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "CombatTroopMissingBattleRoster",
                note,
                character.SourceModule,
                character.SourceFile,
                character.StringId));
            return new TroopClassificationOutcome(kind, TroopRole.Unknown, note, capabilities, resolvedSets);
        }

        var rTotal = rosterFlags.Count;
        var rMount = rosterFlags.Count(r => r.HasMount);
        var rBow = rosterFlags.Count(r => r.HasBow);
        var rCrossbow = rosterFlags.Count(r => r.HasCrossbow);
        var rThrow = rosterFlags.Count(r => r.HasThrowingWeapon);

        var allMount = rMount == rTotal;
        var someMount = rMount > 0 && rMount < rTotal;
        var allBow = rBow == rTotal;
        var someBow = rBow > 0 && rBow < rTotal;
        var allCrossbow = rCrossbow == rTotal;
        var someCrossbow = rCrossbow > 0 && rCrossbow < rTotal;

        if (someMount || someBow || someCrossbow || (rBow > 0 && rCrossbow > 0))
        {
            var note = $"Mixed battle rosters ({rTotal}): mount={rMount}, bow={rBow}, crossbow={rCrossbow}, throwing={rThrow}, default_group='{character.DefaultFormationGroup ?? "(none)"}'.";
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "AmbiguousMixedBattleRosters",
                note,
                character.SourceModule,
                character.SourceFile,
                character.StringId));
            return new TroopClassificationOutcome(kind, TroopRole.Unknown, note, capabilities, resolvedSets);
        }

        var grp = character.DefaultFormationGroup;

        if (allMount && allBow)
        {
            string? note = null;
            if (!string.Equals(grp, "HorseArcher", StringComparison.OrdinalIgnoreCase))
            {
                note = $"Equipped with mount and bow across all {rTotal} battle rosters while default_group='{grp ?? "(none)"}'.";
            }
            return new TroopClassificationOutcome(kind, TroopRole.HorseArcher, note, capabilities, resolvedSets);
        }

        if (allMount && allCrossbow)
        {
            var note = $"Mounted crossbowman ({rTotal} battle rosters with mount + crossbow; game default_group='{grp ?? "(none)"}').";
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Info,
                "MountedCrossbowmanDetected",
                note,
                character.SourceModule,
                character.SourceFile,
                character.StringId));
            return new TroopClassificationOutcome(kind, TroopRole.MountedCrossbowman, note, capabilities, resolvedSets);
        }

        if (allMount)
        {
            if (string.Equals(grp, "HorseArcher", StringComparison.OrdinalIgnoreCase))
            {
                var note = $"default_group='HorseArcher' but mounted without bow or crossbow (throwing={rThrow}/{rTotal}).";
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Warning,
                    "AmbiguousMountedSkirmisher",
                    note,
                    character.SourceModule,
                    character.SourceFile,
                    character.StringId));
                return new TroopClassificationOutcome(kind, TroopRole.Unknown, note, capabilities, resolvedSets);
            }

            string? noteCavalry = string.Equals(mountKind, "Camel", StringComparison.OrdinalIgnoreCase)
                ? "Mounted on camel."
                : null;
            if (!string.Equals(grp, "Cavalry", StringComparison.OrdinalIgnoreCase))
            {
                noteCavalry = $"Mounted melee/skirmisher with default_group='{grp ?? "(none)"}'.";
            }
            return new TroopClassificationOutcome(kind, TroopRole.Cavalry, noteCavalry, capabilities, resolvedSets);
        }

        if (allBow)
        {
            string? note = !string.Equals(grp, "Ranged", StringComparison.OrdinalIgnoreCase)
                ? $"Foot archer with default_group='{grp ?? "(none)"}'."
                : null;
            return new TroopClassificationOutcome(kind, TroopRole.Archer, note, capabilities, resolvedSets);
        }

        if (allCrossbow)
        {
            string? note = !string.Equals(grp, "Ranged", StringComparison.OrdinalIgnoreCase)
                ? $"Foot crossbowman with default_group='{grp ?? "(none)"}'."
                : null;
            return new TroopClassificationOutcome(kind, TroopRole.Crossbowman, note, capabilities, resolvedSets);
        }

        // Foot melee / throwing only
        if (string.Equals(grp, "Ranged", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(grp, "Cavalry", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(grp, "HorseArcher", StringComparison.OrdinalIgnoreCase))
        {
            var note = $"default_group='{grp}' conflicts with foot melee/throwing equipment (throwing={rThrow}/{rTotal}).";
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Warning,
                "FormationEquipmentMismatch",
                note,
                character.SourceModule,
                character.SourceFile,
                character.StringId));
            return new TroopClassificationOutcome(kind, TroopRole.Unknown, note, capabilities, resolvedSets);
        }

        return new TroopClassificationOutcome(kind, TroopRole.Infantry, null, capabilities, resolvedSets);
    }

    private static List<TroopEquipmentSet> ResolveEquipmentSets(
        RawCharacterRecord character,
        IReadOnlyDictionary<string, EquipmentRosterDefinition> equipmentRosters)
    {
        var resolved = new List<TroopEquipmentSet>();
        var nextIndex = 0;

        foreach (var inlineSet in character.InlineEquipmentRosters)
        {
            var mergedSlots = inlineSet.Category == EquipmentCategory.Battle
                ? MergeSharedSlots(inlineSet.Slots, character.SharedDirectEquipmentSlots)
                : inlineSet.Slots;

            resolved.Add(new TroopEquipmentSet(
                RosterIndex: nextIndex++,
                Category: inlineSet.Category,
                ReferencedEquipmentSetId: null,
                Slots: mergedSlots));
        }

        foreach (var setRef in character.EquipmentSetReferences)
        {
            if (equipmentRosters.TryGetValue(setRef.EquipmentSetId, out var rosterDef))
            {
                if (rosterDef.Variants.Count == 0)
                {
                    resolved.Add(new TroopEquipmentSet(
                        RosterIndex: nextIndex++,
                        Category: setRef.CategoryOverride ?? EquipmentCategory.Battle,
                        ReferencedEquipmentSetId: setRef.EquipmentSetId,
                        Slots: Array.Empty<TroopEquipmentSlot>()));
                    continue;
                }

                // Avoid duplicating multi-variant Civilian/Stealth templates inside every troop record;
                // full variants remain normalized in dataset.EquipmentRosters keyed by ReferencedEquipmentSetId.
                if (setRef.CategoryOverride is EquipmentCategory.Civilian or EquipmentCategory.Stealth)
                {
                    resolved.Add(new TroopEquipmentSet(
                        RosterIndex: nextIndex++,
                        Category: setRef.CategoryOverride.Value,
                        ReferencedEquipmentSetId: setRef.EquipmentSetId,
                        Slots: Array.Empty<TroopEquipmentSlot>()));
                    continue;
                }

                var hasBattleVariant = false;
                EquipmentCategory? nonBattleCategory = null;
                foreach (var variant in rosterDef.Variants)
                {
                    var effectiveCategory = setRef.CategoryOverride ?? variant.Category;
                    if (effectiveCategory == EquipmentCategory.Battle)
                    {
                        hasBattleVariant = true;
                        var mergedSlots = MergeSharedSlots(variant.Slots, character.SharedDirectEquipmentSlots);
                        resolved.Add(new TroopEquipmentSet(
                            RosterIndex: nextIndex++,
                            Category: EquipmentCategory.Battle,
                            ReferencedEquipmentSetId: setRef.EquipmentSetId,
                            Slots: mergedSlots));
                    }
                    else
                    {
                        nonBattleCategory ??= effectiveCategory;
                    }
                }

                if (!hasBattleVariant && nonBattleCategory.HasValue)
                {
                    resolved.Add(new TroopEquipmentSet(
                        RosterIndex: nextIndex++,
                        Category: nonBattleCategory.Value,
                        ReferencedEquipmentSetId: setRef.EquipmentSetId,
                        Slots: Array.Empty<TroopEquipmentSlot>()));
                }
            }
            else
            {
                // Preserve unresolved reference on the troop record for transparency & validation
                resolved.Add(new TroopEquipmentSet(
                    RosterIndex: nextIndex++,
                    Category: setRef.CategoryOverride ?? EquipmentCategory.Battle,
                    ReferencedEquipmentSetId: setRef.EquipmentSetId,
                    Slots: Array.Empty<TroopEquipmentSlot>()));
            }
        }

        // Edge case: character defines only shared direct slots with no roster wrapper
        if (resolved.Count == 0 && character.SharedDirectEquipmentSlots.Count > 0)
        {
            resolved.Add(new TroopEquipmentSet(
                RosterIndex: 0,
                Category: EquipmentCategory.Battle,
                ReferencedEquipmentSetId: null,
                Slots: character.SharedDirectEquipmentSlots));
        }

        return resolved;
    }

    private static IReadOnlyList<TroopEquipmentSlot> MergeSharedSlots(
        IReadOnlyList<TroopEquipmentSlot> rosterSlots,
        IReadOnlyList<TroopEquipmentSlot> sharedDirectSlots)
    {
        if (sharedDirectSlots.Count == 0)
        {
            return rosterSlots;
        }

        var existingSlotNames = new HashSet<string>(
            rosterSlots.Select(s => s.SlotName),
            StringComparer.OrdinalIgnoreCase);

        var merged = new List<TroopEquipmentSlot>(rosterSlots.Count + sharedDirectSlots.Count);
        merged.AddRange(rosterSlots);

        foreach (var shared in sharedDirectSlots)
        {
            if (!existingSlotNames.Contains(shared.SlotName))
            {
                merged.Add(shared);
            }
        }

        return merged;
    }

    private static RosterFlags InspectRoster(
        TroopEquipmentSet set,
        IReadOnlyDictionary<string, ItemDefinition> items)
    {
        var hasMount = false;
        string? mountKind = null;
        var hasBow = false;
        var hasCrossbow = false;
        var hasShield = false;
        var hasPolearm = false;
        var hasTwoHanded = false;
        var hasThrowing = false;

        foreach (var slot in set.Slots)
        {
            if (string.Equals(slot.SlotName, "Horse", StringComparison.OrdinalIgnoreCase))
            {
                hasMount = true;
                mountKind ??= "Horse";
            }

            if (!items.TryGetValue(slot.ItemId, out var item))
            {
                continue;
            }

            if (string.Equals(item.ItemType, "Horse", StringComparison.OrdinalIgnoreCase))
            {
                hasMount = true;
                if (!string.IsNullOrWhiteSpace(item.MountMonster) &&
                    item.MountMonster.Contains("camel", StringComparison.OrdinalIgnoreCase))
                {
                    mountKind = "Camel";
                }
                else
                {
                    mountKind ??= "Horse";
                }
            }

            if (string.Equals(item.ItemType, "Bow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.WeaponClass, "Bow", StringComparison.OrdinalIgnoreCase))
            {
                hasBow = true;
            }

            if (string.Equals(item.ItemType, "Crossbow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.WeaponClass, "Crossbow", StringComparison.OrdinalIgnoreCase))
            {
                hasCrossbow = true;
            }

            if (string.Equals(item.ItemType, "Shield", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.WeaponClass) &&
                 item.WeaponClass.EndsWith("Shield", StringComparison.OrdinalIgnoreCase)))
            {
                hasShield = true;
            }

            if (string.Equals(item.ItemType, "Polearm", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.WeaponClass) &&
                 item.WeaponClass.Contains("Polearm", StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(item.CraftingTemplate) &&
                 PolearmCraftTemplates.Contains(item.CraftingTemplate)))
            {
                hasPolearm = true;
            }

            if (string.Equals(item.ItemType, "TwoHandedWeapon", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.WeaponClass) &&
                 TwoHandedWeaponClasses.Contains(item.WeaponClass)) ||
                (!string.IsNullOrWhiteSpace(item.CraftingTemplate) &&
                 TwoHandedCraftTemplates.Contains(item.CraftingTemplate)))
            {
                hasTwoHanded = true;
            }

            if (string.Equals(item.ItemType, "Thrown", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.WeaponClass) &&
                 ThrowingWeaponClasses.Contains(item.WeaponClass)) ||
                (!string.IsNullOrWhiteSpace(item.CraftingTemplate) &&
                 ThrowingCraftTemplates.Contains(item.CraftingTemplate)))
            {
                hasThrowing = true;
            }
        }

        return new RosterFlags(hasMount, mountKind, hasBow, hasCrossbow, hasShield, hasPolearm, hasTwoHanded, hasThrowing);
    }

    private sealed record RosterFlags(
        bool HasMount,
        string? MountKind,
        bool HasBow,
        bool HasCrossbow,
        bool HasShield,
        bool HasPolearm,
        bool HasTwoHandedWeapon,
        bool HasThrowingWeapon);
}
