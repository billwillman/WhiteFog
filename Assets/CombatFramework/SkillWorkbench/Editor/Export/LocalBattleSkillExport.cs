using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SoftKitty;
using UnityEditor;
using UnityEngine;

// A local script envelope also loads over file://. The payload contains data only.
public static class LocalBattleSkillExport
{
    [Serializable] private class Package
    {
        public int version = 1, id, targetLimit;
        public string name, entry, enemyModel, randomId;
        public bool opponent, castWithoutTarget;
        public TargetQuery castRule;
        public List<Graph> graphs = new List<Graph>();
        public List<Status> statuses = new List<Status>();
        public List<SkillLevelTable.Row> levels;
        public List<StatusVarDef> declaredVars;
    }
    [Serializable] private class Graph
    {
        [NonSerialized] public HashSet<string> skipped;
        public string key, root, output;
        public List<Node> nodes = new List<Node>();
        public List<TargetQuery> selections = new List<TargetQuery>();
    }
    [Serializable] private class Port { public string type; public string[] links; }
    [Serializable] private class PriorityEntry { public string kind, attributeUid; public bool descending; }
    [Serializable] private class TargetQuery
    {
        public string node;
        public bool sceneEnemies;
        public int candidatePool;
        public int maxTargets;
        public bool unlimitedTargets;
        public int centerReference;
        public bool excludeCenterTarget;
        public float centerMaxDistance;
        public int executionMode;
        public Criterion[] filters;
        public string[] priorities;
        public PriorityEntry[] priorityEntries;
    }
    [Serializable] private class Criterion { public string kind; public float threshold, yawOffset, angle; public UnitTagQuery tag; }
    [Serializable] private class AimGate { public TargetQuery rule; public Criterion filter; }
    [Serializable] private class TagTemplate { public string uid; public string[] tags, models; public DynamicFloat[] attributes; }
    [Serializable] private class ActorFile { public string model, file, binding; }
    [Serializable] private class ActorIndex { public ActorFile[] opponents; }
    [Serializable] private class CooldownEntry { public int id; public float seconds; }
    [Serializable] private class CooldownEvent { public string uid; public int[] skills; }
    [Serializable] private class CooldownIndex { public CooldownEntry[] skills; public CooldownEvent[] events; }
    [Serializable] private class SharedTags { public List<Taco.Gameplay.GameplayTagInfo> definitions; public TagTemplate[] units; }
    [Serializable] private class Stage { public string id, kind, formula, conditionChance; }
    [Serializable] private class AreaPointSample
    {
        public int centerMode, facingMode, shape, distribution;
        public bool onlyFirstRuleTarget, projectToGround, cancelRemainingOnInterrupt;
        public float yawOffsetDegrees, outerRadius, innerRadius, ellipseRadiusX, ellipseRadiusZ, innerRatio, sectorAngle, rectWidth, rectLength;
        public float minPointSpacing, jitterRatio, pointInterval;
        public Vector3 localOffset;
        public string pointCountFormula;
    }
    [Serializable] private class Node
    {
        public string id, op, key, motion, motionAsset, fx, trail, impact, bone, targetBone;
        public Port[] inputs, outputs;
        public TargetQuery aimRule;
        public AimGate[] aimGates;
        public AreaPointSample areaSample;
        public int samplePointFilterMode, sampledPointUsage;
        public string samplePointIndicesSpec;
        public Vector3 sampledPointSpawnOffset;
        public bool triggerOnPointArrival;
        public int type, count, segment, mask, recipients;
        public float at, interval, duration, value, share, speed, acceleration, open, window, trailSeconds, impactScale;
        public float[] shares;
        public bool follow, followRotation, onTarget, triggerHit;
        public float hitDelay, flightSeconds, trackingTimeout;
        public bool followTarget, inheritSocketRoll, syncVisualRoll;
        public int trajectory, progressMode, halfWaves, castTargetIndex, offsetSpace, pathFacing, projectileHitNumber, selectedListIndex;
        public float trajectoryRoll, effectScale;
        public SoftKitty.Action.RosterShortfall rosterShortfall;
        public Vector3 amplitude, visualRotation;
        public List<ProjectilePathPoint> pathPoints;
        public Vector3 from, to, size, offset;
        public int[] ints;
        public float[] floats;
        public string[] strings, tags;
        public int hitTagMode, hitRelation;
        public UnitTagQuery[] hitTagConditions;
        public bool[] flags;
        public Stage[] stages;
        public List<SkillLevelTable.Row> levels;
        public int buffAddLayers;
        public string buffAddLayersVar;
        public StatusVarOverride[] buffOverrides;
        public bool buffByTag;
        public string buffTag;
    }
    [Serializable] private class StatusVarDef { public string uid; public int type; public float defaultValue; }
    [Serializable] private class StatusVarOverride { public string uid; public float value; public string source; }
    [Serializable] private class StatusModifier { public string attribute; public int op; public float value; public bool readVariable; public string variableUid; }
    [Serializable] private class Status
    {
        public int id, maxLayer, stackingMode; public string key, graph, vfx, durationVar; public float duration, interval, vulnPercent;
        public bool movementSpeed, layered, extendDuration, disableRefresh, dispellable, interruptOnEnter;
        public float speedPerLayer;
        public string[] tags;
        public List<DynamicFloat> variables;
        public List<StatusVarDef> declaredVars;
        public List<StatusModifier> modifiers;
    }

    [MenuItem("Tools/技能工作台/导出选中技能的 H5 本地战斗包")]
    public static void Selected() => Export(Selection.activeObject as OriginalSkillGraph);

    // Batch entry for the first migrated asset. All compilation below uses its graph.
    public static void ExportPierce() => Export(GameSkillPaths.Current?.exportSkill);

    [MenuItem("Tools/技能工作台/导出当前游戏 H5 本地战斗包")]
    public static void ExportLibrary()
    {
        foreach (var guid in GameSkillPaths.FindSkills("t:OriginalSkillGraph"))
            Export(AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid)));
    }

    public static void ExportMissingFromCommandLine()
    {
        HashSet<int> filter = null;
        foreach (var arg in Environment.GetCommandLineArgs())
        {
            if (arg.StartsWith("-exportIds=", StringComparison.OrdinalIgnoreCase))
            {
                filter = new HashSet<int>();
                foreach (var part in arg.Substring("-exportIds=".Length).Split(',', ';'))
                    if (int.TryParse(part.Trim(), out int id) && id > 0) filter.Add(id);
            }
        }
        var outDir = !string.IsNullOrWhiteSpace(GameSkillPaths.Current?.battleOutput)
            ? Path.Combine(Path.GetDirectoryName(Application.dataPath), GameSkillPaths.Current.battleOutput, "skills")
            : null;
        int ok = 0, fail = 0;
        var exported = new List<OriginalSkillGraph>();
        foreach (var guid in GameSkillPaths.FindSkills("t:OriginalSkillGraph"))
        {
            var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid));
            if (!graph || graph.sourceId <= 0) continue;
            if (filter != null && !filter.Contains(graph.sourceId)) continue;
            if (filter == null && outDir != null && File.Exists(Path.Combine(outDir, graph.sourceId + ".js"))) continue;
            try
            {
                Export(graph);
                exported.Add(graph);
                ok++;
                Debug.Log($"[ExportMissing] OK {graph.sourceId} {graph.name}");
            }
            catch (Exception ex)
            {
                fail++;
                Debug.LogWarning($"[ExportMissing] SKIP {graph.sourceId} {graph.name}: {ex.Message}");
            }
        }
        if (exported.Count > 0)
            LocalBattleEffectExport.Export(exported);
        Debug.Log($"[ExportMissing] DONE ok={ok} fail={fail}");
    }

    private static string Key(UnityEngine.Object o) => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o));
    private static Port[] Ports(List<PortSetting> ports, HashSet<string> skipped) => ports.Select(p => new Port {
        type = p.Type, links = p.uid.Select(link => link.Split('#')[0]).Where(id => !skipped.Contains(id)).ToArray()
    }).ToArray();

    private static Node Add(Graph g, NodeBase n, string op)
    {
        var node = new Node { id = n.Uid, op = op, inputs = Ports(n.inputPort, g.skipped), outputs = Ports(n.outputPort, g.skipped) };
        g.nodes.Add(node);
        return node;
    }

    public static string CompileToJson(OriginalSkillGraph source) => JsonUtility.ToJson(BuildPackage(source));

    private static Package BuildPackage(OriginalSkillGraph source)
    {
        if (!source || source.sourceId <= 0) throw new InvalidDataException("请选择有原作 ID 的技能图。");
        var pkg = new Package { id = source.sourceId, targetLimit = Mathf.Max(1, source.castTargetLimit), name = source.name, entry = Key(source), opponent = source.previewAsOpponent,
            castWithoutTarget = source.castWithoutTarget,
            enemyModel = SkillPrefabField.NameOf(source.previewEnemyBinding), randomId = source.CombatRandomId, levels = source.skillLevelTable ? source.skillLevelTable.rows : null,
            declaredVars = source.dynamicVariables != null && source.dynamicVariables.Count > 0
                ? source.dynamicVariables.Where(d => d != null && !string.IsNullOrWhiteSpace(d.uid))
                    .Select(d => new StatusVarDef { uid = d.uid, type = (int)d.type, defaultValue = d.defaultValue }).ToList()
                : null };
        if (source.CastSelection is SkillTargetSelection castRule)
            pkg.castRule = ExportQuery(castRule, source.CastTargetLimit,
                (source.useLocalCastRule || source.primaryTargetRule) && castRule.unlimitedTargets);
        Compile(pkg, source);
        return pkg;
    }

    public static void Export(OriginalSkillGraph source)
    {
        if (string.IsNullOrWhiteSpace(GameSkillPaths.Current?.battleOutput)) throw new InvalidDataException("请在总配置中选择战斗包输出目录。");
        var pkg = BuildPackage(source);
        var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), GameSkillPaths.Current.battleOutput, "skills");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, pkg.id + ".js");
        string data = "window.localBattlePackages ??= {};\nwindow.localBattlePackages[" + pkg.id +
            "] = " + JsonUtility.ToJson(pkg) + ";\n";
        WritePackage(path, data);
        WriteSharedIndex(folder);
        OriginalSkillEditorExport.Export();
        Debug.Log("已导出 H5 本地战斗包 " + path);
    }

    internal static void WriteSharedIndex(string folder)
    {
        var ids = Directory.GetFiles(folder, "*.js").Select(Path.GetFileNameWithoutExtension)
            .Select(name => int.TryParse(name, out var id) ? id : 0).Where(id => id > 0).OrderBy(id => id);
        var catalog = Taco.Gameplay.GameplayTagData.Shared;
        var models = GameSkillPaths.Find("t:SkillLibraryCharacter", GameSkillPaths.Current?.roleFolder)
            .Select(guid => AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(role => role && role.enemyPreviewModelBinding != null && role.enemyPreviewModelBinding.HasValue && !string.IsNullOrEmpty(role.entityUid))
            .ToLookup(role => role.entityUid, role => SkillPrefabField.NameOf(role.enemyPreviewModelBinding));
        var tags = new SharedTags {
            definitions = catalog ? catalog.Definitions.ToList() : new List<Taco.Gameplay.GameplayTagInfo>(),
            units = GameManager.EntityManagerData.EntityData.EntityList.Select(e => new TagTemplate {
                uid = e.uid, tags = e.Tags.ToArray(), models = models[e.uid].Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                attributes = e.Attributes.Where(a => a.setting != null && !a.setting.stringValue)
                    .Select(a => new DynamicFloat(a.uid) { value = a.GetFloat(e.AttributesUpgradeLevel) }).ToArray()
            }).ToArray()
        };
        var actors = new ActorIndex {
            opponents = GameSkillPaths.Current.actorBakes.Where(r => r.opponent && r.model)
                .Select(r => new ActorFile { model = r.model.name, file = r.file, binding = r.binding }).ToArray()
        };
        var catalogCd = GameSkillPaths.Current.cooldownCatalog;
        int SkillId(SkillCooldownCatalog.Skill skill) => skill.graph is OriginalSkillGraph original ? original.sourceId : skill.sourceId;
        var cooldowns = new CooldownIndex {
            skills = catalogCd ? catalogCd.skills.Where(s => s != null).Select(s => new CooldownEntry { id = SkillId(s), seconds = s.baseSeconds }).ToArray() : Array.Empty<CooldownEntry>(),
            events = catalogCd ? catalogCd.eventRules.Where(r => r != null).Select(r => new CooldownEvent {
                uid = r.eventUid, skills = catalogCd.skills.Where(s => SkillCooldownCatalog.Matches(s, r)).Select(SkillId).ToArray()
            }).ToArray() : Array.Empty<CooldownEvent>()
        };
        WritePackage(Path.Combine(folder, "index.js"), "window.localBattleSkillIds = [" + string.Join(",", ids) +
            "];\nwindow.localBattleTagLibrary = " + JsonUtility.ToJson(tags) + ";\nwindow.localBattleActors = " + JsonUtility.ToJson(actors) +
            ";\nwindow.localBattleCooldowns = " + JsonUtility.ToJson(cooldowns) + ";\n");
    }

    private static void WritePackage(string path, string data)
    {
        var utf8 = new UTF8Encoding(false);
        if (File.Exists(path))
        {
            if (File.ReadAllText(path, utf8) == data) return;
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
        var temp = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
        try {
            File.WriteAllText(temp, data, utf8);
            if (File.Exists(path))
            {
                try { File.Replace(temp, path, null); }
                catch (IOException) { File.Copy(temp, path, true); }
            }
            else File.Move(temp, path);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string ExportRule(TargetRule rule)
    {
        if (rule is TargetUnitTag || rule is TargetAlive || rule is TargetUnhit || rule is TargetUnhitDuringCast || rule is TargetInRadius ||
            rule is TargetInSector || rule is TargetLowHealth || rule is TargetListOrder || rule is TargetNearest || rule is TargetLeastHealth ||
            rule is TargetLeastHealthPercent || rule is TargetAttributePriority) return rule.GetType().Name;
        throw new InvalidDataException("H5 尚未实现选目标规则：" + (rule?.Label ?? "缺失规则"));
    }

    private static Criterion ExportFilter(TargetFilter rule) => new Criterion {
        kind = ExportRule(rule), tag = rule is TargetUnitTag tag ? tag.query : default,
        threshold = rule is TargetInRadius radius ? radius.radius : rule is TargetInSector sector ? sector.radius : rule is TargetLowHealth hp ? hp.percent : 0,
        yawOffset = rule is TargetInSector facing ? facing.yawOffset : 0,
        angle = rule is TargetInSector arc ? arc.angle : 0
    };

    private static PriorityEntry ExportPriority(TargetPriority rule) => new PriorityEntry {
        kind = ExportRule(rule),
        descending = rule != null && rule.SupportsDirection && rule.descending,
        attributeUid = rule is TargetAttributePriority attr ? attr.attributeUid ?? "" : ""
    };

    private static TargetQuery ExportQuery(SkillTargetSelection rules, int limit, bool unlimited = false) => new TargetQuery {
        sceneEnemies = rules.EffectivePool == SkillTargetSelection.CandidatePool.SceneEnemies,
        candidatePool = (int)rules.EffectivePool,
        maxTargets = limit,
        unlimitedTargets = unlimited || rules.unlimitedTargets,
        centerReference = (int)rules.centerReference,
        excludeCenterTarget = rules.excludeCenterTarget,
        centerMaxDistance = rules.centerMaxDistance,
        executionMode = (int)rules.executionMode,
        filters = rules.filters.Select(ExportFilter).ToArray(),
        priorities = rules.priorities.Select(ExportRule).ToArray(),
        priorityEntries = rules.priorities.Select(ExportPriority).ToArray()
    };

    private static string Compile(Package pkg, GraphObject asset)
    {
        if (asset is PassiveSkillGraph) throw new InvalidDataException(asset.name + " 是被动技能，无法作为 H5 主动技能导出。");
        if (asset is SkillFormula formulaAsset)
        {
            try { formulaAsset.ValidateWhitelist(); }
            catch (InvalidOperationException ex) { throw new InvalidDataException(asset.name + " · " + ex.Message, ex); }
        }
        if (asset && !(asset is OriginalSkillGraph) && asset.skillLevelTable)
            throw new InvalidDataException(asset.name + " 绑定了 H5 战斗包尚未支持的技能公共等级表。");
        if (asset && asset.RootSet.Actions.Any(a => a.ClassName == "BoneHitbox" ||
            ((SkillProjectile.IsLaunch(a) || SkillProjectile.IsImpactLaunch(a)) && SkillProjectile.DirectionalFor(a))))
            throw new InvalidDataException(asset.name + " 使用了 H5 战斗包尚未支持的定向投射物或骨骼命中盒。");
        string key = Key(asset);
        if (pkg.graphs.Any(item => item.key == key)) return key;
        var root = asset.RootSet;
        var graph = new Graph { key = key, root = root.Uid, output = (asset as SkillFormula)?.outputUid };
        graph.skipped = new HashSet<string>(root.Actions.Where(a => a.ClassName == "TriggerHitReaction" || a.ClassName == "PlaySound").Select(a => a.Uid));
        bool pruned;
        do
        {
            pruned = false;
            bool AllOutputsSkipped(NodeBase node) =>
                node.outputPort != null && node.outputPort.Any(p => p.uid.Count > 0) &&
                node.outputPort.All(p => p.uid.All(link => graph.skipped.Contains(link.Split('#')[0])));
            foreach (var b in root.Branchs) if (!graph.skipped.Contains(b.Uid) && AllOutputsSkipped(b)) { graph.skipped.Add(b.Uid); pruned = true; }
            foreach (var gNode in root.ConditionGroups) if (!graph.skipped.Contains(gNode.Uid) && AllOutputsSkipped(gNode)) { graph.skipped.Add(gNode.Uid); pruned = true; }
            foreach (var h in root.Handlers) if (!graph.skipped.Contains(h.Uid) && AllOutputsSkipped(h)) { graph.skipped.Add(h.Uid); pruned = true; }
            foreach (var v in root.Variables) if (!graph.skipped.Contains(v.Uid) && AllOutputsSkipped(v)) { graph.skipped.Add(v.Uid); pruned = true; }
            foreach (var mNode in root.Maths) if (!graph.skipped.Contains(mNode.Uid) && AllOutputsSkipped(mNode)) { graph.skipped.Add(mNode.Uid); pruned = true; }
            foreach (var eNode in root.Entities) if (!graph.skipped.Contains(eNode.Uid) && AllOutputsSkipped(eNode)) { graph.skipped.Add(eNode.Uid); pruned = true; }
        } while (pruned);
        pkg.graphs.Add(graph);
        Add(graph, root, "Root");
        foreach (var x in root.Entities)
        {
            if (graph.skipped.Contains(x.Uid)) continue;
            var node = Add(graph, x, "Entity");
            node.type = (int)x.Type;
            if (x.Type == EntityType.Specified) node.key = x.EntityUid;
            if (x.Type == EntityType.SelectedTarget && x.selectedListIndex > 0)
            {
                node.selectedListIndex = x.selectedListIndex;
                node.rosterShortfall = x.selectedListShortfall;
            }
        }
        foreach (var x in root.Variables) {
            if (graph.skipped.Contains(x.Uid)) continue;
            if (x.Type == VariableType.Attribute) AttributeObject.RequireDefinition(x.AttributeKey, asset.name + " · " + x.Uid);
            var n = Add(graph, x, "Variable"); n.type = (int)x.Type; n.value = x.Constant;
            n.key = x.Type == VariableType.Attribute ? x.AttributeKey : x.VariableUid;
            if (x.Type == VariableType.Random) n.duration = x.Max;
            if (x.Type == VariableType.BuffState) throw new InvalidDataException("当前 H5 战斗包尚未支持状态数值 " + x.Uid + " · " + x.BuffStateLabel);
        }
        foreach (var x in root.Maths) if (!graph.skipped.Contains(x.Uid)) Add(graph, x, "Math").key = x.Type.ToString();
        foreach (var x in root.Triggers) Add(graph, x, "Trigger");
        foreach (var x in root.Handlers) {
            if (graph.skipped.Contains(x.Uid)) continue;
            if (x.ClassName == "OverTimeEffect" && x.IntValues.ElementAtOrDefault(3) != 0)
                throw new InvalidDataException("当前 H5 战斗包尚未支持按状态标签判断条件 " + x.Uid);
            if (x.ClassName == "OverTimeEffect" && x.IntValues.ElementAtOrDefault(4) != 0)
                throw new InvalidDataException("当前 H5 战斗包尚未支持按状态种数判断条件 " + x.Uid);
            if (x.ClassName != "AngleDifference" && x.ClassName != "EntityExist" && x.ClassName != "CheckUnitTag" &&
                x.ClassName != "Tag" && x.ClassName != "TagCompare" && x.ClassName != "OverTimeEffect" &&
                x.ClassName != "VariableCompare" && x.ClassName != "VariableRange") throw new InvalidDataException("未支持条件 " + x.ClassName);
            var n = Add(graph, x, x.ClassName == "OverTimeEffect" ? "StatusCondition" : x.ClassName); n.ints = x.IntValues.ToArray(); n.flags = x.BoolValues.ToArray(); n.strings = x.StringValues.ToArray();
        }
        foreach (var group in root.ConditionGroups) if (!graph.skipped.Contains(group.Uid)) Add(graph, group, "ConditionGroup").key = group.Type.ToString();
        foreach (var branch in root.Branchs) if (!graph.skipped.Contains(branch.Uid)) Add(graph, branch, "Branch").key = branch.Type.ToString();
        foreach (var x in root.Actions) {
            if (x.ClassName == "TriggerHitReaction" || x.ClassName == "PlaySound") continue;
            if (SkillAttributeEdits.UsesAttributeField(x))
                AttributeObject.RequireDefinition(x.StringValues.FirstOrDefault(), asset.name + " · " + x.Uid);
            if ((SkillProjectile.IsLaunch(x) || SkillProjectile.IsImpactLaunch(x)) && SkillProjectile.PiercesFor(x))
                throw new InvalidDataException(x.Uid + " 配置了投射物穿透，当前 H5 战斗包尚未支持。");
            var n = Add(graph, x, SkillProjectile.IsLaunch(x) ? "Projectile" : x.ClassName);
            n.at = x.WaitTime; n.type = (int)x.Type; n.count = x.Count; n.interval = x.Interval; n.duration = x.KeepTime;
            n.projectileHitNumber = x.projectileHitNumber;
            n.samplePointFilterMode = (int)x.samplePointFilterMode;
            n.samplePointIndicesSpec = x.samplePointIndicesSpec ?? "";
            n.sampledPointUsage = (int)x.sampledPointUsage;
            n.sampledPointSpawnOffset = x.sampledPointSpawnOffset;
            n.triggerOnPointArrival = x.triggerOnPointArrival;
            n.ints = x.IntValues.ToArray(); n.strings = x.StringValues.ToArray();
            if (x.ClassName == "OverTimeEffect")
            {
                n.buffAddLayers = Mathf.Max(1, x.buffAddLayers);
                n.buffAddLayersVar = x.buffAddLayersVariableUid ?? "";
                n.buffByTag = x.buffByTag;
                n.buffTag = x.buffTag ?? "";
                if (x.buffVariableOverrides != null && x.buffVariableOverrides.Count > 0)
                {
                    n.buffOverrides = x.buffVariableOverrides
                        .Where(item => item != null && item.enabled && !string.IsNullOrWhiteSpace(item.uid))
                        .Select(item => new StatusVarOverride
                        {
                            uid = item.uid,
                            value = item.value,
                            source = item.sourceVariableUid ?? ""
                        })
                        .ToArray();
                }
            }
            if (n.op is "SelectTarget" or "CountTargets" || SkillPresentationTargets.UsesRule(x)) {
                var rules = x.EffectiveSelection ?? throw new InvalidDataException(x.Uid + " 缺少选目标规则。");
                var query = ExportQuery(rules, rules.Limit, rules.unlimitedTargets);
                query.node = x.Uid;
                graph.selections.Add(query);
            }
            switch (n.op) {
                case "Animation":
                case "OriginalSkillVisual" when n.ints.FirstOrDefault() == 0:
                    n.op = "Animation";
                    var m = SkillMotion.For(x, asset as OriginalSkillGraph);
                    var resolvedClip = SkillAnimationClipField.Resolve(m);
                    if (resolvedClip) n.motionAsset = LocalBattleActorExport.MotionAsset(resolvedClip, asset as OriginalSkillGraph);
                    n.motion = m.source == SkillMotion.Source.AnimationClip ? (resolvedClip ? resolvedClip.name : SkillAnimationClipField.NameOf(m)) : m.state;
                    break;
                case "OriginalSkillVisual":
                    if (SkillWorkbench.IsSourceTime(x)) { n.op = "Reference"; break; }
                    var cue = OriginalSkillVisualAction.EffectFor(x, asset as OriginalSkillGraph);
                    if (SkillPrefabField.Resolve(cue?.prefabBinding) == null) throw new InvalidDataException("未支持的表现节点 " + x.Uid);
                    n.op = "Effect"; n.fx = LocalBattleEffectExport.EffectKey(asset as OriginalSkillGraph, x, cue); n.bone = cue.bone; n.follow = cue.followBone;
                    n.onTarget = cue.onTarget; n.value = cue.duration; n.followRotation = cue.followRotation;
                    n.offset = cue.offset; n.visualRotation = cue.rotation; n.effectScale = cue.EffectiveScale;
                    n.triggerHit = cue.triggerHit; n.hitDelay = cue.hitDelay; n.size = cue.EffectiveHitBoxSize;
                    break;
                case "Projectile":
                    var sourceShot = SkillProjectile.For(x, asset);
                    if (sourceShot == null)
                        throw new InvalidDataException(x.Uid + " 缺少投射物配置。");
                    var shot = sourceShot.WithOverrides(x);
                    if (x.useAimRule)
                    {
                        if (!x.aimRule || x.aimRule.settings == null)
                            throw new InvalidDataException(x.Uid + " 已设为按规则选目标，请先绑定选目标规则 Asset。");
                        n.aimRule = ExportQuery(x.aimRule.settings, x.aimRule.settings.Limit);
                    }
                    if (x.aimConditions?.Count > 0)
                        n.aimGates = x.aimConditions.Select(gate => gate.useAsset
                            ? new AimGate { rule = gate.asset ? ExportQuery(gate.asset.settings, gate.asset.settings.Limit) : null }
                            : new AimGate { filter = ExportFilter(gate.Filter()) }).ToArray();
                    n.followTarget = shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget;
                    n.trackingTimeout = shot.trackingTimeout;
                    if (n.followTarget && ((shot.trajectory != SkillProjectile.TrajectoryType.Straight && !shot.UsesLaunchDisplacement) || shot.progressMode != SkillProjectile.ProgressMode.Speed || shot.speed <= 0))
                        throw new InvalidDataException(x.Uid + " 的 H5 追踪投射物尚未支持该轨迹或推进方式。");
                    n.trajectory = (int)shot.trajectory; n.progressMode = (int)shot.progressMode;
                    n.offsetSpace = (int)shot.launchOffsetSpace; n.pathFacing = (int)shot.pathFacing;
                    n.inheritSocketRoll = shot.inheritSocketRoll; n.syncVisualRoll = shot.syncVisualWithTrajectoryRoll;
                    n.trajectoryRoll = shot.trajectoryRoll; n.visualRotation = shot.visualRotation; n.effectScale = shot.EffectiveProjectileScale;
                    n.flightSeconds = shot.flightSeconds; n.castTargetIndex = x.castTargetIndex;
                    if (x.castTargetIndex > 1) n.rosterShortfall = x.rosterShortfall;
                    n.amplitude = shot.RotateCurveOffset(shot.sineAmplitude); n.halfWaves = shot.sineHalfWaves; n.pathPoints = shot.EffectivePathPoints().ToList();
                    n.bone = shot.launchBone; n.targetBone = shot.targetBone;
                    n.fx = SkillPrefabField.NameOf(shot.prefabBinding); n.trail = SkillPrefabField.NameOf(shot.trailBinding);
                    n.impact = SkillPrefabField.NameOf(shot.impactBinding); n.impactScale = shot.impactScale; n.trailSeconds = shot.trailSeconds;
                    n.speed = shot.speed; n.acceleration = shot.acceleration; n.from = shot.EffectiveLocalLaunchOffset; n.to = shot.impactOffset;
                    n.size = shot.EffectiveHitBoxSize; n.offset = shot.EffectiveHitBoxOffset; n.open = shot.hitBoxStart; n.window = shot.hitBoxSeconds;
                    n.mask = shot.hitLayers.value; n.recipients = (int)shot.hitRecipients; n.tags = shot.hitTags.ToArray();
                    n.hitTagMode = (int)shot.hitTagMode; n.hitRelation = (int)shot.hitRelation; n.hitTagConditions = shot.hitTagConditions?.ToArray();
                    break;
                case "FormulaImpact":
                    var calc = x.calculation;
                    calc.ValidateFlow();
                    if (calc.EffectiveMode != SkillCalculation.Mode.SharedFlow || x.IntValues[0] != 0 ||
                        x.FloatValues.Any(f => f != 0) || x.BoolValues.Any(b => b))
                        throw new InvalidDataException("该命中结算含未支持的选项 " + x.Uid);
                    int segments = FormulaImpactAction.SegmentCount(x);
                    calc.ValidateShares(segments);
                    if (segments > 1) n.shares = calc.segmentPercent.ToArray();
                    n.segment = calc.independentSegment ? calc.logicIndex : 1;
                    n.share = calc.segmentPercent[0]; n.levels = calc.levels ? calc.levels.rows : null;
                    n.stages = calc.GetStageEntries().Where(s => calc.IsStageEnabled(s.id)).Select(s => {
                        if (s.kind == SkillDamageFlow.Kind.ReportedResult)
                            throw new InvalidDataException("未支持的伤害环节 " + s.label);
                        return new Stage { id = s.id, kind = s.kind.ToString(), formula = s.formula ? Compile(pkg, s.formula) : "",
                            conditionChance = s.conditionChance ? Compile(pkg, s.conditionChance) : "" };
                    }).ToArray();
                    break;
                case "OverTimeEffect":
                    var db = GameManager.OverTimeEffectData;
                    int oteOp = n.ints.FirstOrDefault();
                    if (x.buffByTag && oteOp != 0)
                        break;
                    var variable = root.Variables.Single(v => v.Uid == n.inputs[2].links.Single() && v.Type == VariableType.Constant);
                    int id = Mathf.FloorToInt(variable.Constant);
                    if (id < 0) break;
                    string uid = db.IdManager.idToKey.Single(k => k.id == id).key;
                    var effect = db.overTimeEffects.Single(e => e.uid == uid);
                    if (effect.permanent)
                        throw new InvalidDataException("未支持常驻状态配置 " + uid);
                    if (pkg.statuses.Any(s => s.id == id)) break;
                    var statusGraph = (GraphObject)effect.DesignGraph;
                    var factor = statusGraph?.RootSet?.Variables?.FirstOrDefault(v =>
                        v.Type == VariableType.DynamicVariable && v.VariableUid == "每层移速倍率");
                    var vfxField = effect.FindCustomField("vfx");
                    var vfxPrefab = vfxField != null
                        ? (SkillPrefabField.Resolve(new SkillPrefabBinding { path = vfxField.loadPath, guid = vfxField.assetGuid }) ?? vfxField.value as GameObject)
                        : null;
                    var statusModifiers = effect.attributeModifiers != null && effect.attributeModifiers.Count > 0
                        ? effect.attributeModifiers.Select(m => new StatusModifier {
                            attribute = m.attributeUid,
                            op = (int)m.operation,
                            value = m.readVariable
                                ? (effect.DynamicVariables?.Find(v => v.uid == m.variableUid)?.value
                                    ?? effect.DeclaredVariables?.Find(v => v != null && v.uid == m.variableUid)?.defaultValue
                                    ?? m.constantValue)
                                : m.constantValue,
                            readVariable = m.readVariable,
                            variableUid = m.variableUid ?? ""
                        }).ToList()
                        : null;
                    var statusDeclared = effect.DeclaredVariables != null && effect.DeclaredVariables.Count > 0
                        ? effect.DeclaredVariables.Where(d => d != null && !string.IsNullOrWhiteSpace(d.uid))
                            .Select(d => new StatusVarDef { uid = d.uid, type = (int)d.type, defaultValue = d.defaultValue }).ToList()
                        : null;
                    var statusTags = (effect.tags ?? new List<string>()).Append(effect.category)
                        .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct().ToArray();
                    float vulnPercent = effect.DynamicVariables?.Find(v => v.uid == "vulnPercent")?.value ?? 0f;
                    pkg.statuses.Add(new Status { id = id, key = uid, duration = effect.duration, durationVar = effect.durationVariableUid ?? "",
                        interval = db.OverTimeEffectInterval,
                        movementSpeed = factor != null,
                        speedPerLayer = factor == null ? 0 : effect.DynamicVariables.Find(v => v.uid == factor.VariableUid)?.value ?? factor.Constant,
                        layered = effect.layered, stackingMode = (int)effect.stackingMode, maxLayer = effect.maxLayer, extendDuration = effect.canBeExtended,
                        disableRefresh = !effect.canBeRefreshed, dispellable = effect.canBeDispelled, interruptOnEnter = effect.interruptCastOnEnter,
                        tags = statusTags,
                        graph = statusGraph ? Compile(pkg, statusGraph) : "",
                        vfx = vfxPrefab ? vfxPrefab.name : "",
                        vulnPercent = vulnPercent,
                        modifiers = statusModifiers,
                        variables = effect.DynamicVariables,
                        declaredVars = statusDeclared });
                    break;
                case "AreaWarning":
                    n.fx = SkillPrefabField.NameOf(AreaWarningAction.EffectiveBinding(x));
                    n.floats = x.FloatValues.ToArray();
                    n.flags = x.BoolValues.ToArray();
                    n.duration = AreaWarningAction.DurationFor(x);
                    break;
                case "SkillVital":
                    n.value = x.FloatValues.Count > 0 ? x.FloatValues[0] : 0f;
                    break;
                case "TempAttributeChange":
                    if (!Enum.IsDefined(typeof(BasicMathFunction), n.ints[0]))
                        throw new InvalidDataException(asset.name + " 尚未支持该临时属性动作 " + x.Uid);
                    n.value = x.FloatValues[0];
                    break;
                case "Flash":
                    n.value = x.FloatValues.Count > 0 ? x.FloatValues[0] : 0f;
                    break;
                case "Event": n.flags = x.BoolValues.ToArray(); break;
                case "SampleAreaPoints":
                    var aps = x.areaPointSample ?? new AreaPointSampleSettings();
                    n.areaSample = new AreaPointSample
                    {
                        centerMode = (int)aps.centerMode,
                        onlyFirstRuleTarget = aps.onlyFirstRuleTarget,
                        facingMode = (int)aps.facingMode,
                        yawOffsetDegrees = aps.yawOffsetDegrees,
                        localOffset = aps.localOffset,
                        shape = (int)aps.shape,
                        outerRadius = aps.outerRadius,
                        innerRadius = aps.innerRadius,
                        ellipseRadiusX = aps.ellipseRadiusX,
                        ellipseRadiusZ = aps.ellipseRadiusZ,
                        innerRatio = aps.innerRatio,
                        sectorAngle = aps.sectorAngle,
                        rectWidth = aps.rectWidth,
                        rectLength = aps.rectLength,
                        distribution = (int)aps.distribution,
                        pointCountFormula = aps.pointCountFormula ? Compile(pkg, aps.pointCountFormula) : "",
                        minPointSpacing = aps.minPointSpacing,
                        jitterRatio = aps.jitterRatio,
                        projectToGround = aps.projectToGround,
                        pointInterval = aps.pointInterval,
                        cancelRemainingOnInterrupt = aps.cancelRemainingOnInterrupt
                    };
                    break;
                case "SelectTarget": case "CountTargets": case "SetUnitTag": case "RedirectProjectile": case "AttributeChange": break;
                default: throw new InvalidDataException(asset.name + " 包含未实现的节点 " + n.op + " " + x.Uid);
            }
        }
        return key;
    }
}
