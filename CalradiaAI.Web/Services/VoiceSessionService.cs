using System.Diagnostics;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Speech;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalradiaAI.Web.Services;

public enum VoiceSessionState
{
    Idle,
    Recording,
    Stopping,
    Transcribing,
    AwaitingConfirmation,
    Thinking,
    Speaking,
    Cancelled,
    Error
}

public sealed record VoiceStartRequest(
    bool UseCampaignContext = true,
    bool SpeakAnswer = true,
    int? MaxDurationSeconds = null);

public sealed record VoiceRuntimeConfigRequest(
    int? MicDeviceNumber = null,
    string? PreferredMicDeviceName = null,
    string? WhisperExe = null,
    string? WhisperModel = null,
    string? PiperExe = null,
    string? PiperVoice = null,
    int? MaxSpeechSeconds = null,
    bool ResetPathsToDefaults = false);

public sealed record VoiceRuntimeConfigResponse(
    bool Applied,
    bool DeferredUntilIdle,
    string MessageTr,
    VoiceStatusResponse Status);

public sealed record VoiceMicTestResponse(
    bool Succeeded,
    bool HasAudibleInput,
    double PeakPercent,
    double DurationSeconds,
    int DeviceIndex,
    string? DeviceName,
    string MessageTr);

public sealed record VoiceStatusResponse(
    string State,
    string StatusLabelTr,
    string? SessionId,
    long Sequence,
    bool IsBusy,
    bool IsRecording,
    bool MicrophoneAvailable,
    int SelectedMicIndex,
    string? MicrophoneName,
    IReadOnlyList<MicrophoneDeviceInfo> AvailableMicrophones,
    bool WhisperAvailable,
    string WhisperStatusCode,
    string WhisperStatusTr,
    bool PiperAvailable,
    string PiperStatusTr,
    string ResolvedSpeechRoot,
    string WhisperExePath,
    bool WhisperExeExists,
    string WhisperModelPath,
    bool WhisperModelExists,
    string PiperExePath,
    bool PiperExeExists,
    string PiperVoicePath,
    bool PiperVoiceExists,
    int MaxDurationSeconds,
    bool UseCampaignContext,
    bool SpeakAnswer,
    string? Transcript,
    string? Answer,
    string? ContextStatusLabelTr,
    string? ContextStatusKind,
    long ElapsedMilliseconds,
    string? ErrorMessageTr,
    string? TtsWarningTr,
    string? PrivacyNoticeTr,
    long HistoryVersion = 0,
    string? ErrorStage = null,
    string? NormalizedInterpretation = null,
    bool ConfirmationRequired = false,
    string? ConfirmationPromptTr = null,
    string? PendingConfirmationSessionId = null);

public sealed record VoiceActionResponse(
    bool Accepted,
    bool AlreadyRecording,
    string State,
    string StatusLabelTr,
    string? SessionId,
    long Sequence,
    string? ErrorMessageTr,
    long HistoryVersion = 0);

public interface IVoiceSessionService : IDisposable
{
    VoiceStatusResponse GetStatus();

    VoiceActionResponse StartRecording(VoiceStartRequest? request = null);

    Task<VoiceActionResponse> StopRecordingAsync(string? sessionId = null);

    Task<VoiceActionResponse> StopPlaybackAsync();

    Task<VoiceActionResponse> ConfirmPendingInterpretationAsync(string? sessionId = null);

    Task<VoiceActionResponse> RejectPendingInterpretationAsync(string? sessionId = null);

    Task<VoiceActionResponse> CancelAsync();

    VoiceRuntimeConfigResponse ApplyRuntimeConfig(VoiceRuntimeConfigRequest request);

    Task<VoiceMicTestResponse> TestMicrophoneAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages the single local push-to-talk voice session for Bannerlord's native Gauntlet overlay:
/// NAudio microphone capture -> local Whisper STT -> shared IInGameAdvisorService (Gemini Helium)
/// -> unified IConversationHistoryStore update -> optional local Piper TTS + NAudio playback.
///
/// Guarantees:
/// - Correlated InteractionId (SessionId) traced across every pipeline stage without logging
///   API keys, authorization headers, raw WAV bytes, or full conversation text.
/// - Text response is committed to IConversationHistoryStore BEFORE Piper runs so Piper failure
///   never suppresses a valid Gemini answer.
/// - Only one active voice session at a time; duplicate start while recording is idempotent.
/// - Temporary microphone and TTS WAV files are always deleted in finally blocks AFTER capture/Whisper finish.
/// </summary>
public sealed class VoiceSessionService : IVoiceSessionService
{
    public const int MinMaxDurationSeconds = 1;
    public const int MaxAllowedDurationSeconds = 120;
    public const double MinimumSpeechDurationSeconds = 0.35;

    public const string LabelIdle = "Hazır";
    public const string LabelRecording = "Dinleniyor";
    public const string LabelStopping = "Kayıt durduruluyor";
    public const string LabelTranscribing = "Konuşma metne dönüştürülüyor";
    public const string LabelAwaitingConfirmation = "Onay bekleniyor";
    public const string LabelThinking = "Danışman yanıtı hazırlanıyor";
    public const string LabelSpeaking = "Yanıt seslendiriliyor";
    public const string LabelPlaybackStopped = "Seslendirme durduruldu.";
    public const string LabelCancelled = "İptal edildi";
    public const string ErrorMicrophoneUnavailable = "Mikrofon kullanılamıyor";
    public const string ErrorWhisperExeMissing = "Whisper uygulaması bulunamadı";
    public const string ErrorWhisperModelMissing = "Whisper modeli bulunamadı";
    public const string ErrorWhisperLaunchFailed = "Whisper başlatılamadı";
    public const string WarningPiperUnavailable = "Piper kullanılamıyor";
    public const string WarningPiperFailed = "Yanıt alındı ancak seslendirilemedi.";

    private readonly SpeechSettings _settings;
    private readonly SpeechSettings _baselineSettings;
    private readonly IAudioCaptureFactory _captureFactory;
    private readonly ISpeechTranscriber _transcriber;
    private readonly ISpeechSynthesizer _synthesizer;
    private readonly IAudioPlayer _audioPlayer;
    private readonly IInGameAdvisorService _advisorService;
    private readonly IConversationHistoryStore? _historyStore;
    private readonly ITurkishSpeechRecoveryService? _speechRecoveryService;
    private readonly ILogger<VoiceSessionService> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly TimeSpan _micTestDuration;
    private readonly object _gate = new();

    private ActiveVoiceSession? _activeSession;
    private PendingConfirmationState? _pendingConfirmation;
    private CancellationTokenSource? _activePlaybackCts;
    private string? _activePlaybackSessionId;
    private Task _pipelineTask = Task.CompletedTask;
    private VoiceSessionState _state = VoiceSessionState.Idle;
    private string _statusLabelTr = LabelIdle;
    private string? _lastSessionId;
    private long _sequence;
    private bool _lastUseCampaignContext = true;
    private bool _lastSpeakAnswer = true;
    private string? _lastTranscript;
    private string? _lastNormalizedInterpretation;
    private string? _lastAnswer;
    private string? _lastContextStatusLabelTr;
    private string? _lastContextStatusKind;
    private long _lastElapsedMs;
    private string? _lastErrorStage;
    private string? _lastErrorMessageTr;
    private string? _lastTtsWarningTr;
    private VoiceRuntimeConfigRequest? _pendingConfigUpdate;
    private bool _disposed;

    public VoiceSessionService(
        SpeechSettings settings,
        IAudioCaptureFactory captureFactory,
        ISpeechTranscriber transcriber,
        ISpeechSynthesizer synthesizer,
        IAudioPlayer audioPlayer,
        IInGameAdvisorService advisorService,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeSpan? micTestDuration = null,
        IConversationHistoryStore? historyStore = null,
        ILogger<VoiceSessionService>? logger = null,
        ITurkishSpeechRecoveryService? speechRecoveryService = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _baselineSettings = settings.Clone();
        _captureFactory = captureFactory ?? throw new ArgumentNullException(nameof(captureFactory));
        _transcriber = transcriber ?? throw new ArgumentNullException(nameof(transcriber));
        _synthesizer = synthesizer ?? throw new ArgumentNullException(nameof(synthesizer));
        _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
        _advisorService = advisorService ?? throw new ArgumentNullException(nameof(advisorService));
        _delayAsync = delayAsync ?? ((duration, ct) => Task.Delay(duration, ct));
        _micTestDuration = micTestDuration ?? TimeSpan.FromMilliseconds(1200);
        _historyStore = historyStore;
        _logger = logger ?? NullLogger<VoiceSessionService>.Instance;
        _speechRecoveryService = speechRecoveryService;
    }

    internal Task CurrentPipelineTask
    {
        get
        {
            lock (_gate)
            {
                return _pipelineTask;
            }
        }
    }

    public VoiceStatusResponse GetStatus()
    {
        var devices = SafeEnumerateMicrophones();
        var micStatus = ResolveActiveMicrophone(devices);
        var availability = SafeGetAvailabilitySnapshot();
        var whisperAvailable = availability.IsWhisperReady && _transcriber.IsWhisperAvailable;
        var piperAvailable = availability.IsPiperReady && _synthesizer.IsPiperAvailable;
        var defaultMaxSeconds = ClampDurationSeconds(_settings.MaxSpeechSeconds);
        var historyVersion = _historyStore?.Version ?? 0;

        lock (_gate)
        {
            return new VoiceStatusResponse(
                State: _state.ToString(),
                StatusLabelTr: _statusLabelTr,
                SessionId: _activeSession?.SessionId ?? _lastSessionId,
                Sequence: _sequence,
                IsBusy: IsBusyState(_state),
                IsRecording: _state == VoiceSessionState.Recording,
                MicrophoneAvailable: micStatus.IsValid,
                SelectedMicIndex: micStatus.DeviceIndex,
                MicrophoneName: micStatus.DeviceName,
                AvailableMicrophones: devices,
                WhisperAvailable: whisperAvailable,
                WhisperStatusCode: availability.WhisperCode.ToString(),
                WhisperStatusTr: availability.WhisperStatusTr,
                PiperAvailable: piperAvailable,
                PiperStatusTr: availability.PiperStatusTr,
                ResolvedSpeechRoot: availability.ResolvedSpeechRoot,
                WhisperExePath: availability.WhisperExePath,
                WhisperExeExists: availability.WhisperExeExists,
                WhisperModelPath: availability.WhisperModelPath,
                WhisperModelExists: availability.WhisperModelExists,
                PiperExePath: availability.PiperExePath,
                PiperExeExists: availability.PiperExeExists,
                PiperVoicePath: availability.PiperVoicePath,
                PiperVoiceExists: availability.PiperVoiceExists && availability.PiperVoiceConfigExists,
                MaxDurationSeconds: _activeSession?.MaxDurationSeconds ?? defaultMaxSeconds,
                UseCampaignContext: _activeSession?.UseCampaignContext ?? _lastUseCampaignContext,
                SpeakAnswer: _activeSession?.SpeakAnswer ?? _lastSpeakAnswer,
                Transcript: _lastTranscript,
                Answer: _lastAnswer,
                ContextStatusLabelTr: _lastContextStatusLabelTr,
                ContextStatusKind: _lastContextStatusKind,
                ElapsedMilliseconds: _lastElapsedMs,
                ErrorMessageTr: _lastErrorMessageTr,
                TtsWarningTr: _lastTtsWarningTr,
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr,
                HistoryVersion: historyVersion,
                ErrorStage: _lastErrorStage,
                NormalizedInterpretation: _pendingConfirmation?.NormalizedInterpretation ?? _lastNormalizedInterpretation,
                ConfirmationRequired: _pendingConfirmation is not null && _state == VoiceSessionState.AwaitingConfirmation,
                ConfirmationPromptTr: _pendingConfirmation?.ConfirmationPromptTr,
                PendingConfirmationSessionId: _pendingConfirmation?.SessionId);
        }
    }

    public VoiceRuntimeConfigResponse ApplyRuntimeConfig(VoiceRuntimeConfigRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateConfigRequest(request);
        if (validationError is not null)
        {
            return new VoiceRuntimeConfigResponse(
                Applied: false,
                DeferredUntilIdle: false,
                MessageTr: validationError,
                Status: GetStatus());
        }

        var deferred = false;
        lock (_gate)
        {
            if (IsBusyState(_state))
            {
                _pendingConfigUpdate = request;
                deferred = true;
            }
            else
            {
                ApplyConfigLocked(request);
            }
        }

        var status = GetStatus();
        return new VoiceRuntimeConfigResponse(
            Applied: true,
            DeferredUntilIdle: deferred,
            MessageTr: deferred
                ? "Ayarlar kaydedildi ve etkin oturum bitince uygulanacak."
                : "Ses yapılandırması güncellendi.",
            Status: status);
    }

    public async Task<VoiceMicTestResponse> TestMicrophoneAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return new VoiceMicTestResponse(false, false, 0, 0, -1, null, "Ses servisi kapatılıyor.");
            }

            if (IsBusyState(_state))
            {
                return new VoiceMicTestResponse(false, false, 0, 0, _settings.MicDeviceNumber, null,
                    "Etkin bir sesli oturum varken mikrofon testi başlatılamaz.");
            }
        }

        var devices = SafeEnumerateMicrophones();
        var micStatus = ResolveActiveMicrophone(devices);
        if (!micStatus.IsValid)
        {
            return new VoiceMicTestResponse(false, false, 0, 0, micStatus.DeviceIndex, micStatus.DeviceName,
                ErrorMicrophoneUnavailable);
        }

        using var tempWav = new TemporaryFile("mictest", ".wav");
        IAudioCaptureSession? capture = null;
        try
        {
            capture = _captureFactory.Create(tempWav.Path, micStatus.DeviceIndex);
            capture.Start();
            await _delayAsync(_micTestDuration, cancellationToken).ConfigureAwait(false);
            var signal = await capture.StopAsync().ConfigureAwait(false);

            var peakPercent = Math.Round(signal.PeakLevel * 100.0, 1);
            var duration = Math.Round(signal.DurationSeconds, 2);
            var message = signal.HasAudibleInput
                ? $"Mikrofon çalışıyor ({micStatus.DeviceName}, tepe %{peakPercent:0.#})."
                : $"Mikrofon açıldı ({micStatus.DeviceName}) ancak konuşma sesi algılanmadı.";

            return new VoiceMicTestResponse(
                Succeeded: true,
                HasAudibleInput: signal.HasAudibleInput,
                PeakPercent: peakPercent,
                DurationSeconds: duration,
                DeviceIndex: micStatus.DeviceIndex,
                DeviceName: micStatus.DeviceName,
                MessageTr: message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new VoiceMicTestResponse(false, false, 0, 0, micStatus.DeviceIndex, micStatus.DeviceName,
                "Mikrofon testi iptal edildi.");
        }
        catch (Exception)
        {
            return new VoiceMicTestResponse(false, false, 0, 0, micStatus.DeviceIndex, micStatus.DeviceName,
                ErrorMicrophoneUnavailable);
        }
        finally
        {
            try { capture?.Dispose(); } catch { }
        }
    }

    public VoiceActionResponse StartRecording(VoiceStartRequest? request = null)
    {
        var effectiveRequest = request ?? new VoiceStartRequest();
        var maxDurationSeconds = ClampDurationSeconds(effectiveRequest.MaxDurationSeconds ?? _settings.MaxSpeechSeconds);

        lock (_gate)
        {
            if (_disposed)
            {
                return CreateActionLocked(accepted: false, alreadyRecording: false, "Ses servisi kapatılıyor.");
            }

            if (_state == VoiceSessionState.Recording && _activeSession is not null)
            {
                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: true,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _activeSession.SessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }

            if (IsBusyState(_state))
            {
                return CreateActionLocked(
                    accepted: false,
                    alreadyRecording: false,
                    "Önceki sesli işlem henüz tamamlanmadı.");
            }

            CancelActivePlaybackLocked();
            if (_pendingConfirmation is not null)
            {
                var dismissedId = _pendingConfirmation.SessionId;
                _pendingConfirmation = null;
                _historyStore?.UpdateInteraction(
                    dismissedId,
                    stage: ConversationStage.Cancelled,
                    statusLabelTr: "Yeni konuşma başlatıldı.",
                    confirmationRequired: false);
            }
            ApplyPendingConfigIfIdleLocked();
        }

        var interactionId = "v-" + Guid.NewGuid().ToString("N")[..10];
        var availability = SafeGetAvailabilitySnapshot();
        if (!availability.IsWhisperReady || !_transcriber.IsWhisperAvailable)
        {
            var whisperError = string.IsNullOrWhiteSpace(availability.WhisperStatusTr) || availability.IsWhisperReady
                ? ErrorWhisperModelMissing
                : availability.WhisperStatusTr;

            _logger.LogWarning(
                "[Interaction:{InteractionId}] Recording rejected | Stage=PreflightWhisper | Code={Code} | ExeExists={ExeExists} | ModelExists={ModelExists}",
                interactionId,
                availability.WhisperCode,
                availability.WhisperExeExists,
                availability.WhisperModelExists);

            RecordPreflightFailureInHistory(interactionId, "Whisper", whisperError);

            lock (_gate)
            {
                _lastSessionId = interactionId;
                SetErrorLocked("Whisper", whisperError, whisperError);
                return CreateActionLocked(accepted: false, alreadyRecording: false, whisperError);
            }
        }

        var micStatus = ResolveActiveMicrophone(SafeEnumerateMicrophones());
        if (!micStatus.IsValid)
        {
            _logger.LogWarning(
                "[Interaction:{InteractionId}] Recording rejected | Stage=PreflightMic | SelectedIndex={MicIndex}",
                interactionId,
                micStatus.DeviceIndex);

            RecordPreflightFailureInHistory(interactionId, "Recording", ErrorMicrophoneUnavailable);

            lock (_gate)
            {
                _lastSessionId = interactionId;
                SetErrorLocked("Recording", ErrorMicrophoneUnavailable, ErrorMicrophoneUnavailable);
                return CreateActionLocked(accepted: false, alreadyRecording: false, ErrorMicrophoneUnavailable);
            }
        }

        TemporaryFile? micTempFile = null;
        IAudioCaptureSession? capture = null;
        CancellationTokenSource? sessionCts = null;
        CancellationTokenSource? maxDurationCts = null;

        try
        {
            micTempFile = new TemporaryFile("mic", ".wav");
            capture = _captureFactory.Create(micTempFile.Path, micStatus.DeviceIndex);
            sessionCts = new CancellationTokenSource();
            maxDurationCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);

            var session = new ActiveVoiceSession(
                SessionId: interactionId,
                UseCampaignContext: effectiveRequest.UseCampaignContext,
                SpeakAnswer: effectiveRequest.SpeakAnswer,
                MaxDurationSeconds: maxDurationSeconds,
                MicDeviceIndex: micStatus.DeviceIndex,
                MicDeviceName: micStatus.DeviceName,
                StartedUtc: DateTimeOffset.UtcNow,
                Capture: capture,
                MicTempFile: micTempFile,
                SessionCts: sessionCts,
                MaxDurationCts: maxDurationCts);

            lock (_gate)
            {
                if (_disposed)
                {
                    DisposeSessionResources(session);
                    return CreateActionLocked(accepted: false, alreadyRecording: false, "Ses servisi kapatılıyor.");
                }

                if (_state == VoiceSessionState.Recording && _activeSession is not null)
                {
                    DisposeSessionResources(session);
                    return new VoiceActionResponse(
                        Accepted: true,
                        AlreadyRecording: true,
                        State: _state.ToString(),
                        StatusLabelTr: _statusLabelTr,
                        SessionId: _activeSession.SessionId,
                        Sequence: _sequence,
                        ErrorMessageTr: null,
                        HistoryVersion: _historyStore?.Version ?? 0);
                }

                if (IsBusyState(_state))
                {
                    DisposeSessionResources(session);
                    return CreateActionLocked(
                        accepted: false,
                        alreadyRecording: false,
                        "Önceki sesli işlem henüz tamamlanmadı.");
                }

                capture.Start();

                _activeSession = session;
                _lastSessionId = interactionId;
                _lastUseCampaignContext = effectiveRequest.UseCampaignContext;
                _lastSpeakAnswer = effectiveRequest.SpeakAnswer;
                _lastErrorStage = null;
                _lastErrorMessageTr = null;
                _lastTtsWarningTr = null;
                TransitionLocked(VoiceSessionState.Recording, LabelRecording);

                _historyStore?.StartInteraction(
                    interactionId,
                    ConversationSource.Voice,
                    ConversationStage.Recording,
                    "Dinleniyor…");

                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Recording started | Utc={StartedUtc:O} | MicIndex={MicIndex} | MicName={MicName} | UseContext={UseContext} | SpeakAnswer={SpeakAnswer} | MaxSec={MaxSec}",
                    interactionId,
                    session.StartedUtc,
                    session.MicDeviceIndex,
                    session.MicDeviceName,
                    session.UseCampaignContext,
                    session.SpeakAnswer,
                    session.MaxDurationSeconds);

                _ = WatchMaxRecordingDurationAsync(session);

                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: interactionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }
        }
        catch (Exception ex)
        {
            try { capture?.Dispose(); } catch { }
            try { micTempFile?.Dispose(); } catch { }
            try { maxDurationCts?.Dispose(); } catch { }
            try { sessionCts?.Dispose(); } catch { }

            _logger.LogWarning(
                ex,
                "[Interaction:{InteractionId}] Recording start failed | Stage=Recording | MicIndex={MicIndex}",
                interactionId,
                micStatus.DeviceIndex);

            RecordPreflightFailureInHistory(interactionId, "Recording", ErrorMicrophoneUnavailable);

            lock (_gate)
            {
                _lastSessionId = interactionId;
                SetErrorLocked("Recording", ErrorMicrophoneUnavailable, ErrorMicrophoneUnavailable);
                return CreateActionLocked(accepted: false, alreadyRecording: false, ErrorMicrophoneUnavailable);
            }
        }
    }

    public Task<VoiceActionResponse> StopRecordingAsync(string? sessionId = null)
    {
        ActiveVoiceSession? sessionToProcess = null;

        lock (_gate)
        {
            if (_activeSession is null || _state != VoiceSessionState.Recording)
            {
                return Task.FromResult(new VoiceActionResponse(
                    Accepted: false,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _activeSession?.SessionId ?? _lastSessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0));
            }

            if (!string.IsNullOrWhiteSpace(sessionId) &&
                !string.Equals(_activeSession.SessionId, sessionId, StringComparison.Ordinal))
            {
                return Task.FromResult(new VoiceActionResponse(
                    Accepted: false,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _activeSession.SessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0));
            }

            sessionToProcess = _activeSession;
            sessionToProcess.StopRequested = true;
            sessionToProcess.StoppedUtc = DateTimeOffset.UtcNow;
            try { sessionToProcess.MaxDurationCts.Cancel(); } catch { }

            TransitionLocked(VoiceSessionState.Stopping, LabelStopping);
            _historyStore?.UpdateInteraction(
                sessionToProcess.SessionId,
                stage: ConversationStage.ProcessingAudio,
                statusLabelTr: "Ses kaydı tamamlandı, işleniyor…");

            var recordDurationSec = Math.Max(0.0, (sessionToProcess.StoppedUtc.Value - sessionToProcess.StartedUtc).TotalSeconds);
            _logger.LogInformation(
                "[Interaction:{InteractionId}] Recording stopped | WallDurationSec={DurationSec:F2}",
                sessionToProcess.SessionId,
                recordDurationSec);

            _pipelineTask = Task.Run(() => RunPipelineAsync(sessionToProcess));

            return Task.FromResult(new VoiceActionResponse(
                Accepted: true,
                AlreadyRecording: false,
                State: _state.ToString(),
                StatusLabelTr: _statusLabelTr,
                SessionId: sessionToProcess.SessionId,
                Sequence: _sequence,
                ErrorMessageTr: null,
                HistoryVersion: _historyStore?.Version ?? 0));
        }
    }

    public async Task<VoiceActionResponse> StopPlaybackAsync()
    {
        Task pipelineToWait = Task.CompletedTask;
        string? stoppedSessionId = null;

        lock (_gate)
        {
            var isSpeaking = _state == VoiceSessionState.Speaking || _activePlaybackCts is not null;
            if (!isSpeaking)
            {
                return new VoiceActionResponse(
                    Accepted: false,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _activeSession?.SessionId ?? _lastSessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }

            stoppedSessionId = _activePlaybackSessionId ?? _activeSession?.SessionId ?? _lastSessionId;
            if (_activeSession is not null)
            {
                _activeSession.PlaybackStopRequested = true;
            }

            CancelActivePlaybackLocked();
            pipelineToWait = _pipelineTask;

            // Transition immediately to Idle with explicit Turkish feedback while preserving _lastAnswer in full.
            TransitionLocked(VoiceSessionState.Idle, LabelPlaybackStopped);
        }

        if (!string.IsNullOrWhiteSpace(stoppedSessionId))
        {
            _logger.LogInformation(
                "[Interaction:{InteractionId}] Playback stopped by user; completed text response preserved.",
                stoppedSessionId);

            // Preserve the completed Gemini text answer in F10 history (NEVER mark Cancelled or wipe text!).
            _historyStore?.UpdateInteraction(
                stoppedSessionId,
                stage: ConversationStage.Completed,
                statusLabelTr: "Yanıt hazır (seslendirme durduruldu).");
        }

        try
        {
            await pipelineToWait.WaitAsync(TimeSpan.FromMilliseconds(800)).ConfigureAwait(false);
        }
        catch
        {
        }

        lock (_gate)
        {
            ApplyPendingConfigIfIdleLocked();
            return new VoiceActionResponse(
                Accepted: true,
                AlreadyRecording: false,
                State: _state.ToString(),
                StatusLabelTr: LabelPlaybackStopped,
                SessionId: stoppedSessionId,
                Sequence: _sequence,
                ErrorMessageTr: null,
                HistoryVersion: _historyStore?.Version ?? 0);
        }
    }

    public Task<VoiceActionResponse> ConfirmPendingInterpretationAsync(string? sessionId = null)
    {
        PendingConfirmationState? pending;
        CancellationTokenSource sessionCts;
        lock (_gate)
        {
            if (_disposed || _pendingConfirmation is null || _state != VoiceSessionState.AwaitingConfirmation)
            {
                return Task.FromResult(CreateActionLocked(false, false, "Onay bekleyen sesli soru yok."));
            }

            if (!string.IsNullOrWhiteSpace(sessionId) &&
                !string.Equals(_pendingConfirmation.SessionId, sessionId, StringComparison.Ordinal))
            {
                return Task.FromResult(CreateActionLocked(false, false, "Onay oturumu eşleşmiyor."));
            }

            pending = _pendingConfirmation;
            _pendingConfirmation = null;
            sessionCts = new CancellationTokenSource();
            var resumedSession = new ActiveVoiceSession(
                SessionId: pending.SessionId,
                UseCampaignContext: pending.UseCampaignContext,
                SpeakAnswer: pending.SpeakAnswer,
                MaxDurationSeconds: ClampDurationSeconds(_settings.MaxSpeechSeconds),
                MicDeviceIndex: _settings.MicDeviceNumber,
                MicDeviceName: string.Empty,
                StartedUtc: DateTimeOffset.UtcNow,
                Capture: null!,
                MicTempFile: null!,
                SessionCts: sessionCts,
                MaxDurationCts: CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token));

            _activeSession = resumedSession;
            _lastSessionId = pending.SessionId;
            _lastTranscript = pending.RawTranscript;
            _lastNormalizedInterpretation = pending.NormalizedInterpretation;
            TransitionLocked(VoiceSessionState.Thinking, LabelThinking);

            _historyStore?.UpdateInteraction(
                pending.SessionId,
                stage: ConversationStage.Thinking,
                statusLabelTr: "Onaylandı, danışmana gönderiliyor…",
                userQuestion: pending.RawTranscript,
                rawTranscript: pending.RawTranscript,
                normalizedInterpretation: pending.NormalizedInterpretation,
                detectedIntent: pending.DetectedIntent,
                confirmationRequired: false);

            _pipelineTask = Task.Run(() => RunAdvisorAndTtsAfterConfirmationAsync(
                resumedSession,
                pending.RawTranscript,
                pending.NormalizedInterpretation,
                pending.DetectedIntent));

            return Task.FromResult(new VoiceActionResponse(
                Accepted: true,
                AlreadyRecording: false,
                State: _state.ToString(),
                StatusLabelTr: _statusLabelTr,
                SessionId: pending.SessionId,
                Sequence: _sequence,
                ErrorMessageTr: null,
                HistoryVersion: _historyStore?.Version ?? 0));
        }
    }

    public Task<VoiceActionResponse> RejectPendingInterpretationAsync(string? sessionId = null)
    {
        PendingConfirmationState? pending;
        lock (_gate)
        {
            if (_pendingConfirmation is null || _state != VoiceSessionState.AwaitingConfirmation)
            {
                return Task.FromResult(CreateActionLocked(false, false, null));
            }

            if (!string.IsNullOrWhiteSpace(sessionId) &&
                !string.Equals(_pendingConfirmation.SessionId, sessionId, StringComparison.Ordinal))
            {
                return Task.FromResult(CreateActionLocked(false, false, null));
            }

            pending = _pendingConfirmation;
            _pendingConfirmation = null;
            TransitionLocked(VoiceSessionState.Idle, "Tekrar konuşabilirsin.");
            ApplyPendingConfigIfIdleLocked();
        }

        _historyStore?.UpdateInteraction(
            pending.SessionId,
            stage: ConversationStage.Cancelled,
            statusLabelTr: "Onay reddedildi; tekrar konuşabilirsin.",
            confirmationRequired: false);

        return Task.FromResult(new VoiceActionResponse(
            Accepted: true,
            AlreadyRecording: false,
            State: VoiceSessionState.Idle.ToString(),
            StatusLabelTr: "Tekrar konuşabilirsin.",
            SessionId: pending.SessionId,
            Sequence: _sequence,
            ErrorMessageTr: null,
            HistoryVersion: _historyStore?.Version ?? 0));
    }

    public async Task<VoiceActionResponse> CancelAsync()
    {
        ActiveVoiceSession? recordingToDispose = null;
        Task pipelineToWait = Task.CompletedTask;
        string? cancelledId = null;

        lock (_gate)
        {
            if (_pendingConfirmation is not null && _activeSession is null)
            {
                var dismissedId = _pendingConfirmation.SessionId;
                _pendingConfirmation = null;
                TransitionLocked(VoiceSessionState.Idle, LabelIdle);
                ApplyPendingConfigIfIdleLocked();
                _historyStore?.UpdateInteraction(
                    dismissedId,
                    stage: ConversationStage.Cancelled,
                    statusLabelTr: "İptal edildi.",
                    confirmationRequired: false);
                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: dismissedId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }

            var activeToCancel = _activeSession;
            if (activeToCancel is null)
            {
                if (_state is VoiceSessionState.Cancelled or VoiceSessionState.Error)
                {
                    TransitionLocked(VoiceSessionState.Idle, LabelIdle);
                }

                ApplyPendingConfigIfIdleLocked();

                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _lastSessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }

            cancelledId = activeToCancel.SessionId;
            activeToCancel.CancelRequested = true;
            CancelActivePlaybackLocked();
            try { activeToCancel.MaxDurationCts.Cancel(); } catch { }
            try { activeToCancel.SessionCts.Cancel(); } catch { }

            var wasRecording = _state == VoiceSessionState.Recording;
            if (wasRecording)
            {
                _activeSession = null;
                recordingToDispose = activeToCancel;
            }
            else
            {
                pipelineToWait = _pipelineTask;
            }

            _lastErrorStage = null;
            _lastErrorMessageTr = null;
            _lastTtsWarningTr = null;
            TransitionLocked(VoiceSessionState.Cancelled, LabelCancelled);
        }

        if (!string.IsNullOrWhiteSpace(cancelledId))
        {
            _logger.LogInformation("[Interaction:{InteractionId}] Voice session cancelled by caller.", cancelledId);
            _historyStore?.UpdateInteraction(
                cancelledId,
                stage: ConversationStage.Cancelled,
                statusLabelTr: "İptal edildi.");
        }

        if (recordingToDispose is not null)
        {
            StopAndDisposeRecordingResources(recordingToDispose);
            lock (_gate)
            {
                ApplyPendingConfigIfIdleLocked();
                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: recordingToDispose.SessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null,
                    HistoryVersion: _historyStore?.Version ?? 0);
            }
        }

        try
        {
            await pipelineToWait.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
        }

        lock (_gate)
        {
            ApplyPendingConfigIfIdleLocked();
            return new VoiceActionResponse(
                Accepted: true,
                AlreadyRecording: false,
                State: _state.ToString(),
                StatusLabelTr: _statusLabelTr,
                SessionId: _lastSessionId,
                Sequence: _sequence,
                ErrorMessageTr: null,
                HistoryVersion: _historyStore?.Version ?? 0);
        }
    }

    private async Task WatchMaxRecordingDurationAsync(ActiveVoiceSession session)
    {
        try
        {
            await _delayAsync(TimeSpan.FromSeconds(session.MaxDurationSeconds), session.MaxDurationCts.Token)
                .ConfigureAwait(false);

            _logger.LogInformation(
                "[Interaction:{InteractionId}] Max recording duration reached ({MaxSec}s); auto-stopping capture.",
                session.SessionId,
                session.MaxDurationSeconds);

            await StopRecordingAsync(session.SessionId).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private async Task RunPipelineAsync(ActiveVoiceSession session)
    {
        var id = session.SessionId;
        var token = session.SessionCts.Token;
        var watch = Stopwatch.StartNew();

        try
        {
            PcmSpeechDetector signal;
            try
            {
                signal = await session.Capture.StopAsync().ConfigureAwait(false);
            }
            catch (Exception) when (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Interaction:{InteractionId}] Recording finalization failed.", id);
                SetSessionError(session, "Recording", "Ses kaydı tamamlanamadı.", "Ses kaydı tamamlanamadı.");
                return;
            }
            finally
            {
                try { session.Capture.Dispose(); } catch { }
            }

            if (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }

            var wavExists = File.Exists(session.MicTempFile.Path);
            var wavBytes = wavExists ? new FileInfo(session.MicTempFile.Path).Length : 0L;
            _logger.LogInformation(
                "[Interaction:{InteractionId}] WAV finalized | Exists={WavExists} | SizeBytes={WavBytes} | Samples={Samples} | DurationSec={DurationSec:F2} | Audible={Audible} | PeakPct={PeakPct:F1}",
                id,
                wavExists,
                wavBytes,
                signal.SampleCount,
                signal.DurationSeconds,
                signal.HasAudibleInput,
                signal.PeakLevel * 100.0);

            if (!wavExists || wavBytes <= 0)
            {
                SetSessionError(
                    session,
                    "AudioValidation",
                    "Ses kaydı tamamlanamadı.",
                    "Ses dosyası oluşturulamadı. Mikrofon bağlantısını kontrol edip tekrar dene.");
                return;
            }

            if (signal.SampleCount == 0 || !signal.HasAudibleInput || signal.DurationSeconds < MinimumSpeechDurationSeconds)
            {
                SetSessionError(
                    session,
                    "AudioValidation",
                    "Kayıt çok kısa veya ses algılanmadı.",
                    "Kayıt çok kısa veya ses algılanmadı. Mikrofona yakın konuşup tekrar dene.");
                return;
            }

            if (!TryTransitionSession(session, VoiceSessionState.Transcribing, LabelTranscribing))
            {
                return;
            }

            _historyStore?.UpdateInteraction(
                id,
                stage: ConversationStage.Transcribing,
                statusLabelTr: "Ses kaydı tamamlandı, metne dönüştürülüyor…");

            var availability = SafeGetAvailabilitySnapshot();
            _logger.LogInformation(
                "[Interaction:{InteractionId}] Whisper started | ExeExists={ExeExists} | ModelExists={ModelExists}",
                id,
                availability.WhisperExeExists,
                availability.WhisperModelExists);

            var whisperWatch = Stopwatch.StartNew();
            WhisperTranscriptionResult transcriptionResult;
            SpeechRecoveryResult? recovery = null;
            try
            {
                transcriptionResult = await _transcriber.TranscribeDetailedAsync(session.MicTempFile.Path, promptOverride: null, token).ConfigureAwait(false);
                whisperWatch.Stop();

                var exitCode = (_transcriber as SpeechServices)?.LastWhisperExitCode ?? 0;
                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Whisper completed | Pass=1 | ExitCode={ExitCode} | ElapsedMs={ElapsedMs} | TranscriptChars={TranscriptChars} | UsedJson={UsedJson} | AvgProb={AvgProb} | NoSpeech={NoSpeech}",
                    id,
                    exitCode,
                    whisperWatch.ElapsedMilliseconds,
                    transcriptionResult.RawTranscript.Length,
                    transcriptionResult.UsedJsonOutput,
                    transcriptionResult.AverageTokenProbability?.ToString("F2") ?? "n/a",
                    transcriptionResult.NoSpeechProbability?.ToString("F2") ?? "n/a");

                if (_speechRecoveryService is not null && !string.IsNullOrWhiteSpace(transcriptionResult.RawTranscript))
                {
                    recovery = _speechRecoveryService.Analyze(transcriptionResult, isSecondPass: false);

                    // Workstream F5: Strictly bounded SINGLE selective second pass ONLY when pass 1 has
                    // suspicious entity tokens / low acoustic confidence and real catalog candidates exist.
                    if (recovery.ShouldAttemptSecondPass &&
                        recovery.SecondPassVocabularyCandidates.Count > 0 &&
                        !token.IsCancellationRequested &&
                        !session.CancelRequested)
                    {
                        var targetedPrompt = BannerlordTurkishVocabularyProvider.BuildTargetedSecondPassPrompt(
                            recovery.SecondPassVocabularyCandidates);
                        try
                        {
                            var pass2Sw = Stopwatch.StartNew();
                            var pass2Raw = await _transcriber.TranscribeDetailedAsync(
                                session.MicTempFile.Path,
                                promptOverride: targetedPrompt,
                                cancellationToken: token).ConfigureAwait(false);
                            pass2Sw.Stop();

                            var pass2Result = pass2Raw with { UsedSecondPass = true };
                            if (!string.IsNullOrWhiteSpace(pass2Result.RawTranscript))
                            {
                                var recovery2 = _speechRecoveryService.Analyze(pass2Result, isSecondPass: true);
                                if (ShouldPreferSecondPass(recovery, recovery2, transcriptionResult, pass2Result))
                                {
                                    transcriptionResult = pass2Result;
                                    recovery = recovery2;
                                }
                            }

                            _logger.LogInformation(
                                "[Interaction:{InteractionId}] Whisper selective second pass completed | ElapsedMs={ElapsedMs} | Candidates={CandidateCount}",
                                id,
                                pass2Sw.ElapsedMilliseconds,
                                recovery.SecondPassVocabularyCandidates.Count);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
                        {
                            throw;
                        }
                        catch
                        {
                            // Never fail the interaction if optional second pass fails; retain pass 1 cleanly.
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }
            catch (FileNotFoundException ex)
            {
                whisperWatch.Stop();
                var label = string.IsNullOrWhiteSpace(ex.Message) ? ErrorWhisperModelMissing : ex.Message;
                _logger.LogWarning("[Interaction:{InteractionId}] Whisper completed | Succeeded=false | Reason=FileNotFound | ElapsedMs={ElapsedMs}", id, whisperWatch.ElapsedMilliseconds);
                SetSessionError(session, "Whisper", label, label);
                return;
            }
            catch (SpeechProcessException ex)
            {
                whisperWatch.Stop();
                _logger.LogWarning(
                    "[Interaction:{InteractionId}] Whisper completed | ExitCode={ExitCode} | ElapsedMs={ElapsedMs} | Stderr={Stderr}",
                    id,
                    ex.ExitCode,
                    whisperWatch.ElapsedMilliseconds,
                    ex.StderrSummary);
                SetSessionError(
                    session,
                    "Whisper",
                    "Ses metne dönüştürülemedi.",
                    "Ses metne dönüştürülemedi. Tekrar deneyin.");
                return;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                whisperWatch.Stop();
                _logger.LogWarning(ex, "[Interaction:{InteractionId}] Whisper launch failed | ElapsedMs={ElapsedMs}", id, whisperWatch.ElapsedMilliseconds);
                SetSessionError(session, "Whisper", ErrorWhisperLaunchFailed, ErrorWhisperLaunchFailed);
                return;
            }
            catch (Exception ex)
            {
                whisperWatch.Stop();
                _logger.LogWarning(ex, "[Interaction:{InteractionId}] Whisper failed | ElapsedMs={ElapsedMs}", id, whisperWatch.ElapsedMilliseconds);
                var message = string.IsNullOrWhiteSpace(ex.Message)
                    ? "Ses metne dönüştürülemedi. Tekrar deneyin."
                    : ex.Message;
                SetSessionError(session, "Whisper", message, message);
                return;
            }
            finally
            {
                // Delete temporary microphone WAV ONLY AFTER Whisper (and optional second pass) have finished reading it.
                try { session.MicTempFile.Dispose(); } catch { }
            }

            if (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }

            var transcript = transcriptionResult.RawTranscript.Trim();
            if (string.IsNullOrWhiteSpace(transcript))
            {
                SetSessionError(
                    session,
                    "Whisper",
                    "Konuşma algılanamadı.",
                    "Konuşma algılanamadı. Daha net konuşup tekrar dene.");
                return;
            }

            // Workstream F4: Low confidence / ambiguous rejection -> NEVER call Gemini!
            if (recovery is { Action: SpeechRecoveryAction.RejectLowConfidence })
            {
                var rejectMsg = string.IsNullOrWhiteSpace(recovery.UserMessageTr)
                    ? TurkishSpeechRecoveryService.LowConfidenceMessageTr
                    : recovery.UserMessageTr;

                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Speech recovery rejected low/ambiguous transcript without calling Gemini | Intent={Intent} | EntityConf={EntityConf:F2} | IntentConf={IntentConf:F2}",
                    id,
                    recovery.DetectedIntent,
                    recovery.Confidence.EntityConfidence,
                    recovery.Confidence.IntentConfidence);

                _historyStore?.UpdateInteraction(
                    id,
                    stage: ConversationStage.Failed,
                    statusLabelTr: rejectMsg,
                    userQuestion: transcript,
                    errorStage: "SpeechRecovery",
                    errorMessageTr: rejectMsg,
                    rawTranscript: transcript,
                    detectedIntent: recovery.DetectedIntent,
                    confirmationRequired: false);

                lock (_gate)
                {
                    if (ReferenceEquals(_activeSession, session))
                    {
                        _lastTranscript = transcript;
                        _lastNormalizedInterpretation = null;
                        SetErrorLocked("SpeechRecovery", rejectMsg, rejectMsg);
                    }
                }
                return;
            }

            // Workstream F4: Medium confidence -> Pause for user confirmation BEFORE calling Gemini!
            if (recovery is { Action: SpeechRecoveryAction.RequireConfirmation } &&
                !string.IsNullOrWhiteSpace(recovery.NormalizedInterpretation))
            {
                var promptTr = recovery.ConfirmationPromptTr ?? $"{recovery.NormalizedInterpretation} demek istedin mi?";
                _logger.LogInformation(
                    "[Interaction:{InteractionId}] Speech recovery paused for confirmation (0 Gemini calls) | Intent={Intent} | EntityConf={EntityConf:F2} | IntentConf={IntentConf:F2}",
                    id,
                    recovery.DetectedIntent,
                    recovery.Confidence.EntityConfidence,
                    recovery.Confidence.IntentConfidence);

                lock (_gate)
                {
                    if (!ReferenceEquals(_activeSession, session))
                    {
                        return;
                    }

                    _lastTranscript = transcript;
                    _lastNormalizedInterpretation = recovery.NormalizedInterpretation;
                    _pendingConfirmation = new PendingConfirmationState(
                        SessionId: id,
                        RawTranscript: transcript,
                        NormalizedInterpretation: recovery.NormalizedInterpretation!,
                        DetectedIntent: recovery.DetectedIntent,
                        ConfirmationPromptTr: promptTr,
                        UseCampaignContext: session.UseCampaignContext,
                        SpeakAnswer: session.SpeakAnswer);
                    TransitionLocked(VoiceSessionState.AwaitingConfirmation, promptTr);
                }

                _historyStore?.UpdateInteraction(
                    id,
                    stage: ConversationStage.AwaitingConfirmation,
                    statusLabelTr: promptTr,
                    userQuestion: transcript,
                    rawTranscript: transcript,
                    normalizedInterpretation: recovery.NormalizedInterpretation,
                    detectedIntent: recovery.DetectedIntent,
                    confirmationRequired: true,
                    confirmationPromptTr: promptTr);
                return;
            }

            var effectiveQuestion = recovery?.EffectiveQuestion ?? transcript;
            var normalizedInterp = recovery?.NormalizedInterpretation;
            var detectedIntent = recovery?.DetectedIntent;

            lock (_gate)
            {
                if (!ReferenceEquals(_activeSession, session))
                {
                    return;
                }

                _lastTranscript = transcript;
                _lastNormalizedInterpretation = normalizedInterp;
                TransitionLocked(VoiceSessionState.Thinking, LabelThinking);
            }

            _historyStore?.UpdateInteraction(
                id,
                stage: ConversationStage.Thinking,
                statusLabelTr: "Konuşma algılandı, danışmana gönderiliyor…",
                userQuestion: transcript,
                rawTranscript: transcript,
                normalizedInterpretation: normalizedInterp,
                detectedIntent: detectedIntent,
                confirmationRequired: false);

            await ExecuteAdvisorAndTtsCoreAsync(session, transcript, effectiveQuestion, normalizedInterp, detectedIntent, watch).ConfigureAwait(false);
        }
        finally
        {
            watch.Stop();
            DisposeSessionResources(session);
            lock (_gate)
            {
                if (ReferenceEquals(_activeSession, session))
                {
                    _activeSession = null;
                }

                ApplyPendingConfigIfIdleLocked();
            }
        }
    }

    private async Task RunAdvisorAndTtsAfterConfirmationAsync(
        ActiveVoiceSession session,
        string rawTranscript,
        string confirmedInterpretation,
        string? detectedIntent)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            await ExecuteAdvisorAndTtsCoreAsync(
                session,
                rawTranscript,
                confirmedInterpretation,
                confirmedInterpretation,
                detectedIntent,
                watch).ConfigureAwait(false);
        }
        finally
        {
            watch.Stop();
            DisposeSessionResources(session);
            lock (_gate)
            {
                if (ReferenceEquals(_activeSession, session))
                {
                    _activeSession = null;
                }

                ApplyPendingConfigIfIdleLocked();
            }
        }
    }

    private static bool ShouldPreferSecondPass(
        SpeechRecoveryResult pass1,
        SpeechRecoveryResult pass2,
        WhisperTranscriptionResult raw1,
        WhisperTranscriptionResult raw2)
    {
        var score1 = (pass1.Action == SpeechRecoveryAction.ProceedAutomatically ? 0.35 : pass1.Action == SpeechRecoveryAction.RequireConfirmation ? 0.20 : 0.0)
                     + (pass1.Confidence.EntityConfidence * 0.30)
                     + (pass1.Confidence.IntentConfidence * 0.20)
                     + ((raw1.AverageTokenProbability ?? 0.5) * 0.15);
        var score2 = (pass2.Action == SpeechRecoveryAction.ProceedAutomatically ? 0.35 : pass2.Action == SpeechRecoveryAction.RequireConfirmation ? 0.20 : 0.0)
                     + (pass2.Confidence.EntityConfidence * 0.30)
                     + (pass2.Confidence.IntentConfidence * 0.20)
                     + ((raw2.AverageTokenProbability ?? 0.5) * 0.15);
        return score2 > score1 + 0.03;
    }

    private async Task ExecuteAdvisorAndTtsCoreAsync(
        ActiveVoiceSession session,
        string transcript,
        string effectiveQuestion,
        string? normalizedInterpretation,
        string? detectedIntent,
        Stopwatch watch)
    {
        var id = session.SessionId;
        var token = session.SessionCts.Token;

        InGameAdvisorAskResponse advisorResult;
        try
        {
            // Strictly text-only via shared InGameAdvisorService -> dual-model AdvisorModelRouter.
            // recordInHistory=false because this voice interaction already owns the single timeline entry for `id`.
            advisorResult = await _advisorService.AskAsync(
                effectiveQuestion,
                session.UseCampaignContext,
                token,
                interactionId: id,
                recordInHistory: false).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
        {
            MarkCancelledIfStillActive(session);
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Interaction:{InteractionId}] Advisor call threw unexpected error.", id);
            var message = string.IsNullOrWhiteSpace(ex.Message)
                ? "Danışmana ulaşılamadı. Bağlantıyı kontrol edin."
                : ex.Message;
            SetSessionError(session, "Advisor", message, message);
            return;
        }

        if (token.IsCancellationRequested || session.CancelRequested)
        {
            MarkCancelledIfStillActive(session);
            return;
        }

        if (!advisorResult.Succeeded || string.IsNullOrWhiteSpace(advisorResult.Answer))
        {
            var errorMessage = string.IsNullOrWhiteSpace(advisorResult.ErrorMessageTr)
                ? "Danışmana ulaşılamadı. Bağlantıyı kontrol edin."
                : advisorResult.ErrorMessageTr;

            var elapsed = advisorResult.ElapsedMilliseconds > 0
                ? advisorResult.ElapsedMilliseconds
                : watch.ElapsedMilliseconds;

            lock (_gate)
            {
                if (!ReferenceEquals(_activeSession, session))
                {
                    return;
                }

                _lastContextStatusLabelTr = advisorResult.ContextStatusLabelTr;
                _lastContextStatusKind = advisorResult.ContextStatusKind;
                _lastElapsedMs = elapsed;
                SetErrorLocked("Advisor", errorMessage, errorMessage);
            }

            _historyStore?.UpdateInteraction(
                id,
                stage: ConversationStage.Failed,
                statusLabelTr: "Danışman yanıtı alınamadı.",
                errorStage: "Advisor",
                errorMessageTr: errorMessage,
                contextStatusLabelTr: advisorResult.ContextStatusLabelTr,
                elapsedMilliseconds: elapsed);
            return;
        }

        var rawAnswer = advisorResult.Answer;
        var advisorElapsed = advisorResult.ElapsedMilliseconds > 0
            ? advisorResult.ElapsedMilliseconds
            : watch.ElapsedMilliseconds;
        string? ttsWarning = null;

        // Commit the verified text answer IMMEDIATELY (before Piper runs!)
        // so F10 displays the answer immediately and Piper failure can NEVER hide it.
        lock (_gate)
        {
            if (!ReferenceEquals(_activeSession, session))
            {
                return;
            }

            _lastTranscript = transcript;
            _lastNormalizedInterpretation = normalizedInterpretation;
            _lastAnswer = rawAnswer;
            _lastContextStatusLabelTr = advisorResult.ContextStatusLabelTr;
            _lastContextStatusKind = advisorResult.ContextStatusKind;
            _lastElapsedMs = advisorElapsed;
            _lastErrorStage = null;
            _lastErrorMessageTr = null;
            _lastTtsWarningTr = null;
            _sequence++;
        }

        _historyStore?.UpdateInteraction(
            id,
            stage: session.SpeakAnswer ? ConversationStage.Speaking : ConversationStage.Completed,
            statusLabelTr: session.SpeakAnswer ? "Yanıt alındı, seslendiriliyor…" : "Yanıt hazır.",
            userQuestion: transcript,
            assistantResponse: rawAnswer,
            contextStatusLabelTr: advisorResult.ContextStatusLabelTr,
            elapsedMilliseconds: advisorElapsed,
            resolutionSummaryTr: advisorResult.ResolutionSummaryTr,
            modelLabelTr: advisorResult.ModelLabelTr,
            usedFallback: advisorResult.UsedFallback,
            rawTranscript: transcript,
            normalizedInterpretation: normalizedInterpretation,
            detectedIntent: detectedIntent,
            confirmationRequired: false);

        _logger.LogInformation(
            "[Interaction:{InteractionId}] Response delivered | ResponseChars={ResponseChars} | HistoryVersion={HistoryVersion}",
            id,
            rawAnswer.Length,
            _historyStore?.Version ?? 0);

        if (session.SpeakAnswer)
        {
            var piperAvail = SafeGetAvailabilitySnapshot();
            _logger.LogInformation(
                "[Interaction:{InteractionId}] Piper started | ExeExists={ExeExists} | ModelExists={ModelExists} | SynthesizerReady={SynthReady}",
                id,
                piperAvail.PiperExeExists,
                piperAvail.PiperVoiceExists,
                _synthesizer.IsPiperAvailable);

            if (!_synthesizer.IsPiperAvailable)
            {
                ttsWarning = WarningPiperUnavailable;
                _logger.LogWarning("[Interaction:{InteractionId}] Piper completed | Succeeded=false | Reason=Unavailable", id);
            }
            else
            {
                if (!TryTransitionSession(session, VoiceSessionState.Speaking, LabelSpeaking))
                {
                    return;
                }

                using var ttsTempFile = new TemporaryFile("tts", ".wav");
                using var playbackCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                lock (_gate)
                {
                    if (!ReferenceEquals(_activeSession, session) || session.CancelRequested || session.PlaybackStopRequested)
                    {
                        playbackCts.Cancel();
                    }
                    else
                    {
                        _activePlaybackCts = playbackCts;
                        _activePlaybackSessionId = id;
                    }
                }

                var playbackToken = playbackCts.Token;
                var piperWatch = Stopwatch.StartNew();
                try
                {
                    playbackToken.ThrowIfCancellationRequested();
                    await _synthesizer.SynthesizeAsync(rawAnswer, ttsTempFile.Path, playbackToken).ConfigureAwait(false);
                    piperWatch.Stop();
                    var ttsWavBytes = File.Exists(ttsTempFile.Path) ? new FileInfo(ttsTempFile.Path).Length : 0L;
                    var piperExit = (_synthesizer as SpeechServices)?.LastPiperExitCode ?? 0;

                    _logger.LogInformation(
                        "[Interaction:{InteractionId}] Piper completed | Succeeded=true | ExitCode={ExitCode} | WavBytes={WavBytes} | ElapsedMs={ElapsedMs}",
                        id,
                        piperExit,
                        ttsWavBytes,
                        piperWatch.ElapsedMilliseconds);

                    playbackToken.ThrowIfCancellationRequested();

                    var playWatch = Stopwatch.StartNew();
                    await _audioPlayer.PlayAsync(ttsTempFile.Path, playbackToken).ConfigureAwait(false);
                    playWatch.Stop();

                    _logger.LogInformation(
                        "[Interaction:{InteractionId}] Playback completed | Succeeded=true | ElapsedMs={ElapsedMs}",
                        id,
                        playWatch.ElapsedMilliseconds);
                }
                catch (OperationCanceledException) when (session.PlaybackStopRequested && !session.CancelRequested)
                {
                    _logger.LogInformation("[Interaction:{InteractionId}] Playback interrupted cleanly; text answer preserved.", id);
                    lock (_gate)
                    {
                        if (ReferenceEquals(_activeSession, session))
                        {
                            _lastTtsWarningTr = null;
                            _lastErrorStage = null;
                            _lastErrorMessageTr = null;
                            TransitionLocked(VoiceSessionState.Idle, LabelPlaybackStopped);
                        }
                    }

                    _historyStore?.UpdateInteraction(
                        id,
                        stage: ConversationStage.Completed,
                        statusLabelTr: "Yanıt hazır (seslendirme durduruldu).",
                        elapsedMilliseconds: advisorElapsed);
                    return;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
                {
                    MarkCancelledIfStillActive(session);
                    return;
                }
                catch (FileNotFoundException)
                {
                    piperWatch.Stop();
                    ttsWarning = WarningPiperUnavailable;
                    _logger.LogWarning("[Interaction:{InteractionId}] Piper completed | Succeeded=false | Reason=FileNotFound | ElapsedMs={ElapsedMs}", id, piperWatch.ElapsedMilliseconds);
                }
                catch (Exception ex)
                {
                    piperWatch.Stop();
                    ttsWarning = WarningPiperFailed;
                    _logger.LogWarning(ex, "[Interaction:{InteractionId}] Piper/Playback failed | ElapsedMs={ElapsedMs} | TextPreserved=true", id, piperWatch.ElapsedMilliseconds);
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_activePlaybackCts, playbackCts))
                        {
                            _activePlaybackCts = null;
                            _activePlaybackSessionId = null;
                        }
                    }
                }
            }
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_activeSession, session))
            {
                return;
            }

            _lastTtsWarningTr = ttsWarning;
            _lastErrorStage = null;
            _lastErrorMessageTr = null;
            TransitionLocked(VoiceSessionState.Idle, LabelIdle);
        }

        _historyStore?.UpdateInteraction(
            id,
            stage: ConversationStage.Completed,
            statusLabelTr: string.IsNullOrWhiteSpace(ttsWarning) ? "Yanıt hazır." : ttsWarning,
            ttsWarningTr: ttsWarning,
            elapsedMilliseconds: advisorElapsed);
    }

    private void RecordPreflightFailureInHistory(string interactionId, string errorStage, string errorMessageTr)
    {
        if (_historyStore is null) return;
        _historyStore.StartInteraction(
            interactionId,
            ConversationSource.Voice,
            ConversationStage.Failed,
            errorMessageTr);
        _historyStore.UpdateInteraction(
            interactionId,
            stage: ConversationStage.Failed,
            statusLabelTr: errorMessageTr,
            errorStage: errorStage,
            errorMessageTr: errorMessageTr);
    }

    private IReadOnlyList<MicrophoneDeviceInfo> SafeEnumerateMicrophones()
    {
        try
        {
            return _captureFactory.EnumerateDevices() ?? Array.Empty<MicrophoneDeviceInfo>();
        }
        catch
        {
            return Array.Empty<MicrophoneDeviceInfo>();
        }
    }

    private SelectedMicrophoneStatus ResolveActiveMicrophone(IReadOnlyList<MicrophoneDeviceInfo> devices)
    {
        try
        {
            var preferredName = _settings.PreferredMicDeviceName;
            if (!string.IsNullOrWhiteSpace(preferredName))
            {
                var byName = devices.FirstOrDefault(d =>
                    string.Equals(d.Name, preferredName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (byName is not null)
                {
                    return new SelectedMicrophoneStatus(
                        IsValid: true,
                        DeviceIndex: byName.Index,
                        DeviceName: byName.Name,
                        DisplayLabelTr: $"Mikrofon: {byName.Name} ({byName.Index})");
                }
            }

            return _captureFactory.DescribeSelectedDevice(_settings.MicDeviceNumber);
        }
        catch
        {
            return new SelectedMicrophoneStatus(
                IsValid: false,
                DeviceIndex: _settings.MicDeviceNumber,
                DeviceName: "Bulunamadı",
                DisplayLabelTr: ErrorMicrophoneUnavailable);
        }
    }

    private SpeechAvailabilitySnapshot SafeGetAvailabilitySnapshot()
    {
        try
        {
            return _transcriber.GetAvailabilitySnapshot();
        }
        catch
        {
            return new SpeechAvailabilitySnapshot(
                ResolvedSpeechRoot: _settings.BaseDirectory,
                WhisperCode: _transcriber.IsWhisperAvailable ? WhisperAvailabilityCode.Ready : WhisperAvailabilityCode.ModelMissing,
                WhisperStatusTr: _transcriber.IsWhisperAvailable ? "Whisper çalışmaya hazır" : ErrorWhisperModelMissing,
                WhisperExePath: _settings.ResolvePath(_settings.WhisperExe),
                WhisperExeExists: _transcriber.IsWhisperAvailable,
                WhisperModelPath: _settings.ResolvePath(_settings.WhisperModel),
                WhisperModelExists: _transcriber.IsWhisperAvailable,
                PiperCode: _synthesizer.IsPiperAvailable ? PiperAvailabilityCode.Ready : PiperAvailabilityCode.ModelMissing,
                PiperStatusTr: _synthesizer.IsPiperAvailable ? "Piper hazır" : WarningPiperUnavailable,
                PiperExePath: _settings.ResolvePath(_settings.PiperExe),
                PiperExeExists: _synthesizer.IsPiperAvailable,
                PiperVoicePath: _settings.ResolvePath(_settings.PiperVoice),
                PiperVoiceExists: _synthesizer.IsPiperAvailable,
                PiperVoiceConfigExists: _synthesizer.IsPiperAvailable);
        }
    }

    private string? ValidateConfigRequest(VoiceRuntimeConfigRequest request)
    {
        if (request.MicDeviceNumber is < -1 or > 64)
        {
            return "Mikrofon aygıt dizini geçersiz.";
        }

        if (request.MaxSpeechSeconds is < MinMaxDurationSeconds or > MaxAllowedDurationSeconds)
        {
            return $"Azami kayıt süresi {MinMaxDurationSeconds}-{MaxAllowedDurationSeconds} saniye arasında olmalıdır.";
        }

        if (!IsSafePathInput(request.WhisperExe) ||
            !IsSafePathInput(request.WhisperModel) ||
            !IsSafePathInput(request.PiperExe) ||
            !IsSafePathInput(request.PiperVoice))
        {
            return "Geçersiz dosya yolu karakteri içeriyor.";
        }

        return null;
    }

    private static bool IsSafePathInput(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (value.Length > 512)
        {
            return false;
        }

        return value.IndexOfAny(['\0', '\r', '\n', '<', '>', '|', '"', '*', '?']) < 0;
    }

    private void ApplyPendingConfigIfIdleLocked()
    {
        if (_pendingConfigUpdate is not null && !IsBusyState(_state))
        {
            var pending = _pendingConfigUpdate;
            _pendingConfigUpdate = null;
            ApplyConfigLocked(pending);
        }
    }

    private void ApplyConfigLocked(VoiceRuntimeConfigRequest request)
    {
        if (request.ResetPathsToDefaults)
        {
            _settings.WhisperExe = _baselineSettings.WhisperExe;
            _settings.WhisperModel = _baselineSettings.WhisperModel;
            _settings.PiperExe = _baselineSettings.PiperExe;
            _settings.PiperVoice = _baselineSettings.PiperVoice;
        }

        if (request.WhisperExe is not null)
        {
            _settings.WhisperExe = string.IsNullOrWhiteSpace(request.WhisperExe)
                ? _baselineSettings.WhisperExe
                : request.WhisperExe.Trim();
        }

        if (request.WhisperModel is not null)
        {
            _settings.WhisperModel = string.IsNullOrWhiteSpace(request.WhisperModel)
                ? _baselineSettings.WhisperModel
                : request.WhisperModel.Trim();
        }

        if (request.PiperExe is not null)
        {
            _settings.PiperExe = string.IsNullOrWhiteSpace(request.PiperExe)
                ? _baselineSettings.PiperExe
                : request.PiperExe.Trim();
        }

        if (request.PiperVoice is not null)
        {
            _settings.PiperVoice = string.IsNullOrWhiteSpace(request.PiperVoice)
                ? _baselineSettings.PiperVoice
                : request.PiperVoice.Trim();
        }

        if (request.MicDeviceNumber.HasValue)
        {
            _settings.MicDeviceNumber = request.MicDeviceNumber.Value < 0
                ? _baselineSettings.MicDeviceNumber
                : request.MicDeviceNumber.Value;
        }

        if (request.PreferredMicDeviceName is not null)
        {
            _settings.PreferredMicDeviceName = string.IsNullOrWhiteSpace(request.PreferredMicDeviceName)
                ? null
                : request.PreferredMicDeviceName.Trim();
        }

        if (request.MaxSpeechSeconds.HasValue)
        {
            _settings.MaxSpeechSeconds = ClampDurationSeconds(request.MaxSpeechSeconds.Value);
        }

        _sequence++;
    }

    private bool TryTransitionSession(ActiveVoiceSession session, VoiceSessionState nextState, string labelTr)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_activeSession, session) || session.CancelRequested || session.SessionCts.IsCancellationRequested)
            {
                return false;
            }

            TransitionLocked(nextState, labelTr);
            return true;
        }
    }

    private void MarkCancelledIfStillActive(ActiveVoiceSession session)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_activeSession, session))
            {
                _lastErrorStage = null;
                _lastErrorMessageTr = null;
                _lastTtsWarningTr = null;
                TransitionLocked(VoiceSessionState.Cancelled, LabelCancelled);
            }
        }

        _historyStore?.UpdateInteraction(
            session.SessionId,
            stage: ConversationStage.Cancelled,
            statusLabelTr: "İptal edildi.");
    }

    private void SetSessionError(ActiveVoiceSession session, string errorStage, string statusLabelTr, string errorMessageTr)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_activeSession, session) || session.CancelRequested)
            {
                return;
            }

            SetErrorLocked(errorStage, statusLabelTr, errorMessageTr);
        }

        _historyStore?.UpdateInteraction(
            session.SessionId,
            stage: ConversationStage.Failed,
            statusLabelTr: statusLabelTr,
            errorStage: errorStage,
            errorMessageTr: errorMessageTr);
    }

    private void SetErrorLocked(string errorStage, string statusLabelTr, string errorMessageTr)
    {
        _lastErrorStage = errorStage;
        _lastErrorMessageTr = errorMessageTr;
        TransitionLocked(VoiceSessionState.Error, statusLabelTr);
    }

    private void CancelActivePlaybackLocked()
    {
        var cts = _activePlaybackCts;
        _activePlaybackCts = null;
        _activePlaybackSessionId = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private void TransitionLocked(VoiceSessionState nextState, string labelTr)
    {
        _state = nextState;
        _statusLabelTr = labelTr;
        _sequence++;
    }

    private VoiceActionResponse CreateActionLocked(bool accepted, bool alreadyRecording, string? errorMessageTr)
    {
        return new VoiceActionResponse(
            Accepted: accepted,
            AlreadyRecording: alreadyRecording,
            State: _state.ToString(),
            StatusLabelTr: _statusLabelTr,
            SessionId: _activeSession?.SessionId ?? _lastSessionId,
            Sequence: _sequence,
            ErrorMessageTr: errorMessageTr,
            HistoryVersion: _historyStore?.Version ?? 0);
    }

    private static bool IsBusyState(VoiceSessionState state)
    {
        return state is VoiceSessionState.Recording
            or VoiceSessionState.Stopping
            or VoiceSessionState.Transcribing
            or VoiceSessionState.Thinking
            or VoiceSessionState.Speaking;
    }

    private static int ClampDurationSeconds(int seconds)
    {
        return Math.Clamp(seconds <= 0 ? 30 : seconds, MinMaxDurationSeconds, MaxAllowedDurationSeconds);
    }

    private static void StopAndDisposeRecordingResources(ActiveVoiceSession session)
    {
        try { session.Capture.Dispose(); } catch { }
        DisposeSessionResources(session);
    }

    private static void DisposeSessionResources(ActiveVoiceSession session)
    {
        try { session.Capture?.Dispose(); } catch { }
        try { session.MicTempFile?.Dispose(); } catch { }
        try { session.MaxDurationCts?.Dispose(); } catch { }
        try { session.SessionCts?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        ActiveVoiceSession? active;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelActivePlaybackLocked();
            active = _activeSession;
            _activeSession = null;
        }

        if (active is not null)
        {
            active.CancelRequested = true;
            try { active.MaxDurationCts.Cancel(); } catch { }
            try { active.SessionCts.Cancel(); } catch { }
            StopAndDisposeRecordingResources(active);
        }
    }

    private sealed class ActiveVoiceSession(
        string SessionId,
        bool UseCampaignContext,
        bool SpeakAnswer,
        int MaxDurationSeconds,
        int MicDeviceIndex,
        string MicDeviceName,
        DateTimeOffset StartedUtc,
        IAudioCaptureSession Capture,
        TemporaryFile MicTempFile,
        CancellationTokenSource SessionCts,
        CancellationTokenSource MaxDurationCts)
    {
        public string SessionId { get; } = SessionId;
        public bool UseCampaignContext { get; } = UseCampaignContext;
        public bool SpeakAnswer { get; } = SpeakAnswer;
        public int MaxDurationSeconds { get; } = MaxDurationSeconds;
        public int MicDeviceIndex { get; } = MicDeviceIndex;
        public string MicDeviceName { get; } = MicDeviceName;
        public DateTimeOffset StartedUtc { get; } = StartedUtc;
        public DateTimeOffset? StoppedUtc { get; set; }
        public IAudioCaptureSession Capture { get; } = Capture;
        public TemporaryFile MicTempFile { get; } = MicTempFile;
        public CancellationTokenSource SessionCts { get; } = SessionCts;
        public CancellationTokenSource MaxDurationCts { get; } = MaxDurationCts;
        public bool StopRequested { get; set; }
        public bool CancelRequested { get; set; }
        public bool PlaybackStopRequested { get; set; }
    }

    private sealed record PendingConfirmationState(
        string SessionId,
        string RawTranscript,
        string NormalizedInterpretation,
        string DetectedIntent,
        string ConfirmationPromptTr,
        bool UseCampaignContext,
        bool SpeakAnswer);
}
