using System;
using System.Collections.Generic;
using System.Text;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    public sealed class RawAttachedArmyInfo
    {
        public string ArmyName { get; set; }
        public string LeaderName { get; set; }
        public int PartyCount { get; set; }
        public int TotalManCount { get; set; }
        public int TotalHealthyMembers { get; set; }
        public float? TotalStrength { get; set; }
        public bool IsPlayerLeader { get; set; }
    }

    public sealed class RawSettlementInfo
    {
        public string SettlementId { get; set; }
        public string Name { get; set; }
        public string SettlementType { get; set; }
        public string CultureId { get; set; }
        public string OwnerClanName { get; set; }
        public string OwnerFactionId { get; set; }
        public string OwnerFactionName { get; set; }
        public bool? IsAtWarWithPlayer { get; set; }
        public bool IsPlayerOwned { get; set; }
        public int? GarrisonCount { get; set; }
        public int? GarrisonWoundedCount { get; set; }
        public float? GarrisonStrength { get; set; }
        public int? MilitiaCount { get; set; }
        public float? MilitiaStrength { get; set; }
        public int? StationedLordPartyCount { get; set; }
        public int? StationedLordTroopCount { get; set; }
        public float? StationedLordStrength { get; set; }
        public int? WallLevel { get; set; }
        public float? FoodStocks { get; set; }
        public bool IsUnderSiege { get; set; }
        public int? SiegeAttackerCount { get; set; }
        public int? SiegeDefenderCount { get; set; }
        public float? SiegeAttackerStrength { get; set; }
        public float? SiegeDefenderStrength { get; set; }
        public int? AttackerSiegeEnginesCount { get; set; }
        public int? DefenderSiegeEnginesCount { get; set; }
        public bool? IsPlayerSiege { get; set; }
    }

    public sealed class RawKingdomArmyInfo
    {
        public string ArmyName { get; set; }
        public string LeaderName { get; set; }
        public int PartyCount { get; set; }
        public int TotalManCount { get; set; }
        public int TotalHealthyMembers { get; set; }
        public float? TotalStrength { get; set; }
        public float? Cohesion { get; set; }
        public string TargetName { get; set; }
    }

    public sealed class RawKingdomWarStanceInfo
    {
        public int? PlayerSideCasualties { get; set; }
        public int? TargetSideCasualties { get; set; }
        public int? PlayerSideSuccessfulSieges { get; set; }
        public int? TargetSideSuccessfulSieges { get; set; }
        public int? DailyTributePaidByPlayer { get; set; }
    }

    public sealed class RawKingdomInfo
    {
        public string KingdomId { get; set; }
        public string Name { get; set; }
        public string InformalName { get; set; }
        public string CultureId { get; set; }
        public string LeaderName { get; set; }
        public string RulingClanName { get; set; }
        public bool IsEliminated { get; set; }
        public bool IsPlayerKingdom { get; set; }
        public float? CurrentTotalStrength { get; set; }
        public int? ClanCount { get; set; }
        public int? ActiveLordPartyCount { get; set; }
        public int? ActiveLordPartyTroopCount { get; set; }
        public int? ActiveArmyCount { get; set; }
        public int? ActiveArmyTotalTroopCount { get; set; }
        public int? ActiveArmyTotalHealthyCount { get; set; }
        public float? ActiveArmyTotalStrength { get; set; }
        public IReadOnlyList<RawKingdomArmyInfo> Armies { get; set; }
        public int? TownCount { get; set; }
        public int? CastleCount { get; set; }
        public IReadOnlyList<string> SettlementNamesSample { get; set; }
        public IReadOnlyList<string> AtWarWithKingdomIds { get; set; }
        public IReadOnlyList<string> AtWarWithKingdomNames { get; set; }
        public int? AtWarWithMinorFactionCount { get; set; }
        public IReadOnlyList<string> AlliedKingdomIds { get; set; }
        public IReadOnlyList<string> AlliedKingdomNames { get; set; }
        public bool? IsAtWarWithPlayer { get; set; }
        public bool? IsAlliedWithPlayer { get; set; }
        public RawKingdomWarStanceInfo PlayerStance { get; set; }
        public IReadOnlyList<string> MissingFields { get; set; }
    }

    public sealed class RawWorldContextData
    {
        public string PlayerFactionId { get; set; }
        public string PlayerFactionName { get; set; }
        public float? PlayerPartyStrength { get; set; }
        public int? PlayerHealthyTroopCount { get; set; }
        public string CurrentSettlementId { get; set; }
        public string CurrentSettlementName { get; set; }
        public RawAttachedArmyInfo AttachedArmy { get; set; }
        public IReadOnlyList<RawSettlementInfo> Settlements { get; set; }
        public bool DiplomacyUnavailable { get; set; }
        public bool HadSettlementReadErrors { get; set; }

        // Schema V7+ kingdom telemetry inputs
        public string PlayerKingdomId { get; set; }
        public string PlayerKingdomName { get; set; }
        public bool? IsPlayerMercenary { get; set; }
        public bool? IsPlayerKingdomRuler { get; set; }
        public float? PlayerClanStrength { get; set; }
        public bool KingdomRegistryAvailable { get; set; }
        public bool HadKingdomReadErrors { get; set; }
        public IReadOnlyList<RawKingdomInfo> Kingdoms { get; set; }
    }

    /// <summary>
    /// Pure, TaleWorlds-free collector turning main-thread Bannerlord settlement and army readings
    /// into a validated, deterministic, bounded V6 <see cref="WorldContextSnapshot"/>.
    /// Strictly preserves null (unavailable) vs genuine numeric 0 values.
    /// </summary>
    public static class WorldContextCollector
    {
        public static WorldContextSnapshot BuildWorldContextSnapshot(
            RawWorldContextData raw,
            bool sourceAvailable,
            string unavailableReason = null,
            bool includeV7Kingdoms = false)
        {
            if (!sourceAvailable || raw == null)
            {
                return new WorldContextSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Settlements = Array.Empty<SettlementStatusSnapshot>(),
                    DiagnosticCodes = new[] { WorldContextDiagnosticCodes.WorldContextUnavailable },
                    KingdomCaptureStatus = includeV7Kingdoms ? (WorldContextCaptureStatus?)WorldContextCaptureStatus.Unavailable : null,
                    Kingdoms = includeV7Kingdoms ? Array.Empty<KingdomStatusSnapshot>() : null
                };
            }

            var diagnostics = new List<string>();
            if (raw.DiplomacyUnavailable)
            {
                diagnostics.Add(WorldContextDiagnosticCodes.DiplomacyUnavailable);
            }
            if (raw.HadSettlementReadErrors)
            {
                diagnostics.Add(WorldContextDiagnosticCodes.SettlementReadPartial);
            }

            var normalizedSettlements = new List<SettlementStatusSnapshot>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var truncated = false;

            if (raw.Settlements != null)
            {
                var ordered = new List<RawSettlementInfo>(raw.Settlements.Count);
                for (var i = 0; i < raw.Settlements.Count; i++)
                {
                    var item = raw.Settlements[i];
                    if (item != null && !string.IsNullOrWhiteSpace(item.SettlementId) && !string.IsNullOrWhiteSpace(item.Name))
                    {
                        ordered.Add(item);
                    }
                }

                ordered.Sort((a, b) => string.CompareOrdinal(a.SettlementId, b.SettlementId));

                for (var i = 0; i < ordered.Count; i++)
                {
                    var item = ordered[i];
                    var cleanId = SanitizeIdentifier(item.SettlementId, SnapshotConstants.MaxSettlementIdLength);
                    var cleanName = SanitizeText(item.Name, SnapshotConstants.MaxSettlementNameLength);
                    if (cleanId == null || cleanName == null || !seenIds.Add(cleanId))
                    {
                        continue;
                    }

                    if (normalizedSettlements.Count >= SnapshotConstants.MaxSettlementEntries)
                    {
                        truncated = true;
                        break;
                    }

                    var garrisonCount = NormalizeInt(item.GarrisonCount, 0, SnapshotConstants.MaxTroopCount);
                    var garrisonWounded = NormalizeInt(item.GarrisonWoundedCount, 0, SnapshotConstants.MaxTroopCount);
                    if (garrisonCount.HasValue && garrisonWounded.HasValue && garrisonWounded.Value > garrisonCount.Value)
                    {
                        garrisonWounded = garrisonCount.Value;
                    }

                    normalizedSettlements.Add(new SettlementStatusSnapshot
                    {
                        SettlementId = cleanId,
                        Name = cleanName,
                        SettlementType = SettlementTypes.IsValid(item.SettlementType) ? item.SettlementType : SettlementTypes.Town,
                        CultureId = SanitizeIdentifier(item.CultureId, SnapshotConstants.MaxRuntimeCultureIdLength),
                        OwnerClanName = SanitizeText(item.OwnerClanName, SnapshotConstants.MaxFactionNameLength),
                        OwnerFactionId = SanitizeIdentifier(item.OwnerFactionId, SnapshotConstants.MaxSettlementIdLength),
                        OwnerFactionName = SanitizeText(item.OwnerFactionName, SnapshotConstants.MaxFactionNameLength),
                        IsAtWarWithPlayer = item.IsAtWarWithPlayer,
                        IsPlayerOwned = item.IsPlayerOwned,
                        GarrisonCount = garrisonCount,
                        GarrisonWoundedCount = garrisonWounded,
                        GarrisonStrength = NormalizeFloat(item.GarrisonStrength),
                        MilitiaCount = NormalizeInt(item.MilitiaCount, 0, SnapshotConstants.MaxTroopCount),
                        MilitiaStrength = NormalizeFloat(item.MilitiaStrength),
                        StationedLordPartyCount = NormalizeInt(item.StationedLordPartyCount, 0, 500),
                        StationedLordTroopCount = NormalizeInt(item.StationedLordTroopCount, 0, SnapshotConstants.MaxTroopCount),
                        StationedLordStrength = NormalizeFloat(item.StationedLordStrength),
                        WallLevel = NormalizeInt(item.WallLevel, 0, SnapshotConstants.MaxWallLevel),
                        FoodStocks = NormalizeFloat(item.FoodStocks),
                        IsUnderSiege = item.IsUnderSiege,
                        SiegeAttackerCount = NormalizeInt(item.SiegeAttackerCount, 0, SnapshotConstants.MaxTroopCount),
                        SiegeDefenderCount = NormalizeInt(item.SiegeDefenderCount, 0, SnapshotConstants.MaxTroopCount),
                        SiegeAttackerStrength = NormalizeFloat(item.SiegeAttackerStrength),
                        SiegeDefenderStrength = NormalizeFloat(item.SiegeDefenderStrength),
                        AttackerSiegeEnginesCount = NormalizeInt(item.AttackerSiegeEnginesCount, 0, 32),
                        DefenderSiegeEnginesCount = NormalizeInt(item.DefenderSiegeEnginesCount, 0, 32),
                        IsPlayerSiege = item.IsPlayerSiege
                    });
                }
            }

            if (truncated)
            {
                diagnostics.Add(WorldContextDiagnosticCodes.SettlementsTruncated);
            }

            AttachedArmySnapshot army = null;
            if (raw.AttachedArmy != null)
            {
                var totalMen = ClampInt(raw.AttachedArmy.TotalManCount, 0, SnapshotConstants.MaxTroopCount);
                var healthyMen = ClampInt(raw.AttachedArmy.TotalHealthyMembers, 0, totalMen);
                army = new AttachedArmySnapshot
                {
                    ArmyName = SanitizeText(raw.AttachedArmy.ArmyName, SnapshotConstants.MaxFactionNameLength),
                    LeaderName = SanitizeText(raw.AttachedArmy.LeaderName, SnapshotConstants.MaxFactionNameLength),
                    PartyCount = ClampInt(raw.AttachedArmy.PartyCount, 0, 1000),
                    TotalManCount = totalMen,
                    TotalHealthyMembers = healthyMen,
                    TotalStrength = NormalizeFloat(raw.AttachedArmy.TotalStrength),
                    IsPlayerLeader = raw.AttachedArmy.IsPlayerLeader
                };
            }

            WorldContextCaptureStatus? kingdomCaptureStatus = null;
            IReadOnlyList<KingdomStatusSnapshot> normalizedKingdoms = null;
            var kingdomsTruncated = false;

            if (includeV7Kingdoms)
            {
                if (!raw.KingdomRegistryAvailable || raw.Kingdoms == null)
                {
                    kingdomCaptureStatus = WorldContextCaptureStatus.Unavailable;
                    normalizedKingdoms = Array.Empty<KingdomStatusSnapshot>();
                    diagnostics.Add(WorldContextDiagnosticCodes.KingdomsUnavailable);
                }
                else
                {
                    var kList = NormalizeKingdoms(raw.Kingdoms, out kingdomsTruncated, out var anyMissingArmies, out var anyMissingDiplomacy);
                    normalizedKingdoms = kList;
                    if (kingdomsTruncated)
                    {
                        diagnostics.Add(WorldContextDiagnosticCodes.KingdomsTruncated);
                    }
                    if (raw.HadKingdomReadErrors)
                    {
                        diagnostics.Add(WorldContextDiagnosticCodes.KingdomReadPartial);
                    }
                    if (anyMissingArmies)
                    {
                        diagnostics.Add(WorldContextDiagnosticCodes.KingdomArmiesUnavailable);
                    }
                    if (anyMissingDiplomacy)
                    {
                        diagnostics.Add(WorldContextDiagnosticCodes.KingdomDiplomacyUnavailable);
                    }

                    kingdomCaptureStatus = kingdomsTruncated || raw.HadKingdomReadErrors || anyMissingArmies || anyMissingDiplomacy
                        ? WorldContextCaptureStatus.Partial
                        : WorldContextCaptureStatus.Complete;
                }
            }

            var status = truncated || raw.HadSettlementReadErrors || kingdomsTruncated || raw.HadKingdomReadErrors
                ? WorldContextCaptureStatus.Partial
                : WorldContextCaptureStatus.Complete;

            return new WorldContextSnapshot
            {
                CaptureStatus = status,
                PlayerFactionId = SanitizeIdentifier(raw.PlayerFactionId, SnapshotConstants.MaxSettlementIdLength),
                PlayerFactionName = SanitizeText(raw.PlayerFactionName, SnapshotConstants.MaxFactionNameLength),
                PlayerPartyStrength = NormalizeFloat(raw.PlayerPartyStrength),
                PlayerHealthyTroopCount = NormalizeInt(raw.PlayerHealthyTroopCount, 0, SnapshotConstants.MaxTroopCount),
                CurrentSettlementId = SanitizeIdentifier(raw.CurrentSettlementId, SnapshotConstants.MaxSettlementIdLength),
                CurrentSettlementName = SanitizeText(raw.CurrentSettlementName, SnapshotConstants.MaxSettlementNameLength),
                AttachedArmy = army,
                Settlements = normalizedSettlements.ToArray(),
                DiagnosticCodes = diagnostics.Count <= SnapshotConstants.MaxWorldContextDiagnosticCodes
                    ? diagnostics.ToArray()
                    : diagnostics.GetRange(0, SnapshotConstants.MaxWorldContextDiagnosticCodes).ToArray(),
                PlayerKingdomId = includeV7Kingdoms ? SanitizeIdentifier(raw.PlayerKingdomId, SnapshotConstants.MaxKingdomIdLength) : null,
                PlayerKingdomName = includeV7Kingdoms ? SanitizeText(raw.PlayerKingdomName, SnapshotConstants.MaxKingdomNameLength) : null,
                IsPlayerMercenary = includeV7Kingdoms ? raw.IsPlayerMercenary : null,
                IsPlayerKingdomRuler = includeV7Kingdoms ? raw.IsPlayerKingdomRuler : null,
                PlayerClanStrength = includeV7Kingdoms ? NormalizeFloat(raw.PlayerClanStrength) : null,
                KingdomCaptureStatus = kingdomCaptureStatus,
                Kingdoms = normalizedKingdoms
            };
        }

        private static IReadOnlyList<KingdomStatusSnapshot> NormalizeKingdoms(
            IReadOnlyList<RawKingdomInfo> rawKingdoms,
            out bool truncated,
            out bool anyMissingArmies,
            out bool anyMissingDiplomacy)
        {
            truncated = false;
            anyMissingArmies = false;
            anyMissingDiplomacy = false;

            var ordered = new List<RawKingdomInfo>(rawKingdoms.Count);
            for (var i = 0; i < rawKingdoms.Count; i++)
            {
                var k = rawKingdoms[i];
                if (k != null && !string.IsNullOrWhiteSpace(k.KingdomId) && !string.IsNullOrWhiteSpace(k.Name))
                {
                    ordered.Add(k);
                }
            }

            ordered.Sort((a, b) => string.CompareOrdinal(a.KingdomId, b.KingdomId));

            var result = new List<KingdomStatusSnapshot>(Math.Min(ordered.Count, SnapshotConstants.MaxKingdomEntries));
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < ordered.Count; i++)
            {
                var item = ordered[i];
                var cleanId = SanitizeIdentifier(item.KingdomId, SnapshotConstants.MaxKingdomIdLength);
                var cleanName = SanitizeText(item.Name, SnapshotConstants.MaxKingdomNameLength);
                if (cleanId == null || cleanName == null || !seenIds.Add(cleanId))
                {
                    continue;
                }

                if (result.Count >= SnapshotConstants.MaxKingdomEntries)
                {
                    truncated = true;
                    break;
                }

                var normalizedArmies = new List<KingdomArmySnapshot>();
                if (item.Armies != null)
                {
                    var limit = Math.Min(item.Armies.Count, SnapshotConstants.MaxKingdomArmiesPerKingdom);
                    for (var a = 0; a < limit; a++)
                    {
                        var ra = item.Armies[a];
                        if (ra == null) continue;
                        var totalMen = ClampInt(ra.TotalManCount, 0, SnapshotConstants.MaxTroopCount);
                        var healthyMen = ClampInt(ra.TotalHealthyMembers, 0, totalMen);
                        normalizedArmies.Add(new KingdomArmySnapshot
                        {
                            ArmyName = SanitizeText(ra.ArmyName, SnapshotConstants.MaxFactionNameLength),
                            LeaderName = SanitizeText(ra.LeaderName, SnapshotConstants.MaxFactionNameLength),
                            PartyCount = ClampInt(ra.PartyCount, 0, 1000),
                            TotalManCount = totalMen,
                            TotalHealthyMembers = healthyMen,
                            TotalStrength = NormalizeFloat(ra.TotalStrength),
                            Cohesion = NormalizeFloat(ra.Cohesion),
                            TargetName = SanitizeText(ra.TargetName, SnapshotConstants.MaxSettlementNameLength)
                        });
                    }
                }

                var armyTotalMen = NormalizeInt(item.ActiveArmyTotalTroopCount, 0, SnapshotConstants.MaxTroopCount * 10);
                var armyHealthyMen = NormalizeInt(item.ActiveArmyTotalHealthyCount, 0, SnapshotConstants.MaxTroopCount * 10);
                if (armyTotalMen.HasValue && armyHealthyMen.HasValue && armyHealthyMen.Value > armyTotalMen.Value)
                {
                    armyHealthyMen = armyTotalMen.Value;
                }

                var missingFields = SanitizeTextList(item.MissingFields, SnapshotConstants.MaxKingdomMissingFields, SnapshotConstants.MaxDiagnosticCodeLength);
                for (var m = 0; m < missingFields.Length; m++)
                {
                    if (string.Equals(missingFields[m], "armies", StringComparison.OrdinalIgnoreCase))
                    {
                        anyMissingArmies = true;
                    }
                    else if (string.Equals(missingFields[m], "diplomacy", StringComparison.OrdinalIgnoreCase))
                    {
                        anyMissingDiplomacy = true;
                    }
                }

                KingdomWarStanceSnapshot stance = null;
                if (item.PlayerStance != null)
                {
                    stance = new KingdomWarStanceSnapshot
                    {
                        PlayerSideCasualties = NormalizeInt(item.PlayerStance.PlayerSideCasualties, 0, 10_000_000),
                        TargetSideCasualties = NormalizeInt(item.PlayerStance.TargetSideCasualties, 0, 10_000_000),
                        PlayerSideSuccessfulSieges = NormalizeInt(item.PlayerStance.PlayerSideSuccessfulSieges, 0, 10_000),
                        TargetSideSuccessfulSieges = NormalizeInt(item.PlayerStance.TargetSideSuccessfulSieges, 0, 10_000),
                        DailyTributePaidByPlayer = item.PlayerStance.DailyTributePaidByPlayer.HasValue
                            ? (int?)ClampInt(item.PlayerStance.DailyTributePaidByPlayer.Value, -10_000_000, 10_000_000)
                            : null
                    };
                }

                result.Add(new KingdomStatusSnapshot
                {
                    KingdomId = cleanId,
                    Name = cleanName,
                    InformalName = SanitizeText(item.InformalName, SnapshotConstants.MaxKingdomNameLength),
                    CultureId = SanitizeIdentifier(item.CultureId, SnapshotConstants.MaxRuntimeCultureIdLength),
                    LeaderName = SanitizeText(item.LeaderName, SnapshotConstants.MaxFactionNameLength),
                    RulingClanName = SanitizeText(item.RulingClanName, SnapshotConstants.MaxFactionNameLength),
                    IsEliminated = item.IsEliminated,
                    IsPlayerKingdom = item.IsPlayerKingdom,
                    CurrentTotalStrength = NormalizeFloat(item.CurrentTotalStrength),
                    ClanCount = NormalizeInt(item.ClanCount, 0, 500),
                    ActiveLordPartyCount = NormalizeInt(item.ActiveLordPartyCount, 0, 1000),
                    ActiveLordPartyTroopCount = NormalizeInt(item.ActiveLordPartyTroopCount, 0, SnapshotConstants.MaxTroopCount * 10),
                    ActiveArmyCount = NormalizeInt(item.ActiveArmyCount, 0, 500),
                    ActiveArmyTotalTroopCount = armyTotalMen,
                    ActiveArmyTotalHealthyCount = armyHealthyMen,
                    ActiveArmyTotalStrength = NormalizeFloat(item.ActiveArmyTotalStrength),
                    Armies = normalizedArmies.ToArray(),
                    TownCount = NormalizeInt(item.TownCount, 0, 500),
                    CastleCount = NormalizeInt(item.CastleCount, 0, 500),
                    SettlementNamesSample = SanitizeTextList(item.SettlementNamesSample, SnapshotConstants.MaxKingdomSettlementSample, SnapshotConstants.MaxSettlementNameLength),
                    AtWarWithKingdomIds = SanitizeIdentifierList(item.AtWarWithKingdomIds, SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomIdLength),
                    AtWarWithKingdomNames = SanitizeTextList(item.AtWarWithKingdomNames, SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomNameLength),
                    AtWarWithMinorFactionCount = NormalizeInt(item.AtWarWithMinorFactionCount, 0, 500),
                    AlliedKingdomIds = SanitizeIdentifierList(item.AlliedKingdomIds, SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomIdLength),
                    AlliedKingdomNames = SanitizeTextList(item.AlliedKingdomNames, SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomNameLength),
                    IsAtWarWithPlayer = item.IsAtWarWithPlayer,
                    IsAlliedWithPlayer = item.IsAlliedWithPlayer,
                    PlayerStance = stance,
                    MissingFields = missingFields
                });
            }

            return result.ToArray();
        }

        private static string[] SanitizeIdentifierList(IReadOnlyList<string> values, int maxItems, int maxLength)
        {
            if (values == null || values.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(Math.Min(values.Count, maxItems));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Count && list.Count < maxItems; i++)
            {
                var clean = SanitizeIdentifier(values[i], maxLength);
                if (clean != null && seen.Add(clean))
                {
                    list.Add(clean);
                }
            }

            return list.ToArray();
        }

        private static string[] SanitizeTextList(IReadOnlyList<string> values, int maxItems, int maxLength)
        {
            if (values == null || values.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(Math.Min(values.Count, maxItems));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Count && list.Count < maxItems; i++)
            {
                var clean = SanitizeText(values[i], maxLength);
                if (clean != null && seen.Add(clean))
                {
                    list.Add(clean);
                }
            }

            return list.ToArray();
        }

        private static string SanitizeIdentifier(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();
            var sb = new StringBuilder(Math.Min(trimmed.Length, maxLength));
            for (var i = 0; i < trimmed.Length && sb.Length < maxLength; i++)
            {
                var c = trimmed[i];
                var allowed = (c >= 'a' && c <= 'z') ||
                              (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') ||
                              c == '_' || c == '-' || c == '.';
                if (allowed)
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 0 ? sb.ToString() : null;
        }

        private static string SanitizeText(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var sb = new StringBuilder(Math.Min(value.Length, maxLength));
            for (var i = 0; i < value.Length && sb.Length < maxLength; i++)
            {
                var c = value[i];
                sb.Append(char.IsControl(c) ? ' ' : c);
            }

            var cleaned = sb.ToString().Trim();
            if (cleaned.Length == 0)
            {
                return null;
            }

            return cleaned.Length <= maxLength ? cleaned : cleaned.Substring(0, maxLength);
        }

        private static int? NormalizeInt(int? value, int min, int max)
        {
            if (!value.HasValue || value.Value < min)
            {
                return null;
            }

            return value.Value > max ? max : value.Value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float? NormalizeFloat(float? value)
        {
            if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value) || value.Value < 0f)
            {
                return null;
            }

            return (float)Math.Round(value.Value, 1);
        }
    }
}
