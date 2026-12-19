using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Non-secret user configuration for the native Bannerlord in-game advisor overlay.
    /// Stored locally under %LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json.
    /// Default toggle key is F10 (explicitly avoiding F8 push-to-talk, F1-F7 Bannerlord battle/save keys,
    /// and F12 Steam screenshot). Never stores API keys or credentials.
    /// </summary>
    public sealed class AdvisorOverlayConfig
    {
        public const string DefaultToggleKeyName = "F10";

        private static readonly HashSet<string> SupportedKeyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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

        private static readonly Dictionary<string, string> CanonicalKeyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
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

        public AdvisorOverlayConfig(
            string toggleKeyName = DefaultToggleKeyName,
            bool requireAlt = false,
            bool requireControl = false,
            bool requireShift = false)
        {
            ToggleKeyName = NormalizeKeyName(toggleKeyName);
            RequireAlt = requireAlt;
            RequireControl = requireControl;
            RequireShift = requireShift;
        }

        public string FormatShortcutLabel()
        {
            var parts = new List<string>(4);
            if (RequireControl)
            {
                parts.Add("Ctrl");
            }

            if (RequireAlt)
            {
                parts.Add("Alt");
            }

            if (RequireShift)
            {
                parts.Add("Shift");
            }

            parts.Add(ToggleKeyName);
            return string.Join("+", parts);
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
                    logger.Warn("In-game UI yapılandırması okunamadı; varsayılan F10 kısayolu kullanılacak: " + ex.Message);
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

            return new AdvisorOverlayConfig(keyName, requireAlt, requireCtrl, requireShift);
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
                return SupportedKeyNames.Contains(canonical);
            }

            return false;
        }

        private static string NormalizeKeyName(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return DefaultToggleKeyName;
            }

            var trimmed = keyName.Trim();
            if (CanonicalKeyNames.TryGetValue(trimmed, out var canonical) && SupportedKeyNames.Contains(canonical))
            {
                return canonical;
            }

            return DefaultToggleKeyName;
        }
    }
}
