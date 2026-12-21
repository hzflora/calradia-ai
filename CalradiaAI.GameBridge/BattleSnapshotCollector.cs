using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    internal sealed class RawBattleFormationData
    {
        public string FormationClass { get; set; }
        public int UnitCount { get; set; }
        public string ArrangementOrder { get; set; }
        public string MovementOrder { get; set; }
        public string FiringOrder { get; set; }
        public float? InfantryRatio { get; set; }
        public float? RangedRatio { get; set; }
        public float? CavalryRatio { get; set; }
        public float? HorseArcherRatio { get; set; }
        public float? ShieldRatio { get; set; }
        public float? FormationPower { get; set; }
        public float? CasualtyRatio { get; set; }
        public bool? IsUnderRangedAttack { get; set; }
        public bool? IsUnderCavalryCharge { get; set; }
    }

    internal sealed class RawBattleSideData
    {
        public string SideRole { get; set; }
        public string CommanderName { get; set; }
        public string FactionName { get; set; }
        public int? ParticipatingPartyCount { get; set; }
        public int? CampaignStartingHealthyCount { get; set; }
        public int? CampaignCurrentTroopCount { get; set; }
        public float? CampaignStrengthRatio { get; set; }
        public int? DeployedActiveCount { get; set; }
        public int? RemainingReinforcementsCount { get; set; }
        public bool? IsReinforcementEnabled { get; set; }
        public bool? IsSideDepleted { get; set; }
        public int? KilledCount { get; set; }
        public int? WoundedCount { get; set; }
        public int? RoutedCount { get; set; }
        public int? TotalCasualtiesCount { get; set; }
        public List<RawBattleFormationData> Formations { get; set; } = new List<RawBattleFormationData>();
    }

    internal sealed class RawBattleSnapshotData
    {
        public string BattleId { get; set; }
        public DateTimeOffset CapturedAtUtc { get; set; }
        public string MissionMode { get; set; }
        public string BattleType { get; set; }
        public string SceneName { get; set; }
        public string TerrainType { get; set; }
        public string SettlementName { get; set; }
        public string PlayerSide { get; set; }
        public int? BattleSize { get; set; }
        public bool? IsDeploymentOver { get; set; }
        public float? MissionTimeSeconds { get; set; }
        public RawBattleSideData FriendlySide { get; set; }
        public RawBattleSideData EnemySide { get; set; }
        public List<string> DiagnosticCodes { get; set; } = new List<string>();
    }

    internal static class BattleSnapshotCollector
    {
        public static LiveBattleSnapshot BuildLiveBattleSnapshot(RawBattleSnapshotData raw)
        {
            if (raw == null)
            {
                return null;
            }

            var diagnostics = new List<string>();
            if (raw.DiagnosticCodes != null)
            {
                for (var i = 0; i < raw.DiagnosticCodes.Count; i++)
                {
                    AddDiagnosticOnce(diagnostics, raw.DiagnosticCodes[i]);
                }
            }

            var friendly = BuildSide(raw.FriendlySide, diagnostics);
            var enemy = BuildSide(raw.EnemySide, diagnostics);

            if (enemy == null || (enemy.Formations.Count == 0 && !enemy.DeployedActiveCount.HasValue && !enemy.CampaignCurrentTroopCount.HasValue))
            {
                AddDiagnosticOnce(diagnostics, BattleDiagnosticCodes.EnemyFormationsUnavailable);
            }

            var status = diagnostics.Count > 0 || friendly == null || enemy == null
                ? WorldContextCaptureStatus.Partial
                : WorldContextCaptureStatus.Complete;

            var playerSide = BattleSides.IsValid(raw.PlayerSide) ? raw.PlayerSide : BattleSides.Unknown;
            var capturedAt = raw.CapturedAtUtc == default ? DateTimeOffset.UtcNow : raw.CapturedAtUtc.ToUniversalTime();

            return new LiveBattleSnapshot
            {
                CaptureStatus = status,
                BattleId = SanitizeIdentifier(raw.BattleId, SnapshotConstants.MaxSettlementIdLength),
                CapturedAtUtc = capturedAt,
                MissionMode = SanitizeText(raw.MissionMode, 64),
                BattleType = SanitizeText(raw.BattleType, 64),
                SceneName = SanitizeText(raw.SceneName, 128),
                TerrainType = SanitizeText(raw.TerrainType, 64),
                SettlementName = SanitizeText(raw.SettlementName, SnapshotConstants.MaxSettlementNameLength),
                PlayerSide = playerSide,
                BattleSize = NormalizeNonNegInt(raw.BattleSize, SnapshotConstants.MaxTroopCount),
                IsDeploymentOver = raw.IsDeploymentOver,
                MissionTimeSeconds = NormalizeNonNegFloat(raw.MissionTimeSeconds),
                FriendlySide = friendly,
                EnemySide = enemy,
                DiagnosticCodes = Array.AsReadOnly(diagnostics.ToArray())
            };
        }

        private static BattleSideSnapshot BuildSide(RawBattleSideData raw, List<string> diagnostics)
        {
            if (raw == null)
            {
                return null;
            }

            var formations = new List<BattleFormationSnapshot>();
            var hasFormationData = raw.Formations != null && raw.Formations.Count > 0;
            var infCount = 0;
            var rngCount = 0;
            var cavCount = 0;
            var haCount = 0;
            var otherCount = 0;
            var formationUnitSum = 0;

            if (raw.Formations != null)
            {
                var ordered = raw.Formations
                    .Where(f => f != null && f.UnitCount > 0 && !string.IsNullOrWhiteSpace(f.FormationClass))
                    .OrderByDescending(f => f.UnitCount)
                    .ThenBy(f => f.FormationClass, StringComparer.Ordinal)
                    .ToArray();

                if (ordered.Length > SnapshotConstants.MaxBattleFormationsPerSide)
                {
                    AddDiagnosticOnce(diagnostics, BattleDiagnosticCodes.FormationsTruncated);
                }

                for (var i = 0; i < ordered.Length && formations.Count < SnapshotConstants.MaxBattleFormationsPerSide; i++)
                {
                    var f = ordered[i];
                    var units = Math.Min(f.UnitCount, SnapshotConstants.MaxTroopCount);
                    formationUnitSum += units;

                    var fClass = SanitizeText(f.FormationClass, 64) ?? "Unknown";
                    ClassifyFormationUnits(fClass, units, f, ref infCount, ref rngCount, ref cavCount, ref haCount, ref otherCount);

                    formations.Add(new BattleFormationSnapshot
                    {
                        FormationClass = fClass,
                        UnitCount = units,
                        ArrangementOrder = SanitizeText(f.ArrangementOrder, 64),
                        MovementOrder = SanitizeText(f.MovementOrder, 64),
                        FiringOrder = SanitizeText(f.FiringOrder, 64),
                        InfantryRatio = NormalizeRatio(f.InfantryRatio),
                        RangedRatio = NormalizeRatio(f.RangedRatio),
                        CavalryRatio = NormalizeRatio(f.CavalryRatio),
                        HorseArcherRatio = NormalizeRatio(f.HorseArcherRatio),
                        ShieldRatio = NormalizeRatio(f.ShieldRatio),
                        FormationPower = NormalizeNonNegFloat(f.FormationPower),
                        CasualtyRatio = NormalizeRatio(f.CasualtyRatio),
                        IsUnderRangedAttack = f.IsUnderRangedAttack,
                        IsUnderCavalryCharge = f.IsUnderCavalryCharge
                    });
                }
            }

            // Use SpawnLogic active deployed count when exposed; fall back to formation unit sum ONLY if formations were observed.
            // NEVER substitute campaign total for deployed count!
            int? deployedActive = NormalizeNonNegInt(raw.DeployedActiveCount, SnapshotConstants.MaxTroopCount);
            if (!deployedActive.HasValue && hasFormationData)
            {
                deployedActive = Math.Min(formationUnitSum, SnapshotConstants.MaxTroopCount);
            }

            int? killed = NormalizeNonNegInt(raw.KilledCount, SnapshotConstants.MaxTroopCount);
            int? wounded = NormalizeNonNegInt(raw.WoundedCount, SnapshotConstants.MaxTroopCount);
            int? routed = NormalizeNonNegInt(raw.RoutedCount, SnapshotConstants.MaxTroopCount);
            int? totalCasualties = NormalizeNonNegInt(raw.TotalCasualtiesCount, SnapshotConstants.MaxTroopCount);
            if (!totalCasualties.HasValue && (killed.HasValue || wounded.HasValue || routed.HasValue))
            {
                totalCasualties = Math.Min(
                    SnapshotConstants.MaxTroopCount,
                    (killed ?? 0) + (wounded ?? 0) + (routed ?? 0));
            }

            return new BattleSideSnapshot
            {
                SideRole = BattleSides.IsValid(raw.SideRole) ? raw.SideRole : BattleSides.Unknown,
                CommanderName = SanitizeText(raw.CommanderName, SnapshotConstants.MaxFactionNameLength),
                FactionName = SanitizeText(raw.FactionName, SnapshotConstants.MaxFactionNameLength),
                ParticipatingPartyCount = NormalizeNonNegInt(raw.ParticipatingPartyCount, 1000),
                CampaignStartingHealthyCount = NormalizeNonNegInt(raw.CampaignStartingHealthyCount, SnapshotConstants.MaxTroopCount),
                CampaignCurrentTroopCount = NormalizeNonNegInt(raw.CampaignCurrentTroopCount, SnapshotConstants.MaxTroopCount),
                CampaignStrengthRatio = NormalizeNonNegFloat(raw.CampaignStrengthRatio),
                DeployedActiveCount = deployedActive,
                RemainingReinforcementsCount = NormalizeNonNegInt(raw.RemainingReinforcementsCount, SnapshotConstants.MaxTroopCount),
                IsReinforcementEnabled = raw.IsReinforcementEnabled,
                IsSideDepleted = raw.IsSideDepleted,
                DeployedInfantryCount = hasFormationData ? infCount : (int?)null,
                DeployedRangedCount = hasFormationData ? rngCount : (int?)null,
                DeployedCavalryCount = hasFormationData ? cavCount : (int?)null,
                DeployedHorseArcherCount = hasFormationData ? haCount : (int?)null,
                DeployedOtherCount = hasFormationData ? otherCount : (int?)null,
                KilledCount = killed,
                WoundedCount = wounded,
                RoutedCount = routed,
                TotalCasualtiesCount = totalCasualties,
                Formations = Array.AsReadOnly(formations.ToArray())
            };
        }

        private static void ClassifyFormationUnits(
            string formationClass,
            int units,
            RawBattleFormationData raw,
            ref int infCount,
            ref int rngCount,
            ref int cavCount,
            ref int haCount,
            ref int otherCount)
        {
            // When FormationQuerySystem provides verified ratios that sum > 0.1, distribute accurately;
            // otherwise fall back to FormationClass bucket.
            var ir = NormalizeRatio(raw.InfantryRatio) ?? 0f;
            var rr = NormalizeRatio(raw.RangedRatio) ?? 0f;
            var cr = NormalizeRatio(raw.CavalryRatio) ?? 0f;
            var har = NormalizeRatio(raw.HorseArcherRatio) ?? 0f;
            var sumRatio = ir + rr + cr + har;

            if (sumRatio >= 0.5f && sumRatio <= 1.25f)
            {
                var iUnits = (int)Math.Round(units * (ir / sumRatio));
                var rUnits = (int)Math.Round(units * (rr / sumRatio));
                var cUnits = (int)Math.Round(units * (cr / sumRatio));
                var hUnits = (int)Math.Round(units * (har / sumRatio));
                var assigned = iUnits + rUnits + cUnits + hUnits;
                var diff = units - assigned;
                // Assign rounding remainder to the largest bucket to preserve exact unit sum.
                if (diff != 0)
                {
                    if (ir >= rr && ir >= cr && ir >= har) iUnits = Math.Max(0, iUnits + diff);
                    else if (rr >= cr && rr >= har) rUnits = Math.Max(0, rUnits + diff);
                    else if (cr >= har) cUnits = Math.Max(0, cUnits + diff);
                    else hUnits = Math.Max(0, hUnits + diff);
                }

                infCount += iUnits;
                rngCount += rUnits;
                cavCount += cUnits;
                haCount += hUnits;
                return;
            }

            if (formationClass.IndexOf("HorseArcher", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                haCount += units;
            }
            else if (formationClass.IndexOf("Cavalry", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cavCount += units;
            }
            else if (formationClass.IndexOf("Ranged", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     formationClass.IndexOf("Skirmisher", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                rngCount += units;
            }
            else if (formationClass.IndexOf("Infantry", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                infCount += units;
            }
            else
            {
                otherCount += units;
            }
        }

        private static void AddDiagnosticOnce(List<string> list, string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            var clean = SanitizeIdentifier(code, SnapshotConstants.MaxDiagnosticCodeLength);
            if (clean != null && list.Count < SnapshotConstants.MaxBattleDiagnosticCodes && !list.Contains(clean))
            {
                list.Add(clean);
            }
        }

        private static int? NormalizeNonNegInt(int? val, int max) =>
            val.HasValue && val.Value >= 0 ? Math.Min(val.Value, max) : (int?)null;

        private static float? NormalizeNonNegFloat(float? val) =>
            val.HasValue && !float.IsNaN(val.Value) && !float.IsInfinity(val.Value) && val.Value >= 0f
                ? (float?)Math.Round(val.Value, 2)
                : null;

        private static float? NormalizeRatio(float? val) =>
            val.HasValue && !float.IsNaN(val.Value) && !float.IsInfinity(val.Value) && val.Value >= 0f && val.Value <= 1.05f
                ? (float?)Math.Round(Math.Min(1f, val.Value), 3)
                : null;

        private static string SanitizeIdentifier(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw.Trim();
            if (trimmed.Length > maxLen) trimmed = trimmed.Substring(0, maxLen);
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                if (!ok) return null;
            }
            return trimmed;
        }

        private static string SanitizeText(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var clean = raw.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (clean.Length == 0) return null;
            return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen).Trim();
        }
    }
}
