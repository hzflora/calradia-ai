# CalradiaAI — Phase 10 Dual-Model Advisor Integration Report (Gemma 4 26B A4B + Gemini 3.5 Flash-Lite)

**Date:** `2026-12-20`  
**Branch:** `develop/gemini-helium` *(single long-lived development branch; no temporary branch created; `main` and `ollama-pre-gemini` untouched)*  
**Baseline Commit:** `674a6e448de1fd94f3aa1ca9f31da2c16c3e919c` *(including all six prior Phase 10 follow-up commits: `06c79f7`, `16816e2`, `b485ec2`, `7c014b6`, `4dc7be1`, `674a6e4`)*  
**Target Bannerlord Version:** `v1.4.8.119303` (`Compile Changeset: 119303`)  
**Phase Status:** `[~]` *(implementation, 15/15 Release builds, and 304/304 offline automated tests verified with **0 Gemini API quota consumed**; live Google API and in-game Bannerlord gameplay verification remains pending owner execution)*

---

## 1. Executive Summary

CalradiaAI's active production advisor layer has been upgraded from the single-model `GeminiHeliumAdvisor` (`gemini-helium`) to a deterministic, intent-routed **dual-model production architecture** behind the shared `IAdvisorProvider` / `IMultiModelAdvisorProvider` boundary:

| Role | Model | Exact Model ID | Default Thinking Level | Default Max Output Tokens | Default Timeout |
|---|---|---|---|---:|---:|
| **Primary strategic advisor** | Gemma 4 26B A4B IT | `gemma-4-26b-a4b-it` | `HIGH` (`MINIMAL` allowed on simple fallback) | `2048` | `120 s` |
| **Fast advisor** | Gemini 3.5 Flash-Lite | `gemini-3.5-flash-lite` | `MINIMAL` | `1024` | `60 s` |
| **Dormant legacy provider** | Gemini Helium | `gemini-helium` | *(preserved intact; unused in production)* | — | — |

Gemma 31B was explicitly excluded. All existing local Bannerlord GameBridge (Contracts V6), GameData (`1,583` troops, `TroopEntityResolver`, `UpgradeTreeService`), deterministic `CalradiaAI.Intelligence`, `SettlementIntelligenceService`, local Whisper STT (with Bannerlord Turkish vocabulary), local Piper TTS, F8/ESC playback interruption, and unified F10 conversation history remain intact and authoritative.

---

## 2. Architecture & Component Changes

### 2.1 Shared `generateContent` HTTP Transport & Production Providers (`CalradiaAI.Advisor/Providers/`)
- **[`AdvisorExecutionModels.cs`](../CalradiaAI.Advisor/Providers/AdvisorExecutionModels.cs):** Defines `AdvisorRoutingMode` (`Auto`, `Gemma26BOnly`, `FlashLiteOnly`), `AdvisorUsageMetadata` (nullable prompt/output/thinking/total token counts), `AdvisorFunctionCall` / `AdvisorFunctionResponse`, `AdvisorConversationTurn`, `ModelInvocationRequest`, `ModelInvocationResult`, typed `AdvisorProviderException` (explicit `StatusCode` and `IsRetryableCapacityError`), structured `AdvisorIntentType` (11 categories), `AdvisorIntentClassification`, `AdvisorExecutionResult`, `ModelUsageCounterSnapshot`, `AdvisorUsageReport`, `IModelInvocationProvider`, and `IMultiModelAdvisorProvider : IAdvisorProvider`.
- **[`GeminiGenerateContentClient.cs`](../CalradiaAI.Advisor/Providers/GeminiGenerateContentClient.cs):** Zero-external-dependency shared HTTP transport targeting `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` with `AllowAutoRedirect = false`, zero hidden retries, and `x-goog-api-key` read exclusively from `GEMINI_API_KEY`.
  - Maps shared multi-turn `contents` with `user`/`model` roles cleanly across model switches and avoids duplicating the latest user message if already at the tail of history.
  - Preserves structured `functionCall` and `functionResponse` parts in history and parsed responses.
  - Strips internal `thought: true` parts so reasoning thoughts are never displayed in F10, spoken by Piper, or logged.
  - Parses nullable `usageMetadata` honestly (missing fields stay `null`, never fabricated as `0`) and detects `MAX_TOKENS` truncation and safety blocks.
- **[`Gemma26BAdvisor.cs`](../CalradiaAI.Advisor/Providers/Gemma26BAdvisor.cs):** Exact model ID `gemma-4-26b-a4b-it`, validates Gemma thinking levels (`HIGH` or `MINIMAL` only), defaults to `HIGH` / `2048` max tokens / `120 s` timeout.
- **[`GeminiFlashLiteAdvisor.cs`](../CalradiaAI.Advisor/Providers/GeminiFlashLiteAdvisor.cs):** Exact model ID `gemini-3.5-flash-lite`, defaults to `MINIMAL` / `1024` max tokens / `60 s` timeout.
- **[`GeminiHeliumAdvisor.cs`](../CalradiaAI.Advisor/Providers/GeminiHeliumAdvisor.cs):** Marked as **dormant legacy**; source and legacy regression tests in `CalradiaAI.Tests` are preserved intact, while removed from default production wiring and strictly excluded from automatic routing or fallback.

### 2.2 Deterministic Structured Intent Classification (`CalradiaAI.Advisor/Routing/AdvisorIntentClassifier.cs`)
Before selecting a model, `AdvisorIntentClassifier.Classify(...)` performs a pure, deterministic, **zero-LLM** classification inspecting the Turkish user question, already-retrieved deterministic context (`AdvisorContextEnvelope`: live campaign, GameData matched/ambiguous/culture-group troops, V6 settlement resolution), optional screenshot flag, and previous-turn intent metadata.

It explicitly separates **information source** (`RequiresStaticGameData`, `RequiresLiveCampaignData`, `RequiresMultiSourceReasoning`) from **reasoning complexity** (`RequiresStrategicRecommendation`, `ContainsMultipleEntities`, `ContainsAmbiguousEntities`, `ConversationComplexity`, `ClassificationConfidence`):

| Example Question | Classified Intent | Sources & Complexity | Auto Route |
|---|---|---|---|
| *"Bannerlord'da kuşatma kulesi nasıl yapılır?"* | `GameMechanic` | Static=false, Live=false, Low | **Flash-Lite** |
| *"Poros'un garnizonu kaç asker?"* | `LiveCampaignFact` | Live=true, MultiSource=false, Low | **Flash-Lite** |
| *"Poros'a mevcut ordumla saldırsam alabilir miyim?"* | `SiegeFeasibility` | Live=true, MultiSource=true, Strategic=true, High | **Gemma 4 26B** |
| *"Ordumun en büyük zayıflıkları neler?"* | `ArmyAnalysis` | Live=true, Strategic=true, High | **Gemma 4 26B** |
| *"Vlandiya Acemisi hangi birliklere yükselir?"* | `TroopUpgrade` | Static=true, Single entity, Low | **Flash-Lite** |
| *"Vlandiya birlik ağacını incele ve hangi askerleri orduma katmam gerektiğini söyle."* | `MultiEntityAnalysis` | Static=true, Live=true, MultiSource=true, Strategic=true, High | **Gemma 4 26B** |
| *"Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?"* | `MultiEntityAnalysis` | Multiple + Ambiguous entities, High | **Gemma 4 26B** |
| *"Peki ya milisler?"* *(after `SiegeFeasibility`)* | `FollowUp` | Contextual strategic follow-up, High | **Gemma 4 26B** |
| *"Bunu kısaca özetler misin?"* *(after `SiegeFeasibility`)* | `FollowUp` | Summary reformat follow-up, Low | **Flash-Lite** |
| *"Bannerlord'da kervan nasıl kurulur?"* *(after a Gemma turn)* | `GameMechanic` | Self-contained simple query (no sticky Gemma lock!), Low | **Flash-Lite** |
| Low-confidence (`< 0.60`) / `Unknown` | `Unknown` | Default safe strategic route | **Gemma 4 26B** |

### 2.3 Configurable Per-Model Usage & TPM Headroom Guard (`CalradiaAI.Advisor/Routing/AdvisorUsageTracker.cs`)
- Configurable `ModelRateLimitBudget` per model with conservative local defaults designed to stay safely within observed project dashboard limits (without hardcoding them as universal Google limits):
  - **Gemma 4 26B (`gemma-4-26b-a4b-it`):** `MaxRequestsPerMinute = 24`, `MaxTokensPerMinute = 13,500` (proactive headroom below observed 16K TPM), `MaxRequestsPerDay = 12,000`, `MaxConcurrentRequests = 1`.
  - **Flash-Lite (`gemini-3.5-flash-lite`):** `MaxRequestsPerMinute = 15`, `MaxTokensPerMinute = 100,000`, `MaxRequestsPerDay = 450` (proactive headroom below observed 500 RPD), `MaxConcurrentRequests = 2`.
- Tracks separate per-model request counts, prompt/output/thinking/total tokens, fallback counts, latency, HTTP status codes, and sliding 60-second RPM/TPM windows.
- Responses without `usageMetadata` increment `UnknownUsageResponses` instead of fabricating zero counts.
- Clearly marks all reports with `IsLocalApplicationEstimate = true` and Turkish notice (`LocalEstimateNoticeTr`). Never logs prompts, transcripts, answers, or API keys.

### 2.4 Dual-Model Router & Strictly Bounded Fallback (`CalradiaAI.Advisor/Routing/AdvisorModelRouter.cs`)
- **Single shared multi-turn conversation history:** Session-partitioned (`MaxHistoryTurns = 4`, up to 8 `user`/`model` turns) shared seamlessly across Gemma 4 26B and Flash-Lite switches.
- **Routing modes:** `Auto` (default), `Gemma26BOnly`, `FlashLiteOnly`. Zero concurrent dual requests per turn; zero LLM calls for routing.
- **Strictly bounded single alternate-model fallback:**
  - Triggered **ONLY** on explicit retryable capacity errors: `HTTP 429`, `HTTP 503`, or local TPM/RPM/RPD headroom exhaustion (`AdvisorProviderException { IsRetryableCapacityError: true }`).
  - **NEVER** falls back on `HTTP 400`, `401`, `403`, `404`, malformed candidate responses, user cancellation, or ambiguous timeouts.
  - Strictly bounded to **at most 1 alternate attempt** (Gemma 4 26B ↔ Flash-Lite). **Never** routes or falls back to dormant legacy `GeminiHeliumAdvisor`.
  - When Flash-Lite falls back onto Gemma 4 26B for a low-complexity query, automatically overrides Gemma thinking to `MINIMAL` to keep latency and TPM consumption low.
  - Preserves the same `InteractionId` and user question, commits only the single final answer to shared history, and applies subtle Turkish fallback badge (`Flash-Lite (Yedek)` or `Gemma 4 26B (Yedek)`).

### 2.5 Companion Backend, WPF Fallback & Native GameBridge Integration
- **`CalradiaAI.Web`:**
  - Default production `IAdvisorProvider` in [`Program.cs`](../CalradiaAI.Web/Program.cs) is now `AdvisorModelRouter` (replacing `GeminiHeliumAdvisor`).
  - Added `POST /api/advisor/config` (switches `Auto` / `Gemma26BOnly` / `FlashLiteOnly`, rejects invalid or legacy Helium values with HTTP 400) and `GET /api/advisor/usage` (local estimate usage report, `Cache-Control: no-store`).
  - Extended [`InGameAdvisorService.cs`](../CalradiaAI.Web/Services/InGameAdvisorService.cs), [`ConversationHistoryStore.cs`](../CalradiaAI.Web/Services/ConversationHistoryStore.cs), and [`VoiceSessionService.cs`](../CalradiaAI.Web/Services/VoiceSessionService.cs) to emit structured routing/usage/fallback diagnostic logs (zero secrets/transcripts) and persist `modelLabelTr` and `usedFallback` across both typed and voice interactions.
- **`CalradiaAI` (WPF fallback):**
  - Updated [`MainWindow.xaml.cs`](../CalradiaAI/MainWindow.xaml.cs) default provider to `AdvisorModelRouter` (and dynamic provider labels / clean `Dispose()` on close).
- **`CalradiaAI.GameBridge`:**
  - Added `AdvisorRoutingMode` (`Auto` / `Gemma26BOnly` / `FlashLiteOnly`, Turkish `Danışman Modu`: `Otomatik`, `Gemma 4 26B`, `Flash-Lite` — no Helium choice) to [`AdvisorOverlayConfig.cs`](../CalradiaAI.GameBridge/AdvisorOverlayConfig.cs) (persisted atomically in `ui-config.json`), [`McmSettingsBridge.cs`](../CalradiaAI.GameBridge/McmSettingsBridge.cs) (`Genel` group dropdown), [`AdvisorSettingsViewModel.cs`](../CalradiaAI.GameBridge/AdvisorSettingsViewModel.cs), and [`CalradiaAISettingsOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAISettingsOverlay.xml).
  - Synced `AdvisorRoutingMode` via `CompanionAdvisorClient.ApplyAdvisorConfigAsync(...)` (`POST /api/advisor/config`) on startup and config save in [`AdvisorOverlayController.cs`](../CalradiaAI.GameBridge/AdvisorOverlayController.cs).
  - Added compact model badges in F10 timeline ([`AdvisorOverlayStateMachine.cs`](../CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs)), e.g. `[Sesli · Gemma 4 26B · 1.42 sn]` and `[Yazılı · Flash-Lite (Yedek) · 0.65 sn]`, and updated the F10 subtitle to show the active dual-model or single-model mode.

---

## 3. Automated Build & Test Verification (0 Gemini API Quota Consumed)

### 3.1 Release Builds (15/15 Projects — 0 Warnings, 0 Errors)
All 15 projects built cleanly in `Release` (`--no-restore -m:1`):
- `CalradiaAI.Contracts`, `CalradiaAI.Speech`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI.Advisor`, `CalradiaAI.Web`, `CalradiaAI` (WPF), `CalradiaAI.GameBridge` (against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord` `v1.4.8.119303`), and all 7 C# test projects.
- Verified `CalradiaAI.GameBridge\bin\Release\netstandard2.0\` contains strictly `CalradiaAI.Contracts.dll` (`53,760 B`) and `CalradiaAI.GameBridge.dll` (`230,400 B`) — zero TaleWorlds DLL leakage.

### 3.2 Offline Automated Test Matrix (304/304 PASS — 0 Remote API Calls)

| Test Suite | Passed / Total | New Dual-Model Coverage |
|---|---:|---|
| `CalradiaAI.Advisor.Tests` | **20 / 20** | +7 suites: providers (`gemma-4-26b-a4b-it`, `gemini-3.5-flash-lite`), `generateContent` schema & thought stripping, error codes (`400`–`503`), structured intent classifier (all 6 prompt examples + multi-entity + ambiguous + follow-ups + non-sticky switch), router modes, cross-model shared history, bounded fallback, TPM headroom tracker |
| `CalradiaAI.Contracts.Tests` | **53 / 53** | V1–V6 backward compatibility preserved |
| `CalradiaAI.GameData.Tests` | **24 / 24** | Live Bannerlord `v1.4.8.119303` extraction, `1,583` troops, `TroopEntityResolver` preserved |
| `CalradiaAI.Intelligence.Tests` | **27 / 27** | Deterministic army composition analysis preserved |
| `CalradiaAI.Tests` | **13 / 13** | Dormant legacy `GeminiHeliumAdvisor` tests + Whisper/Piper/Speech tests preserved |
| `CalradiaAI.Web.Tests` | **17 / 17** | +1 suite (`DualModelCompanionTests`, 7 assertions): default `AdvisorModelRouter` wiring (NOT Helium), `/api/advisor/status`, `/api/advisor/ask`, bounded fallback, `/api/advisor/history`, `/api/advisor/config` (rejecting Helium), `/api/advisor/usage` |
| `CalradiaAI.GameBridge.Tests` | **114 / 114** | +3 suites (`DualModelGameBridgeTests`): `AdvisorRoutingMode` JSON round-trip & Helium rejection, F10 compact model badges & subtitle, loopback `ApplyAdvisorConfigAsync` + history badge sync |
| `roster-viewer.test.cjs` | **36 / 36** | Frontend DOM/XSS/SignalR tests preserved |
| **Grand Total** | **304 / 304** | **100% PASS · 0 Gemini API quota consumed** |

---

## 4. Remaining Owner Manual Verification Checklist (Live API & Bannerlord Gameplay)

Because automated tests strictly avoid spending Gemini API quota and cannot simulate live Bannerlord gameplay, Phase 10 remains `[~]` until the repository owner confirms the following 15 live scenarios:

1. [ ] Install updated `CalradiaAI.GameBridge` (`Release`) into Bannerlord `v1.4.8.119303` and start `CalradiaAI.Web` with `GEMINI_API_KEY` set.
2. [ ] Verify `GET http://127.0.0.1:5187/api/advisor/status` reports `Gemma 4 26B + Flash-Lite` (`Otomatik`) without sending any remote API request.
3. [ ] Open `F10` in Bannerlord and confirm subtitle shows `Gemma 4 26B + Flash-Lite` (no `Gemini Helium`).
4. [ ] Ask a simple game-mechanic question (*"Bannerlord'da kuşatma kulesi nasıl yapılır?"*) and verify **Flash-Lite** badge, low latency, and clean Turkish answer.
5. [ ] Ask a direct live settlement lookup (*"Poros'un garnizonu kaç asker?"*) and verify **Flash-Lite** badge using live V6 garrison data.
6. [ ] Ask a siege feasibility question (*"Poros'a mevcut ordumla saldırsam alabilir miyim?"*) and verify **Gemma 4 26B** badge with accurate V6 + army reasoning and zero fabricated win percentages.
7. [ ] Ask an army weakness question (*"Ordumun en büyük zayıflıkları neler?"*) and verify **Gemma 4 26B** badge with accurate deterministic army analysis.
8. [ ] Ask a single-entity upgrade question (*"Vlandiya Acemisi hangi birliklere yükselir?"*) and verify **Flash-Lite** badge with exact static GameData upgrade targets.
9. [ ] Ask a multi-entity / ambiguous upgrade question (*"Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?"*) and verify **Gemma 4 26B** badge resolving `Vlandiya Öncüsü` while requesting clarification for ambiguous `Eşkıya`.
10. [ ] Verify a short contextual follow-up after a strategic turn (*"Peki ya milisler?"*) stays on **Gemma 4 26B**, followed by a new simple mechanic question (*"Bannerlord'da kervan nasıl kurulur?"*) switching cleanly back to **Flash-Lite** while preserving conversation context.
11. [ ] Verify voice (`F8` → Whisper → Router → F10 badge → Piper) works end-to-end and `F8`/`ESC` immediately interrupts Piper playback without starting recording or opening Bannerlord's pause menu.
12. [ ] Switch `Danışman Modu` in MCMv5 (`Genel`) and/or native Gauntlet Settings (`Otomatik` → `Gemma 4 26B` → `Flash-Lite`) and confirm routing override persists in `ui-config.json` and syncs to `CalradiaAI.Web`.
13. [ ] Inspect `GET http://127.0.0.1:5187/api/advisor/usage` after several turns and verify per-model token/request counts are tracked separately and clearly marked as local estimates.
14. [ ] Inspect `%LOCALAPPDATA%\CalradiaAI\Logs\Web\` and verify structured routing/intent/model/thinking/token/latency logs contain zero `GEMINI_API_KEY` values or raw transcripts.
15. [ ] Confirm `thought: true` internal reasoning text never appears in `F10` or Piper speech output.
