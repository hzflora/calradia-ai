using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;

namespace CalradiaAI.GameData.Tests;

internal static class EntityResolutionAndUpgradeTests
{
    public static (string Name, Action Run)[] GetTests() =>
    [
        ("TroopEntityResolver exact, Turkish case-insensitive, diacritic, alias (Vlandiya/Vlandia/valandiya), fuzzy, and unknown resolution", TestSingleEntityMatchingStages),
        ("TroopEntityResolver explicit ambiguity for multi-match Eşkıya without arbitrary selection", TestAmbiguousEskiyaHandling),
        ("TroopEntityResolver multi-entity questions (/, comma, ve) and partial resolution preservation", TestMultiEntityAndPartialResolution),
        ("UpgradeTreeService direct targets vs descendants separation, duplicate edge deduplication, zero upgrades, and cycle safety", TestUpgradeGraphSemanticsAndDuplicateEdges),
        ("Live Bannerlord v1.4.8.119303 catalog resolution of 'valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?'", TestLiveCatalogRealWhisperFailureQuery),
        ("Turkish Unicode preservation & bounded intra-word '?' / U+FFFD recovery (Vlandiya Öncüsü, Eşkıya, ÇÖĞÜŞ, İmparatorluk)", TestTurkishUnicodeAndBoundedCorruptionRecovery)
    ];

    private static TroopRepository CreateSyntheticCatalog()
    {
        var manifest = new GameDataManifest(
            SchemaVersion: 1,
            GameVersion: "v1.4.8.119303",
            CompileChangeset: "119303",
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            ContentHashSha256: "synthetic-entity-test",
            IncludesCustomBattle: false,
            Modules: Array.Empty<SourceModuleInfo>(),
            Statistics: new ExtractionStatistics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, new Dictionary<string, int>()),
            Diagnostics: Array.Empty<DataDiagnostic>());

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "{=v}Vlandia", "v", "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("mountain_bandits", "SandBoxCore", "spcultures.xml", "{=mb}Mountain Bandits", "mb", "Mountain Bandits", false, true, null, null, null, null),
            new CultureDefinition("neutral_culture", "SandBoxCore", "spcultures.xml", "{=nc}Neutral", "nc", "Neutral", false, false, null, null, null, null)
        };

        var troops = new[]
        {
            MakeTroop("vlandian_light_cavalry", "Vlandian Light Cavalry", "vlandia", TroopRole.Cavalry, 4,
                new[] { new TroopUpgradeTarget("vlandian_vanguard", "war_horse") }),
            MakeTroop("vlandian_vanguard", "Vlandian Vanguard", "vlandia", TroopRole.Cavalry, 5,
                Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("vlandian_champion", "Vlandian Champion", "vlandia", TroopRole.Cavalry, 5,
                new[] { new TroopUpgradeTarget("vlandian_banner_knight", "war_horse") }),
            MakeTroop("vlandian_banner_knight", "Vlandian Banner Knight", "vlandia", TroopRole.Cavalry, 6,
                Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("mountain_bandits_chief", "Highwayman", "mountain_bandits", TroopRole.Cavalry, 4,
                new[] { new TroopUpgradeTarget("vlandian_champion", null) }),
            MakeTroop("gangster_1", "Thug", "neutral_culture", TroopRole.Infantry, 1,
                new[] { new TroopUpgradeTarget("gangster_2", null) }),
            MakeTroop("gangster_2", "Expert Thug", "neutral_culture", TroopRole.Infantry, 2,
                Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("betting_fraud_thug_male", "Thug", "neutral_culture", TroopRole.Infantry, 3,
                Array.Empty<TroopUpgradeTarget>()),
            // Duplicate edge + missing target + cycle test troops
            MakeTroop("dup_source", "Duplicate Source", "vlandia", TroopRole.Infantry, 1,
                new[]
                {
                    new TroopUpgradeTarget("vlandian_vanguard", null),
                    new TroopUpgradeTarget("vlandian_vanguard", null),
                    new TroopUpgradeTarget("nonexistent_troop_id", null)
                }),
            MakeTroop("cycle_a", "Cycle A", "vlandia", TroopRole.Infantry, 1,
                new[] { new TroopUpgradeTarget("cycle_b", null) }),
            MakeTroop("cycle_b", "Cycle B", "vlandia", TroopRole.Infantry, 2,
                new[] { new TroopUpgradeTarget("cycle_a", null) })
        };

        var locs = new[]
        {
            new TroopLocalization("vlandian_light_cavalry", "k1", "tr", "Vlandiya Hafif Süvarisi", "SandBoxCore"),
            new TroopLocalization("vlandian_vanguard", "k2", "tr", "Vlandiya Öncüsü", "SandBoxCore"),
            new TroopLocalization("vlandian_champion", "k3", "tr", "Vlandiya Şampiyonu", "SandBoxCore"),
            new TroopLocalization("vlandian_banner_knight", "k4", "tr", "Vlandiya Sancak Şövalyesi", "SandBoxCore"),
            new TroopLocalization("mountain_bandits_chief", "k5", "tr", "Eşkıya", "SandBoxCore"),
            new TroopLocalization("gangster_1", "k6", "tr", "Eşkıya", "SandBoxCore"),
            new TroopLocalization("gangster_2", "k7", "tr", "Uzman Eşkıya", "SandBoxCore"),
            new TroopLocalization("betting_fraud_thug_male", "k8", "tr", "Eşkıya", "SandBoxCore")
        };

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

    private static TroopDefinition MakeTroop(
        string id,
        string nameEn,
        string cultureId,
        TroopRole role,
        int tier,
        IReadOnlyList<TroopUpgradeTarget> upgrades) =>
        new(
            StringId: id,
            SourceModule: "SandBoxCore",
            SourceFile: "spnpccharacters.xml",
            GameScope: "Singleplayer",
            RawName: nameEn,
            LocalizationKey: null,
            FallbackNameEn: nameEn,
            CultureId: cultureId,
            Occupation: "Soldier",
            DefaultFormationGroup: role.ToString(),
            TroopKind: TroopKind.CombatTroop,
            TroopRole: role,
            ClassificationNote: null,
            Level: tier * 5 + 1,
            DerivedBaseTier: tier,
            IsHero: false,
            IsTemplate: false,
            IsBasicTroop: false,
            IsFemale: false,
            IsObsolete: false,
            IsMercenary: false,
            IsHiddenInEncyclopedia: false,
            UpgradeRequiresItemCategory: null,
            Capabilities: new TroopCapabilities(false, null, false, false, false, false, false, false, 1),
            Skills: new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>()),
            EquipmentSets: Array.Empty<TroopEquipmentSet>(),
            UpgradeTargets: upgrades);

    private static Func<string, string?> CultureResolver => id => id switch
    {
        "vlandia" => "Vlandiya",
        "mountain_bandits" => "Dağ Haydutları",
        "neutral_culture" => "Tarafsız",
        _ => id
    };

    private static void TestSingleEntityMatchingStages()
    {
        var repo = CreateSyntheticCatalog();
        var resolver = new TroopEntityResolver(repo, CultureResolver);

        // 1. Exact ID & Exact TR canonical name
        var byId = resolver.ResolveExpression("vlandian_vanguard");
        Require(byId.MatchKind == EntityMatchKind.Exact && byId.ResolvedTroop?.StringId == "vlandian_vanguard", "Exact ID failed.");

        var exactTr = resolver.ResolveExpression("Vlandiya Öncüsü");
        Require(exactTr.MatchKind == EntityMatchKind.Exact && exactTr.ResolvedTroop?.StringId == "vlandian_vanguard", "Exact TR failed.");

        // 2. Turkish case-insensitive ("VLANDİYA ÖNCÜSÜ")
        var upperTr = resolver.ResolveExpression("VLANDİYA ÖNCÜSÜ");
        Require(upperTr.MatchKind == EntityMatchKind.StrongNormalized && upperTr.ResolvedTroop?.StringId == "vlandian_vanguard",
            $"Turkish case-insensitive failed: {upperTr.MatchKind}");

        // 3. Diacritic normalization ("vlandiya oncusu")
        var diacritic = resolver.ResolveExpression("vlandiya oncusu");
        Require(diacritic.MatchKind == EntityMatchKind.StrongNormalized && diacritic.ResolvedTroop?.StringId == "vlandian_vanguard",
            $"Diacritic normalization failed: {diacritic.MatchKind}");

        // 4. Alias matching ("valandiya öncüsü" & "Vlandia Öncüsü")
        var aliasTroop = resolver.ResolveExpression("valandiya öncüsü");
        Require(aliasTroop.MatchKind == EntityMatchKind.Alias && aliasTroop.ResolvedTroop?.StringId == "vlandian_vanguard",
            $"Alias troop resolution failed: {aliasTroop.MatchKind} -> {aliasTroop.ResolvedTroop?.StringId}");

        var vlandiaVariant = resolver.ResolveExpression("Vlandia Öncüsü");
        Require(vlandiaVariant.MatchKind == EntityMatchKind.Alias && vlandiaVariant.ResolvedTroop?.StringId == "vlandian_vanguard",
            "Vlandia variant troop resolution failed.");

        // 5. Culture vs Troop distinction ("valandiya" / "Vlandia" alone resolves to Culture, NOT an arbitrary troop!)
        var cultureOnly = resolver.ResolveExpression("valandiya");
        Require(cultureOnly.EntityType == ResolvedEntityType.Culture && cultureOnly.ResolvedCultureId == "vlandia",
            $"Expected 'valandiya' to resolve to Culture 'vlandia', got {cultureOnly.EntityType}/{cultureOnly.ResolvedCultureId}");

        // 6. Bounded fuzzy match ("vlandiya şampiyono" -> Vlandiya Şampiyonu)
        var fuzzy = resolver.ResolveExpression("vlandiya şampiyono");
        Require(fuzzy.MatchKind == EntityMatchKind.ProbableFuzzy && fuzzy.ResolvedTroop?.StringId == "vlandian_champion",
            $"Probable fuzzy match failed: {fuzzy.MatchKind} -> {fuzzy.ResolvedTroop?.StringId}");

        // 7. Unknown troop name must return NoMatch (strict confidence threshold)
        var unknown = resolver.ResolveExpression("Ejderha Muhafızı");
        Require(unknown.MatchKind == EntityMatchKind.NoMatch && unknown.ResolvedTroop is null,
            $"Unknown troop should return NoMatch, got {unknown.MatchKind}");
    }

    private static void TestAmbiguousEskiyaHandling()
    {
        var repo = CreateSyntheticCatalog();
        var resolver = new TroopEntityResolver(repo, CultureResolver);

        var exactEskiya = resolver.ResolveExpression("Eşkıya");
        Require(exactEskiya.MatchKind == EntityMatchKind.Ambiguous, "Exact 'Eşkıya' must be Ambiguous.");
        Require(exactEskiya.ResolvedTroop is null && exactEskiya.AmbiguousCandidates.Count == 3,
            $"Expected 3 real Eşkıya candidates, got {exactEskiya.AmbiguousCandidates.Count}");

        var whisperEskiya = resolver.ResolveExpression("eşkiya");
        Require(whisperEskiya.MatchKind == EntityMatchKind.Ambiguous && whisperEskiya.AmbiguousCandidates.Count == 3,
            "Whisper variant 'eşkiya' must also produce Ambiguous with all 3 real candidates (never arbitrarily pick one).");
    }

    private static void TestMultiEntityAndPartialResolution()
    {
        var repo = CreateSyntheticCatalog();
        var resolver = new TroopEntityResolver(repo, CultureResolver);

        // Slash separator with Whisper transcription errors
        var slashResult = resolver.ResolveQuestion("valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?");
        Require(slashResult.HasMultipleEntityExpressions, "Slash question must detect multiple entities.");
        Require(slashResult.Items.Count == 2, $"Expected 2 resolved items, got {slashResult.Items.Count}");
        Require(slashResult.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard", "First entity must resolve to vlandian_vanguard.");
        Require(slashResult.Items[1].MatchKind == EntityMatchKind.Ambiguous && slashResult.Items[1].AmbiguousCandidates.Count == 3,
            "Second entity 'eşkiya' must be explicitly Ambiguous.");

        // 've' separator with two distinct troops
        var veResult = resolver.ResolveQuestion("Vlandiya Hafif Süvarisi ve Vlandiya Şampiyonu hangi birliklere yükseltilebilir?");
        Require(veResult.Items.Count == 2, $"Expected 2 entities for 've', got {veResult.Items.Count}");
        Require(veResult.Items.Any(i => i.ResolvedTroop?.StringId == "vlandian_light_cavalry") &&
                veResult.Items.Any(i => i.ResolvedTroop?.StringId == "vlandian_champion"),
            "Both 've'-separated troops must resolve independently.");

        // Comma separator with one valid + one unknown (partial resolution preserves valid result!)
        var partialResult = resolver.ResolveQuestion("Vlandiya Şampiyonu, Uzaylı Asker hangi birliklere yükseltilebilir?");
        Require(partialResult.Items.Count == 2, "Partial multi-entity query should return both items.");
        Require(partialResult.Items[0].ResolvedTroop?.StringId == "vlandian_champion", "Valid entity must be preserved.");
        Require(partialResult.Items[1].MatchKind == EntityMatchKind.NoMatch, "Unknown entity must remain NoMatch.");
    }

    private static void TestUpgradeGraphSemanticsAndDuplicateEdges()
    {
        var repo = CreateSyntheticCatalog();
        var tree = new UpgradeTreeService(repo);

        // Direct upgrades vs recursive descendants separation:
        // mountain_bandits_chief -> vlandian_champion (direct) -> vlandian_banner_knight (depth 2 descendant)
        var direct = tree.GetDirectUpgrades("mountain_bandits_chief", "tr");
        Require(direct.SourceExists && direct.Targets.Count == 1 && direct.Targets[0].TargetStringId == "vlandian_champion",
            "Direct upgrade must ONLY return immediate children (vlandian_champion), not depth-2 descendants.");

        var reachable = tree.GetReachableTroops("mountain_bandits_chief", new UpgradeTraversalOptions { MaxDepth = 6, LanguageCode = "tr" });
        Require(reachable.ReachableTroops.Count == 2 &&
                reachable.ReachableTroops.Any(r => r.Troop.StringId == "vlandian_banner_knight" && r.MinDepth == 2),
            "Reachable descendants must include depth-2 vlandian_banner_knight separately from direct targets.");

        // Zero direct upgrades vs source not found
        var zeroDirect = tree.GetDirectUpgrades("vlandian_vanguard", "tr");
        Require(zeroDirect.SourceExists && zeroDirect.Targets.Count == 0, "Zero direct upgrades must keep SourceExists=true.");
        var missingSource = tree.GetDirectUpgrades("unknown_unit_xyz", "tr");
        Require(!missingSource.SourceExists, "Missing source must set SourceExists=false.");

        // Duplicate edges deduplicated + missing target diagnostic
        var dup = tree.GetDirectUpgrades("dup_source", "tr");
        Require(dup.Targets.Count == 2, $"Expected 2 deduplicated targets (1 resolved + 1 unresolved), got {dup.Targets.Count}");
        Require(dup.Diagnostics.Any(d => d.Code == "DuplicateUpgradeTargetReference"), "Missing duplicate-edge diagnostic.");
        Require(dup.Diagnostics.Any(d => d.Code == "UnresolvedUpgradeTargetReference"), "Missing unresolved-target diagnostic.");

        // Cycle safety (must never infinite-loop)
        var cycleReachable = tree.GetReachableTroops("cycle_a", new UpgradeTraversalOptions { MaxDepth = 10, LanguageCode = "tr" });
        Require(cycleReachable.ReachableTroops.Count == 1 && cycleReachable.ReachableTroops[0].Troop.StringId == "cycle_b",
            "Cycle traversal must terminate safely without infinite loop.");
    }

    private static void TestLiveCatalogRealWhisperFailureQuery()
    {
        var datasetPath = GameDataStore.GetDatasetFilePath("v1.4.8.119303");
        if (!File.Exists(datasetPath))
        {
            return;
        }

        var dataset = GameDataStore.Load(datasetPath);
        var repo = new TroopRepository(dataset);
        var resolver = new TroopEntityResolver(repo);
        var tree = new UpgradeTreeService(repo);

        var result = resolver.ResolveQuestion("valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?");
        Require(result.Items.Count == 2, $"Live catalog expected 2 items, got {result.Items.Count}");
        Require(result.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
            $"Expected vlandian_vanguard on live catalog, got {result.Items[0].ResolvedTroop?.StringId ?? result.Items[0].MatchKind.ToString()}");
        Require(result.Items[1].MatchKind == EntityMatchKind.Ambiguous && result.Items[1].AmbiguousCandidates.Count >= 2,
            $"Expected Ambiguous Eşkıya on live catalog, got {result.Items[1].MatchKind} ({result.Items[1].AmbiguousCandidates.Count})");

        var vanguardDirect = tree.GetDirectUpgrades("vlandian_vanguard", "tr");
        Require(vanguardDirect.SourceExists && vanguardDirect.Targets.Count == 0,
            "vlandian_vanguard has 0 direct upgrades in live v1.4.8.119303 catalog.");

        var highwaymanDirect = tree.GetDirectUpgrades("mountain_bandits_chief", "tr");
        Require(highwaymanDirect.SourceExists && highwaymanDirect.Targets.Any(t => t.TargetStringId == "vlandian_champion"),
            "mountain_bandits_chief (Eşkıya) must directly upgrade to vlandian_champion in live catalog.");
    }

    private static void TestTurkishUnicodeAndBoundedCorruptionRecovery()
    {
        // Verify TurkishTextNormalizer preserves all 12 Turkish letters cleanly without introducing '?'.
        var normAll = TurkishTextNormalizer.NormalizeTurkish("Vlandiya Öncüsü Eşkıya İmparatorluk Kuzait Aseray ÇÖĞÜŞ çöğüş ıİ");
        Require(normAll == "vlandiya öncüsü eşkıya imparatorluk kuzait aseray çöğüş çöğüş ıi",
            "TurkishTextNormalizer corrupted Turkish characters: " + normAll);
        Require(!normAll.Contains('?') && !normAll.Contains('\uFFFD'), "Unexpected corruption char in normalized text.");

        var syntheticRepo = CreateSyntheticCatalog();
        var resolver = new TroopEntityResolver(syntheticRepo);

        // Intact Unicode exact & case-insensitive resolution
        var exact = resolver.ResolveQuestion("Vlandiya Öncüsü hangi birliklere yükseltilebilir?");
        Require(exact.Items.Count == 1 && exact.Items[0].MatchKind == EntityMatchKind.Exact &&
                exact.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
            "Intact 'Vlandiya Öncüsü' must resolve via Exact match.");

        var lower = resolver.ResolveQuestion("Vlandiya öncüsü hangi birliklere yükseltilebilir?");
        Require(lower.Items.Count == 1 && lower.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
            "Lowercase 'Vlandiya öncüsü' must resolve to vlandian_vanguard.");

        // Narrowly bounded intra-word corruption recovery (preserves raw question untouched)
        var qCorrupt = resolver.ResolveQuestion("Vlandiya ?ncüsü hangi birliklere yükseltilebilir?");
        Require(qCorrupt.RawQuestion == "Vlandiya ?ncüsü hangi birliklere yükseltilebilir?", "RawQuestion must never be rewritten.");
        Require(qCorrupt.Items.Count == 1 && qCorrupt.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
            $"Intra-word '?' recovery failed for 'Vlandiya ?ncüsü': {qCorrupt.Items.FirstOrDefault()?.MatchKind}");

        var repCorrupt = resolver.ResolveQuestion("Vlandiya \uFFFDncüsü hangi birliklere yükseltilebilir?");
        Require(repCorrupt.Items.Count == 1 && repCorrupt.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
            "Intra-word U+FFFD recovery failed for 'Vlandiya \\uFFFDncüsü'.");

        // Ambiguous corrupted token ('E?kıya') must return Ambiguous (NEVER pick a single troop arbitrarily!)
        var ambCorrupt = resolver.ResolveExpression("E?kıya");
        Require(ambCorrupt.MatchKind == EntityMatchKind.Ambiguous && ambCorrupt.AmbiguousCandidates.Count >= 2,
            "Corrupted 'E?kıya' must resolve as Ambiguous, never arbitrarily picked.");

        // Arbitrary wildcards must NEVER match any troop.
        var arbitrary = resolver.ResolveExpression("??");
        Require(arbitrary.MatchKind == EntityMatchKind.NoMatch, "Arbitrary '??' must remain NoMatch.");

        // Real v1.4.8.119303 catalog check when installed
        var datasetPath = GameDataStore.GetDatasetFilePath("v1.4.8.119303");
        if (File.Exists(datasetPath))
        {
            var liveRepo = new TroopRepository(GameDataStore.Load(datasetPath));
            var liveResolver = new TroopEntityResolver(liveRepo);
            var liveExact = liveResolver.ResolveQuestion("Vlandiya Öncüsü hangi birliklere yükseltilebilir?");
            Require(liveExact.Items.Count == 1 && liveExact.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
                "Live catalog exact match for 'Vlandiya Öncüsü' failed.");
            var liveRecovered = liveResolver.ResolveQuestion("Vlandiya ?ncüsü hangi birliklere yükseltilebilir?");
            Require(liveRecovered.Items.Count == 1 && liveRecovered.Items[0].ResolvedTroop?.StringId == "vlandian_vanguard",
                "Live catalog bounded recovery for 'Vlandiya ?ncüsü' failed.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
