using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private string socketError, socketSelection;
        private int socketPreviewIndex;
        private Action stampNode;
        private string cachedStamp, stampError;
        private double recheckStamp;
        private Action referenceNode;
        private string referenceStamp;
        private SkillSocketBake.Track[] referenceTracks;

        private static GameObject BakeRig(GraphObject skill, Action node)
        {
            var customRig = SkillPrefabField.Resolve(node.socketBake?.referenceRigBinding);
            if (customRig) return customRig;
            bool enemy = skill.previewAsOpponent;
            if (MotionEntity(skill, node) == EntityType.Target) enemy = !enemy;
            var role = skill.libraryCharacter;
            if (role && (role.camp == SkillLibraryCharacter.Camp.Enemy) == enemy)
            {
                var roleModel = SkillPrefabField.Resolve(role.enemyPreviewModelBinding);
                if (roleModel) return roleModel;
            }
            return enemy ? SkillPrefabField.Resolve((skill as OriginalSkillGraph)?.previewEnemyBinding)
                : GameSkillPaths.Current?.previewHero;
        }

        private static bool IsBox(Action n) => n.ClassName == "BoneHitbox";
        private static string BakeBone(Action n)
        {
            if (IsBox(n))
            {
                var box = SkillPrefabField.ResolveBoneHitboxCollider(n.boneHitbox, out var boxPrefab);
                if (box && boxPrefab) return SkillBoneHitbox.RelativePath(boxPrefab.transform, box.transform);
                return n.boneHitbox != null && n.boneHitbox.hasBox ? n.boneHitbox.boxRelativePath : null;
            }
            return n.projectileSnap && n.projectileSnap.settings != null ? n.projectileSnap.settings.WithOverrides(n).launchBone ?? "" : null;
        }

        private static bool UsesSocket(Action node) =>
            IsBox(node) || ((SkillProjectile.IsLaunch(node) || SkillProjectile.IsImpactLaunch(node)) && !SkillProjectile.OrbitFor(node));

        private static int BakeRate(Action node) => node.socketBake?.rate > 0 ? node.socketBake.rate : 60;

        // Publish the hash and samples together, only after every track was sampled successfully.
        private static bool RefreshSocket(GraphObject skill, Action node, bool force = false)
        {
            string stamp = SocketStamp(skill, node);
            var bake = node.socketBake;
            if (!force && bake?.enabled == true && bake.tracks?.Length > 0 && bake.sourceHash == stamp)
                return false;
            var tracks = BakeSockets(skill, node);
            bake ??= new SkillSocketBake();
            bake.rate = BakeRate(node);
            bake.enabled = true;
            bake.tracks = tracks;
            bake.sourceHash = stamp;
            node.socketBake = bake;
            return true;
        }

        private static bool LaunchWithoutMotion(GraphObject skill, Action node)
        {
            if (IsBox(node)) return false;
            var actor = MotionEntity(skill, node);
            if (actor == EntityType.Dealer && BakeBone(node) != "") return false;
            return !TimelineRows(skill.RootSet).Any(row => row.start != null && SkillMotion.UsesBinding(row.action) &&
                MotionEntity(skill, row.action) == actor);
        }

        internal static void TryAutoBakeSocket(GraphObject skill, Action node, bool importing = false)
        {
            if (skill is HitReactionGraph or PassiveSkillGraph || !UsesSocket(node) || node.socketBake?.enabled == false) return;
            if (MotionEntity(skill, node) != EntityType.Dealer)
            {
                if (node.socketBake != null && LaunchWithoutMotion(skill, node)) node.socketBake.enabled = false;
                return;
            }
            if (!importing) node.socketBake ??= new SkillSocketBake { enabled = true };
            try { RefreshSocket(skill, node); }
            catch (InvalidOperationException e)
            {
                // A new workbench node can still be waiting for a collider, projectile or motion.
                if (importing) Debug.LogWarning($"{skill.name} · {node.Uid} · {e.Message}", skill);
            }
        }

        private static void RefreshSocketsBeforeSave(GraphObject skill)
        {
            if (skill?.RootSet == null) return;
            bool changed = false;
            foreach (var node in skill.RootSet.Actions.Where(n => n.socketBake?.enabled == true && UsesSocket(n)))
            {
                try { changed |= RefreshSocket(skill, node); }
                catch (InvalidOperationException e)
                {
                    var bake = node.socketBake;
                    // Preserve incomplete authoring settings, but never serialize stale runtime poses.
                    bake.tracks = Array.Empty<SkillSocketBake.Track>();
                    bake.sourceHash = null;
                    if (LaunchWithoutMotion(skill, node)) bake.enabled = false;
                    changed = true;
                    Debug.LogWarning($"{skill.name} · {node.Uid} · {e.Message}", skill);
                }
            }
            if (!changed) return;
            skill.InvalidateCompiledGraph();
            EditorUtility.SetDirty(skill);
        }

        [MenuItem("Tools/技能工作台/一键修复全部技能烘焙问题")]
        public static void FixAllSkillBakeIssues()
        {
            int scanned = 0, healthyNodes = 0, repairedSkills = 0, repairedNodes = 0, unresolvedCount = 0;
            bool cancelled = false;
            int total = 0;
            var unresolvedSamples = new List<string>();
            try
            {
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar("一键修复技能烘焙问题", "正在同步动画与 Prefab 引用…", 0f))
                {
                    cancelled = true;
                }
                else
                {
                    SkillAnimationClipField.SyncAllBindings(saveImmediately: false);
                    SkillPrefabField.SyncAllBindings(saveImmediately: false);
                    var paths = GameSkillPaths.FindSkills("t:GraphObject")
                        .Union(AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets/Resources" }))
                        .Select(AssetDatabase.GUIDToAssetPath)
                        .Where(p => !string.IsNullOrEmpty(p))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(p => p, StringComparer.Ordinal)
                        .ToArray();
                    total = paths.Length;

                    for (int i = 0; i < paths.Length; i++)
                    {
                        string path = paths[i];
                        if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                            "一键修复技能烘焙问题",
                            $"正在检测 ({i + 1}/{paths.Length})：{System.IO.Path.GetFileNameWithoutExtension(path)}",
                            (float)(i + 1) / Mathf.Max(1, paths.Length)))
                        {
                            cancelled = true;
                            break;
                        }

                        var skill = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                        if (skill == null || skill.RootSet == null) continue;
                        scanned++;
                        bool changed = false;

                        if (!SkillPassiveField.IsActiveSkill(skill))
                        {
                            foreach (var node in skill.RootSet.Actions)
                            {
                                if (node?.socketBake == null || !node.socketBake.enabled) continue;
                                node.socketBake.enabled = false;
                                node.socketBake.tracks = Array.Empty<SkillSocketBake.Track>();
                                node.socketBake.sourceHash = null;
                                changed = true;
                                repairedNodes++;
                                Debug.Log($"SKILL_BAKE_FIX CLEAN_NON_ACTIVE {skill.name} · {node.Uid} ({node.ClassName})", skill);
                            }
                            if (changed)
                            {
                                skill.InvalidateCompiledGraph();
                                EditorUtility.SetDirty(skill);
                                repairedSkills++;
                            }
                            continue;
                        }

                        var rows = TimelineRows(skill.RootSet).ToArray();
                        foreach (var node in skill.RootSet.Actions.Where(UsesSocket))
                        {
                            bool connected = rows.Any(r => r.action == node && r.start != null);
                            var bake = node.socketBake;
                            if (bake != null && bake.enabled)
                            {
                                try
                                {
                                    string stamp = SocketStamp(skill, node);
                                    if (bake.tracks != null && bake.tracks.Length > 0 && bake.sourceHash == stamp)
                                    {
                                        healthyNodes++;
                                        continue;
                                    }
                                    RefreshSocket(skill, node, force: true);
                                    changed = true;
                                    repairedNodes++;
                                    Debug.Log($"SKILL_BAKE_FIX REBAKED {skill.name} · {node.Uid} ({node.ClassName}) tracks={node.socketBake.tracks.Length}", skill);
                                }
                                catch (InvalidOperationException e)
                                {
                                    if (!connected || LaunchWithoutMotion(skill, node))
                                    {
                                        bake.enabled = false;
                                        bake.tracks = Array.Empty<SkillSocketBake.Track>();
                                        bake.sourceHash = null;
                                        changed = true;
                                        repairedNodes++;
                                        Debug.Log($"SKILL_BAKE_FIX DISABLED {skill.name} · {node.Uid} ({node.ClassName}) · {e.Message}", skill);
                                    }
                                    else
                                    {
                                        if (bake.tracks?.Length > 0 || !string.IsNullOrEmpty(bake.sourceHash))
                                        {
                                            bake.tracks = Array.Empty<SkillSocketBake.Track>();
                                            bake.sourceHash = null;
                                            changed = true;
                                        }
                                        unresolvedCount++;
                                        string line = $"{skill.name} · {node.Uid}：{e.Message}";
                                        if (unresolvedSamples.Count < 8) unresolvedSamples.Add(line);
                                        Debug.LogWarning($"SKILL_BAKE_FIX UNRESOLVED {line}", skill);
                                    }
                                }
                            }
                            else if (bake == null && connected && MotionEntity(skill, node) == EntityType.Dealer && !LaunchWithoutMotion(skill, node))
                            {
                                try
                                {
                                    RefreshSocket(skill, node, force: true);
                                    changed = true;
                                    repairedNodes++;
                                    Debug.Log($"SKILL_BAKE_FIX BAKED_MISSING {skill.name} · {node.Uid} ({node.ClassName}) tracks={node.socketBake.tracks.Length}", skill);
                                }
                                catch (InvalidOperationException e)
                                {
                                    if (GameSkillPaths.UseAsyncPresentation)
                                    {
                                        unresolvedCount++;
                                        string line = $"{skill.name} · {node.Uid}：{e.Message}";
                                        if (unresolvedSamples.Count < 8) unresolvedSamples.Add(line);
                                        Debug.LogWarning($"SKILL_BAKE_FIX UNRESOLVED {line}", skill);
                                    }
                                }
                            }
                        }

                        if (!changed) continue;
                        skill.InvalidateCompiledGraph();
                        EditorUtility.SetDirty(skill);
                        repairedSkills++;
                    }
                }
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }

            if (repairedSkills > 0) AssetDatabase.SaveAssets();
            string header = cancelled
                ? $"已手动取消（已扫描 {scanned}/{total} 个技能图）：\n"
                : $"已扫描 {scanned} 个技能图：\n";
            string summary = header +
                             $"• 原本正常：{healthyNodes} 个挂点节点（未改动）\n" +
                             $"• 自动修复：{repairedSkills} 个技能 / {repairedNodes} 个节点\n" +
                             $"• 仍需人工检查：{unresolvedCount} 个节点";
            if (unresolvedSamples.Count > 0)
            {
                summary += "\n\n待处理示例（完整列表见 Console）：\n" + string.Join("\n", unresolvedSamples);
                if (unresolvedCount > unresolvedSamples.Count)
                    summary += $"\n……其余 {unresolvedCount - unresolvedSamples.Count} 项详见 Console。";
            }
            Debug.Log($"SKILL_BAKE_FIX cancelled={cancelled} scanned={scanned}/{total} healthyNodes={healthyNodes} repairedSkills={repairedSkills} repairedNodes={repairedNodes} unresolved={unresolvedCount}");
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("一键修复全部技能烘焙问题", summary, "确定");
        }

        [MenuItem("Tools/技能工作台/批量烘焙全部技能挂点")]
        public static void BakeAllProjectSkills()
        {
            int scanned = 0, saved = 0, baked = 0, skipped = 0, failed = 0, total = 0;
            bool cancelled = false;
            var failedSamples = new List<string>();
            try
            {
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar("批量烘焙全部技能挂点", "正在同步动画与 Prefab 引用…", 0f))
                {
                    cancelled = true;
                }
                else
                {
                    SkillAnimationClipField.SyncAllBindings(saveImmediately: false);
                    SkillPrefabField.SyncAllBindings(saveImmediately: false);
                    var paths = GameSkillPaths.FindSkills("t:GraphObject")
                        .Union(AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets/Resources" }))
                        .Select(AssetDatabase.GUIDToAssetPath)
                        .Where(p => !string.IsNullOrEmpty(p))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(p => p, StringComparer.Ordinal)
                        .ToArray();
                    total = paths.Length;

                    for (int i = 0; i < paths.Length; i++)
                    {
                        string path = paths[i];
                        if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                            "批量烘焙全部技能挂点",
                            $"正在烘焙 ({i + 1}/{paths.Length})：{System.IO.Path.GetFileNameWithoutExtension(path)}",
                            (float)(i + 1) / Mathf.Max(1, paths.Length)))
                        {
                            cancelled = true;
                            break;
                        }

                        var skill = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                        if (!SkillPassiveField.IsActiveSkill(skill) || skill.RootSet == null) continue;
                        scanned++;
                        bool changed = false;
                        foreach (var node in skill.RootSet.Actions.Where(UsesSocket))
                        {
                            string bone = BakeBone(node);
                            var actor = MotionEntity(skill, node);
                            string label = $"{skill.name} {node.Uid} {node.ClassName} bone={bone ?? "<unbound>"} actor={actor}";
                            try
                            {
                                RefreshSocket(skill, node, force: true);
                                changed = true;
                                baked++;
                                Debug.Log($"SOCKET_BATCH BAKED {label} tracks={node.socketBake.tracks.Length}", skill);
                            }
                            catch (Exception e)
                            {
                                // A root launch or a contact recipient can fire without its own skill animation.
                                if (e is InvalidOperationException && LaunchWithoutMotion(skill, node))
                                {
                                    if (node.socketBake?.enabled == true) { node.socketBake.enabled = false; changed = true; }
                                    skipped++;
                                    Debug.Log($"SOCKET_BATCH SKIP {label} · 发射对象没有技能动画。{e.Message}", skill);
                                }
                                else
                                {
                                    failed++;
                                    if (failedSamples.Count < 8) failedSamples.Add($"{skill.name} · {node.Uid}：{e.Message}");
                                    Debug.LogError($"SOCKET_BATCH FAIL {label} · {e}", skill);
                                }
                            }
                        }
                        if (!changed) continue;
                        skill.InvalidateCompiledGraph();
                        EditorUtility.SetDirty(skill);
                        saved++;
                        Debug.Log($"SOCKET_BATCH SAVE {path}", skill);
                    }
                }
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }

            if (saved > 0) AssetDatabase.SaveAssets();
            Debug.Log($"SOCKET_BATCH cancelled={cancelled} scanned={scanned}/{total} saved={saved} baked={baked} skipped={skipped} failed={failed}");
            if (!Application.isBatchMode)
            {
                string header = cancelled
                    ? $"已手动取消（已扫描 {scanned}/{total} 个主动技能）：\n"
                    : $"已完成全部技能挂点重新烘焙（共扫描 {scanned} 个主动技能）：\n";
                string summary = header +
                                 $"• 保存技能数：{saved}\n" +
                                 $"• 重烘挂点节点：{baked}\n" +
                                 $"• 无动画跳过：{skipped}\n" +
                                 $"• 失败节点：{failed}";
                if (failedSamples.Count > 0)
                {
                    summary += "\n\n失败示例（完整列表见 Console）：\n" + string.Join("\n", failedSamples);
                    if (failed > failedSamples.Count) summary += $"\n……其余 {failed - failedSamples.Count} 项详见 Console。";
                }
                EditorUtility.DisplayDialog("批量烘焙全部技能挂点", summary, "确定");
            }
            else if (failed != 0)
            {
                throw new InvalidOperationException($"有 {failed} 个挂点烘焙失败，详见 Console。");
            }
        }

        private sealed class BakeSource
        {
            public Action action;
            public AnimationClip clip;
            public string statePath, layer;
            public bool stateClock, motionClock;
            public float speed = 1, offset;
        }

        private static IEnumerable<BakeSource> BakeSources(GraphObject skill, Action node, GameObject rig)
        {
            var rows = TimelineRows(skill.RootSet).ToArray();
            var uses = rows.Where(r => r.action == node).ToArray();
            if (uses.Length == 0 || uses.All(r => r.start == null)) throw new InvalidOperationException("请先连接此动作的执行入口。");
            bool timed = uses.All(r => r.start == skill.RootSet);
            var actor = MotionEntity(skill, node);
            foreach (var a in skill.RootSet.Actions.Where(SkillMotion.UsesBinding))
            {
                if (actor != MotionEntity(skill, a)) continue;
                var entries = rows.Where(r => r.action == a && r.start != null).ToArray();
                if (entries.Length == 0) continue;
                bool fixedTime = timed && entries.All(r => r.start == skill.RootSet) && FormulaImpactAction.SegmentCount(a) == 1;
                int count = ReleaseCount(node);
                float last = node.WaitTime + (count-1) * Mathf.Max(.01f, node.Interval);
                if (fixedTime && last < a.WaitTime) continue;
                var motion = SkillMotion.For(a, skill as OriginalSkillGraph);
                if (motion.source == SkillMotion.Source.AnimationClip)
                {
                    var directClip = motion.clipBinding != null && motion.clipBinding.HasValue
                        ? SkillAnimationClipField.Resolve(motion.clipBinding)
                        : motion.legacyClip ? motion.legacyClip : SkillAnimationClipField.Resolve(motion);
                    if (!directClip) throw new InvalidOperationException(a.Uid + " 缺少动画片段。");
                    yield return new BakeSource { action = a, clip = directClip, motionClock = !fixedTime };
                    continue;
                }
                var runtime = rig.GetComponentInChildren<Animator>(true)?.runtimeAnimatorController;
                var over = runtime as AnimatorOverrideController;
                var ctrl = (over ? over.runtimeAnimatorController : runtime) as AnimatorController;
                int layer = ctrl ? Array.FindIndex(ctrl.layers, l => l.name == motion.layer) : -1;
                if (layer < 0) throw new InvalidOperationException(a.Uid + " 在采样角色上找不到动画层 " + motion.layer);
                var layerData = ctrl.layers[layer];
                var machine = layerData.syncedLayerIndex >= 0 ? ctrl.layers[layerData.syncedLayerIndex].stateMachine : layerData.stateMachine;
                var paths = MotionStates(machine, "").ToDictionary(s => s.state, s => s.path);
                var entry = paths.FirstOrDefault(p => p.Value == motion.state).Key;
                if (!entry) throw new InvalidOperationException("找不到 Animator State " + motion.StatePath);
                if (machine.anyStateTransitions.Any(t => !t.mute) || ctrl.GetBehaviours<StateMachineBehaviour>().Length > 0)
                    throw new InvalidOperationException("此 Controller 含 Any State 或脚本驱动跳转，无法确定完整的挂点采样分支。");
                float horizon = fixedTime ? last - a.WaitTime + (IsBox(node) ? node.boneHitbox.seconds : 0) : float.PositiveInfinity;
                bool Possible(AnimatorState state, AnimatorStateTransition t)
                {
                    if (t.mute) return false;
                    if (state != entry || !t.hasExitTime || state.speedParameterActive || state.timeParameterActive || state.speed <= 0) return true;
                    var motionClip = ctrl.GetStateEffectiveMotion(state,layer) as AnimationClip;
                    if (motionClip && over) motionClip = over[motionClip] ?? motionClip;
                    return !motionClip || (t.exitTime - state.cycleOffset) * motionClip.length / state.speed <= horizon;
                }
                var pending = new Queue<AnimatorState>();
                var seen = new HashSet<AnimatorState>();
                pending.Enqueue(entry);
                bool dynamic = !fixedTime || entry.transitions.Any(t => Possible(entry,t)) || entry.speedParameterActive || entry.timeParameterActive;
                if (fixedTime && node.WaitTime >= a.WaitTime && node.WaitTime-a.WaitTime < motion.transitionSeconds)
                    throw new InvalidOperationException("取样位于 Animator 入场混合区间，挂点受上一动作影响。请使用实时取样或调整混合时间。");
                while (pending.Count > 0)
                {
                    var state = pending.Dequeue();
                    if (!seen.Add(state)) continue;
                    var clip = ctrl.GetStateEffectiveMotion(state, layer) as AnimationClip;
                    if (clip && over) clip = over[clip] ?? clip;
                    if (!clip || state.mirror || state.mirrorParameterActive || state.cycleOffsetParameterActive)
                        throw new InvalidOperationException("状态 " + state.name + " 的混合或镜像姿态目前需要实时采样。");
                    yield return new BakeSource { action = a, clip = clip, statePath = motion.layer + "." + paths[state], layer = motion.layer,
                        motionClock = dynamic, stateClock = dynamic, speed = dynamic ? 1 : state.speed, offset = state.cycleOffset };
                    foreach (var exit in state.transitions.Where(t => Possible(state,t)))
                    {
                        if (!exit.destinationState || !paths.ContainsKey(exit.destinationState))
                            throw new InvalidOperationException("存在出口或跨状态机转场，无法确定完整的采样分支。");
                        if (exit.duration > 0 || exit.offset != 0)
                            throw new InvalidOperationException("取样范围包含混合转场或非零转场偏移。当前分支应使用实时挂点。");
                        pending.Enqueue(exit.destinationState);
                    }
                }
            }
        }

        private static int ReleaseCount(Action n) => SkillProjectile.IsImpactLaunch(n) ? 1 : FormulaImpactAction.SegmentCount(n);

        private static bool IsSocketGeometryOrMotionFile(string assetPath)
        {
            string ext = System.IO.Path.GetExtension(assetPath);
            if (string.IsNullOrEmpty(ext)) return false;
            return ext.Equals(".prefab", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".fbx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".anim", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".controller", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".overridecontroller", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".avatar", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTextYamlAsset(string filePath)
        {
            string ext = System.IO.Path.GetExtension(filePath);
            if (string.IsNullOrEmpty(ext)) return false;
            return ext.Equals(".meta", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".prefab", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".anim", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".controller", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".overridecontroller", StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] ReadNormalizedBytes(string fullPath)
        {
            byte[] raw = System.IO.File.ReadAllBytes(fullPath);
            if (!IsTextYamlAsset(fullPath) || raw.Length == 0) return raw;
            // Normalize CRLF -> LF so Windows and macOS Git checkouts yield identical hashes.
            int crCount = 0;
            for (int i = 0; i < raw.Length - 1; i++)
                if (raw[i] == (byte)'\r' && raw[i + 1] == (byte)'\n') crCount++;
            if (crCount == 0) return raw;
            var normalized = new byte[raw.Length - crCount];
            int dst = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == (byte)'\r' && i + 1 < raw.Length && raw[i + 1] == (byte)'\n') continue;
                normalized[dst++] = raw[i];
            }
            return normalized;
        }

        private static readonly Dictionary<string, (long mainTicks, long metaTicks, string hash)> singleFileHashCache =
            new Dictionary<string, (long, long, string)>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, (double expiresAt, string[] deps)> dependencyPathCache =
            new Dictionary<string, (double, string[])>(StringComparer.OrdinalIgnoreCase);

        private static string SingleFileContentHash(string assetPath)
        {
            string fullPath = System.IO.Path.GetFullPath(assetPath);
            if (!System.IO.File.Exists(fullPath)) return "missing";
            long mainTicks = System.IO.File.GetLastWriteTimeUtc(fullPath).Ticks;
            string metaPath = fullPath + ".meta";
            long metaTicks = System.IO.File.Exists(metaPath) ? System.IO.File.GetLastWriteTimeUtc(metaPath).Ticks : 0L;
            if (singleFileHashCache.TryGetValue(assetPath, out var cached) && cached.mainTicks == mainTicks && cached.metaTicks == metaTicks)
                return cached.hash;

            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] mainBytes = ReadNormalizedBytes(fullPath);
            sha.TransformBlock(mainBytes, 0, mainBytes.Length, null, 0);
            if (metaTicks != 0L)
            {
                byte[] metaBytes = ReadNormalizedBytes(metaPath);
                sha.TransformBlock(metaBytes, 0, metaBytes.Length, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            string hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            singleFileHashCache[assetPath] = (mainTicks, metaTicks, hash);
            return hash;
        }

        private static string[] GetGeometryOrMotionDependencies(string assetPath)
        {
            double now = EditorApplication.timeSinceStartup;
            if (dependencyPathCache.TryGetValue(assetPath, out var cached) && now < cached.expiresAt)
                return cached.deps;
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { assetPath.Replace('\\', '/') };
            foreach (var dep in AssetDatabase.GetDependencies(assetPath, recursive: true))
            {
                if (!string.IsNullOrEmpty(dep) && IsSocketGeometryOrMotionFile(dep))
                    files.Add(dep.Replace('\\', '/'));
            }
            var sorted = files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            dependencyPathCache[assetPath] = (now + 5.0, sorted);
            return sorted;
        }

        private static string FileContentHash(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return "-";
            var files = GetGeometryOrMotionDependencies(assetPath);
            using var sha = System.Security.Cryptography.SHA256.Create();
            foreach (var file in files)
            {
                byte[] entry = System.Text.Encoding.UTF8.GetBytes(file + ":" + SingleFileContentHash(file) + "\n");
                sha.TransformBlock(entry, 0, entry.Length, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
        }

        private static string AssetStamp(UnityEngine.Object asset)
        {
            if (!asset) return "-";
            var path = AssetDatabase.GetAssetPath(asset);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId);
            return guid + ":" + localId + ":" + FileContentHash(path);
        }

        internal static string SocketStamp(GraphObject skill, Action node)
        {
            var rig = BakeRig(skill, node);
            if (!rig) throw new InvalidOperationException("请选择带 Animator 和所用挂点的角色 Prefab。");
            var bone = BakeBone(node);
            if (bone == null) throw new InvalidOperationException("请先选择有效挂点或命中盒。");
            var stamps = new List<string> { "v4", AssetStamp(rig), bone, node.WaitTime.ToString("R", CultureInfo.InvariantCulture),
                ReleaseCount(node).ToString(), node.Interval.ToString("R", CultureInfo.InvariantCulture), BakeRate(node).ToString() };
            if (IsBox(node))
            {
                var boxCol = SkillPrefabField.ResolveBoneHitboxCollider(node.boneHitbox, out _);
                if (node.boneHitbox == null || node.boneHitbox.seconds <= 0 || !boxCol || boxCol.enabled)
                    throw new InvalidOperationException("请使用禁用的 BoxCollider 并填写大于零的命中时长。");
                stamps.Add(AssetStamp(boxCol));
                stamps.Add(node.boneHitbox.seconds.ToString("R", CultureInfo.InvariantCulture));
            }
            var sources = BakeSources(skill, node, rig).ToArray();
            if (sources.Length == 0) throw new InvalidOperationException("此施放者在动作之前没有已连接的技能动画。");
            foreach (var s in sources) stamps.Add(FormattableString.Invariant(
                $"{s.action.Uid}|{s.action.WaitTime:R}|{s.statePath}|{s.motionClock}|{s.speed:R}|{s.offset:R}|{AssetStamp(s.clip)}"));
            return Hash128.Compute(string.Join("\n", stamps)).ToString();
        }

        internal static SkillSocketBake.Track[] BakeSockets(GraphObject skill, Action node, int? comparisonRate = null)
        {
            var rig = BakeRig(skill, node);
            var sources = BakeSources(skill, node, rig).ToArray();
            var scene = EditorSceneManager.NewPreviewScene();
            var playback = default(PlayableGraph);
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(rig, scene);
                var animator = model.GetComponentInChildren<Animator>(true);
                if (!animator) throw new InvalidOperationException("采样角色缺少 Animator。");
                var unit = model.transform;
                Transform anchor;
                BoxCollider box = null;
                if (IsBox(node))
                {
                    var cfg = node.boneHitbox;
                    box = cfg.Resolve(unit);
                    if (!box) throw new InvalidOperationException("采样角色上找不到唯一的已装备命中盒，请选择含武器的角色 Prefab。");
                    anchor = box.transform;
                }
                else
                {
                    string bone = BakeBone(node);
                    var bones = unit.GetComponentsInChildren<Transform>();
                    var matches = bones.Where(t => t.name == bone).ToArray();
                    if (matches.Length == 0 && bone == "weapon_r") matches = bones.Where(t => t.name == "Bip01 R Hand").ToArray();
                    if (matches.Length > 1) throw new InvalidOperationException("采样角色上存在多个同名发射挂点 " + bone);
                    anchor = matches.Length == 1 ? matches[0] : OriginalSkillVisualAction.ActorRoot(unit);
                    if (matches.Length == 0 && !string.IsNullOrEmpty(bone))
                        Debug.LogWarning($"{skill.name} · {node.Uid} · {rig.name} 缺少 {bone}，按运行时规则采样根挂点 {anchor.name}。", skill);
                }
                animator.fireEvents = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.applyRootMotion = false;
                var result = new List<SkillSocketBake.Track>();
                foreach (var src in sources)
                {
                    playback = PlayableGraph.Create("技能挂点取样");
                    playback.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var player = AnimationClipPlayable.Create(playback, src.clip);
                    AnimationPlayableOutput.Create(playback, "挂点", animator).SetSourcePlayable(player);
                    playback.Play();
                    int count = src.motionClock ? 1 : ReleaseCount(node);
                    for (int i = 0; i < count; i++)
                    {
                        float start = src.motionClock ? 0 : node.WaitTime - src.action.WaitTime + i * Mathf.Max(.01f, node.Interval);
                        if (start < 0) continue;
                        float duration = src.motionClock ? src.clip.length : box ? node.boneHitbox.seconds : 0;
                        bool loop = !string.IsNullOrEmpty(src.statePath) && src.clip.isLooping;
                        if (box && !loop && !src.motionClock && (start + duration) * src.speed + src.offset * src.clip.length > src.clip.length + .0001f)
                            throw new InvalidOperationException($"{src.action.Uid} 取样时间 {(start + duration) * src.speed + src.offset * src.clip.length:R}s 超过 {src.clip.name} 长度 {src.clip.length:R}s。");
                        int intervals = duration > 0 ? Mathf.Max(1, Mathf.CeilToInt(duration * (comparisonRate ?? BakeRate(node)))) : 0;
                        var track = new SkillSocketBake.Track { sourceUid = src.action.Uid, layer = src.layer, statePath = src.statePath, clipName = src.clip.name,
                            useMotionClock = src.motionClock, useStateClock = src.stateClock, loop = src.motionClock && loop,
                            ordinal = i, start = start, duration = duration, samples = new SkillSocketBake.Sample[intervals + 1] };
                        for (int j = 0; j <= intervals; j++)
                        {
                            float time = start + (intervals == 0 ? 0 : duration * j / intervals);
                            float clipTime = time * src.speed + src.clip.length * src.offset;
                            if (loop) clipTime = Mathf.Repeat(clipTime, src.clip.length);
                            else if (!box) clipTime = Mathf.Clamp(clipTime, 0f, src.clip.length);
                            player.SetTime(clipTime);
                            playback.Evaluate(0);
                            var relative = unit.worldToLocalMatrix * anchor.localToWorldMatrix;
                            var rotation = Quaternion.Inverse(unit.rotation) * anchor.rotation;
                            track.samples[j] = new SkillSocketBake.Sample { position = relative.MultiplyPoint3x4(Vector3.zero),
                                centerOffset = box ? Quaternion.Inverse(rotation) * relative.MultiplyVector(box.center) : Vector3.zero, rotation = rotation,
                                size = box ? Vector3.Scale(box.size, SkillSocketBake.Sample.Abs(relative.lossyScale)) : Vector3.zero };
                        }
                        result.Add(track);
                    }
                    playback.Destroy();
                    playback = default;
                }
                if (result.Count == 0) throw new InvalidOperationException("当前配置没有可用的采样时刻。");
                return result.ToArray();
            }
            finally
            {
                if (playback.IsValid()) playback.Destroy();
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private void DrawSocketBake(Action n, bool ready)
        {
            var bake = n.socketBake;
            if (SkillProjectile.OrbitFor(n))
            {
                if (bake?.enabled == true)
                    EditorGUILayout.LabelField("已存挂点烘焙", "开启（绕施法者公转时实时跟随角色位置，切回其他发射方向后恢复生效）");
                return;
            }
            if (!ready && bake?.enabled != true) return;
            bool box = IsBox(n);
            string label = box ? "烘焙命中盒轨迹" : "烘焙发射挂点";
            bool requested = EditorGUILayout.Toggle(label, bake?.enabled == true);
            if (requested != (bake?.enabled == true)) Change(() => { bake = n.socketBake ??= new SkillSocketBake(); bake.enabled = requested; });
            if (!requested) return;
            if (!ready) { EditorGUILayout.HelpBox("请先绑定有效配置。已有采样保留。", MessageType.Warning); return; }
            var rig = BakeRig(graph, n);
            var picked = (GameObject)EditorGUILayout.ObjectField("采样角色 Prefab", rig, typeof(GameObject), false);
            if (picked != rig) Change(() => bake.referenceRigBinding = SkillPrefabField.FromPrefab(picked, requireResources: false));
            if (box)
            {
                EditorGUILayout.LabelField("轨迹插值", "位置 Catmull-Rom，朝向四元数球面插值");
                int rate = Mathf.Clamp(EditorGUILayout.DelayedIntField("轨迹采样率（Hz）", bake.rate), 1, 480);
                if (rate != bake.rate) Change(() => bake.rate = rate);
            }
            if (socketSelection != n.Uid) { socketError = null; socketPreviewIndex = 0; socketSelection = n.Uid; }
            if (stampNode != n || EditorApplication.timeSinceStartup >= recheckStamp || GUI.changed)
            {
                stampNode = n;
                recheckStamp = EditorApplication.timeSinceStartup + 1;
                try { cachedStamp = SocketStamp(graph, n); stampError = null; }
                catch (InvalidOperationException e) { stampError = e.Message; }
            }
            if (stampError != null) EditorGUILayout.HelpBox(stampError, MessageType.Warning);
            bool valid = stampError == null && bake.sourceHash == cachedStamp && bake.tracks.Length > 0;
            string boneLabel = BakeBone(n);
            EditorGUILayout.LabelField("采样挂点", string.IsNullOrEmpty(boneLabel) ? "根挂点" : boneLabel);
            if (!valid) EditorGUILayout.HelpBox(bake.tracks.Length == 0 ? "尚未采样。" : "采样来源或时序已变，需重新烘焙。", MessageType.Warning);
            if (stampError == null && GUILayout.Button(bake.tracks.Length == 0 ? "烘焙" : "重新烘焙"))
            {
                try
                {
                    string stamp = SocketStamp(graph, n);
                    var tracks = BakeSockets(graph, n);
                    Change(() => { bake.tracks = tracks; bake.sourceHash = stamp; });
                    cachedStamp = stamp;
                    referenceTracks = null;
                    socketError = null;
                }
                catch (Exception e) { socketError = e.Message; }
            }
            if (socketError != null) EditorGUILayout.HelpBox(socketError, MessageType.Error);
            if (bake.tracks.Length == 0) return;
            socketPreviewIndex = Mathf.Clamp(socketPreviewIndex, 0, bake.tracks.Length - 1);
            string[] names = bake.tracks.Select(t => $"{t.sourceUid} {t.clipName} {t.statePath} · {t.start:0.###}–{t.start+t.duration:0.###} 秒 · {t.samples.Length} 点").ToArray();
            if (names.Length > 1) socketPreviewIndex = EditorGUILayout.Popup("动画采样", socketPreviewIndex, names);
            else EditorGUILayout.LabelField("动画采样", names[0]);
            if (valid && GUILayout.Button("对照原动画挂点"))
            {
                try
                {
                    referenceTracks = BakeSockets(graph, n, Mathf.Max(120, bake.rate * 2));
                    referenceNode = n;
                    referenceStamp = cachedStamp;
                    socketError = null;
                }
                catch (Exception e) { socketError = e.Message; }
            }
            var reference = valid && referenceNode == n && referenceStamp == cachedStamp ?
                referenceTracks?.ElementAtOrDefault(socketPreviewIndex) : null;
            DrawSocketPlot(bake.tracks[socketPreviewIndex], reference);
        }

        private static void DrawSocketPlot(SkillSocketBake.Track track, SkillSocketBake.Track reference)
        {
            if (reference != null)
            {
                float distance = 0, angle = 0;
                for (int i = 0; i < reference.samples.Length; i++)
                {
                    var raw = reference.samples[i];
                    var pose = track.Read(reference.start + reference.duration * i / Mathf.Max(1, reference.samples.Length - 1));
                    distance = Mathf.Max(distance, Vector3.Distance(raw.position, pose.position));
                    angle = Mathf.Max(angle, Quaternion.Angle(raw.rotation,pose.rotation));
                }
                EditorGUILayout.LabelField($"青色为烘焙，白色为原动画。最大挂点偏差 {distance:0.####} 米、{angle:0.##}°。",EditorStyles.wordWrappedLabel);
            }
            var rect = GUILayoutUtility.GetRect(80, 100, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(.12f,.15f,.16f));
            int steps = Mathf.Clamp(track.samples.Length * 4, 1, 384);
            var positions = new Vector3[steps+1];
            var bounds = new Bounds(Vector3.zero, Vector3.one * .1f);
            for (int i = 0; i <= steps; i++)
            {
                positions[i] = track.Read(track.start + track.duration * i / steps).position;
                bounds.Encapsulate(positions[i]);
            }
            float scale = Mathf.Min((rect.width-24) / Mathf.Max(.5f,bounds.size.x + .4f*bounds.size.z),
                (rect.height-22) / Mathf.Max(.5f,bounds.size.y + .3f*bounds.size.z));
            Vector3 Project(Vector3 p) { var d = p - bounds.center; return rect.center + new Vector2(d.x + .4f*d.z,-d.y - .3f*d.z)*scale; }
            var color = Handles.color;
            Handles.BeginGUI();
            Handles.color = Color.cyan;
            for (int i = 0; i <= steps; i++) positions[i] = Project(positions[i]);
            Handles.DrawAAPolyLine(2, positions);
            var first = track.samples[0];
            var at = Project(first.position);
            Handles.DrawSolidDisc(at, Vector3.forward, 3);
            var direction = Project(first.position + first.rotation * Vector3.forward) - at;
            var tip = at + direction.normalized * 16;
            Handles.DrawLine(at, tip);
            var normal = Vector3.Cross(Vector3.forward, direction.normalized);
            Handles.DrawLine(tip, tip - direction.normalized * 5 + normal * 3);
            Handles.DrawLine(tip, tip - direction.normalized * 5 - normal * 3);
            if (reference != null)
            {
                Handles.color = Color.white;
                var raw = reference.samples;
                for (int i = 1; i < raw.Length; i++) Handles.DrawLine(Project(raw[i-1].position),Project(raw[i].position));
                var start = Project(raw[0].position);
                Handles.DrawWireDisc(start,Vector3.forward,5);
                var heading = Project(raw[0].position + raw[0].rotation * Vector3.forward) - start;
                Handles.DrawDottedLine(start,start+heading.normalized*20,2);
            }
            if (first.size.sqrMagnitude > 0)
            {
                Handles.color = new Color(.97f,.76f,.38f,.8f);
                for (int i = 0; i <= 4; i++)
                {
                    var pose = track.Read(track.start + track.duration * i / 4);
                    var box = new Vector3[8];
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var signs = new Vector3((corner&1)-.5f, ((corner>>1)&1)-.5f, ((corner>>2)&1)-.5f);
                        box[corner] = Project(pose.position + pose.rotation * (pose.centerOffset + Vector3.Scale(signs,pose.size)));
                    }
                    for (int c=0;c<8;c++)
                        for (int bit=1;bit<=4;bit*=2)
                            if ((c&bit)==0) Handles.DrawLine(box[c],box[c|bit]);
                }
            }
            Handles.color = color;
            Handles.EndGUI();
        }
    }
}
