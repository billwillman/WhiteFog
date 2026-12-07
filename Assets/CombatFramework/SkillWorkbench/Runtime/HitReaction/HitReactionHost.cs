using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [RequireComponent(typeof(SkillPlayback))]
    public sealed class HitReactionHost : GraphInstance
    {
        private ulong ownerId, runId;
        internal bool Idle => !mGraph && runId == 0;
        public override void Start() { }

        internal bool Prepare(HitReactionGraph graph, in HitReactionContext context, ulong id,
            SkillHitReactionBinding acquiredBinding, bool release)
        {
            string address = null;
            if (release && acquiredBinding.TryGetAddress(out address)) HitReactionGraphReference.Adopt(gameObject, address);
            ownerId = context.VictimRuntimeId;
            runId = id;
            mGraph = graph;
            impactHost = SkillPlayback.On(this);
            Init();
            if (currentRootInstance == null) return false;
            inited = true;
            mRuntime.ReactionGraphAddress = address;
            mRuntime.BindReactionRun(ownerId, runId);
            mRuntime.SetReactionContext(context);
            if (context.passiveSource.IsDerivedFromPassive)
            {
                mRuntime.passiveContext = context.passiveSource;
                mRuntime.RootState.isPassiveDerivedCast = true;
                mRuntime.RootState.passiveChainDepth = context.passiveSource.PassiveChainDepth;
            }
            mRuntime.sourceCastVersion = GraphRuntimeState.NextCastVersion();
            mRuntime.sourceGraphInstanceId = gameObject.GetInstanceID();
            mRuntime.RootState.RootInstance = gameObject;
            mRuntime.RootState.isHitReaction = true;
            mRuntime.RootState.hitReactionDepth = context.ReactionDepth;
            mRuntime.RootState.AttackerSnapshot = context.AttackerSnapshot;
            mRuntime.externalTargets = context.ExternalTargets != null
                ? SkillExternalTargetScope.From(context.ExternalTargets, context.Victim)
                : context.AttackerSnapshot?.ExternalTargets;
            if (mRuntime.RootState.AttackerSnapshot != null && mRuntime.externalTargets != null && mRuntime.RootState.AttackerSnapshot.ExternalTargets == null)
                mRuntime.RootState.AttackerSnapshot.ExternalTargets = mRuntime.externalTargets;
            mRuntime.RootState.InvolvedEntityDic["Dealer"] = ownerId;
            mRuntime.RootState.InvolvedEntityDic["Target"] = context.AttackerRuntimeId;
            mRuntime.RootState.RandomKey = new CombatRoll(context.CombatEventSeed);
            mRuntime.Hash = currentRootInstance.GenerateInstanceHash();
            mRuntime.socketMotions = new Dictionary<ulong, SkillSocketBake.Playback>();
            mRuntime.castProjectileHits = new HashSet<ulong>();
            var variables = mRuntime.RootState.DynamicVariableDic;
            variables["hit.raw"] = context.RawDamage;
            variables["hit.shield"] = context.ShieldAbsorbed;
            variables["hit.critical"] = context.IsCritical ? 1f : 0f;
            variables["hit.index"] = context.HitSegment;
            variables["hit.chainDepth"] = context.ReactionDepth;
            variables["hit.damage"] = context.DamageAmount;
            variables["hit.shieldAbsorbed"] = context.ShieldAbsorbed;
            variables["hit.hpRatio"] = HitReactionConditionAsset.HpRatio(context.Victim);
            variables["hit.isCrit"] = context.IsCritical ? 1f : 0f;
            variables["hit.isLethal"] = context.IsLethal ? 1f : 0f;
            variables["hit.segment"] = context.HitSegment;
            variables["hit.depth"] = context.ReactionDepth;
            variables["hit.wallRemainingDistance"] = context.WallRemainingDistance;
            variables[SkillDynamicVariables.ExternalTargetCountKey] = mRuntime.EffectiveExternalTargets?.Count ?? -1;
            foreach (var trigger in currentRootInstance.ActiveTriggers)
                if (!trigger.isActive(mRuntime)) return false;
            return true;
        }

        internal void Execute() => currentRootInstance.RunActions(this, mRuntime);

        private void LateUpdate()
        {
            if (runId != 0 && HitReactionRunner.IsReactionInterrupted(ownerId, runId) && !impactHost.Busy)
                Return();
        }

        internal void Return()
        {
            ReleaseGraph();
            ownerId = runId = 0;
            currentRootInstance = null;
            mRuntime = default;
            mGraph = null;
            inited = false;
            gameObject.SetActive(false);
        }

        internal void ReleaseGraph()
        {
            if (TryGetComponent<HitReactionGraphReference>(out var reference)) reference.Release();
        }

        private void OnDestroy()
        {
            HitReactionRunner.Cancel(ownerId, runId, HitReactionEndReason.CancelledByEntityExit);
        }
    }
}
