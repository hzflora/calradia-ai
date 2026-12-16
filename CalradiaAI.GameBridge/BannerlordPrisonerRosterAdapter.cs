using System;
using System.Globalization;
using TaleWorlds.CampaignSystem.Roster;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Bannerlord main-thread adapter that extracts detached primitive prisoner elements
    /// from <c>MainParty.Party.PrisonRoster</c> (<see cref="TroopRoster"/>) without exposing
    /// any TaleWorlds object references to aggregation, serialization, or background worker threads.
    /// </summary>
    internal static class BannerlordPrisonerRosterAdapter
    {
        /// <summary>
        /// Reads <paramref name="prisonRoster"/> strictly on Bannerlord's main thread using
        /// <see cref="TroopRoster.Count"/> and <see cref="TroopRoster.GetElementCopyAtIndex(int)"/>.
        /// Verified in Bannerlord v1.4.8.119303 IL:
        /// - <c>MobileParty.PrisonRoster</c> delegates to <c>PartyBase.PrisonRoster</c>.
        /// - <c>PartyBase.NumberOfPrisoners</c> delegates to <c>PrisonRoster.TotalManCount</c>.
        /// - <c>TroopRosterElement.Number</c> holds the prisoner count for that stack.
        /// </summary>
        public static RawPrisonerElement[] ReadPrisonerRosterOnMainThread(TroopRoster prisonRoster, out string errorDetail)
        {
            errorDetail = null;

            if (prisonRoster == null)
            {
                errorDetail = "MainParty.Party.PrisonRoster is null.";
                return null;
            }

            try
            {
                var slotCount = prisonRoster.Count;
                if (slotCount < 0)
                {
                    errorDetail = FormattableString.Invariant($"PrisonRoster.Count returned negative value: {slotCount}.");
                    return null;
                }

                if (slotCount == 0)
                {
                    return Array.Empty<RawPrisonerElement>();
                }

                var result = new RawPrisonerElement[slotCount];
                for (var i = 0; i < slotCount; i++)
                {
                    var element = prisonRoster.GetElementCopyAtIndex(i);
                    var character = element.Character;
                    var isHero = character != null && character.IsHero;
                    string runtimeDisplayName = null;
                    string runtimeCultureId = null;
                    if (isHero)
                    {
                        // Verified in Bannerlord v1.4.8.119303 IL:
                        // - Hero.Culture is a public CultureObject field holding the Hero's own runtime culture
                        //   (never Clan.Culture, Kingdom.Culture, or static BasicCharacterObject._culture).
                        var hero = character.HeroObject;
                        var heroNameObj = hero != null ? hero.Name : character.Name;
                        runtimeDisplayName = heroNameObj != null ? heroNameObj.ToString() : null;
                        runtimeCultureId = hero != null && hero.Culture != null ? hero.Culture.StringId : null;
                    }

                    result[i] = new RawPrisonerElement(
                        troopStringId: character != null ? character.StringId : null,
                        count: element.Number,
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
                    $"Exception while reading PrisonRoster on main thread: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
