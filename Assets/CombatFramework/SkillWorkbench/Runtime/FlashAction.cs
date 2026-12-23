using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class FlashAction : Action
    {
        public FlashAction() { }
        private FlashAction(Action data) : base(data) { }
        [Preserve] public FlashAction InitAction(Action data) => new FlashAction(data);

        public override void Execute(GraphRuntimeState state)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            float seconds = FloatValues.Count > 0 ? FloatValues[0] : 0f;
            if (seconds < 0f) return;
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, state)) PlayFlash(actor, seconds);
                return;
            }
            PlayFlash(SkillPlayback.FindActor(SkillPlayback.ReadEntity(this, 1, state)), seconds);
        }

        private static void PlayFlash(EntityComponent actor, float seconds)
        {
            if (!actor || !actor.isActiveAndEnabled) return;
            if (!actor.TryGetComponent<UnitFlash>(out var flash)) flash = actor.gameObject.AddComponent<UnitFlash>();
            flash.Play(actor, seconds > 0f ? seconds : 0.15f);
        }
    }
}
