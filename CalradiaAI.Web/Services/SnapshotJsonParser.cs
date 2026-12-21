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

    private static readonly HashSet<string> AllowedV6Properties = new(AllowedV3Properties, StringComparer.Ordinal)
    {
        "worldContext"
    };

    private static readonly HashSet<string> AllowedWorldContextProperties = new(StringComparer.Ordinal)
    {
        "captureStatus",
        "playerFactionId",
        "playerFactionName",
        "playerPartyStrength",
        "playerHealthyTroopCount",
        "currentSettlementId",
        "currentSettlementName",
        "attachedArmy",
        "settlements",
        "diagnosticCodes"
    };

    private static readonly HashSet<string> AllowedV7WorldContextProperties = new(AllowedWorldContextProperties, StringComparer.Ordinal)
    {
        "playerKingdomId",
        "playerKingdomName",
        "isPlayerMercenary",
        "isPlayerKingdomRuler",
        "playerClanStrength",
        "kingdomCaptureStatus",
        "kingdoms"
    };

    private static readonly HashSet<string> AllowedKingdomStatusProperties = new(StringComparer.Ordinal)
    {
        "kingdomId",
        "name",
        "informalName",
        "cultureId",
        "leaderName",
        "rulingClanName",
        "isEliminated",
        "isPlayerKingdom",
        "currentTotalStrength",
        "clanCount",
        "activeLordPartyCount",
        "activeLordPartyTroopCount",
        "activeArmyCount",
        "activeArmyTotalTroopCount",
        "activeArmyTotalHealthyCount",
        "activeArmyTotalStrength",
        "armies",
        "townCount",
        "castleCount",
        "settlementNamesSample",
        "atWarWithKingdomIds",
        "atWarWithKingdomNames",
        "atWarWithMinorFactionCount",
        "alliedKingdomIds",
        "alliedKingdomNames",
        "isAtWarWithPlayer",
        "isAlliedWithPlayer",
        "playerStance",
        "missingFields"
    };

    private static readonly HashSet<string> AllowedKingdomArmyProperties = new(StringComparer.Ordinal)
    {
        "armyName",
        "leaderName",
        "partyCount",
        "totalManCount",
        "totalHealthyMembers",
        "totalStrength",
        "cohesion",
        "targetName"
    };

    private static readonly HashSet<string> AllowedKingdomWarStanceProperties = new(StringComparer.Ordinal)
    {
        "playerSideCasualties",
        "targetSideCasualties",
        "playerSideSuccessfulSieges",
        "targetSideSuccessfulSieges",
        "dailyTributePaidByPlayer"
    };

    private static readonly HashSet<string> AllowedAttachedArmyProperties = new(StringComparer.Ordinal)
    {
        "armyName",
        "leaderName",
        "partyCount",
        "totalManCount",
        "totalHealthyMembers",
        "totalStrength",
        "isPlayerLeader"
    };

    private static readonly HashSet<string> AllowedSettlementStatusProperties = new(StringComparer.Ordinal)
    {
        "settlementId",
        "name",
        "settlementType",
        "cultureId",
        "ownerClanName",
        "ownerFactionId",
        "ownerFactionName",
        "isAtWarWithPlayer",
        "isPlayerOwned",
        "garrisonCount",
        "garrisonWoundedCount",
        "garrisonStrength",
        "militiaCount",
        "militiaStrength",
        "stationedLordPartyCount",
        "stationedLordTroopCount",
        "stationedLordStrength",
        "wallLevel",
        "foodStocks",
        "isUnderSiege",
        "siegeAttackerCount",
        "siegeDefenderCount",
        "siegeAttackerStrength",
        "siegeDefenderStrength",
        "attackerSiegeEnginesCount",
        "defenderSiegeEnginesCount",
        "isPlayerSiege"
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

        if (utf8Json.Length > SnapshotConstants.MaxV7PayloadBytes)
        {
            return new SnapshotParseResult(
                null,
                [$"Request body cannot exceed {SnapshotConstants.MaxV7PayloadBytes} bytes."],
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
                    $"Unsupported schemaVersion: {schemaVersion}. Supported versions: {SnapshotConstants.SchemaVersionV1}, {SnapshotConstants.SchemaVersionV2}, {SnapshotConstants.SchemaVersionV3}, {SnapshotConstants.SchemaVersionV4}, {SnapshotConstants.SchemaVersionV5}, {SnapshotConstants.SchemaVersionV6}, {SnapshotConstants.SchemaVersionV7}.");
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
                SnapshotConstants.SchemaVersionV7 => AllowedV6Properties,
                SnapshotConstants.SchemaVersionV6 => AllowedV6Properties,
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
            WorldContextSnapshot? worldContext = null;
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

            if (schemaVersion >= SnapshotConstants.SchemaVersionV6 &&
                SnapshotConstants.IsSupportedSchemaVersion(schemaVersion))
            {
                worldContext = ParseWorldContext(properties, schemaVersion, errors);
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
                PrisonerRoster = prisonerRoster,
                WorldContext = worldContext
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

    private static WorldContextSnapshot? ParseWorldContext(
        Dictionary<string, JsonElement> rootProperties,
        int schemaVersion,
        List<string> errors)
    {
        if (!rootProperties.TryGetValue("worldContext", out var worldElement))
        {
            errors.Add($"worldContext property is required for schemaVersion {schemaVersion}.");
            return null;
        }

        if (worldElement.ValueKind != JsonValueKind.Object)
        {
            errors.Add("worldContext property must be a JSON object.");
            return null;
        }

        var allowedWorldProps = schemaVersion >= SnapshotConstants.SchemaVersionV7
            ? AllowedV7WorldContextProperties
            : AllowedWorldContextProperties;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in worldElement.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                errors.Add($"Duplicate JSON property in worldContext: '{property.Name}'.");
                continue;
            }

            if (!allowedWorldProps.Contains(property.Name))
            {
                errors.Add($"Unknown JSON property in worldContext: '{property.Name}'.");
                continue;
            }

            props[property.Name] = property.Value;
        }

        TryReadRequiredString(props, "captureStatus", errors, out var captureStatusRaw, "worldContext.captureStatus");
        var captureStatus = WorldContextCaptureStatus.Unavailable;
        if (!string.IsNullOrEmpty(captureStatusRaw) &&
            !WorldContextCaptureStatuses.TryParseWireString(captureStatusRaw, out captureStatus))
        {
            errors.Add($"worldContext.captureStatus has an invalid value: '{captureStatusRaw}'.");
        }

        TryReadOptionalString(props, "playerFactionId", errors, out var playerFactionId, "worldContext.playerFactionId");
        TryReadOptionalString(props, "playerFactionName", errors, out var playerFactionName, "worldContext.playerFactionName");
        TryReadOptionalFloat(props, "playerPartyStrength", errors, out var playerPartyStrength, "worldContext.playerPartyStrength");
        TryReadOptionalInt(props, "playerHealthyTroopCount", errors, out var playerHealthyTroopCount);
        TryReadOptionalString(props, "currentSettlementId", errors, out var currentSettlementId, "worldContext.currentSettlementId");
        TryReadOptionalString(props, "currentSettlementName", errors, out var currentSettlementName, "worldContext.currentSettlementName");

        AttachedArmySnapshot? attachedArmy = null;
        if (props.TryGetValue("attachedArmy", out var armyEl) && armyEl.ValueKind != JsonValueKind.Null)
        {
            attachedArmy = ParseAttachedArmy(armyEl, errors);
        }

        var settlements = ParseSettlements(props, errors);
        var diagnosticCodes = ParseStringArrayProperty(props, "diagnosticCodes", "worldContext.diagnosticCodes", SnapshotConstants.MaxWorldContextDiagnosticCodes, errors);

        string? playerKingdomId = null;
        string? playerKingdomName = null;
        bool? isPlayerMercenary = null;
        bool? isPlayerKingdomRuler = null;
        float? playerClanStrength = null;
        WorldContextCaptureStatus? kingdomCaptureStatus = null;
        IReadOnlyList<KingdomStatusSnapshot>? kingdoms = null;

        if (schemaVersion >= SnapshotConstants.SchemaVersionV7)
        {
            TryReadOptionalString(props, "playerKingdomId", errors, out playerKingdomId, "worldContext.playerKingdomId");
            TryReadOptionalString(props, "playerKingdomName", errors, out playerKingdomName, "worldContext.playerKingdomName");
            TryReadOptionalBool(props, "isPlayerMercenary", errors, out isPlayerMercenary, "worldContext.isPlayerMercenary");
            TryReadOptionalBool(props, "isPlayerKingdomRuler", errors, out isPlayerKingdomRuler, "worldContext.isPlayerKingdomRuler");
            TryReadOptionalFloat(props, "playerClanStrength", errors, out playerClanStrength, "worldContext.playerClanStrength");

            TryReadOptionalString(props, "kingdomCaptureStatus", errors, out var kStatusRaw, "worldContext.kingdomCaptureStatus");
            if (!string.IsNullOrEmpty(kStatusRaw))
            {
                if (WorldContextCaptureStatuses.TryParseWireString(kStatusRaw, out var parsedKStatus))
                {
                    kingdomCaptureStatus = parsedKStatus;
                }
                else
                {
                    errors.Add($"worldContext.kingdomCaptureStatus has an invalid value: '{kStatusRaw}'.");
                }
            }

            if (props.TryGetValue("kingdoms", out var kingdomsEl) && kingdomsEl.ValueKind != JsonValueKind.Null)
            {
                kingdoms = ParseKingdoms(kingdomsEl, errors);
            }
            else if (captureStatus != WorldContextCaptureStatus.Unavailable)
            {
                errors.Add("worldContext.kingdoms property is required for schemaVersion 7.");
            }
        }

        return new WorldContextSnapshot
        {
            CaptureStatus = captureStatus,
            PlayerFactionId = playerFactionId,
            PlayerFactionName = playerFactionName,
            PlayerPartyStrength = playerPartyStrength,
            PlayerHealthyTroopCount = playerHealthyTroopCount,
            CurrentSettlementId = currentSettlementId,
            CurrentSettlementName = currentSettlementName,
            AttachedArmy = attachedArmy,
            Settlements = settlements,
            DiagnosticCodes = diagnosticCodes,
            PlayerKingdomId = playerKingdomId,
            PlayerKingdomName = playerKingdomName,
            IsPlayerMercenary = isPlayerMercenary,
            IsPlayerKingdomRuler = isPlayerKingdomRuler,
            PlayerClanStrength = playerClanStrength,
            KingdomCaptureStatus = kingdomCaptureStatus,
            Kingdoms = kingdoms
        };
    }

    private static IReadOnlyList<KingdomStatusSnapshot> ParseKingdoms(JsonElement kingdomsEl, List<string> errors)
    {
        if (kingdomsEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add("worldContext.kingdoms must be a JSON array.");
            return Array.Empty<KingdomStatusSnapshot>();
        }

        var count = kingdomsEl.GetArrayLength();
        if (count > SnapshotConstants.MaxKingdomEntries)
        {
            errors.Add($"worldContext.kingdoms cannot exceed {SnapshotConstants.MaxKingdomEntries} entries.");
            return Array.Empty<KingdomStatusSnapshot>();
        }

        if (count == 0)
        {
            return Array.Empty<KingdomStatusSnapshot>();
        }

        var list = new List<KingdomStatusSnapshot>(count);
        var idx = 0;
        foreach (var itemEl in kingdomsEl.EnumerateArray())
        {
            var prefix = $"worldContext.kingdoms[{idx}]";
            if (itemEl.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{prefix} must be a JSON object.");
                idx++;
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var kp = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var p in itemEl.EnumerateObject())
            {
                if (!seen.Add(p.Name))
                {
                    errors.Add($"Duplicate JSON property in {prefix}: '{p.Name}'.");
                    continue;
                }

                if (!AllowedKingdomStatusProperties.Contains(p.Name))
                {
                    errors.Add($"Unknown JSON property in {prefix}: '{p.Name}'.");
                    continue;
                }

                kp[p.Name] = p.Value;
            }

            TryReadRequiredString(kp, "kingdomId", errors, out var kingdomId, $"{prefix}.kingdomId");
            TryReadRequiredString(kp, "name", errors, out var name, $"{prefix}.name");
            TryReadOptionalString(kp, "informalName", errors, out var informalName, $"{prefix}.informalName");
            TryReadOptionalString(kp, "cultureId", errors, out var cultureId, $"{prefix}.cultureId");
            TryReadOptionalString(kp, "leaderName", errors, out var leaderName, $"{prefix}.leaderName");
            TryReadOptionalString(kp, "rulingClanName", errors, out var rulingClanName, $"{prefix}.rulingClanName");
            TryReadRequiredBool(kp, "isEliminated", errors, out var isEliminated, $"{prefix}.isEliminated");
            TryReadRequiredBool(kp, "isPlayerKingdom", errors, out var isPlayerKingdom, $"{prefix}.isPlayerKingdom");
            TryReadOptionalFloat(kp, "currentTotalStrength", errors, out var currentTotalStrength, $"{prefix}.currentTotalStrength");
            TryReadOptionalInt(kp, "clanCount", errors, out var clanCount);
            TryReadOptionalInt(kp, "activeLordPartyCount", errors, out var activeLordPartyCount);
            TryReadOptionalInt(kp, "activeLordPartyTroopCount", errors, out var activeLordPartyTroopCount);
            TryReadOptionalInt(kp, "activeArmyCount", errors, out var activeArmyCount);
            TryReadOptionalInt(kp, "activeArmyTotalTroopCount", errors, out var activeArmyTotalTroopCount);
            TryReadOptionalInt(kp, "activeArmyTotalHealthyCount", errors, out var activeArmyTotalHealthyCount);
            TryReadOptionalFloat(kp, "activeArmyTotalStrength", errors, out var activeArmyTotalStrength, $"{prefix}.activeArmyTotalStrength");
            TryReadOptionalInt(kp, "townCount", errors, out var townCount);
            TryReadOptionalInt(kp, "castleCount", errors, out var castleCount);
            TryReadOptionalInt(kp, "atWarWithMinorFactionCount", errors, out var atWarWithMinorFactionCount);
            TryReadOptionalBool(kp, "isAtWarWithPlayer", errors, out var isAtWarWithPlayer, $"{prefix}.isAtWarWithPlayer");
            TryReadOptionalBool(kp, "isAlliedWithPlayer", errors, out var isAlliedWithPlayer, $"{prefix}.isAlliedWithPlayer");

            var armies = ParseKingdomArmies(kp, prefix, errors);
            var settlementNamesSample = ParseStringArrayProperty(kp, "settlementNamesSample", $"{prefix}.settlementNamesSample", SnapshotConstants.MaxKingdomSettlementSample, errors);
            var atWarWithKingdomIds = ParseStringArrayProperty(kp, "atWarWithKingdomIds", $"{prefix}.atWarWithKingdomIds", SnapshotConstants.MaxKingdomRelationEntries, errors);
            var atWarWithKingdomNames = ParseStringArrayProperty(kp, "atWarWithKingdomNames", $"{prefix}.atWarWithKingdomNames", SnapshotConstants.MaxKingdomRelationEntries, errors);
            var alliedKingdomIds = ParseStringArrayProperty(kp, "alliedKingdomIds", $"{prefix}.alliedKingdomIds", SnapshotConstants.MaxKingdomRelationEntries, errors);
            var alliedKingdomNames = ParseStringArrayProperty(kp, "alliedKingdomNames", $"{prefix}.alliedKingdomNames", SnapshotConstants.MaxKingdomRelationEntries, errors);
            var missingFields = ParseStringArrayProperty(kp, "missingFields", $"{prefix}.missingFields", SnapshotConstants.MaxKingdomMissingFields, errors);

            KingdomWarStanceSnapshot? stance = null;
            if (kp.TryGetValue("playerStance", out var stanceEl) && stanceEl.ValueKind != JsonValueKind.Null)
            {
                stance = ParseKingdomWarStance(stanceEl, $"{prefix}.playerStance", errors);
            }

            list.Add(new KingdomStatusSnapshot
            {
                KingdomId = kingdomId,
                Name = name,
                InformalName = informalName,
                CultureId = cultureId,
                LeaderName = leaderName,
                RulingClanName = rulingClanName,
                IsEliminated = isEliminated,
                IsPlayerKingdom = isPlayerKingdom,
                CurrentTotalStrength = currentTotalStrength,
                ClanCount = clanCount,
                ActiveLordPartyCount = activeLordPartyCount,
                ActiveLordPartyTroopCount = activeLordPartyTroopCount,
                ActiveArmyCount = activeArmyCount,
                ActiveArmyTotalTroopCount = activeArmyTotalTroopCount,
                ActiveArmyTotalHealthyCount = activeArmyTotalHealthyCount,
                ActiveArmyTotalStrength = activeArmyTotalStrength,
                Armies = armies,
                TownCount = townCount,
                CastleCount = castleCount,
                SettlementNamesSample = settlementNamesSample,
                AtWarWithKingdomIds = atWarWithKingdomIds,
                AtWarWithKingdomNames = atWarWithKingdomNames,
                AtWarWithMinorFactionCount = atWarWithMinorFactionCount,
                AlliedKingdomIds = alliedKingdomIds,
                AlliedKingdomNames = alliedKingdomNames,
                IsAtWarWithPlayer = isAtWarWithPlayer,
                IsAlliedWithPlayer = isAlliedWithPlayer,
                PlayerStance = stance,
                MissingFields = missingFields
            });
            idx++;
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static IReadOnlyList<KingdomArmySnapshot> ParseKingdomArmies(
        Dictionary<string, JsonElement> kingdomProps,
        string kingdomPrefix,
        List<string> errors)
    {
        if (!kingdomProps.TryGetValue("armies", out var armiesEl))
        {
            errors.Add($"{kingdomPrefix}.armies property is required.");
            return Array.Empty<KingdomArmySnapshot>();
        }

        if (armiesEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{kingdomPrefix}.armies must be a JSON array.");
            return Array.Empty<KingdomArmySnapshot>();
        }

        var count = armiesEl.GetArrayLength();
        if (count > SnapshotConstants.MaxKingdomArmiesPerKingdom)
        {
            errors.Add($"{kingdomPrefix}.armies cannot exceed {SnapshotConstants.MaxKingdomArmiesPerKingdom} entries.");
            return Array.Empty<KingdomArmySnapshot>();
        }

        if (count == 0)
        {
            return Array.Empty<KingdomArmySnapshot>();
        }

        var list = new List<KingdomArmySnapshot>(count);
        var idx = 0;
        foreach (var el in armiesEl.EnumerateArray())
        {
            var ap = $"{kingdomPrefix}.armies[{idx}]";
            if (el.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{ap} must be a JSON object.");
                idx++;
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var p in el.EnumerateObject())
            {
                if (!seen.Add(p.Name))
                {
                    errors.Add($"Duplicate JSON property in {ap}: '{p.Name}'.");
                    continue;
                }

                if (!AllowedKingdomArmyProperties.Contains(p.Name))
                {
                    errors.Add($"Unknown JSON property in {ap}: '{p.Name}'.");
                    continue;
                }

                props[p.Name] = p.Value;
            }

            TryReadOptionalString(props, "armyName", errors, out var armyName, $"{ap}.armyName");
            TryReadOptionalString(props, "leaderName", errors, out var leaderName, $"{ap}.leaderName");
            TryReadRequiredInt(props, "partyCount", errors, out var partyCount, $"{ap}.partyCount");
            TryReadRequiredInt(props, "totalManCount", errors, out var totalManCount, $"{ap}.totalManCount");
            TryReadRequiredInt(props, "totalHealthyMembers", errors, out var totalHealthyMembers, $"{ap}.totalHealthyMembers");
            TryReadOptionalFloat(props, "totalStrength", errors, out var totalStrength, $"{ap}.totalStrength");
            TryReadOptionalFloat(props, "cohesion", errors, out var cohesion, $"{ap}.cohesion");
            TryReadOptionalString(props, "targetName", errors, out var targetName, $"{ap}.targetName");

            list.Add(new KingdomArmySnapshot
            {
                ArmyName = armyName,
                LeaderName = leaderName,
                PartyCount = partyCount,
                TotalManCount = totalManCount,
                TotalHealthyMembers = totalHealthyMembers,
                TotalStrength = totalStrength,
                Cohesion = cohesion,
                TargetName = targetName
            });
            idx++;
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static KingdomWarStanceSnapshot? ParseKingdomWarStance(
        JsonElement stanceEl,
        string prefix,
        List<string> errors)
    {
        if (stanceEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{prefix} must be a JSON object or null.");
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in stanceEl.EnumerateObject())
        {
            if (!seen.Add(p.Name))
            {
                errors.Add($"Duplicate JSON property in {prefix}: '{p.Name}'.");
                continue;
            }

            if (!AllowedKingdomWarStanceProperties.Contains(p.Name))
            {
                errors.Add($"Unknown JSON property in {prefix}: '{p.Name}'.");
                continue;
            }

            props[p.Name] = p.Value;
        }

        TryReadOptionalInt(props, "playerSideCasualties", errors, out var playerCasualties);
        TryReadOptionalInt(props, "targetSideCasualties", errors, out var targetCasualties);
        TryReadOptionalInt(props, "playerSideSuccessfulSieges", errors, out var playerSieges);
        TryReadOptionalInt(props, "targetSideSuccessfulSieges", errors, out var targetSieges);
        TryReadOptionalInt(props, "dailyTributePaidByPlayer", errors, out var dailyTribute);

        return new KingdomWarStanceSnapshot
        {
            PlayerSideCasualties = playerCasualties,
            TargetSideCasualties = targetCasualties,
            PlayerSideSuccessfulSieges = playerSieges,
            TargetSideSuccessfulSieges = targetSieges,
            DailyTributePaidByPlayer = dailyTribute
        };
    }

    private static AttachedArmySnapshot? ParseAttachedArmy(JsonElement armyEl, List<string> errors)
    {
        if (armyEl.ValueKind != JsonValueKind.Object)
        {
            errors.Add("worldContext.attachedArmy must be a JSON object or null.");
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in armyEl.EnumerateObject())
        {
            if (!seen.Add(p.Name))
            {
                errors.Add($"Duplicate JSON property in worldContext.attachedArmy: '{p.Name}'.");
                continue;
            }
            if (!AllowedAttachedArmyProperties.Contains(p.Name))
            {
                errors.Add($"Unknown JSON property in worldContext.attachedArmy: '{p.Name}'.");
                continue;
            }
            props[p.Name] = p.Value;
        }

        TryReadOptionalString(props, "armyName", errors, out var armyName, "worldContext.attachedArmy.armyName");
        TryReadOptionalString(props, "leaderName", errors, out var leaderName, "worldContext.attachedArmy.leaderName");
        TryReadRequiredInt(props, "partyCount", errors, out var partyCount, "worldContext.attachedArmy.partyCount");
        TryReadRequiredInt(props, "totalManCount", errors, out var totalManCount, "worldContext.attachedArmy.totalManCount");
        TryReadRequiredInt(props, "totalHealthyMembers", errors, out var totalHealthyMembers, "worldContext.attachedArmy.totalHealthyMembers");
        TryReadOptionalFloat(props, "totalStrength", errors, out var totalStrength, "worldContext.attachedArmy.totalStrength");
        TryReadRequiredBool(props, "isPlayerLeader", errors, out var isPlayerLeader, "worldContext.attachedArmy.isPlayerLeader");

        return new AttachedArmySnapshot
        {
            ArmyName = armyName,
            LeaderName = leaderName,
            PartyCount = partyCount,
            TotalManCount = totalManCount,
            TotalHealthyMembers = totalHealthyMembers,
            TotalStrength = totalStrength,
            IsPlayerLeader = isPlayerLeader
        };
    }

    private static IReadOnlyList<SettlementStatusSnapshot> ParseSettlements(
        Dictionary<string, JsonElement> worldProps,
        List<string> errors)
    {
        if (!worldProps.TryGetValue("settlements", out var arrEl))
        {
            errors.Add("worldContext.settlements is required.");
            return Array.Empty<SettlementStatusSnapshot>();
        }

        if (arrEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add("worldContext.settlements must be a JSON array.");
            return Array.Empty<SettlementStatusSnapshot>();
        }

        var list = new List<SettlementStatusSnapshot>();
        var idx = 0;
        foreach (var item in arrEl.EnumerateArray())
        {
            var path = $"worldContext.settlements[{idx}]";
            idx++;
            if (list.Count >= SnapshotConstants.MaxSettlementEntries)
            {
                errors.Add($"worldContext.settlements cannot contain more than {SnapshotConstants.MaxSettlementEntries} entries.");
                break;
            }

            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{path} must be a JSON object.");
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var p in item.EnumerateObject())
            {
                if (!seen.Add(p.Name))
                {
                    errors.Add($"Duplicate JSON property in {path}: '{p.Name}'.");
                    continue;
                }
                if (!AllowedSettlementStatusProperties.Contains(p.Name))
                {
                    errors.Add($"Unknown JSON property in {path}: '{p.Name}'.");
                    continue;
                }
                props[p.Name] = p.Value;
            }

            TryReadRequiredString(props, "settlementId", errors, out var settlementId, $"{path}.settlementId");
            TryReadRequiredString(props, "name", errors, out var name, $"{path}.name");
            TryReadRequiredString(props, "settlementType", errors, out var settlementType, $"{path}.settlementType");
            TryReadOptionalString(props, "cultureId", errors, out var cultureId, $"{path}.cultureId");
            TryReadOptionalString(props, "ownerClanName", errors, out var ownerClanName, $"{path}.ownerClanName");
            TryReadOptionalString(props, "ownerFactionId", errors, out var ownerFactionId, $"{path}.ownerFactionId");
            TryReadOptionalString(props, "ownerFactionName", errors, out var ownerFactionName, $"{path}.ownerFactionName");
            TryReadOptionalBool(props, "isAtWarWithPlayer", errors, out var isAtWar, $"{path}.isAtWarWithPlayer");
            TryReadRequiredBool(props, "isPlayerOwned", errors, out var isPlayerOwned, $"{path}.isPlayerOwned");
            TryReadOptionalInt(props, "garrisonCount", errors, out var garrisonCount);
            TryReadOptionalInt(props, "garrisonWoundedCount", errors, out var garrisonWoundedCount);
            TryReadOptionalFloat(props, "garrisonStrength", errors, out var garrisonStrength, $"{path}.garrisonStrength");
            TryReadOptionalInt(props, "militiaCount", errors, out var militiaCount);
            TryReadOptionalFloat(props, "militiaStrength", errors, out var militiaStrength, $"{path}.militiaStrength");
            TryReadOptionalInt(props, "stationedLordPartyCount", errors, out var lordParties);
            TryReadOptionalInt(props, "stationedLordTroopCount", errors, out var lordTroops);
            TryReadOptionalFloat(props, "stationedLordStrength", errors, out var lordStrength, $"{path}.stationedLordStrength");
            TryReadOptionalInt(props, "wallLevel", errors, out var wallLevel);
            TryReadOptionalFloat(props, "foodStocks", errors, out var foodStocks, $"{path}.foodStocks");
            TryReadRequiredBool(props, "isUnderSiege", errors, out var isUnderSiege, $"{path}.isUnderSiege");
            TryReadOptionalInt(props, "siegeAttackerCount", errors, out var siegeAttackerCount);
            TryReadOptionalInt(props, "siegeDefenderCount", errors, out var siegeDefenderCount);
            TryReadOptionalFloat(props, "siegeAttackerStrength", errors, out var siegeAttackerStrength, $"{path}.siegeAttackerStrength");
            TryReadOptionalFloat(props, "siegeDefenderStrength", errors, out var siegeDefenderStrength, $"{path}.siegeDefenderStrength");
            TryReadOptionalInt(props, "attackerSiegeEnginesCount", errors, out var attackerEngines);
            TryReadOptionalInt(props, "defenderSiegeEnginesCount", errors, out var defenderEngines);
            TryReadOptionalBool(props, "isPlayerSiege", errors, out var isPlayerSiege, $"{path}.isPlayerSiege");

            list.Add(new SettlementStatusSnapshot
            {
                SettlementId = settlementId,
                Name = name,
                SettlementType = settlementType,
                CultureId = cultureId,
                OwnerClanName = ownerClanName,
                OwnerFactionId = ownerFactionId,
                OwnerFactionName = ownerFactionName,
                IsAtWarWithPlayer = isAtWar,
                IsPlayerOwned = isPlayerOwned,
                GarrisonCount = garrisonCount,
                GarrisonWoundedCount = garrisonWoundedCount,
                GarrisonStrength = garrisonStrength,
                MilitiaCount = militiaCount,
                MilitiaStrength = militiaStrength,
                StationedLordPartyCount = lordParties,
                StationedLordTroopCount = lordTroops,
                StationedLordStrength = lordStrength,
                WallLevel = wallLevel,
                FoodStocks = foodStocks,
                IsUnderSiege = isUnderSiege,
                SiegeAttackerCount = siegeAttackerCount,
                SiegeDefenderCount = siegeDefenderCount,
                SiegeAttackerStrength = siegeAttackerStrength,
                SiegeDefenderStrength = siegeDefenderStrength,
                AttackerSiegeEnginesCount = attackerEngines,
                DefenderSiegeEnginesCount = defenderEngines,
                IsPlayerSiege = isPlayerSiege
            });
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static IReadOnlyList<string> ParseStringArrayProperty(
        Dictionary<string, JsonElement> props,
        string name,
        string displayName,
        int maxCount,
        List<string> errors)
    {
        if (!props.TryGetValue(name, out var arrEl))
        {
            errors.Add($"{displayName} is required.");
            return Array.Empty<string>();
        }

        if (arrEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{displayName} must be a JSON array.");
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (var el in arrEl.EnumerateArray())
        {
            if (list.Count >= maxCount)
            {
                errors.Add($"{displayName} cannot contain more than {maxCount} entries.");
                break;
            }

            if (el.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{displayName} elements must be strings.");
                continue;
            }

            list.Add(el.GetString() ?? string.Empty);
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static void TryReadOptionalBool(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out bool? value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = null;
        if (!properties.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.True) { value = true; return; }
        if (element.ValueKind == JsonValueKind.False) { value = false; return; }
        errors.Add($"{label} must be a boolean or null.");
    }

    private static void TryReadOptionalFloat(
        Dictionary<string, JsonElement> properties,
        string name,
        List<string> errors,
        out float? value,
        string? displayName = null)
    {
        var label = displayName ?? name;
        value = null;
        if (!properties.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetSingle(out var parsed) || float.IsNaN(parsed) || float.IsInfinity(parsed))
        {
            errors.Add($"{label} must be a finite number or null.");
            return;
        }

        value = parsed;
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
