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
    /// hotkey toggle, focus/input-restriction handoff, main-thread UI marshaling,
    /// and non-blocking companion backend requests.
    /// Read-only: never mutates campaign state, save data, or game time control.
    /// </summary>
    internal sealed class AdvisorOverlayController : IDisposable
    {
        private const string LayerName = "CalradiaAIAdvisorOverlay";
        private const string MovieName = "CalradiaAIAdvisorOverlay";
        private const int LayerLocalOrder = 4000;

        private readonly AdvisorOverlayConfig _config;
        private readonly InputKey _toggleKey;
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
            _toggleKey = ResolveInputKey(_config.ToggleKeyName);
        }

        public void OnMainThreadTick(bool hasActiveCampaign)
        {
            if (_disposed)
            {
                return;
            }

            DrainMainThreadQueue();

            // If campaign ended or top screen changed unexpectedly while open, tear down cleanly
            // so keyboard/mouse input restrictions can never remain stuck.
            if (IsOpen)
            {
                var currentTop = ScreenManager.TopScreen;
                if (!hasActiveCampaign || Campaign.Current == null || currentTop == null || !ReferenceEquals(currentTop, _attachedScreen))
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
                }

                return;
            }

            if (!hasActiveCampaign || Campaign.Current == null)
            {
                return;
            }

            if (IsToggleShortcutPressed() && !IsAnotherLayerFocusedOnInput())
            {
                OpenOverlay();
            }
        }

        public void OnCampaignEnded()
        {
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
            CloseOverlay("Modül kapatılıyor.");
            CancelActiveRequest();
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

                // Refresh backend/context readiness without spending any Gemini quota.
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
                    var status = await _client.GetStatusAsync(token).ConfigureAwait(false);
                    EnqueueMainThread(() =>
                    {
                        _state.ApplyStatusResult(status);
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

        private static bool IsAnotherLayerFocusedOnInput()
        {
            var focused = ScreenManager.FocusedLayer;
            return focused != null && focused.IsFocusedOnInput();
        }

        private static InputKey ResolveInputKey(string keyName)
        {
            if (!string.IsNullOrWhiteSpace(keyName) &&
                Enum.TryParse<InputKey>(keyName, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            return InputKey.F10;
        }
    }
}
