using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class CheckUnitTagHandler : Handler
    {
        public CheckUnitTagHandler() { }
        private CheckUnitTagHandler(Handler data) : base(data) { }
        [Preserve] public CheckUnitTagHandler InitHandler(Handler data) => new CheckUnitTagHandler(data);

        public override void Update(GraphRuntimeState state)
        {
            var input = inputPort[0].connectedNodes;
            var unit = input.Count == 0 ? null : input[0].GetEntity(state);
            var query = new UnitTagQuery { guid = StringValues[0], exclude = IntValues[0] == 1, includeChildren = IntValues[1] == 1 };
            SetActive(state, query.Matches(unit));
        }
    }
}
