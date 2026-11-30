using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABDependencyGraphView
    {
        internal readonly ABDependencyGraphModel model = new ABDependencyGraphModel();
        internal readonly ABGraphMinimap minimap = new ABGraphMinimap("ResourceBuildGraph.Minimap.Dependencies");
        Vector2 pan = new Vector2(24, 24);
        float zoom = 1;
        bool needsFit = true;
        string dragging;
        Rect canvas;
        GUIStyle titleStyle, smallStyle, buttonStyle;
        internal float Zoom => zoom;
        internal Vector2 Pan => pan;
        internal Rect Canvas => canvas;
        internal void SetPlan(BuildPlan plan, bool reverse, string root)
        { if (model.SetPlan(plan, reverse, root)) { minimap.Cancel(); needsFit = true; dragging = null; } }
        internal void Collapse() { minimap.Cancel(); model.Collapse(); needsFit = true; }
        internal Rect NodeRect(ABDependencyGraphModel.Node node) => new Rect(pan + node.position * zoom, ABDependencyGraphModel.NodeSize * zoom);
        internal Rect WindowNodeRect(ABDependencyGraphModel.Node node) { var r = NodeRect(node); r.position += canvas.position; return r; }
        internal void ZoomAt(Vector2 point, float value)
        {
            value = Mathf.Clamp(value, .15f, 1.6f);
            pan = point - (point - pan) * (value / zoom); zoom = value;
        }
        void Fit(Vector2 size, float minimum)
        {
            var bounds = model.Bounds();
            zoom = Mathf.Clamp(Mathf.Min(Mathf.Max(1, size.x - 40) / bounds.width, Mathf.Max(1, size.y - 40) / bounds.height), minimum, 1);
            pan = new Vector2(20, 20) - bounds.position * zoom;
            needsFit = false;
        }

        // Returns a selection after closing the GUI group; caller can safely ExitGUI
        // before changing the variable-height GUILayout details panel.
        internal string OnGUI(Rect area, string selected, System.Action repaint)
        {
            var toolbar = new Rect(area.x, area.y, area.width, 26);
            GUI.Box(toolbar, GUIContent.none, EditorStyles.toolbar);
            canvas = new Rect(area.x, area.y + 28, area.width, Mathf.Max(0, area.height - 52));
            if (GUI.Button(new Rect(toolbar.x + 4, toolbar.y + 3, 50, 20), "适配", EditorStyles.toolbarButton)) { Fit(canvas.size, .15f); repaint(); }
            if (GUI.Button(new Rect(toolbar.x + 58, toolbar.y + 3, 50, 20), "100%", EditorStyles.toolbarButton)) { ZoomAt(canvas.size * .5f, 1); repaint(); }
            if (GUI.Button(new Rect(toolbar.x + 112, toolbar.y + 3, 74, 20), "重新布局", EditorStyles.toolbarButton)) { model.Arrange(); needsFit = true; repaint(); }
            GUI.Label(new Rect(toolbar.x + 194, toolbar.y + 4, Mathf.Max(0, toolbar.width - 200), 18), model.Nodes.Count + " 个节点 · " + model.Edges.Count + " 条线 · " + Mathf.RoundToInt(zoom * 100) + "%", EditorStyles.miniLabel);
            GUI.Label(new Rect(area.x + 4, area.yMax - 22, Mathf.Max(0, area.width - 8), 20), model.Limited ? "显示已限流：240 节点 / 1200 连线。请选中包作根，或在资源明细中搜索。" : "拖节点调整位置 · 拖空白/中键平移 · 滚轮缩放 · 点击展开按钮查看下一级", EditorStyles.miniLabel);
            if (canvas.height <= 0) return null;
            if (needsFit) Fit(canvas.size, .65f);
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true, clipping = TextClipping.Clip };
                smallStyle = new GUIStyle(EditorStyles.miniLabel);
                buttonStyle = new GUIStyle(EditorStyles.miniButton);
                titleStyle.normal.textColor = Color.white; smallStyle.normal.textColor = new Color(.8f, .85f, .9f);
            }
            int control = GUIUtility.GetControlID("ABDependencyNodes".GetHashCode(), FocusType.Passive);
            string picked = null;
            GUI.BeginGroup(canvas);
            try
            {
                var viewport = new Rect(Vector2.zero, canvas.size);
                minimap.Clear();
                foreach (var node in model.Nodes) minimap.AddNode(new Rect(node.position, ABDependencyGraphModel.NodeSize), node.bundle.name == selected);
                foreach (var edge in model.Edges) minimap.AddEdge(edge.from.position + new Vector2(ABDependencyGraphModel.NodeSize.x, ABDependencyGraphModel.NodeSize.y * .5f), edge.to.position + new Vector2(0, ABDependencyGraphModel.NodeSize.y * .5f));
                minimap.Prepare(viewport, pan, zoom);
                bool minimapInput = minimap.HandleInput(ref pan, zoom, null);
                if (minimap.PanChanged) repaint();
                EditorGUI.DrawRect(viewport, new Color(.09f, .115f, .145f));
                if (Event.current.type == EventType.Repaint)
                {
                    for (float x = pan.x % 28; x < canvas.width; x += 28) EditorGUI.DrawRect(new Rect(x, 0, 1, canvas.height), new Color(1, 1, 1, .035f));
                    for (float y = pan.y % 28; y < canvas.height; y += 28) EditorGUI.DrawRect(new Rect(0, y, canvas.width, 1), new Color(1, 1, 1, .035f));
                    foreach (var edge in model.Edges)
                    {
                        var from = NodeRect(edge.from); var to = NodeRect(edge.to);
                        if (!Rect.MinMaxRect(Mathf.Min(from.x, to.x) - 100, Mathf.Min(from.y, to.y) - 24, Mathf.Max(from.xMax, to.xMax) + 100, Mathf.Max(from.yMax, to.yMax)).Overlaps(viewport)) continue;
                        bool active = edge.from.bundle.name == selected || edge.to.bundle.name == selected;
                        DrawEdge(from, to, active ? new Color(1, .8f, .28f) : new Color(.38f, .68f, .8f, string.IsNullOrEmpty(selected) ? .85f : .5f), viewport);
                    }
                }
                titleStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(13 * zoom));
                smallStyle.fontSize = buttonStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(11 * zoom));
                foreach (var node in model.Nodes)
                {
                    var r = NodeRect(node); if (!r.Overlaps(viewport)) continue;
                    bool active = node.bundle.name == selected, shared = node.users > 1;
                    EditorGUI.DrawRect(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), active ? new Color(1, .78f, .23f) : new Color(.26f, .35f, .42f));
                    EditorGUI.DrawRect(r, new Color(.15f, .19f, .24f));
                    EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 25 * zoom), shared ? new Color(.44f, .33f, .16f) : new Color(.19f, .32f, .43f));
                    GUI.Label(Local(r, 9, 3, 224, 20), node.kind + (shared ? " · 共享依赖" : ""), smallStyle);
                    GUI.Label(Local(r, 9, 29, 224, 36), new GUIContent(node.title, node.tooltip), titleStyle);
                    GUI.Label(Local(r, 9, 65, 224, 18), node.bundle.assets.Count + " 资源  ·  " + node.bundle.dependencies.Count + " 依赖  ·  " + node.users + " 引用", smallStyle);
                    int count = model.NextCount(node.bundle.name);
                    using (new EditorGUI.DisabledScope(minimapInput))
                        if (count > 0 && GUI.Button(Local(r, 9, 85, 224, 17), model.Expanded(node.bundle.name) ? "− 收起关系" : "+ 展开 " + count + " 个关联包", buttonStyle))
                        { dragging = null; GUIUtility.hotControl = 0; model.Toggle(node.bundle.name); repaint(); break; }
                    EditorGUI.DrawRect(new Rect(r.x - 3, r.center.y - 3, 6, 6), Color.cyan);
                    EditorGUI.DrawRect(new Rect(r.xMax - 3, r.center.y - 3, 6, 6), Color.yellow);
                }
                var e = Event.current;
                if (!minimapInput && e.type == EventType.ScrollWheel && viewport.Contains(e.mousePosition))
                { ZoomAt(e.mousePosition, zoom * (e.delta.y > 0 ? .9f : 1.1f)); e.Use(); repaint(); }
                if (!minimapInput && e.type == EventType.MouseDown && viewport.Contains(e.mousePosition) && (e.button == 0 || e.button == 2))
                {
                    dragging = null;
                    if (e.button == 0)
                        for (int i = model.Nodes.Count - 1; i >= 0; --i)
                            if (NodeRect(model.Nodes[i]).Contains(e.mousePosition)) { picked = dragging = model.Nodes[i].bundle.name; break; }
                    GUIUtility.hotControl = control; GUI.FocusControl(null); e.Use(); repaint();
                }
                if (!minimapInput && e.type == EventType.MouseDrag && GUIUtility.hotControl == control)
                {
                    var node = model.FindVisible(dragging);
                    if (node != null) node.position += e.delta / zoom; else pan += e.delta;
                    e.Use(); repaint();
                }
                if (e.type == EventType.MouseUp && GUIUtility.hotControl == control)
                { GUIUtility.hotControl = 0; dragging = null; e.Use(); repaint(); }
                minimap.Draw(repaint);
            }
            finally { GUI.EndGroup(); }
            return picked;
        }
        Rect Local(Rect r, float x, float y, float w, float h) => new Rect(r.x + x * zoom, r.y + y * zoom, w * zoom, h * zoom);
        static void DrawEdge(Rect from, Rect to, Color color, Rect viewport)
        {
            if (from == to)
            {
                var a0 = new Vector2(from.xMax, from.center.y); var b0 = new Vector2(from.xMax + 24, from.center.y);
                var c0 = new Vector2(b0.x, from.y - 18); var d0 = new Vector2(from.center.x, c0.y); var end = new Vector2(d0.x, from.y);
                ABGraphLineDrawing.Draw(a0, b0, color, 2, viewport); ABGraphLineDrawing.Draw(b0, c0, color, 2, viewport);
                ABGraphLineDrawing.Draw(c0, d0, color, 2, viewport); ABGraphLineDrawing.Draw(d0, end, color, 2, viewport);
                ABGraphLineDrawing.Draw(end, end + new Vector2(-4, -8), color, 2, viewport); ABGraphLineDrawing.Draw(end, end + new Vector2(4, -8), color, 2, viewport);
                return;
            }
            float sign = to.center.x > from.center.x ? 1 : -1;
            Vector2 a = new Vector2(sign > 0 ? from.xMax : from.x, from.center.y), b = new Vector2(sign > 0 ? to.x : to.xMax, to.center.y);
            float tangent = Mathf.Clamp(Mathf.Abs(b.x - a.x) * .5f, 35, 100);
            var c = a + Vector2.right * sign * tangent; var d = b - Vector2.right * sign * tangent;
            Vector2 previous = a;
            for (int i = 1; i <= 24; i++)
            {
                float t = i / 24f, u = 1 - t;
                Vector2 point = u * u * u * a + 3 * u * u * t * c + 3 * u * t * t * d + t * t * t * b;
                ABGraphLineDrawing.Draw(previous, point, color, 2, viewport); previous = point;
            }
            ABGraphLineDrawing.Draw(b, b + new Vector2(-sign * 8, -4), color, 2, viewport);
            ABGraphLineDrawing.Draw(b, b + new Vector2(-sign * 8, 4), color, 2, viewport);
        }
    }
}
