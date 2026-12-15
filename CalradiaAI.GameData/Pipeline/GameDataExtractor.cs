using CalradiaAI.GameData.Classification;
using CalradiaAI.GameData.Discovery;
using CalradiaAI.GameData.Extraction;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Storage;
using CalradiaAI.GameData.Validation;

namespace CalradiaAI.GameData.Pipeline;

public static class GameDataExtractor
{
    public static ExtractionResult Extract(ExtractionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var diagnostics = new List<DataDiagnostic>();
        var installation = GameInstallationDiscovery.Discover(
            options.GameDirectory,
            options.IncludeCustomBattle,
            diagnostics);

        if (installation is null || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new ExtractionResult(false, null, null, diagnostics);
        }

        if (!options.AllowUnsupportedGameVersion &&
            !string.Equals(installation.GameVersion, options.ExpectedGameVersion, StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new DataDiagnostic(
                DiagnosticSeverity.Error,
                "UnsupportedGameVersion",
                $"Detected Bannerlord version '{installation.GameVersion}' does not match supported version '{options.ExpectedGameVersion}'."));
            return new ExtractionResult(false, null, null, diagnostics);
        }

        var parsedFilesByModule = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in installation.Modules)
        {
            parsedFilesByModule[module.ModuleId] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                module.SubModuleXmlPath
            };
        }

        var trStrings = LocalizationExtractor.ExtractTurkishStrings(installation.Modules, parsedFilesByModule, diagnostics);
        var cultures = CultureExtractor.Extract(installation.Modules, parsedFilesByModule, diagnostics);
        var items = ItemExtractor.Extract(installation.Modules, parsedFilesByModule, diagnostics);
        var equipmentRosters = EquipmentRosterExtractor.Extract(installation.Modules, parsedFilesByModule, diagnostics);
        var skillSets = SkillSetExtractor.Extract(installation.Modules, parsedFilesByModule, diagnostics);
        var rawCharacters = CharacterExtractor.Extract(installation.Modules, parsedFilesByModule, diagnostics);

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new ExtractionResult(false, null, null, diagnostics);
        }

        var troops = new List<TroopDefinition>(rawCharacters.Count);
        var localizations = new List<TroopLocalization>(rawCharacters.Count * 2);
        var activeTrKeysTotal = 0;
        var activeTrKeysResolved = 0;

        foreach (var raw in rawCharacters.Values.OrderBy(c => c.StringId, StringComparer.Ordinal))
        {
            var skills = BuildTroopSkills(raw, skillSets);
            var classification = TroopClassifier.Classify(raw, items, equipmentRosters, diagnostics);
            var derivedBaseTier = TierCalculator.CalculateDerivedBaseTier(raw.Level, raw.IsHero);

            var upgradeTargets = raw.UpgradeTargetIds
                .Select(targetId =>
                {
                    rawCharacters.TryGetValue(targetId, out var targetRaw);
                    return new TroopUpgradeTarget(targetId, targetRaw?.UpgradeRequiresItemCategory);
                })
                .ToList();

            var troop = new TroopDefinition(
                StringId: raw.StringId,
                SourceModule: raw.SourceModule,
                SourceFile: raw.SourceFile,
                GameScope: raw.GameScope,
                RawName: raw.RawName,
                LocalizationKey: raw.LocalizationKey,
                FallbackNameEn: raw.FallbackNameEn,
                CultureId: raw.CultureId,
                Occupation: raw.Occupation,
                DefaultFormationGroup: raw.DefaultFormationGroup,
                TroopKind: classification.TroopKind,
                TroopRole: classification.TroopRole,
                ClassificationNote: classification.ClassificationNote,
                Level: raw.Level,
                DerivedBaseTier: derivedBaseTier,
                IsHero: raw.IsHero,
                IsTemplate: raw.IsTemplate,
                IsBasicTroop: raw.IsBasicTroop,
                IsFemale: raw.IsFemale,
                IsObsolete: raw.IsObsolete,
                IsMercenary: raw.IsMercenary,
                IsHiddenInEncyclopedia: raw.IsHiddenInEncyclopedia,
                UpgradeRequiresItemCategory: raw.UpgradeRequiresItemCategory,
                Capabilities: classification.Capabilities,
                Skills: skills,
                EquipmentSets: classification.ResolvedEquipmentSets,
                UpgradeTargets: upgradeTargets);

            troops.Add(troop);

            if (!string.IsNullOrEmpty(raw.FallbackNameEn))
            {
                localizations.Add(new TroopLocalization(
                    StringId: raw.StringId,
                    LocalizationKey: raw.LocalizationKey,
                    LanguageCode: "en",
                    DisplayName: raw.FallbackNameEn,
                    SourceModule: raw.SourceModule));
            }

            if (raw.LocalizationKey is not null)
            {
                var isActive = !raw.IsObsolete;
                if (isActive)
                {
                    activeTrKeysTotal++;
                }

                if (trStrings.TryGetValue(raw.LocalizationKey, out var trEntry))
                {
                    if (isActive)
                    {
                        activeTrKeysResolved++;
                    }

                    localizations.Add(new TroopLocalization(
                        StringId: raw.StringId,
                        LocalizationKey: raw.LocalizationKey,
                        LanguageCode: "tr",
                        DisplayName: trEntry.Text,
                        SourceModule: trEntry.SourceModule));
                }
                else if (isActive)
                {
                    diagnostics.Add(new DataDiagnostic(
                        DiagnosticSeverity.Warning,
                        "MissingTurkishLocalization",
                        $"Active character '{raw.StringId}' localization key '{raw.LocalizationKey}' was not found in Turkish language files.",
                        raw.SourceModule,
                        raw.SourceFile,
                        raw.StringId));
                }
            }
        }

        var validationSummary = DatasetValidator.ValidateReferences(
            rawCharacters,
            troops,
            cultures,
            items,
            equipmentRosters,
            skillSets,
            diagnostics);

        var moduleInfos = installation.Modules
            .Select(m =>
            {
                var files = parsedFilesByModule.TryGetValue(m.ModuleId, out var set)
                    ? (IEnumerable<string>)set
                    : Array.Empty<string>();
                var fileList = files.ToList();
                var hash = ContentHasher.ComputeFilesHash(m.ModuleDirectory, fileList);
                return new SourceModuleInfo(
                    ModuleId: m.ModuleId,
                    FolderName: m.FolderName,
                    Version: m.Version,
                    ModuleType: m.ModuleType,
                    ModuleCategory: m.ModuleCategory,
                    ContentHashSha256: hash,
                    ParsedXmlFileCount: fileList.Count);
            })
            .ToList();

        var datasetHash = ContentHasher.ComputeDatasetHash(
            GameDataSchema.CurrentVersion,
            installation.GameVersion,
            options.IncludeCustomBattle,
            moduleInfos);

        var activeSpTroops = troops
            .Where(t => !t.IsObsolete && !string.Equals(t.GameScope, "CustomBattle", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var activeCombatTroops = activeSpTroops
            .Where(t => t.TroopKind == TroopKind.CombatTroop)
            .ToList();

        var roleDistribution = activeCombatTroops
            .GroupBy(t => t.TroopRole.ToString(), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var stats = new ExtractionStatistics(
            TotalCharacters: troops.Count,
            ActiveSingleplayerCharacters: activeSpTroops.Count,
            ObsoleteCharacters: troops.Count(t => t.IsObsolete),
            CustomBattleCharacters: troops.Count(t => string.Equals(t.GameScope, "CustomBattle", StringComparison.OrdinalIgnoreCase)),
            ActiveCombatTroops: activeCombatTroops.Count,
            ActiveHeroes: activeSpTroops.Count(t => t.TroopKind == TroopKind.Hero),
            ActiveTemplates: activeSpTroops.Count(t => t.TroopKind == TroopKind.Template),
            ActiveNonCombatCharacters: activeSpTroops.Count(t => t.TroopKind == TroopKind.NonCombat),
            CultureCount: cultures.Count,
            ItemCount: items.Count,
            EquipmentRosterCount: equipmentRosters.Count,
            SkillSetCount: skillSets.Count,
            LocalizationEntryCount: localizations.Count,
            ActiveTurkishKeysTotal: activeTrKeysTotal,
            ActiveTurkishKeysResolved: activeTrKeysResolved,
            UnresolvedActiveCombatCultureRefs: validationSummary.UnresolvedActiveCombatCultureRefs,
            UnresolvedActiveCombatUpgradeRefs: validationSummary.UnresolvedActiveCombatUpgradeRefs,
            UnresolvedActiveCombatItemRefs: validationSummary.UnresolvedActiveCombatItemRefs,
            UnresolvedEquipmentSetRefs: validationSummary.UnresolvedEquipmentSetRefs,
            CombatRoleDistribution: roleDistribution);

        var manifest = new GameDataManifest(
            SchemaVersion: GameDataSchema.CurrentVersion,
            GameVersion: installation.GameVersion,
            CompileChangeset: installation.CompileChangeset,
            GeneratedAtUtc: options.GeneratedAtUtcOverride ?? DateTimeOffset.UtcNow,
            ContentHashSha256: datasetHash,
            IncludesCustomBattle: options.IncludeCustomBattle,
            Modules: moduleInfos,
            Statistics: stats,
            Diagnostics: diagnostics);

        var dataset = new GameDataDataset(
            Manifest: manifest,
            Cultures: cultures.Values.OrderBy(c => c.StringId, StringComparer.Ordinal).ToList(),
            Items: items.Values.OrderBy(i => i.StringId, StringComparer.Ordinal).ToList(),
            EquipmentRosters: equipmentRosters.Values.OrderBy(r => r.StringId, StringComparer.Ordinal).ToList(),
            SkillSets: skillSets.Values.OrderBy(s => s.StringId, StringComparer.Ordinal).ToList(),
            Troops: troops,
            Localizations: localizations
                .OrderBy(l => l.StringId, StringComparer.Ordinal)
                .ThenBy(l => l.LanguageCode, StringComparer.Ordinal)
                .ToList());

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new ExtractionResult(false, dataset, null, diagnostics);
        }

        string? outputFilePath = null;
        if (options.WriteOutput)
        {
            var outputDirectory = string.IsNullOrWhiteSpace(options.OutputDirectoryOverride)
                ? GameDataStore.GetDefaultOutputDirectory(installation.GameVersion)
                : options.OutputDirectoryOverride!;

            try
            {
                outputFilePath = GameDataStore.SaveAtomic(dataset, outputDirectory);
            }
            catch (Exception ex)
            {
                diagnostics.Add(new DataDiagnostic(
                    DiagnosticSeverity.Error,
                    "OutputWriteFailed",
                    $"Failed to write dataset atomically to '{outputDirectory}': {ex.Message}"));
                return new ExtractionResult(false, dataset, null, diagnostics);
            }
        }

        return new ExtractionResult(true, dataset, outputFilePath, diagnostics);
    }

    private static TroopSkills BuildTroopSkills(
        RawCharacterRecord raw,
        IReadOnlyDictionary<string, SkillSetDefinition> skillSets)
    {
        var templateValues = new Dictionary<string, int>(StringComparer.Ordinal);
        var merged = new Dictionary<string, int>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(raw.SkillTemplateId) &&
            skillSets.TryGetValue(raw.SkillTemplateId, out var skillSet))
        {
            foreach (var kv in skillSet.Skills.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                templateValues[kv.Key] = kv.Value;
                merged[kv.Key] = kv.Value;
            }
        }

        var inlineValues = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var kv in raw.InlineSkills.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            inlineValues[kv.Key] = kv.Value;
            merged[kv.Key] = kv.Value;
        }

        return new TroopSkills(raw.SkillTemplateId, templateValues, inlineValues, merged);
    }
}
