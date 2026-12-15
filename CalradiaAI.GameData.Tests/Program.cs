using CalradiaAI.GameData.Classification;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Pipeline;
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
            ("Live Bannerlord v1.4.8.119303 installation integration verification (read-only)", TestLiveInstallationWhenPresent)
        };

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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
