# CalradiaAI — Phase 7: Context-Aware Local AI Advisor Implementation Report

**Date:** `2026-12-19`  
**Milestone:** Phase 7 — Context-Aware Local AI Advisor *(including Response-Quality Refinement and Speech/TTS/Culture-GameData Pass)*  
**Repository:** `https://github.com/hzflora/calradia-ai` (`main` @ `7e92410f087ab014ea35eb7d2713f98d695caff1`)  
**Target Environment:** Windows 11 · Ryzen 7 7800X3D · RTX 4070 SUPER 12 GB · 32 GB RAM · Mount & Blade II: Bannerlord `v1.4.8.119303` · Local Ollama (`qwen3.5:9b`) · `whisper.cpp 1.9.2` (CPU-only DLLs) · ASP.NET Core 10 (`net10.0`) · WPF (`.NET 8`, `net8.0-windows`) · `CalradiaAI.Advisor` (`net8.0`)  
**Status:** `[~]` Implemented, refined, Release-built across all affected projects (`0 warnings, 0 errors`), verified across all 8 automated test suites (**251 / 251 PASS**), verified against real local Bannerlord `v1.4.8.119303` `gamedata.json` for culture-level & exact-StringId API queries, and re-verified live against local Ollama (`qwen3.5:9b`, `num_predict=320`, `think: false`) across all six A–F scenarios with Bannerlord closed (`done_reason=stop`, `truncated=False`). **User-side Whisper WAV benchmarks, manual WPF smoke tests, Piper spoken check, and simultaneous Bannerlord + Ollama GPU stability remain pending** before marking Phase 7 `[x]`.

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

### Automated Test Matrix (**251 / 251 PASS**)

| Suite | Target | Passed | Failed | Phase 7 & Quality-Pass Coverage |
|---|---|---:|---:|---|
| `CalradiaAI.Advisor.Tests` | `net10.0` | **13** | 0 | DTO JSON round-trip, deterministic 6-section prompt, character-budget truncation, stale/partial/demo/no-campaign/no-GameData markers, prompt-injection escaping, user-question exclusion, session partition keys, ambiguous/unknown static matches, Turkish status resolver, 29-active vs. 26-combat culture denominators, structured army-composition labels, neutral absent-static-upgrade wording & `horse` vs. `war_horse`, **culture-level `KulturEslesmesi` & non-single-path guardrail** |
| `CalradiaAI.Web.Tests` (C#) | `net10.0` | **15** | 0 | Shared singleton `ITroopRepository` (`LoadCount == 1`), `POST /api/advisor/context` validation & limits, single-snapshot atomicity, exact 29-active vs. 26-combat culture percentages, **exact `mountain_bandits_raider` StringId masking (no `steppe_bandits_chief` false positive)**, **culture-level `Dağ Haydutları` / `Dağ Haydutu` retrieval prioritizing live roster troops & excluding obsolete**, V1/empty/Unavailable/Live/Stale/Demo+Partial/missing-GameData states, branching upgrades, shortest path, ambiguity preservation |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **36** | 0 | Dashboard modal & `Analiz` tab regression |
| `CalradiaAI.Tests` (WPF) | `net8.0-windows` | **11** | 0 | 5 baseline checks + `AdvisorContextClient` + `OllamaAdvisor` + `num_predict=320` & `done_reason` truncation + **`SpeechTextFormatter` (Piper Markdown cleanup)** + **Whisper CLI arg builder, CPU `-ng` default, VAD fallback, SHA256 integrity, backend DLL detection & Turkish WER/CER** + **PCM audio diagnostics (RMS/peak/clipping), WinMM mic catalog (`MicDeviceNumber=0`), optional F8 transcription review (`useCampaignContext=false`) & WAV sample export** |
| `CalradiaAI.Contracts.Tests` | `net10.0` | **50** | 0 | V1–V5 schema compatibility |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **80** | 0 | Logger, collectors, Hero identity/culture, loopback HTTP publisher |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19** | 0 | Synthetic + read-only live `v1.4.8.119303` XML & upgrade-tree tests |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **27** | 0 | Deterministic composition & runtime Hero tests |
| **Total** | — | **251** | **0** | **100% passing (0 warnings, 0 errors)** |

---

## 8. Phase 7 Quality Refinement & Live Local Ollama (`qwen3.5:9b`) Verification

### 8.1 Initial Real-Model Run Findings (Baseline `f846915`, `num_predict = 220`, Bannerlord Closed)

On the project owner's Windows machine with local `qwen3.5:9b`, all six A–F scenarios returned HTTP 200 but revealed three quality defects:

| Scenario | Question | Baseline Duration | Baseline Finding |
|---|---|---:|---|
| **A** | `Ordumun mevcut kompozisyonu nasıl?` | 3.34 s | Truncated mid-culture-distribution at the 220-token limit |
| **B** | `Geralt'ın kültürü ne?` | 4.70 s | Correct (`Vlandia`) |
| **C** | `Ordumda hangi kültürler var?` | 6.41 s | Denominator inconsistency & omitted Heroes from main distribution due to overloaded prompt line (`KulturDagilimi(Payda=29): Vlandiya=20 (%68.97, Savasci=19)`) |
| **D** | `Vlandiya Öncüsü hangi birliklere yükseltilebilir?` | 6.58 s | Static path broadly right, but wording implied final-tier / overstated live ineligibility because prompt text said `(son kademe veya yukseltme hedefi yok)` |
| **E** | `Şu anda kaç askerim var?` (Stale) | 5.14 s | Correctly flagged data as stale |
| **F** | Generic question without campaign context | 4.83 s | Generic answer succeeded |

### 8.2 Refinement Changes Made
1. **Population & Denominator Separation ([`AdvisorPromptBuilder.cs`](../CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs)):** Replaced the single overloaded culture line with two explicitly denominated lines (`AktifUyeKulturDagilimi(KahramanlarDahil_EsirlerHaric, Payda=29)` and `SavasciBirlikKulturDagilimi(KahramanlarHaric_EsirlerHaric, Payda=26)`), explicitly labeled active vs. combat vs. Hero vs. prisoner groups, and mandated default all-member culture reporting (excluding prisoners) unless the user specifically asks for combat troops only.
2. **Output Token Budget & Explicit Truncation Detection ([`LocalSettings.cs`](../CalradiaAI/Services/LocalSettings.cs), [`settings.example.json`](../CalradiaAI/settings.example.json), [`OllamaAdvisor.cs`](../CalradiaAI/Services/OllamaAdvisor.cs)):** Raised default `OllamaMaxOutputTokens` from `220` to **`320`** (clamped safely `16..4096`), tightened army composition prompt structure to 6–7 concise lines, and added `done_reason == "length"` inspection in `OllamaAdvisor` (appending `[Not: Yanıt çıktı uzunluk sınırına ulaştığı için kesildi.]` only when Ollama actually reports `done_reason: "length"`, never inventing a completion status when omitted). *(Note: if a local gitignored `CalradiaAI/settings.json` explicitly sets `OllamaMaxOutputTokens: 220`, update or remove that local override to use `320`.)*
3. **Neutral Static-vs-Live Upgrade Wording ([`AdvisorPromptBuilder.cs`](../CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs)):** Removed `(son kademe veya yukseltme hedefi yok)` and replaced it with `"Mevcut statik oyun verilerinde bu birlik için tanımlı bir yükseltme yolu bulunamadı."` + `CanliYukseltmeUygunlugu=Bilinmiyor`, keeping `horse` vs. `war_horse` distinct.
4. **High-Salience Stale/Demo/Partial Header Warnings:** Elevated `ÖNCELİKLİ TAZELİK VE KAYNAK KURALI` to the top of the system prompt and added explicit `UYARI_GUNCEL_DEGIL=EVET`, `UYARI_DEMO=EVET`, and `UYARI_KISMI=EVET` markers at the top of Section 1 after an intermediate refinement run showed Scenario E omitting the stale caveat when buried at the bottom.

### 8.3 Post-Refinement Live Local Ollama (`qwen3.5:9b`) Results (Bannerlord Closed)

Executed against live `CalradiaAI.Web` (`Release`, loaded real local `v1.4.8.119303` `gamedata.json`, seeded with the verified 29-member V5 fixture + 4 separate prisoners) → `AdvisorContextClient` → `OllamaAdvisor` (`qwen3.5:9b`, `num_predict=320`, `temp=0.3`, `think: false`):

| Scenario | Duration | `done_reason` | `truncated` | Observed Result |
|---|---:|---|---|---|
| **A** (`Ordumun mevcut kompozisyonu nasıl?`) | 5.93 s | `stop` | `False` | Complete 6-line summary: 29 active (3 Heroes incl., 4 prisoners excl.), 26 combat, 3 Heroes w/ runtime cultures, 65.38% Cavalry / 34.62% Infantry, T5/T4/T3 + avg 4.62, all 4 cultures on active-member denominator *(model rounded percentages to `%69 / %24 / %4` in summary form)* |
| **B** (`Geralt'ın kültürü ne?`) | 4.37 s | `stop` | `False` | `Geralt'ın çalışma zamanı kültürü Vlandiya'dır.` |
| **C** (`Ordumda hangi kültürler var?`) | 5.50 s | `stop` | `False` | Exact all-member breakdown (denominator `29`, Heroes included, prisoners excluded): `Vlandiya: 20 (%68.97)`, `Dağ Haydutları: 7 (%24.14)`, `Aseray: 1 (%3.45)`, `Kuzait: 1 (%3.45)` |
| **D** (`Vlandiya Öncüsü hangi birliklere yükseltilebilir?`) | 6.00 s | `stop` | `False` | Used exact neutral wording (`Mevcut statik oyun verilerinde "Vlandiya Öncüsü" için tanımlı bir yükseltme yolu bulunamadı.`) and clearly distinguished unavailable live XP/mount/equipment conditions without claiming final-tier or live eligibility |
| **E** (`Şu anda kaç askerim var?` · Stale 45 s) | 5.12 s | `stop` | `False` | First sentence explicitly stated: `Veriler güncel değil; 45 saniye önce yakalanan son bilinen değerlerdir.` + separated 29 active (esirler hariç), 26 combat, 3 Heroes |
| **F** (Generic siege question, no context) | 4.12 s | `stop` | `False` | Clean generic Bannerlord siege advice with zero old campaign data |

### 8.4 Speech Recognition, Piper TTS Cleanup & Culture-Aware GameData Refinement (`2026-12-19`, Baseline `7e92410`)

1. **Speech Recognition Infrastructure & Local Benchmark Harness:**
   - Verified installed baseline `CalradiaAI/models/ggml-small.bin` (`487,601,967` B, SHA256 `1BE3A9B2063867B937E64E2EC7483364A79917E157FA98C5D94B5C1FFFEA987B`) and verified installed `whisper.cpp 1.9.2` DLLs are CPU-only (`ggml-cpu-*.dll`, zero CUDA/Vulkan DLLs). CPU-only (`-ng`, 6 threads, `-l tr`) remains the safe default.
   - Added pinned opt-in `-IncludeLargeV3Turbo` downloader in [`CalradiaAI/download-models.ps1`](../CalradiaAI/download-models.ps1) targeting `0b364b566045a405be7225ee1e415a073e04da77/ggml-large-v3-turbo-q5_0.bin` (`574,041,195` B, SHA256 `394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2`) with atomic size + SHA256 verification.
   - Added [`CalradiaAI/Services/SpeechBenchmark.cs`](../CalradiaAI/Services/SpeechBenchmark.cs) (`SpeechMetrics` Turkish-preserving WER/CER, `SpeechBenchmarkRunner`), `--speech-benchmark` CLI mode in [`CalradiaAI.Tests/Program.cs`](../CalradiaAI.Tests/Program.cs), and [`CalradiaAI/benchmark-speech.ps1`](../CalradiaAI/benchmark-speech.ps1). **Real-voice WAV benchmark comparison (`small` vs. `large-v3-turbo-q5_0`, prompt/no-prompt, VAD) has NOT been run yet** because no user microphone WAV recordings or downloaded candidate binary exist in this environment.
   - Extended [`PcmSpeechDetector.cs`](../CalradiaAI/Services/PcmSpeechDetector.cs) with duration, sample count, RMS (dBFS), peak %, clipping count/%, silence flag, device info, and STT duration (never logging raw audio or transcripts), and added [`MicrophoneCatalog.cs`](../CalradiaAI/Services/MicrophoneCatalog.cs) (WinMM P/Invoke, compatible with NAudio 2.2.1, preserving `MicDeviceNumber = 0` = `ATK N9 PRO dongle`).
   - Added optional F8 transcription review ([`VoiceTranscriptionReviewState.cs`](../CalradiaAI/Services/VoiceTranscriptionReviewState.cs), `ReviewCheck` / `ReviewPanel`, disabled by default) strictly preserving `useCampaignContext: false`, plus single-shot opt-in `SaveSampleCheck` writing to `%LOCALAPPDATA%\CalradiaAI\SpeechSamples\`.
2. **Piper TTS Markdown Cleanup:**
   - Added [`SpeechTextFormatter.cs`](../CalradiaAI/Services/SpeechTextFormatter.cs) stripping bold/italic/headings/lists/links/images/inline & fenced code/tables/horizontal rules while preserving `snake_case` IDs, Turkish punctuation, and raw Markdown in `LastAnswer.Text`, and skipping Piper safely on empty formatted text.
3. **Culture-Aware GameData Retrieval & Exact StringId False-Positive Fix:**
   - **Root cause of `steppe_bandits_chief` (`Akıncı`) false positive on `mountain_bandits_raider`:** Pass 1 matched exact canonical StringId `mountain_bandits_raider` without masking its character span before Pass 2, where `_` normalized to spaces and English fallback name `"Raider"` (`steppe_bandits_chief`) matched inside `"mountain bandits raider"`. Fixed generally by masking matched Pass 1 canonical StringId spans before Pass 2/3.
   - **Culture-level queries:** Added `AdvisorMatchedCultureGroup` on `AdvisorGameDataContext`, Pass 3 culture-term indexing (including Turkish singular stems like `"Dağ Haydut"` → `mountain_bandits`), live regular-roster troop prioritization, and `KulturEslesmesi` prompt rules forbidding single-path claims for a whole culture.
   - **Real Local `v1.4.8.119303` `gamedata.json` Live API Verification (`2026-12-19`):**
     - `Dağ Haydutları hangi birliklere yükseltilebilir?` & `Dağ Haydutu hangi birliklere yükseltilebilir?` → `mountain_bandits (4/4)`, roster troops prioritized first (`mountain_bandits_chief: Eşkıya` T4 roster=4 → `Vlandiya Şampiyonu`; `mountain_bandits_raider: Soyguncu` T3 roster=3 → `Eşkıya (req=horse)` + `Vlandiya Baltalısı`; `mountain_bandits_bandit: Dağlı` T2; `mountain_bandits_boss` T5).
     - `mountain_bandits_raider hangi birliklere yükseltilebilir?` → `mountain_bandits_raider` ONLY (**zero** `steppe_bandits_chief`).
     - `Vlandiya Öncüsü hangi birliklere yükseltilebilir?` → `vlandian_vanguard` ONLY (**zero** false `vlandia` culture dump).
   - **Post-Pass Live Local Ollama (`qwen3.5:9b`, Bannerlord Closed) A–F Regression Check (`2026-12-19`):** All 6 scenarios completed with `done_reason=stop`, `truncated=False` (A: 74.78 s cold load, B: 4.34 s, C: 5.54 s, D: 5.76 s, E: 5.15 s, F: 4.31 s; zero regressions).

### 8.5 Remaining Manual Verification Items (Pending)
Phase 7 remains **`[~]`** until the repository owner completes these user-side checks:
1. Record Turkish Bannerlord questions with ATK N9 PRO (device `0`) using explicit sample export and benchmark `ggml-small.bin` vs. `ggml-large-v3-turbo-q5_0.bin`, prompt/no-prompt, and optional VAD.
2. Confirm optional F8 transcription review allows editing before sending (still non-contextual `useCampaignContext: false`).
3. Confirm Piper TTS speaks `Vlandiya` cleanly (not Markdown symbols).
4. Test `Dağ Haydutları hangi birliklere yükseltilebilir?` and `mountain_bandits_raider` in WPF typed mode.
5. Complete the pending Phase 7 manual checks: WPF typed live-context ON, context OFF, Web-unavailable fallback, and simultaneous Bannerlord + Ollama (+ Whisper) GPU stability *(Direct3D coexistence remains unverified)*.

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
- [`CalradiaAI/Services/MicrophoneCatalog.cs`](../CalradiaAI/Services/MicrophoneCatalog.cs)
- [`CalradiaAI/Services/SpeechBenchmark.cs`](../CalradiaAI/Services/SpeechBenchmark.cs)
- [`CalradiaAI/Services/SpeechTextFormatter.cs`](../CalradiaAI/Services/SpeechTextFormatter.cs)
- [`CalradiaAI/Services/VoiceTranscriptionReviewState.cs`](../CalradiaAI/Services/VoiceTranscriptionReviewState.cs)
- [`CalradiaAI/benchmark-speech.ps1`](../CalradiaAI/benchmark-speech.ps1)
- [`CalradiaAI/README.md`](../CalradiaAI/README.md)
- [`reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`](PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md)

### Modified
- [`CalradiaAI.Web/CalradiaAI.Web.csproj`](../CalradiaAI.Web/CalradiaAI.Web.csproj)
- [`CalradiaAI.Web/Services/LiveArmyAnalysisService.cs`](../CalradiaAI.Web/Services/LiveArmyAnalysisService.cs)
- [`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs)
- [`CalradiaAI.Web/README.en.md`](../CalradiaAI.Web/README.en.md)
- [`CalradiaAI.Web.Tests/Program.cs`](../CalradiaAI.Web.Tests/Program.cs)
- [`CalradiaAI/CalradiaAI.csproj`](../CalradiaAI/CalradiaAI.csproj)
- [`CalradiaAI/Services/LocalSettings.cs`](../CalradiaAI/Services/LocalSettings.cs)
- [`CalradiaAI/Services/OllamaAdvisor.cs`](../CalradiaAI/Services/OllamaAdvisor.cs)
- [`CalradiaAI/Services/PcmSpeechDetector.cs`](../CalradiaAI/Services/PcmSpeechDetector.cs)
- [`CalradiaAI/Services/SpeechServices.cs`](../CalradiaAI/Services/SpeechServices.cs)
- [`CalradiaAI/download-models.ps1`](../CalradiaAI/download-models.ps1)
- [`CalradiaAI/settings.example.json`](../CalradiaAI/settings.example.json)
- [`CalradiaAI/MainWindow.xaml`](../CalradiaAI/MainWindow.xaml)
- [`CalradiaAI/MainWindow.xaml.cs`](../CalradiaAI/MainWindow.xaml.cs)
- [`CalradiaAI.Tests/Program.cs`](../CalradiaAI.Tests/Program.cs)
- [`README.md`](../README.md)
- [`ROADMAP.md`](../ROADMAP.md)

---

## 10. Known Limitations & Deferred Work

- **Real-Voice Whisper WAV Benchmarks Pending:** Real Turkish voice comparisons (`ggml-small.bin` vs. `ggml-large-v3-turbo-q5_0.bin`, prompt/no-prompt, and optional VAD) have not been executed yet because no user-recorded WAV dataset or downloaded candidate binary exists in the workspace; no benchmark numbers are fabricated.
- **CPU-Only Installed Whisper Binary:** The installed `whisper.cpp 1.9.2` distribution under `CalradiaAI/tools/whisper/` ships CPU-only GGML DLLs (`ggml-cpu-*.dll`, zero CUDA/Vulkan DLLs); CPU-only (`-ng`, 6 threads, `-l tr`) remains the safe default.
- **Simultaneous Bannerlord + Ollama (+ Whisper) GPU Coexistence Unverified:** All live `qwen3.5:9b` A–F tests ran with Bannerlord closed; simultaneous Direct3D/GPU behavior under Bannerlord + Ollama (+ Whisper) has not been verified and no speculative GPU changes were made.
- **Probabilistic 9B Model Rounding/Wording:** `qwen3.5:9b` occasionally rounds decimal percentages in ultra-compact summaries (e.g., `%69 / %24 / %4` in Scenario A while giving exact `%68.97 / %24.14 / %3.45` in Scenario C).
- **Static vs. Runtime Upgrade Readiness:** Static `UpgradeTreeService` paths and `horse`/`war_horse` categories do not prove live XP or inventory readiness (deferred to Phase 8 API audit).
- **F8 Voice Context:** Intentionally deferred to Phase 9 so voice interaction stays stable during Phase 7 (including when optional F8 transcription review is enabled).
- **No Web Chat Surface:** Ollama remains exclusively in WPF to prevent duplicate LLM transports.

---

## 11. Local Git Commit Record (`2026-12-19`, Not Pushed)

> **Git State Notice:**
> - Local commits were created on `main` using explicit file paths only, excluding pre-existing untracked `CalradiaAI/settings.json.bak` and gitignored `CalradiaAI/settings.json`.
> - **Pushes:** none (remote repository state untouched; manual owner review and push required).

1. `821af851d80d75d74177b554254f53e9445ba9cc` — `fix(advisor): add culture-level upgrade retrieval and mask exact StringId spans`
2. `30c85cc5e405e2372871c6c6e7c1e86282a68466` — `feat(speech): add Whisper benchmark harness, audio/mic diagnostics, F8 review, and Piper TTS Markdown cleanup`
3. Documentation commit (`docs(phase7): document speech quality, TTS cleanup, and culture retrieval updates`) — updates `CalradiaAI/README.md`, `README.md`, `ROADMAP.md`, and `reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`.
