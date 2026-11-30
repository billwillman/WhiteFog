using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        public static void RunSpecialFoldersUI()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal) || Application.isBatchMode) throw new InvalidOperationException("Use isolated graphical review.");
            double ready = EditorApplication.timeSinceStartup + 2;
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                if (EditorApplication.timeSinceStartup < ready) return;
                EditorApplication.update -= tick; Application.logMessageReceived += Capture;
                try
                {
                    CheckSpecialFolderUI();
                    File.WriteAllLines("Logs/ABSpecialFoldersUIReview.tsv", checks);
                    Debug.Log("ABSpecialFoldersUIReview PASS: " + checks.Count); EditorApplication.Exit(0);
                }
                catch (Exception ex) { File.WriteAllLines("Logs/ABSpecialFoldersUIReview.tsv", checks.Concat(new[] { "FAIL\t" + ex, string.Join("\n", guiErrors) })); Debug.LogException(ex); EditorApplication.Exit(1); }
                finally { Application.logMessageReceived -= Capture; }
            };
            EditorApplication.update += tick;
        }

        static void CheckSpecialFolderUI()
        {
            foreach (string path in new[] { "Assets/StreamingAssets/Any", "Assets/StreamingAssets/Windows", "Assets/Nested/Resources", "Assets/Editor Default Resources", "Assets/Gizmos" }) Directory.CreateDirectory(path);
            File.WriteAllText("Assets/StreamingAssets/Any/Large.bytes", "fixture"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault(); graph.useProjectVersion = false;
            graph.excludedCopyPaths.Add("Assets/StreamingAssets"); graph.excludedCopyPaths.Add("Assets/StreamingAssets/Any");
            graph.excludedCopyPaths.Add("Assets/Nested");
            graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = "Assets/StreamingAssets/Any", targetDirectory = "Any", includePattern = "*.bytes" });
            graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID("Assets/StreamingAssets/Any/Large.bytes"));
            graph.allowedCopyFiles.Add("Assets/StreamingAssets/Any/Large.bytes");
            var window = ABBuildGraphWindow.Open(); window.SetGraph(graph); Set(window, "tab", 3); window.minSize = new Vector2(400, 300);
            var panel = (ABPublishPanel)typeof(ABBuildGraphWindow).GetField("publish", Fields).GetValue(window);
            var buttons = new Dictionary<string, Rect>(); panel.buttonDrawn = (id, rect) => buttons[id] = rect;
            var panelType = typeof(ABPublishPanel);
            var expanded = (HashSet<string>)panelType.GetField("expanded", Fields).GetValue(panel);
            foreach (string path in new[] { "Assets/StreamingAssets", "Assets/Nested", "Assets/3rd", "Assets/3rd/ResLib" }) expanded.Add(path);
            panelType.GetField("lastProject", Fields).SetValue(panel, ""); panelType.GetField("processId", Fields).SetValue(panel, 0);
            string rawBefore = JsonUtility.ToJson(graph.rawCopyRules[0]);
            try
            {
                foreach (var size in new[] { new Vector2(440, 680), new Vector2(960, 900), new Vector2(1400, 1000) })
                {
                    window.position = new Rect(30, 30, size.x, size.y); Paint(window);
                    Check(guiErrors.Count == 0, "full special-folder publishing UI layout/repaint at " + size);
                    Check(buttons.ContainsKey("raw-settings:Assets/StreamingAssets") && buttons.ContainsKey("raw-settings:Assets/StreamingAssets/Any"), "StreamingAssets root and children expose independent configuration");
                    Check(!buttons.Keys.Any(k => k.StartsWith("ordinary-exclude:Assets/StreamingAssets", StringComparison.Ordinal)), "no misleading ordinary exclusion checkbox under StreamingAssets");
                    Check(buttons.ContainsKey("ordinary-exclude:Assets/Nested/Resources"), "nested Resources retains ordinary exclusion control");
                }
                Check(ABPublishPaths.LegacyStreamingExclusions(graph) == 2 && JsonUtility.ToJson(graph.rawCopyRules[0]) == rawBefore, "drawing never silently migrates existing configuration");
                var accept = panelType.GetMethod("AcceptOrdinaryInput", Fields);
                Check(!(bool)accept.Invoke(panel, new object[] { "Assets/StreamingAssets/Any/Large.bytes" }), "ordinary selector rejects StreamingAssets and requests focus on independent settings");
                Paint(window); Paint(window);
                float anchor = (float)panelType.GetField("rawSectionY", Fields).GetValue(panel);
                Check(anchor > 0 && ((Vector2)panelType.GetField("scroll", Fields).GetValue(panel)).y > 0, "configuration navigation scrolls to independent settings");
                // Keep the cleanup control in view, then exercise a real native mouse event.
                panelType.GetField("scroll", Fields).SetValue(panel, new Vector2(0, anchor)); Paint(window);
                CaptureWindow(window, "Logs/SpecialFoldersRaw.png");
                var host = typeof(EditorWindow).GetField("m_Parent", Fields).GetValue(window);
                var hostRect = (Rect)host.GetType().GetProperty("screenPosition", Fields).GetValue(host);
                Vector2 point = buttons["clean-legacy-streaming"].center - hostRect.position;
                Check(point.x > 0 && point.x < window.position.width && point.y > 0 && point.y < window.position.height, "legacy cleanup button is visible for native click: " + point);
                Undo.IncrementCurrentGroup();
                // point is already relative to HostView, including dock margins.
                window.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
                window.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
                Paint(window); Undo.FlushUndoRecordObjects();
                Check(ABPublishPaths.LegacyStreamingExclusions(graph) == 0 && graph.excludedCopyPaths.Contains("Assets/Nested"), "native cleanup removes only obsolete StreamingAssets exclusions at " + point);
                Check(JsonUtility.ToJson(graph.rawCopyRules[0]) == rawBefore && graph.playerCopyGuids.Count == 1 && graph.allowedCopyFiles.Count == 1, "cleanup does not expand raw scope or silently remove invalid inputs");
                Undo.PerformUndo(); Paint(window); Check(ABPublishPaths.LegacyStreamingExclusions(graph) == 2, "cleanup supports Undo");
                Undo.PerformRedo(); Paint(window); Check(ABPublishPaths.LegacyStreamingExclusions(graph) == 0, "cleanup supports Redo");
                panelType.GetField("scroll", Fields).SetValue(panel, new Vector2(0, 600)); Paint(window); CaptureWindow(window, "Logs/SpecialFoldersTree.png");
                Check(guiErrors.Count == 0, "no GUI errors after navigation, cleanup and Undo/Redo");
            }
            finally { window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
