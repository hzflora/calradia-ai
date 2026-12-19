using System;
using TaleWorlds.Library;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Native Gauntlet ViewModel for the CalradiaAI in-game advisor overlay.
    /// All property updates MUST occur on Bannerlord's main thread.
    /// </summary>
    public sealed class AdvisorOverlayViewModel : ViewModel
    {
        private readonly AdvisorOverlayStateMachine _state;
        private readonly Action _onSend;
        private readonly Action _onCancel;
        private readonly Action _onClose;
        private readonly Action _onRefreshStatus;
        private readonly Action _onClearHistory;
        private readonly Action _onOpenSettings;

        public AdvisorOverlayViewModel(
            AdvisorOverlayStateMachine state,
            Action onSend,
            Action onCancel,
            Action onClose,
            Action onRefreshStatus,
            Action onClearHistory,
            Action onOpenSettings = null)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _onSend = onSend ?? throw new ArgumentNullException(nameof(onSend));
            _onCancel = onCancel ?? throw new ArgumentNullException(nameof(onCancel));
            _onClose = onClose ?? throw new ArgumentNullException(nameof(onClose));
            _onRefreshStatus = onRefreshStatus ?? throw new ArgumentNullException(nameof(onRefreshStatus));
            _onClearHistory = onClearHistory ?? throw new ArgumentNullException(nameof(onClearHistory));
            _onOpenSettings = onOpenSettings ?? (() => { });
        }

        [DataSourceProperty]
        public string TitleText => _state.TitleText;

        [DataSourceProperty]
        public string SubtitleText => _state.SubtitleText;

        [DataSourceProperty]
        public string PushToTalkHintText => _state.PushToTalkHintText;

        [DataSourceProperty]
        public string QuestionPlaceholder => _state.QuestionPlaceholder;

        [DataSourceProperty]
        public string ContextToggleLabel => "Canlı kampanya bağlamını kullan";

        [DataSourceProperty]
        public string VoiceOutputToggleLabel => "Sesli yanıt (Piper)";

        [DataSourceProperty]
        public string SendButtonText => _state.IsBusy ? "Bekleniyor…" : "Gönder";

        [DataSourceProperty]
        public string CancelButtonText => "İptal";

        [DataSourceProperty]
        public string CloseButtonText => "Kapat";

        [DataSourceProperty]
        public string RefreshButtonText => "Yenile";

        [DataSourceProperty]
        public string SettingsButtonText => "Ayarlar";

        [DataSourceProperty]
        public string ClearHistoryButtonText => "Geçmişi Temizle";

        [DataSourceProperty]
        public string QuestionText
        {
            get => _state.QuestionText;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_state.QuestionText, next, StringComparison.Ordinal))
                {
                    _state.QuestionText = next;
                    OnPropertyChangedWithValue(next, nameof(QuestionText));
                }
            }
        }

        [DataSourceProperty]
        public string ResponseText => _state.ResponseText;

        [DataSourceProperty]
        public string ConnectionStatusText => _state.ConnectionStatusText;

        [DataSourceProperty]
        public string ContextStatusText => _state.ContextStatusText;

        [DataSourceProperty]
        public string ProgressStatusText => _state.ProgressStatusText;

        [DataSourceProperty]
        public string VoiceStatusText => _state.VoiceStatusText;

        [DataSourceProperty]
        public string PrivacyDisclosureText => _state.PrivacyDisclosureText;

        [DataSourceProperty]
        public bool UseCampaignContext => _state.UseCampaignContext;

        [DataSourceProperty]
        public bool VoiceOutputEnabled => _state.VoiceOutputEnabled;

        [DataSourceProperty]
        public bool IsBusy => _state.IsBusy;

        [DataSourceProperty]
        public bool CanSend => _state.CanSend;

        [DataSourceProperty]
        public bool CanCancel => _state.CanCancel;

        public void SyncAllProperties()
        {
            OnPropertyChangedWithValue(_state.SubtitleText, nameof(SubtitleText));
            OnPropertyChangedWithValue(_state.PushToTalkHintText, nameof(PushToTalkHintText));
            OnPropertyChangedWithValue(_state.QuestionText, nameof(QuestionText));
            OnPropertyChangedWithValue(_state.ResponseText, nameof(ResponseText));
            OnPropertyChangedWithValue(_state.ConnectionStatusText, nameof(ConnectionStatusText));
            OnPropertyChangedWithValue(_state.ContextStatusText, nameof(ContextStatusText));
            OnPropertyChangedWithValue(_state.ProgressStatusText, nameof(ProgressStatusText));
            OnPropertyChangedWithValue(_state.VoiceStatusText, nameof(VoiceStatusText));
            OnPropertyChangedWithValue(_state.PrivacyDisclosureText, nameof(PrivacyDisclosureText));
            OnPropertyChangedWithValue(_state.UseCampaignContext, nameof(UseCampaignContext));
            OnPropertyChangedWithValue(_state.VoiceOutputEnabled, nameof(VoiceOutputEnabled));
            OnPropertyChangedWithValue(_state.IsBusy, nameof(IsBusy));
            OnPropertyChangedWithValue(_state.CanSend, nameof(CanSend));
            OnPropertyChangedWithValue(_state.CanCancel, nameof(CanCancel));
            OnPropertyChangedWithValue(SendButtonText, nameof(SendButtonText));
        }

        public void ExecuteSend() => _onSend();
        public void ExecuteCancel() => _onCancel();
        public void ExecuteClose() => _onClose();
        public void ExecuteRefreshStatus() => _onRefreshStatus();
        public void ExecuteClearHistory() => _onClearHistory();
        public void ExecuteOpenSettings() => _onOpenSettings();

        public void ExecuteToggleCampaignContext()
        {
            _state.ToggleCampaignContext();
            SyncAllProperties();
        }

        public void ExecuteToggleVoiceOutput()
        {
            _state.ToggleVoiceOutput();
            SyncAllProperties();
        }
    }
}
