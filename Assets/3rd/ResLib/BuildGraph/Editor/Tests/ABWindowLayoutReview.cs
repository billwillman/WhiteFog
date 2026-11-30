using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly List<string> checks = new List<string>();
        static readonly List<string> guiErrors = new List<string>();
        static double startAfter;
        static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); checks.Add("PASS\t" + message); }
        static void Set(ABBuildGraphWindow window, string name, object value) => typeof(ABBuildGraphWindow).GetField(name, Fields).SetValue(window, value);
        static void Capture(string message, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) guiErrors.Add(message + "\n" + stack); }

        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            if (Application.isBatchMode) throw new InvalidOperationException("Window layout requires the graphical editor; batch mode skips native GUI events.");
            // executeMethod runs before the first editor GUI frame initializes styles.
            startAfter = EditorApplication.timeSinceStartup + 2;
            EditorApplication.update += WaitForGui;
        }
        static void WaitForGui()
        {
            if (EditorApplication.timeSinceStartup < startAfter) return;
            EditorApplication.update -= WaitForGui;
            RunChecks();
        }
        static void RunChecks()
        {
            ABBuildGraphWindow window = null;
            ABBuildGraph config = null;
            var preferenceKeys = new[] { "ResourceBuildGraph.Minimap.Recipe", "ResourceBuildGraph.Minimap.Dependencies" };
            var preferenceExists = preferenceKeys.Select(EditorPrefs.HasKey).ToArray();
            var preferenceValues = preferenceKeys.Select(k => EditorPrefs.GetBool(k, true)).ToArray();
            try
            {
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(1400, 900), new Vector2(760, 620), new Vector2(560, 680) })
                    foreach (float notice in new[] { 0f, 36f, 60f })
                    {
                        var main = ABWindowLayout.Main(size, notice);
                        var d = ABWindowLayout.DependencyPanel(main.content, 36);
                        string label = size + "/notice=" + notice;
                        Check(main.tabs.yMin >= main.actions.yMax && main.content.yMin >= main.tabs.yMax, label + " root toolbar, tabs and content do not overlap");
                        Check(notice == 0 || (main.notice.yMin >= main.tabs.yMax && main.content.yMin >= main.notice.yMax), label + " warning reserves its own height");
                        Check(d.title.yMin >= main.content.yMin && d.direction.yMin >= d.title.yMax && !d.direction.Overlaps(d.root), label + " dependency heading and controls do not overlap");
                        Check(d.hint.yMin >= d.root.yMax && d.tree.yMin >= d.hint.yMax && d.details.yMin >= d.hint.yMax, label + " tree and details below all header rows");
                        Check(!d.tree.Overlaps(d.details) && d.tree.width >= 0 && d.details.width >= 0 && d.tree.height >= 0 && d.details.height >= 0, label + " body panels do not overlap");
                        Check(d.tree.xMax <= size.x && d.details.xMax <= size.x && d.tree.yMax <= size.y && d.details.yMax <= size.y, label + " body remains inside window");
                    }
                var shortWindow = ABWindowLayout.Main(new Vector2(950, 70), 36);
                Check(shortWindow.content.height == 0 && ABWindowLayout.DependencyPanel(shortWindow.content, 32).tree.height == 0, "short window never produces negative body height");

                config = ScriptableObject.CreateInstance<ABBuildGraph>(); config.CreateDefault();
                var plan = new BuildPlan();
                var group = new PlannedBundle { name = "layout_group", label = "group:Antarctica" };
                group.assets.Add("Assets/Fixture/land.asset");
                var other = new PlannedBundle { name = "layout_other", label = "group:Arctic" };
                other.assets.Add("Assets/Fixture/north.asset");
                var shared = new PlannedBundle { name = "layout_shared", label = "asset:assets/fixture/wind.mat" };
                shared.assets.Add("Assets/Fixture/Wind.mat");
                var texture = new PlannedBundle { name = "layout_texture", label = "asset:assets/fixture/wind.png" };
                texture.assets.Add("Assets/Fixture/Wind.png");
                group.dependencies.Add(shared.name); other.dependencies.Add(shared.name); shared.dependencies.Add(texture.name);
                plan.bundles.AddRange(new[] { group, other, shared, texture });
                window = ABBuildGraphWindow.Open(); window.SetGraph(config);
                window.recipeMinimap.SetVisible(false);
                ((ABDependencyGraphView)typeof(ABBuildGraphWindow).GetField("dependencyGraph", Fields).GetValue(window)).minimap.SetVisible(false);
                window.minSize = new Vector2(400, 300); // Exercise a narrow dock's geometry too.
                Set(window, "plan", plan); Set(window, "selectedBundle", group.name);
                typeof(ABBuildGraphWindow).GetMethod("RefreshTree", Fields).Invoke(window, null);
                Application.logMessageReceived += Capture;
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(1400, 900), new Vector2(560, 680) })
                    foreach (bool stale in new[] { false, true })
                    {
                        window.position = new Rect(50, 50, size.x, size.y);
                        Set(window, "tab", 1); Set(window, "stale", stale);
                        Paint(window);
                        // Inspect Unity's *actual* GUILayout cache after Layout/Repaint,
                        // not just the proposed geometry. This catches the original bug:
                        // BeginArea retained the y=0 placeholder from the Layout event.
                        float noticeHeight = stale ? Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent("配置或资产已变化，下方为上次结果。请重新预览；构建始终重新扫描。"), window.position.width - 12)) : 0;
                        float hintHeight = Mathf.Max(32, EditorStyles.helpBox.CalcHeight(new GUIContent(ABBuildGraphWindow.DependencyHint(false, false)), window.position.width - 12));
                        var main = ABWindowLayout.Main(window.position.size, noticeHeight);
                        var d = ABWindowLayout.DependencyPanel(main.content, hintHeight);
                        var expected = new Rect(d.details.x + 6, d.details.y + 6, d.details.width - 12, d.details.height - 12);
                        var areas = CachedAreas(window);
                        Check(areas.Any(r => Near(r, expected)), size + "/stale=" + stale + " actual GUILayout detail area matches fixed bounds: " + string.Join(";", areas));
                        // HostView adds its own full-window (0,0) wrapper; it is
                        // not an AB content panel and necessarily contains tabs.
                        Check(areas.Where(r => r.x != 0 || r.y != 0 || Mathf.Abs(r.width - window.position.width) > 1).All(r => r.yMin >= main.content.yMin), size + "/stale=" + stale + " no actual content area starts in toolbar/tabs");
                    }
                window.position = new Rect(50, 50, 950, 620);
                foreach (int tab in new[] { 0, 2, 3, 1, 0, 1 })
                {
                    Set(window, "tab", tab); Paint(window);
                    Check(guiErrors.Count == 0, "tab " + tab + " Layout/Repaint without GUI errors: " + string.Join("\n", guiErrors));
                }
                Set(window, "dependencyListMode", true); Paint(window);
                Check(guiErrors.Count == 0, "legacy list still draws without GUI errors");
                Set(window, "dependencyListMode", false); Set(window, "stale", false); Paint(window);
                var view = (ABDependencyGraphView)typeof(ABBuildGraphWindow).GetField("dependencyGraph", Fields).GetValue(window);
                Check(view.model.Nodes.Count == 3 && view.model.Edges.Count == 2, "GUI fixture renders two real edges to one shared node");
                var zoom = view.Zoom;
                SendMouse(window, new Event { type = EventType.ScrollWheel, mousePosition = view.Canvas.center, delta = new Vector2(0, 1) });
                Paint(window); Check(view.Zoom < zoom, "native graph wheel event zooms out");
                Set(window, "selectedBundle", null); Paint(window);
                var node = view.model.Nodes[0]; var click = view.WindowNodeRect(node).center;
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = click });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = click }); Paint(window);
                Check((string)typeof(ABBuildGraphWindow).GetField("selectedBundle", Fields).GetValue(window) == group.name, "native node click selects details");
                var beforeDrag = node.position; var delta = new Vector2(20, 14);
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = click });
                SendMouse(window, new Event { type = EventType.MouseDrag, button = 0, mousePosition = click + delta, delta = delta });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = click + delta }); Paint(window);
                Check(Vector2.Distance(node.position, beforeDrag + delta / view.Zoom) < .01f, "native node drag changes only visual position");
                // Keep the injected point away from HostView's native dock margins.
                var beforePan = view.Pan; var empty = view.Canvas.position + new Vector2(20, 20);
                SendMouse(window, new Event { type = EventType.MouseDown, button = 2, mousePosition = empty });
                SendMouse(window, new Event { type = EventType.MouseDrag, button = 2, mousePosition = empty + delta, delta = delta });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 2, mousePosition = empty + delta }); Paint(window);
                Check(Vector2.Distance(view.Pan, beforePan + delta) < .01f, "native middle drag pans canvas");
                beforePan = view.Pan;
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = empty });
                SendMouse(window, new Event { type = EventType.MouseDrag, button = 0, mousePosition = empty + delta, delta = delta });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = empty + delta }); Paint(window);
                Check(Vector2.Distance(view.Pan, beforePan + delta) < .01f, "native left drag on blank canvas pans");
                var sharedRect = view.WindowNodeRect(view.model.FindVisible(shared.name));
                var expandPoint = sharedRect.position + new Vector2(120, 93) * view.Zoom;
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = expandPoint });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = expandPoint }); Paint(window);
                Check(view.model.FindVisible(texture.name) != null && view.model.Edges.Count == 3, "native expand button reveals next dependency node and line");
                Check(guiErrors.Count == 0, "node interactions have no GUI errors: " + string.Join("\n", guiErrors));
                CheckPackOutputInspector(window, config);
                CheckOffscreenLines(window, config, view);
                CheckMinimaps(window, config, view);
                CheckPreviewControls(window);
                CheckRecipeLayout(window);
                CheckNodeSearch(window);
                CheckPackPresentation(window);
                CheckPublishDependencies(window, config);
                CheckRawCopyRules();
                window.SetGraph(null); Paint(window);
                Check(guiErrors.Count == 0, "empty config draws without GUI errors");
                CheckDirectoryImportWindow();
                Application.logMessageReceived -= Capture;
                window.Close(); window = null;
                UnityEngine.Object.DestroyImmediate(config); config = null;
                File.WriteAllLines("Logs/ABWindowLayoutReview.tsv", checks);
                Debug.Log("ABWindowLayoutReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Application.logMessageReceived -= Capture;
                if (window != null) window.Close();
                if (config != null) UnityEngine.Object.DestroyImmediate(config);
                File.WriteAllLines("Logs/ABWindowLayoutReview.tsv", checks.Concat(new[] { "FAIL\t" + ex, string.Join("\n", guiErrors) }));
                Debug.LogException(ex); EditorApplication.Exit(1);
            }
            finally
            {
                for (int i = 0; i < preferenceKeys.Length; i++)
                    if (preferenceExists[i]) EditorPrefs.SetBool(preferenceKeys[i], preferenceValues[i]); else EditorPrefs.DeleteKey(preferenceKeys[i]);
            }
        }

        static void CheckRecipeLayout(ABBuildGraphWindow window)
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            try
            {
                var output = graph.Add(BuildNodeKind.Output, new Vector2(-2000, -2000));
                var packs = new List<BuildNode>();
                var sources = new List<BuildNode>();
                for (int i = 0; i < 5; i++)
                {
                    var source = graph.Add(BuildNodeKind.Source, Vector2.zero); source.title = "Region " + i; sources.Add(source);
                    var pack = graph.Add(BuildNodeKind.Pack, Vector2.zero); pack.title = "Region " + i + " · 分包"; packs.Add(pack);
                    var tail = source;
                    for (int depth = 0; depth < i % 3; depth++)
                    {
                        var filter = graph.Add(BuildNodeKind.Filter, Vector2.zero); filter.title = "Filter " + i + "/" + depth;
                        graph.edges.Add(new BuildEdge(tail.id, filter.id)); tail = filter;
                    }
                    graph.edges.Add(new BuildEdge(tail.id, pack.id)); graph.edges.Add(new BuildEdge(pack.id, output.id));
                }
                graph.edges.Add(new BuildEdge(sources[0].id, packs[1].id)); // fan-out / shared pack
                var loose = graph.Add(BuildNodeKind.Filter, Vector2.zero); loose.title = "未连接的手工规则";
                var snapshot = new ABGraphSnapshot(graph);
                string before = JsonUtility.ToJson(graph);
                Check(ABRecipeLayout.TryCalculate(graph, out var positions, out string error) && positions.Count == graph.nodes.Count, "recipe layout calculates every connected/shared/disconnected node: " + error);
                Check(before == JsonUtility.ToJson(graph), "layout calculation has no graph mutation or asset queries");
                Check(graph.edges.All(e => positions[graph.nodes.Single(n => n.id == e.from)].x < positions[graph.nodes.Single(n => n.id == e.to)].x), "all recipe edges progress left to right across multiple filter depths");
                Check(packs.Select(n => positions[n].x).Distinct().Count() == 1 && positions[output].x > packs.Max(n => positions[n].x), "packs align in one column and output remains rightmost");
                bool overlap = positions.Any(a => positions.Any(b => a.Key != b.Key && new Rect(a.Value, ABRecipeLayout.NodeSize).Overlaps(new Rect(b.Value, ABRecipeLayout.NodeSize))));
                Check(!overlap && positions[loose].y > positions.Where(p => p.Key != loose).Max(p => p.Value.y), "nodes do not overlap and loose work stays in a separate component below");
                graph.nodes.Reverse(); graph.edges.Reverse();
                ABRecipeLayout.TryCalculate(graph, out var reordered, out _);
                Check(positions.All(p => reordered[p.Key] == p.Value), "layout is deterministic after node/edge list reorder");
                graph.nodes.Reverse(); graph.edges.Reverse();
                graph.pan = new Vector2(-500, 800); graph.zoom = .72f;
                window.SetGraph(graph); Set(window, "tab", 0); Set(window, "stale", false); Set(window, "selectedNode", sources[2].id);
                Set(window, "plan", new BuildPlan()); Set(window, "connecting", sources[0].id); Set(window, "dragging", sources[0].id);
                window.recipeMinimap.SetVisible(true); window.position = new Rect(50, 50, 1460, 900); Paint(window);
                string undoState = JsonUtility.ToJson(graph);
                var button = window.RecipeArrangeButtonRect;
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = button.center });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = button.center }); Paint(window);
                Check(positions.All(p => p.Key.position == p.Value), "native re-layout button click applies calculated positions");
                Check(graph.zoom == .72f && graph.pan == new Vector2(25, 45), "re-layout preserves zoom and reveals top-left branches");
                Check(snapshot.Matches(graph) && (string)typeof(ABBuildGraphWindow).GetField("selectedNode", Fields).GetValue(window) == sources[2].id, "re-layout preserves selection, node settings, bundle rules and every connection");
                Check(!(bool)typeof(ABBuildGraphWindow).GetField("stale", Fields).GetValue(window) && typeof(ABBuildGraphWindow).GetField("previewJob", Fields).GetValue(window) == null, "re-layout neither invalidates preview nor starts a new preview/build");
                Check(typeof(ABBuildGraphWindow).GetField("connecting", Fields).GetValue(window) == null && typeof(ABBuildGraphWindow).GetField("dragging", Fields).GetValue(window) == null, "re-layout cancels pending canvas drag/temporary line safely");
                string arranged = JsonUtility.ToJson(graph);
                Undo.PerformUndo(); Check(JsonUtility.ToJson(graph) == undoState, "one Undo restores every node position and prior pan");
                Undo.PerformRedo(); Check(JsonUtility.ToJson(graph) == arranged, "one Redo restores the entire layout");
                Set(window, "stale", false); Paint(window); CaptureWindow(window, "Logs/RecipeRelayout.png");
                Check(window.ArrangeRecipe(graph) && JsonUtility.ToJson(graph) == arranged, "repeated re-layout is idempotent, without vertical drift");
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680), new Vector2(440, 620) })
                {
                    window.position = new Rect(50, 50, size.x, size.y); Paint(window);
                    var action = window.RecipeArrangeButtonRect;
                    var area = ABWindowLayout.Main(size, 0).content;
                    Check(action.yMin >= area.yMin && action.xMax <= area.width - 330 && guiErrors.Count == 0, "re-layout control stays inside canvas at " + size);
                }
                window.SetGraph(null);
                Check(!window.ArrangeRecipe(graph) && JsonUtility.ToJson(graph) == arranged, "stale menu action cannot modify previously selected configuration");

                var filters = graph.nodes.Where(n => n.kind == BuildNodeKind.Filter && n != loose).Take(2).ToArray();
                graph.edges.Add(new BuildEdge(filters[0].id, filters[1].id)); graph.edges.Add(new BuildEdge(filters[1].id, filters[0].id));
                string cyclic = JsonUtility.ToJson(graph);
                Check(!ABRecipeLayout.TryCalculate(graph, out _, out error) && error.Contains("循环") && cyclic == JsonUtility.ToJson(graph), "cycles reject promptly and atomically, rather than hanging or deleting edges");
                graph.edges.RemoveRange(graph.edges.Count - 2, 2);
                graph.edges.Add(new BuildEdge("missing", output.id));
                Check(!ABRecipeLayout.TryCalculate(graph, out _, out error) && error.Contains("连线"), "dangling edges reject without silently removing user connections");
                graph.edges.RemoveAt(graph.edges.Count - 1);
                string originalId = loose.id; loose.id = output.id;
                Check(!ABRecipeLayout.TryCalculate(graph, out _, out error) && error.Contains("ID"), "duplicate IDs reject instead of losing a node"); loose.id = originalId;
                graph.nodes.Clear(); graph.edges.Clear();
                Check(ABRecipeLayout.TryCalculate(graph, out positions, out _) && positions.Count == 0, "empty graph layout is safe");
                output = graph.Add(BuildNodeKind.Output, Vector2.zero);
                for (int i = 0; i < 255; i++)
                {
                    var source = graph.Add(BuildNodeKind.Source, Vector2.zero); source.title = "Directory " + i.ToString("D3");
                    var pack = graph.Add(BuildNodeKind.Pack, Vector2.zero); pack.title = source.title;
                    graph.edges.Add(new BuildEdge(source.id, pack.id)); graph.edges.Add(new BuildEdge(pack.id, output.id));
                }
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Check(ABRecipeLayout.TryCalculate(graph, out positions, out _) && positions.Count == 511, "large imported graph retains all 511 nodes"); watch.Stop();
                Check(graph.edges.All(e => positions[graph.nodes.Single(n => n.id == e.from)].x < positions[graph.nodes.Single(n => n.id == e.to)].x), "large graph links remain forward and shared output stays unique");
                Check(positions.GroupBy(p => p.Value.x).All(column => column.OrderBy(p => p.Value.y).Zip(column.OrderBy(p => p.Value.y).Skip(1), (a, b) => b.Value.y - a.Value.y >= ABRecipeLayout.NodeSize.y + 20).All(ok => ok)), "large graph columns have non-overlapping rows");
                File.WriteAllText("Logs/RecipeRelayoutTiming.txt", "511 nodes / 510 edges: " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms; layout calculation only, no rendering or asset IO.");
            }
            finally { window.SetGraph(null); UnityEngine.Object.DestroyImmediate(graph); }
        }

        static void CheckMinimaps(ABBuildGraphWindow window, ABBuildGraph config, ABDependencyGraphView view)
        {
            window.position = new Rect(50, 50, 1180, 800);
            config.nodes.Clear(); config.edges.Clear();
            var names = new[] { "Mediterranean", "NorthernEurope", "SouthAfrica", "EastAsia", "NorthAmerica", "Caribbean", "SouthAmerica", "Oceania" };
            var output = config.Add(BuildNodeKind.Output, new Vector2(760, 510));
            for (int i = 0; i < names.Length; i++)
            {
                var source = config.Add(BuildNodeKind.Source, new Vector2(20, 20 + i * 150)); source.title = names[i];
                var pack = config.Add(BuildNodeKind.Pack, new Vector2(350, 20 + i * 150)); pack.title = names[i] + " · 分包";
                config.edges.Add(new BuildEdge(source.id, pack.id)); config.edges.Add(new BuildEdge(pack.id, output.id));
            }
            config.pan = new Vector2(20, 20); config.zoom = .8f;
            Set(window, "tab", 0); Set(window, "stale", false); Set(window, "selectedNode", output.id);
            window.recipeMinimap.SetVisible(true); Paint(window);
            var area = ABWindowLayout.Main(window.position.size, 0).content;
            var canvas = new Rect(area.position, new Vector2(area.width - 330, area.height));
            var positions = config.nodes.Select(n => n.position).ToArray(); int edges = config.edges.Count;
            ExerciseMinimap(window, window.recipeMinimap, canvas, () => config.pan, () => config.zoom, "recipe");
            Check(config.nodes.Select(n => n.position).SequenceEqual(positions) && config.edges.Count == edges && (string)typeof(ABBuildGraphWindow).GetField("selectedNode", Fields).GetValue(window) == output.id,
                "recipe minimap leaves node positions, edges and selection unchanged");
            // Legacy main-canvas wheel marks the config dirty/stale. The minimap
            // check above is performed before exercising that existing behavior.
            Set(window, "stale", false); config.pan = new Vector2(20, 20); Paint(window);
            CaptureWindow(window, "Logs/RecipeMinimap.png");
            var beforePan = config.pan; var beforeZoom = config.zoom;
            Click(window, canvas.position + window.recipeMinimap.Close.center); Paint(window);
            Check(!window.recipeMinimap.Visible && config.pan == beforePan && config.zoom == beforeZoom, "close button hides recipe minimap without resetting viewport");
            Check(!new ABGraphMinimap("ResourceBuildGraph.Minimap.Recipe").Visible, "recipe minimap visibility persists independently of config asset");
            // A closed overlay must not leave an invisible hit-test blocker.
            var point = window.recipeMinimap.Panel.center;
            var under = config.nodes[1]; var old = under.position;
            under.position = (point - config.pan) / config.zoom - new Vector2(105, 46); Paint(window);
            Click(window, canvas.position + point); Paint(window);
            Check((string)typeof(ABBuildGraphWindow).GetField("selectedNode", Fields).GetValue(window) == under.id, "hidden minimap no longer intercepts node selection");
            under.position = old; Set(window, "stale", false); Paint(window);
            Click(window, canvas.position + window.recipeMinimap.Toggle.center); Paint(window);
            Check(window.recipeMinimap.Visible && config.pan == beforePan && config.zoom == beforeZoom, "toolbar button reopens minimap without moving view");

            var plan = new BuildPlan();
            var shared = new PlannedBundle { name = "minimap_shared", label = "group:Shared" };
            plan.bundles.Add(shared);
            foreach (var name in names) { var b = new PlannedBundle { name = name, label = "group:" + name }; b.dependencies.Add(shared.name); plan.bundles.Add(b); }
            Set(window, "plan", plan); Set(window, "selectedBundle", shared.name);
            typeof(ABBuildGraphWindow).GetMethod("RefreshTree", Fields).Invoke(window, null);
            Set(window, "tab", 1); view.minimap.SetVisible(true); Paint(window);
            typeof(ABDependencyGraphView).GetField("pan", Fields).SetValue(view, new Vector2(20, 20));
            view.ZoomAt(Vector2.zero, .8f); Paint(window);
            var dependencyPositions = view.model.Nodes.Select(n => n.position).ToArray();
            ExerciseMinimap(window, view.minimap, view.Canvas, () => view.Pan, () => view.Zoom, "dependency");
            Check(view.model.Nodes.Select(n => n.position).SequenceEqual(dependencyPositions) && view.model.Edges.Count == names.Length,
                "dependency minimap never moves nodes or expands/collapses links underneath");
            typeof(ABDependencyGraphView).GetField("pan", Fields).SetValue(view, new Vector2(20, 20)); Paint(window);
            CaptureWindow(window, "Logs/DependencyMinimap.png");
            Click(window, view.Canvas.position + view.minimap.Close.center); Paint(window);
            Check(!view.minimap.Visible && window.recipeMinimap.Visible, "both graph tabs maintain independent visibility");
            var dependencyPan = view.Pan; var dependencyZoom = view.Zoom;
            Set(window, "tab", 0); Paint(window); Set(window, "tab", 1); Paint(window);
            Check(!view.minimap.Visible && view.Pan == dependencyPan && view.Zoom == dependencyZoom, "switching tabs preserves closed minimap and dependency viewport");
            Click(window, view.Canvas.position + view.minimap.Toggle.center); Paint(window);
            Check(view.minimap.Visible && view.Pan == dependencyPan && view.Zoom == dependencyZoom, "dependency toolbar reopens minimap without refitting");
            foreach (var size in new[] { new Vector2(560, 680), new Vector2(950, 450), new Vector2(1400, 900) })
            {
                window.position = new Rect(50, 50, size.x, size.y);
                foreach (int tab in new[] { 0, 1 })
                {
                    Set(window, "tab", tab); Paint(window);
                    var m = tab == 0 ? window.recipeMinimap : view.minimap;
                    var a = ABWindowLayout.Main(size, 0).content;
                    var c = tab == 0 ? new Rect(Vector2.zero, new Vector2(a.width - 330, a.height)) : new Rect(Vector2.zero, view.Canvas.size);
                    Check(c.Contains(m.Panel.min) && c.Contains(m.Panel.max) && !m.Panel.Overlaps(m.Toggle), size + "/tab=" + tab + " minimap remains within canvas and below toggle");
                }
            }
            Set(window, "tab", 0); config.nodes.Clear(); config.edges.Clear(); Paint(window);
            Check(window.recipeMinimap.Scale > 0 && !float.IsNaN(window.recipeMinimap.Viewport.x), "empty graph minimap uses finite projection");
            Check(guiErrors.Count == 0, "all minimap native GUI interactions without errors: " + string.Join("\n", guiErrors));
        }

        static void ExerciseMinimap(ABBuildGraphWindow window, ABGraphMinimap map, Rect canvas, Func<Vector2> pan, Func<float> zoom, string label)
        {
            var initial = pan(); float z = zoom(), scale = map.Scale;
            var point = canvas.position + ABGraphMinimap.Intersect(map.Viewport, map.Content).center;
            var delta = new Vector2(12, 26);
            SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            SendMouse(window, new Event { type = EventType.MouseDrag, button = 0, mousePosition = point + delta, delta = delta });
            SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = point + delta }); Paint(window);
            Check(Vector2.Distance(pan(), initial - delta * (z / scale)) < .1f && zoom() == z, label + " viewport drag maps mini pixels to main pan without zoom change");
            var beforeKeys = pan(); window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.DownArrow }); Paint(window);
            Check(Vector2.Distance(pan(), beforeKeys + Vector2.down * 60) < .1f, label + " focused minimap supports arrow-key navigation");
            var target = map.Content.min + new Vector2(3, 3);
            if (map.Viewport.Contains(target)) target = map.Content.max - new Vector2(3, 3);
            var expected = canvas.size * .5f - (target - map.Project(Vector2.zero)) * (zoom() / map.Scale);
            Click(window, canvas.position + target); Paint(window);
            // Native mouse coordinates round to physical pixels. Express precision
            // in that space, rather than demanding a tenth of a world/pan unit.
            float clickTolerance = Mathf.Max(.1f, .5f * zoom() / (map.Scale * EditorGUIUtility.pixelsPerPoint) + .0001f);
            Check(Vector2.Distance(pan(), expected) < clickTolerance, label + " blank minimap click centers main viewport within half a physical pixel; expected=" + expected + " actual=" + pan() + " tolerance=" + clickTolerance);
            float oldZoom = zoom(); var oldPan = pan();
            SendMouse(window, new Event { type = EventType.ScrollWheel, mousePosition = canvas.position + map.Content.center, delta = Vector2.up }); Paint(window);
            Check(zoom() == oldZoom && pan() == oldPan, label + " wheel over minimap does not leak into graph controls");
            if (label == "recipe") Check(!(bool)typeof(ABBuildGraphWindow).GetField("stale", Fields).GetValue(window), "minimap navigation does not invalidate or rescan build preview");
            SendMouse(window, new Event { type = EventType.ScrollWheel, mousePosition = canvas.position + new Vector2(12, 12), delta = Vector2.up }); Paint(window);
            var projected = ABGraphMinimap.WorldView(new Rect(Vector2.zero, canvas.size), pan(), zoom());
            Check(zoom() < oldZoom && Mathf.Abs(map.Viewport.width - projected.width * map.Scale) < .01f, label + " graph zoom updates minimap viewport size");
        }

        static void Click(EditorWindow window, Vector2 point)
        {
            SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
        }

        static void CheckPackOutputInspector(ABBuildGraphWindow window, ABBuildGraph config)
        {
            Set(window, "tab", 0); Set(window, "selectedNode", config.nodes[1].id);
            foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680) })
            {
                window.position = new Rect(50, 50, size.x, size.y); Paint(window);
                Check(guiErrors.Count == 0, size + " pack output dropdown draws without GUI errors");
            }
            string packId = config.nodes[1].id, outputId = config.nodes[2].id;
            window.SetPackOutput(config, packId, null); Paint(window);
            Check(!config.edges.Any(e => e.from == packId && e.to == outputId) && guiErrors.Count == 0, "unconnected pack inspector redraws correctly");
            window.SetPackOutput(config, packId, outputId); Paint(window);
            Check(config.edges.Any(e => e.from == packId && e.to == outputId) && guiErrors.Count == 0, "output selection redraws real connection and inspector");
            CheckOutputPopupAnchor(window);
            window.position = new Rect(50, 50, 950, 620); Paint(window);
            CaptureWindow(window, "Logs/PackOutputSelector.png");
            Set(window, "selectedNode", null);
        }

        static void CheckOutputPopupAnchor(ABBuildGraphWindow window)
        {
            try
            {
                foreach (var position in new[] { new Rect(50, 50, 950, 620), new Rect(270, 150, 950, 450), new Rect(80, 70, 560, 450) })
                {
                    window.position = position;
                    foreach (float scroll in new[] { 0f, 35f })
                    {
                        Set(window, "inspectorScroll", new Vector2(0, scroll)); Paint(window); Paint(window);
                        var expected = window.PackOutputButtonScreenRect;
                        Rect actual = default; int shown = 0;
                        window.outputMenuPresenter = (menu, rect) => { actual = GUIUtility.GUIToScreenRect(rect); shown++; };
                        var parent = typeof(EditorWindow).GetField("m_Parent", Fields).GetValue(window);
                        var host = (Rect)parent.GetType().GetProperty("screenPosition", Fields).GetValue(parent);
                        // The row's screen rect is still available while clipped.
                        // Native input must target visible content; bring the full
                        // button into view before testing activation and its anchor.
                        var visible = new Rect(host.position, window.position.size);
                        visible.yMin += ABWindowLayout.Main(window.position.size, 0).content.y;
                        visible.yMax -= 20; // Keep clear of the scroll view's bottom edge.
                        if (!visible.Contains(expected.min) || !visible.Contains(expected.max))
                        {
                            var currentScroll = (Vector2)typeof(ABBuildGraphWindow).GetField("inspectorScroll", Fields).GetValue(window);
                            float adjustment = expected.yMax > visible.yMax ? expected.yMax - visible.yMax + 4 : expected.yMin - visible.yMin - 4;
                            currentScroll.y = Mathf.Max(0, currentScroll.y + adjustment);
                            Set(window, "inspectorScroll", currentScroll); Paint(window); Paint(window);
                            expected = window.PackOutputButtonScreenRect;
                            Check(visible.Contains(expected.min) && visible.Contains(expected.max), "output button fully visible after scrolling at " + position + " rect=" + expected + " viewport=" + visible);
                        }
                        var click = expected.center - host.position;
                        window.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = click });
                        window.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = click });
                        Check(shown == 1 && expected.width > 50 && Near(actual, expected), "native output click retains exact dropdown anchor after Event.Use at " + position + "/requestedScroll=" + scroll + " expected=" + expected + " actual=" + actual);
                    }
                }
                Check(guiErrors.Count == 0, "native output dropdown activation has no GUI errors");
            }
            finally { window.outputMenuPresenter = null; Set(window, "inspectorScroll", Vector2.zero); }
        }

        static void CheckOffscreenLines(ABBuildGraphWindow window, ABBuildGraph config, ABDependencyGraphView view)
        {
            window.position = new Rect(50, 50, 950, 620);
            Set(window, "tab", 0); Set(window, "stale", true);
            config.pan = new Vector2(24, 24);
            config.nodes[0].position = new Vector2(0, 60);
            config.nodes[1].position = new Vector2(300, -6000);
            config.nodes[2].position = new Vector2(300, 220);
            foreach (float scale in new[] { .55f, 1.5f, .69f })
            {
                config.zoom = scale; Paint(window);
                Check(guiErrors.Count == 0, "recipe edges with far-offscreen endpoint repaint at zoom " + scale);
            }
            CaptureWindow(window, "Logs/RecipeLineClipping.png");
            Set(window, "tab", 1);
            int row = 0;
            foreach (var node in view.model.Nodes) node.position = new Vector2(0, row++ * 140);
            view.model.FindVisible("layout_shared").position = new Vector2(330, -6000);
            typeof(ABDependencyGraphView).GetField("needsFit", Fields).SetValue(view, false);
            typeof(ABDependencyGraphView).GetField("pan", Fields).SetValue(view, new Vector2(24, 24));
            foreach (float scale in new[] { .15f, 1.6f, .69f })
            {
                typeof(ABDependencyGraphView).GetField("zoom", Fields).SetValue(view, scale); Paint(window);
                Check(guiErrors.Count == 0, "dependency edges with far-offscreen endpoint repaint at zoom " + scale);
            }
            CaptureWindow(window, "Logs/DependencyLineClipping.png");
        }

        static void CaptureWindow(EditorWindow window, string path)
        {
            // Capture this test GUIView's backing target, not the user's desktop.
            var parent = typeof(EditorWindow).GetField("m_Parent", Fields).GetValue(window);
            var bounds = (Rect)parent.GetType().GetProperty("position", Fields).GetValue(parent);
            float scale = (float)parent.GetType().GetMethod("GetBackingScaleFactor", Fields).Invoke(parent, null);
            var target = new RenderTexture(Mathf.CeilToInt(bounds.width * scale), Mathf.CeilToInt(bounds.height * scale), 0, RenderTextureFormat.ARGB32);
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                target.Create();
                parent.GetType().GetMethod("RepaintImmediately", Fields).Invoke(parent, null);
                parent.GetType().GetMethod("GrabPixels", Fields).Invoke(parent, new object[] { target, new Rect(Vector2.zero, bounds.size) });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                var pixels = image.GetPixels32();
                Check(pixels.Distinct().Take(16).Count() == 16, "captured nonempty native GUI backing target: " + path);
                // D3D GUI backing targets use top-first rows; PNG expects bottom-first.
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    for (int y = 0; y < image.height / 2; y++)
                        for (int x = 0; x < image.width; x++)
                        {
                            int a = y * image.width + x, b = (image.height - 1 - y) * image.width + x;
                            var pixel = pixels[a]; pixels[a] = pixels[b]; pixels[b] = pixel;
                        }
                    image.SetPixels32(pixels); image.Apply();
                }
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(image); }
        }

        static void CheckDirectoryImportWindow()
        {
            var config = ScriptableObject.CreateInstance<ABBuildGraph>(); config.CreateDefault();
            ABDirectoryImportWindow dialog = null;
            var previousSelection = Selection.activeObject;
            try
            {
                AssetDatabase.CreateFolder("Assets", "DirectoryImportUi");
                AssetDatabase.CreateFolder("Assets/DirectoryImportUi", "Antarctica");
                AssetDatabase.CreateFolder("Assets/DirectoryImportUi", "Arctic");
                AssetDatabase.CreateFolder("Assets/DirectoryImportUi/Antarctica", "Nested");
                AssetDatabase.CreateFolder("Assets/DirectoryImportUi", "Empty");
                AssetDatabase.CreateAsset(new TextAsset("south"), "Assets/DirectoryImportUi/Antarctica/South.asset");
                AssetDatabase.CreateAsset(new TextAsset("north"), "Assets/DirectoryImportUi/Arctic/North.asset");
                AssetDatabase.CreateAsset(new TextAsset("nested"), "Assets/DirectoryImportUi/Antarctica/Nested/Nested.asset");
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<DefaultAsset>("Assets/DirectoryImportUi");
                ABDirectoryRuleImporter.Result completed = null;
                ABDirectoryImportWindow.Open(config, result => completed = result);
                dialog = Resources.FindObjectsOfTypeAll<ABDirectoryImportWindow>().Single();
                Paint(dialog);
                Check(guiErrors.Count == 0, "directory import empty preview draws without GUI errors");
                var type = typeof(ABDirectoryImportWindow);
                Check((bool)type.GetField("directDirectoryBundles", Fields).GetValue(dialog) &&
                    !(bool)type.GetField("scanSubdirectories", Fields).GetValue(dialog), "directory dialog defaults to direct-only bundles and first-level discovery");
                type.GetMethod("Preview", Fields).Invoke(dialog, null);
                var rows = (List<ABDirectoryRuleImporter.Entry>)type.GetField("rows", Fields).GetValue(dialog);
                Check(rows.Count == 3 && rows.Count(r => r.available) == 2, "dialog previews selected parent's children and marks empty folders unavailable");
                type.GetField("scanSubdirectories", Fields).SetValue(dialog, true);
                type.GetMethod("Preview", Fields).Invoke(dialog, null);
                rows = (List<ABDirectoryRuleImporter.Entry>)type.GetField("rows", Fields).GetValue(dialog);
                Check(rows.Count == 4 && rows.Count(r => r.available) == 3, "recursive discovery toggle exposes nested directory separately");
                dialog.position = new Rect(60, 60, 900, 800); Paint(dialog);
                CaptureWindow(dialog, "Logs/DirectDirectoryImport.png");
                type.GetField("scanSubdirectories", Fields).SetValue(dialog, false);
                Check((string)type.GetField("nameSuffix", Fields).GetValue(dialog) == "", "directory import suffix defaults to empty");
                type.GetField("nameSuffix", Fields).SetValue(dialog, "_Regions");
                type.GetMethod("Preview", Fields).Invoke(dialog, null);
                rows = (List<ABDirectoryRuleImporter.Entry>)type.GetField("rows", Fields).GetValue(dialog);
                Check(rows.Where(r => r.available).Select(r => r.name).SequenceEqual(new[] { "Antarctica_Regions", "Arctic_Regions" }), "dialog passes suffix into preview names");
                foreach (var size in new[] { new Vector2(600, 460), new Vector2(1000, 700) })
                {
                    dialog.position = new Rect(60, 60, size.x, size.y); Paint(dialog);
                    Check(guiErrors.Count == 0, size + " directory checklist Layout/Repaint without errors");
                }
                type.GetMethod("Import", Fields).Invoke(dialog, null); Paint(dialog);
                Check(completed != null && completed.count == 2 && config.nodes.Count == 5 && config.edges.Count == 4,
                    "dialog imports selected branches and notifies main window callback");
                Check(config.nodes.Where(n => n.kind == BuildNodeKind.Pack).Select(config.ResolveGroupName).OrderBy(s => s).SequenceEqual(new[] { "Antarctica_Regions", "Arctic_Regions" }), "dialog passes suffix into imported logical names");
                Check(config.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => !n.recursive) && config.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.packMode == PackMode.PerDirectory), "dialog emits direct-only sources and path-separated directory packs");
                rows = (List<ABDirectoryRuleImporter.Entry>)type.GetField("rows", Fields).GetValue(dialog);
                Check(rows.All(r => !r.available) && guiErrors.Count == 0, "dialog refreshes covered rows after import without GUI errors");
                Undo.PerformUndo();
                type.GetField("directDirectoryBundles", Fields).SetValue(dialog, false);
                type.GetMethod("Preview", Fields).Invoke(dialog, null); Paint(dialog);
                rows = (List<ABDirectoryRuleImporter.Entry>)type.GetField("rows", Fields).GetValue(dialog);
                Check(rows.Count == 3 && rows.All(r => r.available), "switching to custom legacy mode retains first-level branch semantics");
                type.GetMethod("Import", Fields).Invoke(dialog, null); Paint(dialog);
                Check(config.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => n.recursive) && config.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.packMode == PackMode.Together), "custom legacy mode preserves recursive collection and Together packing");
            }
            finally
            {
                if (dialog != null) dialog.Close();
                Selection.activeObject = previousSelection;
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        static void SendMouse(EditorWindow window, Event evt)
        {
            // SendEvent uses HostView coordinates, including its dock-tab header.
            var parent = typeof(EditorWindow).GetField("m_Parent", Fields).GetValue(window);
            var margins = (RectOffset)parent.GetType().GetProperty("borderSize", Fields).GetValue(parent);
            evt.mousePosition += new Vector2(margins.left, margins.top);
            window.SendEvent(evt);
        }
        static void CheckPreviewControls(ABBuildGraphWindow window)
        {
            const string folder = "Assets/PreviewGUIFixture";
            Directory.CreateDirectory(folder);
            for (int i = 0; i < 80; i++) File.WriteAllText(folder + "/Entry" + i + ".txt", "preview");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault();
            graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(folder));
            var type = typeof(ABBuildGraphWindow);
            var update = type.GetMethod("UpdatePreview", Fields);
            var start = type.GetMethod("StartPreview", Fields);
            var jobField = type.GetField("previewJob", Fields);
            var planField = type.GetField("plan", Fields);
            try
            {
                window.SetGraph(graph); Set(window, "tab", 0); Set(window, "stale", false);
                Check((int)type.GetField("previewWorkers", Fields).GetValue(window) == 4 && (int)type.GetField("previewBudgetMs", Fields).GetValue(window) == 6, "preview defaults four IO workers and 6ms soft budget");
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680), new Vector2(440, 620) })
                {
                    window.position = new Rect(50, 50, size.x, size.y); Paint(window);
                    var layout = ABWindowLayout.Main(size, 0);
                    Check(layout.preview.yMin >= layout.tabs.yMax && layout.content.yMin >= layout.preview.yMax, size + " preview controls reserve layout space");
                }
                Set(window, "previewWorkers", 0); Set(window, "previewBudgetMs", 100); Paint(window);
                Check((int)type.GetField("previewWorkers", Fields).GetValue(window) == 1 && (int)type.GetField("previewBudgetMs", Fields).GetValue(window) == 20, "preview settings clamped");
                Set(window, "previewWorkers", 4); Set(window, "previewBudgetMs", 6);
                window.position = new Rect(50, 50, 950, 620); Paint(window);
                var a = ABWindowLayout.Main(window.position.size, 0).preview;
                var click = new Vector2(a.x + 349, a.y + 10);
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = click });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = click }); Paint(window);
                Check(jobField.GetValue(window) != null, "native full-scan button starts async job");
                CaptureWindow(window, "Logs/AsyncPreviewControls.png");
                PumpWindowPreview(window, update, jobField);
                var first = (BuildPlan)planField.GetValue(window);
                Check(first != null && first.Valid && first.assetOwners.Count == 80, "window publishes complete async plan");
                start.Invoke(window, new object[] { false }); PumpWindowPreview(window, update, jobField);
                var warm = (BuildPlan)planField.GetValue(window);
                Check(warm.previewMetrics.dependencyQueries == 0 && warm.previewMetrics.cacheHits > 0, "window reuses unchanged metadata");
                start.Invoke(window, new object[] { false }); Paint(window);
                // Starting a new job marks the previous result stale and inserts a warning.
                float warning = Mathf.Max(36, EditorStyles.helpBox.CalcHeight(new GUIContent("配置或资产已变化，下方为上次结果。请重新预览；构建始终重新扫描。"), window.position.width - 12));
                a = ABWindowLayout.Main(window.position.size, warning).preview;
                click = new Vector2(a.xMax - 28, a.y + 34);
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = click });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = click });
                PumpWindowPreview(window, update, jobField);
                Check(ReferenceEquals(planField.GetValue(window), warm), "native cancel preserves previous plan");
                start.Invoke(window, new object[] { false }); graph.nodes[1].bundleName = "changed"; EditorUtility.SetDirty(graph);
                PumpWindowPreview(window, update, jobField);
                Check(ReferenceEquals(planField.GetValue(window), warm), "semantic edit never publishes stale job result");
                start.Invoke(window, new object[] { false }); window.SetGraph(null); PumpWindowPreview(window, update, jobField);
                Check(planField.GetValue(window) == null, "switch config cannot publish old job");
                Check(guiErrors.Count == 0, "async preview controls no GUI errors");
            }
            finally { window.SetGraph(null); UnityEngine.Object.DestroyImmediate(graph); }
        }
        static void PumpWindowPreview(ABBuildGraphWindow window, MethodInfo update, FieldInfo job)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (job.GetValue(window) != null)
            {
                if (watch.Elapsed.TotalSeconds > 15) throw new TimeoutException("Window preview");
                update.Invoke(window, null); Paint(window); System.Threading.Thread.Sleep(1);
            }
        }
        static void Paint(EditorWindow window)
        {
            window.SendEvent(new Event { type = EventType.Layout });
            window.SendEvent(new Event { type = EventType.Repaint });
        }
        static bool Near(Rect a, Rect b) => Mathf.Abs(a.x - b.x) < 1 && Mathf.Abs(a.y - b.y) < 1 && Mathf.Abs(a.width - b.width) < 1 && Mathf.Abs(a.height - b.height) < 1;
        static List<Rect> CachedAreas(EditorWindow window)
        {
            // Unity 2022 wraps HostView.OnGUI in a UI Toolkit IMGUIContainer.
            // The parent's global GUILayout cache is empty; the real area cache
            // belongs to that container (including on native SendEvent calls).
            var result = new List<Rect>();
            var panel = window.rootVisualElement.panel;
            if (panel == null) throw new InvalidOperationException("No GUI panel; OnGUI was not exercised.");
            foreach (var container in panel.visualTree.Query<IMGUIContainer>().ToList())
            {
                var cache = typeof(IMGUIContainer).GetField("m_Cache", Fields).GetValue(container);
                if (cache == null) continue;
                var areas = cache.GetType().GetField("windows", Fields).GetValue(cache);
                var entries = (IEnumerable)areas.GetType().GetField("entries", Fields).GetValue(areas);
                result.AddRange(entries.Cast<object>().Select(entry => (Rect)entry.GetType().GetField("rect", Fields).GetValue(entry)));
            }
            return result;
        }
    }
}
