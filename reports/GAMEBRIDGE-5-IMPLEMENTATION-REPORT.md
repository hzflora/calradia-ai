# CalradiaAI — GameBridge-5 Implementation Report

**Milestone:** GameBridge-5 — Detailed Party Roster Collector  
**Date:** 2026-12-16  
**Target Bannerlord Version:** `v1.4.8.119303` (`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`)  
**Repository:** `D:\repo\CalradiaAI-Starter`

---

## 1. Executive Summary

`CalradiaAI.GameBridge` has been extended to read the player's main party member roster on Bannerlord's main thread, aggregate troop stacks deterministically by canonical `CharacterObject.StringId`, capture accurate total and wounded counts, construct Contracts V2 `PartyRosterSnapshot` payloads, and publish active campaign snapshots using **schema version 2** (`schemaVersion: 2`) through the existing non-blocking `SnapshotPublisher` and shared `CampaignSnapshotSerializer`.

**Verification status at a glance:**
- **Implemented:** Modular roster adapter (`BannerlordPartyRosterAdapter`), TaleWorlds-free deterministic aggregator (`PartyRosterCollector`), V2 factory support, version-aware serializer/payload-limit updates, and deduplicated V2 roster diagnostics in `CampaignSnapshotBehavior`.
- **Built:** All repository projects (including `CalradiaAI.GameBridge` against local Bannerlord `v1.4.8.119303` DLLs) built cleanly in `Release` with **0 warnings, 0 errors**, and zero TaleWorlds DLLs copied to build outputs.
- **Automated tests passed:** **133 / 133** automated tests across all 6 test suites, including **52 / 52** in `CalradiaAI.GameBridge.Tests` (18 preserved GameBridge-4.1 tests + 34 new GameBridge-5 unit, Contracts V2, live Web-3 loopback HTTP, lifecycle, threading-isolation, and performance tests).
- **Live Bannerlord runtime verification:** **Not performed yet.** Per deployment rules, `install-gamebridge.ps1` was not executed and no files in `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord` were modified. In-game verification (including wounded troops in an actual save) awaits manual user installation and launch.

---

## 2. Verified Bannerlord API Findings (`v1.4.8.119303`)

Directly inspected `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll` via .NET reflection, IL disassembly, and isolated `TroopRoster.CreateDummyTroopRoster()` execution:

| Verified Member | Declaring Type | Observed Behavior / IL Evidence |
|---|---|---|
| `MainParty` | `TaleWorlds.CampaignSystem.Campaign` & `MobileParty` | Provides the player's active `MobileParty` (`_campaign.MainParty`). |
| `MemberRoster` | `PartyBase` (`MainParty.Party.MemberRoster`) | Returns `TaleWorlds.CampaignSystem.Roster.TroopRoster` containing main-party members only (prisoners live separately in `PrisonRoster`). |
| `Count` | `TroopRoster` | `Int32` count of populated slots (`_count`) in the internal `data` array. |
| `TotalManCount` | `TroopRoster` | IL returns `_totalRegulars + _totalHeroes` (total members including heroes and wounded). |
| `TotalWounded` | `TroopRoster` | IL returns `_totalWoundedRegulars + _totalWoundedHeroes`. |
| `TotalHealthyCount` | `TroopRoster` | IL returns `(_totalRegulars + _totalHeroes) - (_totalWoundedRegulars + _totalWoundedHeroes)`. |
| `GetElementCopyAtIndex(int)` | `TroopRoster` | 13-byte IL directly indexing `this.data[index]`; avoids allocating or validating a cached `MBList<TroopRosterElement>` on every 4-second tick. |
| `Character` | `TroopRosterElement` | Public field of type `TaleWorlds.CampaignSystem.CharacterObject`. |
| `StringId` | `TaleWorlds.ObjectSystem.MBObjectBase` (inherited by `CharacterObject`) | Canonical ordinal `System.String` troop identifier. |
| `Number` | `TroopRosterElement` | `Int32` total members in that stack, **including wounded**. |
| `WoundedNumber` | `TroopRosterElement` | `Int32` wounded subset of `Number`. IL confirms `get_WoundedNumber()` checks `Character.IsHero`: if hero, inspects `Character.HeroObject.IsWounded` (`1` if wounded, else `0`); otherwise returns `_woundedNumber`. |

---

## 3. Count Semantics Verification

Verified via IL inspection and live `TroopRoster.CreateDummyTroopRoster()` calls (`AddToCounts`):
- `AddToCounts(imperial_legionary, count: 10, woundedCount: 3)` + `AddToCounts(battanian_fian_champion, count: 5, woundedCount: 5)`:
  - `TotalManCount = 15`, `TotalWounded = 8`, `TotalHealthyCount = 7`
  - `imperial_legionary`: `Number = 10`, `WoundedNumber = 3`
  - `battanian_fian_champion`: `Number = 5`, `WoundedNumber = 5`
- Subsequent `AddToCounts(imperial_legionary, count: 0, woundedCount: 2)`:
  - `TotalManCount = 15`, `TotalWounded = 10`, `TotalHealthyCount = 5`
  - `imperial_legionary`: `Number = 10`, `WoundedNumber = 5`

**Exact Contracts V2 Mapping:**
- `PartyRosterEntry.Count = TroopRosterElement.Number` (total members of that troop type, including wounded)
- `PartyRosterEntry.WoundedCount = TroopRosterElement.WoundedNumber` (wounded subset; `0 <= WoundedCount <= Count`)
- `HealthyCount = Count - WoundedCount` (`PartyRosterEntry.GetHealthyCount()`)
- `CampaignSnapshot.TroopCount = MemberRoster.TotalManCount` (preserved verbatim; equals `sum(Number)` in a complete capture)

> **Boundary Note:** Assembly IL inspection and isolated `TroopRoster` API verification confirm the runtime data model in `TaleWorlds.CampaignSystem.dll`, but do **not** replace live in-game verification with an actual Bannerlord campaign save containing wounded troops. That remains a manual post-install check.

---

## 4. Roster Collector Design

Collection is strictly separated into two focused components inside `CalradiaAI.GameBridge`:

1. **`BannerlordPartyRosterAdapter`** (`CalradiaAI.GameBridge/BannerlordPartyRosterAdapter.cs`)
   - Runs **exclusively on Bannerlord's main thread**.
   - Iterates `0 .. memberRoster.Count - 1` via `memberRoster.GetElementCopyAtIndex(i)`.
   - Copies only primitive fields (`string TroopStringId`, `int TotalCount`, `int WoundedCount`, `bool HasCharacter`) into a detached `RawRosterElement[]`.
   - Catches unexpected Bannerlord exceptions and surfaces an error detail string so the caller degrades safely to `Unavailable` without affecting gameplay.

2. **`PartyRosterCollector`** (`CalradiaAI.GameBridge/PartyRosterCollector.cs`)
   - **Zero TaleWorlds references**; directly linked and unit-tested in `CalradiaAI.GameBridge.Tests` without Bannerlord assemblies.
   - Aggregates duplicate stacks by exact ordinal `StringId` (`StringComparer.Ordinal`) using `checked` arithmetic.
   - Ignores zero-count depleted stacks (`TotalCount == 0 && WoundedCount == 0`) without degrading `Complete`.
   - Sorts final `Entries` deterministically by ordinal `TroopStringId`.
   - Enforces the 256-entry cap (`SnapshotConstants.MaxRosterEntries`) by retaining the first 256 ordinal entries, setting `Partial`, and emitting `RosterEntrySkipped` + `RosterCaptureIncomplete`.
   - Produces `PartyRosterCollectionResult` containing the Contracts `PartyRosterSnapshot`, human-readable `DetailLogs` (for the dedicated DEBUG file only), and a deterministic `WarningSignature` (for RGL warning deduplication).

---

## 5. V2 Publication Strategy & Lifecycle Compatibility

- **Active campaign snapshots (`OnCharacterCreationIsOverEvent`, `OnGameLoadFinishedEvent`, and 4-second `OnMainThreadTick`):**
  - Constructed via `CampaignSnapshotFactory.CreateActiveV2Snapshot(...)` with `SchemaVersion = SnapshotConstants.SchemaVersionV2` (`2`) and attached `PartyRosterSnapshot`.
  - Parent `TroopCount` is always populated from `MemberRoster.TotalManCount` and is never overwritten with `Roster.CapturedTotalCount` on `Partial` or `Unavailable` captures.
- **Session-end lifecycle (`OnGameEnd` → `OnSessionEnded`):**
  - Continues publishing a **V1** `mainMenu` clearing snapshot via `CampaignSnapshotFactory.CreateSessionEndedSnapshot(...)` (`SchemaVersion = 1`, `Roster = null` omitted from JSON). Verified end-to-end against live `CalradiaAI.Web` `SnapshotStore`: clears an active V2 campaign snapshot cleanly back to `waiting`.
- **Module unload (`OnSubModuleUnloaded` → `OnModuleUnloading`):**
  - Preserves GameBridge-4.1 hardening: deactivates the behavior without enqueueing a racy `disconnected` HTTP request; the Web backend's 10-second stale monitor handles shutdown.
- **V1 backward compatibility:**
  - `CampaignSnapshotFactory.CreateActiveSnapshot(...)` (V1) remains intact.
  - `SnapshotJsonSerializer.Serialize(...)` delegates to `CalradiaAI.Contracts.CampaignSnapshotSerializer.Serialize(...)`, guaranteeing V1 omits `"roster"` while V2 includes `"roster"`.
- **Version-aware payload limit:**
  - `SnapshotPublisher` now enforces `SnapshotConstants.GetMaxPayloadBytesForVersion(snapshot.SchemaVersion)`: **16 KiB** for V1 and **64 KiB** for V2.

---

## 6. Threading & Performance Analysis

- **Strict threading boundary:** Reflection-verified in `CheckZeroTaleWorldsReferencesInNonAdapterTypes` — `PartyRosterCollector`, `RawRosterElement`, `PartyRosterCollectionResult`, `CampaignSnapshotFactory`, `SnapshotJsonSerializer`, `SnapshotPublisher`, `LoopbackHttpSnapshotTransport`, and `GameBridgeLogger` hold **zero** references to any `TaleWorlds.*` type.
- **Measured aggregation latency (`PartyRosterCollector.BuildRosterSnapshot`, Release build, 1,000 iterations):**
  - **50 distinct troop types:** `20.8 µs` average per call (`0.021 ms`)
  - **256 distinct troop types (maximum contract bound):** `94.4 µs` average per call (`0.094 ms`)
- **Measured UTF-8 V2 JSON payload sizes (`CampaignSnapshotSerializer.Serialize`):**
  - **10 troop types:** `1,118 bytes` (`1.09 KiB`)
  - **50 troop types:** `4,200 bytes` (`4.10 KiB`)
  - **100 troop types:** `8,051 bytes` (`7.86 KiB`)
  - **256 troop types:** `20,065 bytes` (`19.59 KiB` — well within the `65,536 byte` / `64 KiB` V2 limit)
- **Zero-allocation roster read:** `BannerlordPartyRosterAdapter` uses `TroopRoster.GetElementCopyAtIndex(i)` instead of `GetTroopRoster()`, avoiding cached `MBList` validation/copy overhead every 4 seconds.

---

## 7. Failure Handling & Partial / Unavailable Capture Rules

| Condition | `CaptureStatus` | `Entries` / Totals | `DiagnosticCodes` |
|---|---|---|---|
| All valid stacks match `TotalManCount` (including empty party `0/0`) | `Complete` | All entries, `CapturedTotalCount == TroopCount` | `[]` |
| Missing `Character` or empty/whitespace `StringId` | `Partial` | Valid stacks retained | `RosterEntryStringIdMissing` (+ `RosterCaptureIncomplete` if sum < parent) |
| Invalid `StringId` characters or length `> 128` | `Partial` | Valid stacks retained | `RosterEntrySkipped` (+ `RosterCaptureIncomplete` if sum < parent) |
| Negative `Number`, negative `WoundedNumber`, `WoundedNumber > Number`, or `Number > 100,000` | `Partial` | Valid stacks retained | `RosterEntryCountInvalid` (+ `RosterCaptureIncomplete` if sum < parent) |
| Distinct troop types `> 256` | `Partial` | First 256 ordinal entries | `RosterEntrySkipped`, `RosterCaptureIncomplete` |
| `CapturedTotalCount < parent TroopCount` without per-entry errors | `Partial` | Captured entries | `RosterCaptureIncomplete` |
| Duplicate or total aggregation overflow (`> Int32.MaxValue` or `> 100,000`) | `Unavailable` | `[]`, `0 / 0` | `RosterEntryAggregationOverflow`, `RosterCaptureUnavailable` |
| `CapturedTotalCount > parent TroopCount` (contradictory counts) | `Unavailable` | `[]`, `0 / 0` | `RosterCaptureUnavailable` |
| `MemberRoster == null`, read exception, or missing/invalid parent `TroopCount` | `Unavailable` | `[]`, `0 / 0` | `RosterCaptureUnavailable` |

- `SnapshotPublisher` still runs `SnapshotValidator.Validate` before serializing; any malformed V2 snapshot is blocked locally and never sent over HTTP.
- All non-`Complete` roster warnings written to Bannerlord's RGL log are deduplicated by `WarningSignature` in `CampaignSnapshotBehavior` so periodic 4-second ticks never spam RGL; repeated identical warnings and technical detail lines go only to the dedicated DEBUG log file.

---

## 8. File-by-File Change Summary

### Created
- `CalradiaAI.GameBridge/PartyRosterCollector.cs` — Detached `RawRosterElement`, `PartyRosterCollectionResult`, and pure deterministic `PartyRosterCollector`.
- `CalradiaAI.GameBridge/BannerlordPartyRosterAdapter.cs` — Main-thread `TroopRoster` reader extracting detached primitive elements.
- `CalradiaAI.GameBridge.Tests/PartyRosterCollectorTests.cs` — 34 new automated tests covering aggregation, count semantics, Contracts V2, live Web-3 loopback HTTP round-trip, payload size limits, lifecycle regression, reflection threading checks, and performance/size metrics.
- `CalradiaAI.GameBridge/README.en.md` — English technical documentation (preserving original Turkish `CalradiaAI.GameBridge/README.md` untouched).
- `reports/GAMEBRIDGE-5-IMPLEMENTATION-REPORT.md` — This report.

### Modified
- `CalradiaAI.GameBridge/CampaignSnapshotFactory.cs` — Added `CreateActiveV2Snapshot(...)` while preserving V1 `CreateActiveSnapshot(...)` and `CreateSessionEndedSnapshot(...)`.
- `CalradiaAI.GameBridge/SnapshotJsonSerializer.cs` — Delegated serialization directly to `CalradiaAI.Contracts.CampaignSnapshotSerializer.Serialize(...)` to eliminate duplicate serializer code and support V1 + V2.
- `CalradiaAI.GameBridge/SnapshotPublisher.cs` — Switched to `CampaignSnapshotSerializer.Serialize`, enforced version-aware payload limits (`GetMaxPayloadBytesForVersion`: 16 KiB V1 / 64 KiB V2), and added concise schema/roster summary to DEBUG logs.
- `CalradiaAI.GameBridge/CampaignSnapshotBehavior.cs` — Wired main-thread roster extraction into `BuildCurrentSnapshotOnMainThread`, switched active campaign publication to V2, and added deduplicated RGL warnings + DEBUG diagnostics for roster capture.
- `CalradiaAI.GameBridge.Tests/CalradiaAI.GameBridge.Tests.csproj` — Linked `..\CalradiaAI.GameBridge\PartyRosterCollector.cs` (zero TaleWorlds dependencies).
- `CalradiaAI.GameBridge.Tests/Program.cs` — Appended `PartyRosterCollectorTests.GetTests()` while keeping all 18 existing tests unchanged.

### Untouched (Verified)
- `CalradiaAI.Contracts`, `CalradiaAI.Web`, Dashboard `wwwroot/`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI` (WPF), `docs/`, `CalradiaAI.GameBridge/README.md`, `CalradiaAI.GameBridge/SubModule.xml`, `CalradiaAI.GameBridge/install-gamebridge.ps1` (already deploys `CalradiaAI.GameBridge.dll`, `CalradiaAI.Contracts.dll`, and `SubModule.xml`), and all files under `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`.

---

## 9. Build & Release Artifact Verification

All projects restored and compiled in `Release` with **0 warnings, 0 errors**:
- `CalradiaAI.GameBridge` (`netstandard2.0`, built with `-p:BannerlordGameDir=D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`) — **0 warnings, 0 errors**
- `CalradiaAI.GameBridge.Tests` (`net10.0`) — **0 warnings, 0 errors**
- `CalradiaAI.Contracts` / `CalradiaAI.Contracts.Tests` — **0 warnings, 0 errors**
- `CalradiaAI.Web` / `CalradiaAI.Web.Tests` — **0 warnings, 0 errors**
- `CalradiaAI.GameData` / `CalradiaAI.GameData.Tests` — **0 warnings, 0 errors**
- `CalradiaAI.Intelligence` / `CalradiaAI.Intelligence.Tests` — **0 warnings, 0 errors**
- `CalradiaAI` (`net8.0-windows`) / `CalradiaAI.Tests` — **0 warnings, 0 errors**

**Release output verification (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`):**
- `CalradiaAI.GameBridge.dll` — `52,224 bytes`, SHA-256: `F2E413ED4B9328F6C0FEC98B410B982EB95344B0B295F7E4E32242B5F20D27ED`
- `CalradiaAI.Contracts.dll` — `24,576 bytes`, SHA-256: `88E68B1ACEF2EFB2047A55F6681E914A3EB3A3BED486B4469849C30CAA5789F6`
- Zero `TaleWorlds.*.dll` files present in output.

---

## 10. Automated Test Results

| Test Project | Target | Result | Notes |
|---|---|---|---|
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **52 / 52 PASSED** | 18 preserved GameBridge-4.1 tests + 34 new GameBridge-5 tests (aggregation, count semantics, Contracts V2, live Web-3 HTTP E2E, payload limits, lifecycle, reflection threading check, perf metrics) |
| `CalradiaAI.Contracts.Tests` | `net10.0` | **25 / 25 PASSED** | V1/V2 schema & validation regression |
| `CalradiaAI.Web.Tests` | `net10.0` | **9 / 9 PASSED** | V1/V2 API ingestion, SignalR, stale, security guards |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19 / 19 PASSED** | Including live Bannerlord `v1.4.8.119303` XML & repository check |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **23 / 23 PASSED** | Including live dataset integration check |
| `CalradiaAI.Tests` | `net8.0-windows` | **5 / 5 PASSED** | WPF desktop assistant core checks |
| **Total** | — | **133 / 133 PASSED** | **0 failures** |

---

## 11. Real-Game Verification Status & Manual Checklist

**Status:** **Not performed yet** (installer intentionally not executed; awaiting manual user installation).

### Manual Installation & Verification Procedure
1. Close Bannerlord and the TaleWorlds launcher completely.
2. Back up and move any existing `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge` folder out of `Modules\` (for example under `%LOCALAPPDATA%\CalradiaAI\Backups\Bannerlord\`).
3. Preview and run the installer from `D:\repo\CalradiaAI-Starter`:
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
4. Verify installed DLL hashes match Section 9 (`F2E413ED...` for `CalradiaAI.GameBridge.dll`, `88E68B1A...` for `CalradiaAI.Contracts.dll`).
5. Start `CalradiaAI.Web` (`http://127.0.0.1:5187`).
6. Launch Bannerlord with **CalradiaAI GameBridge v0.2.0** enabled and load a campaign save (ideally one with multiple troop types and at least one wounded troop or wounded hero).
7. Inspect `GET http://127.0.0.1:5187/api/snapshot/latest` and confirm:
   - `snapshot.schemaVersion` is `2`
   - `snapshot.source` is `"gameBridge"`
   - `snapshot.troopCount` equals the in-game party member count (healthy + wounded + heroes, excluding prisoners)
   - `snapshot.roster.captureStatus` is `"Complete"`
   - `snapshot.roster.capturedTotalCount == snapshot.troopCount`
   - `snapshot.roster.capturedWoundedCount` matches the in-game wounded total
   - Individual `snapshot.roster.entries` match the in-game party screen stacks (`count` = total including wounded, `woundedCount` = wounded subset)
8. Return to the main menu and verify `GET /api/snapshot/latest` clears back to `waiting` (`hasSnapshot: false`).
9. Inspect `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_*.log` and the latest `rgl_log_*.txt` to confirm no RGL spam or unexpected warnings.

---

## 12. Known Risks & Limitations

- **Unverified in live game process:** Although IL inspection, `TroopRoster` dummy tests, and live Web-3 HTTP E2E tests all passed, real Bannerlord campaign gameplay (including wounded companions/heroes after combat, party size changes, and campaign-to-menu transitions) has not yet been executed with the new DLL.
- **256-troop-type truncation:** Vanilla singleplayer rosters typically stay well below 60 distinct troop types, so 256 is ample; heavily modded parties exceeding 256 distinct `StringId`s will deterministically truncate trailing ordinal entries and report `Partial` (`RosterEntrySkipped`, `RosterCaptureIncomplete`).
- **Modded troop IDs with unsupported characters:** If a community mod defines a `CharacterObject.StringId` containing characters outside `[A-Za-z0-9_.-]` or length `> 128`, `PartyRosterCollector` skips that entry safely and reports `Partial` (`RosterEntrySkipped`) rather than failing the whole snapshot.
- **Prisoners excluded by design:** `PartyRosterSnapshot` captures `MainParty.Party.MemberRoster` only; prisoners (`PrisonRoster`) are intentionally out of scope for V2.

---

## 13. Deferred / Next-Phase Work

- **Live Bannerlord runtime verification** of GameBridge-5 (manual install + savegame check with wounded troops).
- **Web-4 / Intelligence Integration:** Connecting `CalradiaAI.Web` live V2 `PartyRosterSnapshot` payloads to `CalradiaAI.GameData` (`TroopRepository`) and `CalradiaAI.Intelligence` (`ArmyCompositionAnalyzer`) to display live army composition, role/tier/culture breakdowns, and upgrade readiness on the browser dashboard.
- **AI Advisor Integration:** Feeding validated live campaign + army composition context into the local Ollama (`qwen3.5:9b`) advisor.

---

## 14. Documentation Consistency Check

- Preserved `CalradiaAI.GameBridge/README.md` (original Turkish document) untouched.
- Added `CalradiaAI.GameBridge/README.en.md` documenting V2 snapshot schema, verified Bannerlord `v1.4.8.119303` APIs, count semantics, capture statuses, threading boundary, and manual installation commands.
- Did not alter root `README.md` or `docs/` (outside GameBridge-5 scope).

---

## 15. Readiness Assessment for Next Milestone

The full local transport pipeline from Bannerlord main-thread extraction through Contracts V2 to live `CalradiaAI.Web` ingestion (`BannerlordPartyRosterAdapter` → `PartyRosterCollector` → `CampaignSnapshotFactory (V2)` → `CampaignSnapshotSerializer` → `SnapshotPublisher` → `POST /api/snapshots` → `SnapshotStore`) is implemented, compiled cleanly against `v1.4.8.119303`, and verified with 133 passing automated tests. Once the user completes the manual in-game verification checklist in Section 11, the project is ready for **Web-4 / Intelligence-1 (Live Army Composition & Dashboard Integration)**.
