using System.Diagnostics;
using System.IO;
using System.Text;

namespace CalradiaAI.Speech;

public sealed record ProcessRunResult(
    int ExitCode,
    long ElapsedMilliseconds,
    string StderrSummary);

public sealed class SpeechProcessException : InvalidOperationException
{
    public int ExitCode { get; }
    public long ElapsedMilliseconds { get; }
    public string StderrSummary { get; }

    public SpeechProcessException(string message, int exitCode, long elapsedMilliseconds, string stderrSummary)
        : base(message)
    {
        ExitCode = exitCode;
        ElapsedMilliseconds = elapsedMilliseconds;
        StderrSummary = stderrSummary ?? string.Empty;
    }
}

public static class ProcessRunner
{
    public static async Task<ProcessRunResult> RunAsync(ProcessStartInfo start, string? stdin = null,
        CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(100));
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.RedirectStandardInput = stdin is not null;
        start.StandardOutputEncoding = Encoding.UTF8;
        start.StandardErrorEncoding = Encoding.UTF8;
        if (stdin is not null) start.StandardInputEncoding = new UTF8Encoding(false);

        var watch = Stopwatch.StartNew();
        using var process = Process.Start(start)
            ?? throw new InvalidOperationException($"Program başlatılamadı: {start.FileName}");
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        var name = Path.GetFileName(start.FileName);
        var io = Task.WhenAll(stdout, stderr);
        try
        {
            if (stdin is not null)
            {
                await process.StandardInput.WriteLineAsync(stdin.AsMemory(), token).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(token).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await io.ConfigureAwait(false);
            watch.Stop();
            token.ThrowIfCancellationRequested();

            var stderrText = stderr.IsCompletedSuccessfully ? stderr.Result : string.Empty;
            var summary = SummarizeStderr(stderrText);
            if (process.ExitCode != 0)
            {
                throw new SpeechProcessException(
                    $"{name} çalışamadı (çıkış kodu {process.ExitCode}).",
                    process.ExitCode,
                    watch.ElapsedMilliseconds,
                    summary);
            }

            return new ProcessRunResult(process.ExitCode, watch.ElapsedMilliseconds, summary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{name} 100 saniye içinde tamamlanmadı.");
        }
        finally
        {
            await deadline.CancelAsync().ConfigureAwait(false);
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
            try { await io.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private static string SummarizeStderr(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var lines = raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .TakeLast(3);
        var joined = string.Join(" | ", lines);
        return joined.Length > 260 ? joined[..260] + "..." : joined;
    }
}
