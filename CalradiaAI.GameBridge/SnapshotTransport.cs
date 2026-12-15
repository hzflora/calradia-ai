using System;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CalradiaAI.GameBridge
{
    internal enum SnapshotSendStatus
    {
        Success,
        Timeout,
        TransientFailure,
        Rejected
    }

    internal sealed class SnapshotSendResult
    {
        public SnapshotSendStatus Status { get; }
        public int? HttpStatusCode { get; }
        public string Detail { get; }
        public Exception Exception { get; }

        public SnapshotSendResult(
            SnapshotSendStatus status,
            int? httpStatusCode = null,
            string detail = null,
            Exception exception = null)
        {
            Status = status;
            HttpStatusCode = httpStatusCode;
            Detail = detail;
            Exception = exception;
        }
    }

    internal interface ISnapshotTransport : IDisposable
    {
        Uri Endpoint { get; }
        Task<SnapshotSendResult> SendAsync(string jsonPayload, CancellationToken cancellationToken);
    }

    internal sealed class LoopbackHttpSnapshotTransport : ISnapshotTransport
    {
        public const string DefaultEndpointUrl = "http://127.0.0.1:5187/api/snapshots";
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly HttpClient _httpClient;
        private readonly TimeSpan _requestTimeout;
        private int _disposed;

        public Uri Endpoint { get; }

        public LoopbackHttpSnapshotTransport(string endpointUrl = DefaultEndpointUrl, TimeSpan? requestTimeout = null)
        {
            if (string.IsNullOrWhiteSpace(endpointUrl) ||
                !Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
                (!string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Snapshot endpoint yalnızca yerel loopback (http://127.0.0.1 veya http://localhost) olabilir.", nameof(endpointUrl));
            }

            Endpoint = uri;
            _requestTimeout = requestTimeout ?? DefaultTimeout;
            if (_requestTimeout <= TimeSpan.Zero)
            {
                _requestTimeout = DefaultTimeout;
            }

            var handler = new HttpClientHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false
            };

            _httpClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        public async Task<SnapshotSendResult> SendAsync(string jsonPayload, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: "Transport kapatıldı.");
            }

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutCts.CancelAfter(_requestTimeout);

                try
                {
                    using (var content = new StringContent(jsonPayload, Utf8NoBom, "application/json"))
                    using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = content })
                    using (var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token).ConfigureAwait(false))
                    {
                        var code = (int)response.StatusCode;
                        if (response.IsSuccessStatusCode)
                        {
                            return new SnapshotSendResult(SnapshotSendStatus.Success, code, "OK");
                        }

                        var bodySnippet = await ReadSnippetSafeAsync(response).ConfigureAwait(false);
                        if (code >= 400 && code < 500 && code != 408 && code != 429)
                        {
                            return new SnapshotSendResult(
                                SnapshotSendStatus.Rejected,
                                code,
                                string.IsNullOrEmpty(bodySnippet)
                                    ? FormattableString.Invariant($"HTTP {code}")
                                    : FormattableString.Invariant($"HTTP {code}: {bodySnippet}"));
                        }

                        return new SnapshotSendResult(
                            SnapshotSendStatus.TransientFailure,
                            code,
                            string.IsNullOrEmpty(bodySnippet)
                                ? FormattableString.Invariant($"HTTP {code}")
                                : FormattableString.Invariant($"HTTP {code}: {bodySnippet}"));
                    }
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    return new SnapshotSendResult(
                        SnapshotSendStatus.Timeout,
                        detail: FormattableString.Invariant($"HTTP zaman aşımı ({_requestTimeout.TotalSeconds:0.#} sn)."),
                        exception: ex);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (HttpRequestException ex)
                {
                    var message = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                    return new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: message, exception: ex);
                }
                catch (Exception ex)
                {
                    return new SnapshotSendResult(SnapshotSendStatus.TransientFailure, detail: ex.Message, exception: ex);
                }
            }
        }

        private static async Task<string> ReadSnippetSafeAsync(HttpResponseMessage response)
        {
            try
            {
                if (response.Content == null)
                {
                    return string.Empty;
                }

                var raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return string.Empty;
                }

                var clean = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
                return clean.Length <= 180 ? clean : clean.Substring(0, 180) + "...";
            }
            catch
            {
                return string.Empty;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try { _httpClient.Dispose(); } catch { }
        }
    }
}
