using System;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Native Gauntlet ViewModel for the compact upper-right floating CalradiaAI advisor toggle button.
    /// Clicking toggles the single shared right-side advisor drawer; hovering shows a subtle Turkish tooltip
    /// via Bannerlord's native <see cref="MBInformationManager.ShowHint(string)"/>.
    /// </summary>
    public sealed class FloatingAdvisorButtonViewModel : ViewModel
    {
        private readonly Action _onToggleClicked;
        private bool _isAdvisorOpen;
        private bool _isBusy;
        private string _shortcutLabel;

        public FloatingAdvisorButtonViewModel(Action onToggleClicked, string shortcutLabel = "F10")
        {
            _onToggleClicked = onToggleClicked ?? throw new ArgumentNullException(nameof(onToggleClicked));
            _shortcutLabel = string.IsNullOrWhiteSpace(shortcutLabel) ? "F10" : shortcutLabel;
        }

        [DataSourceProperty]
        public string ButtonLabel => _isBusy ? "Danışman…" : "Danışman";

        [DataSourceProperty]
        public string BadgeGlyph => "AI";

        [DataSourceProperty]
        public bool IsAdvisorOpen => _isAdvisorOpen;

        [DataSourceProperty]
        public bool IsBusy => _isBusy;

        public string TooltipText => _isAdvisorOpen
            ? "Sefer Danışmanını Kapat (" + _shortcutLabel + ") · " + ModIdentity.VersionTag
            : "Sefer Danışmanını Aç (" + _shortcutLabel + ") · " + ModIdentity.VersionTag;

        public void SyncState(bool isAdvisorOpen, bool isBusy, string shortcutLabel)
        {
            var nextShortcut = string.IsNullOrWhiteSpace(shortcutLabel) ? "F10" : shortcutLabel;
            var changed = _isAdvisorOpen != isAdvisorOpen ||
                          _isBusy != isBusy ||
                          !string.Equals(_shortcutLabel, nextShortcut, StringComparison.Ordinal);
            if (!changed)
            {
                return;
            }

            _isAdvisorOpen = isAdvisorOpen;
            _isBusy = isBusy;
            _shortcutLabel = nextShortcut;

            OnPropertyChangedWithValue(ButtonLabel, nameof(ButtonLabel));
            OnPropertyChangedWithValue(_isAdvisorOpen, nameof(IsAdvisorOpen));
            OnPropertyChangedWithValue(_isBusy, nameof(IsBusy));
        }

        public void ExecuteToggleAdvisor()
        {
            HideTooltipSafe();
            _onToggleClicked();
        }

        public void ExecuteHoverBegin()
        {
            try
            {
                MBInformationManager.ShowHint(TooltipText);
            }
            catch
            {
            }
        }

        public void ExecuteHoverEnd()
        {
            HideTooltipSafe();
        }

        private static void HideTooltipSafe()
        {
            try
            {
                InformationManager.HideTooltip();
            }
            catch
            {
            }
        }
    }
}
