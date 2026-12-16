# CalradiaAI GameBridge (Bannerlord v1.4.8.119303)

Singleplayer read-only telemetry module for **Mount & Blade II: Bannerlord `v1.4.8.119303`** (Compile Changeset `119303`).

> Existing Turkish documentation is preserved untouched in [`README.md`](README.md). This English technical guide reflects the current **V5 (Runtime Hero Identity & Culture Snapshot Publisher)** implementation.

## Responsibilities & Boundaries

- Targets `netstandard2.0` and references six local `TaleWorlds.*.dll` assemblies (`Private="false"`, never copied into build output or committed to the repository).
- Shares DTOs, validation, and zero-dependency JSON serialization via `CalradiaAI.Contracts` (`CalradiaAI.Contracts.dll` is deployed alongside `CalradiaAI.GameBridge.dll`).
- Strictly read-only: never mutates campaign state, troop rosters, gold, AI orders, or save data (`SyncData` is intentionally empty).
- Does **not** reference `CalradiaAI.GameData` or `CalradiaAI.Intelligence`, and does **not** perform troop classification, tier lookup, or army composition analysis inside Bannerlord.

## Verified Bannerlord API & Count Semantics (`v1.4.8.119303`)

Verified against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll` (IL inspection and isolated `TroopRoster.CreateDummyTroopRoster()` execution):

- **Main party regular member roster:** `Campaign.MainParty.Party.MemberRoster` (`TaleWorlds.CampaignSystem.Roster.TroopRoster`). Prisoners and other parties are excluded.
- **Main party prisoner roster:** `Campaign.MainParty.Party.PrisonRoster` (and `MobileParty.PrisonRoster`, which delegates to `PartyBase.PrisonRoster`), also typed as `TroopRoster`. Verified via IL that `PartyBase.NumberOfPrisoners` delegates directly to `PrisonRoster.TotalManCount` (`_totalRegulars + _totalHeroes`) and `MobileParty.AddPrisoner` → `PartyBase.AddPrisoner` → `PrisonRoster.AddToCounts` takes no prisoner-specific wounded count parameter.
- **Main-thread enumeration:** Both rosters are read via `Count` + `GetElementCopyAtIndex(int)` on Bannerlord's main thread (avoiding cached `MBList<TroopRosterElement>` allocations on periodic ticks).
- **Runtime Hero identity & culture (`v1.4.8.119303` IL verified):**
  - `CharacterObject.IsHero` checks `_heroObject != null`.
  - When `IsHero == true`, `Hero.Name` (`TextObject`) is converted to a detached `string` via `TextObject.ToString()` strictly on Bannerlord's main thread (falling back to `CharacterObject.Name` if `HeroObject.Name` is null).
  - `Hero.Culture` is a **public mutable `CultureObject` field** holding the Hero's own runtime character culture (verified via IL that `CharacterObject.get_Culture` returns `this.IsHero ? this.HeroObject.Culture : (CultureObject)base.Culture`). GameBridge reads `hero.Culture.StringId` directly when `IsHero == true` and preserves `null` when unavailable—**never** substituting `Clan.Culture`, `Kingdom.Culture`, or static `BasicCharacterObject._culture`.
  - Non-Hero entries always emit `IsHero = false`, `RuntimeDisplayName = null`, and `RuntimeCultureId = null` so ordinary troops continue using canonical `StringId` + GameData Turkish localization.
  - Canonical `TroopStringId` is never replaced by `RuntimeDisplayName`.
- **Regular member count semantics (1:1 with Contracts `Roster`):**
  - `TroopRosterElement.Number` = **total** members of that troop stack, **including wounded** → maps to `PartyRosterEntry.Count`.
  - `TroopRosterElement.WoundedNumber` = **wounded subset** of `Number` (for heroes, Bannerlord's getter inspects `Character.HeroObject.IsWounded` and returns `1` or `0`) → maps to `PartyRosterEntry.WoundedCount`.
  - `HealthyCount = Count - WoundedCount` (derived via `PartyRosterEntry.GetHealthyCount()`).
  - `MemberRoster.TotalManCount` equals `sum(Number)` (including heroes and wounded, excluding prisoners) → preserved verbatim in parent `CampaignSnapshot.TroopCount`.
- **Prisoner count semantics (1:1 with Contracts V3 `PrisonerRoster`):**
  - `TroopRosterElement.Number` = total prisoners of that troop type → maps to `PrisonerRosterEntry.Count`.
  - `PrisonRoster.TotalManCount` (identical to `PartyBase.NumberOfPrisoners`) is used to reconcile `PrisonerRoster.CapturedTotalCount`.
  - Prisoner counts are **never** merged into `Roster` and **never** added to `CampaignSnapshot.TroopCount`.
  - Prisoner wounded counts are intentionally omitted (not exposed by Bannerlord's prisoner APIs).

## Snapshot Publication & Lifecycle

- **Active campaign snapshots:** Published every **4 seconds** (and immediately on `OnCharacterCreationIsOverEvent` / `OnGameLoadFinishedEvent`) using **schema version 5** (`schemaVersion: 5`) carrying `roster`, `prisonerRoster`, and per-entry runtime Hero identity & culture fields (`isHero`, `runtimeDisplayName`, `runtimeCultureId`).
- **Session-end (`mainMenu`):** On `OnGameEnd`, publishes a **schema version 1** `mainMenu` clearing snapshot (`roster` and `prisonerRoster` omitted) so the local Web backend transitions to `waiting` and clears active campaign state (including any previous campaign's prisoners).
- **Module unload (`OnSubModuleUnloaded`):** Deactivates the behavior without enqueueing a racy `disconnected` HTTP request; the Web backend's 10-second stale monitor handles abrupt game shutdown.
- **Loopback transport:** `POST http://127.0.0.1:5187/api/snapshots` only (loopback-guarded), serialized via `CalradiaAI.Contracts.CampaignSnapshotSerializer` with version-aware UTF-8 payload limits (**16 KiB** for V1, **64 KiB** for V2, **128 KiB** for V3, **256 KiB** for V4, **384 KiB** for V5).
- **Non-blocking publisher:** Single-slot (`latest-snapshot-wins`) background worker thread with local `SnapshotValidator.Validate` gate, bounded exponential retry backoff on transient errors, and no infinite retry on HTTP `4xx`.

## Roster Aggregation, Capture Status & Limits

`PartyRosterCollector` (regular members) and `PrisonerRosterCollector` (prisoners) are completely TaleWorlds-free and operate on detached primitive structs (`RawRosterElement` and `RawPrisonerElement`) captured on Bannerlord's main thread:

- **Duplicate merging:** Duplicate ordinal `StringId` stacks sum counts using `checked` arithmetic. Case differences (`Imperial_Recruit` vs `imperial_recruit`) are preserved separately.
- **Deterministic ordering:** Output `Entries` are sorted by `TroopStringId` using `StringComparer.Ordinal`.
- **Zero-count slots:** Empty slots (`Number == 0`) are ignored and omitted without degrading `Complete`.
- **Empty prisoner roster:** When `PrisonRoster` is read successfully and the player has `0` prisoners, `PrisonerRoster` is emitted as `Complete` with empty `Entries`, `CapturedTotalCount = 0`, and empty `DiagnosticCodes` (never `Unavailable`).
- **256-entry cap (per roster):** Each roster independently caps at `256` unique `StringId`s (`MaxRosterEntries` / `MaxPrisonerRosterEntries`). Exceeding 256 keeps the first 256 ordinal entries, marks that roster `Partial`, and emits `EntrySkipped` + `CaptureIncomplete` diagnostic codes.
- **Capture status rules (independent per roster):**
  - `Complete`: `CapturedTotalCount` matches the verified Bannerlord total (`MemberRoster.TotalManCount` for `Roster`, `PrisonRoster.TotalManCount` for `PrisonerRoster`), no skipped/invalid entries, empty `DiagnosticCodes`.
  - `Partial`: One or more invalid/missing/truncated entries or `CapturedTotalCount < expectedTotal`; non-empty `DiagnosticCodes`. Parent `TroopCount` is **never** overwritten with `CapturedTotalCount` and **never** includes prisoners.
  - `Unavailable`: Source roster unavailable/failed, missing/invalid expected total, aggregation overflow, or contradictory `CapturedTotalCount > expectedTotal`; `Entries` is empty, totals are `0`, and `DiagnosticCodes` is non-empty.

## Threading Boundary & Logging

- **Main thread (`BannerlordPartyRosterAdapter`, `BannerlordPrisonerRosterAdapter`, `CampaignSnapshotBehavior`):** Reads `Hero`, `Clan`, `MobileParty`, `MemberRoster`, and `PrisonRoster` strictly on Bannerlord's main thread and immediately detaches primitive values into `RawRosterElement[]`, `RawPrisonerElement[]`, and `CampaignSnapshot`.
- **Background thread (`SnapshotPublisher` + `LoopbackHttpSnapshotTransport`):** Holds zero TaleWorlds references; performs validation, JSON serialization, and loopback HTTP I/O off the game thread.
- **Dual logging (`GameBridgeLogger`):**
  - Native RGL log (`C:\ProgramData\Mount and Blade II Bannerlord\logs\rgl_log_*.txt`): preserves the `[CalradiaAI.GameBridge] Kampanya özeti | ...` line verbatim; deduplicates non-`Complete` roster warnings so consecutive identical warnings are logged once to RGL and subsequently only to DEBUG.
  - Dedicated GameBridge log (`%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_DD-MM-YY-N.log`): receives detailed roster diagnostics, per-tick concise summaries, and technical error details without spamming RGL.

## Build & Manual Installation

> Installation is always performed manually by the user after closing Bannerlord and its launcher.

```powershell
Set-Location -LiteralPath 'D:\repo\CalradiaAI-Starter'
$game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$project = '.\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj'

dotnet restore $project "-p:BannerlordGameDir=$game"
dotnet build $project -c Release --no-restore "-p:BannerlordGameDir=$game"

# Preview installation (copies CalradiaAI.GameBridge.dll, CalradiaAI.Contracts.dll, and SubModule.xml)
.\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf

# Run actual installation only after backing up/moving any previous Modules\CalradiaAI.GameBridge folder
.\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
```
