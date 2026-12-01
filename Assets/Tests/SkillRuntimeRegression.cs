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

        private async Task CheckFlight(int round, bool exitDuringFlight, bool interrupt = false)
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
            await Task.Yield();
            int losses = 0;
            var victim = target.mData;
            Require(emitter.TryCastSkill(caster.mData, victim, (segment, struck, hp, shield) =>
            {
                if (struck == victim && hp > 0) losses++;
            }), "Skill did not start");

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
                    var impact = GameObject.Find(projectile.settings.impact.name + "(Clone)");
                    Require(impact && impact.TryGetComponent<SkillEffectPlaybackTime>(out var hitTime)
                        && hitTime.StartedAt > launchTime, "Impact effect did not record its own later playback start");
                }
                float finish = Time.time + 3f;
                await Until(() => Time.time >= finish, "Timeline did not finish");
                Require(CountInstances(boltName) == 0 && CountInstances(trailName) == 0, "Visuals lingered after normal completion");
            }

            var unload = SceneManager.UnloadSceneAsync(battle);
            await Until(() => unload.isDone, "Battle scene did not unload");
            await Task.Yield();
            int bolts = CountInstances(boltName);
            int trails = CountInstances(trailName);
            Debug.Log($"SKILL_REGRESSION round={round} exitInFlight={exitDuringFlight} interrupted={interrupt} damageEvents={losses} bolts={bolts} trails={trails}");
            Require(bolts == 0 && trails == 0, "Projectile visuals survived battle unload");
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
            public AudioClip clip;
            public int soundRequests;

            public override T LoadResource<T>(string path)
            {
                if (path == prefab.name) return prefab as T;
                if (path != clip.name) return base.LoadResource<T>(path);
                soundRequests++;
                return clip as T;
            }

            public override T Load<T>(string path)
            {
                Require(path == "test/icon", "Unexpected custom asset key: " + path);
                return Texture2D.whiteTexture as T;
            }
        }

        private static async Task CheckAssetLoader()
        {
            var settings = SGD_Settings.Instance;
            var original = settings.CustomLoader;
            var prototype = new GameObject("Configured MCC loader").AddComponent<TestAssetLoader>();
            prototype.prefab = new GameObject("Loader regression prefab");
            prototype.clip = AudioClip.Create("Loader regression clip", 256, 1, 8000, false);
            TestAssetLoader test = null;
            GameObject clone = null;
            try
            {
                settings.CustomLoader = prototype;
                test = AssetLoader.instance as TestAssetLoader;
                Require(test && test != prototype, "MCC did not instantiate the configured loader.");
                new InstantiateAction { path = test.prefab.name }.Execute(default);
                clone = GameObject.Find(test.prefab.name + "(Clone)");
                Require(clone, "MCC instantiate action bypassed the registered loader.");
                RequireSingleLoader(clone);

                var sound = new PlaySoundAction { path = test.clip.name };
                sound.inputPort.AddRange(new[] { new PortSetting(), new PortSetting(), new PortSetting() });
                sound.inputPort[2].connectedNodes.Add(new NodeBase());
                sound.Execute(new GraphRuntimeState { Hash = 1, NodeStates = new NodeRuntimeState[1] });
                Require(test.soundRequests == 1, "MCC sound action bypassed the registered loader.");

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
                Destroy(prototype.clip);
                Destroy(prototype.gameObject);
            }
            await Until(() => !test, "The test loader was not destroyed.");
            var restored = AssetLoader.instance;
            Require(restored.GetType() == (original ? original.GetType() : typeof(AssetLoader)), "MCC did not restore the configured loader.");
            Require(restored.LoadResource<GameObject>("SoftKittyShared/SoundManager") &&
                restored.LoadBuiltinResource<Font>("LegacyRuntime.ttf"), "Default resource loading failed.");
            Debug.Log("SKILL_REGRESSION loader=MCC nativePrefab=ok nativeSound=ok buffIcon=ok");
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
