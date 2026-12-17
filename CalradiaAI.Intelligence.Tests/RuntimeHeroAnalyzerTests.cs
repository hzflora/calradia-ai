using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;
using CalradiaAI.Intelligence.Analysis;
using CalradiaAI.Intelligence.Models;

namespace CalradiaAI.Intelligence.Tests;

internal static class RuntimeHeroAnalyzerTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("24. Runtime Heroes absent from GameData resolve as Hero/Special/null-tier and stay out of combat denominators", TestDynamicRuntimeHeroClassification),
        ("25. Static Hero runtime culture overrides static GameData, missing culture has zero static fallback, unknown culture preserved", TestRuntimeHeroCulturePrecedenceAndNoFallback),
        ("26. Duplicate Hero merge, name/culture conflict diagnostics, mixed Hero/non-Hero separation, and overflow", TestDuplicateHeroConflictsAndMixedBuckets),
        ("27. Real-save 29-member regression fixture (synthetic & optional live GameData) matches exact metrics", TestRealSave29MemberRegressionFixture)
    ];

    private static TroopRepository CreatePhase6Repository()
    {
        var emptyCaps = new TroopCapabilities(false, null, false, false, false, false, false, false, 1);
        var cavCaps = new TroopCapabilities(true, "Horse", false, false, true, true, false, false, 3);
        var infCaps = new TroopCapabilities(false, null, false, false, true, true, false, false, 3);
        var pikeCaps = new TroopCapabilities(false, null, false, false, false, true, true, false, 2);
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();
        var emptyUpgrades = Array.Empty<TroopUpgradeTarget>();

        var troops = new[]
        {
            // Static main_hero intentionally has "battania" to prove runtime "vlandia" overrides it and null never falls back!
            new TroopDefinition("main_hero", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Eren", null, "Eren", "battania", "Lord", null, TroopKind.Hero, TroopRole.Unknown, null, 1, null, true, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_vanguard", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Vanguard", "vv_k", "Vlandian Vanguard", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 26, 5, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_sergeant", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Sergeant", "vs_k", "Vlandian Sergeant", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, infCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("mountain_bandits_chief", "SandBox", "bandits.xml", "Singleplayer", "Highwayman", "mbc_k", "Highwayman", "mountain_bandits", "Bandit", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 21, 4, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("mountain_bandits_raider", "SandBox", "bandits.xml", "Singleplayer", "Brigand", "mbr_k", "Brigand", "mountain_bandits", "Bandit", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 16, 3, false, false, false, false, false, false, false, null, infCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_champion", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Champion", "vc_k", "Vlandian Champion", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 26, 5, false, false, false, false, false, false, false, null, cavCaps, emptySkills, emptyEquip, emptyUpgrades),
            new TroopDefinition("vlandian_pikeman", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Pikeman", "vp_k", "Vlandian Pikeman", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, pikeCaps, emptySkills, emptyEquip, emptyUpgrades)
        };

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "Vlandia", null, "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("battania", "SandBoxCore", "spcultures.xml", "Battania", null, "Battania", true, false, null, null, null, null),
            new CultureDefinition("mountain_bandits", "SandBox", "spcultures.xml", "Mountain Bandits", null, "Mountain Bandits", false, true, null, null, null, null),
            new CultureDefinition("khuzait", "SandBoxCore", "spcultures.xml", "Khuzait", null, "Khuzait", true, false, null, null, null, null),
            new CultureDefinition("aserai", "SandBoxCore", "spcultures.xml", "Aserai", null, "Aserai", true, false, null, null, null, null)
        };

        var locs = new[]
        {
            new TroopLocalization("vlandian_vanguard", "vv_k", "tr", "Vlandiya Öncüsü", "SandBoxCore"),
            new TroopLocalization("vlandian_sergeant", "vs_k", "tr", "Vlandiya Çavuşu", "SandBoxCore"),
            new TroopLocalization("mountain_bandits_chief", "mbc_k", "tr", "Eşkıya", "SandBox"),
            new TroopLocalization("mountain_bandits_raider", "mbr_k", "tr", "Soyguncu", "SandBox"),
            new TroopLocalization("vlandian_champion", "vc_k", "tr", "Vlandiya Şampiyonu", "SandBoxCore"),
            new TroopLocalization("vlandian_pikeman", "vp_k", "tr", "Vlandiya Mızraklısı", "SandBoxCore")
        };

        var stats = new ExtractionStatistics(7, 7, 0, 0, 6, 1, 0, 0, 5, 0, 0, 0, 6, 6, 6, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", DateTimeOffset.UtcNow, "phase6-synth-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
        return new TroopRepository(new GameDataDataset(manifest, cultures, Array.Empty<ItemDefinition>(), Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(), troops, locs));
    }

    private static void TestDynamicRuntimeHeroClassification()
    {
        var analyzer = new PartyCompositionAnalyzer(CreatePhase6Repository());
        var entries = new[]
        {
            new PartyRosterEntry("vlandian_sergeant", 4),
            new PartyRosterEntry("CharacterObject_2931", 1)
            {
                IsRuntimeHero = true,
                RuntimeDisplayName = "Bilgiç Arshul",
                RuntimeCultureId = "khuzait"
            },
            new PartyRosterEntry("CharacterObject_3766", 1)
            {
                IsRuntimeHero = true,
                RuntimeDisplayName = "Baharat Tüccarı Janab",
                RuntimeCultureId = "aserai"
            }
        };

        var report = analyzer.Analyze(entries);
        Require(report.IsInputValid, "Input must be valid.");
        Require(report.Totals.TotalReportedRosterCount == 6 &&
                report.Totals.ResolvedTroopCount == 6 &&
                report.Totals.UnresolvedTroopCount == 0 &&
                report.Totals.CombatTroopCount == 4 &&
                report.Totals.HeroCount == 2,
            "Dynamic runtime Heroes must resolve as Hero and never increment Unresolved or Combat counts.");

        // Combat role denominator is strictly 4 (Heroes excluded, Special combat role remains 0)
        Require(report.RoleDistribution.Denominator == 4 &&
                report.RoleDistribution.Infantry.Count == 4 &&
                report.RoleDistribution.Infantry.Percentage == 100.00m &&
                report.RoleDistribution.Special.Count == 0 &&
                report.RoleDistribution.Special.Percentage == 0m,
            "Runtime Heroes must not enter combat role distribution or Special combat counts.");

        // Tier and equipment capability denominators remain strictly 4
        Require(report.TierDistribution.CombatTroopDenominator == 4 &&
                report.TierDistribution.WeightedAverageCombatTier == 5.00m &&
                report.CapabilityDistribution.CombatTroopDenominator == 4,
            "Runtime Heroes must be excluded from tier and equipment capability denominators.");

        // Breakdown rows for dynamic Heroes use runtime display name, Kind=Hero, Role=Special, Tier=null
        var arshul = report.TroopBreakdown.Single(b => b.StringId == "CharacterObject_2931");
        Require(arshul.IsResolved &&
                arshul.LocalizedName == "Bilgiç Arshul" &&
                arshul.Kind == TroopKind.Hero &&
                arshul.Role == TroopRole.Special &&
                arshul.CultureId == "khuzait" &&
                arshul.Tier is null,
            "Dynamic runtime Hero breakdown fields mismatch.");

        // Runtime Hero cultures enter CultureDistribution (resolved denominator = 6)
        var khuzait = report.CultureDistribution.Single(c => c.CultureId == "khuzait");
        Require(khuzait.TotalResolvedCount == 1 && khuzait.CombatTroopCount == 0 && khuzait.PercentageOfResolvedTroops == 16.67m,
            "Dynamic runtime Hero culture not included accurately in CultureDistribution.");
    }

    private static void TestRuntimeHeroCulturePrecedenceAndNoFallback()
    {
        var analyzer = new PartyCompositionAnalyzer(CreatePhase6Repository());

        // 1. Static Hero (main_hero has static "battania") with runtime "vlandia" -> overrides static Battania
        var overrideReport = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("main_hero", 1)
            {
                IsRuntimeHero = true,
                RuntimeDisplayName = "Geralt",
                RuntimeCultureId = "vlandia"
            }
        });
        Require(overrideReport.CultureDistribution.Count == 1 &&
                overrideReport.CultureDistribution[0].CultureId == "vlandia" &&
                overrideReport.TroopBreakdown[0].LocalizedName == "Geralt" &&
                overrideReport.TroopBreakdown[0].CultureId == "vlandia",
            "Runtime Hero culture must override static main_hero battania culture.");

        // 2. Missing runtime culture on main_hero -> MUST go to unknown/missing bucket (NO fallback to static battania!)
        var missingCultureReport = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("main_hero", 1)
            {
                IsRuntimeHero = true,
                RuntimeDisplayName = "Geralt",
                RuntimeCultureId = null
            }
        });
        Require(missingCultureReport.CultureDistribution.Count == 1 &&
                missingCultureReport.CultureDistribution[0].CultureId is null &&
                missingCultureReport.CultureDistribution[0].IsUnknownOrMissing &&
                missingCultureReport.CultureDistribution[0].TotalResolvedCount == 1 &&
                missingCultureReport.TroopBreakdown[0].CultureId is null &&
                missingCultureReport.DataQualityDiagnostics.Any(d => d.Code == "MissingRuntimeHeroCulture"),
            "Missing runtime Hero culture must never fall back to static GameData culture.");

        // 3. Unknown custom runtime culture preserved verbatim
        var customCultureReport = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("CharacterObject_9999", 1)
            {
                IsRuntimeHero = true,
                RuntimeDisplayName = null,
                RuntimeCultureId = "mod_custom_culture"
            }
        });
        var customCult = customCultureReport.CultureDistribution.Single();
        Require(customCult.CultureId == "mod_custom_culture" &&
                customCult.DisplayName == "mod_custom_culture" &&
                customCult.IsUnknownOrMissing &&
                customCultureReport.TroopBreakdown[0].LocalizedName == "CharacterObject_9999",
            "Unknown custom runtime culture must be preserved verbatim and missing runtime name must fall back deterministically to StringId.");
    }

    private static void TestDuplicateHeroConflictsAndMixedBuckets()
    {
        var analyzer = new PartyCompositionAnalyzer(CreatePhase6Repository());

        // 1. Identical duplicate runtime Heroes aggregate cleanly
        var identical = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("main_hero", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
            new PartyRosterEntry("main_hero", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" }
        });
        Require(identical.Totals.HeroCount == 2 &&
                identical.TroopBreakdown.Single().Count == 2 &&
                identical.TroopBreakdown.Single().LocalizedName == "Geralt" &&
                identical.TroopBreakdown.Single().CultureId == "vlandia" &&
                identical.DataQualityDiagnostics.Count == 0,
            "Identical duplicate runtime Heroes should aggregate cleanly without diagnostics.");

        // 2. Conflicting runtime names & conflicting runtime cultures -> no arbitrary pick, culture becomes unknown (NO static fallback!), diagnostics emitted
        var conflict = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("main_hero", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
            new PartyRosterEntry("main_hero", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Ciri", RuntimeCultureId = "aserai" }
        });
        Require(conflict.Totals.HeroCount == 2 &&
                conflict.TroopBreakdown.Single().LocalizedName == "Eren" && // Deterministic fallback to static name, NOT arbitrary "Geralt" or "Ciri"
                conflict.TroopBreakdown.Single().CultureId is null &&
                conflict.CultureDistribution.Single().CultureId is null &&
                conflict.CultureDistribution.Single().IsUnknownOrMissing &&
                conflict.DataQualityDiagnostics.Any(d => d.Code == "RuntimeHeroNameConflict") &&
                conflict.DataQualityDiagnostics.Any(d => d.Code == "RuntimeHeroCultureConflict"),
            "Conflicting runtime Hero names/cultures must not select arbitrarily or fall back to static culture.");

        // 3. Mixed runtime Hero & non-Hero sharing same StringId must NOT silently contaminate each other
        var mixed = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("vlandian_sergeant", 3),
            new PartyRosterEntry("vlandian_sergeant", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Sergeant Hero", RuntimeCultureId = "khuzait" }
        });
        Require(mixed.Totals.TotalReportedRosterCount == 4 &&
                mixed.Totals.CombatTroopCount == 3 &&
                mixed.Totals.HeroCount == 1 &&
                mixed.TroopBreakdown.Count == 2 &&
                mixed.DataQualityDiagnostics.Any(d => d.Code == "MixedRuntimeHeroAndNonHeroStringId"),
            "Mixed runtime Hero and non-Hero sharing a StringId must stay separate and emit MixedRuntimeHeroAndNonHeroStringId.");

        // 4. Overflow on duplicate runtime Hero still triggers TroopCountOverflow
        var overflow = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("main_hero", int.MaxValue) { IsRuntimeHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
            new PartyRosterEntry("main_hero", 1) { IsRuntimeHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" }
        });
        Require(!overflow.IsInputValid && overflow.InputValidationErrors.Any(e => e.Code == "TroopCountOverflow"),
            "Duplicate runtime Hero Int32 overflow must emit TroopCountOverflow.");
    }

    private static void TestRealSave29MemberRegressionFixture()
    {
        var fixture = BuildRealSave29MemberEntries();

        // Always verify against deterministic synthetic repository matching v1.4.8.119303 definitions
        AssertRealSave29Metrics(new PartyCompositionAnalyzer(CreatePhase6Repository()).Analyze(fixture), "Synthetic");

        // Also verify against the real local Bannerlord v1.4.8.119303 gamedata.json when present
        var defaultDir = GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion);
        var datasetPath = GameDataStore.GetDatasetFilePath(defaultDir);
        if (File.Exists(datasetPath))
        {
            var liveRepo = new TroopRepository(GameDataStore.Load(datasetPath));
            AssertRealSave29Metrics(new PartyCompositionAnalyzer(liveRepo).Analyze(fixture), "LiveGameData");
        }
    }

    private static PartyRosterEntry[] BuildRealSave29MemberEntries() =>
    [
        new PartyRosterEntry("vlandian_vanguard", 10),
        new PartyRosterEntry("vlandian_sergeant", 5),
        new PartyRosterEntry("mountain_bandits_chief", 4),
        new PartyRosterEntry("mountain_bandits_raider", 3),
        new PartyRosterEntry("vlandian_champion", 3),
        new PartyRosterEntry("vlandian_pikeman", 1),
        new PartyRosterEntry("main_hero", 1)
        {
            IsRuntimeHero = true,
            RuntimeDisplayName = "Geralt",
            RuntimeCultureId = "vlandia"
        },
        new PartyRosterEntry("CharacterObject_2931", 1)
        {
            IsRuntimeHero = true,
            RuntimeDisplayName = "Bilgiç Arshul",
            RuntimeCultureId = "khuzait"
        },
        new PartyRosterEntry("CharacterObject_3766", 1)
        {
            IsRuntimeHero = true,
            RuntimeDisplayName = "Baharat Tüccarı Janab",
            RuntimeCultureId = "aserai"
        }
    ];

    private static void AssertRealSave29Metrics(ArmyCompositionReport report, string mode)
    {
        Require(report.IsInputValid, $"{mode}: fixture must be valid.");
        Require(report.Totals.TotalReportedRosterCount == 29, $"{mode}: expected Total=29, got {report.Totals.TotalReportedRosterCount}.");
        Require(report.Totals.CombatTroopCount == 26, $"{mode}: expected Combat=26, got {report.Totals.CombatTroopCount}.");
        Require(report.Totals.HeroCount == 3, $"{mode}: expected Heroes=3, got {report.Totals.HeroCount}.");
        Require(report.Totals.ResolvedTroopCount == 29, $"{mode}: expected Resolved=29, got {report.Totals.ResolvedTroopCount}.");
        Require(report.Totals.UnresolvedTroopCount == 0, $"{mode}: expected Unresolved=0, got {report.Totals.UnresolvedTroopCount}.");

        Require(report.RoleDistribution.Denominator == 26 &&
                report.RoleDistribution.Infantry.Count == 9 &&
                report.RoleDistribution.Infantry.Percentage == 34.62m &&
                report.RoleDistribution.Cavalry.Count == 17 &&
                report.RoleDistribution.Cavalry.Percentage == 65.38m,
            $"{mode}: combat role breakdown mismatch (Infantry={report.RoleDistribution.Infantry.Count}/{report.RoleDistribution.Infantry.Percentage}%, Cavalry={report.RoleDistribution.Cavalry.Count}/{report.RoleDistribution.Cavalry.Percentage}%).");

        Require(report.TierDistribution.WeightedAverageCombatTier == 4.62m,
            $"{mode}: expected WeightedAverageCombatTier=4.62, got {report.TierDistribution.WeightedAverageCombatTier}.");

        var cultures = report.CultureDistribution.ToDictionary(c => c.CultureId ?? "<null>", StringComparer.Ordinal);
        Require(cultures["vlandia"].TotalResolvedCount == 20 && cultures["vlandia"].PercentageOfResolvedTroops == 68.97m,
            $"{mode}: Vlandia culture mismatch.");
        Require(cultures["mountain_bandits"].TotalResolvedCount == 7 && cultures["mountain_bandits"].PercentageOfResolvedTroops == 24.14m,
            $"{mode}: Mountain Bandits culture mismatch.");
        Require(cultures["aserai"].TotalResolvedCount == 1 && cultures["aserai"].PercentageOfResolvedTroops == 3.45m,
            $"{mode}: Aserai culture mismatch.");
        Require(cultures["khuzait"].TotalResolvedCount == 1 && cultures["khuzait"].PercentageOfResolvedTroops == 3.45m,
            $"{mode}: Khuzait culture mismatch.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
