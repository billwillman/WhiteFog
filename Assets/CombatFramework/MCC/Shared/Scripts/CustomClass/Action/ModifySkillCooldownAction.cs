using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class ModifySkillCooldownAction : Action
    {
        public ModifySkillCooldownAction() { }
        private ModifySkillCooldownAction(Action data) : base(data) { }
        [Preserve] public ModifySkillCooldownAction InitAction(Action data) => new ModifySkillCooldownAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            var target = GameManager.GetEntityByRuntimeId(BoundEntityId(1, runtime, "Dealer"));
            SkillAttributeSnapshot snap = runtime.CasterSnapshot;
            if (runtime.isPassiveHost && cooldownModify?.amountFormula)
            {
                ulong dealerId = runtime.RootState.InvolvedEntityDic.TryGetValue("Dealer", out var id) ? id : 0;
                snap = runtime.ResolvePassiveActionSnapshot(passiveSnapshotMode, dealerId, GameManager.GetEntityByRuntimeId(dealerId));
            }
            float amount = cooldownModify?.amountFormula ? cooldownModify.amountFormula.EvaluateWithAttributes(runtime.RootState, snap) :
                inputPort[2].connectedNodes.Count == 0 ? 1f : GetVariableValue(inputPort[2].connectedNodes[0], runtime);
            SkillCooldownService.ModifyCooldown(GameSkillPaths.Current?.cooldownCatalog, target, cooldownModify, amount,
                runtime.EventKey.With("cdMod").With(Uid));
        }
    }
}
