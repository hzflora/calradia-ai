# CalradiaAI.GameData

Local XML extractor, versioned static game-data store, indexed troop repository, and upgrade-tree query engine for Mount & Blade II: Bannerlord (`v1.4.8.119303`).

`CalradiaAI.GameData` reads official singleplayer XML registries directly from the user's installed Bannerlord directory, validates cross-references, resolves Turkish and English localizations, classifies combat troops deterministically, emits an atomic version-tagged JSON dataset outside the repository, and provides fast in-memory queries over the loaded dataset.

## Architecture & Boundaries

- **Target Framework:** `net8.0` (`<OutputType>Exe</OutputType>`, `<UseAppHost>false</UseAppHost>`, zero external NuGet dependencies).
  - Directly consumable by `CalradiaAI` (`.NET 8` WPF), `CalradiaAI.Intelligence` (`.NET 8`), and `CalradiaAI.Web` (`.NET 10` ASP.NET Core) without multi-targeting.
  - Uses built-in `System.Text.Json`, `System.Xml.Linq`, `SHA256`, and C# `record` types without requiring `netstandard2.0` shims or external JSON packages.
  - `CalradiaAI.GameBridge` (`netstandard2.0`) remains strictly independent and never references `CalradiaAI.GameData`.
- **Supported Scope (v1):** Official singleplayer modules discovered via `SubModule.xml` (`ModuleType="Official"`) in dependency order: `Native` → `SandBoxCore` → `Sandbox` (`SandBox`) → `StoryMode`. `CustomBattle` is opt-in via `--include-custom-battle` and isolated by `GameScope="CustomBattle"`. Multiplayer-only XML registries (`mpcharacters.xml`, `mpitems.xml`) and community mods are excluded by default.
- **No Copyrighted Game Data in Git:** Raw Bannerlord XML files and extracted JSON datasets are never committed to this repository. Output is written locally under `%LOCALAPPDATA%\CalradiaAI\GameData\<gameVersion>\gamedata.json`.

## Module Layout

| Folder | Responsibility |
|---|---|
| `Models/` | Normalized DTO records (`GameDataDataset`, `GameDataManifest`, `TroopDefinition`, `CultureDefinition`, `ItemDefinition`, `EquipmentRosterDefinition`, `SkillSetDefinition`, `TroopLocalization`) and enums (`TroopKind`, `TroopRole`, `EquipmentCategory`, `DiagnosticSeverity`). |
| `Discovery/` | Game directory verification, `package_info.txt` changeset reading, and `SubModule.xml` manifest/registry parsing (`GameInstallationDiscovery`, `ModuleManifestParser`). |
| `Extraction/` | Modular XML extractors (`LocalizationExtractor`, `CultureExtractor`, `ItemExtractor`, `EquipmentRosterExtractor`, `SkillSetExtractor`, `CharacterExtractor`), shared XML/tag helpers, and deterministic SHA-256 content hashing (`ContentHasher`). |
| `Classification/` | Verified Bannerlord `v1.4.8.119303` tier formula (`TierCalculator`) and deterministic troop classification separating `TroopKind` from `TroopRole` (`TroopClassifier`). |
| `Validation/` | Cross-reference integrity checks and schema validation (`DatasetValidator`). |
| `Storage/` | Canonical `System.Text.Json` serialization (`GameDataJsonSerializer`) and atomic write-validate-replace persistence (`GameDataStore`). |
| `Queries/` | Indexed read-only troop lookup repository (`ITroopRepository`, `TroopRepository`) and cycle-safe upgrade-tree query engine (`IUpgradeTreeService`, `UpgradeTreeService`). |
| `Pipeline/` | End-to-end extraction orchestration (`GameDataExtractor`) and command-line interface (`ExtractionCli`). |

## Running Extraction

From the repository root:

```powershell
# Default installation path (D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord)
dotnet run --project .\CalradiaAI.GameData\CalradiaAI.GameData.csproj

# Custom Bannerlord directory and dry-run validation
dotnet run --project .\CalradiaAI.GameData\CalradiaAI.GameData.csproj -- --game-dir "E:\Games\Bannerlord" --dry-run

# Include official CustomBattle module (kept separated by GameScope)
dotnet run --project .\CalradiaAI.GameData\CalradiaAI.GameData.csproj -- --include-custom-battle
```

### CLI Options

| Flag | Description |
|---|---|
| `-g, --game-dir <path>` | Bannerlord installation root directory. |
| `-o, --output-dir <path>` | Override output directory (defaults to `%LOCALAPPDATA%\CalradiaAI\GameData\<gameVersion>\`). |
| `--include-custom-battle` | Also extract official `CustomBattle` characters (`GameScope="CustomBattle"`). |
| `--allow-unsupported-version` | Bypass strict `v1.4.8.119303` version guard (emits version metadata without aborting). |
| `--dry-run` | Run full extraction, classification, and validation without writing `gamedata.json`. |
| `-h, --help` | Display usage help. |

## Querying the Loaded Dataset

Load `gamedata.json` once, build `TroopRepository` once, and reuse the indexed repository and `UpgradeTreeService` across queries:

```csharp
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;

var path = GameDataStore.GetDatasetFilePath(
    GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion));
var dataset = GameDataStore.Load(path);

ITroopRepository repository = new TroopRepository(dataset);
IUpgradeTreeService upgradeTree = new UpgradeTreeService(repository);

// 1. Canonical case-sensitive StringId lookup
TroopDefinition? legionary = repository.GetById("imperial_legionary");

// 2. Display-name lookup with explicit ambiguity reporting (TR or EN)
TroopNameLookupResult lookup = repository.FindByName("Batanya Fian Şampiyonu", languageCode: "tr");
if (lookup.IsUniqueMatch)
{
    TroopDefinition fian = lookup.Matches[0];
}

// 3. Indexed composite filtering (picks the most selective pre-built index)
IReadOnlyList<TroopDefinition> imperialShieldInfantry = repository.Query(new TroopFilterCriteria(
    Kind: TroopKind.CombatTroop,
    Role: TroopRole.Infantry,
    CultureId: "empire",
    RequiredCapabilities: TroopCapabilityFilter.Shield));

// 4. Shortest upgrade path (BFS) and static mount-category requirement aggregation
UpgradePathQueryResult pathResult = upgradeTree.FindShortestPath(
    "imperial_vigla_recruit",
    "imperial_elite_cataphract");

if (pathResult.PathFound)
{
    UpgradePath shortest = pathResult.Paths[0];
    // Per-soldier requirements keep 'horse' (1) and 'war_horse' (1) distinct
    IReadOnlyDictionary<string, int> for20Soldiers = upgradeTree.AggregateRequirementsForQuantity(shortest, 20);
}
```

### Query & Upgrade-Tree Semantics

- **Canonical Identifier:** `StringId` lookups (`GetById`, `TryGetById`, `ContainsId`, `GetByCulture`) use ordinal, case-sensitive comparison.
- **Ambiguous Display Names:** `FindByName` never arbitrarily selects one troop when multiple entries share a localized name; inspect `Matches`, `IsUniqueMatch`, and `IsAmbiguous`.
- **Immutability & Determinism:** All collections returned by `TroopRepository` and `UpgradeTreeService` are read-only snapshots (`ReadOnlyCollection<T>` / `ReadOnlyDictionary<K, V>`) sorted deterministically by localized display name and then `StringId`.
- **Cycle Protection & Limits:** `FindShortestPath` (BFS), `FindAllPaths` (cycle-safe DFS), and `GetReachableTroops` (BFS) detect cycles (`CycleDetected`, `UpgradeCycleDetected` diagnostic), surface unresolved upgrade targets (`UnresolvedUpgradeTargetReference`), and enforce configurable `MaxDepth` and `MaxResults`.
- **Static Requirements Only:** `PerSoldierItemCategoryRequirements` aggregates static XML `upgrade_requires` categories (`horse` vs `war_horse` kept separate). Runtime-calculated XP, gold, recruitment, perk, and wage costs are intentionally excluded.

## Running Automated Tests

`CalradiaAI.GameData.Tests` runs 17 Bannerlord-independent tests using synthetic fixtures plus 2 read-only live Bannerlord `v1.4.8.119303` integration & timing checks when the game and generated dataset are present:

```powershell
dotnet restore .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj
dotnet build .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
```
