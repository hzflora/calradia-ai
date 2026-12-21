using System.Net;
using System.Text.Json;
using CalradiaAI.Advisor.Models;

namespace CalradiaAI.Advisor.Providers;

public enum AdvisorRoutingMode
{
    Auto = 0,
    Gemma26BOnly = 1,
    FlashLiteOnly = 2
}

public static class AdvisorRoutingModes
{
    public const string Auto = "Auto";
    public const string Gemma26BOnly = "Gemma26BOnly";
    public const string FlashLiteOnly = "FlashLiteOnly";

    public static AdvisorRoutingMode ParseOrDefault(string? raw, AdvisorRoutingMode fallback = AdvisorRoutingMode.Auto)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, Auto, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Otomatik", StringComparison.OrdinalIgnoreCase))
        {
            return AdvisorRoutingMode.Auto;
        }

        if (string.Equals(trimmed, Gemma26BOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Gemma 4 26B", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Gemma26B", StringComparison.OrdinalIgnoreCase))
        {
            return AdvisorRoutingMode.Gemma26BOnly;
        }

        if (string.Equals(trimmed, FlashLiteOnly, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Flash-Lite", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "FlashLite", StringComparison.OrdinalIgnoreCase))
        {
            return AdvisorRoutingMode.FlashLiteOnly;
        }

        return fallback;
    }

    public static string ToDisplayLabelTr(AdvisorRoutingMode mode) => mode switch
    {
        AdvisorRoutingMode.Gemma26BOnly => "Gemma 4 26B",
        AdvisorRoutingMode.FlashLiteOnly => "Flash-Lite",
        _ => "Otomatik"
    };
}

public sealed record AdvisorUsageMetadata(
    int? PromptTokenCount,
    int? CandidatesTokenCount,
    int? ThoughtsTokenCount,
    int? TotalTokenCount);

public sealed record AdvisorFunctionCall(
    string Name,
    string ArgumentsJson);

public sealed record AdvisorFunctionResponse(
    string Name,
    string ResponseJson);

/// <summary>
/// Represents a single turn in the shared multi-model conversation history mapped to
/// Gemini Developer API <c>contents</c> roles (<c>user</c> / <c>model</c>).
/// Optionally preserves structured function-call / function-response metadata so multi-turn
/// conversations across Gemma 4 26B and Gemini 3.5 Flash-Lite never lose tool context.
/// </summary>
public sealed record AdvisorConversationTurn(
    string Role,
    string Text,
    IReadOnlyList<AdvisorFunctionCall>? FunctionCalls = null,
    IReadOnlyList<AdvisorFunctionResponse>? FunctionResponses = null);

public sealed record ModelInvocationRequest(
    string SystemPrompt,
    IReadOnlyList<AdvisorConversationTurn> History,
    string CurrentQuestion,
    byte[]? Screenshot = null,
    string? ThinkingLevelOverride = null,
    int? MaxOutputTokensOverride = null,
    IReadOnlyList<JsonElement>? ToolDeclarations = null);

public sealed record ModelInvocationResult(
    string AnswerText,
    string RawUserText,
    string ModelId,
    string ThinkingLevel,
    string? FinishReason,
    bool IsTruncatedByMaxTokens,
    AdvisorUsageMetadata? Usage,
    IReadOnlyList<AdvisorFunctionCall> FunctionCalls,
    long ElapsedMilliseconds);

/// <summary>
/// Typed exception thrown by <see cref="GeminiGenerateContentClient"/> so the bounded fallback
/// router can distinguish retryable capacity failures (HTTP 429 / 503) from non-retryable auth,
/// bad-request, model-not-found, or malformed-response errors.
/// </summary>
public sealed class AdvisorProviderException : InvalidOperationException
{
    public HttpStatusCode? StatusCode { get; }
    public string ModelId { get; }
    public bool IsRetryableCapacityError { get; }

    public AdvisorProviderException(
        string message,
        string modelId,
        HttpStatusCode? statusCode = null,
        bool isRetryableCapacityError = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ModelId = modelId;
        StatusCode = statusCode;
        IsRetryableCapacityError = isRetryableCapacityError;
    }
}

public enum AdvisorIntentType
{
    Unknown = 0,
    StaticGameFact = 1,
    GameMechanic = 2,
    TroopUpgrade = 3,
    LiveCampaignFact = 4,
    ArmyAnalysis = 5,
    SettlementStatus = 6,
    SiegeFeasibility = 7,
    TacticalRecommendation = 8,
    MultiEntityAnalysis = 9,
    FollowUp = 10,
    KingdomWarDecision = 11,
    PartyUpgradeAvailability = 12,
    PrisonerRecruitment = 13,
    BattleTacticalAnalysis = 14
}

public enum GemmaThinkingPolicy
{
    AutoMinimalDefault = 0,
    AlwaysMinimal = 1,
    AlwaysHigh = 2
}

public enum AdvisorConversationComplexity
{
    Low = 0,
    Medium = 1,
    High = 2
}

public sealed record AdvisorIntentClassification(
    AdvisorIntentType IntentType,
    bool RequiresStaticGameData,
    bool RequiresLiveCampaignData,
    bool RequiresMultiSourceReasoning,
    bool ContainsMultipleEntities,
    bool ContainsAmbiguousEntities,
    bool RequiresStrategicRecommendation,
    AdvisorConversationComplexity ConversationComplexity,
    double ClassificationConfidence,
    string RoutingReason,
    int EntityCount = 0,
    bool IsContextualFollowUp = false,
    string? RequiredDataSources = null);

public sealed record AdvisorContextSizeDiagnostics(
    string ContextProfile,
    int SystemInstructionChars,
    int ConversationHistoryChars,
    int GameDataChars,
    int LiveCampaignChars,
    int SettlementChars,
    int ToolDeclarationsChars,
    int CurrentQuestionChars,
    int TotalEstimatedPromptChars,
    int HistoryTurnCount,
    bool IsLocalSizeEstimate = true,
    int KingdomChars = 0,
    int PartyUpgradeChars = 0,
    int PrisonerRecruitmentChars = 0,
    int BattleChars = 0);

public sealed record AdvisorLatencyTelemetry(
    long ContextBuildMilliseconds,
    long QueueWaitMilliseconds,
    long ProviderRequestMilliseconds,
    long TotalElapsedMilliseconds,
    int? PromptTokens,
    int? OutputTokens,
    int? ThinkingTokens,
    bool UsedFallback);

public sealed record AdvisorExecutionResult(
    string Answer,
    string ModelId,
    string ModelDisplayLabelTr,
    bool UsedFallback,
    string? FallbackFromModelId,
    string? InitialFailureReason,
    string ThinkingLevel,
    string? FinishReason,
    bool IsTruncatedByMaxTokens,
    long ElapsedMilliseconds,
    AdvisorUsageMetadata? Usage,
    AdvisorIntentClassification IntentClassification,
    string RoutingReason,
    AdvisorContextSizeDiagnostics? ContextSizeDiagnostics = null,
    AdvisorLatencyTelemetry? LatencyTelemetry = null);

public sealed record ModelUsageCounterSnapshot(
    string ModelId,
    string DisplayLabelTr,
    long TotalRequests,
    long SuccessfulRequests,
    long FailedRequests,
    long FallbackInvocations,
    long TotalPromptTokens,
    long TotalOutputTokens,
    long TotalThinkingTokens,
    long TotalTokens,
    long UnknownUsageResponses,
    int RecentMinuteRequestCount,
    int RecentMinuteEstimatedTokens,
    int MaxRequestsPerMinute,
    int MaxTokensPerMinute,
    int MaxRequestsPerDay,
    long LastLatencyMilliseconds,
    int? LastHttpStatusCode,
    bool IsLocalApplicationEstimate,
    long AverageEstimatedPromptChars = 0,
    AdvisorContextSizeDiagnostics? LastContextSizeDiagnostics = null);

public sealed record AdvisorUsageReport(
    DateTimeOffset GeneratedAtUtc,
    bool IsLocalApplicationEstimate,
    string EstimateNoticeTr,
    IReadOnlyList<ModelUsageCounterSnapshot> Models);

public interface IModelInvocationProvider
{
    string ModelId { get; }
    string DisplayLabelTr { get; }
    string FallbackDisplayLabelTr { get; }
    string DefaultThinkingLevel { get; }
    Task CheckAsync(CancellationToken cancellationToken = default);
    Task<ModelInvocationResult> GenerateAsync(ModelInvocationRequest request, CancellationToken cancellationToken = default);
}

public interface IMultiModelAdvisorProvider : IAdvisorProvider
{
    AdvisorRoutingMode RoutingMode { get; set; }
    string RoutingModeLabelTr { get; }
    string ActiveModelsSummaryTr { get; }
    Task<AdvisorExecutionResult> AskDetailedAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        string? interactionId = null,
        CancellationToken cancellationToken = default);
    AdvisorUsageReport GetUsageReport();
}
