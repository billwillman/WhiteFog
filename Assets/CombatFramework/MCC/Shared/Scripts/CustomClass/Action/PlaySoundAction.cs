using UnityEngine;

namespace SoftKitty
{
    public class PlaySoundAction : Action
    {
        public string path;
        public bool is3d;

        public PlaySoundAction() { }
        public PlaySoundAction(Action data) : base(data) { }

        public PlaySoundAction InitAction(Action data) => new PlaySoundAction(data)
        {
            path = data.StringValues[0],
            is3d = data.BoolValues[0]
        };

        public override void Execute(GraphRuntimeState state)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var volumeInputs = inputPort.Count > 2 ? inputPort[2].connectedNodes : null;
            float volume = volumeInputs != null && volumeInputs.Count > 0
                ? GetVariableValue(volumeInputs[0], state, 1f) : 1f;
            var clip = CustomField.ReadVisual<AudioClip>(path);
            if (!clip)
            {
                Debug.LogWarning("技能音效加载失败：" + path);
                return;
            }

            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, state))
                    SkillSoundPlayback.Play(actor.gameObject, clip, is3d, volume);
                return;
            }

            var owner = FindOwner(state);
            if (owner) SkillSoundPlayback.Play(owner.gameObject, clip, is3d, volume);
        }

        private EntityComponent FindOwner(GraphRuntimeState state)
        {
            if (is3d && inputPort.Count > 1 && inputPort[1].connectedNodes.Count > 0)
            {
                var selector = inputPort[1].connectedNodes[0];
                var actor = ActiveActor(selector.GetEntity(state));
                if (actor || !state.projectileContact || selector is not EntityClass { Type: EntityType.Target })
                    return actor;
            }

            if (state.projectileContact)
            {
                var struck = ActiveActor(state.RootState.GetInvolvedEntity("Target"));
                if (struck) return struck;
            }
            return ActiveActor(state.RootState.GetInvolvedEntity("Dealer"));
        }

        private static EntityComponent ActiveActor(Entity entity)
        {
            var actor = SkillPlayback.FindActor(entity);
            return actor && actor.isActiveAndEnabled ? actor : null;
        }
    }
}
