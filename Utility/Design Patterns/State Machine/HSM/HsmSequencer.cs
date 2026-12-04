using System;

namespace Astek.StateMachine.HSM
{
    public enum SequenceMode : byte
    {
        Sequential,
        Parallel
    }

    public enum SequencePhase : byte
    {
        Idle,
        Deactivating,
        Activating
    }

    /// <summary>
    /// Optional module (Hsm.UseSequencer / Hsm.RemoveSequencer). Wraps every transition in:
    ///   1. DEACTIVATE  activities of states being exited (bottom-up, old branch still fully active)
    ///   2. COMMIT      OnExit / OnEnter hooks, instantaneous
    ///   3. ACTIVATE    activities of states being entered (top-down, new branch already entered)
    /// While a phase runs the machine neither polls nor updates. Requests arriving meanwhile are coalesced
    /// (last wins) and start when the transition completes. No activities => transition is instant, same frame.
    /// Zero allocation after warm-up.
    /// </summary>
    public class HsmSequencer
    {
        private readonly Hsm _hsm;
        private HActivity[] _steps = new HActivity[8];
        private int _n, _i, _common;
        private bool _begun, _parallel, _hasQueued, _qReenter;
        private HState _target, _qTarget;

        /// <summary>Applies from the next phase on.</summary>
        public SequenceMode Mode;
        public SequencePhase Phase { get; private set; }
        public bool IsBusy => Phase != SequencePhase.Idle;
        /// <summary>Destination of the transition while it is still deactivating, else null.</summary>
        public HState Target => Phase == SequencePhase.Deactivating ? _target : null;

        // -------------------------------------------------------- Build -------------------------------------------------------- //
        internal HsmSequencer(Hsm machine) { _hsm = machine; }

        // -------------------------------------------------------- Driven By HSM -------------------------------------------------------- //

        internal void Begin(HState to, bool reenter)
        {
            if (Phase != SequencePhase.Idle)
            {
                _qTarget   = to;
                _qReenter  = reenter;
                _hasQueued = true;
                return;
            }
            if (!_hsm.Plan(to, reenter, out int common)) return;

            _target = to;
            _common = common;
            _n      = 0;
            for (int d = _hsm.ActiveDepth - 1; d >= common; d--) Collect(_hsm.GetActive(d), ActivityMode.Active);

            if (_n == 0)
            {
                CommitAndActivate();
                return;
            }
            StartPhase(SequencePhase.Deactivating);
            if (Pump(0f)) CommitAndActivate();
        }

        internal void Step(float dt)
        {
            if (!Pump(dt)) return;
            if (Phase == SequencePhase.Deactivating) CommitAndActivate();
            else Finish();
        }

        /// <summary>Activate inactive activities on the active chain from depth 'from' down (initial entry / late attach).</summary>
        internal void BeginIn(int from)
        {
            _n = 0;
            for (int d = from; d < _hsm.ActiveDepth; d++) Collect(_hsm.GetActive(d), ActivityMode.Inactive);
            if (_n == 0)
            {
                Finish();
                return;
            }
            StartPhase(SequencePhase.Activating);
            if (Pump(0f)) Finish();
        }

        /// <summary>Abort activity in progress, force all chain activities Inactive, drop queued requests.</summary>
        internal void Reset(HState[] chain, int count)
        {
            for (int d = 0; d < count; d++)
            {
                HState s = chain[d];
                for (int j = 0; j < s.ActivityCount; j++) s.Activities[j].Reset();
            }
            Phase      = SequencePhase.Idle;
            _hasQueued = false;
            _n         = 0;
            _target    = _qTarget = null;
        }

        // -------------------------------------------------------- Internals -------------------------------------------------------- //
        private void CommitAndActivate()
        {
            _hsm.Commit(_target, _common);
            BeginIn(_common);
        }

        private void Finish()
        {
            Phase   = SequencePhase.Idle;
            _target = null;
            if (!_hasQueued) return;
            _hasQueued = false;
            HState t = _qTarget;
            _qTarget = null;
            Begin(t, _qReenter);
        }

        private void StartPhase(SequencePhase p)
        {
            Phase     = p;
            _i        = 0;
            _begun    = false;
            _parallel = Mode == SequenceMode.Parallel;
        }

        private void Collect(HState s, ActivityMode want)
        {
            HActivity[] acts = s.Activities;
            for (int i = 0; i < s.ActivityCount; i++)
            {
                HActivity a = acts[i];
                if (a.Mode != want) continue;
                if (_n == _steps.Length) Array.Resize(ref _steps, _n * 2);
                _steps[_n++] = a;
            }
        }

        /// <summary>Advances the current phase. True when every step finished.</summary>
        private bool Pump(float dt)
        {
            bool deact = Phase == SequencePhase.Deactivating;

            if (!_parallel)
            {
                while (_i < _n)
                {
                    HActivity a = _steps[_i];
                    if (!_begun)
                    {
                        if (deact) a.BeginDeactivate();
                        else a.BeginActivate();
                        _begun = true;
                    }
                    if (!(deact ? a.StepDeactivate(dt) : a.StepActivate(dt))) return false;
                    _i++;
                    _begun = false;
                    dt     = 0f; // instant followers chain within the same frame
                }
                return true;
            }

            if (!_begun)
            {
                for (int i = 0; i < _n; i++)
                    if (deact) _steps[i].BeginDeactivate();
                    else _steps[i].BeginActivate();
                _begun = true;
            }
            for (int i = _n - 1; i >= 0; i--)
            {
                HActivity a = _steps[i];
                if (deact ? a.StepDeactivate(dt) : a.StepActivate(dt)) _steps[i] = _steps[--_n]; // swap-remove
            }
            return _n == 0;
        }
    }
}