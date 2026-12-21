using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Bannerlord main-thread adapter extracting prisoner recruitment eligibility using verified
    /// Bannerlord v1.4.8.119303 APIs (<see cref="PrisonerRecruitmentCalculationModel"/> and
    /// <see cref="PartyBase.PrisonRoster"/>). Never modifies campaign state or recruits prisoners.
    /// </summary>
    internal static class BannerlordPrisonerRecruitmentAdapter
    {
        public static RawPrisonerRecruitmentElement[] ReadPrisonerRecruitmentOnMainThread(
            Campaign campaign,
            out string errorDetail)
        {
            errorDetail = null;

            if (campaign == null)
            {
                errorDetail = "Campaign.Current is null.";
                return null;
            }

            try
            {
                var partyBase = campaign.MainParty?.Party;
                var prisonRoster = partyBase?.PrisonRoster;
                if (partyBase == null || prisonRoster == null)
                {
                    errorDetail = "MainParty or PrisonRoster is null.";
                    return null;
                }

                var model = campaign.Models?.PrisonerRecruitmentCalculationModel;
                if (model == null)
                {
                    errorDetail = "Campaign.Models.PrisonerRecruitmentCalculationModel is null.";
                    return null;
                }

                var slotCount = prisonRoster.Count;
                if (slotCount <= 0)
                {
                    return Array.Empty<RawPrisonerRecruitmentElement>();
                }

                var result = new List<RawPrisonerRecruitmentElement>(slotCount);
                for (var i = 0; i < slotCount; i++)
                {
                    var element = prisonRoster.GetElementCopyAtIndex(i);
                    var character = element.Character;
                    if (character == null || element.Number <= 0)
                    {
                        continue;
                    }

                    var isHero = character.IsHero;
                    string runtimeDisplayName = null;
                    string runtimeCultureId = null;
                    if (isHero)
                    {
                        var hero = character.HeroObject;
                        runtimeDisplayName = (hero != null ? hero.Name : character.Name)?.ToString();
                        runtimeCultureId = hero?.Culture?.StringId;
                    }

                    bool? isRecruitable = null;
                    int? recruitableNow = null;
                    int? conformityNeeded = null;
                    float? gainPerHour = null;
                    int? moraleEffect = null;
                    string restrictionReason = null;

                    if (isHero)
                    {
                        isRecruitable = false;
                        recruitableNow = 0;
                        restrictionReason = "Esir kahramanlar normal esir alımıyla birliğe katılamaz.";
                    }
                    else
                    {
                        try
                        {
                            int needed;
                            isRecruitable = model.IsPrisonerRecruitable(partyBase, character, out needed);
                            conformityNeeded = needed;
                        }
                        catch { }

                        if (!conformityNeeded.HasValue)
                        {
                            try { conformityNeeded = model.GetConformityNeededToRecruitPrisoner(character); } catch { }
                        }

                        try { recruitableNow = model.CalculateRecruitableNumber(partyBase, character); } catch { }
                        try { gainPerHour = model.GetConformityChangePerHour(partyBase, character).ResultNumber; } catch { }
                        try { moraleEffect = model.GetPrisonerRecruitmentMoraleEffect(partyBase, character, 1); } catch { }

                        if (isRecruitable == false)
                        {
                            restrictionReason = FormattableString.Invariant(
                                $"Bu esir (Seviye {character.Tier}) mevcut oyun kurallarına göre şu an birliğe alınamıyor.");
                        }
                    }

                    // In Bannerlord v1.4.8.119303, PrisonRoster stores accumulated prisoner conformity in TroopRosterElement.Xp.
                    result.Add(new RawPrisonerRecruitmentElement(
                        troopStringId: character.StringId,
                        count: element.Number,
                        isHero: isHero,
                        runtimeDisplayName: runtimeDisplayName,
                        runtimeCultureId: runtimeCultureId,
                        isRecruitable: isRecruitable,
                        recruitableNowCount: recruitableNow,
                        currentConformity: isHero ? (int?)null : element.Xp,
                        conformityNeededPerPrisoner: conformityNeeded,
                        conformityGainPerHour: gainPerHour,
                        moraleEffectPerRecruit: moraleEffect,
                        restrictionReason: restrictionReason));
                }

                return result.ToArray();
            }
            catch (Exception ex)
            {
                errorDetail = FormattableString.Invariant($"Exception reading prisoner recruitment: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
