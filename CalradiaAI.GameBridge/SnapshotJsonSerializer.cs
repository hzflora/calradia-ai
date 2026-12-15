using System;
using System.Globalization;
using System.Text;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Zero-dependency RFC 8259 JSON serializer for Contracts v1 CampaignSnapshot,
    /// avoiding third-party serializer assembly conflicts inside Bannerlord.
    /// </summary>
    internal static class SnapshotJsonSerializer
    {
        public static string Serialize(CampaignSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var sb = new StringBuilder(256);
            sb.Append('{');

            AppendIntProperty(sb, "schemaVersion", snapshot.SchemaVersion, first: true);
            AppendStringProperty(sb, "sessionId", snapshot.SessionId);
            AppendStringProperty(sb, "capturedAtUtc", snapshot.CapturedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            AppendStringProperty(sb, "source", snapshot.Source);
            AppendStringProperty(sb, "gameState", snapshot.GameState);
            AppendNullableStringProperty(sb, "playerName", snapshot.PlayerName);
            AppendNullableStringProperty(sb, "clanName", snapshot.ClanName);
            AppendNullableStringProperty(sb, "culture", snapshot.Culture);
            AppendNullableIntProperty(sb, "gold", snapshot.Gold);
            AppendNullableIntProperty(sb, "troopCount", snapshot.TroopCount);

            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendIntProperty(StringBuilder sb, string name, int value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendNullableIntProperty(StringBuilder sb, string name, int? value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value.HasValue)
            {
                sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append("null");
            }
        }

        private static void AppendStringProperty(StringBuilder sb, string name, string value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            AppendJsonString(sb, value ?? string.Empty);
        }

        private static void AppendNullableStringProperty(StringBuilder sb, string name, string value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value == null)
            {
                sb.Append("null");
            }
            else
            {
                AppendJsonString(sb, value);
            }
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
