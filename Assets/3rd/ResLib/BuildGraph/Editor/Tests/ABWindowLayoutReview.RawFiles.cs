using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        public static void RunRawCopyUI()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use isolated review.");
            double ready = EditorApplication.timeSinceStartup + 2;
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                if (EditorApplication.timeSinceStartup < ready) return;
                EditorApplication.update -= tick;
                Application.logMessageReceived += Capture;
                try
                {
                    CheckRawCopyRules();
                    Check(guiErrors.Count == 0, "raw rule UI has no layout/runtime errors");
                    File.WriteAllLines("Logs/ABRawFilesUIReview.tsv", checks);
                    Debug.Log("ABRawFilesUIReview PASS: " + checks.Count); EditorApplication.Exit(0);
                }
                catch (Exception ex) { File.WriteAllLines("Logs/ABRawFilesUIReview.tsv", checks.Concat(new[] { "FAIL\t" + ex, string.Join("\n", guiErrors) })); Debug.LogException(ex); EditorApplication.Exit(1); }
                finally { Application.logMessageReceived -= Capture; }
            };
            EditorApplication.update += tick;
        }
        static void CheckRawCopyRules()
        {
            var panel = ScriptableObject.CreateInstance<ABRawRulesReviewWindow>();
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            panel.graph = graph;
            try
            {
                panel.Show(); panel.position = new Rect(70, 70, 900, 900); Paint(panel);
                Check(guiErrors.Count == 0, "empty raw rule UI draws without error");
                foreach (string root in new[] { "Assets/StreamingAssets", "Assets/streamingassets" })
                {
                    string reason = "";
                    try { ABRawFileCopy.Capture(Path.GetFullPath("."), new[] { new ABRawCopyRule { sourcePath = root, targetDirectory = "Any" } }); }
                    catch (InvalidOperationException ex) { reason = ex.Message; }
                    Check(reason.Contains("不能选择整个 StreamingAssets"), "whole StreamingAssets root rejected regardless of casing: " + root);
                }
                graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = "Assets/CustomData/Navigation", targetDirectory = "Navigation", includePattern = "*.bin;*.chunk", excludePattern = "Debug/*", requiredFiles = "Index.bin" });
                graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = "Assets/AnotherModule/Geometry", targetDirectory = "World", includePattern = "*.stream", recursive = false, enabled = false });
                foreach (var size in new[] { new Vector2(440, 620), new Vector2(900, 900) })
                {
                    panel.position = new Rect(70, 70, size.x, size.y); Paint(panel);
                    Check(guiErrors.Count == 0, "enabled/disabled raw rule controls layout/repaint at " + size);
                }
                CaptureWindow(panel, "Logs/RawCopyRules.png");
                Directory.CreateDirectory("Assets/RawRulesUIFixture"); AssetDatabase.Refresh();
                AssetDatabase.CreateAsset(graph, "Assets/RawRulesUIFixture/Rules.asset"); AssetDatabase.SaveAssets();
                var loaded = AssetDatabase.LoadAssetAtPath<ABBuildGraph>("Assets/RawRulesUIFixture/Rules.asset");
                var serialized = new SerializedObject(loaded).FindProperty("rawCopyRules");
                Check(serialized.arraySize == 2 && serialized.GetArrayElementAtIndex(0).FindPropertyRelative("requiredFiles").stringValue == "Index.bin", "raw rules serialize into asset with their required files");
                Undo.IncrementCurrentGroup(); Undo.RegisterCompleteObjectUndo(graph, "Raw rule test");
                graph.rawCopyRules[0].targetDirectory = "Changed"; Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                Check(graph.rawCopyRules[0].targetDirectory == "Navigation", "raw rule settings support Undo");
                Undo.PerformRedo(); Check(graph.rawCopyRules[0].targetDirectory == "Changed", "raw rule settings support Redo");
            }
            finally { panel.Close(); if (!AssetDatabase.Contains(graph)) UnityEngine.Object.DestroyImmediate(graph); }
        }
    }

    internal sealed class ABRawRulesReviewWindow : EditorWindow
    {
        internal ABBuildGraph graph;
        Vector2 scroll;
        void OnGUI()
        {
            if (graph == null) return;
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            { scroll = view.scrollPosition; ABPublishPanel.DrawRawCopyRules(graph); }
        }
    }
}
