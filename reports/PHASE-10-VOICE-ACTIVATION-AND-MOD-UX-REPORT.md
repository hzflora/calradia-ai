# CalradiaAI — Phase 10 Stabilization Report: Voice Activation, HUD Feedback, Module Identity & Configuration

**Date:** `2026-12-20`  
**Branch:** `develop/gemini-helium` (starting commit `9b2e18850bfb265489ede894d52a062a96a3665f`; no new branch created; `main` untouched)  
**Target Environment:** Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · Active Advisor: Google Gemini Helium (`gemini-helium`) via `IAdvisorProvider`  
**Phase Status:** `[~]` Stabilization implemented and verified offline + via live loopback `/api/voice/status` (`15/15` Release builds `0 warnings, 0 errors`; `272/272` automated tests passing; `0` Gemini API quota spent). **Owner-side live Bannerlord + microphone + speaker verification remains pending.**

---

## 1. Root Cause of Whisper Discovery Failure

### Evidence Collected Before Changing Code
1. All local speech binaries and models existed intact under `D:\repo\CalradiaAI-Starter\CalradiaAI`:
   - `tools\whisper\whisper-cli.exe` (`479,232` bytes)
   - `models\ggml-small.bin` (`487,601,967` bytes) and `models\ggml-large-v3-turbo-q5_0.bin` (`574,041,195` bytes)
   - `tools\piper\piper.exe` (`509,952` bytes)
   - `models\tr_TR-dfki-medium.onnx` (`63,201,294` bytes) and `models\tr_TR-dfki-medium.onnx.json` (`4,960` bytes)
   - `settings.json` (`MicDeviceNumber: 0`, `WhisperExe: "tools/whisper/whisper-cli.exe"`, `WhisperModel: "models/ggml-small.bin"`, `PiperExe: "tools/piper/piper.exe"`, `PiperVoice: "models/tr_TR-dfki-medium.onnx"`).
2. Probing `GET http://127.0.0.1:5187/api/voice/status` on the unmodified Phase 10 `CalradiaAI.Web` returned:
   - `microphoneAvailable: true` (`"Mikrofon (ATK N9 PRO dongle)"`)
   - `whisperAvailable: false`
   - `piperAvailable: false`
3. **Exact Root Cause:** In `CalradiaAI.Speech/SpeechSettings.cs`, `SpeechAssetLocator.FindSpeechAssetRoot` evaluated candidate #1 (`builder.Environment.ContentRootPath` = `D:\repo\CalradiaAI-Starter\CalradiaAI.Web`) using:
   ```csharp
   File.Exists(Path.Combine(candidate, "settings.json")) ||
   Directory.Exists(Path.Combine(candidate, "tools", "whisper")) ||
   Directory.Exists(Path.Combine(candidate, "models"))
   ```
   Because Windows NTFS is case-insensitive, the ASP.NET Core C# DTO source folder **`CalradiaAI.Web\Models`** matched `Directory.Exists(candidate/models)` on Candidate #1! `FindSpeechAssetRoot` returned `D:\repo\CalradiaAI-Starter\CalradiaAI.Web` and never reached sibling `D:\repo\CalradiaAI-Starter\CalradiaAI`, causing every relative Whisper/Piper path to resolve inside `CalradiaAI.Web\...` where no binaries or models exist. Additionally, `VoiceSessionService.StartRecording()` collapsed both missing executable and missing model into a single Boolean check (`"Whisper modeli bulunamadı"`).

### Fix Applied
- Replaced the naive directory-marker check in [`CalradiaAI.Speech/SpeechSettings.cs`](../CalradiaAI.Speech/SpeechSettings.cs) with a deterministic **asset-scored resolver** (`SpeechAssetLocator.LoadForCompanionWithReport`) supporting an optional `CALRADIA_SPEECH_ROOT` override and scoring candidates across `contentRoot`, `cwd`, and `AppContext.BaseDirectory` ancestors strictly on **real Whisper/Piper binaries and model files** (a generic `Models` folder containing `.cs` files scores `0`).
- Preserved `CalradiaAI/settings.json` read-only (never modified) and preserved `MicDeviceNumber = 0` untouched.
- Extended [`CalradiaAI.Speech/SpeechServices.cs`](../CalradiaAI.Speech/SpeechServices.cs) and [`CalradiaAI.Web/Services/VoiceSessionService.cs`](../CalradiaAI.Web/Services/VoiceSessionService.cs) with granular Turkish diagnostics distinguishing:
  - `Whisper çalışmaya hazır`
  - `Whisper uygulaması bulunamadı`
  - `Whisper modeli bulunamadı`
  - `Whisper başlatılamadı`
  - `Mikrofon kullanılamıyor`
  - `Piper kullanılamıyor`

---

## 2. Root Cause of F8 Non-Response

### Evidence Collected From Owner's Test Log (`gamebridge_20-12-26-2.log`) & Bannerlord Assemblies
Inspection of `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_20-12-26-2.log` revealed two compounding issues:
1. **Silent rejection when overlay was closed (`01:37:27.011`):** `GameBridge` **did** detect `F8` (`Bas-konuş kaydı başlatılıyor (F8)`), sent `POST /api/voice/start`, and `CalradiaAI.Web` rejected it with `"Whisper modeli bulunamadı"` due to the asset-root bug above. Because no HUD indicator or error toast existed when the overlay was closed, the rejection produced zero visible feedback.
2. **Focused `GauntletLayer` input context while overlay was open (`01:37:13`–`01:37:58`):** When the `F10` overlay was open with `InputRestrictions.SetInputRestrictions(true, InputUsageMask.All)` and `IsFocusLayer = true`, `AdvisorOverlayController` polled only static `TaleWorlds.InputSystem.Input.*` and never queried the active focused `_layer.Input` (`ScreenLayer.Input`, verified as `TaleWorlds.InputSystem.InputContext` in `TaleWorlds.ScreenSystem.dll`).

### Fix Applied
- Updated [`CalradiaAI.GameBridge/AdvisorOverlayController.cs`](../CalradiaAI.GameBridge/AdvisorOverlayController.cs) to inspect **both** global `Input` (`IsKeyDown`, `IsKeyDownImmediate`, `IsKeyPressed`, `IsKeyReleased`) **and** the focused Gauntlet layer's `activeLayer.Input` for push-to-talk, toggle, `ESC`, and modifier keys.
- Added event-driven, rate-limited structured diagnostics in `GameBridgeLogger` (logging F8 press, modifier mismatch, disabled/busy blocks, start submission, backend accept/reject, stop, and completion — never per-frame).
- Guaranteed that a blocked or rejected F8 press is never silently ignored: it immediately displays a concise Turkish error pill on the upper-right HUD and (when the overlay is closed) a Bannerlord lower-left `InformationManager.DisplayMessage` toast.

---

## 3. Actual Verified Resolved Asset Paths & Live Loopback Status

Verified by starting the rebuilt `Release` `CalradiaAI.Web` (`127.0.0.1:5187`) and probing `GET /api/voice/status`:

| Field | Verified Runtime Value |
|---|---|
| `resolvedSpeechRoot` | `D:\repo\CalradiaAI-Starter\CalradiaAI` |
| `whisperExePath` | `D:\repo\CalradiaAI-Starter\CalradiaAI\tools\whisper\whisper-cli.exe` (`whisperExeExists: true`) |
| `whisperModelPath` | `D:\repo\CalradiaAI-Starter\CalradiaAI\models\ggml-small.bin` (`whisperModelExists: true`) |
| `whisperStatusCode` / `whisperStatusTr` | `Ready` / `"Whisper çalışmaya hazır"` (`whisperAvailable: true`) |
| `piperExePath` | `D:\repo\CalradiaAI-Starter\CalradiaAI\tools\piper\piper.exe` (`piperExeExists: true`) |
| `piperVoicePath` | `D:\repo\CalradiaAI-Starter\CalradiaAI\models\tr_TR-dfki-medium.onnx` (`piperVoiceExists: true`) |
| `piperAvailable` / `piperStatusTr` | `true` / `"Piper hazır"` |
| `microphoneAvailable` | `true` (`selectedMicIndex: 0`, `microphoneName: "Mikrofon (ATK N9 PRO dongle)"`) |
| `availableMicrophones` | `[0] Mikrofon (ATK N9 PRO dongle)`, `[1] Mikrofon (High Definition Audio` |

---

## 4. Push-to-Talk Key Detection Evidence

Verified against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.InputSystem.dll` and `TaleWorlds.ScreenSystem.dll`:
- `TaleWorlds.InputSystem.Input.IsKeyDown(InputKey)`, `IsKeyDownImmediate(InputKey)`, `IsKeyPressed(InputKey)`, `IsKeyReleased(InputKey)`
- `TaleWorlds.ScreenSystem.ScreenLayer.Input` (`TaleWorlds.InputSystem.InputContext`) exposing `IsKeyDown(InputKey)`, `IsKeyPressed(InputKey)`, `IsKeyReleased(InputKey)`
- `PushToTalkStateMachine` preserves duplicate key-down protection, missed key-up recovery (`!isKeyDown`), hard max recording duration (`3..120 s`, default `30 s`), and forced cancellation on `ESC`, overlay close, screen transition, campaign end, and module unload.

---

## 5. Upper-Right Native Microphone HUD Implementation

- **Files:** [`CalradiaAI.GameBridge/VoiceHudStateMachine.cs`](../CalradiaAI.GameBridge/VoiceHudStateMachine.cs), [`VoiceHudViewModel.cs`](../CalradiaAI.GameBridge/VoiceHudViewModel.cs), [`VoiceHudController.cs`](../CalradiaAI.GameBridge/VoiceHudController.cs), and [`GUI/Prefabs/CalradiaAIVoiceHud.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIVoiceHud.xml).
- **Placement & non-interference:** Compact dark-slate/antique-gold pill pinned to the upper-right corner (`HorizontalAlignment="Right"`, `VerticalAlignment="Top"`, `MarginRight="26"`, `MarginTop="22"`), attached on its own `GauntletLayer` (`LayerLocalOrder = 3900`) with `IsFocusLayer = false`, `InputRestrictions.ResetInputRestrictions()`, and `DoNotAcceptEvents="true"` / `DoNotPassEventsToChildren="true"` so it never captures mouse/keyboard input or steals focus.
- **Backend-truthful state:** Displays `MIC · Dinleniyor · 00:ss` **only** after `CalradiaAI.Web` confirms recording started; transitions briefly to `Kayıt durduruluyor` / `Dönüştürülüyor` on release then hides cleanly; displays a 4-second crimson error pill (never false active recording) if recording start is rejected; and detaches cleanly on screen change, campaign end, and `Dispose()`.

---

## 6. Native Module-Loaded Notification Implementation

- **Verified Bannerlord API:** `TaleWorlds.Library.InformationManager.DisplayMessage(new InformationMessage(string, Color))` and `MBSubModuleBase.OnBeforeInitialModuleScreenSetAsRoot()`.
- **Files:** [`CalradiaAI.GameBridge/ModIdentity.cs`](../CalradiaAI.GameBridge/ModIdentity.cs) (`ModuleLoadNotifier`) and [`GameBridgeSubModule.cs`](../CalradiaAI.GameBridge/GameBridgeSubModule.cs).
- **Behavior:** Emits `"CalradiaAI v0.3.0.0 — Sefer Danışmanı yüklendi."` in the native lower-left feed once during `OnBeforeInitialModuleScreenSetAsRoot()` (with a guarded one-time fallback in `OnGameStart` for direct-continue launches). Preserves the existing RGL diagnostic line `[CalradiaAI.GameBridge] Modül yüklendi.` verbatim and never throws if `InformationManager` is unavailable.

---

## 7. Updated Version Metadata & Product Identity

Verified `TaleWorlds.Library.ApplicationVersion.FromString("v0.3.0.0")` parses cleanly to `v0.3.0.0`.

| Location | Updated Value |
|---|---|
| [`CalradiaAI.GameBridge/SubModule.xml`](../CalradiaAI.GameBridge/SubModule.xml) | `<Name value="CalradiaAI — Sefer Danışmanı" />`, `<Id value="CalradiaAI.GameBridge" />` (preserved), `<Version value="v0.3.0.0" />`, `<DependedModule Id="Native" DependentVersion="v1.4.8" Optional="false" />`, `<DependedModule Id="Bannerlord.MBOptionScreen" DependentVersion="v5.0.0" Optional="true" />` |
| [`CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj`](../CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj) | `Version`, `AssemblyVersion`, `FileVersion`, `InformationalVersion` = `0.3.0.0`, `Product` = `CalradiaAI — Sefer Danışmanı` |
| [`CalradiaAI.GameBridge/ModIdentity.cs`](../CalradiaAI.GameBridge/ModIdentity.cs) | `DisplayName = "CalradiaAI — Sefer Danışmanı"`, `Version = "0.3.0.0"`, `VersionTag = "v0.3.0.0"` |
| Built DLL VersionInfo | `FileVersion: 0.3.0.0`, `ProductName: CalradiaAI — Sefer Danışmanı` |
| [`CalradiaAI.GameBridge/install-gamebridge.ps1`](../CalradiaAI.GameBridge/install-gamebridge.ps1) | Installs `CalradiaAI v0.3.0.0` including all three Gauntlet prefabs (`CalradiaAIAdvisorOverlay.xml`, `CalradiaAIVoiceHud.xml`, `CalradiaAISettingsOverlay.xml`) and brushes |

---

## 8. Mod Options Architecture & Dependency Decision

- **Bannerlord `v1.4.8.119303` evaluation:** `TaleWorlds.MountAndBlade.Options.OptionsProvider` provides no native mod-settings registration API for community modules. Inspection of `D:\SteamLibrary\...\Modules` confirmed **Mod Configuration Menu v5 (`Bannerlord.MBOptionScreen v5.13.1`, `MCMv5.dll`)** is already installed alongside Harmony, ButterLib, and UIExtenderEx.
- **Zero-dependency dual architecture:**
  1. **Optional MCMv5 Reflection Bridge ([`McmSettingsBridge.cs`](../CalradiaAI.GameBridge/McmSettingsBridge.cs)):** When `MCMv5` is loaded in the Bannerlord AppDomain, registers `CalradiaAI — Sefer Danışmanı` into Bannerlord's native **Mod Options** screen via `BaseSettingsBuilder.Create` with all three groups (`Genel`, `Mikrofon`, `Ses Motoru (Gelişmiş)`). Adds **zero** compile-time or mandatory runtime dependency on Harmony, ButterLib, UIExtenderEx, or MCMv5 (`Optional="true"` in `SubModule.xml`). If MCMv5 is absent, skips cleanly with zero error.
  2. **Built-in Native Gauntlet Settings Screen ([`AdvisorSettingsViewModel.cs`](../CalradiaAI.GameBridge/AdvisorSettingsViewModel.cs) + [`CalradiaAISettingsOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAISettingsOverlay.xml)):** Always reachable via the compact `"Ayarlar"` button inside the `F10` overlay — keeping the main advisor overlay uncluttered while guaranteeing full configuration even without MCMv5.
- **Companion runtime sync & mic test:** Added loopback-only `POST /api/voice/config` (defers cleanly until idle if a recording is active — never mutating an in-flight recording!) and `POST /api/voice/test-mic` (short local NAudio peak check deleting temp WAV in `finally` — never calling Whisper or Gemini).

---

## 9. Configuration Schema & Migration Behavior

- **Location:** `%LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json` (Schema `configVersion: 2`).
- **Migration & Safety:**
  - Losslessly migrates v1 `ui-config.json` (`toggleKey`, `pushToTalkKey`, modifiers, `maxRecordingSeconds`, `voiceOutputEnabled`) while filling v2 defaults (`voiceEnabled: true`, `defaultUseCampaignContext: true`, empty optional mic/path overrides).
  - Preserves compatible unknown fields on save while explicitly dropping secret-like field names (`apiKey`, `secret`, `token`).
  - Writes atomically via `.tmp` + `File.Replace`/`File.Move` (UTF-8 without BOM, zero leftover `.tmp` files).
  - Validates path overrides against illegal characters and length limits; never modifies `CalradiaAI/settings.json` and never exposes or stores `GEMINI_API_KEY`.

---

## 10. Build & Offline Test Totals

- **Release Builds:** **`15/15` projects** built with **`0 warnings, 0 errors`** (including `CalradiaAI.GameBridge` `v0.3.0.0` against real Bannerlord `v1.4.8.119303` DLLs).
- **GameBridge Output Isolation (`CalradiaAI.GameBridge\bin\Release\netstandard2.0`):** Contains ONLY `CalradiaAI.GameBridge.dll`, `CalradiaAI.GameBridge.pdb`, `CalradiaAI.GameBridge.deps.json`, `CalradiaAI.Contracts.dll`, and `CalradiaAI.Contracts.pdb` — zero `TaleWorlds.*`, zero `NAudio.*`, zero `MCMv5.*`, zero WPF assemblies.
- **Automated Offline & Synthetic E2E Tests (`272/272` passing · `0` Gemini API quota spent):**

| Suite | Passed |
|---|---:|
| `CalradiaAI.Tests` | `12/12` |
| `CalradiaAI.Advisor.Tests` | `13/13` |
| `CalradiaAI.Contracts.Tests` | `50/50` |
| `CalradiaAI.GameData.Tests` (incl. live `v1.4.8.119303` read-only XML check) | `19/19` |
| `CalradiaAI.Intelligence.Tests` | `27/27` |
| `CalradiaAI.Web.Tests` | `15/15` |
| `CalradiaAI.GameBridge.Tests` (incl. Phase 8 `6` + Phase 10 `8` + **Phase 10.1 `6`**) | `100/100` |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | `36/36` |
| **Total** | **`272/272`** |

---

## 11. Privacy & Key-Isolation Checks

- `GEMINI_API_KEY` is read exclusively from process environment variables; never exposed in Mod Options, native Settings, `/api/voice/*`, or `ui-config.json`.
- `CalradiaAI/settings.json` is strictly read-only (`SpeechAssetLocator` never writes to it).
- Local microphone test (`POST /api/voice/test-mic`) captures locally, deletes temp WAV in `finally`, and invokes zero Whisper/Gemini calls.
- All `/api/voice/*` endpoints remain strictly loopback-only (`127.0.0.1:5187`, `Cache-Control: no-store`, bounded `4096`-byte body checks).
- Single shared `IAdvisorProvider` (`GeminiHeliumAdvisor`) and `SnapshotStore` remain unchanged in `CalradiaAI.Web`.

---

## 12. Manual In-Game Verification Steps (Owner-Side)

1. Close Bannerlord and the Launcher, and move the existing `Modules\CalradiaAI.GameBridge` folder to a backup location outside `Modules\`.
2. Preview and install the new `v0.3.0.0` module:
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
3. Start `CalradiaAI.Web` with `$env:GEMINI_API_KEY` set (do **not** open WPF) and confirm the startup log reports `Root=D:\repo\CalradiaAI-Starter\CalradiaAI | Whisper=Ready | Piper=True | Mic=True`:
   ```powershell
   dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-build
   ```
4. Launch Bannerlord `v1.4.8.119303`; confirm the Launcher lists **`CalradiaAI — Sefer Danışmanı`** at version **`v0.3.0.0`** (with `Bannerlord.MBOptionScreen` optional).
5. At the Bannerlord main menu, confirm the native lower-left notification **`CalradiaAI v0.3.0.0 — Sefer Danışmanı yüklendi.`** appears once.
6. Open Bannerlord **Mod Options** (if MCMv5 is enabled) and confirm **`CalradiaAI — Sefer Danışmanı`** appears with `Genel`, `Mikrofon`, and `Ses Motoru (Gelişmiş)` groups; test `"Mikrofon Testi"` and confirm audio level feedback appears without calling Gemini.
7. Load a campaign save and press `F10`: confirm the overlay displays `CALRADIA AI — SEFER DANIŞMANI (v0.3.0.0)`, `Ses: Hazır (F8) · Mikrofon (ATK N9 PRO dongle)`, and the compact `"Ayarlar"` button (click `"Ayarlar"` to verify the native fallback settings screen and `"Mikrofonu Test Et"`).
8. Hold `F8` (both with `F10` overlay open and with `F10` overlay closed): confirm the **upper-right `MIC · Dinleniyor · 00:ss`** HUD indicator appears immediately without stealing focus or blocking gameplay, release `F8`, and confirm local Whisper transcription → Gemini Helium live-context answer → Piper Turkish playback complete cleanly.
9. Test `ESC` / `İptal` mid-recording, during transcription, during Gemini waiting, and during Piper playback; confirm the HUD clears and normal gameplay input returns cleanly.
10. Stop `CalradiaAI.Web` temporarily and press `F8`: confirm the upper-right HUD displays a brief **`Web bağlantısı yok`** error pill (never a false recording indicator) and auto-hides after 4 seconds.

---

## 13. Remaining Owner-Side Hardware & Live-Game Verification

The following cannot be proven by offline builds or synthetic tests and remain pending owner confirmation:
- Real microphone capture quality and `whisper-cli.exe` Turkish transcription latency alongside live Bannerlord `v1.4.8.119303`.
- Real `piper.exe` Turkish audio playback mixed with live Bannerlord game audio.
- Visual layout & input-neutrality check of the upper-right `CalradiaAIVoiceHud` pill, native lower-left loaded notification, MCMv5 Mod Options entry, and native Gauntlet `CalradiaAISettingsOverlay` inside Bannerlord.
- Remaining Phase 8 manual edge-case checks (screen changes, long answer scrolling, error states, `ESC`/close focus restoration).
