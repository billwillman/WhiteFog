using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        static void CheckPublishDependencies(ABBuildGraphWindow window, ABBuildGraph config)
        {
            int queries = 0;
            var refs = new Dictionary<string, string[]> {
                ["Assets/Entry.unity"] = new[] { "Assets/Objects/Root.prefab" },
                ["Assets/Objects/Root.prefab"] = new[] { "Assets/Art/Surface.mat" },
                ["Assets/Art/Surface.mat"] = new[] { "Assets/Art/Texture.asset" },
                ["Assets/Dynamic.prefab"] = new[] { "Assets/Art/Surface.mat" },
                ["ProjectSettings/GraphicsSettings.asset"] = new[] { "Assets/Art/Surface.mat" }
            };
            var map = new ABPublishDependencies(new Dictionary<string, string> { ["Assets/Entry.unity"] = "入口场景", ["ProjectSettings/GraphicsSettings.asset"] = "工程设置" },
                new Dictionary<string, string> { ["Assets/Dynamic.prefab"] = "AB 打包入口 [dynamic.ab]" }, p => { queries++; return refs.TryGetValue(p, out var value) ? value : Array.Empty<string>(); });
            map.Classify(new Dictionary<string, string> { ["Assets/Art/Texture.asset"] = "texture.ab" }, p => false, p => p.StartsWith("Assets/Art/", StringComparison.Ordinal) ? "Assets/Art" : "");
            int scanned = queries;
            var panel = ScriptableObject.CreateInstance<ABPublishDependencyReviewWindow>();
            try
            {
                panel.map = map; panel.Show(); panel.view.Bind(map); panel.view.Select("Assets/Art/Texture.asset");
                foreach (var size in new[] { new Vector2(940, 900), new Vector2(560, 680), new Vector2(440, 620) })
                {
                    panel.position = new Rect(60, 80, size.x, size.y); Paint(panel);
                    Check(guiErrors.Count == 0, "publication classification and full chain draw without GUI errors at " + size);
                }
                Check(queries == scanned, "publication UI layout/repaint never rescans dependencies");
                var viewType = typeof(ABPublishDependencyView);
                var filtered = (ABPublishAsset[])viewType.GetField("filtered", Fields).GetValue(panel.view);
                Check(filtered.Length == 2 && filtered.All(a => a.Conflict), "classification view defaults to all ignore conflicts");
                viewType.GetField("filter", Fields).SetValue(panel.view, 2);
                viewType.GetMethod("ApplyFilter", Fields).Invoke(panel.view, null); Paint(panel);
                filtered = (ABPublishAsset[])viewType.GetField("filtered", Fields).GetValue(panel.view);
                Check(filtered.Length == 1 && filtered[0].path == "Assets/Dynamic.prefab", "AB-only view excludes hard Player dependencies");
                viewType.GetField("filter", Fields).SetValue(panel.view, 0);
                viewType.GetField("query", Fields).SetValue(panel.view, "Texture.asset");
                viewType.GetMethod("ApplyFilter", Fields).Invoke(panel.view, null); Paint(panel);
                filtered = (ABPublishAsset[])viewType.GetField("filtered", Fields).GetValue(panel.view);
                Check(filtered.Length == 1 && filtered[0].Conflict, "publication asset search retains conflict state");
                panel.position = new Rect(60, 80, 940, 980); Paint(panel);
                CaptureWindow(panel, "Logs/PublishDependencies.png");
                window.SetGraph(config); Set(window, "tab", 3); Paint(window);
                var publish = (ABPublishPanel)typeof(ABBuildGraphWindow).GetField("publish", Fields).GetValue(window);
                var copy = new ProjectCopyPlan { dependencies = map };
                copy.errors.Add("Player 必要依赖与忽略规则冲突\n" + map.Explain("Assets/Art/Texture.asset"));
                typeof(ABPublishPanel).GetField("preview", Fields).SetValue(publish, copy);
                foreach (var size in new[] { new Vector2(950, 680), new Vector2(560, 680) })
                {
                    window.position = new Rect(60, 80, size.x, size.y); Paint(window);
                    Check(guiErrors.Count == 0, "full publishing panel accepts failed dependency preview at " + size);
                }
                Check(queries == scanned, "filter/search/full publishing panel use only the preview snapshot");
                var previewField = typeof(ABPublishPanel).GetField("preview", Fields);
                var messageField = typeof(ABPublishPanel).GetField("message", Fields);
                publish.SetPreview(copy);
                Check(((string)messageField.GetValue(publish)).Contains("1 项"), "failed preview status reflects this result's error count");
                publish.SetPreview(new ProjectCopyPlan { dependencies = map });
                Check(((string)messageField.GetValue(publish)).Contains("预检通过") && !((string)messageField.GetValue(publish)).Contains("1 项"), "successful recheck replaces previous error status");
                publish.SetPreview(copy);
                var viewField = typeof(ABPublishPanel).GetField("dependencyView", Fields);
                var modelField = typeof(ABPublishDependencyView).GetField("model", Fields);
                typeof(ABBuildGraphWindow).GetMethod("OnUndo", Fields).Invoke(window, null);
                Check(previewField.GetValue(publish) == null && modelField.GetValue(viewField.GetValue(publish)) == null, "Undo releases old publication plan and dependency graph");
                Check((string)messageField.GetValue(publish) == "", "Undo clears stale publication message");
                publish.SetPreview(copy); Paint(window);
                typeof(ABBuildGraphWindow).GetMethod("Change", Fields).Invoke(window, new object[] { "Test publication invalidation" });
                Check(previewField.GetValue(publish) == null, "node configuration changes invalidate publication classification");
                Check((string)messageField.GetValue(publish) == "", "configuration change clears stale publication message");
                publish.SetPreview(copy); Paint(window); window.SetGraph(null);
                Check(previewField.GetValue(publish) == null && modelField.GetValue(viewField.GetValue(publish)) == null, "switching configuration releases publication graph immediately");
                Check((string)messageField.GetValue(publish) == "", "switching configuration clears stale publication message");
            }
            finally { panel.Close(); }
        }
    }

    internal sealed class ABPublishDependencyReviewWindow : EditorWindow
    {
        internal ABPublishDependencies map;
        internal readonly ABPublishDependencyView view = new ABPublishDependencyView();
        Vector2 scroll;
        void OnGUI() { scroll = EditorGUILayout.BeginScrollView(scroll); view.Draw(map); EditorGUILayout.EndScrollView(); }
    }
}
