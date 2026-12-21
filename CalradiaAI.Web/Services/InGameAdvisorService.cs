using System.Diagnostics;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalradiaAI.Web.Services;

public sealed record InGameAdvisorStatusResponse(
    bool IsReady,
    string ProviderName,
    string ModelName,
    string StatusMessageTr,
    string ContextStatusLabelTr,
    string ContextStatusKind,
    bool HasActiveCampaign,
    bool IsStale,
    bool IsDemo,
    string ConnectionStatus,
    string PrivacyNoticeTr,
    long HistoryVersion = 0,
    string RoutingMode = AdvisorRoutingModes.Auto,
    string RoutingModeLabelTr = "Otomatik",
    bool ApiKeyConfigured = false,
    string ApiKeySource = WindowsCredentialApiKeyStore.SourceNone,
    string ApiKeySourceLabel = WindowsCredentialApiKeyStore.LabelNone);

public sealed record InGameAdvisorAskResponse(
    bool Succeeded,
    string? Answer,
    string? ErrorMessageTr,
    string ProviderName,
    string ModelName,
    string ContextStatusLabelTr,
    string ContextStatusKind,
    long ElapsedMilliseconds,
    string PrivacyNoticeTr,
    string? InteractionId = null,
    long HistoryVersion = 0,
    string? ResolutionSummaryTr = null,
    string? ModelLabelTr = null,
    bool UsedFallback = false,
    string? IntentType = null,
    string? ThinkingLevel = null,
    string? RoutingReason = null);

public interface IInGameAdvisorService
{
    Task<InGameAdvisorStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<InGameAdvisorAskResponse> AskAsync(
        string question,
        bool useCampaignContext,
        CancellationToken cancellationToken = default,
        string? interactionId = null,
        bool recordInHistory = true);

    AdvisorRoutingMode GetRoutingMode();

    AdvisorRoutingMode SetRoutingMode(AdvisorRoutingMode mode);

    AdvisorUsageReport? GetUsageReport();

    Task<(bool Succeeded, string MessageTr)> TestApiKeyAsync(CancellationToken cancellationToken = default);

    void ClearHistory();
}

/// <summary>
/// Companion backend orchestrator for Bannerlord's native in-game Gauntlet overlay.
/// Reuses the single <see cref="IAdvisorContextService"/> (and thus the single SnapshotStore
/// and SharedGameDataRepositoryProvider) and the shared <see cref="IAdvisorProvider"/>
/// (<see cref="CalradiaAI.Advisor.Routing.AdvisorModelRouter"/> in production), recording typed
/// interactions in the unified <see cref="IConversationHistoryStore"/> with correlated interaction IDs.
/// </summary>
public sealed class InGameAdvisorService : IInGameAdvisorService
{
    private readonly IAdvisorContextService _contextService;
    private readonly IAdvisorProvider _provider;
    private readonly IConversationHistoryStore? _historyStore;
    private readonly IGeminiApiKeyStore _apiKeyStore;
    private readonly ILogger<InGameAdvisorService> _logger;
    private readonly SemaphoreSlim _requestGate = new(1, 1);

    public InGameAdvisorService(
        IAdvisorContextService contextService,
        IAdvisorProvider provider,
        IConversationHistoryStore? historyStore = null,
        ILogger<InGameAdvisorService>? logger = null,
        IGeminiApiKeyStore? apiKeyStore = null)
    {
        _contextService = contextService ?? throw new ArgumentNullException(nameof(contextService));
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _historyStore = historyStore;
        _logger = logger ?? NullLogger<InGameAdvisorService>.Instance;
        _apiKeyStore = apiKeyStore ?? WindowsCredentialApiKeyStore.Default;
    }

    public async Task<InGameAdvisorStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var isReady = true;
        string statusMessageTr;

        var multiProvider = _provider as IMultiModelAdvisorProvider;
        var activeMode = multiProvider?.RoutingMode ?? AdvisorRoutingMode.Auto;
        var activeModeLabelTr = multiProvider?.RoutingModeLabelTr ?? AdvisorRoutingModes.ToDisplayLabelTr(activeMode);

        try
        {
            // Local validation only — never sends a remote Gemini API request or spends quota.
            await _provider.CheckAsync(cancellationToken).ConfigureAwait(false);
            statusMessageTr = multiProvider is not null
                ? $"API anahtarı bulundu ({multiProvider.ActiveModelsSummaryTr} · Mod: {activeModeLabelTr}). Bağlantı ilk soruda doğrulanacak."
                : $"{_provider.ProviderDisplayName} API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            isReady = false;
            statusMessageTr = ex.Message;
        }

        var envelope = _contextService.BuildContext("durum");
        var contextStatus = AdvisorContextStatusResolver.Resolve(
            contextEnabled: true,
            webUnreachable: false,
            envelope: envelope);

        var apiKeyConfigured = _apiKeyStore.HasApiKey();
        var apiKeySource = _apiKeyStore.GetKeySource();
        var apiKeySourceLabel = _apiKeyStore.GetKeySourceLabel();

        return new InGameAdvisorStatusResponse(
            IsReady: isReady,
            ProviderName: _provider.ProviderDisplayName,
            ModelName: _provider.ModelName,
            StatusMessageTr: statusMessageTr,
            ContextStatusLabelTr: contextStatus.LabelTr,
            ContextStatusKind: contextStatus.Kind.ToString(),
            HasActiveCampaign: envelope.Campaign.HasActiveCampaign,
            IsStale: envelope.Campaign.IsStale,
            IsDemo: envelope.Campaign.IsDemo,
            ConnectionStatus: envelope.Campaign.ConnectionStatus,
            PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr,
            HistoryVersion: _historyStore?.Version ?? 0,
            RoutingMode: activeMode.ToString(),
            RoutingModeLabelTr: activeModeLabelTr,
            ApiKeyConfigured: apiKeyConfigured,
            ApiKeySource: apiKeySource,
            ApiKeySourceLabel: apiKeySourceLabel);
    }

    public async Task<(bool Succeeded, string MessageTr)> TestApiKeyAsync(CancellationToken cancellationToken = default)
    {
        if (!_apiKeyStore.HasApiKey())
        {
            return (false, "Önce bir Gemini API anahtarı kaydet.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

        try
        {
            var answerText = await _provider.AskAsync(
                question: "Bağlantı testi. Sadece 'Tamam' yaz.",
                screenshot: null,
                context: null,
                cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(answerText))
            {
                return (true, "Gemini API anahtarı doğrulandı — bağlantı başarılı.");
            }

            return (false, "Gemini API boş yanıt döndürdü.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, "API anahtarı testi iptal edildi.");
        }
        catch (OperationCanceledException)
        {
            return (false, "API anahtarı testi zaman aşımına uğradı. İnternet bağlantını kontrol et.");
        }
        catch (Exception ex)
        {
            var safeMessage = string.IsNullOrWhiteSpace(ex.Message)
                ? "Gemini API anahtarı doğrulanamadı."
                : ex.Message;
            return (false, safeMessage);
        }
    }

    public async Task<InGameAdvisorAskResponse> AskAsync(
        string question,
        bool useCampaignContext,
        CancellationToken cancellationToken = default,
        string? interactionId = null,
        bool recordInHistory = true)
    {
        var effectiveId = string.IsNullOrWhiteSpace(interactionId)
            ? "t-" + Guid.NewGuid().ToString("N")[..10]
            : interactionId.Trim();
        var watch = Stopwatch.StartNew();
        AdvisorContextEnvelope? contextEnvelope = null;

        if (useCampaignContext)
        {
            contextEnvelope = _contextService.BuildContext(question);
        }

        var contextPresentation = AdvisorContextStatusResolver.Resolve(
            contextEnabled: useCampaignContext,
            webUnreachable: false,
            envelope: contextEnvelope);
        var resolutionSummaryTr = BuildResolutionSummaryTr(contextEnvelope);

        if (recordInHistory)
        {
            _historyStore?.StartInteraction(
                effectiveId,
                ConversationSource.Typed,
                ConversationStage.Thinking,
                "Danışman yanıtı hazırlanıyor…",
                userQuestion: question);
            _historyStore?.UpdateInteraction(
                effectiveId,
                contextStatusLabelTr: contextPresentation.LabelTr,
                resolutionSummaryTr: resolutionSummaryTr);
        }

        var unicodeCheck = UnicodeBoundaryInspector.Inspect(question);
        if (unicodeCheck.HasSuspectedCorruption)
        {
            _logger.LogWarning(
                "[Interaction:{InteractionId}] UnicodeCheck(WebReceive) suspected corruption | Chars={Chars} | Turkish={Turkish} | MidWordQ={MidWordQ} | Replacement={Replacement} | Control={Control}",
                effectiveId,
                unicodeCheck.CharCount,
                unicodeCheck.TurkishLetterCount,
                unicodeCheck.MidWordQuestionMarkCount,
                unicodeCheck.ReplacementCharCount,
                unicodeCheck.SuspiciousControlCharCount);
        }

        _logger.LogInformation(
            "[Interaction:{InteractionId}] Advisor started | Provider={Provider} | Model={Model} | UseContext={UseContext} | QuestionChars={QuestionChars} | TurkishChars={TurkishChars}",
            effectiveId,
            _provider.ProviderDisplayName,
            _provider.ModelName,
            useCampaignContext,
            question?.Length ?? 0,
            unicodeCheck.TurkishLetterCount);

        await _requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string answer;
            string resolvedModelName = _provider.ModelName;
            string? resolvedModelLabelTr = null;
            bool usedFallback = false;
            string? intentType = null;
            string? thinkingLevel = null;
            string? routingReason = null;

            if (_provider is IMultiModelAdvisorProvider multiProvider)
            {
                var execution = await multiProvider.AskDetailedAsync(
                    question!,
                    screenshot: null,
                    context: contextEnvelope,
                    interactionId: effectiveId,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                watch.Stop();
                answer = execution.Answer;
                resolvedModelName = execution.ModelId;
                resolvedModelLabelTr = execution.ModelDisplayLabelTr;
                usedFallback = execution.UsedFallback;
                intentType = execution.IntentClassification.IntentType.ToString();
                thinkingLevel = execution.ThinkingLevel;
                routingReason = execution.RoutingReason;

                var ctxDiag = execution.ContextSizeDiagnostics;
                var lat = execution.LatencyTelemetry;
                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Advisor completed | Succeeded=true | Model={ModelId} | Label={ModelLabelTr} | Thinking={ThinkingLevel} | Intent={IntentType} | Profile={ContextProfile} | Sources=Static:{ReqStatic}/Live:{ReqLive}/Multi:{ReqMulti} | Complexity={Complexity} | Confidence={Confidence:F2} | Fallback={UsedFallback} | FallbackFrom={FallbackFrom} | InitialFailure={InitialFailure} | CtxChars=Sys:{SysChars}/Hist:{HistChars}/Live:{LiveChars}/GD:{GameDataChars}/Settle:{SettleChars}/King:{KingdomChars}/Upg:{UpgradeChars}/Pris:{PrisonerChars}/Bat:{BattleChars}/Q:{QChars}/Total:{TotalCtxChars} | LatencyMs=Ctx:{CtxMs}/Queue:{QueueMs}/Provider:{ProviderMs}/Total:{TotalMs} | PromptTokens={PromptTokens} | OutputTokens={OutputTokens} | ThoughtTokens={ThoughtTokens} | TotalTokens={TotalTokens} | ResponseChars={ResponseChars} | Reason={RoutingReason}",
                    effectiveId,
                    execution.ModelId,
                    execution.ModelDisplayLabelTr,
                    execution.ThinkingLevel,
                    execution.IntentClassification.IntentType,
                    ctxDiag?.ContextProfile ?? "-",
                    execution.IntentClassification.RequiresStaticGameData,
                    execution.IntentClassification.RequiresLiveCampaignData,
                    execution.IntentClassification.RequiresMultiSourceReasoning,
                    execution.IntentClassification.ConversationComplexity,
                    execution.IntentClassification.ClassificationConfidence,
                    execution.UsedFallback,
                    execution.FallbackFromModelId ?? "-",
                    execution.InitialFailureReason ?? "-",
                    ctxDiag?.SystemInstructionChars ?? 0,
                    ctxDiag?.ConversationHistoryChars ?? 0,
                    ctxDiag?.LiveCampaignChars ?? 0,
                    ctxDiag?.GameDataChars ?? 0,
                    ctxDiag?.SettlementChars ?? 0,
                    ctxDiag?.KingdomChars ?? 0,
                    ctxDiag?.PartyUpgradeChars ?? 0,
                    ctxDiag?.PrisonerRecruitmentChars ?? 0,
                    ctxDiag?.BattleChars ?? 0,
                    ctxDiag?.CurrentQuestionChars ?? 0,
                    ctxDiag?.TotalEstimatedPromptChars ?? 0,
                    lat?.ContextBuildMilliseconds ?? 0,
                    lat?.QueueWaitMilliseconds ?? 0,
                    lat?.ProviderRequestMilliseconds ?? execution.ElapsedMilliseconds,
                    watch.ElapsedMilliseconds,
                    execution.Usage?.PromptTokenCount?.ToString() ?? "unknown",
                    execution.Usage?.CandidatesTokenCount?.ToString() ?? "unknown",
                    execution.Usage?.ThoughtsTokenCount?.ToString() ?? "unknown",
                    execution.Usage?.TotalTokenCount?.ToString() ?? "unknown",
                    answer?.Length ?? 0,
                    execution.RoutingReason);
            }
            else
            {
                answer = await _provider.AskAsync(
                    question!,
                    screenshot: null,
                    context: contextEnvelope,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                watch.Stop();
                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Advisor completed | Succeeded=true | Model={ModelId} | ElapsedMs={ElapsedMs} | ResponseChars={ResponseChars}",
                    effectiveId,
                    resolvedModelName,
                    watch.ElapsedMilliseconds,
                    answer?.Length ?? 0);
            }

            if (recordInHistory)
            {
                _historyStore?.UpdateInteraction(
                    effectiveId,
                    stage: ConversationStage.Completed,
                    statusLabelTr: "Yanıt hazır.",
                    assistantResponse: answer,
                    contextStatusLabelTr: contextPresentation.LabelTr,
                    elapsedMilliseconds: watch.ElapsedMilliseconds,
                    resolutionSummaryTr: resolutionSummaryTr,
                    modelLabelTr: resolvedModelLabelTr,
                    usedFallback: usedFallback);
            }

            return new InGameAdvisorAskResponse(
                Succeeded: true,
                Answer: answer,
                ErrorMessageTr: null,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: resolvedModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr,
                InteractionId: effectiveId,
                HistoryVersion: _historyStore?.Version ?? 0,
                ResolutionSummaryTr: resolutionSummaryTr,
                ModelLabelTr: resolvedModelLabelTr,
                UsedFallback: usedFallback,
                IntentType: intentType,
                ThinkingLevel: thinkingLevel,
                RoutingReason: routingReason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            watch.Stop();
            _logger.LogInformation(
                "[Interaction:{InteractionId}] Advisor cancelled | ElapsedMs={ElapsedMs}",
                effectiveId,
                watch.ElapsedMilliseconds);

            if (recordInHistory)
            {
                _historyStore?.UpdateInteraction(
                    effectiveId,
                    stage: ConversationStage.Cancelled,
                    statusLabelTr: "İptal edildi.",
                    elapsedMilliseconds: watch.ElapsedMilliseconds);
            }

            throw;
        }
        catch (TimeoutException ex)
        {
            watch.Stop();
            _logger.LogWarning(
                "[Interaction:{InteractionId}] Advisor completed | Succeeded=false | Reason=Timeout | ElapsedMs={ElapsedMs}",
                effectiveId,
                watch.ElapsedMilliseconds);

            if (recordInHistory)
            {
                _historyStore?.UpdateInteraction(
                    effectiveId,
                    stage: ConversationStage.Failed,
                    statusLabelTr: "Danışman yanıt veremedi.",
                    errorStage: "Advisor",
                    errorMessageTr: ex.Message,
                    contextStatusLabelTr: contextPresentation.LabelTr,
                    elapsedMilliseconds: watch.ElapsedMilliseconds);
            }

            return new InGameAdvisorAskResponse(
                Succeeded: false,
                Answer: null,
                ErrorMessageTr: ex.Message,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: _provider.ModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr,
                InteractionId: effectiveId,
                HistoryVersion: _historyStore?.Version ?? 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            watch.Stop();
            _logger.LogWarning(
                "[Interaction:{InteractionId}] Advisor completed | Succeeded=false | ErrorType={ErrorType} | ElapsedMs={ElapsedMs}",
                effectiveId,
                ex.GetType().Name,
                watch.ElapsedMilliseconds);

            if (recordInHistory)
            {
                _historyStore?.UpdateInteraction(
                    effectiveId,
                    stage: ConversationStage.Failed,
                    statusLabelTr: "Danışmana ulaşılamadı.",
                    errorStage: "Advisor",
                    errorMessageTr: ex.Message,
                    contextStatusLabelTr: contextPresentation.LabelTr,
                    elapsedMilliseconds: watch.ElapsedMilliseconds);
            }

            return new InGameAdvisorAskResponse(
                Succeeded: false,
                Answer: null,
                ErrorMessageTr: ex.Message,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: _provider.ModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr,
                InteractionId: effectiveId,
                HistoryVersion: _historyStore?.Version ?? 0);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    public AdvisorRoutingMode GetRoutingMode()
    {
        return _provider is IMultiModelAdvisorProvider multi
            ? multi.RoutingMode
            : AdvisorRoutingMode.Auto;
    }

    public AdvisorRoutingMode SetRoutingMode(AdvisorRoutingMode mode)
    {
        if (_provider is IMultiModelAdvisorProvider multi)
        {
            multi.RoutingMode = mode;
            _logger.LogInformation(
                "Advisor routing mode updated | RoutingMode={RoutingMode} | ActiveModels={ActiveModels}",
                mode,
                multi.ActiveModelsSummaryTr);
            return multi.RoutingMode;
        }

        return AdvisorRoutingMode.Auto;
    }

    public AdvisorUsageReport? GetUsageReport()
    {
        return _provider is IMultiModelAdvisorProvider multi
            ? multi.GetUsageReport()
            : null;
    }

    public void ClearHistory()
    {
        _provider.ClearHistory();
        _historyStore?.ClearInactiveHistory();
    }

    internal static string? BuildResolutionSummaryTr(AdvisorContextEnvelope? envelope)
    {
        if (envelope is null)
        {
            return null;
        }

        var parts = new List<string>();

        var s = envelope.Settlement;
        if (s is { HasSettlementIntent: true })
        {
            if (!string.IsNullOrWhiteSpace(s.CanonicalSettlementId))
            {
                var freshness = s.SnapshotAgeSeconds.HasValue
                    ? $"{s.SnapshotAgeSeconds.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} sn önce{(s.IsSnapshotStale ? " [güncel değil]" : string.Empty)}"
                    : "zaman yok";
                var garrison = s.GarrisonCount.HasValue ? s.GarrisonCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "yok";
                var militia = s.MilitiaCount.HasValue ? s.MilitiaCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "yok";
                var playerForce = s.AttachedArmyTotalManCount.HasValue
                    ? $"Ordu: {s.AttachedArmyTotalManCount.Value}"
                    : (s.PlayerTotalTroopCount.HasValue ? $"Birliğin: {s.PlayerTotalTroopCount.Value}" : "Birliğin: yok");
                var missingNote = s.MissingFieldsTr.Count > 0 ? $" · Eksik: {string.Join(", ", s.MissingFieldsTr.Take(3))}" : string.Empty;
                parts.Add($"Hedef yerleşim: {s.CanonicalSettlementName} ({s.CanonicalSettlementId}) · {playerForce} · Garnizon: {garrison}, Milis: {militia} · Veri: {freshness}{missingNote}");
            }
            else if (s.AmbiguousCandidateNamesTr.Count > 0)
            {
                parts.Add($"Belirsiz yerleşim: {string.Join(", ", s.AmbiguousCandidateNamesTr.Take(4))}");
            }
            else if (!string.IsNullOrWhiteSpace(s.StatusMessageTr))
            {
                parts.Add($"Yerleşim durumu: {s.StatusMessageTr}");
            }
        }

        var k = envelope.Kingdom;
        if (k is { HasKingdomIntent: true } && !string.IsNullOrWhiteSpace(k.TransparencySummaryTr))
        {
            parts.Add(k.TransparencySummaryTr);
        }

        var b = envelope.Battle;
        if (b is { HasBattleIntent: true } && !string.IsNullOrWhiteSpace(b.TransparencySummaryTr))
        {
            parts.Add(b.TransparencySummaryTr);
        }

        var u = envelope.PartyUpgrades;
        if (u is { HasPartyUpgradeIntent: true } && !string.IsNullOrWhiteSpace(u.TransparencySummaryTr))
        {
            parts.Add(u.TransparencySummaryTr);
        }

        var pr = envelope.PrisonerRecruitment;
        if (pr is { HasPrisonerRecruitmentIntent: true } && !string.IsNullOrWhiteSpace(pr.TransparencySummaryTr))
        {
            parts.Add(pr.TransparencySummaryTr);
        }

        var g = envelope.GameData;
        if (g.IsAvailable)
        {
            var resolvedTroops = g.MatchedTroops
                .Take(4)
                .Select(t => $"{t.LocalizedName} ({t.StringId})")
                .ToArray();
            if (resolvedTroops.Length > 0)
            {
                parts.Add($"Tespit edilen birlik: {string.Join(", ", resolvedTroops)}");
            }

            if (g.AmbiguousMatches.Count > 0)
            {
                var ambLabels = g.AmbiguousMatches
                    .Take(2)
                    .Select(a => $"\"{a.MatchedTerm}\" ({a.Candidates.Count} aday)")
                    .ToArray();
                parts.Add($"Belirsiz birlik: {string.Join(", ", ambLabels)}");
            }

            if (g.EntityResolutions is { Count: > 0 })
            {
                var unresolved = g.EntityResolutions
                    .Where(e => string.Equals(e.MatchKind, "NoMatch", StringComparison.Ordinal))
                    .Select(e => $"\"{e.RawExpression}\"")
                    .Take(2)
                    .ToArray();
                if (unresolved.Length > 0)
                {
                    parts.Add($"Katalogda bulunamayan: {string.Join(", ", unresolved)}");
                }
            }
        }

        return parts.Count > 0 ? string.Join("\n", parts) : null;
    }
}
