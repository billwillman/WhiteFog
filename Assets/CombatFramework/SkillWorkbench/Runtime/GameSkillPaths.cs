using System.IO;
using System.Runtime.CompilerServices;
using Taco.Gameplay;
using UnityEngine;
#if UNITY_EDITOR
using System.Linq;
#endif

[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
[assembly: InternalsVisibleTo("CombatFramework.Editor")]
[assembly: InternalsVisibleTo("CombatFramework.Tests.Runtime")]
[assembly: InternalsVisibleTo("CombatFramework.Tests.Editor")]

namespace SoftKitty
{
    public enum SkillPresentationLoadMode
    {
        [InspectorName("同步加载（BaseResLoader 同步接口）")] Sync = 0,
        [InspectorName("异步加载（BaseResLoaderAsyncMono 异步接口）")] Async = 1,
        [InspectorName("禁用表现（仅战斗逻辑）")] Disable = 2,
    }

    public enum SkillScheduleMode
    {
        [InspectorName("无协程集中调度器（SkillScheduler · 零协程）")] CoroutineFreeScheduler = 0,
        [InspectorName("传统协程调度（Unity Coroutine · 过渡保留）")] LegacyCoroutine = 1,
    }

    public sealed class GameSkillPaths : ScriptableObject
    {
        public const string SettingsKey = "com.softkitty.skillworkbench.content";
        [InspectorName("游戏名称"), Tooltip("填写这个工程对应的游戏名称，方便辨认总配置。")] public string gameName;
        [Header("战斗数据"), InspectorName("战斗数据库"), Tooltip("选择本工程的 MCC 数据设置资产。工作台从中读取角色实体、属性定义和状态库。")] public SGD_Settings mccSettings;
        [InspectorName("单位标签库"), Tooltip("拖入标签库资产。角色、选目标和碰撞筛选共用这份库。换库时，已有技能引用的自定义标签需要保留相同标识。")] public GameplayTagData tags;
        [InspectorName("默认选目标规则"), Tooltip("选择一份选目标规则。技能没有单独指定规则时，使用此处的规则生成施法目标名单。")] public SkillTargetRule defaultTargetRule;
        [InspectorName("技能冷却配置"), Tooltip("记录本游戏每招的基础冷却及事件筛选标签。施放入口和工作台 Preview 使用同一份配置。")] public SkillCooldownCatalog cooldownCatalog;
        [SerializeField, HideInInspector] private SkillCameraPriorityCatalog cameraPriorities;
        public SkillCameraPriorityCatalog CameraPriorities { get => cameraPriorities; internal set => cameraPriorities = value; }
        [Header("资源加载"), InspectorName("表现资源加载模式"), Tooltip("战斗开始前选择同步、异步或禁用表现。禁用时不加载技能表现资源，保留投射物、命中与结算。无模型时请保留受击体，提前烘焙依赖骨骼的判定。")]
        public SkillPresentationLoadMode presentationLoadMode = SkillPresentationLoadMode.Sync;
        [InspectorName("技能运行调度后端"), Tooltip("选择技能运行时延迟、重复执行、位移与投射物飞行由无协程集中调度器 SkillScheduler（基于 CombatClock）驱动，还是回退传统 Unity 协程驱动。过渡期两套后端同时参与编译，可一键切换或跑同种子 A/B 对拍测试。")]
        public SkillScheduleMode scheduleMode = SkillScheduleMode.CoroutineFreeScheduler;
        /// <summary>
        /// 控制运行时自动创建的 NsLibSkillAssetLoader 是否标记为 DontDestroyOnLoad。
        /// 默认关闭（false）：随首次访问时所在的战斗场景卸载自动销毁并归还引用。
        /// 开启（true）：在过渡 Loading 场景提前 PreloadBundle、多关卡连续切场景战斗复用逻辑包，或在 Additive 临时子场景激活期间首次访问加载器时使用；
        /// 开启后退出战斗回大厅时须主动调用 NsLibSkillAssetLoader.ReleaseAll()（或 NsLibSkillAssetLoader.ReleasePreloadedBundles()）。
        /// </summary>
        [InspectorName("逻辑加载器跨场景常驻"), Tooltip(
            "控制运行时 NsLibSkillAssetLoader 是否调用 DontDestroyOnLoad（默认不开启）。\n\n" +
            "【保持关闭（默认）】：\n" +
            "进入战斗场景后才加载本场技能逻辑配置，退出战斗切场景或卸载战斗场景时由 Unity 自动销毁加载器并归还全部预加载与共享引用，业务无需手写清理。\n\n" +
            "【何时需要勾选开启】：\n" +
            "1. 在登录/大厅或独立 Loading 过渡场景提前调用 PreloadBundle 预热技能逻辑包，再 LoadScene 切入战斗场景；\n" +
            "2. 闯关、爬塔等多场战斗连续切换场景，需要跨场景一直复用同一批已预加载的技能逻辑配置；\n" +
            "3. 首次访问加载器时 Active Scene 是临时 Additive 子场景，子场景卸载后仍需保留预加载配置。\n\n" +
            "【开启后的配套要求】：\n" +
            "切场景不再自动释放逻辑配置；彻底退出战斗回大厅时，请主动调用 NsLibSkillAssetLoader.ReleaseAll()（仅清预加载包可调用 NsLibSkillAssetLoader.ReleasePreloadedBundles()）。")]
        public bool persistLogicLoaderAcrossScenes;

        [Header("被动技能系统")]
        [InspectorName("被动派生最大链式深度"), Tooltip("被动技能造成的伤害、状态或调起的派生技能再次触发其他被动的最大链式深度，防止死循环。"), Min(0)]
        public int maxPassiveChainDepth = 3;
        public static int MaxPassiveChainDepth => Current ? Mathf.Max(0, Current.maxPassiveChainDepth) : 3;
        [InspectorName("被动伤害默认不触发输出型被动"), Tooltip("开启时，被动技能或派生技能造成的结算默认不再次触发进攻视角下的伤害/暴击被动；单张被动图可显式放开并受最大链式深度封顶保护。")]
        public bool blockPassiveDamageSelfTriggerByDefault = true;
        public static bool BlockPassiveDamageSelfTriggerByDefault => !Current || Current.blockPassiveDamageSelfTriggerByDefault;

        [Header("受击系统"), InspectorName("受击派生最大链式深度"), Tooltip("受击图发射反击投射物等派生攻击再次触发对方受击的最大链式深度，防止互射反击死循环。"), Min(0)]
        public int maxReactionChainDepth = 2;
        public static int MaxReactionChainDepth => Current ? Mathf.Max(0, Current.maxReactionChainDepth) : 2;

        [SerializeField, HideInInspector] public SkillLibraryCharacter[] characters = System.Array.Empty<SkillLibraryCharacter>();
        private System.Collections.Generic.Dictionary<string, SkillLibraryCharacter> characterIndex;
        private SkillLibraryCharacter[] indexedCharacters;

        public SkillLibraryCharacter FindCharacter(string entityUid)
        {
            if (string.IsNullOrEmpty(entityUid)) return null;
            if (characterIndex == null || characters != indexedCharacters)
            {
                indexedCharacters = characters;
                characterIndex = new System.Collections.Generic.Dictionary<string, SkillLibraryCharacter>(System.StringComparer.Ordinal);
                foreach (var character in characters ?? System.Array.Empty<SkillLibraryCharacter>())
                    if (character && !string.IsNullOrEmpty(character.entityUid) && !characterIndex.ContainsKey(character.entityUid))
                        characterIndex.Add(character.entityUid, character);
            }
            return characterIndex.TryGetValue(entityUid, out var result) ? result : null;
        }

        public SkillLibraryCharacter FindCharacterForVictim(ulong victimRuntimeId) =>
            FindCharacter(GameManager.FindEntityInstance(victimRuntimeId));

        public SkillLibraryCharacter FindCharacter(EntityComponent actor)
        {
            string uid = actor ? actor.mData?.uid : null;
            if (string.IsNullOrEmpty(uid) || characters == null) return null;
            SkillLibraryCharacter first = null;
            Transform[] models = null;
            foreach (var character in characters)
            {
                if (!character || !string.Equals(character.entityUid, uid, System.StringComparison.Ordinal)) continue;
                if (!first) { first = character; continue; }
                if (models == null)
                {
                    var model = actor.ActiveModelInstance;
                    models = (model ? model.transform : actor.transform).GetComponentsInChildren<Transform>(false);
                    if (MatchesModel(first, models)) return first;
                }
                if (MatchesModel(character, models)) return character;
            }
            return first;
        }

        private static bool MatchesModel(SkillLibraryCharacter character, Transform[] models)
        {
            string fileName = Path.GetFileNameWithoutExtension(character.enemyPreviewModelBinding?.path);
            if (string.IsNullOrEmpty(fileName)) return false;
            const string cloneSuffix = "(Clone)";
            foreach (var model in models)
            {
                string name = model.name;
                if (name.EndsWith(cloneSuffix, System.StringComparison.Ordinal)) name = name.Substring(0, name.Length - cloneSuffix.Length);
                if (string.Equals(name, fileName, System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static SkillPresentationLoadMode? overrideLoadMode;
        private static SkillScheduleMode? overrideScheduleMode;
        public static SkillPresentationLoadMode PresentationLoadMode =>
            overrideLoadMode ?? (Current ? Current.presentationLoadMode : SkillPresentationLoadMode.Sync);
        public static bool UseAsyncPresentation => PresentationLoadMode == SkillPresentationLoadMode.Async;
        public static bool PresentationDisabled => PresentationLoadMode == SkillPresentationLoadMode.Disable;
        public static bool UseCoroutineFreeScheduler =>
            (overrideScheduleMode ?? (Current ? Current.scheduleMode : SkillScheduleMode.CoroutineFreeScheduler)) == SkillScheduleMode.CoroutineFreeScheduler;
        public static bool PersistLogicLoaderAcrossScenes =>
            Current && Current.persistLogicLoaderAcrossScenes;

        internal static void SetPresentationLoadModeOverride(SkillPresentationLoadMode? mode) => overrideLoadMode = mode;
        internal static void SetScheduleModeOverride(SkillScheduleMode? mode) => overrideScheduleMode = mode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticOverrides()
        {
            overrideLoadMode = null;
            overrideScheduleMode = null;
        }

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
        [InspectorName("受击目录"), Tooltip("选择存放受击图与受击条件配置的逻辑资源文件夹（如 逻辑资源/受击）。新建或复制受击图时默认保存到这里。")] public UnityEditor.DefaultAsset hitReactionFolder;
        [InspectorName("被动技能目录"), Tooltip("选择存放被动技能图与被动条件配置的逻辑资源文件夹（如 逻辑资源/被动技能）。新建或复制被动技能时默认保存到这里。")] public UnityEditor.DefaultAsset passiveSkillFolder;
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
        [InspectorName("敌方外观子物体"), Tooltip("填写敌方实体下用于显示模型的子物体名称或相对路径。Unity 试放用它找到敌方外观。")] public string enemyVisual;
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
        [InspectorName("网页角色 GLB"), Tooltip("每项配置一个要导出的角色，包含模型、骨骼动作和挂点。网页用 GLB 播放这些动作。")] public ActorBake[] actorBakes = System.Array.Empty<ActorBake>();
        [InspectorName("场景角色 GLB"), Tooltip("拖入现成的骨骼动画 GLB。使用 .glb.bytes 扩展名，Unity 会将它导入为二进制文件。留空可跳过。")] public TextAsset sceneActorGlb;
        [InspectorName("场景角色标识"), Tooltip("填写 H5 加载场景角色使用的标识。导出文件名也采用此标识。")] public string sceneActorBinding;
        [InspectorName("角色材质颜色转换着色器"), Tooltip("导出时用此着色器识别需要转换成普通颜色贴图的角色材质，例如头发材质。")] public Shader bakeDiffuseShader;
        [InspectorName("粒子采样着色器"), Tooltip("选择要采样的粒子材质所用的着色器。网页特效导出会检查粒子渲染器的材质是否使用它。")] public Shader particleShader;

        [System.Serializable]
        public sealed class ActorBake
        {
            [InspectorName("角色模型"), Tooltip("拖入这个角色的模型预制体，导出网格、蒙皮和骨骼层级。")] public GameObject model;
            [InspectorName("坐骑模型"), Tooltip("有坐骑时拖入它的模型预制体，导出时会将坐骑与角色一起采样。")] public GameObject mount;
            [InspectorName("武器模型"), Tooltip("拖入要随角色一起导出的武器预制体。每个指定的武器挂点上会放置一份。")] public GameObject weapon;
            [InspectorName("武器挂点"), Tooltip("逐项填写角色模型内实际存在的骨骼名称。网页会将武器跟随这些骨骼显示。")] public string[] weaponBones;
            [InspectorName("导出挂点"), Tooltip("逐项填写网页需要读取的骨骼名称，例如手部或武器尖端。挂点随骨骼动画移动。")] public string[] anchors;
            [InspectorName("基础动作"), Tooltip("逐项拖入要随角色一起导出的动画片段。导出时还会收集对应施放方技能使用的动作。")] public AnimationClip[] animations;
            [InspectorName("采集敌方技能动作"), Tooltip("勾选时采集敌方施放的技能动作，关闭时采集友方施放的技能动作。")] public bool opponent;
            [InspectorName("旧版角色文件名"), Tooltip("供仍在读取旧版数据的网页回退使用。GLB 按角色标识命名。")] public string file;
            [InspectorName("角色标识"), Tooltip("填写 H5 加载此角色使用的标识。导出文件名也采用此标识。")] public string binding;
        }
        public static string PathOf(Object value) => value ? UnityEditor.AssetDatabase.GetAssetPath(value) : "";
        private void OnValidate()
        {
            characterIndex = null;
            UnityEditor.EditorApplication.delayCall -= SyncAfterValidation;
            UnityEditor.EditorApplication.delayCall += SyncAfterValidation;
        }

        private void SyncAfterValidation()
        {
            if (this && this == Current && !UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) SyncCharacters();
        }

        public void SyncCharacters()
        {
            var found = Find("t:SkillLibraryCharacter", roleFolder)
                .Select(UnityEditor.AssetDatabase.GUIDToAssetPath)
                .OrderBy(path => path, System.StringComparer.Ordinal)
                .Select(UnityEditor.AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>).Where(character => character).ToArray();
            characterIndex = null;
            if (characters != null && characters.SequenceEqual(found)) return;
            if (UnityEditor.EditorApplication.isPlaying)
            {
                characters = found;
                return;
            }
            UnityEditor.Undo.RecordObject(this, "同步角色配置表");
            characters = found;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        public static string[] FindHitReactions(string filter) =>
            Find(filter, Current ? Current.hitReactionFolder : null)
                .Where(guid => UnityEditor.AssetDatabase.GetMainAssetTypeAtPath(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)) == typeof(HitReactionGraph)).ToArray();

        public static string[] FindPassives(string filter) =>
            Find(filter, Current ? Current.passiveSkillFolder : null)
                .Where(guid => UnityEditor.AssetDatabase.GetMainAssetTypeAtPath(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)) == typeof(PassiveSkillGraph)).ToArray();

        public static string[] FindSkills(string filter)
        {
            var profile = Current;
            if (!profile) return System.Array.Empty<string>();
            var folders = new[] { PathOf(profile.skillFolder), PathOf(profile.legacySkillFolder) }
                .Where(path => !string.IsNullOrEmpty(path) && UnityEditor.AssetDatabase.IsValidFolder(path)).Distinct().ToArray();
            return folders.Length == 0 ? System.Array.Empty<string>() :
                UnityEditor.AssetDatabase.FindAssets(filter, folders).Distinct()
                    .Where(guid => {
                        var type = UnityEditor.AssetDatabase.GetMainAssetTypeAtPath(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                        return type != typeof(HitReactionGraph) && type != typeof(PassiveSkillGraph);
                    }).ToArray();
        }
        public static string[] FindContent(string filter)
        {
            var profile = Current;
            if (!profile) return System.Array.Empty<string>();
            var roots = new System.Collections.Generic.HashSet<string>();
            foreach (var folder in new[] { profile.contentFolder, profile.hitReactionFolder, profile.passiveSkillFolder, profile.skillFolder, profile.legacySkillFolder, profile.roleFolder, profile.formulaFolder, profile.artFolder })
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
