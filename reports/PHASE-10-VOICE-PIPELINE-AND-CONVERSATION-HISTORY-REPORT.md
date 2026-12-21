# CalradiaAI — Phase 10 Report: Voice Pipeline Debugging, Recovery & Unified F10 Conversation History

**Date:** `2026-12-20`  
**Branch:** `develop/gemini-helium` (based on `aa85ee86bf823ffc95a6b70b69156420350407b3`; no new branch created; no commits or pushes executed)  
**Target Environment:** Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · Companion Backend `http://127.0.0.1:5187` · Active Advisor: Google Gemini Helium (`gemini-helium`) via `IAdvisorProvider`  
**Phase Status:** `[~]` Implementation and offline/synthetic verification complete (`15/15` Release builds `0 warnings, 0 errors`; `278/278` automated tests passing; `0` Gemini API quota consumed; local `piper.exe` + `whisper-cli.exe` execution verified `exit=0`). **Owner-side live gameplay verification remains pending.**

---

## 1. Initial Observed Symptom

During the owner's real Bannerlord `v1.4.8.119303` test of `v0.3.0.0`:
- Startup diagnostics confirmed GameData (1,583 troops, 16 cultures), Whisper (`whisper-cli.exe` + `ggml-small.bin`), Piper (`piper.exe` + `tr_TR-dfki-medium.onnx`), and microphone `#0` (`Mikrofon (ATK N9 PRO dongle)`) were all ready.
- Pressing `F8` displayed the upper-right recording HUD; very short/silent presses produced the expected Turkish warning (`Kayıt çok kısa veya ses algılanmadı`).
- Speaking a normal Turkish question and releasing `F8` produced **no visible answer and no spoken response**.
- Additionally, `F10` only rendered the single most recent answer rather than a unified conversation history combining voice and typed turns.

---

## 2. Root Cause Analysis & Forensic Evidence

### Direct Local Binary Verification (Zero Gemini Quota)
To rule out silent process execution failures before touching code, both local binaries were executed directly with the exact flags constructed by `SpeechServices`:
- **`piper.exe` (`tr_TR-dfki-medium.onnx`):** `exit=0`, `971 ms`, produced a valid `94,880`-byte WAV file.
- **`whisper-cli.exe` (`ggml-small.bin`, `-l tr -otxt -np -nt -ng -t 6 -bs 5 -bo 5 -nth 0.60`):** `exit=0`, `2,386 ms`, transcribed `"Ordumun mevcut durumu nasıl?"` accurately.

### Exact Failure Sequence From `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_20-12-26-3.log`

```text
[02:12:05.544] PTT algılandı: bas-konuş kaydı başlatılıyor (F8, overlayAçık=False, bağlam=True, piper=True).
[02:12:05.599] PTT kayıt kabul edildi. SessionId=a65f44bf2b2d43eeb0c6132a5872ebc4
[02:12:08.177] PTT tuşu bırakıldı; kayıt durduruluyor. SessionId=a65f44bf2b2d43eeb0c6132a5872ebc4
[02:12:13.562] Yerel oyun içi danışman arayüzü açıldı (F10).
[02:12:14.755] Etkin ses oturumu iptal edildi.
[02:12:14.758] Oyun içi danışman arayüzü kapatıldı: Kısayol ile kapatıldı.
```

Four interlocking bugs in `CalradiaAI.GameBridge` caused the lost voice answer:

1. **Premature cancellation on `F10` close (`AdvisorOverlayController.CloseOverlay`):**
   - `CloseOverlay()` unconditionally called `CancelActiveVoice(sendBackendCancel: true)` whenever the player closed `F10`.
   - At `02:12:08.177`, the player released `F8` after speaking for 2.6 s. Whisper (~2.4 s) + Gemini Helium (~3–4 s) were still processing when the player opened `F10` at `02:12:13.562` and toggled `F10` closed 1.2 s later at `02:12:14.755` — **actively cancelling the in-flight Gemini/Piper pipeline right before completion** (`Etkin ses oturumu iptal edildi`).
2. **Upper-right HUD disappeared during `Thinking` and `Speaking` (`AdvisorOverlayController` + `VoiceHudStateMachine`):**
   - `VoiceHudStateMachine.ShowProcessing()` auto-expired after `2.5 s`, and `AdvisorOverlayController` explicitly hid `_voiceHud` for every busy state other than `Recording` and `Transcribing` (`else { _voiceHud.Hide(); }`).
   - Consequently, as soon as Whisper finished and Gemini entered `Thinking`, all visual feedback vanished, making the pipeline appear dead while still waiting on Gemini.
3. **Stop/poll race condition & missing poll resumption on `OpenOverlay()`:**
   - `SendStopToBackend()` cancelled and restarted the status poller *before* `POST /api/voice/stop` completed, risking an early poll observing stale state.
   - Opening `F10` while a background voice turn was already running fetched a single status snapshot without resuming polling if the poller was not active.
4. **Bonus diagnostic finding (Log lines 45–61, `02:15:38`–`02:16:18`):**
   - Opening Bannerlord's MCMv5 Mod Options fired `ApplyUpdatedConfig` 17 times with identical unchanged settings, causing redundant `ui-config.json` writes and `POST /api/voice/config` calls.

---

## 3. Architecture Decisions & Files Changed

### Single Source of Truth for Unified Conversation History
Instead of duplicating separate histories in `GameBridge` and `CalradiaAI.Web`, **`CalradiaAI.Web` (`IConversationHistoryStore` / `ConversationHistoryStore`)** is the single authoritative, bounded (`40` entries), session-scoped in-memory timeline:
- Both typed questions (`POST /api/advisor/ask`, `Source = "Yazılı"`, ID prefix `t-`) and voice questions (`POST /api/voice/start`, `Source = "Sesli"`, ID prefix `v-`) write to the same timeline.
- Every voice turn owns **one** entry: Whisper's recognized transcript populates `UserQuestion` directly (zero duplicate user messages), and the Gemini answer is committed **before** Piper starts so TTS failure can never hide text.
- `GET /api/advisor/history` exposes `{ version, entries }` over the existing loopback HTTP transport; `historyVersion` is piggybacked onto `/api/voice/status`, `/api/advisor/status`, `/api/advisor/ask`, `/api/voice/start`, `/api/voice/stop`, and `/api/advisor/clear-history` so `GameBridge` syncs live without polling spam.
- `ClearInactiveHistory()` removes completed/failed/cancelled entries while preserving any active in-flight recording or advisor interaction intact.

### Changed & Created Files

| File | Role |
|---|---|
| [`CalradiaAI.Speech/ProcessRunner.cs`](../CalradiaAI.Speech/ProcessRunner.cs) | Returns `ProcessRunResult` (`ExitCode`, `ElapsedMilliseconds`, sanitized `StderrSummary`) and raises `SpeechProcessException` on non-zero exit |
| [`CalradiaAI.Speech/SpeechServices.cs`](../CalradiaAI.Speech/SpeechServices.cs) | Records last Whisper/Piper exit codes, durations, and sanitized stderr summaries |
| [`CalradiaAI.Web/Services/ConversationHistoryStore.cs`](../CalradiaAI.Web/Services/ConversationHistoryStore.cs) | Single authoritative thread-safe bounded timeline for voice + typed interactions with non-destructive `ClearInactiveHistory()` |
| [`CalradiaAI.Web/Services/WebDiagnosticFileLogger.cs`](../CalradiaAI.Web/Services/WebDiagnosticFileLogger.cs) | Daily companion diagnostic file log under `%LOCALAPPDATA%\CalradiaAI\Logs\Web\web_DD-MM-YY.log` (zero secrets/audio) |
| [`CalradiaAI.Web/Services/InGameAdvisorService.cs`](../CalradiaAI.Web/Services/InGameAdvisorService.cs) | Correlated `InteractionId` advisor logging, typed history recording, non-destructive history clearing, `HistoryVersion` propagation |
| [`CalradiaAI.Web/Services/VoiceSessionService.cs`](../CalradiaAI.Web/Services/VoiceSessionService.cs) | Full stage-by-stage correlated logging (`Recording → WAV → Whisper → Advisor → Response delivered → Piper → Playback`), pre-Piper text commit, failure isolation |
| [`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs) | Registers `ConversationHistoryStore` + `WebDiagnosticFileLoggerProvider`, maps `GET /api/advisor/history` |
| [`CalradiaAI.GameBridge/CompanionAdvisorClient.cs`](../CalradiaAI.GameBridge/CompanionAdvisorClient.cs) | Adds `GetConversationHistoryAsync`, `CompanionConversationEntry`, `HistoryVersion` & `ErrorStage` parsing |
| [`CalradiaAI.GameBridge/VoiceHudStateMachine.cs`](../CalradiaAI.GameBridge/VoiceHudStateMachine.cs), [`VoiceHudViewModel.cs`](../CalradiaAI.GameBridge/VoiceHudViewModel.cs), [`VoiceHudController.cs`](../CalradiaAI.GameBridge/VoiceHudController.cs) | Adds `Speaking` (`SES`) HUD mode and non-expiring `Processing` stages (`Kayıt durduruluyor`, `Metne dönüştürülüyor`, `Danışman düşünüyor`) |
| [`CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs`](../CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs) | Unified Turkish F10 timeline formatting (`[Sesli]` / `[Yazılı]`, stage badges, transcript, answer, separate TTS warning, persistent stage errors, stale-version guard) |
| [`CalradiaAI.GameBridge/AdvisorOverlayController.cs`](../CalradiaAI.GameBridge/AdvisorOverlayController.cs) | Preserves in-flight voice pipeline across `F10` close, fixes stop/poll race, resumes polling on `OpenOverlay`, syncs live history, shows lower-left completion toast when `F10` closed, deduplicates unchanged config updates |
| [`CalradiaAI.GameBridge/AdvisorOverlayConfig.cs`](../CalradiaAI.GameBridge/AdvisorOverlayConfig.cs) | Adds `ValuesEqual` to eliminate no-op MCMv5 setter storms |
| [`CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml) | Keeps `Geçmişi Temizle` usable without cancelling active recording/processing |
| [`CalradiaAI.GameBridge.Tests/ConversationHistoryPipelineTests.cs`](../CalradiaAI.GameBridge.Tests/ConversationHistoryPipelineTests.cs) | 6 new offline automated + synthetic E2E tests covering all discovered failure modes |

---

## 4. Correlation ID & Structured Logging Design

Every interaction receives a unique correlation ID (`v-<10hex>` for voice, `t-<10hex>` for typed) carried across `GameBridge`, companion HTTP responses, `VoiceSessionService`, `InGameAdvisorService`, and `ConversationHistoryStore`:

- **GameBridge log:** `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_DD-MM-YY-N.log`
- **Companion Web log:** `%LOCALAPPDATA%\CalradiaAI\Logs\Web\web_DD-MM-YY.log` (plus console output)

Logged stage milestones per `InteractionId`:
1. `Recording started` (UTC timestamp, mic index & name, context/Piper flags)
2. `Recording stopped` (wall duration)
3. `WAV finalized` (file existence, size in bytes, sample count, duration, audible flag, peak %)
4. `Whisper started` / `Whisper completed` (exe/model existence, exit code, elapsed ms, transcript character count — no full transcript body)
5. `Advisor started` / `Advisor completed` (provider/model, context flag, success/failure, elapsed ms, response character count — zero API keys/headers)
6. `Response delivered` (response character count, history version — logged on both Web and GameBridge)
7. `Piper started` / `Piper completed` (availability, exit code, WAV size bytes, elapsed ms)
8. `Playback completed` / `Piper/Playback failed` (success/failure, elapsed ms, `TextPreserved=true`)

No API keys, authorization headers, raw WAV bytes, or full conversation contents are written to routine logs.

---

## 5. Error-Handling & Piper Independence

Each failure mode surfaces a distinct Turkish message and persists in the F10 conversation timeline with its stage label:
- Capture error: `Hata (Kayıt): Ses kaydı tamamlanamadı.`
- Short/silent audio: `Hata (Ses Doğrulama): Kayıt çok kısa veya ses algılanmadı. Mikrofona yakın konuşup tekrar dene.`
- Whisper exe/model missing or non-zero exit: `Hata (Whisper): Whisper uygulaması bulunamadı` / `Whisper modeli bulunamadı` / `Ses metne dönüştürülemedi. Tekrar deneyin.`
- Empty transcript: `Hata (Whisper): Konuşma algılanamadı. Daha net konuşup tekrar dene.`
- Advisor failure (HTTP 429, missing key, timeout, offline): `Hata (Danışman): <actionable Turkish error>` (preserving the recognized transcript above it).
- Piper unavailable/failed: Gemini text answer remains **`Yanıt hazır`** in F10, accompanied by `Ses uyarısı: Piper kullanılamıyor` or `Ses uyarısı: Yanıt alındı ancak seslendirilemedi.`

---

## 6. Build & Offline Test Results

- **Release Builds (`15/15` projects):** `0 warnings, 0 errors` (including `CalradiaAI.GameBridge` `v0.3.0.0` against real Bannerlord `v1.4.8.119303` DLLs; output contains only `CalradiaAI.GameBridge.*` and `CalradiaAI.Contracts.*`).
- **Automated Offline & Synthetic E2E Tests (`278/278` passing · `0` Gemini API quota consumed):**

| Suite | Passed |
|---|---:|
| `CalradiaAI.Tests` | `12/12` |
| `CalradiaAI.Advisor.Tests` | `13/13` |
| `CalradiaAI.Contracts.Tests` | `50/50` |
| `CalradiaAI.GameData.Tests` (incl. live `v1.4.8.119303` XML read-only check) | `19/19` |
| `CalradiaAI.Intelligence.Tests` | `27/27` |
| `CalradiaAI.Web.Tests` | `15/15` |
| `CalradiaAI.GameBridge.Tests` (incl. Phase 8 `6` + Phase 10 `8` + Phase 10.1 `6` + **Phase 10.2 `6`**) | `106/106` |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | `36/36` |
| **Total** | **`278/278`** |

---

## 7. Known Limitations

- Conversation history is intentionally bounded (`40` entries), in-memory, and session-scoped to the running `CalradiaAI.Web` instance (not persisted across companion restarts).
- Real microphone capture, live Gemini Helium network latency, live Piper audio mixing alongside Bannerlord, and live F10 scrolling with long multi-turn timelines await owner-side gameplay testing.

---

## 8. Owner-Side Manual Gameplay Verification Checklist

1. Reinstall updated `CalradiaAI.GameBridge` (`v0.3.0.0`) into Bannerlord `Modules\CalradiaAI.GameBridge` (back up old folder first, run `install-gamebridge.ps1 -WhatIf` then install).
2. Start `CalradiaAI.Web` from `D:\repo\CalradiaAI-Starter\CalradiaAI.Web` (with `$env:GEMINI_API_KEY` set; do not open WPF):
   ```powershell
   Set-Location 'D:\repo\CalradiaAI-Starter\CalradiaAI.Web'
   dotnet run -c Release --no-build
   ```
3. Verify `GET http://127.0.0.1:5187/api/voice/status` reports `whisperAvailable: true`, `piperAvailable: true`, `microphoneAvailable: true`.
4. Verify `GET http://127.0.0.1:5187/api/advisor/status` reports `isReady: true` without exposing `GEMINI_API_KEY`.
5. Launch Bannerlord `v1.4.8.119303`, verify the lower-left `CalradiaAI v0.3.0.0 — Sefer Danışmanı yüklendi.` notification, and load a campaign save.
6. Open `F10` and send a typed question; verify `[Yazılı · Yanıt hazır ...]` appears in the timeline.
7. Close `F10`, hold `F8`, speak a normal Turkish question (e.g., `"Ordumun mevcut kompozisyonu nasıl?"`), and release `F8`.
8. Watch the upper-right HUD progress smoothly through `MIC · Dinleniyor · 00:ss` → `... · Kayıt durduruluyor` → `... · Metne dönüştürülüyor` → `... · Danışman düşünüyor` → `SES · Yanıt seslendiriliyor` (and test opening/closing `F10` mid-turn to confirm closing `F10` does **not** cancel the answer).
9. Confirm Piper speaks the Turkish answer while Bannerlord stays active and a lower-left `CalradiaAI: Yanıt hazır (F10 ile gör).` notification appears if `F10` was closed.
10. Open `F10` and confirm the recognized Whisper transcript (`Sen: ...`) and Gemini answer (`Danışman: ...`) appear in the same timeline alongside the earlier typed question.
11. Repeat `F8` with a very short/unintelligible sound and confirm the failure (`Hata (Ses Doğrulama)` or `Hata (Whisper)`) appears clearly in both the HUD and the `F10` timeline.
12. Send another typed question after the voice turn and confirm all consecutive interactions remain chronologically ordered and scrollable.
13. Click `Geçmişi Temizle` and confirm completed/failed entries clear cleanly (and if clicked while a turn is active, the active turn finishes without corruption).
14. Stop `CalradiaAI.Web` briefly, test `F8` or typed send, and confirm the offline error (`Web bağlantısı yok` / connection error) is clearly visible.
15. Inspect correlated `[Interaction:v-...]` logs in `%LOCALAPPDATA%\CalradiaAI\Logs\Web\web_DD-MM-YY.log` and `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_DD-MM-YY-N.log`.
