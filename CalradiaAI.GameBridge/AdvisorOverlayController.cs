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
    /// hotkey toggle (F10), native push-to-talk trigger (F8), upper-right microphone HUD,
    /// dedicated native Settings screen, focus/input-restriction handoff, main-thread UI marshaling,
    /// and non-blocking companion backend requests.
    /// Read-only: never mutates campaign state, save data, or game time control.
    /// </summary>
    internal sealed class AdvisorOverlayController : IDisposable
    {
        private const string LayerName = "CalradiaAIAdvisorOverlay";
        private const string MovieName = "CalradiaAIAdvisorOverlay";
        private const int LayerLocalOrder = 4000;

        private const string SettingsLayerName = "CalradiaAISettingsOverlay";
        private const string SettingsMovieName = "CalradiaAISettingsOverlay";
        private const int SettingsLayerLocalOrder = 4100;

        private const int VoiceStatusPollIntervalMs = 200;

        private readonly ICompanionAdvisorClient _client;
        private readonly GameBridgeLogger _logger;
        private readonly AdvisorOverlayStateMachine _state;
        private readonly VoiceHudController _voiceHud;
        private readonly object _queueLock = new object();
        private readonly Queue<Action> _mainThreadQueue = new Queue<Action>();

        private AdvisorOverlayConfig _config;
        private InputKey _toggleKey;
        private InputKey _pushToTalkKey;
        private PushToTalkStateMachine _ptt;

        private ScreenBase _attachedScreen;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movieIdentifier;
        private AdvisorOverlayViewModel _viewModel;

        private ScreenBase _settingsAttachedScreen;
        private GauntletLayer _settingsLayer;
        private GauntletMovieIdentifier _settingsMovieIdentifier;
        private AdvisorSettingsViewModel _settingsViewModel;

        private CompanionVoiceStatusResult _latestVoiceStatus;
        private CancellationTokenSource _activeRequestCts;
        private CancellationTokenSource _voicePollCts;
        private string _activeVoiceSessionId;
        private bool _voiceStartInFlight;
        private bool _voiceStopPending;
        private bool _voiceCancelPending;
        private DateTimeOffset _lastBlockedPttNoticeUtc;
        private bool _disposed;

        public bool IsOpen => _layer != null;
        public bool IsSettingsOpen => _settingsLayer != null;
        public AdvisorOverlayConfig CurrentConfig => _config;

        public AdvisorOverlayController(
            AdvisorOverlayConfig config,
            ICompanionAdvisorClient client,
            GameBridgeLogger logger)
        {
            _config = config ?? new AdvisorOverlayConfig();
            _client = client ?? new CompanionAdvisorClient();
            _logger = logger;
            _state = new AdvisorOverlayStateMachine(_config);
            _voiceHud = new VoiceHudController(logger);
            _toggleKey = ResolveInputKey(_config.ToggleKeyName, InputKey.F10);
            _pushToTalkKey = ResolveInputKey(_config.PushToTalkKeyName, InputKey.F8);
            _ptt = new PushToTalkStateMachine(_config.MaxRecordingSeconds);
            _activeVoiceSessionId = string.Empty;
        }

        public string[] GetCachedMicrophoneNames()
        {
            var latest = _latestVoiceStatus;
            return latest != null && latest.AvailableMicrophoneNames != null
                ? latest.AvailableMicrophoneNames
                : Array.Empty<string>();
        }

        public void SyncInitialTechnicalConfigToCompanion()
        {
            if (_disposed)
            {
                return;
            }

            var snapshot = _config;
            Task.Run(async () =>
            {
                try
                {
                    if (snapshot.HasTechnicalOverrides || snapshot.MaxRecordingSeconds != AdvisorOverlayConfig.DefaultMaxRecordingSeconds)
                    {
                        await _client.ApplyVoiceConfigAsync(snapshot, resetPathsToDefaults: false, CancellationToken.None)
                            .ConfigureAwait(false);
                    }

                    var voiceStatus = await _client.GetVoiceStatusAsync(CancellationToken.None).ConfigureAwait(false);
                    EnqueueMainThread(() =>
                    {
                        _latestVoiceStatus = voiceStatus;
                        _state.ApplyVoiceStatusResult(voiceStatus);
                        _viewModel?.SyncAllProperties();
                    });
                }
                catch
                {
                }
            });
        }

        public void ApplyUpdatedConfig(AdvisorOverlayConfig updatedConfig, bool resetPathsToDefaults)
        {
            if (_disposed || updatedConfig == null)
            {
                return;
            }

            _config = updatedConfig;
            _config.SaveAtomic(logWarning: msg => _logger?.Warn(msg));

            _toggleKey = ResolveInputKey(_config.ToggleKeyName, InputKey.F10);
            _pushToTalkKey = ResolveInputKey(_config.PushToTalkKeyName, InputKey.F8);

            // Never interrupt or reset an active recording mid-session; update PTT duration when idle.
            if (!_ptt.IsRecording && !_state.IsVoiceBusy)
            {
                _ptt = new PushToTalkStateMachine(_config.MaxRecordingSeconds);
            }

            _state.ApplyConfigUpdate(_config);
            _viewModel?.SyncAllProperties();

            _logger?.Info("Ayarlar güncellendi: PTT=" + _config.FormatPushToTalkShortcutLabel() +
                          " | SesEtkin=" + _config.VoiceEnabled +
                          " | Piper=" + _config.VoiceOutputEnabled +
                          " | AzamiSüre=" + _config.MaxRecordingSeconds + "s");

            var cfgSnapshot = _config;
            Task.Run(async () =>
            {
                var applyRes = await _client.ApplyVoiceConfigAsync(cfgSnapshot, resetPathsToDefaults, CancellationToken.None)
                    .ConfigureAwait(false);
                var freshStatus = await _client.GetVoiceStatusAsync(CancellationToken.None).ConfigureAwait(false);

                EnqueueMainThread(() =>
                {
                    _latestVoiceStatus = freshStatus;
                    _state.ApplyVoiceStatusResult(freshStatus);
                    _viewModel?.SyncAllProperties();

                    if (_settingsViewModel != null)
                    {
                        _settingsViewModel.PopulateVoiceDiagnostics(freshStatus);
                        _settingsViewModel.SetFeedback(applyRes.BackendReachable
                            ? applyRes.MessageTr
                            : "Ayarlar yerel dosyaya kaydedildi (CalradiaAI.Web çevrimdışı).");
                    }
                });
            });
        }

        public void TriggerMicrophoneTestFromExternalUi()
        {
            HandleTestMicrophoneRequested();
        }

        public void TriggerDependencyRefreshFromExternalUi()
        {
            HandleRefreshStatusRequested();
        }

        public void OnMainThreadTick(bool hasActiveCampaign)
        {
            if (_disposed)
            {
                return;
            }

            DrainMainThreadQueue();

            var utcNow = DateTimeOffset.UtcNow;
            var campaignActive = hasActiveCampaign && Campaign.Current != null;
            _voiceHud.OnMainThreadTick(campaignActive, utcNow);

            if (IsSettingsOpen)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!campaignActive || currentTop == null || !ReferenceEquals(currentTop, _settingsAttachedScreen))
                {
                    CloseSettingsOverlay();
                    CloseOverlay("Ekran veya kampanya değiştiği için kapatıldı.");
                    return;
                }

                if (IsKeyPressedOnAnyContext(InputKey.Escape, _settingsLayer))
                {
                    CloseSettingsOverlay();
                }

                return;
            }

            if (IsOpen)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!campaignActive || currentTop == null || !ReferenceEquals(currentTop, _attachedScreen))
                {
                    CloseOverlay("Ekran veya kampanya değiştiği için kapatıldı.");
                    return;
                }

                if (IsKeyPressedOnAnyContext(InputKey.Escape, _layer))
                {
                    CloseOverlay("ESC ile kapatıldı.");
                    return;
                }

                // Allow closing with the configured toggle key only when not actively typing inside EditableTextWidget.
                if (IsToggleShortcutPressed(_layer) && (_layer == null || !_layer.IsFocusedOnInput()))
                {
                    CloseOverlay("Kısayol ile kapatıldı.");
                    return;
                }

                EvaluatePushToTalkTick(allowStart: !_state.IsBusy, forceCancel: false, activeLayer: _layer, utcNow: utcNow);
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

            if (IsToggleShortcutPressed(null) && !IsAnotherLayerFocusedOnInput())
            {
                OpenOverlay();
                return;
            }

            EvaluatePushToTalkTick(
                allowStart: !_state.IsBusy && !IsAnotherLayerFocusedOnInput(),
                forceCancel: false,
                activeLayer: null,
                utcNow: utcNow);
        }

        public void OnCampaignEnded()
        {
            CloseSettingsOverlay();
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            _voiceHud.Hide();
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
            CloseSettingsOverlay();
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: true);
            _voiceHud.Dispose();
            CloseOverlay("Modül kapatılıyor.");
            CancelActiveRequest();
        }

        private void EvaluatePushToTalkTick(bool allowStart, bool forceCancel, GauntletLayer activeLayer, DateTimeOffset utcNow)
        {
            // Inspect BOTH global TaleWorlds.InputSystem.Input (including immediate hardware state)
            // AND the focused GauntletLayer's InputContext so F8 works reliably whether the overlay is open or closed.
            var isKeyDown = Input.IsKeyDown(_pushToTalkKey) ||
                            Input.IsKeyDownImmediate(_pushToTalkKey) ||
                            (activeLayer != null && activeLayer.Input.IsKeyDown(_pushToTalkKey));
            var isKeyPressed = Input.IsKeyPressed(_pushToTalkKey) ||
                               (activeLayer != null && activeLayer.Input.IsKeyPressed(_pushToTalkKey));
            var isKeyReleased = Input.IsKeyReleased(_pushToTalkKey) ||
                                (activeLayer != null && activeLayer.Input.IsKeyReleased(_pushToTalkKey));
            var modifiersMatch = ArePushToTalkModifiersMatching(activeLayer);

            // Rate-limited feedback when the player presses F8 while voice is disabled or busy so keys are never silently ignored.
            if (isKeyPressed && !_ptt.IsRecording)
            {
                if (!_config.VoiceEnabled)
                {
                    EmitRateLimitedBlockedNotice(
                        "Sesli etkileşim Ayarlar'dan kapatılmış.",
                        "F8 basıldı ancak VoiceEnabled=false nedeniyle reddedildi.",
                        utcNow);
                    return;
                }

                if (!modifiersMatch)
                {
                    EmitRateLimitedBlockedNotice(
                        "Bas-konuş kısayolu: " + _config.FormatPushToTalkShortcutLabel(),
                        "F8 basıldı ancak değiştirici tuşlar eşleşmedi (beklenen: " + _config.FormatPushToTalkShortcutLabel() + ").",
                        utcNow);
                    return;
                }

                if (!allowStart && _state.IsBusy)
                {
                    EmitRateLimitedBlockedNotice(
                        "Önceki istek sürüyor; iptal etmek için ESC'ye bas.",
                        "F8 basıldı ancak önceki ses/danışman işlemi henüz tamamlanmadı.",
                        utcNow);
                    return;
                }
            }

            var action = _ptt.EvaluateTick(
                isKeyDown: isKeyDown,
                isKeyPressed: isKeyPressed,
                isKeyReleased: isKeyReleased,
                modifiersMatch: modifiersMatch,
                allowStart: allowStart && _config.VoiceEnabled,
                forceCancel: forceCancel,
                utcNow: utcNow);

            switch (action)
            {
                case PushToTalkAction.StartRecording:
                    BeginPushToTalkRecording(utcNow);
                    break;
                case PushToTalkAction.StopRecording:
                    StopPushToTalkRecording(utcNow);
                    break;
                case PushToTalkAction.Cancel:
                    CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
                    break;
            }
        }

        private void EmitRateLimitedBlockedNotice(string userMessageTr, string logDetail, DateTimeOffset utcNow)
        {
            if ((utcNow - _lastBlockedPttNoticeUtc) < TimeSpan.FromSeconds(2))
            {
                return;
            }

            _lastBlockedPttNoticeUtc = utcNow;
            _logger?.Debug("PTT engellendi: " + logDetail);
            _voiceHud.ShowError(userMessageTr, utcNow);
            if (!IsOpen)
            {
                TryDisplayBannerlordToast(userMessageTr, isError: true);
            }
        }

        private void BeginPushToTalkRecording(DateTimeOffset utcNow)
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
            _logger?.Debug("PTT algılandı: bas-konuş kaydı başlatılıyor (" + _config.FormatPushToTalkShortcutLabel() +
                           ", overlayAçık=" + IsOpen + ", bağlam=" + useCampaignContext + ", piper=" + speakAnswer + ").");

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
                    var now = DateTimeOffset.UtcNow;

                    if (_voiceCancelPending || _disposed)
                    {
                        _voiceCancelPending = false;
                        _voiceStopPending = false;
                        _ptt.Reset();
                        _voiceHud.Hide();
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
                        var err = !startResult.BackendReachable
                            ? "Web bağlantısı yok"
                            : (string.IsNullOrWhiteSpace(startResult.ErrorMessageTr)
                                ? startResult.StatusLabelTr
                                : startResult.ErrorMessageTr);

                        _logger?.Warn("PTT kayıt isteği reddedildi: " + err);
                        _voiceHud.ShowError(err, now);
                        if (!IsOpen)
                        {
                            TryDisplayBannerlordToast("CalradiaAI: " + err, isError: true);
                        }
                        return;
                    }

                    _activeVoiceSessionId = startResult.SessionId ?? string.Empty;
                    _logger?.Debug("PTT kayıt kabul edildi. SessionId=" + _activeVoiceSessionId);

                    // Show active upper-right microphone HUD ONLY after backend confirms recording started!
                    _voiceHud.ShowRecordingStarted(now);
                    StartVoiceStatusPolling();

                    if (_voiceStopPending)
                    {
                        _voiceStopPending = false;
                        SendStopToBackend(_activeVoiceSessionId);
                    }
                });
            });
        }

        private void StopPushToTalkRecording(DateTimeOffset utcNow)
        {
            _logger?.Debug("PTT tuşu bırakıldı; kayıt durduruluyor. SessionId=" + _activeVoiceSessionId);
            _state.MarkVoiceStopping();
            _viewModel?.SyncAllProperties();
            _voiceHud.ShowProcessing("Kayıt durduruluyor", utcNow);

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
                        _voiceHud.ShowError("Web bağlantısı yok", DateTimeOffset.UtcNow);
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

                            _latestVoiceStatus = status;
                            _state.ApplyVoiceStatusResult(status);
                            if (!status.IsRecording)
                            {
                                _ptt.NotifyRecordingRejectedOrEnded();
                            }

                            var now = DateTimeOffset.UtcNow;
                            if (!status.BackendReachable)
                            {
                                _voiceHud.ShowError("Web bağlantısı yok", now);
                            }
                            else if (status.IsRecording)
                            {
                                if (!_voiceHud.State.IsRecordingActive)
                                {
                                    _voiceHud.ShowRecordingStarted(now);
                                }
                            }
                            else if (string.Equals(status.State, "Error", StringComparison.OrdinalIgnoreCase))
                            {
                                var err = string.IsNullOrWhiteSpace(status.ErrorMessageTr)
                                    ? status.StatusLabelTr
                                    : status.ErrorMessageTr;
                                _logger?.Warn("Sesli işlem hata ile sonlandı: " + err);
                                _voiceHud.ShowError(err, now);
                                if (!IsOpen)
                                {
                                    TryDisplayBannerlordToast("CalradiaAI: " + err, isError: true);
                                }
                            }
                            else if (string.Equals(status.State, "Cancelled", StringComparison.OrdinalIgnoreCase))
                            {
                                _voiceHud.Hide();
                            }
                            else if (status.IsBusy)
                            {
                                // Recording phase finished; hide the recording-specific HUD once overlay displays progress,
                                // or show a brief processing pill if overlay is closed.
                                if (IsOpen)
                                {
                                    _voiceHud.Hide();
                                }
                                else if (string.Equals(status.State, "Transcribing", StringComparison.OrdinalIgnoreCase))
                                {
                                    _voiceHud.ShowProcessing("Dönüştürülüyor", now);
                                }
                                else
                                {
                                    _voiceHud.Hide();
                                }
                            }
                            else
                            {
                                _voiceHud.Hide();
                                _logger?.Debug("Sesli işlem tamamlandı (Hazır).");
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
            _voiceHud.Hide();
            StopVoiceStatusPolling();
            _voiceStopPending = false;
            if (_voiceStartInFlight)
            {
                _voiceCancelPending = true;
            }

            _activeVoiceSessionId = string.Empty;

            if (hadVoiceActivity)
            {
                _logger?.Debug("Etkin ses oturumu iptal edildi.");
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
                    onClearHistory: HandleClearHistoryRequested,
                    onOpenSettings: OpenSettingsOverlay);

                _layer = new GauntletLayer(LayerName, LayerLocalOrder, false);
                _movieIdentifier = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.IsFocusLayer = true;

                _attachedScreen = topScreen;
                _attachedScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);

                _viewModel.SyncAllProperties();
                _logger?.Info("Yerel oyun içi danışman arayüzü açıldı (" + _config.FormatShortcutLabel() + ").");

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
            CloseSettingsOverlay();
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

            try { ScreenManager.TryLoseFocus(layer); } catch { }
            try
            {
                layer.InputRestrictions.ResetInputRestrictions();
                layer.IsFocusLayer = false;
            }
            catch { }
            try { if (movie != null) layer.ReleaseMovie(movie); } catch { }
            try { if (screen != null && screen.HasLayer(layer)) screen.RemoveLayer(layer); } catch { }
            try { vm?.OnFinalize(); } catch { }

            _logger?.Debug("Oyun içi danışman arayüzü kapatıldı: " + reason);
        }

        private void OpenSettingsOverlay()
        {
            if (IsSettingsOpen || _disposed || _state.IsBusy)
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
                _settingsViewModel = new AdvisorSettingsViewModel(
                    _config,
                    _latestVoiceStatus,
                    onSave: (updated, resetPaths) => ApplyUpdatedConfig(updated, resetPaths),
                    onClose: CloseSettingsOverlay,
                    onTestMic: HandleTestMicrophoneRequested,
                    onRefreshDependencies: HandleRefreshStatusRequested);

                _settingsLayer = new GauntletLayer(SettingsLayerName, SettingsLayerLocalOrder, false);
                _settingsMovieIdentifier = _settingsLayer.LoadMovie(SettingsMovieName, _settingsViewModel);
                _settingsLayer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _settingsLayer.IsFocusLayer = true;

                _settingsAttachedScreen = topScreen;
                _settingsAttachedScreen.AddLayer(_settingsLayer);
                ScreenManager.TrySetFocus(_settingsLayer);
                _settingsViewModel.SyncAllProperties();

                HandleRefreshStatusRequested();
            }
            catch (Exception ex)
            {
                _logger?.Error("Ayarlar ekranı açılamadı.", ex);
                CloseSettingsOverlay();
            }
        }

        private void CloseSettingsOverlay()
        {
            var layer = _settingsLayer;
            var screen = _settingsAttachedScreen;
            var movie = _settingsMovieIdentifier;
            var vm = _settingsViewModel;

            _settingsLayer = null;
            _settingsAttachedScreen = null;
            _settingsMovieIdentifier = null;
            _settingsViewModel = null;

            if (layer == null)
            {
                return;
            }

            try { ScreenManager.TryLoseFocus(layer); } catch { }
            try
            {
                layer.InputRestrictions.ResetInputRestrictions();
                layer.IsFocusLayer = false;
            }
            catch { }
            try { if (movie != null) layer.ReleaseMovie(movie); } catch { }
            try { if (screen != null && screen.HasLayer(layer)) screen.RemoveLayer(layer); } catch { }
            try { vm?.OnFinalize(); } catch { }

            if (_layer != null)
            {
                try { ScreenManager.TrySetFocus(_layer); } catch { }
            }
        }

        private void HandleTestMicrophoneRequested()
        {
            if (_disposed)
            {
                return;
            }

            Task.Run(async () =>
            {
                var result = await _client.TestMicrophoneAsync(CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    if (_settingsViewModel != null)
                    {
                        _settingsViewModel.SetMicTestState(isTesting: false, messageTr: result.MessageTr);
                    }
                    else
                    {
                        TryDisplayBannerlordToast("CalradiaAI: " + result.MessageTr, isError: !result.Succeeded);
                    }
                });
            });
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
                        _latestVoiceStatus = voiceStatus;
                        _state.ApplyStatusResult(status);
                        _state.ApplyVoiceStatusResult(voiceStatus);
                        _viewModel?.SyncAllProperties();

                        if (_settingsViewModel != null)
                        {
                            _settingsViewModel.PopulateVoiceDiagnostics(voiceStatus);
                            _settingsViewModel.SetFeedback(voiceStatus.BackendReachable
                                ? "Bağımlılık denetimi tamamlandı."
                                : "CalradiaAI.Web (127.0.0.1:5187) çevrimdışı.");
                        }
                    });
                }
                catch (OperationCanceledException)
                {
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

        private bool IsToggleShortcutPressed(GauntletLayer activeLayer)
        {
            if (!IsKeyPressedOnAnyContext(_toggleKey, activeLayer))
            {
                return false;
            }

            var altDown = IsModifierDown(InputKey.LeftAlt, InputKey.RightAlt, activeLayer);
            var ctrlDown = IsModifierDown(InputKey.LeftControl, InputKey.RightControl, activeLayer);
            var shiftDown = IsModifierDown(InputKey.LeftShift, InputKey.RightShift, activeLayer);

            return altDown == _config.RequireAlt &&
                   ctrlDown == _config.RequireControl &&
                   shiftDown == _config.RequireShift;
        }

        private bool ArePushToTalkModifiersMatching(GauntletLayer activeLayer)
        {
            var altDown = IsModifierDown(InputKey.LeftAlt, InputKey.RightAlt, activeLayer);
            var ctrlDown = IsModifierDown(InputKey.LeftControl, InputKey.RightControl, activeLayer);
            var shiftDown = IsModifierDown(InputKey.LeftShift, InputKey.RightShift, activeLayer);

            return altDown == _config.PushToTalkRequireAlt &&
                   ctrlDown == _config.PushToTalkRequireControl &&
                   shiftDown == _config.PushToTalkRequireShift;
        }

        private static bool IsKeyPressedOnAnyContext(InputKey key, GauntletLayer activeLayer)
        {
            return Input.IsKeyPressed(key) || (activeLayer != null && activeLayer.Input.IsKeyPressed(key));
        }

        private static bool IsModifierDown(InputKey left, InputKey right, GauntletLayer activeLayer)
        {
            return Input.IsKeyDown(left) || Input.IsKeyDown(right) ||
                   Input.IsKeyDownImmediate(left) || Input.IsKeyDownImmediate(right) ||
                   (activeLayer != null && (activeLayer.Input.IsKeyDown(left) || activeLayer.Input.IsKeyDown(right)));
        }

        private static void TryDisplayBannerlordToast(string messageTr, bool isError)
        {
            try
            {
                var color = isError
                    ? new Color(0.92f, 0.36f, 0.32f, 1.0f)
                    : new Color(0.88f, 0.76f, 0.45f, 1.0f);
                InformationManager.DisplayMessage(new InformationMessage(messageTr, color));
            }
            catch
            {
            }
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
