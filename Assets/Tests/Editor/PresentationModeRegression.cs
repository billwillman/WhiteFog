using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WhiteFog.Tests
{
    // -batchmode -executeMethod WhiteFog.Tests.PresentationModeRegression.Run
    // Add -allHeroSkills to cover every active graph assigned to the preview hero.
    // Start in an empty scene. Only the reference runs load the hero model.
    public static class PresentationModeRegression
    {
        private const string Session = "WhiteFog.PresentationModeRegression";
        private const int Fps = 60;
        private const float Health = 5000f;

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Session, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            if (!Application.isBatchMode) return;
            EditorApplication.playModeStateChanged += change =>
            {
                if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Session, false)) return;
                SessionState.EraseBool(Session);
                Check();
            };
        }

        // Observe actual Resources calls including failed requests. Do not replace the NsLib loader.
        private sealed class Audit : ResourcesAPI
        {
            public readonly List<string> requests = new List<string>();
            private void Record(string path, Type type)
            {
                if ((type != null && CustomField.IsPresentationType(type)) || path.Contains("表现资源/"))
                    requests.Add(path);
            }
            protected override Object Load(string path, Type type)
            {
                Record(path, type);
                return base.Load(path, type);
            }
            protected override ResourceRequest LoadAsync(string path, Type type)
            {
                Record(path, type);
                return base.LoadAsync(path, type);
            }
        }

        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        private sealed class Result
        {
            public string events;
            public readonly Dictionary<(int frame, int flight),Vector3> path = new();
        }

        private static async void Check()
        {
            int exit = 1;
            var errors = new List<string>();
            void OnLog(string message, string stack, LogType type)
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message);
            }
            var previous = ResourcesAPI.overrideAPI;
            var audit = new Audit();
            try
            {
                Application.logMessageReceived += OnLog;
                Require(previous == null, "A different ResourcesAPI override is active.");
                Time.captureFramerate = Fps;
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Disable);
                SkillPreviewResources.EnsureInitialized();
                while (SkillPreviewResources.IsLoading || Time.frameCount < 3) await Task.Yield();
                var profile = GameSkillPaths.Current;
                GameManager.GetEntity(profile.friendlyUid).MultipleInstances = true;
                GameManager.GetEntity(profile.enemyUid).MultipleInstances = true;
                new GameObject("Battle audio").AddComponent<AudioListener>();
                var cases = new List<(string name, int targets, int seconds)>
                {
                    ("破空剑法", 1, 4), ("太极剑法", 2, 4), ("流光剑意", 4, 5),
                    ("流星剑雨", 1, 4), ("北冥神功", 4, 5), ("狂风快剑", 3, 4)
                };
                var full = Environment.GetCommandLineArgs().Contains("-allHeroSkills");
                var graphs = GameSkillPaths.FindSkills("t:GraphObject")
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Select(AssetDatabase.LoadAssetAtPath<GraphObject>)
                    .Where(g => g && g.libraryCharacter && g.libraryCharacter.entityUid == profile.friendlyUid &&
                        g.RootSet?.ClassName == "Combat")
                    .ToDictionary(x => x.name);
                if (full)
                {
                    foreach (var graph in graphs.Values.OrderBy(g => g.name, StringComparer.Ordinal))
                    {
                        if (cases.Any(c => c.name == graph.name)) continue;
                        int seconds = Mathf.Max(5, Mathf.CeilToInt(graph.ResolveActiveCastDuration()) + 2);
                        if (graph.name == "斩龙剑阵" || graph.name == "天龙八音") seconds = 15;
                        cases.Add((graph.name, Mathf.Clamp(graph.CastTargetLimit, 1, 4), seconds));
                    }
                }
                Debug.Log($"[PRES] Testing {cases.Count} skills in library of {graphs.Count}");
                var originals = new Dictionary<string, Result>();
                ResourcesAPI.overrideAPI = audit;
                foreach (var mode in new[] { SkillPresentationLoadMode.Disable, SkillPresentationLoadMode.Sync,
                             SkillPresentationLoadMode.Async, SkillPresentationLoadMode.Disable })
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(mode);
                    audit.requests.Clear();
                    foreach (var c in cases)
                    {
                        originals.TryGetValue(c.name, out var expected);
                        var actual = await Cast(profile, graphs[c.name], c.targets, c.seconds, mode, expected);
                        if (expected == null) originals[c.name] = actual;
                        else
                        {
                            Require(actual.events == expected.events, $"{mode} {c.name} events differ\n{expected.events}\n{actual.events}");
                            Require(actual.path.Count == expected.path.Count, $"{mode} {c.name} different flight duration");
                            foreach (var pair in expected.path)
                            {
                                if (!actual.path.TryGetValue(pair.Key, out var point) || Vector3.Distance(point, pair.Value) > .001f)
                                {
                                    errors.Add($"{mode} {c.name} at {pair.Key} expected {pair.Value.ToString("F6")}, got {point.ToString("F6")}");
                                    break;
                                }
                            }
                        }
                    }
                    Debug.Log($"[PRES] {mode} visual requests={audit.requests.Count} {string.Join(",", audit.requests.Take(3))}");
                    if (mode == SkillPresentationLoadMode.Disable)
                        Require(audit.requests.Count == 0, "Unexpected presentation request: " + string.Join(",",audit.requests));
                }
                Require(errors.Count == 0, string.Join("\n", errors.Distinct()));
                Debug.Log("[PRES] PASS");
                exit = 0;
            }
            catch (Exception ex) { Debug.LogError("[PRES] FAIL " + ex); }
            finally
            {
                Application.logMessageReceived -= OnLog;
                ResourcesAPI.overrideAPI = previous;
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                Time.captureFramerate = 0;
                EditorApplication.Exit(exit);
            }
        }

        private static EntityComponent Actor(string uid, Vector3 position)
        {
            var go = new GameObject(uid);
            go.SetActive(false);
            go.transform.position = position;
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = uid;
            var box = go.AddComponent<BoxCollider>();
            box.center = Vector3.up;
            box.size = new Vector3(1f, 2f, 1f);
            go.AddComponent<DamageReciever>();
            go.SetActive(true);
            return actor;
        }

        private static async Task<Result> Cast(GameSkillPaths profile, GraphObject graph, int count,
            int seconds, SkillPresentationLoadMode mode, Result expected)
        {
            bool disabled = mode == SkillPresentationLoadMode.Disable;
            var hero = Actor(profile.friendlyUid, Vector3.zero);
            var enemies = new List<EntityComponent>();
            for (int i = 0; i < count; i++)
                enemies.Add(Actor(profile.enemyUid, new Vector3((i - (count - 1) * .5f) * 2f, 0f, 8f)));
            await Task.Yield();
            await Task.Yield();
            GameManager.SetPreviewPlayer(hero);
            var binding = new SkillPrefabBinding { path = AssetDatabase.GetAssetPath(profile.previewHero) };
            var slot = hero.LoadModelPrefab(binding);
            double deadline = EditorApplication.timeSinceStartup + 15;
            while (hero.IsModelLoading && EditorApplication.timeSinceStartup < deadline) await Task.Yield();
            if (disabled) Require(!slot && !hero.ActiveModelInstance && !hero.SkillAnimator, "Model loaded while disabled");
            else
            {
                Require(hero.ActiveModelInstance && hero.SkillAnimator && hero.SkillAnimator.runtimeAnimatorController,
                    "Failed to load the reference hero: " + binding.path);
                hero.SkillAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                await Task.Yield();
            }
            for (int i = 0; i < count; i++)
            {
                var enemy = enemies[i];
                enemy.mData.CombatInstanceId = "target" + i;
                enemy.SetAttributeValue("hp", Health);
                enemy.SetAttributeValue("chp", Health);
                enemy.transform.forward = Vector3.back;
                enemy.UpdateData();
                SkillDamageNumbers.Observe(enemy);
            }
            Require(enemies.Select(a => a.mData.RuntimeId).Distinct().Count() == count, "Targets share a runtime ID");
            hero.UpdateData();
            Physics.SyncTransforms();
            CombatRandom.BeginBattle(1001);
            SkillPlayback.ResetDiagnosticCounters();
            SkillOwnedPrefabSlot.ResetDiagnostics();
            SkillWorldEffectPlayback.ResetDiagnostics();
            SkillClipPlayer.ResetDiagnostics();
            SkillSoundPlayback.ResetDiagnostics();
            var trace = new SkillCastTrace();
            var projectiles = new List<GameObject>();
            void Track(GameObject obj) { if (obj.name == "投射物") projectiles.Add(obj); }
            SkillPlayback.TemporaryObjectCreated += Track;
            var damage = new GameObject(graph.name).AddComponent<CombatDamage>();
            damage.enabled = false;
            damage.PhysicsDetection = false;
            damage.mGraph = graph;
            damage.Init();
            damage.SetDynamicValue("skill.level", 1);
            int first = Time.frameCount;
            var targets = SkillCastTargets.Resolve(graph, hero.mData, enemies[0].mData, enemies.Skip(1).Select(x => x.mData).ToArray());
            Require(SkillCooldownService.TryCast(profile.cooldownCatalog, damage, targets, null, trace), graph.name + " rejected");
            var result = new Result();
            var tails = new Dictionary<int, Vector3>();
            while (Time.frameCount < first + seconds * Fps)
            {
                await Task.Yield();
                for (int j = 0; j < projectiles.Count; j++)
                {
                    if (!projectiles[j]) continue;
                    var transform = projectiles[j].transform;
                    var key = (Time.frameCount - first, j + 1);
                    // FinishNormally keeps a stationary trail alive after contact or a miss.
                    // Only allow extra frames for that trail, never for the flying body.
                    if (!disabled && !expected.path.ContainsKey(key) && transform.Find("拖尾") && !transform.Find("剑身"))
                    {
                        if (!tails.TryGetValue(j, out var end)) tails.Add(j, transform.position);
                        else Require(end == transform.position, graph.name + " trail kept moving");
                        continue;
                    }
                    result.path.Add(key, transform.position);
                }
            }
            SkillPlayback.TemporaryObjectCreated -= Track;
            var contacts = trace.Marks.Count(x => x.kind == SkillCastTrace.Event.Contact);
            var losses = trace.Marks.Count(x => x.kind == SkillCastTrace.Event.HealthLoss);
            string hp = string.Join(",", enemies.Select(x => Health - x.GetAttributeFloat("chp")));
            string marks = string.Join(" ", trace.Marks.Select(x =>
                $"{x.node}/{x.flight}/{x.segment}/{x.target}@{Mathf.RoundToInt(x.seconds * Fps)}:{x.kind}={x.loss}"));
            int views = SkillOwnedPrefabSlot.TotalSpawnedCount + SkillWorldEffectPlayback.TotalPlayedCount +
                        SkillClipPlayer.TotalPlayedCount + SkillSoundPlayback.TotalPlayedCount;
            Debug.Log($"[PRES] {mode} {graph.name} flights={projectiles.Count} contacts={contacts} losses={losses} hp={hp} samples={result.path.Count} views={views}");
            Debug.Log($"[MARKS] {mode} {graph.name} {marks}");
            Require(losses > 0 && enemies.Any(x => x.GetAttributeFloat("chp") < Health), graph.name + " no damage");
            Require(projectiles.All(x => !x), graph.name + " unfinished projectile");
            Require(disabled ? views == 0 : views > 0, graph.name + " unexpected view count: " + views);
            Require(SkillPlayback.LegacyCoroutineLaunchCount == 0, graph.name + " used legacy coroutine");
            SkillScheduler.ClearScene(hero.gameObject.scene);
            Object.Destroy(damage.gameObject);
            Object.Destroy(hero.gameObject);
            foreach (var enemy in enemies) Object.Destroy(enemy.gameObject);
            await Task.Yield();
            await Task.Yield();
            result.events = $"{projectiles.Count} {hp} {marks}";
            return result;
        }
    }
}
