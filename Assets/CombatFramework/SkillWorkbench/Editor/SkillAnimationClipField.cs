using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillAnimationClipField
    {
        private const string Help = "选择或拖入 Assets/Resources/ 下的非 Legacy AnimationClip 动画片段。节点底层仅保存路径、GUID 与动画时长，界面始终以 AnimationClip 对象显示。";
        private static readonly HashSet<UnityEngine.Object> pendingSaves = new HashSet<UnityEngine.Object>();
        private static bool syncing;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            EditorApplication.delayCall += () =>
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                    SyncAllBindings(saveImmediately: true);
            };
        }

        internal static AnimationClip Resolve(SkillAnimationClipBinding binding) =>
            Resolve(binding, out _, out _);

        internal static AnimationClip Resolve(SkillAnimationClipBinding binding, out bool missing, out string missingMessage)
        {
            missing = false;
            missingMessage = null;
            if (binding == null) return null;

            if (!string.IsNullOrEmpty(binding.guid))
            {
                if (TryResolveByGuid(binding.guid, out _, out var clip))
                    return clip;
                missing = true;
                missingMessage = $"原动画片段已缺失（GUID: {binding.guid}，记录路径：{binding.path}）。即使原路径存在同名新资产也不会自动误绑。";
                return null;
            }

            if (string.IsNullOrWhiteSpace(binding.path)) return null;
            var legacy = LoadLegacyClipByPath(binding.path);
            if (legacy) return legacy;

            missing = true;
            missingMessage = "找不到动画片段：" + binding.path;
            return null;
        }

        internal static AnimationClip Resolve(SkillMotion motion) =>
            Resolve(motion, out _, out _);

        internal static AnimationClip Resolve(SkillMotion motion, out bool missing, out string missingMessage)
        {
            missing = false;
            missingMessage = null;
            if (motion == null) return null;
            if (motion.transientClip) return motion.transientClip;
            if (motion.clipBinding != null && motion.clipBinding.HasValue)
                return Resolve(motion.clipBinding, out missing, out missingMessage);
            if (motion.legacyClip) return motion.legacyClip;
            return null;
        }

        internal static AnimationClip ResolveCastMotion(OriginalSkillGraph graph, out bool missing, out string missingMessage)
        {
            missing = false;
            missingMessage = null;
            if (!graph) return null;
            if (graph.transientCastMotion) return graph.transientCastMotion;
            if (graph.castMotionBinding != null && graph.castMotionBinding.HasValue)
                return Resolve(graph.castMotionBinding, out missing, out missingMessage);
            if (graph.legacyCastMotion) return graph.legacyCastMotion;
            return null;
        }

        private static AnimationClip LoadLegacyClipByPath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return null;
            string p = rawPath.Replace('\\', '/');
            var direct = AssetDatabase.LoadAssetAtPath<AnimationClip>(p);
            if (direct) return direct;
            if (!p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                direct = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/" + p);
                if (direct) return direct;
            }
            return null;
        }

        internal static string NameOf(SkillAnimationClipBinding binding)
        {
            var clip = Resolve(binding);
            if (clip) return clip.name;
            return binding?.ClipName ?? "";
        }

        internal static string NameOf(SkillMotion motion)
        {
            var clip = Resolve(motion);
            if (clip) return clip.name;
            return motion?.clipBinding?.ClipName ?? "";
        }

        internal static bool TryResolveByGuid(string guid, out string assetPath, out AnimationClip clip)
        {
            assetPath = null;
            clip = null;
            if (string.IsNullOrEmpty(guid)) return false;
            string candidate = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate)) return false;
            string actualGuid = AssetDatabase.AssetPathToGUID(candidate, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (!string.Equals(actualGuid, guid, StringComparison.OrdinalIgnoreCase)) return false;
            clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(candidate);
            if (!clip) return false;
            assetPath = candidate;
            return true;
        }

        internal static bool IsValidRuntimeClipPath(string path) =>
            GameSkillContentEditor.IsResourcePath(path) &&
            Path.HasExtension(path) &&
            path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0 &&
            !path.Contains('#') &&
            !path.Contains('\\') &&
            !path.Contains("//") &&
            !path.Contains("/../") &&
            !path.Contains("/./");

        internal static bool TryBuildBinding(AnimationClip clip, out SkillAnimationClipBinding binding, out string error, bool requireResources = true)
        {
            binding = null;
            if (!clip)
            {
                binding = new SkillAnimationClipBinding();
                error = null;
                return true;
            }
            if (clip.legacy)
            {
                error = "请选择供 Animator 播放的非 Legacy 动画片段。";
                return false;
            }
            string path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path))
            {
                error = "请选择 Project 中已保存的独立 AnimationClip 资产。";
                return false;
            }
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != clip)
            {
                error = "请选择独立的 .anim 动画资产（不支持直接绑定 FBX 内嵌子片段，请先提取或烘焙为独立 .anim）。";
                return false;
            }
            if (requireResources && path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "运行时动作片段不能放在 Editor 目录下。";
                return false;
            }
            if (requireResources && !IsValidRuntimeClipPath(path))
            {
                error = "技能动作 AnimationClip 必须存放在顶层 Assets/Resources/ 目录下。";
                return false;
            }
            string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (string.IsNullOrEmpty(guid))
            {
                error = "无法读取动画资产的 GUID：" + path;
                return false;
            }
            binding = new SkillAnimationClipBinding
            {
                path = path,
                guid = guid,
                clipLength = clip.length,
                isLooping = clip.isLooping,
                frameRate = clip.frameRate > 0f ? clip.frameRate : 30f,
            };
            error = null;
            return true;
        }

        internal static SkillAnimationClipBinding FromClip(AnimationClip clip, bool requireResources = true)
        {
            if (!clip) return new SkillAnimationClipBinding();
            if (TryBuildBinding(clip, out var binding, out string error, requireResources))
                return binding;
            throw new InvalidOperationException(error + " (" + AssetDatabase.GetAssetPath(clip) + ")");
        }

        internal static void ApplyMotionClip(SkillMotion motion, SkillAnimationClipBinding binding)
        {
            if (motion == null) return;
            motion.clipBinding = binding?.Copy();
            motion.legacyClip = null;
            motion.transientClip = null;
        }

        internal static void ClearMotionClip(SkillMotion motion)
        {
            if (motion == null) return;
            motion.clipBinding = null;
            motion.legacyClip = null;
            motion.transientClip = null;
        }

        internal static void DrawMotionClip(
            string label,
            Action action,
            SkillMotion binding,
            System.Action<System.Action> applyChange,
            bool showLocateButton = true)
        {
            if (binding == null) return;
            var current = Resolve(binding, out bool missing, out string missingMessage);
            AnimationClip picked;
            using (new EditorGUILayout.HorizontalScope())
            {
                picked = (AnimationClip)SkillFieldHelp.ObjectField(label, current, typeof(AnimationClip), false, Help);
                if (showLocateButton && current && GUILayout.Button("定位动画", GUILayout.Width(80)))
                {
                    Selection.activeObject = current;
                    EditorGUIUtility.PingObject(current);
                }
            }

            if (picked != current)
            {
                if (!picked)
                {
                    applyChange(() =>
                    {
                        ClearMotionClip(binding);
                        if (action != null) action.motion = binding;
                    });
                }
                else if (TryBuildBinding(picked, out var next, out string error))
                {
                    applyChange(() =>
                    {
                        ApplyMotionClip(binding, next);
                        if (action != null) action.motion = binding;
                    });
                }
                else
                {
                    EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
                }
                current = Resolve(binding, out missing, out missingMessage);
            }

            if (missing)
            {
                EditorGUILayout.HelpBox(missingMessage, MessageType.Warning);
                if (GUI.enabled && GUILayout.Button("清除失效引用"))
                {
                    applyChange(() =>
                    {
                        ClearMotionClip(binding);
                        if (action != null) action.motion = binding;
                    });
                }
            }
            if (current && current.legacy)
                EditorGUILayout.HelpBox("请选择供 Animator 播放的非 Legacy 动画。", MessageType.Warning);
        }

        private static readonly string[] NodeMotionSources = { "Animator State", "直接播放 Animation Clip" };

        internal static void DrawNodeMotionSummary(Action action, GraphObject graph, System.Action<System.Action> applyChange)
        {
            if (action == null || !SkillMotion.UsesBinding(action)) return;
            var binding = SkillMotion.For(action, graph as OriginalSkillGraph);
            float prevLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 104f;
            try
            {
                int mode = EditorGUILayout.Popup("动作来源", (int)binding.source, NodeMotionSources);
                if (mode != (int)binding.source)
                {
                    applyChange(() =>
                    {
                        binding.source = (SkillMotion.Source)mode;
                        action.motion = binding;
                    });
                }

                if (SkillWorkbench.CanConfigureBaseAnimation(graph))
                {
                    bool isBase = EditorGUILayout.Toggle("是否是基底动画", binding.isBaseAnimation);
                    if (isBase != binding.isBaseAnimation)
                    {
                        applyChange(() =>
                        {
                            binding.isBaseAnimation = isBase;
                            action.motion = binding;
                        });
                    }
                    SkillWorkbench.DrawBaseStatePlayback(action, binding, applyChange);
                    if (binding.isBaseAnimation && SkillWorkbench.IsBuffDesignGraph(graph))
                    {
                        bool restoreOnEnd = EditorGUILayout.Toggle("Buff结束还原", binding.restoreBaseOnBuffEnd);
                        if (restoreOnEnd != binding.restoreBaseOnBuffEnd)
                        {
                            applyChange(() =>
                            {
                                binding.restoreBaseOnBuffEnd = restoreOnEnd;
                                action.motion = binding;
                            });
                        }
                    }
                }
                else if (binding.isBaseAnimation)
                {
                    EditorGUILayout.LabelField("基底动画", "当前图类型暂不生效（已保留）", EditorStyles.miniLabel);
                }

                if (binding.source == SkillMotion.Source.AnimationClip)
                {
                    DrawMotionClip("Animation Clip", action, binding, applyChange, showLocateButton: false);
                }
                else
                {
                    EditorGUILayout.LabelField("Animator State",
                        string.IsNullOrEmpty(binding.state) ? "（在工作台选择状态）" : binding.StatePath,
                        EditorStyles.miniLabel);
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = prevLabelWidth;
            }
        }

        private static bool SyncBinding(ref SkillAnimationClipBinding binding, ref AnimationClip legacyClip, System.Action beforeChange = null)
        {
            bool changed = false;

            if ((binding == null || !binding.HasValue) && legacyClip)
            {
                if (TryBuildBinding(legacyClip, out var migrated, out _, requireResources: false))
                {
                    beforeChange?.Invoke();
                    binding = migrated;
                    legacyClip = null;
                    return true;
                }
                return false;
            }

            if (legacyClip)
            {
                beforeChange?.Invoke();
                legacyClip = null;
                changed = true;
            }

            if (binding == null || string.IsNullOrEmpty(binding.guid))
                return changed;

            if (!TryResolveByGuid(binding.guid, out string latestPath, out var clip))
                return changed;

            float latestLength = clip.length;
            bool latestLoop = clip.isLooping;
            float latestRate = clip.frameRate > 0f ? clip.frameRate : 30f;

            if (!string.Equals(binding.path, latestPath, StringComparison.Ordinal) ||
                !Mathf.Approximately(binding.clipLength, latestLength) ||
                binding.isLooping != latestLoop ||
                !Mathf.Approximately(binding.frameRate, latestRate))
            {
                beforeChange?.Invoke();
                binding.path = latestPath;
                binding.clipLength = latestLength;
                binding.isLooping = latestLoop;
                binding.frameRate = latestRate;
                changed = true;
            }
            return changed;
        }

        internal static bool SyncMotion(SkillMotion motion, System.Action beforeChange = null)
        {
            if (motion == null) return false;
            return SyncBinding(ref motion.clipBinding, ref motion.legacyClip, beforeChange);
        }

        internal static bool SyncGraph(GraphObject graph, System.Action beforeChange = null)
        {
            if (!graph) return false;
            bool changed = false;

            if (graph is OriginalSkillGraph original)
            {
                changed |= SyncBinding(ref original.castMotionBinding, ref original.legacyCastMotion, beforeChange);
            }

            if (graph.RootSet?.Actions != null)
            {
                foreach (var action in graph.RootSet.Actions)
                {
                    if (action?.motion != null)
                        changed |= SyncMotion(action.motion, beforeChange);
                }
            }
            return changed;
        }

        internal static int SyncAllBindings(bool saveImmediately = false)
        {
            if (syncing || AssetDatabase.IsAssetImportWorkerProcess()) return 0;
            syncing = true;
            int updatedCount = 0;
            try
            {
                foreach (string guid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(assetPath);
                    if (!SyncGraph(graph, () => Undo.RecordObject(graph, "同步技能动画引用"))) continue;
                    updatedCount++;
                    graph.InvalidateCompiledGraph();
                    MarkModified(graph, saveImmediately);
                }
            }
            finally
            {
                syncing = false;
            }
            return updatedCount;
        }

        private static void MarkModified(UnityEngine.Object asset, bool saveImmediately)
        {
            if (!asset) return;
            EditorUtility.SetDirty(asset);
            if (saveImmediately && !EditorApplication.isUpdating)
            {
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            else
            {
                bool schedule = pendingSaves.Count == 0;
                pendingSaves.Add(asset);
                if (schedule)
                {
                    EditorApplication.delayCall -= FlushPendingSaves;
                    EditorApplication.delayCall += FlushPendingSaves;
                }
            }
        }

        internal static void FlushPendingSaves()
        {
            if (pendingSaves.Count == 0) return;
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
            {
                EditorApplication.delayCall -= FlushPendingSaves;
                EditorApplication.delayCall += FlushPendingSaves;
                return;
            }
            var items = pendingSaves.ToArray();
            pendingSaves.Clear();
            syncing = true;
            try
            {
                foreach (var item in items)
                    if (item) AssetDatabase.SaveAssetIfDirty(item);
            }
            finally
            {
                syncing = false;
            }
        }

        internal static void CheckBuild()
        {
            SyncAllBindings(saveImmediately: true);
            var errors = new List<string>();

            void ValidateBinding(string ownerLabel, SkillAnimationClipBinding binding, AnimationClip unmigratedLegacy)
            {
                if (unmigratedLegacy)
                {
                    errors.Add($"{ownerLabel} 仍持有直接序列化的 AnimationClip 引用（{AssetDatabase.GetAssetPath(unmigratedLegacy)}），请保存为 Assets/Resources/ 下的独立 .anim 路径绑定。");
                    return;
                }
                if (binding == null || !binding.HasValue)
                    return;

                if (!string.IsNullOrEmpty(binding.guid))
                {
                    if (!TryResolveByGuid(binding.guid, out string resolvedPath, out var clip))
                    {
                        errors.Add($"{ownerLabel} 引用的动画片段已缺失或 GUID 不匹配（GUID: {binding.guid}，记录路径: {binding.path}）");
                        return;
                    }
                    if (clip.legacy)
                    {
                        errors.Add($"{ownerLabel} 引用的动画片段为 Legacy 模式，Animator 无法播放：{resolvedPath}");
                        return;
                    }
                    if (!IsValidRuntimeClipPath(resolvedPath) || !string.Equals(binding.path, resolvedPath, StringComparison.Ordinal))
                    {
                        errors.Add($"{ownerLabel} 引用的动画片段不在顶层 Assets/Resources/ 下或路径未同步（记录: {binding.path}，实际: {resolvedPath}）");
                    }
                    return;
                }

                var legacyByPath = LoadLegacyClipByPath(binding.path);
                if (!legacyByPath || legacyByPath.legacy || !IsValidRuntimeClipPath(binding.path))
                {
                    errors.Add($"{ownerLabel} 使用了无效或缺失的动画片段路径：{binding.path}");
                }
            }

            void ValidateMotion(string label, SkillMotion motion, bool requireGuid)
            {
                if (motion == null) return;
                if (requireGuid && motion.clipBinding?.HasValue == true && string.IsNullOrEmpty(motion.clipBinding.guid))
                    errors.Add(label + " 缺少动画 GUID");
                else ValidateBinding(label, motion.clipBinding, motion.legacyClip);
            }

            foreach (string guid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
            {
                string graphPath = AssetDatabase.GUIDToAssetPath(guid);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(graphPath);
                if (!graph || !(graph is HitReactionGraph) && !GameSkillContentEditor.IsResourcePath(graphPath)) continue;

                if (graph is OriginalSkillGraph original)
                    ValidateBinding($"{graphPath} · castMotion", original.castMotionBinding, original.legacyCastMotion);

                if (graph.RootSet?.Actions == null) continue;
                foreach (var action in graph.RootSet.Actions)
                {
                    if (action?.motion == null) continue;
                    ValidateMotion($"{graphPath} · {action.Uid} · motion", action.motion, graph is HitReactionGraph);
                }
            }

            if (errors.Count > 0)
                throw new BuildFailedException("技能动作 AnimationClip 资源校验未通过：\n" + string.Join("\n", errors));
        }
    }

    internal sealed class SkillAnimationClipAssetPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved,
            string[] movedFrom, bool didDomainReload)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            bool relevant = didDomainReload || moved.Length > 0 || movedFrom.Length > 0;
            if (!relevant)
            {
                for (int i = 0; i < imported.Length; i++)
                {
                    if (imported[i].EndsWith(".anim", StringComparison.OrdinalIgnoreCase) ||
                        AssetDatabase.GetMainAssetTypeAtPath(imported[i]) == typeof(AnimationClip))
                    {
                        relevant = true;
                        break;
                    }
                }
            }
            if (!relevant) return;
            SkillAnimationClipField.SyncAllBindings(saveImmediately: false);
        }
    }
}
