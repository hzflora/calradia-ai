using System;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Pure, TaleWorlds-free scroll coordinator for the native Bannerlord F10 conversation panel.
    /// Tracks whether the user is following the bottom of the chat or scrolled up reading history,
    /// prevents background updates from hijacking scroll position, and resets cleanly on clear.
    /// </summary>
    public sealed class ChatScrollCoordinator
    {
        public const float DefaultBottomStickThreshold = 48f;

        private readonly float _bottomStickThreshold;
        private int _lastObservedRevision;
        private bool _isNearBottom;
        private bool _pendingScrollToBottom;
        private bool _pendingResetToTop;
        private int _settleFramesRemaining;

        public bool IsNearBottom => _isNearBottom;
        public bool IsUserReadingHistory => !_isNearBottom;
        public bool HasPendingScrollToBottom => _pendingScrollToBottom;
        public bool HasPendingResetToTop => _pendingResetToTop;

        public ChatScrollCoordinator(float bottomStickThreshold = DefaultBottomStickThreshold)
        {
            _bottomStickThreshold = Math.Max(4f, bottomStickThreshold);
            _lastObservedRevision = -1;
            _isNearBottom = true;
        }

        /// <summary>
        /// Updates reading-position state from the live ScrollbarWidget values on Bannerlord's main thread.
        /// </summary>
        public void ObserveScrollState(float currentValue, float maxValue)
        {
            if (float.IsNaN(currentValue) || float.IsNaN(maxValue) || maxValue <= 1f)
            {
                _isNearBottom = true;
                return;
            }

            if (_pendingScrollToBottom || _settleFramesRemaining > 0)
            {
                // Do not mistakenly classify layout expansion during an active auto-scroll as user scroll-up.
                return;
            }

            var distanceFromBottom = maxValue - currentValue;
            _isNearBottom = distanceFromBottom <= _bottomStickThreshold;
        }

        /// <summary>
        /// Notifies the coordinator that the conversation timeline changed.
        /// Only schedules auto-scroll if the user was already near the bottom or explicitly forced
        /// (e.g., submitting a new message or first opening the panel).
        /// </summary>
        public void NotifyContentChanged(int revision, bool forceFollowBottom = false)
        {
            if (!forceFollowBottom && revision == _lastObservedRevision)
            {
                return;
            }

            _lastObservedRevision = revision;
            _pendingResetToTop = false;

            if (forceFollowBottom || _isNearBottom)
            {
                _pendingScrollToBottom = true;
                _isNearBottom = true;
                // Wait 1 layout frame so Gauntlet recalculates new inner-panel height/MaxValue before scrolling.
                _settleFramesRemaining = 2;
            }
        }

        public void ResetForClear()
        {
            _pendingScrollToBottom = false;
            _pendingResetToTop = true;
            _isNearBottom = true;
            _settleFramesRemaining = 0;
        }

        /// <summary>
        /// Consumes any pending scroll command for the current main-thread UI tick.
        /// </summary>
        public bool TryConsumeScrollTarget(float currentMaxValue, out float targetValue)
        {
            if (_pendingResetToTop)
            {
                _pendingResetToTop = false;
                targetValue = 0f;
                return true;
            }

            if (!_pendingScrollToBottom)
            {
                targetValue = 0f;
                return false;
            }

            var safeMax = float.IsNaN(currentMaxValue) || currentMaxValue < 0f ? 0f : currentMaxValue;
            if (_settleFramesRemaining > 0)
            {
                _settleFramesRemaining--;
                if (_settleFramesRemaining > 0)
                {
                    targetValue = safeMax;
                    return true;
                }
            }

            _pendingScrollToBottom = false;
            targetValue = safeMax;
            return true;
        }
    }
}
