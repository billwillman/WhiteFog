using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using ActionNodeData = SoftKitty.Action;
using Object = UnityEngine.Object;
using Timing = SoftKitty.HitReactionSubTiming;

namespace WhiteFog.Tests
{
    [InitializeOnLoad]
    public static class HitReactionRegression
    {
        const string Menu = "Tools/技能工作台/受击系统验证：一键运行受击全链路回归测试";
        const string Key = "WhiteFog.Tests.HitReaction.";
        const string Folder = "Assets/Resources/__HitReactionTestTemp";
        const string RoutingKey = "shared_hit";
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly Stack<IEnumerator> routines = new();
        static readonly List<Object> transient = new();
        static int assertions, frame;
        static double deadline;
        static Scene battle, previous;
        static SkillPresentationLoadMode? previousLoadMode;
        static string error;
        static string Scratch => SessionState.GetString(Key + "scratch", "");
        static bool Running => SessionState.GetBool(Key + "running", false);

        static HitReactionRegression()
        {
            EditorApplication.playModeStateChanged += ModeChanged;
        }

        [MenuItem(Menu)]
        public static void RunFromMenu() => Run();

        [MenuItem(Menu, true)]
        static bool CanRun() => !Running && !EditorApplication.isCompiling &&
            EditorApplication.isPlaying == EditorApplication.isPlayingOrWillChangePlaymode;

        public static void Run()
        {
            if (Running) { Debug.LogWarning("受击系统回归正在运行。"); return; }
            assertions = 0;
            error = null;
            SessionState.SetBool(Key + "running", true);
            SessionState.SetBool(Key + "ownsPlay", !Application.isPlaying);
            SessionState.SetBool(Key + "paused", EditorApplication.isPaused);
            try
            {
                Check(GameSkillPaths.Current, "工程尚未绑定技能路径总配置");
                if (Directory.Exists(Folder) || File.Exists(Folder + ".meta"))
                    throw new IOException("测试资产目录已存在，请检查其归属：" + Folder);
                string folderGuid = AssetDatabase.CreateFolder("Assets/Resources", "__HitReactionTestTemp");
                Check(!string.IsNullOrEmpty(folderGuid) && AssetDatabase.GUIDToAssetPath(folderGuid) == Folder, "创建临时资产目录");
                SessionState.SetString(Key + "folderGuid", folderGuid);
                var scratch = Path.GetFullPath("Library/HitReactionRegression-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(scratch);
                SessionState.SetString(Key + "scratch", scratch);
                editChecks = EditorChecks();
                // A cold main-project import can take longer than the editor's first update.
                deadline = EditorApplication.timeSinceStartup + 120;
                Application.logMessageReceived += OnLog;
                EditorApplication.update += EditTick;
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }

        static IEnumerator editChecks;
        static void EditTick()
        {
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("自动同步测试资产超时");
                if (editChecks.MoveNext()) return;
                EditorApplication.update -= EditTick;
                CreateFixtures();
                if (error != null) throw new InvalidOperationException(error);
                Application.logMessageReceived -= OnLog;
                BuildProgram();
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }

        static void BuildProgram()
        {
            var source = DamageProgramExport.Source(Load<SkillDamageFlow>("Flow.asset"), out _);
            string cs = Path.Combine(Scratch, "Flow.cs");
            File.WriteAllText(cs, source);
            var builder = new AssemblyBuilder(Path.Combine(Scratch, "Fixture.dll"), new[] { cs }) {
                flags = AssemblyBuilderFlags.EditorAssembly,
                additionalReferences = new[] { typeof(SkillDamageFlow).Assembly.Location, typeof(InitializeOnLoadMethodAttribute).Assembly.Location }
            };
            builder.buildFinished += (_, messages) => EditorApplication.delayCall += () =>
            {
                try
                {
                    var errors = messages.Where(m => m.type == CompilerMessageType.Error).ToArray();
                    Check(errors.Length == 0, string.Join("\n", errors.Select(e => e.message)));
                    if (Application.isPlaying) { BeginPlay(); return; }
                    // A settings-only scene can be imported even when the editor has an untitled, dirty scene open.
                    const string scenePath = Folder + "/Battle.unity";
                    File.WriteAllText(scenePath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!29 &1\nOcclusionCullingSettings:\n  m_ObjectHideFlags: 0\n  serializedVersion: 2\n");
                    AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceSynchronousImport);
                    Check(Load<SceneAsset>("Battle.unity"), "导入隔离场景");
                    SessionState.SetString(Key + "start", AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
                    SessionState.SetBool(Key + "restoreStart", true);
                    EditorSceneManager.playModeStartScene = Load<SceneAsset>("Battle.unity");
                    SessionState.SetInt(Key + "count", assertions);
                    EditorApplication.EnterPlaymode();
                }
                catch (Exception e) { Finish(e.ToString()); }
            };
            Check(builder.Build(), "无法启动临时伤害流程 C# 编译");
        }

        static void ModeChanged(PlayModeStateChange change)
        {
            if (!Running) return;
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                assertions = SessionState.GetInt(Key + "count", 0);
                BeginPlay();
            }
            if (change == PlayModeStateChange.ExitingPlayMode && routines.Count != 0)
                EndPlay("运行过程中退出了播放模式", leavingPlay: true);
            if (change == PlayModeStateChange.EnteredEditMode)
                Finish(SessionState.GetString(Key + "result", "运行过程中退出了播放模式"));
        }

        static void BeginPlay()
        {
            try
            {
                previousLoadMode = (SkillPresentationLoadMode?)typeof(GameSkillPaths)
                    .GetField("overrideLoadMode", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                previous = SceneManager.GetActiveScene();
                battle = SceneManager.CreateScene("HitReactionRegression", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
                SceneManager.SetActiveScene(battle);
                EditorApplication.isPaused = false;
                frame = -1;
                deadline = EditorApplication.timeSinceStartup + 120;
                routines.Push(PlayChecks());
                Application.logMessageReceived += OnLog;
                EditorApplication.update += Tick;
            }
            catch (Exception ex) { EndPlay(ex.ToString()); }
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                error ??= message + "\n" + stack;
        }

        static void Tick()
        {
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("受击运行时回归超时");
                if (frame == Time.frameCount) return;
                frame = Time.frameCount;
                if (battle.IsValid() && battle.isLoaded) battle.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                while (routines.Count != 0)
                {
                    var routine = routines.Peek();
                    if (!routine.MoveNext()) { routines.Pop(); (routine as IDisposable)?.Dispose(); continue; }
                    if (routine.Current is IEnumerator nested) { routines.Push(nested); continue; }
                    return;
                }
                EndPlay("");
            }
            catch (Exception ex) { EndPlay(ex.ToString()); }
        }

        static void EndPlay(string result, bool leavingPlay = false)
        {
            AsyncOperation unload = null;
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            try
            {
                while (routines.Count != 0) (routines.Pop() as IDisposable)?.Dispose();
                GameSkillPaths.SetPresentationLoadModeOverride(previousLoadMode);
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (!leavingPlay && battle.IsValid() && battle.isLoaded) unload = SceneManager.UnloadSceneAsync(battle);
                foreach (var obj in transient) if (obj) Object.DestroyImmediate(obj);
                transient.Clear();
            }
            catch (Exception ex) { result += "\n" + ex; }
            SessionState.SetInt(Key + "count", assertions);
            SessionState.SetString(Key + "result", result);
            if (leavingPlay) return;
            void Complete()
            {
                if (SessionState.GetBool(Key + "ownsPlay", false) && Application.isPlaying) EditorApplication.ExitPlaymode();
                else Finish(result);
            }
            if (unload != null && !unload.isDone) unload.completed += _ => Complete();
            else Complete();
        }

        static void Finish(string result)
        {
            EditorApplication.update -= EditTick;
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            (editChecks as IDisposable)?.Dispose();
            editChecks = null;
            try
            {
                if (SessionState.GetBool(Key + "restoreStart", false))
                {
                    string start = SessionState.GetString(Key + "start", "");
                    EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(start) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(start);
                }
                EditorApplication.isPaused = SessionState.GetBool(Key + "paused", false);
                string guid = SessionState.GetString(Key + "folderGuid", "");
                if (guid.Length > 0 && AssetDatabase.AssetPathToGUID(Folder) == guid && !AssetDatabase.DeleteAsset(Folder))
                    throw new IOException("未能清理 " + Folder);
                if (Scratch.Length > 0 && Directory.Exists(Scratch)) Directory.Delete(Scratch, true);
            }
            catch (Exception ex) { result += "\n" + ex; }
            int n = Math.Max(assertions, SessionState.GetInt(Key + "count", 0));
            foreach (string name in new[] { "result", "folderGuid", "scratch", "start" }) SessionState.EraseString(Key + name);
            foreach (string name in new[] { "running", "ownsPlay", "restoreStart", "paused" }) SessionState.EraseBool(Key + name);
            SessionState.EraseInt(Key + "count");
            bool pass = string.IsNullOrEmpty(result);
            if (pass) Debug.Log($"HIT_REGRESSION PASS assertions={n} leakedRefCounts=0");
            else Debug.LogError("HIT_REGRESSION FAIL " + result);
            if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 1);
            else EditorUtility.DisplayDialog("受击系统回归", pass ? $"验证通过，共 {n} 项断言。资源引用已归零。" : "验证失败：\n" + result, "确定");
        }

        static void Check(bool pass, string description)
        {
            if (!pass) throw new InvalidOperationException(description);
            ++assertions;
        }

        static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Fields).GetValue(owner);
        static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name);
        static T Asset<T>(string name) where T : ScriptableObject
        {
            var value = ScriptableObject.CreateInstance<T>();
            if (value is GraphObject graph) graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            AssetDatabase.CreateAsset(value, Folder + "/" + name + ".asset");
            return value;
        }

        static T Memory<T>() where T : GraphObject
        {
            var value = ScriptableObject.CreateInstance<T>();
            value.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            value.useLocalCastRule = true;
            value.localCastRule = new SkillTargetSelection { sceneEnemies = false };
            value.name = typeof(T).Name;
            transient.Add(value);
            return value;
        }

        static ActionNodeData Add(GraphObject graph, string key, ActionNodeData parent = null, float at = 0)
        {
            var node = SkillWorkbench.AddConfiguredAction(graph.RootSet, key, 0, at, parent, isHitReaction: graph is HitReactionGraph);
            graph.InvalidateCompiledGraph();
            return node;
        }

        static void Reject(System.Action check, params string[] evidence)
        {
            try { check(); }
            catch (BuildFailedException e) { Check(evidence.All(s => e.Message.Contains(s)), e.Message); return; }
            throw new InvalidOperationException("构建检查未拒绝：" + string.Join(", ", evidence));
        }

        static HashSet<string> HitReactionBuildErrors()
        {
            try { SkillHitReactionField.CheckBuild(); }
            catch (BuildFailedException e) { return new HashSet<string>(e.Message.Split('\n'), StringComparer.Ordinal); }
            return new HashSet<string>(StringComparer.Ordinal);
        }

        static IEnumerator EditorChecks()
        {
            var projectErrors = HitReactionBuildErrors();
            var reaction = Asset<HitReactionGraph>("Reaction");
            var ordinary = Asset<OriginalSkillGraph>("Ordinary");
            var trigger = Add(ordinary, "TriggerHitReaction");
            trigger.hitReactionKey = RoutingKey;
            Save(ordinary);
            var role = Asset<SkillLibraryCharacter>("Role");
            var slot = new HitReactionSlot { key = RoutingKey, binding = SkillHitReactionField.FromGraph(reaction) };
            role.hitReactionSlots = new[] { slot };
            Save(role);
            string guid = slot.binding.guid;
            Check(!string.IsNullOrEmpty(guid) && SkillHitReactionField.Resolve(slot.binding) == reaction &&
                role.TryFindHitReactionSlot(RoutingKey, out var found) && found == slot &&
                !role.TryFindHitReactionSlot(RoutingKey.ToUpperInvariant(), out _), "角色绑定保留 GUID 并按大小写精确匹配");

            string moved = Folder + "/Moved.asset";
            Check(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(reaction), moved) == "", "移动受击图");
            while (slot.binding.path != moved) yield return null;
            Check(projectErrors.SetEquals(HitReactionBuildErrors()), "移动后有效角色绑定应通过构建校验");
            Check(slot.binding.guid == guid && File.ReadAllText(AssetDatabase.GetAssetPath(role)).Contains(moved),
                "角色受击图路径随 GUID 修复并写回磁盘");
            var replacement = Asset<HitReactionGraph>("Replacement");
            Check(AssetDatabase.DeleteAsset(moved), "删除原受击图");
            Check(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(replacement), moved) == "" &&
                AssetDatabase.AssetPathToGUID(moved) != guid, "同路径替代资产的 GUID 必须独立");
            reaction = replacement;
            Check(!SkillHitReactionField.Resolve(slot.binding), "误绑同路径替代资产");
            Reject(SkillHitReactionField.CheckBuild, AssetDatabase.GetAssetPath(role), RoutingKey, guid);
            slot.binding = SkillHitReactionField.FromGraph(reaction);

            trigger.hitReactionKey = " ";
            Save(ordinary);
            Reject(SkillHitReactionField.CheckBuild, AssetDatabase.GetAssetPath(ordinary), trigger.Uid, "未填写受击 Key");
            trigger.hitReactionKey = RoutingKey;
            Check(new ActionNodeData(trigger).hitReactionKey == RoutingKey, "复制节点遗失受击 Key");
            role.hitReactionSlots = new[] { slot, new HitReactionSlot { key = RoutingKey, ignore = true }, new HitReactionSlot { ignore = true } };
            Reject(SkillHitReactionField.CheckBuild, AssetDatabase.GetAssetPath(role), "重复", "未填写受击 Key");
            role.hitReactionSlots = new[] { slot };
            Save(role);
            Save(ordinary);
            Check(projectErrors.SetEquals(HitReactionBuildErrors()), "修复测试夹具的 Key 后应通过构建校验");

            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Marker", typeof(Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0, 0, 2, .25f));
            AssetDatabase.CreateAsset(clip, Folder + "/Initial.anim");
            var motion = Add(reaction, "Animation").motion;
            motion.clipBinding = SkillAnimationClipField.FromClip(clip);
            Save(reaction);
            Check(AssetDatabase.MoveAsset(Folder + "/Initial.anim", Folder + "/Reaction.anim") == "", "移动受击图中的动画片段");
            while (motion.clipBinding.path != Folder + "/Reaction.anim") yield return null;
            SkillAnimationClipField.CheckBuild();
            var binding = motion.clipBinding;
            Check(SkillAnimationClipField.Resolve(binding) == clip, "受击图动画片段按 GUID 同步路径");
            string originalGuid = binding.guid;
            binding.guid = Guid.NewGuid().ToString("N");
            try { Reject(SkillAnimationClipField.CheckBuild, moved); }
            finally { binding.guid = originalGuid; }

            var condition = Asset<HitReactionConditionAsset>("Condition");
            string outside = AssetDatabase.GenerateUniqueAssetPath("Assets/__HitReactionPlacement");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(outside));
            try
            {
                Check(AssetDatabase.MoveAsset(moved, outside + "/Reaction.asset") == "", "移动图到 Resources 外");
                Check(AssetDatabase.MoveAsset(Folder + "/Condition.asset", outside + "/Condition.asset") == "", "移动条件到 Resources 外");
                Reject(() => new NsLibSkillResourceBuild().OnPreprocessBuild(null), outside + "/Reaction.asset", outside + "/Condition.asset");
                Check(AssetDatabase.MoveAsset(outside + "/Reaction.asset", moved) == "", "恢复受击图");
                Check(AssetDatabase.MoveAsset(outside + "/Condition.asset", Folder + "/Condition.asset") == "", "恢复受击条件");
            }
            finally { AssetDatabase.DeleteAsset(outside); }

            var profile = GameSkillPaths.Current;
            var skills = profile.skillFolder;
            var output = profile.battleOutput;
            var catalog = profile.catalogOutput;
            try
            {
                profile.skillFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(Folder);
                profile.battleOutput = Scratch;
                profile.catalogOutput = "";
                var ids = GameSkillPaths.FindSkills("t:GraphObject");
                Check(ids.Contains(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(ordinary))) &&
                    !ids.Contains(slot.binding.guid), "普通技能查询混入受击图");
                var snap = Asset<SkillProjectileSnap>("Shot");
                snap.settings = new SkillProjectile { speed = 10, hitBoxSize = Vector3.one * .2f, hitTagMode = SkillProjectile.TagMatch.Unrestricted };
                Save(snap);
                Root ProjectileRoot()
                {
                    var root = SkillWorkbench.CreateSkillRoot(0, false);
                    var shot = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0);
                    shot.projectileSnap = snap;
                    return root;
                }
                ordinary.sourceId = 1;
                ordinary.RootSet = ProjectileRoot();
                LocalBattleSkillExport.Export(ordinary);
                string path = Path.Combine(Scratch, "skills/1.js");
                var original = File.ReadAllBytes(path);
                Check(SkillWorkbench.CanAddReactionFeedback(ordinary, ordinary.RootSet.Actions[0]), "投射物接触口缺少受击反馈入口");
                var feedback = Add(ordinary, "TriggerHitReaction", ordinary.RootSet.Actions[0]);
                feedback.hitReactionKey = RoutingKey;
                profile.battleOutput = Path.Combine(Scratch, "wired");
                LocalBattleSkillExport.Export(ordinary);
                string js = File.ReadAllText(Path.Combine(profile.battleOutput, "skills/1.js"));
                var pkg = JsonUtility.FromJson<ExportPackage>(js.Substring(js.IndexOf("] = ", StringComparison.Ordinal) + 4).TrimEnd('\n','\r',';'));
                Check(pkg.graphs?.Length == 1 && pkg.graphs[0].nodes.Any(n => n.id == ordinary.RootSet.Actions[0].Uid),
                    "H5 包未保留普通技能的发射动作");
                foreach (var graph in pkg.graphs)
                {
                    var nodes = new HashSet<string>(graph.nodes.Select(n => n.id));
                    Check(!nodes.Contains(feedback.Uid) && graph.nodes.SelectMany(n => n.inputs.Concat(n.outputs))
                        .SelectMany(p => p.links).All(nodes.Contains), "H5 包中有悬空连线");
                }
                ordinary.RootSet = ProjectileRoot();
                profile.battleOutput = Path.Combine(Scratch, "ordinary");
                LocalBattleSkillExport.Export(ordinary);
                Check(original.SequenceEqual(File.ReadAllBytes(Path.Combine(profile.battleOutput, "skills/1.js"))), "普通技能导出字节发生变化");
            }
            finally { profile.skillFolder = skills; profile.battleOutput = output; profile.catalogOutput = catalog; }
            CheckAuthoringDefaults();
            CheckWallEditors(reaction);
        }

        [Serializable] sealed class ExportPackage { public ExportGraph[] graphs; }
        [Serializable] sealed class ExportGraph { public ExportNode[] nodes; }
        [Serializable] sealed class ExportNode { public string id; public ExportPort[] inputs, outputs; }
        [Serializable] sealed class ExportPort { public string[] links; }

        static void CheckAuthoringDefaults()
        {
            var graph = Memory<HitReactionGraph>();
            var root = graph.RootSet;
            ActionNodeData New(string key, NodeBase after = null, int stage = 0) =>
                SkillWorkbench.AddConfiguredAction(root, key, stage, 0, after, isHitReaction: true);
            EntityType Role(CustomNode node, int port) => root.Entities.Single(e => node.inputPort[port].uid.Contains(e.Uid + "#0")).Type;
            float Value(ActionNodeData node, int port) => root.Variables.Single(v => node.inputPort[port].uid.Contains(v.Uid + "#0")).Constant;
            void Rule(ActionNodeData node, bool contact)
            {
                var r = node.selectionRules;
                Check(r != null && r.sceneEnemies && r.Limit == 1 && r.priorities.Single() is TargetNearest &&
                    r.filters.Count == (contact ? 2 : 1) && r.filters[0] is TargetAlive && (!contact || r.filters[1] is TargetUnhit),
                    node.Uid + " 的受击选目标默认值");
            }

            var wall = New("HitKnockback");
            SkillWorkbench.SetWallCheck(root, wall, true);
            var rootBranch = SkillWorkbench.AddExecutionBranch(root, root, 0);
            var selected = New("SelectTarget", wall);
            var shot = New("Projectile", selected);
            var contactBranch = SkillWorkbench.AddExecutionBranch(root, shot, 0);
            var selectedAfterContact = New("SelectTarget", contactBranch);
            foreach (var type in new[] { typeof(TargetNearest), typeof(TargetListOrder), typeof(TargetUnhit), typeof(TargetUnhitDuringCast) })
            {
                Check(SkillWorkbench.CanAddTargetRule(type, true, false) == (type == typeof(TargetNearest)) &&
                    SkillWorkbench.CanAddTargetRule(type, true, true) == (type != typeof(TargetListOrder)) &&
                    SkillWorkbench.CanAddTargetRule(type, false, false), "选目标规则菜单的适用范围 " + type.Name);
            }
            Rule(New("SelectTarget"), false);
            Rule(selected, false);
            Rule(selectedAfterContact, true);
            var track = New("OriginalSkillVisual", stage: 6);
            track.visualEffect.triggerHit = true;
            track.EnsureArrivalPort();
            var bone = New("BoneHitbox");
            foreach (var (parent, subject, wallHit) in new (NodeBase, EntityType, bool)[] {
                (null, EntityType.Dealer, false), (rootBranch, EntityType.Dealer, false), (wall, EntityType.Dealer, true),
                (selected, EntityType.SelectedTarget, false), (contactBranch, EntityType.Target, false),
                (selectedAfterContact, EntityType.SelectedTarget, false), (track, EntityType.Target, false), (bone, EntityType.Target, false) })
            {
                var other = subject == EntityType.SelectedTarget ? subject : EntityType.Target;
                foreach (var key in new[] { "OverTimeEffect", "Flash", "AttributeChange", "TempAttributeChange", "SetUnitTag",
                    "SkillVital", "CappedHeal", "PlaySound", "Instantiate", "SkillSignal", "CustomData", "SendMessage",
                    "Destroy", "Transform", "Animation", "HitKnockback", "HitBoneTilt", "InterruptHitReaction", "BoneHitbox" })
                    Check(Role(New(key, parent), 1) == subject, key + " 单实体输入 " + parent?.Uid);
                foreach (var key in new[] { "FormulaImpact", "SkillImpact", "Projectile", "Teleport", "Event", "OriginalSkillVisual" })
                {
                    var n = New(key, parent);
                    bool wallDamage = wallHit && (key == "FormulaImpact" || key == "SkillImpact");
                    Check(Role(n, 1) == (wallDamage ? EntityType.Target : key == "Event" ? subject : EntityType.Dealer) &&
                        Role(n, key == "Event" ? 3 : 2) == (wallDamage ? EntityType.Dealer : key == "OriginalSkillVisual" ? subject : other),
                        key + " 双实体输入 " + parent?.Uid);
                }
                var action = New("Flash", parent);
                foreach (var key in new[] { "AttributeValue", "CheckUnitTag", "OverTimeEffect", "EntityAlive", "EntityExist", "Tag", "CustomData",
                    "Distance", "AngleDifference", "HeightDifference", "Raycast", "TagCompare" })
                {
                    var h = SkillWorkbench.AddActionCondition(root, action, key, true);
                    var ports = h.CustomInterface.Elements.Where(f => f.Type == NodeInterfaceElementType.Input_Entity).ToArray();
                    Check(Role(h, ports[0].Index) == (ports.Length == 1 ? subject : EntityType.Dealer) &&
                        (ports.Length == 1 || Role(h, ports[1].Index) == other), key + " 条件角色 " + parent?.Uid);
                }
            }
            Check(Role(New("RedirectProjectile", contactBranch), 1) == EntityType.NextCastTarget &&
                Role(New("RedirectProjectile", selectedAfterContact), 1) == EntityType.SelectedTarget, "续飞目标");
            var clip = New("Animation");
            Check(clip.IntValues[0] == (int)AnimationAction.AnimTypes.SkillMotionBinding &&
                clip.motion.source == SkillMotion.Source.AnimationClip, "新建受击动画默认使用独立片段");
            var handler = SkillWorkbench.AddCondition(root, "AttributeValue", true);
            Check(Role(handler, 0) == EntityType.Dealer && handler.StringValues[0] == "chp", "入口属性条件");
            var buff = SkillWorkbench.AddCondition(root, "OverTimeEffect", true);
            Check(buff.StringValues[0] == (GameManager.OverTimeEffectData.overTimeEffects.FirstOrDefault(e => !string.IsNullOrEmpty(e?.uid))?.uid ?? ""), "入口状态条件");
            var shield = New("SkillVital");
            var transform = New("Transform");
            var temp = New("TempAttributeChange");
            Check(Value(shield, 2) == 20 && shield.FloatValues[0] == 3 && Value(New("SkillImpact"), 3) == 10, "护盾及伤害数值");
            Check(Value(New("PlaySound"), 2) == 1 && Value(transform, 2) == 1 &&
                transform.FloatValues.Skip(6).Take(3).All(v => v == 1), "音量、位移和缩放倍率");
            Check(temp.StringValues[0] == "chp" && temp.FloatValues[0] == 1 && New("AttributeChange").StringValues[0] == "chp", "属性和持续时间");
            Check(New("OriginalSkillVisual", stage: 2).visualEffect.followBone && !track.visualEffect.followBone, "挂点跟随");
            foreach (var parent in new NodeBase[] { null, contactBranch })
            {
                var visual = New("Flash", parent);
                bool contact = parent != null;
                SkillPresentationTargets.SetRuleMode(visual, true, true, SkillWorkbench.AfterProjectileContact(root, visual));
                Rule(visual, contact);
                visual.selectionRules.maxTargets = 3;
                SkillPresentationTargets.SetRuleMode(visual, false);
                SkillPresentationTargets.SetRuleMode(visual, true, true, contact);
                Check(visual.EffectiveSelection.Limit == 3, "切换直接绑定应保留规则");
                Rule(SkillWorkbench.EnableRecipientRule(root, New("OverTimeEffect", parent), 1, true), contact);
            }
            CheckGraphViewSelection();
            var ordinary = Memory<OriginalSkillGraph>();
            var ordinaryRule = Add(ordinary, "SelectTarget").selectionRules;
            Check(!ordinaryRule.sceneEnemies && ordinaryRule.filters.Last() is TargetUnhit &&
                ordinaryRule.priorities.Single() is TargetListOrder, "普通技能选目标兼容");
        }

        static void CheckGraphViewSelection()
        {
            var graph = Memory<HitReactionGraph>();
            var shot = Add(graph, "Projectile");
            var child = Add(graph, "AttributeChange", shot);
            var saved = Add(graph, "SelectTarget");
            saved.selectionRules = new SkillTargetSelection { maxTargets = 3 };
            var window = ScriptableObject.CreateInstance<MasterGraphWindow>();
            try
            {
                window.Show();
                typeof(MasterGraphWindow).GetField("graphObject", Fields).SetValue(window, graph);
                typeof(MasterGraphWindow).GetMethod("CreateElement", Fields).Invoke(window, new object[] { null });
                var view = Field<MasterGraphView>(window, "graphView");
                // Switch the child while its incoming edge still comes from a projectile.
                foreach (var action in new[] { child, shot })
                {
                    var node = (ActionNode)view.NodeDic[action.Uid];
                    node.Q<DropdownField>("Type").value = "SelectTarget";
                    Check(node.data.selectionRules?.sceneEnemies == true && node.data.selectionRules.priorities.Single() is TargetNearest &&
                        node.data.selectionRules.filters.Any(f => f is TargetUnhit) == (node.data == child),
                        $"节点图 {node.data.Uid} 切换后类型 {node.data.ClassName}，范围 {node.data.selectionRules?.sceneEnemies}，条件 {node.data.selectionRules?.filters.Count}");
                }
                Check(!saved.selectionRules.sceneEnemies && saved.selectionRules.Limit == 3 &&
                    saved.selectionRules.priorities.Single() is TargetListOrder, "打开节点图应保留已有规则");
            }
            finally { window.Close(); }
        }

        static void CheckWallEditors(HitReactionGraph reaction)
        {
            var existing = Resources.FindObjectsOfTypeAll<SkillWorkbench>().FirstOrDefault();
            string saved = existing ? EditorJsonUtility.ToJson(existing) : null;
            var selected = Selection.objects;
            var wall = Add(reaction, "HitKnockback");
            SkillWorkbench.SetWallCheck(reaction.RootSet, wall, true);
            var child = Add(reaction, "Flash", wall);
            string wallId = wall.Uid, childId = child.Uid;
            SkillWorkbench.Open(reaction);
            var workbench = EditorWindow.GetWindow<SkillWorkbench>();
            try
            {
                Check(Field<int>(workbench, "page") == SkillWorkbench.HitReactionPage &&
                    Field<HitReactionGraph>(workbench, "reactionGraph") == reaction, "双击受击图路由");
                foreach (bool graphView in new[] { false, true })
                {
                    wall = reaction.RootSet.Actions.Single(a => a.Uid == wallId);
                    string before = JsonUtility.ToJson(reaction.RootSet);
                    Undo.IncrementCurrentGroup();
                    if (graphView)
                    {
                        // Construct a separate window so the user's open graph retains its undo history.
                        var window = ScriptableObject.CreateInstance<MasterGraphWindow>();
                        try
                        {
                            typeof(MasterGraphWindow).GetField("graphObject", Fields).SetValue(window, reaction);
                            typeof(MasterGraphWindow).GetMethod("CreateElement", Fields).Invoke(window, new object[] { null });
                            var node = (ActionNode)Field<MasterGraphView>(window, "graphView").NodeDic[wallId];
                            node.ApplyReactionEdit(() => SkillWorkbench.SetWallCheck(reaction.RootSet, wall, false, node.DisconnectWallOutput));
                            Check(node.output.Count == 0, "节点图仍显示撞墙输出");
                        }
                        finally { Object.DestroyImmediate(window); }
                    }
                    else typeof(SkillWorkbench).GetMethod("Change", Fields).Invoke(workbench, new object[] {
                        (System.Action)(() => SkillWorkbench.SetWallCheck(reaction.RootSet, wall, false)) });
                    Check(wall.outputPort.Count == 0 && reaction.RootSet.Actions.All(a => a.Uid != childId), "关闭撞墙后仍有端口或孤立动作");
                    Undo.FlushUndoRecordObjects();
                    Undo.PerformUndo();
                    Check(JsonUtility.ToJson(reaction.RootSet) == before, "撤销未完整恢复撞墙连线及节点");
                }
            }
            finally
            {
                if (existing) EditorJsonUtility.FromJsonOverwrite(saved, existing); else workbench.Close();
                Selection.objects = selected;
            }
        }

        static SkillFormula Formula(string name, VariableType type, float fallback, string key = "")
        {
            var formula = Asset<SkillFormula>(name);
            var variable = new VariableClass(formula.RootSet) { Type = type, Constant = fallback, VariableUid = key, AttributeKey = key };
            formula.RootSet.Variables.Add(variable);
            if (type == VariableType.Attribute)
            {
                var attacker = new EntityClass(formula.RootSet) { Type = EntityType.Target };
                formula.RootSet.Entities.Add(attacker);
                attacker.outputPort[0].uid.Add(variable.Uid + "#0");
                variable.inputPort[0].uid.Add(attacker.Uid + "#0");
            }
            formula.outputUid = variable.Uid;
            Save(formula);
            return formula;
        }

        static void Save(Object value) { EditorUtility.SetDirty(value); AssetDatabase.SaveAssetIfDirty(value); }
        static SkillMotion Motion() => new SkillMotion { source = SkillMotion.Source.AnimationClip,
            clipBinding = SkillAnimationClipField.FromClip(Load<AnimationClip>("Reaction.anim")) };
        static void Overlay(HitReactionGraph graph, float seconds = .6f)
        {
            graph.entry.reentryPolicy = HitReactionReentryPolicy.AdditiveOverlay;
            graph.entry.overrideDuration = true;
            graph.entry.manualDuration = seconds;
        }

        internal static IDisposable UseFixtureRoles(string folder, string entityUid) => new FixtureRoles(folder, entityUid);

        private sealed class FixtureRoles : IDisposable
        {
            private readonly GameSkillPaths profile = GameSkillPaths.Current;

            internal FixtureRoles(string folder, string entityUid)
            {
                var fixtures = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
                if (!profile || !fixtures) throw new InvalidOperationException("无法索引受击回归的临时角色目录：" + folder);
                var roleFolder = profile.roleFolder;
                try
                {
                    foreach (string guid in GameSkillPaths.Find("t:SkillLibraryCharacter", fixtures))
                        AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(guid)).entityUid = entityUid;
                    profile.roleFolder = fixtures;
                    profile.SyncCharacters();
                }
                finally { profile.roleFolder = roleFolder; }
            }

            public void Dispose()
            {
                if (profile) profile.SyncCharacters();
            }
        }

        static SkillPrefabBinding CreateModel(string name, RuntimeAnimatorController controller = null)
        {
            var model = new GameObject(name);
            try
            {
                if (controller)
                {
                    model.AddComponent<Animator>().runtimeAnimatorController = controller;
                    Child(model.transform, "Spine", Vector3.up);
                }
                return SkillPrefabField.FromPrefab(PrefabUtility.SaveAsPrefabAsset(model, $"{Folder}/{name}.prefab"));
            }
            finally { Object.DestroyImmediate(model); }
        }

        static void CreateRoleFixtures(HitReactionGraph counter)
        {
            AssetDatabase.CreateFolder(Folder, "Roles");
            var a = Load<HitReactionGraph>("HealthLost.asset");
            var b = Load<HitReactionGraph>("ShieldBroken.asset");
            void Role(string name, SkillPrefabBinding model, params HitReactionSlot[] slots)
            {
                var role = ScriptableObject.CreateInstance<SkillLibraryCharacter>();
                role.camp = SkillLibraryCharacter.Camp.Enemy;
                role.enemyPreviewModelBinding = model;
                role.hitReactionSlots = slots;
                AssetDatabase.CreateAsset(role, $"{Folder}/Roles/{name}.asset");
            }
            HitReactionSlot Slot(string key, HitReactionGraph graph) =>
                new HitReactionSlot { key = key, binding = SkillHitReactionField.FromGraph(graph) };
            var defaults = Timings.Select(timing => Slot(timing.ToString(), Load<HitReactionGraph>(timing + ".asset")))
                .Append(Slot(counter.name, counter)).Append(Slot(RoutingKey, a)).ToArray();
            Role("A_Default", CreateModel("RouteA"), defaults);
            Role("B_Other", CreateModel("RouteB"), Slot(RoutingKey, b));
            Role("C_Missing", CreateModel("RouteMissing"));
            Role("D_Ignore", CreateModel("RouteIgnore"), new HitReactionSlot {
                key = RoutingKey, ignore = true, binding = new SkillHitReactionBinding { guid = "invalid-test-guid" }
            });

            var clip = Load<AnimationClip>("Reaction.anim");
            var complete = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/Reaction.controller");
            var states = complete.layers[0].stateMachine;
            states.defaultState = states.AddState("Idle");
            states.defaultState.motion = clip;
            states.AddState("Hit").motion = clip;
            Save(complete);
            var idleOnly = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/IdleOnly.controller");
            var idle = idleOnly.layers[0].stateMachine;
            idle.defaultState = idle.AddState("Idle");
            idle.defaultState.motion = clip;
            Save(idleOnly);
            CreateModel("IdleOnly", idleOnly);
        }

        static void CreateFixtures()
        {
            var flow = Asset<SkillDamageFlow>("Flow");
            var baseValue = Formula("Ten", VariableType.Constant, 10);
            var probability = Formula("Chance", VariableType.DynamicVariable, 1, "chance");
            var crit = Formula("Critical", VariableType.Constant, 1);
            var modified = Formula("AfterCrit", VariableType.DynamicVariable, 0, "hit.isCrit");
            // A successful modifier reads the flag written by markCritical and deals exactly 1 HP.
            flow.stages.Add(new SkillDamageFlow.Stage { id = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = baseValue });
            flow.stages.Add(new SkillDamageFlow.Stage { id = "roll", kind = SkillDamageFlow.Kind.HitChance, formula = probability });
            flow.stages.Add(new SkillDamageFlow.Stage { id = "crit", kind = SkillDamageFlow.Kind.ModifyDamage, conditionChance = crit, formula = modified, markCritical = true });
            flow.stages.Add(new SkillDamageFlow.Stage { id = "guard", kind = SkillDamageFlow.Kind.Shield });
            flow.stages.Add(new SkillDamageFlow.Stage { id = "hp", kind = SkillDamageFlow.Kind.ApplyHealth });
            Save(flow);
            foreach (var timing in Timings)
            {
                var observer = Asset<HitReactionGraph>(timing.ToString());
                Overlay(observer, 2);
                Save(observer);
            }
            foreach (var role in new[] { EntityType.Target, EntityType.Dealer })
            {
                var formula = Formula(role == EntityType.Target ? "Snapshot" : "DealerHp", VariableType.Attribute, 0, "chp");
                formula.RootSet.Entities.Single().Type = role;
                Save(formula);
                var counterFlow = Asset<SkillDamageFlow>("DamageFrom" + role);
                counterFlow.stages.Add(new SkillDamageFlow.Stage { id = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = formula });
                counterFlow.stages.Add(new SkillDamageFlow.Stage { id = "hp", kind = SkillDamageFlow.Kind.ApplyHealth });
                Save(counterFlow);
            }
            var shot = Load<SkillProjectileSnap>("Shot.asset");
            var counter = Asset<HitReactionGraph>("Counter");
            Overlay(counter);
            var launch = Add(counter, "Projectile");
            launch.projectileSnap = shot;
            var contact = Add(counter, "TriggerHitReaction", launch);
            contact.hitReactionKey = counter.name;
            contact.hitReactionMode = HitReactionTriggerMode.Contact;
            Add(counter, "Event", launch).StringValues[0] = "counter-contact";
            Save(counter);
            CreateRoleFixtures(counter);
            var particle = new GameObject("Blade");
            try
            {
                particle.AddComponent<ParticleSystem>();
                PrefabUtility.SaveAsPrefabAsset(particle, Folder + "/Blade.prefab");
            }
            finally { Object.DestroyImmediate(particle); }
            // One second of mono PCM silence. Playback still uses the normal audio loader.
            using (var writer = new BinaryWriter(File.Create(Folder + "/Impact.wav")))
            {
                void FourCC(string id) => writer.Write(System.Text.Encoding.ASCII.GetBytes(id));
                FourCC("RIFF"); writer.Write(16036); FourCC("WAVE"); FourCC("fmt "); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(8000); writer.Write(16000);
                writer.Write((short)2); writer.Write((short)16); FourCC("data"); writer.Write(16000);
                writer.Write(new byte[16000]);
            }
            AssetDatabase.ImportAsset(Folder + "/Impact.wav");
            var media = Asset<HitReactionGraph>("Media");
            Overlay(media, .65f);
            media.entry.conditionAsset = Load<HitReactionConditionAsset>("Condition.asset");
            Add(media, "Animation").motion = Motion();
            var fx = Add(media, "OriginalSkillVisual");
            fx.IntValues[0] = 1;
            fx.visualEffect = new OriginalSkillGraph.EffectCue { followBone = true, followRotation = true, duration = .45f,
                prefabBinding = SkillPrefabField.FromPrefab(Load<GameObject>("Blade.prefab")) };
            var sound = Add(media, "PlaySound");
            sound.audioBinding = new SkillAudioBinding { path = Folder + "/Impact.wav",
                guid = AssetDatabase.AssetPathToGUID(Folder + "/Impact.wav"), clipLength = 1 };
            Save(media);
        }

        static readonly Timing[] Timings = { Timing.HitChancePass, Timing.HitChanceMiss, Timing.ModifyChanceTriggered,
            Timing.ShieldAbsorbedAll, Timing.ShieldBroken, Timing.HealthLost, Timing.LethalHit };
        static string Stage(Timing timing) => timing switch {
            Timing.HitChancePass or Timing.HitChanceMiss => "roll", Timing.ModifyChanceTriggered => "crit",
            Timing.ShieldAbsorbedAll or Timing.ShieldBroken => "guard", _ => "hp" };

        // Every actor uses an independent runtime copy of the same configured MCC template.
        static string template;
        static EntityComponent Actor(float z = 0, bool bip = false)
        {
            var go = new GameObject("Regression actor");
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, battle);
            var anim = go.AddComponent<Animator>();
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var spine = Child(go.transform, bip ? "Bip01 Spine" : "Spine", Vector3.up);
            if (bip) spine.localRotation = Quaternion.Euler(0, 0, 90);
            Child(spine, bip ? "Bip01 Spine1" : "Chest", bip ? Vector3.right : Vector3.up);
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = template;
            var body = go.AddComponent<BoxCollider>();
            body.center = Vector3.up * .85f;
            body.size = new Vector3(.5f, 1.7f, .5f);
            go.AddComponent<DamageReciever>();
            go.SetActive(true);
            actor.SetPosition(Vector3.forward * z, false);
            actor.transform.rotation = Quaternion.identity;
            actor.transform.localScale = Vector3.one;
            actor.mData.SetAttributeValue("chp", actor.mData.GetAttributeFloat("hp"));
            return actor;
        }

        static Transform Child(Transform parent, string name, Vector3 offset)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = offset;
            return child;
        }

        static HitReactionContext Hit(EntityComponent victim, EntityComponent attacker = null) => new HitReactionContext {
            VictimRuntimeId = victim.mData.RuntimeId, AttackerRuntimeId = attacker ? attacker.mData.RuntimeId : 0,
            HitDirection = -victim.transform.forward, HitPoint = victim.transform.position, DamageAmount = HitReactionConditionAsset.MaxHp(victim.mData) * .05f,
            CombatEventSeed = 123, HitSegment = 1, SourceCastVersion = 17
        };

        static ulong Start(HitReactionGraph graph, HitReactionContext hit)
        {
            Check(HitReactionRunner.TryStart(graph, hit, out var run) && run != 0, "受击图启动失败：" + graph.name);
            return run;
        }

        static IEnumerator Until(Func<bool> predicate, string label, float seconds = 4)
        {
            double end = EditorApplication.timeSinceStartup + seconds;
            while (!predicate())
            {
                if (EditorApplication.timeSinceStartup >= end) throw new TimeoutException(label);
                yield return null;
            }
        }

        static IEnumerator Seconds(float n)
        {
            double until = Time.timeAsDouble + n;
            yield return Until(() => Time.timeAsDouble >= until, "等待游戏时间");
        }

        static GraphRuntimeState State(GraphInstance host) => Field<GraphRuntimeState>(host, "mRuntime");
        static T[] InBattle<T>() where T : Component => battle.GetRootGameObjects()
            .SelectMany(go => go.GetComponentsInChildren<T>(true)).ToArray();
        static HitReactionHost[] Hosts(ulong id) => InBattle<HitReactionHost>().Where(h => h.mGraph &&
            State(h).ReactionOwnerId == id && !State(h).CastInterrupted).OrderBy(h => State(h).ReactionRunId).ToArray();
        static void Remove(EntityComponent actor) { if (actor) Object.DestroyImmediate(actor.gameObject); }

        static CombatDamage Cast(GraphObject graph, EntityComponent attacker, EntityComponent victim, float chance = 1)
        {
            var go = new GameObject("Cast " + graph.name);
            SceneManager.MoveGameObjectToScene(go, battle);
            var host = go.AddComponent<CombatDamage>();
            host.enabled = false;
            host.PhysicsDetection = false;
            host.mGraph = graph;
            host.Init();
            host.SetDynamicValue("chance", chance);
            Check(host.TryCastSkill(attacker.mData, victim.mData), "未能施放测试技能 " + graph.name);
            return host;
        }

        static IEnumerator PlayChecks()
        {
            SkillPreviewResources.EnsureInitialized();
            yield return Until(() => !SkillPreviewResources.IsLoading, "初始化战斗资源");
            var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                .FirstOrDefault(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("hp") != null &&
                    e.GetAttributeData("chp") != null && e.GetAttributeFloat("hp") >= 4);
            Check(seed != null, "测试需要一个当前未出场且有 hp、chp 属性的 MCC 角色模板");
            template = seed.uid;
            bool previousMultiple = seed.MultipleInstances;
            int oldRate = Application.targetFrameRate;
            int oldVSync = QualitySettings.vSyncCount;
            try
            {
                using var roles = UseFixtureRoles(Folder + "/Roles", template);
                seed.MultipleInstances = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 90;
                var assembly = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(Scratch, "Fixture.dll")));
                var type = assembly.GetTypes().Single(t => t.IsSubclassOf(typeof(GeneratedDamageProgram)));
                type.GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                var failures = new List<string>();
                var cases = new (string name, IEnumerator test)[] {
                    ("Key routing", KeyRouting()), ("Damage stages", DamageStages(type.FullName)),
                    ("Multi-node reentry", MultiNodeReentry()), ("Reentry and tags", Policies()),
                    ("Reaction selection and impacts", ReactionImpacts()), ("Released counter impacts", ReleasedCounterImpacts()),
                    ("RuntimeId and GC", Lifecycle()), ("Projectiles and snapshot", Projectiles()),
                    ("Actor bindings and follow", BindingLifetime()), ("Moving projectile anchors", MovingAnchors()),
                    ("Rigs and weapon sweep", TiltRigs()), ("Hit lag", LagChannels()), ("Knockback", Knockback()),
                    ("Active cast and lethal hit", CastYieldAndDeath()), ("Animator state restart", AnimatorStateRestart()),
                    ("Model wait and tilt fallback", ModelWaitAndTilt()), ("Async clip auto duration", AsyncClipDuration()),
                    ("Sync references", MediaAudit(SkillPresentationLoadMode.Sync)),
                    ("Async references", MediaAudit(SkillPresentationLoadMode.Async))
                };
                foreach (var item in cases)
                {
                    yield return RunCase(item.name, item.test, failures);
                    SceneManager.SetActiveScene(previous);
                    var unload = SceneManager.UnloadSceneAsync(battle);
                    yield return Until(() => unload.isDone, "测试场景未卸载");
                    battle = SceneManager.CreateScene("HitReactionRegression", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
                    SceneManager.SetActiveScene(battle);
                }
                Check(failures.Count == 0, string.Join("\n", failures));
            }
            finally { seed.MultipleInstances = previousMultiple; Application.targetFrameRate = oldRate; QualitySettings.vSyncCount = oldVSync; }
        }

        static IEnumerator RunCase(string name, IEnumerator test, List<string> failures)
        {
            var pending = new Stack<IEnumerator>();
            pending.Push(test);
            try
            {
                while (pending.Count > 0)
                {
                    try
                    {
                        var current = pending.Peek();
                        if (!current.MoveNext()) { pending.Pop(); (current as IDisposable)?.Dispose(); continue; }
                        if (current.Current is IEnumerator nested) { pending.Push(nested); continue; }
                    }
                    catch (Exception e)
                    {
                        failures.Add(name + " · " + e);
                        Debug.LogWarning("[受击回归] " + failures.Last());
                        yield break;
                    }
                    yield return null;
                }
                Debug.Log("[受击回归] PASS " + name);
            }
            finally { while (pending.Count > 0) (pending.Pop() as IDisposable)?.Dispose(); }
        }

        private sealed class ExpectedErrors : ILogHandler, IDisposable
        {
            private readonly ILogHandler original = Debug.unityLogger.logHandler;
            private readonly string expected;
            internal int Matched { get; private set; }
            internal int Errors { get; private set; }

            internal ExpectedErrors(string expected = null)
            {
                this.expected = expected;
                Debug.unityLogger.logHandler = this;
            }

            public void LogFormat(LogType logType, Object context, string format, params object[] args)
            {
                if (logType == LogType.Error)
                {
                    Errors++;
                    if (expected != null && string.Format(format, args) == expected) { Matched++; return; }
                }
                original.LogFormat(logType, context, format, args);
            }

            public void LogException(Exception exception, Object context) => original.LogException(exception, context);
            public void Dispose() => Debug.unityLogger.logHandler = original;
        }

        static ulong SpawnWithModel(float z, string name)
        {
            var actor = Actor(z);
            var binding = SkillPrefabField.FromPrefab(Load<GameObject>(name + ".prefab"));
            Check(actor.LoadModelPrefab(binding) && actor.ActiveModelInstance, "安装受击路由测试模型 " + name);
            return actor.RegisteredRuntimeId;
        }

        static IEnumerator KeyRouting()
        {
            ulong attacker = Actor().RegisteredRuntimeId;
            ulong a = SpawnWithModel(2, "RouteA"), b = SpawnWithModel(4, "RouteB");
            ulong missing = SpawnWithModel(6, "RouteMissing"), ignored = SpawnWithModel(8, "RouteIgnore");
            Check(GameSkillPaths.Current.FindCharacter(template).name == "A_Default" &&
                GameSkillPaths.Current.FindCharacterForVictim(attacker).name == "A_Default", "没有外观匹配时回退第一份角色配置");
            var skill = Memory<OriginalSkillGraph>();
            skill.name = "Key routing";
            var trigger = Add(skill, "TriggerHitReaction");
            trigger.hitReactionMode = HitReactionTriggerMode.DirectBranch;
            trigger.hitReactionKey = RoutingKey;
            void HitWithSkill(ulong id) => Cast(skill, GameManager.FindEntityInstance(attacker), GameManager.FindEntityInstance(id));
            HitWithSkill(a);
            HitWithSkill(b);
            yield return Until(() => Hosts(a).Length == 1 && Hosts(b).Length == 1, "同 Key 未为两个受击角色派发");
            Check(Hosts(a).Single().mGraph == Load<HitReactionGraph>("HealthLost.asset") &&
                Hosts(b).Single().mGraph == Load<HitReactionGraph>("ShieldBroken.asset"), "共用 entityUid 的角色应按外观路由到各自独立的受击图");

            string label = $"{skill.name} · {trigger.Uid}";
            using (var logs = new ExpectedErrors($"[HitReaction] 角色 'C_Missing' (entityUid='{template}') 未配置受击 Key '{RoutingKey}'（来源：{label}）"))
            {
                HitWithSkill(missing);
                yield return Until(() => logs.Matched > 0, "未配置 Key 时缺少预期的 LogType.Error");
                yield return null;
                Check(logs.Matched == 1 && logs.Errors == 1 && Hosts(missing).Length == 0, "漏配 Key 应报一次精确错误且不启动受击");
            }
            using (var logs = new ExpectedErrors())
            {
                var context = Hit(GameManager.FindEntityInstance(ignored));
                Check(!HitReactionRunner.TryStartByKey(RoutingKey, in context, label, out ulong runId) && runId == 0,
                    "显式忽略的 Key 应静默跳过，并且不尝试加载已损坏的保留绑定");
                HitWithSkill(ignored);
                yield return Seconds(.1f);
                Check(logs.Errors == 0 && Hosts(ignored).Length == 0, "显式忽略的 Key 经技能触发后无错误或受击");
            }
            using (var logs = new ExpectedErrors($"[HitReaction] 受击反馈节点未填写受击 Key（来源：{label}）"))
            {
                var context = Hit(GameManager.FindEntityInstance(a));
                Check(!HitReactionRunner.TryStartByKey(" ", in context, label, out _) && logs.Matched == 1,
                    "空白受击 Key 应在查表前报告配置错误");
                Remove(GameManager.FindEntityInstance(a));
                Check(!HitReactionRunner.TryStartByKey("", in context, label, out _) && logs.Errors == 1,
                    "已注销的受击者不报告漏配错误");
            }
        }

        static IEnumerator DamageStages(string generated)
        {
            var flow = Load<SkillDamageFlow>("Flow.asset");
            var skill = Memory<OriginalSkillGraph>();
            var impact = Add(skill, "FormulaImpact");
            impact.calculation.flow = flow;
            foreach (var timing in Timings)
            {
                var node = Add(skill, "TriggerHitReaction", impact);
                node.hitReactionKey = timing.ToString();
                node.hitReactionMode = HitReactionTriggerMode.Stage;
                node.hitReactionStageId = Stage(timing);
                node.hitReactionTiming = timing;
            }
            var attacker = Actor();
            foreach (var scenario in new (float chance, float shield, float hp, int count, Timing[] expected)[] {
                (0f, 0f, 4f, 1, new[] { Timing.HitChanceMiss }),
                (1f, 2f, 4f, 1, new[] { Timing.HitChancePass, Timing.ModifyChanceTriggered, Timing.ShieldAbsorbedAll }),
                (1f, .5f, 4f, 2, new[] { Timing.HitChancePass, Timing.ModifyChanceTriggered, Timing.ShieldBroken, Timing.HealthLost,
                    Timing.HitChancePass, Timing.ModifyChanceTriggered, Timing.HealthLost }),
                (1f, 0f, 1f, 1, new[] { Timing.HitChancePass, Timing.ModifyChanceTriggered, Timing.HealthLost, Timing.LethalHit }) })
            {
                var (chance, shield, hp, count, expected) = scenario;
                string[] baseline = null;
                foreach (bool compiled in new[] { false, true })
                {
                    flow.generatedType = compiled ? generated : "";
                    Check((flow.GetProgram() != null) == compiled, "伤害执行器选择");
                    impact.Type = count == 1 ? ActionType.Only_Once : ActionType.Multiple_Time;
                    impact.Count = count;
                    impact.Interval = .025f;
                    skill.InvalidateCompiledGraph();
                    var victim = Actor(2);
                    victim.mData.SetAttributeValue("chp", hp);
                    SkillDefence.Shield(victim.mData.GetAttributeData("chp"), shield, 10);
                    var host = Cast(skill, attacker, victim, chance);
                    yield return Seconds(.12f);
                    var runs = Hosts(victim.mData.RuntimeId);
                    var actual = runs.Select(h => h.mGraph.name).ToArray();
                    Check(actual.SequenceEqual(expected.Select(t => t.ToString())), $"结算环节 compiled={compiled} chance={chance} shield={shield}，实际 {string.Join(",", actual)}");
                    var observations = new List<string>();
                    foreach (var run in runs)
                    {
                        var state = State(run);
                        var h = state.ReactionContext;
                        Check(h.AttackerRuntimeId == attacker.mData.RuntimeId && h.VictimRuntimeId == victim.mData.RuntimeId, "通知对象");
                        var t = (Timing)Enum.Parse(typeof(Timing), run.mGraph.name);
                        Check(h.TriggerStageUid == Stage(t) && h.IsCritical == (t != Timing.HitChancePass && t != Timing.HitChanceMiss) &&
                            state.RootState.DynamicVariableDic["hit.isCrit"] == (h.IsCritical ? 1 : 0), "环节标识或暴击标记");
                        observations.Add($"{t}/{h.HitSegment}/{h.IsCritical}/{h.IsLethal}/{h.RawDamage:R}/{h.DamageAmount:R}/{h.ShieldAbsorbed:R}");
                    }
                    float lost = chance == 0 ? 0 : Mathf.Clamp(count - shield, 0, hp);
                    Check(Mathf.Abs(victim.GetAttributeFloat("chp") - (hp - lost)) < 1e-5f, "暴击环节读取 hit.isCrit 后实际扣血");
                    if (compiled) Check(baseline.SequenceEqual(observations), "生成代码和解释器的每段通知不同");
                    else baseline = observations.ToArray();
                    Remove(victim);
                    Object.Destroy(host.gameObject);
                }
            }
            flow.generatedType = "";
            var native = Memory<GraphObject>();
            var direct = Add(native, "TriggerHitReaction");
            direct.hitReactionKey = Timing.HealthLost.ToString();
            direct.hitReactionMode = HitReactionTriggerMode.DirectBranch;
            direct.customStageTag = "native-branch";
            var nativeSkill = Memory<OriginalSkillGraph>();
            var nativeImpact = Add(nativeSkill, "FormulaImpact");
            nativeImpact.calculation.mode = SkillCalculation.Mode.NativeGraph;
            nativeImpact.calculation.nativeGraph = native;
            var target = Actor(2);
            var nativeHost = Cast(nativeSkill, attacker, target);
            yield return Until(() => Hosts(target.mData.RuntimeId).Any(), "原生 MCC 分支未触发");
            Check(State(Hosts(target.mData.RuntimeId).Single()).ReactionContext.TriggerStageUid == "native-branch", "原生图分支上下文");
            Remove(target); Remove(attacker); Object.Destroy(nativeHost.gameObject);
        }

        static IEnumerator MultiNodeReentry()
        {
            var attacker = Actor();
            var victim = Actor(2);
            var skill = Memory<OriginalSkillGraph>();
            var impact = Add(skill, "FormulaImpact");
            impact.calculation.flow = Load<SkillDamageFlow>("Flow.asset");
            var shield = Load<HitReactionGraph>("ShieldBroken.asset");
            var health = Load<HitReactionGraph>("HealthLost.asset");
            var savedShield = shield.entry;
            var savedHealth = health.entry;
            var notices = new List<HitReactionContext>();
            var endings = new List<string>();
            bool Observe(in HitReactionContext hit) { notices.Add(hit); return true; }
            victim.mData.OnBeforeHitReaction += Observe;
            victim.mData.RegisterEntityEventCallback((evt, _, __, ___) =>
            {
                if (evt == "HitReactionEnd" || evt == "AllHitReactionsEnd") endings.Add(evt);
            });
            ulong owner = victim.mData.RuntimeId;
            IEnumerator Strike()
            {
                int count = notices.Count;
                victim.mData.SetAttributeValue("chp", 4);
                SkillDefence.Shield(victim.mData.GetAttributeData("chp"), .5f, 2);
                var host = Cast(skill, attacker, victim);
                yield return Until(() => notices.Count >= count + 2, "并列的破盾与伤血通知");
                Check(notices.Count == count + 2 && notices[count].TriggerStageUid == "guard" && notices[count].DamageAmount == 0 &&
                    notices[count + 1].TriggerStageUid == "hp" && notices[count + 1].DamageAmount == .5f &&
                    victim.GetAttributeFloat("chp") == 3.5f, "两个受击通知未独立携带本环节的数据");
                Object.Destroy(host.gameObject);
            }
            try
            {
                foreach (var graph in new[] { shield, health })
                {
                    graph.entry = new HitReactionEntrySettings { overrideDuration = true, manualDuration = 4, minTriggerInterval = .3f };
                    var trigger = Add(skill, "TriggerHitReaction", impact);
                    trigger.hitReactionKey = graph.name;
                    trigger.hitReactionMode = HitReactionTriggerMode.Stage;
                    trigger.hitReactionTiming = graph == shield ? Timing.ShieldBroken : Timing.HealthLost;
                    trigger.hitReactionStageId = Stage(trigger.hitReactionTiming);
                }
                yield return Strike();
                var first = State(Hosts(owner).Single()).ReactionRunId;
                Check(Hosts(owner).Single().mGraph == shield && endings.Count == 0, "同级伤血通知应受破盾通知的间隔限制");
                yield return Seconds(.31f);
                yield return Strike();
                var second = State(Hosts(owner).Single()).ReactionRunId;
                Check(second != first && HitReactionRunner.IsReactionInterrupted(owner, first) && endings.SequenceEqual(new[] { "HitReactionEnd" }),
                    "过间隔顶替的单图结束通知");
                health.entry.priority++;
                yield return Strike();
                Check(Hosts(owner).Single().mGraph == health && HitReactionRunner.IsReactionInterrupted(owner, second) &&
                    endings.SequenceEqual(new[] { "HitReactionEnd", "HitReactionEnd" }), "同一结算内高优先级伤血通知应立即顶替");
                shield.entry.reentryPolicy = health.entry.reentryPolicy = HitReactionReentryPolicy.IgnoreWhilePlaying;
                var current = State(Hosts(owner).Single()).ReactionRunId;
                yield return Strike();
                Check(State(Hosts(owner).Single()).ReactionRunId == current && endings.Count == 2, "播放中忽略同次结算的两个通知");
                shield.entry.reentryPolicy = health.entry.reentryPolicy = HitReactionReentryPolicy.AdditiveOverlay;
                yield return Strike();
                Check(Hosts(owner).Select(h => h.mGraph).SequenceEqual(new GraphObject[] { health, shield, health }) &&
                    endings.Count == 2, "同一结算中的两个叠加受击应各自保留");
            }
            finally
            {
                shield.entry = savedShield; health.entry = savedHealth;
                Remove(victim); Remove(attacker);
            }
        }

        static IEnumerator Policies()
        {
            var victim = Actor();
            var hit = Hit(victim);
            var graph = Memory<HitReactionGraph>();
            var entry = graph.entry;
            entry.overrideDuration = true;
            entry.manualDuration = 2;
            entry.minTriggerInterval = .08f;
            var ends = new List<(ulong id, HitReactionEndReason reason)>();
            var events = new List<string>();
            void End(ulong owner, ulong id, HitReactionEndReason why) { if (owner == hit.VictimRuntimeId) ends.Add((id, why)); }
            victim.mData.RegisterEntityEventCallback((evt, _, __, ___) => events.Add(evt));
            HitReactionRunner.OnReactionEnded += End;
            try
            {
                var first = Start(graph, hit);
                Check(!HitReactionRunner.TryStart(graph, hit, out _) && ends.Count == 0, "同级间隔内未跳过");
                yield return Seconds(.09f);
                var second = Start(graph, hit);
                entry.priority++;
                var third = Start(graph, hit);
                Check(ends.SequenceEqual(new[] { (first, HitReactionEndReason.InterruptedByHigherReaction),
                    (second, HitReactionEndReason.InterruptedByHigherReaction) }) &&
                    events.SequenceEqual(new[] { "HitReactionEnd", "HitReactionEnd" }), "顶替期间的单图及全部结束事件");
                entry.reentryPolicy = HitReactionReentryPolicy.IgnoreWhilePlaying;
                Check(!HitReactionRunner.TryStart(graph, hit, out _), "播放中应忽略");
                HitReactionRunner.Cancel(hit.VictimRuntimeId, third);
                Check(events.Last() == "AllHitReactionsEnd", "最后实例未发清空事件");
                victim.mData.Tags.Add("external-test");
                entry.scopedReactionTag = "external-test";
                var external = Start(graph, hit);
                HitReactionRunner.Cancel(hit.VictimRuntimeId, external);
                Check(victim.mData.Tags.Contains("external-test"), "外部已有标签被删除");
                entry.reentryPolicy = HitReactionReentryPolicy.AdditiveOverlay;
                entry.scopedReactionTag = "overlay-test";
                var a = Start(graph, hit);
                var b = Start(graph, hit);
                Check(a != b && Hosts(hit.VictimRuntimeId).Length == 2 && victim.mData.Tags.Count(t => t == "overlay-test") == 1, "并存受击和标签计数");
                HitReactionRunner.Cancel(hit.VictimRuntimeId, a);
                Check(victim.mData.Tags.Contains("overlay-test"), "尚有并存受击时标签被删除");
                HitReactionRunner.Cancel(hit.VictimRuntimeId, b);
                Check(!victim.mData.Tags.Contains("overlay-test"), "最后受击结束后标签残留");
            }
            finally { HitReactionRunner.OnReactionEnded -= End; Remove(victim); }
        }

        sealed class Exited
        {
            internal WeakReference<Entity> entity;
            internal WeakReference<EntityComponent> component;
            internal ulong oldId, run, newId;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Exited Respawn(ulong oldId, ulong run)
        {
            var old = GameManager.FindEntityInstance(oldId);
            var refs = new Exited { oldId = oldId, run = run, entity = new WeakReference<Entity>(old.mData),
                component = new WeakReference<EntityComponent>(old) };
            string uid = old.mData.uid;
            Remove(old);
            var next = Actor(3);
            refs.newId = next.mData.RuntimeId;
            Check(next.mData.uid == uid && refs.newId != oldId && GameManager.GetEntityByRuntimeId(oldId) == null, "同模板重生实例隔离");
            return refs;
        }

        static IEnumerator Lifecycle()
        {
            var graph = Memory<HitReactionGraph>();
            Overlay(graph, 3);
            graph.entry.scopedReactionTag = "exit-test";
            Add(graph, "HitBoneTilt").tilt = new HitBoneTiltSettings { duration = 2 };
            Add(graph, "HitLag").lag = new HitLagSettings { holdSeconds = .35f };
            Add(graph, "HitKnockback").knockback = new HitKnockbackSettings { duration = 2, stickToGround = false };
            // Only IDs cross the yield boundary. In particular the iterator never captures the departing actor.
            ulong id = Actor().mData.RuntimeId;
            ulong run = Start(graph, Hit(GameManager.FindEntityInstance(id)));
            yield return Until(() => UnitHitLagDriver.GetTimeScale(id) < 1 && GameManager.FindEntityInstance(id).transform.position.z < 0 &&
                Quaternion.Angle(GameManager.FindEntityInstance(id).transform.Find("Spine").localRotation, Quaternion.identity) > 0, "销毁前未同时进入倾斜、顿帧和击退");
            Check(GameManager.GetEntityByRuntimeId(id).Tags.Contains("exit-test"), "销毁前无 ScopedTag");
            HitReactionEndReason? ended = null;
            void End(ulong owner, ulong n, HitReactionEndReason reason) { if (owner == id && n == run) ended = reason; }
            HitReactionRunner.OnReactionEnded += End;
            Exited refs;
            try { refs = Respawn(id, run); }
            finally { HitReactionRunner.OnReactionEnded -= End; }
            Check(ended == HitReactionEndReason.CancelledByEntityExit && HitReactionRunner.IsReactionInterrupted(id, run) &&
                UnitHitLagDriver.GetTimeScale(id) == 1, "注销当帧未取消旧受击");
            for (int i = 0; i < 4; i++) yield return null;
            var fresh = GameManager.FindEntityInstance(refs.newId);
            Check(Hosts(refs.newId).Length == 0 && !fresh.mData.Tags.Contains("exit-test") &&
                fresh.transform.position == Vector3.forward * 3 && UnitHitLagDriver.GetTimeScale(refs.newId) == 1 &&
                Quaternion.Angle(fresh.transform.Find("Spine").localRotation, Quaternion.identity) == 0, "重生实例继承了旧状态");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Check(!refs.entity.TryGetTarget(out _), "已退出的 Entity 仍被强引用");
            Check(!refs.component.TryGetTarget(out _), "已销毁的 EntityComponent 仍被强引用");
            Remove(fresh);
        }

        static Transform Flying() => InBattle<Transform>().FirstOrDefault(t => t.name == "投射物");
        static OriginalSkillGraph ProjectileSkill(HitReactionGraph reaction)
        {
            var graph = Memory<OriginalSkillGraph>();
            var shot = Add(graph, "Projectile");
            shot.projectileSnap = Load<SkillProjectileSnap>("Shot.asset");
            var contact = Add(graph, "TriggerHitReaction", shot);
            contact.hitReactionMode = HitReactionTriggerMode.Contact;
            contact.hitReactionKey = reaction.name;
            return graph;
        }

        static void ReadAttackerInputs(GraphRuntimeState state, ulong id, float expected)
        {
            var snapshot = state.RootState.AttackerSnapshot;
            Check(snapshot != null && snapshot.DealerId == id && state.ReactionContext.Attacker == null, "离场打击者快照");
            var role = new EntityClass { Type = EntityType.Target };
            state.NodeStates = new NodeRuntimeState[3];
            state.HandlerStates = new HandlerRuntimeState[1];
            state.Hash = 37;
            var value = new VariableClass { Type = VariableType.Attribute, AttributeKey = "chp", NodeIndex = 0 };
            value.inputPort.Add(new PortSetting());
            value.inputPort[0].uid.Add("attacker#0");
            value.inputPort[0].connectedNodes.Add(role);
            Check(value.Value(state) == expected, "VariableClass 未读取打击者快照");
            var handler = new AttributeValueHandler { uid = "chp", logic = AttributeValueHandler.logics.Equal, NodeIndex = 2 };
            handler.inputPort.Add(new PortSetting()); handler.inputPort.Add(new PortSetting());
            handler.inputPort[0].connectedNodes.Add(role);
            handler.inputPort[1].connectedNodes.Add(new VariableClass { Constant = expected, NodeIndex = 1, mType = NodeType.Variable });
            handler.Update(state);
            Check(handler.isActive(state), "AttributeValueHandler 未读取打击者快照");
            var formula = Load<SkillFormula>("Snapshot.asset");
            Check(formula.EvaluateWithAttributes(state.RootState, state.CasterSnapshot) == expected, "SkillFormula 未读取打击者快照");
            var input = new GeneratedDamageProgram.Inputs(new SkillCalculation(), state.RootState, state.CasterSnapshot, null, default, 0, 100);
            Check(input.Attribute(role, "chp") == expected, "GeneratedDamageProgram.Inputs 未读取打击者快照");
        }

        static IEnumerator ReactionImpacts()
        {
            var victim = Actor();
            var attacker = Actor(5);
            var nearest = Actor(1);
            void Camp(EntityComponent actor, string tag)
            {
                actor.mData.Tags.RemoveAll(t => t == "friendly" || t == "hostile");
                actor.mData.Tags.Add(tag);
            }
            Camp(victim, "friendly");
            Camp(nearest, "hostile");
            Camp(attacker, "hostile");
            var graph = Memory<HitReactionGraph>();
            Overlay(graph, 1);
            var selector = Add(graph, "SelectTarget");
            var selectedDamage = Add(graph, "FormulaImpact", selector);
            selectedDamage.calculation.flow = Load<SkillDamageFlow>("DamageFromDealer.asset");
            var visual = Add(graph, "Flash");
            SkillPresentationTargets.SetRuleMode(visual, true, true);
            visual.FloatValues[0] = .5f;
            AddFlashRenderer(nearest);
            var eventNode = Add(graph, "Event");
            eventNode.StringValues[0] = "selected-recipient";
            SkillWorkbench.EnableRecipientRule(graph.RootSet, eventNode, 1, true);
            int notices = 0;
            nearest.mData.RegisterEntityEventCallback((name, _, __, ___) => { if (name == "selected-recipient") notices++; });
            victim.mData.SetAttributeValue("chp", 7);
            nearest.mData.SetAttributeValue("chp", 34);
            attacker.mData.SetAttributeValue("chp", 31);
            var hit = Hit(victim, attacker);
            hit.AttackerSnapshot = SkillAttributeSnapshot.Capture(attacker.mData);
            var id = Start(graph, hit);
            yield return Until(() => nearest.GetAttributeFloat("chp") == 27 && notices == 1 &&
                nearest.GetComponent<UnitFlash>()?.ActiveSlotCount > 0, "三种默认选目标入口应选择最近敌人");
            Check(attacker.GetAttributeFloat("chp") == 31 && victim.GetAttributeFloat("chp") == 7, "选中者独立于原打击者");
            HitReactionRunner.Cancel(hit.VictimRuntimeId, id);

            foreach (string key in new[] { "FormulaImpact", "SkillImpact" })
            {
                var counter = Memory<HitReactionGraph>();
                Overlay(counter, 1);
                var node = Add(counter, key, at: .1f);
                if (key == "FormulaImpact")
                {
                    node.calculation.flow = Load<SkillDamageFlow>("DamageFromDealer.asset");
                    var feedback = Add(counter, "TriggerHitReaction", node);
                    feedback.hitReactionMode = HitReactionTriggerMode.Stage;
                    feedback.hitReactionStageId = "hp";
                    feedback.hitReactionTiming = Timing.HealthLost;
                    feedback.hitReactionKey = Timing.HealthLost.ToString();
                }
                else
                {
                    var power = counter.RootSet.Variables.Single(v => node.inputPort[3].uid.Contains(v.Uid + "#0"));
                    power.Type = VariableType.Attribute;
                    power.AttributeKey = "chp";
                    var role = counter.RootSet.Entities.Single(e => node.inputPort[1].uid.Contains(e.Uid + "#0"));
                    role.outputPort[0].uid.Add(power.Uid + "#0");
                    power.inputPort[0].uid.Add(role.Uid + "#0");
                }
                victim.mData.SetAttributeValue("chp", 7);
                attacker.mData.SetAttributeValue("chp", 31);
                id = Start(counter, hit);
                victim.mData.SetAttributeValue("chp", 19);
                yield return Until(() => attacker.GetAttributeFloat("chp") == 24, key + " 反伤须从受击者出手时的快照扣血");
                Check(victim.GetAttributeFloat("chp") == 19, "反伤误伤自身");
                if (key == "FormulaImpact")
                {
                    var derived = State(Hosts(attacker.mData.RuntimeId).Single()).ReactionContext;
                    Check(derived.ReactionDepth == hit.ReactionDepth + 1 && derived.AttackerRuntimeId == victim.mData.RuntimeId &&
                        derived.AttackerSnapshot.GetAttribute("chp") == 7, "直接反伤派生深度与施放者快照");
                }
                HitReactionRunner.Cancel(hit.VictimRuntimeId, id);
                id = Start(counter, hit);
                HitReactionRunner.Cancel(hit.VictimRuntimeId, id);
                yield return Seconds(.16f);
                Check(attacker.GetAttributeFloat("chp") == 24, key + " 直接反伤在释放前被打断");
            }

            var live = Memory<HitReactionGraph>();
            Overlay(live, 1);
            var liveImpact = Add(live, "FormulaImpact", at: .1f);
            liveImpact.calculation.flow = Load<SkillDamageFlow>("DamageFromTarget.asset");
            attacker.mData.SetAttributeValue("chp", 12);
            hit.AttackerSnapshot = SkillAttributeSnapshot.Capture(attacker.mData);
            id = Start(live, hit);
            attacker.mData.SetAttributeValue("chp", 29);
            yield return Until(() => attacker.GetAttributeFloat("chp") == 0, "反伤公式的 Target 应读取结算时生命");
            HitReactionRunner.Cancel(hit.VictimRuntimeId, id);
            Remove(attacker);

            var wall = Memory<HitReactionGraph>();
            Overlay(wall, 1);
            var knock = Add(wall, "HitKnockback");
            knock.knockback = new HitKnockbackSettings { duration = .22f, stickToGround = false };
            SkillWorkbench.SetWallCheck(wall.RootSet, knock, true);
            var wallDamage = Add(wall, "FormulaImpact", knock);
            wallDamage.calculation.flow = Load<SkillDamageFlow>("DamageFromDealer.asset");
            var wallPower = Add(wall, "SkillImpact", knock);
            var powerInput = wall.RootSet.Variables.Single(v => wallPower.inputPort[3].uid.Contains(v.Uid + "#0"));
            powerInput.Type = VariableType.Attribute;
            powerInput.AttributeKey = "chp";
            var dealer = new EntityClass(wall.RootSet) { Type = EntityType.Dealer };
            wall.RootSet.Entities.Add(dealer);
            dealer.outputPort[0].uid.Add(powerInput.Uid + "#0");
            powerInput.inputPort[0].uid.Add(dealer.Uid + "#0");
            var obstacle = new GameObject("Counter wall");
            SceneManager.MoveGameObjectToScene(obstacle, battle);
            obstacle.transform.position = new Vector3(0, 1, -.52f);
            obstacle.AddComponent<BoxCollider>().size = new Vector3(2, 2, .1f);
            Physics.SyncTransforms();
            victim.mData.SetAttributeValue("chp", 40);
            Check(GameManager.GetEntityByRuntimeId(hit.AttackerRuntimeId) == null, "原打击者应已注销");
            Start(wall, hit);
            yield return Until(() => victim.GetAttributeFloat("chp") == 16, "撞墙的两种结算须各使用退场打击者的 12 点快照");
        }

        static IEnumerator ReleasedCounterImpacts()
        {
            foreach (var key in new[] { "FormulaImpact", "SkillImpact" })
            {
                var victim = Actor();
                var attacker = Actor(4);
                victim.mData.SetAttributeValue("chp", 7);
                attacker.mData.SetAttributeValue("chp", 31);
                var graph = Memory<HitReactionGraph>();
                Overlay(graph, 1);
                var node = Add(graph, key);
                node.projectileSnap = Load<SkillProjectileSnap>("Shot.asset");
                node.IntValues[0] = (int)SkillPlayback.Style.Projectile;
                if (key == "FormulaImpact")
                {
                    node.calculation.flow = Load<SkillDamageFlow>("DamageFromDealer.asset");
                    var feedback = Add(graph, "TriggerHitReaction", node);
                    feedback.hitReactionMode = HitReactionTriggerMode.Stage;
                    feedback.hitReactionStageId = "hp";
                    feedback.hitReactionTiming = Timing.HealthLost;
                    feedback.hitReactionKey = Timing.HealthLost.ToString();
                }
                var hit = Hit(victim, attacker);
                hit.AttackerSnapshot = SkillAttributeSnapshot.Capture(attacker.mData);
                var run = Start(graph, hit);
                yield return Until(() => Flying(), key + " 反击未发射");
                HitReactionRunner.Cancel(hit.VictimRuntimeId, run);
                Remove(victim);
                yield return Until(() => attacker.GetAttributeFloat("chp") == (key == "FormulaImpact" ? 24 : 21),
                    key + " 已释放反击未在受击者退场后结算");
                if (key == "FormulaImpact")
                {
                    var derived = State(Hosts(attacker.mData.RuntimeId).Single()).ReactionContext;
                    Check(derived.ReactionDepth == 1 && derived.AttackerSnapshot.DealerId == hit.VictimRuntimeId,
                        "反击投射物离手和到达时应只增加一次派生深度");
                }
                Remove(attacker);
                yield return null;
            }
        }

        static IEnumerator BindingLifetime()
        {
            var actor = Actor();
            var root = Child(actor.transform, "root", Vector3.up);
            var rig = Child(actor.transform, "Rig", Vector3.zero);
            var bindings = SkillActorBindings.For(actor);
            Check(bindings.Anchor(null) == root && bindings.Anchor("missing") == root, "空挂点和缺失挂点回退");
            var socket = Child(rig, "mount", Vector3.right);
            Check(bindings.Anchor("mount") == socket, "模型晚到后应能取得新挂点");
            var box = socket.gameObject.AddComponent<BoxCollider>();
            box.enabled = false;
            bindings.RememberBox(box);
            int boxId = box.GetInstanceID();
            var prefab = SkillPrefabField.FromPrefab(Load<GameObject>("Blade.prefab"));
            Check(prefab.TryGetAddress(out string address), "跟随特效资源地址");
            var slot = SkillOwnedPrefabSlot.Create(actor.ResourceLoader, null, "Follow", address, CombatClock.Now(), false,
                beforeBegin: s => s.BindActorFollow(new SkillEntityHandle(actor), "mount"));
            yield return Until(() => slot && slot.Instance && slot.transform.position == socket.position, "初次绑定跟随特效");
            int revision = bindings.Revision;
            for (int i = 0; i < 120; i++)
            {
                socket.localPosition += Vector3.right * .01f;
                if (bindings.Anchor("mount") != socket || bindings.Anchor("missing") != root ||
                    bindings.FindBox(boxId) != box || bindings.Revision != revision)
                    throw new InvalidOperationException("稳定层级重复解析挂点或丢失命中盒");
            }
            yield return Until(() => slot.transform.position == socket.position, "命中挂点位置必须实时更新");
            // Keep the actor's direct child count unchanged. A detached limb is still a live Unity object.
            rig.SetParent(null);
            var replacement = Child(actor.transform, "Rig", Vector3.zero);
            var next = Child(replacement, "mount", Vector3.left);
            var nextBox = next.gameObject.AddComponent<BoxCollider>();
            nextBox.enabled = false;
            Check(!bindings.FindBox(boxId), "旧命中窗口不得借用同名新命中盒");
            yield return Until(() => slot.transform.position == next.position, "更换模型后特效仍跟随旧骨骼");
            bindings.RememberBox(nextBox);
            Check(bindings.FindBox(nextBox.GetInstanceID()) == nextBox, "新窗口未找到替换后的命中盒");
            replacement.gameObject.SetActive(false);
            Check(bindings.Anchor("mount") == root && !bindings.FindBox(nextBox.GetInstanceID()), "失活骨骼仍可用");
            replacement.gameObject.SetActive(true);
            Check(bindings.Anchor("mount") == next, "复用模型未重新解析挂点");
            var alternate = Child(actor.transform, "Alternate", Vector3.zero);
            var alternateMount = Child(alternate, "mount", Vector3.forward);
            alternate.gameObject.SetActive(false);
            Check(SkillActorBindings.For(actor).Anchor("mount") == next, "命中停用的同名挂点");
            replacement.gameObject.SetActive(false);
            alternate.gameObject.SetActive(true);
            Check(bindings.Anchor("mount") == alternateMount, "切换外观后仍使用旧挂点");
            replacement.gameObject.SetActive(true);
            var pooled = new SkillEntityHandle(actor);
            GameManager.RemoveEntityInstance(actor.uid, actor);
            GameManager.SetEntityInstance(actor.uid, actor);
            Check(!pooled.Actor && actor.RegisteredRuntimeId != 0 && pooled.Id != actor.RegisteredRuntimeId &&
                !SkillActorBindings.For(actor).FindBox(nextBox.GetInstanceID()), "复用同一角色对象仍保留旧命中窗口");
            var previous = new SkillEntityHandle(actor);
            Remove(actor);
            var reborn = Actor();
            Check(!previous.Actor && reborn.RegisteredRuntimeId != previous.Id, "旧绑定转移给同模板新实例");
            if (slot) slot.DisposeSlot();
        }

        static IEnumerator MovingAnchors()
        {
            var caster = Actor();
            var target = Actor(6);
            var mount = Child(caster.transform, "muzzle", Vector3.up);
            Child(target.transform, "impact", Vector3.up);
            var graph = Memory<OriginalSkillGraph>();
            var shot = Add(graph, "Projectile");
            var snap = ScriptableObject.CreateInstance<SkillProjectileSnap>();
            transient.Add(snap);
            shot.projectileSnap = snap;
            snap.settings = new SkillProjectile { launchBone = "muzzle", targetBone = "impact",
                path = SkillProjectile.FlightPath.FollowTarget, speed = 10, hitBoxSize = Vector3.one * .2f,
                hitTagMode = SkillProjectile.TagMatch.Unrestricted };
            int contacts = 0;
            var contact = Add(graph, "Event", shot);
            contact.StringValues[0] = "tracking-contact";
            void Observe(string name, float _, Entity __, bool ___) { if (name == "tracking-contact") contacts++; }
            caster.mData.RegisterEntityEventCallback(Observe);
            target.mData.RegisterEntityEventCallback(Observe);
            var damage = Add(graph, "AttributeChange", shot);
            SkillWorkbench.BindEntityRole(graph.RootSet, damage, 1, EntityType.Target);
            damage.StringValues[0] = "chp";
            damage.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
            SkillWorkbench.BindConstantVariable(graph.RootSet, damage, 2, 3f);
            target.mData.SetAttributeValue("chp", 20);
            float before = caster.mData.GetAttributeFloat("chp");
            Cast(graph, caster, target);
            yield return Until(() => Flying(), "追踪弹未发射");
            target.SetPosition(target.transform.position + Vector3.right * 2, false);
            yield return Until(() => Flying() && Flying().position.x > .05f, "追踪弹没有转向横移后的挂点");
            var flight = Flying();
            Vector3 last = flight.position;
            yield return Until(() => {
                if (!flight) return true;
                last = flight.position;
                return false;
            }, "追踪弹未结束");
            // The contact graph can settle on a later scheduler update than the flight's disposal.
            yield return Until(() => contacts > 0 && target.mData.GetAttributeFloat("chp") != 20,
                "横移目标的接触或结算未执行");
            Check(contacts == 1, $"追踪弹接触 {contacts} 次，最后位置 {last}，目标 {target.transform.position}");
            float after = target.mData.GetAttributeFloat("chp");
            Check(after == 17 && caster.mData.GetAttributeFloat("chp") == before,
                $"移动目标应只扣血一次，目标 20 → {after}，施放者 {before} → {caster.mData.GetAttributeFloat("chp")}");

            var orbit = Memory<OriginalSkillGraph>();
            var circle = Add(orbit, "Projectile");
            var orbitSnap = ScriptableObject.CreateInstance<SkillProjectileSnap>();
            transient.Add(orbitSnap);
            circle.projectileSnap = orbitSnap;
            orbitSnap.settings = new SkillProjectile { launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                launchBone = "muzzle", orbitRadius = 2f, orbitAngularSpeed = 360f, flightSeconds = 1f };
            Cast(orbit, caster, target);
            yield return Until(() => Flying(), "环绕弹未发射");
            mount.localPosition += Vector3.up * 2;
            yield return Until(() => Flying() && Mathf.Abs(Vector3.Distance(Flying().position, mount.position) - 2f) < .01f &&
                Mathf.Abs(Flying().position.y - mount.position.y) < .01f, "环绕弹未跟随移动挂点");
        }

        static IEnumerator Projectiles()
        {
            var attacker = Actor();
            var victim = Actor(4);
            var reaction = Load<HitReactionGraph>("HealthLost.asset");
            var skill = ProjectileSkill(reaction);
            attacker.mData.SetAttributeValue("chp", 37);
            var cast = Cast(skill, attacker, victim);
            yield return Until(() => Flying(), "打击者退场前未发射");
            ulong id = attacker.mData.RuntimeId;
            attacker.mData.SetAttributeValue("chp", 0);
            attacker.mData.AvailableForInteraction = false;
            Remove(attacker);
            Check(GameManager.GetEntityByRuntimeId(id) == null, "离场打击者仍可查");
            yield return Until(() => Hosts(victim.mData.RuntimeId).Length == 1, "在途投射物未在发射者退场后命中");
            ReadAttackerInputs(State(Hosts(victim.mData.RuntimeId).Single()), id, 37);
            Remove(victim);
            Object.Destroy(cast.gameObject);
            yield return null;

            var a = Actor();
            var b = Actor(4);
            var seen = new List<(ulong victim, ulong attacker, int depth)>();
            int contacts = 0;
            bool Observe(in HitReactionContext hit)
            {
                seen.Add((hit.VictimRuntimeId, hit.AttackerRuntimeId, hit.ReactionDepth)); return true;
            }
            void Contact(string evt, float _, Entity __, bool ___) { if (evt == "counter-contact") contacts++; }
            a.mData.RegisterEntityEventCallback(Contact); b.mData.RegisterEntityEventCallback(Contact);
            a.mData.OnBeforeHitReaction += Observe; b.mData.OnBeforeHitReaction += Observe;
            var counter = Load<HitReactionGraph>("Counter.asset");
            int oldDepth = GameSkillPaths.Current.maxReactionChainDepth;
            try
            {
                GameSkillPaths.Current.maxReactionChainDepth = 2;
                var firstShot = Cast(ProjectileSkill(counter), a, b);
                yield return Until(() => seen.Count == 1 && Hosts(b.mData.RuntimeId).Length == 1 && InBattle<Transform>().Any(t =>
                    t.name == "投射物" && t.position.z > 2 && Vector3.Dot(t.forward, Vector3.back) > .9f), "第一次反击未离手");
                var old = State(Hosts(b.mData.RuntimeId).Single()).ReactionRunId;
                HitReactionRunner.Cancel(b.mData.RuntimeId, old);
                yield return Until(() => contacts == 3, "反击投射物未命中三次");
                yield return Seconds(.5f);
                ulong aid = a.mData.RuntimeId, bid = b.mData.RuntimeId;
                Check(seen.SequenceEqual(new[] { (bid, aid, 0), (aid, bid, 1), (bid, aid, 2) }) && contacts == 3 && !Flying(),
                    "深度 3 命中必须到达，但不能开始第四个受击图");
                Object.Destroy(firstShot.gameObject);
            }
            finally { GameSkillPaths.Current.maxReactionChainDepth = oldDepth; Remove(a); Remove(b); }
        }

        // Collect the exact positions passed to the live BoneHitbox sweep. Forward to its original
        // physics callback so the measurement does not replace collision or alter the window lifetime.
        sealed class SweepSamples
        {
            internal readonly List<Vector3> points = new();
            Delegate original;
            bool Observe(Vector3 from, Vector3 to, Quaternion rotation, Vector3 size)
            {
                points.Add(from); points.Add(to);
                return (bool)original.DynamicInvoke(from, to, rotation, size);
            }
            internal void Attach(IEnumerator window)
            {
                var field = window.GetType().GetField("sweep", Fields);
                original = (Delegate)field.GetValue(window);
                field.SetValue(window, Delegate.CreateDelegate(field.FieldType, this, GetType().GetMethod("Observe", Fields)));
            }
        }

        static IEnumerator TiltRigs()
        {
            foreach (bool bip in new[] { false, true })
            {
                var actor = Actor(0, bip);
                var spine = actor.transform.Find(bip ? "Bip01 Spine" : "Spine");
                var chest = spine.GetChild(0);
                if (!bip) BuildHumanoid(actor, spine, chest);
                actor.SkillAnimator.speed = 0;
                Quaternion rest = spine.localRotation, chestRest = chest.localRotation;
                Vector3 up = bip ? chest.right : chest.up;
                var graph = Memory<HitReactionGraph>();
                Overlay(graph, .35f);
                Add(graph, "HitBoneTilt").tilt = new HitBoneTiltSettings { duration = .28f };
                var blade = Child(chest, "BladeBox", Vector3.forward + Vector3.up * .4f).gameObject.AddComponent<BoxCollider>();
                blade.enabled = false;
                var skill = Memory<OriginalSkillGraph>();
                var window = Add(skill, "BoneHitbox");
                window.boneHitbox = new SkillBoneHitbox { hasBox = true, boxRelativePath = "BladeBox", seconds = .23f };
                Add(skill, "Flash", window);
                var control = Actor(0, bip);
                var controlSpine = control.transform.Find(bip ? "Bip01 Spine" : "Spine");
                var controlChest = controlSpine.GetChild(0);
                if (!bip) BuildHumanoid(control, controlSpine, controlChest);
                control.SkillAnimator.speed = 0;
                var controlBlade = Child(controlChest, "BladeBox", blade.transform.localPosition).gameObject.AddComponent<BoxCollider>();
                controlBlade.enabled = false;
                var distant = Actor(7);
                var samples = new SweepSamples();
                var controlSamples = new SweepSamples();
                var cast = Cast(skill, actor, distant);
                var controlCast = Cast(skill, control, distant);
                var playback = SkillPlayback.On(cast);
                var controlPlayback = SkillPlayback.On(controlCast);
                yield return Until(() => Field<List<IEnumerator>>(playback, "afterAnimation")?.Count > 0 &&
                    Field<List<IEnumerator>>(controlPlayback, "afterAnimation")?.Count > 0, "实时骨骼盒未开启");
                samples.Attach(Field<List<IEnumerator>>(playback, "afterAnimation").Single());
                controlSamples.Attach(Field<List<IEnumerator>>(controlPlayback, "afterAnimation").Single());
                Vector3 bladeOrigin = blade.transform.localPosition;
                float maxLateral = 0, minDot = float.MaxValue;
                var hit = Hit(actor);
                ulong run = Start(graph, hit);
                int tiltedFrames = 0;
                while (!HitReactionRunner.IsReactionInterrupted(hit.VictimRuntimeId, run))
                {
                    Vector3 delta = (bip ? chest.right : chest.up) - up;
                    if (delta.sqrMagnitude > .00001f)
                    {
                        minDot = Mathf.Min(minDot, Vector3.Dot(delta, hit.HitDirection));
                        maxLateral = Mathf.Max(maxLateral, Mathf.Abs(delta.x));
                        tiltedFrames++;
                    }
                    blade.transform.localPosition = controlBlade.transform.localPosition =
                        bladeOrigin + Vector3.right * (.18f * Mathf.Sin(tiltedFrames * .3f));
                    yield return null;
                }
                Check(tiltedFrames >= 2 && samples.points.Count >= 4, "微倾与真实武器扫掠未跨多帧重叠");
                Check(samples.points.Count == controlSamples.points.Count &&
                    controlSamples.points.Any(p => Vector3.Distance(p, controlSamples.points[0]) > .05f), "对照武器盒没有扫掠轨迹");
                float deviation = samples.points.Zip(controlSamples.points, Vector3.Distance).Max();
                Check(deviation < 1e-4f, $"微倾污染实时武器扫掠，最大偏差 {deviation:R}");
                Check(Quaternion.Angle(rest, spine.localRotation) == 0f && Quaternion.Angle(chestRest, chest.localRotation) == 0f,
                    "暂停 Animator 后未精确恢复骨骼旋转");
                Object.Destroy(cast.gameObject); Object.Destroy(controlCast.gameObject);
                Remove(distant); Remove(control); Remove(actor);
                Check(minDot > 0 && maxLateral < 1e-4f, $"骨骼微倾方向或扭转 bip={bip} 最小退向投影={minDot:F6} 最大横向偏移={maxLateral:F6}");
            }
        }

        static void BuildHumanoid(EntityComponent actor, Transform spine, Transform chest)
        {
            var hips = Child(actor.transform, "Hips", Vector3.up);
            spine.SetParent(hips, false); spine.localPosition = Vector3.up * .22f; chest.localPosition = Vector3.up * .22f;
            var bones = new List<Transform> { hips, spine, chest, Child(chest, "Head", Vector3.up * .34f) };
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "Left" : "Right";
                Transform Bone(Transform parent, string name, Vector3 offset)
                {
                    var t = Child(parent, side + name, offset); bones.Add(t); return t;
                }
                var thigh = Bone(hips, "UpperLeg", Vector3.right * sign * .12f);
                var shin = Bone(thigh, "LowerLeg", Vector3.down * .42f);
                Bone(shin, "Foot", Vector3.down * .42f + Vector3.forward * .04f);
                var arm = Bone(chest, "UpperArm", new Vector3(sign * .18f, .14f, 0));
                var lower = Bone(arm, "LowerArm", Vector3.right * sign * .28f);
                Bone(lower, "Hand", Vector3.right * sign * .26f);
            }
            var avatar = AvatarBuilder.BuildHumanAvatar(actor.gameObject, new HumanDescription {
                human = bones.Select(t => new HumanBone { humanName = HumanTrait.BoneName[(int)Enum.Parse(typeof(HumanBodyBones), t.name)],
                    boneName = t.name, limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = actor.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone { name = t.name, position = t.localPosition,
                    rotation = t.localRotation, scale = t.localScale }).ToArray(),
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f, armStretch = .05f, legStretch = .05f
            });
            transient.Add(avatar);
            actor.SkillAnimator.avatar = avatar;
            Check(avatar.isValid && actor.SkillAnimator.isHuman && actor.SkillAnimator.GetBoneTransform(HumanBodyBones.Chest) == chest, "人形 Avatar 映射");
        }

        static IEnumerator LagChannels()
        {
            var actor = Actor();
            var victim = Actor(2);
            var distant = Actor(15);
            ulong id = actor.mData.RuntimeId;
            var flyingCast = Cast(ProjectileSkill(Load<HitReactionGraph>("HealthLost.asset")), actor, distant);
            yield return Until(() => Flying(), "独立投射物未发射");
            var flight = Flying();

            const float windowSeconds = .25f;
            var skill = Memory<OriginalSkillGraph>();
            var animation = Add(skill, "Animation");
            animation.motion = Motion();
            var bone = Add(skill, "BoneHitbox", at: .04f);
            bone.boneHitbox = new SkillBoneHitbox { seconds = windowSeconds };
            bone.socketBake = new SkillSocketBake { enabled = true, tracks = new[] { new SkillSocketBake.Track {
                sourceUid = animation.Uid, useMotionClock = true, duration = 2,
                samples = new[] { new SkillSocketBake.Sample { position = Vector3.up * 8, rotation = Quaternion.identity, size = Vector3.one } }
            } } };
            Add(skill, "Flash", bone);
            var delayed = Add(skill, "Event", at: windowSeconds);
            delayed.StringValues[0] = "timed-action";
            double actionAt = 0;
            victim.mData.RegisterEntityEventCallback((evt, _, __, ___) => { if (evt == "timed-action") actionAt = Time.timeAsDouble; });
            double castAt = Time.timeAsDouble;
            var host = Cast(skill, actor, victim);
            var playback = SkillPlayback.On(host);
            yield return Until(() => Field<List<IEnumerator>>(playback, "afterAnimation")?.Count == 1, "已烘焙的扫掠窗口未启动");
            var windows = Field<List<IEnumerator>>(playback, "afterAnimation");
            var state = Field<GraphRuntimeState>(windows[0], "state");
            var played = state.socketMotions[id];
            double socketStart = played.started;
            double windowAt = Time.timeAsDouble;
            var clip = actor.SkillAnimator.GetComponent<SkillClipPlayer>();
            Check(clip && clip.IsPlayingOrLoading && bone.socketBake.enabled, "主动出招片段和挂点烘焙");
            var prefab = SkillPrefabField.FromPrefab(Load<GameObject>("Blade.prefab"));
            Check(prefab.TryGetAddress(out var address), "刀光资源地址");
            var slot = SkillOwnedPrefabSlot.Create(actor.ResourceLoader, actor.transform, "Blade", address, CombatClock.Now(), true, .23f);
            var particles = slot.GetComponentInChildren<ParticleSystem>();
            double initialExpiry = Field<double>(slot, "expireAt");
            var reaction = Memory<HitReactionGraph>();
            Overlay(reaction, .4f);
            var node = Add(reaction, "HitLag");
            node.lag = new HitLagSettings { scope = HitLagSettings.Scope.VictimAndAttacker, holdSeconds = .18f, recoverSeconds = .13f };
            var hit = Hit(victim, actor);
            double releaseAt = 0, closedAt = 0;
            playback.ScheduleReleases(state, actor.mData, windowSeconds, 1, 0, () => releaseAt = Time.timeAsDouble);
            double scheduledAt = Time.timeAsDouble;
            double initialDelay = UnitHitLagDriver.AccumulatedDelay(id);
            float global = Time.timeScale;
            Start(reaction, hit);
            yield return Until(() => particles && Mathf.Abs(particles.main.simulationSpeed - .1f) < .00001f, "刀光未同步降速");
            Check(Mathf.Abs(actor.SkillAnimator.speed - .1f) < 1e-6f &&
                Math.Abs(Field<AnimationClipPlayable>(clip, "motion").GetSpeed() - .1) < 1e-6 &&
                Mathf.Abs(UnitHitLagDriver.GetTimeScale(hit.VictimRuntimeId) - .1f) < 1e-6f, "双方 Animator、主动 Playable 顿帧倍率");
            double t = Time.timeAsDouble;
            var p = flight.position;
            yield return Seconds(.05f);
            Check(Math.Abs(Vector3.Distance(flight.position, p) - 10 * (Time.timeAsDouble - t)) < .02, "独立飞行受打击者顿帧影响");
            yield return Until(() => CombatClock.Now() > initialExpiry, "刀光原销毁时刻");
            Check(slot && particles && actionAt == 0 && releaseAt == 0 && windows.Count == 1, "顿帧期间刀光或施法窗口提前结束");
            yield return Until(() => UnitHitLagDriver.GetTimeScale(id) == 1, "顿帧恢复");
            double delay = UnitHitLagDriver.AccumulatedDelay(id) - initialDelay;
            Check(delay > .1 && Math.Abs(Field<double>(slot, "expireAt") - initialExpiry - delay) < .0001 &&
                Math.Abs(state.socketMotions[id].started - socketStart - delay) < .0001, $"顿帧累计 {delay:F6}s，粒子延长 {Field<double>(slot, "expireAt") - initialExpiry:F6}s，烘焙延长 {state.socketMotions[id].started - socketStart:F6}s");
            Check(Time.timeScale == global && actor.SkillAnimator.speed == 1 && particles.main.simulationSpeed == 1 &&
                Field<AnimationClipPlayable>(clip, "motion").GetSpeed() == 1, "顿帧恢复后全通道倍率");
            yield return Until(() => { if (closedAt == 0 && windows.Count == 0) closedAt = Time.timeAsDouble;
                return actionAt > 0 && releaseAt > 0 && closedAt > 0; }, "顿帧后的动作、发射、烘焙窗口未结束");
            // Coroutines and late samples commit on frame boundaries. All three deadlines must agree within two ticks.
            double tolerance = 2.1 * Time.deltaTime + .0001;
            Check(Math.Abs(actionAt - castAt - windowSeconds - delay) <= tolerance, "ActionCo 释放时差");
            Check(Math.Abs(releaseAt - scheduledAt - windowSeconds - delay) <= tolerance, "WaitForRelease 释放时差");
            Check(Math.Abs(closedAt - windowAt - windowSeconds - delay) <= tolerance, "BoneHitbox 窗口时差");
            actor.SetPosition(Vector3.back * 4, false);
            Start(reaction, hit);
            yield return Seconds(.05f);
            Check(UnitHitLagDriver.GetTimeScale(id) == 1 && UnitHitLagDriver.GetTimeScale(hit.VictimRuntimeId) < 1, "打击者距离门槛");
            actor.SetPosition(Vector3.zero, false);
            foreach (bool once in new[] { false, true })
            {
                node.lag.oncePerCast = once;
                reaction.InvalidateCompiledGraph();
                hit.SourceCastVersion++;
                Start(reaction, hit);
                yield return Until(() => UnitHitLagDriver.GetTimeScale(id) > .25f && UnitHitLagDriver.GetTimeScale(id) < .9f, "顿帧未进入回速段");
                Start(reaction, hit);
                yield return null; yield return null;
                float speed = UnitHitLagDriver.GetTimeScale(id);
                Check(once ? speed > .25f : Mathf.Abs(speed - .1f) < .0001f, "oncePerCast 或覆盖刷新计时");
                yield return Until(() => UnitHitLagDriver.GetTimeScale(id) == 1, "打击者未恢复");
            }
            Remove(actor); Remove(victim); Remove(distant);
            Object.Destroy(host.gameObject); Object.Destroy(flyingCast.gameObject);
        }

        sealed class WallProbe : NodeBase
        {
            internal readonly List<GraphRuntimeState> contacts = new();
            public override void Run(GraphInstance instance, GraphRuntimeState state) => contacts.Add(state);
        }

        static IEnumerator Knockback()
        {
            var victim = Actor();
            var attacker = Actor(2);
            var graph = Memory<HitReactionGraph>();
            AddFlashRenderer(victim);
            var node = Add(graph, "HitKnockback");
            node.knockback = new HitKnockbackSettings { duration = .22f, stickToGround = false };
            Overlay(graph);
            var hit = Hit(victim, attacker);
            var start = victim.transform.position;
            ulong id = Start(graph, hit);
            yield return Until(() => HitReactionRunner.IsReactionInterrupted(hit.VictimRuntimeId, id), "无障碍击退未收口");
            Check(Vector3.Distance(victim.transform.position, start + hit.HitDirection * .375f) < 1e-5f, "伤血比例阻尼积分退距");
            var obstacle = new GameObject("Rear wall");
            SceneManager.MoveGameObjectToScene(obstacle, battle);
            obstacle.transform.position = new Vector3(0, 1, -.52f);
            var collider = obstacle.AddComponent<BoxCollider>();
            collider.size = new Vector3(2, 2, .1f);
            SkillWorkbench.SetWallCheck(graph.RootSet, node, true);
            var damage = Add(graph, "AttributeChange", node);
            damage.StringValues[0] = "chp";
            damage.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
            graph.RootSet.Variables.Single(v => damage.inputPort[2].uid.Contains(v.Uid + "#0")).Constant = 1;
            var flash = Add(graph, "Flash", node);
            flash.FloatValues[0] = .45f;
            Check(graph.TargetsVictim(flash) && graph.TargetsVictim(damage), "撞墙下游默认受击者");
            node.WaitTime = .06f;
            foreach (bool manual in new[] { false, true })
            {
                victim.SetPosition(start, false);
                Physics.SyncTransforms();
                graph.entry.overrideDuration = manual;
                graph.entry.manualDuration = .25f;
                graph.entry.minTriggerInterval = 0;
                flash.includeInReactionDuration = false;
                float excluded = graph.ComputeAutoDuration();
                flash.includeInReactionDuration = true;
                Check(graph.ComputeAutoDuration() >= excluded + .44f, "撞墙动作自动时长估算");
                graph.InvalidateCompiledGraph();
                float hp = victim.GetAttributeFloat("chp");
                double started = CombatClock.Now();
                id = Start(graph, hit);
                var host = Hosts(hit.VictimRuntimeId).Single();
                var root = Field<Root>(host, "currentRootInstance");
                var probe = new WallProbe();
                var links = ((ActionNodeData)root.NodeDic[node.Uid]).outputPort[0].connectedNodes;
                links.Add(probe);
                try
                {
                    yield return Until(() => probe.contacts.Count != 0, "未触发真实墙面碰撞");
                    double touched = CombatClock.Now();
                    var wall = probe.contacts.Single();
                    float moved = Vector3.Dot(victim.transform.position - start, hit.HitDirection);
                    var context = wall.ReactionContext;
                    Check(moved > 0 && victim.transform.position.z - .25f >= collider.bounds.max.z &&
                        Mathf.Abs(context.WallRemainingDistance - (.375f - moved)) < 1e-4f &&
                        wall.RootState.DynamicVariableDic["hit.wallRemainingDistance"] == context.WallRemainingDistance &&
                        context.WallRemainingDistance > 0 && Mathf.Abs(context.HitPoint.z - collider.bounds.max.z) < .001f &&
                        Vector3.Dot(context.HitDirection, Vector3.forward) > .999f, "墙面停靠、接触点、法线及剩余退距");
                    yield return Until(() => victim.GetComponent<UnitFlash>()?.ActiveSlotCount > 0 &&
                        victim.GetAttributeFloat("chp") == hp - 1, "撞墙伤害和闪亮未作用于受击者");
                    yield return Until(() => HitReactionRunner.IsReactionInterrupted(hit.VictimRuntimeId, id), "撞墙受击未收口");
                    Check(probe.contacts.Count == 1 && victim.GetAttributeFloat("chp") == hp - 1 && !attacker.GetComponent<UnitFlash>(), "撞墙下游执行次数或目标");
                    double end = CombatClock.Now();
                    Check(manual ? Math.Abs(end - started - .25) < .035 : Math.Abs(end - touched - .45) < .035, "撞墙运行时自动/手动时长");
                }
                finally { links.Remove(probe); }
            }
            Object.Destroy(obstacle); Remove(victim); Remove(attacker);
        }

        static void AddFlashRenderer(EntityComponent actor)
        {
            var mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(mesh.GetComponent<Collider>());
            mesh.transform.SetParent(actor.transform, false);
        }

        static IEnumerator CastYieldAndDeath()
        {
            var actor = Actor();
            var other = Actor(3);
            var hit = Hit(actor, other);
            var graph = Memory<HitReactionGraph>();
            Overlay(graph);
            Add(graph, "Animation").motion = Motion();
            var tilt = Add(graph, "HitBoneTilt");
            tilt.tilt = new HitBoneTiltSettings();
            var active = Memory<OriginalSkillGraph>();
            Add(active, "Animation").motion = Motion();
            var cast = Cast(active, actor, other);
            yield return Until(() => actor.SkillAnimator.GetComponent<SkillClipPlayer>()?.IsPlayingOrLoading == true, "主动出招未就绪");
            var player = actor.SkillAnimator.GetComponent<SkillClipPlayer>();
            int skipped = HitReactionClipPlayer.TotalSkippedDueToActiveCastCount;
            var spine = actor.transform.Find("Spine");
            uint version = actor.mData.CastInterruptionVersion;
            ulong run = Start(graph, hit);
            yield return Until(() => Quaternion.Angle(spine.localRotation, Quaternion.identity) > .01f, "主动出招让位后微倾未接管");
            Check(HitReactionClipPlayer.TotalSkippedDueToActiveCastCount == skipped + 1 && player.IsPlayingOrLoading &&
                actor.mData.CastInterruptionVersion == version, "主动出招让位");
            HitReactionRunner.Cancel(hit.VictimRuntimeId, run);
            graph.entry.interruptCastOnEnter = true;
            run = Start(graph, hit);
            yield return Until(() => actor.GetComponent<HitReactionClipPlayer>()?.IsPlayingOrLoading == true, "打断主动出招后未播受击动作");
            Check(!player.IsPlayingOrLoading && actor.mData.CastInterruptionVersion != version, "主动出招未打断");
            HitReactionRunner.Cancel(hit.VictimRuntimeId, run);
            graph.entry.interruptCastOnEnter = false;
            tilt.tilt.coexistence = HitBoneTiltSettings.Coexistence.AlwaysAdditive;
            Add(graph, "Flash").FloatValues[0] = .3f;
            AddFlashRenderer(actor);
            actor.mData.SetAttributeValue("chp", 0);
            actor.mData.AvailableForInteraction = false;
            hit.IsLethal = true;
            Start(graph, hit);
            yield return Until(() => actor.GetComponent<UnitFlash>()?.ActiveSlotCount > 0 &&
                Quaternion.Angle(spine.localRotation, Quaternion.identity) > .01f &&
                actor.TryGetComponent<HitReactionClipPlayer>(out var deathPlayer) && Field<AnimationClipPlayable>(deathPlayer, "motion").IsValid(), "致死受击未同时执行闪亮、微倾和死亡动画");
            Check(actor.GetAttributeFloat("chp") == 0 && !actor.mData.AvailableForInteraction, "致死受击期间角色状态");
            Remove(actor); Remove(other); Object.Destroy(cast.gameObject);
        }

        static HitReactionGraph StateReaction()
        {
            var graph = Memory<HitReactionGraph>();
            graph.entry.minTriggerInterval = 0f;
            Add(graph, "Animation").motion = new SkillMotion { state = "Hit", transitionSeconds = .04f };
            return graph;
        }

        static Animator AnimatorFor(ulong actor) => GameManager.FindEntityInstance(actor).SkillAnimator;
        static HitReactionClipPlayer ClipPlayerFor(ulong actor) => GameManager.FindEntityInstance(actor).GetComponent<HitReactionClipPlayer>();

        static IEnumerator AnimatorStateRestart()
        {
            ulong id = Actor().RegisteredRuntimeId;
            AnimatorFor(id).runtimeAnimatorController = Load<RuntimeAnimatorController>("Reaction.controller");
            int idle = Animator.StringToHash("Base Layer.Idle"), hit = Animator.StringToHash("Base Layer.Hit");
            AnimatorStateInfo Current() => AnimatorFor(id).GetCurrentAnimatorStateInfo(0);
            yield return Until(() => Current().fullPathHash == idle, "模型未进入初始待机状态");

            var graph = StateReaction();
            Check(graph.ResolveDuration() == 0f, "Animator State 测试应从零秒静态估算开始");
            var context = Hit(GameManager.FindEntityInstance(id));
            ulong first = Start(graph, context);
            yield return Until(() => Current().fullPathHash == hit && Current().normalizedTime > .30f, "自动时长应撑到首次真实状态时长顺延");
            Check(!HitReactionRunner.IsReactionInterrupted(id, first), "受击状态尚未播完却提前结束");

            ulong second = Start(graph, context);
            Check(first != second && HitReactionRunner.IsReactionInterrupted(id, first), "同级重入未顶替旧受击实例");
            yield return Until(() => Current().fullPathHash == hit && Current().normalizedTime < .20f,
                "连续两次进入同一 Animator State 时未从头重播");
            yield return Until(() => HitReactionRunner.IsReactionInterrupted(id, second) && Current().fullPathHash == idle,
                "受击完成后未恢复进入连击前的待机状态");
        }

        static ulong ActorWithPendingModel()
        {
            var actor = Actor();
            Object.DestroyImmediate(actor.SkillAnimator);
            // Hold the model slot in Loading until the test explicitly releases it to the real async loader.
            var placeholder = Child(actor.transform, "Pending model", Vector3.zero).gameObject.AddComponent<SkillOwnedPrefabSlot>();
            placeholder.enabled = false;
            var state = typeof(SkillOwnedPrefabSlot).GetField("state", Fields);
            state.SetValue(placeholder, Enum.Parse(state.FieldType, "Loading"));
            typeof(EntityComponent).GetField("modelSlot", Fields).SetValue(actor, placeholder);
            return actor.RegisteredRuntimeId;
        }

        static IEnumerator ModelWaitAndTilt()
        {
            ulong id = ActorWithPendingModel();
            var graph = StateReaction();
            var tilt = Add(graph, "HitBoneTilt");
            tilt.tilt = new HitBoneTiltSettings { duration = .15f, coexistence = HitBoneTiltSettings.Coexistence.WhenBodyAnimSkippedOrAbsent };
            var context = Hit(GameManager.FindEntityInstance(id));
            ulong run = Start(graph, context);
            yield return Until(() => ClipPlayerFor(id)?.IsWaitingForModel == true, "受击动画未等待异步模型");
            yield return Seconds(.25f);
            Check(ClipPlayerFor(id).IsWaitingForModel && !HitReactionRunner.IsReactionInterrupted(id, run) &&
                Quaternion.Angle(GameManager.FindEntityInstance(id).transform.Find("Spine").localRotation, Quaternion.identity) < .01f,
                "等待模型期间应保留受击和微倾计时，暂不旋转骨骼");

            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
            try
            {
                var model = SkillPrefabField.FromPrefab(Load<GameObject>("IdleOnly.prefab"));
                Check(GameManager.FindEntityInstance(id).LoadModelPrefab(model), "无法发起异步替换模型");
                yield return Until(() => AnimatorFor(id) && !ClipPlayerFor(id).IsPlayingOrLoading &&
                    Quaternion.Angle(AnimatorFor(id).transform.Find("Spine").localRotation, Quaternion.identity) > .01f,
                    "模型缺少受击 State 时微倾未接管");
                Check(!HitReactionRunner.IsReactionInterrupted(id, run), "延迟接管的微倾被受击收口提前清理");
                yield return Until(() => HitReactionRunner.IsReactionInterrupted(id, run) &&
                    Quaternion.Angle(AnimatorFor(id).transform.Find("Spine").localRotation, Quaternion.identity) < .01f,
                    "微倾播完后未恢复骨骼姿态");
            }
            finally { GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync); }
        }

        static IEnumerator AsyncClipDuration()
        {
            ulong id = Actor().RegisteredRuntimeId;
            var graph = Memory<HitReactionGraph>();
            var motion = Motion();
            motion.clipBinding.clipLength = 0f;
            Add(graph, "Animation").motion = motion;
            Check(graph.ResolveDuration() == 0f, "异步片段测试应从零秒静态估算开始");
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
            try
            {
                ulong run = Start(graph, Hit(GameManager.FindEntityInstance(id)));
                yield return Until(() => ClipPlayerFor(id) && Field<AnimationClipPlayable>(ClipPlayerFor(id), "motion").IsValid(),
                    "零秒静态估算提前收口，异步受击片段未能播放");
                yield return Seconds(.1f);
                Check(!HitReactionRunner.IsReactionInterrupted(id, run), "异步片段未按实际时长顺延受击");
                yield return Until(() => HitReactionRunner.IsReactionInterrupted(id, run) &&
                    !ClipPlayerFor(id).IsPlayingOrLoading, "异步受击片段未自然结束");
            }
            finally { GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync); }
        }

        static IEnumerator MediaAudit(SkillPresentationLoadMode mode)
        {
            GameSkillPaths.SetPresentationLoadModeOverride(mode);
            var graph = Load<HitReactionGraph>("Media.asset");
            var victim = Actor();
            var hit = Hit(victim);
            var binding = SkillHitReactionField.FromGraph(graph);
            int sounds = SkillSoundPlayback.TotalPlayedCount;
            Check(HitReactionRunner.TryStart(binding, hit, out var run), mode + " 带条件和表现的受击图");
            var assets = new Object[] { graph, graph.entry.conditionAsset, Load<AnimationClip>("Reaction.anim"),
                Load<GameObject>("Blade.prefab"), Load<AudioClip>("Impact.wav") };
            int Refs(Object obj) => AssetCacheManager.Instance.FindOrgObjCache(obj)?.RefCount ?? 0;
            var logicLoader = NsLibSkillAssetLoader.GetOrCreateInstance();
            Check(SkillResourceAddresses.TryGetFileName(AssetDatabase.GetAssetPath(graph.entry.conditionAsset), out var conditionAddress) && logicLoader, "受击条件资源地址");
            var acquired = logicLoader.Load<HitReactionConditionAsset>(conditionAddress);
            try { Check(acquired == graph.entry.conditionAsset && Refs(acquired) > 0, mode + " 条件资产加载"); }
            finally { if (acquired) NsLibSkillAssetLoader.ReleaseLoadedAsset(conditionAddress); }
            yield return Until(() => Refs(graph) > 0 && assets.Skip(2).All(o => Refs(o) > 0) &&
                SkillSoundPlayback.TotalPlayedCount > sounds && victim.GetComponentInChildren<ParticleSystem>() &&
                victim.GetComponent<HitReactionClipPlayer>()?.IsPlayingOrLoading == true, mode + " 图/动画/粒子/声音未实际加载播放");
            yield return Until(() => HitReactionRunner.IsReactionInterrupted(hit.VictimRuntimeId, run) &&
                InBattle<HitReactionHost>().All(h => !h.mGraph) && assets.All(o => Refs(o) == 0), mode + " 受击宿主或资源未自然释放");
            Remove(victim);
            yield return null; yield return null;
            var manager = AssetCacheManager.Instance;
            var caches = Field<Dictionary<int, AssetCache>>(manager, "mObjCacheMap");
            foreach (var pair in caches)
            {
                var obj = EditorUtility.InstanceIDToObject(pair.Key);
                if (obj is HitReactionGraph or HitReactionConditionAsset or AnimationClip or GameObject or AudioClip)
                    Check(pair.Value.RefCount == 0, mode + " 资源引用未归零 " + AssetDatabase.GetAssetPath(obj));
            }
            foreach (var asset in assets) Check(asset && Refs(asset) == 0, mode + " 资源泄漏 " + asset);
            foreach (var loader in Object.FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                var map = (ICollection)typeof(BaseResLoader).GetField("m_ResMap", Fields).GetValue(loader);
                var pending = (ICollection)typeof(BaseResLoaderAsyncMono).GetField("m_LoadingList", Fields).GetValue(loader);
                Check((map?.Count ?? 0) == 0 && (pending?.Count ?? 0) == 0, mode + " 加载器未排空 " + loader.name);
            }
        }
    }
}

