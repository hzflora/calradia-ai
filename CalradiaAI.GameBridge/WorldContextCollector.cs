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
            string unavailableReason = null)
        {
            if (!sourceAvailable || raw == null)
            {
                return new WorldContextSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Settlements = Array.Empty<SettlementStatusSnapshot>(),
                    DiagnosticCodes = new[] { WorldContextDiagnosticCodes.WorldContextUnavailable }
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

            var status = truncated || raw.HadSettlementReadErrors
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
                DiagnosticCodes = diagnostics.ToArray()
            };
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
