using System.Diagnostics;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;
using CalradiaAI.Intelligence.Analysis;
using CalradiaAI.Intelligence.Models;

namespace CalradiaAI.Intelligence.Tests;

internal static class Program
{
    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("1. Empty roster produces zero totals, zero percentages, and null average tier", TestEmptyRoster),
            ("2. Single infantry unit produces 100% infantry and exact tier", TestSingleInfantryUnit),
            ("3. Mixed infantry/archer/crossbow/cavalry/horse-archer/mounted-crossbow roster", TestMixedCombatRoster),
            ("4. Multiple entries for the same StringId are deterministically aggregated", TestDuplicateAggregation),
            ("5. Unknown StringId is excluded from combat denominator and flagged in diagnostics", TestUnknownStringId),
            ("6. Hero entries count in HeroCount and are excluded from combat averages", TestHeroEntries),
            ("7. NonCombat entries count in NonCombatCount and are excluded from combat totals", TestNonCombatEntries),
            ("8. Template and Obsolete entries are separated and flagged", TestTemplateAndObsoleteEntries),
            ("9. Combat troop with Unknown role is counted in combat total and flagged", TestUnknownRoleCombatTroop),
            ("10. Combat troop with missing tier is excluded from average and never replaced with 0", TestMissingTierCombatTroop),
            ("11. Weighted average combat tier calculation across uneven stack sizes", TestWeightedAverageTier),
            ("12. Culture distribution preserves canonical IDs and explicit missing culture", TestCultureDistribution),
            ("13. Overlapping equipment capabilities count multi-capability troops in every applicable category", TestOverlappingCapabilities),
            ("14. Zero combat denominator produces finite 0 percentages without NaN or Infinity", TestZeroCombatDenominator),
            ("15. Negative count validation rejects invalid entry without poisoning totals", TestNegativeCountValidation),
            ("16. Empty StringId and null collection/entry validation", TestEmptyStringIdAndNullValidation),
            ("17. Zero count entries do not inflate totals or appear in troop breakdown", TestZeroCountDoesNotInflateTotals),
            ("18. Integer overflow detection on duplicate aggregation and overall total", TestIntegerOverflowDetection),
            ("19. Configurable ArmyCompositionProfile diagnostics trigger accurately", TestConfigurableProfileDiagnostics),
            ("20. No profile supplied produces zero profile diagnostics", TestNoProfileSupplied),
            ("21. Stable output ordering independent of input order", TestStableOutputOrdering),
            ("22. Deterministic repeated analysis and caller input immutability", TestDeterministicRepeatedAnalysisAndImmutability),
            ("23. Optional live Bannerlord v1.4.8.119303 dataset integration & timing check", TestLiveDatasetWhenPresent)
        }
        .Concat(RuntimeHeroAnalyzerTests.GetTests())
        .ToArray();

        foreach (var (name, run) in tests)
        {
            run();
            Console.WriteLine($"PASS  {name}");
        }

        Console.WriteLine($"ALL {tests.Length} INTELLIGENCE TESTS PASSED");
        return 0;
    }

    private static TroopRepository CreateSyntheticRepository()
    {
        var troops = new List<TroopDefinition>
        {
            MakeTroop("inf_shield_t5", "Imperial Legionary", "İmparatorluk Lejyoneri", "empire", TroopKind.CombatTroop, TroopRole.Infantry, 5,
                new TroopCapabilities(false, null, false, false, HasShield: true, HasPolearm: true, HasTwoHandedWeapon: false, HasThrowingWeapon: true, 3)),
            MakeTroop("inf_shock_t4", "Menavliaton", "Menavliaton", "empire", TroopKind.CombatTroop, TroopRole.Infantry, 4,
                new TroopCapabilities(false, null, false, false, HasShield: false, HasPolearm: true, HasTwoHandedWeapon: true, HasThrowingWeapon: false, 2)),
            MakeTroop("arc_fian_t6", "Battanian Fian Champion", "Batanya Fian Şampiyonu", "battania", TroopKind.CombatTroop, TroopRole.Archer, 6,
                new TroopCapabilities(false, null, HasBow: true, false, false, false, HasTwoHandedWeapon: true, false, 3)),
            MakeTroop("xbow_sharp_t5", "Vlandian Sharpshooter", "Vlandiya Keskin Nişancısı", "vlandia", TroopKind.CombatTroop, TroopRole.Crossbowman, 5,
                new TroopCapabilities(false, null, false, HasCrossbow: true, HasShield: true, false, false, false, 3)),
            MakeTroop("cav_cata_t6", "Imperial Elite Cataphract", "İmparatorluk Elit Katafraktı", "empire", TroopKind.CombatTroop, TroopRole.Cavalry, 6,
                new TroopCapabilities(HasMount: true, "Horse", false, false, HasShield: true, HasPolearm: true, false, false, 3)),
            MakeTroop("cav_camel_t5", "Jawwal Bedouin", "Cevval Bedevisi", "aserai", TroopKind.CombatTroop, TroopRole.Cavalry, 5,
                new TroopCapabilities(HasMount: true, "Camel", false, false, HasShield: true, HasPolearm: true, false, HasThrowingWeapon: true, 3)),
            MakeTroop("ha_khan_t6", "Khuzait Khan's Guard", "Kuzait Han Muhafızı", "khuzait", TroopKind.CombatTroop, TroopRole.HorseArcher, 6,
                new TroopCapabilities(HasMount: true, "Horse", HasBow: true, false, false, HasPolearm: true, false, false, 3)),
            MakeTroop("mxb_guard_t4", "Imperial Caravan Guard", "İmparatorluk Kervan Muhafızı", "empire", TroopKind.CombatTroop, TroopRole.MountedCrossbowman, 4,
                new TroopCapabilities(HasMount: true, "Horse", false, HasCrossbow: true, false, HasPolearm: true, false, false, 3)),
            MakeTroop("combat_unknown_role", "Mixed Skirmisher", "Karma Avcı", "empire", TroopKind.CombatTroop, TroopRole.Unknown, 3,
                new TroopCapabilities(false, null, HasBow: true, false, false, false, false, false, 2)),
            MakeTroop("combat_missing_tier", "Unleveled Soldier", "Seviyesiz Asker", null, TroopKind.CombatTroop, TroopRole.Infantry, null,
                new TroopCapabilities(false, null, false, false, HasShield: true, false, false, false, 1)),
            MakeTroop("hero_geralt", "Geralt", "Geralt", "empire", TroopKind.Hero, TroopRole.Special, 0,
                new TroopCapabilities(HasMount: true, "Horse", false, false, false, false, HasTwoHandedWeapon: true, false, 1), isHero: true),
            MakeTroop("npc_villager", "Imperial Villager", "İmparatorluk Köylüsü", "empire", TroopKind.NonCombat, TroopRole.Unknown, 1,
                new TroopCapabilities(false, null, false, false, false, false, false, false, 1)),
            MakeTroop("tpl_fighter", "Fighter Template", "Savaşçı Şablonu", "empire", TroopKind.Template, TroopRole.Unknown, 2,
                new TroopCapabilities(false, null, false, false, false, false, false, false, 1), isTemplate: true),
            MakeTroop("obs_huskarl", "Huscarl", "Huskarl", "sturgia", TroopKind.Obsolete, TroopRole.Unknown, 4,
                new TroopCapabilities(false, null, false, false, HasShield: true, false, false, false, 1), isObsolete: true)
        };

        var cultures = new[]
        {
            MakeCulture("empire", "Empire"),
            MakeCulture("battania", "Battania"),
            MakeCulture("vlandia", "Vlandia"),
            MakeCulture("aserai", "Aserai"),
            MakeCulture("khuzait", "Khuzait"),
            MakeCulture("sturgia", "Sturgia")
        };

        var locs = new List<TroopLocalization>();
        foreach (var (id, en, tr) in new[]
        {
            ("inf_shield_t5", "Imperial Legionary", "İmparatorluk Lejyoneri"),
            ("inf_shock_t4", "Menavliaton", "Menavliaton"),
            ("arc_fian_t6", "Battanian Fian Champion", "Batanya Fian Şampiyonu"),
            ("xbow_sharp_t5", "Vlandian Sharpshooter", "Vlandiya Keskin Nişancısı"),
            ("cav_cata_t6", "Imperial Elite Cataphract", "İmparatorluk Elit Katafraktı"),
            ("cav_camel_t5", "Jawwal Bedouin", "Cevval Bedevisi"),
            ("ha_khan_t6", "Khuzait Khan's Guard", "Kuzait Han Muhafızı"),
            ("mxb_guard_t4", "Imperial Caravan Guard", "İmparatorluk Kervan Muhafızı"),
            ("combat_unknown_role", "Mixed Skirmisher", "Karma Avcı"),
            ("combat_missing_tier", "Unleveled Soldier", "Seviyesiz Asker"),
            ("hero_geralt", "Geralt", "Geralt"),
            ("npc_villager", "Imperial Villager", "İmparatorluk Köylüsü"),
            ("tpl_fighter", "Fighter Template", "Savaşçı Şablonu"),
            ("obs_huskarl", "Huscarl", "Huskarl")
        })
        {
            locs.Add(new TroopLocalization(id, null, "en", en, "Synthetic"));
            locs.Add(new TroopLocalization(id, null, "tr", tr, "Synthetic"));
        }

        var manifest = new GameDataManifest(
            GameDataSchema.CurrentVersion,
            GameDataSchema.SupportedGameVersion,
            GameDataSchema.SupportedCompileChangeset,
            new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero),
            "SYNTHETIC_INTEL_DATASET_HASH",
            false,
            Array.Empty<SourceModuleInfo>(),
            new ExtractionStatistics(troops.Count, troops.Count - 1, 1, 0, 10, 1, 1, 1, cultures.Length, 0, 0, 0, locs.Count, 0, 0, 0, 0, 0, 0, new Dictionary<string, int>()),
            Array.Empty<DataDiagnostic>());

        var dataset = new GameDataDataset(
            manifest,
            cultures,
            Array.Empty<ItemDefinition>(),
            Array.Empty<EquipmentRosterDefinition>(),
            Array.Empty<SkillSetDefinition>(),
            troops,
            locs);

        return new TroopRepository(dataset);
    }

    private static void TestEmptyRoster()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(Array.Empty<PartyRosterEntry>());

        Require(report.IsInputValid, "Empty roster is valid input.");
        Require(report.Totals.TotalReportedRosterCount == 0 && report.Totals.CombatTroopCount == 0, "Totals must all be 0.");
        Require(report.RoleDistribution.Denominator == 0 && report.RoleDistribution.Infantry.Percentage == 0m, "Role percentage must be 0.");
        Require(report.TierDistribution.WeightedAverageCombatTier is null && report.TierDistribution.TierCoveragePercentage == 0m,
            "Average tier must be null on empty roster.");
        Require(report.TroopBreakdown.Count == 0 && report.CultureDistribution.Count == 0, "Breakdowns must be empty.");
    }

    private static void TestSingleInfantryUnit()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[] { new PartyRosterEntry("inf_shield_t5", 20) });

        Require(report.IsInputValid, "Single infantry must be valid.");
        Require(report.Totals.TotalReportedRosterCount == 20 && report.Totals.CombatTroopCount == 20, "Totals mismatch.");
        Require(report.RoleDistribution.Infantry.Count == 20 && report.RoleDistribution.Infantry.Percentage == 100m, "Expected 100% infantry.");
        Require(report.TierDistribution.WeightedAverageCombatTier == 5.00m && report.TierDistribution.TierCoveragePercentage == 100m,
            "Expected average tier 5.00 with 100% coverage.");
        Require(report.TroopBreakdown.Count == 1 && report.TroopBreakdown[0].LocalizedName == "İmparatorluk Lejyoneri",
            "Breakdown localized name mismatch.");
    }

    private static void TestMixedCombatRoster()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 40),
            new PartyRosterEntry("arc_fian_t6", 20),
            new PartyRosterEntry("xbow_sharp_t5", 10),
            new PartyRosterEntry("cav_cata_t6", 15),
            new PartyRosterEntry("ha_khan_t6", 10),
            new PartyRosterEntry("mxb_guard_t4", 5)
        });

        Require(report.Totals.CombatTroopCount == 100, "Expected 100 combat troops.");
        Require(report.RoleDistribution.Infantry.Percentage == 40m, "Infantry % mismatch.");
        Require(report.RoleDistribution.Archer.Percentage == 20m, "Archer % mismatch.");
        Require(report.RoleDistribution.Crossbowman.Percentage == 10m, "Crossbowman % mismatch.");
        Require(report.RoleDistribution.Cavalry.Percentage == 15m, "Cavalry % mismatch.");
        Require(report.RoleDistribution.HorseArcher.Percentage == 10m, "HorseArcher % mismatch.");
        Require(report.RoleDistribution.MountedCrossbowman.Percentage == 5m, "MountedCrossbowman % mismatch.");
        Require(report.RoleDistribution.RangedCombatCount == 45, "Ranged combat sum mismatch.");
        Require(report.RoleDistribution.MountedCombatCount == 30, "Mounted combat sum mismatch.");
    }

    private static void TestDuplicateAggregation()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 7),
            new PartyRosterEntry("arc_fian_t6", 5),
            new PartyRosterEntry("inf_shield_t5", 13)
        });

        Require(report.IsInputValid && report.Totals.CombatTroopCount == 25, "Duplicate aggregation total mismatch.");
        Require(report.TroopBreakdown.Count == 2, "Duplicate StringId must merge into single breakdown row.");
        Require(report.TroopBreakdown.Single(b => b.StringId == "inf_shield_t5").Count == 20, "Merged stack count mismatch.");
    }

    private static void TestUnknownStringId()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 10),
            new PartyRosterEntry("modded_unknown_troop", 5)
        });

        Require(report.IsInputValid, "Unknown StringId is a data-quality warning, not an input error.");
        Require(report.Totals.TotalReportedRosterCount == 15 &&
                report.Totals.ResolvedTroopCount == 10 &&
                report.Totals.UnresolvedTroopCount == 5 &&
                report.Totals.CombatTroopCount == 10,
            "Unknown StringId must NOT be counted in CombatTroopCount.");
        Require(report.RoleDistribution.Denominator == 10 && report.RoleDistribution.Infantry.Percentage == 100m,
            "Combat denominator must exclude unknown StringIds.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "UnresolvedTroopId" && d.TroopStringId == "modded_unknown_troop" && d.AffectedCount == 5),
            "Missing UnresolvedTroopId diagnostic.");
        var row = report.TroopBreakdown.Single(b => b.StringId == "modded_unknown_troop");
        Require(!row.IsResolved && row.Kind is null && row.Role is null && row.LocalizedName is null,
            "Unresolved breakdown entry must keep metadata null.");
    }

    private static void TestHeroEntries()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("hero_geralt", 1),
            new PartyRosterEntry("inf_shield_t5", 10)
        });

        Require(report.Totals.TotalReportedRosterCount == 11 &&
                report.Totals.CombatTroopCount == 10 &&
                report.Totals.HeroCount == 1,
            "Hero must count in HeroCount and not CombatTroopCount.");
        Require(report.RoleDistribution.Denominator == 10 && report.RoleDistribution.Special.Count == 0,
            "Hero must not inflate combat-role denominator or Special combat count.");
        Require(report.TierDistribution.WeightedAverageCombatTier == 5.00m,
            "Hero tier 0 must NOT drag down combat average tier.");
    }

    private static void TestNonCombatEntries()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("npc_villager", 8),
            new PartyRosterEntry("inf_shield_t5", 12)
        });

        Require(report.Totals.NonCombatCount == 8 && report.Totals.CombatTroopCount == 12 && report.Totals.ResolvedTroopCount == 20,
            "NonCombat count mismatch.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "NonCombatCharacterInRoster" && d.AffectedCount == 8),
            "Expected NonCombatCharacterInRoster diagnostic.");
    }

    private static void TestTemplateAndObsoleteEntries()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("tpl_fighter", 3),
            new PartyRosterEntry("obs_huskarl", 4),
            new PartyRosterEntry("inf_shield_t5", 10)
        });

        Require(report.Totals.TemplateCount == 3 &&
                report.Totals.ObsoleteCount == 4 &&
                report.Totals.CombatTroopCount == 10 &&
                report.Totals.ResolvedTroopCount == 17,
            "Template/Obsolete totals mismatch.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "TemplateCharacterInRoster"), "Missing template diagnostic.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "ObsoleteCharacterInRoster"), "Missing obsolete diagnostic.");
    }

    private static void TestUnknownRoleCombatTroop()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 15),
            new PartyRosterEntry("combat_unknown_role", 5)
        });

        Require(report.Totals.CombatTroopCount == 20, "Unknown-role combat troop is still a combat troop.");
        Require(report.RoleDistribution.Unknown.Count == 5 && report.RoleDistribution.Unknown.Percentage == 25m,
            "Expected 25% Unknown combat role.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "UnknownCombatRole" && d.TroopStringId == "combat_unknown_role"),
            "Expected UnknownCombatRole diagnostic.");
    }

    private static void TestMissingTierCombatTroop()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 6),
            new PartyRosterEntry("combat_missing_tier", 4)
        });

        Require(report.TierDistribution.CombatTroopDenominator == 10 &&
                report.TierDistribution.KnownTierCombatTroopCount == 6 &&
                report.TierDistribution.MissingTierCombatTroopCount == 4,
            "Missing tier counts mismatch.");
        Require(report.TierDistribution.WeightedAverageCombatTier == 5.00m,
            "Missing tier must NOT be treated as 0 (average must remain 5.00, not 3.00).");
        Require(report.TierDistribution.TierCoveragePercentage == 60.00m,
            $"Expected 60.00% tier coverage, got {report.TierDistribution.TierCoveragePercentage}.");
        Require(report.DataQualityDiagnostics.Any(d => d.Code == "MissingCombatTroopTier" && d.AffectedCount == 4),
            "Expected MissingCombatTroopTier diagnostic.");
    }

    private static void TestWeightedAverageTier()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        // (10 * 4 + 30 * 6) / 40 = 220 / 40 = 5.50
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shock_t4", 10),
            new PartyRosterEntry("cav_cata_t6", 30)
        });

        Require(report.TierDistribution.WeightedAverageCombatTier == 5.50m,
            $"Expected weighted average tier 5.50, got {report.TierDistribution.WeightedAverageCombatTier}.");
        Require(report.TierDistribution.CountsByTier.Count == 2 &&
                report.TierDistribution.CountsByTier[0].Tier == 4 &&
                report.TierDistribution.CountsByTier[0].Count == 10 &&
                report.TierDistribution.CountsByTier[1].Tier == 6 &&
                report.TierDistribution.CountsByTier[1].Count == 30,
            "Tier buckets mismatch.");
    }

    private static void TestCultureDistribution()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 10),
            new PartyRosterEntry("hero_geralt", 1),
            new PartyRosterEntry("arc_fian_t6", 5),
            new PartyRosterEntry("combat_missing_tier", 4) // CultureId = null
        });

        Require(report.CultureDistribution.Count == 3, $"Expected 3 culture entries, got {report.CultureDistribution.Count}.");
        var emp = report.CultureDistribution.Single(c => c.CultureId == "empire");
        Require(emp.TotalResolvedCount == 11 && emp.CombatTroopCount == 10 && !emp.IsUnknownOrMissing, "Empire culture counts mismatch.");
        var missing = report.CultureDistribution.Single(c => c.CultureId is null);
        Require(missing.IsUnknownOrMissing && missing.TotalResolvedCount == 4 && missing.CombatTroopCount == 4,
            "Missing culture must be explicitly represented.");
    }

    private static void TestOverlappingCapabilities()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        // cav_camel_t5 has Mount(Camel) + Shield + Polearm + ThrowingWeapon (all 4 overlap!)
        // arc_fian_t6 has Bow + TwoHandedWeapon
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("cav_camel_t5", 10),
            new PartyRosterEntry("arc_fian_t6", 10)
        });

        var cap = report.CapabilityDistribution;
        Require(cap.CombatTroopDenominator == 20, "Capability denominator mismatch.");
        Require(cap.MountedCount == 10 && cap.MountedPercentage == 50m, "Mounted capability mismatch.");
        Require(cap.CamelMountedCount == 10 && cap.CamelMountedPercentage == 50m, "Camel capability mismatch.");
        Require(cap.ShieldUsersCount == 10 && cap.PolearmUsersCount == 10 && cap.ThrowingWeaponUsersCount == 10,
            "Overlapping capabilities on cav_camel_t5 must all count 10.");
        Require(cap.BowUsersCount == 10 && cap.TwoHandedWeaponUsersCount == 10,
            "Overlapping capabilities on arc_fian_t6 must both count 10.");
    }

    private static void TestZeroCombatDenominator()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("hero_geralt", 2),
            new PartyRosterEntry("npc_villager", 5),
            new PartyRosterEntry("unknown_mod_unit", 3)
        });

        Require(report.Totals.TotalReportedRosterCount == 10 && report.Totals.CombatTroopCount == 0,
            "Expected 0 combat troops.");
        Require(report.RoleDistribution.Entries.All(e => e.Count == 0 && e.Percentage == 0m),
            "All role percentages must safely be 0 when denominator is 0.");
        Require(report.TierDistribution.WeightedAverageCombatTier is null && report.TierDistribution.TierCoveragePercentage == 0m,
            "Tier average must be null and coverage 0 when denominator is 0.");
        Require(report.CapabilityDistribution.MountedPercentage == 0m && report.CapabilityDistribution.ShieldUsersPercentage == 0m,
            "Capability percentages must safely be 0.");
    }

    private static void TestNegativeCountValidation()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 10),
            new PartyRosterEntry("arc_fian_t6", -4)
        });

        Require(!report.IsInputValid, "Negative count must make IsInputValid=false.");
        Require(report.InputValidationErrors.Any(e => e.Code == "NegativeTroopCount" && e.TroopStringId == "arc_fian_t6"),
            "Missing NegativeTroopCount error.");
        Require(report.Totals.CombatTroopCount == 10 && report.Totals.TotalReportedRosterCount == 10,
            "Invalid negative entry must not poison valid totals.");
    }

    private static void TestEmptyStringIdAndNullValidation()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());

        // Null request -> ArgumentNullException
        var threw = false;
        try { analyzer.Analyze((ArmyAnalysisRequest)null!); }
        catch (ArgumentNullException) { threw = true; }
        Require(threw, "Analyze(null request) must throw ArgumentNullException.");

        // Null Entries collection
        var nullReport = analyzer.Analyze((IReadOnlyList<PartyRosterEntry>?)null);
        Require(!nullReport.IsInputValid && nullReport.InputValidationErrors.Any(e => e.Code == "NullRosterEntries"),
            "Null Entries collection must record NullRosterEntries error.");

        // Null item + empty/whitespace StringId
        var badItems = new PartyRosterEntry[]
        {
            null!,
            new("", 5),
            new("   ", 3),
            new("inf_shield_t5", 2)
        };
        var itemReport = analyzer.Analyze(badItems);
        Require(!itemReport.IsInputValid, "Invalid items must fail validation.");
        Require(itemReport.InputValidationErrors.Count(e => e.Code == "NullRosterEntry") == 1, "Expected 1 NullRosterEntry.");
        Require(itemReport.InputValidationErrors.Count(e => e.Code == "EmptyTroopStringId") == 2, "Expected 2 EmptyTroopStringId.");
        Require(itemReport.Totals.CombatTroopCount == 2, "Valid entry should still be counted cleanly.");
    }

    private static void TestZeroCountDoesNotInflateTotals()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", 10),
            new PartyRosterEntry("arc_fian_t6", 0),
            new PartyRosterEntry("unknown_zero_id", 0)
        });

        Require(report.IsInputValid, "Zero counts are valid no-op entries.");
        Require(report.Totals.TotalReportedRosterCount == 10 &&
                report.Totals.CombatTroopCount == 10 &&
                report.Totals.UnresolvedTroopCount == 0 &&
                report.TroopBreakdown.Count == 1,
            "Zero-count entries must not inflate totals or breakdown.");
    }

    private static void TestIntegerOverflowDetection()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());

        // 1. Duplicate StringId overflow
        var dupOverflow = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", int.MaxValue),
            new PartyRosterEntry("inf_shield_t5", 1)
        });
        Require(!dupOverflow.IsInputValid && dupOverflow.InputValidationErrors.Any(e => e.Code == "TroopCountOverflow"),
            "Duplicate stack overflow must be caught via checked arithmetic.");

        // 2. Total across distinct troops overflow
        var totalOverflow = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shield_t5", int.MaxValue),
            new PartyRosterEntry("arc_fian_t6", 5)
        });
        Require(!totalOverflow.IsInputValid && totalOverflow.InputValidationErrors.Any(e => e.Code == "RosterTotalOverflow"),
            "Cross-troop total overflow must be caught via checked arithmetic.");
    }

    private static void TestConfigurableProfileDiagnostics()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var profile = new ArmyCompositionProfile(
            ProfileName: "BalancedFieldArmy",
            MinInfantryPercentage: 30m,
            MinArcherPercentage: 25m,
            MinMountedPercentage: 20m,
            MaxUnknownRolePercentage: 5m,
            MinAverageCombatTier: 5.0m);

        // Roster: 10 infantry (T4, 50%), 2 archer (T6, 10%), 0 mounted (0%), 8 unknown role (T3, 40%) -> avg tier = (40+12+24)/20 = 3.80
        var report = analyzer.Analyze(new[]
        {
            new PartyRosterEntry("inf_shock_t4", 10),
            new PartyRosterEntry("arc_fian_t6", 2),
            new PartyRosterEntry("combat_unknown_role", 8)
        }, profile);

        Require(report.ProfileName == "BalancedFieldArmy", "ProfileName not preserved.");
        var ruleIds = report.ProfileDiagnostics.Select(d => d.RuleId).ToHashSet(StringComparer.Ordinal);
        Require(!ruleIds.Contains("PROFILE_MIN_INFANTRY_PCT"), "Infantry 50% meets 30% threshold and should not trigger.");
        Require(ruleIds.Contains("PROFILE_MIN_ARCHER_PCT"), "Archer 10% < 25% must trigger.");
        Require(ruleIds.Contains("PROFILE_MIN_MOUNTED_PCT"), "Mounted 0% < 20% must trigger.");
        Require(ruleIds.Contains("PROFILE_MAX_UNKNOWN_ROLE_PCT"), "Unknown role 40% > 5% must trigger.");
        Require(ruleIds.Contains("PROFILE_MIN_AVG_COMBAT_TIER"), "Avg tier 3.80 < 5.00 must trigger.");

        // Verify insufficient combat troops behavior
        var smallReport = analyzer.Analyze(
            new[] { new PartyRosterEntry("hero_geralt", 1) },
            profile);
        Require(smallReport.ProfileDiagnostics.Count == 1 &&
                smallReport.ProfileDiagnostics[0].RuleId == "PROFILE_INSUFFICIENT_COMBAT_TROOPS",
            "Zero combat troops should emit PROFILE_INSUFFICIENT_COMBAT_TROOPS rather than spurious threshold failures.");
    }

    private static void TestNoProfileSupplied()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var report = analyzer.Analyze(new[] { new PartyRosterEntry("inf_shield_t5", 10) });

        Require(report.ProfileName is null && report.ProfileDiagnostics.Count == 0,
            "No profile supplied must emit 0 profile diagnostics.");
    }

    private static void TestStableOutputOrdering()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());

        var orderA = new[]
        {
            new PartyRosterEntry("arc_fian_t6", 10),
            new PartyRosterEntry("inf_shield_t5", 10),
            new PartyRosterEntry("cav_cata_t6", 15),
            new PartyRosterEntry("unknown_z", 3),
            new PartyRosterEntry("unknown_a", 3)
        };

        var orderB = orderA.Reverse().ToArray();

        var reportA = analyzer.Analyze(orderA);
        var reportB = analyzer.Analyze(orderB);

        Require(reportA.TroopBreakdown.Select(b => b.StringId).SequenceEqual(reportB.TroopBreakdown.Select(b => b.StringId)),
            "TroopBreakdown ordering must be independent of input order.");
        Require(reportA.CultureDistribution.Select(c => c.CultureId).SequenceEqual(reportB.CultureDistribution.Select(c => c.CultureId)),
            "CultureDistribution ordering must be independent of input order.");
        Require(reportA.TierDistribution.CountsByTier.SequenceEqual(reportB.TierDistribution.CountsByTier),
            "TierDistribution ordering must be independent of input order.");
    }

    private static void TestDeterministicRepeatedAnalysisAndImmutability()
    {
        var analyzer = new PartyCompositionAnalyzer(CreateSyntheticRepository());
        var callerList = new List<PartyRosterEntry>
        {
            new("inf_shield_t5", 12),
            new("arc_fian_t6", 8),
            new("inf_shield_t5", 3)
        };
        var snapshotBefore = callerList.ToArray();

        var r1 = analyzer.Analyze(callerList);
        var r2 = analyzer.Analyze(callerList);

        Require(callerList.SequenceEqual(snapshotBefore), "Analyzer must never mutate caller input list.");
        Require(r1.Totals == r2.Totals &&
                r1.TierDistribution.WeightedAverageCombatTier == r2.TierDistribution.WeightedAverageCombatTier &&
                r1.TroopBreakdown.SequenceEqual(r2.TroopBreakdown),
            "Repeated analysis must be 100% deterministic.");
    }

    private static void TestLiveDatasetWhenPresent()
    {
        var datasetPath = GameDataStore.GetDatasetFilePath(
            GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion));
        if (!File.Exists(datasetPath))
        {
            Console.WriteLine("INFO  Generated v1.4.8.119303 gamedata.json not found in LocalAppData; skipping live intelligence check.");
            return;
        }

        var dataset = GameDataStore.Load(datasetPath);
        var repo = new TroopRepository(dataset);
        var analyzer = new PartyCompositionAnalyzer(repo);

        var roster = new[]
        {
            new PartyRosterEntry("main_hero", 1),
            new PartyRosterEntry("imperial_legionary", 35),
            new PartyRosterEntry("battanian_fian_champion", 25),
            new PartyRosterEntry("vlandian_sharpshooter", 15),
            new PartyRosterEntry("imperial_elite_cataphract", 20),
            new PartyRosterEntry("khuzait_khans_guard", 15),
            new PartyRosterEntry("caravan_guard_empire", 5),
            new PartyRosterEntry("ghilman_tier_3", 5)
        };

        var profile = new ArmyCompositionProfile(
            ProfileName: "FieldCampaignCheck",
            MinInfantryPercentage: 25m,
            MinRangedPercentage: 30m,
            MinMountedPercentage: 25m,
            MaxUnknownRolePercentage: 0m,
            MinAverageCombatTier: 5.0m);

        // Warmup + 1,000 repeated analyses for timing measurement
        var report = analyzer.Analyze(roster, profile, "tr");
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            _ = analyzer.Analyze(roster, profile, "tr");
        }
        sw.Stop();

        Require(report.IsInputValid, "Live roster analysis must be valid.");
        Require(report.Totals.TotalReportedRosterCount == 121 &&
                report.Totals.CombatTroopCount == 120 &&
                report.Totals.HeroCount == 1 &&
                report.Totals.UnresolvedTroopCount == 0,
            $"Unexpected live totals: {report.Totals}");
        Require(report.RoleDistribution.MountedCrossbowman.Count == 5, "Expected 5 MountedCrossbowman (caravan_guard_empire).");
        Require(report.CapabilityDistribution.CamelMountedCount == 5, "Expected 5 CamelMountedCount (ghilman_tier_3).");
        Require(report.ProfileDiagnostics.Count == 0, $"Balanced live army should pass all thresholds; got {report.ProfileDiagnostics.Count} diagnostics.");

        Console.WriteLine(
            $"PERF  Live Intelligence Analysis: 1000 analyses of 121-troop army = {sw.Elapsed.TotalMilliseconds:F2} ms ({sw.Elapsed.TotalMicroseconds / 1000.0:F2} us/analysis)");
    }

    private static TroopDefinition MakeTroop(
        string id,
        string nameEn,
        string nameTr,
        string? cultureId,
        TroopKind kind,
        TroopRole role,
        int? tier,
        TroopCapabilities capabilities,
        bool isHero = false,
        bool isTemplate = false,
        bool isObsolete = false) =>
        new(
            StringId: id,
            SourceModule: "Synthetic",
            SourceFile: "synthetic.xml",
            GameScope: isObsolete ? "Obsolete" : "Singleplayer",
            RawName: nameEn,
            LocalizationKey: null,
            FallbackNameEn: nameEn,
            CultureId: cultureId,
            Occupation: kind == TroopKind.CombatTroop ? "Soldier" : (isHero ? "Lord" : "Villager"),
            DefaultFormationGroup: role.ToString(),
            TroopKind: kind,
            TroopRole: role,
            ClassificationNote: null,
            Level: tier.HasValue && !isHero ? (tier.Value * 5) + 1 : null,
            DerivedBaseTier: tier,
            IsHero: isHero,
            IsTemplate: isTemplate,
            IsBasicTroop: false,
            IsFemale: false,
            IsObsolete: isObsolete,
            IsMercenary: false,
            IsHiddenInEncyclopedia: false,
            UpgradeRequiresItemCategory: null,
            Capabilities: capabilities,
            Skills: new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>()),
            EquipmentSets: Array.Empty<TroopEquipmentSet>(),
            UpgradeTargets: Array.Empty<TroopUpgradeTarget>());

    private static CultureDefinition MakeCulture(string id, string nameEn) =>
        new(id, "Synthetic", "spcultures.xml", nameEn, null, nameEn, true, false, null, null, null, null);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
