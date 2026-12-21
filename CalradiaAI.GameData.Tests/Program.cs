using System.Diagnostics;
using CalradiaAI.GameData.Classification;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Pipeline;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;

namespace CalradiaAI.GameData.Tests;

internal static class Program
{
    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("Tier formula matches verified Bannerlord v1.4.8.119303 boundaries", TestTierFormula),
            ("NPCCharacter parsing, TroopKind vs TroopRole separation, and MP/Community exclusion", TestCharacterParsingAndScopeFiltering),
            ("Localization resolution (TR, EN fallback, {=!}, and {@Plural} tag cleaning)", TestLocalizationResolution),
            ("Inline + SkillSet merging, cross-module SkillSet override, and absent vs explicit 0 skills", TestSkillMergingAndZeroSemantics),
            ("Shared direct Horse/HorseHarness slots and legacy/modern civilian & stealth exclusion", TestSharedMountAndEquipmentCategories),
            ("CraftedItem classification, shock/javelin/shield capabilities, mounted crossbowman, camel cavalry, and mixed rosters", TestClassificationAndCapabilities),
            ("Upgrade tree multi-branch resolution, upgrade_requires propagation, and cross-module edges", TestUpgradeTreeAndCrossModuleLinks),
            ("Duplicate StringId detection and unresolved reference diagnostics", TestDuplicatesAndUnresolvedReferenceDiagnostics),
            ("JSON serialization/deserialization round-trip and manifest hash determinism", TestSerializationAndHashDeterminism),
            ("Unsupported game version rejected with fatal diagnostic", TestUnsupportedGameVersionRejected),
            ("Failed extraction preserves previous valid dataset atomically", TestFailedExtractionPreservesPreviousDataset),
            ("CLI runner dry-run and output reporting", TestCliRunner),
            ("TroopRepository direct StringId lookup, case sensitivity, and immutability", TestRepositoryDirectLookupAndImmutability),
            ("TroopRepository TR/EN name lookup, fallback, and explicit ambiguity handling", TestRepositoryNameLookupAndAmbiguity),
            ("TroopRepository indexed filter queries (Kind, Role, Culture, Tier, Capabilities) and deterministic sorting", TestRepositoryIndexedFiltersAndSorting),
            ("UpgradeTreeService direct upgrades, multi-step/branching paths, shortest path, and requirement aggregation", TestUpgradeTreePathsAndRequirements),
            ("UpgradeTreeService cycle protection, missing/unresolved IDs, depth limits, and result limits", TestUpgradeTreeSafetyAndLimits),
            ("Live Bannerlord v1.4.8.119303 installation integration verification (read-only)", TestLiveInstallationWhenPresent),
            ("Live Bannerlord v1.4.8.119303 repository, upgrade tree, and timing verification (read-only)", TestLiveRepositoryAndUpgradeTreeWhenPresent)
        }
        .Concat(EntityResolutionAndUpgradeTests.GetTests())
        .ToArray();

        foreach (var (name, run) in tests)
        {
            run();
            Console.WriteLine($"PASS  {name}");
        }

        Console.WriteLine($"ALL {tests.Length} GAMEDATA TESTS PASSED");
        return 0;
    }

    private static void TestTierFormula()
    {
        Require(TierCalculator.CalculateDerivedBaseTier(null, isHero: true) == 0, "Hero with null level must be tier 0.");
        Require(TierCalculator.CalculateDerivedBaseTier(31, isHero: true) == 0, "Hero with level 31 must still be tier 0.");
        Require(TierCalculator.CalculateDerivedBaseTier(null, isHero: false) is null, "Non-hero with missing level must have null DerivedBaseTier.");
        Require(TierCalculator.CalculateDerivedBaseTier(1, isHero: false) == 0, "Level 1 must be tier 0.");
        Require(TierCalculator.CalculateDerivedBaseTier(4, isHero: false) == 0, "Level 4 must be tier 0.");
        Require(TierCalculator.CalculateDerivedBaseTier(5, isHero: false) == 0, "Level 5 must be tier 0.");
        Require(TierCalculator.CalculateDerivedBaseTier(6, isHero: false) == 1, "Level 6 must be tier 1.");
        Require(TierCalculator.CalculateDerivedBaseTier(10, isHero: false) == 1, "Level 10 must be tier 1.");
        Require(TierCalculator.CalculateDerivedBaseTier(11, isHero: false) == 2, "Level 11 must be tier 2.");
        Require(TierCalculator.CalculateDerivedBaseTier(16, isHero: false) == 3, "Level 16 must be tier 3.");
        Require(TierCalculator.CalculateDerivedBaseTier(21, isHero: false) == 4, "Level 21 must be tier 4.");
        Require(TierCalculator.CalculateDerivedBaseTier(26, isHero: false) == 5, "Level 26 must be tier 5.");
        Require(TierCalculator.CalculateDerivedBaseTier(31, isHero: false) == 6, "Level 31 must be tier 6.");
        Require(TierCalculator.CalculateDerivedBaseTier(45, isHero: false) == 6, "Level 45 must clamp at tier 6.");
    }

    private static void TestCharacterParsingAndScopeFiltering()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            WriteOutput: false));

        Require(result.Succeeded && result.Dataset is not null, "Synthetic extraction failed.");
        var ds = result.Dataset!;

        // Community mod & Multiplayer must be excluded
        Require(ds.FindTroop("mod_super_troop") is null, "Community mod troop should not be imported.");
        Require(ds.FindTroop("mp_dummy_troop") is null, "Multiplayer troop should not be imported.");
        Require(ds.Items.All(i => i.StringId != "mp_only_sword"), "Multiplayer item should not be imported.");

        // Hero vs Template vs NonCombat vs Obsolete separation
        var hero = ds.FindTroop("syn_hero_lord")!;
        Require(hero.TroopKind == TroopKind.Hero && hero.TroopRole == TroopRole.Special, "Hero must be TroopKind.Hero / TroopRole.Special.");
        Require(hero.Level is null && hero.DerivedBaseTier == 0, "Hero must keep Level=null and DerivedBaseTier=0.");

        var tpl = ds.FindTroop("syn_char_template")!;
        Require(tpl.TroopKind == TroopKind.Template && tpl.TroopRole == TroopRole.Unknown, "Template must not become a combat troop.");

        var tournament = ds.FindTroop("syn_tournament_tpl")!;
        Require(tournament.TroopKind == TroopKind.NonCombat && tournament.TroopRole == TroopRole.Unknown, "Missing-occupation tournament template must be NonCombat.");

        var obsolete = ds.FindTroop("syn_obsolete_unit")!;
        Require(obsolete.IsObsolete && obsolete.TroopKind == TroopKind.Obsolete, "Obsolete unit must be TroopKind.Obsolete.");

        var stats = ds.Manifest.Statistics;
        Require(stats.ActiveCombatTroops == 10, $"Expected 10 active combat troops, got {stats.ActiveCombatTroops}.");
        Require(stats.ActiveHeroes == 2, $"Expected 2 active heroes, got {stats.ActiveHeroes}.");
        Require(stats.ActiveTemplates == 1, $"Expected 1 active template, got {stats.ActiveTemplates}.");
        Require(stats.ActiveNonCombatCharacters == 1, $"Expected 1 active non-combat character, got {stats.ActiveNonCombatCharacters}.");
        Require(stats.ObsoleteCharacters == 1, $"Expected 1 obsolete character, got {stats.ObsoleteCharacters}.");
    }

    private static void TestLocalizationResolution()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        Require(result.Succeeded && result.Dataset is not null, "Extraction failed.");
        var ds = result.Dataset!;

        // Cleaned {@Plural} tag in Turkish
        Require(ds.GetLocalizedTroopName("syn_recruit", "tr") == "Sentetik Acemi",
            $"Expected cleaned TR name 'Sentetik Acemi', got '{ds.GetLocalizedTroopName("syn_recruit", "tr")}'.");
        Require(ds.GetLocalizedTroopName("syn_recruit", "en") == "Synthetic Recruit",
            "Expected EN fallback name 'Synthetic Recruit'.");

        // Cross-module TR localization from SandBox
        Require(ds.GetLocalizedTroopName("syn_steppe_bandit", "tr") == "Bozkır Akıncısı",
            "Expected SandBox TR localization 'Bozkır Akıncısı'.");

        // Non-localized {=!} entry has null LocalizationKey and falls back to EN text
        var tournament = ds.FindTroop("syn_tournament_tpl")!;
        Require(tournament.LocalizationKey is null && tournament.FallbackNameEn == "tournament_internal_set",
            "Explicit {=!} entry must have null LocalizationKey.");

        // Item {@Plural} cleaning
        var horse = ds.Items.Single(i => i.StringId == "syn_warhorse");
        Require(horse.FallbackNameEn == "Imperial Charger", $"Expected cleaned horse name, got '{horse.FallbackNameEn}'.");

        // Active TR coverage excludes obsolete missing TR key
        Require(ds.Manifest.Statistics.ActiveTurkishKeysTotal == 12 &&
                ds.Manifest.Statistics.ActiveTurkishKeysResolved == 12,
            $"Expected 12/12 active TR keys resolved, got {ds.Manifest.Statistics.ActiveTurkishKeysResolved}/{ds.Manifest.Statistics.ActiveTurkishKeysTotal}.");
    }

    private static void TestSkillMergingAndZeroSemantics()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var ds = result.Dataset!;

        var recruit = ds.FindTroop("syn_recruit")!;
        Require(recruit.Skills.SkillTemplateId == "syn_base_skills", "SkillTemplateId not preserved.");
        Require(recruit.Skills.MergedValues["Athletics"] == 40, "Template skill Athletics=40 not inherited.");
        Require(recruit.Skills.MergedValues["OneHanded"] == 65, "Inline skill OneHanded=65 must override template 50.");
        Require(recruit.Skills.MergedValues.TryGetValue("Riding", out var riding) && riding == 0,
            "Explicit inline Riding=0 must override template 25 and remain 0.");
        Require(!recruit.Skills.MergedValues.ContainsKey("Crossbow"),
            "Absent skill Crossbow must NOT be fabricated as 0.");

        // Cross-module SkillSet override (SandBox overrides SandBoxCore's syn_overridden_skills)
        var bandit = ds.FindTroop("syn_steppe_bandit")!;
        Require(bandit.Skills.MergedValues["Athletics"] == 85 && bandit.Skills.MergedValues["Riding"] == 75,
            "SandBox SkillSet override should apply over SandBoxCore.");
    }

    private static void TestSharedMountAndEquipmentCategories()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var ds = result.Dataset!;

        // Shared Horse/HorseHarness merged into ALL battle rosters, NOT civilian
        var cata = ds.FindTroop("syn_cataphract")!;
        var battleSets = cata.EquipmentSets.Where(s => s.Category == EquipmentCategory.Battle).ToList();
        var civilianSets = cata.EquipmentSets.Where(s => s.Category == EquipmentCategory.Civilian).ToList();
        Require(battleSets.Count == 2, $"Expected 2 battle rosters on syn_cataphract, got {battleSets.Count}.");
        Require(civilianSets.Count == 1, $"Expected 1 civilian roster on syn_cataphract, got {civilianSets.Count}.");
        Require(battleSets.All(b => b.Slots.Any(s => s.SlotName == "Horse" && s.ItemId == "syn_warhorse" && s.IsSharedAcrossRosters)),
            "Shared Horse slot must be merged into every battle roster.");
        Require(battleSets.All(b => b.Slots.Any(s => s.SlotName == "HorseHarness" && s.ItemId == "syn_harness" && s.IsSharedAcrossRosters)),
            "Shared HorseHarness slot must be merged into every battle roster.");
        Require(civilianSets.All(c => c.Slots.All(s => s.SlotName != "Horse")),
            "Shared battle Horse must NOT leak into civilian roster.");

        // Stealth bow on syn_recruit must NOT classify recruit as Archer
        var recruit = ds.FindTroop("syn_recruit")!;
        Require(recruit.TroopRole == TroopRole.Infantry && !recruit.Capabilities.HasBow,
            "Stealth EquipmentSet bow must not pollute battle capabilities or classification.");

        // Legacy civilian="true" roster on syn_mounted_crossbow must be excluded from battle classification
        var mxb = ds.FindTroop("syn_mounted_crossbow")!;
        Require(mxb.EquipmentSets.Count(s => s.Category == EquipmentCategory.Battle) == 1 &&
                mxb.EquipmentSets.Count(s => s.Category == EquipmentCategory.Civilian) == 1,
            "Legacy civilian='true' roster must be categorized as Civilian.");
    }

    private static void TestClassificationAndCapabilities()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var ds = result.Dataset!;

        var recruit = ds.FindTroop("syn_recruit")!;
        Require(recruit.TroopRole == TroopRole.Infantry &&
                recruit.Capabilities.HasShield &&
                recruit.Capabilities.HasThrowingWeapon &&
                !recruit.Capabilities.HasMount,
            "Recruit should be Infantry with Shield and Javelin (CraftedItem) capabilities.");

        var shock = ds.FindTroop("syn_shock_infantry")!;
        Require(shock.TroopRole == TroopRole.Infantry &&
                shock.DefaultFormationGroup == "Infantry" &&
                shock.Capabilities.HasTwoHandedWeapon,
            "Shock infantry with lowercase 'infantry' must normalize and detect CraftedItem TwoHandedAxe.");

        var archer = ds.FindTroop("syn_archer")!;
        Require(archer.TroopRole == TroopRole.Archer && archer.Capabilities.HasBow, "Archer classification failed.");

        var xbow = ds.FindTroop("syn_crossbowman")!;
        Require(xbow.TroopRole == TroopRole.Crossbowman && xbow.Capabilities.HasCrossbow, "Crossbowman classification failed.");

        var cata = ds.FindTroop("syn_cataphract")!;
        Require(cata.TroopRole == TroopRole.Cavalry &&
                cata.Capabilities.HasMount &&
                cata.Capabilities.MountKind == "Horse" &&
                cata.Capabilities.HasPolearm &&
                cata.Capabilities.HasShield,
            "Cataphract classification/capabilities failed.");

        var ha = ds.FindTroop("syn_horse_archer")!;
        Require(ha.TroopRole == TroopRole.HorseArcher && ha.Capabilities.HasMount && ha.Capabilities.HasBow,
            "HorseArcher classification failed.");

        var mxb = ds.FindTroop("syn_mounted_crossbow")!;
        Require(mxb.TroopRole == TroopRole.MountedCrossbowman && mxb.Capabilities.HasMount && mxb.Capabilities.HasCrossbow,
            "MountedCrossbowman classification failed.");

        var camel = ds.FindTroop("syn_camel_rider")!;
        Require(camel.TroopRole == TroopRole.Cavalry &&
                camel.Capabilities.HasMount &&
                camel.Capabilities.MountKind == "Camel",
            "Camel cavalry must classify as Cavalry with MountKind='Camel'.");

        var mixed = ds.FindTroop("syn_mixed_unit")!;
        Require(mixed.TroopRole == TroopRole.Unknown &&
                !string.IsNullOrWhiteSpace(mixed.ClassificationNote) &&
                result.Diagnostics.Any(d => d.Code == "AmbiguousMixedBattleRosters" && d.EntityId == "syn_mixed_unit"),
            "Mixed battle rosters must produce TroopRole.Unknown with diagnostic.");

        // Verify CraftedItem pieces preserved
        var sword = ds.Items.Single(i => i.StringId == "syn_sword");
        Require(sword.ElementKind == "CraftedItem" &&
                sword.CraftingTemplate == "OneHandedSword" &&
                sword.CraftedPieces.Count == 2,
            "CraftedItem template and piece references must be preserved.");
    }

    private static void TestUpgradeTreeAndCrossModuleLinks()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var ds = result.Dataset!;

        // 3-way branching support
        var recruit = ds.FindTroop("syn_recruit")!;
        Require(recruit.UpgradeTargets.Count == 3, $"Expected 3 upgrade targets, got {recruit.UpgradeTargets.Count}.");

        // Cross-module bandit -> SandBoxCore horse archer with war_horse requirement propagated
        var bandit = ds.FindTroop("syn_steppe_bandit")!;
        Require(bandit.UpgradeTargets.Count == 1 &&
                bandit.UpgradeTargets[0].TargetTroopId == "syn_horse_archer" &&
                bandit.UpgradeTargets[0].RequiredItemCategory == "war_horse",
            "Cross-module upgrade target must resolve target's upgrade_requires ('war_horse').");
    }

    private static void TestDuplicatesAndUnresolvedReferenceDiagnostics()
    {
        using var fixture = new SyntheticGameFixture();

        // Inject duplicate StringId + unresolved culture/skill/item/equipmentSet/upgrade refs in SandBox
        fixture.WriteFile("Modules/SandBox/ModuleData/bandits.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <NPCCharacter id="syn_recruit" default_group="Infantry" level="6" name="{=TR_DUP}Duplicate Recruit" occupation="Soldier" culture="Culture.missing_culture" skill_template="SkillSet.missing_skill_tpl">
                <upgrade_targets>
                  <upgrade_target id="NPCCharacter.missing_upgrade_target" />
                </upgrade_targets>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.missing_item_id" />
                  </EquipmentRoster>
                  <EquipmentSet id="missing_equip_set" />
                </Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);

        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        Require(result.Succeeded && result.Dataset is not null, "Non-fatal reference warnings should still succeed.");

        var codes = result.Diagnostics.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        Require(codes.Contains("DuplicateCharacterId"), "Missing DuplicateCharacterId diagnostic.");
        Require(codes.Contains("UnresolvedCultureReference"), "Missing UnresolvedCultureReference diagnostic.");
        Require(codes.Contains("UnresolvedSkillSetReference"), "Missing UnresolvedSkillSetReference diagnostic.");
        Require(codes.Contains("UnresolvedUpgradeTargetReference"), "Missing UnresolvedUpgradeTargetReference diagnostic.");
        Require(codes.Contains("UnresolvedItemReference"), "Missing UnresolvedItemReference diagnostic.");
        Require(codes.Contains("UnresolvedEquipmentSetReference"), "Missing UnresolvedEquipmentSetReference diagnostic.");
        Require(result.Dataset!.Manifest.Statistics.UnresolvedActiveCombatCultureRefs == 1, "Expected 1 unresolved combat culture ref.");
        Require(result.Dataset!.Manifest.Statistics.UnresolvedActiveCombatUpgradeRefs == 1, "Expected 1 unresolved combat upgrade ref.");
        Require(result.Dataset!.Manifest.Statistics.UnresolvedActiveCombatItemRefs == 1, "Expected 1 unresolved combat item ref.");
        Require(result.Dataset!.Manifest.Statistics.UnresolvedEquipmentSetRefs == 1, "Expected 1 unresolved equipment set ref.");
    }

    private static void TestSerializationAndHashDeterminism()
    {
        using var fixture = new SyntheticGameFixture();

        var t1 = new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 12, 16, 9, 30, 0, TimeSpan.Zero);

        var run1 = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            OutputDirectoryOverride: fixture.OutputDirectory,
            WriteOutput: true,
            GeneratedAtUtcOverride: t1));
        var run2 = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            OutputDirectoryOverride: fixture.OutputDirectory,
            WriteOutput: false,
            GeneratedAtUtcOverride: t2));

        Require(run1.Succeeded && run2.Succeeded && run1.Dataset is not null && run2.Dataset is not null, "Deterministic runs failed.");
        Require(run1.Dataset!.Manifest.ContentHashSha256 == run2.Dataset!.Manifest.ContentHashSha256,
            "ContentHashSha256 must be identical across runs with different GeneratedAtUtc.");
        Require(run1.OutputFilePath is not null && File.Exists(run1.OutputFilePath), "Expected output file on disk.");

        // Round-trip load
        var loaded = GameDataStore.Load(run1.OutputFilePath!);
        Require(loaded.Manifest.ContentHashSha256 == run1.Dataset.Manifest.ContentHashSha256, "Loaded hash mismatch.");
        Require(loaded.Troops.Count == run1.Dataset.Troops.Count, "Loaded troop count mismatch.");
        Require(loaded.FindTroop("syn_recruit")!.Skills.MergedValues["Riding"] == 0, "Zero skill lost during JSON round-trip.");
        Require(loaded.FindTroop("syn_hero_lord")!.Level is null, "Null Level lost during JSON round-trip.");

        // Modify source XML -> content hash MUST change
        var originalXml = File.ReadAllText(Path.Combine(fixture.RootDirectory, "Modules", "SandBox", "ModuleData", "bandits.xml"));
        fixture.WriteFile("Modules/SandBox/ModuleData/bandits.xml", originalXml + "\n<!-- hash-change -->");
        var run3 = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        Require(run3.Succeeded && run3.Dataset!.Manifest.ContentHashSha256 != run1.Dataset.Manifest.ContentHashSha256,
            "ContentHashSha256 must change when source XML changes.");
    }

    private static void TestUnsupportedGameVersionRejected()
    {
        using var fixture = new SyntheticGameFixture(nativeVersion: "v1.3.9", compileChangeset: "99999");
        var result = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            OutputDirectoryOverride: fixture.OutputDirectory,
            WriteOutput: true));

        Require(!result.Succeeded, "Unsupported version must fail extraction.");
        Require(result.Errors.Any(e => e.Code == "UnsupportedGameVersion"), "Expected UnsupportedGameVersion fatal diagnostic.");
        Require(!File.Exists(GameDataStore.GetDatasetFilePath(fixture.OutputDirectory)),
            "Unsupported version must not write output dataset.");
    }

    private static void TestFailedExtractionPreservesPreviousDataset()
    {
        using var fixture = new SyntheticGameFixture();

        // Step 1: Produce a valid dataset on disk
        var validRun = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            OutputDirectoryOverride: fixture.OutputDirectory,
            WriteOutput: true));
        Require(validRun.Succeeded && validRun.OutputFilePath is not null, "Initial valid run failed.");
        var originalBytes = File.ReadAllBytes(validRun.OutputFilePath!);
        var originalHash = validRun.Dataset!.Manifest.ContentHashSha256;

        // Step 2: Corrupt XML and re-run targeting the SAME output directory
        fixture.WriteFile("Modules/SandBox/ModuleData/bandits.xml", "<NPCCharacters><BrokenTag></NPCCharacters>");
        var failedRun = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: fixture.RootDirectory,
            OutputDirectoryOverride: fixture.OutputDirectory,
            WriteOutput: true));

        Require(!failedRun.Succeeded, "Malformed XML run must fail.");
        Require(failedRun.Errors.Any(e => e.Code == "MalformedXml"), "Expected MalformedXml fatal error.");

        // Step 3: Verify prior dataset on disk is byte-for-byte untouched and no temp files remain
        var preservedBytes = File.ReadAllBytes(validRun.OutputFilePath!);
        Require(originalBytes.SequenceEqual(preservedBytes), "Failed extraction corrupted or altered the previous valid dataset.");
        var reloaded = GameDataStore.Load(validRun.OutputFilePath!);
        Require(reloaded.Manifest.ContentHashSha256 == originalHash, "Preserved dataset failed validation.");
        Require(Directory.GetFiles(fixture.OutputDirectory, "*.tmp").Length == 0, "Temporary files must be cleaned up.");
    }

    private static void TestCliRunner()
    {
        using var fixture = new SyntheticGameFixture();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = ExtractionCli.Run(
            new[] { "--game-dir", fixture.RootDirectory, "--dry-run" },
            stdout,
            stderr);

        var outText = stdout.ToString();
        Require(exitCode == 0, $"CLI dry-run returned exit code {exitCode}: {stderr}");
        Require(outText.Contains("Detected Game Version: v1.4.8.119303", StringComparison.Ordinal), "CLI summary missing game version.");
        Require(outText.Contains("Active Combat Troops", StringComparison.Ordinal), "CLI summary missing combat troop stats.");
        Require(outText.Contains("MountedCrossbowman", StringComparison.Ordinal), "CLI summary missing role distribution.");
    }

    private static void TestLiveInstallationWhenPresent()
    {
        var liveDir = GameDataSchema.DefaultGameDirectory;
        if (!Directory.Exists(liveDir))
        {
            Console.WriteLine("INFO  Bannerlord installation not present on this machine; skipping live integration check.");
            return;
        }

        // Read-only in-memory verification (never writes to repo or modifies game files)
        var result = GameDataExtractor.Extract(new ExtractionOptions(
            GameDirectory: liveDir,
            WriteOutput: false,
            IncludeCustomBattle: false));

        Require(result.Succeeded && result.Dataset is not null,
            $"Live extraction failed: {string.Join("; ", result.Errors.Select(e => e.Message))}");

        var ds = result.Dataset!;
        var stats = ds.Manifest.Statistics;

        Require(ds.Manifest.GameVersion == "v1.4.8.119303", $"Unexpected live game version: {ds.Manifest.GameVersion}");
        Require(stats.ActiveSingleplayerCharacters == 1537, $"Expected 1537 active SP characters, got {stats.ActiveSingleplayerCharacters}.");
        Require(stats.ActiveCombatTroops == 324, $"Expected 324 active combat troops, got {stats.ActiveCombatTroops}.");
        Require(stats.CultureCount == 16, $"Expected 16 cultures, got {stats.CultureCount}.");
        Require(stats.EquipmentRosterCount == 1343, $"Expected 1343 equipment rosters, got {stats.EquipmentRosterCount}.");
        Require(stats.SkillSetCount == 428, $"Expected 428 skill sets, got {stats.SkillSetCount}.");
        Require(stats.ActiveTurkishKeysResolved == stats.ActiveTurkishKeysTotal && stats.ActiveTurkishKeysTotal > 1000,
            $"Expected 100% active TR localization resolution, got {stats.ActiveTurkishKeysResolved}/{stats.ActiveTurkishKeysTotal}.");
        Require(stats.UnresolvedActiveCombatCultureRefs == 0, "Expected 0 unresolved active combat culture refs.");
        Require(stats.UnresolvedActiveCombatUpgradeRefs == 0, "Expected 0 unresolved active combat upgrade refs.");
        Require(stats.UnresolvedActiveCombatItemRefs == 0, "Expected 0 unresolved active combat item refs.");

        // Spot-check real edge cases from GameData-1 audit
        var sister = ds.FindTroop("sword_sisters_sister_t5")!;
        Require(sister.TroopRole == TroopRole.MountedCrossbowman, $"Expected sword_sisters_sister_t5=MountedCrossbowman, got {sister.TroopRole}.");

        var caravanGuard = ds.FindTroop("caravan_guard_empire")!;
        Require(caravanGuard.TroopRole == TroopRole.MountedCrossbowman, $"Expected caravan_guard_empire=MountedCrossbowman, got {caravanGuard.TroopRole}.");

        var cataphract = ds.FindTroop("imperial_elite_cataphract")!;
        Require(cataphract.TroopRole == TroopRole.Cavalry && cataphract.DerivedBaseTier == 6 && cataphract.Capabilities.HasMount,
            "imperial_elite_cataphract verification failed.");

        var ghilman = ds.FindTroop("ghilman_tier_3")!;
        Require(ghilman.TroopRole == TroopRole.Cavalry && ghilman.Capabilities.MountKind == "Camel",
            "ghilman_tier_3 camel cavalry verification failed.");

        var fian = ds.FindTroop("battanian_fian_champion")!;
        Require(fian.TroopRole == TroopRole.Archer &&
                fian.DerivedBaseTier == 6 &&
                ds.GetLocalizedTroopName("battanian_fian_champion", "tr") == "Batanya Fian Şampiyonu",
            "battanian_fian_champion localization/classification verification failed.");

        var recruit = ds.FindTroop("imperial_recruit")!;
        Require(recruit.UpgradeTargets.Count == 2 &&
                recruit.Skills.MergedValues["Riding"] == 0,
            "imperial_recruit upgrade tree / zero skill verification failed.");
    }

    private static void TestRepositoryDirectLookupAndImmutability()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        Require(result.Succeeded && result.Dataset is not null, "Synthetic extraction failed.");

        var repo = new TroopRepository(result.Dataset!);
        Require(repo.Count == result.Dataset!.Troops.Count, "Repository count mismatch.");
        Require(repo.ContainsId("syn_recruit"), "Expected syn_recruit to exist.");
        Require(!repo.ContainsId("SYN_RECRUIT"), "Canonical StringId lookup must be ordinal case-sensitive.");
        Require(!repo.ContainsId(null) && !repo.ContainsId(string.Empty), "Null/empty StringId must not match.");
        Require(repo.GetById(null) is null && repo.GetById("unknown_id") is null, "GetById must return null for missing/null.");
        Require(repo.TryGetById("syn_cataphract", out var cata) && cata is not null && cata.StringId == "syn_cataphract",
            "TryGetById failed for existing StringId.");
        Require(!repo.TryGetById("nonexistent", out var missing) && missing is null, "TryGetById must return false for missing ID.");

        // Immutability check: returned collections must reject mutation attempts
        var all = repo.GetAll();
        var threw = false;
        try
        {
            ((IList<TroopDefinition>)all).Clear();
        }
        catch (NotSupportedException)
        {
            threw = true;
        }
        Require(threw, "Repository returned a mutable IList instead of a read-only collection.");

        var byRole = repo.GetByRole(TroopRole.Infantry);
        threw = false;
        try
        {
            ((IList<TroopDefinition>)byRole).Add(cata!);
        }
        catch (NotSupportedException)
        {
            threw = true;
        }
        Require(threw, "GetByRole must return an immutable collection.");

        // Null criteria must throw ArgumentNullException
        var nullThrew = false;
        try
        {
            repo.Query(null!);
        }
        catch (ArgumentNullException)
        {
            nullThrew = true;
        }
        Require(nullThrew, "Query(null) must throw ArgumentNullException.");
    }

    private static void TestRepositoryNameLookupAndAmbiguity()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var ds = result.Dataset!;

        // Build an extended synthetic dataset with two troops sharing an identical display name
        var dupTroopA = ds.FindTroop("syn_archer")!;
        var dupTroopB = dupTroopA with
        {
            StringId = "syn_archer_clone",
            FallbackNameEn = dupTroopA.FallbackNameEn
        };
        var extraLocs = ds.Localizations.Concat(new[]
        {
            new TroopLocalization("syn_archer_clone", dupTroopA.LocalizationKey, "en", "Imperial Archer", "SandBoxCore"),
            new TroopLocalization("syn_archer_clone", dupTroopA.LocalizationKey, "tr", "İmparatorluk Okçusu", "SandBoxCore")
        }).ToList();

        var modifiedDs = ds with
        {
            Troops = ds.Troops.Concat(new[] { dupTroopB }).ToList(),
            Localizations = extraLocs
        };

        var repo = new TroopRepository(modifiedDs);

        // Unique TR and EN lookup
        var trUnique = repo.FindByName("sentetik acemi", "tr");
        Require(trUnique.IsUniqueMatch && trUnique.Matches[0].StringId == "syn_recruit",
            "Case-insensitive TR lookup failed for 'sentetik acemi'.");

        var enUnique = repo.FindByName("Synthetic Recruit", "en");
        Require(enUnique.IsUniqueMatch && enUnique.Matches[0].StringId == "syn_recruit",
            "EN lookup failed for 'Synthetic Recruit'.");

        // Fallback lookup when TR is missing (syn_obsolete_unit has no TR entry -> falls back to EN 'Old Unit')
        Require(repo.TryGetLocalizedName("syn_obsolete_unit", "tr") == "Old Unit",
            "Missing TR localization must fall back to EN fallback name.");
        var fallbackMatch = repo.FindByName("Old Unit", "tr");
        Require(fallbackMatch.IsUniqueMatch && fallbackMatch.Matches[0].StringId == "syn_obsolete_unit",
            "FindByName('Old Unit', 'tr') should match via localization fallback.");

        // Ambiguous display name MUST return ALL matches and flag IsAmbiguous
        var ambiguousTr = repo.FindByName("İmparatorluk Okçusu", "tr");
        Require(ambiguousTr.IsAmbiguous && ambiguousTr.Matches.Count == 2,
            $"Expected ambiguous TR match with 2 troops, got {ambiguousTr.Matches.Count}.");
        Require(ambiguousTr.Matches[0].StringId == "syn_archer" && ambiguousTr.Matches[1].StringId == "syn_archer_clone",
            "Ambiguous matches must be deterministically ordered by StringId tie-breaker.");

        var ambiguousAny = repo.FindByName("Imperial Archer");
        Require(ambiguousAny.IsAmbiguous && ambiguousAny.Matches.Count == 2,
            "Language-agnostic FindByName must detect ambiguity.");

        // Empty/unknown name lookup
        Require(repo.FindByName("   ", "tr").IsNotFound, "Whitespace query must return IsNotFound.");
        Require(repo.FindByName("Does Not Exist").IsNotFound, "Unknown name must return IsNotFound.");

        // Substring search
        var subMatches = repo.SearchByNameContains("Okçu", "tr");
        Require(subMatches.Count == 2, $"Expected 2 substring matches for 'Okçu', got {subMatches.Count}.");
    }

    private static void TestRepositoryIndexedFiltersAndSorting()
    {
        using var fixture = new SyntheticGameFixture();
        var result = GameDataExtractor.Extract(new ExtractionOptions(fixture.RootDirectory, WriteOutput: false));
        var repo = new TroopRepository(result.Dataset!);

        Require(repo.GetByKind(TroopKind.CombatTroop).Count == 10, "Expected 10 combat troops.");
        Require(repo.GetByKind(TroopKind.Hero).Count == 2, "Expected 2 heroes.");
        Require(repo.GetByKind(TroopKind.Obsolete).Count == 1, "Expected 1 obsolete character.");

        Require(repo.GetByRole(TroopRole.MountedCrossbowman).Select(t => t.StringId).SequenceEqual(new[] { "syn_mounted_crossbow" }),
            "Expected syn_mounted_crossbow for MountedCrossbowman role.");

        Require(repo.GetByCulture("aserai").Select(t => t.StringId).SequenceEqual(new[] { "syn_camel_rider" }),
            "Expected syn_camel_rider for culture 'aserai'.");
        Require(repo.GetByCulture("unknown_culture").Count == 0, "Unknown culture must return empty.");

        var tier5 = repo.GetByTier(5);
        Require(tier5.Count == 3 &&
                tier5.Any(t => t.StringId == "syn_shock_infantry") &&
                tier5.Any(t => t.StringId == "syn_horse_archer") &&
                tier5.Any(t => t.StringId == "syn_camel_rider"),
            $"Unexpected Tier 5 troops: {string.Join(", ", tier5.Select(t => t.StringId))}");

        // Capabilities: single & composite bitmask
        var shielded = repo.GetByCapability(TroopCapabilityFilter.Shield);
        Require(shielded.Count == 2, $"Expected 2 shielded troops, got {shielded.Count}.");

        var shieldAndThrow = repo.GetByCapability(TroopCapabilityFilter.Shield | TroopCapabilityFilter.ThrowingWeapon);
        Require(shieldAndThrow.Select(t => t.StringId).SequenceEqual(new[] { "syn_recruit" }),
            "Expected syn_recruit for Shield + ThrowingWeapon.");

        // Composite Query with IncludeObsolete=false vs true
        var empireCombat = repo.Query(new TroopFilterCriteria(
            Kind: TroopKind.CombatTroop,
            CultureId: "empire"));
        Require(empireCombat.Count == 8 && empireCombat.All(t => !t.IsObsolete),
            $"Expected 8 active empire combat troops, got {empireCombat.Count}.");

        var empireMountedShield = repo.Query(new TroopFilterCriteria(
            Kind: TroopKind.CombatTroop,
            CultureId: "empire",
            RequiredCapabilities: TroopCapabilityFilter.Mount | TroopCapabilityFilter.Shield));
        Require(empireMountedShield.Select(t => t.StringId).SequenceEqual(new[] { "syn_cataphract" }),
            "Expected syn_cataphract for empire mounted+shield combat troop.");

        // Verify deterministic sorting: localized TR name ascending, then StringId ordinal
        var allNames = repo.GetAll().Select(t => (Name: repo.GetLocalizedName(t.StringId, "tr"), Id: t.StringId)).ToList();
        for (var i = 1; i < allNames.Count; i++)
        {
            var cmp = StringComparer.OrdinalIgnoreCase.Compare(allNames[i - 1].Name, allNames[i].Name);
            if (cmp == 0)
            {
                cmp = StringComparer.Ordinal.Compare(allNames[i - 1].Id, allNames[i].Id);
            }
            Require(cmp <= 0, $"Repository ordering not deterministic at index {i}: '{allNames[i - 1]}' before '{allNames[i]}'.");
        }
    }

    private static void TestUpgradeTreePathsAndRequirements()
    {
        // Construct a clean branching diamond graph with distinct horse & war_horse requirements:
        // t_root (T1) -> t_branch_a (T2, horse) -> t_elite (T4, war_horse)   [2 steps: horse=1, war_horse=1]
        // t_root (T1) -> t_branch_b (T2) -> t_mid (T3, horse) -> t_elite (T4, war_horse) [3 steps: horse=1, war_horse=1]
        // t_root (T1) -> t_leaf (T2)
        var ds = BuildUpgradeGraphDataset(new[]
        {
            MakeGraphTroop("t_root", "Recruit", 1, TroopRole.Infantry, null, new (string, string?)[] { ("t_branch_a", "horse"), ("t_branch_b", null), ("t_leaf", null) }),
            MakeGraphTroop("t_branch_a", "Light Rider", 2, TroopRole.Cavalry, "horse", new (string, string?)[] { ("t_elite", "war_horse") }),
            MakeGraphTroop("t_branch_b", "Footman", 2, TroopRole.Infantry, null, new (string, string?)[] { ("t_mid", "horse") }),
            MakeGraphTroop("t_mid", "Squire", 3, TroopRole.Cavalry, "horse", new (string, string?)[] { ("t_elite", "war_horse") }),
            MakeGraphTroop("t_elite", "Banner Knight", 4, TroopRole.Cavalry, "war_horse", Array.Empty<(string, string?)>()),
            MakeGraphTroop("t_leaf", "Archer", 2, TroopRole.Archer, null, Array.Empty<(string, string?)>())
        });

        var repo = new TroopRepository(ds, defaultSortLanguage: "en");
        var tree = new UpgradeTreeService(repo);

        // Direct upgrades
        var direct = tree.GetDirectUpgrades("t_root", "en");
        Require(direct.SourceExists && direct.Targets.Count == 3 && direct.Diagnostics.Count == 0,
            "Direct upgrade count/diagnostics mismatch.");
        var riderDirect = direct.Targets.Single(t => t.TargetStringId == "t_branch_a");
        Require(riderDirect.RequiredItemCategory == "horse" && riderDirect.TargetTier == 2 && riderDirect.TargetRole == TroopRole.Cavalry,
            "Direct upgrade metadata mismatch.");

        // Shortest path via BFS -> must pick 2-step path t_root -> t_branch_a -> t_elite
        var shortest = tree.FindShortestPath("t_root", "t_elite", new UpgradeTraversalOptions(LanguageCode: "en"));
        Require(shortest.PathFound && shortest.Paths.Count == 1, "Shortest path not found.");
        var sp = shortest.Paths[0];
        Require(sp.StepCount == 2 &&
                sp.Nodes.Select(n => n.StringId).SequenceEqual(new[] { "t_root", "t_branch_a", "t_elite" }),
            $"Expected shortest 2-step path, got {string.Join("->", sp.Nodes.Select(n => n.StringId))}");
        Require(sp.PerSoldierItemCategoryRequirements["horse"] == 1 &&
                sp.PerSoldierItemCategoryRequirements["war_horse"] == 1 &&
                sp.PerSoldierItemCategoryRequirements.Count == 2,
            "Per-soldier requirements must preserve horse=1 and war_horse=1 distinctly.");

        // Quantity-based requirement aggregation + checked overflow
        var for15 = tree.AggregateRequirementsForQuantity(sp, 15);
        Require(for15["horse"] == 15 && for15["war_horse"] == 15, "Quantity scaling for 15 soldiers failed.");
        Require(tree.AggregateRequirementsForQuantity(sp, 0).Count == 0, "Quantity 0 must return empty requirements.");

        // Full branching path enumeration -> both 2-step and 3-step paths ordered deterministically
        var allPaths = tree.FindAllPaths("t_root", "t_elite", new UpgradeTraversalOptions(LanguageCode: "en"));
        Require(allPaths.Paths.Count == 2, $"Expected 2 paths in diamond graph, got {allPaths.Paths.Count}.");
        Require(allPaths.Paths[0].StepCount == 2 && allPaths.Paths[1].StepCount == 3,
            "AllPaths must be deterministically ordered by step count then node IDs.");

        // Reachable troops
        var reachable = tree.GetReachableTroops("t_root", new UpgradeTraversalOptions(LanguageCode: "en"));
        Require(reachable.SourceExists && reachable.ReachableTroops.Count == 5,
            $"Expected 5 reachable troops, got {reachable.ReachableTroops.Count}.");
        var eliteReach = reachable.ReachableTroops.Single(r => r.Troop.StringId == "t_elite");
        Require(eliteReach.MinDepth == 2, $"Expected min depth 2 for t_elite, got {eliteReach.MinDepth}.");
    }

    private static void TestUpgradeTreeSafetyAndLimits()
    {
        // Graph with cycle (c_a -> c_b -> c_a), unresolved edge (c_b -> missing_unit), and deep chain (c_a -> c_c -> c_d -> c_e)
        var ds = BuildUpgradeGraphDataset(new[]
        {
            MakeGraphTroop("c_a", "Node A", 1, TroopRole.Infantry, null, new[] { ("c_b", (string?)null), ("c_c", (string?)null) }),
            MakeGraphTroop("c_b", "Node B", 2, TroopRole.Infantry, null, new[] { ("c_a", (string?)null), ("missing_unit", "horse"), ("c_e", (string?)null) }),
            MakeGraphTroop("c_c", "Node C", 2, TroopRole.Infantry, null, new[] { ("c_d", (string?)null) }),
            MakeGraphTroop("c_d", "Node D", 3, TroopRole.Infantry, null, new[] { ("c_e", (string?)null) }),
            MakeGraphTroop("c_e", "Node E", 4, TroopRole.Infantry, null, Array.Empty<(string, string?)>())
        });

        var repo = new TroopRepository(ds, defaultSortLanguage: "en");
        var tree = new UpgradeTreeService(repo);

        // Missing source/target IDs
        var missingDirect = tree.GetDirectUpgrades("does_not_exist");
        Require(!missingDirect.SourceExists && missingDirect.Diagnostics.Any(d => d.Code == "SourceTroopNotFound"),
            "Missing source troop must emit SourceTroopNotFound.");

        var missingTarget = tree.FindShortestPath("c_a", "does_not_exist");
        Require(missingTarget.SourceExists && !missingTarget.TargetExists && !missingTarget.PathFound &&
                missingTarget.Diagnostics.Any(d => d.Code == "TargetTroopNotFound"),
            "Missing target troop must emit TargetTroopNotFound.");

        // Unresolved target edge surfaced in GetDirectUpgrades
        var bDirect = tree.GetDirectUpgrades("c_b", "en");
        Require(bDirect.Targets.Any(t => t.TargetStringId == "missing_unit" && !t.IsResolved) &&
                bDirect.Diagnostics.Any(d => d.Code == "UnresolvedUpgradeTargetReference"),
            "Unresolved target edge must be reported cleanly.");

        // Cycle protection + unresolved diagnostics during FindAllPaths
        var allToE = tree.FindAllPaths("c_a", "c_e", new UpgradeTraversalOptions(MaxDepth: 10, MaxResults: 10, LanguageCode: "en"));
        Require(allToE.Paths.Count == 2, $"Expected 2 valid cycle-free paths from c_a to c_e, got {allToE.Paths.Count}.");
        Require(allToE.CycleDetected && allToE.Diagnostics.Any(d => d.Code == "UpgradeCycleDetected"),
            "Cycle c_a -> c_b -> c_a must be detected and reported.");
        Require(allToE.Diagnostics.Any(d => d.Code == "UnresolvedUpgradeTargetReference"),
            "Unresolved target edge during traversal must be reported.");

        // Depth limit enforcement
        var shallow = tree.FindAllPaths("c_a", "c_e", new UpgradeTraversalOptions(MaxDepth: 2, MaxResults: 10, LanguageCode: "en"));
        Require(shallow.Paths.Count == 1 && shallow.DepthLimitReached,
            "MaxDepth=2 must find only 2-step path and set DepthLimitReached=true.");

        // Result limit enforcement
        var capped = tree.FindAllPaths("c_a", "c_e", new UpgradeTraversalOptions(MaxDepth: 10, MaxResults: 1, LanguageCode: "en"));
        Require(capped.Paths.Count == 1 && capped.ResultLimitReached,
            "MaxResults=1 must cap results and set ResultLimitReached=true.");

        // Reachable troops with cycle + depth limit
        var reachable = tree.GetReachableTroops("c_a", new UpgradeTraversalOptions(MaxDepth: 2, MaxResults: 10, LanguageCode: "en"));
        Require(reachable.CycleDetected && reachable.DepthLimitReached,
            "GetReachableTroops must surface both cycle and depth-limit flags.");
    }

    private static void TestLiveRepositoryAndUpgradeTreeWhenPresent()
    {
        var datasetPath = GameDataStore.GetDatasetFilePath(
            GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion));
        if (!File.Exists(datasetPath))
        {
            Console.WriteLine("INFO  Generated v1.4.8.119303 gamedata.json not found in LocalAppData; skipping live repository check.");
            return;
        }

        var swLoad = Stopwatch.StartNew();
        var dataset = GameDataStore.Load(datasetPath);
        swLoad.Stop();

        var swIndex = Stopwatch.StartNew();
        var repo = new TroopRepository(dataset);
        var tree = new UpgradeTreeService(repo);
        swIndex.Stop();

        var swQueries = Stopwatch.StartNew();
        var imperialCombat = repo.Query(new TroopFilterCriteria(Kind: TroopKind.CombatTroop, CultureId: "empire"));
        var battanianArchers = repo.Query(new TroopFilterCriteria(Kind: TroopKind.CombatTroop, Role: TroopRole.Archer, CultureId: "battania"));
        var mountedXbow = repo.GetByRole(TroopRole.MountedCrossbowman);
        var tier5Combat = repo.Query(new TroopFilterCriteria(Kind: TroopKind.CombatTroop, Tier: 5));
        var trFian = repo.FindByName("Batanya Fian Şampiyonu", "tr");
        var cataPath = tree.FindShortestPath("imperial_vigla_recruit", "imperial_elite_cataphract");
        var bucPath = tree.FindShortestPath("imperial_recruit", "bucellarii");
        var banditKhanPath = tree.FindShortestPath("steppe_bandits_raider", "khuzait_khans_guard");
        var recruitReachable = tree.GetReachableTroops("imperial_recruit");
        swQueries.Stop();

        Require(imperialCombat.Count > 0, "Expected imperial combat troops.");
        Require(battanianArchers.Any(t => t.StringId == "battanian_fian_champion"), "Expected battanian_fian_champion in Battanian archers.");
        Require(mountedXbow.Count == 2, $"Expected 2 mounted crossbowmen, got {mountedXbow.Count}.");
        Require(tier5Combat.Count > 0, "Expected Tier 5 combat troops.");
        Require(trFian.IsUniqueMatch && trFian.Matches[0].StringId == "battanian_fian_champion", "Live TR lookup for Fian Champion failed.");

        Require(cataPath.PathFound &&
                cataPath.Paths[0].StepCount == 4 &&
                cataPath.Paths[0].PerSoldierItemCategoryRequirements["horse"] == 1 &&
                cataPath.Paths[0].PerSoldierItemCategoryRequirements["war_horse"] == 1,
            "imperial_vigla_recruit -> imperial_elite_cataphract path or mount requirements mismatch.");

        Require(bucPath.PathFound &&
                bucPath.Paths[0].StepCount == 4 &&
                bucPath.Paths[0].PerSoldierItemCategoryRequirements["war_horse"] == 1,
            "imperial_recruit -> bucellarii path or war_horse requirement mismatch.");

        Require(banditKhanPath.PathFound &&
                banditKhanPath.Paths[0].StepCount == 3 &&
                banditKhanPath.Paths[0].PerSoldierItemCategoryRequirements["war_horse"] == 1,
            "steppe_bandits_raider -> khuzait_khans_guard cross-module path mismatch.");

        Require(recruitReachable.ReachableTroops.Count >= 12,
            $"Expected >= 12 troops reachable from imperial_recruit, got {recruitReachable.ReachableTroops.Count}.");

        Console.WriteLine(
            $"PERF  Live GameData (1583 troops): Load={swLoad.ElapsedMilliseconds} ms | Index={swIndex.ElapsedMilliseconds} ms | 9 Queries={swQueries.Elapsed.TotalMilliseconds:F2} ms");
    }

    private static GameDataDataset BuildUpgradeGraphDataset(IReadOnlyList<TroopDefinition> troops)
    {
        var manifest = new GameDataManifest(
            SchemaVersion: GameDataSchema.CurrentVersion,
            GameVersion: GameDataSchema.SupportedGameVersion,
            CompileChangeset: GameDataSchema.SupportedCompileChangeset,
            GeneratedAtUtc: new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero),
            ContentHashSha256: "SYNTHETIC_UPGRADE_GRAPH_HASH",
            IncludesCustomBattle: false,
            Modules: Array.Empty<SourceModuleInfo>(),
            Statistics: new ExtractionStatistics(
                troops.Count, troops.Count, 0, 0, troops.Count, 0, 0, 0, 1, 0, 0, 0, troops.Count, 0, 0, 0, 0, 0, 0,
                new Dictionary<string, int>()),
            Diagnostics: Array.Empty<DataDiagnostic>());

        var locs = troops.Select(t => new TroopLocalization(t.StringId, null, "en", t.FallbackNameEn, "Synthetic")).ToList();
        var cultures = new[] { new CultureDefinition("empire", "Synthetic", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null) };

        return new GameDataDataset(
            manifest,
            cultures,
            Array.Empty<ItemDefinition>(),
            Array.Empty<EquipmentRosterDefinition>(),
            Array.Empty<SkillSetDefinition>(),
            troops,
            locs);
    }

    private static TroopDefinition MakeGraphTroop(
        string id,
        string nameEn,
        int tier,
        TroopRole role,
        string? upgradeRequires,
        IEnumerable<(string TargetId, string? Req)> targets) =>
        new(
            StringId: id,
            SourceModule: "Synthetic",
            SourceFile: "synthetic.xml",
            GameScope: "Singleplayer",
            RawName: nameEn,
            LocalizationKey: null,
            FallbackNameEn: nameEn,
            CultureId: "empire",
            Occupation: "Soldier",
            DefaultFormationGroup: role.ToString(),
            TroopKind: TroopKind.CombatTroop,
            TroopRole: role,
            ClassificationNote: null,
            Level: (tier * 5) + 1,
            DerivedBaseTier: tier,
            IsHero: false,
            IsTemplate: false,
            IsBasicTroop: tier == 1,
            IsFemale: false,
            IsObsolete: false,
            IsMercenary: false,
            IsHiddenInEncyclopedia: false,
            UpgradeRequiresItemCategory: upgradeRequires,
            Capabilities: new TroopCapabilities(
                HasMount: role is TroopRole.Cavalry or TroopRole.HorseArcher or TroopRole.MountedCrossbowman,
                MountKind: role is TroopRole.Cavalry or TroopRole.HorseArcher or TroopRole.MountedCrossbowman ? "Horse" : null,
                HasBow: role is TroopRole.Archer or TroopRole.HorseArcher,
                HasCrossbow: role is TroopRole.Crossbowman or TroopRole.MountedCrossbowman,
                HasShield: role is TroopRole.Infantry or TroopRole.Cavalry,
                HasPolearm: role == TroopRole.Cavalry,
                HasTwoHandedWeapon: false,
                HasThrowingWeapon: false,
                BattleRosterCount: 1),
            Skills: new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>()),
            EquipmentSets: Array.Empty<TroopEquipmentSet>(),
            UpgradeTargets: targets.Select(t => new TroopUpgradeTarget(t.TargetId, t.Req)).ToList());

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
