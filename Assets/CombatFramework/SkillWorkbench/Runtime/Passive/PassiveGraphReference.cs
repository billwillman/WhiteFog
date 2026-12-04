using UnityEngine;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    internal sealed class PassiveGraphReference : MonoBehaviour
    {
        private string address;
        internal static void Adopt(GameObject host, string address)
        {
            if (!host.TryGetComponent<PassiveGraphReference>(out var lease)) lease = host.AddComponent<PassiveGraphReference>();
            lease.Release();
            lease.address = address;
            NsLibSkillAssetLoader.BeforeInstanceDestroyed += lease.Release;
        }

        internal static void Retain(GameObject host, string address)
        {
            if (string.IsNullOrEmpty(address)) return;
            var loader = NsLibSkillAssetLoader.GetOrCreateInstance();
            if (loader && loader.Load<GraphObject>(address)) Adopt(host, address);
        }

        // Several delayed segments can outlive both the cast host and the projectile that made contact.
        internal static SkillPlayback ForSettlement(SkillPlayback sceneHost, string address, Vector3 point)
        {
            if (string.IsNullOrEmpty(address)) return sceneHost;
            var go = new GameObject("派生技能结算");
            go.transform.SetParent(sceneHost.transform, false);
            go.transform.position = point;
            Retain(go, address);
            var host = go.AddComponent<SkillPlayback>();
            host.RetireAfter(0);
            return host;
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
