using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CalradiaAI.GameBridge
{
    internal enum GameBridgeLogLevel
    {
        Debug,
        Info,
        Warn,
        Error
    }

    internal sealed class GameBridgeLogger : IDisposable
    {
        private const string RglPrefix = "[CalradiaAI.GameBridge]";
        private const int MaxQueuedLines = 2048;
        private const int MaxSequenceAttempts = 10000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly Action<string> _rglSink;
        private readonly Func<DateTimeOffset> _localNowProvider;
        private readonly int _processId;
        private readonly ConcurrentQueue<string> _queue = new ConcurrentQueue<string>();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly ManualResetEventSlim _drained = new ManualResetEventSlim(true);
        private readonly Thread _writerThread;

        private StreamWriter _writer;
        private int _queuedCount;
        private volatile bool _fileLoggingDisabled;
        private int _reportedWriteFailure;
        private int _disposed;

        public string LogDirectory { get; }
        public string LogFilePath { get; private set; }
        public int ProcessId => _processId;
        public bool IsFileLoggingEnabled => !_fileLoggingDisabled && !string.IsNullOrEmpty(LogFilePath);

        public static string GetDefaultLogDirectory()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Path.GetTempPath();
            }

            return Path.Combine(localAppData, "CalradiaAI", "Logs", "GameBridge");
        }

        public static GameBridgeLogger Create(Action<string> rglSink)
        {
            var pid = SafeGetProcessId();
            return new GameBridgeLogger(GetDefaultLogDirectory(), rglSink, () => DateTimeOffset.Now, pid);
        }

        internal GameBridgeLogger(
            string logDirectory,
            Action<string> rglSink,
            Func<DateTimeOffset> localNowProvider,
            int processId)
        {
            LogDirectory = logDirectory ?? string.Empty;
            _rglSink = rglSink ?? (_ => { });
            _localNowProvider = localNowProvider ?? (() => DateTimeOffset.Now);
            _processId = processId;

            InitializeLogFile();

            if (!_fileLoggingDisabled)
            {
                _writerThread = new Thread(WriterLoop)
                {
                    IsBackground = true,
                    Name = "CalradiaAI.GameBridge.Logger"
                };
                _writerThread.Start();
            }
        }

        public void Info(string message, string sessionId = null, string rglMessage = null)
        {
            Log(GameBridgeLogLevel.Info, message, sessionId, null, rglMessage);
        }

        public void Warn(string message, string sessionId = null, string rglMessage = null)
        {
            Log(GameBridgeLogLevel.Warn, message, sessionId, null, rglMessage);
        }

        public void Error(string message, Exception exception = null, string sessionId = null, string rglMessage = null)
        {
            Log(GameBridgeLogLevel.Error, message, sessionId, exception, rglMessage);
        }

        public void Debug(string message, string sessionId = null)
        {
            Log(GameBridgeLogLevel.Debug, message, sessionId, null, null);
        }

        public bool Flush(TimeSpan timeout)
        {
            if (_fileLoggingDisabled || _writerThread == null)
            {
                return true;
            }

            try
            {
                _signal.Set();
                return _drained.Wait(timeout);
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                if (_writerThread != null)
                {
                    _signal.Set();
                    _writerThread.Join(TimeSpan.FromSeconds(2));
                }
            }
            catch
            {
                // Shutdown must never throw into the game host.
            }

            CloseWriterSafe();

            try { _signal.Dispose(); } catch { }
            try { _drained.Dispose(); } catch { }
        }

        private void Log(
            GameBridgeLogLevel level,
            string message,
            string sessionId,
            Exception exception,
            string rglMessageOverride)
        {
            var safeMessage = SanitizeSingleLine(message);
            DateTimeOffset localNow;
            try
            {
                localNow = _localNowProvider();
            }
            catch
            {
                localNow = DateTimeOffset.Now;
            }

            if (level != GameBridgeLogLevel.Debug)
            {
                var rglLine = BuildRglLine(level, safeMessage, exception, rglMessageOverride);
                WriteRglSafe(rglLine);
            }

            if (_fileLoggingDisabled || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            var fileEntry = BuildFileEntry(localNow, level, sessionId, safeMessage, exception);
            EnqueueFileEntry(fileEntry);
        }

        private string BuildFileEntry(
            DateTimeOffset localNow,
            GameBridgeLogLevel level,
            string sessionId,
            string message,
            Exception exception)
        {
            var localStamp = localNow.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var utcStamp = localNow.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            var levelTag = FormatLevel(level);
            var sessionTag = string.IsNullOrWhiteSpace(sessionId) ? "-" : SanitizeSingleLine(sessionId);

            var sb = new StringBuilder(160);
            sb.Append('[').Append(localStamp).Append("] ");
            sb.Append("[UTC:").Append(utcStamp).Append("] ");
            sb.Append('[').Append(levelTag).Append("] ");
            sb.Append("[PID:").Append(_processId.ToString(CultureInfo.InvariantCulture)).Append("] ");
            sb.Append("[Session:").Append(sessionTag).Append("] ");
            sb.Append(message);

            if (exception != null)
            {
                sb.AppendLine();
                sb.Append("  Exception: ").Append(exception.GetType().FullName).Append(": ").Append(exception.Message);
                sb.AppendLine();
                sb.Append(exception.ToString());
            }

            return sb.ToString();
        }

        private static string BuildRglLine(
            GameBridgeLogLevel level,
            string message,
            Exception exception,
            string rglMessageOverride)
        {
            if (!string.IsNullOrWhiteSpace(rglMessageOverride))
            {
                return rglMessageOverride;
            }

            if (message.StartsWith(RglPrefix, StringComparison.Ordinal))
            {
                return message;
            }

            switch (level)
            {
                case GameBridgeLogLevel.Warn:
                    return RglPrefix + " [WARN] " + message;
                case GameBridgeLogLevel.Error:
                    return exception == null
                        ? RglPrefix + " [ERROR] " + message
                        : RglPrefix + " [ERROR] " + message + " (" + exception.GetType().Name + ": " + SanitizeSingleLine(exception.Message) + ")";
                default:
                    return RglPrefix + " " + message;
            }
        }

        private void EnqueueFileEntry(string entry)
        {
            if (Interlocked.Increment(ref _queuedCount) > MaxQueuedLines)
            {
                Interlocked.Decrement(ref _queuedCount);
                return;
            }

            _drained.Reset();
            _queue.Enqueue(entry);
            try
            {
                _signal.Set();
            }
            catch
            {
                // Ignore if already shutting down.
            }
        }

        private void InitializeLogFile()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(LogDirectory))
                {
                    throw new InvalidOperationException("Log dizini yolu boş.");
                }

                Directory.CreateDirectory(LogDirectory);

                var localDate = _localNowProvider().Date;
                var dateToken = localDate.ToString("dd-MM-yy", CultureInfo.InvariantCulture);
                var nextSequence = FindHighestSequenceForDate(LogDirectory, dateToken) + 1;

                for (var attempt = 0; attempt < MaxSequenceAttempts; attempt++)
                {
                    var sequence = nextSequence + attempt;
                    var fileName = FormattableString.Invariant($"gamebridge_{dateToken}-{sequence}.log");
                    var candidatePath = Path.Combine(LogDirectory, fileName);

                    try
                    {
                        var stream = new FileStream(
                            candidatePath,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.Read);

                        _writer = new StreamWriter(stream, Utf8NoBom)
                        {
                            AutoFlush = false
                        };
                        LogFilePath = candidatePath;
                        return;
                    }
                    catch (IOException) when (File.Exists(candidatePath))
                    {
                        // Another session created this sequence number concurrently; try the next sequence.
                    }
                }

                throw new IOException("Kullanılabilir log dosya sıra numarası bulunamadı.");
            }
            catch (Exception ex)
            {
                _fileLoggingDisabled = true;
                CloseWriterSafe();
                WriteRglSafe(RglPrefix + " [WARN] Özel log dosyası başlatılamadı (" + ex.GetType().Name + ": " + SanitizeSingleLine(ex.Message) + "). Yalnızca RGL loguna devam ediliyor.");
            }
        }

        private static int FindHighestSequenceForDate(string directory, string dateToken)
        {
            var pattern = new Regex(
                "^gamebridge_" + Regex.Escape(dateToken) + @"-(\d+)\.log$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            var highest = 0;
            try
            {
                foreach (var filePath in Directory.EnumerateFiles(directory, "gamebridge_" + dateToken + "-*.log"))
                {
                    var name = Path.GetFileName(filePath);
                    var match = pattern.Match(name);
                    if (match.Success &&
                        int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var num) &&
                        num > highest)
                    {
                        highest = num;
                    }
                }
            }
            catch
            {
                // CreateNew loop still guarantees we never overwrite existing files.
            }

            return highest;
        }

        private void WriterLoop()
        {
            while (true)
            {
                DrainQueue();

                if (Volatile.Read(ref _disposed) != 0 || _fileLoggingDisabled)
                {
                    DrainQueue();
                    break;
                }

                try
                {
                    _signal.WaitOne(250);
                }
                catch
                {
                    break;
                }
            }
        }

        private void DrainQueue()
        {
            var wroteAny = false;
            while (_queue.TryDequeue(out var line))
            {
                Interlocked.Decrement(ref _queuedCount);
                if (_fileLoggingDisabled || _writer == null)
                {
                    continue;
                }

                try
                {
                    _writer.WriteLine(line);
                    wroteAny = true;
                }
                catch (Exception ex)
                {
                    HandleWriteFailure(ex);
                }
            }

            if (wroteAny && !_fileLoggingDisabled && _writer != null)
            {
                try
                {
                    _writer.Flush();
                }
                catch (Exception ex)
                {
                    HandleWriteFailure(ex);
                }
            }

            if (_queue.IsEmpty)
            {
                try { _drained.Set(); } catch { }
            }
        }

        private void HandleWriteFailure(Exception ex)
        {
            _fileLoggingDisabled = true;
            CloseWriterSafe();

            // Report failure once directly to RGL; never re-enter logger methods.
            if (Interlocked.Exchange(ref _reportedWriteFailure, 1) == 0)
            {
                WriteRglSafe(RglPrefix + " [WARN] Özel log dosyasına yazma başarısız oldu (" + ex.GetType().Name + ": " + SanitizeSingleLine(ex.Message) + "). Dosya loglaması devre dışı bırakıldı.");
            }
        }

        private void CloseWriterSafe()
        {
            var writer = Interlocked.Exchange(ref _writer, null);
            if (writer == null)
            {
                return;
            }

            try { writer.Flush(); } catch { }
            try { writer.Dispose(); } catch { }
        }

        private void WriteRglSafe(string line)
        {
            try
            {
                _rglSink(line);
            }
            catch
            {
                // Never throw back into game code or re-enter logger.
            }
        }

        private static string FormatLevel(GameBridgeLogLevel level)
        {
            switch (level)
            {
                case GameBridgeLogLevel.Debug: return "DEBUG";
                case GameBridgeLogLevel.Info: return "INFO";
                case GameBridgeLogLevel.Warn: return "WARN";
                case GameBridgeLogLevel.Error: return "ERROR";
                default: return "INFO";
            }
        }

        private static string SanitizeSingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static int SafeGetProcessId()
        {
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    return process.Id;
                }
            }
            catch
            {
                return 0;
            }
        }
    }
}
