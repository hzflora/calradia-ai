# CalradiaAI.Web — Local Command Dashboard & Interactive Party Roster Viewer (English Counterpart)

> Note: This is the English technical counterpart to [README.md](README.md) (original Turkish Web-1 MVP README, preserved untouched). It documents current V1 + V2 + V3 + V4 snapshot ingestion, **Web-4 Interactive Party Roster Viewer**, and **Web-4.1 Runtime Hero Identity**.

## Overview & Technology Stack

- **Backend:** ASP.NET Core 10 (`net10.0`), bound strictly to loopback `http://127.0.0.1:5187` with Host/Origin loopback guards.
- **Contracts:** `CalradiaAI.Contracts` (`netstandard2.0`, zero external dependencies) supporting **Schema V1**, **Schema V2**, **Schema V3**, and **Schema V4** (runtime Hero identity on regular & prisoner entries).
- **GameData Metadata:** Read-only reference to `CalradiaAI.GameData` (`net8.0`). `GameDataMetadataProvider` loads `%LOCALAPPDATA%\CalradiaAI\GameData\v1.4.8.119303\gamedata.json` **once** at startup into a singleton `ITroopRepository` (`TroopRepository`). Extraction is never invoked at startup, raw `gamedata.json` is never exposed statically, and missing/unreadable datasets degrade gracefully to canonical `StringId` fallback (`metadataAvailable: false`).
- **Real-Time Hub:** SignalR (`/hubs/game`) broadcasting `StateSynced`, `SnapshotUpdated`, `ConnectionStateChanged`, and `StaleStateChanged`.
- **Frontend:** Vanilla HTML/CSS/JavaScript (`wwwroot/`) with locally hosted `@microsoft/signalr` 8.0.7 (no frontend frameworks, no external CDNs, zero `innerHTML`).
- **Storage:** Single in-memory `SnapshotStore` (latest valid snapshot only, no database, no cloud services) with 10-second automatic staleness detection.

## Endpoints

| Endpoint | Method | Behavior |
|---|---|---|
| `/api/health` | `GET` | Returns service health, `supportedSchemaVersion` (`1`), `latestSchemaVersion` (`4`), `supportedSchemaVersions` (`[1, 2, 3, 4]`), `maxV1PayloadBytes` (`16384`), `maxV2PayloadBytes` (`65536`), `maxV3PayloadBytes` (`131072`), `maxV4PayloadBytes` (`262144`), and current connection/stale state. |
| `/api/snapshot/latest` | `GET` | Returns current `DashboardState` including the latest validated V1, V2, V3, or V4 snapshot. |
| `/api/snapshot/latest/roster-details` | `GET` | Read-only presentation endpoint (`Cache-Control: no-store`) returning localized regular-member and prisoner-roster DTOs resolved from `SnapshotStore` + singleton `ITroopRepository`, prioritizing V4 runtime Hero names (`IsHero == true`) over static GameData fallbacks while keeping ordinary troops localized via GameData. |
| `/api/snapshots` | `POST` | Accepts V1, V2, V3, and V4 JSON payloads, strictly validates schema and invariants, rejects invalid payloads without overwriting the last valid snapshot, updates `SnapshotStore`, and broadcasts over SignalR. |
| `/hubs/game` | SignalR | Pushes initial `StateSynced` on connect and live updates on snapshot/connection/stale transitions. |

## Interactive Party Roster Viewer (Web-4)

- Clicking (or activating via `Enter`/`Space`) the **Birlik Üyeleri** metric card opens a single responsive, accessible modal dialog (`role="dialog"`, `aria-modal="true"`, focus trap, `Escape` close, backdrop close, focus restoration, body scroll lock).
- Contains three independent views switched via accessible tabs (`role="tablist"`, click + `ArrowLeft`/`ArrowRight`/`Home`/`End`):
  1. **Ordum:** All captured regular party members (`Birlik`, `Rol`, `Tür`, `Kültür`, `Seviye`, `Sayı`, `Yaralı`, `Yaralı olmayan` where `NonWoundedCount = Count - WoundedCount`).
  2. **Yaralılar:** Filtered view of regular party members with `WoundedCount > 0` (sorted by wounded count descending; strictly excludes prisoners).
  3. **Esirler:** Separate V3 `PrisonerRoster` view (`Esir`, `Tür`, `Rol`, `Kültür`, `Seviye`, `Esir sayısı`; never shows wounded/non-wounded prisoner columns; never merged into regular `TroopCount`).
- **Unavailable ≠ Zero:**
  - V1/V2 snapshots report `prisonerRoster.dataAvailability = "notIncludedInSchema"` and `capturedTotalCount = null` (UI displays `"—"` and `"Bu veri mevcut snapshot sürümünde bulunmuyor."` — never false `0`).
  - V3 `Unavailable` reports `capturedTotalCount = null` (UI displays `"Esir verileri şu anda alınamıyor"`).
  - V3 `Complete` with empty `entries` displays genuine `0` (`"Esir bulunmuyor"`).
- **Client-Side Search, Role Filter & Sorting:** Search (Turkish name, `StringId`, Turkish culture), `TroopRole` filter (`Ordum`/`Yaralılar` only), and deterministic sorting run strictly client-side with zero per-keystroke HTTP calls while keeping summary totals anchored to the full captured roster.
- **Live Updates:** Reuses the existing SignalR connection to refresh `/api/snapshot/latest/roster-details` only when the modal is open and the snapshot fingerprint changes (coalesced, zero background polling when closed).

## Request Size Limits

| Scope | Limit | Enforcement Layer |
|---|---:|---|
| Transport ceiling (all requests) | **256 KiB** (`262,144` bytes) | Kestrel `MaxRequestBodySize`, `ContentLength` check, and `ReadBoundedBodyAsync` (returns HTTP `413` with `Connection: close`). |
| V1 schema payloads | **16 KiB** (`16,384` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxPayloadBytes` (HTTP `413`). |
| V2 schema payloads | **64 KiB** (`65,536` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV2PayloadBytes` (HTTP `413`). |
| V3 schema payloads | **128 KiB** (`131,072` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV3PayloadBytes` (HTTP `413`). |
| V4 schema payloads | **256 KiB** (`262,144` bytes) | Covers worst-case bounded V4 all-Hero dual-roster payload (`237,010` bytes measured, `> 24 KiB` safety margin). |

## Running & Testing

```powershell
# Run local server (http://127.0.0.1:5187)
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj

# Build and execute Web backend + integration tests
dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll

# Execute Web frontend automated unit/DOM tests (Node.js, zero npm packages)
node .\CalradiaAI.Web.Tests\roster-viewer.test.cjs
```
