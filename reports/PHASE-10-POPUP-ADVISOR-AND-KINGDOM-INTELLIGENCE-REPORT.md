# CalradiaAI — Phase 10 UX Evolution: Animated Floating Advisor Panel & Kingdom Strategic Intelligence

**Date:** `2026-12-21`  
**Branch:** `develop/gemini-helium` (baseline `d68d1a5df6a1825d20b9971a30dd8a26ee30e59a`)  
**Target Game:** Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset 119303`)  
**Dual-Model Architecture Preserved:** Primary Strategic = **Gemma 4 26B A4B (`gemma-4-26b-a4b-it`)** · Fast Advisor = **Gemini 3.5 Flash-Lite (`gemini-3.5-flash-lite`)** · Legacy = **Gemini Helium** (dormant) · Local Ollama deferred on `ollama-pre-gemini`  
**Verification Level:** `15/15` Release builds (`0 warnings, 0 errors`), `325/325` offline automated tests passing (`0` Gemini API quota consumed); awaiting owner live in-game verification in Bannerlord `v1.4.8.119303` (`Phase 10` remains `[~]`).

---

## 1. Executive Summary

This evolution pass upgrades CalradiaAI's native Bannerlord experience and strategic campaign intelligence across four coordinated workstreams:

1. **Compact Upper-Right Floating Advisor Button (Workstream A):** Added a lightweight `122 × 34` Bannerlord-styled floating toggle pill (`CalradiaAIFloatingButton.xml` + `FloatingAdvisorButtonController`) anchored in the upper-right campaign map viewport. It uses a `DoNotAcceptEvents="true"` full-screen passthrough root with `IsFocusLayer = false` and `InputUsageMask.Mouse`, so mouse clicks outside the button pass directly to the campaign map while button clicks toggle the single shared advisor drawer without triggering map movement.
2. **Animated Right-Side Popup Drawer & Message Height Fix (Workstream B):** Replaced the oversized `980 × 820` centered F10 modal with a compact, responsive right-anchored drawer (`560 × 800` default, dynamically adapted to `[460..600] × [620..860]` logical pixels) driven by a pure `AdvisorDrawerAnimator` (`220 ms` cubic ease-out slide+fade open, cubic ease-in slide+fade close). Fixed the real Gauntlet root cause behind giant empty message rectangles by eliminating all `HeightSizePolicy="StretchToParent"` children inside `CoverChildren` message bubbles.
3. **Deterministic F8 / ESC / F10 / Floating-Button Input Priority (Workstream C):** Extracted `InputPriorityResolver` to guarantee deterministic priority: `ESC` stops Piper playback first (without opening Bannerlord's pause menu or closing the drawer), then closes Settings, then triggers the drawer exit animation, then cancels active recording, and otherwise passes straight through to Bannerlord.
4. **Kingdom-Level Strategic Intelligence — Contracts V7 (Workstream D):** Verified Bannerlord `v1.4.8.119303` `Kingdom`, `Army`, `WarPartyComponent`, `StanceLink`, and native `Kingdom.AlliedKingdoms` APIs, extended snapshots compatibly to Schema **V7** (`768 KiB` cap, preserving strict V1–V6 compatibility), added `KingdomIntelligenceService` (reusing `TurkishTextNormalizer.FoldWithApostropheStem`), and introduced `AdvisorIntentType.KingdomWarDecision` with a lean `KingdomStrategicFocused` prompt profile routed strictly to **Gemma 4 26B A4B**.

---

## 2. Floating Advisor Button & ScreenLayer Input Isolation

### 2.1. Visual Design & Placement
- **Prefab:** [`CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIFloatingButton.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIFloatingButton.xml)
- **Placement:** `HorizontalAlignment="Right" VerticalAlignment="Top" MarginRight="18" MarginTop="16"` (`122 × 34` logical pixels). Avoids Bannerlord's bottom-left `MapBar`, bottom-right `MapInfoBar` and `MapNotificationUI`, top-center date/alert banner, and top-left quest indicators.
- **Voice HUD Coordination:** [`CalradiaAIVoiceHud.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIVoiceHud.xml) shifted cleanly to `MarginTop="58" MarginRight="18"` directly below the floating button so recording/processing pills never overlap the toggle button.
- **Tooltip:** Uses verified Bannerlord native `MBInformationManager.ShowHint(string)` (`TaleWorlds.Core.dll`) and `InformationManager.HideTooltip()` (`TaleWorlds.Library.dll`) on `Command.HoverBegin` / `Command.HoverEnd` (`Sefer Danışmanını Aç (F10)` / `Sefer Danışmanını Kapat (F10)`). Zero extra DLL dependencies added.

### 2.2. Verified Gauntlet Hit-Testing & Lifecycle Safety
- **Layer Order:** `CalradiaAIFloatingButton` at `LayerLocalOrder = 3850` (below `CalradiaAIVoiceHud = 3900`, `CalradiaAIAdvisorOverlay = 4000`, `CalradiaAISettingsOverlay = 4100`, `CalradiaAISpeechInterrupt = 4500`).
- **Input Mask:** Verified `TaleWorlds.Library.InputUsageMask`: `Mouse = 3` (`MouseButtons | MouseWheels`) without `BlockEverythingWithoutHitTest (8)`. Combined with `IsFocusLayer = false` and `DoNotAcceptEvents="true"` on the root `<Widget>`, Bannerlord's `GauntletLayer.HitTest()` returns `true` ONLY inside the `122 × 34` `<ButtonWidget>`.
- **Screen Lifecycle:** Attached ONLY when `InputPriorityResolver.ShouldShowFloatingButton` is true (`hasActiveCampaign && !isInMission && !isSettingsOpen && topScreen.GetType().Name == "MapScreen"`). Automatically detached in main menu, loading screens, missions/battles, and Settings modal.

---

## 3. Animated Right-Side Popup Panel & Message Sizing Root Cause

### 3.1. Native Gauntlet APIs & Update-Driven Interpolation
Verified directly against installed Bannerlord `v1.4.8.119303` `TaleWorlds.GauntletUI.dll`:
- `Widget.PositionXOffset` (`float`) for horizontal slide translation from `+SlideTravelDistance` to `0f`.
- `GauntletExtensions.SetGlobalAlphaRecursively(Widget widget, float alphaFactor)` for smooth hierarchical content fade-in/fade-out.
- `Widget.AlphaFactor` (`float`) on `DrawerBackdrop` (`0.0` → `0.24`) for a subtle translucent scrim that preserves campaign-map visibility.
- `MBSubModuleBase.OnApplicationTick(float dt)` passes real frame delta time directly to `AdvisorOverlayController.OnMainThreadTick(bool hasActiveCampaign, float deltaTimeSeconds)` → `AdvisorDrawerAnimator.Step(dt)` (`dt` clamped to `[0, 0.05s]`, `duration = 0.22s`).

### 3.2. ScreenLayer Lifecycle Guarantees
[`AdvisorDrawerAnimator.cs`](../CalradiaAI.GameBridge/AdvisorDrawerAnimator.cs) enforces four strict states (`Closed`, `Opening`, `Open`, `Closing`):
- **Single instance:** Repeated open/toggle inputs during `Opening`/`Open` never attach a second `GauntletLayer`.
- **Safe exit animation:** `RequestClose()` transitions to `Closing` while keeping the `GauntletLayer` attached until `LinearProgress <= 0f` (`ShouldDetachLayerNow == true`), then detaches (`TryLoseFocus`, `ResetInputRestrictions`, `ReleaseMovie`, `RemoveLayer`, `OnFinalize`) and restores normal Bannerlord gameplay controls.
- **Seamless mid-close reversal:** Pressing `F10` or clicking the floating button while `Closing` reverses cleanly in-place (`ReverseToOpen`) on the existing layer without detaching or flickering.
- **Background voice/text continuity:** Closing the drawer never cancels in-flight Whisper/Gemma/Flash-Lite/Piper turns; responses arriving during `Closing` update `AdvisorOverlayStateMachine` and are immediately visible upon reopening.

### 3.3. Root Cause & Fix of Giant Empty Message Bubbles
- **Verified Root Cause:** In Bannerlord's `TaleWorlds.GauntletUI`, placing `<Widget HeightSizePolicy="StretchToParent" Sprite="BlankWhiteSquare_9" />` inside a `<Widget HeightSizePolicy="CoverChildren">` causes `DefaultLayout.MeasureChildren` to measure the `StretchToParent` background child against the enclosing `ScrollablePanel` viewport height (`514px`), forcing every `CoverChildren` message bubble to expand to the full viewport height regardless of text length.
- **Verified Fix:** `ListPanel` inherits directly from `Container : Widget` and natively supports `Sprite` and `Color` properties (`TaleWorlds.GauntletUI.BaseTypes.ListPanel`). In [`CalradiaAIAdvisorOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml), user and assistant bubbles now set `Sprite="BlankWhiteSquare_9"` and `Color="..."` directly on the `<ListPanel HeightSizePolicy="CoverChildren">` container, use `2px` `Fixed`-height top accent bars instead of `StretchToParent` sidebars, and contain **zero** `HeightSizePolicy="StretchToParent"` descendants anywhere inside `ChatMessageList`. An automated XML structural test (`CheckGauntletPrefabLayoutInvariants`) permanently enforces this invariant.

### 3.4. Responsive Drawer Dimensions
`AdvisorDrawerAnimator.ComputeResponsiveDimensions(virtualW, virtualH)` targets `36%` width clamped to `[460, 600]` (further capped at `48%` on narrow screens) and `78%` height clamped to `[620, 860]`:
- `1920 × 1080` virtual canvas: `560–600 × 800–842` (~30–31% width, ~78% height, leaving ~70% of the viewport visible).
- `1280 × 720` virtual canvas: `461 × 620` (compact and unobstructed).
- Independent `ScrollablePanel` (`TimelineContainer`) + `ChatScrollCoordinator` (auto-scrolls when following bottom, preserves scroll when reading older messages, resets on Clear History).

---

## 4. Deterministic Input Priority (F8, ESC, F10, Floating Button)

Implemented in pure, unit-tested [`InputPriorityResolver.cs`](../CalradiaAI.GameBridge/InputPriorityResolver.cs):

| Input | Priority Order | Behavior |
|---|---|---|
| **ESC** | 1. Piper speaking → 2. Settings open → 3. Drawer `Open`/`Opening` → 4. Active PTT recording → 5. Bannerlord passthrough | Stops Piper & consumes ESC (via drawer layer or `SpeechInterruptLayer`) without opening game menu; otherwise closes Settings or triggers drawer exit animation; when closed & idle, preserves Bannerlord's normal ESC menu completely. |
| **F8** | 1. Piper speaking → 2. Idle | Stops active Piper playback and calls `_ptt.SuppressUntilKeyRelease()` so no recording starts; next separate F8 press starts normal PTT recording. |
| **F10** | Single toggle path | Opens or closes the exact same advisor drawer (unless closed while an unrelated Bannerlord text box has focus). Works during Piper playback without cancelling speech. |
| **Floating Button** | Same single toggle path | Opens or closes the exact same advisor drawer without clicking through to the campaign map. |

---

## 5. Kingdom-Level Strategic Intelligence (Bannerlord `v1.4.8.119303` & Contracts V7)

### 5.1. Verified Bannerlord `v1.4.8.119303` Runtime APIs
Directly inspected via reflection against `TaleWorlds.CampaignSystem.dll`:
- `Kingdom.All` (`MBReadOnlyList<Kingdom>`)
- `Kingdom.StringId`, `Name`, `InformalName`, `Culture`, `Leader`, `RulingClan`, `IsEliminated`, `CurrentTotalStrength` (`float`), `Clans`
- `Kingdom.WarPartyComponents` (`MBReadOnlyList<WarPartyComponent>` → `MobileParty.IsActive`, `MemberRoster.TotalManCount`)
- `Kingdom.Armies` (`MBReadOnlyList<Army>` → `Name`, `LeaderParty.LeaderHero.Name`, `Parties.Count`, `TotalManCount`, `TotalHealthyMembers`, `CalculateCurrentStrength()`, `Cohesion`, `AiBehaviorObject as Settlement`)
- `Kingdom.Fiefs` (`MBReadOnlyList<Town>` → `IsTown`, `IsCastle`, `Name`)
- `Kingdom.FactionsAtWarWith` (`MBReadOnlyList<IFaction>`)
- `Kingdom.AlliedKingdoms` (`MBReadOnlyList<Kingdom>`) & `Kingdom.IsAllyWith(Kingdom)` *(verified native `v1.4.8` diplomacy API!)*
- `Kingdom.GetStanceWith(IFaction)` → `StanceLink` (`GetCasualties`, `GetSuccessfulSieges`, `GetDailyTributeToPay`)
- `Clan.PlayerClan` → `Kingdom`, `IsUnderMercenaryService`, `CurrentTotalStrength`

All reads execute strictly on Bannerlord's main thread inside [`BannerlordWorldContextAdapter.cs`](../CalradiaAI.GameBridge/BannerlordWorldContextAdapter.cs) into immutable DTOs normalized by [`WorldContextCollector.cs`](../CalradiaAI.GameBridge/WorldContextCollector.cs).

### 5.2. Schema V7 Contract Compatibility & Data Honesty
- **Version:** `SchemaVersionV7 = 7`, `LatestSchemaVersion = 7`, `MaxV7PayloadBytes = 768 KiB` (`786,432 B`).
- **Strict V1–V6 Compatibility:** V1–V6 payload caps, parsers, serializers, and validators remain unchanged; V6 snapshots strictly reject V7 kingdom fields.
- **`null` vs `0` Distinction:** When `kingdom.Armies == null`, `ActiveArmyCount` stays `null` and `"armies"` is added to `MissingFields`; when `kingdom.Armies.Count == 0`, `ActiveArmyCount` is verified `0`. Same strict separation applies to `Fiefs`, `WarPartyComponents`, `FactionsAtWarWith`, `AlliedKingdoms`, and `CurrentTotalStrength`.
- **SnapshotStore Deep Cloning:** Updated [`SnapshotStore.cs`](../CalradiaAI.Web/Services/SnapshotStore.cs) `CloneWorldContext` to deep-copy all V7 kingdom arrays, armies, and stances atomically.

### 5.3. Named Kingdom Resolution, `KingdomWarDecision` Routing & Context Efficiency
- **[`KingdomIntelligenceService.cs`](../CalradiaAI.Web/Services/KingdomIntelligenceService.cs):** Reuses `TurkishTextNormalizer.FoldWithApostropheStem` and `FoldDiacritics` (zero duplicate normalizers). Resolves official Turkish names/aliases (`Batı İmparatorluğu`, `Batı İmparatorluğu Krallığı`, `Vlandiya`, `Kuzait`, `Aseray`, etc.) AND dynamic live kingdom names independently of player location. Detects genuine ambiguity (e.g., unqualified `"İmparatorluğa savaş açmalı mıyım?"` → `Ambiguous` with Batı/Kuzey/Güney candidates).
- **Routing ([`AdvisorIntentClassifier.cs`](../CalradiaAI.Advisor/Routing/AdvisorIntentClassifier.cs)):** Added `AdvisorIntentType.KingdomWarDecision` (zero LLM calls). War-declaration and kingdom-strength strategy questions ALWAYS route to **Gemma 4 26B A4B**. Simple factual kingdom lookups (`"Vlandiya'nın kaç şehri var?"`) stay on **Gemini 3.5 Flash-Lite** with `LiveFactMinimal`.
- **Token/Context Impact ([`AdvisorPromptBuilder.cs`](../CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs)):** Added dedicated `KingdomStrategicFocused` profile and `KingdomChars` diagnostic tracking. Verified in offline HTTP tests:
  - `"Batı İmparatorluğu'na savaş açmalı mıyım?"` → `Profile=KingdomStrategicFocused`, `CtxChars=Sys:1213/Hist:0/Live:534/GD:0/Settle:0/King:581/Q:41/Total:2403` (~600 tokens total — player + target kingdoms, active wars/alliances/armies/territories, zero full-world settlement dump, zero unrelated static GameData).
  - Unrelated simple queries (`GameMechanic`, `TroopUpgrade`, gold/troop count) → `King:0` (zero prompt bloat).
- **F10 Transparency:** `InGameAdvisorService.BuildResolutionSummaryTr` surfaces concise kingdom grounding notes (`Krallık: Batı İmparatorluğu · Oyuncu: Vlandiya · 2 aktif ordu · 1 savaş · 5 şehir/7 kale · 1.5 sn önce`) in the assistant card's subtle metadata row.

---

## 6. Build & Automated Test Verification (0 Gemini API Quota Consumed)

- **Release Builds (`dotnet restore` + `dotnet build -c Release`):** **15/15 projects succeeded (`0 warnings, 0 errors`)**.
  - `CalradiaAI.GameBridge.dll` = `269,824 B`, `CalradiaAI.Contracts.dll` = `71,168 B`, zero TaleWorlds DLL leakage; all 5 Gauntlet GUI XML assets verified (`install-gamebridge.ps1` updated to deploy `CalradiaAIFloatingButton.xml`).
- **Offline Automated Test Suites (`325/325` PASS, 0 remote Gemini API calls):**

| Test Suite | Result | New Coverage Added |
|---|---:|---|
| `CalradiaAI.Contracts.Tests` | **57/57 PASS** | +4 V7 kingdom schema round-trip, `null` vs `0`, V6 compatibility/rejection, 768 KiB & Unavailable checks |
| `CalradiaAI.Advisor.Tests` | **25/25 PASS** | +3 `KingdomWarDecision` → Gemma routing, `KingdomStrategicFocused` efficiency, Flash-Lite kingdom fact & zero bloat |
| `CalradiaAI.GameData.Tests` | **25/25 PASS** | Full regression including live `v1.4.8.119303` catalog & Turkish Unicode recovery |
| `CalradiaAI.Intelligence.Tests` | **27/27 PASS** | Full regression |
| `CalradiaAI.Tests` (WPF) | **13/13 PASS** | Full regression |
| `CalradiaAI.Web.Tests` | **18/18 PASS** | +1 16-scenario V7 `KingdomIntelligenceService` + `SnapshotStore` + `/api/snapshots` + `/api/advisor/ask` Gemma/Flash-Lite E2E |
| `CalradiaAI.GameBridge.Tests` | **124/124 PASS** | +6 drawer animator lifecycle, mid-close reversal, responsive sizing, F8/ESC/F10 priority matrix, XML no-StretchToParent guard, V7 collector |
| `roster-viewer.test.cjs` | **36/36 PASS** | Full Web dashboard frontend regression |

---

## 7. Manual Gameplay Verification Checklist (Owner)

Before marking Phase 10 `[x]` in `ROADMAP.md`, install the newly built Release `CalradiaAI.GameBridge` via `install-gamebridge.ps1` and verify in live Bannerlord `v1.4.8.119303`:

### A. Floating Button & Animated Drawer UX
1. Launch Bannerlord into an active campaign and confirm the compact `AI | Danışman` floating button appears in the upper-right area without overlapping Bannerlord HUD controls.
2. Hover over the floating button and confirm the native tooltip (`Sefer Danışmanını Aç (F10)`) displays cleanly.
3. Click the floating button and verify the right-side advisor drawer slides in smoothly (~220 ms) from the right edge without covering the full screen.
4. Click `X` on the drawer header and verify the smooth slide-out + fade-out exit animation before layer detachment.
5. Open and close rapidly (including reopening mid-close) and confirm no duplicate layers or stuck transitions occur.
6. Press `F10` to open/close the exact same drawer.
7. While closed, pan/zoom/click on the campaign map and confirm clicks outside the floating button work normally while clicking the button does not move your party.
8. Enter a battle/tavern mission or return to the main menu and confirm the floating button disappears cleanly.

### B. Message Sizing & Conversation Scrolling
9. Ask a short question (e.g., `"Altınım ne kadar?"`) and verify the user & assistant bubbles hug their text tightly with **zero giant empty rectangles**.
10. Ask a long strategic question and verify natural wrapping, readable spacing, and smooth independent scrolling.
11. Scroll up to read older messages, receive a new answer, and verify your scroll position is preserved; scroll back to the bottom and verify auto-scroll resumes; click `Temizle` and verify scroll state resets.
12. Close the drawer while a request is in flight and reopen it; confirm the response was not lost and model badges remain visible.

### C. Input Priority (F8, ESC, F10)
13. Trigger a voice answer with Piper speaking, press `F8` once, and confirm Piper stops immediately without starting a new recording; press `F8` again separately and confirm normal recording starts.
14. While Piper is speaking, press `ESC` (both with drawer closed and open) and confirm Piper stops and Bannerlord's pause menu does NOT open.
15. With Piper silent and drawer open, press `ESC` and confirm the drawer closes with its exit animation without opening the pause menu.
16. With Piper silent and drawer closed, press `ESC` and confirm Bannerlord's normal pause menu opens.

### D. Kingdom Strategic Intelligence
17. Ask `"Batı İmparatorluğu'na savaş açmalı mıyım?"` (via both text and F8 voice) and confirm:
    - Target resolves to `Batı İmparatorluğu` (`empire_w`) regardless of your current map location.
    - Your own kingdom (or independent clan status) is accurately identified.
    - Response routes to **Gemma 4 26B**, cites live military strength, active armies, towns/castles, active wars/alliances, missing fields (if any), and snapshot freshness without fabricating win percentages.
18. Ask a simple factual kingdom question (e.g., `"Vlandiya'nın kaç şehri var?"`) and confirm **Flash-Lite** handles it rapidly with a lean prompt.

---

## 8. Known Limitations

- **Live In-Game Verification Pending:** Visual polish, animation smoothness across arbitrary UI scales/aspect ratios, and live Bannerlord `Kingdom.All` runtime values require owner execution inside Bannerlord `v1.4.8.119303`.
- **Per-Army Troop Type Breakdown:** Bannerlord `Army` exposes aggregate troop/healthy/strength/cohesion/target metrics cleanly without iterating every attached lord party's individual troop-tree roster on every 4-second snapshot tick (avoiding main-thread frame spikes and payload bloat).
- **Non-`MapScreen` Campaign Screens:** The floating button is intentionally scoped to `MapScreen` to stay completely unobtrusive during battles, taverns, inventory, and encyclopedia screens; `F10` and `F8` remain available wherever campaign context is active.

---

## Installation & Deployment (PowerShell)

### 1. Processes to Close Before Installation
1. **Mount & Blade II: Bannerlord** and the Bannerlord Launcher (`Bannerlord`, `Bannerlord.Native`, `TaleWorlds.MountAndBlade.Launcher`) **must be completely closed** before updating files in `Modules\CalradiaAI.GameBridge`.
2. **CalradiaAI.Web** (`CalradiaAI.Web.exe` or `dotnet ... CalradiaAI.Web.dll`) **must be stopped and restarted** after deployment so the companion server loads the updated V7 `CalradiaAI.Contracts.dll`, `CalradiaAI.Advisor.dll`, and `CalradiaAI.Web.dll` binaries (no separate Web copy step is needed—it runs directly from its Release build directory).
3. User configuration (`%LOCALAPPDATA%\CalradiaAI\ui-config.json`), `GEMINI_API_KEY`, `CalradiaAI/settings.json`, Whisper/Piper models, GameData cache, and Bannerlord campaign saves are **never modified or overwritten**.

### 2. Exact Deployment Artifact Manifest (Verified Against Release Outputs)
> Note: `CalradiaAI.GameBridge\install-gamebridge.ps1` intentionally aborts if `Modules\CalradiaAI.GameBridge` already exists (fresh-install guard). Use the update-safe PowerShell script below to back up existing files with a timestamp, deploy the exact 8 GameBridge files without wildcards, and verify every file by SHA-256 hash.

| # | Artifact | Source (`D:\repo\CalradiaAI-Starter\...`) | Destination (`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge\...`) | Release Size & SHA-256 |
|---|---|---|---|---|
| 1 | `CalradiaAI.GameBridge.dll` | `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll` | `bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll` | `269,824 B` · `9CD0D05AD9BDCC7A43B30BC629FC19AC3E1599835EB4E9F3F465F5B1481043F9` |
| 2 | `CalradiaAI.Contracts.dll` | `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll` | `bin\Win64_Shipping_Client\CalradiaAI.Contracts.dll` | `71,168 B` · `2C335432C7B0C082DB7AC85BC8C56D14AE4E125CF569BD89947C08EB98B663E3` |
| 3 | `SubModule.xml` | `CalradiaAI.GameBridge\SubModule.xml` | `SubModule.xml` | `899 B` · `017C68BED1CBE9EE29514E074A546D0D16A52C57EDCA82BD288014B1C813D2FB` |
| 4 | `CalradiaAIAdvisorBrushes.xml` | `CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml` | `GUI\Brushes\CalradiaAIAdvisorBrushes.xml` | `6,029 B` · `C633B6500B32A1125027E5CDCC89FC60A240C118EB55691E90800CB2D22CEAEF` |
| 5 | `CalradiaAIAdvisorOverlay.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml` | `GUI\Prefabs\CalradiaAIAdvisorOverlay.xml` | `24,859 B` · `015370F1AC7CAD98209EAC7D466640ACE16CE345557FA75A53709A08CB4C20A3` |
| 6 | `CalradiaAIFloatingButton.xml` *(new)* | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml` | `GUI\Prefabs\CalradiaAIFloatingButton.xml` | `3,030 B` · `91792700C148B6DAD27EBF72A4E63CB33CCB6FDAA4993042EA651F2A277F7A78` |
| 7 | `CalradiaAIVoiceHud.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml` | `GUI\Prefabs\CalradiaAIVoiceHud.xml` | `3,673 B` · `84F21DEC1EBBA178A57133F8BB3292B6890D4428E05AF7F4A2D6D2119985CC2B` |
| 8 | `CalradiaAISettingsOverlay.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml` | `GUI\Prefabs\CalradiaAISettingsOverlay.xml` | `17,577 B` · `E68C24E13BF76D923DE51C74CB4F890D4EBA5A7F1689BD99C0824B5EE89336AD` |

- **Web Companion Binaries (restart required, no copy needed):**
  - `D:\repo\CalradiaAI-Starter\CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Web.dll` (`411,136 B`, SHA-256 `36CC2AA123D999AF3494B1EB0DE8A9040E1AD3C82C4E2DA60E2ED9860C60F5CC`)
  - `D:\repo\CalradiaAI-Starter\CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Advisor.dll` (`351,232 B`, SHA-256 `F5F7E2980ED7BDE9FA542EBDFC570D1E71EEB539C193679D474A7DC08EC4FE32`)
  - `D:\repo\CalradiaAI-Starter\CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Contracts.dll` (`71,168 B`, SHA-256 `2C335432C7B0C082DB7AC85BC8C56D14AE4E125CF569BD89947C08EB98B663E3`)

### 3. Ready-to-Run Update & Verification Script (PowerShell 5.1+)

```powershell
$ErrorActionPreference = 'Stop'

$RepoRoot    = 'D:\repo\CalradiaAI-Starter'
$GameRoot    = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$ModulesRoot = Join-Path $GameRoot 'Modules'
$TargetMod   = Join-Path $ModulesRoot 'CalradiaAI.GameBridge'

# 1. Abort if Bannerlord or launcher processes are still running
$runningGame = Get-Process -ErrorAction SilentlyContinue | Where-Object {
    $_.ProcessName -match 'Bannerlord|TaleWorlds'
}
if ($runningGame) {
    $names = ($runningGame | Select-Object -ExpandProperty ProcessName -Unique) -join ', '
    throw "Bannerlord süreçleri hâlâ çalışıyor ($names). Güncellemeden önce oyunu ve başlatıcıyı tamamen kapat."
}

# 2. Validate repository, game installation, and detect duplicate/ambiguous CalradiaAI module folders
if (-not (Test-Path -LiteralPath $RepoRoot -PathType Container)) { throw "Repo dizini bulunamadı: $RepoRoot" }
if (-not (Test-Path -LiteralPath $ModulesRoot -PathType Container)) { throw "Bannerlord Modules dizini bulunamadı: $ModulesRoot" }

$matchingMods = @(Get-ChildItem -LiteralPath $ModulesRoot -Directory | Where-Object { $_.Name -match 'Calradia' })
if ($matchingMods.Count -gt 1) {
    $found = ($matchingMods | Select-Object -ExpandProperty Name) -join ', '
    throw "Modules altında birden fazla CalradiaAI klasörü bulundu ($found). Belirsizlik nedeniyle işlem durduruldu."
}
if ($matchingMods.Count -eq 1 -and $matchingMods[0].Name -ne 'CalradiaAI.GameBridge') {
    throw "Beklenmeyen CalradiaAI modül klasörü adı: $($matchingMods[0].Name). İşlem durduruldu."
}

# 3. Exact narrow file-by-file deployment manifest (no wildcards)
$fileMap = @(
    @{ Src = 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll'; Dst = 'bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll' }
    @{ Src = 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll';  Dst = 'bin\Win64_Shipping_Client\CalradiaAI.Contracts.dll' }
    @{ Src = 'CalradiaAI.GameBridge\SubModule.xml';                                        Dst = 'SubModule.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml';             Dst = 'GUI\Brushes\CalradiaAIAdvisorBrushes.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml';             Dst = 'GUI\Prefabs\CalradiaAIAdvisorOverlay.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml';             Dst = 'GUI\Prefabs\CalradiaAIFloatingButton.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml';                   Dst = 'GUI\Prefabs\CalradiaAIVoiceHud.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml';            Dst = 'GUI\Prefabs\CalradiaAISettingsOverlay.xml' }
)

foreach ($entry in $fileMap) {
    $srcPath = Join-Path $RepoRoot $entry.Src
    if (-not (Test-Path -LiteralPath $srcPath -PathType Leaf)) {
        throw "Gerekli Release dosyası eksik: $srcPath (Önce Release derlemesi çalıştırın)."
    }
}

# 4. Timestamped backup of any existing destination files (never deletes existing module or user config)
$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backupRoot = Join-Path $env:LOCALAPPDATA "CalradiaAI\Backups\Bannerlord\CalradiaAI.GameBridge_$timestamp"
$backedUp = 0

foreach ($entry in $fileMap) {
    $dstPath = Join-Path $TargetMod $entry.Dst
    if (Test-Path -LiteralPath $dstPath -PathType Leaf) {
        $bakPath = Join-Path $backupRoot $entry.Dst
        $bakDir  = Split-Path -Parent $bakPath
        if (-not (Test-Path -LiteralPath $bakDir -PathType Container)) {
            New-Item -ItemType Directory -Path $bakDir -Force | Out-Null
        }
        Copy-Item -LiteralPath $dstPath -Destination $bakPath -Force
        $backedUp++
    }
}
if ($backedUp -gt 0) {
    Write-Host "Yedek alındı ($backedUp dosya): $backupRoot" -ForegroundColor Cyan
}

# 5. Copy exact files and verify every single SHA-256 hash
foreach ($entry in $fileMap) {
    $srcPath = Join-Path $RepoRoot $entry.Src
    $dstPath = Join-Path $TargetMod $entry.Dst
    $dstDir  = Split-Path -Parent $dstPath
    if (-not (Test-Path -LiteralPath $dstDir -PathType Container)) {
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    }

    Copy-Item -LiteralPath $srcPath -Destination $dstPath -Force

    $srcHash = (Get-FileHash -LiteralPath $srcPath -Algorithm SHA256).Hash
    $dstHash = (Get-FileHash -LiteralPath $dstPath -Algorithm SHA256).Hash
    if ($srcHash -ne $dstHash) {
        throw "SHA-256 doğrulaması başarısız: $($entry.Dst) (Kaynak=$srcHash, Hedef=$dstHash)"
    }
    Write-Host ("OK  {0}  SHA256={1}" -f $entry.Dst, $dstHash) -ForegroundColor Green
}

Write-Host "`nCalradiaAI.GameBridge dağıtımı ve SHA-256 doğrulaması başarıyla tamamlandı." -ForegroundColor Green
```

### 4. Restart & Verify CalradiaAI.Web Companion

```powershell
# Stop any previous CalradiaAI.Web instance if running, then start the newly built Release binary:
$webProcs = Get-Process -Name 'CalradiaAI.Web' -ErrorAction SilentlyContinue
if ($webProcs) {
    $webProcs | Stop-Process -Force
    Start-Sleep -Seconds 1
}

# Start CalradiaAI.Web in Release mode (uses existing GEMINI_API_KEY environment variable):
dotnet run --project D:\repo\CalradiaAI-Starter\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-build
```

In a second PowerShell window, verify Web V7 readiness (`latestSchemaVersion` must report `7` and `maxV7PayloadBytes` must report `786432`):

```powershell
Invoke-RestMethod -Uri 'http://127.0.0.1:5187/api/health' | Select-Object status, latestSchemaVersion, maxV7PayloadBytes, connectionStatus
```
