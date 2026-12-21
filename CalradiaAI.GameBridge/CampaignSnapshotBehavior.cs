using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using CalradiaAI.Contracts;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaAI.GameBridge
{
    internal sealed class CampaignSnapshotBehavior : CampaignBehaviorBase
    {
        /// <summary>
        /// Periodic live snapshot interval (kept well below the Web dashboard's 10-second stale threshold).
        /// </summary>
        internal static readonly TimeSpan PeriodicPublishInterval = TimeSpan.FromSeconds(4);
        internal static readonly TimeSpan BattlePublishInterval = TimeSpan.FromMilliseconds(2500);
        private static readonly long PeriodicPublishIntervalTicks =
            (long)(PeriodicPublishInterval.TotalSeconds * Stopwatch.Frequency);
        private static readonly long BattlePublishIntervalTicks =
            (long)(BattlePublishInterval.TotalSeconds * Stopwatch.Frequency);

        private readonly Game _game;
        private readonly Campaign _campaign;
        private readonly string _sessionId;
        private readonly GameBridgeLogger _logger;
        private readonly SnapshotPublisher _publisher;

        private bool _logged;
        private bool _isActive = true;
        private bool _isReadyForLivePublish;
        private volatile bool _immediateRefreshRequested;
        private long _nextPeriodicPublishTick;
        private string _lastRosterWarningSignature;
        private string _lastPrisonerWarningSignature;

        public CampaignSnapshotBehavior(
            Game game,
            Campaign campaign,
            string sessionId,
            GameBridgeLogger logger,
            SnapshotPublisher publisher)
        {
            _game = game;
            _campaign = campaign;
            _sessionId = sessionId;
            _logger = logger;
            _publisher = publisher;
        }

        public bool MatchesGame(Game game) => ReferenceEquals(_game, game);

        public void Deactivate()
        {
            _isActive = false;
            _isReadyForLivePublish = false;
            _immediateRefreshRequested = false;
        }

        /// <summary>
        /// Safely requests an immediate main-thread snapshot capture (e.g., before answering a new tactical battle question).
        /// Always executed on Bannerlord's main thread during the next OnMainThreadTick.
        /// </summary>
        public void RequestImmediateRefresh()
        {
            if (_isActive && _isReadyForLivePublish)
            {
                _immediateRefreshRequested = true;
            }
        }

        public void OnSessionEnded()
        {
            var wasReady = _isReadyForLivePublish;
            Deactivate();

            if (wasReady && _publisher != null)
            {
                _logger?.Info("Campaign oturumu sona erdi; ana menü durumu yayımlanıyor.", _sessionId);
                var cleared = CampaignSnapshotFactory.CreateSessionEndedSnapshot(
                    _sessionId,
                    DateTimeOffset.UtcNow,
                    SnapshotConstants.GameStateMainMenu);
                _publisher.Enqueue(cleared);
            }
        }

        /// <summary>
        /// Called during module/game shutdown. Intentionally does NOT enqueue a 'disconnected' HTTP snapshot
        /// because ShutdownResources() cancels the background publisher immediately without blocking Bannerlord's
        /// main thread; the Web backend's 10-second stale-data monitor handles transition to stale automatically.
        /// Normal return to the main menu continues to publish 'mainMenu' via OnGameEnd -> OnSessionEnded().
        /// </summary>
        public void OnModuleUnloading()
        {
            var wasReady = _isReadyForLivePublish;
            Deactivate();

            if (wasReady)
            {
                _logger?.Debug(
                    "Modül kapanışı sırasında behavior devre dışı bırakıldı; garanti edilemeyen disconnected HTTP gönderimi yapılmıyor (Web tarafı 10 sn stale mekanizmasına geçer).",
                    _sessionId);
            }
        }

        /// <summary>
        /// Called on Bannerlord's main thread from MBSubModuleBase.OnApplicationTick.
        /// Reads TaleWorlds state strictly on the main thread and hands an immutable DTO to the background publisher.
        /// </summary>
        public void OnMainThreadTick()
        {
            if (!_isActive || !_isReadyForLivePublish || _publisher == null)
            {
                return;
            }

            var nowTick = Stopwatch.GetTimestamp();
            var immediate = _immediateRefreshRequested;
            if (!immediate && nowTick < _nextPeriodicPublishTick)
            {
                return;
            }

            _immediateRefreshRequested = false;
            var inBattle = BannerlordBattleAdapter.IsInActiveCombatBattle();
            _nextPeriodicPublishTick = nowTick + (inBattle ? BattlePublishIntervalTicks : PeriodicPublishIntervalTicks);

            try
            {
                if (Game.Current != _game || Campaign.Current != _campaign)
                {
                    return;
                }

                var snapshot = BuildCurrentSnapshotOnMainThread(logMissingWarnings: false, out _, out var rosterResult, out var prisonerResult);
                LogPeriodicRosterCaptureState(snapshot, rosterResult);
                LogPeriodicPrisonerCaptureState(prisonerResult);
                _publisher.Enqueue(snapshot);
            }
            catch (Exception ex)
            {
                _logger?.Error("Periyodik canlı snapshot okunurken beklenmeyen hata oluştu.", ex, _sessionId);
            }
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
            LogAndPublishInitialSnapshot("OnCharacterCreationIsOverEvent");
        }

        private void OnSavedCampaignLoaded()
        {
            _logger?.Info("Kayıt yükleme tamamlandı.", _sessionId);
            LogAndPublishInitialSnapshot("OnGameLoadFinishedEvent");
        }

        private void LogAndPublishInitialSnapshot(string triggerEvent)
        {
            try
            {
                if (!_isActive)
                {
                    return;
                }

                if (_logged)
                {
                    _logger?.Debug("Bu oturum için başlangıç snapshot'ı zaten alındı; tekrarlanan tetikleme atlandı (" + triggerEvent + ").", _sessionId);
                    return;
                }

                if (Game.Current != _game || Campaign.Current != _campaign)
                {
                    _logger?.Warn("Snapshot tetiklendi ancak aktif Game/Campaign örneği eşleşmedi (" + triggerEvent + ").", _sessionId);
                    return;
                }

                _logger?.Debug("Snapshot hazırlanıyor. Tetikleyici=" + triggerEvent, _sessionId);

                var snapshot = BuildCurrentSnapshotOnMainThread(logMissingWarnings: true, out var memberRoster, out var rosterResult, out var prisonerResult);

                var playerDisplay = snapshot.PlayerName ?? "mevcut değil";
                var clanDisplay = snapshot.ClanName ?? "mevcut değil";
                var goldDisplay = FormatNumber(snapshot.Gold);
                var troopDisplay = FormatNumber(snapshot.TroopCount);

                _logger?.Debug(
                    FormattableString.Invariant($"Snapshot alanları oluşturuldu: Schema=v{snapshot.SchemaVersion}, Player={playerDisplay}, Clan={clanDisplay}, Gold={goldDisplay}, Troops={troopDisplay}"),
                    _sessionId);

                LogInitialRosterCaptureState(snapshot, rosterResult);
                LogInitialPrisonerCaptureState(prisonerResult);
                LogRosterDiagnostics(memberRoster);

                _logged = true;
                var summaryLine = FormattableString.Invariant(
                    $"[CalradiaAI.GameBridge] Kampanya özeti | utc={snapshot.CapturedAtUtc:O} | karakter={FormatForLog(snapshot.PlayerName)} | klan={FormatForLog(snapshot.ClanName)} | altın={goldDisplay} | birlik={troopDisplay}");

                // Written verbatim to both native RGL log and dedicated GameBridge log.
                if (_logger != null)
                {
                    _logger.Info(summaryLine, _sessionId, rglMessage: summaryLine);
                }
                else
                {
                    TaleWorlds.Library.Debug.Print(summaryLine);
                }

                // Enable periodic live publishing and enqueue the initial snapshot immediately.
                _isReadyForLivePublish = true;
                _nextPeriodicPublishTick = Stopwatch.GetTimestamp() + PeriodicPublishIntervalTicks;
                _publisher?.Enqueue(snapshot);
            }
            catch (Exception ex)
            {
                _logger?.Error("Kampanya snapshot alınırken beklenmeyen hata oluştu.", ex, _sessionId);
            }
        }

        private CampaignSnapshot BuildCurrentSnapshotOnMainThread(
            bool logMissingWarnings,
            out TroopRoster memberRoster,
            out PartyRosterCollectionResult rosterResult,
            out PrisonerRosterCollectionResult prisonerResult)
        {
            var playerTroop = _game.PlayerTroop as CharacterObject;
            var hero = playerTroop?.HeroObject;
            var playerClan = Clan.PlayerClan;
            var mainParty = _campaign.MainParty;
            memberRoster = mainParty?.Party?.MemberRoster;
            var prisonRoster = mainParty?.Party?.PrisonRoster;

            var rawPlayerName = hero?.Name?.ToString();
            var rawClanName = playerClan?.Name?.ToString();
            var rawGold = hero?.Gold;
            var rawTroopCount = memberRoster?.TotalManCount;
            var rawPrisonerCount = prisonRoster?.TotalManCount;

            if (logMissingWarnings)
            {
                var missingFields = new List<string>();
                if (hero == null) missingFields.Add("Hero");
                if (string.IsNullOrWhiteSpace(rawPlayerName)) missingFields.Add("PlayerName");
                if (playerClan == null || string.IsNullOrWhiteSpace(rawClanName)) missingFields.Add("ClanName");
                if (mainParty == null) missingFields.Add("MainParty");
                if (memberRoster == null) missingFields.Add("MemberRoster");
                if (prisonRoster == null) missingFields.Add("PrisonRoster");

                if (missingFields.Count > 0)
                {
                    _logger?.Warn("Snapshot alınırken eksik oyun verisi tespit edildi: " + string.Join(", ", missingFields), _sessionId);
                }

                if (rawGold.HasValue && rawGold.Value < 0)
                {
                    _logger?.Warn(FormattableString.Invariant($"Beklenmeyen negatif altın değeri okundu: {rawGold.Value}"), _sessionId);
                }

                if (rawTroopCount.HasValue && rawTroopCount.Value < 0)
                {
                    _logger?.Warn(FormattableString.Invariant($"Beklenmeyen negatif birlik sayısı okundu: {rawTroopCount.Value}"), _sessionId);
                }

                if (rawPrisonerCount.HasValue && rawPrisonerCount.Value < 0)
                {
                    _logger?.Warn(FormattableString.Invariant($"Unexpected negative prisoner count read from PrisonRoster: {rawPrisonerCount.Value}"), _sessionId);
                }
            }

            string rosterReadError;
            var rawElements = BannerlordPartyRosterAdapter.ReadMemberRosterOnMainThread(memberRoster, out rosterReadError);
            rosterResult = PartyRosterCollector.BuildRosterSnapshot(
                rawElements: rawElements,
                expectedParentTroopCount: rawTroopCount,
                sourceRosterAvailable: rawElements != null && rosterReadError == null,
                unavailableReason: rosterReadError);

            string prisonerReadError;
            var rawPrisoners = BannerlordPrisonerRosterAdapter.ReadPrisonerRosterOnMainThread(prisonRoster, out prisonerReadError);
            prisonerResult = PrisonerRosterCollector.BuildPrisonerRosterSnapshot(
                rawElements: rawPrisoners,
                expectedTotalPrisoners: rawPrisonerCount,
                sourceRosterAvailable: rawPrisoners != null && prisonerReadError == null,
                unavailableReason: prisonerReadError);

            string worldReadError;
            var rawWorld = BannerlordWorldContextAdapter.ReadWorldContextOnMainThread(_campaign, out worldReadError);
            var worldContext = WorldContextCollector.BuildWorldContextSnapshot(
                raw: rawWorld,
                sourceAvailable: rawWorld != null && worldReadError == null,
                unavailableReason: worldReadError,
                includeV7Kingdoms: true);

            int? upgradePlayerGold;
            string upgradeReadError;
            var rawUpgrades = BannerlordPartyUpgradeAdapter.ReadPartyUpgradesOnMainThread(_campaign, out upgradePlayerGold, out upgradeReadError);
            var partyUpgrades = PartyUpgradeCollector.BuildPartyUpgradeSnapshot(
                rawElements: rawUpgrades,
                playerGold: upgradePlayerGold ?? rawGold,
                sourceAvailable: rawUpgrades != null && upgradeReadError == null);

            string recruitmentReadError;
            var rawRecruitment = BannerlordPrisonerRecruitmentAdapter.ReadPrisonerRecruitmentOnMainThread(_campaign, out recruitmentReadError);
            var prisonerRecruitment = PrisonerRecruitmentCollector.BuildPrisonerRecruitmentSnapshot(
                rawElements: rawRecruitment,
                sourceAvailable: rawRecruitment != null && recruitmentReadError == null);

            var rawBattle = BannerlordBattleAdapter.ReadActiveBattleOnMainThread(_campaign);
            var battleContext = rawBattle != null
                ? BattleSnapshotCollector.BuildLiveBattleSnapshot(rawBattle)
                : null;

            return CampaignSnapshotFactory.CreateActiveV8Snapshot(
                sessionId: _sessionId,
                capturedAtUtc: DateTimeOffset.UtcNow,
                gameState: SnapshotConstants.GameStateCampaign,
                playerName: rawPlayerName,
                clanName: rawClanName,
                culture: null,
                gold: rawGold,
                troopCount: rawTroopCount,
                roster: rosterResult.Roster,
                prisonerRoster: prisonerResult.PrisonerRoster,
                worldContext: worldContext,
                partyUpgrades: partyUpgrades,
                prisonerRecruitment: prisonerRecruitment,
                battleContext: battleContext);
        }

        private void LogInitialRosterCaptureState(CampaignSnapshot snapshot, PartyRosterCollectionResult rosterResult)
        {
            if (_logger == null || rosterResult == null || rosterResult.Roster == null)
            {
                return;
            }

            var roster = rosterResult.Roster;
            var statusName = PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus);
            var codes = roster.DiagnosticCodes.Count > 0 ? string.Join(",", roster.DiagnosticCodes) : "-";

            _logger.Debug(
                FormattableString.Invariant(
                    $"V2 roster yakalandı | durum={statusName} | tür={roster.Entries.Count} | yakalanan={roster.CapturedTotalCount} | yaralı={roster.CapturedWoundedCount} | üstToplam={FormatNumber(snapshot.TroopCount)} | tanı={codes}"),
                _sessionId);

            LogRosterDetailLinesToDebug(rosterResult);

            if (rosterResult.WarningSignature != null)
            {
                _lastRosterWarningSignature = rosterResult.WarningSignature;
                _logger.Warn(
                    FormattableString.Invariant(
                        $"V2 roster tam yakalanamadı (durum={statusName}, tür={roster.Entries.Count}, yakalanan={roster.CapturedTotalCount}/{FormatNumber(snapshot.TroopCount)}, tanı={codes}). Aynı durumdaki sonraki örnekler yalnızca özel loga DEBUG olarak yazılacak."),
                    _sessionId);
            }
            else
            {
                _lastRosterWarningSignature = null;
            }
        }

        private void LogPeriodicRosterCaptureState(CampaignSnapshot snapshot, PartyRosterCollectionResult rosterResult)
        {
            if (_logger == null || rosterResult == null || rosterResult.Roster == null)
            {
                return;
            }

            var roster = rosterResult.Roster;
            if (rosterResult.WarningSignature != null)
            {
                var statusName = PartyRosterCaptureStatuses.ToWireString(roster.CaptureStatus);
                var codes = roster.DiagnosticCodes.Count > 0 ? string.Join(",", roster.DiagnosticCodes) : "-";

                if (!string.Equals(_lastRosterWarningSignature, rosterResult.WarningSignature, StringComparison.Ordinal))
                {
                    _lastRosterWarningSignature = rosterResult.WarningSignature;
                    _logger.Warn(
                        FormattableString.Invariant(
                            $"V2 roster yakalama uyarısı (durum={statusName}, tür={roster.Entries.Count}, yakalanan={roster.CapturedTotalCount}/{FormatNumber(snapshot.TroopCount)}, tanı={codes}). Aynı durumdaki sonraki örnekler yalnızca özel loga DEBUG olarak yazılacak."),
                        _sessionId);
                    LogRosterDetailLinesToDebug(rosterResult);
                }
                else
                {
                    _logger.Debug(
                        FormattableString.Invariant(
                            $"V2 roster uyarısı devam ediyor (durum={statusName}, tür={roster.Entries.Count}, yakalanan={roster.CapturedTotalCount}/{FormatNumber(snapshot.TroopCount)}, tanı={codes})."),
                        _sessionId);
                }
            }
            else if (_lastRosterWarningSignature != null)
            {
                _lastRosterWarningSignature = null;
                _logger.Info(
                    FormattableString.Invariant(
                        $"V2 roster yakalama normale döndü (Complete, tür={roster.Entries.Count}, yakalanan={roster.CapturedTotalCount}, yaralı={roster.CapturedWoundedCount})."),
                    _sessionId);
            }
        }

        private void LogRosterDetailLinesToDebug(PartyRosterCollectionResult rosterResult)
        {
            if (_logger == null || rosterResult == null || rosterResult.DetailLogs == null)
            {
                return;
            }

            for (var i = 0; i < rosterResult.DetailLogs.Count; i++)
            {
                _logger.Debug("Roster detail: " + rosterResult.DetailLogs[i], _sessionId);
            }
        }

        private void LogInitialPrisonerCaptureState(PrisonerRosterCollectionResult prisonerResult)
        {
            if (_logger == null || prisonerResult == null || prisonerResult.PrisonerRoster == null)
            {
                return;
            }

            var prisoners = prisonerResult.PrisonerRoster;
            var statusName = PrisonerRosterCaptureStatuses.ToWireString(prisoners.CaptureStatus);
            var codes = prisoners.DiagnosticCodes.Count > 0 ? string.Join(",", prisoners.DiagnosticCodes) : "-";

            _logger.Debug(
                FormattableString.Invariant(
                    $"V3 prisoner roster captured | status={statusName} | types={prisoners.Entries.Count} | total={prisoners.CapturedTotalCount} | diagnostics={codes}"),
                _sessionId);

            LogPrisonerDetailLinesToDebug(prisonerResult);

            if (prisonerResult.WarningSignature != null)
            {
                _lastPrisonerWarningSignature = prisonerResult.WarningSignature;
                _logger.Warn(
                    FormattableString.Invariant(
                        $"V3 prisoner roster capture incomplete (status={statusName}, types={prisoners.Entries.Count}, total={prisoners.CapturedTotalCount}, diagnostics={codes}). Subsequent identical warnings will be logged to DEBUG only."),
                    _sessionId);
            }
            else
            {
                _lastPrisonerWarningSignature = null;
            }
        }

        private void LogPeriodicPrisonerCaptureState(PrisonerRosterCollectionResult prisonerResult)
        {
            if (_logger == null || prisonerResult == null || prisonerResult.PrisonerRoster == null)
            {
                return;
            }

            var prisoners = prisonerResult.PrisonerRoster;
            if (prisonerResult.WarningSignature != null)
            {
                var statusName = PrisonerRosterCaptureStatuses.ToWireString(prisoners.CaptureStatus);
                var codes = prisoners.DiagnosticCodes.Count > 0 ? string.Join(",", prisoners.DiagnosticCodes) : "-";

                if (!string.Equals(_lastPrisonerWarningSignature, prisonerResult.WarningSignature, StringComparison.Ordinal))
                {
                    _lastPrisonerWarningSignature = prisonerResult.WarningSignature;
                    _logger.Warn(
                        FormattableString.Invariant(
                            $"V3 prisoner roster warning (status={statusName}, types={prisoners.Entries.Count}, total={prisoners.CapturedTotalCount}, diagnostics={codes}). Subsequent identical warnings will be logged to DEBUG only."),
                        _sessionId);
                    LogPrisonerDetailLinesToDebug(prisonerResult);
                }
                else
                {
                    _logger.Debug(
                        FormattableString.Invariant(
                            $"V3 prisoner roster warning continues (status={statusName}, types={prisoners.Entries.Count}, total={prisoners.CapturedTotalCount}, diagnostics={codes})."),
                        _sessionId);
                }
            }
            else if (_lastPrisonerWarningSignature != null)
            {
                _lastPrisonerWarningSignature = null;
                _logger.Info(
                    FormattableString.Invariant(
                        $"V3 prisoner roster capture recovered (Complete, types={prisoners.Entries.Count}, total={prisoners.CapturedTotalCount})."),
                    _sessionId);
            }
        }

        private void LogPrisonerDetailLinesToDebug(PrisonerRosterCollectionResult prisonerResult)
        {
            if (_logger == null || prisonerResult == null || prisonerResult.DetailLogs == null)
            {
                return;
            }

            for (var i = 0; i < prisonerResult.DetailLogs.Count; i++)
            {
                _logger.Debug("Prisoner roster detail: " + prisonerResult.DetailLogs[i], _sessionId);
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
                    var name = FormatTextObject(character?.Name);
                    var stringId = string.IsNullOrWhiteSpace(character?.StringId) ? "-" : character.StringId;
                    var heroCulture = isHero && character.HeroObject?.Culture != null
                        ? (string.IsNullOrWhiteSpace(character.HeroObject.Culture.StringId) ? "-" : character.HeroObject.Culture.StringId)
                        : "-";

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
                        $"[{i}] Ad={name}, Id={stringId}, IsHero={isHero}, HeroCulture={heroCulture}, IsPlayer={isPlayer}, Number={element.Number}, Wounded={element.WoundedNumber}"));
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

        private static string FormatTextObject(TextObject name) =>
            FormatForLog(name?.ToString());

        private static string FormatForLog(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? "mevcut değil"
                : value.Replace('\r', ' ').Replace('\n', ' ').Replace('|', '/');
        }

        private static string FormatNumber(int? value) =>
            value?.ToString(CultureInfo.InvariantCulture) ?? "mevcut değil";
    }
}
