using System.Collections.Generic;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve] public sealed class SelectTargetAction : Action
    {
        public SelectTargetAction() { }
        private SelectTargetAction(Action data) : base(data) { }
        [Preserve] public SelectTargetAction InitAction(Action data) => new SelectTargetAction(data);

        // Keep this contact alive only for a branch that can still redirect its projectile.
        internal static bool CanSteer(NodeBase node, HashSet<NodeBase> seen)
        {
            if (node is RedirectProjectileAction) return true;
            if (!(node is SelectTargetAction || node is CountTargetsAction || node is SampleAreaPointsAction || node is Branch { Type: BranchType.Action }) || !seen.Add(node))
                return false;
            foreach (var port in node.outputPort)
                foreach (var next in port.connectedNodes)
                    if (CanSteer(next, seen)) return true;
            return false;
        }

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            if (!state.isPassiveHost) state.selectionInstance = instance;
            var contact = state.projectileHit;
            if (contact == null || !CanSteer(this, new HashSet<NodeBase>())) { base.Run(instance, state); return; }
            contact.Hold();
            RunTimed(instance, state, contact.Release);
        }

        public override void Execute(GraphRuntimeState state)
        {
            var rule = EffectiveSelection;
            if (rule == null) return;
            var targets = rule.PickMany(state);
            if (targets == null || targets.Count == 0) return;

            var validIds = new List<ulong>(targets.Count);
            var validOrders = new List<int>(targets.Count);
            var validDistances = new List<float>(targets.Count);
            float nearestDistance = float.PositiveInfinity;
            for (int i = 0; i < targets.Count; i++)
            {
                var candidate = targets[i];
                if (candidate.RuntimeId != 0 && candidate.HasValidTarget)
                {
                    float d = candidate.Distance;
                    validIds.Add(candidate.RuntimeId);
                    validOrders.Add(candidate.encounterOrder);
                    validDistances.Add(d);
                    if (d < nearestDistance) nearestDistance = d;
                }
            }
            int count = validIds.Count;
            if (count == 0) return;
            if (float.IsInfinity(nearestDistance)) nearestDistance = -1f;

            var roster = SkillTargetRoster.CaptureIds(validIds);
            var distances = validDistances.ToArray();

            if (rule.executionMode == SkillTargetSelection.SelectionExecutionMode.PassOrderedList)
            {
                RunSelected(state.ForSelectedTargetList(Uid, roster, distances, nearestDistance));
                return;
            }

            if (count == 1 && rule.EffectiveLimit == 1)
            {
                var picked = GameManager.GetEntityByRuntimeId(validIds[0]);
                var pickedActor = SkillPlayback.FindActor(picked);
                if (picked == null || (pickedActor ? !pickedActor.isActiveAndEnabled : !state.HasExternalTargets)) return;
                var singleBranch = state;
                singleBranch.selectedTarget = picked;
                singleBranch.selectedTargets = roster;
                singleBranch.selectedTargetDistances = distances;
                singleBranch.RootState.InvolvedEntityDic = state.RootState.InvolvedEntityDic != null
                    ? new Dictionary<string, ulong>(state.RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
                singleBranch.RootState.DynamicVariableDic = state.RootState.DynamicVariableDic != null
                    ? new Dictionary<string, float>(state.RootState.DynamicVariableDic) : new Dictionary<string, float>();
                singleBranch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetCountKey] = 1f;
                singleBranch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetDistanceKey] = distances[0];
                singleBranch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedNearestDistanceKey] = nearestDistance;
                if (singleBranch.NodeStates != null)
                {
                    singleBranch.NodeStates = (NodeRuntimeState[])singleBranch.NodeStates.Clone();
                    for (int i = 0; i < singleBranch.NodeStates.Length; i++) singleBranch.NodeStates[i].lastHash = ~singleBranch.Hash;
                }
                RunSelected(singleBranch);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                var liveEntity = GameManager.GetEntityByRuntimeId(validIds[i]);
                var liveActor = SkillPlayback.FindActor(liveEntity);
                if (liveEntity == null || (liveActor ? !liveActor.isActiveAndEnabled : !state.HasExternalTargets)) continue;
                RunSelected(state.ForSelectedTarget(liveEntity, Uid, validOrders[i], count, distances[i], nearestDistance, roster, distances));
            }
        }

        private void RunSelected(GraphRuntimeState state)
        {
            if (outputPort.Count == 0) return;
            var instance = state.selectionInstance ? state.selectionInstance : state.ExecutionHost;
            foreach (var next in outputPort[0].connectedNodes) next.Run(instance, state);
        }
    }
}
