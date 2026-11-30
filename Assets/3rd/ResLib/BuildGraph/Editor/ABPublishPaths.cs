using System;
using System.Linq;

namespace ResourceBuildGraph
{
    // Publishing policy, not a map-specific list. No AssetDatabase or filesystem scans in GUI.
    internal static class ABPublishPaths
    {
        internal const string StreamingRoot = "Assets/StreamingAssets";
        internal const string OrdinaryHint = "勾选只排除普通资产复制；取消勾选不代表自动收集整个目录。父目录排除优先，单文件例外另行校验。StreamingAssets 由独立规则管理，不受这里控制。";
        internal const string ResourcesHint = "Resources（含嵌套目录）：进入 Proj 的运行时 Resources 资源会随 Player 打包，即使没有场景引用。本工具不会因此自动复制源工程全部 Resources；字符串加载所需文件须明确选入。与 AB 同时收集可能重复。Editor 下的 Resources 用于编辑器，不能当作运行时 Resources。";
        internal const string StreamingHint = "此目录不走普通复制或目录排除。只复制下方已启用规则匹配的原始文件；无启用规则就不主动收集原始数据，不是复制整个目录。源可以位于 Assets 下其他目录，目标统一在 StreamingAssets。规则启用不等于预检或复制成功。";
        internal static string Normalize(string path) => (path ?? "").Replace('\\', '/').TrimEnd('/');
        internal static bool Under(string path, string root)
        {
            path = Normalize(path); root = Normalize(root);
            return path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }
        internal static bool IsStreaming(string path) => Under(path, StreamingRoot);
        internal static bool IsPlatformBundle(string path)
        {
            path = Normalize(path);
            if (!IsStreaming(path) || path.Length <= StreamingRoot.Length) return false;
            string first = path.Substring(StreamingRoot.Length + 1).Split('/')[0];
            return new[] { "Windows", "Android", "IOS", "Mac", "Linux", "WebGL", "MiniGame" }.Contains(first, StringComparer.OrdinalIgnoreCase);
        }
        internal static string OrdinaryInputError(string path) => !IsStreaming(path) ? "" :
            IsPlatformBundle(path) ? "平台 AB 目录由本次 AB 构建生成，不复制旧 AB：" + path :
            "StreamingAssets 只能在【原始文件独立管理】中配置，不能作为普通复制输入或单文件例外：" + path;
        internal static string DependencyError(string path) =>
            "Unity 资产依赖指向 StreamingAssets，不能用原始复制代替序列化引用：" + path +
            "。请将 Unity 资产移到该目录之外并修正引用；按路径读取的数据则使用原始文件规则。";
        internal static bool IsRuntimeResources(string path)
        {
            var parts = Normalize(path).Split('/');
            return !IsStreaming(path) && parts.Contains("Resources", StringComparer.OrdinalIgnoreCase) && !parts.Contains("Editor", StringComparer.OrdinalIgnoreCase);
        }
        internal static string FolderHint(string path)
        {
            path = Normalize(path);
            if (IsPlatformBundle(path)) return "平台 AB · 构建生成，不复制旧包";
            if (IsStreaming(path)) return "原始文件 · 独立规则管理";
            if (Under(path, "Packages")) return "包依赖 · 由包配置管理";
            if (Under(path, "ProjectSettings")) return "工程配置 · 发布流程管理";
            if (new[] { "Library", "Temp", "Logs", "UserSettings" }.Any(p => Under(path, p))) return "缓存 / 本地数据 · 不参与发布";
            if (Under(path, "Assets/Editor Default Resources")) return "编辑器按需资源 · 非运行时 Resources";
            if (Under(path, "Assets/Gizmos")) return "编辑器可视化图标 · 非游戏资源入口";
            var parts = path.Split('/');
            if (parts.Contains("Editor", StringComparer.OrdinalIgnoreCase)) return "编辑器 / 构建用途 · 以程序集与实际依赖为准";
            if (IsRuntimeResources(path)) return "Resources · 选入 Proj 后随 Player 打包";
            if (parts.Contains("Plugins", StringComparer.OrdinalIgnoreCase)) return "插件 · 保留导入与平台设置";
            return "";
        }
        internal static int LegacyStreamingExclusions(ABBuildGraph graph) => graph.excludedCopyPaths.Count(IsStreaming);
        internal static int ClearLegacyStreamingExclusions(ABBuildGraph graph) => graph.excludedCopyPaths.RemoveAll(IsStreaming);
    }
}
