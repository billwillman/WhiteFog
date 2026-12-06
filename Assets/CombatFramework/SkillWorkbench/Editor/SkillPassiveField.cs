using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillPassiveField
    {
        private static readonly Dictionary<Type, bool> hasExtraSkillBindingFields = new Dictionary<Type, bool>();

        internal static bool ValidPath(string path) => GameSkillContentEditor.IsResourcePath(path) &&
            SkillResourceAddresses.TryGetFileName(path, out _) && path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0;

        internal static bool IsActiveSkill(GraphObject graph) => graph && (graph is OriginalSkillGraph ||
            graph.GetType() == typeof(GraphObject) && graph.RootSet?.ClassName == "Combat");

        internal static GraphObject Resolve(SkillAssetBinding binding)
        {
            if (string.IsNullOrEmpty(binding?.guid)) return null;
            var path = AssetDatabase.GUIDToAssetPath(binding.guid);
            if (!ValidPath(path) || AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets) != binding.guid) return null;
            var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
            return binding is SkillPassiveBinding ? graph as PassiveSkillGraph : IsActiveSkill(graph) ? graph : null;
        }

        internal static T Bind<T>(GraphObject graph) where T : SkillAssetBinding, new()
        {
            var binding = new T();
            if (!graph) return binding;
            binding.path = AssetDatabase.GetAssetPath(graph);
            binding.guid = AssetDatabase.AssetPathToGUID(binding.path);
            return Resolve(binding) == graph ? binding : null;
        }

        internal static void Draw<T>(string label, T binding, System.Action<T> set) where T : SkillAssetBinding, new()
        {
            var current = Resolve(binding);
            if (current && binding.path != AssetDatabase.GetAssetPath(current)) set(Bind<T>(current));
            var picked = (GraphObject)EditorGUILayout.ObjectField(label, current,
                typeof(T) == typeof(SkillPassiveBinding) ? typeof(PassiveSkillGraph) : typeof(GraphObject), false);
            if (picked != current)
            {
                var next = Bind<T>(picked);
                if (next != null) set(next);
                else EditorWindow.focusedWindow?.ShowNotification(new GUIContent("请选择 Assets/Resources/ 下对应类型的技能图"));
            }
            if (binding?.HasValue == true && !current)
            {
                EditorGUILayout.HelpBox("引用失效：" + binding.path + " · " + binding.guid, MessageType.Warning);
                if (GUILayout.Button("清除失效引用")) set(new T());
            }
        }

        internal static void SyncAllBindings(List<string> errors = null)
        {
            foreach (string id in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" })
                .Concat(AssetDatabase.FindAssets("t:PassiveConditionAsset", new[] { "Assets" })).Distinct())
            {
                var path = AssetDatabase.GUIDToAssetPath(id);
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                var graph = asset as GraphObject;
                bool changed = false;
                void Check(SkillAssetBinding value, string location, bool required)
                {
                    if (!required && value?.HasValue != true) return;
                    var target = Resolve(value);
                    if (!target)
                    {
                        errors?.Add($"{path} · {location}：技能未绑定、GUID 失效或目录无效（{value?.path} / {value?.guid}）");
                        return;
                    }
                    var actual = AssetDatabase.GetAssetPath(target);
                    if (value.path == actual) return;
                    if (!changed) Undo.RecordObject(asset, "同步技能引用路径");
                    value.path = actual;
                    changed = true;
                }
                if (graph?.RootSet != null)
                {
                    foreach (var action in graph.RootSet.Actions)
                    {
                        Check(action.derivedSkill?.skillBinding, action.Uid, action.ClassName == "TriggerDerivedSkill");
                        Check(action.cooldownModify?.targetSkill, action.Uid, action.ClassName == "ModifySkillCooldown" &&
                            action.cooldownModify?.scope == SkillCooldownModifySettings.Scope.SpecificSkill && action.cooldownModify.targetSourceId <= 0);
                    }
                    foreach (var handler in graph.RootSet.Handlers)
                        foreach (var binding in handler.skillFilter?.skills ?? Array.Empty<SkillGraphBinding>())
                            Check(binding, handler.Uid, handler.ClassName == "TriggerSkill" && handler.skillFilter.matchMode == TriggerSkillFilterSettings.MatchMode.SpecificSkills);
                }
                if (asset is PassiveConditionAsset condition)
                    foreach (var binding in condition.allowedSkills ?? Array.Empty<SkillGraphBinding>()) Check(binding, "来源技能", condition.filterSourceSkills);
                // RootSet's typed action and handler bindings above also enforce required inputs.
                // Additional serialized fields on game-defined graph types may mount passive or active skills.
                if (graph && SyncGraphFields(graph, errors)) changed = true;
                if (!changed) continue;
                graph?.InvalidateCompiledGraph();
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
        }

        private static bool HasExtraSkillBindingFields(Type graphType)
        {
            if (hasExtraSkillBindingFields.TryGetValue(graphType, out bool result)) return result;

            result = ContainsBindingFields(graphType, typeof(GraphObject), new HashSet<Type>());
            hasExtraSkillBindingFields.Add(graphType, result);
            return result;
        }

        private static bool ContainsBindingFields(Type type, Type lastType, HashSet<Type> visited)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (; type != null && visited.Add(type); type = type.BaseType)
            {
                foreach (var field in type.GetFields(flags))
                {
                    if (type == typeof(GraphObject) && field.Name == nameof(GraphObject.RootSet)) continue;
                    if (field.IsNotSerialized || field.IsInitOnly) continue;
                    bool managedReference = field.IsDefined(typeof(SerializeReference), false);
                    if (!field.IsPublic && !managedReference && !field.IsDefined(typeof(SerializeField), false)) continue;
                    if (managedReference) return true;

                    var fieldType = field.FieldType;
                    while (fieldType.IsArray || fieldType.IsGenericType && fieldType.GetGenericTypeDefinition() == typeof(List<>))
                        fieldType = fieldType.IsArray ? fieldType.GetElementType() : fieldType.GetGenericArguments()[0];

                    if (typeof(SkillAssetBinding).IsAssignableFrom(fieldType)) return true;
                    if (fieldType.IsPrimitive || fieldType.IsEnum || fieldType == typeof(string) ||
                        typeof(UnityEngine.Object).IsAssignableFrom(fieldType) || !fieldType.IsSerializable) continue;

                    var fieldNamespace = fieldType.Namespace;
                    if (fieldNamespace == "System" || fieldNamespace?.StartsWith("System.", StringComparison.Ordinal) == true ||
                        fieldNamespace == "UnityEngine" || fieldNamespace?.StartsWith("UnityEngine.", StringComparison.Ordinal) == true) continue;

                    if (ContainsBindingFields(fieldType, null, visited)) return true;
                }

                if (type == lastType) break;
            }
            return false;
        }

        private static bool SyncGraphFields(GraphObject graph, List<string> errors)
        {
            if (!HasExtraSkillBindingFields(graph.GetType())) return false;

            using var serialized = new SerializedObject(graph);
            using var field = serialized.GetIterator();
            bool changed = false, descend = true;
            var visited = new HashSet<long>();
            while (field.Next(descend))
            {
                descend = field.propertyType == SerializedPropertyType.Generic ||
                    field.propertyType == SerializedPropertyType.ManagedReference && visited.Add(field.managedReferenceId);
                if (field.depth == 0 && field.name == nameof(GraphObject.RootSet)) { descend = false; continue; }
                if (field.isArray || field.propertyType != SerializedPropertyType.Generic) continue;
                SkillAssetBinding value = field.type switch {
                    nameof(SkillPassiveBinding) => new SkillPassiveBinding(),
                    nameof(SkillGraphBinding) => new SkillGraphBinding(),
                    _ => null
                };
                if (value == null) continue;
                descend = false;
                var path = field.FindPropertyRelative("path");
                value.path = path.stringValue;
                value.guid = field.FindPropertyRelative("guid").stringValue;
                if (!value.HasValue) continue;
                var target = Resolve(value);
                if (!target)
                {
                    errors?.Add($"{AssetDatabase.GetAssetPath(graph)} · {field.propertyPath}：引用失效（{value.path} / {value.guid}）");
                    continue;
                }
                string actual = AssetDatabase.GetAssetPath(target);
                if (actual == value.path) continue;
                path.stringValue = actual;
                changed = true;
            }
            if (changed) serialized.ApplyModifiedProperties();
            return changed;
        }

        internal static void CheckBuild()
        {
            var errors = new List<string>();
            SyncAllBindings(errors);
            if (errors.Count != 0) throw new BuildFailedException(string.Join("\n", errors));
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
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
            {
                ScheduleSync();
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            SyncAllBindings();
        }
    }

    internal sealed class PassiveBindingPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (moved.Length != 0) SkillPassiveField.ScheduleSync();
        }
    }
}
