using System;
using System.Globalization;

namespace CalradiaAI.GameBridge
{
    public enum VoiceHudMode
    {
        Hidden = 0,
        Recording = 1,
        Processing = 2,
        Error = 3
    }

    /// <summary>
    /// Pure, TaleWorlds-free state machine for the compact upper-right Bannerlord microphone HUD indicator.
    /// Reflects backend-confirmed recording state rather than raw physical key presses:
    /// - Shows active recording pill + elapsed timer only when recording is accepted/active.
    /// - Shows brief processing state after key release, then hides cleanly.
    /// - Shows brief Turkish error pill on rejected start (never displays false active recording).
    /// - Hides cleanly on cancel, overlay close, screen change, campaign end, or module unload.
    /// </summary>
    public sealed class VoiceHudStateMachine
    {
        public static readonly TimeSpan ErrorDisplayDuration = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan ProcessingDisplayDuration = TimeSpan.FromSeconds(2.5);

        public const string ColorRecordingDot = "#E04A3FFF";
        public const string ColorProcessingDot = "#D8B16AFF";
        public const string ColorErrorDot = "#D9534FFF";
        public const string ColorRecordingBorder = "#D86A5EFF";
        public const string ColorProcessingBorder = "#C69D59FF";
        public const string ColorErrorBorder = "#C94A4AFF";

        private DateTimeOffset _stateEnteredUtc;
        private DateTimeOffset _recordingStartedUtc;

        public VoiceHudMode Mode { get; private set; }
        public bool IsVisible => Mode != VoiceHudMode.Hidden;
        public bool IsRecordingActive => Mode == VoiceHudMode.Recording;
        public bool IsProcessing => Mode == VoiceHudMode.Processing;
        public bool IsError => Mode == VoiceHudMode.Error;
        public string LabelText { get; private set; }
        public string DetailText { get; private set; }
        public string IndicatorColorHex { get; private set; }
        public string BorderColorHex { get; private set; }

        public VoiceHudStateMachine()
        {
            Mode = VoiceHudMode.Hidden;
            LabelText = string.Empty;
            DetailText = string.Empty;
            IndicatorColorHex = ColorProcessingDot;
            BorderColorHex = ColorProcessingBorder;
        }

        public void ShowRecordingStarted(DateTimeOffset utcNow)
        {
            Mode = VoiceHudMode.Recording;
            _stateEnteredUtc = utcNow;
            _recordingStartedUtc = utcNow;
            LabelText = "Dinleniyor";
            DetailText = "00:00";
            IndicatorColorHex = ColorRecordingDot;
            BorderColorHex = ColorRecordingBorder;
        }

        public void ShowProcessing(string labelTr, DateTimeOffset utcNow)
        {
            Mode = VoiceHudMode.Processing;
            _stateEnteredUtc = utcNow;
            LabelText = string.IsNullOrWhiteSpace(labelTr) ? "Kayıt durduruluyor" : labelTr.Trim();
            DetailText = string.Empty;
            IndicatorColorHex = ColorProcessingDot;
            BorderColorHex = ColorProcessingBorder;
        }

        public void ShowError(string errorMessageTr, DateTimeOffset utcNow)
        {
            Mode = VoiceHudMode.Error;
            _stateEnteredUtc = utcNow;
            LabelText = string.IsNullOrWhiteSpace(errorMessageTr) ? "Ses hatası" : ShortenForHud(errorMessageTr);
            DetailText = string.Empty;
            IndicatorColorHex = ColorErrorDot;
            BorderColorHex = ColorErrorBorder;
        }

        public void Hide()
        {
            Mode = VoiceHudMode.Hidden;
            LabelText = string.Empty;
            DetailText = string.Empty;
            IndicatorColorHex = ColorProcessingDot;
            BorderColorHex = ColorProcessingBorder;
        }

        /// <summary>
        /// Advances elapsed recording timer or expires transient error/processing pills.
        /// Returns true if any displayed HUD state changed.
        /// </summary>
        public bool UpdateTick(DateTimeOffset utcNow)
        {
            if (Mode == VoiceHudMode.Hidden)
            {
                return false;
            }

            if (Mode == VoiceHudMode.Recording)
            {
                var elapsed = utcNow - _recordingStartedUtc;
                if (elapsed < TimeSpan.Zero)
                {
                    elapsed = TimeSpan.Zero;
                }

                var totalSeconds = (int)elapsed.TotalSeconds;
                var minutes = totalSeconds / 60;
                var seconds = totalSeconds % 60;
                var formatted = minutes.ToString("00", CultureInfo.InvariantCulture) + ":" +
                                seconds.ToString("00", CultureInfo.InvariantCulture);

                if (!string.Equals(DetailText, formatted, StringComparison.Ordinal))
                {
                    DetailText = formatted;
                    return true;
                }

                return false;
            }

            if (Mode == VoiceHudMode.Error && (utcNow - _stateEnteredUtc) >= ErrorDisplayDuration)
            {
                Hide();
                return true;
            }

            if (Mode == VoiceHudMode.Processing && (utcNow - _stateEnteredUtc) >= ProcessingDisplayDuration)
            {
                Hide();
                return true;
            }

            return false;
        }

        private static string ShortenForHud(string raw)
        {
            var cleaned = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return cleaned.Length > 44 ? cleaned.Substring(0, 41) + "..." : cleaned;
        }
    }
}
