using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;

namespace CalradiaAI.Web.Services;

/// <summary>
/// Version-aware <see cref="JsonConverter{T}"/> for <see cref="CampaignSnapshot"/> used by ASP.NET Core
/// HTTP JSON responses and SignalR hub broadcasts.
/// Guarantees V1 snapshots emit the exact 10 V1 properties without adding <c>"roster"</c> or <c>"prisonerRoster"</c>,
/// V2 snapshots include <c>roster</c> without <c>"prisonerRoster"</c>,
/// and V3 snapshots include both <c>roster</c> and <c>prisonerRoster</c>.
/// </summary>
public sealed class CampaignSnapshotJsonConverter : JsonConverter<CampaignSnapshot>
{
    public override CampaignSnapshot? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        using var doc = JsonDocument.ParseValue(ref reader);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(doc.RootElement);
        var parsed = SnapshotJsonParser.ParseWithoutTimeValidation(bytes);
        if (!parsed.IsValid || parsed.Snapshot is null)
        {
            throw new JsonException(string.Join("; ", parsed.Errors));
        }

        return parsed.Snapshot;
    }

    public override void Write(Utf8JsonWriter writer, CampaignSnapshot value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", value.SchemaVersion);
        writer.WriteString("sessionId", value.SessionId);
        writer.WriteString("capturedAtUtc", value.CapturedAtUtc.ToUniversalTime());
        writer.WriteString("source", value.Source);
        writer.WriteString("gameState", value.GameState);
        WriteNullableString(writer, "playerName", value.PlayerName);
        WriteNullableString(writer, "clanName", value.ClanName);
        WriteNullableString(writer, "culture", value.Culture);
        WriteNullableInt(writer, "gold", value.Gold);
        WriteNullableInt(writer, "troopCount", value.TroopCount);

        var includeHeroIdentity = value.SchemaVersion >= SnapshotConstants.SchemaVersionV4;
        var includeRuntimeCulture = value.SchemaVersion >= SnapshotConstants.SchemaVersionV5;

        if (value.SchemaVersion >= SnapshotConstants.SchemaVersionV2)
        {
            writer.WritePropertyName("roster");
            if (value.Roster is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                WriteRoster(writer, value.Roster, includeHeroIdentity, includeRuntimeCulture);
            }
        }

        if (value.SchemaVersion >= SnapshotConstants.SchemaVersionV3)
        {
            writer.WritePropertyName("prisonerRoster");
            if (value.PrisonerRoster is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                WritePrisonerRoster(writer, value.PrisonerRoster, includeHeroIdentity, includeRuntimeCulture);
            }
        }

        writer.WriteEndObject();
    }

    private static void WritePrisonerRoster(Utf8JsonWriter writer, PrisonerRosterSnapshot prisonerRoster, bool includeHeroIdentity, bool includeRuntimeCulture)
    {
        writer.WriteStartObject();
        writer.WriteString("captureStatus", PrisonerRosterCaptureStatuses.ToWireString(prisonerRoster.CaptureStatus));

        writer.WritePropertyName("entries");
        if (prisonerRoster.Entries is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < prisonerRoster.Entries.Count; i++)
            {
                var entry = prisonerRoster.Entries[i];
                if (entry is null)
                {
                    writer.WriteNullValue();
                    continue;
                }

                writer.WriteStartObject();
                writer.WriteString("troopStringId", entry.TroopStringId);
                writer.WriteNumber("count", entry.Count);
                if (includeHeroIdentity)
                {
                    writer.WriteBoolean("isHero", entry.IsHero);
                    WriteNullableString(writer, "runtimeDisplayName", entry.RuntimeDisplayName);
                }
                if (includeRuntimeCulture)
                {
                    WriteNullableString(writer, "runtimeCultureId", entry.RuntimeCultureId);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        writer.WriteNumber("capturedTotalCount", prisonerRoster.CapturedTotalCount);

        writer.WritePropertyName("diagnosticCodes");
        if (prisonerRoster.DiagnosticCodes is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < prisonerRoster.DiagnosticCodes.Count; i++)
            {
                writer.WriteStringValue(prisonerRoster.DiagnosticCodes[i]);
            }
            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void WriteRoster(Utf8JsonWriter writer, PartyRosterSnapshot roster, bool includeHeroIdentity, bool includeRuntimeCulture)
    {
        writer.WriteStartObject();
        writer.WriteString("captureStatus", PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus));

        writer.WritePropertyName("entries");
        if (roster.Entries is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < roster.Entries.Count; i++)
            {
                var entry = roster.Entries[i];
                if (entry is null)
                {
                    writer.WriteNullValue();
                    continue;
                }

                writer.WriteStartObject();
                writer.WriteString("troopStringId", entry.TroopStringId);
                writer.WriteNumber("count", entry.Count);
                writer.WriteNumber("woundedCount", entry.WoundedCount);
                if (includeHeroIdentity)
                {
                    writer.WriteBoolean("isHero", entry.IsHero);
                    WriteNullableString(writer, "runtimeDisplayName", entry.RuntimeDisplayName);
                }
                if (includeRuntimeCulture)
                {
                    WriteNullableString(writer, "runtimeCultureId", entry.RuntimeCultureId);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        writer.WriteNumber("capturedTotalCount", roster.CapturedTotalCount);
        writer.WriteNumber("capturedWoundedCount", roster.CapturedWoundedCount);

        writer.WritePropertyName("diagnosticCodes");
        if (roster.DiagnosticCodes is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < roster.DiagnosticCodes.Count; i++)
            {
                writer.WriteStringValue(roster.DiagnosticCodes[i]);
            }
            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteNullableInt(Utf8JsonWriter writer, string name, int? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(name, value.Value);
        }
        else
        {
            writer.WriteNull(name);
        }
    }
}
