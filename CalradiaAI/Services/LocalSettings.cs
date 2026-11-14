using System.IO;
using System.Text.Json;

namespace CalradiaAI.Services;

public sealed class LocalSettings
{
    public string OllamaUrl { get; set; } = "http://127.0.0.1:11434";
    public string OllamaModel { get; set; } = "qwen3.5:9b";
    public string WhisperExe { get; set; } = "tools/whisper/whisper-cli.exe";
    public string WhisperModel { get; set; } = "models/ggml-small.bin";
    public string PiperExe { get; set; } = "tools/piper/piper.exe";
    public string PiperVoice { get; set; } = "models/tr_TR-dfki-medium.onnx";
    public int MicDeviceNumber { get; set; } = 0;
    public int MaxSpeechSeconds { get; set; } = 30;
    public string OllamaKeepAlive { get; set; } = "0";
    public int OllamaTimeoutSeconds { get; set; } = 90;
    public int OllamaMaxOutputTokens { get; set; } = 220;
    public double OllamaTemperature { get; set; } = 0.3;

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
