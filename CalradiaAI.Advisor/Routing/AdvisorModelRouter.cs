using System.Diagnostics;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;

namespace CalradiaAI.Advisor.Routing;

public sealed record AdvisorModelRoutingOptions
{
    public AdvisorRoutingMode RoutingMode { get; init; } = AdvisorRoutingMode.Auto;
    public Gemma26BOptions GemmaOptions { get; init; } = new();
    public GeminiFlashLiteOptions FlashLiteOptions { get; init; } = new();
    public ModelRateLimitBudget GemmaBudget { get; init; } = ModelRateLimitBudget.CreateDefaultGemma26BBudget();
    public ModelRateLimitBudget FlashLiteBudget { get; init; } = ModelRateLimitBudget.CreateDefaultFlashLiteBudget();
    public bool AllowFallback { get; init; } = true;
    public bool UseMinimalThinkingOnSimpleGemmaFallback { get; init; } = true;
}

/// <summary>
/// Production dual-model advisor router for CalradiaAI.
/// Routes deterministically between:
/// - Primary strategic advisor: Gemma 4 26B A4B (<c>gemma-4-26b-a4b-it</c>)
/// - Fast advisor: Gemini 3.5 Flash-Lite (<c>gemini-3.5-flash-lite</c>)
///
/// Key guarantees:
/// - Zero LLM calls for routing decisions (<see cref="AdvisorIntentClassifier"/> is purely deterministic).
/// - Single shared session-partitioned multi-turn history across model switches.
/// - Strictly bounded single alternate-model fallback ONLY on explicit retryable capacity errors
///   (HTTP 429 / 503 or local TPM/RPM headroom gate). Never falls back on 400/401/403/404/timeout/cancel.
/// - Never routes or falls back to dormant legacy <see cref="GeminiHeliumAdvisor"/>.
/// - Never sends two concurrent generation requests for one user turn.
/// </summary>
public sealed class AdvisorModelRouter : IMultiModelAdvisorProvider, IDisposable
{
    private const int MaxHistoryTurns = 4;

    private readonly IModelInvocationProvider _gemmaProvider;
    private readonly IModelInvocationProvider _flashLiteProvider;
    private readonly AdvisorUsageTracker _usageTracker;
    private readonly AdvisorModelRoutingOptions _options;
    private readonly HttpClient? _ownedHttpClient;
    private readonly bool _ownsTracker;

    private readonly object _stateLock = new();
    private readonly List<AdvisorConversationTurn> _history = new();
    private string? _activeSessionPartitionKey;
    private AdvisorIntentClassification? _lastTurnIntent;
    private volatile AdvisorRoutingMode _routingMode;

    public AdvisorModelRouter(
        AdvisorModelRoutingOptions? options = null,
        GeminiGenerateContentClient? sharedClient = null,
        AdvisorUsageTracker? usageTracker = null)
    {
        _options = options ?? new AdvisorModelRoutingOptions();
        _routingMode = _options.RoutingMode;
        var client = sharedClient ?? new GeminiGenerateContentClient();
        _gemmaProvider = new Gemma26BAdvisor(_options.GemmaOptions, client);
        _flashLiteProvider = new GeminiFlashLiteAdvisor(_options.FlashLiteOptions, client);

        _usageTracker = usageTracker ?? new AdvisorUsageTracker();
        _ownsTracker = usageTracker is null;
        RegisterModelsWithTracker();
    }

    public AdvisorModelRouter(
        AdvisorModelRoutingOptions? options,
        HttpMessageHandler httpMessageHandler,
        Func<string?>? apiKeyReader = null,
        AdvisorUsageTracker? usageTracker = null)
    {
        ArgumentNullException.ThrowIfNull(httpMessageHandler);
        _options = options ?? new AdvisorModelRoutingOptions();
        _routingMode = _options.RoutingMode;
        _ownedHttpClient = new HttpClient(httpMessageHandler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        var client = new GeminiGenerateContentClient(_ownedHttpClient, apiKeyReader);
        _gemmaProvider = new Gemma26BAdvisor(_options.GemmaOptions, client);
        _flashLiteProvider = new GeminiFlashLiteAdvisor(_options.FlashLiteOptions, client);

        _usageTracker = usageTracker ?? new AdvisorUsageTracker();
        _ownsTracker = usageTracker is null;
        RegisterModelsWithTracker();
    }

    public AdvisorModelRouter(
        IModelInvocationProvider gemmaProvider,
        IModelInvocationProvider flashLiteProvider,
        AdvisorModelRoutingOptions? options = null,
        AdvisorUsageTracker? usageTracker = null)
    {
        _gemmaProvider = gemmaProvider ?? throw new ArgumentNullException(nameof(gemmaProvider));
        _flashLiteProvider = flashLiteProvider ?? throw new ArgumentNullException(nameof(flashLiteProvider));
        _options = options ?? new AdvisorModelRoutingOptions();
        _routingMode = _options.RoutingMode;

        _usageTracker = usageTracker ?? new AdvisorUsageTracker();
        _ownsTracker = usageTracker is null;
        RegisterModelsWithTracker();
    }

    public AdvisorRoutingMode RoutingMode
    {
        get => _routingMode;
        set => _routingMode = value;
    }

    public string RoutingModeLabelTr => AdvisorRoutingModes.ToDisplayLabelTr(_routingMode);

    public string ActiveModelsSummaryTr => _routingMode switch
    {
        AdvisorRoutingMode.Gemma26BOnly => $"{_gemmaProvider.DisplayLabelTr} (Tek Model)",
        AdvisorRoutingMode.FlashLiteOnly => $"{_flashLiteProvider.DisplayLabelTr} (Tek Model)",
        _ => $"{_gemmaProvider.DisplayLabelTr} + {_flashLiteProvider.DisplayLabelTr}"
    };

    public string ProviderDisplayName => ActiveModelsSummaryTr;

    public string ModelName => _routingMode switch
    {
        AdvisorRoutingMode.Gemma26BOnly => _gemmaProvider.ModelId,
        AdvisorRoutingMode.FlashLiteOnly => _flashLiteProvider.ModelId,
        _ => $"{_gemmaProvider.ModelId} + {_flashLiteProvider.ModelId}"
    };

    /// <summary>
    /// Validates both production providers locally without performing any remote network call.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _gemmaProvider.CheckAsync(cancellationToken).ConfigureAwait(false);
        await _flashLiteProvider.CheckAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        CancellationToken cancellationToken = default)
    {
        var result = await AskDetailedAsync(question, screenshot, context, interactionId: null, cancellationToken).ConfigureAwait(false);
        return result.Answer;
    }

    public async Task<AdvisorExecutionResult> AskDetailedAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        string? interactionId = null,
        CancellationToken cancellationToken = default)
    {
        var trimmed = question?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Soru boş olamaz.", nameof(question));
        }

        var hasScreenshot = screenshot is { Length: > 0 };
        var promptResult = AdvisorPromptBuilder.Build(context, hasScreenshot);

        List<AdvisorConversationTurn> historySnapshot;
        AdvisorIntentClassification? previousIntent;
        lock (_stateLock)
        {
            if (!string.Equals(_activeSessionPartitionKey, promptResult.SessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Clear();
                _lastTurnIntent = null;
                _activeSessionPartitionKey = promptResult.SessionPartitionKey;
            }

            historySnapshot = new List<AdvisorConversationTurn>(_history);
            previousIntent = _lastTurnIntent;
        }

        var classification = AdvisorIntentClassifier.Classify(
            trimmed,
            context,
            previousIntent,
            hasScreenshot);

        var mode = _routingMode;
        var (primary, alternate, routingReason, primaryIsStrategic) = SelectRoute(mode, classification, hasScreenshot);

        // Attempt 1: Selected primary provider.
        try
        {
            var primaryResult = await InvokeWithBudgetAsync(
                provider: primary,
                systemPrompt: promptResult.SystemPrompt,
                historySnapshot: historySnapshot,
                currentQuestion: trimmed,
                screenshot: screenshot,
                thinkingOverride: null,
                maxOutputTokensOverride: null,
                isFallbackInvocation: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            CommitTurnToHistory(promptResult.SessionPartitionKey, trimmed, primaryResult, classification);

            return new AdvisorExecutionResult(
                Answer: primaryResult.AnswerText,
                ModelId: primaryResult.ModelId,
                ModelDisplayLabelTr: primary.DisplayLabelTr,
                UsedFallback: false,
                FallbackFromModelId: null,
                InitialFailureReason: null,
                ThinkingLevel: primaryResult.ThinkingLevel,
                FinishReason: primaryResult.FinishReason,
                IsTruncatedByMaxTokens: primaryResult.IsTruncatedByMaxTokens,
                ElapsedMilliseconds: primaryResult.ElapsedMilliseconds,
                Usage: primaryResult.Usage,
                IntentClassification: classification,
                RoutingReason: routingReason);
        }
        catch (AdvisorProviderException ex) when (CanFallback(ex, alternate))
        {
            // Strictly bounded single alternate-model fallback ONLY on explicit retryable capacity errors (429 / 503 / local TPM/RPM gate).
            // Never loops and never falls back to dormant legacy Gemini Helium.
            var fallbackThinkingOverride = ResolveFallbackThinkingOverride(
                alternateProvider: alternate!,
                primaryWasStrategic: primaryIsStrategic,
                classification: classification);

            var fallbackResult = await InvokeWithBudgetAsync(
                provider: alternate!,
                systemPrompt: promptResult.SystemPrompt,
                historySnapshot: historySnapshot,
                currentQuestion: trimmed,
                screenshot: screenshot,
                thinkingOverride: fallbackThinkingOverride,
                maxOutputTokensOverride: null,
                isFallbackInvocation: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            CommitTurnToHistory(promptResult.SessionPartitionKey, trimmed, fallbackResult, classification);

            return new AdvisorExecutionResult(
                Answer: fallbackResult.AnswerText,
                ModelId: fallbackResult.ModelId,
                ModelDisplayLabelTr: alternate!.FallbackDisplayLabelTr,
                UsedFallback: true,
                FallbackFromModelId: primary.ModelId,
                InitialFailureReason: ex.StatusCode.HasValue ? $"HTTP {(int)ex.StatusCode.Value}" : "CapacityLimit",
                ThinkingLevel: fallbackResult.ThinkingLevel,
                FinishReason: fallbackResult.FinishReason,
                IsTruncatedByMaxTokens: fallbackResult.IsTruncatedByMaxTokens,
                ElapsedMilliseconds: fallbackResult.ElapsedMilliseconds,
                Usage: fallbackResult.Usage,
                IntentClassification: classification,
                RoutingReason: $"{routingReason} -> Bounded capacity fallback to {alternate.ModelId}.");
        }
    }

    public AdvisorUsageReport GetUsageReport() => _usageTracker.GetReport();

    public void ClearHistory()
    {
        lock (_stateLock)
        {
            _history.Clear();
            _activeSessionPartitionKey = null;
            _lastTurnIntent = null;
        }
    }

    public void Dispose()
    {
        _ownedHttpClient?.Dispose();

        if (_ownsTracker)
        {
            _usageTracker.Dispose();
        }
    }

    private (IModelInvocationProvider Primary, IModelInvocationProvider? Alternate, string RoutingReason, bool PrimaryIsStrategic)
        SelectRoute(AdvisorRoutingMode mode, AdvisorIntentClassification classification, bool hasScreenshot)
    {
        if (mode == AdvisorRoutingMode.Gemma26BOnly)
        {
            return (
                _gemmaProvider,
                _options.AllowFallback ? _flashLiteProvider : null,
                "Manual override: Gemma26BOnly.",
                true);
        }

        if (mode == AdvisorRoutingMode.FlashLiteOnly)
        {
            return (
                _flashLiteProvider,
                _options.AllowFallback ? _gemmaProvider : null,
                "Manual override: FlashLiteOnly.",
                false);
        }

        var useStrategic = AdvisorIntentClassifier.ShouldRouteToStrategicModel(classification, hasScreenshot);
        return useStrategic
            ? (_gemmaProvider, _options.AllowFallback ? _flashLiteProvider : null, classification.RoutingReason, true)
            : (_flashLiteProvider, _options.AllowFallback ? _gemmaProvider : null, classification.RoutingReason, false);
    }

    private bool CanFallback(AdvisorProviderException ex, IModelInvocationProvider? alternate)
    {
        if (!_options.AllowFallback || alternate is null)
        {
            return false;
        }

        // Strict boundary: ONLY retryable capacity/rate-limit errors (HTTP 429, HTTP 503, or local RPM/TPM gate).
        return ex.IsRetryableCapacityError;
    }

    private string? ResolveFallbackThinkingOverride(
        IModelInvocationProvider alternateProvider,
        bool primaryWasStrategic,
        AdvisorIntentClassification classification)
    {
        // When Flash-Lite falls back to Gemma 4 26B for a simple query, use MINIMAL thinking to keep latency and TPM low.
        if (!primaryWasStrategic &&
            _options.UseMinimalThinkingOnSimpleGemmaFallback &&
            string.Equals(alternateProvider.ModelId, _gemmaProvider.ModelId, StringComparison.OrdinalIgnoreCase) &&
            classification.ConversationComplexity == AdvisorConversationComplexity.Low)
        {
            return Gemma26BOptions.FallbackSimpleThinkingLevel;
        }

        return null;
    }

    private async Task<ModelInvocationResult> InvokeWithBudgetAsync(
        IModelInvocationProvider provider,
        string systemPrompt,
        IReadOnlyList<AdvisorConversationTurn> historySnapshot,
        string currentQuestion,
        byte[]? screenshot,
        string? thinkingOverride,
        int? maxOutputTokensOverride,
        bool isFallbackInvocation,
        CancellationToken cancellationToken)
    {
        var maxOutputTokens = maxOutputTokensOverride ??
                              (string.Equals(provider.ModelId, _gemmaProvider.ModelId, StringComparison.OrdinalIgnoreCase)
                                  ? _options.GemmaOptions.MaxOutputTokens
                                  : _options.FlashLiteOptions.MaxOutputTokens);

        var estimatedTokens = AdvisorUsageTracker.EstimateRequestTokens(
            systemPrompt,
            historySnapshot,
            currentQuestion,
            screenshot is { Length: > 0 },
            maxOutputTokens);

        var sw = Stopwatch.StartNew();
        using var permit = await _usageTracker.AcquirePermitAsync(
            provider.ModelId,
            provider.DisplayLabelTr,
            estimatedTokens,
            cancellationToken).ConfigureAwait(false);

        try
        {
            var request = new ModelInvocationRequest(
                SystemPrompt: systemPrompt,
                History: historySnapshot,
                CurrentQuestion: currentQuestion,
                Screenshot: screenshot,
                ThinkingLevelOverride: thinkingOverride,
                MaxOutputTokensOverride: maxOutputTokensOverride);

            var result = await provider.GenerateAsync(request, cancellationToken).ConfigureAwait(false);
            sw.Stop();

            _usageTracker.RecordSuccess(
                provider.ModelId,
                provider.DisplayLabelTr,
                result.Usage,
                estimatedTokens,
                result.ElapsedMilliseconds > 0 ? result.ElapsedMilliseconds : sw.ElapsedMilliseconds,
                isFallbackInvocation);

            return result;
        }
        catch (AdvisorProviderException ex)
        {
            sw.Stop();
            _usageTracker.RecordFailure(
                provider.ModelId,
                provider.DisplayLabelTr,
                ex.StatusCode.HasValue ? (int)ex.StatusCode.Value : null,
                sw.ElapsedMilliseconds,
                isFallbackInvocation);
            throw;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            _usageTracker.RecordFailure(
                provider.ModelId,
                provider.DisplayLabelTr,
                httpStatusCode: null,
                sw.ElapsedMilliseconds,
                isFallbackInvocation);
            throw;
        }
    }

    private void CommitTurnToHistory(
        string sessionPartitionKey,
        string userQuestion,
        ModelInvocationResult result,
        AdvisorIntentClassification classification)
    {
        lock (_stateLock)
        {
            if (!string.Equals(_activeSessionPartitionKey, sessionPartitionKey, StringComparison.Ordinal))
            {
                _history.Clear();
                _activeSessionPartitionKey = sessionPartitionKey;
            }

            _history.Add(new AdvisorConversationTurn("user", userQuestion));
            _history.Add(new AdvisorConversationTurn(
                "model",
                string.IsNullOrEmpty(result.RawUserText) ? result.AnswerText : result.RawUserText,
                FunctionCalls: result.FunctionCalls.Count > 0 ? result.FunctionCalls : null));

            while (_history.Count > MaxHistoryTurns * 2)
            {
                _history.RemoveRange(0, 2);
            }

            _lastTurnIntent = classification;
        }
    }

    private void RegisterModelsWithTracker()
    {
        _usageTracker.RegisterModel(_gemmaProvider.ModelId, _gemmaProvider.DisplayLabelTr, _options.GemmaBudget);
        _usageTracker.RegisterModel(_flashLiteProvider.ModelId, _flashLiteProvider.DisplayLabelTr, _options.FlashLiteBudget);
    }
}
