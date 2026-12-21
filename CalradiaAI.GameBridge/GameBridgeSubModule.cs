using System;
using System.Globalization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaAI.GameBridge
{
    public sealed class GameBridgeSubModule : MBSubModuleBase
    {
        private readonly ModuleLoadNotifier _loadNotifier = new ModuleLoadNotifier();
        private GameBridgeLogger _logger;
        private CompanionProcessManager _companionManager;
        private SnapshotPublisher _publisher;
        private AdvisorOverlayController _overlayController;
        private McmSettingsBridge _mcmBridge;
        private CampaignSnapshotBehavior _activeBehavior;
        private EventHandler _processExitHandler;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _logger = GameBridgeLogger.Create(line => Debug.Print(line));
                _processExitHandler = (_, __) => ShutdownResources();
                AppDomain.CurrentDomain.ProcessExit += _processExitHandler;

                // Preserve existing RGL diagnostic line verbatim.
                _logger.Info(
                    ModIdentity.DisplayName + " " + ModIdentity.VersionTag + " yüklendi.",
                    rglMessage: "[CalradiaAI.GameBridge] Modül yüklendi.");

                if (_logger.IsFileLoggingEnabled)
                {
                    _logger.Info(FormattableString.Invariant(
                        $"Logger başlatıldı. PID={_logger.ProcessId} | Sürüm={ModIdentity.VersionTag} | LogDosyası={_logger.LogFilePath}"));
                }
                else
                {
                    _logger.Warn(FormattableString.Invariant(
                        $"Logger yalnızca RGL modunda başlatıldı. PID={_logger.ProcessId} | Sürüm={ModIdentity.VersionTag}"));
                }

                InitializeCompanionManager();
                InitializePublisher();
                InitializeOverlayController();
            }
            catch (Exception ex)
            {
                try
                {
                    Debug.Print("[CalradiaAI.GameBridge] [ERROR] OnSubModuleLoad hatası: " + ex.Message);
                }
                catch
                {
                    // Never block game startup.
                }
            }
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();

            try
            {
                // Standard Bannerlord lifecycle hook where lower-left InformationManager messages are visible.
                ShowModuleLoadedNotificationOnce();
                TryRegisterOptionalMcmSettings();
                _overlayController?.SyncInitialTechnicalConfigToCompanion();
            }
            catch (Exception ex)
            {
                _logger?.Debug("OnBeforeInitialModuleScreenSetAsRoot sırasında isteğe bağlı adım atlandı: " + ex.Message);
            }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarter)
        {
            base.OnGameStart(game, gameStarter);

            try
            {
                // Fallback for direct-continue / direct-load launches that may bypass the initial main menu screen.
                ShowModuleLoadedNotificationOnce();
                TryRegisterOptionalMcmSettings();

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
                overlay.OnMainThreadTick(hasActiveCampaign: behavior != null, deltaTimeSeconds: dt);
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

        private void ShowModuleLoadedNotificationOnce()
        {
            _loadNotifier.TryNotifyOnce(
                message => InformationManager.DisplayMessage(
                    new InformationMessage(message, new Color(0.88f, 0.76f, 0.45f, 1.0f))),
                debug => _logger?.Debug(debug));
        }

        private void TryRegisterOptionalMcmSettings()
        {
            if (_mcmBridge != null || _overlayController == null)
            {
                return;
            }

            var bridge = new McmSettingsBridge(
                getConfig: () => _overlayController.CurrentConfig,
                applyConfig: (cfg, resetPaths) => _overlayController.ApplyUpdatedConfig(cfg, resetPaths),
                onTestMic: () => _overlayController.TriggerMicrophoneTestFromExternalUi(),
                onRefreshDependencies: () => _overlayController.TriggerDependencyRefreshFromExternalUi(),
                getAvailableMicrophones: () => _overlayController.GetCachedMicrophoneNames(),
                logger: _logger);

            if (bridge.TryRegister())
            {
                _mcmBridge = bridge;
            }
        }

        private void InitializeCompanionManager()
        {
            if (_companionManager != null)
            {
                return;
            }

            try
            {
                _companionManager = new CompanionProcessManager(logger: _logger);
                _companionManager.StartBackgroundEnsure();
            }
            catch (Exception ex)
            {
                _logger?.Error("Arka plan companion yöneticisi başlatılamadı.", ex);
            }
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
                _overlayController = new AdvisorOverlayController(
                    uiConfig,
                    new CompanionAdvisorClient(),
                    _logger,
                    onRequestImmediateSnapshotRefresh: () => _activeBehavior?.RequestImmediateRefresh(),
                    companionManager: _companionManager);
                _logger?.Info(
                    "Yerel oyun içi danışman arayüzü hazırlandı. Panel=" + uiConfig.FormatShortcutLabel() +
                    " | Bas-Konuş=" + uiConfig.FormatPushToTalkShortcutLabel());
            }
            catch (Exception ex)
            {
                _logger?.Error("Oyun içi danışman arayüzü başlatılamadı; telemetri akışı devam ediyor.", ex);
            }
        }

        private void ShutdownResources()
        {
            var mcm = _mcmBridge;
            _mcmBridge = null;
            if (mcm != null)
            {
                try { mcm.Dispose(); } catch { }
            }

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

            var companion = _companionManager;
            _companionManager = null;
            if (companion != null)
            {
                try { companion.Dispose(); } catch { }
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
