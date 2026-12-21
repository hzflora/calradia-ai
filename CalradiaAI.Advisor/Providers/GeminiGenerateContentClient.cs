using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CalradiaAI.Advisor.Providers;

/// <summary>
/// Shared, zero-external-dependency HTTP transport and response parser for Google's Gemini Developer API
/// <c>POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent</c>.
/// Used by both <see cref="Gemma26BAdvisor"/> (<c>gemma-4-26b-a4b-it</c>) and
/// <see cref="GeminiFlashLiteAdvisor"/> (<c>gemini-3.5-flash-lite</c>).
///
/// Security &amp; reliability invariants:
/// - Reads <c>GEMINI_API_KEY</c> strictly from the process environment via <c>x-goog-api-key</c> header.
/// - Disables automatic redirects (<c>AllowAutoRedirect = false</c>).
/// - Zero hidden automatic retries (retry/fallback is strictly bounded in <see cref="Routing.AdvisorModelRouter"/>).
/// - Filters internal reasoning parts (<c>thought: true</c>) so model thoughts are never displayed or logged.
/// - Preserves structured <c>functionCall</c> / <c>functionResponse</c> parts and parses nullable <c>usageMetadata</c>.
/// </summary>
public sealed class GeminiGenerateContentClient
{
    public const string ApiKeyEnvironmentVariable = "GEMINI_API_KEY";
    public const string ApiHost = "generativelanguage.googleapis.com";
    public const string ApiKeyHeaderName = "x-goog-api-key";

    public const string MaxTokensTruncationNoticeTr =
        "[Not: Yanıt çıktı uzunluk sınırına ulaştığı için kesildi.]";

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

    private readonly HttpClient _http;
    private readonly Func<string?> _apiKeyProvider;

    public GeminiGenerateContentClient()
        : this(SharedHttp, () => WindowsCredentialApiKeyStore.Default.GetApiKey())
    {
    }

    public GeminiGenerateContentClient(HttpClient http, Func<string?>? apiKeyProvider = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _apiKeyProvider = apiKeyProvider ?? (() => WindowsCredentialApiKeyStore.Default.GetApiKey());
    }

    public GeminiGenerateContentClient(Func<string?> apiKeyProvider)
        : this(SharedHttp, apiKeyProvider)
    {
    }

    public string ValidateApiKey()
    {
        var raw = _apiKeyProvider();
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new AdvisorProviderException(
                $"Gemini API anahtarı yapılandırılmamış. F10 panelindeki 'Ayar' düğmesinden anahtarını güvenli biçimde kaydet (veya geliştirici ortamında {ApiKeyEnvironmentVariable} tanımla).",
                modelId: "none",
                statusCode: null,
                isRetryableCapacityError: false);
        }

        return trimmed;
    }

    public static string ValidateModelId(string? modelId, string exampleModelId)
    {
        var trimmed = modelId?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || !ValidModelIdRegex.IsMatch(trimmed))
        {
            throw new AdvisorProviderException(
                $"Geçersiz model kimliği. Yalnızca geçerli bir model kimliği (ör. '{exampleModelId}') kullanılmalıdır.",
                modelId: trimmed,
                statusCode: null,
                isRetryableCapacityError: false);
        }

        return trimmed;
    }

    public static Uri BuildGenerateContentUri(string modelId)
    {
        var validated = ValidateModelId(modelId, "gemma-4-26b-a4b-it");
        return new Uri($"https://{ApiHost}/v1beta/models/{validated}:generateContent", UriKind.Absolute);
    }

    public async Task<ModelInvocationResult> GenerateContentAsync(
        string modelId,
        string thinkingLevel,
        int maxOutputTokens,
        int timeoutSeconds,
        ModelInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var apiKey = ValidateApiKey();
        var validatedModel = ValidateModelId(modelId, modelId);
        var clampedMaxTokens = Math.Clamp(maxOutputTokens, 16, 65536);
        var clampedTimeout = Math.Clamp(timeoutSeconds, 1, 600);

        var endpoint = BuildGenerateContentUri(validatedModel);
        var payloadJson = BuildRequestJson(
            request.SystemPrompt,
            request.History,
            request.CurrentQuestion,
            request.Screenshot,
            clampedMaxTokens,
            thinkingLevel,
            request.ToolDeclarations);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(clampedTimeout));
        var token = deadline.Token;
        var watch = Stopwatch.StartNew();

        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            httpRequest.Headers.TryAddWithoutValidation(ApiKeyHeaderName, apiKey);

            using var response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpStatusException(response.StatusCode, validatedModel);
            }

            using var doc = await ReadJsonAsync(response, token).ConfigureAwait(false);
            var parsed = ParseGenerateContentResponse(doc.RootElement, validatedModel);
            watch.Stop();

            var finalAnswer = parsed.IsTruncatedByMaxTokens
                ? $"{parsed.UserText}\n\n{MaxTokensTruncationNoticeTr}"
                : parsed.UserText;

            token.ThrowIfCancellationRequested();

            return new ModelInvocationResult(
                AnswerText: finalAnswer,
                RawUserText: parsed.UserText,
                ModelId: validatedModel,
                ThinkingLevel: thinkingLevel,
                FinishReason: parsed.FinishReason,
                IsTruncatedByMaxTokens: parsed.IsTruncatedByMaxTokens,
                Usage: parsed.Usage,
                FunctionCalls: parsed.FunctionCalls,
                ElapsedMilliseconds: watch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"Model ({validatedModel}) {clampedTimeout} saniye içinde yanıt veremedi.", ex);
        }
        catch (AdvisorProviderException)
        {
            throw;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"Model ({validatedModel}) {clampedTimeout} saniye içinde yanıt veremedi.", ex);
            }

            throw new AdvisorProviderException(
                "Google Gemini API'ye bağlanılamadı. İnternet bağlantını kontrol edip tekrar dene.",
                validatedModel,
                statusCode: null,
                isRetryableCapacityError: false,
                innerException: ex);
        }
        catch (IOException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"Model ({validatedModel}) {clampedTimeout} saniye içinde yanıt veremedi.", ex);
            }

            throw new AdvisorProviderException(
                "Model yanıtı okunamadı. Tekrar dene.",
                validatedModel,
                statusCode: null,
                isRetryableCapacityError: false,
                innerException: ex);
        }
    }

    public static string BuildRequestJson(
        string systemPrompt,
        IReadOnlyList<AdvisorConversationTurn> history,
        string currentQuestion,
        byte[]? screenshot,
        int maxOutputTokens,
        string thinkingLevel,
        IReadOnlyList<JsonElement>? toolDeclarations = null)
    {
        var contents = new List<object>((history?.Count ?? 0) + 1);

        if (history is not null)
        {
            foreach (var turn in history)
            {
                var role = string.Equals(turn.Role, "model", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? "model"
                    : "user";

                var parts = new List<object>();
                if (!string.IsNullOrEmpty(turn.Text))
                {
                    parts.Add(new { text = turn.Text });
                }

                if (turn.FunctionCalls is { Count: > 0 })
                {
                    foreach (var fc in turn.FunctionCalls)
                    {
                        parts.Add(new
                        {
                            functionCall = new
                            {
                                name = fc.Name,
                                args = ParseJsonObjectOrEmpty(fc.ArgumentsJson)
                            }
                        });
                    }
                }

                if (turn.FunctionResponses is { Count: > 0 })
                {
                    foreach (var fr in turn.FunctionResponses)
                    {
                        parts.Add(new
                        {
                            functionResponse = new
                            {
                                name = fr.Name,
                                response = ParseJsonObjectOrEmpty(fr.ResponseJson)
                            }
                        });
                    }
                }

                if (parts.Count > 0)
                {
                    contents.Add(new { role, parts });
                }
            }
        }

        // Prevent duplicating the latest user message if the caller already appended it at the tail of history.
        var lastTurnIsSameUserQuestion =
            history is { Count: > 0 } &&
            string.Equals(history[^1].Role, "user", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(history[^1].Text?.Trim(), currentQuestion?.Trim(), StringComparison.Ordinal) &&
            screenshot is not { Length: > 0 };

        if (!lastTurnIsSameUserQuestion)
        {
            var currentParts = new List<object>(screenshot is { Length: > 0 } ? 2 : 1)
            {
                new { text = currentQuestion ?? string.Empty }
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

            contents.Add(new { role = "user", parts = currentParts });
        }

        var payload = new Dictionary<string, object>
        {
            ["systemInstruction"] = new
            {
                parts = new object[]
                {
                    new { text = systemPrompt }
                }
            },
            ["contents"] = contents,
            ["generationConfig"] = new
            {
                maxOutputTokens,
                thinkingConfig = new
                {
                    thinkingLevel
                }
            }
        };

        if (toolDeclarations is { Count: > 0 })
        {
            payload["tools"] = toolDeclarations;
        }

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static JsonElement ParseJsonObjectOrEmpty(string? rawJson)
    {
        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
            }
        }

        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    private static AdvisorProviderException CreateHttpStatusException(HttpStatusCode statusCode, string modelId)
    {
        var code = (int)statusCode;
        var isRetryableCapacity = code is 429 or 503;

        var message = code switch
        {
            400 => $"API isteği geçersiz (HTTP 400 · {modelId}). Model ayarlarını ve isteği kontrol et.",
            401 => "Gemini API anahtarı geçersiz veya yetkisiz (HTTP 401). GEMINI_API_KEY ortam değişkenini kontrol et.",
            403 => $"Gemini API erişim veya model izni reddedildi (HTTP 403 · {modelId}). API anahtarı yetkilerini kontrol et.",
            404 => $"Model bulunamadı veya kullanılamıyor (HTTP 404 · {modelId}).",
            429 => $"Model istek veya token sınırı doldu (HTTP 429 · {modelId}). Google AI Studio kullanım sınırlarını kontrol et.",
            503 => $"Model servisi geçici olarak yoğun veya erişilemiyor (HTTP 503 · {modelId}).",
            >= 500 and <= 599 => $"Google API servisinde geçici hata oluştu (HTTP {code} · {modelId}). Kısa süre sonra tekrar dene.",
            _ => $"Model isteği başarısız oldu (HTTP {code} · {modelId})."
        };

        return new AdvisorProviderException(message, modelId, statusCode, isRetryableCapacity);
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
            throw new InvalidDataException("API yanıtı geçerli JSON olarak okunamadı.");
        }
    }

    private sealed record ParsedResponse(
        string UserText,
        string? FinishReason,
        bool IsTruncatedByMaxTokens,
        AdvisorUsageMetadata? Usage,
        IReadOnlyList<AdvisorFunctionCall> FunctionCalls);

    internal static (string UserText, string? FinishReason, bool IsTruncatedByMaxTokens, AdvisorUsageMetadata? Usage, IReadOnlyList<AdvisorFunctionCall> FunctionCalls)
        ParseResponseForTesting(JsonElement root, string modelId)
    {
        var p = ParseGenerateContentResponse(root, modelId);
        return (p.UserText, p.FinishReason, p.IsTruncatedByMaxTokens, p.Usage, p.FunctionCalls);
    }

    private static ParsedResponse ParseGenerateContentResponse(JsonElement root, string modelId)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"API yanıt biçimi beklenenden farklı ({modelId}).");
        }

        var usage = ParseUsageMetadata(root);

        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            var blockReason = TryGetPromptBlockReason(root);
            if (!string.IsNullOrWhiteSpace(blockReason))
            {
                throw new InvalidDataException($"İstek güvenlik filtresi nedeniyle yanıtlanamadı ({blockReason}).");
            }

            throw new InvalidDataException("Model boş yanıt döndürdü (aday yanıt yok).");
        }

        var firstCandidate = candidates[0];
        if (firstCandidate.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Model aday yanıtı okunamadı.");
        }

        string? finishReason = null;
        if (firstCandidate.TryGetProperty("finishReason", out var finishProp) &&
            finishProp.ValueKind == JsonValueKind.String)
        {
            finishReason = finishProp.GetString();
        }

        var isTruncated = string.Equals(finishReason, "MAX_TOKENS", StringComparison.OrdinalIgnoreCase);

        var textSegments = new List<string>();
        var functionCalls = new List<AdvisorFunctionCall>();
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

                // Never expose internal reasoning / thought content to user or logs.
                if (part.TryGetProperty("thought", out var thoughtProp) &&
                    thoughtProp.ValueKind == JsonValueKind.True)
                {
                    sawThoughtPart = true;
                    continue;
                }

                if (part.TryGetProperty("functionCall", out var fcProp) &&
                    fcProp.ValueKind == JsonValueKind.Object &&
                    fcProp.TryGetProperty("name", out var fnNameProp) &&
                    fnNameProp.ValueKind == JsonValueKind.String)
                {
                    var fnName = fnNameProp.GetString() ?? string.Empty;
                    var argsJson = fcProp.TryGetProperty("args", out var argsProp)
                        ? argsProp.GetRawText()
                        : "{}";
                    if (!string.IsNullOrWhiteSpace(fnName))
                    {
                        functionCalls.Add(new AdvisorFunctionCall(fnName, argsJson));
                    }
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
        if (userText.Length == 0 && functionCalls.Count == 0)
        {
            if (IsBlockFinishReason(finishReason))
            {
                throw new InvalidDataException($"Yanıt güvenlik veya içerik ilkesi nedeniyle engellendi ({finishReason}).");
            }

            if (sawThoughtPart)
            {
                throw new InvalidDataException("Model kullanıcıya dönük metin yanıtı üretmedi.");
            }

            throw new InvalidDataException("Model boş metin yanıtı döndürdü.");
        }

        return new ParsedResponse(userText, finishReason, isTruncated, usage, Array.AsReadOnly(functionCalls.ToArray()));
    }

    private static AdvisorUsageMetadata? ParseUsageMetadata(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Preserve null for missing fields (never coerce unknown token counts to 0).
        return new AdvisorUsageMetadata(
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
