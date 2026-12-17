# CalradiaAI — Phase 7: Context-Aware Local AI Advisor Implementation Report

**Date:** `2026-12-17`  
**Milestone:** Phase 7 — Context-Aware Local AI Advisor  
**Repository:** `https://github.com/hzflora/calradia-ai` (`main` @ `e4d56e8abd87d3159f002c67ddc98ff9f3b41657`)  
**Target Environment:** Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · Local Ollama (`qwen3.5:9b`) · ASP.NET Core 10 (`net10.0`) · WPF (`.NET 8`, `net8.0-windows`) · `CalradiaAI.Advisor` (`net8.0`)  
**Status:** `[~]` Implemented, Release-built across all 14 projects (`0 warnings, 0 errors`), verified across all 8 automated test suites (**243 / 243 PASS**), and verified against real local Bannerlord `v1.4.8.119303` `gamedata.json` via live `POST /api/advisor/context` probes. **Live local Ollama (`qwen3.5:9b`) integration runs and manual WPF typed-question smoke tests remain pending** because Ollama is not installed/running on this execution machine (`http://127.0.0.1:11434` unreachable).

---

## 1. Mandatory Roadmap Preflight & Phase 6 Completion

Before modifying any application code, [`ROADMAP.md`](../ROADMAP.md) was updated:

1. **Repository Baseline Verified:** Confirmed clean `main` at `e4d56e8abd87d3159f002c67ddc98ff9f3b41657` (`feat(phase6): integrate live campaign intelligence analysis and Analiz tab`).
2. **Phase 6 Marked Completed (`[x]`):** Recorded the project owner's live Bannerlord `v1.4.8.119303` API verification (`schemaVersion: 5`, `source: gameBridge`, `dataFreshness: live`, `isDemo: false`, `isStale: false`, `isPartial: false`, `captureStatus: Complete`, `capturedTotalCount: 29`, `capturedWoundedCount: 0`, `analyzedMemberCount: 29`, `hasCaptureDiscrepancy: false`, `GameDataVersion: v1.4.8.119303`; totals `29` / combat `26` / Heroes `3` / resolved `29` / unresolved `0` / Infantry `9` / Cavalry `17` / weighted avg tier `4.62`; cultures Vlandia `20` `68.97%`, Mountain Bandits `7` `24.14%`, Aserai `1` `3.45%`, Khuzait `1` `3.45%`; Heroes `Geralt → vlandia`, `Bilgiç Arshul → khuzait`, `Baharat Tüccarı Janab → aserai`), explicitly preserving that this live snapshot had `0` wounded members while Phase 6 synthetic regression tests separately cover wounded-member inclusion.
3. **Phase 7 Activated:** Set `Current Active Phase` to **Phase 7 — Context-Aware Local AI Advisor** and `Next Planned Phase` to **Phase 8 — Strategic Campaign Context Expansion**.

---

## 2. Architectural Decision & Data Flow

To share typed context DTOs and bounded prompt formatting between `CalradiaAI.Web` (`net10.0`) and `CalradiaAI` (`net8.0-windows`) without creating circular dependencies or a second Ollama HTTP client, Phase 7 introduces a data-neutral **`CalradiaAI.Advisor`** (`net8.0`) library with **zero project references** and **zero external NuGet packages**.

```mermaid
flowchart LR
  BL["Bannerlord v1.4.8.119303"] -->|"POST /api/snapshots (V5)"| Store["SnapshotStore"]
  GD["Local gamedata.json"] -->|"Loaded Once (LoadCount=1)"| Repo["SharedGameDataRepositoryProvider (Singleton ITroopRepository)"]
  Store -->|"Single Captured DashboardState"| CtxSvc["AdvisorContextService"]
  Repo --> Meta["GameDataMetadataProvider"]
  Repo --> Analysis["LiveArmyAnalysisService"]
  Repo --> StaticRet["StaticGameDataRetriever + UpgradeTreeService"]
  Meta --> CtxSvc
  Analysis --> CtxSvc
  StaticRet --> CtxSvc
  WPF["WPF Typed Question (ContextCheck=true)"] -->|"POST 127.0.0.1:5187/api/advisor/context"| CtxSvc
  CtxSvc -->|"AdvisorContextEnvelope (no-store)"| WPF
  WPF -->|"AdvisorPromptBuilder (CalradiaAI.Advisor)"| OllamaClient["Existing OllamaAdvisor (Single HTTP Client)"]
  OllamaClient -->|"POST 127.0.0.1:11434/api/chat (think:false)"| Ollama["Local Ollama qwen3.5:9b"]
```

### Preserved Invariants
- **Single Ollama Transport:** `CalradiaAI.Web` never calls Ollama; the existing `OllamaAdvisor` in `CalradiaAI` remains the sole Ollama HTTP client (`http://127.0.0.1:11434`, `UseProxy = false`, `AllowAutoRedirect = false`, `/api/tags`, `/api/chat`, `think: false`, `stream: false`, configurable `keep_alive`, `temperature`, `num_predict`, timeout, cancellation).
- **Single Shared `ITroopRepository`:** `SharedGameDataRepositoryProvider` loads `gamedata.json` at most once (`LoadCount == 1`) and is shared identically by `GameDataMetadataProvider`, `LiveArmyAnalysisService`, and `StaticGameDataRetriever` (verified via `ReferenceEquals` in `AdvisorContextTests`).
- **Single-Snapshot Atomicity:** `AdvisorContextService` captures **one** `DashboardState` + `TimeProvider.GetUtcNow()` and passes that captured state into `ILiveArmyAnalysisService.GetArmyAnalysis(state)` so campaign summary, army analysis, runtime Heroes, and prisoners always reflect the exact same snapshot/session.
- **Voice Scope Boundary:** F8 push-to-talk (`RecordAndAskCoreAsync`) explicitly calls `AskAndSpeakAsync(..., useCampaignContext: false, token)` and remains unchanged until Phase 9.
- **Untouched Subsystems:** `CalradiaAI.Contracts`, `CalradiaAI.GameBridge`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `docs/`, and installed Bannerlord files were not modified.

---

## 3. Targeted Static GameData & `UpgradeTreeService` Retrieval

[`CalradiaAI.Web/Services/StaticGameDataRetriever.cs`](../CalradiaAI.Web/Services/StaticGameDataRetriever.cs) performs bounded, deterministic, question-relevant retrieval over the shared `ITroopRepository` and `UpgradeTreeService`:

- **Bounded Matching (Cap: 5 troops):**
  1. Pass 1 checks exact case-sensitive canonical `StringId` tokens (e.g., `vlandian_vanguard`, `vlandian_recruit`).
  2. Pass 2 scans a pre-indexed Turkish (`tr-TR`) + English normalized phrase table ordered longest-first, supporting word boundaries and Turkish apostrophe/agglutinative suffixes on multi-word names.
- **Honest Ambiguity Preservation:** If multiple active non-obsolete troops share the same localized name (e.g., two active troops named `"Muhafız"`), none is arbitrarily selected; all candidates (capped at 5) are emitted under `ambiguousMatches` so the advisor explicitly informs the user.
- **Upgrade Tree Retrieval:** When Turkish/English upgrade intent is detected (`yükselt`, `terfi`, `geliştir`, `dönüş`, `ağaç`, `upgrade`, `horse`, `war_horse`, etc.), `UpgradeTreeService.GetDirectUpgrades`, `GetReachableTroops`, and `FindShortestPath` (when 2+ troops are matched) supply real branches and static item-category requirements (`horse` vs `war_horse` kept strictly distinct).
- **Real Local `v1.4.8.119303` `gamedata.json` Live API Probe Verification:**
  - `"Vlandiya Öncüsü hangi birliklere yükseltilebilir?"` → matched `vlandian_vanguard` (`Vlandiya Öncüsü`, `Süvari`, `T5`, `InRoster=True(10)`), `Direct=[]`, `Reachable=0` (terminal tier in regular branch).
  - `"vlandian_recruit hangi birliklere yükseltilebilir?"` → matched `Acemi Vlandiya Askeri` (`Piyade`, `T1`), `Direct=[Vlandiya Arbaletçisi (T2); Vlandiya Piyadesi (T2)]`, `Reachable=7`.
  - `"vlandian_squire hangi birliklere yükseltilebilir?"` → matched `Vlandiya Yaveri` (`Süvari`, `T2`), `Direct=[Vlandiya Kahramanı (T3, req=war_horse)]`, `Reachable=4`.
  - `"vlandian_light_cavalry hangi birliklere yükseltilebilir?"` → matched `Vlandiya Hafif Süvarisi` (`Süvari`, `T3`), `Direct=[Vlandiya Süvarisi (T4, req=war_horse)]`, `Reachable=2`.

---

## 4. Sample API Request & Response (`POST /api/advisor/context`)

### Request
```http
POST http://127.0.0.1:5187/api/advisor/context
Content-Type: application/json; charset=utf-8
```
```json
{
  "question": "Vlandiya Öncüsü hangi birliklere yükseltilebilir?"
}
```

### Representative Response (`Cache-Control: no-store`, abbreviated for readability)
```json
{
  "contractVersion": 1,
  "generatedAtUtc": "2026-12-17T16:00:00Z",
  "campaign": {
    "hasActiveCampaign": true,
    "schemaVersion": 5,
    "sessionId": "p7-live-29",
    "gameState": "campaign",
    "source": "gameBridge",
    "playerName": "Geralt",
    "clanName": "of Rivia",
    "playerCulture": "Vlandiya",
    "gold": 1500000000,
    "parentTroopCount": 29,
    "snapshotAgeSeconds": 0.0,
    "connectionStatus": "connected",
    "dataFreshness": "live",
    "isDemo": false,
    "isStale": false,
    "isPartial": false,
    "statusMessageTr": "Canlı ve güncel kampanya verisi."
  },
  "armyAnalysis": {
    "availability": "available",
    "captureStatus": "Complete",
    "capturedTotalCount": 29,
    "capturedWoundedCount": 0,
    "totalReportedMembers": 29,
    "combatTroopCount": 26,
    "heroCount": 3,
    "weightedAverageCombatTier": 4.62,
    "roleDistribution": [
      { "role": "Cavalry", "roleLabelTr": "Süvari", "count": 17, "percentage": 65.38 },
      { "role": "Infantry", "roleLabelTr": "Piyade", "count": 9, "percentage": 34.62 }
    ],
    "cultureDistribution": [
      { "cultureId": "vlandia", "displayNameTr": "Vlandiya", "totalResolvedCount": 20, "combatTroopCount": 19, "percentageOfResolvedMembers": 68.97 },
      { "cultureId": "mountain_bandits", "displayNameTr": "Dağ Haydutları", "totalResolvedCount": 7, "combatTroopCount": 7, "percentageOfResolvedMembers": 24.14 },
      { "cultureId": "aserai", "displayNameTr": "Aseray", "totalResolvedCount": 1, "combatTroopCount": 0, "percentageOfResolvedMembers": 3.45 },
      { "cultureId": "khuzait", "displayNameTr": "Kuzait", "totalResolvedCount": 1, "combatTroopCount": 0, "percentageOfResolvedMembers": 3.45 }
    ]
  },
  "heroes": {
    "availability": "available",
    "totalHeroCount": 3,
    "entries": [
      { "stringId": "main_hero", "displayName": "Geralt", "cultureId": "vlandia", "cultureDisplayNameTr": "Vlandiya", "isCultureUnknownOrMissing": false, "count": 1, "woundedCount": 0 },
      { "stringId": "CharacterObject_3766", "displayName": "Baharat Tüccarı Janab", "cultureId": "aserai", "cultureDisplayNameTr": "Aseray", "isCultureUnknownOrMissing": false, "count": 1, "woundedCount": 0 },
      { "stringId": "CharacterObject_2931", "displayName": "Bilgiç Arshul", "cultureId": "khuzait", "cultureDisplayNameTr": "Kuzait", "isCultureUnknownOrMissing": false, "count": 1, "woundedCount": 0 }
    ]
  },
  "prisoners": {
    "availability": "available",
    "captureStatus": "Complete",
    "capturedTotalCount": 4,
    "distinctPrisonerTypeCount": 1,
    "heroPrisoners": []
  },
  "gameData": {
    "isAvailable": true,
    "gameDataVersion": "v1.4.8.119303",
    "hasUpgradeIntent": true,
    "hasAmbiguousMatches": false,
    "matchedTroops": [
      {
        "stringId": "vlandian_vanguard",
        "localizedName": "Vlandiya Öncüsü",
        "roleLabelTr": "Süvari",
        "cultureDisplayNameTr": "Vlandiya",
        "derivedBaseTier": 5,
        "isInPlayerRegularRoster": true,
        "playerRosterCount": 10,
        "playerRosterWoundedCount": 0
      }
    ],
    "upgradeTrees": [
      {
        "sourceStringId": "vlandian_vanguard",
        "sourceName": "Vlandiya Öncüsü",
        "directUpgrades": [],
        "reachableTroopCount": 0
      }
    ],
    "staticBoundaryNoticeTr": "Statik GameData XML tanımlarını ve yükseltme yollarını gösterir; canlı asker XP'si, envanterdeki at/eşya miktarı ve anlık yükseltme hazırlığını kanıtlamaz."
  },
  "diagnostics": [],
  "isTruncated": false,
  "truncationNotes": []
}
```

---

## 5. Prompt Structure, Size Limits & Conversation History

- **Six Isolated Data Sections inside `[VERI_BASLANGIC]` / `[VERI_BITIS]`:**
  1. `1) CANLI KAMPANYA DURUMU` (freshness, demo/stale/partial flags, session, timestamps, age, player/clan/gold/troopCount)
  2. `2) DETERMINISTIK ORDU ANALIZI` (regular members only; combat roles, tiers, weighted avg tier, cultures, overlapping capabilities)
  3. `3) CALISMA ZAMANI KAHRAMANLAR` (runtime names, authoritative runtime cultures, zero static fallback)
  4. `4) ESIRLER (DUZENLI ORDUDAN TAMAMEN AYRI)` (separate counts & Hero prisoners)
  5. `5) STATIK GAMEDATA & YUKSELTME BILGISI` (bounded matched troops, ambiguous candidates, upgrade trees, explicit static-vs-runtime notice)
  6. `6) EKSIK / BILINMEYEN BILGILER & TANILAR` (explicit uncaptured-field list: XP, live upgrade readiness, inventory horses, Hero skills/equipment, diplomacy, wars, food, morale)
- **Trust & Injection Containment:** Every dynamic string is sanitized via `AdvisorPromptBuilder.SanitizeDataValue` (control chars/newlines collapsed to single spaces, `[`/`]` → `(`/`)`, wrapped in quotes). Untrusted user questions are **never** injected into the system prompt.
- **Deterministic Character Budget (`AdvisorPromptOptions`):** `MaxContextCharacters = 4500`, `MaxStaticTroopRecords = 5`, `MaxHeroEntries = 10`, `MaxPrisonerHeroEntries = 8`, `MaxUpgradeBranches = 6`, `MaxDiagnostics = 8`. Exceeding the budget preserves campaign status/freshness headers, sets `IsTruncated = true`, and appends an explicit Turkish truncation notice inside the data block.
- **Session-Partitioned History (`OllamaAdvisor`):** Rolling 4-turn history is kept within the same `SessionPartitionKey` (`campaign:<source>:<sessionId>`). Changing campaign session, losing active campaign (`no-campaign`), disabling context, or falling back to generic mode (`generic`) automatically clears `_history` so stale or cross-campaign facts cannot leak.

---

## 6. WPF Typed-Question UI & Fallback Changes

- Added `ContextCheck` (`Canlı kampanya bağlamını kullan`, default checked) in a responsive `WrapPanel` in [`CalradiaAI/MainWindow.xaml`](../CalradiaAI/MainWindow.xaml).
- Added compact `ContextStatus` line displaying Turkish labels from `AdvisorContextStatusResolver`:
  - Green (`Live`) **only** for fresh live `gameBridge` campaign context with GameData ready.
  - Amber (`Warning`) for stale (`Son bilinen kampanya verisi kullanılıyor; veri güncel değil.`), partial (`Kısmi birlik verisi kullanılıyor.`), demo (`Demo verisi kullanılıyor.`), missing GameData (`Yerel GameData kullanılamıyor.`), or unreachable Web fallback (`Web paneline bağlanılamadı; genel yanıt hazırlanıyor.`).
  - Neutral for disabled (`Kampanya bağlamı kapalı.`), no-campaign static GameData (`Aktif kampanya yok; statik oyun bilgisi kullanılabilir.`), or F8 voice questions (`Sesli soru genel modda yanıtlanıyor (Faz 7).`).
- `AdvisorContextClient` targets strictly `http://127.0.0.1:5187/api/advisor/context` (`UseProxy = false`, `AllowAutoRedirect = false`, 2.5 s bounded timeout), propagates caller cancellation, and degrades gracefully on offline Web/timeout/HTTP errors/malformed JSON without crashing WPF or reusing old context.

---

## 7. Build & Automated Test Verification

### Release Builds (All 14 Projects — `0 Warnings, 0 Errors`)
- `CalradiaAI.Advisor` (`net8.0`), `CalradiaAI.Advisor.Tests` (`net10.0`)
- `CalradiaAI.Web` (`net10.0`), `CalradiaAI.Web.Tests` (`net10.0`)
- `CalradiaAI` (`net8.0-windows`), `CalradiaAI.Tests` (`net8.0-windows`)
- `CalradiaAI.Contracts` (`netstandard2.0`), `CalradiaAI.Contracts.Tests` (`net10.0`)
- `CalradiaAI.GameBridge` (`netstandard2.0`, against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`), `CalradiaAI.GameBridge.Tests` (`net10.0`)
- `CalradiaAI.GameData` (`net8.0`), `CalradiaAI.GameData.Tests` (`net10.0`)
- `CalradiaAI.Intelligence` (`net8.0`), `CalradiaAI.Intelligence.Tests` (`net10.0`)

### Automated Test Matrix (**243 / 243 PASS**)

| Suite | Target | Passed | Failed | Phase 7 Coverage |
|---|---|---:|---:|---|
| `CalradiaAI.Advisor.Tests` | `net10.0` | **9** | 0 | DTO JSON round-trip, deterministic 6-section prompt, character-budget truncation, stale/partial/demo/no-campaign/no-GameData markers, prompt-injection escaping, user-question exclusion, session partition keys, ambiguous/unknown static matches, Turkish status resolver |
| `CalradiaAI.Web.Tests` (C#) | `net10.0` | **15** | 0 | Shared singleton `ITroopRepository` across metadata/analysis/retriever (`LoadCount == 1`), `POST /api/advisor/context` validation & size limits (`400`/`413`/`403`/`no-store`), single-snapshot consistency, V1/empty/Unavailable/Live 29-member/Stale/Demo+Partial/missing-GameData states, branching upgrades (`horse` vs `war_horse`), shortest path, ambiguity preservation, unknown & unrelated queries |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **36** | 0 | Dashboard modal & `Analiz` tab regression |
| `CalradiaAI.Tests` (WPF) | `net8.0-windows` | **7** | 0 | All 5 existing desktop checks + `AdvisorContextClient` (loopback, no-proxy, no-redirect, success, offline, HTTP 500, malformed JSON, timeout, cancellation) + `OllamaAdvisor` (context prompt, screenshot bytes, session A → B history clearing, generic/voice-path isolation, `think: false`) |
| `CalradiaAI.Contracts.Tests` | `net10.0` | **50** | 0 | V1–V5 schema compatibility |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **80** | 0 | Logger, collectors, Hero identity/culture, loopback HTTP publisher |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19** | 0 | Synthetic + read-only live `v1.4.8.119303` XML & upgrade-tree tests |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **27** | 0 | Deterministic composition & runtime Hero tests |
| **Total** | — | **243** | **0** | **100% passing (0 warnings, 0 errors)** |

---

## 8. Local Ollama Integration & Manual Verification Status

### Blocker Observed During Agent Execution
- Probed `http://127.0.0.1:11434/api/tags`, `Get-Command ollama`, and `%LOCALAPPDATA%\Programs\Ollama\ollama.exe`: **Ollama is not installed or running in this execution environment.**
- Per Phase 7 truthfulness rules, **live `qwen3.5:9b` integration verification is NOT claimed as completed**, and Phase 7 remains **`[~]`** in [`ROADMAP.md`](../ROADMAP.md).
- An automated local harness (`--advisor-local`) has been added to [`CalradiaAI.Tests/Program.cs`](../CalradiaAI.Tests/Program.cs) to run Scenarios A–F directly against `http://127.0.0.1:5187` and `http://127.0.0.1:11434` (`qwen3.5:9b`) once Ollama is started.

### Manual Smoke Test Checklist for the Project Owner (No Bannerlord / GameBridge Reinstall Needed)
1. Start `CalradiaAI.Web` in Release: `dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release`.
2. Start local Ollama with `qwen3.5:9b` (`ollama pull qwen3.5:9b` if needed).
3. Launch Mount & Blade II: Bannerlord `v1.4.8.119303` with the existing V5 `CalradiaAI.GameBridge` enabled and load your campaign.
4. Optional automated Ollama probe (Scenarios A–F): `dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll --advisor-local`.
5. Launch the WPF assistant (`.\CalradiaAI\bin\Release\net8.0-windows\CalradiaAI.exe`) with `Canlı kampanya bağlamını kullan` enabled.
6. Ask typed questions and verify grounded concise Turkish answers:
   - `Ordumun mevcut kompozisyonu nasıl?` (29 total, 26 combat, 3 Heroes, 9 Infantry, 17 Cavalry)
   - `Geralt'ın kültürü ne?` (Vlandiya — never static Batanya)
   - `Ordumda hangi kültürler var?` (Vlandiya 20, Dağ Haydutları 7, Aseray 1, Kuzait 1)
   - `Vlandiya Öncüsü hangi birliklere yükseltilebilir?` (no live XP/inventory claim; accurately reflects static `UpgradeTreeService`)
7. Stop `CalradiaAI.Web`, ask a general Bannerlord question, and confirm amber fallback status (`Web paneline bağlanılamadı; genel yanıt hazırlanıyor.`) + generic local Ollama answer without old campaign numbers.
8. Restart `CalradiaAI.Web`, let a snapshot age > 10 s (or post a Partial demo snapshot), and confirm stale/partial warning status and honest model phrasing (`son bilinen veri` / `kısmi`).
9. Uncheck `Canlı kampanya bağlamını kullan` and confirm `Kampanya bağlamı kapalı.` + generic behavior.
10. Verify `F8` voice Q&A remains unchanged (context-independent in Phase 7).

---

## 9. Files Added & Modified

### Created
- [`CalradiaAI.Advisor/CalradiaAI.Advisor.csproj`](../CalradiaAI.Advisor/CalradiaAI.Advisor.csproj)
- [`CalradiaAI.Advisor/Models/AdvisorContextModels.cs`](../CalradiaAI.Advisor/Models/AdvisorContextModels.cs)
- [`CalradiaAI.Advisor/Serialization/AdvisorJsonSerializer.cs`](../CalradiaAI.Advisor/Serialization/AdvisorJsonSerializer.cs)
- [`CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs`](../CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs)
- [`CalradiaAI.Advisor/README.md`](../CalradiaAI.Advisor/README.md)
- [`CalradiaAI.Advisor.Tests/CalradiaAI.Advisor.Tests.csproj`](../CalradiaAI.Advisor.Tests/CalradiaAI.Advisor.Tests.csproj)
- [`CalradiaAI.Advisor.Tests/Program.cs`](../CalradiaAI.Advisor.Tests/Program.cs)
- [`CalradiaAI.Web/Services/StaticGameDataRetriever.cs`](../CalradiaAI.Web/Services/StaticGameDataRetriever.cs)
- [`CalradiaAI.Web/Services/AdvisorContextService.cs`](../CalradiaAI.Web/Services/AdvisorContextService.cs)
- [`CalradiaAI.Web.Tests/AdvisorContextTests.cs`](../CalradiaAI.Web.Tests/AdvisorContextTests.cs)
- [`CalradiaAI/Services/AdvisorContextClient.cs`](../CalradiaAI/Services/AdvisorContextClient.cs)
- [`CalradiaAI/README.md`](../CalradiaAI/README.md)
- [`reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`](PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md)

### Modified
- [`CalradiaAI.Web/CalradiaAI.Web.csproj`](../CalradiaAI.Web/CalradiaAI.Web.csproj)
- [`CalradiaAI.Web/Services/LiveArmyAnalysisService.cs`](../CalradiaAI.Web/Services/LiveArmyAnalysisService.cs)
- [`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs)
- [`CalradiaAI.Web/README.en.md`](../CalradiaAI.Web/README.en.md)
- [`CalradiaAI.Web.Tests/Program.cs`](../CalradiaAI.Web.Tests/Program.cs)
- [`CalradiaAI/CalradiaAI.csproj`](../CalradiaAI/CalradiaAI.csproj)
- [`CalradiaAI/Services/OllamaAdvisor.cs`](../CalradiaAI/Services/OllamaAdvisor.cs)
- [`CalradiaAI/MainWindow.xaml`](../CalradiaAI/MainWindow.xaml)
- [`CalradiaAI/MainWindow.xaml.cs`](../CalradiaAI/MainWindow.xaml.cs)
- [`CalradiaAI.Tests/Program.cs`](../CalradiaAI.Tests/Program.cs)
- [`README.md`](../README.md)
- [`ROADMAP.md`](../ROADMAP.md)

---

## 10. Known Limitations & Deferred Work

- **Live Ollama (`qwen3.5:9b`) Non-Determinism & Pending Verification:** Output grounding is bounded by prompt instructions and 9B reasoning capacity; live execution awaits an environment with Ollama running `qwen3.5:9b`.
- **Static vs. Runtime Upgrade Readiness:** Static `UpgradeTreeService` paths and `horse`/`war_horse` categories do not prove live XP or inventory readiness (deferred to Phase 8 API audit).
- **F8 Voice Context:** Intentionally deferred to Phase 9 so voice interaction stays stable during Phase 7.
- **No Web Chat Surface:** Ollama remains exclusively in WPF to prevent duplicate LLM transports.

---

## 11. Suggested Manual Git Staging & Commit Command (Not Executed)

```powershell
git add ROADMAP.md README.md CalradiaAI.Advisor/ CalradiaAI.Advisor.Tests/ CalradiaAI.Web/CalradiaAI.Web.csproj CalradiaAI.Web/Program.cs CalradiaAI.Web/README.en.md CalradiaAI.Web/Services/LiveArmyAnalysisService.cs CalradiaAI.Web/Services/StaticGameDataRetriever.cs CalradiaAI.Web/Services/AdvisorContextService.cs CalradiaAI.Web.Tests/Program.cs CalradiaAI.Web.Tests/AdvisorContextTests.cs CalradiaAI/CalradiaAI.csproj CalradiaAI/README.md CalradiaAI/Services/AdvisorContextClient.cs CalradiaAI/Services/OllamaAdvisor.cs CalradiaAI/MainWindow.xaml CalradiaAI/MainWindow.xaml.cs CalradiaAI.Tests/Program.cs reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md
git commit -m "feat(phase7): add CalradiaAI.Advisor, /api/advisor/context, and WPF typed-question context integration"
```
