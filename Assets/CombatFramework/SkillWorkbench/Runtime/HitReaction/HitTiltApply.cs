using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [DefaultExecutionOrder(100)]
    internal sealed class HitTiltApply : MonoBehaviour
    {
        private readonly List<ulong> ids = new();
        private void LateUpdate() => UnitHitBoneTiltDriver.Tick(gameObject.scene.handle, true, ids);
    }
}
