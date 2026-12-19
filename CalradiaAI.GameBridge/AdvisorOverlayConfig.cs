using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Non-secret user configuration for the native Bannerlord in-game advisor overlay
    /// and push-to-talk voice trigger.
    /// Stored locally under %LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json.
    /// Default overlay toggle key is F10 and default push-to-talk key is F8 (independent,
    /// avoiding F1-F7 Bannerlord battle/save keys and F12 Steam screenshot).
    /// Never stores API keys or credentials.
    /// </summary>
    public sealed class AdvisorOverlayConfig
    {
        public const string DefaultToggleKeyName = "F10";
        public const string DefaultPushToTalkKeyName = "F8";
        public const int DefaultMaxRecordingSeconds = 30;
        public const int MinMaxRecordingSeconds = 3;
        public const int MaxAllowedRecordingSeconds = 120;

        private static readonly HashSet<string> SupportedToggleKeyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "F9",
            "F10",
            "F11",
            "Insert",
            "Home",
            "End",
            "PageUp",
            "PageDown",
            "Tilde"
        };

        private static readonly HashSet<string> SupportedPushToTalkKeyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "F8",
            "F9",
            "F10",
            "F11",
            "Insert",
            "Home",
            "End",
            "PageUp",
            "PageDown",
            "Tilde"
        };

        private static readonly Dictionary<string, string> CanonicalKeyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "F8", "F8" },
            { "F9", "F9" },
            { "F10", "F10" },
            { "F11", "F11" },
            { "Insert", "Insert" },
            { "Home", "Home" },
            { "End", "End" },
            { "PageUp", "PageUp" },
            { "PageDown", "PageDown" },
            { "Tilde", "Tilde" },
            { "OemTilde", "Tilde" }
        };

        public string ToggleKeyName { get; }
        public bool RequireAlt { get; }
        public bool RequireControl { get; }
        public bool RequireShift { get; }

        public string PushToTalkKeyName { get; }
        public bool PushToTalkRequireAlt { get; }
        public bool PushToTalkRequireControl { get; }
        public bool PushToTalkRequireShift { get; }
        public int MaxRecordingSeconds { get; }
        public bool VoiceOutputEnabled { get; }

        public AdvisorOverlayConfig(
            string toggleKeyName = DefaultToggleKeyName,
            bool requireAlt = false,
            bool requireControl = false,
            bool requireShift = false,
            string pushToTalkKeyName = DefaultPushToTalkKeyName,
            bool pushToTalkRequireAlt = false,
            bool pushToTalkRequireControl = false,
            bool pushToTalkRequireShift = false,
            int maxRecordingSeconds = DefaultMaxRecordingSeconds,
            bool voiceOutputEnabled = true)
        {
            ToggleKeyName = NormalizeToggleKeyName(toggleKeyName);
            RequireAlt = requireAlt;
            RequireControl = requireControl;
            RequireShift = requireShift;

            var normalizedPtt = NormalizePushToTalkKeyName(pushToTalkKeyName);
            var sameKeyAndModifiers =
                string.Equals(normalizedPtt, ToggleKeyName, StringComparison.OrdinalIgnoreCase) &&
                pushToTalkRequireAlt == RequireAlt &&
                pushToTalkRequireControl == RequireControl &&
                pushToTalkRequireShift == RequireShift;

            if (sameKeyAndModifiers)
            {
                // Overlay toggle and push-to-talk must remain independent; fall back safely to F8.
                PushToTalkKeyName = DefaultPushToTalkKeyName;
                PushToTalkRequireAlt = false;
                PushToTalkRequireControl = false;
                PushToTalkRequireShift = false;
            }
            else
            {
                PushToTalkKeyName = normalizedPtt;
                PushToTalkRequireAlt = pushToTalkRequireAlt;
                PushToTalkRequireControl = pushToTalkRequireControl;
                PushToTalkRequireShift = pushToTalkRequireShift;
            }

            MaxRecordingSeconds = ClampRecordingSeconds(maxRecordingSeconds);
            VoiceOutputEnabled = voiceOutputEnabled;
        }

        public string FormatShortcutLabel()
        {
            return FormatChord(ToggleKeyName, RequireControl, RequireAlt, RequireShift);
        }

        public string FormatPushToTalkShortcutLabel()
        {
            return FormatChord(PushToTalkKeyName, PushToTalkRequireControl, PushToTalkRequireAlt, PushToTalkRequireShift);
        }

        public static string GetDefaultConfigPath()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return string.Empty;
            }

            return Path.Combine(localAppData, "CalradiaAI", "GameBridge", "ui-config.json");
        }

        internal static AdvisorOverlayConfig LoadOrDefault(string configPath = null, GameBridgeLogger logger = null)
        {
            try
            {
                var path = string.IsNullOrWhiteSpace(configPath) ? GetDefaultConfigPath() : configPath;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    return new AdvisorOverlayConfig();
                }

                var raw = File.ReadAllText(path, Encoding.UTF8);
                return ParseJson(raw);
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger.Warn("In-game UI yapılandırması okunamadı; varsayılan F10 / F8 kısayolları kullanılacak: " + ex.Message);
                }

                return new AdvisorOverlayConfig();
            }
        }

        public static AdvisorOverlayConfig ParseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new AdvisorOverlayConfig();
            }

            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
            var keyName = fields.TryGetValue("toggleKey", out var k) && k is string ks
                ? ks
                : DefaultToggleKeyName;
            var requireAlt = fields.TryGetValue("requireAlt", out var a) && a is bool ab && ab;
            var requireCtrl = fields.TryGetValue("requireControl", out var c) && c is bool cb && cb;
            var requireShift = fields.TryGetValue("requireShift", out var s) && s is bool sb && sb;

            var pttKeyName = fields.TryGetValue("pushToTalkKey", out var pk) && pk is string pks
                ? pks
                : DefaultPushToTalkKeyName;
            var pttAlt = fields.TryGetValue("pushToTalkRequireAlt", out var pa) && pa is bool pab && pab;
            var pttCtrl = fields.TryGetValue("pushToTalkRequireControl", out var pc) && pc is bool pcb && pcb;
            var pttShift = fields.TryGetValue("pushToTalkRequireShift", out var ps) && ps is bool psb && psb;

            var maxSeconds = DefaultMaxRecordingSeconds;
            if (fields.TryGetValue("maxRecordingSeconds", out var ms) && ms is long msl)
            {
                maxSeconds = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, msl));
            }

            var voiceOutput = true;
            if (fields.TryGetValue("voiceOutputEnabled", out var vo) && vo is bool vob)
            {
                voiceOutput = vob;
            }

            return new AdvisorOverlayConfig(
                toggleKeyName: keyName,
                requireAlt: requireAlt,
                requireControl: requireCtrl,
                requireShift: requireShift,
                pushToTalkKeyName: pttKeyName,
                pushToTalkRequireAlt: pttAlt,
                pushToTalkRequireControl: pttCtrl,
                pushToTalkRequireShift: pttShift,
                maxRecordingSeconds: maxSeconds,
                voiceOutputEnabled: voiceOutput);
        }

        public static bool IsSupportedKeyName(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return false;
            }

            var trimmed = keyName.Trim();
            if (CanonicalKeyNames.TryGetValue(trimmed, out var canonical))
            {
                return SupportedToggleKeyNames.Contains(canonical);
            }

            return false;
        }

        public static bool IsSupportedPushToTalkKeyName(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return false;
            }

            var trimmed = keyName.Trim();
            if (CanonicalKeyNames.TryGetValue(trimmed, out var canonical))
            {
                return SupportedPushToTalkKeyNames.Contains(canonical);
            }

            return false;
        }

        private static string FormatChord(string keyName, bool ctrl, bool alt, bool shift)
        {
            var parts = new List<string>(4);
            if (ctrl)
            {
                parts.Add("Ctrl");
            }

            if (alt)
            {
                parts.Add("Alt");
            }

            if (shift)
            {
                parts.Add("Shift");
            }

            parts.Add(keyName);
            return string.Join("+", parts);
        }

        private static string NormalizeToggleKeyName(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return DefaultToggleKeyName;
            }

            var trimmed = keyName.Trim();
            if (CanonicalKeyNames.TryGetValue(trimmed, out var canonical) && SupportedToggleKeyNames.Contains(canonical))
            {
                return canonical;
            }

            return DefaultToggleKeyName;
        }

        private static string NormalizePushToTalkKeyName(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return DefaultPushToTalkKeyName;
            }

            var trimmed = keyName.Trim();
            if (CanonicalKeyNames.TryGetValue(trimmed, out var canonical) && SupportedPushToTalkKeyNames.Contains(canonical))
            {
                return canonical;
            }

            return DefaultPushToTalkKeyName;
        }

        private static int ClampRecordingSeconds(int seconds)
        {
            if (seconds < MinMaxRecordingSeconds)
            {
                return DefaultMaxRecordingSeconds;
            }

            return seconds > MaxAllowedRecordingSeconds ? MaxAllowedRecordingSeconds : seconds;
        }
    }
}
