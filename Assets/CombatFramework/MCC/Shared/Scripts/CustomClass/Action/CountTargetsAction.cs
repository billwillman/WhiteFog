using System.Collections.Generic;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve] public sealed class CountTargetsAction : Action
    {
        public CountTargetsAction() { }
        private CountTargetsAction(Action data) : base(data) { }
        [Preserve] public CountTargetsAction InitAction(Action data) => new CountTargetsAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            if (!state.isPassiveHost) state.selectionInstance = instance;
            var contact = state.projectileHit;
            if (contact == null || !SelectTargetAction.CanSteer(this, new HashSet<NodeBase>()))
            {
                base.Run(instance, state);
                return;
            }
            contact.Hold();
            RunTimed(instance, state, contact.Release);
        }

        public override void Execute(GraphRuntimeState state)
        {
            var rule = EffectiveSelection;
            var (count, nearestDistance) = rule != null ? rule.CountMatchesWithDistance(state) : (0, -1f);
            var branch = state.ForCountedTargets(Uid, count, nearestDistance);
            if (outputPort.Count == 0) return;
            var instance = branch.selectionInstance ? branch.selectionInstance : branch.ExecutionHost;
            foreach (var next in outputPort[0].connectedNodes)
            {
                if (instance != null) next.Run(instance, branch);
                else ExecuteChecked(next, branch);
            }
        }
    }
}
