using System;
using System.Collections.Generic;

namespace Astek.StateMachine.FSM
{
    public sealed class Fsm
    {
        private readonly List<ITransition> _anyTransitions = new();
        // Keyed by instance, not Type: lets you have several states of the same class (including many LambdaStates).
        private readonly Dictionary<IState, StateNode> _nodes = new();

        public StateNode CurrentState { get; private set; }

        public void Update(float deltaTime)
        {
            if (CurrentState == null)
                return;

            ITransition transition = GetTransition();
            if (transition != null)
                ChangeState(transition.To);

            CurrentState.State.Update(deltaTime);
        }

        #region ||-------------------------------------------------------- States --------------------------------------------------------||

        /// <summary>Creates and registers a class-free state. Only pass the callbacks you need.</summary>
        public LambdaState AddState(string name = null, Action onEnter = null, Action<float> onUpdate = null, Action onExit = null)
        {
            var state = new LambdaState(name, onEnter, onUpdate, onExit);
            GetOrAddNode(state);
            return state;
        }

        /// <summary>Registers an existing state instance (e.g. a BaseState subclass).</summary>
        public T AddState<T>(T state) where T : IState
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));

            GetOrAddNode(state);
            return state;
        }

        /// <summary>Sets the active state. Auto-registers it if it was never added.</summary>
        public void SetState(IState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));

            StateNode next = GetOrAddNode(state);
            if (next == CurrentState)
                return;

            CurrentState?.State.OnStateExit();
            CurrentState = next;
            next.State.OnStateEnter();
        }

        private void ChangeState(IState state)
        {
            StateNode next = GetOrAddNode(state);
            if (next == CurrentState)
                return;

            CurrentState.State.OnStateExit();
            CurrentState = next;
            next.State.OnStateEnter();
        }

        #endregion

        #region ||-------------------------------------------------------- Transitions --------------------------------------------------------||

        private ITransition GetTransition()
        {
            for (int i = 0; i < _anyTransitions.Count; i++)
                if (_anyTransitions[i].Condition.Evaluate())
                    return _anyTransitions[i];

            List<ITransition> transitions = CurrentState.Transitions;
            for (int i = 0; i < transitions.Count; i++)
                if (transitions[i].Condition.Evaluate())
                    return transitions[i];

            return null;
        }

        public void AddTransition(IState from, IState to, IPredicate condition)
        {
            GetOrAddNode(from).AddTransition(GetOrAddNode(to).State, condition);
        }

        /// <summary>Lambda shortcut: no need to wrap the condition in a predicate class.</summary>
        public void AddTransition(IState from, IState to, Func<bool> condition)
        {
            AddTransition(from, to, new FuncPredicate(condition));
        }

        public void AddAnyTransition(IState to, IPredicate condition)
        {
            _anyTransitions.Add(new Transition(GetOrAddNode(to).State, condition));
        }

        /// <summary>Lambda shortcut: no need to wrap the condition in a predicate class.</summary>
        public void AddAnyTransition(IState to, Func<bool> condition)
        {
            AddAnyTransition(to, new FuncPredicate(condition));
        }

        #endregion

        private StateNode GetOrAddNode(IState state)
        {
            if (!_nodes.TryGetValue(state, out StateNode node))
            {
                node = new StateNode(state);
                _nodes.Add(state, node);
            }

            return node;
        }

        /// <summary>Node containing a state and its transitions</summary>
        public class StateNode
        {
            public StateNode(IState state)
            {
                State       = state;
                Transitions = new List<ITransition>();
            }

            public IState State { get; }
            public List<ITransition> Transitions { get; }

            public void AddTransition(IState to, IPredicate condition)
            {
                Transitions.Add(new Transition(to, condition));
            }
        }
    }
}