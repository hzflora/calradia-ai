# CalradiaAI — Phase 6: Live Campaign Intelligence Integration Report

**Date:** `2026-12-17`  
**Milestone:** Phase 6 — Live Campaign Intelligence Integration  
**Repository:** `https://github.com/hzflora/calradia-ai` (`main` baseline `875cbcd`; V5 implementation commit `678cd52`)  
**Target Environment:** Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · ASP.NET Core 10 (`net10.0`) · `CalradiaAI.Intelligence` (`net8.0`)  
**Status:** Implemented, Release-built (`0 warnings, 0 errors`), automated-tested (**231 / 231 PASS**), and live-Chromium-verified across desktop (`1440×900`), tablet (`1024×768`), and mobile (`390×844`) viewports + SignalR live Partial refresh. **Awaiting user manual verification against an actual Bannerlord `v1.4.8.119303` campaign save** before marking Phase 6 `[x]` in `ROADMAP.md`.

---

## 1. Mandatory Roadmap Preflight Confirmation

Prior to modifying any application source file, the canonical [`ROADMAP.md`](../ROADMAP.md) was audited and updated:

1. **Working Tree & Git Baseline Verified:** Confirmed clean `main` at `875cbcd` (`docs(roadmap): add complete project roadmap from inception to final release`), built atop the V5 implementation commit `678cd52`.
2. **Phase 5 Verification Confirmed (`[x]`):** Verified `reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md` (221/221 automated tests, Release `0w/0e`, IL verification) and the project owner's `2026-12-17` manual in-game V5 test (`Geralt → vlandia / Vlandiya`, `Bilgiç Arshul → khuzait / Kuzait`, `Baharat Tüccarı Janab → aserai / Aseray`, role `Özel`, kind `Kahraman`).
3. **Stale Metadata Corrected & Phase 6 Activated:** Updated roadmap metadata (`main @ 875cbcd`; V5 baseline `678cd52`), preserved Phase 5 as historically completed `[x]`, set `Current Active Phase` to **Phase 6 — Live Campaign Intelligence Integration**, and set `Next Planned Phase` to **Phase 7 — Context-Aware Local AI Advisor**.

---

## 2. Architecture & End-to-End Data Flow

Phase 6 integrates the existing deterministic `CalradiaAI.Intelligence` engine with the live V5 snapshot pipeline in `CalradiaAI.Web` without duplicating snapshot caches, reloading `gamedata.json`, or modifying `Contracts`, `GameBridge`, `GameData`, WPF, or Ollama.

```mermaid
flowchart LR
  BL["Bannerlord v1.4.8.119303"] -->|"POST /api/snapshots (V5)"| Store["SnapshotStore (Single In-Memory Store)"]
  GD["%LOCALAPPDATA%/.../gamedata.json"] -->|"Loaded Once at Startup"| Repo["SharedGameDataRepositoryProvider (Singleton ITroopRepository)"]
  Repo --> Meta["GameDataMetadataProvider"]
  Repo --> Analysis["LiveArmyAnalysisService"]
  Store -->|"Regular Roster Only (Count incl. Wounded; Excludes Prisoners)"| Adapter["LiveSnapshotRosterAdapter"]
  Adapter -->|"PartyRosterEntry + Runtime Hero Metadata"| Engine["PartyCompositionAnalyzer (profile: null, tr)"]
  Engine --> Analysis
  Meta -->|"Turkish Culture Labels"| Analysis
  Analysis -->|"GET /api/snapshot/latest/army-analysis (no-store)"| Modal["#rosterModal — Analiz Tab"]
  Store -->|"SignalR /hubs/game"| Modal
```

### Preserved Project Boundaries

- **`CalradiaAI.Intelligence` (`net8.0`):** Still references **only** `CalradiaAI.GameData`. Zero references to `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `TaleWorlds.*`, ASP.NET Core/SignalR, WPF, or Ollama.
- **`CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `CalradiaAI.GameData`, `CalradiaAI` (WPF), `docs/`:** **Untouched.**
- **No Second Dataset Load:** `SharedGameDataRepositoryProvider` (`IGameDataRepositoryProvider`) loads `gamedata.json` at most once per `CalradiaAI.Web` process lifetime. Both `GameDataMetadataProvider` and `LiveArmyAnalysisService` inject `IGameDataRepositoryProvider` and share the exact same `ITroopRepository` instance (verified in `LiveArmyAnalysisTests` via `ReferenceEquals` and `LoadCount == 1`).
- **No Second Snapshot Cache:** `LiveArmyAnalysisService` reads directly from the single existing `SnapshotStore` on demand.

---

## 3. Core Implementation Details

### 3.1 `CalradiaAI.Intelligence` — Runtime Hero & Conflict Semantics

- **[`CalradiaAI.Intelligence/Models/PartyRosterEntry.cs`](../CalradiaAI.Intelligence/Models/PartyRosterEntry.cs):**
  - Added backward-compatible optional init-only properties: `IsRuntimeHero` (`bool`), `RuntimeDisplayName` (`string?`), and `RuntimeCultureId` (`string?`), keeping the original 2-argument `(TroopStringId, Count)` constructor intact.
- **[`CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs`](../CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs):**
  - **Keyed Aggregation (`(TroopStringId, IsRuntimeHero)`):** Prevents mixed Hero and non-Hero entries sharing the same `StringId` from contaminating each other and emits a structured `MixedRuntimeHeroAndNonHeroStringId` warning.
  - **Runtime Hero Classification:** Any entry with `IsRuntimeHero == true` resolves as `IsResolved = true`, `TroopKind.Hero`, `TroopRole.Special`, and `Tier = null`—even for dynamically generated companion IDs absent from static `GameData` (e.g., `CharacterObject_2931`, `CharacterObject_3766`).
  - **Strict Runtime Culture Precedence (Zero Static Fallback):** Runtime Hero culture is taken exclusively from `RuntimeCultureId`. When `main_hero` carries `RuntimeCultureId = "vlandia"`, it overrides static `GameData` `battania`. When `RuntimeCultureId` is `null`/whitespace, the analyzer emits `MissingRuntimeHeroCulture` and groups the Hero into `IsUnknownOrMissing = true` (`CultureId = null`) instead of falling back to static `GameData` culture.
  - **Duplicate Hero Conflict Diagnostics:** Duplicate runtime Hero entries with conflicting non-empty `RuntimeDisplayName` values emit `RuntimeHeroNameConflict` (falling back safely rather than arbitrarily choosing one); conflicting non-empty `RuntimeCultureId` values emit `RuntimeHeroCultureConflict` and mark culture as unknown/missing rather than picking one arbitrarily.
  - **Clean Denominators:** Runtime Heroes are counted in `Totals.HeroCount`, `Totals.ResolvedTroopCount`, and `CultureDistribution` (resolved-member denominator), and are **excluded** from `CombatTroopCount`, `RoleDistribution`, `TierDistribution`, and `CapabilityDistribution`.

### 3.2 `CalradiaAI.Web` Backend — Shared Repository, Adapter & Analysis Endpoint

- **[`CalradiaAI.Web/Services/SharedGameDataRepositoryProvider.cs`](../CalradiaAI.Web/Services/SharedGameDataRepositoryProvider.cs):**
  - Implements `IGameDataRepositoryProvider`, loads `gamedata.json` once via `GameDataStore`, exposes `IsAvailable`, `StatusCode` (`GameDataDatasetNotFound` / `GameDataDatasetLoadFailed`), `GameDataVersion`, `DatasetContentHashSha256`, `Repository`, and `LoadCount`.
  - Includes `FromDataset(...)` and `CreateUnavailable(...)` test helpers for deterministic DI overrides without touching disk.
- **[`CalradiaAI.Web/Services/GameDataMetadataProvider.cs`](../CalradiaAI.Web/Services/GameDataMetadataProvider.cs):**
  - Refactored to consume `IGameDataRepositoryProvider` instead of loading `gamedata.json` independently.
- **[`CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs`](../CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs):**
  - Pure static adapter mapping regular `PartyRosterSnapshot` entries to `CalradiaAI.Intelligence.Models.PartyRosterEntry` using total `Count` (which includes wounded members) while strictly excluding `PrisonerRoster`.
  - Detects and reports capture-count discrepancies (`CaptureCountDiscrepancy`) when `CapturedTotalCount` diverges from summed entry counts.
- **[`CalradiaAI.Web/Models/ArmyAnalysisModels.cs`](../CalradiaAI.Web/Models/ArmyAnalysisModels.cs) & [`CalradiaAI.Web/Services/LiveArmyAnalysisService.cs`](../CalradiaAI.Web/Services/LiveArmyAnalysisService.cs):**
  - Always executes `PartyCompositionAnalyzer.Analyze(entries, profile: null, languageCode: "tr")` (no hardcoded universal profile, no fake army power score, no fake upgrade readiness).
  - Dedicated Web DTOs (`ContractVersion = 1`) map explicit availability states (`available`, `noActiveCampaign`, `notIncludedInSchema`, `rosterUnavailable`, `gameDataUnavailable`, `invalidInput`), freshness (`live`, `demo`, `stale`, `waiting`, `disconnected`), partial-capture metadata, Turkish role/kind/culture labels, overlapping equipment capability notice (`"Bu kategoriler birbirini dışlamaz. Bir asker birden fazla ekipman yeteneğine dahil olabilir."`), and Turkish diagnostic descriptions while preserving English diagnostic codes.
- **[`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs):**
  - Registers `IGameDataRepositoryProvider`, `IGameDataMetadataProvider`, and `ILiveArmyAnalysisService` as singletons.
  - Maps `GET /api/snapshot/latest/army-analysis` with `Cache-Control: no-store` behind the existing loopback Host/Origin guard.

### 3.3 Dashboard Frontend — 4th Turkish `Analiz` Tab

- **[`CalradiaAI.Web/wwwroot/index.html`](../CalradiaAI.Web/wwwroot/index.html), [`styles.css`](../CalradiaAI.Web/wwwroot/styles.css), [`app.js`](../CalradiaAI.Web/wwwroot/app.js):**
  - Added `#tabAnalysis` (`Analiz`) to the existing `#rosterModal` tablist alongside `Ordum`, `Yaralılar`, and `Esirler`, plus `#rosterControlsBar` (hidden when `Analiz` is active) and `#rosterAnalysisWrap`.
  - Built 100% with native DOM APIs (`document.createElement`, `textContent`) and vanilla CSS bar visualizations—**zero `innerHTML`**, **zero external CDNs**, **zero charting libraries**.
  - Mobile (`<= 640px`) tab bar switches cleanly to a 2×2 grid (`grid-template-columns: repeat(2, minmax(0, 1fr))`) so all 4 tabs remain legible with zero horizontal overflow.
  - **On-Demand & Race-Safe Live Refresh:**
    - Fetches `/api/snapshot/latest/army-analysis` only when the user activates `Analiz` (or when a SignalR update changes `lastFingerprint` while the modal is open on `Analiz`). Zero background polling when closed.
    - Uses monotonic `analysisRequestSeq`, `analysisInFlight`/`analysisQueued` coalescing, captured `requestedFingerprint` (eliminating mid-flight stale-cache races), and tab-switch cancellation so late responses can never overwrite another tab or newer snapshot.
  - Keyboard navigation (`ArrowLeft`, `ArrowRight`, `Home`, `End`, `Escape`, focus trap, focus restoration to `#armyCardButton`) covers all 4 tabs seamlessly.

---

## 4. Sample API Response (`GET /api/snapshot/latest/army-analysis`)

Verified against the real-save-derived 29-member V5 fixture (`vlandian_vanguard`×10, `vlandian_sergeant`×5, `mountain_bandits_chief`×4, `mountain_bandits_raider`×3, `vlandian_champion`×3, `vlandian_pikeman`×1, plus runtime Heroes `Geralt`/`vlandia`, `Bilgiç Arshul`/`khuzait`, `Baharat Tüccarı Janab`/`aserai`, and 4 separate prisoners excluded from analysis) running against local Bannerlord `v1.4.8.119303` `gamedata.json`:

```json
{
  "contractVersion": 1,
  "availability": "available",
  "availabilityMessageTr": "Tam ve güncel veri.",
  "hasActiveCampaign": true,
  "schemaVersion": 5,
  "sessionId": "phase6-live-qa",
  "gameState": "campaign",
  "source": "demo",
  "connectionStatus": "connected",
  "dataFreshness": "demo",
  "isStale": false,
  "isDemo": true,
  "isPartial": false,
  "rosterContext": {
    "captureStatus": "complete",
    "capturedTotalCount": 29,
    "capturedWoundedCount": 6,
    "parentTroopCount": 29,
    "distinctEntryCount": 9,
    "analyzedMemberCount": 29,
    "hasCaptureDiscrepancy": false,
    "captureDiagnostics": []
  },
  "gameDataContext": {
    "isAvailable": true,
    "statusCode": null,
    "statusMessageTr": "Yerel GameData bilgi tabanı hazır.",
    "gameDataVersion": "v1.4.8.119303"
  },
  "report": {
    "languageCode": "tr",
    "profileState": {
      "isActive": false,
      "profileName": null,
      "descriptionTr": "Özel kompozisyon profili etkin değil."
    },
    "totals": {
      "totalReportedMembers": 29,
      "combatTroopCount": 26,
      "heroCount": 3,
      "resolvedCount": 29,
      "unresolvedCount": 0,
      "templateCount": 0,
      "nonCombatCount": 0,
      "obsoleteCount": 0
    },
    "roleDistribution": {
      "combatDenominator": 26,
      "denominatorLabelTr": "Savaşçı birlik paydası: 26 (Kahramanlar hariç)",
      "entries": [
        { "role": "Cavalry", "roleLabelTr": "Süvari", "count": 17, "percentage": 65.38 },
        { "role": "Infantry", "roleLabelTr": "Piyade", "count": 9, "percentage": 34.62 }
      ]
    },
    "tierDistribution": {
      "combatTroopDenominator": 26,
      "knownTierCombatTroopCount": 26,
      "missingTierCombatTroopCount": 0,
      "weightedAverageCombatTier": 4.62,
      "tierCoveragePercentage": 100.00,
      "countsByTier": [
        { "tier": 3, "count": 3, "percentageOfCombatTroops": 11.54 },
        { "tier": 4, "count": 4, "percentageOfCombatTroops": 15.38 },
        { "tier": 5, "count": 19, "percentageOfCombatTroops": 73.08 }
      ]
    },
    "cultureDistribution": {
      "resolvedDenominator": 29,
      "combatDenominator": 26,
      "primaryDenominatorLabelTr": "Tüm çözümlenen üyeler paydası: 29 (Kahramanlar dahil)",
      "entries": [
        { "cultureId": "vlandia", "displayNameTr": "Vlandiya", "totalResolvedCount": 20, "combatTroopCount": 19, "percentageOfResolvedMembers": 68.97, "percentageOfCombatTroops": 73.08 },
        { "cultureId": "mountain_bandits", "displayNameTr": "Dağ Haydutları", "totalResolvedCount": 7, "combatTroopCount": 7, "percentageOfResolvedMembers": 24.14, "percentageOfCombatTroops": 26.92 },
        { "cultureId": "aserai", "displayNameTr": "Aseray", "totalResolvedCount": 1, "combatTroopCount": 0, "percentageOfResolvedMembers": 3.45, "percentageOfCombatTroops": 0.00 },
        { "cultureId": "khuzait", "displayNameTr": "Kuzait", "totalResolvedCount": 1, "combatTroopCount": 0, "percentageOfResolvedMembers": 3.45, "percentageOfCombatTroops": 0.00 }
      ]
    }
  }
}
```

---

## 5. Verification Matrix

### 5.1 Release Builds (`dotnet restore` + `dotnet build -c Release --no-restore`)

All 12 projects in the repository built cleanly in `Release` configuration with **`0 warnings, 0 errors`**:
- `CalradiaAI.Contracts` (`netstandard2.0`)
- `CalradiaAI.GameBridge` (`netstandard2.0`, built against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`, zero TaleWorlds DLLs copied)
- `CalradiaAI.GameData` (`net8.0`)
- `CalradiaAI.Intelligence` (`net8.0`)
- `CalradiaAI.Web` (`net10.0`)
- `CalradiaAI` (`net8.0-windows`)
- All 6 test projects (`CalradiaAI.Contracts.Tests`, `CalradiaAI.GameBridge.Tests`, `CalradiaAI.GameData.Tests`, `CalradiaAI.Intelligence.Tests`, `CalradiaAI.Web.Tests`, `CalradiaAI.Tests`)

### 5.2 Automated Test Results (**231 / 231 PASS**)

| Suite | Target | Passed | Failed | Key Phase 6 Coverage |
|---|---|---:|---:|---|
| `CalradiaAI.Contracts.Tests` | `net10.0` | **50** | 0 | V1–V5 schema compatibility, strict keys, payload limits |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **80** | 0 | Logger, collectors, Hero identity/culture, loopback HTTP publisher |
| `CalradiaAI.Web.Tests` (C#) | `net10.0` | **14** | 0 | Shared singleton `ITroopRepository` (`ReferenceEquals`, `LoadCount == 1`), `GET /api/snapshot/latest/army-analysis`, 29-member real-save regression fixture (including prisoners excluded), runtime Hero culture override/missing/unknown, V1/empty/Partial/Unavailable/Stale/missing-GameData states, `Cache-Control: no-store`, `profile: null` |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **36** | 0 | `Analiz` tab rendering, zero `innerHTML`, state resolution (`Partial`/`Stale`/`Demo`/`NoActiveCampaign`/`V1`/`GameDataUnavailable`), SignalR refresh coalescing, out-of-order & mid-flight `requestedFingerprint` race protection, tab-switch safety |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19** | 0 | Synthetic + live `v1.4.8.119303` XML extraction, repository & upgrade trees |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **27** | 0 | 23 baseline + 4 new runtime Hero suites (`RuntimeHeroAnalyzerTests`: culture override, missing culture zero fallback, duplicate Hero name/culture conflicts, mixed Hero/non-Hero `StringId` isolation, 29-member exact fixture math) |
| `CalradiaAI.Tests` (WPF) | `net8.0-windows` | **5** | 0 | Desktop offline unit/contract checks |
| **Total** | — | **231** | **0** | **100% passing (0 warnings, 0 errors)** |

### 5.3 Live Chromium Browser Verification (Synthetic V5 Fixture + Real Local `gamedata.json`)

> **Verification Boundary:** The live browser QA ran against the compiled `Release` `CalradiaAI.Web` server (`http://127.0.0.1:5187`) backed by the real local Bannerlord `v1.4.8.119303` `gamedata.json`, fed with synthetic V5 `source: "demo"` snapshots (matching the 29-member real-save composition and a follow-up `Partial` snapshot). **This does not replace manual user verification with a live running Bannerlord game client.**

Verified in actual headless Chromium (`BROWSER_HOST_FACTS` confirmed `visited_origins: http://127.0.0.1:5187`, `blocked_origins: none`):

1. **Zero Console & Page Errors:** `0` console errors and `0` uncaught page errors across all interactions and viewport transitions.
2. **Responsive Viewports (Zero Horizontal Overflow):**
   - Desktop `1440×900` (`scrollWidth <= innerWidth`)
   - Tablet `1024×768` (`scrollWidth <= innerWidth`)
   - Mobile `390×844` (`scrollWidth <= innerWidth`; verified 2×2 `.roster-tabs` grid and single-column analysis cards)
3. **All 4 Modal Tabs Verified:**
   - `Ordum 29` (9 rows, 29 total / 6 wounded), `Yaralılar 6` (5 wounded rows), `Esirler 4` (1 row, 4 prisoners strictly excluded from analysis), and `Analiz`.
   - Exact Turkish `Analiz` rendering verified: `Toplam Üye: 29`, `Savaşçı Birlik: 26`, `Kahraman: 3`, `Ağırlıklı Ort. Seviye: 4,62`, `Piyade 9 (%34,62)`, `Süvari 17 (%65,38)`, `Vlandiya 20 (%68,97)`, `Dağ Haydutları 7 (%24,14)`, `Aseray 1 (%3,45)`, `Kuzait 1 (%3,45)`, overlap notice, 3 runtime Heroes, `"Özel kompozisyon profili etkin değil."`, and legible stale banner (`"Veri güncel değil"`).
4. **Keyboard Accessibility:** Verified `ArrowLeft`/`ArrowRight` tab cycling and `Escape` modal dismissal returning focus to `#armyCardButton`.
5. **Live SignalR Refresh Without Page Reload:** While the modal stayed open on `Analiz`, posting a `Partial` V5 demo snapshot (`phase6-partial-qa`, `6/29` captured, `RosterCaptureIncomplete`) automatically refreshed `#rosterAnalysisWrap` via SignalR to `"Kısmi birlik verisi"`, `Toplam Üye: 6`, `Savaşçı Birlik: 5`, `Kahraman: 1`, `Ağırlıklı Ort. Seviye: 5,00`, `Vlandiya 6 (%100,00)`, and the Turkish `RosterCaptureIncomplete` diagnostic.

---

## 6. Files Changed & Created

### Created
- [`CalradiaAI.Web/Services/SharedGameDataRepositoryProvider.cs`](../CalradiaAI.Web/Services/SharedGameDataRepositoryProvider.cs)
- [`CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs`](../CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs)
- [`CalradiaAI.Web/Models/ArmyAnalysisModels.cs`](../CalradiaAI.Web/Models/ArmyAnalysisModels.cs)
- [`CalradiaAI.Web/Services/LiveArmyAnalysisService.cs`](../CalradiaAI.Web/Services/LiveArmyAnalysisService.cs)
- [`CalradiaAI.Intelligence.Tests/RuntimeHeroAnalyzerTests.cs`](../CalradiaAI.Intelligence.Tests/RuntimeHeroAnalyzerTests.cs)
- [`CalradiaAI.Web.Tests/LiveArmyAnalysisTests.cs`](../CalradiaAI.Web.Tests/LiveArmyAnalysisTests.cs)
- [`reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md`](PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md)

### Modified
- [`CalradiaAI.Intelligence/Models/PartyRosterEntry.cs`](../CalradiaAI.Intelligence/Models/PartyRosterEntry.cs)
- [`CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs`](../CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs)
- [`CalradiaAI.Intelligence.Tests/Program.cs`](../CalradiaAI.Intelligence.Tests/Program.cs)
- [`CalradiaAI.Web/CalradiaAI.Web.csproj`](../CalradiaAI.Web/CalradiaAI.Web.csproj)
- [`CalradiaAI.Web/Services/GameDataMetadataProvider.cs`](../CalradiaAI.Web/Services/GameDataMetadataProvider.cs)
- [`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs)
- [`CalradiaAI.Web/wwwroot/index.html`](../CalradiaAI.Web/wwwroot/index.html)
- [`CalradiaAI.Web/wwwroot/styles.css`](../CalradiaAI.Web/wwwroot/styles.css)
- [`CalradiaAI.Web/wwwroot/app.js`](../CalradiaAI.Web/wwwroot/app.js)
- [`CalradiaAI.Web.Tests/Program.cs`](../CalradiaAI.Web.Tests/Program.cs)
- [`CalradiaAI.Web.Tests/roster-viewer.test.cjs`](../CalradiaAI.Web.Tests/roster-viewer.test.cjs)
- [`CalradiaAI.Intelligence/README.md`](../CalradiaAI.Intelligence/README.md)
- [`CalradiaAI.Web/README.en.md`](../CalradiaAI.Web/README.en.md)
- [`README.md`](../README.md)
- [`ROADMAP.md`](../ROADMAP.md)

---

## 7. Known Limitations, Deferred Work & Pending Manual Verification

1. **Pending User Manual In-Game Verification (Required to Close Phase 6 `[x]`):**
   - Start `CalradiaAI.Web` (`dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release`), open `http://127.0.0.1:5187`, load an actual Mount & Blade II: Bannerlord `v1.4.8.119303` campaign save with the installed V5 `CalradiaAI.GameBridge`, open **Birlik Üyeleri → Analiz**, and confirm live headcounts, combat roles, weighted average tier, runtime Hero cultures, and prisoner exclusion match the in-game party screen.
2. **Deferred by Design (Out of Phase 6 Scope):**
   - Optional user-selectable composition profiles (currently `profile: null` by design; no default universal profile).
   - Live Ollama contextual AI advisor integration (**Phase 7**).
   - Static upgrade-tree / live XP readiness indicators (deferred until **Phase 8** verifies runtime XP/mount APIs).
   - Secondary documentation sync (`CalradiaAI.Contracts/README.md` and `docs/index.html`, scheduled before final release).

---

## 8. Suggested Manual Git Command (Not Executed)

```powershell
git add ROADMAP.md README.md CalradiaAI.Intelligence/README.md CalradiaAI.Web/README.en.md CalradiaAI.Intelligence/Models/PartyRosterEntry.cs CalradiaAI.Intelligence/Analysis/PartyCompositionAnalyzer.cs CalradiaAI.Intelligence.Tests/Program.cs CalradiaAI.Intelligence.Tests/RuntimeHeroAnalyzerTests.cs CalradiaAI.Web/CalradiaAI.Web.csproj CalradiaAI.Web/Program.cs CalradiaAI.Web/Models/ArmyAnalysisModels.cs CalradiaAI.Web/Services/GameDataMetadataProvider.cs CalradiaAI.Web/Services/SharedGameDataRepositoryProvider.cs CalradiaAI.Web/Services/LiveSnapshotRosterAdapter.cs CalradiaAI.Web/Services/LiveArmyAnalysisService.cs CalradiaAI.Web/wwwroot/index.html CalradiaAI.Web/wwwroot/styles.css CalradiaAI.Web/wwwroot/app.js CalradiaAI.Web.Tests/Program.cs CalradiaAI.Web.Tests/LiveArmyAnalysisTests.cs CalradiaAI.Web.Tests/roster-viewer.test.cjs reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md
git commit -m "feat(phase6): integrate live campaign intelligence analysis and Analiz tab"
```
