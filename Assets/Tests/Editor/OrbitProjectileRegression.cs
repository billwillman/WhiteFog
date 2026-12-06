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
            if (!Application.isBatchMode || !new[] { "PassiveFullGate", "PassiveFixGate" }.Any(name =>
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

                // Wait for any remaining slots/effects to drain cleanly
                yield return WaitUntil(() =>
                    SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                    !Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true).Any(s => s && !s.IsDisposed),
                    "drain orbit VFX slots");
            }
            finally
            {
                Time.timeScale = prevTimeScale;
                seed.MultipleInstances = prevMulti;
                foreach (var c in casts) if (c) Object.DestroyImmediate(c);
                foreach (var a in actors) if (a) Object.DestroyImmediate(a.gameObject);
            }
        }
    }
}
