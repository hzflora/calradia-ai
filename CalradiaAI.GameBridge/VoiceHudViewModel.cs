using System;
using TaleWorlds.Library;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Lightweight Gauntlet ViewModel for the non-interactive upper-right microphone status HUD.
    /// All property notifications MUST occur on Bannerlord's main thread.
    /// </summary>
    public sealed class VoiceHudViewModel : ViewModel
    {
        private readonly VoiceHudStateMachine _state;

        public VoiceHudViewModel(VoiceHudStateMachine state)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }

        [DataSourceProperty]
        public bool IsVisible => _state.IsVisible;

        [DataSourceProperty]
        public bool IsRecordingActive => _state.IsRecordingActive;

        [DataSourceProperty]
        public bool IsError => _state.IsError;

        [DataSourceProperty]
        public bool HasDetailText => !string.IsNullOrEmpty(_state.DetailText);

        [DataSourceProperty]
        public string BadgeText => _state.IsRecordingActive
            ? "MIC"
            : (_state.IsSpeaking ? "SES" : (_state.IsError ? "!" : "..."));

        [DataSourceProperty]
        public string LabelText => _state.LabelText;

        [DataSourceProperty]
        public string DetailText => _state.DetailText;

        public void SyncAllProperties()
        {
            OnPropertyChangedWithValue(IsVisible, nameof(IsVisible));
            OnPropertyChangedWithValue(IsRecordingActive, nameof(IsRecordingActive));
            OnPropertyChangedWithValue(IsError, nameof(IsError));
            OnPropertyChangedWithValue(HasDetailText, nameof(HasDetailText));
            OnPropertyChangedWithValue(BadgeText, nameof(BadgeText));
            OnPropertyChangedWithValue(LabelText, nameof(LabelText));
            OnPropertyChangedWithValue(DetailText, nameof(DetailText));
        }
    }
}
