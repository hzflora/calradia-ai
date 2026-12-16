# CalradiaAI — Web-4 Implementation Report: Interactive Army, Wounded & Prisoner Viewer

**Milestone:** Web-4 — Interactive Army, Wounded & Prisoner Viewer  
**Date:** 2026-12-16  
**Repository:** `D:\repo\CalradiaAI-Starter`

---

## 1. Executive Summary & Honest Verification Matrix

The existing **Birlik Üyeleri** metric card on the CalradiaAI local dashboard (`http://127.0.0.1:5187`) is now interactive and opens a read-only, responsive, accessible roster viewer modal with three distinct views (**Ordum**, **Yaralılar**, and **Esirler**), backed by a new `GET /api/snapshot/latest/roster-details` presentation API and singleton `GameData` metadata resolution.

| Layer | Status | Evidence / Boundary |
|---|---|---|
| **Implemented** | **Yes** | `GameDataMetadataProvider`, `PartyRosterPresentationService`, `GET /api/snapshot/latest/roster-details`, interactive `#armyCardButton`, responsive accessible `#rosterModal` (`Ordum` / `Yaralılar` / `Esirler`), client-side search/role/sort, SignalR live refresh. |
| **Built (`Release`)** | **Passed (0 warnings, 0 errors)** | `CalradiaAI.Web` (`net10.0` referencing `CalradiaAI.GameData` `net8.0`), `CalradiaAI.Web.Tests`, `CalradiaAI.Contracts.Tests`, `CalradiaAI.GameBridge.Tests`. |
| **Automated Tests Passed** | **195 / 195 Passed** | `Web.Tests` **11/11** (C#), `roster-viewer.test.cjs` **29/29** (Node.js DOM/unit suite covering all 30 frontend checks), `Contracts.Tests` **40/40**, `GameBridge.Tests` **68/68**, `GameData.Tests` **19/19**, `Intelligence.Tests` **23/23**, `CalradiaAI.Tests` **5/5**. |
| **Browser Tested & Visually Verified** | **Yes (Synthetic V3 Demo + Live Local GameData)** | Verified in live Chromium browser at `http://127.0.0.1:5187` across `1440×900`, `1024×768`, `768×1024`, and `390×844` with `0` console errors and `0` page-level horizontal overflow using a synthetic V3 `source: "demo"` snapshot resolved against the real local `v1.4.8.119303` `gamedata.json`. |
| **Real Bannerlord V3 Runtime Verification** | **Not performed yet** | GameBridge-6 has not yet been manually installed and run inside live Bannerlord; live in-game V3 regular + prisoner snapshots have not been visually verified yet. |
| **Deferred** | **Next Milestone** | Live Campaign Intelligence Integration (strategic analysis, army composition scoring, recommendations, and Ollama advisor integration). |

---

## 2. Architecture & Data Flow

```text
Bannerlord (v1.4.8.119303)
    |
    v
GameBridge-6 (untouched) --> Contracts V3 (untouched)
    |
    v
CalradiaAI.Web (net10.0)
    +--> SnapshotStore (existing single in-memory store; V1/V2/V3)
    +--> GameDataMetadataProvider (singleton ITroopRepository loaded once from LocalAppData gamedata.json)
    +--> PartyRosterPresentationService (GET /api/snapshot/latest/roster-details, Cache-Control: no-store)
    |
    v
Dashboard Vanilla JS (wwwroot/app.js, zero innerHTML, zero CDNs)
    +--> Existing SignalR hub (/hubs/game) triggers coalesced refresh only while modal is open
    +--> Interactive #armyCardButton --> Accessible #rosterModal
            +--> Ordum      (regularRoster.entries)
            +--> Yaralılar  (regularRoster.entries filtered strictly by woundedCount > 0)
            +--> Esirler    (prisonerRoster.entries only; completely separate from regular totals)
```

### Unmodified Components Confirmed
- `CalradiaAI.Contracts` — untouched (no Contracts V4, V1/V2/V3 unchanged)
- `CalradiaAI.GameBridge` — untouched
- `CalradiaAI.GameData` — untouched (read-only `<ProjectReference>` only; extraction and generated `gamedata.json` unchanged)
- `CalradiaAI.Intelligence` — untouched
- `CalradiaAI` (WPF desktop app), Whisper, Piper, Ollama, `docs/` landing page, and installed Bannerlord files — untouched

---

## 3. Dataset Initialization & Singleton Reuse

- `CalradiaAI.Web/Services/GameDataMetadataProvider.cs` is registered as an ASP.NET Core singleton (`IGameDataMetadataProvider`).
- On startup, it resolves `%LOCALAPPDATA%\CalradiaAI\GameData\v1.4.8.119303\gamedata.json` via `GameDataStore.GetDefaultOutputDirectory(GameDataSchema.SupportedGameVersion)` and `GameDataStore.GetDatasetFilePath(...)` (with optional `DashboardOptions.GameDataFilePath` override for deterministic testing).
- Calls `GameDataStore.Load(...)` **once** and constructs `new TroopRepository(dataset, defaultSortLanguage: "tr")` **once**; subsequent modal opens and SignalR refreshes perform $O(1)$ in-memory dictionary lookups without touching disk or re-parsing JSON.
- Never invokes the GameData extractor and never exposes `gamedata.json` under `wwwroot/` (automated test confirms `GET /gamedata.json` returns `404 Not Found`).
- If `gamedata.json` is missing or unreadable, startup succeeds without crashing, logs an English warning via `ILogger`, sets `metadataAvailable: false` and `metadataStatusCode: "GameDataDatasetNotFound"` / `"GameDataDatasetLoadFailed"`, and falls back to canonical `StringId`s.

---

## 4. Presentation DTO & API Endpoint

**Endpoint:** `GET /api/snapshot/latest/roster-details` (`Cache-Control: no-store`, loopback-guarded by existing Host/Origin middleware).

**Service:** `IPartyRosterPresentationService` / `PartyRosterPresentationService` (`CalradiaAI.Web/Services/PartyRosterPresentationService.cs`).

**Key Guarantees:**
- Reads strictly from the existing `SnapshotStore` (no second store).
- Only resolves `TroopStringId`s contained in the currently stored snapshot (never accepts client-supplied `StringId` query parameters).
- Separates `regularRoster` (`RegularRosterPresentation`) and `prisonerRoster` (`PrisonerRosterPresentation`) cleanly:
  - `regularRoster`: `dataAvailability`, `captureStatus`, `capturedTotalCount`, `capturedWoundedCount`, `capturedNonWoundedCount` (`Count - WoundedCount`), `distinctTroopTypeCount`, `woundedTroopTypeCount`, `diagnosticCodes`, `entries[]`.
  - `prisonerRoster`: `dataAvailability`, `captureStatus`, `capturedTotalCount`, `distinctPrisonerTypeCount`, `diagnosticCodes`, `entries[]` (no wounded/non-wounded properties).
- `parentTroopCount` reflects `CampaignSnapshot.TroopCount` verbatim and never includes prisoners.
- After `mainMenu` clearing, returns `hasActiveCampaign: false`, `dataFreshness: "waiting"`, `parentTroopCount: null`, and empty `entries` for both rosters (zero retained campaign data).
- When stale, returns `isStale: true`, `dataFreshness: "stale"`, and original `capturedAtUtc` — never labels stale data as `"live"`.

---

## 5. Metadata Localization & Unknown Troop Handling

- **Troop names:** Resolved via `ITroopRepository.TryGetLocalizedName(stringId, "tr")` (TR → EN → `FallbackNameEn` → `StringId`), with `hasTurkishLocalization` accurately reflecting whether an explicit Turkish localization entry existed.
- **Culture names:** Known Bannerlord canonical culture `StringId`s map to official Turkish names (`empire` → `İmparatorluk`, `battania` → `Batanya`, `vlandia` → `Vlandiya`, `sturgia` → `Sturgiya`, `khuzait` → `Kuzait`, `aserai` → `Aseray`, `looters` → `Çapulcular`, `sea_raiders` → `Deniz Yağmacıları`, etc.), falling back to `CultureDefinition.FallbackNameEn` or canonical `cultureId` for custom cultures.
- **Unknown / modded `StringId`s:** Preserved with all numeric counts intact, `displayName = troopStringId`, `isMetadataResolved = false`, `troopKind/troopRole/cultureId/cultureDisplayName/tier = null`, and a subtle Turkish `"Tanımlanamadı"` pill in the UI (zero fabricated role, culture, or tier).

---

## 6. Interactive Card & Three-View Modal Design

- **Interactive Metric Card (`#armyCardButton`):** Replaces static container behavior on the existing **Birlik Üyeleri** card only (`Oyuncu`, `Ekonomi`, `Sistem Bilgisi` remain non-interactive). Uses native `<button type="button">` semantics (`aria-haspopup="dialog"`, `aria-controls="rosterModal"`, `aria-expanded`), pointer cursor, gold hover border, and a compact `"Detaylar ›"` cue. Existing `resolveDashboardPresentation` and connection-state behavior remain untouched.
- **Summary Metrics (4 independent cards):**
  1. `Düzenli Birlikler` (`capturedTotalCount`, noting `Yakalanan / Toplam` when Partial)
  2. `Yaralılar` (`capturedWoundedCount`)
  3. `Yaralı Olmayanlar` (`capturedNonWoundedCount = Count - WoundedCount`)
  4. `Esirler` (`prisonerRoster.capturedTotalCount` — strictly separate; shows `"—"` + `"Mevcut sürümde yok"` for V1/V2, `"—"` + `"Şu anda alınamıyor"` for Unavailable, and genuine `0` + `"Esir bulunmuyor"` for V3 Complete empty)
- **Ordum View:** All captured regular entries (`Birlik`, `Rol`, `Tür`, `Kültür`, `Seviye`, `Sayı`, `Yaralı`, `Yaralı olmayan`). Supports client-side search (name/StringId/culture), `TroopRole` filter, and deterministic sorting (`count_desc`, `wounded_desc`, `name_asc`, `tier_desc`).
- **Yaralılar View:** Strictly filters regular entries where `woundedCount > 0` (`Birlik`, `Rol`, `Kültür`, `Seviye`, `Toplam`, `Yaralı`, `Yaralı olmayan`), defaulting to `wounded_desc` with Turkish name + ordinal `StringId` tie-breakers. Excludes prisoners. When regular capture is `Partial` and `0` wounded are captured, explicitly avoids claiming there are no wounded members.
- **Esirler View:** Uses `prisonerRoster.entries` exclusively (`Esir`, `Tür`, `Rol`, `Kültür`, `Seviye`, `Esir sayısı`). Omits wounded/non-wounded columns, hides the regular `TroopRole` filter, and sorts deterministically by `count_desc`, `name_asc`, or `tier_desc`.
- **Independent Capture-State Presentation:** Regular and prisoner capture states (`Complete` / `Partial` / `Unavailable`), diagnostic codes (mapped to natural Turkish with safe unknown-code fallback), `Stale` (`"Son alınan veri — güncel değil"`), `Demo`, and `No active campaign` (`"Aktif kampanya bulunmuyor"`) are presented independently per tab.
- **SignalR Updates:** Reuses the existing `/hubs/game` connection. While the modal is open, `notifyServerStateChanged` checks a snapshot fingerprint (`sessionId|schemaVersion|capturedAtUtc|receivedAtUtc|connectionStatus|isStale`) and triggers a single coalesced `GET /api/snapshot/latest/roster-details` refresh; zero polling or HTTP requests occur when closed.
- **Accessibility & Security:** Native dialog semantics (`role="dialog"`, `aria-modal="true"`), keyboard tab activation (`Enter`/`Space`), `Escape` close, backdrop click close, visible close button, `Tab`/`Shift+Tab` focus trap, focus restoration to `#armyCardButton`, body scroll lock, keyboard tab navigation (`ArrowLeft`/`ArrowRight`/`Home`/`End`), `prefers-reduced-motion`, and 100% `textContent`/`createElement` DOM construction (zero `innerHTML`).

---

## 7. Responsive Browser Visual Verification

Verified live against `CalradiaAI.Web` (`http://127.0.0.1:5187`) seeded with a synthetic V3 `source: "demo"` snapshot resolved against the local `v1.4.8.119303` `gamedata.json` (`metadataAvailable=True`, `regular=87`, `wounded=12`, `prisoners=23`):

| Viewport | Observed Result |
|---|---|
| `1440 × 900` | Zero console errors, zero horizontal page overflow (`1440 ≤ 1440`), modal (`1140px`) centered cleanly, 4 summary cards (`87 / 12 / 75 / 23`), all 3 tabs verified (`Ordum` 6 rows, `Yaralılar` 4 rows sorted `6,3,2,1`, `Esirler` 3 rows with hidden role filter and no wounded columns), search (`Batanya`) filtered to 1 row while preserving summary totals. |
| `1024 × 768` | Zero console errors, zero horizontal page overflow (`1024 ≤ 1024`), modal (`992px`), close button visible, full table readable. |
| `768 × 1024` | Zero console errors, zero page-level horizontal overflow (`768 ≤ 768`), 2×2 summary grid. Initial QA noted tight horizontal padding on the 8-column `Ordum` table at `768px`; tightened `768px` table cell padding (`8px 7px`) and font size (`0.80rem`) in `styles.css` afterward. |
| `390 × 844` | Zero console errors, zero horizontal overflow (`390 ≤ 390`), full-screen mobile modal (`390×844`), visible sticky close button, rows stacked cleanly as labeled mobile key-value cards (`343px`). |
| Keyboard / Focus | Pressing `Escape` closed `#rosterModalBackdrop`, reset `aria-expanded="false"`, and restored visible gold keyboard focus ring to `#armyCardButton`. |

Host-verified screenshot captured at `final_step_20.png` (showing the dashboard after Escape close with visible focus ring on `#armyCardButton`, `87 ÜYE`, `Detaylar ›`, and `Contracts v3` footer).

---

## 8. Release Build & Automated Test Results

### Exact Commands Executed

```powershell
# Release Builds
dotnet restore .\CalradiaAI.Web\CalradiaAI.Web.csproj
dotnet build .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-restore
dotnet restore .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-restore
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-restore

# Automated Test Suites
dotnet .\CalradiaAI.Web.Tests\bin\Release\net10.0\CalradiaAI.Web.Tests.dll
node .\CalradiaAI.Web.Tests\roster-viewer.test.cjs
dotnet .\CalradiaAI.Contracts.Tests\bin\Release\net10.0\CalradiaAI.Contracts.Tests.dll
dotnet .\CalradiaAI.GameBridge.Tests\bin\Release\net10.0\CalradiaAI.GameBridge.Tests.dll
dotnet .\CalradiaAI.GameData.Tests\bin\Release\net10.0\CalradiaAI.GameData.Tests.dll
dotnet .\CalradiaAI.Intelligence.Tests\bin\Release\net10.0\CalradiaAI.Intelligence.Tests.dll
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll
```

### Results Summary

| Suite | Target / Runtime | Passed / Total | Warnings / Errors |
|---|---|---:|---|
| `CalradiaAI.Web.Tests` | `net10.0` | **11 / 11** | 0 warnings, 0 errors |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **29 / 29** | 0 errors (covers all 30 frontend requirements) |
| `CalradiaAI.Contracts.Tests` | `net10.0` | **40 / 40** | 0 warnings, 0 errors |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **68 / 68** | 0 warnings, 0 errors |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19 / 19** | 0 warnings, 0 errors |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **23 / 23** | 0 warnings, 0 errors |
| `CalradiaAI.Tests` | `net8.0-windows` | **5 / 5** | 0 warnings, 0 errors |
| **Total** | — | **195 / 195** | **0 failures** |

---

## 9. Changed Files

### Created
- `CalradiaAI.Web/Models/RosterPresentationModels.cs`
- `CalradiaAI.Web/Services/GameDataMetadataProvider.cs`
- `CalradiaAI.Web/Services/PartyRosterPresentationService.cs`
- `CalradiaAI.Web.Tests/RosterPresentationTests.cs`
- `CalradiaAI.Web.Tests/roster-viewer.test.cjs`
- `reports/WEB-4-ROSTER-VIEWER-IMPLEMENTATION-REPORT.md`

### Modified
- `CalradiaAI.Web/CalradiaAI.Web.csproj` (added read-only `CalradiaAI.GameData` project reference)
- `CalradiaAI.Web/Models/DashboardState.cs` (added optional `DashboardOptions.GameDataFilePath`)
- `CalradiaAI.Web/Program.cs` (registered singleton `IGameDataMetadataProvider` & `IPartyRosterPresentationService`, mapped `GET /api/snapshot/latest/roster-details`)
- `CalradiaAI.Web/wwwroot/index.html` (interactive `#armyCardButton` and responsive `#rosterModal`)
- `CalradiaAI.Web/wwwroot/styles.css` (interactive card hover/cue and responsive modal/table/mobile-card styles)
- `CalradiaAI.Web/wwwroot/app.js` (pure roster filter/sort/status helpers, accessible `createRosterViewer`, SignalR live refresh integration — zero `innerHTML`)
- `CalradiaAI.Web/README.en.md` (updated English technical docs; original Turkish `README.md` preserved untouched)
- `CalradiaAI.Web.Tests/Program.cs` (wired `RosterPresentationTests` and optional `metadataProviderOverride` into test host)

---

## 10. Known Limitations

- **Live Bannerlord V3 runtime visual check pending:** Visual browser verification was performed with a synthetic V3 `demo` snapshot resolved against the real local `v1.4.8.119303` `gamedata.json`; live Bannerlord V3 gameplay snapshots (including real in-game wounded troops and prisoners) await manual GameBridge-6 deployment.
- **Culture localization table:** Because `GameDataDataset.Cultures` currently stores `FallbackNameEn` rather than localized Turkish culture strings, `GameDataMetadataProvider` maps the 16 official Bannerlord culture `StringId`s to their official Turkish names and falls back to `FallbackNameEn` / `cultureId` for modded cultures.
- **Modded/unindexed `StringId`s:** Unindexed troop `StringId`s (such as custom mods or non-singleplayer IDs) display their canonical `StringId` with a `"Tanımlanamadı"` badge and `"—"` for missing metadata, as designed.
- **Post-QA `768px` CSS tweak:** The `768px` table cell padding reduction (`8px 7px`) was applied after visual QA and verified by automated build/tests, not re-screenshotted in a second browser pass.
