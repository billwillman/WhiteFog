using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class PassiveConditionAssetHandler : Handler
    {
        public PassiveConditionAssetHandler() { }
        private PassiveConditionAssetHandler(Handler data) : base(data) { }
        [Preserve] public PassiveConditionAssetHandler InitHandler(Handler data) => new PassiveConditionAssetHandler(data);

        public override void Update(GraphRuntimeState runtime)
        {
            SetActive(runtime, runtime.isPassiveHost && passiveConditionAsset && passiveConditionAsset.Evaluate(
                in runtime.passiveContext, runtime.RootState.GetInvolvedEntity("Dealer"), runtime.RootState.GetInvolvedEntity("Target")));
        }
    }
}
