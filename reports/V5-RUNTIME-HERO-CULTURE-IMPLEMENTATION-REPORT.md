# CalradiaAI — V5 Implementation Report: Runtime Hero Identity & Culture Integration

**Date:** 2026-12-16  
**Target Bannerlord Version:** `v1.4.8.119303` (Compile Changeset `119303`)  
**Repository Baseline:** `main` (`23c4e24` — V4 Runtime Hero Identity)  
**Scope:** `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `CalradiaAI.Web`, automated tests, and English technical documentation.

---

## 1. Root Cause of V4 Hero Culture & Role Inconsistency

In V4 (`schemaVersion: 4`), `GameBridge` collected `IsHero` and `RuntimeDisplayName` from Bannerlord's runtime `Hero` objects, while `CalradiaAI.Web` (`PartyRosterPresentationService`) still copied `TroopRole`, `CultureId`, and `CultureDisplayName` from static `GameData` (`ResolvedTroopMetadata`):

1. **Wrong culture for player & static Heroes:** In `SandBoxCore/ModuleData/spnpccharacters.xml`, `main_hero` has a static default culture (`battania` / template culture). When the player creates a Vlandian Hero (e.g., `Geralt`, runtime `Hero.Culture.StringId == "vlandia"`), V4 still displayed the static GameData culture (`Batanya`) instead of `Vlandiya`.
2. **Missing culture for dynamically generated Heroes:** Companions and wanderers generated at runtime (e.g., `CharacterObject_2931` — *Bilgeç Arshul*, `CharacterObject_3766` — *Baharat Tüccarı Janab*) do not exist in static `GameData`, so V4 displayed `—` for their culture even though their runtime `Hero.Culture` is present in Bannerlord.
3. **Inconsistent Hero role:** Dynamically generated Heroes had `TroopRole = null` (`—`), while static Heroes could have `Unknown` (`Belirsiz`), instead of consistently presenting Hero entries as `Special` (Turkish UI: `Özel`).

---

## 2. Verified Bannerlord `v1.4.8.119303` Runtime APIs

Inspected directly against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll` and `TaleWorlds.Core.dll` via reflection and raw IL disassembly (zero reflection used at runtime in GameBridge):

| Member | Exact Verified Signature | Verified IL / Runtime Semantics |
|---|---|---|
| `Hero.Culture` | **Public mutable field** (`TaleWorlds.CampaignSystem.CultureObject`) — `IsPublic = True`, `IsInitOnly = False` | Directly stores the Hero's own runtime `CultureObject` (`MBObjectBase` subclass exposing `.StringId`). Never substitutes `Clan.Culture`, `Kingdom.Culture`, or static `BasicCharacterObject._culture`. Reference type; nullable at runtime. |
| `Hero.CharacterObject` | Property (`TaleWorlds.CampaignSystem.CharacterObject get_CharacterObject()`) | 7-byte IL returning `Hero._characterObject`. |
| `CharacterObject.Culture` | Property (`TaleWorlds.CampaignSystem.CultureObject get_Culture()`) | 32-byte IL: `this.IsHero ? this.HeroObject.Culture : (CultureObject)base.Culture`. |

**Collection expression used on Bannerlord's main thread (zero reflection):**
```csharp
var hero = character.HeroObject;
runtimeCultureId = hero != null && hero.Culture != null ? hero.Culture.StringId : null;
```

This strictly reads the character's own runtime Hero culture, never falls back to `Clan.Culture`, `Kingdom.Culture`, or `BasicCharacterObject._culture`, and preserves `null` whenever `HeroObject` or `Hero.Culture` is null.

---

## 3. Contracts V5 Changes (`CalradiaAI.Contracts`)

All changes are backward-compatible with V1, V2, V3, and V4:

- **DTO extensions:**
  - `PartyRosterEntry.RuntimeCultureId` (`string?`, JSON key `"runtimeCultureId"`).
  - `PrisonerRosterEntry.RuntimeCultureId` (`string?`, JSON key `"runtimeCultureId"`).
- **Schema constants (`SnapshotValidation.cs`):**
  - `SchemaVersionV5 = 5`, `LatestSchemaVersion = 5`, `SupportedSchemaVersions = [1, 2, 3, 4, 5]`.
  - `MaxRuntimeCultureIdLength = 128`.
  - `MaxV5PayloadBytes = 384 * 1024` (`393,216` bytes / 384 KiB). Existing limits unchanged (`V1 = 16 KiB`, `V2 = 64 KiB`, `V3 = 128 KiB`, `V4 = 256 KiB`).
- **Validation rules (`SnapshotValidator`):**
  - V1–V4 reject any non-null `RuntimeCultureId`.
  - V5 rejects non-Hero entries (`IsHero == false`) with non-null `RuntimeCultureId`.
  - V5 allows Hero entries (`IsHero == true`) with `RuntimeCultureId == null`.
  - V5 validates non-null Hero `RuntimeCultureId`: non-empty/non-whitespace, length `<= 128`, ASCII identifier characters `[A-Za-z0-9_.-]` only.
- **Serialization (`CampaignSnapshotSerializer`):**
  - Emits `"runtimeCultureId"` on regular and prisoner entries **only** when `SchemaVersion >= 5`. V1, V2, V3, and V4 JSON shapes are byte-for-byte preserved.

---

## 4. GameBridge Implementation (`CalradiaAI.GameBridge`)

- **`BannerlordPartyRosterAdapter.cs` & `BannerlordPrisonerRosterAdapter.cs`:**
  - Read `hero.Culture.StringId` strictly on Bannerlord's main thread when `character.IsHero` is true; detach immediately into primitive `string` on `RawRosterElement` / `RawPrisonerElement`.
  - Non-Hero entries always pass `runtimeCultureId: null`.
- **`PartyRosterCollector.cs` & `PrisonerRosterCollector.cs`:**
  - Added `RuntimeCultureId` to `RawRosterElement`, `RawPrisonerElement`, and internal aggregation structs.
  - Added `NormalizeRuntimeCultureId`: trims whitespace, enforces length `<= 128` and ASCII `[A-Za-z0-9_.-]`. Missing or malformed culture IDs normalize to `null` with DEBUG diagnostics without degrading `Complete` capture status.
  - Non-Hero entries always emit `RuntimeCultureId = null`.
  - Duplicate Hero stack merge tracks name conflicts and culture conflicts independently: matching or `null + value` merges cleanly; conflicting `RuntimeCultureId`s clear `RuntimeCultureId = null` and mark `Partial` + `RosterHeroIdentityConflict` / `PrisonerHeroIdentityConflict`; mixed `IsHero` flags clear both `RuntimeDisplayName` and `RuntimeCultureId`.
- **`CampaignSnapshotFactory.cs` & `CampaignSnapshotBehavior.cs`:**
  - Added `CreateActiveV5Snapshot` while keeping V1–V4 active factory methods and V1 `CreateSessionEndedSnapshot` intact.
  - `CampaignSnapshotBehavior.BuildCurrentSnapshotOnMainThread` now emits **Schema V5** active campaign snapshots every 4 seconds (and on campaign start/load), while `OnGameEnd` continues publishing V1 `mainMenu` clearing snapshots.
  - Added `HeroCulture={heroCulture}` to initial DEBUG roster diagnostics for transparent local log inspection.

---

## 5. Web Backend & Presentation Changes (`CalradiaAI.Web`)

- **Ingestion & Limits (`Program.cs`, `SnapshotJsonParser.cs`, `CampaignSnapshotJsonConverter.cs`, `SnapshotStore.cs`):**
  - Transport ceiling raised to `MaxV5PayloadBytes` (`384 KiB`), while `SnapshotJsonParser` continues enforcing exact per-version limits (`V1=16 KiB`, `V2=64 KiB`, `V3=128 KiB`, `V4=256 KiB`, `V5=384 KiB`).
  - `/api/health` now exposes `latestSchemaVersion: 5`, `supportedSchemaVersions: [1, 2, 3, 4, 5]`, and `maxV5PayloadBytes: 393216`.
  - Strict property whitelists (`AllowedV5RosterEntryProperties`, `AllowedV5PrisonerRosterEntryProperties`) accept optional `"runtimeCultureId"` on V5 while rejecting `"runtimeCultureId"` on V1–V4 and rejecting duplicate keys or unknown fields on V5.
  - `CampaignSnapshotJsonConverter` emits `"runtimeCultureId"` only when `SchemaVersion >= 5`.
  - `SnapshotStore` clones and preserves `RuntimeCultureId` for both regular and prisoner entries and propagates V5 payloads over SignalR (`/hubs/game`).
- **Culture Localization (`GameDataMetadataProvider.cs`):**
  - Exposed `ResolveCultureDisplayName(string? cultureId)` on `IGameDataMetadataProvider`:
    1. Returns `null` for null/whitespace.
    2. Maps all 16 official Bannerlord cultures to Turkish display names (`vlandia` → `Vlandiya`, `khuzait` → `Kuzait`, `aserai` → `Aseray`, `battania` → `Batanya`, `empire` → `İmparatorluk`, `sturgia` → `Sturgiya`, etc.) even when `gamedata.json` is absent.
    3. Falls back to GameData `CultureDefinition.FallbackNameEn` if present.
    4. Otherwise preserves `cultureId` verbatim without fabricating a localized name.
- **Hero Presentation Rules (`PartyRosterPresentationService.cs`):**
  - For every runtime Hero entry (`entry.IsHero == true`), in **both** regular and prisoner rosters:
    - Runtime name takes precedence over static GameData fallback / `TroopStringId`.
    - `IsHero = true`, `TroopKind = "Hero"` (Turkish UI: `Kahraman`).
    - `TroopRole = "Special"` (Turkish UI: `Özel`, already mapped in `wwwroot/app.js` and `#rosterRoleFilter`).
    - Runtime culture strictly takes precedence with **zero static GameData fallback**:
      - Localizable `runtimeCultureId` → Turkish culture name (`"Vlandiya"`, `"Kuzait"`, `"Aseray"`, ...).
      - Unlocalizable `runtimeCultureId` → `runtimeCultureId` preserved verbatim.
      - Missing/`null` `runtimeCultureId` → `CultureId = null`, `CultureDisplayName = null` (UI renders `—`), never falling back to static GameData Hero culture (even for `main_hero`).
  - Non-Hero entries (`entry.IsHero == false`) preserve existing GameData-based localization, culture, role, and tier completely unchanged.

---

## 6. Build & Automated Test Verification

### Release Builds (All 0 Warnings, 0 Errors)

- `CalradiaAI.Contracts` (`netstandard2.0`): **0 warnings, 0 errors**
- `CalradiaAI.GameBridge` (`netstandard2.0` against Bannerlord `v1.4.8.119303`): **0 warnings, 0 errors** (zero TaleWorlds DLLs copied into output)
- `CalradiaAI.Web` (`net10.0`): **0 warnings, 0 errors**
- `CalradiaAI.Contracts.Tests`, `CalradiaAI.GameBridge.Tests`, `CalradiaAI.Web.Tests`: **0 warnings, 0 errors**

### Release Output Hashes (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`)

| File | Size | SHA-256 |
|---|---:|---|
| `CalradiaAI.GameBridge.dll` | 69,120 B | `5938722BDD455FA00FB0D8559C23A56AA6C4123E58E87106CD2416512AC56E99` |
| `CalradiaAI.Contracts.dll` | 34,816 B | `7E8A68E8AF168D7ECCDB37958DFECD72E0AD590447F13453CE9992C0CEB00F59` |

### Automated Test Suites (221/221 Passed)

| Suite | Result | V5 Coverage |
|---|---:|---|
| `CalradiaAI.Contracts.Tests` | **50/50 PASS** | Tests 46–50: V1–V4 wire invariance & `runtimeCultureId` rejection, V5 serialization/round-trip, Hero/non-Hero & identifier validation, strict duplicate/unknown key & V6 rejection, V1–V5 payload limits (`100+100` V5 payload = `26,769 B` vs `393,216 B` limit). |
| `CalradiaAI.GameBridge.Tests` | **80/80 PASS** | V5 regular & prisoner collectors (culture preservation, null handling, invalid normalization, non-Hero stripping, duplicate culture conflicts), `CreateActiveV5Snapshot` + live loopback HTTP E2E to `CalradiaAI.Web` + V1 `mainMenu` clearing. |
| `CalradiaAI.Web.Tests` | **13/13 PASS** | `HeroCultureV5PresentationTests` (Tests A–H: Geralt `main_hero` Vlandia override, Bilgeç Arshul Khuzait, Baharat Tüccarı Janab Aserai, unknown runtime culture verbatim, missing runtime culture with NO static fallback, prisoner Heroes, non-Hero regression, V1–V4 compatibility, SignalR V5 propagation, 413 >384 KiB, missing GameData fallback). |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | **31/31 PASS** | Test #31 verifies Turkish UI renders `Özel` role, `Kahraman` kind, `Vlandiya`, verbatim modded culture, `—` missing culture, `#rosterRoleFilter` `"Special"` filtering, and prisoner Hero rendering. |
| `CalradiaAI.Tests` (WPF) | **5/5 PASS** | Unchanged WPF baseline verified green. |
| `CalradiaAI.GameData.Tests` | **19/19 PASS** | Unchanged static GameData baseline + live `v1.4.8.119303` XML verification green. |
| `CalradiaAI.Intelligence.Tests` | **23/23 PASS** | Unchanged deterministic analyzer baseline green. |

---

## 7. Backward Compatibility Summary

- **V1 (`16 KiB`), V2 (`64 KiB`), V3 (`128 KiB`), V4 (`256 KiB`):** Fully accepted by `CalradiaAI.Web` and re-serialized with their exact historical wire formats (never leaking `"runtimeCultureId"` into V1–V4 JSON).
- **V4 Heroes:** Under V5 presentation rules, runtime Hero entries (`IsHero == true`) from V4 payloads (which have `RuntimeCultureId == null`) now also resolve `TroopRole = "Special"` (`Özel`) and `CultureDisplayName = null` (`—`) rather than falling back to inaccurate static GameData Hero cultures.
- **V1 `mainMenu` session clearing:** Continues clearing active V5 snapshots cleanly on return to main menu.

---

## 8. Remaining Limitations & Verification Boundary

- **Real in-game Bannerlord runtime verification is NOT yet completed:** API signatures and IL behavior (`Hero.Culture`, `CharacterObject.get_Culture`, `Hero.CharacterObject`) were directly verified against the installed `v1.4.8.119303` assemblies, and the full HTTP + SignalR + presentation pipeline was verified end-to-end with synthetic snapshots. Live gameplay verification requires manual installation of the new Release DLLs into Bannerlord and loading a real campaign save.
- **Modded cultures:** Cultures outside the 16 official Bannerlord cultures and not defined in `GameData` are intentionally preserved verbatim by their `runtimeCultureId` rather than fabricating Turkish translations.
- **Top-level `CampaignSnapshot.Culture`:** Intentionally left unchanged (`null` in GameBridge) as V5 is scoped strictly to roster entries.

---

## 9. Manual In-Game Verification Procedure

1. Close Bannerlord and the TaleWorlds Launcher completely.
2. Back up any existing `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge` folder to `%LOCALAPPDATA%\CalradiaAI\Backups\Bannerlord\`.
3. Preview and then install the freshly built V5 module:
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
4. Verify the installed DLL SHA-256 hashes in `$game\Modules\CalradiaAI.GameBridge\bin\Win64_Shipping_Client\` match Section 6 above.
5. Start the local Web dashboard in a PowerShell terminal:
   ```powershell
   dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release
   ```
6. Open `http://127.0.0.1:5187` in the browser, launch Bannerlord `v1.4.8.119303` with `CalradiaAI.GameBridge` enabled, and load your campaign save (e.g., *Geralt* with companions such as *Bilgeç Arshul* and *Baharat Tüccarı Janab*, plus any prisoner lords).
7. Verify in-game:
   - `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_*.log` shows `Schema=v5` and `HeroCulture=<cultureId>` entries for Heroes.
   - `GET http://127.0.0.1:5187/api/snapshot/latest` shows `"schemaVersion": 5` and non-null `"runtimeCultureId"` on Hero entries (and `null` on non-Hero troops).
   - Clicking **Birlik Üyeleri** opens the modal showing:
     - **Geralt:** Rol = `Özel`, Tür = `Kahraman`, Kültür = `Vlandiya` (not `Batanya`).
     - **Companions** (e.g., *Bilgeç Arshul*, *Baharat Tüccarı Janab*): Rol = `Özel`, Tür = `Kahraman`, Kültür = actual localized runtime culture.
     - **Prisoner Heroes** (in **Esirler** tab): Tür = `Kahraman`, Rol = `Özel`, Kültür = actual localized runtime culture.
     - **Regular troops & prisoners:** Turkish names, roles, cultures, and tiers unchanged.
   - Returning to the main menu clears the campaign and transitions the dashboard back to `BAĞLANTI BEKLENİYOR`.
