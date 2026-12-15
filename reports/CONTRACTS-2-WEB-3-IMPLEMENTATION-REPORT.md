# CalradiaAI — Contracts-2 & Web-3 Implementation Report

**Milestone:** Contracts-2 & Web-3 — Versioned Detailed Roster Snapshot Contract  
**Repository:** `D:\repo\CalradiaAI-Starter`  
**Status:** Implemented, Built (Release, 0 Warnings, 0 Errors), and Verified Across All 6 Test Suites

---

## 1. DTO Architecture & Schema Versioning Decision

### Shared Versioned DTO + Conditional Wire Serialization
Rather than introducing an inheritance hierarchy across `CalradiaAI.Contracts` (`netstandard2.0`), `CampaignSnapshot` remains a single flat DTO carrying an optional `PartyRosterSnapshot? Roster` property, paired with strict version-specific serialization and validation:

- **`SnapshotConstants.SupportedSchemaVersion` remains `1`** (`SchemaVersionV1 = 1`) so unmodified `CalradiaAI.GameBridge` (`GameBridge-4.1`) continues compiling and stamping `schemaVersion: 1` without touching a single line of GameBridge code.
- **`SnapshotConstants.SchemaVersionV2 = 2`** (`LatestSchemaVersion = 2`) and `SupportedSchemaVersions = [1, 2]` enable dual V1/V2 ingestion in `CalradiaAI.Web`.
- **Zero-Dependency Contracts Serializer:** [CalradiaAI.Contracts/CampaignSnapshotSerializer.cs](file:///d:/repo/CalradiaAI-Starter/CalradiaAI.Contracts/CampaignSnapshotSerializer.cs) writes exact RFC 8259 JSON for both V1 (10 properties, omitting `roster`) and V2 (10 properties + `roster`), usable directly by future `netstandard2.0` publishers (`GameBridge-5`).
- **Web Conditional JSON Converter:** [CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs](file:///d:/repo/CalradiaAI-Starter/CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs) is registered on both ASP.NET Core HTTP JSON and SignalR JSON protocols (`DefaultIgnoreCondition = Never` remains active for explicit nullable V1 fields, while `roster` is emitted **only** when `SchemaVersion >= 2`).

---

## 2. V1 Backward-Compatibility Evidence

1. **Unmodified `CalradiaAI.GameBridge` compiles cleanly (`0 warnings, 0 errors`)** against updated `CalradiaAI.Contracts` and Bannerlord `v1.4.8.119303` DLLs.
2. **All 18 existing `CalradiaAI.GameBridge.Tests` pass**, including end-to-end `LoopbackHttpSnapshotTransport` tests publishing V1 snapshots from `CampaignSnapshotFactory` + `GameBridge/SnapshotJsonSerializer` into live `CalradiaAI.Web` `/api/snapshots`.
3. **V1 Wire Output Verified Byte-Clean:** Verified in `CalradiaAI.Contracts.Tests` (Tests 1–3) and `CalradiaAI.Web.Tests` (Test 7) that neither `CampaignSnapshotSerializer`, `/api/snapshot/latest`, nor SignalR `SnapshotUpdated`/`StateSynced` emits `"roster": null` on V1 snapshots, while nullable V1 properties (`playerName`, `clanName`, `culture`, `gold`, `troopCount`) continue emitting explicit JSON `null`.
4. **Strict Non-Coercion:** Sending `"roster": null` on a `schemaVersion: 1` JSON payload is strictly rejected (`400 Bad Request`).

---

## 3. V2 Roster Field & Capture-Status Semantics

Defined in [CalradiaAI.Contracts/PartyRosterSnapshot.cs](file:///d:/repo/CalradiaAI-Starter/CalradiaAI.Contracts/PartyRosterSnapshot.cs):

- **`PartyRosterEntry`:**
  - `TroopStringId`: canonical Bannerlord `CharacterObject.StringId` (ordinal case-sensitive, `1..128` chars, `[A-Za-z0-9_.-]`). No display names are stored in Contracts.
  - `Count`: total members of that troop type including wounded (`1..100,000`); prisoners excluded.
  - `WoundedCount`: wounded subset (`0 <= WoundedCount <= Count`); healthy count derived via `GetHealthyCount()`.
- **`PartyRosterSnapshot`:**
  - `CaptureStatus` (`PartyRosterCaptureStatus`): `"Complete"`, `"Partial"`, or `"Unavailable"` (exact ordinal wire string).
  - `Entries`: `0..256` unique troop stacks (`MaxRosterEntries = 256`).
  - `CapturedTotalCount` / `CapturedWoundedCount`: exact `checked` sums of `Entries`.
  - `DiagnosticCodes`: `0..16` unique machine-readable ASCII identifiers (`1..64` chars, `[A-Za-z0-9_-]`), e.g., `RosterEntryStringIdMissing`, `RosterEntryCountInvalid`, `RosterEntryAggregationOverflow`, `RosterEntrySkipped`, `RosterCaptureIncomplete`, `RosterCaptureUnavailable`.
- **Parent `CampaignSnapshot.TroopCount` Preserved:** Continues representing `MainParty.MemberRoster.TotalManCount` (including heroes and wounded, excluding prisoners).
  - **`Complete`:** requires non-null parent `TroopCount` and `CapturedTotalCount == TroopCount` (empty roster allowed when `TroopCount == 0`).
  - **`Partial`:** requires non-null parent `TroopCount`, `CapturedTotalCount <= TroopCount`, and at least 1 diagnostic code.
  - **`Unavailable`:** requires empty `Entries`, `CapturedTotalCount == 0`, `CapturedWoundedCount == 0`, and at least 1 diagnostic code; parent `TroopCount` may be `null` or any valid non-negative value.

---

## 4. Validation Rules Summary

Enforced across [CalradiaAI.Contracts/SnapshotValidation.cs](file:///d:/repo/CalradiaAI-Starter/CalradiaAI.Contracts/SnapshotValidation.cs) and [CalradiaAI.Web/Services/SnapshotJsonParser.cs](file:///d:/repo/CalradiaAI-Starter/CalradiaAI.Web/Services/SnapshotJsonParser.cs):

- V1 retains every existing rule (10 allowed root fields, `16 KiB` cap, `roster` forbidden).
- V2 enforces strict property whitelists and duplicate-key rejection at root, `roster`, and `roster.entries[]` levels.
- Rejects invalid enum casts and invalid/lowercase/numeric JSON `captureStatus` values.
- Rejects missing/whitespace/invalid-char `troopStringId`, duplicate `troopStringId` (ordinal), non-positive `count`, negative `woundedCount`, `woundedCount > count`, `Int32` sum overflow (`checked`), captured-total/wounded-sum mismatches, parent-total mismatches, missing diagnostics for `Partial`/`Unavailable`, excessive entries (`> 256`), and excessive/malformed/duplicate diagnostic codes (`> 16` or `> 64` chars or containing spaces/control chars).
- Accepts well-formed unknown/modded `StringId`s without depending on `CalradiaAI.GameData`.

---

## 5. Request-Size Limit & Measured V2 Payload Sizes

Measured directly with `CampaignSnapshotSerializer` in `CalradiaAI.Contracts.Tests`:

| Synthetic V2 Fixture | Measured UTF-8 Size |
|---|---:|
| 10 distinct troop types (`25`-char IDs, `0` diagnostics) | `1,359 B` (`1.33 KiB`) |
| 50 distinct troop types (`28`-char IDs, `2` diagnostics) | `4,523 B` (`4.42 KiB`) |
| 100 distinct troop types (`30`-char IDs, `2` diagnostics) | `8,575 B` (`8.37 KiB`) |
| Worst-case max-bound V2 (`256` entries × `128`-char IDs + `16` diagnostics × `64`-char codes + max summary fields) | `47,005 B` (`45.90 KiB`) |

**Selected Bounded Limits:**
- **V1 limit (`SnapshotConstants.MaxPayloadBytes`):** preserved at **`16 KiB` (`16,384 B`)** — enforced in `SnapshotJsonParser` returning HTTP `413 Payload Too Large`.
- **V2 & HTTP transport ceiling (`SnapshotConstants.MaxV2PayloadBytes`):** **`64 KiB` (`65,536 B`)** — provides ~`39%` headroom above the `47,005 B` worst-case compact V2 payload for multi-byte UTF-8 player/clan names or formatted JSON, enforced consistently at Kestrel `MaxRequestBodySize`, `ContentLength` check, `ReadBoundedBodyAsync`, and `SnapshotJsonParser` (returning HTTP `413` with `Connection: close` so keep-alive sockets do not race unread bodies).

---

## 6. SnapshotStore & SignalR Behavior

- `SnapshotStore.CloneSnapshot` deep-clones `PartyRosterSnapshot` (`Entries` and `DiagnosticCodes` into read-only arrays) when present and keeps `Roster = null` for V1.
- Invalid V1 or V2 payloads never overwrite the last valid snapshot.
- `StalenessMonitorService` preserves V2 roster payloads across 10-second `stale` transitions and broadcasts them on `StaleStateChanged`.
- `SignalR` broadcasts both V1 (no `roster` field) and V2 (full `roster` field) via `SnapshotUpdated` and `StateSynced` to late-joining clients without modifying existing connection-state events or breaking `wwwroot/app.js`.
- Verified seamless V1 → V2 and V2 → V1 replacement, plus `mainMenu` (`waiting`) and `disconnected` (`disconnected`) session clearing.

---

## 7. Build Results (Release Configuration)

Commands executed:

```powershell
dotnet restore .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj
dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release --no-restore "-p:BannerlordGameDir=D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Intelligence.Tests\CalradiaAI.Intelligence.Tests.csproj -c Release --no-restore
```

| Project Group | Target Framework(s) | Warnings | Errors | Result |
|---|---|---:|---:|---|
| `CalradiaAI.Contracts` + `CalradiaAI.Web` + `CalradiaAI.Contracts.Tests` | `netstandard2.0` / `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI.Web.Tests` | `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI.GameBridge` | `netstandard2.0` | 0 | 0 | Succeeded |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | 0 | 0 | Succeeded |
| `CalradiaAI` (WPF) + `CalradiaAI.Tests` | `net8.0-windows` | 0 | 0 | Succeeded |
| `CalradiaAI.GameData` + `CalradiaAI.Intelligence` + `CalradiaAI.Intelligence.Tests` | `net8.0` / `net10.0` | 0 | 0 | Succeeded |

---

## 8. Executed Test Results (**99 / 99 Passed, 0 Failed, 0 Skipped**)

Commands executed:

```powershell
dotnet .\CalradiaAI.Contracts.Tests\bin\Release\net10.0\CalradiaAI.Contracts.Tests.dll
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll
dotnet .\CalradiaAI.GameBridge.Tests\bin\Release\net10.0\CalradiaAI.GameBridge.Tests.dll
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
```

| Test Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| `CalradiaAI.Contracts.Tests` | **25** | 0 | 0 |
| `CalradiaAI.Web.Tests` | **9** | 0 | 0 |
| `CalradiaAI.GameBridge.Tests` | **18** | 0 | 0 |
| `CalradiaAI.Tests` | **5** | 0 | 0 |
| `CalradiaAI.GameData.Tests` | **19** | 0 | 0 |
| `CalradiaAI.Intelligence.Tests` | **23** | 0 | 0 |
| **Total** | **99** | **0** | **0** |

---

## 9. Changed Files, Limitations & Out-of-Scope Confirmation

### Changed / Created Files
- **Modified:**
  - `CalradiaAI.Contracts/CampaignSnapshot.cs`
  - `CalradiaAI.Contracts/SnapshotValidation.cs`
  - `CalradiaAI.Web/Program.cs`
  - `CalradiaAI.Web/Services/SnapshotJsonParser.cs`
  - `CalradiaAI.Web/Services/SnapshotStore.cs`
  - `CalradiaAI.Web.Tests/Program.cs`
- **Created:**
  - `CalradiaAI.Contracts/PartyRosterSnapshot.cs`
  - `CalradiaAI.Contracts/CampaignSnapshotSerializer.cs`
  - `CalradiaAI.Contracts/README.md`
  - `CalradiaAI.Contracts.Tests/CalradiaAI.Contracts.Tests.csproj`
  - `CalradiaAI.Contracts.Tests/Program.cs`
  - `CalradiaAI.Web/Services/CampaignSnapshotJsonConverter.cs`
  - `CalradiaAI.Web/README.en.md` (English counterpart preserving original Turkish `CalradiaAI.Web/README.md`)
  - `reports/CONTRACTS-2-WEB-3-IMPLEMENTATION-REPORT.md`

### Scope Status
- **Implemented & Tested:** V2 roster DTOs, versioned serializer/converter, strict V1/V2 parser & validator, 16 KiB / 64 KiB payload caps, `SnapshotStore` deep-cloning, SignalR V2 broadcast, and 34 Contracts + Web tests plus full repository regression.
- **Not Tested / Deferred:** Live Bannerlord runtime roster extraction (`GameBridge-5`), connecting `CalradiaAI.Web` to `CalradiaAI.Intelligence` for live army-composition analysis, and dashboard roster UI panels.
- **Known Limitations:** `CampaignSnapshot.Roster` is stored and broadcast by `CalradiaAI.Web` as structured JSON, but `wwwroot/app.js` does not yet render detailed roster breakdowns or diagnostics (deferred per scope).
- **Out-of-Scope Confirmation:** Verified that `CalradiaAI.GameBridge`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI` (WPF), `CalradiaAI.Web/wwwroot/`, `CalradiaAI.Web/README.md` (Turkish original), `docs/`, Ollama configuration, and the installed Bannerlord directory were **not modified**.
