using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Pure presentation calculation: no AssetDatabase queries, node/edge edits or
    // asset scans. Calculate everything first so an invalid graph stays untouched.
    internal static class ABRecipeLayout
    {
        internal static readonly Vector2 NodeSize = new Vector2(210, 92);
        const float ColumnStep = 330, RowStep = 140, ComponentGap = 90;

        internal static bool TryCalculate(ABBuildGraph graph, out Dictionary<BuildNode, Vector2> positions, out string error)
        {
            positions = new Dictionary<BuildNode, Vector2>(); error = null;
            if (graph == null || graph.nodes == null || graph.edges == null) { error = "请先选择有效节点配置。"; return false; }
            if (graph.nodes.Count > 512 || graph.edges.Count > 4096) { error = "节点图超过上限（512 节点 / 4096 连线）。"; return false; }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in graph.nodes)
                if (node == null || string.IsNullOrEmpty(node.id) || !ids.Add(node.id) || !Enum.IsDefined(typeof(BuildNodeKind), node.kind))
                { error = "存在无效节点或重复 ID，请先修复配置。"; return false; }
            var commentOrderByNodeId = new Dictionary<string, int>(StringComparer.Ordinal);
            if (graph.comments != null && graph.comments.Count > 0)
            {
                var orderedComments = graph.comments.Where(c => c != null)
                    .OrderBy(c => c.position.y).ThenBy(c => c.position.x).ThenBy(c => c.id, StringComparer.Ordinal).ToList();
                for (int ci = 0; ci < orderedComments.Count; ci++)
                {
                    var box = orderedComments[ci];
                    foreach (var n in graph.GetNodesInsideComment(box))
                    {
                        if (n != null && n.kind != BuildNodeKind.Output && !commentOrderByNodeId.ContainsKey(n.id))
                            commentOrderByNodeId[n.id] = ci;
                    }
                }
            }
            var nodes = graph.nodes
                .OrderBy(n => n.kind)
                .ThenBy(n => n.kind == BuildNodeKind.Output ? (int)n.outputTier : 0)
                .ThenBy(n => n.collectedLocked ? 0 : 1)
                .ThenBy(n => commentOrderByNodeId.TryGetValue(n.id, out int cg) ? cg : int.MaxValue)
                .ThenBy(n => n.title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n.id, StringComparer.Ordinal)
                .ToArray();
            var byId = nodes.Select((n, i) => new { n.id, i }).ToDictionary(n => n.id, n => n.i);
            var incoming = nodes.Select(_ => new List<int>()).ToArray();
            var outgoing = nodes.Select(_ => new List<int>()).ToArray();
            foreach (var edge in graph.edges)
            {
                if (edge == null || edge.from == null || edge.to == null || !byId.TryGetValue(edge.from, out int from) || !byId.TryGetValue(edge.to, out int to) || !ABBuildGraph.CanConnect(nodes[from].kind, nodes[to].kind))
                { error = "存在失效或非法连线，请先修复配置；未修改节点位置。"; return false; }
                if (!outgoing[from].Contains(to)) { outgoing[from].Add(to); incoming[to].Add(from); }
            }
            foreach (var list in incoming) list.Sort();
            foreach (var list in outgoing) list.Sort();
            var remaining = incoming.Select(p => p.Count).ToArray();
            var level = nodes.Select(n => (int)n.kind).ToArray();
            var ready = new Queue<int>(Enumerable.Range(0, nodes.Length).Where(i => remaining[i] == 0));
            int visited = 0;
            while (ready.Count > 0)
            {
                int current = ready.Dequeue(); visited++;
                foreach (int next in outgoing[current])
                {
                    level[next] = Math.Max(level[next], level[current] + 1);
                    if (--remaining[next] == 0) ready.Enqueue(next);
                }
            }
            if (visited != nodes.Length) { error = "连线中存在循环，请先断开循环再重新布局；未修改节点位置。"; return false; }
            // Align all packs/outputs, including branches with different filter depths.
            int packColumn = Enumerable.Range(0, nodes.Length).Where(i => nodes[i].kind == BuildNodeKind.Pack).Select(i => level[i]).DefaultIfEmpty(2).Max();
            for (int i = 0; i < nodes.Length; i++) if (nodes[i].kind == BuildNodeKind.Pack) level[i] = packColumn;
            int outputColumn = Enumerable.Range(0, nodes.Length).Where(i => nodes[i].kind != BuildNodeKind.Output).Select(i => level[i] + 1).DefaultIfEmpty(3).Max();
            for (int i = 0; i < nodes.Length; i++) if (nodes[i].kind == BuildNodeKind.Output) level[i] = Math.Max(3, outputColumn);
            var compactColumns = level.Distinct().OrderBy(i => i).Select((value, index) => new { value, index }).ToDictionary(p => p.value, p => p.index);
            for (int i = 0; i < level.Length; i++) level[i] = compactColumns[level[i]];

            // Separate disconnected components instead of dropping unconnected work.
            var components = new List<List<int>>(); var seen = new bool[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                if (seen[i]) continue;
                var component = new List<int>(); ready.Enqueue(i); seen[i] = true;
                while (ready.Count > 0)
                {
                    int current = ready.Dequeue(); component.Add(current);
                    foreach (int next in incoming[current].Concat(outgoing[current]))
                        if (!seen[next]) { seen[next] = true; ready.Enqueue(next); }
                }
                components.Add(component);
            }
            float offset = 0;
            foreach (var component in components.OrderByDescending(c => c.Any(i => nodes[i].kind == BuildNodeKind.Output)).ThenBy(c => c.Min()))
            {
                var columns = component.GroupBy(i => level[i]).OrderBy(g => g.Key).Select(g => g.OrderBy(i => i).ToList()).ToArray();
                var rank = new float[nodes.Length];
                Action<List<int>> updateRank = column => { for (int i = 0; i < column.Count; i++) rank[column[i]] = (i + .5f) / column.Count; };
                foreach (var column in columns) updateRank(column);
                // Bounded barycentric sweeps reduce crossing in fan-in/fan-out graphs.
                // Ties keep the previous stable order, never dictionary or asset order.
                for (int pass = 0; pass < 6; pass++)
                {
                    bool forward = pass % 2 == 0;
                    foreach (var column in forward ? columns : columns.Reverse())
                    {
                        var neighbours = forward ? incoming : outgoing;
                        var ordered = column.OrderBy(i => neighbours[i].Count == 0 ? rank[i] : neighbours[i].Average(n => rank[n])).ThenBy(i => rank[i]).ThenBy(i => i).ToArray();
                        column.Clear(); column.AddRange(ordered); updateRank(column);
                    }
                }
                var y = new float[nodes.Length];
                foreach (var column in columns)
                {
                    float desiredSum = 0, placedSum = 0, previous = float.NegativeInfinity;
                    for (int row = 0; row < column.Count; row++)
                    {
                        int i = column[row];
                        float desired = incoming[i].Count == 0 ? row * RowStep : incoming[i].Average(n => y[n]);
                        y[i] = Math.Max(desired, previous + RowStep); previous = y[i];
                        desiredSum += desired; placedSum += y[i];
                    }
                    float shift = (desiredSum - placedSum) / column.Count;
                    foreach (int i in column) y[i] += shift;
                }
                float min = component.Min(i => y[i]), max = component.Max(i => y[i]);
                foreach (int i in component) positions.Add(nodes[i], new Vector2(level[i] * ColumnStep, offset + y[i] - min));
                offset += max - min + NodeSize.y + ComponentGap;
            }
            return true;
        }
    }
}
