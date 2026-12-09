using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Presentation only. Both canvases share the same projection, clipping and
    // input capture. Never scans assets, alters nodes, or triggers a build.
    internal sealed class ABGraphMinimap
    {
        struct Mark { internal Rect rect; internal bool selected; }
        struct CommentMark { internal Rect rect; internal Color color; internal bool selected; }
        struct Link { internal Vector2 from, to; }
        readonly List<Mark> nodes = new List<Mark>();
        readonly List<CommentMark> comments = new List<CommentMark>();
        readonly List<Link> edges = new List<Link>();
        readonly string preference;
        Rect bounds, canvas, worldBounds;
        Vector2 dragStart, panStart;
        float scale;
        Vector2 offset;
        int control;
        bool hasBounds, dragging;
        internal bool Visible { get; private set; }
        internal bool PanChanged { get; private set; }
        internal Rect Panel { get; private set; }
        internal Rect Content { get; private set; }
        internal Rect Toggle { get; private set; }
        internal Rect Close { get; private set; }
        internal Rect Viewport { get; private set; }
        internal float Scale => scale;

        internal ABGraphMinimap(string preference)
        { this.preference = preference; Visible = EditorPrefs.GetBool(preference, true); }

        internal void SetVisible(bool value)
        { Visible = value; EditorPrefs.SetBool(preference, value); if (!value) Cancel(); }

        internal void Cancel()
        {
            if (control != 0 && GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
            if (control != 0 && GUIUtility.keyboardControl == control) GUIUtility.keyboardControl = 0;
            dragging = false;
        }

        internal void Clear() { nodes.Clear(); comments.Clear(); edges.Clear(); hasBounds = false; }
        internal void AddComment(Rect rect, Color color, bool selected)
        {
            comments.Add(new CommentMark { rect = rect, color = color, selected = selected });
            bounds = hasBounds ? Union(bounds, rect) : rect; hasBounds = true;
        }
        internal void AddNode(Rect rect, bool selected)
        {
            nodes.Add(new Mark { rect = rect, selected = selected });
            bounds = hasBounds ? Union(bounds, rect) : rect; hasBounds = true;
        }
        internal void AddEdge(Vector2 from, Vector2 to) { edges.Add(new Link { from = from, to = to }); }

        internal static Rect Union(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        internal static Rect WorldView(Rect canvas, Vector2 pan, float zoom) => new Rect(-pan / zoom, canvas.size / zoom);
        internal static Rect Intersect(Rect a, Rect b)
        {
            float x = Mathf.Max(a.xMin, b.xMin), y = Mathf.Max(a.yMin, b.yMin);
            return new Rect(x, y, Mathf.Max(0, Mathf.Min(a.xMax, b.xMax) - x), Mathf.Max(0, Mathf.Min(a.yMax, b.yMax) - y));
        }
        internal Vector2 Project(Vector2 point) => offset + point * scale;
        Rect Project(Rect rect) => new Rect(Project(rect.position), rect.size * scale);

        // Called before canvas controls, on every event. Keep this control's ID
        // allocation in the same order for Layout, input and Repaint.
        internal void Prepare(Rect area, Vector2 pan, float zoom)
        {
            control = GUIUtility.GetControlID("ABGraphMinimap".GetHashCode(), FocusType.Keyboard);
            canvas = area;
            Toggle = new Rect(Mathf.Max(area.x, area.xMax - 78), area.y + 6, Mathf.Min(70, area.width), 22);
            float w = Mathf.Min(210, Mathf.Max(0, area.width - 16));
            float h = Mathf.Min(202, Mathf.Max(0, area.height - 70));
            Panel = new Rect(area.xMax - w - 8, area.yMax - h - 32, w, h);
            Close = new Rect(Panel.xMax - 25, Panel.y + 2, 22, 20);
            Content = new Rect(Panel.x + 7, Panel.y + 29, Mathf.Max(0, w - 14), Mathf.Max(0, h - 36));
            if (dragging && GUIUtility.hotControl != control) dragging = false;
            if (!dragging)
            {
                // Include the current viewport, so even a view panned away from
                // all nodes remains findable. Freeze projection during a drag to
                // avoid chasing/rescaling the grabbed rectangle.
                worldBounds = Union(hasBounds ? bounds : new Rect(0, 0, 1, 1), WorldView(canvas, pan, zoom));
                worldBounds = Rect.MinMaxRect(worldBounds.xMin - 30, worldBounds.yMin - 30, worldBounds.xMax + 30, worldBounds.yMax + 30);
                scale = Mathf.Max(.000001f, Mathf.Min(Content.width / Mathf.Max(1, worldBounds.width), Content.height / Mathf.Max(1, worldBounds.height)));
                offset = Content.center - worldBounds.center * scale;
            }
            Viewport = Project(WorldView(canvas, pan, zoom));
        }
        bool HasPanel => Visible && Content.width >= 40 && Content.height >= 20;

        // Returns true when canvas hit-tests/buttons must not see this event.
        internal bool HandleInput(ref Vector2 pan, float zoom, Action beginPan)
        {
            var e = Event.current; PanChanged = false;
            bool over = Toggle.Contains(e.mousePosition) || (HasPanel && Panel.Contains(e.mousePosition));
            if (e.type == EventType.MouseDown && !over && GUIUtility.keyboardControl == control) GUIUtility.keyboardControl = 0;
            if (dragging && GUIUtility.hotControl == control)
            {
                if (e.type == EventType.MouseDrag && e.button == 0)
                { pan = panStart - (e.mousePosition - dragStart) * (zoom / scale); PanChanged = true; e.Use(); }
                else if (e.type == EventType.MouseUp || (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
                { GUIUtility.hotControl = 0; dragging = false; e.Use(); }
                Viewport = Project(WorldView(canvas, pan, zoom));
                return true;
            }
            if (HasPanel && Content.Contains(e.mousePosition) && e.type == EventType.MouseDown && e.button == 0 && GUIUtility.hotControl == 0)
            {
                beginPan?.Invoke();
                if (!Viewport.Contains(e.mousePosition))
                { pan = canvas.size * .5f - (e.mousePosition - offset) * (zoom / scale); PanChanged = true; }
                dragStart = e.mousePosition; panStart = pan; dragging = true;
                GUIUtility.hotControl = GUIUtility.keyboardControl = control;
                Viewport = Project(WorldView(canvas, pan, zoom)); e.Use(); return true;
            }
            if (HasPanel && GUIUtility.keyboardControl == control && e.type == EventType.KeyDown)
            {
                var step = e.keyCode == KeyCode.LeftArrow ? Vector2.right : e.keyCode == KeyCode.RightArrow ? Vector2.left :
                    e.keyCode == KeyCode.UpArrow ? Vector2.up : e.keyCode == KeyCode.DownArrow ? Vector2.down : Vector2.zero;
                if (step != Vector2.zero) { beginPan?.Invoke(); pan += step * (e.shift ? 180 : 60); PanChanged = true; Viewport = Project(WorldView(canvas, pan, zoom)); }
                if (e.keyCode == KeyCode.Escape) GUIUtility.keyboardControl = 0;
                e.Use(); return true;
            }
            if (over && (e.type == EventType.ScrollWheel || e.type == EventType.ContextClick || (e.type == EventType.MouseDown && e.button != 0))) e.Use();
            return over;
        }

        // Draw last, above nodes/edges. Native buttons keep ordinary mouse and
        // keyboard behavior; their events were withheld from the canvas above.
        internal void Draw(Action repaint)
        {
            bool next = GUI.Toggle(Toggle, Visible, "小地图", EditorStyles.miniButton);
            if (next != Visible) { SetVisible(next); repaint(); }
            if (!HasPanel) return;
            EditorGUI.DrawRect(Panel, new Color(.12f, .15f, .19f));
            Border(Panel, new Color(.42f, .48f, .55f), canvas);
            GUI.Label(new Rect(Panel.x + 7, Panel.y + 3, Panel.width - 35, 20), "导航 · 拖框 / 点击定位", EditorStyles.miniLabel);
            if (GUI.Button(Close, new GUIContent("×", "关闭小地图；右上角按钮可重新打开"), EditorStyles.miniButton)) { SetVisible(false); repaint(); return; }
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(Content, new Color(.075f, .095f, .12f));
            foreach (var c in comments)
            {
                var pr = Project(c.rect);
                Fill(pr, new Color(c.color.r, c.color.g, c.color.b, 0.16f), Content);
                Border(pr, c.selected ? new Color(1f, 0.82f, 0.25f, 0.9f) : new Color(c.color.r, c.color.g, c.color.b, 0.55f), Content);
            }
            foreach (var edge in edges) ABGraphLineDrawing.Draw(Project(edge.from), Project(edge.to), new Color(.3f, .56f, .65f), 1, Content);
            foreach (var node in nodes) Fill(Project(node.rect), node.selected ? new Color(.9f, .7f, .24f) : new Color(.32f, .46f, .56f), Content);
            Fill(Viewport, new Color(1, .8f, .2f, .12f), Content);
            Border(Viewport, new Color(1, .8f, .25f), Content);
            EditorGUIUtility.AddCursorRect(Content, MouseCursor.Pan);
        }
        static void Fill(Rect rect, Color color, Rect clip)
        { var r = Intersect(rect, clip); if (r.width > 0 && r.height > 0) EditorGUI.DrawRect(r, color); }
        static void Border(Rect rect, Color color, Rect clip)
        {
            Fill(new Rect(rect.x, rect.y, rect.width, 2), color, clip);
            Fill(new Rect(rect.x, rect.yMax - 2, rect.width, 2), color, clip);
            Fill(new Rect(rect.x, rect.y, 2, rect.height), color, clip);
            Fill(new Rect(rect.xMax - 2, rect.y, 2, rect.height), color, clip);
        }
    }
}
