using System;

namespace CalradiaAI.GameBridge
{
    public enum PushToTalkAction
    {
        None = 0,
        StartRecording = 1,
        StopRecording = 2,
        Cancel = 3
    }

    /// <summary>
    /// Pure, TaleWorlds-free push-to-talk key state tracker for Bannerlord's main-thread tick loop.
    /// Guarantees:
    /// - Press-and-hold starts at most one recording session (ignores duplicate key-down repeats).
    /// - Releasing the key OR a missed key-up event (!isKeyDown) cleanly stops recording.
    /// - Hard maximum recording duration stops recording automatically and waits for key release
    ///   before permitting a new recording.
    /// - Forced cancel (ESC, overlay close, screen change, campaign end, module unload) resets state.
    /// </summary>
    public sealed class PushToTalkStateMachine
    {
        private DateTimeOffset _recordingStartedUtc;

        public int MaxRecordingSeconds { get; }
        public bool IsHoldingKey { get; private set; }
        public bool IsRecording { get; private set; }

        public PushToTalkStateMachine(int maxRecordingSeconds = AdvisorOverlayConfig.DefaultMaxRecordingSeconds)
        {
            MaxRecordingSeconds = maxRecordingSeconds < 1
                ? AdvisorOverlayConfig.DefaultMaxRecordingSeconds
                : maxRecordingSeconds;
        }

        public double GetRecordingElapsedSeconds(DateTimeOffset utcNow)
        {
            if (!IsRecording)
            {
                return 0.0;
            }

            var elapsed = (utcNow - _recordingStartedUtc).TotalSeconds;
            return elapsed < 0.0 ? 0.0 : elapsed;
        }

        public PushToTalkAction EvaluateTick(
            bool isKeyDown,
            bool isKeyPressed,
            bool isKeyReleased,
            bool modifiersMatch,
            bool allowStart,
            bool forceCancel,
            DateTimeOffset utcNow)
        {
            if (forceCancel)
            {
                var hadActive = IsRecording;
                IsRecording = false;
                IsHoldingKey = isKeyDown;
                return hadActive ? PushToTalkAction.Cancel : PushToTalkAction.None;
            }

            if (IsRecording)
            {
                var elapsed = (utcNow - _recordingStartedUtc).TotalSeconds;
                if (elapsed >= MaxRecordingSeconds)
                {
                    IsRecording = false;
                    // Keep IsHoldingKey true while the physical key remains held so holding past timeout
                    // never auto-restarts another recording until the user releases and presses again.
                    IsHoldingKey = isKeyDown;
                    return PushToTalkAction.StopRecording;
                }

                // Normal release OR missed key-up recovery (e.g., focus/window change).
                if (isKeyReleased || !isKeyDown)
                {
                    IsRecording = false;
                    IsHoldingKey = false;
                    return PushToTalkAction.StopRecording;
                }

                // Duplicate key-down / auto-repeat while already recording -> ignore safely.
                return PushToTalkAction.None;
            }

            if (IsHoldingKey)
            {
                if (!isKeyDown)
                {
                    IsHoldingKey = false;
                }

                return PushToTalkAction.None;
            }

            if (allowStart && modifiersMatch && (isKeyPressed || isKeyDown))
            {
                IsHoldingKey = true;
                IsRecording = true;
                _recordingStartedUtc = utcNow;
                return PushToTalkAction.StartRecording;
            }

            return PushToTalkAction.None;
        }

        public void NotifyRecordingRejectedOrEnded()
        {
            IsRecording = false;
        }

        /// <summary>
        /// Locks out push-to-talk recording until the physical key is fully released.
        /// Used when F8 was pressed during active Piper playback to stop speech rather than start recording,
        /// ensuring neither the current key-down nor its subsequent key-up triggers any recording lifecycle action.
        /// </summary>
        public void SuppressUntilKeyRelease()
        {
            IsRecording = false;
            IsHoldingKey = true;
        }

        public void Reset()
        {
            IsRecording = false;
            IsHoldingKey = false;
        }
    }
}
