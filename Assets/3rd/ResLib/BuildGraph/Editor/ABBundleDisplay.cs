using System;
using System.IO;
using System.Linq;

namespace ResourceBuildGraph
{
    // Presentation only: never change bundle keys, hashes or runtime addresses.
    public static class ABBundleDisplay
    {
        public static string Title(PlannedBundle bundle)
        {
            string label = bundle.label ?? "";
            if (label.StartsWith("group:", StringComparison.Ordinal)) return label.Substring(6);
            if (label.StartsWith("count:", StringComparison.Ordinal))
            {
                int separator = label.LastIndexOf(':');
                return label.Substring(6, separator - 6) + " / 第 " + label.Substring(separator + 1) + " 包";
            }
            string asset = (bundle.assets.FirstOrDefault() ?? "").Replace('\\', '/');
            if (string.IsNullOrEmpty(asset)) return string.IsNullOrEmpty(label) ? bundle.name : label;
            string directory = (Path.GetDirectoryName(asset) ?? "").Replace('\\', '/');
            if (label.StartsWith("dir:", StringComparison.Ordinal) || label.StartsWith("subdir:", StringComparison.Ordinal))
            {
                int prefixLen = label.StartsWith("subdir:", StringComparison.Ordinal) ? 7 : 4;
                string rest = label.Substring(prefixLen);
                int sep = rest.IndexOf(':');
                if (sep > 0)
                {
                    string group = rest.Substring(0, sep);
                    string bucketPath = rest.Substring(sep + 1).TrimEnd('/');
                    if (bucketPath.Length > 0 && asset.Length >= bucketPath.Length && asset.StartsWith(bucketPath, StringComparison.OrdinalIgnoreCase))
                        bucketPath = asset.Substring(0, bucketPath.Length);
                    string leaf = Path.GetFileName(bucketPath);
                    return group.Equals(leaf, StringComparison.OrdinalIgnoreCase) ? group : group + " / " + leaf;
                }
                string fallbackLeaf = Path.GetFileName(directory);
                return rest.Equals(fallbackLeaf, StringComparison.OrdinalIgnoreCase) ? rest : rest + " / " + fallbackLeaf;
            }
            string context = directory.Split('/').Reverse().FirstOrDefault(p => !Guid.TryParseExact(p, "N", out _) && p != "Assets" && p != "Resources");
            return (string.IsNullOrEmpty(context) ? "" : context + " / ") + Path.GetFileName(asset);
        }

        public static string Kind(PlannedBundle bundle, BuildPlan plan)
        {
            if ((bundle.label ?? "").StartsWith("group:", StringComparison.Ordinal)) return "集合包";
            if ((bundle.label ?? "").StartsWith("count:", StringComparison.Ordinal)) return "数量分包";
            if ((bundle.label ?? "").StartsWith("subdir:", StringComparison.Ordinal)) return "子目录包";
            if ((bundle.label ?? "").StartsWith("dir:", StringComparison.Ordinal)) return "目录包";
            if (!bundle.assets.Any(plan.explicitAssets.Contains)) return "依赖包";
            return bundle.scene ? "场景包" : "单资源包";
        }

        public static string Tooltip(PlannedBundle bundle)
        {
            return Title(bundle) + "\nAB：" + bundle.name + "\n" + string.Join("\n", bundle.assets.Take(8)) +
                (bundle.assets.Count > 8 ? "\n…其余资源见右侧详情" : "");
        }
    }
}
