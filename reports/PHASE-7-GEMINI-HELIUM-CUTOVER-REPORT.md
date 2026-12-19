# Phase 7 — Gemini Helium Cutover & Presentation Rescue Implementation Report

**Date:** `2026-12-19`  
**Repository:** `https://github.com/hzflora/calradia-ai`  
**Branch:** `main`  
**Pre-Cutover Baseline:** `4c5d202d5b6252a3b7f030ce426b3eb1974952fb` (`backup: settings.json file backup for failsafe`)  
**Target Bannerlord Version:** `v1.4.8.119303` (unchanged)  
**Active Presentation Advisor Provider:** Google Gemini Helium (`gemini-helium`) via `IAdvisorProvider`

---

## 1. Executive Summary & Architectural Decision

To deliver a reliable end-to-end academic presentation within a two-day deadline without GPU/VRAM contention between Mount & Blade II: Bannerlord and a local 9B LLM, CalradiaAI's active WPF advisor runtime has been cut over from local Ollama (`OllamaAdvisor`) to **Google Gemini Helium (`gemini-helium`)** behind a clean `IAdvisorProvider` abstraction.

- **Local subsystems preserved untouched:** `CalradiaAI.GameBridge`, `CalradiaAI.Contracts` (V1–V5), `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI.Web` (`127.0.0.1:5187`), `whisper.cpp` STT, `Piper` TTS (`SpeechTextFormatter`), `ScreenReader`, and `AdvisorPromptBuilder`.
- **No silent Ollama fallback:** Active Ollama runtime code (`OllamaAdvisor.cs`), Ollama settings in `LocalSettings` / `settings.example.json`, `test-ollama.ps1`, and `--advisor-local` have been removed. Local Ollama development and training are **deferred, not permanently abandoned**, and can be reintroduced cleanly behind `IAdvisorProvider` later without modifying WPF orchestration.
- **Presentation F8 wiring brought forward:** Global `F8` push-to-talk (both direct-send and optional reviewed-send) now honors the existing `Canlı kampanya bağlamını kullan` (`ContextCheck`) toggle via `POST http://127.0.0.1:5187/api/advisor/context`. Broader Phase 9 voice UX features remain planned.
- **User files preserved untouched:** Ignored local `CalradiaAI/settings.json`, tracked `CalradiaAI/settings.json.bak`, downloaded Whisper/Piper models and binaries, and any existing WAV samples were never modified or overwritten.

---

## 2. Provider Boundary & Gemini Helium Integration

### 2.1 `IAdvisorProvider` ([`CalradiaAI/Services/IAdvisorProvider.cs`](../CalradiaAI/Services/IAdvisorProvider.cs))
Introduced a minimal constructor-injectable provider interface (`ProviderDisplayName`, `ModelName`, `CheckAsync`, `AskAsync`, `ClearHistory`) without adding a DI container. `MainWindow` depends exclusively on `IAdvisorProvider`, defaulting to `new GeminiHeliumAdvisor(_settings)`.

### 2.2 `GeminiHeliumAdvisor` ([`CalradiaAI/Services/GeminiHeliumAdvisor.cs`](../CalradiaAI/Services/GeminiHeliumAdvisor.cs))
- **Verified Model ID & Endpoint:**
  - Default `GeminiModel = "gemini-helium"` (validated against `^[A-Za-z0-9._-]{1,128}$` to prevent path/query/host injection).
  - Fixed HTTPS endpoint: `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`.
- **API Key Isolation:**
  - Read exclusively from process environment variable `GEMINI_API_KEY` (via injectable provider delegate for offline unit tests).
  - Sent exclusively via HTTP header `x-goog-api-key`. Never placed in URL query strings, `LocalSettings`, `settings.example.json`, logs, exceptions, source code, or test fixtures.
- **HTTP Client & Quota Safety:**
  - Reusable static `HttpClient` with `SocketsHttpHandler { AllowAutoRedirect = false }` so `x-goog-api-key` cannot be forwarded to an arbitrary redirect target.
  - Zero automatic retries (protects strictly limited Free Tier daily quota).
  - Configurable timeout (`GeminiTimeoutSeconds`, default `120 s`, clamped `1..600`) with linked `CancellationTokenSource` for user cancellation.
  - `CheckAsync` validates `GEMINI_API_KEY`, `GeminiModel`, and `GeminiThinkingLevel` **locally only** — zero remote HTTP requests are sent at startup or on manual setup check.
- **Native GenerateContent Payload:**
  - `systemInstruction.parts[0].text` ← `AdvisorPromptBuilder.Build(context, hasScreenshot).SystemPrompt`.
  - `contents[]` ← bounded prior history (`user` / `model` roles, max 4 turns / 8 entries) + final `user` turn with current question and optional `inlineData` (`mimeType: "image/jpeg"`, Base64 bytes) **only** when explicitly enabled and supplied.
  - `generationConfig`: `maxOutputTokens` (default `2048`, clamped `16..65536`) + `thinkingConfig.thinkingLevel` (default `"LOW"`, validated strictly against `MINIMAL`, `LOW`, `MEDIUM`, `HIGH`, `XHIGH`). Neither `thinkingBudget` nor unnecessary `temperature`/`topK`/`topP` fields are sent.
- **Session & Context Isolation:**
  - Preserves `AdvisorPromptBuilder.ComputeSessionPartitionKey(context)`: switching campaign sessions or toggling between campaign-context and generic modes clears prior history automatically so stale or cross-campaign facts cannot leak.
- **Response Parsing & Error Handling:**
  - Parses `candidates[0].content.parts[]`, `finishReason`, and `usageMetadata`.
  - Explicitly filters out any part with `"thought": true` so internal reasoning is never displayed or spoken.
  - Joins visible text parts in order; appends Turkish truncation warning (`[Not: Yanıt çıktı uzunluk sınırına ulaştığı için kesildi.]`) when `finishReason == "MAX_TOKENS"`.
  - Handles missing candidates, `promptFeedback.blockReason`, safety/recitation/content-policy finish reasons, thought-only payloads, empty text, and malformed JSON safely with clear Turkish errors.
  - Produces distinct Turkish messages for missing `GEMINI_API_KEY`, HTTP `400`, `401`, `403`, `404`, `429` (directing the user to Google AI Studio Rate Limits / Usage), `5xx`, timeout, and cancellation — never leaking the API key.

### 2.3 Backward-Compatible Local Settings ([`CalradiaAI/Services/LocalSettings.cs`](../CalradiaAI/Services/LocalSettings.cs) & [`CalradiaAI/settings.example.json`](../CalradiaAI/settings.example.json))
- Removed `OllamaUrl`, `OllamaModel`, `OllamaKeepAlive`, `OllamaTimeoutSeconds`, `OllamaMaxOutputTokens`, `OllamaTemperature`.
- Added `GeminiModel` (`"gemini-helium"`), `GeminiThinkingLevel` (`"LOW"`), `GeminiTimeoutSeconds` (`120`), `GeminiMaxOutputTokens` (`2048`).
- Confirmed zero `GeminiApiKey` property exists on `LocalSettings`.
- Verified via automated test that existing local `settings.json` files containing legacy `Ollama*` fields deserialize cleanly without crashing and inherit the Gemini defaults while preserving all Whisper/Piper/microphone settings.

---

## 3. F8 Voice Campaign-Context Toggle & WPF Presentation UX

- **F8 Context Integration ([`VoiceTranscriptionReviewState.cs`](../CalradiaAI/Services/VoiceTranscriptionReviewState.cs), [`MainWindow.xaml.cs`](../CalradiaAI/MainWindow.xaml.cs)):**
  - `StartRecording` captures `ContextCheck.IsChecked == true` alongside `ScreenCheck.IsChecked == true`.
  - Direct-send F8 passes `useCampaignContext` directly to `AskAndSpeakAsync` → `AdvisorContextClient` (`POST http://127.0.0.1:5187/api/advisor/context`).
  - Reviewed-send F8 stores `PendingUseCampaignContext` in `VoiceTranscriptionReviewState`, displays the captured mode in `ReviewHeaderText`, and preserves it across transcript editing and confirmation even if `ContextCheck` is toggled afterward.
  - If `CalradiaAI.Web` is unreachable, existing safe generic fallback and Turkish `ContextStatus` warning apply unchanged.
- **WPF Labels, Timings & Free-Tier Disclosure ([`MainWindow.xaml`](../CalradiaAI/MainWindow.xaml), [`MainWindow.xaml.cs`](../CalradiaAI/MainWindow.xaml.cs)):**
  - Replaced all active "Ollama" / "Tamamen yerel · API anahtarı yok" labels with Gemini Helium wording.
  - Distinguished progress states cleanly: fetching campaign context → sending to Gemini Helium → receiving Gemini response → Piper TTS synthesis → audio playback.
  - Renamed timing stage in `TimingText` to `Gemini`.
  - Added visible Turkish free-tier data-use disclosure (`PrivacyDisclosureText`) explaining that question text, enabled campaign context, and explicitly enabled screenshots are sent to Google's Gemini API, that free-tier prompts/responses may be used by Google to improve products and may be reviewed by humans, and advising users not to share sensitive or confidential information.
  - Startup check displays `Gemini Helium API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak.` when `GEMINI_API_KEY` is present and keeps the app open with clear Turkish setup instructions when missing.

---

## 4. Verification Results (Offline — Zero Gemini Quota Consumed)

### 4.1 Release Builds (`0 Warnings, 0 Errors`)
- `dotnet restore .\CalradiaAI.Tests\CalradiaAI.Tests.csproj` succeeded.
- `dotnet build -c Release --no-restore -m:1` succeeded with **0 warnings, 0 errors** across all projects:
  `CalradiaAI`, `CalradiaAI.Tests`, `CalradiaAI.Advisor`, `CalradiaAI.Advisor.Tests`, `CalradiaAI.Contracts`, `CalradiaAI.Contracts.Tests`, `CalradiaAI.GameData`, `CalradiaAI.GameData.Tests`, `CalradiaAI.Intelligence`, `CalradiaAI.Intelligence.Tests`, `CalradiaAI.Web`, `CalradiaAI.Web.Tests`, and `CalradiaAI.GameBridge.Tests`.

### 4.2 Offline Automated Test Matrix (**252 / 252 PASS**)

| Suite | Target | Passed | Failed | Key Coverage |
|---|---|---:|---:|---|
| `CalradiaAI.Tests` (WPF) | `net8.0-windows` | **12** | 0 | Gemini local config & startup zero-calls, legacy `settings.json` compatibility, `x-goog-api-key` header-only auth, `systemInstruction` & `generationConfig`, optional JPEG `inlineData`, thought filtering, `MAX_TOKENS`, session isolation & 4-turn bound, HTTP 400/401/403/404/429/5xx & zero retries, safety/malformed JSON, cancellation/timeout recovery, zero key leakage, F8 direct & reviewed `ContextCheck` preservation, `SpeechTextFormatter`, Whisper CLI/diagnostics/WER+CER |
| `CalradiaAI.Advisor.Tests` | `net10.0` | **13** | 0 | Prompt builder, denominators, culture retrieval, upgrade semantics, escaping |
| `CalradiaAI.Contracts.Tests` | `net10.0` | **50** | 0 | V1–V5 schema & size compatibility |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | **80** | 0 | Logger, collectors, Hero identity/culture, loopback HTTP publisher |
| `CalradiaAI.GameData.Tests` | `net10.0` | **19** | 0 | 17 synthetic + 2 read-only live `v1.4.8.119303` XML/repository tests |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | **27** | 0 | Deterministic army composition & runtime Hero tests |
| `CalradiaAI.Web.Tests` (C#) | `net10.0` | **15** | 0 | Web API, SignalR, roster viewer, Phase 6 analysis, Phase 7 `/api/advisor/context` |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Node.js | **36** | 0 | 4-tab DOM & XSS-safe presentation tests |
| **Total** | — | **252** | **0** | **100% passing (zero live Gemini API calls)** |

### 4.3 Live Gemini API Calls During Implementation
- **Executed by coding agent:** **None** (strictly preserved the user's Free Tier daily quota).
- An explicit opt-in `--gemini-live` smoke test mode was added to `CalradiaAI.Tests` for manual owner execution only (documented as consuming 1 request per run).

---

## 5. Pending User-Side Manual Verification (Phase 7 Remains `[~]`)

Before the live academic presentation (and before promoting Phase 7 to `[x]`), the repository owner should perform:

1. Configure Windows user environment variable `GEMINI_API_KEY` and open a fresh terminal/process.
2. Start `CalradiaAI.Web` (`dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj`) and `CalradiaAI` (`.\CalradiaAI\build-and-run.ps1`).
3. Confirm startup succeeds with `Gemini Helium API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak.` and visible Turkish free-tier disclosure (0 API calls consumed at startup).
4. Test missing-key graceful behavior in a temporary terminal without `GEMINI_API_KEY` (app opens cleanly with Turkish setup warning).
5. Run typed questions with Bannerlord `v1.4.8.119303` running:
   - Campaign context ON (`Ordumun mevcut kompozisyonu nasıl?`, `Geralt'ın kültürü ne?`, `Dağ Haydutları hangi birliklere yükseltilebilir?`).
   - Campaign context OFF (generic Bannerlord question; verify no campaign leak).
   - Web server stopped (verify graceful fallback + Turkish warning).
6. Run `F8` push-to-talk questions with `ContextCheck` ON and OFF, both direct-send and with `Göndermeden önce F8 metnini incele` enabled, verifying captured context choice is preserved and Piper TTS speaks Markdown-free Turkish audio.
7. Optionally test `Ekran görüntüsünü soruya ekle` with Bannerlord in borderless windowed mode.

---

## 6. Known Limitations & Deferred Work

- **External Free-Tier Quota:** Current presentation account observes external Free Tier limits (e.g., 5 RPM / 250K TPM / 20 RPD); these are account-dependent external limits and must be monitored via Google AI Studio Rate Limits / Usage before the live demo.
- **Local Ollama Deferred:** Local Ollama provider and model fine-tuning/optimization remain deferred for future reintroduction behind `IAdvisorProvider`.
- **Phase 8 & Broader Phase 9:** Strategic campaign telemetry expansion (Phase 8) and broader Phase 9 voice UX features (beyond the narrow F8 `ContextCheck` toggle) remain planned.
- **Historical Reports Preserved:** Earlier reports (e.g., `PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`) retain historical Ollama records intentionally and were not rewritten.
