using System;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Canonical product identity and release version metadata for the CalradiaAI Bannerlord module.
    /// Technical ModuleId and DLL load name remain stable for existing installations.
    /// </summary>
    public static class ModIdentity
    {
        public const string DisplayName = "CalradiaAI — Sefer Danışmanı";
        public const string ModuleId = "CalradiaAI.GameBridge";
        public const string Version = "0.5.1.0";
        public const string VersionTag = "v" + Version;
        public const string LoadedNotificationTr = "CalradiaAI " + VersionTag + " — Sefer Danışmanı yüklendi.";
    }

    /// <summary>
    /// Ensures the Bannerlord-native lower-left module-loaded notification is emitted
    /// at most once per game launch and never throws if the notification UI is unavailable.
    /// </summary>
    public sealed class ModuleLoadNotifier
    {
        private readonly object _gate = new object();
        private bool _notified;

        public bool HasNotified
        {
            get
            {
                lock (_gate)
                {
                    return _notified;
                }
            }
        }

        public bool TryNotifyOnce(Action<string> displaySink, Action<string> logDebug = null)
        {
            if (displaySink == null)
            {
                return false;
            }

            lock (_gate)
            {
                if (_notified)
                {
                    return false;
                }

                _notified = true;
            }

            try
            {
                displaySink(ModIdentity.LoadedNotificationTr);
                if (logDebug != null)
                {
                    logDebug("Oyun içi modül yükleme bildirimi gösterildi: " + ModIdentity.LoadedNotificationTr);
                }

                return true;
            }
            catch (Exception ex)
            {
                if (logDebug != null)
                {
                    logDebug("Oyun içi modül yükleme bildirimi gösterilemedi: " + ex.Message);
                }

                return false;
            }
        }
    }
}
