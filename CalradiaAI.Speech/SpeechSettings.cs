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
    public const string DefaultWhisperExe = "tools/whisper/whisper-cli.exe";
    public const string DefaultWhisperModel = "models/ggml-small.bin";
    public const string DefaultPiperExe = "tools/piper/piper.exe";
    public const string DefaultPiperVoice = "models/tr_TR-dfki-medium.onnx";

    public string BaseDirectory { get; set; } = AppContext.BaseDirectory;
    public string WhisperExe { get; set; } = DefaultWhisperExe;
    public string WhisperModel { get; set; } = DefaultWhisperModel;
    public string WhisperLanguage { get; set; } = "tr";
    public int WhisperThreads { get; set; } = 6;
    public bool WhisperUseGpu { get; set; } = false;
    public int WhisperBeamSize { get; set; } = 5;
    public int WhisperBestOf { get; set; } = 5;
    public double WhisperNoSpeechThreshold { get; set; } = 0.60;
    public string WhisperPrompt { get; set; } = "";
    public bool WhisperUseDomainVocabulary { get; set; } = true;
    public bool WhisperCarryInitialPrompt { get; set; } = false;
    public bool WhisperEnableVad { get; set; } = false;
    public string WhisperVadModel { get; set; } = "";
    public double WhisperVadThreshold { get; set; } = 0.50;
    public int WhisperVadMinSpeechMs { get; set; } = 250;
    public int WhisperVadMinSilenceMs { get; set; } = 100;
    public int WhisperVadSpeechPadMs { get; set; } = 30;
    public string PiperExe { get; set; } = DefaultPiperExe;
    public string PiperVoice { get; set; } = DefaultPiperVoice;
    public int MicDeviceNumber { get; set; } = 0;
    public string? PreferredMicDeviceName { get; set; }
    public int MaxSpeechSeconds { get; set; } = 30;

    public string ResolvePath(string path) => ResolvePath(path, BaseDirectory);

    public SpeechSettings Clone() => (SpeechSettings)MemberwiseClone();

    public static string ResolvePath(string path, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var trimmed = path.Trim();
        if (Path.IsPathRooted(trimmed))
        {
            return Path.GetFullPath(trimmed);
        }

        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return Path.GetFullPath(Path.Combine(root, trimmed));
    }
}

public sealed record SpeechAssetCandidateEvaluation(
    string DirectoryPath,
    int Score,
    bool HasSettingsFile,
    bool SettingsJsonValid,
    bool HasWhisperExe,
    bool HasWhisperModel,
    bool HasPiperExe,
    bool HasPiperVoice,
    string SourceTag);

public sealed record SpeechAssetResolutionReport(
    string ResolvedRoot,
    string SelectionReason,
    bool SettingsFileLoaded,
    bool SettingsFileInvalid,
    IReadOnlyList<SpeechAssetCandidateEvaluation> EvaluatedCandidates);

/// <summary>
/// Deterministically locates the local CalradiaAI speech tools/models directory and reads
/// the user's local settings.json read-only when running from CalradiaAI.Web.
///
/// Crucially validates actual speech binaries/models rather than checking generic directory
/// names (such as ASP.NET Core's case-insensitive "Models" C# source folder), ensuring
/// CalradiaAI.Web finds D:\...\CalradiaAI regardless of working directory or launch mode.
/// Never modifies CalradiaAI/settings.json.
/// </summary>
public static class SpeechAssetLocator
{
    public const string EnvironmentRootOverrideVariable = "CALRADIA_SPEECH_ROOT";

    public static SpeechSettings LoadForCompanion(
        string? contentRoot = null,
        string? baseDirectoryOverride = null,
        string? workingDirectoryOverride = null,
        string? explicitRootOverride = null)
    {
        return LoadForCompanionWithReport(
            contentRoot,
            baseDirectoryOverride,
            workingDirectoryOverride,
            explicitRootOverride).Settings;
    }

    public static (SpeechSettings Settings, SpeechAssetResolutionReport Report) LoadForCompanionWithReport(
        string? contentRoot = null,
        string? baseDirectoryOverride = null,
        string? workingDirectoryOverride = null,
        string? explicitRootOverride = null)
    {
        var envOverride = string.IsNullOrWhiteSpace(explicitRootOverride)
            ? Environment.GetEnvironmentVariable(EnvironmentRootOverrideVariable)
            : explicitRootOverride;

        var candidates = CollectCandidates(
            contentRoot,
            baseDirectoryOverride ?? AppContext.BaseDirectory,
            workingDirectoryOverride ?? Directory.GetCurrentDirectory(),
            envOverride);

        var evaluations = new List<SpeechAssetCandidateEvaluation>(candidates.Count);
        SpeechAssetCandidateEvaluation? best = null;
        SpeechSettings? bestSettings = null;
        var bestSettingsLoaded = false;
        var bestSettingsInvalid = false;

        foreach (var (candidateDir, sourceTag, isExplicitOverride) in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidateDir) || !Directory.Exists(candidateDir))
            {
                continue;
            }

            var fullDir = Path.GetFullPath(candidateDir);
            var (settings, hasSettingsFile, settingsValid) = TryLoadSettingsReadOnly(fullDir);

            var whisperExeExists = FileExistsSafe(SpeechSettings.ResolvePath(settings.WhisperExe, fullDir));
            var whisperModelExists = FileExistsSafe(SpeechSettings.ResolvePath(settings.WhisperModel, fullDir));
            var piperExeExists = FileExistsSafe(SpeechSettings.ResolvePath(settings.PiperExe, fullDir));
            var piperVoicePath = SpeechSettings.ResolvePath(settings.PiperVoice, fullDir);
            var piperVoiceExists = FileExistsSafe(piperVoicePath) && FileExistsSafe(piperVoicePath + ".json");

            // Score strictly on real speech assets (never on generic folder names like "Models").
            var score = 0;
            if (whisperExeExists) score += 8;
            if (whisperModelExists) score += 8;
            if (piperExeExists) score += 4;
            if (piperVoiceExists) score += 4;
            if (hasSettingsFile && settingsValid && HasAnySpeechAssetNearby(fullDir)) score += 2;
            if (isExplicitOverride && (score > 0 || Directory.Exists(fullDir))) score += 100;

            var eval = new SpeechAssetCandidateEvaluation(
                DirectoryPath: fullDir,
                Score: score,
                HasSettingsFile: hasSettingsFile,
                SettingsJsonValid: settingsValid,
                HasWhisperExe: whisperExeExists,
                HasWhisperModel: whisperModelExists,
                HasPiperExe: piperExeExists,
                HasPiperVoice: piperVoiceExists,
                SourceTag: sourceTag);
            evaluations.Add(eval);

            if (best is null || eval.Score > best.Score)
            {
                best = eval;
                bestSettings = settings;
                bestSettingsLoaded = hasSettingsFile && settingsValid;
                bestSettingsInvalid = hasSettingsFile && !settingsValid;
            }
        }

        if (best is not null && best.Score > 0 && bestSettings is not null)
        {
            bestSettings.BaseDirectory = best.DirectoryPath;
            var reason = $"Selected '{best.SourceTag}' (score={best.Score}, whisperExe={best.HasWhisperExe}, whisperModel={best.HasWhisperModel}, piperExe={best.HasPiperExe}, piperVoice={best.HasPiperVoice}).";
            return (
                bestSettings,
                new SpeechAssetResolutionReport(
                    ResolvedRoot: best.DirectoryPath,
                    SelectionReason: reason,
                    SettingsFileLoaded: bestSettingsLoaded,
                    SettingsFileInvalid: bestSettingsInvalid,
                    EvaluatedCandidates: Array.AsReadOnly(evaluations.ToArray())));
        }

        var fallbackRoot = !string.IsNullOrWhiteSpace(envOverride)
            ? Path.GetFullPath(envOverride.Trim())
            : (!string.IsNullOrWhiteSpace(contentRoot)
                ? Path.GetFullPath(contentRoot)
                : Path.GetFullPath(baseDirectoryOverride ?? AppContext.BaseDirectory));

        var (fallbackSettings, fallbackHasFile, fallbackValid) = TryLoadSettingsReadOnly(fallbackRoot);
        fallbackSettings.BaseDirectory = fallbackRoot;

        return (
            fallbackSettings,
            new SpeechAssetResolutionReport(
                ResolvedRoot: fallbackRoot,
                SelectionReason: "No candidate directory contained verified Whisper/Piper assets; using fallback root.",
                SettingsFileLoaded: fallbackHasFile && fallbackValid,
                SettingsFileInvalid: fallbackHasFile && !fallbackValid,
                EvaluatedCandidates: Array.AsReadOnly(evaluations.ToArray())));
    }

    public static string FindSpeechAssetRoot(
        string? contentRoot = null,
        string? baseDirectoryOverride = null,
        string? workingDirectoryOverride = null,
        string? explicitRootOverride = null)
    {
        return LoadForCompanionWithReport(
            contentRoot,
            baseDirectoryOverride,
            workingDirectoryOverride,
            explicitRootOverride).Report.ResolvedRoot;
    }

    private static List<(string Path, string Tag, bool IsExplicit)> CollectCandidates(
        string? contentRoot,
        string baseDirectory,
        string workingDirectory,
        string? explicitOverride)
    {
        var results = new List<(string Path, string Tag, bool IsExplicit)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? dir, string tag, bool isExplicit = false)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                return;
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(dir.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return;
            }

            if (seen.Add(normalized))
            {
                results.Add((normalized, tag, isExplicit));
            }
        }

        if (!string.IsNullOrWhiteSpace(explicitOverride))
        {
            Add(explicitOverride, "explicit-override", isExplicit: true);
        }

        // Prefer dedicated CalradiaAI asset folders before checking generic Web/bin directories.
        AddAncestorsAndCalradiaChild(contentRoot, "contentRoot", Add);
        AddAncestorsAndCalradiaChild(workingDirectory, "cwd", Add);
        AddAncestorsAndCalradiaChild(baseDirectory, "baseDir", Add);

        return results;
    }

    private static void AddAncestorsAndCalradiaChild(
        string? startDir,
        string prefix,
        Action<string?, string, bool> add)
    {
        if (string.IsNullOrWhiteSpace(startDir))
        {
            return;
        }

        DirectoryInfo? probe;
        try
        {
            probe = new DirectoryInfo(Path.GetFullPath(startDir.Trim()));
        }
        catch
        {
            return;
        }

        for (var depth = 0; depth <= 6 && probe is not null; depth++)
        {
            add(Path.Combine(probe.FullName, "CalradiaAI"), $"{prefix}^+{depth}/CalradiaAI", false);
            add(probe.FullName, $"{prefix}^+{depth}", false);
            probe = probe.Parent;
        }
    }

    private static (SpeechSettings Settings, bool HasSettingsFile, bool ValidJson) TryLoadSettingsReadOnly(string rootDir)
    {
        var settingsPath = Path.Combine(rootDir, "settings.json");
        if (!File.Exists(settingsPath))
        {
            return (new SpeechSettings(), false, false);
        }

        try
        {
            var raw = File.ReadAllText(settingsPath);
            var parsed = JsonSerializer.Deserialize<SpeechSettings>(raw);
            if (parsed is null)
            {
                return (new SpeechSettings(), true, false);
            }

            // Fill empty defaults defensively while preserving every valid user setting (including MicDeviceNumber).
            if (string.IsNullOrWhiteSpace(parsed.WhisperExe)) parsed.WhisperExe = SpeechSettings.DefaultWhisperExe;
            if (string.IsNullOrWhiteSpace(parsed.WhisperModel)) parsed.WhisperModel = SpeechSettings.DefaultWhisperModel;
            if (string.IsNullOrWhiteSpace(parsed.PiperExe)) parsed.PiperExe = SpeechSettings.DefaultPiperExe;
            if (string.IsNullOrWhiteSpace(parsed.PiperVoice)) parsed.PiperVoice = SpeechSettings.DefaultPiperVoice;
            return (parsed, true, true);
        }
        catch
        {
            return (new SpeechSettings(), true, false);
        }
    }

    private static bool HasAnySpeechAssetNearby(string rootDir)
    {
        return FileExistsSafe(Path.Combine(rootDir, "tools", "whisper", "whisper-cli.exe")) ||
               FileExistsSafe(Path.Combine(rootDir, "tools", "piper", "piper.exe")) ||
               HasFilesWithExtension(Path.Combine(rootDir, "models"), "*.bin") ||
               HasFilesWithExtension(Path.Combine(rootDir, "models"), "*.onnx");
    }

    private static bool HasFilesWithExtension(string dir, string pattern)
    {
        try
        {
            return Directory.Exists(dir) && Directory.EnumerateFiles(dir, pattern).Any();
        }
        catch
        {
            return false;
        }
    }

    private static bool FileExistsSafe(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
