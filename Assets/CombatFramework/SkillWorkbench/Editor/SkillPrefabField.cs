using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    internal static class SkillPrefabField
    {
        private const string InstantiateHelp = "选择或拖入 Assets/Resources/ 下的预制体资产。节点底层仅保存路径与 GUID，界面始终以 Prefab 资产对象显示。";
        private static readonly HashSet<UnityEngine.Object> pendingSaves = new HashSet<UnityEngine.Object>();
        private static bool syncing;

        internal static GameObject Resolve(SkillPrefabBinding binding) =>
            Resolve(binding, out _, out _);

        internal static GameObject Resolve(SkillPrefabBinding binding, out bool missing, out string missingMessage)
        {
            missing = false;
            missingMessage = null;
            if (binding == null) return null;

            if (!string.IsNullOrEmpty(binding.guid))
            {
                if (TryResolveByGuid(binding.guid, out _, out var prefab))
                    return prefab;
                missing = true;
                missingMessage = $"原预制体资产已缺失（GUID: {binding.guid}，记录路径：{binding.path}）。即使原路径存在同名新资产也不会自动误绑。";
                return null;
            }

            if (string.IsNullOrWhiteSpace(binding.path)) return null;
            var legacy = LoadLegacyPrefabByPath(binding.path);
            if (legacy) return legacy;

            missing = true;
            missingMessage = "找不到预制体：" + binding.path;
            return null;
        }

        private static GameObject LoadLegacyPrefabByPath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return null;
            string p = rawPath.Replace('\\', '/');
            var direct = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (direct) return direct;
            if (!p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                direct = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/" + p);
                if (direct) return direct;
            }
            return null;
        }

        internal static string NameOf(SkillPrefabBinding binding)
        {
            var prefab = Resolve(binding);
            if (prefab) return prefab.name;
            return !string.IsNullOrWhiteSpace(binding?.path)
                ? Path.GetFileNameWithoutExtension(binding.path)
                : "";
        }

        internal static string AssetPathOf(SkillPrefabBinding binding)
        {
            var prefab = Resolve(binding);
            if (prefab) return AssetDatabase.GetAssetPath(prefab);
            return binding?.path ?? "";
        }

        internal static float DefaultDuration(GameObject prefab) =>
            prefab ? SkillEffectCatchUp.EstimateDuration(prefab, out _) : 0f;

        internal static float DefaultDuration(SkillPrefabBinding binding) =>
            DefaultDuration(Resolve(binding));

        internal static bool TimelineInfo(Action action, GraphObject graph, out string fxName, out float seconds)
        {
            fxName = "";
            seconds = 0f;
            if (action != null && action.ClassName == "AreaWarning")
            {
                var warnPrefab = Resolve(EffectiveInstantiateBinding(action));
                fxName = warnPrefab ? warnPrefab.name : "范围预警";
                seconds = AreaWarningAction.DurationFor(action);
                return seconds > 0f;
            }
            if (action == null || action.ClassName != "OriginalSkillVisual" ||
                SkillWorkbench.IsSourceTime(action) || SkillProjectile.IsLaunch(action))
                return false;
            int stage = action.IntValues.ElementAtOrDefault(0);
            if (stage != 1 && stage != 2 && stage != 6) return false;
            var cue = OriginalSkillVisualAction.EffectFor(action, graph as OriginalSkillGraph);
            var prefab = Resolve(cue?.prefabBinding);
            if (!prefab) return false;
            fxName = prefab.name;
            seconds = cue.duration > 0f ? cue.duration : DefaultDuration(prefab);
            return seconds > 0f;
        }

        internal static BoxCollider ResolveBoneHitboxCollider(SkillBoneHitbox settings, out GameObject prefab)
        {
            prefab = Resolve(settings?.prefabBinding);
            if (!prefab || settings == null || !settings.hasBox) return null;
            Transform target = string.IsNullOrEmpty(settings.boxRelativePath)
                ? prefab.transform
                : prefab.transform.Find(settings.boxRelativePath);
            return target ? target.GetComponent<BoxCollider>() : null;
        }

        internal static void ConfigureBoneHitbox(SkillBoneHitbox settings, GameObject prefab, BoxCollider box)
        {
            if (settings == null) return;
            if (!prefab)
            {
                settings.prefabBinding = new SkillPrefabBinding();
                settings.ClearBox();
                return;
            }
            if (TryBuildBinding(prefab, out var binding, out _, requireResources: false))
                settings.prefabBinding = binding;
            settings.prefabRootName = prefab.name;
            if (!box)
            {
                settings.ClearBox();
                return;
            }
            string rel = box.transform == prefab.transform
                ? ""
                : SkillBoneHitbox.RelativePath(prefab.transform, box.transform);
            if (rel == null)
            {
                settings.ClearBox();
                return;
            }
            settings.boxRelativePath = rel;
            settings.boxSize = box.size;
            settings.hasBox = true;
        }

        internal static bool TryResolveByGuid(string guid, out string assetPath, out GameObject prefab)
        {
            assetPath = null;
            prefab = null;
            if (string.IsNullOrEmpty(guid)) return false;
            string candidate = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate)) return false;
            string actualGuid = AssetDatabase.AssetPathToGUID(candidate, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (!string.Equals(actualGuid, guid, StringComparison.OrdinalIgnoreCase)) return false;
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(candidate);
            if (!prefab) return false;
            assetPath = candidate;
            return true;
        }

        internal static bool IsValidRuntimePrefabPath(string path) =>
            GameSkillContentEditor.IsResourcePath(path) &&
            path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
            !path.Contains('#') &&
            !path.Contains("//");

        internal static bool TryBuildBinding(GameObject prefab, out SkillPrefabBinding binding, out string error, bool requireResources = true)
        {
            binding = null;
            if (!prefab)
            {
                binding = new SkillPrefabBinding();
                error = null;
                return true;
            }
            GameObject asset = PrefabUtility.IsPartOfPrefabAsset(prefab)
                ? prefab.transform.root.gameObject
                : PrefabUtility.GetCorrespondingObjectFromSource(prefab) ?? prefab;
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                error = "请选择 Project 中的独立 Prefab 预制体资产。";
                return false;
            }
            if (requireResources && path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "运行时表现预制体不能放在 Editor 目录下。";
                return false;
            }
            if (requireResources && !IsValidRuntimePrefabPath(path))
            {
                error = "技能表现预制体必须存放在顶层 Assets/Resources/ 目录下。";
                return false;
            }
            string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
            if (string.IsNullOrEmpty(guid))
            {
                error = "无法读取预制体资产的 GUID：" + path;
                return false;
            }
            binding = new SkillPrefabBinding { path = path, guid = guid };
            error = null;
            return true;
        }

        internal static SkillPrefabBinding FromPrefab(GameObject prefab, bool requireResources = true)
        {
            if (!prefab) return new SkillPrefabBinding();
            if (TryBuildBinding(prefab, out var binding, out string error, requireResources))
                return binding;
            throw new InvalidOperationException(error + " (" + AssetDatabase.GetAssetPath(prefab) + ")");
        }

        internal static SkillPrefabBinding Draw(
            string label,
            SkillPrefabBinding currentBinding,
            string help,
            out bool changed,
            out GameObject pickedPrefab,
            bool requireResources = true)
        {
            changed = false;
            var current = Resolve(currentBinding, out bool missing, out string missingMessage);
            pickedPrefab = current;
            var picked = (GameObject)SkillFieldHelp.ObjectField(label, current, typeof(GameObject), false, help);
            var result = currentBinding?.Copy() ?? new SkillPrefabBinding();
            if (picked != current)
            {
                if (!picked)
                {
                    result = new SkillPrefabBinding();
                    pickedPrefab = null;
                    changed = true;
                    GUI.changed = true;
                }
                else if (TryBuildBinding(picked, out var next, out string error, requireResources))
                {
                    result = next;
                    pickedPrefab = Resolve(next);
                    changed = true;
                    GUI.changed = true;
                }
                else
                {
                    EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
                }
                Resolve(result, out missing, out missingMessage);
            }

            if (missing)
            {
                EditorGUILayout.HelpBox(missingMessage, MessageType.Warning);
                if (GUI.enabled && GUILayout.Button("清除失效引用"))
                {
                    result = new SkillPrefabBinding();
                    pickedPrefab = null;
                    changed = true;
                    GUI.changed = true;
                }
            }
            return result;
        }

        internal static float DrawDurationWithReset(string label, float duration, SkillPrefabBinding prefabBinding, string help)
        {
            float next;
            using (new EditorGUILayout.HorizontalScope())
            {
                next = Mathf.Max(0f, SkillFieldHelp.FloatField(label, duration, help));
                var prefab = Resolve(prefabBinding);
                using (new EditorGUI.DisabledScope(!GUI.enabled || !prefab))
                {
                    if (GUILayout.Button(new GUIContent("重置辅助时间", "根据当前绑定的特效 Prefab 重新计算默认辅助销毁时长。"), GUILayout.Width(92)))
                    {
                        GUI.FocusControl(null);
                        next = DefaultDuration(prefab);
                        GUI.changed = true;
                    }
                }
            }
            return next;
        }

        internal static void DrawInstantiate(Action action, Action<System.Action> applyChange) =>
            DrawActionPrefab(action, applyChange, "预制体", InstantiateHelp);

        internal static void DrawActionPrefab(Action action, Action<System.Action> applyChange, string label, string help)
        {
            if (action == null) return;
            var effectiveBinding = EffectiveInstantiateBinding(action);
            var current = Resolve(effectiveBinding, out bool missing, out string missingMessage);
            var picked = (GameObject)SkillFieldHelp.ObjectField(label, current, typeof(GameObject), false, string.IsNullOrEmpty(help) ? InstantiateHelp : help);
            if (picked != current)
            {
                if (!picked)
                {
                    applyChange(() => ClearInstantiateBinding(action));
                }
                else if (TryBuildBinding(picked, out var next, out string error, requireResources: true))
                {
                    applyChange(() => ApplyInstantiateBinding(action, next));
                }
                else
                {
                    EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
                }
                effectiveBinding = EffectiveInstantiateBinding(action);
                Resolve(effectiveBinding, out missing, out missingMessage);
            }

            if (missing)
            {
                EditorGUILayout.HelpBox(missingMessage, MessageType.Warning);
                if (GUILayout.Button("清除失效引用"))
                    applyChange(() => ClearInstantiateBinding(action));
            }
        }

        private static SkillPrefabBinding EffectiveInstantiateBinding(Action action)
        {
            if (action.prefabBinding != null && (!string.IsNullOrEmpty(action.prefabBinding.guid) || !string.IsNullOrEmpty(action.prefabBinding.path)))
                return action.prefabBinding;
            string legacyPath = action.StringValues.Count > 0 ? action.StringValues[0] : "";
            return string.IsNullOrWhiteSpace(legacyPath)
                ? new SkillPrefabBinding()
                : new SkillPrefabBinding { path = legacyPath };
        }

        internal static void ApplyInstantiateBinding(Action action, SkillPrefabBinding binding)
        {
            action.prefabBinding = binding?.Copy();
            while (action.StringValues.Count <= 0) action.StringValues.Add("");
            action.StringValues[0] = binding?.path ?? "";
        }

        internal static void ClearInstantiateBinding(Action action)
        {
            action.prefabBinding = null;
            if (action.StringValues.Count > 0) action.StringValues[0] = "";
        }

        internal static void DrawBuffVfx(OverTimeEffectObject db, OverTimeEffect effect)
        {
            if (!db || effect == null) return;
            var field = effect.FindCustomField("vfx");
            SkillPrefabBinding currentBinding = null;
            if (field != null)
            {
                if (field.loadMethod == LoadMethod.DirectReference && field.value is GameObject directGo)
                {
                    TryBuildBinding(directGo, out currentBinding, out _, requireResources: false);
                }
                else
                {
                    currentBinding = new SkillPrefabBinding { path = field.loadPath ?? "", guid = field.assetGuid ?? "" };
                }
            }
            var next = Draw("持续表现特效 Prefab", currentBinding,
                "角色持有该状态期间挂载在胸口播放的持续特效。状态移除时淡出并自动归还引用；留空则不播放持续特效。",
                out bool changed, out _, requireResources: true);
            if (!changed) return;

            Undo.RegisterCompleteObjectUndo(db, "修改状态表现特效");
            if (next.HasValue)
            {
                if (field == null)
                {
                    field = new CustomField { key = "vfx" };
                    effect.mCustomField.Add(field);
                }
                field.loadMethod = LoadMethod.Custom;
                field.loadPath = next.path;
                field.assetGuid = next.guid;
                field.value = null;
            }
            else if (field != null)
            {
                field.loadMethod = LoadMethod.Custom;
                field.loadPath = "";
                field.assetGuid = "";
                field.value = null;
            }
            db.GenerateUniqueHash();
            EditorUtility.SetDirty(db);
        }

        private static bool SyncBinding(ref SkillPrefabBinding binding)
        {
            if (binding == null || string.IsNullOrEmpty(binding.guid)) return false;
            if (!TryResolveByGuid(binding.guid, out string latestPath, out _)) return false;
            if (string.Equals(binding.path, latestPath, StringComparison.Ordinal)) return false;
            binding.path = latestPath;
            return true;
        }

        private static bool SyncProjectile(SkillProjectile shot)
        {
            if (shot == null) return false;
            bool changed = false;
            changed |= SyncBinding(ref shot.prefabBinding);
            changed |= SyncBinding(ref shot.trailBinding);
            changed |= SyncBinding(ref shot.impactBinding);
            return changed;
        }

        internal static bool SyncGraph(GraphObject graph)
        {
            if (!graph) return false;
            bool changed = false;
            if (graph is OriginalSkillGraph original)
            {
                changed |= SyncBinding(ref original.castEffectBinding);
                changed |= SyncBinding(ref original.weaponEffectBinding);
                changed |= SyncBinding(ref original.projectileBinding);
                changed |= SyncBinding(ref original.tailBinding);
                changed |= SyncBinding(ref original.impactBinding);
                changed |= SyncBinding(ref original.previewEnemyBinding);
                if (original.effects != null)
                {
                    for (int i = 0; i < original.effects.Length; i++)
                    {
                        if (original.effects[i] != null)
                            changed |= SyncBinding(ref original.effects[i].prefabBinding);
                    }
                }
            }
            if (graph.RootSet?.Actions != null)
            {
                foreach (var action in graph.RootSet.Actions)
                {
                    if (action == null) continue;
                    if (action.ClassName is "CinemachineTrack" or "LinkEffect")
                        changed |= SyncBinding(ref action.prefabBinding);
                    if ((action.ClassName == "Instantiate" || action.ClassName == "AreaWarning") && action.prefabBinding != null && !string.IsNullOrEmpty(action.prefabBinding.guid))
                    {
                        if (TryResolveByGuid(action.prefabBinding.guid, out string latestPath, out _))
                        {
                            string recorded = action.StringValues.Count > 0 ? action.StringValues[0] : "";
                            if (!string.Equals(action.prefabBinding.path, latestPath, StringComparison.Ordinal) ||
                                !string.Equals(recorded, latestPath, StringComparison.Ordinal))
                            {
                                action.prefabBinding.path = latestPath;
                                while (action.StringValues.Count <= 0) action.StringValues.Add("");
                                action.StringValues[0] = latestPath;
                                changed = true;
                            }
                        }
                    }
                    if (action.visualEffect != null)
                        changed |= SyncBinding(ref action.visualEffect.prefabBinding);
                    changed |= SyncProjectile(action.projectile);
                    if (action.projectileOverrides != null)
                        changed |= SyncProjectile(action.projectileOverrides);
                    if (action.boneHitbox != null)
                    {
                        if (SyncBinding(ref action.boneHitbox.prefabBinding) &&
                            TryResolveByGuid(action.boneHitbox.prefabBinding.guid, out _, out var boxPrefab) && boxPrefab)
                        {
                            action.boneHitbox.prefabRootName = boxPrefab.name;
                            changed = true;
                        }
                    }
                    if (action.socketBake != null)
                        changed |= SyncBinding(ref action.socketBake.referenceRigBinding);
                }
            }
            return changed;
        }

        internal static void SyncAllBindings(bool saveImmediately = false)
        {
            if (syncing) return;
            syncing = true;
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(assetPath);
                    if (!SyncGraph(graph)) continue;
                    graph.InvalidateCompiledGraph();
                    MarkModified(graph, saveImmediately);
                }

                foreach (var guid in AssetDatabase.FindAssets("t:SkillProjectileSnap", new[] { "Assets" }))
                {
                    var snap = AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!snap || !SyncProjectile(snap.settings)) continue;
                    MarkModified(snap, saveImmediately);
                }

                foreach (var guid in AssetDatabase.FindAssets("t:SkillLibraryCharacter", new[] { "Assets" }))
                {
                    var role = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!role || !SyncBinding(ref role.enemyPreviewModelBinding)) continue;
                    MarkModified(role, saveImmediately);
                }

                foreach (var guid in AssetDatabase.FindAssets("t:OverTimeEffectObject", new[] { "Assets" }))
                {
                    var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!db) continue;
                    bool dbChanged = false;
                    foreach (var effect in db.overTimeEffects)
                    {
                        if (effect?.mCustomField == null) continue;
                        foreach (var field in effect.mCustomField)
                        {
                            if (field == null || string.IsNullOrEmpty(field.assetGuid)) continue;
                            if (!TryResolveByGuid(field.assetGuid, out string latestPath, out _)) continue;
                            if (string.Equals(field.loadPath, latestPath, StringComparison.Ordinal)) continue;
                            field.loadPath = latestPath;
                            dbChanged = true;
                        }
                    }
                    if (!dbChanged) continue;
                    db.GenerateUniqueHash();
                    MarkModified(db, saveImmediately);
                }

                foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
                {
                    string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                    if (!prefab) continue;
                    var damages = prefab.GetComponentsInChildren<CombatDamage>(true);
                    if (damages.Length == 0) continue;
                    bool prefabChanged = false;
                    foreach (var damage in damages)
                    {
                        prefabChanged |= SyncBinding(ref damage.ExhaustedPrefabBinding);
                        prefabChanged |= SyncBinding(ref damage.HitGroundEffectPrefabBinding);
                        prefabChanged |= SyncBinding(ref damage.HitTargetEffectPrefabBinding);
                    }
                    if (prefabChanged)
                    {
                        EditorUtility.SetDirty(prefab);
                        if (saveImmediately) PrefabUtility.SavePrefabAsset(prefab);
                        else QueueSave(prefab);
                    }
                }

                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var loadedScene = SceneManager.GetSceneAt(i);
                    if (!loadedScene.IsValid() || !loadedScene.isLoaded) continue;
                    if (SyncSceneCombatDamages(loadedScene) && saveImmediately && !Application.isPlaying)
                        EditorSceneManager.SaveScene(loadedScene);
                }
            }
            finally
            {
                syncing = false;
            }
        }

        private static bool SyncSceneCombatDamages(Scene scene)
        {
            bool changed = false;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var damage in root.GetComponentsInChildren<CombatDamage>(true))
                {
                    bool itemChanged = false;
                    itemChanged |= SyncBinding(ref damage.ExhaustedPrefabBinding);
                    itemChanged |= SyncBinding(ref damage.HitGroundEffectPrefabBinding);
                    itemChanged |= SyncBinding(ref damage.HitTargetEffectPrefabBinding);
                    if (!itemChanged) continue;
                    EditorUtility.SetDirty(damage);
                    changed = true;
                }
            }
            if (changed) EditorSceneManager.MarkSceneDirty(scene);
            return changed;
        }

        private static void MarkModified(UnityEngine.Object asset, bool saveImmediately)
        {
            EditorUtility.SetDirty(asset);
            if (saveImmediately) AssetDatabase.SaveAssetIfDirty(asset);
            else QueueSave(asset);
        }

        private static void QueueSave(UnityEngine.Object asset)
        {
            if (!asset) return;
            bool schedule = pendingSaves.Count == 0;
            pendingSaves.Add(asset);
            if (!schedule) return;
            EditorApplication.delayCall += FlushPendingSaves;
        }

        private static void FlushPendingSaves()
        {
            if (pendingSaves.Count == 0) return;
            var items = pendingSaves.ToArray();
            pendingSaves.Clear();
            foreach (var item in items)
            {
                if (!item) continue;
                if (item is GameObject go && PrefabUtility.IsPartOfPrefabAsset(go))
                    PrefabUtility.SavePrefabAsset(go);
                else
                    AssetDatabase.SaveAssetIfDirty(item);
            }
        }

        internal static void CheckBuild()
        {
            SyncAllBindings(saveImmediately: true);
            var errors = new List<string>();

            void ValidateRuntimeBinding(string ownerLabel, SkillPrefabBinding binding)
            {
                if (binding == null || (string.IsNullOrEmpty(binding.guid) && string.IsNullOrWhiteSpace(binding.path)))
                    return;
                if (!string.IsNullOrEmpty(binding.guid))
                {
                    if (!TryResolveByGuid(binding.guid, out string resolvedPath, out _))
                    {
                        errors.Add($"{ownerLabel} 引用的预制体已缺失或 GUID 不匹配（GUID: {binding.guid}，记录路径: {binding.path}）");
                        return;
                    }
                    if (!IsValidRuntimePrefabPath(resolvedPath) || !string.Equals(binding.path, resolvedPath, StringComparison.Ordinal))
                        errors.Add($"{ownerLabel} 引用的预制体不在顶层 Assets/Resources/ 下或路径未同步（记录: {binding.path}，实际: {resolvedPath}）");
                    return;
                }
                if (!IsValidRuntimePrefabPath(binding.path) || !AssetDatabase.LoadAssetAtPath<GameObject>(binding.path))
                    errors.Add($"{ownerLabel} 使用了无效或缺失的预制体路径：{binding.path}");
            }

            void ValidateProjectile(string ownerLabel, SkillProjectile shot)
            {
                if (shot == null) return;
                ValidateRuntimeBinding(ownerLabel + " · 飞行特效", shot.prefabBinding);
                ValidateRuntimeBinding(ownerLabel + " · 拖尾特效", shot.trailBinding);
                ValidateRuntimeBinding(ownerLabel + " · 命中特效", shot.impactBinding);
            }

            foreach (var guid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets/Resources" }))
            {
                string graphPath = AssetDatabase.GUIDToAssetPath(guid);
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(graphPath);
                if (!graph) continue;
                if (graph is OriginalSkillGraph original)
                {
                    ValidateRuntimeBinding($"{graphPath} · castEffect", original.castEffectBinding);
                    ValidateRuntimeBinding($"{graphPath} · weaponEffect", original.weaponEffectBinding);
                    ValidateRuntimeBinding($"{graphPath} · projectile", original.projectileBinding);
                    ValidateRuntimeBinding($"{graphPath} · tail", original.tailBinding);
                    ValidateRuntimeBinding($"{graphPath} · impact", original.impactBinding);
                    ValidateRuntimeBinding($"{graphPath} · previewEnemy", original.previewEnemyBinding);
                    if (original.effects != null)
                    {
                        for (int i = 0; i < original.effects.Length; i++)
                        {
                            if (original.effects[i] != null)
                                ValidateRuntimeBinding($"{graphPath} · effects[{i}]", original.effects[i].prefabBinding);
                        }
                    }
                }
                if (graph.RootSet?.Actions == null) continue;
                foreach (var action in graph.RootSet.Actions)
                {
                    if (action == null) continue;
                    string nodeLabel = $"{graphPath} · {action.Uid}";
                    if (action.ClassName == "CinemachineTrack")
                        ValidateRuntimeBinding(nodeLabel + " · 虚拟相机", action.prefabBinding);
                    if (action.ClassName == "LinkEffect")
                        ValidateRuntimeBinding(nodeLabel + " · 链接特效", action.prefabBinding);
                    if (action.ClassName == "Instantiate" || action.ClassName == "AreaWarning")
                        ValidateRuntimeBinding(nodeLabel + " · " + action.ClassName, EffectiveInstantiateBinding(action));
                    if (action.visualEffect != null)
                        ValidateRuntimeBinding(nodeLabel + " · 特效", action.visualEffect.prefabBinding);
                    if (!action.projectileSnap)
                        ValidateProjectile(nodeLabel + " · 节点内投射物", action.projectile);
                    if (action.projectileOverrides != null)
                    {
                        if (action.OverridesProjectileField(SkillProjectile.Field.Prefab))
                            ValidateRuntimeBinding(nodeLabel + " · 复写飞行特效", action.projectileOverrides.prefabBinding);
                        if (action.OverridesProjectileField(SkillProjectile.Field.Trail))
                            ValidateRuntimeBinding(nodeLabel + " · 复写拖尾特效", action.projectileOverrides.trailBinding);
                        if (action.OverridesProjectileField(SkillProjectile.Field.Impact))
                            ValidateRuntimeBinding(nodeLabel + " · 复写命中特效", action.projectileOverrides.impactBinding);
                    }
                }
            }

            foreach (var guid in AssetDatabase.FindAssets("t:SkillProjectileSnap", new[] { "Assets/Resources" }))
            {
                string snapPath = AssetDatabase.GUIDToAssetPath(guid);
                var snap = AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(snapPath);
                if (snap) ValidateProjectile(snapPath, snap.settings);
            }

            foreach (var guid in AssetDatabase.FindAssets("t:SkillLibraryCharacter", new[] { "Assets/Resources" }))
            {
                string rolePath = AssetDatabase.GUIDToAssetPath(guid);
                var role = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(rolePath);
                if (role) ValidateRuntimeBinding(rolePath + " · 敌位预览模型", role.enemyPreviewModelBinding);
            }

            foreach (var guid in AssetDatabase.FindAssets("t:OverTimeEffectObject", new[] { "Assets/Resources" }))
            {
                string dbPath = AssetDatabase.GUIDToAssetPath(guid);
                var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(dbPath);
                if (!db) continue;
                foreach (var effect in db.overTimeEffects)
                {
                    if (effect != null && effect.iconLoadMethod != LoadMethod.DirectReference && !string.IsNullOrWhiteSpace(effect.iconPath))
                    {
                        string iconAssetPath = effect.iconPath.Replace('\\', '/');
                        if (iconAssetPath.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
                            iconAssetPath = "Assets/" + iconAssetPath;
                        if (!effect.TryGetIconAddress(out _) || !AssetDatabase.LoadAssetAtPath<Texture>(iconAssetPath))
                            errors.Add($"{dbPath} · {effect.uid} · icon 使用了无效或缺失的贴图路径：{effect.iconPath}");
                    }

                    var field = effect?.FindCustomField("vfx");
                    if (field == null) continue;
                    if (field.loadMethod == LoadMethod.DirectReference && field.value != null)
                    {
                        errors.Add($"{dbPath} · {effect.uid} 的 vfx 仍在使用 DirectReference 直接引用，请在状态页保存为路径绑定。");
                        continue;
                    }
                    if (!string.IsNullOrEmpty(field.assetGuid) || !string.IsNullOrWhiteSpace(field.loadPath))
                        ValidateRuntimeBinding($"{dbPath} · {effect.uid} · vfx",
                            new SkillPrefabBinding { path = field.loadPath, guid = field.assetGuid });
                }
            }

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (!prefab) continue;
                foreach (var damage in prefab.GetComponentsInChildren<CombatDamage>(true))
                {
                    string dmgLabel = $"{prefabPath} · {damage.name}";
                    ValidateRuntimeBinding(dmgLabel + " · ExhaustedPrefab", damage.ExhaustedPrefabBinding);
                    ValidateRuntimeBinding(dmgLabel + " · HitGroundEffectPrefab", damage.HitGroundEffectPrefabBinding);
                    ValidateRuntimeBinding(dmgLabel + " · HitTargetEffectPrefab", damage.HitTargetEffectPrefabBinding);
                }
            }

            void ValidateSceneCombatDamages(Scene scene, string scenePath)
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var damage in root.GetComponentsInChildren<CombatDamage>(true))
                    {
                        string dmgLabel = $"{scenePath} · {damage.name}";
                        ValidateRuntimeBinding(dmgLabel + " · ExhaustedPrefab", damage.ExhaustedPrefabBinding);
                        ValidateRuntimeBinding(dmgLabel + " · HitGroundEffectPrefab", damage.HitGroundEffectPrefabBinding);
                        ValidateRuntimeBinding(dmgLabel + " · HitTargetEffectPrefab", damage.HitTargetEffectPrefabBinding);
                    }
                }
            }

            var scenePathsToCheck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var buildScene in EditorBuildSettings.scenes)
                if (buildScene != null && buildScene.enabled && !string.IsNullOrEmpty(buildScene.path))
                    scenePathsToCheck.Add(buildScene.path);
            if (GameSkillPaths.Current && GameSkillPaths.Current.previewScene)
            {
                string previewPath = AssetDatabase.GetAssetPath(GameSkillPaths.Current.previewScene);
                if (!string.IsNullOrEmpty(previewPath))
                    scenePathsToCheck.Add(previewPath);
            }

            foreach (string scenePath in scenePathsToCheck)
            {
                if (!File.Exists(scenePath)) continue;
                var existing = SceneManager.GetSceneByPath(scenePath);
                if (existing.IsValid() && existing.isLoaded)
                {
                    ValidateSceneCombatDamages(existing, scenePath);
                    continue;
                }
                if (EditorApplication.isPlayingOrWillChangePlaymode) continue;
                var opened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                try
                {
                    if (SyncSceneCombatDamages(opened))
                        EditorSceneManager.SaveScene(opened);
                    ValidateSceneCombatDamages(opened, scenePath);
                }
                finally
                {
                    EditorSceneManager.CloseScene(opened, true);
                }
            }

            if (errors.Count > 0)
                throw new BuildFailedException("技能表现 Prefab 资源校验未通过：\n" + string.Join("\n", errors));
        }

        public static void ResaveSkillAssets()
        {
            SkillAnimationClipField.SyncAllBindings(saveImmediately: true);
            foreach (var guid in AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
            {
                var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (graph) EditorUtility.SetDirty(graph);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:SkillProjectileSnap", new[] { "Assets" }))
            {
                var snap = AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(AssetDatabase.GUIDToAssetPath(guid));
                if (snap) EditorUtility.SetDirty(snap);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:SkillLibraryCharacter", new[] { "Assets" }))
            {
                var role = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(guid));
                if (role) EditorUtility.SetDirty(role);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:OverTimeEffectObject", new[] { "Assets" }))
            {
                var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (db) EditorUtility.SetDirty(db);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (!prefab || prefab.GetComponentsInChildren<CombatDamage>(true).Length == 0) continue;
                EditorUtility.SetDirty(prefab);
                PrefabUtility.SavePrefabAsset(prefab);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("SKILL_PREFAB_RESAVE PASS");
        }
    }

    internal sealed class SkillPrefabAssetPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            bool hasMoves = (movedAssets != null && movedAssets.Length > 0) ||
                            (movedFromAssetPaths != null && movedFromAssetPaths.Length > 0);
            bool hasPrefabImports = importedAssets != null &&
                                    importedAssets.Any(path => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase));
            if (!hasMoves && !hasPrefabImports) return;
            SkillPrefabField.SyncAllBindings();
        }
    }
}
