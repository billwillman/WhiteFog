using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABBuildGraphWindow : EditorWindow
    {
        [SerializeField] ABBuildGraph graph;
        [SerializeField] string selectedNode;
        [SerializeField] TreeViewState treeState = new TreeViewState();
        [SerializeField] bool dependencyListMode;
        BuildPlan plan;
        ABDependencyTree tree;
        ABDependencyGraphView dependencyGraph;
        internal ABGraphMinimap recipeMinimap;
        ABPublishPanel publish;
        Vector2 inspectorScroll, detailScroll, reportScroll;
        string connecting, dragging, selectedBundle, treeRoot, bundleSearch = "";
        bool reverse, stale, showBundleTechnical;
        ABUpstreamScanSummary upstreamScan;
        int tab;
        internal Rect PackOutputButtonScreenRect { get; private set; }
        internal Rect RecipeArrangeButtonRect { get; private set; }
        internal string LastLockWarning { get; private set; } = "";
        internal Action<GenericMenu, Rect> outputMenuPresenter; // Optional Editor test presenter; null uses the native menu.
        const float NodeWidth = 210, NodeHeight = 92;
        static readonly string[] DeliveryModeLabels =
        {
            "单包全量（默认兼容）",
            "App 二段式（首包 StreamingAssets + 二次下载）",
            "微信小游戏三段式（首包 + 二次下载 + 边玩边下）",
            "WebGL 三段式（首包 + 二次下载 + 边玩边下）"
        };
        static readonly string[] Tabs = { "节点配置", "AB 依赖节点图", "资源明细 / 校验", "发布工程 / Player 出包" };
        static readonly string[] Directions = { "正向：它依赖谁", "反向：谁引用它" };
        static readonly string[] DependencyViews = { "节点图", "列表" };
        const string StaleNotice = "配置或资产已变化，下方为上次结果。请重新预览；构建始终重新扫描。";

        [MenuItem("Tools/ResourceManager/AB 节点打包配置")]
        public static ABBuildGraphWindow Open()
        {
            var window = GetWindow<ABBuildGraphWindow>("AB 节点打包");
            window.minSize = new Vector2(950, 620);
            return window;
        }

        void OnEnable()
        {
            wantsMouseMove = true;
            tree = new ABDependencyTree(treeState) { selected = key => { selectedBundle = key; Repaint(); } };
            dependencyGraph = new ABDependencyGraphView();
            recipeMinimap = new ABGraphMinimap("ResourceBuildGraph.Minimap.Recipe");
            publish = new ABPublishPanel();
            Undo.undoRedoPerformed += OnUndo;
            EditorApplication.projectChanged += OnProjectChanged;
            EnablePreview();
        }
        void OnDisable() { upstreamScan = null; publish?.Dispose(); CloseNodeSearch(); DisablePreview(); recipeMinimap?.Cancel(); dependencyGraph?.minimap.Cancel(); Undo.undoRedoPerformed -= OnUndo; EditorApplication.projectChanged -= OnProjectChanged; }
        void OnInspectorUpdate() { if (tab == 3 || EditorApplication.timeSinceStartup < recipeHighlightUntil) Repaint(); }
        void OnUndo() { previewJob?.Cancel(); publish?.Invalidate(); stale = true; connecting = dragging = null; ResetCommentAndMarqueeTransient(); Repaint(); }
        void OnProjectChanged() { previewJob?.Cancel(); previewCache?.Clear(); stale = true; publish?.Invalidate(); Repaint(); } // No scanning during repaint/import.
        public void SetGraph(ABBuildGraph value) { upstreamScan = null; publish?.Invalidate(); CloseNodeSearch(); previewJob?.Cancel(); previewMessage = ""; recipeMinimap?.Cancel(); dependencyGraph?.minimap.Cancel(); graph = value; plan = null; tree?.SetPlan(null, false, null); dependencyGraph?.SetPlan(null, false, null); ClearAllSelections(); selectedBundle = null; connecting = dragging = null; ResetCommentAndMarqueeTransient(); stale = true; Repaint(); }
        void Change(string description)
        { previewJob?.Cancel(); publish?.Invalidate(); Undo.RecordObject(graph, description); EditorUtility.SetDirty(graph); stale = true; }

        internal bool ArrangeRecipe(ABBuildGraph expected)
        {
            if (!IsCurrentGraph(expected)) return false;
            if (!ABRecipeLayout.TryCalculate(graph, out var positions, out string error))
            { ShowNotification(new GUIContent(error)); return false; }
            if (positions.Count == 0) return false;
            // Capture comment memberships BEFORE moving nodes so each Comment Box refits around its member nodes cleanly.
            var commentMembers = new List<(BuildCommentBox box, List<BuildNode> members)>();
            if (graph.comments != null)
            {
                foreach (var box in graph.comments)
                {
                    if (box == null) continue;
                    var members = graph.GetNodesInsideComment(box).Where(n => n.kind != BuildNodeKind.Output).ToList();
                    if (members.Count == 0) members = graph.GetNodesInsideComment(box);
                    if (members.Count > 0) commentMembers.Add((box, members));
                }
            }
            // View-only edit: leave the current preview/job, selection, settings and
            // connections alone. Keep zoom readable and reveal the first branches.
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("重新布局 AB 节点"); Undo.RecordObject(graph, "重新布局 AB 节点");
            foreach (var pair in positions) pair.Key.position = pair.Value;
            foreach (var item in commentMembers)
            {
                var fitted = ABBuildGraph.CalculateCommentBoundsForPositions(item.members.Select(n => n.position));
                item.box.position = fitted.position;
                item.box.size = fitted.size;
            }
            graph.pan = new Vector2(25, 45);
            connecting = dragging = null; ResetCommentAndMarqueeTransient(); recipeMinimap.Cancel();
            EditorUtility.SetDirty(graph); Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(group);
            Repaint(); return true;
        }

        void OnGUI()
        {
            bool showNotice = graph != null && stale && plan != null;
            float noticeHeight = showNotice ? Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent(StaleNotice), Mathf.Max(1, position.width - 12))) : 0;
            var layout = ABWindowLayout.Main(position.size, noticeHeight);
            HandleRecipeSearchKeys(layout);
            DrawToolbar(layout);
            DrawPreviewControls(layout.preview);
            int nextTab = GUI.SelectionGrid(layout.tabs, tab, Tabs, position.width < 700 ? 2 : 4, EditorStyles.toolbarButton);
            if (nextTab != tab) { CloseNodeSearch(); recipeMinimap.Cancel(); dependencyGraph.minimap.Cancel(); tab = nextTab; GUI.FocusControl(null); Repaint(); GUIUtility.ExitGUI(); }
            if (graph == null)
            {
                EditorGUI.HelpBox(new Rect(6, layout.content.y + 6, Mathf.Max(0, position.width - 12), 52), "新建或选择 AB 配置。只配置打包行为，@ / _ 没有特殊含义。运行时继续使用现有 ResourceManager。", MessageType.Info);
                return;
            }
            if (showNotice) EditorGUI.HelpBox(layout.notice, StaleNotice, MessageType.Warning);
            var area = layout.content;
            if (area.width <= 0 || area.height <= 0) return;
            if (tab == 0) DrawGraph(area);
            else if (tab == 1) DrawDependencies(area);
            else if (tab == 2) DrawReport(area);
            else using (new EditorGUI.DisabledScope(previewJob != null)) publish.Draw(area, graph, Change);
        }

        void DrawToolbar(ABWindowLayout.Window layout)
        {
            GUI.Box(layout.toolbar, GUIContent.none, EditorStyles.toolbar);
            if (layout.compact) GUI.Box(layout.actions, GUIContent.none, EditorStyles.toolbar);
            float fieldWidth = layout.compact ? Mathf.Max(80, position.width - 92) : 270;
            var next = (ABBuildGraph)EditorGUI.ObjectField(new Rect(6, 3, fieldWidth, 18), graph, typeof(ABBuildGraph), false);
            if (next != graph) { SetGraph(next); GUIUtility.ExitGUI(); }
            if (GUI.Button(new Rect(fieldWidth + 10, 2, 76, 20), "新建配置", EditorStyles.toolbarButton)) { NewGraph(); GUIUtility.ExitGUI(); }
            float x = layout.compact ? 6 : fieldWidth + 92, y = layout.actions.y + 2;
            using (new EditorGUI.DisabledScope(graph == null || previewJob != null))
            {
                if (GUI.Button(new Rect(x, y, 45, 20), "保存", EditorStyles.toolbarButton)) AssetDatabase.SaveAssetIfDirty(graph);
                if (GUI.Button(new Rect(x + 49, y, 92, 20), "预览 / 校验", EditorStyles.toolbarButton)) { Preview(false); GUIUtility.ExitGUI(); }
                if (GUI.Button(new Rect(x + 145, y, 76, 20), "构建 AB", EditorStyles.toolbarButton))
                {
                    if (ConfirmBuild(graph))
                        Preview(true);
                    GUIUtility.ExitGUI();
                }
                if (GUI.Button(new Rect(x + 225, y, 88, 20), "导入目录规则", EditorStyles.toolbarButton)) { OpenDirectoryImport(); GUIUtility.ExitGUI(); }
            }
            if (plan != null && !string.IsNullOrEmpty(plan.outputRoot) && GUI.Button(new Rect(Mathf.Max(x + 317, position.width - 116), y, 110, 20), "打开输出目录", EditorStyles.toolbarButton)) EditorUtility.RevealInFinder(plan.outputRoot);
        }

        internal static bool ConfirmBuild(ABBuildGraph graph)
        {
            if (graph == null || Application.isBatchMode) return true;
            ABOutputLayout layout = null;
            try { layout = ABOutputLayout.Resolve(graph); } catch { }
            if (layout != null && layout.HasExistingVersion())
            {
                if (graph.incrementalBundles)
                {
                    return EditorUtility.DisplayDialog(
                        "检测到已有此版本 · 增量构建 AB",
                        "输出目录中已存在版本 " + layout.version + "（含 .manifest_" + layout.version + "）：\n" + layout.root +
                        "\n\n当前已开启【复用 AB 增量缓存】，继续构建将基于已有缓存与 .manifest 执行增量打包并更新该版本产物。是否继续？",
                        "继续增量构建",
                        "取消");
                }
                EditorUtility.DisplayDialog(
                    "该版本输出已存在",
                    "输出目录中已存在版本 " + layout.version + "：\n" + layout.root +
                    "\n\n当前未勾选【复用 AB 增量缓存】。请先勾选【复用 AB 增量缓存】执行增量构建，或修改版本号 / 在发布面板归档旧输出。",
                    "确定");
                return false;
            }
            if (graph.target == BuildTarget.WebGL || ABBuildGraph.IsWeixinMiniGameTarget(graph.target))
                return true;
            return EditorUtility.DisplayDialog(
                "构建 AB",
                "目标平台：" + graph.target + "\n输出目录：" + graph.outputRoot + "\n资源版本：" + (layout != null ? layout.version : graph.releaseVersion),
                "构建",
                "取消");
        }

        void OpenDirectoryImport()
        {
            var target = graph;
            ABDirectoryImportWindow.Open(target, result =>
            {
                if (this == null || graph != target) return;
                stale = true;
                if (result.first != null) { selectedNode = result.first.id; tab = 0; }
                Repaint();
            });
        }

        internal bool IsCurrentGraph(ABBuildGraph expected) => this != null && graph != null && graph == expected;
        internal ABOutputBranchesWindow OpenOutputBranches(ABBuildGraph expected, string outputId)
        {
            if (!IsCurrentGraph(expected) || !graph.nodes.Any(n => n != null && n.id == outputId && n.kind == BuildNodeKind.Output)) return null;
            return ABOutputBranchesWindow.Open(this, expected, outputId);
        }
        internal void OutputBranchesChanged(ABBuildGraph expected, string outputId)
        {
            if (!IsCurrentGraph(expected)) return;
            previewJob?.Cancel(); publish?.Invalidate(); stale = true;
            selectedNode = outputId; connecting = dragging = null; Repaint();
        }
        internal BuildNode OutputAtBranchMenu(Vector2 point)
        {
            for (int i = graph.nodes.Count - 1; i >= 0; i--)
            {
                var node = graph.nodes[i];
                if (NodeRect(node).Contains(point) || (node.kind != BuildNodeKind.Source && Vector2.Distance(point, InPort(node)) < 12))
                    return node.kind == BuildNodeKind.Output ? node : null;
            }
            return null;
        }
        internal GenericMenu OutputBranchesMenu(BuildNode output)
        {
            var menu = new GenericMenu(); var expected = graph; string id = output.id;
            menu.AddItem(new GUIContent("批量断开 / 删除接入路径…"), false, () => OpenOutputBranches(expected, id));
            return menu;
        }

        void NewGraph()
        {
            string path = EditorUtility.SaveFilePanelInProject("保存节点配置", "ABBuildGraph", "asset", "配置必须放在 Editor 目录，不进入运行时。", "Assets/3rd/ResLib/BuildGraph/Editor");
            if (string.IsNullOrEmpty(path)) return;
            if (!path.Split('/').Contains("Editor")) { EditorUtility.DisplayDialog("位置不正确", "请保存到 Editor 子目录。", "确定"); return; }
            var asset = CreateInstance<ABBuildGraph>(); asset.CreateDefault(); asset.target = EditorUserBuildSettings.activeBuildTarget;
            AssetDatabase.CreateAsset(asset, path); AssetDatabase.SaveAssetIfDirty(asset); SetGraph(asset);
        }

        void Preview(bool build)
        {
            if (previewJob != null) return;
            if (!build) { StartPreview(false); return; }
            try
            {
                EditorUtility.DisplayProgressBar("AB 节点打包", "重新扫描并构建…", 0.25f);
                plan = ABGraphBuilder.Build(graph);
                stale = false; selectedBundle = plan.bundles.FirstOrDefault()?.name;
                treeRoot = null; RefreshTree(); Repaint();
                ShowNotification(new GUIContent(graph.target + " 资源包构建完成，共 " + plan.bundles.Count + " 个包"));
            }
            catch (OperationCanceledException) { stale = true; Repaint(); }
            catch (Exception ex) { stale = true; Debug.LogException(ex); EditorUtility.DisplayDialog("AB 工具", ex.Message, "确定"); }
            finally { EditorUtility.ClearProgressBar(); }
        }

        Rect NodeRect(BuildNode node) { return new Rect(graph.pan + node.position * graph.zoom, new Vector2(NodeWidth, NodeHeight) * graph.zoom); }
        Vector2 InPort(BuildNode node) { var r = NodeRect(node); return new Vector2(r.x, r.center.y); }
        Vector2 OutPort(BuildNode node) { var r = NodeRect(node); return new Vector2(r.xMax, r.center.y); }
        static void Curve(Vector2 a, Vector2 b, Color color, Rect viewport)
        {
            if (Event.current.type != EventType.Repaint) return;
            // Use the same IMGUI draw queue and clipping as the nodes. Handles'
            // immediate wire rendering/state must not make connected edges invisible.
            float tangent = Mathf.Clamp(Mathf.Abs(b.x - a.x) * .5f, 40, 120);
            Vector2 c = a + Vector2.right * tangent, d = b - Vector2.right * tangent, previous = a;
            const int steps = 32;
            for (int i = 1; i <= steps; ++i)
            {
                float t = i / (float)steps, u = 1 - t;
                Vector2 point = u * u * u * a + 3 * u * u * t * c + 3 * u * t * t * d + t * t * t * b;
                ABGraphLineDrawing.Draw(previous, point, color, 3, viewport);
                previous = point;
            }
        }

        void DrawGraph(Rect area)
        {
            float sidebar = 330;
            var canvas = new Rect(area.x, area.y, area.width - sidebar, area.height);
            var viewport = new Rect(Vector2.zero, canvas.size);
            RecipeCanvasRect = canvas;
            var arrange = new Rect(8, 6, Mathf.Min(82, Mathf.Max(0, canvas.width - 96)), 22);
            RecipeArrangeButtonRect = new Rect(canvas.position + arrange.position, arrange.size);
            var search = SearchButton(canvas);
            RecipeSearchButtonRect = new Rect(canvas.position + search.position, search.size);
            GUI.BeginGroup(canvas);
            EditorGUI.DrawRect(new Rect(0, 0, canvas.width, canvas.height), new Color(0.12f, 0.14f, 0.17f));
            Handles.BeginGUI();
            using (new Handles.DrawingScope(new Color(1, 1, 1, .045f), Matrix4x4.identity))
            {
                for (float x = graph.pan.x % 24; x < canvas.width; x += 24) Handles.DrawLine(new Vector3(x, 0), new Vector3(x, canvas.height));
                for (float y = graph.pan.y % 24; y < canvas.height; y += 24) Handles.DrawLine(new Vector3(0, y), new Vector3(canvas.width, y));
            }
            Handles.EndGUI();
            var lookup = graph.nodes.Where(n => n != null).GroupBy(n => n.id).ToDictionary(g => g.Key, g => g.First());
            recipeMinimap.Clear();
            RegisterCommentsInMinimap();
            foreach (var node in lookup.Values) recipeMinimap.AddNode(new Rect(node.position, new Vector2(NodeWidth, NodeHeight)), IsNodeSelected(node.id));
            foreach (var edge in graph.edges)
                if (lookup.TryGetValue(edge.from, out var a) && lookup.TryGetValue(edge.to, out var b))
                    recipeMinimap.AddEdge(a.position + new Vector2(NodeWidth, NodeHeight * .5f), b.position + new Vector2(0, NodeHeight * .5f));
            recipeMinimap.Prepare(viewport, graph.pan, graph.zoom);
            bool minimapInput = recipeMinimap.HandleInput(ref graph.pan, graph.zoom, () => Undo.RecordObject(graph, "小地图平移视野"));
            if (recipeMinimap.PanChanged) { EditorUtility.SetDirty(graph); Repaint(); }
            DrawCommentsLayer();
            foreach (var edge in graph.edges)
                if (lookup.TryGetValue(edge.from, out var from) && lookup.TryGetValue(edge.to, out var to)) Curve(OutPort(from), InPort(to), new Color(.4f, .75f, .95f), viewport);
            if (connecting != null && lookup.TryGetValue(connecting, out var source)) Curve(OutPort(source), Event.current.mousePosition, Color.yellow, viewport);
            foreach (var node in graph.nodes)
            {
                var rect = NodeRect(node);
                bool nodeSelected = IsNodeSelected(node.id);
                Color cardBg = nodeSelected ? new Color(.24f, .36f, .46f) : new Color(.21f, .23f, .27f);
                EditorGUI.DrawRect(rect, cardBg);
                if (selectedNodes.Count > 1 && nodeSelected)
                {
                    Color multiCol = new Color(0.38f, 0.78f, 1f, 0.92f);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 2f), multiCol);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), multiCol);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2f, rect.height), multiCol);
                    EditorGUI.DrawRect(new Rect(rect.xMax - 2f, rect.y, 2f, rect.height), multiCol);
                }
                DrawNodeStageAndAlertAccents(node, rect);
                DrawRecipeLocationHighlight(node, rect);
                GUI.Label(new Rect(rect.x + 10, rect.y + 7, rect.width - 20, 20), node.title, EditorStyles.boldLabel);
                string kindSubtitle = ABBuildGraph.KindName(node.kind);
                if (node.collectedLocked) kindSubtitle = ABBuildGraph.LockBadgeText(node);
                else if (node.kind == BuildNodeKind.Output && graph.deliveryMode != ABDeliveryMode.FullLocal)
                    kindSubtitle = "阶段输出 · " + ABBuildGraph.TierShortLabel(node.outputTier);
                GUI.Label(new Rect(rect.x + 10, rect.y + 29, rect.width - 20, 20), kindSubtitle);
                string hint = node.kind == BuildNodeKind.Pack
                    ? (node.packMode == PackMode.ByCount
                        ? "每 " + node.assetsPerBundle + " 个资源一个 AB"
                        : (node.packMode == PackMode.PerSubdirectory
                            ? (node.subdirectoryRecursive ? "每子目录一包(含下级)" : "每子目录一包(仅直属)")
                            : PackName(node.packMode)))
                    : node.kind == BuildNodeKind.Source ? node.sourceGuids.Count + " 个输入" : node.kind == BuildNodeKind.Output ? OutputHintText(node) : "路径 / 类型筛选";
                if (node.kind == BuildNodeKind.Pack && ABBuildGraph.IsThreeStage(graph.deliveryMode) && IsPackConnectedToSecondary(node))
                    hint += " · 组:" + ABBuildGraph.NormalizeDownloadGroup(node.downloadGroup);
                if (plan != null && plan.nodeCounts.TryGetValue(node.id, out int count)) hint += " · " + count + " 资源";
                GUI.Label(new Rect(rect.x + 10, rect.y + 52, rect.width - 20, 20), new GUIContent(hint, node.kind == BuildNodeKind.Pack ? ABPackRulePresentation.Labels[(int)node.packMode] : hint), EditorStyles.miniLabel);
                if (node.kind == BuildNodeKind.Pack && plan != null && plan.packOversizeCounts.TryGetValue(node.id, out int overCount) && overCount > 0)
                {
                    bool severe = plan.packHasOversizeError.TryGetValue(node.id, out bool err) && err;
                    double maxMb = (plan.packMaxOnDemandBytes.TryGetValue(node.id, out long maxB) ? maxB : 0L) / 1048576.0;
                    var badgeRect = new Rect(rect.x + 6, rect.yMax - 20, rect.width - 12, 17);
                    EditorGUI.DrawRect(badgeRect, severe ? new Color(0.68f, 0.16f, 0.16f, 0.95f) : new Color(0.65f, 0.43f, 0.08f, 0.95f));
                    GUI.Label(new Rect(badgeRect.x + 4, badgeRect.y, badgeRect.width - 8, badgeRect.height),
                        string.Format("⚠ 边玩边下超阈值 {0} 包 (最大 {1:F2}M)", overCount, maxMb), EditorStyles.miniLabel);
                }
                if (node.kind != BuildNodeKind.Source) EditorGUI.DrawRect(new Rect(InPort(node) - Vector2.one * 5, Vector2.one * 10), Color.cyan);
                if (node.kind != BuildNodeKind.Output) EditorGUI.DrawRect(new Rect(OutPort(node) - Vector2.one * 5, Vector2.one * 10), Color.yellow);
            }
            DrawMarqueeOverlay();
            GUI.Label(new Rect(12, canvas.height - 28, canvas.width - 24, 22), "左键空白拉框多选 · 按 C 新建备注框(拖标题整组移动) · 空白右键添加 · 分包右键选输出 · 中键平移 · 滚轮缩放", EditorStyles.miniLabel);
            bool overArrange = arrange.Contains(Event.current.mousePosition);
            using (new EditorGUI.DisabledScope(graph.nodes.Count == 0))
                if (arrange.width > 0 && GUI.Button(arrange, new GUIContent("重新布局", "按输入 → 筛选 → 分包 → 输出整理全部节点并同步贴合备注分组框；保留缩放，支持一次撤销。"), EditorStyles.miniButton)) ArrangeRecipe(graph);
            bool overSearch = search.Contains(Event.current.mousePosition);
            if (search.width > 0 && GUI.Button(search, new GUIContent("搜索节点", "Ctrl+F 搜索名称 / 路径 / 逻辑分组；点击结果定位。F 定位当前选中节点或备注框，保持缩放。"), EditorStyles.miniButton)) OpenNodeSearch(search);
            var addCommentRect = CommentAddButton(canvas);
            bool overCommentBtn = addCommentRect.width > 0 && addCommentRect.Contains(Event.current.mousePosition);
            if (addCommentRect.width > 0 && GUI.Button(addCommentRect, new GUIContent("+ 备注框 (C)", "像 UE 蓝图一样创建 Comment 备注分组框：若已框选/选中节点则自动包裹它们，否则在当前视野中心创建。拖动备注框标题栏可带动框内所有子节点一起移动。"), EditorStyles.miniButton))
                CreateCommentForSelectionOrPoint();
            if (!minimapInput && ((!overArrange && !overSearch && !overCommentBtn) || Event.current.type == EventType.MouseUp || Event.current.type == EventType.ScrollWheel || Event.current.isKey)) HandleCanvas(viewport);
            recipeMinimap.Draw(Repaint);
            GUI.EndGroup();
            GUILayout.BeginArea(new Rect(canvas.xMax + 8, area.y, sidebar - 16, area.height));
            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);
            Inspector();
            EditorGUILayout.EndScrollView(); GUILayout.EndArea();
        }

        void HandleCanvas(Rect canvas)
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { connecting = dragging = null; ResetCommentAndMarqueeTransient(); e.Use(); Repaint(); return; }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.C && !e.control && !e.command && !e.alt && !EditorGUIUtility.editingTextField && GUIUtility.hotControl == 0)
            {
                Vector2? mousePt = canvas.Contains(e.mousePosition) ? (Vector2?)e.mousePosition : null;
                CreateCommentForSelectionOrPoint(mousePt);
                e.Use();
                return;
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete && !EditorGUIUtility.editingTextField)
            {
                if (!string.IsNullOrEmpty(selectedComment) && string.IsNullOrEmpty(selectedNode) && selectedNodes.Count == 0)
                { DeleteCommentById(selectedComment); e.Use(); return; }
                if (selectedNodes.Count > 1)
                { DeleteMultiSelectedNodes(); e.Use(); return; }
                if (selectedNode != null)
                { DeleteSelected(); e.Use(); return; }
            }
            if (e.type == EventType.MouseMove && connecting != null) Repaint();
            if (!canvas.Contains(e.mousePosition) && e.type != EventType.MouseUp && e.type != EventType.MouseDrag) return;
            if (e.type == EventType.ScrollWheel && canvas.Contains(e.mousePosition))
            {
                ViewChange("缩放节点视图"); float next = Mathf.Clamp(graph.zoom * (e.delta.y > 0 ? .9f : 1.1f), .55f, 1.5f);
                graph.pan = e.mousePosition - (e.mousePosition - graph.pan) * (next / graph.zoom); graph.zoom = next; e.Use();
            }
            if (e.type == EventType.ContextClick && canvas.Contains(e.mousePosition))
            {
                var output = OutputAtBranchMenu(e.mousePosition);
                if (output != null)
                {
                    selectedNode = output.id; selectedComment = null; selectedNodes.Clear(); selectedNodes.Add(output.id);
                    connecting = dragging = null; ResetCommentAndMarqueeTransient();
                    OutputBranchesMenu(output).ShowAsContext(); e.Use(); Repaint(); return;
                }
                var pack = PackAtOutputMenu(e.mousePosition);
                if (pack != null)
                {
                    selectedNode = pack.id; selectedComment = null; selectedNodes.Clear(); selectedNodes.Add(pack.id);
                    connecting = dragging = null; ResetCommentAndMarqueeTransient();
                    PackOutputMenu(pack).ShowAsContext(); e.Use(); Repaint(); return;
                }
                var hitComment = CommentAtMenuOrDrag(e.mousePosition, out _);
                if (hitComment != null)
                {
                    selectedComment = hitComment.id; selectedNode = null; selectedNodes.Clear();
                    connecting = dragging = null; ResetCommentAndMarqueeTransient();
                    BuildCommentContextMenu(hitComment).ShowAsContext(); e.Use(); Repaint(); return;
                }
                var point = (e.mousePosition - graph.pan) / graph.zoom; var menu = new GenericMenu();
                int selCount = SelectedNodeIds.Count;
                if (selCount > 0)
                    menu.AddItem(new GUIContent("用备注分组框包裹所选 " + selCount + " 个节点 (C)"), false, () => CreateCommentForSelectionOrPoint(e.mousePosition));
                menu.AddItem(new GUIContent("添加/备注分组框 (Comment) [C]"), false, () =>
                {
                    ViewChange("新建备注分组框");
                    var box = graph.AddComment(new Rect(point, new Vector2(460f, 220f)), "备注分组");
                    selectedComment = box.id; selectedNode = null; selectedNodes.Clear();
                    Repaint();
                });
                menu.AddSeparator("添加/");
                foreach (BuildNodeKind kind in Enum.GetValues(typeof(BuildNodeKind)))
                {
                    var capture = kind;
                    if (capture == BuildNodeKind.Output && graph.deliveryMode != ABDeliveryMode.FullLocal)
                        menu.AddDisabledItem(new GUIContent("添加/" + ABBuildGraph.KindName(kind) + "（由交付模式固定维护）"));
                    else
                        menu.AddItem(new GUIContent("添加/" + ABBuildGraph.KindName(kind)), false, () => { Change("添加节点"); selectedComment = null; selectedNodes.Clear(); selectedNode = graph.Add(capture, point).id; selectedNodes.Add(selectedNode); });
                }
                var expected = graph;
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("重新布局"), false, () => ArrangeRecipe(expected));
                menu.AddItem(new GUIContent("重置视图"), false, () => { ViewChange("重置视图"); graph.pan = new Vector2(25, 45); graph.zoom = 1; }); menu.ShowAsContext(); e.Use();
            }
            if (e.type == EventType.MouseDown && e.button == 0 && canvas.Contains(e.mousePosition))
            {
                bool additive = e.shift || e.control || e.command;
                foreach (var node in graph.nodes.AsEnumerable().Reverse())
                {
                    if (node.kind != BuildNodeKind.Output && Vector2.Distance(e.mousePosition, OutPort(node)) < 12) { connecting = node.id; ResetCommentAndMarqueeTransient(); e.Use(); Repaint(); return; }
                    if (node.kind != BuildNodeKind.Source && Vector2.Distance(e.mousePosition, InPort(node)) < 12 && connecting != null)
                    { Connect(connecting, node); connecting = null; e.Use(); return; }
                    if (NodeRect(node).Contains(e.mousePosition))
                    {
                        selectedComment = null;
                        ResetCommentAndMarqueeTransient();
                        if (additive)
                        {
                            if (selectedNodes.Count == 0 && !string.IsNullOrEmpty(selectedNode)) selectedNodes.Add(selectedNode);
                            if (!selectedNodes.Remove(node.id)) selectedNodes.Add(node.id);
                            selectedNode = selectedNodes.Contains(node.id) ? node.id : selectedNodes.FirstOrDefault();
                        }
                        else if (!selectedNodes.Contains(node.id))
                        {
                            selectedNodes.Clear();
                            selectedNodes.Add(node.id);
                            selectedNode = node.id;
                        }
                        else
                        {
                            selectedNode = node.id;
                        }
                        dragging = node.id;
                        ViewChange("移动节点");
                        GUI.FocusControl(null);
                        e.Use();
                        Repaint();
                        return;
                    }
                }
                var commentHit = CommentAtMenuOrDrag(e.mousePosition, out bool hitResize);
                if (commentHit != null)
                {
                    if (hitResize) BeginCommentResize(commentHit);
                    else BeginCommentDrag(commentHit);
                    e.Use();
                    Repaint();
                    return;
                }

                // Empty canvas space -> start UE-style rubber-band marquee selection!
                connecting = dragging = null;
                ResetCommentAndMarqueeTransient();
                isMarqueeSelecting = true;
                marqueeAdditive = additive;
                marqueeStart = marqueeEnd = e.mousePosition;
                marqueeInitialSelection.Clear();
                if (additive)
                {
                    foreach (string id in SelectedNodeIds) marqueeInitialSelection.Add(id);
                }
                else
                {
                    ClearAllSelections();
                }
                GUI.FocusControl(null);
                e.Use();
                Repaint();
            }
            if (e.type == EventType.MouseDrag)
            {
                if (e.button == 2 && canvas.Contains(e.mousePosition)) { ViewChange("平移节点视图"); graph.pan += e.delta; e.Use(); }
                else if (e.button == 0)
                {
                    if (dragging != null)
                    {
                        Vector2 worldDelta = e.delta / graph.zoom;
                        if (selectedNodes.Count > 1 && selectedNodes.Contains(dragging))
                        {
                            for (int i = 0; i < graph.nodes.Count; i++)
                                if (graph.nodes[i] != null && selectedNodes.Contains(graph.nodes[i].id))
                                    graph.nodes[i].position += worldDelta;
                        }
                        else
                        {
                            var n = graph.nodes.Find(n0 => n0.id == dragging);
                            if (n != null) n.position += worldDelta;
                        }
                        EditorUtility.SetDirty(graph);
                        e.Use();
                    }
                    else if (!string.IsNullOrEmpty(draggingComment))
                    {
                        var box = graph.comments?.Find(c => c != null && c.id == draggingComment);
                        if (box != null)
                        {
                            Vector2 worldDelta = e.delta / graph.zoom;
                            box.position += worldDelta;
                            if (box.moveContainedNodes)
                            {
                                for (int i = 0; i < commentDragNodes.Count; i++)
                                    if (commentDragNodes[i] != null) commentDragNodes[i].position += worldDelta;
                                for (int i = 0; i < commentDragNestedBoxes.Count; i++)
                                    if (commentDragNestedBoxes[i] != null) commentDragNestedBoxes[i].position += worldDelta;
                            }
                            EditorUtility.SetDirty(graph);
                        }
                        e.Use();
                    }
                    else if (!string.IsNullOrEmpty(resizingComment))
                    {
                        var box = graph.comments?.Find(c => c != null && c.id == resizingComment);
                        if (box != null)
                        {
                            Vector2 nextSize = box.size + e.delta / graph.zoom;
                            box.size = new Vector2(Mathf.Max(ABBuildGraph.MinCommentSize.x, nextSize.x), Mathf.Max(ABBuildGraph.MinCommentSize.y, nextSize.y));
                            EditorUtility.SetDirty(graph);
                        }
                        e.Use();
                    }
                    else if (isMarqueeSelecting)
                    {
                        marqueeEnd = e.mousePosition;
                        var mRect = GetMarqueeScreenRect();
                        selectedNodes.Clear();
                        if (marqueeAdditive) foreach (string id in marqueeInitialSelection) selectedNodes.Add(id);
                        if (mRect.width >= 3f || mRect.height >= 3f)
                        {
                            for (int i = 0; i < graph.nodes.Count; i++)
                            {
                                var n = graph.nodes[i];
                                if (n != null && mRect.Overlaps(NodeRect(n), true))
                                    selectedNodes.Add(n.id);
                            }
                        }
                        selectedNode = selectedNodes.Count == 1 ? selectedNodes.First() : (selectedNodes.Contains(selectedNode) ? selectedNode : selectedNodes.FirstOrDefault());
                        if (selectedNodes.Count > 0) selectedComment = null;
                        e.Use();
                    }
                }
                Repaint();
            }
            if (e.type == EventType.MouseUp)
            {
                if (connecting != null)
                    foreach (var node in graph.nodes)
                        if (node.kind != BuildNodeKind.Source && Vector2.Distance(e.mousePosition, InPort(node)) < 14) { Connect(connecting, node); connecting = null; break; }
                dragging = null;
                ResetCommentAndMarqueeTransient();
                Repaint();
            }
        }
        void NotifyLockBlocked(string title, string reason)
        {
            LastLockWarning = reason ?? "";
            ShowNotification(new GUIContent(title));
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog(title, reason, "我知道了");
        }
        bool IsPackConnectedToSecondary(BuildNode pack)
        {
            if (pack == null || pack.kind != BuildNodeKind.Pack) return false;
            var sec = graph.FindOutputByTier(ABDeliveryTier.Secondary);
            return sec != null && graph.edges.Any(e => e.from == pack.id && e.to == sec.id);
        }
        string OutputHintText(BuildNode node)
        {
            if (graph.deliveryMode == ABDeliveryMode.FullLocal) return "ResourceManager 格式";
            switch (node.outputTier)
            {
                case ABDeliveryTier.FirstPackage:
                    return ABBuildGraph.IsThreeStage(graph.deliveryMode) ? "首次进入 Loading 下载" : "随包 StreamingAssets + fileList.txt";
                case ABDeliveryTier.Secondary:
                    return ABBuildGraph.IsThreeStage(graph.deliveryMode) ? "登录 AutoUpdate / 分章节" : "进去二次下载 AutoUpdate";
                default:
                    return "CDN 边玩边下载 (阈值监控)";
            }
        }
        void DrawNodeStageAndAlertAccents(BuildNode node, Rect rect)
        {
            if (node.collectedLocked)
            {
                Color lockColor = new Color(0.92f, 0.72f, 0.18f, 0.95f);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3), lockColor);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2, rect.width, 2), lockColor);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 4, rect.height), lockColor);
                EditorGUI.DrawRect(new Rect(rect.xMax - 2, rect.y, 2, rect.height), lockColor);
                return;
            }
            if (node.kind == BuildNodeKind.Output && graph.deliveryMode != ABDeliveryMode.FullLocal)
            {
                Color tierColor = node.outputTier == ABDeliveryTier.FirstPackage
                    ? new Color(0.22f, 0.75f, 0.52f, 0.95f)
                    : (node.outputTier == ABDeliveryTier.Secondary ? new Color(0.28f, 0.62f, 0.95f, 0.95f) : new Color(0.82f, 0.52f, 0.95f, 0.95f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 5, rect.height), tierColor);
            }
        }
        void Connect(string from, BuildNode to)
        {
            var source = graph.nodes.Find(n => n.id == from);
            if (source == null || source.id == to.id || !ABBuildGraph.CanConnect(source.kind, to.kind) || graph.edges.Any(e => e.from == from && e.to == to.id)) return;
            if (source.kind == BuildNodeKind.Pack && to.kind == BuildNodeKind.Output && graph.deliveryMode != ABDeliveryMode.FullLocal)
            {
                SetPackOutput(graph, source.id, to.id);
                return;
            }
            Change("连接节点"); graph.edges.Add(new BuildEdge(from, to.id)); Repaint();
        }
        void DeleteSelected()
        {
            if (string.IsNullOrEmpty(selectedNode) && !string.IsNullOrEmpty(selectedComment))
            {
                DeleteCommentById(selectedComment);
                return;
            }
            var targetNode = graph == null ? null : graph.nodes.Find(n => n.id == selectedNode);
            if (targetNode != null && targetNode.collectedLocked)
            {
                NotifyLockBlocked("禁止删除登录收集锁定节点", graph.GetLockProtectReason(targetNode));
                return;
            }
            if (targetNode != null && graph.IsProtectedRoleOutput(targetNode))
            {
                NotifyLockBlocked("禁止删除固定阶段输出节点", "当前分包模式下阶段输出节点由配置固定维护，不允许单独删除。\n如需切回单输出节点，请在右侧将【交付分包模式】切换为【单包全量】。");
                return;
            }
            Change("删除节点"); graph.nodes.RemoveAll(n => n.id == selectedNode); graph.edges.RemoveAll(e => e.from == selectedNode || e.to == selectedNode); selectedNodes.Remove(selectedNode); selectedNode = null; connecting = dragging = null; Repaint();
        }
        void Disconnect(BuildEdge edge)
        {
            if (!graph.edges.Contains(edge)) return;
            if (graph.IsLockedCollectionEdge(edge, out string lockReason))
            {
                NotifyLockBlocked("禁止断开收集锁定连线", lockReason);
                return;
            }
            Change("断开节点"); graph.edges.Remove(edge); connecting = null; Repaint();
        }
        internal BuildNode PackAtOutputMenu(Vector2 point)
        {
            for (int i = graph.nodes.Count - 1; i >= 0; --i)
            {
                var node = graph.nodes[i];
                if (NodeRect(node).Contains(point) || (node.kind != BuildNodeKind.Output && Vector2.Distance(point, OutPort(node)) < 12))
                    return node.kind == BuildNodeKind.Pack ? node : null;
            }
            return null;
        }
        string OutputLabel(BuildNode node)
        {
            string title = string.IsNullOrEmpty(node.title) ? ABBuildGraph.KindName(BuildNodeKind.Output) : node.title;
            if (graph.nodes.Count(n => n.kind == BuildNodeKind.Output && n.title == node.title) > 1)
                title += " [" + node.id.Substring(0, Mathf.Min(6, node.id.Length)) + "]";
            return title.Replace('/', '／'); // A node title is not a menu subpath.
        }
        internal GenericMenu PackOutputMenu(BuildNode pack)
        {
            var menu = new GenericMenu(); var expectedGraph = graph; string packId = pack.id;
            var outputs = graph.nodes.Where(n => n.kind == BuildNodeKind.Output).ToList();
            foreach (var output in outputs)
            {
                string outputId = output.id;
                bool linked = graph.edges.Any(e => e.from == packId && e.to == outputId);
                menu.AddItem(new GUIContent("连接到/" + OutputLabel(output)), linked, () => SetPackOutput(expectedGraph, packId, outputId));
            }
            if (outputs.Count == 0) menu.AddDisabledItem(new GUIContent("暂无校验／构建输出节点，请先在空白处右键添加"));
            menu.AddSeparator("");
            bool disconnected = !outputs.Any(n => graph.edges.Any(e => e.from == packId && e.to == n.id));
            menu.AddItem(new GUIContent("不连接（断开此分包的输出）"), disconnected, () => SetPackOutput(expectedGraph, packId, null));
            return menu;
        }
        internal void SetPackOutput(ABBuildGraph expectedGraph, string packId, string outputId)
        {
            // Menus can outlive selection, Undo, node deletion or a graph switch.
            if (this == null || graph == null || graph != expectedGraph) return;
            var pack = graph.nodes.Find(n => n.id == packId);
            var target = outputId == null ? null : graph.nodes.Find(n => n.id == outputId);
            if (pack == null || pack.kind != BuildNodeKind.Pack || (outputId != null && (target == null || target.kind != BuildNodeKind.Output))) return;
            if (pack.collectedLocked && graph.deliveryMode != ABDeliveryMode.FullLocal)
            {
                if (target == null || target.outputTier > pack.collectedTier)
                {
                    NotifyLockBlocked("禁止断开或降级收集锁定分包", graph.GetLockProtectReason(pack));
                    return;
                }
            }
            var outputIds = new HashSet<string>(graph.nodes.Where(n => n.kind == BuildNodeKind.Output).Select(n => n.id));
            var old = graph.edges.Where(e => e.from == packId && outputIds.Contains(e.to)).ToList();
            if ((outputId == null && old.Count == 0) || (old.Count == 1 && old[0].to == outputId)) return;
            Change("选择分包输出节点");
            graph.edges.RemoveAll(e => e.from == packId && outputIds.Contains(e.to));
            if (target != null) graph.edges.Add(new BuildEdge(packId, target.id));
            connecting = dragging = null; Repaint();
        }
        void DrawPackOutputSelector(BuildNode pack)
        {
            var outputs = graph.nodes.Where(n => n.kind == BuildNodeKind.Output && graph.edges.Any(e => e.from == pack.id && e.to == n.id)).ToList();
            string label = outputs.Count == 0 ? "未连接" : outputs.Count == 1 ? OutputLabel(outputs[0]) : "多个输出（请选择一个）";
            // Capture the actual rect BEFORE DropdownButton consumes the mouse event.
            // GetLastRect() after Event.Use() returns a dummy rect, losing the anchor.
            var row = EditorGUILayout.GetControlRect();
            var helpRect = new Rect(row.xMax - ABFieldHelp.ButtonWidth, row.y, ABFieldHelp.ButtonWidth, row.height);
            row.width = Mathf.Max(40f, row.width - ABFieldHelp.ButtonWidth - 4f);
            var anchor = EditorGUI.PrefixLabel(row, new GUIContent("输出节点"));
            if (Event.current.type == EventType.Repaint) PackOutputButtonScreenRect = GUIUtility.GUIToScreenRect(anchor);
            if (EditorGUI.DropdownButton(anchor, new GUIContent(label, "选择已有的校验 / 构建输出节点，自动连接；不启动构建。"), FocusType.Keyboard))
            {
                var menu = PackOutputMenu(pack);
                if (outputMenuPresenter != null) outputMenuPresenter(menu, anchor);
                else menu.DropDown(anchor); // Local rect: GenericMenu applies GUI/scroll-to-screen conversion once.
            }
            ABFieldHelp.Button(helpRect, "输出节点（阶段归属与依赖自动提权）", ABHelpTexts.PackOutputTarget);
        }
        static string PackName(PackMode mode) => ABPackRulePresentation.ShortName(mode);

        void DrawUpstreamScan(BuildNode pack)
        {
            if (upstreamScan == null) upstreamScan = new ABUpstreamScanSummary();
            upstreamScan.Refresh(graph, pack.id);
            ABFieldHelp.LabelWithHelp("上游输入扫描范围", "上游输入扫描范围（递归状态核对）", ABHelpTexts.PackUpstreamScan);
            EditorGUILayout.HelpBox(upstreamScan.Text, MessageType.None);
            EditorGUILayout.HelpBox(ABPackRulePresentation.ScanHint, MessageType.None);
        }

        void EnableUpstreamSourceRecursion(string packId)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>();
            pending.Push(packId);
            while (pending.Count > 0)
            {
                string id = pending.Pop();
                if (!visited.Add(id)) continue;
                foreach (var e in graph.edges)
                    if (e != null && e.to == id && !string.IsNullOrEmpty(e.from))
                        pending.Push(e.from);
            }
            foreach (var src in graph.nodes)
            {
                if (src != null && src.kind == BuildNodeKind.Source && visited.Contains(src.id) && !src.collectedLocked)
                    src.recursive = true;
            }
        }

        void Inspector()
        {
            EditorGUILayout.LabelField("构建设置", EditorStyles.boldLabel);
            // Record before fields mutate serialized data; only dirty when values change.
            Undo.RecordObject(graph, "编辑 AB 配置"); EditorGUI.BeginChangeCheck();
            var nextDeliveryMode = (ABDeliveryMode)ABFieldHelp.Popup("交付分包模式", (int)graph.deliveryMode, DeliveryModeLabels, ABHelpTexts.DeliveryMode);
            if (nextDeliveryMode != graph.deliveryMode)
            {
                graph.ApplyDeliveryMode(nextDeliveryMode);
                GUI.changed = true;
            }
            bool threeStage = ABBuildGraph.IsThreeStage(graph.deliveryMode);
            if (ABBuildGraph.TryGetFixedTarget(graph.deliveryMode, out var fixedTarget) && graph.target != fixedTarget)
            {
                graph.target = fixedTarget;
                GUI.changed = true;
            }
            using (new EditorGUI.DisabledScope(threeStage))
                graph.target = (BuildTarget)ABFieldHelp.EnumPopup("平台", graph.target, ABHelpTexts.TargetPlatform);
            if (graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage)
            {
                EditorGUILayout.HelpBox("三段式配置强关联微信小游戏（WeixinMiniGame）：本地包内 StreamingAssets AB 置空；CDN 部署只需要上传顶层 version.txt + ab/ 目录（全部 AB、AssetBundles.xml 与 <清单内容MD5>.txt 资源总表均按内容 MD5 统一存放在 outPath/ab/，无需 <版本号>/ 子目录，.manifest_* 仅本地保留无需上传）。", MessageType.Info);
                if (GUILayout.Button("⚡ 微信小游戏全套配置一键向导…"))
                {
                    ABWeixinMiniGameSetupWindow.Open(graph);
                    GUIUtility.ExitGUI();
                }
                if (!ABBuildGraph.IsWeixinMiniGameTarget(EditorUserBuildSettings.activeBuildTarget) && ABBuildGraph.TryResolveWeixinBuildTarget(out var activeWx))
                {
                    if (GUILayout.Button("将当前工程切换到 WeixinMiniGame"))
                        EditorApplication.delayCall += () => EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildPipeline.GetBuildTargetGroup(activeWx), activeWx);
                }
            }
            else if (graph.deliveryMode == ABDeliveryMode.WebGLThreeStage)
            {
                EditorGUILayout.HelpBox("WebGL 网页与资源分开发布。按连线分发，CDN 使用 version.txt 和 ab/。", MessageType.Info);
            }
            if (threeStage)
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.LabelField("边玩边下载 · 单包阈值监控", EditorStyles.boldLabel);
                graph.onDemandWarnMB = Mathf.Max(0.05f, ABFieldHelp.FloatField("告警阈值 (MiB)", graph.onDemandWarnMB, ABHelpTexts.OnDemandWarnMB));
                graph.onDemandErrorMB = Mathf.Max(graph.onDemandWarnMB, ABFieldHelp.FloatField("严重超限阈值 (MiB)", graph.onDemandErrorMB, ABHelpTexts.OnDemandErrorMB));
                graph.blockBuildOnOversizeOnDemand = ABFieldHelp.Toggle("超严重阈值阻断构建", graph.blockBuildOnOversizeOnDemand, ABHelpTexts.BlockOversizeOnDemand);
            }
            if (graph.target == BuildTarget.WebGL && EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
            {
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                    EditorGUILayout.HelpBox("当前编辑器未检测到 WebGL 构建模块。", MessageType.Error);
                else if (GUILayout.Button("将当前工程切换到 WebGL"))
                    EditorApplication.delayCall += () => EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildTargetGroup.WebGL, BuildTarget.WebGL);
            }
            graph.compression = (BundleCompression)ABFieldHelp.EnumPopup("压缩", graph.compression, ABHelpTexts.Compression);
            ABPublishPanel.PerformanceFields(graph);
            graph.outputRoot = ABFieldHelp.TextField("输出目录", graph.outputRoot, ABHelpTexts.OutputRoot);
            ABPublishPanel.VersionFields(graph);
            DrawLoginCollectionBox();
            EditorGUILayout.HelpBox("输出到 outPath/ 或 BuildOutput/ 子目录；不覆盖正式资源。@、_ 均为普通名称。默认外部依赖单独分包。", MessageType.None);
            var node = graph.nodes.Find(n => n.id == selectedNode);
            if (node != null)
            {
                EditorGUILayout.Space(); EditorGUILayout.LabelField(ABBuildGraph.KindName(node.kind), EditorStyles.boldLabel);
                if (node.collectedLocked)
                {
                    EditorGUILayout.HelpBox(ABBuildGraph.LockBadgeText(node) +
                        (string.IsNullOrEmpty(node.collectedStamp) ? "" : "\n最近收集：" + node.collectedStamp) +
                        "\n" + graph.GetLockProtectReason(node), MessageType.Warning);
                }
                using (new EditorGUI.DisabledScope(node.collectedLocked || graph.IsProtectedRoleOutput(node)))
                    node.title = ABFieldHelp.TextField("节点名称", node.title, ABHelpTexts.NodeTitle);
                if (node.kind == BuildNodeKind.Source)
                {
                    using (new EditorGUI.DisabledScope(node.collectedLocked))
                        node.recursive = ABFieldHelp.Toggle("递归扫描子目录", node.recursive, ABHelpTexts.SourceRecursive);
                    var lockedSet = new HashSet<string>(node.lockedSourceGuids ?? new List<string>(), StringComparer.Ordinal);
                    for (int i = 0; i < node.sourceGuids.Count; ++i)
                    {
                        bool itemLocked = node.collectedLocked && lockedSet.Contains(node.sourceGuids[i]);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (itemLocked) GUILayout.Label(new GUIContent("🔒", "登录运行收集锁定的必需资源，不可删除"), GUILayout.Width(20));
                            string path = AssetDatabase.GUIDToAssetPath(node.sourceGuids[i]);
                            var asset = AssetDatabase.LoadMainAssetAtPath(path);
                            using (new EditorGUI.DisabledScope(itemLocked))
                            {
                                var next = EditorGUILayout.ObjectField(asset, typeof(UnityEngine.Object), false);
                                if (next != asset && next != null && !itemLocked) node.sourceGuids[i] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(next));
                            }
                            if (GUILayout.Button(new GUIContent("×", itemLocked ? "该资源为登录运行收集锁定项，点击查看原因" : "移除此输入"), GUILayout.Width(24)))
                            {
                                if (itemLocked)
                                    NotifyLockBlocked("禁止删除登录收集锁定资源", graph.GetLockProtectReason(node));
                                else
                                {
                                    node.sourceGuids.RemoveAt(i--);
                                    GUI.changed = true;
                                }
                            }
                        }
                    }
                    var added = ABFieldHelp.ObjectField("拖入目录 / 文件", null, typeof(UnityEngine.Object), false, ABHelpTexts.SourceAddObject);
                    if (added != null)
                    { string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(added)); if (!node.sourceGuids.Contains(guid)) node.sourceGuids.Add(guid); }
                    if (GUILayout.Button("加入 Project 当前选择"))
                        foreach (var asset in Selection.objects)
                        { string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)); if (!string.IsNullOrEmpty(guid) && !node.sourceGuids.Contains(guid)) { node.sourceGuids.Add(guid); GUI.changed = true; } }
                }
                if (node.kind == BuildNodeKind.Filter)
                {
                    node.extensions = ABFieldHelp.TextField("扩展名（逗号分隔）", node.extensions, ABHelpTexts.FilterExtensions);
                    node.includePattern = ABFieldHelp.TextField("包含路径", node.includePattern, ABHelpTexts.FilterInclude);
                    node.excludePattern = ABFieldHelp.TextField("排除路径", node.excludePattern, ABHelpTexts.FilterExclude);
                    EditorGUILayout.HelpBox("通配符 * / ?，多条用分号分隔，匹配 Assets/ 开头的完整路径。排除只影响入口；被引用的依赖仍会收集。", MessageType.None);
                }
                if (node.kind == BuildNodeKind.Pack)
                {
                    DrawPackOutputSelector(node);
                    if (ABBuildGraph.IsThreeStage(graph.deliveryMode) && IsPackConnectedToSecondary(node))
                    {
                        using (new EditorGUI.DisabledScope(node.collectedLocked))
                        {
                            string editedGroup = ABFieldHelp.TextField("二次下载章节组",
                                string.IsNullOrEmpty(node.downloadGroup) ? "base" : node.downloadGroup,
                                ABHelpTexts.PackDownloadGroup);
                            node.downloadGroup = editedGroup;
                        }
                        if (!ABBuildGraph.IsValidDownloadGroup(node.downloadGroup, out _, out string groupErr))
                            EditorGUILayout.HelpBox(groupErr, MessageType.Error);
                    }
                    ABFieldHelp.LabelWithHelp("分包方式", "分包方式（5 种打包规则详解与目录示例）", ABHelpTexts.PackModeAll);
                    using (new EditorGUI.DisabledScope(node.collectedLocked))
                        node.packMode = (PackMode)ABFieldHelp.PopupNoLabel((int)node.packMode, ABPackRulePresentation.Labels, "分包方式（5 种打包规则详解与目录示例）", ABHelpTexts.PackModeAll);
                    if (node.packMode == PackMode.PerDirectory) EditorGUILayout.HelpBox(ABPackRulePresentation.DirectoryHint, MessageType.None);
                    if (node.packMode == PackMode.PerSubdirectory)
                    {
                        node.subdirectoryRecursive = ABFieldHelp.Toggle("递归包含子目录内资产", node.subdirectoryRecursive, ABHelpTexts.PackSubdirectoryRecursive);
                        EditorGUILayout.HelpBox(node.subdirectoryRecursive ? ABPackRulePresentation.SubdirectoryHintRecursive : ABPackRulePresentation.SubdirectoryHintDirectOnly, MessageType.None);
                        if (upstreamScan == null) upstreamScan = new ABUpstreamScanSummary();
                        upstreamScan.Refresh(graph, node.id);
                        if (upstreamScan.SourceCount > 0 && upstreamScan.EnabledCount < upstreamScan.SourceCount)
                        {
                            EditorGUILayout.HelpBox("注意：上游存在关闭了【递归扫描子目录】的资源输入节点，将导致无法采集到一级子文件夹内的资产。", MessageType.Warning);
                            if (GUILayout.Button("一键开启上游输入节点的递归扫描"))
                            {
                                EnableUpstreamSourceRecursion(node.id);
                                GUI.changed = true;
                            }
                        }
                    }
                    if (node.packMode == PackMode.ByCount)
                    {
                        ABFieldHelp.LabelWithHelp("每包资源数", "每包资源数（按数量切片合包）", ABHelpTexts.PackAssetsPerBundle);
                        node.assetsPerBundle = ABFieldHelp.IntFieldNoLabel(node.assetsPerBundle, "每包资源数（按数量切片合包）", ABHelpTexts.PackAssetsPerBundle);
                        if (node.assetsPerBundle <= 0) EditorGUILayout.HelpBox("每包资源数必须大于 0。", MessageType.Error);
                        EditorGUILayout.HelpBox(ABPackRulePresentation.CountHint, MessageType.None);
                    }
                    DrawUpstreamScan(node);
                    if (node.packMode != PackMode.PerAsset)
                    {
                        string effectiveName = graph.ResolveGroupName(node);
                        EditorGUI.BeginChangeCheck();
                        string editedName = ABFieldHelp.TextField("逻辑分组名", effectiveName, ABHelpTexts.PackBundleName);
                        if (EditorGUI.EndChangeCheck()) { node.bundleName = editedName; node.customBundleName = true; }
                        if (ABBuildGraph.UsesDirectoryGroupName(node))
                            EditorGUILayout.HelpBox("默认取上游资源输入的首个所选目录名；单文件取所在目录名。可直接修改，修改后不再跟随输入变化。", MessageType.None);
                        else if (GUILayout.Button("恢复使用所选目录名")) { node.bundleName = ""; node.customBundleName = false; GUI.changed = true; }
                    }
                }
                if (node.kind == BuildNodeKind.Output)
                {
                    ABFieldHelp.HeaderWithHelp("阶段输出说明", "校验 / 构建输出节点角色说明", ABHelpTexts.OutputNodeRole);
                    if (graph.deliveryMode != ABDeliveryMode.FullLocal)
                        EditorGUILayout.HelpBox("当前节点角色：" + OutputHintText(node), MessageType.Info);
                    EditorGUILayout.HelpBox("可批量管理接入此输出的路径。仅断开保留节点；删除分支保留其他路径仍使用的共享节点，不删除源资源。", MessageType.None);
                    if (GUILayout.Button("批量断开 / 删除接入路径…")) OpenOutputBranches(graph, node.id);
                }
                foreach (var edge in graph.edges.Where(e => e.to == node.id || e.from == node.id).ToArray())
                {
                    var from = graph.nodes.Find(n => n.id == edge.from); var to = graph.nodes.Find(n => n.id == edge.to);
                    bool lockedEdge = graph.IsLockedCollectionEdge(edge, out _);
                    if (GUILayout.Button((lockedEdge ? "🔒 " : "") + "断开：" + from?.title + " → " + to?.title)) { Disconnect(edge); if (!lockedEdge) GUI.changed = true; }
                }
            }
            if (EditorGUI.EndChangeCheck()) { EditorUtility.SetDirty(graph); stale = true; }
            if (node != null && selectedNodes.Count <= 1 && GUILayout.Button((node.collectedLocked || graph.IsProtectedRoleOutput(node) ? "🔒 " : "") + "删除选中节点")) DeleteSelected();
            DrawMultiNodeSelectionInspector();
            DrawCommentInspector();
        }

        void DrawLoginCollectionBox()
        {
            if (graph.deliveryMode == ABDeliveryMode.FullLocal) return;
            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            string targetStageLabel = ABBuildGraph.TierShortLabel(graph.RequiredCollectionTier()) + "输出";
            ABFieldHelp.HeaderWithHelp("登录界面 AB 自动收集（锁定至" + targetStageLabel + "）", "登录界面 AB 自动收集与锁定说明", ABHelpTexts.LoginCollection);
            var lockedSource = graph.nodes.FirstOrDefault(n => n != null && n.kind == BuildNodeKind.Source && n.collectedLocked);
            int lockedCount = lockedSource?.lockedSourceGuids?.Count ?? 0;
            if (lockedCount > 0)
                EditorGUILayout.LabelField("已锁定必需资源：" + lockedCount + " 项" + (string.IsNullOrEmpty(lockedSource.collectedStamp) ? "" : " · " + lockedSource.collectedStamp), EditorStyles.miniLabel);
            else
                EditorGUILayout.LabelField("尚未生成登录收集锁定节点；运行登录界面即可自动采集并防误删锁定。", EditorStyles.wordWrappedMiniLabel);

            if (ABLoginCollectionTracker.IsCollecting)
            {
                EditorGUILayout.HelpBox("正在采集运行期加载的 AB / 资源（已捕获 " + ABLoginCollectionTracker.PendingCollectedCount + " 项）。在游戏窗口走完登录界面后退出 PlayMode，或点击下方按钮立即写入。", MessageType.Info);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("⏹ 立即写入锁定节点"))
                    {
                        int count = ABLoginCollectionTracker.StopAndCommitCollection(graph);
                        stale = true;
                        ShowNotification(new GUIContent(count > 0 ? "已锁定 " + count + " 个必需资源" : "本次未捕获到新资源"));
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("取消采集", GUILayout.Width(74)))
                    {
                        ABLoginCollectionTracker.CancelCollection();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            else
            {
                string btnText = lockedCount > 0 ? "▶ 重新运行登录收集（刷新锁定列表）" : "▶ 运行登录界面收集必需 AB";
                if (GUILayout.Button(btnText))
                {
                    try
                    {
                        AssetDatabase.SaveAssetIfDirty(graph);
                        ABLoginCollectionTracker.StartCollection(graph, enterPlayModeIfStopped: true);
                    }
                    catch (Exception ex)
                    {
                        NotifyLockBlocked("启动登录收集", ex.Message);
                    }
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndVertical();
        }

        void RefreshTree() { tree.SetPlan(plan, reverse, treeRoot); dependencyGraph.SetPlan(plan, reverse, treeRoot); }
        void DrawDependencies(Rect area)
        {
            if (plan == null) { EditorGUI.HelpBox(new Rect(area.x + 6, area.y + 6, Mathf.Max(0, area.width - 12), 48), "先执行预览 / 校验。依赖树只读取缓存结果，不在每帧扫描工程。", MessageType.Info); return; }
            string hint = DependencyHint(dependencyListMode, reverse);
            float hintHeight = Mathf.Max(32, EditorStyles.helpBox.CalcHeight(new GUIContent(hint), Mathf.Max(1, area.width - 12)));
            var layout = ABWindowLayout.DependencyPanel(area, hintHeight);
            GUI.Label(new Rect(layout.title.x, layout.title.y, Mathf.Max(0, layout.title.width - 152), layout.title.height), new GUIContent(plan.actualDependencies ? "实际 AB 依赖（Manifest）" : "预估 AB 依赖（构建前）", "预览来自 AssetDatabase 分析；构建后以 Unity Manifest 实际依赖为准。"), EditorStyles.boldLabel);
            bool listMode = GUI.Toolbar(new Rect(layout.title.xMax - 144, layout.title.y, 144, 22), dependencyListMode ? 1 : 0, DependencyViews) == 1;
            if (listMode != dependencyListMode) { dependencyGraph.minimap.Cancel(); dependencyListMode = listMode; Repaint(); GUIUtility.ExitGUI(); }
            bool next = GUI.Toolbar(layout.direction, reverse ? 1 : 0, Directions) == 1;
            if (next != reverse) { reverse = next; RefreshTree(); }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(selectedBundle)))
                if (GUI.Button(layout.root, "选中包作为根")) { treeRoot = selectedBundle; RefreshTree(); }
            if (GUI.Button(layout.allRoots, "全部根包")) { treeRoot = null; RefreshTree(); }
            if (GUI.Button(layout.collapse, "收起")) { if (dependencyListMode) tree.CollapseAll(); else dependencyGraph.Collapse(); }
            EditorGUI.HelpBox(layout.hint, hint, MessageType.None);
            if (layout.tree.height > 0)
            {
                if (dependencyListMode) tree.OnGUI(layout.tree);
                else
                {
                    string picked = dependencyGraph.OnGUI(layout.tree, selectedBundle, Repaint);
                    if (picked != null && picked != selectedBundle) { selectedBundle = picked; detailScroll = Vector2.zero; Repaint(); GUIUtility.ExitGUI(); }
                }
            }
            if (layout.details.height <= 0) return;
            GUI.Box(layout.details, GUIContent.none, EditorStyles.helpBox);
            GUILayout.BeginArea(new Rect(layout.details.x + 6, layout.details.y + 6, Mathf.Max(0, layout.details.width - 12), Mathf.Max(0, layout.details.height - 12)));
            BundleDetails();
            GUILayout.EndArea();
        }
        internal static string DependencyHint(bool list, bool reversed)
        {
            if (list) return reversed ? "向下展开 = 谁在使用这个包。“被引用”是直接引用它的包数。" : "向下展开 = 这个包需要加载哪些依赖包。同一依赖可出现在多个父包下，不代表重复打包。";
            return (reversed ? "反向展开引用者；" : "正向展开依赖包；") + "箭头始终表示 A 依赖 B。共享包仅一个节点，黄色线关联选中包。只读展示，不修改分包。";
        }
        void BundleDetails()
        {
            detailScroll = EditorGUILayout.BeginScrollView(detailScroll);
            var bundle = tree.FindBundle(selectedBundle);
            if (bundle == null) EditorGUILayout.LabelField("选择一个 AB 查看资源与依赖。");
            else
            {
                EditorGUILayout.LabelField(ABBundleDisplay.Title(bundle), EditorStyles.boldLabel);
                EditorGUILayout.LabelField(ABBundleDisplay.Kind(bundle, plan) + " · " + bundle.assets.Count + " 个资源 · " + bundle.dependencies.Count + " 个依赖 · 被 " + tree.ReferenceCount(bundle.name) + " 个包引用", EditorStyles.wordWrappedLabel);
                if (plan.deliveryMode != ABDeliveryMode.FullLocal)
                {
                    string tierDesc = ABBuildGraph.TierShortLabel(bundle.effectiveTier) + " [" + bundle.FormatTierColumn() + "]";
                    if (bundle.effectiveTier < bundle.explicitTier)
                        tierDesc += "（由 " + ABBuildGraph.TierShortLabel(bundle.explicitTier) + " 自动提权）";
                    EditorGUILayout.LabelField("生效交付阶段", tierDesc);
                }
                EditorGUILayout.LabelField("源文件合计（不是 AB 大小）", (bundle.sourceBytes / 1048576.0).ToString("F3") + " M");
                if (bundle.builtBytes > 0)
                    EditorGUILayout.LabelField("实际构建 AB 大小", (bundle.builtBytes / 1048576.0).ToString("F3") + " M");
                if (bundle.oversizeWarn)
                    EditorGUILayout.HelpBox("边玩边下包体超过阈值（当前 " + (bundle.EffectiveSizeBytes / 1048576.0).ToString("F2") + " MiB，阈值 " + graph.onDemandWarnMB.ToString("F2") + " MiB），建议拆分包粒度。", bundle.oversizeError ? MessageType.Error : MessageType.Warning);
                EditorGUILayout.LabelField("包内资源（点击定位）", EditorStyles.boldLabel);
                foreach (var asset in bundle.assets)
                    if (GUILayout.Button(new GUIContent((plan.explicitAssets.Contains(asset) ? "[入口] " : "[依赖] ") + Path.GetFileName(asset), AssetDatabase.GetCachedIcon(asset), asset), EditorStyles.linkLabel)) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(asset));
                EditorGUILayout.Space(); EditorGUILayout.LabelField("它依赖的包（" + bundle.dependencies.Count + "）", EditorStyles.boldLabel);
                if (bundle.dependencies.Count == 0) EditorGUILayout.LabelField("无直接依赖", EditorStyles.miniLabel);
                foreach (var dep in bundle.dependencies) BundleLink(dep);
                EditorGUILayout.LabelField("引用它的包（" + tree.ReferenceCount(bundle.name) + "）", EditorStyles.boldLabel);
                if (tree.ReferenceCount(bundle.name) == 0) EditorGUILayout.LabelField("无其他包直接引用", EditorStyles.miniLabel);
                foreach (var parent in plan.bundles.Where(b => b.dependencies.Contains(bundle.name))) BundleLink(parent.name);
                EditorGUILayout.Space();
                showBundleTechnical = EditorGUILayout.Foldout(showBundleTechnical, "技术信息：AB 名 / 完整路径 / 规则", true);
                if (showBundleTechnical)
                {
                    EditorGUILayout.SelectableLabel(bundle.name, GUILayout.Height(22));
                    if (GUILayout.Button("复制 AB 文件名")) EditorGUIUtility.systemCopyBuffer = bundle.name;
                    EditorGUILayout.LabelField("规则键", bundle.label, EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField("分包规则", bundle.rule, EditorStyles.wordWrappedMiniLabel);
                    foreach (var asset in bundle.assets) EditorGUILayout.SelectableLabel(asset, EditorStyles.wordWrappedMiniLabel, GUILayout.Height(34));
                    EditorGUILayout.LabelField("资源引用依据（实际包边以 Manifest 为准）", EditorStyles.boldLabel);
                    foreach (var reason in plan.dependencyReasons.Where(r => r.StartsWith(bundle.name + "\t", StringComparison.Ordinal)).Take(100)) EditorGUILayout.LabelField(reason.Replace('\t', '\n'), EditorStyles.wordWrappedMiniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
        }
        void BundleLink(string key)
        {
            var bundle = tree.FindBundle(key);
            var caption = new GUIContent("→ " + tree.DisplayTitle(key), bundle == null ? key : ABBundleDisplay.Tooltip(bundle));
            if (GUILayout.Button(caption, EditorStyles.linkLabel)) { selectedBundle = key; detailScroll = Vector2.zero; Repaint(); }
        }
        void DrawReport(Rect area)
        {
            GUILayout.BeginArea(area); reportScroll = EditorGUILayout.BeginScrollView(reportScroll);
            if (plan == null) EditorGUILayout.HelpBox("尚未预览。", MessageType.Info);
            else
            {
                EditorGUILayout.LabelField(plan.bundles.Count + " 个 AB / " + plan.assetOwners.Count + " 个包内资源 / " + plan.directAudios.Count + " 个直拷文件 / " + plan.errors.Count + " 错误 / " + plan.warnings.Count + " 提示", EditorStyles.boldLabel);
                if (plan.deliveryMode != ABDeliveryMode.FullLocal)
                {
                    DrawTierSummaryCard();
                }
                if (plan.oversizeOnDemandBundles.Count > 0)
                {
                    DrawOversizeOnDemandAlertCard();
                }
                foreach (var error in plan.errors) EditorGUILayout.HelpBox(error, MessageType.Error);
                foreach (var warning in plan.warnings.Take(150)) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                bundleSearch = EditorGUILayout.TextField("搜索包 / 资源", bundleSearch);
                int shown = 0;
                foreach (var b in plan.bundles.Where(b => string.IsNullOrEmpty(bundleSearch) || b.label.IndexOf(bundleSearch, StringComparison.OrdinalIgnoreCase) >= 0 || b.assets.Any(p => p.IndexOf(bundleSearch, StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    if (++shown > 250) { EditorGUILayout.LabelField("最多显示 250 个结果，请缩小搜索范围。"); break; }
                    if (GUILayout.Button(new GUIContent(ABBundleDisplay.Title(b) + "  [" + ABBundleDisplay.Kind(b, plan) +
                        (plan.deliveryMode != ABDeliveryMode.FullLocal ? " / " + ABBuildGraph.TierShortLabel(b.effectiveTier) : "") +
                        " / " + b.assets.Count + " 资源 / " + b.dependencies.Count + " 依赖]", ABBundleDisplay.Tooltip(b)), EditorStyles.miniButton)) { selectedBundle = b.name; treeRoot = b.name; RefreshTree(); tab = 1; }
                }
            }
            EditorGUILayout.EndScrollView(); GUILayout.EndArea();
        }

        // 每份计划只统计一次，避免在 IMGUI 重绘时反复读取清单。
        BuildPlan tierSummaryPlan;
        string[] tierSummaryLines;

        void DrawTierSummaryCard()
        {
            if (tierSummaryPlan != plan)
            {
                tierSummaryLines = TierSummary(plan).ToArray();
                tierSummaryPlan = plan;
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(tierSummaryLines[0], EditorStyles.boldLabel);
                for (int i = 1; i < tierSummaryLines.Length; ++i)
                    EditorGUILayout.LabelField(tierSummaryLines[i], EditorStyles.wordWrappedLabel);
            }
        }

        static IEnumerable<string> TierSummary(BuildPlan result)
        {
            bool built = !string.IsNullOrEmpty(result.buildDirectory);
            bool threeStage = ABBuildGraph.IsThreeStage(result.deliveryMode);
            FileListDataLoader manifest = null;
            long metadataBytes = 0;
            string note = "预估源体积，未含索引和清单";
            if (built)
            {
                try
                {
                    // 三段式取本次构建的版本指针，不能用可能已被另一次构建替换的根目录 version.txt。
                    string listPath = Path.Combine(result.builtDirectory, "fileList.txt");
                    if (threeStage)
                    {
                        string version = Path.Combine(result.buildDirectory, "version.txt");
                        if (!AutoUpdate.AutoUpdateMgr.GetResVerByFileName(version, out _, out string hash, out _) ||
                            !Guid.TryParseExact(hash, "N", out _))
                            throw new InvalidDataException("无效的主清单哈希");
                        string dir = string.IsNullOrEmpty(result.sharedAbDirectory) ? Path.Combine(result.outputRoot, "ab") : result.sharedAbDirectory;
                        listPath = Path.Combine(dir, hash + ".txt");
                    }
                    byte[] bytes = File.ReadAllBytes(listPath);
                    var loader = new FileListDataLoader(System.Text.Encoding.UTF8.GetString(bytes));
                    if (!loader.TryGetEntry("AssetBundles.xml", out var index))
                        throw new InvalidDataException("清单缺少资源索引");
                    long versionBytes = threeStage ? 0 : new FileInfo(Path.Combine(result.builtDirectory, "version.txt")).Length;
                    metadataBytes = bytes.LongLength + index.fileSize + versionBytes;
                    manifest = loader;
                    note = "实际文件体积";
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    note = "清单不可用，仅统计 AB 与直拷，" + ex.Message;
                }
            }

            // 直拷文件可能有多个逻辑地址，构建后按同一阶段的实际下载文件去重。
            string ContentKey(string key) => manifest != null && manifest.TryGetEntry(key, out var entry) ? entry.contentMd5 : key;
            var items = result.bundles.Select(b => (tier: b.effectiveTier, group: b.FormatTierColumn().Substring(2),
                raw: false, key: threeStage && manifest != null ? ContentKey(ABGraphPlanner.RuntimeBundleName(b.name)) : b.name,
                bytes: b.EffectiveSizeBytes))
                .Concat(result.directAudios.Select(a => (tier: a.effectiveTier, group: a.FormatTierColumn().Substring(2),
                    raw: true, key: ContentKey(a.manifestKey), bytes: a.sourceBytes))).ToList();

            string MiB(long bytes) => (bytes / 1048576.0).ToString("F3") + " MiB";
            string Summary(ABDeliveryTier tier, string group = null)
            {
                var files = items.Where(x => x.tier == tier && (group == null || x.group == group))
                    .GroupBy(x => x.key, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                int rawCount = files.Count(x => x.raw);
                long rawBytes = files.Where(x => x.raw).Sum(x => x.bytes);
                long abBytes = files.Where(x => !x.raw).Sum(x => x.bytes);
                long extra = tier == ABDeliveryTier.FirstPackage ? metadataBytes : 0;
                string line = MiB(abBytes + rawBytes + extra) + "    AB " + (files.Count - rawCount) + " 个 / " + MiB(abBytes) +
                    "    直拷 " + rawCount + " 个 / " + MiB(rawBytes);
                if (extra > 0) line += (threeStage ? "    索引及清单 " : "    索引、清单及版本 ") + MiB(extra);
                return line;
            }

            yield return "分阶段包体统计（" + note + "）";
            foreach (var tier in ABBuildGraph.ExpectedOutputTiers(result.deliveryMode))
            {
                int promoted = result.bundles.Count(b => b.effectiveTier == tier && b.effectiveTier < b.explicitTier);
                yield return ABBuildGraph.TierShortLabel(tier) + "：" + Summary(tier) +
                    (promoted > 0 ? "（含自动提权依赖 " + promoted + " 个）" : "");
                if (tier != ABDeliveryTier.Secondary || !threeStage) continue;
                foreach (var group in items.Where(x => x.tier == tier).Select(x => x.group).Distinct()
                    .OrderBy(g => g == "base" ? "" : g, StringComparer.Ordinal))
                    yield return "    • 章节组 [" + group + "]：" + Summary(tier, group);
            }
        }

        void DrawOversizeOnDemandAlertCard()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool anySevere = plan.oversizeOnDemandBundles.Any(b => b.oversizeError);
                EditorGUILayout.HelpBox(string.Format(
                    "检测到 {0} 个【边玩边下载】AB 超过单包告警阈值（{1:F2} MiB）！小游戏运行期按需 HTTP 下载超大包易引发界面卡顿与 200MB 缓存抖动，请拆分或移入二次下载。",
                    plan.oversizeOnDemandBundles.Count, graph.onDemandWarnMB), anySevere ? MessageType.Error : MessageType.Warning);
                foreach (var b in plan.oversizeOnDemandBundles.Take(25))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        double mb = b.EffectiveSizeBytes / 1048576.0;
                        EditorGUILayout.LabelField((b.oversizeError ? "🔴 " : "🟠 ") + ABBundleDisplay.Title(b) + string.Format("  ({0:F2} MiB · {1} 资源)", mb, b.assets.Count));
                        if (!string.IsNullOrEmpty(b.packNodeId) && GUILayout.Button("定位分包节点", GUILayout.Width(96)))
                        {
                            tab = 0;
                            LocateRecipeNode(graph, b.packNodeId);
                            GUIUtility.ExitGUI();
                        }
                        if (GUILayout.Button("查看包详情", GUILayout.Width(84)))
                        {
                            selectedBundle = b.name;
                            treeRoot = b.name;
                            RefreshTree();
                            tab = 1;
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }
    }
}
