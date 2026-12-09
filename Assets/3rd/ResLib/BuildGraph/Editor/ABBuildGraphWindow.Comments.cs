using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABBuildGraphWindow
    {
        [SerializeField] string selectedComment;
        readonly HashSet<string> selectedNodes = new HashSet<string>(StringComparer.Ordinal);

        string draggingComment;
        string resizingComment;
        readonly List<BuildNode> commentDragNodes = new List<BuildNode>();
        readonly List<BuildCommentBox> commentDragNestedBoxes = new List<BuildCommentBox>();

        bool isMarqueeSelecting;
        bool marqueeAdditive;
        Vector2 marqueeStart, marqueeEnd;
        readonly HashSet<string> marqueeInitialSelection = new HashSet<string>(StringComparer.Ordinal);

        const float ResizeHandlePixels = 16f;

        static readonly (string name, Color color)[] CommentColorPresets =
        {
            ("天青蓝", new Color(0.24f, 0.48f, 0.68f, 1f)),
            ("翡翠绿", new Color(0.20f, 0.56f, 0.42f, 1f)),
            ("琥珀橙", new Color(0.72f, 0.48f, 0.16f, 1f)),
            ("紫罗兰", new Color(0.50f, 0.34f, 0.68f, 1f)),
            ("朱砂红", new Color(0.68f, 0.26f, 0.28f, 1f)),
            ("石墨灰", new Color(0.38f, 0.42f, 0.48f, 1f))
        };

        static Rect CommentAddButton(Rect canvas)
        {
            if (canvas.width < 370f) return Rect.zero;
            return new Rect(184f, 6f, Mathf.Min(92f, Mathf.Max(0f, canvas.width - 274f)), 22f);
        }

        void ResetCommentAndMarqueeTransient()
        {
            draggingComment = null;
            resizingComment = null;
            commentDragNodes.Clear();
            commentDragNestedBoxes.Clear();
            isMarqueeSelecting = false;
        }

        void ClearAllSelections()
        {
            selectedNode = null;
            selectedComment = null;
            selectedNodes.Clear();
        }

        internal bool IsNodeSelected(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return false;
            return nodeId == selectedNode || selectedNodes.Contains(nodeId);
        }

        internal IReadOnlyCollection<string> SelectedNodeIds
        {
            get
            {
                if (selectedNodes.Count > 0) return selectedNodes;
                if (!string.IsNullOrEmpty(selectedNode)) return new[] { selectedNode };
                return Array.Empty<string>();
            }
        }

        void ViewChange(string description)
        {
            if (graph == null) return;
            Undo.RecordObject(graph, description);
            EditorUtility.SetDirty(graph);
        }

        Rect CommentRect(BuildCommentBox box)
        {
            return new Rect(graph.pan + box.position * graph.zoom, box.size * graph.zoom);
        }

        Rect CommentHeaderRect(BuildCommentBox box)
        {
            var r = CommentRect(box);
            float hh = Mathf.Min(r.height, ABBuildGraph.CommentHeaderHeight * graph.zoom);
            return new Rect(r.x, r.y, r.width, hh);
        }

        Rect CommentResizeRect(BuildCommentBox box)
        {
            var r = CommentRect(box);
            return new Rect(r.xMax - ResizeHandlePixels, r.yMax - ResizeHandlePixels, ResizeHandlePixels, ResizeHandlePixels);
        }

        bool IsPointOnCommentBorderOrHeader(BuildCommentBox box, Vector2 mousePos)
        {
            var r = CommentRect(box);
            if (!r.Contains(mousePos)) return false;
            if (CommentHeaderRect(box).Contains(mousePos) || CommentResizeRect(box).Contains(mousePos)) return true;
            const float borderHit = 6f;
            return mousePos.x <= r.x + borderHit || mousePos.x >= r.xMax - borderHit ||
                   mousePos.y <= r.y + borderHit || mousePos.y >= r.yMax - borderHit;
        }

        void RegisterCommentsInMinimap()
        {
            if (graph.comments == null) return;
            for (int i = 0; i < graph.comments.Count; i++)
            {
                var box = graph.comments[i];
                if (box == null) continue;
                recipeMinimap.AddComment(box.WorldRect, box.color, box.id == selectedComment);
            }
        }

        void DrawCommentsLayer()
        {
            if (graph.comments == null || graph.comments.Count == 0) return;

            for (int i = 0; i < graph.comments.Count; i++)
            {
                var box = graph.comments[i];
                if (box == null) continue;

                var rect = CommentRect(box);
                var header = CommentHeaderRect(box);
                var resize = CommentResizeRect(box);
                bool isSelected = box.id == selectedComment;
                Color baseCol = box.color;

                // Body translucent tint
                EditorGUI.DrawRect(rect, new Color(baseCol.r, baseCol.g, baseCol.b, isSelected ? 0.19f : 0.13f));
                // Header bar
                EditorGUI.DrawRect(header, new Color(baseCol.r * 0.85f, baseCol.g * 0.85f, baseCol.b * 0.85f, isSelected ? 0.68f : 0.46f));

                // Border (highlighted amber when selected, tinted border otherwise)
                Color borderCol = isSelected
                    ? new Color(1f, 0.82f, 0.24f, 0.96f)
                    : new Color(Mathf.Clamp01(baseCol.r + 0.15f), Mathf.Clamp01(baseCol.g + 0.15f), Mathf.Clamp01(baseCol.b + 0.15f), 0.62f);
                float bw = isSelected ? 2f : 1f;
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, bw), borderCol);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - bw, rect.width, bw), borderCol);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, bw, rect.height), borderCol);
                EditorGUI.DrawRect(new Rect(rect.xMax - bw, rect.y, bw, rect.height), borderCol);

                // Location highlight flash if located via F
                if (box.id == LocatedRecipeNode && EditorApplication.timeSinceStartup < recipeHighlightUntil)
                {
                    var flash = new Color(1f, 0.84f, 0.18f, Mathf.Clamp01((float)(recipeHighlightUntil - EditorApplication.timeSinceStartup)));
                    EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3f), flash);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 3f, rect.width, 3f), flash);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3f, rect.height), flash);
                    EditorGUI.DrawRect(new Rect(rect.xMax - 3f, rect.y, 3f, rect.height), flash);
                }

                // Header title + right-side group indicator
                string titleText = string.IsNullOrEmpty(box.title) ? "备注分组" : box.title;
                var titleRect = new Rect(header.x + 10f, header.y + Mathf.Max(2f, (header.height - 20f) * 0.5f), Mathf.Max(40f, header.width - 78f), 20f);
                GUI.Label(titleRect, new GUIContent(titleText, string.IsNullOrEmpty(box.note) ? titleText : (titleText + "\n" + box.note)), EditorStyles.boldLabel);

                if (header.width >= 150f)
                {
                    string modeBadge = box.moveContainedNodes ? "联动" : "仅框";
                    var badgeRect = new Rect(header.xMax - 52f, header.y + Mathf.Max(2f, (header.height - 18f) * 0.5f), 44f, 18f);
                    GUI.Label(badgeRect, new GUIContent(modeBadge, box.moveContainedNodes ? "拖动标题栏时带动框内所有子节点一起移动" : "仅移动备注框本身"), EditorStyles.centeredGreyMiniLabel);
                }

                if (!string.IsNullOrEmpty(box.note) && rect.height > header.height + 26f)
                {
                    var noteRect = new Rect(rect.x + 10f, header.yMax + 4f, Mathf.Max(20f, rect.width - 20f), 18f);
                    GUI.Label(noteRect, box.note, EditorStyles.miniLabel);
                }

                // Bottom-right resize grip lines
                Color gripCol = new Color(1f, 1f, 1f, isSelected ? 0.65f : 0.35f);
                EditorGUI.DrawRect(new Rect(rect.xMax - 11f, rect.yMax - 5f, 7f, 2f), gripCol);
                EditorGUI.DrawRect(new Rect(rect.xMax - 5f, rect.yMax - 11f, 2f, 7f), gripCol);
                EditorGUI.DrawRect(new Rect(rect.xMax - 15f, rect.yMax - 5f, 3f, 2f), gripCol);
                EditorGUI.DrawRect(new Rect(rect.xMax - 5f, rect.yMax - 15f, 2f, 3f), gripCol);

                EditorGUIUtility.AddCursorRect(header, MouseCursor.MoveArrow);
                EditorGUIUtility.AddCursorRect(resize, MouseCursor.ResizeUpLeft);
            }
        }

        void DrawMarqueeOverlay()
        {
            if (!isMarqueeSelecting) return;
            var r = GetMarqueeScreenRect();
            if (r.width < 2f && r.height < 2f) return;
            EditorGUI.DrawRect(r, new Color(0.28f, 0.66f, 0.98f, 0.16f));
            Color border = new Color(0.42f, 0.78f, 1f, 0.92f);
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1.5f), border);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1.5f, r.width, 1.5f), border);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1.5f, r.height), border);
            EditorGUI.DrawRect(new Rect(r.xMax - 1.5f, r.y, 1.5f, r.height), border);
        }

        Rect GetMarqueeScreenRect()
        {
            return Rect.MinMaxRect(
                Mathf.Min(marqueeStart.x, marqueeEnd.x),
                Mathf.Min(marqueeStart.y, marqueeEnd.y),
                Mathf.Max(marqueeStart.x, marqueeEnd.x),
                Mathf.Max(marqueeStart.y, marqueeEnd.y));
        }

        internal BuildCommentBox CreateCommentForSelectionOrPoint(Vector2? fallbackCanvasMousePos = null, string customTitle = null)
        {
            if (graph == null) return null;
            var targetIds = SelectedNodeIds;
            var targetNodes = graph.nodes.Where(n => n != null && targetIds.Contains(n.id)).ToList();

            ViewChange("新建备注分组框");
            BuildCommentBox created;
            if (targetNodes.Count > 0)
            {
                string autoTitle = customTitle;
                if (string.IsNullOrWhiteSpace(autoTitle))
                    autoTitle = SuggestCommentTitleForNodes(targetNodes);
                created = graph.WrapNodesInComment(targetNodes, autoTitle);
            }
            else
            {
                Vector2 canvasPt = fallbackCanvasMousePos ?? new Vector2(Mathf.Max(200f, (position.width - 330f) * 0.5f), Mathf.Max(150f, position.height * 0.4f));
                Vector2 worldCenter = (canvasPt - graph.pan) / graph.zoom;
                Vector2 defaultSize = new Vector2(480f, 240f);
                created = graph.AddComment(new Rect(worldCenter - defaultSize * 0.5f, defaultSize), string.IsNullOrWhiteSpace(customTitle) ? "备注分组" : customTitle);
            }

            selectedComment = created.id;
            selectedNode = null;
            selectedNodes.Clear();
            connecting = dragging = null;
            ResetCommentAndMarqueeTransient();
            inspectorScroll = Vector2.zero;
            Repaint();
            return created;
        }

        static string SuggestCommentTitleForNodes(List<BuildNode> nodes)
        {
            if (nodes == null || nodes.Count == 0) return "备注分组";
            if (nodes.Count == 1) return string.IsNullOrWhiteSpace(nodes[0].title) ? "备注分组" : nodes[0].title;
            // Detect common suffix like "_MCC" or prefix across selected Source/Pack nodes
            var sources = nodes.Where(n => n.kind == BuildNodeKind.Source && !string.IsNullOrWhiteSpace(n.title)).ToList();
            if (sources.Count >= 2)
            {
                string first = sources[0].title;
                int us = first.LastIndexOf('_');
                if (us > 0 && us < first.Length - 1)
                {
                    string suffix = first.Substring(us + 1);
                    if (sources.All(s => s.title.Contains(suffix)))
                        return suffix + " · 资源分组 (" + sources.Count + " 支路)";
                }
            }
            return "备注分组 (" + nodes.Count + " 节点)";
        }

        BuildCommentBox CommentAtMenuOrDrag(Vector2 mousePos, out bool onResize)
        {
            onResize = false;
            if (graph?.comments == null) return null;
            // Topmost (last in list, or smallest enclosed area when nested) wins
            for (int i = graph.comments.Count - 1; i >= 0; i--)
            {
                var box = graph.comments[i];
                if (box == null) continue;
                if (CommentResizeRect(box).Contains(mousePos))
                {
                    onResize = true;
                    return box;
                }
                if (IsPointOnCommentBorderOrHeader(box, mousePos))
                    return box;
            }
            return null;
        }

        GenericMenu BuildCommentContextMenu(BuildCommentBox box)
        {
            var menu = new GenericMenu();
            var expected = graph;
            string boxId = box.id;

            menu.AddItem(new GUIContent("拖动时带动框内节点"), box.moveContainedNodes, () =>
            {
                if (!IsCurrentGraph(expected)) return;
                var b = expected.comments.Find(c => c.id == boxId);
                if (b == null) return;
                ViewChange("切换备注框联动拖动");
                b.moveContainedNodes = !b.moveContainedNodes;
                Repaint();
            });

            var inside = graph.GetNodesInsideComment(box);
            if (inside.Count > 0)
            {
                menu.AddItem(new GUIContent("自动贴合框内节点尺寸 (" + inside.Count + " 个)"), false, () =>
                {
                    if (!IsCurrentGraph(expected)) return;
                    var b = expected.comments.Find(c => c.id == boxId);
                    if (b == null) return;
                    var currentInside = expected.GetNodesInsideComment(b);
                    if (currentInside.Count == 0) return;
                    ViewChange("贴合备注框尺寸");
                    var fitted = ABBuildGraph.CalculateCommentBoundsForPositions(currentInside.Select(n => n.position));
                    b.position = fitted.position;
                    b.size = fitted.size;
                    Repaint();
                });
                menu.AddItem(new GUIContent("选中框内全部节点 (" + inside.Count + " 个)"), false, () =>
                {
                    if (!IsCurrentGraph(expected)) return;
                    var b = expected.comments.Find(c => c.id == boxId);
                    if (b == null) return;
                    SelectNodesInsideComment(b);
                });
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("当前框内暂无节点"));
            }

            menu.AddSeparator("");
            foreach (var preset in CommentColorPresets)
            {
                var col = preset.color;
                menu.AddItem(new GUIContent("框体配色/" + preset.name), false, () =>
                {
                    if (!IsCurrentGraph(expected)) return;
                    var b = expected.comments.Find(c => c.id == boxId);
                    if (b == null) return;
                    ViewChange("修改备注框配色");
                    b.color = col;
                    Repaint();
                });
            }

            menu.AddSeparator("");
            menu.AddItem(new GUIContent("置于底层"), false, () =>
            {
                if (!IsCurrentGraph(expected)) return;
                var b = expected.comments.Find(c => c.id == boxId);
                if (b == null) return;
                ViewChange("调整备注框层级");
                expected.comments.Remove(b);
                expected.comments.Insert(0, b);
                Repaint();
            });
            menu.AddItem(new GUIContent("删除此备注框（保留框内节点）"), false, () =>
            {
                if (!IsCurrentGraph(expected)) return;
                DeleteCommentById(boxId);
            });
            return menu;
        }

        void SelectNodesInsideComment(BuildCommentBox box)
        {
            if (graph == null || box == null) return;
            var inside = graph.GetNodesInsideComment(box);
            selectedNodes.Clear();
            foreach (var n in inside) selectedNodes.Add(n.id);
            selectedNode = inside.FirstOrDefault()?.id;
            selectedComment = null;
            Repaint();
        }

        internal void DeleteCommentById(string commentId)
        {
            if (graph?.comments == null || string.IsNullOrEmpty(commentId)) return;
            int idx = graph.comments.FindIndex(c => c != null && c.id == commentId);
            if (idx < 0) return;
            ViewChange("删除备注分组框");
            graph.comments.RemoveAt(idx);
            if (selectedComment == commentId) selectedComment = null;
            ResetCommentAndMarqueeTransient();
            Repaint();
        }

        void BeginCommentDrag(BuildCommentBox box)
        {
            selectedComment = box.id;
            selectedNode = null;
            selectedNodes.Clear();
            dragging = null;
            connecting = null;
            draggingComment = box.id;
            resizingComment = null;
            commentDragNodes.Clear();
            commentDragNestedBoxes.Clear();
            if (box.moveContainedNodes)
            {
                commentDragNodes.AddRange(graph.GetNodesInsideComment(box));
                commentDragNestedBoxes.AddRange(graph.GetNestedCommentsInside(box));
            }
            ViewChange("拖动备注框与分组节点");
            GUI.FocusControl(null);
        }

        void BeginCommentResize(BuildCommentBox box)
        {
            selectedComment = box.id;
            selectedNode = null;
            selectedNodes.Clear();
            dragging = null;
            connecting = null;
            draggingComment = null;
            resizingComment = box.id;
            commentDragNodes.Clear();
            commentDragNestedBoxes.Clear();
            ViewChange("调整备注框尺寸");
            GUI.FocusControl(null);
        }

        internal bool LocateComment(ABBuildGraph expected, string commentId)
        {
            if (!IsCurrentGraph(expected) || tab != 0 || string.IsNullOrEmpty(commentId) || graph.comments == null) return false;
            var box = graph.comments.FirstOrDefault(c => c != null && c.id == commentId);
            if (box == null) return false;
            float noticeHeight = stale && plan != null ? Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent(StaleNotice), Mathf.Max(1, position.width - 12))) : 0;
            var area = ABWindowLayout.Main(position.size, noticeHeight).content;
            var size = new Vector2(area.width - 330, area.height);
            if (size.x <= 0 || size.y <= 0) return false;
            ViewChange("定位备注分组框");
            graph.pan = size * 0.5f - box.WorldRect.center * graph.zoom;
            selectedComment = box.id;
            selectedNode = null;
            selectedNodes.Clear();
            connecting = dragging = null;
            ResetCommentAndMarqueeTransient();
            recipeMinimap.Cancel();
            inspectorScroll = Vector2.zero;
            LocatedRecipeNode = box.id;
            recipeHighlightUntil = EditorApplication.timeSinceStartup + 2;
            Repaint();
            return true;
        }

        void DrawCommentInspector()
        {
            if (string.IsNullOrEmpty(selectedComment) || graph.comments == null) return;
            var box = graph.comments.Find(c => c != null && c.id == selectedComment);
            if (box == null) return;

            EditorGUILayout.Space();
            ABFieldHelp.HeaderWithHelp("备注分组框 (Comment)", "备注分组框（UE 蓝图式联动分组）", ABHelpTexts.CommentBoxHelp);

            EditorGUI.BeginChangeCheck();
            string nextTitle = ABFieldHelp.TextField("备注标题", box.title, "显示在画布分组框顶部标题栏的大标题文字（仅视图备注，不影响任何打包包名与路径）。");
            string nextNote = ABFieldHelp.TextField("补充说明", box.note, "可选补充说明（显示在标题栏下方及鼠标悬停提示中，用于记录章节、负责人或分包约定）。");
            bool nextMove = ABFieldHelp.Toggle("拖动时带动框内节点", box.moveContainedNodes,
                "开启（默认，同 UE 蓝图 Group Movement）：按住备注框标题栏拖动时，当前中心点位于框内的所有子节点（以及嵌套的小备注框）全部跟着同步平移。\n\n" +
                "关闭：仅移动备注框本身，不移动里面的节点（方便单独微调备注框套住的范围）。");
            Color nextColor = box.color;
            using (new ABFieldHelp.Row("框体配色", "设置备注框半透明底色、标题栏和小地图标识颜色；下方也提供一键预设色卡。"))
                nextColor = EditorGUILayout.ColorField("框体配色", box.color);

            if (EditorGUI.EndChangeCheck())
            {
                ViewChange("编辑备注分组框");
                box.title = nextTitle;
                box.note = nextNote;
                box.moveContainedNodes = nextMove;
                box.color = new Color(nextColor.r, nextColor.g, nextColor.b, 1f);
                Repaint();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("快捷配色", GUILayout.Width(58));
                foreach (var preset in CommentColorPresets)
                {
                    var oldBg = GUI.backgroundColor;
                    GUI.backgroundColor = preset.color * 1.35f;
                    if (GUILayout.Button(preset.name.Substring(0, 2), EditorStyles.miniButton))
                    {
                        ViewChange("切换备注框预设配色");
                        box.color = preset.color;
                        Repaint();
                    }
                    GUI.backgroundColor = oldBg;
                }
            }

            var inside = graph.GetNodesInsideComment(box);
            EditorGUILayout.HelpBox("当前框内包含节点：" + inside.Count + " 个（将任意节点拖入框内即自动归组，拖出框外即移出分组）。", MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(inside.Count == 0))
                {
                    if (GUILayout.Button("自动贴合框内节点"))
                    {
                        ViewChange("贴合备注框尺寸");
                        var fitted = ABBuildGraph.CalculateCommentBoundsForPositions(inside.Select(n => n.position));
                        box.position = fitted.position;
                        box.size = fitted.size;
                        Repaint();
                    }
                    if (GUILayout.Button("选中框内全部节点"))
                    {
                        SelectNodesInsideComment(box);
                    }
                }
            }
            if (GUILayout.Button("删除此备注框（保留框内节点）"))
            {
                DeleteCommentById(box.id);
            }
        }

        void DrawMultiNodeSelectionInspector()
        {
            if (selectedNodes.Count <= 1) return;
            EditorGUILayout.Space();
            ABFieldHelp.HeaderWithHelp("已多选 " + selectedNodes.Count + " 个节点", "多选节点与 C 键新建备注框", ABHelpTexts.CommentBoxHelp);
            EditorGUILayout.HelpBox("• 按住任意已选节点拖动可整批平移\n• 按快捷键 C（或点击下方按钮）一键生成备注分组框包裹它们", MessageType.Info);
            if (GUILayout.Button("📦 用备注分组框包裹所选节点 (C)", GUILayout.Height(26)))
            {
                CreateCommentForSelectionOrPoint();
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("删除所选非锁定节点"))
            {
                DeleteMultiSelectedNodes();
                GUIUtility.ExitGUI();
            }
        }

        void DeleteMultiSelectedNodes()
        {
            if (graph == null || selectedNodes.Count == 0) return;
            var targets = graph.nodes.Where(n => n != null && selectedNodes.Contains(n.id)).ToList();
            var blocked = targets.FirstOrDefault(n => n.collectedLocked || graph.IsProtectedRoleOutput(n));
            if (blocked != null)
            {
                string reason = blocked.collectedLocked
                    ? graph.GetLockProtectReason(blocked)
                    : "所选节点中包含由当前交付模式固定维护的阶段输出节点【" + blocked.title + "】，不允许删除。";
                NotifyLockBlocked("批量删除包含受保护节点", reason);
                return;
            }
            var removeIds = new HashSet<string>(targets.Select(n => n.id), StringComparer.Ordinal);
            Change("批量删除节点");
            graph.nodes.RemoveAll(n => n != null && removeIds.Contains(n.id));
            graph.edges.RemoveAll(e => removeIds.Contains(e.from) || removeIds.Contains(e.to));
            ClearAllSelections();
            connecting = dragging = null;
            Repaint();
        }
    }
}
