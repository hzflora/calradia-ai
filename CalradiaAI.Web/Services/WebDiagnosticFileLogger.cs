using System.Globalization;
using System.Text;

namespace CalradiaAI.Web.Services;

/// <summary>
/// Lightweight daily diagnostic file logger for CalradiaAI.Web under
/// %LOCALAPPDATA%\CalradiaAI\Logs\Web\web_DD-MM-YY.log.
/// Records correlated interaction stage milestones without ever logging API keys,
/// authorization headers, raw WAV bytes, or full conversation text.
/// </summary>
public sealed class WebDiagnosticFileLoggerProvider : ILoggerProvider
{
    private readonly string _logDirectory;
    private readonly object _writeLock = new();
    private bool _disposed;

    public string LogDirectory => _logDirectory;

    public WebDiagnosticFileLoggerProvider(string? logDirectoryOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(logDirectoryOverride))
        {
            _logDirectory = logDirectoryOverride;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _logDirectory = string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(Path.GetTempPath(), "CalradiaAI", "Logs", "Web")
                : Path.Combine(localAppData, "CalradiaAI", "Logs", "Web");
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        new CategoryFileLogger(this, categoryName);

    internal void WriteLine(LogLevel level, string category, string message, Exception? exception)
    {
        if (_disposed)
        {
            return;
        }

        // Only persist CalradiaAI diagnostics and Warnings/Errors to avoid flooding disk with framework HTTP chatter.
        var isCalradiaCategory = category.StartsWith("CalradiaAI", StringComparison.OrdinalIgnoreCase);
        if (!isCalradiaCategory && level < LogLevel.Warning)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.Now;
            var fileName = "web_" + now.ToString("dd-MM-yy", CultureInfo.InvariantCulture) + ".log";
            var fullPath = Path.Combine(_logDirectory, fileName);

            var line = string.Format(
                CultureInfo.InvariantCulture,
                "[{0:yyyy-MM-dd HH:mm:ss.fff}] [UTC:{1:O}] [{2}] [{3}] {4}",
                now,
                now.ToUniversalTime(),
                level.ToString().ToUpperInvariant(),
                category,
                message);

            if (exception is not null)
            {
                line += Environment.NewLine + "  Exception: " + exception.GetType().FullName + ": " + exception.Message;
            }

            lock (_writeLock)
            {
                if (_disposed) return;
                if (!Directory.Exists(_logDirectory))
                {
                    Directory.CreateDirectory(_logDirectory);
                }

                File.AppendAllText(fullPath, line + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch
        {
            // Never allow diagnostic file I/O errors to disrupt companion endpoints.
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private sealed class CategoryFileLogger(WebDiagnosticFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var text = formatter(state, exception);
            if (!string.IsNullOrWhiteSpace(text))
            {
                owner.WriteLine(logLevel, category, text, exception);
            }
        }
    }
}
