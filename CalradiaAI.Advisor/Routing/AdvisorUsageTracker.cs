using System.Net;
using CalradiaAI.Advisor.Providers;

namespace CalradiaAI.Advisor.Routing;

/// <summary>
/// Configurable per-model local rate-limit and token-headroom budget.
/// Values are conservative local application guardrails (not hardcoded claims of universal Google limits)
/// so CalradiaAI can proactively stay inside observed project-level limits such as Gemma 4 26B's 16K TPM
/// and Flash-Lite's daily request budget.
/// </summary>
public sealed record ModelRateLimitBudget
{
    public int MaxRequestsPerMinute { get; init; } = 24;
    public int MaxTokensPerMinute { get; init; } = 13_500;
    public int MaxRequestsPerDay { get; init; } = 12_000;
    public int MaxConcurrentRequests { get; init; } = 1;

    /// <summary>
    /// Conservative defaults for Gemma 4 26B A4B (<c>gemma-4-26b-a4b-it</c>), leaving safe headroom
    /// below an observed 30 RPM / 16,000 TPM / 14,400 RPD project dashboard envelope.
    /// </summary>
    public static ModelRateLimitBudget CreateDefaultGemma26BBudget() => new()
    {
        MaxRequestsPerMinute = 24,
        MaxTokensPerMinute = 13_500,
        MaxRequestsPerDay = 12_000,
        MaxConcurrentRequests = 1
    };

    /// <summary>
    /// Conservative defaults for Gemini 3.5 Flash-Lite (<c>gemini-3.5-flash-lite</c>), leaving safe headroom
    /// below an observed 500 RPD project dashboard envelope while supporting bursty fast lookups.
    /// </summary>
    public static ModelRateLimitBudget CreateDefaultFlashLiteBudget() => new()
    {
        MaxRequestsPerMinute = 15,
        MaxTokensPerMinute = 100_000,
        MaxRequestsPerDay = 450,
        MaxConcurrentRequests = 2
    };
}

/// <summary>
/// Thread-safe local per-model usage tracker, sliding-window RPM/TPM/RPD headroom guard,
/// and per-model concurrency limiter.
/// Never stores prompts, answers, transcripts, or API keys.
/// </summary>
public sealed class AdvisorUsageTracker : IDisposable
{
    public const string LocalEstimateNoticeTr =
        "Kullanım sayaçları Google hesap kotasının resmi sorgusu değil, CalradiaAI yerel uygulama tahminidir.";

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<string, ModelBucket> _buckets = new(StringComparer.OrdinalIgnoreCase);

    public AdvisorUsageTracker(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public void RegisterModel(string modelId, string displayLabelTr, ModelRateLimitBudget budget)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model ID is required.", nameof(modelId));
        }

        var normalized = NormalizeBudget(budget);
        lock (_gate)
        {
            if (!_buckets.ContainsKey(modelId))
            {
                _buckets[modelId] = new ModelBucket(modelId, displayLabelTr, normalized);
            }
        }
    }

    /// <summary>
    /// Rough conservative token estimate for pre-request local TPM headroom checks
    /// (~1 token per 3.5 characters plus screenshot allowance when present).
    /// </summary>
    public static int EstimateRequestTokens(string systemPrompt, IReadOnlyList<AdvisorConversationTurn> history, string currentQuestion, bool hasScreenshot, int maxOutputTokens)
    {
        var chars = (systemPrompt?.Length ?? 0) + (currentQuestion?.Length ?? 0);
        if (history is not null)
        {
            for (var i = 0; i < history.Count; i++)
            {
                chars += history[i].Text?.Length ?? 0;
            }
        }

        var estimatedPromptTokens = Math.Max(32, (int)Math.Ceiling(chars / 3.5));
        if (hasScreenshot)
        {
            estimatedPromptTokens += 350;
        }

        // Reserve a conservative slice of expected output + thinking tokens in the local TPM window.
        var reservedResponseTokens = Math.Min(Math.Max(128, maxOutputTokens / 2), 1024);
        return estimatedPromptTokens + reservedResponseTokens;
    }

    /// <summary>
    /// Acquires a per-model concurrency slot and validates local rolling RPM/TPM/RPD headroom.
    /// Throws a retryable <see cref="AdvisorProviderException"/> (HTTP 429) when local headroom
    /// is exhausted so the router can perform a single bounded alternate-model fallback cleanly.
    /// </summary>
    public async Task<IDisposable> AcquirePermitAsync(
        string modelId,
        string displayLabelTr,
        int estimatedRequestTokens,
        CancellationToken cancellationToken)
    {
        ModelBucket bucket;
        lock (_gate)
        {
            if (!_buckets.TryGetValue(modelId, out bucket!))
            {
                bucket = new ModelBucket(modelId, displayLabelTr, new ModelRateLimitBudget());
                _buckets[modelId] = bucket;
            }
        }

        await bucket.ConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock();
            lock (_gate)
            {
                PruneWindows(bucket, now);

                if (bucket.RecentMinuteRequests.Count >= bucket.Budget.MaxRequestsPerMinute)
                {
                    throw new AdvisorProviderException(
                        $"{bucket.DisplayLabelTr} yerel dakikalık istek sınırı (RPM) eşiğine ulaştı.",
                        modelId,
                        HttpStatusCode.TooManyRequests,
                        isRetryableCapacityError: true);
                }

                if (bucket.DailyRequestTimestamps.Count >= bucket.Budget.MaxRequestsPerDay)
                {
                    throw new AdvisorProviderException(
                        $"{bucket.DisplayLabelTr} yerel günlük istek sınırı (RPD) eşiğine ulaştı.",
                        modelId,
                        HttpStatusCode.TooManyRequests,
                        isRetryableCapacityError: true);
                }

                var currentMinuteTokens = SumTokens(bucket.RecentMinuteTokenEvents);
                var safeEstimate = Math.Max(0, estimatedRequestTokens);
                if (currentMinuteTokens + safeEstimate > bucket.Budget.MaxTokensPerMinute)
                {
                    throw new AdvisorProviderException(
                        $"{bucket.DisplayLabelTr} yerel dakikalık token bütçesi (TPM) dolu ({currentMinuteTokens}/{bucket.Budget.MaxTokensPerMinute}).",
                        modelId,
                        HttpStatusCode.TooManyRequests,
                        isRetryableCapacityError: true);
                }
            }

            return new ReleaseHandle(bucket.ConcurrencyGate);
        }
        catch
        {
            bucket.ConcurrencyGate.Release();
            throw;
        }
    }

    public void RecordSuccess(
        string modelId,
        string displayLabelTr,
        AdvisorUsageMetadata? usage,
        int fallbackEstimatedTokens,
        long elapsedMilliseconds,
        bool isFallbackInvocation,
        AdvisorContextSizeDiagnostics? contextSizeDiagnostics = null)
    {
        var now = _clock();
        lock (_gate)
        {
            var bucket = GetOrCreateLocked(modelId, displayLabelTr);
            PruneWindows(bucket, now);

            bucket.TotalRequests++;
            bucket.SuccessfulRequests++;
            if (isFallbackInvocation)
            {
                bucket.FallbackInvocations++;
            }

            if (contextSizeDiagnostics is not null)
            {
                bucket.LastContextSizeDiagnostics = contextSizeDiagnostics;
                bucket.TotalEstimatedPromptChars += Math.Max(0, contextSizeDiagnostics.TotalEstimatedPromptChars);
                bucket.ContextSamplesCount++;
            }

            bucket.LastLatencyMilliseconds = Math.Max(0, elapsedMilliseconds);
            bucket.LastHttpStatusCode = (int)HttpStatusCode.OK;
            bucket.RecentMinuteRequests.Enqueue(now);
            bucket.DailyRequestTimestamps.Enqueue(now);

            var hasAnyUsageValue = usage is not null &&
                                   (usage.PromptTokenCount.HasValue ||
                                    usage.CandidatesTokenCount.HasValue ||
                                    usage.ThoughtsTokenCount.HasValue ||
                                    usage.TotalTokenCount.HasValue);

            if (hasAnyUsageValue)
            {
                var prompt = Math.Max(0, usage!.PromptTokenCount ?? 0);
                var output = Math.Max(0, usage.CandidatesTokenCount ?? 0);
                var thought = Math.Max(0, usage.ThoughtsTokenCount ?? 0);
                var total = usage.TotalTokenCount.HasValue
                    ? Math.Max(0, usage.TotalTokenCount.Value)
                    : prompt + output + thought;

                bucket.TotalPromptTokens += prompt;
                bucket.TotalOutputTokens += output;
                bucket.TotalThinkingTokens += thought;
                bucket.TotalTokens += total;

                bucket.RecentMinuteTokenEvents.Enqueue((now, total));
            }
            else
            {
                // Keep unknown usage distinct instead of fabricating zero token counts.
                bucket.UnknownUsageResponses++;
                bucket.RecentMinuteTokenEvents.Enqueue((now, Math.Max(0, fallbackEstimatedTokens)));
            }
        }
    }

    public void RecordFailure(
        string modelId,
        string displayLabelTr,
        int? httpStatusCode,
        long elapsedMilliseconds,
        bool isFallbackInvocation)
    {
        var now = _clock();
        lock (_gate)
        {
            var bucket = GetOrCreateLocked(modelId, displayLabelTr);
            PruneWindows(bucket, now);

            bucket.TotalRequests++;
            bucket.FailedRequests++;
            if (isFallbackInvocation)
            {
                bucket.FallbackInvocations++;
            }

            bucket.LastLatencyMilliseconds = Math.Max(0, elapsedMilliseconds);
            bucket.LastHttpStatusCode = httpStatusCode;
            bucket.RecentMinuteRequests.Enqueue(now);
            bucket.DailyRequestTimestamps.Enqueue(now);
        }
    }

    public AdvisorUsageReport GetReport()
    {
        var now = _clock();
        lock (_gate)
        {
            var snapshots = new List<ModelUsageCounterSnapshot>(_buckets.Count);
            foreach (var bucket in _buckets.Values)
            {
                PruneWindows(bucket, now);
                snapshots.Add(new ModelUsageCounterSnapshot(
                    ModelId: bucket.ModelId,
                    DisplayLabelTr: bucket.DisplayLabelTr,
                    TotalRequests: bucket.TotalRequests,
                    SuccessfulRequests: bucket.SuccessfulRequests,
                    FailedRequests: bucket.FailedRequests,
                    FallbackInvocations: bucket.FallbackInvocations,
                    TotalPromptTokens: bucket.TotalPromptTokens,
                    TotalOutputTokens: bucket.TotalOutputTokens,
                    TotalThinkingTokens: bucket.TotalThinkingTokens,
                    TotalTokens: bucket.TotalTokens,
                    UnknownUsageResponses: bucket.UnknownUsageResponses,
                    RecentMinuteRequestCount: bucket.RecentMinuteRequests.Count,
                    RecentMinuteEstimatedTokens: SumTokens(bucket.RecentMinuteTokenEvents),
                    MaxRequestsPerMinute: bucket.Budget.MaxRequestsPerMinute,
                    MaxTokensPerMinute: bucket.Budget.MaxTokensPerMinute,
                    MaxRequestsPerDay: bucket.Budget.MaxRequestsPerDay,
                    LastLatencyMilliseconds: bucket.LastLatencyMilliseconds,
                    LastHttpStatusCode: bucket.LastHttpStatusCode,
                    IsLocalApplicationEstimate: true,
                    AverageEstimatedPromptChars: bucket.ContextSamplesCount > 0 ? bucket.TotalEstimatedPromptChars / bucket.ContextSamplesCount : 0,
                    LastContextSizeDiagnostics: bucket.LastContextSizeDiagnostics));
            }

            return new AdvisorUsageReport(
                GeneratedAtUtc: now,
                IsLocalApplicationEstimate: true,
                EstimateNoticeTr: LocalEstimateNoticeTr,
                Models: snapshots);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var bucket in _buckets.Values)
            {
                bucket.ConcurrencyGate.Dispose();
            }
            _buckets.Clear();
        }
    }

    private ModelBucket GetOrCreateLocked(string modelId, string displayLabelTr)
    {
        if (!_buckets.TryGetValue(modelId, out var bucket))
        {
            bucket = new ModelBucket(modelId, displayLabelTr, new ModelRateLimitBudget());
            _buckets[modelId] = bucket;
        }
        return bucket;
    }

    private static void PruneWindows(ModelBucket bucket, DateTimeOffset now)
    {
        var minuteCutoff = now.AddSeconds(-60);
        while (bucket.RecentMinuteRequests.Count > 0 && bucket.RecentMinuteRequests.Peek() < minuteCutoff)
        {
            bucket.RecentMinuteRequests.Dequeue();
        }

        while (bucket.RecentMinuteTokenEvents.Count > 0 && bucket.RecentMinuteTokenEvents.Peek().Timestamp < minuteCutoff)
        {
            bucket.RecentMinuteTokenEvents.Dequeue();
        }

        var dayCutoff = now.AddHours(-24);
        while (bucket.DailyRequestTimestamps.Count > 0 && bucket.DailyRequestTimestamps.Peek() < dayCutoff)
        {
            bucket.DailyRequestTimestamps.Dequeue();
        }
    }

    private static int SumTokens(Queue<(DateTimeOffset Timestamp, int Tokens)> queue)
    {
        var total = 0;
        foreach (var item in queue)
        {
            total += item.Tokens;
        }
        return total;
    }

    private static ModelRateLimitBudget NormalizeBudget(ModelRateLimitBudget budget)
    {
        var b = budget ?? new ModelRateLimitBudget();
        return new ModelRateLimitBudget
        {
            MaxRequestsPerMinute = Math.Clamp(b.MaxRequestsPerMinute, 1, 1000),
            MaxTokensPerMinute = Math.Clamp(b.MaxTokensPerMinute, 500, 10_000_000),
            MaxRequestsPerDay = Math.Clamp(b.MaxRequestsPerDay, 1, 1_000_000),
            MaxConcurrentRequests = Math.Clamp(b.MaxConcurrentRequests, 1, 8)
        };
    }

    private sealed class ModelBucket
    {
        public string ModelId { get; }
        public string DisplayLabelTr { get; }
        public ModelRateLimitBudget Budget { get; }
        public SemaphoreSlim ConcurrencyGate { get; }
        public Queue<DateTimeOffset> RecentMinuteRequests { get; } = new();
        public Queue<(DateTimeOffset Timestamp, int Tokens)> RecentMinuteTokenEvents { get; } = new();
        public Queue<DateTimeOffset> DailyRequestTimestamps { get; } = new();
        public long TotalRequests;
        public long SuccessfulRequests;
        public long FailedRequests;
        public long FallbackInvocations;
        public long TotalPromptTokens;
        public long TotalOutputTokens;
        public long TotalThinkingTokens;
        public long TotalTokens;
        public long UnknownUsageResponses;
        public long LastLatencyMilliseconds;
        public int? LastHttpStatusCode;
        public long TotalEstimatedPromptChars;
        public long ContextSamplesCount;
        public AdvisorContextSizeDiagnostics? LastContextSizeDiagnostics;

        public ModelBucket(string modelId, string displayLabelTr, ModelRateLimitBudget budget)
        {
            ModelId = modelId;
            DisplayLabelTr = displayLabelTr;
            Budget = budget;
            ConcurrencyGate = new SemaphoreSlim(budget.MaxConcurrentRequests, budget.MaxConcurrentRequests);
        }
    }

    private sealed class ReleaseHandle : IDisposable
    {
        private SemaphoreSlim? _gate;

        public ReleaseHandle(SemaphoreSlim gate)
        {
            _gate = gate;
        }

        public void Dispose()
        {
            var g = Interlocked.Exchange(ref _gate, null);
            g?.Release();
        }
    }
}
