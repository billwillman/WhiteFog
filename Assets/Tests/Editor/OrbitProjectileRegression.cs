using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    [InitializeOnLoad]
    public static class OrbitProjectileRegression
    {
        private const string Key = "SoftKitty.Tests.OrbitProjectile.";
        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly Stack<IEnumerator> routines = new();
        private static int assertions;
        private static int lastFrame;
        private static double deadline;
        private static string failure;
        private static Scene battle;
        private static string templateUid;

        static OrbitProjectileRegression() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        public static void RunFromCommandLine()
        {
            var project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            if (!Application.isBatchMode || !new[] { "PassiveFullGate", "PassiveFixGate", "ProjectileRotGate", "ProjectileScaleGate", "EffectScaleGate" }.Any(name =>
                string.Equals(project, Path.GetFullPath(Path.Combine(Path.GetTempPath(), name)), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("请通过 Tests/Run-PassiveSkillRegression.ps1 在隔离镜像中运行。");

            assertions = 0;
            failure = null;
            try
            {
                string folder = "__OrbitProjectileTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);
                RunEditorChecks();
                PrepareRuntimeFixtures();
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/OrbitBattle.unity"), "保存测试场景");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Folder + "/OrbitBattle.unity");
                SessionState.SetInt(Key + "assertions", assertions);
                SessionState.SetBool(Key + "active", true);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange mode)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (mode == PlayModeStateChange.EnteredPlayMode)
            {
                assertions = SessionState.GetInt(Key + "assertions", 0);
                failure = null;
                lastFrame = -1;
                deadline = EditorApplication.timeSinceStartup + 90;
                Application.logMessageReceived += OnLog;
                routines.Clear();
                routines.Push(RunPlayModeChecks());
                EditorApplication.update += Step;
            }
            else if (mode == PlayModeStateChange.EnteredEditMode)
            {
                Finish(SessionState.GetString(Key + "result", ""));
            }
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception && string.IsNullOrEmpty(failure))
                failure = condition + "\n" + stackTrace;
        }

        private static void Step()
        {
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("OrbitProjectileRegression 超时");
                while (routines.Count > 0)
                {
                    var top = routines.Peek();
                    if (!top.MoveNext())
                    {
                        (routines.Pop() as IDisposable)?.Dispose();
                        continue;
                    }
                    if (top.Current is IEnumerator nested) routines.Push(nested);
                    else break;
                }
                if (routines.Count > 0) return;
            }
            catch (Exception ex)
            {
                failure = ex.ToString();
            }

            EditorApplication.update -= Step;
            Application.logMessageReceived -= OnLog;
            while (routines.Count > 0) (routines.Pop() as IDisposable)?.Dispose();
            SessionState.SetInt(Key + "assertions", assertions);
            SessionState.SetString(Key + "result", failure ?? "");
            EditorApplication.ExitPlaymode();
        }

        private static void Finish(string error)
        {
            int count = Math.Max(assertions, SessionState.GetInt(Key + "assertions", 0));
            int leaked = 0;
            EditorSceneManager.playModeStartScene = null;
            try
            {
                if (AssetCacheManager.Instance != null)
                {
                    var existingSnap = FindAnyProjectileWithPrefab();
                    if (existingSnap?.settings?.prefabBinding != null)
                    {
                        var vfx = SkillPrefabField.Resolve(existingSnap.settings.prefabBinding);
                        if (vfx) leaked += AssetCacheManager.Instance.FindOrgObjCache(vfx)?.RefCount ?? 0;
                    }
                }
                if (!string.IsNullOrEmpty(Folder) && AssetDatabase.IsValidFolder(Folder) && AssetCacheManager.Instance != null)
                {
                    foreach (string guid in AssetDatabase.FindAssets("", new[] { Folder }))
                    {
                        var asset = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid));
                        if (asset) leaked += AssetCacheManager.Instance.FindOrgObjCache(asset)?.RefCount ?? 0;
                    }
                }
                if (Folder.StartsWith("Assets/Resources/__OrbitProjectileTest", StringComparison.Ordinal) &&
                    AssetDatabase.IsValidFolder(Folder) && !AssetDatabase.DeleteAsset(Folder))
                    throw new IOException("未能清理测试目录：" + Folder);
            }
            catch (Exception cleanup)
            {
                error = string.IsNullOrEmpty(error) ? cleanup.ToString() : error + "\n" + cleanup;
            }

            SessionState.EraseBool(Key + "active");
            SessionState.EraseString(Key + "result");
            if (string.IsNullOrEmpty(error) && leaked == 0)
                Debug.Log($"ORBIT_PROJECTILE_REGRESSION PASS assertions={count} leakedRefCounts={leaked}");
            else
            {
                string flat = (error ?? "").Replace("\r", "").Replace("\n", " | ");
                if (flat.Length > 420) flat = flat.Substring(0, 420);
                Debug.LogError($"ORBIT_PROJECTILE_REGRESSION FAIL leakedRefCounts={leaked} {flat}");
            }
            EditorApplication.Exit(string.IsNullOrEmpty(error) && leaked == 0 ? 0 : 1);
        }

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
            assertions++;
        }

        private static bool Near(float a, float b, float eps = 0.05f) => Mathf.Abs(a - b) <= eps;

        private static T NewAsset<T>(string name) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            if (asset is GraphObject graph) graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            return asset;
        }

        private static T SaveAsset<T>(T asset, string name) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static SkillProjectileSnap FindAnyProjectileWithPrefab() =>
            AssetDatabase.FindAssets("t:SkillProjectileSnap", new[] { "Assets/Resources" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<SkillProjectileSnap>)
                .FirstOrDefault(s => s && s.settings?.prefabBinding?.HasValue == true);

        private static void RunEditorChecks()
        {
            var skill = NewAsset<GraphObject>("EditorOrbitCheck");
            skill.castWithoutTarget = true;
            skill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "orbitSpeed", type = SkillDynamicVariableType.Float, defaultValue = 360f });
            skill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "hitCount", type = SkillDynamicVariableType.Int, defaultValue = 3f });

            var snap = NewAsset<SkillProjectileSnap>("EditorOrbitSnap");
            snap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                orbitRadius = 2.5f,
                orbitAngularSpeed = 180f,
                orbitStartAngle = 0f,
                orbitSpeedVariableUid = "orbitSpeed",
                flightSeconds = 1.5f
            };
            SaveAsset(snap, "EditorOrbitSnap");

            var orb1 = SkillWorkbench.AddConfiguredAction(skill.RootSet, "Projectile", 0, 0f);
            orb1.projectileSnap = snap;
            // Inherit orbitSpeedVariableUid = "orbitSpeed" from shared snap WITHOUT setting OrbitSpeedVariable override first!
            var over = snap.settings.Copy();
            over.orbitStartAngle = 120f;
            orb1.SetProjectileOverride(SkillProjectile.Field.OrbitStartAngle, over);
            Check(!orb1.OverridesProjectileField(SkillProjectile.Field.OrbitSpeedVariable), "Initially inherits OrbitSpeedVariable from shared snap");

            Check(SkillProjectile.OrbitFor(orb1), "OrbitFor recognizes OrbitCaster projectile");
            Check(SkillProjectile.DirectionalFor(orb1), "DirectionalFor is true for OrbitCaster");
            Check(!SkillWorkbench.CanContinueProjectile(skill.RootSet, orb1), "RedirectProjectile disabled on OrbitCaster");

            SkillWorkbench.RenameVariableReferences(skill, null, "orbitSpeed", "spinSpeed");
            skill.dynamicVariables[0].uid = "spinSpeed";
            Check(orb1.OverridesProjectileField(SkillProjectile.Field.OrbitSpeedVariable) &&
                  orb1.projectileOverrides.orbitSpeedVariableUid == "spinSpeed" &&
                  snap.settings.orbitSpeedVariableUid == "orbitSpeed",
                "RenameVariableReferences promotes inherited OrbitSpeedVariable to node override without mutating shared snap");

            SaveAsset(skill, "EditorOrbitCheck");
            AssetDatabase.SaveAssets();
            string skillPath = Folder + "/EditorOrbitCheck.asset";
            Resources.UnloadAsset(skill);
            var reopened = AssetDatabase.LoadAssetAtPath<GraphObject>(skillPath);
            var reopenedNode = reopened.RootSet.Actions.Single();
            var eff = reopenedNode.projectileSnap.settings.WithOverrides(reopenedNode);
            Check(reopened.dynamicVariables.Count == 2 && reopened.dynamicVariables[0].uid == "spinSpeed" &&
                  eff.IsOrbit && Near(eff.orbitRadius, 2.5f) && Near(eff.orbitStartAngle, 120f) &&
                  eff.orbitSpeedVariableUid == "spinSpeed", "YAML round-trip preserves active skill dynamicVariables and Orbit overrides");

            // ------------------------------------------------------------------
            // Generic Projectile Rotation & Coordinate-Space EditMode Checks
            // ------------------------------------------------------------------
            var ctx0 = new ProjectilePathContext(Vector3.zero, new Vector3(0f, 0f, 10f), Quaternion.identity);
            var ctxR = new ProjectilePathContext(Vector3.zero, new Vector3(0f, 0f, 10f), Quaternion.identity, 90f);
            var ctxL = new ProjectilePathContext(Vector3.zero, new Vector3(0f, 0f, 10f), Quaternion.identity, -90f);
            var ctxD = new ProjectilePathContext(Vector3.zero, new Vector3(0f, 0f, 10f), Quaternion.identity, 180f);
            Check(Vector3.Distance(ctx0.Position(0.5f, new Vector3(0f, 2f, 0f)), new Vector3(0f, 2f, 5f)) < 0.001f, "ProjectilePathContext 0° roll keeps +Y upward arc");
            Check(Vector3.Distance(ctxR.Position(0.5f, new Vector3(0f, 2f, 0f)), new Vector3(2f, 0f, 5f)) < 0.001f, "ProjectilePathContext +90° clockwise roll maps +Y arc to +X right");
            Check(Vector3.Distance(ctxL.Position(0.5f, new Vector3(0f, 2f, 0f)), new Vector3(-2f, 0f, 5f)) < 0.001f, "ProjectilePathContext -90° roll maps +Y arc to -X left");
            Check(Vector3.Distance(ctxD.Position(0.5f, new Vector3(0f, 2f, 0f)), new Vector3(0f, -2f, 5f)) < 0.001f, "ProjectilePathContext 180° roll maps +Y arc to -Y downward");

            var rotHelper = new SkillProjectile
            {
                launchOffset = new Vector3(0f, 2f, 0f),
                launchOffsetPivot = new Vector3(0f, 1f, 0f),
                launchOffsetRotation = new Vector3(0f, 0f, -90f),
                trajectoryRoll = 90f,
                pathPoints = new List<ProjectilePathPoint> { new ProjectilePathPoint { progress = 0.5f, offset = new Vector3(0f, 3f, 0f) } },
                launchDirection = SkillProjectile.LaunchDirection.CasterForward,
                trajectory = SkillProjectile.TrajectoryType.FromLaunchToTarget
            };
            Check(Vector3.Distance(rotHelper.EffectiveLocalLaunchOffset, new Vector3(1f, 1f, 0f)) < 0.001f, "EffectiveLocalLaunchOffset rotates around launchOffsetPivot");
            Check(Vector3.Distance(rotHelper.RotateCurveOffset(new Vector3(0f, 1.4f, 0f)), new Vector3(1.4f, 0f, 0f)) < 0.001f, "RotateCurveOffset maps upward amplitude to +X for +90° roll");
            var effPts = rotHelper.EffectivePathPoints();
            Check(effPts.Length == 1 && Near(effPts[0].progress, 0.5f) && Vector3.Distance(effPts[0].offset, new Vector3(3f, 0f, 0f)) < 0.001f, "EffectivePathPoints rotates waypoint offsets by trajectoryRoll");
            Check(rotHelper.EffectiveTrajectory == SkillProjectile.TrajectoryType.Straight && !rotHelper.UsesLaunchDisplacement && rotHelper.IsStraight,
                "Directional FromLaunchToTarget safely falls back to Straight EffectiveTrajectory");
            rotHelper.trajectory = SkillProjectile.TrajectoryType.Sine;
            Check(rotHelper.EffectiveTrajectory == SkillProjectile.TrajectoryType.Sine && !rotHelper.IsStraight,
                "Directional Sine enables curved EffectiveTrajectory");

            // Verify all 10 new Field override bitflags (44..53) round-trip through YAML
            var baseRotSnap = SaveAsset(NewAsset<SkillProjectileSnap>("EditorRotBaseSnap"), "EditorRotBaseSnap");
            baseRotSnap.settings = new SkillProjectile();
            var rotSkill = NewAsset<GraphObject>("EditorRotOverridesCheck");
            var rotNode = SkillWorkbench.AddConfiguredAction(rotSkill.RootSet, "Projectile", 0, 0f);
            rotNode.projectileSnap = baseRotSnap;
            var allOverrides = new SkillProjectile
            {
                launchOffsetSpace = SkillProjectile.OffsetSpace.LaunchSocket,
                launchOffsetPivot = new Vector3(0.1f, 1.2f, -0.3f),
                launchOffsetRotation = new Vector3(10f, 20f, -45f),
                launchAngles = new Vector3(-15f, 30f, 25f),
                trajectoryRoll = 67.5f,
                inheritSocketRoll = true,
                pathFacing = SkillProjectile.PathFacingMode.AlongCurveTangent,
                visualRotation = new Vector3(5f, -10f, 90f),
                syncVisualWithTrajectoryRoll = true,
                orbitPlaneAngles = new Vector3(35f, 0f, -35f),
                projectileScale = 2.5f
            };
            const SkillProjectile.Field allNewFlags =
                SkillProjectile.Field.LaunchOffsetSpace |
                SkillProjectile.Field.LaunchOffsetPivot |
                SkillProjectile.Field.LaunchOffsetRotation |
                SkillProjectile.Field.LaunchAngles |
                SkillProjectile.Field.TrajectoryRoll |
                SkillProjectile.Field.InheritSocketRoll |
                SkillProjectile.Field.PathFacing |
                SkillProjectile.Field.VisualRotation |
                SkillProjectile.Field.SyncVisualRoll |
                SkillProjectile.Field.OrbitPlaneAngles |
                SkillProjectile.Field.ProjectileScale;
            rotNode.SetProjectileOverride(allNewFlags, allOverrides);
            SaveAsset(rotSkill, "EditorRotOverridesCheck");
            AssetDatabase.SaveAssets();
            string rotSkillPath = Folder + "/EditorRotOverridesCheck.asset";
            Resources.UnloadAsset(rotSkill);
            var rotReopened = AssetDatabase.LoadAssetAtPath<GraphObject>(rotSkillPath);
            var rotReopenedNode = rotReopened.RootSet.Actions.Single();
            var rotEff = rotReopenedNode.projectileSnap.settings.WithOverrides(rotReopenedNode);
            Check(rotEff.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket &&
                  Vector3.Distance(rotEff.launchOffsetPivot, new Vector3(0.1f, 1.2f, -0.3f)) < 0.001f &&
                  Vector3.Distance(rotEff.launchOffsetRotation, new Vector3(10f, 20f, -45f)) < 0.001f &&
                  Vector3.Distance(rotEff.launchAngles, new Vector3(-15f, 30f, 25f)) < 0.001f &&
                  Near(rotEff.trajectoryRoll, 67.5f, 0.001f) &&
                  rotEff.inheritSocketRoll &&
                  rotEff.pathFacing == SkillProjectile.PathFacingMode.AlongCurveTangent &&
                  Vector3.Distance(rotEff.visualRotation, new Vector3(5f, -10f, 90f)) < 0.001f &&
                  rotEff.syncVisualWithTrajectoryRoll &&
                  Vector3.Distance(rotEff.orbitPlaneAngles, new Vector3(35f, 0f, -35f)) < 0.001f &&
                  Near(rotEff.EffectiveProjectileScale, 2.5f, 0.001f) &&
                  rotEff.HasProjectileScale &&
                  Vector3.Distance(rotEff.EffectiveHitBoxSize, baseRotSnap.settings.hitBoxSize * 2.5f) < 0.001f,
                "YAML round-trip preserves all rotation, coordinate-space, and ProjectileScale Field overrides (44..54)");

            var defProj = new SkillProjectile();
            Check(Near(defProj.projectileScale, 1f, 0.0001f) && Near(defProj.EffectiveProjectileScale, 1f, 0.0001f) && !defProj.HasProjectileScale,
                "Default SkillProjectile scale is 1.0");
            var legacyZeroScale = new SkillProjectile { projectileScale = 0f, hitBoxSize = new Vector3(1.2f, 1.2f, 1.2f), hitBoxOffset = new Vector3(0f, 0.5f, 0.2f) };
            Check(Near(legacyZeroScale.EffectiveProjectileScale, 1f, 0.0001f) && !legacyZeroScale.HasProjectileScale &&
                  Near(legacyZeroScale.Copy().projectileScale, 1f, 0.0001f) &&
                  Vector3.Distance(legacyZeroScale.EffectiveHitBoxSize, new Vector3(1.2f, 1.2f, 1.2f)) < 0.0001f,
                "Deserialized 0f projectileScale normalizes safely to 1.0f");
            legacyZeroScale.projectileScale = 3f;
            Check(legacyZeroScale.HasProjectileScale &&
                  Vector3.Distance(legacyZeroScale.EffectiveHitBoxSize, new Vector3(3.6f, 3.6f, 3.6f)) < 0.0001f &&
                  Vector3.Distance(legacyZeroScale.EffectiveHitBoxOffset, new Vector3(0f, 1.5f, 0.6f)) < 0.0001f,
                "EffectiveHitBoxSize and EffectiveHitBoxOffset scale proportionally by EffectiveProjectileScale");

            // Play Effect (OriginalSkillGraph.EffectCue) offset + rotation + scale defaults & YAML round-trip
            var defCue = new OriginalSkillGraph.EffectCue();
            Check(defCue.offset == Vector3.zero && !defCue.HasOffset &&
                  defCue.rotation == Vector3.zero && !defCue.HasRotation &&
                  Near(defCue.scale, 1f, 0.0001f) && Near(defCue.EffectiveScale, 1f, 0.0001f) && !defCue.HasScale &&
                  Vector3.Distance(defCue.EffectiveHitBoxSize, defCue.hitBoxSize) < 0.0001f,
                "Default OriginalSkillGraph.EffectCue has zero offset/rotation and 1.0f scale");
            var zeroCue = new OriginalSkillGraph.EffectCue { scale = 0f, hitBoxSize = new Vector3(1.2f, 1.2f, 1.2f) };
            Check(Near(zeroCue.EffectiveScale, 1f, 0.0001f) && !zeroCue.HasScale &&
                  Near(zeroCue.Copy().scale, 1f, 0.0001f) &&
                  Vector3.Distance(zeroCue.EffectiveHitBoxSize, new Vector3(1.2f, 1.2f, 1.2f)) < 0.0001f,
                "Deserialized 0f EffectCue.scale normalizes safely to 1.0f");
            var cueYamlSkill = NewAsset<GraphObject>("EditorCueTriadCheck");
            var cueYamlNode = SkillWorkbench.AddConfiguredAction(cueYamlSkill.RootSet, "OriginalSkillVisual", 6, 0f);
            cueYamlNode.visualEffect = new OriginalSkillGraph.EffectCue
            {
                offset = new Vector3(0.5f, 1.25f, 2.0f),
                rotation = new Vector3(15f, -30f, 90f),
                scale = 2.5f,
                triggerHit = true,
                hitBoxSize = new Vector3(4.0f, 0.2f, 0.6f)
            };
            SaveAsset(cueYamlSkill, "EditorCueTriadCheck");
            AssetDatabase.SaveAssets();
            string cueYamlPath = Folder + "/EditorCueTriadCheck.asset";
            Resources.UnloadAsset(cueYamlSkill);
            var reopenedCue = AssetDatabase.LoadAssetAtPath<GraphObject>(cueYamlPath).RootSet.Actions.Single().visualEffect;
            Check(reopenedCue.HasOffset && Vector3.Distance(reopenedCue.offset, new Vector3(0.5f, 1.25f, 2.0f)) < 0.001f &&
                  reopenedCue.HasRotation && Vector3.Distance(reopenedCue.rotation, new Vector3(15f, -30f, 90f)) < 0.001f &&
                  reopenedCue.HasScale && Near(reopenedCue.EffectiveScale, 2.5f, 0.001f) &&
                  Vector3.Distance(reopenedCue.EffectiveHitBoxSize, new Vector3(10.0f, 0.5f, 1.5f)) < 0.001f,
                "YAML round-trip preserves EffectCue offset, rotation, scale, and EffectiveHitBoxSize");
        }

        private static void WireDynamicDamageOnHit(GraphObject skill, Action parent, string varUid, float fallback, string boolGateUid = null)
        {
            var sub = SkillWorkbench.AddConfiguredAction(skill.RootSet, "AttributeChange", 0, 0f, parent);
            SkillWorkbench.BindEntityRole(skill.RootSet, sub, 1, EntityType.Target);
            sub.StringValues[0] = "chp";
            sub.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
            var amtVar = skill.RootSet.Variables.Single(v => sub.inputPort[2].uid.Contains(v.Uid + "#0"));
            amtVar.Type = VariableType.DynamicVariable;
            amtVar.VariableUid = varUid;
            amtVar.Constant = fallback;

            if (!string.IsNullOrEmpty(boolGateUid))
            {
                var gate = SkillWorkbench.AddActionCondition(skill.RootSet, sub, "VariableCompare");
                gate.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
                var lhs = skill.RootSet.Variables.Single(v => gate.inputPort[0].uid.Contains(v.Uid + "#0"));
                lhs.Type = VariableType.DynamicVariable;
                lhs.VariableUid = boolGateUid;
                lhs.Constant = 1f;
                var rhs = skill.RootSet.Variables.Single(v => gate.inputPort[1].uid.Contains(v.Uid + "#0"));
                rhs.Type = VariableType.Constant;
                rhs.Constant = 1f;
            }
        }

        private static void PrepareRuntimeFixtures()
        {
            var existingVfx = FindAnyProjectileWithPrefab()?.settings?.prefabBinding?.Copy();

            // 1. Active skill dynamic variable normalization & default injection test graph
            var varSkill = NewAsset<GraphObject>("ActiveVarSkill");
            varSkill.useLocalCastRule = true;
            varSkill.localCastRule = new SkillTargetSelection();
            varSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "hitInt", type = SkillDynamicVariableType.Int, defaultValue = 15f });
            varSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "allowHit", type = SkillDynamicVariableType.Bool, defaultValue = 1f });
            WireDynamicDamageOnHit(varSkill, null, "hitInt", 1f, "allowHit");
            SaveAsset(varSkill, "ActiveVarSkill");

            // 2. Three-orb shared snap (0°, 120°, 240°) with external spinSpeed variable, radius=3m, box=0.7m
            var triSnap = NewAsset<SkillProjectileSnap>("TriOrbitSnap");
            triSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                prefabBinding = existingVfx,
                orbitRadius = 3f,
                orbitAngularSpeed = 360f,
                orbitSpeedVariableUid = "spinSpeed",
                orbitStartAngle = 0f,
                flightSeconds = 0.35f,
                pierce = true,
                maxHitActors = 8,
                repeatHits = false,
                hitBoxSize = new Vector3(0.7f, 1.8f, 0.7f)
            };
            SaveAsset(triSnap, "TriOrbitSnap");

            var triSkill = NewAsset<GraphObject>("TriOrbitSkill");
            triSkill.castWithoutTarget = true;
            triSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "spinSpeed", type = SkillDynamicVariableType.Float, defaultValue = 0f });
            triSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "orbDmg", type = SkillDynamicVariableType.Float, defaultValue = 10f });
            foreach (float phase in new[] { 0f, 120f, 240f })
            {
                var shot = SkillWorkbench.AddConfiguredAction(triSkill.RootSet, "Projectile", 0, 0f);
                shot.projectileSnap = triSnap;
                if (phase > 0f)
                {
                    var ov = triSnap.settings.Copy();
                    ov.orbitStartAngle = phase;
                    shot.SetProjectileOverride(SkillProjectile.Field.OrbitStartAngle, ov);
                }
                WireDynamicDamageOnHit(triSkill, shot, "orbDmg", 10f);
            }
            SaveAsset(triSkill, "TriOrbitSkill");

            // 3. Single piercing multi-revolution orbit sword (follows moving caster + repeatInterval)
            var followSnap = NewAsset<SkillProjectileSnap>("FollowOrbitSnap");
            followSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                prefabBinding = existingVfx?.Copy(),
                orbitRadius = 3f,
                orbitAngularSpeed = 360f,
                orbitSpeedVariableUid = "spinSpeed",
                orbitStartAngle = 0f,
                flightSeconds = 1.15f,
                pierce = true,
                maxHitActors = 5,
                repeatHits = true,
                repeatInterval = 0.45f,
                hitsPerActor = 3,
                hitBoxSize = new Vector3(0.9f, 1.8f, 0.9f)
            };
            SaveAsset(followSnap, "FollowOrbitSnap");

            var followSkill = NewAsset<GraphObject>("FollowOrbitSkill");
            followSkill.castWithoutTarget = true;
            followSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "spinSpeed", type = SkillDynamicVariableType.Float, defaultValue = 720f });
            var followShot = SkillWorkbench.AddConfiguredAction(followSkill.RootSet, "Projectile", 0, 0f);
            followShot.projectileSnap = followSnap;
            WireDynamicDamageOnHit(followSkill, followShot, "orbDmg", 10f);
            SaveAsset(followSkill, "FollowOrbitSkill");

            // 4. Non-piercing protective orbs (consumes single orb on first enemy, sibling continues)
            var burstSnap = NewAsset<SkillProjectileSnap>("BurstOrbitSnap");
            burstSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                orbitRadius = 3f,
                orbitAngularSpeed = 360f,
                orbitStartAngle = 0f,
                flightSeconds = 0.85f,
                pierce = false,
                hitBoxSize = new Vector3(0.8f, 1.8f, 0.8f)
            };
            SaveAsset(burstSnap, "BurstOrbitSnap");

            var burstSkill = NewAsset<GraphObject>("BurstOrbitSkill");
            burstSkill.castWithoutTarget = true;
            foreach (float phase in new[] { 0f, 180f })
            {
                var shot = SkillWorkbench.AddConfiguredAction(burstSkill.RootSet, "Projectile", 0, 0f);
                shot.projectileSnap = burstSnap;
                if (phase > 0f)
                {
                    var ov = burstSnap.settings.Copy();
                    ov.orbitStartAngle = phase;
                    shot.SetProjectileOverride(SkillProjectile.Field.OrbitStartAngle, ov);
                }
                WireDynamicDamageOnHit(burstSkill, shot, "orbDmg", 10f);
            }
            SaveAsset(burstSkill, "BurstOrbitSkill");

            // 5. Synchronous thorns passive that kills attacker on Contact (tests mid-frame sub-step abort!)
            var thornsPassive = NewAsset<PassiveSkillGraph>("ThornsKillPassive");
            thornsPassive.entry.eventType = PassiveTriggerEvent.OnCombatStage;
            thornsPassive.entry.stageMode = PassiveStageMode.Contact;
            thornsPassive.entry.stagePerspective = PassiveStagePerspective.VictimSelf;
            thornsPassive.entry.allyVictimTargetMode = PassiveTargetBindingMode.Attacker;
            var killAct = SkillWorkbench.AddConfiguredAction(thornsPassive.RootSet, "AttributeChange", 0, 0f);
            SkillWorkbench.ConfigurePassiveAction(thornsPassive, killAct);
            SkillWorkbench.BindEntityRole(thornsPassive.RootSet, killAct, 1, EntityType.Target);
            killAct.StringValues[0] = "chp";
            killAct.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
            var killVar = thornsPassive.RootSet.Variables.Single(v => killAct.inputPort[2].uid.Contains(v.Uid + "#0"));
            killVar.Constant = 99999f;
            SaveAsset(thornsPassive, "ThornsKillPassive");

            // 6. Type 1 — AimAtActor + Sine trajectoryRoll (0, +90, -90, 180) + Waypoints AlongCurveTangent
            var rollArcSnap = NewAsset<SkillProjectileSnap>("RollArcSnap");
            rollArcSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.AimAtActor,
                trajectory = SkillProjectile.TrajectoryType.Sine,
                sineAmplitude = new Vector3(0f, 2f, 0f),
                sineHalfWaves = 1,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.24f,
                pierce = true,
                maxHitActors = 8,
                hitRecipients = SkillProjectile.HitRecipients.FirstMatchingEntity,
                hitTagMode = SkillProjectile.TagMatch.Unrestricted,
                hitRelation = SkillProjectile.Relation.Enemy,
                hitBoxSize = new Vector3(0.45f, 0.45f, 0.45f)
            };
            SaveAsset(rollArcSnap, "RollArcSnap");

            var rollArcSkill = NewAsset<GraphObject>("RollArcSkill");
            rollArcSkill.useLocalCastRule = true;
            rollArcSkill.localCastRule = new SkillTargetSelection();
            foreach (float roll in new[] { 0f, 90f, -90f, 180f })
            {
                var node = SkillWorkbench.AddConfiguredAction(rollArcSkill.RootSet, "Projectile", 0, 0f);
                node.projectileSnap = rollArcSnap;
                if (Mathf.Abs(roll) > 0.001f)
                {
                    var ov = rollArcSnap.settings.Copy();
                    ov.trajectoryRoll = roll;
                    node.SetProjectileOverride(SkillProjectile.Field.TrajectoryRoll, ov);
                }
                WireDynamicDamageOnHit(rollArcSkill, node, "orbDmg", 10f);
            }
            SaveAsset(rollArcSkill, "RollArcSkill");

            var wpTangentSnap = NewAsset<SkillProjectileSnap>("WaypointTangentSnap");
            wpTangentSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.AimAtActor,
                trajectory = SkillProjectile.TrajectoryType.Waypoints,
                pathPoints = new List<ProjectilePathPoint> { new ProjectilePathPoint { progress = 0.5f, offset = new Vector3(0f, 4f, 0f) } },
                trajectoryRoll = 90f,
                pathFacing = SkillProjectile.PathFacingMode.AlongCurveTangent,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.40f,
                pierce = true,
                maxHitActors = 4,
                hitRecipients = SkillProjectile.HitRecipients.FirstMatchingEntity,
                hitTagMode = SkillProjectile.TagMatch.Unrestricted,
                hitRelation = SkillProjectile.Relation.Enemy,
                hitBoxSize = new Vector3(0.5f, 0.5f, 0.5f)
            };
            SaveAsset(wpTangentSnap, "WaypointTangentSnap");

            var wpTangentSkill = NewAsset<GraphObject>("WaypointTangentSkill");
            wpTangentSkill.useLocalCastRule = true;
            wpTangentSkill.localCastRule = new SkillTargetSelection();
            var wpNode = SkillWorkbench.AddConfiguredAction(wpTangentSkill.RootSet, "Projectile", 0, 0f);
            wpNode.projectileSnap = wpTangentSnap;
            WireDynamicDamageOnHit(wpTangentSkill, wpNode, "orbDmg", 10f);
            SaveAsset(wpTangentSkill, "WaypointTangentSkill");

            // 7. Type 2 — launchOffsetPivot + launchOffsetRotation (Ring Formation Spawn)
            var ringSpawnSnap = NewAsset<SkillProjectileSnap>("RingSpawnSnap");
            ringSpawnSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.CasterForward,
                maxDistance = 6f,
                launchOffset = new Vector3(0f, 2f, 0f),
                launchOffsetPivot = new Vector3(0f, 1f, 0f),
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.20f,
                hitBoxSize = new Vector3(0.35f, 0.35f, 0.35f)
            };
            SaveAsset(ringSpawnSnap, "RingSpawnSnap");

            var ringSpawnSkill = NewAsset<GraphObject>("RingSpawnSkill");
            ringSpawnSkill.castWithoutTarget = true;
            var ringNode = SkillWorkbench.AddConfiguredAction(ringSpawnSkill.RootSet, "Projectile", 0, 0f);
            ringNode.projectileSnap = ringSpawnSnap;
            var ringOv = ringSpawnSnap.settings.Copy();
            ringOv.launchOffsetRotation = new Vector3(0f, 0f, -90f);
            ringNode.SetProjectileOverride(SkillProjectile.Field.LaunchOffsetRotation, ringOv);
            WireDynamicDamageOnHit(ringSpawnSkill, ringNode, "orbDmg", 10f);
            SaveAsset(ringSpawnSkill, "RingSpawnSkill");

            // 8. Type 3 — visualRotation & syncVisualWithTrajectoryRoll (Tilted Slash HitBox)
            var slashSnap = NewAsset<SkillProjectileSnap>("SlashBoxSnap");
            slashSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.AimAtActor,
                trajectory = SkillProjectile.TrajectoryType.Straight,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.22f,
                pierce = true,
                maxHitActors = 4,
                hitRecipients = SkillProjectile.HitRecipients.FirstMatchingEntity,
                hitTagMode = SkillProjectile.TagMatch.Unrestricted,
                hitRelation = SkillProjectile.Relation.Enemy,
                hitBoxSize = new Vector3(4.0f, 0.2f, 0.6f)
            };
            SaveAsset(slashSnap, "SlashBoxSnap");

            var flatSlashSkill = NewAsset<GraphObject>("FlatSlashSkill");
            flatSlashSkill.useLocalCastRule = true;
            flatSlashSkill.localCastRule = new SkillTargetSelection();
            var flatSlashNode = SkillWorkbench.AddConfiguredAction(flatSlashSkill.RootSet, "Projectile", 0, 0f);
            flatSlashNode.projectileSnap = slashSnap;
            WireDynamicDamageOnHit(flatSlashSkill, flatSlashNode, "orbDmg", 10f);
            SaveAsset(flatSlashSkill, "FlatSlashSkill");

            var verticalSlashSkill = NewAsset<GraphObject>("VerticalSlashSkill");
            verticalSlashSkill.useLocalCastRule = true;
            verticalSlashSkill.localCastRule = new SkillTargetSelection();
            var vertSlashNode = SkillWorkbench.AddConfiguredAction(verticalSlashSkill.RootSet, "Projectile", 0, 0f);
            vertSlashNode.projectileSnap = slashSnap;
            var vertOv = slashSnap.settings.Copy();
            vertOv.visualRotation = new Vector3(0f, 0f, 90f);
            vertSlashNode.SetProjectileOverride(SkillProjectile.Field.VisualRotation, vertOv);
            WireDynamicDamageOnHit(verticalSlashSkill, vertSlashNode, "orbDmg", 10f);
            SaveAsset(verticalSlashSkill, "VerticalSlashSkill");

            var syncRollSlashSkill = NewAsset<GraphObject>("SyncRollSlashSkill");
            syncRollSlashSkill.useLocalCastRule = true;
            syncRollSlashSkill.localCastRule = new SkillTargetSelection();
            var syncSlashNode = SkillWorkbench.AddConfiguredAction(syncRollSlashSkill.RootSet, "Projectile", 0, 0f);
            syncSlashNode.projectileSnap = slashSnap;
            var syncOv = slashSnap.settings.Copy();
            syncOv.trajectory = SkillProjectile.TrajectoryType.Sine;
            syncOv.sineAmplitude = new Vector3(0f, 0.1f, 0f);
            syncOv.trajectoryRoll = 90f;
            syncOv.syncVisualWithTrajectoryRoll = true;
            syncSlashNode.SetProjectileOverride(
                SkillProjectile.Field.Trajectory | SkillProjectile.Field.SineAmplitude |
                SkillProjectile.Field.TrajectoryRoll | SkillProjectile.Field.SyncVisualRoll, syncOv);
            WireDynamicDamageOnHit(syncRollSlashSkill, syncSlashNode, "orbDmg", 10f);
            SaveAsset(syncRollSlashSkill, "SyncRollSlashSkill");

            // 9. Type 4 — CasterForward + launchAngles fan + Directional Sine curve
            var fanSnap = NewAsset<SkillProjectileSnap>("FanDirectionalSnap");
            fanSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.CasterForward,
                maxDistance = 8f,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.22f,
                hitBoxSize = new Vector3(0.5f, 0.5f, 0.5f)
            };
            SaveAsset(fanSnap, "FanDirectionalSnap");

            var fanSkill = NewAsset<GraphObject>("FanDirectionalSkill");
            fanSkill.castWithoutTarget = true;
            foreach (float yaw in new[] { -30f, 0f, 30f })
            {
                var node = SkillWorkbench.AddConfiguredAction(fanSkill.RootSet, "Projectile", 0, 0f);
                node.projectileSnap = fanSnap;
                if (Mathf.Abs(yaw) > 0.001f)
                {
                    var ov = fanSnap.settings.Copy();
                    ov.launchAngles = new Vector3(0f, yaw, 0f);
                    node.SetProjectileOverride(SkillProjectile.Field.LaunchAngles, ov);
                }
                WireDynamicDamageOnHit(fanSkill, node, "orbDmg", 10f);
            }
            SaveAsset(fanSkill, "FanDirectionalSkill");

            var dirSineSkill = NewAsset<GraphObject>("DirectionalSineSkill");
            dirSineSkill.castWithoutTarget = true;
            var dirSineNode = SkillWorkbench.AddConfiguredAction(dirSineSkill.RootSet, "Projectile", 0, 0f);
            dirSineNode.projectileSnap = fanSnap;
            var dirSineOv = fanSnap.settings.Copy();
            dirSineOv.launchAngles = new Vector3(0f, 30f, 0f);
            dirSineOv.trajectory = SkillProjectile.TrajectoryType.Sine;
            dirSineOv.sineAmplitude = new Vector3(0f, 2.5f, 0f);
            dirSineOv.sineHalfWaves = 1;
            dirSineOv.pierce = true;
            dirSineOv.maxHitActors = 4;
            dirSineNode.SetProjectileOverride(
                SkillProjectile.Field.LaunchAngles | SkillProjectile.Field.Trajectory |
                SkillProjectile.Field.SineAmplitude | SkillProjectile.Field.SineHalfWaves |
                SkillProjectile.Field.Pierce | SkillProjectile.Field.MaxHitActors, dirSineOv);
            WireDynamicDamageOnHit(dirSineSkill, dirSineNode, "orbDmg", 10f);
            SaveAsset(dirSineSkill, "DirectionalSineSkill");

            // 10. Type 5 — OrbitCaster + orbitPlaneAngles (Vertical 3D Orbit Ring)
            var vertOrbitSnap = NewAsset<SkillProjectileSnap>("VerticalOrbitSnap");
            vertOrbitSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.OrbitCaster,
                orbitRadius = 3f,
                orbitAngularSpeed = 360f,
                orbitStartAngle = 0f,
                orbitPlaneAngles = new Vector3(0f, 0f, 90f),
                flightSeconds = 0.45f,
                pierce = true,
                maxHitActors = 4,
                hitBoxSize = new Vector3(0.6f, 0.6f, 0.6f)
            };
            SaveAsset(vertOrbitSnap, "VerticalOrbitSnap");

            var vertOrbitSkill = NewAsset<GraphObject>("VerticalOrbitSkill");
            vertOrbitSkill.castWithoutTarget = true;
            var vertOrbitNode = SkillWorkbench.AddConfiguredAction(vertOrbitSkill.RootSet, "Projectile", 0, 0f);
            vertOrbitNode.projectileSnap = vertOrbitSnap;
            WireDynamicDamageOnHit(vertOrbitSkill, vertOrbitNode, "orbDmg", 10f);
            SaveAsset(vertOrbitSkill, "VerticalOrbitSkill");

            // 11. Type 6 — OffsetSpace.LaunchSocket + inheritSocketRoll (Live Bone Socket Rotation)
            var socketRollSnap = NewAsset<SkillProjectileSnap>("SocketRollSnap");
            socketRollSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.AimAtActor,
                launchBone = "RotatedWeaponSocket",
                launchOffset = new Vector3(0f, 0f, 2f),
                launchOffsetSpace = SkillProjectile.OffsetSpace.LaunchSocket,
                trajectory = SkillProjectile.TrajectoryType.Sine,
                sineAmplitude = new Vector3(0f, 2f, 0f),
                sineHalfWaves = 1,
                inheritSocketRoll = true,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.25f,
                pierce = true,
                maxHitActors = 4,
                hitRecipients = SkillProjectile.HitRecipients.FirstMatchingEntity,
                hitTagMode = SkillProjectile.TagMatch.Unrestricted,
                hitRelation = SkillProjectile.Relation.Enemy,
                hitBoxSize = new Vector3(0.45f, 0.45f, 0.45f)
            };
            SaveAsset(socketRollSnap, "SocketRollSnap");

            var socketRollSkill = NewAsset<GraphObject>("SocketRollSkill");
            socketRollSkill.useLocalCastRule = true;
            socketRollSkill.localCastRule = new SkillTargetSelection();
            var socketRollNode = SkillWorkbench.AddConfiguredAction(socketRollSkill.RootSet, "Projectile", 0, 0f);
            socketRollNode.projectileSnap = socketRollSnap;
            WireDynamicDamageOnHit(socketRollSkill, socketRollNode, "orbDmg", 10f);
            SaveAsset(socketRollSkill, "SocketRollSkill");

            // 12. Compound 4-Type VFX Prefab Scaling + Proportional HitBox Scaling Fixtures
            var scaleRootClip = new AnimationClip { name = "ScaleBoltRootAnim", legacy = true };
            scaleRootClip.SetCurve("", typeof(Transform), "localScale.x", AnimationCurve.Constant(0f, 1f, 1f));
            scaleRootClip.SetCurve("", typeof(Transform), "localScale.y", AnimationCurve.Constant(0f, 1f, 1f));
            scaleRootClip.SetCurve("", typeof(Transform), "localScale.z", AnimationCurve.Constant(0f, 1f, 1f));
            AssetDatabase.CreateAsset(scaleRootClip, Folder + "/ScaleBoltRootAnim.anim");

            var boltTempGo = new GameObject("CompoundScaleBolt");
            var legacyAnim = boltTempGo.AddComponent<Animation>();
            legacyAnim.clip = scaleRootClip;
            legacyAnim.AddClip(scaleRootClip, scaleRootClip.name);
            legacyAnim.playAutomatically = true;

            // (1) Normal MeshRenderer + embedded trigger SphereCollider
            var cubePart = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubePart.name = "NormalMeshPart";
            Mesh sharedCubeMesh = cubePart.GetComponent<MeshFilter>().sharedMesh;
            Material sharedDefaultMat = cubePart.GetComponent<MeshRenderer>().sharedMaterial;
            Object.DestroyImmediate(cubePart.GetComponent<Collider>());
            cubePart.transform.SetParent(boltTempGo.transform, false);
            cubePart.transform.localScale = new Vector3(0.4f, 0.4f, 1.2f);

            var embeddedColGo = new GameObject("EmbeddedSphereCollider");
            embeddedColGo.layer = LayerMask.NameToLayer("Ignore Raycast");
            embeddedColGo.transform.SetParent(boltTempGo.transform, false);
            var embeddedSphere = embeddedColGo.AddComponent<SphereCollider>();
            embeddedSphere.isTrigger = true;
            embeddedSphere.radius = 0.5f;

            // (2) Particle Mesh (RenderMode.Mesh + ScalingMode.Local + t=0 Burst(1))
            var meshPsGo = new GameObject("ParticleMeshSword");
            meshPsGo.transform.SetParent(boltTempGo.transform, false);
            meshPsGo.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
            var meshPs = meshPsGo.AddComponent<ParticleSystem>();
            var meshPsMain = meshPs.main;
            meshPsMain.scalingMode = ParticleSystemScalingMode.Local;
            meshPsMain.startSize = 1.0f;
            meshPsMain.startSpeed = 0f;
            meshPsMain.startLifetime = 5f;
            meshPsMain.playOnAwake = true;
            var meshPsEm = meshPs.emission;
            meshPsEm.enabled = true;
            meshPsEm.rateOverTime = 0f;
            meshPsEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var meshPsShape = meshPs.shape;
            meshPsShape.enabled = false;
            var meshPsr = meshPsGo.GetComponent<ParticleSystemRenderer>();
            meshPsr.renderMode = ParticleSystemRenderMode.Mesh;
            meshPsr.mesh = sharedCubeMesh;
            meshPsr.sharedMaterial = sharedDefaultMat;

            // (3) Normal Billboard Particles under (0.5, 0.5, 0.5) intermediate parent: Local mode + ParticleSystem.trails + Shape mode
            var halfParent = new GameObject("HalfScaleGroup").transform;
            halfParent.SetParent(boltTempGo.transform, false);
            halfParent.localScale = new Vector3(0.5f, 0.5f, 0.5f);

            var localBillboardGo = new GameObject("LocalBillboardPs");
            localBillboardGo.transform.SetParent(halfParent, false);
            var localPs = localBillboardGo.AddComponent<ParticleSystem>();
            var localMain = localPs.main;
            localMain.scalingMode = ParticleSystemScalingMode.Local;
            localMain.startSize = 0.6f;
            localMain.startSpeed = 0f;
            localMain.startLifetime = 5f;
            localMain.playOnAwake = true;
            var localEm = localPs.emission;
            localEm.rateOverTime = 0f;
            localEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var localTrails = localPs.trails;
            localTrails.enabled = true;
            localTrails.sizeAffectsWidth = false;
            localTrails.widthOverTrail = 0.5f;
            var localPsr = localBillboardGo.GetComponent<ParticleSystemRenderer>();
            localPsr.sharedMaterial = sharedDefaultMat;
            localPsr.trailMaterial = sharedDefaultMat;

            var shapeBillboardGo = new GameObject("ShapeBillboardPs");
            shapeBillboardGo.transform.SetParent(halfParent, false);
            var shapePs = shapeBillboardGo.AddComponent<ParticleSystem>();
            var shapeMain = shapePs.main;
            shapeMain.scalingMode = ParticleSystemScalingMode.Shape;
            shapeMain.startSize = 0.8f;
            shapeMain.startSpeed = 0f;
            shapeMain.startLifetime = 5f;
            shapeMain.playOnAwake = true;
            shapeBillboardGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = sharedDefaultMat;

            string boltPrefabPath = Folder + "/CompoundScaleBolt.prefab";
            var savedBoltPrefab = PrefabUtility.SaveAsPrefabAsset(boltTempGo, boltPrefabPath);
            Object.DestroyImmediate(boltTempGo);

            // (4) Trail Prefab (TrailRenderer + LineRenderer)
            var trailTempGo = new GameObject("CompoundScaleTrail");
            var trailComp = trailTempGo.AddComponent<TrailRenderer>();
            trailComp.time = 0.5f;
            trailComp.widthMultiplier = 0.4f;
            trailComp.minVertexDistance = 0.1f;
            trailComp.sharedMaterial = sharedDefaultMat;
            var lineGo = new GameObject("RibbonLine");
            lineGo.transform.SetParent(trailTempGo.transform, false);
            var lineComp = lineGo.AddComponent<LineRenderer>();
            lineComp.widthMultiplier = 0.2f;
            lineComp.sharedMaterial = sharedDefaultMat;
            string trailPrefabPath = Folder + "/CompoundScaleTrail.prefab";
            var savedTrailPrefab = PrefabUtility.SaveAsPrefabAsset(trailTempGo, trailPrefabPath);
            Object.DestroyImmediate(trailTempGo);

            var compoundScaleSnap = NewAsset<SkillProjectileSnap>("CompoundScaleSnap");
            compoundScaleSnap.settings = new SkillProjectile
            {
                launchDirection = SkillProjectile.LaunchDirection.CasterForward,
                maxDistance = 8f,
                progressMode = SkillProjectile.ProgressMode.Duration,
                flightSeconds = 0.30f,
                hitBoxSize = new Vector3(0.6f, 0.6f, 0.6f),
                prefabBinding = new SkillPrefabBinding { path = boltPrefabPath, guid = AssetDatabase.AssetPathToGUID(boltPrefabPath) },
                trailBinding = new SkillPrefabBinding { path = trailPrefabPath, guid = AssetDatabase.AssetPathToGUID(trailPrefabPath) }
            };
            SaveAsset(compoundScaleSnap, "CompoundScaleSnap");

            var unscaledHitBoxSkill = NewAsset<GraphObject>("UnscaledHitBoxSkill");
            unscaledHitBoxSkill.castWithoutTarget = true;
            var unscaledNode = SkillWorkbench.AddConfiguredAction(unscaledHitBoxSkill.RootSet, "Projectile", 0, 0f);
            unscaledNode.projectileSnap = compoundScaleSnap;
            WireDynamicDamageOnHit(unscaledHitBoxSkill, unscaledNode, "orbDmg", 10f);
            SaveAsset(unscaledHitBoxSkill, "UnscaledHitBoxSkill");

            var scaled25VfxSkill = NewAsset<GraphObject>("Scaled25VfxSkill");
            scaled25VfxSkill.castWithoutTarget = true;
            var scaled25Node = SkillWorkbench.AddConfiguredAction(scaled25VfxSkill.RootSet, "Projectile", 0, 0f);
            scaled25Node.projectileSnap = compoundScaleSnap;
            var ov25 = compoundScaleSnap.settings.Copy();
            ov25.projectileScale = 2.5f;
            scaled25Node.SetProjectileOverride(SkillProjectile.Field.ProjectileScale, ov25);
            WireDynamicDamageOnHit(scaled25VfxSkill, scaled25Node, "orbDmg", 10f);
            SaveAsset(scaled25VfxSkill, "Scaled25VfxSkill");

            var scaled30HitBoxSkill = NewAsset<GraphObject>("Scaled30HitBoxSkill");
            scaled30HitBoxSkill.castWithoutTarget = true;
            var scaled30Node = SkillWorkbench.AddConfiguredAction(scaled30HitBoxSkill.RootSet, "Projectile", 0, 0f);
            scaled30Node.projectileSnap = compoundScaleSnap;
            var ov30 = compoundScaleSnap.settings.Copy();
            ov30.projectileScale = 3.0f;
            scaled30Node.SetProjectileOverride(SkillProjectile.Field.ProjectileScale, ov30);
            WireDynamicDamageOnHit(scaled30HitBoxSkill, scaled30Node, "orbDmg", 10f);
            SaveAsset(scaled30HitBoxSkill, "Scaled30HitBoxSkill");

            // 13. Play Effect (OriginalSkillVisual stages 1, 2, 6 + InstantiateAction) Offset + Rotation + 4-Type Scale Fixtures
            var cueTempGo = Object.Instantiate(savedBoltPrefab);
            cueTempGo.name = "CompoundScaleCue";
            var cueTrailGo = new GameObject("CueTrailChild");
            cueTrailGo.transform.SetParent(cueTempGo.transform, false);
            var cueTrail = cueTrailGo.AddComponent<TrailRenderer>();
            cueTrail.time = 0.5f;
            cueTrail.widthMultiplier = 0.4f;
            cueTrail.minVertexDistance = 0.1f;
            cueTrail.sharedMaterial = sharedDefaultMat;
            var cueLineGo = new GameObject("CueRibbonLine");
            cueLineGo.transform.SetParent(cueTempGo.transform, false);
            var cueLine = cueLineGo.AddComponent<LineRenderer>();
            cueLine.widthMultiplier = 0.2f;
            cueLine.sharedMaterial = sharedDefaultMat;
            string cuePrefabPath = Folder + "/CompoundScaleCue.prefab";
            PrefabUtility.SaveAsPrefabAsset(cueTempGo, cuePrefabPath);
            Object.DestroyImmediate(cueTempGo);
            var cueBinding = new SkillPrefabBinding { path = cuePrefabPath, guid = AssetDatabase.AssetPathToGUID(cuePrefabPath) };

            GraphObject MakeVisualCueSkill(string assetName, int stage, OriginalSkillGraph.EffectCue cue, bool withHitTarget = false)
            {
                var sk = NewAsset<GraphObject>(assetName);
                if (withHitTarget)
                {
                    sk.useLocalCastRule = true;
                    sk.localCastRule = new SkillTargetSelection();
                }
                else
                {
                    sk.castWithoutTarget = true;
                }
                var act = SkillWorkbench.AddConfiguredAction(sk.RootSet, "OriginalSkillVisual", stage, 0f);
                act.visualEffect = cue;
                if (withHitTarget)
                {
                    SkillWorkbench.BindEntityRole(sk.RootSet, act, 2, EntityType.Target);
                    WireDynamicDamageOnHit(sk, act, "orbDmg", 10f);
                }
                return SaveAsset(sk, assetName);
            }

            MakeVisualCueSkill("CueWorldPoolSkill", 1, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                followBone = false,
                followRotation = false,
                offset = new Vector3(1.5f, 2.0f, 3.0f),
                rotation = new Vector3(0f, 0f, 90f),
                scale = 2.5f,
                duration = 0.45f
            });

            MakeVisualCueSkill("CueBoneParentSkill", 2, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                bone = "CueRotSocket",
                followBone = true,
                followRotation = true,
                offset = new Vector3(0f, 0f, 2.0f),
                rotation = new Vector3(0f, 0f, 90f),
                scale = 2.5f,
                duration = 0.45f
            });

            MakeVisualCueSkill("CueActorFollowSkill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                bone = "root",
                followBone = true,
                followRotation = false,
                triggerHit = false,
                offset = new Vector3(1.0f, 1.5f, 2.5f),
                rotation = new Vector3(0f, 0f, 90f),
                scale = 2.5f,
                duration = 0.45f
            });

            MakeVisualCueSkill("CueHitBoxBase10Skill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                onTarget = false,
                followBone = false,
                triggerHit = true,
                hitDelay = 0.03f,
                hitBoxSize = Vector3.one,
                scale = 1.0f,
                duration = 0.22f
            }, withHitTarget: true);

            MakeVisualCueSkill("CueHitBoxScale25Skill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                onTarget = false,
                followBone = false,
                triggerHit = true,
                hitDelay = 0.03f,
                hitBoxSize = Vector3.one,
                scale = 2.5f,
                duration = 0.22f
            }, withHitTarget: true);

            MakeVisualCueSkill("CueSlashFlatSkill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                onTarget = false,
                followBone = false,
                triggerHit = true,
                hitDelay = 0.02f,
                offset = new Vector3(0f, 0f, 4f),
                rotation = Vector3.zero,
                scale = 1.0f,
                hitBoxSize = new Vector3(4.0f, 0.2f, 0.6f),
                duration = 0.20f
            }, withHitTarget: true);

            MakeVisualCueSkill("CueSlashRotOnlySkill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                onTarget = false,
                followBone = false,
                triggerHit = true,
                hitDelay = 0.02f,
                offset = new Vector3(0f, 0f, 4f),
                rotation = new Vector3(0f, 0f, 90f),
                scale = 1.0f,
                hitBoxSize = new Vector3(4.0f, 0.2f, 0.6f),
                duration = 0.20f
            }, withHitTarget: true);

            MakeVisualCueSkill("CueSlashTriadSkill", 6, new OriginalSkillGraph.EffectCue
            {
                prefabBinding = cueBinding.Copy(),
                onTarget = false,
                followBone = false,
                triggerHit = true,
                hitDelay = 0.02f,
                offset = new Vector3(0f, 0f, 4f),
                rotation = new Vector3(0f, 0f, 90f),
                scale = 1.5f,
                hitBoxSize = new Vector3(4.0f, 0.2f, 0.6f),
                duration = 0.20f
            }, withHitTarget: true);

            var instScaleSkill = NewAsset<GraphObject>("InstantiateScaleSkill");
            instScaleSkill.castWithoutTarget = true;
            var instAct = SkillWorkbench.AddConfiguredAction(instScaleSkill.RootSet, "Instantiate", 0, 0f);
            SkillWorkbench.BindEntityRole(instScaleSkill.RootSet, instAct, 1, EntityType.Dealer);
            instAct.prefabBinding = cueBinding.Copy();
            instAct.StringValues[0] = cuePrefabPath;
            instAct.BoolValues[0] = true;  // asChild
            instAct.BoolValues[1] = true;  // setPos
            instAct.FloatValues[0] = 0.5f;
            instAct.FloatValues[1] = 1.5f;
            instAct.FloatValues[2] = 0.25f;
            instAct.BoolValues[2] = true;  // setAngle
            instAct.FloatValues[3] = 0f;
            instAct.FloatValues[4] = 0f;
            instAct.FloatValues[5] = 90f;
            instAct.BoolValues[3] = true;  // setScale
            instAct.BoolValues[4] = true;  // set_active
            var instScaleVar = instScaleSkill.RootSet.Variables.Single(v => instAct.inputPort[2].uid.Contains(v.Uid + "#0"));
            instScaleVar.Type = VariableType.Constant;
            instScaleVar.Constant = 2.0f;
            SaveAsset(instScaleSkill, "InstantiateScaleSkill");

            AssetDatabase.SaveAssets();
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        private static IEnumerator WaitUntil(Func<bool> predicate, string label, float timeout = 6f)
        {
            float end = Time.time + timeout;
            while (!predicate())
            {
                if (Time.time > end) throw new TimeoutException("等待超时：" + label);
                yield return null;
            }
        }

        private static EntityComponent SpawnActor(string name, string side, Vector3 pos)
        {
            var obj = new GameObject(name);
            obj.SetActive(false);
            SceneManager.MoveGameObjectToScene(obj, battle);
            var rootBone = new GameObject("root").transform;
            rootBone.SetParent(obj.transform, false);
            var actor = obj.AddComponent<EntityComponent>();
            actor.uid = templateUid;
            var body = obj.AddComponent<BoxCollider>();
            body.center = Vector3.up * 0.85f;
            body.size = new Vector3(0.5f, 1.7f, 0.5f);
            obj.AddComponent<DamageReciever>();
            obj.SetActive(true);
            actor.SetPosition(pos, false);
            actor.transform.rotation = Quaternion.identity;
            actor.mData.Tags.Clear();
            actor.mData.Tags.Add(side);
            actor.mData.GetAttributeData("hp").SetValue(1000f);
            actor.mData.GetAttributeData("chp").SetValue(1000f);
            Physics.SyncTransforms();
            return actor;
        }

        private static CombatDamage Cast(GraphObject graph, EntityComponent caster, EntityComponent target = null,
            params (string uid, float val)[] dynamicOverrides)
        {
            var go = new GameObject("OrbitTestCast_" + graph.name);
            SceneManager.MoveGameObjectToScene(go, battle);
            var dmg = go.AddComponent<CombatDamage>();
            dmg.enabled = false;
            dmg.PhysicsDetection = false;
            dmg.mGraph = graph;
            dmg.Init();
            foreach (var (uid, val) in dynamicOverrides)
                dmg.SetDynamicValue(uid, val);
            var roster = SkillCastTargets.Resolve(graph, caster.mData, target ? target.mData : null);
            Check(dmg.TryCastSkill(roster), "施放 " + graph.name);
            return dmg;
        }

        private static IEnumerator RunPlayModeChecks()
        {
            battle = SceneManager.GetActiveScene();
            SkillPreviewResources.EnsureInitialized();
            yield return WaitUntil(() => !SkillPreviewResources.IsLoading, "初始化资源");
            float prevTimeScale = Time.timeScale;
            Time.timeScale = 2f;

            var seed = GameManager.EntityManagerData.EntityData.EntityList
                .Select(e => GameManager.GetEntity(e.uid))
                .First(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("chp") != null && e.GetAttributeFloat("hp") >= 10);
            bool prevMulti = seed.MultipleInstances;
            seed.MultipleInstances = true;
            templateUid = seed.uid;

            var casts = new List<GameObject>();
            var actors = new List<EntityComponent>();
            GameObject lastSpawnedProjectile = null;
            GameObject lastSpawnedVisual = null;
            Vector3 lastSpawnPos = default;
            Quaternion lastSpawnRot = default;
            void OnTempCreated(GameObject go)
            {
                if (!go) return;
                if (go.name == "投射物")
                {
                    lastSpawnedProjectile = go;
                    lastSpawnPos = go.transform.position;
                    lastSpawnRot = go.transform.rotation;
                }
                else if (go.name != "技能特效池")
                {
                    lastSpawnedVisual = go;
                }
            }
            SkillPlayback.TemporaryObjectCreated += OnTempCreated;
            EntityComponent TrackActor(string name, string side, Vector3 pos)
            {
                var a = SpawnActor(name, side, pos);
                actors.Add(a);
                return a;
            }
            CombatDamage TrackCast(GraphObject g, EntityComponent c, EntityComponent t = null, params (string, float)[] vars)
            {
                var d = Cast(g, c, t, vars);
                casts.Add(d.gameObject);
                return d;
            }

            try
            {
                var varSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/ActiveVarSkill.asset");
                var triSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/TriOrbitSkill.asset");
                var followSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/FollowOrbitSkill.asset");
                var burstSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/BurstOrbitSkill.asset");

                var hero = TrackActor("Hero", "friendly", Vector3.zero);
                var foe1 = TrackActor("Foe1", "hostile", new Vector3(0f, 0f, 3f));

                // ------------------------------------------------------------------
                // 1. Active skill DynamicVariables default injection + Int/Bool normalization
                // ------------------------------------------------------------------
                TrackCast(varSkill, hero, foe1);
                yield return WaitSeconds(0.08f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 985f),
                    $"Active skill default hitInt=15 applied (chp={foe1.mData.GetAttributeFloat("chp")})");
                TrackCast(varSkill, hero, foe1, ("hitInt", 22.7f));
                yield return WaitSeconds(0.08f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 962f),
                    $"Active skill SetDynamicValue Int normalized 22.7 -> 23 (chp={foe1.mData.GetAttributeFloat("chp")})");
                var reused = TrackCast(varSkill, hero, foe1, ("hitInt", 50f), ("allowHit", 0f));
                yield return WaitSeconds(0.08f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 962f), "Active skill SetDynamicValue Bool=0 gates action");
                reused.ResetDynamicValues();
                Check(reused.TryCastSkill(SkillCastTargets.Resolve(varSkill, hero.mData, foe1.mData)), "Reused CombatDamage casts after ResetDynamicValues");
                yield return WaitSeconds(0.08f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 947f), "ResetDynamicValues restores hitInt=15 and allowHit=1 on reused CombatDamage");

                // ------------------------------------------------------------------
                // 2. Hollow interior & inter-orb gap safety + compound collider deduplication
                // ------------------------------------------------------------------
                // At R=3, 120° = (3*sin120°, 0, 3*cos120°) = (2.598, 0, -1.5); 60° gap = (2.598, 0, +1.5)
                foe1.SetPosition(new Vector3(0f, 0f, 1.2f), false);          // Inside hollow circle (1.2m < 3m) -> MUST NOT HIT
                var foeGap = TrackActor("FoeGap", "hostile", new Vector3(2.598f, 0f, 1.5f)); // On ring at 60° gap -> MUST NOT HIT
                var foe120 = TrackActor("Foe120", "hostile", new Vector3(2.598f, 0f, -1.5f)); // Right on 120° orb -> MUST HIT ONCE
                // Add a 2nd child collider + DamageReciever on foe120 to verify compound colliders share entity hit ledger
                var extraColGo = new GameObject("ExtraHitbox");
                extraColGo.transform.SetParent(foe120.transform, false);
                var extraBox = extraColGo.AddComponent<BoxCollider>();
                extraBox.center = Vector3.up * 0.9f;
                extraBox.size = new Vector3(0.55f, 1.7f, 0.55f);
                extraColGo.AddComponent<DamageReciever>();
                foe1.mData.GetAttributeData("chp").SetValue(1000f);
                Physics.SyncTransforms();

                TrackCast(triSkill, hero, null, ("spinSpeed", 0f), ("orbDmg", 25f));
                yield return WaitSeconds(0.45f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 1000f), "Hollow interior enemy (1.2m) not falsely hit");
                Check(Near(foeGap.mData.GetAttributeFloat("chp"), 1000f), "Ring gap enemy (60° between 0° and 120° orbs) not falsely hit");
                Check(Near(foe120.mData.GetAttributeFloat("chp"), 975f), $"120° orb hits compound-collider enemy once with external orbDmg=25 (chp={foe120.mData.GetAttributeFloat("chp")})");

                foeGap.gameObject.SetActive(false);
                foe120.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 3. Live follow moving caster +InterruptCast survival + external spinSpeed=720°/s repeat hits
                // ------------------------------------------------------------------
                foe1.SetPosition(new Vector3(0f, 0f, 13f), false); // Initially 13m away from hero at (0,0,0)
                foe1.mData.GetAttributeData("chp").SetValue(1000f);
                Physics.SyncTransforms();

                TrackCast(followSkill, hero, null, ("spinSpeed", 720f));
                yield return WaitSeconds(0.12f);
                hero.InterruptCast(); // Released orbit projectile must survive InterruptCast!
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 1000f), "Far enemy untouched before caster walks near");

                // Move caster to (0, 0, 10) -> foe1 at (0, 0, 13) is now right on the R=3m orbit!
                // Remaining flight ~1.03s at 720°/s (~2 full revolutions), repeatInterval=0.45s -> hits twice (20 dmg)
                hero.SetPosition(new Vector3(0f, 0f, 10f), false);
                Physics.SyncTransforms();
                yield return WaitSeconds(1.15f);
                float loss = 1000f - foe1.mData.GetAttributeFloat("chp");
                Check(Near(loss, 20f) || Near(loss, 30f),
                    $"Orbit sword followed moving caster to (0,0,10) and hit foe1 multiple revolutions (loss={loss})");

                // ------------------------------------------------------------------
                // 4. Non-piercing protective orbs: 1st orb consumed on FoeEast, 2nd orb continues
                // ------------------------------------------------------------------
                hero.SetPosition(Vector3.zero, false);
                foe1.SetPosition(new Vector3(3f, 0f, 0f), false); // 90° East
                var foeSouth = TrackActor("FoeSouth", "hostile", new Vector3(0f, 0f, -3f)); // 180° South (behind FoeEast for 0° orb, but t=0 for 180° orb!)
                foeSouth.SetPosition(new Vector3(-3f, 0f, 0f), false); // 270° West
                foe1.mData.GetAttributeData("chp").SetValue(1000f);
                foeSouth.mData.GetAttributeData("chp").SetValue(1000f);
                Physics.SyncTransforms();

                // 0° orb sweeps clockwise to 90° East (0.25s) -> hits foe1 and CONSUMES ITSELF (never reaches 270° West at 0.75s!)
                // 180° orb sweeps clockwise to 270° West (0.25s) -> hits foeSouth and CONSUMES ITSELF (never reaches 90° East at 0.75s!)
                TrackCast(burstSkill, hero);
                yield return WaitSeconds(0.95f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 990f) && Near(foeSouth.mData.GetAttributeFloat("chp"), 990f),
                    $"Each non-piercing orb consumed on its first contact without hitting second target (E={foe1.mData.GetAttributeFloat("chp")}, W={foeSouth.mData.GetAttributeFloat("chp")})");
                foeSouth.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 5. Registered-but-dead caster (chp = 0) + Caster retirement & same-template respawn isolation
                // ------------------------------------------------------------------
                var dyingCaster = TrackActor("DyingCaster", "friendly", new Vector3(-20f, 0f, 0f));
                foe1.SetPosition(new Vector3(-17f, 0f, 0f), false); // 90° East of (-20,0,0), takes 0.25s at 360°/s
                foe1.mData.GetAttributeData("chp").SetValue(1000f);
                Physics.SyncTransforms();
                TrackCast(followSkill, dyingCaster, null, ("spinSpeed", 360f));
                yield return WaitSeconds(0.05f);
                dyingCaster.mData.GetAttributeData("chp").SetValue(0f); // Still registered in scene, but chp == 0!
                yield return WaitSeconds(0.40f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 1000f), "Registered-but-dead caster (chp=0) immediately terminates orbit");
                dyingCaster.gameObject.SetActive(false);

                // Synchronous thorns kill on 1st contact at 25° during a guaranteed single-frame 288° sweep must NOT hit 75° target!
                var thornsPassive = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(Folder + "/ThornsKillPassive.asset");
                var thornsCaster = TrackActor("ThornsCaster", "friendly", new Vector3(-40f, 0f, 0f));
                var foeThorns = TrackActor("FoeThorns25", "hostile", new Vector3(-40f + 1.2679f, 0f, 2.7189f));    // 25°
                var foeAfter = TrackActor("FoeAfter75", "hostile", new Vector3(-40f + 2.8978f, 0f, 0.7765f));      // 75°
                ulong thornsSlot = PassiveSkillRunner.Equip(foeThorns.mData.RuntimeId, thornsPassive, 1);
                Check(thornsSlot != 0, "Equipped ThornsKillPassive on foeThorns");
                int prevCaptureRate = Time.captureFramerate;
                Time.captureFramerate = 25; // Deterministic 0.04s base step -> >280° swept in a single frame!
                try
                {
                    TrackCast(followSkill, thornsCaster, null, ("spinSpeed", 7200f));
                    yield return null;
                    yield return null;
                }
                finally
                {
                    Time.captureFramerate = prevCaptureRate;
                    PassiveSkillRunner.ClearEquipped(foeThorns.mData.RuntimeId);
                }
                Check(thornsCaster.mData.GetAttributeFloat("chp") <= 0f, "Thorns passive killed caster synchronously on 25° contact");
                Check(Near(foeAfter.mData.GetAttributeFloat("chp"), 1000f), "Mid-frame caster death aborted remaining sub-steps before 75° target in same frame");
                thornsCaster.gameObject.SetActive(false);
                foeThorns.gameObject.SetActive(false);
                foeAfter.gameObject.SetActive(false);

                var tempCaster = TrackActor("TempCaster", "friendly", new Vector3(20f, 0f, 0f));
                ulong oldCasterId = tempCaster.mData.RuntimeId;
                foe1.SetPosition(new Vector3(23f, 0f, 0f), false); // 90° East of (20,0,0), takes 0.25s at 360°/s
                foe1.mData.GetAttributeData("chp").SetValue(1000f);
                Physics.SyncTransforms();

                TrackCast(followSkill, tempCaster, null, ("spinSpeed", 360f));
                yield return WaitSeconds(0.05f);
                // Retire tempCaster BEFORE orb reaches 90°, then spawn same-template respawnCaster at exact same spot!
                Object.DestroyImmediate(tempCaster.gameObject);
                Check(GameManager.GetEntityByRuntimeId(oldCasterId) == null, "Retired caster RuntimeId cleared");
                var respawnCaster = TrackActor("RespawnCaster", "friendly", new Vector3(20f, 0f, 0f));
                Check(respawnCaster.mData.RuntimeId != oldCasterId, "Same-template respawn receives distinct RuntimeId");
                yield return WaitSeconds(0.45f);
                Check(Near(foe1.mData.GetAttributeFloat("chp"), 1000f), "Retired caster's orbit orb stopped immediately and did not bind to respawned actor");

                // Helper for compact 3D point targets centered directly on actor transform position
                EntityComponent TrackPointActor(string name, string side, Vector3 pos, float boxSize = 0.45f)
                {
                    var a = TrackActor(name, side, pos);
                    var col = a.GetComponent<BoxCollider>();
                    col.center = Vector3.zero;
                    col.size = Vector3.one * boxSize;
                    Physics.SyncTransforms();
                    return a;
                }

                // ------------------------------------------------------------------
                // 6. Type 1 — AimAtActor + Sine trajectoryRoll (0, +90, -90, 180) + Waypoints AlongCurveTangent
                // ------------------------------------------------------------------
                var rollArcSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/RollArcSkill.asset");
                var wpTangentSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/WaypointTangentSkill.asset");
                var c1 = TrackPointActor("Type1Caster", "friendly", new Vector3(100f, 5f, 0f));
                var t1 = TrackPointActor("Type1Aim", "hostile", new Vector3(100f, 5f, 10f), 0.55f);
                var midUp = TrackPointActor("MidUp", "hostile", new Vector3(100f, 7f, 5f));
                var midRight = TrackPointActor("MidRight", "hostile", new Vector3(102f, 5f, 5f));
                var midLeft = TrackPointActor("MidLeft", "hostile", new Vector3(98f, 5f, 5f));
                var midDown = TrackPointActor("MidDown", "hostile", new Vector3(100f, 3f, 5f));
                var midCenter = TrackPointActor("MidCenter", "hostile", new Vector3(100f, 5f, 5f));

                TrackCast(rollArcSkill, c1, t1);
                yield return WaitSeconds(0.35f);
                Check(Near(midUp.mData.GetAttributeFloat("chp"), 990f), "trajectoryRoll=0° hits +Y upward midpoint");
                Check(Near(midRight.mData.GetAttributeFloat("chp"), 990f), "trajectoryRoll=+90° hits +X right midpoint");
                Check(Near(midLeft.mData.GetAttributeFloat("chp"), 990f), "trajectoryRoll=-90° hits -X left midpoint");
                Check(Near(midDown.mData.GetAttributeFloat("chp"), 990f), "trajectoryRoll=180° hits -Y downward midpoint");
                Check(Near(midCenter.mData.GetAttributeFloat("chp"), 1000f), "Curved arcs bypass straight-line center bystander");
                Check(Near(t1.mData.GetAttributeFloat("chp"), 960f), "All 4 rolled arcs converge and hit final AimAtActor target");

                midUp.gameObject.SetActive(false);
                midRight.gameObject.SetActive(false);
                midLeft.gameObject.SetActive(false);
                midDown.gameObject.SetActive(false);
                midCenter.gameObject.SetActive(false);
                t1.mData.GetAttributeData("chp").SetValue(1000f);
                var wpMidRight = TrackPointActor("WpMidRight", "hostile", new Vector3(104f, 5f, 5f), 0.55f);

                lastSpawnedProjectile = null;
                TrackCast(wpTangentSkill, c1, t1);
                yield return WaitUntil(() => lastSpawnedProjectile != null, "WaypointTangent 投射物生成");
                Vector3 initialForward = lastSpawnRot * Vector3.forward;
                Check(initialForward.x > 0.05f,
                    $"Waypoints + trajectoryRoll=90° + AlongCurveTangent spawns aligned with outward right tangent (forward={initialForward})");
                yield return WaitSeconds(0.08f);
                Check(lastSpawnedProjectile != null && lastSpawnedProjectile.transform.forward.x > 0.45f,
                    $"AlongCurveTangent steers rightward along first half of rolled waypoint curve (forward={lastSpawnedProjectile?.transform.forward})");
                yield return WaitSeconds(0.42f);
                Check(Near(wpMidRight.mData.GetAttributeFloat("chp"), 990f) && Near(t1.mData.GetAttributeFloat("chp"), 990f),
                    "Rolled Waypoints projectile hits +4X midpoint and final target");
                c1.gameObject.SetActive(false);
                t1.gameObject.SetActive(false);
                wpMidRight.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 7. Type 2 — launchOffsetPivot + launchOffsetRotation (Ring Formation Spawn)
                // ------------------------------------------------------------------
                var ringSpawnSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/RingSpawnSkill.asset");
                var c2 = TrackPointActor("Type2Caster", "friendly", new Vector3(140f, 5f, 0f));
                var laneRotated = TrackPointActor("LaneRotated", "hostile", new Vector3(141f, 6f, 4f), 0.45f);
                var laneUnrotated = TrackPointActor("LaneUnrotated", "hostile", new Vector3(140f, 7f, 4f), 0.45f);

                lastSpawnedProjectile = null;
                TrackCast(ringSpawnSkill, c2);
                yield return WaitUntil(() => lastSpawnedProjectile != null, "RingSpawn 投射物生成");
                Check(Vector3.Distance(lastSpawnPos, new Vector3(141f, 6f, 0f)) < 0.05f,
                    $"launchOffset=(0,2,0) around pivot=(0,1,0) rotated (0,0,-90) spawns at (+1,1,0) in caster space (pos={lastSpawnPos})");
                yield return WaitSeconds(0.30f);
                Check(Near(laneRotated.mData.GetAttributeFloat("chp"), 990f) && Near(laneUnrotated.mData.GetAttributeFloat("chp"), 1000f),
                    "Rotated launch offset hits (+1,1,4) lane enemy and misses unrotated (0,2,4) lane");
                c2.gameObject.SetActive(false);
                laneRotated.gameObject.SetActive(false);
                laneUnrotated.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 8. Type 3 — visualRotation & syncVisualWithTrajectoryRoll (Tilted Slash HitBox)
                // ------------------------------------------------------------------
                var flatSlashSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/FlatSlashSkill.asset");
                var verticalSlashSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/VerticalSlashSkill.asset");
                var syncRollSlashSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/SyncRollSlashSkill.asset");
                var c3 = TrackPointActor("Type3Caster", "friendly", new Vector3(180f, 5f, 0f));
                var slashAim = TrackPointActor("SlashAim", "hostile", new Vector3(180f, 5f, 10f), 0.45f);
                var elevatedFoe = TrackPointActor("ElevatedSlashFoe", "hostile", new Vector3(180f, 6.5f, 5f), 0.4f);

                TrackCast(flatSlashSkill, c3, slashAim);
                yield return WaitSeconds(0.30f);
                Check(Near(elevatedFoe.mData.GetAttributeFloat("chp"), 1000f) && Near(slashAim.mData.GetAttributeFloat("chp"), 990f),
                    "Flat wide hitbox (4.0 x 0.2 x 0.6) with visualRotation=(0,0,0) misses elevated enemy at (0, 1.5, 5)");

                lastSpawnedProjectile = null;
                TrackCast(verticalSlashSkill, c3, slashAim);
                yield return WaitUntil(() => lastSpawnedProjectile != null, "VerticalSlash 投射物生成");
                Check(Mathf.Abs(Vector3.Dot(lastSpawnRot * Vector3.right, Vector3.up)) > 0.99f,
                    "visualRotation=(0,0,90) rotates projectileNode local X vertically");
                yield return WaitSeconds(0.30f);
                Check(Near(elevatedFoe.mData.GetAttributeFloat("chp"), 990f),
                    "Same wide flat hitbox rotated 90° via visualRotation=(0,0,90) HITS elevated enemy at (0, 1.5, 5)");

                elevatedFoe.mData.GetAttributeData("chp").SetValue(1000f);
                TrackCast(syncRollSlashSkill, c3, slashAim);
                yield return WaitSeconds(0.30f);
                Check(Near(elevatedFoe.mData.GetAttributeFloat("chp"), 990f),
                    "syncVisualWithTrajectoryRoll=true with trajectoryRoll=90° tilts hitbox and HITS elevated enemy at (0, 1.5, 5)");
                c3.gameObject.SetActive(false);
                slashAim.gameObject.SetActive(false);
                elevatedFoe.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 9. Type 4 — CasterForward + launchAngles fan (-30°, 0°, +30°) + Directional Sine curve
                // ------------------------------------------------------------------
                var fanSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/FanDirectionalSkill.asset");
                var dirSineSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/DirectionalSineSkill.asset");
                var c4 = TrackPointActor("Type4Caster", "friendly", new Vector3(220f, 5f, 0f));
                Vector3 c4Pos = c4.transform.position;
                var fanLeft30 = TrackPointActor("FanLeft30", "hostile", c4Pos + new Vector3(-3f, 0f, 5.19615f), 0.5f);
                var fanCenter0 = TrackPointActor("FanCenter0", "hostile", c4Pos + new Vector3(0f, 0f, 6f), 0.5f);
                var fanRight30 = TrackPointActor("FanRight30", "hostile", c4Pos + new Vector3(3f, 0f, 5.19615f), 0.5f);
                var fanGap15 = TrackPointActor("FanGap15", "hostile", c4Pos + new Vector3(1.5529f, 0f, 5.7956f), 0.4f);

                TrackCast(fanSkill, c4);
                yield return WaitSeconds(0.30f);
                Check(Near(fanLeft30.mData.GetAttributeFloat("chp"), 990f) &&
                      Near(fanCenter0.mData.GetAttributeFloat("chp"), 990f) &&
                      Near(fanRight30.mData.GetAttributeFloat("chp"), 990f) &&
                      Near(fanGap15.mData.GetAttributeFloat("chp"), 1000f),
                    "Directional fan launchAngles (-30°, 0°, +30°) hits all 3 fan targets while missing +15° gap");
                fanLeft30.gameObject.SetActive(false);
                fanCenter0.gameObject.SetActive(false);
                fanRight30.gameObject.SetActive(false);
                fanGap15.gameObject.SetActive(false);

                var dirSinePeak = TrackPointActor("DirSinePeak", "hostile", c4Pos + new Vector3(2f, 2.5f, 3.4641f), 0.55f);
                var dirSineFlat = TrackPointActor("DirSineFlat", "hostile", c4Pos + new Vector3(2f, 0f, 3.4641f), 0.45f);
                TrackCast(dirSineSkill, c4);
                yield return WaitSeconds(0.30f);
                Check(Near(dirSinePeak.mData.GetAttributeFloat("chp"), 990f) && Near(dirSineFlat.mData.GetAttributeFloat("chp"), 1000f),
                    "Directional Sine curve follows upward arc along +30° deflected ray and misses flat straight-line point");
                c4.gameObject.SetActive(false);
                dirSinePeak.gameObject.SetActive(false);
                dirSineFlat.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 10. Type 5 — OrbitCaster + orbitPlaneAngles (Vertical 3D Orbit Ring)
                // ------------------------------------------------------------------
                var vertOrbitSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/VerticalOrbitSkill.asset");
                var c5 = TrackPointActor("Type5Caster", "friendly", new Vector3(260f, 5f, 0f));
                var overheadFoe = TrackPointActor("OverheadFoe", "hostile", new Vector3(260f, 8f, 0f), 0.55f);
                var sideBystander = TrackPointActor("GroundSideBystander", "hostile", new Vector3(263f, 5f, 0f), 0.55f);

                TrackCast(vertOrbitSkill, c5);
                yield return WaitSeconds(0.55f);
                Check(Near(overheadFoe.mData.GetAttributeFloat("chp"), 990f) && Near(sideBystander.mData.GetAttributeFloat("chp"), 1000f),
                    "OrbitCaster with orbitPlaneAngles=(0,0,90) sweeps vertically into +Y overhead target and misses ground-plane side bystander");
                c5.gameObject.SetActive(false);
                overheadFoe.gameObject.SetActive(false);
                sideBystander.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 11. Type 6 — OffsetSpace.LaunchSocket + inheritSocketRoll (Live Bone Socket Rotation)
                // ------------------------------------------------------------------
                var socketRollSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/SocketRollSkill.asset");
                var c6 = TrackPointActor("Type6Caster", "friendly", new Vector3(300f, 5f, 0f));
                var socketBone = new GameObject("RotatedWeaponSocket").transform;
                socketBone.SetParent(c6.transform, false);
                socketBone.localPosition = Vector3.zero;
                socketBone.localEulerAngles = new Vector3(0f, 90f, 45f);

                var socketAim = TrackPointActor("SocketAim", "hostile", new Vector3(312f, 5f, 0f), 0.55f);
                var rolledMidFoe = TrackPointActor("RolledMidFoe", "hostile", new Vector3(307f, 5f + 1.4142f, 1.4142f), 0.55f);
                var unrolledTopBystander = TrackPointActor("UnrolledTopBystander", "hostile", new Vector3(307f, 7f, 0f), 0.45f);
                var rootSpaceBystander = TrackPointActor("RootSpaceBystander", "hostile", new Vector3(300f, 5f, 2f), 0.45f);

                lastSpawnedProjectile = null;
                TrackCast(socketRollSkill, c6, socketAim);
                yield return WaitUntil(() => lastSpawnedProjectile != null, "SocketRoll 投射物生成");
                Check(Vector3.Distance(lastSpawnPos, new Vector3(302f, 5f, 0f)) < 0.05f,
                    $"OffsetSpace.LaunchSocket transforms (0,0,2) by bone rotation (0,90,45) to (+2,0,0) (pos={lastSpawnPos})");
                yield return WaitSeconds(0.35f);
                Check(Near(rootSpaceBystander.mData.GetAttributeFloat("chp"), 1000f) &&
                      Near(unrolledTopBystander.mData.GetAttributeFloat("chp"), 1000f) &&
                      Near(rolledMidFoe.mData.GetAttributeFloat("chp"), 990f) &&
                      Near(socketAim.mData.GetAttributeFloat("chp"), 990f),
                    "inheritSocketRoll rolls Sine curve plane by live bone's 45° roll while OffsetSpace.LaunchSocket launches from socket-rotated origin");
                c6.gameObject.SetActive(false);
                socketAim.gameObject.SetActive(false);
                rolledMidFoe.gameObject.SetActive(false);
                unrolledTopBystander.gameObject.SetActive(false);
                rootSpaceBystander.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 12. 4-Type VFX Scaling (Normal Mesh + Particle Mesh + Normal Particle + Trail) & Proportional HitBox Scaling
                // ------------------------------------------------------------------
                var unscaledHitBoxSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/UnscaledHitBoxSkill.asset");
                var scaled25VfxSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/Scaled25VfxSkill.asset");
                var scaled30HitBoxSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/Scaled30HitBoxSkill.asset");

                var c7 = TrackPointActor("ScaleCaster", "friendly", new Vector3(350f, 5f, 0f));
                // Lateral enemy 1.1m off the +Z flight axis (boxSize=0.45m -> 0.225m half-extent):
                // At 1.0x scale: 0.6m box (0.3m half-extent) + 0.225m = 0.525m < 1.1m -> MISS!
                // At 3.0x scale: 1.8m box (0.9m half-extent) + 0.225m = 1.125m > 1.1m -> HIT!
                var lateralFoe = TrackPointActor("LateralScaleFoe", "hostile", new Vector3(351.1f, 5f, 4f), 0.45f);

                TrackCast(unscaledHitBoxSkill, c7);
                yield return WaitSeconds(0.38f);
                Check(Near(lateralFoe.mData.GetAttributeFloat("chp"), 1000f),
                    "Default 1.0x projectileScale keeps 0.6m hitbox and misses 1.1m lateral enemy");

                // Cast 2.5x node-override projectile and inspect all 4 live VFX component types while in flight!
                lastSpawnedProjectile = null;
                TrackCast(scaled25VfxSkill, c7);
                yield return WaitUntil(() => lastSpawnedProjectile != null, "Scaled25 投射物生成");
                // Yield 2 frames so ParticleSystem t=0 bursts and legacy root Animation clip both tick!
                yield return null;
                yield return null;

                var boltSlotTf = lastSpawnedProjectile.transform.Find("剑身");
                var trailSlotTf = lastSpawnedProjectile.transform.Find("拖尾");
                Check(boltSlotTf != null && trailSlotTf != null, "Both boltSlot and trailSlot spawned on scaled projectile");
                Check(Vector3.Distance(boltSlotTf.localScale, Vector3.one * 2.5f) < 0.001f &&
                      Vector3.Distance(trailSlotTf.localScale, Vector3.one * 2.5f) < 0.001f,
                    $"Slot wrapper transforms hold 2.5x scale (bolt={boltSlotTf.localScale}, trail={trailSlotTf.localScale})");

                // (1) Normal MeshRenderer bounds & embedded SphereCollider bounds (must NOT be reset by root Animation clip!)
                var normalMeshRenderer = boltSlotTf.GetComponentsInChildren<MeshRenderer>(true).Single(r => r.name == "NormalMeshPart");
                Check(Vector3.Distance(normalMeshRenderer.bounds.size, new Vector3(1.0f, 1.0f, 3.0f)) < 0.02f,
                    $"Normal MeshRenderer scaled 2.5x without root Animation clip overwrite (bounds={normalMeshRenderer.bounds.size})");
                var embeddedSphereCol = boltSlotTf.GetComponentInChildren<SphereCollider>(true);
                Check(embeddedSphereCol != null && Vector3.Distance(embeddedSphereCol.bounds.size, new Vector3(2.5f, 2.5f, 2.5f)) < 0.02f,
                    $"Prefab-embedded SphereCollider bounds scaled 2.5x proportionally (bounds={embeddedSphereCol?.bounds.size})");

                // (2) Particle Mesh (Local -> Hierarchy, lossyScale = 2.5 * 0.8 = 2.0, t=0 burst particleCount == 1)
                var particleMeshPs = boltSlotTf.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "ParticleMeshSword");
                Check(particleMeshPs.main.scalingMode == ParticleSystemScalingMode.Hierarchy &&
                      Vector3.Distance(particleMeshPs.transform.lossyScale, new Vector3(2.0f, 2.0f, 2.0f)) < 0.01f &&
                      particleMeshPs.particleCount == 1,
                    $"Local-mode ParticleSystemRenderMode.Mesh promoted to Hierarchy at 2.0x lossyScale with t=0 burst re-emitted (count={particleMeshPs.particleCount})");

                // (3) Normal Billboard Particles under 0.5x intermediate parent (Local compensated by 2.0x startSize, Shape scaled by 2.5x, ParticleSystem.trails scaled by 2.5x)
                var localBillboardPs = boltSlotTf.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "LocalBillboardPs");
                Check(localBillboardPs.main.scalingMode == ParticleSystemScalingMode.Hierarchy &&
                      Near(localBillboardPs.main.startSize.constant, 1.2f, 0.01f) &&
                      Near(localBillboardPs.trails.widthOverTrail.constant, 1.25f, 0.01f),
                    $"Local-mode child particle compensated 0.5x parent (startSize={localBillboardPs.main.startSize.constant}) and scaled ParticleSystem.trails width 2.5x ({localBillboardPs.trails.widthOverTrail.constant})");

                var shapeBillboardPs = boltSlotTf.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "ShapeBillboardPs");
                Check(Near(shapeBillboardPs.main.startSize.constant, 2.0f, 0.01f),
                    $"Shape-mode particle startSize scaled 2.5x (0.8 -> {shapeBillboardPs.main.startSize.constant})");

                // (4) TrailRenderer & LineRenderer on trailSlot scaled 2.5x
                var liveTrail = trailSlotTf.GetComponentInChildren<TrailRenderer>(true);
                var liveLine = trailSlotTf.GetComponentInChildren<LineRenderer>(true);
                Check(liveTrail != null && Near(liveTrail.widthMultiplier, 1.0f, 0.01f) &&
                      liveLine != null && Near(liveLine.widthMultiplier, 0.5f, 0.01f),
                    $"TrailRenderer width (0.4 -> {liveTrail?.widthMultiplier}) and LineRenderer width (0.2 -> {liveLine?.widthMultiplier}) scaled 2.5x");

                yield return WaitSeconds(0.38f);

                // Also verify non-uniform 3D Particle Mesh promotion in Shape mode
                var nonUniGo = new GameObject("NonUniMeshPsTest");
                var nonUniPs = nonUniGo.AddComponent<ParticleSystem>();
                var nonUniMain = nonUniPs.main;
                nonUniMain.scalingMode = ParticleSystemScalingMode.Shape;
                nonUniMain.startSize = 2.0f;
                var nonUniPsr = nonUniGo.GetComponent<ParticleSystemRenderer>();
                nonUniPsr.renderMode = ParticleSystemRenderMode.Mesh;
                SkillEffectScale.Apply(nonUniGo, new Vector3(3.0f, 1.0f, 1.5f), scaleAppliedOnRootInstance: false);
                Check(nonUniPs.main.startSize3D &&
                      Near(nonUniPs.main.startSizeX.constant, 6.0f, 0.01f) &&
                      Near(nonUniPs.main.startSizeY.constant, 2.0f, 0.01f) &&
                      Near(nonUniPs.main.startSizeZ.constant, 3.0f, 0.01f),
                    "Non-uniform Shape-mode Particle Mesh promotes startSize3D accurately");
                Object.DestroyImmediate(nonUniGo);

                // Proportional HitBox Scaling at 3.0x per-node override MUST HIT the 1.1m lateral enemy!
                TrackCast(scaled30HitBoxSkill, c7);
                yield return WaitSeconds(0.38f);
                Check(Near(lateralFoe.mData.GetAttributeFloat("chp"), 990f),
                    $"3.0x projectileScale node override proportionally scales 0.6m hitbox to 1.8m and HITS 1.1m lateral enemy (chp={lateralFoe.mData.GetAttributeFloat("chp")})");

                c7.gameObject.SetActive(false);
                lateralFoe.gameObject.SetActive(false);

                // ------------------------------------------------------------------
                // 13. Play Effect (OriginalSkillVisual Stages 1, 2, 6 + InstantiateAction) Offset + Rotation + 4-Type Scale
                // ------------------------------------------------------------------
                void AssertCompoundCueScaled(Transform cueRoot, float expectedFactor, string modeLabel)
                {
                    Physics.SyncTransforms();
                    var meshR = cueRoot.GetComponentsInChildren<MeshRenderer>(true).Single(r => r.name == "NormalMeshPart");
                    Check(Vector3.Distance(meshR.transform.lossyScale, new Vector3(0.4f, 0.4f, 1.2f) * expectedFactor) < 0.02f,
                        $"{modeLabel}: NormalMeshPart lossyScale scaled {expectedFactor}x without root Animation overwrite ({meshR.transform.lossyScale})");
                    var sphereCol = cueRoot.GetComponentInChildren<SphereCollider>(true);
                    Check(sphereCol != null && Vector3.Distance(sphereCol.bounds.size, Vector3.one * expectedFactor) < 0.03f,
                        $"{modeLabel}: Embedded SphereCollider bounds scaled {expectedFactor}x ({sphereCol?.bounds.size})");
                    var pMesh = cueRoot.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "ParticleMeshSword");
                    Check(pMesh.main.scalingMode == ParticleSystemScalingMode.Hierarchy &&
                          Vector3.Distance(pMesh.transform.lossyScale, Vector3.one * (0.8f * expectedFactor)) < 0.02f &&
                          pMesh.particleCount == 1,
                        $"{modeLabel}: Local ParticleMeshSword promoted to Hierarchy at {0.8f * expectedFactor}x with t=0 burst ({pMesh.particleCount})");
                    var pLocal = cueRoot.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "LocalBillboardPs");
                    Check(pLocal.main.scalingMode == ParticleSystemScalingMode.Hierarchy &&
                          Near(pLocal.main.startSize.constant, 1.2f, 0.01f) &&
                          Near(pLocal.trails.widthOverTrail.constant, 0.5f * expectedFactor, 0.01f),
                        $"{modeLabel}: Local child particle compensated 0.5x parent and scaled trails width {expectedFactor}x ({pLocal.trails.widthOverTrail.constant})");
                    var pShape = cueRoot.GetComponentsInChildren<ParticleSystem>(true).Single(p => p.name == "ShapeBillboardPs");
                    Check(Near(pShape.main.startSize.constant, 0.8f * expectedFactor, 0.01f),
                        $"{modeLabel}: Shape particle startSize scaled {expectedFactor}x ({pShape.main.startSize.constant})");
                    var tr = cueRoot.GetComponentInChildren<TrailRenderer>(true);
                    var lr = cueRoot.GetComponentInChildren<LineRenderer>(true);
                    Check(tr != null && Near(tr.widthMultiplier, 0.4f * expectedFactor, 0.01f) &&
                          lr != null && Near(lr.widthMultiplier, 0.2f * expectedFactor, 0.01f),
                        $"{modeLabel}: TrailRenderer ({tr?.widthMultiplier}) and LineRenderer ({lr?.widthMultiplier}) scaled {expectedFactor}x");
                }

                var cueWorldPoolSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueWorldPoolSkill.asset");
                var cueBoneParentSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueBoneParentSkill.asset");
                var cueActorFollowSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueActorFollowSkill.asset");
                var cueHitBoxBase10Skill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueHitBoxBase10Skill.asset");
                var cueHitBoxScale25Skill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueHitBoxScale25Skill.asset");
                var cueSlashFlatSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueSlashFlatSkill.asset");
                var cueSlashRotOnlySkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueSlashRotOnlySkill.asset");
                var cueSlashTriadSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/CueSlashTriadSkill.asset");
                var instScaleSkill = AssetDatabase.LoadAssetAtPath<GraphObject>(Folder + "/InstantiateScaleSkill.asset");

                var c8 = TrackPointActor("CueScaleCaster", "friendly", new Vector3(400f, 5f, 0f));
                var cueSocket = new GameObject("CueRotSocket").transform;
                cueSocket.SetParent(c8.transform, false);
                cueSocket.localPosition = new Vector3(0f, 1f, 0f);
                cueSocket.localEulerAngles = new Vector3(0f, 90f, 0f);

                // (a) Mode 1: !followBone (SkillWorldEffectPlayback) — offset=(1.5, 2.0, 3.0), rotation=(0, 0, 90), scale=2.5
                lastSpawnedVisual = null;
                TrackCast(cueWorldPoolSkill, c8);
                yield return WaitUntil(() => lastSpawnedVisual != null, "CueWorldPool 生成");
                yield return null;
                yield return null;
                Check(Vector3.Distance(lastSpawnedVisual.transform.position, new Vector3(401.5f, 7.0f, 3.0f)) < 0.02f &&
                      Quaternion.Angle(lastSpawnedVisual.transform.rotation, Quaternion.Euler(0f, 0f, 90f)) < 0.5f,
                    $"ShowCue Mode 1 (!followBone) applies offset & rotation accurately (pos={lastSpawnedVisual.transform.position}, rot={lastSpawnedVisual.transform.rotation.eulerAngles})");
                AssertCompoundCueScaled(lastSpawnedVisual.transform, 2.5f, "ShowCue Mode 1 (!followBone)");

                // (b) Mode 2: followBone && followRotation (bone-parented slot on 90°-yaw CueRotSocket) — offset=(0, 0, 2.0) -> +2X, rotation=(0, 0, 90), scale=2.5
                lastSpawnedVisual = null;
                TrackCast(cueBoneParentSkill, c8);
                yield return WaitUntil(() => lastSpawnedVisual != null && lastSpawnedVisual.name == "技能挂点特效", "CueBoneParent 生成");
                yield return null;
                yield return null;
                Quaternion expectedSocketRot = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(0f, 0f, 90f);
                Check(Vector3.Distance(lastSpawnedVisual.transform.position, new Vector3(402.0f, 6.0f, 0f)) < 0.02f &&
                      Quaternion.Angle(lastSpawnedVisual.transform.rotation, expectedSocketRot) < 0.5f,
                    $"ShowCue Mode 2 (followBone && followRotation) applies bone-space offset & local rotation without scale distortion (pos={lastSpawnedVisual.transform.position})");
                AssertCompoundCueScaled(lastSpawnedVisual.transform, 2.5f, "ShowCue Mode 2 (followBone && followRotation)");

                // (c) Mode 3: followBone && !followRotation (actor-follow slot) — offset=(1.0, 1.5, 2.5), rotation=(0, 0, 90), scale=2.5 + actor move & turn!
                lastSpawnedVisual = null;
                TrackCast(cueActorFollowSkill, c8);
                yield return WaitUntil(() => lastSpawnedVisual != null && lastSpawnedVisual.name == "技能跟随特效", "CueActorFollow 生成");
                yield return null;
                yield return null;
                Check(Vector3.Distance(lastSpawnedVisual.transform.position, new Vector3(401.0f, 6.5f, 2.5f)) < 0.02f &&
                      Quaternion.Angle(lastSpawnedVisual.transform.rotation, Quaternion.Euler(0f, 0f, 90f)) < 0.5f,
                    $"ShowCue Mode 3 (followBone && !followRotation) preserves offset across SyncActorFollow frames (pos={lastSpawnedVisual.transform.position})");
                // Move caster by (+5, 0, +10) and yield 2 frames -> SyncActorFollow must track caster + offset while keeping initial world rotation!
                c8.SetPosition(new Vector3(405f, 5f, 10f), false);
                yield return null;
                yield return null;
                Check(Vector3.Distance(lastSpawnedVisual.transform.position, new Vector3(406.0f, 6.5f, 12.5f)) < 0.02f &&
                      Quaternion.Angle(lastSpawnedVisual.transform.rotation, Quaternion.Euler(0f, 0f, 90f)) < 0.5f,
                    $"ShowCue Mode 3 tracks moving caster while preserving cue.offset (pos={lastSpawnedVisual.transform.position})");
                AssertCompoundCueScaled(lastSpawnedVisual.transform, 2.5f, "ShowCue Mode 3 (followBone && !followRotation)");

                // (d) Stage 6 triggerHit proportional HitBox scaling (1.0m base box vs 2.5x scaled 2.5m box against 1.1m lateral enemy)
                c8.SetPosition(new Vector3(400f, 5f, 0f), false);
                var cueSideFoe = TrackPointActor("CueSideFoe", "hostile", new Vector3(401.1f, 5f, 0f), 0.45f);
                TrackCast(cueHitBoxBase10Skill, c8, cueSideFoe);
                yield return WaitSeconds(0.10f);
                Check(Near(cueSideFoe.mData.GetAttributeFloat("chp"), 1000f),
                    "Stage 6 OriginalSkillVisual at default 1.0x scale keeps 1.0m hitbox and misses 1.1m enemy");
                TrackCast(cueHitBoxScale25Skill, c8, cueSideFoe);
                yield return WaitSeconds(0.10f);
                Check(Near(cueSideFoe.mData.GetAttributeFloat("chp"), 990f),
                    $"Stage 6 OriginalSkillVisual at 2.5x scale proportionally scales 1.0m hitbox to 2.5m and HITS 1.1m enemy (chp={cueSideFoe.mData.GetAttributeFloat("chp")})");
                cueSideFoe.gameObject.SetActive(false);

                // (e) Stage 6 triggerHit combined Offset (0, 0, 4m) + Rotation (0, 0, 90°) + Scale (1.5x) on flat wide (4.0 x 0.2 x 0.6) hitbox
                var elevatedAheadFoe = TrackPointActor("ElevatedAheadFoe", "hostile", new Vector3(400f, 5f + 2.35f, 4f), 0.30f);
                var originBystander = TrackPointActor("OriginBystander", "hostile", new Vector3(400f, 5f, 0f), 0.30f);
                TrackCast(cueSlashFlatSkill, c8, elevatedAheadFoe);
                yield return WaitSeconds(0.08f);
                Check(Near(elevatedAheadFoe.mData.GetAttributeFloat("chp"), 1000f),
                    "Stage 6 flat hitbox (4.0 x 0.2 x 0.6) unrotated at offset=(0,0,4) misses +2.35m elevated enemy");
                TrackCast(cueSlashRotOnlySkill, c8, elevatedAheadFoe);
                yield return WaitSeconds(0.08f);
                Check(Near(elevatedAheadFoe.mData.GetAttributeFloat("chp"), 1000f),
                    "Stage 6 hitbox rotated 90° at 1.0x scale (2.0m half-height + 0.15m target = 2.15m < 2.35m) still misses before scaling");
                TrackCast(cueSlashTriadSkill, c8, originBystander);
                yield return WaitSeconds(0.08f);
                Check(Near(originBystander.mData.GetAttributeFloat("chp"), 1000f),
                    "Stage 6 offset=(0,0,4) shifts hitbox 4m ahead so bystander at caster origin (0,0,0) is untouched");
                TrackCast(cueSlashTriadSkill, c8, elevatedAheadFoe);
                yield return WaitSeconds(0.08f);
                Check(Near(elevatedAheadFoe.mData.GetAttributeFloat("chp"), 990f),
                    "Stage 6 combined offset=(0,0,4) + rotation=(0,0,90) + scale=1.5x (3.0m half-height) HITS +2.35m elevated enemy 4m ahead");
                elevatedAheadFoe.gameObject.SetActive(false);
                originBystander.gameObject.SetActive(false);

                // (f) InstantiateAction with setPos=(0.5, 1.5, 0.25), setAngle=(0, 0, 90), setScale=true (scale_multiplier=2.0f)
                lastSpawnedVisual = null;
                TrackCast(instScaleSkill, c8);
                yield return WaitUntil(() => lastSpawnedVisual != null && lastSpawnedVisual.name.StartsWith("Instantiate_", StringComparison.Ordinal), "InstantiateScale 生成");
                yield return null;
                yield return null;
                var instSlot = lastSpawnedVisual.GetComponent<SkillOwnedPrefabSlot>();
                Check(instSlot != null && instSlot.Instance != null, "InstantiateAction spawned active SkillOwnedPrefabSlot instance");
                Check(Vector3.Distance(instSlot.transform.localPosition, new Vector3(0.5f, 1.5f, 0.25f)) < 0.01f &&
                      Quaternion.Angle(instSlot.Instance.transform.localRotation, Quaternion.Euler(0f, 0f, 90f)) < 0.5f,
                    $"InstantiateAction applies localPosition without scale multiplication and localEulerAngles (pos={instSlot.transform.localPosition})");
                AssertCompoundCueScaled(instSlot.transform, 2.0f, "InstantiateAction (scaleMul=2.0)");
                instSlot.DisposeSlot();

                c8.gameObject.SetActive(false);

                // Wait for any remaining slots/effects to drain cleanly
                yield return WaitUntil(() =>
                    SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                    !Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true).Any(s => s && !s.IsDisposed),
                    "drain orbit VFX slots");
            }
            finally
            {
                SkillPlayback.TemporaryObjectCreated -= OnTempCreated;
                Time.timeScale = prevTimeScale;
                seed.MultipleInstances = prevMulti;
                foreach (var c in casts) if (c) Object.DestroyImmediate(c);
                foreach (var a in actors) if (a) Object.DestroyImmediate(a.gameObject);
            }
        }
    }
}
