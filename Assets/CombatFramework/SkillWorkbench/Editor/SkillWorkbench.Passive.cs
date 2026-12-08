using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [SerializeField] private PassiveSkillGraph passiveGraph;
        private PassiveSkillGraph[] passiveLibrary;
        private bool showPassiveLibrary, showPassiveVariables, showPassiveCondition;
        private static readonly string[] PassiveTemplates = { "空白被动", "暴击减冷却模板", "普攻叠层引爆模板", "濒死锁血护盾模板", "暴击触发派生技能模板" };

        private static bool PassiveFolderReady(GameSkillPaths profile)
        {
            string folder = GameSkillPaths.PathOf(profile?.passiveSkillFolder);
            return GameSkillContentEditor.IsResourcePath(folder) && AssetDatabase.IsValidFolder(folder);
        }

        private void DrawPassiveFolder(GameSkillPaths profile)
        {
            void Bind(DefaultAsset folder)
            {
                Undo.RecordObject(profile, "绑定被动技能目录");
                profile.passiveSkillFolder = folder;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                passiveLibrary = null;
            }
            var folder = (DefaultAsset)EditorGUILayout.ObjectField("被动技能目录", profile.passiveSkillFolder, typeof(DefaultAsset), false);
            if (folder != profile.passiveSkillFolder)
            {
                string path = AssetDatabase.GetAssetPath(folder);
                if (!folder || AssetDatabase.IsValidFolder(path) && GameSkillContentEditor.IsResourcePath(path)) Bind(folder);
                else ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的目录"));
            }
            string content = GameSkillPaths.PathOf(profile.contentFolder);
            if (GameSkillContentEditor.IsResourcePath(content) && AssetDatabase.IsValidFolder(content) &&
                GUILayout.Button("在逻辑资源目录创建并绑定「被动技能」目录"))
                Bind(AssetDatabase.LoadAssetAtPath<DefaultAsset>(EnsureFolder(EnsureFolder(content, "逻辑资源"), "被动技能")));
        }


        private void DrawPassivePage()
        {
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            if (!PassiveFolderReady(GameSkillPaths.Current))
            {
                EditorGUILayout.HelpBox("请绑定 Assets/Resources/ 下的被动技能目录。", MessageType.Info);
                DrawPassiveFolder(GameSkillPaths.Current);
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("被动技能库", EditorStyles.toolbarButton))
                {
                    showPassiveLibrary = !showPassiveLibrary;
                    if (showPassiveLibrary) passiveLibrary = null;
                }
                if (GUILayout.Button("新建被动技能", EditorStyles.toolbarButton))
                {
                    var menu = new GenericMenu();
                    foreach (var name in PassiveTemplates)
                    {
                        if (name != PassiveTemplates[2])
                        {
                            menu.AddItem(new GUIContent(name), false, () => CreatePassiveAsset(name, null));
                            continue;
                        }
                        menu.AddItem(new GUIContent(name + "/稍后绑定叠层状态"), false, () => CreatePassiveAsset(name, null));
                        var states = GameManager.OverTimeEffectData?.overTimeEffects;
                        if (states == null) continue;
                        foreach (var buff in states.Where(b => b.layered && b.maxLayer >= 3))
                            menu.AddItem(new GUIContent(name + "/" + BuffChoiceLabel(buff)), false, () => CreatePassiveAsset(name, null, buff));
                    }
                    menu.ShowAsContext();
                }
                if (passiveGraph)
                {
                    if (GUILayout.Button("复制被动技能", EditorStyles.toolbarButton)) CreatePassiveAsset(passiveGraph.name + "_Copy", passiveGraph);
                    if (GUILayout.Button("重命名", EditorStyles.toolbarButton)) RenamePassive();
                    if (GUILayout.Button("打开节点图", EditorStyles.toolbarButton)) OpenNodeGraphFromWorkbench(passiveGraph);
                    if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveSkillAndLevels(passiveGraph);
                }
                if (GUILayout.Button("新建被动条件配置", EditorStyles.toolbarButton)) CreatePassiveCondition();
                if (passiveGraph && GUILayout.Button("定位被动技能", EditorStyles.toolbarButton)) LocateMotion(passiveGraph);
            }
            if (showPassiveLibrary || !passiveGraph)
            {
                if (DrawRoleSelector(true))
                {
                    filter = SkillFieldHelp.TextField("查找被动技能", filter, "按名称筛选当前角色或未归属分类下的被动技能。清空后显示全部。");
                    if (passiveLibrary == null && !EditorApplication.isUpdating)
                        passiveLibrary = GameSkillPaths.FindPassives("t:PassiveSkillGraph").Select(AssetDatabase.GUIDToAssetPath)
                            .Select(AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>).Where(g => g).OrderBy(g => g.name).ToArray();
                    bool any = false;
                    foreach (var skill in (passiveLibrary ?? Array.Empty<PassiveSkillGraph>()).Where(g =>
                        g.libraryCharacter == (libraryCamp == 2 ? null : selectedLibraryCharacter) &&
                        g.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        any = true;
                        if (GUILayout.Button(new GUIContent(skill.name, AssetDatabase.GetAssetPath(skill)), EditorStyles.miniButton))
                            SelectGraph(skill);
                    }
                    if (!any) EditorGUILayout.HelpBox("当前列表没有匹配的被动技能。", MessageType.Info);
                }
                return;
            }
            if (MasterGraphWindow.IsEditing(passiveGraph))
            {
                if (GUILayout.Button("切回工作台编辑")) MasterGraphWindow.CloseIfEditing(passiveGraph);
                return;
            }
            var root = passiveGraph.RootSet;
            if (root?.Uid != "Node0")
            {
                if (GUILayout.Button("初始化被动技能入口")) Change(() => passiveGraph.RootSet = EmptyRoot());
                return;
            }
            EditorGUILayout.LabelField(passiveGraph.name, EditorStyles.largeLabel);
            using var columns = new EditorGUILayout.HorizontalScope();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Max(250, position.width * .42f))))
            {
                EditorGUILayout.LabelField("被动执行逻辑", EditorStyles.boldLabel);
                if (GUILayout.Toggle(selection == root.Uid, "被动技能入口", EditorStyles.miniButton))
                {
                    if (selection != root.Uid) SelectTimelineNode(root.Uid);
                }
                if (!guiPlayModeLocked && GUILayout.Button("添加逻辑动作")) PassiveActionMenu(root, 0);
                if (GUILayout.Button("前往 Preview 挂载试放")) page = PreviewPage;
                var visited = new HashSet<NodeBase>();
                DrawPassiveChildren(root, 0, visited, new HashSet<NodeBase>());
                var disconnected = FindOrphanNodes(root);
                var orphans = root.Actions.Cast<NodeBase>().Concat(root.Branchs.Where(b => b.Type == BranchType.Action || disconnected.Contains(b)))
                    .Where(x => !visited.Contains(x)).ToArray();
                if (orphans.Length != 0) EditorGUILayout.LabelField("未连接节点", EditorStyles.boldLabel);
                foreach (var orphan in orphans)
                    if (!visited.Contains(orphan)) DrawPassiveNode(orphan, null, 0, 0, visited, new HashSet<NodeBase>());
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string activeUid = ActiveLayoutSelection;
                if (guiPlayModeLocked) EditorGUILayout.HelpBox("Play 中可检查时间轴和节点配置。退出 Play 后可修改技能。", MessageType.Info);
                EditorGUILayout.LabelField("检查器", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(guiPlayModeLocked))
                {
                    if (root.Actions.Find(a => a.Uid == activeUid) is Action action) DrawAction(action, ExecutionSources(root));
                    else if (root.Branchs.Find(b => b.Uid == activeUid) is Branch branch)
                    {
                        if (branch.Type == BranchType.Action) DrawActionBranch(root, branch, ExecutionSources(root));
                        else if (GUILayout.Button("在节点图编辑" + GraphEditorText.Localize(branch.Type.ToString()) + "分支"))
                            OpenNodeGraphFromWorkbench(passiveGraph, branch.Uid);
                    }
                    else DrawPassiveEntry(passiveGraph);
                }
            }
        }

        private void RenamePassive()
        {
            var asset = passiveGraph;
            EditorUtility.FocusProjectWindow();
            LocateMotion(asset);
            var project = focusedWindow;
            EditorApplication.delayCall += () =>
            {
                if (project && project == focusedWindow && Selection.activeObject == asset)
                    project.SendEvent(Event.KeyboardEvent(Application.platform == RuntimePlatform.OSXEditor ? "return" : "f2"));
            };
        }

        private void CreatePassiveAsset(string nameHint, PassiveSkillGraph source, OverTimeEffect stack = null)
        {
            var folder = GameSkillPaths.PathOf(GameSkillPaths.Current.passiveSkillFolder);
            var path = GameSkillContentEditor.SaveAssetPath("保存被动技能", nameHint, "asset", "选择被动技能目录", folder);
            if (string.IsNullOrEmpty(path)) return;
            if (!path.StartsWith(folder + "/", StringComparison.Ordinal)) { ShowNotification(new GUIContent("请选择被动技能目录或子目录")); return; }
            if (source) MasterGraphWindow.CloseIfEditing(source);
            var asset = source ? Instantiate(source) : CreateInstance<PassiveSkillGraph>();
            if (!source)
            {
                asset.libraryCharacter = libraryCamp == 2 ? null : selectedLibraryCharacter;
                ConfigurePassiveTemplate(asset, Array.IndexOf(PassiveTemplates, nameHint), stack);
            }
            AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(path));
            Undo.RegisterCreatedObjectUndo(asset, "创建被动技能");
            SelectGraph(asset);
            passiveLibrary = null;
        }

        internal static void ConfigurePassiveTemplate(PassiveSkillGraph asset, int template, OverTimeEffect stack = null)
        {
            var root = asset.RootSet = EmptyRoot();
            Action Add(string key, NodeBase parent = null)
            {
                var node = AddConfiguredAction(root, key == "CappedHeal" ? "SkillVital" : key, 0, 0, parent);
                if (key == "CappedHeal") node.IntValues[0] = 1;
                ConfigurePassiveAction(asset, node);
                return node;
            }
            if (template == 1 || template == 4)
            {
                var crit = AddCondition(root, "VariableCompare");
                var flag = root.Variables.Find(v => crit.inputPort[0].uid.Contains(v.Uid + "#0"));
                flag.Type = VariableType.DynamicVariable;
                flag.VariableUid = "passive.isCrit";
                crit.IntValues[0] = (int)VariableCompareHandler.logics.Greater;
                if (template == 1) Add("ModifySkillCooldown").cooldownModify.scope = SkillCooldownModifySettings.Scope.AllCoolingSkills;
                else Add("TriggerDerivedSkill");
            }
            if (template == 2)
            {
                AddCondition(root, "TriggerSkill");
                int buffId = stack == null ? -1 : GameManager.OverTimeEffectData.GetId(stack.uid);
                void StackAction(OverTimeEffectAction.actions operation, NodeBase parent = null)
                {
                    var action = Add("OverTimeEffect", parent);
                    BindEntityRole(root, action, 1, EntityType.Target);
                    action.IntValues[0] = (int)operation;
                    root.Variables.Single(v => action.inputPort[2].uid.Contains(v.Uid + "#0")).Constant = buffId;
                }
                StackAction(OverTimeEffectAction.actions.Add_Effect);
                var branch = AddExecutionBranch(root, root, 0);
                var layers = AddHandler(root, branch, "OverTimeEffect");
                BindEntityRole(root, layers, 0, EntityType.Target);
                layers.StringValues[0] = stack?.uid ?? "";
                layers.IntValues[0] = (int)OverTimeEffectHandler.logics.Layer_Greater_Than;
                layers.IntValues[1] = 2;
                StackAction(OverTimeEffectAction.actions.Remove_Effect, branch);
                Add("FormulaImpact", branch);
            }
            if (template == 3)
            {
                asset.entry.stagePerspective = PassiveStagePerspective.VictimSelf;
                asset.entry.stageTiming = HitReactionSubTiming.LethalHit;
                asset.entry.stageId = asset.entry.ReferenceDamageFlow?.stages.FirstOrDefault(s => s.kind == SkillDamageFlow.Kind.ApplyHealth)?.id ?? "";
                asset.entry.maxTriggersPerBattle = 1;
                Add("CappedHeal");
                Add("SkillVital");
            }
        }

        internal static string PassiveRole(string key) => key switch {
            "Dealer" => "被动持有者（自己）", "Target" => "本次事件目标", _ => GraphEditorText.Localize(key)
        };

        internal static string PassiveTargetLabel(PassiveTriggerEntrySettings e) => e.eventType switch {
            PassiveTriggerEvent.OnCombatStage when e.stagePerspective == PassiveStagePerspective.VictimSelf => "打击凶手",
            PassiveTriggerEvent.OnCombatStage when e.stagePerspective is PassiveStagePerspective.VictimOtherAlly or PassiveStagePerspective.VictimAnyAlly =>
                e.allyVictimTargetMode == PassiveTargetBindingMode.Attacker ? "打击凶手" : "受伤队友",
            PassiveTriggerEvent.OnCombatStage => "本次受击目标",
            PassiveTriggerEvent.OnSkillCast when e.castScope == PassiveActorScopeFlags.Self || e.otherCastTargetMode == PassiveTargetBindingMode.CastPrimaryTarget => "施法主目标",
            PassiveTriggerEvent.OnSkillCast => e.castScope.HasFlag(PassiveActorScopeFlags.Self) ? "自己出招的主目标 / 他人出招时的出招者" : "本次出招者",
            PassiveTriggerEvent.OnBattleEnter or PassiveTriggerEvent.OnPeriodicTimer => "最近敌方",
            PassiveTriggerEvent.OnAttributeChanged => e.attributeScope == PassiveActorScopeFlags.Self ? "属性变化来源" :
                e.attributeScope.HasFlag(PassiveActorScopeFlags.Self) ? "自身属性变化来源 / 属性变化的角色" : "属性变化的角色",
            PassiveTriggerEvent.OnBuffChanged => "状态变化的角色", PassiveTriggerEvent.OnUnitTagChanged => "标签变化的角色",
            PassiveTriggerEvent.OnDeathOrKill => e.deathScope is PassiveDeathScope.SelfLethalOrDeath or PassiveDeathScope.AllyDeath &&
                e.deathTargetMode == PassiveTargetBindingMode.Attacker ? "击杀凶手" : "阵亡单位",
            _ => "事件传入实体"
        };

        private static EntityType PassiveSubject(PassiveTriggerEntrySettings e) => e.eventType switch {
            PassiveTriggerEvent.OnCombatStage when e.stagePerspective is PassiveStagePerspective.VictimOtherAlly or PassiveStagePerspective.VictimAnyAlly
                && e.allyVictimTargetMode != PassiveTargetBindingMode.Attacker => EntityType.Target,
            PassiveTriggerEvent.OnAttributeChanged when e.attributeScope == PassiveActorScopeFlags.Ally => EntityType.Target,
            PassiveTriggerEvent.OnBuffChanged when e.buffScope == PassiveActorScopeFlags.Ally => EntityType.Target,
            PassiveTriggerEvent.OnUnitTagChanged when e.tagScope == PassiveActorScopeFlags.Ally => EntityType.Target,
            _ => EntityType.Dealer
        };

        internal static void LockPassiveImpact(Action action)
        {
            if (action.ClassName is not ("FormulaImpact" or "SkillImpact")) return;
            Fill(action.IntValues, 0, 0);
            action.IntValues[0] = (int)SkillPlayback.Style.Direct;
        }

        internal static bool PassiveDirectField(CustomNode node, NodeInterfaceElement field) =>
            node.ClassName is "FormulaImpact" or "SkillImpact" && (field.Uid == "style" || field.VisibleBind == "!style#0");

        internal static void InitializePassiveInputs(PassiveSkillGraph graph, CustomNode node)
        {
            ConfigureInputs(graph.RootSet, node, node is Action ? 1 : 0);
            if (node is Action action) ConfigurePassiveAction(graph, action);
            else ConfigurePassiveHandler(graph, (Handler)node);
        }

        internal static void ConfigurePassiveHandler(PassiveSkillGraph graph, Handler handler)
        {
            SetReactionHandlerDefault(handler);
            var fields = handler.CustomInterface.Elements.Where(f => f.Type == NodeInterfaceElementType.Input_Entity).ToArray();
            foreach (var field in fields)
            {
                bool selected = PassiveSelectionAvailable(graph, handler);
                var role = fields.Length == 1 ? (selected ? EntityType.SelectedTarget : PassiveSubject(graph.entry)) :
                    field.Index == 0 ? EntityType.Dealer : selected ? EntityType.SelectedTarget : EntityType.Target;
                BindEntityRole(graph.RootSet, handler, field.Index, role);
            }
        }

        internal static void ConfigurePassiveAction(PassiveSkillGraph graph, Action action)
        {
            var root = graph.RootSet;
            bool selected = ReactionInput(root, action).subject == EntityType.SelectedTarget;
            var other = selected ? EntityType.SelectedTarget : EntityType.Target;
            var subject = selected ? other : PassiveSubject(graph.entry);
            foreach (var f in action.CustomInterface.Elements.Where(f => f.Type == NodeInterfaceElementType.Input_Entity))
            {
                var role = action.ClassName switch {
                    "FormulaImpact" or "SkillImpact" or "TriggerDerivedSkill" => f.Index == 0 ? EntityType.Dealer : other,
                    "SampleAreaPoints" => f.Index == 0 ? subject : other,
                    "Event" when f.Uid == "entityArg" => other,
                    _ => subject
                };
                BindEntityRole(root, action, f.Index + 1, role);
            }
            LockPassiveImpact(action);
            action.passiveSnapshotMode = PassiveSkillGraph.DefaultActionSnapshotMode(graph.entry, action.ClassName);
            if (action.ClassName is "SelectTarget" or "CountTargets") action.selectionRules = SkillTargetSelection.CreateForHitReaction(false);
            if (action.ClassName == "FormulaImpact")
            {
                action.calculation ??= new SkillCalculation { mode = SkillCalculation.Mode.SharedFlow, flow = GameSkillPaths.Current?.defaultDamageFlow };
                int levelPort = action.inputPort.FindLastIndex(p => p.Type == "CustomVariable");
                if (levelPort >= 0 && BoundVariableOnPort(root, action, levelPort) is VariableClass level)
                {
                    level.Type = VariableType.DynamicVariable;
                    level.VariableUid = "skill.level";
                    level.Constant = 1f;
                }
            }
            if (action.ClassName is "AttributeChange" or "TempAttributeChange") action.StringValues[0] = DefaultReactionAttribute();
            if (action.ClassName == "TempAttributeChange") action.FloatValues[0] = 1;
            if (action.ClassName == "SkillVital" && action.IntValues[0] == 0) action.FloatValues[0] = 3;
            int amountPort = action.ClassName == "SkillImpact" ? 3 : action.ClassName == "SkillVital" ? 2 : -1;
            if (amountPort >= 0 && BoundVariableOnPort(root, action, amountPort) is VariableClass amount && amount.Constant == 0)
                amount.Constant = action.ClassName == "SkillImpact" ? 10f : 20f;
        }

        private void PassiveActionMenu(NodeBase parent, int port)
        {
            var menu = new GenericMenu();
            AddBranchChoice(menu, parent, port);
            AddActionChoices(menu, (key, stage) => Change(() =>
                selection = AddWorkspaceAction(graph.RootSet, key, stage, 0, parent is Root ? null : parent, port).Uid), parent: parent);
            menu.ShowAsContext();
        }

        private void DrawPassiveChildren(NodeBase parent, int port, HashSet<NodeBase> visited, HashSet<NodeBase> path)
        {
            if (parent.outputPort.Count <= port) return;
            var links = parent.outputPort[port].uid.ToArray();
            for (int i = 0; i < links.Length; i++)
            {
                string id = links[i].Split('#')[0];
                var node = (NodeBase)graph.RootSet.Actions.Find(a => a.Uid == id) ?? graph.RootSet.Branchs.Find(b => b.Uid == id);
                if (node != null) DrawPassiveNode(node, parent, port, i, visited, path);
            }
        }

        private void DrawPassiveNode(NodeBase node, NodeBase parent, int port, int index, HashSet<NodeBase> visited, HashSet<NodeBase> path)
        {
            bool firstVisit = visited.Add(node);
            var action = node as Action;
            string label = (firstVisit ? "" : "[共用] ") + (action == null ? "条件分支" : PassiveSummary(action));
            bool isSelected = selection == node.Uid;
            bool layoutSelected = ActiveLayoutSelection == node.Uid;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Toggle(isSelected, label + " · " + node.Uid, EditorStyles.miniButton) != isSelected)
                    SelectTimelineNode(node.Uid);
                if (CanShowNodeMoveButtons && layoutSelected && parent != null)
                {
                    var links = parent.outputPort[port].uid;
                    void Swap(int j) { if (CanShowNodeMoveButtons) Change(() => (links[index], links[j]) = (links[j], links[index])); }
                    if (index > 0 && GUILayout.Button("↑", GUILayout.Width(25))) Swap(index - 1);
                    if (index + 1 < links.Count && GUILayout.Button("↓", GUILayout.Width(25))) Swap(index + 1);
                }
            }
            if (node is Branch dataBranch && dataBranch.Type != BranchType.Action || !firstVisit || !path.Add(node)) return;
            for (int p = 0; p < node.outputPort.Count; p++)
            {
                bool reachable = node is Branch b ? p == 0 || b.inputPort[0].uid.Count > 0 : IsHitSource(action, graph);
                if (!reachable && node.outputPort[p].uid.Count == 0) continue;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(node is Branch ? p == 0 ? "成立时" : "否则" :
                        action.ClassName == "SelectTarget" ? "找到目标时 / 每个选中目标" :
                        action.ClassName == "CountTargets" ? "统计完成后（写入 target.count，执行一次）" :
                        action.ClassName == "SampleAreaPoints" ? "每个采样位置（写入 sample.index / count / distance）" :
                        HitEventName(action), EditorStyles.miniBoldLabel);
                    DrawPassiveChildren(node, p, visited, path);
                    if (!guiPlayModeLocked && reachable && GUILayout.Button("添加子动作")) PassiveActionMenu(node, p);
                }
            }
            path.Remove(node);
        }

        private string PassiveSummary(Action action)
        {
            var root = graph.RootSet;
            var inputs = action.inputPort.SelectMany(p => p.uid).ToHashSet();
            var roles = root.Entities.Where(e => inputs.Contains(e.Uid + "#0")).Select(e => e.Type == EntityType.Target ?
                PassiveTargetLabel(passiveGraph.entry) :
                e.Type == EntityType.SelectedTarget && e.selectedListIndex > 0 ? $"已选名单 · 第 {e.selectedListIndex} 个人" :
                PassiveRole(e.Type.ToString()));
            var values = root.Variables.Where(v => inputs.Contains(v.Uid + "#0")).Select(v => v.Type == VariableType.DynamicVariable ? v.VariableUid : v.Constant.ToString("0.##"));
            string detail = action.ClassName switch {
                "SelectTarget" => action.EffectiveSelection != null ? (action.EffectiveSelection.unlimitedTargets ? "不限人数" : $"最多 {action.EffectiveSelection.Limit} 人") : null,
                "CountTargets" => action.EffectiveSelection != null ? (action.EffectiveSelection.unlimitedTargets ? "不限人数 → target.count" : $"上限 {action.EffectiveSelection.Limit} 人 → target.count") : null,
                "SampleAreaPoints" => (action.areaPointSample ?? new AreaPointSampleSettings()).SummaryLabel(SampleAreaPointsAction.PreviewConstantCount(action)),
                "OverTimeEffect" => BoundBuffId(action) is VariableClass buffId && buffId.Type == VariableType.Constant
                    ? GameManager.OverTimeEffectData?.overTimeEffects.Find(b => b.uid == GameManager.OverTimeEffectData.GetStringKey((int)buffId.Constant))?.name ?? "待绑定状态" : null,
                "SetUnitTag" => GameplayTagEditor.Label(action.StringValues.FirstOrDefault()),
                "TriggerDerivedSkill" => SkillPassiveField.Resolve(action.derivedSkill?.skillBinding)?.name ?? "待绑定派生技能",
                "ModifySkillCooldown" => SkillPassiveField.Resolve(action.cooldownModify?.targetSkill)?.name ?? action.cooldownModify?.cooldownTag,
                _ => action.StringValues.FirstOrDefault(v => !string.IsNullOrEmpty(v))
            };
            return string.Join(" · ", new[] { ActionName(action), string.Join(" → ", roles), detail, string.Join(" / ", values),
                UsesPassiveSnapshotActive(action) && action.passiveSnapshotMode == PassiveSnapshotMode.SourceSnapshotOrLive &&
                PassiveSkillGraph.EventCanCarrySourceSnapshot(passiveGraph.entry.eventType) ? "沿用源快照" : null,
                action.WaitTime > 0 ? $"延迟 {action.WaitTime:0.###} 秒" : null }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }
}
