using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;

namespace CalradiaAI.Advisor.Providers;

public sealed record Gemma26BOptions
{
    public const string DefaultModelId = "gemma-4-26b-a4b-it";
    public const string DefaultMinimalThinkingLevel = "MINIMAL";
    public const string DefaultStrategicThinkingLevel = "HIGH";
    public const string FallbackSimpleThinkingLevel = "MINIMAL";
    public const int DefaultTimeoutSeconds = 120;
    public const int DefaultMaxOutputTokens = 2048;

    public string ModelId { get; init; } = DefaultModelId;
    public string ThinkingLevel { get; init; } = DefaultMinimalThinkingLevel;
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;
    public int MaxOutputTokens { get; init; } = DefaultMaxOutputTokens;
}

/// <summary>
/// Primary strategic advisor provider backed by Google-hosted Gemma 4 26B A4B IT
/// (<c>gemma-4-26b-a4b-it</c>) over the Gemini Developer API <c>generateContent</c> endpoint.
/// Supports <c>HIGH</c> (reasoning enabled, strategic default) and <c>MINIMAL</c> (reasoning disabled).
/// </summary>
public sealed class Gemma26BAdvisor : IAdvisorProvider, IModelInvocationProvider
{
    public const string DefaultModelId = Gemma26BOptions.DefaultModelId;
    public const string LabelTr = "Gemma 4 26B";
    public const string FallbackLabelTr = "Gemma 4 26B (Yedek)";

    private static readonly HashSet<string> AllowedGemmaThinkingLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "HIGH",
        "MINIMAL"
    };

    private readonly Gemma26BOptions _options;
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

    public Gemma26BAdvisor(Gemma26BOptions? options = null, GeminiGenerateContentClient? client = null)
    {
        _options = options ?? new Gemma26BOptions();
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
            ? Gemma26BOptions.DefaultMinimalThinkingLevel
            : thinkingLevel.Trim();

        if (!AllowedGemmaThinkingLevels.Contains(trimmed))
        {
            throw new AdvisorProviderException(
                "Geçersiz Gemma düşünme seviyesi. Gemma 4 26B için izin verilen değerler: HIGH, MINIMAL.",
                DefaultModelId);
        }

        return trimmed.ToUpperInvariant();
    }
}
