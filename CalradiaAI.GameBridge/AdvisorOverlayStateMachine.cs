using System;
using System.Globalization;
using System.Text;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Pure, TaleWorlds-free presentation state machine for the native Bannerlord advisor overlay.
    /// Coordinates typed questions (Phase 8), push-to-talk local Whisper + Gemini + Piper voice turns
    /// (Phase 10), and the unified F10 conversation timeline backed by CalradiaAI.Web's
    /// ConversationHistoryStore.
    /// </summary>
    public sealed class AdvisorOverlayStateMachine
    {
        public const int MaxQuestionLength = 1000;
        public const string DefaultWelcomeTextTr =
            "Seferinle ilgili bir soru yazıp Gönder'e bas veya bas-konuş tuşunu basılı tut.\n" +
            "Örnekler:\n" +
            "• Ordumun mevcut kompozisyonu nasıl?\n" +
            "• Ordumda hangi kültürler var?\n" +
            "• Dağ Haydutları hangi birliklere yükseltilebilir?";

        private string _toggleShortcutLabel;
        private string _pttShortcutLabel;
        private string _advisorModeSummary;
        private bool _isTextAskBusy;
        private bool _isVoiceBusy;
        private bool _isVoiceRecording;
        private bool _isVoiceSpeaking;
        private string _trackedVoiceSessionId;
        private string _lastRenderedVoiceAnswerSessionId;
        private long _lastAppliedVoiceSequence;
        private long _lastAppliedHistoryVersion;
        private bool _hasServerHistory;
        private int _historyEntryCount;
        private AdvisorChatMessageModel[] _messages;
        private int _messagesRevision;
        private string _activeModePillText;
        private string _lastModelBadgeText;

        public string TitleText { get; }
        public string SubtitleText { get; private set; }
        public string PushToTalkHintText { get; private set; }
        public string QuestionPlaceholder { get; }
        public string QuestionText { get; set; }
        public string ResponseText { get; private set; }
        public string ConnectionStatusText { get; private set; }
        public string ContextStatusText { get; private set; }
        public string ProgressStatusText { get; private set; }
        public string VoiceStatusText { get; private set; }
        public string PrivacyDisclosureText { get; private set; }
        public bool VoiceEnabled { get; private set; }
        public bool UseCampaignContext { get; private set; }
        public bool VoiceOutputEnabled { get; private set; }
        public bool BackendReachable { get; private set; }
        public bool IsPrivacyDisclosureExpanded { get; private set; }
        public bool HasPendingVoiceConfirmation { get; private set; }
        public string VoiceConfirmationPromptText { get; private set; }
        public string PendingVoiceConfirmationSessionId { get; private set; }

        public string PrivacyDisclosureHeaderText => "Veri ve Gizlilik Bilgisi";
        public string PrivacyDisclosureShortSummaryText => "Ücretsiz Gemini API · Google'a gönderilir";
        public string PrivacyDisclosureToggleText => IsPrivacyDisclosureExpanded ? "Gizle" : "Detay";
        public bool ShowPrivacyShortSummary => !IsPrivacyDisclosureExpanded;
        public string VoiceConfirmationYesText => "Evet, devam et";
        public string VoiceConfirmationNoText => "Hayır, tekrar konuş";

        public AdvisorChatMessageModel[] Messages => _messages;
        public bool HasMessages => _messages != null && _messages.Length > 0;
        public bool ShowWelcomeState => !HasMessages;
        public int MessagesRevision => _messagesRevision;
        public string ActiveModePillText => _activeModePillText;
        public string ActiveModelBadgeText => _lastModelBadgeText;
        public bool HasActiveModelBadge => !string.IsNullOrWhiteSpace(_lastModelBadgeText);

        public string CompactStatusLineText
        {
            get
            {
                var ctxShort = UseCampaignContext
                    ? (BackendReachable ? "Bağlam etkin" : "Web çevrimdışı")
                    : "Bağlam kapalı";
                var voiceShort = VoiceEnabled
                    ? (VoiceOutputEnabled ? "Ses + Piper" : "Yalnızca mikrofon")
                    : "Ses kapalı";
                return ctxShort + " · " + voiceShort + " · " + _pttShortcutLabel + " bas-konuş";
            }
        }

        public string CompactFooterHintText =>
            _toggleShortcutLabel + ": Aç/Kapat · " + _pttShortcutLabel + ": Bas-Konuş · ESC: Ses durdur / Kapat · Sorular Google Gemini API'ye gider";

        public bool IsBusy => _isTextAskBusy || _isVoiceBusy;
        public bool IsVoiceBusy => _isVoiceBusy;
        public bool IsVoiceRecording => _isVoiceRecording;
        public bool IsVoiceSpeaking => _isVoiceSpeaking;
        public bool CanSend => !IsBusy;
        public bool CanCancel => IsBusy;
        public long LastAppliedHistoryVersion => _lastAppliedHistoryVersion;
        public int HistoryEntryCount => _historyEntryCount;

        public AdvisorOverlayStateMachine(AdvisorOverlayConfig config = null)
        {
            var effectiveConfig = config ?? new AdvisorOverlayConfig();
            _toggleShortcutLabel = effectiveConfig.FormatShortcutLabel();
            _pttShortcutLabel = effectiveConfig.FormatPushToTalkShortcutLabel();
            _advisorModeSummary = FormatAdvisorModeBanner(effectiveConfig.AdvisorRoutingMode);
            _activeModePillText = "Mod: " + effectiveConfig.FormatAdvisorRoutingModeLabelTr();
            _lastModelBadgeText = string.Empty;
            _messages = Array.Empty<AdvisorChatMessageModel>();
            _messagesRevision = 0;

            TitleText = "CALRADIA AI — SEFER DANIŞMANI (" + ModIdentity.VersionTag + ")";
            VoiceEnabled = effectiveConfig.VoiceEnabled;
            UseCampaignContext = effectiveConfig.DefaultUseCampaignContext;
            VoiceOutputEnabled = effectiveConfig.VoiceOutputEnabled;
            RebuildShortcutLabels();

            QuestionPlaceholder = "Sorunu buraya yaz (ör. Ordumun mevcut kompozisyonu nasıl?)";
            QuestionText = string.Empty;
            ResponseText = DefaultWelcomeTextTr;
            ConnectionStatusText = "Bağlantı: Yerel CalradiaAI.Web durumu kontrol ediliyor…";
            ContextStatusText = UseCampaignContext
                ? "Bağlam: Canlı kampanya bağlamı etkin."
                : "Bağlam: Kampanya bağlamı kapalı (genel mod).";
            ProgressStatusText = "Hazır.";
            VoiceStatusText = VoiceEnabled ? "Ses: Hazır" : "Ses: Devre dışı";
            PrivacyDisclosureText = CompanionAdvisorClient.DefaultPrivacyNoticeTr;
            VoiceConfirmationPromptText = string.Empty;
            PendingVoiceConfirmationSessionId = string.Empty;
            BackendReachable = false;
            _trackedVoiceSessionId = string.Empty;
            _lastRenderedVoiceAnswerSessionId = string.Empty;
            _lastAppliedVoiceSequence = -1;
            _lastAppliedHistoryVersion = -1;
            _hasServerHistory = false;
            _historyEntryCount = 0;
        }

        public void ApplyConversationHistory(CompanionConversationHistoryResult history)
        {
            if (history == null || !history.BackendReachable)
            {
                return;
            }

            if (history.Version < _lastAppliedHistoryVersion)
            {
                // Ignore stale out-of-order async responses.
                return;
            }

            _hasServerHistory = true;
            _lastAppliedHistoryVersion = history.Version;
            _historyEntryCount = history.Entries.Length;

            if (history.Entries.Length == 0)
            {
                ResponseText = DefaultWelcomeTextTr;
                SetMessages(Array.Empty<AdvisorChatMessageModel>());
                return;
            }

            ResponseText = FormatConversationTimeline(history.Entries);
            SetMessages(AdvisorChatTimelineBuilder.BuildMessages(history.Entries));

            for (var i = history.Entries.Length - 1; i >= 0; i--)
            {
                if (!string.IsNullOrWhiteSpace(history.Entries[i].ModelLabelTr))
                {
                    _lastModelBadgeText = history.Entries[i].ModelLabelTr;
                    break;
                }
            }
        }

        public static string FormatConversationTimeline(CompanionConversationEntry[] entries)
        {
            if (entries == null || entries.Length == 0)
            {
                return DefaultWelcomeTextTr;
            }

            var sb = new StringBuilder(entries.Length * 256);
            for (var i = 0; i < entries.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append("\n\n────────────────────────────\n\n");
                }

                var e = entries[i];
                var sourceTag = string.IsNullOrWhiteSpace(e.Source) ? "Yazılı" : e.Source;
                var stageBadge = FormatStageBadge(e);
                var hasModelBadge = !string.IsNullOrWhiteSpace(e.ModelLabelTr);
                var isCompleted = string.Equals(e.Stage, "Completed", StringComparison.OrdinalIgnoreCase);

                sb.Append('[');
                sb.Append(sourceTag);
                if (hasModelBadge)
                {
                    sb.Append(" · ");
                    sb.Append(e.ModelLabelTr);
                }

                if (!string.IsNullOrWhiteSpace(stageBadge) && !(isCompleted && hasModelBadge))
                {
                    sb.Append(" · ");
                    sb.Append(stageBadge);
                }

                if (e.ElapsedMilliseconds > 0 && isCompleted)
                {
                    var sec = e.ElapsedMilliseconds / 1000.0;
                    sb.Append(" · ");
                    sb.Append(sec.ToString("F2", CultureInfo.InvariantCulture));
                    sb.Append(" sn");
                }

                sb.Append(']');

                if (!string.IsNullOrWhiteSpace(e.UserQuestion))
                {
                    sb.Append("\nSen: ");
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(e.UserQuestion));
                }

                if (!string.IsNullOrWhiteSpace(e.ResolutionSummaryTr))
                {
                    sb.Append('\n');
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(e.ResolutionSummaryTr));
                }

                if (!string.IsNullOrWhiteSpace(e.AssistantResponse))
                {
                    sb.Append("\n\nDanışman:\n");
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(e.AssistantResponse));
                }
                else if (string.Equals(e.Stage, "Failed", StringComparison.OrdinalIgnoreCase))
                {
                    var errText = string.IsNullOrWhiteSpace(e.ErrorMessageTr) ? e.StatusLabelTr : e.ErrorMessageTr;
                    sb.Append("\nHata");
                    if (!string.IsNullOrWhiteSpace(e.ErrorStage))
                    {
                        sb.Append(" (");
                        sb.Append(TranslateErrorStageTr(e.ErrorStage));
                        sb.Append(')');
                    }

                    sb.Append(": ");
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(errText));
                }
                else if (!string.IsNullOrWhiteSpace(e.StatusLabelTr))
                {
                    sb.Append("\nDurum: ");
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(e.StatusLabelTr));
                }

                if (!string.IsNullOrWhiteSpace(e.TtsWarningTr))
                {
                    sb.Append("\nSes uyarısı: ");
                    sb.Append(InGameMarkdownFormatter.FormatForOverlay(e.TtsWarningTr));
                }
            }

            return sb.ToString();
        }

        public void ApplyConfigUpdate(AdvisorOverlayConfig config)
        {
            if (config == null)
            {
                return;
            }

            _toggleShortcutLabel = config.FormatShortcutLabel();
            _pttShortcutLabel = config.FormatPushToTalkShortcutLabel();
            _advisorModeSummary = FormatAdvisorModeBanner(config.AdvisorRoutingMode);
            _activeModePillText = "Mod: " + config.FormatAdvisorRoutingModeLabelTr();
            VoiceEnabled = config.VoiceEnabled;
            RebuildShortcutLabels();

            if (!IsBusy)
            {
                VoiceOutputEnabled = config.VoiceOutputEnabled;
                UseCampaignContext = config.DefaultUseCampaignContext;
                ContextStatusText = UseCampaignContext
                    ? "Bağlam: Canlı kampanya bağlamı etkin."
                    : "Bağlam: Kampanya bağlamı kapalı (genel mod).";
                if (!VoiceEnabled)
                {
                    VoiceStatusText = "Ses: Devre dışı";
                }
            }
        }

        public void ToggleCampaignContext()
        {
            if (IsBusy)
            {
                return;
            }

            UseCampaignContext = !UseCampaignContext;
            ContextStatusText = UseCampaignContext
                ? "Bağlam: Canlı kampanya bağlamı etkin."
                : "Bağlam: Kampanya bağlamı kapalı (genel mod).";
        }

        public void TogglePrivacyDisclosure()
        {
            IsPrivacyDisclosureExpanded = !IsPrivacyDisclosureExpanded;
        }

        public void ToggleVoiceOutput()
        {
            if (IsBusy)
            {
                return;
            }

            VoiceOutputEnabled = !VoiceOutputEnabled;
            ProgressStatusText = VoiceOutputEnabled
                ? "Sesli yanıt (Piper) açıldı."
                : "Sesli yanıt (Piper) kapatıldı (yalnızca metin).";
        }

        public void ApplyStatusResult(CompanionAdvisorStatusResult status)
        {
            if (status == null)
            {
                return;
            }

            BackendReachable = status.BackendReachable;
            PrivacyDisclosureText = string.IsNullOrWhiteSpace(status.PrivacyNoticeTr)
                ? CompanionAdvisorClient.DefaultPrivacyNoticeTr
                : status.PrivacyNoticeTr;

            if (!status.BackendReachable)
            {
                ConnectionStatusText = "Bağlantı: Çevrimdışı — " + status.StatusMessageTr;
                ContextStatusText = "Bağlam: " + status.ContextStatusLabelTr;
                if (!_isVoiceBusy)
                {
                    VoiceStatusText = "Ses: Web bağlantısı yok";
                }

                if (!IsBusy)
                {
                    ProgressStatusText = "CalradiaAI.Web (127.0.0.1:5187) bekleniyor.";
                }
                return;
            }

            ConnectionStatusText = status.IsReady
                ? "Bağlantı: Hazır (" + status.ProviderName + " / " + status.ModelName + ") — " + status.StatusMessageTr
                : "Bağlantı: Yapılandırma uyarısı — " + status.StatusMessageTr;

            ContextStatusText = UseCampaignContext
                ? "Bağlam: " + status.ContextStatusLabelTr
                : "Bağlam: Kampanya bağlamı kapalı (genel mod).";

            if (!IsBusy)
            {
                ProgressStatusText = status.IsReady
                    ? "Hazır. Yeni soru sorabilirsin."
                    : "GEMINI_API_KEY ayarlandıktan sonra soru gönderebilirsin.";
            }
        }

        public bool TryBeginAsk(out string normalizedQuestion, out bool useCampaignContext, out string validationErrorTr)
        {
            normalizedQuestion = string.Empty;
            useCampaignContext = UseCampaignContext;
            validationErrorTr = string.Empty;

            if (IsBusy)
            {
                validationErrorTr = "Devam eden bir istek var; önce iptal et veya tamamlanmasını bekle.";
                return false;
            }

            var trimmed = QuestionText == null ? string.Empty : QuestionText.Trim();
            if (trimmed.Length == 0)
            {
                validationErrorTr = "Önce bir soru yaz.";
                ProgressStatusText = validationErrorTr;
                return false;
            }

            if (trimmed.Length > MaxQuestionLength)
            {
                validationErrorTr = "Soru en fazla " + MaxQuestionLength.ToString(CultureInfo.InvariantCulture) + " karakter olabilir.";
                ProgressStatusText = validationErrorTr;
                return false;
            }

            _isTextAskBusy = true;
            normalizedQuestion = trimmed;
            ProgressStatusText = "Danışman düşünüyor…";

            if (!_hasServerHistory)
            {
                var pendingList = new System.Collections.Generic.List<AdvisorChatMessageModel>(_messages.Length + 2);
                pendingList.AddRange(_messages);
                var localKey = "local-" + (_messagesRevision + 1).ToString(CultureInfo.InvariantCulture);
                pendingList.Add(new AdvisorChatMessageModel(
                    localKey + ":user",
                    isUserMessage: true,
                    isPending: false,
                    isError: false,
                    senderLabel: "Sen",
                    badgeText: "Yazılı",
                    timingText: string.Empty,
                    bodyText: InGameMarkdownFormatter.FormatUserQuestion(trimmed)));
                pendingList.Add(new AdvisorChatMessageModel(
                    localKey + ":assistant",
                    isUserMessage: false,
                    isPending: true,
                    isError: false,
                    senderLabel: "Danışman",
                    badgeText: "Danışman düşünüyor",
                    timingText: string.Empty,
                    bodyText: "Danışman düşünüyor…"));
                SetMessages(pendingList.ToArray());
            }

            return true;
        }

        public void ApplyAskResult(string askedQuestion, CompanionAdvisorAskResult result)
        {
            _isTextAskBusy = false;

            if (result == null)
            {
                ProgressStatusText = "Yanıt alınamadı.";
                if (!_hasServerHistory)
                {
                    ResponseText = "Beklenmeyen bir hata oluştu; yanıt alınamadı.";
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.PrivacyNoticeTr))
            {
                PrivacyDisclosureText = result.PrivacyNoticeTr;
            }

            if (!string.IsNullOrWhiteSpace(result.ContextStatusLabelTr))
            {
                ContextStatusText = "Bağlam: " + result.ContextStatusLabelTr;
            }

            if (!result.Succeeded)
            {
                ProgressStatusText = "İstek başarısız oldu.";
                if (!_hasServerHistory)
                {
                    ResponseText = "Hata:\n" + InGameMarkdownFormatter.FormatForOverlay(result.ErrorMessageTr);
                    ReplaceTrailingPendingAssistant(
                        isError: true,
                        badgeText: "Hata",
                        timingText: string.Empty,
                        bodyText: InGameMarkdownFormatter.FormatForOverlay(result.ErrorMessageTr));
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.ModelLabelTr))
            {
                _lastModelBadgeText = result.ModelLabelTr;
            }

            var seconds = result.ElapsedMilliseconds / 1000.0;
            var modelPrefix = string.IsNullOrWhiteSpace(result.ModelLabelTr)
                ? "Yanıt hazır"
                : result.ModelLabelTr;
            ProgressStatusText = modelPrefix + " · " +
                                 seconds.ToString("F2", CultureInfo.InvariantCulture) + " sn";

            if (!_hasServerHistory)
            {
                var formattedAnswer = InGameMarkdownFormatter.FormatForOverlay(result.Answer);
                var safeQuestion = InGameMarkdownFormatter.FormatUserQuestion(askedQuestion);
                ResponseText = "Soru:\n" + safeQuestion + "\n\nDanışman:\n" + formattedAnswer;
                ReplaceTrailingPendingAssistant(
                    isError: false,
                    badgeText: string.IsNullOrWhiteSpace(result.ModelLabelTr) ? "Danışman" : result.ModelLabelTr,
                    timingText: seconds.ToString("F2", CultureInfo.InvariantCulture) + " sn",
                    bodyText: InGameMarkdownFormatter.FormatChatResponse(result.Answer));
            }

            QuestionText = string.Empty;
        }

        public bool TryBeginVoiceRecording(out bool useCampaignContext, out bool speakAnswer)
        {
            useCampaignContext = UseCampaignContext;
            speakAnswer = VoiceOutputEnabled;

            if (!VoiceEnabled || IsBusy)
            {
                return false;
            }

            _isVoiceBusy = true;
            _isVoiceRecording = true;
            _isVoiceSpeaking = false;
            _trackedVoiceSessionId = string.Empty;
            VoiceStatusText = "Ses: Dinleniyor";
            ProgressStatusText = "Dinleniyor…";
            return true;
        }

        public void ApplyVoiceStartResult(CompanionVoiceActionResult result)
        {
            if (result == null || !result.BackendReachable)
            {
                _isVoiceBusy = false;
                _isVoiceRecording = false;
                _isVoiceSpeaking = false;
                _trackedVoiceSessionId = string.Empty;
                VoiceStatusText = "Ses: Web bağlantısı yok";
                ProgressStatusText = "Web bağlantısı yok";
                return;
            }

            if (!result.Accepted)
            {
                _isVoiceBusy = false;
                _isVoiceRecording = false;
                _isVoiceSpeaking = false;
                _trackedVoiceSessionId = string.Empty;
                var label = string.IsNullOrWhiteSpace(result.StatusLabelTr)
                    ? (string.IsNullOrWhiteSpace(result.ErrorMessageTr) ? "Ses kaydı başlatılamadı" : result.ErrorMessageTr)
                    : result.StatusLabelTr;
                VoiceStatusText = "Ses: " + label;
                ProgressStatusText = string.IsNullOrWhiteSpace(result.ErrorMessageTr) ? label : result.ErrorMessageTr;
                return;
            }

            _trackedVoiceSessionId = result.SessionId ?? string.Empty;
            _isVoiceBusy = true;
            _isVoiceRecording = string.Equals(result.State, "Recording", StringComparison.OrdinalIgnoreCase);
            VoiceStatusText = "Ses: " + (string.IsNullOrWhiteSpace(result.StatusLabelTr) ? "Dinleniyor" : result.StatusLabelTr);
            ProgressStatusText = _isVoiceRecording ? "Dinleniyor…" : result.StatusLabelTr;
        }

        public void MarkVoiceStopping()
        {
            if (!_isVoiceBusy)
            {
                return;
            }

            _isVoiceRecording = false;
            VoiceStatusText = "Ses: Kayıt durduruluyor";
            ProgressStatusText = "Ses kaydı tamamlandı, işleniyor…";
        }

        public void ApplyVoiceStatusResult(CompanionVoiceStatusResult status)
        {
            if (status == null)
            {
                return;
            }

            if (!status.BackendReachable)
            {
                _isVoiceBusy = false;
                _isVoiceRecording = false;
                _isVoiceSpeaking = false;
                VoiceStatusText = "Ses: Web bağlantısı yok";
                if (!_isTextAskBusy)
                {
                    ProgressStatusText = "Web bağlantısı yok";
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(status.PrivacyNoticeTr))
            {
                PrivacyDisclosureText = status.PrivacyNoticeTr;
            }

            var isTrackedTurn = !string.IsNullOrWhiteSpace(_trackedVoiceSessionId) &&
                                string.Equals(_trackedVoiceSessionId, status.SessionId, StringComparison.Ordinal);

            if (status.IsBusy)
            {
                _isVoiceBusy = true;
                _isVoiceRecording = status.IsRecording;
                _isVoiceSpeaking = string.Equals(status.State, "Speaking", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(status.SessionId))
                {
                    _trackedVoiceSessionId = status.SessionId;
                    isTrackedTurn = true;
                }

                VoiceStatusText = "Ses: " + status.StatusLabelTr;
                ProgressStatusText = status.StatusLabelTr + "…";

                if (isTrackedTurn && !string.IsNullOrWhiteSpace(status.Answer))
                {
                    RenderVoiceAnswerIfNew(status);
                }

                _lastAppliedVoiceSequence = status.Sequence;
                return;
            }

            var wasVoiceBusy = _isVoiceBusy;
            _isVoiceBusy = false;
            _isVoiceRecording = false;
            _isVoiceSpeaking = false;

            if (status.ConfirmationRequired &&
                string.Equals(status.State, "AwaitingConfirmation", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(status.ConfirmationPromptTr))
            {
                HasPendingVoiceConfirmation = true;
                VoiceConfirmationPromptText = status.ConfirmationPromptTr;
                PendingVoiceConfirmationSessionId = !string.IsNullOrWhiteSpace(status.PendingConfirmationSessionId)
                    ? status.PendingConfirmationSessionId
                    : status.SessionId;
                VoiceStatusText = "Ses: Onay bekleniyor";
                ProgressStatusText = status.ConfirmationPromptTr;
                _lastAppliedVoiceSequence = status.Sequence;
                return;
            }

            HasPendingVoiceConfirmation = false;
            VoiceConfirmationPromptText = string.Empty;
            PendingVoiceConfirmationSessionId = string.Empty;

            if (string.Equals(status.State, "Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                VoiceStatusText = "Ses: İptal edildi";
                if (wasVoiceBusy || isTrackedTurn)
                {
                    ProgressStatusText = "İptal edildi";
                }

                _trackedVoiceSessionId = string.Empty;
                _lastAppliedVoiceSequence = status.Sequence;
                return;
            }

            if (string.Equals(status.State, "Error", StringComparison.OrdinalIgnoreCase))
            {
                var label = string.IsNullOrWhiteSpace(status.StatusLabelTr) ? "Ses hatası" : status.StatusLabelTr;
                VoiceStatusText = "Ses: " + label;
                if (wasVoiceBusy || isTrackedTurn)
                {
                    var errorText = string.IsNullOrWhiteSpace(status.ErrorMessageTr) ? label : status.ErrorMessageTr;
                    ProgressStatusText = errorText;
                    if (!string.IsNullOrWhiteSpace(status.ContextStatusLabelTr))
                    {
                        ContextStatusText = "Bağlam: " + status.ContextStatusLabelTr;
                    }

                    if (!_hasServerHistory)
                    {
                        ResponseText = "Ses Hatası:\n" + InGameMarkdownFormatter.FormatForOverlay(errorText);
                    }
                }

                _trackedVoiceSessionId = string.Empty;
                _lastAppliedVoiceSequence = status.Sequence;
                return;
            }

            if ((wasVoiceBusy || isTrackedTurn) && !string.IsNullOrWhiteSpace(status.Answer))
            {
                RenderVoiceAnswerIfNew(status);
                var seconds = status.ElapsedMilliseconds / 1000.0;
                var summary = "Gemini Helium yanıtı alındı (" +
                              seconds.ToString("F2", CultureInfo.InvariantCulture) + " sn)";
                if (!string.IsNullOrWhiteSpace(status.TtsWarningTr))
                {
                    summary += " · " + status.TtsWarningTr;
                    VoiceStatusText = "Ses: " + status.TtsWarningTr;
                }
                else
                {
                    VoiceStatusText = "Ses: Hazır";
                }

                ProgressStatusText = summary + ".";
                _trackedVoiceSessionId = string.Empty;
                _lastAppliedVoiceSequence = status.Sequence;
                return;
            }

            if (status.Sequence != _lastAppliedVoiceSequence || !wasVoiceBusy)
            {
                VoiceStatusText = FormatIdleVoiceReadiness(status);
                _lastAppliedVoiceSequence = status.Sequence;
            }
        }

        public void MarkPlaybackStopped()
        {
            _isVoiceBusy = false;
            _isVoiceRecording = false;
            _isVoiceSpeaking = false;
            _trackedVoiceSessionId = string.Empty;
            VoiceStatusText = "Ses: Hazır";
            ProgressStatusText = "Seslendirme durduruldu.";
        }

        public void MarkCancelled()
        {
            _isTextAskBusy = false;
            _isVoiceBusy = false;
            _isVoiceRecording = false;
            _isVoiceSpeaking = false;
            HasPendingVoiceConfirmation = false;
            VoiceConfirmationPromptText = string.Empty;
            PendingVoiceConfirmationSessionId = string.Empty;
            _trackedVoiceSessionId = string.Empty;
            VoiceStatusText = "Ses: İptal edildi";
            ProgressStatusText = "İstek iptal edildi.";
        }

        public void ClearPendingVoiceConfirmation()
        {
            HasPendingVoiceConfirmation = false;
            VoiceConfirmationPromptText = string.Empty;
            PendingVoiceConfirmationSessionId = string.Empty;
        }

        public void MarkHistoryCleared(bool backendCleared)
        {
            if (!IsBusy)
            {
                ResponseText = DefaultWelcomeTextTr;
                _historyEntryCount = 0;
                _lastModelBadgeText = string.Empty;
                SetMessages(Array.Empty<AdvisorChatMessageModel>());
            }

            ProgressStatusText = backendCleared
                ? (IsBusy ? "Önceki sohbet geçmişi temizlendi (etkin işlem sürüyor)." : "Sohbet geçmişi temizlendi.")
                : "Ekran temizlendi (yerel sunucuya ulaşılamadı).";
        }

        private void SetMessages(AdvisorChatMessageModel[] next)
        {
            _messages = next ?? Array.Empty<AdvisorChatMessageModel>();
            _messagesRevision++;
        }

        private void ReplaceTrailingPendingAssistant(bool isError, string badgeText, string timingText, string bodyText)
        {
            if (_messages.Length > 0 && _messages[_messages.Length - 1].IsPending && _messages[_messages.Length - 1].IsAssistantMessage)
            {
                var copy = new AdvisorChatMessageModel[_messages.Length];
                Array.Copy(_messages, copy, _messages.Length);
                var prev = copy[copy.Length - 1];
                copy[copy.Length - 1] = new AdvisorChatMessageModel(
                    prev.Key,
                    isUserMessage: false,
                    isPending: false,
                    isError: isError,
                    senderLabel: "Danışman",
                    badgeText: badgeText,
                    timingText: timingText,
                    bodyText: bodyText);
                SetMessages(copy);
            }
        }

        private void RebuildShortcutLabels()
        {
            SubtitleText = _advisorModeSummary + " · Panel: " + _toggleShortcutLabel +
                           " · Bas-konuş: " + _pttShortcutLabel + " · Kapat: ESC";
            PushToTalkHintText = VoiceEnabled
                ? "Bas-konuş: " + _pttShortcutLabel + " basılı tut · Bırakınca sor"
                : "Sesli etkileşim Ayarlar'dan devre dışı bırakıldı";
        }

        private static string FormatAdvisorModeBanner(string routingMode)
        {
            var normalized = AdvisorOverlayConfig.NormalizeAdvisorRoutingMode(routingMode);
            if (string.Equals(normalized, "Gemma26BOnly", StringComparison.OrdinalIgnoreCase))
            {
                return "Gemma 4 26B";
            }

            if (string.Equals(normalized, "FlashLiteOnly", StringComparison.OrdinalIgnoreCase))
            {
                return "Flash-Lite";
            }

            return "Gemma 4 26B + Flash-Lite";
        }

        private void RenderVoiceAnswerIfNew(CompanionVoiceStatusResult status)
        {
            if (!string.IsNullOrWhiteSpace(status.ContextStatusLabelTr))
            {
                ContextStatusText = "Bağlam: " + status.ContextStatusLabelTr;
            }

            if (_hasServerHistory)
            {
                return;
            }

            var sessionKey = string.IsNullOrWhiteSpace(status.SessionId)
                ? status.Sequence.ToString(CultureInfo.InvariantCulture)
                : status.SessionId;
            if (string.Equals(_lastRenderedVoiceAnswerSessionId, sessionKey, StringComparison.Ordinal))
            {
                return;
            }

            _lastRenderedVoiceAnswerSessionId = sessionKey;
            var formattedAnswer = InGameMarkdownFormatter.FormatForOverlay(status.Answer);
            var safeQuestion = InGameMarkdownFormatter.FormatForOverlay(status.Transcript);
            ResponseText = string.IsNullOrWhiteSpace(safeQuestion)
                ? "Danışman:\n" + formattedAnswer
                : "Sesli Soru:\n" + safeQuestion + "\n\nDanışman:\n" + formattedAnswer;
        }

        private string FormatIdleVoiceReadiness(CompanionVoiceStatusResult status)
        {
            if (!VoiceEnabled)
            {
                return "Ses: Devre dışı";
            }

            if (!status.WhisperAvailable)
            {
                var detail = string.IsNullOrWhiteSpace(status.WhisperStatusTr)
                    ? "Whisper modeli bulunamadı"
                    : status.WhisperStatusTr;
                return "Ses: " + detail;
            }

            if (!status.MicrophoneAvailable)
            {
                return "Ses: Mikrofon kullanılamıyor";
            }

            if (!string.IsNullOrWhiteSpace(status.TtsWarningTr))
            {
                return "Ses: " + status.TtsWarningTr;
            }

            var micShort = string.IsNullOrWhiteSpace(status.MicrophoneName)
                ? string.Empty
                : " · " + ShortenMicName(status.MicrophoneName);

            if (VoiceOutputEnabled && !status.PiperAvailable)
            {
                return "Ses: Hazır (" + _pttShortcutLabel + ", Piper kullanılamıyor)";
            }

            return "Ses: Hazır (" + _pttShortcutLabel + ")" + micShort;
        }

        private static string FormatStageBadge(CompanionConversationEntry entry)
        {
            if (string.Equals(entry.Stage, "Recording", StringComparison.OrdinalIgnoreCase)) return "Dinleniyor";
            if (string.Equals(entry.Stage, "ProcessingAudio", StringComparison.OrdinalIgnoreCase)) return "Ses işleniyor";
            if (string.Equals(entry.Stage, "Transcribing", StringComparison.OrdinalIgnoreCase)) return "Metne dönüştürülüyor";
            if (string.Equals(entry.Stage, "Thinking", StringComparison.OrdinalIgnoreCase)) return "Danışman düşünüyor";
            if (string.Equals(entry.Stage, "Speaking", StringComparison.OrdinalIgnoreCase)) return "Seslendiriliyor";
            if (string.Equals(entry.Stage, "Completed", StringComparison.OrdinalIgnoreCase)) return "Yanıt hazır";
            if (string.Equals(entry.Stage, "Failed", StringComparison.OrdinalIgnoreCase)) return "Başarısız";
            if (string.Equals(entry.Stage, "Cancelled", StringComparison.OrdinalIgnoreCase)) return "İptal edildi";
            return entry.StatusLabelTr;
        }

        private static string TranslateErrorStageTr(string stage)
        {
            if (string.Equals(stage, "Recording", StringComparison.OrdinalIgnoreCase)) return "Kayıt";
            if (string.Equals(stage, "AudioValidation", StringComparison.OrdinalIgnoreCase)) return "Ses Doğrulama";
            if (string.Equals(stage, "Whisper", StringComparison.OrdinalIgnoreCase)) return "Whisper";
            if (string.Equals(stage, "Advisor", StringComparison.OrdinalIgnoreCase)) return "Danışman";
            if (string.Equals(stage, "Piper", StringComparison.OrdinalIgnoreCase)) return "Piper";
            return stage;
        }

        private static string ShortenMicName(string mic)
        {
            var trimmed = mic.Trim();
            return trimmed.Length > 28 ? trimmed.Substring(0, 25) + "..." : trimmed;
        }
    }
}
