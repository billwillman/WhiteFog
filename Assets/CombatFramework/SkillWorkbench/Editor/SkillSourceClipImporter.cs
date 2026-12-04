using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SoftKitty
{
    // Source bundles contain runtime muscle curves. Sample them on the matching original rig
    // before creating an editor .anim; cloning the bundle clip produces an empty editor clip.
    public static class SkillSourceClipImporter
    {
        [Serializable] private sealed class Manifest { public string sourceRoot, previewActor; public Entry[] entries; }
        [Serializable] private sealed class PreviewField { public string key; public float value; }
        [Serializable] private sealed class Entry
        {
            public string bundle, asset, modelBundle, modelAsset, output;
            public string skillName, graphOutput, libraryCharacter;
            public string levelTable, damageFlow, previewCastEffect, previewTrailEffect, previewHitEffect;
            public string burnStatusUid, statusDb, statusGraphPath, tickLevelTable;
            public float burnSeconds, burnTickRatio;
            public string requiredStatusUid, bonusLevelTable;
            public float bonusRatio;
            public string slowStatusUid, slowTemplateUid;
            public float slowSeconds, slowMultiplier, critReduction, critSeconds;
            public float previewImpactSeconds;
            public int sourceId, targetLimit;
            public PreviewField[] previewFields;
            public RecordedFlight recordedFlight;
            public HandCue[] castCues;
        }

        [Serializable] private sealed class RecordedFlight
        {
            public string prefab, configuration, muzzle, targetBone;
            public float releaseSeconds, flightSeconds;
            public bool convertAttachedTrail;
            public HandCue[] handCues;
        }

        [Serializable] private sealed class HandCue
        {
            public string prefab, bone, replaces;
            public float duration, start;
        }

        private struct Pose
        {
            public Vector3 position, scale;
            public Quaternion rotation;
            public Pose(Transform bone)
            {
                position = bone.localPosition;
                rotation = bone.localRotation;
                scale = bone.localScale;
            }
        }

        public static void BatchImport()
        {
            var manifest = ReadManifest();
            foreach (var entry in manifest.entries)
            {
                string destination = entry.output.Replace('\\', '/');
                if (!destination.StartsWith("Assets/", StringComparison.Ordinal) || destination.Contains("../"))
                    throw new InvalidDataException("输出必须位于 Assets 内：" + destination);
                if (AssetDatabase.LoadMainAssetAtPath(destination)) throw new IOException("已存在，未覆盖：" + destination);
                if (string.IsNullOrEmpty(entry.modelBundle)) throw new InvalidDataException("缺少动作模型包：" + entry.asset);
                var clips = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, entry.bundle));
                var models = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, entry.modelBundle));
                try
                {
                    if (!clips || !models) throw new InvalidDataException("无法加载原包：" + entry.bundle + " / " + entry.modelBundle);
                    string clipPath = clips.GetAllAssetNames().SingleOrDefault(n => string.Equals(n, entry.asset, StringComparison.OrdinalIgnoreCase));
                    if (clipPath == null) throw new FileNotFoundException("包内找不到动作：" + entry.asset);
                    var clip = clips.LoadAsset<AnimationClip>(clipPath);
                    GameObject model;
                    if (string.IsNullOrEmpty(entry.modelAsset))
                        model = models.LoadAllAssets<GameObject>().FirstOrDefault(x => x.GetComponentInChildren<Animator>(true));
                    else
                    {
                        string modelPath = models.GetAllAssetNames().SingleOrDefault(n => string.Equals(n, entry.modelAsset, StringComparison.OrdinalIgnoreCase));
                        model = modelPath == null ? null : models.LoadAsset<GameObject>(modelPath);
                    }
                    if (!clip || !model) throw new InvalidDataException("缺少动作或带 Animator 的原作模型：" + entry.asset);
                    var baked = Bake(clip, model);
                    string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? throw new InvalidDataException("缺少工程目录");
                    Directory.CreateDirectory(Path.Combine(projectRoot, Path.GetDirectoryName(destination) ?? throw new InvalidDataException(destination)));
                    AssetDatabase.CreateAsset(baked, destination);
                    Debug.Log("原作骨骼动作已导入：" + destination + " · " + AnimationUtility.GetCurveBindings(baked).Length + " 条曲线");
                    if (!string.IsNullOrEmpty(entry.graphOutput)) CreateMotionGraph(entry, baked);
                }
                finally
                {
                    if (models) models.Unload(true);
                    if (clips) clips.Unload(true);
                }
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        public static void BatchCreateMotionGraphs()
        {
            var manifest = ReadManifest();
            foreach (var entry in manifest.entries)
            {
                if (string.IsNullOrEmpty(entry.graphOutput)) continue;
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.output);
                if (!clip || AnimationUtility.GetCurveBindings(clip).Length < 10)
                    throw new InvalidDataException("动作缺少已验证骨骼曲线：" + entry.output);
                CreateMotionGraph(entry, clip);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        public static void BatchValidateMotionGraphs()
        {
            var manifest = ReadManifest();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(manifest.previewActor);
            if (!prefab) throw new InvalidDataException("预览角色资源不存在：" + manifest.previewActor);
            var actor = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var animator = actor.GetComponentInChildren<Animator>(true);
                if (!animator) throw new InvalidDataException("预览角色缺少 Animator");
                foreach (var entry in manifest.entries)
                {
                    var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.output);
                    if (!graph || SkillAnimationClipField.ResolveCastMotion(graph, out _, out _) != clip || graph.RootSet?.Actions.Count != 1 ||
                        SkillAnimationClipField.Resolve(graph.RootSet.Actions[0].motion) != clip)
                        throw new InvalidDataException("技能图动作绑定不一致：" + entry.graphOutput);
                    var bindings = AnimationUtility.GetCurveBindings(clip);
                    var paths = bindings.Select(b => b.path).Distinct().ToArray();
                    int matched = paths.Count(p => p.Length == 0 || animator.transform.Find(p));
                    if (matched != paths.Length || matched == 0)
                        throw new InvalidDataException("预览角色骨骼路径不匹配：" + entry.skillName + " · " + matched + "/" + paths.Length);
                    Debug.Log("原作动作与预览角色骨骼匹配：" + entry.skillName + " · " + matched + " 条路径 · " + bindings.Length + " 条曲线");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(actor); }
        }

        public static void BatchAddConfiguredCastEvents()
        {
            var catalog = GameSkillPaths.Current?.cooldownCatalog;
            if (!catalog) throw new InvalidDataException("工程未绑定技能冷却配置");
            foreach (var entry in ReadManifest().entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                if (!graph || graph.RootSet == null) throw new InvalidDataException("技能图不存在：" + entry.graphOutput);
                const string statusUid = "source-motion-status";
                if (!graph.RootSet.Notes.Any(n => n.Uid == statusUid))
                    graph.RootSet.Notes.Add(new Note { Uid = statusUid, Name = "制作状态", Position = new Vector2(700, 0),
                        Text = "已导入原作角色动作；命中时点、特效、等级公式和状态尚未接线。当前图不能用于伤害与效果验收。" });
                graph.summaryNoteId = statusUid;
                foreach (var rule in catalog.eventRules.Where(r => r != null && r.AppliesTo(graph) &&
                    !string.IsNullOrEmpty(r.eventUid) && r.amountSeconds > 0))
                {
                    if (graph.RootSet.Actions.Any(a => a.ClassName == "Event" &&
                        a.StringValues.Count > 0 && a.StringValues[0] == rule.eventUid)) continue;
                    var action = SkillWorkbench.AddAction(graph.RootSet, "Event", 0);
                    action.StringValues[0] = rule.eventUid;
                    action.BoolValues[0] = true;
                    var receiver = graph.RootSet.Entities.Find(e => action.inputPort[1].uid.Contains(e.Uid + "#0"));
                    var seconds = graph.RootSet.Variables.Find(v => action.inputPort[2].uid.Contains(v.Uid + "#0"));
                    if (receiver == null || seconds == null) throw new InvalidDataException("事件参数连线不完整：" + graph.name);
                    receiver.Type = EntityType.Dealer;
                    seconds.Constant = rule.amountSeconds;
                    graph.InvalidateCompiledGraph();
                    EditorUtility.SetDirty(graph);
                    Debug.Log("已连接 MCC 施放事件：" + graph.name + " · " + rule.eventUid + " · " + rule.amountSeconds + " 秒");
                }
                EditorUtility.SetDirty(graph);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchAddPreviewCombat()
        {
            foreach (var entry in ReadManifest().entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var levels = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable);
                var flow = AssetDatabase.LoadAssetAtPath<SkillDamageFlow>(entry.damageFlow);
                if (!graph || !levels || !flow || entry.previewImpactSeconds <= 0)
                    throw new InvalidDataException("结算图的技能、等级表、流程或预览时间缺失：" + entry.skillName);
                if (graph.RootSet.Actions.Any(a => a.ClassName == "FormulaImpact"))
                    throw new InvalidOperationException("结算图已经存在，拒绝重复生成：" + entry.skillName);
                var hit = SkillWorkbench.AddAction(graph.RootSet, "FormulaImpact", entry.previewImpactSeconds);
                hit.calculation.SetActiveFlow(flow);
                hit.calculation.levels = levels;
                var selector = SkillWorkbench.EnableRecipientRule(graph.RootSet, hit, 2);
                selector.selectionRules = new SkillTargetSelection { sceneEnemies = true, maxTargets = Math.Max(1, entry.targetLimit) };
                if (!string.IsNullOrEmpty(entry.previewCastEffect))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.previewCastEffect);
                    if (!prefab) throw new InvalidDataException("找不到施法特效：" + entry.previewCastEffect);
                    var visual = SkillWorkbench.AddAction(graph.RootSet, "OriginalSkillVisual", 0);
                    visual.IntValues[0] = 1;
                    visual.visualEffect = new OriginalSkillGraph.EffectCue {
                        prefabBinding = SkillPrefabField.FromPrefab(prefab),
                        duration = SkillPrefabField.DefaultDuration(prefab),
                        bone = "root", followBone = true
                    };
                }
                var note = graph.RootSet.Notes.Find(n => n.Uid == "source-motion-status");
                if (note != null) note.Text = "已接原作动作、等级表和通用命中/防御/护盾结算。出手时点为本工程 Preview 调校值，尚非原作逐帧配置；附加状态和特效仍需逐项验收。";
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已接预览结算图：" + entry.skillName + " · " + entry.previewImpactSeconds + " 秒 · 目标上限 " + entry.targetLimit);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchAddPreviewVfx()
            => AddPreviewVfx(ReadManifest().entries);

        private static void AddPreviewVfx(IEnumerable<Entry> entries)
        {
            foreach (var entry in entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var impact = graph?.RootSet?.Actions.FirstOrDefault(a => a.ClassName == "FormulaImpact");
                if (!graph || impact == null) throw new InvalidDataException("缺少基础结算图：" + entry.skillName);
                void Add(string path, float time, bool onTarget, string bone, Action after = null)
                {
                    if (string.IsNullOrEmpty(path)) return;
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (!prefab) throw new FileNotFoundException("原作特效未导入：" + path);
                    var existing = graph.RootSet.Actions.FirstOrDefault(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding) == prefab);
                    if (existing != null)
                    {
                        if (onTarget && after != null)
                            SkillWorkbench.BindEntityRole(graph.RootSet, existing, 2, EntityType.Target);
                        return;
                    }
                    var visual = SkillWorkbench.AddConfiguredAction(graph.RootSet, "OriginalSkillVisual", 1, time, after);
                    visual.visualEffect = new OriginalSkillGraph.EffectCue {
                        prefabBinding = SkillPrefabField.FromPrefab(prefab),
                        duration = SkillPrefabField.DefaultDuration(prefab),
                        bone = bone, onTarget = onTarget,
                        followBone = !onTarget, followRotation = !onTarget
                    };
                    if (onTarget && after != null)
                        SkillWorkbench.BindEntityRole(graph.RootSet, visual, 2, EntityType.Target);
                }
                Add(entry.previewCastEffect, 0, false, "root");
                if (string.IsNullOrEmpty(entry.recordedFlight?.prefab) && !string.IsNullOrEmpty(entry.previewTrailEffect))
                    Add(entry.previewTrailEffect, .3f, false, "weapon_r");
                foreach (var cue in entry.castCues ?? Array.Empty<HandCue>())
                {
                    var prefab = RequiredEffect(cue.prefab);
                    var visual = graph.RootSet.Actions.FirstOrDefault(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding) == prefab);
                    if (visual == null) visual = SkillWorkbench.AddConfiguredAction(graph.RootSet,"OriginalSkillVisual",1,cue.start);
                    visual.WaitTime = cue.start;
                    visual.visualEffect = new OriginalSkillGraph.EffectCue {
                        prefabBinding = SkillPrefabField.FromPrefab(prefab), bone = cue.bone,
                        duration = cue.duration > 0 ? cue.duration : SkillPrefabField.DefaultDuration(prefab),
                        followBone = true, followRotation = true };
                    SkillWorkbench.BindEntityRole(graph.RootSet,visual,1,EntityType.Dealer);
                }
                Add(entry.previewHitEffect, 0, true, "vfx_p_hit", impact);
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已接原包特效兼容版：" + entry.skillName);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchBindRecordedFlights()
        {
            var entries = ReadManifest().entries.Where(e => !string.IsNullOrEmpty(e.recordedFlight?.prefab)).ToArray();
            AddPreviewVfx(ReadManifest().entries.Where(e => !string.IsNullOrEmpty(e.recordedFlight?.prefab) || e.castCues?.Length > 0));
            foreach (var entry in entries)
            {
                var flight = entry.recordedFlight;
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var root = graph.RootSet;
                var selector = root.Actions.Single(a => a.ClassName == "SelectTarget");
                var impact = root.Actions.First(a => a.ClassName == "FormulaImpact");
                var snap = AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(flight.configuration);
                if (!snap)
                {
                    snap = ScriptableObject.CreateInstance<SkillProjectileSnap>();
                    snap.settings = new SkillProjectile {
                        prefabBinding = SkillPrefabField.FromPrefab(RequiredEffect(flight.prefab)), launchBone = flight.muzzle, targetBone = flight.targetBone,
                        progressMode = SkillProjectile.ProgressMode.Duration, flightSeconds = flight.flightSeconds
                    };
                    AssetDatabase.CreateAsset(snap,flight.configuration);
                }
                var shot = root.Actions.SingleOrDefault(a => a.projectileSnap == snap);
                if (shot == null)
                {
                    if (!selector.outputPort[0].uid.Contains(impact.Uid + "#0"))
                        throw new InvalidDataException("技能已有不同的选目标分支：" + entry.graphOutput);
                    if (flight.convertAttachedTrail)
                        shot = root.Actions.SingleOrDefault(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding) == SkillPrefabField.Resolve(snap.settings.prefabBinding));
                    if (shot != null)
                    {
                        if (!shot.inputPort[0].uid.SequenceEqual(new[]{root.Uid + "#0"}))
                            throw new InvalidDataException("预览拖尾已有其他事件来源：" + shot.Uid);
                        root.outputPort[0].uid.Remove(shot.Uid + "#0");
                        shot.inputPort[0].uid.Clear();
                        shot.inputPort[0].uid.Add(selector.Uid + "#0");
                        selector.outputPort[0].uid.Add(shot.Uid + "#0");
                        shot.IntValues[0] = 3;
                        shot.WaitTime = 0;
                        shot.visualEffect = null;
                        shot.requiresProjectileSnap = true;
                    }
                    else shot = SkillWorkbench.AddConfiguredAction(root,"OriginalSkillVisual",3,0,selector);
                    shot.projectileSnap = snap;
                    SkillWorkbench.BindEntityRole(root,shot,1,EntityType.Dealer);
                    SkillWorkbench.BindEntityRole(root,shot,2,EntityType.SelectedTarget);
                    shot.EnsureArrivalPort();
                    selector.outputPort[0].uid.Remove(impact.Uid + "#0");
                    impact.inputPort[0].uid.Remove(selector.Uid + "#0");
                    shot.outputPort[0].uid.Add(impact.Uid + "#0");
                    impact.inputPort[0].uid.Add(shot.Uid + "#0");
                    selector.StringValues[0] = shot.Uid + "#2";
                    SkillWorkbench.BindEntityRole(root,impact,2,EntityType.Target);
                }
                selector.WaitTime = flight.releaseSeconds;
                foreach (var node in root.Actions) SkillWorkbench.TryAutoBakeSocket(graph, node, importing: true);
                foreach (var cue in flight.handCues ?? Array.Empty<HandCue>())
                {
                    var prefab = RequiredEffect(cue.prefab);
                    var hand = root.Actions.FirstOrDefault(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding) == prefab);
                    if (hand == null && !string.IsNullOrEmpty(cue.replaces))
                    {
                        var previous = RequiredEffect(cue.replaces);
                        hand = root.Actions.FirstOrDefault(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding) == previous);
                    }
                    if (hand == null) hand = SkillWorkbench.AddConfiguredAction(root,"OriginalSkillVisual",1,0);
                    hand.WaitTime = 0;
                    hand.visualEffect = new OriginalSkillGraph.EffectCue {
                        prefabBinding = SkillPrefabField.FromPrefab(prefab), bone = cue.bone, followBone = true, followRotation = true,
                        duration = cue.duration > 0 ? cue.duration : SkillPrefabField.DefaultDuration(prefab)
                    };
                    SkillWorkbench.BindEntityRole(root,hand,1,EntityType.Dealer);
                }
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
            }
            AssetDatabase.SaveAssets();
        }

        private static GameObject RequiredEffect(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!prefab) throw new FileNotFoundException(path);
            return prefab;
        }

        public static void BatchValidatePreviewCombat()
        {
            foreach (var entry in ReadManifest().entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                if (!graph || graph.RootSet == null) throw new InvalidDataException("技能图缺失：" + entry.skillName);
                var motion = graph.RootSet.Actions.FirstOrDefault(SkillMotion.UsesBinding);
                var motionActor = motion == null ? null : graph.RootSet.Entities.FirstOrDefault(e =>
                    motion.inputPort[1].uid.Contains(e.Uid + "#0"));
                if (motionActor?.Type != EntityType.Dealer)
                    throw new InvalidDataException("角色动作没有绑定施法者：" + entry.skillName);
                var impacts = graph.RootSet.Actions.Where(a => a.ClassName == "FormulaImpact").ToArray();
                if (impacts.Length < 1) throw new InvalidDataException("基础结算节点缺失：" + entry.skillName);
                var impact = impacts[0];
                foreach (var hit in impacts)
                {
                    hit.calculation.ValidateFlow();
                    hit.calculation.ValidateShares(FormulaImpactAction.SegmentCount(hit));
                }
                if (impact.calculation.levels != AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable.Replace(".asset", "_预览结算.asset")) ||
                    impact.calculation.ActiveFlow != AssetDatabase.LoadAssetAtPath<SkillDamageFlow>(entry.damageFlow))
                    throw new InvalidDataException("等级表或公式引用不符：" + entry.skillName);
                if (entry.previewFields != null && impact.calculation.levels.rows.Any(row =>
                    entry.previewFields.Any(field => !row.fields.Any(value => value.key == field.key))))
                    throw new InvalidDataException("预览等级表缺少公式输入：" + entry.skillName);
                var recipient = impact;
                if (!string.IsNullOrEmpty(entry.recordedFlight?.prefab))
                {
                    recipient = graph.RootSet.Actions.SingleOrDefault(a => SkillProjectile.IsLaunch(a) &&
                        a.projectileSnap && SkillPrefabField.Resolve(a.projectileSnap.settings.prefabBinding) == RequiredEffect(entry.recordedFlight.prefab) &&
                        a.outputPort.Any(p => p.uid.Contains(impact.Uid + "#0")));
                    if (recipient == null) throw new InvalidDataException("缺少投射物到实际受击结算的连线：" + entry.skillName);
                }
                var selector = graph.RootSet.Actions.FirstOrDefault(a => a.ClassName == "SelectTarget" &&
                    a.outputPort.Any(p => p.uid.Contains(recipient.Uid + "#0")));
                if (selector?.EffectiveSelection?.Limit != entry.targetLimit || !selector.EffectiveSelection.sceneEnemies)
                    throw new InvalidDataException("目标选择与原表上限不符：" + entry.skillName);
                if (!string.IsNullOrEmpty(entry.burnStatusUid))
                {
                    var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(entry.statusDb);
                    if (db?.overTimeEffects.FirstOrDefault(e => e.uid == entry.burnStatusUid) == null ||
                        !impacts.Any(a => a != impact && a.Count == 2 && a.calculation.levels ==
                            AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.tickLevelTable)))
                        throw new InvalidDataException("灼烧状态或两跳结算缺失：" + entry.skillName);
                }
                if (!string.IsNullOrEmpty(entry.requiredStatusUid) && impacts.Length < 2)
                    throw new InvalidDataException("状态条件追加段缺失：" + entry.skillName);
                if (!string.IsNullOrEmpty(entry.slowStatusUid) &&
                    AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(entry.statusDb)?.overTimeEffects
                        .FirstOrDefault(e => e.uid == entry.slowStatusUid) == null)
                    throw new InvalidDataException("减速状态缺失：" + entry.skillName);
                if (entry.critSeconds > 0 && !graph.RootSet.Actions.Any(a => a.ClassName == "TempAttributeChange" &&
                    a.StringValues.FirstOrDefault() == "crit"))
                    throw new InvalidDataException("会心临时属性缺失：" + entry.skillName);
                foreach (var action in graph.RootSet.Actions)
                {
                    var cuePrefab = SkillPrefabField.Resolve(action.visualEffect?.prefabBinding);
                    if (!cuePrefab) continue;
                    foreach (var renderer in cuePrefab.GetComponentsInChildren<Renderer>(true))
                        if (renderer.sharedMaterials.Any(m => !m || !m.shader || !m.shader.isSupported))
                            throw new InvalidDataException("特效材质缺失或 Shader 不支持：" + entry.skillName + " · " + renderer.name);
                }
                var compiled = new CombatRoot().InitRoot(graph.RootSet);
                if (compiled == null || compiled.NodeDic.Count == 0)
                    throw new InvalidDataException("MCC 运行图编译失败：" + entry.skillName);
                Debug.Log("五招技能图引用通过：" + entry.skillName + " · 目标上限 " + selector.EffectiveSelection.Limit +
                    " · 结算节点 " + impacts.Length + " · 特效节点 " + graph.RootSet.Actions.Count(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding)));
            }
        }

        public static void BatchNormalizePreviewLevels()
        {
            foreach (var entry in ReadManifest().entries)
            {
                var source = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable);
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var impact = graph?.RootSet?.Actions.FirstOrDefault(a => a.ClassName == "FormulaImpact");
                if (!source || impact?.calculation == null) throw new InvalidDataException("缺少原表或结算图：" + entry.skillName);
                string path = entry.levelTable.Replace(".asset", "_预览结算.asset");
                var runtime = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(path);
                if (!runtime)
                {
                    runtime = ScriptableObject.CreateInstance<SkillLevelTable>();
                    runtime.name = source.name + "_预览结算";
                    foreach (var row in source.rows)
                    {
                        var copy = new SkillLevelTable.Row { level = row.level };
                        foreach (var field in row.fields)
                            copy.fields.Add(new SkillLevelTable.Field { key = field.key, value = field.key == "flat" ? 0 : field.value });
                        var originalFlat = row.fields.FirstOrDefault(f => f.key == "flat");
                        if (originalFlat != null)
                            copy.fields.Add(new SkillLevelTable.Field { key = "source.flat", value = originalFlat.value });
                        runtime.rows.Add(copy);
                    }
                    AssetDatabase.CreateAsset(runtime, path);
                }
                impact.calculation.levels = runtime;
                EnsurePreviewFields(runtime, entry);
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("原表未知固定项已隔离：" + entry.skillName + " · " + path);
            }
            AssetDatabase.SaveAssets();
        }

        // Safe to rerun on existing imported graphs. The manifest owns preview-only formula inputs.
        public static void BatchRepairPreviewInputs()
        {
            foreach (var entry in ReadManifest().entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var table = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable.Replace(".asset", "_预览结算.asset"));
                if (!graph || !table) throw new InvalidDataException("缺少技能图或预览等级表：" + entry.skillName);
                var motion = graph.RootSet.Actions.FirstOrDefault(SkillMotion.UsesBinding);
                if (motion == null) throw new InvalidDataException("缺少角色动作：" + entry.skillName);
                SkillWorkbench.BindEntityRole(graph.RootSet, motion, 1, EntityType.Dealer);
                EnsurePreviewFields(table, entry);
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已修复试放动作与公式输入：" + entry.skillName);
            }
            AssetDatabase.SaveAssets();
        }

        private static void EnsurePreviewFields(SkillLevelTable table, Entry entry)
        {
            if (entry.previewFields == null) return;
            foreach (var row in table.rows)
                foreach (var field in entry.previewFields)
                    if (!string.IsNullOrWhiteSpace(field.key) && !row.fields.Any(f => f.key == field.key))
                        row.fields.Add(new SkillLevelTable.Field { key = field.key, value = field.value });
            EditorUtility.SetDirty(table);
        }

        public static void BatchAddConfiguredBurn()
        {
            foreach (var entry in ReadManifest().entries.Where(e => !string.IsNullOrEmpty(e.burnStatusUid)))
            {
                var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(entry.statusDb);
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var source = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable);
                var flow = AssetDatabase.LoadAssetAtPath<SkillDamageFlow>(entry.damageFlow);
                if (!db || !graph || !source || !flow || entry.burnSeconds < 2 || entry.burnTickRatio <= 0)
                    throw new InvalidDataException("灼烧配置不完整：" + entry.skillName);
                var markerGraph = AssetDatabase.LoadAssetAtPath<GraphObject>(entry.statusGraphPath);
                if (!markerGraph)
                {
                    markerGraph = ScriptableObject.CreateInstance<GraphObject>();
                    markerGraph.RootSet = new Root();
                    markerGraph.RootSet.Reset();
                    AssetDatabase.CreateAsset(markerGraph, entry.statusGraphPath);
                }
                var status = db.overTimeEffects.FirstOrDefault(e => e.uid == entry.burnStatusUid);
                if (status == null)
                {
                    status = new OverTimeEffect {
                        uid = entry.burnStatusUid, name = "灼烧", chineseDescription = "燃木刀法命中后持续两跳；每跳按攻击倍率另行结算",
                        category = "DoT", duration = entry.burnSeconds, maxLayer = 1,
                        layered = false, canBeRefreshed = true, canBeDispelled = true,
                        DesignGraph = markerGraph
                    };
                    db.overTimeEffects.Add(status);
                    db.GetId(entry.burnStatusUid);
                    db.GenerateUniqueHash();
                    EditorUtility.SetDirty(db);
                }
                var ticks = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.tickLevelTable);
                if (!ticks)
                {
                    ticks = ScriptableObject.CreateInstance<SkillLevelTable>();
                    foreach (var row in source.rows)
                    {
                        var copy = new SkillLevelTable.Row { level = row.level };
                        copy.fields.Add(new SkillLevelTable.Field { key = "ratio", value = entry.burnTickRatio });
                        copy.fields.Add(new SkillLevelTable.Field { key = "flat", value = 0 });
                        ticks.rows.Add(copy);
                    }
                    AssetDatabase.CreateAsset(ticks, entry.tickLevelTable);
                }
                var root = graph.RootSet;
                var first = root.Actions.First(a => a.ClassName == "FormulaImpact");
                if (!root.Actions.Any(a => a.ClassName == "OverTimeEffect" && a.inputPort[0].uid.Contains(first.Uid + "#0")))
                {
                    var apply = SkillWorkbench.AddConfiguredAction(root, "OverTimeEffect", 0, 0, first);
                    var id = root.Variables.First(v => apply.inputPort[2].uid.Contains(v.Uid + "#0"));
                    id.Constant = db.GetId(entry.burnStatusUid);
                    SkillWorkbench.BindEntityRole(root, apply, 1, EntityType.Target);
                }
                if (!root.Actions.Any(a => a.ClassName == "FormulaImpact" && a != first))
                {
                    var tick = SkillWorkbench.AddConfiguredAction(root, "FormulaImpact", 0, 1, first);
                    SkillWorkbench.BindEntityRole(root, tick, 2, EntityType.Target);
                    tick.Type = ActionType.Multiple_Time;
                    tick.Count = 2;
                    tick.Interval = 1;
                    tick.calculation.SetActiveFlow(flow);
                    tick.calculation.levels = ticks;
                    tick.calculation.SetStageEnabled("accuracy", false);
                    tick.calculation.independentSegment = true;
                    tick.calculation.segmentPercent = new List<float> { 100, 100 };
                    var condition = SkillWorkbench.AddActionCondition(root, tick, "OverTimeEffect");
                    condition.StringValues[0] = entry.burnStatusUid;
                    SkillWorkbench.BindEntityRole(root, condition, 0, EntityType.Target);
                }
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已接灼烧状态及两跳公式伤害：" + entry.skillName);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchAddConditionalBonus()
        {
            foreach (var entry in ReadManifest().entries.Where(e => !string.IsNullOrEmpty(e.requiredStatusUid)))
            {
                var source = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.levelTable);
                var flow = AssetDatabase.LoadAssetAtPath<SkillDamageFlow>(entry.damageFlow);
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                if (!source || !flow || !graph || entry.bonusRatio <= 0)
                    throw new InvalidDataException("条件追加段配置缺失：" + entry.skillName);
                var bonusTable = AssetDatabase.LoadAssetAtPath<SkillLevelTable>(entry.bonusLevelTable);
                if (!bonusTable)
                {
                    bonusTable = ScriptableObject.CreateInstance<SkillLevelTable>();
                    foreach (var row in source.rows)
                        bonusTable.rows.Add(new SkillLevelTable.Row { level = row.level, fields = new List<SkillLevelTable.Field> {
                            new SkillLevelTable.Field { key = "ratio", value = entry.bonusRatio },
                            new SkillLevelTable.Field { key = "flat", value = 0 }
                        } });
                    AssetDatabase.CreateAsset(bonusTable, entry.bonusLevelTable);
                }
                var root = graph.RootSet;
                var first = root.Actions.First(a => a.ClassName == "FormulaImpact");
                if (root.Actions.Count(a => a.ClassName == "FormulaImpact") == 1)
                {
                    var bonus = SkillWorkbench.AddConfiguredAction(root, "FormulaImpact", 0, 0, first);
                    SkillWorkbench.BindEntityRole(root, bonus, 2, EntityType.Target);
                    bonus.calculation.SetActiveFlow(flow);
                    bonus.calculation.levels = bonusTable;
                    bonus.calculation.logicIndex = 2;
                    bonus.calculation.SetStageEnabled("accuracy", false);
                    var condition = SkillWorkbench.AddActionCondition(root, bonus, "OverTimeEffect");
                    condition.StringValues[0] = entry.requiredStatusUid;
                    SkillWorkbench.BindEntityRole(root, condition, 0, EntityType.Target);
                }
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已接目标状态条件追加段：" + entry.skillName);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchAddSupportedDebuffs()
        {
            foreach (var entry in ReadManifest().entries)
            {
                if (string.IsNullOrEmpty(entry.slowStatusUid) && entry.critSeconds <= 0) continue;
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                if (!graph) throw new InvalidDataException("技能图不存在：" + entry.skillName);
                var root = graph.RootSet;
                var first = root.Actions.First(a => a.ClassName == "FormulaImpact");
                if (!string.IsNullOrEmpty(entry.slowStatusUid))
                {
                    var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(entry.statusDb);
                    var template = db?.overTimeEffects.FirstOrDefault(e => e.uid == entry.slowTemplateUid);
                    if (!db || template?.DesignGraph == null || entry.slowSeconds <= 0 || entry.slowMultiplier <= 0)
                        throw new InvalidDataException("减速状态模板无效：" + entry.skillName);
                    if (!db.overTimeEffects.Any(e => e.uid == entry.slowStatusUid))
                    {
                        var status = new OverTimeEffect {
                            uid = entry.slowStatusUid, name = "沧浪减速", chineseDescription = "目标移速降低 15%，持续 4 秒",
                            category = "Debuff", duration = entry.slowSeconds, maxLayer = 1,
                            layered = false, canBeRefreshed = true, canBeDispelled = true,
                            DesignGraph = template.DesignGraph,
                            DynamicVariables = new List<DynamicFloat> { new DynamicFloat { uid = "每层移速倍率", value = entry.slowMultiplier } }
                        };
                        db.overTimeEffects.Add(status);
                        db.GetId(entry.slowStatusUid);
                        db.GenerateUniqueHash();
                        EditorUtility.SetDirty(db);
                    }
                    if (!root.Actions.Any(a => a.ClassName == "OverTimeEffect" && a.inputPort[0].uid.Contains(first.Uid + "#0")))
                    {
                        var apply = SkillWorkbench.AddConfiguredAction(root, "OverTimeEffect", 0, 0, first);
                        var id = root.Variables.First(v => apply.inputPort[2].uid.Contains(v.Uid + "#0"));
                        id.Constant = db.GetId(entry.slowStatusUid);
                        SkillWorkbench.BindEntityRole(root, apply, 1, EntityType.Target);
                    }
                }
                if (entry.critSeconds > 0 && !root.Actions.Any(a => a.ClassName == "TempAttributeChange" &&
                    a.StringValues.FirstOrDefault() == "crit" && a.inputPort[0].uid.Contains(first.Uid + "#0")))
                {
                    var critical = SkillWorkbench.AddConfiguredAction(root, "TempAttributeChange", 0, 0, first);
                    critical.StringValues[0] = "crit";
                    critical.IntValues[0] = (int)TempAttributeChangeAction.operations.Add;
                    critical.FloatValues[0] = entry.critSeconds;
                    var value = root.Variables.First(v => critical.inputPort[2].uid.Contains(v.Uid + "#0"));
                    value.Constant = entry.critReduction;
                    SkillWorkbench.BindEntityRole(root, critical, 1, EntityType.Target);
                }
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                Debug.Log("已接现有节点可表达的减益：" + entry.skillName);
            }
            AssetDatabase.SaveAssets();
        }

        public static void BatchRefreshPreviewNotes()
        {
            foreach (var entry in ReadManifest().entries)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(entry.graphOutput);
                var note = graph?.RootSet?.Notes.Find(n => n.Uid == "source-motion-status");
                if (note == null) throw new InvalidDataException("技能制作状态标注缺失：" + entry.skillName);
                note.Text = "已接原包角色动作、等级倍率、目标选择与基础结算。出手时点是本工程 Preview 调校值，尚未经原作逐帧核对；附加机制与表现仅以制作记录中的验收项为准。";
                EditorUtility.SetDirty(graph);
            }
            AssetDatabase.SaveAssets();
        }

        private static Manifest ReadManifest()
        {
            const string prefix = "-clipManifest=";
            string arg = Environment.GetCommandLineArgs().FirstOrDefault(s => s.StartsWith(prefix, StringComparison.Ordinal));
            if (arg == null) throw new ArgumentException("缺少 -clipManifest= 参数");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(arg.Substring(prefix.Length)));
            if (manifest?.entries == null || string.IsNullOrEmpty(manifest.sourceRoot))
                throw new InvalidDataException("动作清单缺少来源目录或条目");
            foreach (var entry in manifest.entries)
            {
                foreach (var output in new[] { entry.output, entry.graphOutput, entry.statusGraphPath, entry.tickLevelTable, entry.bonusLevelTable })
                    if (!string.IsNullOrEmpty(output) && !GameSkillContentEditor.IsResourcePath(output))
                        throw new InvalidDataException("技能资源输出须位于 Assets/Resources/：" + output);
            }
            return manifest;
        }

        private static void CreateMotionGraph(Entry entry, AnimationClip clip)
        {
            string path = entry.graphOutput.Replace('\\', '/');
            if (!GameSkillContentEditor.IsResourcePath(path))
                throw new InvalidDataException("技能图输出必须位于 Assets/Resources/ 内：" + path);
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new IOException("技能图已存在，未覆盖：" + path);
            var role = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(entry.libraryCharacter);
            if (!role) throw new InvalidDataException("技能库角色不存在：" + entry.libraryCharacter);
            var graph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
            graph.name = entry.skillName;
            graph.sourceId = entry.sourceId;
            graph.sourceVersion = "1.3.0";
            graph.combatRandomId = entry.sourceId.ToString();
            graph.libraryCharacter = role;
            graph.castTargetLimit = Math.Max(1, entry.targetLimit);
            var clipBinding = SkillAnimationClipField.FromClip(clip);
            graph.castMotionBinding = clipBinding;
            graph.RootSet = new Root();
            graph.RootSet.Reset();
            var action = SkillWorkbench.AddAction(graph.RootSet, "Animation", 0);
            action.IntValues[0] = (int)AnimationAction.AnimTypes.SkillMotionBinding;
            action.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = clipBinding.Copy() };
            SkillWorkbench.BindEntityRole(graph.RootSet, action, 1, EntityType.Dealer);
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? throw new InvalidDataException("缺少工程目录");
            Directory.CreateDirectory(Path.Combine(projectRoot, Path.GetDirectoryName(path) ?? throw new InvalidDataException(path)));
            AssetDatabase.CreateAsset(graph, path);
            Debug.Log("原作动作技能图已建立（尚无命中与结算）：" + path);
        }

        internal static AnimationClip Bake(AnimationClip source, GameObject model)
        {
            var actor = UnityEngine.Object.Instantiate(model);
            actor.hideFlags = HideFlags.HideAndDontSave;
            var graph = PlayableGraph.Create();
            try
            {
                var animator = actor.GetComponentInChildren<Animator>(true);
                if (!animator) throw new InvalidDataException("原作模型没有 Animator：" + model.name);
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.applyRootMotion = false;
                var bones = animator.GetComponentsInChildren<Transform>(true);
                var paths = bones.Select(b => RelativePath(animator.transform, b)).ToArray();
                var rest = bones.Select(b => new Pose(b)).ToArray();
                int frames = Mathf.RoundToInt(source.length * source.frameRate) + 1;
                if (frames < 2) throw new InvalidDataException("动作时长无效：" + source.name);
                var samples = new Pose[frames, bones.Length];
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var motion = AnimationClipPlayable.Create(graph, source);
                var output = AnimationPlayableOutput.Create(graph, "source", animator);
                output.SetSourcePlayable(motion);
                graph.Play();
                graph.Evaluate(0);
                for (int f = 0; f < frames; f++)
                {
                    motion.SetTime(Math.Min(f / source.frameRate, source.length));
                    graph.Evaluate(0);
                    for (int b = 0; b < bones.Length; b++) samples[f, b] = new Pose(bones[b]);
                }
                var baked = new AnimationClip { name = source.name, frameRate = source.frameRate, wrapMode = source.wrapMode };
                int curves = 0;
                for (int b = 0; b < bones.Length; b++)
                {
                    int index = b;
                    for (int f = 1; f < frames; f++)
                    {
                        var previous = samples[f - 1, b].rotation;
                        var current = samples[f, b].rotation;
                        if (Quaternion.Dot(previous, current) < 0)
                            samples[f, b].rotation = new Quaternion(-current.x, -current.y, -current.z, -current.w);
                    }
                    curves += Add(baked, paths[b], "m_LocalPosition.x", frames, source.frameRate, rest[b].position.x, f => samples[f, index].position.x);
                    curves += Add(baked, paths[b], "m_LocalPosition.y", frames, source.frameRate, rest[b].position.y, f => samples[f, index].position.y);
                    curves += Add(baked, paths[b], "m_LocalPosition.z", frames, source.frameRate, rest[b].position.z, f => samples[f, index].position.z);
                    curves += Add(baked, paths[b], "m_LocalRotation.x", frames, source.frameRate, rest[b].rotation.x, f => samples[f, index].rotation.x);
                    curves += Add(baked, paths[b], "m_LocalRotation.y", frames, source.frameRate, rest[b].rotation.y, f => samples[f, index].rotation.y);
                    curves += Add(baked, paths[b], "m_LocalRotation.z", frames, source.frameRate, rest[b].rotation.z, f => samples[f, index].rotation.z);
                    curves += Add(baked, paths[b], "m_LocalRotation.w", frames, source.frameRate, rest[b].rotation.w, f => samples[f, index].rotation.w);
                    curves += Add(baked, paths[b], "m_LocalScale.x", frames, source.frameRate, rest[b].scale.x, f => samples[f, index].scale.x);
                    curves += Add(baked, paths[b], "m_LocalScale.y", frames, source.frameRate, rest[b].scale.y, f => samples[f, index].scale.y);
                    curves += Add(baked, paths[b], "m_LocalScale.z", frames, source.frameRate, rest[b].scale.z, f => samples[f, index].scale.z);
                }
                if (curves < 10) throw new InvalidDataException("采样结果仍为空动作：" + source.name);
                Debug.Log("原作动作采样：" + source.name + " · " + frames + " 帧 · " + curves + " 条骨骼曲线");
                return baked;
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                UnityEngine.Object.DestroyImmediate(actor);
            }
        }

        private static int Add(AnimationClip clip, string path, string property, int frames, float rate, float rest, Func<int, float> sample)
        {
            bool changed = false;
            var keys = new Keyframe[frames];
            for (int f = 0; f < frames; f++)
            {
                float value = sample(f);
                if (Mathf.Abs(value - rest) > .0001f) changed = true;
                keys[f] = new Keyframe(f / rate, value);
            }
            if (!changed) return 0;
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property), new AnimationCurve(keys));
            return 1;
        }

        private static string RelativePath(Transform root, Transform bone)
        {
            if (bone == root) return string.Empty;
            string path = bone.name;
            for (var parent = bone.parent; parent && parent != root; parent = parent.parent) path = parent.name + "/" + path;
            return path;
        }
    }
}
