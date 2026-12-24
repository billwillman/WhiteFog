using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SoftKitty;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class OriginalSkillEditorExport
{
    private static bool queued;

    internal static string[] SkillIds()
    {
        return GameSkillPaths.FindSkills("t:GraphObject")
            .Where(id => {
                string path = AssetDatabase.GUIDToAssetPath(id);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                if (graph is OriginalSkillGraph source)
                    return source.sourceId > 0 && !string.IsNullOrEmpty(source.sourceVersion);
                return graph && graph.GetType() == typeof(GraphObject) && graph.RootSet?.ClassName == "Combat";
            }).OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }

    [Serializable]
    private sealed class AssetInfo
    {
        public string guid, path, name, enemy, character, camp;
        public bool original, unwiredHit;
        public ActionInfo[] actions;
        public Table[] levels;
        public Field[] statuses;
    }

    [Serializable]
    private sealed class Field
    {
        public string label, value;
        public Field(string label, string value) { this.label = label; this.value = value; }
    }

    [Serializable] private sealed class Table { public string path; public List<SkillLevelTable.Row> rows; }
    [Serializable] private sealed class ActionInfo
    {
        public string uid, title;
        public List<Field> fields = new List<Field>();
        public float duration;
        public bool complete, onContact;
        public string timing, sourceTime;
        public Band[] bands;
    }
    [Serializable] private sealed class Band { public string name; public float start; public bool blend; }

    private static ActionInfo Describe(GraphObject graph, SoftKitty.Action node)
    {
        var info = new ActionInfo { uid = node.Uid, title = SkillWorkbench.ActionName(node) };
        if (SkillWorkbench.IsSourceTime(node)) info.sourceTime = SkillWorkbench.SourceTimeHelp(node);
        void Add(string label, object value)
        {
            string text = value is UnityEngine.Object asset ? AssetPath(asset) :
                value is bool yes ? (yes ? "是" : "否") : Convert.ToString(value, CultureInfo.InvariantCulture);
            info.fields.Add(new Field(label, string.IsNullOrEmpty(text) ? "—" : text));
        }
        if (node.projectileHitNumber > 0) Add("仅在本发第几次命中时执行", node.projectileHitNumber);
        if (node.samplePointFilterMode != SamplePointFilterMode.EveryPoint)
            Add("采样位置筛选", SampleAreaPointsAction.FilterTimingLabel(node).TrimStart(' ', '·'));
        if (node.ClassName == "SampleAreaPoints" && node.areaPointSample != null)
        {
            Add("区域采样概要", node.areaPointSample.SummaryLabel(SampleAreaPointsAction.PreviewConstantCount(node)));
            if (node.areaPointSample.pointCountFormula) Add("数量公式", node.areaPointSample.pointCountFormula);
        }
        var original = graph as OriginalSkillGraph;
        if (node.ClassName is "SelectTarget" or "CountTargets" && node.EffectiveSelection is SkillTargetSelection rules)
        {
            Add(node.ClassName == "CountTargets" ? "统计人数上限" : "最多获取目标数", rules.unlimitedTargets ? "不限人数" : rules.Limit.ToString());
            Add("候选范围", SkillTargetSelection.PoolLabel(rules.EffectivePool));
            if (rules.centerReference != SkillTargetSelection.CenterReference.Default)
            {
                Add("选取中心", rules.centerReference switch
                {
                    SkillTargetSelection.CenterReference.Owner => "以施法者/持有者为中心",
                    SkillTargetSelection.CenterReference.CurrentTarget => "以当前/被打中的目标为中心",
                    SkillTargetSelection.CenterReference.SelectedTarget => "以上游已选目标为中心",
                    _ => "默认"
                });
                if (rules.centerReference is SkillTargetSelection.CenterReference.CurrentTarget or SkillTargetSelection.CenterReference.SelectedTarget)
                {
                    Add("排除中心目标自身", rules.excludeCenterTarget);
                    if (rules.centerMaxDistance > 0f) Add("中心最大距离", rules.centerMaxDistance + " 米");
                }
            }
            if (node.ClassName == "SelectTarget" && rules.executionMode == SkillTargetSelection.SelectionExecutionMode.PassOrderedList)
                Add("执行方式", "生成排序名单（供下游选第 N 人）");
            foreach (var filter in rules.filters)
            {
                string text = filter is TargetInRadius radius ? radius.radius + " 米" :
                    filter is TargetInSector sector ? sector.Description : filter is TargetLowHealth hp ? hp.percent + "%" : "必须满足";
                Add("AND · " + filter?.Label, text);
            }
            for (int i = 0; i < rules.priorities.Count; i++) Add("排序 " + (i + 1), rules.priorities[i]?.Label);
        }
        foreach (var f in node.CustomInterface.Elements)
        {
            if (!SkillWorkbench.Visible(node, f.VisibleBind) || GraphEditorText.IsLegacyProjectileField(node, f) ||
                node.ClassName == "OriginalSkillVisual" && (f.Uid == "stage" || f.Uid == "cue")) continue;
            string label = GraphEditorText.Localize(f.Label);
            int i = f.Index;
            switch (f.Type)
            {
                case NodeInterfaceElementType.String_Variable: Add(label, node.StringValues.ElementAtOrDefault(i)); break;
                case NodeInterfaceElementType.Float_Variable: Add(label, node.FloatValues.ElementAtOrDefault(i)); break;
                case NodeInterfaceElementType.Int_Variable: Add(label, node.IntValues.ElementAtOrDefault(i)); break;
                case NodeInterfaceElementType.Bool_Variable: Add(label, node.BoolValues.ElementAtOrDefault(i)); break;
                case NodeInterfaceElementType.Enum:
                    int index = node.IntValues.ElementAtOrDefault(i);
                    if (GraphEditorText.IsHitMode(node, f))
                        Add(GraphEditorText.HitModeLabel, GraphEditorText.HitModeOptions[GraphEditorText.HitModeIndex(index)]);
                    else Add(label, GraphEditorText.Localize(f.EnumOptions.ElementAtOrDefault(index) ?? index.ToString()));
                    break;
                case NodeInterfaceElementType.Input_Entity:
                case NodeInterfaceElementType.Input_Float:
                    var links = node.inputPort.ElementAtOrDefault(i + 1)?.uid;
                    Add(label, links == null ? "" : string.Join("、", links.Select(link => {
                        string id = link.Split('#')[0];
                        var entity = graph.RootSet.Entities.Find(e => e.Uid == id);
                        if (entity != null)
                        {
                            string roleLabel = entity.Type == EntityType.SelectedTarget && entity.selectedListIndex > 0
                                ? $"已选名单 · 第 {entity.selectedListIndex} 个人"
                                : GraphEditorText.Localize(entity.Type.ToString());
                            return roleLabel + " · " + id;
                        }
                        var variable = graph.RootSet.Variables.Find(v => v.Uid == id);
                        return variable == null ? link : variable.Type + " " + (variable.Type == VariableType.DynamicVariable ?
                            variable.VariableUid : variable.Type == VariableType.BuffState ? variable.BuffStateLabel : variable.Type == VariableType.Attribute ? variable.AttributeKey : variable.Constant.ToString(CultureInfo.InvariantCulture)) + " · " + id;
                    }))); break;
            }
        }
        if (SkillMotion.UsesBinding(node))
        {
            var m = SkillMotion.For(node, original);
            var runtime = SkillWorkbench.DefaultMotionController(graph, node);
            var controller = (runtime is AnimatorOverrideController wrap ? wrap.runtimeAnimatorController : runtime) as AnimatorController;
            bool direct = m.source == SkillMotion.Source.AnimationClip;
            var resolvedClip = SkillAnimationClipField.Resolve(m);
            var t = direct
                ? SkillMotionTimeline.Clip(resolvedClip, graph is HitReactionGraph ? null : m, runtime)
                : SkillMotionTimeline.Sample(runtime, controller, m, new Dictionary<string, object>());
            info.complete = t.complete; info.duration = t.seconds; info.timing = t.Description;
            info.bands = t.bands.Select(b => new Band { name = b.name, start = b.start, blend = b.blend }).ToArray();
            Add("动作来源", direct ? "直接播放 Animation Clip" : "Animator State");
            if (m.isBaseAnimation)
            {
                Add("动画层级", "基底动画");
                if (direct || m.keepBaseStatePlaying) Add("后台持续播放", m.KeepBasePlaying ? "是" : "否");
                if (m.restoreBaseOnBuffEnd) Add("Buff结束还原基底", "是");
            }
            if (direct) Add("动画片段", resolvedClip);
            else { Add("参考 Controller", runtime); Add("Animator State", m.StatePath); Add("过渡（秒）", m.transitionSeconds); }
            Add("每次播放时长", t.complete ? t.seconds.ToString("0.00") + " 秒" : "时长待定");
            Add("动画状态顺序", t.Description);
        }
        if (SkillAudioClipField.TimelineInfo(node, out var soundName, out var soundSeconds))
        {
            info.complete = true;
            info.duration = soundSeconds;
            info.bands = new[] { new Band { name = soundName, start = 0f, blend = false } };
            Add("音频时长", soundSeconds.ToString("0.000") + " 秒");
        }
        if (SkillProjectile.IsLaunch(node) || ((node.ClassName == "SkillImpact" || node.ClassName == "FormulaImpact") && node.IntValues.ElementAtOrDefault(0) != 0))
        {
            Add("投射物配置", node.projectileSnap);
            var shot = (SkillProjectile.IsLaunch(node) || SkillProjectile.IsImpactLaunch(node)) && (!node.projectileSnap || node.projectileSnap.settings == null)
                ? null : SkillProjectile.For(node, graph).WithOverrides(node);
            if (shot != null)
            {
                if (SkillProjectile.IsLaunch(node) || SkillProjectile.IsImpactLaunch(node))
                {
                    info.onContact = SkillProjectile.IsLaunch(node);
                    if (shot.launchDirection != SkillProjectile.LaunchDirection.AimAtActor)
                        Add("发射方向", new[] { "瞄准角色", "施法者出手时的正前方", "发射挂点出手时的正前方", "绕施法者公转" }[(int)shot.launchDirection]);
                    Add("飞行道具", SkillPrefabField.Resolve(shot.prefabBinding));
                    Add("拖尾", SkillPrefabField.Resolve(shot.trailBinding));
                    Add("命中特效", SkillPrefabField.Resolve(shot.impactBinding));
                    Add("发射挂点", shot.launchBone); Add("目标挂点", shot.targetBone); Add("发射偏移", shot.launchOffset);
                    if (shot.launchOffsetSpace != SkillProjectile.OffsetSpace.CasterRotation)
                        Add("发射偏移参考系", "跟随发射挂点骨骼旋转");
                    if (shot.launchOffsetRotation != Vector3.zero)
                    {
                        Add("发射偏移旋转", shot.launchOffsetRotation);
                        if (shot.launchOffsetPivot != Vector3.zero)
                            Add("偏移旋转中心", shot.launchOffsetPivot);
                    }
                    if (shot.IsOrbit)
                    {
                        Add("公转半径（米）", shot.orbitRadius);
                        Add("公转角速度（度/秒）", shot.orbitAngularSpeed);
                        Add("初始相位角（度）", shot.orbitStartAngle);
                        if (shot.orbitPlaneAngles != Vector3.zero)
                            Add("公转平面倾角", shot.orbitPlaneAngles);
                    }
                    else if (shot.IsDirectional && shot.launchAngles != Vector3.zero)
                    {
                        Add("发射方向偏转", shot.launchAngles);
                    }
                    Add("命中偏移", shot.impactOffset); Add("瞄准方式", shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget ? "持续瞄准目标" : "出手时锁点");
                    Add("瞄准名单序号", node.castTargetIndex);
                    Add("位移轨迹", new[] { "直线", "公式曲线（正弦）", "路径点", "从发射点向目标取点" }[(int)shot.EffectiveTrajectory]);
                    if (shot.EffectiveTrajectory == SkillProjectile.TrajectoryType.Waypoints)
                        foreach (var point in shot.pathPoints) Add($"路径点 {point.progress:P1}", point.offset);
                    if (shot.EffectiveTrajectory == SkillProjectile.TrajectoryType.Sine)
                    {
                        Add("公式振幅（米）", shot.sineAmplitude);
                        Add("半波数", shot.sineHalfWaves);
                    }
                    if (!shot.IsStraight)
                    {
                        if (Mathf.Abs(shot.trajectoryRoll) > .0001f)
                            Add("轨迹滚转角", shot.trajectoryRoll);
                        if (shot.pathFacing != SkillProjectile.PathFacingMode.TowardTarget)
                            Add("曲线朝向", "沿曲线切线转向");
                        if (!shot.IsDirectional && shot.inheritSocketRoll)
                            Add("沿用发射挂点滚转", true);
                        if (shot.syncVisualWithTrajectoryRoll)
                            Add("弹体跟随轨迹滚转", true);
                    }
                    if (shot.visualRotation != Vector3.zero)
                        Add("弹体旋转", shot.visualRotation);
                    if (shot.HasProjectileScale)
                        Add("投射物整体缩放", shot.EffectiveProjectileScale);
                    string progress = shot.progressMode == SkillProjectile.ProgressMode.Duration ? "指定飞行时长" : "按初速度和加速度";
                    Add("飞行进度", shot.UsesLaunchDisplacement ? "从发射点按位移取点" : progress);
                    if (!shot.UsesLaunchDisplacement && (shot.IsOrbit || shot.progressMode == SkillProjectile.ProgressMode.Duration)) Add("飞行时长（秒）", shot.flightSeconds);
                    Add("初速（米/秒）", shot.speed);
                    Add("加速度", shot.acceleration); Add("拖尾时长（秒）", shot.trailSeconds); Add("命中特效缩放", shot.impactScale);
                    if (!shot.IsDirectional && shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget) Add("追踪超时（秒）", shot.trackingTimeout);
                }
                Add("命中后", shot.pierce ? "穿过去，继续飞" : "打中第一个就停");
                if (shot.pierce)
                {
                    Add("最多打几个不同角色", shot.maxHitActors);
                    Add("同一角色可再次命中", shot.repeatHits);
                    if (shot.repeatHits) { Add("同一角色命中间隔（秒）", shot.repeatInterval); Add("每个角色最多受击次数", shot.hitsPerActor); }
                }
                Add("可命中对象", shot.hitRecipients.ToString()); Add("命中标签", string.Join("、", shot.hitTags));
                Add("命中盒尺寸（米）", shot.hitBoxSize);
                if (shot.HasProjectileScale) Add("缩放后命中盒尺寸（米）", shot.EffectiveHitBoxSize);
                Add("命中盒偏移", shot.hitBoxOffset); Add("受击层掩码", shot.hitLayers.value);
                Add("命中盒开启（秒）", shot.hitBoxStart); Add("开启时长（0 至飞行结束）", shot.hitBoxSeconds);
            }
        }
        if (node.ClassName == "OriginalSkillVisual" && new[] {1, 2, 6}.Contains(node.IntValues.ElementAtOrDefault(0)))
        {
            var cue = OriginalSkillVisualAction.EffectFor(node, original);
            if (cue != null)
            {
                var cuePrefab = SkillPrefabField.Resolve(cue.prefabBinding);
                Add("特效 Prefab", cuePrefab); Add("挂接对象", cue.onTarget ? "目标" : "施法者"); Add("挂点", cue.bone);
                Add("跟随位置", cue.followBone); Add("使用挂点旋转", cue.followRotation);
                string duration = "按粒子自身时长";
                if (cue.duration > 0) duration = cue.duration + " 秒";
                else if (cuePrefab && cuePrefab.TryGetComponent<OriginalEffectLifetime>(out var lifetime))
                    duration = $"原作预制体 {lifetime.seconds:0.###} 秒";
                Add("显示时长", duration);
                if (cue.HasOffset) Add("特效位置偏移（米）", cue.offset);
                if (cue.HasRotation) Add("特效旋转（度）", cue.rotation);
                if (cue.HasScale) Add("特效整体缩放", cue.EffectiveScale);
                info.onContact = node.IntValues[0] == 6 && cue.triggerHit;
                if (node.IntValues[0] == 6) Add("触发目标命中", cue.triggerHit);
                if (info.onContact)
                {
                    Add("命中延迟（秒）", cue.hitDelay);
                    Add("命中盒尺寸（米）", cue.hitBoxSize);
                    if (cue.HasScale) Add("缩放后命中盒尺寸（米）", cue.EffectiveHitBoxSize);
                }
            }
        }
        if (node.ClassName == "FormulaImpact" && node.calculation != null)
        {
            var c = node.calculation;
            Add("结算方式", c.EffectiveMode == SkillCalculation.Mode.NativeGraph ? "MCC 原生图" : "伤害流程");
            Add("逻辑段", c.logicIndex); Add("分段倍率（%）", string.Join(" / ", c.segmentPercent));
            Add("等级表", c.levels);
            if (c.EffectiveMode == SkillCalculation.Mode.NativeGraph)
            {
                Add("结算图", c.nativeGraph);
                foreach (var p in c.nativeParameters) Add(p.key, p.value);
            }
            else
            {
                Add("流程资产", c.ActiveFlow);
                foreach (var stage in c.GetStageEntries().Where(s => s != null))
                    Add(stage.label, (c.IsStageEnabled(stage.id) ? "启用" : "关闭") + " · " + stage.kind +
                        (stage.formula ? " · " + AssetPath(stage.formula) : "") +
                        (stage.conditionChance ? " · 条件 " + AssetPath(stage.conditionChance) : ""));
            }
        }
        return info;
    }

    private static string AssetPath(UnityEngine.Object asset) => asset ? AssetDatabase.GetAssetPath(asset) : "";

    private static string Record(string guid)
    {
        var path = AssetDatabase.GUIDToAssetPath(guid);
        var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
        if (!graph || graph.RootSet == null) throw new InvalidDataException("无法读取技能图 " + path);
        var original = graph as OriginalSkillGraph;
        var actions = graph.RootSet.Actions.Select(a => Describe(graph, a)).ToArray();
        var db = GameManager.OverTimeEffectData;
        var info = new AssetInfo {
            guid = guid, path = path, name = graph.name, original = original, enemy = original ? SkillPrefabField.AssetPathOf(original.previewEnemyBinding) : "",
            character = graph.libraryCharacter ? graph.libraryCharacter.name : "",
            camp = graph.libraryCharacter ? (graph.libraryCharacter.camp == SkillLibraryCharacter.Camp.Friendly ? "友方" : "敌方") : "未归属角色",
            actions = actions, unwiredHit = graph.RootSet.Actions.Where((a, i) => actions[i].onContact)
                .Any(a => a.outputPort.Count == 0 || a.outputPort[0].uid.Count == 0),
            levels = graph.RootSet.Actions.Where(a => a.ClassName == "FormulaImpact").Select(a => a.calculation?.levels)
                .Where(t => t).Distinct().Select(t => new Table { path = AssetPath(t), rows = t.rows }).ToArray(),
            statuses = db ? db.overTimeEffects.Where(e => e.DesignGraph == graph).Select(e => new Field(e.name + " · " + e.uid,
                (e.permanent ? "永久" : e.duration + " 秒") + (e.layered ? " · 最多 " + e.maxLayer + " 层" : "") +
                (e.interruptCastOnEnter ? " · 打断施法" : ""))).ToArray() : Array.Empty<Field>()
        };
        return "{\"asset\":" + JsonUtility.ToJson(info) + ",\"graph\":" + EditorJsonUtility.ToJson(graph) + "}";
    }

    [MenuItem("Tools/技能工作台/同步全部技能至 H5 编辑器")]
    public static void Export()
    {
        if (string.IsNullOrWhiteSpace(GameSkillPaths.Current?.catalogOutput)) return;
        var records = SkillIds().Select(Record);
        string data = "// Generated by OriginalSkillEditorExport.\nwindow.unitySkillCatalog = [\n" +
            string.Join(",\n", records) + "\n];\n";
        var reference = GameSkillPaths.Current.damageReference;
        if (reference) data += "window.unityDamageReference = " + reference.text.TrimStart('\uFEFF').Trim() + ";\n";
        string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), GameSkillPaths.Current.catalogOutput);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "unity-skill-catalog.js");
        if (File.Exists(path) && File.ReadAllText(path) == data) return;
        string temp = Path.Combine(folder, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temp, data, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Queue()
    {
        if (queued) return;
        queued = true;
        EditorApplication.delayCall += () => { queued = false; Export(); };
    }

}

internal sealed class OriginalSkillEditorSave : AssetModificationProcessor
{
    private static string[] OnWillSaveAssets(string[] paths)
    {
        if (paths.Any(Relevant)) OriginalSkillEditorExport.Queue();
        return paths;
    }

    internal static bool Relevant(string path)
    {
        var profile = GameSkillPaths.Current;
        if (!profile || string.IsNullOrWhiteSpace(profile.catalogOutput)) return false;
        if (path == GameSkillPaths.PathOf(profile.damageReference) || path == GameSkillPaths.PathOf(profile)) return true;
        return new[] { profile.contentFolder, profile.skillFolder, profile.legacySkillFolder, profile.roleFolder, profile.formulaFolder, profile.artFolder }
            .Any(folder => folder && path.StartsWith(GameSkillPaths.PathOf(folder) + "/", StringComparison.Ordinal));
    }
}

internal sealed class OriginalSkillEditorImport : AssetPostprocessor
{
    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] oldPaths)
    {
        // Moving dependencies may change the path shown for a clip or prefab.
        if (imported.Concat(deleted).Concat(moved).Concat(oldPaths).Any(OriginalSkillEditorSave.Relevant))
            OriginalSkillEditorExport.Queue();
    }
}
