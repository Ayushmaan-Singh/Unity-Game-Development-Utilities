using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;

namespace Astek.InputSystem
{
    public enum DragPhase : byte
    {
        None = 0, // default(struct): nothing has happened yet
        Start, // pointer pressed
        Running, // pointer moved (a drag update)
        End // pointer released
    }

    public readonly struct DragContext
    {
        public readonly DragPhase Phase;

        /// <summary>Current pointer position (screen pixels). On End: the last tracked position.</summary>
        public readonly Vector2 Position;

        /// <summary>Where the current press began.</summary>
        public readonly Vector2 StartPosition;

        public float DistanceFromStart => (Position - StartPosition).magnitude;

        public DragContext(DragPhase phase, Vector2 position, Vector2 startPosition)
        {
            Phase         = phase;
            Position      = position;
            StartPosition = startPosition;
        }
    }

    /// <summary>
    /// Simple drag composite. Use on a Value action:
    ///   started   -> pointer pressed   (Phase == Start)
    ///   performed -> pointer moved     (Phase == Running)
    ///   canceled  -> pointer released  (Phase == End)
    /// Magnitude is 1 while the pointer is down and 0 otherwise.
    /// </summary>
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    public class DragComposite : InputBindingComposite<DragContext>
    {
        [InputControl(layout = "Button")]
        public int Press;

        [InputControl(layout = "Vector2")]
        public int Position;

        [Tooltip("The pointer must move more than this many pixels from the last reported position to count as dragging.")]
        public float moveThresholdPx = 1f;

        private DragPhase _phase;
        private Vector2 _start;
        private Vector2 _anchor; // last position that was reported as a drag update
        private Vector2 _current; // latest raw position while pressed
        private bool _hasDragged = false;
        private DragContext _value;

#if UNITY_EDITOR
        static DragComposite() => Initialize();
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            // Fully qualified: inside namespace Astek.InputSystem the bare name "InputSystem"
            // resolves to our own namespace.
            UnityEngine.InputSystem.InputSystem.RegisterBindingComposite<DragComposite>("Drag");
        }

        // Derives the state from (pressed, position) relative to the stored state.
        // The same inputs always produce the same state, so it is safe to call from both
        // ReadValue and EvaluateMagnitude, and several times per event.
        private void Refresh(ref InputBindingCompositeContext context)
        {
            bool pressed = context.ReadValueAsButton(Press);

            if (!pressed)
            {
                // Only a pointer we were tracking can be released. Hover events stop here
                // without reading the position.
                if (_phase == DragPhase.Start || _phase == DragPhase.Running)
                {
                    _phase = DragPhase.End;
                    _value = new DragContext(DragPhase.End, _current, _start);
                }
                return;
            }

            Vector2 pos = context.ReadValue<Vector2, Vector2MagnitudeComparer>(Position);

            // New press
            if (_phase == DragPhase.None || _phase == DragPhase.End)
            {
                _phase = DragPhase.Start;
                _start = _anchor = _current = pos;
                _value = new DragContext(DragPhase.Start, pos, pos);
                return;
            }

            // Already tracking
            _current = pos;

            float t = Mathf.Max(moveThresholdPx, 0f);
            if ((pos - _anchor).sqrMagnitude <= t * t)
            {
                _hasDragged = false;
                return; // not enough movement since the last reported position
            }
            _anchor     = pos;
            _phase      = DragPhase.Running;
            _value      = new DragContext(DragPhase.Running, pos, _start);
            _hasDragged = true;
        }

        public override DragContext ReadValue(ref InputBindingCompositeContext context)
        {
            Refresh(ref context);
            return _value;
        }

        public override float EvaluateMagnitude(ref InputBindingCompositeContext context)
        {
            Refresh(ref context);
            return _phase == DragPhase.Start || (_phase == DragPhase.Running && _hasDragged) ? 1f : 0f;
        }
    }
}