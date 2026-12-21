using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Bannerlord main-thread adapter extracting troop upgrade eligibility using verified
    /// Bannerlord v1.4.8.119303 APIs (<see cref="PartyTroopUpgradeModel"/>, <see cref="TroopRosterElement.Xp"/>,
    /// <see cref="CharacterObject.UpgradeTargets"/>, and <see cref="PartyBase.ItemRoster"/>).
    /// Detaches all data into immutable primitive records; never exposes TaleWorlds references off-thread.
    /// </summary>
    internal static class BannerlordPartyUpgradeAdapter
    {
        public static RawPartyUpgradeElement[] ReadPartyUpgradesOnMainThread(
            Campaign campaign,
            out int? playerGold,
            out string errorDetail)
        {
            playerGold = null;
            errorDetail = null;

            if (campaign == null)
            {
                errorDetail = "Campaign.Current is null.";
                return null;
            }

            try
            {
                var mainParty = campaign.MainParty;
                var partyBase = mainParty?.Party;
                var memberRoster = partyBase?.MemberRoster;
                if (partyBase == null || memberRoster == null)
                {
                    errorDetail = "MainParty or MemberRoster is null.";
                    return null;
                }

                playerGold = mainParty.LeaderHero?.Gold;
                var upgradeModel = campaign.Models?.PartyTroopUpgradeModel;
                if (upgradeModel == null)
                {
                    errorDetail = "Campaign.Models.PartyTroopUpgradeModel is null.";
                    return null;
                }

                // Pre-index item category counts from ItemRoster once per snapshot (includes CanSubstitute).
                var itemCategoryCounts = BuildItemCategoryCounts(partyBase.ItemRoster);

                var slotCount = memberRoster.Count;
                if (slotCount <= 0)
                {
                    return Array.Empty<RawPartyUpgradeElement>();
                }

                var result = new List<RawPartyUpgradeElement>(slotCount);
                for (var i = 0; i < slotCount; i++)
                {
                    var element = memberRoster.GetElementCopyAtIndex(i);
                    var character = element.Character;
                    if (character == null || element.Number <= 0)
                    {
                        continue;
                    }

                    if (character.IsHero)
                    {
                        continue;
                    }

                    bool? isUpgradeable = null;
                    try
                    {
                        isUpgradeable = upgradeModel.IsTroopUpgradeable(partyBase, character);
                    }
                    catch
                    {
                        isUpgradeable = null;
                    }

                    var rawTargets = ReadTargets(partyBase, character, upgradeModel, itemCategoryCounts);
                    result.Add(new RawPartyUpgradeElement(
                        troopStringId: character.StringId,
                        isHero: false,
                        count: element.Number,
                        woundedCount: element.WoundedNumber,
                        currentXp: element.Xp,
                        isTroopUpgradeable: isUpgradeable,
                        targets: rawTargets));
                }

                return result.ToArray();
            }
            catch (Exception ex)
            {
                errorDetail = FormattableString.Invariant($"Exception reading party upgrades: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private static RawPartyUpgradeTarget[] ReadTargets(
            PartyBase partyBase,
            CharacterObject character,
            PartyTroopUpgradeModel upgradeModel,
            Dictionary<ItemCategory, int> itemCategoryCounts)
        {
            var targets = character.UpgradeTargets;
            if (targets == null || targets.Length == 0)
            {
                return Array.Empty<RawPartyUpgradeTarget>();
            }

            var list = new List<RawPartyUpgradeTarget>(targets.Length);
            for (var t = 0; t < targets.Length; t++)
            {
                var target = targets[t];
                if (target == null) continue;

                int? xpCost = null;
                int? goldCost = null;
                bool? hasItems = null;
                bool? hasPerks = null;
                string perkName = null;
                bool? canUpgrade = null;

                try { xpCost = upgradeModel.GetXpCostForUpgrade(partyBase, character, target); } catch { }
                try { goldCost = (int)Math.Ceiling(upgradeModel.GetGoldCostForUpgrade(partyBase, character, target).ResultNumber); } catch { }
                try { hasItems = upgradeModel.DoesPartyHaveRequiredItemsForUpgrade(partyBase, target); } catch { }
                try
                {
                    PerkObject requiredPerk;
                    hasPerks = upgradeModel.DoesPartyHaveRequiredPerksForUpgrade(partyBase, character, target, out requiredPerk);
                    if (requiredPerk != null)
                    {
                        perkName = requiredPerk.Name?.ToString();
                    }
                }
                catch { }
                try { canUpgrade = upgradeModel.CanPartyUpgradeTroopToTarget(partyBase, character, target); } catch { }

                var reqCat = target.UpgradeRequiresItemFromCategory;
                string reqCatId = reqCat?.StringId;
                string reqCatName = reqCat?.GetName()?.ToString();
                int? availItems = null;
                if (reqCat != null && itemCategoryCounts != null)
                {
                    availItems = CountMatchingItems(itemCategoryCounts, reqCat);
                }

                list.Add(new RawPartyUpgradeTarget(
                    targetStringId: target.StringId,
                    targetDisplayName: target.Name?.ToString(),
                    requiredXpPerTroop: xpCost,
                    requiredGoldPerTroop: goldCost,
                    requiredItemCategoryId: reqCatId,
                    requiredItemCategoryName: reqCatName,
                    availableRequiredItemCount: availItems,
                    hasRequiredItems: hasItems,
                    hasRequiredPerks: hasPerks,
                    requiredPerkName: perkName,
                    canPartyUpgradeToTarget: canUpgrade));
            }

            return list.ToArray();
        }

        private static Dictionary<ItemCategory, int> BuildItemCategoryCounts(ItemRoster itemRoster)
        {
            if (itemRoster == null) return null;

            var counts = new Dictionary<ItemCategory, int>();
            try
            {
                var len = itemRoster.Count;
                for (var i = 0; i < len; i++)
                {
                    var el = itemRoster.GetElementCopyAtIndex(i);
                    if (el.Amount <= 0) continue;
                    var item = el.EquipmentElement.Item;
                    var cat = item?.ItemCategory;
                    if (cat == null) continue;

                    if (counts.TryGetValue(cat, out var prev))
                    {
                        counts[cat] = prev + el.Amount;
                    }
                    else
                    {
                        counts[cat] = el.Amount;
                    }
                }
            }
            catch
            {
                return null;
            }

            return counts;
        }

        private static int CountMatchingItems(Dictionary<ItemCategory, int> counts, ItemCategory requiredCategory)
        {
            var total = 0;
            foreach (var kv in counts)
            {
                var cat = kv.Key;
                if (cat == requiredCategory || cat.CanSubstitute == requiredCategory)
                {
                    total += kv.Value;
                }
            }
            return total;
        }
    }
}
