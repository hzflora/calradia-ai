using System;
using System.Globalization;
using TaleWorlds.CampaignSystem.Roster;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Bannerlord main-thread adapter that extracts detached primitive roster elements
    /// from <see cref="TroopRoster"/> without exposing any TaleWorlds object references
    /// to aggregation, serialization, or background publisher threads.
    /// </summary>
    internal static class BannerlordPartyRosterAdapter
    {
        /// <summary>
        /// Reads <paramref name="memberRoster"/> strictly on Bannerlord's main thread using
        /// <see cref="TroopRoster.Count"/> and <see cref="TroopRoster.GetElementCopyAtIndex(int)"/>
        /// to avoid allocating cached MBList copies on periodic ticks.
        /// </summary>
        public static RawRosterElement[] ReadMemberRosterOnMainThread(TroopRoster memberRoster, out string errorDetail)
        {
            errorDetail = null;

            if (memberRoster == null)
            {
                errorDetail = "MainParty.Party.MemberRoster is null.";
                return null;
            }

            try
            {
                var slotCount = memberRoster.Count;
                if (slotCount < 0)
                {
                    errorDetail = FormattableString.Invariant($"MemberRoster.Count returned negative value: {slotCount}.");
                    return null;
                }

                if (slotCount == 0)
                {
                    return Array.Empty<RawRosterElement>();
                }

                var result = new RawRosterElement[slotCount];
                for (var i = 0; i < slotCount; i++)
                {
                    var element = memberRoster.GetElementCopyAtIndex(i);
                    var character = element.Character;
                    var isHero = character != null && character.IsHero;
                    string runtimeDisplayName = null;
                    string runtimeCultureId = null;
                    if (isHero)
                    {
                        // Verified in Bannerlord v1.4.8.119303 IL:
                        // - CharacterObject.IsHero checks _heroObject != null.
                        // - Hero.Name returns Hero._name (full localized display name); TextObject.ToString() detaches to string.
                        // - Hero.Culture is a public CultureObject field holding the Hero's own runtime culture
                        //   (never Clan.Culture, Kingdom.Culture, or static BasicCharacterObject._culture).
                        var hero = character.HeroObject;
                        var heroNameObj = hero != null ? hero.Name : character.Name;
                        runtimeDisplayName = heroNameObj != null ? heroNameObj.ToString() : null;
                        runtimeCultureId = hero != null && hero.Culture != null ? hero.Culture.StringId : null;
                    }

                    // Verified in Bannerlord v1.4.8.119303 IL and runtime TroopRoster:
                    // - element.Number is total members for this stack, INCLUDING wounded members.
                    // - element.WoundedNumber is the wounded subset (and inspects HeroObject.IsWounded for heroes).
                    result[i] = new RawRosterElement(
                        troopStringId: character != null ? character.StringId : null,
                        totalCount: element.Number,
                        woundedCount: element.WoundedNumber,
                        hasCharacter: character != null,
                        isHero: isHero,
                        runtimeDisplayName: runtimeDisplayName,
                        runtimeCultureId: runtimeCultureId);
                }

                return result;
            }
            catch (Exception ex)
            {
                errorDetail = FormattableString.Invariant(
                    $"Exception while reading MemberRoster on main thread: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
