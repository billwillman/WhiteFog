using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        static ABNodeSearchPopup OpenSearchForTest(ABBuildGraphWindow window)
        {
            // Native popups briefly suppress reopening after Escape/click-close.
            // Exercise the actual shortcut after that guard, not Show outside OnGUI.
            for (int attempt = 0; attempt < 8; attempt++)
            {
                window.Focus();
                SendMouse(window, new Event { type = EventType.KeyDown, keyCode = KeyCode.F, modifiers = EventModifiers.Control });
                if (window.nodeSearchPopup?.editorWindow != null) { Paint(window.nodeSearchPopup.editorWindow); return window.nodeSearchPopup; }
                System.Threading.Thread.Sleep(80);
            }
            throw new InvalidOperationException("Native node search popup did not reopen.");
        }
        static void CheckNodeSearch(ABBuildGraphWindow window)
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            var replacement = ScriptableObject.CreateInstance<ABBuildGraph>(); replacement.CreateDefault();
            try
            {
                const string root = "Assets/NodeSearchFixture";
                AssetDatabase.CreateFolder("Assets", "NodeSearchFixture");
                AssetDatabase.CreateFolder(root, "North"); AssetDatabase.CreateFolder(root, "South");
                var north = graph.Add(BuildNodeKind.Source, new Vector2(-5000, 4000)); north.title = "重复节点";
                var south = graph.Add(BuildNodeKind.Source, new Vector2(6000, -2000)); south.title = "重复节点";
                north.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/North")); south.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/South"));
                var filter = graph.Add(BuildNodeKind.Filter, new Vector2(-3500, 4000)); filter.title = "海岸过滤";
                var pack = graph.Add(BuildNodeKind.Pack, new Vector2(-2000, 4000)); pack.title = "北欧分包";
                var custom = graph.Add(BuildNodeKind.Pack, new Vector2(6500, -2000)); custom.title = "南方分包"; custom.customBundleName = true; custom.bundleName = "海洋_Exports";
                var output = graph.Add(BuildNodeKind.Output, Vector2.zero);
                graph.edges.Add(new BuildEdge(north.id, filter.id)); graph.edges.Add(new BuildEdge(filter.id, pack.id)); graph.edges.Add(new BuildEdge(pack.id, output.id));
                graph.edges.Add(new BuildEdge(south.id, custom.id)); graph.edges.Add(new BuildEdge(custom.id, output.id));
                var loose = graph.Add(BuildNodeKind.Filter, new Vector2(-20000, 0)); loose.title = "未连接节点";
                var model = new ABRecipeNodeSearch(); string unchanged = JsonUtility.ToJson(graph);
                Check(model.Refresh(graph) && model.Entries.Count == 7, "search indexes connected and disconnected nodes without requiring a preview");
                Check(model.Find("重复").Count == 2 && model.Find("重复").Select(r => r.detail).Distinct().Count() == 2, "same-name nodes remain distinct with path and ID metadata");
                Check(model.Find("exports").Single().id == custom.id, "search matches custom logical group case-insensitively");
                Check(model.Find("North 分包").Single().id == pack.id && model.Entries.Single(r => r.id == pack.id).group == graph.ResolveGroupName(pack), "auto group name and upstream directory matching follow actual configuration");
                Check(model.Find(root.Replace('/', '\\') + "\\North").Count == 4, "Windows slash query matches source plus upstream filter/pack/output paths");
                Check(model.Find(north.id.Substring(0, 12)).Single().id == north.id && model.Find("不可能匹配").Count == 0, "ID search and zero-results case are supported");
                Check(model.Find(" ").Count == 7 && model.Find("未连接节点").First().id == loose.id && unchanged == JsonUtility.ToJson(graph), "empty/exact searches work without changing graph settings or positions");
                int queries = model.GuidQueries;
                Check(!model.Refresh(graph) && model.RebuildCount == 1 && model.GuidQueries == queries && queries == 2, "repeated queries reuse metadata and resolve each explicit GUID once");
                north.position += new Vector2(20, 30); graph.pan = new Vector2(200, 900); graph.zoom = .8f;
                Check(!model.Refresh(graph) && model.GuidQueries == queries, "panning/zooming/moving nodes never rebuilds the search index");
                north.title = "更名节点";
                Check(model.Refresh(graph) && model.Find("更名节点").Single().id == north.id, "node rename refreshes search even before saving"); north.title = "重复节点";
                Check(AssetDatabase.MoveAsset(root + "/North", root + "/NewNorth") == "", "search fixture folder moved while keeping its GUID");
                Check(model.Refresh(graph) && model.Find(root + "/North").Count == 0 && model.Find(root + "/NewNorth").Count == 4, "asset move invalidates cached paths without scanning folder contents");
                Check(model.Entries.Single(r => r.id == pack.id).group == "NewNorth", "automatic group search follows moved input folder");
                graph.edges.Add(new BuildEdge(filter.id, filter.id));
                Check(model.Refresh(graph) && model.Find("海岸过滤").Single().id == filter.id, "search safely traverses a cyclic graph so users can locate and repair it"); graph.edges.RemoveAt(graph.edges.Count - 1);

                window.SetGraph(graph); Set(window, "tab", 0); Set(window, "stale", false); var plan = new BuildPlan(); Set(window, "plan", plan);
                window.position = new Rect(50, 50, 1180, 800); window.Focus(); Paint(window);
                var snapshot = new ABGraphSnapshot(graph); var positions = graph.nodes.ToDictionary(n => n.id, n => n.position);
                foreach (float zoom in new[] { .55f, .91f, 1.5f })
                {
                    graph.zoom = zoom; graph.pan = new Vector2(900, -1200); Paint(window);
                    Check(window.LocateRecipeNode(graph, north.id), "locate accepts an offscreen node at zoom " + zoom); Paint(window);
                    var center = window.RecipeCanvasRect.position + graph.pan + (north.position + ABRecipeLayout.NodeSize * .5f) * zoom;
                    Check(graph.zoom == zoom && Vector2.Distance(center, window.RecipeCanvasRect.center) < .01f, "locate centers target without changing zoom " + zoom);
                }
                Check(snapshot.Matches(graph) && graph.nodes.All(n => n.position == positions[n.id]) && ReferenceEquals(plan, typeof(ABBuildGraphWindow).GetField("plan", Fields).GetValue(window)), "locate preserves all positions/rules/edges and the existing preview object");
                Check(!(bool)typeof(ABBuildGraphWindow).GetField("stale", Fields).GetValue(window) && typeof(ABBuildGraphWindow).GetField("previewJob", Fields).GetValue(window) == null && window.LocatedRecipeNode == north.id, "locate highlights selection without invalidating preview or starting a job");
                EditorGUIUtility.editingTextField = false; GUIUtility.keyboardControl = 0;
                graph.pan = new Vector2(-1000, 1000);
                SendMouse(window, new Event { type = EventType.KeyDown, keyCode = KeyCode.F, character = 'f', mousePosition = new Vector2(1160, 700) }); Paint(window);
                Check(Vector2.Distance(graph.pan + (north.position + ABRecipeLayout.NodeSize * .5f) * graph.zoom, window.RecipeCanvasRect.size * .5f) < .01f, "F locates current selection even when mouse is outside canvas");
                var pan = graph.pan; EditorGUIUtility.editingTextField = true;
                SendMouse(window, new Event { type = EventType.KeyDown, keyCode = KeyCode.F, character = 'f' });
                Check(graph.pan == pan, "F shortcut does not steal text input"); EditorGUIUtility.editingTextField = false;

                SendMouse(window, new Event { type = EventType.KeyDown, keyCode = KeyCode.F, modifiers = EventModifiers.Control });
                var popup = window.nodeSearchPopup;
                Check(popup?.editorWindow != null, "Ctrl+F opens native node search popup"); Paint(popup.editorWindow);
                popup.SetQuery("重复节点"); Paint(popup.editorWindow);
                Check(popup.Results.Count == 2 && popup.Chosen == 0, "popup lists both same-name nodes with initial keyboard choice");
                CaptureWindow(popup.editorWindow, "Logs/NodeSearchPopup.png");
                SendMouse(popup.editorWindow, new Event { type = EventType.KeyDown, keyCode = KeyCode.DownArrow }); Paint(popup.editorWindow);
                Check(popup.Chosen == 1, "native DownArrow changes search result selection");
                string picked = popup.Results[1].id;
                SendMouse(popup.editorWindow, new Event { type = EventType.KeyDown, keyCode = KeyCode.Return }); Paint(window);
                Check(window.nodeSearchPopup == null && window.LocatedRecipeNode == picked && graph.zoom == 1.5f, "native Enter closes popup and locates chosen ID at unchanged zoom");
                CaptureWindow(window, "Logs/NodeSearchLocated.png");

                var searchButton = window.RecipeSearchButtonRect.center;
                SendMouse(window, new Event { type = EventType.MouseDown, button = 0, mousePosition = searchButton });
                SendMouse(window, new Event { type = EventType.MouseUp, button = 0, mousePosition = searchButton });
                popup = window.nodeSearchPopup;
                Check(popup?.editorWindow != null, "native search button opens the same popup"); Paint(popup.editorWindow);
                popup.SetQuery("exports"); Paint(popup.editorWindow);
                var resultPoint = popup.ResultsRect.position + new Vector2(100, 20);
                SendMouse(popup.editorWindow, new Event { type = EventType.MouseDown, button = 0, mousePosition = resultPoint });
                SendMouse(popup.editorWindow, new Event { type = EventType.MouseUp, button = 0, mousePosition = resultPoint }); Paint(window);
                Check(window.nodeSearchPopup == null && window.LocatedRecipeNode == custom.id && graph.zoom == 1.5f, "single native result click locates the logical-group match without zoom changes");
                popup = OpenSearchForTest(window);
                popup.SetQuery(""); Paint(popup.editorWindow);
                SendMouse(popup.editorWindow, new Event { type = EventType.MouseDown, button = 0, mousePosition = popup.QueryRect.center });
                SendMouse(popup.editorWindow, new Event { type = EventType.MouseUp, button = 0, mousePosition = popup.QueryRect.center });
                foreach (char c in "exports") { SendMouse(popup.editorWindow, new Event { type = EventType.KeyDown, keyCode = (KeyCode)c, character = c }); Paint(popup.editorWindow); }
                Check(popup.Results.Count == 1 && popup.Results[0].id == custom.id, "native search-field typing filters logical group names");
                popup.SetQuery("没有结果"); Paint(popup.editorWindow); pan = graph.pan;
                SendMouse(popup.editorWindow, new Event { type = EventType.KeyDown, keyCode = KeyCode.Return }); Paint(popup.editorWindow);
                Check(popup.Results.Count == 0 && graph.pan == pan && window.nodeSearchPopup != null, "Enter on empty search does not pan or close unexpectedly");
                SendMouse(popup.editorWindow, new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }); Paint(window);
                Check(window.nodeSearchPopup == null && graph.pan == pan, "Escape closes search without changing view");
                popup = OpenSearchForTest(window);
                popup.SetQuery("未连接节点"); graph.nodes.Remove(loose); pan = graph.pan;
                Check(!popup.LocateChosen() && !window.LocateRecipeNode(graph, loose.id) && graph.pan == pan, "deleted search result cannot silently locate another node");
                window.SetGraph(replacement);
                Check(window.nodeSearchPopup == null && !popup.LocateChosen() && !window.LocateRecipeNode(graph, north.id), "switching config closes popup and rejects old callbacks");
                window.SetGraph(graph); Set(window, "tab", 0); Set(window, "stale", false); Paint(window);
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680), new Vector2(440, 620) })
                {
                    window.position = new Rect(50, 50, size.x, size.y); Paint(window);
                    var button = window.RecipeSearchButtonRect; var arrange = window.RecipeArrangeButtonRect;
                    var minimap = window.recipeMinimap.Toggle; minimap.position += window.RecipeCanvasRect.position;
                    Check(button.xMin >= window.RecipeCanvasRect.xMin && button.xMax <= window.RecipeCanvasRect.xMax && !button.Overlaps(arrange) && !button.Overlaps(minimap), "search button stays in canvas without overlapping controls at " + size);
                }
                Check(guiErrors.Count == 0, "search/model/keyboard/click interactions produce no GUI errors");
            }
            finally { EditorGUIUtility.editingTextField = false; window.SetGraph(null); UnityEngine.Object.DestroyImmediate(graph); UnityEngine.Object.DestroyImmediate(replacement); }
        }
    }
}
