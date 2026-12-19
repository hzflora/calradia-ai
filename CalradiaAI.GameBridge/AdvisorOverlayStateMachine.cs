using System;
using System.Globalization;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Pure, TaleWorlds-free presentation state machine for the native Bannerlord advisor overlay.
    /// Guarantees predictable Turkish status labels, validation, busy/cancel transitions,
    /// Markdown formatting, and Gemini free-tier privacy disclosure across UI and automated tests.
    /// </summary>
    public sealed class AdvisorOverlayStateMachine
    {
        public const int MaxQuestionLength = 1000;
        public const string DefaultWelcomeTextTr =
            "Seferinle ilgili bir soru yazıp Gönder'e bas.\n" +
            "Örnekler:\n" +
            "• Ordumun mevcut kompozisyonu nasıl?\n" +
            "• Ordumda hangi kültürler var?\n" +
            "• Dağ Haydutları hangi birliklere yükseltilebilir?";

        public string TitleText { get; }
        public string SubtitleText { get; }
        public string QuestionPlaceholder { get; }
        public string QuestionText { get; set; }
        public string ResponseText { get; private set; }
        public string ConnectionStatusText { get; private set; }
        public string ContextStatusText { get; private set; }
        public string ProgressStatusText { get; private set; }
        public string PrivacyDisclosureText { get; private set; }
        public bool UseCampaignContext { get; private set; }
        public bool IsBusy { get; private set; }
        public bool BackendReachable { get; private set; }

        public bool CanSend => !IsBusy;
        public bool CanCancel => IsBusy;

        public AdvisorOverlayStateMachine(AdvisorOverlayConfig config = null)
        {
            var effectiveConfig = config ?? new AdvisorOverlayConfig();
            TitleText = "CALRADIA AI — SEFER DANIŞMANI";
            SubtitleText = "Gemini Helium · Kısayol: " + effectiveConfig.FormatShortcutLabel() + " · Kapat: ESC";
            QuestionPlaceholder = "Sorunu buraya yaz (ör. Ordumun mevcut kompozisyonu nasıl?)";
            QuestionText = string.Empty;
            ResponseText = DefaultWelcomeTextTr;
            ConnectionStatusText = "Bağlantı: Yerel CalradiaAI.Web durumu kontrol ediliyor…";
            ContextStatusText = "Bağlam: Canlı kampanya bağlamı etkin.";
            ProgressStatusText = "Hazır.";
            PrivacyDisclosureText = CompanionAdvisorClient.DefaultPrivacyNoticeTr;
            UseCampaignContext = true;
            IsBusy = false;
            BackendReachable = false;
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

            IsBusy = true;
            normalizedQuestion = trimmed;
            ProgressStatusText = useCampaignContext
                ? "Canlı kampanya bağlamı alınıyor ve Gemini Helium'a gönderiliyor…"
                : "Soru Gemini Helium'a gönderiliyor…";
            return true;
        }

        public void ApplyAskResult(string askedQuestion, CompanionAdvisorAskResult result)
        {
            IsBusy = false;

            if (result == null)
            {
                ProgressStatusText = "Yanıt alınamadı.";
                ResponseText = "Beklenmeyen bir hata oluştu; yanıt alınamadı.";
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
                ResponseText = "Hata:\n" + InGameMarkdownFormatter.FormatForOverlay(result.ErrorMessageTr);
                return;
            }

            var seconds = result.ElapsedMilliseconds / 1000.0;
            ProgressStatusText = "Gemini Helium yanıtı alındı (" +
                                 seconds.ToString("F2", CultureInfo.InvariantCulture) + " sn).";

            var formattedAnswer = InGameMarkdownFormatter.FormatForOverlay(result.Answer);
            var safeQuestion = InGameMarkdownFormatter.FormatForOverlay(askedQuestion);
            ResponseText = "Soru:\n" + safeQuestion + "\n\nDanışman:\n" + formattedAnswer;
            QuestionText = string.Empty;
        }

        public void MarkCancelled()
        {
            IsBusy = false;
            ProgressStatusText = "İstek iptal edildi.";
        }

        public void MarkHistoryCleared(bool backendCleared)
        {
            if (IsBusy)
            {
                return;
            }

            ResponseText = DefaultWelcomeTextTr;
            ProgressStatusText = backendCleared
                ? "Sohbet geçmişi temizlendi."
                : "Ekran temizlendi (yerel sunucuya ulaşılamadı).";
        }
    }
}
