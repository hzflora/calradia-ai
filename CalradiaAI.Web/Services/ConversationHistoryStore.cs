namespace CalradiaAI.Web.Services;

public static class ConversationSource
{
    public const string Voice = "Sesli";
    public const string Typed = "Yazılı";
}

public static class ConversationStage
{
    public const string Recording = "Recording";
    public const string ProcessingAudio = "ProcessingAudio";
    public const string Transcribing = "Transcribing";
    public const string AwaitingConfirmation = "AwaitingConfirmation";
    public const string Thinking = "Thinking";
    public const string Speaking = "Speaking";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public static bool IsActive(string stage) =>
        stage is Recording or ProcessingAudio or Transcribing or AwaitingConfirmation or Thinking or Speaking;
}

public sealed record ConversationEntry(
    string InteractionId,
    string Source,
    string Stage,
    string StatusLabelTr,
    string? UserQuestion,
    string? AssistantResponse,
    string? ErrorStage,
    string? ErrorMessageTr,
    string? TtsWarningTr,
    string? ContextStatusLabelTr,
    long ElapsedMilliseconds,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string? ResolutionSummaryTr = null,
    string? ModelLabelTr = null,
    bool UsedFallback = false,
    string? RawTranscript = null,
    string? NormalizedInterpretation = null,
    string? DetectedIntent = null,
    bool ConfirmationRequired = false,
    string? ConfirmationPromptTr = null)
{
    public bool IsActive => ConversationStage.IsActive(Stage);
}

public sealed record ConversationHistoryResponse(
    long Version,
    IReadOnlyList<ConversationEntry> Entries);

public interface IConversationHistoryStore
{
    long Version { get; }

    ConversationHistoryResponse GetSnapshot();

    ConversationEntry StartInteraction(
        string interactionId,
        string source,
        string stage,
        string statusLabelTr,
        string? userQuestion = null);

    ConversationEntry? UpdateInteraction(
        string interactionId,
        string? stage = null,
        string? statusLabelTr = null,
        string? userQuestion = null,
        string? assistantResponse = null,
        string? errorStage = null,
        string? errorMessageTr = null,
        string? ttsWarningTr = null,
        string? contextStatusLabelTr = null,
        long? elapsedMilliseconds = null,
        string? resolutionSummaryTr = null,
        string? modelLabelTr = null,
        bool? usedFallback = null,
        string? rawTranscript = null,
        string? normalizedInterpretation = null,
        string? detectedIntent = null,
        bool? confirmationRequired = null,
        string? confirmationPromptTr = null);

    /// <summary>
    /// Clears completed, failed, and cancelled history entries while preserving any active
    /// in-flight recording or advisor interaction so clearing history never corrupts active work.
    /// </summary>
    int ClearInactiveHistory();
}

/// <summary>
/// Single authoritative, bounded, session-scoped in-memory conversation timeline shared by
/// typed (/api/advisor/ask) and voice (/api/voice/*) interactions.
/// Thread-safe and monotonically versioned so GameBridge F10 updates seamlessly without polling spam.
/// </summary>
public sealed class ConversationHistoryStore : IConversationHistoryStore
{
    public const int DefaultMaxEntries = 40;

    private readonly TimeProvider _timeProvider;
    private readonly int _maxEntries;
    private readonly object _gate = new();
    private readonly List<ConversationEntry> _entries = new();
    private long _version;

    public ConversationHistoryStore(TimeProvider? timeProvider = null, int maxEntries = DefaultMaxEntries)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _maxEntries = Math.Clamp(maxEntries, 5, 200);
    }

    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    public ConversationHistoryResponse GetSnapshot()
    {
        lock (_gate)
        {
            return new ConversationHistoryResponse(_version, _entries.ToArray());
        }
    }

    public ConversationEntry StartInteraction(
        string interactionId,
        string source,
        string stage,
        string statusLabelTr,
        string? userQuestion = null)
    {
        if (string.IsNullOrWhiteSpace(interactionId))
        {
            throw new ArgumentException("interactionId is required.", nameof(interactionId));
        }

        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            var existingIndex = FindIndexLocked(interactionId);
            var entry = new ConversationEntry(
                InteractionId: interactionId,
                Source: string.IsNullOrWhiteSpace(source) ? ConversationSource.Typed : source,
                Stage: stage,
                StatusLabelTr: statusLabelTr,
                UserQuestion: string.IsNullOrWhiteSpace(userQuestion) ? null : userQuestion.Trim(),
                AssistantResponse: null,
                ErrorStage: null,
                ErrorMessageTr: null,
                TtsWarningTr: null,
                ContextStatusLabelTr: null,
                ElapsedMilliseconds: 0,
                StartedAtUtc: now,
                UpdatedAtUtc: now);

            if (existingIndex >= 0)
            {
                _entries[existingIndex] = entry;
            }
            else
            {
                _entries.Add(entry);
                TrimOldestInactiveLocked();
            }

            _version++;
            return entry;
        }
    }

    public ConversationEntry? UpdateInteraction(
        string interactionId,
        string? stage = null,
        string? statusLabelTr = null,
        string? userQuestion = null,
        string? assistantResponse = null,
        string? errorStage = null,
        string? errorMessageTr = null,
        string? ttsWarningTr = null,
        string? contextStatusLabelTr = null,
        long? elapsedMilliseconds = null,
        string? resolutionSummaryTr = null,
        string? modelLabelTr = null,
        bool? usedFallback = null,
        string? rawTranscript = null,
        string? normalizedInterpretation = null,
        string? detectedIntent = null,
        bool? confirmationRequired = null,
        string? confirmationPromptTr = null)
    {
        if (string.IsNullOrWhiteSpace(interactionId))
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            var index = FindIndexLocked(interactionId);
            if (index < 0)
            {
                return null;
            }

            var current = _entries[index];
            var updated = current with
            {
                Stage = stage ?? current.Stage,
                StatusLabelTr = statusLabelTr ?? current.StatusLabelTr,
                UserQuestion = userQuestion is not null ? userQuestion.Trim() : current.UserQuestion,
                AssistantResponse = assistantResponse ?? current.AssistantResponse,
                ErrorStage = errorStage ?? current.ErrorStage,
                ErrorMessageTr = errorMessageTr ?? current.ErrorMessageTr,
                TtsWarningTr = ttsWarningTr ?? current.TtsWarningTr,
                ContextStatusLabelTr = contextStatusLabelTr ?? current.ContextStatusLabelTr,
                ElapsedMilliseconds = elapsedMilliseconds ?? current.ElapsedMilliseconds,
                ResolutionSummaryTr = resolutionSummaryTr ?? current.ResolutionSummaryTr,
                ModelLabelTr = modelLabelTr ?? current.ModelLabelTr,
                UsedFallback = usedFallback ?? current.UsedFallback,
                RawTranscript = rawTranscript ?? current.RawTranscript,
                NormalizedInterpretation = normalizedInterpretation ?? current.NormalizedInterpretation,
                DetectedIntent = detectedIntent ?? current.DetectedIntent,
                ConfirmationRequired = confirmationRequired ?? current.ConfirmationRequired,
                ConfirmationPromptTr = confirmationPromptTr ?? current.ConfirmationPromptTr,
                UpdatedAtUtc = now
            };

            _entries[index] = updated;
            _version++;
            return updated;
        }
    }

    public int ClearInactiveHistory()
    {
        lock (_gate)
        {
            var removed = _entries.RemoveAll(e => !e.IsActive);
            if (removed > 0)
            {
                _version++;
            }

            return removed;
        }
    }

    private int FindIndexLocked(string interactionId)
    {
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_entries[i].InteractionId, interactionId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void TrimOldestInactiveLocked()
    {
        while (_entries.Count > _maxEntries)
        {
            var idx = _entries.FindIndex(e => !e.IsActive);
            if (idx < 0)
            {
                _entries.RemoveAt(0);
            }
            else
            {
                _entries.RemoveAt(idx);
            }
        }
    }
}
