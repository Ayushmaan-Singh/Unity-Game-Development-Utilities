namespace Astek.StateMachine.HSM
{
    public enum ActivityMode : byte
    {
        Inactive,
        Activating,
        Active,
        Deactivating
    }


    /// <summary>
    /// A script bound to a state's lifetime (fade, animation, load...). Attach with state.Add(activity).
    /// Poll-based: the sequencer calls Begin once, then On{Activate|Deactivate}(dt) every frame until it returns true.
    /// Returning true on the first call (the default) means "instant". No Tasks, no allocations.
    /// Needs a sequencer on the machine (Hsm.UseSequencer) - inert otherwise.
    /// </summary>
    public abstract class HActivity
    {
        public ActivityMode Mode { get; private set; }

        // -------------------------------------------------------- User Hook -------------------------------------------------------- //

        protected virtual void OnActivateBegin() { }
        /// <summary>Called every frame while activating (first call same frame as Begin, dt = 0). Return true when finished.</summary>
        protected virtual bool OnActivate(float deltaTime) => true;
        protected virtual void OnDeactivateBegin() { }
        protected virtual bool OnDeactivate(float deltaTime) => true;

        // -------------------------------------------------------- State machine calls -------------------------------------------------------- //
        protected virtual void OnAbort() { }
        
        internal void BeginActivate()
        {
            Mode = ActivityMode.Activating;
            OnActivateBegin();
        }
        internal bool StepActivate(float dt)
        {
            if (!OnActivate(dt)) return false;
            Mode = ActivityMode.Active;
            return true;
        }
        
        internal void BeginDeactivate()
        {
            Mode = ActivityMode.Deactivating;
            OnDeactivateBegin();
        }
        internal bool StepDeactivate(float dt)
        {
            if (!OnDeactivate(dt)) return false;
            Mode = ActivityMode.Inactive;
            return true;
        }
        
        
        /// <summary>Forced Inactive, aborting any activity in progress.</summary>
        internal void Reset()
        {
            if (Mode == ActivityMode.Activating || Mode == ActivityMode.Deactivating) OnAbort();
            Mode = ActivityMode.Inactive;
        }
    }
}