using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABOutputBranchesWindow : EditorWindow
    {
        [SerializeField] ABBuildGraphWindow owner;
        [SerializeField] ABBuildGraph graph;
        [SerializeField] string outputId;
        string search = "", message;
        bool showRemoved;
        Vector2 scroll, removedScroll;
        readonly HashSet<string> selected = new HashSet<string>();
        readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        List<ABOutputBranchEditor.Input> rows;
        ABGraphSnapshot snapshot;
        ABOutputBranchEditor.Plan disconnectPlan, deletePlan;

        internal static ABOutputBranchesWindow Open(ABBuildGraphWindow owner, ABBuildGraph graph, string outputId)
        {
            var window = GetWindow<ABOutputBranchesWindow>(true, "批量管理输出接入路径", true);
            window.minSize = new Vector2(680, 520); window.owner = owner; window.graph = graph; window.outputId = outputId;
            window.search = ""; window.showRemoved = false; window.Refresh(); window.Show(); return window;
        }
        bool Current => owner != null && owner.IsCurrentGraph(graph);
        void OnEnable() { Undo.undoRedoPerformed += Invalidate; }
        void OnDisable() { Undo.undoRedoPerformed -= Invalidate; }
        void Invalidate() { snapshot = null; disconnectPlan = deletePlan = null; Repaint(); }
        void Refresh()
        {
            rows = null; snapshot = null; selected.Clear(); paths.Clear(); disconnectPlan = deletePlan = null; message = null;
            try
            {
                if (!Current) throw new InvalidOperationException("主窗口已切换配置或关闭，请从当前输出节点重新打开。");
                rows = ABOutputBranchEditor.ListInputs(graph, outputId);
                foreach (var row in rows)
                    paths[row.id] = string.Join("\n", row.sourceGuids.Select(g => { string path = AssetDatabase.GUIDToAssetPath(g); return string.IsNullOrEmpty(path) ? "[失效 GUID] " + g : path; }));
                snapshot = new ABGraphSnapshot(graph);
            }
            catch (Exception ex) { message = ex.Message; }
        }
        void RefreshPlans()
        {
            disconnectPlan = deletePlan = null;
            try
            {
                if (!Current || snapshot == null || !snapshot.Matches(graph)) throw new InvalidOperationException("配置已变化，请先刷新列表。");
                disconnectPlan = ABOutputBranchEditor.Preview(graph, outputId, selected, false);
                deletePlan = ABOutputBranchEditor.Preview(graph, outputId, selected, true);
                message = null;
            }
            catch (Exception ex) { message = ex.Message; }
        }
        void OnGUI()
        {
            EditorGUILayout.LabelField("输出节点 · 批量管理接入路径", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("目标配置", graph, typeof(ABBuildGraph), false);
            var output = graph == null ? null : graph.nodes.FirstOrDefault(n => n != null && n.id == outputId);
            EditorGUILayout.LabelField("输出节点", output == null ? "已失效" : output.title);
            EditorGUILayout.HelpBox("按输出节点的直接接入分支选择。仅断开会保留所有节点；删除分支只移除所选路径独占的上游节点。保留输出、共享节点及无关分支，不删除任何资源文件。可整批 Undo / Redo，不自动保存。", MessageType.Info);
            bool fresh = Current && snapshot != null && snapshot.Matches(graph);
            if (!fresh) EditorGUILayout.HelpBox(Current ? "配置已变化或刚刚撤销，请刷新后重新选择。" : "主窗口已切换配置或关闭，请重新打开批量管理。", MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                search = EditorGUILayout.TextField("搜索节点 / 输入路径", search);
                using (new EditorGUI.DisabledScope(!Current)) if (GUILayout.Button("刷新列表", GUILayout.Width(82))) { Refresh(); GUIUtility.ExitGUI(); }
            }
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            if (rows == null) return;
            var visible = rows.Where(r => string.IsNullOrEmpty(search) || (r.title ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.id.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 || paths[r.id].IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            int hiddenSelected = selected.Count - visible.Count(r => selected.Contains(r.id));
            EditorGUILayout.LabelField($"共 {rows.Count} 条接入路径 · 显示 {visible.Count} · 已选 {selected.Count}（筛选外已选 {hiddenSelected}）");
            bool changed = false;
            using (new EditorGUI.DisabledScope(!fresh))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("全选筛选结果")) { foreach (var row in visible.Where(r => !r.locked)) selected.Add(row.id); changed = true; }
                    if (GUILayout.Button("反选筛选结果")) { foreach (var row in visible.Where(r => !r.locked)) if (!selected.Remove(row.id)) selected.Add(row.id); changed = true; }
                    if (GUILayout.Button("全不选")) { selected.Clear(); changed = true; }
                }
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(100), GUILayout.ExpandHeight(true));
                foreach (var row in visible)
                {
                    string label = (row.locked ? "🔒 [收集锁定·禁止删除] " : "") + row.title + "  · " + ABBuildGraph.KindName(row.kind) + " [" + row.id.Substring(0, Math.Min(8, row.id.Length)) + "]";
                    using (new EditorGUI.DisabledScope(row.locked))
                    {
                        bool old = selected.Contains(row.id), next = EditorGUILayout.ToggleLeft(new GUIContent(label, row.locked ? row.lockReason : paths[row.id]), old);
                        if (old != next && !row.locked) { if (next) selected.Add(row.id); else selected.Remove(row.id); changed = true; }
                    }
                    if (row.locked)
                        EditorGUILayout.HelpBox("登录运行收集锁定的必需路径，不允许断开或删除。", MessageType.None);
                    string[] lines = paths[row.id].Split('\n');
                    EditorGUILayout.LabelField(lines.Length == 0 || string.IsNullOrEmpty(lines[0]) ? "（无资源输入路径）" : lines[0] + (lines.Length > 1 ? $"  …共 {lines.Length} 项，悬停查看" : ""), EditorStyles.miniLabel);
                }
                EditorGUILayout.EndScrollView();
            }
            if (changed) RefreshPlans();
            if (fresh && deletePlan != null && selected.Count > 0)
            {
                EditorGUILayout.LabelField($"仅断开：{disconnectPlan.edgeCount} 条连线；删除分支：{deletePlan.removed.Count} 个节点 / {deletePlan.edgeCount} 条连线，保留 {deletePlan.sharedCount} 个共享上游节点。", EditorStyles.wordWrappedLabel);
                showRemoved = EditorGUILayout.Foldout(showRemoved, "查看将删除的节点", true);
                if (showRemoved)
                {
                    removedScroll = EditorGUILayout.BeginScrollView(removedScroll, GUILayout.Height(95));
                    foreach (var node in graph.nodes.Where(n => deletePlan.removed.Contains(n.id))) EditorGUILayout.LabelField(node.title + " · " + ABBuildGraph.KindName(node.kind));
                    if (deletePlan.removed.Count == 0) EditorGUILayout.LabelField("所有上游节点仍被其他路径使用，本次只断开所选输出连线。");
                    EditorGUILayout.EndScrollView();
                }
            }
            using (new EditorGUI.DisabledScope(!fresh || selected.Count == 0 || disconnectPlan == null || deletePlan == null))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("仅断开所选连线", GUILayout.Height(28))) Confirm(false);
                if (GUILayout.Button("删除所选独占分支", GUILayout.Height(28))) Confirm(true);
            }
        }
        void Confirm(bool deleteBranches)
        {
            var plan = deleteBranches ? deletePlan : disconnectPlan;
            if (!Current || plan == null || !plan.Matches(graph)) { message = "配置已变化，请刷新后重新选择。"; return; }
            string action = deleteBranches ? "删除所选独占分支" : "仅断开所选连线";
            string names = string.Join("\n", rows.Where(r => selected.Contains(r.id)).Take(10).Select(r => "• " + r.title));
            string warning = $"已选 {selected.Count} 条路径，将移除 {plan.removed.Count} 个节点、{plan.edgeCount} 条连线。\n\n{names}" +
                (selected.Count > 10 ? "\n…其余所选路径" : "") + "\n\n保留输出节点及其他分支所需节点，不删除磁盘资源。支持一次 Undo。";
            if (!EditorUtility.DisplayDialog(action, warning, action, "取消")) return;
            try
            {
                if (!Current) throw new InvalidOperationException("主窗口配置已切换，本次未操作。");
                ABOutputBranchEditor.Apply(graph, plan);
                owner.OutputBranchesChanged(graph, outputId);
                Refresh(); message = $"已移除 {plan.removed.Count} 个节点、{plan.edgeCount} 条连线；源资源未删除。可 Undo，配置尚未保存。";
            }
            catch (Exception ex) { message = ex.Message; }
            GUIUtility.ExitGUI();
        }
    }
}
