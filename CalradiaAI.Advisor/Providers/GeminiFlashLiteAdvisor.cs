using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;

namespace CalradiaAI.Advisor.Providers;

public sealed record GeminiFlashLiteOptions
{
    public const string DefaultModelId = "gemini-3.5-flash-lite";
    public const string DefaultFastThinkingLevel = "MINIMAL";
    public const int DefaultTimeoutSeconds = 60;
    public const int DefaultMaxOutputTokens = 1024;

    public string ModelId { get; init; } = DefaultModelId;
    public string ThinkingLevel { get; init; } = DefaultFastThinkingLevel;
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;
    public int MaxOutputTokens { get; init; } = DefaultMaxOutputTokens;
}

/// <summary>
/// Fast low-latency advisor provider backed by Google Gemini 3.5 Flash-Lite
/// (<c>gemini-3.5-flash-lite</c>) over the Gemini Developer API <c>generateContent</c> endpoint.
/// Uses <c>MINIMAL</c> thinking by default for direct factual and gameplay-mechanic questions.
/// </summary>
public sealed class GeminiFlashLiteAdvisor : IAdvisorProvider, IModelInvocationProvider
{
    public const string DefaultModelId = GeminiFlashLiteOptions.DefaultModelId;
    public const string LabelTr = "Flash-Lite";
    public const string FallbackLabelTr = "Flash-Lite (Yedek)";

    private static readonly HashSet<string> AllowedThinkingLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "MINIMAL",
        "LOW",
        "MEDIUM",
        "HIGH"
    };

    private readonly GeminiFlashLiteOptions _options;
    private readonly GeminiGenerateContentClient _client;
    private readonly object _historyLock = new();
    private readonly List<AdvisorConversationTurn> _history = [];
    private string? _activePartitionKey;

    public string ProviderDisplayName => LabelTr;
    public string ModelName => ModelId;
    public string ModelId => string.IsNullOrWhiteSpace(_options.ModelId) ? DefaultModelId : _options.ModelId.Trim();
    public string DisplayLabelTr => LabelTr;
    public string FallbackDisplayLabelTr => FallbackLabelTr;
    public string DefaultThinkingLevel => ValidateThinkingLevel(_options.ThinkingLevel);

    public GeminiFlashLiteAdvisor(GeminiFlashLiteOptions? options = null, GeminiGenerateContentClient? client = null)
    {
        _options = options ?? new GeminiFlashLiteOptions();
        _client = client ?? new GeminiGenerateContentClient();
    }

    public Task CheckAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = _client.ValidateApiKey();
        _ = GeminiGenerateContentClient.ValidateModelId(ModelId, DefaultModelId);
        _ = ValidateThinkingLevel(_options.ThinkingLevel);
        return Task.CompletedTask;
    }

    public Task<ModelInvocationResult> GenerateAsync(
        ModelInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var thinking = ValidateThinkingLevel(request.ThinkingLevelOverride ?? _options.ThinkingLevel);
        var maxTokens = request.MaxOutputTokensOverride ?? _options.MaxOutputTokens;
        return _client.GenerateContentAsync(
            ModelId,
            thinking,
            maxTokens,
            _options.TimeoutSeconds,
            request,
            cancellationToken);
    }

    public async Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        CancellationToken cancellationToken = default)
    {
        var prompt = AdvisorPromptBuilder.Build(context, hasScreenshot: screenshot is { Length: > 0 });
        AdvisorConversationTurn[] historySnapshot;
        lock (_historyLock)
        {
            if (_activePartitionKey is not null &&
                !string.Equals(_activePartitionKey, prompt.SessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Clear();
            }
            _activePartitionKey = prompt.SessionPartitionKey;
            historySnapshot = _history.ToArray();
        }

        var result = await GenerateAsync(
            new ModelInvocationRequest(
                SystemPrompt: prompt.SystemPrompt,
                History: historySnapshot,
                CurrentQuestion: question,
                Screenshot: screenshot),
            cancellationToken).ConfigureAwait(false);

        lock (_historyLock)
        {
            if (string.Equals(_activePartitionKey, prompt.SessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Add(new AdvisorConversationTurn("user", question));
                _history.Add(new AdvisorConversationTurn("model", result.RawUserText, result.FunctionCalls));
                if (_history.Count > 8)
                {
                    _history.RemoveRange(0, 2);
                }
            }
        }

        return result.AnswerText;
    }

    public void ClearHistory()
    {
        lock (_historyLock)
        {
            _history.Clear();
            _activePartitionKey = null;
        }
    }

    public static string ValidateThinkingLevel(string? thinkingLevel)
    {
        var trimmed = string.IsNullOrWhiteSpace(thinkingLevel)
            ? GeminiFlashLiteOptions.DefaultFastThinkingLevel
            : thinkingLevel.Trim();

        if (!AllowedThinkingLevels.Contains(trimmed))
        {
            throw new AdvisorProviderException(
                "Geçersiz Flash-Lite düşünme seviyesi. İzin verilen değerler: MINIMAL, LOW, MEDIUM, HIGH.",
                DefaultModelId);
        }

        return trimmed.ToUpperInvariant();
    }
}
