# CalradiaAI — Runtime Hero Identity Implementation Report (Contracts-4, GameBridge-7 & Web-4.1)

**Milestones Covered:** Contracts-4, GameBridge-7, Web-4.1  
**Date:** 2026-12-16  
**Target Bannerlord Version:** `v1.4.8.119303` (`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`)  
**Repository:** `D:\repo\CalradiaAI-Starter` (branched cleanly off `origin/main` `5fa5dae`)

---

## 1. Executive Summary & Verification Matrix

CalradiaAI now supports **schema version 4 (`schemaVersion: 4`)**, transmitting runtime Hero identity (`isHero`, `runtimeDisplayName`) on both regular party member entries and prisoner roster entries while preserving canonical `TroopStringId`s, full V1/V2/V3 backward compatibility, and Turkish GameData localization for ordinary troops.

This resolves the limitation observed in live Bannerlord campaigns where `main_hero` resolved to its static XML fallback (`"Eren"`) and runtime-generated companions (e.g., `CharacterObject_2931`, `CharacterObject_3766`) had `0` matching static records in `gamedata.json`.

| Verification Layer | Status | Evidence / Boundary |
|---|---|---|
| **Implemented** | **Yes** | Contracts V4 schema/validator/serializer, GameBridge-7 main-thread Hero extraction & conflict-safe aggregation, Web-4.1 V4 ingestion/cloning/Hero precedence & UI badge refinement. |
| **Built (`Release`)** | **Passed (0 warnings, 0 errors)** | All repository projects built cleanly in `Release`, including `CalradiaAI.GameBridge` against local Bannerlord `v1.4.8.119303` DLLs (zero TaleWorlds DLLs copied to output). |
| **Automated Tests Passed** | **210 / 210 Passed** | `Contracts.Tests` **45/45**, `GameBridge.Tests` **76/76**, `Web.Tests` **12/12**, `roster-viewer.test.cjs` **30/30**, `GameData.Tests` **19/19**, `Intelligence.Tests` **23/23**, `CalradiaAI.Tests` **5/5**. |
| **Browser Tested** | **Automated DOM tests only for V4** | Web-4 visual QA ran across 4 viewports on V3; Web-4.1 UI changes (suppressing `"Tanımlanamadı"` for resolved runtime Heroes and showing `"Kahraman adı alınamadı"` when missing) were verified via automated Node.js DOM tests (`roster-viewer.test.cjs` #30). |
| **Real Bannerlord Runtime Verified** | **Not performed yet** | Per deployment policy, `install-gamebridge.ps1` was not executed and Bannerlord files were not modified. Manual installation and live-campaign verification of the player's actual Heroes await user execution. |
| **Deferred** | **Next Milestone** | Live Campaign Intelligence Integration. |

---

## 2. Verified Bannerlord Runtime Hero APIs (`v1.4.8.119303`)

Directly inspected `TaleWorlds.CampaignSystem.dll` and `TaleWorlds.Localization.dll` via reflection and IL disassembly:

| Member | Declaring Type | Verified IL / Runtime Behavior |
|---|---|---|
| `IsHero` | `TaleWorlds.CampaignSystem.CharacterObject` | 10-byte IL: directly tests `this._heroObject != null`. |
| `HeroObject` | `TaleWorlds.CampaignSystem.CharacterObject` | 7-byte IL: returns `this._heroObject` (`TaleWorlds.CampaignSystem.Hero`). |
| `Name` | `TaleWorlds.CampaignSystem.Hero` | 7-byte IL: returns `this._name` (`TaleWorlds.Localization.TextObject`), containing the full user-visible Hero name (including titles/epithets, distinct from `Hero.FirstName`). |
| `Name` | `TaleWorlds.CampaignSystem.CharacterObject` | 27-byte IL: checks `IsHero` → returns `HeroObject.Name` when Hero, else `BasicCharacterObject.Name`. |
| `ToString()` | `TaleWorlds.Localization.TextObject` | 63-byte IL: resolves display text via `MBTextManager.ProcessTextToString` with internal exception handling, producing a detached `System.String`. |

**Static GameData Evidence (`%LOCALAPPDATA%\CalradiaAI\GameData\v1.4.8.119303\gamedata.json`):**
- Total indexed definitions: `1,583` (`417` static `ActiveHeroes` from XML).
- `main_hero` exists statically with `TroopKind = Hero` and `FallbackNameEn = "Eren"` (not the player's live character name).
- Static records matching `^CharacterObject_`: **`0`** (runtime-generated companions/wanderers are campaign-specific and intentionally excluded from static extraction).

---

## 3. Contracts-4: Schema V4 Design & Compatibility

- **Extended DTOs (`PartyRosterEntry` & `PrisonerRosterEntry`):**
  - `bool IsHero` (runtime Hero identity flag)
  - `string? RuntimeDisplayName` (optional runtime Hero display name; always `null` for non-Hero entries)
  - Canonical `TroopStringId`, regular `Count` / `WoundedCount`, and separate prisoner `Count` (no prisoner wounded count) remain unchanged.
- **New Diagnostic Codes:**
  - `PartyRosterDiagnosticCodes.RosterHeroIdentityConflict`
  - `PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict`
- **Dedicated Length & Payload Constants (`SnapshotConstants`):**
  - `SchemaVersionV4 = 4`, `LatestSchemaVersion = 4`, `SupportedSchemaVersions = [1, 2, 3, 4]` (`SupportedSchemaVersion = 1` preserved).
  - `MaxRuntimeDisplayNameLength = 256` (dedicated display-name limit, distinct from `MaxTroopStringIdLength = 128`).
  - `MaxV4PayloadBytes = 256 * 1024` (`262,144 B` / `256 KiB`), preserving V1=`16 KiB`, V2=`64 KiB`, V3=`128 KiB` unchanged.
- **Measured V4 UTF-8 Payload Sizes (`CalradiaAI.Contracts.Tests`):**
  - Representative V4 snapshot (3 regular incl. 2 Heroes + 2 prisoner incl. 1 Hero): `993 B`
  - Max-bound V4 non-Hero dual roster (`256 + 256` × `128`-char IDs): `107,474 B` (`104.96 KiB`)
  - Theoretical worst-case V4 all-Hero dual roster (`256 + 256` × `128`-char IDs × `256`-char `runtimeDisplayName`s): `237,010 B` (`231.46 KiB`, leaving `25,134 B` headroom under `256 KiB`).
- **Validation Rules (`SnapshotValidator`):**
  - V1/V2/V3 payloads reject `IsHero == true` and non-null `RuntimeDisplayName` in both DTO validation and strict JSON parsing.
  - V4 rejects non-Hero entries carrying non-null `RuntimeDisplayName`.
  - V4 accepts Hero entries with `RuntimeDisplayName == null` (identity known, name unavailable) without failing numeric validation.
  - V4 preserves Turkish/Unicode characters in `RuntimeDisplayName`, rejects blank/whitespace-only strings, rejects strings `> 256` characters, and rejects control characters.
- **Version-Aware Wire Serialization (`CampaignSnapshotSerializer` & `CampaignSnapshotJsonConverter`):**
  - V1 omits `roster`, `prisonerRoster`, `isHero`, and `runtimeDisplayName`.
  - V2 emits `roster` (3 fields per entry) and omits `prisonerRoster`, `isHero`, and `runtimeDisplayName`.
  - V3 emits `roster` (3 fields) and `prisonerRoster` (2 fields) without `isHero` or `runtimeDisplayName`.
  - V4 emits `isHero` and `runtimeDisplayName` on both regular (5 fields) and prisoner (4 fields) entries.

---

## 4. GameBridge-7: Main-Thread Extraction & Identity Aggregation

- **Main-thread adapters (`BannerlordPartyRosterAdapter.cs` & `BannerlordPrisonerRosterAdapter.cs`):**
  - Strictly on Bannerlord's main thread, check `character != null && character.IsHero`.
  - If Hero, read `(character.HeroObject != null ? character.HeroObject.Name : character.Name)?.ToString()` into a detached `string` inside `RawRosterElement` / `RawPrisonerElement`.
  - Non-Hero entries always set `isHero = false` and `runtimeDisplayName = null`.
  - Zero `Hero`, `CharacterObject`, `TextObject`, or `TroopRoster` references escape to collectors or background threads (verified by reflection test).
- **Aggregation & Conflict Rules (`PartyRosterCollector.cs` & `PrisonerRosterCollector.cs`):**
  - Normalizes control characters/whitespace on `RuntimeDisplayName` and caps at `256` characters while preserving exact Turkish Unicode characters.
  - Missing Hero runtime name (`IsHero = true, RuntimeDisplayName = null`) logs a technical DEBUG note and **does not** degrade a mathematically complete numeric roster to `Partial`.
  - Duplicate canonical `StringId` stacks with matching Hero identity merge counts with `checked` arithmetic and retain the consistent name.
  - Duplicate stacks with conflicting non-empty runtime names or inconsistent `IsHero` flags **never silently pick one name**: numeric counts are preserved if unambiguous, `RuntimeDisplayName` is cleared to `null`, a technical English DEBUG log is recorded, and the roster is marked `Partial` with `RosterHeroIdentityConflict` / `PrisonerHeroIdentityConflict`.
- **Active Publication (`CampaignSnapshotFactory.cs` & `CampaignSnapshotBehavior.cs`):**
  - Active campaign snapshots now publish via `CreateActiveV4Snapshot(...)` (`schemaVersion: 4`) on the existing 4-second cadence.
  - `OnSessionEnded` continues publishing V1 `mainMenu` clearing snapshots; `OnModuleUnloading` and non-blocking single-slot `SnapshotPublisher` behavior remain unchanged.

---

## 5. Web-4.1: Name Resolution Precedence & Hero Presentation

- **Deterministic Precedence (`PartyRosterPresentationService.ResolveHeroAwareIdentity`):**
  - **V4 Hero (`IsHero == true`):**
    1. Non-empty `RuntimeDisplayName` → used as `DisplayName` (`IsRuntimeNameResolved = true`), taking precedence over static GameData fallbacks (e.g., overriding `main_hero`'s static `"Eren"`).
    2. Missing `RuntimeDisplayName` + exact static GameData record → uses static GameData localized name (`IsRuntimeNameResolved = false`).
    3. Missing `RuntimeDisplayName` + no static GameData record → displays canonical `TroopStringId` (`IsRuntimeNameResolved = false`).
    - Always classifies `TroopKind = "Hero"` (displayed as **`Kahraman`**), even when static GameData has no record; never fabricates role, tier, or culture (unavailable fields remain `null` → `"—"`).
  - **Non-Hero (`IsHero == false` or V2/V3):** Unchanged Turkish GameData localization and `StringId` fallback for unresolved modded troops.
- **Applied Across All Three Viewer Tabs:**
  - `Ordum`, `Yaralılar`, and `Esirler` all use runtime Hero identity resolution while keeping regular and prisoner totals strictly independent.
  - In `wwwroot/app.js`, resolved runtime Heroes (`isHero && isRuntimeNameResolved`) display their actual name and `Kahraman` type **without** a `"Tanımlanamadı"` warning badge. Heroes with unavailable runtime names and no static record show a restrained `"Kahraman adı alınamadı"` badge.
  - All rendering continues using `textContent` and `createElement` exclusively (zero `innerHTML`). Runtime Hero names are searchable across all tabs.

---

## 6. Release Build Results, DLL Hashes & Automated Test Results

### Release Builds (0 warnings, 0 errors)

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
dotnet restore .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj "-p:BannerlordGameDir=$game"
dotnet build .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release --no-restore "-p:BannerlordGameDir=$game"
dotnet build .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore
```

### Release Deployment Artifacts (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`)

- `CalradiaAI.GameBridge.dll` (`65,536 bytes`)  
  SHA-256: `87FADD05FCABD26B70FF5E348303D278D2EBB341412255A41330CB78632FE7C6`
- `CalradiaAI.Contracts.dll` (`33,280 bytes`)  
  SHA-256: `268DBAE9B0CB2DA5AE15C3C1B9035E4F61C0A8044F0B75F16915D00EA5394685`
- Zero `TaleWorlds.*.dll` files copied to build output.

### Automated Test Execution Results

| Suite | Target / Runtime | Passed / Total |
|---|---|---:|
| `CalradiaAI.Contracts.Tests` | `net10.0` | **45 / 45** |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **76 / 76** |
| `CalradiaAI.Web.Tests` | `net10.0` | **12 / 12** |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **30 / 30** |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19 / 19** |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **23 / 23** |
| `CalradiaAI.Tests` | `net8.0-windows` | **5 / 5** |
| **Total** | — | **210 / 210** |

---

## 7. Manual Installation & Real Bannerlord Runtime Verification Checklist

**Real Runtime Verification Status:** **Not performed yet** (installer not executed; Bannerlord directory untouched).

1. Close Bannerlord, the TaleWorlds launcher, and any older `CalradiaAI.Web` instance.
2. Back up/move the previous `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge` folder out of `Modules\`.
3. Preview and install GameBridge-7:
   ```powershell
   Set-Location -LiteralPath 'D:\repo\CalradiaAI-Starter'
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
4. Verify installed DLL SHA-256 hashes match Section 6 (`87FADD05...` and `268DBAE9...`).
5. Start the updated `CalradiaAI.Web` (`Set-Location .\CalradiaAI.Web; dotnet .\bin\Release\net10.0\CalradiaAI.Web.dll`).
6. Launch Bannerlord with **CalradiaAI GameBridge v0.2.0** enabled, load your campaign save, and verify via `GET http://127.0.0.1:5187/api/snapshot/latest`, `GET http://127.0.0.1:5187/api/snapshot/latest/roster-details`, and the Dashboard modal:
   - `snapshot.schemaVersion == 4`
   - All three expected Heroes appear with their live Bannerlord runtime names, `isHero == true`, `count == 1`, unchanged canonical `StringId`s, and `Kahraman` type in the Dashboard without `"Tanımlanamadı"` badges.
   - Regular troop total, wounded counts, and separate prisoner total remain accurate and independent.

---

## 8. All Changed Files & Known Limitations

### Created
- `CalradiaAI.Contracts.Tests/HeroIdentityContractTests.cs`
- `CalradiaAI.GameBridge.Tests/HeroIdentityCollectorTests.cs`
- `CalradiaAI.Web.Tests/HeroIdentityPresentationTests.cs`
- `reports/RUNTIME-HERO-IDENTITY-IMPLEMENTATION-REPORT.md`

### Modified
- `CalradiaAI.Contracts/PartyRosterSnapshot.cs`
- `CalradiaAI.Contracts/PrisonerRosterSnapshot.cs`
- `CalradiaAI.Contracts/SnapshotValidation.cs`
- `CalradiaAI.Contracts/CampaignSnapshotSerializer.cs`
- `CalradiaAI.Contracts.Tests/Program.cs`
- `CalradiaAI.GameBridge/BannerlordPartyRosterAdapter.cs`
- `CalradiaAI.GameBridge/BannerlordPrisonerRosterAdapter.cs`
- `CalradiaAI.GameBridge/PartyRosterCollector.cs`
- `CalradiaAI.GameBridge/PrisonerRosterCollector.cs`
- `CalradiaAI.GameBridge/CampaignSnapshotFactory.cs`
- `CalradiaAI.GameBridge/CampaignSnapshotBehavior.cs`
- `CalradiaAI.GameBridge/README.en.md`
- `CalradiaAI.GameBridge.Tests/Program.cs`
- `CalradiaAI.Web/Program.cs`
- `CalradiaAI.Web/Models/RosterPresentationModels.cs`
- `CalradiaAI.Web/Services/SnapshotJsonParser.cs`
- `CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs`
- `CalradiaAI.Web/Services/SnapshotStore.cs`
- `CalradiaAI.Web/Services/PartyRosterPresentationService.cs`
- `CalradiaAI.Web/wwwroot/app.js`
- `CalradiaAI.Web/README.en.md`
- `CalradiaAI.Web.Tests/Program.cs`
- `CalradiaAI.Web.Tests/roster-viewer.test.cjs`

### Known Limitations
- **Real Bannerlord runtime verification pending:** Manual GameBridge-7 installation and live savegame check are required before final acceptance.
- **No static metadata for runtime-spawned companions:** Runtime companions without static XML entries display their runtime name and `Kahraman` type with `"—"` for role, culture, and tier by design (no fabrication).
- **Language of runtime Hero names:** `Hero.Name.ToString()` reflects the active Bannerlord client language; ordinary non-Hero troops continue using static GameData Turkish localization regardless of client language.
