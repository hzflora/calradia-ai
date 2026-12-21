# CalradiaAI `v0.5.0.0` — Party Progression, Prisoner Recruitment, Live Battle Intelligence, Dual-Model Latency Optimization & Advanced Turkish Speech Recognition

**Release Version:** `v0.5.0.0` (`0.5.0.0` — **Major Release** under the permanent 4-part versioning policy `v0.MAJOR.MEDIUM.SMALL`)  
**Branch:** `develop/gemini-helium`  
**Target Game:** Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`)  
**Date:** `2026-12-21`  
**Verification Scope:** Complete `Release` build across all 15 projects (`0 warnings, 0 errors`, `0` TaleWorlds DLLs copied to output) + all 8 offline automated test suites (**341/341 PASS**, **0 Gemini API quota consumed**). **Owner-side live Bannerlord `v1.4.8.119303` gameplay and live Gemini API verification remain pending manual execution (Section 7).**

---

## 1. Executive Summary

CalradiaAI `v0.5.0.0` delivers six connected architectural workstreams without breaking backward compatibility for Contracts V1–V7, without mutating game state, and without introducing third-party proxies, new mandatory mod dependencies, or dormant `gemini-helium` / Ollama runtime fallbacks:

1. **Party Progression Intelligence (Workstream A):** Live Bannerlord `PartyTroopUpgradeModel` telemetry (Contracts V8 `partyUpgrades`), explicit eligibility states (`EligibleNow`, `InsufficientExperience`, `MissingResources`, `NoUpgradeTargets`, `UnknownEligibility`), XP/gold/item-category (`horse` vs `war_horse`)/perk checks, and composition-aware prioritization via `PartyUpgradeIntelligenceService`.
2. **Prisoner Recruitment Intelligence (Workstream B):** Live Bannerlord `PrisonerRecruitmentCalculationModel` telemetry (Contracts V8 `prisonerRecruitment`), strict separation of `RecruitableNow`, `NotYetRecruitable` (with verified conformity rate & hours ETA), `Restricted` (heroes/tier caps), and `Unknown`, zero fabricated probabilities, and composition-aware recommendations via `PrisonerRecruitmentIntelligenceService`.
3. **Live Battle Intelligence (Workstream C):** Read-only main-thread capture of active combat missions (`Mission.Current`, `DefaultBattleMissionAgentSpawnLogic`, `MapEvent.PlayerMapEvent`, `Team.FormationsIncludingEmpty`) into Contracts V8 `battleContext`, strictly separating campaign-level total forces from currently deployed battlefield units, tracking formations, reinforcements, casualties, terrain, and snapshot freshness, with faster 2.5 s battle cadence + immediate refresh hooks on F10 open / Ask / F8 stop.
4. **Intelligent Deterministic Model Routing (Workstream D):** Overhauled zero-LLM `AdvisorIntentClassifier` preventing Gemma over-routing: simple terminology (including `"Kalkan Duvarı nedir?"` during/after active battles), static single/multi-entity/culture-group troop lookups without strategic synthesis, factual party upgrade lists, factual prisoner lists, simple battle headcounts, and unknown queries without strategic signals route to **Gemini 3.5 Flash-Lite (`gemini-3.5-flash-lite`)**; genuine multi-factor strategic/tactical decisions route to **Gemma 4 26B A4B (`gemma-4-26b-a4b-it`)**.
5. **Gemma 4 26B Latency Optimization (Workstream E):** Switched Gemma 4 26B default `thinkingLevel` from `HIGH` to `MINIMAL`, reserving `HIGH` strictly for complex multi-factor decisions (`BattleTacticalAnalysis` High, `KingdomWarDecision`, `SiegeFeasibility`, and visual screenshots), adding focused prompt profiles (`PartyUpgradeMinimal`, `PartyUpgradeStrategicFocused`, `PrisonerRecruitmentMinimal`, `PrisonerRecruitmentStrategicFocused`, `BattleFactMinimal`, `BattleStrategicFocused`) and per-stage `AdvisorLatencyTelemetry` (`ContextBuildMs`, `QueueWaitMs`, `ProviderRequestMs`, `TotalMs`).
6. **Advanced Turkish Speech Recognition, Semantic Recovery & F10 Confirmation UI (Workstream F):** Verified `whisper-cli.exe` CPU capabilities (`-ojf` full JSON confidence output), upgraded `PcmSpeechDetector` diagnostics (start/end truncation, quiet recording, severe clipping), added Turkish phonetic similarity + domain semantic intent recovery (`TurkishSpeechRecoveryService`, recovering `"Legeda şeyhini salalım mı?"` → `"Lageta şehrine saldırmalı mıyım?"`), enforced 3-axis confidence (acoustic, entity, intent) with medium-confidence user confirmation (`Evet, devam et` / `Hayır, tekrar konuş`) and low-confidence rejection **before spending any Gemini quota**, added a single bounded selective second pass, preserved separate `RawTranscript` and `NormalizedInterpretation` on the same `InteractionId`, and integrated `VoiceConfirmationBanner` cleanly into `CalradiaAIAdvisorOverlay.xml`.

---

## 2. Verified Environment & Bannerlord `v1.4.8.119303` APIs

All runtime APIs were directly verified against the installed `v1.4.8.119303` assemblies (`TaleWorlds.Core.dll`, `TaleWorlds.CampaignSystem.dll`, `TaleWorlds.MountAndBlade.dll`, `TaleWorlds.DotNet.dll`):

- **Party Upgrades (`BannerlordPartyUpgradeAdapter.cs`):** `Campaign.Current.Models.PartyTroopUpgradeModel` (`IsTroopUpgradeable`, `CanPartyUpgradeTroopToTarget`, `GetXpCostForUpgrade`, `GetGoldCostForUpgrade`, `DoesPartyHaveRequiredItemsForUpgrade`, `DoesPartyHaveRequiredPerksForUpgrade`), `TroopRosterElement.Xp`, `CharacterObject.UpgradeTargets`, `CharacterObject.UpgradeRequiresItemFromCategory`, `PartyBase.ItemRoster` (`ItemCategory.CanSubstitute`).
- **Prisoner Recruitment (`BannerlordPrisonerRecruitmentAdapter.cs`):** `Campaign.Current.Models.PrisonerRecruitmentCalculationModel` (`IsPrisonerRecruitable`, `CalculateRecruitableNumber`, `GetConformityNeededToRecruitPrisoner`, `GetConformityChangePerHour`, `GetPrisonerRecruitmentMoraleEffect`), `TroopRosterElement.Xp` (runtime prisoner conformity store).
- **Live Battle (`BannerlordBattleAdapter.cs`):** `Mission.Current` (`CombatType == MissionCombatType.Combat`, `MissionEnded`, `Mode`, `IsFieldBattle`, `IsSiegeBattle`, `TerrainType`, `HasValidTerrainType`, `SceneName`, `CurrentTime`, `Teams`, `PlayerTeam`), `DefaultBattleMissionAgentSpawnLogic` (`BattleSize`, `NumberOfActiveAttackerTroops`, `NumberOfActiveDefenderTroops`, `NumberOfRemainingAttackerTroops`, `NumberOfRemainingDefenderTroops`, `IsSideSpawnEnabled`, `IsSideDepleted`, `IsDeploymentOver`, `GetGeneralCharacterOfSide`), `Team.FormationsIncludingEmpty` (`Formation.CountOfUnits`, `RepresentativeClass`, `ArrangementOrder.OrderEnum`, `GetReadonlyMovementOrderReference().OrderEnum`, `FiringOrder.OrderEnum`, `QuerySystem.*ReadOnly`), and `MapEvent.PlayerMapEvent` + `MapEventSide` (`HealthyTroopCountAtMapEventStart`, `TroopCount`, `StrengthRatio`, `LeaderParty`, `Parties` with `DiedInBattle`/`WoundedInBattle`/`RoutedInBattle`).
- **Installed `whisper-cli.exe`:** Verified CPU-only backends (`ggml-cpu-*.dll`) supporting `-ojf`, `-oj`, `--print-confidence`, `-bs`, `-bo`, `-tp`, `-tpi`, `-nth`, `-lpt`, `-et`, `-nf`, `-sns`, `--prompt`, `--carry-initial-prompt`, `--vad`, and `-ng`. Both local models (`ggml-small.bin`, 487.6 MB; `ggml-large-v3-turbo-q5_0.bin`, 574.0 MB) are present under `CalradiaAI\models\`.

---

## 3. Architecture & Key Changes by Subsystem

| Subsystem | Key Files Added / Modified | Responsibility |
|---|---|---|
| **Contracts V8** | `CalradiaAI.Contracts/PartyBattleSnapshots.cs`, `CampaignSnapshot.cs`, `SnapshotValidation.cs`, `CampaignSnapshotSerializer.cs`, `CalradiaAI.Contracts.csproj` | Schema V8 (`LatestSchemaVersion = 8`, `MaxV8PayloadBytes = 1 MiB`) carrying `partyUpgrades`, `prisonerRecruitment`, `battleContext`; strict V1–V7 isolation & null-vs-zero enforcement; version `0.5.0.0`. |
| **GameBridge Collectors & Adapters** | `PartyUpgradeCollector.cs`, `PrisonerRecruitmentCollector.cs`, `BattleSnapshotCollector.cs`, `BannerlordPartyUpgradeAdapter.cs`, `BannerlordPrisonerRecruitmentAdapter.cs`, `BannerlordBattleAdapter.cs`, `CampaignSnapshotFactory.cs`, `CampaignSnapshotBehavior.cs` | Main-thread read-only adapters + TaleWorlds-free detached collectors; V8 active snapshot publication (4 s campaign cadence, 2.5 s battle cadence, `RequestImmediateRefresh()`). Added `TaleWorlds.DotNet` (`Private="false"`). |
| **Advisor Routing & Latency** | `CalradiaAI.Advisor/Models/AdvisorContextModels.cs`, `Providers/AdvisorExecutionModels.cs`, `Providers/Gemma26BAdvisor.cs`, `Routing/AdvisorIntentClassifier.cs`, `Routing/AdvisorModelRouter.cs`, `Prompting/AdvisorPromptBuilder.cs` | Flash-Lite-first zero-LLM routing, Gemma `MINIMAL` default / selective `HIGH` thinking policy, 6 new focused prompt profiles, `AdvisorLatencyTelemetry`, strict no-Helium fallback. |
| **Web Companion Intelligence & Speech** | `PartyUpgradeIntelligenceService.cs`, `PrisonerRecruitmentIntelligenceService.cs`, `BattleIntelligenceService.cs`, `TurkishSpeechRecoveryService.cs`, `AdvisorContextService.cs`, `InGameAdvisorService.cs`, `ConversationHistoryStore.cs`, `VoiceSessionService.cs`, `SnapshotJsonParser.cs`, `CampaignSnapshotJsonConverter.cs`, `SnapshotStore.cs`, `Program.cs` | Deterministic intelligence reusing single `SharedGameDataRepositoryProvider` (`LoadCount == 1`), V8 ingestion & deep cloning, Turkish speech recovery, 3-axis confidence confirmation (`POST /api/voice/confirm`, `POST /api/voice/reject`), single bounded second pass. |
| **Speech & GameData Normalization** | `CalradiaAI.Speech/PcmSpeechDetector.cs`, `BannerlordTurkishVocabulary.cs`, `SpeechServices.cs`; `CalradiaAI.GameData/Queries/TurkishTextNormalizer.cs` | Audio truncation/quiet/clipping flags, Whisper `-ojf` token probability & `no_speech_prob` parsing with safe malformed-JSON fallback, targeted ≤ 400-char second-pass prompt builder, Turkish phonetic key & similarity scorer. |
| **Native F10 UI & Version Sync** | `CompanionAdvisorClient.cs`, `AdvisorChatMessageModels.cs`, `AdvisorOverlayStateMachine.cs`, `AdvisorOverlayViewModel.cs`, `AdvisorDrawerAnimator.cs`, `AdvisorOverlayController.cs`, `GameBridgeSubModule.cs`, `GUI/Prefabs/CalradiaAIAdvisorOverlay.xml`, `ModIdentity.cs`, `SubModule.xml`, `install-gamebridge.ps1`, `.csproj` files | Native `VoiceConfirmationBanner` (`Evet, devam et` / `Hayır, tekrar konuş`), separate raw transcript + `"CalradiaAI'nin anladığı: ..."` display on user bubbles, responsive drawer height adjustment (`VoiceConfirmationBannerExtraHeight = 68f`), immediate battle refresh hooks, and synchronized `v0.5.0.0` metadata across all active release files. |

---

## 4. Release Build Results (All 15 Projects)

Executed `dotnet restore` + `dotnet build -c Release --no-restore` across all 15 projects (including `CalradiaAI.GameBridge` against installed Bannerlord `v1.4.8.119303`):

| # | Project | Target | Warnings | Errors | Result |
|---:|---|---|---:|---:|---|
| 1 | `CalradiaAI.Contracts` | `netstandard2.0` | 0 | 0 | PASS (`0.5.0.0`) |
| 2 | `CalradiaAI.GameData` | `net8.0` | 0 | 0 | PASS |
| 3 | `CalradiaAI.Intelligence` | `net8.0` | 0 | 0 | PASS |
| 4 | `CalradiaAI.Speech` | `net8.0` | 0 | 0 | PASS |
| 5 | `CalradiaAI.Advisor` | `net8.0` | 0 | 0 | PASS |
| 6 | `CalradiaAI.Web` | `net10.0` | 0 | 0 | PASS (`0.5.0.0`) |
| 7 | `CalradiaAI` (WPF) | `net8.0-windows` | 0 | 0 | PASS (`0.5.0.0`) |
| 8 | `CalradiaAI.GameBridge` | `netstandard2.0` | 0 | 0 | PASS (`0.5.0.0`, 0 TaleWorlds DLLs in output) |
| 9 | `CalradiaAI.Contracts.Tests` | `net10.0` | 0 | 0 | PASS |
| 10 | `CalradiaAI.GameData.Tests` | `net10.0` | 0 | 0 | PASS |
| 11 | `CalradiaAI.Intelligence.Tests` | `net10.0` | 0 | 0 | PASS |
| 12 | `CalradiaAI.Advisor.Tests` | `net10.0` | 0 | 0 | PASS |
| 13 | `CalradiaAI.Tests` | `net8.0-windows` | 0 | 0 | PASS |
| 14 | `CalradiaAI.Web.Tests` | `net10.0` | 0 | 0 | PASS |
| 15 | `CalradiaAI.GameBridge.Tests` | `net10.0` | 0 | 0 | PASS |

---

## 5. Offline Automated Test Results (All 8 Suites — 0 Gemini API Quota)

| Suite | Passed | Total | New `v0.5.0.0` Coverage |
|---|---:|---:|---|
| `CalradiaAI.Contracts.Tests` | **61** | 61 | +4 V8 tests (round-trip, `SnapshotStore` deep clone, V1–V7 isolation/rejection, null-vs-zero, 1 MiB cap) |
| `CalradiaAI.GameData.Tests` | **25** | 25 | Existing synthetic + live `v1.4.8.119303` catalog & Unicode tests preserved |
| `CalradiaAI.Intelligence.Tests` | **27** | 27 | Existing composition & runtime Hero tests preserved |
| `CalradiaAI.Advisor.Tests` | **28** | 28 | +3 suites: 30+ question Flash-Lite vs Gemma routing matrix, Gemma `MINIMAL` vs `HIGH` policy + `AdvisorLatencyTelemetry`, 6 focused prompt profiles & no-Helium verification |
| `CalradiaAI.Tests` | **14** | 14 | +1 suite: `PcmSpeechDetector` truncation/clipping/quiet diagnostics, `SpeechServices.ParseWhisperJsonFull` (`-ojf` + malformed fallback), targeted ≤ 400-char 2nd-pass prompt |
| `CalradiaAI.Web.Tests` (C#) | **19** | 19 | +1 E2E suite: `PartyUpgradeIntelligenceService`, `PrisonerRecruitmentIntelligenceService`, `BattleIntelligenceService`, `TurkishSpeechRecoveryService` (all 6 real-world Turkish cases incl. `"Legeda şeyhini salalım mı?"` → `"Lageta şehrine saldırmalı mıyım?"`), `POST /api/voice/confirm` & `/api/voice/reject` (0 Gemini calls pre-confirm/reject/low-conf, single bounded 2nd pass) |
| `CalradiaAI.GameBridge.Tests` | **131** | 131 | +5 suites: `PartyUpgradeCollector`, `PrisonerRecruitmentCollector`, `BattleSnapshotCollector`, V8 factory & TaleWorlds-free check, F10 `VoiceConfirmationBanner` state/layout/XML + `v0.5.0.0` version sync |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | **36** | 36 | All DOM/accessibility/XSS/Phase 6 checks preserved |
| **TOTAL** | **341** | **341** | **100% PASS · 0 Gemini API requests** |

---

## 6. Verified Release Artifact Inventory & SHA-256 Checksums

| Artifact | Size (Bytes) | FileVersion | SHA-256 |
|---|---:|---|---|
| `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll` | 316,928 | `0.5.0.0` | `138EC4F32436C5FD37983185F13F9C2A35FF3B38D8EB9ADA0AACF0E7DFD2E857` |
| `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll` | 104,960 | `0.5.0.0` | `22B879E99570220C34577949DCA4CFA1670F1A6B3117AF22C5E04687B2B040EA` |
| `CalradiaAI.GameBridge\SubModule.xml` | 899 | `v0.5.0.0` | `DBF619E0E8CE6F49C198FAF9B74285998E4CEE4D94D9C94DE497CB10D5465B12` |
| `CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml` | 7,024 | — | `431373E2C4641CB672CC80DFCE4DFAB1AF7C3FBD32839350DDBF9380395FFA22` |
| `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml` | 31,680 | — | `2A224FD4248CBF76B2197DD25801275F0176CC070ACC55FCA29E6F11179C305C` |
| `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml` | 3,030 | — | `91792700C148B6DAD27EBF72A4E63CB33CCB6FDAA4993042EA651F2A277F7A78` |
| `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml` | 3,673 | — | `84F21DEC1EBBA178A57133F8BB3292B6890D4428E05AF7F4A2D6D2119985CC2B` |
| `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml` | 17,577 | — | `E68C24E13BF76D923DE51C74CB4F890D4EBA5A7F1689BD99C0824B5EE89336AD` |
| `CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Web.dll` | 531,456 | `0.5.0.0` | `A7E27D5EB658AE1AC4C220E1287D964FD1AB6A19C6492D4E83BB66DFC0413447` |
| `CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Advisor.dll` | 449,024 | `1.0.0.0` | `555148797432D34ED67C8C71D8E3F461AC168EE72DEB1AC09B9D6ABE72B9CB80` |
| `CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Speech.dll` | 137,216 | `1.0.0.0` | `543DE01505DE6BB9D79710CFEC9BA130C688C179A54913B9FC5BAAA3EA5B8134` |
| `CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.GameData.dll` | 251,904 | `1.0.0.0` | `B9FB84319CBB605CD1E9BDA9AFB97CE6DB341D3612D8DAA8CD44FE608A8EF2B0` |
| `CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Intelligence.dll` | 75,776 | `1.0.0.0` | `2B81F94DF7C1FF294E9DC2CA1DF073A1039B4E01932397F3E00266C1C16E9571` |
| `CalradiaAI\bin\Release\net8.0-windows\CalradiaAI.dll` | 75,264 | `0.5.0.0` | `9CBD3C273873391C6EA5547549770C42A4CCA771C55F9E7D0CEBF18E15A97C7A` |

---

## 7. Remaining Owner-Side Manual Verification Checklist (Bannerlord `v1.4.8.119303`)

Phase 10 remains `[~]` in `ROADMAP.md` until the repository owner executes and confirms the following real-game checks after deploying `v0.5.0.0`:

- [ ] **A. Release Identity & Startup:** Launcher shows `CalradiaAI — Sefer Danışmanı` `v0.5.0.0`; lower-left notification displays `CalradiaAI v0.5.0.0 — Sefer Danışmanı yüklendi.`; `GET http://127.0.0.1:5187/api/health` returns `version: "0.5.0.0"`, `latestSchemaVersion: 8`, `maxV8PayloadBytes: 1048576`.
- [ ] **B. Party Upgrade Readiness:** Ask `"Şu an hangi askerlerimi yükseltebilirim?"` (verify Flash-Lite routing + exact ready count matching Bannerlord Party screen, including blocked `war_horse`/perk troops) and `"Ordumun dengesi için önce hangi askerleri yükseltmeliyim?"` (verify Gemma `MINIMAL` routing + composition-grounded advice).
- [ ] **C. Prisoner Recruitment:** With mixed ready/not-ready/hero prisoners, ask `"Hangi esirler şu an orduma katılabilir?"` (Flash-Lite) and `"Piyade eksiğim için hangi esirleri almalıyım?"` (Gemma `MINIMAL`); confirm zero invented probabilities and zero mutation of prisoner roster.
- [ ] **D. Live Battle Intelligence:** Enter an active field or siege battle, open F10 or press F8, ask `"Şu an sahada kaç askerim var?"` (Flash-Lite) and `"Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?"` (Gemma `HIGH`); verify campaign totals vs deployed counts match the live battle HUD and game remains completely read-only.
- [ ] **E. Advanced Turkish Speech & F10 Confirmation:** Hold F8 and speak a city assault query (e.g., `"Lageta şehrine saldırmalı mıyım?"`) plus a short mechanic question (`"Kalkan Duvarı nedir?"`); verify `-ojf` logs, raw vs normalized bubble display, `VoiceConfirmationBanner` (`Evet, devam et` / `Hayır, tekrar konuş`) when medium confidence occurs, and Piper TTS playback / F8-ESC interruption.

---

## Installation & Deployment (PowerShell)

> **Release:** CalradiaAI **`v0.5.0.0`** (Bannerlord `v1.4.8.119303` / Compile Changeset `119303`)  
> **Before running:** Completely close **Mount & Blade II: Bannerlord**, **TaleWorlds Launcher**, any running **`CalradiaAI.Web`** (`dotnet` hosting port `5187`), and any running **`CalradiaAI`** WPF process.  
> **Safety guarantees:** Never overwrites user `settings.json`, `ui-config.json`, `GEMINI_API_KEY`, `%LOCALAPPDATA%\CalradiaAI\GameData`, logs, or Bannerlord saves. Creates a timestamped backup under `%LOCALAPPDATA%\CalradiaAI\Backups\Bannerlord\`, detects duplicate/ambiguous `CalradiaAI*` module folders, copies only the 8 explicit Release artifacts (no wildcards), and verifies every copied file by exact SHA-256 hash.

```powershell
$ErrorActionPreference = 'Stop'

$repoRoot = 'D:\repo\CalradiaAI-Starter'
$gameRoot = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$modulesRoot = Join-Path $gameRoot 'Modules'
$destModule = Join-Path $modulesRoot 'CalradiaAI.GameBridge'

# 1. Verify Bannerlord and CalradiaAI.Web / WPF processes are closed
$runningBl = Get-Process -Name 'Bannerlord*','TaleWorlds*' -ErrorAction SilentlyContinue
if ($runningBl) {
    $names = ($runningBl | Select-Object -ExpandProperty ProcessName -Unique) -join ', '
    throw "Kapatılması gereken Bannerlord süreci çalışıyor: $names. Önce oyunu ve başlatıcıyı kapatın."
}
$runningWeb = Get-CimInstance Win32_Process -Filter "Name = 'dotnet.exe' OR Name = 'CalradiaAI.Web.exe' OR Name = 'CalradiaAI.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -match 'CalradiaAI\.Web|CalradiaAI\.exe' }
if ($runningWeb) {
    $pids = ($runningWeb | Select-Object -ExpandProperty ProcessId) -join ', '
    throw "Kapatılması gereken CalradiaAI.Web / WPF süreci çalışıyor (PID: $pids). Güncellemeden önce durdurun."
}

# 2. Validate Bannerlord v1.4.8.119303 installation
$nativeManifest = Join-Path $modulesRoot 'Native\SubModule.xml'
$packageInfo = Join-Path $gameRoot 'package_info.txt'
$clientDll = Join-Path $gameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'
foreach ($req in @($nativeManifest, $packageInfo, $clientDll)) {
    if (-not (Test-Path -LiteralPath $req -PathType Leaf)) {
        throw "Geçerli Bannerlord kurulumu bulunamadı: $req"
    }
}
$nativeXml = [xml](Get-Content -LiteralPath $nativeManifest -Raw)
if ($nativeXml.Module.Id.value -ne 'Native' -or
    $nativeXml.Module.Version.value -ne 'v1.4.8' -or
    (Get-Content -LiteralPath $packageInfo -Raw) -notmatch '(?m)^Compile Changeset:\s*119303\s*$') {
    throw 'Bu kurulum yalnızca Bannerlord v1.4.8.119303 içindir.'
}

# 3. Detect duplicate / ambiguous CalradiaAI module folders
$calradiaFolders = @(Get-ChildItem -LiteralPath $modulesRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*CalradiaAI*' })
$ambiguousFolders = @($calradiaFolders | Where-Object { $_.Name -ne 'CalradiaAI.GameBridge' })
if ($ambiguousFolders.Count -gt 0) {
    $ambList = ($ambiguousFolders | ForEach-Object { $_.FullName }) -join '; '
    throw "Modules altında yinelenen/belirsiz CalradiaAI klasörü bulundu: $ambList. Kurulum öncesi taşıyın veya temizleyin."
}

# 4. Exact Release v0.5.0.0 artifact manifest (explicit paths, zero wildcards)
$deployItems = @(
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll'
        Target = Join-Path $destModule 'bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll'
        Sha256 = '138EC4F32436C5FD37983185F13F9C2A35FF3B38D8EB9ADA0AACF0E7DFD2E857'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll'
        Target = Join-Path $destModule 'bin\Win64_Shipping_Client\CalradiaAI.Contracts.dll'
        Sha256 = '22B879E99570220C34577949DCA4CFA1670F1A6B3117AF22C5E04687B2B040EA'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\SubModule.xml'
        Target = Join-Path $destModule 'SubModule.xml'
        Sha256 = 'DBF619E0E8CE6F49C198FAF9B74285998E4CEE4D94D9C94DE497CB10D5465B12'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml'
        Target = Join-Path $destModule 'GUI\Brushes\CalradiaAIAdvisorBrushes.xml'
        Sha256 = '431373E2C4641CB672CC80DFCE4DFAB1AF7C3FBD32839350DDBF9380395FFA22'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml'
        Target = Join-Path $destModule 'GUI\Prefabs\CalradiaAIAdvisorOverlay.xml'
        Sha256 = '2A224FD4248CBF76B2197DD25801275F0176CC070ACC55FCA29E6F11179C305C'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml'
        Target = Join-Path $destModule 'GUI\Prefabs\CalradiaAIFloatingButton.xml'
        Sha256 = '91792700C148B6DAD27EBF72A4E63CB33CCB6FDAA4993042EA651F2A277F7A78'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml'
        Target = Join-Path $destModule 'GUI\Prefabs\CalradiaAIVoiceHud.xml'
        Sha256 = '84F21DEC1EBBA178A57133F8BB3292B6890D4428E05AF7F4A2D6D2119985CC2B'
    },
    @{
        Source = Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml'
        Target = Join-Path $destModule 'GUI\Prefabs\CalradiaAISettingsOverlay.xml'
        Sha256 = 'E68C24E13BF76D923DE51C74CB4F890D4EBA5A7F1689BD99C0824B5EE89336AD'
    }
)

# 5. Pre-verify every Release source artifact and its SHA-256 hash
foreach ($item in $deployItems) {
    if (-not (Test-Path -LiteralPath $item.Source -PathType Leaf)) {
        throw "Eksik Release çıktısı: $($item.Source). Önce 'dotnet build CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release' çalıştırın."
    }
    $srcHash = (Get-FileHash -LiteralPath $item.Source -Algorithm SHA256).Hash
    if ($srcHash -ne $item.Sha256) {
        throw "Kaynak SHA-256 uyuşmadı: $($item.Source)`nBeklenen: $($item.Sha256)`nBulunan:  $srcHash"
    }
}

# 6. Timestamped backup of existing CalradiaAI.GameBridge module (if present)
if (Test-Path -LiteralPath $destModule) {
    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupRoot = Join-Path $env:LOCALAPPDATA 'CalradiaAI\Backups\Bannerlord'
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    $backupDest = Join-Path $backupRoot "CalradiaAI.GameBridge_pre-v0.5.0.0_$timestamp"
    if (Test-Path -LiteralPath $backupDest) {
        throw "Yedek hedefi zaten mevcut: $backupDest"
    }
    Move-Item -LiteralPath $destModule -Destination $backupDest
    Write-Host "Yedek alındı: $backupDest" -ForegroundColor Cyan
}

# 7. Create clean module directory structure and copy exact v0.5.0.0 files
New-Item -ItemType Directory -Path (Join-Path $destModule 'bin\Win64_Shipping_Client') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $destModule 'GUI\Brushes') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $destModule 'GUI\Prefabs') -Force | Out-Null

foreach ($item in $deployItems) {
    Copy-Item -LiteralPath $item.Source -Destination $item.Target -Force
    $dstHash = (Get-FileHash -LiteralPath $item.Target -Algorithm SHA256).Hash
    if ($dstHash -ne $item.Sha256) {
        throw "Kopyalanan dosya SHA-256 doğrulaması başarısız: $($item.Target)`nBeklenen: $($item.Sha256)`nBulunan:  $dstHash"
    }
    Write-Host "DOĞRULANDI [SHA-256] $($item.Target)" -ForegroundColor Green
}

# 8. Confirm zero TaleWorlds DLLs in deployed module and verify v0.5.0.0 FileVersion
$leakedTw = @(Get-ChildItem -LiteralPath (Join-Path $destModule 'bin\Win64_Shipping_Client') -Filter 'TaleWorlds*.dll' -ErrorAction SilentlyContinue)
if ($leakedTw.Count -gt 0) {
    throw 'Modül klasöründe istenmeyen TaleWorlds DLL dosyası tespit edildi!'
}
$installedVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $destModule 'bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll')).FileVersion
if ($installedVer -ne '0.5.0.0') {
    throw "Kurulan DLL sürümü beklenenden farklı: $installedVer"
}

Write-Host "`nCalradiaAI v0.5.0.0 GameBridge kurulumu başarıyla tamamlandı ve doğrulandı!" -ForegroundColor Green
Write-Host "Sonraki adım: GEMINI_API_KEY ortam değişkeni tanımlıyken CalradiaAI.Web sunucusunu başlatın:" -ForegroundColor Yellow
Write-Host "  dotnet run --project `"$repoRoot\CalradiaAI.Web\CalradiaAI.Web.csproj`" -c Release --no-build"
```
