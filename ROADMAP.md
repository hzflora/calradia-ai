# CalradiaAI — Project Roadmap (Inception to Final Release)

> **Single Source of Truth:** This document tracks CalradiaAI's complete lifecycle—from its initial local voice/vision prototype to the intended final release—grounded strictly in repository source code, Git history, automated test suites, implementation reports, and explicitly attributed manual verification results.

| Roadmap Metadata | Value |
|---|---|
| **Last Updated** | `2026-12-21` |
| **Repository** | `https://github.com/hzflora/calradia-ai` (`develop/gemini-helium` active long-lived dev branch; Gemini `main` @ `2929eb9`; pre-Gemini `origin/ollama-pre-gemini` preserved @ `4c5d202`) |
| **Target Environment** | Windows 11 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset: 119303`) · C# / .NET (`net8.0`, `net8.0-windows`, `net10.0`, `netstandard2.0`) · Active Advisor: Dual-Model Google API (`gemma-4-26b-a4b-it` primary strategic + `gemini-3.5-flash-lite` fast via `AdvisorModelRouter` / `GEMINI_API_KEY`; legacy `gemini-helium` dormant; local Ollama deferred on `ollama-pre-gemini`) |
| **User-Facing Language** | Turkish (UI, advisor answers, user guidance); English for code identifiers, diagnostics, and technical documentation |
| **Completed Historical Phases** | Phase 0 (Foundation & Licensing), Phase 1 (WPF Desktop Assistant & Initial Ollama Prototype), Phase 2 (Voice Pipeline), Phase 3 (Screenshot Context), Phase 4 (GameData, Intelligence Engine & Contracts V1–V5), Phase 5 (GameBridge & Live Local Web Dashboard through V5 — `[x]`, 221/221 + user-confirmed in-game V5 test `2026-12-17`), Phase 6 (Live Campaign Intelligence Integration — `[x]`, commit `e4d56e8`, 231/231 + 3-viewport Chromium QA + user-confirmed live Bannerlord `v1.4.8.119303` API verification) |
| **Current Product Release** | **`v0.5.1.0`** *(Medium distribution release on top of `v0.5.0.0`: portable self-contained Windows x64 `CalradiaAI.Companion.exe` (`WinExe`, no console window, no manual `.NET` install); automatic non-blocking `CompanionProcessManager` lifecycle in `CalradiaAI.GameBridge` with port-5187 conflict detection and owned-process-only shutdown; secure Windows Credential Manager (`CalradiaAI/GeminiApiKey`) API key storage with `GEMINI_API_KEY` env fallback, loopback/Origin-guarded `/api/advisor/api-key` endpoints, and native Gauntlet masked input (`IsObfuscationEnabled="true"`) inside F10 → Ayar; reproducible portable ZIP packager `scripts/package-release.ps1` producing `dist/CalradiaAI-v0.5.1.0-win-x64.zip` with optional speech-asset exclusion per license/size audit; see `reports/RELEASE-V051-WINDOWS-DISTRIBUTION-REPORT.md`)* |
| **Current Active Phases** | **Phase 10 — Native In-Game Voice Integration** `[~]` *(promoted ahead of Phase 9; **v0.5.0.0** release identity synchronized across GameBridge, Contracts, Web, WPF, SubModule.xml, and installer; Contracts **V8** (`1 MiB`) live party upgrades, prisoner recruitment, and active battle telemetry; deterministic `PartyUpgradeIntelligenceService`, `PrisonerRecruitmentIntelligenceService`, and `BattleIntelligenceService`; overhauled `AdvisorIntentClassifier` reserving Gemma 4 26B for genuine strategic reasoning and keeping simple/factual/static lookups on Flash-Lite; Gemma 4 26B `MINIMAL` default thinking with `HIGH` strictly on battle/kingdom/siege/screenshot turns + stage latency telemetry; `TurkishSpeechRecoveryService` phonetic & semantic recovery (`Legeda şeyhini salalım mı?` → `Lageta şehrine saldırmalı mıyım?`), 3-axis confidence policy, bounded selective second pass, `POST /api/voice/confirm` & `/api/voice/reject`, and native F10 `VoiceConfirmationBanner`; `341/341` offline tests passing with 0 Gemini quota, awaiting owner live Bannerlord `v1.4.8.119303` & live API verification)* · **Phase 8 — Native In-Game UI Integration** `[~]` *(owner-confirmed `F10` launch & live ~1.85 s answers in Bannerlord `v1.4.8.119303`; remaining edge checks pending)* · **Phase 7 — Context-Aware AI Advisor** `[~]` *(remaining manual checks pending)* |
| **Next Planned Phase** | **Phase 9 — Strategic Campaign Context Expansion** *(explicitly deferred until after Phase 10; API-feasibility gated, no technical dependency on Phase 10)* |
| **Overall Summary** | Core telemetry (`GameBridge` V5), static `GameData`, deterministic `Intelligence`, local Web Dashboard (`Analiz`), shared `IAdvisorProvider` (`GeminiHeliumAdvisor`), and the Phase 8 native Bannerlord Gauntlet text overlay (owner-verified in live Bannerlord `v1.4.8.119303` with ~1.85 s live army analysis) are operational. Execution priority now promotes **Phase 10 (Native In-Game Voice Integration)** ahead of Phase 9—extracting reusable local speech services (`CalradiaAI.Speech`), adding a loopback companion voice pipeline (`CalradiaAI.Web`), and wiring native `F8` push-to-talk, Whisper STT, Gemini Helium, and Piper TTS directly into Bannerlord's Gauntlet overlay without requiring a separate visible WPF window. |

---

## Status & Verification Conventions

Every milestone and checklist item in this roadmap uses evidence-based status markers:

- `[x]` **Implemented and verified** — code exists, compiles in `Release`, and meets its stated verification level (automated, browser, and/or real in-game verification as explicitly noted).
- `[~]` **Implemented, partially verified or awaiting a specific verification step** — code exists and compiles, or passes offline/synthetic checks, while a real hardware, live-game, or secondary documentation check remains incomplete or unrecorded.
- `[ ]` **Not implemented; planned work** — scoped future phase or deliverable not yet started.
- `[!]` **Blocked, requires a technical decision, or has an unresolved dependency** — gated on Bannerlord API verification, upstream compatibility, or legal/licensing resolution.

**Verification Levels Distinguished Throughout:**
1. *Source implementation* (code committed in repository)
2. *Release build* (`dotnet restore` + `dotnet build -c Release`, 0 warnings / 0 errors)
3. *Automated test verification* (offline unit/contract/DOM suites)
4. *Synthetic integration verification* (live loopback HTTP / SignalR / synthetic demo fixtures)
5. *Actual browser verification* (rendered Chromium checks across desktop/tablet/mobile viewports)
6. *Actual Bannerlord in-game verification* (compiled DLL installed and tested in a real `v1.4.8.119303` campaign)
7. *User-confirmed manual verification* (explicitly reported by the project owner, distinct from agent-executed checks)

---

## 1. Intended Final Product

CalradiaAI's end goal is a **free, local-first, Turkish-language AI companion and command dashboard for Mount & Blade II: Bannerlord on Windows 11**.

When complete, the system integrates:
1. A lightweight `.NET 8` **WPF desktop assistant** (`CalradiaAI`) usable both by text and by voice.
2. Non-intrusive **global `F8` push-to-talk** while Bannerlord stays in the foreground.
3. Local CPU **Turkish speech recognition** via `whisper.cpp` (`ggml-small.bin`).
4. **Advisor LLM inference via `IAdvisorProvider`:** Currently powered by **Google Gemini Helium (`gemini-helium`)** via the direct Gemini Developer API (`GEMINI_API_KEY` environment variable) for the academic presentation cutover; designed with a clean provider boundary so a local Ollama provider can be reintroduced later.
5. Independent local **Turkish speech synthesis** via Piper (`tr_TR-dfki-medium`).
6. Optional **Bannerlord foreground screenshot context** (strictly validated as the real game client, never accidental desktop capture).
7. **Live Bannerlord campaign telemetry** via `CalradiaAI.GameBridge` (`netstandard2.0`, read-only).
8. **Versioned, zero-dependency snapshot contracts** (`CalradiaAI.Contracts`).
9. **Locally extracted static game knowledge** (`CalradiaAI.GameData`) covering official singleplayer troops, cultures, skills, equipment, Turkish localizations, and upgrade trees.
10. **Pure deterministic army & campaign analysis** (`CalradiaAI.Intelligence`).
11. A **local loopback Web command dashboard** (`CalradiaAI.Web`, `http://127.0.0.1:5187`) with real-time SignalR updates and interactive army/wounded/prisoner/analysis views.
12. **Source-grounded, context-aware Turkish AI advice** combining verified runtime telemetry, deterministic intelligence metrics, and static game knowledge—without fabricating missing data or mutating the game.

### Non-Negotiable Architectural & Privacy Invariants
- **Local-first game data & transparent Gemini API boundary:** Microphone WAV files, Bannerlord GameBridge telemetry, static GameData, deterministic Intelligence, Whisper STT, Piper TTS, and the Web Dashboard (`127.0.0.1:5187`) remain 100% local. During the Gemini Helium presentation cutover, user questions—plus bounded campaign context and explicitly enabled screenshots when opted in—are sent directly over HTTPS to `generativelanguage.googleapis.com` (`x-goog-api-key` from `GEMINI_API_KEY`, zero third-party proxy, zero telemetry, explicit free-tier data-use disclosure). Local Ollama development is deferred behind `IAdvisorProvider` rather than permanently abandoned.
- **Read-only Bannerlord policy (`v0.x`):** CalradiaAI advises and observes only. No save-file mutation (`SyncData` is empty), no automatic troop orders, no keystroke injection.
- **Strict data-source honesty:** Unavailable values remain `null` (`—`), real numeric `0` remains `0`, stale snapshots are explicitly flagged, and verified game facts are never conflated with LLM suggestions.
- **Clean dependency boundaries:**
  - `CalradiaAI.Contracts` (`netstandard2.0`): zero external NuGet dependencies; never references `TaleWorlds.*`, `GameData`, `Intelligence`, or ASP.NET Core.
  - `CalradiaAI.GameBridge` (`netstandard2.0`): references local `TaleWorlds.*.dll` (`Private="false"`) and `CalradiaAI.Contracts` only; never references `GameData` or `Intelligence`.
  - `CalradiaAI.GameData` (`net8.0`): zero external NuGet dependencies; raw Bannerlord XML and generated `gamedata.json` live under `%LOCALAPPDATA%\CalradiaAI\GameData\<gameVersion>\` and are never committed to Git.
  - `CalradiaAI.Intelligence` (`net8.0`): references `CalradiaAI.GameData` only; zero references to `Contracts`, `GameBridge`, `TaleWorlds.*`, Web/SignalR, WPF, or Ollama.

---

## 2. Current Architecture Overview

```mermaid
flowchart LR
  subgraph Desktop["WPF Desktop Assistant (Implemented · Phase 7 Gemini Helium + F8 Context Toggle)"]
    WPF["CalradiaAI (net8.0-windows · WPF)"]
    CtxClient["AdvisorContextClient (127.0.0.1:5187)"]
    AdvisorLib["CalradiaAI.Advisor (net8.0 · AdvisorPromptBuilder)"]
    Provider["IAdvisorProvider (GeminiHeliumAdvisor)"]
    Whisper["whisper.cpp (ggml-small.bin · CPU)"]
    Piper["Piper TTS (tr_TR-dfki-medium)"]
    Screen["ScreenReader (TWApplication + TaleWorlds.Native.dll)"]
    Gemini["Google Gemini Developer API (gemini-helium · HTTPS)"]

    WPF -->|"Typed & F8 Q (ContextCheck=true)"| CtxClient
    WPF -->|"AdvisorContextEnvelope"| AdvisorLib
    AdvisorLib -->|"Bounded System Prompt + Session Key"| Provider
    WPF -->|"F8 WAV (16 kHz PCM)"| Whisper
    Whisper -->|"Turkish text"| WPF
    Screen -->|"Optional JPEG <=1280px"| WPF
    WPF -->|"Question + Context + Optional JPEG"| Provider
    Provider -->|"POST :generateContent (x-goog-api-key)"| Gemini
    Gemini -->|"Turkish reply"| Provider
    Provider -->|"Formatted reply"| WPF
    WPF -->|"Cleaned speech text"| Piper
  end

  subgraph LiveTelemetry["Live Bannerlord Telemetry & Web Dashboard (Implemented · V5 & Phase 6 Verified)"]
    BL["Bannerlord v1.4.8.119303 (Main Thread)"]
    GB["CalradiaAI.GameBridge (netstandard2.0)"]
    Contracts["CalradiaAI.Contracts (V1–V5 · netstandard2.0)"]
    Web["CalradiaAI.Web (net10.0 · 127.0.0.1:5187)"]
    Store["SnapshotStore + 10s StalenessMonitor"]
    Hub["SignalR (/hubs/game) + 4-Tab Roster & Analiz Modal"]

    BL -->|"Hero, Clan, Gold, MemberRoster, PrisonRoster, Hero.Culture"| GB
    GB -->|"POST /api/snapshots (V5, 4s tick)"| Web
    Contracts -->|"DTOs, Validator, Serializer"| GB
    Contracts -->|"Strict Parser & Converter"| Web
    Web --> Store --> Hub
  end

  subgraph Knowledge["Static Knowledge & Deterministic Analysis (Implemented · Integrated in Web)"]
    GD["CalradiaAI.GameData (net8.0 · Local gamedata.json)"]
    Intel["CalradiaAI.Intelligence (net8.0 · PartyCompositionAnalyzer)"]
    GD -->|"Shared Singleton ITroopRepository + UpgradeTreeService"| Web
    GD -->|"ITroopRepository"| Intel
  end

  Store -->|"Phase 6: LiveSnapshotRosterAdapter"| Intel
  Intel -->|"Phase 6: GET /api/snapshot/latest/army-analysis & Analiz Tab"| Web
  CtxClient -->|"Phase 7: POST /api/advisor/context (Typed + F8 Toggle)"| Web
  Web -.->|"Phase 9: Full Voice UX & Stale Voice Phrasing"| WPF
```

*Solid arrows represent implemented and tested data flows (Phase 6 verified via 231/231 tests + Chromium QA + live Bannerlord API; Phase 7 Gemini Helium cutover & F8 `ContextCheck` integration verified offline via automated suites without consuming API quota, awaiting user-side live Gemini API, WPF, Whisper, Piper & Bannerlord campaign checks). Dashed arrow represents remaining broader Phase 9 voice UX features.*

### Repository Projects & Target Frameworks

| Project | Target | Role | External NuGet / Special Dependencies |
|---|---|---|---|
| [`CalradiaAI/`](CalradiaAI/) | `net8.0-windows` (`WinExe`, WPF + WinForms) | Desktop text/voice/screenshot assistant + `IAdvisorProvider` (`GeminiHeliumAdvisor`) + typed & F8 `ContextCheck` integration | `CalradiaAI.Advisor`, `NAudio 2.2.1`; `GEMINI_API_KEY` env var (direct HTTPS); optional local `whisper-cli.exe`, `piper.exe` |
| [`CalradiaAI.Advisor/`](CalradiaAI.Advisor/) | `net8.0` (`Library`) | Data-neutral advisor context DTOs, JSON serializer, Turkish status resolver & bounded `AdvisorPromptBuilder` | None |
| [`CalradiaAI.Contracts/`](CalradiaAI.Contracts/) | `netstandard2.0` | Shared V1–V5 snapshot DTOs, validator, RFC 8259 serializer | None |
| [`CalradiaAI.GameBridge/`](CalradiaAI.GameBridge/) | `netstandard2.0` | Read-only Bannerlord `v1.4.8.119303` telemetry module | 6 local `TaleWorlds.*.dll` (`Private="false"`), `CalradiaAI.Contracts` |
| [`CalradiaAI.GameData/`](CalradiaAI.GameData/) | `net8.0` (`Exe`, `UseAppHost=false`) | Official Bannerlord XML extractor, JSON store, `TroopRepository`, `UpgradeTreeService` | None |
| [`CalradiaAI.Intelligence/`](CalradiaAI.Intelligence/) | `net8.0` (`Library`) | Pure deterministic army-composition analyzer (`PartyCompositionAnalyzer`) | `CalradiaAI.GameData` only |
| [`CalradiaAI.Web/`](CalradiaAI.Web/) | `net10.0` (`Sdk.Web`) | Loopback ASP.NET Core + SignalR dashboard, roster viewer, live analysis & `/api/advisor/context` (`127.0.0.1:5187`) | `CalradiaAI.Advisor`, `CalradiaAI.Contracts`, `CalradiaAI.GameData`, `CalradiaAI.Intelligence`; bundled `@microsoft/signalr 8.0.7` |
| [`CalradiaAI.Advisor.Tests/`](CalradiaAI.Advisor.Tests/) | `net10.0` | Shared Advisor DTO, prompt builder, population/denominator separation, culture-level & upgrade semantics, truncation, escaping & status tests (13) | `CalradiaAI.Advisor` |
| [`CalradiaAI.Tests/`](CalradiaAI.Tests/) | `net8.0-windows` | Desktop offline tests (Gemini Helium provider contract, F8 context toggle, speech/Whisper/TTS Markdown/review/diagnostics, advisor context client) + optional `--speech-benchmark` / `--gemini-live` / `--local` / `--foreground` harnesses | `CalradiaAI` |
| [`CalradiaAI.Contracts.Tests/`](CalradiaAI.Contracts.Tests/) | `net10.0` | Schema V1–V5 contract, validation, round-trip & size tests (50) | `CalradiaAI.Contracts`, `CalradiaAI.Web` |
| [`CalradiaAI.GameBridge.Tests/`](CalradiaAI.GameBridge.Tests/) | `net10.0` | Logger, factory, publisher, regular/prisoner/Hero collectors & live HTTP E2E tests (80) | Linked GameBridge sources (TaleWorlds-free), `Contracts`, `Web` |
| [`CalradiaAI.GameData.Tests/`](CalradiaAI.GameData.Tests/) | `net10.0` | Synthetic XML/repository/upgrade-tree tests (17) + live `v1.4.8.119303` read-only tests (2) | `CalradiaAI.GameData` |
| [`CalradiaAI.Intelligence.Tests/`](CalradiaAI.Intelligence.Tests/) | `net10.0` | Synthetic composition & runtime Hero tests (26) + live dataset timing check (1) | `CalradiaAI.GameData`, `CalradiaAI.Intelligence` |
| [`CalradiaAI.Web.Tests/`](CalradiaAI.Web.Tests/) | `net10.0` + Node.js | Web/SignalR/presentation/live-analysis/advisor-context C# tests (15) + `roster-viewer.test.cjs` DOM suite (36) | `CalradiaAI.Advisor`, `CalradiaAI.Contracts`, `CalradiaAI.Web` |
| [`docs/`](docs/) | Static HTML/CSS/JS | Public GitHub Pages landing page (`https://hzflora.github.io/calradia-ai/`) | None (zero CDN) |

---

## 3. Current Project State — Subsystem Status Matrix

| Subsystem | Status | Current Implementation | Integration State | Verification State | Remaining Work |
|---|---|---|---|---|---|
| **WPF Desktop Assistant** ([`CalradiaAI/`](CalradiaAI/)) | `[~]` | Text & F8 voice Q&A + `Canlı kampanya bağlamını kullan` toggle + `ContextStatus` + `AdvisorContextClient` + `IAdvisorProvider` (`GeminiHeliumAdvisor`) + free-tier data disclosure + `MicStatus` (`MicDeviceNumber=0`), `AudioDiagText`, optional F8 transcription review preserving captured context choice, explicit single-sample WAV export, Piper Markdown `SpeechTextFormatter`. | Both typed questions and F8 voice questions (direct and reviewed) fetch live context from `POST 127.0.0.1:5187/api/advisor/context` when `ContextCheck` is enabled, with graceful generic fallback. Active Ollama runtime removed. | Offline `CalradiaAI.Tests` + Release build `0w/0e` pass without consuming Gemini quota. User-side live Gemini API, WPF UI, Whisper WAV, Piper & Bannerlord campaign checks pending. | Complete user-side live Gemini Helium, WPF, Whisper, Piper & Bannerlord checks (Phase 7); complete broader Phase 9 voice UX features later. |
| **Whisper STT** ([`SpeechServices.cs`](CalradiaAI.Speech/SpeechServices.cs), [`SpeechBenchmark.cs`](CalradiaAI.Speech/SpeechBenchmark.cs), [`PcmSpeechDetector.cs`](CalradiaAI.Speech/PcmSpeechDetector.cs), [`MicrophoneCatalog.cs`](CalradiaAI.Speech/MicrophoneCatalog.cs)) | `[~]` | Shared `CalradiaAI.Speech` library (`net8.0`, `NAudio 2.2.1`) powering both native Bannerlord `F8` push-to-talk (via `CalradiaAI.Web` `/api/voice/*`) and WPF fallback; WinMM microphone catalog (`0` = `ATK N9 PRO dongle`), 16 kHz mono PCM RMS/peak/clipping diagnostics, configurable `whisper.cpp 1.9.2` CPU-only (`-ng`) CLI builder, pinned `ggml-large-v3-turbo-q5_0.bin` opt-in downloader, offline WER/CER benchmark harness (`benchmark-speech.ps1`). | Integrated with both native Gauntlet overlay (`CalradiaAI.Web` companion) and WPF fallback. | Offline CLI/VAD/SHA256/WER/CER/diagnostics/review tests (`12/12` `CalradiaAI.Tests`) and Phase 10 voice unit + synthetic E2E tests (`8/8` in `CalradiaAI.GameBridge.Tests`) pass; verified `ggml-small.bin` SHA256. **Live microphone/Bannerlord verification pending owner execution.** | Owner-side live hardware & Bannerlord `F8` verification; real WAV comparison (`small` vs `large-v3-turbo-q5_0`, prompt/VAD tuning). |
| **Piper TTS** ([`SpeechServices.cs`](CalradiaAI.Speech/SpeechServices.cs), [`SpeechTextFormatter.cs`](CalradiaAI.Speech/SpeechTextFormatter.cs)) | `[~]` | Shared `CalradiaAI.Speech` library: `SpeechTextFormatter` cleans Markdown (`**`, `*`, headings, lists, links, inline/fenced code, tables, rules) before `piper.exe` synthesis while preserving raw Markdown in UI text and degrading gracefully (`Piper kullanılamıyor`) when unavailable. | Integrated with both native Gauntlet overlay (`CalradiaAI.Web` companion, `Sesli yanıt (Piper)` toggle) and WPF fallback. | Deterministic `SpeechTextFormatter` tests (`CalradiaAI.Tests`) and Phase 10 Piper fallback/cancellation/cleanup tests (`CalradiaAI.GameBridge.Tests`) pass; upstream `piper.exe 1.2.0` vs `tr_TR-dfki-medium` `1.5+` compatibility note still applies; manual spoken listening check pending. | Owner-side live spoken audio confirmation inside Bannerlord; pin compatible Piper engine/model versions (Phase 12). |
| **Gemini Helium Advisor Provider** ([`IAdvisorProvider.cs`](CalradiaAI.Advisor/Providers/IAdvisorProvider.cs), [`GeminiHeliumAdvisor.cs`](CalradiaAI.Advisor/Providers/GeminiHeliumAdvisor.cs)) | `[~]` | Active presentation advisor behind `IAdvisorProvider`: direct HTTPS `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` (default `gemini-helium`), `x-goog-api-key` from `GEMINI_API_KEY` env var only, `AllowAutoRedirect = false`, zero retries, zero startup API calls, `thinkingLevel = LOW`, `maxOutputTokens = 2048`, thought-part filtering, `MAX_TOKENS` truncation warning, Turkish HTTP 400/401/403/404/429/5xx handling, session-partitioned 4-turn history. Active Ollama runtime removed (deferred for future reintroduction behind `IAdvisorProvider`). | Sole active LLM provider in WPF (`MainWindow` depends on `IAdvisorProvider`), consuming `AdvisorPromptBuilder` and optional JPEG screenshots (`inlineData`). | Offline fake-HTTP contract tests in `CalradiaAI.Tests` cover every request/response/error/security invariant without spending quota. Live user-side Gemini API smoke test pending. | User-side live Gemini Helium verification with real `GEMINI_API_KEY` and active Bannerlord campaign; optionally reintroduce local Ollama provider later. |
| **Screenshot Capture** ([`ScreenReader.cs`](CalradiaAI/Services/ScreenReader.cs)) | `[~]` | Foreground `WindowSnapshot`, strict `TWApplication` window class + same-directory `TaleWorlds.Native.dll` verification, 3 s `PrintWindow` timeout + `CaptureSlot`, non-black pixel check, ≤ 1280 px JPEG scaling in memory. | Optional checkbox in WPF (`ScreenCheck`) attached to Gemini Helium `inlineData` (`image/jpeg`) via `IAdvisorProvider`. | Offline window/launcher impersonation tests pass in `CalradiaAI.Tests`; `--foreground` live harness exists, no formal in-game report recorded. | Optional hybrid reasoning combining screenshot + live structured campaign telemetry (Phases 7 & 9). |
| **GameData** ([`CalradiaAI.GameData/`](CalradiaAI.GameData/)) | `[x]` | Official singleplayer XML extractor (`Native`, `SandBoxCore`, `Sandbox`, `StoryMode`, opt-in `CustomBattle`), `TierCalculator`, `TroopClassifier`, `DatasetValidator`, SHA-256 manifest, atomic `%LOCALAPPDATA%` `gamedata.json`, indexed `TroopRepository`, cycle-safe `UpgradeTreeService`. | Referenced by `CalradiaAI.Intelligence` and `CalradiaAI.Web` (singleton `GameDataMetadataProvider`). Not yet referenced by WPF. | Release build `0w/0e`; `CalradiaAI.GameData.Tests` **19/19 PASS** (17 synthetic + 2 read-only live `v1.4.8.119303` tests: 1,583 troops, 324 combat troops, 1,111/1,111 TR keys, 132–165 ms load, 3–6 ms index). | Keep synced with any future Bannerlord patch updates; reuse shared repository for Phase 6 live analysis & Phase 7 advisor knowledge. |
| **Contracts V1–V5** ([`CalradiaAI.Contracts/`](CalradiaAI.Contracts/)) | `[x]` | Zero-dependency `netstandard2.0` DTOs, validator, and RFC 8259 serializer supporting V1 (16 KiB), V2 regular roster (64 KiB), V3 prisoner roster (128 KiB), V4 Hero `isHero`/`runtimeDisplayName` (256 KiB), V5 Hero `runtimeCultureId` (384 KiB). | Shared between `CalradiaAI.GameBridge` and `CalradiaAI.Web`. Intentionally isolated from `CalradiaAI.Intelligence`. | Release build `0w/0e`; `CalradiaAI.Contracts.Tests` **50/50 PASS** across all versions, strict unknown/duplicate keys, overflow, and size caps. | Update outdated [`CalradiaAI.Contracts/README.md`](CalradiaAI.Contracts/README.md) (currently documents V1–V2 only); extend only if Phase 8 requires new telemetry fields. |
| **GameBridge** ([`CalradiaAI.GameBridge/`](CalradiaAI.GameBridge/)) | `[x]` | Read-only Bannerlord `v1.4.8.119303` module: main-thread `Hero`/clan/gold/`MemberRoster`/`PrisonRoster`/`Hero.Culture` extraction, detached collectors, non-blocking single-slot `SnapshotPublisher` (4 s tick, V5 active + V1 `mainMenu`), dual RGL + `%LOCALAPPDATA%` file logger, safe `install-gamebridge.ps1`. | Actively publishes V5 snapshots to `CalradiaAI.Web` (`POST http://127.0.0.1:5187/api/snapshots`). | Release build `0w/0e` (0 TaleWorlds DLLs copied); `CalradiaAI.GameBridge.Tests` **80/80 PASS**; **user-confirmed manual in-game V5 verification on `2026-12-17`** (plus earlier GameBridge-3/Logging-1/GameBridge-4 real-game checks). | Bump `SubModule.xml` version metadata in Phase 12; evaluate additional read-only campaign APIs only in Phase 8. |
| **Web Backend** ([`CalradiaAI.Web/`](CalradiaAI.Web/)) | `[x]` | ASP.NET Core 10 loopback server (`127.0.0.1:5187`), Host/Origin guards, `/api/health`, `/api/snapshot/latest`, `/api/snapshot/latest/roster-details`, `/api/snapshot/latest/army-analysis`, `POST /api/advisor/context`, `POST /api/snapshots` (V1–V5), in-memory `SnapshotStore`, 10 s `StalenessMonitorService`, shared singleton `SharedGameDataRepositoryProvider`, `GameDataMetadataProvider`, `PartyRosterPresentationService`, `LiveSnapshotRosterAdapter`, `LiveArmyAnalysisService`, `StaticGameDataRetriever`, `AdvisorContextService`. | Receives live V5 data from `GameBridge`, computes deterministic army analysis via `CalradiaAI.Intelligence`, serves browser dashboard, and supplies atomic context envelopes via `/api/advisor/context`. | Release build `0w/0e`; `CalradiaAI.Web.Tests` **15/15 PASS** + live `v1.4.8.119303` `gamedata.json` `/api/advisor/context` probe + user-confirmed V5/Phase 6 live gameplay verification. | Support Phase 8 native in-game UI advisor request flow and future campaign telemetry expansion. |
| **SignalR** ([`GameHub.cs`](CalradiaAI.Web/Hubs/GameHub.cs)) | `[x]` | `/hubs/game` hub broadcasting `StateSynced`, `SnapshotUpdated`, `ConnectionStateChanged`, `StaleStateChanged`; locally hosted `@microsoft/signalr 8.0.7` with automatic reconnect. | Powers live dashboard updates and coalesced open-modal refreshes across roster tabs and `Analiz`. | Verified end-to-end in `CalradiaAI.Web.Tests`, `roster-viewer.test.cjs`, user's live V5 session, and Phase 6 Chromium QA (live Partial refresh on `Analiz` without reload). | Maintain clean refresh semantics as future phases add advisor views. |
| **Dashboard Frontend** ([`CalradiaAI.Web/wwwroot/`](CalradiaAI.Web/wwwroot/)) | `[x]` | Vanilla HTML/CSS/JS dark-navy/gold command UI, centralized `resolveDashboardPresentation`, accurate connection/stale/demo badges, zero `innerHTML`, zero CDNs, `prefers-reduced-motion`, 4-tab responsive modal (`Ordum`, `Yaralılar`, `Esirler`, `Analiz`). | Connected to Web REST (`/roster-details`, `/army-analysis`) + SignalR `/hubs/game`. | Automated C# + 36 Node.js DOM checks + Chromium visual QA across desktop/tablet/mobile (Web-2, Web-4 & Phase 6: `1440×900`, `1024×768`, `390×844`) + user's live V5 session (`2026-12-17`). | Keep `docs/` public site synced in Phase 12; add Phase 7 advisor UI if scoped into Web. |
| **Roster Viewer** ([`PartyRosterPresentationService.cs`](CalradiaAI.Web/Services/PartyRosterPresentationService.cs), [`app.js`](CalradiaAI.Web/wwwroot/app.js)) | `[x]` | Interactive `#armyCardButton` opening accessible 4-tab modal (`Ordum`, `Yaralılar`, `Esirler`, `Analiz`), client-side search/role/sort, V5 runtime Hero names, `Özel` role, `Kahraman` kind, runtime Turkish culture (zero static fallback). | Fully integrated with V5 `SnapshotStore`, shared `ITroopRepository`, `LiveArmyAnalysisService`, and SignalR. | `roster-viewer.test.cjs` **36/36 PASS**; Web-4 4-viewport & Phase 6 3-viewport Chromium visual QA; **user-confirmed manual in-game V5 (`2026-12-17`) and Phase 6 live API verification**. | Maintain parity as future telemetry phases expand campaign context. |
| **Intelligence Engine** ([`CalradiaAI.Intelligence/`](CalradiaAI.Intelligence/)) | `[x]` | Pure deterministic `PartyCompositionAnalyzer` producing `ArmyCompositionReport`: headcount separation, runtime Hero identity & strict runtime culture precedence (`IsRuntimeHero`, `RuntimeDisplayName`, `RuntimeCultureId`), conflict/mixed-StringId diagnostics, combat role/tier/culture/capability distributions, weighted average tier, `DataQualityDiagnostics`, optional `ArmyCompositionProfile`. | References `CalradiaAI.GameData` only. **Wired into `CalradiaAI.Web`** via `LiveSnapshotRosterAdapter` + shared `ITroopRepository` and consumed by Phase 7 `AdvisorContextService`. | Release build `0w/0e`; `CalradiaAI.Intelligence.Tests` **27/27 PASS** (26 synthetic + 1 live `v1.4.8.119303` dataset check) + user-confirmed Phase 6 live Bannerlord analysis check. | Reuse unchanged across Phase 8 native in-game UI and future strategic telemetry phases. |
| **Live Campaign Intelligence Integration** ([`LiveArmyAnalysisService.cs`](CalradiaAI.Web/Services/LiveArmyAnalysisService.cs)) | `[x]` | Implemented `SharedGameDataRepositoryProvider` (`LoadCount == 1`), `LiveSnapshotRosterAdapter` (regular roster only, excluding prisoners), `LiveArmyAnalysisService` (`profile: null`), `GET /api/snapshot/latest/army-analysis`, and 4th Turkish `Analiz` tab with live SignalR refresh (`e4d56e8`). | Connected end-to-end inside `CalradiaAI.Web` (`SnapshotStore` → `LiveSnapshotRosterAdapter` → `PartyCompositionAnalyzer` → `Analiz` tab). | Release build `0w/0e`; **231/231** automated tests across 7 suites; 3-viewport Chromium QA + SignalR Partial refresh; **user-confirmed manual live Bannerlord `v1.4.8.119303` verification** (`29` members / `26` combat / `3` Heroes / `0` wounded / `4.62` weighted avg tier). | Complete. Consumed by Phase 7 (`POST /api/advisor/context`). |
| **AI Advisor Integration (Live Context)** ([`CalradiaAI.Advisor/`](CalradiaAI.Advisor/), [`AdvisorContextService.cs`](CalradiaAI.Web/Services/AdvisorContextService.cs), [`AdvisorContextClient.cs`](CalradiaAI/Services/AdvisorContextClient.cs), [`GeminiHeliumAdvisor.cs`](CalradiaAI.Advisor/Providers/GeminiHeliumAdvisor.cs)) | `[~]` | Implemented & cut over to **Gemini Helium (`gemini-helium`)** behind `IAdvisorProvider`: data-neutral `CalradiaAI.Advisor` (`AdvisorContextEnvelope`, `AdvisorPromptBuilder` with separated active-member vs. combat-troop culture denominators, culture-group retrieval & neutral static-vs-live upgrade rules), Web `POST /api/advisor/context`, WPF `AdvisorContextClient`, typed + F8 `ContextCheck` toggle (preserving captured choice through optional review), `GeminiHeliumAdvisor` (`thinkingLevel=LOW`, `maxOutputTokens=2048`, `MAX_TOKENS` detection, zero startup calls), and visible free-tier disclosure. | Connected end-to-end for WPF typed and F8 voice questions (`WPF → Web /api/advisor/context → AdvisorPromptBuilder → IAdvisorProvider / GeminiHeliumAdvisor`). Active Ollama runtime removed without silent fallback. | Release build `0w/0e` & all offline automated test suites pass without consuming Gemini quota. User-side live Gemini API, WPF, Whisper, Piper & live Bannerlord campaign checks pending. | Complete user-side manual checks (real `GEMINI_API_KEY`, typed & F8 live context ON/OFF, Web-unavailable fallback, Piper spoken audio, live Bannerlord campaign) before marking Phase 7 `[x]`. |

### Documentation Inconsistencies Identified During Audit
1. **Root [`README.md`](README.md):** Previously reflected Web-1 (`2c03225` / `3f2d86f`), claiming GameBridge HTTP publishing was unimplemented, Web Dashboard ran on demo data only, and payload limits were 16 KiB. *Updated minimally alongside this roadmap to align with current V5 reality and link to `ROADMAP.md`.*
2. **[`CalradiaAI.Contracts/README.md`](CalradiaAI.Contracts/README.md):** Documents Schema V1 and V2 only (predates V3 prisoner roster, V4 runtime Hero identity, and V5 runtime Hero culture). *Left untouched in this task per minimal-doc-scope boundary; scheduled for sync.*
3. **[`docs/index.html`](docs/index.html) (GitHub Pages site):** Still displays Web-1 architecture arrows (`HTTP Publisher Planlandı`) and V1 status badges. *Left untouched in this task; scheduled for documentation sync in Phase 12 (or earlier docs refresh).*
4. **[`CalradiaAI.GameBridge/README.md`](CalradiaAI.GameBridge/README.md) & [`CalradiaAI.Web/README.md`](CalradiaAI.Web/README.md):** Original Turkish milestone documents intentionally preserved untouched; current V5 technical documentation lives in [`CalradiaAI.GameBridge/README.en.md`](CalradiaAI.GameBridge/README.en.md) and [`CalradiaAI.Web/README.en.md`](CalradiaAI.Web/README.en.md).

---

## 4. Chronological Project History (Inception to V5)

> **Historical Ordering Note:** The earliest repository commit (`aea5fb5`, `2026-11-14`) introduced the complete initial WPF desktop assistant, Ollama client, F8 voice pipeline, screen capture, and `CalradiaAI.Tests` together in a single commit. Therefore, within Phases 0–3, the exact day-by-day sub-order of initial WPF text MVP vs. voice vs. screen capture before `aea5fb5` is **not separately established in Git history**; all subsequent milestones (`0ed2af2` through `678cd52`) have exact commit-level chronology.

### Phase 0 — Project Foundation, Governance & Licensing

- `[x]` **Project charter & local-first guardrails** (`aea5fb5`, `2026-11-14`) — Established [`AGENTS.md`](AGENTS.md) and the initial Phase 1 onboarding prompt (`CODEX_FIRST_TASK.md`, removed during the `2026-12-19` Ollama cleanup): Windows 11 target, `.NET 8` WPF + Ollama `qwen3.5:9b` (`think: false`), Turkish user-facing experience, zero cloud/telemetry, strict privacy for WAV/screenshots/saves, and read-only `v0.x` advisor boundary.
- `[x]` **Licensing-1, 1.1 & 1.2 — Open-Source MIT License & Third-Party Audit** (`43bfe0d`, `9b2d4c1`, `3f2d86f`, `2026-12-14` – `2026-12-15`) — Added root [`LICENSE`](LICENSE) (`MIT`, `Copyright (c) 2026 hzflora`) covering original CalradiaAI code only, and [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) auditing NuGet packages, `@microsoft/signalr 8.0.7`, `Qwen3.5-9B`, `whisper.cpp` / `ggml-small.bin`, `Piper` / `tr_TR-dfki-medium` (`marytts/dfki-ot-data` `CC BY-NC-SA 4.0` + `rdh` `CC0` + Piper 1.5+ requirement), `eSpeak NG` (`GPL-3.0-or-later`), Windows `.NET` shared framework binaries, and TaleWorlds MTLA non-commercial mod terms (`Legal Review Required`).

### Phase 1 — WPF Desktop Assistant & Local Ollama Integration

- `[x]` **Desktop UI & local configuration** (`aea5fb5`, `2026-11-14`; refined in `0ed2af2`, `2026-12-14`) — Built [`CalradiaAI/MainWindow.xaml`](CalradiaAI/MainWindow.xaml), [`MainWindow.xaml.cs`](CalradiaAI/MainWindow.xaml.cs), [`LocalSettings.cs`](CalradiaAI/Services/LocalSettings.cs), [`settings.example.json`](CalradiaAI/settings.example.json), and scripts ([`build-and-run.ps1`](CalradiaAI/build-and-run.ps1), `test-ollama.ps1` *(removed in Gemini Helium cutover)*, [`download-models.ps1`](CalradiaAI/download-models.ps1)). Text Q&A runs cleanly even when Whisper/Piper binaries are absent.
- `[x]` **Local-only Ollama advisor client** (`OllamaAdvisor.cs` *(removed from active runtime in `2026-12-19` Gemini Helium cutover; deferred behind `IAdvisorProvider`)*, `aea5fb5`) — Enforces `http://127.0.0.1:11434` (`UseProxy = false`, `AllowAutoRedirect = false`, rejects remote URLs), verifies model presence via `/api/tags`, sends `qwen3.5:9b` with `think: false`, `stream: false`, `keep_alive: "0"`, `temperature: 0.3`, `num_predict: 220`, `90s` timeout, cancellation recovery, Turkish short-answer system prompt (≤ 40 words), and 4-turn rolling history.
- `[~]` **Verification:** Offline tests pass in [`CalradiaAI.Tests`](CalradiaAI.Tests/Program.cs) (**5/5 PASS**, verifying local-endpoint guard, request payload fields, body-read cancellation, timeout recovery, and subsequent request reuse). Live Ollama execution harness (`--local`) exists in `CalradiaAI.Tests`, though no automated report records a dated live GPU run in this repository.

### Phase 2 — Local Voice Interaction (F8 Push-to-Talk, Whisper STT & Piper TTS)

- `[x]` **Global `F8` push-to-talk & focus-loss protection** ([`HotkeyHook.cs`](CalradiaAI/Services/HotkeyHook.cs), [`MainWindow.xaml.cs`](CalradiaAI/MainWindow.xaml.cs); `aea5fb5`, hardened in `0ed2af2`) — Low-level Windows keyboard hook (`WH_KEYBOARD_LL`, `VK_F8`) that never consumes `F8` input; 75 ms `DispatcherTimer` (`WatchF8`) checks `GetAsyncKeyState`, recovers stuck keys (`ResetIfReleased`), cancels recording on foreground window change, enforces 400 ms minimum hold and `MaxSpeechSeconds` (30 s default), and logs last 8 F8 events with foreground window diagnostics.
- `[x]` **Microphone capture & silence gate** ([`AudioCapture.cs`](CalradiaAI.Speech/AudioCapture.cs), [`PcmSpeechDetector.cs`](CalradiaAI.Speech/PcmSpeechDetector.cs), [`TemporaryFile.cs`](CalradiaAI.Speech/TemporaryFile.cs); `aea5fb5`, extracted to `CalradiaAI.Speech` in Phase 10) — NAudio `WaveInEvent` at 16 kHz / 16-bit / mono PCM on a worker thread, energy gate (`≥ 320` samples with `|sample| ≥ 160`), and automatic temp WAV deletion on dispose.
- `[x]` **Whisper.cpp Turkish STT & Piper TTS** ([`SpeechServices.cs`](CalradiaAI.Speech/SpeechServices.cs), [`ProcessRunner.cs`](CalradiaAI.Speech/ProcessRunner.cs); `aea5fb5`, extracted to `CalradiaAI.Speech` in Phase 10) — Runs `whisper-cli.exe` (`-l tr -otxt -np -nt -ng -t 6`, sound-marker regex cleanup) and `piper.exe` (`tr_TR-dfki-medium.onnx`) with 100 s timeout and full process-tree kill on cancellation; plays output via NAudio `WaveOutEvent`; voice input (`MicCheck`) and voice output (`VoiceCheck`) toggle independently.
- `[~]` **Verification:** Offline PCM energy-gate, sound-marker cleaning, and child-process cancellation tests pass (**5/5 PASS** in `CalradiaAI.Tests`). Live microphone/Whisper/Piper audio loop (`--local`) and `piper.exe 1.2.0` vs. current upstream `tr_TR-dfki-medium` (Piper `1.5+`) compatibility remain unverified in recorded reports.

### Phase 3 — Game Screenshot & Visual Context

- `[x]` **Foreground Bannerlord window capture** ([`ScreenReader.cs`](CalradiaAI/Services/ScreenReader.cs); `aea5fb5`, hardened in `0ed2af2`) — Verifies exact foreground window class (`TWApplication`) and loaded `TaleWorlds.Native.dll` in the same directory as the host executable (distinguishing the real game client from `Launcher`), guards capture with a single-entry `CaptureSlot` and 3-second deadline, runs `PrintWindow(ClientOnly | RenderFullContent)`, rejects black/empty frames, scales to max width `1280 px`, encodes JPEG strictly in memory, and attaches base64 `images[]` to Ollama `/api/chat` only when `ScreenCheck` is checked (never re-sent on follow-up turns).
- `[~]` **Verification:** Offline launcher-rejection and JPEG-attachment HTTP tests pass in `CalradiaAI.Tests`. A live `--foreground --local` test harness exists; full in-game screenshot accuracy across Bannerlord borderless-window states is not recorded in a formal verification report.

### Phase 4 — Static GameData, Deterministic Intelligence Engine & Shared Contracts Evolution

#### 4A. `CalradiaAI.GameData` — Static Bannerlord Knowledge Base
- `[x]` **GameData-1 (Read-Only Troop Data Audit) & GameData-2 (XML Extractor & Store)** (`5240e2c`, `2026-12-16`) — Audited official Bannerlord `v1.4.8.119303` XML registries and built [`CalradiaAI.GameData`](CalradiaAI.GameData/) (`net8.0`, zero external dependencies): `GameInstallationDiscovery` (validates `v1.4.8` + `Compile Changeset: 119303`), `ModuleManifestParser` (`Native` → `SandBoxCore` → `Sandbox` → `StoryMode`, opt-in `CustomBattle`, excludes Multiplayer & community mods), modular extractors (`LocalizationExtractor`, `CultureExtractor`, `ItemExtractor`, `EquipmentRosterExtractor`, `SkillSetExtractor`, `CharacterExtractor`), verified `TierCalculator`, deterministic `TroopClassifier` separating `TroopKind` from `TroopRole`, `DatasetValidator`, deterministic SHA-256 `ContentHasher`, and atomic persistence to `%LOCALAPPDATA%\CalradiaAI\GameData\v1.4.8.119303\gamedata.json` (never committed to Git).
- `[x]` **GameData-3 (Indexed Repository & Upgrade-Tree Queries)** (`e90950e`, `2026-12-16`, [`reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md`](reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md)) — Added pre-indexed read-only `TroopRepository` (case-sensitive canonical `StringId`, TR/EN `FindByName` with explicit ambiguity reporting, smallest-index composite `Query`) and cycle-safe `UpgradeTreeService` (BFS shortest path, cycle-safe DFS all paths, reachable troops, static `upgrade_requires` item-category aggregation keeping `horse` and `war_horse` separate).
- **Verification:** `CalradiaAI.GameData.Tests` **19/19 PASS** (17 synthetic + 2 read-only live `v1.4.8.119303` tests verifying 1,583 total characters, 324 active combat troops, 1,111/1,111 Turkish localization keys, `~132–165 ms` load, `~3–6 ms` index build, `< 0.5 ms` queries).

#### 4B. `CalradiaAI.Intelligence` — Deterministic Army Composition Analyzer
- `[x]` **GameData-3 (`CalradiaAI.Intelligence`)** (`e90950e`, `2026-12-16`, [`reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md`](reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md)) — Created independent `net8.0` library referencing `CalradiaAI.GameData` only: `PartyCompositionAnalyzer`, `ArmyCompositionReport`, `PartyRosterEntry` (live-source-independent), and optional `ArmyCompositionProfile`. Computes headcount separation (`CombatTroop`, `Hero`, `Template`, `NonCombat`, `Obsolete`, `Unresolved`), exact `decimal` combat role percentages, weighted average combat tier (missing tiers never coerced to `0`), culture distribution, overlapping equipment capabilities, structured `InputValidationErrors`, `DataQualityDiagnostics`, and optional `ProfileDiagnostics`. Intentionally excludes opaque "power scores" and natural-language prose.
- **Verification:** `CalradiaAI.Intelligence.Tests` **23/23 PASS** (22 synthetic + 1 live `v1.4.8.119303` dataset test averaging `~10.6–11.1 µs` per analysis on a 121-troop army). *Not yet connected to live Web snapshots (deferred to Phase 6).*

#### 4C. Shared Snapshot Contracts Evolution (V1 → V5)

| Schema | Commit & Date | Milestone | Why Introduced | Key Fields / Capabilities Added | Affected Projects | Backward Compatibility | Max UTF-8 Payload | Verification Evidence |
|---|---|---|---|---|---|---|---:|---|
| **V1** | `107cd01` (`2026-12-14`) | Web-1 | Establish minimal versioned campaign summary contract | `schemaVersion`, `sessionId`, `capturedAtUtc`, `source` (`demo`/`gameBridge`), `gameState`, `playerName`, `clanName`, `culture`, `gold`, `troopCount` (`null` vs `0` strict; `MaxGold` lifted to `int.MaxValue` in `6dc2b99`) | `Contracts`, `Web`, `GameBridge` (later in `5c03e81`) | Baseline (`SupportedSchemaVersion = 1`); rejects `roster`/`prisonerRoster` | `16 KiB` (`16,384 B`) | Automated (`Contracts.Tests`, `Web.Tests`, `GameBridge.Tests`) + live Bannerlord check (GameBridge-4/4.1) |
| **V2** | `ee8f229` (`2026-12-16`) | Contracts-2 / Web-3 / GameBridge-5 | Transmit aggregated regular party troop stacks and wounded counts | `roster` (`PartyRosterSnapshot`: `captureStatus`, `entries[]` with `troopStringId`, `count`, `woundedCount`, `capturedTotalCount`, `capturedWoundedCount`, `diagnosticCodes`); `CampaignSnapshotSerializer` | `Contracts`, `Web`, `GameBridge` (`2988065`) | V1 wire JSON omits `roster`; V1 `mainMenu` clears V2; `TroopCount` semantics preserved | `64 KiB` (`65,536 B`) | Automated (`Contracts.Tests` 25, `GameBridge.Tests` 52, `Web.Tests` 9) + report [`CONTRACTS-2-WEB-3`](reports/CONTRACTS-2-WEB-3-IMPLEMENTATION-REPORT.md) & [`GAMEBRIDGE-5`](reports/GAMEBRIDGE-5-IMPLEMENTATION-REPORT.md) |
| **V3** | `79f0bbc` (`2026-12-16`) | Contracts-3 / Web-3.1 / GameBridge-6 | Separate prisoner roster without polluting regular `TroopCount` | `prisonerRoster` (`PrisonerRosterSnapshot`: `captureStatus`, `entries[]` with `troopStringId`, `count`, `capturedTotalCount`, `diagnosticCodes`; prisoner wounded count intentionally omitted) | `Contracts`, `Web`, `GameBridge` | V1/V2 omit & reject `prisonerRoster`; V3→V2 replacement clears prisoners | `128 KiB` (`131,072 B`) | Automated (**165/165** across 6 C# suites) + Web-4 Chromium visual QA + report [`PRISONER-ROSTER`](reports/PRISONER-ROSTER-IMPLEMENTATION-REPORT.md) |
| **V4** | `23c4e24` (`2026-12-16`) | Contracts-4 / GameBridge-7 / Web-4.1 | Resolve runtime Hero names absent from static GameData (`CharacterObject_*`) and override static `main_hero` name | Per-entry `isHero` (`bool`) and `runtimeDisplayName` (`string?`, max 256 chars) on both regular and prisoner entries; `RosterHeroIdentityConflict` / `PrisonerHeroIdentityConflict` | `Contracts`, `Web`, `GameBridge` | V1–V3 omit & reject `isHero`/`runtimeDisplayName`; non-Hero rejects `runtimeDisplayName` | `256 KiB` (`262,144 B`) | Automated (**210/210** across 7 suites) + report [`RUNTIME-HERO-IDENTITY`](reports/RUNTIME-HERO-IDENTITY-IMPLEMENTATION-REPORT.md) |
| **V5** | `678cd52` (`2026-12-16`) | V5 Runtime Hero Culture | Eliminate inaccurate static GameData cultures for runtime Heroes and standardize Hero role as `Special` (`Özel`) | Optional nullable `runtimeCultureId` (`string?`, max 128 ASCII `[A-Za-z0-9_.-]`) on regular and prisoner Hero entries | `Contracts`, `Web`, `GameBridge` | V1–V4 omit & reject `runtimeCultureId`; non-Hero rejects `runtimeCultureId`; Hero accepts `null` | `384 KiB` (`393,216 B`) | Automated (**221/221** across 7 suites, [`V5-REPORT`](reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md)) + **user-confirmed manual in-game verification (`2026-12-17`)** |

### Phase 5 — Bannerlord GameBridge & Live Local Web Dashboard

Because GameBridge and the local Web dashboard evolved together through several tightly sequenced milestones, they are preserved below in exact historical order:

- `[x]` **GameBridge-2 & GameBridge-3 — Initial Diagnostic Module & Real-Game Verification** (`0ed2af2`, `2026-12-14`; installed & verified in Bannerlord `v1.4.8.119303`) — Created `CalradiaAI.GameBridge` (`SubModule.xml` v0.2.0, `GameBridgeSubModule`, `CampaignSnapshotBehavior`, `install-gamebridge.ps1` with strict version/changeset/reparse-point/no-overwrite checks). Verified campaign start (`OnCharacterCreationIsOverEvent`) and save load (`OnGameLoadFinishedEvent`) summary logging to Bannerlord's `rgl_log_*.txt`.
- `[x]` **Web-1, Web-1.5 & Web-1.6 — Local ASP.NET Core 10 Dashboard MVP, Public Site & Docs** (`107cd01`, `5fa0150`, `2c03225`, `2026-12-14`) — Built loopback-only `CalradiaAI.Web` (`127.0.0.1:5187`), `SnapshotStore`, 10-second `StalenessMonitorService`, `/hubs/game` SignalR hub with local `@microsoft/signalr 8.0.7`, Turkish command-center UI, `send-demo-snapshots.ps1`, `CalradiaAI.Web.Tests`, and static GitHub Pages site (`docs/`).
- `[x]` **Logging-1 — Dedicated Dual-Channel Logging** (`a728438`, `2026-12-15`) — Added `GameBridgeLogger` writing structured daily-sequenced UTF-8 logs (`%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\gamebridge_DD-MM-YY-N.log`, `FileMode.CreateNew`) without altering native RGL files, plus `CalradiaAI.GameBridge.Tests`. Verified in real Bannerlord execution.
- `[x]` **GameBridge-4 & GameBridge-4.1 — Live Loopback HTTP Publisher & Hardening** (`5c03e81`, `6dc2b99`, `2026-12-15`) — Added 4-second main-thread tick, `CampaignSnapshotFactory`, `LoopbackHttpSnapshotTransport`, non-blocking single-slot `SnapshotPublisher` (`latest-snapshot-wins`, bounded exponential backoff, no infinite 4xx retries), RGL 4xx warning deduplication, removal of racy unload `disconnected` POST, and `MaxGold = int.MaxValue` after live gameplay verified `Geralt / of Rivia` streaming to `CalradiaAI.Web`.
- `[x]` **Web-2 — Live Campaign Dashboard & Connection-State UX** (`a7dfc43`, `2026-12-16`) — Replaced source-only mode badge logic with centralized `resolveDashboardPresentation(serverState, transportState)` in [`wwwroot/app.js`](CalradiaAI.Web/wwwroot/app.js), accurately handling `CANLI OYUN`, `BAĞLANTI BEKLENİYOR`, `VERİ AKIŞI KESİLDİ`, `BAĞLANTI KESİLDİ`, `DEMO VERİSİ`, and `PANEL BAĞLANTISI KESİLDİ`.
- `[x]` **GameBridge-5 & Contracts-3 / Web-3.1 / GameBridge-6 — Regular & Prisoner Roster Collection** (`2988065`, `79f0bbc`, `2026-12-16`) — Implemented main-thread `BannerlordPartyRosterAdapter` & `BannerlordPrisonerRosterAdapter` (`GetElementCopyAtIndex`) feeding TaleWorlds-free `PartyRosterCollector` & `PrisonerRosterCollector`, publishing V2 then V3 snapshots while keeping regular `TroopCount` and prisoners strictly separate.
- `[x]` **Web-4 — Interactive Army, Wounded & Prisoner Viewer** (`5fa5dae`, `2026-12-16`, [`reports/WEB-4-ROSTER-VIEWER-IMPLEMENTATION-REPORT.md`](reports/WEB-4-ROSTER-VIEWER-IMPLEMENTATION-REPORT.md)) — Added singleton `GameDataMetadataProvider`, `PartyRosterPresentationService`, `GET /api/snapshot/latest/roster-details`, interactive `#armyCardButton`, responsive accessible 3-tab modal (`Ordum`, `Yaralılar`, `Esirler`), client-side search/role/sort, SignalR live open-modal refresh, and `roster-viewer.test.cjs`. Visually verified in live Chromium across `1440×900`, `1024×768`, `768×1024`, and `390×844`.
- `[x]` **Contracts-4 / GameBridge-7 / Web-4.1 (V4) & V5 Runtime Hero Culture** (`23c4e24`, `678cd52`, `2026-12-16`) — Added main-thread `Hero.Name` and `Hero.Culture.StringId` extraction, V4/V5 schemas, `IGameDataMetadataProvider.ResolveCultureDisplayName`, universal Hero role `Special` (`Özel`), and strict runtime culture precedence with zero static GameData Hero culture fallback. Automated tests: **221/221 PASS**. Real Bannerlord gameplay verified by the project owner on `2026-12-17` (Section 5).

---

## 5. Latest Real Runtime Verification (2026-12-17 — V5 Gameplay Test)

> **Evidence Boundary:** The table and observations below represent a **user-confirmed manual in-game verification** supplied by the project owner on **`2026-12-17`**, not an independently executed live-game test by the coding agent. Agent-executed Release builds (`0 warnings, 0 errors`) and automated verification (**221/221 tests passing** across all 7 test suites) are documented separately in [`reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md`](reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md).

**Environment Verified:** V5 Release DLLs installed in Mount & Blade II: Bannerlord `v1.4.8.119303` (`CalradiaAI.GameBridge` → `CalradiaAI.Web` `http://127.0.0.1:5187` → **Birlik Üyeleri** modal) against an actual loaded campaign save.

| Hero | Runtime Culture ID | Turkish Presentation | Result |
|---|---|---|---|
| **Geralt** | `vlandia` | `Vlandiya` | User-confirmed verified (overrides static GameData `battania` culture) |
| **Bilgiç Arshul** | `khuzait` | `Kuzait` | User-confirmed verified (dynamic Hero absent from static GameData) |
| **Baharat Tüccarı Janab** | `aserai` | `Aseray` | User-confirmed verified (dynamic Hero absent from static GameData) |

**Additional User-Confirmed Observations (`2026-12-17` — V5 Roster Viewer):**
- Runtime Hero role displays **`Özel`** (`TroopRole.Special`).
- Runtime Hero kind displays **`Kahraman`** (`TroopKind.Hero`).
- Ordinary non-Hero troop cultures continue to localize accurately via `CalradiaAI.GameData`.
- Dynamic Heroes absent from static `GameData` receive their live runtime culture without static fallback.
- Geralt's runtime `vlandia` culture cleanly overrides static `main_hero` `battania` metadata in `gamedata.json`.

### Phase 6 Live Army Analysis Verification (`2026-12-17` — User-Confirmed Live Bannerlord API Output)

> **Evidence Boundary:** Supplied by the project owner from a live `GET /api/snapshot/latest/army-analysis` run against an actual Mount & Blade II: Bannerlord `v1.4.8.119303` campaign (`e4d56e8`), distinct from agent-executed automated tests (`231/231`) and synthetic Chromium QA. This live save had `capturedWoundedCount = 0`; wounded-member inclusion is separately verified by Phase 6 synthetic regression tests.

| Verified Live Field / Metric | Value |
|---|---|
| `schemaVersion` / `source` / `dataFreshness` | `5` / `gameBridge` / `live` (`isDemo: false`, `isStale: false`, `isPartial: false`) |
| `captureStatus` / `capturedTotalCount` / `capturedWoundedCount` / `analyzedMemberCount` | `Complete` / `29` / `0` / `29` (`hasCaptureDiscrepancy: false`, `GameDataVersion: v1.4.8.119303`) |
| Totals (`Total` / `Combat` / `Heroes` / `Resolved` / `Unresolved`) | `29` / `26` / `3` / `29` / `0` |
| Combat Roles & Weighted Average Tier | `Infantry: 9`, `Cavalry: 17`, `WeightedAverageCombatTier: 4.62` |
| Culture Distribution (Resolved `29`) | `Vlandia: 20 (68.97%)`, `Mountain Bandits: 7 (24.14%)`, `Aserai: 1 (3.45%)`, `Khuzait: 1 (3.45%)` |
| Runtime Heroes Verified | `Geralt` (`main_hero` → `vlandia` / `Vlandiya`), `Bilgiç Arshul` (`CharacterObject_2931` → `khuzait` / `Kuzait`), `Baharat Tüccarı Janab` (`CharacterObject_3766` → `aserai` / `Aseray`) |

---

## 6. Future Development Roadmap (Phases 6 to 13)

> **Planning Principle:** Phases 6–13 define the anticipated roadmap from the verified V5 baseline to a complete `v1.0` companion. Items marked `[ ]` are planned—not committed promises of capabilities unsupported by Bannerlord APIs. On `2026-12-19`, **Native In-Game UI Integration** was prioritized as **Phase 8** so CalradiaAI feels like a native Bannerlord mod rather than a separate visible WPF window; previously planned Strategic Campaign Context Expansion and subsequent phases were preserved intact and shifted to Phases 9–13. Every Bannerlord runtime extension is strictly gated on assembly/IL verification against the pinned game version.

---

### Phase 6 — Live Campaign Intelligence Integration *(Completed)*

**Status:** `[x]` Completed & verified *(commit `e4d56e8abd87d3159f002c67ddc98ff9f3b41657`; Release `0w/0e`, `231/231` automated tests passing across all 7 suites, 3-viewport Chromium QA + SignalR Partial refresh, and user-confirmed live Bannerlord `v1.4.8.119303` API verification — see Section 5 and [`reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md`](reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md))*  
**Depends on:** V5 live telemetry pipeline (`[x]`), `CalradiaAI.GameData` (`[x]`), `CalradiaAI.Intelligence` (`[x]`)

#### Objective
Connect the already implemented deterministic `CalradiaAI.Intelligence` engine (`PartyCompositionAnalyzer`) to validated live V5 campaign snapshots in `CalradiaAI.Web` and surface objective, transparent army composition analytics in the dashboard's existing **Birlik Üyeleri** modal.

#### Planned Deliverables
- `[x]` **Runtime Hero-aware Intelligence input:** Extended `CalradiaAI.Intelligence` (`PartyRosterEntry` + `PartyCompositionAnalyzer`, zero new project references) so runtime Hero identity (`IsRuntimeHero`, `RuntimeDisplayName`, `RuntimeCultureId`) is respected during headcount separation and culture distribution—ensuring runtime Hero culture overrides static `GameData` culture, missing runtime Hero culture emits `MissingRuntimeHeroCulture` with zero static fallback, and duplicate/mixed-StringId conflicts emit deterministic warnings.
- `[x]` **Live snapshot adapter in `CalradiaAI.Web`:** Implemented `LiveSnapshotRosterAdapter` mapping validated `SnapshotStore` regular `PartyRosterSnapshot` entries (total `Count` including wounded) into `CalradiaAI.Intelligence` inputs while strictly excluding `PrisonerRoster`.
- `[x]` **Shared `ITroopRepository` reuse:** Implemented `SharedGameDataRepositoryProvider` (`IGameDataRepositoryProvider`) shared by both `GameDataMetadataProvider` and `LiveArmyAnalysisService` (`LoadCount == 1`, zero second disk load of `gamedata.json`, graceful `gameDataUnavailable` degradation).
- `[x]` **Read-only Army Analysis API endpoint:** Implemented `GET /api/snapshot/latest/army-analysis` (`Cache-Control: no-store`, `profile: null`, dedicated Web DTOs) returning:
  - Headcount breakdown (combat troops, heroes, non-combat/template/obsolete, unresolved)
  - Combat role distribution (`Infantry`, `Archer`, `Crossbowman`, `Cavalry`, `HorseArcher`, `MountedCrossbowman`, `Unknown`)
  - Combat tier distribution & weighted average tier (missing tiers explicit, never `0`)
  - Culture distribution (canonical IDs + Turkish display names, honoring runtime Hero cultures)
  - Equipment capability distribution (overlapping counts + explicit Turkish overlap notice)
  - Data-quality diagnostics (mapped cleanly to Turkish UI messages while preserving English diagnostic codes)
  - Explicit freshness, `Partial` / `Unavailable` capture status, and schema-availability metadata (V1 vs V2–V5)
- `[x]` **New Turkish `Analiz` tab in `#rosterModal`:** Added 4th tab (`Analiz`) alongside `Ordum`, `Yaralılar`, and `Esirler` with clear `Partial`, `Unavailable`, `Stale`, `Demo`, `V1`, `GameDataUnavailable`, and `No active campaign` presentation, on-demand loading, coalesced race-safe SignalR live refresh while open, keyboard accessibility, mobile 2×2 tab grid, and zero `innerHTML`.
- `[x]` **Automated regression coverage:** Added unit tests in `CalradiaAI.Intelligence.Tests` (`27/27`), API/integration tests in `CalradiaAI.Web.Tests` (`14/14`), and DOM/UI tests in `roster-viewer.test.cjs` (`36/36`).

#### Strict Constraints
- No opaque/fake "army power score" or numeric combat rating.
- No hardcoded "universal ideal army profile" (profile diagnostics remain opt-in/explicit only).
- No fake upgrade-readiness indicators (static upgrade trees do not prove live XP/gold/horse readiness).
- Regular members and prisoners must never be merged.
- No changes to `CalradiaAI.GameBridge` or `CalradiaAI.Contracts` unless a concrete, verified gap demands it.

#### Exit / Acceptance Criteria
- [x] `CalradiaAI.Intelligence`, `CalradiaAI.Web`, and all test projects build in `Release` with `0 warnings, 0 errors`.
- [x] All C# test suites (`Intelligence.Tests` 27, `Web.Tests` 14, `Contracts.Tests` 50, `GameBridge.Tests` 80, `GameData.Tests` 19, `CalradiaAI.Tests` 5) and `roster-viewer.test.cjs` (36) pass 100% (**231/231**).
- [x] `CalradiaAI.Intelligence` retains zero references to `Contracts`, `GameBridge`, `TaleWorlds.*`, Web/SignalR, WPF, or Ollama.
- [x] Automated tests prove runtime Hero culture overrides static culture in `CultureDistribution`, missing runtime Hero culture never falls back to static culture, prisoners never enter combat totals, and `Partial`/`Stale`/`Unavailable`/V1/missing-GameData states render honestly.
- [x] Responsive browser visual verification confirms the `Analiz` tab renders cleanly across desktop (`1440×900`), tablet (`1024×768`), and mobile (`390×844`) viewports with zero console errors, plus live SignalR Partial refresh.
- [x] Manual user verification against a real Bannerlord `v1.4.8.119303` save confirms live `Analiz` metrics match the in-game party *(project-owner verified on `2026-12-17`: live `gameBridge` V5 snapshot, `29` members / `26` combat / `3` Heroes / `0` wounded / `9` Infantry / `17` Cavalry / `4.62` weighted avg tier / `Vlandia 20`, `Mountain Bandits 7`, `Aserai 1`, `Khuzait 1`; wounded-member inclusion verified separately by automated regression tests)*.

---

### Phase 7 — Context-Aware AI Advisor *(Active Phase — Gemini Helium Cutover; Awaiting User-Side Live Verification)*

**Status:** `[~]` Implemented & cut over to **Gemini Helium (`gemini-helium`)** behind `IAdvisorProvider` *(pre-cutover baseline `4c5d202`; active Ollama runtime removed without silent fallback, F8 `ContextCheck` brought forward for presentation, free-tier disclosure added; Release `0w/0e` & offline automated test suites passing without spending API quota; awaiting user-side live Gemini API, WPF, Whisper, Piper & Bannerlord campaign verification — see [`reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md`](reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md) and historical [`reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`](reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md))*  
**Depends on:** Phase 6 (`[x]`), `IAdvisorProvider` / `GeminiHeliumAdvisor` (`[~]`), `CalradiaAI.GameData` (`[x]`)

#### Objective
Connect the active advisor provider (**Google Gemini Helium `gemini-helium`** via `IAdvisorProvider`, with local Ollama deferred for later reintroduction) to validated live campaign snapshots, deterministic `CalradiaAI.Intelligence` reports, and static `CalradiaAI.GameData` knowledge (including `UpgradeTreeService`) to produce concise, source-grounded Turkish answers for both typed and F8 voice questions.

#### Planned Deliverables
- `[x]` **Shared Context Aggregation & Prompt Builder:** Created & refined data-neutral `CalradiaAI.Advisor` (`net8.0`, zero project/NuGet deps) with `AdvisorContextEnvelope`, `AdvisorJsonSerializer`, `AdvisorPromptBuilder` (explicitly separated `AktifUyeKulturDagilimi` vs. `SavasciBirlikKulturDagilimi` denominators, culture-level retrieval rules, high-salience stale/demo/partial warnings, neutral absent-static-upgrade wording), and Web `AdvisorContextService` + `StaticGameDataRetriever`.
- `[x]` **Provider Boundary & Gemini Helium Cutover (`2026-12-19`):** Introduced `IAdvisorProvider` and implemented `GeminiHeliumAdvisor` (`POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`, default `gemini-helium`, `x-goog-api-key` from `GEMINI_API_KEY` env var only, `AllowAutoRedirect=false`, zero retries, zero startup API calls, `thinkingLevel=LOW`, `maxOutputTokens=2048`, internal thought-part filtering, `MAX_TOKENS` truncation warning, Turkish HTTP 400/401/403/404/429/5xx error messages, session-partitioned 4-turn history). Removed active `OllamaAdvisor` runtime and Ollama settings from WPF without silent fallback.
- `[x]` **Freshness & uncertainty grounding:** Structured freshness flags (`live`, `demo`, `stale`, `partial`, `waiting`, `disconnected`, `noActiveCampaign`, `gameDataUnavailable`), top-level stale/demo/partial warning lines, explicit static-vs-runtime boundary notice, and untrusted-data escaping inside `[VERI_BASLANGIC]` / `[VERI_BITIS]`.
- `[x]` **Graceful API-key-missing & Web-unavailable handling:** Startup `CheckAsync` validates local `GEMINI_API_KEY` and config without consuming Gemini quota; `AdvisorContextClient` (fixed `http://127.0.0.1:5187/api/advisor/context`, `UseProxy=false`, `AllowAutoRedirect=false`, 2.5 s timeout) degrades cleanly to generic Gemini behavior when Web is stopped/unreachable, never reusing old campaign state.
- `[x]` **Shared Advisor library & WPF typed + F8 `ContextCheck` integration:** Implemented `CalradiaAI.Advisor` shared by `CalradiaAI.Web` (`POST /api/advisor/context`, never calls LLM APIs) and `CalradiaAI` (WPF typed and F8 voice paths respecting `Canlı kampanya bağlamını kullan` + `ContextStatus`, preserving the captured context choice across optional F8 review, and showing free-tier data disclosure).
- `[x]` **Unsupported-question guardrails:** System prompt explicitly forbids fabricating uncaptured runtime state (XP, live upgrade readiness, inventory horses, Hero skills/equipment, diplomacy, wars, food, morale) and keeps user questions strictly outside the system prompt.

#### Exit / Acceptance Criteria
- [x] All affected projects build in `Release` (`0 warnings, 0 errors`).
- [x] All offline automated tests (**252/252 PASS** across all 8 suites, including `CalradiaAI.Tests` 12/12) pass without consuming Gemini API quota, covering `GeminiHeliumAdvisor` contract (endpoint, `x-goog-api-key` header, `systemInstruction`, history/session isolation, optional JPEG `inlineData`, thought filtering, `MAX_TOKENS`, HTTP 400/401/403/404/429/5xx, timeout/cancel, zero key leakage, zero startup calls), F8 direct & reviewed `ContextCheck` preservation, Piper Markdown cleanup, Whisper diagnostics, culture-level GameData retrieval, and StringId masking.
- [ ] User-side live verification remains pending: (1) real `GEMINI_API_KEY` smoke test with `gemini-helium`, (2) WPF typed & F8 voice questions with live campaign context ON and OFF, (3) optional F8 review panel preserving context choice, (4) Web-unavailable fallback in WPF, (5) Piper TTS spoken Markdown cleanup listening check, and (6) live Bannerlord `v1.4.8.119303` campaign end-to-end presentation rehearsal.
- [x] Loopback `http://127.0.0.1:5187` restriction preserved for `AdvisorContextClient`; Gemini calls restricted strictly to fixed HTTPS `generativelanguage.googleapis.com` with `AllowAutoRedirect = false`, zero retries, and visible free-tier data-use disclosure.
- [x] Architectural decision, free-tier limits/disclosure, and known limitations documented in [`reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md`](reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md).

---

### Phase 8 — Native In-Game UI Integration *(Active — First Vertical Slice)*

**Status:** `[~]` In progress *(Option A architecture selected after Bannerlord `v1.4.8.119303` assembly verification: native Gauntlet UI overlay inside `CalradiaAI.GameBridge` backed by shared `IAdvisorProvider` in `CalradiaAI.Advisor` and local loopback `CalradiaAI.Web`; WPF retained as temporary fallback until verified in a real campaign — see [`reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md`](reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md))*  
**Depends on:** Phase 6 (`[x]`), Phase 7 (`[~]`), Bannerlord `v1.4.8.119303` Gauntlet UI assembly verification (`[x]`)

#### Objective
Move the CalradiaAI advisor experience directly inside Mount & Blade II: Bannerlord using Bannerlord's native **Gauntlet UI** (`GauntletLayer`, `ViewModel`, verified Native XML prefabs/brushes) so the player can open, query, inspect live campaign context status, and read answers inside the game without switching to a separate visible WPF window.

#### Planned Deliverables (First Vertical Slice)
- `[x]` **Bannerlord `v1.4.8.119303` UI & Runtime Architecture Audit:** Verified `TaleWorlds.Engine.GauntletUI.GauntletLayer(string, int, bool)`, `GauntletMovieIdentifier`, `ScreenManager.TopScreen`, `InputRestrictions`, `InputUsageMask`, `EditableTextWidget`, `ScrollablePanel`, `RichTextWidget`, and Native brushes/fonts; selected Option A (native Gauntlet overlay + local loopback `CalradiaAI.Web` companion hosting shared `IAdvisorProvider`).
- `[x]` **Shared `IAdvisorProvider` / `GeminiHeliumAdvisor` in `CalradiaAI.Advisor`:** Moved `IAdvisorProvider`, `GeminiAdvisorOptions`, and `GeminiHeliumAdvisor` into `CalradiaAI.Advisor` (`net8.0`, zero NuGet deps) so both WPF and `CalradiaAI.Web` share one Gemini implementation with zero duplicated HTTP/API logic.
- `[x]` **Local Companion Advisor Endpoints in `CalradiaAI.Web`:** Added loopback-only `GET /api/advisor/status` (zero Gemini quota spent; local `CheckAsync` + `SnapshotStore` readiness), `POST /api/advisor/ask` (reusing `AdvisorContextService`, `SnapshotStore`, `SharedGameDataRepositoryProvider`, and `IAdvisorProvider` with cancellation, timeout, truncation, and Turkish error propagation), and `POST /api/advisor/clear-history`.
- `[x]` **Native Gauntlet Overlay in `CalradiaAI.GameBridge`:** Implemented `GUI/Prefabs/CalradiaAIAdvisorOverlay.xml`, `GUI/Brushes/CalradiaAIAdvisorBrushes.xml`, `AdvisorOverlayConfig` (configurable hotkey defaulting to conflict-free `F10`, never `F8`), `AdvisorOverlayViewModel`, `AdvisorOverlayController` (safe open/close/Escape/focus-release lifecycle, main-thread UI marshaling, non-blocking cancellable HTTP client), and Turkish Markdown readability formatter with rich-text angle-bracket safety.
- `[x]` **Installer & Automated Test Coverage:** Extended `install-gamebridge.ps1` to deploy `GUI/` assets cleanly; added offline automated & synthetic loopback E2E tests in `CalradiaAI.GameBridge.Tests` (86/86) alongside all 8 suites (**258/258 PASS**, zero Gemini quota consumed).
- `[x]` **WPF Temporary Fallback Preserved:** Kept WPF operational as a temporary fallback (including voice/screenshot) until the native overlay is verified in a real Bannerlord `v1.4.8.119303` campaign.

#### Strict Constraints
- Read-only Bannerlord policy preserved: no save mutation, no automatic troop orders, no keystroke injection, no automatic campaign time mutation.
- Zero external mod dependencies (no UIExtenderEx, Harmony, ButterLib, or MCM).
- `GEMINI_API_KEY` never stored in Bannerlord files, `ui-config.json`, `settings.json`, logs, or UI.
- Visible Turkish Gemini free-tier privacy disclosure inside the native overlay.
- Zero permanent keyboard capture; closing overlay or ending campaign always releases focus and input restrictions.

#### Exit / Acceptance Criteria (6-Level Verification Boundary)
- [x] **1. Source implementation:** Shared provider, Web `/api/advisor/status` + `/api/advisor/ask` + `/api/advisor/clear-history`, native Gauntlet XML/brushes, ViewModel, controller, hotkey config, and installer updates complete.
- [x] **2. Release build:** All 14 repository projects—including `CalradiaAI.GameBridge` against real Bannerlord `v1.4.8.119303` DLLs—build in `Release` with `0 warnings, 0 errors` and zero TaleWorlds DLLs copied.
- [x] **3. Automated tests:** All 8 offline C# + Node.js test suites pass 100% (**258/258 PASS**) without consuming Gemini API quota.
- [x] **4. Synthetic integration tests:** Loopback `GameBridge CompanionAdvisorClient → CalradiaAI.Web /api/advisor/* → FakeIAdvisorProvider` verified end-to-end (including cancellation, timeout, Web-offline, missing key, HTTP 429, and context toggle).
- [x] **5. Actual Bannerlord launch *(owner-reported manual)*:** Updated `CalradiaAI.GameBridge` (with `GUI/`) installed and launched cleanly in Bannerlord `v1.4.8.119303`.
- [~] **6. Actual in-game overlay interaction *(partially verified — owner-reported manual)*:** Repository owner verified `F10` opens the native Gauntlet overlay, Turkish questions enter and submit cleanly, Gemini Helium answers appear inside the overlay, and multiple live army questions produced accurate/coherent responses (including a ~1.85 s live army analysis identifying infantry deficiency and recommending a tactical response). Remaining unverified scenarios: `ESC` input release, mid-flight cancellation, context-OFF isolation, long-response scrolling, and failure-state recovery.

---

### Phase 9 — Strategic Campaign Context Expansion *(Formerly Phase 8 · Deferred Until After Phase 10 · API-Feasibility Gated)*

**Status:** `[ ]` Not started *(explicitly deferred in execution order until after Phase 10; no technical dependency on Phase 10)*  
**Depends on:** Bannerlord `v1.4.8.119303` API audit (`[ ]`), existing `GameBridge` (`[x]`) & `Contracts` (`[x]`)

#### Objective
Expand read-only Bannerlord runtime telemetry beyond gold and rosters—only where verified APIs provide high-value advisor context safely on the main thread.

#### Candidate Telemetry Areas (Subject to Assembly/IL Feasibility Audit)
- `[ ]` **Party sustain & mobility metrics:** Food count/days remaining, party morale, party speed, party size limit, prisoner capacity limit, daily wage/gold change.
- `[ ]` **Clan & kingdom identity:** Clan tier, influence, kingdom membership, player clan culture vs. Hero culture (strictly kept separate).
- `[ ]` **Diplomacy & active wars:** Active kingdom wars, faction relationships, nearby or kingdom-level strategic threats (bounded summary, not full map dump).
- `[ ]` **Fiefs & settlements:** Owned towns/castles/villages, garrison/food/loyalty/prosperity indicators where safely readable.
- `[ ]` **Companion & upgrade-relevant runtime state:** Actual troop XP / upgradeable counts (only if a safe, non-mutating Bannerlord API exists), party horse/war-horse inventory counts (to distinguish real upgrade readiness from static XML requirements).

#### Mandatory Per-Field Gate (Before Any Code)
1. Inspect exact `v1.4.8.119303` `TaleWorlds.*.dll` signatures and IL (no guessing).
2. Verify main-thread safety, nullability, and tick performance cost (must remain sub-millisecond on 4 s tick).
3. Prioritize only fields tied to concrete advisor questions (no indiscriminate full-campaign serialization).
4. Introduce a backward-compatible versioned contract (`Schema V6+`) only when new fields are justified, with measured UTF-8 payload limits.
5. Keep static `GameData` strictly separate from live runtime data.

#### Exit / Acceptance Criteria
- [ ] Written API & IL verification audit completed for every newly collected field against `v1.4.8.119303`.
- [ ] `CalradiaAI.GameBridge` builds in `Release` (`0 warnings, 0 errors`, zero TaleWorlds DLLs copied) and maintains zero TaleWorlds references in non-adapter types.
- [ ] Contracts V1–V5 backward compatibility preserved and verified via automated tests.
- [ ] Measured main-thread tick overhead and UTF-8 payload size stay within documented budgets.
- [ ] User-confirmed manual in-game verification in Bannerlord `v1.4.8.119303` validates every new runtime metric against the in-game UI.

---

### Phase 10 — Native In-Game Voice Integration *(Promoted Ahead of Phase 9 · Active)*

**Status:** `[~]` Active *(promoted ahead of Phase 9 on `2026-12-20` on `develop/gemini-helium`; keeps original Phase 10 numbering; no technical dependency on Phase 9 — see [`reports/PHASE-10-NATIVE-VOICE-REPORT.md`](reports/PHASE-10-NATIVE-VOICE-REPORT.md), [`reports/PHASE-10-VOICE-ACTIVATION-AND-MOD-UX-REPORT.md`](reports/PHASE-10-VOICE-ACTIVATION-AND-MOD-UX-REPORT.md), and [`reports/PHASE-10-VOICE-PIPELINE-AND-CONVERSATION-HISTORY-REPORT.md`](reports/PHASE-10-VOICE-PIPELINE-AND-CONVERSATION-HISTORY-REPORT.md))*  
**Depends on:** Existing voice pipeline (`[~]`), Phase 6 (`[x]`), Phase 7 (`[~]`), Phase 8 (`[~]`)

#### Objective
Deliver a complete native in-game voice interaction loop directly inside Mount & Blade II: Bannerlord (`F10` overlay + configurable `F8` push-to-talk → local `CalradiaAI.Web` companion microphone capture → local `whisper.cpp` Turkish STT → shared `InGameAdvisorService` / `IAdvisorProvider` (`GeminiHeliumAdvisor`) with live campaign context → native Gauntlet response display → local `Piper` Turkish TTS playback) **without requiring the separate WPF window to be open**.

#### Planned Deliverables
- `[x]` **Reusable Local Speech Library (`CalradiaAI.Speech`):** Extracted non-WPF speech services (`PcmSpeechDetector`, `MicrophoneCatalog`, `AudioCapture`, `ProcessRunner`, `TemporaryFile`, `SpeechTextFormatter`, `SpeechServices`, `SpeechSettings`, `SpeechAssetLocator`, `SpeechBenchmark`) into `CalradiaAI.Speech` (`net8.0`, `NAudio 2.2.1`) shared cleanly by both `CalradiaAI` (WPF temporary fallback) and `CalradiaAI.Web` (companion backend) with zero duplication and zero audio dependencies in `CalradiaAI.GameBridge`.
- `[x]` **Loopback Companion Voice Session API (`CalradiaAI.Web`):** Added single-active-session, loopback-only voice endpoints (`GET /api/voice/status`, `POST /api/voice/start`, `POST /api/voice/stop`, `POST /api/voice/cancel`) owning NAudio capture, hard max-duration guard, Whisper STT, shared `InGameAdvisorService` / `GeminiHeliumAdvisor`, and Piper Markdown-cleaned TTS playback with strict temp-WAV cleanup and cancellation.
- `[x]` **Native In-Game `F8` Push-to-Talk & Gauntlet Voice UI (`CalradiaAI.GameBridge`):** Added configurable push-to-talk key (default `F8`, independent of `F10` overlay toggle) via `PushToTalkStateMachine` with duplicate key-down protection, missed key-up/timeout recovery, campaign-end/screen-change/unload cleanup, compact Turkish voice-state indicator (`Hazır`, `Dinleniyor`, `Kayıt durduruluyor`, `Konuşma metne dönüştürülüyor`, `Gemini yanıtı hazırlanıyor`, `Yanıt seslendiriliyor`, `İptal edildi`, error states), and independent voice-output toggle (`Sesli yanıt (Piper)`).
- `[x]` **Offline Automated & Synthetic E2E Tests:** Added comprehensive Phase 10 + stabilization + voice-pipeline/history tests in `CalradiaAI.GameBridge.Tests/NativeVoiceTests.cs` (`8`), `Phase10StabilizationTests.cs` (`6`), and `ConversationHistoryPipelineTests.cs` (`6`) covering asset-root scoring, granular Whisper/Piper diagnostics, correlated `InteractionId` stage logging, single-finalization stop semantics, Piper-failure text preservation, unified voice+typed F10 conversation history, non-destructive history clearing during active turns, non-expiring HUD stages, single-shot module notification, v2 atomic config migration, and optional MCMv5 bridge fallback without consuming Gemini API quota (`278/278` total automated tests passing).
- `[x]` **Phase 10 Stabilization (Voice Activation, Upper-Right HUD, `v0.3.0.0` Identity & Mod Options):** Fixed case-insensitive `CalradiaAI.Web\Models` false asset-root match in `SpeechAssetLocator`, added granular Whisper/Piper/microphone diagnostics + runtime `/api/voice/config` & `/api/voice/test-mic` endpoints, fixed dual `Input` + `ScreenLayer.Input` `F8` detection with rate-limited structured diagnostics, added non-interactive upper-right Gauntlet microphone HUD (`CalradiaAIVoiceHud.xml`), added single-shot native lower-left `InformationManager.DisplayMessage` module-loaded notification, bumped module identity to `CalradiaAI — Sefer Danışmanı` (`v0.3.0.0`), and added optional reflection-based MCMv5 Mod Options integration (`Optional="true"`) alongside a built-in native Gauntlet Settings screen (`CalradiaAISettingsOverlay.xml`) persisted atomically in schema v2 `ui-config.json`.
- `[x]` **Phase 10 Voice Pipeline Recovery & Unified F10 Conversation History:** Fixed `CloseOverlay()` prematurely cancelling in-flight Whisper/Gemini/Piper turns when toggling `F10` closed, fixed upper-right HUD hiding prematurely during `Thinking`/`Speaking` while `F10` is closed, fixed stop/poll race condition, added single-source-of-truth `ConversationHistoryStore` (`GET /api/advisor/history`) merging `[Sesli]` (Whisper transcript) and `[Yazılı]` turns live in `F10` with non-destructive `ClearInactiveHistory()`, added correlated `InteractionId` stage logging (`%LOCALAPPDATA%\CalradiaAI\Logs\Web\` + `GameBridge\`), guaranteed Piper failures never suppress valid Gemini text answers, and deduplicated unchanged MCMv5 setter callbacks (`ValuesEqual`).
- `[x]` **Phase 10 Dual-Model Advisor Integration (Gemma 4 26B A4B + Gemini 3.5 Flash-Lite):** Replaced default active `GeminiHeliumAdvisor` (moved to dormant legacy; code and tests preserved) with shared `GeminiGenerateContentClient` + `Gemma26BAdvisor` (`gemma-4-26b-a4b-it`, `HIGH` strategic default) + `GeminiFlashLiteAdvisor` (`gemini-3.5-flash-lite`, `MINIMAL` fast default) behind `AdvisorModelRouter`. Added zero-LLM structured `AdvisorIntentClassifier` (separating static/live/multi-source vs. reasoning complexity and handling follow-ups without sticky Gemma lock), configurable per-model TPM/RPM/RPD headroom `AdvisorUsageTracker`, strictly bounded single alternate-model fallback on `429`/`503`/local capacity gate only (never `400`/`401`/`403`/`404`/timeout/cancel, never Helium), shared cross-model multi-turn history, companion `/api/advisor/config` & `/api/advisor/usage`, GameBridge `Danışman Modu` (`Otomatik`, `Gemma 4 26B`, `Flash-Lite`) in MCMv5 + native Settings, compact F10 model badges (`Gemma 4 26B`, `Flash-Lite`, `Flash-Lite (Yedek)`), and `304/304` offline passing tests with zero Gemini quota spent (see [`reports/PHASE-10-DUAL-MODEL-GEMMA-FLASH-LITE-INTEGRATION-REPORT.md`](reports/PHASE-10-DUAL-MODEL-GEMMA-FLASH-LITE-INTEGRATION-REPORT.md)).
- `[x]` **Phase 10 UX Follow-up (Turkish Unicode Integrity, Native F10 Chat Redesign & Context Efficiency):** Audited all 14 Unicode boundaries and Bannerlord `.fnt` glyphs (confirming all 12 Turkish glyphs present), hardened explicit UTF-8 HTTP transport (`ReadUtf8StringAsync` + `UnsafeRelaxedJsonEscaping` + explicit UTF-8 XML declarations), added privacy-safe `UnicodeIntegrityDiagnostics` / `UnicodeBoundaryInspector` and narrowly bounded Stage 4b intra-word `?`/`U+FFFD` recovery in `TroopEntityResolver`, redesigned F10 into a spacious native Gauntlet chat-bubble layout (`980 × 820`, `MBBindingList` in-place reconciliation, `ChatScrollCoordinator` preserving scroll position while reading history, fixed bottom composer), added intent-aware context minimization (`AdvisorPromptBuilder.BuildForIntent`, cutting simple Flash-Lite prompt bloat by ~80–90% while preserving full strategic Gemma evidence) + per-component `AdvisorContextSizeDiagnostics`, and verified Gemma `HTTP 503` bounded single fallback from live companion logs (`311/311` offline tests passing with zero Gemini quota spent — see [`reports/PHASE-10-UNICODE-F10-UX-AND-CONTEXT-EFFICIENCY-REPORT.md`](reports/PHASE-10-UNICODE-F10-UX-AND-CONTEXT-EFFICIENCY-REPORT.md)).
- `[x]` **WPF Temporary Fallback Preserved:** Kept `CalradiaAI` WPF building (`0 warnings, 0 errors`) and passing all `13/13` `CalradiaAI.Tests` via the shared `CalradiaAI.Speech` library and default `AdvisorModelRouter` for temporary fallback and WPF-only features (optional screenshot capture & transcription review).

#### Exit / Acceptance Criteria
- [x] All affected projects (15/15 including `CalradiaAI.Advisor`, `CalradiaAI.Speech`, `CalradiaAI.Web`, `CalradiaAI`, `CalradiaAI.GameBridge` `v0.3.0.0` against real `v1.4.8.119303` DLLs, and all test projects) build in `Release` (`0 warnings, 0 errors`, zero TaleWorlds/WPF/NAudio/MCM leakage into `GameBridge`).
- [x] All offline automated and synthetic E2E test suites (`311/311` across 8 test suites) pass 100% with zero Gemini API quota consumed, live loopback `GET /api/voice/status` confirms `whisperAvailable=true`, `piperAvailable=true`, `microphoneAvailable=true`, and local `piper.exe` + `whisper-cli.exe` round-trip verified (`exit=0`).
- [ ] Owner-side live API, hardware & in-game verification confirms `v0.3.0.0` module notification, Turkish Unicode integrity (`Vlandiya Öncüsü`), redesigned native F10 chat-bubble layout & predictable scrolling, reduced live Flash-Lite prompt tokens & component diagnostics, upper-right microphone HUD through all stages, Mod Options / native Settings screen (`Danışman Modu`), `F8` push-to-talk → Whisper Turkish transcription → dual-model routed live-context answer → interruptible Piper Turkish playback, context ON/OFF, cancellation, missing Whisper/Piper resilience, and clean gameplay input restoration without opening WPF.

---

### Phase 11 — Advanced Advisor Capabilities *(Formerly Phase 10)*

**Status:** `[ ]` Not started  
**Depends on:** Phase 7 (`[~]`), Phase 9 (`[ ]` for runtime-dependent advice), `UpgradeTreeService` (`[x]`)

#### Objective
Deliver structured, high-value Turkish advisory workflows—strictly bounded to verified runtime data and static game facts, with explicit assumptions and zero save/game mutation.

#### Candidate Capabilities (Strictly Data-Gated)
- `[ ]` **Army composition planning:** Compare current live `ArmyCompositionReport` against explicit player-selected goals (e.g., siege assault, open-field anti-cavalry, horse-archer skirmish) using configurable `ArmyCompositionProfile` rules rather than hidden heuristics.
- `[ ]` **Troop upgrade-path & resource planning:** Explain branching paths via `UpgradeTreeService` (`horse` vs `war_horse` counts, tier progression). **Hard rule:** Actual *upgrade readiness* ("you can upgrade 8 recruits right now") may only be reported if Phase 8 verifies real runtime troop XP, inventory mounts, gold, and perk/upgrade conditions; static XML requirements alone are never presented as live readiness.
- `[ ]` **Recruitment & culture-aware guidance:** Suggest regional troop trees using static `GameData` cultures/roles alongside verified campaign context.
- `[ ]` **Companion, party & strategic decision support:** Offer option comparisons with explicit trade-offs, assumptions, and confidence boundaries (grounded in Phase 8 diplomacy/fief/sustain telemetry when available).

#### Exit / Acceptance Criteria
- [ ] Every advisory workflow documents its required verified data inputs and explicit fallback behavior when optional telemetry is missing.
- [ ] Automated scenario tests verify that static upgrade paths never fabricate live upgrade-readiness claims and that recommendations cite verified numbers only.
- [ ] Strict read-only policy preserved (zero save mutation, zero input injection).
- [ ] User-confirmed manual gameplay testing validates practical clarity and conciseness of Turkish advice.

---

### Phase 12 — Reliability, Performance, and Security Hardening *(Formerly Phase 11)*

**Status:** `[ ]` Not started *(cross-cutting practices active continuously; formal integration gate before release)*  
**Depends on:** Phases 6–11 feature-complete (`[ ]`)

#### Planned Deliverables
- `[ ]` **Lifecycle & failure resilience:** Clean startup/shutdown across in-game UI, companion Web backend, `IAdvisorProvider` (`GeminiHeliumAdvisor`), and Bannerlord; graceful recovery when `GEMINI_API_KEY` is missing, quota is exhausted, `CalradiaAI.Web` restarts while Bannerlord is running, or Bannerlord closes abruptly.
- `[ ]` **Performance & large-roster stress testing:** Benchmark 256-entry regular + 256-entry prisoner rosters across GameBridge tick, Web parsing/analysis, SignalR broadcast, and browser rendering; verify bounded memory usage and zero handle/temp-file leaks over extended sessions.
- `[ ]` **Security & privacy audit:** Re-verify loopback-only Web binding (`127.0.0.1:5187`), fixed HTTPS Gemini endpoint (`generativelanguage.googleapis.com`, `AllowAutoRedirect = false`), zero API key persistence/logging, Host/Origin guards, zero permissive CORS, zero external CDNs, zero `innerHTML`, strict request size limits, safe `Temp` WAV cleanup, and zero accidental PII/save/XML files in Git.
- `[ ]` **Piper & model version pinning:** Resolve the `download-models.ps1` unpinned `main` URL vs. `piper.exe` `1.2.0` (`2023.11.14-2`) / `1.5+` compatibility issue documented in `THIRD_PARTY_NOTICES.md`.
- `[ ]` **Safe GameBridge installation & duplicate-module prevention:** Harden `install-gamebridge.ps1` and backup/uninstall guidance so duplicate `CalradiaAI.GameBridge` copies cannot silently conflict in Bannerlord's `Modules\` folder.
- `[ ]` **Cross-subsystem regression suite:** Single repeatable verification script running all Release builds and every C# + Node.js automated suite.

#### Exit / Acceptance Criteria
- [ ] All projects build cleanly in `Release` (`0 warnings, 0 errors`).
- [ ] Full automated regression suite passes 100%, including stress/soak and failure-injection tests.
- [ ] Piper engine + model version compatibility verified end-to-end with pinned versions/hashes.
- [ ] Security/privacy checklist audited with zero high/medium findings.

---

### Phase 13 — Packaging, Release, and Final Verification *(Formerly Phase 12)*

**Status:** `[ ]` Not started  
**Depends on:** Phases 6–12 complete and verified (`[ ]`)

#### Planned Deliverables
- `[ ]` **Repeatable Release build & packaging workflow:** Clean, scripted Release build producing consistent artifacts, versioned `SubModule.xml` (moving beyond `v0.2.0`), and SHA-256 checksums.
- `[ ]` **Clean-machine installation & setup guide:** Step-by-step Turkish user guide covering Windows 11 prerequisites (`.NET` runtimes, `GEMINI_API_KEY` environment setup for Gemini Helium — plus optional future local provider notes, Whisper, Piper, GameData extraction, GameBridge install/backup/uninstall, dashboard + in-game UI launch, troubleshooting).
- `[ ]` **Synchronized documentation:** Align root [`README.md`](README.md), [`CalradiaAI.Contracts/README.md`](CalradiaAI.Contracts/README.md), English subsystem READMEs, GitHub Pages site ([`docs/`](docs/)), `ROADMAP.md`, and release notes with the actual release state.
- `[ ]` **Final privacy & licensing review:** Re-audit [`LICENSE`](LICENSE) and [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) for any newly added components, confirm TaleWorlds MTLA non-commercial notice and Piper DFKI notice accuracy, and ensure zero copyrighted Bannerlord assets or models are committed/packaged improperly.
- `[ ]` **End-to-end clean-machine & live-game acceptance pass:** Full user-confirmed walkthrough from clean install through live Bannerlord campaign, Web dashboard, `Analiz` tab, and `F8` contextual voice Q&A.

#### Exit / Acceptance Criteria
- [ ] Reproducible clean-machine setup succeeds following documentation alone.
- [ ] All automated tests, security checks, and manual in-game end-to-end scenarios pass on the release candidate.
- [ ] All public and technical documentation matches shipped code with zero broken links or stale claims.
- [ ] Release notes, semantic version tags, and SHA-256 artifact manifests published.

---

## 7. Phase Dependency Graph & Parallelization Analysis

```mermaid
flowchart TD
  P0["Phase 0: Foundation & Licensing [x]"]
  P1["Phase 1: WPF + Ollama MVP [x/~]"]
  P2["Phase 2: Voice Pipeline F8/Whisper/Piper [~]"]
  P3["Phase 3: Screenshot Context [~]"]
  P4["Phase 4: GameData, Intelligence & Contracts V1-V5 [x]"]
  P5["Phase 5: GameBridge & Live Web Dashboard V5 [x]"]

  P6["Phase 6: Live Campaign Intelligence Integration [x]"]
  P7["Phase 7: Context-Aware AI Advisor (Gemini Cutover) [~]"]
  P8["Phase 8: Native In-Game UI Integration [~]"]
  P10["Phase 10: Native In-Game Voice Integration [~] (Promoted Next)"]
  P9["Phase 9: Strategic Campaign Context Expansion [ ] (Deferred After P10)"]
  P11["Phase 11: Advanced Advisor Capabilities [ ]"]
  P12["Phase 12: Reliability, Performance & Security Hardening [ ]"]
  P13["Phase 13: Packaging, Release & Final Verification [ ]"]

  P0 --> P1 --> P2
  P1 --> P3
  P0 --> P4 --> P5

  P4 --> P6
  P5 --> P6
  P6 --> P7
  P1 --> P7
  P4 --> P7

  P7 --> P8
  P5 --> P8
  P7 --> P10
  P8 --> P10
  P2 --> P10
  P5 --> P9
  P7 --> P11
  P9 --> P11

  P6 --> P12
  P7 --> P12
  P8 --> P12
  P9 --> P12
  P10 --> P12
  P11 --> P12
  P12 --> P13
```

### Critical Path vs. Parallelizable Work
- **Active critical path to hands-free in-game advisor:** `Phase 5 (Done)` → `Phase 6 (Live Intelligence in Web, Done)` → `Phase 7 (Context-Aware Gemini Advisor)` → `Phase 8 (Native In-Game Gauntlet UI)` → **`Phase 10 (Native In-Game Voice Integration, Active — Promoted Ahead of Phase 9)`**.
- **Parallelizable / deferred tracks:**
  - **Phase 9 (Strategic Campaign Context Expansion)** is intentionally scheduled after Phase 10; Phase 10 has zero technical dependency on Phase 9 because voice advising reuses the existing V5 snapshot and `AdvisorContextService`.
  - **Phase 11 (Advanced Advisor Capabilities)** builds on Phase 7 + Phase 9 strategic telemetry once verified.
  - **Phase 12 (Hardening)** items such as Piper version pinning, `CalradiaAI.Contracts/README.md` sync, and `docs/` refresh can be executed incrementally alongside Phases 7–11, with a final integration gate before **Phase 13**.

---

## 8. Final Project-Wide Acceptance Checklist ("Definition of Complete")

CalradiaAI is considered **complete for its `v1.0` local release** only when **every** criterion below is satisfied:

- [ ] **Live Bannerlord Telemetry:** `CalradiaAI.GameBridge` reliably publishes validated, read-only campaign snapshots (including regular members, wounded counts, prisoners, runtime Heroes + cultures, and any verified Phase 8 metrics) to `http://127.0.0.1:5187` without impacting gameplay or mutating saves.
- [ ] **Live Web Dashboard & Intelligence:** `CalradiaAI.Web` displays live connection/stale state, interactive `Ordum` / `Yaralılar` / `Esirler` views, and deterministic `Analiz` metrics backed by `CalradiaAI.GameData` and `CalradiaAI.Intelligence`—with honest `Partial`/`Unavailable`/`Stale`/`Demo` reporting.
- [ ] **Context-Aware Turkish AI Advisor:** Active `IAdvisorProvider` (**Google Gemini Helium `gemini-helium`**, with optional future local provider support) answers Bannerlord questions in concise Turkish using verified live telemetry, deterministic army analysis, and static GameData knowledge—without fabricating uncaptured runtime state or fake upgrade readiness.
- [ ] **Integrated Voice & Optional Vision:** `F8` push-to-talk captures speech via NAudio + `whisper.cpp`, injects current live campaign context (+ optional validated Bannerlord screenshot), generates a concise Turkish answer, and speaks it via Piper (when enabled) while Bannerlord stays in the foreground.
- [ ] **Privacy, Security & Licensing:** Local game telemetry/voice (`127.0.0.1`), direct HTTPS Gemini API boundary (`GEMINI_API_KEY` env var only, zero key leaks, free-tier disclosure), zero telemetry/proxy, zero external CDNs, zero `innerHTML`, zero copyrighted Bannerlord XML/datasets in Git, pinned Piper model/engine compatibility, and accurate [`LICENSE`](LICENSE) + [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
- [ ] **Verification Complete:** Zero-warning, zero-error `Release` builds across all projects; 100% passing automated C# + Node.js regression suites; browser visual verification across viewports; reproducible clean-machine setup; and user-confirmed end-to-end gameplay verification in Bannerlord.

---

## 9. Known Risks, Technical Limitations & Open Issues

| Area | Status | Description & Mitigation |
|---|---|---|
| **Bannerlord Version Pinning (`v1.4.8.119303`)** | `[!]` | `CalradiaAI.GameBridge` and `CalradiaAI.GameData` are strictly pinned to `v1.4.8` / `Compile Changeset: 119303`. Any future Bannerlord patch will require re-verifying `TaleWorlds.*.dll` IL signatures, re-running GameData extraction, and updating installer version guards—never bypassing version checks. |
| **Piper Model/Engine Compatibility & Licensing** | `[!]` | `CalradiaAI/download-models.ps1` downloads `tr_TR-dfki-medium` from unpinned `main` (retrained on `rdh` `CC0` + `marytts/dfki-ot-data` `CC BY-NC-SA 4.0`, requiring **Piper `1.5+`**), while local `piper.exe` `2023.11.14-2` (`1.2.0`) compatibility with the new weight is untested. Commercial redistribution of DFKI model weights is unverified (`Legal Review Required`). Pin compatible versions in Phase 11. |
| **TaleWorlds Mod Terms (MTLA)** | `[!]` | Original `CalradiaAI.GameBridge` C# source is MIT-licensed, but compiling/distributing it as a Bannerlord mod is additionally governed by TaleWorlds MTLA (non-commercial, game-bound use; `Legal Review Required`). Documented in [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md). |
| **WPF / Live Hardware Verification Gap** | `[~]` | Offline `CalradiaAI.Tests` (12/12) pass in Release, and `--local` / `--foreground` / `--gemini-live` harnesses exist, but user-side live microphone/Whisper/Piper/Gemini/Bannerlord-screenshot runs remain pending manual execution. |
| **Static vs. Runtime Upgrade Readiness** | `[x]` (Scoped) | `CalradiaAI.GameData` (`UpgradeTreeService`) captures static XML `upgrade_requires` categories (`horse` vs `war_horse`), NOT runtime troop XP, party gold, inventory mounts, or perk discounts. Advisor layers must never claim an upgrade is currently executable without Phase 8 runtime verification. |
| **Modded Troops & Cultures** | `[x]` (Handled) | Unknown modded `TroopStringId`s are accepted by Contracts and displayed with `Tanımlanamadı`; unknown runtime Hero `runtimeCultureId`s are preserved verbatim (never fabricated). Parties exceeding 256 unique troop or prisoner types deterministically truncate by ordinal ID and report `Partial`. |
| **Secondary Docs Drift** | `[~]` | [`CalradiaAI.Contracts/README.md`](CalradiaAI.Contracts/README.md) (V1–V2) and [`docs/index.html`](docs/index.html) (Web-1) lag behind current V5 reality; `SubModule.xml` still shows `v0.2.0`. Sync planned before release. |
| **Same-Machine Local Trust Boundary** | `[x]` (Documented) | Loopback binding (`127.0.0.1`) blocks LAN/remote exposure, but does not isolate CalradiaAI from malicious processes running under the same Windows user account. |

---

## 10. Architecture & Product Decision Log

| Date | Decision | Rationale & Evidence |
|---|---|---|
| `2026-11-14` | Local-only `.NET 8` WPF + Ollama `qwen3.5:9b` (`think: false`, `keep_alive: "0"`) + CPU Whisper + Piper | Protects privacy, eliminates paid API keys, minimizes Bannerlord VRAM contention during gameplay (`AGENTS.md`; initial `CODEX_FIRST_TASK.md` prompt later removed in `2026-12-19` cleanup). |
| `2026-12-14` | Read-only `v0.x` advisor policy (`SyncData` empty, no key injection) | Prevents save corruption and keeps scope safe and deterministic (`AGENTS.md`, `GameBridgeSubModule.cs`). |
| `2026-12-14` | Separate `CalradiaAI.Contracts` (`netstandard2.0`, zero NuGet deps) + `CalradiaAI.Web` (`net10.0`, `127.0.0.1:5187`, local SignalR JS, zero CDNs) | Allows GameBridge (`netstandard2.0`) and Web (`net10.0`) to share exact DTOs/validation without framework conflicts or external CDN dependencies (`107cd01`). |
| `2026-12-15` | Dual-channel GameBridge logging (`GameBridgeLogger` + untouched RGL `Debug.Print`) | Preserves Bannerlord's native RGL logs untouched while giving CalradiaAI detailed daily-sequenced diagnostics (`a728438`). |
| `2026-12-15` | Non-blocking single-slot `SnapshotPublisher` (`latest-snapshot-wins`), `MaxGold = int.MaxValue`, no unload `disconnected` HTTP race | Guarantees Bannerlord's main thread never blocks on HTTP I/O; aligns gold cap with verified `Int32` `Hero.Gold`; relies on Web's 10 s stale monitor for abrupt game exit (`5c03e81`, `6dc2b99`). |
| `2026-12-16` | `CalradiaAI.GameData` (`net8.0`) writing `gamedata.json` to `%LOCALAPPDATA%` instead of Git | Prevents committing copyrighted TaleWorlds XML/datasets; natively consumable by both `.NET 8` (WPF, Intelligence) and `.NET 10` (Web) without `netstandard2.0` shims (`5240e2c`). |
| `2026-12-16` | `CalradiaAI.Intelligence` isolated from `Contracts`, `GameBridge`, `TaleWorlds.*`, Web, WPF, and Ollama | Keeps army-composition analytics pure, deterministic, fast (`~11 µs`), and reusable across Web and WPF (`e90950e`). |
| `2026-12-16` | Separate `PrisonerRoster` (V3) with no prisoner wounded count; never merged into `TroopCount` | Matches verified `v1.4.8.119303` IL (`MobileParty.AddPrisoner` has no wounded parameter; `TroopCount` = `MemberRoster.TotalManCount`) (`79f0bbc`). |
| `2026-12-16` | Runtime Hero identity (`IsHero`, `RuntimeDisplayName` in V4) and runtime Hero culture (`RuntimeCultureId` in V5, `Hero.Culture` direct field) + universal Hero role `Special` (`Özel`) with zero static culture fallback | Resolves dynamically spawned companions (`CharacterObject_*`) and overrides inaccurate static `main_hero` culture (`battania` → live `vlandia`) without substituting Clan/Kingdom culture (`23c4e24`, `678cd52`). |
| `2026-12-17` | Phase 6 shared singleton `SharedGameDataRepositoryProvider`, runtime-Hero-aware `CalradiaAI.Intelligence` (`(TroopStringId, IsRuntimeHero)` key), `profile: null` analysis endpoint, and native DOM/CSS `Analiz` tab | Avoids loading `gamedata.json` twice (`LoadCount == 1`), keeps `CalradiaAI.Intelligence` free of `Contracts`/`TaleWorlds.*`, prevents fake power scores/universal profiles, and preserves zero `innerHTML`/CDN boundaries (`e4d56e8`, `reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md`). |
| `2026-12-17` | Phase 7 data-neutral `CalradiaAI.Advisor` (`net8.0`, zero deps), Web `POST /api/advisor/context` (atomic single `DashboardState`, no Ollama in Web), single `OllamaAdvisor` transport in WPF, session-partitioned history, and typed-only scope (F8 voice deferred to Phase 9) | Prevents duplicate Ollama HTTP clients and second `gamedata.json` loads, isolates untrusted dynamic data from system instructions, prevents cross-campaign history leakage, and preserves existing F8 voice stability (`f846915`, `reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`). |
| `2026-12-17` | Phase 7 refinement: separated active-member vs. combat-troop culture lines with explicit denominators, raised default `OllamaMaxOutputTokens` (`220` → `320`), added `done_reason == "length"` truncation detection, elevated stale-data warning salience, and replaced `"son kademe"` prompt phrasing with neutral static-vs-live upgrade wording | Resolved real `qwen3.5:9b` A/C/D/E integration defects (truncation at 220 tokens, mixed culture denominators, overstated static upgrade finality, and buried stale warning) without changing Contracts or adding dependencies (`7e92410`, `reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`). |
| `2026-12-19` | Speech/TTS/GameData refinement: masked Pass 1 canonical StringId spans before Pass 2 phrase matching, added Pass 3 culture-level retrieval prioritizing live roster troops, added `SpeechTextFormatter` before Piper TTS, added WinMM `MicrophoneCatalog` (preserving `MicDeviceNumber=0`), PCM RMS/clipping diagnostics, pinned opt-in `ggml-large-v3-turbo-q5_0.bin` download + offline WER/CER benchmark harness (CPU-only `-ng` default), and optional F8 transcription review preserving `useCampaignContext=false` | Eliminated `steppe_bandits_chief` false positive on `mountain_bandits_raider`, resolved `"Dağ Haydutları"` / `"Dağ Haydutu"` upgrade trees, stopped Piper from reading Markdown syntax aloud, and gave the owner safe evidence-driven Turkish STT tooling without touching Phase 8/9 boundaries (`821af85`, `30c85cc`, `ff5496a`). |
| `2026-12-19` | Presentation cutover to **Google Gemini Helium (`gemini-helium`)** behind `IAdvisorProvider`, removal of active Ollama runtime (no silent fallback), and minimal F8 `ContextCheck` context wiring | Delivers a reliable, GPU-contention-free end-to-end academic presentation demo on a two-day deadline while preserving local GameBridge, Web Dashboard, GameData, Intelligence, Whisper STT, and Piper TTS; `IAdvisorProvider` keeps local Ollama development/training cleanly deferred rather than permanently abandoned (`reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md`). |
| `2026-12-19` | Prioritized **Phase 8 — Native In-Game UI Integration** using Option A (native Bannerlord `v1.4.8.119303` Gauntlet UI overlay in `CalradiaAI.GameBridge` communicating over loopback with existing `CalradiaAI.Web` hosting shared `IAdvisorProvider` / `GeminiHeliumAdvisor` from `CalradiaAI.Advisor`); shifted Strategic Campaign Context Expansion to Phase 9 | Eliminates the need for a separate visible WPF window without embedding WPF into Bannerlord, without duplicating Gemini HTTP logic or `gamedata.json`/`SnapshotStore` caches, and without introducing UIExtenderEx/Harmony or `netstandard2.0` NuGet assembly conflicts (`reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md`). |
| `2026-12-20` | Promoted **Phase 10 — Native In-Game Voice Integration** ahead of Phase 9 (preserving original phase numbers; no artificial dependency between Phase 9 and Phase 10); extracted shared `CalradiaAI.Speech` (`net8.0`) hosted by `CalradiaAI.Web` (`127.0.0.1:5187`) while keeping `CalradiaAI.GameBridge` (`netstandard2.0`) free of NAudio/Whisper/Piper/WPF | Completes the end-to-end hands-free in-game presentation experience (`F10` overlay + `F8` push-to-talk → Whisper → Gemini Helium → Piper) without requiring the separate WPF window, while keeping WPF as a clean temporary fallback (`reports/PHASE-10-NATIVE-VOICE-REPORT.md`). |
| `2026-12-20` | Phase 10 Stabilization on `develop/gemini-helium`: scored `SpeechAssetLocator` on actual Whisper/Piper binaries (fixing case-insensitive `CalradiaAI.Web\Models` match), added dual `Input` + `ScreenLayer.Input` F8 polling, non-interactive upper-right Gauntlet mic HUD, single-shot lower-left `InformationManager` loaded notification, `v0.3.0.0` release identity (`CalradiaAI — Sefer Danışmanı`), and zero-dependency optional MCMv5 reflection bridge (`Optional="true"`) + native Gauntlet Settings fallback persisted atomically in v2 `ui-config.json` | Eliminates the first-test `Whisper modeli bulunamadı` and silent-F8 defects, provides immediate in-game visual feedback, and exposes Mod Options cleanly for both MCMv5 and non-MCM installations without adding mandatory Harmony/ButterLib/UIExtenderEx/MCM dependencies (`reports/PHASE-10-VOICE-ACTIVATION-AND-MOD-UX-REPORT.md`). |
| `2026-12-20` | Phase 10 Follow-up on `develop/gemini-helium`: added bounded Bannerlord Turkish Whisper vocabulary (`BannerlordTurkishVocabularyProvider`, ≤ 400 chars, `--prompt` fallback), cached 5-stage `TroopEntityResolver` (Turkish/diacritic/alias/fuzzy, explicit `Eşkıya` ambiguity, `/ , ve` multi-entity splitting over full GameData catalog), Contracts V6 `WorldContextSnapshot` (512 KiB, 120 fortified settlements + diplomacy + siege + attached army) with `SettlementIntelligenceService` assault-feasibility routing, playback-layer `StopPlaybackAsync` (`POST /api/voice/stop-playback`) + safe F8 (`SuppressUntilKeyRelease`) & native `SpeechInterruptLayer` ESC interception, and F10 raw+resolved timeline transparency (`293/293` tests, 0 Gemini quota) | Resolves real-game Whisper recognition errors (`valandiya`/`eşkiya`), decouples troop upgrade queries from current party membership, resolves global named settlements (`Poros`) independently of player proximity with strict `null`-vs-`0` honesty, and enables immediate F8/ESC voice playback interruption without triggering recording or Bannerlord's pause menu (`reports/PHASE-10-TURKISH-SPEECH-AND-ENTITY-RESOLUTION-REPORT.md`). |
| `2026-12-20` | Phase 10 Dual-Model Production Cutover on `develop/gemini-helium`: promoted **Gemma 4 26B A4B (`gemma-4-26b-a4b-it`, `HIGH`)** as primary strategic advisor + **Gemini 3.5 Flash-Lite (`gemini-3.5-flash-lite`, `MINIMAL`)** as fast advisor via deterministic zero-LLM `AdvisorIntentClassifier`, configurable TPM headroom (`AdvisorUsageTracker`), strictly bounded `429`/`503`/local-capacity single alternate fallback, shared cross-model history, `Danışman Modu` settings, and F10 model badges; moved `GeminiHeliumAdvisor` to dormant legacy (`304/304` offline tests, 0 Gemini quota) | Balances deep Bannerlord tactical/settlement/multi-entity reasoning on Gemma 4 26B (while respecting its 16K TPM envelope via local headroom & fast routing) with low-latency Flash-Lite lookups, eliminates silent Helium/Ollama fallback, and preserves deterministic GameData/Intelligence/Contracts V6 authority (`reports/PHASE-10-DUAL-MODEL-GEMMA-FLASH-LITE-INTEGRATION-REPORT.md`). |
| `2026-12-21` | Phase 10 UX Follow-up on `develop/gemini-helium`: hardened end-to-end UTF-8 transport (`ReadUtf8StringAsync`, `UnsafeRelaxedJsonEscaping`, UTF-8 XML declarations), added privacy-safe Unicode boundary diagnostics + narrowly bounded Stage 4b intra-word `?`/`U+FFFD` recovery in `TroopEntityResolver`, redesigned native F10 Gauntlet UI into a spacious chat-bubble timeline (`MBBindingList` in-place diffing + `ChatScrollCoordinator`), and added intent-first prompt minimization (`AdvisorPromptBuilder.BuildForIntent`) + component-level `AdvisorContextSizeDiagnostics` (`311/311` offline tests, 0 Gemini quota) | Eliminates transport/resolver Turkish Unicode fragility (while pinpointing any Bannerlord native clipboard corruption at `GameBridgeInput`), replaces the cramped monolithic F10 text box with a readable modern native chat layout that respects manual scroll reading position, and cuts ~80–90% prompt bloat on simple Flash-Lite requests while preserving full strategic evidence for Gemma 4 26B (`reports/PHASE-10-UNICODE-F10-UX-AND-CONTEXT-EFFICIENCY-REPORT.md`). |
| `2026-12-21` | Phase 10 UX Evolution on `develop/gemini-helium`: added compact upper-right floating campaign button (`CalradiaAIFloatingButton`, passthrough `DoNotAcceptEvents="true"` + `InputUsageMask.Mouse`), replaced oversized centered F10 overlay with a responsive right-side animated drawer (`AdvisorDrawerAnimator`, 220 ms slide+fade via `PositionXOffset` & `SetGlobalAlphaRecursively`, detach only after close finishes), fixed Gauntlet `CoverChildren` + `StretchToParent` empty-bubble bug, extracted deterministic `InputPriorityResolver` (`ESC`/`F8`/`F10`), and introduced Contracts **V7** (`768 KiB`) live `Kingdom.All` / `Armies` / `AlliedKingdoms` / `StanceLink` telemetry + `KingdomIntelligenceService` + `KingdomWarDecision` (`KingdomStrategicFocused` → Gemma 4 26B; `325/325` offline tests, 0 Gemini quota) | Turns CalradiaAI into an unobtrusive Bannerlord-native animated side drawer with tight content-hugging message bubbles, preserves campaign map usability & deterministic ESC/F8/F10 priority, and grounds war-declaration advice (`Batı İmparatorluğu'na savaş açmalı mıyım?`) in verified live military, territorial, and diplomatic data without world-registry prompt bloat (`reports/PHASE-10-POPUP-ADVISOR-AND-KINGDOM-INTELLIGENCE-REPORT.md`). |
| `2026-12-21` | **CalradiaAI `v0.4.0.0` Major Release & Permanent Product Versioning Policy** on `develop/gemini-helium`: replaced the overflowing fixed-18px footer with a visually separated, expandable `Veri ve Gizlilik Bilgisi` disclosure card (top-aligned multiline `CanBreakWords` inside bounded scrollable panel + dynamic `TimelineContainer` height adjustment), separated `@SubtitleText` and `@PushToTalkHintText` onto dedicated non-colliding rows, synchronized product release version to **`v0.4.0.0`** across `ModIdentity`, `SubModule.xml`, `GameBridge`/`Web`/`WPF` `.csproj` metadata, `/api/health`, floating button tooltip, and `install-gamebridge.ps1`, and codified the permanent 4-part versioning policy (`Small: +0.0.0.1`, `Medium: +0.0.1.0`, `Major: +0.1.0.0`) (`327/327` offline tests, 0 Gemini quota) | Eliminates bottom-footer text overlap/clipping while keeping the full Turkish Gemini free-tier privacy notice accessible and readable at all UI scales, removes stale `v0.3.0.0` release identity from user-facing runtime UI, and enforces disciplined version bumps and PowerShell deployment instructions on every future release (`reports/PHASE-10-DISCLOSURE-FOOTER-AND-V040-RELEASE-REPORT.md`). |
| `2026-12-21` | **CalradiaAI `v0.5.0.0` Major Release — Party Progression, Prisoner Recruitment, Live Battle Intelligence, Dual-Model Latency Optimization & Advanced Turkish Speech Recovery** on `develop/gemini-helium`: introduced Contracts **V8** (`1 MiB`) and verified Bannerlord `v1.4.8.119303` read-only adapters (`PartyTroopUpgradeModel`, `PrisonerRecruitmentCalculationModel`, `Mission` + `DefaultBattleMissionAgentSpawnLogic` + `MapEvent.PlayerMapEvent`), deterministic Web intelligence services (`PartyUpgradeIntelligenceService`, `PrisonerRecruitmentIntelligenceService`, `BattleIntelligenceService`), overhauled Flash-Lite-first `AdvisorIntentClassifier` (fixing over-routing to Gemma), switched Gemma 4 26B default thinking to `MINIMAL` (escalating to `HIGH` strictly for active battle tactics, kingdom war decisions, siege feasibility, and screenshots) with stage latency telemetry, added Whisper `-ojf` confidence parsing + `PcmSpeechDetector` truncation/clipping/quiet diagnostics + `TurkishSpeechRecoveryService` (phonetic/semantic intent recovery, 3-axis confidence, bounded single second pass) + `POST /api/voice/confirm` & `/api/voice/reject` + native F10 `VoiceConfirmationBanner`, and synchronized all active release declarations to **`v0.5.0.0`** (`341/341` offline tests, 0 Gemini quota) | Gives the in-game advisor live, read-only visibility into ready troop upgrades, recruitable prisoners, and active friendly/enemy battlefield formations without mutating game state, cuts unnecessary Gemma latency and token burn, and stops misheard Turkish speech (`Legeda şeyhini salalım mı?` → `Lageta şehrine saldırmalı mıyım?`) from spending Gemini quota without user confirmation (`reports/PHASE-10-V050-PARTY-BATTLE-AND-SPEECH-INTELLIGENCE-REPORT.md`). |

### Permanent Product Versioning Policy (Effective from `v0.4.0.0`)

CalradiaAI uses a mandatory 4-component product release scheme (`v0.MAJOR.MEDIUM.SMALL`):

| Update Class | Pattern | Example | Qualifying Scope |
|---|---|---|---|
| **Small** | `+0.0.0.1` | `v0.4.0.0 → v0.4.0.1` | Minor layout fix, isolated bug fix, small UI polish, or minor reliability correction without new user-facing capability. |
| **Medium** | `+0.0.1.0` | `v0.4.0.0 → v0.4.1.0` | Meaningful new advisor capability, substantial UI feature, new supported query type, or significant gameplay integration improvement. |
| **Major** | `+0.1.0.0` | `v0.3.0.0 → v0.4.0.0` | Substantial product milestone, major architectural shift (e.g., dual-model routing, Contracts V7 kingdom intelligence, animated native UI redesign), or multiple significant capabilities delivered together. |

**Mandatory Release Checklist for Every Future Task:**
1. Classify the task scope as Small, Medium, or Major before release (do not leave the version unchanged merely because a task is labeled a follow-up; do not bump separately for each commit within a single release).
2. Synchronize all active product version declarations (`ModIdentity.cs`, `SubModule.xml`, `CalradiaAI.GameBridge.csproj`, `CalradiaAI.Web.csproj`, `CalradiaAI.csproj`, `install-gamebridge.ps1`, and version-sync tests) while preserving technical IDs and historical reports untouched.
3. State the release version explicitly in the final report and provide verified `## Installation & Deployment (PowerShell)` instructions with exact Release artifact paths and SHA-256 hashes.

---

## 11. Related Documentation, Source & Report Index

### Core Documents
- [`AGENTS.md`](AGENTS.md) — Project rules, privacy constraints, and build verification workflow
- [`README.md`](README.md) — Root project overview and quick start
- [`LICENSE`](LICENSE) — MIT License (original CalradiaAI source code)
- [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) — Full third-party software, model, dataset, and TaleWorlds MTLA inventory

### Subsystem READMEs
- [`CalradiaAI/README.md`](CalradiaAI/README.md) — WPF desktop assistant, local-only HTTP boundaries, and Phase 7 typed-question context integration
- [`CalradiaAI.Advisor/README.md`](CalradiaAI.Advisor/README.md) — Data-neutral advisor context DTOs, `AdvisorPromptBuilder`, truncation, and trust boundaries
- [`CalradiaAI.Contracts/README.md`](CalradiaAI.Contracts/README.md) — Contracts overview *(currently V1–V2; V3–V5 documented in reports below)*
- [`CalradiaAI.GameData/README.md`](CalradiaAI.GameData/README.md) — XML extraction, `TroopRepository`, and `UpgradeTreeService`
- [`CalradiaAI.Intelligence/README.md`](CalradiaAI.Intelligence/README.md) — Deterministic `PartyCompositionAnalyzer` API and metric semantics
- [`CalradiaAI.GameBridge/README.en.md`](CalradiaAI.GameBridge/README.en.md) *(current V5 English)* · [`CalradiaAI.GameBridge/README.md`](CalradiaAI.GameBridge/README.md) *(original Turkish baseline)*
- [`CalradiaAI.Web/README.en.md`](CalradiaAI.Web/README.en.md) *(current V5 + Phase 6–7 English)* · [`CalradiaAI.Web/README.md`](CalradiaAI.Web/README.md) *(original Turkish Web-1 baseline)*

### Implementation Reports (`reports/`)
- [`reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md`](reports/GAMEDATA-3-IMPLEMENTATION-REPORT.md) — `TroopRepository`, `UpgradeTreeService`, and `CalradiaAI.Intelligence`
- [`reports/CONTRACTS-2-WEB-3-IMPLEMENTATION-REPORT.md`](reports/CONTRACTS-2-WEB-3-IMPLEMENTATION-REPORT.md) — Schema V2 detailed regular roster contract & Web ingestion
- [`reports/GAMEBRIDGE-5-IMPLEMENTATION-REPORT.md`](reports/GAMEBRIDGE-5-IMPLEMENTATION-REPORT.md) — GameBridge V2 regular roster collector & IL count semantics
- [`reports/PRISONER-ROSTER-IMPLEMENTATION-REPORT.md`](reports/PRISONER-ROSTER-IMPLEMENTATION-REPORT.md) — Schema V3 separate prisoner roster across Contracts, Web, and GameBridge
- [`reports/WEB-4-ROSTER-VIEWER-IMPLEMENTATION-REPORT.md`](reports/WEB-4-ROSTER-VIEWER-IMPLEMENTATION-REPORT.md) — Interactive `Ordum` / `Yaralılar` / `Esirler` roster viewer & 4-viewport visual QA
- [`reports/RUNTIME-HERO-IDENTITY-IMPLEMENTATION-REPORT.md`](reports/RUNTIME-HERO-IDENTITY-IMPLEMENTATION-REPORT.md) — Schema V4 runtime Hero identity across Contracts, GameBridge, and Web
- [`reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md`](reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md) — Schema V5 runtime Hero culture, `Special` (`Özel`) role, and 221/221 test results
- [`reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md`](reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md) — Phase 6 live army analysis, shared `ITroopRepository`, `Analiz` tab, 231/231 test results, and 3-viewport Chromium QA
- [`reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md`](reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md) — Historical Phase 7 local Ollama advisor, speech/TTS/culture refinement, `251/251` tests, and live `qwen3.5:9b` A–F results
- [`reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md`](reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md) — Phase 7 Gemini Helium (`gemini-helium`) cutover, `IAdvisorProvider` boundary, F8 `ContextCheck` wiring, and offline verification report
- [`reports/OLLAMA-REMOVAL-AUDIT.md`](reports/OLLAMA-REMOVAL-AUDIT.md) — Exhaustive main-branch Ollama dependency audit, `CODEX_FIRST_TASK.md` / `settings.json.bak` cleanup, and classification report
- [`reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md`](reports/PHASE-8-NATIVE-INGAME-UI-REPORT.md) — Phase 8 native Bannerlord Gauntlet UI architecture investigation, Option A implementation, owner-reported live verification, and manual edge-case checklist
- [`reports/PHASE-10-NATIVE-VOICE-REPORT.md`](reports/PHASE-10-NATIVE-VOICE-REPORT.md) — Phase 10 promoted native in-game voice integration (`CalradiaAI.Speech`, companion voice API, `F8` push-to-talk, Whisper STT, Gemini Helium, Piper TTS)
- [`reports/PHASE-10-VOICE-ACTIVATION-AND-MOD-UX-REPORT.md`](reports/PHASE-10-VOICE-ACTIVATION-AND-MOD-UX-REPORT.md) — Phase 10 stabilization: Whisper root-cause fix (`Web\Models` trap), dual-context F8 PTT + upper-right microphone HUD, `v0.3.0.0` module identity & notification, optional MCMv5 Mod Options + native Gauntlet Settings fallback, and `272/272` offline verification
- [`reports/PHASE-10-VOICE-PIPELINE-AND-CONVERSATION-HISTORY-REPORT.md`](reports/PHASE-10-VOICE-PIPELINE-AND-CONVERSATION-HISTORY-REPORT.md) — Phase 10 voice pipeline forensic debugging (`CloseOverlay` cancellation & HUD premature hide fixes), correlated `InteractionId` stage logging, unified F10 voice+typed conversation history (`GET /api/advisor/history`), Piper-independent text delivery, and `278/278` offline verification
- [`reports/PHASE-10-TURKISH-SPEECH-AND-ENTITY-RESOLUTION-REPORT.md`](reports/PHASE-10-TURKISH-SPEECH-AND-ENTITY-RESOLUTION-REPORT.md) — Phase 10 follow-up: Bannerlord Turkish Whisper domain vocabulary, cached 5-stage multi-entity `TroopEntityResolver`, Contracts V6 live settlement/assault intelligence (`Poros`), interruptible F8/ESC Piper playback (`POST /api/voice/stop-playback` + `SpeechInterruptLayer`), F10 raw+resolved transparency, and `293/293` offline verification
- [`reports/PHASE-10-DUAL-MODEL-GEMMA-FLASH-LITE-INTEGRATION-REPORT.md`](reports/PHASE-10-DUAL-MODEL-GEMMA-FLASH-LITE-INTEGRATION-REPORT.md) — Phase 10 dual-model production integration: Gemma 4 26B A4B (`gemma-4-26b-a4b-it`) + Gemini 3.5 Flash-Lite (`gemini-3.5-flash-lite`), zero-LLM `AdvisorIntentClassifier`, TPM/RPM headroom tracker, strictly bounded single capacity fallback, dormant legacy Helium isolation, `Danışman Modu` settings, F10 model badges, and `304/304` offline verification
- [`reports/PHASE-10-UNICODE-F10-UX-AND-CONTEXT-EFFICIENCY-REPORT.md`](reports/PHASE-10-UNICODE-F10-UX-AND-CONTEXT-EFFICIENCY-REPORT.md) — Phase 10 UX follow-up: 14-stage Turkish Unicode integrity audit & bounded `?`/`U+FFFD` recovery, redesigned native Bannerlord F10 chat-bubble UI & `ChatScrollCoordinator`, intent-aware context minimization & component-size diagnostics, Gemma 503 log forensics, and `311/311` offline verification
- [`reports/PHASE-10-POPUP-ADVISOR-AND-KINGDOM-INTELLIGENCE-REPORT.md`](reports/PHASE-10-POPUP-ADVISOR-AND-KINGDOM-INTELLIGENCE-REPORT.md) — Phase 10 UX evolution: compact upper-right floating campaign button, smooth 220 ms right-side animated Gauntlet drawer, `CoverChildren` bubble height fix, deterministic `InputPriorityResolver` (`ESC`/`F8`/`F10`), Contracts V7 live kingdom telemetry & `KingdomWarDecision` Gemma routing, and `325/325` offline verification
- [`reports/PHASE-10-DISCLOSURE-FOOTER-AND-V040-RELEASE-REPORT.md`](reports/PHASE-10-DISCLOSURE-FOOTER-AND-V040-RELEASE-REPORT.md) — **CalradiaAI `v0.4.0.0` release**: expandable `Veri ve Gizlilik Bilgisi` disclosure footer fix, permanent 4-part product versioning policy, synchronized `0.4.0.0` release identity, `327/327` offline verification, and verified PowerShell deployment script
- [`reports/PHASE-10-V050-PARTY-BATTLE-AND-SPEECH-INTELLIGENCE-REPORT.md`](reports/PHASE-10-V050-PARTY-BATTLE-AND-SPEECH-INTELLIGENCE-REPORT.md) — **CalradiaAI `v0.5.0.0` major release**: Contracts V8 live party upgrade, prisoner recruitment, and active battle telemetry; deterministic Web intelligence services; overhauled Flash-Lite-first intent routing; Gemma 4 26B `MINIMAL` default thinking latency optimization; Whisper `-ojf` confidence parsing, Turkish phonetic/semantic speech recovery, and F10 confirmation UI (`341/341` offline verification, 0 Gemini quota)

### Living Document Maintenance Rules
1. Update the top metadata table (`Last Updated`, `main @ <hash>`, `Current Active Phase`, `Next Planned Phase`) after every completed milestone or verification pass.
2. Never promote an item from `[~]` or `[ ]` to `[x]` until its defined exit/verification criteria (not merely source implementation) are satisfied and referenced.
3. Never delete completed historical milestones; append new decisions to Section 10 whenever scope or architecture evolves.
