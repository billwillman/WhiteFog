using UnityEngine;

namespace SoftKitty
{
    // Each scene object using a loaded graph owns one acquisition, including a projectile that outlives its reaction.
    [DisallowMultipleComponent]
    internal sealed class HitReactionGraphReference : MonoBehaviour
    {
        private string address;

        internal static void Adopt(GameObject owner, string address)
        {
            if (!owner.TryGetComponent<HitReactionGraphReference>(out var reference))
                reference = owner.AddComponent<HitReactionGraphReference>();
            reference.Release();
            reference.address = address;
            NsLibSkillAssetLoader.BeforeInstanceDestroyed += reference.Release;
        }

        internal static void Retain(GameObject owner, string address)
        {
            if (string.IsNullOrEmpty(address)) return;
            var loader = NsLibSkillAssetLoader.GetOrCreateInstance();
            if (loader && loader.Load<HitReactionGraph>(address)) Adopt(owner, address);
        }

        internal void Release()
        {
            if (address == null) return;
            NsLibSkillAssetLoader.BeforeInstanceDestroyed -= Release;
            NsLibSkillAssetLoader.ReleaseLoadedAsset(address);
            address = null;
        }

        private void OnDestroy() => Release();
    }
}
