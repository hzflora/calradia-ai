using System;
using System.Collections.Generic;
using System.Globalization;
using CalradiaAI.Contracts;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Bannerlord main-thread adapter capturing immutable active battlefield telemetry from
    /// verified Bannerlord v1.4.8.119303 APIs (<see cref="Mission.Current"/>, <see cref="MapEvent.PlayerMapEvent"/>,
    /// <see cref="DefaultBattleMissionAgentSpawnLogic"/>, <see cref="Team"/>, and <see cref="Formation"/>).
    /// Strictly separates campaign-level totals from currently deployed battlefield units and never
    /// enumerates individual agents on every UI frame or mutates any battle state.
    /// </summary>
    internal static class BannerlordBattleAdapter
    {
        public static bool IsInActiveCombatBattle()
        {
            try
            {
                var mission = Mission.Current;
                if (mission == null || mission.MissionEnded)
                {
                    return false;
                }

                if (mission.CombatType != Mission.MissionCombatType.Combat)
                {
                    return false;
                }

                return mission.Mode == MissionMode.Battle ||
                       mission.Mode == MissionMode.Deployment ||
                       mission.IsFieldBattle ||
                       mission.IsSiegeBattle;
            }
            catch
            {
                return false;
            }
        }

        public static RawBattleSnapshotData ReadActiveBattleOnMainThread(Campaign campaign)
        {
            if (!IsInActiveCombatBattle())
            {
                return null;
            }

            try
            {
                var mission = Mission.Current;
                if (mission == null || mission.MissionEnded)
                {
                    return null;
                }

                var diagnostics = new List<string>();
                var mapEvent = MapEvent.PlayerMapEvent ?? campaign?.MainParty?.MapEvent;
                if (mapEvent == null)
                {
                    diagnostics.Add(BattleDiagnosticCodes.MapEventUnavailable);
                }

                var spawnLogic = mission.GetMissionBehavior<DefaultBattleMissionAgentSpawnLogic>();
                if (spawnLogic == null)
                {
                    diagnostics.Add(BattleDiagnosticCodes.SpawnLogicUnavailable);
                }

                var playerTeam = mission.PlayerTeam;
                var friendlySideEnum = ResolvePlayerSide(playerTeam, mapEvent, spawnLogic);
                var enemySideEnum = friendlySideEnum == BattleSideEnum.Attacker
                    ? BattleSideEnum.Defender
                    : (friendlySideEnum == BattleSideEnum.Defender ? BattleSideEnum.Attacker : BattleSideEnum.None);

                var friendlyMapSide = mapEvent != null && friendlySideEnum != BattleSideEnum.None
                    ? (friendlySideEnum == BattleSideEnum.Attacker ? mapEvent.AttackerSide : mapEvent.DefenderSide)
                    : null;
                var enemyMapSide = mapEvent != null && enemySideEnum != BattleSideEnum.None
                    ? (enemySideEnum == BattleSideEnum.Attacker ? mapEvent.AttackerSide : mapEvent.DefenderSide)
                    : null;

                var friendlySide = CaptureSide(mission, spawnLogic, friendlySideEnum, friendlyMapSide, playerTeam, isFriendly: true);
                var enemySide = CaptureSide(mission, spawnLogic, enemySideEnum, enemyMapSide, playerTeam, isFriendly: false);

                string battleType;
                if (mission.IsSiegeBattle || (mapEvent != null && mapEvent.IsSiegeAssault)) battleType = "Siege";
                else if (mapEvent != null && mapEvent.IsSallyOut) battleType = "SallyOut";
                else if (mapEvent != null && mapEvent.IsRaid) battleType = "Raid";
                else if (mapEvent != null && mapEvent.IsHideoutBattle) battleType = "Hideout";
                else if (mission.IsFieldBattle || (mapEvent != null && mapEvent.IsFieldBattle)) battleType = "FieldBattle";
                else battleType = mapEvent != null ? mapEvent.EventType.ToString() : "Battle";

                var battleId = mapEvent != null && !string.IsNullOrWhiteSpace(mapEvent.StringId)
                    ? mapEvent.StringId
                    : (!string.IsNullOrWhiteSpace(mission.SceneName) ? mission.SceneName : "active_battle");

                return new RawBattleSnapshotData
                {
                    BattleId = battleId,
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    MissionMode = mission.Mode.ToString(),
                    BattleType = battleType,
                    SceneName = mission.SceneName,
                    TerrainType = mission.HasValidTerrainType ? mission.TerrainType.ToString() : null,
                    SettlementName = mapEvent?.MapEventSettlement?.Name?.ToString(),
                    PlayerSide = ToBattleSideWire(friendlySideEnum),
                    BattleSize = spawnLogic?.BattleSize,
                    IsDeploymentOver = spawnLogic?.IsDeploymentOver,
                    MissionTimeSeconds = mission.CurrentTime >= 0f ? mission.CurrentTime : (float?)null,
                    FriendlySide = friendlySide,
                    EnemySide = enemySide,
                    DiagnosticCodes = diagnostics
                };
            }
            catch
            {
                return null;
            }
        }

        private static BattleSideEnum ResolvePlayerSide(
            Team playerTeam,
            MapEvent mapEvent,
            DefaultBattleMissionAgentSpawnLogic spawnLogic)
        {
            if (playerTeam != null && playerTeam.Side != BattleSideEnum.None)
            {
                return playerTeam.Side;
            }

            if (mapEvent != null && mapEvent.PlayerSide != BattleSideEnum.None)
            {
                return mapEvent.PlayerSide;
            }

            if (spawnLogic != null && spawnLogic.PlayerSide != BattleSideEnum.None)
            {
                return spawnLogic.PlayerSide;
            }

            return BattleSideEnum.None;
        }

        private static RawBattleSideData CaptureSide(
            Mission mission,
            DefaultBattleMissionAgentSpawnLogic spawnLogic,
            BattleSideEnum sideEnum,
            MapEventSide mapSide,
            Team playerTeam,
            bool isFriendly)
        {
            var data = new RawBattleSideData
            {
                SideRole = ToBattleSideWire(sideEnum)
            };

            // 1. Campaign-level force (MapEventSide — strictly separate from deployed mission units)
            if (mapSide != null)
            {
                try
                {
                    data.CampaignStartingHealthyCount = mapSide.HealthyTroopCountAtMapEventStart;
                    data.CampaignCurrentTroopCount = mapSide.TroopCount;
                    data.CampaignStrengthRatio = mapSide.StrengthRatio >= 0f ? mapSide.StrengthRatio : (float?)null;

                    var leaderParty = mapSide.LeaderParty;
                    if (leaderParty != null)
                    {
                        data.CommanderName = leaderParty.LeaderHero?.Name?.ToString() ?? leaderParty.Name?.ToString();
                        data.FactionName = leaderParty.MapFaction?.Name?.ToString();
                    }

                    var parties = mapSide.Parties;
                    if (parties != null)
                    {
                        data.ParticipatingPartyCount = parties.Count;
                        var killed = 0;
                        var wounded = 0;
                        var routed = 0;
                        for (var i = 0; i < parties.Count; i++)
                        {
                            var mp = parties[i];
                            if (mp == null) continue;
                            if (mp.DiedInBattle != null) killed += mp.DiedInBattle.TotalManCount;
                            if (mp.WoundedInBattle != null) wounded += mp.WoundedInBattle.TotalManCount;
                            if (mp.RoutedInBattle != null) routed += mp.RoutedInBattle.TotalManCount;
                        }
                        data.KilledCount = killed;
                        data.WoundedCount = wounded;
                        data.RoutedCount = routed;
                        data.TotalCasualtiesCount = killed + wounded + routed;
                    }
                    else if (mapSide.TroopCasualties >= 0)
                    {
                        data.TotalCasualtiesCount = mapSide.TroopCasualties;
                    }
                }
                catch { }
            }

            // 2. Mission-level deployed agents & remaining reinforcements from DefaultBattleMissionAgentSpawnLogic
            if (spawnLogic != null && sideEnum != BattleSideEnum.None)
            {
                try
                {
                    if (sideEnum == BattleSideEnum.Attacker)
                    {
                        data.DeployedActiveCount = spawnLogic.NumberOfActiveAttackerTroops;
                        data.RemainingReinforcementsCount = spawnLogic.NumberOfRemainingAttackerTroops;
                    }
                    else if (sideEnum == BattleSideEnum.Defender)
                    {
                        data.DeployedActiveCount = spawnLogic.NumberOfActiveDefenderTroops;
                        data.RemainingReinforcementsCount = spawnLogic.NumberOfRemainingDefenderTroops;
                    }

                    data.IsReinforcementEnabled = spawnLogic.IsSideSpawnEnabled(sideEnum);
                    data.IsSideDepleted = spawnLogic.IsSideDepleted(sideEnum);

                    if (string.IsNullOrWhiteSpace(data.CommanderName))
                    {
                        data.CommanderName = spawnLogic.GetGeneralCharacterOfSide(sideEnum)?.Name?.ToString();
                    }
                }
                catch { }
            }

            // 3. Aggregated Mission Team/Formation telemetry (zero per-agent enumeration!)
            try
            {
                var teams = mission.Teams;
                if (teams != null)
                {
                    for (var ti = 0; ti < teams.Count; ti++)
                    {
                        var team = teams[ti];
                        if (team == null) continue;

                        var belongsToSide = sideEnum != BattleSideEnum.None
                            ? team.Side == sideEnum
                            : (playerTeam != null && (isFriendly ? (team == playerTeam || team.IsFriendOf(playerTeam)) : team.IsEnemyOf(playerTeam)));

                        if (!belongsToSide) continue;

                        if (string.IsNullOrWhiteSpace(data.CommanderName))
                        {
                            data.CommanderName = team.GeneralAgent?.Name ?? team.Leader?.Name;
                        }

                        var formations = team.FormationsIncludingEmpty;
                        if (formations == null) continue;

                        for (var fi = 0; fi < formations.Count; fi++)
                        {
                            var f = formations[fi];
                            if (f == null || f.CountOfUnits <= 0) continue;

                            string arrOrder = null;
                            string movOrder = null;
                            string firOrder = null;
                            try { arrOrder = f.ArrangementOrder.OrderEnum.ToString(); } catch { }
                            try { movOrder = f.GetReadonlyMovementOrderReference().OrderEnum.ToString(); } catch { }
                            try { firOrder = f.FiringOrder.OrderEnum.ToString(); } catch { }

                            var qs = f.QuerySystem;
                            float? infR = null, rngR = null, cavR = null, haR = null, shR = null, pow = null, casR = null;
                            bool? underRng = null, underCav = null;
                            if (qs != null)
                            {
                                try
                                {
                                    infR = qs.InfantryUnitRatioReadOnly;
                                    rngR = qs.RangedUnitRatioReadOnly;
                                    cavR = qs.CavalryUnitRatioReadOnly;
                                    haR = qs.RangedCavalryUnitRatioReadOnly;
                                    shR = qs.HasShieldUnitRatioReadOnly;
                                    pow = qs.FormationPowerReadOnly;
                                    casR = qs.CasualtyRatioReadOnly;
                                    underRng = qs.IsUnderRangedAttackReadOnly;
                                    underCav = qs.IsUnderCavalryChargeFromFront;
                                }
                                catch { }
                            }

                            data.Formations.Add(new RawBattleFormationData
                            {
                                FormationClass = f.RepresentativeClass.ToString(),
                                UnitCount = f.CountOfUnits,
                                ArrangementOrder = arrOrder,
                                MovementOrder = movOrder,
                                FiringOrder = firOrder,
                                InfantryRatio = infR,
                                RangedRatio = rngR,
                                CavalryRatio = cavR,
                                HorseArcherRatio = haR,
                                ShieldRatio = shR,
                                FormationPower = pow,
                                CasualtyRatio = casR,
                                IsUnderRangedAttack = underRng,
                                IsUnderCavalryCharge = underCav
                            });
                        }
                    }
                }
            }
            catch { }

            return data;
        }

        private static string ToBattleSideWire(BattleSideEnum side)
        {
            if (side == BattleSideEnum.Attacker) return BattleSides.Attacker;
            if (side == BattleSideEnum.Defender) return BattleSides.Defender;
            return BattleSides.Unknown;
        }
    }
}
