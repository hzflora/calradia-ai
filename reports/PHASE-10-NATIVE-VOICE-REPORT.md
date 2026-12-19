# CalradiaAI — Phase 10 Implementation Report: Native In-Game Voice Integration

**Date:** `2026-12-20`  
**Branch:** `feature/phase-10-native-voice` (branched cleanly from `origin/feature/phase-8-native-ingame-ui` @ `eba163edeafe7d443b47eae7fb7adf80c3a8c8a3`)  
**Target Environment:** Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · Active Advisor: Google Gemini Helium (`gemini-helium`) via `IAdvisorProvider`  
**Phase Status:** `[~]` Implementation & offline/synthetic verification complete (`15/15` Release builds `0 warnings, 0 errors`; `266/266` offline automated & synthetic E2E tests passing; `0` Gemini API quota spent). **Owner-side live Bannerlord + microphone + speaker verification remains pending.**

---

## 1. Executive Summary

Phase 10 was promoted ahead of Phase 9 in the canonical [`ROADMAP.md`](../ROADMAP.md) while keeping original phase numbering intact (`Phase 9` remains Strategic Campaign Context Expansion, deferred after Phase 10 with no artificial dependency).

Phase 10 delivers a complete, local-first native in-game voice interaction pipeline directly inside Mount & Blade II: Bannerlord without requiring the separate WPF application to be open:

1. **Reusable speech extraction (`CalradiaAI.Speech`, `net8.0`, `NAudio 2.2.1`):** All non-WPF local speech services (`PcmSpeechDetector`, `MicrophoneCatalog`, `AudioCapture`, `ProcessRunner`, `TemporaryFile`, `SpeechTextFormatter`, `SpeechServices`, `SpeechSettings`, `SpeechAssetLocator`, `SpeechBenchmark`) were extracted from `CalradiaAI/Services/` into a clean shared library consumed by both `CalradiaAI.Web` (companion backend) and `CalradiaAI` (WPF temporary fallback).
2. **Loopback companion voice session API (`CalradiaAI.Web`, `127.0.0.1:5187`):** Added `VoiceSessionService` and four loopback-only endpoints (`GET /api/voice/status`, `POST /api/voice/start`, `POST /api/voice/stop`, `POST /api/voice/cancel`) managing single-active-session NAudio microphone capture, hard max-duration auto-stop, local `whisper.cpp` Turkish transcription, shared `InGameAdvisorService` / `GeminiHeliumAdvisor` answering, and optional Markdown-cleaned `Piper` TTS + NAudio playback.
3. **Native Bannerlord `F8` push-to-talk & Gauntlet voice UI (`CalradiaAI.GameBridge`, `netstandard2.0`):** Added configurable push-to-talk (`F8` default, strictly independent of `F10` overlay toggle), a pure TaleWorlds-free `PushToTalkStateMachine`, compact Turkish voice status labels, and an independent `Sesli yanıt (Piper)` toggle inside the native Gauntlet overlay — with **zero** `NAudio`, `Whisper`, `Piper`, or `WPF` dependencies inside the Bannerlord game process.

---

## 2. Phase Reordering & Phase 8 Verification Record

- **Phase 8 Owner-Reported Live Verification:** Recorded in [`reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md`](PHASE-8-NATIVE-INGAME-UI-REPORT.md) (Section 5.1) attributing the repository owner's live Bannerlord `v1.4.8.119303` verification (`F10` opens native Gauntlet overlay, Turkish questions submit cleanly, Gemini Helium answers in-game, ~1.85 s live army composition analysis identifying missing infantry and suggesting tactical response). Phase 8 remains `[~]` pending remaining manual edge-case checks (screen changes, long scrolling, error states, `ESC`/close focus restoration).
- **Phase 10 Promotion:** Promoted ahead of Phase 9 in [`ROADMAP.md`](../ROADMAP.md) because native in-game voice depends solely on the existing V5 snapshot, Phase 7 `IAdvisorProvider` / `AdvisorContextService`, Phase 8 Gauntlet overlay, and existing local Whisper/Piper speech assets — not on future Phase 9 telemetry fields.

---

## 3. Architecture & Runtime Boundary

### Selected Architecture (Companion Backend Owns Speech I/O)

```text
Bannerlord (CalradiaAI.GameBridge, netstandard2.0)
  ├── F10 Toggle Overlay (GauntletLayer + CalradiaAIAdvisorOverlay.xml)
  ├── F8 Push-to-Talk (PushToTalkStateMachine on main thread)
  └── Loopback HTTP (127.0.0.1:5187)
        ├── POST /api/voice/start   (captures useCampaignContext & speakAnswer atomically)
        ├── POST /api/voice/stop    (transitions to async STT -> Gemini -> TTS pipeline)
        ├── GET  /api/voice/status  (200 ms poll only while busy; marshaled to main thread)
        └── POST /api/voice/cancel  (aborts active capture/Whisper/Gemini/Piper immediately)
              │
              ▼
CalradiaAI.Web (net10.0, 127.0.0.1:5187) ──► CalradiaAI.Speech (net8.0, NAudio 2.2.1)
  ├── NAudio WaveInEvent (16 kHz, 16-bit mono -> TemporaryFile "mic_*.wav")
  ├── PcmSpeechDetector (silence / <0.35 s short-capture guard)
  ├── whisper-cli.exe (local Turkish STT -> transcript; mic WAV deleted in finally)
  ├── InGameAdvisorService -> AdvisorContextService (live V5 SnapshotStore + GameData)
  │                        -> IAdvisorProvider (GeminiHeliumAdvisor, text-only, screenshot=null)
  ├── SpeechTextFormatter.FormatForSpeech (strips Markdown for Piper; raw Markdown kept for Gauntlet)
  └── piper.exe -> TemporaryFile "tts_*.wav" -> NAudio WaveOutEvent (tts WAV deleted in finally)
```

### Why Speech Execution Lives in `CalradiaAI.Web` (Not Inside Bannerlord)

- Keeps `CalradiaAI.GameBridge` strictly `netstandard2.0` with **zero** `NAudio`, native audio driver, `System.Diagnostics.Process` child-process, or WPF dependencies inside the Bannerlord game process (`CalradiaAI.GameBridge/bin/Release/netstandard2.0` ships only `CalradiaAI.GameBridge.dll` and `CalradiaAI.Contracts.dll`).
- Reuses the single `SnapshotStore`, `SharedGameDataRepositoryProvider`, `AdvisorContextService`, and `IAdvisorProvider` (`GeminiHeliumAdvisor`) already hosted in `CalradiaAI.Web` — sharing conversation history and clear-history semantics seamlessly between typed questions and voice questions.
- Automatically honors the user's existing local `CalradiaAI/settings.json` (`MicDeviceNumber`, `WhisperExe`, `WhisperModel`, `WhisperPrompt`, `WhisperThreads`, `PiperExe`, `PiperVoice`, `MaxSpeechSeconds`) **read-only** via `SpeechAssetLocator.LoadForCompanion(...)` without modifying `settings.json` or storing any secrets.
- Keeps `CalradiaAI` (WPF) building and working as a temporary fallback via the exact same `CalradiaAI.Speech` library.

---

## 4. Bannerlord `v1.4.8.119303` API Verification

Static reflection against the installed `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.InputSystem.dll` verified the exact API surface used by `AdvisorOverlayController`:

- `TaleWorlds.InputSystem.InputKey.F8` (`66`) and `TaleWorlds.InputSystem.InputKey.F10` (`68`)
- `TaleWorlds.InputSystem.Input.IsKeyPressed(InputKey)`
- `TaleWorlds.InputSystem.Input.IsKeyDown(InputKey)`
- `TaleWorlds.InputSystem.Input.IsKeyDownImmediate(InputKey)` (used alongside `IsKeyDown` so push-to-talk hold/release remains accurate even while Gauntlet `InputRestrictions` are active)
- `TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey)`

No reflection hacks, no Win32 keystroke injection, no save-file mutation, and no campaign time-control mutation are used.

---

## 5. Key Implemented Components

### A. `CalradiaAI.Speech` (`net8.0`, `NAudio 2.2.1`)
- [`CalradiaAI.Speech/SpeechSettings.cs`](../CalradiaAI.Speech/SpeechSettings.cs): Non-secret speech configuration DTO + read-only `SpeechAssetLocator.LoadForCompanion(...)`.
- [`CalradiaAI.Speech/AudioCapture.cs`](../CalradiaAI.Speech/AudioCapture.cs): `IAudioCaptureSession`, `IAudioCaptureFactory`, `NAudioCaptureFactory`, and `AudioCapture`.
- [`CalradiaAI.Speech/SpeechServices.cs`](../CalradiaAI.Speech/SpeechServices.cs): Implements `ISpeechTranscriber`, `ISpeechSynthesizer`, `IAudioPlayer`, plus `IsWhisperExeAvailable`, `IsWhisperModelAvailable`, `IsWhisperAvailable`, and `IsPiperAvailable`.
- [`CalradiaAI.Speech/PcmSpeechDetector.cs`](../CalradiaAI.Speech/PcmSpeechDetector.cs), [`MicrophoneCatalog.cs`](../CalradiaAI.Speech/MicrophoneCatalog.cs), [`ProcessRunner.cs`](../CalradiaAI.Speech/ProcessRunner.cs), [`TemporaryFile.cs`](../CalradiaAI.Speech/TemporaryFile.cs), [`SpeechTextFormatter.cs`](../CalradiaAI.Speech/SpeechTextFormatter.cs), [`SpeechBenchmark.cs`](../CalradiaAI.Speech/SpeechBenchmark.cs): Extracted cleanly with zero WPF references; duplicate copies removed from `CalradiaAI/Services/`.

### B. `CalradiaAI.Web` (`net10.0`, `127.0.0.1:5187`)
- [`CalradiaAI.Web/Services/VoiceSessionService.cs`](../CalradiaAI.Web/Services/VoiceSessionService.cs): Single-active-session voice orchestrator with:
  - Idempotent duplicate `StartRecording` protection (never opens two microphone streams).
  - Atomic capture of `useCampaignContext`, `speakAnswer`, and `maxDurationSeconds` at start.
  - Hard server-side max recording timer (`1..120 s`, default from `SpeechSettings.MaxSpeechSeconds` = `30 s`).
  - Deterministic `finally` cleanup for both temporary microphone WAV and temporary Piper TTS WAV files.
  - Immediate cancellation across `Recording`, `Stopping`, `Transcribing`, `Thinking`, and `Speaking`.
  - Graceful Piper fallback (`Piper kullanılamıyor` warning while keeping the visible text answer intact).
- [`CalradiaAI.Web/Program.cs`](../CalradiaAI.Web/Program.cs): Loopback-only endpoints (`GET /api/voice/status`, `POST /api/voice/start`, `POST /api/voice/stop`, `POST /api/voice/cancel`) with `Cache-Control: no-store`, `4096`-byte bounded body validation (HTTP `400` / `413`), DI registration, `voiceSessionServiceOverride` test hook, and `ApplicationStopping` voice cleanup hook.

### C. `CalradiaAI.GameBridge` (`netstandard2.0`, C# 7.3)
- [`CalradiaAI.GameBridge/AdvisorOverlayConfig.cs`](../CalradiaAI.GameBridge/AdvisorOverlayConfig.cs): Adds configurable `pushToTalkKey` (default `F8`), push-to-talk modifiers, `maxRecordingSeconds` (`3..120`, default `30`), `voiceOutputEnabled` (default `true`), and automatic toggle/PTT collision guard.
- [`CalradiaAI.GameBridge/PushToTalkStateMachine.cs`](../CalradiaAI.GameBridge/PushToTalkStateMachine.cs): Pure TaleWorlds-free push-to-talk state tracker handling hold/release, duplicate key-down rejection, missed key-up recovery (`!isKeyDown`), hard max-duration auto-stop without auto-restart while key stays held, and forced cancel.
- [`CalradiaAI.GameBridge/CompanionAdvisorClient.cs`](../CalradiaAI.GameBridge/CompanionAdvisorClient.cs): Adds loopback-only `GetVoiceStatusAsync`, `StartVoiceRecordingAsync`, `StopVoiceRecordingAsync`, and `CancelVoiceAsync` with clean `"Web bağlantısı yok"` offline fallback.
- [`CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs`](../CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs), [`AdvisorOverlayViewModel.cs`](../CalradiaAI.GameBridge/AdvisorOverlayViewModel.cs), [`AdvisorOverlayController.cs`](../CalradiaAI.GameBridge/AdvisorOverlayController.cs), [`GUI/Prefabs/CalradiaAIAdvisorOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml):
  - Compact Turkish voice status line (`@VoiceStatusText`) displaying exact states: `Hazır`, `Dinleniyor`, `Kayıt durduruluyor`, `Konuşma metne dönüştürülüyor`, `Gemini yanıtı hazırlanıyor`, `Yanıt seslendiriliyor`, `İptal edildi`, `Mikrofon kullanılamıyor`, `Whisper modeli bulunamadı`, `Piper kullanılamıyor`, `Web bağlantısı yok`.
  - Independent `Sesli yanıt (Piper)` checkbox (`@VoiceOutputEnabled`, `Command.Click="ExecuteToggleVoiceOutput"`) disabled while busy.
  - Main-thread-only ViewModel updates (`Queue<Action>` drained on tick), 200 ms off-thread status polling active **only** during an in-flight voice session, and deterministic cancel/cleanup on `İptal`, `ESC`, overlay close, screen change, campaign end, and `Dispose()`.
  - Typed-question workflow remains 100% functional even if Whisper or Piper is absent.

---

## 6. Privacy, Security & Zero-Quota Guarantees

- **Local audio boundary:** Raw microphone PCM/WAV audio is captured locally on `127.0.0.1`, transcribed locally by `whisper-cli.exe`, and deleted immediately in `finally`. **Zero** microphone audio bytes are ever sent to Google Gemini (`screenshot: null` in `InGameAdvisorService.AskAsync`).
- **Temporary TTS cleanup:** Synthesized Piper WAV files are deleted immediately after playback finishes, cancels, or fails.
- **No secret/audio leakage:** `GEMINI_API_KEY` remains environment-variable only; no audio payloads, transcripts, or API keys are logged; `CalradiaAI/settings.json` is read-only and untouched.
- **Loopback enforcement:** All `/api/voice/*` endpoints sit behind `CalradiaAI.Web`'s existing loopback IP, `Host`, and `Origin` middleware (`127.0.0.1:5187`, `UseProxy = false`, `AllowAutoRedirect = false`).
- **Zero Gemini API quota spent during verification:** Every automated and synthetic E2E test used fake `IAdvisorProvider` doubles; `GET /api/voice/status` and `GET /api/advisor/status` perform zero remote network calls.

---

## 7. Build & Offline Automated Verification Matrix

### A. Release Builds (`15/15` Projects — `0 Warnings, 0 Errors`)

| Project | Target Framework | Configuration | Result |
|---|---|---|---|
| `CalradiaAI.Contracts` | `netstandard2.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.GameData` | `net8.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Intelligence` | `net8.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Advisor` | `net8.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Speech` *(new)* | `net8.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Web` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI` *(WPF fallback)* | `net8.0-windows` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.GameBridge` *(real `v1.4.8.119303` DLLs)* | `netstandard2.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Tests` | `net8.0-windows` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Advisor.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Contracts.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.GameData.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Intelligence.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.Web.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |
| `CalradiaAI.GameBridge.Tests` | `net10.0` | `Release` | `0 warnings, 0 errors` |

**GameBridge Artifact Isolation Verified (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`):**
Contains ONLY `CalradiaAI.GameBridge.dll`, `CalradiaAI.GameBridge.pdb`, `CalradiaAI.GameBridge.deps.json`, `CalradiaAI.Contracts.dll`, and `CalradiaAI.Contracts.pdb` — **zero** `TaleWorlds.*`, **zero** `NAudio.*`, and **zero** WPF assemblies.

### B. Automated Offline & Synthetic E2E Test Suites (`266/266` Passed · `0` Gemini Quota Spent)

| Suite | Scope | Passed |
|---|---|---:|
| `CalradiaAI.Tests` | WPF/Speech/Whisper/Piper/Gemini Helium/Context client unit tests | `12/12` |
| `CalradiaAI.Advisor.Tests` | Prompt builder, denominators, injection containment, upgrades | `13/13` |
| `CalradiaAI.Contracts.Tests` | Contracts V1–V5 schema, validation, size bounds | `50/50` |
| `CalradiaAI.GameData.Tests` | XML extraction, repo, upgrade tree + live `v1.4.8.119303` read-only check | `19/19` |
| `CalradiaAI.Intelligence.Tests` | Army composition, capabilities, runtime Hero rules, 29-member fixture | `27/27` |
| `CalradiaAI.Web.Tests` | Dashboard API, SignalR, V1–V5 store, Phase 6 analysis, Phase 7 context | `15/15` |
| `CalradiaAI.GameBridge.Tests` | Logger, publisher, V1–V5 collectors, Phase 8 overlay (`6`) + **Phase 10 voice (`8`)** | `94/94` |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | Dashboard interactive roster viewer & Phase 6 Analiz tab | `36/36` |
| **Total** | **All offline + synthetic E2E suites** | **`266/266`** |

### C. Phase 10 Scenarios Covered in `CalradiaAI.GameBridge.Tests/NativeVoiceTests.cs`
1. Push-to-talk key configuration (`F8` default), custom key/modifiers, toggle collision guard, max-duration clamping, and `voiceOutputEnabled` parsing.
2. `PushToTalkStateMachine`: normal press/release, duplicate key-down auto-repeat rejection, missed key-up (`!isKeyDown`) recovery, hard max-duration auto-stop + hold lock until release, and forced cancel.
3. Full `VoiceSessionService` local pipeline (`Recording → Stopping → Transcribing → Thinking → Speaking → Idle`), verifying zero audio bytes sent to Gemini (`screenshot == null`), Markdown stripped for Piper while raw Markdown preserved for Gauntlet, and temporary `mic`/`tts` WAV deletion in `finally`.
4. Idempotent duplicate start (single mic stream), deterministic max-duration auto-stop, and atomic `useCampaignContext` / `speakAnswer` capture.
5. Immediate cancellation across all four active stages (`Recording`, `Transcribing`, `Thinking`, `Speaking`) with temp-file cleanup and zero downstream calls.
6. Graceful failure degradation: missing microphone (`Mikrofon kullanılamıyor`), missing Whisper (`Whisper modeli bulunamadı`), missing Piper (`Piper kullanılamıyor` while text answer STILL succeeds), silent/short audio, and Gemini HTTP `429` error.
7. `AdvisorOverlayStateMachine` Turkish voice labels, `Sesli yanıt (Piper)` toggle, offline `"Web bağlantısı yok"` fallback, typed-question regression without Whisper/Piper, and Gauntlet XML binding validation.
8. Full synthetic end-to-end loopback test (`PushToTalkStateMachine → CompanionAdvisorClient → live Kestrel CalradiaAI.Web /api/voice/* → VoiceSessionService → InGameAdvisorService + V5 SnapshotStore → FakeVoiceAdvisorProvider → AdvisorOverlayStateMachine`) including context ON/OFF, shared history clear, HTTP `400`/`413` guards, and offline fallback.

---

## 8. Owner-Side Live Hardware & In-Game Manual Verification Procedure

The following checks require real Windows audio hardware (microphone & speakers), local Whisper/Piper binaries, a live `GEMINI_API_KEY`, and Bannerlord `v1.4.8.119303` running interactively, and are **NOT** claimed as completed by automated tests:

1. **Close Bannerlord & Launcher** and back up the previous `Modules\CalradiaAI.GameBridge` folder outside `Modules\`.
2. **Install the updated Phase 10 `GameBridge` build** (`-WhatIf` first, then install):
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
3. **Start `CalradiaAI.Web`** in a PowerShell window where `$env:GEMINI_API_KEY` is set (do **NOT** open the WPF app):
   ```powershell
   dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-build
   ```
4. **Launch Bannerlord `v1.4.8.119303`** with `CalradiaAI GameBridge` enabled and load a campaign save.
5. **Open the native overlay (`F10`):** Confirm the new `Ses: Hazır (F8)` status line, `Sesli yanıt (Piper)` checkbox, and `Bas-konuş: F8 basılı tut · Bırakınca sor` hint appear cleanly without clipping.
6. **Live voice question with Campaign Context ON & Piper ON:** Hold `F8`, ask `"Ordumun mevcut kompozisyonu nasıl?"`, release `F8`. Verify status transitions (`Dinleniyor` → `Kayıt durduruluyor` → `Konuşma metne dönüştürülüyor` → `Gemini yanıtı hazırlanıyor` → `Yanıt seslendiriliyor` → `Hazır`), verify the recognized Turkish question + Gemini answer display cleanly in the Gauntlet panel, and verify Piper speaks the Turkish answer cleanly without reading Markdown symbols while Bannerlord stays active.
7. **Live voice question with Campaign Context OFF:** Uncheck `Canlı kampanya bağlamını kullan`, hold `F8`, ask a general Bannerlord question, release `F8`, and confirm no live party data is injected.
8. **Text-only voice question (`Sesli yanıt (Piper)` OFF):** Uncheck `Sesli yanıt (Piper)`, hold `F8`, ask a question, release `F8`, and confirm the answer appears in Gauntlet with no audio playback.
9. **Cancellation tests:** Press `İptal` or `ESC` mid-recording, during Whisper transcription, during Gemini waiting, and during Piper playback. Confirm playback/capture stops immediately and normal Bannerlord mouse/keyboard input is cleanly restored.
10. **Overlay-closed push-to-talk test:** With the `F10` overlay closed on the campaign map, confirm normal gameplay keys work normally, hold/release `F8` to ask a question, hear Piper respond, and open `F10` to see the transcript and answer.
11. **Resilience checks:** Verify typed questions still work if `CalradiaAI.Web` is restarted, or if Whisper/Piper paths are temporarily unavailable; verify `%TEMP%` retains zero leftover `calradia-*.wav` files after turns and cancellations.
12. **Close overlay / exit campaign:** Return to main menu and exit Bannerlord cleanly; inspect `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\` to confirm zero unhandled exceptions and zero leaked audio/API key data.

---

## 9. Scope Boundaries & Known Limitations

- **Not yet verified on live hardware / live Bannerlord:** Live microphone quality, real `whisper-cli.exe` latency under active Bannerlord CPU load, real `piper.exe` audio mixing alongside Bannerlord game audio, and live `F8` key behavior across all Bannerlord campaign sub-screens await owner-side execution of Section 8.
- **WPF remains temporary fallback:** `CalradiaAI` WPF stays intact for fallback and WPF-only features (optional Bannerlord screenshot capture & pre-send transcription review) until owner-side Phase 10 verification succeeds.
- **No Phase 9 telemetry added:** Voice advising uses the existing verified V5 snapshot (`Roster`, `PrisonerRoster`, runtime Heroes & cultures) and `CalradiaAI.GameData` / `CalradiaAI.Intelligence`.
