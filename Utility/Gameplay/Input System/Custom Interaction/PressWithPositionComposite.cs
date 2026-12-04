using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;

namespace Astek.InputSystem
{
    /// <summary>
    /// Pointer press state plus the position where the press began.
    /// default(PressPosition) means "no press has happened yet".
    /// </summary>
    public readonly struct PressPosition
    {
        public readonly bool IsPressed;

        /// <summary>Where the current press began. After release: where the last press began.</summary>
        public readonly Vector2 Position;

        public PressPosition(bool isPressed, Vector2 position)
        {
            IsPressed = isPressed;
            Position = position;
        }

        /// <summary>True (and the press position) only while the pointer is pressed.</summary>
        public bool TryGetValue(out Vector2 value)
        {
            value = Position;
            return IsPressed;
        }
    }

    /// <summary>
    /// One-shot press composite. Signals once per press, carrying the position where the press began.
    /// It cannot signal again until the pointer has been released and pressed again.
    ///
    /// Use on a Value action and listen to 'performed' (or 'started').
    /// Do NOT use 'canceled' as "released": the signal is a pulse, so 'canceled' fires on the
    /// first evaluation after the press (a move or the release), not at release.
    /// </summary>
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    public class PressWithPositionComposite : InputBindingComposite<PressPosition>
    {
        [InputControl(layout = "Button")]
        public int Press;

        [InputControl(layout = "Vector2")]
        public int Position;

        private Vector2 _pressPosition; // position captured when the press began
        private bool _isDown;           // the current press has been seen and captured
        private bool _pulsePending;     // the current press has not been reported yet

#if UNITY_EDITOR
        static PressWithPositionComposite() => Initialize();
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            // Registered name unchanged so existing bindings keep resolving.
            UnityEngine.InputSystem.InputSystem.RegisterBindingComposite<PressWithPositionComposite>("Press With Position");
        }

        // Idempotent bookkeeping, runs at the start of every ReadValue/EvaluateMagnitude.
        // Because it always runs, a release is always seen, which re-arms the composite.
        // The position is read once per press; the rest of the press costs one button read.
        private void Track(ref InputBindingCompositeContext context)
        {
            if (!context.ReadValueAsButton(Press))
            {
                _isDown = false;
                _pulsePending = false;
                return;
            }

            if (_isDown) return;

            _isDown = true;
            _pressPosition = context.ReadValue<Vector2, Vector2MagnitudeComparer>(Position);
            _pulsePending = true; // a new press that has not been reported yet
        }

        // Reading never consumes the pulse, so polling or callbacks cannot steal the signal.
        public override PressPosition ReadValue(ref InputBindingCompositeContext context)
        {
            Track(ref context);
            return new PressPosition(_isDown, _pressPosition);
        }

        // The only place the pulse is consumed: magnitude is 1 for the first evaluation of a
        // press and 0 afterwards, until the pointer is released and pressed again.
        public override float EvaluateMagnitude(ref InputBindingCompositeContext context)
        {
            Track(ref context);

            if (!_pulsePending)
                return 0f;

            _pulsePending = false;
            return 1f;
        }
    }
}