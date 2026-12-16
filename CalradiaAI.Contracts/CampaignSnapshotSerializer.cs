using System;
using System.Globalization;
using System.Text;

namespace CalradiaAI.Contracts
{
    /// <summary>
    /// Zero-dependency, version-aware RFC 8259 JSON serializer for <see cref="CampaignSnapshot"/>.
    /// Guarantees V1 omits <c>roster</c> and <c>prisonerRoster</c>, V2 includes <c>roster</c> without V4 identity fields,
    /// V3 includes <c>roster</c> and <c>prisonerRoster</c> without V4 identity fields,
    /// and V4 includes runtime Hero identity fields (<c>isHero</c>, <c>runtimeDisplayName</c>) on both rosters.
    /// </summary>
    public static class CampaignSnapshotSerializer
    {
        public static string Serialize(CampaignSnapshot snapshot)
        {
            if (snapshot is null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var includeHeroIdentity = snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV4;
            var includeHeroCulture = snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV5;
            var initialCapacity = 256;
            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV2 && snapshot.Roster is not null)
            {
                initialCapacity += 256 + ((snapshot.Roster.Entries?.Count ?? 0) * (includeHeroCulture ? 160 : includeHeroIdentity ? 128 : 80));
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV3 && snapshot.PrisonerRoster is not null)
            {
                initialCapacity += 256 + ((snapshot.PrisonerRoster.Entries?.Count ?? 0) * (includeHeroCulture ? 144 : includeHeroIdentity ? 112 : 64));
            }

            var sb = new StringBuilder(initialCapacity);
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

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV2)
            {
                sb.Append(',');
                AppendJsonString(sb, "roster");
                sb.Append(':');
                if (snapshot.Roster is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendRoster(sb, snapshot.Roster, includeHeroIdentity, includeHeroCulture);
                }
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV3)
            {
                sb.Append(',');
                AppendJsonString(sb, "prisonerRoster");
                sb.Append(':');
                if (snapshot.PrisonerRoster is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendPrisonerRoster(sb, snapshot.PrisonerRoster, includeHeroIdentity, includeHeroCulture);
                }
            }

            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendPrisonerRoster(StringBuilder sb, PrisonerRosterSnapshot prisonerRoster, bool includeHeroIdentity, bool includeHeroCulture)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", PrisonerRosterCaptureStatuses.ToWireString(prisonerRoster.CaptureStatus), first: true);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (prisonerRoster.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < prisonerRoster.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var entry = prisonerRoster.Entries[i];
                    if (entry is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('{');
                        AppendStringProperty(sb, "troopStringId", entry.TroopStringId, first: true);
                        AppendIntProperty(sb, "count", entry.Count);
                        if (includeHeroIdentity)
                        {
                            AppendBoolProperty(sb, "isHero", entry.IsHero);
                            AppendNullableStringProperty(sb, "runtimeDisplayName", entry.RuntimeDisplayName);
                        }
                        if (includeHeroCulture)
                        {
                            AppendNullableStringProperty(sb, "runtimeCultureId", entry.RuntimeCultureId);
                        }
                        sb.Append('}');
                    }
                }
                sb.Append(']');
            }

            AppendIntProperty(sb, "capturedTotalCount", prisonerRoster.CapturedTotalCount);

            sb.Append(',');
            AppendJsonString(sb, "diagnosticCodes");
            sb.Append(':');
            if (prisonerRoster.DiagnosticCodes is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < prisonerRoster.DiagnosticCodes.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var code = prisonerRoster.DiagnosticCodes[i];
                    if (code is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        AppendJsonString(sb, code);
                    }
                }
                sb.Append(']');
            }

            sb.Append('}');
        }

        private static void AppendRoster(StringBuilder sb, PartyRosterSnapshot roster, bool includeHeroIdentity, bool includeHeroCulture)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus), first: true);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (roster.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < roster.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var entry = roster.Entries[i];
                    if (entry is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('{');
                        AppendStringProperty(sb, "troopStringId", entry.TroopStringId, first: true);
                        AppendIntProperty(sb, "count", entry.Count);
                        AppendIntProperty(sb, "woundedCount", entry.WoundedCount);
                        if (includeHeroIdentity)
                        {
                            AppendBoolProperty(sb, "isHero", entry.IsHero);
                            AppendNullableStringProperty(sb, "runtimeDisplayName", entry.RuntimeDisplayName);
                        }
                        if (includeHeroCulture)
                        {
                            AppendNullableStringProperty(sb, "runtimeCultureId", entry.RuntimeCultureId);
                        }
                        sb.Append('}');
                    }
                }
                sb.Append(']');
            }

            AppendIntProperty(sb, "capturedTotalCount", roster.CapturedTotalCount);
            AppendIntProperty(sb, "capturedWoundedCount", roster.CapturedWoundedCount);

            sb.Append(',');
            AppendJsonString(sb, "diagnosticCodes");
            sb.Append(':');
            if (roster.DiagnosticCodes is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < roster.DiagnosticCodes.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var code = roster.DiagnosticCodes[i];
                    if (code is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        AppendJsonString(sb, code);
                    }
                }
                sb.Append(']');
            }

            sb.Append('}');
        }

        private static void AppendIntProperty(StringBuilder sb, string name, int value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendBoolProperty(StringBuilder sb, string name, bool value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            sb.Append(value ? "true" : "false");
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

        private static void AppendStringProperty(StringBuilder sb, string name, string? value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            AppendJsonString(sb, value ?? string.Empty);
        }

        private static void AppendNullableStringProperty(StringBuilder sb, string name, string? value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value is null)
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
