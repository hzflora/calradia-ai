using System;
using System.Globalization;
using System.Text;
using System.Threading;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    internal sealed class SnapshotPublisherOptions
    {
        public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(1);
        public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(15);
        public TimeSpan ShutdownTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);
    }

    /// <summary>
    /// Single-slot (latest-snapshot-wins) background publisher with bounded retry backoff.
    /// Never performs HTTP or serialization work on Bannerlord's main thread.
    /// </summary>
    internal sealed class SnapshotPublisher : IDisposable
    {
        private readonly ISnapshotTransport _transport;
        private readonly GameBridgeLogger _logger;
        private readonly SnapshotPublisherOptions _options;
        private readonly Func<DateTimeOffset> _utcNowProvider;

        private readonly object _slotGate = new object();
        private readonly AutoResetEvent _workAvailable = new AutoResetEvent(false);
        private readonly CancellationTokenSource _shutdownCts = new CancellationTokenSource();
        private readonly Thread _workerThread;

        private CampaignSnapshot _pendingSnapshot;
        private long _replacedCount;
        private long _sentSuccessCount;
        private bool _firstSnapshotSent;
        private bool _backendUnavailable;
        private int _consecutiveFailures;
        private int _consecutiveRejections;
        private int _disposed;

        public long ReplacedSnapshotCount => Interlocked.Read(ref _replacedCount);
        public long SentSuccessCount => Interlocked.Read(ref _sentSuccessCount);

        public SnapshotPublisher(
            ISnapshotTransport transport,
            GameBridgeLogger logger,
            SnapshotPublisherOptions options = null,
            Func<DateTimeOffset> utcNowProvider = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _logger = logger;
            _options = options ?? new SnapshotPublisherOptions();
            _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

            _logger?.Info(FormattableString.Invariant(
                $"Snapshot publisher başlatıldı. Hedef={_transport.Endpoint}"));

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "CalradiaAI.GameBridge.Publisher"
            };
            _workerThread.Start();
        }

        /// <summary>
        /// Thread-safe, O(1), non-blocking enqueue using latest-snapshot-wins semantics (capacity 1).
        /// </summary>
        public bool Enqueue(CampaignSnapshot snapshot)
        {
            if (snapshot == null || Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            var replaced = false;
            lock (_slotGate)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return false;
                }

                if (_pendingSnapshot != null)
                {
                    replaced = true;
                }

                _pendingSnapshot = snapshot;
            }

            if (replaced)
            {
                Interlocked.Increment(ref _replacedCount);
            }

            try
            {
                _workAvailable.Set();
            }
            catch
            {
                // Ignore if shutting down concurrently.
            }

            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _shutdownCts.Cancel();
            }
            catch
            {
            }

            try
            {
                _workAvailable.Set();
            }
            catch
            {
            }

            try
            {
                _workerThread.Join(_options.ShutdownTimeout);
            }
            catch
            {
            }

            try { _transport.Dispose(); } catch { }
            try { _shutdownCts.Dispose(); } catch { }
            try { _workAvailable.Dispose(); } catch { }

            _logger?.Info("Snapshot publisher kapatıldı.");
        }

        private void WorkerLoop()
        {
            var token = _shutdownCts.Token;
            CampaignSnapshot retryCandidate = null;
            var nextAllowedAttemptUtc = DateTimeOffset.MinValue;

            while (!token.IsCancellationRequested)
            {
                var now = _utcNowProvider();
                if (now < nextAllowedAttemptUtc)
                {
                    var remaining = nextAllowedAttemptUtc - now;
                    WaitWithCancel(remaining, token);
                    continue;
                }

                var snapshot = TakeLatestPendingOrRetry(ref retryCandidate);
                if (snapshot == null)
                {
                    WaitForWorkOrCancel(token);
                    continue;
                }

                var validation = SnapshotValidator.Validate(snapshot, _utcNowProvider());
                if (!validation.IsValid)
                {
                    _logger?.Warn(
                        "Snapshot yerel doğrulamadan geçemedi, gönderilmedi: " + string.Join("; ", validation.Errors),
                        snapshot.SessionId);
                    continue;
                }

                string json;
                try
                {
                    json = CampaignSnapshotSerializer.Serialize(snapshot);
                }
                catch (Exception ex)
                {
                    _logger?.Error("Snapshot JSON serileştirme hatası.", ex, snapshot.SessionId);
                    continue;
                }

                var maxPayloadBytes = SnapshotConstants.GetMaxPayloadBytesForVersion(snapshot.SchemaVersion);
                var byteLength = Encoding.UTF8.GetByteCount(json);
                if (byteLength > maxPayloadBytes)
                {
                    _logger?.Warn(
                        FormattableString.Invariant(
                            $"Snapshot boyutu ({byteLength} bayt) v{snapshot.SchemaVersion} sınırını ({maxPayloadBytes} bayt) aşıyor; gönderilmedi."),
                        snapshot.SessionId);
                    continue;
                }

                SnapshotSendResult result;
                try
                {
                    result = _transport.SendAsync(json, token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    result = new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: ex.Message, exception: ex);
                }

                if (token.IsCancellationRequested)
                {
                    break;
                }

                HandleSendResult(snapshot, result, ref retryCandidate, ref nextAllowedAttemptUtc);
            }
        }

        private CampaignSnapshot TakeLatestPendingOrRetry(ref CampaignSnapshot retryCandidate)
        {
            lock (_slotGate)
            {
                if (_pendingSnapshot != null)
                {
                    var newest = _pendingSnapshot;
                    _pendingSnapshot = null;
                    // Drop older retry candidate in favor of the latest campaign snapshot.
                    retryCandidate = null;
                    return newest;
                }
            }

            if (retryCandidate != null)
            {
                var candidate = retryCandidate;
                retryCandidate = null;
                return candidate;
            }

            return null;
        }

        private void HandleSendResult(
            CampaignSnapshot snapshot,
            SnapshotSendResult result,
            ref CampaignSnapshot retryCandidate,
            ref DateTimeOffset nextAllowedAttemptUtc)
        {
            if (result.Status == SnapshotSendStatus.Success)
            {
                Interlocked.Increment(ref _sentSuccessCount);
                var wasUnavailable = _backendUnavailable;
                _backendUnavailable = false;
                _consecutiveFailures = 0;
                _consecutiveRejections = 0;
                nextAllowedAttemptUtc = DateTimeOffset.MinValue;

                if (!_firstSnapshotSent)
                {
                    _firstSnapshotSent = true;
                    _logger?.Info(
                        FormattableString.Invariant(
                            $"İlk canlı snapshot yerel Web API'ye başarıyla gönderildi (HTTP {result.HttpStatusCode ?? 200}, v{snapshot.SchemaVersion}, state={snapshot.GameState})."),
                        snapshot.SessionId);
                }
                else if (wasUnavailable)
                {
                    _logger?.Info(
                        FormattableString.Invariant(
                            $"Yerel Web backend bağlantısı yeniden kuruldu (HTTP {result.HttpStatusCode ?? 200})."),
                        snapshot.SessionId);
                }
                else
                {
                    var rosterSummary = snapshot.Roster == null
                        ? "-"
                        : FormattableString.Invariant(
                            $"{PartyRosterCaptureStatuses.ToWireString(snapshot.Roster.CaptureStatus)}:{snapshot.Roster.Entries.Count}/{snapshot.Roster.CapturedTotalCount}/{snapshot.Roster.CapturedWoundedCount}");

                    var prisonerSummary = snapshot.PrisonerRoster == null
                        ? "-"
                        : FormattableString.Invariant(
                            $"{PrisonerRosterCaptureStatuses.ToWireString(snapshot.PrisonerRoster.CaptureStatus)}:{snapshot.PrisonerRoster.Entries.Count}/{snapshot.PrisonerRoster.CapturedTotalCount}");

                    _logger?.Debug(
                        FormattableString.Invariant(
                            $"Snapshot gönderildi (HTTP {result.HttpStatusCode ?? 200}) | v{snapshot.SchemaVersion} | state={snapshot.GameState} | gold={snapshot.Gold?.ToString(CultureInfo.InvariantCulture) ?? "null"} | troops={snapshot.TroopCount?.ToString(CultureInfo.InvariantCulture) ?? "null"} | roster={rosterSummary} | prisoners={prisonerSummary}"),
                        snapshot.SessionId);
                }

                return;
            }

            if (result.Status == SnapshotSendStatus.Rejected)
            {
                // Do not retry a 4xx rejected payload endlessly; wait for the next fresh snapshot.
                // Log only the first rejection in a contiguous streak as WARN (RGL + file),
                // and keep subsequent rejections in the same streak as DEBUG (dedicated log only).
                _consecutiveRejections++;
                var detail = result.Detail ?? FormattableString.Invariant($"HTTP {result.HttpStatusCode?.ToString(CultureInfo.InvariantCulture) ?? "4xx"}");
                if (_consecutiveRejections == 1)
                {
                    _logger?.Warn(
                        FormattableString.Invariant($"Web API snapshot'ı reddetti ({detail}). Aynı hata serisindeki sonraki redler yalnızca özel loga DEBUG olarak yazılacak."),
                        snapshot.SessionId);
                }
                else
                {
                    _logger?.Debug(
                        FormattableString.Invariant($"Web API snapshot'ı yine reddetti (red #{_consecutiveRejections}, {detail})."),
                        snapshot.SessionId);
                }

                return;
            }

            // Transient failure or timeout: apply bounded exponential backoff and keep latest snapshot for retry.
            _consecutiveFailures++;
            var delay = ComputeBackoffDelay(_consecutiveFailures);
            nextAllowedAttemptUtc = _utcNowProvider().Add(delay);
            retryCandidate = snapshot;

            if (!_backendUnavailable)
            {
                _backendUnavailable = true;
                _logger?.Warn(
                    FormattableString.Invariant(
                        $"Yerel Web backend'e ulaşılamadı ({result.Detail ?? result.Status.ToString()}). Arka planda {delay.TotalSeconds:0.#} sn sonra yeniden denenecek; oyun etkilenmez."),
                    snapshot.SessionId);
            }
            else
            {
                _logger?.Debug(
                    FormattableString.Invariant(
                        $"Yeniden deneme başarısız (deneme #{_consecutiveFailures}, durum={result.Status}, detay={result.Detail ?? "-"}). Sonraki deneme {delay.TotalSeconds:0.#} sn sonra."),
                    snapshot.SessionId);
            }
        }

        private TimeSpan ComputeBackoffDelay(int failureCount)
        {
            var baseMs = Math.Max(10.0, _options.InitialRetryDelay.TotalMilliseconds);
            var maxMs = Math.Max(baseMs, _options.MaxRetryDelay.TotalMilliseconds);
            var shift = Math.Min(failureCount - 1, 10);
            var scaledMs = baseMs * (1 << shift);
            var clampedMs = Math.Min(scaledMs, maxMs);
            return TimeSpan.FromMilliseconds(clampedMs);
        }

        private void WaitForWorkOrCancel(CancellationToken token)
        {
            try
            {
                WaitHandle.WaitAny(new[] { _workAvailable, token.WaitHandle });
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static void WaitWithCancel(TimeSpan delay, CancellationToken token)
        {
            if (delay <= TimeSpan.Zero)
            {
                return;
            }

            try
            {
                var ms = (int)Math.Min(delay.TotalMilliseconds, int.MaxValue);
                if (ms > 0)
                {
                    token.WaitHandle.WaitOne(ms);
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
