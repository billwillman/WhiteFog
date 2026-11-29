using Taco.Gameplay;
using UnityEngine;

namespace SoftKitty
{
    public sealed class GameSkillPaths : ScriptableObject
    {
        public const string SettingsKey = "com.softkitty.skillworkbench.content";
        [InspectorName("游戏名称")] public string gameName;
        [Header("战斗数据"), InspectorName("MCC 数据设置")] public SGD_Settings mccSettings;
        [InspectorName("Unit Tag 标签库")] public GameplayTagData tags;
        [InspectorName("默认选目标规则")] public SkillTargetRule defaultTargetRule;
        private static GameSkillPaths active;
        public static GameSkillPaths Current
        {
            get
            {
#if UNITY_EDITOR
                UnityEditor.EditorBuildSettings.TryGetConfigObject(SettingsKey, out GameSkillPaths current);
                return current;
#else
                return active;
#endif
            }
        }
        private void OnEnable() { if (!active) active = this; }
        private void OnDisable() { if (active == this) active = null; }

#if UNITY_EDITOR
        [Header("工作台目录"), InspectorName("游戏内容根目录")] public UnityEditor.DefaultAsset contentFolder;
        [InspectorName("技能目录")] public UnityEditor.DefaultAsset skillFolder;
        [InspectorName("角色目录")] public UnityEditor.DefaultAsset roleFolder;
        [InspectorName("公式目录")] public UnityEditor.DefaultAsset formulaFolder;
        [InspectorName("素材目录")] public UnityEditor.DefaultAsset artFolder;
        [Header("试放"), InspectorName("预览场景")] public UnityEditor.SceneAsset previewScene;
        [InspectorName("试放场地中心")] public Vector3 previewCenter;
        [InspectorName("友方预览模型")] public GameObject previewHero;
        [InspectorName("友方场景实体 UID")] public string friendlyUid;
        [InspectorName("敌方场景实体 UID")] public string enemyUid;
        [InspectorName("敌方默认外观子物体")] public string enemyVisual;
        [InspectorName("默认外观反向")] public bool reverseEnemyVisual;
        [Header("模板和数值核对"), InspectorName("治疗模板")] public GraphObject healTemplate;
        [InspectorName("默认伤害流程")] public SkillDamageFlow defaultDamageFlow;
        [InspectorName("基础伤害公式")] public SkillFormula damageFormula;
        [InspectorName("命中率公式")] public SkillFormula accuracyFormula;
        [InspectorName("防御结算公式")] public SkillFormula defenceFormula;
        [InspectorName("原始伤害对照表")] public TextAsset damageReference;
        [InspectorName("可选伤害流程")] public SkillDamageFlow referenceFlow;
        [Header("网页导出"), InspectorName("导出默认技能")] public OriginalSkillGraph exportSkill;
        [InspectorName("技能目录网页输出文件夹")] public string catalogOutput;
        [InspectorName("战斗包输出文件夹")] public string battleOutput;
        [InspectorName("网页调用对象名")] public string webReceiver = "SkillBattle";
        [InspectorName("网页构建目录环境变量")] public string webOutputVariable = "SKILL_WEB_OUTPUT";
        [InspectorName("网页试放移动路径")] public OriginalSkillWebBattle.PreviewMovement webMovement;
        [InspectorName("角色烘焙设置")] public ActorBake[] actorBakes = System.Array.Empty<ActorBake>();
        [InspectorName("场景动画导出文件")] public string sceneActorFile;
        [InspectorName("场景动画网页变量名")] public string sceneActorBinding;
        [InspectorName("烘焙颜色贴图的着色器")] public Shader bakeDiffuseShader;
        [InspectorName("采样粒子材质的着色器")] public Shader particleShader;

        [System.Serializable]
        public sealed class ActorBake
        {
            [InspectorName("角色模型")] public GameObject model;
            [InspectorName("坐骑模型")] public GameObject mount;
            [InspectorName("武器模型")] public GameObject weapon;
            [InspectorName("武器挂点")] public string[] weaponBones;
            [InspectorName("采样挂点")] public string[] anchors;
            [InspectorName("基础动作")] public AnimationClip[] animations;
            [InspectorName("使用敌方施放的技能")] public bool opponent;
            [InspectorName("导出文件名")] public string file;
            [InspectorName("网页变量名")] public string binding;
        }
        public static string PathOf(Object value) => value ? UnityEditor.AssetDatabase.GetAssetPath(value) : "";
        public static string[] FindContent(string filter)
        {
            var profile = Current;
            if (!profile) return System.Array.Empty<string>();
            var roots = new System.Collections.Generic.HashSet<string>();
            foreach (var folder in new[] { profile.contentFolder, profile.skillFolder, profile.roleFolder, profile.formulaFolder, profile.artFolder })
            {
                var path = PathOf(folder);
                if (folder && UnityEditor.AssetDatabase.IsValidFolder(path)) roots.Add(path);
            }
            if (roots.Count == 0) return System.Array.Empty<string>();
            return UnityEditor.AssetDatabase.FindAssets(filter, System.Linq.Enumerable.ToArray(roots));
        }
        public static string[] Find(string filter, Object folder) =>
            folder && UnityEditor.AssetDatabase.IsValidFolder(PathOf(folder))
                ? UnityEditor.AssetDatabase.FindAssets(filter, new[] { PathOf(folder) }) : System.Array.Empty<string>();
#endif
    }
}
