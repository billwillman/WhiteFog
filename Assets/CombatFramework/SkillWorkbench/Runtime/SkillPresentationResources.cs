using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty
{
    // Legacy getters without a view parameter borrow from a scene-local owner.
    // Runtime UI and effects bind the asset to their actual display object.
    public sealed class SkillPresentationResources : BaseResLoaderAsyncMono
    {
        private static readonly System.Collections.Generic.Dictionary<Scene, SkillPresentationResources> scopes = new();
        private Scene scopeScene;

        internal static BaseResLoaderAsyncMono On(GameObject owner) =>
            owner.TryGetComponent<BaseResLoaderAsyncMono>(out var loader) ? loader : owner.AddComponent<BaseResLoaderAsyncMono>();

        private static bool UseNsLib(out NsLibSkillAssetLoader config)
        {
            var settings = SGD_Settings.Instance;
            config = settings ? settings.CustomLoader as NsLibSkillAssetLoader : null;
            if (config && Application.isPlaying) SkillPreviewResources.EnsureInitialized();
            return config;
        }

        private static T Legacy<T>(string path, LoadMethod method) where T : Object =>
            method == LoadMethod.Custom ? AssetLoader.instance.Load<T>(path) : AssetLoader.instance.LoadResource<T>(path);

        internal static Material MaterialFor(BaseResLoaderAsyncMono owner, string path)
        {
            if (!UseNsLib(out var config)) return Legacy<Material>(path, LoadMethod.Resources);
            Material material = null;
            owner.LoadMaterial(ref material, config.AddressCatalog.Resolve(path));
            return material;
        }

        internal static Texture TextureFor(BaseResLoaderAsyncMono owner, string path, LoadMethod method)
        {
            if (!UseNsLib(out var config)) return Legacy<Texture>(path, method);
            Texture texture = null;
            owner.LoadTexture(ref texture, config.AddressCatalog.Resolve(path));
            return texture;
        }

        internal static GameObject Spawn(string path, Transform parent = null, LoadMethod method = LoadMethod.Resources)
        {
            if (!UseNsLib(out var config))
            {
                var legacy = Legacy<GameObject>(path, method);
                return legacy ? Instantiate(legacy, parent) : null;
            }
            var address = config.AddressCatalog.Resolve(path);
            if (string.IsNullOrEmpty(address)) return null;
            // Instantiate can run user Awake callbacks. Hold the prefab until its instance has taken ownership.
            var prefab = ResourceMgr.Instance.LoadPrefab(address, ResourceCacheType.rctRefAdd);
            if (!prefab) return null;
            try
            {
                var clone = Instantiate(prefab, parent);
                GameObject held = null;
                On(clone).LoadGameObject(ref held, address);
                return clone;
            }
            finally { ResourceMgr.Instance.DestroyObject(prefab); }
        }

        internal static T Read<T>(string path, LoadMethod method) where T : Object
        {
            if (!UseNsLib(out var config)) return Legacy<T>(path, method);
            var address = config.AddressCatalog.Resolve(path);
            if (string.IsNullOrEmpty(address)) return null;
            if (!Application.isPlaying) return ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
            var scene = SceneManager.GetActiveScene();
            if (!scopes.TryGetValue(scene, out var owner) || !owner)
            {
                owner = new GameObject("MCC 表现资源兼容读取").AddComponent<SkillPresentationResources>();
                owner.scopeScene = scene;
                scopes[scene] = owner;
            }
            return owner.ReadHeld<T>(address);
        }

        internal bool ReleaseAudio(string address)
        {
            if (!FindResValue(GetInstanceID(), typeof(AudioClip), out _, address)) return false;
            DestroyResource(GetInstanceID(), typeof(AudioClip), address);
            return true;
        }

        internal T ReadHeld<T>(string address) where T : Object
        {
            if (FindResValue(GetInstanceID(), typeof(T), out var held, address) && held.obj)
                return ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
            var asset = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctRefAdd);
            if (asset) SetResource(GetInstanceID(), asset, typeof(T), address);
            return asset;
        }

        protected override void OnDestroy()
        {
            if (scopes.TryGetValue(scopeScene, out var owner) && owner == this) scopes.Remove(scopeScene);
            base.OnDestroy();
        }
    }
}
