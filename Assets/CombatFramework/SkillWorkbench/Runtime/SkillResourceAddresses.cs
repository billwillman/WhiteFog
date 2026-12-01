using System;
using System.Collections.Generic;
using System.IO;

namespace SoftKitty
{
    // Shared address metadata. Resolving an address never acquires an asset reference.
    internal sealed class SkillResourceAddresses
    {
        private readonly string[] publishedPaths;
        private Dictionary<string, string> addresses;

        internal SkillResourceAddresses(string[] paths) => publishedPaths = paths;

        internal string Resolve(string path)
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
                var paths = publishedPaths;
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

#endif
        internal static AssetInfo Bundle(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var loader = (NsLib.ResMgr.AssetLoader)ResourceMgr.Instance.AssetLoader;
            path = path.Replace('\\', '/');
            return loader.FindAssetInfo(path) ??
                loader.FindAssetInfo(Utils.FilePathMgr.Instance.WritePath + "/" + path) ??
                loader.FindAssetInfo(WWWFileLoadTask.GetStreamingAssetsPath(true, true) + "/" + path);
        }
    }
}
