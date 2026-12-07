using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [RequireComponent(typeof(SkillPlayback))]
    public sealed class PassiveSkillHost : GraphInstance
    {
        internal ulong RunId { get; private set; }
        internal bool Idle => !mGraph && RunId == 0;
        private List<SkillPlayback> derivedPlaybacks;
        public override void Start() { }

        internal bool Prepare(PassiveSkillGraph graph, ulong owner, ulong target, ulong run, int level, int triggerCount,
            in PassiveTriggerContext context, string address, ref HandlerRuntimeState[] handlers, ref bool[] latched, ref LatchReset reset)
        {
            RunId = run;
            mGraph = graph;
            impactHost = SkillPlayback.On(this);
            PassiveGraphReference.Retain(gameObject, address);
            Init();
            if (currentRootInstance == null) return false;
            inited = true;
            // The pooled graph resolves its execution object by run ID. Neither the owner nor the host
            // GameObject is stored in the graph state copied to deferred actions.
            mRuntime.passiveGraphAddress = address;
            mRuntime.isPassiveHost = true;
            mRuntime.passiveRunId = run;
            mRuntime.passiveContext = context;
            mRuntime.sourceCastVersion = context.SourceCastVersion != 0 ? context.SourceCastVersion : GraphRuntimeState.NextCastVersion();
            mRuntime.RootState.isPassiveDerivedCast = true;
            mRuntime.RootState.passiveChainDepth = context.PassiveChainDepth + 1;
            mRuntime.CasterSnapshot = context.OwnerSnapshot;
            mRuntime.externalTargets = context.OwnerSnapshot?.ExternalTargets ?? context.SourceSnapshot?.ExternalTargets;
            mRuntime.RootState.PassiveTargetSnapshot = context.TargetSnapshot;
            mRuntime.RootState.InvolvedEntityDic["Dealer"] = owner;
            mRuntime.RootState.InvolvedEntityDic["Target"] = target;
            mRuntime.RootState.RandomKey = new CombatRoll(context.CombatEventSeed);
            mRuntime.castProjectileHits = new HashSet<ulong>();
            mRuntime.Hash = Action.NextExecutionHash();
            var vars = mRuntime.RootState.DynamicVariableDic;
            if (context.SlotVariables != null)
                foreach (var input in context.SlotVariables) vars[input.Key] = input.Value;
            vars["skill.level"] = level;
            if (graph.levels) graph.levels.Read(level, vars);
            vars["passive.value"] = vars["passive.damage"] = context.Value;
            vars["passive.raw"] = context.RawDamage;
            vars["passive.shield"] = context.ShieldAbsorbed;
            vars["passive.flag"] = context.BoolFlag ? 1f : 0f;
            vars["passive.hpRatio"] = context.HpRatio;
            vars["passive.isCrit"] = context.IsCritical ? 1f : 0f;
            vars["passive.stacks"] = context.BuffLayers;
            vars["passive.removedStacks"] = context.BuffRemovedLayers;
            vars["passive.removeReason"] = (int)context.BuffRemoveReason;
            vars["passive.triggerCount"] = triggerCount;
            vars["passive.chainDepth"] = mRuntime.RootState.passiveChainDepth;
            vars[SkillDynamicVariables.ExternalTargetCountKey] = mRuntime.EffectiveExternalTargets?.Count ?? -1;

            var triggers = currentRootInstance.ActiveTriggers;
            if (reset != null && reset.root != currentRootInstance) reset = null;
            if (latched == null || latched.Length != triggers.Count) latched = new bool[triggers.Count];
            if (handlers != null && handlers.Length == mRuntime.HandlerStates.Length)
                Array.Copy(handlers, mRuntime.HandlerStates, handlers.Length);
            else handlers = new HandlerRuntimeState[mRuntime.HandlerStates.Length];
            if (triggers.Count > 0) mRuntime.passiveConditionUpdates = new int[mRuntime.NodeStates.Length];
            bool passed = true;
            for (int i = 0; i < triggers.Count; i++)
            {
                var trigger = triggers[i];
                trigger.Update(mRuntime);
                if (!trigger.AutoReset && latched[i])
                {
                    if (!trigger.ResetConditions.TrueForAll(node => node.isConditionActive(mRuntime)))
                    {
                        passed = false;
                        continue;
                    }
                    trigger.ResetRuntime(mRuntime);
                    mRuntime.Hash = Action.NextExecutionHash();
                    latched[i] = false;
                    trigger.Update(mRuntime);
                }
                passed &= trigger.isActive(mRuntime);
            }
            Array.Copy(mRuntime.HandlerStates, handlers, handlers.Length);
            mRuntime.passiveConditionUpdates = null;
            if (passed)
            {
                for (int i = 0; i < triggers.Count; i++)
                    latched[i] = !triggers[i].AutoReset && triggers[i].ResetConditions.Count > 0;
                if (Array.IndexOf(latched, true) >= 0) reset = new LatchReset(currentRootInstance, mRuntime);
            }
            return passed;
        }

        internal sealed class LatchReset
        {
            internal readonly Root root;
            private GraphRuntimeState state;
            private readonly bool needsSnapshot;

            internal LatchReset(Root root, GraphRuntimeState entry)
            {
                this.root = root;
                root.InitRuntimeState(ref state);
                state.isPassiveHost = true;
                state.passiveConditionUpdates = new int[state.NodeStates.Length];
                state.passiveContext = entry.passiveContext;
                state.passiveContext.SourceSnapshot = null;
                state.RootState.RandomKey = entry.RootState.RandomKey;
                foreach (var role in entry.RootState.InvolvedEntityDic) state.RootState.InvolvedEntityDic.Add(role.Key, role.Value);
                foreach (var input in entry.RootState.DynamicVariableDic) state.RootState.DynamicVariableDic.Add(input.Key, input.Value);
                needsSnapshot = root.Handlers.Exists(handler => handler is PassiveConditionAssetHandler);
            }

            internal void Evaluate(Entity owner, bool[] latched, HandlerRuntimeState[] handlers)
            {
                state.Hash = Action.NextExecutionHash();
                state.passiveContext.HpRatio = HitReactionConditionAsset.HpRatio(owner);
                state.RootState.DynamicVariableDic["passive.hpRatio"] = state.passiveContext.HpRatio;
                // Attribute nodes read Dealer live. Custom condition assets also receive the live owner's snapshot.
                if (needsSnapshot) state.passiveContext.OwnerSnapshot = SkillAttributeSnapshot.Capture(owner);
                Array.Copy(handlers, state.HandlerStates, handlers.Length);
                for (int i = 0; i < latched.Length; ++i)
                {
                    if (!latched[i]) continue;
                    var trigger = root.ActiveTriggers[i];
                    foreach (var node in trigger.ResetConditions) node.UpdateTriggerCondition(state);
                    if (!trigger.ResetConditions.TrueForAll(node => node.isConditionActive(state))) continue;
                    // Polling must not advance entry counters. Commit only this trigger's reset.
                    var persisted = state;
                    persisted.HandlerStates = handlers;
                    trigger.ResetRuntime(persisted);
                    latched[i] = false;
                }
            }
        }

        internal static ulong ExecutingRun { get; private set; }

        internal void Execute(PassiveSkillRunner.PassiveTriggeredNotice notice)
        {
            mRuntime.passiveContext.SourcePassiveSlotId = notice.SlotId;
            using var scope = CombatPassiveEventBus.Enter(mRuntime);
            ulong previous = ExecutingRun;
            ExecutingRun = RunId;
            try
            {
                PassiveSkillRunner.Notify(notice);
                if (!mRuntime.CastInterrupted) currentRootInstance.RunActions(this, mRuntime);
            }
            finally { ExecutingRun = previous; }
        }

        internal void TrackDerived(SkillPlayback playback)
        {
            (derivedPlaybacks ??= new List<SkillPlayback>()).Add(playback);
        }

        internal void FinishIfIdle()
        {
            if (impactHost.Busy) return;
            if (derivedPlaybacks != null)
            {
                derivedPlaybacks.RemoveAll(playback => !playback || !playback.Busy);
                if (derivedPlaybacks.Count > 0) return;
            }
            Return();
        }

        private void LateUpdate()
        {
            if (RunId != 0) FinishIfIdle();
        }

        internal void Return()
        {
            derivedPlaybacks?.Clear();
            PassiveSkillRunner.EndRun(RunId);
            if (TryGetComponent<PassiveGraphReference>(out var lease)) lease.Release();
            RunId = 0;
            currentRootInstance = null;
            mRuntime = default;
            mGraph = null;
            inited = false;
            gameObject.SetActive(false);
        }

        // A stopped Unity coroutine need not dispose its nested enumerators. Retire cancelled hosts.
        internal void Cancel()
        {
            derivedPlaybacks?.Clear();
            PassiveSkillRunner.EndRun(RunId);
            if (TryGetComponent<PassiveGraphReference>(out var lease)) lease.Release();
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void OnDestroy() => PassiveSkillRunner.EndRun(RunId);
    }
}
