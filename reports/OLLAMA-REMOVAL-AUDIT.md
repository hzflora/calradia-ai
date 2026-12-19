# CalradiaAI — Main Branch Ollama Removal Audit Report

**Audit Date:** `2026-12-19`  
**Audited Baseline:** `main` @ `2929eb9478a7358b2fa6c1c0f40a792442d087d3` (common pre-Gemini ancestor `4c5d202d5b6252a3b7f030ce426b3eb1974952fb` preserved on `origin/ollama-pre-gemini`)  
**Working Branch:** `feature/phase-8-native-ingame-ui`  
**Scope:** Entire tracked repository (`.cs`, `.csproj`, `.xaml`, `.ps1`, `.json`, `.html`, `.md`, and `reports/`). Local Windows Ollama installation and user-ignored `CalradiaAI/settings.json` were **not** modified or uninstalled.

---

## 1. Executive Audit Verdict

- **Active Ollama Runtime Code:** **None (0 matches).** `OllamaAdvisor.cs`, `test-ollama.ps1`, `/api/tags`, `/api/chat`, `127.0.0.1:11434`, `--advisor-local`, and all `Ollama*` settings properties are completely absent from active runtime code.
- **Active Build / Package Dependencies:** **None (0 matches).** No `.csproj`, `.props`, `.targets`, or NuGet `PackageReference` introduces any Ollama package, process launch, or service registration.
- **Active Advisor Provider:** Exclusively **Google Gemini Helium (`gemini-helium`)** via `IAdvisorProvider` (`GeminiHeliumAdvisor`) with zero silent fallback to Ollama.
- **Stale Current-Facing Documentation Cleaned:** Updated `docs/index.html`, `THIRD_PARTY_NOTICES.md`, `README.md` (licensing bullet), `ROADMAP.md` (remaining future-phase/subsystem lines), `CalradiaAI.Web/README.en.md`, and `CalradiaAI.Web/Services/AdvisorContextService.cs`.
- **Obsolete Onboarding Prompt Removed:** Verified via repository-wide `git grep` that no active workflow, script, CI configuration, or agent instruction depended on `CODEX_FIRST_TASK.md` (only 2 historical mentions in `ROADMAP.md`), removed `CODEX_FIRST_TASK.md`, and updated `ROADMAP.md` to preserve the historical milestone without broken file links. `AGENTS.md` and `ROADMAP.md` remain the authoritative project guidance.
- **Archived Tracked Backup Removed:** Removed tracked `CalradiaAI/settings.json.bak` (pre-Gemini Ollama settings backup, zero secrets) because commit `4c5d202d5b6252a3b7f030ce426b3eb1974952fb` is permanently preserved on `origin/ollama-pre-gemini`. The user's gitignored local `CalradiaAI/settings.json` was left untouched on disk.

---

## 2. Classification of Every Remaining Reference After Cleanup

Full repository search pattern:
`ollama|127\.0\.0\.1:11434|/api/tags|/api/chat|qwen3\.5:9b|--advisor-local|test-ollama\.ps1`

### Category 1 — Active Runtime Code
- **0 matches.** Verified across `CalradiaAI/`, `CalradiaAI.Advisor/`, `CalradiaAI.Contracts/`, `CalradiaAI.GameBridge/`, `CalradiaAI.GameData/`, `CalradiaAI.Intelligence/`, and `CalradiaAI.Web/`.

### Category 2 — Active Build / Package Dependencies
- **0 matches.** Verified across all `.csproj` files and PowerShell scripts.

### Category 3 — Compatibility Tests & Intentional Provider Boundary (Kept)

| File | Lines | Match Summary | Rationale for Keeping |
|---|---:|---|---|
| [`CalradiaAI.Tests/Program.cs`](../CalradiaAI.Tests/Program.cs) | 137–165 | Asserts `LocalSettings` has zero `Ollama*` properties and verifies legacy `settings.json` with old `Ollama*` fields deserializes cleanly into Gemini defaults | Prevents silent regressions and protects users whose gitignored local `settings.json` still contains pre-cutover keys |
| [`CalradiaAI.Advisor/Providers/IAdvisorProvider.cs`](../CalradiaAI.Advisor/Providers/IAdvisorProvider.cs) | 8 | XML doc noting a future local Ollama provider can be reintroduced behind `IAdvisorProvider` | Documents the intentional architectural boundary without any runtime dependency |

### Category 4 — Current-Facing Documentation & Comments (Cleaned in This Audit)

| File | Previous Issue | Action Taken |
|---|---|---|
| [`docs/index.html`](../docs/index.html) | 11 stale entries claiming `%100 Yerel`, `Sıfır API Ücreti`, `Ollama`, `qwen3.5:9b`, `127.0.0.1:11434/api/chat` powered the live app | Updated all hero, showcase, feature, architecture, technology, roadmap, and doc-link sections to accurately reflect **Google Gemini Helium (`gemini-helium`)** via `IAdvisorProvider`, local telemetry/voice, and free-tier disclosure |
| `CODEX_FIRST_TASK.md` *(Removed)* | Obsolete initial Phase 1 onboarding prompt mandating Ollama-only `127.0.0.1:11434`, `qwen3.5:9b`, `test-ollama.ps1`, and prohibiting TaleWorlds API code | Verified zero active workflow/script/CI dependencies; **deleted** without replacement (`AGENTS.md` and `ROADMAP.md` remain authoritative; historical milestone preserved in `ROADMAP.md` without broken links) |
| [`THIRD_PARTY_NOTICES.md`](../THIRD_PARTY_NOTICES.md) | Listed `Ollama` and `Qwen3.5-9B` as active `CalradiaAI` dependencies and omitted Google Gemini Developer API | Added **Google Gemini Developer API (`gemini-helium`)** as active external API service; marked `Ollama` and `Qwen3.5-9B` rows and Section 4.D explicitly as **Historical / Deferred (`ollama-pre-gemini`, not active on `main`)** |
| [`README.md`](../README.md) | License bullet still listed `Qwen3.5-9B` and `Ollama` among active runtime tools | Updated license bullet to list **Google Gemini Developer API (`gemini-helium`)** and clearly mark `Ollama`/`Qwen3.5-9B` as historical/deferred (`ollama-pre-gemini`) |
| [`ROADMAP.md`](../ROADMAP.md) | Remaining stale lines in Screenshot Capture, Web Backend, Intelligence Engine, Phases 9/11/12, and Definition of Complete still referenced `OllamaAdvisor`, `/api/chat`, and `127.0.0.1:11434` | Updated all current/future sections to `IAdvisorProvider` / `GeminiHeliumAdvisor` while preserving historical Phase 0–1 entries and Decision Log records verbatim |
| [`CalradiaAI.Web/README.en.md`](../CalradiaAI.Web/README.en.md) & [`AdvisorContextService.cs`](../CalradiaAI.Web/Services/AdvisorContextService.cs) | Described `/api/advisor/context` as `"never calls Ollama"` | Updated to provider-neutral `"never calls any external or local LLM provider directly"` |

### Category 5 — Historical Documentation, Governance & Implementation Reports (Kept)

| File | Classification | Rationale |
|---|---|---|
| [`AGENTS.md`](../AGENTS.md) | Active governance rule | Explicitly states Gemini Helium is active and local Ollama is deferred with zero silent fallback |
| [`CalradiaAI/README.md`](../CalradiaAI/README.md) | Active architecture note | Explicitly states Ollama is deferred and legacy `Ollama*` keys in ignored local `settings.json` are safely ignored |
| [`README.md`](../README.md) | Active architecture note + historical link | Explains Gemini Helium cutover, deferred Ollama status, and links to historical Phase 7 Ollama report |
| [`ROADMAP.md`](../ROADMAP.md) | Historical Phases 0–1 & Decision Log (`2026-11-14`..`2026-12-19`) | Preserves truthful Git history of earlier milestones and architectural decisions |
| [`CalradiaAI.Intelligence/README.md`](../CalradiaAI.Intelligence/README.md) | Dependency exclusion list | States `CalradiaAI.Intelligence` has zero references to LLM/UI layers |
| [`CalradiaAI.Web/README.md`](../CalradiaAI.Web/README.md) | Historical Web-1 Turkish baseline doc | Preserved as original milestone documentation |
| `reports/*.md` (7 reports) | Historical milestone records | Preserves factual record of prior V1–V5, Phase 6, Phase 7 Ollama, and Phase 7 Gemini Helium milestones |

### Category 6 — Archived Configuration / Backup Material (Decision & Action)

- **File:** `CalradiaAI/settings.json.bak` (originally committed in `4c5d202d5b6252a3b7f030ce426b3eb1974952fb`).
- **Content Audit:** Contained only old Ollama (`OllamaUrl`, `OllamaModel`, `OllamaKeepAlive`, `OllamaTimeoutSeconds`, `OllamaMaxOutputTokens`, `OllamaTemperature`) and local Whisper/Piper/Mic defaults. **Zero API keys or secrets.**
- **Decision:** **Removed from the active branch** because the complete pre-Gemini baseline (including `settings.json.bak`) is permanently preserved on `origin/ollama-pre-gemini` (`4c5d202d5b6252a3b7f030ce426b3eb1974952fb`). The user's gitignored local `CalradiaAI/settings.json` remains untouched on disk.

---

## 3. Final Dependency & Security Assessment

- **Zero active Ollama code, HTTP endpoints, settings, scripts, or package references remain.**
- **Zero silent fallback to Ollama exists anywhere in the codebase.**
- **Zero secrets or API keys exist in tracked files.**
- **`origin/ollama-pre-gemini` (`4c5d202d5b6252a3b7f030ce426b3eb1974952fb`) remains completely untouched.**
