using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace ResourceBuildGraph
{
    // Graph-only edits. Never deletes assets, files or bundles.
    internal static class ABOutputBranchEditor
    {
        internal sealed class Input
        {
            internal string id, title;
            internal BuildNodeKind kind;
            internal string[] sourceGuids;
            internal bool locked;
            internal string lockReason;
        }

        internal sealed class Plan
        {
            internal readonly ABBuildGraph graph;
            internal readonly ABGraphSnapshot snapshot;
            internal readonly string outputId;
            internal readonly HashSet<string> inputs, removed;
            internal readonly bool deleteBranches;
            internal readonly int edgeCount, sharedCount;

            internal Plan(ABBuildGraph graph, string outputId, HashSet<string> inputs,
                HashSet<string> removed, bool deleteBranches, int edgeCount, int sharedCount)
            {
                this.graph = graph; this.outputId = outputId; this.inputs = inputs; this.removed = removed;
                this.deleteBranches = deleteBranches; this.edgeCount = edgeCount; this.sharedCount = sharedCount;
                snapshot = new ABGraphSnapshot(graph);
            }
            internal bool Matches(ABBuildGraph current) => current != null && current == graph && snapshot.Matches(current);
            internal bool Removes(BuildEdge edge) => removed.Contains(edge.from) || removed.Contains(edge.to) ||
                (edge.to == outputId && inputs.Contains(edge.from));
        }

        sealed class Topology
        {
            internal readonly Dictionary<string, BuildNode> nodes = new Dictionary<string, BuildNode>();
            internal readonly Dictionary<string, List<string>> incoming = new Dictionary<string, List<string>>();
            internal readonly Dictionary<string, List<string>> outgoing = new Dictionary<string, List<string>>();
            internal Topology(ABBuildGraph graph, string outputId)
            {
                if (graph == null) throw new InvalidOperationException("当前配置已关闭或丢失。");
                if (graph.nodes.Count > 512 || graph.edges.Count > 4096) throw new InvalidOperationException("配置超过安全上限（512 节点 / 4096 连线）。");
                foreach (var node in graph.nodes)
                {
                    if (node == null || string.IsNullOrEmpty(node.id) || nodes.ContainsKey(node.id))
                        throw new InvalidOperationException("节点 ID 为空或重复，请先修复配置。");
                    nodes.Add(node.id, node); incoming.Add(node.id, new List<string>()); outgoing.Add(node.id, new List<string>());
                }
                if (string.IsNullOrEmpty(outputId) || !nodes.TryGetValue(outputId, out var output) || output.kind != BuildNodeKind.Output)
                    throw new InvalidOperationException("目标输出节点已删除或类型已改变，请重新打开批量管理。");
                foreach (var edge in graph.edges)
                {
                    if (edge == null || edge.from == null || edge.to == null || !nodes.ContainsKey(edge.from) || !nodes.ContainsKey(edge.to))
                        throw new InvalidOperationException("配置含有失效连线，请先修复配置。");
                    incoming[edge.to].Add(edge.from); outgoing[edge.from].Add(edge.to);
                }
            }

            internal HashSet<string> Upstream(IEnumerable<string> roots)
            {
                var found = new HashSet<string>(); var pending = new Stack<string>(roots);
                while (pending.Count > 0)
                {
                    string id = pending.Pop();
                    // Output nodes are permanent boundaries, even in a malformed cyclic graph.
                    if (nodes[id].kind == BuildNodeKind.Output || !found.Add(id)) continue;
                    foreach (string parent in incoming[id]) pending.Push(parent);
                }
                return found;
            }
        }

        internal static List<Input> ListInputs(ABBuildGraph graph, string outputId)
        {
            var topology = new Topology(graph, outputId);
            return topology.incoming[outputId].Distinct().Where(id => topology.nodes[id].kind != BuildNodeKind.Output)
                .Select(id =>
                {
                    var node = topology.nodes[id];
                    var upNodes = topology.Upstream(new[] { id }).Select(u => topology.nodes[u]).ToList();
                    var lockedNode = node.collectedLocked ? node : upNodes.FirstOrDefault(u => u.collectedLocked);
                    return new Input
                    {
                        id = id, title = node.title, kind = node.kind,
                        locked = lockedNode != null,
                        lockReason = lockedNode != null ? graph.GetLockProtectReason(lockedNode) : "",
                        sourceGuids = upNodes.SelectMany(upstream => upstream.kind == BuildNodeKind.Source
                            ? upstream.sourceGuids : Enumerable.Empty<string>()).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToArray()
                    };
                }).OrderBy(row => row.title, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.id, StringComparer.Ordinal).ToList();
        }

        internal static Plan Preview(ABBuildGraph graph, string outputId, IEnumerable<string> selectedInputs, bool deleteBranches)
        {
            var topology = new Topology(graph, outputId);
            var selected = new HashSet<string>(selectedInputs ?? Enumerable.Empty<string>());
            var available = new HashSet<string>(topology.incoming[outputId].Where(id => topology.nodes[id].kind != BuildNodeKind.Output));
            if (!selected.IsSubsetOf(available)) throw new InvalidOperationException("所选路径已改变或断开，请刷新列表后重新选择。");
            foreach (string selId in selected)
            {
                var directNode = topology.nodes[selId];
                if (directNode.collectedLocked)
                    throw new InvalidOperationException(graph.GetLockProtectReason(directNode));
                if (deleteBranches)
                {
                    var lockedUp = topology.Upstream(new[] { selId }).Select(u => topology.nodes[u]).FirstOrDefault(u => u.collectedLocked);
                    if (lockedUp != null)
                        throw new InvalidOperationException(graph.GetLockProtectReason(lockedUp));
                }
            }
            var removed = new HashSet<string>(); int shared = 0;
            if (deleteBranches)
            {
                var candidates = topology.Upstream(selected);
                var preserved = new HashSet<string>(); var pending = new Queue<string>();
                foreach (string id in candidates)
                    if (topology.outgoing[id].Any(to => !(to == outputId && selected.Contains(id)) && !candidates.Contains(to)))
                    { preserved.Add(id); pending.Enqueue(id); }
                // Preserve the entire input chain of every node still used outside the deletion set.
                // This includes disconnected branches/other outputs, not only currently active bundles.
                while (pending.Count > 0)
                    foreach (string parent in topology.incoming[pending.Dequeue()])
                        if (candidates.Contains(parent) && preserved.Add(parent)) pending.Enqueue(parent);
                removed.UnionWith(candidates); removed.ExceptWith(preserved); shared = preserved.Count;
            }
            int edges = graph.edges.Count(e => removed.Contains(e.from) || removed.Contains(e.to) || (e.to == outputId && selected.Contains(e.from)));
            return new Plan(graph, outputId, selected, removed, deleteBranches, edges, shared);
        }

        internal static void Apply(ABBuildGraph graph, Plan plan)
        {
            if (plan == null || !plan.Matches(graph)) throw new InvalidOperationException("配置在预览后发生变化，请刷新并重新确认；本次未删除任何内容。");
            if (plan.edgeCount == 0) return;
            string title = plan.deleteBranches ? "批量删除输出接入分支" : "批量断开输出接入连线";
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(title); Undo.RegisterCompleteObjectUndo(graph, title);
            graph.edges.RemoveAll(plan.Removes);
            graph.nodes.RemoveAll(n => plan.removed.Contains(n.id));
            EditorUtility.SetDirty(graph); Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(group);
        }
    }
}
