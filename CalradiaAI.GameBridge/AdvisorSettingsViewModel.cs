using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.Library;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Native Bannerlord Gauntlet ViewModel for the CalradiaAI Technical Settings & Mod Options fallback screen.
    /// Always reachable from the F10 advisor overlay even when MCMv5 is not installed.
    /// Never exposes GEMINI_API_KEY and never modifies CalradiaAI/settings.json.
    /// </summary>
    public sealed class AdvisorSettingsViewModel : ViewModel
    {
        private readonly Action<AdvisorOverlayConfig, bool> _onSave;
        private readonly Action _onClose;
        private readonly Action _onTestMic;
        private readonly Action _onRefreshDependencies;
        private readonly Action<string> _onSaveApiKey;
        private readonly Action _onTestApiKey;
        private readonly Action _onDeleteApiKey;

        private bool _voiceEnabled;
        private bool _voiceOutputEnabled;
        private bool _defaultUseCampaignContext;
        private int _advisorModeIndex;
        private int _pttKeyIndex;
        private int _maxRecordingSeconds;
        private int _micSelectionIndex;
        private readonly List<string> _micChoices = new List<string>();
        private string _apiKeyInput = string.Empty;
        private string _apiKeyStatusLabel = "Durum: Kontrol ediliyor…";
        private bool _isApiKeyBusy;
        private string _whisperExePath;
        private string _whisperModelPath;
        private string _piperExePath;
        private string _piperVoicePath;
        private string _diagnosticsSummary;
        private string _feedbackText;
        private bool _isTestingMic;
        private readonly AdvisorOverlayConfig _baseConfig;

        public AdvisorSettingsViewModel(
            AdvisorOverlayConfig currentConfig,
            CompanionVoiceStatusResult latestVoiceStatus,
            Action<AdvisorOverlayConfig, bool> onSave,
            Action onClose,
            Action onTestMic,
            Action onRefreshDependencies,
            Action<string> onSaveApiKey = null,
            Action onTestApiKey = null,
            Action onDeleteApiKey = null)
        {
            _baseConfig = currentConfig ?? new AdvisorOverlayConfig();
            _onSave = onSave ?? throw new ArgumentNullException(nameof(onSave));
            _onClose = onClose ?? throw new ArgumentNullException(nameof(onClose));
            _onTestMic = onTestMic ?? throw new ArgumentNullException(nameof(onTestMic));
            _onRefreshDependencies = onRefreshDependencies ?? throw new ArgumentNullException(nameof(onRefreshDependencies));
            _onSaveApiKey = onSaveApiKey;
            _onTestApiKey = onTestApiKey;
            _onDeleteApiKey = onDeleteApiKey;

            _voiceEnabled = _baseConfig.VoiceEnabled;
            _voiceOutputEnabled = _baseConfig.VoiceOutputEnabled;
            _defaultUseCampaignContext = _baseConfig.DefaultUseCampaignContext;
            _advisorModeIndex = FindAdvisorModeIndex(_baseConfig.AdvisorRoutingMode);
            _maxRecordingSeconds = _baseConfig.MaxRecordingSeconds;
            _pttKeyIndex = FindKeyIndex(_baseConfig.PushToTalkKeyName);
            _whisperExePath = _baseConfig.WhisperExePath;
            _whisperModelPath = _baseConfig.WhisperModelPath;
            _piperExePath = _baseConfig.PiperExePath;
            _piperVoicePath = _baseConfig.PiperVoicePath;
            _feedbackText = "API anahtarı yalnızca Windows Kimlik Bilgisi Yöneticisi'nde saklanır; düz metin dosyaya yazılmaz.";

            PopulateVoiceDiagnostics(latestVoiceStatus);
        }

        [DataSourceProperty]
        public string TitleText => "CALRADIA AI — AYARLAR (" + ModIdentity.VersionTag + ")";

        [DataSourceProperty]
        public string SubtitleText => "Genel · Mikrofon · Ses Motoru (Gelişmiş) · ESC ile kapat";

        [DataSourceProperty]
        public bool VoiceEnabled => _voiceEnabled;

        [DataSourceProperty]
        public bool VoiceOutputEnabled => _voiceOutputEnabled;

        [DataSourceProperty]
        public bool DefaultUseCampaignContext => _defaultUseCampaignContext;

        [DataSourceProperty]
        public string AdvisorModeLabel => "Danışman Modu: " + CurrentAdvisorModeLabelTr;

        [DataSourceProperty]
        public string PushToTalkKeyLabel => "Bas-Konuş Tuşu: " + CurrentPttKeyName;

        [DataSourceProperty]
        public string MaxDurationLabel => "Azami Kayıt Süresi: " + _maxRecordingSeconds.ToString(CultureInfo.InvariantCulture) + " sn";

        [DataSourceProperty]
        public string SelectedMicLabel => "Mikrofon: " + (_micSelectionIndex >= 0 && _micSelectionIndex < _micChoices.Count
            ? _micChoices[_micSelectionIndex]
            : "Varsayılan (settings.json)");

        [DataSourceProperty]
        public string DiagnosticsSummaryText => _diagnosticsSummary;

        [DataSourceProperty]
        public string FeedbackText => _feedbackText;

        [DataSourceProperty]
        public bool CanTestMic => !_isTestingMic;

        [DataSourceProperty]
        public string TestMicButtonText => _isTestingMic ? "Test ediliyor…" : "Mikrofonu Test Et";

        [DataSourceProperty]
        public string ApiKeyInput
        {
            get => _apiKeyInput;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_apiKeyInput, next, StringComparison.Ordinal))
                {
                    _apiKeyInput = next;
                    OnPropertyChangedWithValue(next, nameof(ApiKeyInput));
                }
            }
        }

        [DataSourceProperty]
        public string ApiKeyStatusLabel => _apiKeyStatusLabel;

        [DataSourceProperty]
        public bool CanManageApiKey => !_isApiKeyBusy;

        [DataSourceProperty]
        public string TestApiKeyButtonText => _isApiKeyBusy ? "İşleniyor…" : "Test Et";

        [DataSourceProperty]
        public string WhisperExePath
        {
            get => _whisperExePath;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_whisperExePath, next, StringComparison.Ordinal))
                {
                    _whisperExePath = next;
                    OnPropertyChangedWithValue(next, nameof(WhisperExePath));
                }
            }
        }

        [DataSourceProperty]
        public string WhisperModelPath
        {
            get => _whisperModelPath;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_whisperModelPath, next, StringComparison.Ordinal))
                {
                    _whisperModelPath = next;
                    OnPropertyChangedWithValue(next, nameof(WhisperModelPath));
                }
            }
        }

        [DataSourceProperty]
        public string PiperExePath
        {
            get => _piperExePath;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_piperExePath, next, StringComparison.Ordinal))
                {
                    _piperExePath = next;
                    OnPropertyChangedWithValue(next, nameof(PiperExePath));
                }
            }
        }

        [DataSourceProperty]
        public string PiperVoicePath
        {
            get => _piperVoicePath;
            set
            {
                var next = value ?? string.Empty;
                if (!string.Equals(_piperVoicePath, next, StringComparison.Ordinal))
                {
                    _piperVoicePath = next;
                    OnPropertyChangedWithValue(next, nameof(PiperVoicePath));
                }
            }
        }

        private string CurrentAdvisorMode =>
            AdvisorOverlayConfig.OrderedAdvisorRoutingModes[_advisorModeIndex % AdvisorOverlayConfig.OrderedAdvisorRoutingModes.Length];

        private string CurrentAdvisorModeLabelTr =>
            AdvisorOverlayConfig.OrderedAdvisorRoutingLabelsTr[_advisorModeIndex % AdvisorOverlayConfig.OrderedAdvisorRoutingLabelsTr.Length];

        private string CurrentPttKeyName =>
            AdvisorOverlayConfig.OrderedPushToTalkKeyChoices[_pttKeyIndex % AdvisorOverlayConfig.OrderedPushToTalkKeyChoices.Length];

        public void PopulateVoiceDiagnostics(CompanionVoiceStatusResult status)
        {
            _micChoices.Clear();
            _micChoices.Add("Varsayılan (settings.json)");

            if (status != null && status.BackendReachable)
            {
                for (var i = 0; i < status.AvailableMicrophoneNames.Length; i++)
                {
                    _micChoices.Add(status.AvailableMicrophoneNames[i]);
                }

                var whisperState = status.WhisperAvailable ? "Hazır" : status.WhisperStatusTr;
                var piperState = status.PiperAvailable ? "Hazır" : "Piper kullanılamıyor";
                var micState = status.MicrophoneAvailable
                    ? (string.IsNullOrWhiteSpace(status.MicrophoneName) ? "Hazır" : status.MicrophoneName)
                    : "Mikrofon kullanılamıyor";

                _diagnosticsSummary =
                    "Whisper: " + whisperState + "  |  Piper: " + piperState + "\n" +
                    "Etkin Mikrofon: " + micState + " (#" + status.SelectedMicIndex.ToString(CultureInfo.InvariantCulture) + ")";
            }
            else
            {
                _diagnosticsSummary = "CalradiaAI.Web (127.0.0.1:5187) çevrimdışı — bağımlılıklar sunucu başlayınca doğrulanır.";
            }

            _micSelectionIndex = 0;
            if (!string.IsNullOrWhiteSpace(_baseConfig.PreferredMicDeviceName))
            {
                for (var i = 1; i < _micChoices.Count; i++)
                {
                    if (string.Equals(_micChoices[i], _baseConfig.PreferredMicDeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        _micSelectionIndex = i;
                        break;
                    }
                }
            }

            SyncAllProperties();
        }

        public void SetMicTestState(bool isTesting, string messageTr)
        {
            _isTestingMic = isTesting;
            if (!string.IsNullOrWhiteSpace(messageTr))
            {
                _feedbackText = messageTr;
            }

            SyncAllProperties();
        }

        public void SetFeedback(string messageTr)
        {
            _feedbackText = messageTr ?? string.Empty;
            SyncAllProperties();
        }

        public void PopulateApiKeyStatus(bool isConfigured, string source, bool backendReachable)
        {
            if (!backendReachable)
            {
                _apiKeyStatusLabel = "Durum: Arka plan servisi çevrimdışı";
            }
            else if (isConfigured)
            {
                var sourceLabel = string.Equals(source, "EnvironmentVariable", StringComparison.OrdinalIgnoreCase)
                    ? "Geliştirici Ortam Değişkeni"
                    : "Windows Kimlik Bilgisi Yöneticisi";
                _apiKeyStatusLabel = "Durum: Yapılandırıldı (" + sourceLabel + ")";
            }
            else
            {
                _apiKeyStatusLabel = "Durum: Yapılandırılmamış — anahtarını aşağıya yapıştırıp kaydet";
            }

            SyncAllProperties();
        }

        public void SetApiKeyActionResult(bool isBusy, bool isConfigured, string source, string messageTr, bool backendReachable = true, bool clearInput = false)
        {
            _isApiKeyBusy = isBusy;
            if (clearInput)
            {
                _apiKeyInput = string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(messageTr))
            {
                _feedbackText = messageTr;
            }

            PopulateApiKeyStatus(isConfigured, source, backendReachable);
        }

        public void ExecuteSaveApiKey()
        {
            if (_isApiKeyBusy)
            {
                return;
            }

            var key = _apiKeyInput?.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                _feedbackText = "Önce Gemini API anahtarını yapıştır.";
                SyncAllProperties();
                return;
            }

            _isApiKeyBusy = true;
            _feedbackText = "API anahtarı Windows Kimlik Bilgisi Yöneticisi'ne kaydediliyor…";
            SyncAllProperties();
            _onSaveApiKey?.Invoke(key);
        }

        public void ExecuteTestApiKey()
        {
            if (_isApiKeyBusy)
            {
                return;
            }

            _isApiKeyBusy = true;
            _feedbackText = "Gemini API anahtarı test ediliyor…";
            SyncAllProperties();
            _onTestApiKey?.Invoke();
        }

        public void ExecuteDeleteApiKey()
        {
            if (_isApiKeyBusy)
            {
                return;
            }

            _isApiKeyBusy = true;
            _feedbackText = "Kayıtlı API anahtarı siliniyor…";
            SyncAllProperties();
            _onDeleteApiKey?.Invoke();
        }

        public void ExecuteToggleVoiceEnabled()
        {
            _voiceEnabled = !_voiceEnabled;
            SyncAllProperties();
        }

        public void ExecuteToggleVoiceOutput()
        {
            _voiceOutputEnabled = !_voiceOutputEnabled;
            SyncAllProperties();
        }

        public void ExecuteToggleDefaultContext()
        {
            _defaultUseCampaignContext = !_defaultUseCampaignContext;
            SyncAllProperties();
        }

        public void ExecuteCycleAdvisorMode()
        {
            _advisorModeIndex = (_advisorModeIndex + 1) % AdvisorOverlayConfig.OrderedAdvisorRoutingModes.Length;
            SyncAllProperties();
        }

        public void ExecuteCyclePttKey()
        {
            _pttKeyIndex = (_pttKeyIndex + 1) % AdvisorOverlayConfig.OrderedPushToTalkKeyChoices.Length;
            SyncAllProperties();
        }

        public void ExecuteDecreaseDuration()
        {
            _maxRecordingSeconds = Math.Max(AdvisorOverlayConfig.MinMaxRecordingSeconds, _maxRecordingSeconds - 5);
            SyncAllProperties();
        }

        public void ExecuteIncreaseDuration()
        {
            _maxRecordingSeconds = Math.Min(AdvisorOverlayConfig.MaxAllowedRecordingSeconds, _maxRecordingSeconds + 5);
            SyncAllProperties();
        }

        public void ExecuteCycleMicDevice()
        {
            if (_micChoices.Count > 1)
            {
                _micSelectionIndex = (_micSelectionIndex + 1) % _micChoices.Count;
                SyncAllProperties();
            }
        }

        public void ExecuteTestMic()
        {
            if (!_isTestingMic)
            {
                _isTestingMic = true;
                _feedbackText = "Mikrofon test ediliyor (ses Gemini'ye gönderilmez)…";
                SyncAllProperties();
                _onTestMic();
            }
        }

        public void ExecuteRefreshDependencies()
        {
            _feedbackText = "Yerel Whisper, Piper ve mikrofon bağımlılıkları denetleniyor…";
            SyncAllProperties();
            _onRefreshDependencies();
        }

        public void ExecuteResetPaths()
        {
            _whisperExePath = string.Empty;
            _whisperModelPath = string.Empty;
            _piperExePath = string.Empty;
            _piperVoicePath = string.Empty;
            _feedbackText = "Teknik yollar varsayılana sıfırlandı; uygulamak için Kaydet'e bas.";
            SyncAllProperties();
        }

        public void ExecuteSave()
        {
            if (!AdvisorOverlayConfig.IsValidPathOverride(_whisperExePath) ||
                !AdvisorOverlayConfig.IsValidPathOverride(_whisperModelPath) ||
                !AdvisorOverlayConfig.IsValidPathOverride(_piperExePath) ||
                !AdvisorOverlayConfig.IsValidPathOverride(_piperVoicePath))
            {
                _feedbackText = "Geçersiz dosya yolu karakteri tespit edildi. Yolları kontrol et.";
                SyncAllProperties();
                return;
            }

            var selectedMicName = _micSelectionIndex > 0 && _micSelectionIndex < _micChoices.Count
                ? _micChoices[_micSelectionIndex]
                : string.Empty;
            var selectedMicIndex = _micSelectionIndex > 0 ? _micSelectionIndex - 1 : -1;

            var resetPaths = string.IsNullOrWhiteSpace(_whisperExePath) &&
                             string.IsNullOrWhiteSpace(_whisperModelPath) &&
                             string.IsNullOrWhiteSpace(_piperExePath) &&
                             string.IsNullOrWhiteSpace(_piperVoicePath);

            var updated = _baseConfig.WithUpdates(
                voiceEnabled: _voiceEnabled,
                voiceOutputEnabled: _voiceOutputEnabled,
                defaultUseCampaignContext: _defaultUseCampaignContext,
                pushToTalkKeyName: CurrentPttKeyName,
                maxRecordingSeconds: _maxRecordingSeconds,
                preferredMicDeviceName: selectedMicName,
                preferredMicDeviceIndex: selectedMicIndex,
                whisperExePath: _whisperExePath.Trim(),
                whisperModelPath: _whisperModelPath.Trim(),
                piperExePath: _piperExePath.Trim(),
                piperVoicePath: _piperVoicePath.Trim(),
                advisorRoutingMode: CurrentAdvisorMode);

            _onSave(updated, resetPaths);
        }

        public void ExecuteClose() => _onClose();

        public void SyncAllProperties()
        {
            OnPropertyChangedWithValue(VoiceEnabled, nameof(VoiceEnabled));
            OnPropertyChangedWithValue(VoiceOutputEnabled, nameof(VoiceOutputEnabled));
            OnPropertyChangedWithValue(DefaultUseCampaignContext, nameof(DefaultUseCampaignContext));
            OnPropertyChangedWithValue(AdvisorModeLabel, nameof(AdvisorModeLabel));
            OnPropertyChangedWithValue(PushToTalkKeyLabel, nameof(PushToTalkKeyLabel));
            OnPropertyChangedWithValue(MaxDurationLabel, nameof(MaxDurationLabel));
            OnPropertyChangedWithValue(SelectedMicLabel, nameof(SelectedMicLabel));
            OnPropertyChangedWithValue(DiagnosticsSummaryText, nameof(DiagnosticsSummaryText));
            OnPropertyChangedWithValue(FeedbackText, nameof(FeedbackText));
            OnPropertyChangedWithValue(CanTestMic, nameof(CanTestMic));
            OnPropertyChangedWithValue(TestMicButtonText, nameof(TestMicButtonText));
            OnPropertyChangedWithValue(ApiKeyInput, nameof(ApiKeyInput));
            OnPropertyChangedWithValue(ApiKeyStatusLabel, nameof(ApiKeyStatusLabel));
            OnPropertyChangedWithValue(CanManageApiKey, nameof(CanManageApiKey));
            OnPropertyChangedWithValue(TestApiKeyButtonText, nameof(TestApiKeyButtonText));
            OnPropertyChangedWithValue(WhisperExePath, nameof(WhisperExePath));
            OnPropertyChangedWithValue(WhisperModelPath, nameof(WhisperModelPath));
            OnPropertyChangedWithValue(PiperExePath, nameof(PiperExePath));
            OnPropertyChangedWithValue(PiperVoicePath, nameof(PiperVoicePath));
        }

        private static int FindAdvisorModeIndex(string mode)
        {
            var normalized = AdvisorOverlayConfig.NormalizeAdvisorRoutingMode(mode);
            for (var i = 0; i < AdvisorOverlayConfig.OrderedAdvisorRoutingModes.Length; i++)
            {
                if (string.Equals(AdvisorOverlayConfig.OrderedAdvisorRoutingModes[i], normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private static int FindKeyIndex(string keyName)
        {
            for (var i = 0; i < AdvisorOverlayConfig.OrderedPushToTalkKeyChoices.Length; i++)
            {
                if (string.Equals(AdvisorOverlayConfig.OrderedPushToTalkKeyChoices[i], keyName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }
    }
}
