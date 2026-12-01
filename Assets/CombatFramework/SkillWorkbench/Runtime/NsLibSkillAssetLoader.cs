using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoftKitty
{
    public sealed class NsLibSkillAssetLoader : AssetLoader
    {
        // MCC stores extensionless Resources keys. NsLib's bundle index uses full filenames.
        [SerializeField, HideInInspector] private string[] resourcePaths = Array.Empty<string>();
        private Dictionary<string, string> addresses;
        private readonly Dictionary<string, List<Object>> retained = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PreloadedAsset> preloadedAssets = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<PreloadedAsset> PreloadedAssets => preloadedAssets.Values;

        public readonly struct PreloadedAsset
        {
            public readonly string BundlePath;
            public readonly string Address;
            public readonly Object Asset;

            internal PreloadedAsset(string bundlePath, string address, Object asset)
            {
                BundlePath = bundlePath;
                Address = address;
                Asset = asset;
            }
        }

        private void Awake() => SkillPreviewResources.EnsureInitialized();

        private string Resolve(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Replace('\\', '/');
            int separator = path.IndexOf('#');
            if (separator >= 0)
            {
                var bundle = Bundle(path.Substring(0, separator));
                if (bundle == null || !bundle.HasChildFiles()) return null;
                string key = path.Substring(separator + 1);
                string match = null;
                var files = bundle.GetSubFilesIter();
                while (files.MoveNext())
                {
                    string file = files.Current;
                    string stem = Path.ChangeExtension(file, null);
                    if (!file.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase) &&
                        !stem.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                        !stem.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase)) continue;
                    if (match != null) return null;
                    match = file;
                }
                return match;
            }
            // NsLib's published index stores Assets-relative filenames including the extension.
            if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return path.Substring("Assets/".Length);
            if (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)) return path;
            if (addresses == null)
            {
                addresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
#if UNITY_EDITOR
                var paths = CollectResourcePaths();
#else
                var paths = resourcePaths;
#endif
                foreach (string file in paths)
                {
                    const string marker = "/Resources/";
                    int start = file.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase) + marker.Length;
                    string key = Path.ChangeExtension(file.Substring(start), null);
                    // Conflicting short keys must use a full address.
                    if (addresses.ContainsKey(key)) addresses[key] = null;
                    else addresses.Add(key, file.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ? file.Substring(7) : file);
                }
            }
            if (addresses.TryGetValue(path, out var result)) return result;
            return !string.IsNullOrEmpty(ResourceMgr.Instance.GetAssetBundleFileName(path)) ? path : null;
        }

#if UNITY_EDITOR
        public static string[] CollectResourcePaths()
        {
            var paths = Array.FindAll(UnityEditor.AssetDatabase.GetAllAssetPaths(), path =>
                path.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0 &&
                !UnityEditor.AssetDatabase.IsValidFolder(path) &&
                UnityEditor.AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(UnityEditor.MonoScript));
            Array.Sort(paths, StringComparer.Ordinal);
            return paths;
        }

        private void OnEnable() => UnityEditor.EditorApplication.projectChanged += InvalidateAddresses;
        private void OnDisable()
        {
            UnityEditor.EditorApplication.projectChanged -= InvalidateAddresses;
            if (!Application.isPlaying) ReleaseAllBundles(false);
        }
        private void InvalidateAddresses() => addresses = null;
#endif

        private static AssetInfo Bundle(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var loader = (NsLib.ResMgr.AssetLoader)ResourceMgr.Instance.AssetLoader;
            path = path.Replace('\\', '/');
            return loader.FindAssetInfo(path) ??
                loader.FindAssetInfo(Utils.FilePathMgr.Instance.WritePath + "/" + path) ??
                loader.FindAssetInfo(WWWFileLoadTask.GetStreamingAssetsPath(true, true) + "/" + path);
        }

        public override T LoadResource<T>(string path) => Load<T>(path);

        private static class LoadPolicy<T> where T : Object
        {
            // 显式读取文本和按 Object 读取未知类型时，都要保留文本的读取策略。
            internal static readonly bool CanReturnTextAsset = typeof(T).IsAssignableFrom(typeof(TextAsset));
        }

        public override T Load<T>(string path)
        {
            string address = Resolve(path);
            if (address == null) return null;
            if (!Application.isPlaying)
                return ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
            if (retained.TryGetValue(address, out var assets))
                foreach (var item in assets)
                    if (item is T existing && existing) return existing;

            if (LoadPolicy<T>.CanReturnTextAsset)
            {
                var candidate = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
                if (!candidate || candidate is TextAsset) return candidate;
            }
            var asset = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctRefAdd);
            if (!asset) return null;
            if (assets == null) retained[address] = assets = new List<Object>();
            assets.Add(asset);
            return asset;
        }

        public override void PreloadBundle(string path)
        {
            var info = Bundle(path);
            if (info == null || !info.HasChildFiles()) return;
            var files = info.GetSubFilesIter();
            while (files.MoveNext())
            {
                string address = files.Current;
                if (preloadedAssets.TryGetValue(address, out var existing) && existing.Asset) continue;
                var asset = ResourceMgr.Instance.Load<Object>(address, ResourceCacheType.rctRefAdd);
                if (asset) preloadedAssets[address] = new PreloadedAsset(info.FileName, address, asset);
            }
        }

        public override void ReleaseAsset(string path)
        {
            var address = Resolve(path);
            if (address == null || !retained.TryGetValue(address, out var assets)) return;
            retained.Remove(address);
            foreach (var asset in assets) Release(asset);
        }

        private static void Release(Object asset)
        {
            if (asset && AssetCacheManager.Instance.FindOrgObjCache(asset) != null)
                ResourceMgr.Instance.DestroyObject(asset);
        }

        public override void ReleaseAllLoadedAsset()
        {
            foreach (var assets in retained.Values)
                foreach (var asset in assets) Release(asset);
            retained.Clear();
            ReleaseAllBundles(false);
            base.ReleaseAllLoadedAsset();
        }

        public override void ReleaseAllBundles(bool unloadAllLoadedObjects)
        {
            foreach (var entry in preloadedAssets.Values) Release(entry.Asset);
            preloadedAssets.Clear();
        }
        private void OnDestroy() => ReleaseAllLoadedAsset();
    }
}
