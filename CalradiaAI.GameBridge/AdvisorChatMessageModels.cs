using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Pure, TaleWorlds-free data model representing one visual chat bubble in the redesigned
    /// native Bannerlord F10 conversation timeline.
    /// </summary>
    public sealed class AdvisorChatMessageModel
    {
        public string Key { get; }
        public bool IsUserMessage { get; }
        public bool IsAssistantMessage => !IsUserMessage;
        public bool IsPending { get; }
        public bool IsError { get; }
        public string SenderLabel { get; }
        public string BadgeText { get; }
        public string TimingText { get; }
        public string BodyText { get; }
        public string MetaNoteText { get; }
        public string WarningNoteText { get; }

        public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeText);
        public bool HasTiming => !string.IsNullOrWhiteSpace(TimingText);
        public bool HasMetaNote => !string.IsNullOrWhiteSpace(MetaNoteText);
        public bool HasWarningNote => !string.IsNullOrWhiteSpace(WarningNoteText);

        public AdvisorChatMessageModel(
            string key,
            bool isUserMessage,
            bool isPending,
            bool isError,
            string senderLabel,
            string badgeText,
            string timingText,
            string bodyText,
            string metaNoteText = "",
            string warningNoteText = "")
        {
            Key = key ?? string.Empty;
            IsUserMessage = isUserMessage;
            IsPending = isPending;
            IsError = isError;
            SenderLabel = senderLabel ?? string.Empty;
            BadgeText = badgeText ?? string.Empty;
            TimingText = timingText ?? string.Empty;
            BodyText = bodyText ?? string.Empty;
            MetaNoteText = metaNoteText ?? string.Empty;
            WarningNoteText = warningNoteText ?? string.Empty;
        }
    }

    /// <summary>
    /// Converts server ConversationHistoryStore entries into clean, deduplicated chronological
    /// chat bubbles (user message + assistant response) for the native F10 Gauntlet ListPanel.
    /// Preserves raw user Unicode text verbatim and keeps model/status badges restrained.
    /// </summary>
    public static class AdvisorChatTimelineBuilder
    {
        public static AdvisorChatMessageModel[] BuildMessages(CompanionConversationEntry[] entries)
        {
            if (entries == null || entries.Length == 0)
            {
                return Array.Empty<AdvisorChatMessageModel>();
            }

            var messages = new List<AdvisorChatMessageModel>(entries.Length * 2);
            for (var i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                if (e == null)
                {
                    continue;
                }

                var id = string.IsNullOrWhiteSpace(e.InteractionId)
                    ? "msg-" + i.ToString(CultureInfo.InvariantCulture)
                    : e.InteractionId;
                var sourceLabel = string.IsNullOrWhiteSpace(e.Source) ? "Yazılı" : e.Source;
                var isCompleted = string.Equals(e.Stage, "Completed", StringComparison.OrdinalIgnoreCase);
                var isFailed = string.Equals(e.Stage, "Failed", StringComparison.OrdinalIgnoreCase);
                var isCancelled = string.Equals(e.Stage, "Cancelled", StringComparison.OrdinalIgnoreCase);
                var isPending = !isCompleted && !isFailed && !isCancelled;

                // 1. User message bubble (preserving raw transcript verbatim and displaying normalized interpretation separately)
                var rawDisplay = !string.IsNullOrWhiteSpace(e.RawTranscript) ? e.RawTranscript : e.UserQuestion;
                if (!string.IsNullOrWhiteSpace(rawDisplay))
                {
                    var body = InGameMarkdownFormatter.FormatUserQuestion(rawDisplay);
                    if (!string.IsNullOrWhiteSpace(e.NormalizedInterpretation) &&
                        !string.Equals(e.NormalizedInterpretation.Trim(), rawDisplay.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        body += "\nCalradiaAI'nin anladığı: " + InGameMarkdownFormatter.FormatUserQuestion(e.NormalizedInterpretation);
                    }

                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":user",
                        isUserMessage: true,
                        isPending: false,
                        isError: false,
                        senderLabel: "Sen",
                        badgeText: sourceLabel,
                        timingText: string.Empty,
                        bodyText: body));
                }
                else if (isPending)
                {
                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":user",
                        isUserMessage: true,
                        isPending: true,
                        isError: false,
                        senderLabel: "Sen",
                        badgeText: sourceLabel,
                        timingText: string.Empty,
                        bodyText: FormatRestrainedStageTr(e.Stage) + "…"));
                }

                // 2. Assistant bubble (completed answer, active thinking indicator, error, or cancellation)
                var hasAnswer = !string.IsNullOrWhiteSpace(e.AssistantResponse);
                var timing = e.ElapsedMilliseconds > 0 && (isCompleted || hasAnswer)
                    ? (e.ElapsedMilliseconds / 1000.0).ToString("F2", CultureInfo.InvariantCulture) + " sn"
                    : string.Empty;

                if (hasAnswer)
                {
                    var badge = !string.IsNullOrWhiteSpace(e.ModelLabelTr)
                        ? e.ModelLabelTr
                        : (isPending ? FormatRestrainedStageTr(e.Stage) : "Danışman");

                    var metaNote = FormatCompactMetaNote(e.ResolutionSummaryTr);
                    var warningNote = !string.IsNullOrWhiteSpace(e.TtsWarningTr)
                        ? "Ses: " + InGameMarkdownFormatter.FormatForOverlay(e.TtsWarningTr)
                        : string.Empty;

                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":assistant",
                        isUserMessage: false,
                        isPending: isPending,
                        isError: false,
                        senderLabel: "Danışman",
                        badgeText: badge,
                        timingText: timing,
                        bodyText: InGameMarkdownFormatter.FormatChatResponse(e.AssistantResponse),
                        metaNoteText: metaNote,
                        warningNoteText: warningNote));
                }
                else if (isFailed)
                {
                    var errText = string.IsNullOrWhiteSpace(e.ErrorMessageTr) ? e.StatusLabelTr : e.ErrorMessageTr;
                    var stageBadge = string.IsNullOrWhiteSpace(e.ErrorStage)
                        ? "Hata"
                        : "Hata · " + TranslateErrorStageTr(e.ErrorStage);

                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":assistant",
                        isUserMessage: false,
                        isPending: false,
                        isError: true,
                        senderLabel: "Danışman",
                        badgeText: stageBadge,
                        timingText: string.Empty,
                        bodyText: InGameMarkdownFormatter.FormatForOverlay(errText)));
                }
                else if (isCancelled)
                {
                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":assistant",
                        isUserMessage: false,
                        isPending: false,
                        isError: false,
                        senderLabel: "Danışman",
                        badgeText: "İptal edildi",
                        timingText: string.Empty,
                        bodyText: "İşlem iptal edildi."));
                }
                else if (string.Equals(e.Stage, "AwaitingConfirmation", StringComparison.OrdinalIgnoreCase))
                {
                    var prompt = string.IsNullOrWhiteSpace(e.ConfirmationPromptTr)
                        ? e.StatusLabelTr
                        : e.ConfirmationPromptTr;
                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":assistant",
                        isUserMessage: false,
                        isPending: true,
                        isError: false,
                        senderLabel: "Danışman",
                        badgeText: "Onay bekleniyor",
                        timingText: string.Empty,
                        bodyText: InGameMarkdownFormatter.FormatForOverlay(prompt)));
                }
                else if (!string.IsNullOrWhiteSpace(e.UserQuestion))
                {
                    // Question already shown above; show ONE clean restrained status line on the assistant bubble.
                    var stageText = FormatRestrainedStageTr(e.Stage);
                    messages.Add(new AdvisorChatMessageModel(
                        key: id + ":assistant",
                        isUserMessage: false,
                        isPending: true,
                        isError: false,
                        senderLabel: "Danışman",
                        badgeText: stageText,
                        timingText: string.Empty,
                        bodyText: stageText + "…",
                        metaNoteText: FormatCompactMetaNote(e.ResolutionSummaryTr)));
                }
            }

            return messages.ToArray();
        }

        public static string FormatRestrainedStageTr(string stage)
        {
            if (string.Equals(stage, "Recording", StringComparison.OrdinalIgnoreCase)) return "Dinleniyor";
            if (string.Equals(stage, "ProcessingAudio", StringComparison.OrdinalIgnoreCase)) return "Ses işleniyor";
            if (string.Equals(stage, "Transcribing", StringComparison.OrdinalIgnoreCase)) return "Metne dönüştürülüyor";
            if (string.Equals(stage, "AwaitingConfirmation", StringComparison.OrdinalIgnoreCase)) return "Onay bekleniyor";
            if (string.Equals(stage, "Thinking", StringComparison.OrdinalIgnoreCase)) return "Danışman düşünüyor";
            if (string.Equals(stage, "Speaking", StringComparison.OrdinalIgnoreCase)) return "Yanıt seslendiriliyor";
            if (string.Equals(stage, "Completed", StringComparison.OrdinalIgnoreCase)) return "Yanıt hazır";
            if (string.Equals(stage, "Failed", StringComparison.OrdinalIgnoreCase)) return "Başarısız";
            if (string.Equals(stage, "Cancelled", StringComparison.OrdinalIgnoreCase)) return "İptal edildi";
            return "Yanıt hazırlanıyor";
        }

        private static string FormatCompactMetaNote(string resolutionSummaryTr)
        {
            if (string.IsNullOrWhiteSpace(resolutionSummaryTr))
            {
                return string.Empty;
            }

            var cleaned = InGameMarkdownFormatter.FormatForOverlay(resolutionSummaryTr);
            if (cleaned.Length > 180)
            {
                return cleaned.Substring(0, 177) + "…";
            }

            return cleaned;
        }

        private static string TranslateErrorStageTr(string stage)
        {
            if (string.Equals(stage, "Recording", StringComparison.OrdinalIgnoreCase)) return "Kayıt";
            if (string.Equals(stage, "AudioValidation", StringComparison.OrdinalIgnoreCase)) return "Ses";
            if (string.Equals(stage, "Whisper", StringComparison.OrdinalIgnoreCase)) return "Whisper";
            if (string.Equals(stage, "SpeechRecovery", StringComparison.OrdinalIgnoreCase)) return "Konuşma Anlama";
            if (string.Equals(stage, "Advisor", StringComparison.OrdinalIgnoreCase)) return "Danışman";
            if (string.Equals(stage, "Piper", StringComparison.OrdinalIgnoreCase)) return "Piper";
            return stage;
        }
    }
}
