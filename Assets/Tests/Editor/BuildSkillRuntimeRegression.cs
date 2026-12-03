using System;
using System.IO;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WhiteFog.Tests
{
    // Batch entry. -regressionSkill is a projectile skill asset path and -regressionPlayer is the output .exe.
    public static class BuildSkillRuntimeRegression
    {
        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the Player regression build in batch mode.");
            var skill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(RegressionArguments.Get("-regressionSkill"));
            var profile = GameSkillPaths.Current;
            if (!skill || !profile) throw new InvalidOperationException("Missing skill or active game profile.");
            var shot = skill.RootSet.Actions.Where(node => node.ClassName == "Projectile")
                .Select(node => node.projectileSnap)
                .FirstOrDefault(snap => snap && snap.settings?.prefabBinding?.HasValue == true && snap.settings?.trailBinding?.HasValue == true);
            if (!shot) throw new InvalidOperationException("The test skill needs a projectile with both a flight effect and a trail.");

            SkillAnimationClipField.SyncAllBindings(saveImmediately: true);
            VerifyPreloadedAssetsCheck(profile);
            VerifyAudioEditorPipeline();
            VerifyPrefabEditorPipeline();
            VerifyAnimationClipEditorPipeline();
            VerifyZeroPresentationDependencies();

            string playerPath = RegressionArguments.Get("-regressionPlayer");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var test = new GameObject("Skill runtime regression").AddComponent<SkillRuntimeRegression>();
            test.skill = skill;
            test.legacyLoaderPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                AssetDatabase.GUIDToAssetPath("f71070f623a62814c8245fd20066533f"));
            test.skillAddress = AssetDatabase.GetAssetPath(skill);
            test.iconAddress = AssetDatabase.GetDependencies(test.skillAddress, true).First(path =>
                path.Contains("/Resources/") && AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(Texture2D));
            test.projectile = shot;
            test.boltPrefabName = SkillPrefabField.NameOf(shot.settings.prefabBinding);
            test.trailPrefabName = SkillPrefabField.NameOf(shot.settings.trailBinding);
            test.impactPrefabName = SkillPrefabField.NameOf(shot.settings.impactBinding);
            test.casterUid = profile.friendlyUid;
            test.targetUid = profile.enemyUid;

            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/SkillRuntimeRegressionScene.unity");
            string soundPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionHitSound.wav");
            string lateSoundPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionLateSound.wav");
            string prefabAPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionResidueA.prefab");
            string prefabBPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionResidueB.prefab");
            string coldPrefabPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionColdTimeout.prefab");
            string meleeSkillPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionMelee.asset");
            string meleeClipPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionMeleeSlash.anim");
            string meleeClipBPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionAltSlash.anim");
            string meleeRigPath = AssetDatabase.GenerateUniqueAssetPath("Assets/SkillRegressionMeleeRig.prefab");
            string modelRigPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionModelRig.prefab");
            string hitSound = AssetDatabase.GUIDToAssetPath("52040f88281710544afda0111f66a70c");
            string sourcePrefabA = shot.settings.prefabBinding.path;
            string sourcePrefabB = shot.settings.trailBinding.path;
            if (!AssetDatabase.CopyAsset(hitSound, soundPath) || !AssetDatabase.CopyAsset(hitSound, lateSoundPath))
                throw new InvalidOperationException("Could not stage the MCC hit sounds for the Player regression.");
            if (!AssetDatabase.CopyAsset(sourcePrefabA, prefabAPath) ||
                !AssetDatabase.CopyAsset(sourcePrefabB, prefabBPath) ||
                !AssetDatabase.CopyAsset(sourcePrefabA, coldPrefabPath))
                throw new InvalidOperationException("Could not stage residue test prefabs for the Player regression.");
            try
            {
                var rigObj = new GameObject(profile.friendlyUid, typeof(Animator));
                var weaponTf = new GameObject("Weapon").transform;
                weaponTf.SetParent(rigObj.transform, false);
                var bladeTf = new GameObject("BladeBox").transform;
                bladeTf.SetParent(weaponTf, false);
                bladeTf.localPosition = new Vector3(0, 1f, 1.5f);
                var rigBox = bladeTf.gameObject.AddComponent<BoxCollider>();
                rigBox.enabled = false;
                rigBox.size = new Vector3(2f, 2f, 4f);
                var rigPrefab = PrefabUtility.SaveAsPrefabAsset(rigObj, meleeRigPath);

                var meshChild = GameObject.CreatePrimitive(PrimitiveType.Cube);
                meshChild.name = "BodyMesh";
                meshChild.transform.SetParent(rigObj.transform, false);
                var traceMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/表现资源/Common/MccSkillTrace.mat");
                if (traceMat && meshChild.TryGetComponent<MeshRenderer>(out var meshRenderer))
                    meshRenderer.sharedMaterial = traceMat;
                var meshCol = meshChild.GetComponent<Collider>();
                if (meshCol) UnityEngine.Object.DestroyImmediate(meshCol);
                PrefabUtility.SaveAsPrefabAsset(rigObj, modelRigPath);
                UnityEngine.Object.DestroyImmediate(rigObj);

                var slashClip = new AnimationClip { name = "MeleeSlash" };
                AnimationUtility.SetEditorCurve(slashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.x"), AnimationCurve.Linear(0f, -0.5f, 0.3f, 0.5f));
                AnimationUtility.SetEditorCurve(slashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.y"), AnimationCurve.Linear(0f, 1f, 0.3f, 1f));
                AnimationUtility.SetEditorCurve(slashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.z"), AnimationCurve.Linear(0f, 1.5f, 0.3f, 1.5f));
                AssetDatabase.CreateAsset(slashClip, meleeClipPath);

                var altSlashClip = new AnimationClip { name = "AltSlash" };
                AnimationUtility.SetEditorCurve(altSlashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.x"), AnimationCurve.Linear(0f, -0.8f, 0.8f, 0.8f));
                AnimationUtility.SetEditorCurve(altSlashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.y"), AnimationCurve.Linear(0f, 1f, 0.8f, 1.2f));
                AnimationUtility.SetEditorCurve(altSlashClip, EditorCurveBinding.FloatCurve("Weapon/BladeBox", typeof(Transform), "m_LocalPosition.z"), AnimationCurve.Linear(0f, 1.5f, 0.8f, 1.5f));
                AssetDatabase.CreateAsset(altSlashClip, meleeClipBPath);

                var melee = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                melee.castWithoutTarget = true;
                melee.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                AssetDatabase.CreateAsset(melee, meleeSkillPath);

                var slashBinding = SkillAnimationClipField.FromClip(slashClip);
                var altSlashBinding = SkillAnimationClipField.FromClip(altSlashClip);
                var motionNode = SkillWorkbench.AddConfiguredAction(melee.RootSet, "Animation", 0, 0f);
                motionNode.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = slashBinding.Copy() };

                var hitboxNode = SkillWorkbench.AddConfiguredAction(melee.RootSet, "BoneHitbox", 0, 0.02f);
                hitboxNode.boneHitbox = new SkillBoneHitbox { seconds = 0.2f };
                SkillPrefabField.ConfigureBoneHitbox(hitboxNode.boneHitbox, rigPrefab, rigPrefab.GetComponentInChildren<BoxCollider>(true));
                hitboxNode.socketBake = new SkillSocketBake
                {
                    enabled = false,
                    referenceRigBinding = SkillPrefabField.FromPrefab(rigPrefab, requireResources: false),
                    rate = 20
                };
                hitboxNode.socketBake.sourceHash = SkillWorkbench.SocketStamp(melee, hitboxNode);
                hitboxNode.socketBake.tracks = SkillWorkbench.BakeSockets(melee, hitboxNode);

                var subHp = SkillWorkbench.AddConfiguredAction(melee.RootSet, "AttributeChange", 0, 0f, hitboxNode);
                subHp.StringValues[0] = "chp";
                subHp.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                melee.RootSet.Variables.Last().Constant = 9f;
                EditorUtility.SetDirty(melee);
                AssetDatabase.SaveAssets();

                test.meleeSkill = melee;
                test.meleeClipAPath = slashBinding.path;
                test.meleeClipAGuid = slashBinding.guid;
                test.meleeClipALength = slashBinding.clipLength;
                test.meleeClipBPath = altSlashBinding.path;
                test.meleeClipBGuid = altSlashBinding.guid;
                test.meleeClipBLength = altSlashBinding.clipLength;
                test.modelRigPath = modelRigPath;
                test.modelRigGuid = AssetDatabase.AssetPathToGUID(modelRigPath);
                test.soundAddress = soundPath;
                test.lateSoundAddress = lateSoundPath;
                test.residuePrefabAPath = prefabAPath;
                test.residuePrefabAGuid = AssetDatabase.AssetPathToGUID(prefabAPath);
                test.residuePrefabBPath = prefabBPath;
                test.residuePrefabBGuid = AssetDatabase.AssetPathToGUID(prefabBPath);
                test.coldTimeoutPrefabPath = coldPrefabPath;
                if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new InvalidOperationException("Failed to save test scene.");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { scenePath },
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = playerPath,
                    options = BuildOptions.Development,
                    extraScriptingDefines = new[] { "WHITEFOG_SKILL_REGRESSION" }
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("Regression Player build failed: " + report.summary.result);
            }
            finally
            {
                AssetDatabase.DeleteAsset(scenePath);
                AssetDatabase.DeleteAsset(soundPath);
                AssetDatabase.DeleteAsset(lateSoundPath);
                AssetDatabase.DeleteAsset(prefabAPath);
                AssetDatabase.DeleteAsset(prefabBPath);
                AssetDatabase.DeleteAsset(coldPrefabPath);
                AssetDatabase.DeleteAsset(meleeSkillPath);
                AssetDatabase.DeleteAsset(meleeClipPath);
                AssetDatabase.DeleteAsset(meleeClipBPath);
                AssetDatabase.DeleteAsset(meleeRigPath);
                AssetDatabase.DeleteAsset(modelRigPath);
            }
        }

        private static void VerifyPreloadedAssetsCheck(GameSkillPaths profile)
        {
            var originalPreloads = PlayerSettings.GetPreloadedAssets();
            try
            {
                var stripped = originalPreloads.Where(o => !(o is GameSkillPaths)).ToArray();
                PlayerSettings.SetPreloadedAssets(stripped);
                if (GameSkillContentEditor.HasMatchingPreloadedAssets(profile))
                    throw new InvalidOperationException("HasMatchingPreloadedAssets did not detect missing GameSkillPaths in PreloadedAssets.");
                NsLibSkillResourceBuild.CheckPreloadedConfiguration();
                if (!GameSkillContentEditor.HasMatchingPreloadedAssets(profile))
                    throw new InvalidOperationException("NsLibSkillResourceBuild.CheckPreloadedConfiguration failed to restore GameSkillPaths into PreloadedAssets.");
                if (profile.mccSettings)
                {
                    var prevLoader = profile.mccSettings.CustomLoader;
                    profile.mccSettings.CustomLoader = null;
                    GameSkillContentEditor.BindAllSgdSettingsToNsLibLoader(showDialog: false);
                    if (!(profile.mccSettings.CustomLoader is NsLibSkillAssetLoader))
                    {
                        profile.mccSettings.CustomLoader = prevLoader;
                        throw new InvalidOperationException("BindAllSgdSettingsToNsLibLoader failed to bind NsLibSkillAssetLoader.");
                    }
                }
                Debug.Log("PRELOADED_ASSETS_BUILD_CHECK PASS");
            }
            finally
            {
                if (!GameSkillContentEditor.HasMatchingPreloadedAssets(profile))
                    PlayerSettings.SetPreloadedAssets(originalPreloads);
            }
        }

        public static void VerifyZeroPresentationDependencies()
        {
            string[] logicRoots = { "Assets/Resources/宗师之上/逻辑资源", "Assets/Resources/逻辑资源" };
            var activeRoots = logicRoots.Where(AssetDatabase.IsValidFolder).ToArray();
            var violations = new System.Collections.Generic.List<string>();

            foreach (var guid in AssetDatabase.FindAssets("t:ScriptableObject", activeRoots))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var obj = AssetDatabase.LoadMainAssetAtPath(assetPath);
                if (!(obj is GraphObject || obj is SkillProjectileSnap || obj is SkillLibraryCharacter || obj is OverTimeEffectObject))
                    continue;
                foreach (var dep in AssetDatabase.GetDependencies(assetPath, false))
                {
                    if (dep == assetPath) continue;
                    if (dep.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                        dep.IndexOf("/表现资源/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        violations.Add($"{assetPath} -> {dep}");
                    }
                    else if (dep.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{assetPath} -> {dep}");
                    }
                }
            }

            if (violations.Count > 0)
                throw new InvalidOperationException("Logic assets still hold direct serialized presentation Prefab/AnimationClip dependencies:\n" + string.Join("\n", violations));

            Debug.Log("ZERO_PRESENTATION_PREFAB_AND_CLIP_DEPS PASS");
        }

        public static void VerifyAnimationClipEditorPipeline()
        {
            const string tempRoot = "Assets/Resources/_SkillAnimClipPipelineCheck";
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets/Resources", "_SkillAnimClipPipelineCheck");
            AssetDatabase.CreateFolder(tempRoot, "Sub");
            try
            {
                string clipAPath = tempRoot + "/Sub/ClipA.anim";
                string clipBPath = tempRoot + "/ClipB.anim";

                var rawA = new AnimationClip { name = "ClipA" };
                AnimationUtility.SetEditorCurve(rawA, EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalPosition.x"), AnimationCurve.Linear(0f, 0f, 0.42f, 1f));
                AssetDatabase.CreateAsset(rawA, clipAPath);

                var rawB = new AnimationClip { name = "ClipB" };
                AnimationUtility.SetEditorCurve(rawB, EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalPosition.y"), AnimationCurve.Linear(0f, 0f, 0.65f, 2f));
                AssetDatabase.CreateAsset(rawB, clipBPath);

                var clipA = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipAPath);
                string buildErr = null;
                if (!clipA || !SkillAnimationClipField.TryBuildBinding(clipA, out var bindingA, out buildErr))
                    throw new InvalidOperationException("SkillAnimationClipField.TryBuildBinding failed: " + buildErr);

                var tempGraph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                tempGraph.RootSet = new Root { Uid = "Node0", ClassName = "Combat" };
                tempGraph.castMotionBinding = bindingA.Copy();

                var animAction = new SoftKitty.Action(tempGraph.RootSet) { ClassName = "Animation", WaitTime = 0.05f };
                animAction.IntValues.Add((int)AnimationAction.AnimTypes.SkillMotionBinding);
                animAction.motion = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    clipBinding = bindingA.Copy()
                };
                tempGraph.RootSet.Actions.Add(animAction);

                string graphPath = tempRoot + "/TempAnimClipSkill.asset";
                AssetDatabase.CreateAsset(tempGraph, graphPath);
                AssetDatabase.SaveAssets();

                if (SkillAnimationClipField.Resolve(animAction.motion, out bool missing0, out _) != clipA || missing0 ||
                    SkillAnimationClipField.ResolveCastMotion(tempGraph, out bool missingCast0, out _) != clipA || missingCast0 ||
                    SkillAnimationClipField.NameOf(animAction.motion) != "ClipA" ||
                    Mathf.Abs(animAction.motion.clipBinding.clipLength - clipA.length) > 0.0001f)
                    throw new InvalidOperationException("Initial AnimationClip binding resolution failed.");

                foreach (var dep in AssetDatabase.GetDependencies(graphPath, false))
                {
                    if (dep != graphPath && dep.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("GraphObject retained direct serialized .anim dependency: " + dep);
                }

                // 1) Rename ClipA and move its parent folder while graph is unloaded; verify automatic path sync.
                Resources.UnloadAsset(tempGraph);
                string renamedPath = tempRoot + "/Sub/ClipA_Renamed.anim";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(clipAPath, renamedPath)))
                    throw new InvalidOperationException("Failed to rename ClipA.anim.");
                string movedFolder = tempRoot + "/MovedSub";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(tempRoot + "/Sub", movedFolder)))
                    throw new InvalidOperationException("Failed to move parent animation folder.");
                SkillAnimationClipField.SyncAllBindings(saveImmediately: true);

                string expectedMovedPath = movedFolder + "/ClipA_Renamed.anim";
                var reloaded = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(graphPath);
                var reloadedMotion = reloaded.RootSet.Actions[0].motion;
                if (reloaded.castMotionBinding?.path != expectedMovedPath ||
                    reloadedMotion?.clipBinding?.path != expectedMovedPath ||
                    reloadedMotion.clipBinding.guid != bindingA.guid ||
                    SkillAnimationClipField.Resolve(reloadedMotion, out bool missingAfterMove, out _) == null || missingAfterMove)
                    throw new InvalidOperationException("Moving .anim file/folder did not update stored paths: " + reloadedMotion?.clipBinding?.path);

                SkillAnimationClipField.CheckBuild();

                // 2) Delete original clip and place imposter with different GUID at the exact old path.
                AssetDatabase.DeleteAsset(expectedMovedPath);
                if (!AssetDatabase.CopyAsset(clipBPath, expectedMovedPath))
                    throw new InvalidOperationException("Failed to stage imposter .anim at old path.");

                var resolvedImposter = SkillAnimationClipField.Resolve(reloadedMotion, out bool missingImposter, out _);
                if (resolvedImposter != null || !missingImposter)
                    throw new InvalidOperationException("Broken GUID mistakenly bound to same-path imposter AnimationClip.");

                bool blockedInvalidGuid = false;
                try { SkillAnimationClipField.CheckBuild(); }
                catch (BuildFailedException) { blockedInvalidGuid = true; }
                if (!blockedInvalidGuid)
                    throw new InvalidOperationException("SkillAnimationClipField.CheckBuild did not reject broken GUID with imposter .anim.");

                Debug.Log($"ANIM_CLIP_EDITOR_PIPELINE PASS guid={bindingA.guid} length={bindingA.clipLength:0.000} movedPath={expectedMovedPath} imposterRejected=true");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempRoot);
            }
        }

        public static void VerifyPrefabEditorPipeline()
        {
            const string tempRoot = "Assets/Resources/_SkillPrefabPipelineCheck";
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets/Resources", "_SkillPrefabPipelineCheck");
            AssetDatabase.CreateFolder(tempRoot, "Sub");
            try
            {
                var sampleSnap = AssetDatabase.FindAssets("t:SkillProjectileSnap", new[] { "Assets/Resources" })
                    .Select(g => AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(AssetDatabase.GUIDToAssetPath(g)))
                    .FirstOrDefault(s => s && s.settings?.prefabBinding?.HasValue == true && s.settings?.trailBinding?.HasValue == true);
                if (!sampleSnap) throw new InvalidOperationException("No SkillProjectileSnap found for prefab pipeline test.");

                string prefabAPath = tempRoot + "/Sub/PrefabA.prefab";
                string prefabBPath = tempRoot + "/PrefabB.prefab";
                if (!AssetDatabase.CopyAsset(sampleSnap.settings.prefabBinding.path, prefabAPath) ||
                    !AssetDatabase.CopyAsset(sampleSnap.settings.trailBinding.path, prefabBPath))
                    throw new InvalidOperationException("Failed to stage temporary prefabs.");

                var prefabA = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAPath);
                if (!prefabA) throw new InvalidOperationException("Failed to load staged PrefabA.");
                if (!SkillPrefabField.TryBuildBinding(prefabA, out var bindingA, out var buildErr))
                    throw new InvalidOperationException("TryBuildBinding failed: " + buildErr);

                float defaultSec = SkillPrefabField.DefaultDuration(prefabA);
                if (defaultSec <= 0f)
                    throw new InvalidOperationException("Expected positive default helper duration for PrefabA.");

                // 1) Create GraphObject (VisualEffect + Instantiate), SkillProjectileSnap, SkillLibraryCharacter, OverTimeEffectObject.
                var tempGraph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                tempGraph.RootSet = new Root { Uid = "Node0", ClassName = "Combat" };
                tempGraph.previewEnemyBinding = bindingA.Copy();

                var fxAction = new SoftKitty.Action(tempGraph.RootSet) { ClassName = "OriginalSkillVisual", WaitTime = 0.1f };
                fxAction.IntValues.Add(1);
                fxAction.visualEffect = new OriginalSkillGraph.EffectCue
                {
                    prefabBinding = bindingA.Copy(),
                    duration = 3.75f // Manual edit over auto duration
                };
                tempGraph.RootSet.Actions.Add(fxAction);

                var instAction = new SoftKitty.Action(tempGraph.RootSet) { ClassName = "Instantiate", WaitTime = 0.2f };
                instAction.ResetInputPortSetting();
                SkillPrefabField.ApplyInstantiateBinding(instAction, bindingA);
                tempGraph.RootSet.Actions.Add(instAction);

                string graphPath = tempRoot + "/TempPrefabSkill.asset";
                AssetDatabase.CreateAsset(tempGraph, graphPath);

                var tempSnap = ScriptableObject.CreateInstance<SkillProjectileSnap>();
                tempSnap.settings = new SkillProjectile
                {
                    prefabBinding = bindingA.Copy(),
                    impactBinding = bindingA.Copy(),
                    impactDuration = defaultSec
                };
                string snapPath = tempRoot + "/TempSnap.asset";
                AssetDatabase.CreateAsset(tempSnap, snapPath);

                var tempRole = ScriptableObject.CreateInstance<SkillLibraryCharacter>();
                tempRole.enemyPreviewModelBinding = bindingA.Copy();
                string rolePath = tempRoot + "/TempRole.asset";
                AssetDatabase.CreateAsset(tempRole, rolePath);

                var tempBuffDb = ScriptableObject.CreateInstance<OverTimeEffectObject>();
                var buff = new OverTimeEffect { uid = "temp_vfx_buff", name = "Temp" };
                buff.mCustomField.Add(new CustomField
                {
                    key = "vfx",
                    loadMethod = LoadMethod.Custom,
                    loadPath = bindingA.path,
                    assetGuid = bindingA.guid
                });
                tempBuffDb.overTimeEffects.Add(buff);
                string buffDbPath = tempRoot + "/TempBuffDb.asset";
                AssetDatabase.CreateAsset(tempBuffDb, buffDbPath);
                AssetDatabase.SaveAssets();

                // Verify TimelineInfo respects manual duration (3.75s) and DefaultDuration resets to estimated duration.
                if (!SkillPrefabField.TimelineInfo(fxAction, tempGraph, out string tlName, out float tlSec) ||
                    tlName != "PrefabA" || Mathf.Abs(tlSec - 3.75f) > 0.0001f)
                    throw new InvalidOperationException($"Expected manual duration 3.75s in TimelineInfo, got {tlSec}.");
                float resetSec = SkillPrefabField.DefaultDuration(fxAction.visualEffect.prefabBinding);
                if (Mathf.Abs(resetSec - defaultSec) > 0.0001f)
                    throw new InvalidOperationException("Helper duration reset did not match PrefabA default duration.");

                // 2) Rename PrefabA and move its parent folder; verify unopened assets update paths while preserving GUIDs & manual durations.
                Resources.UnloadAsset(tempGraph);
                Resources.UnloadAsset(tempSnap);
                Resources.UnloadAsset(tempRole);
                Resources.UnloadAsset(tempBuffDb);

                string renamedPath = tempRoot + "/Sub/PrefabA_Renamed.prefab";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(prefabAPath, renamedPath)))
                    throw new InvalidOperationException("Failed to rename PrefabA.");
                string movedFolder = tempRoot + "/MovedSub";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(tempRoot + "/Sub", movedFolder)))
                    throw new InvalidOperationException("Failed to move parent prefab folder.");
                SkillPrefabField.SyncAllBindings(saveImmediately: true);

                string expectedMovedPath = movedFolder + "/PrefabA_Renamed.prefab";
                var g2 = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(graphPath);
                var s2 = AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>(snapPath);
                var r2 = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(rolePath);
                var b2 = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(buffDbPath);

                if (g2.previewEnemyBinding.path != expectedMovedPath ||
                    g2.RootSet.Actions[0].visualEffect.prefabBinding.path != expectedMovedPath ||
                    Mathf.Abs(g2.RootSet.Actions[0].visualEffect.duration - 3.75f) > 0.0001f ||
                    g2.RootSet.Actions[1].prefabBinding.path != expectedMovedPath ||
                    g2.RootSet.Actions[1].StringValues[0] != expectedMovedPath ||
                    s2.settings.prefabBinding.path != expectedMovedPath ||
                    s2.settings.impactBinding.path != expectedMovedPath ||
                    r2.enemyPreviewModelBinding.path != expectedMovedPath ||
                    b2.overTimeEffects[0].FindCustomField("vfx").loadPath != expectedMovedPath)
                {
                    throw new InvalidOperationException("Moving prefab file/folder did not update all unopened asset paths.");
                }

                SkillPrefabField.CheckBuild();

                // 3) Delete original prefab and place imposter with different GUID at the exact old path.
                AssetDatabase.DeleteAsset(expectedMovedPath);
                if (!AssetDatabase.CopyAsset(prefabBPath, expectedMovedPath))
                    throw new InvalidOperationException("Failed to stage imposter prefab at old path.");

                var resolvedImposter = SkillPrefabField.Resolve(g2.RootSet.Actions[0].visualEffect.prefabBinding, out bool missingImposter, out _);
                if (resolvedImposter != null || !missingImposter)
                    throw new InvalidOperationException("Broken GUID mistakenly bound to same-path imposter Prefab.");

                bool blockedInvalidGuid = false;
                try { SkillPrefabField.CheckBuild(); }
                catch (BuildFailedException) { blockedInvalidGuid = true; }
                if (!blockedInvalidGuid)
                    throw new InvalidOperationException("SkillPrefabField.CheckBuild did not reject broken GUID with imposter file.");

                Debug.Log($"PREFAB_EDITOR_PIPELINE PASS guid={bindingA.guid} defaultDuration={defaultSec:0.000} movedPath={expectedMovedPath} imposterRejected=true");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempRoot);
            }
        }

        public static void VerifyAudioEditorPipeline()
        {
            const string tempRoot = "Assets/Resources/_SkillAudioPipelineCheck";
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets/Resources", "_SkillAudioPipelineCheck");
            AssetDatabase.CreateFolder(tempRoot, "Sub");
            try
            {
                string sourceHit = AssetDatabase.GUIDToAssetPath("52040f88281710544afda0111f66a70c");
                string clipAPath = tempRoot + "/Sub/ClipA.wav";
                string clipBPath = tempRoot + "/ClipB.wav";
                if (!AssetDatabase.CopyAsset(sourceHit, clipAPath) || !AssetDatabase.CopyAsset(sourceHit, clipBPath))
                    throw new InvalidOperationException("Failed to copy test audio clips.");

                var clipA = AssetDatabase.LoadAssetAtPath<AudioClip>(clipAPath);
                string buildErr = null;
                if (!clipA || !SkillAudioClipField.TryBuildBinding(clipA, out var binding, out buildErr))
                    throw new InvalidOperationException("TryBuildBinding failed: " + buildErr);

                var tempGraph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                tempGraph.RootSet = new Root { Uid = "Node0", ClassName = "Combat" };
                var soundAction = new SoftKitty.Action(tempGraph.RootSet) { ClassName = "PlaySound", WaitTime = 0.25f };
                soundAction.ResetInputPortSetting();
                SkillAudioClipField.ApplyBinding(soundAction, binding);
                tempGraph.RootSet.Actions.Add(soundAction);
                string graphPath = tempRoot + "/TempAudioSkill.asset";
                AssetDatabase.CreateAsset(tempGraph, graphPath);
                AssetDatabase.SaveAssets();

                if (SkillAudioClipField.Resolve(soundAction, out bool missing0, out _) != clipA || missing0 ||
                    !SkillAudioClipField.TimelineInfo(soundAction, out string tlName, out float tlSec) ||
                    tlName != "ClipA" || Mathf.Abs(tlSec - clipA.length) > 0.0001f)
                    throw new InvalidOperationException("Audio binding or TimelineInfo did not resolve ClipA.");

                // 1) Rename file and move parent folder; verify unopened asset updates path + StringValues[0].
                string renamedPath = tempRoot + "/Sub/ClipA_Renamed.wav";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(clipAPath, renamedPath)))
                    throw new InvalidOperationException("Failed to rename ClipA.");
                string movedFolder = tempRoot + "/MovedSub";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(tempRoot + "/Sub", movedFolder)))
                    throw new InvalidOperationException("Failed to move parent audio folder.");
                SkillAudioClipField.FlushPendingSaves();

                string expectedMovedPath = movedFolder + "/ClipA_Renamed.wav";
                Resources.UnloadAsset(tempGraph);
                var reloaded = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(graphPath);
                var reloadedAction = reloaded.RootSet.Actions[0];
                if (reloadedAction.audioBinding?.path != expectedMovedPath ||
                    reloadedAction.StringValues[0] != expectedMovedPath ||
                    reloadedAction.audioBinding.guid != binding.guid ||
                    SkillAudioClipField.Resolve(reloadedAction, out bool missingAfterMove, out _) == null || missingAfterMove)
                    throw new InvalidOperationException("Moving audio file/folder did not update stored path: " + reloadedAction.audioBinding?.path);

                SkillAudioClipField.CheckBuild();

                // 2) Delete original clip and place imposter with different GUID at the exact old path.
                AssetDatabase.DeleteAsset(expectedMovedPath);
                if (!AssetDatabase.CopyAsset(clipBPath, expectedMovedPath))
                    throw new InvalidOperationException("Failed to stage imposter audio at old path.");

                var resolvedImposter = SkillAudioClipField.Resolve(reloadedAction, out bool missingImposter, out _);
                if (resolvedImposter != null || !missingImposter)
                    throw new InvalidOperationException("Broken GUID mistakenly bound to same-path imposter AudioClip.");

                bool blockedInvalidGuid = false;
                try { SkillAudioClipField.CheckBuild(); }
                catch (BuildFailedException) { blockedInvalidGuid = true; }
                if (!blockedInvalidGuid)
                    throw new InvalidOperationException("CheckBuild did not reject broken GUID with imposter file.");

                Debug.Log($"AUDIO_EDITOR_PIPELINE PASS guid={binding.guid} length={binding.clipLength:0.000} movedPath={expectedMovedPath} imposterRejected=true");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempRoot);
            }
        }
    }

    internal static class RegressionArguments
    {
        internal static string Get(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1])
                || args[index + 1].StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException("Missing value for " + name);
            return args[index + 1];
        }
    }
}
