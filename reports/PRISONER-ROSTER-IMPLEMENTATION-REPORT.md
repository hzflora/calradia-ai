# CalradiaAI — Separate Prisoner Roster Implementation Report (Contracts-3, Web-3.1 & GameBridge-6)

**Milestones Covered:** Contracts-3, Web-3.1, GameBridge-6  
**Date:** 2026-12-16  
**Target Bannerlord Version:** `v1.4.8.119303` (`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`)  
**Repository:** `D:\repo\CalradiaAI-Starter`

---

## 1. Executive Summary & Verification Boundary

CalradiaAI's live campaign telemetry pipeline now supports **schema version 3 (`schemaVersion: 3`)**, carrying two strictly independent rosters on active campaign snapshots:

1. **`Roster`** (`PartyRosterSnapshot`): Regular party members from `MainParty.Party.MemberRoster`, including wounded counts and heroes, excluding prisoners.
2. **`PrisonerRoster`** (`PrisonerRosterSnapshot`): Prisoners held by the player's main party from `MainParty.Party.PrisonRoster`.

`CampaignSnapshot.TroopCount` retains its exact V1/V2 meaning (`MainParty.Party.MemberRoster.TotalManCount`) and never includes prisoners. V1 and V2 contracts, wire JSON shapes, payload limits, and Web ingestion remain fully backward compatible.

| Verification Layer | Status | Scope |
|---|---|---|
| **Implementation** | **Completed** | Contracts V3 DTOs/validator/serializer, Web V3 parser/converter/store/SignalR/limits/health, GameBridge prisoner adapter/collector/V3 publisher. |
| **Release Builds** | **Passed (0 warnings, 0 errors)** | All repository projects built in `Release` against local Bannerlord `v1.4.8.119303` DLLs; zero TaleWorlds DLLs copied to build output. |
| **Automated Verification** | **165 / 165 Passed** | All 6 test suites (`Contracts.Tests` 40/40, `GameBridge.Tests` 68/68, `Web.Tests` 10/10, `GameData.Tests` 19/19, `Intelligence.Tests` 23/23, `CalradiaAI.Tests` 5/5). |
| **Real Bannerlord Runtime Verification** | **Not performed yet** | Per deployment policy, `install-gamebridge.ps1` was not executed and Bannerlord files were not modified. Manual installation and live-save verification (both empty and non-empty prisoner cases) await user execution. |

---

## 2. Verified Bannerlord Prisoner Roster API (`v1.4.8.119303`)

Directly inspected `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll` via .NET reflection and IL disassembly:

| Member | Declaring Type | Verified IL / Runtime Behavior |
|---|---|---|
| `PrisonRoster` | `TaleWorlds.CampaignSystem.Party.MobileParty` | 12-byte IL: calls `get_Party()` → `PartyBase.get_PrisonRoster()`. Returns `TaleWorlds.CampaignSystem.Roster.TroopRoster`. |
| `PrisonRoster` | `TaleWorlds.CampaignSystem.Party.PartyBase` | 7-byte IL: returns `<PrisonRoster>k__BackingField` (`TroopRoster`), completely separate from `MemberRoster`. |
| `NumberOfPrisoners` | `TaleWorlds.CampaignSystem.Party.PartyBase` | 12-byte IL: calls `get_PrisonRoster()` → `TroopRoster.get_TotalManCount()` (`_totalRegulars + _totalHeroes`). |
| `NumberOfAllMembers` | `TaleWorlds.CampaignSystem.Party.PartyBase` | 12-byte IL: calls `get_MemberRoster()` → `TroopRoster.get_TotalManCount()`. Independent from `PrisonRoster`. |
| `AddPrisoner(CharacterObject, int)` | `MobileParty` → `PartyBase` | 14-byte / 19-byte IL forwarding to `PrisonRoster.AddToCounts(element, numberToAdd, ...)` with **no** prisoner-specific wounded count parameter. |
| `Count` & `GetElementCopyAtIndex(int)` | `TaleWorlds.CampaignSystem.Roster.TroopRoster` | Direct array access (`data[index]`, 13-byte IL) returning `TroopRosterElement` (`Character`, `Number`) without allocating a cached `MBList`. |

### Exact Count Semantics

- **`PrisonerRosterEntry.TroopStringId`** ← `TroopRosterElement.Character.StringId` (ordinal, case-sensitive canonical identifier).
- **`PrisonerRosterEntry.Count`** ← `TroopRosterElement.Number` (total prisoners of that troop type in that stack).
- **`PrisonerRosterSnapshot.CapturedTotalCount`** ← checked sum of included `PrisonerRosterEntry.Count`, reconciled against `PrisonRoster.TotalManCount` (proven identical to `PartyBase.NumberOfPrisoners`).
- **Prisoner wounded count intentionally omitted:** Assembly IL proved `MobileParty.AddPrisoner` / `PartyBase.AddPrisoner` has no wounded-count parameter; regular prisoners have no separate prisoner-wounded gameplay mechanic, while the shared `TroopRosterElement.WoundedNumber` getter delegates to `HeroObject.IsWounded` for heroes. Therefore `PrisonerRosterEntry` deliberately includes only `TroopStringId` and `Count`.
- **Total independence:** `CampaignSnapshot.TroopCount` remains `MemberRoster.TotalManCount`. Regular members and prisoners can share the same `TroopStringId` (e.g., holding `imperial_legionary` prisoners while also fielding `imperial_legionary` regular troops) without merging or colliding.

---

## 3. V3 Contract Design (`CalradiaAI.Contracts`)

- **New file [`CalradiaAI.Contracts/PrisonerRosterSnapshot.cs`](../CalradiaAI.Contracts/PrisonerRosterSnapshot.cs):**
  - `PrisonerRosterCaptureStatus` enum: `Complete`, `Partial`, `Unavailable`.
  - `PrisonerRosterCaptureStatuses`: exact ordinal wire string parser/formatter (`"Complete"`, `"Partial"`, `"Unavailable"`).
  - `PrisonerRosterDiagnosticCodes`:
    - `PrisonerEntryStringIdMissing`
    - `PrisonerEntryCountInvalid`
    - `PrisonerEntryAggregationOverflow`
    - `PrisonerEntrySkipped`
    - `PrisonerCaptureIncomplete`
    - `PrisonerCaptureUnavailable`
  - `PrisonerRosterEntry`: `TroopStringId` (`string`), `Count` (`int`).
  - `PrisonerRosterSnapshot`: `CaptureStatus`, `Entries`, `CapturedTotalCount`, `DiagnosticCodes`.
- **Updated [`CalradiaAI.Contracts/CampaignSnapshot.cs`](../CalradiaAI.Contracts/CampaignSnapshot.cs):**
  - Added `PrisonerRosterSnapshot? PrisonerRoster` (present for `schemaVersion: 3`, must be `null` and omitted from JSON for V1 and V2).
- **Updated [`CalradiaAI.Contracts/SnapshotValidation.cs`](../CalradiaAI.Contracts/SnapshotValidation.cs):**
  - Added `SchemaVersionV3 = 3`, updated `LatestSchemaVersion = 3`, `SupportedSchemaVersions = [1, 2, 3]` while preserving `SupportedSchemaVersion = 1`.
  - Added `MaxPrisonerCount = 100_000`, `MaxPrisonerRosterEntries = 256`, `MaxPrisonerDiagnosticCodes = 16`, and `MaxV3PayloadBytes = 128 * 1024`.
  - Enforced strict schema rules:
    - V1 rejects non-null `Roster` and non-null `PrisonerRoster`.
    - V2 validates `Roster` and rejects non-null `PrisonerRoster`.
    - V3 independently validates both `Roster` (reconciled against parent `TroopCount`) and `PrisonerRoster` (reconciled against its own `Entries`, independent from parent `TroopCount`).
    - Empty `Complete` `PrisonerRoster` (`Entries = []`, `CapturedTotalCount = 0`, `DiagnosticCodes = []`) is valid regardless of parent `TroopCount`.
    - Unknown but well-formed modded `TroopStringId`s remain valid; no `GameData` dependency introduced.
- **Updated [`CalradiaAI.Contracts/CampaignSnapshotSerializer.cs`](../CalradiaAI.Contracts/CampaignSnapshotSerializer.cs):**
  - V1 emits 10 fields (omits `roster` and `prisonerRoster`).
  - V2 emits 11 fields (includes `roster`, omits `prisonerRoster`).
  - V3 emits 12 fields (includes both `roster` and `prisonerRoster`).

---

## 4. V1 & V2 Backward Compatibility Evidence

Verified across `CalradiaAI.Contracts.Tests`, `CalradiaAI.GameBridge.Tests`, and `CalradiaAI.Web.Tests`:
- V1 JSON payloads remain accepted without modification; serialized V1 outputs emit exactly 10 properties (neither `roster` nor `prisonerRoster` emitted).
- V2 JSON payloads remain accepted without modification; serialized V2 outputs emit exactly 11 properties (`roster` included, `prisonerRoster` omitted).
- V1 and V2 payloads containing `"prisonerRoster"` are rejected with HTTP `400 Bad Request` (no silent reinterpretation as V3).
- V1 payloads `> 16 KiB` and V2 payloads `> 64 KiB` are still rejected with HTTP `413 Payload Too Large` even though the V3 ceiling is `128 KiB`.
- V3 → V2 replacement in `SnapshotStore` clears the previous V3 `PrisonerRoster` and omits `"prisonerRoster"` from subsequent `/api/snapshot/latest` and SignalR responses.
- V1 `mainMenu` clearing snapshots continue clearing active V2 and V3 campaign snapshots (including `PrisonerRoster`) back to `waiting`.

---

## 5. Prisoner Collector Architecture (`CalradiaAI.GameBridge`)

Follows the exact two-layer main-thread separation established in GameBridge-5:

1. **[`CalradiaAI.GameBridge/BannerlordPrisonerRosterAdapter.cs`](../CalradiaAI.GameBridge/BannerlordPrisonerRosterAdapter.cs)** (Main thread only):
   - Reads `mainParty?.Party?.PrisonRoster` strictly on Bannerlord's main thread using `prisonRoster.Count` and `prisonRoster.GetElementCopyAtIndex(i)`.
   - Copies only primitive values (`TroopStringId`, `Count`, `HasCharacter`) into a detached `RawPrisonerElement[]`.
   - Never leaks any `TaleWorlds.*` object reference to aggregation or background threads.
2. **[`CalradiaAI.GameBridge/PrisonerRosterCollector.cs`](../CalradiaAI.GameBridge/PrisonerRosterCollector.cs)** (Pure, zero TaleWorlds dependencies):
   - Aggregates duplicate `StringId`s with `StringComparer.Ordinal` and `checked` arithmetic.
   - Ignores zero-count slots (`Count == 0`) without degrading `Complete`.
   - Sorts entries deterministically by ordinal `TroopStringId`.
   - Caps at `256` unique prisoner troop types with deterministic ordinal truncation (`Partial` + `PrisonerEntrySkipped` + `PrisonerCaptureIncomplete`).
   - Reconciles `CapturedTotalCount` against `PrisonRoster.TotalManCount` (`Complete` when equal with no invalid entries; `Partial` when `< expected` or invalid entries skipped; `Unavailable` when `> expected`, source unavailable, missing expected total, or overflow).
   - Explicitly treats an empty read with `expectedTotalPrisoners == 0` as `Complete` (never `Unavailable`).
3. **V3 Active Publication ([`CampaignSnapshotFactory.cs`](../CalradiaAI.GameBridge/CampaignSnapshotFactory.cs), [`CampaignSnapshotBehavior.cs`](../CalradiaAI.GameBridge/CampaignSnapshotBehavior.cs), [`SnapshotPublisher.cs`](../CalradiaAI.GameBridge/SnapshotPublisher.cs)):**
   - Added `CampaignSnapshotFactory.CreateActiveV3Snapshot(...)` while retaining V1 and V2 factory methods.
   - `CampaignSnapshotBehavior.BuildCurrentSnapshotOnMainThread` reads both `MemberRoster` and `PrisonRoster` on the main thread every 4 seconds (and on initial character-creation/save-load events) and publishes V3 snapshots.
   - `OnSessionEnded` continues sending a V1 `mainMenu` clearing snapshot; `OnModuleUnloading` retains GameBridge-4.1 non-racy deactivation.
   - Deduplicated RGL warnings via `_lastPrisonerWarningSignature`; detailed diagnostics go strictly to DEBUG file logs in English.
   - `SnapshotPublisher` automatically applies `SnapshotConstants.GetMaxPayloadBytesForVersion(snapshot.SchemaVersion)` (128 KiB for V3) and logs concise `prisoners={status}:{types}/{total}` summaries to DEBUG only.

---

## 6. Capture Statuses & Diagnostic Codes

| Condition | `PrisonerRoster.CaptureStatus` | `Entries` / `CapturedTotalCount` | `DiagnosticCodes` |
|---|---|---|---|
| `PrisonRoster` read cleanly with 0 prisoners | `Complete` | `[]` / `0` | `[]` |
| All valid prisoner stacks match `PrisonRoster.TotalManCount` | `Complete` | All entries / `== expected` | `[]` |
| Missing character or empty/whitespace `StringId` | `Partial` | Valid entries retained | `PrisonerEntryStringIdMissing` (+ `PrisonerCaptureIncomplete` if sum < expected) |
| Invalid `StringId` format or length `> 128` | `Partial` | Valid entries retained | `PrisonerEntrySkipped` (+ `PrisonerCaptureIncomplete` if sum < expected) |
| Negative count or count `> 100,000` | `Partial` | Valid entries retained | `PrisonerEntryCountInvalid` (+ `PrisonerCaptureIncomplete` if sum < expected) |
| Distinct prisoner types `> 256` | `Partial` | First 256 ordinal entries | `PrisonerEntrySkipped`, `PrisonerCaptureIncomplete` |
| `CapturedTotalCount < PrisonRoster.TotalManCount` | `Partial` | Captured entries | `PrisonerCaptureIncomplete` |
| Duplicate or total aggregation overflow (`> Int32.MaxValue` or `> 100,000`) | `Unavailable` | `[]` / `0` | `PrisonerEntryAggregationOverflow`, `PrisonerCaptureUnavailable` |
| `CapturedTotalCount > PrisonRoster.TotalManCount` | `Unavailable` | `[]` / `0` | `PrisonerCaptureUnavailable` |
| `PrisonRoster == null`, exception during read, or missing/negative expected total | `Unavailable` | `[]` / `0` | `PrisonerCaptureUnavailable` |

---

## 7. Payload Size Measurements & Bounded Request Limits

Measured in `CalradiaAI.Contracts.Tests` (`TestV3UnknownPropertiesAndPayloadSizes`) using `CampaignSnapshotSerializer.Serialize` (UTF-8 byte length):

| Scenario | Measured UTF-8 Size | Applicable Limit | Headroom |
|---|---:|---:|---:|
| V2 Typical 10 regular entries | `1,359 B` (`1.33 KiB`) | `65,536 B` (`64 KiB`) | `64,177 B` |
| V2 Worst-case (256 × 128-char IDs + 16 × 64-char diagnostics) | `47,005 B` (`45.90 KiB`) | `65,536 B` (`64 KiB`) | `18,531 B` |
| **V3 Typical 10 regular + 10 prisoner entries** | **`2,022 B`** (`1.97 KiB`) | `131,072 B` (`128 KiB`) | `129,050 B` |
| **V3 Mid-game 50 regular + 25 prisoner entries** | **`6,155 B`** (`6.01 KiB`) | `131,072 B` (`128 KiB`) | `124,917 B` |
| **V3 Heavy 100 regular + 100 prisoner entries** | **`14,832 B`** (`14.48 KiB`) | `131,072 B` (`128 KiB`) | `116,240 B` |
| **V3 Worst-case bound (256+256 × 128-char IDs + 16+16 × 64-char diagnostics + max envelope)** | **`88,885 B`** (`86.80 KiB`) | **`131,072 B` (`128 KiB`)** | **`42,187 B` (`41.20 KiB`)** |

**Per-version limits enforced across Kestrel, Content-Length check, `ReadBoundedBodyAsync`, `SnapshotJsonParser`, and `SnapshotPublisher`:**
- **V1:** `16 KiB` (`16,384 B`) — unchanged.
- **V2:** `64 KiB` (`65,536 B`) — unchanged.
- **V3:** `128 KiB` (`131,072 B`) — bounded with >41 KiB safety margin above theoretical maximum.

---

## 8. Web V3 Ingestion Behavior (`CalradiaAI.Web`)

- **[`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs):**
  - Updated Kestrel `MaxRequestBodySize`, `IHttpMaxRequestBodySizeFeature`, `ContentLength`, and `ReadBoundedBodyAsync` ceiling to `SnapshotConstants.MaxV3PayloadBytes` (`128 KiB`).
  - Extended `GET /api/health` with `maxV3PayloadBytes: 131072`, `latestSchemaVersion: 3`, and `supportedSchemaVersions: [1, 2, 3]`.
- **[`CalradiaAI.Web/Services/SnapshotJsonParser.cs`](../CalradiaAI.Web/Services/SnapshotJsonParser.cs):**
  - Enforces strict property allowlists per version (`AllowedV1Properties`, `AllowedV2Properties`, `AllowedV3Properties`, `AllowedPrisonerRosterProperties`, `AllowedPrisonerRosterEntryProperties`), rejecting duplicate or unknown fields (such as `"woundedCount"` inside `prisonerRoster.entries`) and enforcing per-version byte ceilings (`16 KiB` / `64 KiB` / `128 KiB`).
- **[`CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs`](../CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs):**
  - Version-aware serialization for HTTP responses and SignalR hub payloads (`V1` omits both rosters, `V2` emits `roster` only, `V3` emits `roster` and `prisonerRoster`).
- **[`CalradiaAI.Web/Services/SnapshotStore.cs`](../CalradiaAI.Web/Services/SnapshotStore.cs):**
  - Deep-clones `PrisonerRoster` (`Entries` and `DiagnosticCodes`) on ingestion and retrieval so stored state is immutable and survives `/api/snapshot/latest`, SignalR `SnapshotUpdated` / `StateSynced`, and stale transitions intact.
- **Dashboard UI untouched:** Existing `CalradiaAI.Web/wwwroot/` continues rendering regular campaign fields cleanly without errors; prisoner UI is deferred to Web-4.

---

## 9. Release Build Results & Artifact Verification

### Build Commands Executed

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'

dotnet restore .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj "-p:BannerlordGameDir=$game"
dotnet build .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release --no-restore "-p:BannerlordGameDir=$game"

dotnet restore .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-restore

dotnet restore .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-restore

dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore

dotnet build .\CalradiaAI.GameData.Tests\CalradiaAI.GameData.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore
```

All projects compiled cleanly with **0 warnings and 0 errors**.

### Release Deployment Artifacts (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`)

- `CalradiaAI.GameBridge.dll` — `61,952 bytes`  
  SHA-256: `4F3B805BA57B82798BE84C51E9141C999A57F554F524C3DEA707CCA24D04FF6B`
- `CalradiaAI.Contracts.dll` — `30,720 bytes`  
  SHA-256: `5C7EA710A37A55204DD7CA074A258C02237674BAD52538F38CF3BC385787EDEE`
- Zero `TaleWorlds.*.dll` files copied into build output.
- `CalradiaAI.GameBridge/install-gamebridge.ps1` already copies `CalradiaAI.GameBridge.dll`, `CalradiaAI.Contracts.dll`, and `SubModule.xml` without modification.

---

## 10. Automated Test Commands & Results

```powershell
dotnet .\CalradiaAI.Contracts.Tests\bin\Release\net10.0\CalradiaAI.Contracts.Tests.dll
dotnet .\CalradiaAI.GameBridge.Tests\bin\Release\net10.0\CalradiaAI.GameBridge.Tests.dll
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll
```

| Test Suite | Target | Passed / Total | Coverage Summary |
|---|---|---:|---|
| `CalradiaAI.Contracts.Tests` | `net10.0` | **40 / 40** | 25 preserved V1/V2 tests + 15 new V3 prisoner validation, round-trip, compatibility, and payload size tests. |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **68 / 68** | 18 GameBridge-4.1 + 34 GameBridge-5 + 16 new GameBridge-6 prisoner aggregation, overflow, 256-limit, V3 factory, threading-isolation, and live Web-3.1 E2E tests. |
| `CalradiaAI.Web.Tests` | `net10.0` | **10 / 10** | All 9 existing Web/SignalR/security/V1/V2 tests + new V3 prisoner ingestion, Store, SignalR, V2↔V3 replacement, stale, mainMenu, and 128 KiB limit tests. |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19 / 19** | Including read-only live Bannerlord `v1.4.8.119303` extraction and repository check. |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **23 / 23** | Including live dataset integration check. |
| `CalradiaAI.Tests` | `net8.0-windows` | **5 / 5** | WPF assistant core checks. |
| **Total** | — | **165 / 165** | **0 failures** |

---

## 11. Real Bannerlord Runtime Verification Status & Manual Instructions

**Status:** **Not performed yet.** No files under `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord` were modified and `install-gamebridge.ps1` was not executed.

### Manual Installation Steps

1. Close Bannerlord and the TaleWorlds launcher completely.
2. Back up/move any existing `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge` folder out of `Modules\`.
3. Preview and install from `D:\repo\CalradiaAI-Starter`:
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
4. Confirm installed DLL SHA-256 hashes match Section 9 (`4F3B805B...` and `5C7EA710...`).
5. Run `CalradiaAI.Web` (`http://127.0.0.1:5187`), launch Bannerlord with **CalradiaAI GameBridge v0.2.0** enabled, load a campaign save, and inspect `GET http://127.0.0.1:5187/api/snapshot/latest`:
   - `snapshot.schemaVersion == 3`
   - `snapshot.troopCount` equals regular main-party member total (excluding prisoners)
   - `snapshot.roster` accurately reflects regular members and wounded counts
   - `snapshot.prisonerRoster.captureStatus == "Complete"` (with empty `entries: []` and `capturedTotalCount: 0` when holding no prisoners, or exact prisoner stacks when holding prisoners)
   - If the tested save has no prisoners, explicitly note that the non-empty prisoner case remains pending live verification until a save with prisoners is tested.
   - Return to the main menu and verify `/api/snapshot/latest` clears back to `waiting` (`hasSnapshot: false`, `snapshot: null`).

---

## 12. All Changed Files

### Created
- `CalradiaAI.Contracts/PrisonerRosterSnapshot.cs`
- `CalradiaAI.Contracts.Tests/PrisonerRosterContractTests.cs`
- `CalradiaAI.GameBridge/BannerlordPrisonerRosterAdapter.cs`
- `CalradiaAI.GameBridge/PrisonerRosterCollector.cs`
- `CalradiaAI.GameBridge.Tests/PrisonerRosterCollectorTests.cs`
- `reports/PRISONER-ROSTER-IMPLEMENTATION-REPORT.md`

### Modified
- `CalradiaAI.Contracts/CampaignSnapshot.cs`
- `CalradiaAI.Contracts/SnapshotValidation.cs`
- `CalradiaAI.Contracts/CampaignSnapshotSerializer.cs`
- `CalradiaAI.Contracts.Tests/Program.cs`
- `CalradiaAI.Web/Program.cs`
- `CalradiaAI.Web/Services/SnapshotJsonParser.cs`
- `CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs`
- `CalradiaAI.Web/Services/SnapshotStore.cs`
- `CalradiaAI.Web.Tests/Program.cs`
- `CalradiaAI.GameBridge/CampaignSnapshotFactory.cs`
- `CalradiaAI.GameBridge/CampaignSnapshotBehavior.cs`
- `CalradiaAI.GameBridge/SnapshotPublisher.cs`
- `CalradiaAI.GameBridge/README.en.md`
- `CalradiaAI.GameBridge.Tests/CalradiaAI.GameBridge.Tests.csproj`
- `CalradiaAI.GameBridge.Tests/Program.cs`

---

## 13. Known Limitations & Next Milestone

- **Live in-game verification pending:** Neither empty nor non-empty prisoner saves have been runtime-verified inside a live Bannerlord process yet.
- **No prisoner wounded count:** Intentionally omitted because Bannerlord's `AddPrisoner` API does not expose prisoner-specific wounded counts.
- **256-type per-roster cap:** Heavily modded parties with >256 distinct prisoner `StringId`s truncate deterministically by ordinal sort and report `Partial` (`PrisonerEntrySkipped`, `PrisonerCaptureIncomplete`).
- **No Dashboard prisoner UI yet:** Intentionally out of scope for this milestone. Next milestone is **Web-4: Interactive Party Roster Viewer** with separate Army, Wounded, and Prisoner views.
