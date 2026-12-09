using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [SerializeField] private int page;
        private Vector2 pageScroll;
        [SerializeField] private string selectedBuffUid;
        private int buffTemplate;
        private bool showBuffCreation;
        private bool showBuffTimeline = true;
        private string newBuffUid = "", newBuffName = "";
        private static readonly string[] BuffTypes = { "属性增减", "持续伤害", "持续治疗", "吸收护盾", "行为控制" };
        private const string Presets = "Assets/Resources/逻辑资源/Common/Presets/";
        internal static string RegenPath => GameSkillPaths.PathOf(GameSkillPaths.Current?.healTemplate);
        private static string[] BuffPaths => new[] { Presets + "Buff_Berserker.asset", Presets + "DoT_Damage.asset",
            RegenPath, Presets + "GeneralDamageAdvanced.asset", Presets + "DoT_Frost.asset" };
        private static readonly string[] BuffHints = {
            "用临时属性动作按层修正移速。效果图和临时修正各有计时。",
            "每跳读取 damage 与 Layer。灼烧和中毒可以共用同一张图。",
            "每跳回复 = heal × Layer，上限为目标 hp。可为每个状态填写自己的 heal。",
            "原版高级伤害图可查看能量盾结算。多盾额度、优先级和驱散按实例回收需单独设计。",
            "冰霜图先减速，达到阈值后冻结。冻结行为由对应的角色控制器执行。"
        };
        private const string BuffUidHelp =
            "在状态库中唯一标识这一 Buff 的英文代号，技能施加、驱散与条件判断均按此 UID 识别，后续修改显示名不会影响已有技能引用。\n\n" +
            "• 多层复用同一个 UID：同一个状态叠多层（包括不同技能施加不同倍率、各自独立倒计时的多层状态）无需新建多个 UID，共用同一个 UID 并在下方勾选『允许叠层』（可选『共用层数』或『每层独立实例』）即可。\n" +
            "• 何时新建不同 UID：仅当策划规则上属于不同状态、层数上限互不占用，或技能条件需要专门区分它们时，才创建新的 UID。";

        private static string BuffChoiceLabel(OverTimeEffect effect)
        {
            string label = effect.name + " · " + effect.uid;
            return string.IsNullOrWhiteSpace(effect.chineseDescription) || effect.chineseDescription == effect.name
                ? label : effect.chineseDescription + " · " + label;
        }

        private void DrawBuffPage()
        {
            var db = GameManager.OverTimeEffectData;
            if (!db)
            {
                EditorGUILayout.HelpBox("请先在 Soft Kitty Data Settings 绑定 OverTimeEffectObject 状态库。", MessageType.Info);
                if (GUILayout.Button("打开数据设置")) SettingsService.OpenProjectSettings("Project/SoftKitty/Data Settings");
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("状态库", db.name + "  ·  公共节拍 " + db.OverTimeEffectInterval + " 秒");
                if (!EditorApplication.isPlaying && GUILayout.Button("保存状态库", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    var currentEffect = string.IsNullOrEmpty(selectedBuffUid) ? null : db.overTimeEffects.Find(x => x.uid == selectedBuffUid);
                    if (currentEffect?.DesignGraph is GraphObject boundGraph) SaveSkillAndLevels(boundGraph);
                    AssetDatabase.SaveAssetIfDirty(db);
                }
            }
            if (EditorApplication.isPlaying)
                EditorGUILayout.HelpBox("Play 中可查看状态定义。退出 Play 后可新建和修改状态。", MessageType.Info);
            else
            {
                showBuffCreation = EditorGUILayout.Foldout(showBuffCreation || db.overTimeEffects.Count == 0, "从 Buff 模板新建", true);
                if (showBuffCreation) DrawBuffCreation(db);
            }
            if (db.overTimeEffects.Count == 0)
            {
                if (!string.IsNullOrEmpty(selectedBuffUid)) EditorGUILayout.LabelField("上次选择", selectedBuffUid + "（当前状态库缺少此 UID）");
                return;
            }
            var names = db.overTimeEffects.Select(BuffChoiceLabel).Prepend("请选择状态").ToArray();
            int selected = string.IsNullOrEmpty(selectedBuffUid) ? 0 : db.overTimeEffects.FindIndex(x => x.uid == selectedBuffUid) + 1;
            bool missing = selected == 0 && !string.IsNullOrEmpty(selectedBuffUid);
            if (missing) { selected = names.Length; names = names.Append("缺少状态 · " + selectedBuffUid).ToArray(); }
            selected = SkillFieldHelp.Popup("选择状态", selected, names,
                "选择要查看或编辑的 Buff。列表中的 UID 是状态库内的唯一英文标识（用于区分同名状态，改显示名不影响已有技能引用）；同一个状态叠多层共用同一个 UID，无需新建多个 UID。");
            if (missing && selected == names.Length - 1)
            {
                EditorGUILayout.HelpBox("当前状态库缺少所选 UID。可重新绑定原状态库，或选择另一项状态。", MessageType.Warning);
                return;
            }
            if (selected == 0)
            {
                selectedBuffUid = null;
                BindBuffGraph(null);
                return;
            }
            var effect = db.overTimeEffects[selected - 1];
            selectedBuffUid = effect.uid;
            BindBuffGraph(effect.DesignGraph as GraphObject);
            EditorGUILayout.Space();
            DrawBuffSettings(db, effect);
        }

        private void BindBuffGraph(GraphObject effectGraph)
        {
            if (graph == effectGraph) return;
            if (graph && !(graph is HitReactionGraph or PassiveSkillGraph) &&
                GameManager.OverTimeEffectData?.overTimeEffects.Any(e => e.DesignGraph == graph) != true)
                ordinaryGraph = graph;
            graph = effectGraph;
            selection = null;
            cursor = 0f;
            showConditions = false;
            motionTimings.Clear();
        }

        private void DrawBuffCreation(OverTimeEffectObject db)
        {
            buffTemplate = SkillFieldHelp.Popup("制作模板", buffTemplate, BuffTypes, "选择新状态使用的预设类型。下方说明会显示该模板的用途和引用的周期效果。");
            EditorGUILayout.HelpBox(BuffHints[buffTemplate], MessageType.Info);
            var preset = AssetDatabase.LoadAssetAtPath<GraphObject>(BuffPaths[buffTemplate]);
            if (!preset) { EditorGUILayout.HelpBox("找不到模板图：" + BuffPaths[buffTemplate], MessageType.Warning); return; }
            if (buffTemplate == 3)
            {
                if (GUILayout.Button("查看 MCC 能量盾结算图")) MasterGraphWindow.OpenWindow(preset);
                return;
            }
            newBuffUid = SkillFieldHelp.TextField("新状态 UID", newBuffUid,
                "创建时必须填写且不能与已有状态重复。\n\n" + BuffUidHelp).Trim();
            newBuffName = SkillFieldHelp.TextField("显示名", newBuffName, "在状态库中显示给制作者看的名字。技能引用通过状态 UID 识别。").Trim();
            bool duplicate = db.overTimeEffects.Exists(x => x.uid == newBuffUid) || db.IdManager.idToKey.Exists(x => x.key == newBuffUid);
            if (duplicate) EditorGUILayout.HelpBox("这个 UID 已存在，请使用新 UID。", MessageType.Warning);
            else if (newBuffUid.Length == 0 || newBuffName.Length == 0) EditorGUILayout.HelpBox("填写新状态 UID 和显示名后即可创建。", MessageType.Info);
            else if (GUILayout.Button("创建状态并引用模板图"))
            {
                var effect = CreateBuff(db, buffTemplate, newBuffUid, newBuffName, preset);
                selectedBuffUid = effect.uid;
                showBuffCreation = false;
                newBuffUid = newBuffName = "";
                GUI.FocusControl(null);
            }
        }

        internal static OverTimeEffect CreateBuff(OverTimeEffectObject db, int template, string uid, string label, GraphObject preset)
        {
            if (!db || !preset || preset.RootSet == null || template < 0 || template >= BuffTypes.Length || template == 3 ||
                string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(label) ||
                db.overTimeEffects.Exists(e => e.uid == uid) || db.IdManager.idToKey.Exists(k => k.key == uid))
                throw new ArgumentException("状态模板、名称或 UID 无效。");
            Undo.RegisterCompleteObjectUndo(db, "创建 Buff");
            var effect = new OverTimeEffect { uid = uid, name = label, chineseDescription = BuffTypes[template], category = BuffTypes[template], duration = 5,
                layered = true, maxLayer = template == 4 ? 3 : 5, DesignGraph = preset };
            foreach (var variable in preset.RootSet.Variables.Where(v => v.Type == VariableType.DynamicVariable))
                if (!string.IsNullOrWhiteSpace(variable.VariableUid) && variable.VariableUid != "Layer" &&
                    !effect.DynamicVariables.Exists(p => p.uid == variable.VariableUid))
                    effect.DynamicVariables.Add(new DynamicFloat { uid = variable.VariableUid, value = variable.Constant });
            db.overTimeEffects.Add(effect);
            db.GetId(uid); // MCC allocates the stable ID when first requested in edit mode.
            MarkBuffDirty(db);
            return effect;
        }

        private static void MarkBuffDirty(OverTimeEffectObject db)
        {
            db.GenerateUniqueHash();
            EditorUtility.SetDirty(db);
        }

        private void DrawBuffSettings(OverTimeEffectObject db, OverTimeEffect effect)
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                DrawBuffFields(db, effect);
            if (effect.DesignGraph is GraphObject effectGraph)
                DrawBuffGraphLinks(db, effect, effectGraph);
            else if (!EditorApplication.isPlaying && GUILayout.Button("新建空白周期效果图"))
            {
                string path = GameSkillContentEditor.SaveAssetPath("新建周期效果图", effect.uid + "_Effect", "asset", "选择周期效果图的保存位置");
                if (!string.IsNullOrEmpty(path))
                {
                    var created = CreateInstance<GraphObject>();
                    created.RootSet = EmptyRoot();
                    AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
                    Undo.RegisterCreatedObjectUndo(created, "新建周期效果图");
                    Undo.RegisterCompleteObjectUndo(db, "绑定周期效果图");
                    effect.DesignGraph = created;
                    MarkBuffDirty(db);
                    BindBuffGraph(created);
                    showBuffTimeline = true;
                    GUIUtility.ExitGUI();
                }
            }
        }

        private static IEnumerable<string> ExistingStatusTags(OverTimeEffectObject db) =>
            (db?.overTimeEffects ?? new List<OverTimeEffect>()).Where(effect => effect != null)
                .SelectMany(effect => (effect.tags ?? new List<string>()).Append(effect.category))
                .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim())
                .Distinct(System.StringComparer.Ordinal).OrderBy(tag => tag, System.StringComparer.Ordinal);

        private static void DrawStatusTagMenu(OverTimeEffectObject db, System.Action<string> select)
        {
            var choices = ExistingStatusTags(db).ToArray();
            using var disabled = new EditorGUI.DisabledScope(choices.Length == 0);
            if (!GUILayout.Button("＋已有标签", GUILayout.ExpandWidth(false))) return;
            var menu = new GenericMenu();
            foreach (string tag in choices)
                menu.AddItem(new GUIContent(tag.Replace('/', '／')), false, () => select(tag));
            menu.ShowAsContext();
        }

        internal static void DrawStatusTags(OverTimeEffectObject db, OverTimeEffect effect)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            string current = string.Join(", ", effect.tags ?? new List<string>());
            void Save(string raw)
            {
                var tags = raw.Split(',', '，').Select(tag => tag.Trim()).Where(tag => tag.Length > 0)
                    .Distinct(System.StringComparer.Ordinal).ToList();
                Undo.RecordObject(db, "修改状态分类标签");
                effect.tags = tags;
                MarkBuffDirty(db);
            }
            string next = EditorGUILayout.DelayedTextField("状态分类标签", current);
            if (next != current) Save(next);
            DrawStatusTagMenu(db, tag => Save(current + "," + tag));
        }

        private static void DrawStatusTag(string value, System.Action<string> select)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            string next = EditorGUILayout.DelayedTextField("状态标签", value ?? "");
            if (next != (value ?? "")) select(next.Trim());
            DrawStatusTagMenu(GameManager.OverTimeEffectData, select);
        }

        private static void DrawStatusUid(string value, System.Action<string> select)
        {
            var choices = (GameManager.OverTimeEffectData?.overTimeEffects ?? new List<OverTimeEffect>())
                .Where(effect => effect != null).ToList();
            int current = choices.FindIndex(effect => effect.uid == value) + 1;
            var labels = choices.Select(BuffChoiceLabel).Prepend(string.IsNullOrEmpty(value) ? "请选择状态" :
                current == 0 ? "缺少状态 " + value : "请选择状态").ToArray();
            int picked = EditorGUILayout.Popup("状态", current, labels);
            if (picked != current) select(picked == 0 ? "" : choices[picked - 1].uid);
        }

        internal static void DrawOverTimeEffectHandler(Handler handler, System.Action<System.Action> change)
        {
            void SetInt(int index, int value) => change(() =>
            {
                while (handler.IntValues.Count <= index) handler.IntValues.Add(0);
                handler.IntValues[index] = value;
            });
            void SetString(int index, string value) => change(() =>
            {
                while (handler.StringValues.Count <= index) handler.StringValues.Add("");
                handler.StringValues[index] = value;
            });
            int mode = handler.IntValues.ElementAtOrDefault(3);
            int nextMode = EditorGUILayout.Popup("匹配方式", mode, new[] { "按指定状态", "按状态标签" });
            if (nextMode != mode) SetInt(3, nextMode);
            if (nextMode == 1) DrawStatusTag(handler.StringValues.ElementAtOrDefault(1), value => SetString(1, value));
            else DrawStatusUid(handler.StringValues.ElementAtOrDefault(0), value => SetString(0, value));

            int logic = handler.IntValues.ElementAtOrDefault(0);
            int nextLogic = EditorGUILayout.Popup("比较方式", logic, nextMode == 1
                ? new[] { "存在", "不存在", "数量大于", "数量小于" }
                : new[] { "存在", "不存在", "层数大于", "层数小于" });
            if (nextLogic != logic) SetInt(0, nextLogic);
            if (nextLogic != 2 && nextLogic != 3) return;
            if (nextMode == 1)
            {
                int metric = handler.IntValues.ElementAtOrDefault(4);
                int nextMetric = EditorGUILayout.Popup("统计口径", metric, new[] { "叠加总层数", "状态种数" });
                if (nextMetric != metric) SetInt(4, nextMetric);
            }
            int index = nextLogic - 1;
            int threshold = handler.IntValues.ElementAtOrDefault(index);
            int next = EditorGUILayout.DelayedIntField("阈值", threshold);
            if (next != threshold) SetInt(index, next);
        }

        internal static void DrawBuffStateFields(VariableClass variable, System.Action<System.Action> change)
        {
            int scope = EditorGUILayout.Popup("统计范围", (int)variable.buffScope, new[] { "指定状态", "状态标签" });
            if (scope != (int)variable.buffScope) change(() => variable.buffScope = (BuffValueScope)scope);
            if (scope == (int)BuffValueScope.ByTag)
                DrawStatusTag(variable.buffKey, value => change(() => variable.buffKey = value));
            else DrawStatusUid(variable.buffKey, value => change(() => variable.buffKey = value));
            int metric = EditorGUILayout.Popup("统计项", (int)variable.buffMetric,
                new[] { "叠加总层数", "状态种数", "剩余跳数总和", "剩余跳数×状态变量" });
            if (metric != (int)variable.buffMetric) change(() => variable.buffMetric = (BuffValueMetric)metric);
            if (metric != (int)BuffValueMetric.RemainingVariableTicks) return;
            string uid = EditorGUILayout.DelayedTextField("状态变量名", variable.buffVariableUid ?? "");
            float fallback = EditorGUILayout.DelayedFloatField("缺省回退值", variable.Constant);
            if (uid != variable.buffVariableUid || fallback != variable.Constant)
                change(() => { variable.buffVariableUid = uid.Trim(); variable.Constant = fallback; });
        }

        private void DrawBuffFields(OverTimeEffectObject db, OverTimeEffect effect)
        {
            using (new SkillFieldHelp.Row("状态 UID", BuffUidHelp))
                EditorGUILayout.LabelField("状态 UID", effect.uid);
            DrawStatusTags(db, effect);
            SkillTagRulesGui.DrawBuff(db, effect, edit =>
            {
                Undo.RegisterCompleteObjectUndo(db, "编辑 Buff 标签规则");
                edit();
                MarkBuffDirty(db);
            });
            var previousGraph = effect.DesignGraph as GraphObject;
            EditorGUI.BeginChangeCheck();
            string label = SkillFieldHelp.DelayedTextField("显示名", effect.name, "在状态库中显示给制作者看的名字。技能引用通过状态 UID 识别。");
            string description = SkillFieldHelp.DelayedTextField("中文说明", effect.chineseDescription ?? "", "写下状态的中文名称和主要作用，例如「灼烧（持续扣血）」。选择状态时会和原显示名、UID 一起显示。").Trim();
            float duration = Mathf.Max(.01f, SkillFieldHelp.DelayedFloatField("持续时间（秒）", effect.duration, "这个状态施加后默认保留多少秒。到期时状态结束，重复施加时还会受刷新或累加规则影响。"));
            bool interruptOnEnter = SkillFieldHelp.Toggle("进入状态时打断施法", effect.interruptCastOnEnter, "角色获得这个状态时，中断它正在进行的施法。适合制作眩晕等控制效果。");
            bool layered = SkillFieldHelp.Toggle("允许叠层", effect.layered, "同一个状态再次施加时允许增加层数，最多增加到层数上限。未勾选时只有 1 层，重复施加会更新本次施加者快照与传入变量。");
            var mode = effect.stackingMode;
            if (layered)
            {
                mode = (BuffStackingMode)SkillFieldHelp.Popup("叠层模式", (int)mode,
                    new[] { "共用层数（原版合并结算）", "每层独立实例（独立快照、参数与计时）" },
                    "共用层数：旧资产默认模式，所有层共用 1 个剩余计时器与首次施加者快照，每跳执行 1 次周期图（Layer = 当前层数）。\n\n" +
                    "每层独立实例：每次施加新建一层，独立保存施加者快照、本次传入变量和剩余时间；每跳按层逐次执行周期图（Layer = 1，TotalLayers = 当前总层数，避免 × Layer 模板翻倍），满层替换与单层驱散均作用于最早到期的一层。");
                if (mode == BuffStackingMode.IndependentInstances)
                    EditorGUILayout.HelpBox("每层独立保存快照、传入变量与剩余时间；每跳按层逐次结算（Layer = 1，TotalLayers = 当前总层数），满层重施与单层驱散均作用于最早到期的一层。", MessageType.None);
            }
            bool sharedTimer = !layered || mode == BuffStackingMode.SharedCounter;
            int layers = layered ? Mathf.Max(1, SkillFieldHelp.DelayedIntField("层数上限", effect.maxLayer, "允许叠层时，同一实体身上这个状态最多可以同时保留多少层。")) : effect.maxLayer;
            if (!layered && layers > 1) EditorGUILayout.LabelField("已存层数上限", layers + "（启用叠层时生效）");
            bool refresh = sharedTimer ? SkillFieldHelp.Toggle("重复施加时补回时长", effect.canBeRefreshed, "再次施加时，如果剩余时间短于初始持续时间，就把它补回初始值。") : effect.canBeRefreshed;
            bool extend = sharedTimer ? SkillFieldHelp.Toggle("重复施加时累加时长", effect.canBeExtended, "再次施加时，在剩余时间上加上一次完整的状态持续时间。") : effect.canBeExtended;
            bool dispel = SkillFieldHelp.Toggle("允许驱散一层", effect.canBeDispelled, "允许「驱散一层」操作扣除一层该状态。最后一层被驱散时，状态结束。");
            var effectGraph = (GraphObject)SkillFieldHelp.ObjectField("周期效果图", effect.DesignGraph, typeof(GraphObject), false, "选择状态按周期执行的 MCC 图，例如周期扣血或回复。共用这个图的状态会使用同一份图逻辑。");
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RegisterCompleteObjectUndo(db, "编辑 Buff 定义");
                effect.name = label; effect.duration = duration; effect.layered = layered; effect.stackingMode = mode; effect.maxLayer = layers;
                effect.chineseDescription = description;
                effect.canBeRefreshed = refresh; effect.canBeExtended = extend; effect.canBeDispelled = dispel;
                effect.interruptCastOnEnter = interruptOnEnter;
                effect.DesignGraph = effectGraph;
                MarkBuffDirty(db);
                if (effectGraph != previousGraph)
                {
                    BindBuffGraph(effectGraph);
                    GUIUtility.ExitGUI();
                }
            }
            SkillPrefabField.DrawBuffVfx(db, effect);
            DrawBuffVariables(db, effect, effectGraph);
        }

        private void DrawBuffGraphLinks(OverTimeEffectObject db, OverTimeEffect effect, GraphObject effectGraph)
        {
            var sharedUsers = db.overTimeEffects.Where(e => e.DesignGraph == effectGraph).Select(e => e.uid).ToArray();
            EditorGUILayout.LabelField("本库共用此图", string.Join("、", sharedUsers), EditorStyles.wordWrappedLabel);
            if (sharedUsers.Length > 1)
                EditorGUILayout.HelpBox("当前周期效果图被多个状态共用，在下方时间轴修改节点会影响所有共用状态；如需单独定制可点「复制成此状态的专用图」。", MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!EditorApplication.isPlaying && GUILayout.Button("打开状态节点树")) OpenNodeGraphFromWorkbench(effectGraph);
                if (GUILayout.Button("查看公式与数值")) { OpenFormulas(effectGraph, true); }
                if (!EditorApplication.isPlaying && GUILayout.Button("保存周期图")) SaveSkillAndLevels(effectGraph);
                if (!EditorApplication.isPlaying && GUILayout.Button("复制成此状态的专用图"))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("保存独立效果图", effect.uid + "_Effect", "asset", "选择新图的目录");
                    if (path.Length != 0)
                    {
                        MasterGraphWindow.CloseIfEditing(effectGraph);
                        AssetDatabase.SaveAssetIfDirty(effectGraph);
                        path = AssetDatabase.GenerateUniqueAssetPath(path);
                        if (AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(effectGraph), path))
                        {
                            Undo.RegisterCompleteObjectUndo(db, "引用专用效果图");
                            var copied = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                            effect.DesignGraph = copied;
                            MarkBuffDirty(db);
                            BindBuffGraph(copied);
                            GUIUtility.ExitGUI();
                        }
                        else ShowNotification(new GUIContent("复制失败，原引用仍然有效"));
                    }
                }
            }

            EditorGUILayout.Space(4);
            showBuffTimeline = EditorGUILayout.Foldout(showBuffTimeline, $"周期执行时间轴与动作配置 · {effectGraph.name}", true);
            if (!showBuffTimeline) return;

            if (MasterGraphWindow.IsEditing(effectGraph))
            {
                EditorGUILayout.HelpBox("该周期效果图正在节点图窗口编辑。切回工作台会保存当前节点图。", MessageType.Info);
                if (GUILayout.Button("切回工作台编辑")) MasterGraphWindow.CloseIfEditing(effectGraph);
                return;
            }
            if (effectGraph.RootSet == null || effectGraph.RootSet.Uid != "Node0")
            {
                if (!EditorApplication.isPlaying && GUILayout.Button("初始化周期效果图时间轴"))
                {
                    BindBuffGraph(effectGraph);
                    Change(() => effectGraph.RootSet = EmptyRoot());
                }
                return;
            }

            BindBuffGraph(effectGraph);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                DrawSkillWorkspace(effectGraph.RootSet, position.width - 28f);
        }

        private void DrawBuffEntryInspector(Root root)
        {
            EditorGUILayout.LabelField("周期触发入口与条件", EditorStyles.boldLabel);
            foreach (var table in BoundLevelTables(graph)) DrawLevelTable(table);
            EditorGUILayout.HelpBox(
                "每到状态公共节拍触发一次本图：\n" +
                "• 施法者（自己 / Dealer）：施加该层状态的角色（优先读取施加时属性快照）；\n" +
                "• 触发目标（Target）：当前持有该状态的受术者；\n" +
                "• 可读内置变量：Layer（共用层数下为当前层数，每层独立实例下为 1）、TotalLayers（当前总层数）及上方声明的动态变量。",
                MessageType.None);
            var entries = root.Triggers.Where(t => root.inputPort[0].uid.Contains(t.Uid + "#0")).ToList();
            showConditions = EditorGUILayout.Foldout(showConditions, "周期入口条件   " + entries.Sum(t => t.inputPort[0].uid.Count) + " 项", true);
            if (showConditions) DrawEntryConditions(root, entries);
        }

        internal static Action AddBuffAction(Root root, int id, int operation, EntityType recipient, float time)
        {
            var action = AddAction(root, "OverTimeEffect", time);
            action.IntValues[0] = operation;
            action.EnsureStatusRemovalPort();
            var ent = BoundEntityOnPort(root, action, 1);
            if (ent != null) ent.Type = recipient;
            var idVar = BoundVariableOnPort(root, action, 2);
            if (idVar != null) idVar.Constant = id;
            return action;
        }

        private VariableClass BoundBuffId(Action action)
        {
            if (action.inputPort.Count <= 2) return null;
            return graph.RootSet.Variables.Find(v => v.Type == VariableType.Constant && action.inputPort[2].uid.Contains(v.Uid + "#0"));
        }

        internal static bool UsesStatusTag(Action action) =>
            action.ProducesStatusRemovalResult && action.buffByTag;

        internal static void DrawStatusActionScope(Action action, System.Action<System.Action> change)
        {
            if (action.IntValues.ElementAtOrDefault(0) == 0) return;
            int mode = EditorGUILayout.Popup("目标状态范围", action.buffByTag ? 1 : 0,
                new[] { "指定单个状态", "按状态标签匹配" });
            if ((mode == 1) != action.buffByTag) change(() => action.buffByTag = mode == 1);
            if (mode == 1) DrawStatusTag(action.buffTag, value => change(() => action.buffTag = value));
        }

        private bool DrawBuffChoice(Action action)
        {
            if (UsesStatusTag(action)) return true;
            var variable = BoundBuffId(action);
            var db = GameManager.OverTimeEffectData;
            if (variable == null || !db) return false;
            var choices = (from effect in db.overTimeEffects
                           join mapping in db.IdManager.idToKey on effect.uid equals mapping.key
                           select new { mapping.id, label = BuffChoiceLabel(effect) }).ToList();
            int current = choices.FindIndex(x => x.id == Mathf.FloorToInt(variable.Constant));
            if (current < 0) choices.Insert(0, new { id = Mathf.FloorToInt(variable.Constant),
                label = variable.Constant == -1 ? "请选择状态" : "未映射 ID " + variable.Constant });
            current = Mathf.Max(current, 0);
            int picked = SkillFieldHelp.Popup(variable.outputPort[0].uid.Count > 1 ? "状态（共享）" : "状态",
                current, choices.Select(x => x.label).ToArray(),
                "选择这个动作要施加、驱散或移除的状态（底层按状态 UID 匹配，同一状态叠多层或不同技能施加独立层时均选择同一个状态）。共享输入在切换状态时会自动写时解绑，不影响其他动作。");
            if (picked != current) Change(() => BindConstantVariable(graph.RootSet, action, 2, choices[picked].id));
            return true;
        }

        private void DrawReferencedBuff(Action action)
        {
            if (UsesStatusTag(action)) return;
            var variable = BoundBuffId(action);
            var db = GameManager.OverTimeEffectData;
            if (!db || variable == null || variable.Type != VariableType.Constant) return;
            var mapping = db.IdManager.idToKey.Find(k => k.id == Mathf.FloorToInt(variable.Constant));
            var effect = mapping == null ? null : db.overTimeEffects.Find(e => e.uid == mapping.key);
            if (effect == null) { EditorGUILayout.HelpBox("当前状态 ID 没有对应定义。", MessageType.Warning); return; }
            DrawBuffOverrides(graph, action, Change);
            if (GUILayout.Button("查看 Buff：" + BuffChoiceLabel(effect)))
            {
                if (graph && !(graph is HitReactionGraph or PassiveSkillGraph)) ordinaryGraph = graph;
                selectedBuffUid = effect.uid;
                page = BuffPage;
                BindBuffGraph(effect.DesignGraph as GraphObject);
                GUIUtility.ExitGUI();
            }
        }
    }
}
