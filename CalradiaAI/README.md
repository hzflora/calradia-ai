# CalradiaAI — WPF Desktop Assistant (Technical Reference)

Windows 11 `.NET 8` (`net8.0-windows`) WPF desktop assistant for Mount & Blade II: Bannerlord combining typed Q&A, global `F8` push-to-talk (`whisper.cpp`), optional validated foreground screenshot capture, optional local Turkish TTS (`Piper`), local Ollama inference (`qwen3.5:9b`), and **Phase 7 typed-question campaign context integration**.

## Local-Only HTTP Boundaries

`CalradiaAI` permits exactly **two** fixed loopback destinations, both with `UseProxy = false` and `AllowAutoRedirect = false`:

1. **Local Ollama (`OllamaAdvisor`):** `http://127.0.0.1:11434` (`/api/tags`, `/api/chat`, `qwen3.5:9b`, `think: false`, `stream: false`, configurable `keep_alive`, `temperature`, `num_predict`, timeout, and cancellation). Non-loopback `OllamaUrl` values are rejected.
2. **Local Web Context API (`AdvisorContextClient`):** `http://127.0.0.1:5187/api/advisor/context` (`POST`, 2.5 s bounded timeout, non-configurable fixed loopback URI).

## Phase 7 Typed-Question Context Flow

- **Checkbox:** `Canlı kampanya bağlamını kullan` (`ContextCheck`, enabled by default).
- **Status Indicator:** `ContextStatus` displays honest Turkish state (`Live` green ONLY for live fresh campaign data; `Warning` amber for stale, partial, demo, missing GameData, or unreachable Web fallback; `Neutral` for disabled or no-campaign static GameData mode).
- **Pipeline (Typed Questions Only):**
  `QuestionInput` → `AdvisorContextClient` (`POST 127.0.0.1:5187/api/advisor/context`) → `AdvisorContextEnvelope` → `AdvisorPromptBuilder` (`CalradiaAI.Advisor`) → `OllamaAdvisor` → `http://127.0.0.1:11434/api/chat`.
- **Graceful Fallback:** If `CalradiaAI.Web` is offline, times out, returns an error, or emits invalid JSON, `AdvisorContextClient` returns `WebUnreachable = true` without crashing; `OllamaAdvisor` falls back to its generic Turkish prompt and never reuses stale prior campaign context.
- **Session & History Isolation:** `OllamaAdvisor` keeps a rolling 4-turn history within the same campaign session partition key (`campaign:<source>:<sessionId>`). Switching to a different campaign session, losing active campaign state, disabling context, or falling back to generic mode automatically clears previous history to prevent cross-campaign factual leakage.
- **Phase 7 Voice Boundary:** The global `F8` voice pipeline (`F8 → NAudio → Whisper → OllamaAdvisor → optional Piper`) intentionally passes `useCampaignContext: false` in Phase 7 and remains unchanged until Phase 9.

## Building & Testing

```powershell
# Build WPF app and offline tests in Release
dotnet restore .\CalradiaAI\CalradiaAI.csproj
dotnet build .\CalradiaAI\CalradiaAI.csproj -c Release --no-restore
dotnet restore .\CalradiaAI.Tests\CalradiaAI.Tests.csproj
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore

# Run offline automated tests (7 tests — no Ollama/Whisper/Piper required)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll

# Optional: run Phase 7 live local Ollama scenarios A-F (requires running Ollama qwen3.5:9b + CalradiaAI.Web)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll --advisor-local
```
