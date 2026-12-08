using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WhiteFog.Tests
{
    // Run in an isolated copy. The fixture folder is unique and all skill edits use copies.
    public static class SocketBakeRegression
    {
        private const string Session = "WhiteFog.Tests.SocketBake";
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode required.");
            SkillAnimationClipField.SyncAllBindings(saveImmediately: true);
            var path = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets/Resources", "SocketFixture" + Guid.NewGuid().ToString("N")));
            try
            {
                string source = RegressionArguments.Get("-regressionSkill");
                Require(AssetDatabase.CopyAsset(source, path + "/Flight.asset"), "Copy original skill");
                var flight = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/Flight.asset");
                var launches = flight.RootSet.Actions.Where(SkillProjectile.IsLaunch).ToArray();
                Require(launches.Length == 2, "Expected two projectile nodes on the reference skill");
                foreach (var n in launches)
                {
                    if (n.socketBake?.enabled == true)
                        Require(n.socketBake.tracks?.Length > 0 && n.socketBake.sourceHash == SkillWorkbench.SocketStamp(flight, n),
                            "Saved socket bake is missing or stale: " + n.Uid);
                    n.socketBake = new SkillSocketBake { enabled = true };
                    Bake(flight, n);
                    var recorded = n.socketBake.tracks.Single();
                    Require(recorded.samples.Length == 1 && Mathf.Abs(recorded.start - n.WaitTime) < .0001f, "Wrong launch sample time");
                    var sourceMotion = flight.RootSet.Actions.Single(a=>a.Uid==recorded.sourceUid);
                    var sourceClip = SkillAnimationClipField.Resolve(SkillMotion.For(sourceMotion,flight));
                    var unit = Object.Instantiate(GameSkillPaths.Current.previewHero);
                    try
                    {
                        unit.transform.SetPositionAndRotation(new Vector3(3,1,-4), Quaternion.Euler(0,65,0));
                        var animator = unit.GetComponentInChildren<Animator>();
                        sourceClip.SampleAnimation(animator.gameObject,recorded.start);
                        string bone = n.projectileSnap.settings.WithOverrides(n).launchBone;
                        var live = unit.GetComponentsInChildren<Transform>().Single(t=>t.name==bone);
                        var world = recorded.Read(recorded.start).InWorld(unit.transform);
                        Require(Vector3.Distance(live.position,world.position)<.001f && Quaternion.Angle(live.rotation,world.rotation)<.1f,
                            "World pose after turning disagrees with the original animation: "+n.Uid);
                    }
                    finally { Object.DestroyImmediate(unit); }
                    var before = n.WaitTime;
                    n.WaitTime += .03f;
                    Require(n.socketBake.sourceHash != SkillWorkbench.SocketStamp(flight, n), "Schedule edit must invalidate bake");
                    var save = typeof(SkillWorkbench).GetMethod("SaveSkillAndLevels", BindingFlags.Static | BindingFlags.NonPublic);
                    save.Invoke(null, new object[] { flight });
                    Require(n.socketBake.sourceHash == SkillWorkbench.SocketStamp(flight, n) &&
                        Mathf.Abs(n.socketBake.tracks.Single().start - n.WaitTime) < .0001f, "Save did not refresh shifted launch");
                    n.WaitTime = before;
                    save.Invoke(null, new object[] { flight });
                    Debug.Log($"SOCKET_BAKE {n.Uid} t={recorded.start:F3} pose={recorded.samples[0].position:F5}");
                }
                Require(Vector3.Distance(launches[0].socketBake.tracks[0].samples[0].position,
                    launches[1].socketBake.tracks[0].samples[0].position) > .001f, "Both releases baked the same pose");
                EditorUtility.SetDirty(flight);
                var melee = Object.Instantiate(flight);
                melee.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                AssetDatabase.CreateAsset(melee, path + "/Melee.asset");
                var obj = new GameObject("TestRig", typeof(Animator));
                var blade = new GameObject("Blade").transform;
                blade.SetParent(obj.transform, false);
                var box = blade.gameObject.AddComponent<BoxCollider>();
                box.enabled = false;
                box.size = Vector3.one * .24f;
                var rig = PrefabUtility.SaveAsPrefabAsset(obj, path + "/Rig.prefab");
                Object.DestroyImmediate(obj);
                var clip = new AnimationClip { name = "Slash" };
                foreach (var key in new[] { "x", "y", "z" })
                {
                    var curve = key == "x" ? AnimationCurve.Linear(0,-2,1,2) :
                        key == "y" ? new AnimationCurve(new Keyframe(0,0),new Keyframe(.5f,1),new Keyframe(1,0)) :
                        AnimationCurve.Linear(0,2,1,2);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Blade",typeof(Transform),"m_LocalPosition."+key),curve);
                }
                AssetDatabase.CreateAsset(clip, path + "/Slash.anim");
                var motion = SkillWorkbench.AddConfiguredAction(melee.RootSet, "Animation", 0, 0);
                motion.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = SkillAnimationClipField.FromClip(clip) };
                var window = SkillWorkbench.AddConfiguredAction(melee.RootSet, "BoneHitbox", 0, .1f);
                window.boneHitbox = new SkillBoneHitbox { seconds = .8f };
                SkillPrefabField.ConfigureBoneHitbox(window.boneHitbox, rig, rig.GetComponentInChildren<BoxCollider>());
                window.socketBake = new SkillSocketBake { enabled = true, referenceRigBinding = SkillPrefabField.FromPrefab(rig, requireResources: false), rate = 5 };
                Bake(melee, window);
                var track = window.socketBake.tracks.Single();
                Require(track.samples.Length == 5 && Mathf.Abs(track.Read(.1f).position.x + 1.6f) < .001f &&
                    Mathf.Abs(track.Read(.9f).position.x - 1.6f) < .001f, "Trajectory endpoints");
                for (int k=0; k<5; k++) Require(Vector3.Distance(track.Read(.1f+k*.2f).position,track.samples[k].position)<.0001f,"Spline knot");
                var mid = track.Read(.4f).position;
                Require(Vector3.Distance(mid, Vector3.Lerp(track.samples[1].position,track.samples[2].position,.5f))>.001f,"Spline flattened to a chord");
                float savedWindowWait = window.WaitTime;
                window.WaitTime = .5f;
                bool hitboxOutOfRangeThrew = false;
                try { SkillWorkbench.BakeSockets(melee, window); }
                catch (InvalidOperationException) { hitboxOutOfRangeThrew = true; }
                finally { window.WaitTime = savedWindowWait; }
                Require(hitboxOutOfRangeThrew, "BoneHitbox extending past clip length must still throw");
                CheckBranches(path,melee,motion,window,rig,clip);
                var damage = SkillWorkbench.AddConfiguredAction(melee.RootSet, "AttributeChange", 0, 0, window);
                damage.StringValues[0] = "chp";
                damage.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                melee.RootSet.Variables.Last().Constant = 7;
                EditorUtility.SetDirty(melee);
                var branched = Object.Instantiate(melee);
                AssetDatabase.CreateAsset(branched,path+"/Branched.asset");
                branched.RootSet.Actions.Single(SkillMotion.UsesBinding).motion = new SkillMotion { state="Entry",layer="Base Layer",transitionSeconds=0 };
                Bake(branched,branched.RootSet.Actions.Single(n=>n.ClassName=="BoneHitbox"));
                EditorUtility.SetDirty(branched);

                var refMotionAction = flight.RootSet.Actions.First(SkillMotion.UsesBinding);
                var refClip = SkillAnimationClipField.Resolve(SkillMotion.For(refMotionAction, flight));
                float repeatStep = Mathf.Max(.6f, refClip.length * .65f);

                var rootRepeat = Object.Instantiate(flight);
                rootRepeat.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                AssetDatabase.CreateAsset(rootRepeat, path + "/RootRepeat.asset");
                var rootRepeatAnim = SkillWorkbench.AddConfiguredAction(rootRepeat.RootSet, "Animation", 0, 0);
                rootRepeatAnim.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = SkillAnimationClipField.FromClip(refClip) };
                var rootRepeatProj = SkillWorkbench.AddConfiguredAction(rootRepeat.RootSet, "Projectile", 0, .2f);
                rootRepeatProj.Type = ActionType.Multiple_Time;
                rootRepeatProj.Count = 3;
                rootRepeatProj.Interval = repeatStep;
                rootRepeatProj.projectileSnap = launches[0].projectileSnap;
                rootRepeatProj.socketBake = new SkillSocketBake { enabled = true };
                Bake(rootRepeat, rootRepeatProj);
                Require(rootRepeatProj.socketBake.tracks.Length == 3 &&
                    rootRepeatProj.socketBake.sourceHash == SkillWorkbench.SocketStamp(rootRepeat, rootRepeatProj),
                    "Root repeated projectile past clip length failed to bake 3 ordinals");
                var rootRepeatDmg = SkillWorkbench.AddConfiguredAction(rootRepeat.RootSet, "AttributeChange", 0, 0, rootRepeatProj);
                rootRepeatDmg.StringValues[0] = "chp";
                rootRepeatDmg.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                rootRepeat.RootSet.Variables.Last().Constant = 4;
                SkillWorkbench.BindEntityRole(rootRepeat.RootSet, rootRepeatDmg, 1, EntityType.Target);
                EditorUtility.SetDirty(rootRepeat);

                var selectRepeat = Object.Instantiate(flight);
                selectRepeat.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                AssetDatabase.CreateAsset(selectRepeat, path + "/SelectRepeat.asset");
                var selectAnim = SkillWorkbench.AddConfiguredAction(selectRepeat.RootSet, "Animation", 0, 0);
                selectAnim.motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = SkillAnimationClipField.FromClip(refClip) };
                var selector = SkillWorkbench.AddConfiguredAction(selectRepeat.RootSet, "SelectTarget", 0, .2f);
                selector.Type = ActionType.Multiple_Time;
                selector.Count = 3;
                selector.Interval = repeatStep;
                selector.selectionRules = new SkillTargetSelection { sceneEnemies = true, maxTargets = 4 };
                var childProj = SkillWorkbench.AddConfiguredAction(selectRepeat.RootSet, "Projectile", 0, .35f, selector);
                childProj.projectileSnap = launches[0].projectileSnap;
                childProj.socketBake = new SkillSocketBake { enabled = true };
                Bake(selectRepeat, childProj);
                Require(childProj.socketBake.tracks.Single().useMotionClock, "Downstream projectile must bake with useMotionClock");
                float expectedChainSpan = .2f + 2f * repeatStep + .35f;
                Require(Mathf.Abs(SkillPlayback.EstimateMaxChainSeconds(selectRepeat.RootSet) - expectedChainSpan) < .001f,
                    "EstimateMaxChainSeconds did not accumulate parent repeat + child delay");
                var selectDmg = SkillWorkbench.AddConfiguredAction(selectRepeat.RootSet, "AttributeChange", 0, 0, childProj);
                selectDmg.StringValues[0] = "chp";
                selectDmg.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                selectRepeat.RootSet.Variables.Last().Constant = 5;
                SkillWorkbench.BindEntityRole(selectRepeat.RootSet, selectDmg, 1, EntityType.Target);
                EditorUtility.SetDirty(selectRepeat);

                AssetDatabase.SaveAssets();
                EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(GameSkillPaths.Current.previewScene));
                SessionState.SetString(Session,path);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex) { Debug.LogException(ex); Finish(path,1); }
        }

        private static void Bake(GraphObject skill, SoftKitty.Action node)
        {
            node.socketBake.sourceHash = SkillWorkbench.SocketStamp(skill, node);
            node.socketBake.tracks = SkillWorkbench.BakeSockets(skill, node);
        }

        private static void CheckBranches(string path, GraphObject skill, SoftKitty.Action motion, SoftKitty.Action hit, GameObject rig, AnimationClip clip)
        {
            var other = Object.Instantiate(clip);
            other.name="Uppercut";
            AnimationUtility.SetEditorCurve(other,EditorCurveBinding.FloatCurve("Blade",typeof(Transform),"m_LocalPosition.y"),AnimationCurve.Linear(0,8,1,9));
            AssetDatabase.CreateAsset(other,path+"/Upper.anim");
            var ctrl=AnimatorController.CreateAnimatorControllerAtPath(path+"/Branches.controller");
            ctrl.AddParameter("Upper",AnimatorControllerParameterType.Bool);
            var machine=ctrl.layers[0].stateMachine;
            var entry=machine.AddState("Entry"); entry.motion=clip;
            var alt=machine.AddState("Uppercut"); alt.motion=other;
            var exit=entry.AddTransition(alt); exit.duration=0; exit.hasExitTime=false;
            exit.AddCondition(AnimatorConditionMode.If,0,"Upper");
            var root = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(rig));
            try { root.GetComponent<Animator>().runtimeAnimatorController=ctrl; PrefabUtility.SaveAsPrefabAsset(root,AssetDatabase.GetAssetPath(rig)); }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            var direct = motion.motion;
            motion.motion = new SkillMotion { state="Entry",layer="Base Layer",transitionSeconds=0 };
            var branches = SkillWorkbench.BakeSockets(skill,hit);
            Require(branches.Length==2 && branches.All(t=>t.useStateClock), "Missing parameter branch");
            var lower = branches.Single(t=>t.statePath=="Base Layer.Entry").Read(.5f);
            var upper = branches.Single(t=>t.statePath=="Base Layer.Uppercut").Read(.5f);
            Require(upper.position.y>lower.position.y+1f,"Branches shared an incorrect socket pose");
            motion.motion = direct;
            Bake(skill,hit);
        }

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += next => {
                if (next == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(Session,"").Length>0) CheckPlay();
                if (next == PlayModeStateChange.EnteredEditMode && SessionState.GetString(Session+".cleanup","").Length>0)
                    EditorApplication.delayCall += () => Finish(SessionState.GetString(Session+".cleanup",""),SessionState.GetInt(Session+".result",1));
            };
        }

        private static void Finish(string path, int result)
        {
            if (Application.isPlaying)
            {
                SessionState.SetString(Session+".cleanup",path);
                SessionState.SetInt(Session+".result",result);
                EditorApplication.ExitPlaymode();
                return;
            }
            const string prefix = "Assets/Resources/SocketFixture";
            if (!path.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(path.Substring(prefix.Length),"N",out _) ||
                !AssetDatabase.DeleteAsset(path)) result = 1;
            SessionState.EraseString(Session+".cleanup");
            EditorApplication.Exit(result);
        }

        private static async Task Wait(float duration)
        {
            float end = Time.time + duration;
            double deadline = EditorApplication.timeSinceStartup + 30;
            while (Time.time < end)
            {
                Require(EditorApplication.timeSinceStartup < deadline, "Play clock stalled");
                await Task.Yield();
            }
        }

        private static async void CheckPlay()
        {
            string path = SessionState.GetString(Session,"");
            SessionState.EraseString(Session);
            try
            {
                await Wait(.2f);
                var flight = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path+"/Flight.asset");
                SkillWorkbench.Open(flight);
                var workbench = EditorWindow.GetWindow<SkillWorkbench>();
                var settings = new SerializedObject(workbench);
                settings.FindProperty("previewMode").intValue=0;
                settings.FindProperty("previewTargetPair").boolValue=true;
                settings.FindProperty("demoRange").floatValue=8;
                settings.ApplyModifiedPropertiesWithoutUndo();
                string signature = null;
                foreach (bool baked in new[] { false,true })
                {
                    foreach (var n in flight.RootSet.Actions.Where(SkillProjectile.IsLaunch)) n.socketBake.enabled=baked;
                    flight.InvalidateCompiledGraph();
                    CombatRandom.BeginBattle(109);
                    workbench.QueueDemoPreview();
                    await Wait(.23f);
                    var defenders = Object.FindObjectsOfType<EntityComponent>().Where(a=>a.uid==GameSkillPaths.Current.enemyUid)
                        .OrderBy(a=>a.transform.position.x).ToArray();
                    Require(defenders.Length==2,"Quick preview did not create the pair");
                    var hp = defenders.Select(a=>a.GetAttributeFloat("chp")).ToArray();
                    await Wait(3);
                    var trace = (SkillCastTrace)typeof(SkillWorkbench).GetField("timelineTrial", BindingFlags.NonPublic|BindingFlags.Instance).GetValue(workbench);
                    var summary = (string)typeof(SkillWorkbench).GetField("demoResult", BindingFlags.NonPublic|BindingFlags.Instance).GetValue(workbench);
                    Require(trace != null, "Quick preview failed: "+summary);
                    var loss = trace.Marks.Where(m=>m.kind==SkillCastTrace.Event.HealthLoss).ToArray();
                    Require(loss.Length == 2, "Missing health losses: "+summary+" "+string.Join(",",trace.Marks.Select(m=>m.kind+":"+m.target)));
                    var deltas = defenders.Select((a,i)=>hp[i]-a.GetAttributeFloat("chp")).ToArray();
                    Require(deltas.All(d=>d>0), "Expected losses on both actual entities: "+string.Join(",",deltas));
                    string now = string.Join(",",loss.Select(m=>m.node+"="+m.loss))+" HP "+string.Join(",",deltas);
                    Debug.Log($"SOCKET_BAKE quick baked={baked} {now} targets={string.Join(",",loss.Select(m=>m.target))}");
                    Require(signature==null || now==signature,"Live and baked losses differ");
                    signature=now;
                }
                var actors = Object.FindObjectsOfType<EntityComponent>();
                var hero = actors.First(a=>a.uid==GameSkillPaths.Current.friendlyUid);
                var enemy = actors.First(a=>a.uid==GameSkillPaths.Current.enemyUid);
                foreach (var other in actors.Where(a=>a!=enemy && a.uid==enemy.uid)) other.gameObject.SetActive(false);
                var melee = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path+"/Melee.asset");
                var hit = melee.RootSet.Actions.Single(a=>a.ClassName=="BoneHitbox");
                var visual = hero.SkillAnimator.gameObject;
                visual.SetActive(false);
                var instance = Object.Instantiate(SkillPrefabField.Resolve(hit.boneHitbox.prefabBinding),hero.transform,false);
                hero.transform.rotation = Quaternion.identity;
                enemy.SetPosition(hero.transform.position + Vector3.forward * 2,false);
                Physics.SyncTransforms();
                foreach (var mode in new[] { "live","baked", "low", "interrupted", "miss", "branch-low", "branch-high" })
                {
                    bool branch = mode.StartsWith("branch-",StringComparison.Ordinal);
                    if (branch)
                    {
                        melee=AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path+"/Branched.asset");
                        hit=melee.RootSet.Actions.Single(a=>a.ClassName=="BoneHitbox");
                        instance.SetActive(true);
                        instance.GetComponent<Animator>().SetBool("Upper",mode=="branch-high");
                    }
                    hit.socketBake.enabled = mode!="live";
                    melee.InvalidateCompiledGraph();
                    Time.captureFramerate = mode=="low" ? 4 : 60;
                    enemy.SetPosition(hero.transform.position + Vector3.forward*2,false);
                    if (mode!="live" && !branch) instance.SetActive(false);
                    float before=enemy.GetAttributeFloat("chp");
                    var go=new GameObject("Bake test cast");
                    var cast=go.AddComponent<CombatDamage>();
                    cast.enabled=false;
                    cast.PhysicsDetection=false;
                    cast.mGraph=melee;
                    cast.Init();
                    Require(cast.TryCastSkill(hero.mData,enemy.mData),"Melee cast rejected");
                    if (mode=="interrupted") { await Wait(.18f); hero.InterruptCast(); }
                    if (mode=="miss") { await Wait(.18f); enemy.SetPosition(hero.transform.position + Vector3.forward*6,false); }
                    await Wait(1.8f);
                    float loss=before-enemy.GetAttributeFloat("chp");
                    Debug.Log($"SOCKET_BAKE melee mode={mode} hpLoss={loss}");
                    Require(Mathf.Abs(loss-(mode=="interrupted" || mode=="miss" || mode=="branch-high" ? 0 : 7))<.001f,"Wrong melee loss "+mode);
                    Object.Destroy(go);
                }
                if (instance) Object.Destroy(instance);
                Time.captureFramerate = 60;
                enemy.SetAttributeValue("hp", 500f);
                enemy.SetAttributeValue("chp", 500f);
                enemy.SetPosition(hero.transform.position + Vector3.forward * 4f, false);
                Physics.SyncTransforms();

                var selectRepeat = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/SelectRepeat.asset");
                float selectWait = SkillPlayback.EstimateMaxChainSeconds(selectRepeat.RootSet) + 1.2f;
                foreach (bool rigLoaded in new[] { true, false })
                {
                    visual.SetActive(rigLoaded);
                    selectRepeat.InvalidateCompiledGraph();
                    float hpBefore = enemy.GetAttributeFloat("chp");
                    var hostGo = new GameObject("SelectRepeat test cast");
                    var hostCast = hostGo.AddComponent<CombatDamage>();
                    hostCast.enabled = false;
                    hostCast.PhysicsDetection = false;
                    hostCast.mGraph = selectRepeat;
                    hostCast.Init();
                    // Intentionally pass a short 0.4s retire timer to verify Busy keeps the host alive until all 3 waves finish.
                    SkillPlayback.On(hostCast).RetireAfter(.4f);
                    Require(hostCast.TryCastSkill(hero.mData, enemy.mData), "SelectRepeat cast rejected");
                    await Wait(selectWait);
                    float hpLoss = hpBefore - enemy.GetAttributeFloat("chp");
                    Debug.Log($"SOCKET_BAKE selectRepeat rigLoaded={rigLoaded} hpLoss={hpLoss}");
                    Require(Mathf.Abs(hpLoss - 15f) < .001f, $"Expected 3 waves (15 loss) on SelectRepeat rigLoaded={rigLoaded}, got {hpLoss}");
                    await Wait(.2f);
                    Require(hostGo == null, "SelectRepeat host did not retire after completion");
                }

                visual.SetActive(true);
                var rootRepeat = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/RootRepeat.asset");
                rootRepeat.InvalidateCompiledGraph();
                float rootBefore = enemy.GetAttributeFloat("chp");
                var rootGo = new GameObject("RootRepeat test cast");
                var rootCast = rootGo.AddComponent<CombatDamage>();
                rootCast.enabled = false;
                rootCast.PhysicsDetection = false;
                rootCast.mGraph = rootRepeat;
                rootCast.Init();
                SkillPlayback.On(rootCast).RetireAfter(1f + SkillPlayback.EstimateMaxChainSeconds(rootRepeat.RootSet));
                Require(rootCast.TryCastSkill(hero.mData, enemy.mData), "RootRepeat cast rejected");
                await Wait(SkillPlayback.EstimateMaxChainSeconds(rootRepeat.RootSet) + 1.2f);
                float rootLoss = rootBefore - enemy.GetAttributeFloat("chp");
                Debug.Log($"SOCKET_BAKE rootRepeat hpLoss={rootLoss}");
                Require(Mathf.Abs(rootLoss - 12f) < .001f, $"Expected 3 waves (12 loss) on RootRepeat, got {rootLoss}");

                VerifyTrialRoleHpAutoSync(workbench, enemy.mData);

                Debug.Log("SOCKET_BAKE PASS");
                Finish(path,0);
            }
            catch(Exception ex) { Debug.LogException(ex); Finish(path,1); }
        }

        private static void VerifyTrialRoleHpAutoSync(SkillWorkbench workbench, Entity runtimeEnemy)
        {
            var enemyTrialField = typeof(SkillWorkbench).GetField("enemyTrial", BindingFlags.NonPublic | BindingFlags.Instance);
            var trialRole = enemyTrialField.GetValue(workbench);
            var roleType = trialRole.GetType();
            var applyMethod = roleType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Instance);

            void SetOverrides(params (string uid, float val)[] items)
            {
                var so = new SerializedObject(workbench);
                so.FindProperty("enemyTrial.templateUid").stringValue = runtimeEnemy.uid;
                var list = so.FindProperty("enemyTrial.values");
                list.ClearArray();
                for (int i = 0; i < items.Length; i++)
                {
                    list.InsertArrayElementAtIndex(i);
                    var elem = list.GetArrayElementAtIndex(i);
                    elem.FindPropertyRelative("uid").stringValue = items[i].uid;
                    elem.FindPropertyRelative("value").floatValue = items[i].val;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            void ResetEnemy(float hp, float chp)
            {
                runtimeEnemy.Attributes.Find(a => a.uid == "hp").SetValue(hp);
                runtimeEnemy.Attributes.Find(a => a.uid == "chp").SetValue(chp);
            }

            try
            {
                // 1. Only hp overridden -> chp automatically synced full to hp
                ResetEnemy(100f, 80f);
                SetOverrides(("hp", 1000f));
                applyMethod.Invoke(enemyTrialField.GetValue(workbench), new object[] { runtimeEnemy });
                Require(Mathf.Abs(runtimeEnemy.GetAttributeFloat("hp") - 1000f) < .001f &&
                        Mathf.Abs(runtimeEnemy.GetAttributeFloat("chp") - 1000f) < .001f,
                    $"Expected hp=1000 & chp=1000 when only hp overridden, got hp={runtimeEnemy.GetAttributeFloat("hp")} chp={runtimeEnemy.GetAttributeFloat("chp")}");

                // 2. Both hp and chp overridden -> explicit injured chp respected
                ResetEnemy(100f, 80f);
                SetOverrides(("hp", 1000f), ("chp", 250f));
                applyMethod.Invoke(enemyTrialField.GetValue(workbench), new object[] { runtimeEnemy });
                Require(Mathf.Abs(runtimeEnemy.GetAttributeFloat("hp") - 1000f) < .001f &&
                        Mathf.Abs(runtimeEnemy.GetAttributeFloat("chp") - 250f) < .001f,
                    "Explicit hp + chp overrides were not both respected");

                // 3. Only chp overridden above template hp -> hp expands to match chp
                ResetEnemy(100f, 80f);
                SetOverrides(("chp", 1200f));
                applyMethod.Invoke(enemyTrialField.GetValue(workbench), new object[] { runtimeEnemy });
                Require(Mathf.Abs(runtimeEnemy.GetAttributeFloat("hp") - 1200f) < .001f &&
                        Mathf.Abs(runtimeEnemy.GetAttributeFloat("chp") - 1200f) < .001f,
                    "Expected hp to expand when only chp is raised above template hp");

                // 4. Only chp overridden below template hp -> template hp kept intact for low-health tests
                ResetEnemy(100f, 80f);
                SetOverrides(("chp", 35f));
                applyMethod.Invoke(enemyTrialField.GetValue(workbench), new object[] { runtimeEnemy });
                Require(Mathf.Abs(runtimeEnemy.GetAttributeFloat("hp") - 100f) < .001f &&
                        Mathf.Abs(runtimeEnemy.GetAttributeFloat("chp") - 35f) < .001f,
                    "Expected template hp=100 to stay intact when chp=35 is overridden below hp");
            }
            finally
            {
                SetOverrides();
            }
        }
    }
}
