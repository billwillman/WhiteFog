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
        internal Action<GenericMenu, Rect> outputMenuPresenter; // Optional Editor test presenter; null uses the native menu.
        const float NodeWidth = 210, NodeHeight = 92;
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
        void OnUndo() { previewJob?.Cancel(); publish?.Invalidate(); stale = true; connecting = dragging = null; Repaint(); }
        void OnProjectChanged() { previewJob?.Cancel(); previewCache?.Clear(); stale = true; publish?.Invalidate(); Repaint(); } // No scanning during repaint/import.
        public void SetGraph(ABBuildGraph value) { upstreamScan = null; publish?.Invalidate(); CloseNodeSearch(); previewJob?.Cancel(); previewMessage = ""; recipeMinimap?.Cancel(); dependencyGraph?.minimap.Cancel(); graph = value; plan = null; tree?.SetPlan(null, false, null); dependencyGraph?.SetPlan(null, false, null); selectedNode = null; selectedBundle = null; connecting = dragging = null; stale = true; Repaint(); }
        void Change(string description)
        { previewJob?.Cancel(); publish?.Invalidate(); Undo.RecordObject(graph, description); EditorUtility.SetDirty(graph); stale = true; }

        internal bool ArrangeRecipe(ABBuildGraph expected)
        {
            if (!IsCurrentGraph(expected)) return false;
            if (!ABRecipeLayout.TryCalculate(graph, out var positions, out string error))
            { ShowNotification(new GUIContent(error)); return false; }
            if (positions.Count == 0) return false;
            // View-only edit: leave the current preview/job, selection, settings and
            // connections alone. Keep zoom readable and reveal the first branches.
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("重新布局 AB 节点"); Undo.RecordObject(graph, "重新布局 AB 节点");
            foreach (var pair in positions) pair.Key.position = pair.Value;
            graph.pan = new Vector2(25, 45);
            connecting = dragging = null; recipeMinimap.Cancel();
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
                    if (graph.target == BuildTarget.WebGL || EditorUtility.DisplayDialog("构建 AB", "目标平台：" + graph.target + "\n输出目录：" + graph.outputRoot + "\n已有同版本产物会保留。", "构建", "取消"))
                        Preview(true);
                    GUIUtility.ExitGUI();
                }
                if (GUI.Button(new Rect(x + 225, y, 88, 20), "导入目录规则", EditorStyles.toolbarButton)) { OpenDirectoryImport(); GUIUtility.ExitGUI(); }
            }
            if (plan != null && !string.IsNullOrEmpty(plan.outputRoot) && GUI.Button(new Rect(Mathf.Max(x + 317, position.width - 116), y, 110, 20), "打开输出目录", EditorStyles.toolbarButton)) EditorUtility.RevealInFinder(plan.outputRoot);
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
            foreach (var node in lookup.Values) recipeMinimap.AddNode(new Rect(node.position, new Vector2(NodeWidth, NodeHeight)), node.id == selectedNode);
            foreach (var edge in graph.edges)
                if (lookup.TryGetValue(edge.from, out var a) && lookup.TryGetValue(edge.to, out var b))
                    recipeMinimap.AddEdge(a.position + new Vector2(NodeWidth, NodeHeight * .5f), b.position + new Vector2(0, NodeHeight * .5f));
            recipeMinimap.Prepare(viewport, graph.pan, graph.zoom);
            bool minimapInput = recipeMinimap.HandleInput(ref graph.pan, graph.zoom, () => Undo.RecordObject(graph, "小地图平移视野"));
            if (recipeMinimap.PanChanged) { EditorUtility.SetDirty(graph); Repaint(); }
            foreach (var edge in graph.edges)
                if (lookup.TryGetValue(edge.from, out var from) && lookup.TryGetValue(edge.to, out var to)) Curve(OutPort(from), InPort(to), new Color(.4f, .75f, .95f), viewport);
            if (connecting != null && lookup.TryGetValue(connecting, out var source)) Curve(OutPort(source), Event.current.mousePosition, Color.yellow, viewport);
            foreach (var node in graph.nodes)
            {
                var rect = NodeRect(node);
                EditorGUI.DrawRect(rect, node.id == selectedNode ? new Color(.24f, .36f, .46f) : new Color(.21f, .23f, .27f));
                DrawRecipeLocationHighlight(node, rect);
                GUI.Label(new Rect(rect.x + 10, rect.y + 7, rect.width - 20, 20), node.title, EditorStyles.boldLabel);
                GUI.Label(new Rect(rect.x + 10, rect.y + 29, rect.width - 20, 20), ABBuildGraph.KindName(node.kind));
                string hint = node.kind == BuildNodeKind.Pack ? (node.packMode == PackMode.ByCount ? "每 " + node.assetsPerBundle + " 个资源一个 AB" : PackName(node.packMode)) : node.kind == BuildNodeKind.Source ? node.sourceGuids.Count + " 个输入" : node.kind == BuildNodeKind.Output ? "ResourceManager 格式" : "路径 / 类型筛选";
                if (plan != null && plan.nodeCounts.TryGetValue(node.id, out int count)) hint += " · " + count + " 资源";
                GUI.Label(new Rect(rect.x + 10, rect.y + 52, rect.width - 20, 20), new GUIContent(hint, node.kind == BuildNodeKind.Pack ? ABPackRulePresentation.Labels[(int)node.packMode] : hint), EditorStyles.miniLabel);
                if (node.kind != BuildNodeKind.Source) EditorGUI.DrawRect(new Rect(InPort(node) - Vector2.one * 5, Vector2.one * 10), Color.cyan);
                if (node.kind != BuildNodeKind.Output) EditorGUI.DrawRect(new Rect(OutPort(node) - Vector2.one * 5, Vector2.one * 10), Color.yellow);
            }
            GUI.Label(new Rect(12, canvas.height - 28, canvas.width - 24, 22), "空白右键添加 · 分包/黄端口右键选输出 · 拖端口连线 · 中键平移 · 滚轮缩放", EditorStyles.miniLabel);
            bool overArrange = arrange.Contains(Event.current.mousePosition);
            using (new EditorGUI.DisabledScope(graph.nodes.Count == 0))
                if (arrange.width > 0 && GUI.Button(arrange, new GUIContent("重新布局", "按输入 → 筛选 → 分包 → 输出整理全部节点；保留缩放，视野回到左上角。支持一次撤销，不改规则或连接，不触发预览 / 构建。"), EditorStyles.miniButton)) ArrangeRecipe(graph);
            bool overSearch = search.Contains(Event.current.mousePosition);
            if (search.width > 0 && GUI.Button(search, new GUIContent("搜索节点", "Ctrl+F 搜索名称 / 路径 / 逻辑分组；点击结果定位。F 定位当前选中节点，保持缩放。"), EditorStyles.miniButton)) OpenNodeSearch(search);
            if (!minimapInput && ((!overArrange && !overSearch) || Event.current.type == EventType.MouseUp || Event.current.type == EventType.ScrollWheel || Event.current.isKey)) HandleCanvas(viewport);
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
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { connecting = dragging = null; e.Use(); Repaint(); return; }
            if (e.type == EventType.MouseMove && connecting != null) Repaint();
            if (!canvas.Contains(e.mousePosition) && e.type != EventType.MouseUp) return;
            if (e.type == EventType.ScrollWheel)
            {
                Change("缩放节点视图"); float next = Mathf.Clamp(graph.zoom * (e.delta.y > 0 ? .9f : 1.1f), .55f, 1.5f);
                graph.pan = e.mousePosition - (e.mousePosition - graph.pan) * (next / graph.zoom); graph.zoom = next; e.Use();
            }
            if (e.type == EventType.ContextClick)
            {
                var output = OutputAtBranchMenu(e.mousePosition);
                if (output != null)
                {
                    selectedNode = output.id; connecting = dragging = null;
                    OutputBranchesMenu(output).ShowAsContext(); e.Use(); Repaint(); return;
                }
                var pack = PackAtOutputMenu(e.mousePosition);
                if (pack != null)
                {
                    selectedNode = pack.id; connecting = dragging = null;
                    PackOutputMenu(pack).ShowAsContext(); e.Use(); Repaint(); return;
                }
                var point = (e.mousePosition - graph.pan) / graph.zoom; var menu = new GenericMenu();
                foreach (BuildNodeKind kind in Enum.GetValues(typeof(BuildNodeKind)))
                { var capture = kind; menu.AddItem(new GUIContent("添加/" + ABBuildGraph.KindName(kind)), false, () => { Change("添加节点"); selectedNode = graph.Add(capture, point).id; }); }
                var expected = graph;
                menu.AddItem(new GUIContent("重新布局"), false, () => ArrangeRecipe(expected));
                menu.AddItem(new GUIContent("重置视图"), false, () => { Change("重置视图"); graph.pan = new Vector2(25, 45); graph.zoom = 1; }); menu.ShowAsContext(); e.Use();
            }
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                foreach (var node in graph.nodes.AsEnumerable().Reverse())
                {
                    if (node.kind != BuildNodeKind.Output && Vector2.Distance(e.mousePosition, OutPort(node)) < 12) { connecting = node.id; e.Use(); Repaint(); return; }
                    if (node.kind != BuildNodeKind.Source && Vector2.Distance(e.mousePosition, InPort(node)) < 12 && connecting != null)
                    { Connect(connecting, node); connecting = null; e.Use(); return; }
                    if (NodeRect(node).Contains(e.mousePosition)) { selectedNode = node.id; dragging = node.id; Change("移动节点"); GUI.FocusControl(null); e.Use(); return; }
                }
                selectedNode = null; connecting = null; Repaint();
            }
            if (e.type == EventType.MouseDrag)
            {
                if (e.button == 2) { Change("平移节点视图"); graph.pan += e.delta; e.Use(); }
                else if (dragging != null && e.button == 0) { var n = graph.nodes.Find(n0 => n0.id == dragging); if (n != null) { n.position += e.delta / graph.zoom; EditorUtility.SetDirty(graph); } e.Use(); }
                Repaint();
            }
            if (e.type == EventType.MouseUp)
            {
                if (connecting != null)
                    foreach (var node in graph.nodes)
                        if (node.kind != BuildNodeKind.Source && Vector2.Distance(e.mousePosition, InPort(node)) < 14) { Connect(connecting, node); connecting = null; break; }
                dragging = null; Repaint();
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete && !EditorGUIUtility.editingTextField && selectedNode != null) { DeleteSelected(); e.Use(); }
        }
        void Connect(string from, BuildNode to)
        {
            var source = graph.nodes.Find(n => n.id == from);
            if (source == null || source.id == to.id || !ABBuildGraph.CanConnect(source.kind, to.kind) || graph.edges.Any(e => e.from == from && e.to == to.id)) return;
            Change("连接节点"); graph.edges.Add(new BuildEdge(from, to.id)); Repaint();
        }
        void DeleteSelected()
        { Change("删除节点"); graph.nodes.RemoveAll(n => n.id == selectedNode); graph.edges.RemoveAll(e => e.from == selectedNode || e.to == selectedNode); selectedNode = null; connecting = dragging = null; Repaint(); }
        void Disconnect(BuildEdge edge)
        {
            if (!graph.edges.Contains(edge)) return;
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
            var anchor = EditorGUI.PrefixLabel(row, new GUIContent("输出节点"));
            if (Event.current.type == EventType.Repaint) PackOutputButtonScreenRect = GUIUtility.GUIToScreenRect(anchor);
            if (EditorGUI.DropdownButton(anchor, new GUIContent(label, "选择已有的校验 / 构建输出节点，自动连接；不启动构建。"), FocusType.Keyboard))
            {
                var menu = PackOutputMenu(pack);
                if (outputMenuPresenter != null) outputMenuPresenter(menu, anchor);
                else menu.DropDown(anchor); // Local rect: GenericMenu applies GUI/scroll-to-screen conversion once.
            }
        }
        static string PackName(PackMode mode) => ABPackRulePresentation.ShortName(mode);

        void DrawUpstreamScan(BuildNode pack)
        {
            if (upstreamScan == null) upstreamScan = new ABUpstreamScanSummary();
            upstreamScan.Refresh(graph, pack.id);
            EditorGUILayout.HelpBox(upstreamScan.Text, MessageType.None);
            EditorGUILayout.HelpBox(ABPackRulePresentation.ScanHint, MessageType.None);
        }

        void Inspector()
        {
            EditorGUILayout.LabelField("构建设置", EditorStyles.boldLabel);
            // Record before fields mutate serialized data; only dirty when values change.
            Undo.RecordObject(graph, "编辑 AB 配置"); EditorGUI.BeginChangeCheck();
            graph.target = (BuildTarget)EditorGUILayout.EnumPopup("平台", graph.target);
            if (graph.target == BuildTarget.WebGL && EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
            {
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                    EditorGUILayout.HelpBox("当前编辑器未检测到 WebGL 构建模块。", MessageType.Error);
                else if (GUILayout.Button("将当前工程切换到 WebGL"))
                    EditorApplication.delayCall += () => EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildTargetGroup.WebGL, BuildTarget.WebGL);
            }
            graph.compression = (BundleCompression)EditorGUILayout.EnumPopup("压缩", graph.compression);
            ABPublishPanel.PerformanceFields(graph);
            graph.outputRoot = EditorGUILayout.TextField("输出目录", graph.outputRoot);
            ABPublishPanel.VersionFields(graph);
            EditorGUILayout.HelpBox("输出到 outPath/ 或 BuildOutput/ 子目录；不覆盖正式资源。@、_ 均为普通名称。默认外部依赖单独分包。", MessageType.None);
            var node = graph.nodes.Find(n => n.id == selectedNode);
            if (node != null)
            {
                EditorGUILayout.Space(); EditorGUILayout.LabelField(ABBuildGraph.KindName(node.kind), EditorStyles.boldLabel);
                node.title = EditorGUILayout.TextField("节点名称", node.title);
                if (node.kind == BuildNodeKind.Source)
                {
                    node.recursive = EditorGUILayout.Toggle(new GUIContent("递归扫描子目录", "开启：收集所选目录下各级子目录的有效资源；关闭：只收集所选目录直属资源。仅控制收集范围，如何分包由下游分包节点决定。"), node.recursive);
                    for (int i = 0; i < node.sourceGuids.Count; ++i)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string path = AssetDatabase.GUIDToAssetPath(node.sourceGuids[i]);
                            var asset = AssetDatabase.LoadMainAssetAtPath(path);
                            var next = EditorGUILayout.ObjectField(asset, typeof(UnityEngine.Object), false);
                            if (next != asset && next != null) node.sourceGuids[i] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(next));
                            if (GUILayout.Button("×", GUILayout.Width(24))) { node.sourceGuids.RemoveAt(i--); GUI.changed = true; }
                        }
                    }
                    var added = EditorGUILayout.ObjectField("拖入目录 / 文件", null, typeof(UnityEngine.Object), false);
                    if (added != null)
                    { string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(added)); if (!node.sourceGuids.Contains(guid)) node.sourceGuids.Add(guid); }
                    if (GUILayout.Button("加入 Project 当前选择"))
                        foreach (var asset in Selection.objects)
                        { string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)); if (!string.IsNullOrEmpty(guid) && !node.sourceGuids.Contains(guid)) { node.sourceGuids.Add(guid); GUI.changed = true; } }
                }
                if (node.kind == BuildNodeKind.Filter)
                {
                    node.extensions = EditorGUILayout.TextField("扩展名（逗号分隔）", node.extensions);
                    node.includePattern = EditorGUILayout.TextField("包含路径", node.includePattern);
                    node.excludePattern = EditorGUILayout.TextField("排除路径", node.excludePattern);
                    EditorGUILayout.HelpBox("通配符 * / ?，多条用分号分隔，匹配 Assets/ 开头的完整路径。排除只影响入口；被引用的依赖仍会收集。", MessageType.None);
                }
                if (node.kind == BuildNodeKind.Pack)
                {
                    DrawPackOutputSelector(node);
                    EditorGUILayout.LabelField("分包方式"); // Full-width field keeps the descriptive directory rule readable.
                    node.packMode = (PackMode)EditorGUILayout.Popup((int)node.packMode, ABPackRulePresentation.Labels);
                    if (node.packMode == PackMode.PerDirectory) EditorGUILayout.HelpBox(ABPackRulePresentation.DirectoryHint, MessageType.None);
                    if (node.packMode == PackMode.ByCount)
                    {
                        EditorGUILayout.LabelField("每包资源数");
                        node.assetsPerBundle = EditorGUILayout.IntField(node.assetsPerBundle);
                        if (node.assetsPerBundle <= 0) EditorGUILayout.HelpBox("每包资源数必须大于 0。", MessageType.Error);
                        EditorGUILayout.HelpBox(ABPackRulePresentation.CountHint, MessageType.None);
                    }
                    DrawUpstreamScan(node);
                    if (node.packMode != PackMode.PerAsset)
                    {
                        string effectiveName = graph.ResolveGroupName(node);
                        EditorGUI.BeginChangeCheck();
                        string editedName = EditorGUILayout.TextField("逻辑分组名", effectiveName);
                        if (EditorGUI.EndChangeCheck()) { node.bundleName = editedName; node.customBundleName = true; }
                        if (ABBuildGraph.UsesDirectoryGroupName(node))
                            EditorGUILayout.HelpBox("默认取上游资源输入的首个所选目录名；单文件取所在目录名。可直接修改，修改后不再跟随输入变化。", MessageType.None);
                        else if (GUILayout.Button("恢复使用所选目录名")) { node.bundleName = ""; node.customBundleName = false; GUI.changed = true; }
                    }
                }
                if (node.kind == BuildNodeKind.Output)
                {
                    EditorGUILayout.HelpBox("可批量管理接入此输出的路径。仅断开保留节点；删除分支保留其他路径仍使用的共享节点，不删除源资源。", MessageType.None);
                    if (GUILayout.Button("批量断开 / 删除接入路径…")) OpenOutputBranches(graph, node.id);
                }
                foreach (var edge in graph.edges.Where(e => e.to == node.id || e.from == node.id).ToArray())
                {
                    var from = graph.nodes.Find(n => n.id == edge.from); var to = graph.nodes.Find(n => n.id == edge.to);
                    if (GUILayout.Button("断开：" + from?.title + " → " + to?.title)) { Disconnect(edge); GUI.changed = true; }
                }
            }
            if (EditorGUI.EndChangeCheck()) { EditorUtility.SetDirty(graph); stale = true; }
            if (node != null && GUILayout.Button("删除选中节点")) DeleteSelected();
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
                EditorGUILayout.LabelField("源文件合计（不是 AB 大小）", (bundle.sourceBytes / 1048576.0).ToString("F3") + " M");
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
                EditorGUILayout.LabelField(plan.bundles.Count + " 个 AB / " + plan.assetOwners.Count + " 个资源 / " + plan.errors.Count + " 错误 / " + plan.warnings.Count + " 提示", EditorStyles.boldLabel);
                foreach (var error in plan.errors) EditorGUILayout.HelpBox(error, MessageType.Error);
                foreach (var warning in plan.warnings.Take(150)) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                bundleSearch = EditorGUILayout.TextField("搜索包 / 资源", bundleSearch);
                int shown = 0;
                foreach (var b in plan.bundles.Where(b => string.IsNullOrEmpty(bundleSearch) || b.label.IndexOf(bundleSearch, StringComparison.OrdinalIgnoreCase) >= 0 || b.assets.Any(p => p.IndexOf(bundleSearch, StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    if (++shown > 250) { EditorGUILayout.LabelField("最多显示 250 个结果，请缩小搜索范围。"); break; }
                    if (GUILayout.Button(new GUIContent(ABBundleDisplay.Title(b) + "  [" + ABBundleDisplay.Kind(b, plan) + " / " + b.assets.Count + " 资源 / " + b.dependencies.Count + " 依赖]", ABBundleDisplay.Tooltip(b)), EditorStyles.miniButton)) { selectedBundle = b.name; treeRoot = b.name; RefreshTree(); tab = 1; }
                }
            }
            EditorGUILayout.EndScrollView(); GUILayout.EndArea();
        }
    }
}
