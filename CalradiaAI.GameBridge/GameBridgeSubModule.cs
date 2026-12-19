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
        private SnapshotPublisher _publisher;
        private AdvisorOverlayController _overlayController;
        private CampaignSnapshotBehavior _activeBehavior;
        private EventHandler _processExitHandler;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _logger = GameBridgeLogger.Create(line => TaleWorlds.Library.Debug.Print(line));
                _processExitHandler = (_, __) => ShutdownResources();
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

                InitializePublisher();
                InitializeOverlayController();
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
                // Guarantee only one active snapshot behavior exists at any time.
                _activeBehavior?.Deactivate();
                _activeBehavior = null;

                if (game != null && game.GameType is Campaign campaign && gameStarter is CampaignGameStarter campaignStarter)
                {
                    var sessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
                    _logger?.Info(
                        FormattableString.Invariant($"Campaign oturumu algılandı. LoadingType={campaign.CampaignGameLoadingType}"),
                        sessionId);

                    var behavior = new CampaignSnapshotBehavior(game, campaign, sessionId, _logger, _publisher);
                    _activeBehavior = behavior;
                    campaignStarter.AddBehavior(behavior);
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

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);

            var behavior = _activeBehavior;
            if (behavior != null)
            {
                behavior.OnMainThreadTick();
            }

            var overlay = _overlayController;
            if (overlay != null)
            {
                overlay.OnMainThreadTick(hasActiveCampaign: behavior != null);
            }
        }

        public override void OnGameEnd(Game game)
        {
            try
            {
                var behavior = _activeBehavior;
                if (behavior != null && behavior.MatchesGame(game))
                {
                    _overlayController?.OnCampaignEnded();
                    behavior.OnSessionEnded();
                    _activeBehavior = null;
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("OnGameEnd sırasında beklenmeyen hata oluştu.", ex);
            }

            base.OnGameEnd(game);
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

                // Only deactivate the active behavior on module unload (no racy disconnected HTTP enqueue;
                // Web backend transitions to stale after 10s). Normal menu returns still emit mainMenu in OnGameEnd.
                _activeBehavior?.OnModuleUnloading();
                _activeBehavior = null;

                _logger?.Info("GameBridge modülü kaldırılıyor.");
                ShutdownResources();
            }
            catch
            {
                // Shutdown must never throw.
            }

            base.OnSubModuleUnloaded();
        }

        private void InitializePublisher()
        {
            if (_publisher != null)
            {
                return;
            }

            try
            {
                var transport = new LoopbackHttpSnapshotTransport();
                _publisher = new SnapshotPublisher(transport, _logger);
            }
            catch (Exception ex)
            {
                _logger?.Error("Snapshot publisher başlatılamadı; yalnızca loglama modunda devam ediliyor.", ex);
            }
        }

        private void InitializeOverlayController()
        {
            if (_overlayController != null)
            {
                return;
            }

            try
            {
                var uiConfig = AdvisorOverlayConfig.LoadOrDefault(logger: _logger);
                _overlayController = new AdvisorOverlayController(uiConfig, new CompanionAdvisorClient(), _logger);
                _logger?.Info("Yerel oyun içi danışman arayüzü hazırlandı. Kısayol=" + uiConfig.FormatShortcutLabel());
            }
            catch (Exception ex)
            {
                _logger?.Error("Oyun içi danışman arayüzü başlatılamadı; telemetri akışı devam ediyor.", ex);
            }
        }

        private void ShutdownResources()
        {
            var overlay = _overlayController;
            _overlayController = null;
            if (overlay != null)
            {
                try { overlay.Dispose(); } catch { }
            }

            var publisher = _publisher;
            _publisher = null;
            if (publisher != null)
            {
                try { publisher.Dispose(); } catch { }
            }

            var logger = _logger;
            _logger = null;
            if (logger != null)
            {
                try { logger.Dispose(); } catch { }
            }
        }
    }
}
