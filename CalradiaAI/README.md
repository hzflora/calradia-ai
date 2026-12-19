# CalradiaAI — WPF Desktop Assistant (Technical Reference)

Windows 11 `.NET 8` (`net8.0-windows`) WPF desktop assistant for Mount & Blade II: Bannerlord combining typed Q&A, global `F8` push-to-talk (`whisper.cpp 1.9.2`), optional validated foreground screenshot capture, optional local Turkish TTS (`Piper` with Markdown cleanup), **Google Gemini Helium (`gemini-helium`)** via `IAdvisorProvider`, and live campaign context integration for both typed and `F8` voice questions.

> **Architecture Decision:** Google Gemini Helium (`gemini-helium`) is the active advisor provider for the academic presentation via `IAdvisorProvider`. Local Ollama development and training are deferred (not permanently abandoned) and can be reintroduced later behind `IAdvisorProvider`; the active runtime has zero Ollama dependency and never silently falls back to Ollama.

## Network & Security Boundaries

`CalradiaAI` permits exactly **two** fixed HTTP destinations, both with `AllowAutoRedirect = false`:

1. **Google Gemini Developer API (`GeminiHeliumAdvisor : IAdvisorProvider`):**
   - **Endpoint:** `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` (default model: `gemini-helium`, fixed host `generativelanguage.googleapis.com`).
   - **Authentication:** `x-goog-api-key` HTTP header read exclusively from the `GEMINI_API_KEY` process environment variable (never placed in URL query strings, `settings.json`, `settings.example.json`, logs, exceptions, or Git).
   - **Quota & Reliability Safeguards:** Zero remote API calls during startup/dependency checks, zero automatic retries, configurable timeout (default `120 s`), user cancellation (`CancellationToken`), `thinkingConfig.thinkingLevel = "LOW"`, `maxOutputTokens = 2048`, internal thought-part (`"thought": true`) filtering, and `finishReason == "MAX_TOKENS"` truncation warnings.
2. **Local Web Context API (`AdvisorContextClient`):** `POST http://127.0.0.1:5187/api/advisor/context` (`UseProxy = false`, `AllowAutoRedirect = false`, `2.5 s` bounded timeout).

All microphone WAV capture, Whisper STT, Piper TTS, Bannerlord GameBridge telemetry, static GameData, deterministic Intelligence, and the Web Dashboard (`127.0.0.1:5187`) remain **100% local**.

## Windows `GEMINI_API_KEY` Setup

Store your Google AI Studio API key exclusively in a Windows user environment variable (never commit it or place it in `settings.json`):

```powershell
# Set user-level environment variable (run once in PowerShell)
[Environment]::SetEnvironmentVariable("GEMINI_API_KEY", "<YOUR_GEMINI_API_KEY>", "User")
```

After setting `GEMINI_API_KEY`, **close and reopen your terminal / Visual Studio / CalradiaAI process** so the new process inherits the variable. Verify visibility without printing the secret:

```powershell
[bool]$env:GEMINI_API_KEY
```

If `GEMINI_API_KEY` is missing, CalradiaAI still launches cleanly and shows a Turkish setup warning without sending any network request.

## Gemini Configuration (`LocalSettings` / `settings.example.json`)

Copy `CalradiaAI/settings.example.json` to `CalradiaAI/settings.json` (gitignored) if you want custom overrides. Legacy local `settings.json` files containing old `Ollama*` keys continue to load cleanly and inherit the Gemini defaults automatically.

| Setting | Default | Notes |
|---|---|---|
| `GeminiModel` | `"gemini-helium"` | Validated model ID (`[A-Za-z0-9._-]`) |
| `GeminiThinkingLevel` | `"LOW"` | Allowed documented values: `MINIMAL`, `LOW`, `MEDIUM`, `HIGH`, `XHIGH` (`thinkingBudget` is never sent) |
| `GeminiTimeoutSeconds` | `120` | Clamped `1..600` seconds |
| `GeminiMaxOutputTokens` | `2048` | Clamped `16..65536` tokens |

> **Free-Tier Quota Note:** External Google AI Studio accounts have account-specific rate and daily limits (for example, the presentation account currently observes 5 RPM / 250K TPM / 20 RPD; these are external account limits, not guaranteed API constants). Because startup never sends a GenerateContent request and retries are disabled, only explicit user questions consume quota.

## Free-Tier Privacy & Data-Use Disclosure

When using the free Google Gemini API tier:

- Your question text is sent directly to Google's Gemini API (`generativelanguage.googleapis.com`).
- When `Canlı kampanya bağlamını kullan` is enabled, the bounded campaign/army context envelope is also sent.
- When `Ekran görüntüsünü soruya ekle` is explicitly enabled, the captured Bannerlord JPEG frame is sent as `inlineData` (`image/jpeg`).
- On the free tier, prompts and responses may be used by Google to improve its products and may be reviewed by humans. **Do not send sensitive or confidential information.**

## Starting Web Dashboard & WPF Assistant

```powershell
# Terminal 1 (from repository root): start local loopback Web Dashboard & context API
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj

# Terminal 2 (from repository root, after setting GEMINI_API_KEY): start WPF desktop assistant
Set-Location .\CalradiaAI
.\build-and-run.ps1
```

## Live Campaign Context Flow (Typed & F8 Voice)

- **Checkbox:** `Canlı kampanya bağlamını kullan` (`ContextCheck`, enabled by default).
- **Unified Pipeline (Typed & F8 Voice):**
  `Typed Question or F8 Whisper Transcript` → (when `ContextCheck` is enabled) `AdvisorContextClient` (`POST 127.0.0.1:5187/api/advisor/context`) → `AdvisorContextEnvelope` → `AdvisorPromptBuilder` (`CalradiaAI.Advisor`) → `IAdvisorProvider` (`GeminiHeliumAdvisor`) → `POST https://generativelanguage.googleapis.com/v1beta/models/gemini-helium:generateContent`.
- **F8 Review Preservation:** When `Göndermeden önce F8 metnini incele` is enabled, the `ContextCheck` state captured at recording start is preserved through transcript editing and confirmation (and displayed in the review panel header).
- **Graceful Fallback:** If `CalradiaAI.Web` is stopped or unreachable, WPF falls back cleanly to generic Gemini advice and displays a Turkish warning in `ContextStatus` without leaking stale campaign facts.

## Speech Recognition (`whisper.cpp`), Microphone & Benchmark Workflow

- **Verified Capture Device:** `MicDeviceNumber = 0` (`Mikrofon (ATK N9 PRO dongle)` on the reference Windows 11 machine; preserved as default and never silently switched).
- **Audio Diagnostics:** 16 kHz, mono, 16-bit PCM (`PcmSpeechDetector` reports duration, sample count, RMS dBFS, peak %, clipping %, silence flag, device info, and STT elapsed time without logging raw audio or transcripts).
- **CPU-Only Whisper Default:** `-ng`, `WhisperUseGpu = false`, 6 threads, `-l tr` (`tools/whisper/` ships CPU GGML DLLs).
- **Models (Pinned Integrity Verification):**
  - Baseline: `models/ggml-small.bin` (`487,601,967` B, SHA256 `1BE3A9B2063867B937E64E2EC7483364A79917E157FA98C5D94B5C1FFFEA987B`).
  - Opt-in Candidate: `models/ggml-large-v3-turbo-q5_0.bin` (`574,041,195` B, SHA256 `394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2`) via `.\download-models.ps1 -IncludeLargeV3Turbo`.
- **Explicit Local Sample Export:** Checking `Sonraki F8 kaydını test için kaydet` copies the next single F8 WAV to `%LOCALAPPDATA%\CalradiaAI\SpeechSamples\` and auto-unchecks afterward.

## Piper TTS Markdown Cleanup (`SpeechTextFormatter`)

Raw Markdown answers remain untouched in `LastAnswer.Text`. Before calling `piper.exe`, `SpeechTextFormatter.FormatForSpeech` deterministically strips bold/italic markers, headings, lists, links, images, inline/fenced code markers (preserving `snake_case` IDs), horizontal rules, and table pipes while preserving Turkish punctuation. Empty formatted text skips Piper safely.

## Troubleshooting Common Gemini Errors

| Symptom / HTTP Status | Meaning & Action |
|---|---|
| Missing `GEMINI_API_KEY` | Set the Windows user environment variable `GEMINI_API_KEY` and restart the terminal/app. |
| `HTTP 400` | Invalid request payload or unsupported setting; verify `GeminiModel` and `GeminiThinkingLevel`. |
| `HTTP 401` | Invalid or unauthorized API key; verify `GEMINI_API_KEY` in Google AI Studio. |
| `HTTP 403` | Key lacks permission or model access is restricted for your project/region. |
| `HTTP 404` | Configured `GeminiModel` not found; verify `gemini-helium` in `settings.json`. |
| `HTTP 429` | Rate limit or daily free-tier quota exhausted; inspect **Google AI Studio → Rate Limits / Usage**. |
| `HTTP 5xx` | Temporary Google service error; wait briefly and retry manually. |
| Timeout (`120 s` default) | Increase `GeminiTimeoutSeconds` in local `settings.json` or check internet connectivity. |

## Building & Testing

```powershell
dotnet restore .\CalradiaAI.Tests\CalradiaAI.Tests.csproj
dotnet build .\CalradiaAI\CalradiaAI.csproj -c Release --no-restore
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore

# Run all 12 offline automated tests (ZERO Gemini API quota consumed; no Whisper/Piper required)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll

# Optional explicit live Gemini smoke test (WARNING: requires GEMINI_API_KEY and consumes 1 API request)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll --gemini-live
```
