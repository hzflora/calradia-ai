using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalradiaAI.Contracts;

namespace CalradiaAI.Web.Services;

/// <summary>
/// Version-aware <see cref="JsonConverter{T}"/> for <see cref="CampaignSnapshot"/> used by ASP.NET Core
/// HTTP JSON responses and SignalR hub broadcasts.
/// Guarantees V1 snapshots emit the exact 10 V1 properties without adding <c>"roster": null</c>,
/// while V2 snapshots include the full <c>roster</c> object.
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

        if (value.SchemaVersion >= SnapshotConstants.SchemaVersionV2)
        {
            writer.WritePropertyName("roster");
            if (value.Roster is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                WriteRoster(writer, value.Roster);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteRoster(Utf8JsonWriter writer, PartyRosterSnapshot roster)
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
