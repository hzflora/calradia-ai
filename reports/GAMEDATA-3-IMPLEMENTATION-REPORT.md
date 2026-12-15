# CalradiaAI — GameData-3 Implementation Report

**Milestone:** GameData-3 — Deterministic Query & Army Composition Engine  
**Target Bannerlord Dataset:** `v1.4.8.119303` (Compile Changeset `119303`)  
**Repository:** `D:\repo\CalradiaAI-Starter`  
**Status:** Implemented, Built (Release, 0 Warnings, 0 Errors), and Verified

---

## 1. Implemented Files & Architecture

### Extended Project: `CalradiaAI.GameData` (`net8.0`)

Added the `CalradiaAI.GameData.Queries` namespace without altering existing extraction or JSON serialization logic:

- `CalradiaAI.GameData/Queries/TroopQueryModels.cs` — `TroopCapabilityFilter` bitmask, `TroopNameLookupResult`, and `TroopFilterCriteria`.
- `CalradiaAI.GameData/Queries/ITroopRepository.cs` — XML-documented read-only repository contract.
- `CalradiaAI.GameData/Queries/TroopRepository.cs` — single-pass pre-indexed in-memory implementation.
- `CalradiaAI.GameData/Queries/UpgradeTreeModels.cs` — `UpgradeTraversalOptions`, `DirectUpgradeOption`, `DirectUpgradeResult`, `UpgradeNodeSummary`, `UpgradeTransition`, `UpgradePath`, `UpgradePathQueryResult`, `ReachableTroopEntry`, and `ReachableTroopsResult`.
- `CalradiaAI.GameData/Queries/IUpgradeTreeService.cs` — XML-documented upgrade-tree query interface.
- `CalradiaAI.GameData/Queries/UpgradeTreeService.cs` — BFS shortest-path, cycle-safe DFS all-paths, BFS reachable-troop discovery, and static requirement aggregation.
- `CalradiaAI.GameData/README.md` — updated with repository and upgrade-tree documentation and usage examples.

### New Project: `CalradiaAI.Intelligence` (`net8.0`, Library)

Independent deterministic analysis project referencing **only** `CalradiaAI.GameData` (zero external NuGet packages; zero references to `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, TaleWorlds DLLs, ASP.NET Core/Web, SignalR, WPF, or Ollama):

- `CalradiaAI.Intelligence/CalradiaAI.Intelligence.csproj`
- `CalradiaAI.Intelligence/Models/PartyRosterEntry.cs` — `PartyRosterEntry`, `ArmyAnalysisRequest`.
- `CalradiaAI.Intelligence/Models/ArmyCompositionProfile.cs` — configurable optional rule thresholds with input validation.
- `CalradiaAI.Intelligence/Models/CompositionDiagnostics.cs` — `AnalysisDiagnosticSeverity`, `InputValidationError`, `DataQualityDiagnostic`, `ProfileDiagnostic`.
- `CalradiaAI.Intelligence/Models/ArmyCompositionReport.cs` — immutable report and summary DTOs.
- `CalradiaAI.Intelligence/Analysis/IArmyCompositionAnalyzer.cs` — pure analyzer contract.
- `CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs` — deterministic analyzer implementation.
- `CalradiaAI.Intelligence/README.md` — English technical documentation and Contracts v2 adaptation example.

### Test Projects (`net10.0`, Lightweight Executable Runners)

- `CalradiaAI.GameData.Tests/Program.cs` — preserved all 13 existing GameData-2 tests and added 6 new GameData-3 tests (19 total).
- `CalradiaAI.Intelligence.Tests/CalradiaAI.Intelligence.Tests.csproj` and `CalradiaAI.Intelligence.Tests/Program.cs` — 22 synthetic unit tests + 1 live `v1.4.8.119303` dataset integration & timing test (23 total).

---

## 2. Public API Overview

- **`ITroopRepository` / `TroopRepository`**
  - Direct lookup: `GetById`, `TryGetById`, `ContainsId`, `GetAll`, `GetCultureById`, `GetAllCultures`.
  - Localization & name lookup: `TryGetLocalizedName`, `GetLocalizedName`, `FindByName` (returns `TroopNameLookupResult` with `IsNotFound`, `IsUniqueMatch`, `IsAmbiguous`), `SearchByNameContains`.
  - Indexed filter queries: `GetByKind`, `GetByRole`, `GetByCulture`, `GetByTier`, `GetByCapability`, `Query(TroopFilterCriteria)`.
- **`IUpgradeTreeService` / `UpgradeTreeService`**
  - `GetDirectUpgrades(sourceStringId, languageCode)`
  - `FindShortestPath(sourceStringId, targetStringId, options)`
  - `FindAllPaths(sourceStringId, targetStringId, options)`
  - `GetReachableTroops(sourceStringId, options)`
  - `AggregateRequirementsForQuantity(path, soldierCount)` (and `UpgradePath.GetRequirementsForQuantity`)
- **`IArmyCompositionAnalyzer` / `PartyCompositionAnalyzer`**
  - `Analyze(ArmyAnalysisRequest)` and `Analyze(entries, profile, languageCode)` returning an immutable `ArmyCompositionReport`.

---

## 3. Repository Indexing Design

- Indexes are built **once** during `TroopRepository` construction without mutating `GameDataDataset`.
- Canonical lookups (`_byId`, `_culturesById`, `_byCulture`) use `StringComparer.Ordinal` (case-sensitive).
- Deterministic canonical ordering sorts troops by localized display name (default `"tr"`, `OrdinalIgnoreCase`) with canonical `StringId` (`Ordinal`) tie-breaker.
- Secondary pre-built indexes: `_byKind`, `_byRole`, `_byCulture`, `_byTier`, `_byCapability` (7 single-bit capability lists), `_byNamePerLanguage`, and `_byAnyName`.
- Composite `Query(TroopFilterCriteria)` selects the **smallest** matching pre-built index first to avoid full-dataset scans.
- Every exposed collection is wrapped with `Array.AsReadOnly(...)` (`ReadOnlyCollection<T>`), rejecting runtime mutation attempts (`NotSupportedException`).

---

## 4. Upgrade-Tree Query Behavior

- **Direct Upgrades:** Resolves each edge to localized name, target tier, role, kind, and static `RequiredItemCategory` while surfacing unresolved targets as `UnresolvedUpgradeTargetReference` warnings.
- **Shortest Path (`FindShortestPath`):** Deterministic BFS ordered by `TargetTroopId` (`Ordinal`) using per-branch ancestor tracking to catch cycles and global visited tracking for minimal transition count.
- **Full Path Enumeration (`FindAllPaths`):** Cycle-safe DFS allowing diamond convergence across distinct branches while blocking cyclic re-entry (`CycleDetected = true`, `UpgradeCycleDetected` diagnostic) and enforcing `MaxDepth` and `MaxResults`.
- **Requirement Aggregation:** Preserves each transition's `RequiredItemCategory` and aggregates static per-soldier counts keeping `horse` and `war_horse` strictly separate; quantity scaling uses `checked` integer multiplication. Runtime XP, gold, perk, and wage costs are not invented.

---

## 5. Army Analyzer Metrics, Denominators & Diagnostics

- **Totals (`ArmyRosterTotals`):** Strictly separates `CombatTroopCount`, `HeroCount`, `TemplateCount`, `NonCombatCount`, `ObsoleteCount`, and `UnresolvedTroopCount`. Unknown `StringId`s never enter `CombatTroopCount`.
- **Role Distribution (`RoleDistributionSummary`):** Denominator is `CombatTroopCount`. All percentages use exact `decimal` arithmetic rounded to 2 decimal places (`MidpointRounding.AwayFromZero`) and return `0m` when `CombatTroopCount == 0`.
- **Tier Distribution (`TierDistributionSummary`):** Weighted average combat tier excludes heroes, templates, non-combat, obsolete, unresolved troops, and combat troops with `DerivedBaseTier == null`. Missing tiers are counted in `MissingTierCombatTroopCount` and reflected in `TierCoveragePercentage` rather than coerced to `0`.
- **Culture Distribution:** Uses canonical `CultureId`; resolved troops missing a culture are represented explicitly (`CultureId = null`, `IsUnknownOrMissing = true`).
- **Equipment Capabilities:** Overlapping combat-troop counts across `Mounted`, `CamelMounted`, `Bow`, `Crossbow`, `Shield`, `Polearm`, `TwoHandedWeapon`, and `ThrowingWeapon`.
- **Input Validation:** Rejects null collections/items, empty `StringId`s, negative counts, and `Int32` overflow (`checked` arithmetic on both duplicate aggregation and overall roster totals) without mutating caller inputs. Zero-count entries are treated as valid no-ops.
- **Optional `ArmyCompositionProfile`:** Disabled by default (`ProfileDiagnostics` empty). When provided, evaluates only non-null thresholds (`MinInfantryPercentage`, `MinArcherPercentage`, `MinCrossbowmanPercentage`, `MinRangedPercentage`, `MinMountedPercentage`, `MaxUnknownRolePercentage`, `MinAverageCombatTier`) and guards against zero/small combat denominators via `MinCombatTroopsForEvaluation` (`PROFILE_INSUFFICIENT_COMBAT_TROOPS`). No opaque power score or natural-language advice is generated.

---

## 6. Build Results (Release Configuration)

Exact commands executed:

```powershell
dotnet restore .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj
dotnet restore .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj
dotnet build .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release --no-restore "-p:BannerlordGameDir=D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore
```

| Project(s) Built | Target Framework(s) | Warnings | Errors | Result |
|---|---|---:|---:|---|
| `CalradiaAI.GameData` + `CalradiaAI.GameData.Tests` | `net8.0` / `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI.Intelligence` + `CalradiaAI.Intelligence.Tests` | `net8.0` / `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI.Contracts` + `CalradiaAI.Web` + `CalradiaAI.Web.Tests` | `netstandard2.0` / `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI.GameBridge` + `CalradiaAI.GameBridge.Tests` | `netstandard2.0` / `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI` (WPF) + `CalradiaAI.Tests` | `net8.0-windows` | 0 | 0 | Succeeded |

---

## 7. Test Results & Extraction Regression Check

Exact commands executed:

```powershell
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll
dotnet .\CalradiaAI.GameBridge.Tests\bin\Release\net10.0\CalradiaAI.GameBridge.Tests.dll
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll
dotnet .\CalradiaAI.GameData\bin\Release\net8.0\CalradiaAI.GameData.dll --dry-run
```

| Test Suite | Passed | Failed | Skipped | Notes |
|---|---:|---:|---:|---|
| `CalradiaAI.GameData.Tests` | **19** | 0 | 0 | 17 synthetic tests + 2 live Bannerlord `v1.4.8.119303` read-only tests |
| `CalradiaAI.Intelligence.Tests` | **23** | 0 | 0 | 22 synthetic tests + 1 live `v1.4.8.119303` dataset test |
| `CalradiaAI.Web.Tests` | **8** | 0 | 0 | Full regression pass |
| `CalradiaAI.GameBridge.Tests` | **18** | 0 | 0 | Full regression pass |
| `CalradiaAI.Tests` | **5** | 0 | 0 | Full regression pass |
| **Total** | **73** | **0** | **0** | **100% pass rate** |

- **GameData Dry-Run Consistency Verified:** `dotnet .\CalradiaAI.GameData\bin\Release\net8.0\CalradiaAI.GameData.dll --dry-run` produced the exact GameData-2 `ContentHashSha256` (`7BBF8F7E6F292337E8A5CA7E0B23D95AF7D000880855797CF3408496A16ED78D`), `1,583` total characters, `1,537` active SP/Story characters, `324` active combat troops (`Infantry: 165`, `Cavalry: 60`, `Archer: 51`, `HorseArcher: 27`, `Crossbowman: 19`, `MountedCrossbowman: 2`), `1,111/1,111` active TR localization keys, `0` errors, `5` warnings, `114` info diagnostics, without overwriting `gamedata.json`.

---

## 8. Performance Measurements

Measured in `Release` mode against the actual `16.5 MB` Bannerlord `v1.4.8.119303` JSON dataset (`1,583` characters, `1,272` items, `1,343` equipment rosters, `428` skill sets, `2,697` localizations):

| Operation | Measured Timing |
|---|---:|
| Load & deserialize `gamedata.json` once (`GameDataStore.Load`) | `132 ms` |
| Construct `TroopRepository` indexes + `UpgradeTreeService` | `3 ms` |
| 9 mixed repository & upgrade-tree queries (composite filters, TR name lookup, 3 BFS shortest paths, full `imperial_recruit` reachable tree) | `0.28 ms` total |
| 1,000 repeated `PartyCompositionAnalyzer.Analyze` runs on a 121-troop mixed army with profile evaluation | `11.11 ms` total (`11.11 µs` / analysis) |

---

## 9. Scope & Verification Summary

- **Implemented & Tested:** Indexed `TroopRepository`, cycle-safe `UpgradeTreeService`, `CalradiaAI.Intelligence` (`PartyRosterEntry`, `ArmyCompositionProfile`, `PartyCompositionAnalyzer`, structured diagnostics), 42 automated GameData + Intelligence tests, live `v1.4.8.119303` read-only integration & performance checks, and English README/report documentation.
- **Not Tested / Deferred:** Live campaign roster capture from Bannerlord runtime (deferred to Contracts v2 / GameBridge-5), Turkish natural-language diagnostic localization in Web/WPF UI (deferred to UI integration), and LLM/Ollama tactical prompting (deferred to Advisor milestone).
- **Known Limitations:** Culture display names currently use `CultureDefinition.FallbackNameEn` (GameData schema v1 stores troop localizations rather than localized culture tables); static upgrade requirements exclude runtime XP, gold, perk, and wage formulas; no aggregate power score is computed.
- **Out-of-Scope Projects Confirmation:** `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `CalradiaAI.Web`, `CalradiaAI` (WPF), `CalradiaAI.Web.Tests`, `CalradiaAI.GameBridge.Tests`, `CalradiaAI.Tests`, `docs/`, existing Turkish documentation, Ollama configuration, and the installed Bannerlord directory were **not modified**.
