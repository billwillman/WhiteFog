using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABDependencyGraphReview
    {
        static readonly List<string> checks = new List<string>();
        static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); checks.Add("PASS\t" + message); }
        static PlannedBundle Bundle(string name, params string[] dependencies)
        { var b = new PlannedBundle { name = name, label = "group:" + name }; b.assets.Add("Assets/Fixture/" + name + ".asset"); b.dependencies.UnionWith(dependencies); return b; }
        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                var plan = new BuildPlan();
                plan.bundles.AddRange(new[] { Bundle("Antarctica", "Wind", "LandA"), Bundle("Arctic", "Wind", "LandB"), Bundle("Wind", "Texture"), Bundle("Texture"), Bundle("LandA"), Bundle("LandB") });
                string original = string.Join("|", plan.bundles.Select(b => b.name + ":" + string.Join(",", b.dependencies)));
                var model = new ABDependencyGraphModel();
                Check(model.SetPlan(plan, false, null), "new plan rebuilds graph");
                Check(model.Nodes.Count == 5 && model.Edges.Count == 4, "default roots expand one level");
                Check(model.Nodes.Count(n => n.bundle.name == "Wind") == 1, "two regions share exactly one Wind node");
                Check(model.FindVisible("Wind").users == 2, "shared dependency has two incoming users");
                Check(model.Edges.Count(e => e.to.bundle.name == "Wind") == 2, "shared dependency keeps both real incoming edges");
                Check(model.FindVisible("Texture") == null, "deeper branch stays lazy");
                model.Toggle("Wind");
                Check(model.Nodes.Count == 6 && model.Edges.Count == 5, "expanding shared dependency adds deeper node once");
                Check(!model.SetPlan(plan, false, null) && model.Nodes.Count == 6, "refresh with same scope preserves expansion");
                for (int i = 0; i < model.Nodes.Count; i++)
                    for (int j = i + 1; j < model.Nodes.Count; j++)
                        Check(!new Rect(model.Nodes[i].position, ABDependencyGraphModel.NodeSize).Overlaps(new Rect(model.Nodes[j].position, ABDependencyGraphModel.NodeSize)), "auto layout non-overlap " + i + "/" + j);
                model.Collapse(); Check(model.Nodes.Count == 2 && model.Edges.Count == 0, "collapse retains the two roots");
                model.SetPlan(plan, true, "Wind");
                Check(model.Nodes.Count == 3 && model.FindVisible("Antarctica") != null && model.FindVisible("Arctic") != null, "reverse root shows both referencing regions");
                Check(model.Edges.All(e => e.to.bundle.name == "Wind"), "reverse view does not reverse actual dependency arrows");
                model.SetPlan(plan, false, "Arctic");
                Check(model.Nodes.Count == 3 && model.FindVisible("Antarctica") == null, "chosen root excludes unrelated region");
                Check(original == string.Join("|", plan.bundles.Select(b => b.name + ":" + string.Join(",", b.dependencies))), "view operations never mutate dependency plan");
                var cyclic = new BuildPlan(); cyclic.bundles.AddRange(new[] { Bundle("Normal", "Leaf"), Bundle("Leaf"), Bundle("CycleA", "CycleB"), Bundle("CycleB", "CycleA"), Bundle("Self", "Self") });
                model.SetPlan(cyclic, false, null);
                Check(model.FindVisible("CycleA") != null && model.FindVisible("CycleB") != null && model.FindVisible("Self") != null, "disconnected cycles remain visible beside ordinary roots");
                model.Toggle("CycleB"); Check(model.Nodes.Count == 5, "cycle expansion terminates without duplicate nodes");
                var wide = new BuildPlan(); var root = Bundle("Root"); wide.bundles.Add(root);
                for (int i = 0; i < 500; i++) { var b = Bundle("Child" + i); wide.bundles.Add(b); root.dependencies.Add(b.name); }
                model.SetPlan(wide, false, null);
                Check(model.Nodes.Count == ABDependencyGraphModel.MaxNodes && model.Limited, "wide graph is bounded and reports truncation");
                model.SetPlan(wide, false, "Child499"); Check(model.Nodes.Count == 1, "a root beyond display limit is still accessible by key");
                var dense = new BuildPlan();
                for (int i = 0; i < 60; i++) dense.bundles.Add(Bundle("Dense" + i));
                foreach (var b in dense.bundles) b.dependencies.UnionWith(dense.bundles.Where(other => other != b).Select(other => other.name));
                model.SetPlan(dense, false, null);
                Check(model.Nodes.Count == 60 && model.Edges.Count == ABDependencyGraphModel.MaxEdges && model.Limited, "dense edges are bounded independently of nodes");
                model.SetPlan(new BuildPlan(), false, null); Check(model.Nodes.Count == 0 && model.Edges.Count == 0, "empty plans clear old graph");
                var view = new ABDependencyGraphView(); view.SetPlan(plan, false, null);
                var point = new Vector2(220, 160); var anchored = (point - view.Pan) / view.Zoom;
                view.ZoomAt(point, .7f); Check(Vector2.Distance(anchored, (point - view.Pan) / view.Zoom) < .001f, "zoom anchors the graph point under cursor");
                view.ZoomAt(point, 100); Check(view.Zoom == 1.6f, "maximum zoom bounded");
                view.ZoomAt(point, .001f); Check(view.Zoom == .15f, "minimum zoom bounded");
                CheckLineClipping();
                File.WriteAllLines("Logs/ABDependencyGraphReview.tsv", checks); Debug.Log("ABDependencyGraphReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABDependencyGraphReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
        static void CheckLineClipping()
        {
            var viewport = new Rect(0, 0, 600, 400);
            var a = new Vector2(80, -8000); var b = new Vector2(80, 200);
            Check(ABGraphLineDrawing.ClipSegment(viewport, 3, ref a, ref b) && a.y == 2 && b == new Vector2(80, 200), "offscreen top endpoint clipped before GUI rotation");
            a = new Vector2(-8000, 90); b = new Vector2(9000, 90);
            Check(ABGraphLineDrawing.ClipSegment(viewport, 2, ref a, ref b) && Mathf.Abs(a.x - 1.5f) < .002f && Mathf.Abs(b.x - 598.5f) < .002f, "cross-canvas edge survives with both endpoints outside");
            a = new Vector2(80, -8000); b = new Vector2(120, -20);
            Check(!ABGraphLineDrawing.ClipSegment(viewport, 3, ref a, ref b), "fully offscreen edge is not drawn");
            a = new Vector2(80, 90); b = new Vector2(120, 90);
            Check(ABGraphLineDrawing.ClipSegment(viewport, 3, ref a, ref b) && a == new Vector2(80, 90) && b == new Vector2(120, 90), "fully visible edge endpoints unchanged");
            a = b = new Vector2(80, 90);
            Check(!ABGraphLineDrawing.ClipSegment(viewport, 3, ref a, ref b), "zero length stroke rejected");
            a = new Vector2(float.NaN, 90); b = new Vector2(120, 90);
            Check(!ABGraphLineDrawing.ClipSegment(viewport, 3, ref a, ref b), "nonfinite geometry rejected");
            a = Vector2.zero; b = Vector2.one;
            Check(!ABGraphLineDrawing.ClipSegment(new Rect(0, 0, 2, 2), 3, ref a, ref b), "canvas smaller than stroke rejected");
            var random = new System.Random(8173); int drawn = 0;
            foreach (float width in new[] { 2f, 3f })
            {
                bool contained = true;
                for (int i = 0; i < 5000; i++)
                {
                    a = new Vector2((float)random.NextDouble() * 20000 - 10000, (float)random.NextDouble() * 20000 - 10000);
                    b = new Vector2((float)random.NextDouble() * 20000 - 10000, (float)random.NextDouble() * 20000 - 10000);
                    if (!ABGraphLineDrawing.ClipSegment(viewport, width, ref a, ref b)) continue;
                    drawn++; var direction = (b - a).normalized; var normal = new Vector2(-direction.y, direction.x) * width * .5f;
                    var end = b + direction * ABGraphLineDrawing.EndOverlap;
                    foreach (var corner in new[] { a + normal, a - normal, end + normal, end - normal })
                        contained &= corner.x >= -.002f && corner.y >= -.002f && corner.x <= viewport.width + .002f && corner.y <= viewport.height + .002f;
                }
                Check(contained, width + "px stroke quads stay inside canvas for 5000 random long lines (including end overlap)");
            }
            Check(drawn > 100, "random clipping test exercises visible crossings, not only rejection");
        }
    }
}
