using System;
using System.Collections.Generic;
using System.Linq;

namespace ResourceBuildGraph
{
    // Presentation only. Never scans assets or changes the graph/packing rules.
    internal static class ABPackRulePresentation
    {
        internal const string DirectoryLabel = "每目录一个 AB（仅直属资源，子目录独立）";
        internal const string CountLabel = "每 N 个资源一个 AB";
        internal const string SubdirectoryLabel = "每个一级子目录一个 AB（省节点）";
        internal static readonly string[] Labels = { "单文件一个 AB", DirectoryLabel, "集合合为一个 AB", CountLabel, SubdirectoryLabel };
        internal const string CountHint = "将上游收集并筛选后的资源按完整路径升序排列，每 N 个打为一个 AB，尾包可少于 N 个。只打根目录或包含所有子目录，由资源输入的递归开关决定；开启后各级资源统一计数。自动补齐的依赖另行分包，不占 N 的名额。";
        internal const string DirectoryHint = "每个目录只打包直属资源，子目录独立成包。是否收集子目录，由上游资源输入的递归开关决定；逻辑分组名不会把这些目录合成一个包。";
        internal const string SubdirectoryHintRecursive = "只需 1 个父目录输入节点：父目录下的每个一级子文件夹各自打为 1 个 AB，且该一级子文件夹底下的所有多级子孙资产全部合并进这同一个 AB（不再拆碎）；父目录根下的直属散落文件单独成包。后续新增一级子文件夹会自动独立出包。";
        internal const string SubdirectoryHintDirectOnly = "只需 1 个父目录输入节点：父目录下的每个一级子文件夹各自打为 1 个 AB，但仅打包该一级子文件夹第一层的直属资产（跳过二、三级孙子文件夹内的资产）；父目录根下的直属散落文件单独成包。";
        internal const string ScanHint = "仅读取上游输入的开关，不代表已完成扫描。开关仅对目录生效；单独选入的文件不受影响，收集结果仍经过筛选节点。请到对应资源输入节点修改。";
        internal static string ShortName(PackMode mode) => mode == PackMode.PerDirectory ? "每目录一个 AB" : mode == PackMode.PerSubdirectory ? "每子目录一个 AB" : Labels[(int)mode];
    }

    // One bounded, window-local snapshot. Repaint/pan/zoom reuse the same text.
    internal sealed class ABUpstreamScanSummary
    {
        ABBuildGraph owner;
        ABGraphSnapshot snapshot;
        string selected;
        internal string Heading { get; private set; } = "上游递归扫描：未连接输入";
        internal string Details { get; private set; } = "";
        internal string Text { get; private set; } = "上游递归扫描：未连接输入";
        internal int SourceCount { get; private set; }
        internal int EnabledCount { get; private set; }
        internal int RebuildCount { get; private set; }

        internal bool Refresh(ABBuildGraph graph, string packId)
        {
            if (graph == owner && selected == packId && snapshot != null && snapshot.Matches(graph)) return false;
            owner = graph; selected = packId; snapshot = null;
            SourceCount = EnabledCount = 0; Details = ""; Heading = "上游递归扫描：未连接输入";
            Text = Heading;
            if (graph == null || string.IsNullOrEmpty(packId)) return true;
            try { snapshot = new ABGraphSnapshot(graph); }
            catch (InvalidOperationException ex) { Heading = "上游递归扫描：无法读取"; Details = ex.Message; Text = Heading + "\n" + Details; return true; }
            var parents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var edge in snapshot.edges)
            {
                if (string.IsNullOrEmpty(edge.from) || string.IsNullOrEmpty(edge.to)) continue;
                if (!parents.TryGetValue(edge.to, out var list)) parents.Add(edge.to, list = new List<string>());
                list.Add(edge.from);
            }
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(); pending.Push(packId);
            while (pending.Count > 0)
            {
                string id = pending.Pop(); if (!visited.Add(id)) continue;
                if (parents.TryGetValue(id, out var list)) foreach (string parent in list) pending.Push(parent);
            }
            var sources = snapshot.nodes.Where(n => n != null && n.kind == BuildNodeKind.Source && visited.Contains(n.id))
                .OrderBy(n => n.title, StringComparer.OrdinalIgnoreCase).ThenBy(n => n.id, StringComparer.Ordinal).ToArray();
            SourceCount = sources.Length; EnabledCount = sources.Count(n => n.recursive);
            if (SourceCount > 0)
            {
                Heading = "上游递归扫描：" + (EnabledCount == SourceCount ? "全部开启" : EnabledCount == 0 ? "全部关闭" : "混合") +
                    "（开启 " + EnabledCount + " / 关闭 " + (SourceCount - EnabledCount) + "）";
                Details = string.Join("\n", sources.Select(n => (n.title ?? "资源输入") + " [" + n.id.Substring(0, Math.Min(8, n.id.Length)) + "]：" +
                    (n.recursive ? "开启 · 包含各级子目录" : "关闭 · 仅所选目录直属资源") + (n.sourceGuids.Count == 0 ? "（尚未指定输入）" : "")));
            }
            else Details = "当前分包节点没有接入资源输入；筛选节点之前的输入也会计入。";
            Text = Heading + "\n" + Details;
            RebuildCount++; return true;
        }
    }
}
