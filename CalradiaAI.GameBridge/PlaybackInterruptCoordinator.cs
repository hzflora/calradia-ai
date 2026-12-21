using System;

namespace CalradiaAI.GameBridge
{
    public enum PlaybackInterruptAction
    {
        None = 0,
        InterruptViaF8 = 1,
        InterruptViaEsc = 2
    }

    /// <summary>
    /// Pure, TaleWorlds-free coordinator governing safe F8 and ESC interruption of active Piper TTS playback.
    /// Guarantees:
    /// - F8 while speaking stops playback immediately without initiating microphone recording.
    /// - ESC while speaking stops playback immediately and consumes ESC so Bannerlord's main menu does not open.
    /// - Repeated per-frame ticks while the key stays held or while stop-playback is in flight never emit duplicate stops.
    /// - When playback is inactive, returns None so normal Bannerlord ESC and F8 push-to-talk remain untouched.
    /// </summary>
    public sealed class PlaybackInterruptCoordinator
    {
        private string _interruptedSessionId = string.Empty;
        private bool _interruptInFlight;
        private bool _f8HeldAfterInterrupt;
        private bool _escHeldAfterInterrupt;

        public bool IsInterruptInFlight => _interruptInFlight;

        public PlaybackInterruptAction EvaluateTick(
            bool isSpeaking,
            string activeSessionId,
            bool f8Pressed,
            bool f8Down,
            bool escPressed,
            bool escDown)
        {
            var normalizedSession = activeSessionId ?? string.Empty;

            if (!f8Down)
            {
                _f8HeldAfterInterrupt = false;
            }

            if (!escDown)
            {
                _escHeldAfterInterrupt = false;
            }

            if (!isSpeaking)
            {
                _interruptInFlight = false;
                if (!string.IsNullOrEmpty(_interruptedSessionId) &&
                    !string.Equals(_interruptedSessionId, normalizedSession, StringComparison.Ordinal))
                {
                    _interruptedSessionId = string.Empty;
                }

                return PlaybackInterruptAction.None;
            }

            if (_interruptInFlight ||
                (!string.IsNullOrEmpty(normalizedSession) &&
                 string.Equals(_interruptedSessionId, normalizedSession, StringComparison.Ordinal)))
            {
                return PlaybackInterruptAction.None;
            }

            if (escPressed && !_escHeldAfterInterrupt)
            {
                _interruptInFlight = true;
                _interruptedSessionId = normalizedSession;
                _escHeldAfterInterrupt = escDown;
                return PlaybackInterruptAction.InterruptViaEsc;
            }

            if (f8Pressed && !_f8HeldAfterInterrupt)
            {
                _interruptInFlight = true;
                _interruptedSessionId = normalizedSession;
                _f8HeldAfterInterrupt = true;
                return PlaybackInterruptAction.InterruptViaF8;
            }

            return PlaybackInterruptAction.None;
        }

        public void NotifyStopCompleted()
        {
            _interruptInFlight = false;
        }

        public void Reset()
        {
            _interruptInFlight = false;
            _interruptedSessionId = string.Empty;
            _f8HeldAfterInterrupt = false;
            _escHeldAfterInterrupt = false;
        }
    }
}
