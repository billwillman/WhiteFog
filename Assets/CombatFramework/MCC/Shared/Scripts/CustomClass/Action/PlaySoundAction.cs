using UnityEngine;
using UnityEngine.SceneManagement;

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
            path = !string.IsNullOrWhiteSpace(data.audioBinding?.path)
                ? data.audioBinding.path
                : (data.StringValues.Count > 0 ? data.StringValues[0] : ""),
            is3d = data.BoolValues.Count > 0 && data.BoolValues[0]
        };

        public override void Execute(GraphRuntimeState state)
        {
            string effectivePath = !string.IsNullOrWhiteSpace(audioBinding?.path) ? audioBinding.path : path;
            if (string.IsNullOrWhiteSpace(effectivePath)) return;
            if (!SkillResourceAddresses.TryGetFileName(effectivePath, out string address))
            {
                Debug.LogWarning("技能音效加载失败：" + effectivePath);
                return;
            }

            double startedAt = CombatClock.Now();
            float duration = audioBinding?.clipLength ?? 0f;
            var volumeInputs = inputPort.Count > 2 ? inputPort[2].connectedNodes : null;
            float volume = volumeInputs != null && volumeInputs.Count > 0
                ? GetVariableValue(volumeInputs[0], state, 1f) : 1f;

            if (is3d && sampledPointUsage == SampledPointUsageMode.AtSampledPoint && state.sampledPoint.hasValue)
            {
                var soundOwner = FindOwner(state);
                var ptScene = soundOwner ? soundOwner.gameObject.scene
                    : (state.RootState.RootInstance ? state.RootState.RootInstance.scene : SceneManager.GetActiveScene());
                if (ptScene.IsValid())
                    SkillSoundPlayback.Play3D(ptScene, address, startedAt, duration, default, state.sampledPoint.position, volume);
                return;
            }

            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, state))
                    SkillSoundPlayback.Play3D(actor.gameObject.scene, address, startedAt, duration,
                        new SkillEntityHandle(actor), actor.transform.position, volume);
                return;
            }

            var owner = FindOwner(state);
            if (is3d)
            {
                if (owner)
                {
                    SkillSoundPlayback.Play3D(owner.gameObject.scene, address, startedAt, duration,
                        new SkillEntityHandle(owner), owner.transform.position, volume);
                }
                else if (state.projectileContact && state.RootState.RootInstance)
                {
                    var hitInstance = state.RootState.RootInstance;
                    SkillSoundPlayback.Play3D(hitInstance.scene, address, startedAt, duration,
                        default, hitInstance.transform.position, volume);
                }
                return;
            }

            var scene = owner ? owner.gameObject.scene
                : (state.RootState.RootInstance ? state.RootState.RootInstance.scene : default);
            if (scene.IsValid())
                SkillSoundPlayback.Play2D(scene, address, startedAt, duration, volume,
                    audioBinding?.preferDirectPlayback == true);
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
