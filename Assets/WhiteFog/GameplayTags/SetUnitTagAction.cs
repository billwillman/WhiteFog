using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class SetUnitTagAction : Action
    {
        public SetUnitTagAction() { }
        private SetUnitTagAction(Action data) : base(data) { }
        [Preserve] public SetUnitTagAction InitAction(Action data) => new SetUnitTagAction(data);

        public override void Execute(GraphRuntimeState state)
        {
            UnitGameplayTags.Set(SkillPlayback.ReadEntity(this, 1, state), StringValues[0], IntValues[0] == 1);
        }
    }
}
