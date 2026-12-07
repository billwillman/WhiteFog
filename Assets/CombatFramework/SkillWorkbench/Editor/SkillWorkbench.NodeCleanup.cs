using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        // Execution uses its successors; conditions, entities and values are used by their consumers.
        // Read both ends so a link persisted on just one end of an older graph still protects its nodes.
        private static ILookup<NodeBase, NodeBase> NodeDependencies(Root root, NodeBase[] nodes)
        {
            var byUid = nodes.ToDictionary(n => n.Uid);
            var uses = new HashSet<(NodeBase owner, NodeBase dependency)>();
            foreach (var node in nodes)
            {
                foreach (var port in node.outputPort)
                    foreach (var link in port.uid)
                        if (byUid.TryGetValue(root.GetNodeName(link), out var target))
                            uses.Add(IsExecutionOutput(port) ? (node, target) : (target, node));
                foreach (var port in node.inputPort)
                    foreach (var link in port.uid)
                        if (byUid.TryGetValue(root.GetNodeName(link), out var source))
                            uses.Add(IsExecutionInput(port) ? (source, node) : (node, source));
            }
            return uses.ToLookup(edge => edge.owner, edge => edge.dependency);
        }

        private static bool IsExecutionOutput(PortSetting port) => port.Type == "RootOut" || port.Type == "BranchOutAction";
        private static bool IsExecutionInput(PortSetting port) => port.Type == "ActionIn" || port.Type == "BranchInAction";

        private static HashSet<NodeBase> ReachableNodes(NodeBase start, ILookup<NodeBase, NodeBase> uses)
        {
            var reached = new HashSet<NodeBase>();
            var pending = new Stack<NodeBase>();
            pending.Push(start);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!reached.Add(node)) continue;
                foreach (var dependency in uses[node]) pending.Push(dependency);
            }
            return reached;
        }

        // With a detached node, restrict cleanup to its chain. The toolbar explicitly sweeps the whole skill.
        internal static HashSet<NodeBase> FindOrphanNodes(Root root, NodeBase detached = null)
        {
            var nodes = LayoutNodes(root).ToArray();
            var uses = NodeDependencies(root, nodes);
            var removed = detached == null ? new HashSet<NodeBase>(nodes) : ReachableNodes(detached, uses);
            removed.ExceptWith(ReachableNodes(root, uses));
            return removed;
        }

        private static void RemoveNodes(Root root, HashSet<NodeBase> removed)
        {
            if (removed.Count == 0) return;
            var ids = new HashSet<string>(removed.Select(n => n.Uid));
            foreach (var node in LayoutNodes(root))
                foreach (var port in node.inputPort.Concat(node.outputPort))
                    port.uid.RemoveAll(link => ids.Contains(root.GetNodeName(link)));
            foreach (var group in root.Groups) group.Children.RemoveAll(ids.Contains);
            root.Actions.RemoveAll(removed.Contains);
            root.Branchs.RemoveAll(removed.Contains);
            root.Triggers.RemoveAll(removed.Contains);
            root.ConditionGroups.RemoveAll(removed.Contains);
            root.Handlers.RemoveAll(removed.Contains);
            root.Variables.RemoveAll(removed.Contains);
            root.Maths.RemoveAll(removed.Contains);
            root.Entities.RemoveAll(removed.Contains);
        }

        private static void CleanOrphanNodes(Root root, NodeBase detached) =>
            RemoveNodes(root, FindOrphanNodes(root, detached));

        private void CleanCurrentSkill(Root root)
        {
            var orphans = FindOrphanNodes(root);
            if (orphans.Count > 0) Change(() => RemoveNodes(root, orphans));
            ShowNotification(new GUIContent(orphans.Count == 0 ? "没有游离节点" : $"已清理 {orphans.Count} 个游离节点"));
        }

        private static List<(NodeBase source, int output, int input)> ExecutionLinksTo(Root root, NodeBase node)
        {
            var links = new List<(NodeBase source, int output, int input)>();
            var sources = new NodeBase[] { root }.Concat(root.Actions).Concat(root.Branchs);
            foreach (var source in sources)
                for (int output = 0; output < source.outputPort.Count; output++)
                {
                    var port = source.outputPort[output];
                    if (!IsExecutionOutput(port)) continue;
                    for (int input = 0; input < node.inputPort.Count; input++)
                        if (IsExecutionInput(node.inputPort[input]) &&
                            (port.uid.Contains(node.Uid + "#" + input) || node.inputPort[input].uid.Contains(source.Uid + "#" + output)))
                            links.Add((source, output, input));
                }
            return links;
        }

        private static void Unlink(NodeBase source, int output, NodeBase target, int input)
        {
            source.outputPort[output].uid.RemoveAll(link => link == target.Uid + "#" + input);
            target.inputPort[input].uid.RemoveAll(link => link == source.Uid + "#" + output);
        }

        private static void RemoveExecutionUse(Root root, NodeBase node, (NodeBase source, int output, int input) link)
        {
            if (link.source != null) Unlink(link.source, link.output, node, link.input);
            CleanOrphanNodes(root, node);
        }

        internal static void RemoveAction(Root root, Action action)
        {
            var links = ExecutionLinksTo(root, action);
            if (links.Count <= 1) RemoveExecutionUse(root, action, links.SingleOrDefault());
            else CleanOrphanNodes(root, action);
        }

        private void DrawExecutionRemoval(Root root, NodeBase node)
        {
            var links = ExecutionLinksTo(root, node);
            if (links.Count <= 1)
            {
                if (GUILayout.Button(node is Action ? "移除当前动作" : "移除当前分支"))
                    Change(() => { RemoveExecutionUse(root, node, links.SingleOrDefault()); selection = null; });
                return;
            }
            EditorGUILayout.LabelField($"此节点及下游由 {links.Count} 个上游入口共用（修改参数会同步生效；也可对单条分支拆出独立副本或断开）：", EditorStyles.wordWrappedMiniLabel);
            foreach (var link in links)
            {
                string label = link.source == root ? "施法入口" : link.source.Uid + " · " + link.source.outputPort[link.output].Name;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (link.source != root && GUILayout.Button(new GUIContent("拆出独立副本（仅 " + label + "）",
                        "为该上游分支单独复制一份当前动作及下游子图，方便独立调整数值而不影响其他共用分支。")))
                    {
                        Change(() =>
                        {
                            var split = SplitSharedEventSubtreeForLink(root, node, link);
                            if (split != null) selection = split.Uid;
                        });
                        return;
                    }
                    if (GUILayout.Button("断开 " + label + " → " + node.Uid))
                    {
                        Change(() => RemoveExecutionUse(root, node, link));
                        return;
                    }
                }
            }
        }
    }
}
