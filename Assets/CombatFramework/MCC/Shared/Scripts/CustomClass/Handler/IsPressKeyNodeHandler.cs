using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [Preserve]
    public sealed class IsPressKeyNodeHandler : Handler
    {
        public IsPressKeyNodeHandler() { }
        private IsPressKeyNodeHandler(Handler data) : base(data) { }
        [Preserve] public IsPressKeyNodeHandler InitHandler(Handler data) => new IsPressKeyNodeHandler(data);

        public override void Update(GraphRuntimeState runtime)
        {
            var key = IntValues.Count > 0 ? (KeyCode)IntValues[0] : KeyCode.None;
            SetActive(runtime, key != KeyCode.None && Application.isPlaying && InputProxy.GetKey(key));
        }
    }
}
