using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;

namespace CalradiaAI.Services;

public sealed class OllamaAdvisor
{
    private static readonly Uri LocalEndpoint = new("http://127.0.0.1:11434");
    private static readonly HttpClient LocalHttp = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private readonly HttpClient _http;
    private readonly LocalSettings _config;
    private readonly List<object> _history = [];
    private string? _activeSessionPartitionKey;

    public const string LengthTruncationNoticeTr =
        "[Not: Yanıt çıktı uzunluk sınırına ulaştığı için kesildi.]";

    internal int HistoryTurnCount => _history.Count / 2;
    internal string? ActiveSessionPartitionKey => _activeSessionPartitionKey;
    internal string? LastDoneReason { get; private set; }
    internal bool LastResponseWasTruncatedByLength { get; private set; }

    public OllamaAdvisor(LocalSettings config) : this(config, LocalHttp) { }

    internal OllamaAdvisor(LocalSettings config, HttpClient http)
    {
        _config = config;
        _http = http;
    }

    public void ClearHistory()
    {
        _history.Clear();
        _activeSessionPartitionKey = null;
    }

    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        EnsureLocalEndpoint();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        try { await CheckModelAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Ollama model listesi 8 saniye içinde alınamadı.");
        }
    }

    private async Task CheckModelAsync(CancellationToken token)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(LocalEndpoint, "/api/tags")), token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama model listesi alınamadı (HTTP {(int)response.StatusCode}).");
        using var doc = await ReadJsonAsync(response, token).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Ollama model listesi okunamadı.");
        if (!models.EnumerateArray().Any(model => model.TryGetProperty("name", out var name) &&
                string.Equals(name.GetString(), _config.OllamaModel, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ollama'da '{_config.OllamaModel}' bulunamadı. 'ollama pull {_config.OllamaModel}' çalıştır.");
    }

    public Task<string> AskAsync(string question, byte[]? screenshot, CancellationToken cancellationToken = default) =>
        AskAsync(question, screenshot, context: null, cancellationToken);

    public async Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        CancellationToken cancellationToken = default)
    {
        EnsureLocalEndpoint();
        LastDoneReason = null;
        LastResponseWasTruncatedByLength = false;
        var seconds = Math.Clamp(_config.OllamaTimeoutSeconds, 1, 300);
        var maxOutputTokens = Math.Clamp(_config.OllamaMaxOutputTokens, 16, 4096);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        var token = deadline.Token;
        try
        {
            await CheckModelAsync(token).ConfigureAwait(false);

            var prompt = AdvisorPromptBuilder.Build(context, hasScreenshot: screenshot is not null);

            // Isolate conversation history across campaign sessions and context-mode transitions
            // so stale or cross-campaign facts can never leak into a new session or generic fallback.
            if (_activeSessionPartitionKey is not null &&
                !string.Equals(_activeSessionPartitionKey, prompt.SessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Clear();
            }
            _activeSessionPartitionKey = prompt.SessionPartitionKey;

            var messages = new List<object> { new { role = "system", content = prompt.SystemPrompt } };
            messages.AddRange(_history);
            messages.Add(screenshot is null
                ? new { role = "user", content = question }
                : (object)new { role = "user", content = question, images = new[] { Convert.ToBase64String(screenshot) } });

            var body = new
            {
                model = _config.OllamaModel,
                messages,
                stream = false,
                think = false,
                keep_alive = _config.OllamaKeepAlive,
                options = new { temperature = _config.OllamaTemperature, num_predict = maxOutputTokens }
            };
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(LocalEndpoint, "/api/chat"))
                { Content = JsonContent.Create(body) };
            using var response = await SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Ollama isteği başarısız (HTTP {(int)response.StatusCode}). Modeli ve Ollama'yı kontrol et.");
            using var doc = await ReadJsonAsync(response, token).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("message", out var message) ||
                !message.TryGetProperty("content", out var content) ||
                string.IsNullOrWhiteSpace(content.GetString()))
                throw new InvalidDataException("Ollama boş yanıt döndürdü.");

            var text = content.GetString()!.Trim();
            string? doneReason = null;
            if (doc.RootElement.TryGetProperty("done_reason", out var doneReasonProp) &&
                doneReasonProp.ValueKind == JsonValueKind.String)
            {
                doneReason = doneReasonProp.GetString();
            }

            LastDoneReason = doneReason;
            LastResponseWasTruncatedByLength = string.Equals(doneReason, "length", StringComparison.OrdinalIgnoreCase);

            var finalAnswer = LastResponseWasTruncatedByLength
                ? $"{text}\n\n{LengthTruncationNoticeTr}"
                : text;

            token.ThrowIfCancellationRequested();
            _history.Add(new { role = "user", content = question });
            _history.Add(new { role = "assistant", content = text });
            if (_history.Count > 8) _history.RemoveRange(0, 2);
            return finalAnswer;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new TimeoutException($"Ollama {seconds} saniye içinde yanıt veremedi.", ex);
            throw new InvalidOperationException("Ollama yanıtı okunamadı. Tekrar dene.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using (request)
        {
            try { return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false); }
            catch (HttpRequestException ex)
            {
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Yerel Ollama'ya bağlanılamadı. Ollama'yı başlatıp tekrar dene.", ex);
            }
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Ollama yanıtı okunamadı.", ex);
        }
    }

    private void EnsureLocalEndpoint()
    {
        if (!string.Equals(_config.OllamaUrl?.TrimEnd('/'), LocalEndpoint.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
            throw new InvalidDataException("OllamaUrl yalnızca http://127.0.0.1:11434 olabilir.");
    }
}
