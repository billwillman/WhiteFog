using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class TriggerDerivedSkillAction : Action
    {
        public TriggerDerivedSkillAction() { }
        private TriggerDerivedSkillAction(Action data) : base(data) { }
        [Preserve] public TriggerDerivedSkillAction InitAction(Action data) => new TriggerDerivedSkillAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            var caster = GameManager.GetEntityByRuntimeId(BoundEntityId(1, runtime, "Dealer"));
            var target = GameManager.GetEntityByRuntimeId(BoundEntityId(2, runtime, "Target"));
            float level = runtime.RootState.DynamicVariableDic.TryGetValue("skill.level", out var inherited) ? inherited : 1f;
            if (inputPort[3].connectedNodes.Count != 0) level = GetVariableValue(inputPort[3].connectedNodes[0], runtime);
            if (caster == null || derivedSkill?.skillBinding == null) return;
            bool deathrattle = !derivedSkill.useNormalCastGate && runtime.isPassiveHost && runtime.passiveContext.IsLethal &&
                runtime.CasterSnapshot?.DealerId == caster.RegisteredId && PassiveSkillHost.ExecutingRun == runtime.passiveRunId;
            int depth = runtime.RootState.passiveChainDepth + (runtime.isPassiveHost ? 0 : 1);
            if (!caster.AvailableForInteraction && !deathrattle || depth > GameSkillPaths.MaxPassiveChainDepth) return;
            var binding = derivedSkill.skillBinding;
            var graph = binding.LoadGraph(out bool release);
            if (!graph) return;
            try
            {
                var actor = GameManager.FindEntityInstance(caster);
                if (!actor) return;
                var go = new GameObject(graph.name + " · 派生技能");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, actor.gameObject.scene);
                go.transform.SetPositionAndRotation(actor.transform.position, actor.transform.rotation);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                var playback = SkillPlayback.On(damage);
                playback.RetireAfter(0f);
                if (runtime.passiveRunId != 0)
                    PassiveSkillRunner.FindHost(runtime.passiveRunId)?.TrackDerived(playback);
                string address = null;
                if (release && binding.TryGetAddress(out address))
                {
                    PassiveGraphReference.Adopt(go, address);
                    release = false;
                }
                damage.StartDerived(graph, caster, target, Mathf.Max(1, Mathf.RoundToInt(level)), runtime,
                    derivedSkill, passiveSnapshotMode, address, deathrattle);
            }
            finally { binding.ReleaseGraph(release); }
        }
    }
}
