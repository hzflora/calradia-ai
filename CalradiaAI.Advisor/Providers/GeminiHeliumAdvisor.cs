using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;

namespace CalradiaAI.Advisor.Providers;

internal sealed record GeminiUsageMetadata(
    int? PromptTokenCount,
    int? CandidatesTokenCount,
    int? ThoughtsTokenCount,
    int? TotalTokenCount);

/// <summary>
/// Google Gemini Developer API advisor provider targeting Gemini Helium (`gemini-helium`).
/// Uses fixed HTTPS endpoint `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`,
/// authenticates exclusively via the `x-goog-api-key` header read from `GEMINI_API_KEY`,
/// disables automatic redirects, performs zero automatic retries, and never calls the remote API during startup checks.
/// </summary>
public sealed class GeminiHeliumAdvisor : IAdvisorProvider
{
    public const string ApiKeyEnvironmentVariable = "GEMINI_API_KEY";
    public const string DefaultModelId = GeminiAdvisorOptions.DefaultModelId;
    public const string DefaultThinkingLevel = GeminiAdvisorOptions.DefaultThinkingLevel;
    public const int DefaultTimeoutSeconds = GeminiAdvisorOptions.DefaultTimeoutSeconds;
    public const int DefaultMaxOutputTokens = GeminiAdvisorOptions.DefaultMaxOutputTokens;

    public const string MaxTokensTruncationNoticeTr =
        "[Not: Yanıt çıktı uzunluk sınırına ulaştığı için kesildi.]";

    internal const string ApiHost = "generativelanguage.googleapis.com";
    internal const string ApiKeyHeaderName = "x-goog-api-key";
    internal static bool DefaultAllowsAutoRedirect => false;

    private static readonly HashSet<string> AllowedThinkingLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "MINIMAL",
        "LOW",
        "MEDIUM",
        "HIGH",
        "XHIGH"
    };

    private static readonly Regex ValidModelIdRegex = new(
        "^[A-Za-z0-9._-]{1,128}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly GeminiAdvisorOptions _options;
    private readonly HttpClient _http;
    private readonly Func<string?> _apiKeyProvider;
    private readonly object _stateLock = new();
    private readonly List<ConversationTurn> _history = [];
    private string? _activeSessionPartitionKey;

    private sealed record ConversationTurn(string Role, string Text);

    public string ProviderDisplayName => "Gemini Helium";
    public string ModelName => NormalizeModelIdOrDefault(_options.ModelId);

    internal int HistoryTurnCount
    {
        get { lock (_stateLock) return _history.Count / 2; }
    }

    internal string? ActiveSessionPartitionKey
    {
        get { lock (_stateLock) return _activeSessionPartitionKey; }
    }

    internal string? LastFinishReason { get; private set; }
    internal bool LastResponseWasTruncatedByMaxTokens { get; private set; }
    internal GeminiUsageMetadata? LastUsageMetadata { get; private set; }

    public GeminiHeliumAdvisor(GeminiAdvisorOptions? options = null)
        : this(options ?? new GeminiAdvisorOptions(), SharedHttp, () => Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable))
    {
    }

    internal GeminiHeliumAdvisor(
        GeminiAdvisorOptions options,
        HttpClient http,
        Func<string?>? apiKeyProvider = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _apiKeyProvider = apiKeyProvider ?? (() => Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable));
    }

    public void ClearHistory()
    {
        lock (_stateLock)
        {
            _history.Clear();
            _activeSessionPartitionKey = null;
        }
    }

    /// <summary>
    /// Validates local API key presence and Gemini settings without sending any network request
    /// (preserves free-tier daily quota during startup and setup checks).
    /// </summary>
    public Task CheckAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = ValidateApiKey();
        _ = ValidateModelId(_options.ModelId);
        _ = ValidateThinkingLevel(_options.ThinkingLevel);
        return Task.CompletedTask;
    }

    public Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        CancellationToken cancellationToken = default) =>
        AskAsync(question, screenshot, context: null, cancellationToken);

    public async Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var apiKey = ValidateApiKey();
        var modelId = ValidateModelId(_options.ModelId);
        var thinkingLevel = ValidateThinkingLevel(_options.ThinkingLevel);
        var timeoutSeconds = Math.Clamp(_options.TimeoutSeconds, 1, 600);
        var maxOutputTokens = Math.Clamp(_options.MaxOutputTokens, 16, 65536);

        LastFinishReason = null;
        LastResponseWasTruncatedByMaxTokens = false;
        LastUsageMetadata = null;

        var hasScreenshot = screenshot is { Length: > 0 };
        var prompt = AdvisorPromptBuilder.Build(context, hasScreenshot: hasScreenshot);

        ConversationTurn[] historySnapshot;
        lock (_stateLock)
        {
            // Isolate conversation history across campaign sessions and context-mode transitions
            // so stale or cross-campaign facts can never leak into a new session or generic fallback.
            if (_activeSessionPartitionKey is not null &&
                !string.Equals(_activeSessionPartitionKey, prompt.SessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Clear();
            }
            _activeSessionPartitionKey = prompt.SessionPartitionKey;
            historySnapshot = _history.ToArray();
        }

        var endpoint = BuildGenerateContentUri(modelId);
        var payloadJson = BuildRequestJson(
            prompt.SystemPrompt,
            historySnapshot,
            question,
            hasScreenshot ? screenshot : null,
            maxOutputTokens,
            thinkingLevel);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var token = deadline.Token;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation(ApiKeyHeaderName, apiKey);

            // Never retry automatically: free-tier RPD quota is strictly limited.
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpStatusException(response.StatusCode, modelId);
            }

            using var doc = await ReadJsonAsync(response, token).ConfigureAwait(false);
            var parsed = ParseGenerateContentResponse(doc.RootElement);

            LastFinishReason = parsed.FinishReason;
            LastResponseWasTruncatedByMaxTokens = parsed.IsTruncatedByMaxTokens;
            LastUsageMetadata = parsed.UsageMetadata;

            var finalAnswer = parsed.IsTruncatedByMaxTokens
                ? $"{parsed.UserText}\n\n{MaxTokensTruncationNoticeTr}"
                : parsed.UserText;

            token.ThrowIfCancellationRequested();

            lock (_stateLock)
            {
                if (string.Equals(_activeSessionPartitionKey, prompt.SessionPartitionKey, StringComparison.Ordinal))
                {
                    _history.Add(new ConversationTurn("user", question));
                    _history.Add(new ConversationTurn("model", parsed.UserText));
                    if (_history.Count > 8)
                    {
                        _history.RemoveRange(0, 2);
                    }
                }
            }

            return finalAnswer;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"Gemini {timeoutSeconds} saniye içinde yanıt veremedi.", ex);
        }
        catch (HttpRequestException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"Gemini {timeoutSeconds} saniye içinde yanıt veremedi.", ex);
            }
            throw new InvalidOperationException(
                "Gemini API'ye bağlanılamadı. İnternet bağlantını kontrol edip tekrar dene.");
        }
        catch (IOException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"Gemini {timeoutSeconds} saniye içinde yanıt veremedi.", ex);
            }
            throw new InvalidOperationException("Gemini yanıtı okunamadı. Tekrar dene.");
        }
    }

    internal static Uri BuildGenerateContentUri(string modelId)
    {
        var validated = ValidateModelId(modelId);
        return new Uri($"https://{ApiHost}/v1beta/models/{validated}:generateContent", UriKind.Absolute);
    }

    internal static string ValidateModelId(string? modelId)
    {
        var trimmed = modelId?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || !ValidModelIdRegex.IsMatch(trimmed))
        {
            throw new InvalidOperationException(
                $"Geçersiz GeminiModel ayarı. Yalnızca geçerli bir model kimliği (ör. '{DefaultModelId}') kullanılmalıdır.");
        }

        return trimmed;
    }

    internal static string ValidateThinkingLevel(string? thinkingLevel)
    {
        var trimmed = string.IsNullOrWhiteSpace(thinkingLevel)
            ? DefaultThinkingLevel
            : thinkingLevel.Trim();

        if (!AllowedThinkingLevels.Contains(trimmed))
        {
            throw new InvalidOperationException(
                "Geçersiz GeminiThinkingLevel ayarı. İzin verilen değerler: MINIMAL, LOW, MEDIUM, HIGH, XHIGH.");
        }

        return trimmed.ToUpperInvariant();
    }

    private string ValidateApiKey()
    {
        var raw = _apiKeyProvider();
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new InvalidOperationException(
                $"GEMINI_API_KEY ortam değişkeni tanımlı değil. Windows ortam değişkenlerine {ApiKeyEnvironmentVariable} ekleyip uygulamayı yeniden başlat.");
        }

        return trimmed;
    }

    private static string NormalizeModelIdOrDefault(string? modelId)
    {
        var trimmed = modelId?.Trim();
        return string.IsNullOrEmpty(trimmed) ? DefaultModelId : trimmed;
    }

    private static string BuildRequestJson(
        string systemPrompt,
        IReadOnlyList<ConversationTurn> history,
        string currentQuestion,
        byte[]? screenshot,
        int maxOutputTokens,
        string thinkingLevel)
    {
        var contents = new List<object>(history.Count + 1);
        foreach (var turn in history)
        {
            contents.Add(new
            {
                role = turn.Role,
                parts = new object[]
                {
                    new { text = turn.Text }
                }
            });
        }

        var currentParts = new List<object>(screenshot is null ? 1 : 2)
        {
            new { text = currentQuestion }
        };

        if (screenshot is { Length: > 0 })
        {
            currentParts.Add(new
            {
                inlineData = new
                {
                    mimeType = "image/jpeg",
                    data = Convert.ToBase64String(screenshot)
                }
            });
        }

        contents.Add(new
        {
            role = "user",
            parts = currentParts
        });

        var payload = new
        {
            systemInstruction = new
            {
                parts = new object[]
                {
                    new { text = systemPrompt }
                }
            },
            contents,
            generationConfig = new
            {
                maxOutputTokens,
                thinkingConfig = new
                {
                    thinkingLevel
                }
            }
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static InvalidOperationException CreateHttpStatusException(HttpStatusCode statusCode, string modelId)
    {
        var code = (int)statusCode;
        var message = code switch
        {
            400 => "Gemini isteği geçersiz (HTTP 400). Model ayarlarını ve isteği kontrol et.",
            401 => "Gemini API anahtarı geçersiz veya yetkisiz (HTTP 401). GEMINI_API_KEY ortam değişkenini kontrol et.",
            403 => "Gemini API erişim veya model izni reddedildi (HTTP 403). API anahtarı yetkilerini ve model erişimini kontrol et.",
            404 => $"Gemini modeli bulunamadı veya kullanılamıyor (HTTP 404). Ayarlardaki GeminiModel değerini ('{modelId}') kontrol et.",
            429 => "Gemini API istek sınırı veya ücretsiz kota dolmuş olabilir (HTTP 429). Google AI Studio Rate Limits / Usage sayfasını kontrol et.",
            >= 500 and <= 599 => $"Gemini servisinde geçici bir hata oluştu (HTTP {code}). Kısa süre sonra tekrar dene.",
            _ => $"Gemini isteği başarısız oldu (HTTP {code})."
        };

        return new InvalidOperationException(message);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Gemini yanıtı geçerli JSON olarak okunamadı.");
        }
    }

    private sealed record ParsedGeminiResponse(
        string UserText,
        string? FinishReason,
        bool IsTruncatedByMaxTokens,
        GeminiUsageMetadata? UsageMetadata);

    private static ParsedGeminiResponse ParseGenerateContentResponse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Gemini yanıt biçimi beklenenden farklı.");
        }

        var usage = ParseUsageMetadata(root);

        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            var blockReason = TryGetPromptBlockReason(root);
            if (!string.IsNullOrWhiteSpace(blockReason))
            {
                throw new InvalidDataException($"Gemini isteği güvenlik filtresi nedeniyle yanıtlayamadı ({blockReason}).");
            }

            throw new InvalidDataException("Gemini boş yanıt döndürdü (aday yanıt yok).");
        }

        var firstCandidate = candidates[0];
        if (firstCandidate.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Gemini aday yanıtı okunamadı.");
        }

        string? finishReason = null;
        if (firstCandidate.TryGetProperty("finishReason", out var finishProp) &&
            finishProp.ValueKind == JsonValueKind.String)
        {
            finishReason = finishProp.GetString();
        }

        var isTruncated = string.Equals(finishReason, "MAX_TOKENS", StringComparison.OrdinalIgnoreCase);

        var textSegments = new List<string>();
        var sawThoughtPart = false;

        if (firstCandidate.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.Object &&
            content.TryGetProperty("parts", out var parts) &&
            parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                // Ignore internal reasoning/thought parts — never display or speak them.
                if (part.TryGetProperty("thought", out var thoughtProp) &&
                    thoughtProp.ValueKind == JsonValueKind.True)
                {
                    sawThoughtPart = true;
                    continue;
                }

                if (part.TryGetProperty("text", out var textProp) &&
                    textProp.ValueKind == JsonValueKind.String)
                {
                    var segment = textProp.GetString();
                    if (!string.IsNullOrEmpty(segment))
                    {
                        textSegments.Add(segment);
                    }
                }
            }
        }

        var userText = string.Concat(textSegments).Trim();
        if (userText.Length == 0)
        {
            if (IsBlockFinishReason(finishReason))
            {
                throw new InvalidDataException($"Gemini yanıtı güvenlik veya içerik ilkesi nedeniyle engellendi ({finishReason}).");
            }

            if (sawThoughtPart)
            {
                throw new InvalidDataException("Gemini kullanıcıya dönük metin yanıtı üretmedi.");
            }

            throw new InvalidDataException("Gemini boş metin yanıtı döndürdü.");
        }

        return new ParsedGeminiResponse(userText, finishReason, isTruncated, usage);
    }

    private static GeminiUsageMetadata? ParseUsageMetadata(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new GeminiUsageMetadata(
            TryGetInt(usage, "promptTokenCount"),
            TryGetInt(usage, "candidatesTokenCount"),
            TryGetInt(usage, "thoughtsTokenCount"),
            TryGetInt(usage, "totalTokenCount"));
    }

    private static int? TryGetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val)
            ? val
            : null;

    private static string? TryGetPromptBlockReason(JsonElement root)
    {
        if (root.TryGetProperty("promptFeedback", out var feedback) &&
            feedback.ValueKind == JsonValueKind.Object &&
            feedback.TryGetProperty("blockReason", out var reason) &&
            reason.ValueKind == JsonValueKind.String)
        {
            return reason.GetString();
        }

        return null;
    }

    private static bool IsBlockFinishReason(string? finishReason) =>
        !string.IsNullOrWhiteSpace(finishReason) &&
        (string.Equals(finishReason, "SAFETY", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(finishReason, "RECITATION", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(finishReason, "BLOCKLIST", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(finishReason, "PROHIBITED_CONTENT", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(finishReason, "SPII", StringComparison.OrdinalIgnoreCase));
}
