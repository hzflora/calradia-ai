# CalradiaAI — Phase 10 Follow-up: Turkish Speech Recognition, Multi-Entity Troop Resolution, Settlement Assault Intelligence & Interruptible Voice Playback

**Report Date:** `2026-12-20`  
**Branch:** `develop/gemini-helium` (baseline `76d3b85`, synced with `origin/develop/gemini-helium`)  
**Target Bannerlord Version:** `v1.4.8.119303` (`Compile Changeset: 119303`)  
**Active Advisor Provider:** Shared `IAdvisorProvider` / `GeminiHeliumAdvisor` (`gemini-helium`, zero Gemini quota consumed during automated tests)  
**Phase Status:** Phase 10 remains `[~]` (implementation and offline/live-catalog automated tests complete; awaiting owner-side live gameplay verification of Turkish speech recognition, Poros/settlement intelligence, and F8/ESC playback interruption)

---

## 1. Root Causes Identified

Real-game Phase 10 testing verified the complete native voice loop (`F8 → Recording → Whisper → Gemini Helium → F10 → Piper`) and surfaced four distinct architectural gaps:

1. **Missing Bannerlord Turkish Whisper vocabulary (`Workstream A`):**
   - Spoken query `"Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?"` was transcribed by `whisper-cli.exe` (`ggml-small.bin`) as `"valandiya ... eşkiya ..."`.
   - Inspection of `SpeechSettings` and `SpeechServices.BuildWhisperArguments` showed `WhisperPrompt` defaults to `""`, so `whisper-cli.exe` ran without `--prompt` despite natively supporting both `--prompt` and `--carry-initial-prompt`.
2. **Troop entity resolution & multi-entity catalog lookup gaps (`Workstreams B & C`):**
   - `StaticGameDataRetriever` previously only supported exact case-sensitive `StringId`, exact Turkish lowercase phrase match, and exact culture phrase match—lacking diacritic folding (`eşkiya` → `Eşkıya`), centralized Bannerlord phonetic/transcription aliases (`valandiya` / `Vlandia` → `Vlandiya`), bounded fuzzy matching, and multi-entity splitting (`/`, `,`, `ve`).
   - Direct inspection of live Bannerlord `v1.4.8.119303` `gamedata.json` confirmed two critical facts:
     - `vlandian_vanguard` (`Vlandiya Öncüsü`, Tier 5 Cavalry) has **0** direct upgrade targets.
     - `Eşkıya` maps to **4** distinct active `CombatTroop` definitions (`mountain_bandits_chief` → `vlandian_champion`, `gangster_1` → `gangster_2`, `betting_fraud_thug_male` → none, `betting_fraud_thug_female` → none), requiring explicit Turkish clarification rather than an arbitrary selection.
3. **Zero live settlement, garrison, militia, siege, or diplomacy telemetry (`Workstream E`):**
   - Query `"Poros şehrine saldırsam alabilir miyim?"` returned the same missing-data answer both inside Poros and away from Poros because Contracts V5 (`CampaignSnapshot`) captured only player identity, gold, regular roster, and prisoner roster—zero world/settlement state (`Settlement.All`, `Town.GarrisonParty`, `Settlement.Militia`, `Town.GetWallLevel()`, `SiegeEvent`, `FactionManager.IsAtWarAgainstFaction`, `MainParty.CurrentSettlement`, `MainParty.Army`).
4. **No playback-layer-only interruption or safe ESC interception (`Additional Workstream`):**
   - `VoiceSessionService` previously exposed only full-session `CancelAsync()`, which cancelled the entire interaction and marked the F10 history entry `Cancelled`, while pressing `F8` during active Piper playback was blocked as busy and pressing `ESC` while F10 was closed fell through to Bannerlord's native pause/main menu.

---

## 2. Workstream A — Bannerlord-Aware Turkish Speech Recognition

### Verified `whisper-cli.exe` Capabilities
Direct inspection of `CalradiaAI\tools\whisper\whisper-cli.exe --help` confirmed:
- `-l LANG, --language LANG` (explicit `-l tr` always emitted)
- `--prompt PROMPT` (initial prompt, max `n_text_ctx/2` tokens)
- `--carry-initial-prompt` (optional carry flag)
- `-ng, --no-gpu` (CPU-only default preserved)
- Existing local `ggml-small.bin` model preserved unchanged (`487,601,967` bytes).

### Domain Vocabulary Design & Limits
- Added [`CalradiaAI.Speech/BannerlordTurkishVocabulary.cs`](../CalradiaAI.Speech/BannerlordTurkishVocabulary.cs) with `ISpeechVocabularyProvider` and `BannerlordTurkishVocabularyProvider`:
  - Strictly bounded to `MaxWhisperPromptLength = 400` characters, comma-delimited, deduplicated, preserving Turkish UTF-8 characters (`İ`, `ı`, `ş`, `ğ`, `ü`, `ö`, `ç`).
  - **Priority 1:** Core factions/cultures (`Bannerlord`, `Kalradya`, `Vlandiya`, `Batanya`, `Sturgiya`, `Kuzait`, `Aseray`, `İmparatorluk`).
  - **Priority 2:** Core military, troop-progression, and settlement terms (`birlik`, `asker`, `eşkıya`, `haydut`, `öncü`, `Vlandiya Öncüsü`, `Dağ Haydutları`, `piyade`, `süvari`, `okçu`, `mızraklı`, `arbaletçi`, `birlik ağacı`, `yükseltme`, `terfi`, `kültür`, `sefer`, `ordu`, `garnizon`, `milis`, `kuşatma`, `şehir`, `kale`).
  - **Priority 3:** At most `MaxCuratedDynamicTerms = 12` curated dynamic terms supplied by the `CalradiaAI.Web` composition root (current settlement, sample live towns, and verified Turkish culture labels)—never dumping the 1,583-troop catalog and keeping `CalradiaAI.Speech` decoupled from `GameData` and Bannerlord DLLs.
- Added `WhisperUseDomainVocabulary = true` in [`CalradiaAI.Speech/SpeechSettings.cs`](../CalradiaAI.Speech/SpeechSettings.cs) so untouched user `settings.json` files with `WhisperPrompt: ""` automatically receive the bounded Bannerlord vocabulary while honoring explicit user overrides.
- Added `ISpeechProcessRunner` seam and automatic single-retry fallback in [`CalradiaAI.Speech/SpeechServices.cs`](../CalradiaAI.Speech/SpeechServices.cs): if a legacy Whisper binary reports an unknown `--prompt` / `--carry-initial-prompt` option, `TranscribeAsync` retries cleanly without prompt flags and records `LastPromptFallbackNote`.
- **Raw Transcript Preservation:** `SpeechServices.CleanTranscript` strips only `[...]` / `(...)` sound markers; raw Whisper output (`RawTranscript`) is never globally autocorrected before reaching F10 conversation history.

---

## 3. Workstreams B & C — Multi-Entity Troop Resolution & Upgrade Query Routing

### Turkish Normalization & Centralized Domain Aliases
- Created [`CalradiaAI.GameData/Queries/TurkishTextNormalizer.cs`](../CalradiaAI.GameData/Queries/TurkishTextNormalizer.cs):
  - `tr-TR` lowercase normalization (`İ → i`, `I → ı`), diacritic folding (`ı→i`, `ş→s`, `ğ→g`, `ü→u`, `ö→o`, `ç→c`), apostrophe case-suffix stripping (`Poros'un` → `Poros`), conservative Turkish inflection stem variants, and Damerau-Levenshtein edit distance/similarity.
  - Centralized `DomainTokenAliases` table applied **only** inside entity resolution (never rewriting raw user text), mapping verified transcription/spelling variants (`valandiya`/`vlandia` → `vlandiya`, `battania`/`battanya` → `batanya`, `sturgia` → `sturgiya`, `khuzait` → `kuzait`, `aserai` → `aseray`, `empire` → `imparatorluk`, inflected `eşkıya`/`öncü`/`haydut` forms).

### 5-Stage Cached Entity Resolver (Zero Duplicate Database)
- Created [`CalradiaAI.GameData/Queries/TroopEntityResolver.cs`](../CalradiaAI.GameData/Queries/TroopEntityResolver.cs) directly over the existing singleton `ITroopRepository` (`SharedGameDataRepositoryProvider.LoadCount == 1`), building normalized lookup dictionaries once on construction:
  1. **Exact:** Case-sensitive `StringId` or exact canonical TR/EN troop/culture name (`Confidence = 1.0`).
  2. **StrongNormalized (Turkish case):** `tr-TR` case-insensitive exact match (`0.98`).
  3. **StrongNormalized (diacritic-folded):** Diacritic-insensitive match (`eşkiya` → `Eşkıya`, `vlandiya oncusu` → `Vlandiya Öncüsü`, `0.96`).
  4. **Alias:** Centralized domain alias + Turkish inflection stem matching (`valandiya öncüsü` → `Vlandiya Öncüsü` [`vlandian_vanguard`], `valandiya` alone → Culture `vlandia`, `0.90–0.93`).
  5. **ProbableFuzzy:** Bounded token-overlap + Damerau-Levenshtein (`MaxAllowedEditDistance = 2`, `MinFuzzyConfidence = 0.78`, `MinFuzzyDisambiguationMargin = 0.08`). Ties within margin emit `EntityMatchKind.Ambiguous`.
- **Explicit Ambiguity:** Multiple active combat troops sharing a name (e.g., all 4 real `Eşkıya` units in `v1.4.8.119303`) always return `EntityMatchKind.Ambiguous` with real catalog candidates and a Turkish clarification prompt—never arbitrarily picking one.
- **Multi-Entity Questions:** `ResolveQuestion` strips trailing upgrade intent clauses on a working copy and splits on unambiguous separators (`/`, `,`, and `ve` when not inside a single troop name), resolving each entity independently and preserving valid matches during partial resolution.

### Full-Catalog Upgrade Routing & Graph Integrity
- Hardened [`CalradiaAI.GameData/Queries/UpgradeTreeService.cs`](../CalradiaAI.GameData/Queries/UpgradeTreeService.cs) to deduplicate duplicate direct upgrade edges (`DuplicateUpgradeTargetReference` diagnostic) alongside existing cycle-safe traversal and unresolved-target diagnostics.
- Updated [`CalradiaAI.Web/Services/StaticGameDataRetriever.cs`](../CalradiaAI.Web/Services/StaticGameDataRetriever.cs) to execute `TroopEntityResolver` against the **complete** GameData catalog before broad culture expansion (so `"valandiya öncüsü"` resolves directly to `vlandian_vanguard` instead of flooding with generic Vlandia culture troops) and **never** filters by the player's current party roster.
- Updated [`CalradiaAI.Advisor/Models/AdvisorContextModels.cs`](../CalradiaAI.Advisor/Models/AdvisorContextModels.cs) and [`CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs`](../CalradiaAI.Advisor/Prompting/AdvisorPromptBuilder.cs) to surface `VarlikCozumleme` traces, strictly distinguish direct upgrades (`StatikDogrudanHedefler`) from descendants (`Ulasilabilir`), distinguish zero direct upgrades from unresolved entities, and explicitly state that absence from the player's party never means a troop does not exist.

---

## 4. Workstream E — Settlement Intelligence & Assault Feasibility (Contracts V6)

### Verified Bannerlord `v1.4.8.119303` APIs
Direct reflection against `TaleWorlds.CampaignSystem.dll` verified every field and property before coding:
- `Settlement.All` (`MBReadOnlyList<Settlement>` — 53 towns + 67 castles = 120 fortified settlements across Calradia)
- `Settlement.Town` (field, inherits `Fief`), `Settlement.Culture` (field), `Settlement.MilitiaPartyComponent` (field), `Settlement.Militia` (property), `Settlement.IsTown`, `Settlement.IsCastle`, `Settlement.OwnerClan`, `Settlement.MapFaction`, `Settlement.Parties`, `Settlement.IsUnderSiege`, `Settlement.SiegeEvent`
- `Town.GarrisonParty` (`Fief`), `Town.GetWallLevel()`, `Town.FoodStocks`
- `SiegeEvent.GetSiegeEventSide(BattleSideEnum)` → `ISiegeEventSide.GetInvolvedPartiesForEventType(MapEvent.BattleTypes.Siege)` + `SiegeEngines.DeployedSiegeEngines`
- `FactionManager.IsAtWarAgainstFaction(IFaction, IFaction)`
- `MobileParty.MainParty.CurrentSettlement`, `PartyBase.CalculateCurrentStrength()`, `PartyBase.NumberOfHealthyMembers`, `MobileParty.MainParty.Army` (`TotalManCount`, `TotalHealthyMembers`, `CalculateCurrentStrength()`, `Parties.Count`).

### Contracts V6 & Main-Thread World Collector
- Extended `CalradiaAI.Contracts` (`netstandard2.0`, zero external dependencies) with backward-compatible **Schema V6** (`MaxV6PayloadBytes = 512 KiB`; V1–V5 wire shapes, strict whitelists, and size limits 100% preserved):
  - [`CalradiaAI.Contracts/WorldContextSnapshot.cs`](../CalradiaAI.Contracts/WorldContextSnapshot.cs) (`WorldContextSnapshot`, `AttachedArmySnapshot`, `SettlementStatusSnapshot`).
  - Strict `null` (unavailable/uncollected) vs numeric `0` (verified empty garrison/militia) preservation across `SnapshotValidator`, `CampaignSnapshotSerializer`, `SnapshotJsonParser`, `CampaignSnapshotJsonConverter`, and `SnapshotStore.CloneSnapshot`.
- Added [`CalradiaAI.GameBridge/WorldContextCollector.cs`](../CalradiaAI.GameBridge/WorldContextCollector.cs) (TaleWorlds-free, unit-tested) and [`CalradiaAI.GameBridge/BannerlordWorldContextAdapter.cs`](../CalradiaAI.GameBridge/BannerlordWorldContextAdapter.cs) (read-only main-thread capture inside `CampaignSnapshotBehavior` every 4 s; active snapshots publish as V6, `mainMenu` stays V1).

### Deterministic Settlement Resolution & Assault Evaluation
- Created [`CalradiaAI.Web/Services/SettlementIntelligenceService.cs`](../CalradiaAI.Web/Services/SettlementIntelligenceService.cs) wired into [`AdvisorContextService.cs`](../CalradiaAI.Web/Services/AdvisorContextService.cs):
  - Resolves explicitly named settlements (`Poros`, `poros`, `POROS`, `Poros'u`, `Poros'un`, `Poroz`) across ALL live fortified settlements **independently of player proximity**.
  - Resolves location-relative queries (`"Şu an bulunduğum şehri..."`, `"Bu kaleyi..."`) via `CurrentSettlementId` only when no settlement was explicitly named—never substituting `CurrentSettlement` for an explicitly named city.
  - Evaluates attacking strength (player party + attached allied army when present) vs defending strength (garrison + militia + stationed lord parties + wall level + active siege state + war/ownership diplomacy) into transparent qualitative categories (`Favorable`, `HighRisk`, `Unfavorable`, `InsufficientLiveData`, `DiplomaticRestriction`, `InvalidOrUnresolvedTarget`) without inventing win percentages or guaranteed outcomes.
  - Emits explicit `MissingFieldsTr`, snapshot UTC timestamp, age, and staleness flags into Section `5b) YERLESIM & SALDIRI / SAVUNMA DEGERLENDIRMESI` of `AdvisorPromptBuilder`.

---

## 5. Additional Workstream & Workstream D — Interruptible Playback, Safe F8/ESC & F10 Transparency

### Playback-Layer Cancellation (`CalradiaAI.Web` + `CalradiaAI.Speech`)
- Added dedicated `_activePlaybackCts` / `_activePlaybackSessionId` and `StopPlaybackAsync()` (`POST /api/voice/stop-playback`) in [`CalradiaAI.Web/Services/VoiceSessionService.cs`](../CalradiaAI.Web/Services/VoiceSessionService.cs):
  - Immediately cancels active `WaveOutEvent` playback (releasing audio devices and disposing temporary TTS WAV) and cancels in-progress Piper synthesis without cancelling or erasing the completed Gemini text answer.
  - Transitions cleanly to `Idle` (`"Seslendirme durduruldu."`) while keeping the `ConversationHistoryStore` entry `Completed` with full text preserved.
  - Idempotent on repeated calls; starting a new recording or cancelling always tears down any prior playback session so an older session can never continue.

### Safe F8 & ESC Interruption (`CalradiaAI.GameBridge`)
- Added [`CalradiaAI.GameBridge/PlaybackInterruptCoordinator.cs`](../CalradiaAI.GameBridge/PlaybackInterruptCoordinator.cs) (pure, TaleWorlds-free) and `PushToTalkStateMachine.SuppressUntilKeyRelease()`:
  - **F8 during active speech:** Immediately sends `POST /api/voice/stop-playback`, suppresses PTT until physical F8 release (neither press nor release starts/stops microphone recording), shows concise `"Seslendirme durduruldu."` notification (never a recording-start notification), and permits normal push-to-talk on the next separate F8 press.
  - **ESC during active speech:** Added [`CalradiaAI.GameBridge/SpeechInterruptLayer.cs`](../CalradiaAI.GameBridge/SpeechInterruptLayer.cs) (native Bannerlord `ScreenLayer` at `LocalOrder = 4500`, attached **only** while `IsVoiceSpeaking && !IsOpen && !IsSettingsOpen`). Keeps `IsFocusLayer = false` and `InputRestrictions.ResetInputRestrictions()` so WASD/mouse gameplay remains normal while listening; overrides `EarlyProcessEvents(InputType)` to consume ESC (`_usedInputs |= InputType.Key` + `Input.ClearKeys()`) before Bannerlord's map/mission layers open the pause menu. Detached immediately once speech stops so idle ESC behavior is 100% untouched. When F10 overlay is open while speaking, ESC stops playback first while keeping F10 and the completed answer visible.

### F10 Transparency (`Workstream D`)
- Extended the single existing `ConversationHistoryStore` (`ConversationEntry.ResolutionSummaryTr`), `InGameAdvisorService.BuildResolutionSummaryTr`, `CompanionAdvisorClient`, and `AdvisorOverlayStateMachine.FormatConversationTimeline`:
  - Preserves raw Whisper transcript verbatim (`Sen: ...`) and displays resolved canonical troop/ambiguity/settlement metadata right below it without duplicating the history store.

---

## 6. Build & Automated Verification Results (0 Gemini Quota Consumed)

### Release Builds (`15/15` Passed, `0 Warnings`, `0 Errors`)
- `CalradiaAI.Contracts`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`, `CalradiaAI.Advisor`, `CalradiaAI.Speech`, `CalradiaAI.Web`, `CalradiaAI` (WPF), `CalradiaAI.GameBridge` (`v1.4.8.119303` — clean output containing only `CalradiaAI.GameBridge.dll` and `CalradiaAI.Contracts.dll`, zero TaleWorlds/NAudio/WPF/MCM leakage), plus all 7 C# test projects.

### Offline Automated Test Suites (`293/293` Passed)

| Test Suite | Result | New Coverage Added |
|---|---:|---|
| `CalradiaAI.Advisor.Tests` | **13/13 PASS** | Prompt grounding, truncation, denominators, static-vs-live rules |
| `CalradiaAI.Contracts.Tests` | **53/53 PASS** | +3 V6 `WorldContextSnapshot` round-trip, `null` vs `0`, V1–V5 strict isolation |
| `CalradiaAI.GameData.Tests` | **24/24 PASS** | +5 Turkish normalizer, alias/fuzzy, `Eşkıya` ambiguity, `/ , ve` multi-entity, duplicate-edge dedup, live `v1.4.8.119303` `"valandiya öncüsü / eşkiya"` check |
| `CalradiaAI.Intelligence.Tests` | **27/27 PASS** | Deterministic army composition & live dataset timing (`17.2 µs/analysis`) |
| `CalradiaAI.Tests` | **13/13 PASS** | +1 Bannerlord Turkish Whisper vocabulary, 400-char bound, 1,583-troop exclusion, unsupported `--prompt` fallback, raw transcript preservation |
| `CalradiaAI.Web.Tests` | **16/16 PASS** | +1 full-catalog multi-entity upgrade routing (7 cases) + settlement/Poros assault feasibility (all 18 scenarios) with fake Gemini advisor |
| `CalradiaAI.GameBridge.Tests` | **111/111 PASS** | +5 interruptible playback F8/ESC (all 9 cases), F10 raw+resolved timeline, V6 `WorldContextCollector` round-trip |
| `CalradiaAI.Web.Tests/roster-viewer.test.cjs` | **36/36 PASS** | Dashboard DOM & XSS-safe regression suite |
| **Total** | **293/293 PASS** | **0 Gemini API quota consumed** |

---

## 7. Performance & Known Limitations

- **Performance:** `TroopEntityResolver` pre-indexes normalized/folded keys once at Web startup (`ITroopRepository` loads once: `147 ms` load, `4 ms` index). `BannerlordWorldContextAdapter` reads ~120 fortified settlements once per 4-second tick on Bannerlord's main thread and hands immutable DTOs to the non-blocking background `SnapshotPublisher`.
- **Known Limitations:**
  - `SettlementIntelligenceService` relies on live V6 snapshots from `CalradiaAI.GameBridge`; older V1–V5 snapshots accurately report `WorldContextUnavailable` instead of fabricating defense numbers.
  - Real microphone acoustics (`ggml-small.bin`), live Bannerlord `v1.4.8.119303` `Settlement.All` runtime values, and in-game `SpeechInterruptLayer` ESC consumption require owner-side live gameplay confirmation after reinstalling the newly built Release `CalradiaAI.GameBridge.dll`.

---

## 8. Owner-Side Manual Gameplay Verification Checklist

### Step 0 — Reinstall Updated Release GameBridge DLL & Start Companion
1. Close Bannerlord completely, reinstall the freshly built `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll` and `CalradiaAI.Contracts.dll` (via `install-gamebridge.ps1`), then start `CalradiaAI.Web` from `CalradiaAI.Web/`.
2. Verify `GET http://127.0.0.1:5187/api/voice/status`, `GET http://127.0.0.1:5187/api/advisor/status`, and `GET http://127.0.0.1:5187/api/health` (`latestSchemaVersion: 6`, `maxV6PayloadBytes: 524288`).
3. Launch Bannerlord `v1.4.8.119303` and load an existing campaign. Confirm `GET http://127.0.0.1:5187/api/snapshot/latest` reports `schemaVersion: 6` with populated `worldContext.settlements`.

### Part A — Turkish Speech Recognition & Multi-Entity Troop Upgrade Checks
1. Ask typed: `Vlandiya öncüsü hangi birliklere yükseltilebilir?`
2. Repeat via **F8** push-to-talk; inspect raw transcript (`Sen: ...`) and `Tespit edilen birlik: Vlandiya Öncüsü (vlandian_vanguard)` in **F10**.
3. Verify canonical resolution succeeds even if Whisper produces minor spelling variations (`valandiya`, `eşkiya`).
4. Ask: `Eşkıya hangi birliklere yükseltilebilir?` — confirm Turkish ambiguity clarification listing real catalog candidates (`mountain_bandits_chief`, `gangster_1`, etc.).
5. Ask: `Vlandiya öncüsü / eşkıya hangi birliklere yükseltilebilir?` — confirm BOTH entities are handled independently without discarding the valid one.
6. Test a troop NOT present in the player's current party (e.g., `Vlandiya Hafif Süvarisi hangi birliklere yükseltilebilir?`).
7. Ask an army composition question (`Ordumun mevcut kompozisyonu nasıl?`) and verify live campaign data still works alongside unified voice+typed F10 history.

### Part B — Settlement Intelligence & Poros Assault Feasibility Checks
1. Note Poros's current owner, garrison, militia, and war status in-game.
2. While physically **inside Poros**, ask `Poros şehrine saldırsam alabilir miyim?` — verify F10 shows `Hedef yerleşim: Poros (town_ES3)`, snapshot age, player force, garrison/militia counts, diplomacy/war status, and qualitative risk (no fabricated percentages).
3. Move **away from Poros** (map or another town) and ask `Poros şehrine saldırsam alabilir miyim?` again — verify it still resolves to `Poros (town_ES3)` with consistent live world data.
4. Ask `Şu an bulunduğum şehri ele geçirebilir miyim?` inside another town — verify location-relative resolution picks your current town.
5. Ask `Poros'un garnizonu ne kadar güçlü?` and `Ordum Poros'u kuşatmak için yeterli mi?` (typed and via F8).
6. If possible, test during an active siege and verify siege attacker/defender/engine data updates on the next 4 s snapshot.

### Part C — Interruptible Voice Playback & Safe F8/ESC Checks
1. Trigger a spoken answer via F8 so Piper starts speaking.
2. Press **F8** while Piper is speaking — verify audio stops **immediately**, `"Seslendirme durduruldu."` appears, NO microphone recording starts on press or release, and the completed answer stays visible in F10.
3. Press and hold **F8** again after playback stopped — verify normal push-to-talk recording starts cleanly.
4. Trigger another spoken answer with F10 closed; press **ESC** while Piper is speaking — verify audio stops immediately and Bannerlord's pause/main menu does **NOT** open.
5. With Piper silent and F10 closed, press **ESC** — verify Bannerlord's normal main menu opens unchanged.

### Log & `InteractionId` Troubleshooting Commands
```powershell
# Latest Web companion logs (Whisper exit/prompt, Advisor context, Playback stop, InteractionId)
Get-ChildItem "$env:LOCALAPPDATA\CalradiaAI\Logs\Web" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 | Get-Content -Tail 80

# Filter by a specific InteractionId (e.g., v-a1b2c3d4e5)
Select-String -Path "$env:LOCALAPPDATA\CalradiaAI\Logs\Web\*.log" -Pattern '\[Interaction:v-' | Select-Object -Last 40

# Latest GameBridge logs (V6 snapshot publish, PTT/ESC interruption events)
Get-ChildItem "$env:LOCALAPPDATA\CalradiaAI\Logs\GameBridge" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 | Get-Content -Tail 60
```
