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
            if (!(node is SelectTargetAction || node is CountTargetsAction || node is Branch { Type: BranchType.Action }) || !seen.Add(node))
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
            if (rule != null && rule.Limit > 1)
            {
                var targets = rule.PickMany(state);
                var valid = new List<TargetCandidate>(targets.Count);
                for (int i = 0; i < targets.Count; i++)
                    if (targets[i].Actor && targets[i].Actor.isActiveAndEnabled && targets[i].Actor.mData != null)
                        valid.Add(targets[i]);
                int count = valid.Count;
                for (int i = 0; i < count; i++)
                {
                    var candidate = valid[i];
                    if (!candidate.Actor || !candidate.Actor.isActiveAndEnabled) continue;
                    RunSelected(state.ForSelectedTarget(candidate.Actor.mData, Uid, candidate.encounterOrder, count));
                }
                return;
            }
            var picked = rule?.Pick(state);
            if (picked == null) return;
            var singleBranch = state;
            singleBranch.selectedTarget = picked;
            singleBranch.RootState.DynamicVariableDic = new Dictionary<string, float>(state.RootState.DynamicVariableDic)
            {
                [SkillDynamicVariables.SelectedTargetCountKey] = 1f
            };
            if (singleBranch.NodeStates != null)
            {
                singleBranch.NodeStates = (NodeRuntimeState[])singleBranch.NodeStates.Clone();
                for (int i = 0; i < singleBranch.NodeStates.Length; i++) singleBranch.NodeStates[i].lastHash = ~singleBranch.Hash;
            }
            RunSelected(singleBranch);
        }

        private void RunSelected(GraphRuntimeState state)
        {
            var instance = state.selectionInstance ? state.selectionInstance : state.ExecutionHost;
            foreach (var next in outputPort[0].connectedNodes) next.Run(instance, state);
        }
    }
}
