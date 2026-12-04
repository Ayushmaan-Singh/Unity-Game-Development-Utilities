using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace Astek.StateMachine.HSM
{
    public sealed class Hsm
    {
        private const int MaxChainedTransitions = 32;
        private static readonly Dictionary<Type, byte> FlagCache = new();
        private static readonly Type[] FloatArg = { typeof(float) };

        public HState Root { get; }
        /// <summary>Leaf that was active before the last transition.</summary>
        public HState Previous { get; private set; }
        /// <summary>(previousLeaf, newLeaf). previousLeaf is null on initial entry.</summary>
        public event Action<HState, HState> Transitioned;

        /// <summary>Optional module. Null = transitions are instantaneous and cost nothing extra.</summary>
        public HsmSequencer Sequencer { get; private set; }
        public bool IsTransitioning => Sequencer != null && Sequencer.IsBusy;

        // ── Transition Vars ──────────────────────────────────────────────────────────────── 
        private readonly HState[] _active; // root -> leaf
        private readonly HState[] _updateList; // active states overriding OnUpdate
        private readonly HState[] _transitionList; // active states overriding GetTransition
        private int _count, _updateN, _pollN, _maxDepth;

        HState _pending;
        bool _pendingReenter, _busy, _started;

        // ── Queries vars ────────────────────────────────────────────────────────────────
        public HState Leaf => _count > 0 ? _active[_count - 1] : null;
        public int ActiveDepth => _count;
        public HState GetActive(int depth) => (uint)depth < (uint)_count ? _active[depth] : null;

        // -------------------------------------------------------- Build -------------------------------------------------------- //

        Hsm(HState root)
        {
            Root = root;
            Collect(root, 0);
            int n = _maxDepth + 1;
            _active     = new HState[n];
            _updateList = new HState[n];
            _transitionList   = new HState[n];
        }

        public static Hsm Build(HState root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (root.Parent != null) throw new ArgumentException("Build() expects the root state (Parent must be null).");
            return new Hsm(root);
        }

        private void Collect(HState s, int depth)
        {
            if (s.Machine != null) throw new InvalidOperationException(s.Name + " already belongs to a machine.");
            s.Machine = this;
            s.Depth   = depth;
            if (depth > _maxDepth) _maxDepth = depth;

            HState[] path = new HState[depth + 1];
            if (s.Parent != null) Array.Copy(s.Parent.Path, path, depth);
            path[depth] = s;
            s.Path      = path;

            List<HState> list = s.PendingChildren;
            s.Children        = list != null ? list.ToArray() : HState.NoChildren;
            s.PendingChildren = null;

            byte f = Flags(s.GetType());
            s.HasUpdate = (f & 1) != 0;
            s.HasPoll   = (f & 2) != 0;

            HState[] kids = s.Children;
            foreach (HState kid in kids) Collect(kid, depth + 1);
        }

        static byte Flags(Type t)
        {
            if (FlagCache.TryGetValue(t, out byte f)) return f;
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo u = t.GetMethod("OnUpdate", bf, null, FloatArg, null);
            MethodInfo g = t.GetMethod("GetTransition", bf, null, Type.EmptyTypes, null);
            if (u == null || u.DeclaringType != typeof(HState)) f |= 1; // null => be safe, assume overridden
            if (g == null || g.DeclaringType != typeof(HState)) f |= 2;
            FlagCache[t] = f;
            return f;
        }

        // -------------------------------------------------------- Queries -------------------------------------------------------- //

        public bool IsActive(HState s) => s != null && s.Machine == this && s.Depth < _count && _active[s.Depth] == s;

        public bool IsActive<T>() where T : HState
        {
            for (int i = 0; i < _count; i++)
                if (_active[i] is T)
                    return true;
            return false;
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(_active[i].Name);
            }
            return sb.ToString();
        }

        // -------------------------------------------------------- Lifecycle -------------------------------------------------------- //

        public void Start()
        {
            if (_started) return;
            _started = true;
            _busy    = true;
            try
            {
                _count = 0;
                Enter(Root.Path, 0);
                Finish(null);
                Sequencer?.BeginIn(0);
                Drain();
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>Exits the whole active chain leaf->root. Not callable from inside a state hook.</summary>
        public void Stop()
        {
            if (!_started) return;
            if (_busy) throw new InvalidOperationException("Stop() cannot be called from inside a state hook.");
            _busy = true;
            try
            {
                int n = _count;
                for (int i = n - 1; i >= 0; i--)
                {
                    _active[i].Exit();
                    _count = i;
                }
                Sequencer?.Reset(_active, n);
            }
            finally
            {
                _busy = false;
            }
            _pending = null;
            _updateN = _pollN = 0;
            _started = false;
        }

        public void Tick(float deltaTime)
        {
            if (!_started) Start();
            _busy = true;
            try
            {
                if (Sequencer != null && Sequencer.IsBusy)
                {
                    Sequencer.Step(deltaTime); // no polling / OnUpdate while a transition is running
                    Drain();
                    return;
                }

                HState leaf = _active[_count - 1];
                HState go = null;

                // Poll root -> leaf: ancestors preempt descendants.
                for (int i = 0; i < _pollN; i++)
                {
                    HState t = _transitionList[i].Transition();
                    if (t != null && t != leaf)
                    {
                        go = t;
                        break;
                    }
                }

                if (go != null) Perform(go, false); // one transition per tick, no OnUpdate on that tick (matches original)
                else
                {
                    for (int i = 0; i < _updateN; i++)
                        _updateList[i].DoUpdate(deltaTime);
                }

                Drain();
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// Push-style transition, safe from anywhere (events, OnEnter/OnExit/OnUpdate, other systems).
        /// Called from inside a hook it is deferred until the running transition/tick finishes;
        /// otherwise it executes immediately. Last request wins. Composite targets resolve to a leaf via InitialChild().
        /// <paramref name="reenter"/> forces exit+enter when the target is already active.
        /// </summary>
        public void RequestTransition(HState to, bool reenter = false)
        {
            if (to == null || to.Machine != this) throw new ArgumentException("Target is null or not part of this machine.");
            _pending        = to;
            _pendingReenter = reenter;
            if (_busy) return;
            if (!_started)
            {
                Start();
                return;
            } // Start() drains the pending request
            _busy = true;
            try
            {
                Drain();
            }
            finally
            {
                _busy = false;
            }
        }

        // -------------------------------------------------------- Core -------------------------------------------------------- //

        private void Perform(HState to, bool reenter)
        {
            if (Sequencer != null)
            {
                Sequencer.Begin(to, reenter);
                return;
            }
            if (Plan(to, reenter, out int common)) Commit(to, common);
        }

        /// <summary>Computes how many chain entries survive the transition. False = no-op.</summary>
        internal bool Plan(HState to, bool reenter, out int common)
        {
            if (to == null || to.Machine != this) throw new InvalidOperationException("Transition target is null or not part of this machine.");

            HState[] tp = to.Path;
            common = 0;
            int lim = Math.Min(_count, tp.Length);
            while (common < lim && _active[common] == tp[common]) common++;

            if (common == tp.Length)
            {
                // Target is already on the active chain (itself or an ancestor of the leaf).
                if (reenter) common--; // exit + re-enter the target itself
                else if (common == _count) return false; // target is the active leaf: no-op
                // else: active ancestor -> exit everything below it, then descend via InitialChild()
            }

            return true;
        }

        /// <summary>Executes a planned transition: exit down to 'common', enter the target path, descend to a leaf.</summary>
        internal void Commit(HState to, int common)
        {
            HState prev = _active[_count - 1];
            for (int i = _count - 1; i >= common; i--)
            {
                _active[i].Exit();
                _count = i;
            }
            Enter(to.Path, common);
            Finish(prev);
        }

        private void Enter(HState[] path, int from)
        {
            for (int i = from; i < path.Length; i++) Push(path[i]);

            HState s = path[path.Length - 1];
            while (true)
            {
                HState c = s.PickInitial();
                if (c == null) return;
                if (c.Parent != s) throw new InvalidOperationException(c.Name + " is not a child of " + s.Name + " (InitialChild).");
                Push(c);
                s = c;
            }
        }

        private void Push(HState s)
        {
            _active[_count++] = s; // visible as active inside its own OnEnter
            if (s.Parent != null) s.Parent.ActiveChild = s;
            s.Enter();
        }

        private void Finish(HState prev)
        {
            _updateN = _pollN = 0;
            for (int i = 0; i < _count; i++)
            {
                HState s = _active[i];
                if (s.HasUpdate) _updateList[_updateN++] = s;
                if (s.HasPoll) _transitionList[_pollN++]       = s;
            }
            Previous = prev;
            Transitioned?.Invoke(prev, _active[_count - 1]);
        }

        private void Drain()
        {
            int guard = 0;
            while (_pending != null)
            {
                if (++guard > MaxChainedTransitions)
                {
                    string at = ToString();
                    _pending = null;
                    throw new InvalidOperationException("HSM transition loop (>" + MaxChainedTransitions + " chained) at " + at);
                }
                HState t = _pending;
                bool r = _pendingReenter;
                _pending        = null;
                _pendingReenter = false;
                Perform(t, r);
            }
        }

        // -------------------------------------------------------- Sequencer -------------------------------------------------------- //

        /// <summary>Attach (or/and reconfigure) the sequencer. If the machine is already running, inactive activities on the current chain are activated.</summary>
        public HsmSequencer UseSequencer(SequenceMode mode = SequenceMode.Sequential)
        {
            if (_busy) throw new InvalidOperationException("UseSequencer() cannot be called from inside a state hook.");
            bool fresh = Sequencer == null;
            if (fresh) Sequencer = new HsmSequencer(this);
            Sequencer.Mode = mode;
            if (fresh && _started)
            {
                _busy = true;
                try
                {
                    Sequencer.BeginIn(0);
                    Drain();
                }
                finally
                {
                    _busy = false;
                }
            }
            return Sequencer;
        }

        /// <summary>Detach: cancels any in-flight sequenced transition and resets chain activities to Inactive.</summary>
        public void RemoveSequencer()
        {
            if (Sequencer == null) return;
            if (_busy) throw new InvalidOperationException("RemoveSequencer() cannot be called from inside a state hook.");
            Sequencer.Reset(_active, _count);
            Sequencer = null;
        }
    }
}