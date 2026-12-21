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

        if (value.SchemaVersion >= SnapshotConstants.SchemaVersionV6)
        {
            writer.WritePropertyName("worldContext");
            if (value.WorldContext is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                WriteWorldContext(writer, value.WorldContext, includeKingdoms: value.SchemaVersion >= SnapshotConstants.SchemaVersionV7);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteWorldContext(Utf8JsonWriter writer, WorldContextSnapshot world, bool includeKingdoms)
    {
        writer.WriteStartObject();
        writer.WriteString("captureStatus", WorldContextCaptureStatuses.ToWireString(world.CaptureStatus));
        WriteNullableString(writer, "playerFactionId", world.PlayerFactionId);
        WriteNullableString(writer, "playerFactionName", world.PlayerFactionName);
        WriteNullableFloat(writer, "playerPartyStrength", world.PlayerPartyStrength);
        WriteNullableInt(writer, "playerHealthyTroopCount", world.PlayerHealthyTroopCount);
        WriteNullableString(writer, "currentSettlementId", world.CurrentSettlementId);
        WriteNullableString(writer, "currentSettlementName", world.CurrentSettlementName);

        writer.WritePropertyName("attachedArmy");
        if (world.AttachedArmy is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            var army = world.AttachedArmy;
            writer.WriteStartObject();
            WriteNullableString(writer, "armyName", army.ArmyName);
            WriteNullableString(writer, "leaderName", army.LeaderName);
            writer.WriteNumber("partyCount", army.PartyCount);
            writer.WriteNumber("totalManCount", army.TotalManCount);
            writer.WriteNumber("totalHealthyMembers", army.TotalHealthyMembers);
            WriteNullableFloat(writer, "totalStrength", army.TotalStrength);
            writer.WriteBoolean("isPlayerLeader", army.IsPlayerLeader);
            writer.WriteEndObject();
        }

        writer.WritePropertyName("settlements");
        if (world.Settlements is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < world.Settlements.Count; i++)
            {
                var s = world.Settlements[i];
                if (s is null)
                {
                    writer.WriteNullValue();
                    continue;
                }

                writer.WriteStartObject();
                writer.WriteString("settlementId", s.SettlementId);
                writer.WriteString("name", s.Name);
                writer.WriteString("settlementType", s.SettlementType);
                WriteNullableString(writer, "cultureId", s.CultureId);
                WriteNullableString(writer, "ownerClanName", s.OwnerClanName);
                WriteNullableString(writer, "ownerFactionId", s.OwnerFactionId);
                WriteNullableString(writer, "ownerFactionName", s.OwnerFactionName);
                WriteNullableBool(writer, "isAtWarWithPlayer", s.IsAtWarWithPlayer);
                writer.WriteBoolean("isPlayerOwned", s.IsPlayerOwned);
                WriteNullableInt(writer, "garrisonCount", s.GarrisonCount);
                WriteNullableInt(writer, "garrisonWoundedCount", s.GarrisonWoundedCount);
                WriteNullableFloat(writer, "garrisonStrength", s.GarrisonStrength);
                WriteNullableInt(writer, "militiaCount", s.MilitiaCount);
                WriteNullableFloat(writer, "militiaStrength", s.MilitiaStrength);
                WriteNullableInt(writer, "stationedLordPartyCount", s.StationedLordPartyCount);
                WriteNullableInt(writer, "stationedLordTroopCount", s.StationedLordTroopCount);
                WriteNullableFloat(writer, "stationedLordStrength", s.StationedLordStrength);
                WriteNullableInt(writer, "wallLevel", s.WallLevel);
                WriteNullableFloat(writer, "foodStocks", s.FoodStocks);
                writer.WriteBoolean("isUnderSiege", s.IsUnderSiege);
                WriteNullableInt(writer, "siegeAttackerCount", s.SiegeAttackerCount);
                WriteNullableInt(writer, "siegeDefenderCount", s.SiegeDefenderCount);
                WriteNullableFloat(writer, "siegeAttackerStrength", s.SiegeAttackerStrength);
                WriteNullableFloat(writer, "siegeDefenderStrength", s.SiegeDefenderStrength);
                WriteNullableInt(writer, "attackerSiegeEnginesCount", s.AttackerSiegeEnginesCount);
                WriteNullableInt(writer, "defenderSiegeEnginesCount", s.DefenderSiegeEnginesCount);
                WriteNullableBool(writer, "isPlayerSiege", s.IsPlayerSiege);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }

        writer.WritePropertyName("diagnosticCodes");
        if (world.DiagnosticCodes is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStartArray();
            for (var i = 0; i < world.DiagnosticCodes.Count; i++)
            {
                writer.WriteStringValue(world.DiagnosticCodes[i]);
            }
            writer.WriteEndArray();
        }

        if (includeKingdoms)
        {
            WriteNullableString(writer, "playerKingdomId", world.PlayerKingdomId);
            WriteNullableString(writer, "playerKingdomName", world.PlayerKingdomName);
            WriteNullableBool(writer, "isPlayerMercenary", world.IsPlayerMercenary);
            WriteNullableBool(writer, "isPlayerKingdomRuler", world.IsPlayerKingdomRuler);
            WriteNullableFloat(writer, "playerClanStrength", world.PlayerClanStrength);
            WriteNullableString(
                writer,
                "kingdomCaptureStatus",
                world.KingdomCaptureStatus.HasValue
                    ? WorldContextCaptureStatuses.ToWireString(world.KingdomCaptureStatus.Value)
                    : null);

            writer.WritePropertyName("kingdoms");
            if (world.Kingdoms is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                for (var i = 0; i < world.Kingdoms.Count; i++)
                {
                    var k = world.Kingdoms[i];
                    if (k is null)
                    {
                        writer.WriteNullValue();
                        continue;
                    }

                    writer.WriteStartObject();
                    writer.WriteString("kingdomId", k.KingdomId);
                    writer.WriteString("name", k.Name);
                    WriteNullableString(writer, "informalName", k.InformalName);
                    WriteNullableString(writer, "cultureId", k.CultureId);
                    WriteNullableString(writer, "leaderName", k.LeaderName);
                    WriteNullableString(writer, "rulingClanName", k.RulingClanName);
                    writer.WriteBoolean("isEliminated", k.IsEliminated);
                    writer.WriteBoolean("isPlayerKingdom", k.IsPlayerKingdom);
                    WriteNullableFloat(writer, "currentTotalStrength", k.CurrentTotalStrength);
                    WriteNullableInt(writer, "clanCount", k.ClanCount);
                    WriteNullableInt(writer, "activeLordPartyCount", k.ActiveLordPartyCount);
                    WriteNullableInt(writer, "activeLordPartyTroopCount", k.ActiveLordPartyTroopCount);
                    WriteNullableInt(writer, "activeArmyCount", k.ActiveArmyCount);
                    WriteNullableInt(writer, "activeArmyTotalTroopCount", k.ActiveArmyTotalTroopCount);
                    WriteNullableInt(writer, "activeArmyTotalHealthyCount", k.ActiveArmyTotalHealthyCount);
                    WriteNullableFloat(writer, "activeArmyTotalStrength", k.ActiveArmyTotalStrength);

                    writer.WritePropertyName("armies");
                    if (k.Armies is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        writer.WriteStartArray();
                        for (var a = 0; a < k.Armies.Count; a++)
                        {
                            var army = k.Armies[a];
                            if (army is null)
                            {
                                writer.WriteNullValue();
                                continue;
                            }

                            writer.WriteStartObject();
                            WriteNullableString(writer, "armyName", army.ArmyName);
                            WriteNullableString(writer, "leaderName", army.LeaderName);
                            writer.WriteNumber("partyCount", army.PartyCount);
                            writer.WriteNumber("totalManCount", army.TotalManCount);
                            writer.WriteNumber("totalHealthyMembers", army.TotalHealthyMembers);
                            WriteNullableFloat(writer, "totalStrength", army.TotalStrength);
                            WriteNullableFloat(writer, "cohesion", army.Cohesion);
                            WriteNullableString(writer, "targetName", army.TargetName);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }

                    WriteNullableInt(writer, "townCount", k.TownCount);
                    WriteNullableInt(writer, "castleCount", k.CastleCount);
                    WriteStringArray(writer, "settlementNamesSample", k.SettlementNamesSample);
                    WriteStringArray(writer, "atWarWithKingdomIds", k.AtWarWithKingdomIds);
                    WriteStringArray(writer, "atWarWithKingdomNames", k.AtWarWithKingdomNames);
                    WriteNullableInt(writer, "atWarWithMinorFactionCount", k.AtWarWithMinorFactionCount);
                    WriteStringArray(writer, "alliedKingdomIds", k.AlliedKingdomIds);
                    WriteStringArray(writer, "alliedKingdomNames", k.AlliedKingdomNames);
                    WriteNullableBool(writer, "isAtWarWithPlayer", k.IsAtWarWithPlayer);
                    WriteNullableBool(writer, "isAlliedWithPlayer", k.IsAlliedWithPlayer);

                    writer.WritePropertyName("playerStance");
                    if (k.PlayerStance is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        writer.WriteStartObject();
                        WriteNullableInt(writer, "playerSideCasualties", k.PlayerStance.PlayerSideCasualties);
                        WriteNullableInt(writer, "targetSideCasualties", k.PlayerStance.TargetSideCasualties);
                        WriteNullableInt(writer, "playerSideSuccessfulSieges", k.PlayerStance.PlayerSideSuccessfulSieges);
                        WriteNullableInt(writer, "targetSideSuccessfulSieges", k.PlayerStance.TargetSideSuccessfulSieges);
                        WriteNullableInt(writer, "dailyTributePaidByPlayer", k.PlayerStance.DailyTributePaidByPlayer);
                        writer.WriteEndObject();
                    }

                    WriteStringArray(writer, "missingFields", k.MissingFields);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteStringArray(Utf8JsonWriter writer, string propertyName, IReadOnlyList<string>? values)
    {
        writer.WritePropertyName(propertyName);
        if (values is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        for (var i = 0; i < values.Count; i++)
        {
            writer.WriteStringValue(values[i]);
        }
        writer.WriteEndArray();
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

    private static void WriteNullableBool(Utf8JsonWriter writer, string name, bool? value)
    {
        if (value.HasValue) writer.WriteBoolean(name, value.Value);
        else writer.WriteNull(name);
    }

    private static void WriteNullableFloat(Utf8JsonWriter writer, string name, float? value)
    {
        if (value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value))
            writer.WriteNumber(name, Math.Round(value.Value, 1));
        else
            writer.WriteNull(name);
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
