using UnityEngine;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class HitBoneTiltAction : Action
    {
        public HitBoneTiltAction() { }
        private HitBoneTiltAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public HitBoneTiltAction InitAction(Action data) => new HitBoneTiltAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            if (!runtime.RootState.isHitReaction || runtime.CastInterrupted) return;
            ulong id = BoundEntityId(1, runtime, "Dealer");
            var actor = GameManager.FindEntityInstance(id);
            if (!actor) return;
            var settings = tilt ?? new HitBoneTiltSettings();
            bool yieldToAnimation = settings.coexistence == HitBoneTiltSettings.Coexistence.WhenBodyAnimSkippedOrAbsent;
            if (yieldToAnimation && actor.TryGetComponent<HitReactionClipPlayer>(out var clip) && clip.HasMatchedMotion) return;
            var hit = runtime.ReactionContext;
            float angle = settings.fixedAngle;
            if (settings.angleMode == HitBoneTiltSettings.AngleMode.ByMaxHpDamageRatio)
            {
                float maxHp = HitReactionConditionAsset.MaxHp(hit.Victim);
                float ratio = maxHp > 0f ? hit.DamageAmount / maxHp : 0f;
                angle = Mathf.Lerp(settings.minAngle, settings.maxAngle, ratio / Mathf.Max(.0001f, settings.fullRatio));
            }
            if (hit.IsCritical && settings.amplifyCritical) angle *= settings.critMultiplier;
            UnitHitBoneTiltDriver.Apply(id, hit.HitDirection, Mathf.Clamp(angle, 0f, 55f), settings.duration,
                runtime.ReactionRunId, runtime.ReactionOwnerId, yieldToAnimation,
                !runtime.wallReactionBranch || runtime.CountsWallMotion(this));
        }
    }
}
