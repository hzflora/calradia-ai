using System.Net.Http;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Serialization;

namespace CalradiaAI.Services;

public sealed record AdvisorContextFetchResult(
    bool Succeeded,
    bool WebUnreachable,
    AdvisorContextEnvelope? Envelope,
    string? FailureReason);

/// <summary>
/// Loopback-only HTTP client for retrieving validated advisor context from CalradiaAI.Web.
/// Fixed strictly to http://127.0.0.1:5187/api/advisor/context with proxy and redirects disabled.
/// Never throws on missing Web server or invalid payload; returns a structured fallback result
/// while always propagating caller cancellation.
/// </summary>
public sealed class AdvisorContextClient
{
    public static readonly Uri FixedContextEndpoint = new(AdvisorContextConstants.LoopbackContextEndpoint);
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(2500);

    private static readonly SocketsHttpHandler DefaultHandler = new()
    {
        UseProxy = false,
        AllowAutoRedirect = false
    };

    private static readonly HttpClient SharedLoopbackHttp = new(DefaultHandler)
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    internal static bool DefaultUsesProxy => DefaultHandler.UseProxy;
    internal static bool DefaultAllowsAutoRedirect => DefaultHandler.AllowAutoRedirect;

    public AdvisorContextClient()
        : this(SharedLoopbackHttp, DefaultTimeout)
    {
    }

    internal AdvisorContextClient(HttpClient http, TimeSpan? timeoutOverride = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        var requested = timeoutOverride ?? DefaultTimeout;
        _timeout = requested <= TimeSpan.Zero
            ? DefaultTimeout
            : (requested > TimeSpan.FromSeconds(15) ? TimeSpan.FromSeconds(15) : requested);
    }

    public async Task<AdvisorContextFetchResult> TryGetContextAsync(
        string question,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var trimmed = question?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return new AdvisorContextFetchResult(false, WebUnreachable: false, Envelope: null, FailureReason: "EmptyQuestion");
        }

        if (trimmed.Length > AdvisorContextConstants.MaxQuestionLength)
        {
            trimmed = trimmed[..AdvisorContextConstants.MaxQuestionLength];
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var token = deadline.Token;

        try
        {
            var payload = AdvisorJsonSerializer.SerializeRequest(new AdvisorContextRequest(trimmed));
            using var request = new HttpRequestMessage(HttpMethod.Post, FixedContextEndpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new AdvisorContextFetchResult(
                    Succeeded: false,
                    WebUnreachable: true,
                    Envelope: null,
                    FailureReason: $"HttpStatus{(int)response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            var envelope = AdvisorJsonSerializer.DeserializeEnvelope(json);

            if (envelope is null ||
                envelope.ContractVersion != AdvisorContextConstants.ContractVersion ||
                envelope.Campaign is null ||
                envelope.ArmyAnalysis is null ||
                envelope.Heroes is null ||
                envelope.Prisoners is null ||
                envelope.GameData is null)
            {
                return new AdvisorContextFetchResult(
                    Succeeded: false,
                    WebUnreachable: true,
                    Envelope: null,
                    FailureReason: "InvalidEnvelope");
            }

            return new AdvisorContextFetchResult(
                Succeeded: true,
                WebUnreachable: false,
                Envelope: envelope,
                FailureReason: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new AdvisorContextFetchResult(
                Succeeded: false,
                WebUnreachable: true,
                Envelope: null,
                FailureReason: "Timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException)
        {
            return new AdvisorContextFetchResult(
                Succeeded: false,
                WebUnreachable: true,
                Envelope: null,
                FailureReason: ex.GetType().Name);
        }
    }
}
