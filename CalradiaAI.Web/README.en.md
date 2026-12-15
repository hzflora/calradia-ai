# CalradiaAI.Web — Local Command Dashboard & Snapshot Receiver (English Counterpart)

> Note: This is the English technical counterpart to [README.md](README.md) (original Turkish Web-1 MVP README, preserved untouched). It documents current V1 + V2 snapshot ingestion behavior introduced in Contracts-2 & Web-3.

## Overview & Technology Stack

- **Backend:** ASP.NET Core 10 (`net10.0`), bound strictly to loopback `http://127.0.0.1:5187` with Host/Origin loopback guards.
- **Contracts:** `CalradiaAI.Contracts` (`netstandard2.0`, zero external dependencies) supporting both **Schema V1** and **Schema V2**.
- **Real-Time Hub:** SignalR (`/hubs/game`) broadcasting `StateSynced`, `SnapshotUpdated`, `ConnectionStateChanged`, and `StaleStateChanged`.
- **Frontend:** Vanilla HTML/CSS/JavaScript (`wwwroot/`) with locally hosted `@microsoft/signalr` 8.0.7 (no external CDNs).
- **Storage:** In-memory latest valid snapshot only (no database, no cloud services), with 10-second automatic staleness detection.

## Endpoints

| Endpoint | Method | Behavior |
|---|---|---|
| `/api/health` | `GET` | Returns service health, `supportedSchemaVersion` (`1`, backward-compatible), `latestSchemaVersion` (`2`), `supportedSchemaVersions` (`[1, 2]`), `maxV1PayloadBytes` (`16384`), `maxV2PayloadBytes` (`65536`), and current connection/stale state. |
| `/api/snapshot/latest` | `GET` | Returns current `DashboardState` including the latest validated V1 or V2 snapshot. |
| `/api/snapshots` | `POST` | Accepts both V1 and V2 JSON payloads, strictly validates schema and invariants, rejects invalid payloads without overwriting the last valid snapshot, updates `SnapshotStore`, and broadcasts over SignalR. |
| `/hubs/game` | SignalR | Pushes initial `StateSynced` on connect and live updates on snapshot/connection/stale transitions. |

## V1 & V2 Ingestion, Serialization, and Backward Compatibility

- **Single Endpoint Routing:** `POST /api/snapshots` dispatches validation based on `schemaVersion` (`1` or `2`). Unsupported versions (e.g., `0`, `3`) are rejected with HTTP `400 Bad Request`.
- **Strict Property Whitelists:** Unknown or duplicate JSON properties are rejected at root, `roster`, and `roster.entries[]` levels. Sending `"roster"` on a `schemaVersion: 1` payload is rejected (V1 is never silently reinterpreted as V2).
- **Version-Aware Output Serialization (`CampaignSnapshotJsonConverter`):** Registered on both ASP.NET Core HTTP JSON and SignalR JSON protocols:
  - **V1 snapshots** emit the exact 10 V1 properties (preserving explicit `null` on nullable V1 fields) and **never** emit `"roster": null`.
  - **V2 snapshots** emit all 10 summary fields plus the `"roster"` object (`captureStatus` as `"Complete"`, `"Partial"`, or `"Unavailable"`).
- **Dashboard Compatibility:** Existing `wwwroot/app.js` consumes the preserved summary fields (`schemaVersion`, `source`, `gameState`, `playerName`, `clanName`, `culture`, `gold`, `troopCount`) and safely ignores the additional V2 `roster` property without UI regressions.
- **State Transitions:** `SnapshotStore` deep-clones V2 rosters cleanly, preserves V2 rosters during 10-second `stale` transitions, supports seamless V1 ↔ V2 replacement, and clears active snapshots on `mainMenu` (`waiting`) or `disconnected` (`disconnected`).

## Example V2 Snapshot Payload

```json
{
  "schemaVersion": 2,
  "sessionId": "gb-v2-session",
  "capturedAtUtc": "2026-12-16T12:00:00Z",
  "source": "gameBridge",
  "gameState": "campaign",
  "playerName": "Geralt",
  "clanName": "of Rivia",
  "culture": "empire",
  "gold": 250000,
  "troopCount": 29,
  "roster": {
    "captureStatus": "Complete",
    "entries": [
      { "troopStringId": "main_hero", "count": 1, "woundedCount": 0 },
      { "troopStringId": "imperial_legionary", "count": 18, "woundedCount": 3 },
      { "troopStringId": "battanian_fian_champion", "count": 10, "woundedCount": 1 }
    ],
    "capturedTotalCount": 29,
    "capturedWoundedCount": 4,
    "diagnosticCodes": []
  }
}
```

## Request Size Limits

| Scope | Limit | Enforcement Layer |
|---|---:|---|
| Transport ceiling (all requests) | **64 KiB** (`65,536` bytes) | Kestrel `MaxRequestBodySize`, `ContentLength` check, and `ReadBoundedBodyAsync` (returns HTTP `413` with `Connection: close`). |
| V1 schema payloads | **16 KiB** (`16,384` bytes) | `SnapshotJsonParser` enforces `SnapshotConstants.MaxPayloadBytes` for `schemaVersion: 1` (returns HTTP `413`). |
| V2 schema payloads | **64 KiB** (`65,536` bytes) | Covers worst-case max-bound V2 payload (`256` entries × `128`-char StringIds + `16` diagnostics × `64`-char codes + max envelope fields = `47,005` bytes measured, ~`39%` safety margin). |

## Running & Testing

```powershell
# Run local server (http://127.0.0.1:5187)
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj

# Build and execute Web automated tests
dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll
```
