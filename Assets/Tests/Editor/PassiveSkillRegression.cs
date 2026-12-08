using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Timing = SoftKitty.HitReactionSubTiming;
using EventType = SoftKitty.PassiveTriggerEvent;
using Notice = SoftKitty.PassiveSkillRunner.PassiveTriggeredNotice;
using Mode = SoftKitty.SkillCooldownModifySettings.Mode;

namespace SoftKitty.Tests
{
    // Keep the historical entry points and their assertion counts in the original suites.
    public static class HitReactionRegression
    {
        public static void RunFromCommandLine() => WhiteFog.Tests.HitReactionRegression.Run();
    }

    public static class AllSkillsAsyncRegression
    {
        public static void RunFromCommandLine() => WhiteFog.Tests.AllSkillsAsyncRegression.Run();
    }

    internal sealed class PassiveRegressionCondition : PassiveConditionAssetBase
    {
        public bool accept;
        public PassiveTriggerContext last;
        public override bool Evaluate(in PassiveTriggerContext context, Entity owner, Entity target)
        {
            last = context;
            return accept;
        }
    }

    [InitializeOnLoad]
    public static partial class PassiveSkillRegression
    {
        private const string Key = "SoftKitty.Tests.Passive.";
        private const string ContactReactionKey = "passive_contact";
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly string[] Allowed = { "ModifySkillCooldown", "TriggerDerivedSkill", "OverTimeEffect", "SkillVital",
            "AttributeChange", "TempAttributeChange", "SetUnitTag", "FormulaImpact", "SkillImpact", "SelectTarget", "CountTargets", "SampleAreaPoints", "Event" };
        private static readonly string[] Forbidden = { "Animation", "OriginalSkillVisual", "PlaySound", "Flash", "SkillSignal",
            "Projectile", "RedirectProjectile", "BoneHitbox", "Instantiate", "Destroy", "Transform", "Teleport", "SendMessage",
            "CustomData", "HitKnockback", "HitBoneTilt", "HitLag", "InterruptHitReaction", "TriggerHitReaction" };
        private static readonly List<Notice> notices = new();
        private static readonly Stack<IEnumerator> checks = new();
        private static int assertions, lastFrame;
        private static Scene battle;
        private static string template, failure;
        private static double deadline;
        private static GraphObject source, derived;
        private static HitReactionGraph feedback;
        private static SkillDamageFlow flow;
        private static EntityComponent hero, enemy, ally;

        static PassiveSkillRegression() => EditorApplication.playModeStateChanged += ModeChanged;

        public static void RunFromCommandLine() => RunSuite(false);

        internal static void RunSuite(bool variables)
        {
            var project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            if (!Application.isBatchMode || !new[] { "PassiveFullGate", "PassiveFixGate" }.Any(name =>
                string.Equals(project, Path.GetFullPath(Path.Combine(Path.GetTempPath(), name)), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("请通过 Tests/Run-PassiveSkillRegression.ps1 在隔离镜像中运行。");
            try
            {
                var folder = "__PassiveTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);
                SessionState.SetBool(Key + "variables", variables);
                if (variables)
                {
                    VariableEditorChecks();
                    StartRuntimeChecks();
                }
                else EditorChecks();
            }
            catch (Exception error) { Finish(error.ToString()); }
        }

        private static void StartRuntimeChecks()
        {
            try
            {
                if (VariableSuite) CreateVariableFixtures();
                else CreateFixtures();
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/Battle.unity"), "保存测试场景");
                EditorSceneManager.playModeStartScene = Load<SceneAsset>("Battle.unity");
                SessionState.SetInt(Key + "assertions", assertions);
                SessionState.SetBool(Key + "active", true);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error.ToString()); }
        }

        private static void ModeChanged(PlayModeStateChange mode)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (mode == PlayModeStateChange.EnteredPlayMode)
            {
                assertions = SessionState.GetInt(Key + "assertions", 0);
                deadline = EditorApplication.timeSinceStartup + 120;
                lastFrame = -1;
                Application.logMessageReceived += CaptureError;
                PassiveSkillRunner.OnPassiveTriggered += notices.Add;
                checks.Push(VariableSuite ? VariableRuntimeChecks() : RuntimeChecks());
                EditorApplication.update += Tick;
            }
            if (mode == PlayModeStateChange.ExitingPlayMode && checks.Count > 0)
            {
                EditorApplication.update -= Tick;
                Application.logMessageReceived -= CaptureError;
                PassiveSkillRunner.OnPassiveTriggered -= notices.Add;
                while (checks.Count > 0) (checks.Pop() as IDisposable)?.Dispose();
            }
            if (mode == PlayModeStateChange.EnteredEditMode)
                Finish(SessionState.GetString(Key + "result", "意外退出 Play"));
        }

        private static void CaptureError(string message, string stack, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert) failure ??= message + "\n" + stack;
        }

        private static void Tick()
        {
            try
            {
                if (failure != null) throw new InvalidOperationException(failure);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("被动运行时验证超时");
                if (lastFrame == Time.frameCount) return;
                lastFrame = Time.frameCount;
                while (checks.Count > 0)
                {
                    var routine = checks.Peek();
                    if (!routine.MoveNext()) { checks.Pop(); continue; }
                    if (routine.Current is IEnumerator next) { checks.Push(next); continue; }
                    return;
                }
                if (failure != null) throw new InvalidOperationException(failure);
            }
            catch (Exception error) { failure = error.ToString(); }
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= CaptureError;
            PassiveSkillRunner.OnPassiveTriggered -= notices.Add;
            while (checks.Count > 0) (checks.Pop() as IDisposable)?.Dispose();
            SessionState.SetInt(Key + "assertions", assertions);
            SessionState.SetString(Key + "result", failure ?? "");
            EditorApplication.ExitPlaymode();
        }

        private static void Finish(string error)
        {
            int count = Math.Max(assertions, SessionState.GetInt(Key + "assertions", 0));
            EditorSceneManager.playModeStartScene = null;
            if (VariableSuite) RemoveVariableFixtures();
            try
            {
                if (Folder.StartsWith("Assets/Resources/__PassiveTest", StringComparison.Ordinal) &&
                    AssetDatabase.IsValidFolder(Folder) && !AssetDatabase.DeleteAsset(Folder))
                    throw new IOException("未能清理被动测试资产目录：" + Folder);
            }
            catch (Exception cleanup) { error += "\n" + cleanup; }
            SessionState.EraseBool(Key + "active");
            string suite = VariableSuite ? "BUFF_DYNAMIC_VARIABLES_REGRESSION" : "PASSIVE_REGRESSION";
            SessionState.EraseBool(Key + "variables");
            if (string.IsNullOrEmpty(error)) Debug.Log($"{suite} PASS assertions={count} leakedRefCounts=0");
            else Debug.LogError(suite + " FAIL " + error);
            EditorApplication.Exit(string.IsNullOrEmpty(error) ? 0 : 1);
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            assertions++;
        }

        private static T Read<T>(object owner, string name) => (T)owner.GetType().GetField(name, Fields).GetValue(owner);
        private static T Load<T>(string file) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + file);
        private static T New<T>(string name = null) where T : ScriptableObject
        {
            var obj = ScriptableObject.CreateInstance<T>();
            obj.name = name ?? typeof(T).Name;
            if (obj is GraphObject graph) graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            return obj;
        }

        private static T Save<T>(T obj, string name) where T : ScriptableObject
        {
            AssetDatabase.CreateAsset(obj, Folder + "/" + name + ".asset");
            return obj;
        }

        private static Action Add(GraphObject graph, string key, NodeBase parent = null)
        {
            var node = SkillWorkbench.AddConfiguredAction(graph.RootSet, key, 0, 0, parent, isHitReaction: graph is HitReactionGraph);
            if (graph is PassiveSkillGraph passive) SkillWorkbench.ConfigurePassiveAction(passive, node);
            return node;
        }

        private static VariableClass Value(GraphObject graph, CustomNode node, int port) =>
            graph.RootSet.Variables.Single(v => node.inputPort[port].uid.Contains(v.Uid + "#0"));

        private static void EditorChecks()
        {
            Check(new[] { SkillWorkbench.SkillPage, SkillWorkbench.PassivePage, SkillWorkbench.HitReactionPage,
                SkillWorkbench.BuffPage, SkillWorkbench.FormulaPage, SkillWorkbench.PreviewPage, SkillWorkbench.AttributePage,
                SkillWorkbench.RolePage, SkillWorkbench.TagPage }.SequenceEqual(Enumerable.Range(0, 9)), "工作台页签顺序");
            var active = Save(New<GraphObject>(), "Original");
            var reaction = Save(New<HitReactionGraph>(), "Reaction");
            var passive = Save(New<PassiveSkillGraph>(), "Editing");
            var compile = typeof(LocalBattleSkillExport).GetMethod("Compile", BindingFlags.Static | BindingFlags.NonPublic);
            var packageType = typeof(LocalBattleSkillExport).GetNestedType("Package", BindingFlags.NonPublic);
            var package = Activator.CreateInstance(packageType, true);
            compile.Invoke(null, new[] { package, active });
            string activePayload = JsonUtility.ToJson(package);
            bool rejectedPassive = false;
            try { compile.Invoke(null, new[] { package, passive }); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { rejectedPassive = true; }
            Check(rejectedPassive && activePayload == JsonUtility.ToJson(package), "H5 排除被动图且保留主动技能包");
            SkillWorkbench.Open(active);
            SkillWorkbench.Open(reaction);
            Check(GraphAssetOpener.OnOpenGraphAsset(passive.GetInstanceID(), 0), "被动资产双击");
            var workbench = EditorWindow.GetWindow<SkillWorkbench>();
            Check(Read<int>(workbench, "page") == 1 && Read<string>(workbench, "selection") == passive.RootSet.Uid &&
                Read<GraphObject>(workbench, "ordinaryGraph") == active && Read<HitReactionGraph>(workbench, "reactionGraph") == reaction, "双击保留其他图缓存");
            var menu = new GenericMenu();
            var offered = new List<string>();
            typeof(SkillWorkbench).GetMethod("AddActionChoices", Fields).Invoke(workbench, new object[] {
                menu, (System.Action<string,int>)((key, _) => offered.Add(key)), false, passive.RootSet });
            foreach (var item in (IEnumerable)typeof(GenericMenu).GetProperty("menuItems", Fields).GetValue(menu))
                ((GenericMenu.MenuFunction)item.GetType().GetField("func", Fields).GetValue(item))();
            Check(offered.Count == Allowed.Length + 1 && offered.Contains("CappedHeal") && Allowed.All(offered.Contains), "工作台被动菜单完整白名单");
            foreach (var key in Allowed.Concat(Forbidden)) Check(PassiveSkillGraph.IsAllowedActionClass(key) == Allowed.Contains(key), key + " 动作白名单");
            foreach (var g in new GraphObject[] { active, reaction, passive })
            {
                MasterGraphWindow.OpenWindow(g);
                if (g == passive) Check(g.ActionClassNames.OrderBy(k => k).SequenceEqual(Allowed.OrderBy(k => k)), "节点图白名单");
                else
                {
                    var expected = Directory.GetFiles("Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action", "*Action.cs")
                        .Select(f => Path.GetFileName(f).Replace("Action.cs", "")).Where(k => k != "ModifySkillCooldown" && k != "TriggerDerivedSkill" &&
                        (g == reaction ? k != "TriggerHitReaction" : !SkillWorkbench.ReactionOnly(k))).ToHashSet();
                    Check(expected.SetEquals(g.ActionClassNames), "旧图完整动作菜单 " + g.name);
                }
                var handlers = Directory.GetFiles("Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Handler", "*Handler_interface.txt")
                    .Select(f => Path.GetFileName(f).Replace("Handler_interface.txt", "")).Where(k =>
                        g == passive || k is not ("PassiveConditionAsset" or "TriggerSkill" or "CheckUnitTag")).ToHashSet();
                Check(handlers.SetEquals(g.HandlerClassNames), g.name + " 完整条件菜单");
                MasterGraphWindow.CloseIfEditing(g);
            }
            foreach (bool rescue in new[] { false, true })
            {
                passive.entry.stagePerspective = rescue ? PassiveStagePerspective.VictimOtherAlly : PassiveStagePerspective.AttackerSelf;
                foreach (var key in Allowed)
                {
                    var a = Add(passive, key);
                    foreach (var field in a.CustomInterface.Elements.Where(f => f.Type == NodeInterfaceElementType.Input_Entity))
                    {
                        var role = passive.RootSet.Entities.Single(e => a.inputPort[field.Index + 1].uid.Contains(e.Uid + "#0")).Type;
                        var expected = key is "FormulaImpact" or "SkillImpact" or "TriggerDerivedSkill" ?
                            (field.Index == 0 ? EntityType.Dealer : EntityType.Target) :
                            (rescue || key == "Event" && field.Uid == "entityArg" || key == "SampleAreaPoints" && field.Uid == "aimEntity" ? EntityType.Target : EntityType.Dealer);
                        Check(role == expected, key + " 默认实体 " + field.Uid);
                    }
                    if (key is "SelectTarget" or "CountTargets") Check(a.selectionRules.sceneEnemies && a.selectionRules.filters.Single() is TargetAlive &&
                        a.selectionRules.priorities.Single() is TargetNearest, "被动选目标默认值");
                    if (key is "FormulaImpact" or "SkillImpact") Check(a.IntValues[0] == (int)SkillPlayback.Style.Direct, "被动结算方式");
                    if (key == "TriggerDerivedSkill") Check(Value(passive, a, 3).VariableUid == "skill.level", "派生技能等级输入");
                }
                var test = SkillWorkbench.AddCondition(passive.RootSet, "AttributeValue");
                SkillWorkbench.ConfigurePassiveHandler(passive, test);
                Check(passive.RootSet.Entities.Single(e => test.inputPort[0].uid.Contains(e.Uid + "#0")).Type ==
                    (rescue ? EntityType.Target : EntityType.Dealer), "被动条件默认角色");
            }
            var select = passive.RootSet.Actions.First(a => a.ClassName == "SelectTarget");
            var child = Add(passive, "ModifySkillCooldown", select);
            SkillWorkbench.TargetSourceText(passive, child, SkillWorkbench.ExecutionSources(passive.RootSet), EntityType.SelectedTarget, out bool downstream);
            SkillWorkbench.TargetSourceText(passive, select, SkillWorkbench.ExecutionSources(passive.RootSet), EntityType.SelectedTarget, out bool upstream);
            Check(downstream && !upstream && !SkillWorkbench.CanAddTargetRule(typeof(TargetListOrder), true, false) &&
                !SkillWorkbench.CanAddTargetRule(typeof(TargetUnhit), true, false), "上游选择与被动候选范围");
            MasterGraphWindow.OpenWindow(passive);
            var window = EditorWindow.GetWindow<MasterGraphWindow>();
            var view = Read<MasterGraphView>(window, "graphView");
            var entity = (EntityNode)view.NodeDic[passive.RootSet.Entities[0].Uid];
            Check(!entity.Q<DropdownField>("Type").choices.Contains(nameof(EntityType.NextCastTarget)), "节点图排除下一投射物目标");
            var outputEntity = passive.RootSet.Entities.Single(e => child.inputPort[1].uid.Contains(e.Uid + "#0"));
            Check(((EntityNode)view.NodeDic[outputEntity.Uid]).Q<DropdownField>("Type").choices.Contains(nameof(EntityType.SelectedTarget)),
                "节点图下游实体可选上游选出的目标");
            var invalidRule = New<SkillTargetRule>();
            invalidRule.settings = new SkillTargetSelection();
            Check(!SkillWorkbench.PassiveRuleAllowed(invalidRule), "共用规则禁止施法名单");
            invalidRule.settings = SkillTargetSelection.CreateForHitReaction(false);
            Check(SkillWorkbench.PassiveRuleAllowed(invalidRule), "共用规则允许场景目标");
            invalidRule.settings.filters.Add(new TargetUnhit());
            Check(!SkillWorkbench.PassiveRuleAllowed(invalidRule), "共用规则禁止投射物过滤");
            var typeMenu = ((ActionNode)view.NodeDic[child.Uid]).Q<DropdownField>("Type");
            Check(Allowed.ToHashSet().SetEquals(typeMenu.choices), "节点卡片实际动作菜单");
            typeMenu.value = "FormulaImpact";
            Check(child.ClassName == "FormulaImpact" && child.IntValues[0] == (int)SkillPlayback.Style.Direct &&
                passive.RootSet.Entities.Any(e => e.Type == EntityType.SelectedTarget && child.inputPort[2].uid.Contains(e.Uid + "#0")),
                "节点图切换动作时保留下游目标并锁定直接结算");
            MasterGraphWindow.CloseIfEditing(passive);
            workbench.Close();
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(passive));
            BindingChecks(active);
        }

        private static void BindingChecks(GraphObject active)
        {
            AssetDatabase.CreateFolder(Folder, "Before");
            var old = Folder + "/Before/Active.asset";
            Check(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(active), old) == "", "准备目录移动用例");
            var mounted = Save(New<PassiveSkillGraph>(), "Before/Mounted");
            mounted.entry.eventType = EventType.OnBuffChanged;
            mounted.entry.buffTiming = PassiveBuffChangeTiming.Removed;
            EditorUtility.SetDirty(mounted);
            AssetDatabase.SaveAssetIfDirty(mounted);
            var mountedPath = AssetDatabase.GetAssetPath(mounted);
            File.WriteAllLines(mountedPath, File.ReadAllLines(mountedPath).Where(line => !line.Contains("buffRemoveReasons:")));
            AssetDatabase.ImportAsset(mountedPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            mounted = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(mountedPath);
            Check(mounted && mounted.entry.buffRemoveReasons == PassiveBuffRemoveReasonFlags.All, "旧被动资产缺少 buffRemoveReasons 字段时默认全选兼容");
            var holder = New<PassiveSkillBindingFixture>();
            holder.equipped = new[] { SkillPassiveField.Bind<SkillPassiveBinding>(mounted) };
            Save(holder, "Equipment");
            var g = New<PassiveSkillGraph>();
            var action = Add(g, "TriggerDerivedSkill");
            action.derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(active);
            var handler = SkillWorkbench.AddCondition(g.RootSet, "TriggerSkill");
            handler.skillFilter.skills = new[] { action.derivedSkill.skillBinding.Copy() };
            Save(g, "Referrer");
            var condition = New<PassiveConditionAsset>();
            condition.filterSourceSkills = true;
            condition.allowedSkills = new[] { action.derivedSkill.skillBinding.Copy() };
            Save(condition, "Condition");
            var moved = Folder + "/After/Active.asset";
            Check(AssetDatabase.MoveAsset(Folder + "/Before", Folder + "/After") == "", "移动整个技能目录");
            double until = EditorApplication.timeSinceStartup + 15;
            EditorApplication.update += VerifyMove;
            void VerifyMove()
            {
                try
                {
                    bool synced = action.derivedSkill.skillBinding.path == moved && handler.skillFilter.skills[0].path == moved &&
                        condition.allowedSkills[0].path == moved && holder.equipped[0].path == Folder + "/After/Mounted.asset";
                    if (!synced && EditorApplication.timeSinceStartup < until) return;
                    EditorApplication.update -= VerifyMove;
                    Check(synced, "目录移动后自动同步未打开的动作、条件与被动挂载引用");
                    Check(File.ReadAllText(AssetDatabase.GetAssetPath(holder)).Contains("After/Mounted.asset"), "被动绑定新路径已经写回磁盘");
                    CheckReplacement(g, condition, action, moved);
                    StartRuntimeChecks();
                }
                catch (Exception ex) { EditorApplication.update -= VerifyMove; Finish(ex.ToString()); }
            }
        }

        private static void CheckReplacement(PassiveSkillGraph g, PassiveConditionAsset condition, SoftKitty.Action action, string moved)
        {
            AssetDatabase.DeleteAsset(moved);
            var substitute = Save(New<GraphObject>(), "Substitute");
            Check(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(substitute), moved) == "" &&
                AssetDatabase.AssetPathToGUID(moved) != action.derivedSkill.skillBinding.guid, "同名替代资产拥有独立 GUID");
            bool rejected = false;
            try { SkillPassiveField.CheckBuild(); } catch (UnityEditor.Build.BuildFailedException ex) { rejected = ex.Message.Contains("Referrer.asset"); }
            Check(rejected && !SkillPassiveField.Resolve(action.derivedSkill.skillBinding), "拒绝相同路径替身");
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(g));
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(condition));
        }

        private static SkillFormula Formula(string name, float value, string variable = null)
        {
            var f = New<SkillFormula>(name);
            var v = new VariableClass(f.RootSet) { Type = variable == null ? VariableType.Constant : VariableType.DynamicVariable,
                VariableUid = variable ?? "", Constant = value };
            f.RootSet.Variables.Add(v);
            f.outputUid = v.Uid;
            return Save(f, name);
        }

        private static void CreateFixtures()
        {
            flow = New<SkillDamageFlow>();
            SkillDamageFlow.Stage Stage(string id, SkillDamageFlow.Kind kind, SkillFormula formula = null) =>
                new SkillDamageFlow.Stage { id = id, label = id, kind = kind, formula = formula };
            var baseAmount = Formula("Base", 4);
            var crit = Stage("customCritical", SkillDamageFlow.Kind.ModifyDamage, baseAmount);
            crit.markCritical = true; crit.conditionChance = Formula("CritChance", 1);
            flow.stages.Add(Stage("base", SkillDamageFlow.Kind.BaseDamage, baseAmount));
            flow.stages.Add(Stage("accuracy", SkillDamageFlow.Kind.HitChance, Formula("Accuracy", 1, "accuracy")));
            flow.stages.Add(crit);
            flow.stages.Add(Stage("shield", SkillDamageFlow.Kind.Shield));
            flow.stages.Add(Stage("life", SkillDamageFlow.Kind.ApplyHealth));
            Save(flow, "Flow");
            source = New<GraphObject>();
            Add(source, "FormulaImpact").calculation.flow = flow;
            source.useLocalCastRule = true;
            source.localCastRule = new SkillTargetSelection();
            Save(source, "Source");
            derived = New<GraphObject>();
            derived.useLocalCastRule = true;
            derived.localCastRule = new SkillTargetSelection();
            var snap = New<SkillProjectileSnap>();
            snap.settings = new SkillProjectile { speed = 10, hitBoxSize = Vector3.one * .3f, hitTagMode = SkillProjectile.TagMatch.Unrestricted };
            Save(snap, "Shot");
            var launch = Add(derived, "Projectile"); launch.projectileSnap = snap;
            var impact = Add(derived, "FormulaImpact", launch);
            impact.calculation.flow = flow;
            var reaction = Load<HitReactionGraph>("Reaction.asset");
            reaction.entry.overrideDuration = true;
            reaction.entry.manualDuration = .35f;
            var signal = Add(reaction, "Event");
            signal.StringValues[0] = "passive-regression-contact";
            EditorUtility.SetDirty(reaction);
            var contact = Add(derived, "TriggerHitReaction", launch);
            contact.hitReactionKey = ContactReactionKey;
            contact.hitReactionMode = HitReactionTriggerMode.Contact;
            AssetDatabase.CreateFolder(Folder, "Roles");
            var reactionRole = New<SkillLibraryCharacter>();
            reactionRole.hitReactionSlots = new[] { new HitReactionSlot {
                key = ContactReactionKey, binding = SkillHitReactionField.FromGraph(reaction)
            } };
            AssetDatabase.CreateAsset(reactionRole, Folder + "/Roles/ReactionRole.asset");
            Save(derived, "Derived");
            CreateDerivedFixtures(snap);
            var preview = New<PassiveSkillGraph>();
            preview.entry.eventType = EventType.OnBattleEnter;
            Save(preview, "Preview");
            AssetDatabase.SaveAssets();
        }

        private static void CreateDerivedFixtures(SkillProjectileSnap shot)
        {
            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Joint", typeof(Transform), "m_LocalPosition.y"),
                AnimationCurve.Linear(0, 0, 5, 1));
            AssetDatabase.CreateAsset(clip, Folder + "/Cast.anim");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Cast.controller");
            var machine = controller.layers[0].stateMachine;
            foreach (string name in new[] { "Idle", "Active", "Derived" }) machine.AddState(name).motion = clip;

            var baked = New<GraphObject>();
            var motion = Add(baked, "Animation");
            motion.motion = new SkillMotion { state = "Derived", transitionSeconds = 0 };
            SkillSocketBake Bake(params Vector3[] positions) => new SkillSocketBake { enabled = true, tracks = new[] {
                new SkillSocketBake.Track { sourceUid = motion.Uid, layer = "Base Layer", statePath = motion.motion.StatePath,
                    useStateClock = true, useMotionClock = true, duration = 1, samples = positions.Select(p =>
                        new SkillSocketBake.Sample { position = p, rotation = Quaternion.identity, size = Vector3.one * .25f }).ToArray() }
            } };
            var projectile = Add(baked, "Projectile");
            projectile.projectileSnap = shot;
            projectile.WaitTime = .16f;
            projectile.socketBake = Bake(Vector3.up);
            ChangeHealth(baked, projectile, 3);
            var window = Add(baked, "BoneHitbox");
            window.WaitTime = .08f;
            window.boneHitbox = new SkillBoneHitbox { seconds = .8f };
            window.socketBake = Bake(new Vector3(-3, 1, 2), new Vector3(3, 1, 2));
            ChangeHealth(baked, window, 7);
            Save(baked, "Baked");

            var exact = New<GraphObject>();
            exact.useLocalCastRule = true;
            exact.localCastRule = SkillTargetSelection.CreateForHitReaction();
            ChangeHealth(exact, null, 3);
            Save(exact, "Exact");
            var rescue = New<GraphObject>();
            rescue.useLocalCastRule = true;
            rescue.localCastRule = SkillTargetSelection.CreateForHitReaction();
            var heal = Add(rescue, "SkillVital");
            SkillWorkbench.BindEntityRole(rescue.RootSet, heal, 1, EntityType.Target);
            heal.IntValues[0] = 1;
            Value(rescue, heal, 2).Constant = 7;
            Save(rescue, "Rescue");
        }

        private static void ChangeHealth(GraphObject graph, NodeBase parent, float damage)
        {
            var change = Add(graph, "AttributeChange", parent);
            SkillWorkbench.BindEntityRole(graph.RootSet, change, 1, EntityType.Target);
            change.StringValues[0] = "chp";
            change.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
            Value(graph, change, 2).Constant = damage;
        }

        private static IEnumerator Wait(Func<bool> done, string label, float timeout = 4)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (!done())
            {
                if (Time.realtimeSinceStartup >= end) throw new TimeoutException(label);
                yield return null;
            }
        }

        private static IEnumerator Seconds(float seconds)
        {
            float end = Time.time + seconds;
            yield return Wait(() => Time.time >= end, "等待计时器");
        }

        private static EntityComponent Actor(string side, float z)
        {
            var obj = new GameObject(side + " " + z);
            obj.SetActive(false);
            SceneManager.MoveGameObjectToScene(obj, battle);
            var actor = obj.AddComponent<EntityComponent>();
            actor.uid = template;
            var body = obj.AddComponent<BoxCollider>();
            body.center = Vector3.up * .85f;
            body.size = new Vector3(.6f, 1.7f, .6f);
            obj.AddComponent<DamageReciever>();
            obj.SetActive(true);
            actor.SetPosition(Vector3.forward * z, false);
            actor.mData.Tags.Clear();
            actor.mData.Tags.Add(side);
            actor.mData.SetAttributeValue("chp", actor.mData.GetAttributeFloat("hp"));
            Physics.SyncTransforms();
            return actor;
        }

        private static PassiveSkillGraph Listener(EventType type, System.Action<PassiveTriggerEntrySettings> configure = null)
        {
            var graph = New<PassiveSkillGraph>(type.ToString());
            graph.entry.eventType = type;
            configure?.Invoke(graph.entry);
            return graph;
        }

        private static ulong Equip(EntityComponent actor, PassiveSkillGraph passive, int level = 1)
        {
            var slot = PassiveSkillRunner.Equip(actor.mData.RuntimeId, passive, level);
            Check(slot != 0, passive.name + " 装备失败");
            return slot;
        }

        private static int Count(ulong id) => notices.Count(n => n.SlotId == id);
        private static void Clear()
        {
            foreach (var actor in new[] { hero, enemy, ally }) if (actor) PassiveSkillRunner.ClearEquipped(actor.mData.RuntimeId);
            notices.Clear();
        }

        private static CombatDamage Cast(GraphObject graph, EntityComponent caster, EntityComponent target, float chance = 1)
        {
            var obj = new GameObject("Test cast " + graph.name);
            var damage = obj.AddComponent<CombatDamage>();
            damage.enabled = false;
            damage.PhysicsDetection = false;
            damage.mGraph = graph;
            damage.Init();
            damage.SetDynamicValue("accuracy", chance);
            Check(damage.TryCastSkill(caster.mData, target.mData), "施放 " + graph.name);
            return damage;
        }

        private static IEnumerator RuntimeChecks()
        {
            battle = SceneManager.GetActiveScene();
            SkillPreviewResources.EnsureInitialized();
            yield return Wait(() => !SkillPreviewResources.IsLoading, "初始化资源");
            var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                .First(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("chp") != null && e.GetAttributeFloat("hp") >= 10);
            template = seed.uid;
            using var roles = WhiteFog.Tests.HitReactionRegression.UseFixtureRoles(Folder + "/Roles", template);
            seed.MultipleInstances = true;
            hero = Actor("friendly", 0); enemy = Actor("hostile", 2); ally = Actor("friendly", -5);
            source = Load<GraphObject>("Source.asset");
            derived = Load<GraphObject>("Derived.asset");
            feedback = Load<HitReactionGraph>("Reaction.asset");
            flow = Load<SkillDamageFlow>("Flow.asset");
            yield return Listeners();
            Clear();
            Conditions();
            Clear();
            yield return Gates();
            Clear();
            StackTemplate();
            Clear();
            CooldownActions();
            Clear();
            yield return DeathAndDerived();
            Clear();
            yield return SameSlotAndLatch();
            Clear();
            yield return DerivedTargets();
            Clear();
            yield return BakedDerivedLifetime();
            Clear();
            yield return WhiteBoxSnapshots();
            Clear();
            yield return PreviewAndLifetime();
        }

        private static IEnumerator Listeners()
        {
            foreach (var pair in new[] { (hero, PassiveActorScopeFlags.Self), (ally, PassiveActorScopeFlags.Ally), (enemy, PassiveActorScopeFlags.Enemy) })
            {
                var g = Listener(EventType.OnSkillCast, e => e.castScope = pair.Item2);
                ulong id = Equip(hero, g);
                foreach (var actor in new[] { hero, ally, enemy })
                    CombatPassiveEventBus.NotifySkillCast(actor.mData, enemy.mData, source, 1);
                Check(Count(id) == 1 && notices.Last().TargetRuntimeId == (pair.Item1 == hero ? enemy : pair.Item1).mData.RuntimeId, "出招范围 " + pair.Item2);
                Clear();
            }
            ulong immediate = Equip(hero, Listener(EventType.OnBattleEnter));
            ulong delayed = Equip(hero, Listener(EventType.OnBattleEnter, e => e.battleEnterDelay = .15f));
            ulong periodic = Equip(hero, Listener(EventType.OnPeriodicTimer, e => e.periodicInterval = .12f));
            Check(Count(immediate) == 1 && Count(delayed) == 0 && Count(periodic) == 0, "登场和计时起点");
            yield return Wait(() => Count(delayed) == 1 && Count(periodic) >= 2, "周期计时或延迟登场");
            Check(Count(immediate) == 1 && notices.Last(n => n.SlotId == delayed).TargetRuntimeId == enemy.mData.RuntimeId, "最近敌方");
            Clear();
            var capture = New<PassiveRegressionCondition>(); capture.accept = true;
            var custom = Listener(EventType.OnCustomEvent, e => { e.customEventUid = "signal"; e.conditionAsset = capture; });
            ulong customId = Equip(hero, custom);
            void Signal(EntityComponent from) => from.mData.OnEntityEvent("signal", 12, enemy.mData, true);
            Signal(ally); Signal(enemy);
            Check(Count(customId) == 0, "自定义事件不跨阵营或默认广播");
            Signal(hero);
            custom.entry.acceptSameCampBroadcast = true;
            Signal(ally); Signal(enemy);
            Check(Count(customId) == 2 && capture.last.Value == 12 && capture.last.BoolFlag &&
                capture.last.CounterpartRuntimeId == enemy.mData.RuntimeId, "自定义事件参数及同阵营广播");
            Clear();
            var hp = hero.mData.GetAttributeData("chp");
            float start = hp.floatValue;
            ulong decrease = Equip(hero, Listener(EventType.OnAttributeChanged));
            ulong increase = Equip(hero, Listener(EventType.OnAttributeChanged, e => e.changeDirection = PassiveValueChangeDirection.Increase));
            hp.SetValue(start - 1, enemy.mData); hp.SetValue(start, ally.mData);
            Check(Count(decrease) == 1 && Count(increase) == 1 && notices.Last().TargetRuntimeId == ally.mData.RuntimeId, "属性变化方向与来源");
            Clear();
            var buff = GameManager.OverTimeEffectData.overTimeEffects.First(b => !string.IsNullOrEmpty(b.uid));
            var buffSlots = new Dictionary<PassiveBuffChangeTiming, ulong>();
            foreach (PassiveBuffChangeTiming timing in Enum.GetValues(typeof(PassiveBuffChangeTiming)))
                buffSlots[timing] = Equip(hero, Listener(EventType.OnBuffChanged, e => { e.buffUid = buff.uid; e.buffTiming = timing; }));
            bool layered = buff.layered, canDispel = buff.canBeDispelled, permanent = buff.permanent;
            int maxLayers = buff.maxLayer;
            float oldDuration = buff.duration;
            var oldStacking = buff.stackingMode;
            try
            {
                buff.layered = true;
                buff.maxLayer = 2;
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.RemoveOverTimeEffect(buff.uid);
                Check(Count(buffSlots[PassiveBuffChangeTiming.AddedOrRefreshed]) == 2 &&
                    Count(buffSlots[PassiveBuffChangeTiming.LayerChanged]) == 1 && Count(buffSlots[PassiveBuffChangeTiming.Removed]) == 1,
                    "实际施加、叠层、移除 Buff 的次数");

                Clear();
                buff.canBeDispelled = true;
                buff.permanent = false;
                buff.duration = 2f;
                buff.stackingMode = BuffStackingMode.SharedCounter;
                var removeProbe = New<PassiveRegressionCondition>(); removeProbe.accept = true;
                var layerProbe = New<PassiveRegressionCondition>(); layerProbe.accept = true;
                ulong layerListener = Equip(hero, Listener(EventType.OnBuffChanged, e =>
                { e.buffUid = buff.uid; e.buffTiming = PassiveBuffChangeTiming.LayerChanged; e.conditionAsset = layerProbe; }));
                ulong allRemoved = Equip(hero, Listener(EventType.OnBuffChanged, e =>
                { e.buffUid = buff.uid; e.buffTiming = PassiveBuffChangeTiming.Removed; e.conditionAsset = removeProbe; }));
                ulong expiredOnly = Equip(hero, Listener(EventType.OnBuffChanged, e =>
                { e.buffUid = buff.uid; e.buffTiming = PassiveBuffChangeTiming.Removed; e.buffRemoveReasons = PassiveBuffRemoveReasonFlags.Expired; }));
                ulong nonNatural = Equip(hero, Listener(EventType.OnBuffChanged, e =>
                {
                    e.buffUid = buff.uid;
                    e.buffTiming = PassiveBuffChangeTiming.Removed;
                    e.buffRemoveReasons = PassiveBuffRemoveReasonFlags.Dispelled | PassiveBuffRemoveReasonFlags.Cleared;
                }));
                var clearedVarCheck = Listener(EventType.OnBuffChanged, e =>
                { e.buffUid = buff.uid; e.buffTiming = PassiveBuffChangeTiming.Removed; e.buffRemoveReasons = PassiveBuffRemoveReasonFlags.Cleared; });
                var stacksCond = SkillWorkbench.AddCondition(clearedVarCheck.RootSet, "VariableCompare");
                Value(clearedVarCheck, stacksCond, 0).Type = VariableType.DynamicVariable;
                Value(clearedVarCheck, stacksCond, 0).VariableUid = "passive.removedStacks";
                stacksCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
                Value(clearedVarCheck, stacksCond, 1).Constant = 2f;
                var reasonCond = SkillWorkbench.AddCondition(clearedVarCheck.RootSet, "VariableCompare");
                Value(clearedVarCheck, reasonCond, 0).Type = VariableType.DynamicVariable;
                Value(clearedVarCheck, reasonCond, 0).VariableUid = "passive.removeReason";
                reasonCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
                Value(clearedVarCheck, reasonCond, 1).Constant = (float)PassiveBuffRemoveReasonFlags.Cleared;
                ulong clearedOnly = Equip(hero, clearedVarCheck);
                ulong noneSelected = Equip(hero, Listener(EventType.OnBuffChanged, e =>
                { e.buffUid = buff.uid; e.buffTiming = PassiveBuffChangeTiming.Removed; e.buffRemoveReasons = PassiveBuffRemoveReasonFlags.None; }));

                // 1) 提前移除 / 引爆（2 层直接清空）
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.RemoveOverTimeEffect(buff.uid);
                Check(Count(allRemoved) == 1 && Count(nonNatural) == 1 && Count(clearedOnly) == 1 &&
                    Count(expiredOnly) == 0 && Count(noneSelected) == 0 &&
                    removeProbe.last.BuffLayers == 0 && removeProbe.last.BuffRemovedLayers == 2 &&
                    removeProbe.last.BuffRemoveReason == PassiveBuffRemoveReasonFlags.Cleared,
                    "提前引爆 2 层时多选原因路由与 passive.removedStacks / passive.removeReason 变量读取");

                // 2) 驱散：先 2 -> 1（仅触发层数变化，不触发移除），再 1 -> 0（触发被驱散移除）
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                hero.mData.DispellOverTimeEffect(buff.uid);
                Check(Count(allRemoved) == 1 && Count(nonNatural) == 1 && Count(layerListener) == 3 &&
                    layerProbe.last.BuffLayers == 1 && layerProbe.last.BuffRemovedLayers == 1,
                    "多层 Buff 驱散单层未归零时仅触发层数变化并记录掉层数");
                hero.mData.DispellOverTimeEffect(buff.uid);
                Check(Count(allRemoved) == 2 && Count(nonNatural) == 2 && Count(clearedOnly) == 1 &&
                    Count(expiredOnly) == 0 && Count(noneSelected) == 0 &&
                    removeProbe.last.BuffLayers == 0 && removeProbe.last.BuffRemovedLayers == 1 &&
                    removeProbe.last.BuffRemoveReason == PassiveBuffRemoveReasonFlags.Dispelled,
                    "驱散扣至 0 层时仅匹配含 Dispelled 的被动");

                // 3) 自然到期（覆盖共用计时与每层独立实例两种叠层模式）
                foreach (var mode in new[] { BuffStackingMode.SharedCounter, BuffStackingMode.IndependentInstances })
                {
                    buff.stackingMode = mode;
                    int prevAll = Count(allRemoved), prevExpired = Count(expiredOnly), prevNonNatural = Count(nonNatural);
                    hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                    hero.mData.AddOverTimeEffect(buff.uid, ally.mData);
                    hero.mData.UpdateOverTimeEffect(buff.duration + .1f);
                    Check(Count(allRemoved) == prevAll + 1 && Count(expiredOnly) == prevExpired + 1 &&
                        Count(nonNatural) == prevNonNatural && Count(clearedOnly) == 1 && Count(noneSelected) == 0 &&
                        removeProbe.last.BuffLayers == 0 && removeProbe.last.BuffRemovedLayers == 2 &&
                        removeProbe.last.BuffRemoveReason == PassiveBuffRemoveReasonFlags.Expired,
                        mode + " 自然到期归零时仅匹配含 Expired 的被动并准确记录到期层数");
                }
            }
            finally
            {
                buff.layered = layered; buff.maxLayer = maxLayers; buff.canBeDispelled = canDispel;
                buff.permanent = permanent; buff.duration = oldDuration; buff.stackingMode = oldStacking;
            }
            Clear();
            ulong gained = Equip(hero, Listener(EventType.OnUnitTagChanged));
            ulong lost = Equip(hero, Listener(EventType.OnUnitTagChanged, e => e.onTagRemoved = true));
            var tag = Taco.Gameplay.GameplayTagData.Shared.FromStorage("character");
            UnitGameplayTags.Set(hero.mData, tag.Guid, false);
            UnitGameplayTags.Set(hero.mData, tag.Guid, true);
            Check(Count(gained) == 1 && Count(lost) == 1, "标签增删");
            Clear();
            var stamps = new List<ulong>();
            foreach (var stage in flow.stages)
                foreach (var timing in SkillWorkbench.PassiveTimings(stage))
                    if (timing.timing is Timing.ModifyChanceTriggered or Timing.HitChanceMiss or Timing.ShieldBroken)
                        stamps.Add(Equip(hero, Listener(EventType.OnCombatStage, e => { e.stageId = stage.id; e.stageTiming = timing.timing; })));
            var rescue = Listener(EventType.OnCombatStage, e => { e.stagePerspective = PassiveStagePerspective.VictimOtherAlly; e.stageId = "life"; });
            ulong rescueId = Equip(ally, rescue);
            SkillDefence.Shield(enemy.mData.GetAttributeData("chp"), 1, 3);
            Cast(source, hero, enemy, 0);
            yield return Seconds(.12f);
            Cast(source, hero, enemy);
            yield return Seconds(.12f);
            Check(stamps.Count == 3 && stamps.All(id => Count(id) == 1), "自定义流程命中失败、暴击步骤与破盾 " + string.Join(",", stamps.Select(Count)));
            Cast(source, enemy, hero);
            yield return Seconds(.12f);
            Check(Count(rescueId) == 1 && notices.Last(n => n.SlotId == rescueId).TargetRuntimeId == hero.mData.RuntimeId, "队友受击目标");
            ulong customStage = Equip(hero, Listener(EventType.OnCombatStage, e => { e.stageMode = PassiveStageMode.CustomStageTag; e.customStageTag = "native"; }));
            CombatPassiveEventBus.NotifyCombatStage(default, enemy.mData.RuntimeId, hero.mData.RuntimeId, 1, default, "native");
            Check(Count(customStage) == 1, "原生自定义结算标签");
        }

        private static void Conditions()
        {
            var catalog = New<SkillCooldownCatalog>();
            catalog.skills.Add(new SkillCooldownCatalog.Skill { graph = derived, tags = new List<string> { "other-cast" } });
            GameSkillPaths.Current.cooldownCatalog = catalog;
            var graph = Listener(EventType.OnSkillCast);
            var first = SkillWorkbench.AddCondition(graph.RootSet, "TriggerSkill");
            var trigger = graph.RootSet.Triggers.Single();
            var group = SkillWorkbench.AddGroup(graph.RootSet, trigger, 0);
            group.Type = LogicType.Or;
            first.outputPort[0].uid.Clear(); trigger.inputPort[0].uid.Remove(first.Uid + "#0");
            first.outputPort[0].uid.Add(group.Uid + "#0"); group.inputPort[0].uid.Add(first.Uid + "#0");
            first.skillFilter.skills = new[] { SkillPassiveField.Bind<SkillGraphBinding>(source) };
            var tag = SkillWorkbench.AddHandler(graph.RootSet, group, "TriggerSkill");
            tag.skillFilter.matchMode = TriggerSkillFilterSettings.MatchMode.ByCooldownTag;
            tag.skillFilter.cooldownTag = "other-cast";
            var custom = New<PassiveRegressionCondition>();
            SkillWorkbench.AddHandler(graph.RootSet, group, "PassiveConditionAsset").passiveConditionAsset = custom;
            var constraints = New<PassiveConditionAsset>();
            constraints.ownerRequireTags = new[] { new UnitTagQuery { legacyKey = "a" }, new UnitTagQuery { legacyKey = "friendly" } };
            constraints.ownerRequireAny = true;
            constraints.ownerForbidTags = new[] { new UnitTagQuery { legacyKey = "silence" } };
            graph.entry.conditionAsset = constraints;
            ulong slot = Equip(hero, graph);
            void Send(GraphObject skill) => CombatPassiveEventBus.NotifySkillCast(hero.mData, enemy.mData, skill, GraphRuntimeState.NextCastVersion());
            Send(source); Send(derived); Send(null);
            Check(Count(slot) == 2, "OR 组既识别指定技能也识别冷却标签");
            custom.accept = true; Send(null);
            hero.mData.Tags.Add("silence"); Send(source); hero.mData.Tags.Remove("silence");
            Check(Count(slot) == 3, "自定义条件和禁止持有标签");
            group.Type = LogicType.And; graph.InvalidateCompiledGraph(); Send(source);
            Check(Count(slot) == 3, "AND 组过滤");
            Clear();
            var counted = Listener(EventType.OnSkillCast, e => e.triggerEveryN = 2);
            var h = SkillWorkbench.AddCondition(counted.RootSet, "TriggerSkill");
            h.skillFilter.skills = first.skillFilter.skills;
            h.StateType = HandlerStateType.Every_X_Time;
            h.xTimeCount = 3;
            ulong every = Equip(hero, counted);
            for (int i = 1; i <= 12; i++) { Send(source); Check(Count(every) == i / 6, "累计条件与触发闸门 " + i); }
            Clear();
            var latch = Listener(EventType.OnAttributeChanged, e => e.changeDirection = PassiveValueChangeDirection.Any);
            var low = SkillWorkbench.AddCondition(latch.RootSet, "VariableCompare");
            var arm = latch.RootSet.Triggers.Single();
            arm.AutoReset = false;
            var high = SkillWorkbench.AddHandler(latch.RootSet, arm, "VariableCompare", 1);
            foreach (var compare in new[] { low, high })
            {
                var ratio = Value(latch, compare, 0); ratio.Type = VariableType.DynamicVariable; ratio.VariableUid = "passive.hpRatio";
                Value(latch, compare, 1).Constant = compare == low ? .30f : .50f;
                compare.IntValues[0] = (int)(compare == low ? VariableCompareHandler.logics.Less : VariableCompareHandler.logics.Greater_Or_Equal);
            }
            ulong once = Equip(hero, latch);
            float max = HitReactionConditionAsset.MaxHp(hero.mData);
            foreach (float fraction in new[] { .25f, .20f, .40f, .10f, .55f, .22f })
                hero.mData.GetAttributeData("chp").SetValue(max * fraction, enemy.mData);
            Check(Count(once) == 2, "低血量锁存与回血复位：" + Count(once));
            hero.mData.GetAttributeData("chp").SetValue(max);
        }

        private static IEnumerator Gates()
        {
            var profile = GameSkillPaths.Current;
            void Signal(EntityComponent target, uint cast = 42)
            {
                var state = new GraphRuntimeState { sourceCastVersion = cast };
                using var scope = CombatPassiveEventBus.Enter(state);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "gates", 1, target.mData, true);
            }
            PassiveSkillGraph Gate(System.Action<PassiveTriggerEntrySettings> config = null) =>
                Listener(EventType.OnCustomEvent, e => { e.customEventUid = "gates"; config?.Invoke(e); });
            ulong global = Equip(hero, Gate(e => e.cooldownSeconds = .2f));
            ulong local = Equip(hero, Gate(e => e.perTargetCooldownSeconds = .2f));
            ulong perCast = Equip(hero, Gate(e => e.maxTriggersPerCast = 1));
            ulong perBattle = Equip(hero, Gate(e => e.maxTriggersPerBattle = 2));
            ulong never = Equip(hero, Gate(e => e.procChance = 0));
            Signal(enemy); Signal(ally); Signal(enemy);
            Check(Count(global) == 1 && Count(local) == 2 && Count(perCast) == 1 && Count(perBattle) == 2 && Count(never) == 0, "全局/按目标/施法/战斗限次");
            yield return Seconds(.25f);
            Signal(enemy, 43);
            Check(Count(global) == 2 && Count(local) == 3 && Count(perCast) == 2 && Count(perBattle) == 2, "冷却到期");
            Clear();
            var recursive = Gate(e => e.overrideDerivedDamageRule = e.allowDerivedDamageTrigger = true);
            var ev = Add(recursive, "Event");
            ev.StringValues[0] = "gates";
            ulong loop = Equip(hero, recursive);
            foreach (int cap in new[] { 0, 1, 3 })
            {
                profile.maxPassiveChainDepth = cap;
                notices.Clear(); Signal(enemy);
                Check(notices.Where(n => n.SlotId == loop).Select(n => n.ChainDepth).SequenceEqual(Enumerable.Range(1, cap)), "递归链深边界 " + cap);
            }
            Clear();
            var dealt = Listener(EventType.OnCombatStage);
            ulong outId = Equip(hero, dealt);
            var state = new GraphRuntimeState { RootState = new RootRuntimeState { isPassiveDerivedCast = true, passiveChainDepth = 1 } };
            void Stage() => CombatPassiveEventBus.NotifyCombatStage(state, enemy.mData.RuntimeId, hero.mData.RuntimeId, 1,
                new HitReactionStageDispatch.Notice { stageId = "life", timing = Timing.HealthLost, lost = 1 });
            profile.blockPassiveDamageSelfTriggerByDefault = true; Stage();
            Check(Count(outId) == 0, "默认屏蔽被动输出");
            dealt.entry.overrideDerivedDamageRule = true; dealt.entry.allowDerivedDamageTrigger = true; Stage();
            Check(Count(outId) == 1 && notices.Last().ChainDepth == 2, "单图放行被动输出");
            Clear();
            var threeHits = New<GraphObject>();
            for (int i = 0; i < 3; i++) Add(threeHits, "FormulaImpact").calculation.flow = flow;
            var everyHit = Equip(hero, Listener(EventType.OnCombatStage, e => e.stageId = "life"));
            var firstHit = Equip(hero, Listener(EventType.OnCombatStage, e => { e.stageId = "life"; e.maxTriggersPerCast = 1; }));
            enemy.mData.GetAttributeData("chp").SetValue(30);
            Cast(threeHits, hero, enemy);
            yield return Wait(() => Count(everyHit) == 3, "同一主动技能的三段实际结算");
            Check(Count(firstHit) == 1, "同一次施法多段扣血仅通过一次入口限次");
            Clear();
            // Read the actual victim attribute inside the later FormulaImpact. Swapping priorities must change this hit.
            string defence = GameManager.AttributeData.AttributeList.Where(a => !a.stringValue && a.uid != "hp" && a.uid != "chp" &&
                enemy.mData.GetAttributeData(a.uid) != null).OrderByDescending(a => a.uid == "def").First().uid;
            var v = New<SkillFormula>();
            var root = v.RootSet;
            var subject = new EntityClass(root) { Type = EntityType.Target }; root.Entities.Add(subject);
            var baseDamage = new VariableClass(root) { Constant = 12 }; root.Variables.Add(baseDamage);
            var armor = new VariableClass(root) { Type = VariableType.Attribute, AttributeKey = defence }; root.Variables.Add(armor);
            var diff = new MathClass(root) { Type = MathType.Substract }; root.Maths.Add(diff);
            Link(subject, armor, 0); Link(baseDamage, diff, 0); Link(armor, diff, 1); v.outputUid = diff.Uid;
            var priorityFlow = New<SkillDamageFlow>();
            priorityFlow.stages.Add(new SkillDamageFlow.Stage { id = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = v });
            priorityFlow.stages.Add(new SkillDamageFlow.Stage { id = "hp", kind = SkillDamageFlow.Kind.ApplyHealth });
            var damage = Gate(); Add(damage, "FormulaImpact").calculation.flow = priorityFlow;
            var shred = Gate(); var lower = Add(shred, "AttributeChange"); lower.StringValues[0] = defence;
            lower.IntValues[0] = (int)AttributeChangeAction.operations.Override;
            SkillWorkbench.BindEntityRole(shred.RootSet, lower, 1, EntityType.Target);
            Value(shred, lower, 2).Constant = 2;
            Equip(hero, damage); Equip(hero, shred);
            foreach (bool high in new[] { false, true })
            {
                shred.entry.priority = high ? 10 : -10;
                enemy.mData.GetAttributeData(defence).SetValue(8);
                enemy.mData.GetAttributeData("chp").SetValue(30);
                float before = enemy.GetAttributeFloat("chp");
                Signal(enemy);
                Check(Mathf.Abs(before - enemy.GetAttributeFloat("chp") - (high ? 10 : 4)) < .01f, "同次触发削防优先级 " + high);
            }
        }

        private static void Link(NodeBase from, NodeBase to, int port)
        {
            from.outputPort[0].uid.Add(to.Uid + "#" + port);
            to.inputPort[port].uid.Add(from.Uid + "#0");
        }

        private static void StackTemplate()
        {
            var buff = GameManager.OverTimeEffectData.overTimeEffects.First(b => !string.IsNullOrEmpty(b.uid));
            bool layered = buff.layered;
            int maxLayers = buff.maxLayer;
            try
            {
                buff.layered = true;
                buff.maxLayer = 3;
                var passive = New<PassiveSkillGraph>();
                SkillWorkbench.ConfigurePassiveTemplate(passive, 2, buff);
                var filter = passive.RootSet.Handlers.Single(h => h.ClassName == "TriggerSkill");
                filter.skillFilter.skills = new[] { SkillPassiveField.Bind<SkillGraphBinding>(source) };
                var burst = passive.RootSet.Actions.Single(a => a.ClassName == "FormulaImpact");
                var burstFlow = New<SkillDamageFlow>();
                burstFlow.stages.Add(flow.stages.First(s => s.kind == SkillDamageFlow.Kind.BaseDamage));
                burstFlow.stages.Add(flow.stages.First(s => s.kind == SkillDamageFlow.Kind.ApplyHealth));
                burst.calculation.flow = burstFlow;
                Equip(hero, passive);
                var state = new GraphRuntimeState();
                state.passiveContext.SetSource(source);
                void Hit(EntityComponent target) => CombatPassiveEventBus.NotifyCombatStage(state, target.mData.RuntimeId, hero.mData.RuntimeId, 1,
                    new HitReactionStageDispatch.Notice { stageId = "life", timing = Timing.HealthLost, lost = 1 });
                enemy.mData.GetAttributeData("chp").SetValue(30);
                Hit(enemy); Hit(ally); Hit(enemy);
                Check(enemy.mData.GetOverTimeEffectLayer(buff.uid) == 2 && ally.mData.GetOverTimeEffectLayer(buff.uid) == 1,
                    "不同受击者单独叠层");
                Hit(enemy);
                Check(enemy.mData.GetOverTimeEffectLayer(buff.uid) == 0 && enemy.GetAttributeFloat("chp") == 26 &&
                    ally.mData.GetOverTimeEffectLayer(buff.uid) == 1, "第三层仅在当前受击者身上引爆并清空状态");
            }
            finally
            {
                hero.mData.RemoveOverTimeEffect(buff.uid);
                enemy.mData.RemoveOverTimeEffect(buff.uid);
                ally.mData.RemoveOverTimeEffect(buff.uid);
                buff.layered = layered;
                buff.maxLayer = maxLayers;
            }
        }

        private static void CooldownActions()
        {
            var catalog = New<SkillCooldownCatalog>();
            catalog.skills.Add(new SkillCooldownCatalog.Skill { graph = source, baseSeconds = 100 });
            GameSkillPaths.Current.cooldownCatalog = catalog;
            float Left() => SkillCooldownService.Remaining(catalog, hero.mData, source);
            foreach (var test in new[] { (Mode.ExtendFlatSeconds, 60f, 60f), (Mode.ReduceFlatSeconds, 10f, 50f),
                (Mode.ReduceBasePercent, 20f, 30f), (Mode.ReduceRemainingPercent, 50f, 15f), (Mode.ResetCooldown, 0f, 0f) })
            {
                var passive = Listener(EventType.OnCustomEvent, e => e.customEventUid = "cd");
                var node = Add(passive, "ModifySkillCooldown");
                node.cooldownModify.targetSkill = SkillPassiveField.Bind<SkillGraphBinding>(source);
                node.cooldownModify.mode = test.Item1;
                Value(passive, node, 2).Constant = test.Item2;
                Equip(hero, passive);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "cd", 0, null, false);
                Check(Mathf.Abs(Left() - test.Item3) < .01f, "调整冷却方式 " + test.Item1 + " 实得 " + Left());
                Clear();
            }
            var levels = New<SkillLevelTable>();
            foreach (int level in new[] { 1, 5 })
                levels.rows.Add(new SkillLevelTable.Row { level = level, fields = new List<SkillLevelTable.Field> { new SkillLevelTable.Field { key = "seconds", value = level * 2 } } });
            var growth = Listener(EventType.OnCustomEvent, e => e.customEventUid = "cd");
            growth.levels = levels;
            var cd = Add(growth, "ModifySkillCooldown").cooldownModify;
            cd.scope = SkillCooldownModifySettings.Scope.AllCoolingSkills;
            cd.mode = Mode.ExtendFlatSeconds;
            var formula = New<SkillFormula>();
            var output = new VariableClass(formula.RootSet) { Type = VariableType.DynamicVariable, VariableUid = "level.seconds" };
            formula.RootSet.Variables.Add(output); formula.outputUid = output.Uid;
            cd.amountFormula = formula;
            foreach (int level in new[] { 1, 5 })
            {
                float before = Left();
                Equip(hero, growth, level);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "cd", 0, null, false);
                Check(Mathf.Abs(Left() - before - 2 * level) < .01f, "等级表与公式 " + level);
                Clear();
            }
        }

        private static IEnumerator DeathAndDerived()
        {
            var kill = Listener(EventType.OnDeathOrKill);
            var snapshot = New<PassiveRegressionCondition>(); snapshot.accept = true; kill.entry.conditionAsset = snapshot;
            var hp = enemy.mData.GetAttributeData("chp");
            hp.SetValue(1f);
            ulong kills = Equip(hero, kill);
            var cheat = Listener(EventType.OnCombatStage, e => { e.stageId = "life"; e.stageTiming = Timing.LethalHit; e.stagePerspective = PassiveStagePerspective.VictimSelf; });
            var heal = Add(cheat, "SkillVital"); heal.IntValues[0] = 1; Value(cheat, heal, 2).Constant = 5;
            ulong saved = Equip(enemy, cheat);
            Cast(source, hero, enemy);
            yield return Wait(() => Count(saved) > 0, "致命一击抬血");
            Check(hp.floatValue > 0 && Count(kills) == 0, "免死后仍产生击杀");
            PassiveSkillRunner.Unequip(enemy.mData.RuntimeId, saved);
            var death = Listener(EventType.OnDeathOrKill, e => { e.deathScope = PassiveDeathScope.SelfLethalOrDeath; e.deathTargetMode = PassiveTargetBindingMode.Attacker; });
            var launch = Add(death, "TriggerDerivedSkill"); launch.derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(derived);
            ulong deathId = Equip(enemy, death);
            // Model a death observer that has already closed the interaction gate when the passive graph starts.
            void MarkDying(Notice n) { if (n.SlotId == deathId) enemy.AvailableForInteraction = false; }
            PassiveSkillRunner.OnPassiveTriggered += MarkDying;
            int reactionCount = 0;
            void Hit(string uid, float value, Entity other, bool flag) { if (uid == "passive-regression-contact") reactionCount++; }
            hero.mData.RegisterEntityEventCallback(Hit);
            try
            {
                GameSkillPaths.Current.maxPassiveChainDepth = 1;
                foreach (bool dot in new[] { false, true })
                {
                    hp.SetValue(1f); enemy.AvailableForInteraction = true;
                    float before = hero.GetAttributeFloat("chp");
                    int previousKills = Count(kills), previousDeaths = Count(deathId), previousReactions = reactionCount;
                    if (dot)
                    {
                        var tick = New<GraphObject>();
                        var burn = Add(tick, "AttributeChange");
                        burn.StringValues[0] = "chp"; burn.IntValues[0] = (int)AttributeChangeAction.operations.Override;
                        Value(tick, burn, 2).Constant = 0;
                        var setting = new OverTimeEffect { uid = "test-dot", DesignGraph = tick };
                        new OverTimeEffectInstance(setting).Execute(setting.uid, 1, hero.mData, enemy.mData);
                    }
                    else Cast(source, hero, enemy);
                    yield return Wait(() => Count(deathId) == previousDeaths + 1, "亡语未触发 dot=" + dot);
                    enemy.InterruptCast();
                    yield return Wait(() => reactionCount > previousReactions && hero.GetAttributeFloat("chp") < before, "濒死派生投射物未扣血或未触发受击图 dot=" + dot);
                    Check(Count(kills) == previousKills + 1 && hp.floatValue <= 0 && snapshot.last.TargetSnapshot?.DealerId == enemy.mData.RuntimeId,
                        "阵亡及击杀各一次，阵亡目标快照 " + dot);
                }
            }
            finally { PassiveSkillRunner.OnPassiveTriggered -= MarkDying; hero.mData.UnRegisterEntityEventCallback(Hit); }
            Clear();
            enemy.AvailableForInteraction = true; hp.SetValue(30);
            var action = Listener(EventType.OnCustomEvent, e => e.customEventUid = "launch");
            Add(action, "TriggerDerivedSkill").derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(derived);
            Equip(hero, action);
            var contact = Listener(EventType.OnCombatStage, e => { e.stageMode = PassiveStageMode.Contact; e.overrideDerivedDamageRule = e.allowDerivedDamageTrigger = true; });
            ulong hits = Equip(hero, contact);
            foreach (int cap in new[] { 1, 3 })
            {
                GameSkillPaths.Current.maxPassiveChainDepth = cap;
                float before = hp.floatValue;
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "launch", 1, enemy.mData, true);
                hero.InterruptCast();
                yield return Wait(() => hp.floatValue < before, "已脱手派生技能被主动打断 " + cap);
                Check(Count(hits) == (cap == 1 ? 0 : 1) && (cap == 1 || notices.Last(n => n.SlotId == hits).ChainDepth == 2), "派生接触属于第一个被动的输出 " + cap);
            }
        }

        private static IEnumerator SameSlotAndLatch()
        {
            var graph = Listener(EventType.OnAttributeChanged, e => {
                e.attributeUid = "atk"; e.changeDirection = PassiveValueChangeDirection.Increase;
            });
            var boost = Add(graph, "AttributeChange");
            boost.StringValues[0] = "atk";
            boost.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            Value(graph, boost, 2).Constant = 10;
            ulong a = Equip(hero, graph);
            var observer = Listener(EventType.OnAttributeChanged, e => {
                e.attributeUid = "atk"; e.changeDirection = PassiveValueChangeDirection.Increase;
            });
            ulong b = Equip(hero, observer);
            var atk = hero.mData.GetAttributeData("atk");
            float before = atk.floatValue;
            atk.SetValue(before + 1);
            Check(Count(a) == 1 && atk.floatValue == before + 11, "加攻被动只执行一次");
            Check(notices.Where(n => n.SlotId == b).Select(n => n.ChainDepth).OrderBy(d => d).SequenceEqual(new[] { 1, 2 }),
                "另一个被动同时收到外部加攻与被动加攻事件");
            Clear();
            atk.SetValue(before);

            var attack = Listener(EventType.OnCustomEvent, e => e.customEventUid = "heavy-hit");
            var amount = New<SkillFormula>();
            var input = new VariableClass(amount.RootSet) { Type = VariableType.DynamicVariable, VariableUid = "passive.value" };
            amount.RootSet.Variables.Add(input);
            amount.outputUid = input.Uid;
            var heavy = New<SkillDamageFlow>();
            heavy.stages.Add(new SkillDamageFlow.Stage { id = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = amount });
            heavy.stages.Add(new SkillDamageFlow.Stage { id = "life", kind = SkillDamageFlow.Kind.ApplyHealth });
            Add(attack, "FormulaImpact").calculation.flow = heavy;
            Equip(enemy, attack);
            void Hit(float damage) => CombatPassiveEventBus.NotifyCustomEvent(enemy.mData, "heavy-hit", damage, hero.mData, false);

            var max = hero.mData.GetAttributeData("hp");
            var hp = hero.mData.GetAttributeData("chp");
            float oldMax = max.floatValue, oldHp = hp.floatValue;
            max.SetValue(100f);
            hp.SetValue(100f);
            var latch = Listener(EventType.OnCombatStage, e => { e.stagePerspective = PassiveStagePerspective.VictimSelf; e.stageId = "life"; });
            var low = SkillWorkbench.AddCondition(latch.RootSet, "AttributeValue");
            var trigger = latch.RootSet.Triggers.Single();
            trigger.AutoReset = false;
            var high = SkillWorkbench.AddHandler(latch.RootSet, trigger, "AttributeValue", 1);
            foreach (var test in new[] { low, high })
            {
                SkillWorkbench.BindEntityRole(latch.RootSet, test, 0, EntityType.Dealer);
                test.StringValues[0] = "chp";
                test.IntValues[0] = (int)(test == low ? AttributeValueHandler.logics.Less : AttributeValueHandler.logics.Greater_Or_Equal);
                Value(latch, test, 1).Constant = test == low ? 30 : 50;
            }
            ulong slot = Equip(hero, latch);
            Hit(75);
            Check(Count(slot) == 1 && hp.floatValue == 25, "首次扣血触发低血锁存");
            hp.SetValue(80f);
            Check(Count(slot) == 1, "外部回血仅复位");
            Hit(60);
            Check(Count(slot) == 2 && hp.floatValue == 20, "同帧 80 → 20 再次触发低血被动");
            foreach (var wake in new[] { "Update", "Buff", "UnitTag" })
            {
                int previous = Count(slot);
                hp.floatValue = 80f; // Bypass the attribute notification to isolate each other reset entry point.
                if (wake == "Update") { yield return null; yield return null; }
                else if (wake == "Buff") CombatPassiveEventBus.NotifyBuffChanged(hero.mData, "rearm", 1, PassiveBuffChangeTiming.LayerChanged, 0);
                else CombatPassiveEventBus.NotifyUnitTagChanged(hero.mData, "character", false);
                Hit(60);
                Check(Count(slot) == previous + 1 && hp.floatValue == 20, wake + " 能独立复位锁存");
            }
            PassiveSkillRunner.Unequip(hero.mData.RuntimeId, slot);

            ulong CheatDeath(int priority, int healAmount)
            {
                var cheat = Listener(EventType.OnCombatStage, e => {
                    e.stageId = "life"; e.stageTiming = Timing.LethalHit; e.stagePerspective = PassiveStagePerspective.VictimSelf;
                    e.maxTriggersPerBattle = 1; e.priority = priority;
                });
                var heal = Add(cheat, "SkillVital");
                heal.IntValues[0] = 1;
                Value(cheat, heal, 2).Constant = healAmount;
                return Equip(hero, cheat);
            }
            ulong reserve = CheatDeath(0, 80), first = CheatDeath(10, 40);
            Hit(100);
            Check(Count(first) == 1 && Count(reserve) == 0 && hp.floatValue == 40, "首次致命伤只消耗高优先级免死");
            Hit(100);
            Check(Count(first) == 1 && Count(reserve) == 1 && hp.floatValue == 80, "第二次致命伤保留的免死生效");
            Clear();
            max.SetValue(oldMax);
            hp.SetValue(oldHp);
        }

        private static IEnumerator DerivedTargets()
        {
            enemy.SetPosition(Vector3.forward * 3, false);
            var back = Actor("hostile", 8);
            var exact = Load<GraphObject>("Exact.asset");
            Check(SkillCastTargets.Resolve(exact, hero.mData, back.mData).Primary == enemy.mData, "派生技能自身规则优先前排");
            foreach (bool reselect in new[] { false, true })
            {
                var graph = Listener(EventType.OnCustomEvent, e => e.customEventUid = "mark-back");
                var settings = Add(graph, "TriggerDerivedSkill").derivedSkill;
                settings.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(exact);
                settings.reselectTargetsWithSkillRule = reselect;
                Equip(hero, graph);
                float frontHp = enemy.GetAttributeFloat("chp"), backHp = back.GetAttributeFloat("chp");
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "mark-back", 0, back.mData, false);
                yield return Wait(() => enemy.GetAttributeFloat("chp") != frontHp || back.GetAttributeFloat("chp") != backHp, "前后排派生技能结算");
                Check(frontHp - enemy.GetAttributeFloat("chp") == (reselect ? 3 : 0) &&
                    backHp - back.GetAttributeFloat("chp") == (reselect ? 0 : 3), "派生技能扣血对象，重选=" + reselect);
                Clear();
            }
            var rescue = Listener(EventType.OnCombatStage, e => { e.stageId = "life"; e.stagePerspective = PassiveStagePerspective.VictimOtherAlly; });
            Add(rescue, "TriggerDerivedSkill").derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(Load<GraphObject>("Rescue.asset"));
            ulong rescuer = Equip(hero, rescue);
            var hp = ally.mData.GetAttributeData("chp");
            hp.SetValue(ally.GetAttributeFloat("hp") - 8);
            float allyBefore = hp.floatValue, enemyBefore = enemy.GetAttributeFloat("chp");
            Cast(source, enemy, ally);
            yield return Wait(() => Count(rescuer) == 1 && hp.floatValue > allyBefore, "受伤队友获得派生治疗");
            Check(hp.floatValue == allyBefore - 4 + 7 && enemy.GetAttributeFloat("chp") == enemyBefore, "救援精确治疗本次受击队友");
            Object.DestroyImmediate(back.gameObject);
            enemy.SetPosition(Vector3.forward * 2, false);
        }

        private static IEnumerator BakedDerivedLifetime()
        {
            var rig = new GameObject("Cast rig");
            rig.transform.SetParent(hero.transform, false);
            new GameObject("Joint").transform.SetParent(rig.transform, false);
            var animator = rig.AddComponent<Animator>();
            animator.runtimeAnimatorController = Load<AnimatorController>("Cast.controller");
            var active = New<GraphObject>();
            Add(active, "Animation").motion = new SkillMotion { state = "Active", transitionSeconds = 0 };
            Cast(active, hero, enemy);
            bool PlayingActive() => animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Active") && HitReactionClipPlayer.HasCastMotion(hero);
            yield return Wait(PlayingActive, "主动技能开始播放全身动画");
            var far = Actor("hostile", 18);
            var listener = Listener(EventType.OnCustomEvent, e => {
                e.customEventUid = "baked"; e.concurrencyMode = PassiveConcurrencyMode.IgnoreWhileRunning;
            });
            Add(listener, "TriggerDerivedSkill").derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(Load<GraphObject>("Baked.asset"));
            ulong slot = Equip(hero, listener);
            float nearHp = enemy.GetAttributeFloat("chp"), farHp = far.GetAttributeFloat("chp");
            void Fire() => CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "baked", 0, far.mData, false);
            Fire();
            ulong run = notices.Last(n => n.SlotId == slot).RunId;
            yield return null;
            Fire();
            Check(Count(slot) == 1 && PassiveSkillRunner.IsRunning(run), "派生动作等待发射时忽略重复触发");
            yield return Wait(() => enemy.GetAttributeFloat("chp") == nearHp - 7, "虚拟时钟驱动跨帧骨骼命中盒");
            Check(PlayingActive(), "烘焙命中盒采样期间主动动画持续播放");
            yield return Seconds(.55f); // The .8 s melee window has ended; the 18 m projectile is still in flight.
            Fire();
            Check(Count(slot) == 1 && PassiveSkillRunner.IsRunning(run) && far.GetAttributeFloat("chp") == farHp,
                "已发射的投射物抵达前保持占用");
            yield return Wait(() => far.GetAttributeFloat("chp") == farHp - 3 && !PassiveSkillRunner.IsRunning(run), "烘焙投射物击中指定敌人，派生执行结束");
            Check(PlayingActive(), "派生技能完整执行后主动动画仍在播放");
            Fire();
            Check(Count(slot) == 2, "派生执行结束后再次接受触发");
            yield return Wait(() => far.GetAttributeFloat("chp") == farHp - 6, "第二次烘焙投射物命中");
            Object.DestroyImmediate(far.gameObject);
            Object.DestroyImmediate(rig);
        }

        private static IEnumerator WhiteBoxSnapshots()
        {
            string stat = GameManager.AttributeData.AttributeList.Where(a => !a.stringValue && a.uid != "hp" && a.uid != "chp" &&
                hero.mData.GetAttributeData(a.uid) != null).OrderByDescending(a => a.uid == "atk").First().uid;
            float baseStat = hero.GetAttributeFloat(stat);
            float maxHp = hero.GetAttributeFloat("hp");

            SkillDamageFlow StatFlow(EntityType role)
            {
                var f = New<SkillFormula>();
                var r = f.RootSet;
                var who = new EntityClass(r) { Type = role }; r.Entities.Add(who);
                var read = new VariableClass(r) { Type = VariableType.Attribute, AttributeKey = stat }; r.Variables.Add(read);
                Link(who, read, 0);
                f.outputUid = read.Uid;
                var custom = New<SkillDamageFlow>();
                custom.stages.Add(new SkillDamageFlow.Stage { id = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = f });
                custom.stages.Add(new SkillDamageFlow.Stage { id = "hp", kind = SkillDamageFlow.Kind.ApplyHealth });
                return custom;
            }

            var dealerStatFlow = StatFlow(EntityType.Dealer);
            var targetStatFlow = StatFlow(EntityType.Target);
            var slowShot = New<SkillProjectileSnap>();
            slowShot.settings = new SkillProjectile { speed = 6f, hitBoxSize = Vector3.one * .35f, hitTagMode = SkillProjectile.TagMatch.Unrestricted };
            var activeArrow = New<GraphObject>();
            Add(activeArrow, "Projectile").projectileSnap = slowShot;

            // 1. Boundary 1: Full-HP high-stat arrow -> mid-air stat drop & HP drop -> live condition + snapshot/live action choice.
            foreach (var condMode in new[] { PassiveSnapshotMode.CurrentLive, PassiveSnapshotMode.SourceSnapshotOrLive })
            foreach (var impactMode in new[] { PassiveSnapshotMode.SourceSnapshotOrLive, PassiveSnapshotMode.CurrentLive })
            {
                if (condMode == PassiveSnapshotMode.SourceSnapshotOrLive && impactMode == PassiveSnapshotMode.CurrentLive) continue;
                var onHit = Listener(EventType.OnCombatStage, e => { e.stageMode = PassiveStageMode.Contact; e.stagePerspective = PassiveStagePerspective.AttackerSelf; });
                var hpCond = SkillWorkbench.AddCondition(onHit.RootSet, "AttributeValue");
                SkillWorkbench.ConfigurePassiveHandler(onHit, hpCond);
                hpCond.StringValues[0] = "chp";
                hpCond.IntValues[0] = (int)AttributeValueHandler.logics.Less;
                hpCond.passiveSnapshotMode = condMode;
                Value(onHit, hpCond, 1).Constant = maxHp * .5f;
                var bonus = Add(onHit, "FormulaImpact");
                if (condMode == PassiveSnapshotMode.CurrentLive && impactMode == PassiveSnapshotMode.SourceSnapshotOrLive)
                    Check(bonus.passiveSnapshotMode == PassiveSnapshotMode.SourceSnapshotOrLive && hpCond.passiveSnapshotMode == PassiveSnapshotMode.CurrentLive,
                        "白盒默认：条件取实时值，自己打出结算沿用触发源快照");
                bonus.passiveSnapshotMode = impactMode;
                bonus.calculation.flow = dealerStatFlow;
                ulong slot = Equip(hero, onHit);

                hero.mData.GetAttributeData("chp").SetValue(maxHp);
                hero.mData.GetAttributeData(stat).SetValue(20f);
                enemy.mData.GetAttributeData("chp").SetValue(100f);
                var castObj = Cast(activeArrow, hero, enemy);
                // Mutate caster while arrow is still flying in mid-air.
                hero.mData.GetAttributeData(stat).SetValue(8f);
                hero.mData.GetAttributeData("chp").SetValue(maxHp * .2f);

                if (condMode == PassiveSnapshotMode.CurrentLive)
                {
                    float expectedLoss = impactMode == PassiveSnapshotMode.SourceSnapshotOrLive ? 20f : 8f;
                    yield return Wait(() => Count(slot) == 1 && Mathf.Abs(100f - enemy.GetAttributeFloat("chp") - expectedLoss) < .01f,
                        "飞箭半空变残血掉攻 -> 白盒模式 " + impactMode);
                }
                else
                {
                    yield return Seconds(.45f);
                    Check(Count(slot) == 0 && Mathf.Abs(enemy.GetAttributeFloat("chp") - 100f) < .01f,
                        "条件显式切为触发源快照时读取射箭瞬间满血不误触发");
                }
                Object.DestroyImmediate(castObj.gameObject);
                Clear();
            }

            // 2. Boundary 2: TriggerDerivedSkill defaults to fresh live snapshot vs optional source snapshot inheritance.
            var derivedStrike = Save(New<GraphObject>(), "DerivedSnapSkill");
            derivedStrike.useLocalCastRule = true;
            derivedStrike.localCastRule = SkillTargetSelection.CreateForHitReaction();
            Add(derivedStrike, "FormulaImpact").calculation.flow = dealerStatFlow;
            foreach (var deriveMode in new[] { PassiveSnapshotMode.CurrentLive, PassiveSnapshotMode.SourceSnapshotOrLive })
            {
                var proc = Listener(EventType.OnCombatStage, e => { e.stageMode = PassiveStageMode.Contact; e.stagePerspective = PassiveStagePerspective.AttackerSelf; });
                var call = Add(proc, "TriggerDerivedSkill");
                if (deriveMode == PassiveSnapshotMode.CurrentLive)
                    Check(call.passiveSnapshotMode == PassiveSnapshotMode.CurrentLive, "TriggerDerivedSkill 默认按派生释放当下重拍");
                call.passiveSnapshotMode = deriveMode;
                call.derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(derivedStrike);
                ulong slot = Equip(hero, proc);

                hero.mData.GetAttributeData("chp").SetValue(maxHp);
                hero.mData.GetAttributeData(stat).SetValue(6f);
                enemy.mData.GetAttributeData("chp").SetValue(100f);
                var castObj = Cast(activeArrow, hero, enemy);
                hero.mData.GetAttributeData(stat).SetValue(18f);
                float expected = deriveMode == PassiveSnapshotMode.CurrentLive ? 18f : 6f;
                yield return Wait(() => Count(slot) == 1 && Mathf.Abs(100f - enemy.GetAttributeFloat("chp") - expected) < .01f,
                    "派生技能快照模式 " + deriveMode);
                Object.DestroyImmediate(castObj.gameObject);
                Clear();
            }

            // 3. Dead mid-air projectile shooter: VictimSelf passive reads dead Target's launch snapshot without throwing.
            var shooter = Actor("hostile", 3.5f);
            ulong shooterId = shooter.mData.RuntimeId;
            shooter.mData.GetAttributeData(stat).SetValue(14f);
            var reflect = Listener(EventType.OnCombatStage, e => { e.stageMode = PassiveStageMode.Contact; e.stagePerspective = PassiveStagePerspective.VictimSelf; });
            var pickEnemy = Add(reflect, "SelectTarget");
            var counter = Add(reflect, "FormulaImpact", pickEnemy);
            SkillWorkbench.BindEntityRole(reflect.RootSet, counter, 1, EntityType.Target);
            SkillWorkbench.BindEntityRole(reflect.RootSet, counter, 2, EntityType.SelectedTarget);
            counter.passiveSnapshotMode = PassiveSnapshotMode.SourceSnapshotOrLive;
            counter.calculation.flow = dealerStatFlow;
            ulong reflectSlot = Equip(hero, reflect);
            enemy.mData.GetAttributeData("chp").SetValue(100f);
            var deadCast = Cast(activeArrow, shooter, hero);
            // Wait two frames so ProjectileAction finishes release scheduling and the arrow is in flight, then destroy the shooter mid-air.
            yield return null;
            yield return null;
            Object.DestroyImmediate(shooter.gameObject);
            Check(GameManager.GetEntityByRuntimeId(shooterId) == null, "半空注销发射者");
            yield return Wait(() => Count(reflectSlot) == 1 && Mathf.Abs(100f - enemy.GetAttributeFloat("chp") - 14f) < .01f,
                "已注销发射者的在途飞箭命中时安全读取 Target 脱手快照");
            Object.DestroyImmediate(deadCast.gameObject);

            hero.mData.GetAttributeData(stat).SetValue(baseStat);
            hero.mData.GetAttributeData("chp").SetValue(maxHp);
            AssetDatabase.DeleteAsset(Folder + "/DerivedSnapSkill.asset");
        }

        private static IEnumerator PreviewAndLifetime()
        {
            var graph = Load<PassiveSkillGraph>("Preview.asset");
            var binding = SkillPassiveField.Bind<SkillPassiveBinding>(graph);
            var slots = new List<SkillWorkbench.TrialPassiveSlot> { new() { binding = binding, level = 5 }, new() { binding = binding, enabled = false } };
            var window = ScriptableObject.CreateInstance<SkillWorkbench>();
            try
            {
                window.MountPreviewPassives((hero, slots), (enemy, new List<SkillWorkbench.TrialPassiveSlot>()), (hero, slots));
                var info = new List<PassiveSkillRunner.EquippedPassiveInfo>();
                Check(PassiveSkillRunner.GetEquippedInfos(hero.mData.RuntimeId, info) == 1 && info[0].Level == 5 && info[0].TriggerCount == 1,
                    "Preview 挂载等级、禁用槽位与登场顺序");
                Check(Read<List<string>>(window, "passiveNotices").Single().Contains("[被动触发]") &&
                    Read<List<string>>(window, "passiveNotices").Single().Contains("Lv.5"), "Preview 触发日志");
            }
            finally { Object.DestroyImmediate(window); Clear(); }
            foreach (var mode in new[] { SkillPresentationLoadMode.Sync, SkillPresentationLoadMode.Async })
            {
                GameSkillPaths.SetPresentationLoadModeOverride(mode);
                ulong slot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, binding, 2);
                Check(slot != 0 && (AssetCacheManager.Instance.FindOrgObjCache(graph)?.RefCount ?? 0) > 0, mode + " 按资源地址装备持有引用");
                var followup = Listener(EventType.OnCustomEvent, e => e.customEventUid = "mode-projectile");
                Add(followup, "TriggerDerivedSkill").derivedSkill.skillBinding = SkillPassiveField.Bind<SkillGraphBinding>(derived);
                Equip(hero, followup);
                enemy.mData.GetAttributeData("chp").SetValue(30);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "mode-projectile", 0, enemy.mData, false);
                yield return Wait(() => enemy.GetAttributeFloat("chp") < 30, mode + " 派生投射物实测扣血");
                PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);
                var audited = new Object[] { graph, source, derived, feedback };
                int References(Object asset) => AssetCacheManager.Instance.FindOrgObjCache(asset)?.RefCount ?? 0;
                // A reaction lease stays live until the last projectile's hit reaction ends.
                yield return Wait(() => audited.All(asset => References(asset) == 0), mode + " 等待被动、派生与受击图归还");
                Check(audited.Sum(References) == 0, mode + " leakedRefCounts=0");
            }
            var refs = ExitAndRespawn(graph);
            for (int i = 0; i < 4; i++) yield return null;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Check(!refs.entity.IsAlive && !refs.actor.IsAlive, "退出后被动系统仍持有 Entity 或角色");
            Check(GameManager.GetEntityByRuntimeId(refs.old) == null && GameManager.GetEntityByRuntimeId(refs.fresh) != null &&
                PassiveSkillRunner.GetEquippedInfos(refs.fresh, new List<PassiveSkillRunner.EquippedPassiveInfo>()) == 0, "新 RuntimeId 独立");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (WeakReference entity, WeakReference actor, ulong old, ulong fresh) ExitAndRespawn(PassiveSkillGraph graph)
        {
            var actor = Actor("friendly", -8);
            ulong id = actor.mData.RuntimeId;
            Equip(actor, graph);
            var entityRef = new WeakReference(actor.mData); var actorRef = new WeakReference(actor);
            Object.DestroyImmediate(actor.gameObject);
            var fresh = Actor("friendly", -8);
            Check(id != fresh.mData.RuntimeId, "重生必须分配新的 RuntimeId");
            return (entityRef, actorRef, id, fresh.mData.RuntimeId);
        }
    }
}
