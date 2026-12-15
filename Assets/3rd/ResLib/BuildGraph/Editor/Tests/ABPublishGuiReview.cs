using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    // Uses native EditorWindow events and real editor updates, never a Player build.
    public static class ABPublishGuiReview
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly List<string> checks = new List<string>(), errors = new List<string>();
        static readonly Dictionary<string, Rect> buttons = new Dictionary<string, Rect>();
        static ABBuildGraphWindow window;
        static ABBuildGraph graph;
        static ABPublishPanel panel;
        static IEnumerator steps;
        static double startAfter, deadline;
        static string expectedError;
        static int expectedLogs;
        static object Get(object target, string field) => target.GetType().GetField(field, Fields).GetValue(target);
        static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);
        static void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException(name); checks.Add("PASS\t" + name); File.WriteAllLines("Logs/ABPublishGuiProgress.tsv", checks); }
        static void Paint() { window.SendEvent(new Event { type = EventType.Layout }); window.SendEvent(new Event { type = EventType.Repaint }); }
        static void Capture(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (expectedError != null && message.Contains(expectedError)) { expectedLogs++; return; }
            errors.Add(message + "\n" + stack);
        }
        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal) || Application.isBatchMode)
                throw new InvalidOperationException("Use a fresh isolated graphical validation project.");
            startAfter = EditorApplication.timeSinceStartup + 2; deadline = startAfter + 90;
            Debug.Log("ABPublishGuiReview scheduled");
            Application.logMessageReceived += Capture;
            EditorApplication.update += Tick;
        }
        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < startAfter) return;
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("GUI review timeout");
                if (steps == null) steps = Review();
                if (!steps.MoveNext()) Finish(null);
            }
            catch (Exception ex) { Finish(ex); }
        }
        static void Finish(Exception failure)
        {
            EditorApplication.update -= Tick;
            if (window != null) window.Close();
            if (graph != null) UnityEngine.Object.DestroyImmediate(graph);
            Application.logMessageReceived -= Capture;
            if (failure == null && errors.Count > 0) failure = new InvalidOperationException(string.Join("\n", errors));
            File.WriteAllLines("Logs/ABPublishGuiReview.tsv", checks.Concat(failure == null ? Array.Empty<string>() : new[] { "FAIL\t" + failure, string.Join("\n", errors) }));
            if (failure == null) Debug.Log("ABPublishGuiReview PASS: " + checks.Count); else Debug.LogException(failure);
            EditorApplication.Exit(failure == null ? 0 : 1);
        }
        static void Click(string id)
        {
            var host = Get(window, "m_Parent");
            var hostRect = (Rect)host.GetType().GetProperty("screenPosition", Fields).GetValue(host);
            var point = buttons[id].center - hostRect.position;
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            window.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
        }
        static void ReviewWeixinStartup()
        {
            string dir = Path.Combine(Path.GetTempPath(), "WxStartup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "game.js");
            try
            {
                const string entry = "const managerConfig = { contextExt: { enableGLX: true, enableMetal: true } };\r\n";
                const string split = "import './wasm-split';\r\n";
                File.WriteAllText(path, entry);
                ABWeixinMiniGameSetup.ApplyStartupSettings(dir, true, 720, 30);
                string first = File.ReadAllText(path);
                Check(first.Contains("device.platform !== 'android'") && first.Contains("})(720, 30);")
                    && first.Contains("wx.setEnableDebug") && first.EndsWith(entry, StringComparison.Ordinal),
                    "Android settings precede the engine and preserve GLX, Metal and debug controls");
                File.WriteAllText(path, split + first);
                ABWeixinMiniGameSetup.ApplyStartupSettings(dir, true, 720, 30);
                Check(File.ReadAllText(path) == split + first, "reapplying settings after WASM splitting is idempotent");
                ABWeixinMiniGameSetup.ApplyStartupSettings(dir, false, 0, 60);
                string native = File.ReadAllText(path);
                Check(native.Contains("})(0, 60);") && !native.Contains("})(720, 30);") && !native.Contains("wx.setEnableDebug"),
                    "reset to native 60 FPS removes the previous cap and vConsole override");
                File.WriteAllText(path, split + entry);
                ABWeixinMiniGameSetup.ApplyStartupSettings(dir, false, 0, 60);
                Check(File.ReadAllText(path) == native, "regenerated split entry receives the same startup settings");
                string broken = native.Replace("// ABGraph:end-android-display", "");
                File.WriteAllText(path, broken);
                bool rejected = false;
                try { ABWeixinMiniGameSetup.ApplyStartupSettings(dir, true, 900, 60); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected && File.ReadAllText(path) == broken, "broken startup markers leave the original file untouched");
            }
            finally
            {
                File.Delete(path);
                Directory.Delete(dir);
            }
        }

        static IEnumerator Review()
        {
            Debug.Log("ABPublishGuiReview starting");
            ReviewWeixinStartup();
            foreach (var check in ABPlayerBuildProgressReview.RunChecks()) Check(true, check);
            graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault();
            graph.outputRoot = "Logs/GUI-NoPublish"; graph.useProjectVersion = false;
            window = ABBuildGraphWindow.Open(); window.SetGraph(graph); Set(window, "tab", 3);
            window.position = new Rect(40, 40, 1200, 1050);
            panel = (ABPublishPanel)Get(window, "publish");
            Set(panel, "lastProject", ""); Set(panel, "processId", 0);
            ((HashSet<string>)Get(panel, "expanded")).Clear();
            panel.buttonDrawn = (id, rect) => buttons[id] = rect;
            Paint(); Set(panel, "scroll", new Vector2(0, 450)); Paint();
            foreach (string id in new[] { "preview", "publish", "publish-player", "archive" })
            {
                Check(buttons.ContainsKey(id), id + " native button rendered");
                Debug.Log("ABPublishGuiReview clicking " + id + " at " + buttons[id]);
                Click(id);
                Check(panel.IsBusy && Get(panel, "pending") != null, id + " click queues operation without executing it inside OnGUI");
                var pending = Get(panel, "pending");
                Paint(); Click(id);
                Check(ReferenceEquals(pending, Get(panel, "pending")), id + " duplicate click cannot replace or duplicate pending operation");
                panel.Invalidate(); Paint();
                Check(!panel.IsBusy && errors.Count == 0, id + " invalidation cancels queued work and redraw remains balanced");
            }
            yield return null;
            Check(!Directory.Exists(graph.outputRoot), "cancelled button clicks never generate outputs or open confirmation dialogs");
            int calls = 0;
            panel.QueueAction(graph, () =>
            {
                Check(Event.current == null, "operation executes outside IMGUI event");
                Check(panel.IsBusy && !panel.QueueAction(graph, () => calls += 100), "reentrant operation is rejected while executing");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                calls++; panel.SetPreview(new ProjectCopyPlan());
            }, true);
            Check(calls == 0, "queuing does not run synchronously");
            yield return null;
            while (panel.IsBusy) yield return null;
            Paint();
            Check(calls == 1 && Get(panel, "preview") != null && errors.Count == 0, "real editor update with synchronous AssetDatabase refresh returns to healthy GUI");
            panel.RunPending(); Check(calls == 1, "consumed callback cannot run twice");
            var preview = Get(panel, "preview");
            panel.QueueAction(graph, () => calls++);
            yield return null;
            while (panel.IsBusy) yield return null;
            Check(calls == 2 && ReferenceEquals(preview, Get(panel, "preview")), "non-build action preserves current preview");

            panel.QueueAction(graph, () => calls++); panel.Invalidate();
            yield return null;
            Check(calls == 2 && !panel.IsBusy, "configuration invalidation removes scheduled callback");
            panel.QueueAction(graph, () => calls++); window.SetGraph(null);
            yield return null;
            Check(calls == 2 && !panel.IsBusy, "switching graph cancels queued action");
            window.SetGraph(graph); Paint();
            panel.QueueAction(graph, () => { throw new OperationCanceledException("GUI_CANCEL_PROBE"); }, true);
            yield return null;
            while (panel.IsBusy) yield return null;
            Check(((string)Get(panel, "message")).Contains("已取消") && errors.Count == 0, "cancellation clears busy state without secondary layout errors");
            expectedError = "GUI_FAILURE_PROBE"; expectedLogs = 0;
            panel.QueueAction(graph, () => { throw new InvalidOperationException(expectedError); }, true);
            yield return null;
            while (panel.IsBusy) yield return null;
            Check(expectedLogs == 1 && ((string)Get(panel, "message")).Contains(expectedError), "real operation failure keeps original diagnostic once");
            expectedError = null; Paint();
            var failed = new ProjectCopyPlan(); failed.errors.Add("GUI_VALIDATION_PROBE");
            expectedError = "GUI_VALIDATION_PROBE"; expectedLogs = 0;
            panel.QueueAction(graph, () => { throw new ABPublishValidationException(failed); }, true);
            yield return null;
            while (panel.IsBusy) yield return null;
            Check(expectedLogs == 1 && ReferenceEquals(failed, Get(panel, "preview")), "validation failure restores classification result");
            expectedError = null; Paint();
            panel.QueueAction(graph, () => panel.SetPreview(new ProjectCopyPlan()), true);
            yield return null;
            while (panel.IsBusy) yield return null;
            Check(((string)Get(panel, "message")).Contains("预检通过"), "retry after failure replaces stale error");

            // Trigger actual ExitGUI inside the real panel's scopes and exception handler.
            bool exitThrown = false, returned = false;
            panel.buttonDrawn = (id, rect) =>
            {
                if (exitThrown) return;
                exitThrown = true;
                try { typeof(ABPublishPanel).GetMethod("Execute", Fields).Invoke(panel, new object[] { (Action)(() => GUIUtility.ExitGUI()), true }); returned = true; }
                catch (TargetInvocationException ex) when (ex.InnerException is ExitGUIException)
                { ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); }
            };
            Paint(); panel.buttonDrawn = null; Paint();
            Check(exitThrown && !returned && errors.Count == 0, "ExitGUI propagates through operation handler and GUI scopes without EndScrollView/EndArea errors");
            foreach (var size in new[] { new Vector2(560, 680), new Vector2(1400, 900) })
            { window.position = new Rect(40, 40, size.x, size.y); Paint(); Check(errors.Count == 0, "post-operation resize redraw balanced at " + size); }
            string progressRoot = Path.GetFullPath("Logs/ProgressPanel-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(progressRoot, "Proj"));
            using (var current = System.Diagnostics.Process.GetCurrentProcess())
                File.WriteAllText(Path.Combine(progressRoot, "PLAYER_STARTED.txt"), "PID=" + current.Id + "\nSTART_UTC_TICKS=" + DateTime.UtcNow.AddMinutes(-2).Ticks + "\nPROCESS_START_UTC_TICKS=" + current.StartTime.ToUniversalTime().Ticks);
            File.WriteAllText(Path.Combine(progressRoot, "PlayerBuild.log"), "Start importing Assets/Example/Ships/Ship.prefab using Guid(test)\n");
            Set(panel, "lastProject", Path.Combine(progressRoot, "Proj")); Set(panel, "nextStatus", 0d); Set(panel, "scroll", Vector2.zero);
            window.position = new Rect(40, 40, 1000, 760); Paint();
            var buildProgress = (ABPlayerBuildProgress)Get(panel, "progress");
            Check(buildProgress.Active && buildProgress.Title.Contains("出包进行中") && buildProgress.Step == 1, "native panel renders explicit running state with import stage");
            yield return null; Paint();
            typeof(ABWindowLayoutReview).GetMethod("CaptureWindow", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { window, "Logs/PCBuildProgress.png" });
            window.position = new Rect(40, 40, 560, 680); Paint();
            Check(errors.Count == 0, "progress panel remains layout-balanced at narrow width");
            File.WriteAllText(Path.Combine(progressRoot, "PLAYER_FAILED.txt"), "Test fixture: compiler failed before producing Player.");
            Set(panel, "nextStatus", 0d); Paint();
            Check(buildProgress.Failed && !buildProgress.Active && errors.Count == 0, "native panel switches to failure without stale success or layout errors");
            panel.QueueAction(graph, () => calls++); window.Close(); window = null;
            yield return null;
            Check(calls == 2 && !panel.IsBusy && Get(panel, "owner") == null && Get(panel, "pending") == null, "window closure cancels pending work and releases graph/action references");
            Check(!panel.QueueAction(graph, () => calls++), "disposed panel rejects new work");
            Check(errors.Count == 0, "no unexpected GUI or layout error across all interactions");
        }
    }
}
