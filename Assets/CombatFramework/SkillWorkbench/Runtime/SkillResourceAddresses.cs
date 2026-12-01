using System;
using System.IO;

namespace SoftKitty
{
    internal static class SkillResourceAddresses
    {
        // AssetDatabase includes Assets/; the NsLib bundle index starts at Resources/.
        internal static bool TryGetFileName(string path, out string fileName)
        {
            fileName = null;
            if (string.IsNullOrEmpty(path)) return false;
            string name = path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ? path.Substring(7) : path;
            if (!name.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase) ||
                !Path.HasExtension(name) || name.Contains('#') || name.Contains('\\') ||
                name.Contains("//") || name.Contains("/../") || name.Contains("/./")) return false;
            fileName = name;
            return true;
        }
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
