using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Manages the lightweight upper-right floating CalradiaAI toggle button GauntletLayer
    /// on active Bannerlord campaign screens (detached automatically in main menu, missions,
    /// loading screens, or when the Settings modal is open).
    ///
    /// Input safety:
    /// - <c>IsFocusLayer = false</c> (never steals keyboard focus or blocks WASD/camera/hotkeys).
    /// - Root widget sets <c>DoNotAcceptEvents="true"</c> so ONLY the compact 118x34 button widget
    ///   hits <see cref="GauntletLayer.HitTest()"/>; all clicks outside the button pass directly to
    ///   Bannerlord's campaign map, while clicks on the button never trigger underlying map movement.
    /// </summary>
    internal sealed class FloatingAdvisorButtonController : IDisposable
    {
        private const string LayerName = "CalradiaAIFloatingButton";
        private const string MovieName = "CalradiaAIFloatingButton";
        private const int LayerLocalOrder = 3850;

        private readonly Action _onToggleClicked;
        private readonly GameBridgeLogger _logger;

        private ScreenBase _attachedScreen;
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private FloatingAdvisorButtonViewModel _viewModel;
        private bool _disposed;

        public bool IsAttached => _layer != null;

        public FloatingAdvisorButtonController(Action onToggleClicked, GameBridgeLogger logger)
        {
            _onToggleClicked = onToggleClicked ?? throw new ArgumentNullException(nameof(onToggleClicked));
            _logger = logger;
        }

        public void OnMainThreadTick(
            bool hasActiveCampaign,
            bool isInMission,
            bool isSettingsOpen,
            bool isAdvisorOpen,
            bool isBusy,
            string shortcutLabel)
        {
            if (_disposed)
            {
                return;
            }

            var topScreen = ScreenManager.TopScreen;
            var shouldShow = InputPriorityResolver.ShouldShowFloatingButton(
                hasActiveCampaign: hasActiveCampaign,
                isInMission: isInMission,
                isSettingsOpen: isSettingsOpen,
                hasTopScreen: topScreen != null && IsCampaignInteractiveScreen(topScreen));

            if (!shouldShow)
            {
                if (IsAttached)
                {
                    DetachLayer();
                }
                return;
            }

            if (!ReferenceEquals(topScreen, _attachedScreen))
            {
                DetachLayer();
                AttachLayer(topScreen, isAdvisorOpen, isBusy, shortcutLabel);
                return;
            }

            _viewModel?.SyncState(isAdvisorOpen, isBusy, shortcutLabel);
        }

        public void Detach()
        {
            DetachLayer();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DetachLayer();
        }

        private static bool IsCampaignInteractiveScreen(ScreenBase screen)
        {
            if (screen == null)
            {
                return false;
            }

            // Restrict to Bannerlord's campaign map screen (avoid main menu, video, loading, inventory/mission overlays).
            var typeName = screen.GetType().Name;
            return string.Equals(typeName, "MapScreen", StringComparison.OrdinalIgnoreCase);
        }

        private void AttachLayer(ScreenBase screen, bool isAdvisorOpen, bool isBusy, string shortcutLabel)
        {
            try
            {
                _viewModel = new FloatingAdvisorButtonViewModel(_onToggleClicked, shortcutLabel);
                _viewModel.SyncState(isAdvisorOpen, isBusy, shortcutLabel);

                _layer = new GauntletLayer(LayerName, LayerLocalOrder, false);
                _movie = _layer.LoadMovie(MovieName, _viewModel);

                // Strictly mouse-hit-tested only on the compact button; never steals focus or keyboard input!
                _layer.IsFocusLayer = false;
                _layer.InputRestrictions.SetInputRestrictions(isMouseVisible: false, InputUsageMask.Mouse);

                _attachedScreen = screen;
                _attachedScreen.AddLayer(_layer);
            }
            catch (Exception ex)
            {
                _logger?.Debug("Yüzer danışman düğmesi katmanı eklenemedi: " + ex.Message);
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

            try { layer.InputRestrictions.ResetInputRestrictions(); } catch { }
            try { if (movie != null) layer.ReleaseMovie(movie); } catch { }
            try { if (screen != null && screen.HasLayer(layer)) screen.RemoveLayer(layer); } catch { }
            try { vm?.OnFinalize(); } catch { }
        }
    }
}
