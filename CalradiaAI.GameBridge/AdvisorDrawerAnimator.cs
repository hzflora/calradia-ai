using System;

namespace CalradiaAI.GameBridge
{
    public enum AdvisorDrawerPhase
    {
        Closed = 0,
        Opening = 1,
        Open = 2,
        Closing = 3
    }

    public enum DrawerTransitionCommand
    {
        None = 0,
        AttachAndStartOpen = 1,
        ReverseToOpen = 2,
        StartClose = 3
    }

    public struct DrawerAnimationFrame
    {
        public AdvisorDrawerPhase Phase;
        public float LinearProgress;
        public float EasedProgress;
        public float SlideOffsetX;
        public float ContentAlpha;
        public float BackdropAlpha;
        public bool IsInteractive;
        public bool ShouldDetachLayerNow;
    }

    public struct DrawerDimensions
    {
        public float Width;
        public float Height;
        public float TimelineHeight;
        public float SlideTravelDistance;
    }

    /// <summary>
    /// Pure, TaleWorlds-free update-driven animation and lifecycle state machine for the
    /// right-side CalradiaAI advisor drawer popup.
    ///
    /// Guarantees:
    /// - Smooth slide-in from right edge + fade-in (~220 ms cubic ease-out).
    /// - Corresponding slide-out + fade-out (~220 ms cubic ease-in).
    /// - ScreenLayer detachment happens ONLY after Closing completes (progress == 0).
    /// - Reopening during Closing reverses cleanly in-place without duplicating or detaching layers.
    /// - Repeated open/close inputs never create overlapping transitions.
    /// </summary>
    public sealed class AdvisorDrawerAnimator
    {
        public const float DefaultAnimationDurationSeconds = 0.22f;
        public const float MaxFrameDeltaSeconds = 0.05f;
        public const float InteractiveOpenThreshold = 0.45f;
        public const float MaxBackdropAlpha = 0.24f;

        public const float DefaultDrawerWidth = 560f;
        public const float DefaultDrawerHeight = 800f;
        public const float MinDrawerWidth = 460f;
        public const float MaxDrawerWidth = 600f;
        public const float MinDrawerHeight = 620f;
        public const float MaxDrawerHeight = 860f;
        public const float NonTimelineVerticalChromeHeight = 310f;
        public const float PrivacyDisclosureExpandedExtraHeight = 90f;
        public const float VoiceConfirmationBannerExtraHeight = 68f;

        private readonly float _durationSeconds;
        private AdvisorDrawerPhase _phase;
        private float _linearProgress;
        private bool _isLayerAttached;

        public AdvisorDrawerPhase Phase => _phase;
        public float LinearProgress => _linearProgress;
        public bool IsLayerAttached => _isLayerAttached;
        public bool IsOpenOrOpening => _phase == AdvisorDrawerPhase.Open || _phase == AdvisorDrawerPhase.Opening;
        public bool IsVisibleOrAnimating => _phase != AdvisorDrawerPhase.Closed;
        public bool IsInteractive => _phase == AdvisorDrawerPhase.Open ||
                                     (_phase == AdvisorDrawerPhase.Opening && _linearProgress >= InteractiveOpenThreshold);
        public float DurationSeconds => _durationSeconds;

        public AdvisorDrawerAnimator(float durationSeconds = DefaultAnimationDurationSeconds)
        {
            _durationSeconds = durationSeconds > 0.05f ? durationSeconds : DefaultAnimationDurationSeconds;
            _phase = AdvisorDrawerPhase.Closed;
            _linearProgress = 0f;
            _isLayerAttached = false;
        }

        public DrawerTransitionCommand RequestOpen()
        {
            switch (_phase)
            {
                case AdvisorDrawerPhase.Closed:
                    _phase = AdvisorDrawerPhase.Opening;
                    _linearProgress = 0f;
                    _isLayerAttached = true;
                    return DrawerTransitionCommand.AttachAndStartOpen;

                case AdvisorDrawerPhase.Closing:
                    // Smoothly reverse direction in-place on the existing attached layer!
                    _phase = AdvisorDrawerPhase.Opening;
                    _isLayerAttached = true;
                    return DrawerTransitionCommand.ReverseToOpen;

                case AdvisorDrawerPhase.Opening:
                case AdvisorDrawerPhase.Open:
                default:
                    return DrawerTransitionCommand.None;
            }
        }

        public DrawerTransitionCommand RequestClose()
        {
            switch (_phase)
            {
                case AdvisorDrawerPhase.Open:
                case AdvisorDrawerPhase.Opening:
                    _phase = AdvisorDrawerPhase.Closing;
                    return DrawerTransitionCommand.StartClose;

                case AdvisorDrawerPhase.Closing:
                case AdvisorDrawerPhase.Closed:
                default:
                    return DrawerTransitionCommand.None;
            }
        }

        public DrawerTransitionCommand RequestToggle()
        {
            return (_phase == AdvisorDrawerPhase.Closed || _phase == AdvisorDrawerPhase.Closing)
                ? RequestOpen()
                : RequestClose();
        }

        public void ForceCloseImmediate()
        {
            _phase = AdvisorDrawerPhase.Closed;
            _linearProgress = 0f;
            _isLayerAttached = false;
        }

        public DrawerAnimationFrame Step(float deltaTimeSeconds, float slideTravelDistance = DefaultDrawerWidth + 40f)
        {
            var dt = float.IsNaN(deltaTimeSeconds) || float.IsInfinity(deltaTimeSeconds) || deltaTimeSeconds < 0f
                ? 0f
                : Math.Min(deltaTimeSeconds, MaxFrameDeltaSeconds);

            var stepDelta = dt / _durationSeconds;
            var shouldDetachNow = false;

            if (_phase == AdvisorDrawerPhase.Opening)
            {
                _linearProgress = Math.Min(1f, _linearProgress + stepDelta);
                if (_linearProgress >= 1f)
                {
                    _linearProgress = 1f;
                    _phase = AdvisorDrawerPhase.Open;
                }
            }
            else if (_phase == AdvisorDrawerPhase.Closing)
            {
                _linearProgress = Math.Max(0f, _linearProgress - stepDelta);
                if (_linearProgress <= 0f)
                {
                    _linearProgress = 0f;
                    _phase = AdvisorDrawerPhase.Closed;
                    _isLayerAttached = false;
                    shouldDetachNow = true;
                }
            }

            return BuildFrame(slideTravelDistance, shouldDetachNow);
        }

        public DrawerAnimationFrame EvaluateCurrentFrame(float slideTravelDistance = DefaultDrawerWidth + 40f)
        {
            return BuildFrame(slideTravelDistance, shouldDetachNow: false);
        }

        public static DrawerDimensions ComputeResponsiveDimensions(
            float virtualViewportWidth,
            float virtualViewportHeight,
            bool isPrivacyDisclosureExpanded = false,
            bool hasPendingVoiceConfirmation = false)
        {
            var vw = virtualViewportWidth > 320f ? virtualViewportWidth : 1920f;
            var vh = virtualViewportHeight > 240f ? virtualViewportHeight : 1080f;

            // Target 36% of viewport width clamped to [460, 600] logical pixels (~30-40% on desktop screens).
            var width = Clamp(vw * 0.36f, MinDrawerWidth, MaxDrawerWidth);
            // Guarantee at least ~55% of viewport remains visible on narrow resolutions.
            width = Math.Min(width, vw * 0.48f);

            // Target 78% of viewport height clamped to [620, 860] logical pixels with clean top/bottom breathing room.
            var height = Clamp(vh * 0.78f, MinDrawerHeight, MaxDrawerHeight);
            height = Math.Min(height, Math.Max(480f, vh - 80f));

            var chrome = NonTimelineVerticalChromeHeight +
                         (isPrivacyDisclosureExpanded ? PrivacyDisclosureExpandedExtraHeight : 0f) +
                         (hasPendingVoiceConfirmation ? VoiceConfirmationBannerExtraHeight : 0f);
            var timelineHeight = Math.Max(200f, height - chrome);

            return new DrawerDimensions
            {
                Width = (float)Math.Round(width),
                Height = (float)Math.Round(height),
                TimelineHeight = (float)Math.Round(timelineHeight),
                SlideTravelDistance = (float)Math.Round(width + 42f)
            };
        }

        private DrawerAnimationFrame BuildFrame(float slideTravelDistance, bool shouldDetachNow)
        {
            var t = Clamp(_linearProgress, 0f, 1f);
            float eased;
            if (_phase == AdvisorDrawerPhase.Closing)
            {
                // Cubic ease-in on close so the drawer glides smoothly out to the right.
                eased = t * t * t;
            }
            else
            {
                // Cubic ease-out on open for crisp, natural deceleration.
                var inv = 1f - t;
                eased = 1f - (inv * inv * inv);
            }

            if (_phase == AdvisorDrawerPhase.Closed)
            {
                eased = 0f;
            }
            else if (_phase == AdvisorDrawerPhase.Open)
            {
                eased = 1f;
            }

            var travel = slideTravelDistance > 0f ? slideTravelDistance : DefaultDrawerWidth + 40f;
            return new DrawerAnimationFrame
            {
                Phase = _phase,
                LinearProgress = t,
                EasedProgress = eased,
                SlideOffsetX = (1f - eased) * travel,
                ContentAlpha = eased,
                BackdropAlpha = eased * MaxBackdropAlpha,
                IsInteractive = IsInteractive,
                ShouldDetachLayerNow = shouldDetachNow
            };
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
