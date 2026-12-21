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
                var playerKingdom = playerClan?.Kingdom;
                var playerFaction = mainParty?.MapFaction ?? Hero.MainHero?.MapFaction ?? (IFaction)playerClan;

                var data = new RawWorldContextData
                {
                    PlayerFactionId = playerFaction?.StringId,
                    PlayerFactionName = playerFaction?.Name?.ToString(),
                    PlayerPartyStrength = ReadPartyStrength(mainParty?.Party),
                    PlayerHealthyTroopCount = mainParty?.Party?.NumberOfHealthyMembers,
                    CurrentSettlementId = mainParty?.CurrentSettlement?.StringId,
                    CurrentSettlementName = mainParty?.CurrentSettlement?.Name?.ToString(),
                    DiplomacyUnavailable = playerFaction == null,
                    PlayerKingdomId = playerKingdom?.StringId,
                    PlayerKingdomName = playerKingdom?.Name?.ToString(),
                    IsPlayerMercenary = playerClan != null ? (bool?)playerClan.IsUnderMercenaryService : null,
                    IsPlayerKingdomRuler = playerKingdom != null && playerClan != null
                        ? (bool?)ReferenceEquals(playerKingdom.RulingClan, playerClan)
                        : null,
                    PlayerClanStrength = playerClan != null ? SafeReadFloat(() => playerClan.CurrentTotalStrength) : null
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

                // Schema V7: Collect live kingdom military, territorial, and diplomatic registries on the main thread.
                var allKingdoms = Kingdom.All;
                if (allKingdoms != null)
                {
                    data.KingdomRegistryAvailable = true;
                    var collectedKingdoms = new List<RawKingdomInfo>(allKingdoms.Count);
                    for (var i = 0; i < allKingdoms.Count; i++)
                    {
                        var kingdom = allKingdoms[i];
                        if (kingdom == null || string.IsNullOrWhiteSpace(kingdom.StringId))
                        {
                            continue;
                        }

                        try
                        {
                            collectedKingdoms.Add(ReadKingdom(kingdom, playerKingdom, playerFaction));
                        }
                        catch
                        {
                            data.HadKingdomReadErrors = true;
                        }
                    }

                    data.Kingdoms = collectedKingdoms;
                }
                else
                {
                    data.KingdomRegistryAvailable = false;
                }

                return data;
            }
            catch (Exception ex)
            {
                readError = ex.Message;
                return null;
            }
        }

        private static RawKingdomInfo ReadKingdom(
            Kingdom kingdom,
            Kingdom playerKingdom,
            IFaction playerFaction)
        {
            var missingFields = new List<string>();
            var isPlayerKingdom = playerKingdom != null && ReferenceEquals(kingdom, playerKingdom);

            float? currentTotalStrength = SafeReadFloat(() => kingdom.CurrentTotalStrength);
            if (!currentTotalStrength.HasValue)
            {
                missingFields.Add("currentTotalStrength");
            }

            int? clanCount = null;
            var clans = kingdom.Clans;
            if (clans != null)
            {
                clanCount = clans.Count;
            }
            else
            {
                missingFields.Add("clans");
            }

            // Active lord war parties belonging to this kingdom.
            int? activeLordPartyCount = null;
            int? activeLordPartyTroops = null;
            var warParties = kingdom.WarPartyComponents;
            if (warParties != null)
            {
                var partyCount = 0;
                var totalTroops = 0;
                for (var i = 0; i < warParties.Count; i++)
                {
                    var wp = warParties[i];
                    var mp = wp?.MobileParty;
                    if (mp == null || !mp.IsActive)
                    {
                        continue;
                    }

                    partyCount++;
                    if (mp.MemberRoster != null)
                    {
                        totalTroops += Math.Max(0, mp.MemberRoster.TotalManCount);
                    }
                }

                activeLordPartyCount = partyCount;
                activeLordPartyTroops = totalTroops;
            }
            else
            {
                missingFields.Add("warParties");
            }

            // Active kingdom armies — strictly distinguish null (registry unavailable) from 0 (empty list).
            int? activeArmyCount = null;
            int? activeArmyTotalTroops = null;
            int? activeArmyTotalHealthy = null;
            float? activeArmyTotalStrength = null;
            var armySummaries = new List<RawKingdomArmyInfo>();

            var armies = kingdom.Armies;
            if (armies != null)
            {
                activeArmyCount = armies.Count;
                var totalMen = 0;
                var totalHealthy = 0;
                var totalStrength = 0f;
                var anyStrength = false;

                for (var i = 0; i < armies.Count; i++)
                {
                    var army = armies[i];
                    if (army == null)
                    {
                        continue;
                    }

                    var men = Math.Max(0, army.TotalManCount);
                    var healthy = Math.Max(0, Math.Min(men, army.TotalHealthyMembers));
                    var str = SafeReadFloat(() => army.CalculateCurrentStrength());
                    totalMen += men;
                    totalHealthy += healthy;
                    if (str.HasValue)
                    {
                        totalStrength += str.Value;
                        anyStrength = true;
                    }

                    var targetSettlement = army.AiBehaviorObject as Settlement;
                    armySummaries.Add(new RawKingdomArmyInfo
                    {
                        ArmyName = army.Name?.ToString(),
                        LeaderName = army.LeaderParty?.LeaderHero?.Name?.ToString() ?? army.LeaderParty?.Name?.ToString(),
                        PartyCount = army.Parties != null ? army.Parties.Count : army.LeaderPartyAndAttachedPartiesCount,
                        TotalManCount = men,
                        TotalHealthyMembers = healthy,
                        TotalStrength = str,
                        Cohesion = SafeReadFloat(() => army.Cohesion),
                        TargetName = targetSettlement?.Name?.ToString()
                    });
                }

                activeArmyTotalTroops = totalMen;
                activeArmyTotalHealthy = totalHealthy;
                activeArmyTotalStrength = armies.Count == 0 ? 0f : (anyStrength ? (float?)totalStrength : null);
            }
            else
            {
                missingFields.Add("armies");
            }

            // Territorial holdings (fortified fiefs: towns & castles).
            int? townCount = null;
            int? castleCount = null;
            var settlementSample = new List<string>();
            var fiefs = kingdom.Fiefs;
            if (fiefs != null)
            {
                var towns = 0;
                var castles = 0;
                for (var i = 0; i < fiefs.Count; i++)
                {
                    var fief = fiefs[i];
                    if (fief == null) continue;
                    if (fief.IsTown)
                    {
                        towns++;
                        if (settlementSample.Count < SnapshotConstants.MaxKingdomSettlementSample && fief.Name != null)
                        {
                            settlementSample.Add(fief.Name.ToString());
                        }
                    }
                    else if (fief.IsCastle)
                    {
                        castles++;
                    }
                }

                // Fill remaining sample slots with castle names if kingdom has fewer than cap towns.
                if (settlementSample.Count < SnapshotConstants.MaxKingdomSettlementSample)
                {
                    for (var i = 0; i < fiefs.Count && settlementSample.Count < SnapshotConstants.MaxKingdomSettlementSample; i++)
                    {
                        var fief = fiefs[i];
                        if (fief != null && fief.IsCastle && fief.Name != null)
                        {
                            settlementSample.Add(fief.Name.ToString());
                        }
                    }
                }

                townCount = towns;
                castleCount = castles;
            }
            else
            {
                missingFields.Add("fiefs");
            }

            // Diplomatic wars (verified Kingdom.FactionsAtWarWith).
            var warKingdomIds = new List<string>();
            var warKingdomNames = new List<string>();
            int? minorFactionWars = null;
            var factionsAtWar = kingdom.FactionsAtWarWith;
            if (factionsAtWar != null)
            {
                var minorCount = 0;
                for (var i = 0; i < factionsAtWar.Count; i++)
                {
                    var enemy = factionsAtWar[i];
                    if (enemy == null || enemy.IsEliminated)
                    {
                        continue;
                    }

                    if (enemy is Kingdom enemyKingdom && !ReferenceEquals(enemyKingdom, kingdom))
                    {
                        if (!string.IsNullOrWhiteSpace(enemyKingdom.StringId))
                        {
                            warKingdomIds.Add(enemyKingdom.StringId);
                        }
                        var enemyName = enemyKingdom.Name?.ToString();
                        if (!string.IsNullOrWhiteSpace(enemyName))
                        {
                            warKingdomNames.Add(enemyName);
                        }
                    }
                    else if (!enemy.IsBanditFaction)
                    {
                        minorCount++;
                    }
                }

                minorFactionWars = minorCount;
            }
            else
            {
                missingFields.Add("diplomacy");
            }

            // Formal alliances (verified native Bannerlord v1.4.8 Kingdom.AlliedKingdoms).
            var alliedIds = new List<string>();
            var alliedNames = new List<string>();
            var alliedKingdoms = kingdom.AlliedKingdoms;
            if (alliedKingdoms != null)
            {
                for (var i = 0; i < alliedKingdoms.Count; i++)
                {
                    var ally = alliedKingdoms[i];
                    if (ally == null || ally.IsEliminated || ReferenceEquals(ally, kingdom))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(ally.StringId))
                    {
                        alliedIds.Add(ally.StringId);
                    }
                    var allyName = ally.Name?.ToString();
                    if (!string.IsNullOrWhiteSpace(allyName))
                    {
                        alliedNames.Add(allyName);
                    }
                }
            }
            else
            {
                missingFields.Add("alliances");
            }

            // Player stance against this kingdom.
            bool? isAtWarWithPlayer = null;
            bool? isAlliedWithPlayer = null;
            RawKingdomWarStanceInfo playerStance = null;

            if (playerFaction != null)
            {
                if (isPlayerKingdom || ReferenceEquals(playerFaction, kingdom))
                {
                    isAtWarWithPlayer = false;
                    isAlliedWithPlayer = false;
                }
                else
                {
                    isAtWarWithPlayer = FactionManager.IsAtWarAgainstFaction(playerFaction, kingdom);
                    if (playerKingdom != null)
                    {
                        isAlliedWithPlayer = playerKingdom.IsAllyWith(kingdom);
                    }

                    var stance = kingdom.GetStanceWith(playerFaction);
                    if (stance != null)
                    {
                        playerStance = new RawKingdomWarStanceInfo
                        {
                            PlayerSideCasualties = SafeReadInt(() => stance.GetCasualties(playerFaction)),
                            TargetSideCasualties = SafeReadInt(() => stance.GetCasualties(kingdom)),
                            PlayerSideSuccessfulSieges = SafeReadInt(() => stance.GetSuccessfulSieges(playerFaction)),
                            TargetSideSuccessfulSieges = SafeReadInt(() => stance.GetSuccessfulSieges(kingdom)),
                            DailyTributePaidByPlayer = SafeReadInt(() => stance.GetDailyTributeToPay(playerFaction))
                        };
                    }
                }
            }

            return new RawKingdomInfo
            {
                KingdomId = kingdom.StringId,
                Name = kingdom.Name?.ToString(),
                InformalName = kingdom.InformalName?.ToString(),
                CultureId = kingdom.Culture?.StringId,
                LeaderName = kingdom.Leader?.Name?.ToString(),
                RulingClanName = kingdom.RulingClan?.Name?.ToString(),
                IsEliminated = kingdom.IsEliminated,
                IsPlayerKingdom = isPlayerKingdom,
                CurrentTotalStrength = currentTotalStrength,
                ClanCount = clanCount,
                ActiveLordPartyCount = activeLordPartyCount,
                ActiveLordPartyTroopCount = activeLordPartyTroops,
                ActiveArmyCount = activeArmyCount,
                ActiveArmyTotalTroopCount = activeArmyTotalTroops,
                ActiveArmyTotalHealthyCount = activeArmyTotalHealthy,
                ActiveArmyTotalStrength = activeArmyTotalStrength,
                Armies = armySummaries,
                TownCount = townCount,
                CastleCount = castleCount,
                SettlementNamesSample = settlementSample,
                AtWarWithKingdomIds = warKingdomIds,
                AtWarWithKingdomNames = warKingdomNames,
                AtWarWithMinorFactionCount = minorFactionWars,
                AlliedKingdomIds = alliedIds,
                AlliedKingdomNames = alliedNames,
                IsAtWarWithPlayer = isAtWarWithPlayer,
                IsAlliedWithPlayer = isAlliedWithPlayer,
                PlayerStance = playerStance,
                MissingFields = missingFields
            };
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
