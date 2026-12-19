# CalradiaAI — WPF Desktop Assistant (Technical Reference)

Windows 11 `.NET 8` (`net8.0-windows`) WPF desktop assistant for Mount & Blade II: Bannerlord combining typed Q&A, global `F8` push-to-talk (`whisper.cpp 1.9.2`), optional validated foreground screenshot capture, optional local Turkish TTS (`Piper` with Markdown cleanup), local Ollama inference (`qwen3.5:9b`), and **Phase 7 typed-question campaign context integration**.

## Local-Only HTTP Boundaries

`CalradiaAI` permits exactly **two** fixed loopback destinations, both with `UseProxy = false` and `AllowAutoRedirect = false`:

1. **Local Ollama (`OllamaAdvisor`):** `http://127.0.0.1:11434` (`/api/tags`, `/api/chat`, `qwen3.5:9b`, `think: false`, `stream: false`, default `num_predict = 320`, `done_reason == "length"` truncation detection, configurable `keep_alive`, `temperature`, timeout, and cancellation). Non-loopback `OllamaUrl` values are rejected.
2. **Local Web Context API (`AdvisorContextClient`):** `http://127.0.0.1:5187/api/advisor/context` (`POST`, 2.5 s bounded timeout, non-configurable fixed loopback URI).

## Speech Recognition (`whisper.cpp`), Microphone & Benchmark Workflow

- **Verified Capture Device:** `MicDeviceNumber = 0` (`Mikrofon (ATK N9 PRO dongle)` on the reference Windows 11 test machine; preserved as default and never silently switched). `MicrophoneCatalog` enumerates WinMM capture devices compatibly with NAudio 2.2.1 and displays the selected device in the WPF status panel.
- **Audio Capture Format & Diagnostics:** 16 kHz, mono, 16-bit PCM (`BufferMilliseconds = 50`). `PcmSpeechDetector` reports duration, sample count, RMS (dBFS), peak %, clipping count/%, silence flag, device index/name, and STT elapsed time without persisting raw microphone recordings or private transcripts in logs.
- **CPU/GPU Execution Policy:** CPU-only mode (`-ng`, `WhisperUseGpu = false`, 6 threads) is the safe default. The installed `tools/whisper/` distribution contains CPU GGML DLLs (`ggml-cpu-*.dll`) and no CUDA/Vulkan DLLs; GPU inference is never enabled by default to avoid destabilizing Bannerlord + Ollama coexistence.
- **Models (Pinned Integrity Verification):**
  - **Baseline:** `models/ggml-small.bin` (`487,601,967` bytes, SHA256 `1BE3A9B2063867B937E64E2EC7483364A79917E157FA98C5D94B5C1FFFEA987B`).
  - **Candidate (opt-in download):** `models/ggml-large-v3-turbo-q5_0.bin` (`574,041,195` bytes, SHA256 `394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2`), pinned to `https://huggingface.co/ggerganov/whisper.cpp/resolve/0b364b566045a405be7225ee1e415a073e04da77/ggml-large-v3-turbo-q5_0.bin`.
- **Configurable Whisper Options (`LocalSettings` / `settings.example.json`):** `WhisperLanguage` (`"tr"`), `WhisperThreads` (`6`), `WhisperUseGpu` (`false`), `WhisperBeamSize` (`5`), `WhisperBestOf` (`5`), `WhisperNoSpeechThreshold` (`0.60`), `WhisperPrompt` (`""` default; bounded up to 400 chars), `WhisperCarryInitialPrompt` (`false`), optional VAD (`WhisperEnableVad = false`, `WhisperVadModel`, `WhisperVadThreshold = 0.50`, `WhisperVadMinSpeechMs = 250`, `WhisperVadMinSilenceMs = 100`, `WhisperVadSpeechPadMs = 30` — falls back cleanly to non-VAD if the VAD model file is missing).
- **Optional F8 Transcription Review (`ReviewTranscriptionBeforeSend` / `Göndermeden önce F8 metnini incele`):** Disabled by default (direct-send preserved). When enabled, F8 displays the Whisper transcript in an editable Turkish review panel before dispatching to Ollama, and **strictly preserves `useCampaignContext: false`** (Phase 7 voice boundary; voice-context integration remains Phase 9).
- **Explicit Local Sample Export:** Checking `Sonraki F8 kaydını test için kaydet` copies the next single F8 WAV to `%LOCALAPPDATA%\CalradiaAI\SpeechSamples\f8_sample_<timestamp>.wav` and automatically unchecks itself afterward so private audio is never silently accumulated.

### Downloading Candidate Model & Running Offline Speech Benchmark

```powershell
# 1. Optional: download & verify pinned ggml-large-v3-turbo-q5_0.bin (SHA256 checked atomically)
Set-Location .\CalradiaAI
.\download-models.ps1 -IncludeLargeV3Turbo

# 2. Run local offline comparison against an existing WAV (never modifies original WAV)
.\benchmark-speech.ps1 `
    -WavPath "$env:LOCALAPPDATA\CalradiaAI\SpeechSamples\f8_sample_example.wav" `
    -Reference "Vlandiya Öncüsü hangi birliklere yükseltilebilir?"
```

## Piper TTS Markdown Cleanup (`SpeechTextFormatter`)

Raw Markdown answers remain untouched in `LastAnswer.Text`. Before calling `piper.exe`, `SpeechTextFormatter.FormatForSpeech` deterministically strips bold/italic markers (`**Vlandiya**` → `Vlandiya`), headings, list markers, Markdown links/images, inline/fenced code markers (preserving snake_case identifiers like `mountain_bandits_raider`), horizontal rules, and table pipes while preserving Turkish letters and natural sentence pauses. Empty formatted results are never sent to Piper.

## Phase 7 Typed-Question Context Flow

- **Checkbox:** `Canlı kampanya bağlamını kullan` (`ContextCheck`, enabled by default).
- **Pipeline (Typed Questions Only):**
  `QuestionInput` → `AdvisorContextClient` (`POST 127.0.0.1:5187/api/advisor/context`) → `AdvisorContextEnvelope` → `AdvisorPromptBuilder` (`CalradiaAI.Advisor`) → `OllamaAdvisor` → `http://127.0.0.1:11434/api/chat`.
- **Voice Boundary:** Global `F8` push-to-talk (both direct-send and reviewed-send) always passes `useCampaignContext: false` until Phase 9.

## Building & Testing

```powershell
dotnet restore .\CalradiaAI\CalradiaAI.csproj
dotnet build .\CalradiaAI\CalradiaAI.csproj -c Release --no-restore
dotnet restore .\CalradiaAI.Tests\CalradiaAI.Tests.csproj
dotnet build .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -c Release --no-restore

# Run offline automated tests (11 tests — no Ollama/Whisper/Piper required)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll

# Optional: run Phase 7 live local Ollama scenarios A-F (requires running Ollama qwen3.5:9b + CalradiaAI.Web)
dotnet .\CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll --advisor-local
```
