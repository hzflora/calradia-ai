using System;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaAI.GameBridge
{
    public sealed class GameBridgeSubModule : MBSubModuleBase
    {
        private GameBridgeLogger _logger;
        private EventHandler _processExitHandler;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _logger = GameBridgeLogger.Create(line => TaleWorlds.Library.Debug.Print(line));
                _processExitHandler = (_, __) => _logger?.Dispose();
                AppDomain.CurrentDomain.ProcessExit += _processExitHandler;

                // Preserve existing RGL diagnostic line verbatim.
                _logger.Info("GameBridge modülü yüklendi.", rglMessage: "[CalradiaAI.GameBridge] Modül yüklendi.");

                if (_logger.IsFileLoggingEnabled)
                {
                    _logger.Info(FormattableString.Invariant(
                        $"Logger başlatıldı. PID={_logger.ProcessId} | LogDosyası={_logger.LogFilePath}"));
                }
                else
                {
                    _logger.Warn(FormattableString.Invariant(
                        $"Logger yalnızca RGL modunda başlatıldı. PID={_logger.ProcessId}"));
                }
            }
            catch (Exception ex)
            {
                try
                {
                    TaleWorlds.Library.Debug.Print("[CalradiaAI.GameBridge] [ERROR] OnSubModuleLoad hatası: " + ex.Message);
                }
                catch
                {
                    // Never block game startup.
                }
            }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarter)
        {
            base.OnGameStart(game, gameStarter);

            try
            {
                if (game != null && game.GameType is Campaign campaign && gameStarter is CampaignGameStarter campaignStarter)
                {
                    var sessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
                    _logger?.Info(
                        FormattableString.Invariant($"Campaign oturumu algılandı. LoadingType={campaign.CampaignGameLoadingType}"),
                        sessionId);
                    campaignStarter.AddBehavior(new CampaignSnapshotBehavior(game, campaign, sessionId, _logger));
                }
                else
                {
                    var typeName = game?.GameType?.GetType().Name ?? "null";
                    _logger?.Debug("Campaign dışı oyun oturumu başlatıldı. GameType=" + typeName);
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("OnGameStart sırasında beklenmeyen hata oluştu.", ex);
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            try
            {
                if (_processExitHandler != null)
                {
                    AppDomain.CurrentDomain.ProcessExit -= _processExitHandler;
                    _processExitHandler = null;
                }

                _logger?.Info("GameBridge modülü kaldırılıyor.");
                _logger?.Dispose();
                _logger = null;
            }
            catch
            {
                // Shutdown must never throw.
            }

            base.OnSubModuleUnloaded();
        }
    }
}
