using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillHitReactionField
    {
        internal static HitReactionGraph Resolve(SkillHitReactionBinding binding)
        {
            if (binding == null) return null;
            if (string.IsNullOrEmpty(binding.guid))
            {
                if (string.IsNullOrWhiteSpace(binding.path) || !ValidPath(binding.path)) return null;
                var byPath = AssetDatabase.LoadAssetAtPath<HitReactionGraph>(binding.path);
                return byPath && AssetDatabase.IsMainAsset(byPath) ? byPath : null;
            }
            string path = AssetDatabase.GUIDToAssetPath(binding.guid);
            if (!ValidPath(path) || !string.Equals(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets),
                binding.guid, StringComparison.OrdinalIgnoreCase)) return null;
            var graph = AssetDatabase.LoadAssetAtPath<HitReactionGraph>(path);
            return graph && AssetDatabase.IsMainAsset(graph) ? graph : null;
        }

        private static bool ValidPath(string path) => GameSkillContentEditor.IsResourcePath(path) &&
            SkillResourceAddresses.TryGetFileName(path, out _) && path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/Editor/", System.StringComparison.OrdinalIgnoreCase) < 0;

        internal static SkillHitReactionBinding FromGraph(HitReactionGraph asset)
        {
            if (!asset) return new SkillHitReactionBinding();
            string path = AssetDatabase.GetAssetPath(asset);
            return ValidPath(path) && AssetDatabase.IsMainAsset(asset)
                ? new SkillHitReactionBinding { path = path, guid = AssetDatabase.AssetPathToGUID(path) } : null;
        }

        internal static void Draw(HitReactionSlot slot, System.Action<System.Action> change)
        {
            var binding = slot.binding;
            var current = Resolve(binding);
            var picked = (HitReactionGraph)SkillFieldHelp.ObjectField("受击图", current, typeof(HitReactionGraph), false,
                "选择 Assets/Resources/ 下的受击图。移动或重命名后按 GUID 同步路径。");
            if (picked != current)
            {
                var next = FromGraph(picked);
                if (next != null) change(() => slot.binding = next);
                else EditorWindow.focusedWindow?.ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的受击图"));
            }
            if (binding?.HasValue == true && !current)
            {
                EditorGUILayout.HelpBox("受击图缺失或目录无效：" + binding.path + " · " + binding.guid, MessageType.Warning);
                if (GUILayout.Button("清除失效引用")) change(() => slot.binding = new SkillHitReactionBinding());
            }
        }

        [InitializeOnLoadMethod]
        internal static void ScheduleSync()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            EditorApplication.delayCall -= SyncWhenReady;
            EditorApplication.delayCall += SyncWhenReady;
        }

        private static void SyncWhenReady()
        {
            if (EditorApplication.isUpdating || EditorApplication.isCompiling) { ScheduleSync(); return; }
            SyncAllBindings();
        }

        internal static void SyncAllBindings(List<string> errors = null)
        {
            foreach (string id in AssetDatabase.FindAssets("t:SkillLibraryCharacter", new[] { "Assets" }))
            {
                string owner = AssetDatabase.GUIDToAssetPath(id);
                var character = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(owner);
                if (!character || character.hitReactionSlots == null) continue;
                bool changed = false;
                var keys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < character.hitReactionSlots.Length; i++)
                {
                    var slot = character.hitReactionSlots[i];
                    if (string.IsNullOrWhiteSpace(slot?.key))
                        errors?.Add($"{owner} · 受击图绑定第 {i + 1} 行：未填写受击 Key");
                    else if (!keys.Add(slot.key))
                        errors?.Add($"{owner} · 受击图绑定第 {i + 1} 行：受击 Key '{slot.key}' 重复");
                    if (slot == null || slot.ignore) continue;

                    var binding = slot.binding;
                    var target = Resolve(binding);
                    if (!target)
                    {
                        errors?.Add($"{owner} · 受击 Key '{slot.key}'：受击图未绑定、GUID 失效或目录无效（{binding?.guid} / {binding?.path}）");
                        continue;
                    }
                    string path = AssetDatabase.GetAssetPath(target);
                    string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
                    if (path == binding.path && guid == binding.guid) continue;
                    if (!changed) Undo.RecordObject(character, "同步受击图路径");
                    binding.path = path;
                    binding.guid = guid;
                    changed = true;
                }
                if (!changed) continue;
                EditorUtility.SetDirty(character);
                AssetDatabase.SaveAssetIfDirty(character);
            }

            if (errors == null || !AssetDatabase.IsValidFolder("Assets/Resources")) return;
            foreach (string id in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets/Resources" }))
            {
                string owner = AssetDatabase.GUIDToAssetPath(id);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(owner);
                if (graph?.RootSet?.Actions == null) continue;
                foreach (var action in graph.RootSet.Actions)
                    if (action?.ClassName == "TriggerHitReaction" && string.IsNullOrWhiteSpace(action.hitReactionKey))
                        errors.Add($"{owner} · 节点 {action.Uid}：受击反馈节点未填写受击 Key");
            }
        }

        internal static void CheckBuild()
        {
            var errors = new List<string>();
            SyncAllBindings(errors);
            if (errors.Count > 0) throw new BuildFailedException(string.Join("\n", errors));
        }
    }

    internal sealed class SkillHitReactionPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (moved.Length != 0 || imported.Any(path => AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(HitReactionGraph)))
                SkillHitReactionField.ScheduleSync();
        }
    }
}
