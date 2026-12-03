using UnityEngine;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class InterruptHitReactionAction : Action
    {
        public InterruptHitReactionAction() { }
        private InterruptHitReactionAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public InterruptHitReactionAction InitAction(Action data) => new InterruptHitReactionAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            ulong id = BoundEntityId(1, runtime, "Dealer");
            if (id == 0) return;
            bool all = IntValues.Count > 0 && IntValues[0] == 1;
            if (!all && id == runtime.ReactionOwnerId && runtime.ReactionRunId != 0)
                HitReactionRunner.Cancel(id, runtime.ReactionRunId);
            else HitReactionRunner.ClearVictim(id, HitReactionEndReason.InterruptedByHigherReaction);
        }
    }
}
