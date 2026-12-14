using System;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaAI.GameBridge
{
    internal sealed class CampaignSnapshotBehavior : CampaignBehaviorBase
    {
        private readonly Game _game;
        private readonly Campaign _campaign;
        private bool _logged;

        public CampaignSnapshotBehavior(Game game, Campaign campaign)
        {
            _game = game;
            _campaign = campaign;
        }

        public override void RegisterEvents()
        {
            // A new campaign can launch its session before the player's choices are final.
            switch (_campaign.CampaignGameLoadingType)
            {
                case Campaign.GameLoadingType.NewCampaign:
                    CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, LogSnapshot);
                    break;
                case Campaign.GameLoadingType.SavedCampaign:
                    CampaignEvents.OnGameLoadFinishedEvent.AddNonSerializedListener(this, LogSnapshot);
                    break;
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            // The one-time flag belongs to this campaign instance and is never saved.
        }

        private void LogSnapshot()
        {
            if (_logged || Game.Current != _game || Campaign.Current != _campaign)
                return;

            var hero = (_game.PlayerTroop as CharacterObject)?.HeroObject;
            var playerName = FormatName(hero?.Name);
            var clanName = FormatName(Clan.PlayerClan?.Name);
            var gold = FormatNumber(hero?.Gold);
            var troopCount = FormatNumber(_campaign.MainParty?.Party?.MemberRoster?.TotalManCount);

            _logged = true;
            Debug.Print(FormattableString.Invariant(
                $"[CalradiaAI.GameBridge] Kampanya özeti | utc={DateTimeOffset.UtcNow:O} | karakter={playerName} | klan={clanName} | altın={gold} | birlik={troopCount}"));
        }

        private static string FormatName(TextObject name)
        {
            var value = name?.ToString();
            return string.IsNullOrWhiteSpace(value)
                ? "mevcut değil"
                : value.Replace('\r', ' ').Replace('\n', ' ').Replace('|', '/');
        }

        private static string FormatNumber(int? value) =>
            value?.ToString(CultureInfo.InvariantCulture) ?? "mevcut değil";
    }
}
