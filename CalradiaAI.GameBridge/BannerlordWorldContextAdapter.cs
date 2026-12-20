using System;
using System.Collections.Generic;
using CalradiaAI.Contracts;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Thin Bannerlord v1.4.8.119303 main-thread adapter that extracts read-only global settlement
    /// defense state (all fortified towns &amp; castles), diplomacy/war state, player party strength,
    /// current settlement, and attached allied army state into immutable DTOs.
    ///
    /// Strictly read-only: never mutates campaign state, never accesses TaleWorlds objects off the main thread.
    /// </summary>
    internal static class BannerlordWorldContextAdapter
    {
        public static RawWorldContextData ReadWorldContextOnMainThread(
            Campaign campaign,
            out string readError)
        {
            readError = null;
            if (campaign == null)
            {
                readError = "Campaign is null.";
                return null;
            }

            try
            {
                var mainParty = campaign.MainParty;
                var playerClan = Clan.PlayerClan;
                var playerFaction = mainParty?.MapFaction ?? Hero.MainHero?.MapFaction ?? (IFaction)playerClan;

                var data = new RawWorldContextData
                {
                    PlayerFactionId = playerFaction?.StringId,
                    PlayerFactionName = playerFaction?.Name?.ToString(),
                    PlayerPartyStrength = ReadPartyStrength(mainParty?.Party),
                    PlayerHealthyTroopCount = mainParty?.Party?.NumberOfHealthyMembers,
                    CurrentSettlementId = mainParty?.CurrentSettlement?.StringId,
                    CurrentSettlementName = mainParty?.CurrentSettlement?.Name?.ToString(),
                    DiplomacyUnavailable = playerFaction == null
                };

                var army = mainParty?.Army;
                if (army != null)
                {
                    data.AttachedArmy = new RawAttachedArmyInfo
                    {
                        ArmyName = army.Name?.ToString(),
                        LeaderName = army.ArmyOwner?.Name?.ToString() ?? army.LeaderParty?.Name?.ToString(),
                        PartyCount = army.Parties != null ? army.Parties.Count : 0,
                        TotalManCount = army.TotalManCount,
                        TotalHealthyMembers = army.TotalHealthyMembers,
                        TotalStrength = SafeReadFloat(() => army.CalculateCurrentStrength()),
                        IsPlayerLeader = ReferenceEquals(army.LeaderParty, mainParty)
                    };
                }

                var settlements = Settlement.All;
                var collected = new List<RawSettlementInfo>();

                if (settlements != null)
                {
                    for (var i = 0; i < settlements.Count; i++)
                    {
                        var settlement = settlements[i];
                        if (settlement == null || (!settlement.IsTown && !settlement.IsCastle))
                        {
                            continue;
                        }

                        try
                        {
                            collected.Add(ReadFortifiedSettlement(settlement, playerFaction, playerClan));
                        }
                        catch
                        {
                            data.HadSettlementReadErrors = true;
                        }
                    }
                }

                data.Settlements = collected;
                return data;
            }
            catch (Exception ex)
            {
                readError = ex.Message;
                return null;
            }
        }

        private static RawSettlementInfo ReadFortifiedSettlement(
            Settlement settlement,
            IFaction playerFaction,
            Clan playerClan)
        {
            var town = settlement.Town;
            var ownerClan = settlement.OwnerClan;
            var ownerFaction = settlement.MapFaction;

            bool? isAtWar = null;
            if (playerFaction != null && ownerFaction != null)
            {
                isAtWar = ReferenceEquals(playerFaction, ownerFaction)
                    ? false
                    : FactionManager.IsAtWarAgainstFaction(playerFaction, ownerFaction);
            }

            var isPlayerOwned =
                (playerClan != null && ReferenceEquals(ownerClan, playerClan)) ||
                (playerFaction != null && ReferenceEquals(ownerFaction, playerFaction));

            // Garrison: Town != null is authoritative for fortified towns & castles.
            // In Bannerlord, an empty garrison has GarrisonParty == null (genuine 0), whereas Town == null means unavailable (null).
            int? garrisonCount = null;
            int? garrisonWounded = null;
            float? garrisonStrength = null;
            int? wallLevel = null;
            float? foodStocks = null;

            if (town != null)
            {
                var garrisonParty = town.GarrisonParty;
                if (garrisonParty != null && garrisonParty.MemberRoster != null)
                {
                    garrisonCount = garrisonParty.MemberRoster.TotalManCount;
                    garrisonWounded = garrisonParty.MemberRoster.TotalWounded;
                    garrisonStrength = ReadPartyStrength(garrisonParty.Party);
                }
                else
                {
                    // Fortified town/castle with no GarrisonParty currently holds 0 garrison troops.
                    garrisonCount = 0;
                    garrisonWounded = 0;
                    garrisonStrength = 0f;
                }

                wallLevel = SafeReadInt(() => town.GetWallLevel());
                foodStocks = SafeReadFloat(() => town.FoodStocks);
            }

            // Militia: prefer live MilitiaPartyComponent roster count when present, else floor(Settlement.Militia).
            int? militiaCount = null;
            float? militiaStrength = null;
            var militiaParty = settlement.MilitiaPartyComponent?.MobileParty;
            if (militiaParty != null && militiaParty.MemberRoster != null)
            {
                militiaCount = militiaParty.MemberRoster.TotalManCount;
                militiaStrength = ReadPartyStrength(militiaParty.Party);
            }
            else if (!float.IsNaN(settlement.Militia) && !float.IsInfinity(settlement.Militia) && settlement.Militia >= 0f)
            {
                militiaCount = (int)Math.Floor(settlement.Militia);
            }

            // Stationed defending lord parties currently inside the settlement (excluding garrison, militia, and main party).
            int stationedLordParties = 0;
            int stationedLordTroops = 0;
            float stationedLordStrength = 0f;
            var parties = settlement.Parties;
            if (parties != null)
            {
                for (var p = 0; p < parties.Count; p++)
                {
                    var party = parties[p];
                    if (party == null || party.IsGarrison || party.IsMilitia || party.IsMainParty)
                    {
                        continue;
                    }

                    // Count allied/owner-faction mobile lord parties inside the settlement.
                    if (ownerFaction != null && party.MapFaction != null &&
                        !FactionManager.IsAtWarAgainstFaction(party.MapFaction, ownerFaction) &&
                        party.MemberRoster != null && party.MemberRoster.TotalManCount > 0)
                    {
                        stationedLordParties++;
                        stationedLordTroops += party.MemberRoster.TotalManCount;
                        var ps = ReadPartyStrength(party.Party);
                        if (ps.HasValue)
                        {
                            stationedLordStrength += ps.Value;
                        }
                    }
                }
            }

            // Active siege state (if any).
            var isUnderSiege = settlement.IsUnderSiege;
            int? siegeAttackerCount = null;
            int? siegeDefenderCount = null;
            float? siegeAttackerStrength = null;
            float? siegeDefenderStrength = null;
            int? attackerEngines = null;
            int? defenderEngines = null;
            bool? isPlayerSiege = null;

            var siegeEvent = settlement.SiegeEvent;
            if (siegeEvent != null)
            {
                isUnderSiege = true;
                isPlayerSiege = siegeEvent.IsPlayerSiegeEvent;

                var attackerSide = siegeEvent.GetSiegeEventSide(BattleSideEnum.Attacker);
                var defenderSide = siegeEvent.GetSiegeEventSide(BattleSideEnum.Defender);

                if (attackerSide != null)
                {
                    SumSiegeSideForces(attackerSide, out siegeAttackerCount, out siegeAttackerStrength);
                    attackerEngines = CountDeployedEngines(attackerSide.SiegeEngines);
                }

                if (defenderSide != null)
                {
                    SumSiegeSideForces(defenderSide, out siegeDefenderCount, out siegeDefenderStrength);
                    defenderEngines = CountDeployedEngines(defenderSide.SiegeEngines);
                }
            }

            return new RawSettlementInfo
            {
                SettlementId = settlement.StringId,
                Name = settlement.Name?.ToString(),
                SettlementType = settlement.IsTown ? SettlementTypes.Town : SettlementTypes.Castle,
                CultureId = settlement.Culture?.StringId,
                OwnerClanName = ownerClan?.Name?.ToString(),
                OwnerFactionId = ownerFaction?.StringId,
                OwnerFactionName = ownerFaction?.Name?.ToString(),
                IsAtWarWithPlayer = isAtWar,
                IsPlayerOwned = isPlayerOwned,
                GarrisonCount = garrisonCount,
                GarrisonWoundedCount = garrisonWounded,
                GarrisonStrength = garrisonStrength,
                MilitiaCount = militiaCount,
                MilitiaStrength = militiaStrength,
                StationedLordPartyCount = stationedLordParties,
                StationedLordTroopCount = stationedLordTroops,
                StationedLordStrength = stationedLordParties > 0 ? (float?)stationedLordStrength : 0f,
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
            };
        }

        private static void SumSiegeSideForces(
            TaleWorlds.CampaignSystem.Siege.ISiegeEventSide side,
            out int? totalTroops,
            out float? totalStrength)
        {
            totalTroops = null;
            totalStrength = null;
            try
            {
                var involved = side.GetInvolvedPartiesForEventType(MapEvent.BattleTypes.Siege);
                if (involved == null)
                {
                    return;
                }

                var troops = 0;
                var strength = 0f;
                var sawAny = false;
                foreach (var party in involved)
                {
                    if (party == null) continue;
                    sawAny = true;
                    troops += Math.Max(0, party.NumberOfAllMembers);
                    var ps = ReadPartyStrength(party);
                    if (ps.HasValue)
                    {
                        strength += ps.Value;
                    }
                }

                if (sawAny)
                {
                    totalTroops = troops;
                    totalStrength = strength;
                }
            }
            catch
            {
            }
        }

        private static int? CountDeployedEngines(TaleWorlds.CampaignSystem.Siege.SiegeEvent.SiegeEnginesContainer container)
        {
            if (container == null)
            {
                return null;
            }

            try
            {
                var deployed = container.DeployedSiegeEngines;
                if (deployed == null)
                {
                    return 0;
                }

                var count = 0;
                for (var i = 0; i < deployed.Count; i++)
                {
                    if (deployed[i] != null && deployed[i].IsConstructed)
                    {
                        count++;
                    }
                }
                return count;
            }
            catch
            {
                return null;
            }
        }

        private static float? ReadPartyStrength(PartyBase party)
        {
            if (party == null)
            {
                return null;
            }

            return SafeReadFloat(() => party.CalculateCurrentStrength());
        }

        private static float? SafeReadFloat(Func<float> getter)
        {
            try
            {
                var val = getter();
                return float.IsNaN(val) || float.IsInfinity(val) || val < 0f ? (float?)null : val;
            }
            catch
            {
                return null;
            }
        }

        private static int? SafeReadInt(Func<int> getter)
        {
            try
            {
                var val = getter();
                return val < 0 ? (int?)null : val;
            }
            catch
            {
                return null;
            }
        }
    }
}
