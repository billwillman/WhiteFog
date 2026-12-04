using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [DefaultExecutionOrder(-100)]
    internal sealed class HitTiltRestore : MonoBehaviour
    {
        private readonly List<ulong> ids = new();
        private void OnDestroy() => UnitHitBoneTiltDriver.ClearScene(gameObject.scene.handle);
        private void Update() => UnitHitBoneTiltDriver.Tick(gameObject.scene.handle, false, ids);
    }
}
