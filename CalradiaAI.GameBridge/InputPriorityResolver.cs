namespace CalradiaAI.GameBridge
{
    public enum EscapePriorityAction
    {
        None = 0,
        StopPiperPlaybackAndConsume = 1,
        CloseSettingsAndConsume = 2,
        CloseAdvisorAnimatedAndConsume = 3,
        CancelActiveRecordingAndConsume = 4,
        PassThroughToGame = 5
    }

    public enum F8PriorityAction
    {
        None = 0,
        StopPiperPlaybackSuppressPtt = 1,
        DelegateToPushToTalk = 2
    }

    public enum TogglePriorityAction
    {
        None = 0,
        OpenOrReverseAdvisor = 1,
        CloseAdvisorAnimated = 2
    }

    /// <summary>
    /// Deterministic, TaleWorlds-free input priority resolver for CalradiaAI's native in-game UX.
    ///
    /// Enforces strict priority order:
    /// - ESC: (1) Active Piper speech -> stop &amp; consume, (2) Settings open -> close settings &amp; consume,
    ///   (3) Advisor drawer open/opening -> close with exit animation &amp; consume, (4) Active PTT recording -> cancel,
    ///   (5) Otherwise pass through to Bannerlord normally.
    /// - F8: (1) Active Piper speech -> stop audio &amp; suppress PTT until key release (never start recording),
    ///   (2) Idle -> delegate to normal PTT state machine.
    /// - F10 &amp; Floating Button: Always toggle the single advisor popup cleanly without creating duplicates.
    /// </summary>
    public static class InputPriorityResolver
    {
        public static EscapePriorityAction ResolveEscape(
            bool escapePressed,
            bool isPiperSpeaking,
            bool isSettingsOpen,
            AdvisorDrawerPhase drawerPhase,
            bool isRecording)
        {
            if (!escapePressed)
            {
                return EscapePriorityAction.None;
            }

            // Priority 1: Active Piper TTS playback always stops first and consumes ESC (never opens game menu).
            if (isPiperSpeaking)
            {
                return EscapePriorityAction.StopPiperPlaybackAndConsume;
            }

            // Priority 2: Dedicated Settings modal closes cleanly before the advisor drawer.
            if (isSettingsOpen)
            {
                return EscapePriorityAction.CloseSettingsAndConsume;
            }

            // Priority 3: Open or opening advisor popup triggers exit animation and consumes ESC.
            if (drawerPhase == AdvisorDrawerPhase.Open || drawerPhase == AdvisorDrawerPhase.Opening)
            {
                return EscapePriorityAction.CloseAdvisorAnimatedAndConsume;
            }

            // Priority 4: Active microphone recording cancels cleanly when ESC is pressed.
            if (isRecording)
            {
                return EscapePriorityAction.CancelActiveRecordingAndConsume;
            }

            // Priority 5: Normal Bannerlord ESC behavior preserved completely.
            return EscapePriorityAction.PassThroughToGame;
        }

        public static F8PriorityAction ResolveF8(bool f8Pressed, bool isPiperSpeaking)
        {
            if (isPiperSpeaking)
            {
                return f8Pressed
                    ? F8PriorityAction.StopPiperPlaybackSuppressPtt
                    : F8PriorityAction.None;
            }

            return F8PriorityAction.DelegateToPushToTalk;
        }

        public static TogglePriorityAction ResolveShortcutToggle(
            bool togglePressed,
            bool isSettingsOpen,
            AdvisorDrawerPhase drawerPhase,
            bool isOtherNonAdvisorInputFocused)
        {
            if (!togglePressed || isSettingsOpen)
            {
                return TogglePriorityAction.None;
            }

            if (drawerPhase == AdvisorDrawerPhase.Closed && isOtherNonAdvisorInputFocused)
            {
                return TogglePriorityAction.None;
            }

            return (drawerPhase == AdvisorDrawerPhase.Closed || drawerPhase == AdvisorDrawerPhase.Closing)
                ? TogglePriorityAction.OpenOrReverseAdvisor
                : TogglePriorityAction.CloseAdvisorAnimated;
        }

        public static TogglePriorityAction ResolveFloatingButtonClick(
            bool isSettingsOpen,
            AdvisorDrawerPhase drawerPhase)
        {
            if (isSettingsOpen)
            {
                return TogglePriorityAction.None;
            }

            return (drawerPhase == AdvisorDrawerPhase.Closed || drawerPhase == AdvisorDrawerPhase.Closing)
                ? TogglePriorityAction.OpenOrReverseAdvisor
                : TogglePriorityAction.CloseAdvisorAnimated;
        }

        public static bool ShouldShowFloatingButton(
            bool hasActiveCampaign,
            bool isInMission,
            bool isSettingsOpen,
            bool hasTopScreen)
        {
            return hasActiveCampaign && !isInMission && !isSettingsOpen && hasTopScreen;
        }
    }
}
