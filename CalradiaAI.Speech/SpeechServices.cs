using NAudio.Wave;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CalradiaAI.Speech;

public sealed record WhisperBackendReport(
    IReadOnlyList<string> CpuBackends,
    IReadOnlyList<string> GpuBackends)
{
    public bool HasGpuBackend => GpuBackends.Count > 0;
}

public sealed record WhisperModelIntegrityResult(
    bool Exists,
    long? ActualSizeBytes,
    string? ActualSha256,
    bool? SizeMatches,
    bool? Sha256Matches)
{
    public bool IsVerified => Exists && (SizeMatches ?? true) && (Sha256Matches ?? true);
}

public static class WhisperModelCatalog
{
    public const string BaselineModelRelativePath = "models/ggml-small.bin";
    public const long BaselineModelSizeBytes = 487_601_967;
    public const string BaselineModelSha256 = "1BE3A9B2063867B937E64E2EC7483364A79917E157FA98C5D94B5C1FFFEA987B";

    public const string CandidateTurboModelRelativePath = "models/ggml-large-v3-turbo-q5_0.bin";
    public const long CandidateTurboModelSizeBytes = 574_041_195;
    public const string CandidateTurboModelSha256 = "394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2";
    public const string CandidateTurboPinnedUrl =
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/0b364b566045a405be7225ee1e415a073e04da77/ggml-large-v3-turbo-q5_0.bin";

    public const string ShortTurkishDomainPrompt =
        "Mount & Blade II: Bannerlord, Vlandiya, Vlandiya Öncüsü, Vlandiya Şampiyonu, Dağ Haydutları, Eşkıya, Soyguncu, Geralt, Kuzait, Aseray.";

    public const string ExtendedTurkishDomainPrompt =
        "Mount & Blade II: Bannerlord, Kalradya, Vlandiya, Vlandiya Öncüsü, Vlandiya Şampiyonu, Vlandiya Sancak Şövalyesi, Vlandiya Çavuşu, Vlandiya Mızraklısı, Dağ Haydutları, Eşkıya, Soyguncu, Geralt, Kuzait, Aseray, Batanya, İmparatorluk, Sturgiya, Arshul, Janab.";

    public static readonly IReadOnlyList<string> RepresentativeTurkishPhrases =
    [
        "Geralt'ın çalışma zamanı kültürü nedir?",
        "Vlandiya Öncüsü hangi birliklere yükseltilebilir?",
        "Dağ Haydutu hangi birliklere yükseltilebilir?",
        "Ordumun mevcut kompozisyonu nasıl?",
        "Dağ Haydutları kültüründeki birliklerin yükseltme yolları neler?"
    ];
}

public sealed record WhisperArgumentBuildResult(
    IReadOnlyList<string> Arguments,
    bool VadApplied,
    string? VadFallbackNote,
    bool CpuOnlyMode,
    string? EffectivePrompt = null,
    bool PromptApplied = false,
    bool UsedDomainVocabulary = false);

public interface ISpeechProcessRunner
{
    Task<ProcessRunResult> RunAsync(
        ProcessStartInfo start,
        string? stdin = null,
        CancellationToken cancellationToken = default);
}

internal sealed class DefaultSpeechProcessRunner : ISpeechProcessRunner
{
    public static DefaultSpeechProcessRunner Instance { get; } = new();

    public Task<ProcessRunResult> RunAsync(
        ProcessStartInfo start,
        string? stdin = null,
        CancellationToken cancellationToken = default) =>
        ProcessRunner.RunAsync(start, stdin, cancellationToken);
}

public enum WhisperAvailabilityCode
{
    Ready,
    ExecutableMissing,
    ModelMissing,
    InvalidConfiguration
}

public enum PiperAvailabilityCode
{
    Ready,
    ExecutableMissing,
    ModelMissing,
    ModelConfigMissing,
    InvalidConfiguration
}

public sealed record SpeechAvailabilitySnapshot(
    string ResolvedSpeechRoot,
    WhisperAvailabilityCode WhisperCode,
    string WhisperStatusTr,
    string WhisperExePath,
    bool WhisperExeExists,
    string WhisperModelPath,
    bool WhisperModelExists,
    PiperAvailabilityCode PiperCode,
    string PiperStatusTr,
    string PiperExePath,
    bool PiperExeExists,
    string PiperVoicePath,
    bool PiperVoiceExists,
    bool PiperVoiceConfigExists)
{
    public bool IsWhisperReady => WhisperCode == WhisperAvailabilityCode.Ready;
    public bool IsPiperReady => PiperCode == PiperAvailabilityCode.Ready;
}

public sealed record WhisperTranscriptionResult(
    string RawTranscript,
    double? AverageTokenProbability,
    double? MinTokenProbability,
    double? NoSpeechProbability,
    int SegmentCount,
    bool UsedJsonOutput,
    long ElapsedMilliseconds,
    string? EffectivePrompt = null,
    bool UsedSecondPass = false);

public interface ISpeechTranscriber
{
    bool IsWhisperAvailable { get; }
    string? LastVadFallbackNote { get; }
    SpeechAvailabilitySnapshot GetAvailabilitySnapshot();
    Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default);

    async Task<WhisperTranscriptionResult> TranscribeDetailedAsync(
        string wavPath,
        string? promptOverride = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var text = await TranscribeAsync(wavPath, cancellationToken).ConfigureAwait(false);
        sw.Stop();
        return new WhisperTranscriptionResult(
            RawTranscript: text,
            AverageTokenProbability: null,
            MinTokenProbability: null,
            NoSpeechProbability: null,
            SegmentCount: string.IsNullOrWhiteSpace(text) ? 0 : 1,
            UsedJsonOutput: false,
            ElapsedMilliseconds: sw.ElapsedMilliseconds,
            EffectivePrompt: promptOverride);
    }
}

public interface ISpeechSynthesizer
{
    bool IsPiperAvailable { get; }
    Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default);
}

public interface IAudioPlayer
{
    Task PlayAsync(string wavePath, CancellationToken cancellationToken = default);
}

public sealed partial class SpeechServices
    : ISpeechTranscriber, ISpeechSynthesizer, IAudioPlayer
{
    public const int MaxWhisperPromptLength = 400;

    private readonly SpeechSettings config;
    private readonly ISpeechVocabularyProvider _vocabularyProvider;
    private readonly ISpeechProcessRunner _processRunner;

    public SpeechServices(
        SpeechSettings config,
        ISpeechVocabularyProvider? vocabularyProvider = null,
        ISpeechProcessRunner? processRunner = null)
    {
        this.config = config ?? throw new ArgumentNullException(nameof(config));
        _vocabularyProvider = vocabularyProvider ?? BannerlordTurkishVocabularyProvider.Default;
        _processRunner = processRunner ?? DefaultSpeechProcessRunner.Instance;
    }

    public SpeechSettings Settings => config;
    public ISpeechVocabularyProvider VocabularyProvider => _vocabularyProvider;

    public bool IsWhisperExeAvailable => FileExistsSafe(config.ResolvePath(config.WhisperExe));
    public bool IsWhisperModelAvailable => FileExistsSafe(config.ResolvePath(config.WhisperModel));
    public bool IsWhisperAvailable => IsWhisperExeAvailable && IsWhisperModelAvailable;

    public bool IsPiperAvailable =>
        FileExistsSafe(config.ResolvePath(config.PiperExe)) &&
        FileExistsSafe(config.ResolvePath(config.PiperVoice)) &&
        FileExistsSafe(config.ResolvePath(config.PiperVoice) + ".json");

    public string? LastVadFallbackNote { get; private set; }
    public string? LastPromptFallbackNote { get; private set; }
    public string? LastEffectiveWhisperPrompt { get; private set; }
    public int? LastWhisperExitCode { get; private set; }
    public long LastWhisperElapsedMilliseconds { get; private set; }
    public string? LastWhisperStderrSummary { get; private set; }
    public int? LastPiperExitCode { get; private set; }
    public long LastPiperElapsedMilliseconds { get; private set; }
    public string? LastPiperStderrSummary { get; private set; }

    public SpeechAvailabilitySnapshot GetAvailabilitySnapshot()
    {
        var whisperExeRaw = config.WhisperExe;
        var whisperModelRaw = config.WhisperModel;
        var piperExeRaw = config.PiperExe;
        var piperVoiceRaw = config.PiperVoice;

        var whisperExePath = config.ResolvePath(whisperExeRaw);
        var whisperModelPath = config.ResolvePath(whisperModelRaw);
        var piperExePath = config.ResolvePath(piperExeRaw);
        var piperVoicePath = config.ResolvePath(piperVoiceRaw);

        var whisperExeExists = FileExistsSafe(whisperExePath);
        var whisperModelExists = FileExistsSafe(whisperModelPath);
        var piperExeExists = FileExistsSafe(piperExePath);
        var piperVoiceExists = FileExistsSafe(piperVoicePath);
        var piperConfigExists = !string.IsNullOrWhiteSpace(piperVoicePath) && FileExistsSafe(piperVoicePath + ".json");

        WhisperAvailabilityCode whisperCode;
        string whisperStatusTr;
        if (string.IsNullOrWhiteSpace(whisperExeRaw) || string.IsNullOrWhiteSpace(whisperModelRaw))
        {
            whisperCode = WhisperAvailabilityCode.InvalidConfiguration;
            whisperStatusTr = "Whisper yapılandırması geçersiz";
        }
        else if (!whisperExeExists)
        {
            whisperCode = WhisperAvailabilityCode.ExecutableMissing;
            whisperStatusTr = "Whisper uygulaması bulunamadı";
        }
        else if (!whisperModelExists)
        {
            whisperCode = WhisperAvailabilityCode.ModelMissing;
            whisperStatusTr = "Whisper modeli bulunamadı";
        }
        else
        {
            whisperCode = WhisperAvailabilityCode.Ready;
            whisperStatusTr = "Whisper çalışmaya hazır";
        }

        PiperAvailabilityCode piperCode;
        string piperStatusTr;
        if (string.IsNullOrWhiteSpace(piperExeRaw) || string.IsNullOrWhiteSpace(piperVoiceRaw))
        {
            piperCode = PiperAvailabilityCode.InvalidConfiguration;
            piperStatusTr = "Piper kullanılamıyor";
        }
        else if (!piperExeExists)
        {
            piperCode = PiperAvailabilityCode.ExecutableMissing;
            piperStatusTr = "Piper kullanılamıyor";
        }
        else if (!piperVoiceExists)
        {
            piperCode = PiperAvailabilityCode.ModelMissing;
            piperStatusTr = "Piper kullanılamıyor";
        }
        else if (!piperConfigExists)
        {
            piperCode = PiperAvailabilityCode.ModelConfigMissing;
            piperStatusTr = "Piper kullanılamıyor";
        }
        else
        {
            piperCode = PiperAvailabilityCode.Ready;
            piperStatusTr = "Piper hazır";
        }

        return new SpeechAvailabilitySnapshot(
            ResolvedSpeechRoot: config.BaseDirectory,
            WhisperCode: whisperCode,
            WhisperStatusTr: whisperStatusTr,
            WhisperExePath: whisperExePath,
            WhisperExeExists: whisperExeExists,
            WhisperModelPath: whisperModelPath,
            WhisperModelExists: whisperModelExists,
            PiperCode: piperCode,
            PiperStatusTr: piperStatusTr,
            PiperExePath: piperExePath,
            PiperExeExists: piperExeExists,
            PiperVoicePath: piperVoicePath,
            PiperVoiceExists: piperVoiceExists,
            PiperVoiceConfigExists: piperConfigExists);
    }

    public async Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
    {
        var detailed = await TranscribeDetailedAsync(wavPath, promptOverride: null, cancellationToken).ConfigureAwait(false);
        return detailed.RawTranscript;
    }

    public async Task<WhisperTranscriptionResult> TranscribeDetailedAsync(
        string wavPath,
        string? promptOverride = null,
        CancellationToken cancellationToken = default)
    {
        var availability = GetAvailabilitySnapshot();
        if (!availability.IsWhisperReady)
            throw new FileNotFoundException(availability.WhisperStatusTr);

        using var output = new TemporaryFile("stt", ".txt");
        var prefix = Path.ChangeExtension(output.Path, null)!;
        var jsonPath = prefix + ".json";
        var executable = availability.WhisperExePath;
        var built = BuildWhisperArguments(
            config,
            wavPath,
            prefix,
            promptOverride: promptOverride,
            vocabularyProvider: _vocabularyProvider,
            includeJsonFullOutput: true);
        LastVadFallbackNote = built.VadFallbackNote;
        LastPromptFallbackNote = null;
        LastEffectiveWhisperPrompt = built.EffectivePrompt;

        ProcessStartInfo CreateStartInfo(IReadOnlyList<string> args)
        {
            var psi = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            return psi;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            try
            {
                var run = await _processRunner.RunAsync(CreateStartInfo(built.Arguments), cancellationToken: cancellationToken).ConfigureAwait(false);
                LastWhisperExitCode = run.ExitCode;
                LastWhisperElapsedMilliseconds = run.ElapsedMilliseconds;
                LastWhisperStderrSummary = run.StderrSummary;
            }
            catch (SpeechProcessException ex) when (built.PromptApplied && IsUnsupportedPromptOptionError(ex.StderrSummary))
            {
                // Safe fallback when an older whisper.cpp binary does not support --prompt / --carry-initial-prompt.
                LastPromptFallbackNote = "Whisper yürütülebilir dosyası --prompt seçeneğini desteklemedi; başlangıç sözlüğü olmadan devam edildi.";
                LastEffectiveWhisperPrompt = null;

                var fallbackBuilt = BuildWhisperArguments(
                    config,
                    wavPath,
                    prefix,
                    promptOverride: string.Empty,
                    disableDefaultVocabularyPrompt: true,
                    includeJsonFullOutput: false);

                try
                {
                    var retryRun = await _processRunner.RunAsync(CreateStartInfo(fallbackBuilt.Arguments), cancellationToken: cancellationToken).ConfigureAwait(false);
                    LastWhisperExitCode = retryRun.ExitCode;
                    LastWhisperElapsedMilliseconds = retryRun.ElapsedMilliseconds;
                    LastWhisperStderrSummary = retryRun.StderrSummary;
                }
                catch (SpeechProcessException retryEx)
                {
                    LastWhisperExitCode = retryEx.ExitCode;
                    LastWhisperElapsedMilliseconds = retryEx.ElapsedMilliseconds;
                    LastWhisperStderrSummary = retryEx.StderrSummary;
                    throw;
                }
            }
            catch (SpeechProcessException ex) when (IsUnsupportedJsonOptionError(ex.StderrSummary))
            {
                var fallbackBuilt = BuildWhisperArguments(
                    config,
                    wavPath,
                    prefix,
                    promptOverride: promptOverride,
                    vocabularyProvider: _vocabularyProvider,
                    includeJsonFullOutput: false);

                var retryRun = await _processRunner.RunAsync(CreateStartInfo(fallbackBuilt.Arguments), cancellationToken: cancellationToken).ConfigureAwait(false);
                LastWhisperExitCode = retryRun.ExitCode;
                LastWhisperElapsedMilliseconds = retryRun.ElapsedMilliseconds;
                LastWhisperStderrSummary = retryRun.StderrSummary;
            }
            catch (SpeechProcessException ex)
            {
                LastWhisperExitCode = ex.ExitCode;
                LastWhisperElapsedMilliseconds = ex.ElapsedMilliseconds;
                LastWhisperStderrSummary = ex.StderrSummary;
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                LastWhisperExitCode = null;
                LastWhisperStderrSummary = ex.Message;
                throw new InvalidOperationException("Whisper başlatılamadı", ex);
            }

            sw.Stop();

            // Prefer full JSON output (-ojf) when present so we retain real acoustic token probabilities and no-speech metrics.
            if (File.Exists(jsonPath))
            {
                try
                {
                    var jsonContent = await File.ReadAllTextAsync(jsonPath, cancellationToken).ConfigureAwait(false);
                    var parsed = ParseWhisperJsonFull(jsonContent, LastWhisperElapsedMilliseconds > 0 ? LastWhisperElapsedMilliseconds : sw.ElapsedMilliseconds, LastEffectiveWhisperPrompt);
                    if (parsed is not null)
                    {
                        return parsed;
                    }
                }
                catch
                {
                    // Fall back cleanly to .txt if JSON parsing fails.
                }
            }

            if (!File.Exists(output.Path))
                throw new InvalidDataException("Whisper metin dosyası oluşturmadı.");
            var cleaned = CleanTranscript(await File.ReadAllTextAsync(output.Path, cancellationToken).ConfigureAwait(false));
            return new WhisperTranscriptionResult(
                RawTranscript: cleaned,
                AverageTokenProbability: null,
                MinTokenProbability: null,
                NoSpeechProbability: null,
                SegmentCount: string.IsNullOrWhiteSpace(cleaned) ? 0 : 1,
                UsedJsonOutput: false,
                ElapsedMilliseconds: LastWhisperElapsedMilliseconds > 0 ? LastWhisperElapsedMilliseconds : sw.ElapsedMilliseconds,
                EffectivePrompt: LastEffectiveWhisperPrompt);
        }
        finally
        {
            try { if (File.Exists(jsonPath)) File.Delete(jsonPath); } catch { }
        }
    }

    public static WhisperTranscriptionResult? ParseWhisperJsonFull(
        string jsonText,
        long elapsedMs = 0,
        string? effectivePrompt = null)
    {
        if (string.IsNullOrWhiteSpace(jsonText)) return null;

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonText);
        }
        catch (JsonException)
        {
            return null;
        }

        using var _ = doc;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        if (!root.TryGetProperty("transcription", out var segments) || segments.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var textParts = new List<string>();
        var tokenProbs = new List<double>();
        var noSpeechProbs = new List<double>();
        var segCount = 0;

        foreach (var seg in segments.EnumerateArray())
        {
            if (seg.ValueKind != JsonValueKind.Object) continue;
            segCount++;

            if (seg.TryGetProperty("text", out var tProp) && tProp.ValueKind == JsonValueKind.String)
            {
                var t = tProp.GetString();
                if (!string.IsNullOrWhiteSpace(t)) textParts.Add(t);
            }

            if (seg.TryGetProperty("no_speech_prob", out var nsProp) && nsProp.ValueKind == JsonValueKind.Number && nsProp.TryGetDouble(out var ns))
            {
                noSpeechProbs.Add(Math.Clamp(ns, 0.0, 1.0));
            }

            if (seg.TryGetProperty("tokens", out var tokensEl) && tokensEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var tok in tokensEl.EnumerateArray())
                {
                    if (tok.ValueKind != JsonValueKind.Object) continue;
                    var tokText = tok.TryGetProperty("text", out var tt) && tt.ValueKind == JsonValueKind.String ? tt.GetString() : null;
                    if (string.IsNullOrWhiteSpace(tokText) || (tokText.StartsWith("[_", StringComparison.Ordinal) && tokText.EndsWith("]", StringComparison.Ordinal)))
                    {
                        continue; // skip special control tokens like [_BEG_], [_TT_0]
                    }

                    if (tok.TryGetProperty("p", out var pProp) && pProp.ValueKind == JsonValueKind.Number && pProp.TryGetDouble(out var p))
                    {
                        tokenProbs.Add(Math.Clamp(p, 0.0, 1.0));
                    }
                }
            }
        }

        var combined = CleanTranscript(string.Join(" ", textParts));
        double? avgProb = tokenProbs.Count > 0 ? Math.Round(tokenProbs.Average(), 3) : null;
        double? minProb = tokenProbs.Count > 0 ? Math.Round(tokenProbs.Min(), 3) : null;
        double? maxNoSpeech = noSpeechProbs.Count > 0 ? Math.Round(noSpeechProbs.Max(), 3) : null;

        return new WhisperTranscriptionResult(
            RawTranscript: combined,
            AverageTokenProbability: avgProb,
            MinTokenProbability: minProb,
            NoSpeechProbability: maxNoSpeech,
            SegmentCount: segCount,
            UsedJsonOutput: true,
            ElapsedMilliseconds: elapsedMs,
            EffectivePrompt: effectivePrompt);
    }

    internal static bool IsUnsupportedJsonOptionError(string? stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return false;
        var lower = stderr.ToLowerInvariant();
        return (lower.Contains("-ojf", StringComparison.Ordinal) || lower.Contains("--output-json-full", StringComparison.Ordinal)) &&
               (lower.Contains("unknown", StringComparison.Ordinal) || lower.Contains("unrecognized", StringComparison.Ordinal) || lower.Contains("invalid", StringComparison.Ordinal));
    }

    internal static bool IsUnsupportedPromptOptionError(string? stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return false;
        }

        var lower = stderr.ToLowerInvariant();
        return (lower.Contains("--prompt", StringComparison.Ordinal) ||
                lower.Contains("--carry-initial-prompt", StringComparison.Ordinal)) &&
               (lower.Contains("unknown", StringComparison.Ordinal) ||
                lower.Contains("unrecognized", StringComparison.Ordinal) ||
                lower.Contains("invalid", StringComparison.Ordinal) ||
                lower.Contains("unsupported", StringComparison.Ordinal));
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

    public static WhisperArgumentBuildResult BuildWhisperArguments(
        SpeechSettings settings,
        string wavPath,
        string outputPrefix,
        string? modelPathOverride = null,
        string? promptOverride = null,
        bool? enableVadOverride = null,
        bool? useGpuOverride = null,
        int? beamSizeOverride = null,
        int? bestOfOverride = null,
        double? noSpeechThresholdOverride = null,
        bool? carryInitialPromptOverride = null,
        ISpeechVocabularyProvider? vocabularyProvider = null,
        bool disableDefaultVocabularyPrompt = false,
        bool includeJsonFullOutput = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var modelPath = string.IsNullOrWhiteSpace(modelPathOverride)
            ? settings.ResolvePath(settings.WhisperModel)
            : settings.ResolvePath(modelPathOverride);

        var language = string.IsNullOrWhiteSpace(settings.WhisperLanguage) ? "tr" : settings.WhisperLanguage.Trim();
        var threads = Math.Clamp(settings.WhisperThreads <= 0 ? 6 : settings.WhisperThreads, 1, 32);
        var beamSize = Math.Clamp(beamSizeOverride ?? settings.WhisperBeamSize, 1, 10);
        var bestOf = Math.Clamp(bestOfOverride ?? settings.WhisperBestOf, 1, 10);
        var noSpeechThold = Math.Clamp(noSpeechThresholdOverride ?? settings.WhisperNoSpeechThreshold, 0.0, 1.0);
        var useGpu = useGpuOverride ?? settings.WhisperUseGpu;
        var inv = CultureInfo.InvariantCulture;

        var args = new List<string>
        {
            "-m", modelPath,
            "-f", wavPath,
            "-l", language,
            "-otxt",
            "-of", outputPrefix,
            "-np",
            "-nt"
        };

        if (includeJsonFullOutput)
        {
            args.Add("-ojf");
        }

        if (!useGpu)
        {
            args.Add("-ng");
        }

        args.Add("-t");
        args.Add(threads.ToString(inv));
        args.Add("-bs");
        args.Add(beamSize.ToString(inv));
        args.Add("-bo");
        args.Add(bestOf.ToString(inv));
        args.Add("-nth");
        args.Add(noSpeechThold.ToString("0.00", inv));

        var usedDomainVocabulary = false;
        string? rawPrompt;
        if (promptOverride is not null)
        {
            rawPrompt = promptOverride;
        }
        else if (!string.IsNullOrWhiteSpace(settings.WhisperPrompt))
        {
            rawPrompt = settings.WhisperPrompt;
        }
        else if (!disableDefaultVocabularyPrompt && settings.WhisperUseDomainVocabulary)
        {
            var provider = vocabularyProvider ?? BannerlordTurkishVocabularyProvider.Default;
            rawPrompt = provider.BuildInitialPrompt(MaxWhisperPromptLength);
            usedDomainVocabulary = !string.IsNullOrWhiteSpace(rawPrompt);
        }
        else
        {
            rawPrompt = null;
        }

        string? effectivePrompt = null;
        var promptApplied = false;
        if (!string.IsNullOrWhiteSpace(rawPrompt))
        {
            var sanitizedPrompt = rawPrompt.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (sanitizedPrompt.Length > MaxWhisperPromptLength)
            {
                sanitizedPrompt = sanitizedPrompt[..MaxWhisperPromptLength].Trim();
            }

            if (sanitizedPrompt.Length > 0)
            {
                args.Add("--prompt");
                args.Add(sanitizedPrompt);
                effectivePrompt = sanitizedPrompt;
                promptApplied = true;
                if (carryInitialPromptOverride ?? settings.WhisperCarryInitialPrompt)
                {
                    args.Add("--carry-initial-prompt");
                }
            }
        }

        var wantVad = enableVadOverride ?? settings.WhisperEnableVad;
        var vadApplied = false;
        string? vadFallbackNote = null;

        if (wantVad)
        {
            var vadModelSetting = settings.WhisperVadModel?.Trim();
            var vadModelPath = string.IsNullOrWhiteSpace(vadModelSetting) ? null : settings.ResolvePath(vadModelSetting);
            if (!string.IsNullOrWhiteSpace(vadModelPath) && File.Exists(vadModelPath))
            {
                var vadThreshold = Math.Clamp(settings.WhisperVadThreshold, 0.05, 0.95);
                var minSpeechMs = Math.Clamp(settings.WhisperVadMinSpeechMs, 50, 5000);
                var minSilenceMs = Math.Clamp(settings.WhisperVadMinSilenceMs, 20, 5000);
                var padMs = Math.Clamp(settings.WhisperVadSpeechPadMs, 0, 1000);

                args.Add("--vad");
                args.Add("-vm");
                args.Add(vadModelPath);
                args.Add("-vt");
                args.Add(vadThreshold.ToString("0.00", inv));
                args.Add("-vspd");
                args.Add(minSpeechMs.ToString(inv));
                args.Add("-vsd");
                args.Add(minSilenceMs.ToString(inv));
                args.Add("-vp");
                args.Add(padMs.ToString(inv));
                vadApplied = true;
            }
            else
            {
                vadFallbackNote = "VAD etkin ancak geçerli VAD model dosyası bulunamadı; VAD olmadan devam edildi.";
            }
        }

        return new WhisperArgumentBuildResult(
            Arguments: Array.AsReadOnly(args.ToArray()),
            VadApplied: vadApplied,
            VadFallbackNote: vadFallbackNote,
            CpuOnlyMode: !useGpu,
            EffectivePrompt: effectivePrompt,
            PromptApplied: promptApplied,
            UsedDomainVocabulary: usedDomainVocabulary);
    }

    public static WhisperBackendReport DetectWhisperBackends(string whisperExePath, string? baseDirectory = null)
    {
        var dir = Path.GetDirectoryName(SpeechSettings.ResolvePath(whisperExePath, baseDirectory));
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return new WhisperBackendReport(Array.Empty<string>(), Array.Empty<string>());
        }

        var dlls = Directory.GetFiles(dir, "ggml-*.dll", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var cpu = dlls.Where(n => n.StartsWith("ggml-cpu", StringComparison.OrdinalIgnoreCase)).ToArray();
        var gpu = dlls.Where(n =>
            n.StartsWith("ggml-cuda", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("ggml-vulkan", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("ggml-opencl", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("ggml-sycl", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("ggml-hip", StringComparison.OrdinalIgnoreCase)).ToArray();

        return new WhisperBackendReport(Array.AsReadOnly(cpu), Array.AsReadOnly(gpu));
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    public static WhisperModelIntegrityResult ValidateModelIntegrity(
        string filePath,
        string? expectedSha256 = null,
        long? expectedSizeBytes = null,
        string? baseDirectory = null)
    {
        var resolved = SpeechSettings.ResolvePath(filePath, baseDirectory);
        if (!File.Exists(resolved))
        {
            return new WhisperModelIntegrityResult(false, null, null, null, null);
        }

        var info = new FileInfo(resolved);
        var sha = ComputeFileSha256(resolved);
        bool? sizeOk = expectedSizeBytes.HasValue ? info.Length == expectedSizeBytes.Value : null;
        bool? shaOk = !string.IsNullOrWhiteSpace(expectedSha256)
            ? string.Equals(sha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase)
            : null;

        return new WhisperModelIntegrityResult(true, info.Length, sha, sizeOk, shaOk);
    }

    public static string CleanTranscript(string text)
    {
        var words = SoundMarkers().Replace(text, "").Trim();
        return words.Any(char.IsLetterOrDigit) ? words : "";
    }

    [GeneratedRegex(@"\[[^\]\r\n]+\]|\([^()\r\n]+\)")]
    private static partial Regex SoundMarkers();

    public async Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default)
    {
        if (!IsPiperAvailable)
            throw new FileNotFoundException("Piper kullanılamıyor.");

        var spokenText = SpeechTextFormatter.FormatForSpeech(text);
        if (string.IsNullOrWhiteSpace(spokenText))
            throw new InvalidOperationException("Seslendirilecek geçerli metin bulunamadı.");

        var executable = config.ResolvePath(config.PiperExe);
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (var arg in new[] { "--model", config.ResolvePath(config.PiperVoice), "--output_file", wavePath })
            start.ArgumentList.Add(arg);
        try
        {
            var run = await _processRunner.RunAsync(start, spokenText, cancellationToken).ConfigureAwait(false);
            LastPiperExitCode = run.ExitCode;
            LastPiperElapsedMilliseconds = run.ElapsedMilliseconds;
            LastPiperStderrSummary = run.StderrSummary;
        }
        catch (SpeechProcessException ex)
        {
            LastPiperExitCode = ex.ExitCode;
            LastPiperElapsedMilliseconds = ex.ElapsedMilliseconds;
            LastPiperStderrSummary = ex.StderrSummary;
            throw;
        }
        if (!File.Exists(wavePath)) throw new InvalidDataException("Piper ses dosyası oluşturmadı.");
    }

    Task IAudioPlayer.PlayAsync(string wavePath, CancellationToken cancellationToken) =>
        PlayAsync(wavePath, cancellationToken);

    public static async Task PlayAsync(string wavePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = new AudioFileReader(wavePath);
        using var output = new WaveOutEvent { DeviceNumber = -1 }; // Windows wave mapper
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) finished.TrySetException(e.Exception);
            else finished.TrySetResult();
        };
        output.Init(reader);
        output.Play();
        try
        {
            await finished.Task.WaitAsync(reader.TotalTime + TimeSpan.FromSeconds(10), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("Varsayılan ses cihazı oynatmayı zamanında tamamlamadı.");
        }
        finally { output.Stop(); }
    }
}
