using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CalradiaAI.Services;

public sealed record SpeechAccuracyMetrics(
    string NormalizedReference,
    string NormalizedHypothesis,
    double WordErrorRate,
    double CharacterErrorRate,
    int WordEdits,
    int ReferenceWordCount,
    int CharacterEdits,
    int ReferenceCharacterCount);

public sealed record SpeechBenchmarkConfig(
    string Label,
    string ModelPath,
    string? Prompt,
    int? BeamSize = null,
    int? BestOf = null,
    bool EnableVad = false,
    bool UseGpu = false);

public sealed record SpeechBenchmarkEntryResult(
    string Label,
    string ModelName,
    string? ModelSha256,
    long? ModelSizeBytes,
    bool Executed,
    string? SkipOrErrorReason,
    IReadOnlyList<string> CommandLineArguments,
    double? ElapsedMilliseconds,
    string? Transcript,
    SpeechAccuracyMetrics? Accuracy);

public static class SpeechMetrics
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Normalizes Turkish text for fair WER/CER scoring: lowercases using tr-TR,
    /// strips punctuation while preserving Turkish letters (çğıöşü) and digits,
    /// and collapses whitespace.
    /// </summary>
    public static string NormalizeTurkishForScoring(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lower = text.ToLower(TurkishCulture);
        var sb = new StringBuilder(lower.Length);
        var prevSpace = false;

        foreach (var ch in lower)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevSpace = false;
            }
            else if (!prevSpace && sb.Length > 0)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    public static SpeechAccuracyMetrics ComputeWerAndCer(string referenceText, string hypothesisText)
    {
        var normRef = NormalizeTurkishForScoring(referenceText);
        var normHyp = NormalizeTurkishForScoring(hypothesisText);

        var refWords = normRef.Length == 0 ? Array.Empty<string>() : normRef.Split(' ');
        var hypWords = normHyp.Length == 0 ? Array.Empty<string>() : normHyp.Split(' ');

        var wordEdits = ComputeLevenshtein(refWords, hypWords, StringComparer.Ordinal);
        var wer = refWords.Length == 0 ? (hypWords.Length == 0 ? 0.0 : 1.0) : (double)wordEdits / refWords.Length;

        var refChars = normRef.ToCharArray();
        var hypChars = normHyp.ToCharArray();
        var charEdits = ComputeLevenshtein(refChars, hypChars, EqualityComparer<char>.Default);
        var cer = refChars.Length == 0 ? (hypChars.Length == 0 ? 0.0 : 1.0) : (double)charEdits / refChars.Length;

        return new SpeechAccuracyMetrics(
            NormalizedReference: normRef,
            NormalizedHypothesis: normHyp,
            WordErrorRate: Math.Round(wer, 4),
            CharacterErrorRate: Math.Round(cer, 4),
            WordEdits: wordEdits,
            ReferenceWordCount: refWords.Length,
            CharacterEdits: charEdits,
            ReferenceCharacterCount: refChars.Length);
    }

    private static int ComputeLevenshtein<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, IEqualityComparer<T> comparer)
    {
        var n = a.Count;
        var m = b.Count;
        if (n == 0) return m;
        if (m == 0) return n;

        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (var j = 0; j <= m; j++) prev[j] = j;

        for (var i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= m; j++)
            {
                var cost = comparer.Equals(a[i - 1], b[j - 1]) ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(prev[j] + 1, curr[j - 1] + 1),
                    prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }
}

/// <summary>
/// Offline local speech benchmark harness that compares whisper.cpp models, prompts,
/// decoding settings, and optional VAD/GPU modes against the exact same WAV file
/// without modifying the original WAV or calling any external service.
/// </summary>
public static class SpeechBenchmarkRunner
{
    public static IReadOnlyList<SpeechBenchmarkConfig> BuildDefaultComparisonSuite(
        string projectDir,
        string? vadModelPath = null,
        bool includeGpuVariant = false)
    {
        var smallPath = Path.Combine(projectDir, WhisperModelCatalog.BaselineModelRelativePath);
        var turboPath = Path.Combine(projectDir, WhisperModelCatalog.CandidateTurboModelRelativePath);

        var configs = new List<SpeechBenchmarkConfig>
        {
            new("small | no-prompt | bs=5 bo=5 | CPU", smallPath, Prompt: ""),
            new("small | short-prompt | bs=5 bo=5 | CPU", smallPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt),
            new("small | extended-prompt | bs=5 bo=5 | CPU", smallPath, Prompt: WhisperModelCatalog.ExtendedTurkishDomainPrompt),
            new("small | short-prompt | bs=2 bo=2 | CPU", smallPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt, BeamSize: 2, BestOf: 2),
            new("large-v3-turbo-q5_0 | no-prompt | bs=5 bo=5 | CPU", turboPath, Prompt: ""),
            new("large-v3-turbo-q5_0 | short-prompt | bs=5 bo=5 | CPU", turboPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt),
            new("large-v3-turbo-q5_0 | extended-prompt | bs=5 bo=5 | CPU", turboPath, Prompt: WhisperModelCatalog.ExtendedTurkishDomainPrompt)
        };

        if (!string.IsNullOrWhiteSpace(vadModelPath))
        {
            configs.Add(new("small | short-prompt | VAD=ON | CPU", smallPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt, EnableVad: true));
            configs.Add(new("large-v3-turbo-q5_0 | short-prompt | VAD=ON | CPU", turboPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt, EnableVad: true));
        }

        if (includeGpuVariant)
        {
            configs.Add(new("large-v3-turbo-q5_0 | short-prompt | GPU-flag", turboPath, Prompt: WhisperModelCatalog.ShortTurkishDomainPrompt, UseGpu: true));
        }

        return Array.AsReadOnly(configs.ToArray());
    }

    public static async Task<IReadOnlyList<SpeechBenchmarkEntryResult>> RunAsync(
        LocalSettings baseSettings,
        string wavPath,
        IReadOnlyList<SpeechBenchmarkConfig> configs,
        string? referenceTranscript = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(wavPath))
        {
            throw new FileNotFoundException($"WAV dosyası bulunamadı: {wavPath}", wavPath);
        }

        var exePath = LocalSettings.FullPath(baseSettings.WhisperExe);
        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException($"whisper-cli.exe bulunamadı: {exePath}", exePath);
        }

        var backends = SpeechServices.DetectWhisperBackends(exePath);
        var shaCache = new Dictionary<string, (long Size, string Sha256)>(StringComparer.OrdinalIgnoreCase);
        var results = new List<SpeechBenchmarkEntryResult>(configs.Count);

        foreach (var cfg in configs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var modelPath = LocalSettings.FullPath(cfg.ModelPath);
            var modelName = Path.GetFileName(modelPath);

            if (!File.Exists(modelPath))
            {
                results.Add(new SpeechBenchmarkEntryResult(
                    cfg.Label, modelName, null, null, Executed: false,
                    SkipOrErrorReason: $"Model dosyası bulunamadı: {modelPath}",
                    CommandLineArguments: Array.Empty<string>(),
                    ElapsedMilliseconds: null, Transcript: null, Accuracy: null));
                continue;
            }

            if (cfg.UseGpu && !backends.HasGpuBackend)
            {
                results.Add(new SpeechBenchmarkEntryResult(
                    cfg.Label, modelName, null, null, Executed: false,
                    SkipOrErrorReason: "Kurulu whisper.cpp dizininde GPU backend DLL (CUDA/Vulkan) bulunamadı (yalnızca CPU).",
                    CommandLineArguments: Array.Empty<string>(),
                    ElapsedMilliseconds: null, Transcript: null, Accuracy: null));
                continue;
            }

            if (!shaCache.TryGetValue(modelPath, out var meta))
            {
                var info = new FileInfo(modelPath);
                meta = (info.Length, SpeechServices.ComputeFileSha256(modelPath));
                shaCache[modelPath] = meta;
            }

            using var output = new TemporaryFile("bench_stt", ".txt");
            var prefix = Path.ChangeExtension(output.Path, null);
            var built = SpeechServices.BuildWhisperArguments(
                baseSettings,
                wavPath,
                prefix,
                modelPathOverride: modelPath,
                promptOverride: cfg.Prompt,
                enableVadOverride: cfg.EnableVad,
                useGpuOverride: cfg.UseGpu,
                beamSizeOverride: cfg.BeamSize,
                bestOfOverride: cfg.BestOf);

            if (cfg.EnableVad && !built.VadApplied)
            {
                results.Add(new SpeechBenchmarkEntryResult(
                    cfg.Label, modelName, meta.Sha256, meta.Size, Executed: false,
                    SkipOrErrorReason: built.VadFallbackNote ?? "VAD modeli bulunamadı.",
                    CommandLineArguments: built.Arguments,
                    ElapsedMilliseconds: null, Transcript: null, Accuracy: null));
                continue;
            }

            var start = new ProcessStartInfo(exePath) { WorkingDirectory = Path.GetDirectoryName(exePath)! };
            foreach (var arg in built.Arguments) start.ArgumentList.Add(arg);

            var sw = Stopwatch.StartNew();
            try
            {
                await ProcessRunner.RunAsync(start, cancellationToken: cancellationToken).ConfigureAwait(false);
                sw.Stop();

                if (!File.Exists(output.Path))
                {
                    results.Add(new SpeechBenchmarkEntryResult(
                        cfg.Label, modelName, meta.Sha256, meta.Size, Executed: false,
                        SkipOrErrorReason: "Whisper çıktı dosyası oluşturmadı.",
                        CommandLineArguments: built.Arguments,
                        ElapsedMilliseconds: sw.Elapsed.TotalMilliseconds,
                        Transcript: null, Accuracy: null));
                    continue;
                }

                var transcript = SpeechServices.CleanTranscript(
                    await File.ReadAllTextAsync(output.Path, cancellationToken).ConfigureAwait(false));
                SpeechAccuracyMetrics? accuracy = !string.IsNullOrWhiteSpace(referenceTranscript)
                    ? SpeechMetrics.ComputeWerAndCer(referenceTranscript, transcript)
                    : null;

                results.Add(new SpeechBenchmarkEntryResult(
                    cfg.Label, modelName, meta.Sha256, meta.Size, Executed: true,
                    SkipOrErrorReason: null,
                    CommandLineArguments: built.Arguments,
                    ElapsedMilliseconds: Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                    Transcript: transcript,
                    Accuracy: accuracy));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                results.Add(new SpeechBenchmarkEntryResult(
                    cfg.Label, modelName, meta.Sha256, meta.Size, Executed: false,
                    SkipOrErrorReason: ex.Message,
                    CommandLineArguments: built.Arguments,
                    ElapsedMilliseconds: Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                    Transcript: null, Accuracy: null));
            }
        }

        return Array.AsReadOnly(results.ToArray());
    }
}
