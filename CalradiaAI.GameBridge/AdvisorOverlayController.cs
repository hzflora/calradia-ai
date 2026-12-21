using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Manages the native Bannerlord v1.4.8.119303 Gauntlet UI overlay lifecycle,
    /// hotkey toggle (F10), native push-to-talk trigger (F8), upper-right microphone HUD,
    /// unified F10 conversation history synchronization, dedicated native Settings screen,
    /// focus/input-restriction handoff, and non-blocking companion backend requests.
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
        private readonly Action _onRequestImmediateSnapshotRefresh;
        private readonly CompanionProcessManager _companionManager;
        private readonly AdvisorOverlayStateMachine _state;
        private readonly VoiceHudController _voiceHud;
        private readonly FloatingAdvisorButtonController _floatingButton;
        private readonly AdvisorDrawerAnimator _drawerAnimator;
        private readonly PlaybackInterruptCoordinator _playbackInterrupt;
        private readonly ChatScrollCoordinator _scrollCoordinator;
        private readonly object _queueLock = new object();
        private readonly Queue<Action> _mainThreadQueue = new Queue<Action>();

        private ScreenBase _interruptAttachedScreen;
        private SpeechInterruptLayer _interruptLayer;
        private DrawerDimensions _drawerDimensions;
        private float _lastAppliedViewportWidth;
        private float _lastAppliedViewportHeight;
        private bool _lastAppliedPrivacyExpanded;
        private bool _lastAppliedVoiceConfirmationVisible;
        private string _pendingCloseReason;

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

        private CompanionAdvisorStatusResult _latestAdvisorStatus;
        private CompanionVoiceStatusResult _latestVoiceStatus;
        private CancellationTokenSource _activeRequestCts;
        private CancellationTokenSource _voicePollCts;
        private string _activeVoiceSessionId;
        private string _lastCompletedVoiceToastSessionId;
        private string _lastConfirmationToastSessionId;
        private long _lastRequestedHistoryVersion;
        private bool _voiceStartInFlight;
        private bool _voiceStopPending;
        private bool _voiceCancelPending;
        private DateTimeOffset _lastBlockedPttNoticeUtc;
        private bool _disposed;

        public bool IsOpen => _drawerAnimator.IsOpenOrOpening && _layer != null;
        public bool IsLayerAttached => _layer != null;
        public bool IsSettingsOpen => _settingsLayer != null;
        public AdvisorOverlayConfig CurrentConfig => _config;

        public AdvisorOverlayController(
            AdvisorOverlayConfig config,
            ICompanionAdvisorClient client,
            GameBridgeLogger logger,
            Action onRequestImmediateSnapshotRefresh = null,
            CompanionProcessManager companionManager = null)
        {
            _config = config ?? new AdvisorOverlayConfig();
            _client = client ?? new CompanionAdvisorClient();
            _logger = logger;
            _onRequestImmediateSnapshotRefresh = onRequestImmediateSnapshotRefresh;
            _companionManager = companionManager;
            _state = new AdvisorOverlayStateMachine(_config);
            _voiceHud = new VoiceHudController(logger);
            _drawerAnimator = new AdvisorDrawerAnimator();
            _floatingButton = new FloatingAdvisorButtonController(HandleFloatingButtonClicked, logger);
            _playbackInterrupt = new PlaybackInterruptCoordinator();
            _scrollCoordinator = new ChatScrollCoordinator();
            _drawerDimensions = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f);
            _pendingCloseReason = string.Empty;
            _toggleKey = ResolveInputKey(_config.ToggleKeyName, InputKey.F10);
            _pushToTalkKey = ResolveInputKey(_config.PushToTalkKeyName, InputKey.F8);
            _ptt = new PushToTalkStateMachine(_config.MaxRecordingSeconds);
            _activeVoiceSessionId = string.Empty;
            _lastCompletedVoiceToastSessionId = string.Empty;
            _lastConfirmationToastSessionId = string.Empty;
            _lastRequestedHistoryVersion = -1;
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
                    await _client.ApplyAdvisorConfigAsync(snapshot.AdvisorRoutingMode, CancellationToken.None)
                        .ConfigureAwait(false);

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

            // Skip redundant MCMv5 initialization/open setter callbacks when values did not actually change.
            if (!resetPathsToDefaults && _config.ValuesEqual(updatedConfig))
            {
                return;
            }

            _config = updatedConfig;
            _config.SaveAtomic(logWarning: msg => _logger?.Warn(msg));

            _toggleKey = ResolveInputKey(_config.ToggleKeyName, InputKey.F10);
            _pushToTalkKey = ResolveInputKey(_config.PushToTalkKeyName, InputKey.F8);

            if (!_ptt.IsRecording && !_state.IsVoiceBusy)
            {
                _ptt = new PushToTalkStateMachine(_config.MaxRecordingSeconds);
            }

            _state.ApplyConfigUpdate(_config);
            _viewModel?.SyncAllProperties();

            _logger?.Info("Ayarlar güncellendi: Mod=" + _config.AdvisorRoutingMode +
                          " | PTT=" + _config.FormatPushToTalkShortcutLabel() +
                          " | SesEtkin=" + _config.VoiceEnabled +
                          " | Piper=" + _config.VoiceOutputEnabled +
                          " | AzamiSüre=" + _config.MaxRecordingSeconds + "s");

            var cfgSnapshot = _config;
            Task.Run(async () =>
            {
                await _client.ApplyAdvisorConfigAsync(cfgSnapshot.AdvisorRoutingMode, CancellationToken.None)
                    .ConfigureAwait(false);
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

        public void OnMainThreadTick(bool hasActiveCampaign, float deltaTimeSeconds = 0.016f)
        {
            if (_disposed)
            {
                return;
            }

            DrainMainThreadQueue();

            var utcNow = DateTimeOffset.UtcNow;
            var campaignActive = hasActiveCampaign && Campaign.Current != null;
            var topScreen = ScreenManager.TopScreen;
            var isInMission = topScreen != null &&
                              topScreen.GetType().Name.IndexOf("Mission", StringComparison.OrdinalIgnoreCase) >= 0;

            _voiceHud.OnMainThreadTick(campaignActive, utcNow);
            _floatingButton.OnMainThreadTick(
                hasActiveCampaign: campaignActive,
                isInMission: isInMission,
                isSettingsOpen: IsSettingsOpen,
                isAdvisorOpen: _drawerAnimator.IsOpenOrOpening,
                isBusy: _state.IsBusy,
                shortcutLabel: _config.FormatShortcutLabel());
            SyncSpeechInterruptLayer(campaignActive);

            if (IsSettingsOpen)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!campaignActive || currentTop == null || !ReferenceEquals(currentTop, _settingsAttachedScreen))
                {
                    CloseSettingsOverlay();
                    CloseOverlayImmediate("Ekran veya kampanya değiştiği için kapatıldı.", cancelActiveVoice: !campaignActive);
                    return;
                }

                var settingsEsc = InputPriorityResolver.ResolveEscape(
                    escapePressed: IsKeyPressedOnAnyContext(InputKey.Escape, _settingsLayer),
                    isPiperSpeaking: _state.IsVoiceSpeaking,
                    isSettingsOpen: true,
                    drawerPhase: _drawerAnimator.Phase,
                    isRecording: _ptt.IsRecording);

                if (settingsEsc == EscapePriorityAction.StopPiperPlaybackAndConsume)
                {
                    ExecutePlaybackStop("ESC");
                }
                else if (settingsEsc == EscapePriorityAction.CloseSettingsAndConsume)
                {
                    CloseSettingsOverlay();
                }

                return;
            }

            // While drawer layer is attached (Opening, Open, or Closing animation in flight):
            if (_layer != null)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!campaignActive || currentTop == null || !ReferenceEquals(currentTop, _attachedScreen))
                {
                    CloseOverlayImmediate("Ekran veya kampanya değiştiği için kapatıldı.", cancelActiveVoice: !campaignActive);
                    return;
                }

                StepDrawerAnimation(deltaTimeSeconds);
                if (_layer == null)
                {
                    // Closing animation just completed and detached cleanly on this frame.
                    return;
                }

                // If currently in Closing animation, allow reopening seamlessly via F10/floating button without blocking!
                if (_drawerAnimator.Phase == AdvisorDrawerPhase.Closing)
                {
                    if (TryHandleActiveSpeechInterruption(_layer, utcNow))
                    {
                        return;
                    }

                    var reopenAction = InputPriorityResolver.ResolveShortcutToggle(
                        togglePressed: IsToggleShortcutPressed(_layer),
                        isSettingsOpen: false,
                        drawerPhase: _drawerAnimator.Phase,
                        isOtherNonAdvisorInputFocused: false);
                    if (reopenAction == TogglePriorityAction.OpenOrReverseAdvisor)
                    {
                        OpenOverlay();
                    }

                    return;
                }

                // Active Opening or Open drawer: enforce deterministic F8 / ESC / F10 priority!
                if (TryHandleActiveSpeechInterruption(_layer, utcNow))
                {
                    return;
                }

                var escAction = InputPriorityResolver.ResolveEscape(
                    escapePressed: IsKeyPressedOnAnyContext(InputKey.Escape, _layer),
                    isPiperSpeaking: _state.IsVoiceSpeaking,
                    isSettingsOpen: false,
                    drawerPhase: _drawerAnimator.Phase,
                    isRecording: _ptt.IsRecording);

                if (escAction == EscapePriorityAction.StopPiperPlaybackAndConsume)
                {
                    ExecutePlaybackStop("ESC");
                    return;
                }

                if (escAction == EscapePriorityAction.CloseAdvisorAnimatedAndConsume)
                {
                    // Closing popup plays smooth exit animation and NEVER cancels background Whisper/Gemma/Piper turns!
                    RequestCloseOverlayAnimated("ESC ile kapatıldı.");
                    return;
                }

                var toggleAction = InputPriorityResolver.ResolveShortcutToggle(
                    togglePressed: IsToggleShortcutPressed(_layer),
                    isSettingsOpen: false,
                    drawerPhase: _drawerAnimator.Phase,
                    isOtherNonAdvisorInputFocused: false);

                if (toggleAction == TogglePriorityAction.CloseAdvisorAnimated)
                {
                    RequestCloseOverlayAnimated("Kısayol ile kapatıldı.");
                    return;
                }

                EvaluatePushToTalkTick(allowStart: !_state.IsBusy, forceCancel: false, activeLayer: _layer, utcNow: utcNow);
                SyncChatScrollPosition();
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

            if (TryHandleActiveSpeechInterruption(null, utcNow))
            {
                return;
            }

            var closedEscAction = InputPriorityResolver.ResolveEscape(
                escapePressed: Input.IsKeyPressed(InputKey.Escape),
                isPiperSpeaking: _state.IsVoiceSpeaking,
                isSettingsOpen: false,
                drawerPhase: AdvisorDrawerPhase.Closed,
                isRecording: _ptt.IsRecording);

            if (closedEscAction == EscapePriorityAction.CancelActiveRecordingAndConsume)
            {
                CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
                return;
            }

            var closedToggle = InputPriorityResolver.ResolveShortcutToggle(
                togglePressed: IsToggleShortcutPressed(null),
                isSettingsOpen: false,
                drawerPhase: AdvisorDrawerPhase.Closed,
                isOtherNonAdvisorInputFocused: IsAnotherLayerFocusedOnInput());

            if (closedToggle == TogglePriorityAction.OpenOrReverseAdvisor)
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
            DetachSpeechInterruptLayer();
            _floatingButton.Detach();
            _playbackInterrupt.Reset();
            CloseSettingsOverlay();
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            _voiceHud.Hide();
            CloseOverlayImmediate("Kampanya oturumu sona erdi.", cancelActiveVoice: true);
            CancelActiveRequest();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DetachSpeechInterruptLayer();
            _floatingButton.Dispose();
            _playbackInterrupt.Reset();
            CloseSettingsOverlay();
            CancelActiveVoice(sendBackendCancel: true, waitBriefly: true);
            _voiceHud.Dispose();
            CloseOverlayImmediate("Modül kapatılıyor.", cancelActiveVoice: true);
            CancelActiveRequest();
        }

        private void HandleFloatingButtonClicked()
        {
            var action = InputPriorityResolver.ResolveFloatingButtonClick(IsSettingsOpen, _drawerAnimator.Phase);
            if (action == TogglePriorityAction.OpenOrReverseAdvisor)
            {
                OpenOverlay();
            }
            else if (action == TogglePriorityAction.CloseAdvisorAnimated)
            {
                RequestCloseOverlayAnimated("Yüzer düğme ile kapatıldı.");
            }
        }

        private void SyncSpeechInterruptLayer(bool campaignActive)
        {
            // Attach our lightweight ESC-consuming ScreenLayer ONLY while Piper playback is active
            // and neither the advisor drawer layer nor Settings is attached (those Gauntlet layers already capture Escape).
            var shouldAttach = campaignActive && _state.IsVoiceSpeaking && _layer == null && !IsSettingsOpen && !_disposed;
            if (!shouldAttach)
            {
                DetachSpeechInterruptLayer();
                return;
            }

            var topScreen = ScreenManager.TopScreen;
            if (topScreen == null)
            {
                DetachSpeechInterruptLayer();
                return;
            }

            if (_interruptLayer != null && ReferenceEquals(_interruptAttachedScreen, topScreen))
            {
                return;
            }

            DetachSpeechInterruptLayer();
            try
            {
                _interruptLayer = new SpeechInterruptLayer(
                    isSpeakingProvider: () => _state.IsVoiceSpeaking && _layer == null && !IsSettingsOpen && !_disposed,
                    onEscapeIntercepted: () =>
                    {
                        var decision = _playbackInterrupt.EvaluateTick(
                            isSpeaking: _state.IsVoiceSpeaking,
                            activeSessionId: _activeVoiceSessionId,
                            f8Pressed: false,
                            f8Down: false,
                            escPressed: true,
                            escDown: true);
                        if (decision == PlaybackInterruptAction.InterruptViaEsc)
                        {
                            ExecutePlaybackStop("ESC");
                        }
                    });
                _interruptAttachedScreen = topScreen;
                _interruptAttachedScreen.AddLayer(_interruptLayer);
            }
            catch (Exception ex)
            {
                _logger?.Debug("ESC ses kesme katmanı eklenemedi: " + ex.Message);
                DetachSpeechInterruptLayer();
            }
        }

        private void DetachSpeechInterruptLayer()
        {
            var layer = _interruptLayer;
            var screen = _interruptAttachedScreen;
            _interruptLayer = null;
            _interruptAttachedScreen = null;

            if (layer == null)
            {
                return;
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
            }
        }

        private bool TryHandleActiveSpeechInterruption(GauntletLayer activeLayer, DateTimeOffset utcNow)
        {
            var f8Pressed = Input.IsKeyPressed(_pushToTalkKey) ||
                            (activeLayer != null && activeLayer.Input.IsKeyPressed(_pushToTalkKey));
            var f8Down = Input.IsKeyDown(_pushToTalkKey) ||
                         Input.IsKeyDownImmediate(_pushToTalkKey) ||
                         (activeLayer != null && activeLayer.Input.IsKeyDown(_pushToTalkKey));
            var escPressed = IsKeyPressedOnAnyContext(InputKey.Escape, activeLayer);
            var escDown = Input.IsKeyDown(InputKey.Escape) ||
                          (activeLayer != null && activeLayer.Input.IsKeyDown(InputKey.Escape));

            var decision = _playbackInterrupt.EvaluateTick(
                isSpeaking: _state.IsVoiceSpeaking,
                activeSessionId: _activeVoiceSessionId,
                f8Pressed: f8Pressed,
                f8Down: f8Down,
                escPressed: escPressed,
                escDown: escDown);

            if (decision == PlaybackInterruptAction.InterruptViaF8)
            {
                // Suppress PTT until F8 is physically released so neither this press nor its release triggers recording!
                _ptt.SuppressUntilKeyRelease();
                ExecutePlaybackStop(_config.FormatPushToTalkShortcutLabel());
                return true;
            }

            if (decision == PlaybackInterruptAction.InterruptViaEsc)
            {
                if (activeLayer == null)
                {
                    // Belt-and-suspenders key clear if ESC arrived on the same frame before layer detachment.
                    Input.ClearKeys();
                }
                ExecutePlaybackStop("ESC");
                return true;
            }

            return false;
        }

        private void ExecutePlaybackStop(string triggerLabel)
        {
            var sessionId = _activeVoiceSessionId;
            _logger?.Info("[Interaction:" + sessionId + "] Seslendirme durduruluyor (Tetikleyici=" + triggerLabel + ").");

            DetachSpeechInterruptLayer();
            StopVoiceStatusPolling();
            _voiceHud.Hide();
            _activeVoiceSessionId = string.Empty;
            _state.MarkPlaybackStopped();
            _viewModel?.SyncAllProperties();

            if (!IsOpen)
            {
                TryDisplayBannerlordToast("Seslendirme durduruldu.", isError: false);
            }

            Task.Run(async () =>
            {
                var res = await _client.StopVoicePlaybackAsync(CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    _playbackInterrupt.NotifyStopCompleted();
                    TriggerHistorySyncIfNewer(res.HistoryVersion);
                    _viewModel?.SyncAllProperties();
                });
            });
        }

        private void EvaluatePushToTalkTick(bool allowStart, bool forceCancel, GauntletLayer activeLayer, DateTimeOffset utcNow)
        {
            var isKeyDown = Input.IsKeyDown(_pushToTalkKey) ||
                            Input.IsKeyDownImmediate(_pushToTalkKey) ||
                            (activeLayer != null && activeLayer.Input.IsKeyDown(_pushToTalkKey));
            var isKeyPressed = Input.IsKeyPressed(_pushToTalkKey) ||
                               (activeLayer != null && activeLayer.Input.IsKeyPressed(_pushToTalkKey));
            var isKeyReleased = Input.IsKeyReleased(_pushToTalkKey) ||
                                (activeLayer != null && activeLayer.Input.IsKeyReleased(_pushToTalkKey));
            var modifiersMatch = ArePushToTalkModifiersMatching(activeLayer);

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
                    TriggerHistorySyncIfNewer(startResult.HistoryVersion);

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
                    _logger?.Info("[Interaction:" + _activeVoiceSessionId + "] PTT kayıt kabul edildi.");

                    _voiceHud.ShowRecordingStarted(now);
                    EnsureVoiceStatusPollingRunning();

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
            _logger?.Info("[Interaction:" + _activeVoiceSessionId + "] PTT tuşu bırakıldı; kayıt durduruluyor.");
            _onRequestImmediateSnapshotRefresh?.Invoke();
            _state.MarkVoiceStopping();
            _viewModel?.SyncAllProperties();
            _voiceHud.ShowProcessing("Kayıt durduruluyor", utcNow, autoExpire: false);

            if (_voiceStartInFlight)
            {
                _voiceStopPending = true;
                return;
            }

            SendStopToBackend(_activeVoiceSessionId);
        }

        private void SendStopToBackend(string sessionId)
        {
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
                        return;
                    }

                    _logger?.Debug("[Interaction:" + sessionId + "] Stop yanıtı alındı: Accepted=" + stopResult.Accepted +
                                   " | State=" + stopResult.State);
                    TriggerHistorySyncIfNewer(stopResult.HistoryVersion);
                    EnsureVoiceStatusPollingRunning();
                });
            });
        }

        private void EnsureVoiceStatusPollingRunning()
        {
            if (_disposed || _voicePollCts != null)
            {
                return;
            }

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

                            var wasVoiceBusy = _state.IsVoiceBusy;
                            _latestVoiceStatus = status;
                            _state.ApplyVoiceStatusResult(status);
                            TriggerHistorySyncIfNewer(status.HistoryVersion);

                            if (!status.IsRecording)
                            {
                                _ptt.NotifyRecordingRejectedOrEnded();
                            }

                            UpdateHudAndNotificationsFromStatus(status, wasVoiceBusy);

                            if (!shouldContinue)
                            {
                                _activeVoiceSessionId = string.Empty;
                                ClearVoicePollReference(pollCts);
                            }

                            UpdateResponsiveDrawerDimensionsIfNeeded();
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
                    EnqueueMainThread(() => ClearVoicePollReference(pollCts));
                }
            });
        }

        private void UpdateHudAndNotificationsFromStatus(CompanionVoiceStatusResult status, bool wasVoiceBusy)
        {
            var now = DateTimeOffset.UtcNow;

            if (!status.BackendReachable)
            {
                _voiceHud.ShowError("Web bağlantısı yok", now);
                return;
            }

            if (status.IsRecording)
            {
                if (!_voiceHud.State.IsRecordingActive)
                {
                    _voiceHud.ShowRecordingStarted(now);
                }
                return;
            }

            if (string.Equals(status.State, "Error", StringComparison.OrdinalIgnoreCase))
            {
                var err = string.IsNullOrWhiteSpace(status.ErrorMessageTr)
                    ? status.StatusLabelTr
                    : status.ErrorMessageTr;
                _logger?.Warn("[Interaction:" + status.SessionId + "] Sesli işlem hata ile sonlandı (" + status.ErrorStage + "): " + err);
                _voiceHud.ShowError(err, now);
                if (!IsOpen)
                {
                    TryDisplayBannerlordToast("CalradiaAI: " + err, isError: true);
                }
                return;
            }

            if (string.Equals(status.State, "Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                _voiceHud.Hide();
                return;
            }

            if (string.Equals(status.State, "AwaitingConfirmation", StringComparison.OrdinalIgnoreCase))
            {
                if (IsOpen)
                {
                    _voiceHud.Hide();
                }
                else
                {
                    _voiceHud.ShowProcessing("Onay bekleniyor (F10)", now, autoExpire: false);
                    if (!string.Equals(_lastConfirmationToastSessionId, status.SessionId, StringComparison.Ordinal))
                    {
                        _lastConfirmationToastSessionId = status.SessionId;
                        var prompt = string.IsNullOrWhiteSpace(status.ConfirmationPromptTr)
                            ? "CalradiaAI: Söylediğini doğrula (F10)."
                            : "CalradiaAI: " + status.ConfirmationPromptTr + " (F10)";
                        TryDisplayBannerlordToast(prompt, isError: false);
                    }
                }
                return;
            }

            if (status.IsBusy)
            {
                // When F10 overlay is open, the overlay itself shows live timeline stages; hide redundant HUD pill.
                if (IsOpen)
                {
                    _voiceHud.Hide();
                    return;
                }

                // When F10 overlay is closed, keep HUD truthfully visible across EVERY stage so the player never thinks it froze!
                if (string.Equals(status.State, "Speaking", StringComparison.OrdinalIgnoreCase))
                {
                    _voiceHud.ShowSpeaking("Yanıt seslendiriliyor", now);
                }
                else if (string.Equals(status.State, "Thinking", StringComparison.OrdinalIgnoreCase))
                {
                    _voiceHud.ShowProcessing("Danışman düşünüyor", now, autoExpire: false);
                }
                else if (string.Equals(status.State, "Transcribing", StringComparison.OrdinalIgnoreCase))
                {
                    _voiceHud.ShowProcessing("Metne dönüştürülüyor", now, autoExpire: false);
                }
                else
                {
                    _voiceHud.ShowProcessing("Kayıt durduruluyor", now, autoExpire: false);
                }
                return;
            }

            // Idle / Completed
            _voiceHud.Hide();
            if (wasVoiceBusy && !string.IsNullOrWhiteSpace(status.Answer) &&
                !string.Equals(_lastCompletedVoiceToastSessionId, status.SessionId, StringComparison.Ordinal))
            {
                _lastCompletedVoiceToastSessionId = status.SessionId;
                _logger?.Info("[Interaction:" + status.SessionId + "] Sesli yanıt GameBridge'e ulaştı (YanıtUzunluğu=" +
                              status.Answer.Length + ", TtsUyarı=" + (string.IsNullOrWhiteSpace(status.TtsWarningTr) ? "-" : status.TtsWarningTr) + ").");

                if (!IsOpen)
                {
                    var toast = string.IsNullOrWhiteSpace(status.TtsWarningTr)
                        ? "CalradiaAI: Yanıt hazır (F10 ile gör)."
                        : "CalradiaAI: Yanıt hazır (" + status.TtsWarningTr + " · F10).";
                    TryDisplayBannerlordToast(toast, isError: !string.IsNullOrWhiteSpace(status.TtsWarningTr));
                }
            }
        }

        private void TriggerHistorySyncIfNewer(long reportedVersion, bool force = false)
        {
            if (_disposed)
            {
                return;
            }

            if (!force && reportedVersion <= _lastRequestedHistoryVersion && reportedVersion <= _state.LastAppliedHistoryVersion)
            {
                return;
            }

            if (reportedVersion > _lastRequestedHistoryVersion)
            {
                _lastRequestedHistoryVersion = reportedVersion;
            }

            Task.Run(async () =>
            {
                try
                {
                    var history = await _client.GetConversationHistoryAsync(CancellationToken.None).ConfigureAwait(false);
                    if (!history.BackendReachable)
                    {
                        return;
                    }

                    EnqueueMainThread(() =>
                    {
                        _state.ApplyConversationHistory(history);
                        if (history.Version > _lastRequestedHistoryVersion)
                        {
                            _lastRequestedHistoryVersion = history.Version;
                        }
                        _scrollCoordinator.NotifyContentChanged(_state.MessagesRevision, forceFollowBottom: false);
                        _viewModel?.SyncAllProperties();
                    });
                }
                catch
                {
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
            var cancelledId = _activeVoiceSessionId;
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
                _logger?.Info("[Interaction:" + cancelledId + "] Etkin ses oturumu iptal edildi.");
                _state.MarkCancelled();
                _viewModel?.SyncAllProperties();
            }

            if (sendBackendCancel && hadVoiceActivity)
            {
                var cancelTask = Task.Run(async () =>
                {
                    var res = await _client.CancelVoiceAsync(CancellationToken.None).ConfigureAwait(false);
                    EnqueueMainThread(() => TriggerHistorySyncIfNewer(res.HistoryVersion));
                });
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
            if (_disposed)
            {
                return;
            }

            var transition = _drawerAnimator.RequestOpen();
            if (transition == DrawerTransitionCommand.None)
            {
                return;
            }

            // Reopening while Closing animation is still running reverses cleanly on the existing layer!
            if (transition == DrawerTransitionCommand.ReverseToOpen && _layer != null)
            {
                try
                {
                    _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                    _layer.IsFocusLayer = true;
                    ScreenManager.TrySetFocus(_layer);
                }
                catch
                {
                }

                if (!_voiceHud.State.IsRecordingActive)
                {
                    _voiceHud.Hide();
                }

                _viewModel?.SyncAllProperties();
                _scrollCoordinator.NotifyContentChanged(_state.MessagesRevision, forceFollowBottom: true);
                ApplyDrawerAnimationFrame(_drawerAnimator.EvaluateCurrentFrame(_drawerDimensions.SlideTravelDistance));
                return;
            }

            var topScreen = ScreenManager.TopScreen;
            if (topScreen == null)
            {
                _drawerAnimator.ForceCloseImmediate();
                return;
            }

            try
            {
                _onRequestImmediateSnapshotRefresh?.Invoke();

                _viewModel = new AdvisorOverlayViewModel(
                    _state,
                    onSend: HandleSendRequested,
                    onCancel: HandleCancelRequested,
                    onClose: () => RequestCloseOverlayAnimated("Kapat düğmesiyle kapatıldı."),
                    onRefreshStatus: HandleRefreshStatusRequested,
                    onClearHistory: HandleClearHistoryRequested,
                    onOpenSettings: OpenSettingsOverlay,
                    onPrivacyDisclosureToggled: () => UpdateResponsiveDrawerDimensionsIfNeeded(force: true),
                    onConfirmVoice: HandleConfirmVoiceRequested,
                    onRejectVoice: HandleRejectVoiceRequested);

                _layer = new GauntletLayer(LayerName, LayerLocalOrder, false);
                _movieIdentifier = _layer.LoadMovie(MovieName, _viewModel);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.IsFocusLayer = true;

                _attachedScreen = topScreen;
                _attachedScreen.AddLayer(_layer);
                ScreenManager.TrySetFocus(_layer);

                // Hide non-recording HUD while overlay is open (overlay displays live status directly).
                if (!_voiceHud.State.IsRecordingActive)
                {
                    _voiceHud.Hide();
                }

                _lastAppliedViewportWidth = 0f;
                _lastAppliedViewportHeight = 0f;
                UpdateResponsiveDrawerDimensionsIfNeeded();
                ApplyDrawerAnimationFrame(_drawerAnimator.EvaluateCurrentFrame(_drawerDimensions.SlideTravelDistance));

                _viewModel.SyncAllProperties();
                _scrollCoordinator.NotifyContentChanged(_state.MessagesRevision, forceFollowBottom: true);
                _logger?.Info("Yerel oyun içi danışman paneli açılıyor (" + _config.FormatShortcutLabel() + ").");

                HandleRefreshStatusRequested();
                TriggerHistorySyncIfNewer(_lastRequestedHistoryVersion + 1, force: true);
            }
            catch (Exception ex)
            {
                _logger?.Error("Oyun içi danışman arayüzü açılamadı.", ex);
                CloseOverlayImmediate("Açılış hatası sonrası temizlik.", cancelActiveVoice: false);
            }
        }

        private void RequestCloseOverlayAnimated(string reason)
        {
            if (_layer == null)
            {
                _drawerAnimator.ForceCloseImmediate();
                return;
            }

            CloseSettingsOverlay();
            if (_ptt.IsRecording)
            {
                CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            }

            var transition = _drawerAnimator.RequestClose();
            if (transition == DrawerTransitionCommand.StartClose)
            {
                _pendingCloseReason = reason ?? "Kapatıldı.";
                // Keep layer attached until the exit animation completes; release keyboard focus smoothly.
                try { ScreenManager.TryLoseFocus(_layer); } catch { }
            }
        }

        private void StepDrawerAnimation(float deltaTimeSeconds)
        {
            if (_layer == null)
            {
                return;
            }

            UpdateResponsiveDrawerDimensionsIfNeeded();
            var frame = _drawerAnimator.Step(deltaTimeSeconds, _drawerDimensions.SlideTravelDistance);
            ApplyDrawerAnimationFrame(frame);

            if (frame.ShouldDetachLayerNow)
            {
                DetachOverlayLayer(_pendingCloseReason, cancelActiveVoice: false);
            }
        }

        private void UpdateResponsiveDrawerDimensionsIfNeeded(bool force = false)
        {
            if (_layer == null || _layer.UIContext == null || _layer.UIContext.Root == null)
            {
                return;
            }

            try
            {
                var root = _layer.UIContext.Root;
                var invScale = _layer.UIContext.InverseScale > 0.01f ? _layer.UIContext.InverseScale : 1f;
                var virtualW = root.SuggestedWidth > 100f ? root.SuggestedWidth : (1920f * invScale > 320f ? 1920f : 1920f);
                var virtualH = root.SuggestedHeight > 100f ? root.SuggestedHeight : 1080f;
                var privacyExpanded = _state.IsPrivacyDisclosureExpanded;
                var voiceConfirmVisible = _state.HasPendingVoiceConfirmation;

                if (!force &&
                    Math.Abs(virtualW - _lastAppliedViewportWidth) < 4f &&
                    Math.Abs(virtualH - _lastAppliedViewportHeight) < 4f &&
                    privacyExpanded == _lastAppliedPrivacyExpanded &&
                    voiceConfirmVisible == _lastAppliedVoiceConfirmationVisible)
                {
                    return;
                }

                _lastAppliedViewportWidth = virtualW;
                _lastAppliedViewportHeight = virtualH;
                _lastAppliedPrivacyExpanded = privacyExpanded;
                _lastAppliedVoiceConfirmationVisible = voiceConfirmVisible;
                _drawerDimensions = AdvisorDrawerAnimator.ComputeResponsiveDimensions(
                    virtualW,
                    virtualH,
                    privacyExpanded,
                    voiceConfirmVisible);

                var drawerPanel = root.FindChild("DrawerPanel", true);
                if (drawerPanel != null)
                {
                    drawerPanel.SuggestedWidth = _drawerDimensions.Width;
                    drawerPanel.SuggestedHeight = _drawerDimensions.Height;
                }

                var timeline = root.FindChild("TimelineContainer", true);
                if (timeline != null)
                {
                    timeline.SuggestedHeight = _drawerDimensions.TimelineHeight;
                }
            }
            catch
            {
            }
        }

        private void ApplyDrawerAnimationFrame(DrawerAnimationFrame frame)
        {
            if (_layer == null || _layer.UIContext == null || _layer.UIContext.Root == null)
            {
                return;
            }

            try
            {
                var root = _layer.UIContext.Root;
                var backdrop = root.FindChild("DrawerBackdrop", true);
                if (backdrop != null)
                {
                    backdrop.AlphaFactor = frame.BackdropAlpha;
                }

                var drawerPanel = root.FindChild("DrawerPanel", true);
                if (drawerPanel != null)
                {
                    drawerPanel.PositionXOffset = frame.SlideOffsetX;
                    drawerPanel.SetGlobalAlphaRecursively(frame.ContentAlpha);
                }
            }
            catch
            {
            }
        }

        private void CloseOverlayImmediate(string reason, bool cancelActiveVoice)
        {
            CloseSettingsOverlay();
            _drawerAnimator.ForceCloseImmediate();
            DetachOverlayLayer(reason, cancelActiveVoice);
        }

        private void DetachOverlayLayer(string reason, bool cancelActiveVoice)
        {
            if (cancelActiveVoice)
            {
                CancelActiveVoice(sendBackendCancel: true, waitBriefly: false);
            }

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

            // If a voice turn is still processing/speaking in the background after closing the popup,
            // make sure the HUD + poller keep the user informed cleanly!
            if (!cancelActiveVoice && _state.IsVoiceBusy)
            {
                EnsureVoiceStatusPollingRunning();
            }

            _logger?.Debug("Oyun içi danışman paneli kapatıldı: " + reason);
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
                    onRefreshDependencies: HandleRefreshStatusRequested,
                    onSaveApiKey: HandleSaveApiKeyRequested,
                    onTestApiKey: HandleTestApiKeyRequested,
                    onDeleteApiKey: HandleDeleteApiKeyRequested);

                if (_latestAdvisorStatus != null)
                {
                    _settingsViewModel.PopulateApiKeyStatus(
                        _latestAdvisorStatus.ApiKeyConfigured,
                        _latestAdvisorStatus.ApiKeySource,
                        _latestAdvisorStatus.BackendReachable);
                }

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

        private void HandleSaveApiKeyRequested(string apiKey)
        {
            if (_disposed)
            {
                return;
            }

            Task.Run(async () =>
            {
                var result = await _client.SaveApiKeyAsync(apiKey, CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    _settingsViewModel?.SetApiKeyActionResult(
                        isBusy: false,
                        isConfigured: result.ApiKeyConfigured,
                        source: result.ApiKeySource,
                        messageTr: result.MessageTr,
                        backendReachable: result.BackendReachable,
                        clearInput: result.Succeeded);

                    if (result.Succeeded)
                    {
                        HandleRefreshStatusRequested();
                    }
                });
            });
        }

        private void HandleTestApiKeyRequested()
        {
            if (_disposed)
            {
                return;
            }

            Task.Run(async () =>
            {
                var result = await _client.TestApiKeyAsync(CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    _settingsViewModel?.SetApiKeyActionResult(
                        isBusy: false,
                        isConfigured: result.ApiKeyConfigured,
                        source: result.ApiKeySource,
                        messageTr: result.MessageTr,
                        backendReachable: result.BackendReachable,
                        clearInput: false);
                });
            });
        }

        private void HandleDeleteApiKeyRequested()
        {
            if (_disposed)
            {
                return;
            }

            Task.Run(async () =>
            {
                var result = await _client.DeleteApiKeyAsync(CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    _settingsViewModel?.SetApiKeyActionResult(
                        isBusy: false,
                        isConfigured: result.ApiKeyConfigured,
                        source: result.ApiKeySource,
                        messageTr: result.MessageTr,
                        backendReachable: result.BackendReachable,
                        clearInput: true);

                    if (result.Succeeded)
                    {
                        HandleRefreshStatusRequested();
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

                    if (!status.BackendReachable && _companionManager != null)
                    {
                        var lifecycle = _companionManager.State;
                        if (lifecycle == CompanionLifecycleState.Starting ||
                            lifecycle == CompanionLifecycleState.Checking ||
                            lifecycle == CompanionLifecycleState.MissingExecutable ||
                            lifecycle == CompanionLifecycleState.PortOccupiedByOtherService ||
                            lifecycle == CompanionLifecycleState.StartFailed)
                        {
                            status = new CompanionAdvisorStatusResult(
                                backendReachable: false,
                                isReady: false,
                                providerName: status.ProviderName,
                                modelName: status.ModelName,
                                statusMessageTr: _companionManager.StatusMessageTr,
                                contextStatusLabelTr: status.ContextStatusLabelTr,
                                contextStatusKind: status.ContextStatusKind,
                                hasActiveCampaign: false,
                                isStale: false,
                                isDemo: false,
                                connectionStatus: "waiting",
                                privacyNoticeTr: status.PrivacyNoticeTr,
                                historyVersion: status.HistoryVersion,
                                apiKeyConfigured: false,
                                apiKeySource: "None");
                        }
                    }

                    EnqueueMainThread(() =>
                    {
                        _latestAdvisorStatus = status;
                        _latestVoiceStatus = voiceStatus;
                        _state.ApplyStatusResult(status);
                        _state.ApplyVoiceStatusResult(voiceStatus);
                        _viewModel?.SyncAllProperties();

                        var maxVer = Math.Max(status.HistoryVersion, voiceStatus.HistoryVersion);
                        TriggerHistorySyncIfNewer(maxVer);

                        if (voiceStatus.BackendReachable && voiceStatus.IsBusy)
                        {
                            EnsureVoiceStatusPollingRunning();
                        }

                        if (_settingsViewModel != null)
                        {
                            _settingsViewModel.PopulateApiKeyStatus(
                                status.ApiKeyConfigured,
                                status.ApiKeySource,
                                status.BackendReachable);
                            _settingsViewModel.PopulateVoiceDiagnostics(voiceStatus);
                            _settingsViewModel.SetFeedback(voiceStatus.BackendReachable
                                ? "Bağımlılık denetimi tamamlandı."
                                : status.StatusMessageTr);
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

            _onRequestImmediateSnapshotRefresh?.Invoke();

            var inputUnicode = UnicodeIntegrityDiagnostics.Inspect(question);
            if (inputUnicode.HasSuspectedCorruption)
            {
                _logger?.Warn(inputUnicode.FormatSafeSummary("GameBridgeInput"));
            }
            else
            {
                _logger?.Debug(inputUnicode.FormatSafeSummary("GameBridgeInput"));
            }

            _scrollCoordinator.NotifyContentChanged(_state.MessagesRevision, forceFollowBottom: true);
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
                        _scrollCoordinator.NotifyContentChanged(_state.MessagesRevision, forceFollowBottom: false);
                        TriggerHistorySyncIfNewer(result.HistoryVersion, force: result.HistoryVersion > 0);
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
                        TriggerHistorySyncIfNewer(_lastRequestedHistoryVersion + 1, force: true);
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
            UpdateResponsiveDrawerDimensionsIfNeeded();
            _viewModel?.SyncAllProperties();
        }

        private void HandleConfirmVoiceRequested()
        {
            if (_disposed || !_state.HasPendingVoiceConfirmation)
            {
                return;
            }

            var sessionId = _state.PendingVoiceConfirmationSessionId;
            _logger?.Info("[Interaction:" + sessionId + "] Kullanıcı sesli yorumlamayı onayladı.");
            _onRequestImmediateSnapshotRefresh?.Invoke();

            Task.Run(async () =>
            {
                var res = await _client.ConfirmVoiceInterpretationAsync(sessionId, CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    TriggerHistorySyncIfNewer(res.HistoryVersion, force: true);
                    if (res.BackendReachable && res.Accepted)
                    {
                        _activeVoiceSessionId = res.SessionId ?? sessionId ?? string.Empty;
                        EnsureVoiceStatusPollingRunning();
                    }
                    else
                    {
                        var err = !res.BackendReachable
                            ? "Web bağlantısı yok"
                            : (string.IsNullOrWhiteSpace(res.ErrorMessageTr) ? res.StatusLabelTr : res.ErrorMessageTr);
                        _voiceHud.ShowError(err, DateTimeOffset.UtcNow);
                    }

                    UpdateResponsiveDrawerDimensionsIfNeeded(force: true);
                    _viewModel?.SyncAllProperties();
                });
            });
        }

        private void HandleRejectVoiceRequested()
        {
            if (_disposed || !_state.HasPendingVoiceConfirmation)
            {
                return;
            }

            var sessionId = _state.PendingVoiceConfirmationSessionId;
            _logger?.Info("[Interaction:" + sessionId + "] Kullanıcı sesli yorumlamayı reddetti.");

            Task.Run(async () =>
            {
                var res = await _client.RejectVoiceInterpretationAsync(sessionId, CancellationToken.None).ConfigureAwait(false);
                EnqueueMainThread(() =>
                {
                    _voiceHud.Hide();
                    _activeVoiceSessionId = string.Empty;
                    _state.ClearPendingVoiceConfirmation();
                    TriggerHistorySyncIfNewer(res.HistoryVersion, force: true);
                    UpdateResponsiveDrawerDimensionsIfNeeded(force: true);
                    _viewModel?.SyncAllProperties();
                });
            });
        }

        private void HandleClearHistoryRequested()
        {
            // Clearing inactive history MUST NEVER cancel or corrupt an active recording or request.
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
                    _scrollCoordinator.ResetForClear();
                    if (cleared)
                    {
                        TriggerHistorySyncIfNewer(_lastRequestedHistoryVersion + 1, force: true);
                    }
                    _viewModel?.SyncAllProperties();
                });
            });
        }

        private void SyncChatScrollPosition()
        {
            if (_layer == null || _layer.UIContext == null || _layer.UIContext.Root == null)
            {
                return;
            }

            try
            {
                var scrollPanel = _layer.UIContext.Root.FindChild("ResponseScrollPanel", true) as ScrollablePanel;
                if (scrollPanel == null || scrollPanel.VerticalScrollbar == null)
                {
                    return;
                }

                var scrollbar = scrollPanel.VerticalScrollbar;
                _scrollCoordinator.ObserveScrollState(scrollbar.ValueFloat, scrollbar.MaxValue);
                if (_scrollCoordinator.TryConsumeScrollTarget(scrollbar.MaxValue, out var target))
                {
                    scrollPanel.SetVerticalScrollTarget(target, 0.12f);
                }
            }
            catch
            {
            }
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
