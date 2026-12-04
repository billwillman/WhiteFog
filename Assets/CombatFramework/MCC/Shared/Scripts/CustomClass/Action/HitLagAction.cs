using UnityEngine;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class HitLagAction : Action
    {
        public HitLagAction() { }
        private HitLagAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public HitLagAction InitAction(Action data) => new HitLagAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            if (!runtime.RootState.isHitReaction || runtime.CastInterrupted) return;
            var settings = lag ?? new HitLagSettings();
            var hit = runtime.ReactionContext;
            var victim = GameManager.FindEntityInstance(hit.VictimRuntimeId);
            if (!victim) return;
            UnitHitLagDriver.Apply(hit.VictimRuntimeId, settings.holdSeconds, settings.recoverSeconds, settings.minSpeedScale);
            if (settings.scope != HitLagSettings.Scope.VictimAndAttacker || hit.AttackerRuntimeId == hit.VictimRuntimeId) return;
            var attacker = GameManager.FindEntityInstance(hit.AttackerRuntimeId);
            if (!attacker || attacker.mData.GetAttributeFloat("chp") <= 0f) return;
            if (settings.maxAttackerDistance > 0f &&
                Vector3.Distance(victim.transform.position, attacker.transform.position) > settings.maxAttackerDistance) return;
            UnitHitLagDriver.Apply(hit.AttackerRuntimeId, settings.holdSeconds, settings.recoverSeconds, settings.minSpeedScale,
                settings.oncePerCast, hit.AttackerRuntimeId, hit.SourceCastVersion, Uid);
        }
    }
}
