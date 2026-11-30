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
            var unit = SkillPlayback.ReadEntity(this, 1, state);
            var actor = SkillPlayback.FindActor(unit);
            if (!actor || !actor.isActiveAndEnabled) return;
            float seconds = FloatValues.Count > 0 ? FloatValues[0] : 0f;
            if (seconds < 0f) return;
            if (!actor.TryGetComponent<UnitFlash>(out var flash)) flash = actor.gameObject.AddComponent<UnitFlash>();
            flash.Play(actor, seconds > 0f ? seconds : 0.15f);
        }
    }
}
