using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CalradiaAI.GameBridge
{
    public sealed class CompanionAdvisorStatusResult
    {
        public bool BackendReachable { get; }
        public bool IsReady { get; }
        public string ProviderName { get; }
        public string ModelName { get; }
        public string StatusMessageTr { get; }
        public string ContextStatusLabelTr { get; }
        public string ContextStatusKind { get; }
        public bool HasActiveCampaign { get; }
        public bool IsStale { get; }
        public bool IsDemo { get; }
        public string ConnectionStatus { get; }
        public string PrivacyNoticeTr { get; }
        public long HistoryVersion { get; }
        public bool ApiKeyConfigured { get; }
        public string ApiKeySource { get; }

        public CompanionAdvisorStatusResult(
            bool backendReachable,
            bool isReady,
            string providerName,
            string modelName,
            string statusMessageTr,
            string contextStatusLabelTr,
            string contextStatusKind,
            bool hasActiveCampaign,
            bool isStale,
            bool isDemo,
            string connectionStatus,
            string privacyNoticeTr,
            long historyVersion = 0,
            bool apiKeyConfigured = false,
            string apiKeySource = "None")
        {
            BackendReachable = backendReachable;
            IsReady = isReady;
            ProviderName = providerName ?? "Gemma 4 26B + Flash-Lite";
            ModelName = modelName ?? "gemma-4-26b-a4b-it + gemini-3.5-flash-lite";
            StatusMessageTr = statusMessageTr ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ContextStatusKind = contextStatusKind ?? "Neutral";
            HasActiveCampaign = hasActiveCampaign;
            IsStale = isStale;
            IsDemo = isDemo;
            ConnectionStatus = connectionStatus ?? "waiting";
            PrivacyNoticeTr = privacyNoticeTr ?? CompanionAdvisorClient.DefaultPrivacyNoticeTr;
            HistoryVersion = historyVersion;
            ApiKeyConfigured = apiKeyConfigured;
            ApiKeySource = string.IsNullOrWhiteSpace(apiKeySource) ? "None" : apiKeySource;
        }
    }

    public sealed class CompanionApiKeyActionResult
    {
        public bool BackendReachable { get; }
        public bool Succeeded { get; }
        public bool ApiKeyConfigured { get; }
        public string ApiKeySource { get; }
        public string MessageTr { get; }

        public CompanionApiKeyActionResult(
            bool backendReachable,
            bool succeeded,
            bool apiKeyConfigured,
            string apiKeySource,
            string messageTr)
        {
            BackendReachable = backendReachable;
            Succeeded = succeeded;
            ApiKeyConfigured = apiKeyConfigured;
            ApiKeySource = string.IsNullOrWhiteSpace(apiKeySource) ? "None" : apiKeySource;
            MessageTr = messageTr ?? string.Empty;
        }
    }

    public sealed class CompanionAdvisorAskResult
    {
        public bool Succeeded { get; }
        public string Answer { get; }
        public string ErrorMessageTr { get; }
        public string ContextStatusLabelTr { get; }
        public string ContextStatusKind { get; }
        public long ElapsedMilliseconds { get; }
        public string PrivacyNoticeTr { get; }
        public string InteractionId { get; }
        public long HistoryVersion { get; }
        public string ModelLabelTr { get; }
        public bool UsedFallback { get; }

        public CompanionAdvisorAskResult(
            bool succeeded,
            string answer,
            string errorMessageTr,
            string contextStatusLabelTr,
            string contextStatusKind,
            long elapsedMilliseconds,
            string privacyNoticeTr,
            string interactionId = "",
            long historyVersion = 0,
            string modelLabelTr = "",
            bool usedFallback = false)
        {
            Succeeded = succeeded;
            Answer = answer ?? string.Empty;
            ErrorMessageTr = errorMessageTr ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ContextStatusKind = contextStatusKind ?? "Neutral";
            ElapsedMilliseconds = elapsedMilliseconds;
            PrivacyNoticeTr = privacyNoticeTr ?? CompanionAdvisorClient.DefaultPrivacyNoticeTr;
            InteractionId = interactionId ?? string.Empty;
            HistoryVersion = historyVersion;
            ModelLabelTr = modelLabelTr ?? string.Empty;
            UsedFallback = usedFallback;
        }
    }

    public sealed class CompanionConversationEntry
    {
        public string InteractionId { get; }
        public string Source { get; }
        public string Stage { get; }
        public string StatusLabelTr { get; }
        public string UserQuestion { get; }
        public string AssistantResponse { get; }
        public string ErrorStage { get; }
        public string ErrorMessageTr { get; }
        public string TtsWarningTr { get; }
        public string ContextStatusLabelTr { get; }
        public long ElapsedMilliseconds { get; }
        public string ResolutionSummaryTr { get; }
        public string ModelLabelTr { get; }
        public bool UsedFallback { get; }
        public string RawTranscript { get; }
        public string NormalizedInterpretation { get; }
        public string DetectedIntent { get; }
        public bool ConfirmationRequired { get; }
        public string ConfirmationPromptTr { get; }

        public CompanionConversationEntry(
            string interactionId,
            string source,
            string stage,
            string statusLabelTr,
            string userQuestion,
            string assistantResponse,
            string errorStage,
            string errorMessageTr,
            string ttsWarningTr,
            string contextStatusLabelTr,
            long elapsedMilliseconds,
            string resolutionSummaryTr = "",
            string modelLabelTr = "",
            bool usedFallback = false,
            string rawTranscript = "",
            string normalizedInterpretation = "",
            string detectedIntent = "",
            bool confirmationRequired = false,
            string confirmationPromptTr = "")
        {
            InteractionId = interactionId ?? string.Empty;
            Source = string.IsNullOrWhiteSpace(source) ? "Yazılı" : source;
            Stage = stage ?? string.Empty;
            StatusLabelTr = statusLabelTr ?? string.Empty;
            UserQuestion = userQuestion ?? string.Empty;
            AssistantResponse = assistantResponse ?? string.Empty;
            ErrorStage = errorStage ?? string.Empty;
            ErrorMessageTr = errorMessageTr ?? string.Empty;
            TtsWarningTr = ttsWarningTr ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ElapsedMilliseconds = elapsedMilliseconds;
            ResolutionSummaryTr = resolutionSummaryTr ?? string.Empty;
            ModelLabelTr = modelLabelTr ?? string.Empty;
            UsedFallback = usedFallback;
            RawTranscript = rawTranscript ?? string.Empty;
            NormalizedInterpretation = normalizedInterpretation ?? string.Empty;
            DetectedIntent = detectedIntent ?? string.Empty;
            ConfirmationRequired = confirmationRequired;
            ConfirmationPromptTr = confirmationPromptTr ?? string.Empty;
        }
    }

    public sealed class CompanionConversationHistoryResult
    {
        public bool BackendReachable { get; }
        public long Version { get; }
        public CompanionConversationEntry[] Entries { get; }

        public CompanionConversationHistoryResult(
            bool backendReachable,
            long version,
            CompanionConversationEntry[] entries)
        {
            BackendReachable = backendReachable;
            Version = version;
            Entries = entries ?? Array.Empty<CompanionConversationEntry>();
        }
    }

    public sealed class CompanionVoiceStatusResult
    {
        public bool BackendReachable { get; }
        public string State { get; }
        public string StatusLabelTr { get; }
        public string SessionId { get; }
        public long Sequence { get; }
        public bool IsBusy { get; }
        public bool IsRecording { get; }
        public bool MicrophoneAvailable { get; }
        public int SelectedMicIndex { get; }
        public string MicrophoneName { get; }
        public string[] AvailableMicrophoneNames { get; }
        public bool WhisperAvailable { get; }
        public string WhisperStatusCode { get; }
        public string WhisperStatusTr { get; }
        public bool PiperAvailable { get; }
        public string PiperStatusTr { get; }
        public string ResolvedSpeechRoot { get; }
        public string WhisperExePath { get; }
        public bool WhisperExeExists { get; }
        public string WhisperModelPath { get; }
        public bool WhisperModelExists { get; }
        public string PiperExePath { get; }
        public bool PiperExeExists { get; }
        public string PiperVoicePath { get; }
        public bool PiperVoiceExists { get; }
        public int MaxDurationSeconds { get; }
        public bool UseCampaignContext { get; }
        public bool SpeakAnswer { get; }
        public string Transcript { get; }
        public string Answer { get; }
        public string ContextStatusLabelTr { get; }
        public string ContextStatusKind { get; }
        public long ElapsedMilliseconds { get; }
        public string ErrorMessageTr { get; }
        public string TtsWarningTr { get; }
        public string PrivacyNoticeTr { get; }
        public long HistoryVersion { get; }
        public string ErrorStage { get; }
        public string NormalizedInterpretation { get; }
        public bool ConfirmationRequired { get; }
        public string ConfirmationPromptTr { get; }
        public string PendingConfirmationSessionId { get; }

        public CompanionVoiceStatusResult(
            bool backendReachable,
            string state,
            string statusLabelTr,
            string sessionId,
            long sequence,
            bool isBusy,
            bool isRecording,
            bool microphoneAvailable,
            string microphoneName,
            bool whisperAvailable,
            bool piperAvailable,
            int maxDurationSeconds,
            bool useCampaignContext,
            bool speakAnswer,
            string transcript,
            string answer,
            string contextStatusLabelTr,
            string contextStatusKind,
            long elapsedMilliseconds,
            string errorMessageTr,
            string ttsWarningTr,
            string privacyNoticeTr,
            int selectedMicIndex = 0,
            string[] availableMicrophoneNames = null,
            string whisperStatusCode = "",
            string whisperStatusTr = "",
            string piperStatusTr = "",
            string resolvedSpeechRoot = "",
            string whisperExePath = "",
            bool whisperExeExists = false,
            string whisperModelPath = "",
            bool whisperModelExists = false,
            string piperExePath = "",
            bool piperExeExists = false,
            string piperVoicePath = "",
            bool piperVoiceExists = false,
            long historyVersion = 0,
            string errorStage = "",
            string normalizedInterpretation = "",
            bool confirmationRequired = false,
            string confirmationPromptTr = "",
            string pendingConfirmationSessionId = "")
        {
            BackendReachable = backendReachable;
            State = state ?? "Idle";
            StatusLabelTr = statusLabelTr ?? "Hazır";
            SessionId = sessionId ?? string.Empty;
            Sequence = sequence;
            IsBusy = isBusy;
            IsRecording = isRecording;
            MicrophoneAvailable = microphoneAvailable;
            SelectedMicIndex = selectedMicIndex;
            MicrophoneName = microphoneName ?? string.Empty;
            AvailableMicrophoneNames = availableMicrophoneNames ?? Array.Empty<string>();
            WhisperAvailable = whisperAvailable;
            WhisperStatusCode = string.IsNullOrWhiteSpace(whisperStatusCode)
                ? (whisperAvailable ? "Ready" : "ModelMissing")
                : whisperStatusCode;
            WhisperStatusTr = string.IsNullOrWhiteSpace(whisperStatusTr)
                ? (whisperAvailable ? "Whisper çalışmaya hazır" : "Whisper modeli bulunamadı")
                : whisperStatusTr;
            PiperAvailable = piperAvailable;
            PiperStatusTr = string.IsNullOrWhiteSpace(piperStatusTr)
                ? (piperAvailable ? "Piper hazır" : "Piper kullanılamıyor")
                : piperStatusTr;
            ResolvedSpeechRoot = resolvedSpeechRoot ?? string.Empty;
            WhisperExePath = whisperExePath ?? string.Empty;
            WhisperExeExists = whisperExeExists;
            WhisperModelPath = whisperModelPath ?? string.Empty;
            WhisperModelExists = whisperModelExists;
            PiperExePath = piperExePath ?? string.Empty;
            PiperExeExists = piperExeExists;
            PiperVoicePath = piperVoicePath ?? string.Empty;
            PiperVoiceExists = piperVoiceExists;
            MaxDurationSeconds = maxDurationSeconds;
            UseCampaignContext = useCampaignContext;
            SpeakAnswer = speakAnswer;
            Transcript = transcript ?? string.Empty;
            Answer = answer ?? string.Empty;
            ContextStatusLabelTr = contextStatusLabelTr ?? string.Empty;
            ContextStatusKind = contextStatusKind ?? "Neutral";
            ElapsedMilliseconds = elapsedMilliseconds;
            ErrorMessageTr = errorMessageTr ?? string.Empty;
            TtsWarningTr = ttsWarningTr ?? string.Empty;
            PrivacyNoticeTr = privacyNoticeTr ?? CompanionAdvisorClient.DefaultPrivacyNoticeTr;
            HistoryVersion = historyVersion;
            ErrorStage = errorStage ?? string.Empty;
            NormalizedInterpretation = normalizedInterpretation ?? string.Empty;
            ConfirmationRequired = confirmationRequired;
            ConfirmationPromptTr = confirmationPromptTr ?? string.Empty;
            PendingConfirmationSessionId = pendingConfirmationSessionId ?? string.Empty;
        }
    }

    public sealed class CompanionMicTestResult
    {
        public bool BackendReachable { get; }
        public bool Succeeded { get; }
        public bool HasAudibleInput { get; }
        public double PeakPercent { get; }
        public string MessageTr { get; }

        public CompanionMicTestResult(
            bool backendReachable,
            bool succeeded,
            bool hasAudibleInput,
            double peakPercent,
            string messageTr)
        {
            BackendReachable = backendReachable;
            Succeeded = succeeded;
            HasAudibleInput = hasAudibleInput;
            PeakPercent = peakPercent;
            MessageTr = messageTr ?? string.Empty;
        }
    }

    public sealed class CompanionVoiceConfigApplyResult
    {
        public bool BackendReachable { get; }
        public bool Applied { get; }
        public bool DeferredUntilIdle { get; }
        public string MessageTr { get; }

        public CompanionVoiceConfigApplyResult(
            bool backendReachable,
            bool applied,
            bool deferredUntilIdle,
            string messageTr)
        {
            BackendReachable = backendReachable;
            Applied = applied;
            DeferredUntilIdle = deferredUntilIdle;
            MessageTr = messageTr ?? string.Empty;
        }
    }

    public sealed class CompanionVoiceActionResult
    {
        public bool BackendReachable { get; }
        public bool Accepted { get; }
        public bool AlreadyRecording { get; }
        public string State { get; }
        public string StatusLabelTr { get; }
        public string SessionId { get; }
        public long Sequence { get; }
        public string ErrorMessageTr { get; }
        public long HistoryVersion { get; }

        public CompanionVoiceActionResult(
            bool backendReachable,
            bool accepted,
            bool alreadyRecording,
            string state,
            string statusLabelTr,
            string sessionId,
            long sequence,
            string errorMessageTr,
            long historyVersion = 0)
        {
            BackendReachable = backendReachable;
            Accepted = accepted;
            AlreadyRecording = alreadyRecording;
            State = state ?? "Idle";
            StatusLabelTr = statusLabelTr ?? "Hazır";
            SessionId = sessionId ?? string.Empty;
            Sequence = sequence;
            ErrorMessageTr = errorMessageTr ?? string.Empty;
            HistoryVersion = historyVersion;
        }
    }

    public interface ICompanionAdvisorClient
    {
        Task<CompanionAdvisorStatusResult> GetStatusAsync(CancellationToken cancellationToken);
        Task<CompanionAdvisorAskResult> AskAsync(string question, bool useCampaignContext, CancellationToken cancellationToken);
        Task<CompanionConversationHistoryResult> GetConversationHistoryAsync(CancellationToken cancellationToken);
        Task<bool> ClearHistoryAsync(CancellationToken cancellationToken);
        Task<bool> ApplyAdvisorConfigAsync(string routingMode, CancellationToken cancellationToken);

        Task<CompanionVoiceStatusResult> GetVoiceStatusAsync(CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> StartVoiceRecordingAsync(
            bool useCampaignContext,
            bool speakAnswer,
            int maxDurationSeconds,
            CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> StopVoiceRecordingAsync(string sessionId, CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> StopVoicePlaybackAsync(CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> ConfirmVoiceInterpretationAsync(string sessionId, CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> RejectVoiceInterpretationAsync(string sessionId, CancellationToken cancellationToken);
        Task<CompanionVoiceActionResult> CancelVoiceAsync(CancellationToken cancellationToken);
        Task<CompanionVoiceConfigApplyResult> ApplyVoiceConfigAsync(
            AdvisorOverlayConfig config,
            bool resetPathsToDefaults,
            CancellationToken cancellationToken);
        Task<CompanionMicTestResult> TestMicrophoneAsync(CancellationToken cancellationToken);
        Task<CompanionApiKeyActionResult> SaveApiKeyAsync(string apiKey, CancellationToken cancellationToken);
        Task<CompanionApiKeyActionResult> DeleteApiKeyAsync(CancellationToken cancellationToken);
        Task<CompanionApiKeyActionResult> TestApiKeyAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// Loopback-only HTTP client communicating from Bannerlord's native Gauntlet overlay
    /// to the local CalradiaAI.Web companion service (http://127.0.0.1:5187).
    /// Zero external NuGet dependencies, zero retries, proxy and redirects disabled.
    /// </summary>
    public sealed class CompanionAdvisorClient : ICompanionAdvisorClient
    {
        public const string DefaultBaseUrl = "http://127.0.0.1:5187";
        public const string DefaultPrivacyNoticeTr =
            "Veri bildirimi (Ücretsiz Gemini API): Soru metniniz ve etkinse ilgili kampanya bağlamı doğrudan Google Gemini API'ye gönderilir. Ücretsiz katman istem ve yanıtları Google tarafından ürün geliştirme ve insan incelemesi için kullanılabilir; hassas veya gizli bilgi paylaşmayın.";

        private static readonly TimeSpan DefaultStatusTimeout = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan DefaultAskTimeout = TimeSpan.FromSeconds(130);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly HttpClient SharedHttp = CreateLoopbackHttpClient();

        private readonly HttpClient _http;
        private readonly Uri _baseUri;
        private readonly TimeSpan _statusTimeout;
        private readonly TimeSpan _askTimeout;

        public CompanionAdvisorClient()
            : this(SharedHttp, new Uri(DefaultBaseUrl, UriKind.Absolute), DefaultStatusTimeout, DefaultAskTimeout)
        {
        }

        public CompanionAdvisorClient(
            HttpClient http,
            Uri baseUri,
            TimeSpan? statusTimeout = null,
            TimeSpan? askTimeout = null)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _baseUri = ValidateLoopbackUri(baseUri ?? throw new ArgumentNullException(nameof(baseUri)));
            _statusTimeout = statusTimeout ?? DefaultStatusTimeout;
            _askTimeout = askTimeout ?? DefaultAskTimeout;
        }

        public static Uri ValidateLoopbackUri(Uri uri)
        {
            if (!uri.IsAbsoluteUri ||
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
                (!string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("CompanionAdvisorClient yalnızca yerel http://127.0.0.1 adresine bağlanabilir.");
            }

            return uri;
        }

        public async Task<CompanionAdvisorStatusResult> GetStatusAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/status");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                    using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return CreateUnreachableStatus(
                                "Yerel CalradiaAI.Web sunucusu durum döndürmedi (HTTP " + (int)response.StatusCode + ").");
                        }

                        var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                        var fields = SimpleJsonObjectParser.ParseFlatObject(json);

                        return new CompanionAdvisorStatusResult(
                            backendReachable: true,
                            isReady: GetBool(fields, "isReady", false),
                            providerName: GetString(fields, "providerName", "Gemma 4 26B + Flash-Lite"),
                            modelName: GetString(fields, "modelName", "gemma-4-26b-a4b-it + gemini-3.5-flash-lite"),
                            statusMessageTr: GetString(fields, "statusMessageTr", "Durum alındı."),
                            contextStatusLabelTr: GetString(fields, "contextStatusLabelTr", "Kampanya bağlamı kontrol edildi."),
                            contextStatusKind: GetString(fields, "contextStatusKind", "Neutral"),
                            hasActiveCampaign: GetBool(fields, "hasActiveCampaign", false),
                            isStale: GetBool(fields, "isStale", false),
                            isDemo: GetBool(fields, "isDemo", false),
                            connectionStatus: GetString(fields, "connectionStatus", "waiting"),
                            privacyNoticeTr: GetString(fields, "privacyNoticeTr", DefaultPrivacyNoticeTr),
                            historyVersion: GetLong(fields, "historyVersion", 0),
                            apiKeyConfigured: GetBool(fields, "apiKeyConfigured", false),
                            apiKeySource: GetString(fields, "apiKeySource", "None"));
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return CreateUnreachableStatus(
                        "CalradiaAI arka plan servisi (127.0.0.1:5187) durum isteği zaman aşımına uğradı.");
                }
                catch (Exception)
                {
                    return CreateUnreachableStatus(
                        "CalradiaAI arka plan servisine (127.0.0.1:5187) ulaşılamıyor.");
                }
            }
        }

        public async Task<CompanionApiKeyActionResult> SaveApiKeyAsync(string apiKey, CancellationToken cancellationToken)
        {
            var trimmed = apiKey?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return new CompanionApiKeyActionResult(true, false, false, "None", "Önce bir Gemini API anahtarı yapıştır.");
            }

            var escapedKey = trimmed.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var payload = "{\"apiKey\":\"" + escapedKey + "\"}";
            var uri = new Uri(_baseUri, "/api/advisor/api-key");
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(payload, Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                            return new CompanionApiKeyActionResult(
                                backendReachable: true,
                                succeeded: response.IsSuccessStatusCode && GetBool(fields, "saved", false),
                                apiKeyConfigured: GetBool(fields, "apiKeyConfigured", false),
                                apiKeySource: GetString(fields, "apiKeySource", "None"),
                                messageTr: GetString(fields, "messageTr", response.IsSuccessStatusCode ? "Kaydedildi." : "API anahtarı kaydedilemedi."));
                        }
                    }
                }
                catch (Exception)
                {
                    return new CompanionApiKeyActionResult(false, false, false, "None", "CalradiaAI arka plan servisine ulaşılamıyor.");
                }
            }
        }

        public async Task<CompanionApiKeyActionResult> DeleteApiKeyAsync(CancellationToken cancellationToken)
        {
            var uri = new Uri(_baseUri, "/api/advisor/api-key");
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Delete, uri))
                    using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                    {
                        var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                        var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                        return new CompanionApiKeyActionResult(
                            backendReachable: true,
                            succeeded: response.IsSuccessStatusCode && GetBool(fields, "deleted", false),
                            apiKeyConfigured: GetBool(fields, "apiKeyConfigured", false),
                            apiKeySource: GetString(fields, "apiKeySource", "None"),
                            messageTr: GetString(fields, "messageTr", "API anahtarı silindi."));
                    }
                }
                catch (Exception)
                {
                    return new CompanionApiKeyActionResult(false, false, false, "None", "CalradiaAI arka plan servisine ulaşılamıyor.");
                }
            }
        }

        public async Task<CompanionApiKeyActionResult> TestApiKeyAsync(CancellationToken cancellationToken)
        {
            var uri = new Uri(_baseUri, "/api/advisor/api-key/test");
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent("{}", Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                            return new CompanionApiKeyActionResult(
                                backendReachable: true,
                                succeeded: response.IsSuccessStatusCode && GetBool(fields, "succeeded", false),
                                apiKeyConfigured: GetBool(fields, "apiKeyConfigured", false),
                                apiKeySource: GetString(fields, "apiKeySource", "None"),
                                messageTr: GetString(fields, "messageTr", "Bağlantı testi tamamlandı."));
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    return new CompanionApiKeyActionResult(true, false, true, "Unknown", "Bağlantı testi zaman aşımına uğradı.");
                }
                catch (Exception)
                {
                    return new CompanionApiKeyActionResult(false, false, false, "None", "CalradiaAI arka plan servisine ulaşılamıyor.");
                }
            }
        }

        public async Task<CompanionAdvisorAskResult> AskAsync(
            string question,
            bool useCampaignContext,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(question))
            {
                return new CompanionAdvisorAskResult(
                    false,
                    string.Empty,
                    "Önce bir soru yaz.",
                    string.Empty,
                    "Warning",
                    0,
                    DefaultPrivacyNoticeTr);
            }

            var payload = BuildAskRequestJson(question.Trim(), useCampaignContext);
            var uri = new Uri(_baseUri, "/api/advisor/ask");

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_askTimeout);
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(payload, Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);

                            var succeeded = response.IsSuccessStatusCode && GetBool(fields, "succeeded", false);
                            var answer = GetString(fields, "answer", string.Empty);
                            var errorTr = GetString(fields, "errorMessageTr", string.Empty);
                            var ctxLabel = GetString(fields, "contextStatusLabelTr", string.Empty);
                            var ctxKind = GetString(fields, "contextStatusKind", "Neutral");
                            var elapsedMs = GetLong(fields, "elapsedMilliseconds", 0);
                            var privacy = GetString(fields, "privacyNoticeTr", DefaultPrivacyNoticeTr);

                            if (!succeeded && string.IsNullOrWhiteSpace(errorTr))
                            {
                                errorTr = "Danışman isteği başarısız oldu (HTTP " + (int)response.StatusCode + ").";
                            }

                            return new CompanionAdvisorAskResult(
                                succeeded,
                                answer,
                                errorTr,
                                ctxLabel,
                                ctxKind,
                                elapsedMs,
                                privacy,
                                interactionId: GetString(fields, "interactionId", string.Empty),
                                historyVersion: GetLong(fields, "historyVersion", 0),
                                modelLabelTr: GetString(fields, "modelLabelTr", string.Empty),
                                usedFallback: GetBool(fields, "usedFallback", false));
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "İstek zaman aşımına uğradı. İnternet bağlantını ve CalradiaAI.Web penceresini kontrol edip tekrar dene.",
                        string.Empty,
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
                catch (HttpRequestException)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "CalradiaAI yerel sunucusuna (127.0.0.1:5187) bağlanılamadı. CalradiaAI.Web uygulamasını başlatıp tekrar dene.",
                        "Web paneline bağlanılamadı.",
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
                catch (Exception ex)
                {
                    return new CompanionAdvisorAskResult(
                        false,
                        string.Empty,
                        "Danışman yanıtı okunamadı: " + ex.Message,
                        string.Empty,
                        "Warning",
                        0,
                        DefaultPrivacyNoticeTr);
                }
            }
        }

        public async Task<CompanionConversationHistoryResult> GetConversationHistoryAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/history");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                    using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return new CompanionConversationHistoryResult(false, 0, Array.Empty<CompanionConversationEntry>());
                        }

                        var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                        var root = SimpleJsonObjectParser.ParseFlatObject(json);
                        var version = GetLong(root, "version", 0);
                        var rawItems = SimpleJsonObjectParser.ParseArrayObjects(json, "entries");
                        var entries = new CompanionConversationEntry[rawItems.Length];
                        for (var i = 0; i < rawItems.Length; i++)
                        {
                            var f = rawItems[i];
                            entries[i] = new CompanionConversationEntry(
                                interactionId: GetString(f, "interactionId", string.Empty),
                                source: GetString(f, "source", "Yazılı"),
                                stage: GetString(f, "stage", string.Empty),
                                statusLabelTr: GetString(f, "statusLabelTr", string.Empty),
                                userQuestion: GetString(f, "userQuestion", string.Empty),
                                assistantResponse: GetString(f, "assistantResponse", string.Empty),
                                errorStage: GetString(f, "errorStage", string.Empty),
                                errorMessageTr: GetString(f, "errorMessageTr", string.Empty),
                                ttsWarningTr: GetString(f, "ttsWarningTr", string.Empty),
                                contextStatusLabelTr: GetString(f, "contextStatusLabelTr", string.Empty),
                                elapsedMilliseconds: GetLong(f, "elapsedMilliseconds", 0),
                                resolutionSummaryTr: GetString(f, "resolutionSummaryTr", string.Empty),
                                modelLabelTr: GetString(f, "modelLabelTr", string.Empty),
                                usedFallback: GetBool(f, "usedFallback", false),
                                rawTranscript: GetString(f, "rawTranscript", string.Empty),
                                normalizedInterpretation: GetString(f, "normalizedInterpretation", string.Empty),
                                detectedIntent: GetString(f, "detectedIntent", string.Empty),
                                confirmationRequired: GetBool(f, "confirmationRequired", false),
                                confirmationPromptTr: GetString(f, "confirmationPromptTr", string.Empty));
                        }

                        return new CompanionConversationHistoryResult(true, version, entries);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return new CompanionConversationHistoryResult(false, 0, Array.Empty<CompanionConversationEntry>());
                }
            }
        }

        public async Task<bool> ClearHistoryAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/clear-history");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent("{}", Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            return response.IsSuccessStatusCode;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return false;
                }
            }
        }

        public async Task<bool> ApplyAdvisorConfigAsync(string routingMode, CancellationToken cancellationToken)
        {
            var normalized = AdvisorOverlayConfig.NormalizeAdvisorRoutingMode(routingMode);
            var sb = new StringBuilder(64);
            sb.Append("{\"routingMode\":\"");
            AppendJsonEscaped(sb, normalized);
            sb.Append("\"}");
            var payload = sb.ToString();

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/advisor/config");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(payload, Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            return response.IsSuccessStatusCode;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return false;
                }
            }
        }

        public async Task<CompanionVoiceStatusResult> GetVoiceStatusAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/voice/status");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                    using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            return CreateUnreachableVoiceStatus();
                        }

                        var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                        var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                        var micNames = SimpleJsonObjectParser.ParseArrayObjectStringProperty(json, "availableMicrophones", "name");

                        return new CompanionVoiceStatusResult(
                            backendReachable: true,
                            state: GetString(fields, "state", "Idle"),
                            statusLabelTr: GetString(fields, "statusLabelTr", "Hazır"),
                            sessionId: GetString(fields, "sessionId", string.Empty),
                            sequence: GetLong(fields, "sequence", 0),
                            isBusy: GetBool(fields, "isBusy", false),
                            isRecording: GetBool(fields, "isRecording", false),
                            microphoneAvailable: GetBool(fields, "microphoneAvailable", false),
                            microphoneName: GetString(fields, "microphoneName", string.Empty),
                            whisperAvailable: GetBool(fields, "whisperAvailable", false),
                            piperAvailable: GetBool(fields, "piperAvailable", false),
                            maxDurationSeconds: (int)GetLong(fields, "maxDurationSeconds", AdvisorOverlayConfig.DefaultMaxRecordingSeconds),
                            useCampaignContext: GetBool(fields, "useCampaignContext", true),
                            speakAnswer: GetBool(fields, "speakAnswer", true),
                            transcript: GetString(fields, "transcript", string.Empty),
                            answer: GetString(fields, "answer", string.Empty),
                            contextStatusLabelTr: GetString(fields, "contextStatusLabelTr", string.Empty),
                            contextStatusKind: GetString(fields, "contextStatusKind", "Neutral"),
                            elapsedMilliseconds: GetLong(fields, "elapsedMilliseconds", 0),
                            errorMessageTr: GetString(fields, "errorMessageTr", string.Empty),
                            ttsWarningTr: GetString(fields, "ttsWarningTr", string.Empty),
                            privacyNoticeTr: GetString(fields, "privacyNoticeTr", DefaultPrivacyNoticeTr),
                            selectedMicIndex: (int)GetLong(fields, "selectedMicIndex", 0),
                            availableMicrophoneNames: micNames,
                            whisperStatusCode: GetString(fields, "whisperStatusCode", string.Empty),
                            whisperStatusTr: GetString(fields, "whisperStatusTr", string.Empty),
                            piperStatusTr: GetString(fields, "piperStatusTr", string.Empty),
                            resolvedSpeechRoot: GetString(fields, "resolvedSpeechRoot", string.Empty),
                            whisperExePath: GetString(fields, "whisperExePath", string.Empty),
                            whisperExeExists: GetBool(fields, "whisperExeExists", false),
                            whisperModelPath: GetString(fields, "whisperModelPath", string.Empty),
                            whisperModelExists: GetBool(fields, "whisperModelExists", false),
                            piperExePath: GetString(fields, "piperExePath", string.Empty),
                            piperExeExists: GetBool(fields, "piperExeExists", false),
                            piperVoicePath: GetString(fields, "piperVoicePath", string.Empty),
                            piperVoiceExists: GetBool(fields, "piperVoiceExists", false),
                            historyVersion: GetLong(fields, "historyVersion", 0),
                            errorStage: GetString(fields, "errorStage", string.Empty),
                            normalizedInterpretation: GetString(fields, "normalizedInterpretation", string.Empty),
                            confirmationRequired: GetBool(fields, "confirmationRequired", false),
                            confirmationPromptTr: GetString(fields, "confirmationPromptTr", string.Empty),
                            pendingConfirmationSessionId: GetString(fields, "pendingConfirmationSessionId", string.Empty));
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return CreateUnreachableVoiceStatus();
                }
            }
        }

        public async Task<CompanionVoiceActionResult> StartVoiceRecordingAsync(
            bool useCampaignContext,
            bool speakAnswer,
            int maxDurationSeconds,
            CancellationToken cancellationToken)
        {
            var payload = BuildVoiceStartJson(useCampaignContext, speakAnswer, maxDurationSeconds);
            return await SendVoiceActionAsync("/api/voice/start", payload, cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceActionResult> StopVoiceRecordingAsync(
            string sessionId,
            CancellationToken cancellationToken)
        {
            var payload = BuildVoiceStopJson(sessionId);
            return await SendVoiceActionAsync("/api/voice/stop", payload, cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceActionResult> StopVoicePlaybackAsync(CancellationToken cancellationToken)
        {
            return await SendVoiceActionAsync("/api/voice/stop-playback", "{}", cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceActionResult> ConfirmVoiceInterpretationAsync(string sessionId, CancellationToken cancellationToken)
        {
            var payload = BuildVoiceStopJson(sessionId);
            return await SendVoiceActionAsync("/api/voice/confirm", payload, cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceActionResult> RejectVoiceInterpretationAsync(string sessionId, CancellationToken cancellationToken)
        {
            var payload = BuildVoiceStopJson(sessionId);
            return await SendVoiceActionAsync("/api/voice/reject", payload, cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceActionResult> CancelVoiceAsync(CancellationToken cancellationToken)
        {
            return await SendVoiceActionAsync("/api/voice/cancel", "{}", cancellationToken).ConfigureAwait(false);
        }

        public async Task<CompanionVoiceConfigApplyResult> ApplyVoiceConfigAsync(
            AdvisorOverlayConfig config,
            bool resetPathsToDefaults,
            CancellationToken cancellationToken)
        {
            if (config == null)
            {
                return new CompanionVoiceConfigApplyResult(false, false, false, "Geçersiz yapılandırma.");
            }

            var payload = BuildVoiceConfigJson(config, resetPathsToDefaults);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, "/api/voice/config");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(payload, Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                            return new CompanionVoiceConfigApplyResult(
                                backendReachable: true,
                                applied: response.IsSuccessStatusCode && GetBool(fields, "applied", false),
                                deferredUntilIdle: GetBool(fields, "deferredUntilIdle", false),
                                messageTr: GetString(fields, "messageTr", "Yapılandırma güncellendi."));
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return new CompanionVoiceConfigApplyResult(false, false, false, "Web bağlantısı yok");
                }
            }
        }

        public async Task<CompanionMicTestResult> TestMicrophoneAsync(CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(TimeSpan.FromSeconds(6));
                var uri = new Uri(_baseUri, "/api/voice/test-mic");
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent("{}", Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                            var peak = 0.0;
                            if (fields.TryGetValue("peakPercent", out var pObj))
                            {
                                if (pObj is double pd) peak = pd;
                                else if (pObj is long pl) peak = pl;
                            }

                            return new CompanionMicTestResult(
                                backendReachable: true,
                                succeeded: response.IsSuccessStatusCode && GetBool(fields, "succeeded", false),
                                hasAudibleInput: GetBool(fields, "hasAudibleInput", false),
                                peakPercent: peak,
                                messageTr: GetString(fields, "messageTr", "Mikrofon testi tamamlandı."));
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return new CompanionMicTestResult(false, false, false, 0, "Web bağlantısı yok");
                }
            }
        }

        internal static string BuildVoiceConfigJson(AdvisorOverlayConfig config, bool resetPathsToDefaults)
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"micDeviceNumber\":");
            sb.Append(config.PreferredMicDeviceIndex.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"preferredMicDeviceName\":\"");
            AppendJsonEscaped(sb, config.PreferredMicDeviceName ?? string.Empty);
            sb.Append("\",\"whisperExe\":\"");
            AppendJsonEscaped(sb, config.WhisperExePath ?? string.Empty);
            sb.Append("\",\"whisperModel\":\"");
            AppendJsonEscaped(sb, config.WhisperModelPath ?? string.Empty);
            sb.Append("\",\"piperExe\":\"");
            AppendJsonEscaped(sb, config.PiperExePath ?? string.Empty);
            sb.Append("\",\"piperVoice\":\"");
            AppendJsonEscaped(sb, config.PiperVoicePath ?? string.Empty);
            sb.Append("\",\"maxSpeechSeconds\":");
            sb.Append(config.MaxRecordingSeconds.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"resetPathsToDefaults\":");
            sb.Append(resetPathsToDefaults ? "true" : "false");
            sb.Append('}');
            return sb.ToString();
        }

        private async Task<CompanionVoiceActionResult> SendVoiceActionAsync(
            string relativePath,
            string jsonPayload,
            CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linked.CancelAfter(_statusTimeout);
                var uri = new Uri(_baseUri, relativePath);
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
                    {
                        request.Content = new StringContent(jsonPayload, Utf8NoBom, "application/json");
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token).ConfigureAwait(false))
                        {
                            var json = await ReadUtf8StringAsync(response.Content).ConfigureAwait(false);
                            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
                            var accepted = response.IsSuccessStatusCode && GetBool(fields, "accepted", false);
                            var state = GetString(fields, "state", accepted ? "Idle" : "Error");
                            var label = GetString(fields, "statusLabelTr", accepted ? "Hazır" : "Web bağlantısı yok");
                            var errorTr = GetString(fields, "errorMessageTr", string.Empty);

                            return new CompanionVoiceActionResult(
                                backendReachable: true,
                                accepted: accepted,
                                alreadyRecording: GetBool(fields, "alreadyRecording", false),
                                state: state,
                                statusLabelTr: label,
                                sessionId: GetString(fields, "sessionId", string.Empty),
                                sequence: GetLong(fields, "sequence", 0),
                                errorMessageTr: errorTr,
                                historyVersion: GetLong(fields, "historyVersion", 0));
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return new CompanionVoiceActionResult(
                        backendReachable: false,
                        accepted: false,
                        alreadyRecording: false,
                        state: "Error",
                        statusLabelTr: "Web bağlantısı yok",
                        sessionId: string.Empty,
                        sequence: 0,
                        errorMessageTr: "Web bağlantısı yok");
                }
            }
        }

        internal static string BuildVoiceStartJson(bool useCampaignContext, bool speakAnswer, int maxDurationSeconds)
        {
            var sb = new StringBuilder(96);
            sb.Append("{\"useCampaignContext\":");
            sb.Append(useCampaignContext ? "true" : "false");
            sb.Append(",\"speakAnswer\":");
            sb.Append(speakAnswer ? "true" : "false");
            sb.Append(",\"maxDurationSeconds\":");
            sb.Append(maxDurationSeconds.ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        internal static string BuildVoiceStopJson(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return "{}";
            }

            var sb = new StringBuilder(sessionId.Length + 24);
            sb.Append("{\"sessionId\":\"");
            AppendJsonEscaped(sb, sessionId);
            sb.Append("\"}");
            return sb.ToString();
        }

        private static CompanionVoiceStatusResult CreateUnreachableVoiceStatus()
        {
            return new CompanionVoiceStatusResult(
                backendReachable: false,
                state: "Error",
                statusLabelTr: "Web bağlantısı yok",
                sessionId: string.Empty,
                sequence: 0,
                isBusy: false,
                isRecording: false,
                microphoneAvailable: false,
                microphoneName: string.Empty,
                whisperAvailable: false,
                piperAvailable: false,
                maxDurationSeconds: AdvisorOverlayConfig.DefaultMaxRecordingSeconds,
                useCampaignContext: true,
                speakAnswer: true,
                transcript: string.Empty,
                answer: string.Empty,
                contextStatusLabelTr: string.Empty,
                contextStatusKind: "Warning",
                elapsedMilliseconds: 0,
                errorMessageTr: "Web bağlantısı yok",
                ttsWarningTr: string.Empty,
                privacyNoticeTr: DefaultPrivacyNoticeTr);
        }

        internal static string BuildAskRequestJson(string question, bool useCampaignContext)
        {
            var sb = new StringBuilder(question.Length + 64);
            sb.Append("{\"question\":\"");
            AppendJsonEscaped(sb, question);
            sb.Append("\",\"useCampaignContext\":");
            sb.Append(useCampaignContext ? "true" : "false");
            sb.Append('}');
            return sb.ToString();
        }

        private static CompanionAdvisorStatusResult CreateUnreachableStatus(string messageTr)
        {
            return new CompanionAdvisorStatusResult(
                backendReachable: false,
                isReady: false,
                providerName: "Gemma 4 26B + Flash-Lite",
                modelName: "gemma-4-26b-a4b-it + gemini-3.5-flash-lite",
                statusMessageTr: messageTr,
                contextStatusLabelTr: "Yerel CalradiaAI.Web sunucusuna ulaşılamıyor.",
                contextStatusKind: "Warning",
                hasActiveCampaign: false,
                isStale: false,
                isDemo: false,
                connectionStatus: "disconnected",
                privacyNoticeTr: DefaultPrivacyNoticeTr);
        }

        private static async Task<string> ReadUtf8StringAsync(HttpContent content)
        {
            if (content == null)
            {
                return string.Empty;
            }

            var bytes = await content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            // Explicitly decode as UTF-8 regardless of .NET Framework 4.7.2 HttpContent charset defaults.
            return Encoding.UTF8.GetString(bytes);
        }

        private static HttpClient CreateLoopbackHttpClient()
        {
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false
            };

            return new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        private static void AppendJsonEscaped(StringBuilder sb, string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
        }

        private static string GetString(Dictionary<string, object> fields, string key, string fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is string s)
            {
                return s;
            }

            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> fields, string key, bool fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is bool b)
            {
                return b;
            }

            return fallback;
        }

        private static long GetLong(Dictionary<string, object> fields, string key, long fallback)
        {
            if (fields.TryGetValue(key, out var val) && val is long l)
            {
                return l;
            }

            return fallback;
        }
    }

    /// <summary>
    /// Minimal RFC 8259 flat JSON object parser with zero external NuGet dependencies
    /// for netstandard2.0 Bannerlord module compatibility.
    /// </summary>
    internal static class SimpleJsonObjectParser
    {
        public static Dictionary<string, object> ParseFlatObject(string json)
        {
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }

            var index = 0;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != '{')
            {
                return result;
            }

            index++; // '{'

            while (index < json.Length)
            {
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] == '}')
                {
                    break;
                }

                if (json[index] == ',')
                {
                    index++;
                    continue;
                }

                if (json[index] != '"')
                {
                    break;
                }

                var key = ReadJsonString(json, ref index);
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] != ':')
                {
                    break;
                }

                index++; // ':'
                SkipWhitespace(json, ref index);
                var value = ReadJsonValue(json, ref index);
                if (key != null)
                {
                    result[key] = value;
                }
            }

            return result;
        }

        public static Dictionary<string, object>[] ParseArrayObjects(string json, string arrayKey)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(arrayKey))
            {
                return Array.Empty<Dictionary<string, object>>();
            }

            var needle = "\"" + arrayKey + "\"";
            var keyIdx = json.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
            {
                return Array.Empty<Dictionary<string, object>>();
            }

            var index = keyIdx + needle.Length;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != ':') return Array.Empty<Dictionary<string, object>>();
            index++;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != '[') return Array.Empty<Dictionary<string, object>>();
            index++;

            var results = new List<Dictionary<string, object>>();
            while (index < json.Length)
            {
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] == ']') break;
                if (json[index] == ',')
                {
                    index++;
                    continue;
                }

                if (json[index] != '{') break;
                var objStart = index;
                SkipNested(json, ref index);
                var objSlice = json.Substring(objStart, index - objStart);
                results.Add(ParseFlatObject(objSlice));
            }

            return results.ToArray();
        }

        public static string[] ParseArrayObjectStringProperty(string json, string arrayKey, string propertyKey)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(arrayKey) || string.IsNullOrWhiteSpace(propertyKey))
            {
                return Array.Empty<string>();
            }

            var needle = "\"" + arrayKey + "\"";
            var keyIdx = json.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
            {
                return Array.Empty<string>();
            }

            var index = keyIdx + needle.Length;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != ':') return Array.Empty<string>();
            index++;
            SkipWhitespace(json, ref index);
            if (index >= json.Length || json[index] != '[') return Array.Empty<string>();
            index++;

            var results = new List<string>();
            while (index < json.Length)
            {
                SkipWhitespace(json, ref index);
                if (index >= json.Length || json[index] == ']') break;
                if (json[index] == ',')
                {
                    index++;
                    continue;
                }

                if (json[index] != '{') break;
                var objStart = index;
                SkipNested(json, ref index);
                var objSlice = json.Substring(objStart, index - objStart);
                var fields = ParseFlatObject(objSlice);
                if (fields.TryGetValue(propertyKey, out var val) && val is string s && !string.IsNullOrWhiteSpace(s))
                {
                    results.Add(s);
                }
            }

            return results.ToArray();
        }

        private static object ReadJsonValue(string json, ref int index)
        {
            if (index >= json.Length)
            {
                return null;
            }

            var ch = json[index];
            if (ch == '"')
            {
                return ReadJsonString(json, ref index);
            }

            if (ch == 't' && StartsWithLiteral(json, index, "true"))
            {
                index += 4;
                return true;
            }

            if (ch == 'f' && StartsWithLiteral(json, index, "false"))
            {
                index += 5;
                return false;
            }

            if (ch == 'n' && StartsWithLiteral(json, index, "null"))
            {
                index += 4;
                return null;
            }

            if (ch == '{' || ch == '[')
            {
                SkipNested(json, ref index);
                return null;
            }

            var start = index;
            while (index < json.Length && json[index] != ',' && json[index] != '}' && !char.IsWhiteSpace(json[index]))
            {
                index++;
            }

            var token = json.Substring(start, index - start);
            if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
            {
                return longVal;
            }

            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal))
            {
                return dblVal;
            }

            return token;
        }

        private static string ReadJsonString(string json, ref int index)
        {
            if (index >= json.Length || json[index] != '"')
            {
                return null;
            }

            index++; // opening quote
            var sb = new StringBuilder();
            while (index < json.Length)
            {
                var ch = json[index++];
                if (ch == '"')
                {
                    return sb.ToString();
                }

                if (ch == '\\' && index < json.Length)
                {
                    var esc = json[index++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 <= json.Length)
                            {
                                var hex = json.Substring(index, 4);
                                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                {
                                    sb.Append((char)code);
                                    index += 4;
                                }
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static void SkipNested(string json, ref int index)
        {
            var depth = 0;
            var inString = false;
            while (index < json.Length)
            {
                var ch = json[index++];
                if (inString)
                {
                    if (ch == '\\' && index < json.Length)
                    {
                        index++;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                }
                else if (ch == '{' || ch == '[')
                {
                    depth++;
                }
                else if (ch == '}' || ch == ']')
                {
                    depth--;
                    if (depth <= 0)
                    {
                        return;
                    }
                }
            }
        }

        private static bool StartsWithLiteral(string json, int index, string literal)
        {
            if (index + literal.Length > json.Length)
            {
                return false;
            }

            return string.Compare(json, index, literal, 0, literal.Length, StringComparison.Ordinal) == 0;
        }

        private static void SkipWhitespace(string json, ref int index)
        {
            while (index < json.Length && char.IsWhiteSpace(json[index]))
            {
                index++;
            }
        }
    }
}
