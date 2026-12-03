using UnityEngine;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class EntityAliveHandler : Handler
    {
        public EntityAliveHandler() { }
        private EntityAliveHandler(Handler data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public EntityAliveHandler InitHandler(Handler data) => new EntityAliveHandler(data);

        public override void Update(GraphRuntimeState runtime)
        {
            var port = inputPort.Count > 0 ? inputPort[0] : null;
            ulong id = port?.connectedNodes.Count > 0 ? port.connectedNodes[0].GetEntity(runtime)?.RuntimeId ?? 0 : 0;
            var entity = GameManager.GetEntityByRuntimeId(id);
            bool alive = entity != null && GameManager.FindEntityInstance(id) && entity.GetAttributeFloat("chp") > 0f;
            bool deadOrExited = IntValues.Count > 0 && IntValues[0] == 1;
            SetActive(runtime, deadOrExited ? !alive : alive);
        }
    }
}
