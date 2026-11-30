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
            string asset = bundle.assets.FirstOrDefault();
            if (string.IsNullOrEmpty(asset)) return string.IsNullOrEmpty(label) ? bundle.name : label;
            string directory = (Path.GetDirectoryName(asset) ?? "").Replace('\\', '/');
            if (label.StartsWith("dir:", StringComparison.Ordinal))
            {
                string group = label.Substring(4), suffix = ":" + directory;
                if (group.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) group = group.Substring(0, group.Length - suffix.Length);
                string leaf = Path.GetFileName(directory);
                return group.Equals(leaf, StringComparison.OrdinalIgnoreCase) ? group : group + " / " + leaf;
            }
            string context = directory.Split('/').Reverse().FirstOrDefault(p => !Guid.TryParseExact(p, "N", out _) && p != "Assets" && p != "Resources");
            return (string.IsNullOrEmpty(context) ? "" : context + " / ") + Path.GetFileName(asset);
        }

        public static string Kind(PlannedBundle bundle, BuildPlan plan)
        {
            if ((bundle.label ?? "").StartsWith("group:", StringComparison.Ordinal)) return "集合包";
            if ((bundle.label ?? "").StartsWith("count:", StringComparison.Ordinal)) return "数量分包";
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
