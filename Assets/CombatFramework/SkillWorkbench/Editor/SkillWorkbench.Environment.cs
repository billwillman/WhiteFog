using System;
using System.IO;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private const string EnvironmentMenu = "Tools/技能工作台/一键搭建技能环境";
        private const string FrameworkSettings = "Assets/Resources/逻辑资源/Common/MCC/SGD_Settings.asset";

        [MenuItem(EnvironmentMenu, false, 0)]
        internal static void SetUpSkillEnvironment()
        {
            try
            {
                var profile = EnsureSkillEnvironment();
                Open(null);
                GetWindow<SkillWorkbench>().ShowNotification(new GUIContent("技能环境已就绪 · " + profile.gameName));
            }
            catch (Exception error)
            {
                Debug.LogError("技能环境搭建失败：" + error.Message);
                if (!Application.isBatchMode) EditorUtility.DisplayDialog("搭建技能环境", error.Message, "确定");
            }
        }

        [MenuItem(EnvironmentMenu, true)]
        private static bool CanSetUpEnvironment() => !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static GameSkillPaths EnsureSkillEnvironment()
        {
            if (!CanSetUpEnvironment()) throw new InvalidOperationException("请先退出试放。");
            var profile = GameSkillPaths.Current;
            if (!profile)
            {
                var profiles = AssetDatabase.FindAssets("t:GameSkillPaths", new[] { "Assets" });
                if (profiles.Length > 1) throw new InvalidOperationException("工程里有多份总配置，请先在技能工作台顶部选择本次要使用的一份。");
                if (profiles.Length == 1) profile = AssetDatabase.LoadAssetAtPath<GameSkillPaths>(AssetDatabase.GUIDToAssetPath(profiles[0]));
                else
                {
                    var game = string.Concat(PlayerSettings.productName.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
                    if (game.Length == 0) game = "新游戏";
                    string root = EnsureFolder(EnsureFolder("Assets", "Resources"), game);
                    profile = GameSkillContentEditor.CreateProjectConfiguration(root + "/游戏技能路径总配置.asset", false);
                }
            }

            string content = GameSkillPaths.PathOf(profile.contentFolder);
            if (string.IsNullOrEmpty(content)) content = Path.GetDirectoryName(AssetDatabase.GetAssetPath(profile)).Replace('\\', '/');
            if (!GameSkillContentEditor.IsResourcePath(content))
                throw new InvalidOperationException("请在游戏技能路径总配置中选择 Assets/Resources/ 下的游戏内容根目录。");
            string before = EditorJsonUtility.ToJson(profile);
            try
            {
                if (!profile.contentFolder) profile.contentFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(content);
                string logic = EnsureFolder(content, "逻辑资源");
                DefaultAsset Folder(string name) => AssetDatabase.LoadAssetAtPath<DefaultAsset>(EnsureFolder(logic, name));
                if (!profile.hitReactionFolder) profile.hitReactionFolder = Folder("受击");
                if (!profile.passiveSkillFolder) profile.passiveSkillFolder = Folder("被动技能");
                if (!profile.skillFolder) profile.skillFolder = Folder("技能");
                if (!profile.roleFolder) profile.roleFolder = Folder("角色");
                if (!profile.formulaFolder) profile.formulaFolder = Folder("公式");
                if (!profile.artFolder) profile.artFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(EnsureFolder(content, "表现资源"));
                if (!profile.tags)
                    profile.tags = EnsureAsset(logic + "/GameplayTagData.asset", GameplayTagData.CreateWithMccDefaults);
                EnsureCombatData(profile, logic);
                if (!profile.defaultTargetRule)
                    profile.defaultTargetRule = EnsureAsset(GameSkillPaths.PathOf(profile.skillFolder) + "/默认选目标规则.asset", CreateInstance<SkillTargetRule>);
                if (!profile.defaultDamageFlow) EnsureStarterFlow(profile);
                if (!profile.previewScene) EnsurePreviewStage(profile, content);
                if (string.IsNullOrEmpty(profile.friendlyUid) || string.IsNullOrEmpty(profile.enemyUid))
                    throw new InvalidOperationException("已有试放场景，请在总配置中填写场景内友方和敌方的实体标识。");
            }
            finally
            {
                // Keep completed references if a later step fails, so the next run resumes in place.
                if (EditorJsonUtility.ToJson(profile) != before)
                {
                    EditorUtility.SetDirty(profile);
                    AssetDatabase.SaveAssetIfDirty(profile);
                }
            }
            GameSkillContentEditor.Activate(profile);
            return profile;
        }

        private static string EnsureFolder(string parent, string name)
        {
            string path = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(path))
            {
                if (File.Exists(path) || string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, name)) || !AssetDatabase.IsValidFolder(path))
                    throw new IOException("无法创建目录：" + path);
            }
            return path;
        }

        private static T ExistingAsset<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset && (File.Exists(path) || Directory.Exists(path))) throw new IOException("此路径已被其他资源占用：" + path);
            return asset;
        }

        private static T EnsureAsset<T>(string path, Func<T> create) where T : ScriptableObject
        {
            var existing = ExistingAsset<T>(path);
            if (existing) return existing;
            var asset = create();
            AssetDatabase.CreateAsset(asset, path);
            if (!AssetDatabase.Contains(asset)) throw new IOException("创建资源失败：" + path);
            return asset;
        }

        private static void EnsureCombatData(GameSkillPaths profile, string content)
        {
            var settings = profile.mccSettings;
            var types = new[] { typeof(AttributeObject), typeof(EntityManagerObject), typeof(OverTimeEffectObject) };
            if (settings && types.All(t => settings.DataObjects.Any(t.IsInstanceOfType))) return;
            var template = AssetDatabase.LoadAssetAtPath<SGD_Settings>(FrameworkSettings);
            if (!template || types.Any(t => !template.DataObjects.Any(t.IsInstanceOfType)))
                throw new InvalidOperationException("请完整导入通用框架的 MCC 默认设置和 Demo 数据库。");
            string folder = EnsureFolder(content, "Data");
            if (!settings)
            {
                settings = EnsureAsset(folder + "/SGD_Settings.asset", () =>
                {
                    var copy = Instantiate(template);
                    copy.DataObjects.Clear();
                    return copy;
                });
                profile.mccSettings = settings;
            }
            foreach (var type in types)
            {
                if (settings.DataObjects.Any(type.IsInstanceOfType)) continue;
                var source = template.DataObjects.First(type.IsInstanceOfType);
                var data = EnsureAsset(folder + "/" + type.Name + ".asset", () =>
                {
                    var copy = Instantiate(source);
                    if (copy is OverTimeEffectObject effects)
                        foreach (var effect in effects.overTimeEffects)
                            if (effect.DesignGraph is GraphObject graph)
                                effect.DesignGraph = EnsureAsset(folder + "/" + graph.name + ".asset", () => Instantiate(graph));
                    return copy;
                });
                if (!type.IsInstanceOfType(data)) throw new InvalidOperationException("数据库类型不符：" + AssetDatabase.GetAssetPath(data));
                settings.DataObjects.RemoveAll(item => !item);
                settings.DataObjects.Add(data);
                settings.RefreshDatabase();
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
        }

        private static void EnsureStarterFlow(GameSkillPaths profile)
        {
            string folder = GameSkillPaths.PathOf(profile.formulaFolder);
            if (!profile.damageFormula)
                profile.damageFormula = EnsureAsset(folder + "/施法者攻击.asset", () =>
                {
                    var formula = BlankFormula();
                    var output = formula.RootSet.Variables.Single();
                    output.Type = VariableType.Attribute;
                    output.AttributeKey = "atk";
                    var caster = new EntityClass(formula.RootSet) { Type = EntityType.Dealer, Position = Vector2.left * 360 };
                    formula.RootSet.Entities.Add(caster);
                    Wire(caster, output, 0);
                    return formula;
                });
            profile.defaultDamageFlow = EnsureAsset(folder + "/基础伤害流程.asset", () =>
            {
                var flow = CreateInstance<SkillDamageFlow>();
                flow.stages.Add(new SkillDamageFlow.Stage { id = "base", label = "基础伤害", kind = SkillDamageFlow.Kind.BaseDamage, formula = profile.damageFormula });
                flow.stages.Add(new SkillDamageFlow.Stage { id = "share", label = "分段占比", kind = SkillDamageFlow.Kind.SegmentShare });
                flow.stages.Add(new SkillDamageFlow.Stage { id = "health", label = "扣减生命", kind = SkillDamageFlow.Kind.ApplyHealth });
                return flow;
            });
        }

        private static void EnsurePreviewStage(GameSkillPaths profile, string content)
        {
            var templates = profile.mccSettings.DataObjects.OfType<EntityManagerObject>().Single().EntityData.EntityList;
            string Actor(string uid, string tag) => templates.FirstOrDefault(e => string.IsNullOrEmpty(uid) ? e.Tags.Contains(tag) : e.uid == uid)?.uid;
            var friendly = Actor(profile.friendlyUid, "friendly");
            var enemy = Actor(profile.enemyUid, "hostile");
            if (string.IsNullOrEmpty(friendly) || string.IsNullOrEmpty(enemy) || friendly == enemy)
                throw new InvalidOperationException("创建试放场景需要两个不同的实体，请在实体库中配置友方和敌方，或在总配置中指定双方 UID。");
            string projectFolder = EnsureFolder("Assets", "GameContent");
            foreach (string part in content.Substring("Assets/Resources/".Length).Split('/'))
                projectFolder = EnsureFolder(projectFolder, part);
            string path = EnsureFolder(projectFolder, "Preview") + "/技能试放.unity";
            const string template = "Assets/CombatFramework/SkillWorkbench/Editor/SkillPreviewTemplate.unity";
            var asset = ExistingAsset<SceneAsset>(path);
            bool created = !asset;
            if (created && !AssetDatabase.CopyAsset(template, path))
                throw new IOException("无法复制试放场景模板：" + template);

            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            try
            {
                if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var roots = scene.GetRootGameObjects();
                var actors = roots.SelectMany(root => root.GetComponentsInChildren<EntityComponent>(true)).ToArray();
                if (created)
                {
                    actors.Single(actor => actor.name == "友方").uid = friendly;
                    actors.Single(actor => actor.name == "敌方").uid = enemy;
                    foreach (var root in roots) root.transform.position += profile.previewCenter;
                    if (!EditorSceneManager.SaveScene(scene)) throw new IOException("无法保存试放场景：" + path);
                }
                else if (!actors.Any(actor => actor.uid == friendly) || !actors.Any(actor => actor.uid == enemy))
                    throw new InvalidOperationException("已有试放场景中的实体与配置不符，请检查双方 UID：" + path);
            }
            finally
            {
                if (opened && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
            asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
            if (!asset) throw new IOException("无法载入试放场景：" + path);
            profile.friendlyUid = friendly;
            profile.enemyUid = enemy;
            profile.previewScene = asset;
        }
    }
}
