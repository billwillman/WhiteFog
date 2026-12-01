using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SoftKitty
{
  
    public enum LoadMethod
    {
        DirectReference,
        Resources,
        Custom
    }

    /// <summary>
    /// Legacy MCC loading contract, retained for serialized settings and custom loader subclasses.
    /// Configure the project's implementation in SoftKitty/Data Settings under Custom Loader.
    /// </summary>
    [System.Obsolete("旧版 MCC AssetLoader 仅用于兼容。请在 SGD_Settings.CustomLoader 绑定项目加载器。", false)]
    [AddComponentMenu("")]
    public class AssetLoader : MonoBehaviour
    {
        protected Dictionary<string, AssetBundle> LoadedBundle = new Dictionary<string, AssetBundle>();
        public Dictionary<string, Texture2D> LoadedIcon = new Dictionary<string, Texture2D>();
        public Dictionary<string, Object> LoadedCustomAsset = new Dictionary<string, Object>();

        private static AssetLoader mInstance;
        public static AssetLoader instance
        {
            get
            {
                if (Application.isPlaying && mInstance) return mInstance;
                var settings = SGD_Settings.Instance;
                var prefab = settings ? settings.CustomLoader : null;
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    if (prefab) return prefab;
                    // Read the shipped MCC prefab without adding a loader to the scene being edited.
                    var path = UnityEditor.AssetDatabase.GUIDToAssetPath("f71070f623a62814c8245fd20066533f");
                    var stock = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (stock) return stock.GetComponent<AssetLoader>();
                    throw new System.InvalidOperationException("Assign an MCC Custom Loader prefab in SoftKitty/Data Settings.");
                }
#endif
                if (!prefab)
                    throw new System.InvalidOperationException("MCC 未配置资源加载器。请在 SoftKitty/Data Settings 的 Custom Loader 中绑定项目加载器预制体。");
                // The stock Demo uses the legacy prefab only for its loading methods.
                // It needs no scene object. Custom subclasses can require Awake/OnDestroy.
                if (prefab.GetType() == typeof(AssetLoader)) return prefab;
                mInstance = Instantiate(prefab);
                return mInstance;
            }
        }

        public virtual T LoadResource<T>(string path) where T : Object => Resources.Load<T>(path);
        public virtual T LoadBuiltinResource<T>(string path) where T : Object => Resources.GetBuiltinResource<T>(path);

        public virtual void PreloadBundle(string _bundlePath) => GetBundle(_bundlePath);

        private AssetBundle GetBundle(string path)
        {
            if (LoadedBundle.TryGetValue(path, out var bundle) && bundle) return bundle;
            bundle = AssetBundle.LoadFromFile(Path.Combine(Application.streamingAssetsPath, path));
            if (bundle) LoadedBundle[path] = bundle;
            else Debug.Log("Failed to load AssetBundle: " + path);
            return bundle;
        }

        public virtual T Load<T>(string _path) where T : Object
        {
            string[] parts = _path?.Split('#');
            if (parts == null || parts.Length < 2)
            {
                Debug.Log("Expected BundleName#ObjectPath, for example IconData#icons/food: " + _path);
                return null;
            }
            var bundle = GetBundle(parts[0]);
            return bundle ? bundle.LoadAsset<T>(parts[1]) : null;
        }

        public virtual T LoadAndInstantiate<T>(string _path) where T : Object
        {
            var asset = Load<T>(_path);
            return asset ? Instantiate(asset) : null;
        }

        public virtual void ReleaseAsset(string _path) { }

        public virtual void ReleaseAllBundles(bool _unloadAllLoadedObjects)
        {
            foreach (var bundle in LoadedBundle.Values)
                if (bundle) bundle.Unload(_unloadAllLoadedObjects);
            LoadedBundle.Clear();
        }

        public virtual void ReleaseAllLoadedAsset()
        {
            LoadedIcon.Clear();
            LoadedCustomAsset.Clear();
        }
    }
}
