using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WhiteFog.Tests
{
    /// <summary>
    /// Phase 1 Dual-Backend (LegacyCoroutine vs CoroutineFreeScheduler) A/B parity,
    /// deterministic CombatClock manual stepping, and mid-flight destruction safety regression suite.
    /// Run in an isolated mirror project copy.
    /// </summary>
    public static class SchedulerParityRegression
    {
        private const string Session = "WhiteFog.Tests.SchedulerParity";
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode required.");
            SkillAnimationClipField.SyncAllBindings(saveImmediately: true);
            string path = AssetDatabase.GUIDToAssetPath(
                AssetDatabase.CreateFolder("Assets/Resources", "SchedulerFixture" + Guid.NewGuid().ToString("N")));
            try
            {
                string source = RegressionArguments.Get("-regressionSkill");
                Require(!string.IsNullOrEmpty(source), "Missing -regressionSkill argument.");
                Require(AssetDatabase.CopyAsset(source, path + "/RefSkill.asset"), "Copy reference skill");
                var refSkill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/RefSkill.asset");
                Require(refSkill != null, "Failed to load copied reference skill.");

                // Build a pure Phase-1 composite skill (zero projectiles, exercising ActionCo Multiple_Time + For_X_Seconds,
                // ScheduleReleases, multi-segment Direct & Traced Sword SkillImpact Strike, pre-delay, and Signal/Pulse).
                var phase1Skill = Object.Instantiate(refSkill);
                phase1Skill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                AssetDatabase.CreateAsset(phase1Skill, path + "/Phase1Composite.asset");

                // Branch A: SelectTarget (Multiple_Time: delay=0.06s, count=3, interval=0.14s)
                // -> Direct multi-segment SkillImpact (wait=0.03s, preDelay=0.04s, count=2, interval=0.05s, amount=6 per seg => 3 * 2 * 6 = 36)
                var selector = SkillWorkbench.AddConfiguredAction(phase1Skill.RootSet, "SelectTarget", 0, .06f);
                selector.Type = ActionType.Multiple_Time;
                selector.Count = 3;
                selector.Interval = .14f;
                selector.selectionRules = new SkillTargetSelection { sceneEnemies = true, maxTargets = 4 };

                var directImpact = SkillWorkbench.AddConfiguredAction(phase1Skill.RootSet, "SkillImpact", 0, .03f, selector);
                directImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
                directImpact.FloatValues[5] = .04f; // pre-settlement delay
                directImpact.Type = ActionType.Multiple_Time;
                directImpact.Count = 2;
                directImpact.Interval = .05f;
                phase1Skill.RootSet.Variables.Last().Constant = 6f;
                SkillWorkbench.BindEntityRole(phase1Skill.RootSet, directImpact, 1, EntityType.Dealer);
                SkillWorkbench.BindEntityRole(phase1Skill.RootSet, directImpact, 2, EntityType.Target);

                // Branch B: For_X_Seconds AttributeChange (delay=0.05s, keepTime=0.20s, interval=0.10s => 3 ticks * 4 = 12)
                var dotAttr = SkillWorkbench.AddConfiguredAction(phase1Skill.RootSet, "AttributeChange", 0, .05f);
                dotAttr.Type = ActionType.For_X_Seconds;
                dotAttr.KeepTime = .20f;
                dotAttr.Interval = .10f;
                dotAttr.StringValues[0] = "chp";
                dotAttr.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                phase1Skill.RootSet.Variables.Last().Constant = 4f;
                SkillWorkbench.BindEntityRole(phase1Skill.RootSet, dotAttr, 1, EntityType.Target);

                // Branch C: Traced Sword Flight SkillImpact (wait=0.08s, speed=18, arc=0.35, amount=9 => exercises nested Flight IEnumerator inside RoutineStepperTask)
                var swordImpact = SkillWorkbench.AddConfiguredAction(phase1Skill.RootSet, "SkillImpact", 0, .08f);
                swordImpact.IntValues[0] = (int)SkillPlayback.Style.Sword;
                swordImpact.FloatValues[1] = 18f; // speed
                swordImpact.FloatValues[2] = .35f; // arc
                phase1Skill.RootSet.Variables.Last().Constant = 9f;
                SkillWorkbench.BindEntityRole(phase1Skill.RootSet, swordImpact, 1, EntityType.Dealer);
                SkillWorkbench.BindEntityRole(phase1Skill.RootSet, swordImpact, 2, EntityType.Target);

                EditorUtility.SetDirty(phase1Skill);
                AssetDatabase.SaveAssets();

                EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(GameSkillPaths.Current.previewScene));
                SessionState.SetString(Session, path);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Finish(path, 1);
            }
        }

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            if (Application.isBatchMode)
            {
                EditorApplication.playModeStateChanged += next =>
                {
                    if (next == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(Session, "").Length > 0)
                        CheckPlay();
                    if (next == PlayModeStateChange.EnteredEditMode && SessionState.GetString(Session + ".cleanup", "").Length > 0)
                        EditorApplication.delayCall += () =>
                            Finish(SessionState.GetString(Session + ".cleanup", ""), SessionState.GetInt(Session + ".result", 1));
                };
            }
        }

        private static void Finish(string path, int result)
        {
            GameSkillPaths.SetScheduleModeOverride(null);
            CombatClock.EndManualClock();
            Time.captureFramerate = 0;

            if (Application.isPlaying)
            {
                SessionState.SetString(Session + ".cleanup", path);
                SessionState.SetInt(Session + ".result", result);
                EditorApplication.ExitPlaymode();
                return;
            }
            const string prefix = "Assets/Resources/SchedulerFixture";
            if (!path.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(path.Substring(prefix.Length), "N", out _) ||
                !AssetDatabase.DeleteAsset(path))
            {
                result = 1;
            }
            SessionState.EraseString(Session + ".cleanup");
            EditorApplication.Exit(result);
        }

        private static async Task Wait(float duration)
        {
            float end = Time.time + duration;
            double deadline = EditorApplication.timeSinceStartup + 30d;
            while (Time.time < end)
            {
                Require(EditorApplication.timeSinceStartup < deadline, "Play clock stalled");
                await Task.Yield();
            }
        }

        private sealed class DummyOwner : MonoBehaviour { }

        private static async void CheckPlay()
        {
            string path = SessionState.GetString(Session, "");
            SessionState.EraseString(Session);
            try
            {
                await Wait(.2f);
                Time.captureFramerate = 60;

                // ---------------------------------------------------------------------------
                // 1. Deterministic Manual CombatClock + Min-Heap FIFO & Next-Frame Boundary
                // ---------------------------------------------------------------------------
                VerifyManualClockAndMinHeapTimers();

                // Prepare Quick Preview scene & actors
                var refSkill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/RefSkill.asset");
                var phase1Skill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(path + "/Phase1Composite.asset");
                SkillWorkbench.Open(phase1Skill);
                var workbench = EditorWindow.GetWindow<SkillWorkbench>();
                var so = new SerializedObject(workbench);
                so.FindProperty("previewMode").intValue = 0;
                so.FindProperty("previewTargetPair").boolValue = false;
                so.FindProperty("demoRange").floatValue = 6f;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Kick one initial quick preview to spawn hero & enemy actors cleanly
                workbench.QueueDemoPreview();
                await Wait(1.4f);

                var actors = Object.FindObjectsOfType<EntityComponent>();
                var hero = actors.First(a => a.uid == GameSkillPaths.Current.friendlyUid);
                var enemy = actors.First(a => a.uid == GameSkillPaths.Current.enemyUid);
                foreach (var other in actors.Where(a => a != enemy && a.uid == enemy.uid))
                    other.gameObject.SetActive(false);

                // ---------------------------------------------------------------------------
                // 2. Phase 1 Composite Skill Same-Seed A/B Parity & Zero-Coroutine Counter Gate
                // ---------------------------------------------------------------------------
                var legacyRun = await RunSkillCast(phase1Skill, hero, enemy, SkillScheduleMode.LegacyCoroutine,
                    seed: 20261207u, interruptAfter: -1f);
                var schedRun = await RunSkillCast(phase1Skill, hero, enemy, SkillScheduleMode.CoroutineFreeScheduler,
                    seed: 20261207u, interruptAfter: -1f);

                Debug.Log($"SCHEDULER_PARITY phase1 legacy=({legacyRun.summary}) sched=({schedRun.summary})");
                Require(legacyRun.scheduledLaunches == 0 && legacyRun.legacyLaunches > 0,
                    $"LegacyCoroutine mode should only launch coroutines, got legacy={legacyRun.legacyLaunches}, sched={legacyRun.scheduledLaunches}");
                Require(schedRun.legacyLaunches == 0 && schedRun.scheduledLaunches > 0,
                    $"CoroutineFreeScheduler Phase-1 skill must launch ZERO Unity coroutines, got legacy={schedRun.legacyLaunches}, sched={schedRun.scheduledLaunches}");
                Require(Mathf.Abs(legacyRun.hpLoss - 57f) < .001f,
                    $"Expected 57 total HP loss (36 + 12 + 9), got legacy={legacyRun.hpLoss}");
                Require(Mathf.Abs(legacyRun.hpLoss - schedRun.hpLoss) < .001f,
                    $"A/B HP loss mismatch: legacy={legacyRun.hpLoss} vs sched={schedRun.hpLoss}");
                Require(legacyRun.traceSignature == schedRun.traceSignature,
                    $"A/B SkillCastTrace event sequence mismatch:\n  legacy: {legacyRun.traceSignature}\n  sched : {schedRun.traceSignature}");

                // ---------------------------------------------------------------------------
                // 3. Mid-Cast Interruption A/B Parity
                // ---------------------------------------------------------------------------
                var legacyInt = await RunSkillCast(phase1Skill, hero, enemy, SkillScheduleMode.LegacyCoroutine,
                    seed: 20261208u, interruptAfter: .18f);
                var schedInt = await RunSkillCast(phase1Skill, hero, enemy, SkillScheduleMode.CoroutineFreeScheduler,
                    seed: 20261208u, interruptAfter: .18f);

                Debug.Log($"SCHEDULER_PARITY interrupted legacyLoss={legacyInt.hpLoss} schedLoss={schedInt.hpLoss}");
                Require(schedInt.legacyLaunches == 0, "Interrupted Phase-1 cast unexpectedly launched legacy coroutines");
                Require(legacyInt.hpLoss < 57f && legacyInt.hpLoss > 0f,
                    $"Interrupt timing did not land mid-cast: loss={legacyInt.hpLoss}");
                Require(Mathf.Abs(legacyInt.hpLoss - schedInt.hpLoss) < .001f,
                    $"Interrupted A/B HP loss mismatch: legacy={legacyInt.hpLoss} vs sched={schedInt.hpLoss}");
                Require(legacyInt.traceSignature == schedInt.traceSignature,
                    $"Interrupted A/B trace mismatch:\n  legacy: {legacyInt.traceSignature}\n  sched : {schedInt.traceSignature}");

                // ---------------------------------------------------------------------------
                // 4. EntityComponent Move (FixedUpdate + interruptOnMove), Rotate, Scale & CombatDamage.SetEnable
                // ---------------------------------------------------------------------------
                await VerifyEntityMotionAndCombatDamageParity(hero);

                // ---------------------------------------------------------------------------
                // 5. Mid-Execution Destroy / SetActive(false) / ClearScene Cleanup Guarantees
                // ---------------------------------------------------------------------------
                await VerifyDestructionAndCleanupGuarantees(hero.gameObject.scene);

                // ---------------------------------------------------------------------------
                // 6. Real Reference Skill (Full Phase 1 + Phase 2 Zero-Coroutine Projectile Flight) A/B Parity
                // ---------------------------------------------------------------------------
                var refLegacy = await RunSkillCast(refSkill, hero, enemy, SkillScheduleMode.LegacyCoroutine,
                    seed: 990109u, interruptAfter: -1f);
                var refSched = await RunSkillCast(refSkill, hero, enemy, SkillScheduleMode.CoroutineFreeScheduler,
                    seed: 990109u, interruptAfter: -1f);

                Debug.Log($"SCHEDULER_PARITY refSkill legacy=({refLegacy.summary}) sched=({refSched.summary})");
                Require(refSched.legacyLaunches == 0 && refSched.scheduledLaunches > 0,
                    $"Full CoroutineFreeScheduler projectile skill must launch ZERO Unity coroutines, got legacy={refSched.legacyLaunches}, sched={refSched.scheduledLaunches}");
                Require(refLegacy.hpLoss > 0f && Mathf.Abs(refLegacy.hpLoss - refSched.hpLoss) < .001f,
                    $"Reference skill A/B HP loss mismatch: legacy={refLegacy.hpLoss} vs sched={refSched.hpLoss}");
                Require(refLegacy.traceSignature == refSched.traceSignature,
                    $"Reference skill A/B trace mismatch:\n  legacy: {refLegacy.traceSignature}\n  sched : {refSched.traceSignature}");

                GameSkillPaths.SetScheduleModeOverride(null);
                Debug.Log("SCHEDULER_PARITY PASS");
                Finish(path, 0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Finish(path, 1);
            }
        }

        private static void VerifyManualClockAndMinHeapTimers()
        {
            var hostGo = new GameObject("ManualClockTimerHost");
            var owner = hostGo.AddComponent<DummyOwner>();
            var busyHost = hostGo.AddComponent<SkillPlayback>();
            var scheduler = SkillScheduler.ForOwner(owner);
            var order = new List<string>();

            try
            {
                GameSkillPaths.SetScheduleModeOverride(SkillScheduleMode.CoroutineFreeScheduler);
                CombatClock.BeginManualClock(startNow: 10.0, startFrame: 100);

                ulong tCancel = SkillScheduler.ScheduleDelayCallback(owner, 0.20f, () => order.Add("cancel-me"), busyHost);
                SkillScheduler.ScheduleDelayCallback(owner, 0.10f, () => order.Add("100ms-A"), busyHost);
                SkillScheduler.ScheduleDelayCallback(owner, 0.00f, () => order.Add("0ms-A"), busyHost);
                SkillScheduler.ScheduleDelayCallback(owner, 0.10f, () => order.Add("100ms-B"), busyHost);
                SkillScheduler.ScheduleDelayCallback(owner, 0.00f, () => order.Add("0ms-B"), busyHost);

                Require(busyHost.Busy, "BusyHost must be marked Busy while scheduled timers are pending.");

                // Same-frame StepUpdateFrame MUST NOT fire 0ms timers (next-frame boundary)!
                scheduler.StepUpdateFrame();
                Require(order.Count == 0, "0ms timer violated next-frame boundary and fired on enqueue frame!");

                // Next frame (+0.02s -> t=10.02, frame=101): 0ms-A and 0ms-B must fire in exact FIFO order.
                CombatClock.AdvanceManualFrame(0.02f);
                scheduler.StepUpdateFrame();
                Require( string.Join(",", order) == "0ms-A,0ms-B",
                    "Expected FIFO 0ms-A,0ms-B on frame 101, got: " + string.Join(",", order));

                // Cancel the 0.20s timer early.
                Require(SkillScheduler.CancelTimer(hostGo.scene, tCancel), "CancelTimer failed to find active timer.");

                // Advance to t=10.10 (frame=105): 100ms-A and 100ms-B must fire in exact FIFO order, and Busy must drop to false!
                for (int k = 0; k < 4; k++)
                {
                    CombatClock.AdvanceManualFrame(0.0201f);
                    scheduler.StepUpdateFrame();
                }
                Require(string.Join(",", order) == "0ms-A,0ms-B,100ms-A,100ms-B",
                    "Expected FIFO 100ms-A,100ms-B, got: " + string.Join(",", order));
                Require(!busyHost.Busy, "BusyHost remained Busy after all remaining timers fired or were cancelled!");

                // Advance past 0.25s to confirm cancelled timer never fires.
                for (int k = 0; k < 8; k++)
                {
                    CombatClock.AdvanceManualFrame(0.02f);
                    scheduler.StepUpdateFrame();
                }
                Require(order.Count == 4, "Cancelled timer unexpectedly fired!");
                Debug.Log("SCHEDULER_PARITY manualClock+minHeap FIFO verified");
            }
            finally
            {
                CombatClock.EndManualClock();
                SkillScheduler.ClearScene(hostGo.scene);
                Object.Destroy(hostGo);
            }
        }

        private struct CastResult
        {
            public float hpLoss;
            public int legacyLaunches;
            public int scheduledLaunches;
            public string traceSignature;
            public string summary;
        }

        private static async Task<CastResult> RunSkillCast(OriginalSkillGraph skill, EntityComponent hero, EntityComponent enemy,
            SkillScheduleMode mode, uint seed, float interruptAfter)
        {
            GameSkillPaths.SetScheduleModeOverride(mode);
            var templates = GameManager.EntityManagerData.EntityData.EntityList;
            var heroTpl = templates.Find(t => t.uid == hero.uid);
            var enemyTpl = templates.Find(t => t.uid == enemy.uid);

            SkillPreviewTrial.BeginQuickPreview(hero, enemy, heroTpl, enemyTpl);
            CombatRandom.BeginBattle(seed);
            hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            enemy.SetPosition(Vector3.forward * 4f, false);
            enemy.SetAttributeValue("hp", 5000f);
            enemy.SetAttributeValue("chp", 5000f);
            Physics.SyncTransforms();

            skill.InvalidateCompiledGraph();
            SkillPlayback.ResetDiagnosticCounters();
            SkillScheduler.ResetDiagnosticCounters();

            float hpBefore = enemy.GetAttributeFloat("chp");
            var trace = new SkillCastTrace();
            var hostGo = new GameObject($"ParityCast_{skill.name}_{mode}");
            var hostCast = hostGo.AddComponent<CombatDamage>();
            hostCast.enabled = false;
            hostCast.PhysicsDetection = false;
            hostCast.mGraph = skill;
            hostCast.Init();
            var playback = SkillPlayback.On(hostCast);
            playback.RetireAfter(.25f);

            Require(hostCast.TryCastSkill(hero.mData, enemy.mData, null, null, trace), $"Cast rejected for {skill.name} under {mode}");
            float totalWait = Mathf.Max(1.6f, SkillPlayback.EstimateMaxChainSeconds(skill.RootSet) + 1.2f);
            if (interruptAfter > 0f)
            {
                await Wait(interruptAfter);
                hero.InterruptCast();
                await Wait(Mathf.Max(.8f, totalWait - interruptAfter));
            }
            else
            {
                await Wait(totalWait);
            }

            // Wait briefly for RetireAfter + Busy drop to destroy hostGo and drain scene ProjectileHost
            var projHost = playback ? playback.ProjectileHost() : null;
            float retireDeadline = Time.time + 2.0f;
            while ((hostGo != null || (projHost != null && projHost.Busy)) && Time.time < retireDeadline)
                await Task.Yield();
            Require(hostGo == null, $"Cast host did not retire cleanly under {mode} (Busy stuck!)");
            Require(projHost == null || !projHost.Busy, $"Scene ProjectileHost remained Busy after flight ended under {mode}!");

            float hpLoss = hpBefore - enemy.GetAttributeFloat("chp");
            int legacyCount = SkillPlayback.LegacyCoroutineLaunchCount;
            int schedCount = SkillScheduler.ScheduledLaunchCount;

            string sig = string.Join("|", trace.Marks
                .Where(m => m.kind == SkillCastTrace.Event.Contact || m.kind == SkillCastTrace.Event.HealthLoss)
                .Select(m => $"{m.kind}:{m.node}#{m.segment}:{m.loss:F2}"));

            return new CastResult
            {
                hpLoss = hpLoss,
                legacyLaunches = legacyCount,
                scheduledLaunches = schedCount,
                traceSignature = sig,
                summary = $"loss={hpLoss:F2}, legacy={legacyCount}, sched={schedCount}, marks={trace.Marks.Count}"
            };
        }

        private static async Task VerifyEntityMotionAndCombatDamageParity(EntityComponent hero)
        {
            Vector3 savedPos = hero.transform.position;
            Quaternion savedRot = hero.transform.rotation;
            Vector3 savedScale = hero.transform.localScale;
            Vector3 finalPosLegacy = Vector3.zero, finalPosSched = Vector3.zero;
            Vector3 finalScaleLegacy = Vector3.one, finalScaleSched = Vector3.one;
            float finalYawLegacy = 0f, finalYawSched = 0f;

            try
            {
                foreach (var mode in new[] { SkillScheduleMode.LegacyCoroutine, SkillScheduleMode.CoroutineFreeScheduler })
                {
                    GameSkillPaths.SetScheduleModeOverride(mode);
                    hero.StopAllCoroutines();
                    SkillScheduler.CancelForOwner(hero);
                    hero.transform.SetPositionAndRotation(new Vector3(10f, 0f, 10f), Quaternion.identity);
                    hero.transform.localScale = Vector3.one;
                    Physics.SyncTransforms();

                    SkillPlayback.ResetDiagnosticCounters();
                    SkillScheduler.ResetDiagnosticCounters();

                    var dmgGo = new GameObject($"DamageEnableDummy_{mode}");
                    var dmg = dmgGo.AddComponent<CombatDamage>();
                    dmg.enabled = false;
                    dmg.PhysicsDetection = false;

                    hero.Move(new Vector3(0f, 0f, 2.4f), .20f, worldSpace: true, stickToGround: false, interruptCast: true);
                    hero.Rotate(new Vector3(0f, 90f, 0f), .20f, _worldSpace: false);
                    hero.Scale(new Vector3(2f, 2f, 2f), .20f);
                    dmg.SetEnable(.15f);
                    Require(dmg.Enable, "CombatDamage.SetEnable(.15f) should set Enable=true immediately");

                    // RotateCo/ScaleCo accumulate (_timer += _duration * dt < _duration), which runs for 1.0s total.
                    await Wait(1.15f);

                    Require(!dmg.Enable, $"CombatDamage.SetEnable(.15f) did not auto-disable Enable under {mode}");
                    if (mode == SkillScheduleMode.CoroutineFreeScheduler)
                    {
                        Require(SkillPlayback.LegacyCoroutineLaunchCount == 0 && SkillScheduler.ScheduledLaunchCount >= 4,
                            $"Motion/CombatDamage under CoroutineFreeScheduler should launch 0 coroutines, got legacy={SkillPlayback.LegacyCoroutineLaunchCount}, sched={SkillScheduler.ScheduledLaunchCount}");
                    }

                    if (mode == SkillScheduleMode.LegacyCoroutine)
                    {
                        finalPosLegacy = hero.transform.position;
                        finalYawLegacy = hero.transform.eulerAngles.y;
                        finalScaleLegacy = hero.transform.localScale;
                    }
                    else
                    {
                        finalPosSched = hero.transform.position;
                        finalYawSched = hero.transform.eulerAngles.y;
                        finalScaleSched = hero.transform.localScale;
                    }

                    Object.Destroy(dmgGo);
                }
            }
            finally
            {
                hero.StopAllCoroutines();
                SkillScheduler.CancelForOwner(hero);
                hero.transform.SetPositionAndRotation(savedPos, savedRot);
                hero.transform.localScale = savedScale;
                Physics.SyncTransforms();
            }

            Debug.Log($"SCHEDULER_PARITY motion pos=({finalPosLegacy:F3} vs {finalPosSched:F3}) yaw=({finalYawLegacy:F1} vs {finalYawSched:F1}) scale=({finalScaleLegacy:F3} vs {finalScaleSched:F3})");
            Require(Vector3.Distance(finalPosLegacy, finalPosSched) < .08f,
                $"EntityComponent.Move A/B drift too large: {finalPosLegacy} vs {finalPosSched}");
            Require(Mathf.Abs(Mathf.DeltaAngle(finalYawLegacy, finalYawSched)) < 6f,
                $"EntityComponent.Rotate A/B yaw drift too large: {finalYawLegacy} vs {finalYawSched}");
            Require(Vector3.Distance(finalScaleLegacy, finalScaleSched) < .1f,
                $"EntityComponent.Scale A/B scale drift too large: {finalScaleLegacy} vs {finalScaleSched}");
        }

        private static async Task VerifyDestructionAndCleanupGuarantees(UnityEngine.SceneManagement.Scene scene)
        {
            GameSkillPaths.SetScheduleModeOverride(SkillScheduleMode.CoroutineFreeScheduler);

            // 5a. Destroying a host mid-flight with active timers + PulseTask must throw zero exceptions and clean up.
            var doomedGo = new GameObject("DoomedHost");
            var doomedOwner = doomedGo.AddComponent<DummyOwner>();
            var doomedPlayback = doomedGo.AddComponent<SkillPlayback>();
            bool firedAfterDestroy = false;
            SkillScheduler.ScheduleDelayCallback(doomedOwner, .10f, () => firedAfterDestroy = true, doomedPlayback);
            doomedPlayback.Signal(null, Vector3.zero, "护盾", 2.0f, Color.cyan);
            await Task.Yield();
            Object.Destroy(doomedGo);
            await Wait(.25f);
            Require(!firedAfterDestroy, "Callback fired after owner GameObject was destroyed!");

            // 5b. Disabling an owner while a 10-second timer holds a separate BusyHost must drop Busy on the VERY NEXT frame!
            var separateBusyGo = new GameObject("SeparateBusyHost");
            var separateBusy = separateBusyGo.AddComponent<SkillPlayback>();
            var subOwnerGo = new GameObject("DisableMeOwner");
            var subOwner = subOwnerGo.AddComponent<DummyOwner>();
            bool longTimerFired = false;
            SkillScheduler.ScheduleDelayCallback(subOwner, 10.0f, () => longTimerFired = true, separateBusy);
            Require(separateBusy.Busy, "Separate BusyHost should be Busy immediately after scheduling 10s timer");
            subOwnerGo.SetActive(false);
            await Task.Yield();
            await Task.Yield();
            Require(!separateBusy.Busy, "BusyHost stayed stuck Busy after timer owner was disabled (SetActive(false))!");
            Require(!longTimerFired, "Disabled owner timer must not fire!");
            Object.Destroy(subOwnerGo);
            Object.Destroy(separateBusyGo);

            // 5c. ClearScene immediately disposes active PulseTask LineRenderers and releases BusyHost.
            var clearHostGo = new GameObject("ClearSceneHost");
            var clearOwner = clearHostGo.AddComponent<DummyOwner>();
            var clearPlayback = clearHostGo.AddComponent<SkillPlayback>();
            clearPlayback.Signal(null, Vector3.one, "命中", 5.0f, Color.yellow);
            SkillScheduler.ScheduleDelayCallback(clearOwner, 5.0f, () => { }, clearPlayback);
            Require(clearPlayback.Busy && clearHostGo.transform.childCount == 1, "Expected active Pulse child LineRenderer and Busy=true");
            SkillScheduler.ClearScene(scene);
            Require(!clearPlayback.Busy, "ClearScene must immediately drop BusyHost.Busy to false");
            await Task.Yield();
            Require(clearHostGo.transform.childCount == 0, "ClearScene did not destroy PulseTask LineRenderer child");
            Object.Destroy(clearHostGo);

            Debug.Log("SCHEDULER_PARITY destruction/SetActive(false)/ClearScene cleanup verified");
        }
    }
}
