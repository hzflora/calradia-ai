using System.IO;
using System.Text.Json;

namespace CalradiaAI.Services;

public sealed class LocalSettings
{
    public string GeminiModel { get; set; } = GeminiHeliumAdvisor.DefaultModelId;
    public string GeminiThinkingLevel { get; set; } = GeminiHeliumAdvisor.DefaultThinkingLevel;
    public int GeminiTimeoutSeconds { get; set; } = GeminiHeliumAdvisor.DefaultTimeoutSeconds;
    public int GeminiMaxOutputTokens { get; set; } = GeminiHeliumAdvisor.DefaultMaxOutputTokens;
    public string WhisperExe { get; set; } = "tools/whisper/whisper-cli.exe";
    public string WhisperModel { get; set; } = "models/ggml-small.bin";
    public string WhisperLanguage { get; set; } = "tr";
    public int WhisperThreads { get; set; } = 6;
    public bool WhisperUseGpu { get; set; } = false;
    public int WhisperBeamSize { get; set; } = 5;
    public int WhisperBestOf { get; set; } = 5;
    public double WhisperNoSpeechThreshold { get; set; } = 0.60;
    public string WhisperPrompt { get; set; } = "";
    public bool WhisperCarryInitialPrompt { get; set; } = false;
    public bool WhisperEnableVad { get; set; } = false;
    public string WhisperVadModel { get; set; } = "";
    public double WhisperVadThreshold { get; set; } = 0.50;
    public int WhisperVadMinSpeechMs { get; set; } = 250;
    public int WhisperVadMinSilenceMs { get; set; } = 100;
    public int WhisperVadSpeechPadMs { get; set; } = 30;
    public bool ReviewTranscriptionBeforeSend { get; set; } = false;
    public string PiperExe { get; set; } = "tools/piper/piper.exe";
    public string PiperVoice { get; set; } = "models/tr_TR-dfki-medium.onnx";
    public int MicDeviceNumber { get; set; } = 0;
    public int MaxSpeechSeconds { get; set; } = 30;

    public static LocalSettings Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "settings.json");
        if (!File.Exists(path)) return new LocalSettings();
        return JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(path))
            ?? throw new InvalidDataException("settings.json okunamadı");
    }

    public static string FullPath(string path) => Path.IsPathRooted(path)
        ? path : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
}
