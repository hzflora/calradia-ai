using System;
using TaleWorlds.Library;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Native Bannerlord Gauntlet ViewModel for a single message bubble inside the redesigned
    /// F10 chat ListPanel. Supports flicker-free in-place updates via <see cref="UpdateFrom"/>.
    /// </summary>
    public sealed class AdvisorChatMessageItemViewModel : ViewModel
    {
        private bool _isUserMessage;
        private bool _isPending;
        private bool _isError;
        private string _senderLabel;
        private string _badgeText;
        private string _timingText;
        private string _bodyText;
        private string _metaNoteText;
        private string _warningNoteText;

        public string Key { get; }

        public AdvisorChatMessageItemViewModel(AdvisorChatMessageModel model)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            Key = model.Key;
            _isUserMessage = model.IsUserMessage;
            _isPending = model.IsPending;
            _isError = model.IsError;
            _senderLabel = model.SenderLabel;
            _badgeText = model.BadgeText;
            _timingText = model.TimingText;
            _bodyText = model.BodyText;
            _metaNoteText = model.MetaNoteText;
            _warningNoteText = model.WarningNoteText;
        }

        [DataSourceProperty]
        public bool IsUserMessage => _isUserMessage;

        [DataSourceProperty]
        public bool IsAssistantMessage => !_isUserMessage;

        [DataSourceProperty]
        public bool IsPending => _isPending;

        [DataSourceProperty]
        public bool IsError => _isError;

        [DataSourceProperty]
        public bool IsNormalAssistant => !_isUserMessage && !_isError;

        [DataSourceProperty]
        public string SenderLabel => _senderLabel;

        [DataSourceProperty]
        public string BadgeText => _badgeText;

        [DataSourceProperty]
        public bool HasBadge => !string.IsNullOrWhiteSpace(_badgeText);

        [DataSourceProperty]
        public string TimingText => _timingText;

        [DataSourceProperty]
        public bool HasTiming => !string.IsNullOrWhiteSpace(_timingText);

        [DataSourceProperty]
        public string BodyText => _bodyText;

        [DataSourceProperty]
        public string MetaNoteText => _metaNoteText;

        [DataSourceProperty]
        public bool HasMetaNote => !string.IsNullOrWhiteSpace(_metaNoteText);

        [DataSourceProperty]
        public string WarningNoteText => _warningNoteText;

        [DataSourceProperty]
        public bool HasWarningNote => !string.IsNullOrWhiteSpace(_warningNoteText);

        public void UpdateFrom(AdvisorChatMessageModel model)
        {
            if (model == null)
            {
                return;
            }

            if (_isUserMessage != model.IsUserMessage)
            {
                _isUserMessage = model.IsUserMessage;
                OnPropertyChangedWithValue(_isUserMessage, nameof(IsUserMessage));
                OnPropertyChangedWithValue(IsAssistantMessage, nameof(IsAssistantMessage));
                OnPropertyChangedWithValue(IsNormalAssistant, nameof(IsNormalAssistant));
            }

            if (_isPending != model.IsPending)
            {
                _isPending = model.IsPending;
                OnPropertyChangedWithValue(_isPending, nameof(IsPending));
            }

            if (_isError != model.IsError)
            {
                _isError = model.IsError;
                OnPropertyChangedWithValue(_isError, nameof(IsError));
                OnPropertyChangedWithValue(IsNormalAssistant, nameof(IsNormalAssistant));
            }

            if (!string.Equals(_senderLabel, model.SenderLabel, StringComparison.Ordinal))
            {
                _senderLabel = model.SenderLabel;
                OnPropertyChangedWithValue(_senderLabel, nameof(SenderLabel));
            }

            if (!string.Equals(_badgeText, model.BadgeText, StringComparison.Ordinal))
            {
                _badgeText = model.BadgeText;
                OnPropertyChangedWithValue(_badgeText, nameof(BadgeText));
                OnPropertyChangedWithValue(HasBadge, nameof(HasBadge));
            }

            if (!string.Equals(_timingText, model.TimingText, StringComparison.Ordinal))
            {
                _timingText = model.TimingText;
                OnPropertyChangedWithValue(_timingText, nameof(TimingText));
                OnPropertyChangedWithValue(HasTiming, nameof(HasTiming));
            }

            if (!string.Equals(_bodyText, model.BodyText, StringComparison.Ordinal))
            {
                _bodyText = model.BodyText;
                OnPropertyChangedWithValue(_bodyText, nameof(BodyText));
            }

            if (!string.Equals(_metaNoteText, model.MetaNoteText, StringComparison.Ordinal))
            {
                _metaNoteText = model.MetaNoteText;
                OnPropertyChangedWithValue(_metaNoteText, nameof(MetaNoteText));
                OnPropertyChangedWithValue(HasMetaNote, nameof(HasMetaNote));
            }

            if (!string.Equals(_warningNoteText, model.WarningNoteText, StringComparison.Ordinal))
            {
                _warningNoteText = model.WarningNoteText;
                OnPropertyChangedWithValue(_warningNoteText, nameof(WarningNoteText));
                OnPropertyChangedWithValue(HasWarningNote, nameof(HasWarningNote));
            }
        }
    }
}
