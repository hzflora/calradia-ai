# Phase 8 — Native In-Game UI Integration Implementation Report

**Date:** `2026-12-19`  
**Repository:** `https://github.com/hzflora/calradia-ai`  
**Branch:** `feature/phase-8-native-ingame-ui` (branched from Gemini `main` @ `2929eb9478a7358b2fa6c1c0f40a792442d087d3`; `origin/ollama-pre-gemini` untouched @ `4c5d202d5b6252a3b7f030ce426b3eb1974952fb`)  
**Target Game Version:** Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`)  
**Active Advisor Provider:** Google Gemini Helium (`gemini-helium`) via shared `IAdvisorProvider`

---

## 1. Architecture Alternatives Evaluated

### Runtime Boundary Constraints Verified Against Installed Game
- Bannerlord `v1.4.8.119303` executes modules on a `netstandard2.0` / `.NET Framework 4.7.2`-compatible runtime without WPF, ASP.NET Core, or `.NET 8`/`.NET 10` assemblies.
- `CalradiaAI.GameData` (`net8.0`), `CalradiaAI.Intelligence` (`net8.0`), `CalradiaAI.Advisor` (`net8.0`), and `CalradiaAI.Web` (`net10.0`) run in the local loopback companion process (`http://127.0.0.1:5187`), which owns the single `SnapshotStore` and single `SharedGameDataRepositoryProvider`.
- Embedding or parenting a WPF desktop window over Bannerlord was rejected outright because it is neither native nor focus-safe in Direct3D fullscreen/borderless environments.

### Comparison Matrix

| Criterion | Option A (Selected): Native Gauntlet Overlay + Existing Local Companion (`CalradiaAI.Web`) | Option B: Native Gauntlet Overlay + Direct Gemini Client Inside `CalradiaAI.GameBridge` |
|---|---|---|
| **Runtime Compatibility** | `CalradiaAI.GameBridge` remains clean `netstandard2.0` with **zero extra NuGet packages** and zero assembly conflict risk inside Bannerlord | Would require duplicating `GeminiHeliumAdvisor` & `AdvisorPromptBuilder` into `netstandard2.0` or bundling JSON/HTTP NuGet DLLs into `Modules\`, risking version collisions with community mods |
| **Shared Code & Zero Duplication** | Single `IAdvisorProvider` / `GeminiHeliumAdvisor` in `CalradiaAI.Advisor` (`net8.0`, 0 NuGet deps) shared by both WPF and `CalradiaAI.Web`; single `SnapshotStore` and `SharedGameDataRepositoryProvider` | Duplicates Gemini HTTP/error/truncation/history logic across `netstandard2.0` and `net8.0`, and still requires `CalradiaAI.Web` for `AdvisorContextEnvelope` (two network hops) |
| **`GEMINI_API_KEY` Handling** | Read strictly from process environment variable by `CalradiaAI.Web` (`GeminiHeliumAdvisor`); key never enters Bannerlord process, `ui-config.json`, `settings.json`, logs, or UI | Would require Steam/Bannerlord itself to inherit `GEMINI_API_KEY`, expanding secret exposure to the game process and third-party mods |
| **Bannerlord Main-Thread Impact** | Sub-millisecond hotkey check and `Queue<Action>` drain in `OnApplicationTick`; all HTTP I/O runs asynchronously off the main thread | Same async requirement, plus TLS/JSON serialization overhead inside the game process |
| **Failure Handling** | Graceful Turkish offline/timeout/cancellation/quota messages when `CalradiaAI.Web` or internet is unavailable; never crashes Bannerlord | Fails similarly on offline internet; still fails context lookup if `CalradiaAI.Web` is down |
| **Separate Visible Desktop App Required?** | **No visible WPF window required** once verified in-game (only background/console `CalradiaAI.Web` companion; WPF kept temporarily as fallback for voice/screenshot) | Still requires `CalradiaAI.Web` for GameData/Intelligence context anyway |
| **External Mod Dependencies** | **None** — pure Native TaleWorlds Gauntlet UI (no UIExtenderEx, Harmony, ButterLib, or MCM) | Same |

**Selected Architecture:** **Option A** — native Bannerlord `v1.4.8.119303` Gauntlet UI overlay inside `CalradiaAI.GameBridge`, communicating exclusively over loopback (`http://127.0.0.1:5187`) with `CalradiaAI.Web` hosting the single shared `IAdvisorProvider` (`GeminiHeliumAdvisor`) from `CalradiaAI.Advisor`.

> **Development vs. Final User Experience Boundary:** In this first vertical slice, `CalradiaAI.Web` runs as a local background/console companion process started alongside Bannerlord, while the WPF application remains available as a temporary fallback (including F8 Whisper STT, Piper TTS, and optional screenshot capture). The long-term objective remains eliminating the separate visible WPF window once the native overlay and voice workflows are verified in real gameplay.

---

## 2. Evidence from Actual Bannerlord `v1.4.8.119303` Assemblies

All TaleWorlds UI APIs and Gauntlet assets were verified directly via reflection and XML inspection against `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`:

- **Verified UI Assemblies (`Private="false"`, zero DLLs copied to output):**
  - `TaleWorlds.InputSystem.dll` (`Input.IsKeyPressed`, `Input.IsKeyDown`, `InputKey.F10`, `InputKey.Escape`, `InputKey.LeftAlt`/`RightAlt`/`LeftControl`/`RightControl`/`LeftShift`/`RightShift`)
  - `TaleWorlds.ScreenSystem.dll` (`ScreenManager.TopScreen`, `ScreenManager.FocusedLayer`, `ScreenManager.TrySetFocus`, `ScreenManager.TryLoseFocus`, `ScreenBase.AddLayer`/`RemoveLayer`/`HasLayer`, `InputRestrictions.SetInputRestrictions`/`ResetInputRestrictions`)
  - `TaleWorlds.Library.dll` (`ViewModel`, `DataSourceProperty`, `InputUsageMask.All`)
  - `TaleWorlds.GauntletUI.dll` & `TaleWorlds.GauntletUI.Data.dll` (`EditableTextWidget`, `RichTextWidget`, `ScrollablePanel`, `ScrollbarWidget`, `ButtonWidget`, `TextWidget`, `ListPanel`, `BrushWidget`)
  - `TaleWorlds.Engine.GauntletUI.dll`:
    - **Verified `v1.4.8.119303` Constructor:** `GauntletLayer(String name, Int32 localOrder, Boolean shouldClear)` *(differs from older Bannerlord tutorials that passed `(int, string, bool)`)*
    - **Verified `v1.4.8.119303` Movie API:** `GauntletMovieIdentifier LoadMovie(String movieName, ViewModel dataSource)` and `Void ReleaseMovie(GauntletMovieIdentifier identifier)`
    - **Verified Input Focus Check:** `Boolean IsFocusedOnInput()`
- **Verified Native Brushes, Sprites & Fonts (`Modules\Native\GUI\Brushes\*.xml`):**
  - Fonts: `Galahad`, `FiraSansExtraCondensed-Regular` (Turkish Unicode capable)
  - Brushes/Sprites: `Frame1Brush`, `BlankWhiteSquare_9`, `WhiteFrame_9`, `StdAssets\Popup\divider`, `Popup.Done.Button.NineGrid`, `Popup.Cancel.Button`, `SPChatlog.Checkbox.CombatLog`, `SPChatlog.Scrollbar.Handle`.
- **Verified Community Module Auto-Discovery:** Active modules placing XML files under `GUI\Prefabs\` and `GUI\Brushes\` are automatically discovered by Bannerlord's `UIResourceManager` without UIExtenderEx or Harmony.

---

## 3. Project & Framework Changes

1. **`CalradiaAI.Advisor` (`net8.0`, zero external NuGet dependencies):**
   - Moved [`IAdvisorProvider.cs`](../CalradiaAI.Advisor/Providers/IAdvisorProvider.cs), [`GeminiAdvisorOptions.cs`](../CalradiaAI.Advisor/Providers/GeminiAdvisorOptions.cs), and [`GeminiHeliumAdvisor.cs`](../CalradiaAI.Advisor/Providers/GeminiHeliumAdvisor.cs) into `CalradiaAI.Advisor.Providers` (thread-safe history lock, zero duplicated HTTP/API logic across WPF and Web).
2. **`CalradiaAI` (`net8.0-windows`, WPF temporary fallback):**
   - Removed duplicate `CalradiaAI/Services/IAdvisorProvider.cs` and `CalradiaAI/Services/GeminiHeliumAdvisor.cs`; added `LocalSettings.ToGeminiOptions()`; wired `MainWindow.xaml.cs` to `CalradiaAI.Advisor.Providers`.
3. **`CalradiaAI.Web` (`net10.0`, loopback `127.0.0.1:5187`):**
   - Added [`InGameAdvisorService.cs`](../CalradiaAI.Web/Services/InGameAdvisorService.cs) reusing existing `IAdvisorContextService` (single `SnapshotStore`, single `SharedGameDataRepositoryProvider`) and shared `IAdvisorProvider` with request serialization (`SemaphoreSlim(1, 1)`).
   - Added loopback-only endpoints in [`Program.cs`](../CalradiaAI.Web/Program.cs):
     - `GET /api/advisor/status` (local `CheckAsync` only — **zero Gemini quota consumed** + current campaign freshness status + privacy disclosure).
     - `POST /api/advisor/ask` (bounded `8192` B body, strict UTF-8, `question <= 1000` chars, optional `useCampaignContext`, cancellation propagation, structured Turkish errors).
     - `POST /api/advisor/clear-history` (resets conversation history cleanly).
4. **`CalradiaAI.GameBridge` (`netstandard2.0`, zero external NuGet packages):**
   - Added TaleWorlds-free components (unit-tested in `CalradiaAI.GameBridge.Tests`):
     - [`AdvisorOverlayConfig.cs`](../CalradiaAI.GameBridge/AdvisorOverlayConfig.cs) — configurable hotkey at `%LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json`, defaulting to conflict-free **`F10`** (explicitly excluding `F8` push-to-talk, `F1`–`F7` battle/save keys, and `F12` Steam screenshot).
     - [`InGameMarkdownFormatter.cs`](../CalradiaAI.GameBridge/InGameMarkdownFormatter.cs) — formats Turkish Markdown headings/bullets/bold/code/tables and neutralizes raw `<`/`>` into `‹`/`›` so Gauntlet `RichTextWidget` never fails on angle brackets.
     - [`CompanionAdvisorClient.cs`](../CalradiaAI.GameBridge/CompanionAdvisorClient.cs) — loopback-only (`UseProxy=false`, `AllowAutoRedirect=false`, zero retries) client with zero NuGet deps.
     - [`AdvisorOverlayStateMachine.cs`](../CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs) — pure Turkish state controller.
   - Added Bannerlord `v1.4.8.119303` Gauntlet UI components:
     - [`GUI/Brushes/CalradiaAIAdvisorBrushes.xml`](../CalradiaAI.GameBridge/GUI/Brushes/CalradiaAIAdvisorBrushes.xml)
     - [`GUI/Prefabs/CalradiaAIAdvisorOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml)
     - [`AdvisorOverlayViewModel.cs`](../CalradiaAI.GameBridge/AdvisorOverlayViewModel.cs)
     - [`AdvisorOverlayController.cs`](../CalradiaAI.GameBridge/AdvisorOverlayController.cs)
   - Wired into [`GameBridgeSubModule.cs`](../CalradiaAI.GameBridge/GameBridgeSubModule.cs) and updated [`install-gamebridge.ps1`](../CalradiaAI.GameBridge/install-gamebridge.ps1) to deploy `GUI\Prefabs\` and `GUI\Brushes\` safely.

---

## 4. API & Input Lifecycle Guarantees

- **Campaign-Only Open:** Overlay opens only when a real `Campaign` session is active (`Campaign.Current != null && hasActiveCampaign`) and no external layer is focused on text input (`!ScreenManager.FocusedLayer.IsFocusedOnInput()`).
- **Focus & Input Handoff:** Opening attaches `GauntletLayer("CalradiaAIAdvisorOverlay", 4000, false)`, sets `InputRestrictions.SetInputRestrictions(true, InputUsageMask.All)`, sets `IsFocusLayer = true`, and calls `ScreenManager.TrySetFocus(_layer)`.
- **Guaranteed Clean Release:** Pressing `Escape`, clicking `Kapat`, pressing the toggle key outside text input, switching top screens, ending the campaign (`OnGameEnd`), or unloading the module (`OnSubModuleUnloaded`) cancels in-flight HTTP requests, calls `TryLoseFocus`, `ResetInputRestrictions()`, `ReleaseMovie`, `RemoveLayer`, and `OnFinalize()` — preventing permanent keyboard capture.
- **Main-Thread Safety:** Background HTTP continuations never touch Gauntlet `ViewModel` properties directly; they enqueue actions into a lock-protected queue drained strictly on Bannerlord's main thread inside `OnApplicationTick`.
- **Read-Only Policy:** Zero save mutation (`SyncData` empty), zero troop orders, zero keystroke injection, and zero automatic campaign time-control mutation.

---

## 5. Verification Boundary (6 Levels Explicitly Distinguished)

| Level | Status | Evidence |
|---|---|---|
| **1. Source implementation** | **Done** | Shared `IAdvisorProvider`, Web companion endpoints, Gauntlet XML/brushes, ViewModel, controller, hotkey config, and installer updates implemented |
| **2. Release build (`0w/0e`)** | **Done** | All 14 projects—including `CalradiaAI.GameBridge` compiled against real Bannerlord `v1.4.8.119303` DLLs (0 TaleWorlds DLLs copied)—built cleanly with `0 warnings, 0 errors` |
| **3. Offline automated tests** | **Done (258 / 258 PASS)** | `CalradiaAI.Tests` 12/12, `CalradiaAI.Advisor.Tests` 13/13, `CalradiaAI.Contracts.Tests` 50/50, `CalradiaAI.GameData.Tests` 19/19, `CalradiaAI.Intelligence.Tests` 27/27, `CalradiaAI.Web.Tests` 15/15, `CalradiaAI.GameBridge.Tests` 86/86, `roster-viewer.test.cjs` 36/36 (**0 Gemini API quota consumed**) |
| **4. Synthetic loopback integration tests** | **Done** | `NativeOverlayTests` verified `GameBridge CompanionAdvisorClient ↔ live Kestrel CalradiaAI.Web /api/advisor/status, /ask, /clear-history ↔ FakeIAdvisorProvider` (live V5 context ON/OFF, missing key, HTTP 429, timeout, cancellation, clear-history, XML parsing) |
| **5. Actual Bannerlord `v1.4.8.119303` launch** | **Done (Owner-Reported Manual)** | Repository owner confirmed Bannerlord `v1.4.8.119303` launches cleanly with the updated `CalradiaAI.GameBridge` and `GUI/` assets loaded |
| **6. Actual in-game overlay interaction** | **Partially Verified (Owner-Reported Manual)** | Repository owner confirmed `F10` opens the native Gauntlet overlay, Turkish questions enter and submit cleanly, Gemini Helium returns answers inside the overlay, multiple real army questions gave accurate/coherent responses, and one live army analysis completed in **~1.85 seconds** identifying the lack of infantry for general field battles with an appropriate tactical suggestion. **Remaining unverified scenarios:** `ESC` input release, in-flight cancellation, context-OFF isolation, long-response scrolling, and offline/API-error recovery states |

---

## 5.1 Repository-Owner-Reported Real In-Game Verification (`2026-12-19 / 2026-12-20`)

> **Verification Attribution:** The results below were manually executed and reported by the repository owner in a live Mount & Blade II: Bannerlord `v1.4.8.119303` campaign—not executed by the coding agent.

- **Verified by owner:**
  - Bannerlord `v1.4.8.119303` launches cleanly with the updated `CalradiaAI.GameBridge` module and native Gauntlet `GUI/` assets.
  - Pressing `F10` opens the native Gauntlet overlay directly inside the game.
  - Turkish questions can be typed and submitted from the overlay, and Gemini Helium answers appear inside the native response panel.
  - Multiple real-campaign questions about the active army produced consistently accurate, coherent responses.
  - One live army analysis completed in approximately **1.85 seconds**, accurately identifying the lack of infantry for general field battles and recommending an appropriate tactical response.
- **Explicitly still pending verification (Phase 8 remains `[~]`):**
  - `ESC` close & input-restriction release verification across repeated open/close cycles.
  - Mid-flight `İptal` (cancellation) behavior.
  - `Canlı kampanya bağlamını kullan` OFF isolation in-game.
  - Long-response scrolling in `ScrollablePanel`.
  - Graceful failure states (Web offline, missing key, HTTP 429, timeout) inside live gameplay.

---

## 6. Known Limitations

- **Live In-Game Visual Layout & Focus Tuning Unverified:** Gauntlet XML layout proportions, Turkish glyph rendering in `EditableTextWidget`, scroll wheel behavior in `ScrollablePanel`, and focus handoff have been verified structurally against `v1.4.8.119303` assemblies/brushes and XML parsing, but have **not yet been rendered inside a running Bannerlord window**.
- **Voice (`F8` Whisper/Piper) & Screenshot Still in WPF Fallback:** Native in-game voice and screenshot controls are deferred to Phase 10; the WPF application remains fully operational as a temporary fallback.
- **Companion Process Startup:** `CalradiaAI.Web` currently runs as a separate background/console process (`127.0.0.1:5187`) alongside Bannerlord.

---

## 7. Exact Manual In-Game Verification Steps (For Repository Owner)

1. **Ensure Bannerlord and Launcher are fully closed.**
2. **Back up your existing installed `Modules\CalradiaAI.GameBridge` folder** (do not overwrite in place; `install-gamebridge.ps1` refuses existing targets safely).
3. **Preview and install the updated Phase 8 module (includes `GUI\Prefabs\` and `GUI\Brushes\`):**
   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```
4. **Verify `GEMINI_API_KEY` is set in a fresh PowerShell window and start `CalradiaAI.Web`:**
   ```powershell
   [bool]$env:GEMINI_API_KEY
   dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj
   ```
5. **Launch Bannerlord `v1.4.8.119303`** with `CalradiaAI GameBridge` enabled and load a campaign save.
6. **Verify native in-game overlay behavior:**
   - Press **`F10`** (default configurable hotkey; customize via `%LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json` if desired).
   - Confirm the native Bannerlord-styled overlay opens cleanly, displays the Turkish header, connection/context status (0 Gemini requests consumed on open!), `Canlı kampanya bağlamını kullan` toggle, and free-tier privacy disclosure.
   - Type a Turkish question (e.g. `Ordumun mevcut kompozisyonu nasıl?`), click **`Gönder`**, verify loading status (`Bekleniyor…`), readable formatted response, and scrollbar interaction.
   - Toggle `Canlı kampanya bağlamını kullan` OFF and send a generic Bannerlord question; verify no campaign leak.
   - Test **`İptal`** during an active request (or temporarily stop `CalradiaAI.Web` to confirm graceful offline Turkish error without crashing Bannerlord).
   - Press **`ESC`** (and separately click **`Kapat`**) and confirm mouse/keyboard return cleanly to normal Bannerlord campaign controls with zero stuck input capture.
