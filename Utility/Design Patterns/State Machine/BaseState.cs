using System;
namespace Astek.DesignPattern.FSM
{public interface IState
    {
        void OnStateEnter();
        void Update(float deltaTime);
        void OnStateExit();
    }
 
    /// <summary>
    /// Used when the state has its own data alongside state logic (subclass it).
    /// </summary>
    public class BaseState : IState
    {
        public virtual void OnStateEnter() { }
        public virtual void Update(float deltaTime) { }
        public virtual void OnStateExit() { }
    }
 
    /// <summary>
    /// Class-free state for simple logic: pass only the callbacks you need.
    /// Replaces BaseState_Event (no event overhead, no delegate{} placeholders).
    /// </summary>
    public sealed class LambdaState : IState
    {
        private readonly Action _onEnter;
        private readonly Action<float> _onUpdate;
        private readonly Action _onExit;
 
        /// <summary>Optional, only used for debugging / logging.</summary>
        public string Name { get; }
 
        public LambdaState(string name = null, Action onEnter = null, Action<float> onUpdate = null, Action onExit = null)
        {
            Name      = name ?? "LambdaState";
            _onEnter  = onEnter;
            _onUpdate = onUpdate;
            _onExit   = onExit;
        }
 
        public void OnStateEnter() => _onEnter?.Invoke();
        public void Update(float deltaTime) => _onUpdate?.Invoke(deltaTime);
        public void OnStateExit() => _onExit?.Invoke();
 
        public override string ToString() => Name;
    }
}