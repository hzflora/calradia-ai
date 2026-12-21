# CalradiaAI.Web — Local Command Dashboard & Interactive Party Roster Viewer (English Counterpart)

> Note: This is the English technical counterpart to [README.md](README.md) (original Turkish Web-1 MVP README, preserved untouched). It documents current V1 + V2 + V3 + V4 + V5 snapshot ingestion, **Web-4 Interactive Party Roster Viewer**, **Web-4.1 Runtime Hero Identity**, **V5 Runtime Hero Culture & Special Role Resolution**, **Phase 6 Live Campaign Intelligence Integration (`Analiz` tab)**, and **Phase 7 Advisor Context API (`POST /api/advisor/context`)**.

## Overview & Technology Stack

- **Backend:** ASP.NET Core 10 (`net10.0`), bound strictly to loopback `http://127.0.0.1:5187` with Host/Origin loopback guards.
- **Contracts:** `CalradiaAI.Contracts` (`netstandard2.0`, zero external dependencies) supporting **Schema V1**, **Schema V2**, **Schema V3**, **Schema V4** (runtime Hero identity), and **Schema V5** (runtime Hero `runtimeCultureId` on regular & prisoner entries).
- **Shared Advisor Library:** `CalradiaAI.Advisor` (`net8.0`, zero external dependencies) defining `AdvisorContextEnvelope`, `AdvisorContextRequest`, JSON serialization, and `AdvisorPromptBuilder`.
- **Shared GameData Repository, Intelligence & Static Retriever:** Read-only references to `CalradiaAI.GameData` (`net8.0`) and `CalradiaAI.Intelligence` (`net8.0`). `SharedGameDataRepositoryProvider` (`IGameDataRepositoryProvider`) loads `%LOCALAPPDATA%\CalradiaAI\GameData\v1.4.8.119303\gamedata.json` **at most once** per Web application lifetime into a single singleton `ITroopRepository` shared by `GameDataMetadataProvider`, `LiveArmyAnalysisService`, and `StaticGameDataRetriever` (`UpgradeTreeService`). Extraction is never invoked at startup, raw `gamedata.json` is never exposed statically, and missing/unreadable datasets degrade gracefully.
- **Real-Time Hub:** SignalR (`/hubs/game`) broadcasting `StateSynced`, `SnapshotUpdated`, `ConnectionStateChanged`, and `StaleStateChanged`.
- **Frontend:** Vanilla HTML/CSS/JavaScript (`wwwroot/`) with locally hosted `@microsoft/signalr` 8.0.7 (no frontend frameworks, no external CDNs, no charting libraries, zero `innerHTML`).
- **Storage:** Single in-memory `SnapshotStore` (latest valid snapshot only, no database, no cloud services) with 10-second automatic staleness detection.

## Endpoints

| Endpoint | Method | Behavior |
|---|---|---|
| `/api/health` | `GET` | Returns service health, `supportedSchemaVersion` (`1`), `latestSchemaVersion` (`5`), `supportedSchemaVersions` (`[1, 2, 3, 4, 5]`), `maxV1PayloadBytes` (`16384`), `maxV2PayloadBytes` (`65536`), `maxV3PayloadBytes` (`131072`), `maxV4PayloadBytes` (`262144`), `maxV5PayloadBytes` (`393216`), and current connection/stale state. |
| `/api/snapshot/latest` | `GET` | Returns current `DashboardState` including the latest validated V1, V2, V3, V4, or V5 snapshot. |
| `/api/snapshot/latest/roster-details` | `GET` | Read-only presentation endpoint (`Cache-Control: no-store`) returning localized regular-member and prisoner-roster DTOs resolved from `SnapshotStore` + shared singleton `ITroopRepository`. For runtime Heroes (`IsHero == true`), prioritizes runtime name, always resolves role to `Special` (`Özel`), and resolves culture strictly from `runtimeCultureId` (Turkish localization when known, verbatim ID when unknown, `null`/`—` when missing—never falling back to static GameData Hero culture). Ordinary non-Hero troops remain localized via GameData. |
| `/api/snapshot/latest/army-analysis` | `GET` | Read-only Phase 6 presentation endpoint (`Cache-Control: no-store`) adapting the latest validated regular `PartyRosterSnapshot` (total `Count` including wounded; strictly excluding `PrisonerRoster`) via `LiveSnapshotRosterAdapter` into `PartyCompositionAnalyzer` (`profile: null`, `languageCode: "tr"`). Returns dedicated Web DTOs with explicit availability, freshness, partial-capture flags, headcount totals, combat role/tier/culture/equipment-capability distributions, troop breakdown, and Turkish-described diagnostics. |
| `/api/advisor/context` | `POST` | Read-only Phase 7 context-aggregation endpoint (`Cache-Control: no-store`, max body `8192` bytes, max question `1000` chars; never calls any external or local LLM provider directly). Captures **one** atomic `DashboardState` from `SnapshotStore` and combines live campaign state, `LiveArmyAnalysisService` metrics, V5 runtime Heroes, separate prisoners, and bounded question-relevant static `GameData` / `UpgradeTreeService` facts (preserving ambiguity and never exposing raw `gamedata.json` or stack traces) into an `AdvisorContextEnvelope`. Still returns static GameData context when no campaign is active. |
| `/api/snapshots` | `POST` | Accepts V1, V2, V3, V4, and V5 JSON payloads, strictly validates schema and invariants, rejects invalid payloads without overwriting the last valid snapshot, updates `SnapshotStore`, and broadcasts over SignalR. |
| `/hubs/game` | SignalR | Pushes initial `StateSynced` on connect and live updates on snapshot/connection/stale transitions. |

## Interactive Party Roster & Army Analysis Viewer (Web-4 + Phase 6)

- Clicking (or activating via `Enter`/`Space`) the **Birlik Üyeleri** metric card opens a single responsive, accessible modal dialog (`role="dialog"`, `aria-modal="true"`, focus trap, `Escape` close, backdrop close, focus restoration, body scroll lock).
- Contains four independent views switched via accessible tabs (`role="tablist"`, click + `ArrowLeft`/`ArrowRight`/`Home`/`End`; 2×2 grid on mobile `<= 640px`):
  1. **Ordum:** All captured regular party members (`Birlik`, `Rol`, `Tür`, `Kültür`, `Seviye`, `Sayı`, `Yaralı`, `Yaralı olmayan` where `NonWoundedCount = Count - WoundedCount`).
  2. **Yaralılar:** Filtered view of regular party members with `WoundedCount > 0` (sorted by wounded count descending; strictly excludes prisoners).
  3. **Esirler:** Separate V3 `PrisonerRoster` view (`Esir`, `Tür`, `Rol`, `Kültür`, `Seviye`, `Esir sayısı`; never shows wounded/non-wounded prisoner columns; never merged into regular `TroopCount`).
  4. **Analiz (Phase 6):** On-demand deterministic army composition view powered by `GET /api/snapshot/latest/army-analysis`. Displays status banners (`Kısmi birlik verisi`, `Veri güncel değil`, `Demo verisi`, `GameData kullanılamıyor`, `Aktif kampanya yok`, `Veri bu snapshot sürümünde bulunmuyor`), KPI summary cards (`Toplam Üye`, `Savaşçı Birlik`, `Kahraman`, `Ağırlıklı Ort. Seviye`), combat role distribution (denominator: combat troops only), combat tier breakdown (missing tiers explicit, never `0`), culture distribution (all resolved members including runtime Heroes), overlapping equipment capabilities (with explicit overlap notice), runtime Hero & unresolved summaries, and Turkish diagnostic cards. Never fabricates an army power score, default profile, or fake upgrade-readiness status.
- **Unavailable ≠ Zero:**
  - V1/V2 snapshots report `prisonerRoster.dataAvailability = "notIncludedInSchema"` and `capturedTotalCount = null` (UI displays `"—"` and `"Bu veri mevcut snapshot sürümünde bulunmuyor."` — never false `0`).
  - V1 snapshots on `Analiz` report `availability = "notIncludedInSchema"` (no fake `0` metrics).
  - V3–V5 `Unavailable` reports `capturedTotalCount = null` (`rosterUnavailable` on `Analiz`).
  - `Complete` with empty `entries` displays genuine `0` (`"Gerçekten boş ordu"` / `"Esir bulunmuyor"`).
- **Client-Side Search, Role Filter & Sorting:** Search (Turkish name, `StringId`, Turkish culture), `TroopRole` filter (`Ordum`/`Yaralılar` only), and deterministic sorting run strictly client-side with zero per-keystroke HTTP calls while keeping summary totals anchored to the full captured roster. Search/sort controls hide cleanly on the `Analiz` tab.
- **Live Updates & Request Safety:** Reuses the existing SignalR connection to refresh `/api/snapshot/latest/roster-details` when open on roster tabs, or `/api/snapshot/latest/army-analysis` on demand when open on `Analiz`—only when the snapshot fingerprint changes, with monotonic request sequencing, coalesced in-flight refreshes, and zero background polling when the modal is closed.

## Request Size Limits

| Scope | Limit | Enforcement Layer |
|---|---:|---|
| Transport ceiling (all requests) | **384 KiB** (`393,216` bytes) | Kestrel `MaxRequestBodySize`, `ContentLength` check, and `ReadBoundedBodyAsync` (returns HTTP `413` with `Connection: close`). |
| V1 schema payloads | **16 KiB** (`16,384` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxPayloadBytes` (HTTP `413`). |
| V2 schema payloads | **64 KiB** (`65,536` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV2PayloadBytes` (HTTP `413`). |
| V3 schema payloads | **128 KiB** (`131,072` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV3PayloadBytes` (HTTP `413`). |
| V4 schema payloads | **256 KiB** (`262,144` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV4PayloadBytes` (HTTP `413`). |
| V5 schema payloads | **384 KiB** (`393,216` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxV5PayloadBytes` (100 regular + 100 prisoner V5 payload measured at `26,769` bytes). |

## Running & Testing

```powershell
# Run local server (http://127.0.0.1:5187)
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj

# Build and execute Web backend + integration tests (15 C# tests)
dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll

# Execute Web frontend automated unit/DOM tests (36 Node.js tests, zero npm packages)
node .\CalradiaAI.Web.Tests\roster-viewer.test.cjs
```
