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
        private readonly Action _onPrivacyDisclosureToggled;
        private readonly Action _onConfirmVoice;
        private readonly Action _onRejectVoice;
        private readonly MBBindingList<AdvisorChatMessageItemViewModel> _messages = new MBBindingList<AdvisorChatMessageItemViewModel>();
        private int _syncedMessagesRevision = -1;

        public AdvisorOverlayViewModel(
            AdvisorOverlayStateMachine state,
            Action onSend,
            Action onCancel,
            Action onClose,
            Action onRefreshStatus,
            Action onClearHistory,
            Action onOpenSettings = null,
            Action onPrivacyDisclosureToggled = null,
            Action onConfirmVoice = null,
            Action onRejectVoice = null)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _onSend = onSend ?? throw new ArgumentNullException(nameof(onSend));
            _onCancel = onCancel ?? throw new ArgumentNullException(nameof(onCancel));
            _onClose = onClose ?? throw new ArgumentNullException(nameof(onClose));
            _onRefreshStatus = onRefreshStatus ?? throw new ArgumentNullException(nameof(onRefreshStatus));
            _onClearHistory = onClearHistory ?? throw new ArgumentNullException(nameof(onClearHistory));
            _onOpenSettings = onOpenSettings ?? (() => { });
            _onPrivacyDisclosureToggled = onPrivacyDisclosureToggled ?? (() => { });
            _onConfirmVoice = onConfirmVoice ?? (() => { });
            _onRejectVoice = onRejectVoice ?? (() => { });
        }

        [DataSourceProperty]
        public string TitleText => _state.TitleText;

        [DataSourceProperty]
        public string CompactTitleText => "CalradiaAI — Sefer Danışmanı";

        [DataSourceProperty]
        public string SubtitleText => _state.SubtitleText;

        [DataSourceProperty]
        public string PushToTalkHintText => _state.PushToTalkHintText;

        [DataSourceProperty]
        public string QuestionPlaceholder => _state.QuestionPlaceholder;

        [DataSourceProperty]
        public string ContextToggleLabel => "Canlı kampanya bağlamını kullan";

        [DataSourceProperty]
        public string CompactContextToggleLabel => "Kampanya bağlamı";

        [DataSourceProperty]
        public string VoiceOutputToggleLabel => "Sesli yanıt (Piper)";

        [DataSourceProperty]
        public string CompactVoiceToggleLabel => "Sesli yanıt";

        [DataSourceProperty]
        public string SendButtonText => _state.IsBusy ? "Bekleniyor…" : "Gönder";

        [DataSourceProperty]
        public string CancelButtonText => "İptal";

        [DataSourceProperty]
        public string CloseButtonText => "Kapat";

        [DataSourceProperty]
        public string CloseIconText => "X";

        [DataSourceProperty]
        public string RefreshButtonText => "Yenile";

        [DataSourceProperty]
        public string SettingsButtonText => "Ayarlar";

        [DataSourceProperty]
        public string CompactSettingsButtonText => "Ayar";

        [DataSourceProperty]
        public string ClearHistoryButtonText => "Temizle";

        [DataSourceProperty]
        public string CompactStatusLineText => _state.CompactStatusLineText;

        [DataSourceProperty]
        public string CompactFooterHintText => _state.CompactFooterHintText;

        [DataSourceProperty]
        public string ActiveModePillText => _state.ActiveModePillText;

        [DataSourceProperty]
        public string ActiveModelBadgeText => _state.ActiveModelBadgeText;

        [DataSourceProperty]
        public bool HasActiveModelBadge => _state.HasActiveModelBadge;

        [DataSourceProperty]
        public bool HasMessages => _state.HasMessages;

        [DataSourceProperty]
        public bool ShowWelcomeState => _state.ShowWelcomeState;

        [DataSourceProperty]
        public MBBindingList<AdvisorChatMessageItemViewModel> Messages => _messages;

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
        public string PrivacyDisclosureHeaderText => _state.PrivacyDisclosureHeaderText;

        [DataSourceProperty]
        public string PrivacyDisclosureShortSummaryText => _state.PrivacyDisclosureShortSummaryText;

        [DataSourceProperty]
        public string PrivacyDisclosureToggleText => _state.PrivacyDisclosureToggleText;

        [DataSourceProperty]
        public string PrivacyInfoIconText => "i";

        [DataSourceProperty]
        public bool IsPrivacyDisclosureExpanded => _state.IsPrivacyDisclosureExpanded;

        [DataSourceProperty]
        public bool ShowPrivacyShortSummary => _state.ShowPrivacyShortSummary;

        [DataSourceProperty]
        public bool HasPendingVoiceConfirmation => _state.HasPendingVoiceConfirmation;

        [DataSourceProperty]
        public string VoiceConfirmationPromptText => _state.VoiceConfirmationPromptText;

        [DataSourceProperty]
        public string VoiceConfirmationYesText => _state.VoiceConfirmationYesText;

        [DataSourceProperty]
        public string VoiceConfirmationNoText => _state.VoiceConfirmationNoText;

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
            OnPropertyChangedWithValue(_state.PrivacyDisclosureHeaderText, nameof(PrivacyDisclosureHeaderText));
            OnPropertyChangedWithValue(_state.PrivacyDisclosureShortSummaryText, nameof(PrivacyDisclosureShortSummaryText));
            OnPropertyChangedWithValue(_state.PrivacyDisclosureToggleText, nameof(PrivacyDisclosureToggleText));
            OnPropertyChangedWithValue(_state.IsPrivacyDisclosureExpanded, nameof(IsPrivacyDisclosureExpanded));
            OnPropertyChangedWithValue(_state.ShowPrivacyShortSummary, nameof(ShowPrivacyShortSummary));
            OnPropertyChangedWithValue(_state.HasPendingVoiceConfirmation, nameof(HasPendingVoiceConfirmation));
            OnPropertyChangedWithValue(_state.VoiceConfirmationPromptText, nameof(VoiceConfirmationPromptText));
            OnPropertyChangedWithValue(_state.UseCampaignContext, nameof(UseCampaignContext));
            OnPropertyChangedWithValue(_state.VoiceOutputEnabled, nameof(VoiceOutputEnabled));
            OnPropertyChangedWithValue(_state.IsBusy, nameof(IsBusy));
            OnPropertyChangedWithValue(_state.CanSend, nameof(CanSend));
            OnPropertyChangedWithValue(_state.CanCancel, nameof(CanCancel));
            OnPropertyChangedWithValue(SendButtonText, nameof(SendButtonText));
            OnPropertyChangedWithValue(_state.ActiveModePillText, nameof(ActiveModePillText));
            OnPropertyChangedWithValue(_state.ActiveModelBadgeText, nameof(ActiveModelBadgeText));
            OnPropertyChangedWithValue(_state.HasActiveModelBadge, nameof(HasActiveModelBadge));
            OnPropertyChangedWithValue(_state.HasMessages, nameof(HasMessages));
            OnPropertyChangedWithValue(_state.ShowWelcomeState, nameof(ShowWelcomeState));
            OnPropertyChangedWithValue(_state.CompactStatusLineText, nameof(CompactStatusLineText));
            OnPropertyChangedWithValue(_state.CompactFooterHintText, nameof(CompactFooterHintText));
            SyncMessagesInPlace();
        }

        private void SyncMessagesInPlace()
        {
            if (_syncedMessagesRevision == _state.MessagesRevision)
            {
                return;
            }

            _syncedMessagesRevision = _state.MessagesRevision;
            var desired = _state.Messages ?? Array.Empty<AdvisorChatMessageModel>();

            if (desired.Length == 0)
            {
                if (_messages.Count > 0)
                {
                    _messages.Clear();
                }

                return;
            }

            // Reconcile existing items in-place by Key to avoid clearing the ListPanel
            // and causing visual flicker or unwanted scroll jumps on background polls.
            var common = Math.Min(_messages.Count, desired.Length);
            var canUpdatePrefix = true;
            for (var i = 0; i < common; i++)
            {
                if (!string.Equals(_messages[i].Key, desired[i].Key, StringComparison.Ordinal))
                {
                    canUpdatePrefix = false;
                    break;
                }
            }

            if (canUpdatePrefix)
            {
                for (var i = 0; i < common; i++)
                {
                    _messages[i].UpdateFrom(desired[i]);
                }

                while (_messages.Count > desired.Length)
                {
                    _messages.RemoveAt(_messages.Count - 1);
                }

                for (var i = _messages.Count; i < desired.Length; i++)
                {
                    _messages.Add(new AdvisorChatMessageItemViewModel(desired[i]));
                }

                return;
            }

            // Order changed (e.g., oldest entry trimmed): rebuild once cleanly.
            _messages.Clear();
            for (var i = 0; i < desired.Length; i++)
            {
                _messages.Add(new AdvisorChatMessageItemViewModel(desired[i]));
            }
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

        public void ExecuteTogglePrivacyDisclosure()
        {
            _state.TogglePrivacyDisclosure();
            SyncAllProperties();
            _onPrivacyDisclosureToggled();
        }

        public void ExecuteConfirmVoiceInterpretation() => _onConfirmVoice();
        public void ExecuteRejectVoiceInterpretation() => _onRejectVoice();
    }
}
