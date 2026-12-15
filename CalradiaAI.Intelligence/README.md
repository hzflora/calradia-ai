# CalradiaAI.Intelligence

Pure, deterministic army-composition analysis library for CalradiaAI.

`CalradiaAI.Intelligence` combines caller-supplied party roster entries with static troop definitions from `CalradiaAI.GameData` to produce transparent, reproducible statistics and optional profile diagnostics.

## Architecture & Dependency Boundaries

- **Target Framework:** `net8.0` (`Library`, zero external NuGet dependencies).
- **Allowed Project Reference:** `CalradiaAI.GameData` only.
- **Explicitly Excluded:** No references to `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, TaleWorlds assemblies, ASP.NET Core/SignalR, WPF, Whisper, Piper, or Ollama.
- **Pure Computation:** Performs zero file I/O, network calls, Bannerlord runtime API calls, or LLM calls during analysis.
- **Usable Everywhere:** Directly consumable by `CalradiaAI` (`.NET 8` WPF) and `CalradiaAI.Web` (`.NET 10`).

## Public API Overview

| Type | Namespace | Responsibility |
|---|---|---|
| `PartyRosterEntry` | `CalradiaAI.Intelligence.Models` | Minimal live-source-independent input (`TroopStringId`, `Count`). |
| `ArmyAnalysisRequest` | `CalradiaAI.Intelligence.Models` | Bundles `Entries`, optional `ArmyCompositionProfile`, and `LanguageCode`. |
| `ArmyCompositionProfile` | `CalradiaAI.Intelligence.Models` | Optional caller-configured rule thresholds (no hardcoded universal Bannerlord composition). |
| `IArmyCompositionAnalyzer` | `CalradiaAI.Intelligence.Analysis` | Pure analyzer interface. |
| `PartyCompositionAnalyzer` | `CalradiaAI.Intelligence.Analysis` | Deterministic implementation backed by `ITroopRepository`. |
| `ArmyCompositionReport` | `CalradiaAI.Intelligence.Models` | Immutable result containing totals, role/tier/culture/capability distributions, troop breakdown, input validation errors, data-quality diagnostics, and optional profile diagnostics. |

## Metric Semantics & Denominators

- **Headcount Separation (`Totals`):**
  - `TotalReportedRosterCount = ResolvedTroopCount + UnresolvedTroopCount`.
  - `ResolvedTroopCount = CombatTroopCount + HeroCount + TemplateCount + NonCombatCount + ObsoleteCount`.
  - Only entries classified as `TroopKind.CombatTroop` count toward `CombatTroopCount`.
- **Combat Role Distribution (`RoleDistribution`):**
  - Scoped strictly to `TroopKind.CombatTroop`.
  - Denominator is always `CombatTroopCount`.
  - Percentages use exact `decimal` arithmetic rounded to 2 decimal places (`MidpointRounding.AwayFromZero`) and evaluate safely to `0` when `CombatTroopCount == 0` (never `NaN` or `Infinity`).
- **Tier Distribution (`TierDistribution`):**
  - Scoped strictly to `TroopKind.CombatTroop` (heroes, templates, non-combat, obsolete, and unresolved entries are excluded).
  - `WeightedAverageCombatTier` weights each troop stack by count across `KnownTierCombatTroopCount` and returns `null` when no combat troop has a known tier.
  - Missing tiers are tracked in `MissingTierCombatTroopCount` and **never** replaced with `0`.
- **Culture Distribution (`CultureDistribution`):**
  - Keyed by canonical `CultureId` (`empire`, `battania`, etc.).
  - Resolved troops lacking a culture are grouped explicitly with `CultureId = null` and `IsUnknownOrMissing = true`.
- **Equipment Capabilities (`CapabilityDistribution`):**
  - Overlapping (non-mutually-exclusive) combat-troop counts for `Mounted`, `CamelMounted`, `Bow`, `Crossbow`, `Shield`, `Polearm`, `TwoHandedWeapon`, and `ThrowingWeapon`.
  - A single troop may contribute to multiple capability categories simultaneously.
- **Input Validation & Overflow Safety:**
  - Duplicate `TroopStringId` entries are aggregated deterministically using `checked` arithmetic (`TroopCountOverflow` / `RosterTotalOverflow` recorded if exceeded).
  - `Count == 0` is accepted as a valid no-op and does not inflate totals or breakdown rows.
  - Null collections/items, empty `TroopStringId`, and negative counts produce structured `InputValidationError` entries without mutating caller inputs.
- **Diagnostics Separation:**
  - `InputValidationErrors`: malformed caller input.
  - `DataQualityDiagnostics`: unknown `StringId`s, missing tiers, unknown combat roles, non-combat/template/obsolete characters present in roster.
  - `ProfileDiagnostics`: triggered rules when an optional `ArmyCompositionProfile` is provided (empty when no profile is supplied). Diagnostic codes are English identifiers intended to be mapped to natural Turkish descriptions by future UI/advisor layers.

## Usage Example

```csharp
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.GameData.Storage;
using CalradiaAI.Intelligence.Analysis;
using CalradiaAI.Intelligence.Models;

var path = GameDataStore.GetDatasetFilePath(
    GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion));
var repository = new TroopRepository(GameDataStore.Load(path));
IArmyCompositionAnalyzer analyzer = new PartyCompositionAnalyzer(repository);

var roster = new[]
{
    new PartyRosterEntry("main_hero", 1),
    new PartyRosterEntry("imperial_legionary", 30),
    new PartyRosterEntry("battanian_fian_champion", 20),
    new PartyRosterEntry("imperial_elite_cataphract", 15)
};

// Objective descriptive metrics only (no profile)
ArmyCompositionReport descriptiveReport = analyzer.Analyze(roster, profile: null, languageCode: "tr");

// Optional caller-configured profile check
var fieldProfile = new ArmyCompositionProfile(
    ProfileName: "OpenFieldBalance",
    MinInfantryPercentage: 30m,
    MinRangedPercentage: 25m,
    MinMountedPercentage: 20m,
    MaxUnknownRolePercentage: 0m,
    MinAverageCombatTier: 4.5m);

ArmyCompositionReport profileReport = analyzer.Analyze(roster, fieldProfile, languageCode: "tr");
```

## Future Contracts v2 / GameBridge-5 Adaptation Boundary

`CalradiaAI.Intelligence` intentionally does not reference `CalradiaAI.Contracts`. When a future Contracts v2 snapshot introduces compact live party roster stacks (e.g., `TroopId`, `HealthyCount`, `WoundedCount`), an adapter in the host layer (`CalradiaAI.Web` or WPF) will map them directly without changing `PartyCompositionAnalyzer`:

```csharp
// Conceptual future adapter (in Web/WPF host layer, not inside CalradiaAI.Intelligence):
IReadOnlyList<PartyRosterEntry> entries = snapshot.PartyRoster
    .Select(item => new PartyRosterEntry(item.TroopId, checked(item.HealthyCount + item.WoundedCount)))
    .ToArray();

ArmyCompositionReport report = analyzer.Analyze(entries, activeProfile, languageCode: "tr");
```

## Known Limitations

- Operates solely on static `CalradiaAI.GameData` metadata; runtime party health/wounded splits, morale, food, perk bonuses, and live battle conditions are outside this static analyzer's scope.
- Does not produce an opaque aggregate "army power score" or natural-language tactical recommendations.
- Culture display names currently use the English `CultureDefinition.FallbackNameEn` stored in the GameData v1 schema (canonical `CultureId` is always preserved).

## Running Automated Tests

```powershell
dotnet restore .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
```
