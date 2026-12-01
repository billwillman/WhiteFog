using Taco.Gameplay;
using UnityEngine;
#if UNITY_EDITOR
using System.Linq;
#endif

namespace SoftKitty
{
    public sealed class GameSkillPaths : ScriptableObject
    {
        public const string SettingsKey = "com.softkitty.skillworkbench.content";
        [InspectorName("游戏名称"), Tooltip("填写这个工程对应的游戏名称，方便辨认总配置。")] public string gameName;
        [Header("战斗数据"), InspectorName("战斗数据库"), Tooltip("选择本工程的 MCC 数据设置资产。工作台从中读取角色实体、属性定义和状态库。")] public SGD_Settings mccSettings;
        [InspectorName("单位标签库"), Tooltip("拖入标签库资产。角色、选目标和碰撞筛选共用这份库。换库时，已有技能引用的自定义标签需要保留相同标识。")] public GameplayTagData tags;
        [InspectorName("默认选目标规则"), Tooltip("选择一份选目标规则。技能没有单独指定规则时，使用此处的规则生成施法目标名单。")] public SkillTargetRule defaultTargetRule;
        [InspectorName("技能冷却配置"), Tooltip("记录本游戏每招的基础冷却及事件筛选标签。施放入口和工作台 Preview 使用同一份配置。")] public SkillCooldownCatalog cooldownCatalog;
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
        [Header("工作台目录"), InspectorName("游戏内容根目录"), Tooltip("选择存放本游戏内容的总文件夹。工作台查找本游戏的资源和引用时会搜索此目录。")] public UnityEditor.DefaultAsset contentFolder;
        [InspectorName("技能目录"), Tooltip("选择存放技能图的文件夹。技能库从这里及子目录读取技能，新建或复制技能时默认保存到这里。")] public UnityEditor.DefaultAsset skillFolder;
        [InspectorName("旧技能目录"), Tooltip("分批迁移时，技能库同时读取此目录。新建技能仍保存到上面的技能目录。迁完可以清空。")] public UnityEditor.DefaultAsset legacySkillFolder;
        [InspectorName("角色目录"), Tooltip("选择存放角色配置资产的文件夹。工作台按阵营列出这里的角色，供技能归属和试放选择。")] public UnityEditor.DefaultAsset roleFolder;
        [InspectorName("公式目录"), Tooltip("选择本工程存放技能公式资产的文件夹，用于查找公式及其引用。")] public UnityEditor.DefaultAsset formulaFolder;
        [InspectorName("美术资源目录"), Tooltip("选择存放模型、动画和特效的文件夹，在核对资源引用和导出变更时使用。")] public UnityEditor.DefaultAsset artFolder;
        [Header("试放"), InspectorName("试放场景"), Tooltip("快速试放会打开这个场景。手动配置时，拖入放有友方和敌方 MCC 实体的场景。一键搭建会生成并绑定双人场景。「当前场景试放」直接使用场上的角色。")] public UnityEditor.SceneAsset previewScene;
        [InspectorName("试放场地中心"), Tooltip("填写试放场景的世界坐标。角色站在中心两侧，预览镜头也对准这里。")] public Vector3 previewCenter;
        [InspectorName("友方预览模型"), Tooltip("拖入友方角色的模型预制体，工作台从模型上的动画控制器查找和预览动作。")] public GameObject previewHero;
        [InspectorName("友方实体标识"), Tooltip("快速试放靠这个标识找到友方角色。照填试放场景中友方实体组件的标识，并确保实体库里有对应记录。一键搭建会自动填写。")] public string friendlyUid;
        [InspectorName("敌方实体标识"), Tooltip("快速试放靠这个标识找到敌方角色。照填试放场景中敌方实体组件的标识，并确保实体库里有对应记录。双方使用不同标识，一键搭建会自动填写。")] public string enemyUid;
        [InspectorName("敌方外观子物体"), Tooltip("填写敌方实体下用于显示模型的子物体名称或相对路径。若同时导出场景动画，请填与场景动画组件所在物体一致的名称。")] public string enemyVisual;
        [InspectorName("将敌方外观转向背面"), Tooltip("敌方模型显示时朝向相反可勾选此项，试放时将选定的外观转动 180 度。")] public bool reverseEnemyVisual;
        [Header("模板和数值核对"), InspectorName("持续治疗模板"), Tooltip("选择持续治疗的效果图。在状态页从持续治疗模板新建状态时使用。")] public GraphObject healTemplate;
        [InspectorName("默认伤害流程"), Tooltip("选择技能结算可引用的共用伤害流程。动作可以引用它，也可以配置专用流程。")] public SkillDamageFlow defaultDamageFlow;
        [InspectorName("基础伤害公式"), Tooltip("选择计算基础伤害的公式。工作台初始化伤害流程时，用它填入基础伤害环节。")] public SkillFormula damageFormula;
        [InspectorName("命中率公式"), Tooltip("选择计算命中概率的公式。工作台初始化伤害流程时，用它填入命中判定环节。")] public SkillFormula accuracyFormula;
        [InspectorName("防御结算公式"), Tooltip("选择计算目标防御影响的公式。工作台初始化伤害流程时，用它填入防御结算环节。")] public SkillFormula defenceFormula;
        [InspectorName("原作伤害对照表"), Tooltip("拖入伤害对照数据文件。技能编辑页按原作版本和技能编号查找记录，供核对倍率与固定值。")] public TextAsset damageReference;
        [InspectorName("对照用伤害流程"), Tooltip("选择数值核对时要打开的备选伤害流程。策划可从原作对照面板定位它，查看计算差异。")] public SkillDamageFlow referenceFlow;
        [Header("网页导出"), InspectorName("默认导出技能"), Tooltip("指定使用默认技能导出命令时要导出的技能图。在工作台对单个技能点导出，会使用当时打开的技能。")] public OriginalSkillGraph exportSkill;
        [InspectorName("网页技能目录输出文件夹"), Tooltip("填写网页技能目录文件的输出位置。相对路径从工程根目录算起，例如 docs。")] public string catalogOutput;
        [InspectorName("网页战斗包输出文件夹"), Tooltip("填写导出技能、角色模型和特效文件的目标文件夹。相对路径从工程根目录算起。")] public string battleOutput;
        [InspectorName("网页消息接收对象名"), Tooltip("填写网页调用试放时使用的对象名。构建工具会用这个名字创建场景对象，网页发送指令时要使用相同名称。")] public string webReceiver = "SkillBattle";
        [InspectorName("网页构建目录环境变量名"), Tooltip("填写环境变量的名称。在构建机器上，把这个变量的值设为网页试放包的输出路径。")] public string webOutputVariable = "SKILL_WEB_OUTPUT";
        [InspectorName("网页试放移动"), Tooltip("展开后可指定哪场遭遇启用敌方移动，以及敌人何时靠近、何时退开和移动到哪里。")] public OriginalSkillWebBattle.PreviewMovement webMovement;
        [InspectorName("网页角色烘焙"), Tooltip("每项配置一个要导出的角色，包含模型、动作、挂点和输出文件。展开后可调整数量和逐个填写。")] public ActorBake[] actorBakes = System.Array.Empty<ActorBake>();
        [InspectorName("场景动画导出文件名"), Tooltip("填写场景中敌方外观动画导出的文件名。文件写入战斗包输出文件夹，留空会跳过这项导出。")] public string sceneActorFile;
        [InspectorName("场景动画网页变量名"), Tooltip("填写网页读取场景动画数据使用的变量名。导出的脚本会把动画数据写入这个全局变量。")] public string sceneActorBinding;
        [InspectorName("烘焙颜色贴图的着色器"), Tooltip("选择角色材质使用的着色器。角色烘焙工具按它识别需要采样颜色贴图的材质。")] public Shader bakeDiffuseShader;
        [InspectorName("粒子采样着色器"), Tooltip("选择要采样的粒子材质所用的着色器。网页特效导出会检查粒子渲染器的材质是否使用它。")] public Shader particleShader;

        [System.Serializable]
        public sealed class ActorBake
        {
            [InspectorName("角色模型"), Tooltip("拖入这个角色的模型预制体，烘焙工具从中采样网格、骨骼和动画。")] public GameObject model;
            [InspectorName("坐骑模型"), Tooltip("有坐骑时拖入它的模型预制体，导出时会将坐骑与角色一起采样。")] public GameObject mount;
            [InspectorName("武器模型"), Tooltip("拖入要随角色一起烘焙的武器预制体。在每个指定的武器挂点上会放置一份。")] public GameObject weapon;
            [InspectorName("武器挂点"), Tooltip("逐项填写角色模型内实际存在的骨骼名称。烘焙时把武器挂在这些骨骼上。")] public string[] weaponBones;
            [InspectorName("采样挂点"), Tooltip("逐项填写需要导出位置的骨骼名称，例如手部或武器尖端。烘焙工具记录每帧的位置。")] public string[] anchors;
            [InspectorName("基础动作"), Tooltip("逐项拖入要随角色一起导出的动画片段。导出时还会收集对应施放方技能使用的动作。")] public AnimationClip[] animations;
            [InspectorName("采集敌方技能动作"), Tooltip("勾选时采集敌方施放的技能动作，关闭时采集友方施放的技能动作。")] public bool opponent;
            [InspectorName("角色导出文件名"), Tooltip("填写此角色烘焙后的文件名，包含扩展名。文件写入网页战斗包输出文件夹。")] public string file;
            [InspectorName("角色数据网页变量名"), Tooltip("填写网页读取这个角色数据时使用的全局变量名，与读取该文件的网页代码保持一致。")] public string binding;
        }
        public static string PathOf(Object value) => value ? UnityEditor.AssetDatabase.GetAssetPath(value) : "";
        public static string[] FindSkills(string filter)
        {
            var profile = Current;
            if (!profile) return System.Array.Empty<string>();
            var folders = new[] { PathOf(profile.skillFolder), PathOf(profile.legacySkillFolder) }
                .Where(path => !string.IsNullOrEmpty(path) && UnityEditor.AssetDatabase.IsValidFolder(path)).Distinct().ToArray();
            return folders.Length == 0 ? System.Array.Empty<string>() :
                UnityEditor.AssetDatabase.FindAssets(filter, folders).Distinct().ToArray();
        }
        public static string[] FindContent(string filter)
        {
            var profile = Current;
            if (!profile) return System.Array.Empty<string>();
            var roots = new System.Collections.Generic.HashSet<string>();
            foreach (var folder in new[] { profile.contentFolder, profile.skillFolder, profile.legacySkillFolder, profile.roleFolder, profile.formulaFolder, profile.artFolder })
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
