using System.Diagnostics;
using System.IO;
using System.Text;

namespace CalradiaAI.Services;

public static class ProcessRunner
{
    public static async Task RunAsync(ProcessStartInfo start, string? stdin = null,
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
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{name} çalışamadı (çıkış kodu {process.ExitCode}).");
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
}