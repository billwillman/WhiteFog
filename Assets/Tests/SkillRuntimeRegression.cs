#if UNITY_EDITOR || WHITEFOG_SKILL_REGRESSION
#pragma warning disable CS0618
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using SoftKitty.MasterCombatCore.Demo;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace WhiteFog.Tests
{
    public sealed class SkillRuntimeRegression : MonoBehaviour
    {
        public OriginalSkillGraph skill;
        public OriginalSkillGraph meleeSkill;
        public string meleeClipAPath;
        public string meleeClipAGuid;
        public float meleeClipALength;
        public string meleeClipBPath;
        public string meleeClipBGuid;
        public float meleeClipBLength;
        public string modelRigPath;
        public string modelRigGuid;
        public GameObject legacyLoaderPrefab;
        public string skillAddress;
        public string iconAddress;
        public string soundAddress;
        public string lateSoundAddress;
        public string residuePrefabAPath;
        public string residuePrefabAGuid;
        public string residuePrefabBPath;
        public string residuePrefabBGuid;
        public string coldTimeoutPrefabPath;
        public SkillProjectileSnap projectile;
        public string boltPrefabName;
        public string trailPrefabName;
        public string impactPrefabName;
        public string casterUid;
        public string targetUid;

        private bool hasImpact => projectile && projectile.settings?.impactBinding?.HasValue == true;

        private async void Start()
        {
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                await CheckAssetLoader();

                // 1) Sync mode full projectile lifecycle rounds
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                try
                {
                    for (int round = 1; round <= 5; round++)
                        await CheckFlight(round, exitDuringFlight: true);
                    await CheckFlight(6, exitDuringFlight: false);
                    await CheckFlight(7, exitDuringFlight: false, interrupt: true);
                    await CheckFlight(8, exitDuringFlight: false, exitOnHit: true);
                    if (hasImpact)
                        await CheckFlight(9, exitDuringFlight: false, removeVictimOnHit: true);
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }

                // 2) Async mode projectile lifecycle + parentless spark + mid-flight exit
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                try
                {
                    await CheckFlight(10, exitDuringFlight: true);
                    if (hasImpact)
                        await CheckFlight(11, exitDuringFlight: false, removeVictimOnHit: true);
                    else
                        await CheckFlight(11, exitDuringFlight: false);
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }

                // 3) Catch-up helper, cold async timeout skip, and BoneHitbox Sync/Async preconditions
                CheckEffectCatchUpRules();
                await CheckAsyncPrefabColdTimeout();
                await CheckBoneHitboxDualMode();

                // 4) Dedicated standalone presentation residue test suite in BOTH Sync and Async modes
                if (!string.IsNullOrEmpty(residuePrefabAPath) && !string.IsNullOrEmpty(residuePrefabBPath))
                {
                    await CheckPresentationResidue(SkillPresentationLoadMode.Sync);
                    await CheckPresentationResidue(SkillPresentationLoadMode.Async);
                }

                // 4b) Dedicated AnimationClip Sync/Async playback, catch-up, late skip, override & RefCount==0 suite
                if (!string.IsNullOrEmpty(meleeClipAPath) && !string.IsNullOrEmpty(meleeClipBPath))
                {
                    await CheckAnimationClipDualModeAndRefCount(SkillPresentationLoadMode.Sync);
                    await CheckAnimationClipDualModeAndRefCount(SkillPresentationLoadMode.Async);
                }

                // 5) Hardening verification (PreloadedAssets, SkillPreviewResources state, late sound seek + pause + OnDestroy, model timeout + motion/flash catch-up, AssetLoader.LoadObjectAsync fail)
                await CheckHardeningSuite();

                await CheckTemporaryAttributes();
                CheckEmptyBuffTick();
                Debug.Log("SKILL_REGRESSION PASS");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }

        private async Task CheckFlight(int round, bool exitDuringFlight, bool interrupt = false, bool exitOnHit = false,
            bool removeVictimOnHit = false)
        {
            string resolvedBolt = !string.IsNullOrEmpty(boltPrefabName) ? boltPrefabName : System.IO.Path.GetFileNameWithoutExtension(projectile.settings.prefabBinding.path);
            string resolvedTrail = !string.IsNullOrEmpty(trailPrefabName) ? trailPrefabName : System.IO.Path.GetFileNameWithoutExtension(projectile.settings.trailBinding.path);
            string resolvedImpact = !string.IsNullOrEmpty(impactPrefabName) ? impactPrefabName : System.IO.Path.GetFileNameWithoutExtension(projectile.settings.impactBinding?.path ?? "");
            var boltName = resolvedBolt + "(Clone)";
            var trailName = resolvedTrail + "(Clone)";
            var main = SceneManager.GetActiveScene();
            var battle = SceneManager.CreateScene("Battle " + round);
            var caster = CreateActor(battle, casterUid, 0);
            float range = exitDuringFlight ? 40f : 8f;
            var target = CreateActor(battle, targetUid, range);
            RequireSingleLoader(caster.gameObject);
            RequireSingleLoader(target.gameObject);
            var emitterObject = new GameObject("Skill emitter");
            SceneManager.MoveGameObjectToScene(emitterObject, battle);
            var emitter = emitterObject.AddComponent<CombatDamage>();
            emitter.mGraph = skill;
            await Until(() => emitter.inited && caster.mData != null && target.mData != null, "Battle graph or actors did not initialize");
            int losses = 0;
            var victim = target.mData;
            victim.SetAttributeValue("chp", victim.GetAttributeFloat("hp"));
            Require(emitter.TryCastSkill(caster.mData, victim, (segment, struck, hp, shield) =>
            {
                if (struck == victim && hp > 0) losses++;
            }), $"Skill did not start in round {round} (graph={emitter.inited}, caster={caster.mData.AvailableForInteraction}, target={target.mData.AvailableForInteraction}, selection={SkillCastTargets.Resolve(skill, caster.mData, victim, null).PrimaryId})");

            await Until(() =>
            {
                var bolt = GameObject.Find(boltName);
                return bolt && bolt.transform.position.z > (exitDuringFlight ? 8f : 1.5f)
                    && bolt.transform.position.z < range && GameObject.Find(trailName);
            }, "Bolt and trail did not reach mid-flight");
            Require(SceneManager.GetActiveScene() == main && losses == 0, "Expected a flight before contact in an additive battle");

            var boltObj = GameObject.Find(boltName);
            var trailObj = GameObject.Find(trailName);
            var boltHostLoader = boltObj.GetComponentInParent<BaseResLoaderAsyncMono>();
            var trailHostLoader = trailObj.GetComponentInParent<BaseResLoaderAsyncMono>();
            Require(boltHostLoader && boltHostLoader == trailHostLoader && boltHostLoader.gameObject.name == "投射物",
                "Bolt and trail must belong to the logical projectile node's BaseResLoaderAsyncMono.");
            RequireSingleLoader(boltHostLoader.gameObject);
            Require(boltObj.transform.root.GetComponents<BaseResLoaderAsyncMono>().Length == 0 &&
                boltObj.GetComponents<BaseResLoaderAsyncMono>().Length == 0 &&
                trailObj.GetComponents<BaseResLoaderAsyncMono>().Length == 0,
                "Spawned projectile visuals must use the projectile node's single BaseResLoaderAsyncMono rather than attaching duplicate loaders.");

            var boltTime = boltObj.GetComponent<SkillEffectPlaybackTime>();
            var trailTime = trailObj.GetComponent<SkillEffectPlaybackTime>();
            Require(boltTime && trailTime && boltTime != trailTime && boltTime.ElapsedSeconds >= 0
                && trailTime.ElapsedSeconds >= 0, "Each in-flight visual needs its own playback start");
            double launchTime = boltTime.StartedAt;
            if (interrupt) caster.InterruptCast();
            if (!exitDuringFlight)
            {
                await Until(() => losses > 0, "Released projectile did not deal damage");
                if (hasImpact)
                {
                    var impactName = resolvedImpact + "(Clone)";
                    GameObject impact = null;
                    await Until(() => (impact = battle.GetRootGameObjects().FirstOrDefault(obj => obj.name == impactName)) != null,
                        "Expected a parentless impact at the root of the battle scene");
                    Require(impact && impact.TryGetComponent<SkillEffectPlaybackTime>(out var hitTime)
                        && hitTime.StartedAt > launchTime, "Impact effect did not record its own later playback start");
                    if (removeVictimOnHit)
                    {
                        Vector3 point = impact.transform.position;
                        target.transform.position += Vector3.right * 3f;
                        Require(impact.transform.position == point, "Moving the victim displaced the impact");
                        Destroy(target.gameObject);
                        await Until(() => !target, "Victim did not leave the battle");
                        Require(impact && impact.transform.position == point, "Impact disappeared or moved when the victim left");
                        await Until(() => !impact, "Impact did not finish after its victim left");
                    }
                    else if (!exitOnHit)
                    {
                        await Until(() => !impact, "Impact did not finish while its victim was alive");
                        Require(target && battle.isLoaded, "Victim left before its impact finished");
                    }
                }
                if (!exitOnHit)
                {
                    float finish = Time.time + 3f;
                    await Until(() => Time.time >= finish, "Timeline did not finish");
                    Require(CountInstances(boltName) == 0 && CountInstances(trailName) == 0, "Visuals lingered after normal completion");
                }
            }

            var unload = SceneManager.UnloadSceneAsync(battle);
            await Until(() => unload.isDone, "Battle scene did not unload");
            await Task.Yield();
            int bolts = CountInstances(boltName);
            int trails = CountInstances(trailName);
            Debug.Log($"SKILL_REGRESSION round={round} mode={(GameSkillPaths.UseAsyncPresentation ? "Async" : "Sync")} exitInFlight={exitDuringFlight} interrupted={interrupt} damageEvents={losses} bolts={bolts} trails={trails}");
            Require(bolts == 0 && trails == 0, "Projectile visuals survived battle unload");
            if (exitOnHit && hasImpact)
            {
                Require(CountInstances(resolvedImpact + "(Clone)") == 0, "Impact survived battle unload");
                Debug.Log("SKILL_REGRESSION exitAfterContact impact=0");
            }
        }

        private static void CheckEffectCatchUpRules()
        {
            var rootGo = new GameObject("CatchUpFixture");
            try
            {
                var activeRootGo = new GameObject("ActiveRoot");
                activeRootGo.transform.SetParent(rootGo.transform, false);
                var psLocal = activeRootGo.AddComponent<ParticleSystem>();
                var mainLocal = psLocal.main;
                mainLocal.playOnAwake = true;
                mainLocal.simulationSpace = ParticleSystemSimulationSpace.Local;
                mainLocal.duration = 2f;

                var childGo = new GameObject("LocalChild");
                childGo.transform.SetParent(activeRootGo.transform, false);
                var psChild = childGo.AddComponent<ParticleSystem>();
                var mainChild = psChild.main;
                mainChild.playOnAwake = true;
                mainChild.simulationSpace = ParticleSystemSimulationSpace.Local;
                mainChild.duration = 2f;

                var dormantGo = new GameObject("DormantNonAutoPlay");
                dormantGo.transform.SetParent(rootGo.transform, false);
                var psDormant = dormantGo.AddComponent<ParticleSystem>();
                var mainDormant = psDormant.main;
                mainDormant.playOnAwake = false;
                mainDormant.duration = 2f;
                psDormant.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

                // 1) Below 0.02s threshold -> skipped
                psLocal.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                SkillEffectCatchUp.Advance(rootGo, 0.005);
                Require(psLocal.time == 0f, "Elapsed <= 0.02s must skip particle catch-up.");

                // 2) Normal 0.35s catch-up -> advances root + hierarchy via withChildren:true, without force-playing dormant non-playOnAwake sibling
                psLocal.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                psDormant.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                SkillEffectCatchUp.Advance(rootGo, 0.35);
                Require(psLocal.time >= 0.30f && psLocal.time <= 0.40f && psLocal.isPlaying && psChild.isPlaying,
                    $"Expected ~0.35s catch-up on root+child, got {psLocal.time:0.000}.");
                Require(!psDormant.isPlaying && psDormant.time == 0f,
                    "Dormant playOnAwake=false particle system must not be force-played by catch-up.");

                // 3) Clamped at MaxCatchUpSeconds (1.0s)
                psLocal.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                SkillEffectCatchUp.Advance(rootGo, 3.5);
                Require(psLocal.time >= 0.95f && psLocal.time <= 1.05f, $"Catch-up step must clamp to 1.0s, got {psLocal.time:0.000}.");

                // 4) Moving world trail skips World-space root particle simulation while advancing sibling Local-space root
                var trailRoot = new GameObject("MovingTrailRoot");
                try
                {
                    var coreGo = new GameObject("CoreLocal");
                    coreGo.transform.SetParent(trailRoot.transform, false);
                    var coreLocal = coreGo.AddComponent<ParticleSystem>();
                    var coreMain = coreLocal.main;
                    coreMain.playOnAwake = true;
                    coreMain.simulationSpace = ParticleSystemSimulationSpace.Local;
                    coreMain.duration = 2f;
                    coreLocal.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

                    var ribbonGo = new GameObject("WorldRibbon");
                    ribbonGo.transform.SetParent(trailRoot.transform, false);
                    var ribbonWorld = ribbonGo.AddComponent<ParticleSystem>();
                    var ribbonMain = ribbonWorld.main;
                    ribbonMain.playOnAwake = true;
                    ribbonMain.simulationSpace = ParticleSystemSimulationSpace.World;
                    ribbonMain.duration = 2f;
                    ribbonWorld.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var ribbonTrail = ribbonGo.AddComponent<TrailRenderer>();

                    SkillEffectCatchUp.Advance(trailRoot, 0.40, movingWorldTrail: true);
                    Require(coreLocal.time >= 0.35f && ribbonWorld.time == 0f && ribbonWorld.isPlaying && ribbonTrail.positionCount == 0,
                        $"Moving world trail must advance Local core ({coreLocal.time:0.000}) while clearing/playing World-space particle from 0 ({ribbonWorld.time:0.000}) and clearing TrailRenderer ({ribbonTrail.positionCount}).");
                }
                finally
                {
                    Destroy(trailRoot);
                }
                Debug.Log("SKILL_REGRESSION catchUp threshold=ok step=0.35 clamp=1.0 dormantSkip=ok worldTrailSkip=ok");
            }
            finally
            {
                Destroy(rootGo);
            }
        }

        private async Task CheckAsyncPrefabColdTimeout()
        {
            if (string.IsNullOrEmpty(coldTimeoutPrefabPath)) return;
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
            var scene = SceneManager.CreateScene("ColdTimeoutScene");
            try
            {
                string addr = coldTimeoutPrefabPath.Substring("Assets/".Length);
                string cloneName = System.IO.Path.GetFileNameWithoutExtension(coldTimeoutPrefabPath) + "(Clone)";
                // Trigger with startedAt 2s in the past and duration 0.05s -> already expired when async callback fires!
                SkillWorldEffectPlayback.Spawn(
                    scene,
                    addr,
                    Vector3.zero,
                    Quaternion.identity,
                    Vector3.one,
                    configuredDuration: 0.05f,
                    startedAt: CombatClock.Now() - 2.0);

                await Until(() => SkillWorldEffectPlayback.ActiveNodeCount(scene) == 0 && PendingAsyncTargetCount() == 0,
                    "Timed-out cold async prefab node did not recycle.");
                Require(CountInstances(cloneName) == 0,
                    "Timed-out async one-shot VFX must skip instantiation rather than flashing a stale effect.");
                var cache = FindPrefabCache(coldTimeoutPrefabPath);
                Require(cache != null && cache.RefCount == 0,
                    $"Timed-out async VFX must immediately ClearPrefab to RefCount 0, saw {cache?.RefCount ?? -1}.");
                Debug.Log("SKILL_REGRESSION asyncPrefabColdTimeout skipped=true refCount=0");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                var unload = SceneManager.UnloadSceneAsync(scene);
                await Until(() => unload.isDone, "ColdTimeoutScene did not unload.");
            }
        }

        private async Task CheckBoneHitboxDualMode()
        {
            var battle = SceneManager.CreateScene("BoneHitboxDualMode");
            string capturedError = null;
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Error && condition.Contains("Bake"))
                    capturedError = condition;
            }

            Application.logMessageReceived += OnLog;
            try
            {
                var caster = CreateActor(battle, casterUid, 0, withAnimator: true);
                var victim = CreateActor(battle, targetUid, 1.5f);
                await Until(() => caster.mData?.RuntimeId > 0 && victim.mData?.RuntimeId > 0, "Hitbox actors did not register.");
                caster.SetPosition(Vector3.zero, false);
                caster.transform.rotation = Quaternion.identity;
                caster.transform.localScale = Vector3.one;
                victim.SetPosition(Vector3.forward * 1.5f, false);
                victim.transform.rotation = Quaternion.identity;
                victim.transform.localScale = Vector3.one;
                Physics.SyncTransforms();
                caster.mData.SetAttributeValue("chp", caster.mData.GetAttributeFloat("hp"));
                victim.mData.SetAttributeValue("chp", victim.mData.GetAttributeFloat("hp"));

                Require(meleeSkill, "Missing staged meleeSkill asset.");
                var hitboxNode = meleeSkill.RootSet.Actions.Single(a => a.ClassName == "BoneHitbox");
                hitboxNode.socketBake.enabled = false;
                meleeSkill.InvalidateCompiledGraph();

                bool CastMelee()
                {
                    var go = new GameObject("MeleeCast");
                    SceneManager.MoveGameObjectToScene(go, battle);
                    var cast = go.AddComponent<CombatDamage>();
                    cast.enabled = false;
                    cast.PhysicsDetection = false;
                    cast.mGraph = meleeSkill;
                    cast.Init();
                    return cast.TryCastSkill(caster.mData, victim.mData);
                }

                // A) Async mode + unbaked + no Weapon/BladeBox on caster -> logs Error instructing Bake, deals 0 damage, triggers 0 prefab loads (only active AnimationClip if playing)
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                float hp0 = victim.GetAttributeFloat("chp");
                Require(CastMelee(), "Unbaked async melee cast did not start.");
                float waitErrorEnd = Time.time + 0.12f;
                await Until(() => Time.time >= waitErrorEnd, "Wait for unbaked release.");
                Require(!string.IsNullOrEmpty(capturedError), "Expected Debug.LogError prompting Bake when BoneHitbox is unbaked in Async mode.");
                var casterClipPlayer = caster.SkillAnimator ? caster.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                int activeClipRefA = casterClipPlayer && casterClipPlayer.enabled && !casterClipPlayer.IsLoadingClip ? 1 : 0;
                Require(Mathf.Approximately(victim.GetAttributeFloat("chp"), hp0) && LoaderEntryCount(caster.ResourceLoader) == activeClipRefA,
                    "Unbaked BoneHitbox in Async mode must not deal damage or trigger prefab loads.");

                // B) Async mode + Baked enabled -> hits cleanly without any weapon model/collider on caster, and releases AnimationClip RefCount when motion ends!
                capturedError = null;
                hitboxNode.socketBake.enabled = true;
                meleeSkill.InvalidateCompiledGraph();
                Require(CastMelee(), "Baked async melee cast did not start.");
                await Until(() => hp0 - victim.GetAttributeFloat("chp") >= 8.99f, "Baked BoneHitbox in Async mode did not hit.");
                casterClipPlayer = caster.SkillAnimator ? caster.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                if (casterClipPlayer)
                    await Until(() => !casterClipPlayer.enabled && !casterClipPlayer.IsLoadingClip, "Baked melee async AnimationClip did not finish.");
                Require(capturedError == null && LoaderEntryCount(caster.ResourceLoader) == 0,
                    "Baked BoneHitbox must execute purely from baked samples with zero errors or residual loader entries.");
                if (!string.IsNullOrEmpty(meleeClipAPath))
                    RequireClipRefZero(meleeClipAPath, "Baked melee async AnimationClip leaked RefCount");
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                var unload = SceneManager.UnloadSceneAsync(battle);
                await Until(() => unload.isDone, "BoneHitboxDualMode scene did not unload.");
                await Task.Yield();
            }

            // C) Sync mode + live disabled BoxCollider on caster in a clean battle scene -> hits cleanly via live bone sweep!
            var syncBattle = SceneManager.CreateScene("BoneHitboxSyncLive");
            try
            {
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                var hitboxNode = meleeSkill.RootSet.Actions.Single(a => a.ClassName == "BoneHitbox");
                hitboxNode.socketBake.enabled = false;
                meleeSkill.InvalidateCompiledGraph();

                var go = new GameObject(casterUid);
                go.SetActive(false);
                SceneManager.MoveGameObjectToScene(go, syncBattle);
                var animC = go.AddComponent<Animator>();
                animC.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var weapon = new GameObject("Weapon");
                weapon.transform.SetParent(go.transform, false);
                var blade = new GameObject("BladeBox");
                blade.transform.SetParent(weapon.transform, false);
                blade.transform.localPosition = new Vector3(0, 1f, 1.5f);
                var liveBox = blade.AddComponent<BoxCollider>();
                liveBox.enabled = false;
                liveBox.size = new Vector3(2f, 2f, 4f);
                var casterC = go.AddComponent<EntityComponent>();
                casterC.uid = casterUid;
                go.AddComponent<BoxCollider>().center = Vector3.up;
                go.AddComponent<DamageReciever>();
                go.SetActive(true);

                var victimC = CreateActor(syncBattle, targetUid, 1.5f);
                await Until(() => casterC.mData?.RuntimeId > 0 && victimC.mData?.RuntimeId > 0, "Sync hitbox actors did not register.");
                casterC.SetPosition(Vector3.zero, false);
                casterC.transform.rotation = Quaternion.identity;
                casterC.transform.localScale = Vector3.one;
                victimC.SetPosition(Vector3.forward * 1.5f, false);
                victimC.transform.rotation = Quaternion.identity;
                victimC.transform.localScale = Vector3.one;
                Physics.SyncTransforms();
                casterC.mData.SetAttributeValue("chp", casterC.mData.GetAttributeFloat("hp"));
                victimC.mData.SetAttributeValue("chp", victimC.mData.GetAttributeFloat("hp"));

                Require(hitboxNode.boneHitbox.Resolve(casterC.transform) == liveBox,
                    $"Expected BoneHitbox.Resolve to return liveBox (hasBox={hitboxNode.boneHitbox.hasBox}, path='{hitboxNode.boneHitbox.boxRelativePath}', root='{hitboxNode.boneHitbox.prefabRootName}').");

                float hp1 = victimC.GetAttributeFloat("chp");
                var goC = new GameObject("MeleeCastSync");
                SceneManager.MoveGameObjectToScene(goC, syncBattle);
                var castC = goC.AddComponent<CombatDamage>();
                castC.enabled = false;
                castC.PhysicsDetection = false;
                castC.mGraph = meleeSkill;
                castC.Init();
                Require(castC.TryCastSkill(casterC.mData, victimC.mData), "Live sync melee cast did not start.");
                await Until(() => hp1 - victimC.GetAttributeFloat("chp") >= 8.99f,
                    $"Live BoneHitbox in Sync mode did not hit (hp1={hp1}, chp={victimC.GetAttributeFloat("chp")}, bladePos={blade.transform.position}, bladeScale={blade.transform.lossyScale}, victimPos={victimC.transform.position}, victimScale={victimC.transform.lossyScale}).");
                Debug.Log("SKILL_REGRESSION boneHitbox asyncUnbakedError=ok asyncBakedHit=9 syncLiveHit=9");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                var unload = SceneManager.UnloadSceneAsync(syncBattle);
                await Until(() => unload.isDone, "BoneHitboxSyncLive scene did not unload.");
            }
        }

        // Dedicated standalone residue test suite covering all 8 presentation residue vectors in both Sync and Async modes.
        private async Task CheckPresentationResidue(SkillPresentationLoadMode mode)
        {
            GameSkillPaths.SetPresentationLoadModeOverride(mode);
            var battle = SceneManager.CreateScene("ResidueSuite_" + mode);
            string addrA = residuePrefabAPath.Substring("Assets/".Length);
            string addrB = residuePrefabBPath.Substring("Assets/".Length);
            string nameA = System.IO.Path.GetFileNameWithoutExtension(residuePrefabAPath) + "(Clone)";
            string nameB = System.IO.Path.GetFileNameWithoutExtension(residuePrefabBPath) + "(Clone)";
            var bindingA = new SkillPrefabBinding { path = residuePrefabAPath, guid = residuePrefabAGuid };
            var bindingB = new SkillPrefabBinding { path = residuePrefabBPath, guid = residuePrefabBGuid };

            try
            {
                AssetCacheManager.Instance.ClearUnUsed();
                var caster = CreateActor(battle, casterUid, 0);
                var victim = CreateActor(battle, targetUid, 6);
                var chest = new GameObject("UpperChest");
                chest.transform.SetParent(caster.transform, false);
                await Until(() => caster.mData?.RuntimeId > 0 && victim.mData?.RuntimeId > 0, "Residue actors did not register.");
                caster.SetPosition(Vector3.zero, false);
                caster.transform.rotation = Quaternion.identity;
                caster.transform.localScale = Vector3.one;
                victim.SetPosition(Vector3.forward * 6f, false);
                victim.transform.rotation = Quaternion.identity;
                victim.transform.localScale = Vector3.one;
                Physics.SyncTransforms();
                caster.mData.SetAttributeValue("chp", caster.mData.GetAttributeFloat("hp"));
                victim.mData.SetAttributeValue("chp", victim.mData.GetAttributeFloat("hp"));

                var state = new GraphRuntimeState();
                state.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                state.RootState.DynamicVariableDic = new Dictionary<string, float>();
                state.HandlerStates = Array.Empty<HandlerRuntimeState>();
                state.NodeStates = new NodeRuntimeState[1];
                state.RootState.SetInvolvedEntity("Dealer", caster.mData);
                state.RootState.SetInvolvedEntity("Target", victim.mData);

                var sharedEmitterGo = new GameObject("ResidueProjEmitter");
                SceneManager.MoveGameObjectToScene(sharedEmitterGo, battle);
                var sharedEmitter = sharedEmitterGo.AddComponent<CombatDamage>();
                sharedEmitter.enabled = false;
                sharedEmitter.PhysicsDetection = false;
                sharedEmitter.mGraph = skill;
                state.RootState.RootInstance = sharedEmitterGo;

                // --- Vector 1: Projectile split-lifetime (bolt disposes on contact, trail lingers trailSeconds, impact spark at root) ---
                {
                    var tempSnap = ScriptableObject.CreateInstance<SkillProjectileSnap>();
                    tempSnap.settings = new SkillProjectile
                    {
                        prefabBinding = bindingA.Copy(),
                        trailBinding = bindingB.Copy(),
                        trailSeconds = 0.2f,
                        impactBinding = bindingA.Copy(),
                        impactDuration = 0.2f,
                        speed = 25f,
                        hitBoxSize = Vector3.one * 2f
                    };
                    var projAction = new ProjectileAction
                    {
                        Uid = "ResProj",
                        ClassName = "Projectile",
                        projectileSnap = tempSnap,
                        requiresProjectileSnap = true
                    };
                    projAction.inputPort.AddRange(new[] { new PortSetting(), new PortSetting(), new PortSetting() });
                    projAction.inputPort[1].connectedNodes.Add(new EntityClass { Type = EntityType.Dealer });
                    projAction.inputPort[2].connectedNodes.Add(new EntityClass { Type = EntityType.Target });

                    projAction.Execute(state);
                    Require(FindSceneObject(battle, "投射物") != null, $"[{mode}] Residue projectile did not launch.");
                    await Until(() =>
                        CountSceneInstances(battle, nameA) == 0 &&
                        CountSceneInstances(battle, nameB) == 0 &&
                        CountSceneComponents<SkillOwnedPrefabSlot>(battle) == 0 &&
                        SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                        !FindSceneObject(battle, "投射物"),
                        $"[{mode}] Projectile host/bolt/trail/impact left residue while battle scene was still active.");

                    RequireRefZero(residuePrefabAPath, $"[{mode}] Projectile bolt/impact RefCount leaked");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] Projectile trail RefCount leaked");
                    Destroy(tempSnap);
                }

                // --- Vector 2: Actor-attached VFX natural expiry (followRotation true & false) + Actor mid-playback exit ---
                {
                    foreach (bool followRot in new[] { true, false })
                    {
                        var cueAction = new OriginalSkillVisualAction
                        {
                            Uid = "ResAttachedFx",
                            ClassName = "OriginalSkillVisual",
                            visualEffect = new OriginalSkillGraph.EffectCue
                            {
                                prefabBinding = bindingA.Copy(),
                                followBone = true,
                                followRotation = followRot,
                                duration = 0.18f
                            }
                        };
                        cueAction.IntValues.Add(1);
                        cueAction.inputPort.AddRange(new[] { new PortSetting(), new PortSetting(), new PortSetting() });
                        cueAction.inputPort[1].connectedNodes.Add(new EntityClass { Type = EntityType.Dealer });
                        cueAction.Execute(state);

                        await Until(() => CountInstances(nameA) > 0, $"[{mode}] Attached VFX (followRotation={followRot}) did not spawn on caster.");
                        await Until(() =>
                            CountSceneComponents<SkillOwnedPrefabSlot>(battle) == 0 &&
                            CountInstances(nameA) == 0,
                            $"[{mode}] Attached VFX (followRotation={followRot}) slot or clone lingered after duration.");
                        Require(LoaderEntryCount(caster.ResourceLoader) == 0,
                            $"[{mode}] Caster ResourceLoader retained stale entry after attached VFX expired.");
                        RequireRefZero(residuePrefabAPath, $"[{mode}] Attached VFX RefCount leaked after natural expiry");
                    }

                    // Mid-playback actor destruction
                    var ephemeral = CreateActor(battle, targetUid, 12);
                    await Until(() => ephemeral.mData?.RuntimeId > 0, "Ephemeral actor did not register.");
                    SkillOwnedPrefabSlot.Create(ephemeral.ResourceLoader, ephemeral.transform, "LongFx", addrB, CombatClock.Now(), timed: true, configuredDuration: 15f);
                    if (mode == SkillPresentationLoadMode.Sync)
                        Require(CountInstances(nameB) == 1, "[Sync] Ephemeral VFX did not spawn synchronously.");
                    Destroy(ephemeral.gameObject);
                    await Until(() => !ephemeral && CountInstances(nameB) == 0 && PendingAsyncTargetCount() == 0,
                        $"[{mode}] Destroying actor mid-playback leaked VFX clone or async callback.");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] Ephemeral actor exit leaked VFX RefCount");
                }

                // --- Vector 3: World VFX + Self-Destructing CombatDamage + Burst Pool Cap (24 > MaxIdleNodes 16) ---
                {
                    var dmgProjGo = new GameObject("SelfDestructCombatDamage");
                    SceneManager.MoveGameObjectToScene(dmgProjGo, battle);
                    var dmgProj = dmgProjGo.AddComponent<CombatDamage>();
                    dmgProj.PhysicsDetection = false;
                    dmgProj.ProjectileMode = CombatDamage.ProjectileModes.ScriptDrive;
                    dmgProj.ProjectileUseGravity = false;
                    dmgProj.ProjectileSpeed = 1f;
                    dmgProj.ProjectileLife = 0.05f;
                    dmgProj.ExhaustedPrefabBinding = bindingA.Copy();
                    dmgProj.ExhaustedDuration = 0.2f;
                    dmgProj.Launch(Vector3.forward);

                    for (int i = 0; i < 24; i++)
                    {
                        SkillWorldEffectPlayback.Spawn(
                            battle,
                            addrB,
                            Vector3.right * i,
                            Quaternion.identity,
                            Vector3.one,
                            configuredDuration: 0.18f,
                            startedAt: CombatClock.Now());
                    }

                    await Until(() =>
                        !dmgProjGo &&
                        SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                        CountInstances(nameA) == 0 &&
                        CountInstances(nameB) == 0 &&
                        PendingAsyncTargetCount() == 0,
                        $"[{mode}] World VFX or CombatDamage exhausted effect lingered.");
                    await Task.Yield();

                    var worldNodes = FindObjectsOfType<SkillWorldEffectPlayback>(true)
                        .Where(n => n.gameObject.scene == battle).ToArray();
                    Require(worldNodes.Length > 0 && worldNodes.Length <= 16,
                        $"[{mode}] World VFX idle pool exceeded MaxIdleNodes=16 (found {worldNodes.Length}).");
                    Require(worldNodes.All(n => n.transform.childCount == 0 && LoaderEntryCount(n.GetComponent<BaseResLoaderAsyncMono>()) == 0),
                        $"[{mode}] Idle pooled SkillWorldEffectPlayback retained child clone or BaseResLoader entry.");
                    RequireRefZero(residuePrefabAPath, $"[{mode}] CombatDamage ExhaustedPrefab RefCount leaked");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] Burst SkillWorldEffectPlayback RefCount leaked");

                    // Early pool-node destruction while world VFX instance is alive: verifies ResInstDestroy + SkillWorldEffectPlayback.OnDestroy
                    var earlyNode = SkillWorldEffectPlayback.Spawn(battle, addrB, Vector3.up, Quaternion.identity, Vector3.one, 10f, CombatClock.Now());
                    GameObject earlyWorldInst = null;
                    await Until(() => (earlyWorldInst = FindSceneObject(battle, nameB)) != null,
                        $"[{mode}] Early-destroy world VFX did not spawn.");
                    Require(earlyWorldInst.GetComponent<ResInstDestroy>() != null,
                        $"[{mode}] SkillWorldEffectPlayback clone must carry ResInstDestroy from ResourceMgr.InstantiateGameObj.");
                    Destroy(earlyNode.gameObject);
                    await Until(() => !earlyNode && !earlyWorldInst && CountSceneInstances(battle, nameB) == 0,
                        $"[{mode}] Destroying SkillWorldEffectPlayback node early did not clean up world VFX instance.");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] Early SkillWorldEffectPlayback destroy leaked RefCount");
                }

                // --- Vector 4: Buff Persistent VFX (Add -> Update -> Remove 1s fade, plus same-frame Add+Remove cancel) ---
                var oteDb = GameManager.OverTimeEffectData;
                if (oteDb)
                {
                    const string tempBuffUid = "__residue_vfx_buff__";
                    var tempIdKey = new IdKey(oteDb.IdManager.AvaliableId, tempBuffUid);
                    oteDb.IdManager.idToKey.Add(tempIdKey);
                    typeof(StringIdManager).GetField("runtimeInited", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?.SetValue(oteDb.IdManager, false);
                    var tempBuff = new OverTimeEffect { uid = tempBuffUid, name = "ResidueBuff", duration = 5f };
                    tempBuff.mCustomField.Add(new CustomField
                    {
                        key = "vfx",
                        loadMethod = LoadMethod.Custom,
                        loadPath = residuePrefabAPath,
                        assetGuid = residuePrefabAGuid
                    });
                    oteDb.overTimeEffects.Add(tempBuff);
                    var oteDicField = typeof(OverTimeEffectObject).GetField("OverTimeEffectDic", BindingFlags.NonPublic | BindingFlags.Instance);
                    (oteDicField?.GetValue(oteDb) as IDictionary)?.Clear();

                    var ctrlGo = new GameObject("ResidueBuffActor");
                    ctrlGo.SetActive(false);
                    SceneManager.MoveGameObjectToScene(ctrlGo, battle);
                    var ctrlEntity = ctrlGo.AddComponent<EntityComponent>();
                    ctrlEntity.uid = casterUid;
                    ctrlGo.AddComponent<Animator>();
                    var ctrl = ctrlGo.AddComponent<CharacterControl>();
                    foreach (var mb in ctrlGo.GetComponents<MonoBehaviour>())
                        if (mb != ctrlEntity) mb.enabled = false;
                    ctrlGo.SetActive(true);
                    await Until(() => ctrlEntity.mData?.RuntimeId > 0, "Buff actor did not register.");
                    ctrlEntity.mData.SetAttributeValue("chp", ctrlEntity.mData.GetAttributeFloat("hp"));

                    try
                    {
                        // Case A: Add -> Update -> Remove (fades 1s, then disposes slot & clears prefab ref)
                        ctrl.OnOverTimeChange(tempBuffUid, null, OverTimeEffectEventType.Add);
                        await Until(() => CountInstances(nameA) == 1, $"[{mode}] Buff VFX did not spawn on Add.");
                        ctrl.OnOverTimeChange(tempBuffUid, null, OverTimeEffectEventType.Update);
                        Require(ctrlGo.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 1 && CountInstances(nameA) == 1,
                            $"[{mode}] Buff Update created duplicate VFX slot.");

                        ctrl.OnOverTimeChange(tempBuffUid, null, OverTimeEffectEventType.Remove);
                        await Until(() =>
                            ctrlGo.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 0 &&
                            CountInstances(nameA) == 0,
                            $"[{mode}] Buff VFX slot or clone lingered after Remove fade-out.");
                        Require(LoaderEntryCount(ctrlEntity.ResourceLoader) == 0,
                            $"[{mode}] Buff actor ResourceLoader retained stale entry after Remove.");
                        RequireRefZero(residuePrefabAPath, $"[{mode}] Buff VFX RefCount leaked after Remove");

                        // Case B: Immediate Add + Remove on same frame (cancels in-flight async load without spawning zombie)
                        ctrl.OnOverTimeChange(tempBuffUid, null, OverTimeEffectEventType.Add);
                        ctrl.OnOverTimeChange(tempBuffUid, null, OverTimeEffectEventType.Remove);
                        await Until(() =>
                            ctrlGo.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 0 &&
                            CountInstances(nameA) == 0 &&
                            PendingAsyncTargetCount() == 0,
                            $"[{mode}] Same-frame Buff Add+Remove left zombie slot or clone.");
                        Require(LoaderEntryCount(ctrlEntity.ResourceLoader) == 0,
                            $"[{mode}] Same-frame Buff Add+Remove left entry in ResourceLoader.");
                        RequireRefZero(residuePrefabAPath, $"[{mode}] Same-frame Buff Add+Remove leaked RefCount");
                    }
                    finally
                    {
                        oteDb.overTimeEffects.Remove(tempBuff);
                        oteDb.IdManager.idToKey.Remove(tempIdKey);
                        typeof(StringIdManager).GetField("runtimeInited", BindingFlags.NonPublic | BindingFlags.Instance)
                            ?.SetValue(oteDb.IdManager, false);
                        (oteDicField?.GetValue(oteDb) as IDictionary)?.Clear();
                        Destroy(ctrlGo);
                        await Until(() => !ctrlGo, "Buff actor did not destroy.");
                        GameManager.SetEntityInstance(casterUid, caster);
                    }
                }

                // --- Vector 5: InstantiateAction Child Mode & World Standalone Host Self-Cleanup ---
                {
                    // Child mode on caster
                    var childInst = new InstantiateAction
                    {
                        Uid = "ResInstChild",
                        ClassName = "Instantiate",
                        asChild = true,
                        prefabBinding = bindingA.Copy(),
                        path = residuePrefabAPath
                    };
                    childInst.inputPort.AddRange(new[] { new PortSetting(), new PortSetting() });
                    childInst.inputPort[1].connectedNodes.Add(new EntityClass { Type = EntityType.Dealer });
                    childInst.Execute(state);

                    GameObject spawnedChild = null;
                    await Until(() => (spawnedChild = caster.GetComponentsInChildren<Transform>(true)
                        .Select(t => t.gameObject).FirstOrDefault(g => g.name == nameA)) != null,
                        $"[{mode}] Child InstantiateAction did not spawn on caster.");
                    Require(spawnedChild.GetComponent<ResInstDestroy>() != null,
                        $"[{mode}] SkillOwnedPrefabSlot clone must carry ResInstDestroy from ResourceMgr.InstantiateGameObj.");
                    Destroy(spawnedChild);
                    await Until(() =>
                        caster.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 0 &&
                        CountInstances(nameA) == 0,
                        $"[{mode}] Destroying child InstantiateAction clone left empty slot on caster.");
                    Require(LoaderEntryCount(caster.ResourceLoader) == 0,
                        $"[{mode}] Caster ResourceLoader retained entry after child InstantiateAction clone was destroyed.");
                    RequireRefZero(residuePrefabAPath, $"[{mode}] Child InstantiateAction leaked RefCount");

                    // World standalone mode (!asChild): destroying the spawned clone must also auto-destroy the standalone host!
                    var worldAnchor = new GameObject("WorldInstOrigin");
                    SceneManager.MoveGameObjectToScene(worldAnchor, battle);
                    state.RootState.RootInstance = worldAnchor;
                    var worldInst = new InstantiateAction
                    {
                        Uid = "ResInstWorld",
                        ClassName = "Instantiate",
                        asChild = false,
                        prefabBinding = bindingB.Copy(),
                        path = residuePrefabBPath
                    };
                    worldInst.Execute(state);

                    GameObject spawnedWorld = null;
                    await Until(() => (spawnedWorld = FindSceneObject(battle, nameB)) != null,
                        $"[{mode}] World InstantiateAction did not spawn.");
                    Destroy(spawnedWorld);
                    await Until(() =>
                        CountInstances(nameB) == 0 &&
                        !battle.GetRootGameObjects().Any(g => g.name.StartsWith("Instantiate_", StringComparison.Ordinal)) &&
                        CountSceneComponents<SkillOwnedPrefabSlot>(battle) == 0,
                        $"[{mode}] Destroying world InstantiateAction clone left empty standalone host shell.");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] World InstantiateAction leaked RefCount");
                    Destroy(worldAnchor);
                }

                // --- Vector 6: EntityComponent Avatar Model Swap (A -> B) & ClearModelPrefab ---
                {
                    caster.LoadModelPrefab(bindingA, "ResidueModelSlot");
                    if (mode == SkillPresentationLoadMode.Sync)
                        Require(caster.ActiveModelInstance && CountInstances(nameA) == 1, "[Sync] Model A did not mount.");
                    // Immediately swap to Model B (in Async mode, cancels/replaces A cleanly!)
                    caster.LoadModelPrefab(bindingB, "ResidueModelSlot");
                    await Until(() => caster.ActiveModelInstance && CountInstances(nameB) == 1 && CountInstances(nameA) == 0 && PendingAsyncTargetCount() == 0,
                        $"[{mode}] Swapping EntityComponent model A -> B did not clean up model A.");
                    RequireRefZero(residuePrefabAPath, $"[{mode}] Swapped-out model A leaked RefCount");

                    caster.ClearModelPrefab();
                    await Until(() => !caster.ActiveModelInstance &&
                        caster.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 0 &&
                        CountInstances(nameB) == 0,
                        $"[{mode}] ClearModelPrefab left model B or slot on actor.");
                    Require(LoaderEntryCount(caster.ResourceLoader) == 0,
                        $"[{mode}] Actor ResourceLoader retained entry after ClearModelPrefab.");
                    RequireRefZero(residuePrefabBPath, $"[{mode}] Cleared model B leaked RefCount");

                    // Re-entrant ClearModelPrefab inside onLoaded callback must not leak m_ResMap or RefCount
                    bool reentrantCallbackRan = false;
                    caster.LoadModelPrefab(bindingA, "ReentrantModelSlot", _ =>
                    {
                        reentrantCallbackRan = true;
                        caster.ClearModelPrefab();
                    });
                    await Until(() => reentrantCallbackRan && PendingAsyncTargetCount() == 0 &&
                        caster.GetComponentsInChildren<SkillOwnedPrefabSlot>(true).Length == 0 &&
                        CountInstances(nameA) == 0,
                        $"[{mode}] Re-entrant ClearModelPrefab in onLoaded left model slot or instance.");
                    await Task.Yield();
                    Require(LoaderEntryCount(caster.ResourceLoader) == 0,
                        $"[{mode}] Re-entrant ClearModelPrefab in onLoaded leaked entry in caster.ResourceLoader.");
                    RequireRefZero(residuePrefabAPath, $"[{mode}] Re-entrant ClearModelPrefab in onLoaded leaked RefCount");

                    // Actor SetActive(false) must immediately dispose world-root followSlot (followBone && !followRotation)
                    if (bindingB.TryGetAddress(out string followAddr))
                    {
                        var followSlot = SkillOwnedPrefabSlot.Create(
                            caster.ResourceLoader,
                            null,
                            "FollowDeactivateProbe",
                            followAddr,
                            CombatClock.Now(),
                            timed: true,
                            configuredDuration: 10f,
                            applyCatchUp: true);
                        followSlot.BindActorFollow(new SkillEntityHandle(caster), "root");
                        await Until(() => !followSlot.IsLoading, $"[{mode}] FollowDeactivateProbe did not finish loading.");
                        caster.gameObject.SetActive(false);
                        await Until(() => !followSlot && CountInstances(nameB) == 0,
                            $"[{mode}] Deactivating actor did not dispose world-root followSlot.");
                        caster.gameObject.SetActive(true);
                        Require(LoaderEntryCount(caster.ResourceLoader) == 0,
                            $"[{mode}] Actor deactivation left followSlot entry in caster.ResourceLoader.");
                        RequireRefZero(residuePrefabBPath, $"[{mode}] Actor deactivation followSlot leaked RefCount");
                    }
                }

                // --- Vector 7: Burst Sound Playback (20 > MaxIdleNodes 16) & Clip Release ---
                if (!string.IsNullOrEmpty(soundAddress))
                {
                    var sound = new PlaySoundAction
                    {
                        ClassName = "PlaySound",
                        path = soundAddress,
                        is3d = false,
                        audioBinding = new SkillAudioBinding { path = soundAddress, clipLength = 1.5f }
                    };
                    state.RootState.RootInstance = caster.gameObject;
                    for (int i = 0; i < 20; i++)
                        sound.Execute(state);

                    await Until(() => SkillSoundPlayback.ActiveNodeCount(battle) == 0 && PendingAsyncTargetCount() == 0,
                        $"[{mode}] Burst sound nodes did not finish.");
                    await Task.Yield();
                    var soundNodes = FindObjectsOfType<SkillSoundPlayback>(true)
                        .Where(n => n.gameObject.scene == battle).ToArray();
                    Require(soundNodes.Length > 0 && soundNodes.Length <= 8,
                        $"[{mode}] Sound idle pool exceeded MaxIdleNodes=8 (found {soundNodes.Length}).");
                    Require(soundNodes.All(n => n.GetComponent<AudioSource>().clip == null &&
                        LoaderEntryCount(n.GetComponent<BaseResLoaderAsyncMono>()) == 0),
                        $"[{mode}] Idle sound node retained AudioClip or BaseResLoader entry.");
                    var audioCache = FindAudioCache(soundAddress);
                    Require(audioCache == null || audioCache.RefCount == 0,
                        $"[{mode}] Burst sound leaked AudioClip RefCount ({audioCache?.RefCount ?? -1}).");
                }

                // --- Vector 8: SkillPlayback.Trace (LineRenderer Material), OteUi (RawImage Texture), and BaseResLoaderAsyncMono _OnLoadFail ---
                {
                    // 8a) SkillPlayback.Signal -> Trace LineRenderer material in both Sync & Async modes
                    var pbHost = SkillPlayback.On(sharedEmitter).ProjectileHost();
                    pbHost.Signal(caster, caster.transform.position, "测试环", 0.12f, Color.cyan);
                    LineRenderer traceLine = null;
                    await Until(() =>
                    {
                        var found = FindSceneObject(battle, "测试环");
                        traceLine = found ? found.GetComponent<LineRenderer>() : null;
                        return traceLine && traceLine.sharedMaterial != null;
                    }, $"[{mode}] SkillPlayback.Trace LineRenderer material did not bind.");
                    await Until(() => !FindSceneObject(battle, "测试环") && PendingAsyncTargetCount() == 0,
                        $"[{mode}] SkillPlayback.Signal Trace line did not clean up.");
                    Require(LoaderEntryCount(pbHost.GetComponent<BaseResLoaderAsyncMono>()) == 0,
                        $"[{mode}] SkillPlayback host loader retained TraceMaterial entry after line destroy.");

                    // 8b) OteUi RawImage Buff icon via BaseResLoaderAsyncMono (zero RegListener, repeated reuse + ReleaseIcon)
                    if (!string.IsNullOrEmpty(iconAddress))
                    {
                        var uiGo = new GameObject("ResidueOteUi");
                        SceneManager.MoveGameObjectToScene(uiGo, battle);
                        var rawImg = uiGo.AddComponent<UnityEngine.UI.RawImage>();
                        var oteUi = uiGo.AddComponent<OteUi>();
                        oteUi.icon = rawImg;
                        var iconSetting = new OverTimeEffect
                        {
                            iconLoadMethod = LoadMethod.Custom,
                            iconPath = iconAddress
                        };
                        for (int r = 0; r < 3; r++)
                        {
                            oteUi.BindIcon(iconSetting);
                            await Until(() => rawImg.texture != null && PendingAsyncTargetCount() == 0,
                                $"[{mode}] OteUi RawImage texture did not bind on pass {r}.");
                        }
                        oteUi.ReleaseIcon();
                        var uiLoader = uiGo.GetComponent<BaseResLoaderAsyncMono>();
                        Require(rawImg.texture == null && LoaderEntryCount(uiLoader) == 0 && PendingAsyncTargetCount() == 0,
                            $"[{mode}] OteUi ReleaseIcon retained texture or BaseResLoader entry.");
                        Destroy(uiGo);
                        await Task.Yield();
                    }

                    // 8c) All 14 BaseResLoaderAsyncMono.Load*Async synchronous-failure _OnLoadFail(id) & retry checks
                    if (mode == SkillPresentationLoadMode.Async)
                    {
                        var failGo = new GameObject("AsyncFailGuardHost");
                        SceneManager.MoveGameObjectToScene(failGo, battle);
                        var failLoader = failGo.AddComponent<BaseResLoaderAsyncMono>();
                        var dummyCustom = failGo.AddComponent<DummyCustomLoaderListener>();
                        var textMesh = new GameObject("TM").AddComponent<TextMesh>();
                        textMesh.transform.SetParent(failGo.transform, false);
                        var uiText = new GameObject("UT").AddComponent<UnityEngine.UI.Text>();
                        uiText.transform.SetParent(failGo.transform, false);
                        var anim = new GameObject("Anim").AddComponent<Animator>();
                        anim.transform.SetParent(failGo.transform, false);
                        var sr = new GameObject("SR").AddComponent<SpriteRenderer>();
                        sr.transform.SetParent(failGo.transform, false);
                        var raw = new GameObject("RI").AddComponent<UnityEngine.UI.RawImage>();
                        raw.transform.SetParent(failGo.transform, false);
                        var mr = new GameObject("MR").AddComponent<MeshRenderer>();
                        mr.transform.SetParent(failGo.transform, false);
                        var lr = new GameObject("LR").AddComponent<LineRenderer>();
                        lr.transform.SetParent(failGo.transform, false);

                        foreach (string badPath in new[] { "", "InvalidNonRes/missing.asset", "InvalidNonRes/missing.asset" })
                        {
                            Require(!failLoader.LoadFairyGUIPackTextAssetAsync(badPath, dummyCustom), "Expected FairyGUI async fail");
                            Require(!failLoader.LoadFontAsync(badPath, textMesh), "Expected TextMesh font async fail");
                            Require(!failLoader.LoadFontAsync(badPath, uiText), "Expected UIText font async fail");
                            Require(!failLoader.LoadPrefabAsync(badPath, dummyCustom), "Expected Prefab async fail");
                            Require(!failLoader.LoadAudioClipAsync(badPath, dummyCustom), "Expected AudioClip async fail");
                            Require(!failLoader.LoadAnimationClipAsync(badPath, dummyCustom), "Expected AnimationClip async fail");
                            Require(!failLoader.LoadScriptObjectAsync(badPath, dummyCustom), "Expected ScriptObject async fail");
                            Require(!failLoader.LoadAniControllerAsync(badPath, anim), "Expected AnimatorController async fail");
                            if (string.IsNullOrEmpty(badPath))
                                Require(!failLoader.LoadMainSceneABAsync(badPath, isInterAB: true), "Expected MainSceneAB empty-path async fail");
                            Require(!failLoader.LoadMainTextureAsync(badPath, sr), "Expected SpriteRenderer texture async fail");
                            Require(!failLoader.LoadTextureAsync(badPath, raw), "Expected RawImage texture async fail");
                            Require(!failLoader.LoadMainTextureAsync(badPath, mr), "Expected MeshRenderer texture async fail");
                            Require(!failLoader.LoadMaterialAsync(badPath, sr), "Expected SpriteRenderer material async fail");
                            Require(!failLoader.LoadMaterialAsync(badPath, mr), "Expected MeshRenderer material async fail");
                            Require(!failLoader.LoadMaterialAsync(badPath, lr), "Expected LineRenderer material async fail");
                            Require(PendingAsyncTargetCount() == 0,
                                $"Synchronous Load*Async failure for '{badPath}' leaked ListenerLoaderNode in m_LoadingList.");
                        }

                        Destroy(failGo);
                        await Task.Yield();
                    }
                }

                // --- Vector 9: Battle Scene Unload Final Sweep ---
                var unload = SceneManager.UnloadSceneAsync(battle);
                await Until(() => unload.isDone, $"[{mode}] Residue battle scene did not unload.");
                await Task.Yield();
                AssetCacheManager.Instance.ClearUnUsed();

                Require(CountInstances(nameA) == 0 && CountInstances(nameB) == 0,
                    $"[{mode}] Clones survived battle scene unload.");
                Require(FindObjectsOfType<SkillOwnedPrefabSlot>(true).Length == 0,
                    $"[{mode}] SkillOwnedPrefabSlot survived battle scene unload.");
                Require(!FindObjectsOfType<SkillWorldEffectPlayback>(true).Any(n => !n.gameObject.scene.isLoaded),
                    $"[{mode}] SkillWorldEffectPlayback survived battle scene unload.");
                Require(PendingAsyncTargetCount() == 0,
                    $"[{mode}] BaseResLoaderAsyncMgr retained dangling async targets after scene unload.");
                RequireRefZero(residuePrefabAPath, $"[{mode}] Post-unload PrefabA RefCount != 0");
                RequireRefZero(residuePrefabBPath, $"[{mode}] Post-unload PrefabB RefCount != 0");

                Debug.Log($"PRESENTATION_RESIDUE_SUITE PASS mode={mode} vectors=9 slots=0 clones=0 loaderMaps=0 asyncTargets=0 refCounts=0");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                if (battle.IsValid() && battle.isLoaded)
                {
                    var unload = SceneManager.UnloadSceneAsync(battle);
                    while (!unload.isDone) await Task.Yield();
                }
            }
        }

        private static int CountSceneInstances(Scene scene, string cloneName) =>
            scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Count(t => t.name == cloneName);

        private static GameObject FindSceneObject(Scene scene, string cloneName) =>
            scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Select(t => t.gameObject)
                .FirstOrDefault(g => g.name == cloneName);

        private static int CountSceneComponents<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<T>(true))
                .Count();

        private static int LoaderEntryCount(BaseResLoader loader)
        {
            if (!loader) return 0;
            var field = typeof(BaseResLoader).GetField("m_ResMap", BindingFlags.NonPublic | BindingFlags.Instance);
            Require(field != null, "BaseResLoader.m_ResMap reflection failed.");
            var map = field.GetValue(loader) as ICollection;
            return map?.Count ?? 0;
        }

        private static int PendingAsyncTargetCount()
        {
            var field = typeof(BaseResLoaderAsyncMono).GetField("m_LoadingList", BindingFlags.NonPublic | BindingFlags.Instance);
            Require(field != null, "BaseResLoaderAsyncMono.m_LoadingList reflection failed.");
            int total = 0;
            foreach (var loader in FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                if (field.GetValue(loader) is ICollection list)
                    total += list.Count;
            }
            return total;
        }

        private static AssetCache FindPrefabCache(string projectPath)
        {
            const string prefix = "Assets/Resources/";
            string key = System.IO.Path.ChangeExtension(projectPath.Substring(prefix.Length), null);
            var prefab = Resources.Load<GameObject>(key);
            return prefab ? AssetCacheManager.Instance.FindOrgObjCache(prefab) : null;
        }

        private static void RequireRefZero(string projectPath, string detail)
        {
            var cache = FindPrefabCache(projectPath);
            if (cache != null && cache.RefCount != 0)
                throw new InvalidOperationException($"{detail} (actual RefCount={cache.RefCount})");
        }

        private static AssetCache FindAnimationClipCache(string projectPath)
        {
            const string prefix = "Assets/Resources/";
            string key = System.IO.Path.ChangeExtension(projectPath.Substring(prefix.Length), null);
            var clip = Resources.Load<AnimationClip>(key);
            return clip ? AssetCacheManager.Instance.FindOrgObjCache(clip) : null;
        }

        private static void RequireClipRefZero(string projectPath, string detail)
        {
            var cache = FindAnimationClipCache(projectPath);
            if (cache != null && cache.RefCount != 0)
                throw new InvalidOperationException($"{detail} (actual RefCount={cache.RefCount})");
        }

        private async Task CheckAnimationClipDualModeAndRefCount(SkillPresentationLoadMode mode)
        {
            var main = SceneManager.GetActiveScene();
            var battle = SceneManager.CreateScene("AnimClipRefSuite_" + mode);
            SceneManager.SetActiveScene(battle);
            GameSkillPaths.SetPresentationLoadModeOverride(mode);
            try
            {
                AssetCacheManager.Instance.ClearUnUsed();
                SkillClipPlayer.ResetDiagnostics();

                var bindingA = new SkillAnimationClipBinding
                {
                    path = meleeClipAPath,
                    guid = meleeClipAGuid,
                    clipLength = meleeClipALength > 0f ? meleeClipALength : 0.3f,
                    isLooping = false,
                    frameRate = 60f
                };
                var bindingB = new SkillAnimationClipBinding
                {
                    path = meleeClipBPath,
                    guid = meleeClipBGuid,
                    clipLength = meleeClipBLength > 0f ? meleeClipBLength : 0.8f,
                    isLooping = false,
                    frameRate = 60f
                };
                var motionA = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = bindingA };
                var motionB = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = bindingB };

                var actor1 = CreateActor(battle, casterUid, 0f, withAnimator: true);
                var actor2 = CreateActor(battle, targetUid, 3f, withAnimator: true);
                await Until(() => actor1.mData?.RuntimeId > 0 && actor2.mData?.RuntimeId > 0,
                    $"[{mode}] AnimClipRefSuite actors did not register.");

                GraphRuntimeState MakeCast(EntityComponent caster)
                {
                    var root = new GraphRuntimeState();
                    root.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                    root.RootState.DynamicVariableDic = new Dictionary<string, float>();
                    return root.ForCast(caster.mData);
                }

                // Vector 1: Normal playback -> active RefCount == 1 -> natural completion -> RefCount == 0
                {
                    var cast1 = MakeCast(actor1);
                    Require(actor1.PlaySkillMotion(motionA, cast1, out string err1) && err1 == null,
                        $"[{mode}] PlaySkillMotion(motionA) failed: {err1}");
                    var player1 = actor1.SkillAnimator.GetComponent<SkillClipPlayer>();
                    Require(player1 != null, $"[{mode}] Missing SkillClipPlayer on actor1.");

                    if (mode == SkillPresentationLoadMode.Sync)
                    {
                        Require(!player1.IsLoadingClip && player1.enabled,
                            "[Sync] Expected immediate Playing state.");
                    }
                    else
                    {
                        await Until(() => !player1.IsLoadingClip && player1.enabled,
                            "[Async] ClipA did not enter Playing state.");
                    }

                    Require((FindAnimationClipCache(meleeClipAPath)?.RefCount ?? 0) == 1,
                        $"[{mode}] Expected active ClipA RefCount == 1 while playing, got {FindAnimationClipCache(meleeClipAPath)?.RefCount ?? 0}.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 1,
                        $"[{mode}] Expected 1 m_ResMap entry on actor1 while ClipA plays.");

                    await Until(() => !player1.enabled, $"[{mode}] ClipA did not finish naturally.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 0 && PendingAsyncTargetCount() == 0,
                        $"[{mode}] actor1 retained m_ResMap or pending async target after natural completion.");
                    RequireClipRefZero(meleeClipAPath, $"[{mode}] ClipA leaked RefCount after natural completion");
                }

                // Vector 2: Mid-play InterruptCast -> immediate StopClip -> RefCount == 0
                {
                    var cast2 = MakeCast(actor1);
                    Require(actor1.PlaySkillMotion(motionB, cast2, out _), $"[{mode}] PlaySkillMotion(motionB) failed.");
                    var player1 = actor1.SkillAnimator.GetComponent<SkillClipPlayer>();
                    await Until(() => !player1.IsLoadingClip && player1.enabled,
                        $"[{mode}] ClipB did not enter Playing state before interrupt.");
                    Require((FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0) == 1,
                        $"[{mode}] Expected ClipB RefCount == 1 before interrupt.");

                    actor1.InterruptCast();
                    await Until(() => !player1.enabled && PendingAsyncTargetCount() == 0,
                        $"[{mode}] ClipB did not stop after InterruptCast.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 0,
                        $"[{mode}] actor1 retained m_ResMap entry after InterruptCast.");
                    RequireClipRefZero(meleeClipBPath, $"[{mode}] ClipB leaked RefCount after InterruptCast");
                }

                // Vector 3: Concurrent multi-actor playback of same clip (RefCount 0 -> 2 -> 1 -> 0)
                {
                    var castA = MakeCast(actor1);
                    var castB = MakeCast(actor2);
                    Require(actor1.PlaySkillMotion(motionB, castA, out _) && actor2.PlaySkillMotion(motionB, castB, out _),
                        $"[{mode}] Concurrent PlaySkillMotion(motionB) failed.");
                    var p1 = actor1.SkillAnimator.GetComponent<SkillClipPlayer>();
                    var p2 = actor2.SkillAnimator.GetComponent<SkillClipPlayer>();
                    await Until(() => !p1.IsLoadingClip && p1.enabled && !p2.IsLoadingClip && p2.enabled,
                        $"[{mode}] Concurrent ClipB players did not both enter Playing state.");

                    Require((FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0) == 2,
                        $"[{mode}] Expected shared ClipB RefCount == 2 across two actors, got {FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0}.");

                    actor1.InterruptCast();
                    await Until(() => !p1.enabled, $"[{mode}] actor1 ClipB did not stop on interrupt.");
                    Require(p2.enabled && (FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0) == 1,
                        $"[{mode}] Expected shared ClipB RefCount == 1 while actor2 continues playing, got {FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0}.");

                    await Until(() => !p2.enabled, $"[{mode}] actor2 ClipB did not finish naturally.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 0 && LoaderEntryCount(actor2.ResourceLoader) == 0,
                        $"[{mode}] Loader m_ResMap non-empty after concurrent ClipB finished.");
                    RequireClipRefZero(meleeClipBPath, $"[{mode}] Shared ClipB leaked RefCount after both actors finished");
                }

                // Vector 4: InitialTime catch-up seek + Pre-expired skip
                {
                    Require(bindingB.TryGetAddress(out string addrB), "Missing runtime address for ClipB.");
                    var p1 = actor1.SkillAnimator.GetComponent<SkillClipPlayer>();
                    var seekCast = MakeCast(actor1);
                    Require(p1.PlayAddress(actor1.SkillAnimator, actor1.ResourceLoader, addrB, seekCast, initialTime: 0.35d),
                        $"[{mode}] PlayAddress with initialTime=0.35s failed.");
                    await Until(() => !p1.IsLoadingClip && p1.enabled,
                        $"[{mode}] Seeked ClipB did not enter Playing state.");
                    Require(p1.CurrentTime >= 0.33d,
                        $"[{mode}] Expected ClipB CurrentTime >= 0.33s after catch-up, got {p1.CurrentTime:0.000}s.");
                    await Until(() => !p1.enabled, $"[{mode}] Seeked ClipB did not finish.");
                    RequireClipRefZero(meleeClipBPath, $"[{mode}] Seeked ClipB leaked RefCount");

                    int skippedBefore = SkillClipPlayer.TotalSkippedCount;
                    var preExpiredCast = MakeCast(actor1);
                    Require(motionA.PlayAtTime(actor1.SkillAnimator, preExpiredCast, bindingA.clipLength + 0.05d, out string skipErr) && skipErr == null,
                        $"[{mode}] Pre-expired PlayAtTime returned error: {skipErr}");
                    Require(!p1.enabled && SkillClipPlayer.TotalSkippedCount > skippedBefore,
                        $"[{mode}] Pre-expired non-looping ClipA was not skipped cleanly.");
                    RequireClipRefZero(meleeClipAPath, $"[{mode}] Pre-expired ClipA leaked RefCount");
                }

                // Vector 5 (Async-specific): In-flight override (A->B and A->A), in-flight InterruptCast, late-arrival OnLoaded skip, and actor OnDestroy mid-load
                if (mode == SkillPresentationLoadMode.Async)
                {
                    var framePump = Resources.FindObjectsOfTypeAll<ResourceManagerFramePump>().FirstOrDefault();
                    Require(framePump, "Missing ResourceManagerFramePump singleton.");
                    var p1 = actor1.SkillAnimator.GetComponent<SkillClipPlayer>();

                    // 5a) Rapid in-flight override ClipA -> ClipB & same-clip re-trigger ClipB -> ClipB while pump paused
                    AssetCacheManager.Instance.ClearUnUsed();
                    framePump.enabled = false;
                    try
                    {
                        var castOverride = MakeCast(actor1);
                        Require(actor1.PlaySkillMotion(motionA, castOverride, out _) && p1.IsLoadingClip,
                            "[Async] Expected ClipA to enter IsLoadingClip while pump paused.");
                        Require(actor1.PlaySkillMotion(motionB, castOverride, out _) && p1.IsLoadingClip,
                            "[Async] Expected override ClipB to remain IsLoadingClip while pump paused.");
                        Require(actor1.PlaySkillMotion(motionB, castOverride, out _) && p1.IsLoadingClip,
                            "[Async] Expected same-clip re-trigger ClipB->ClipB to remain IsLoadingClip.");
                    }
                    finally
                    {
                        if (framePump) framePump.enabled = true;
                    }
                    await Until(() => !p1.IsLoadingClip && p1.enabled,
                        "[Async] Overridden ClipB did not enter Playing state after pump resumed.");
                    await Until(() => !p1.enabled && PendingAsyncTargetCount() == 0,
                        "[Async] Overridden ClipB did not finish draining.");
                    await Until(() => (FindAnimationClipCache(meleeClipAPath)?.RefCount ?? 0) == 0 &&
                                      (FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0) == 0,
                        "[Async] Rapid in-flight override leaked ClipA or ClipB RefCount.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 0,
                        "[Async] Rapid in-flight override left m_ResMap entry.");

                    // 5b) Late-arrival OnLoaded skip when async load completes AFTER non-looping clip window expired
                    AssetCacheManager.Instance.ClearUnUsed();
                    int skippedBeforeLate = SkillClipPlayer.TotalSkippedCount;
                    framePump.enabled = false;
                    try
                    {
                        var lateCast = MakeCast(actor1);
                        Require(actor1.PlaySkillMotion(motionA, lateCast, out _) && p1.IsLoadingClip,
                            "[Async] Expected ClipA to stay in IsLoadingClip during simulated stall.");
                        double stallEnd = Time.realtimeSinceStartupAsDouble + bindingA.clipLength + 0.08d;
                        while (Time.realtimeSinceStartupAsDouble < stallEnd)
                            await Task.Yield();
                    }
                    finally
                    {
                        if (framePump) framePump.enabled = true;
                    }
                    await Until(() => !p1.IsLoadingClip && !p1.enabled && PendingAsyncTargetCount() == 0,
                        "[Async] Expired late-arriving ClipA did not skip and stop.");
                    Require(SkillClipPlayer.TotalSkippedCount > skippedBeforeLate,
                        "[Async] Expired late-arriving ClipA did not increment TotalSkippedCount.");
                    await Until(() => (FindAnimationClipCache(meleeClipAPath)?.RefCount ?? 0) == 0,
                        "[Async] Expired late-arriving ClipA leaked RefCount.");
                    Require(LoaderEntryCount(actor1.ResourceLoader) == 0,
                        "[Async] Expired late-arriving ClipA left m_ResMap entry.");

                    // 5c) Destroying actor while AnimationClip async load is still in flight
                    AssetCacheManager.Instance.ClearUnUsed();
                    var tempActor = CreateActor(battle, casterUid + "_TempDestroy", 6f, withAnimator: true);
                    await Until(() => tempActor.mData?.RuntimeId > 0, "[Async] tempActor did not register.");
                    framePump.enabled = false;
                    try
                    {
                        var destroyCast = MakeCast(tempActor);
                        Require(tempActor.PlaySkillMotion(motionA, destroyCast, out _),
                            "[Async] tempActor PlaySkillMotion failed.");
                        Destroy(tempActor.gameObject);
                    }
                    finally
                    {
                        if (framePump) framePump.enabled = true;
                    }
                    await Until(() => !tempActor && PendingAsyncTargetCount() == 0,
                        "[Async] Destroying actor mid-clip-load left pending async targets.");
                    await Until(() => (FindAnimationClipCache(meleeClipAPath)?.RefCount ?? 0) == 0,
                        "[Async] Destroying actor mid-clip-load leaked ClipA RefCount.");
                }

                Destroy(actor1.gameObject);
                Destroy(actor2.gameObject);
                await Task.Yield();
                RequireClipRefZero(meleeClipAPath, $"[{mode}] Final ClipA RefCount != 0");
                RequireClipRefZero(meleeClipBPath, $"[{mode}] Final ClipB RefCount != 0");
                Debug.Log($"ANIM_CLIP_REFCOUNT_SUITE PASS mode={mode} played={SkillClipPlayer.TotalPlayedCount} skipped={SkillClipPlayer.TotalSkippedCount} refCounts=0");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                SceneManager.SetActiveScene(main);
                if (battle.IsValid() && battle.isLoaded)
                    await AsyncSceneUnload(battle);
            }
        }

        private static EntityComponent CreateActor(Scene battle, string uid, float z, bool withAnimator = false)
        {
            var go = new GameObject(uid);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, battle);
            go.transform.position = Vector3.forward * z;
            if (withAnimator) go.AddComponent<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = uid;
            go.AddComponent<BoxCollider>().center = Vector3.up;
            go.AddComponent<DamageReciever>();
            go.SetActive(true);
            return actor;
        }

        private static int CountInstances(string name) => Resources.FindObjectsOfTypeAll<GameObject>()
            .Count(obj => obj.scene.IsValid() && obj.name == name);

        private static void RequireSingleLoader(GameObject owner)
        {
            Require(owner.GetComponents<BaseResLoaderAsyncMono>().Length == 1,
                $"Expected one local resource loader on {owner.name}");
        }

        private sealed class DummyCustomLoaderListener : MonoBehaviour, ICustomLoaderEvent
        {
            public MonoBehaviour CustomLoaderBehaviour => this;
            public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag) => false;
        }

        private sealed class TestAssetLoader : AssetLoader
        {
            public GameObject prefab;
            public int soundRequests;

            public override T LoadResource<T>(string path)
            {
                if (path == prefab.name) return prefab as T;
                if (typeof(T) == typeof(AudioClip)) soundRequests++;
                return base.LoadResource<T>(path);
            }

            public override T Load<T>(string path)
            {
                Require(path == "test/icon", "Unexpected custom asset key: " + path);
                return Texture2D.whiteTexture as T;
            }
        }

        private async Task CheckAssetLoader()
        {
            var settings = SGD_Settings.Instance;
            var original = settings.CustomLoader;
            var prototype = new GameObject("Configured MCC loader").AddComponent<TestAssetLoader>();
            prototype.prefab = new GameObject("Loader regression prefab");
            TestAssetLoader test = null;
            GameObject clone = null;
            try
            {
                settings.CustomLoader = null;
                bool missingConfigurationReported = false;
                try { _ = AssetLoader.instance; }
                catch (InvalidOperationException error) when (error.Message.Contains("Custom Loader"))
                { missingConfigurationReported = true; }
                Require(missingConfigurationReported, "A missing Custom Loader must be reported.");
                Require(legacyLoaderPrefab, "Missing stock MCC loader test fixture.");
                var legacy = legacyLoaderPrefab.GetComponent<AssetLoader>();
                settings.CustomLoader = legacy;
                Require(legacy && AssetLoader.instance == legacy && legacy.LoadResource<GameObject>("逻辑资源/Common/SoftKittyShared/HintManager"),
                    "Stock Demo must use the existing prefab without cloning its component.");
                Require(!FindObjectsOfType<AssetLoader>(true).Any(loader => loader.GetType() == typeof(AssetLoader)),
                    "MCC created a legacy loader scene object.");
                settings.CustomLoader = prototype;
                test = AssetLoader.instance as TestAssetLoader;
                Require(test && test != prototype, "MCC did not instantiate the configured loader.");
                new InstantiateAction { path = test.prefab.name }.Execute(default);
                clone = GameObject.Find(test.prefab.name + "(Clone)");
                Require(clone, "MCC instantiate action bypassed the registered loader.");
                RequireSingleLoader(clone);

                await CheckSoundAction(test);

                var buff = new OverTimeEffect { iconLoadMethod = LoadMethod.Custom, iconPath = "test/icon" };
                var field = new CustomField { loadMethod = LoadMethod.Custom, loadPath = "test/icon" };
                Require(buff.icon == Texture2D.whiteTexture && field.GetObject<Texture>() == buff.icon,
                    "MCC custom fields and Buff icons must use the registered loader.");
                field.loadMethod = LoadMethod.DirectReference;
                field.value = test.prefab;
                Require(field.GetObject<GameObject>() == test.prefab, "Direct asset references changed.");
            }
            finally
            {
                settings.CustomLoader = original;
                if (test) Destroy(test.gameObject);
                Destroy(clone);
                Destroy(prototype.prefab);
                Destroy(prototype.gameObject);
            }
            await Until(() => !test, "The test loader was not destroyed.");
            var restored = AssetLoader.instance;
            Require(restored.GetType() == (original ? original.GetType() : typeof(AssetLoader)), "MCC did not restore the configured loader.");
            const string soundMgrAddr = "Resources/逻辑资源/Common/SoftKittyShared/SoundManager.prefab";
            const string hintMgrAddr = "Resources/逻辑资源/Common/SoftKittyShared/HintManager.prefab";
            const string loaderPrefabAddr = "Resources/逻辑资源/Common/NsLibSkillAssetLoader.prefab";
            var probeSoundMgr = restored.LoadResource<GameObject>(soundMgrAddr);
            Require(probeSoundMgr && restored.LoadBuiltinResource<Font>("LegacyRuntime.ttf"), "Default resource loading failed.");
            var soundMgrCache = AssetCacheManager.Instance.FindOrgObjCache(probeSoundMgr);
            restored.ReleaseAsset(soundMgrAddr);
            int soundMgrBase = soundMgrCache.RefCount;

            Require(restored is NsLibSkillAssetLoader, "Player did not bind the NsLib loader.");
            var sharedLoaderPrefab = restored.LoadResource<GameObject>(loaderPrefabAddr);
            Require(sharedLoaderPrefab && sharedLoaderPrefab.GetComponent<NsLibSkillAssetLoader>() == original,
                "The configured NsLib loader must come from the shared logic prefab.");
            restored.ReleaseAsset(loaderPrefabAddr);
            Require(AssetLoader.instance == restored && FindObjectsOfType<NsLibSkillAssetLoader>(true).Length == 1,
                "Repeated lookups must reuse the single NsLib scene instance.");
            Debug.Log("SKILL_REGRESSION missingConfig=reported stockPrefab=reused legacyNodes=0 nsLibNodes=1");

            // Verify SoundManager & HintManager instantiate via ResourceMgr.InstantiateGameObj (ResInstDestroy) and release RefCount on Destroy
            var dummyClip = AudioClip.Create("MgrProbe", 64, 1, 8000, false);
            SoundManager.Play2D(dummyClip, 0f);
            var liveSoundMgr = FindObjectOfType<SoundManager>();
            Require(liveSoundMgr && liveSoundMgr.GetComponent<ResInstDestroy>() && soundMgrCache.RefCount == soundMgrBase + 1,
                "SoundManager must instantiate via ResourceMgr.InstantiateGameObj with ResInstDestroy.");
            Destroy(liveSoundMgr.gameObject);
            Destroy(dummyClip);
            await Until(() => !liveSoundMgr, "SoundManager did not destroy.");
            Require(soundMgrCache.RefCount == soundMgrBase, "SoundManager ResInstDestroy must release its logic prefab reference on Destroy.");

            var probeHintMgr = restored.LoadResource<GameObject>(hintMgrAddr);
            var hintMgrCache = AssetCacheManager.Instance.FindOrgObjCache(probeHintMgr);
            restored.ReleaseAsset(hintMgrAddr);
            int hintMgrBase = hintMgrCache.RefCount;
            var canvasGo = new GameObject("HintCanvas", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            var hintHost = new GameObject("HintItem", typeof(RectTransform), typeof(HintText));
            hintHost.transform.SetParent(canvasGo.transform, false);
            HintManager.ShowHint("测试提示", hintHost.GetComponent<HintText>());
            var liveHintMgr = FindObjectOfType<HintManager>();
            Require(liveHintMgr && liveHintMgr.GetComponent<ResInstDestroy>() && hintMgrCache.RefCount == hintMgrBase + 1,
                "HintManager must instantiate via ResourceMgr.InstantiateGameObj with ResInstDestroy.");
            Destroy(canvasGo);
            await Until(() => !liveHintMgr, "HintManager did not destroy.");
            Require(hintMgrCache.RefCount == hintMgrBase, "HintManager ResInstDestroy must release its logic prefab reference on Destroy.");

            string key = skillAddress.Substring("Assets/".Length);
            string oldKey = System.IO.Path.ChangeExtension(key.Substring("Resources/".Length), null);
            Require(!restored.LoadResource<OriginalSkillGraph>(oldKey), "An extensionless key must not resolve by scanning.");
            Require(!restored.Load<OriginalSkillGraph>("Assets/GameContent/invalid.asset"), "Only top-level skill Resources addresses are valid.");
            var external = ResourceMgr.Instance.Load<OriginalSkillGraph>(skillAddress, ResourceCacheType.rctRefAdd);
            Require(external == skill, "NsLib could not resolve the skill address.");
            var cache = AssetCacheManager.Instance.FindOrgObjCache(external);
            int before = cache.RefCount;
            Require(restored.LoadResource<OriginalSkillGraph>(key) == skill && restored.Load<OriginalSkillGraph>(skillAddress) == skill &&
                cache.RefCount == before + 2, "Two logic acquisitions must reach NsLib even through address aliases.");
            restored.ReleaseAsset(key);
            AssetCacheManager.Instance.ClearUnUsed();
            Require(skill && cache.RefCount == before + 1, "One caller released another caller's skill.");
            restored.ReleaseAsset(skillAddress);
            Require(cache.RefCount == before, "The two callers must return exactly their two references.");

            // Verify legacy sync presentation getters are blocked under NsLibSkillAssetLoader, and OteUi + Trace + HoverEffect use BaseResLoaderAsyncMono
            var realBuff = new OverTimeEffect { uid = "probe_buff", iconLoadMethod = LoadMethod.Custom, iconPath = iconAddress };
            var legacyVisualField = new CustomField { loadMethod = LoadMethod.Custom, loadPath = iconAddress };
            bool prevLogFlag = Debug.unityLogger.logEnabled;
            Debug.unityLogger.logEnabled = false;
            Texture legacyIconResult;
            Texture legacyFieldResult;
            UnityEngine.Object untypedFieldResult;
            try
            {
                legacyIconResult = realBuff.icon;
                legacyFieldResult = legacyVisualField.GetObject<Texture>();
                untypedFieldResult = legacyVisualField.GetObject<UnityEngine.Object>();
            }
            finally
            {
                Debug.unityLogger.logEnabled = prevLogFlag;
            }
            Require(legacyIconResult == null && legacyFieldResult == null && untypedFieldResult == null,
                "Legacy sync presentation getters (including untyped CustomField.GetObject<Object>) must be blocked when NsLibSkillAssetLoader is active.");

            SkillResourceAddresses.TryGetFileName(iconAddress, out string resolvedIconAddr);
            var probeIcon = ResourceMgr.Instance.LoadTexture(resolvedIconAddr, ResourceCacheType.rctRefAdd);
            Require(probeIcon, "NsLib could not resolve Buff icon texture: " + resolvedIconAddr);
            var iconCache = AssetCacheManager.Instance.FindOrgObjCache(probeIcon);
            ResourceMgr.Instance.DestroyObject(probeIcon);
            int iconBase = iconCache.RefCount;

            var oteGoA = new GameObject("OteA", typeof(RectTransform), typeof(UnityEngine.UI.RawImage), typeof(SoftKitty.MasterCombatCore.Demo.OteUi));
            var oteGoB = new GameObject("OteB", typeof(RectTransform), typeof(UnityEngine.UI.RawImage), typeof(SoftKitty.MasterCombatCore.Demo.OteUi));
            var oteA = oteGoA.GetComponent<SoftKitty.MasterCombatCore.Demo.OteUi>();
            var oteB = oteGoB.GetComponent<SoftKitty.MasterCombatCore.Demo.OteUi>();
            oteA.icon = oteGoA.GetComponent<UnityEngine.UI.RawImage>();
            oteB.icon = oteGoB.GetComponent<UnityEngine.UI.RawImage>();
            try
            {
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                oteA.BindIcon(realBuff);
                oteB.BindIcon(realBuff);
                Require(oteA.icon.texture && oteB.icon.texture && iconCache.RefCount == iconBase + 2,
                    "Sync OteUi Buff icons must acquire independent references via BaseResLoaderAsyncMono.");
                oteA.ReleaseIcon();
                Require(iconCache.RefCount == iconBase + 1 && oteB.icon.texture, "Releasing OteUi A affected OteUi B.");
                oteB.ReleaseIcon();
                Require(iconCache.RefCount == iconBase, "Releasing OteUi B did not return Buff icon RefCount.");

                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                oteA.BindIcon(realBuff);
                await Until(() => oteA.icon.texture != null, "Async OteUi Buff icon did not finish loading.");
                Require(iconCache.RefCount == iconBase + 1, "Async OteUi Buff icon must hold 1 reference on BaseResLoaderAsyncMono.");
                oteA.ReleaseIcon();
                Require(iconCache.RefCount == iconBase, "Releasing Async OteUi did not return Buff icon RefCount.");

                // Re-bind after ReleaseIcon (verifies listener stays registered without ClearAllResources/RegListener) + bad path fail cleanup
                oteA.BindIcon(realBuff);
                await Until(() => oteA.icon.texture != null, "Second Async OteUi Buff icon reuse did not finish loading.");
                oteA.ReleaseIcon();
                Require(iconCache.RefCount == iconBase, "Second Async OteUi release did not return Buff icon RefCount.");

                var brokenBuff = new OverTimeEffect { uid = "broken_icon", iconLoadMethod = LoadMethod.Custom, iconPath = "Resources/逻辑资源/Common/missing_icon_404.png" };
                oteA.BindIcon(brokenBuff);
                await Task.Yield();
                await Task.Yield();
                Require(PendingAsyncTargetCount() == 0, "Failed LoadTextureAsync(RawImage) left dangling node in m_LoadingList.");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                Destroy(oteGoA);
                Destroy(oteGoB);
            }

            // Verify SkillPlayback.Signal Trace LineRenderer material uses BaseResLoaderAsyncMono in BOTH Sync and Async modes
            const string traceMatAddr = "Resources/表现资源/Common/MccSkillTrace.mat";
            var probeTraceMat = ResourceMgr.Instance.LoadMaterial(traceMatAddr, ResourceCacheType.rctRefAdd);
            Require(probeTraceMat, "Missing MccSkillTrace.mat.");
            var traceCache = AssetCacheManager.Instance.FindOrgObjCache(probeTraceMat);
            ResourceMgr.Instance.DestroyObject(probeTraceMat);
            int traceBase = traceCache.RefCount;
            var signalHostGo = new GameObject("SignalProbe", typeof(GraphInstance));
            var playback = SkillPlayback.On(signalHostGo.GetComponent<GraphInstance>());
            foreach (var traceMode in new[] { SkillPresentationLoadMode.Sync, SkillPresentationLoadMode.Async })
            {
                GameSkillPaths.SetPresentationLoadModeOverride(traceMode);
                playback.Signal(null, Vector3.zero, "护盾", 0.08f, Color.cyan);
                var traceLine = signalHostGo.GetComponentInChildren<LineRenderer>();
                await Until(() => traceLine && traceLine.sharedMaterial != null, $"[{traceMode}] SkillPlayback Trace LineRenderer did not load MccSkillTrace.mat.");
                Require(traceCache.RefCount == traceBase + 1, $"[{traceMode}] SkillPlayback Trace must hold 1 reference via BaseResLoaderAsyncMono.");
                await Until(() => !playback.Busy, $"[{traceMode}] Signal pulse did not complete.");
                await Task.Yield();
                Require(traceCache.RefCount == traceBase && PendingAsyncTargetCount() == 0,
                    $"[{traceMode}] SkillPlayback Trace did not release MccSkillTrace.mat reference after Destroy.");
            }
            GameSkillPaths.SetPresentationLoadModeOverride(null);
            Destroy(signalHostGo);

            // Verify HoverEffect button sound routes through SkillSoundPlayback (BaseResLoaderAsyncMono)
            var hoverGo = new GameObject("HoverProbe", typeof(RectTransform), typeof(HoverEffect));
            var hover = hoverGo.GetComponent<HoverEffect>();
            hover._soundDown = soundAddress;
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
            try
            {
                SkillSoundPlayback.ResetDiagnostics();
                hover.OnPointerDown(null);
                Require(SkillSoundPlayback.TotalPlayedCount == 1, "HoverEffect did not play via SkillSoundPlayback.");
                var soundPoolGo = GameObject.Find("技能音效池");
                if (soundPoolGo) Destroy(soundPoolGo);
                await Until(() => !soundPoolGo, "HoverEffect sound pool did not destroy.");
                var hoverSoundCache = FindAudioCache(soundAddress);
                Require(hoverSoundCache == null || hoverSoundCache.RefCount == 0, "HoverEffect sound leaked AudioClip RefCount.");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                Destroy(hoverGo);
            }

            var logicCustomField = new CustomField { loadMethod = LoadMethod.Custom, loadPath = skillAddress };
            var logicCustomFieldCopy = logicCustomField.Copy();
            Require(logicCustomField.GetObject<OriginalSkillGraph>() == skill &&
                logicCustomField.GetObject<OriginalSkillGraph>() == skill &&
                logicCustomFieldCopy.GetObject<UnityEngine.Object>() == skill &&
                cache.RefCount == before + 1,
                "Repeated CustomField.GetObject calls (and copies) on a logic asset must share a single deduplicated NsLib reference.");

            Require(restored.Load<OriginalSkillGraph>(skillAddress) == skill, "NsLib failed to reacquire the skill.");
            Require(cache.RefCount == before + 2, "Explicit Load + shared CustomField should hold two references.");
            restored.ReleaseAllLoadedAsset();
            Require(cache.RefCount == before + 1, "Bulk release must return shared CustomField reference while preserving caller-owned skill.");
            restored.ReleaseAsset(skillAddress);
            Require(cache.RefCount == before, "Caller release affected the external reference.");
            Require(!ResourceMgr.Instance.DestroyObjectFromPath("missing/never-loaded.asset"), "Releasing a missing address succeeded.");
            ResourceMgr.Instance.DestroyObject(external);
            Debug.Log("SKILL_REGRESSION loader=NsLib resourceFilenameAndProjectPath=ok independentLogicOwners=ok release=ok buffIcon=ok managers=ok traceMat=ok hoverSound=ok legacyBlocked=ok");
            var args = Environment.GetCommandLineArgs();
            int probe = Array.IndexOf(args, "-regressionBundleText");
            if (probe >= 0) CheckPublishedText(restored, args[probe + 1]);
            int material = Array.IndexOf(args, "-regressionBundleMaterial");
            if (material >= 0) await CheckPublishedMaterial(restored, args[material + 1]);
        }

        private static AssetCache FindAudioCache(string projectPath)
        {
            const string prefix = "Assets/Resources/";
            string key = System.IO.Path.ChangeExtension(projectPath.Substring(prefix.Length), null);
            var clip = Resources.Load<AudioClip>(key);
            return clip ? AssetCacheManager.Instance.FindOrgObjCache(clip) : null;
        }

        private async Task CheckSoundAction(TestAssetLoader logicLoader)
        {
            var scene = SceneManager.GetActiveScene();
            var caster = CreateActor(scene, casterUid, 0);
            var victim = CreateActor(scene, targetUid, 8);
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
            try
            {
                await Until(() => caster.mData?.RuntimeId > 0 && victim.mData?.RuntimeId > 0,
                    "Sound actors did not register.");
                SkillSoundPlayback.ResetDiagnostics();
                var state = new GraphRuntimeState { projectileContact = true };
                state.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                state.RootState.SetInvolvedEntity("Dealer", caster.mData);
                state.RootState.SetInvolvedEntity("Target", victim.mData);
                var sound = new PlaySoundAction
                {
                    ClassName = "PlaySound",
                    path = soundAddress,
                    is3d = true,
                    audioBinding = new SkillAudioBinding { path = soundAddress, clipLength = 1.5f }
                };
                sound.inputPort.AddRange(new[] { new PortSetting(), new PortSetting() });
                sound.inputPort[1].connectedNodes.Add(new EntityClass { Type = EntityType.Target });

                // 1) Trigger twice on victim and immediately destroy victim during cold async load; both must still play at victim's position.
                Vector3 victimPoint = victim.transform.position;
                sound.Execute(state);
                sound.Execute(state);
                Destroy(victim.gameObject);
                await Until(() => !victim && SkillSoundPlayback.TotalPlayedCount == 2,
                    "Async hit sounds did not play after victim exited during loading.");

                var activeNodes = FindObjectsOfType<SkillSoundPlayback>().Where(n => n.IsPlaying).ToArray();
                Require(!caster.GetComponent<AudioSource>() && activeNodes.Length == 2 &&
                    activeNodes.All(n => n.IsSpatial && Vector3.Distance(n.transform.position, victimPoint) < 0.01f &&
                        n.GetComponent<AudioSource>().spatialBlend == 1f),
                    "Pooled 3D sound nodes must play at the departed victim's position without attaching AudioSources to actors.");
                var hitCache = FindAudioCache(soundAddress);
                Require(hitCache != null && hitCache.RefCount == 2,
                    "Each playing pooled sound node must hold one NsLib AudioClip reference while playing.");

                // 2) Wait for natural playback end; ClearAudioClip must return all references to 0 without unloading the scene.
                await Until(() => FindObjectsOfType<SkillSoundPlayback>().All(n => !n.IsPlaying),
                    "Pooled sound nodes did not finish playing.");
                Require(hitCache.RefCount == 0,
                    $"Expected RefCount 0 after sound finished playing via ClearAudioClip, saw {hitCache.RefCount}.");
                int pooledCount = FindObjectsOfType<SkillSoundPlayback>(true).Length;
                Require(pooledCount == 2, $"Expected 2 pooled nodes ready for reuse, saw {pooledCount}.");

                // 3) Cold async load exceeding stored clipLength must skip Play() and return RefCount to 0 immediately.
                if (!string.IsNullOrEmpty(lateSoundAddress))
                {
                    var lateSound = new PlaySoundAction
                    {
                        ClassName = "PlaySound",
                        path = lateSoundAddress,
                        is3d = false,
                        audioBinding = new SkillAudioBinding { path = lateSoundAddress, clipLength = 0.00001f }
                    };
                    lateSound.Execute(state);
                    await Until(() => SkillSoundPlayback.TotalSkippedCount == 1,
                        "Cold async audio load exceeding clipLength did not skip playback.");
                    Require(SkillSoundPlayback.TotalPlayedCount == 2,
                        "Timed-out cold audio load must not invoke AudioSource.Play.");
                    var lateCache = FindAudioCache(lateSoundAddress);
                    Require(lateCache != null && lateCache.RefCount == 0,
                        "Timed-out audio load must return its NsLib reference immediately.");

                    // Warm retry within clipLength plays immediately and returns RefCount to 0 when done.
                    lateSound.audioBinding.clipLength = 1.5f;
                    lateSound.Execute(state);
                    await Until(() => SkillSoundPlayback.TotalPlayedCount == 3,
                        "Subsequent trigger within clipLength did not play.");
                    await Until(() => FindObjectsOfType<SkillSoundPlayback>().All(n => !n.IsPlaying),
                        "Warm retry sound did not finish.");
                    Require(lateCache.RefCount == 0, "Warm retry sound did not clear its reference after finishing.");
                }

                // 4) Sync mode verification on the same pooled BaseResLoaderAsyncMono
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                int beforeSync = SkillSoundPlayback.TotalPlayedCount;
                sound.Execute(state);
                Require(SkillSoundPlayback.TotalPlayedCount == beforeSync + 1 && hitCache.RefCount == 1,
                    "Sync mode sound must start playback immediately on BaseResLoaderAsyncMono and own 1 reference.");
                await Until(() => FindObjectsOfType<SkillSoundPlayback>().All(n => !n.IsPlaying),
                    "Sync mode sound did not finish.");
                Require(hitCache.RefCount == 0, "Sync mode sound did not ClearAudioClip to RefCount 0.");
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);

                // 5) Victim already absent before Execute falls back to caster; pooled nodes reuse without growing; 2D works.
                sound.Execute(state);
                await Until(() => SkillSoundPlayback.TotalPlayedCount == beforeSync + 2,
                    "Missing victim fallback sound did not play.");
                Require(FindObjectsOfType<SkillSoundPlayback>(true).Length == pooledCount,
                    "Pooled sound nodes were not reused.");
                sound.is3d = false;
                sound.Execute(state);
                await Until(() => FindObjectsOfType<SkillSoundPlayback>().Any(n => n.IsPlaying && !n.IsSpatial &&
                    n.GetComponent<AudioSource>().spatialBlend == 0f),
                    "2D playback must configure pooled node with flat spatialBlend.");
                await Until(() => FindObjectsOfType<SkillSoundPlayback>().All(n => !n.IsPlaying),
                    "Fallback and 2D sounds did not finish.");
                Require(hitCache.RefCount == 0, "Final sounds did not return all references.");

                Destroy(caster.gameObject);
                await Until(() => !caster, "Sound caster did not leave.");
                int beforeNoOwner = SkillSoundPlayback.TotalPlayedCount;
                sound.Execute(state);
                await Task.Yield();
                Require(SkillSoundPlayback.TotalPlayedCount == beforeNoOwner && logicLoader.soundRequests == 0,
                    "Orphaned trigger played or playback touched the logic loader.");
                Debug.Log("SKILL_REGRESSION hitSound syncAndAsyncPool=ok victimExitPlayed=2 clearOnFinish=0 lateSkipped=1 reuse=ok fallback=caster 2d=ok logicLoads=0");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                if (victim) Destroy(victim.gameObject);
                if (caster) Destroy(caster.gameObject);
            }
        }

        private static void CheckPublishedText(AssetLoader loader, string projectPath)
        {
            string key = projectPath.Substring("Assets/".Length);
            string bundle = ResourceMgr.Instance.GetAssetBundleFileName(key);
            Require(!string.IsNullOrEmpty(bundle), "Regression text is missing from the deployed AB index.");
            var info = ((NsLib.ResMgr.AssetLoader)ResourceMgr.Instance.AssetLoader).FindAssetInfo(key.ToLowerInvariant());
            Require(info != null && info.Cache == null, "Text fixture must start with a cold bundle.");
            Require(!ResourceMgr.Instance.Load<AudioClip>(key, ResourceCacheType.rctRefAdd) &&
                info.Cache != null && info.Cache.RefCount == 0, "A cold type mismatch must leave no caller reference.");
            var text = loader.Load<TextAsset>(projectPath);
            Require(text && text.bytes.Length > 0, "Cannot read text from published bundle.");
            string legacy = bundle + "#" + System.IO.Path.ChangeExtension(key, null);
            Require(!loader.Load<TextAsset>(legacy), "Bundle#object must not be guessed by the skill loader.");
            Require(loader.Load<UnityEngine.Object>(projectPath) == text, "Untyped lookup must return the text asset.");
            Require(info.Cache.RefCount == 0, "Reading a TextAsset must not create a caller reference.");
            int perAsset = BundleFileCount(info);
            loader.PreloadBundle(bundle);
            loader.ReleaseAsset(key);
            Require(info.Cache.RefCount == perAsset && loader.Load<TextAsset>(projectPath) == text &&
                info.Cache.RefCount == perAsset, "Reading or releasing text must preserve the preload references.");
            loader.ReleaseAllBundles(false);
            Require(info.Cache.RefCount == 0, "Text fixture preload was not released.");
            Debug.Log($"SKILL_REGRESSION publishedAB=ok textRead=0 preloadedAssets={perAsset} released=0");
        }

        private static int BundleFileCount(AssetInfo info)
        {
            int count = 0;
            var files = info.GetSubFilesIter();
            while (files.MoveNext()) count++;
            return count;
        }

        private static async Task CheckPublishedMaterial(AssetLoader loader, string projectPath)
        {
            string key = projectPath.Substring("Assets/".Length);
            string bundle = ResourceMgr.Instance.GetAssetBundleFileName(key);
            Require(!string.IsNullOrEmpty(bundle), "Missing material bundle.");
            var info = ((NsLib.ResMgr.AssetLoader)ResourceMgr.Instance.AssetLoader).FindAssetInfo(key.ToLowerInvariant());
            int perAsset = BundleFileCount(info);
            loader.PreloadBundle(bundle);
            loader.PreloadBundle(bundle);
            var records = ((NsLibSkillAssetLoader)loader).PreloadedAssets;
            Require(records.Count == perAsset && records.All(entry => entry.BundlePath == info.FileName &&
                entry.Asset && info.GetOrgAsset(entry.Address) == entry.Asset),
                "Preload records must identify each held bundle asset and its address exactly once.");
            var warmed = info.GetOrgAsset(key.ToLowerInvariant()) as Material;
            await Task.Yield();
            AssetCacheManager.Instance.ClearUnUsed();
            Require(warmed && info.GetOrgAsset(key.ToLowerInvariant()) == warmed && info.Cache.RefCount == perAsset,
                "Each asset must stay held once across repeated preload, a frame and unused-cache cleanup.");
            var material = ResourceMgr.Instance.Load<Material>(key, ResourceCacheType.rctRefAdd);
            Require(material == warmed, "The first material owner must receive the warmed asset.");
            var cache = AssetCacheManager.Instance.FindOrgObjCache(material);
            int held = cache.RefCount;
            Require(held == perAsset + 1 && !ResourceMgr.Instance.Load<AudioClip>(key, ResourceCacheType.rctRefAdd) &&
                cache.RefCount == held, "Wrong type affected the external material reference.");
            Require(loader.Load<Material>(projectPath) == material && loader.Load<Material>(projectPath) == material &&
                cache.RefCount == held + 2, "Expected two independent NsLib references.");
            loader.ReleaseAsset(projectPath.ToUpperInvariant());
            Require(cache.RefCount == held + 1, "First release consumed both references.");
            loader.ReleaseAsset(projectPath);
            Require(cache.RefCount == held && records.Count == perAsset,
                "Ordinary release affected an external reference or the preload records.");
            loader.ReleaseAllBundles(true);
            loader.ReleaseAllBundles(true);
            Require(material && cache.RefCount == 1 && records.Count == 0,
                "Bundle release must clear its records and preserve the external material reference.");
            ResourceMgr.Instance.DestroyObject(material);
            Require(cache.RefCount == 0, "Final material release did not clear the reference.");
            AssetCacheManager.Instance.ClearUnUsed();
            var a = new GameObject("Material owner A").AddComponent<MeshRenderer>();
            var b = new GameObject("Material owner B").AddComponent<MeshRenderer>();
            try
            {
                a.sharedMaterial = loader.Load<Material>(projectPath);
                Require(a.sharedMaterial && info.Cache.RefCount == 1, "First acquisition must own one reference.");
                b.sharedMaterial = loader.Load<Material>(projectPath);
                var shared = b.sharedMaterial;
                Require(shared && a.sharedMaterial == shared && info.Cache.RefCount == 2, "Cold A/B acquisition must count twice.");
                loader.ReleaseAsset(projectPath);
                a.sharedMaterial = null;
                AssetCacheManager.Instance.ClearUnUsed();
                Require(shared && b.sharedMaterial == shared && info.Cache.RefCount == 1, "B lost its material after A released.");
                b.sharedMaterial = null;
                loader.ReleaseAsset(projectPath);
                Require(info.Cache.RefCount == 0, "B did not return the final reference.");
                Require(info.GetOrgAsset(key.ToLowerInvariant()) == shared && shared,
                    "The default path release must leave the material cached until cleanup.");
                AssetCacheManager.Instance.ClearUnUsed();
                Require(!ResourceMgr.Instance.DestroyObjectFromPath(key), "Already unloaded material was released again.");
                Debug.Log("SKILL_REGRESSION sharedMaterial=0,1,2,1,0 BSurvivesCleanup=ok");
            }
            finally
            {
                Destroy(a.gameObject);
                Destroy(b.gameObject);
            }
            var manager = ResourceMgr.Instance;
            Require(manager.Load<Material>(key, ResourceCacheType.rctRefAdd), "Could not acquire the material for explicit unload.");
            Require(manager.DestroyObjectFromPath(key, isUnloadAsset: true) && !info.GetOrgAsset(key.ToLowerInvariant()),
                "The explicit path unload must remove the material from the loaded-object index.");
            Debug.Log("SKILL_REGRESSION destroyFromPath default=retainedUntilCleanup explicitUnload=removed");
            Debug.Log($"SKILL_REGRESSION publishedMaterial=ok repeatedPreload={perAsset} records={perAsset}->0 survivedCleanup=ok externalAfterRelease=1 final=0");
        }

        private async Task CheckHardeningSuite()
        {
            // 1) PreloadedAssets + SkillPreviewResources state machine
            Require(GameSkillPaths.Current != null,
                "Player failed to bind GameSkillPaths.Current from PlayerSettings.PreloadedAssets.");
            SkillPreviewResources.EnsureInitialized();
            Require(SkillPreviewResources.IsReady && !SkillPreviewResources.IsLoading,
                $"Expected SkillPreviewResources.IsReady after initialization, got {SkillPreviewResources.State}.");

            var main = SceneManager.GetActiveScene();
            var battle = SceneManager.CreateScene("HardeningSuite");
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
            try
            {
                // 2) SkillSoundPlayback: late arrival seek_time + AudioListener.pause non-leak + OnDestroy cleanup
                if (!string.IsNullOrEmpty(soundAddress) && SkillResourceAddresses.TryGetFileName(soundAddress, out string soundAddr))
                {
                    var probeClip = ResourceMgr.Instance.LoadAudioClip(soundAddr, ResourceCacheType.rctRefAdd);
                    Require(probeClip && probeClip.length > 0.06f, "Expected swordHit_1.wav length > 0.06s.");
                    float fullClipLen = probeClip.length;
                    ResourceMgr.Instance.DestroyObject(probeClip);

                    float targetOffset = Mathf.Clamp(fullClipLen * 0.4f, 0.03f, 0.25f);
                    SkillSoundPlayback.Play2D(battle, soundAddr, CombatClock.Now() - targetOffset, fullClipLen, 1f);
                    await Until(() => FindObjectsOfType<SkillSoundPlayback>().Any(n => n.gameObject.scene == battle && n.IsPlaying),
                        "Late-arriving async sound did not start seeking playback.");
                    var seekNode = FindObjectsOfType<SkillSoundPlayback>().First(n => n.gameObject.scene == battle && n.IsPlaying);
                    Require(seekNode.LastStartOffset >= targetOffset - 0.02f &&
                        seekNode.CurrentPlayDuration <= (fullClipLen - seekNode.LastStartOffset) + 0.03f,
                        $"Expected late sound seek >= {targetOffset - 0.02f:0.000}s, got offset={seekNode.LastStartOffset:0.000}s duration={seekNode.CurrentPlayDuration:0.000}s (clip={fullClipLen:0.000}s).");
                    await Until(() => SkillSoundPlayback.ActiveNodeCount(battle) == 0,
                        "Seeked late sound did not finish playing.");
                    var audioCache = FindAudioCache(soundAddress);
                    Require(audioCache == null || audioCache.RefCount == 0,
                        "Seeked late sound did not release AudioClip RefCount.");

                    // AudioListener.pause == true while combat advances (Time.deltaTime > 0) must still recycle nodes & release RefCount
                    bool prevPause = AudioListener.pause;
                    AudioListener.pause = true;
                    try
                    {
                        for (int i = 0; i < 6; i++)
                            SkillSoundPlayback.Play2D(battle, soundAddr, CombatClock.Now(), fullClipLen, 1f);
                        await Until(() => SkillSoundPlayback.ActiveNodeCount(battle) > 0,
                            "Paused-listener burst sounds did not enter Playing state.");
                        await Until(() => SkillSoundPlayback.ActiveNodeCount(battle) == 0 && PendingAsyncTargetCount() == 0,
                            "SkillSoundPlayback accumulated indefinitely while AudioListener.pause == true during active combat frames.");
                        Require(audioCache == null || audioCache.RefCount == 0,
                            "Paused-listener burst sounds leaked AudioClip RefCount.");
                    }
                    finally
                    {
                        AudioListener.pause = prevPause;
                    }

                    // OnDestroy while actively playing must release AudioClip RefCount and leave 0 pending async entries
                    SkillSoundPlayback.Play2D(battle, soundAddr, CombatClock.Now(), fullClipLen, 1f);
                    await Until(() => SkillSoundPlayback.ActiveNodeCount(battle) > 0,
                        "Sound did not start before OnDestroy check.");
                    var poolRoot = battle.GetRootGameObjects().FirstOrDefault(go => go.name == "技能音效池");
                    Require(poolRoot, "Missing scene sound pool root.");
                    Destroy(poolRoot);
                    await Until(() => !poolRoot && PendingAsyncTargetCount() == 0,
                        "Destroying active sound pool left pending async targets.");
                    await Task.Yield();
                    Require(audioCache == null || audioCache.RefCount == 0,
                        $"Destroying active sound pool leaked AudioClip RefCount ({audioCache?.RefCount ?? -1}).");
                }

                // 3) EntityComponent: async model load pending motion & pending flash catch-up + interrupt + timeout
                if (!string.IsNullOrEmpty(modelRigPath) && !string.IsNullOrEmpty(meleeClipBPath))
                {
                    var actor = CreateActor(battle, casterUid, 0, withAnimator: false);
                    await Until(() => actor.mData?.RuntimeId > 0, "Hardening actor did not register.");
                    var rigBinding = new SkillPrefabBinding { path = modelRigPath, guid = modelRigGuid };
                    string rigCloneName = System.IO.Path.GetFileNameWithoutExtension(modelRigPath) + "(Clone)";
                    var dualAsyncClipBinding = new SkillAnimationClipBinding
                    {
                        path = meleeClipBPath,
                        guid = meleeClipBGuid,
                        clipLength = meleeClipBLength > 0f ? meleeClipBLength : 0.8f,
                        isLooping = false,
                        frameRate = 60f
                    };

                    // 3a) Motion + Flash triggered while IsModelLoading == true must catch up automatically on spawn (dual async: model + clip)
                    AssetCacheManager.Instance.ClearUnUsed();
                    actor.LoadModelPrefab(rigBinding, "CatchupHeroModel");
                    Require(actor.IsModelLoading && !actor.SkillAnimator,
                        "Expected actor model to be in async loading state with no Animator yet.");

                    var baseCast = new GraphRuntimeState();
                    baseCast.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                    baseCast.RootState.DynamicVariableDic = new Dictionary<string, float>();
                    var castState = baseCast.ForCast(actor.mData);
                    var motionBinding = new SkillMotion { source = SkillMotion.Source.AnimationClip, clipBinding = dualAsyncClipBinding };
                    bool accepted = actor.PlaySkillMotion(motionBinding, castState, out string motionErr, "HardeningMotion");
                    Require(accepted && motionErr == null && actor.HasPendingMotion,
                        $"PlaySkillMotion during IsModelLoading failed: err={motionErr}");

                    var flash = actor.gameObject.AddComponent<UnitFlash>();
                    flash.Play(actor, 0.4f);
                    Require(flash.enabled && flash.ActiveSlotCount == 0,
                        "UnitFlash before model spawn should stay pending with 0 active renderer slots.");

                    await Until(() => actor.ActiveModelInstance && !actor.IsModelLoading,
                        "CatchupHeroModel did not finish spawning.");
                    var clipPlayer = actor.SkillAnimator ? actor.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                    Require(!actor.HasPendingMotion && clipPlayer && clipPlayer.enabled,
                        "Pending SkillMotion did not automatically replay on model spawn.");
                    await Until(() => !clipPlayer.IsLoadingClip && clipPlayer.enabled,
                        "Dual-async pending SkillMotion did not enter Playing state after model spawned.");
                    if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    {
                        Require(flash.enabled && flash.ActiveSlotCount > 0,
                            "Pending UnitFlash did not automatically bind to newly spawned model renderers.");
                    }

                    await Until(() => !flash.enabled && !clipPlayer.enabled,
                        "Replayed motion or flash did not finish naturally.");
                    RequireClipRefZero(meleeClipBPath, "Dual-async pending SkillMotion leaked AnimationClip RefCount");
                    actor.ClearModelPrefab();
                    await Until(() => !actor.ActiveModelInstance && CountInstances(rigCloneName) == 0,
                        "ClearModelPrefab did not destroy CatchupHeroModel.");
                    RequireRefZero(modelRigPath, "CatchupHeroModel leaked RefCount after ClearModelPrefab");

                    // 3a-bis) ClearModelPrefab called MID-PLAYBACK must immediately release both Model and AnimationClip RefCount
                    actor.LoadModelPrefab(rigBinding, "MidPlayClearHeroModel");
                    await Until(() => actor.ActiveModelInstance && !actor.IsModelLoading,
                        "MidPlayClearHeroModel did not finish spawning.");
                    var midPlayCast = baseCast.ForCast(actor.mData);
                    Require(actor.PlaySkillMotion(motionBinding, midPlayCast, out _),
                        "PlaySkillMotion on MidPlayClearHeroModel failed.");
                    var midClipPlayer = actor.SkillAnimator ? actor.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                    Require(midClipPlayer != null, "Missing SkillClipPlayer on MidPlayClearHeroModel.");
                    await Until(() => !midClipPlayer.IsLoadingClip && midClipPlayer.enabled,
                        "MidPlayClearHeroModel clip did not enter Playing state.");
                    Require((FindAnimationClipCache(meleeClipBPath)?.RefCount ?? 0) == 1,
                        "Expected active AnimationClip RefCount == 1 before mid-play ClearModelPrefab.");
                    actor.ClearModelPrefab();
                    RequireClipRefZero(meleeClipBPath, "Mid-play ClearModelPrefab did not immediately release AnimationClip RefCount");
                    await Until(() => !actor.ActiveModelInstance && CountInstances(rigCloneName) == 0,
                        "Mid-play ClearModelPrefab did not destroy model instance.");
                    RequireRefZero(modelRigPath, "Mid-play ClearModelPrefab leaked Model RefCount");

                    // 3b) InterruptCast during IsModelLoading must cancel pending motion before spawn
                    AssetCacheManager.Instance.ClearUnUsed();
                    actor.LoadModelPrefab(rigBinding, "InterruptedHeroModel");
                    Require(actor.IsModelLoading && !actor.SkillAnimator,
                        "Expected cold InterruptedHeroModel load after ClearUnUsed.");
                    var interruptedCast = baseCast.ForCast(actor.mData);
                    Require(actor.PlaySkillMotion(motionBinding, interruptedCast, out _) && actor.HasPendingMotion,
                        "Failed to queue pending motion before interrupt.");
                    actor.InterruptCast();
                    Require(!actor.HasPendingMotion, "InterruptCast did not clear pending motion.");
                    await Until(() => actor.ActiveModelInstance && !actor.IsModelLoading,
                        "InterruptedHeroModel did not finish spawning.");
                    var interruptedPlayer = actor.SkillAnimator ? actor.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                    Require(!interruptedPlayer || !interruptedPlayer.enabled,
                        "Interrupted pending motion still played after model spawned.");
                    actor.ClearModelPrefab();
                    await Until(() => !actor.ActiveModelInstance && CountInstances(rigCloneName) == 0,
                        "ClearModelPrefab did not destroy InterruptedHeroModel.");
                    RequireRefZero(modelRigPath, "InterruptedHeroModel leaked RefCount");

                    // 3c) Configurable LoadModelPrefab timeout prevents infinite hang if model loading stalls, and late completion still cleans up RefCount
                    AssetCacheManager.Instance.ClearUnUsed();
                    var framePump = Resources.FindObjectsOfTypeAll<ResourceManagerFramePump>().FirstOrDefault();
                    Require(framePump, "Missing ResourceManagerFramePump singleton.");
                    framePump.enabled = false;
                    try
                    {
                        actor.LoadModelPrefab(rigBinding, "TimedOutHeroModel", loadingTimeoutSeconds: 0.0001f);
                        Require(actor.IsModelLoading, "Expected TimedOutHeroModel to enter IsModelLoading while pump is paused.");
                        await Until(() => !actor.IsModelLoading && PendingAsyncTargetCount() == 0,
                            "LoadModelPrefab with short timeout remained stuck in IsModelLoading.");
                        Require(!actor.ActiveModelInstance && CountInstances(rigCloneName) == 0,
                            "Timed-out LoadModelPrefab should cancel before spawning an instance.");
                    }
                    finally
                    {
                        if (framePump) framePump.enabled = true;
                    }
                    await Until(() => (FindPrefabCache(modelRigPath)?.RefCount ?? 0) == 0,
                        "Timed-out LoadModelPrefab did not return RefCount to 0 after background load drained.");
                    Require(!actor.ActiveModelInstance && CountInstances(rigCloneName) == 0 && LoaderEntryCount(actor.ResourceLoader) == 0,
                        "Timed-out LoadModelPrefab retained instance or ResourceLoader entry after background load drained.");
                    RequireRefZero(modelRigPath, "Timed-out LoadModelPrefab leaked RefCount");

                    Destroy(actor.gameObject);
                }

                // 4) Isolated NsLib.ResMgr.AssetLoader.LoadObjectAsync<GameObject> failure callback & return-value contract
                {
                    var tempLoader = new NsLib.ResMgr.AssetLoader();
                    var mapField = typeof(NsLib.ResMgr.AssetLoader).GetField("mAssetFileNameMap", BindingFlags.Instance | BindingFlags.NonPublic);
                    Require(mapField != null, "Missing mAssetFileNameMap on NsLib.ResMgr.AssetLoader.");
                    var map = (Dictionary<string, AssetInfo>)mapField.GetValue(tempLoader);

                    // 4a) Empty bundle filename fails synchronously -> must return false without firing spurious callback
                    const string syncFailKey = "__sync_fail_probe__.prefab";
                    map[syncFailKey] = new AssetInfo("");
                    bool spuriousCallback = false;
                    bool syncStarted = tempLoader.LoadObjectAsync<GameObject>(syncFailKey, ResourceCacheType.rctRefAdd, 0,
                        (_, _, _) => spuriousCallback = true);
                    Require(!syncStarted && !spuriousCallback,
                        "Synchronous LoadObjectAsync failure returned true or invoked spurious callback.");

                    // 4b) Non-existent AB file fails asynchronously on TaskList tick -> must invoke onProcess(1f, true, null)
                    const string asyncFailKey = "__async_fail_probe__.prefab";
                    map[asyncFailKey] = new AssetInfo("__nonexistent_regression_bundle_404__.ab");
                    bool asyncDone = false;
                    GameObject asyncResult = new GameObject("Sentinel");
                    try
                    {
                        bool queued = tempLoader.LoadObjectAsync<GameObject>(asyncFailKey, ResourceCacheType.rctRefAdd, 0,
                            (_, isDone, obj) =>
                            {
                                if (isDone)
                                {
                                    asyncDone = true;
                                    asyncResult = obj;
                                }
                            });
                        Require(queued, "Expected async bundle failure probe to queue TaskList.");
                        await Until(() => asyncDone,
                            "AssetLoader.LoadObjectAsync did not invoke onProcess(isDone: true, null) when bundle async load failed.");
                        Require(asyncResult == null, "Expected null object on failed bundle async load.");
                    }
                    finally
                    {
                        if (asyncResult) Destroy(asyncResult);
                    }
                }

                // 5) Slot/Effect/Sound fast recovery on mid-flight _OnLoadFail (<1s vs 30s) + compound ParticleSystem catch-up + CustomField pre-block
                {
                    var failActor = CreateActor(battle, casterUid, 0, withAnimator: false);
                    bool modelFailedCallback = false;
                    var missingModelBinding = new SkillPrefabBinding { path = "Assets/Resources/__missing_async_model_404__.prefab" };
                    try
                    {
                        double failStart = Time.realtimeSinceStartupAsDouble;
                        failActor.LoadModelPrefab(missingModelBinding, "MissingHeroModel", onFailed: () => modelFailedCallback = true);
                        SkillWorldEffectPlayback.Spawn(battle, "Assets/Resources/__missing_async_world_vfx_404__.prefab",
                            Vector3.zero, Quaternion.identity, Vector3.one, 1f, CombatClock.Now());
                        SkillSoundPlayback.Play2D(battle, "Assets/Resources/__missing_async_sfx_404__.wav",
                            CombatClock.Now(), 1f, 1f);

                        await Until(() =>
                            !failActor.IsModelLoading &&
                            modelFailedCallback &&
                            SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                            SkillSoundPlayback.ActiveNodeCount(battle) == 0,
                            "Slots or pools stayed stuck in Loading after mid-flight _OnLoadFail.");
                        double failElapsed = Time.realtimeSinceStartupAsDouble - failStart;
                        Require(failElapsed < 2.0,
                            $"Expected fast _OnLoadFail slot recovery (<2s), took {failElapsed:0.00}s.");
                    }
                    finally
                    {
                        if (failActor) Destroy(failActor.gameObject);
                    }

                    // Compound ParticleSystem catch-up: finished short child & playOnAwake=false child must NOT restart
                    var compoundRoot = new GameObject("CompoundCatchUpProbe");
                    SceneManager.MoveGameObjectToScene(compoundRoot, battle);
                    try
                    {
                        var emitterGo = new GameObject("ActiveEmitterRoot");
                        emitterGo.transform.SetParent(compoundRoot.transform, false);
                        var rootPs = emitterGo.AddComponent<ParticleSystem>();
                        rootPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        var rootMain = rootPs.main;
                        rootMain.duration = 1.0f;
                        rootMain.loop = false;
                        rootMain.startLifetime = 0.5f;
                        rootMain.playOnAwake = true;

                        var shortGo = new GameObject("ShortBurstChild");
                        shortGo.transform.SetParent(emitterGo.transform, false);
                        var shortPs = shortGo.AddComponent<ParticleSystem>();
                        shortPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        var shortMain = shortPs.main;
                        shortMain.loop = false;
                        shortMain.startDelay = 0f;
                        shortMain.duration = 0.05f;
                        shortMain.startLifetime = 0.04f;
                        shortMain.playOnAwake = true;
                        var shortEmission = shortPs.emission;
                        shortEmission.rateOverTime = 0f;
                        shortEmission.SetBursts(new[] { new ParticleSystem.Burst(0f, 5) });

                        var offGo = new GameObject("DisabledAwakeChild");
                        offGo.transform.SetParent(compoundRoot.transform, false);
                        var offPs = offGo.AddComponent<ParticleSystem>();
                        offPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        var offMain = offPs.main;
                        offMain.playOnAwake = false;
                        offMain.loop = true;

                        rootPs.Play(false);
                        shortPs.Play(false);
                        SkillEffectCatchUp.Advance(compoundRoot, 0.30d);
                        Require(rootPs.isPlaying, "Expected active root ParticleSystem to resume playing after catch-up.");
                        Require(!shortPs.isPlaying && shortPs.particleCount == 0,
                            $"Finished short child ParticleSystem restarted during catch-up (isPlaying={shortPs.isPlaying}, count={shortPs.particleCount}).");
                        Require(!offPs.isPlaying && offPs.particleCount == 0,
                            "playOnAwake=false child ParticleSystem was unexpectedly started during catch-up.");
                    }
                    finally
                    {
                        if (compoundRoot) Destroy(compoundRoot);
                    }

                    if (SGD_Settings.Instance && SGD_Settings.Instance.CustomLoader is NsLibSkillAssetLoader skillLoader)
                    {
                        var blocked = skillLoader.LoadSharedForCustomField<UnityEngine.Object>(
                            "Assets/Resources/表现资源/__should_not_sync_load__.prefab", out bool blockedPresentation);
                        Require(blocked == null && blockedPresentation,
                            "LoadSharedForCustomField<Object> did not pre-block presentation extension before sync load.");
                    }
                }

                Debug.Log("SKILL_REGRESSION hardening preloaded=ok previewState=Ready lateSoundSeek=ok pauseDrain=ok soundOnDestroy=ok modelMotionFlashCatchUp=ok modelInterrupt=ok modelTimeout=ok assetLoaderAsyncFail=ok fastLoadFailRecovery=ok compoundCatchUp=ok");
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                SceneManager.SetActiveScene(main);
                if (battle.IsValid())
                    await AsyncSceneUnload(battle);
            }
        }

        private static async Task AsyncSceneUnload(Scene scene)
        {
            var op = SceneManager.UnloadSceneAsync(scene);
            if (op == null) return;
            while (!op.isDone) await Task.Yield();
        }

        private static async Task CheckTemporaryAttributes()
        {
            var unit = new Entity();
            const int defence = 1, speed = 2;
            for (int i = 0; i < 1000; i++)
                unit.AddTempAttributes(defence, -1, .1f, BasicMathFunction.Add, "strike" + i);
            unit.AddTempAttributes(speed, -4, .1f, BasicMathFunction.Add, "short slow");
            unit.AddTempAttributes(speed, 3, 30, BasicMathFunction.Add, "bonus");
            unit.AddTempAttributes(speed, 5, .1f, BasicMathFunction.Add, "bonus");
            unit.AddTempAttributes(speed, 2, 30, BasicMathFunction.Multiply, "stance");
            float afterExpiry = Time.time + .2f;
            await Until(() => Time.time >= afterExpiry, "Temporary attributes did not expire");
            unit.UpdateOverTimeEffect(1);

            var field = typeof(Entity).GetField("TempAttributes", BindingFlags.NonPublic | BindingFlags.Instance);
            var stored = (Dictionary<int, Dictionary<string, TempAttribute>>)field.GetValue(unit);
            Require(!stored.ContainsKey(defence) && stored[speed].Count == 2, "Tick retained expired sources or removed live ones");
            Require(unit.GetTempAttributesMerge(10, speed) == 30, "Refresh shortened the duration or changed modifier order");
            Require(unit.GetTempAttributesMerge(10, defence) == 10, "Expired modifiers affected the result");
            unit.AddTempAttributes(speed, -4, 30, BasicMathFunction.Add, "later slow");
            Require(unit.GetTempAttributesMerge(10, speed) == 26, "New modifier ran ahead of older sources after expiry");
            Debug.Log("SKILL_REGRESSION expiredSources=0 refreshedValue=30 afterNewModifier=26");
        }

        private static void CheckEmptyBuffTick()
        {
            var unit = new Entity();
            unit.UpdateOverTimeEffect(1);
            var recorder = Recorder.Get("GC.Alloc");
            recorder.FilterToCurrentThread();
            recorder.enabled = false;
            recorder.enabled = true;
            GC.KeepAlive(new byte[1024]);
            recorder.enabled = false;
            Require(recorder.sampleBlockCount > 0, "GC allocation recorder failed its positive control");
            recorder.enabled = true;
            for (int i = 0; i < 10000; i++) unit.UpdateOverTimeEffect(1);
            recorder.enabled = false;
            int allocations = recorder.sampleBlockCount;
            Require(allocations == 0, $"Empty Buff ticks allocated {allocations} times");
            Debug.Log("SKILL_REGRESSION emptyBuffTicks=10000 allocations=0");
        }

        private static async Task Until(Func<bool> ready, string failure)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 12;
            while (!ready())
            {
                Require(Time.realtimeSinceStartupAsDouble < deadline, failure);
                await Task.Yield();
            }
        }

        private static void Require(bool result, string message)
        {
            if (!result) throw new InvalidOperationException(message);
        }
    }
}
#endif
