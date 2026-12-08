using UnityEngine;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Collections;

namespace SoftKitty
{



    /// <summary>
    /// GraphInstance is the base class for visual graph objects in the system. Developers can inherit from this class to create custom graph objects and handle the interactions and logic associated with them.
    /// </summary>
    public class GraphInstance : MonoBehaviour
    {
        /// <summary>
        /// The visual graph object associated with this instance.
        /// </summary>
        [HideInInspector]
        public GraphObject mGraph;
        /// <summary>
        /// Whether the instance is initialized.
        /// </summary>
        [HideInInspector]
        public bool inited = false;
        /// <summary>
        /// The runtime instance of the root node of the visual graph object.
        /// </summary>
        [SerializeReference,HideInInspector]
        protected Root currentRootInstance;

        #region Internal Method
        [HideInInspector]
        public static Dictionary<GraphObject, Root> runtimeInitializedGraph = new Dictionary<GraphObject, Root>();

        protected GraphRuntimeState mRuntime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCompiledGraphs()
        {
            runtimeInitializedGraph.Clear();
            Application.quitting -= ClearCompiledGraphs;
            Application.quitting += ClearCompiledGraphs;
        }

        private static void ClearCompiledGraphs() => runtimeInitializedGraph.Clear();

        public virtual void Awake() { }

        public virtual void Start()
        {
            // An impact host is initialized before its first frame and can already be running delayed actions.
            if (impactHost) return;
            inited = false;
            Init();
        }
        private IEnumerator ActionCo(float _delay, int _count, float _keepTime, float _interval, NodeBase _node, GraphRuntimeState _runtime, System.Action onComplete)
        {
            try
            {
                ulong owner = _runtime.TimingOwnerId;
                double start = Time.timeAsDouble;
                double lag = UnitHitLagDriver.AccumulatedDelay(owner);
                yield return ActionWait(_runtime, _delay);
                // The native wait preserves its frame boundary. A lag that began during it can only postpone release.
                while (NeedsLagCompensation(owner, start, _delay, lag) && !_runtime.CastInterrupted) yield return null;
                if (_interval < 0.01F) _interval = 0.01F;
                uint ordinal = 0;
                for (int i = 0; i < _count; i++)
                {
                    float _timer = 0F;
                    while (_timer <= _keepTime)
                    {
                        if (_runtime.CastInterrupted) yield break;
                        currentRootInstance.ExecuteAction(_node, _runtime.ForRelease(_node.Uid, ordinal++));
                        start = Time.timeAsDouble;
                        lag = UnitHitLagDriver.AccumulatedDelay(owner);
                        yield return ActionWait(_runtime, _interval);
                        while (NeedsLagCompensation(owner, start, _interval, lag) && !_runtime.CastInterrupted) yield return null;
                        _timer += _interval;
                    }
                }
            }
            finally { onComplete?.Invoke(); }
        }

        private static object ActionWait(GraphRuntimeState state, float seconds) => state.RootState.isHitReaction
            ? (object)WaitForReaction(state.ReactionOwnerId, state.ReactionRunId, seconds) : new WaitForSeconds(seconds);

        private static IEnumerator WaitForReaction(ulong owner, ulong run, float seconds)
        {
            double until = Time.timeAsDouble + Mathf.Max(0f, seconds);
            do { yield return null; } while (!HitReactionRunner.IsReactionInterrupted(owner, run) && Time.timeAsDouble < until);
        }

        private static bool NeedsLagCompensation(ulong owner, double started, float duration, double initialLag)
        {
            double lost = UnitHitLagDriver.AccumulatedDelay(owner) - initialLag;
            return lost > 0d && Time.timeAsDouble - started - lost < duration;
        }

        public void StartActionCoroutine(float _delay, int _count, float _keepTime, float _interval, NodeBase _node, GraphRuntimeState _runtime, System.Action onComplete = null)
        {
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleGraphAction(this, currentRootInstance, _delay, _count, _keepTime, _interval, _node, _runtime, impactHost, onComplete);
                return;
            }
            var routine = ActionCo(_delay, _count, _keepTime, _interval, _node, _runtime, onComplete);
            var playback = impactHost ? impactHost : GetComponent<SkillPlayback>();
            if (playback) playback.Schedule(routine);
            else
            {
                SkillPlayback.CountLegacyCoroutine();
                StartCoroutine(routine);
            }
        }
        protected SkillPlayback impactHost;

        internal static void RunOnProjectileHit(GraphObject skill, Action parent, GraphRuntimeState state, GameObject projectileHost,
            Vector3 point, Entity source, Entity target, bool formulaContactOnly)
        {
            var output = parent.outputPort[0];
            bool formula = parent.ClassName == "FormulaImpact";
            bool Accept(NodeBase next)
            {
                if (state.projectileHit != null && next is Action action && action.projectileHitNumber > 0 &&
                    action.projectileHitNumber != state.contactNumber) return false;
                if (next is TriggerHitReactionAction reaction)
                    return formula == formulaContactOnly && reaction.MatchesContact(parent, state.projectileHit != null);
                return !formulaContactOnly;
            }
            if (!output.connectedNodes.Exists(Accept)) return;
            // The port belongs to the graph compiled at launch, even if the asset has since been edited.
            var root = output.connectedNodes[0].RuntimeRoot;
            var go = new GameObject(skill.name + " · 命中");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, projectileHost.scene);
            HitReactionGraphReference.Retain(go, state.ReactionGraphAddress);
            PassiveGraphReference.Retain(go, state.passiveGraphAddress);
            go.transform.position = point;
            var instance = go.AddComponent<GraphInstance>();
            instance.mGraph = skill;
            instance.currentRootInstance = root;
            instance.impactHost = SkillPlayback.On(instance);
            instance.impactHost.RetireAfter(0);
            // Hit branches read the struck entity's attributes, even if the parent graph cached the aim target's.
            state.NodeStates = new NodeRuntimeState[root.NodeDic.Count];
            state.RootState.RootInstance = go;
            state.RootState.SetInvolvedEntity("Dealer", source);
            state.RootState.SetInvolvedEntity("Target", target);
            state.SetContactKey(target.CombatRandomId, state.projectileHit?.RollNumber ?? 0);
            instance.mRuntime = state;
            instance.inited = true;
            foreach (var next in output.connectedNodes)
            {
                if (!Accept(next)) continue;
                if (next is TriggerHitReactionAction reaction) reaction.Contact(state, formula);
                else next.Run(instance, state);
            }
        }

        internal void RunWallContact(PortSetting output, GraphRuntimeState wallState)
        {
            if (!(mGraph is HitReactionGraph graph) || wallState.CastInterrupted) return;
            if (!graph.entry.overrideDuration)
                HitReactionRunner.ExtendActiveReactionDuration(wallState.ReactionOwnerId, wallState.ReactionRunId,
                    graph.DurationFrom(output, true, true));
            foreach (var next in output.connectedNodes) RunBranch(next, wallState);

            void RunBranch(NodeBase next, GraphRuntimeState state)
            {
                if (state.CastInterrupted) return;
                if (next is Branch branch)
                {
                    int port = branch.AllConditionMatch(state) ? 0 : 1;
                    foreach (var child in branch.outputPort[port].connectedNodes) RunBranch(child, state);
                    return;
                }
                state.includeWallMotionDuration = !graph.entry.overrideDuration && next is Action action &&
                    action.includeInReactionDuration && graph.TargetsVictim(action);
                next.Run(this, state);
            }
        }

        private void GetRootInstance()
        {
            if (!runtimeInitializedGraph.TryGetValue(mGraph, out var compiled) || !mGraph.IsCompiledGraphCurrent())
            {
                compiled = null;
                string _className = "SoftKitty." + mGraph.RootSet.ClassName + "Root";
                Type realRootType = Type.GetType(_className);
                if (realRootType == null)
                {
                    if (SGD_Settings.Instance.DebugLevel > 0) Debug.LogError($"<GraphInstance> -> Type '{_className}' not found. Make sure the class name is correct and includes the full namespace if applicable.");
                    return;
                }
                if (!typeof(Root).IsAssignableFrom(realRootType))
                {
                    if (SGD_Settings.Instance.DebugLevel > 0) Debug.LogError($"<GraphInstance> -> Type '{_className}' does not inherit from 'Root'.");
                    return;
                }
                object realSubclassInstance = Activator.CreateInstance(realRootType) as Root;
                MethodInfo initMethod = realRootType.GetMethod("InitRoot");
                if (initMethod != null)
                {
                    object result = initMethod.Invoke(realSubclassInstance, new object[1] { mGraph.RootSet });
                    Root initializedRoot = result as Root;
                    if (initializedRoot != null)
                    {
                        mGraph.CacheCompiledGraph(initializedRoot);
                        compiled = initializedRoot;
                        if (SGD_Settings.Instance.DebugLevel >= 3) Debug.Log("<GraphInstance> -> GetRootInstance [" + realRootType.ToString() + "] has added with key: " + mGraph.name);
                    }
                    else
                    {
                        if (SGD_Settings.Instance.DebugLevel > 0) Debug.LogError("<GraphInstance> -> Sorry, your custom class <" + mGraph.RootSet.ClassName + "> is not inherit from <Root> class, make sure it inherit from <Root> class and have 'InitRoot' function as example shows.");
                    }
                }
            }

            if (compiled != null)
            {
                currentRootInstance = compiled;
                mRuntime = new GraphRuntimeState();
                currentRootInstance.InitRuntimeState(ref mRuntime);
                ResetDynamicValues();
            }
        }
        #endregion

        /// <summary>
        /// Resets declared active-skill dynamic variables on this instance back to their authored defaults.
        /// </summary>
        public void ResetDynamicValues()
        {
            if (currentRootInstance == null || mGraph == null || mGraph is PassiveSkillGraph or HitReactionGraph or SkillFormula || mGraph.dynamicVariables == null)
                return;
            for (int i = 0; i < mGraph.dynamicVariables.Count; i++)
            {
                var def = mGraph.dynamicVariables[i];
                if (def != null && !SkillDynamicVariables.IsReservedKey(def.uid, false))
                    mRuntime.RootState.SetDynamicVariableFloat(def.uid, SkillDynamicVariableDef.Normalize(def.type, def.defaultValue));
            }
        }

        /// <summary>
        /// Sets a dynamic variable in the visual graph object by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public virtual void SetDynamicValue(string _uid,float _value)
        {
            if(currentRootInstance==null) Init();
            if (mGraph != null && !(mGraph is HitReactionGraph or SkillFormula) && mGraph.dynamicVariables != null &&
                !SkillDynamicVariables.IsReservedKey(_uid, mGraph is PassiveSkillGraph))
            {
                for (int i = mGraph.dynamicVariables.Count - 1; i >= 0; i--)
                {
                    var def = mGraph.dynamicVariables[i];
                    if (def != null && def.uid == _uid)
                    {
                        _value = SkillDynamicVariableDef.Normalize(def.type, _value);
                        break;
                    }
                }
            }
            mRuntime.RootState.SetDynamicVariableFloat(_uid, _value);
        }
        /// <summary>
        /// Sets the dealer entity for the visual graph object.
        /// </summary>
        /// <param name="_entity"></param>
        public virtual void SetDealerEntity(Entity _entity)
        {
            if (currentRootInstance == null) Init();
            mRuntime.RootState.SetInvolvedEntity("Dealer", _entity);
        }
        /// <summary>
        /// Sets the target entity for the visual graph object.
        /// </summary>
        /// <param name="_entity"></param>
        public virtual void SetTargetEntity(Entity _entity)
        {
            if (currentRootInstance == null) Init();
            mRuntime.RootState.SetInvolvedEntity("Target", _entity);
        }
        /// <summary>
        /// Retrieves the current dealer entity set for the visual graph object.
        /// </summary>
        /// <returns></returns>
        public Entity GetDealerEntity()
        {
            if (currentRootInstance == null) Init();
            return mRuntime.RootState.GetInvolvedEntity("Dealer");
        }
        /// <summary>
        /// Retrieves the current target entity set for the visual graph object.
        /// </summary>
        /// <returns></returns>
        public Entity GetTargetEntity()
        {
            if (currentRootInstance == null) Init();
            return mRuntime.RootState.GetInvolvedEntity("Target");
        }
        /// <summary>
        /// Updates all conditions of the visual graph object. An integer hash is required to cache the result.
        /// </summary>
        /// <param name="_hash"></param>
        public void UpdateAllConditions(int _hash)
        {
            if (currentRootInstance == null) Init();
            SetCastRandomKey(unchecked((uint)_hash));
            mRuntime.Hash = _hash;
            foreach (var obj in currentRootInstance.ActiveTriggers)
            {
                obj.Update(mRuntime);
            }
        }

        protected void SetCastRandomKey(ulong? eventId)
        {
            mRuntime.RootState.RandomKey = CombatRandom.Event("cast", GetDealerEntity()?.CombatRandomId,
                mGraph.CombatRandomId, GetTargetEntity()?.CombatRandomId, eventId);
        }

        /// <summary>
        /// Reset the runtime data
        /// </summary>
        public void ResetRuntime()
        {
            for (int i=0;i<mRuntime.HandlerStates.Length;i++)
            {
                mRuntime.HandlerStates[i].LastActiveTime = -2F;
                mRuntime.HandlerStates[i].LastActiveFrame = -2;
                mRuntime.HandlerStates[i].TriggeredCount = 0;
                mRuntime.HandlerStates[i].Active = false;
            }
#if UNITY_EDITOR
            if (SGD_Settings.Instance.GraphDebugMode)
            {
                for (int i = 0; i < mRuntime.NodeStates.Length; i++)
                {
                    mRuntime.NodeStates[i].lastBool = false;
                    mRuntime.NodeStates[i].lastFloat = 0F;
                }
            }
#endif
        }
        /// <summary>
        /// Initializes the graph object. Called when the game starts.
        /// </summary>
        public virtual void Init()
        {
            if (mGraph != null && mGraph.RootSet != null)
            {
                GetRootInstance();
            }
        }


        

    }
}
