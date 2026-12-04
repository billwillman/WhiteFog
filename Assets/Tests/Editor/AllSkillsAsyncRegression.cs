using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WhiteFog.Tests
{
    /// <summary>
    /// Cross-game reusable async presentation verifier for all Combat skills in <see cref="GameSkillPaths.Current"/>.
    /// Supports both interactive one-click verification via <c>Tools/技能工作台/...</c> and CLI <c>-executeMethod</c>.
    /// </summary>
    [InitializeOnLoad]
    public static class AllSkillsAsyncRegression
    {
        private const string RunMenu = "Tools/技能工作台/异步加载验证：一键测试当前游戏全部技能";
        private const string StopMenu = "Tools/技能工作台/异步加载验证：停止当前批量测试";

        private const string PendingRunKey = "WhiteFog.Tests.AllSkillsAsync.PendingRun";
        private const string PendingBatchKey = "WhiteFog.Tests.AllSkillsAsync.BatchMode";
        private const string StartedFromEditKey = "WhiteFog.Tests.AllSkillsAsync.StartedFromEdit";
        private const string OwnsPlayStartKey = "WhiteFog.Tests.AllSkillsAsync.OwnsPlayStart";
        private const string PrevPlayStartKey = "WhiteFog.Tests.AllSkillsAsync.PrevPlayStart";
        private const string PendingDialogTitleKey = "WhiteFog.Tests.AllSkillsAsync.DialogTitle";
        private const string PendingDialogBodyKey = "WhiteFog.Tests.AllSkillsAsync.DialogBody";

        private const string PersistentEnemyModelSlotName = "原作怪物模型";
        private const float PlaybackTimeScale = 2.5f;

        private enum Phase
        {
            Idle,
            Bootstrapping,
            StartSkill,
            WaitingForCastStart,
            WaitingForPlayWindow,
            NaturalDrain,
            WaitingForDestroyFrames,
            AuditingRefCounts
        }

        private static Phase phase = Phase.Idle;
        private static int cleanupTargetFrame;
        private static bool isBatchRun;
        private static bool startedFromEditMode;
        private static float savedTimeScale = 1f;
        private static bool savedUseOriginalMotion = true;
        private static bool hasSavedWorkbenchMotion;
        private static int progressId = -1;

        private static GraphObject[] skills = Array.Empty<GraphObject>();
        private static HashSet<string> presentationAssetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static EntityComponent hero;
        private static EntityComponent monster;
        private static SkillWorkbench workbench;

        private static int currentIndex;
        private static double phaseDeadlineRealtime;
        private static float castStartedGameTime;
        private static float currentPlayWindowSeconds;
        private static int clipsBeforeSkill;
        private static int clipsPlayedBeforeSkill;
        private static int soundsBeforeSkill;
        private static int errorIndexBeforeSkill;
        private static float targetHpBeforeSkill;

        private static int passedSkillCount;
        private static readonly List<string> skillSummaries = new List<string>();
        private static readonly List<string> failures = new List<string>();
        private static readonly List<string> capturedRuntimeErrors = new List<string>();

        static AllSkillsAsyncRegression()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        [MenuItem(RunMenu, false, 2)]
        public static void RunFromMenu()
        {
            if (phase != Phase.Idle)
            {
                EditorUtility.DisplayDialog("异步加载全技能验证", "批量验证正在运行中。", "确定");
                return;
            }

            try
            {
                var profile = RequireValidProfile();
                string previewScenePath = AssetDatabase.GetAssetPath(profile.previewScene);
                if (Application.isPlaying && SceneManager.GetActiveScene().path != previewScenePath)
                {
                    EditorUtility.DisplayDialog(
                        "异步加载全技能验证",
                        $"当前正在运行场景「{SceneManager.GetActiveScene().name}」。请先退出 Play 模式，再点击一键测试（工具会自动以试放场景启动验证，不会关闭你当前编辑的场景）。",
                        "确定");
                    return;
                }

                RunStaticPreChecks(out int skillCount);
                Debug.Log($"[ASYNC-ALL] 静态配置与零表现直引检查通过（共发现 {skillCount} 个战斗技能），准备启动异步加载全量测试…");

                if (Application.isPlaying)
                {
                    isBatchRun = false;
                    startedFromEditMode = false;
                    BeginPlayModeRun();
                    return;
                }

                var priorStart = EditorSceneManager.playModeStartScene;
                SessionState.SetString(PrevPlayStartKey, priorStart ? AssetDatabase.GetAssetPath(priorStart) : "");
                SessionState.SetBool(OwnsPlayStartKey, true);
                EditorSceneManager.playModeStartScene = profile.previewScene;

                SessionState.SetBool(PendingBatchKey, false);
                SessionState.SetBool(StartedFromEditKey, true);
                SessionState.SetBool(PendingRunKey, true);
                EditorApplication.isPlaying = true;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (!Application.isBatchMode)
                    EditorUtility.DisplayDialog("异步加载全技能验证未通过前置检查", ex.Message, "确定");
            }
        }

        [MenuItem(RunMenu, true)]
        private static bool ValidateRunMenu() => phase == Phase.Idle;

        [MenuItem(StopMenu, false, 3)]
        public static void StopFromMenu()
        {
            if (phase == Phase.Idle) return;
            Debug.LogWarning("[ASYNC-ALL] 用户手动停止了全技能异步加载验证。");
            TeardownRuntimeHooks();
            if (startedFromEditMode && EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;
        }

        [MenuItem(StopMenu, true)]
        private static bool ValidateStopMenu() => phase != Phase.Idle;

        /// <summary>
        /// Batch CLI entry: <c>-batchmode -force-d3d11 -executeMethod WhiteFog.Tests.AllSkillsAsyncRegression.Run</c>
        /// </summary>
        public static void Run()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("AllSkillsAsyncRegression.Run 仅供 -batchmode 调用；编辑器内请使用菜单「" + RunMenu + "」。");

            var profile = RequireValidProfile();
            RunStaticPreChecks(out int skillCount);
            Debug.Log($"[ASYNC-ALL] STATIC_PRECHECK PASS combatSkills={skillCount}");

            string previewScenePath = AssetDatabase.GetAssetPath(profile.previewScene);
            EditorSceneManager.OpenScene(previewScenePath);
            SessionState.SetBool(PendingBatchKey, true);
            SessionState.SetBool(StartedFromEditKey, true);
            SessionState.SetBool(PendingRunKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static GameSkillPaths RequireValidProfile()
        {
            var profile = GameSkillPaths.Current;
            if (!profile)
                throw new InvalidOperationException("当前工程未绑定「游戏技能路径总配置」（GameSkillPaths.Current 为空）。");
            if (!profile.previewScene)
                throw new InvalidOperationException($"总配置「{profile.name}」未绑定试放场景（previewScene）。");
            if (string.IsNullOrWhiteSpace(profile.friendlyUid) || string.IsNullOrWhiteSpace(profile.enemyUid))
                throw new InvalidOperationException($"总配置「{profile.name}」缺少友方或敌方实体标识（friendlyUid / enemyUid）。");
            return profile;
        }

        private static void RunStaticPreChecks(out int combatSkillCount)
        {
            GameSkillContentEditor.BindAllSgdSettingsToNsLibLoader(showDialog: false);
            SkillAnimationClipField.CheckBuild();
            SkillPrefabField.CheckBuild();
            SkillAudioClipField.CheckBuild();

            var loadedSkills = LoadProfileCombatSkills();
            combatSkillCount = loadedSkills.Length;
            if (combatSkillCount == 0)
                throw new InvalidOperationException("在当前游戏技能路径总配置的技能目录下未找到任何 Combat 技能图。");

            var directRefViolations = new List<string>();
            foreach (var skill in loadedSkills)
            {
                string skillPath = AssetDatabase.GetAssetPath(skill);
                foreach (string dep in AssetDatabase.GetDependencies(skillPath, recursive: false))
                {
                    if (string.Equals(dep, skillPath, StringComparison.OrdinalIgnoreCase)) continue;
                    string ext = Path.GetExtension(dep);
                    if (ext.Equals(".anim", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".prefab", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                    {
                        directRefViolations.Add($"{skillPath} -> {dep}");
                    }
                }
            }

            if (directRefViolations.Count > 0)
            {
                throw new InvalidOperationException(
                    "检测到技能逻辑资产仍存在直接表现资源硬引用（未改为路径+GUID按需加载）：\n" +
                    string.Join("\n", directRefViolations));
            }
        }

        private static GraphObject[] LoadProfileCombatSkills()
        {
            return GameSkillPaths.FindSkills("t:GraphObject")
                .Select(guid => AssetDatabase.LoadAssetAtPath<GraphObject>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(g => g && g.RootSet != null && g.RootSet.ClassName == "Combat")
                .OrderBy(g => g.name, StringComparer.Ordinal)
                .ToArray();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode)
                RestorePlayModeStartSceneIfOwned();

            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (!SessionState.GetBool(PendingRunKey, false)) return;
                SessionState.EraseBool(PendingRunKey);
                isBatchRun = SessionState.GetBool(PendingBatchKey, Application.isBatchMode);
                startedFromEditMode = SessionState.GetBool(StartedFromEditKey, false);
                SessionState.EraseBool(PendingBatchKey);
                SessionState.EraseBool(StartedFromEditKey);
                BeginPlayModeRun();
                return;
            }

            if (change == PlayModeStateChange.ExitingPlayMode && phase != Phase.Idle)
            {
                TeardownRuntimeHooks();
            }

            if (change == PlayModeStateChange.EnteredEditMode)
            {
                string title = SessionState.GetString(PendingDialogTitleKey, "");
                if (!string.IsNullOrEmpty(title))
                {
                    string body = SessionState.GetString(PendingDialogBodyKey, "");
                    SessionState.EraseString(PendingDialogTitleKey);
                    SessionState.EraseString(PendingDialogBodyKey);
                    if (!Application.isBatchMode)
                        EditorApplication.delayCall += () => EditorUtility.DisplayDialog(title, body, "确定");
                }
            }
        }

        private static void RestorePlayModeStartSceneIfOwned()
        {
            if (!SessionState.GetBool(OwnsPlayStartKey, false)) return;
            string prevPath = SessionState.GetString(PrevPlayStartKey, "");
            EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(prevPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<SceneAsset>(prevPath);
            SessionState.EraseBool(OwnsPlayStartKey);
            SessionState.EraseString(PrevPlayStartKey);
        }

        private static void BeginPlayModeRun()
        {
            skillSummaries.Clear();
            failures.Clear();
            capturedRuntimeErrors.Clear();
            passedSkillCount = 0;
            currentIndex = 0;
            hero = null;
            monster = null;
            workbench = null;

            savedTimeScale = Time.timeScale;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Time.timeScale = PlaybackTimeScale;
            GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);

            Application.logMessageReceived -= OnLogMessageReceived;
            Application.logMessageReceived += OnLogMessageReceived;

            if (progressId >= 0 && Progress.Exists(progressId))
                Progress.Remove(progressId);
            progressId = Progress.Start("异步加载全技能验证", "正在初始化试放场景与 NsLib 异步加载器…");

            phase = Phase.Bootstrapping;
            phaseDeadlineRealtime = EditorApplication.timeSinceStartup + 20.0;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)
                return;
            if (condition != null && condition.StartsWith("[ASYNC-ALL]", StringComparison.Ordinal))
                return;
            string currentSkillName = skills != null && currentIndex >= 0 && currentIndex < skills.Length && skills[currentIndex]
                ? skills[currentIndex].name
                : phase.ToString();
            capturedRuntimeErrors.Add($"[{currentSkillName}] ({type}) {condition}");
        }

        private static void Tick()
        {
            try
            {
                switch (phase)
                {
                    case Phase.Bootstrapping:
                        TickBootstrapping();
                        break;
                    case Phase.StartSkill:
                        TickStartSkill();
                        break;
                    case Phase.WaitingForCastStart:
                        TickWaitingForCastStart();
                        break;
                    case Phase.WaitingForPlayWindow:
                        TickWaitingForPlayWindow();
                        break;
                    case Phase.NaturalDrain:
                        TickNaturalDrain();
                        break;
                    case Phase.WaitingForDestroyFrames:
                        if (Time.frameCount >= cleanupTargetFrame)
                            phase = Phase.AuditingRefCounts;
                        break;
                    case Phase.AuditingRefCounts:
                        TickAuditingRefCounts();
                        break;
                }
            }
            catch (Exception ex)
            {
                failures.Add("未预期异常：" + ex);
                Debug.LogError("[ASYNC-ALL] " + ex);
                CompleteRun(succeeded: false);
            }
        }

        private static void TickBootstrapping()
        {
            SkillPreviewResources.EnsureInitialized();
            if (SkillPreviewResources.IsLoading || Time.timeSinceLevelLoad <= 0f)
            {
                if (EditorApplication.timeSinceStartup > phaseDeadlineRealtime)
                    throw new TimeoutException("等待 SkillPreviewResources 初始化超时。");
                return;
            }

            var profile = RequireValidProfile();
            var actors = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(go => go.GetComponentsInChildren<EntityComponent>(true))
                .ToArray();
            var trial = actors.Select(e => e.GetComponent<SkillPreviewTrial>()).FirstOrDefault(t => t && t.OpponentSlot);
            hero = trial ? trial.GetComponent<EntityComponent>() : actors.FirstOrDefault(a => a.uid == profile.friendlyUid);
            monster = trial ? trial.OpponentSlot : actors.FirstOrDefault(a => a.uid == profile.enemyUid);
            if (!hero || !monster || hero.mData == null || monster.mData == null)
            {
                if (EditorApplication.timeSinceStartup > phaseDeadlineRealtime)
                    throw new TimeoutException("等待试放场景友方与敌方 EntityComponent 初始化超时。");
                return;
            }

            if (!NsLibSkillAssetLoader.IsConfigured)
                throw new InvalidOperationException("SGD_Settings.CustomLoader 未绑定 NsLibSkillAssetLoader。");
            if (!GameSkillPaths.UseAsyncPresentation)
                throw new InvalidOperationException("GameSkillPaths.UseAsyncPresentation 未处于 Async 异步加载模式。");

#pragma warning disable CS0618
            var activeLoader = SoftKitty.AssetLoader.instance;
            var allSceneLoaders = UnityEngine.Object.FindObjectsOfType<SoftKitty.AssetLoader>(true);
#pragma warning restore CS0618
            if (!(activeLoader is NsLibSkillAssetLoader) || allSceneLoaders.Any(l => !(l is NsLibSkillAssetLoader)))
                throw new InvalidOperationException("运行时存在旧版非 NsLibSkillAssetLoader 实例。");

            skills = LoadProfileCombatSkills();
            presentationAssetPaths = CollectAllPresentationPaths(skills);

            SkillClipPlayer.ResetDiagnostics();
            SkillSoundPlayback.ResetDiagnostics();
            AssetCacheManager.Instance.ClearUnUsed();

            workbench = EditorWindow.GetWindow<SkillWorkbench>("技能工作台");
            savedUseOriginalMotion = GetField<bool>(workbench, "useOriginalPreviewMotion");
            hasSavedWorkbenchMotion = true;

            Debug.Log($"[ASYNC-ALL] BOOTSTRAP PASS loader=NsLibSkillAssetLoader async=true skills={skills.Length} auditedAssets={presentationAssetPaths.Count}");
            currentIndex = 0;
            phase = Phase.StartSkill;
        }

        private static void TickStartSkill()
        {
            if (currentIndex >= skills.Length)
            {
                BeginNaturalDrain();
                return;
            }

            var skill = skills[currentIndex];
            if (progressId >= 0 && Progress.Exists(progressId))
            {
                Progress.Report(
                    progressId,
                    (float)currentIndex / Mathf.Max(1, skills.Length),
                    $"[{currentIndex + 1}/{skills.Length}] 异步试放：{skill.name}");
            }

            // Evict any presentation cache entries with RefCount == 0 so each skill exercises cold async loading.
            AssetCacheManager.Instance.ClearUnUsed();

            clipsBeforeSkill = SkillClipPlayer.TotalPlayedCount + SkillClipPlayer.TotalSkippedCount;
            clipsPlayedBeforeSkill = SkillClipPlayer.TotalPlayedCount;
            soundsBeforeSkill = SkillSoundPlayback.TotalPlayedCount + SkillSoundPlayback.TotalSkippedCount;
            errorIndexBeforeSkill = capturedRuntimeErrors.Count;

            SkillWorkbench.Open(skill);
            workbench = EditorWindow.GetWindow<SkillWorkbench>();
            SetField(workbench, "page", SkillWorkbench.PreviewPage); // Preview tab
            SetField(workbench, "previewMode", 0);
            SetField(workbench, "previewEmpty", false);
            SetField(workbench, "previewTargetPair", true);
            SetField(workbench, "demoRange", 6f);
            SetField(workbench, "demoSkillLevel", ResolveValidSkillLevel(skill));
            SetField(workbench, "useOriginalPreviewMotion", false);

            workbench.QueueDemoPreview();
            currentPlayWindowSeconds = ComputeSkillPlayWindow(skill);
            phaseDeadlineRealtime = EditorApplication.timeSinceStartup + 20.0;
            phase = Phase.WaitingForCastStart;
        }

        private static void TickWaitingForCastStart()
        {
            var skill = skills[currentIndex];
            bool demoQueued = GetField<bool>(workbench, "demoQueued");
            if (demoQueued)
            {
                if (EditorApplication.timeSinceStartup > phaseDeadlineRealtime)
                {
                    RecordSkillFailure(skill, "QueueDemoPreview 未被处理（等待超时）。");
                    AdvanceNextSkill();
                }
                return;
            }

            var trialSkill = GetField<GraphObject>(workbench, "timelineTrialSkill");
            string demoResult = GetField<string>(workbench, "demoResult") ?? "";

            // Monster/boss skills with async model bindings wait for monster.LoadModelPrefab callback before CastPreviewActors runs.
            if (trialSkill != skill && (monster && monster.IsModelLoading || demoResult == "正在准备本次试放"))
            {
                if (EditorApplication.timeSinceStartup > phaseDeadlineRealtime)
                {
                    RecordSkillFailure(skill, $"等待异步角色模型加载或试放启动超时（IsModelLoading={monster && monster.IsModelLoading}, status={demoResult}）。");
                    AdvanceNextSkill();
                }
                return;
            }

            var trace = GetField<SkillCastTrace>(workbench, "timelineTrial");
            if (trialSkill != skill || trace == null)
            {
                RecordSkillFailure(skill, $"试放未能成功出招：{demoResult}");
                AdvanceNextSkill();
                return;
            }

            var lastReceiver = GetField<EntityComponent>(workbench, "lastReceiver");
            targetHpBeforeSkill = lastReceiver ? lastReceiver.GetAttributeFloat("chp") : 0f;
            castStartedGameTime = Time.time;
            phaseDeadlineRealtime = EditorApplication.timeSinceStartup + Math.Max(15.0, currentPlayWindowSeconds * 3.0);
            phase = Phase.WaitingForPlayWindow;
        }

        private static void TickWaitingForPlayWindow()
        {
            var skill = skills[currentIndex];
            if (Time.time - castStartedGameTime < currentPlayWindowSeconds)
            {
                if (EditorApplication.timeSinceStartup > phaseDeadlineRealtime)
                {
                    RecordSkillFailure(skill, "技能播放窗口推进超时（Time.time 未正常前进）。");
                    AdvanceNextSkill();
                }
                return;
            }

            var skillErrors = new List<string>();
            for (int i = errorIndexBeforeSkill; i < capturedRuntimeErrors.Count; i++)
                skillErrors.Add(capturedRuntimeErrors[i]);

            int totalClipsNow = SkillClipPlayer.TotalPlayedCount + SkillClipPlayer.TotalSkippedCount;
            int playedClipsDelta = SkillClipPlayer.TotalPlayedCount - clipsPlayedBeforeSkill;
            int totalClipsDelta = totalClipsNow - clipsBeforeSkill;
            int soundsDelta = (SkillSoundPlayback.TotalPlayedCount + SkillSoundPlayback.TotalSkippedCount) - soundsBeforeSkill;

            if (HasRootAnimationClipMotion(skill) && totalClipsDelta <= 0)
                skillErrors.Add($"技能配置了 AnimationClip 动作绑定，但异步试放期间 SkillClipPlayer 未播放任何动作片段（playedDelta={playedClipsDelta}）。");

            if (skillErrors.Count > 0)
            {
                RecordSkillFailure(skill, string.Join(" | ", skillErrors));
                AdvanceNextSkill();
                return;
            }

            var trace = GetField<SkillCastTrace>(workbench, "timelineTrial");
            var lastCaster = GetField<EntityComponent>(workbench, "lastCaster");
            var lastReceiver = GetField<EntityComponent>(workbench, "lastReceiver");
            float hpAfter = lastReceiver ? lastReceiver.GetAttributeFloat("chp") : 0f;
            float hpLoss = Mathf.Max(0f, targetHpBeforeSkill - hpAfter);
            int markCount = trace?.Marks?.Count ?? 0;
            string direction = skill.previewAsOpponent ? "Enemy->Hero" : "Hero->Enemy";

            passedSkillCount++;
            string summary = $"[{currentIndex + 1}/{skills.Length}] PASS {skill.name} ({direction}, asyncClips={playedClipsDelta}, sounds={soundsDelta}, marks={markCount}, hpLoss={hpLoss:0.##})";
            skillSummaries.Add(summary);
            Debug.Log("[ASYNC-ALL] " + summary);

            AdvanceNextSkill();
        }

        private static void RecordSkillFailure(GraphObject skill, string reason)
        {
            string msg = $"[{currentIndex + 1}/{skills.Length}] FAIL {(skill ? skill.name : "<null>")} -> {reason}";
            failures.Add(msg);
            Debug.LogError("[ASYNC-ALL] " + msg);
        }

        private static void AdvanceNextSkill()
        {
            currentIndex++;
            phase = currentIndex < skills.Length ? Phase.StartSkill : Phase.NaturalDrain;
            if (phase == Phase.NaturalDrain)
                BeginNaturalDrain();
        }

        private static void BeginNaturalDrain()
        {
            if (progressId >= 0 && Progress.Exists(progressId))
                Progress.Report(progressId, 0.96f, "等待所有异步特效、音效与动作自然结束并校验 RefCount == 0…");

            phaseDeadlineRealtime = EditorApplication.timeSinceStartup + 15.0;
            phase = Phase.NaturalDrain;
        }

        private static void TickNaturalDrain()
        {
            var scene = SceneManager.GetActiveScene();
            bool anyClipBusy = UnityEngine.Object.FindObjectsOfType<SkillClipPlayer>(true)
                .Any(p => p && (p.enabled || p.IsLoadingClip));
            int activeWorldFx = SkillWorldEffectPlayback.ActiveNodeCount(scene);
            int activeSounds = SkillSoundPlayback.ActiveNodeCount(scene);
            bool anyTimedSlotBusy = UnityEngine.Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true)
                .Any(s => s && !s.IsDisposed && s.gameObject.name != PersistentEnemyModelSlotName && !s.gameObject.name.StartsWith("Buff_", StringComparison.Ordinal));
            int pendingAsync = PendingAsyncTargetCount();

            if (anyClipBusy || activeWorldFx > 0 || activeSounds > 0 || anyTimedSlotBusy || pendingAsync > 0)
            {
                if (EditorApplication.timeSinceStartup <= phaseDeadlineRealtime)
                    return;

                failures.Add(
                    $"自然排空超时：clipBusy={anyClipBusy}, worldFx={activeWorldFx}, sounds={activeSounds}, timedSlotBusy={anyTimedSlotBusy}, pendingAsync={pendingAsync}");
            }

            // Now clear persistent preview enemy model slot and reset trial containers for global RefCount == 0 audit.
            if (workbench)
                SetField(workbench, "activeTrialModelPath", "");

            if (monster)
            {
                monster.ClearModelPrefab();
                var profile = GameSkillPaths.Current;
                var birdModel = !string.IsNullOrEmpty(profile?.enemyVisual) ? monster.transform.Find(profile.enemyVisual) : null;
                if (birdModel) birdModel.gameObject.SetActive(true);
            }
            if (hero)
                hero.ClearModelPrefab();

            if (hero && monster)
            {
                SkillPreviewTrial.BeginQuickPreview(hero, monster);
                if (hero.TryGetComponent<SkillPreviewTrial>(out var trial))
                {
                    var spawnedField = typeof(SkillPreviewTrial).GetField("spawned", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (spawnedField?.GetValue(trial) is IEnumerable<GameObject> spawnedSet)
                    {
                        foreach (var obj in spawnedSet.ToArray())
                        {
                            if (!obj) continue;
                            obj.SetActive(false);
                            UnityEngine.Object.Destroy(obj);
                        }
                    }
                }
            }

            SkillBundleMotionPreview.EndTrial();
            cleanupTargetFrame = Time.frameCount + 2;
            phase = Phase.WaitingForDestroyFrames;
        }

        private static void TickAuditingRefCounts()
        {
            int pendingAsync = PendingAsyncTargetCount();
            if (pendingAsync != 0)
                failures.Add($"清理后仍残留未完成的异步加载节点：PendingAsyncTargetCount={pendingAsync}");

            var remainingSlots = UnityEngine.Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true)
                .Where(s => s && !s.IsDisposed)
                .Select(s => s.gameObject.name)
                .ToArray();
            if (remainingSlots.Length > 0)
                failures.Add($"清理后仍残留 SkillOwnedPrefabSlot（{remainingSlots.Length}）：{string.Join(", ", remainingSlots)}");

            foreach (var loader in UnityEngine.Object.FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                if (!loader) continue;
                int mapCount = LoaderEntryCount(loader);
                if (mapCount != 0)
                    failures.Add($"宿主 {loader.gameObject.name} 的 BaseResLoader.m_ResMap 未归零（残留 {mapCount} 项）");
            }

            int auditedCount = 0;
            var leakedAssets = new List<string>();
            foreach (string path in presentationAssetPaths.OrderBy(p => p, StringComparer.Ordinal))
            {
                var asset = LoadMainOrTypedAsset(path);
                if (!asset) continue;
                auditedCount++;
                var cache = AssetCacheManager.Instance.FindOrgObjCache(asset);
                if (cache != null && cache.RefCount != 0)
                    leakedAssets.Add($"{path} (RefCount={cache.RefCount})");
            }

            if (leakedAssets.Count > 0)
                failures.Add($"发现表现资源 AssetCache.RefCount 未归零（{leakedAssets.Count} 项）：\n" + string.Join("\n", leakedAssets));

            if (capturedRuntimeErrors.Count > 0 && failures.Count == 0)
                failures.Add("运行期间捕获到错误日志：\n" + string.Join("\n", capturedRuntimeErrors));

            bool ok = failures.Count == 0 && passedSkillCount == skills.Length;
            int totalClipsPlayed = SkillClipPlayer.TotalPlayedCount;
            int totalClipsSkipped = SkillClipPlayer.TotalSkippedCount;
            int totalSoundsPlayed = SkillSoundPlayback.TotalPlayedCount;

            if (ok)
            {
                Debug.Log(
                    $"ALL_SKILLS_ASYNC_REGRESSION PASS skills={passedSkillCount}/{skills.Length} " +
                    $"clipsPlayed={totalClipsPlayed} clipsSkipped={totalClipsSkipped} soundsPlayed={totalSoundsPlayed} " +
                    $"auditedAssets={auditedCount} leakedRefCounts=0 pendingAsync=0 loaderMaps=0");
            }
            else
            {
                Debug.LogError(
                    $"ALL_SKILLS_ASYNC_REGRESSION FAIL passed={passedSkillCount}/{skills.Length} failures={failures.Count}\n" +
                    string.Join("\n", failures));
            }

            CompleteRun(ok, auditedCount, totalClipsPlayed, totalSoundsPlayed);
        }

        private static void CompleteRun(bool succeeded, int auditedAssets = 0, int totalClipsPlayed = 0, int totalSoundsPlayed = 0)
        {
            int totalSkills = skills?.Length ?? 0;
            int passed = passedSkillCount;
            string failureSummary = failures.Count > 0
                ? string.Join("\n", failures.Take(8))
                : "";

            if (progressId >= 0 && Progress.Exists(progressId))
            {
                Progress.Finish(progressId, succeeded ? Progress.Status.Succeeded : Progress.Status.Failed);
                progressId = -1;
            }

            bool batch = isBatchRun || Application.isBatchMode;
            bool exitPlayMode = !batch && startedFromEditMode && EditorApplication.isPlaying;
            TeardownRuntimeHooks();

            if (batch)
            {
                EditorApplication.Exit(succeeded ? 0 : 1);
                return;
            }

            string title = succeeded ? "异步加载全技能验证通过" : "异步加载全技能验证发现问题";
            string body = succeeded
                ? $"全部战斗技能异步加载与释放验证通过！\n\n" +
                  $"• 通过技能数：{passed} / {totalSkills}\n" +
                  $"• 加载器：NsLibSkillAssetLoader（Async 异步模式）\n" +
                  $"• 异步播放 AnimationClip 次数：{totalClipsPlayed}\n" +
                  $"• 异步播放音效次数：{totalSoundsPlayed}\n" +
                  $"• 核验表现资产数：{auditedAssets}（全部 RefCount == 0）\n" +
                  $"• 宿主 m_ResMap / PendingAsync 残留：0"
                : $"通过技能数：{passed} / {totalSkills}\n\n问题摘要：\n{failureSummary}\n\n详情请查看 Console 日志。";

            if (exitPlayMode)
            {
                SessionState.SetString(PendingDialogTitleKey, title);
                SessionState.SetString(PendingDialogBodyKey, body);
                EditorApplication.isPlaying = false;
            }
            else
            {
                EditorUtility.DisplayDialog(title, body, "确定");
            }
        }

        private static void TeardownRuntimeHooks()
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLogMessageReceived;
            GameSkillPaths.SetPresentationLoadModeOverride(null);
            Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;

            if (hasSavedWorkbenchMotion && workbench)
            {
                SetField(workbench, "useOriginalPreviewMotion", savedUseOriginalMotion);
                hasSavedWorkbenchMotion = false;
            }

            if (progressId >= 0 && Progress.Exists(progressId))
            {
                Progress.Remove(progressId);
                progressId = -1;
            }

            phase = Phase.Idle;
        }

        private static int ResolveValidSkillLevel(GraphObject skill)
        {
            if (!skill || skill.RootSet?.Actions == null) return 1;
            var tables = skill.RootSet.Actions
                .Where(a => a != null && a.ClassName == "FormulaImpact" && a.calculation?.levels != null)
                .Select(a => a.calculation.levels)
                .Distinct()
                .ToArray();
            if (tables.Length == 0 || tables.All(t => t.rows.Any(r => r.level == 1)))
                return 1;
            foreach (var row in tables[0].rows)
            {
                if (tables.All(t => t.rows.Any(r => r.level == row.level)))
                    return Mathf.Max(1, row.level);
            }
            return 1;
        }

        private static float ComputeSkillPlayWindow(GraphObject skill)
        {
            if (!skill || skill.RootSet?.Actions == null)
                return 1.8f;

            var original = skill as OriginalSkillGraph;
            float maxActionSpan = 0f;
            float maxClipEnd = 0f;
            bool hasProjectile = false;

            foreach (var action in skill.RootSet.Actions)
            {
                if (action == null) continue;
                float extra = action.Type == ActionType.Multiple_Time
                    ? Mathf.Max(0, action.Count - 1) * Mathf.Max(0f, action.Interval)
                    : action.Type == ActionType.For_X_Seconds
                        ? Mathf.Max(0f, action.KeepTime)
                        : 0f;
                float actionEnd = Mathf.Max(0f, action.WaitTime) + extra;
                if (actionEnd > maxActionSpan)
                    maxActionSpan = actionEnd;

                if (SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action))
                    hasProjectile = true;

                if (SkillMotion.UsesBinding(action) && skill.RootSet.outputPort.Count > 0 &&
                    skill.RootSet.outputPort[0].uid.Contains(action.Uid + "#0"))
                {
                    var motion = SkillMotion.For(action, original);
                    if (motion.source == SkillMotion.Source.AnimationClip && motion.clipBinding != null)
                    {
                        float clipEnd = Mathf.Max(0f, action.WaitTime) + Mathf.Max(0f, motion.clipBinding.clipLength);
                        if (clipEnd > maxClipEnd)
                            maxClipEnd = clipEnd;
                    }
                }
            }

            float flightAllowance = hasProjectile ? 0.95f : 0.65f;
            return Mathf.Clamp(Mathf.Max(maxActionSpan + flightAllowance, maxClipEnd + 0.25f), 1.4f, 4.9f);
        }

        private static bool HasRootAnimationClipMotion(GraphObject skill)
        {
            if (!skill || skill.RootSet?.Actions == null || skill.RootSet.outputPort.Count == 0)
                return false;
            var rootLinks = skill.RootSet.outputPort[0].uid;
            var original = skill as OriginalSkillGraph;
            foreach (var action in skill.RootSet.Actions)
            {
                if (action == null || !SkillMotion.UsesBinding(action)) continue;
                if (!rootLinks.Contains(action.Uid + "#0")) continue;
                if (action.inputPort.Count > 2 && action.inputPort[2].uid.Count > 0) continue; // Conditional motion may legitimately skip.
                var motion = SkillMotion.For(action, original);
                if (motion.source == SkillMotion.Source.AnimationClip && motion.clipBinding != null && motion.clipBinding.HasValue)
                    return true;
            }
            return false;
        }

        private static HashSet<string> CollectAllPresentationPaths(IEnumerable<GraphObject> combatSkills)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddPath(string rawPath)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) return;
                string normalized = rawPath.Replace('\\', '/');
                if (normalized.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
                    normalized = "Assets/" + normalized;
                if (normalized.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase))
                    paths.Add(normalized);
            }

            void AddProjectile(SkillProjectile shot)
            {
                if (shot == null) return;
                AddPath(shot.prefabBinding?.path);
                AddPath(shot.trailBinding?.path);
                AddPath(shot.impactBinding?.path);
            }

            foreach (var skill in combatSkills)
            {
                if (!skill) continue;
                if (skill is OriginalSkillGraph original)
                {
                    AddPath(original.castMotionBinding?.path);
                    AddPath(original.castEffectBinding?.path);
                    AddPath(original.weaponEffectBinding?.path);
                    AddPath(original.projectileBinding?.path);
                    AddPath(original.tailBinding?.path);
                    AddPath(original.impactBinding?.path);
                    AddPath(original.previewEnemyBinding?.path);
                    if (original.effects != null)
                    {
                        foreach (var cue in original.effects)
                            AddPath(cue?.prefabBinding?.path);
                    }
                }

                if (skill.RootSet?.Actions == null) continue;
                foreach (var action in skill.RootSet.Actions)
                {
                    if (action == null) continue;
                    AddPath(action.motion?.clipBinding?.path);
                    AddPath(action.visualEffect?.prefabBinding?.path);
                    AddPath(action.prefabBinding?.path);
                    AddPath(action.audioBinding?.path);
                    if (action.projectileSnap)
                        AddProjectile(action.projectileSnap.settings);
                    else
                        AddProjectile(action.projectile);
                    AddProjectile(action.projectileOverrides);
                }
            }

            var profile = GameSkillPaths.Current;
            if (profile)
            {
                foreach (string guid in GameSkillPaths.Find("t:SkillLibraryCharacter", profile.roleFolder))
                {
                    var role = AssetDatabase.LoadAssetAtPath<SkillLibraryCharacter>(AssetDatabase.GUIDToAssetPath(guid));
                    if (role) AddPath(role.enemyPreviewModelBinding?.path);
                }

                foreach (string guid in AssetDatabase.FindAssets("t:OverTimeEffectObject", new[] { "Assets/Resources" }))
                {
                    var db = AssetDatabase.LoadAssetAtPath<OverTimeEffectObject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!db) continue;
                    foreach (var effect in db.overTimeEffects)
                    {
                        var vfx = effect?.FindCustomField("vfx");
                        if (vfx != null && vfx.loadMethod != LoadMethod.DirectReference)
                            AddPath(vfx.loadPath);
                    }
                }
            }

            return paths;
        }

        private static UnityEngine.Object LoadMainOrTypedAsset(string projectPath)
        {
            string ext = Path.GetExtension(projectPath);
            if (ext.Equals(".anim", StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<AnimationClip>(projectPath);
            if (ext.Equals(".prefab", StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<GameObject>(projectPath);
            if (ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<AudioClip>(projectPath);
            return AssetDatabase.LoadMainAssetAtPath(projectPath);
        }

        private static int LoaderEntryCount(BaseResLoader loader)
        {
            if (!loader) return 0;
            var field = typeof(BaseResLoader).GetField("m_ResMap", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new InvalidOperationException("BaseResLoader.m_ResMap 反射失败。");
            return (field.GetValue(loader) as ICollection)?.Count ?? 0;
        }

        private static int PendingAsyncTargetCount()
        {
            var field = typeof(BaseResLoaderAsyncMono).GetField("m_LoadingList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new InvalidOperationException("BaseResLoaderAsyncMono.m_LoadingList 反射失败。");
            int total = 0;
            foreach (var loader in UnityEngine.Object.FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                if (loader && field.GetValue(loader) is ICollection list)
                    total += list.Count;
            }
            return total;
        }

        private static T GetField<T>(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null) throw new MissingFieldException(target.GetType().FullName, name);
            return (T)field.GetValue(target);
        }

        private static void SetField<T>(object target, string name, T value)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null) throw new MissingFieldException(target.GetType().FullName, name);
            field.SetValue(target, value);
        }
    }
}
