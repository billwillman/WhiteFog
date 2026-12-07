using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private static string BattleTargetDefault => SkillTargetRule.DistanceDefault
            ? "通用规则：" + SkillTargetRule.DistanceDefault.name : "通用规则（缺少选目标资源）";

        // Branches forward the incoming entities. Selection only replaces SelectedTarget.
        // Contact and settlement events start a new context with the victim as Target.
        internal static string TargetSourceText(GraphObject skill, NodeBase owner, ILookup<string, NodeBase> sources,
            EntityType role, out bool available)
        {
            bool selected = role == EntityType.SelectedTarget;
            bool next = role == EntityType.NextCastTarget;
            available = false;
            var descriptions = new List<string>();
            var visited = new HashSet<NodeBase>();
            var pending = new Queue<NodeBase>();
            void TraceInputs(NodeBase node)
            {
                for (int port = 0; port < node.inputPort.Count; port++)
                    foreach (var parent in sources[node.Uid + "#" + port]) pending.Enqueue(parent);
            }
            if (owner is Trigger || owner is Root) pending.Enqueue(skill.RootSet);
            else TraceInputs(owner);
            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();
                if (!visited.Add(parent)) continue;
                if (skill is PassiveSkillGraph passive && parent is Root)
                {
                    available |= !selected && !next;
                    descriptions.Add(selected ? "此分支尚未选择目标" : next ? "被动入口没有投射物名单" : PassiveTargetLabel(passive.entry));
                }
                else if (skill is HitReactionGraph && (parent is Root || parent is Action { ClassName: "HitKnockback" }))
                {
                    available |= !selected && !next;
                    descriptions.Add(selected ? "此分支尚未选择目标" : next ? "受击入口没有主动施法名单" :
                        GraphEditorText.ReactionRole(EntityType.Target.ToString()));
                }
                else if (parent is Root)
                {
                    available |= !selected && !next && skill.CastSelection != null;
                    descriptions.Add(next ? "施法入口尚未发生投射物命中，无法取得命中名单的下一人" :
                        selected ? "这条施法入口没有执行「选择目标」动作" : skill.castWithoutTarget ? "直接出招，本次没有主目标" :
                        skill.useLocalCastRule || skill.primaryTargetRule ? "「" + skill.CastSelectionName + "」选出的第一人" : BattleTargetDefault);
                }
                else if (parent is Action action && action.ClassName == "SelectTarget" && selected)
                {
                    available |= action.EffectiveSelection != null;
                    descriptions.Add(SelectionDescription(action, skill));
                }
                else if (next && parent is Action { ClassName: "RedirectProjectile" })
                    TraceInputs(parent); // The next leg still uses the original projectile's ordered list.
                else if (parent is Action hit && hit.ClassName != "SelectTarget" && hit.ClassName != "CountTargets" && IsHitSource(hit, skill))
                {
                    if (next)
                    {
                        int limit = hit.useAimRule ? hit.ActiveAimRule?.settings?.Limit ?? 0 : skill is HitReactionGraph ? 0 : skill.CastTargetLimit;
                        bool hasList = (SkillProjectile.IsLaunch(hit) || SkillProjectile.IsImpactLaunch(hit)) &&
                            hit.projectileSnap && hit.projectileSnap.settings != null && !SkillProjectile.DirectionalFor(hit) &&
                            !SkillProjectile.PiercesFor(hit);
                        bool hasNext = hasList && CanAimBeforeLast(hit, limit);
                        available |= hasNext;
                        descriptions.Add(hit.Uid + (hasNext ? " 命中时按这枚投射物的名单取下一人" :
                            hasList && skill is HitReactionGraph && !hit.useAimRule ? " 未配置独立瞄准名单，可按规则选择续飞目标" :
                            hasList ? " 的起始序号已到名单末尾，无法再取下一人" : " 的命中事件没有下一目标名单"));
                        continue;
                    }
                    available |= !selected;
                    descriptions.Add(selected ? hit.Uid + " 命中后尚未重新选目标" :
                        hit.EmitsSettledHit ? hit.Uid + " 刚判定命中的角色" :
                        (hit.ClassName == "BoneHitbox" ? "骨骼命中盒 " : hit.ClassName == "OriginalSkillVisual" && !SkillProjectile.IsLaunch(hit) ? "轨道特效 " : "投射物 ") +
                        hit.Uid + " 刚碰到的角色");
                }
                else TraceInputs(parent);
            }
            return descriptions.Count == 0 ? "未找到触发此动作的连线" : string.Join(" / ", descriptions.Distinct());
        }

        internal static bool PassiveSelectionAvailable(PassiveSkillGraph skill, NodeBase node)
        {
            if (node == null) return false;
            var root = skill.RootSet;
            var sources = ExecutionSources(root);
            var nodes = LayoutNodes(root).ToLookup(n => n.Uid);
            var pending = new Stack<NodeBase>();
            var visited = new HashSet<NodeBase>();
            pending.Push(node);
            while (pending.Count > 0)
            {
                var consumer = pending.Pop();
                if (!visited.Add(consumer)) continue;
                if (consumer is Action || consumer is Branch { Type: BranchType.Action })
                {
                    TargetSourceText(skill, consumer, sources, EntityType.SelectedTarget, out bool available);
                    if (available) return true;
                    continue;
                }
                if (consumer is Root or Trigger) continue;
                foreach (var link in consumer.outputPort.SelectMany(p => p.uid))
                    foreach (var next in nodes[root.GetNodeName(link)]) pending.Push(next);
            }
            return false;
        }

        private const int ListedTargetSlots = 12;

        private static bool CanAimBeforeLast(Action shot, int limit)
        {
            int slot = Mathf.Max(1, shot.castTargetIndex);
            if (limit > slot) return true;
            var policy = shot.rosterShortfall;
            if (policy == Action.RosterShortfall.Random) return limit >= 2 && slot > 2;
            if (policy == Action.RosterShortfall.Cycle)
            {
                // A shorter roster may wrap this aim to someone before its end.
                for (int count = 2; count < slot && count <= limit; count++)
                    if (slot % count != 0) return true;
            }
            return false;
        }

        private static string SlotLabel(string roster, int slot) => $"{roster} · 第 {slot} 个目标";

        // Recipient rules use a normal MCC SelectTarget action. The node graph, preview and
        // export therefore all traverse the same connections and the same per-target branches.
        private static bool IsRuleRecipient(Action action, string field)
        {
            if (field == null || action.ClassName == "Flash" || SkillProjectile.IsLaunch(action) ||
                SkillProjectile.IsImpactLaunch(action) || SkillPresentationTargets.SendsPrefabMessage(action)) return false;
            if (field == "target" && action.ClassName == "OriginalSkillVisual")
                return action.IntValues.ElementAtOrDefault(0) == 6;
            return field == "target" || field == "entity" || field == "actor" || field == "redirectTarget";
        }

        private static Action RecipientSelector(Root root, Action recipient, int port)
        {
            if (recipient == null) return null;
            var incoming = recipient.inputPort[0].uid;
            if (incoming.Count != 1) return null;
            string owner = recipient.Uid + "#" + port;
            return root.Actions.Find(a => a.ClassName == "SelectTarget" &&
                a.StringValues.FirstOrDefault() == owner && incoming[0] == a.Uid + "#0" &&
                a.outputPort[0].uid.Count == 1 && a.outputPort[0].uid[0] == recipient.Uid + "#0" &&
                a.Type == ActionType.Only_Once && !a.inputPort.Skip(1).Any(p => p.uid.Count > 0));
        }

        internal static EntityClass BindEntityRole(Root root, CustomNode node, int port, EntityType role, bool editUid = false)
        {
            var input = node.inputPort[port].uid;
            var source = root.Entities.Find(e => input.Contains(e.Uid + "#0"));
            if (source?.Type == role && !editUid) return source;
            if (source != null && source.outputPort[0].uid.Count == 1)
            {
                source.Type = role;
                return source;
            }
            // Rebinding one field must not change another consumer of a shared entity.
            foreach (var n in LayoutNodes(root))
                foreach (var output in n.outputPort) output.uid.Remove(node.Uid + "#" + port);
            input.Clear();
            var entity = new EntityClass(root) { Type = role, Position = node.Position + Vector2.left * LayoutColumnStep,
                EntityUid = source?.EntityUid ?? "" };
            PlaceBelowObstacles(new List<NodeBase> { entity }, OccupiedNodeRects(root).ToList());
            root.Entities.Add(entity);
            Wire(entity, node, port);
            return entity;
        }

        private static void MoveExecutionInputs(Root root, Action from, Action to)
        {
            string oldLink = from.Uid + "#0";
            foreach (var n in LayoutNodes(root))
                foreach (var output in n.outputPort)
                    for (int i = 0; i < output.uid.Count; i++)
                        if (output.uid[i] == oldLink) output.uid[i] = to.Uid + "#0";
            to.inputPort[0].uid.AddRange(from.inputPort[0].uid);
            from.inputPort[0].uid.Clear();
        }

        internal static Action EnableRecipientRule(Root root, Action recipient, int port, bool isHitReaction = false)
        {
            var existing = RecipientSelector(root, recipient, port);
            if (existing != null) return existing;
            var selector = new Action(root) { ClassName = "SelectTarget", WaitTime = recipient.WaitTime,
                projectileHitNumber = recipient.projectileHitNumber,
                selectionRules = recipient.selectionRules ?? (isHitReaction
                    ? SkillTargetSelection.CreateForHitReaction(AfterProjectileContact(root, recipient))
                    : new SkillTargetSelection { sceneEnemies = true }),
                selectionRuleAsset = recipient.selectionRuleAsset,
                Position = recipient.Position + Vector2.left * LayoutColumnStep };
            selector.ResetInputPortSetting();
            selector.StringValues.Add(recipient.Uid + "#" + port);
            PlaceBelowObstacles(new List<NodeBase> { selector }, OccupiedNodeRects(root).ToList());
            root.Actions.Add(selector);
            MoveExecutionInputs(root, recipient, selector);
            Wire(selector, recipient, 0);
            recipient.WaitTime = 0;
            recipient.projectileHitNumber = 0;
            recipient.selectionRules = null;
            recipient.selectionRuleAsset = null;
            BindEntityRole(root, recipient, port, EntityType.SelectedTarget);
            return selector;
        }

        internal static void DisableRecipientRule(Root root, Action recipient, Action selector)
        {
            // If the user expanded this node in the graph, its other branches/conditions must survive.
            if (selector.outputPort[0].uid.Count != 1 ||
                selector.inputPort.Skip(1).Any(p => p.uid.Count > 0) || selector.Type != ActionType.Only_Once) return;
            selector.outputPort[0].uid.Remove(recipient.Uid + "#0");
            recipient.inputPort[0].uid.Remove(selector.Uid + "#0");
            MoveExecutionInputs(root, selector, recipient);
            recipient.WaitTime += selector.WaitTime;
            recipient.projectileHitNumber = selector.projectileHitNumber;
            recipient.selectionRules = selector.selectionRules;
            recipient.selectionRuleAsset = selector.selectionRuleAsset;
            DisconnectNode(root, selector);
            root.Actions.Remove(selector);
        }

        private static bool RequiresSceneActor(Action node) => node?.ClassName is "Animation" or "Instantiate" or "Flash" or "AreaWarning";

        private string EntityRoleSource(EntityType role, NodeBase owner, ILookup<string, NodeBase> sources,
            bool requiresActor, out bool available)
        {
            if (graph is PassiveSkillGraph && role == EntityType.Dealer)
            {
                available = true;
                return "被动持有者（自己）";
            }
            if (graph is HitReactionGraph && role == EntityType.Dealer)
            {
                available = true;
                return GraphEditorText.ReactionRole(role.ToString());
            }
            if (role == EntityType.Target || role == EntityType.SelectedTarget || role == EntityType.NextCastTarget)
                return TargetSourceText(graph, owner, sources, role, out available);
            available = !requiresActor || role != EntityType.Instance;
            return available ? "" : "此字段需要场景角色，技能执行实例没有对应的角色模型";
        }

        private void DrawEntityRole(EntityClass entity, string label, string help, NodeBase owner,
            ILookup<string, NodeBase> sources, Action shot, Action presentation, Action recipient, CustomNode node, int port)
        {
            int limit = graph is HitReactionGraph or PassiveSkillGraph ? 0 : graph.CastTargetLimit;
            int slot = shot?.castTargetIndex ?? 0;
            const string roster = "本次施法名单";
            bool usesRoster = slot > 0;
            var role = entity?.Type ?? EntityType.Target;
            bool ruleAim = shot != null && shot.useAimRule;
            bool visualRule = SkillPresentationTargets.UsesRule(presentation);
            string source = EntityRoleSource(role, owner, sources, RequiresSceneActor(presentation), out bool available);
            int roleIndex = Array.IndexOf(EntityRoleValues, (int)role);
            string savedRole = roleIndex >= 0 ? EntityRoleLabels[roleIndex] : role.ToString();
            var selector = RecipientSelector(graph.RootSet, recipient, port);
            string binding = node.inputPort[port].uid.FirstOrDefault();
            string active = ruleAim || visualRule || selector != null ? RuleAimSourceLabel :
                usesRoster ? SlotLabel(roster, slot) :
                entity == null ? (binding == null ? "未连接" : "节点图输入 · " + binding) :
                (role == EntityType.Target || (graph is HitReactionGraph or PassiveSkillGraph) && role == EntityType.Dealer) && available ? source : savedRole;
            if (!ruleAim && !visualRule && selector == null && !usesRoster && entity != null && !available) active += "（当前不可用）";
            using (new SkillFieldHelp.Row(label, help))
            {
                var field = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label));
                if (EditorGUI.DropdownButton(field, new GUIContent(active), FocusType.Keyboard))
                    EntityRoleMenu(entity, owner, sources, shot, ruleAim, roster, limit, slot, presentation,
                        recipient, selector, node, port).DropDown(field);
            }
            if (visualRule || selector != null)
            {
                DrawTargetSelection(selector ?? presentation);
                return;
            }
            if (entity == null && !ruleAim && !usesRoster)
            {
                EditorGUILayout.LabelField("可从下拉菜单选择角色，或在节点图查看实体输入。", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            if (ruleAim)
            {
                DrawProjectileAimRule(shot, Change);
                return;
            }
            if (usesRoster)
            {
                if (slot > ListedTargetSlots && limit > ListedTargetSlots)
                {
                    int ordinal = SkillFieldHelp.DelayedIntField("目标序号", slot, $"有效范围为 1 至 {limit}。");
                    if (ordinal != slot) Change(() => shot.castTargetIndex = Mathf.Clamp(ordinal, 1, limit));
                }
                if (!available)
                    EditorGUILayout.LabelField($"已存实体绑定「{savedRole}」在此上游不可用。当前按名单序号瞄准。", EditorStyles.wordWrappedMiniLabel);
                DrawRosterShortfall(shot, Change);
                if (limit < slot && shot.rosterShortfall == Action.RosterShortfall.Skip)
                    EditorGUILayout.HelpBox($"{roster}最多选 {limit} 人，已配置的第 {Mathf.Max(1, slot)} 个目标不可用。", MessageType.Warning);
            }
            else if (!available)
                EditorGUILayout.HelpBox($"已配置「{savedRole}」当前不可用。{source}。", MessageType.Warning);
            else if (role == EntityType.SelectedTarget || source.Contains(" / "))
                EditorGUILayout.LabelField(source, EditorStyles.wordWrappedLabel);
        }

        private GenericMenu EntityRoleMenu(EntityClass entity, NodeBase owner, ILookup<string, NodeBase> sources,
            Action shot, bool ruleAim, string roster, int limit, int slot, Action presentation,
            Action recipient, Action selector, CustomNode node, int port)
        {
            bool usesRoster = ruleAim || slot > 0;
            var menu = new GenericMenu();
            bool visualRule = SkillPresentationTargets.UsesRule(presentation);
            if (shot != null)
                menu.AddItem(new GUIContent(RuleAimSourceLabel), ruleAim, () => Change(() => shot.useAimRule = true));
            else if (presentation != null && selector == null)
            {
                bool noRoster = !HasCastTargetRoster(graph);
                menu.AddItem(new GUIContent(RuleAimSourceLabel), visualRule, () => Change(() => SkillPresentationTargets.SetRuleMode(presentation, true,
                    noRoster, !(graph is PassiveSkillGraph) && noRoster && AfterProjectileContact(graph.RootSet, presentation))));
            }
            else if (recipient != null)
            {
                bool noRoster = !HasCastTargetRoster(graph);
                menu.AddItem(new GUIContent(RuleAimSourceLabel), selector != null,
                    () => Change(() => EnableRecipientRule(graph.RootSet, recipient, port, noRoster)));
            }
            for (int i = 0; i < EntityRoleValues.Length; i++)
            {
                var choice = (EntityType)EntityRoleValues[i];
                if (graph is PassiveSkillGraph && choice == EntityType.NextCastTarget) continue;
                if (choice == EntityType.Instance && shot != null) continue;
                var text = EntityRoleLabels[i];
                var description = EntityRoleSource(choice, selector ?? owner, sources, RequiresSceneActor(presentation), out bool valid);
                if (!valid) continue;
                if ((graph is HitReactionGraph or PassiveSkillGraph) && (choice == EntityType.Target || choice == EntityType.Dealer)) text = description;
                else if (choice == EntityType.Target) text = description.Contains(" / ") ? "由本次触发的分支决定" : description;
                menu.AddItem(new GUIContent(text.Replace(" / ", "、")), !usesRoster && !visualRule && selector == null && entity?.Type == choice, () => Change(() =>
                {
                    if (shot != null) SelectCastAim(shot, 0);
                    if (visualRule) SkillPresentationTargets.SetRuleMode(presentation, false);
                    if (selector != null) DisableRecipientRule(graph.RootSet, recipient, selector);
                    BindEntityRole(graph.RootSet, node, port, choice);
                }));
            }
            if (shot == null) return menu;
            if (limit > 0)
            {
                menu.AddSeparator("");
                for (int i = 1; i <= Mathf.Min(limit, ListedTargetSlots); i++)
                {
                    int ordinal = i;
                    menu.AddItem(new GUIContent(SlotLabel(roster, i)), !ruleAim && slot == i,
                        () => Change(() => SelectCastAim(shot, ordinal)));
                }
                if (limit > ListedTargetSlots)
                    menu.AddItem(new GUIContent(roster + " · 其他序号"), !ruleAim && slot > ListedTargetSlots,
                        () => Change(() => SelectCastAim(shot, Mathf.Max(ListedTargetSlots + 1, Mathf.Min(slot, limit)))));
            }
            return menu;
        }

        internal static void SelectCastAim(Action shot, int slot)
        {
            shot.useAimRule = false;
            shot.castTargetIndex = slot;
        }

        private static string SelectionDescription(Action action, GraphObject ownerGraph)
        {
            bool isHitReaction = ownerGraph is HitReactionGraph;
            bool noRoster = ownerGraph && !HasCastTargetRoster(ownerGraph);
            var rule = action.EffectiveSelection;
            if (rule == null) return action.Uid + " 尚未配置选目标规则";
            string relative = isHitReaction ? "受击者自身" :
                ownerGraph is PassiveSkillGraph ? "被动持有者" :
                IsBuffDesignGraph(ownerGraph) ? "状态施加者" : null;
            string pool = !rule.UsesScenePool
                ? (isHitReaction ? " 使用了受击图没有的施法名单" : noRoster ? $" 使用了{NoCastRosterReason(ownerGraph)}的施法名单" : " 从本次施法名单中选")
                : isHitReaction && rule.EffectivePool == SkillTargetSelection.CandidatePool.SceneEnemies
                    ? " 从受击者自身的场景敌方实体中选"
                    : " 从" + SkillTargetSelection.PoolLabel(rule.EffectivePool, false, relative) + "中选";
            var parts = new List<string> { action.Uid + pool };
            if (rule.filters.Count > 0) parts.Add(string.Join(" 且 ", rule.filters.Select(FilterDescription)));
            if (rule.priorities.Count > 0) parts.Add(string.Join(" → ", rule.priorities.Select(p =>
                isHitReaction && p is TargetListOrder ? p.Label + "（受击图无施法名单）" :
                noRoster && p is TargetListOrder ? p.Label + "（当前图无施法名单）" : p?.Label ?? "缺失排序规则")));
            parts.Add($"最多 {rule.Limit} 人，此处取当前选中的那一人");
            return string.Join("，", parts) + "。";
        }

        private static string FilterDescription(TargetFilter filter) => filter switch {
            TargetInRadius radius => $"距离 {radius.radius:0.##} 米以内",
            TargetInSector sector => sector.Description,
            TargetLowHealth health => $"生命比例 ≤ {health.percent:0.##}%",
            _ => filter?.Label ?? "缺失筛选条件"
        };

        // Choosing a source is an editor-only draft until an asset has been assigned.
        private Action pendingSharedTargetRule;
        private GraphObject pendingSharedCastRule;
        private const string SharedTargetRuleLabel = "共用规则 Asset";

        private sealed class CastRuleDropdown : UnityEditor.IMGUI.Controls.AdvancedDropdown
        {
            private readonly string[] options;
            private readonly System.Action<int> choose;
            public CastRuleDropdown(string[] options, System.Action<int> choose)
                : base(new UnityEditor.IMGUI.Controls.AdvancedDropdownState())
            {
                this.options = options;
                this.choose = choose;
                minimumSize = new Vector2(220, 134);
            }
            protected override UnityEditor.IMGUI.Controls.AdvancedDropdownItem BuildRoot()
            {
                var root = new UnityEditor.IMGUI.Controls.AdvancedDropdownItem("施法选目标规则");
                for (int i = 0; i < options.Length; i++)
                    root.AddChild(new UnityEditor.IMGUI.Controls.AdvancedDropdownItem(options[i]) { id = i });
                return root;
            }
            protected override void ItemSelected(UnityEditor.IMGUI.Controls.AdvancedDropdownItem item) => choose(item.id);
        }

        private void DrawCastRuleSource(SkillTargetRule current, System.Action<SkillTargetRule> select)
        {
            bool local = graph.useLocalCastRule;
            bool pending = pendingSharedCastRule == graph;
            int source = pending || (current && !local) ? 2 : local ? 1 : 0;
            void Choose(int choice)
            {
                if (choice == source) return;
                pendingSharedCastRule = null;
                if (choice == 0) select(null);
                else if (choice == 2)
                {
                    if (current) select(current);
                    else pendingSharedCastRule = graph;
                }
                else Change(() =>
                {
                    graph.localCastRule ??= new SkillTargetSelection {
                        sceneEnemies = true, maxTargets = graph.CastTargetLimit,
                        filters = new List<TargetFilter> { new TargetAlive() },
                        priorities = new List<TargetPriority> { new TargetNearest() }
                    };
                    graph.useLocalCastRule = true;
                });
                Repaint();
            }
            var choices = new[] { BattleTargetDefault, "本技能规则", SharedTargetRuleLabel };
            using (new SkillFieldHelp.Row("施法选目标规则", "通用规则跟随工程默认设置。本技能规则直接编辑本招的候选范围、筛选和排序。"))
            {
                var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent("施法选目标规则"));
                if (EditorGUI.DropdownButton(rect, new GUIContent(choices[source]), FocusType.Keyboard))
                    new CastRuleDropdown(choices, Choose).Show(rect);
            }
            if (source != 2) return;
            var shown = local ? null : current;
            var picked = (SkillTargetRule)SkillFieldHelp.ObjectField("选目标规则 Asset", shown, typeof(SkillTargetRule), false,
                "选择或拖入共用规则后，技能才按该规则重新选人。");
            if (picked != shown) select(picked);
            var preset = SkillTargetRule.DistanceDefault;
            if (preset && preset != shown && GUILayout.Button("使用「" + preset.name + "」")) select(preset);
        }

        internal static bool PassiveRuleAllowed(SkillTargetRule rule) =>
            rule && rule.settings is { UsesScenePool: true } settings &&
            settings.filters?.Any(f => f is TargetUnhit or TargetUnhitDuringCast) != true &&
            settings.priorities?.Any(p => p is TargetListOrder) != true;

        internal static bool SceneEnemyRuleAllowed(SkillTargetRule rule, bool afterProjectileContact) =>
            rule && rule.settings is { UsesScenePool: true } settings &&
            settings.priorities?.Any(p => p is TargetListOrder) != true &&
            (afterProjectileContact || settings.filters?.Any(f => f is TargetUnhit or TargetUnhitDuringCast) != true);

        private static string NoCastRosterReason(GraphObject asset) =>
            asset is PassiveSkillGraph ? "被动技能没有主动施法目标名单" :
            asset is HitReactionGraph ? "受击图没有主动施法目标名单" :
            IsBuffDesignGraph(asset) ? "状态周期图没有主动施法目标名单" :
            asset && asset.castWithoutTarget ? "当前技能设为『无需目标，直接出招』，没有施法目标名单" :
            "当前图没有主动施法目标名单";

        private void DrawTargetRulePicker(SkillTargetRule current, System.Action<SkillTargetRule> select, Action node)
        {
            const string label = "规则来源", local = "本节点规则";
            bool shared = current || pendingSharedTargetRule == node;
            string caption = shared ? SharedTargetRuleLabel : local;
            const string help = "动作执行时使用此规则选人。选用共用资源会保留节点内的设置，切回本节点规则后继续生效。";
            using (new SkillFieldHelp.Row(label, help))
            {
                var field = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label));
                var evt = Event.current;
                if (field.Contains(evt.mousePosition) && (evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform)
                    && DragAndDrop.objectReferences.Length == 1 && DragAndDrop.objectReferences[0] is SkillTargetRule dragged)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                    if (evt.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        if (dragged != current) select(dragged);
                    }
                    evt.Use();
                }
                if (EditorGUI.DropdownButton(field, new GUIContent(caption), FocusType.Keyboard))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent(local), !current && !shared, () =>
                    {
                        pendingSharedTargetRule = null;
                        if (current) select(null);
                        Repaint();
                    });
                    menu.AddItem(new GUIContent(SharedTargetRuleLabel), shared, () =>
                        {
                            pendingSharedTargetRule = current ? null : node;
                            Repaint();
                        });
                    menu.AddSeparator("");
                    bool afterContact = !(graph is PassiveSkillGraph) && node != null && AfterProjectileContact(graph.RootSet, node);
                    var rules = GameSkillPaths.FindContent("t:SkillTargetRule")
                        .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal)
                        .Select(AssetDatabase.LoadAssetAtPath<SkillTargetRule>).Where(rule => rule &&
                            (graph is PassiveSkillGraph ? PassiveRuleAllowed(rule) :
                             HasCastTargetRoster(graph) || SceneEnemyRuleAllowed(rule, afterContact)));
                    foreach (var group in rules.GroupBy(rule => rule.name))
                    {
                        bool duplicate = group.Count() > 1;
                        foreach (var rule in group)
                        {
                            string item = duplicate ? AssetDatabase.GetAssetPath(rule) : rule.name;
                            item = "快速引用/" + item;
                            menu.AddItem(new GUIContent(item), rule == current, () => select(rule));
                        }
                    }
                    menu.DropDown(field);
                }
            }
            if (shared)
            {
                var shown = current;
                var picked = (SkillTargetRule)SkillFieldHelp.ObjectField("选目标规则 Asset", shown, typeof(SkillTargetRule), false,
                    "拖入规则，或点右侧圆点选择已有的 SkillTargetRule。绑定后可查看生效的筛选和排序。");
                if (picked != shown) select(picked);
            }
        }

        private void DrawRuleReference(Action node = null)
        {
            bool entry = node == null;
            bool hasRoster = entry || HasCastTargetRoster(graph);
            bool afterContact = !(graph is PassiveSkillGraph) && !entry && AfterProjectileContact(graph.RootSet, node);
            var current = entry ? graph.primaryTargetRule : node.selectionRuleAsset;
            void BindRule(SkillTargetRule value)
            {
                if (value && graph is PassiveSkillGraph && !PassiveRuleAllowed(value))
                {
                    ShowNotification(new GUIContent("请选择使用场景实体、且不依赖投射物或施法名单的规则"));
                    return;
                }
                if (value && !hasRoster && !SceneEnemyRuleAllowed(value, afterContact))
                {
                    ShowNotification(new GUIContent("请选择使用当前场景实体（敌方/本方/全部）且不依赖施法名单的规则"));
                    return;
                }
                ApplyRule(value);
            }
            void ApplyRule(SkillTargetRule value) => Change(() =>
            {
                if (entry)
                {
                    pendingSharedCastRule = null;
                    graph.useLocalCastRule = false;
                    graph.primaryTargetRule = value;
                }
                else
                {
                    pendingSharedTargetRule = null;
                    node.selectionRuleAsset = value;
                }
            });
            if (entry) DrawCastRuleSource(current, BindRule);
            else DrawTargetRulePicker(current, BindRule, node);
            if (current && graph is PassiveSkillGraph && !PassiveRuleAllowed(current))
                EditorGUILayout.HelpBox("已绑定规则依赖施法名单或投射物，请更换规则或切回本节点规则。", MessageType.Warning);
            else if (current && !hasRoster && !SceneEnemyRuleAllowed(current, afterContact))
                EditorGUILayout.HelpBox(NoCastRosterReason(graph) + "，请更换为当前场景实体规则或切回本节点规则。", MessageType.Warning);
            current = entry ? graph.primaryTargetRule : node.selectionRuleAsset;
            if (!entry && !current && pendingSharedTargetRule == node)
            {
                EditorGUILayout.HelpBox("请选择共用规则。绑定前仍按节点原有配置执行。", MessageType.Info);
                return;
            }
            var ruleAsset = entry ? graph.EffectiveTargetRule : current;
            if (entry && pendingSharedCastRule == graph && !current)
            {
                EditorGUILayout.HelpBox("请选择共用 Asset。绑定前仍使用" + (graph.useLocalCastRule ? "本技能规则。" : BattleTargetDefault + "。"), MessageType.Info);
                return;
            }
            if (entry && graph.useLocalCastRule)
            {
                using (var serialized = new SerializedObject(graph))
                {
                    DrawRuleSettings(graph.localCastRule, serialized.FindProperty("localCastRule"), Change, castEntry: true);
                    serialized.ApplyModifiedProperties();
                }
                EditorGUILayout.LabelField("排序后的第 1 人是主目标；本次实际选中的人数写入 cast.targetCount（入口条件、动作与公式可读）。无人符合时，本次不施放。", EditorStyles.wordWrappedLabel);
                return;
            }
            if (entry && ruleAsset && ruleAsset.settings != null)
            {
                EditorGUILayout.LabelField($"本次施法最多选 {graph.CastTargetLimit} 人，排序后的第 1 人是主目标；当次实际选中人数写入 cast.targetCount（入口条件、动作与公式可读）。无人符合时，本次不施放。", EditorStyles.wordWrappedLabel);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!current && GUILayout.Button(entry || node.selectionRules == null ? "新建选目标规则" : "将节点规则另存为共用规则"))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("新建选目标规则", "选目标规则", "asset", "选择共用规则的保存位置。");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var created = CreateInstance<SkillTargetRule>();
                        if (!entry && node.selectionRules != null)
                            created.settings = JsonUtility.FromJson<SkillTargetSelection>(JsonUtility.ToJson(node.selectionRules));
                        else if (!entry && !hasRoster)
                            created.settings = SkillTargetSelection.CreateForHitReaction(afterContact);
                        AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
                        if (AssetDatabase.Contains(created)) { BindRule(created); current = ruleAsset = created; }
                        else DestroyImmediate(created);
                    }
                }
                if (ruleAsset && GUILayout.Button("打开共用规则")) EditorUtility.OpenPropertyEditor(ruleAsset);
            }
            if (!current && !entry) return;
            var rule = ruleAsset ? ruleAsset.settings : null;
            if (rule == null) { EditorGUILayout.HelpBox("这份规则缺少选目标设置。", MessageType.Warning); return; }
            string relative = graph is HitReactionGraph ? "受击者自身" :
                graph is PassiveSkillGraph ? "被动持有者" :
                IsBuffDesignGraph(graph) ? "状态施加者" : "施法者";
            EditorGUILayout.LabelField("从哪里选", rule.UsesScenePool
                ? SkillTargetSelection.PoolLabel(rule.EffectivePool, entry, relative)
                : (entry ? "战斗提供的候选名单" : "本次施法目标名单"));
            if (!hasRoster && !rule.UsesScenePool)
                EditorGUILayout.HelpBox(NoCastRosterReason(graph) + "。请选择适用的共用规则，或切回本节点规则。", MessageType.Warning);
            EditorGUILayout.LabelField("筛选条件", rule.filters.Count == 0 ? "所有候选者" : string.Join(" 且 ", rule.filters.Select(FilterDescription)), EditorStyles.wordWrappedLabel);
            var order = rule.priorities.Select(p => entry && p is TargetNearest ? "离施法者最近" : p?.Label ?? "缺失排序规则")
                .Concat(new[] { "并列时按战斗实体标识" });
            EditorGUILayout.LabelField("选择顺序", string.Join(" → ", order), EditorStyles.wordWrappedLabel);
            if (entry && !current)
            {
                int limit = Mathf.Max(1, SkillFieldHelp.DelayedIntField("最多选几个", graph.CastTargetLimit,
                    "从通用规则排序后的名单中取前几人，第一个是主目标。"));
                if (limit != graph.CastTargetLimit) Change(() => graph.castTargetLimit = limit);
            }
            else if (!entry) EditorGUILayout.LabelField("最多选几个", rule.Limit.ToString());
        }

        private void DrawTargetSelection(Action action)
        {
            EditorGUILayout.LabelField("选目标规则", EditorStyles.boldLabel);
            DrawRuleReference(action);
            if (action.selectionRuleAsset || pendingSharedTargetRule == action) return;
            var rules = action.selectionRules;
            bool noCastRoster = !HasCastTargetRoster(graph);
            bool contact = !(graph is PassiveSkillGraph) && AfterProjectileContact(graph.RootSet, action);
            if (rules == null)
            {
                if (GUILayout.Button("配置选择目标")) Change(() => action.selectionRules = noCastRoster
                    ? SkillTargetSelection.CreateForHitReaction(contact) : new SkillTargetSelection());
                return;
            }
            using (var asset = new SerializedObject(graph))
            {
                var actions = asset.FindProperty("RootSet.Actions");
                var config = actions.GetArrayElementAtIndex(graph.RootSet.Actions.IndexOf(action)).FindPropertyRelative("selectionRules");
                DrawRuleSettings(rules, config, Change, isHitReaction: noCastRoster, afterProjectileContact: contact,
                    passive: graph is PassiveSkillGraph, noRosterReason: noCastRoster ? NoCastRosterReason(graph) : null,
                    buff: IsBuffDesignGraph(graph));
                asset.ApplyModifiedProperties();
            }
            EditorGUILayout.LabelField(action.ClassName == "SelectTarget"
                ? "对每个入选角色执行一次后续动作，并向分支提供本次实际选中人数（select.count）；无候选目标时，本分支结束。"
                : action.ClassName == "CountTargets"
                    ? "按规则统计当前符合条件的真实人数（0 至上限），写入内置变量 target.count，随后向后执行一次（0 人时也会执行）。"
                    : "每个入选角色播放一次表现。无人入选时跳过表现。", EditorStyles.wordWrappedMiniLabel);
        }

        internal static void DrawRuleSettings(SkillTargetSelection rules, SerializedProperty config, System.Action<System.Action> change, bool castEntry = false,
            bool isHitReaction = false, bool afterProjectileContact = true, bool passive = false, string noRosterReason = null, bool buff = false)
        {
            int limit = Mathf.Max(1, SkillFieldHelp.DelayedIntField("最多选几个", rules.Limit,
                "先筛选，再排序，最后取前几人。用在技能入口时第一人是主目标（实际人数写入 cast.targetCount）。用在「选择目标」时逐个执行并写入 select.count；用在「统计目标人数」时只将真实人数写入 target.count 并执行一次。"));
            if (limit != rules.Limit) change(() => rules.maxTargets = limit);
            const string poolHelp = "用基准角色的 friendly / hostile 标签识别敌方与同阵营本方友方（可选含自身或不含自身），或选当前场景全部实体。投射物接触后距离从接触点计算，其他情况从基准角色计算。";
            var activePool = rules.EffectivePool;
            if (isHitReaction)
            {
                string relative = passive ? "被动持有者"
                    : buff ? "状态施加者"
                    : noRosterReason != null && !noRosterReason.StartsWith("受击图", StringComparison.Ordinal) ? "施法者"
                    : "受击者自身";
                if (!rules.UsesScenePool)
                {
                    EditorGUILayout.LabelField("候选范围", "本次施法目标名单");
                    EditorGUILayout.HelpBox((noRosterReason ?? "受击图没有主动施法目标名单") + "，候选范围需使用当前场景实体。", MessageType.Warning);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("改用当前场景敌方实体")) change(() => rules.SetPool(SkillTargetSelection.CandidatePool.SceneEnemies));
                        if (GUILayout.Button("改用当前场景本方实体（含自身）")) change(() => rules.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf));
                    }
                }
                else
                {
                    var sceneOptions = new[] {
                        SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneEnemies, false, relative),
                        SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf, false, relative),
                        SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf, false, relative),
                        SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAllEntities, false, relative)
                    };
                    int currentSceneIndex = Mathf.Clamp((int)activePool - 1, 0, sceneOptions.Length - 1);
                    int pickedSceneIndex = SkillFieldHelp.Popup("候选范围", currentSceneIndex, sceneOptions, poolHelp);
                    var nextPool = (SkillTargetSelection.CandidatePool)(pickedSceneIndex + 1);
                    if (nextPool != activePool) change(() => rules.SetPool(nextPool));
                }
            }
            else
            {
                var allOptions = new[] {
                    SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.CastRoster, castEntry),
                    SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneEnemies, castEntry),
                    SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf, castEntry),
                    SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf, castEntry),
                    SkillTargetSelection.PoolLabel(SkillTargetSelection.CandidatePool.SceneAllEntities, castEntry)
                };
                int picked = SkillFieldHelp.Popup("候选范围", (int)activePool, allOptions, poolHelp);
                var nextPool = (SkillTargetSelection.CandidatePool)picked;
                if (nextPool != activePool) change(() => rules.SetPool(nextPool));
            }
            DrawRuleList("筛选条件 · 全部满足（AND）", rules.filters, config.FindPropertyRelative("filters"), false, change, isHitReaction, afterProjectileContact);
            DrawRuleList("排序优先级 · 并列时看下一项", rules.priorities, config.FindPropertyRelative("priorities"), true, change, isHitReaction, afterProjectileContact);
        }

        internal static bool CanAddTargetRule(Type type, bool isHitReaction, bool afterProjectileContact) =>
            !isHitReaction || type != typeof(TargetListOrder) &&
            (afterProjectileContact || type != typeof(TargetUnhit) && type != typeof(TargetUnhitDuringCast));

        private static void DrawRuleList<T>(string heading, List<T> list, SerializedProperty property, bool ordered, System.Action<System.Action> change,
            bool isHitReaction = false, bool afterProjectileContact = true, bool passive = false) where T : TargetRule
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(heading, EditorStyles.boldLabel);
                SkillFieldHelp.Button(heading, ordered ? "先比较第一项，仅在相等时比较下一项。全部并列时按战斗实体标识决定。" :
                    "候选者必须通过这里的每个条件。空列表允许全部候选。只有实际接触到的实体才会计入投射物命中记录。");
            }
            for (int i = 0; i < list.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((ordered ? (i + 1) + ". " : "") + (list[i]?.Label ?? "缺失规则类型") +
                        (isHitReaction && list[i] is TargetListOrder ? "（受击图无施法名单）" : ""));
                    if (ordered && i > 0 && GUILayout.Button("上移", GUILayout.Width(42)))
                    {
                        int row = i;
                        change(() => { var item = list[row]; list.RemoveAt(row); list.Insert(row - 1, item); });
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("移除", GUILayout.Width(44)))
                    {
                        int row = i;
                        change(() => list.RemoveAt(row));
                        GUIUtility.ExitGUI();
                    }
                }
                var field = property.GetArrayElementAtIndex(i).Copy();
                var end = field.GetEndProperty();
                if (field.NextVisible(true))
                    while (!SerializedProperty.EqualContents(field, end))
                    {
                        var info = list[i]?.GetType().GetField(field.name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        string label = info?.GetCustomAttribute<InspectorNameAttribute>()?.displayName ?? field.displayName;
                        EditorGUILayout.PropertyField(field, new GUIContent(label, field.tooltip), true);
                        if (!field.NextVisible(false)) break;
                    }
            }
            if (GUILayout.Button(ordered ? "添加排序优先级" : "添加 AND 条件"))
            {
                var menu = new GenericMenu();
                foreach (var type in TypeCache.GetTypesDerivedFrom<T>().Where(t => !t.IsAbstract && t.IsSerializable && t.GetConstructor(Type.EmptyTypes) != null)
                             .OrderBy(t => t.Name, StringComparer.Ordinal))
                {
                    if (!CanAddTargetRule(type, isHitReaction, afterProjectileContact)) continue;
                    var item = (T)Activator.CreateInstance(type);
                    menu.AddItem(new GUIContent(item.Label), false, () => change(() => list.Add(item)));
                }
                menu.ShowAsContext();
            }
        }
    }

    [CustomEditor(typeof(SkillTargetRule))]
    internal sealed class SkillTargetRuleEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var asset = (SkillTargetRule)target;
            serializedObject.Update();
            SkillWorkbench.DrawRuleSettings(asset.settings, serializedObject.FindProperty("settings"), write =>
            {
                Undo.RegisterCompleteObjectUndo(asset, "编辑共用选目标规则");
                write();
                EditorUtility.SetDirty(asset);
                Repaint();
            });
            serializedObject.ApplyModifiedProperties();
        }
    }
}
