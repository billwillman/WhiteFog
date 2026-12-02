#if UNITY_EDITOR || WHITEFOG_SKILL_REGRESSION
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace WhiteFog.Tests
{
    public sealed class SkillRuntimeRegression : MonoBehaviour
    {
        public OriginalSkillGraph skill;
        public GameObject legacyLoaderPrefab;
        public string skillAddress;
        public string iconAddress;
        public string soundAddress;
        public string lateSoundAddress;
        public SkillProjectileSnap projectile;
        public string casterUid;
        public string targetUid;

        private async void Start()
        {
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                await CheckAssetLoader();
                for (int round = 1; round <= 5; round++)
                    await CheckFlight(round, exitDuringFlight: true);
                await CheckFlight(6, exitDuringFlight: false);
                await CheckFlight(7, exitDuringFlight: false, interrupt: true);
                await CheckFlight(8, exitDuringFlight: false, exitOnHit: true);
                if (projectile.settings.impact)
                    await CheckFlight(9, exitDuringFlight: false, removeVictimOnHit: true);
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
            var boltName = projectile.settings.prefab.name + "(Clone)";
            var trailName = projectile.settings.trail.name + "(Clone)";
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
            // Single-instance MCC entities can carry HP across scene changes; every test battle starts at full HP.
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
            RequireSingleLoader(GameObject.Find(boltName));
            RequireSingleLoader(GameObject.Find(trailName));
            var boltTime = GameObject.Find(boltName).GetComponent<SkillEffectPlaybackTime>();
            var trailTime = GameObject.Find(trailName).GetComponent<SkillEffectPlaybackTime>();
            Require(boltTime && trailTime && boltTime != trailTime && boltTime.ElapsedSeconds > 0
                && trailTime.ElapsedSeconds > 0, "Each in-flight visual needs its own playback start");
            double launchTime = boltTime.StartedAt;
            if (interrupt) caster.InterruptCast();
            if (!exitDuringFlight)
            {
                await Until(() => losses > 0, "Released projectile did not deal damage");
                if (projectile.settings.impact)
                {
                    var impactName = projectile.settings.impact.name + "(Clone)";
                    var impact = battle.GetRootGameObjects().FirstOrDefault(obj => obj.name == impactName);
                    Require(impact, "Expected a parentless impact at the root of the battle scene");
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
            Debug.Log($"SKILL_REGRESSION round={round} exitInFlight={exitDuringFlight} interrupted={interrupt} damageEvents={losses} bolts={bolts} trails={trails}");
            Require(bolts == 0 && trails == 0, "Projectile visuals survived battle unload");
            if (exitOnHit && projectile.settings.impact)
            {
                Require(CountInstances(projectile.settings.impact.name + "(Clone)") == 0, "Impact survived battle unload");
                Debug.Log("SKILL_REGRESSION exitAfterContact impact=0");
            }
        }

        private static EntityComponent CreateActor(Scene battle, string uid, float z)
        {
            var go = new GameObject(uid);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, battle);
            go.transform.position = Vector3.forward * z;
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
            Require(Resources.Load<GameObject>("逻辑资源/Common/SoftKittyShared/SoundManager") &&
                restored.LoadBuiltinResource<Font>("LegacyRuntime.ttf"), "Default resource loading failed.");
            Require(restored is NsLibSkillAssetLoader, "Player did not bind the NsLib loader.");
            var sharedLoaderPrefab = Resources.Load<GameObject>("逻辑资源/Common/NsLibSkillAssetLoader");
            Require(sharedLoaderPrefab && sharedLoaderPrefab.GetComponent<NsLibSkillAssetLoader>() == original,
                "The configured NsLib loader must come from the shared logic prefab.");
            Require(AssetLoader.instance == restored && FindObjectsOfType<NsLibSkillAssetLoader>(true).Length == 1,
                "Repeated lookups must reuse the single NsLib scene instance.");
            Debug.Log("SKILL_REGRESSION missingConfig=reported stockPrefab=reused legacyNodes=0 nsLibNodes=1");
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
            var realBuff = new OverTimeEffect { iconLoadMethod = LoadMethod.Custom, iconPath = iconAddress };
            Require(realBuff.icon, "Buff icon did not resolve at its Resources asset path.");
            Require(restored.Load<OriginalSkillGraph>(skillAddress) == skill, "NsLib failed to reacquire the skill.");
            restored.ReleaseAllLoadedAsset();
            Require(cache.RefCount == before + 1, "Bulk release consumed a caller-owned skill.");
            restored.ReleaseAsset(skillAddress);
            Require(cache.RefCount == before, "Caller release affected the external reference.");
            Require(!ResourceMgr.Instance.DestroyObjectFromPath("missing/never-loaded.asset"), "Releasing a missing address succeeded.");
            ResourceMgr.Instance.DestroyObject(external);
            Debug.Log("SKILL_REGRESSION loader=NsLib resourceFilenameAndProjectPath=ok independentLogicOwners=ok release=ok buffIcon=ok");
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

                // 4) Victim already absent before Execute falls back to caster; pooled nodes reuse without growing; 2D works.
                sound.Execute(state);
                await Until(() => SkillSoundPlayback.TotalPlayedCount == (string.IsNullOrEmpty(lateSoundAddress) ? 3 : 4),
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
                Debug.Log("SKILL_REGRESSION hitSound asyncPool=ok victimExitPlayed=2 clearOnFinish=0 lateSkipped=1 reuse=ok fallback=caster 2d=ok logicLoads=0");
            }
            finally
            {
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

            // Inspect storage before any attribute read can clean it as a side effect.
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
