using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Attaches and detaches the non-blocking upper-right microphone indicator HUD layer
    /// on Bannerlord's TopScreen without ever capturing mouse/keyboard input or stealing focus.
    /// </summary>
    internal sealed class VoiceHudController : IDisposable
    {
        private const string LayerName = "CalradiaAIVoiceHud";
        private const string MovieName = "CalradiaAIVoiceHud";
        private const int LayerLocalOrder = 3900;

        private readonly VoiceHudStateMachine _state;
        private readonly GameBridgeLogger _logger;

        private ScreenBase _attachedScreen;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private VoiceHudViewModel _viewModel;
        private bool _disposed;

        public VoiceHudStateMachine State => _state;
        public bool IsAttached => _layer != null;

        public VoiceHudController(GameBridgeLogger logger)
        {
            _state = new VoiceHudStateMachine();
            _logger = logger;
        }

        public void OnMainThreadTick(bool hasActiveCampaign, DateTimeOffset utcNow)
        {
            if (_disposed)
            {
                return;
            }

            if (!hasActiveCampaign)
            {
                if (_state.IsVisible || IsAttached)
                {
                    _state.Hide();
                    DetachLayer();
                }

                return;
            }

            var changed = _state.UpdateTick(utcNow);
            if (!_state.IsVisible)
            {
                if (IsAttached)
                {
                    DetachLayer();
                }

                return;
            }

            var topScreen = ScreenManager.TopScreen;
            if (topScreen == null)
            {
                DetachLayer();
                return;
            }

            if (!ReferenceEquals(topScreen, _attachedScreen))
            {
                DetachLayer();
                AttachLayer(topScreen);
                return;
            }

            if (changed)
            {
                _viewModel?.SyncAllProperties();
            }
        }

        public void ShowRecordingStarted(DateTimeOffset utcNow)
        {
            _state.ShowRecordingStarted(utcNow);
            EnsureAttachedAndSync();
        }

        public void ShowProcessing(string labelTr, DateTimeOffset utcNow, bool autoExpire = true)
        {
            _state.ShowProcessing(labelTr, utcNow, autoExpire);
            EnsureAttachedAndSync();
        }

        public void ShowSpeaking(string labelTr, DateTimeOffset utcNow)
        {
            _state.ShowSpeaking(labelTr, utcNow);
            EnsureAttachedAndSync();
        }

        public void ShowError(string errorMessageTr, DateTimeOffset utcNow)
        {
            _state.ShowError(errorMessageTr, utcNow);
            EnsureAttachedAndSync();
        }

        public void Hide()
        {
            _state.Hide();
            DetachLayer();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _state.Hide();
            DetachLayer();
        }

        private void EnsureAttachedAndSync()
        {
            if (_disposed || !_state.IsVisible)
            {
                return;
            }

            var topScreen = ScreenManager.TopScreen;
            if (topScreen == null)
            {
                return;
            }

            if (!ReferenceEquals(topScreen, _attachedScreen))
            {
                DetachLayer();
                AttachLayer(topScreen);
            }
            else
            {
                _viewModel?.SyncAllProperties();
            }
        }

        private void AttachLayer(ScreenBase screen)
        {
            try
            {
                _viewModel = new VoiceHudViewModel(_state);
                _layer = new GauntletLayer(LayerName, LayerLocalOrder, false);
                _movie = _layer.LoadMovie(MovieName, _viewModel);

                // Strictly non-interactive: never steal focus or block mouse/keyboard gameplay input.
                _layer.IsFocusLayer = false;
                _layer.InputRestrictions.ResetInputRestrictions();

                _attachedScreen = screen;
                _attachedScreen.AddLayer(_layer);
                _viewModel.SyncAllProperties();
            }
            catch (Exception ex)
            {
                _logger?.Debug("Mikrofon HUD katmanı eklenemedi: " + ex.Message);
                DetachLayer();
            }
        }

        private void DetachLayer()
        {
            var layer = _layer;
            var screen = _attachedScreen;
            var movie = _movie;
            var vm = _viewModel;

            _layer = null;
            _attachedScreen = null;
            _movie = null;
            _viewModel = null;

            if (layer == null)
            {
                return;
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

            try
            {
                vm?.OnFinalize();
            }
            catch
            {
            }
        }
    }
}
