using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private sealed class TimelineDisplayRow
        {
            public (Action action, NodeBase start, string branch, int depth) data;
            public bool isSharedReference;
            public string primaryParentUid;
            public string Key => data.action.Uid + "|" + data.branch;
            public List<TimelineDisplayRow> siblings;
            public readonly List<TimelineDisplayRow> children = new List<TimelineDisplayRow>();
        }

        private GraphObject timelineOrderGraph;
        private string timelineOrderPrefix;
        private readonly Dictionary<string, List<string>> timelineOrders = new Dictionary<string, List<string>>();

        private List<TimelineDisplayRow> BuildTimelineDisplay(Root root)
        {
            if (timelineOrderGraph != graph || timelineOrderPrefix == null)
            {
                timelineOrderGraph = graph;
                timelineOrders.Clear();
                timelineOrderPrefix = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(graph, out string guid, out long fileId)
                    ? "WhiteFog.TimelineRows/" + Application.dataPath + "/" + guid + "/" + fileId + "/" : "";
            }
            var top = new List<TimelineDisplayRow>();
            var levels = new List<List<TimelineDisplayRow>> { top };
            var primaryParentByAction = new Dictionary<string, string>(System.StringComparer.Ordinal);
            foreach (var data in TimelineRows(root))
            {
                var siblings = levels[data.depth];
                bool sharedRef = false;
                string firstParent = null;
                if (data.depth > 0 && data.action != null)
                {
                    if (primaryParentByAction.TryGetValue(data.action.Uid, out firstParent))
                        sharedRef = true;
                    else
                        primaryParentByAction[data.action.Uid] = data.start?.Uid ?? "";
                }
                var row = new TimelineDisplayRow
                {
                    data = data,
                    siblings = siblings,
                    isSharedReference = sharedRef,
                    primaryParentUid = firstParent
                };
                siblings.Add(row);
                if (levels.Count == data.depth + 1) levels.Add(row.children);
                else levels[data.depth + 1] = row.children;
            }

            var display = new List<TimelineDisplayRow>();
            void QueueSiblings(List<TimelineDisplayRow> siblings, Stack<TimelineDisplayRow> pending)
            {
                if (siblings.Count > 1)
                {
                    string group = TimelineGroup(siblings[0]);
                    if (!timelineOrders.TryGetValue(group, out var order))
                    {
                        string saved = timelineOrderPrefix.Length == 0 ? "" : EditorPrefs.GetString(timelineOrderPrefix + group, "");
                        timelineOrders[group] = order = saved.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries).ToList();
                    }
                    // New actions and source markers keep their default slots. Only reorder known rows.
                    if (order.Count > 0)
                    {
                        var slots = Enumerable.Range(0, siblings.Count)
                            .Where(i => !IsSourceTime(siblings[i].data.action) && order.Contains(siblings[i].Key)).ToArray();
                        var sorted = slots.Select(i => siblings[i]).OrderBy(r => order.IndexOf(r.Key)).ToArray();
                        for (int i = 0; i < slots.Length; i++) siblings[slots[i]] = sorted[i];
                    }
                }
                for (int i = siblings.Count - 1; i >= 0; i--) pending.Push(siblings[i]);
            }
            var pendingRows = new Stack<TimelineDisplayRow>();
            QueueSiblings(top, pendingRows);
            while (pendingRows.Count > 0)
            {
                var row = pendingRows.Pop();
                display.Add(row);
                QueueSiblings(row.children, pendingRows);
            }
            return display;
        }

        private static string TimelineGroup(TimelineDisplayRow row) =>
            row.data.depth == 0 ? "cast" : "event/" + row.data.start.Uid;

        private void MoveTimelineRow(TimelineDisplayRow row, List<TimelineDisplayRow> movable, int from, int to)
        {
            if (!CanShowNodeMoveButtons) return;
            movable.RemoveAt(from);
            movable.Insert(to, row);
            string group = TimelineGroup(row);
            var order = movable.Select(r => r.Key).ToList();
            timelineOrders[group] = order;
            if (timelineOrderPrefix.Length > 0) EditorPrefs.SetString(timelineOrderPrefix + group, string.Join("\n", order));
            Repaint();
        }

        private void DrawTimelineMoveButtons(TimelineDisplayRow row, ref Rect label)
        {
            if (!CanShowNodeMoveButtons) return;
            var movable = row.siblings.Where(r => !IsSourceTime(r.data.action)).ToList();
            if (movable.Count < 2) return;
            int index = movable.IndexOf(row);
            const float width = 22;
            var button = new Rect(label.xMax - 2 * width, label.y + 2, width, label.height - 4);
            label.xMax = button.x - 2;
            using (new EditorGUI.DisabledScope(index == 0))
                if (GUI.Button(button, new GUIContent("↑", "上移显示行，保留出招时间和执行顺序。"), EditorStyles.miniButtonLeft))
                    MoveTimelineRow(row, movable, index, index - 1);
            button.x += width;
            using (new EditorGUI.DisabledScope(index == movable.Count - 1))
                if (GUI.Button(button, new GUIContent("↓", "下移显示行，保留出招时间和执行顺序。"), EditorStyles.miniButtonRight))
                    MoveTimelineRow(row, movable, index, index + 1);
        }

        private readonly Dictionary<(RuntimeAnimatorController, string, float), SkillMotionTimeline> motionTimings =
            new Dictionary<(RuntimeAnimatorController, string, float), SkillMotionTimeline>();
        private readonly Dictionary<RuntimeAnimatorController, Dictionary<string, object>> motionParameters =
            new Dictionary<RuntimeAnimatorController, Dictionary<string, object>>();
        private bool expandMotionParameters;

        private void RefreshMotionTimings()
        {
            nativeDamageGraphs = null;
            motionTimings.Clear();
            Repaint();
        }

        private UndoPropertyModification[] OnMotionAssetEdited(UndoPropertyModification[] modifications)
        {
            foreach (var modification in modifications)
            {
                var targetAsset = modification.currentValue?.target;
                if (targetAsset is RuntimeAnimatorController || targetAsset is AnimatorState ||
                    targetAsset is AnimatorStateMachine || targetAsset is AnimatorTransitionBase || targetAsset is Motion)
                {
                    RefreshMotionTimings();
                    break;
                }
            }
            return modifications;
        }

        private Dictionary<string, object> ParametersFor(RuntimeAnimatorController runtime)
        {
            if (!motionParameters.TryGetValue(runtime, out var values))
                motionParameters[runtime] = values = new Dictionary<string, object>();
            return values;
        }

        private SkillMotionTimeline MotionTimeline(Action action)
        {
            if (!SkillMotion.UsesBinding(action)) return null;
            var motion = SkillMotion.For(action, graph as OriginalSkillGraph);
            var runtime = MotionController(graph, action);
            if (motion.source == SkillMotion.Source.AnimationClip)
            {
                var clip = SkillAnimationClipField.Resolve(motion);
                if (graph is HitReactionGraph)
                    return SkillMotionTimeline.Clip(clip);

                float? nextCutoff = null;
                bool crossfadeFromPrior = false;
                if (graph?.RootSet != null && graph.RootSet.outputPort.Count > 0 &&
                    graph.RootSet.outputPort[0].uid.Contains(action.Uid + "#0"))
                {
                    var role = MotionEntity(graph, action);
                    foreach (var other in graph.RootSet.Actions)
                    {
                        if (other == null || other == action || !SkillMotion.UsesBinding(other)) continue;
                        if (!graph.RootSet.outputPort[0].uid.Contains(other.Uid + "#0")) continue;
                        if (MotionEntity(graph, other) != role) continue;
                        var otherMotion = SkillMotion.For(other, graph as OriginalSkillGraph);
                        if (otherMotion.isBaseAnimation != motion.isBaseAnimation) continue;

                        if (other.WaitTime > action.WaitTime + 0.0001f)
                        {
                            float delta = other.WaitTime - action.WaitTime;
                            if (!nextCutoff.HasValue || delta < nextCutoff.Value)
                                nextCutoff = delta;
                        }
                        else if (other.WaitTime < action.WaitTime - 0.0001f)
                        {
                            var priorClip = SkillAnimationClipField.Resolve(otherMotion);
                            if (otherMotion.source == SkillMotion.Source.AnimationClip && priorClip)
                            {
                                float priorTail = (priorClip.isLooping || otherMotion.isBaseAnimation) ? float.PositiveInfinity :
                                    priorClip.length + (otherMotion.enableClipBlend && runtime
                                        ? Mathf.Max(0f, otherMotion.clipBlendOutSeconds - Mathf.Clamp(otherMotion.clipEarlyExitSeconds, 0f, priorClip.length))
                                        : 0f);
                                if (other.WaitTime + priorTail > action.WaitTime + 0.001f)
                                    crossfadeFromPrior = true;
                            }
                        }
                    }
                }
                return SkillMotionTimeline.Clip(clip, motion, runtime, nextCutoff, crossfadeFromPrior);
            }
            var key = (runtime, motion.StatePath, motion.transitionSeconds);
            if (motionTimings.TryGetValue(key, out var existing)) return existing;
            var controller = runtime is AnimatorOverrideController wrapped ? wrapped.runtimeAnimatorController : runtime;
            return motionTimings[key] = SkillMotionTimeline.Sample(runtime, controller as AnimatorController, motion,
                runtime ? ParametersFor(runtime) : null);
        }

        private static string TimingLabel(SkillMotionTimeline timing) =>
            timing.complete ? timing.seconds.ToString("0.00") + " 秒" : "时长待定";

        private static void DrawMotionResult(SkillMotionTimeline timing)
        {
            if (timing == null) return;
            EditorGUILayout.LabelField("每次播放时长（预演）", TimingLabel(timing));
            EditorGUILayout.HelpBox(timing.Description, timing.complete ? MessageType.None : MessageType.Info);
        }

        private void DrawMotionParameters(RuntimeAnimatorController runtime, AnimatorController controller)
        {
            var parameters = controller.parameters;
            if (parameters.Length == 0) return;
            expandMotionParameters = EditorGUILayout.Foldout(expandMotionParameters, "预演起始参数（" + parameters.Length + "）", true);
            if (!expandMotionParameters) return;
            var values = ParametersFor(runtime);
            EditorGUILayout.HelpBox("参数仅用于这张时间轴。Trigger 在起手时触发一次。", MessageType.None);
            foreach (var parameter in parameters)
            {
                values.TryGetValue(parameter.name, out var previous);
                object changed, defaultValue;
                EditorGUI.BeginChangeCheck();
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Int:
                        defaultValue = parameter.defaultInt;
                        changed = SkillFieldHelp.DelayedIntField(parameter.name, previous is int i ? i : parameter.defaultInt, "设置时间轴预演开始时这个动画参数的值，用于判断 Animator 的状态转场。Trigger 勾选后在预演开始时触发一次。");
                        break;
                    case AnimatorControllerParameterType.Float:
                        defaultValue = parameter.defaultFloat;
                        changed = SkillFieldHelp.DelayedFloatField(parameter.name, previous is float f ? f : parameter.defaultFloat, "设置时间轴预演开始时这个动画参数的值，用于判断 Animator 的状态转场。Trigger 勾选后在预演开始时触发一次。");
                        break;
                    default:
                        bool trigger = parameter.type == AnimatorControllerParameterType.Trigger;
                        defaultValue = !trigger && parameter.defaultBool;
                        changed = SkillFieldHelp.Toggle(parameter.name + (trigger ? "（Trigger）" : ""), previous is bool b ? b : (bool)defaultValue, "设置时间轴预演开始时这个动画参数的值，用于判断 Animator 的状态转场。Trigger 勾选后在预演开始时触发一次。");
                        break;
                }
                if (EditorGUI.EndChangeCheck())
                {
                    if (Equals(changed, defaultValue)) values.Remove(parameter.name);
                    else values[parameter.name] = changed;
                    RefreshMotionTimings();
                }
            }
            if (values.Count > 0 && GUILayout.Button("恢复 Controller 默认参数")) { values.Clear(); RefreshMotionTimings(); }
        }

        private static Rect TimelineLabel(Rect row) =>
            new Rect(row.x, row.y, Mathf.Min(260, row.width * .40f), row.height);

        private static Rect TimelineLane(Rect row) =>
            Rect.MinMaxRect(TimelineLabel(row).xMax + 5, row.y + 2, row.xMax - 4, row.yMax - 2);

        private static float TimelineTickStep(float horizon, float width)
        {
            float desired = horizon / Mathf.Max(1, Mathf.Floor(width / 64));
            float unit = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(desired)));
            float ratio = desired / unit;
            return unit * (ratio <= 1 ? 1 : ratio <= 2 ? 2 : ratio <= 5 ? 5 : 10);
        }

        private void DrawTimelineRuler(Rect lane, float horizon, float step)
        {
            for (int i = 0; i * step <= horizon; i++)
            {
                float time = i * step;
                float x = lane.x + lane.width * time / horizon;
                EditorGUI.DrawRect(new Rect(x, lane.yMax - 3, 1, 3), Color.gray);
                var text = new GUIContent(time.ToString("0.###") + " s");
                float width = EditorStyles.miniLabel.CalcSize(text).x;
                GUI.Label(new Rect(Mathf.Min(x + 2, lane.xMax - width), lane.y - 2, width, lane.height), text, EditorStyles.miniLabel);
            }
            DrawTimelineCursor(lane, horizon);
            int control = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(control))
            {
                case EventType.MouseDown when e.button == 0 && lane.Contains(e.mousePosition):
                    GUIUtility.hotControl = control;
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == control:
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == control:
                    GUIUtility.hotControl = 0;
                    break;
                default:
                    return;
            }
            cursor = Mathf.Clamp01((e.mousePosition.x - lane.x) / lane.width) * horizon;
            e.Use();
            Repaint();
        }

        private static void DrawTimelineGrid(Rect lane, float horizon, float step)
        {
            EditorGUI.DrawRect(lane, new Color(.13f, .19f, .21f));
            for (int i = 0; i * step <= horizon; i++)
                EditorGUI.DrawRect(new Rect(lane.x + lane.width * i * step / horizon, lane.y, 1, lane.height), new Color(.22f, .29f, .30f));
        }

        private void DrawTimelineCursor(Rect lane, float horizon) =>
            EditorGUI.DrawRect(new Rect(lane.x + cursor / horizon * lane.width, lane.y, 1, lane.height), Color.white);

        private static void DrawMotionBands(Rect lane, float horizon, Action action, SkillMotionTimeline timing)
        {
            float scale = lane.width / horizon;
            float start = lane.x + action.WaitTime * scale;
            float repeats = Span(action);
            if (repeats > 0)
            {
                // Paint the scheduling window below the first playback and the last possible tail.
                EditorGUI.DrawRect(new Rect(start, lane.yMax - 3, scale * (repeats + timing.seconds), 2), new Color(.47f,.58f,.66f));
            }
            for (int i = 0; i < timing.bands.Count; i++)
            {
                var band = timing.bands[i];
                float end = i + 1 < timing.bands.Count ? timing.bands[i+1].start : timing.seconds;
                if (end <= band.start) continue;
                var rect = new Rect(start + scale * band.start, lane.y + 2, Mathf.Max(1, (end - band.start) * scale), lane.height - 5);
                EditorGUI.DrawRect(rect, band.blend ? new Color(.95f,.73f,.42f) : new Color(.31f,.72f,.62f));
                GUI.Label(rect, new GUIContent("", band.name + "  " + band.start.ToString("0.00") + "–" + end.ToString("0.00") + " 秒"), GUIStyle.none);
            }
            if (!timing.complete)
                EditorGUI.DrawRect(new Rect(start + scale * timing.seconds, lane.y + 1, 4, lane.height - 2), new Color(.96f,.7f,.34f));
        }

        private static void DrawAudioBand(Rect lane, float horizon, Action action, string clipName, float seconds, bool selected)
        {
            float scale = lane.width / horizon;
            float start = lane.x + action.WaitTime * scale;
            float repeats = Span(action);
            if (repeats > 0)
            {
                EditorGUI.DrawRect(new Rect(start, lane.yMax - 3, scale * (repeats + seconds), 2), new Color(.47f, .58f, .66f));
            }
            var rect = new Rect(start, lane.y + 2, Mathf.Max(3, seconds * scale), lane.height - 5);
            EditorGUI.DrawRect(rect, selected ? new Color(.32f, .83f, .66f) : new Color(.31f, .72f, .62f));
            GUI.Label(rect, new GUIContent("", clipName + "  0.00–" + seconds.ToString("0.00") + " 秒"), GUIStyle.none);
        }
    }
}
