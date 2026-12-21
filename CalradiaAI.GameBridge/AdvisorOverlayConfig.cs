using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Non-secret, versioned per-user configuration for CalradiaAI in Bannerlord.
    /// Stored atomically under %LOCALAPPDATA%\CalradiaAI\GameBridge\ui-config.json (schema v2).
    /// Supports lossless migration from v1 ui-config.json, preserves unknown compatible fields,
    /// validates path inputs safely, never modifies CalradiaAI/settings.json, and never stores API keys.
    /// </summary>
    public sealed class AdvisorOverlayConfig
    {
        public const int CurrentConfigVersion = 2;
        public const string DefaultToggleKeyName = "F10";
        public const string DefaultPushToTalkKeyName = "F8";
        public const string DefaultAdvisorRoutingMode = "Auto";
        public const int DefaultMaxRecordingSeconds = 30;
        public const int MinMaxRecordingSeconds = 3;
        public const int MaxAllowedRecordingSeconds = 120;
        public const int MaxPathLength = 512;

        public static readonly string[] OrderedAdvisorRoutingModes = new[]
        {
            "Auto",
            "Gemma26BOnly",
            "FlashLiteOnly"
        };

        public static readonly string[] OrderedAdvisorRoutingLabelsTr = new[]
        {
            "Otomatik",
            "Gemma 4 26B",
            "Flash-Lite"
        };

        public static readonly string[] OrderedPushToTalkKeyChoices = new[]
        {
            "F8",
            "F9",
            "F11",
            "Insert",
            "Home",
            "End",
            "PageUp",
            "PageDown",
            "Tilde"
        };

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

        private static readonly HashSet<string> KnownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "configVersion",
            "toggleKey",
            "requireAlt",
            "requireControl",
            "requireShift",
            "pushToTalkKey",
            "pushToTalkRequireAlt",
            "pushToTalkRequireControl",
            "pushToTalkRequireShift",
            "maxRecordingSeconds",
            "voiceEnabled",
            "voiceOutputEnabled",
            "defaultUseCampaignContext",
            "advisorRoutingMode",
            "preferredMicDeviceName",
            "preferredMicDeviceIndex",
            "whisperExePath",
            "whisperModelPath",
            "piperExePath",
            "piperVoicePath"
        };

        private readonly Dictionary<string, object> _extraFields;

        public int ConfigVersion { get; }
        public string ToggleKeyName { get; }
        public bool RequireAlt { get; }
        public bool RequireControl { get; }
        public bool RequireShift { get; }

        public string PushToTalkKeyName { get; }
        public bool PushToTalkRequireAlt { get; }
        public bool PushToTalkRequireControl { get; }
        public bool PushToTalkRequireShift { get; }
        public int MaxRecordingSeconds { get; }

        public bool VoiceEnabled { get; }
        public bool VoiceOutputEnabled { get; }
        public bool DefaultUseCampaignContext { get; }
        public string AdvisorRoutingMode { get; }

        public string PreferredMicDeviceName { get; }
        public int PreferredMicDeviceIndex { get; }

        public string WhisperExePath { get; }
        public string WhisperModelPath { get; }
        public string PiperExePath { get; }
        public string PiperVoicePath { get; }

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
            bool voiceOutputEnabled = true,
            bool voiceEnabled = true,
            bool defaultUseCampaignContext = true,
            string preferredMicDeviceName = "",
            int preferredMicDeviceIndex = -1,
            string whisperExePath = "",
            string whisperModelPath = "",
            string piperExePath = "",
            string piperVoicePath = "",
            IDictionary<string, object> extraFields = null,
            string advisorRoutingMode = DefaultAdvisorRoutingMode)
        {
            ConfigVersion = CurrentConfigVersion;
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
            VoiceEnabled = voiceEnabled;
            VoiceOutputEnabled = voiceOutputEnabled;
            DefaultUseCampaignContext = defaultUseCampaignContext;
            AdvisorRoutingMode = NormalizeAdvisorRoutingMode(advisorRoutingMode);
            PreferredMicDeviceName = SanitizeShortLabel(preferredMicDeviceName, 128);
            PreferredMicDeviceIndex = ClampMicIndex(preferredMicDeviceIndex);
            WhisperExePath = SanitizePathOverride(whisperExePath);
            WhisperModelPath = SanitizePathOverride(whisperModelPath);
            PiperExePath = SanitizePathOverride(piperExePath);
            PiperVoicePath = SanitizePathOverride(piperVoicePath);

            _extraFields = new Dictionary<string, object>(StringComparer.Ordinal);
            if (extraFields != null)
            {
                foreach (var kv in extraFields)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) &&
                        !KnownKeys.Contains(kv.Key) &&
                        !IsSecretFieldName(kv.Key) &&
                        (kv.Value == null || kv.Value is string || kv.Value is bool || kv.Value is long || kv.Value is double))
                    {
                        _extraFields[kv.Key] = kv.Value;
                    }
                }
            }
        }

        public AdvisorOverlayConfig WithUpdates(
            bool? voiceEnabled = null,
            bool? voiceOutputEnabled = null,
            bool? defaultUseCampaignContext = null,
            string pushToTalkKeyName = null,
            bool? pushToTalkRequireAlt = null,
            bool? pushToTalkRequireControl = null,
            bool? pushToTalkRequireShift = null,
            int? maxRecordingSeconds = null,
            string preferredMicDeviceName = null,
            int? preferredMicDeviceIndex = null,
            string whisperExePath = null,
            string whisperModelPath = null,
            string piperExePath = null,
            string piperVoicePath = null,
            string advisorRoutingMode = null)
        {
            return new AdvisorOverlayConfig(
                toggleKeyName: ToggleKeyName,
                requireAlt: RequireAlt,
                requireControl: RequireControl,
                requireShift: RequireShift,
                pushToTalkKeyName: pushToTalkKeyName ?? PushToTalkKeyName,
                pushToTalkRequireAlt: pushToTalkRequireAlt ?? PushToTalkRequireAlt,
                pushToTalkRequireControl: pushToTalkRequireControl ?? PushToTalkRequireControl,
                pushToTalkRequireShift: pushToTalkRequireShift ?? PushToTalkRequireShift,
                maxRecordingSeconds: maxRecordingSeconds ?? MaxRecordingSeconds,
                voiceOutputEnabled: voiceOutputEnabled ?? VoiceOutputEnabled,
                voiceEnabled: voiceEnabled ?? VoiceEnabled,
                defaultUseCampaignContext: defaultUseCampaignContext ?? DefaultUseCampaignContext,
                preferredMicDeviceName: preferredMicDeviceName ?? PreferredMicDeviceName,
                preferredMicDeviceIndex: preferredMicDeviceIndex ?? PreferredMicDeviceIndex,
                whisperExePath: whisperExePath ?? WhisperExePath,
                whisperModelPath: whisperModelPath ?? WhisperModelPath,
                piperExePath: piperExePath ?? PiperExePath,
                piperVoicePath: piperVoicePath ?? PiperVoicePath,
                extraFields: _extraFields,
                advisorRoutingMode: advisorRoutingMode ?? AdvisorRoutingMode);
        }

        public AdvisorOverlayConfig WithResetSpeechPaths()
        {
            return WithUpdates(
                whisperExePath: string.Empty,
                whisperModelPath: string.Empty,
                piperExePath: string.Empty,
                piperVoicePath: string.Empty);
        }

        public bool ValuesEqual(AdvisorOverlayConfig other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null) return false;
            return string.Equals(ToggleKeyName, other.ToggleKeyName, StringComparison.OrdinalIgnoreCase) &&
                   RequireAlt == other.RequireAlt &&
                   RequireControl == other.RequireControl &&
                   RequireShift == other.RequireShift &&
                   string.Equals(PushToTalkKeyName, other.PushToTalkKeyName, StringComparison.OrdinalIgnoreCase) &&
                   PushToTalkRequireAlt == other.PushToTalkRequireAlt &&
                   PushToTalkRequireControl == other.PushToTalkRequireControl &&
                   PushToTalkRequireShift == other.PushToTalkRequireShift &&
                   MaxRecordingSeconds == other.MaxRecordingSeconds &&
                   VoiceEnabled == other.VoiceEnabled &&
                   VoiceOutputEnabled == other.VoiceOutputEnabled &&
                   DefaultUseCampaignContext == other.DefaultUseCampaignContext &&
                   string.Equals(AdvisorRoutingMode, other.AdvisorRoutingMode, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(PreferredMicDeviceName, other.PreferredMicDeviceName, StringComparison.OrdinalIgnoreCase) &&
                   PreferredMicDeviceIndex == other.PreferredMicDeviceIndex &&
                   string.Equals(WhisperExePath, other.WhisperExePath, StringComparison.Ordinal) &&
                   string.Equals(WhisperModelPath, other.WhisperModelPath, StringComparison.Ordinal) &&
                   string.Equals(PiperExePath, other.PiperExePath, StringComparison.Ordinal) &&
                   string.Equals(PiperVoicePath, other.PiperVoicePath, StringComparison.Ordinal);
        }

        public bool HasTechnicalOverrides =>
            PreferredMicDeviceIndex >= 0 ||
            !string.IsNullOrWhiteSpace(PreferredMicDeviceName) ||
            !string.IsNullOrWhiteSpace(WhisperExePath) ||
            !string.IsNullOrWhiteSpace(WhisperModelPath) ||
            !string.IsNullOrWhiteSpace(PiperExePath) ||
            !string.IsNullOrWhiteSpace(PiperVoicePath);

        public string FormatShortcutLabel()
        {
            return FormatChord(ToggleKeyName, RequireControl, RequireAlt, RequireShift);
        }

        public string FormatPushToTalkShortcutLabel()
        {
            return FormatChord(PushToTalkKeyName, PushToTalkRequireControl, PushToTalkRequireAlt, PushToTalkRequireShift);
        }

        public string FormatAdvisorRoutingModeLabelTr()
        {
            return FormatAdvisorRoutingModeLabelTr(AdvisorRoutingMode);
        }

        public static string NormalizeAdvisorRoutingMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultAdvisorRoutingMode;
            }

            var trimmed = raw.Trim();
            if (string.Equals(trimmed, "Gemma26BOnly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Gemma 4 26B", StringComparison.OrdinalIgnoreCase))
            {
                return "Gemma26BOnly";
            }

            if (string.Equals(trimmed, "FlashLiteOnly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Flash-Lite", StringComparison.OrdinalIgnoreCase))
            {
                return "FlashLiteOnly";
            }

            return DefaultAdvisorRoutingMode;
        }

        public static string FormatAdvisorRoutingModeLabelTr(string mode)
        {
            var normalized = NormalizeAdvisorRoutingMode(mode);
            if (string.Equals(normalized, "Gemma26BOnly", StringComparison.OrdinalIgnoreCase))
            {
                return "Gemma 4 26B";
            }

            if (string.Equals(normalized, "FlashLiteOnly", StringComparison.OrdinalIgnoreCase))
            {
                return "Flash-Lite";
            }

            return "Otomatik";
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

        public bool SaveAtomic(string configPath = null, Action<string> logWarning = null)
        {
            try
            {
                var path = string.IsNullOrWhiteSpace(configPath) ? GetDefaultConfigPath() : configPath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var json = ToJson();
                var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                File.WriteAllText(tempPath, json, utf8NoBom);

                try
                {
                    if (File.Exists(path))
                    {
                        File.Replace(tempPath, path, null);
                    }
                    else
                    {
                        File.Move(tempPath, path);
                    }
                }
                catch
                {
                    // Fallback atomic-like overwrite if File.Replace is unavailable on a filesystem.
                    File.Copy(tempPath, path, overwrite: true);
                    try { File.Delete(tempPath); } catch { }
                }

                return true;
            }
            catch (Exception ex)
            {
                if (logWarning != null)
                {
                    logWarning("Yapılandırma kaydedilemedi: " + ex.Message);
                }

                return false;
            }
        }

        public string ToJson()
        {
            var sb = new StringBuilder(512);
            sb.AppendLine("{");
            AppendIntField(sb, "configVersion", ConfigVersion, true);
            AppendStringField(sb, "toggleKey", ToggleKeyName, true);
            AppendBoolField(sb, "requireAlt", RequireAlt, true);
            AppendBoolField(sb, "requireControl", RequireControl, true);
            AppendBoolField(sb, "requireShift", RequireShift, true);
            AppendStringField(sb, "pushToTalkKey", PushToTalkKeyName, true);
            AppendBoolField(sb, "pushToTalkRequireAlt", PushToTalkRequireAlt, true);
            AppendBoolField(sb, "pushToTalkRequireControl", PushToTalkRequireControl, true);
            AppendBoolField(sb, "pushToTalkRequireShift", PushToTalkRequireShift, true);
            AppendIntField(sb, "maxRecordingSeconds", MaxRecordingSeconds, true);
            AppendBoolField(sb, "voiceEnabled", VoiceEnabled, true);
            AppendBoolField(sb, "voiceOutputEnabled", VoiceOutputEnabled, true);
            AppendBoolField(sb, "defaultUseCampaignContext", DefaultUseCampaignContext, true);
            AppendStringField(sb, "advisorRoutingMode", AdvisorRoutingMode, true);
            AppendStringField(sb, "preferredMicDeviceName", PreferredMicDeviceName, true);
            AppendIntField(sb, "preferredMicDeviceIndex", PreferredMicDeviceIndex, true);
            AppendStringField(sb, "whisperExePath", WhisperExePath, true);
            AppendStringField(sb, "whisperModelPath", WhisperModelPath, true);
            AppendStringField(sb, "piperExePath", PiperExePath, true);

            var hasExtras = _extraFields.Count > 0;
            AppendStringField(sb, "piperVoicePath", PiperVoicePath, hasExtras);

            var idx = 0;
            foreach (var kv in _extraFields)
            {
                idx++;
                var trailingComma = idx < _extraFields.Count;
                if (kv.Value == null)
                {
                    sb.Append("  \"");
                    AppendEscaped(sb, kv.Key);
                    sb.Append("\": null");
                    sb.AppendLine(trailingComma ? "," : string.Empty);
                }
                else if (kv.Value is string s)
                {
                    AppendStringField(sb, kv.Key, s, trailingComma);
                }
                else if (kv.Value is bool b)
                {
                    AppendBoolField(sb, kv.Key, b, trailingComma);
                }
                else if (kv.Value is long l)
                {
                    sb.Append("  \"");
                    AppendEscaped(sb, kv.Key);
                    sb.Append("\": ");
                    sb.Append(l.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine(trailingComma ? "," : string.Empty);
                }
                else if (kv.Value is double d)
                {
                    sb.Append("  \"");
                    AppendEscaped(sb, kv.Key);
                    sb.Append("\": ");
                    sb.Append(d.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine(trailingComma ? "," : string.Empty);
                }
            }

            sb.Append('}');
            return sb.ToString();
        }

        public static AdvisorOverlayConfig ParseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new AdvisorOverlayConfig();
            }

            var fields = SimpleJsonObjectParser.ParseFlatObject(json);
            if (fields.Count == 0)
            {
                return new AdvisorOverlayConfig();
            }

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

            var voiceEnabled = true;
            if (fields.TryGetValue("voiceEnabled", out var ve) && ve is bool veb)
            {
                voiceEnabled = veb;
            }

            var voiceOutput = true;
            if (fields.TryGetValue("voiceOutputEnabled", out var vo) && vo is bool vob)
            {
                voiceOutput = vob;
            }

            var defaultCtx = true;
            if (fields.TryGetValue("defaultUseCampaignContext", out var dc) && dc is bool dcb)
            {
                defaultCtx = dcb;
            }

            var advisorRoutingMode = fields.TryGetValue("advisorRoutingMode", out var arm) && arm is string arms
                ? arms
                : DefaultAdvisorRoutingMode;

            var micName = fields.TryGetValue("preferredMicDeviceName", out var mn) && mn is string mns
                ? mns
                : string.Empty;

            var micIndex = -1;
            if (fields.TryGetValue("preferredMicDeviceIndex", out var mi) && mi is long mil)
            {
                micIndex = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, mil));
            }

            var whisperExe = fields.TryGetValue("whisperExePath", out var we) && we is string wes ? wes : string.Empty;
            var whisperModel = fields.TryGetValue("whisperModelPath", out var wm) && wm is string wms ? wms : string.Empty;
            var piperExe = fields.TryGetValue("piperExePath", out var pe) && pe is string pes ? pes : string.Empty;
            var piperVoice = fields.TryGetValue("piperVoicePath", out var pv) && pv is string pvs ? pvs : string.Empty;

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
                voiceOutputEnabled: voiceOutput,
                voiceEnabled: voiceEnabled,
                defaultUseCampaignContext: defaultCtx,
                preferredMicDeviceName: micName,
                preferredMicDeviceIndex: micIndex,
                whisperExePath: whisperExe,
                whisperModelPath: whisperModel,
                piperExePath: piperExe,
                piperVoicePath: piperVoice,
                extraFields: fields,
                advisorRoutingMode: advisorRoutingMode);
        }

        public static bool IsValidPathOverride(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return true;
            }

            var trimmed = path.Trim();
            if (trimmed.Length > MaxPathLength)
            {
                return false;
            }

            return trimmed.IndexOfAny(new[] { '\0', '\r', '\n', '<', '>', '|', '"', '*', '?' }) < 0;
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
            if (ctrl) parts.Add("Ctrl");
            if (alt) parts.Add("Alt");
            if (shift) parts.Add("Shift");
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

        private static int ClampMicIndex(int index)
        {
            if (index < -1) return -1;
            return index > 64 ? -1 : index;
        }

        private static string SanitizeShortLabel(string value, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmed = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return trimmed.Length > maxLen ? trimmed.Substring(0, maxLen) : trimmed;
        }

        private static string SanitizePathOverride(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            return IsValidPathOverride(trimmed) ? trimmed : string.Empty;
        }

        private static bool IsSecretFieldName(string key)
        {
            return key.IndexOf("apikey", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("api_key", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("secret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AppendStringField(StringBuilder sb, string key, string value, bool comma)
        {
            sb.Append("  \"");
            AppendEscaped(sb, key);
            sb.Append("\": \"");
            AppendEscaped(sb, value ?? string.Empty);
            sb.Append('"');
            sb.AppendLine(comma ? "," : string.Empty);
        }

        private static void AppendBoolField(StringBuilder sb, string key, bool value, bool comma)
        {
            sb.Append("  \"");
            AppendEscaped(sb, key);
            sb.Append("\": ");
            sb.Append(value ? "true" : "false");
            sb.AppendLine(comma ? "," : string.Empty);
        }

        private static void AppendIntField(StringBuilder sb, string key, int value, bool comma)
        {
            sb.Append("  \"");
            AppendEscaped(sb, key);
            sb.Append("\": ");
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine(comma ? "," : string.Empty);
        }

        private static void AppendEscaped(StringBuilder sb, string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
        }
    }
}
