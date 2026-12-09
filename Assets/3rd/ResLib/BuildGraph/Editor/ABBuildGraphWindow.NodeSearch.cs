using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABBuildGraphWindow
    {
        internal ABNodeSearchPopup nodeSearchPopup;
        internal Rect RecipeSearchButtonRect { get; private set; }
        internal Rect RecipeCanvasRect { get; private set; }
        internal string LocatedRecipeNode { get; private set; }
        double recipeHighlightUntil;

        static Rect SearchButton(Rect canvas) => new Rect(canvas.width >= 280 ? 96 : 8, canvas.width >= 280 ? 6 : 34, Mathf.Min(82, Mathf.Max(0, canvas.width - 16)), 22);
        void CloseNodeSearch()
        {
            var popup = nodeSearchPopup; nodeSearchPopup = null;
            if (popup?.editorWindow != null) popup.editorWindow.Close();
            LocatedRecipeNode = null; recipeHighlightUntil = 0;
        }
        internal void NodeSearchClosed(ABNodeSearchPopup popup) { if (nodeSearchPopup == popup) nodeSearchPopup = null; }
        internal void OpenNodeSearch(Rect anchor)
        {
            if (graph == null || tab != 0) return;
            if (nodeSearchPopup?.editorWindow != null) { nodeSearchPopup.editorWindow.Focus(); return; }
            connecting = dragging = null; recipeMinimap.Cancel();
            nodeSearchPopup = new ABNodeSearchPopup(this, graph);
            PopupWindow.Show(anchor, nodeSearchPopup);
            // Unity may suppress an immediate reopen of the same popup rectangle.
            // Never retain a phantom popup if no native window was created.
            if (nodeSearchPopup?.editorWindow == null) nodeSearchPopup = null;
        }
        void HandleRecipeSearchKeys(ABWindowLayout.Window layout)
        {
            if (graph == null || tab != 0 || Event.current.type != EventType.KeyDown) return;
            var e = Event.current;
            if (e.keyCode != KeyCode.F || e.alt) return;
            if (e.control || e.command)
            {
                var canvas = new Rect(layout.content.x, layout.content.y, Mathf.Max(0, layout.content.width - 330), layout.content.height);
                var anchor = SearchButton(canvas); anchor.position += canvas.position;
                e.Use(); OpenNodeSearch(anchor); return;
            }
            // Do not steal an 'f' being typed in a title/path/inspector field or a drag.
            if (!e.shift && !EditorGUIUtility.editingTextField && GUIUtility.hotControl == 0)
            {
                if (!string.IsNullOrEmpty(selectedNode) && LocateRecipeNode(graph, selectedNode)) e.Use();
                else if (!string.IsNullOrEmpty(selectedComment) && LocateComment(graph, selectedComment)) e.Use();
            }
        }
        internal bool LocateRecipeNode(ABBuildGraph expected, string id)
        {
            if (!IsCurrentGraph(expected) || tab != 0 || string.IsNullOrEmpty(id)) return false;
            var matches = graph.nodes.Where(n => n != null && n.id == id).Take(2).ToArray();
            if (matches.Length != 1) return false; // Deleted / duplicate IDs cannot locate a different node.
            var node = matches[0];
            if (float.IsNaN(graph.zoom) || float.IsInfinity(graph.zoom) || graph.zoom <= 0 ||
                float.IsNaN(node.position.x) || float.IsNaN(node.position.y) || float.IsInfinity(node.position.x) || float.IsInfinity(node.position.y)) return false;
            float noticeHeight = stale && plan != null ? Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent(StaleNotice), Mathf.Max(1, position.width - 12))) : 0;
            var area = ABWindowLayout.Main(position.size, noticeHeight).content;
            var size = new Vector2(area.width - 330, area.height);
            if (size.x <= 0 || size.y <= 0) return false;
            Undo.RecordObject(graph, "定位 AB 节点");
            graph.pan = size * .5f - (node.position + new Vector2(NodeWidth, NodeHeight) * .5f) * graph.zoom;
            selectedComment = null; selectedNodes.Clear(); selectedNodes.Add(id);
            selectedNode = id; connecting = dragging = null; ResetCommentAndMarqueeTransient(); recipeMinimap.Cancel(); inspectorScroll = Vector2.zero;
            LocatedRecipeNode = id; recipeHighlightUntil = EditorApplication.timeSinceStartup + 2;
            EditorUtility.SetDirty(graph); Repaint(); return true;
        }
        void DrawRecipeLocationHighlight(BuildNode node, Rect rect)
        {
            if (node.id != LocatedRecipeNode || EditorApplication.timeSinceStartup >= recipeHighlightUntil) return;
            var color = new Color(1, .8f, .16f, Mathf.Clamp01((float)(recipeHighlightUntil - EditorApplication.timeSinceStartup)));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 3, rect.width, 3), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 3, rect.y, 3, rect.height), color);
        }
    }
}
