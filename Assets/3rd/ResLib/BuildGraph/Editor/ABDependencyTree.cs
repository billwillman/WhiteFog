using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Tree is expanded lazily: shared dependencies may occur under many parents.
    // Never materialize every possible path through a large dependency DAG.
    public sealed class ABDependencyTree : TreeView
    {
        BuildPlan plan;
        bool reverse;
        string rootBundle;
        Dictionary<string, PlannedBundle> bundles = new Dictionary<string, PlannedBundle>();
        Dictionary<string, List<string>> links = new Dictionary<string, List<string>>();
        readonly Dictionary<string, GUIContent> captions = new Dictionary<string, GUIContent>();
        readonly Dictionary<string, string> kinds = new Dictionary<string, string>();
        readonly Dictionary<string, int> references = new Dictionary<string, int>();
        readonly Dictionary<string, int> ids = new Dictionary<string, int>();
        readonly Dictionary<int, string> rows = new Dictionary<int, string>();
        int nextId = 1, rowCount;
        public Action<string> selected;

        public ABDependencyTree(TreeViewState state) : base(state, Header())
        { showBorder = true; showAlternatingRowBackgrounds = true; rowHeight = 26; columnIndexForTreeFoldouts = 0; Reload(); }
        static MultiColumnHeader Header()
        {
            var names = new[] { "资源包 / 目录", "类型", "资源", "依赖", "被引用" };
            var tips = new[] { "可读名称；悬停查看完整路径及 AB 文件名", "集合包 / 目录包 / 单资源包 / 自动独立依赖包", "包内资源数量", "该包直接依赖多少个包", "多少个包直接引用它（不是资源引用次数）" };
            var columns = new MultiColumnHeaderState.Column[names.Length];
            for (int i = 0; i < columns.Length; i++)
                columns[i] = new MultiColumnHeaderState.Column { headerContent = new GUIContent(names[i], tips[i]), width = i == 0 ? 275 : i == 1 ? 76 : 58,
                    minWidth = i == 0 ? 140 : 45, autoResize = i == 0, allowToggleVisibility = false, canSort = false };
            return new MultiColumnHeader(new MultiColumnHeaderState(columns));
        }
        public void SetPlan(BuildPlan value, bool reversed, string root)
        {
            bool changed = plan != value || reverse != reversed || rootBundle != root;
            if (changed)
            { ids.Clear(); nextId = 1; state.expandedIDs.Clear(); }
            plan = value; reverse = reversed; rootBundle = root;
            bundles = plan == null ? new Dictionary<string, PlannedBundle>() : plan.bundles.ToDictionary(b => b.name);
            links = bundles.Keys.ToDictionary(k => k, k => new List<string>());
            captions.Clear(); kinds.Clear(); references.Clear();
            foreach (var b in bundles.Values)
            {
                captions[b.name] = new GUIContent(ABBundleDisplay.Title(b), ABBundleDisplay.Tooltip(b));
                kinds[b.name] = ABBundleDisplay.Kind(b, plan); references[b.name] = 0;
            }
            foreach (var b in bundles.Values)
                foreach (var dep in b.dependencies)
                    if (bundles.ContainsKey(dep)) { links[reverse ? dep : b.name].Add(reverse ? b.name : dep); references[dep]++; }
            foreach (var list in links.Values) list.Sort(CompareNames);
            Reload();
            if (changed && rootItem.children != null)
            {
                // Show immediate relationships without materializing the entire DAG.
                state.expandedIDs.AddRange(rootItem.children.Where(i => i.hasChildren).Take(64).Select(i => i.id));
                Reload();
            }
        }
        int CompareNames(string a, string b)
        { int c = StringComparer.OrdinalIgnoreCase.Compare(captions[a].text, captions[b].text); return c == 0 ? StringComparer.Ordinal.Compare(a, b) : c; }
        public PlannedBundle FindBundle(string key) { return key != null && bundles.TryGetValue(key, out var bundle) ? bundle : null; }
        public string DisplayTitle(string key) { return key != null && captions.TryGetValue(key, out var caption) ? caption.text : key; }
        public int ReferenceCount(string key) { return references.TryGetValue(key, out var count) ? count : 0; }
        int Id(string path) { if (!ids.TryGetValue(path, out int id)) ids[path] = id = nextId++; return id; }
        protected override TreeViewItem BuildRoot()
        {
            rows.Clear(); rowCount = 0;
            var root = new TreeViewItem(0, -1, "root") { children = new List<TreeViewItem>() };
            if (plan == null) return root;
            IEnumerable<string> roots;
            if (!string.IsNullOrEmpty(rootBundle) && bundles.ContainsKey(rootBundle)) roots = new[] { rootBundle };
            else
            {
                var nonRoots = new HashSet<string>(links.Values.SelectMany(l => l));
                roots = bundles.Keys.Where(k => !nonRoots.Contains(k));
                if (!roots.Any()) roots = bundles.Keys; // Cycles remain inspectable.
            }
            foreach (var key in roots.OrderBy(k => kinds[k] == "集合包" || kinds[k] == "目录包" ? 0 : 1).ThenBy(k => captions[k].text, StringComparer.OrdinalIgnoreCase).ThenBy(k => k, StringComparer.Ordinal))
            { if (rowCount >= 5000) break; root.AddChild(Make(key, key, 0, new HashSet<string>())); }
            if (rowCount >= 5000) root.AddChild(new TreeViewItem(Id("limit"), 0, "达到 5000 行显示上限，请选择单个根包继续查看。"));
            return root;
        }
        TreeViewItem Make(string key, string path, int depth, HashSet<string> ancestors)
        {
            ++rowCount;
            var b = bundles[key]; int id = Id(path); rows[id] = key;
            bool cycle = ancestors.Contains(key);
            var item = new TreeViewItem(id, depth, (cycle ? "[循环] " : "") + captions[key].text);
            item.icon = (b.assets.Count == 1 ? AssetDatabase.GetCachedIcon(b.assets[0]) : null) as Texture2D;
            if (item.icon == null) item.icon = EditorGUIUtility.IconContent("Folder Icon").image as Texture2D;
            if (depth >= 32 && links[key].Count > 0) item.displayName += " [深度上限：可设为根继续查看]";
            if (rowCount >= 5000 && links[key].Count > 0) item.displayName += " [行数上限]";
            if (cycle || depth >= 32 || rowCount >= 5000 || links[key].Count == 0) return item;
            if (!IsExpanded(id)) { item.children = CreateChildListForCollapsedParent(); return item; }
            var next = new HashSet<string>(ancestors) { key };
            foreach (var child in links[key])
            { if (rowCount >= 5000) break; item.AddChild(Make(child, path + "/" + child, depth + 1, next)); }
            return item;
        }
        protected override void RowGUI(RowGUIArgs args)
        {
            if (!rows.TryGetValue(args.item.id, out var key)) { base.RowGUI(args); return; }
            var bundle = bundles[key];
            for (int i = 0; i < args.GetNumVisibleColumns(); i++)
            {
                var cell = args.GetCellRect(i); CenterRectUsingSingleLineHeight(ref cell);
                switch (args.GetColumn(i))
                {
                    case 0:
                        cell.xMin += GetContentIndent(args.item);
                        if (args.item.icon != null) { GUI.DrawTexture(new Rect(cell.x, cell.y, 16, 16), args.item.icon, ScaleMode.ScaleToFit); cell.xMin += 20; }
                        GUI.Label(cell, new GUIContent(args.item.displayName, captions[key].tooltip), EditorStyles.label);
                        break;
                    case 1: GUI.Label(cell, kinds[key], EditorStyles.miniLabel); break;
                    case 2: GUI.Label(cell, bundle.assets.Count.ToString()); break;
                    case 3: GUI.Label(cell, bundle.dependencies.Count.ToString()); break;
                    case 4: GUI.Label(cell, references[key].ToString()); break;
                }
            }
        }
        protected override void ExpandedStateChanged() { Reload(); }
        protected override IList<int> GetAncestors(int id)
        {
            var result = new List<int>();
            string path = ids.FirstOrDefault(p => p.Value == id).Key;
            while (!string.IsNullOrEmpty(path) && path.LastIndexOf('/') >= 0)
            { path = path.Substring(0, path.LastIndexOf('/')); result.Add(Id(path)); }
            return result;
        }
        protected override IList<int> GetDescendantsThatHaveChildren(int id)
        {
            // Unity's default implementation assumes a fully materialized tree and
            // throws for lazy placeholders on Alt-click / ExpandAll / CollapseAll.
            var result = new List<int>(); int visited = 0;
            if (id == 0)
            {
                foreach (var child in rootItem.children)
                    if (rows.TryGetValue(child.id, out var key)) Expandable(key, key, new HashSet<string>(), 0, result, ref visited);
            }
            else
            {
                string path = ids.FirstOrDefault(p => p.Value == id).Key;
                if (path != null)
                {
                    var parts = path.Split('/');
                    Expandable(parts[parts.Length - 1], path, new HashSet<string>(parts.Take(parts.Length - 1)), parts.Length - 1, result, ref visited);
                }
            }
            return result;
        }
        void Expandable(string key, string path, HashSet<string> ancestors, int depth, List<int> result, ref int visited)
        {
            if (++visited > 5000 || depth >= 32 || ancestors.Contains(key) || !links.ContainsKey(key) || links[key].Count == 0) return;
            result.Add(Id(path)); var next = new HashSet<string>(ancestors) { key };
            foreach (var child in links[key])
            { if (visited >= 5000) break; Expandable(child, path + "/" + child, next, depth + 1, result, ref visited); }
        }
        protected override void SelectionChanged(IList<int> selection)
        { if (selection.Count > 0 && rows.TryGetValue(selection[0], out var key)) selected?.Invoke(key); }
        public int VisibleRowCount { get { return GetRows().Count; } }
    }
}
