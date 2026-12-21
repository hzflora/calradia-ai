using System;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Lightweight, native Bannerlord <see cref="ScreenLayer"/> attached to TopScreen ONLY while
    /// CalradiaAI Piper TTS playback is active and the F10 overlay is closed.
    ///
    /// Leaves all gameplay mouse/WASD controls completely untouched while listening; when ESC is
    /// pressed during active speech, intercepts and consumes ESC in <see cref="EarlyProcessEvents"/>
    /// (marking keyboard input used for that single frame and clearing the native key buffer) so
    /// Bannerlord's pause/main menu does NOT open. Detached immediately once speech finishes or stops.
    /// </summary>
    internal sealed class SpeechInterruptLayer : ScreenLayer
    {
        private const string LayerName = "CalradiaAISpeechInterrupt";
        private const int LayerLocalOrder = 4500;

        private readonly Func<bool> _isSpeakingProvider;
        private readonly Action _onEscapeIntercepted;

        public SpeechInterruptLayer(Func<bool> isSpeakingProvider, Action onEscapeIntercepted)
            : base(LayerName, LayerLocalOrder)
        {
            _isSpeakingProvider = isSpeakingProvider ?? throw new ArgumentNullException(nameof(isSpeakingProvider));
            _onEscapeIntercepted = onEscapeIntercepted ?? throw new ArgumentNullException(nameof(onEscapeIntercepted));

            // Strictly non-blocking for normal gameplay controls (WASD, camera, mouse clicks).
            IsFocusLayer = false;
            InputRestrictions.ResetInputRestrictions();
        }

        public override void EarlyProcessEvents(InputType handledInputs)
        {
            base.EarlyProcessEvents(handledInputs);

            if (!_isSpeakingProvider())
            {
                return;
            }

            if (Input.IsKeyPressed(InputKey.Escape) || TaleWorlds.InputSystem.Input.IsKeyPressed(InputKey.Escape))
            {
                // Consume keyboard input for this single frame before lower MapScreen/MissionScreen layers handle Escape.
                _usedInputs |= InputType.Key;
                TaleWorlds.InputSystem.Input.ClearKeys();
                _onEscapeIntercepted();
            }
        }
    }
}
