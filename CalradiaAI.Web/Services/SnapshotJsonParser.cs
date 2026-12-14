using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CalradiaAI.Contracts;

namespace CalradiaAI.Web.Services;

public sealed record SnapshotParseResult(
    CampaignSnapshot? Snapshot,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Snapshot is not null && Errors.Count == 0;
}

public static partial class SnapshotJsonParser
{
    private static readonly HashSet<string> AllowedProperties = new(StringComparer.Ordinal)
    {
        "schemaVersion",
        "sessionId",
        "capturedAtUtc",
        "source",
        "gameState",
        "playerName",
        "clanName",
        "culture",
        "gold",
        "troopCount"
    };

    public static SnapshotParseResult ParseAndValidate(ReadOnlyMemory<byte> utf8Json, DateTimeOffset utcNow)
    {
        if (utf8Json.IsEmpty)
        {
            return new SnapshotParseResult(null, ["İstek gövdesi boş olamaz."]);
        }

        if (utf8Json.Length > SnapshotConstants.MaxPayloadBytes)
        {
            return new SnapshotParseResult(null, [$"İstek gövdesi en fazla {SnapshotConstants.MaxPayloadBytes} bayt olabilir."]);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 8
            });
        }
        catch (JsonException)
        {
            return new SnapshotParseResult(null, ["Geçersiz JSON biçimi."]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new SnapshotParseResult(null, ["JSON kökü bir nesne olmalıdır."]);
            }

            var errors = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    errors.Add($"Yinelenen JSON alanı: '{property.Name}'.");
                    continue;
                }

                if (!AllowedProperties.Contains(property.Name))
                {
                    errors.Add($"Bilinmeyen veya desteklenmeyen alan: '{property.Name}'.");
                    continue;
                }

                properties[property.Name] = property.Value;
            }

            int schemaVersion = 0;
            if (!TryReadRequiredInt(properties, "schemaVersion", errors, out schemaVersion))
            {
                schemaVersion = 0;
            }

            TryReadRequiredString(properties, "sessionId", errors, out var sessionId);
            TryReadRequiredUtcTimestamp(properties, "capturedAtUtc", errors, out var capturedAtUtc);
            TryReadRequiredString(properties, "source", errors, out var source);
            TryReadRequiredString(properties, "gameState", errors, out var gameState);

            TryReadOptionalString(properties, "playerName", errors, out var playerName);
            TryReadOptionalString(properties, "clanName", errors, out var clanName);
            TryReadOptionalString(properties, "culture", errors, out var culture);
            TryReadOptionalInt(properties, "gold", errors, out var gold);
            TryReadOptionalInt(properties, "troopCount", errors, out var troopCount);

            if (errors.Count > 0)
            {
                return new SnapshotParseResult(null, errors);
            }

            var snapshot = new CampaignSnapshot
            {
                SchemaVersion = schemaVersion,
                SessionId = sessionId,
                CapturedAtUtc = capturedAtUtc,
                Source = source,
                GameState = gameState,
                PlayerName = playerName,
                ClanName = clanName,
                Culture = culture,
                Gold = gold,
                TroopCount = troopCount
            };

            var validation = SnapshotValidator.Validate(snapshot, utcNow);
            return validation.IsValid
                ? new SnapshotParseResult(snapshot, Array.Empty<string>())
                : new SnapshotParseResult(null, validation.Errors);
        }
    }

    private static bool TryReadRequiredInt(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out int value)
    {
        value = 0;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{name} alanı zorunludur.");
            return false;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out value))
        {
            errors.Add($"{name} alanı tam sayı olmalıdır.");
            return false;
        }

        return true;
    }

    private static void TryReadRequiredString(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out string value)
    {
        value = string.Empty;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{name} alanı zorunludur.");
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{name} alanı metin olmalıdır.");
            return;
        }

        value = element.GetString() ?? string.Empty;
    }

    private static void TryReadRequiredUtcTimestamp(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out DateTimeOffset value)
    {
        value = default;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{name} alanı zorunludur.");
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{name} alanı ISO-8601 UTC zaman damgası metni olmalıdır.");
            return;
        }

        var raw = element.GetString();
        if (string.IsNullOrWhiteSpace(raw) ||
            !IsoOffsetTimestampRegex().IsMatch(raw) ||
            !DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            errors.Add($"{name} geçerli bir ISO-8601 UTC zaman damgası değil.");
            return;
        }

        value = parsed.ToUniversalTime();
    }

    private static void TryReadOptionalString(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out string? value)
    {
        value = null;
        if (!properties.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{name} alanı metin veya null olmalıdır.");
            return;
        }

        value = element.GetString();
    }

    private static void TryReadOptionalInt(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out int? value)
    {
        value = null;
        if (!properties.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var parsed))
        {
            errors.Add($"{name} alanı tam sayı veya null olmalıdır.");
            return;
        }

        value = parsed;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoOffsetTimestampRegex();
}
