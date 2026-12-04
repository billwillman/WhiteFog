using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class TriggerSkillHandler : Handler
    {
        public TriggerSkillHandler() { }
        private TriggerSkillHandler(Handler data) : base(data) { }
        [Preserve] public TriggerSkillHandler InitHandler(Handler data) => new TriggerSkillHandler(data);

        public override void Update(GraphRuntimeState runtime)
        {
            SetActive(runtime, runtime.isPassiveHost && skillFilter?.Matches(runtime.passiveContext) == true);
        }
    }
}
