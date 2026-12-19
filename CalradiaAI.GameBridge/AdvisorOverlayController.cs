using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Manages the native Bannerlord v1.4.8.119303 Gauntlet UI overlay lifecycle,
    /// hotkey toggle (F10), native push-to-talk trigger (F8), focus/input-restriction handoff,
    /// main-thread UI marshaling, and non-blocking companion backend requests.
    /// Read-only: never mutates campaign state, save data, or game time control.
    /// </summary>
    internal sealed class AdvisorOverlayController : IDisposable
    {
        private const string LayerName = "CalradiaAIAdvisorOverlay";
        private const string MovieName = "CalradiaAIAdvisorOverlay";
        private const int LayerLocalOrder = 4000;
        private const int VoiceStatusPollIntervalMs = 200;

        private readonly AdvisorOverlayConfig _config;
        private readonly InputKey _toggleKey;
        private readonly InputKey _pushToTalkKey;
        private readonly PushToTalkStateMachine _ptt;
        private readonly ICompanionAdvisorClient _client;
        private readonly GameBridgeLogger _logger;
        private readonly AdvisorOverlayStateMachine _state;
        private readonly object _queueLock = new object();
        private readonly Queue<Action> _mainThreadQueue = new Queue<Action>();

        private ScreenBase _attachedScreen;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movieIdentifier;
        private AdvisorOverlayViewModel _viewModel;
        private CancellationTokenSource _activeRequestCts;
        private CancellationTokenSource _voicePollCts;
        private string _activeVoiceSessionId;
        private bool _voiceStartInFlight;
        private bool _voiceStopPending;
        private bool _voiceCancelPending;
        private bool _disposed;

        public bool IsOpen => _layer != null;

        public AdvisorOverlayController(
            AdvisorOverlayConfig config,
            ICompanionAdvisorClient client,
            GameBridgeLogger logger)
        {
            _config = config ?? new AdvisorOverlayConfig();
            _client = client ?? new CompanionAdvisorClient();
            _logger = logger;
            _state = new AdvisorOverlayStateMachine(_config);
            _toggleKey = ResolveInputKey(_config.ToggleKeyName, InputKey.F10);
            _pushToTalkKey = ResolveInputKey(_config.PushToTalkKeyName, InputKey.F8);
            _ptt = new PushToTalkStateMachine(_config.MaxRecordingSeconds);
            _activeVoiceSessionId = string.Empty;
        }

        public void OnMainThreadTick(bool hasActiveCampaign)
        {
            if (_disposed)
            {
                return;
            }

            DrainMainThreadQueue();

            var campaignActive = hasActiveCampaign && Campaign.Current != null;

            // If campaign ended or top screen changed unexpectedly while open, tear down cleanly
            // so keyboard/mouse input restrictions and microphone/audio sessions can never remain stuck.
            if (IsOpen)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!campaignActive || currentTop == null || !ReferenceEquals(currentTop, _attachedScreen))
                {
                    CloseOverlay("Ekran veya kampanya değiştiği için kapatıldı.");
                    return;
                }

                if (Input.IsKeyPressed(InputKey.Escape))
                {
                    CloseOverlay("ESC ile kapatıldı.");
                    return;
                }

                // Allow closing with the configured toggle key only when not actively typing inside EditableTextWidget.
                if (IsToggleShortcutPressed() && (_layer == null || !_layer.IsFocusedOnInput()))
                {
                    CloseOverlay("Kısayol ile kapatıldı.");
                    return;
                }

                EvaluatePushToTalkTick(allowStart: !_state.IsBusy, forceCancel: false);
                return;
            }

            if (!campaignActive)
            {
                if (_ptt.IsRecording || _state.IsVoiceBusy)
                {
                    CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
                }

                return;
            }

            // While overlay is closed during active campaign:
            // - Never block normal gameplay input.
            // - Allow F10 overlay toggle when another layer is not focused on text input.
            // - Allow F8 push-to-talk cleanly, and cancel on ESC if a voice turn is active.
            if (_state.IsVoiceBusy && Input.IsKeyPressed(InputKey.Escape))
            {
                CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
                return;
            }

            if (IsToggleShortcutPressed() && !IsAnotherLayerFocusedOnInput())
            {
                OpenOverlay();
                return;
            }

            EvaluatePushToTalkTick(allowStart: !_state.IsBusy && !IsAnotherLayerFocusedOnInput(), forceCancel: false);
        }

        public void OnCampaignEnded()
        {
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            CloseOverlay("Kampanya oturumu sona erdi.");
            CancelActiveRequest();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: true);
            CloseOverlay("Modül kapatılıyor.");
            CancelActiveRequest();
        }

        private void EvaluatePushToTalkTick(bool allowStart, bool forceCancel)
        {
            var isKeyDown = Input.IsKeyDown(_pushToTalkKey) || Input.IsKeyDownImmediate(_pushToTalkKey);
            var isKeyPressed = Input.IsKeyPressed(_pushToTalkKey);
            var isKeyReleased = Input.IsKeyReleased(_pushToTalkKey);
            var modifiersMatch = ArePushToTalkModifiersMatching();

            var action = _ptt.EvaluateTick(
                isKeyDown: isKeyDown,
                isKeyPressed: isKeyPressed,
                isKeyReleased: isKeyReleased,
                modifiersMatch: modifiersMatch,
                allowStart: allowStart,
                forceCancel: forceCancel,
                utcNow: DateTimeOffset.UtcNow);

            switch (action)
            {
                case PushToTalkAction.StartRecording:
                    BeginPushToTalkRecording();
                    break;
                case PushToTalkAction.StopRecording:
                    StopPushToTalkRecording();
                    break;
                case PushToTalkAction.Cancel:
                    CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
                    break;
            }
        }

        private void BeginPushToTalkRecording()
        {
            if (!_state.TryBeginVoiceRecording(out var useCampaignContext, out var speakAnswer))
            {
                _ptt.NotifyRecordingRejectedOrEnded();
                return;
            }

            _activeVoiceSessionId = string.Empty;
            _voiceStartInFlight = true;
            _voiceStopPending = false;
            _voiceCancelPending = false;
            _viewModel?.SyncAllProperties();

            var maxSeconds = _config.MaxRecordingSeconds;
            _logger?.Debug("Bas-konuş kaydı başlatılıyor (" + _config.FormatPushToTalkShortcutLabel() + ").");

            Task.Run(async () =>
            {
                var startResult = await _client.StartVoiceRecordingAsync(
                    useCampaignContext,
                    speakAnswer,
                    maxSeconds,
                    CancellationToken.None).ConfigureAwait(false);

                EnqueueMainThread(() =>
                {
                    _voiceStartInFlight = false;

                    if (_voiceCancelPending || _disposed)
                    {
                        _voiceCancelPending = false;
                        _voiceStopPending = false;
                        _ptt.Reset();
                        if (startResult.BackendReachable && startResult.Accepted)
                        {
                            FireAndForgetBackendVoiceCancel();
                        }
                        return;
                    }

                    _state.ApplyVoiceStartResult(startResult);
                    _viewModel?.SyncAllProperties();

                    if (!startResult.BackendReachable || !startResult.Accepted)
                    {
                        _voiceStopPending = false;
                        _ptt.NotifyRecordingRejectedOrEnded();
                        return;
                    }

                    _activeVoiceSessionId = startResult.SessionId ?? string.Empty;
                    StartVoiceStatusPolling();

                    if (_voiceStopPending)
                    {
                        _voiceStopPending = false;
                        SendStopToBackend(_activeVoiceSessionId);
                    }
                });
            });
        }

        private void StopPushToTalkRecording()
        {
            _state.MarkVoiceStopping();
            _viewModel?.SyncAllProperties();

            if (_voiceStartInFlight)
            {
                _voiceStopPending = true;
                return;
            }

            SendStopToBackend(_activeVoiceSessionId);
        }

        private void SendStopToBackend(string sessionId)
        {
            StartVoiceStatusPolling();

            Task.Run(async () =>
            {
                var stopResult = await _client.StopVoiceRecordingAsync(sessionId, CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    if (!stopResult.BackendReachable)
                    {
                        StopVoiceStatusPolling();
                        _state.ApplyVoiceStatusResult(new CompanionVoiceStatusResult(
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
                            maxDurationSeconds: _config.MaxRecordingSeconds,
                            useCampaignContext: _state.UseCampaignContext,
                            speakAnswer: _state.VoiceOutputEnabled,
                            transcript: string.Empty,
                            answer: string.Empty,
                            contextStatusLabelTr: string.Empty,
                            contextStatusKind: "Warning",
                            elapsedMilliseconds: 0,
                            errorMessageTr: "Web bağlantısı yok",
                            ttsWarningTr: string.Empty,
                            privacyNoticeTr: CompanionAdvisorClient.DefaultPrivacyNoticeTr));
                        _viewModel?.SyncAllProperties();
                    }
                });
            });
        }

        private void StartVoiceStatusPolling()
        {
            if (_disposed)
            {
                return;
            }

            StopVoiceStatusPolling();
            var pollCts = new CancellationTokenSource();
            _voicePollCts = pollCts;
            var token = pollCts.Token;

            Task.Run(async () =>
            {
                try
                {
                    while (!token.IsCancellationRequested && !_disposed)
                    {
                        var status = await _client.GetVoiceStatusAsync(token).ConfigureAwait(false);
                        var shouldContinue = status.BackendReachable && status.IsBusy;

                        EnqueueMainThread(() =>
                        {
                            if (!ReferenceEquals(_voicePollCts, pollCts))
                            {
                                return;
                            }

                            _state.ApplyVoiceStatusResult(status);
                            if (!status.IsRecording)
                            {
                                _ptt.NotifyRecordingRejectedOrEnded();
                            }

                            if (!shouldContinue)
                            {
                                _activeVoiceSessionId = string.Empty;
                                ClearVoicePollReference(pollCts);
                            }

                            _viewModel?.SyncAllProperties();
                        });

                        if (!shouldContinue)
                        {
                            break;
                        }

                        await Task.Delay(VoiceStatusPollIntervalMs, token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Polling stopped cleanly.
                }
                catch (Exception ex)
                {
                    _logger?.Debug("Ses durumu yoklaması durdu: " + ex.Message);
                }
            });
        }

        private void StopVoiceStatusPolling()
        {
            var cts = Interlocked.Exchange(ref _voicePollCts, null);
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }

        private void ClearVoicePollReference(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_voicePollCts, cts))
            {
                _voicePollCts = null;
            }

            try { cts.Dispose(); } catch { }
        }

        private void CancelActiveVoice(bool sendBackendCancel, bool waitBriefly)
        {
            var hadVoiceActivity = _ptt.IsRecording || _state.IsVoiceBusy || _voiceStartInFlight || !string.IsNullOrEmpty(_activeVoiceSessionId);
            _ptt.Reset();
            StopVoiceStatusPolling();
            _voiceStopPending = false;
            if (_voiceStartInFlight)
            {
                _voiceCancelPending = true;
            }

            _activeVoiceSessionId = string.Empty;

            if (hadVoiceActivity)
            {
                _state.MarkCancelled();
                _viewModel?.SyncAllProperties();
            }

            if (sendBackendCancel && hadVoiceActivity)
            {
                var cancelTask = Task.Run(() => _client.CancelVoiceAsync(CancellationToken.None));
                if (waitBriefly)
                {
                    try { cancelTask.Wait(TimeSpan.FromMilliseconds(500)); } catch { }
                }
            }
        }

        private void FireAndForgetBackendVoiceCancel()
        {
            Task.Run(async () =>
            {
                try { await _client.CancelVoiceAsync(CancellationToken.None).ConfigureAwait(false); }
                catch { }
            });
        }

        private void OpenOverlay()
        {
            if (IsOpen || _disposed)
            {
                return;
            }

            var topScreen = ScreenManager.TopScreen;
            if (topScreen == null)
            {
                return;
            }

            try
            {
                _viewModel = new AdvisorOverlayViewModel(
                    _state,
                    onSend: HandleSendRequested,
                    onCancel: HandleCancelRequested,
                    onClose: () => CloseOverlay("Kapat düğmesiyle kapatıldı."),
                    onRefreshStatus: HandleRefreshStatusRequested,
                    onClearHistory: HandleClearHistoryRequested);

                _layer = new GauntletLayer(LayerName, LayerLocalOrder, false);
                _movieIdentifier = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.IsFocusLayer = true;

                _attachedScreen = topScreen;
                _attachedScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);

                _viewModel.SyncAllProperties();
                _logger?.Info("Yerel oyun içi danışman arayüzü açıldı (" + _config.FormatShortcutLabel() + ").");

                // Refresh backend/context and local speech readiness without spending any Gemini quota.
                HandleRefreshStatusRequested();
            }
            catch (Exception ex)
            {
                _logger?.Error("Oyun içi danışman arayüzü açılamadı.", ex);
                CloseOverlay("Açılış hatası sonrası temizlik.");
            }
        }

        private void CloseOverlay(string reason)
        {
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            CancelActiveRequest();

            var layer = _layer;
            var screen = _attachedScreen;
            var movie = _movieIdentifier;
            var vm = _viewModel;

            _layer = null;
            _attachedScreen = null;
            _movieIdentifier = null;
            _viewModel = null;

            if (layer == null)
            {
                return;
            }

            try
            {
                ScreenManager.TryLoseFocus(layer);
            }
            catch
            {
                // Ignore teardown focus errors.
            }

            try
            {
                layer.InputRestrictions.ResetInputRestrictions();
                layer.IsFocusLayer = false;
            }
            catch
            {
                // Ignore teardown input errors.
            }

            try
            {
                if (movie != null)
                {
                    layer.ReleaseMovie(movie);
                }
            }
            catch
            {
                // Ignore movie release errors.
            }

            try
            {
                if (screen != null && screen.HasLayer(layer))
                {
                    screen.RemoveLayer(layer);
                }
            }
            catch
            {
                // Ignore layer removal errors.
            }

            try
            {
                vm?.OnFinalize();
            }
            catch
            {
                // Ignore ViewModel finalization errors.
            }

            _logger?.Debug("Oyun içi danışman arayüzü kapatıldı: " + reason);
        }

        private void HandleRefreshStatusRequested()
        {
            if (_disposed)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            var token = cts.Token;

            Task.Run(async () =>
            {
                try
                {
                    var advisorTask = _client.GetStatusAsync(token);
                    var voiceTask = _client.GetVoiceStatusAsync(token);
                    await Task.WhenAll(advisorTask, voiceTask).ConfigureAwait(false);

                    var status = advisorTask.Result;
                    var voiceStatus = voiceTask.Result;

                    EnqueueMainThread(() =>
                    {
                        _state.ApplyStatusResult(status);
                        _state.ApplyVoiceStatusResult(voiceStatus);
                        _viewModel?.SyncAllProperties();
                    });
                }
                catch (OperationCanceledException)
                {
                    // Cancelled cleanly.
                }
                catch (Exception ex)
                {
                    _logger?.Debug("Oyun içi danışman durum sorgusu başarısız: " + ex.Message);
                }
                finally
                {
                    cts.Dispose();
                }
            });
        }

        private void HandleSendRequested()
        {
            if (!_state.TryBeginAsk(out var question, out var useCampaignContext, out _))
            {
                _viewModel?.SyncAllProperties();
                return;
            }

            _viewModel?.SyncAllProperties();

            CancelActiveRequest();
            var cts = new CancellationTokenSource();
            _activeRequestCts = cts;
            var token = cts.Token;

            Task.Run(async () =>
            {
                try
                {
                    var result = await _client.AskAsync(question, useCampaignContext, token).ConfigureAwait(false);
                    EnqueueMainThread(() =>
                    {
                        if (!ReferenceEquals(_activeRequestCts, cts))
                        {
                            return;
                        }

                        ClearActiveRequestReference(cts);
                        _state.ApplyAskResult(question, result);
                        _viewModel?.SyncAllProperties();
                    });
                }
                catch (OperationCanceledException)
                {
                    EnqueueMainThread(() =>
                    {
                        if (ReferenceEquals(_activeRequestCts, cts))
                        {
                            ClearActiveRequestReference(cts);
                        }

                        _state.MarkCancelled();
                        _viewModel?.SyncAllProperties();
                    });
                }
                catch (Exception ex)
                {
                    _logger?.Error("Oyun içi danışman isteği sırasında beklenmeyen hata.", ex);
                    EnqueueMainThread(() =>
                    {
                        if (ReferenceEquals(_activeRequestCts, cts))
                        {
                            ClearActiveRequestReference(cts);
                        }

                        _state.ApplyAskResult(
                            question,
                            new CompanionAdvisorAskResult(
                                false,
                                string.Empty,
                                "Beklenmeyen bir hata oluştu: " + ex.Message,
                                string.Empty,
                                "Warning",
                                0,
                                CompanionAdvisorClient.DefaultPrivacyNoticeTr));
                        _viewModel?.SyncAllProperties();
                    });
                }
            });
        }

        private void HandleCancelRequested()
        {
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            CancelActiveRequest();
            _state.MarkCancelled();
            _viewModel?.SyncAllProperties();
        }

        private void HandleClearHistoryRequested()
        {
            if (_state.IsBusy)
            {
                return;
            }

            Task.Run(async () =>
            {
                var cleared = false;
                try
                {
                    cleared = await _client.ClearHistoryAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    cleared = false;
                }

                EnqueueMainThread(() =>
                {
                    _state.MarkHistoryCleared(cleared);
                    _viewModel?.SyncAllProperties();
                });
            });
        }

        private void CancelActiveRequest()
        {
            var cts = Interlocked.Exchange(ref _activeRequestCts, null);
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }

        private void ClearActiveRequestReference(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_activeRequestCts, cts))
            {
                _activeRequestCts = null;
            }

            try { cts.Dispose(); } catch { }
        }

        private void EnqueueMainThread(Action action)
        {
            if (_disposed || action == null)
            {
                return;
            }

            lock (_queueLock)
            {
                _mainThreadQueue.Enqueue(action);
            }
        }

        private void DrainMainThreadQueue()
        {
            while (true)
            {
                Action next = null;
                lock (_queueLock)
                {
                    if (_mainThreadQueue.Count > 0)
                    {
                        next = _mainThreadQueue.Dequeue();
                    }
                }

                if (next == null)
                {
                    return;
                }

                try
                {
                    next();
                }
                catch (Exception ex)
                {
                    _logger?.Error("Oyun içi arayüz ana iş parçacığı güncellemesi başarısız.", ex);
                }
            }
        }

        private bool IsToggleShortcutPressed()
        {
            if (!Input.IsKeyPressed(_toggleKey))
            {
                return false;
            }

            var altDown = Input.IsKeyDown(InputKey.LeftAlt) || Input.IsKeyDown(InputKey.RightAlt);
            var ctrlDown = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            var shiftDown = Input.IsKeyDown(InputKey.LeftShift) || Input.IsKeyDown(InputKey.RightShift);

            return altDown == _config.RequireAlt &&
                   ctrlDown == _config.RequireControl &&
                   shiftDown == _config.RequireShift;
        }

        private bool ArePushToTalkModifiersMatching()
        {
            var altDown = Input.IsKeyDown(InputKey.LeftAlt) || Input.IsKeyDown(InputKey.RightAlt);
            var ctrlDown = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            var shiftDown = Input.IsKeyDown(InputKey.LeftShift) || Input.IsKeyDown(InputKey.RightShift);

            return altDown == _config.PushToTalkRequireAlt &&
                   ctrlDown == _config.PushToTalkRequireControl &&
                   shiftDown == _config.PushToTalkRequireShift;
        }

        private static bool IsAnotherLayerFocusedOnInput()
        {
            var focused = ScreenManager.FocusedLayer;
            return focused != null && focused.IsFocusedOnInput();
        }

        private static InputKey ResolveInputKey(string keyName, InputKey fallback)
        {
            if (!string.IsNullOrWhiteSpace(keyName) &&
                Enum.TryParse<InputKey>(keyName, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            return fallback;
        }
    }
}
