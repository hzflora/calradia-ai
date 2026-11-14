using NAudio.Wave;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace CalradiaAI.Services;

public sealed partial class SpeechServices(LocalSettings config)
{
    public bool IsWhisperAvailable =>
        File.Exists(LocalSettings.FullPath(config.WhisperExe)) &&
        File.Exists(LocalSettings.FullPath(config.WhisperModel));

    public bool IsPiperAvailable =>
        File.Exists(LocalSettings.FullPath(config.PiperExe)) &&
        File.Exists(LocalSettings.FullPath(config.PiperVoice)) &&
        File.Exists(LocalSettings.FullPath(config.PiperVoice) + ".json");

    public async Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
    {
        if (!IsWhisperAvailable)
            throw new FileNotFoundException("Whisper veya Türkçe model dosyası eksik. README'deki kurulumu kontrol et.");

        using var output = new TemporaryFile("stt", ".txt");
        var prefix = Path.ChangeExtension(output.Path, null);
        var executable = LocalSettings.FullPath(config.WhisperExe);
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (var arg in new[] { "-m", LocalSettings.FullPath(config.WhisperModel), "-f", wavPath,
            "-l", "tr", "-otxt", "-of", prefix, "-np", "-nt", "-ng", "-t", "6" })
            start.ArgumentList.Add(arg);
        await ProcessRunner.RunAsync(start, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!File.Exists(output.Path))
            throw new InvalidDataException("Whisper metin dosyası oluşturmadı.");
        return CleanTranscript(await File.ReadAllTextAsync(output.Path, cancellationToken).ConfigureAwait(false));
    }

    internal static string CleanTranscript(string text)
    {
        var words = SoundMarkers().Replace(text, "").Trim();
        return words.Any(char.IsLetterOrDigit) ? words : "";
    }

    [GeneratedRegex(@"\[[^\]\r\n]+\]|\([^()\r\n]+\)")]
    private static partial Regex SoundMarkers();

    public async Task SynthesizeAsync(string text, string wavePath, CancellationToken cancellationToken = default)
    {
        if (!IsPiperAvailable)
            throw new FileNotFoundException("Piper, Türkçe ses modeli veya model ayarı eksik. README'deki kurulumu kontrol et.");

        var executable = LocalSettings.FullPath(config.PiperExe);
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (var arg in new[] { "--model", LocalSettings.FullPath(config.PiperVoice), "--output_file", wavePath })
            start.ArgumentList.Add(arg);
        await ProcessRunner.RunAsync(start, text, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(wavePath)) throw new InvalidDataException("Piper ses dosyası oluşturmadı.");
    }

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