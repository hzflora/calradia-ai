using System.Diagnostics;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;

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
    string PrivacyNoticeTr);

public sealed record InGameAdvisorAskResponse(
    bool Succeeded,
    string? Answer,
    string? ErrorMessageTr,
    string ProviderName,
    string ModelName,
    string ContextStatusLabelTr,
    string ContextStatusKind,
    long ElapsedMilliseconds,
    string PrivacyNoticeTr);

public interface IInGameAdvisorService
{
    Task<InGameAdvisorStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<InGameAdvisorAskResponse> AskAsync(
        string question,
        bool useCampaignContext,
        CancellationToken cancellationToken = default);

    void ClearHistory();
}

/// <summary>
/// Companion backend orchestrator for Bannerlord's native in-game Gauntlet overlay.
/// Reuses the single <see cref="IAdvisorContextService"/> (and thus the single SnapshotStore
/// and SharedGameDataRepositoryProvider) and the shared <see cref="IAdvisorProvider"/>
/// (<see cref="GeminiHeliumAdvisor"/>), serializing requests cleanly without duplicating
/// HTTP/API logic or caches.
/// </summary>
public sealed class InGameAdvisorService : IInGameAdvisorService
{
    private readonly IAdvisorContextService _contextService;
    private readonly IAdvisorProvider _provider;
    private readonly SemaphoreSlim _requestGate = new(1, 1);

    public InGameAdvisorService(IAdvisorContextService contextService, IAdvisorProvider provider)
    {
        _contextService = contextService ?? throw new ArgumentNullException(nameof(contextService));
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    public async Task<InGameAdvisorStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var isReady = true;
        string statusMessageTr;

        try
        {
            // Local validation only — never sends a remote Gemini API request or spends quota.
            await _provider.CheckAsync(cancellationToken).ConfigureAwait(false);
            statusMessageTr = "Gemini Helium API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak.";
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

        // Capture a lightweight context status snapshot without mutating history.
        var envelope = _contextService.BuildContext("durum");
        var contextStatus = AdvisorContextStatusResolver.Resolve(
            contextEnabled: true,
            webUnreachable: false,
            envelope: envelope);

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
            PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr);
    }

    public async Task<InGameAdvisorAskResponse> AskAsync(
        string question,
        bool useCampaignContext,
        CancellationToken cancellationToken = default)
    {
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

        await _requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var answer = await _provider.AskAsync(
                question,
                screenshot: null,
                context: contextEnvelope,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            watch.Stop();
            return new InGameAdvisorAskResponse(
                Succeeded: true,
                Answer: answer,
                ErrorMessageTr: null,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: _provider.ModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException ex)
        {
            watch.Stop();
            return new InGameAdvisorAskResponse(
                Succeeded: false,
                Answer: null,
                ErrorMessageTr: ex.Message,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: _provider.ModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            watch.Stop();
            return new InGameAdvisorAskResponse(
                Succeeded: false,
                Answer: null,
                ErrorMessageTr: ex.Message,
                ProviderName: _provider.ProviderDisplayName,
                ModelName: _provider.ModelName,
                ContextStatusLabelTr: contextPresentation.LabelTr,
                ContextStatusKind: contextPresentation.Kind.ToString(),
                ElapsedMilliseconds: watch.ElapsedMilliseconds,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    public void ClearHistory()
    {
        _provider.ClearHistory();
    }
}
