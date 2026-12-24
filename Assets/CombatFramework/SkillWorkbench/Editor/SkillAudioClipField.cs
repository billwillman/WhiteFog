using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillAudioClipField
    {
        private const string Help = "选择或拖入 Assets/Resources/ 下的独立 AudioClip 资产。节点底层保存路径、GUID 与音频时长，界面始终以 AudioClip 资产对象显示。";
        private const string DurationHelp = "编辑器自动读取并存储的声音长度。运行时首次异步冷加载耗时若超过该时长，将跳过本次播放。";

        private static readonly HashSet<GraphObject> pendingSaves = new HashSet<GraphObject>();
        private static bool syncing;

        internal static void Draw(Action action, Action<System.Action> applyChange)
        {
            if (action == null) return;
            AudioClip current = Resolve(action, out bool missing, out string missingMessage);
            var picked = (AudioClip)SkillFieldHelp.ObjectField("音频片段", current, typeof(AudioClip), false, Help);
            if (picked != current)
            {
                if (!picked)
                {
                    applyChange(() => ClearBinding(action));
                }
                else if (TryBuildBinding(picked, out var binding, out string error))
                {
                    binding.preferDirectPlayback = action.audioBinding?.preferDirectPlayback == true;
                    applyChange(() => ApplyBinding(action, binding));
                }
                else
                {
                    EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
                }
                current = Resolve(action, out missing, out missingMessage);
            }

            if (!action.BoolValues.ElementAtOrDefault(0))
            {
                using (new EditorGUI.DisabledScope(!current))
                {
                    bool enabled = action.audioBinding?.preferDirectPlayback == true;
                    bool requested = SkillFieldHelp.Toggle("直拷时使用 JSB", enabled,
                        "仅用于 2D 音效。勾选后，微信小游戏中命中直拷清单的音效由 WebAudio 播放。未勾选、未命中或编辑器预览时仍用 AudioSource。打包规则需单独配置。");
                    if (requested != enabled)
                    {
                        if (action.audioBinding != null)
                            applyChange(() => action.audioBinding.preferDirectPlayback = requested);
                        else if (TryBuildBinding(current, out var legacy, out string error))
                        {
                            legacy.preferDirectPlayback = requested;
                            applyChange(() => ApplyBinding(action, legacy));
                        }
                        else
                            EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
                    }
                }
            }

            float seconds = current
                ? (action.audioBinding != null && action.audioBinding.clipLength > 0f ? action.audioBinding.clipLength : current.length)
                : (action.audioBinding?.clipLength ?? 0f);

            if (current || seconds > 0f)
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.TextField(new GUIContent("音频时长", DurationHelp), $"{seconds:0.000} 秒");
                }
            }

            if (missing)
            {
                EditorGUILayout.HelpBox(missingMessage, MessageType.Warning);
                if (GUILayout.Button("清除失效引用"))
                    applyChange(() => ClearBinding(action));
            }
        }

        internal static bool TimelineInfo(Action action, out string clipName, out float seconds)
        {
            clipName = "";
            seconds = 0f;
            if (action == null || action.ClassName != "PlaySound") return false;
            var clip = Resolve(action, out _, out _);
            if (!clip) return false;
            clipName = clip.name;
            seconds = action.audioBinding != null && action.audioBinding.clipLength > 0f
                ? action.audioBinding.clipLength : clip.length;
            return seconds > 0f;
        }

        internal static AudioClip Resolve(Action action, out bool missing, out string missingMessage)
        {
            missing = false;
            missingMessage = null;
            if (action == null) return null;

            var binding = action.audioBinding;
            if (binding != null && !string.IsNullOrEmpty(binding.guid))
            {
                if (TryResolveByGuid(binding.guid, out _, out var clip))
                    return clip;
                missing = true;
                missingMessage = $"原音频资产已缺失（GUID: {binding.guid}，记录路径：{binding.path}）。即使原路径存在同名新资产也不会自动误绑。";
                return null;
            }

            string legacyPath = !string.IsNullOrWhiteSpace(binding?.path)
                ? binding.path
                : (action.StringValues.Count > 0 ? action.StringValues[0] : "");
            if (string.IsNullOrWhiteSpace(legacyPath)) return null;

            var legacyClip = AssetDatabase.LoadAssetAtPath<AudioClip>(legacyPath);
            if (legacyClip) return legacyClip;

            missing = true;
            missingMessage = "找不到音频：" + legacyPath;
            return null;
        }

        internal static bool TryResolveByGuid(string guid, out string assetPath, out AudioClip clip)
        {
            assetPath = null;
            clip = null;
            if (string.IsNullOrEmpty(guid)) return false;
            string candidate = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate)) return false;
            string actualGuid = AssetDatabase.AssetPathToGUID(candidate, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (!string.Equals(actualGuid, guid, StringComparison.OrdinalIgnoreCase)) return false;
            clip = AssetDatabase.LoadAssetAtPath<AudioClip>(candidate);
            if (!clip) return false;
            assetPath = candidate;
            return true;
        }

        private static bool IsValidRuntimeAudioPath(string path) =>
            GameSkillContentEditor.IsResourcePath(path) &&
            Path.HasExtension(path) &&
            !path.Contains('#') &&
            !path.Contains("//");

        internal static bool TryBuildBinding(AudioClip clip, out SkillAudioBinding binding, out string error)
        {
            binding = null;
            string path = AssetDatabase.GetAssetPath(clip);
            if (!clip || !AssetDatabase.IsMainAsset(clip) || path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "请选择可在运行时加载的独立音频资产。";
                return false;
            }
            if (!IsValidRuntimeAudioPath(path))
            {
                error = "技能音频必须存放在顶层 Assets/Resources/ 目录下。";
                return false;
            }
            string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (string.IsNullOrEmpty(guid))
            {
                error = "无法读取音频资产的 GUID：" + path;
                return false;
            }
            binding = new SkillAudioBinding
            {
                path = path,
                guid = guid,
                clipLength = clip.length
            };
            error = null;
            return true;
        }

        internal static void ApplyBinding(Action action, SkillAudioBinding binding)
        {
            action.audioBinding = binding?.Copy();
            string path = binding?.path ?? "";
            while (action.StringValues.Count == 0) action.StringValues.Add("");
            action.StringValues[0] = path;
        }

        internal static void ClearBinding(Action action)
        {
            action.audioBinding = null;
            if (action.StringValues.Count > 0) action.StringValues[0] = "";
        }

        internal static int SyncAllGraphs(bool saveImmediately = true, HashSet<string> changedClips = null)
        {
            if (syncing || AssetDatabase.IsAssetImportWorkerProcess()) return 0;
            syncing = true;
            int updatedCount = 0;
            try
            {
                foreach (string graphGuid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
                {
                    string graphPath = AssetDatabase.GUIDToAssetPath(graphGuid);
                    var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(graphPath);
                    if (!graph || graph.RootSet?.Actions == null) continue;

                    bool dirty = false;
                    foreach (var action in graph.RootSet.Actions)
                    {
                        if (action == null || action.ClassName != "PlaySound") continue;
                        var binding = action.audioBinding;
                        if (binding == null || string.IsNullOrEmpty(binding.guid)) continue;
                        if (changedClips != null && !changedClips.Contains(binding.guid)) continue;
                        if (!TryResolveByGuid(binding.guid, out string latestPath, out var clip)) continue;

                        float latestLength = clip.length;
                        string syncedString = action.StringValues.Count > 0 ? action.StringValues[0] : "";
                        // Importers can round the same clip to different sample boundaries per platform.
                        // Keep the serialized duration stable for differences up to 0.1 ms.
                        bool durationChanged = latestLength > 0f &&
                            (binding.clipLength <= 0f || Mathf.Abs(binding.clipLength - latestLength) > .0001f);
                        if (binding.path != latestPath || syncedString != latestPath || durationChanged)
                        {
                            binding.path = latestPath;
                            if (durationChanged) binding.clipLength = latestLength;
                            while (action.StringValues.Count == 0) action.StringValues.Add("");
                            action.StringValues[0] = latestPath;
                            dirty = true;
                        }
                    }

                    if (!dirty) continue;
                    updatedCount++;
                    graph.InvalidateCompiledGraph();
                    EditorUtility.SetDirty(graph);
                    if (saveImmediately && !EditorApplication.isUpdating)
                    {
                        AssetDatabase.SaveAssetIfDirty(graph);
                    }
                    else
                    {
                        pendingSaves.Add(graph);
                        EditorApplication.delayCall -= FlushPendingSaves;
                        EditorApplication.delayCall += FlushPendingSaves;
                    }
                }
            }
            finally
            {
                syncing = false;
            }
            return updatedCount;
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
            var toSave = pendingSaves.ToArray();
            pendingSaves.Clear();
            syncing = true;
            try
            {
                foreach (var graph in toSave)
                    if (graph) AssetDatabase.SaveAssetIfDirty(graph);
            }
            finally
            {
                syncing = false;
            }
        }

        internal static void CheckBuild()
        {
            SyncAllGraphs(saveImmediately: true);
            var errors = new List<string>();
            foreach (string graphGuid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }).Distinct())
            {
                string graphPath = AssetDatabase.GUIDToAssetPath(graphGuid);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(graphPath);
                if (!graph || graph.RootSet?.Actions == null) continue;

                foreach (var action in graph.RootSet.Actions)
                {
                    if (action == null || action.ClassName != "PlaySound") continue;
                    var binding = action.audioBinding;
                    string legacyPath = action.StringValues.Count > 0 ? action.StringValues[0] : "";
                    bool hasBinding = binding != null && (!string.IsNullOrEmpty(binding.guid) || !string.IsNullOrWhiteSpace(binding.path));
                    if (!hasBinding && string.IsNullOrWhiteSpace(legacyPath)) continue;

                    if (binding != null && !string.IsNullOrEmpty(binding.guid))
                    {
                        if (!TryResolveByGuid(binding.guid, out string resolvedPath, out _))
                        {
                            errors.Add($"{graphPath} · {action.Uid}：原音频资产已缺失或 GUID 失效（GUID={binding.guid}，路径={binding.path}）");
                            continue;
                        }
                        if (!IsValidRuntimeAudioPath(resolvedPath))
                        {
                            errors.Add($"{graphPath} · {action.Uid}：音频必须位于顶层 Assets/Resources/ 下（当前：{resolvedPath}）");
                            continue;
                        }
                        if (binding.path != resolvedPath || binding.clipLength <= 0f)
                        {
                            errors.Add($"{graphPath} · {action.Uid}：音频路径或时长未同步（记录：{binding.path}，时长：{binding.clipLength}）");
                        }
                    }
                    else
                    {
                        var legacyClip = AssetDatabase.LoadAssetAtPath<AudioClip>(legacyPath);
                        if (!legacyClip || !IsValidRuntimeAudioPath(legacyPath))
                        {
                            errors.Add($"{graphPath} · {action.Uid}：旧版音频路径无效或不在 Assets/Resources/ 下（{legacyPath}）");
                        }
                    }
                }
            }

            if (errors.Count > 0)
                throw new BuildFailedException("技能音效资产校验未通过：\n" + string.Join("\n", errors));
        }
    }

    internal sealed class SkillAudioAssetPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved,
            string[] movedFrom, bool didDomainReload)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            HashSet<string> changedClips = null;
            void AddClip(string path)
            {
                if (AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(AudioClip)) return;
                changedClips ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                changedClips.Add(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets));
            }

            foreach (string path in imported) AddClip(path);
            foreach (string path in moved)
            {
                if (!AssetDatabase.IsValidFolder(path)) AddClip(path);
                else
                {
                    // A directory rename may report only the new parent, without its children.
                    foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { path }))
                    {
                        changedClips ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        changedClips.Add(guid);
                    }
                }
            }
            if (changedClips != null)
                SkillAudioClipField.SyncAllGraphs(saveImmediately: false, changedClips: changedClips);
        }
    }
}
