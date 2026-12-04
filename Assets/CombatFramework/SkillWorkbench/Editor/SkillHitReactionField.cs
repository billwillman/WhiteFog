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
            if (string.IsNullOrEmpty(binding?.guid))
                return string.IsNullOrWhiteSpace(binding?.path) ? null : AssetDatabase.LoadAssetAtPath<HitReactionGraph>(binding.path);
            string path = AssetDatabase.GUIDToAssetPath(binding.guid);
            if (string.IsNullOrEmpty(path) || AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets) != binding.guid) return null;
            return AssetDatabase.LoadAssetAtPath<HitReactionGraph>(path);
        }

        private static bool ValidPath(string path) => GameSkillContentEditor.IsResourcePath(path) &&
            SkillResourceAddresses.TryGetFileName(path, out _) && path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/Editor/", System.StringComparison.OrdinalIgnoreCase) < 0;

        internal static SkillHitReactionBinding FromGraph(HitReactionGraph asset)
        {
            if (!asset) return new SkillHitReactionBinding();
            string path = AssetDatabase.GetAssetPath(asset);
            return ValidPath(path)
                ? new SkillHitReactionBinding { path = path, guid = AssetDatabase.AssetPathToGUID(path) } : null;
        }

        internal static void Draw(Action action, System.Action<System.Action> change)
        {
            var binding = action.hitReactionBinding;
            var current = Resolve(binding);
            var picked = (HitReactionGraph)SkillFieldHelp.ObjectField("受击图", current, typeof(HitReactionGraph), false,
                "选择 Assets/Resources/ 下的受击图。移动或重命名后按 GUID 同步路径。");
            if (picked != current)
            {
                var next = FromGraph(picked);
                if (next != null) change(() => action.hitReactionBinding = next);
                else EditorWindow.focusedWindow?.ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的受击图"));
            }
            if (binding?.HasValue == true && (!current || !ValidPath(AssetDatabase.GetAssetPath(current))))
            {
                EditorGUILayout.HelpBox("受击图缺失或目录无效：" + binding.path + " · " + binding.guid, MessageType.Warning);
                if (GUILayout.Button("清除失效引用")) change(() => action.hitReactionBinding = new SkillHitReactionBinding());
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
            foreach (string id in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
            {
                string owner = AssetDatabase.GUIDToAssetPath(id);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(owner);
                if (graph?.RootSet?.Actions == null) continue;
                bool changed = false;
                foreach (var action in graph.RootSet.Actions.Where(a => a?.ClassName == "TriggerHitReaction"))
                {
                    var binding = action.hitReactionBinding;
                    var target = Resolve(binding);
                    string path = AssetDatabase.GetAssetPath(target);
                    if (!target || !ValidPath(path))
                    {
                        errors?.Add($"{owner} · {action.Uid}：受击图未绑定、GUID 失效或位于 Resources 外（{binding?.guid} / {binding?.path}）");
                        continue;
                    }
                    string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
                    if (path == binding.path && guid == binding.guid) continue;
                    if (!changed) Undo.RecordObject(graph, "同步受击图路径");
                    binding.path = path;
                    binding.guid = guid;
                    changed = true;
                }
                if (!changed) continue;
                graph.InvalidateCompiledGraph();
                EditorUtility.SetDirty(graph);
                AssetDatabase.SaveAssetIfDirty(graph);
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
