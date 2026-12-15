# CalradiaAI.Contracts

Zero-dependency, `netstandard2.0` campaign snapshot contracts, version-aware RFC 8259 serializer, and validation rules shared between `CalradiaAI.GameBridge` and `CalradiaAI.Web`.

## Target Framework & Dependencies

- **Target Framework:** `netstandard2.0` (`LangVersion=latest`, `Nullable=enable`).
- **External NuGet Dependencies:** None.
- **Boundary Rules:** Never references `TaleWorlds.*`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, ASP.NET Core, or `System.Text.Json`.

## Schema Versioning (V1 & V2)

| Schema Version | Constant | Purpose | Max Payload Size | `roster` Property |
|---:|---|---|---:|---|
| **1** | `SnapshotConstants.SchemaVersionV1` (`SupportedSchemaVersion = 1`) | Summary-only snapshot used by unmodified `GameBridge-4.1`. | `16 KiB` (`16,384 B`) | **Forbidden** (must be `null` in DTO and omitted from wire JSON). |
| **2** | `SnapshotConstants.SchemaVersionV2` (`LatestSchemaVersion = 2`) | Summary fields + detailed aggregated party member roster (`PartyRosterSnapshot`). | `64 KiB` (`65,536 B`) | **Required** JSON object (`PartyRosterSnapshot`). |

### Backward Compatibility Guarantees

1. `SnapshotConstants.SupportedSchemaVersion` remains `1` so unmodified `GameBridge-4.1` publishers continue compiling and stamping `schemaVersion: 1`.
2. `CampaignSnapshotSerializer.Serialize` omits `"roster"` completely when `SchemaVersion == 1` (never emits `"roster": null`).
3. `CampaignSnapshot.TroopCount` retains its exact Bannerlord meaning (`MainParty.MemberRoster.TotalManCount`, including heroes and wounded members, excluding prisoners).
4. Unknown but well-formed troop `StringId`s (e.g., community mods or future DLC troops) are accepted by Contracts validation and deferred to `CalradiaAI.Intelligence` for static `GameData` resolution.

## V2 Detailed Roster Semantics

### `PartyRosterEntry`

| Field | Type | Rules |
|---|---|---|
| `troopStringId` | `string` | Required canonical Bannerlord `CharacterObject.StringId` (`1..128` chars, `[A-Za-z0-9_.-]`, ordinal case-sensitive, unique within `entries`). Display names are intentionally excluded. |
| `count` | `int` | Total members of this troop type including wounded (`1..100,000`). Prisoners are excluded. |
| `woundedCount` | `int` | Wounded subset (`0 <= woundedCount <= count`). Healthy count is derived via `GetHealthyCount()`. |

### `PartyRosterSnapshot`

| Field | Type | Rules |
|---|---|---|
| `captureStatus` | `string` (`PartyRosterCaptureStatus`) | `"Complete"`, `"Partial"`, or `"Unavailable"` (exact ordinal wire string). |
| `entries` | `PartyRosterEntry[]` | `0..256` unique troop stacks (`MaxRosterEntries = 256`). |
| `capturedTotalCount` | `int` | Must equal `checked` sum of `entries[].count` (`0..100,000`). |
| `capturedWoundedCount` | `int` | Must equal `checked` sum of `entries[].woundedCount` (`0 <= capturedWoundedCount <= capturedTotalCount`). |
| `diagnosticCodes` | `string[]` | `0..16` unique machine-readable ASCII codes (`1..64` chars, `[A-Za-z0-9_-]`; no prose or stack traces). |

### Capture-Status Invariants

- **`Complete`:** Parent `troopCount` must be non-null and `capturedTotalCount == troopCount`. Empty `entries` with `capturedTotalCount == 0` is valid when `troopCount == 0`.
- **`Partial`:** Parent `troopCount` must be non-null, `capturedTotalCount <= troopCount`, and `diagnosticCodes.Count >= 1`.
- **`Unavailable`:** `entries` must be empty, `capturedTotalCount == 0`, `capturedWoundedCount == 0`, and `diagnosticCodes.Count >= 1`. Parent `troopCount` may be `null` or any valid non-negative count.

### Standard Diagnostic Codes (`PartyRosterDiagnosticCodes`)

- `RosterEntryStringIdMissing`
- `RosterEntryCountInvalid`
- `RosterEntryAggregationOverflow`
- `RosterEntrySkipped`
- `RosterCaptureIncomplete`
- `RosterCaptureUnavailable`

## Running Contracts Tests

```powershell
dotnet restore .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-restore
dotnet .\CalradiaAI.Contracts.Tests\bin\Release\net10.0\CalradiaAI.Contracts.Tests.dll
```
