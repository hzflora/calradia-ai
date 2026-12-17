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
| `PartyRosterEntry` | `CalradiaAI.Intelligence.Models` | Minimal live-source-independent input (`TroopStringId`, `Count`, plus optional runtime Hero metadata: `IsRuntimeHero`, `RuntimeDisplayName`, `RuntimeCultureId`). |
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
- **Runtime Hero & Culture Semantics (Phase 6):**
  - `PartyRosterEntry` accepts optional init-only `IsRuntimeHero`, `RuntimeDisplayName`, and `RuntimeCultureId` properties while keeping the 2-argument `(TroopStringId, Count)` constructor backward-compatible.
  - Entries with `IsRuntimeHero = true` always resolve as `TroopKind.Hero`, `TroopRole.Special`, `Tier = null`, and `IsResolved = true` (even when absent from static `GameData`, such as dynamic `CharacterObject_*` companions).
  - Runtime Hero culture is taken strictly from `RuntimeCultureId`—it overrides any static `GameData` Hero culture (e.g., `main_hero` live `vlandia` overriding static `battania`) and **never** falls back to static `GameData` culture when `RuntimeCultureId` is `null` (grouped as `UnknownOrMissing` with `MissingRuntimeHeroCulture`).
  - Aggregation keys by `(TroopStringId, IsRuntimeHero)` so mixed Hero and non-Hero entries sharing a `StringId` never contaminate each other (`MixedRuntimeHeroAndNonHeroStringId`). Conflicting runtime Hero display names or cultures on duplicate Hero rows emit `RuntimeHeroNameConflict` / `RuntimeHeroCultureConflict` rather than picking arbitrarily.
- **Input Validation & Overflow Safety:**
  - Duplicate `(TroopStringId, IsRuntimeHero)` entries are aggregated deterministically using `checked` arithmetic (`TroopCountOverflow` / `RosterTotalOverflow` recorded if exceeded).
  - `Count == 0` is accepted as a valid no-op and does not inflate totals or breakdown rows.
  - Null collections/items, empty `TroopStringId`, and negative counts produce structured `InputValidationError` entries without mutating caller inputs.
- **Diagnostics Separation:**
  - `InputValidationErrors`: malformed caller input.
  - `DataQualityDiagnostics`: unknown `StringId`s, missing tiers, unknown combat roles, non-combat/template/obsolete characters, missing runtime Hero culture, runtime Hero name/culture conflicts, and mixed Hero/non-Hero `StringId`s.
  - `ProfileDiagnostics`: triggered rules when an optional `ArmyCompositionProfile` is provided (empty when no profile is supplied). Diagnostic codes are English identifiers mapped to natural Turkish descriptions by the Web presentation layer.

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

## Host-Layer Live Snapshot Adaptation (Phase 6 — `CalradiaAI.Web`)

`CalradiaAI.Intelligence` intentionally does not reference `CalradiaAI.Contracts`. In `CalradiaAI.Web`, `LiveSnapshotRosterAdapter` maps validated V2–V5 regular `PartyRosterSnapshot` entries (using total `Count`, which includes wounded members, and strictly excluding `PrisonerRoster`) into `CalradiaAI.Intelligence.Models.PartyRosterEntry` records with runtime Hero metadata:

```csharp
// Implemented in CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs:
new PartyRosterEntry(entry.TroopStringId, entry.Count)
{
    IsRuntimeHero = entry.IsHero,
    RuntimeDisplayName = entry.IsHero ? entry.RuntimeDisplayName : null,
    RuntimeCultureId = entry.IsHero ? entry.RuntimeCultureId : null
}
```

`LiveArmyAnalysisService` then executes `PartyCompositionAnalyzer.Analyze(entries, profile: null, languageCode: "tr")` over the single shared `ITroopRepository` instance.

## Known Limitations

- Operates on static `CalradiaAI.GameData` metadata plus caller-supplied runtime Hero identity/culture; party morale, food, perk bonuses, live XP/upgrade readiness, and battle conditions are outside this analyzer's scope.
- Does not produce an opaque aggregate "army power score" or natural-language tactical recommendations.
- Core `CultureDistribution` preserves canonical `CultureId` and English `FallbackNameEn`; Turkish culture display labels are resolved by the Web presentation layer (`IGameDataMetadataProvider.ResolveCultureDisplayName`).

## Running Automated Tests (27 tests)

```powershell
dotnet restore .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
```
