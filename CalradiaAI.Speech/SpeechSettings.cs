using System.IO;
using System.Text.Json;

namespace CalradiaAI.Speech;

/// <summary>
/// Non-secret local speech pipeline settings shared by both the WPF fallback application
/// and the local companion backend (CalradiaAI.Web). Preserves the user's configured
/// microphone index, Whisper model/CLI flags, and local Piper Turkish voice without
/// ever storing API keys or modifying settings.json.
/// </summary>
public sealed class SpeechSettings
{
    public string BaseDirectory { get; set; } = AppContext.BaseDirectory;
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
    public string PiperExe { get; set; } = "tools/piper/piper.exe";
    public string PiperVoice { get; set; } = "models/tr_TR-dfki-medium.onnx";
    public int MicDeviceNumber { get; set; } = 0;
    public int MaxSpeechSeconds { get; set; } = 30;

    public string ResolvePath(string path) => ResolvePath(path, BaseDirectory);

    public static string ResolvePath(string path, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        if (Path.IsPathRooted(path))
        {
            return path;
        }

        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return Path.GetFullPath(Path.Combine(root, path));
    }
}

/// <summary>
/// Locates the local CalradiaAI speech tools/models directory and reads the user's
/// local settings.json read-only when running from CalradiaAI.Web so the companion
/// automatically honors the user's existing microphone index, Whisper model, and Piper voice.
/// </summary>
public static class SpeechAssetLocator
{
    public static SpeechSettings LoadForCompanion(string? contentRoot = null)
    {
        var speechRoot = FindSpeechAssetRoot(contentRoot);
        var settingsPath = Path.Combine(speechRoot, "settings.json");

        SpeechSettings loaded;
        if (File.Exists(settingsPath))
        {
            try
            {
                loaded = JsonSerializer.Deserialize<SpeechSettings>(File.ReadAllText(settingsPath))
                    ?? new SpeechSettings();
            }
            catch
            {
                loaded = new SpeechSettings();
            }
        }
        else
        {
            loaded = new SpeechSettings();
        }

        loaded.BaseDirectory = speechRoot;
        return loaded;
    }

    public static string FindSpeechAssetRoot(string? contentRoot = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(contentRoot))
        {
            candidates.Add(contentRoot);
            var parent = Directory.GetParent(contentRoot)?.FullName;
            if (!string.IsNullOrWhiteSpace(parent))
            {
                candidates.Add(Path.Combine(parent, "CalradiaAI"));
            }
        }

        candidates.Add(AppContext.BaseDirectory);

        var probe = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 6 && probe is not null; depth++)
        {
            candidates.Add(Path.Combine(probe.FullName, "CalradiaAI"));
            probe = probe.Parent;
        }

        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "CalradiaAI"));

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !Directory.Exists(candidate))
            {
                continue;
            }

            if (File.Exists(Path.Combine(candidate, "settings.json")) ||
                Directory.Exists(Path.Combine(candidate, "tools", "whisper")) ||
                Directory.Exists(Path.Combine(candidate, "models")))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return string.IsNullOrWhiteSpace(contentRoot) ? AppContext.BaseDirectory : Path.GetFullPath(contentRoot);
    }
}
