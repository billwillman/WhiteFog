using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private static readonly string[] GroupModes = { "全部满足（且）", "任一满足（或）", "部分满足（至少一项成立且至少一项不成立）", "全部不满足" };
        private static readonly string[] OutputModes = { "本次检查结果", "开关状态", "累计满足次数达到门槛", "保持 1 帧", "保持 5 帧", "保持 1 秒" };

        private static Trigger AddEntryTrigger(Root root)
        {
            var trigger = new Trigger(root) { Position = root.Position - Vector2.right * LayoutColumnStep };
            PlaceBelowObstacles(new List<NodeBase> { trigger }, OccupiedNodeRects(root).ToList());
            root.Triggers.Add(trigger);
            Wire(trigger, root, 0);
            return trigger;
        }

        internal static ConditionGroup AddGroup(Root root, NodeBase owner, int port)
        {
            var group = new ConditionGroup(root) { Position = owner.Position - Vector2.right * LayoutColumnStep };
            PlaceBelowObstacles(new List<NodeBase> { group }, OccupiedNodeRects(root).ToList());
            root.ConditionGroups.Add(group);
            Wire(group, owner, port);
            return group;
        }

        private void DrawGroup(Root root, ConditionGroup group, HashSet<ConditionGroup> ancestors, NodeBase context)
        {
            var mode = (LogicType)EditorGUILayout.Popup("组内条件", (int)group.Type, GroupModes);
            if (mode != group.Type) Change(() => group.Type = mode);
            if (group.inputPort[0].uid.Count == 0)
                EditorGUILayout.LabelField(mode == LogicType.And || mode == LogicType.Nor
                    ? "空组当前为成立。" : "空组当前为不成立。", EditorStyles.miniLabel);
            DrawConditionButtons(root, group, 0);
            DrawConditionLinks(root, group, 0, ancestors, context);
        }

        private void DrawConditionButtons(Root root, NodeBase owner, int port)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("添加条件")) ShowConditionMenu(key => AddHandler(root, owner, key, port));
                if (GUILayout.Button("添加条件组")) Change(() => AddGroup(root, owner, port));
            }
        }

        private void DrawHandlerOutput(Handler handler)
        {
            var mode = (HandlerStateType)EditorGUILayout.Popup("条件输出", (int)handler.StateType, OutputModes);
            if (mode != handler.StateType) Change(() => handler.StateType = mode);
            if (mode == HandlerStateType.Every_X_Time)
            {
                int count = Mathf.Max(1, EditorGUILayout.DelayedIntField("累计门槛（次）", handler.xTimeCount));
                if (count != handler.xTimeCount) Change(() => handler.xTimeCount = count);
                EditorGUILayout.LabelField("MCC 累计条件更新为真的次数。达到门槛后可持续输出，直到复位。投射物第几次实际接触请在命中动作上设置。", EditorStyles.wordWrappedMiniLabel);
            }
            else if (mode == HandlerStateType.Switch)
                EditorGUILayout.LabelField("读取条件最近写入的开关值。再次检查时条件可以写入新的结果。", EditorStyles.wordWrappedMiniLabel);
            if (mode != HandlerStateType.Every_X_Time && handler.xTimeCount > 1)
                EditorGUILayout.LabelField("已存累计门槛", handler.xTimeCount + " 次（累计条件模式生效）");
        }

        private void DrawTriggerReset(Root root, Trigger trigger)
        {
            bool auto = EditorGUILayout.Popup("入口复位", trigger.AutoReset ? 0 : 1,
                new[] { "每次检查后复位", "复位条件全部满足时" }) == 0;
            if (auto != trigger.AutoReset) Change(() => trigger.AutoReset = auto);
            if (!auto)
            {
                EditorGUILayout.LabelField("复位条件", EditorStyles.boldLabel);
                DrawConditionButtons(root, trigger, 1);
                DrawConditionLinks(root, trigger, 1);
                if (trigger.inputPort[1].uid.Count == 0)
                    EditorGUILayout.HelpBox("复位条件为空时，每次检查后都会复位。", MessageType.Info);
            }
            else if (trigger.inputPort.Count > 1 && trigger.inputPort[1].uid.Count > 0)
                EditorGUILayout.LabelField("已连接的复位条件", string.Join("、", trigger.inputPort[1].uid.Select(link => link.Split('#')[0]))
                    + "（按条件复位时生效）", EditorStyles.wordWrappedLabel);
        }

        private void AddBranchChoice(GenericMenu menu, NodeBase parent, int output)
        {
            menu.AddItem(new GUIContent("条件分支（成立时、否则）"), false,
                () => Change(() => selection = AddExecutionBranch(graph.RootSet, parent, output).Uid));
        }

        internal static Branch AddExecutionBranch(Root root, NodeBase parent, int output)
        {
            if (parent is Action action) action.EnsureArrivalPort();
            var branch = new Branch(root) { Type = BranchType.Action, Position = parent.Position + Vector2.right * LayoutColumnStep };
            branch.FormatPort();
            PlaceBelowObstacles(new List<NodeBase> { branch }, OccupiedNodeRects(root).ToList());
            root.Branchs.Add(branch);
            Wire(parent, branch, 1, output);
            return branch;
        }

        private static IEnumerable<NodeBase> ExecutionOrigins(Root root, NodeBase node)
        {
            if (!(node is Branch)) { yield return node; yield break; }
            var sources = ExecutionSources(root);
            var visited = new HashSet<NodeBase>();
            var pending = new Stack<NodeBase>();
            pending.Push(node);
            while (pending.Count > 0)
            {
                var source = pending.Pop();
                if (!visited.Add(source)) continue;
                if (source is Branch branch)
                {
                    foreach (var parent in sources[branch.Uid + "#1"]) pending.Push(parent);
                }
                else yield return source;
            }
        }

        private static string BranchTimelineLabel(Branch branch, ILookup<string, NodeBase> sources)
        {
            string input = branch.Uid + "#1";
            var origins = sources[input].Distinct().Select(n => n is Action a ? HitEventSource(a) :
                n is Branch b ? b.Uid + " · " + (b.outputPort[0].uid.Contains(input) ? "成立时" : "否则") : "施法入口");
            return "条件分支 · " + branch.Uid + "　" + string.Join(" / ", origins.DefaultIfEmpty("未连接"));
        }

        private void DrawActionBranch(Root root, Branch branch, ILookup<string, NodeBase> sources)
        {
            EditorGUILayout.LabelField(BranchTimelineLabel(branch, sources), EditorStyles.boldLabel);
            EditorGUILayout.LabelField("上游事件发生时检查以下条件，全部满足走「成立时」，否则走「否则」。", EditorStyles.wordWrappedMiniLabel);
            if (branch.inputPort[0].uid.Count == 0)
                EditorGUILayout.HelpBox("尚未设置条件，当前总是走「成立时」。", MessageType.Info);
            DrawConditionButtons(root, branch, 0);
            DrawConditionLinks(root, branch, 0);
            for (int i = 0; i < 2; i++)
            {
                int output = i;
                bool reachable = output == 0 || branch.inputPort[0].uid.Count != 0;
                if (!reachable && branch.outputPort[output].uid.Count == 0) continue;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(output == 0 ? "成立时" : "否则", EditorStyles.boldLabel);
                    foreach (var link in branch.outputPort[output].uid)
                    {
                        string uid = link.Split('#')[0];
                        var child = root.Actions.Find(a => a.Uid == uid);
                        if (GUILayout.Button(child == null ? "条件分支 · " + uid : HitActionLabel(child))) selection = uid;
                    }
                    if (!reachable)
                        EditorGUILayout.HelpBox("已连接的动作保留在「否则」。添加判断条件后，此路线才可能执行。", MessageType.Info);
                    else if (GUILayout.Button("添加动作"))
                    {
                        var menu = new GenericMenu();
                        AddBranchChoice(menu, branch, output);
                        AddActionChoices(menu, (key, stage) => Change(() =>
                            selection = AddConfiguredAction(root, key, stage, 0, branch, output).Uid), CanContinueProjectile(root, branch));
                        menu.ShowAsContext();
                    }
                }
            }
            if (branch.outputPort.All(p => p.uid.Count == 0) && GUILayout.Button("移除空分支"))
                Change(() =>
                {
                    var parent = sources[branch.Uid + "#1"].FirstOrDefault();
                    foreach (var link in branch.inputPort[0].uid.ToArray()) RemoveConditionLink(root, branch, 0, link);
                    DisconnectNode(root, branch);
                    root.Branchs.Remove(branch);
                    selection = parent?.Uid ?? root.Uid;
                });
        }
    }
}
