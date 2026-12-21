using System;
using System.Globalization;
using System.Text;

namespace CalradiaAI.Contracts
{
    /// <summary>
    /// Zero-dependency, version-aware RFC 8259 JSON serializer for <see cref="CampaignSnapshot"/>.
    /// Guarantees V1 omits <c>roster</c> and <c>prisonerRoster</c>, V2 includes <c>roster</c> without V4 identity fields,
    /// V3 includes <c>roster</c> and <c>prisonerRoster</c> without V4 identity fields,
    /// and V4 includes runtime Hero identity fields (<c>isHero</c>, <c>runtimeDisplayName</c>) on both rosters.
    /// </summary>
    public static class CampaignSnapshotSerializer
    {
        public static string Serialize(CampaignSnapshot snapshot)
        {
            if (snapshot is null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var includeHeroIdentity = snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV4;
            var includeHeroCulture = snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV5;
            var initialCapacity = 256;
            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV2 && snapshot.Roster is not null)
            {
                initialCapacity += 256 + ((snapshot.Roster.Entries?.Count ?? 0) * (includeHeroCulture ? 160 : includeHeroIdentity ? 128 : 80));
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV3 && snapshot.PrisonerRoster is not null)
            {
                initialCapacity += 256 + ((snapshot.PrisonerRoster.Entries?.Count ?? 0) * (includeHeroCulture ? 144 : includeHeroIdentity ? 112 : 64));
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV6 && snapshot.WorldContext is not null)
            {
                initialCapacity += 512 + ((snapshot.WorldContext.Settlements?.Count ?? 0) * 320);
                if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV7 && snapshot.WorldContext.Kingdoms is not null)
                {
                    initialCapacity += 512 + (snapshot.WorldContext.Kingdoms.Count * 640);
                }
            }

            var sb = new StringBuilder(initialCapacity);
            sb.Append('{');

            AppendIntProperty(sb, "schemaVersion", snapshot.SchemaVersion, first: true);
            AppendStringProperty(sb, "sessionId", snapshot.SessionId);
            AppendStringProperty(sb, "capturedAtUtc", snapshot.CapturedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            AppendStringProperty(sb, "source", snapshot.Source);
            AppendStringProperty(sb, "gameState", snapshot.GameState);
            AppendNullableStringProperty(sb, "playerName", snapshot.PlayerName);
            AppendNullableStringProperty(sb, "clanName", snapshot.ClanName);
            AppendNullableStringProperty(sb, "culture", snapshot.Culture);
            AppendNullableIntProperty(sb, "gold", snapshot.Gold);
            AppendNullableIntProperty(sb, "troopCount", snapshot.TroopCount);

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV2)
            {
                sb.Append(',');
                AppendJsonString(sb, "roster");
                sb.Append(':');
                if (snapshot.Roster is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendRoster(sb, snapshot.Roster, includeHeroIdentity, includeHeroCulture);
                }
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV3)
            {
                sb.Append(',');
                AppendJsonString(sb, "prisonerRoster");
                sb.Append(':');
                if (snapshot.PrisonerRoster is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendPrisonerRoster(sb, snapshot.PrisonerRoster, includeHeroIdentity, includeHeroCulture);
                }
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV6)
            {
                sb.Append(',');
                AppendJsonString(sb, "worldContext");
                sb.Append(':');
                if (snapshot.WorldContext is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendWorldContext(sb, snapshot.WorldContext, includeKingdoms: snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV7);
                }
            }

            if (snapshot.SchemaVersion >= SnapshotConstants.SchemaVersionV8)
            {
                sb.Append(',');
                AppendJsonString(sb, "partyUpgrades");
                sb.Append(':');
                if (snapshot.PartyUpgrades is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendPartyUpgrades(sb, snapshot.PartyUpgrades);
                }

                sb.Append(',');
                AppendJsonString(sb, "prisonerRecruitment");
                sb.Append(':');
                if (snapshot.PrisonerRecruitment is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendPrisonerRecruitment(sb, snapshot.PrisonerRecruitment);
                }

                sb.Append(',');
                AppendJsonString(sb, "battleContext");
                sb.Append(':');
                if (snapshot.BattleContext is null)
                {
                    sb.Append("null");
                }
                else
                {
                    AppendBattleContext(sb, snapshot.BattleContext);
                }
            }

            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendPartyUpgrades(StringBuilder sb, PartyUpgradeSnapshot upgrades)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", WorldContextCaptureStatuses.ToWireString(upgrades.CaptureStatus), first: true);
            AppendNullableIntProperty(sb, "playerGold", upgrades.PlayerGold);
            AppendIntProperty(sb, "totalUpgradeReadyCount", upgrades.TotalUpgradeReadyCount);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (upgrades.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < upgrades.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var e = upgrades.Entries[i];
                    if (e is null)
                    {
                        sb.Append("null");
                        continue;
                    }

                    sb.Append('{');
                    AppendStringProperty(sb, "troopStringId", e.TroopStringId, first: true);
                    AppendIntProperty(sb, "count", e.Count);
                    AppendIntProperty(sb, "woundedCount", e.WoundedCount);
                    AppendNullableIntProperty(sb, "currentXp", e.CurrentXp);
                    AppendStringProperty(sb, "eligibilityState", e.EligibilityState);
                    AppendNullableIntProperty(sb, "totalEligibleCount", e.TotalEligibleCount);

                    sb.Append(',');
                    AppendJsonString(sb, "targets");
                    sb.Append(':');
                    if (e.Targets is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('[');
                        for (var t = 0; t < e.Targets.Count; t++)
                        {
                            if (t > 0) sb.Append(',');
                            var tgt = e.Targets[t];
                            if (tgt is null)
                            {
                                sb.Append("null");
                                continue;
                            }

                            sb.Append('{');
                            AppendStringProperty(sb, "targetStringId", tgt.TargetStringId, first: true);
                            AppendNullableStringProperty(sb, "targetDisplayName", tgt.TargetDisplayName);
                            AppendNullableIntProperty(sb, "requiredXpPerTroop", tgt.RequiredXpPerTroop);
                            AppendNullableIntProperty(sb, "requiredGoldPerTroop", tgt.RequiredGoldPerTroop);
                            AppendNullableStringProperty(sb, "requiredItemCategoryId", tgt.RequiredItemCategoryId);
                            AppendNullableStringProperty(sb, "requiredItemCategoryName", tgt.RequiredItemCategoryName);
                            AppendNullableIntProperty(sb, "availableRequiredItemCount", tgt.AvailableRequiredItemCount);
                            AppendNullableBoolProperty(sb, "hasRequiredItems", tgt.HasRequiredItems);
                            AppendNullableBoolProperty(sb, "hasRequiredPerks", tgt.HasRequiredPerks);
                            AppendNullableStringProperty(sb, "requiredPerkName", tgt.RequiredPerkName);
                            AppendNullableIntProperty(sb, "xpReadyCount", tgt.XpReadyCount);
                            AppendNullableIntProperty(sb, "eligibleCount", tgt.EligibleCount);
                            AppendStringProperty(sb, "eligibilityState", tgt.EligibilityState);
                            sb.Append('}');
                        }
                        sb.Append(']');
                    }

                    sb.Append('}');
                }
                sb.Append(']');
            }

            AppendStringArrayProperty(sb, "diagnosticCodes", upgrades.DiagnosticCodes);
            sb.Append('}');
        }

        private static void AppendPrisonerRecruitment(StringBuilder sb, PrisonerRecruitmentSnapshot recruitment)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", WorldContextCaptureStatuses.ToWireString(recruitment.CaptureStatus), first: true);
            AppendIntProperty(sb, "totalRecruitableNowCount", recruitment.TotalRecruitableNowCount);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (recruitment.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < recruitment.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var e = recruitment.Entries[i];
                    if (e is null)
                    {
                        sb.Append("null");
                        continue;
                    }

                    sb.Append('{');
                    AppendStringProperty(sb, "troopStringId", e.TroopStringId, first: true);
                    AppendIntProperty(sb, "count", e.Count);
                    AppendBoolProperty(sb, "isHero", e.IsHero);
                    AppendNullableStringProperty(sb, "runtimeDisplayName", e.RuntimeDisplayName);
                    AppendNullableStringProperty(sb, "runtimeCultureId", e.RuntimeCultureId);
                    AppendStringProperty(sb, "recruitmentState", e.RecruitmentState);
                    AppendNullableIntProperty(sb, "recruitableNowCount", e.RecruitableNowCount);
                    AppendNullableIntProperty(sb, "currentConformity", e.CurrentConformity);
                    AppendNullableIntProperty(sb, "conformityNeededPerPrisoner", e.ConformityNeededPerPrisoner);
                    AppendNullableFloatProperty(sb, "conformityGainPerHour", e.ConformityGainPerHour);
                    AppendNullableFloatProperty(sb, "estimatedHoursToNextRecruitable", e.EstimatedHoursToNextRecruitable);
                    AppendNullableIntProperty(sb, "moraleEffectPerRecruit", e.MoraleEffectPerRecruit);
                    AppendNullableStringProperty(sb, "restrictionReason", e.RestrictionReason);
                    sb.Append('}');
                }
                sb.Append(']');
            }

            AppendStringArrayProperty(sb, "diagnosticCodes", recruitment.DiagnosticCodes);
            sb.Append('}');
        }

        private static void AppendBattleContext(StringBuilder sb, LiveBattleSnapshot battle)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", WorldContextCaptureStatuses.ToWireString(battle.CaptureStatus), first: true);
            AppendNullableStringProperty(sb, "battleId", battle.BattleId);
            AppendStringProperty(sb, "capturedAtUtc", battle.CapturedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            AppendNullableStringProperty(sb, "missionMode", battle.MissionMode);
            AppendNullableStringProperty(sb, "battleType", battle.BattleType);
            AppendNullableStringProperty(sb, "sceneName", battle.SceneName);
            AppendNullableStringProperty(sb, "terrainType", battle.TerrainType);
            AppendNullableStringProperty(sb, "settlementName", battle.SettlementName);
            AppendStringProperty(sb, "playerSide", battle.PlayerSide);
            AppendNullableIntProperty(sb, "battleSize", battle.BattleSize);
            AppendNullableBoolProperty(sb, "isDeploymentOver", battle.IsDeploymentOver);
            AppendNullableFloatProperty(sb, "missionTimeSeconds", battle.MissionTimeSeconds);

            sb.Append(',');
            AppendJsonString(sb, "friendlySide");
            sb.Append(':');
            if (battle.FriendlySide is null) sb.Append("null");
            else AppendBattleSide(sb, battle.FriendlySide);

            sb.Append(',');
            AppendJsonString(sb, "enemySide");
            sb.Append(':');
            if (battle.EnemySide is null) sb.Append("null");
            else AppendBattleSide(sb, battle.EnemySide);

            AppendStringArrayProperty(sb, "diagnosticCodes", battle.DiagnosticCodes);
            sb.Append('}');
        }

        private static void AppendBattleSide(StringBuilder sb, BattleSideSnapshot side)
        {
            sb.Append('{');
            AppendStringProperty(sb, "sideRole", side.SideRole, first: true);
            AppendNullableStringProperty(sb, "commanderName", side.CommanderName);
            AppendNullableStringProperty(sb, "factionName", side.FactionName);
            AppendNullableIntProperty(sb, "participatingPartyCount", side.ParticipatingPartyCount);
            AppendNullableIntProperty(sb, "campaignStartingHealthyCount", side.CampaignStartingHealthyCount);
            AppendNullableIntProperty(sb, "campaignCurrentTroopCount", side.CampaignCurrentTroopCount);
            AppendNullableFloatProperty(sb, "campaignStrengthRatio", side.CampaignStrengthRatio);
            AppendNullableIntProperty(sb, "deployedActiveCount", side.DeployedActiveCount);
            AppendNullableIntProperty(sb, "remainingReinforcementsCount", side.RemainingReinforcementsCount);
            AppendNullableBoolProperty(sb, "isReinforcementEnabled", side.IsReinforcementEnabled);
            AppendNullableBoolProperty(sb, "isSideDepleted", side.IsSideDepleted);
            AppendNullableIntProperty(sb, "deployedInfantryCount", side.DeployedInfantryCount);
            AppendNullableIntProperty(sb, "deployedRangedCount", side.DeployedRangedCount);
            AppendNullableIntProperty(sb, "deployedCavalryCount", side.DeployedCavalryCount);
            AppendNullableIntProperty(sb, "deployedHorseArcherCount", side.DeployedHorseArcherCount);
            AppendNullableIntProperty(sb, "deployedOtherCount", side.DeployedOtherCount);
            AppendNullableIntProperty(sb, "killedCount", side.KilledCount);
            AppendNullableIntProperty(sb, "woundedCount", side.WoundedCount);
            AppendNullableIntProperty(sb, "routedCount", side.RoutedCount);
            AppendNullableIntProperty(sb, "totalCasualtiesCount", side.TotalCasualtiesCount);

            sb.Append(',');
            AppendJsonString(sb, "formations");
            sb.Append(':');
            if (side.Formations is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < side.Formations.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var f = side.Formations[i];
                    if (f is null)
                    {
                        sb.Append("null");
                        continue;
                    }

                    sb.Append('{');
                    AppendStringProperty(sb, "formationClass", f.FormationClass, first: true);
                    AppendIntProperty(sb, "unitCount", f.UnitCount);
                    AppendNullableStringProperty(sb, "arrangementOrder", f.ArrangementOrder);
                    AppendNullableStringProperty(sb, "movementOrder", f.MovementOrder);
                    AppendNullableStringProperty(sb, "firingOrder", f.FiringOrder);
                    AppendNullableFloatProperty(sb, "infantryRatio", f.InfantryRatio);
                    AppendNullableFloatProperty(sb, "rangedRatio", f.RangedRatio);
                    AppendNullableFloatProperty(sb, "cavalryRatio", f.CavalryRatio);
                    AppendNullableFloatProperty(sb, "horseArcherRatio", f.HorseArcherRatio);
                    AppendNullableFloatProperty(sb, "shieldRatio", f.ShieldRatio);
                    AppendNullableFloatProperty(sb, "formationPower", f.FormationPower);
                    AppendNullableFloatProperty(sb, "casualtyRatio", f.CasualtyRatio);
                    AppendNullableBoolProperty(sb, "isUnderRangedAttack", f.IsUnderRangedAttack);
                    AppendNullableBoolProperty(sb, "isUnderCavalryCharge", f.IsUnderCavalryCharge);
                    sb.Append('}');
                }
                sb.Append(']');
            }

            sb.Append('}');
        }

        private static void AppendWorldContext(StringBuilder sb, WorldContextSnapshot world, bool includeKingdoms)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", WorldContextCaptureStatuses.ToWireString(world.CaptureStatus), first: true);
            AppendNullableStringProperty(sb, "playerFactionId", world.PlayerFactionId);
            AppendNullableStringProperty(sb, "playerFactionName", world.PlayerFactionName);
            AppendNullableFloatProperty(sb, "playerPartyStrength", world.PlayerPartyStrength);
            AppendNullableIntProperty(sb, "playerHealthyTroopCount", world.PlayerHealthyTroopCount);
            AppendNullableStringProperty(sb, "currentSettlementId", world.CurrentSettlementId);
            AppendNullableStringProperty(sb, "currentSettlementName", world.CurrentSettlementName);

            sb.Append(',');
            AppendJsonString(sb, "attachedArmy");
            sb.Append(':');
            if (world.AttachedArmy is null)
            {
                sb.Append("null");
            }
            else
            {
                var army = world.AttachedArmy;
                sb.Append('{');
                AppendNullableStringProperty(sb, "armyName", army.ArmyName, first: true);
                AppendNullableStringProperty(sb, "leaderName", army.LeaderName);
                AppendIntProperty(sb, "partyCount", army.PartyCount);
                AppendIntProperty(sb, "totalManCount", army.TotalManCount);
                AppendIntProperty(sb, "totalHealthyMembers", army.TotalHealthyMembers);
                AppendNullableFloatProperty(sb, "totalStrength", army.TotalStrength);
                AppendBoolProperty(sb, "isPlayerLeader", army.IsPlayerLeader);
                sb.Append('}');
            }

            sb.Append(',');
            AppendJsonString(sb, "settlements");
            sb.Append(':');
            if (world.Settlements is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < world.Settlements.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var s = world.Settlements[i];
                    if (s is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('{');
                        AppendStringProperty(sb, "settlementId", s.SettlementId, first: true);
                        AppendStringProperty(sb, "name", s.Name);
                        AppendStringProperty(sb, "settlementType", s.SettlementType);
                        AppendNullableStringProperty(sb, "cultureId", s.CultureId);
                        AppendNullableStringProperty(sb, "ownerClanName", s.OwnerClanName);
                        AppendNullableStringProperty(sb, "ownerFactionId", s.OwnerFactionId);
                        AppendNullableStringProperty(sb, "ownerFactionName", s.OwnerFactionName);
                        AppendNullableBoolProperty(sb, "isAtWarWithPlayer", s.IsAtWarWithPlayer);
                        AppendBoolProperty(sb, "isPlayerOwned", s.IsPlayerOwned);
                        AppendNullableIntProperty(sb, "garrisonCount", s.GarrisonCount);
                        AppendNullableIntProperty(sb, "garrisonWoundedCount", s.GarrisonWoundedCount);
                        AppendNullableFloatProperty(sb, "garrisonStrength", s.GarrisonStrength);
                        AppendNullableIntProperty(sb, "militiaCount", s.MilitiaCount);
                        AppendNullableFloatProperty(sb, "militiaStrength", s.MilitiaStrength);
                        AppendNullableIntProperty(sb, "stationedLordPartyCount", s.StationedLordPartyCount);
                        AppendNullableIntProperty(sb, "stationedLordTroopCount", s.StationedLordTroopCount);
                        AppendNullableFloatProperty(sb, "stationedLordStrength", s.StationedLordStrength);
                        AppendNullableIntProperty(sb, "wallLevel", s.WallLevel);
                        AppendNullableFloatProperty(sb, "foodStocks", s.FoodStocks);
                        AppendBoolProperty(sb, "isUnderSiege", s.IsUnderSiege);
                        AppendNullableIntProperty(sb, "siegeAttackerCount", s.SiegeAttackerCount);
                        AppendNullableIntProperty(sb, "siegeDefenderCount", s.SiegeDefenderCount);
                        AppendNullableFloatProperty(sb, "siegeAttackerStrength", s.SiegeAttackerStrength);
                        AppendNullableFloatProperty(sb, "siegeDefenderStrength", s.SiegeDefenderStrength);
                        AppendNullableIntProperty(sb, "attackerSiegeEnginesCount", s.AttackerSiegeEnginesCount);
                        AppendNullableIntProperty(sb, "defenderSiegeEnginesCount", s.DefenderSiegeEnginesCount);
                        AppendNullableBoolProperty(sb, "isPlayerSiege", s.IsPlayerSiege);
                        sb.Append('}');
                    }
                }
                sb.Append(']');
            }

            sb.Append(',');
            AppendJsonString(sb, "diagnosticCodes");
            sb.Append(':');
            if (world.DiagnosticCodes is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < world.DiagnosticCodes.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var code = world.DiagnosticCodes[i];
                    if (code is null) sb.Append("null");
                    else AppendJsonString(sb, code);
                }
                sb.Append(']');
            }

            if (includeKingdoms)
            {
                AppendNullableStringProperty(sb, "playerKingdomId", world.PlayerKingdomId);
                AppendNullableStringProperty(sb, "playerKingdomName", world.PlayerKingdomName);
                AppendNullableBoolProperty(sb, "isPlayerMercenary", world.IsPlayerMercenary);
                AppendNullableBoolProperty(sb, "isPlayerKingdomRuler", world.IsPlayerKingdomRuler);
                AppendNullableFloatProperty(sb, "playerClanStrength", world.PlayerClanStrength);
                AppendNullableStringProperty(
                    sb,
                    "kingdomCaptureStatus",
                    world.KingdomCaptureStatus.HasValue
                        ? WorldContextCaptureStatuses.ToWireString(world.KingdomCaptureStatus.Value)
                        : null);

                sb.Append(',');
                AppendJsonString(sb, "kingdoms");
                sb.Append(':');
                if (world.Kingdoms is null)
                {
                    sb.Append("null");
                }
                else
                {
                    sb.Append('[');
                    for (var i = 0; i < world.Kingdoms.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        var k = world.Kingdoms[i];
                        if (k is null)
                        {
                            sb.Append("null");
                            continue;
                        }

                        sb.Append('{');
                        AppendStringProperty(sb, "kingdomId", k.KingdomId, first: true);
                        AppendStringProperty(sb, "name", k.Name);
                        AppendNullableStringProperty(sb, "informalName", k.InformalName);
                        AppendNullableStringProperty(sb, "cultureId", k.CultureId);
                        AppendNullableStringProperty(sb, "leaderName", k.LeaderName);
                        AppendNullableStringProperty(sb, "rulingClanName", k.RulingClanName);
                        AppendBoolProperty(sb, "isEliminated", k.IsEliminated);
                        AppendBoolProperty(sb, "isPlayerKingdom", k.IsPlayerKingdom);
                        AppendNullableFloatProperty(sb, "currentTotalStrength", k.CurrentTotalStrength);
                        AppendNullableIntProperty(sb, "clanCount", k.ClanCount);
                        AppendNullableIntProperty(sb, "activeLordPartyCount", k.ActiveLordPartyCount);
                        AppendNullableIntProperty(sb, "activeLordPartyTroopCount", k.ActiveLordPartyTroopCount);
                        AppendNullableIntProperty(sb, "activeArmyCount", k.ActiveArmyCount);
                        AppendNullableIntProperty(sb, "activeArmyTotalTroopCount", k.ActiveArmyTotalTroopCount);
                        AppendNullableIntProperty(sb, "activeArmyTotalHealthyCount", k.ActiveArmyTotalHealthyCount);
                        AppendNullableFloatProperty(sb, "activeArmyTotalStrength", k.ActiveArmyTotalStrength);

                        sb.Append(',');
                        AppendJsonString(sb, "armies");
                        sb.Append(':');
                        if (k.Armies is null)
                        {
                            sb.Append("null");
                        }
                        else
                        {
                            sb.Append('[');
                            for (var a = 0; a < k.Armies.Count; a++)
                            {
                                if (a > 0) sb.Append(',');
                                var army = k.Armies[a];
                                if (army is null)
                                {
                                    sb.Append("null");
                                    continue;
                                }

                                sb.Append('{');
                                AppendNullableStringProperty(sb, "armyName", army.ArmyName, first: true);
                                AppendNullableStringProperty(sb, "leaderName", army.LeaderName);
                                AppendIntProperty(sb, "partyCount", army.PartyCount);
                                AppendIntProperty(sb, "totalManCount", army.TotalManCount);
                                AppendIntProperty(sb, "totalHealthyMembers", army.TotalHealthyMembers);
                                AppendNullableFloatProperty(sb, "totalStrength", army.TotalStrength);
                                AppendNullableFloatProperty(sb, "cohesion", army.Cohesion);
                                AppendNullableStringProperty(sb, "targetName", army.TargetName);
                                sb.Append('}');
                            }
                            sb.Append(']');
                        }

                        AppendNullableIntProperty(sb, "townCount", k.TownCount);
                        AppendNullableIntProperty(sb, "castleCount", k.CastleCount);
                        AppendStringArrayProperty(sb, "settlementNamesSample", k.SettlementNamesSample);
                        AppendStringArrayProperty(sb, "atWarWithKingdomIds", k.AtWarWithKingdomIds);
                        AppendStringArrayProperty(sb, "atWarWithKingdomNames", k.AtWarWithKingdomNames);
                        AppendNullableIntProperty(sb, "atWarWithMinorFactionCount", k.AtWarWithMinorFactionCount);
                        AppendStringArrayProperty(sb, "alliedKingdomIds", k.AlliedKingdomIds);
                        AppendStringArrayProperty(sb, "alliedKingdomNames", k.AlliedKingdomNames);
                        AppendNullableBoolProperty(sb, "isAtWarWithPlayer", k.IsAtWarWithPlayer);
                        AppendNullableBoolProperty(sb, "isAlliedWithPlayer", k.IsAlliedWithPlayer);

                        sb.Append(',');
                        AppendJsonString(sb, "playerStance");
                        sb.Append(':');
                        if (k.PlayerStance is null)
                        {
                            sb.Append("null");
                        }
                        else
                        {
                            sb.Append('{');
                            AppendNullableIntProperty(sb, "playerSideCasualties", k.PlayerStance.PlayerSideCasualties, first: true);
                            AppendNullableIntProperty(sb, "targetSideCasualties", k.PlayerStance.TargetSideCasualties);
                            AppendNullableIntProperty(sb, "playerSideSuccessfulSieges", k.PlayerStance.PlayerSideSuccessfulSieges);
                            AppendNullableIntProperty(sb, "targetSideSuccessfulSieges", k.PlayerStance.TargetSideSuccessfulSieges);
                            AppendNullableIntProperty(sb, "dailyTributePaidByPlayer", k.PlayerStance.DailyTributePaidByPlayer);
                            sb.Append('}');
                        }

                        AppendStringArrayProperty(sb, "missingFields", k.MissingFields);
                        sb.Append('}');
                    }
                    sb.Append(']');
                }
            }

            sb.Append('}');
        }

        private static void AppendStringArrayProperty(StringBuilder sb, string propertyName, System.Collections.Generic.IReadOnlyList<string>? values)
        {
            sb.Append(',');
            AppendJsonString(sb, propertyName);
            sb.Append(':');
            if (values is null)
            {
                sb.Append("null");
                return;
            }

            sb.Append('[');
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var v = values[i];
                if (v is null) sb.Append("null");
                else AppendJsonString(sb, v);
            }
            sb.Append(']');
        }

        private static void AppendPrisonerRoster(StringBuilder sb, PrisonerRosterSnapshot prisonerRoster, bool includeHeroIdentity, bool includeHeroCulture)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", PrisonerRosterCaptureStatuses.ToWireString(prisonerRoster.CaptureStatus), first: true);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (prisonerRoster.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < prisonerRoster.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var entry = prisonerRoster.Entries[i];
                    if (entry is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('{');
                        AppendStringProperty(sb, "troopStringId", entry.TroopStringId, first: true);
                        AppendIntProperty(sb, "count", entry.Count);
                        if (includeHeroIdentity)
                        {
                            AppendBoolProperty(sb, "isHero", entry.IsHero);
                            AppendNullableStringProperty(sb, "runtimeDisplayName", entry.RuntimeDisplayName);
                        }
                        if (includeHeroCulture)
                        {
                            AppendNullableStringProperty(sb, "runtimeCultureId", entry.RuntimeCultureId);
                        }
                        sb.Append('}');
                    }
                }
                sb.Append(']');
            }

            AppendIntProperty(sb, "capturedTotalCount", prisonerRoster.CapturedTotalCount);

            sb.Append(',');
            AppendJsonString(sb, "diagnosticCodes");
            sb.Append(':');
            if (prisonerRoster.DiagnosticCodes is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < prisonerRoster.DiagnosticCodes.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var code = prisonerRoster.DiagnosticCodes[i];
                    if (code is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        AppendJsonString(sb, code);
                    }
                }
                sb.Append(']');
            }

            sb.Append('}');
        }

        private static void AppendRoster(StringBuilder sb, PartyRosterSnapshot roster, bool includeHeroIdentity, bool includeHeroCulture)
        {
            sb.Append('{');
            AppendStringProperty(sb, "captureStatus", PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus), first: true);

            sb.Append(',');
            AppendJsonString(sb, "entries");
            sb.Append(':');
            if (roster.Entries is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < roster.Entries.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var entry = roster.Entries[i];
                    if (entry is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        sb.Append('{');
                        AppendStringProperty(sb, "troopStringId", entry.TroopStringId, first: true);
                        AppendIntProperty(sb, "count", entry.Count);
                        AppendIntProperty(sb, "woundedCount", entry.WoundedCount);
                        if (includeHeroIdentity)
                        {
                            AppendBoolProperty(sb, "isHero", entry.IsHero);
                            AppendNullableStringProperty(sb, "runtimeDisplayName", entry.RuntimeDisplayName);
                        }
                        if (includeHeroCulture)
                        {
                            AppendNullableStringProperty(sb, "runtimeCultureId", entry.RuntimeCultureId);
                        }
                        sb.Append('}');
                    }
                }
                sb.Append(']');
            }

            AppendIntProperty(sb, "capturedTotalCount", roster.CapturedTotalCount);
            AppendIntProperty(sb, "capturedWoundedCount", roster.CapturedWoundedCount);

            sb.Append(',');
            AppendJsonString(sb, "diagnosticCodes");
            sb.Append(':');
            if (roster.DiagnosticCodes is null)
            {
                sb.Append("null");
            }
            else
            {
                sb.Append('[');
                for (var i = 0; i < roster.DiagnosticCodes.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var code = roster.DiagnosticCodes[i];
                    if (code is null)
                    {
                        sb.Append("null");
                    }
                    else
                    {
                        AppendJsonString(sb, code);
                    }
                }
                sb.Append(']');
            }

            sb.Append('}');
        }

        private static void AppendIntProperty(StringBuilder sb, string name, int value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendBoolProperty(StringBuilder sb, string name, bool value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            sb.Append(value ? "true" : "false");
        }

        private static void AppendNullableIntProperty(StringBuilder sb, string name, int? value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value.HasValue)
            {
                sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append("null");
            }
        }

        private static void AppendStringProperty(StringBuilder sb, string name, string? value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            AppendJsonString(sb, value ?? string.Empty);
        }

        private static void AppendNullableBoolProperty(StringBuilder sb, string name, bool? value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value.HasValue)
            {
                sb.Append(value.Value ? "true" : "false");
            }
            else
            {
                sb.Append("null");
            }
        }

        private static void AppendNullableFloatProperty(StringBuilder sb, string name, float? value)
        {
            sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value))
            {
                sb.Append(Math.Round(value.Value, 1).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append("null");
            }
        }

        private static void AppendNullableStringProperty(StringBuilder sb, string name, string? value, bool first = false)
        {
            if (!first) sb.Append(',');
            AppendJsonString(sb, name);
            sb.Append(':');
            if (value is null)
            {
                sb.Append("null");
            }
            else
            {
                AppendJsonString(sb, value);
            }
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
