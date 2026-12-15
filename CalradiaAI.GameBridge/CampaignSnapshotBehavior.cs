using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaAI.GameBridge
{
    internal sealed class CampaignSnapshotBehavior : CampaignBehaviorBase
    {
        private readonly Game _game;
        private readonly Campaign _campaign;
        private readonly string _sessionId;
        private readonly GameBridgeLogger _logger;
        private bool _logged;

        public CampaignSnapshotBehavior(Game game, Campaign campaign, string sessionId, GameBridgeLogger logger)
        {
            _game = game;
            _campaign = campaign;
            _sessionId = sessionId;
            _logger = logger;
        }

        public override void RegisterEvents()
        {
            try
            {
                // A new campaign can launch its session before the player's choices are final.
                switch (_campaign.CampaignGameLoadingType)
                {
                    case Campaign.GameLoadingType.NewCampaign:
                        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationOver);
                        _logger?.Debug("Yeni Campaign yaşam döngüsü için OnCharacterCreationIsOverEvent dinleyicisi kaydedildi.", _sessionId);
                        break;
                    case Campaign.GameLoadingType.SavedCampaign:
                        CampaignEvents.OnGameLoadFinishedEvent.AddNonSerializedListener(this, OnSavedCampaignLoaded);
                        _logger?.Debug("Kayıtlı Campaign için OnGameLoadFinishedEvent dinleyicisi kaydedildi.", _sessionId);
                        break;
                    default:
                        _logger?.Warn(
                            FormattableString.Invariant($"Beklenmeyen CampaignGameLoadingType değeri: {_campaign.CampaignGameLoadingType}. Snapshot dinleyicisi kaydedilmedi."),
                            _sessionId);
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("Campaign olay dinleyicileri kaydedilirken hata oluştu.", ex, _sessionId);
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            // The one-time flag belongs to this campaign instance and is never saved.
        }

        private void OnCharacterCreationOver()
        {
            _logger?.Info("Karakter oluşturma tamamlandı.", _sessionId);
            LogSnapshot("OnCharacterCreationIsOverEvent");
        }

        private void OnSavedCampaignLoaded()
        {
            _logger?.Info("Kayıt yükleme tamamlandı.", _sessionId);
            LogSnapshot("OnGameLoadFinishedEvent");
        }

        private void LogSnapshot(string triggerEvent)
        {
            try
            {
                if (_logged)
                {
                    _logger?.Debug("Bu oturum için snapshot zaten alındı; tekrarlanan tetikleme atlandı (" + triggerEvent + ").", _sessionId);
                    return;
                }

                if (Game.Current != _game || Campaign.Current != _campaign)
                {
                    _logger?.Warn("Snapshot tetiklendi ancak aktif Game/Campaign örneği eşleşmedi (" + triggerEvent + ").", _sessionId);
                    return;
                }

                _logger?.Debug("Snapshot hazırlanıyor. Tetikleyici=" + triggerEvent, _sessionId);

                var playerTroop = _game.PlayerTroop as CharacterObject;
                var hero = playerTroop?.HeroObject;
                var playerClan = Clan.PlayerClan;
                var mainParty = _campaign.MainParty;
                var memberRoster = mainParty?.Party?.MemberRoster;

                var missingFields = new List<string>();
                if (hero == null) missingFields.Add("Hero");
                if (string.IsNullOrWhiteSpace(hero?.Name?.ToString())) missingFields.Add("PlayerName");
                if (playerClan == null || string.IsNullOrWhiteSpace(playerClan.Name?.ToString())) missingFields.Add("ClanName");
                if (mainParty == null) missingFields.Add("MainParty");
                if (memberRoster == null) missingFields.Add("MemberRoster");

                if (missingFields.Count > 0)
                {
                    _logger?.Warn("Snapshot alınırken eksik oyun verisi tespit edildi: " + string.Join(", ", missingFields), _sessionId);
                }

                var rawGold = hero?.Gold;
                var rawTroopCount = memberRoster?.TotalManCount;

                if (rawGold.HasValue && rawGold.Value < 0)
                {
                    _logger?.Warn(FormattableString.Invariant($"Beklenmeyen negatif altın değeri okundu: {rawGold.Value}"), _sessionId);
                }

                if (rawTroopCount.HasValue && rawTroopCount.Value < 0)
                {
                    _logger?.Warn(FormattableString.Invariant($"Beklenmeyen negatif birlik sayısı okundu: {rawTroopCount.Value}"), _sessionId);
                }

                var playerName = FormatName(hero?.Name);
                var clanName = FormatName(playerClan?.Name);
                var gold = FormatNumber(rawGold);
                var troopCount = FormatNumber(rawTroopCount);

                _logger?.Debug(
                    FormattableString.Invariant($"Snapshot alanları oluşturuldu: Player={playerName}, Clan={clanName}, Gold={gold}, Troops={troopCount}"),
                    _sessionId);

                LogRosterDiagnostics(memberRoster);

                _logged = true;
                var summaryLine = FormattableString.Invariant(
                    $"[CalradiaAI.GameBridge] Kampanya özeti | utc={DateTimeOffset.UtcNow:O} | karakter={playerName} | klan={clanName} | altın={gold} | birlik={troopCount}");

                // Written verbatim to both native RGL log and dedicated GameBridge log.
                if (_logger != null)
                {
                    _logger.Info(summaryLine, _sessionId, rglMessage: summaryLine);
                }
                else
                {
                    TaleWorlds.Library.Debug.Print(summaryLine);
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("Kampanya snapshot alınırken beklenmeyen hata oluştu.", ex, _sessionId);
            }
        }

        private void LogRosterDiagnostics(TroopRoster memberRoster)
        {
            if (_logger == null)
            {
                return;
            }

            if (memberRoster == null)
            {
                _logger.Debug("Roster tanısı atlandı: MemberRoster null.", _sessionId);
                return;
            }

            try
            {
                _logger.Debug(
                    FormattableString.Invariant(
                        $"Roster özeti | TotalManCount={memberRoster.TotalManCount} | TotalRegulars={memberRoster.TotalRegulars} | TotalHeroes={memberRoster.TotalHeroes} | TotalWounded={memberRoster.TotalWounded} | TotalWoundedHeroes={memberRoster.TotalWoundedHeroes} | TotalWoundedRegulars={memberRoster.TotalWoundedRegulars} | Count={memberRoster.Count}"),
                    _sessionId);

                var elements = memberRoster.GetTroopRoster();
                if (elements == null)
                {
                    _logger.Debug("Roster eleman listesi (GetTroopRoster) null döndü.", _sessionId);
                    return;
                }

                var heroElementCount = 0;
                var heroTotalNumber = 0;
                var regularElementCount = 0;
                var regularTotalNumber = 0;

                var sb = new StringBuilder();
                sb.Append(FormattableString.Invariant($"Roster elemanları (adet={elements.Count}): "));

                for (var i = 0; i < elements.Count; i++)
                {
                    var element = elements[i];
                    var character = element.Character;
                    var isHero = character != null && character.IsHero;
                    var isPlayer = character != null && character.IsPlayerCharacter;
                    var name = FormatName(character?.Name);
                    var stringId = string.IsNullOrWhiteSpace(character?.StringId) ? "-" : character.StringId;

                    if (isHero)
                    {
                        heroElementCount++;
                        heroTotalNumber += element.Number;
                    }
                    else
                    {
                        regularElementCount++;
                        regularTotalNumber += element.Number;
                    }

                    if (i > 0)
                    {
                        sb.Append("; ");
                    }

                    sb.Append(FormattableString.Invariant(
                        $"[{i}] Ad={name}, Id={stringId}, IsHero={isHero}, IsPlayer={isPlayer}, Number={element.Number}, Wounded={element.WoundedNumber}"));
                }

                _logger.Debug(sb.ToString(), _sessionId);
                _logger.Debug(
                    FormattableString.Invariant(
                        $"Roster kahraman/düzenli dağılımı | HeroSatır={heroElementCount} | HeroToplamAdet={heroTotalNumber} | RegularSatır={regularElementCount} | RegularToplamAdet={regularTotalNumber}"),
                    _sessionId);
            }
            catch (Exception ex)
            {
                _logger.Error("Roster tanı bilgileri okunurken hata oluştu.", ex, _sessionId);
            }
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
