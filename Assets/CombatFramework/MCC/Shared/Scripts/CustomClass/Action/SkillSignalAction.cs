using UnityEngine;

namespace SoftKitty
{
    public sealed class SkillSignalAction : Action
    {
        public SkillSignalAction() { }
        private SkillSignalAction(Action data) : base(data) { }
        public SkillSignalAction InitAction(Action data) => new SkillSignalAction(data);
        public override void Execute(GraphRuntimeState runtime)
        {
            var entity = SkillPlayback.ReadEntity(this, 1, runtime);
            var host = SkillPlayback.On(runtime.RootState.RootInstance.GetComponent<GraphInstance>());
            var color = IntValues[0] == 0 ? new Color(.3f,1f,.86f) : new Color(1f,.35f,.18f);
            void Show(Entity recipient, EntityComponent actor) =>
                host.Signal(actor, SkillPlayback.Position(recipient, actor), StringValues[0], FloatValues[0], color);
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, runtime)) Show(actor.mData, actor);
            }
            else if (entity != null) Show(entity, SkillPlayback.FindActor(entity));
            if (entity != null && (BoolValues.Count == 0 || !BoolValues[0]))
                entity.OnEntityEvent(StringValues[0], 0, runtime.RootState.GetInvolvedEntity("Dealer"), false);
        }
    }
}
