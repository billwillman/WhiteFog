using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace WhiteFog.Tests
{
    public static class DualTargetReplayRegression
    {
        private const string PendingSkill = "WhiteFog.Tests.DualTargetReplay.Skill";

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the preview regression in batch mode.");
            string skillPath = RegressionArguments.Get("-regressionSkill");
            var profile = GameSkillPaths.Current;
            if (!profile || !profile.previewScene) throw new InvalidOperationException("Missing workbench preview scene.");
            SkillAnimationClipField.SyncAllBindings(saveImmediately: true);
            EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(profile.previewScene));
            SessionState.SetString(PendingSkill, skillPath);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static async void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            string skillPath = SessionState.GetString(PendingSkill, "");
            if (string.IsNullOrEmpty(skillPath)) return;
            SessionState.EraseString(PendingSkill);
            try
            {
                var skill = AssetDatabase.LoadAssetAtPath<GraphObject>(skillPath);
                Require(skill && skill.RootSet?.ClassName == "Combat", "Expected a combat skill graph at " + skillPath);
                Debug.Log("DUAL_TARGET_REPLAY skill=" + skillPath);
                await CheckPreviewResources();
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                try
                {
                    await CheckReplay(skill, "Sync");
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }

                AssetCacheManager.Instance.ClearUnUsed();
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                try
                {
                    await CheckReplay(skill, "Async");
                    VerifyMotionClipRefReleased(skill);
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }
                Debug.Log("DUAL_TARGET_REPLAY PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static async Task CheckPreviewResources()
        {
            Require(UnityEngine.Object.FindObjectOfType<SkillPreviewResources>(), "Preview resource bootstrap is missing.");
            var scaled = TimerMgr.Instance.CreateTimer(0, true);
            var unscaled = TimerMgr.Instance.CreateTimer(0, true, true);
            int scaledFrame = -1, unscaledFrame = -1;
            bool duplicate = false, scaledAdvanced = false, unscaledDuringPause = false;
            float originalScale = Time.timeScale;
            GameObject loaded = null;
            scaled.AddListener((_, delta) =>
            {
                duplicate |= scaledFrame == Time.frameCount;
                scaledFrame = Time.frameCount;
                scaledAdvanced |= delta > 0;
            });
            unscaled.AddListener((_, delta) =>
            {
                duplicate |= unscaledFrame == Time.frameCount;
                unscaledFrame = Time.frameCount;
                unscaledDuringPause |= Time.timeScale == 0 && delta > 0 && Time.deltaTime == 0;
            });
            try
            {
                string path = "Assets/Resources/逻辑资源/Common/SoftKittyShared/HintManager.prefab";
                Require(ResourceMgr.Instance.LoadPrefabAsync(path, (_, done, prefab) => { if (done) loaded = prefab; },
                    ResourceCacheType.rctRefAdd), "Preview resource request was rejected.");
                double deadline = EditorApplication.timeSinceStartup + 10;
                while ((!loaded || !scaledAdvanced) && EditorApplication.timeSinceStartup < deadline) await Task.Yield();
                Require(loaded && scaledAdvanced, "Preview resource callback or scaled timer did not advance.");
#pragma warning disable CS0618
                var loader = SoftKitty.AssetLoader.instance;
                var sceneLoaders = UnityEngine.Object.FindObjectsOfType<SoftKitty.AssetLoader>(true);
#pragma warning restore CS0618
                Require(sceneLoaders.Length == 1 && sceneLoaders[0] == loader && loader is NsLibSkillAssetLoader,
                    "Expected exactly one NsLib loader in Preview and zero legacy nodes.");
                Require(loader is NsLibSkillAssetLoader && loader.LoadResource<GameObject>(path) == loaded,
                    "Preview MCC and NsLib resolved different HintManager prefabs.");
                loader.ReleaseAsset(path);
                CheckSharedManagers();
                Time.timeScale = 0;
                while (!unscaledDuringPause && EditorApplication.timeSinceStartup < deadline) await Task.Yield();
                Require(unscaledDuringPause && !duplicate, "Preview timers stalled or advanced twice in one frame.");
                Debug.Log("PREVIEW_RESOURCES PASS asyncPrefab=" + loaded.name + " scaled=ok pausedUnscaled=ok");
            }
            finally
            {
                Time.timeScale = originalScale;
                scaled.Dispose();
                unscaled.Dispose();
                if (loaded) ResourceMgr.Instance.DestroyObject(loaded);
            }
        }

        private static void CheckSharedManagers()
        {
            var canvas = new GameObject("Hint fixture", typeof(Canvas), typeof(CanvasScaler), typeof(HintText));
            var clip = AudioClip.Create("Manager fixture", 4410, 1, 44100, false);
            try
            {
                HintManager.ShowHint("Shared manager", canvas.GetComponent<HintText>());
                var hints = UnityEngine.Object.FindObjectOfType<HintManager>();
                Require(hints && hints.TextContent.text == "Shared manager", "HintManager could not show the hint.");
                SoundManager.Play2D(clip);
                var sound = UnityEngine.Object.FindObjectOfType<SoundManager>();
                Require(sound && sound.SoundPlayer, "SoundManager could not create its playback source.");
                Debug.Log("SHARED_LOGIC_MANAGERS PASS hint=shown sound=source");
            }
            finally
            {
                UnityEngine.Object.Destroy(canvas);
                UnityEngine.Object.Destroy(clip);
            }
        }

        private static async Task CheckReplay(GraphObject skill, string modeLabel)
        {
            SkillWorkbench.Open(skill);
            var workbench = EditorWindow.GetWindow<SkillWorkbench>();
            var settings = new SerializedObject(workbench);
            settings.FindProperty("page").intValue = SkillWorkbench.PreviewPage; // Workbench Preview tab.
            settings.FindProperty("previewMode").intValue = 0;
            settings.FindProperty("previewTargetPair").boolValue = true;
            settings.FindProperty("demoRange").floatValue = 8f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            var enemyUid = GameSkillPaths.Current.enemyUid;
            var scene = SceneManager.GetActiveScene();
            EntityComponent previousRight = null;
            float initialLeftHp = 0, initialRightHp = 0;
            for (int cast = 1; cast <= 2; cast++)
            {
                // Queue cast 2 in the same continuation that observed cast 1's visible number.
                workbench.QueueDemoPreview();
                double deadline = EditorApplication.timeSinceStartup + 15;
                EntityComponent[] targets;
                do
                {
                    Require(EditorApplication.timeSinceStartup < deadline, $"Cast {cast} did not create a new target pair.");
                    await Task.Yield();
                    targets = UnityEngine.Object.FindObjectsOfType<EntityComponent>()
                        .Where(actor => actor.uid == enemyUid && actor.gameObject.scene == scene)
                        .OrderBy(actor => actor.transform.position.x).ToArray();
                } while (targets.Length != 2 || targets[1] == previousRight);

                var left = targets[0];
                var right = targets[1];
                previousRight = right;
                Require(left.transform.position.x < right.transform.position.x && !ReferenceEquals(left.mData, right.mData),
                    "Expected two separate targets with independent HP.");
                if (cast == 1)
                {
                    initialLeftHp = left.GetAttributeFloat("chp");
                    initialRightHp = right.GetAttributeFloat("chp");
                }
                Require(left.GetAttributeFloat("chp") == initialLeftHp && right.GetAttributeFloat("chp") == initialRightHp,
                    $"Cast {cast} did not start with both targets at their initial HP.");
                while (left.GetAttributeFloat("chp") == initialLeftHp)
                {
                    CheckTarget(right, initialRightHp, "", $"cast {cast}, right before hit");
                    CheckTarget(left, initialLeftHp, "", $"cast {cast}, left before hit");
                    Require(EditorApplication.timeSinceStartup < deadline, $"Cast {cast} did not damage the left target.");
                    await Task.Yield();
                }

                float remaining = left.GetAttributeFloat("chp");
                Require(remaining < initialLeftHp, $"Cast {cast} did not reduce the left target's HP.");
                string number = (remaining - initialLeftHp).ToString("0.##", CultureInfo.InvariantCulture);
                CheckTarget(left, remaining, number, $"cast {cast}, left on hit");
                CheckTarget(right, initialRightHp, "", $"cast {cast}, right on hit");
                Debug.Log($"DUAL_TARGET_REPLAY mode={modeLabel} cast={cast} leftHP={initialLeftHp}->{remaining} leftText={number} rightHP={initialRightHp} rightText=none");

                if (cast == 2)
                {
                    while (VisibleNumbers(left) == number)
                    {
                        CheckTarget(right, initialRightHp, "", "right while replay number is visible");
                        Require(EditorApplication.timeSinceStartup < deadline, "The replay number did not expire.");
                        await Task.Yield();
                    }
                    CheckTarget(left, remaining, "", "left after expiry");
                    CheckTarget(right, initialRightHp, "", "right after expiry");
                }
            }
        }

        private static string VisibleNumbers(EntityComponent actor) => string.Join(",", actor.GetComponentsInChildren<Text>()
            .Where(t => t.isActiveAndEnabled && t.canvas && t.canvas.isActiveAndEnabled && t.text.StartsWith("-", StringComparison.Ordinal))
            .Select(t => t.text));

        private static void CheckTarget(EntityComponent actor, float expectedHp, string expectedNumbers, string phase)
        {
            float hp = actor.GetAttributeFloat("chp");
            string numbers = VisibleNumbers(actor);
            Require(hp == expectedHp && numbers == expectedNumbers,
                $"{phase}: expected HP {expectedHp} and text [{expectedNumbers}], saw HP {hp} and text [{numbers}].");
        }

        private static void VerifyMotionClipRefReleased(GraphObject skill)
        {
            Require(NsLibSkillAssetLoader.IsConfigured, "Expected SGD_Settings.CustomLoader to bind NsLibSkillAssetLoader.");
            foreach (var actor in UnityEngine.Object.FindObjectsOfType<EntityComponent>(true))
            {
                if (actor.SkillAnimator && actor.SkillAnimator.TryGetComponent<SkillClipPlayer>(out var player))
                    player.StopClip();
            }
            var original = skill as OriginalSkillGraph;
            foreach (var node in skill.RootSet.Actions.Where(SkillMotion.UsesBinding))
            {
                var motion = SkillMotion.For(node, original);
                if (motion.source != SkillMotion.Source.AnimationClip || motion.clipBinding == null) continue;
                const string prefix = "Assets/Resources/";
                if (!motion.clipBinding.path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string key = System.IO.Path.ChangeExtension(motion.clipBinding.path.Substring(prefix.Length), null);
                var clip = Resources.Load<AnimationClip>(key);
                var cache = clip ? AssetCacheManager.Instance.FindOrgObjCache(clip) : null;
                Require(cache == null || cache.RefCount == 0,
                    $"Replay leaked AnimationClip RefCount ({cache?.RefCount ?? -1}) for {motion.clipBinding.path}");
            }
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}
