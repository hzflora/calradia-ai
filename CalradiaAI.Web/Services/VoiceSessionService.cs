using System.Diagnostics;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Speech;

namespace CalradiaAI.Web.Services;

public enum VoiceSessionState
{
    Idle,
    Recording,
    Stopping,
    Transcribing,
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
    string? PrivacyNoticeTr);

public sealed record VoiceActionResponse(
    bool Accepted,
    bool AlreadyRecording,
    string State,
    string StatusLabelTr,
    string? SessionId,
    long Sequence,
    string? ErrorMessageTr);

public interface IVoiceSessionService : IDisposable
{
    VoiceStatusResponse GetStatus();

    VoiceActionResponse StartRecording(VoiceStartRequest? request = null);

    Task<VoiceActionResponse> StopRecordingAsync(string? sessionId = null);

    Task<VoiceActionResponse> CancelAsync();

    VoiceRuntimeConfigResponse ApplyRuntimeConfig(VoiceRuntimeConfigRequest request);

    Task<VoiceMicTestResponse> TestMicrophoneAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages the single local push-to-talk voice session for Bannerlord's native Gauntlet overlay:
/// NAudio microphone capture -> local Whisper STT -> shared IInGameAdvisorService (Gemini Helium)
/// -> optional local Piper TTS + NAudio playback.
///
/// Guarantees:
/// - Only one active voice session at a time; duplicate start while recording is idempotent.
/// - Context, TTS, and technical settings are captured atomically at start and never mutated mid-session.
/// - Hard max recording duration automatically stops capture if key-up is missed.
/// - Temporary microphone and TTS WAV files are always deleted in finally blocks.
/// - Raw audio bytes are never sent to Gemini and never written to logs.
/// - Explicit Turkish diagnostics distinguish missing Whisper executable, missing Whisper model,
///   Whisper launch failure, missing microphone, and missing Piper.
/// - Missing Piper gracefully falls back to text-only answer with a Turkish warning.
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
    public const string LabelThinking = "Gemini yanıtı hazırlanıyor";
    public const string LabelSpeaking = "Yanıt seslendiriliyor";
    public const string LabelCancelled = "İptal edildi";
    public const string ErrorMicrophoneUnavailable = "Mikrofon kullanılamıyor";
    public const string ErrorWhisperExeMissing = "Whisper uygulaması bulunamadı";
    public const string ErrorWhisperModelMissing = "Whisper modeli bulunamadı";
    public const string ErrorWhisperLaunchFailed = "Whisper başlatılamadı";
    public const string WarningPiperUnavailable = "Piper kullanılamıyor";

    private readonly SpeechSettings _settings;
    private readonly SpeechSettings _baselineSettings;
    private readonly IAudioCaptureFactory _captureFactory;
    private readonly ISpeechTranscriber _transcriber;
    private readonly ISpeechSynthesizer _synthesizer;
    private readonly IAudioPlayer _audioPlayer;
    private readonly IInGameAdvisorService _advisorService;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly TimeSpan _micTestDuration;
    private readonly object _gate = new();

    private ActiveVoiceSession? _activeSession;
    private Task _pipelineTask = Task.CompletedTask;
    private VoiceSessionState _state = VoiceSessionState.Idle;
    private string _statusLabelTr = LabelIdle;
    private string? _lastSessionId;
    private long _sequence;
    private bool _lastUseCampaignContext = true;
    private bool _lastSpeakAnswer = true;
    private string? _lastTranscript;
    private string? _lastAnswer;
    private string? _lastContextStatusLabelTr;
    private string? _lastContextStatusKind;
    private long _lastElapsedMs;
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
        TimeSpan? micTestDuration = null)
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
                PrivacyNoticeTr: GeminiAdvisorOptions.FreeTierPrivacyDisclosureTr);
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
                // Never mutate parameters of an active recording or in-flight pipeline.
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
                // Idempotent duplicate key-down protection: never open a second microphone stream.
                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: true,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: _activeSession.SessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null);
            }

            if (IsBusyState(_state))
            {
                return CreateActionLocked(
                    accepted: false,
                    alreadyRecording: false,
                    "Önceki sesli işlem henüz tamamlanmadı.");
            }

            ApplyPendingConfigIfIdleLocked();
        }

        var availability = SafeGetAvailabilitySnapshot();
        if (!availability.IsWhisperReady || !_transcriber.IsWhisperAvailable)
        {
            var whisperError = string.IsNullOrWhiteSpace(availability.WhisperStatusTr) || availability.IsWhisperReady
                ? ErrorWhisperModelMissing
                : availability.WhisperStatusTr;
            lock (_gate)
            {
                SetErrorLocked(whisperError, whisperError);
                return CreateActionLocked(accepted: false, alreadyRecording: false, whisperError);
            }
        }

        var micStatus = ResolveActiveMicrophone(SafeEnumerateMicrophones());
        if (!micStatus.IsValid)
        {
            lock (_gate)
            {
                SetErrorLocked(ErrorMicrophoneUnavailable, ErrorMicrophoneUnavailable);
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
            var sessionId = Guid.NewGuid().ToString("N");

            var session = new ActiveVoiceSession(
                SessionId: sessionId,
                UseCampaignContext: effectiveRequest.UseCampaignContext,
                SpeakAnswer: effectiveRequest.SpeakAnswer,
                MaxDurationSeconds: maxDurationSeconds,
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
                        ErrorMessageTr: null);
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
                _lastSessionId = sessionId;
                _lastUseCampaignContext = effectiveRequest.UseCampaignContext;
                _lastSpeakAnswer = effectiveRequest.SpeakAnswer;
                _lastErrorMessageTr = null;
                _lastTtsWarningTr = null;
                TransitionLocked(VoiceSessionState.Recording, LabelRecording);

                // Hard recording duration safety guard in case key-up is missed.
                _ = WatchMaxRecordingDurationAsync(session);

                return new VoiceActionResponse(
                    Accepted: true,
                    AlreadyRecording: false,
                    State: _state.ToString(),
                    StatusLabelTr: _statusLabelTr,
                    SessionId: sessionId,
                    Sequence: _sequence,
                    ErrorMessageTr: null);
            }
        }
        catch (Exception)
        {
            try { capture?.Dispose(); } catch { }
            try { micTempFile?.Dispose(); } catch { }
            try { maxDurationCts?.Dispose(); } catch { }
            try { sessionCts?.Dispose(); } catch { }

            lock (_gate)
            {
                SetErrorLocked(ErrorMicrophoneUnavailable, ErrorMicrophoneUnavailable);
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
                    ErrorMessageTr: null));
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
                    ErrorMessageTr: null));
            }

            sessionToProcess = _activeSession;
            sessionToProcess.StopRequested = true;
            try { sessionToProcess.MaxDurationCts.Cancel(); } catch { }

            TransitionLocked(VoiceSessionState.Stopping, LabelStopping);
            _pipelineTask = Task.Run(() => RunPipelineAsync(sessionToProcess));

            return Task.FromResult(new VoiceActionResponse(
                Accepted: true,
                AlreadyRecording: false,
                State: _state.ToString(),
                StatusLabelTr: _statusLabelTr,
                SessionId: sessionToProcess.SessionId,
                Sequence: _sequence,
                ErrorMessageTr: null));
        }
    }

    public async Task<VoiceActionResponse> CancelAsync()
    {
        ActiveVoiceSession? recordingToDispose = null;
        Task pipelineToWait = Task.CompletedTask;

        lock (_gate)
        {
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
                    ErrorMessageTr: null);
            }

            activeToCancel.CancelRequested = true;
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

            _lastErrorMessageTr = null;
            _lastTtsWarningTr = null;
            TransitionLocked(VoiceSessionState.Cancelled, LabelCancelled);
        }

        if (recordingToDispose is not null)
        {
            // Release microphone and temporary WAV deterministically outside the lock.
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
                    ErrorMessageTr: null);
            }
        }

        try
        {
            await pipelineToWait.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Cancellation unwind continues safely in the background finally block.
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
                ErrorMessageTr: null);
        }
    }

    private async Task WatchMaxRecordingDurationAsync(ActiveVoiceSession session)
    {
        try
        {
            await _delayAsync(TimeSpan.FromSeconds(session.MaxDurationSeconds), session.MaxDurationCts.Token)
                .ConfigureAwait(false);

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
            catch (Exception)
            {
                SetSessionError(session, ErrorMicrophoneUnavailable, ErrorMicrophoneUnavailable);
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

            if (signal.SampleCount == 0 || !signal.HasAudibleInput || signal.DurationSeconds < MinimumSpeechDurationSeconds)
            {
                SetSessionError(
                    session,
                    "Kayıt çok kısa veya ses algılanmadı.",
                    "Kayıt çok kısa veya ses algılanmadı. Mikrofona yakın konuşup tekrar dene.");
                return;
            }

            if (!TryTransitionSession(session, VoiceSessionState.Transcribing, LabelTranscribing))
            {
                return;
            }

            string transcript;
            try
            {
                transcript = (await _transcriber.TranscribeAsync(session.MicTempFile.Path, token).ConfigureAwait(false)).Trim();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }
            catch (FileNotFoundException ex)
            {
                var label = string.IsNullOrWhiteSpace(ex.Message) ? ErrorWhisperModelMissing : ex.Message;
                SetSessionError(session, label, label);
                return;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                SetSessionError(session, ErrorWhisperLaunchFailed, ErrorWhisperLaunchFailed);
                return;
            }
            catch (Exception ex)
            {
                var message = string.IsNullOrWhiteSpace(ex.Message)
                    ? ErrorWhisperLaunchFailed
                    : ex.Message;
                SetSessionError(session, message, message);
                return;
            }
            finally
            {
                // Delete temporary microphone WAV as soon as Whisper finishes (never retain raw audio).
                try { session.MicTempFile.Dispose(); } catch { }
            }

            if (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }

            if (string.IsNullOrWhiteSpace(transcript))
            {
                SetSessionError(
                    session,
                    "Konuşma algılanamadı.",
                    "Konuşma algılanamadı. Daha net konuşup tekrar dene.");
                return;
            }

            lock (_gate)
            {
                if (!ReferenceEquals(_activeSession, session))
                {
                    return;
                }

                _lastTranscript = transcript;
                TransitionLocked(VoiceSessionState.Thinking, LabelThinking);
            }

            InGameAdvisorAskResponse advisorResult;
            try
            {
                // Strictly text-only: microphone bytes are NEVER sent to Gemini.
                advisorResult = await _advisorService.AskAsync(
                    transcript,
                    session.UseCampaignContext,
                    token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
            {
                MarkCancelledIfStillActive(session);
                return;
            }
            catch (Exception ex)
            {
                var message = string.IsNullOrWhiteSpace(ex.Message)
                    ? "Gemini yanıtı alınamadı."
                    : ex.Message;
                SetSessionError(session, message, message);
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
                    ? "Gemini yanıtı alınamadı."
                    : advisorResult.ErrorMessageTr;

                lock (_gate)
                {
                    if (!ReferenceEquals(_activeSession, session))
                    {
                        return;
                    }

                    _lastContextStatusLabelTr = advisorResult.ContextStatusLabelTr;
                    _lastContextStatusKind = advisorResult.ContextStatusKind;
                    _lastElapsedMs = advisorResult.ElapsedMilliseconds > 0
                        ? advisorResult.ElapsedMilliseconds
                        : watch.ElapsedMilliseconds;
                    SetErrorLocked(errorMessage, errorMessage);
                }
                return;
            }

            var rawAnswer = advisorResult.Answer;
            string? ttsWarning = null;

            lock (_gate)
            {
                if (!ReferenceEquals(_activeSession, session))
                {
                    return;
                }

                _lastTranscript = transcript;
                _lastAnswer = rawAnswer;
                _lastContextStatusLabelTr = advisorResult.ContextStatusLabelTr;
                _lastContextStatusKind = advisorResult.ContextStatusKind;
                _lastElapsedMs = advisorResult.ElapsedMilliseconds > 0
                    ? advisorResult.ElapsedMilliseconds
                    : watch.ElapsedMilliseconds;
                _lastErrorMessageTr = null;
                _lastTtsWarningTr = null;
                _sequence++;
            }

            if (session.SpeakAnswer)
            {
                if (!_synthesizer.IsPiperAvailable)
                {
                    ttsWarning = WarningPiperUnavailable;
                }
                else
                {
                    if (!TryTransitionSession(session, VoiceSessionState.Speaking, LabelSpeaking))
                    {
                        return;
                    }

                    using var ttsTempFile = new TemporaryFile("tts", ".wav");
                    try
                    {
                        await _synthesizer.SynthesizeAsync(rawAnswer, ttsTempFile.Path, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        await _audioPlayer.PlayAsync(ttsTempFile.Path, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested || session.CancelRequested)
                    {
                        MarkCancelledIfStillActive(session);
                        return;
                    }
                    catch (FileNotFoundException)
                    {
                        ttsWarning = WarningPiperUnavailable;
                    }
                    catch (Exception)
                    {
                        ttsWarning = WarningPiperUnavailable;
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
                _lastErrorMessageTr = null;
                TransitionLocked(VoiceSessionState.Idle, LabelIdle);
            }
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
            // -1 restores the user's original settings.json MicDeviceNumber without touching settings.json.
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
                _lastErrorMessageTr = null;
                _lastTtsWarningTr = null;
                TransitionLocked(VoiceSessionState.Cancelled, LabelCancelled);
            }
        }
    }

    private void SetSessionError(ActiveVoiceSession session, string statusLabelTr, string errorMessageTr)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_activeSession, session) || session.CancelRequested)
            {
                return;
            }

            SetErrorLocked(statusLabelTr, errorMessageTr);
        }
    }

    private void SetErrorLocked(string statusLabelTr, string errorMessageTr)
    {
        _lastErrorMessageTr = errorMessageTr;
        TransitionLocked(VoiceSessionState.Error, statusLabelTr);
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
            ErrorMessageTr: errorMessageTr);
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
        try { session.Capture.Dispose(); } catch { }
        try { session.MicTempFile.Dispose(); } catch { }
        try { session.MaxDurationCts.Dispose(); } catch { }
        try { session.SessionCts.Dispose(); } catch { }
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
        IAudioCaptureSession Capture,
        TemporaryFile MicTempFile,
        CancellationTokenSource SessionCts,
        CancellationTokenSource MaxDurationCts)
    {
        public string SessionId { get; } = SessionId;
        public bool UseCampaignContext { get; } = UseCampaignContext;
        public bool SpeakAnswer { get; } = SpeakAnswer;
        public int MaxDurationSeconds { get; } = MaxDurationSeconds;
        public IAudioCaptureSession Capture { get; } = Capture;
        public TemporaryFile MicTempFile { get; } = MicTempFile;
        public CancellationTokenSource SessionCts { get; } = SessionCts;
        public CancellationTokenSource MaxDurationCts { get; } = MaxDurationCts;
        public bool StopRequested { get; set; }
        public bool CancelRequested { get; set; }
    }
}
