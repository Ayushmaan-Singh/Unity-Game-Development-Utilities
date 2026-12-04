using System;
using System.Collections.Generic;

namespace Astek.StateMachine.HSM
{
    public abstract class HState
    {
        public static readonly HState[] NoChildren = new HState[0];
        public static readonly HActivity[] NoActivity = new HActivity[0];

        public readonly HState Parent;
        public Hsm Machine { get; internal set; }
        public int Depth { get; internal set; }

        /// <summary>Most recently active child (survives Exit, so it doubles as history).</summary>
        public HState ActiveChild { get; internal set; }

        public bool IsActive => Machine != null && Machine.IsActive(this);
        public int ChildCount => Children.Length;
        public HState GetChild(int index) => Children[index];
        public virtual string Name => GetType().Name;

        // ── build-time data (internal, written by Hsm) ────────────────────────────────────────────────────────────────
        internal List<HState> PendingChildren;
        internal HState[] Children = NoChildren;
        internal HState[] Path; // root -> this, inclusive
        internal bool HasUpdate, HasPoll; // true if OnUpdate / GetTransition are overridden

        // ── activities (consumed by HsmSequencer; inert if the machine has no sequencer) ────────────────────────────────────────────────────────────────
        internal HActivity[] Activities = NoActivity;
        internal int ActivityCount;

        public HState(HState parent = null)
        {
            Parent = parent;
            if (parent != null) (parent.PendingChildren ??= new List<HState>(4)).Add(this);
        }

        // -------------------------------------------------------- User Hook -------------------------------------------------------- //
        public virtual void OnEnter() { }
        public virtual void OnUpdate(float deltaTime) { }
        public virtual void OnExit() { }

        /// <summary>Polled root->leaf every tick (parent preempts child). Return target state or null.</summary>
        protected virtual HState GetTransition() => null;

        /// <summary>
        /// Child to descend into when this composite is entered. Default: first registered child.
        /// History: override with  =&gt; ActiveChild ?? base.InitialChild();
        /// </summary>
        protected virtual HState InitialChild() => Children.Length > 0 ? Children[0] : null;

        // -------------------------------------------------------- Activities -------------------------------------------------------- //

        /// <summary>Attach activity to this state's lifetime.</summary>
        public T Add<T>(T activity) where T : HActivity
        {
            if (activity == null) throw new ArgumentNullException(nameof(activity));
            if (ActivityCount == Activities.Length) Array.Resize(ref Activities, ActivityCount * 2);
            Activities[ActivityCount++] = activity;
            return activity;
        }

        /// <summary>Detach an activity (aborts it if running). Not allowed while a sequenced transition is running.</summary>
        public bool Remove(HActivity activity)
        {
            if (Machine != null && Machine.IsTransitioning) throw new InvalidOperationException("Cannot throw activities during sequenced transitions");
            int i = Array.IndexOf(Activities, activity, 0, ActivityCount);
            if (i < 0) return false;

            Array.Copy(Activities, i + 1, Activities, i, ActivityCount - i - 1);
            Activities[--ActivityCount] = null;
            activity.Reset();
            return true;
        }

        // -------------------------------------------------------- Internal -------------------------------------------------------- //

        internal void Enter() => OnEnter();
        internal void Exit() => OnExit();
        internal void DoUpdate(float deltaTime) => OnUpdate(deltaTime);
        internal HState Transition() => GetTransition();
        internal HState PickInitial() => Children.Length == 0 ? null : InitialChild();

        public override string ToString() => Name;
    }
}