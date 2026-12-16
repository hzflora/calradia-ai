using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CalradiaAI.Contracts;

namespace CalradiaAI.Web.Services;

public sealed record SnapshotParseResult(
    CampaignSnapshot? Snapshot,
    IReadOnlyList<string> Errors,
    bool PayloadTooLarge = false)
{
    public bool IsValid => Snapshot is not null && Errors.Count == 0 && !PayloadTooLarge;
}

public static partial class SnapshotJsonParser
{
    private static readonly HashSet<string> AllowedV1Properties = new(StringComparer.Ordinal)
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

    private static readonly HashSet<string> AllowedV2Properties = new(AllowedV1Properties, StringComparer.Ordinal)
    {
        "roster"
    };

    private static readonly HashSet<string> AllowedV3Properties = new(AllowedV2Properties, StringComparer.Ordinal)
    {
        "prisonerRoster"
    };

    private static readonly HashSet<string> AllowedRosterProperties = new(StringComparer.Ordinal)
    {
        "captureStatus",
        "entries",
        "capturedTotalCount",
        "capturedWoundedCount",
        "diagnosticCodes"
    };

    private static readonly HashSet<string> AllowedRosterEntryProperties = new(StringComparer.Ordinal)
    {
        "troopStringId",
        "count",
        "woundedCount"
    };

    private static readonly HashSet<string> AllowedV4RosterEntryProperties = new(AllowedRosterEntryProperties, StringComparer.Ordinal)
    {
        "isHero",
        "runtimeDisplayName"
    };

    private static readonly HashSet<string> AllowedV5RosterEntryProperties = new(AllowedV4RosterEntryProperties, StringComparer.Ordinal)
    {
        "runtimeCultureId"
    };

    private static readonly HashSet<string> AllowedPrisonerRosterProperties = new(StringComparer.Ordinal)
    {
        "captureStatus",
        "entries",
        "capturedTotalCount",
        "diagnosticCodes"
    };

    private static readonly HashSet<string> AllowedPrisonerRosterEntryProperties = new(StringComparer.Ordinal)
    {
        "troopStringId",
        "count"
    };

    private static readonly HashSet<string> AllowedV4PrisonerRosterEntryProperties = new(AllowedPrisonerRosterEntryProperties, StringComparer.Ordinal)
    {
        "isHero",
        "runtimeDisplayName"
    };

    private static readonly HashSet<string> AllowedV5PrisonerRosterEntryProperties = new(AllowedV4PrisonerRosterEntryProperties, StringComparer.Ordinal)
    {
        "runtimeCultureId"
    };

    public static SnapshotParseResult ParseAndValidate(ReadOnlyMemory<byte> utf8Json, DateTimeOffset utcNow)
    {
        var parsed = ParseCore(utf8Json);
        if (!parsed.IsValid || parsed.Snapshot is null)
        {
            return parsed;
        }

        var validation = SnapshotValidator.Validate(parsed.Snapshot, utcNow);
        return validation.IsValid
            ? new SnapshotParseResult(parsed.Snapshot, Array.Empty<string>())
            : new SnapshotParseResult(null, validation.Errors);
    }

    internal static SnapshotParseResult ParseWithoutTimeValidation(ReadOnlyMemory<byte> utf8Json) =>
        ParseCore(utf8Json);

    private static SnapshotParseResult ParseCore(ReadOnlyMemory<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            return new SnapshotParseResult(null, ["Request body cannot be empty."]);
        }

        if (utf8Json.Length > SnapshotConstants.MaxV5PayloadBytes)
        {
            return new SnapshotParseResult(
                null,
                [$"Request body cannot exceed {SnapshotConstants.MaxV5PayloadBytes} bytes."],
                PayloadTooLarge: true);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 16
            });
        }
        catch (JsonException)
        {
            return new SnapshotParseResult(null, ["Invalid JSON payload."]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new SnapshotParseResult(null, ["JSON root must be an object."]);
            }

            var errors = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    errors.Add($"Duplicate JSON property: '{property.Name}'.");
                    continue;
                }

                properties[property.Name] = property.Value;
            }

            if (!TryReadRequiredInt(properties, "schemaVersion", errors, out var schemaVersion))
            {
                schemaVersion = 0;
            }
            else if (!SnapshotConstants.IsSupportedSchemaVersion(schemaVersion))
            {
                errors.Add(
                    $"Unsupported schemaVersion: {schemaVersion}. Supported versions: {SnapshotConstants.SchemaVersionV1}, {SnapshotConstants.SchemaVersionV2}, {SnapshotConstants.SchemaVersionV3}, {SnapshotConstants.SchemaVersionV4}, {SnapshotConstants.SchemaVersionV5}.");
            }
            else
            {
                var maxBytes = SnapshotConstants.GetMaxPayloadBytesForVersion(schemaVersion);
                if (utf8Json.Length > maxBytes)
                {
                    return new SnapshotParseResult(
                        null,
                        [$"schemaVersion {schemaVersion} payload cannot exceed {maxBytes} bytes."],
                        PayloadTooLarge: true);
                }
            }

            var allowedRoot = schemaVersion switch
            {
                SnapshotConstants.SchemaVersionV5 => AllowedV3Properties,
                SnapshotConstants.SchemaVersionV4 => AllowedV3Properties,
                SnapshotConstants.SchemaVersionV3 => AllowedV3Properties,
                SnapshotConstants.SchemaVersionV2 => AllowedV2Properties,
                _ => AllowedV1Properties
            };

            foreach (var propName in properties.Keys)
            {
                if (!allowedRoot.Contains(propName))
                {
                    errors.Add($"Unknown or unsupported JSON property for schemaVersion {schemaVersion}: '{propName}'.");
                }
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

            PartyRosterSnapshot? roster = null;
            PrisonerRosterSnapshot? prisonerRoster = null;
            if (schemaVersion >= SnapshotConstants.SchemaVersionV2 &&
                SnapshotConstants.IsSupportedSchemaVersion(schemaVersion))
            {
                roster = ParseRoster(properties, schemaVersion, errors);
            }

            if (schemaVersion >= SnapshotConstants.SchemaVersionV3 &&
                SnapshotConstants.IsSupportedSchemaVersion(schemaVersion))
            {
                prisonerRoster = ParsePrisonerRoster(properties, schemaVersion, errors);
            }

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
                TroopCount = troopCount,
                Roster = roster,
                PrisonerRoster = prisonerRoster
            };

            return new SnapshotParseResult(snapshot, Array.Empty<string>());
        }
    }

    private static PartyRosterSnapshot? ParseRoster(
        Dictionary<string, JsonElement> rootProperties,
        int schemaVersion,
        List<string> errors)
    {
        if (!rootProperties.TryGetValue("roster", out var rosterElement))
        {
            errors.Add($"roster property is required for schemaVersion {schemaVersion}.");
            return null;
        }

        if (rosterElement.ValueKind != JsonValueKind.Object)
        {
            errors.Add("roster property must be a JSON object.");
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        foreach (var prop in rosterElement.EnumerateObject())
        {
            if (!seen.Add(prop.Name))
            {
                errors.Add($"Duplicate JSON property in roster: '{prop.Name}'.");
                continue;
            }

            if (!AllowedRosterProperties.Contains(prop.Name))
            {
                errors.Add($"Unknown or unsupported JSON property in roster: '{prop.Name}'.");
                continue;
            }

            props[prop.Name] = prop.Value;
        }

        TryReadRequiredString(props, "captureStatus", errors, out var statusRaw);
        PartyRosterCaptureStatus captureStatus = default;
        if (!string.IsNullOrEmpty(statusRaw) &&
            !PartyRosterCaptureStatuses.TryParse(statusRaw, out captureStatus))
        {
            errors.Add($"Invalid roster.captureStatus '{statusRaw}'. Expected 'Complete', 'Partial', or 'Unavailable'.");
        }

        TryReadRequiredInt(props, "capturedTotalCount", errors, out var capturedTotalCount);
        TryReadRequiredInt(props, "capturedWoundedCount", errors, out var capturedWoundedCount);

        var entries = ParseRosterEntries(props, schemaVersion, errors);
        var diagnosticCodes = ParseDiagnosticCodes(props, "roster.diagnosticCodes", SnapshotConstants.MaxRosterDiagnosticCodes, errors);

        return new PartyRosterSnapshot
        {
            CaptureStatus = captureStatus,
            Entries = entries,
            CapturedTotalCount = capturedTotalCount,
            CapturedWoundedCount = capturedWoundedCount,
            DiagnosticCodes = diagnosticCodes
        };
    }

    private static PrisonerRosterSnapshot? ParsePrisonerRoster(
        Dictionary<string, JsonElement> rootProperties,
        int schemaVersion,
        List<string> errors)
    {
        if (!rootProperties.TryGetValue("prisonerRoster", out var prisonerElement))
        {
            errors.Add($"prisonerRoster property is required for schemaVersion {schemaVersion}.");
            return null;
        }

        if (prisonerElement.ValueKind != JsonValueKind.Object)
        {
            errors.Add("prisonerRoster property must be a JSON object.");
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        foreach (var prop in prisonerElement.EnumerateObject())
        {
            if (!seen.Add(prop.Name))
            {
                errors.Add($"Duplicate JSON property in prisonerRoster: '{prop.Name}'.");
                continue;
            }

            if (!AllowedPrisonerRosterProperties.Contains(prop.Name))
            {
                errors.Add($"Unknown or unsupported JSON property in prisonerRoster: '{prop.Name}'.");
                continue;
            }

            props[prop.Name] = prop.Value;
        }

        TryReadRequiredString(props, "captureStatus", errors, out var statusRaw, "prisonerRoster.captureStatus");
        PrisonerRosterCaptureStatus captureStatus = default;
        if (!string.IsNullOrEmpty(statusRaw) &&
            !PrisonerRosterCaptureStatuses.TryParse(statusRaw, out captureStatus))
        {
            errors.Add($"Invalid prisonerRoster.captureStatus '{statusRaw}'. Expected 'Complete', 'Partial', or 'Unavailable'.");
        }

        TryReadRequiredInt(props, "capturedTotalCount", errors, out var capturedTotalCount, "prisonerRoster.capturedTotalCount");

        var entries = ParsePrisonerRosterEntries(props, schemaVersion, errors);
        var diagnosticCodes = ParseDiagnosticCodes(props, "prisonerRoster.diagnosticCodes", SnapshotConstants.MaxPrisonerDiagnosticCodes, errors);

        return new PrisonerRosterSnapshot
        {
            CaptureStatus = captureStatus,
            Entries = entries,
            CapturedTotalCount = capturedTotalCount,
            DiagnosticCodes = diagnosticCodes
        };
    }

    private static IReadOnlyList<PrisonerRosterEntry> ParsePrisonerRosterEntries(
        Dictionary<string, JsonElement> prisonerProps,
        int schemaVersion,
        List<string> errors)
    {
        if (!prisonerProps.TryGetValue("entries", out var entriesEl))
        {
            errors.Add("prisonerRoster.entries property is required.");
            return Array.Empty<PrisonerRosterEntry>();
        }

        if (entriesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add("prisonerRoster.entries must be a JSON array.");
            return Array.Empty<PrisonerRosterEntry>();
        }

        var count = entriesEl.GetArrayLength();
        if (count > SnapshotConstants.MaxPrisonerRosterEntries)
        {
            errors.Add($"prisonerRoster.entries cannot exceed {SnapshotConstants.MaxPrisonerRosterEntries} entries.");
            return Array.Empty<PrisonerRosterEntry>();
        }

        if (count == 0)
        {
            return Array.Empty<PrisonerRosterEntry>();
        }

        var includeHeroIdentity = schemaVersion >= SnapshotConstants.SchemaVersionV4;
        var includeRuntimeCulture = schemaVersion >= SnapshotConstants.SchemaVersionV5;
        var allowedEntryProps = includeRuntimeCulture
            ? AllowedV5PrisonerRosterEntryProperties
            : includeHeroIdentity
                ? AllowedV4PrisonerRosterEntryProperties
                : AllowedPrisonerRosterEntryProperties;

        var list = new List<PrisonerRosterEntry>(count);
        var idx = 0;
        foreach (var itemEl in entriesEl.EnumerateArray())
        {
            if (itemEl.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"prisonerRoster.entries[{idx}] must be a JSON object.");
                idx++;
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var entryProps = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in itemEl.EnumerateObject())
            {
                if (!seen.Add(prop.Name))
                {
                    errors.Add($"Duplicate JSON property in prisonerRoster.entries[{idx}]: '{prop.Name}'.");
                    continue;
                }

                if (!allowedEntryProps.Contains(prop.Name))
                {
                    errors.Add($"Unknown or unsupported JSON property in prisonerRoster.entries[{idx}]: '{prop.Name}'.");
                    continue;
                }

                entryProps[prop.Name] = prop.Value;
            }

            TryReadRequiredString(entryProps, "troopStringId", errors, out var troopStringId, $"prisonerRoster.entries[{idx}].troopStringId");
            TryReadRequiredInt(entryProps, "count", errors, out var entryCount, $"prisonerRoster.entries[{idx}].count");

            var isHero = false;
            string? runtimeDisplayName = null;
            string? runtimeCultureId = null;
            if (includeHeroIdentity)
            {
                TryReadRequiredBool(entryProps, "isHero", errors, out isHero, $"prisonerRoster.entries[{idx}].isHero");
                TryReadOptionalString(entryProps, "runtimeDisplayName", errors, out runtimeDisplayName, $"prisonerRoster.entries[{idx}].runtimeDisplayName");
            }

            if (includeRuntimeCulture)
            {
                TryReadOptionalString(entryProps, "runtimeCultureId", errors, out runtimeCultureId, $"prisonerRoster.entries[{idx}].runtimeCultureId");
            }

            list.Add(new PrisonerRosterEntry
            {
                TroopStringId = troopStringId,
                Count = entryCount,
                IsHero = isHero,
                RuntimeDisplayName = runtimeDisplayName,
                RuntimeCultureId = runtimeCultureId
            });
            idx++;
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static IReadOnlyList<PartyRosterEntry> ParseRosterEntries(
        Dictionary<string, JsonElement> rosterProps,
        int schemaVersion,
        List<string> errors)
    {
        if (!rosterProps.TryGetValue("entries", out var entriesEl))
        {
            errors.Add("roster.entries property is required.");
            return Array.Empty<PartyRosterEntry>();
        }

        if (entriesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add("roster.entries must be a JSON array.");
            return Array.Empty<PartyRosterEntry>();
        }

        var count = entriesEl.GetArrayLength();
        if (count > SnapshotConstants.MaxRosterEntries)
        {
            errors.Add($"roster.entries cannot exceed {SnapshotConstants.MaxRosterEntries} entries.");
            return Array.Empty<PartyRosterEntry>();
        }

        if (count == 0)
        {
            return Array.Empty<PartyRosterEntry>();
        }

        var includeHeroIdentity = schemaVersion >= SnapshotConstants.SchemaVersionV4;
        var includeRuntimeCulture = schemaVersion >= SnapshotConstants.SchemaVersionV5;
        var allowedEntryProps = includeRuntimeCulture
            ? AllowedV5RosterEntryProperties
            : includeHeroIdentity
                ? AllowedV4RosterEntryProperties
                : AllowedRosterEntryProperties;

        var list = new List<PartyRosterEntry>(count);
        var idx = 0;
        foreach (var itemEl in entriesEl.EnumerateArray())
        {
            if (itemEl.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"roster.entries[{idx}] must be a JSON object.");
                idx++;
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var entryProps = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in itemEl.EnumerateObject())
            {
                if (!seen.Add(prop.Name))
                {
                    errors.Add($"Duplicate JSON property in roster.entries[{idx}]: '{prop.Name}'.");
                    continue;
                }

                if (!allowedEntryProps.Contains(prop.Name))
                {
                    errors.Add($"Unknown or unsupported JSON property in roster.entries[{idx}]: '{prop.Name}'.");
                    continue;
                }

                entryProps[prop.Name] = prop.Value;
            }

            TryReadRequiredString(entryProps, "troopStringId", errors, out var troopStringId, $"roster.entries[{idx}].troopStringId");
            TryReadRequiredInt(entryProps, "count", errors, out var entryCount, $"roster.entries[{idx}].count");
            TryReadRequiredInt(entryProps, "woundedCount", errors, out var woundedCount, $"roster.entries[{idx}].woundedCount");

            var isHero = false;
            string? runtimeDisplayName = null;
            string? runtimeCultureId = null;
            if (includeHeroIdentity)
            {
                TryReadRequiredBool(entryProps, "isHero", errors, out isHero, $"roster.entries[{idx}].isHero");
                TryReadOptionalString(entryProps, "runtimeDisplayName", errors, out runtimeDisplayName, $"roster.entries[{idx}].runtimeDisplayName");
            }

            if (includeRuntimeCulture)
            {
                TryReadOptionalString(entryProps, "runtimeCultureId", errors, out runtimeCultureId, $"roster.entries[{idx}].runtimeCultureId");
            }

            list.Add(new PartyRosterEntry
            {
                TroopStringId = troopStringId,
                Count = entryCount,
                WoundedCount = woundedCount,
                IsHero = isHero,
                RuntimeDisplayName = runtimeDisplayName,
                RuntimeCultureId = runtimeCultureId
            });
            idx++;
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static IReadOnlyList<string> ParseDiagnosticCodes(
        Dictionary<string, JsonElement> rosterProps,
        string fieldPath,
        int maxCodes,
        List<string> errors)
    {
        if (!rosterProps.TryGetValue("diagnosticCodes", out var codesEl))
        {
            errors.Add($"{fieldPath} property is required.");
            return Array.Empty<string>();
        }

        if (codesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{fieldPath} must be a JSON array.");
            return Array.Empty<string>();
        }

        var count = codesEl.GetArrayLength();
        if (count > maxCodes)
        {
            errors.Add($"{fieldPath} cannot exceed {maxCodes} codes.");
            return Array.Empty<string>();
        }

        if (count == 0)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>(count);
        var idx = 0;
        foreach (var el in codesEl.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{fieldPath}[{idx}] must be a string.");
            }
            else
            {
                list.Add(el.GetString() ?? string.Empty);
            }
            idx++;
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static bool TryReadRequiredInt(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out int value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = 0;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{label} is required.");
            return false;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out value))
        {
            errors.Add($"{label} must be an Int32 integer.");
            return false;
        }

        return true;
    }

    private static void TryReadRequiredString(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out string value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = string.Empty;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{label} is required.");
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{label} must be a string.");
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
            errors.Add($"{name} is required.");
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{name} must be an ISO-8601 UTC timestamp string.");
            return;
        }

        var raw = element.GetString();
        if (string.IsNullOrWhiteSpace(raw) ||
            !IsoOffsetTimestampRegex().IsMatch(raw) ||
            !DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            errors.Add($"{name} is not a valid ISO-8601 UTC timestamp.");
            return;
        }

        value = parsed.ToUniversalTime();
    }

    private static void TryReadRequiredBool(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out bool value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = false;
        if (!properties.TryGetValue(name, out var element))
        {
            errors.Add($"{label} is required.");
            return;
        }

        if (element.ValueKind == JsonValueKind.True)
        {
            value = true;
            return;
        }

        if (element.ValueKind == JsonValueKind.False)
        {
            value = false;
            return;
        }

        errors.Add($"{label} must be a boolean.");
    }

    private static void TryReadOptionalString(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out string? value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = null;
        if (!properties.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{label} must be a string or null.");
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
            errors.Add($"{name} must be an Int32 integer or null.");
            return;
        }

        value = parsed;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoOffsetTimestampRegex();
}
