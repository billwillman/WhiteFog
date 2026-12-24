using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench : EditorWindow
    {
        [SerializeField] private GraphObject graph;
        [SerializeField] private string selection;
        private Vector2 scroll;
        private GraphObject[] library;
        private string filter = "";
        private bool showLibrary;
        private SkillLibraryCharacter[] libraryCharacters;
        [SerializeField] private SkillLibraryCharacter selectedLibraryCharacter;
        [SerializeField] private int libraryCamp;
        private string characterFilter = "";
        private GraphObject[] projectSkills;
        private bool showConditions;
        private static readonly string[] EntityRoleLabels = { "施法者（自己）", "触发这个动作时传入的目标", "按 UID 指定实体", "高级：全局玩家", "高级：技能执行实例", "投射物名单中的下一目标", "上游选出的目标" };
        private static readonly int[] EntityRoleValues = { (int)EntityType.Dealer, (int)EntityType.Target, (int)EntityType.Specified, (int)EntityType.Player, (int)EntityType.Instance, (int)EntityType.NextCastTarget, (int)EntityType.SelectedTarget };
        [SerializeField] private CombatDamage executor;
        private Editor componentEditor;
        private bool showExecutor;
        [SerializeField] private EntityComponent dealer;
        [SerializeField] private EntityComponent target;
        private float cursor;
        private string message = "";
        private static readonly string[] Modes = { "单次", "执行多次", "持续执行" };
        internal const int SkillPage = 0, PassivePage = 1, HitReactionPage = 2, BuffPage = 3, FormulaPage = 4,
            PreviewPage = 5, AttributePage = 6, RolePage = 7, TagPage = 8;
        private static readonly string[] Pages = {
            "技能编辑", "被动技能", "受击处理", "Buff 状态", "公式与数值", "Preview", "全局属性定义", "角色属性", "标签 Tag",
#if SKILL_CINEMACHINE
            "全局镜头优先级定义",
#endif
        };

        [MenuItem("Window/Soft Kitty/技能工作台")]
        private static void FromMenu() => Open(Selection.activeObject as GraphObject);

        public static void Open(GraphObject asset)
        {
            var window = GetWindow<SkillWorkbench>("技能工作台");
            window.minSize = new Vector2(590, 470);
            if (asset)
            {
                window.page = SkillPage;
                window.SelectGraph(asset);
            }
            window.Show();
        }

        internal static void OpenAction(GraphObject asset, string uid)
        {
            Open(asset);
            var window = GetWindow<SkillWorkbench>();
            window.selection = uid;
            window.Repaint();
        }

        private void SelectGraph(GraphObject asset)
        {
            quickPreviewLoadToken++;
            ResetReactionTrial();
            motionTimings.Clear();
            motionParameters.Clear();
            if (asset is SkillFormula formula)
            {
                MasterGraphWindow.CloseIfEditing(formula);
                OpenFormulas(formula, false);
                return;
            }
            if (asset is PassiveSkillGraph passive)
            {
                passiveGraph = passive;
                page = PassivePage;
            }
            else if (asset is HitReactionGraph reaction)
            {
                reactionGraph = reaction;
                page = HitReactionPage;
            }
            else
            {
                ordinaryGraph = asset;
                if (page != PreviewPage) page = SkillPage;
            }
            if (asset != graph)
            {
                selectedBuffUid = null;
                friendlyTrial = new TrialRole { passives = friendlyTrial.passives };
                enemyTrial = new TrialRole { passives = enemyTrial.passives };
                trialOpening = null;
                previewDamageReport = null;
                measuredHits = null;
                measuredCaster = null;
                timelineTrialSkill = null;
                timelineTrial = null;
            }
            formulaGraph = asset;
            formulaUid = null;
            formulaFromBuff = false;
            sampleNumbers.Clear();
            MasterGraphWindow.CloseIfEditing(asset);
            graph = asset;
            if (asset) FocusLibraryRole(asset.libraryCharacter);
            motionBrowserController = null;
            if (executor && executor.mGraph != graph) { executor = null; dealer = null; target = null; }
            selection = asset is HitReactionGraph or PassiveSkillGraph ? asset.RootSet?.Uid : null;
            cursor = 0;
            scroll = Vector2.zero;
            previewScroll = Vector2.zero;
            previewDirection = 0;
            demoSkillLevel = 1;
            formulaSampleLevel = 1;
            showLibrary = false;
            showPassiveLibrary = false;
            message = "";
            demoQueued = false;
            demoResult = null;
            lastCaster = lastReceiver = null;
            if (Event.current != null) GUI.FocusControl(null);
        }

        private void OnConfigurationChanged()
        {
            passiveGraph = null;
            passiveLibrary = null;
            passivePreviewChoices = null;
            passivePreviewSkill = null;
            reactionGraph = null;
            friendlyTrial = new TrialRole();
            enemyTrial = new TrialRole();
            sceneDealerPassives.Clear();
            sceneTargetPassives.Clear();
            SelectGraph(null);
            library = projectSkills = null;
            libraryCharacters = null;
            selectedLibraryCharacter = null;
            selectedBuffUid = attributeUid = null;
            filter = characterFilter = tagSearch = "";
            SelectTag(null);
            ResetAttributeReview();
            page = SkillPage;
            Repaint();
        }

        private bool guiPlayModeLocked;
        private bool pendingPlayModeFocusClear;
        private bool guiLayoutSelectionInitialized;
        private string guiLayoutSelection;

        internal static bool IsPlayModeLocked => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;
        internal bool CanShowNodeMoveButtons => !guiPlayModeLocked && !IsPlayModeLocked;

        private string ActiveLayoutSelection
        {
            get
            {
                if (Event.current == null || Event.current.type == EventType.Layout || !guiLayoutSelectionInitialized)
                {
                    guiLayoutSelection = selection;
                    guiLayoutSelectionInitialized = true;
                }
                return guiLayoutSelection;
            }
        }

        private void SelectTimelineNode(string uid)
        {
            selection = uid;
            GUI.FocusControl(null);
            Repaint();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            guiPlayModeLocked = IsPlayModeLocked;
            pendingPlayModeFocusClear = true;
            guiLayoutSelectionInitialized = false;
            Repaint();
            EditorApplication.delayCall += () =>
            {
                if (this)
                {
                    guiPlayModeLocked = IsPlayModeLocked;
                    Repaint();
                }
            };
        }

        private void OnProjectChange() { nativeDamageGraphs = null; passivePreviewChoices = null; passiveLibrary = null; reactionLibrary = null; projectSkills = null; library = null; libraryCharacters = null; RefreshMotionTimings(); }
        private void OnEnable()
        {
            guiPlayModeLocked = IsPlayModeLocked;
            guiLayoutSelectionInitialized = false;
            GameSkillContentEditor.ConfigurationChanged += OnConfigurationChanged;
            Undo.undoRedoPerformed += RefreshMotionTimings;
            Undo.postprocessModifications += OnMotionAssetEdited;
            EditorApplication.update += UpdateDemoPreview;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnPreviewSceneLoaded;
        }
        private void OnDisable()
        {
            GameSkillContentEditor.ConfigurationChanged -= OnConfigurationChanged;
            ResetReactionTrial();
            PassiveSkillRunner.OnPassiveTriggered -= RecordPassiveTrigger;
            ReleasePreviewCamera();
            Undo.undoRedoPerformed -= RefreshMotionTimings;
            Undo.postprocessModifications -= OnMotionAssetEdited;
            EditorApplication.update -= UpdateDemoPreview;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnPreviewSceneLoaded;
            if (componentEditor) DestroyImmediate(componentEditor);
        }

        private void OnGUI()
        {
            if (pendingPlayModeFocusClear)
            {
                pendingPlayModeFocusClear = false;
                GUIUtility.hotControl = 0;
                GUIUtility.keyboardControl = 0;
            }
            if (Event.current.type == EventType.Layout)
            {
                guiPlayModeLocked = IsPlayModeLocked;
                guiLayoutSelection = selection;
                guiLayoutSelectionInitialized = true;
            }
            DrawContentPicker();
            if (!GameSkillPaths.Current)
            {
                EditorGUILayout.HelpBox("首次使用可一键创建游戏目录、战斗数据库和试放场景。已有配置可拖入上方引用框。", MessageType.Info);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("一键搭建技能环境")) SetUpSkillEnvironment();
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (page < 0 || page >= Pages.Length) page = SkillPage;
#if SKILL_CINEMACHINE
                int nextPage = position.width < 1290
                    ? GUILayout.SelectionGrid(page, Pages, 5, EditorStyles.toolbarButton, GUILayout.Height(52))
                    : GUILayout.Toolbar(page, Pages, GUILayout.Height(26));
#else
                int nextPage = GUILayout.Toolbar(page, Pages, GUILayout.Height(26));
#endif
                if (nextPage != page)
                {
                    string prevBuffUid = selectedBuffUid;
                    if ((nextPage == SkillPage || nextPage == PreviewPage) &&
                        (graph is HitReactionGraph or PassiveSkillGraph || page == BuffPage && graph != ordinaryGraph || !graph && ordinaryGraph))
                    {
                        SelectGraph(ordinaryGraph);
                        selectedBuffUid = prevBuffUid;
                    }
                    if (nextPage == PassivePage && graph != passiveGraph || nextPage == HitReactionPage && graph != reactionGraph)
                    {
                        var previousSkill = ordinaryGraph;
                        SelectGraph(nextPage == PassivePage ? (GraphObject)passiveGraph : reactionGraph);
                        ordinaryGraph = previousSkill;
                        selectedBuffUid = prevBuffUid;
                    }
                    page = nextPage;
                }
                if (GUILayout.Button("制作流程", GUILayout.Width(80), GUILayout.Height(26)))
                    SkillProductionGuideWindow.Open();
            }
#if SKILL_CINEMACHINE
            if (page == CameraPriorityPage) { DrawCameraPriorities(GameSkillPaths.Current); return; }
#endif
            if (!GameSkillPaths.Current.mccSettings && page != TagPage)
            {
                EditorGUILayout.HelpBox("当前配置还缺少 MCC 数据设置。点击「查看配置」绑定包含属性库、实体库和 Buff 库的设置资产。", MessageType.Info);
                return;
            }
            if (page != TagPage && GameSkillPaths.Current.mccSettings != SGD_Settings.Instance)
            {
                EditorGUILayout.HelpBox("总配置已绑定。MCC 当前仍在使用另一份数据设置。请重开工程使新设置生效，再编辑战斗数据或试放。", MessageType.Warning);
                return;
            }
            if (page == PassivePage) { DrawPassivePage(); return; }
            if (page == HitReactionPage)
            {
                DrawHitReactionPage();
                return;
            }
            if (page == PreviewPage)
            {
                DrawPreviewPage();
                return;
            }
            if (page == AttributePage)
            {
                DrawAttributePage();
                return;
            }
            if (page != SkillPage)
            {
                pageScroll = EditorGUILayout.BeginScrollView(pageScroll);
                if (page == TagPage) DrawTagPage();
                else if (page == RolePage) DrawRolePage();
                else if (page == BuffPage) DrawBuffPage();
                else if (page == FormulaPage) DrawFormulaPage();
                EditorGUILayout.EndScrollView();
                return;
            }
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            DrawSkillLibraryButton();
            if (GUILayout.Button("新建技能", EditorStyles.toolbarButton))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("空白技能"), false, () => NewSkill("NewSkill", 0, false));
                menu.AddItem(new GUIContent("单次伤害"), false, () => NewSkill("SingleHit", 1, false));
                menu.AddItem(new GUIContent("三段伤害"), false, () => NewSkill("TripleHit", 3, false));
                menu.AddItem(new GUIContent("单体治疗"), false, () => NewSkill("SingleHeal", 1, true));
                var states = GameManager.OverTimeEffectData;
                if (states && states.overTimeEffects.Count > 0)
                    foreach (var effect in states.overTimeEffects)
                    {
                        string uid = effect.uid;
                        menu.AddItem(new GUIContent("目标有状态时按攻击自疗/" + effect.name + " · " + uid),
                            false, () => NewSkill("条件自疗", 0, true, uid));
                    }
                else menu.AddDisabledItem(new GUIContent("目标有状态时按攻击自疗（请先配置状态库）"));
                menu.ShowAsContext();
            }
            if (graph && GUILayout.Button("复制技能", EditorStyles.toolbarButton))
            {
                string path = GameSkillContentEditor.SaveAssetPath("复制技能", graph.name + "_Copy", "asset", "选择副本位置", GameSkillPaths.PathOf(GameSkillPaths.Current?.skillFolder));
                if (!string.IsNullOrEmpty(path))
                {
                    MasterGraphWindow.CloseIfEditing(graph);
                    SaveSkillAndLevels(graph);
                    path = AssetDatabase.GenerateUniqueAssetPath(path);
                    if (AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(graph), path)) SelectGraph(AssetDatabase.LoadAssetAtPath<GraphObject>(path));
                }
            }
            if (graph && GUILayout.Button("打开节点图", EditorStyles.toolbarButton)) OpenNodeGraphFromWorkbench(graph);
            if (graph && GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveSkillAndLevels(graph);
            if (graph is OriginalSkillGraph local && !string.IsNullOrWhiteSpace(GameSkillPaths.Current?.battleOutput) && GUILayout.Button("导出 H5 战斗包", EditorStyles.toolbarButton))
            {
                SaveSkillAndLevels(graph);
                try { LocalBattleSkillExport.Export(local); }
                catch (Exception error) { Debug.LogException(error); EditorUtility.DisplayDialog("导出失败", error.Message, "确定"); }
            }
            if (GUILayout.Button("使用手册", EditorStyles.toolbarButton))
            {
                string manual = Path.GetFullPath(Path.Combine(Application.dataPath, "../docs/MCC技能工作台操作手册.html"));
                if (File.Exists(manual)) Application.OpenURL(new Uri(manual).AbsoluteUri);
                else ShowNotification(new GUIContent("手册位置：docs/MCC技能工作台操作手册.html"));
            }
            EditorGUILayout.EndHorizontal();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (showLibrary || !graph) DrawLibrary();
            else
            {
                if (MasterGraphWindow.IsEditing(graph))
                {
                    EditorGUILayout.HelpBox("该资产正在节点图窗口编辑。切回工作台会保存当前节点图。", MessageType.Info);
                    if (GUILayout.Button("切回工作台编辑")) MasterGraphWindow.CloseIfEditing(graph);
                }
                else if (graph.RootSet == null || graph.RootSet.Uid != "Node0")
                {
                    if (GUILayout.Button("初始化技能时间轴")) Change(() => graph.RootSet = EmptyRoot());
                }
                else
                {
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(graph.name, EditorStyles.largeLabel);
                    if (!string.IsNullOrWhiteSpace(graph.GetSummary)) EditorGUILayout.HelpBox(graph.GetSummary, MessageType.None);
                    DrawSkillWorkspace(graph.RootSet);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawSkillSettings(Root root)
        {
            foreach (var table in BoundLevelTables(graph)) DrawLevelTable(table);
            var owner = (SkillLibraryCharacter)SkillFieldHelp.ObjectField("所属角色", graph.libraryCharacter, typeof(SkillLibraryCharacter), false, "将技能归入该角色的技能库。选择角色后，可在对应阵营和角色名下找到这项技能。");
            if (owner != graph.libraryCharacter)
            {
                Change(() => graph.libraryCharacter = owner);
                FocusLibraryRole(owner);
            }
            if (owner && GUILayout.Button("编辑「" + owner.name + "」角色属性"))
            {
                FocusLibraryRole(owner);
                page = RolePage;
            }
            bool opponent = SkillFieldHelp.Popup("默认施放方",
                graph.previewAsOpponent ? 1 : 0, new[] { "主角", "怪物" }, "决定快速试放时由主角还是怪物出招。是否需要先选人由「施法方式」决定。") == 1;
            bool free = SkillFieldHelp.Popup("施法方式", graph.castWithoutTarget ? 1 : 0, new[] { "先选目标再出招", "无需目标，直接出招" }, "直接出招时名单为空。投射物或武器碰到谁，命中分支就收到谁。") == 1;
            if (free != graph.castWithoutTarget) Change(() => graph.castWithoutTarget = free);
            if (free)
            {
                EditorGUILayout.LabelField("本次施法名单为空，没有主目标。空场也能出招。", EditorStyles.wordWrappedLabel);
                if (graph.useLocalCastRule || graph.primaryTargetRule || graph.castTargetLimit != 1)
                    EditorGUILayout.LabelField("已存选目标配置", (graph.useLocalCastRule ? "本技能规则" : graph.primaryTargetRule ? graph.primaryTargetRule.name : "默认规则 · 上限 " + graph.castTargetLimit) + "（选目标出招时生效）");
            }
            else DrawRuleReference();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("设置试放双方", GUILayout.ExpandWidth(false)))
                {
                    page = PreviewPage;
                    previewMode = 1;
                    previewScroll = Vector2.zero;
                    GUIUtility.ExitGUI();
                }
            }
            if (opponent != graph.previewAsOpponent) Change(() => graph.previewAsOpponent = opponent);
            if (!IsBuffDesignGraph(graph) && !IsNativeDamageGraph(graph))
            {
                var levels = (SkillLevelTable)EditorGUILayout.ObjectField(new GUIContent("技能公共等级表",
                    "施法开始时读取 level.<列名>，入口条件、动作条件、冷却公式和状态变量覆写均可使用。"),
                    graph.skillLevelTable, typeof(SkillLevelTable), false);
                if (levels != graph.skillLevelTable) Change(() => graph.skillLevelTable = levels);
                graph.dynamicVariables ??= new List<SkillDynamicVariableDef>();
                DrawVariableDeclarations(graph.dynamicVariables, graph, BoundLevelTables(graph), Change);
                SkillTagRulesGui.DrawActiveSkill(graph, Change);
            }
            var entries = root.Triggers.Where(t => root.inputPort[0].uid.Contains(t.Uid + "#0")).ToList();
            showConditions = EditorGUILayout.Foldout(showConditions, "技能入口条件   " + entries.Sum(t => t.inputPort[0].uid.Count) + " 项", true);
            if (showConditions) DrawEntryConditions(root, entries);
        }

        private void DrawSkillWorkspace(Root root, float width = 0f)
        {
            var sources = ExecutionSources(root);
            if (width <= 0f) width = position.width;
            bool wide = width >= 1180;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawTimeline(root, sources);
                    if (!wide) DrawWorkspaceInspector(root, sources);
                }
                if (wide)
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width * .40f)))
                        DrawWorkspaceInspector(root, sources);
            }
        }

        private void DrawWorkspaceInspector(Root root, ILookup<string, NodeBase> sources)
        {
            string activeUid = ActiveLayoutSelection;
            if (guiPlayModeLocked) EditorGUILayout.HelpBox("Play 中可检查时间轴和节点配置。退出 Play 后可修改技能。", MessageType.Info);
            var branch = root.Branchs.Find(b => b.Uid == activeUid && b.Type == BranchType.Action);
            if (branch != null)
            {
                using (new EditorGUI.DisabledScope(guiPlayModeLocked)) DrawActionBranch(root, branch, sources);
                return;
            }
            var selected = root.Actions.Find(x => x.Uid == activeUid);
            if (selected == null || IsSourceTime(selected))
            {
                if (graph is HitReactionGraph reaction)
                {
                    using (new EditorGUI.DisabledScope(guiPlayModeLocked)) DrawReactionEntry(reaction);
                    return;
                }
                if (page == BuffPage)
                {
                    using (new EditorGUI.DisabledScope(guiPlayModeLocked)) DrawBuffEntryInspector(root);
                    return;
                }
                EditorGUILayout.LabelField("技能属性与入口条件", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(guiPlayModeLocked)) DrawSkillSettings(root);
                return;
            }
            EditorGUILayout.LabelField("节点检查器", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(guiPlayModeLocked)) DrawAction(selected, sources);
        }

        private void DrawSkillLibraryButton()
        {
            if (GUILayout.Button("技能库", EditorStyles.toolbarButton, GUILayout.Width(62))) showLibrary = !showLibrary;
        }

        private void FocusLibraryRole(SkillLibraryCharacter character)
        {
            selectedLibraryCharacter = character;
            libraryCamp = character ? (int)character.camp : 2;
            characterFilter = "";
        }

        private static int DrawSubTabs(string label, int selected, string[] options)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, EditorStyles.miniBoldLabel, GUILayout.Width(48));
                return GUILayout.Toolbar(selected, options, EditorStyles.miniButton,
                    GUILayout.Width(options.Length * 84), GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        private static readonly string[] CampLabels = { "友方", "敌方", "未归属" };

        private SkillLibraryCharacter[] LibraryRoles => libraryCharacters ??= FindLibraryRoles().ToArray();

        private static IEnumerable<SkillLibraryCharacter> FindLibraryRoles() => GameSkillPaths.Find("t:SkillLibraryCharacter", GameSkillPaths.Current?.roleFolder)
            .Select(id => AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(id)))
            .Where(c => c).OrderBy(c => c.name).ThenBy(c => AssetDatabase.GetAssetPath(c));

        private static readonly string[] RoleCamps = { "友方", "敌方" };

        private bool DrawRoleSelector(bool includeUnassigned)
        {
            int camp = DrawSubTabs("阵营", includeUnassigned ? libraryCamp : Mathf.Min(libraryCamp, 1), includeUnassigned ? CampLabels : RoleCamps);
            if (camp != libraryCamp)
            {
                libraryCamp = camp;
                selectedLibraryCharacter = null;
                characterFilter = "";
                filter = "";
            }
            if (camp < 2)
            {
                characterFilter = SkillFieldHelp.TextField("查找角色", characterFilter, "按输入文字筛选当前阵营的角色。清空后显示全部角色。");
                var roles = LibraryRoles.Where(c => c && (int)c.camp == camp &&
                    c.name.IndexOf(characterFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                if (roles.Length == 0)
                {
                    selectedLibraryCharacter = null;
                    EditorGUILayout.HelpBox(string.IsNullOrEmpty(characterFilter) ?
                        "此阵营还没有角色。可在 Project 中创建「Soft Kitty/技能库角色」。" : "没有匹配的角色。", MessageType.Info);
                    return false;
                }
                int index = Mathf.Max(0, Array.IndexOf(roles, selectedLibraryCharacter));
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(16);
                    GUILayout.Label("角色", EditorStyles.miniLabel, GUILayout.Width(32));
                    var labels = roles.Select(c => new GUIContent(c.name, AssetDatabase.GetAssetPath(c))).ToArray();
                    float available = Mathf.Max(80, EditorGUIUtility.currentViewWidth - 90);
                    float width = Mathf.Min(available, Mathf.Max(80, labels.Max(c => EditorStyles.radioButton.CalcSize(c).x) + 12));
                    int columns = Mathf.Clamp((int)(available / width), 1, roles.Length);
                    index = GUILayout.SelectionGrid(index, labels, columns, EditorStyles.radioButton, GUILayout.Width(columns * width));
                }
                if (selectedLibraryCharacter != roles[index]) filter = "";
                selectedLibraryCharacter = roles[index];
            }

            return true;
        }

        private void DrawLibrary()
        {
            if (!DrawRoleSelector(true)) return;
            int camp = libraryCamp;
            filter = SkillFieldHelp.TextField("查找技能", filter, "按名称或编号筛选技能列表。清空后恢复当前分类下的完整列表。");
            if (library == null)
                library = GameSkillPaths.FindSkills("t:OriginalSkillGraph")
                    .Select(id => AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(id)))
                    .Where(skill => skill && skill.sourceId > 0 && !string.IsNullOrEmpty(skill.sourceVersion))
                    .OrderBy(skill => skill.sourceId).ToArray();
            if (projectSkills == null)
                projectSkills = GameSkillPaths.FindSkills("t:GraphObject")
                    .Select(id => AssetDatabase.LoadAssetAtPath<GraphObject>(AssetDatabase.GUIDToAssetPath(id)))
                    .Where(g => g && g.GetType() == typeof(GraphObject) && g.RootSet?.ClassName == "Combat")
                    .OrderBy(g => g.name).ToArray();

            var owner = camp == 2 ? null : selectedLibraryCharacter;
            bool any = false;
            foreach (var skill in library.Concat(projectSkills))
            {
                if (!skill || skill.libraryCharacter != owner) continue;
                string label = skill is OriginalSkillGraph original ? original.sourceId + "  " + skill.name : skill.name;
                if (label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                any = true;
                if (GUILayout.Button(new GUIContent(label, AssetDatabase.GetAssetPath(skill)), EditorStyles.miniButton))
                    SelectGraph(skill);
            }
            if (!any) EditorGUILayout.HelpBox("当前列表没有匹配的技能。", MessageType.Info);
        }

        private static Root EmptyRoot()
        {
            var root = new Root();
            root.Reset();
            return root;
        }

        private void NewSkill(string nameHint, int count, bool healing, string requiredStatus = null)
        {
            string path = GameSkillContentEditor.SaveAssetPath("新建技能", nameHint, "asset", "选择新技能的位置", GameSkillPaths.PathOf(GameSkillPaths.Current?.skillFolder));
            if (string.IsNullOrEmpty(path)) return;
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            var asset = CreateInstance<GraphObject>();
            asset.libraryCharacter = selectedLibraryCharacter;
            asset.previewAsOpponent = selectedLibraryCharacter && selectedLibraryCharacter.camp == SkillLibraryCharacter.Camp.Enemy;
            asset.RootSet = requiredStatus == null ? CreateSkillRoot(count, healing) : CreateConditionalHeal(requiredStatus);
            AssetDatabase.CreateAsset(asset, path);
            SelectGraph(asset);
            projectSkills = null;
        }

        internal static Root CreateSkillRoot(int count, bool healing)
        {
            var root = EmptyRoot();
            if (count == 0) return root;
            AddCondition(root, "EntityExist");
            float amount = count > 1 ? 7f : 30f;
            var action = healing ? AddCappedHeal(root, .1f, amount) : AddAction(root, "AttributeChange", .1f);
            if (!healing)
            {
                action.StringValues[0] = "chp";
                action.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                var amtVar = BoundVariableOnPort(root, action, 2);
                if (amtVar != null) amtVar.Constant = amount;
            }
            action.Type = count == 1 ? ActionType.Only_Once : ActionType.Multiple_Time;
            action.Count = count;
            action.Interval = .2f;
            return root;
        }

        private void Change(System.Action write)
        {
            Undo.RegisterCompleteObjectUndo(graph, "编辑技能");
            write();
            if (graph is HitReactionGraph reaction) reaction.RefreshAutoDuration();
            graph.InvalidateCompiledGraph();
            EditorUtility.SetDirty(graph);
            Repaint();
        }

        private static float Span(Action a)
        {
            if (a.ClassName == "BoneHitbox" && a.boneHitbox != null)
                return a.boneHitbox.seconds + (FormulaImpactAction.SegmentCount(a) - 1) * Mathf.Max(.01f, a.Interval);
            float sampleSpan = a.ClassName == "SampleAreaPoints" ? SampleAreaPointsAction.EstimateEmissionSpan(a) : 0f;
            if (a.Type == ActionType.For_X_Seconds) return a.KeepTime + sampleSpan;
            if (a.Type == ActionType.Multiple_Time) return Mathf.Max(0, a.Count - 1) * Mathf.Max(.01f, a.Interval) + sampleSpan;
            return sampleSpan;
        }

        internal static bool IsSourceTime(Action node) =>
            node.ClassName == "OriginalSkillVisual" && node.IntValues.Count > 0 &&
            (node.IntValues[0] == 4 || node.IntValues[0] == 5);

        internal static string SourceTimeHelp(Action node)
        {
            string time = node.WaitTime.ToString("0.###") + " 秒";
            return node.IntValues[0] == 4
                ? "原作在施法后 " + time + " 记录收招。此处仅供对照原作时序，不会切回待机、结束施法或触发伤害。手动新建技能无需添加。"
                : "原作在施法后 " + time + " 记录位移时点。此处仅供对照原作时序。角色移动由实际的位移动作控制。手动新建技能无需添加。";
        }

        // MCC dispatches actions through the upstream node's output port.
        internal static ILookup<string, NodeBase> ExecutionSources(Root root)
        {
            var owners = new NodeBase[] { root }.Concat(root.Branchs).Concat(root.Actions);
            return (from owner in owners
                    from port in owner.outputPort
                    where port.Type == "RootOut" || port.Type == "BranchOutAction"
                    from link in port.uid
                    select new { link, owner }).ToLookup(edge => edge.link, edge => edge.owner);
        }

        internal static bool IsHitSource(NodeBase source, GraphObject skill) => source is Action action &&
            (action.ClassName == "HitKnockback" && action.knockback?.enableWallCheck == true || action.ClassName == "BoneHitbox" || action.ClassName is "SelectTarget" or "CountTargets" or "SampleAreaPoints" || action.ProducesStatusRemovalResult || action.ClassName == "RedirectProjectile" || action.EmitsSettledHit || SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action) || action.ClassName == "OriginalSkillVisual" && action.IntValues.FirstOrDefault() == 6 &&
             OriginalSkillVisualAction.EffectFor(action, skill as OriginalSkillGraph)?.triggerHit == true);

        internal static string HitSourceLabel(Action action) =>
            action.WaitTime.ToString("0.###") + "s " + (action.ClassName == "HitKnockback" || action.ClassName == "BoneHitbox" || action.ClassName is "SelectTarget" or "CountTargets" or "SampleAreaPoints" || action.ProducesStatusRemovalResult || action.ClassName == "RedirectProjectile" || action.EmitsSettledHit ? ActionName(action) :
                SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action) ? "投射物" : "轨道特效") + " " + action.Uid;

        internal static string HitEventName(Action source)
        {
            if (source.ClassName == "HitKnockback") return "撞墙触发";
            if (source.ClassName == "SampleAreaPoints") return "每个采样位置";
            if (source.ClassName == "CountTargets") return "统计完成后";
            if (source.ProducesStatusRemovalResult) return "状态移除结算后";
            if (source.ClassName == "SelectTarget") return source.EffectiveSelection?.Limit > 1 ? "每个选中目标" : "找到目标时";
            if (source.ClassName == "BoneHitbox") return "骨骼命中盒碰到受击体时";
            if (source.EmitsSettledHit) return "每段伤害结算成功时";
            if (CountsProjectileHits(source)) return "投射物接触受击体时";
            return "轨道特效判定接触时";
        }

        internal static bool CountsProjectileHits(Action source) =>
            SkillProjectile.IsLaunch(source) || SkillProjectile.IsImpactLaunch(source) || source.ClassName == "RedirectProjectile";

        internal static string HitTiming(Action source, Action child)
        {
            if (source.ClassName == "SampleAreaPoints") return SampleAreaPointsAction.FilterTimingLabel(child);
            return CountsProjectileHits(source)
                ? (child.projectileHitNumber > 0 ? $" · 仅第 {child.projectileHitNumber} 次命中" : " · 每次命中") : "";
        }

        internal static string HitEventSource(Action source) => source.Uid + " · " + HitEventName(source);

        internal static string HitActionLabel(Action action)
        {
            if (action.ClassName != "FormulaImpact") return ActionName(action) + " " + action.Uid;
            var calculation = action.calculation;
            string segment = calculation?.independentSegment == true ? "第" + calculation.logicIndex + "段" : "";
            return segment + "命中结算 " + action.Uid;
        }

        internal static string CalculationSource(Action action)
        {
            var c = action.calculation;
            if (c == null) return "未配置结算";
            if (c.EffectiveMode == SkillCalculation.Mode.NativeGraph) return c.nativeGraph ? c.nativeGraph.name : "未绑定伤害图";
            return c.ActiveFlow ? c.ActiveFlow.name : c.UsesLinkedAssets ? "节点内的公式" : "未绑定伤害流程";
        }

        private void DrawTimeline(Root root, ILookup<string, NodeBase> sources)
        {
            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            var reaction = graph as HitReactionGraph;
            bool buffMode = page == BuffPage;
            GUILayout.Label(reaction ? "受击时间轴" : buffMode ? "周期执行时间轴" : "施法时间轴", EditorStyles.boldLabel);
            if (GUILayout.Toggle(selection == root.Uid, reaction ? "受击入口" : buffMode ? "周期触发入口条件" : "技能属性与入口条件", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
            {
                if (selection != root.Uid) SelectTimelineNode(root.Uid);
            }
            if (!guiPlayModeLocked && GUILayout.Button("添加动作", GUILayout.Width(95)))
            {
                var menu = new GenericMenu();
                AddBranchChoice(menu, root, 0);
                if (!reaction) menu.AddItem(new GUIContent("打断施法"), false, () => Change(() =>
                {
                    var interrupt = AddAction(root, "Event", cursor);
                    interrupt.StringValues[0] = Entity.InterruptCastEvent;
                    selection = interrupt.Uid;
                }));
                AddActionChoices(menu, (key, stage) => Change(() =>
                    selection = AddWorkspaceAction(root, key, stage, cursor).Uid), parent: root);
                var cooldown = GameSkillPaths.Current?.cooldownCatalog;
                if (cooldown && !reaction && !buffMode)
                    foreach (var rule in cooldown.eventRules)
                    {
                        if (rule == null || !rule.AppliesTo(graph) || string.IsNullOrEmpty(rule.eventUid) || rule.amountSeconds <= 0) continue;
                        var eventRule = rule;
                        var item = new GUIContent("施放时冷却事件/" + eventRule.eventUid);
                        if (root.Actions.Any(a => a.ClassName == "Event" && a.StringValues.ElementAtOrDefault(0) == eventRule.eventUid))
                            menu.AddDisabledItem(item);
                        else menu.AddItem(item, false, () => Change(() =>
                        {
                            var action = AddConfiguredAction(root, "Event", 0, 0f);
                            action.StringValues[0] = eventRule.eventUid;
                            action.BoolValues[0] = true;
                            BindEntityRole(root, action, 1, EntityType.Dealer);
                            BindConstantVariable(root, action, 2, eventRule.amountSeconds);
                            selection = action.Uid;
                        }));
                    }
                menu.ShowAsContext();
            }
            if (!guiPlayModeLocked && !(graph is SkillFormula) && GUILayout.Button(new GUIContent("归并重复节点",
                "无损归并当前技能图中重复的实体/变量输入节点，以及同构的命中结算下游子图。可用撤销恢复。"), GUILayout.ExpandWidth(false)))
            {
                GraphOptimizeStats optStats = default;
                Change(() => optStats = OptimizeGraph(graph));
                ShowNotification(new GUIContent(optStats.AnyChanged
                    ? $"已归并：实体 {optStats.mergedEntities}、变量 {optStats.mergedVariables}、子动作 {optStats.mergedActions}"
                    : "当前已是最简结构"));
            }
            if (!guiPlayModeLocked && GUILayout.Button(new GUIContent("清理游离节点",
                "清理当前技能中从施法入口无法到达的动作、条件和输入节点。可用撤销恢复。"), GUILayout.ExpandWidth(false)))
                CleanCurrentSkill(root);
            EditorGUILayout.EndHorizontal();
            var rows = BuildTimelineDisplay(root);
            var branches = root.Branchs.Where(b => b.Type == BranchType.Action).ToList();
            if (selection != root.Uid && !branches.Any(b => b.Uid == selection) && !rows.Any(row => row.data.action.Uid == selection))
            {
                selection = rows.FirstOrDefault(row => !IsSourceTime(row.data.action))?.data.action.Uid ?? root.Uid;
                if (Event.current == null || Event.current.type == EventType.Layout)
                {
                    guiLayoutSelection = selection;
                    guiLayoutSelectionInitialized = true;
                }
            }
            var timed = rows.Where(row => row.data.start == root).Select(row => row.data.action).Distinct().ToArray();
            var motions = timed.ToDictionary(a => a, MotionTimeline);
            float end = timed.Select(a => a.WaitTime + Span(a) + (motions[a]?.seconds
                ?? (TimelineClip(a, out _, out var clipSeconds) ? clipSeconds : 0f))).DefaultIfEmpty(0).Max();
            float reactionEnd = reaction ? (reaction.entry.overrideDuration ? reaction.entry.manualDuration : reaction.ComputeAutoDuration()) : 0f;
            float horizon = Mathf.Max(2, Mathf.Max(end, reactionEnd) + .4f);
            cursor = SkillFieldHelp.Slider("时间游标（秒）", cursor, 0, horizon, "所有轨道共用施法时间刻度。拖动标尺移动游标，点击轨道选择动作并定位时间。");
            var ruler = TimelineLane(EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight));
            float step = TimelineTickStep(horizon, ruler.width);
            DrawTimelineRuler(ruler, horizon, step);
            void DrawReactionEnd(Rect rect)
            {
                if (reaction) EditorGUI.DrawRect(new Rect(rect.x + rect.width * reactionEnd / horizon, rect.y, 2, rect.height), Color.yellow);
            }
            DrawReactionEnd(ruler);
            if (reaction) EditorGUILayout.LabelField($"黄色参考线 · 受击结束 {reactionEnd:0.###} 秒", EditorStyles.miniLabel);
            foreach (var branch in branches)
                if (GUILayout.Toggle(selection == branch.Uid, BranchTimelineLabel(branch, sources), EditorStyles.miniButton))
                {
                    if (selection != branch.Uid) SelectTimelineNode(branch.Uid);
                }

            foreach (var displayRow in rows)
            {
                var (action, start, branch, depth) = displayRow.data;
                var row = EditorGUILayout.GetControlRect(false, 24);
                var name = TimelineLabel(row);
                var lane = TimelineLane(row);
                float indent = Mathf.Min(depth, 4) * 12;
                name.xMin += indent;
                bool absolute = start == root;
                bool reference = IsSourceTime(action);
                var parent = start as Action;
                string origin = parent == null ? (absolute ? (reaction ? "受击开始" : buffMode ? "每跳触发" : "施法开始") : "未连接到入口") :
                    parent.Uid + " · " + (IsHitSource(parent, graph) ? HitEventName(parent) : "动作输出");
                if (!string.IsNullOrEmpty(branch)) origin += " · " + branch;
                string delay = action.WaitTime > 0 ? $"延迟 {action.WaitTime:0.###} 秒执行" : "立即执行";
                string detail = absolute ? origin : origin + " → " + delay;
                if (displayRow.isSharedReference && !string.IsNullOrEmpty(displayRow.primaryParentUid))
                    detail += $"（与 {displayRow.primaryParentUid} 共用同一套下游链）";
                string label = absolute ? $"{action.WaitTime:0.###} s　{ActionName(action)} · {action.Uid}" :
                    (parent == null ? "" : displayRow.isSharedReference ? "↳ [共用] " : "↳ ") + HitActionLabel(action);
                if (!string.IsNullOrEmpty(branch)) label = branch + " → " + label;
                var timing = absolute ? motions[action] : null;
                string clipName = "";
                float clipSeconds = 0f;
                bool hasClipBand = absolute && timing == null && TimelineClip(action, out clipName, out clipSeconds);
                if (timing != null) label += " · " + TimingLabel(timing);
                else if (hasClipBand) label += " · " + clipSeconds.ToString("0.00") + " 秒";
                if (reference)
                {
                    label = $"原作参考　{action.WaitTime:0.###} s　" + (action.IntValues[0] == 5 ? "位移时点" : "收招时点");
                    string help = action.Uid + "　" + SourceTimeHelp(action);
                    GUI.Label(new Rect(name.x, name.y, name.width - 22, name.height), new GUIContent(label, help), EditorStyles.miniLabel);
                    SkillFieldHelp.Button(new Rect(name.xMax - 20, name.y, 20, name.height), label, help);
                }
                else
                {
                    if (!absolute) detail += TimelineEventDetail(root, action);
                    var selected = selection == action.Uid;
                    if (selected && CanShowNodeMoveButtons) DrawTimelineMoveButtons(displayRow, ref name);
                    if (GUI.Toggle(name, selected, new GUIContent(label, detail), EditorStyles.miniButton) != selected)
                    {
                        if (absolute) cursor = action.WaitTime;
                        SelectTimelineNode(action.Uid);
                    }
                }
                DrawTimelineGrid(lane, horizon, step);
                if (absolute)
                {
                    if (timing != null) DrawMotionBands(lane, horizon, action, timing);
                    else if (hasClipBand) DrawAudioBand(lane, horizon, action, clipName, clipSeconds, selection == action.Uid);
                    else
                    {
                        Color color = reference ? Color.gray : selection == action.Uid ? new Color(.32f,.83f,.66f) : new Color(.35f,.55f,.63f);
                        EditorGUI.DrawRect(new Rect(lane.x + lane.width * action.WaitTime / horizon, lane.y + 2,
                            Mathf.Max(3, lane.width * (reaction ? Mathf.Max(0f, HitReactionGraph.ActionDuration(action) - action.WaitTime) : Span(action)) / horizon), lane.height - 4), color);
                    }
                }
                else GUI.Label(new Rect(lane.x + 4, lane.y, lane.width - 4, lane.height), new GUIContent(detail, detail), EditorStyles.miniLabel);
                DrawTimelineCursor(lane, horizon);
                DrawReactionEnd(lane);
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && lane.Contains(Event.current.mousePosition))
                {
                    cursor = Mathf.Clamp01((Event.current.mousePosition.x - lane.x) / lane.width) * horizon;
                    if (!reference && selection != action.Uid) SelectTimelineNode(action.Uid);
                    else Repaint();
                    Event.current.Use();
                }
            }
            if (rows.Count == 0 && branches.Count == 0) EditorGUILayout.HelpBox("将游标移到起始时间，点击「添加动作」。", MessageType.Info);
        }

        private bool TimelineClip(Action action, out string clipName, out float seconds)
        {
            if (action.ClassName == "LinkEffect")
            {
                clipName = LinkEffectSummary(action);
                seconds = action.linkEffect?.seconds ?? 1f;
                return true;
            }
            if (action.ClassName == "CinemachineTrack")
            {
                clipName = CameraTrackSummary(action);
                seconds = CinemachineTrackAction.Duration(action);
                return true;
            }
            return SkillAudioClipField.TimelineInfo(action, out clipName, out seconds) ||
                SkillPrefabField.TimelineInfo(action, graph, out clipName, out seconds);
        }

        private string TimelineEventDetail(Root root, Action action)
        {
            if (action.ClassName == "LinkEffect") return "　·　" + LinkEffectSummary(action);
            if (action.ClassName == "CinemachineTrack") return "　·　" + CameraTrackSummary(action);
            if (SkillMotion.UsesBinding(action) && MotionTimeline(action) is SkillMotionTimeline motionTiming && motionTiming.bands.Count > 0)
            {
                bool isBase = CanConfigureBaseAnimation(graph) && SkillMotion.For(action, graph as OriginalSkillGraph).isBaseAnimation;
                return $"　·　{(isBase ? "基底 · " : "")}{motionTiming.bands[0].name} · {TimingLabel(motionTiming)}";
            }
            if (action.ClassName == "PlaySound" && SkillAudioClipField.TimelineInfo(action, out var audioName, out var audioSeconds))
                return $"　·　{audioName} · {audioSeconds:0.00} 秒";
            if ((action.ClassName == "OriginalSkillVisual" || action.ClassName == "AreaWarning") && SkillPrefabField.TimelineInfo(action, graph, out var vfxName, out var vfxSeconds))
                return $"　·　{vfxName} · {vfxSeconds:0.00} 秒";
            if (action.ClassName == "FormulaImpact") return "　·　" + CalculationSource(action);
            if (action.ClassName == "SampleAreaPoints")
                return "　·　" + (action.areaPointSample ?? new AreaPointSampleSettings()).SummaryLabel(SampleAreaPointsAction.PreviewConstantCount(action));
            if (action.ClassName is "SelectTarget" or "CountTargets" && action.EffectiveSelection != null)
            {
                var rules = action.EffectiveSelection;
                string head = action.ClassName == "CountTargets" ? "统计上限 " + rules.Limit + " 人 → target.count" : "最多 " + rules.Limit + " 个目标";
                return "　·　" + head + "　·　AND 条件 " + rules.filters.Count + " 项　" + string.Join(" → ", rules.priorities.Select(p => p?.Label));
            }
            if (action.ClassName == "RedirectProjectile")
            {
                var binding = action.inputPort.ElementAtOrDefault(1)?.uid.FirstOrDefault();
                var target = root.Entities.Find(e => e.Uid + "#0" == binding);
                int role = target == null ? -1 : Array.IndexOf(EntityRoleValues, (int)target.Type);
                return (role >= 0 ? "　·　飞向" + EntityRoleLabels[role] : "") + "　·　" + RedirectTrajectorySummary(action);
            }
            return "";
        }

        private static IEnumerable<(Action action, NodeBase start, string branch, int depth)> TimelineRows(Root root)
        {
            var nodes = root.Actions.Cast<NodeBase>().Concat(root.Branchs).ToDictionary(n => n.Uid);
            // Native true/false branches preserve their incoming clock. An action output starts a new event clock.
            IEnumerable<(Action action, string branch)> Outputs(NodeBase source)
            {
                var visited = new HashSet<NodeBase>();
                var pending = new Stack<(NodeBase node, string path)>();
                pending.Push((source, ""));
                while (pending.Count > 0)
                {
                    var (node, path) = pending.Pop();
                    if (node is Action child && (node != source || visited.Contains(node))) { yield return (child, path); continue; }
                    if (!visited.Add(node)) continue;
                    for (int p = node.outputPort.Count - 1; p >= 0; p--)
                    {
                        var port = node.outputPort[p];
                        if (port.Type != "RootOut" && port.Type != "BranchOutAction") continue;
                        string via = node is Branch ? (path.Length > 0 ? path + " → " : "") + node.Uid + (p == 0 ? " 成立时" : " 否则") : path;
                        for (int i = port.uid.Count - 1; i >= 0; i--)
                            if (nodes.TryGetValue(port.uid[i].Split('#')[0], out var target))
                                pending.Push((target, via));
                    }
                }
            }
            var cast = Outputs(root).ToLookup(link => link.action, link => link.branch);
            var scheduled = root.Actions.Where(a => cast.Contains(a) || IsSourceTime(a)).OrderBy(a => a.WaitTime).ToArray();
            var expanded = new HashSet<Action>();
            var stack = new Stack<(Action action, NodeBase start, string branch, int depth)>();
            foreach (var entry in scheduled.Concat(root.Actions.Except(scheduled)))
            {
                bool absolute = cast.Contains(entry) || IsSourceTime(entry);
                if (!absolute && expanded.Contains(entry)) continue;
                stack.Push((entry, absolute ? root : null, string.Join(" / ", cast[entry].Distinct()), 0));
                while (stack.Count > 0)
                {
                    var row = stack.Pop();
                    yield return row;
                    if (!expanded.Add(row.action)) continue;
                    foreach (var child in Outputs(row.action).Reverse())
                        stack.Push((child.action, row.action, child.branch, row.depth + 1));
                }
            }
        }

        internal static Action AddAction(Root root, string key, float time)
        {
            var action = new Action(root) { ClassName = key, WaitTime = time,
                Position = new Vector2(root.Position.x + LayoutColumnStep, OccupiedNodeRects(root).Max(r => r.yMax) + LayoutRowGap) };
            action.ResetInputPortSetting();
            root.Actions.Add(action);
            Wire(root, action, 0);
            ConfigureInputs(root, action, 1);
            if (key == "SampleAreaPoints")
                action.areaPointSample ??= new AreaPointSampleSettings();
            if (key == "FormulaImpact")
            {
                action.calculation = new SkillCalculation();
                var level = BoundVariableOnPort(root, action, 3);
                if (level != null)
                {
                    level.Type = VariableType.DynamicVariable;
                    level.VariableUid = "skill.level";
                    level.Constant = 1f;
                }
            }
            return action;
        }

        internal static Handler AddCondition(Root root, string key, bool isHitReaction = false)
        {
            return AddHandler(root, AddEntryTrigger(root), key, isHitReaction: isHitReaction);
        }

        internal static Handler AddHandler(Root root, NodeBase owner, string key, int port = 0, bool isHitReaction = false, NodeBase context = null)
        {
            var existing = new HashSet<NodeBase>(LayoutNodes(root));
            var occupied = OccupiedNodeRects(root).ToList();
            var handler = new Handler(root) { ClassName = key, Position = owner.Position - Vector2.right * LayoutColumnStep };
            handler.ResetInputPortSetting();
            ApplyNewHandlerDefaults(handler);
            root.Handlers.Add(handler);
            Wire(handler, owner, port);
            ConfigureInputs(root, handler, 0);
            if (isHitReaction)
            {
                var subject = ReactionInput(root, context ?? owner).subject;
                var fields = handler.CustomInterface.Elements.Where(f => f.Type == NodeInterfaceElementType.Input_Entity).ToArray();
                foreach (var field in fields)
                {
                    var role = fields.Length == 1 ? subject :
                        field.Index == 0 ? EntityType.Dealer : subject == EntityType.SelectedTarget ? subject : EntityType.Target;
                    var boundEnt = BoundEntityOnPort(root, handler, field.Index);
                    if (boundEnt != null) boundEnt.Type = role;
                }
                SetReactionHandlerDefault(handler);
            }
            PlaceBelowObstacles(LayoutNodes(root).Where(n => !existing.Contains(n)).ToList(), occupied);
            return handler;
        }

        internal static void ApplyNewHandlerDefaults(Handler handler)
        {
            if (handler == null) return;
            if (handler.ClassName == "IsPressKeyNode")
            {
                Fill(handler.IntValues, 0, 0);
                handler.IntValues[0] = (int)KeyCode.None;
            }
            if (handler.ClassName == "CheckUnitTag")
            {
                Fill(handler.IntValues, 1, 0);
                handler.IntValues[1] = 1; // 默认开启「包含子标签」父子匹配，仍可手动切回「精确」
            }
        }

        internal static void SetReactionHandlerDefault(Handler handler)
        {
            if (handler.ClassName is not ("AttributeValue" or "OverTimeEffect")) return;
            Fill(handler.StringValues, 0, "");
            handler.StringValues[0] = handler.ClassName == "AttributeValue" ? DefaultReactionAttribute() :
                GameManager.OverTimeEffectData?.overTimeEffects.FirstOrDefault(b => !string.IsNullOrEmpty(b?.uid))?.uid ?? "";
        }

        internal static Handler AddActionCondition(Root root, Action action, string key, bool isHitReaction = false) =>
            AddHandler(root, action, key, action.EnsureExecutionConditionPort(), isHitReaction);

        private void ShowConditionMenu(Func<string, Handler> add)
        {
            var menu = new GenericMenu();
            Handler AddWithDefaults(string key)
            {
                var handler = add(key);
                if (graph is PassiveSkillGraph passive) ConfigurePassiveHandler(passive, handler);
                return handler;
            }
            void Relation(string label, TagCompareHandler.logics comparison)
            {
                menu.AddItem(new GUIContent("目标阵营/" + label), false, () => Change(() =>
                {
                    var h = AddWithDefaults("TagCompare");
                    h.IntValues[1] = (int)comparison;
                }));
            }
            Relation(graph is HitReactionGraph ? "与受击者同阵营（比较标签）" : "友方 · 与施法者同阵营（比较标签）", TagCompareHandler.logics.Same);
            Relation(graph is HitReactionGraph ? "与受击者异阵营（比较标签）" : "与施法者异阵营（比较标签）", TagCompareHandler.logics.Different);
            foreach (var file in Directory.GetFiles(Application.dataPath + "/CombatFramework/MCC/Shared/Scripts/CustomClass/Handler", "*Handler_interface.txt").OrderBy(x => x))
            {
                string key = Path.GetFileName(file).Replace("Handler_interface.txt", "");
                if (!(graph is PassiveSkillGraph) && key is "TriggerSkill" or "PassiveConditionAsset") continue;
                menu.AddItem(new GUIContent(GraphEditorText.Localize(key)), false, () => Change(() => AddWithDefaults(key)));
            }
            menu.ShowAsContext();
        }

        private void DrawEntryConditions(Root root, List<Trigger> triggers)
        {
            bool reaction = graph is HitReactionGraph;
            bool buffMode = page == BuffPage;
            if (GUILayout.Button(graph is PassiveSkillGraph ? "添加被动入口条件" : reaction ? "添加受击入口条件" : buffMode ? "添加周期入口条件" : "添加技能入口条件")) ShowConditionMenu(key => AddCondition(root, key, reaction));
            if (GUILayout.Button("添加入口条件组")) Change(() => AddGroup(root, AddEntryTrigger(root), 0));
            if (triggers.Count > 0)
                EditorGUILayout.LabelField(graph is PassiveSkillGraph ? "角色装备期间保留累计次数和入口复位状态。" : reaction ? "每次触发受击图时检查入口条件。" : buffMode ? "每次周期结算触发该效果图前检查入口条件。" : "施法入口每次尝试前都会清除条件记录。跨施法累计可使用角色的 Buff 层数。", EditorStyles.wordWrappedMiniLabel);
            foreach (var trigger in triggers)
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    DrawConditionLinks(root, trigger, 0);
                    DrawTriggerReset(root, trigger);
                }
        }

        private void DrawActionConditions(Action action)
        {
            var root = graph.RootSet;
            int port = action.ExecutionConditionPort;
            int count = port >= 0 ? action.inputPort[port].uid.Count : 0;
            EditorGUILayout.LabelField("动作前置条件 · " + count + " 项", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("每次执行前检查；全部满足才执行这一次。", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("添加此动作的前置条件")) ShowConditionMenu(key => AddActionCondition(root, action, key, graph is HitReactionGraph));
            if (GUILayout.Button("添加动作条件组")) Change(() => AddGroup(root, action, action.EnsureExecutionConditionPort()));
            if (port >= 0) DrawConditionLinks(root, action, port);
        }

        private void DrawConditionLinks(Root root, NodeBase owner, int port, HashSet<ConditionGroup> ancestors = null, NodeBase context = null)
        {
            foreach (var link in owner.inputPort[port].uid.ToArray())
            {
                var condition = (Condition)root.Handlers.Find(h => link == h.Uid + "#0")
                    ?? root.ConditionGroups.Find(g => link == g.Uid + "#0");
                var handler = condition as Handler;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        string name = handler != null ? GraphEditorText.Localize(handler.ClassName)
                            : condition is ConditionGroup group ? "条件组 · " + GraphEditorText.Localize(group.Type.ToString()) : "缺少条件节点";
                        EditorGUILayout.LabelField(name + " · " + (condition?.Uid ?? link), EditorStyles.boldLabel);
                        bool shared = condition != null && condition.outputPort[0].uid.Count > 1;
                        bool populatedGroup = condition is ConditionGroup && condition.inputPort.Any(p => p.uid.Count > 0);
                        if ((shared || populatedGroup) && GUILayout.Button("断开此处", GUILayout.Width(80)))
                        {
                            Change(() => RemoveConditionLink(root, owner, port, link));
                            return;
                        }
                        if (!shared && GUILayout.Button(condition is ConditionGroup ? "删除条件组" : "删除此条件", GUILayout.Width(95)))
                        {
                            Change(() => RemoveConditionLink(root, owner, port, link, true));
                            return;
                        }
                    }
                    if (condition != null && condition.outputPort[0].uid.Count > 1)
                        EditorGUILayout.HelpBox("此条件被多处引用。改参数会影响所有引用，可单独断开此处。", MessageType.Info);
                    if (handler != null)
                    {
                        if (handler.ClassName == "TagCompare")
                            EditorGUILayout.HelpBox("两名实体须在相同标签序号填写阵营值。同值表示同阵营，异值表示不同阵营。", MessageType.None);
                        DrawEntityInputs(handler, 0, context ?? owner);
                        if (handler.ClassName == "OverTimeEffect") DrawOverTimeEffectHandler(handler, Change);
                        else DrawFields(handler, 0, context ?? owner);
                        if (handler.ClassName == "VariableRange") DrawVariableRangeHint(root, handler);
                        if (graph is PassiveSkillGraph) DrawPassiveHandler(graph, handler, Change);
                        DrawHandlerOutput(handler);
                    }
                    else if (condition is ConditionGroup nested)
                    {
                        ancestors ??= new HashSet<ConditionGroup>();
                        if (ancestors.Add(nested))
                        {
                            DrawGroup(root, nested, ancestors, context ?? owner);
                            ancestors.Remove(nested);
                        }
                        else EditorGUILayout.HelpBox("此连线形成循环，请删除循环连线。", MessageType.Error);
                    }
                }
            }
        }

        internal static string FormatVariableRangeRule(VariableRangeHandler.BoundaryModes boundary, VariableRangeHandler.RangeScopes scope)
        {
            if (scope == VariableRangeHandler.RangeScopes.Outside)
            {
                return boundary switch
                {
                    VariableRangeHandler.BoundaryModes.Closed => "待判断值 < 下界  或  待判断值 > 上界",
                    VariableRangeHandler.BoundaryModes.Open => "待判断值 ≤ 下界  或  待判断值 ≥ 上界",
                    VariableRangeHandler.BoundaryModes.LeftClosedRightOpen => "待判断值 < 下界  或  待判断值 ≥ 上界",
                    VariableRangeHandler.BoundaryModes.LeftOpenRightClosed => "待判断值 ≤ 下界  或  待判断值 > 上界",
                    _ => ""
                };
            }
            return boundary switch
            {
                VariableRangeHandler.BoundaryModes.Closed => "下界 ≤ 待判断值 ≤ 上界",
                VariableRangeHandler.BoundaryModes.Open => "下界 < 待判断值 < 上界",
                VariableRangeHandler.BoundaryModes.LeftClosedRightOpen => "下界 ≤ 待判断值 < 上界",
                VariableRangeHandler.BoundaryModes.LeftOpenRightClosed => "下界 < 待判断值 ≤ 上界",
                _ => ""
            };
        }

        internal static void DrawVariableRangeHint(Root root, Handler handler)
        {
            if (handler == null || handler.ClassName != "VariableRange") return;
            var boundary = (VariableRangeHandler.BoundaryModes)handler.IntValues.ElementAtOrDefault(0);
            var scope = (VariableRangeHandler.RangeScopes)handler.IntValues.ElementAtOrDefault(1);
            EditorGUILayout.LabelField("判定规则：" + FormatVariableRangeRule(boundary, scope), EditorStyles.wordWrappedMiniLabel);
            if (root == null) return;
            var minVar = BoundVariableOnPort(root, handler, 1);
            var maxVar = BoundVariableOnPort(root, handler, 2);
            if (minVar != null && maxVar != null &&
                minVar.Type == VariableType.Constant && maxVar.Type == VariableType.Constant)
            {
                if (minVar.Constant > maxVar.Constant)
                    EditorGUILayout.HelpBox("当前固定下界大于上界（空区间）：「在区间内」恒为不满足，「在区间外」恒为满足。请核对上下界是否填反。", MessageType.Warning);
                else if (Mathf.Approximately(minVar.Constant, maxVar.Constant) && boundary != VariableRangeHandler.BoundaryModes.Closed)
                    EditorGUILayout.HelpBox("当前上下界相等且非闭区间（空区间）：「在区间内」恒为不满足，仅闭区间 [下界, 上界] 可匹配单点相等。", MessageType.Warning);
            }
        }

        internal static void RemoveConditionLink(Root root, NodeBase owner, int port, string link, bool deleteGroup = false)
        {
            var condition = (Condition)root.Handlers.Find(h => link == h.Uid + "#0")
                ?? root.ConditionGroups.Find(g => link == g.Uid + "#0");
            if (!owner.inputPort[port].uid.Contains(link)) return;
            if (condition != null)
            {
                Unlink(condition, 0, owner, port);
                bool keepGroup = !deleteGroup && condition is ConditionGroup && condition.inputPort.Any(p => p.uid.Count > 0);
                if (!keepGroup) CleanOrphanNodes(root, condition);
            }
            else owner.inputPort[port].uid.Remove(link);

            if (owner is Trigger trigger && trigger.inputPort.All(p => p.uid.Count == 0))
            {
                DisconnectNode(root, trigger);
                root.Triggers.Remove(trigger);
            }
            if (owner is ConditionGroup && owner.inputPort.All(p => p.uid.Count == 0) && owner.outputPort.All(p => p.uid.Count == 0))
                CleanOrphanNodes(root, owner);
        }

        private static void ConfigureInputs(Root root, CustomNode action, int offset)
        {
            foreach (var field in action.CustomInterface.Elements)
            {
                int i = field.Index;
                Vector2 inputPosition = action.Position + new Vector2(-LayoutColumnStep, 144 + i * 240);
                switch (field.Type)
                {
                    case NodeInterfaceElementType.String_Variable: Fill(action.StringValues, i, ""); break;
                    case NodeInterfaceElementType.Float_Variable:
                        Fill(action.FloatValues, i, 0f);
                        if (action.ClassName == "Transform" && field.Uid is "scaleX" or "scaleY" or "scaleZ")
                            action.FloatValues[i] = 1f;
                        break;
                    case NodeInterfaceElementType.Int_Variable:
                    case NodeInterfaceElementType.Enum: Fill(action.IntValues, i, 0); break;
                    case NodeInterfaceElementType.Bool_Variable: Fill(action.BoolValues, i, false); break;
                    case NodeInterfaceElementType.Input_Entity:
                        var defaultRole = (field.Uid == "entityA" || field.Uid == "caster" || action.ClassName == "TriggerHitReaction" && field.Uid == "dealer")
                            ? EntityType.Dealer : EntityType.Target;
                        if (action.ClassName == "ModifySkillCooldown" && field.Uid == "target") defaultRole = EntityType.Dealer;
                        if (action.ClassName == "SampleAreaPoints" && field.Uid == "aimEntity") defaultRole = EntityType.Dealer;
                        if (field.Uid == "redirectTarget") defaultRole = EntityType.NextCastTarget;
                        var entity = new EntityClass(root) { Type = defaultRole, Position = inputPosition };
                        root.Entities.Add(entity);
                        Wire(entity, action, i + offset);
                        break;
                    case NodeInterfaceElementType.Input_Float:
                        var value = new VariableClass(root) { Position = inputPosition };
                        if ((action.ClassName, field.Uid) is ("HitKnockback", "multiplier") or ("PlaySound", "volumn") or ("Transform", "magnification") or ("VariableRange", "max")) value.Constant = 1f;
                        if (action.ClassName == "ModifySkillCooldown" && field.Uid == "amount") value.Constant = 1f;
                        if (action.ClassName == "SampleAreaPoints" && field.Uid == "pointCount") value.Constant = 4f;
                        if (action.ClassName == "TriggerDerivedSkill" && field.Uid == "skillLevel")
                        {
                            value.Type = VariableType.DynamicVariable;
                            value.VariableUid = "skill.level";
                            value.Constant = 1f;
                        }
                        root.Variables.Add(value);
                        Wire(value, action, i + offset);
                        break;
                }
            }
        }

        private static void Fill<T>(List<T> list, int index, T value)
        {
            while (list.Count <= index) list.Add(value);
        }

        private static void Wire(NodeBase from, NodeBase to, int input, int output = 0)
        {
            from.outputPort[output].uid.Add(to.Uid + "#" + input);
            to.inputPort[input].uid.Add(from.Uid + "#" + output);
            if (input == 0) BindNewReactionTiming(from, to);
        }

        internal static void BindNewReactionTiming(NodeBase from, NodeBase to)
        {
            if (!(to is Action node) || node.ClassName != "TriggerHitReaction") return;
            if (from is Action source && source.ClassName == "FormulaImpact")
            {
                if (source.calculation?.EffectiveMode != SkillCalculation.Mode.SharedFlow ||
                    node.hitReactionMode == HitReactionTriggerMode.ProjectileContact) return;
                if (!string.IsNullOrEmpty(node.hitReactionStageId))
                {
                    node.hitReactionMode = HitReactionTriggerMode.Stage;
                    return;
                }
                node.hitReactionMode = HitReactionTriggerMode.Automatic;
                foreach (var stage in source.calculation.GetStageEntries())
                    if (stage?.kind == SkillDamageFlow.Kind.ApplyHealth && source.calculation.IsStageEnabled(stage.id))
                    {
                        node.hitReactionMode = HitReactionTriggerMode.Stage;
                        node.hitReactionStageId = stage.id;
                        node.hitReactionTiming = HitReactionSubTiming.HealthLost;
                        return;
                    }
            }
            else if (from is Action contact && contact.ClassName is "Projectile" or "BoneHitbox" or "OriginalSkillVisual" or "RedirectProjectile")
                node.hitReactionMode = HitReactionTriggerMode.Contact;
            else if (from is Branch || from is Root)
                node.hitReactionMode = HitReactionTriggerMode.DirectBranch;
        }

        internal static string ActionName(Action action) =>
            ReactionActionLabel(action.ClassName) ?? (SkillProjectile.IsLaunch(action) ? "产生投射物" :
            action.ClassName == "OriginalSkillVisual" ? VisualLabel(action.IntValues.ElementAtOrDefault(0)) :
            action.ClassName == "Event" && action.StringValues.Count > 0 && action.StringValues[0] == Entity.InterruptCastEvent
                ? "打断施法" : GraphEditorText.Localize(action.ClassName));

        private void DrawAction(Action action, ILookup<string, NodeBase> executionSources)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(ActionName(action) + " · " + action.Uid, EditorStyles.boldLabel);
            if (graph is PassiveSkillGraph) LockPassiveImpact(action);
            var sources = executionSources[action.Uid + "#0"];
            if (action.ClassName == "TriggerHitReaction")
            {
                DrawFeedback(action, sources);
                if (sources.Any(p => p is Branch || p is Root) && IsNativeDamageGraph(graph))
                    DrawEntityInputs(action, 1, action, executionSources);
                DrawActionConditions(action);
                DrawExecutionRemoval(graph.RootSet, action);
                return;
            }
            DrawEntityInputs(action, 1, action, executionSources);
            foreach (var branch in sources.OfType<Branch>().Distinct())
                if (GUILayout.Button("查看条件分支 · " + branch.Uid)) selection = branch.Uid;
            bool launch = SkillProjectile.IsLaunch(action);
            bool afterHit = false;
            foreach (var source in sources.Where(p => IsHitSource(p, graph)).Cast<Action>())
            {
                afterHit = true;
                if (GUILayout.Button("触发事件   " + HitEventSource(source) + HitTiming(source, action) + "   ·   查看来源"))
                { selection = source.Uid; Repaint(); }
            }
            bool afterSelection = sources.OfType<Action>().Any(p => p.ClassName == "SelectTarget");
            bool afterCount = sources.OfType<Action>().Any(p => p.ClassName == "CountTargets");
            bool afterSamplePoint = sources.OfType<Action>().Any(p => p.ClassName == "SampleAreaPoints");
            bool afterRemoval = sources.OfType<Action>().Any(p => p.ProducesStatusRemovalResult);
            DrawChildSampledPointControls(action);
            if (action.ClassName is "SelectTarget" or "CountTargets") DrawTargetSelection(action);
            if (action.ClassName == "SampleAreaPoints") DrawAreaPointSampling(action);
            if (action.ClassName == "BoneHitbox") DrawBoneHitbox(action);
            if (launch) DrawProjectile(action);
            DrawActionConditions(action);
            Edit(afterSamplePoint ? "采样触发后延迟（秒）" : afterSelection ? "选定后延迟（秒）" : afterCount ? "统计后延迟（秒）" : afterRemoval ? "状态移除结算后延迟（秒）" : afterHit ? "命中后延迟（秒）" : "开始时间（秒）", action.WaitTime, x => action.WaitTime = x,
                afterHit && !afterRemoval && !afterSamplePoint ? "从上游确认命中开始计时。填 0 会在命中后立即执行本动作；填 0.2 会在命中后再等 0.2 秒。" : "从上游触发这个动作起，等待多少秒开始执行。直接连到技能根节点时，从施法开始计时。例如填 1.003，轨道特效在施法约 1.003 秒后出现。");
            var mode = (ActionType)SkillFieldHelp.Popup("执行方式", (int)action.Type, Modes, "选择本动作只执行一次、按指定次数重复，或在指定时长内按间隔重复。重复动作每次执行前都会检查自己的前置条件。");
            if (mode != action.Type) Change(() => action.Type = mode);
            if (mode == ActionType.Multiple_Time)
            {
                int count = Mathf.Max(1, SkillFieldHelp.DelayedIntField("执行次数", action.Count, "选择「执行多次」时，这个动作总共执行几次，包含第一次。"));
                if (count != action.Count) Change(() => action.Count = count);
            }
            if (mode == ActionType.For_X_Seconds) Edit("持续时间（秒）", action.KeepTime, x => action.KeepTime = x, "选择「持续执行」时，从动作开始算起，在这段时间内按执行间隔重复。");
            if (mode != ActionType.Only_Once) Edit("执行间隔（秒）", action.Interval, x => action.Interval = x, "重复执行时，相邻两次动作之间相隔的秒数。第一次执行的时间由开始时间或命中后延迟决定。");
            if (graph is HitReactionGraph reaction) DrawReactionSettings(reaction, action, Change);
            bool reactionAnimation = graph is HitReactionGraph && action.ClassName == "Animation";
            if (reactionAnimation) DrawReactionAnimationSource(action);
            if (graph is PassiveSkillGraph) DrawPassiveActionOptions(action);
            if (action.ClassName == "CinemachineTrack") DrawCameraTrack(action);
            else if (action.ClassName == "LinkEffect") DrawLinkEffect(action, Change);
            else DrawFields(action, 1, action);
            if (SkillMotion.UsesBinding(action)) DrawMotion(action, graph, !reactionAnimation);
            else if (!launch && action.ClassName == "OriginalSkillVisual") DrawVisualAction(action);
            else if ((action.ClassName == "SkillImpact" || action.ClassName == "FormulaImpact") &&
                     action.IntValues.ElementAtOrDefault(0) != (int)SkillPlayback.Style.Direct) DrawProjectile(action, true);
            // Older graphs keep their original interface until opened in the node editor.
            if (!action.CustomInterface.Elements.Any(f => f.Uid == "interruptOnMove"))
            {
                if (action.ClassName == "Teleport")
                    EditValue(action.BoolValues, TeleportAction.InterruptIndex, false, v => SkillFieldHelp.Toggle("位移时打断受术者施法", v, "让这次位移打断被移动角色正在施放的技能。已离手的投射物仍可继续飞行。"));
                else if (action.ClassName == "Transform" && action.BoolValues.ElementAtOrDefault(0))
                    EditValue(action.BoolValues, TransformAction.InterruptIndex, false, v => SkillFieldHelp.Toggle("位移时打断受术者施法", v, "让这次位移打断被移动角色正在施放的技能。已离手的投射物仍可继续飞行。"));
            }
            if (action.ClassName == "OverTimeEffect") DrawReferencedBuff(action);
            if (action.ClassName == "FormulaImpact") DrawAttackCalculation(action);
            if (action.ClassName == "FormulaImpact" && action.IntValues.FirstOrDefault() == (int)SkillPlayback.Style.Direct &&
                action.calculation?.EffectiveMode == SkillCalculation.Mode.NativeGraph && action.calculation.nativeGraph &&
                GUILayout.Button("在工作台编辑原生伤害图"))
            {
                Open(action.calculation.nativeGraph);
                GUIUtility.ExitGUI();
            }
            if (IsHitSource(action, graph) || action.outputPort.FirstOrDefault()?.uid.Count > 0)
                DrawHitActions(action);
            DrawExecutionRemoval(graph.RootSet, action);
        }

        private static void DisconnectNode(Root root, NodeBase removed)
        {
            IEnumerable<NodeBase> nodes = new NodeBase[] { root }.Concat(root.Actions).Concat(root.Entities)
                .Concat(root.Variables).Concat(root.Maths).Concat(root.Triggers).Concat(root.Branchs)
                .Concat(root.ConditionGroups).Concat(root.Handlers);
            string prefix = removed.Uid + "#";
            foreach (var n in nodes)
                foreach (var port in n.inputPort.Concat(n.outputPort))
                    port.uid.RemoveAll(link => link.StartsWith(prefix, StringComparison.Ordinal));
            foreach (var group in root.Groups) group.Children.RemoveAll(id => id == removed.Uid);
        }

        private void DrawEntityInputs(CustomNode node, int offset, NodeBase owner, ILookup<string, NodeBase> sources = null)
        {
            foreach (var field in node.CustomInterface.Elements)
            {
                if (field.Type != NodeInterfaceElementType.Input_Entity || !Visible(node, field.VisibleBind)) continue;
                if (node is Action sampler)
                {
                    if (sampler.ClassName == "SampleAreaPoints" && field.Uid == "centerEntity" &&
                        sampler.areaPointSample?.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint) continue;
                    if (sampler.ClassName == "SampleAreaPoints" && field.Uid == "aimEntity" &&
                        sampler.areaPointSample?.facingMode != AreaPointSampleSettings.FacingMode.LookAtReferenceEntity) continue;
                    if (UsesEffectiveSampledPoint(graph, sampler) && sampler.sampledPointUsage == SampledPointUsageMode.AtSampledPoint)
                    {
                        if (sampler.ClassName == "AreaWarning" && field.Uid == "caster") continue;
                        if (sampler.ClassName == "OriginalSkillVisual" && field.Uid == "target") continue;
                        if (sampler.ClassName == "PlaySound" && sampler.BoolValues.ElementAtOrDefault(0) && field.Uid == "position") continue;
                    }
                }
                int index = field.Index + offset;
                var projectile = index == 2 && node is Action shot && (SkillProjectile.IsLaunch(shot) || SkillProjectile.IsImpactLaunch(shot)) ? shot : null;
                if (projectile != null && (SkillProjectile.DirectionalFor(projectile) || UsesSampledPointDestination(graph, projectile))) continue;
                string help = GraphEditorText.Localize(field.ToolTips);
                if (projectile != null) help = AimSourceHelp;
                else if (node.ClassName == "OriginalSkillVisual" && field.Uid == "target")
                    help = "决定去哪个角色身上找挂点，或用哪个角色作表现目标。";
                DrawBinding(node, index, projectile != null ? "瞄准目标" : GraphEditorText.Localize(field.Label), help, owner,
                    sources ??= ExecutionSources(graph.RootSet), entityField: field.Uid, projectile: projectile);
            }
        }

        private void DrawFields(CustomNode action, int offset, NodeBase owner = null)
        {
            var fields = action.CustomInterface.Elements.AsEnumerable();
            if (action is Action { ClassName: "OverTimeEffect" }) fields = fields.OrderBy(field => field.Uid == "action" ? 0 : 1);
            foreach (var field in fields)
            {
                if (!Visible(action, field.VisibleBind)) continue;
                if (graph is PassiveSkillGraph && (PassiveDirectField(action, field) ||
                    action.ClassName == "ModifySkillCooldown" && field.Uid == "amount" && action is Action cd &&
                    (cd.cooldownModify?.mode == SkillCooldownModifySettings.Mode.ResetCooldown || cd.cooldownModify?.amountFormula))) continue;
                if (graph is HitReactionGraph && action.ClassName == "Animation" && field.Uid == "AnimType") continue;
                if (action is Action knock && knock.ClassName == "HitKnockback" && field.Uid == "multiplier" &&
                    knock.knockback?.distanceMode != HitKnockbackSettings.DistanceMode.FixedDistance) continue;
                if (action is Action sampleAct && sampleAct.ClassName == "SampleAreaPoints" && field.Uid == "pointCount" &&
                    sampleAct.areaPointSample?.pointCountFormula != null)
                {
                    EditorGUILayout.LabelField("采样位置数量", "由下方数量公式驱动 · " + sampleAct.areaPointSample.pointCountFormula.name);
                    continue;
                }
                if (GraphEditorText.IsLegacyProjectileField(action, field)) continue;
                if (action is Action status && status.ClassName == "OverTimeEffect" && field.Uid == "id")
                    DrawStatusActionScope(status, Change);
                if (action.ClassName == "OriginalSkillVisual" && (field.Uid == "stage" || field.Uid == "cue")) continue;
                int i = field.Index;
                string label = GraphEditorText.Localize(field.Label);
                string help = GraphEditorText.Localize(field.ToolTips);
                if (action.ClassName == "Transform" && field.Uid == "worldSpace")
                    help = "开启后沿场景的固定方向移动。关闭后沿被移动角色自己的方向移动，例如 Z = -2、位移倍率为 1 时，角色会向自己身后退 2 米。";
                switch (field.Type)
                {
                    case NodeInterfaceElementType.Input_Float:
                        if (action is Action stateAction && stateAction.ClassName == "OverTimeEffect" &&
                            i + offset == 2 && DrawBuffChoice(stateAction)) break;
                        DrawBinding(action, i + offset, label, help, owner);
                        break;
                    case NodeInterfaceElementType.String_Variable:
                        if (action.ClassName == "PlaySound" && field.Uid == "path" && action is Action soundAction)
                        {
                            SkillAudioClipField.Draw(soundAction, Change);
                            break;
                        }
                        if (action.ClassName == "Instantiate" && field.Uid == "path" && action is Action instAction)
                        {
                            SkillPrefabField.DrawInstantiate(instAction, Change);
                            break;
                        }
                        if (action.ClassName == "AreaWarning" && field.Uid == "path" && action is Action warnAction)
                        {
                            SkillPrefabField.DrawActionPrefab(warnAction, Change, label, help);
                            break;
                        }
                        if (action.ClassName == "Tag")
                        {
                            EditValue(action.StringValues, i, "", value => GameplayTagEditor.NativeFilter(label, value));
                            break;
                        }
                        if (field.Uid == "gameplayTagGuid")
                        {
                            string tagHelp = string.IsNullOrEmpty(help) ? GameplayTagEditor.TagFieldHelp : help;
                            EditValue(action.StringValues, i, "", v => GameplayTagEditor.Field(label, v, tagHelp));
                            break;
                        }
                        EditValue(action.StringValues, i, "", v => SkillFieldHelp.DelayedTextField(label, v, help));
                        if (i == 0 && SkillAttributeEdits.UsesAttributeField(action) && GameManager.AttributeData &&
                            GameManager.AttributeData.IndexOfAttributes(action.StringValues.ElementAtOrDefault(i)) < 0)
                            EditorGUILayout.HelpBox("缺少属性 " + action.StringValues.ElementAtOrDefault(i), MessageType.Error);
                        break;
                    case NodeInterfaceElementType.Float_Variable:
                        EditValue(action.FloatValues, i, 0f, v => SkillFieldHelp.DelayedFloatField(label, v, help)); break;
                    case NodeInterfaceElementType.Int_Variable:
                        EditValue(action.IntValues, i, 0, v =>
                        {
                            if (action.ClassName == "IsPressKeyNode" && field.Uid == "keyCode")
                                return SkillFieldHelp.KeyCodeField(label, v, help);
                            int next = SkillFieldHelp.DelayedIntField(label, v, help);
                            return action.ClassName == "TagCompare" && field.Uid == "index" ? Mathf.Max(0, next) : next;
                        }); break;
                    case NodeInterfaceElementType.Bool_Variable:
                        EditValue(action.BoolValues, i, false, v => SkillFieldHelp.Toggle(label, v, help)); break;
                    case NodeInterfaceElementType.Enum:
                        if (GraphEditorText.IsHitMode(action, field))
                        {
                            int current = GraphEditorText.HitModeIndex(action.IntValues.ElementAtOrDefault(i));
                            int next = SkillFieldHelp.Popup(GraphEditorText.HitModeLabel, current,
                                GraphEditorText.HitModeOptions, GraphEditorText.HitModeHelp);
                            if (next != current) Change(() =>
                            {
                                Fill(action.IntValues, i, 0);
                                action.IntValues[i] = GraphEditorText.HitModeValue(next);
                                if (action is Action node && SkillProjectile.IsImpactLaunch(node)) TryAutoBakeSocket(graph, node);
                            });
                        }
                        else if (action is Action { ClassName: "OverTimeEffect" } statusAction && field.Uid == "action")
                        {
                            int current = action.IntValues.ElementAtOrDefault(i);
                            int next = SkillFieldHelp.Popup(label, current, field.EnumOptions.Select(GraphEditorText.Localize).ToArray(), help);
                            if (next != current) Change(() =>
                            {
                                Fill(action.IntValues, i, 0);
                                action.IntValues[i] = next;
                                statusAction.EnsureStatusRemovalPort();
                            });
                        }
                        else
                            EditValue(action.IntValues, i, 0, v => SkillFieldHelp.Popup(label, v, field.EnumOptions.Select(GraphEditorText.Localize).ToArray(), help));
                        break;
                }
            }
        }

        private void DrawResourcesAsset<T>(CustomNode node, int index, string label, string help) where T : UnityEngine.Object
        {
            string key = node.StringValues.ElementAtOrDefault(index);
            var current = string.IsNullOrEmpty(key) ? null : Resources.Load<T>(key);
            var picked = (T)SkillFieldHelp.ObjectField(label, current, typeof(T), false, help);
            if (picked == current) return;
            string path = AssetDatabase.GetAssetPath(picked);
            const string folder = "/Resources/";
            int start = path.LastIndexOf(folder, StringComparison.OrdinalIgnoreCase);
            if (picked && start < 0)
            {
                ShowNotification(new GUIContent("请选择 Resources 目录中的资源"));
                return;
            }
            string resourceKey = picked ? Path.ChangeExtension(path.Substring(start + folder.Length), null) : "";
            if (picked && Resources.Load<T>(resourceKey) != picked)
            {
                ShowNotification(new GUIContent("请检查 Resources 中的同名资源或子资源"));
                return;
            }
            Change(() => { Fill(node.StringValues, index, ""); node.StringValues[index] = resourceKey; });
        }

        internal static bool Visible(CustomNode node, string rule)
        {
            if (string.IsNullOrEmpty(rule)) return true;
            var parts = rule.Replace("!", "").Split('#');
            var control = node.CustomInterface.Elements.FirstOrDefault(x => x.Uid == parts[0]);
            if (control == null) return true;
            bool active = parts.Length > 1 && int.TryParse(parts[1], out var value)
                ? node.IntValues.ElementAtOrDefault(control.Index) == value
                : node.BoolValues.ElementAtOrDefault(control.Index);
            return rule.Contains("!") ? !active : active;
        }

        private void EditValue<T>(List<T> values, int index, T fallback, Func<T,T> draw)
        {
            T old = index < values.Count ? values[index] : fallback;
            T next = draw(old);
            if (!EqualityComparer<T>.Default.Equals(old, next)) Change(() => { Fill(values, index, fallback); values[index] = next; });
        }

        private void Edit(string label, float old, System.Action<float> set, string help)
        {
            float next = Mathf.Max(0, SkillFieldHelp.DelayedFloatField(label, old, help));
            if (old != next) Change(() => set(next));
        }

        private void DrawBinding(CustomNode a, int index, string label, string help, NodeBase owner = null, ILookup<string, NodeBase> sources = null, string entityField = null, Action projectile = null)
        {
            string uid = a.inputPort.ElementAtOrDefault(index)?.uid.FirstOrDefault()?.Split('#')[0];
            var entity = graph.RootSet.Entities.Find(e => e.Uid == uid);
            var variable = graph.RootSet.Variables.Find(v => v.Uid == uid);
            var source = (NodeBase)entity ?? variable;
            if (source != null && source.outputPort[0].uid.Count > 1)
            {
                label += "（共享）";
                help += " 当前共用一个输入节点；更改此字段仅影响当前连接（自动写时解绑/复用）。";
            }
            var presentation = a is Action visual && entityField != null &&
                (SkillPresentationTargets.Input(visual) == index || visual.ClassName == "LinkEffect" && index is 1 or 2) ? visual : null;
            if (index == 1 && entityField != null && a is Action prefab && SkillPresentationTargets.SendsPrefabMessage(prefab))
                EditorGUILayout.HelpBox("此实例会接收消息。关闭「发送消息」后可按规则选择多个表现挂载角色。", MessageType.Info);
            var recipient = a is Action action && IsRuleRecipient(action, entityField) ? action : null;
            bool impactInput = a.ClassName == "FormulaImpact" || a.ClassName == "SkillImpact";
            if (entity != null || presentation != null || recipient != null || projectile != null || (entityField != null && (impactInput || graph is PassiveSkillGraph)))
            {
                DrawEntityRole(entity, label, help, owner ?? a, sources ?? ExecutionSources(graph.RootSet),
                    projectile, presentation, recipient, a, index);
                if (projectile != null) DrawAimConditions(projectile, Change);
                if (entity?.Type == EntityType.Specified && !SkillPresentationTargets.UsesRule(presentation, index))
                {
                    bool usesRoster = projectile != null && (projectile.castTargetIndex > 0 || projectile.useAimRule);
                    string uidLabel = usesRoster ? "已存实体 UID（未使用）" : "实体 UID";
                    using var disabled = new EditorGUI.DisabledScope(usesRoster);
                    string id = SkillFieldHelp.DelayedTextField(uidLabel, entity.EntityUid, "填写 MCC 实体库中的唯一标识。选择「指定」实体时，运行时按这个标识查找对象。");
                    if (id != entity.EntityUid) Change(() => BindEntityRole(graph.RootSet, a, index, EntityType.Specified, editUid: true).EntityUid = id);
                }
            }
            else if (variable != null && (variable.Type == VariableType.Constant || variable.Type == VariableType.DynamicVariable))
            {
                DrawDeclaredVariablePicker(graph, variable, key => Change(() =>
                {
                    MutateBoundVariable(graph.RootSet, a, index, v =>
                    {
                        v.Type = VariableType.DynamicVariable;
                        v.VariableUid = key;
                    });
                }), contextNode: owner ?? a, clearToConstant: () => Change(() =>
                    MutateBoundVariable(graph.RootSet, a, index, v => v.Type = VariableType.Constant)));
                string sourceLabel = variable.Type == VariableType.DynamicVariable ? " · " + variable.VariableUid + " 默认值"
                    : a.ClassName == "SkillImpact" && index == 3 ? " · 常量" : "";
                float num = SkillFieldHelp.DelayedFloatField(label + sourceLabel, variable.Constant, help);
                if (num != variable.Constant) Change(() =>
                    MutateBoundVariable(graph.RootSet, a, index, v => v.Constant = num));
            }
            else if (variable?.Type == VariableType.BuffState)
                EditorGUILayout.LabelField(label, variable.BuffStateLabel);
            else if (graph.RootSet.Maths.Find(m => m.Uid == uid) is MathClass math)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(label, math.Name + " · " + math.Uid);
                    SkillFieldHelp.Button(label, help);
                    if (GUILayout.Button("查看公式", GUILayout.Width(80)))
                    {
                        OpenFormulas(graph, false);
                        formulaUid = math.Uid;
                    }
                }
            }
            else using (new SkillFieldHelp.Row(label, help)) EditorGUILayout.LabelField(label, uid == null ? "未连接 · 可在节点图接线" : "来自节点 " + uid + " · 在节点图查看连线");
        }

        private void DrawPlayTest()
        {
            DrawPreviewHitDamage();
            var picked = (CombatDamage)SkillFieldHelp.ObjectField("伤害执行组件", executor, typeof(CombatDamage), true, "选择当前场景里执行这张技能图的 CombatDamage 组件。留空时，试放会临时创建执行组件。");
            if (picked != executor) Bind(picked);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("查找使用此图的场景组件"))
            {
                var matches = FindObjectsOfType<CombatDamage>(true).Where(d => d.mGraph == graph).ToArray();
                var menu = new GenericMenu();
                foreach (var d in matches)
                    menu.AddItem(new GUIContent(d.gameObject.scene.name + "/" + AnimationUtility.CalculateTransformPath(d.transform, null) + " (" + d.GetInstanceID() + ")"),
                        d == executor, () => Bind(d));
                if (matches.Length == 0) menu.AddDisabledItem(new GUIContent("当前场景没有使用此图的组件"));
                menu.ShowAsContext();
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                if (GUILayout.Button("创建场景测试组件"))
                {
                    var obj = new GameObject(graph.name + " · 试放");
                    Undo.RegisterCreatedObjectUndo(obj, "创建技能测试组件");
                    var damage = Undo.AddComponent<CombatDamage>(obj);
                    damage.mGraph = graph;
                    damage.PhysicsDetection = false;
                    EditorUtility.SetDirty(damage);
                    Bind(damage);
                }
            EditorGUILayout.EndHorizontal();
            if (executor)
            {
                showExecutor = EditorGUILayout.Foldout(showExecutor, "命中检测、投射物与动态变量", true);
                if (showExecutor)
                {
                    Editor.CreateCachedEditor(executor, null, ref componentEditor);
                    using (new EditorGUI.IndentLevelScope()) componentEditor.OnInspectorGUI();
                }
            }
            EditorGUILayout.LabelField("试放对象", EditorStyles.boldLabel);
            dealer = (EntityComponent)SkillFieldHelp.ObjectField("施法者（谁出招）", dealer, typeof(EntityComponent), true, "从 Hierarchy 把出招角色拖到这里。该角色须有 MCC 的 EntityComponent。");
            DrawPassiveSlots("施法者", sceneDealerPassives, ref showDealerPassives);
            DrawPassiveSlots("主目标", sceneTargetPassives, ref showTargetPassives);
            var rule = graph.CastSelection;
            bool usesRoster = rule != null && (!rule.UsesScenePool || rule.priorities.Any(p => p is TargetListOrder));
            if (usesRoster)
                target = (EntityComponent)SkillFieldHelp.ObjectField("候选名单第 1 人", target, typeof(EntityComponent), true,
                    "从 Hierarchy 拖入候选角色。技能会按「施法选目标规则」筛选和排序。");
            else if (rule != null) EditorGUILayout.LabelField("自动选目标", graph.CastSelectionName);
            if (UsesSkillLevel(graph)) demoSkillLevel = Mathf.Max(1, SkillFieldHelp.DelayedIntField("试放技能等级", demoSkillLevel, "选择这次试放传给技能图的等级。绑定等级表的技能会读取该等级对应的数值。"));
            DrawActiveSkillPreviewVariables();
            if (usesRoster && GUILayout.Button("添加候选人")) sceneExtraTargets.Add(null);
            for (int i = 0; usesRoster && i < sceneExtraTargets.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    sceneExtraTargets[i] = (EntityComponent)EditorGUILayout.ObjectField("候选人 " + (i + 2), sceneExtraTargets[i], typeof(EntityComponent), true);
                    if (GUILayout.Button("移除", GUILayout.ExpandWidth(false))) { sceneExtraTargets.RemoveAt(i); GUIUtility.ExitGUI(); }
                }
            }
            if (!usesRoster && (target || sceneExtraTargets.Any(t => t)))
            {
                var saved = new[] { target }.Concat(sceneExtraTargets).Where(t => t).Select(t => t.name);
                EditorGUILayout.LabelField("已存候选人", string.Join("、", saved) + "（使用候选名单时生效）", EditorStyles.wordWrappedLabel);
            }
            string prerequisite = !Application.isPlaying ? "进入 Play 后可以用当前场景的角色试放。"
                : EditorApplication.isPaused ? "继续播放后可以试放。"
                : !dealer ? "请指定场景中的施法者。"
                : !graph.castWithoutTarget && rule == null ? "请先配置施法选目标规则。"
                : executor && executor.mGraph != graph ? "所选组件使用另一张技能图。请选择匹配的组件，或清空该项使用临时组件。"
                : executor && !executor.inited ? "等待所选伤害执行组件初始化。" : null;
            if (prerequisite != null) EditorGUILayout.HelpBox(prerequisite, MessageType.Info);
            else if (GUILayout.Button("试放当前技能")) CastPreviewActors(dealer, target, out message, executor);
            DrawInterruptButton(dealer, ref message);
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.LabelField(message, EditorStyles.wordWrappedLabel);
            var observedTarget = timelineTrialSkill == graph && lastCaster == dealer ? lastReceiver : null;
            if (Application.isPlaying && dealer && observedTarget && dealer.mData != null && observedTarget.mData != null)
            {
                if (lastCaster == dealer && lastReceiver == observedTarget)
                    EditorGUILayout.LabelField("主目标生命", observedTarget.name + "  " + healthBefore.ToString("0.##") + " → " + observedTarget.GetAttributeFloat("chp").ToString("0.##"));
                DrawStageCamera(dealer, observedTarget);
            }
        }

        private void Bind(CombatDamage damage)
        {
            executor = damage;
            if (!damage) { dealer = null; target = null; return; }
            dealer = damage.DealerEntity ? damage.DealerEntity : damage.GetComponentInParent<EntityComponent>();
            target = damage.TargetEntity;
            Repaint();
        }
    }
}
