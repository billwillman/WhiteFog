using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABNodeSearchPopup : PopupWindowContent
    {
        readonly ABBuildGraphWindow owner;
        readonly ABBuildGraph graph;
        readonly ABRecipeNodeSearch index = new ABRecipeNodeSearch();
        List<ABRecipeNodeSearch.Entry> results = new List<ABRecipeNodeSearch.Entry>();
        string query = "", evaluatedQuery, error;
        int chosen;
        Vector2 scroll;
        bool focusQuery = true;
        const float RowHeight = 48;
        const string QueryControl = "ABRecipeNodeSearch.Query";
        internal Rect QueryRect { get; private set; }
        internal Rect ResultsRect { get; private set; }
        internal IReadOnlyList<ABRecipeNodeSearch.Entry> Results => results;
        internal int Chosen => chosen;

        internal ABNodeSearchPopup(ABBuildGraphWindow owner, ABBuildGraph graph) { this.owner = owner; this.graph = graph; }
        public override Vector2 GetWindowSize() => new Vector2(620, 390);
        public override void OnClose() { owner?.NodeSearchClosed(this); }
        internal void SetQuery(string value) { query = value ?? ""; evaluatedQuery = null; RefreshResults(); editorWindow?.Repaint(); }
        void RefreshResults()
        {
            try
            {
                bool changed = index.Refresh(graph);
                if (!changed && query == evaluatedQuery) return;
                string previousId = chosen < results.Count ? results[chosen].id : null;
                bool sameQuery = query == evaluatedQuery;
                results = index.Find(query); evaluatedQuery = query; error = null;
                chosen = sameQuery ? Math.Max(0, results.FindIndex(e => e.id == previousId)) : 0;
                if (!sameQuery) scroll = Vector2.zero;
            }
            catch (Exception ex) { results.Clear(); chosen = 0; error = ex.Message; }
        }
        internal bool LocateChosen()
        {
            string id = chosen >= 0 && chosen < results.Count ? results[chosen].id : null;
            RefreshResults();
            if (id == null || !results.Exists(r => r.id == id) || owner == null || !owner.LocateRecipeNode(graph, id)) return false;
            GUIUtility.keyboardControl = 0; EditorGUIUtility.editingTextField = false;
            editorWindow?.Close(); owner.Focus(); return true;
        }
        void KeepChoiceVisible()
        {
            float top = chosen * RowHeight;
            if (top < scroll.y) scroll.y = top;
            else if (top + RowHeight > scroll.y + ResultsRect.height) scroll.y = top + RowHeight - ResultsRect.height;
        }
        public override void OnGUI(Rect rect)
        {
            if (owner == null || !owner.IsCurrentGraph(graph)) { editorWindow.Close(); return; }
            RefreshResults();
            QueryRect = new Rect(8, 29, rect.width - 16, 22);
            ResultsRect = new Rect(8, 78, rect.width - 16, Mathf.Max(0, rect.height - 104));
            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Escape) { e.Use(); GUIUtility.keyboardControl = 0; EditorGUIUtility.editingTextField = false; editorWindow.Close(); return; }
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { e.Use(); LocateChosen(); return; }
                if (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow)
                { chosen = Mathf.Clamp(chosen + (e.keyCode == KeyCode.DownArrow ? 1 : -1), 0, Math.Max(0, results.Count - 1)); KeepChoiceVisible(); e.Use(); editorWindow.Repaint(); }
                if ((e.control || e.command) && e.keyCode == KeyCode.F) { focusQuery = true; e.Use(); }
            }
            GUI.Label(new Rect(8, 5, rect.width - 16, 20), "搜索节点 · 名称 / 资源路径 / 逻辑分组 / ID", EditorStyles.boldLabel);
            GUI.SetNextControlName(QueryControl);
            string next = EditorGUI.TextField(QueryRect, query, EditorStyles.toolbarSearchField);
            if (next != query) SetQuery(next);
            if (focusQuery && e.type == EventType.Repaint) { EditorGUI.FocusTextInControl(QueryControl); focusQuery = false; }
            GUI.Label(new Rect(8, 54, rect.width - 16, 20), error ?? (results.Count + " 个匹配节点 · 点击或回车定位（保持当前缩放）"), EditorStyles.miniLabel);
            scroll = GUI.BeginScrollView(ResultsRect, scroll, new Rect(0, 0, Mathf.Max(0, ResultsRect.width - 18), results.Count * RowHeight));
            int picked = -1;
            for (int i = Math.Max(0, (int)(scroll.y / RowHeight)); i < results.Count && i * RowHeight < scroll.y + ResultsRect.height; i++)
            {
                var row = results[i]; var area = new Rect(0, i * RowHeight, Mathf.Max(0, ResultsRect.width - 18), RowHeight - 2);
                if (i == chosen) EditorGUI.DrawRect(area, new Color(.22f, .37f, .49f));
                if (GUI.Button(area, new GUIContent("", row.tooltip), GUIStyle.none)) picked = i;
                GUI.Label(new Rect(6, area.y + 3, area.width - 12, 21), ABBuildGraph.KindName(row.kind) + " · " + row.title + "  [" + row.id.Substring(0, Math.Min(8, row.id.Length)) + "]", EditorStyles.boldLabel);
                GUI.Label(new Rect(6, area.y + 25, area.width - 12, 18), row.detail, EditorStyles.miniLabel);
            }
            GUI.EndScrollView();
            if (results.Count == 0 && error == null) GUI.Label(ResultsRect, "没有匹配节点，请换一个名称或路径关键词。", EditorStyles.centeredGreyMiniLabel);
            GUI.Label(new Rect(8, rect.height - 22, rect.width - 16, 20), "↑↓ 选择 · Enter 定位 · Esc 关闭 · 多个关键词用空格分隔", EditorStyles.miniLabel);
            if (picked >= 0) { chosen = picked; LocateChosen(); }
        }
    }
}
