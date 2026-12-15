# CalradiaAI.GameData

Local XML extractor and versioned static game-data library for Mount & Blade II: Bannerlord (`v1.4.8.119303`).

`CalradiaAI.GameData` reads official singleplayer XML registries directly from the user's installed Bannerlord directory, validates cross-references, resolves Turkish and English localizations, classifies combat troops deterministically, and emits an atomic, version-tagged JSON dataset outside the repository.

## Architecture & Boundaries

- **Target Framework:** `net8.0` (`<OutputType>Exe</OutputType>`, `<UseAppHost>false</UseAppHost>`, zero external NuGet dependencies).
  - Directly consumable by both `CalradiaAI` (`.NET 8` WPF) and `CalradiaAI.Web` (`.NET 10` ASP.NET Core) without multi-targeting.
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

## Running Automated Tests

`CalradiaAI.GameData.Tests` runs 12 Bannerlord-independent tests using temporary synthetic XML fixtures plus 1 read-only live integration check when Bannerlord `v1.4.8.119303` is installed:

```powershell
dotnet restore .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj
dotnet build .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
```
