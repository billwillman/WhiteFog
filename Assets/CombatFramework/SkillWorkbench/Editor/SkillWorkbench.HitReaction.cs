using System;
using System.Collections.Generic;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [SerializeField] private HitReactionGraph reactionGraph;
        [SerializeField] private GraphObject ordinaryGraph;
        private HitReactionGraph[] reactionLibrary;
        private bool showReactionLibrary = true, showReactionCondition, showReactionInputs;
        private static HashSet<GraphObject> nativeDamageGraphs;
        private const string CastYieldHelp = "当前未勾选『进入受击时打断当前施法』：若受击者正在播放主动技能出招动作，受击图中的全身骨骼动画将自动让位跳过（闪白、特效、音效、程序化骨骼微倾与逻辑节点仍正常执行）。";
        private static readonly string[] ReactionTemplates = { "空白受击图", "轻受击模板", "重受击模板", "受击反击模板" };

        internal static bool ReactionOnly(string key) => key is "HitKnockback" or "HitBoneTilt" or "HitLag" or "InterruptHitReaction";
        internal static string ReactionActionLabel(string key) => key switch {
            "HitKnockback" => "受击方向微移", "HitBoneTilt" => "程序化骨骼微倾", "HitLag" => "受击顿帧卡肉",
            "InterruptHitReaction" => "打断当前受击", "TriggerHitReaction" => "添加受击反馈（触发受击图）", _ => null
        };

        private static bool IsNativeDamageGraph(GraphObject asset)
        {
            if (!asset || asset.GetType() != typeof(GraphObject)) return false;
            nativeDamageGraphs ??= new HashSet<GraphObject>(
                AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<GraphObject>).Where(g => g && g.RootSet?.Actions != null)
                .SelectMany(g => g.RootSet.Actions).Select(a => a.calculation?.nativeGraph).Where(g => g));
            return nativeDamageGraphs.Contains(asset);
        }

        internal static bool CanAddReactionFeedback(GraphObject asset, NodeBase parent)
        {
            if (asset is HitReactionGraph or PassiveSkillGraph) return false;
            if (parent is Root || parent is Branch) return IsNativeDamageGraph(asset);
            if (!(parent is Action action)) return false;
            if (action.ClassName == "FormulaImpact" && action.calculation?.EffectiveMode != SkillCalculation.Mode.SharedFlow) return false;
            return (action.ClassName is "Projectile" or "BoneHitbox" or "OriginalSkillVisual" or "FormulaImpact" or "RedirectProjectile")
                && IsHitSource(action, asset) && HitActionPrerequisite(action, asset) == null;
        }

        private Action AddWorkspaceAction(Root root, string key, int stage, float time, NodeBase after = null, int output = 0)
        {
            bool heal = graph is PassiveSkillGraph && key == "CappedHeal";
            var action = AddConfiguredAction(root, heal ? "SkillVital" : key, stage, time, after, output, graph is HitReactionGraph);
            if (heal) action.IntValues[0] = 1;
            if (graph is PassiveSkillGraph passive) ConfigurePassiveAction(passive, action);
            else if (!(graph is HitReactionGraph) && !HasCastTargetRoster(graph) && action.ClassName is "SelectTarget" or "CountTargets")
                action.selectionRules = SkillTargetSelection.CreateForHitReaction(AfterProjectileContact(root, action));
            if (after != null) ApplyDefaultSampledPointBinding(root, action, after);
            TryAutoBakeSocket(graph, action);
            return action;
        }

        // Branches forward the incoming event. Selection, contact and wall events supply
        // fresh roles to their own children, even when nested under an older wall event.
        private static (EntityType subject, bool wall) ReactionInput(Root root, NodeBase owner)
        {
            var origins = ExecutionSources(root)[owner.Uid + (owner is Branch ? "#1" : "#0")]
                .SelectMany(parent => ExecutionOrigins(root, parent)).OfType<Action>().ToArray();
            if (origins.Any(a => a.ClassName == "SelectTarget" || a.ClassName == "SampleAreaPoints" && SkillPresentationTargets.UsesRule(a)))
                return (EntityType.SelectedTarget, false);
            if (origins.Any(a => a.ClassName != "HitKnockback" && a.ClassName != "SampleAreaPoints" && a.ClassName != "CountTargets" && !a.ProducesStatusRemovalResult && IsHitSource(a, null)))
                return (EntityType.Target, false);
            return (EntityType.Dealer, origins.Any(a => a.ClassName == "HitKnockback"));
        }

        internal static bool AfterProjectileContact(Root root, NodeBase owner)
        {
            var sources = ExecutionSources(root);
            var pending = new Stack<NodeBase>(sources[owner.Uid + "#0"]);
            var seen = new HashSet<NodeBase>();
            while (pending.Count > 0)
            {
                var parent = pending.Pop();
                if (!seen.Add(parent)) continue;
                if (parent is Action a && (SkillProjectile.IsLaunch(a) || SkillProjectile.IsImpactLaunch(a) ||
                    a.ClassName == "RedirectProjectile")) return true;
                if (parent is Branch || parent is Action { ClassName: "SelectTarget" or "CountTargets" or "SampleAreaPoints" })
                    foreach (var node in sources[parent.Uid + (parent is Branch ? "#1" : "#0")]) pending.Push(node);
            }
            return false;
        }

        private static void ConfigureReactionAction(Root root, Action action, string key, int stage)
        {
            var (subject, wall) = ReactionInput(root, action);
            var other = subject == EntityType.SelectedTarget ? subject : EntityType.Target;
            foreach (var field in action.CustomInterface.Elements)
            {
                if (field.Type != NodeInterfaceElementType.Input_Entity) continue;
                var port = action.inputPort[field.Index + 1];
                var entity = root.Entities.Find(e => port.uid.Contains(e.Uid + "#0"));
                if (entity == null) continue;
                entity.Type = action.ClassName switch {
                    "FormulaImpact" or "SkillImpact" when wall => field.Index == 0 ? EntityType.Target : EntityType.Dealer,
                    "FormulaImpact" or "SkillImpact" or "Teleport" or "Projectile" => field.Index == 0 ? EntityType.Dealer : other,
                    "OriginalSkillVisual" => field.Index == 0 ? EntityType.Dealer : SkillProjectile.IsLaunch(action) ? other : subject,
                    "SampleAreaPoints" => field.Index == 0 ? subject : other,
                    "Event" when field.Uid == "entityArg" => other,
                    "RedirectProjectile" => subject == EntityType.SelectedTarget ? subject : EntityType.NextCastTarget,
                    _ => subject
                };
            }
            switch (key)
            {
                case "SelectTarget":
                case "CountTargets":
                    action.selectionRules = SkillTargetSelection.CreateForHitReaction(AfterProjectileContact(root, action));
                    break;
                case "OriginalSkillVisual":
                    action.visualEffect = new OriginalSkillGraph.EffectCue { followBone = stage != 6 };
                    break;
                case "Animation":
                    action.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip };
                    break;
                case "TempAttributeChange":
                    action.FloatValues[0] = 1f;
                    goto case "AttributeChange";
                case "AttributeChange":
                    action.StringValues[0] = DefaultReactionAttribute();
                    break;
                case "SkillImpact":
                case "SkillVital":
                    bool shield = key == "SkillVital";
                    var input = action.inputPort[shield ? 2 : 3];
                    root.Variables.Find(v => input.uid.Contains(v.Uid + "#0")).Constant = shield ? 20f : 10f;
                    if (shield) action.FloatValues[0] = 3f;
                    break;
            }
        }

        private static string DefaultReactionAttribute()
        {
            var db = GameManager.AttributeData;
            return db?.IndexOfAttributes("chp") >= 0 ? "chp" :
                db?.AttributeList.FirstOrDefault(a => !a.stringValue && !string.IsNullOrEmpty(a.uid))?.uid ?? "";
        }

        private static bool IsWallDescendant(Root root, NodeBase child)
        {
            if (!root.Actions.Any(a => a.ClassName == "HitKnockback" && a.knockback?.enableWallCheck == true)) return false;
            var sources = ExecutionSources(root);
            var pending = new Stack<NodeBase>();
            var seen = new HashSet<NodeBase>();
            pending.Push(child);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!seen.Add(node)) continue;
                foreach (var parent in sources[node.Uid + (node is Branch ? "#1" : "#0")])
                {
                    if (parent is Action wall && wall.ClassName == "HitKnockback" && wall.knockback?.enableWallCheck == true) return true;
                    pending.Push(parent);
                }
            }
            return false;
        }

        private void DrawHitReactionPage()
        {
            var profile = GameSkillPaths.Current;
            bool ready = ReactionFolderReady(profile);
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            if (!ready)
            {
                EditorGUILayout.HelpBox("请在总配置绑定 Assets/Resources/ 下的受击目录。受击图库读取该目录及其子目录。", MessageType.Info);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying)) DrawReactionFolder(profile);
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (ready && GUILayout.Button("受击图库", EditorStyles.toolbarButton)) showReactionLibrary = !showReactionLibrary;
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                {
                    if (ready && GUILayout.Button("新建受击图", EditorStyles.toolbarButton)) ReactionTemplateMenu(SelectGraph);
                    if (ready && reactionGraph && GUILayout.Button("复制受击图", EditorStyles.toolbarButton))
                        CreateReactionAsset(-1, reactionGraph);
                    if (reactionGraph && GUILayout.Button("重命名", EditorStyles.toolbarButton))
                    {
                        var asset = reactionGraph;
                        EditorUtility.FocusProjectWindow();
                        LocateMotion(asset);
                        var project = focusedWindow;
                        EditorApplication.delayCall += () =>
                        {
                            if (project && project == focusedWindow && Selection.activeObject == asset)
                                project.SendEvent(Event.KeyboardEvent(Application.platform == RuntimePlatform.OSXEditor ? "return" : "f2"));
                        };
                    }
                    if (reactionGraph && GUILayout.Button("打开节点图", EditorStyles.toolbarButton)) OpenNodeGraphFromWorkbench(reactionGraph);
                    if (reactionGraph && GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveSkillAndLevels(reactionGraph);
                    if (GUILayout.Button("新建受击条件配置", EditorStyles.toolbarButton)) CreateReactionCondition(reactionGraph);
                }
                if (reactionGraph && GUILayout.Button("定位受击图", EditorStyles.toolbarButton)) LocateMotion(reactionGraph);
            }
            bool sidebar = ready && showReactionLibrary && position.width >= 980f;
            using var columns = new EditorGUILayout.HorizontalScope();
            using (new EditorGUILayout.VerticalScope(sidebar ? GUILayout.Width(185f) : GUILayout.ExpandWidth(true)))
            {
                if (ready && (showReactionLibrary || !reactionGraph)) DrawReactionLibrary();
                if (!sidebar) DrawReactionWorkspace(position.width);
            }
            if (sidebar)
                using (new EditorGUILayout.VerticalScope()) DrawReactionWorkspace(position.width - 195f);
        }

        private void DrawReactionLibrary()
        {
            reactionLibrary ??= GameSkillPaths.FindHitReactions("t:HitReactionGraph").Select(AssetDatabase.GUIDToAssetPath)
                    .Select(AssetDatabase.LoadAssetAtPath<HitReactionGraph>).OrderBy(g => g.name).ToArray();
            foreach (var item in reactionLibrary)
                if (GUILayout.Toggle(item == reactionGraph, item.name, EditorStyles.miniButton) && item != reactionGraph)
                    SelectGraph(item);
            if (reactionLibrary.Length == 0) EditorGUILayout.HelpBox("目录内暂无受击图，可从模板新建。", MessageType.Info);
        }

        private void DrawReactionWorkspace(float width)
        {
            if (!reactionGraph) return;
            EditorGUILayout.LabelField(reactionGraph.name, EditorStyles.largeLabel);
            if (MasterGraphWindow.IsEditing(reactionGraph))
            {
                if (GUILayout.Button("切回工作台编辑")) MasterGraphWindow.CloseIfEditing(reactionGraph);
                return;
            }
            if (reactionGraph.RootSet?.Uid != "Node0")
            {
                if (GUILayout.Button("初始化受击入口")) Change(() => reactionGraph.RootSet = EmptyRoot());
                return;
            }
            DrawSkillWorkspace(reactionGraph.RootSet, width);
            DrawReactionTrialPanel(reactionGraph);
        }

        private static bool ReactionFolderReady(GameSkillPaths profile)
        {
            string folder = GameSkillPaths.PathOf(profile?.hitReactionFolder);
            return GameSkillContentEditor.IsResourcePath(folder) && AssetDatabase.IsValidFolder(folder);
        }

        private void DrawReactionFolder(GameSkillPaths profile)
        {
            void Bind(DefaultAsset folder)
            {
                Undo.RecordObject(profile, "绑定受击目录");
                profile.hitReactionFolder = folder;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                reactionLibrary = null;
            }
            var folder = (DefaultAsset)EditorGUILayout.ObjectField("受击目录", profile.hitReactionFolder, typeof(DefaultAsset), false);
            if (folder != profile.hitReactionFolder)
            {
                string path = AssetDatabase.GetAssetPath(folder);
                if (!folder || AssetDatabase.IsValidFolder(path) && GameSkillContentEditor.IsResourcePath(path)) Bind(folder);
                else ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的目录"));
            }
            string content = GameSkillPaths.PathOf(profile.contentFolder);
            if (GameSkillContentEditor.IsResourcePath(content) && AssetDatabase.IsValidFolder(content) &&
                GUILayout.Button("在逻辑资源目录创建并绑定「受击」目录"))
                Bind(AssetDatabase.LoadAssetAtPath<DefaultAsset>(EnsureFolder(EnsureFolder(content, "逻辑资源"), "受击")));
        }

        private void ReactionTemplateMenu(System.Action<HitReactionGraph> created)
        {
            var menu = new GenericMenu();
            for (int i = 0; i < ReactionTemplates.Length; i++)
            {
                int template = i;
                menu.AddItem(new GUIContent(ReactionTemplates[i]), false, () =>
                {
                    var asset = CreateReactionAsset(template, null);
                    if (asset) created(asset);
                });
            }
            menu.ShowAsContext();
        }

        private HitReactionGraph CreateReactionAsset(int template, HitReactionGraph source)
        {
            string folder = GameSkillPaths.PathOf(GameSkillPaths.Current?.hitReactionFolder);
            if (!ReactionFolderReady(GameSkillPaths.Current)) return null;
            string path = GameSkillContentEditor.SaveAssetPath(source ? "复制受击图" : "新建受击图",
                source ? source.name + "_Copy" : ReactionTemplates[template], "asset", "选择受击图库中的保存位置", folder);
            if (string.IsNullOrEmpty(path)) return null;
            if (!string.IsNullOrEmpty(folder) && !path.StartsWith(folder + "/", StringComparison.Ordinal))
            { ShowNotification(new GUIContent("请选择已绑定的受击目录或子目录")); return null; }
            if (source) MasterGraphWindow.CloseIfEditing(source);
            var asset = source ? Instantiate(source) : CreateInstance<HitReactionGraph>();
            if (!source)
            {
                asset.RootSet = EmptyRoot();
                Action Add(string key) => AddConfiguredAction(asset.RootSet, key, 0, 0, isHitReaction: true);
                if (template == 1) { Add("Flash"); Add("HitBoneTilt"); Add("HitKnockback").knockback.maxDistance = .25f; }
                if (template == 2)
                {
                    Add("Animation");
                    Add("HitLag");
                    SetWallCheck(asset.RootSet, Add("HitKnockback"), true);
                    asset.entry.interruptCastOnEnter = true;
                    asset.entry.priority = 1;
                }
                if (template == 3)
                {
                    var counter = Add("Projectile");
                    AddConfiguredAction(asset.RootSet, "FormulaImpact", 0, 0, counter, isHitReaction: true);
                }
            }
            asset.RefreshAutoDuration();
            AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(path));
            Undo.RegisterCreatedObjectUndo(asset, "创建受击图");
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            reactionLibrary = null;
            if (template == 3) ShowNotification(new GUIContent("请为反击投射物绑定配置，并核对命中结算的流程与等级表"));
            if (source) SelectGraph(asset);
            return asset;
        }

        private void CreateReactionCondition(HitReactionGraph owner)
        {
            string folder = GameSkillPaths.PathOf(GameSkillPaths.Current?.hitReactionFolder);
            if (!ReactionFolderReady(GameSkillPaths.Current))
                folder = EnsureFolder(EnsureFolder("Assets/Resources", "逻辑资源"), "Common");
            string path = GameSkillContentEditor.SaveAssetPath("新建受击条件配置", "受击条件", "asset", "选择条件配置位置", folder);
            if (string.IsNullOrEmpty(path)) return;
            if (!path.StartsWith(folder + "/", StringComparison.Ordinal) &&
                !path.StartsWith("Assets/Resources/逻辑资源/Common/", StringComparison.Ordinal))
            {
                ShowNotification(new GUIContent("请选择受击图库或共享逻辑资源 Common 目录"));
                return;
            }
            var asset = CreateInstance<HitReactionConditionAsset>();
            AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(path));
            Undo.RegisterCreatedObjectUndo(asset, "创建受击条件");
            EditorUtility.SetDirty(asset);
            if (owner) Change(() => owner.entry.conditionAsset = asset);
            showReactionCondition = true;
            LocateMotion(asset);
        }

        private void DrawReactionEntry(HitReactionGraph asset)
        {
            var e = asset.entry;
            EditorGUILayout.LabelField("受击入口", EditorStyles.boldLabel);
            showReactionInputs = EditorGUILayout.Foldout(showReactionInputs, "本次受击传入参数", true);
            if (showReactionInputs) EditorGUILayout.HelpBox(
                "VictimId / Dealer　受击者自己　　AttackerId / Target　打击者\nAttackerSnapshot　攻击发起时的属性快照\nTriggeredStage　实际触发环节　　HitPoint / HitDirection　命中位置与水平退向\nhit.damage / shield / raw　实际扣血、吸收与当前环节伤害\nhit.critical / index / chainDepth　暴击、命中段与派生深度", MessageType.None);
            var policy = (HitReactionReentryPolicy)SkillFieldHelp.Popup("受击重入策略", (int)e.reentryPolicy,
                new[] { "按优先级覆盖", "播放期间忽略新受击", "叠加并存（纯表现层）" }, "决定受击者已有受击表现时如何处理新通知。");
            if (policy != e.reentryPolicy) Change(() => e.reentryPolicy = policy);
            const string intervalHelp = "仅当连续触发相同优先级的受击时判断最小触发间隔；更高优先级受击无视间隔立即打断切入";
            if (policy == HitReactionReentryPolicy.ByPriority)
            {
                int priority = SkillFieldHelp.DelayedIntField("优先级", e.priority, "较高数值优先切入。");
                if (priority != e.priority) Change(() => e.priority = priority);
                Edit("同级最小触发间隔（秒）", e.minTriggerInterval, x => e.minTriggerInterval = x, intervalHelp);
                EditorGUILayout.LabelField(intervalHelp, EditorStyles.wordWrappedMiniLabel);
            }
            else if (e.priority != 0 || e.minTriggerInterval != new HitReactionEntrySettings().minTriggerInterval)
                EditorGUILayout.LabelField($"已存优先级 {e.priority}、同级间隔 {e.minTriggerInterval:0.###} 秒，切回按优先级覆盖时生效。");
            bool interrupt = SkillFieldHelp.Toggle("进入受击时打断当前施法", e.interruptCastOnEnter, "停止受击者尚未释放的主动技能。已离手的投射物继续执行。");
            if (interrupt != e.interruptCastOnEnter) Change(() => e.interruptCastOnEnter = interrupt);
            if (!interrupt) EditorGUILayout.HelpBox(CastYieldHelp, MessageType.Info);
            var tags = GameplayTagData.Shared;
            var saved = tags?.Find(e.scopedReactionTag) ?? tags?.FromStorage(e.scopedReactionTag) ??
                tags?.Definitions.FirstOrDefault(t => t.Name == e.scopedReactionTag);
            var definitions = tags?.Definitions.OrderBy(t => t.Name).ToList() ?? new List<GameplayTagInfo>();
            var labels = new List<string> { "无（清空）" };
            labels.AddRange(definitions.Select(t => t.Name));
            int selected = 0;
            if (saved != null) selected = definitions.IndexOf(saved) + 1;
            else if (!string.IsNullOrEmpty(e.scopedReactionTag))
            {
                selected = labels.Count;
                labels.Add("缺失：" + e.scopedReactionTag);
            }
            int picked = SkillFieldHelp.Popup("受击期间标签", selected, labels.ToArray(),
                "进入时添加，最后一个持有此标签的受击实例结束时释放。");
            if (picked != selected) Change(() => e.scopedReactionTag = picked == 0 ? "" : definitions[picked - 1].Guid);
            if (saved == null && !string.IsNullOrEmpty(e.scopedReactionTag))
                EditorGUILayout.HelpBox("当前标签库中缺少已保存标签：" + e.scopedReactionTag, MessageType.Warning);
            var condition = (HitReactionConditionAsset)SkillFieldHelp.ObjectField("通用受击条件", e.conditionAsset,
                typeof(HitReactionConditionAsset), false, "所有引用此资产的受击图共用这些前置条件。");
            if (condition != e.conditionAsset)
            {
                if (!condition || GameSkillContentEditor.IsResourcePath(AssetDatabase.GetAssetPath(condition))) Change(() => e.conditionAsset = condition);
                else ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的受击条件"));
            }
            if (e.conditionAsset)
            {
                if (GUILayout.Button("定位受击条件配置")) LocateMotion(e.conditionAsset);
                showReactionCondition = EditorGUILayout.Foldout(showReactionCondition, "编辑共享受击条件", true);
                if (showReactionCondition) DrawHitReactionConditionAsset(e.conditionAsset);
            }
            bool manual = SkillFieldHelp.Toggle("手动指定受击总时长", e.overrideDuration, "关闭时按主时间轴及计入时长的撞墙后动作估算。");
            if (manual != e.overrideDuration) Change(() => e.overrideDuration = manual);
            if (manual) Edit("手动总时长（秒）", e.manualDuration, x => e.manualDuration = x, "此时间覆盖自动估算。");
            else
            {
                if (!Mathf.Approximately(e.manualDuration, new HitReactionEntrySettings().manualDuration))
                    EditorGUILayout.LabelField($"已存手动总时长 {e.manualDuration:0.###} 秒，切回手动指定时生效。", EditorStyles.wordWrappedMiniLabel);
                float total = asset.ComputeAutoDuration(includeWallBranches: true), main = asset.ComputeAutoDuration(false);
                using (new SkillFieldHelp.Row("自动总时长", "黄色时间轴参考线标记预计结束时点。受击动画按运行时实际片段或状态时长顺延。"))
                    EditorGUILayout.LabelField("自动总时长", $"{total:0.###} 秒" + (total > main ? $"（主线 {main:0.###}，撞墙延长 {total-main:0.###}）" : ""));
            }
            var root = asset.RootSet;
            showConditions = EditorGUILayout.Foldout(showConditions, "内联入口条件", true);
            if (showConditions) DrawEntryConditions(root, root.Triggers.Where(t => root.inputPort[0].uid.Contains(t.Uid + "#0")).ToList());
        }
    }
}
