using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    public static class BaseAnimationRegression
    {
        private const string PendingKey = "SoftKitty.Tests.BaseAnimation.Pending";
        private static int assertions;

        public static void RunFromCommandLine()
        {
            assertions = 0;
            VerifyEditorGatingAndSerialization();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void RegisterPlayModeHook() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("断言失败：" + message);
            assertions++;
        }

        private static bool Near(float a, float b, float eps = 0.02f) => Mathf.Abs(a - b) <= eps;

        private static void VerifyEditorGatingAndSerialization()
        {
            var activeGraph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
            var plainCombat = ScriptableObject.CreateInstance<GraphObject>();
            plainCombat.RootSet = new Root { ClassName = "Combat" };
            var passiveGraph = ScriptableObject.CreateInstance<PassiveSkillGraph>();
            var reactionGraph = ScriptableObject.CreateInstance<HitReactionGraph>();
            var formulaGraph = ScriptableObject.CreateInstance<SkillFormula>();
            var buffGraph = ScriptableObject.CreateInstance<GraphObject>();
            buffGraph.RootSet = new Root { ClassName = "Combat" };

            var db = GameManager.OverTimeEffectData;
            OverTimeEffect tempBuff = null;
            if (db)
            {
                tempBuff = new OverTimeEffect { uid = "test.base_anim.gate", name = "BaseAnimGate", DesignGraph = buffGraph };
                db.overTimeEffects.Add(tempBuff);
            }

            try
            {
                Require(SkillWorkbench.CanConfigureBaseAnimation(activeGraph), "OriginalSkillGraph should allow base animation");
                Require(SkillWorkbench.CanConfigureBaseAnimation(plainCombat), "Plain Combat GraphObject should allow base animation");
                if (tempBuff != null)
                    Require(SkillWorkbench.CanConfigureBaseAnimation(buffGraph), "Buff DesignGraph should allow base animation");
                Require(!SkillWorkbench.CanConfigureBaseAnimation(passiveGraph), "PassiveSkillGraph must NOT allow base animation");
                Require(!PassiveSkillGraph.IsAllowedActionClass("Animation"), "PassiveSkillGraph must keep disallowing Animation action");
                Require(!SkillWorkbench.CanConfigureBaseAnimation(reactionGraph), "HitReactionGraph must NOT allow base animation");
                Require(!SkillWorkbench.CanConfigureBaseAnimation(formulaGraph), "SkillFormula must NOT allow base animation");

                // Verify native damage graph gating
                var nativeGraph = AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Select(AssetDatabase.LoadAssetAtPath<GraphObject>)
                    .Where(g => g && g.RootSet?.Actions != null)
                    .SelectMany(g => g.RootSet.Actions)
                    .Select(a => a.calculation?.nativeGraph)
                    .FirstOrDefault(g => g != null);
                if (nativeGraph)
                    Require(!SkillWorkbench.CanConfigureBaseAnimation(nativeGraph), "Native MCC damage graph must NOT allow base animation");

                // Default & serialization roundtrip
                var fresh = new SkillMotion();
                Require(!fresh.isBaseAnimation, "SkillMotion.isBaseAnimation must default to false");
                Require(!fresh.keepBaseStatePlaying, "Background state playback defaults to off");
                Require(!fresh.restoreBaseOnBuffEnd, "SkillMotion.restoreBaseOnBuffEnd must default to false");
                var existing = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/幻影剑诀/幻影剑诀.asset");
                Require(existing != null, "Load existing skill asset 幻影剑诀");
                var existingMotion = SkillMotion.For(existing.RootSet.Actions.First(SkillMotion.UsesBinding), existing);
                Require(!existingMotion.keepBaseStatePlaying, "Existing skill assets retain native Animator playback");
                Require(!existingMotion.isBaseAnimation && !existingMotion.restoreBaseOnBuffEnd, "Existing skill asset defaults isBaseAnimation=false & restoreBaseOnBuffEnd=false");

                var copy = existingMotion.Copy();
                copy.isBaseAnimation = true;
                copy.restoreBaseOnBuffEnd = true;
                Require(copy.source == SkillMotion.Source.AnimationClip && copy.KeepBasePlaying,
                    "Existing clip binding defaults to continuous background playback");
                var roundtrip = JsonUtility.FromJson<SkillMotion>(JsonUtility.ToJson(copy));
                Require(roundtrip.isBaseAnimation && roundtrip.restoreBaseOnBuffEnd, "JsonUtility roundtrip preserves isBaseAnimation=true & restoreBaseOnBuffEnd=true");
                var oldClip = JsonUtility.FromJson<SkillMotion>("{\"source\":1,\"isBaseAnimation\":true}");
                Require(oldClip.KeepBasePlaying && !oldClip.EffectiveClipBlend.restartBaseClipOnReturn, "Missing field on old base clips means keep playing");
                roundtrip.KeepBasePlaying = false;
                var restart = JsonUtility.FromJson<SkillMotion>(JsonUtility.ToJson(roundtrip));
                Require(!restart.KeepBasePlaying && restart.SameBaseTarget(roundtrip) && !restart.SameBaseTarget(copy),
                    "Clip restart option survives roundtrip and distinguishes two Buff base settings");
                restart.source = SkillMotion.Source.AnimatorState;
                Require(!restart.KeepBasePlaying, "State retains its original off default");
                restart.KeepBasePlaying = true;
                restart.source = SkillMotion.Source.AnimationClip;
                Require(!restart.KeepBasePlaying, "Clip and state remember separate choices");
                var clip = SkillAnimationClipField.Resolve(copy);
                Require(clip != null, "Resolve clip for timeline check");
                var timeline = SkillMotionTimeline.Clip(clip, copy);
                Require(!timeline.complete && timeline.Description.Contains("基底"), "Timeline marks base clip as persistent base animation");
            }
            finally
            {
                if (db && tempBuff != null) db.overTimeEffects.Remove(tempBuff);
                Object.DestroyImmediate(activeGraph);
                Object.DestroyImmediate(plainCombat);
                Object.DestroyImmediate(passiveGraph);
                Object.DestroyImmediate(reactionGraph);
                Object.DestroyImmediate(formulaGraph);
                Object.DestroyImmediate(buffGraph);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(PendingKey, false))
                return;
            SessionState.SetBool(PendingKey, false);
            _ = RunPlayModeChecks();
        }

        private static AnimationClip MakePoseClip(string name, float duration, float yAngle, bool loop)
        {
            var clip = new AnimationClip { name = name, frameRate = 30f };
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            var q = Quaternion.Euler(0f, yAngle, 0f);
            clip.SetCurve("Bone", typeof(Transform), "localRotation.x", AnimationCurve.Constant(0f, duration, q.x));
            clip.SetCurve("Bone", typeof(Transform), "localRotation.y", AnimationCurve.Constant(0f, duration, q.y));
            clip.SetCurve("Bone", typeof(Transform), "localRotation.z", AnimationCurve.Constant(0f, duration, q.z));
            clip.SetCurve("Bone", typeof(Transform), "localRotation.w", AnimationCurve.Constant(0f, duration, q.w));
            return clip;
        }

        private static AnimatorController BuildTestController(AnimationClip idle, AnimationClip run, AnimationClip skill, AnimationClip hit, AnimationClip autoExit = null, AnimationClip dup2 = null)
        {
            var ctrl = new AnimatorController { name = "BaseAnimTestController" };
            ctrl.AddLayer("Base Layer");
            var sm = ctrl.layers[0].stateMachine;
            var sIdle = sm.AddState("Idle");
            sIdle.motion = idle;
            sm.defaultState = sIdle;
            var sRun = sm.AddState("Run");
            sRun.motion = run;
            var sSkill = sm.AddState("Skill");
            sSkill.motion = skill;
            var sHit = sm.AddState("Hit");
            sHit.motion = hit;
            if (autoExit)
            {
                var sAuto = sm.AddState("AutoExit");
                sAuto.motion = autoExit;
                var tr = sAuto.AddTransition(sIdle);
                tr.hasExitTime = true;
                tr.exitTime = 1f;
                tr.duration = 0f;
            }
            var sub = sm.AddStateMachine("Sub");
            var sStab = sub.AddState("Stab");
            sStab.motion = skill;
            var sDup1 = sub.AddState("Dup");
            sDup1.motion = skill;
            var sub2 = sm.AddStateMachine("Sub2");
            var sDup2 = sub2.AddState("Dup");
            sDup2.motion = dup2 ? dup2 : skill;
            var sSharedBase = sm.AddState("SharedTop");
            sSharedBase.motion = skill;
            // A layer-relative path can also spell the full path on another layer.
            sm.AddStateMachine("UpperBody").AddState("SharedTop").motion = skill;

            ctrl.AddLayer("UpperBody");
            var layers = ctrl.layers;
            layers[1].defaultWeight = 0f;
            ctrl.layers = layers;
            var upperSm = ctrl.layers[1].stateMachine;
            var sUpperIdle = upperSm.AddState("UpperIdle");
            sUpperIdle.motion = idle;
            upperSm.defaultState = sUpperIdle;
            var sUpperOnly = upperSm.AddState("UpperOnly");
            sUpperOnly.motion = dup2 ? dup2 : skill;
            var sSharedUpper = upperSm.AddState("SharedTop");
            sSharedUpper.motion = dup2 ? dup2 : skill;
            return ctrl;
        }

        private static string ResolveTemplateUid()
        {
            var profile = GameSkillPaths.Current;
            string uid = profile && !string.IsNullOrEmpty(profile.friendlyUid)
                ? profile.friendlyUid
                : GameManager.EntityManagerData?.EntityList?.FirstOrDefault(e => e != null && !string.IsNullOrEmpty(e.uid))?.uid;
            if (string.IsNullOrEmpty(uid))
                throw new InvalidOperationException("EntityManagerData 缺少可用实体模板。");
            var entity = GameManager.GetEntity(uid);
            if (entity != null) entity.MultipleInstances = true;
            return uid;
        }

        private static (EntityComponent actor, Animator animator, Transform bone) SpawnAnimatedActor(string name, RuntimeAnimatorController ctrl)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = ResolveTemplateUid();
            var anim = go.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var boneGo = new GameObject("Bone");
            boneGo.transform.SetParent(go.transform, false);
            go.SetActive(true);
            actor.AvailableForInteraction = true;
            return (actor, anim, boneGo.transform);
        }

        private static GraphRuntimeState MakeCastState(EntityComponent actor)
        {
            var state = new GraphRuntimeState();
            state.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
            state.RootState.DynamicVariableDic = new Dictionary<string, float>();
            return state.ForCast(actor.mData);
        }

        private static async Task RunPlayModeChecks()
        {
            var cleanup = new List<Object>();
            var addedBuffs = new List<OverTimeEffect>();
            OverTimeEffectObject db = null;
            SkillPlayback.ResetDiagnosticCounters();
            try
            {
                await Task.Yield();
                SkillPreviewResources.EnsureInitialized();
                await WaitUntil(() => !SkillPreviewResources.IsLoading, "SkillPreviewResources ready");
                db = GameManager.OverTimeEffectData;
                Require(db != null, "OverTimeEffectData available");
                var idleClip = MakePoseClip("BaseIdle", 1.0f, 0f, true);
                var runClip = MakePoseClip("BaseRun", 1.0f, 60f, true);
                runClip.SetCurve("Bone", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, 0f, 1f, 1f));
                var altBaseClip = MakePoseClip("BaseAlt", 1.0f, 120f, true);
                var nonLoopBaseClip = MakePoseClip("BaseNonLoop", 0.20f, 150f, false);
                var skillClip = MakePoseClip("UpperSkill", 0.35f, -90f, false);
                var shortSkillStateClip = MakePoseClip("UpperSkillState", 0.50f, -120f, false);
                var dup2SkillStateClip = MakePoseClip("Dup2SkillState", 0.50f, -60f, false);
                var hitClip = MakePoseClip("HitReact", 0.20f, 30f, false);
                var ctrl = BuildTestController(idleClip, runClip, shortSkillStateClip, hitClip, nonLoopBaseClip, dup2SkillStateClip);
                cleanup.AddRange(new Object[] { idleClip, runClip, altBaseClip, nonLoopBaseClip, skillClip, shortSkillStateClip, dup2SkillStateClip, hitClip, ctrl });

                // ==================== CASE 1: Base Clip + Upper Clip (with Controller) ====================
                var (actor1, anim1, bone1) = SpawnAnimatedActor("BaseClipActor", ctrl);
                cleanup.Add(actor1.gameObject);
                await NextFrames(2);

                var baseMotionA = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    isBaseAnimation = true,
                    transientClip = runClip,
                    enableClipBlend = true,
                    clipBlendInSeconds = 0.02f,
                    clipCrossfadeSeconds = 0.05f,
                    clipBlendOutSeconds = 0.25f
                };
                var baseMotionB = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    isBaseAnimation = true,
                    transientClip = altBaseClip,
                    enableClipBlend = true,
                    clipBlendInSeconds = 0.02f,
                    clipCrossfadeSeconds = 0.05f
                };
                var upperMotion = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    isBaseAnimation = false,
                    transientClip = skillClip,
                    enableClipBlend = true,
                    clipBlendInSeconds = 0.02f,
                    clipCrossfadeSeconds = 0.05f,
                    clipBlendOutSeconds = 0.12f
                };

                var castBase = MakeCastState(actor1);
                Require(actor1.PlaySkillMotion(baseMotionA, castBase, out string err) && err == null, "Play base Clip A: " + err);
                var player1 = anim1.GetComponent<SkillClipPlayer>();
                Require(player1 != null && player1.HasBaseClip, "Base clip active");
                Require(!player1.IsPlayingOrLoading, "Base clip must NOT report IsPlayingOrLoading");
                Require(!HitReactionClipPlayer.HasCastMotion(actor1), "Base clip must NOT block hit reaction");
                Require(!actor1.HasActiveCastAnimation(castBase.sourceCastVersion), "Base clip must NOT count as active cast animation");
                await WaitUntil(() => Near(player1.BaseRootWeight, 1f) && Near(player1.OutputWeight, 1f), "Base clip A reaches full weight");
                await NextFrames(3);
                double tBeforeIdempotent = player1.BaseCurrentTime;
                Require(tBeforeIdempotent > 0.01d, "Base clip A advances time");

                // Re-trigger same base clip -> must NOT reset time to 0
                Require(actor1.PlaySkillMotion(baseMotionA, MakeCastState(actor1), out _), "Re-trigger same base clip A");
                await NextFrames(2);
                Require(player1.BaseCurrentTime >= tBeforeIdempotent, $"Idempotent base clip A must not reset (before={tBeforeIdempotent:0.###}, now={player1.BaseCurrentTime:0.###})");

                // Play upper skill clip on top of base clip A
                var castUpper = MakeCastState(actor1);
                Require(actor1.PlaySkillMotion(upperMotion, castUpper, out _), "Play upper Clip on top of Base A");
                await WaitUntil(() => player1.HasOverlayClip && Near(player1.OverlayRootWeight, 1f) && Near(player1.BaseRootWeight, 0f),
                    "Upper clip reaches full weight with BaseRootWeight == 0");
                double upperTimeBeforeBaseSwap = player1.CurrentTime;

                // Switch base clip A -> B while upper clip is at weight 1 (base weight 0)
                Require(actor1.PlaySkillMotion(baseMotionB, MakeCastState(actor1), out _), "Switch base clip A -> B mid-upper");
                await NextFrames(2);
                Require(player1.HasOverlayClip && !player1.IsFadingOut && player1.CurrentTime > upperTimeBeforeBaseSwap,
                    "Changing base clip MUST NOT interrupt upper clip");
                Require(Near(player1.OverlayRootWeight, 1f) && Near(player1.BaseRootWeight, 0f),
                    "Upper stays weight 1 and base stays weight 0 during swap");

                // Wait for upper clip to fade out and land on NEW Base Clip B (120 deg)
                await WaitUntil(() => !player1.HasOverlayClip && player1.HasBaseClip && Near(player1.BaseRootWeight, 1f),
                    "Upper clip fades out onto new Base Clip B");
                await NextFrames(2);
                float angleAfterFadeOut = Quaternion.Angle(bone1.localRotation, Quaternion.Euler(0f, 120f, 0f));
                Require(angleAfterFadeOut < 5f, $"Upper clip must land on NEW Base Clip B 120deg (angle diff={angleAfterFadeOut:0.1})");

                // InterruptCast must stop ONLY upper clip, preserving Base Clip B
                var castInterrupt = MakeCastState(actor1);
                Require(actor1.PlaySkillMotion(upperMotion, castInterrupt, out _), "Play upper clip before InterruptCast");
                await WaitUntil(() => player1.HasOverlayClip && Near(player1.OverlayRootWeight, 1f), "Upper clip active before InterruptCast");
                actor1.InterruptCast();
                await WaitUntil(() => !player1.HasOverlayClip, "Upper clip stops after InterruptCast");
                Require(player1.HasBaseClip && Near(player1.BaseRootWeight, 1f) && Near(player1.OutputWeight, 1f),
                    "InterruptCast MUST preserve Base Clip B");

                // Non-looping base clip holds on last frame (never auto-fades out)
                var baseNonLoop = new SkillMotion { source = SkillMotion.Source.AnimationClip, isBaseAnimation = true, transientClip = nonLoopBaseClip, enableClipBlend = false };
                Require(actor1.PlaySkillMotion(baseNonLoop, MakeCastState(actor1), out _), "Play non-looping base clip");
                await WaitSeconds(0.32f);
                Require(player1.HasBaseClip && Near(player1.OutputWeight, 1f), "Non-looping base clip remains active past its duration");
                float nonLoopAngle = Quaternion.Angle(bone1.localRotation, Quaternion.Euler(0f, 150f, 0f));
                Require(nonLoopAngle < 5f, $"Non-looping base clip holds tail pose 150deg (diff={nonLoopAngle:0.1})");

                // ==================== CASE 1B: Controller-less Actor with Base Clip + Upper Clip ====================
                var (noCtrlActor, noCtrlAnim, noCtrlBone) = SpawnAnimatedActor("NoCtrlActor", null);
                cleanup.Add(noCtrlActor.gameObject);
                await NextFrames(1);
                Require(noCtrlActor.PlaySkillMotion(baseMotionA, MakeCastState(noCtrlActor), out _), "Controller-less base A");
                var noCtrlPlayer = noCtrlAnim.GetComponent<SkillClipPlayer>();
                Require(noCtrlPlayer.HasBaseClip && Near(noCtrlPlayer.OutputWeight, 1f), "Controller-less base A full weight");
                Require(noCtrlActor.PlaySkillMotion(upperMotion, MakeCastState(noCtrlActor), out _), "Controller-less upper over base A");
                await WaitUntil(() => noCtrlPlayer.HasOverlayClip && Near(noCtrlPlayer.OverlayRootWeight, 1f), "Controller-less upper full weight");
                Require(noCtrlActor.PlaySkillMotion(baseMotionB, MakeCastState(noCtrlActor), out _), "Controller-less swap base A->B mid upper");
                await WaitUntil(() => !noCtrlPlayer.HasOverlayClip && noCtrlPlayer.HasBaseClip, "Controller-less upper blends out to base B");
                await NextFrames(2);
                Require(Quaternion.Angle(noCtrlBone.localRotation, Quaternion.Euler(0f, 120f, 0f)) < 5f,
                    "Controller-less actor blends out onto Base B");

                var (clipActor, clipAnim, clipBone) = SpawnAnimatedActor("BaseClipPlayback", ctrl);
                cleanup.Add(clipActor.gameObject);
                await NextFrames(2);
                await VerifyBaseClipPlayback(clipActor, clipAnim, clipBone, baseMotionA, upperMotion, baseNonLoop);

                // ==================== CASE 2: Base AnimatorState + Upper Clip ====================
                var baseStateIdle = new SkillMotion { source = SkillMotion.Source.AnimatorState, isBaseAnimation = true, layer = "Base Layer", state = "Idle", transitionSeconds = 0.02f };
                var baseStateRun = new SkillMotion { source = SkillMotion.Source.AnimatorState, isBaseAnimation = true, layer = "Base Layer", state = "Run", transitionSeconds = 0.02f };
                var upperStateSkill = new SkillMotion { source = SkillMotion.Source.AnimatorState, isBaseAnimation = false, layer = "Base Layer", state = "Skill", transitionSeconds = 0.02f };
                int runHash = Animator.StringToHash("Base Layer.Run");
                int idleHash = Animator.StringToHash("Base Layer.Idle");
                int skillHash = Animator.StringToHash("Base Layer.Skill");

                // Switch actor1 from Base Clip -> Base AnimatorState (Idle) while idle
                Require(actor1.PlaySkillMotion(baseStateIdle, MakeCastState(actor1), out _), "Switch base clip to Base AnimatorState Idle");
                await WaitUntil(() => !player1.HasBaseClipOrPending && !player1.enabled, "Base clip fades out cleanly to Base AnimatorState");
                Require(!actor1.HasActiveSkillState, "Base AnimatorState must NOT mark HasActiveSkillState");

                // Play Upper Clip, then switch Base AnimatorState Idle -> Run mid-upper
                Require(actor1.PlaySkillMotion(upperMotion, MakeCastState(actor1), out _), "Upper clip over Base AnimatorState Idle");
                await WaitUntil(() => player1.HasOverlayClip && Near(player1.OutputWeight, 1f), "Upper clip full weight over AnimatorState");
                double upperT2 = player1.CurrentTime;
                Require(actor1.PlaySkillMotion(baseStateRun, MakeCastState(actor1), out _), "Switch Base AnimatorState Idle->Run mid-upper clip");
                await NextFrames(2);
                Require(player1.HasOverlayClip && player1.CurrentTime > upperT2, "Base AnimatorState change must NOT stop upper clip");
                await WaitUntil(() => !player1.enabled, "Upper clip finishes fade-out onto Base AnimatorState Run");
                await NextFrames(2);
                Require(anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash, "Animator landed on Base AnimatorState Run after upper clip");

                // ==================== CASE 3: Base Clip + Upper AnimatorState ====================
                Require(actor1.PlaySkillMotion(baseMotionA, MakeCastState(actor1), out _), "Set Base Clip A before upper AnimatorState");
                await WaitUntil(() => player1.HasBaseClip && Near(player1.OutputWeight, 1f), "Base Clip A active");
                Require(actor1.PlaySkillMotion(upperStateSkill, MakeCastState(actor1), out _), "Play Upper AnimatorState over Base Clip A");
                await WaitUntil(() => actor1.HasActiveSkillState && Near(player1.OutputWeight, 0f), "Base clip ducks to weight 0 while Upper AnimatorState plays");
                // Swap Base Clip A -> B while Upper AnimatorState plays
                Require(actor1.PlaySkillMotion(baseMotionB, MakeCastState(actor1), out _), "Swap Base Clip A->B while Upper AnimatorState plays");
                await NextFrames(1);
                Require(actor1.HasActiveSkillState && Near(player1.OutputWeight, 0f), "Swapping Base Clip keeps Upper AnimatorState running at weight 0");
                // Wait for Upper AnimatorState to finish -> Base Clip B returns automatically
                await WaitUntil(() => !actor1.HasActiveSkillState && Near(player1.OutputWeight, 1f), "Base Clip B returns after Upper AnimatorState ends");
                await NextFrames(2);
                Require(Quaternion.Angle(bone1.localRotation, Quaternion.Euler(0f, 120f, 0f)) < 5f,
                    "Actor returns to NEW Base Clip B after Upper AnimatorState");

                // ==================== CASE 4: Base AnimatorState + Upper AnimatorState (Same Layer) ====================
                Require(actor1.PlaySkillMotion(baseStateIdle, MakeCastState(actor1), out _), "Reset Base AnimatorState Idle");
                await WaitUntil(() => !player1.HasBaseClipOrPending && !anim1.IsInTransition(0) && anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == idleHash, "Animator in Base Idle");
                Require(actor1.PlaySkillMotion(upperStateSkill, MakeCastState(actor1), out _), "Play Upper AnimatorState Skill");
                await WaitUntil(() => !anim1.IsInTransition(0) && anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == skillHash, "Animator entered Upper Skill");
                Require(actor1.HasActiveSkillState, "Upper AnimatorState Skill active");
                // Switch Base AnimatorState Idle -> Run on SAME Base Layer while Skill is active
                Require(actor1.PlaySkillMotion(baseStateRun, MakeCastState(actor1), out _), "Queue Base AnimatorState Run mid Upper AnimatorState Skill");
                await NextFrames(2);
                var cur4 = anim1.IsInTransition(0) ? anim1.GetNextAnimatorStateInfo(0) : anim1.GetCurrentAnimatorStateInfo(0);
                Require(actor1.HasActiveSkillState && cur4.fullPathHash == skillHash,
                    $"Same-layer Base AnimatorState MUST NOT interrupt active Upper AnimatorState Skill (active={actor1.HasActiveSkillState}, hash={cur4.fullPathHash}, expected={skillHash}, run={runHash}, norm={cur4.normalizedTime:0.###})");
                // Wait for Skill to finish -> must auto-transition to Run
                await WaitUntil(() => !actor1.HasActiveSkillState && !anim1.IsInTransition(0) && anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash,
                    "Same-layer Base AnimatorState Run automatically applies after Upper AnimatorState finishes");

                // InterruptCast during Upper AnimatorState immediately transitions to queued Base AnimatorState Idle
                Require(actor1.PlaySkillMotion(upperStateSkill, MakeCastState(actor1), out _), "Play Upper AnimatorState Skill before interrupt");
                await WaitUntil(() => !anim1.IsInTransition(0) && anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == skillHash, "Animator entered Upper Skill before interrupt");
                Require(actor1.PlaySkillMotion(baseStateIdle, MakeCastState(actor1), out _), "Queue Base Idle before interrupt");
                actor1.InterruptCast();
                await WaitUntil(() => !actor1.HasActiveSkillState && !anim1.IsInTransition(0) && anim1.GetCurrentAnimatorStateInfo(0).fullPathHash == idleHash,
                    "InterruptCast transitions immediately to queued Base AnimatorState Idle");

                // CASE 4B: An opt-in state has its own clock, even at zero visual weight.
                var bgRun = baseStateRun.Copy();
                bgRun.keepBaseStatePlaying = true;
                bgRun.transitionSeconds = 0.08f;
                var savedRun = JsonUtility.FromJson<SkillMotion>(JsonUtility.ToJson(bgRun));
                Require(savedRun.keepBaseStatePlaying && savedRun.SameBaseTarget(bgRun) && !savedRun.SameBaseTarget(baseStateRun),
                    "State playback mode survives copying and serialization and participates in base identity");
                var (bgActor, bgAnim, bgBone) = SpawnAnimatedActor("IndependentBaseActor", ctrl);
                cleanup.Add(bgActor.gameObject);
                await NextFrames(2);
                bool Play(SkillMotion motion) => bgActor.PlaySkillMotion(motion, MakeCastState(bgActor), out _);
                Require(Play(savedRun), "Start independent Run");
                var bgPlayer = bgAnim.GetComponent<SkillClipPlayer>();
                await WaitUntil(() => bgPlayer.BaseStateInfo.fullPathHash == runHash && bgPlayer.BaseStateInfo.normalizedTime > 0.12f
                    && Near(bgPlayer.OutputWeight, 1f), "Independent run active");
                Require(!bgActor.HasActiveSkillState && !HitReactionClipPlayer.HasCastMotion(bgActor), "Independent base is not a cast");
                float before = bgPlayer.BaseStateInfo.normalizedTime;
                Require(Play(upperStateSkill), "Play same-layer Skill over independent Run");
                await WaitUntil(() => bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f)
                    && Quaternion.Angle(bgBone.localRotation, Quaternion.Euler(0f, -120f, 0f)) < 5f, "Skill covers independent Run");
                float hiddenStart = bgPlayer.BaseStateInfo.normalizedTime;
                Require(Play(bgRun), "Repeated base request during Skill");
                await WaitSeconds(0.12f);
                float hiddenEnd = bgPlayer.BaseStateInfo.normalizedTime;
                Debug.Log($"BASE_STATE before={before:F3} hidden={hiddenStart:F3}->{hiddenEnd:F3} weight={bgPlayer.OutputWeight:F3}");
                Require(bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f) && hiddenEnd > hiddenStart + 0.06f
                    && bgPlayer.BaseStateInfo.fullPathHash == runHash && bgAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == skillHash,
                    "Independent Run advances at zero weight without restarting when reapplied");
                await WaitUntil(() => !bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 1f, 0.0001f), "Return to independent Run");
                await NextFrames(2);
                float returned = bgPlayer.BaseStateInfo.normalizedTime;
                Debug.Log($"BASE_STATE returned={returned:F3} boneX={bgBone.localPosition.x:F3} weight={bgPlayer.OutputWeight:F3} hash={bgPlayer.BaseStateInfo.fullPathHash} angle={bgBone.localEulerAngles.y}");
                Require(bgPlayer.BaseStateInfo.fullPathHash == runHash && returned > before + 0.4f
                    && Quaternion.Angle(bgBone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f
                    && Near(bgBone.localPosition.x, Mathf.Repeat(returned, 1f), 0.05f), "Visible pose resumes at the running controller's phase");

                Require(Play(upperMotion), "Upper clip over independent Run");
                await WaitUntil(() => bgPlayer.HasOverlayClip && Near(bgPlayer.BaseRootWeight, 0f), "Upper clip covers Run");
                float underClip = bgPlayer.BaseStateInfo.normalizedTime;
                await WaitUntil(() => !bgPlayer.HasOverlayClip && Near(bgPlayer.BaseRootWeight, 1f), "Clip fades onto independent Run");
                Require(bgPlayer.BaseStateInfo.normalizedTime > underClip + 0.15f, "Independent Run advances beneath clip");
                Require(Play(upperStateSkill), "Interrupt test with background state");
                await WaitUntil(() => bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f), "Skill before interruption");
                float interrupted = bgPlayer.BaseStateInfo.normalizedTime;
                bgActor.InterruptCast();
                await WaitUntil(() => !bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 1f), "Run restored on interruption");
                Require(bgPlayer.BaseStateInfo.normalizedTime > interrupted, "Interrupt does not restart Run");
                bgPlayer.SetPlaySpeed(0f);
                await NextFrames(2);
                float paused = bgPlayer.BaseStateInfo.normalizedTime;
                await WaitSeconds(0.06f);
                Require(Near(paused, bgPlayer.BaseStateInfo.normalizedTime, 0.001f), "Base controller respects hit lag");
                bgPlayer.SetPlaySpeed(1f);
                await WaitUntil(() => bgPlayer.BaseStateInfo.normalizedTime > paused + 0.05f, "Base controller resumes from hit lag");
                Require(upperStateSkill.PlayAtTime(bgAnim, MakeCastState(bgActor), 0.22d, out _), "Late upper state starts part-way through");
                await WaitUntil(() => bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f), "Late skill covers Run");
                Require(bgPlayer.BaseStateInfo.fullPathHash == runHash && bgPlayer.BaseStateInfo.normalizedTime > paused
                    && bgAnim.GetCurrentAnimatorStateInfo(0).normalizedTime >= 0.43f, "Seeking a late skill only advances the foreground controller");
                await WaitUntil(() => !bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 1f), "Late skill returns to Run");
                var bgIdle = baseStateIdle.Copy();
                bgIdle.keepBaseStatePlaying = true;
                Require(Play(upperStateSkill), "Skill before changing hidden base");
                await WaitUntil(() => bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f), "Skill hides old base");
                Require(Play(bgIdle), "Swap independent Run to Idle beneath Skill");
                await WaitUntil(() => bgPlayer.BaseStateInfo.fullPathHash == idleHash && bgPlayer.BaseOutgoingClipCount == 0, "New hidden Idle active");
                Require(bgActor.HasActiveSkillState && bgAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == skillHash
                    && Near(bgPlayer.OutputWeight, 0f), "Base swap leaves Skill visible");
                await WaitUntil(() => !bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 1f, 0.0001f), "Return to new Idle");
                Require(bgPlayer.BaseStateInfo.normalizedTime > 0.3f && Quaternion.Angle(bgBone.localRotation, Quaternion.identity) < 5f,
                    "New hidden base advances and becomes visible when Skill ends");
                Require(Play(baseMotionB), "Replace independent state with clip");
                await WaitUntil(() => bgPlayer.HasBaseClip && bgPlayer.BaseOutgoingClipCount == 0, "Controller to clip");
                Require(Play(bgRun), "Replace clip with independent state");
                await WaitUntil(() => bgPlayer.BaseStateInfo.fullPathHash == runHash && bgPlayer.BaseOutgoingClipCount == 0, "Clip to controller");

                // Fix 2: Legacy AnimTypes.Mecanim must play on foreground controller without hijacking background Run
                var mecanimRoot = SkillWorkbench.CreateSkillRoot(0, false);
                var mecanimNode = SkillWorkbench.AddAction(mecanimRoot, "Animation", 0f);
                mecanimNode.IntValues[0] = (int)AnimationAction.AnimTypes.Mecanim;
                while (mecanimNode.StringValues.Count <= 1) mecanimNode.StringValues.Add("");
                mecanimNode.StringValues[1] = "Skill";
                var mecanimEnt = mecanimRoot.Entities.First(e => mecanimNode.inputPort[1].uid.Contains(e.Uid + "#0"));
                mecanimEnt.Type = EntityType.Dealer;
                var compiledMecanim = new CombatRoot().InitRoot(mecanimRoot);
                var mecRt = new GraphRuntimeState();
                compiledMecanim.InitRuntimeState(ref mecRt);
                mecRt.RootState.SetInvolvedEntity("Dealer", bgActor.mData);
                mecRt = mecRt.ForCast(bgActor.mData);
                float runBeforeMecanim = bgPlayer.BaseStateInfo.normalizedTime;
                compiledMecanim.ExecuteAction(compiledMecanim.NodeDic[mecanimNode.Uid], mecRt);
                await WaitUntil(() => bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 0f)
                    && bgAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == skillHash, "Legacy Mecanim Skill runs in foreground");
                await WaitSeconds(0.08f);
                Require(bgPlayer.BaseStateInfo.fullPathHash == runHash && bgPlayer.BaseStateInfo.normalizedTime > runBeforeMecanim + 0.03f,
                    "Legacy Mecanim MUST NOT hijack background independent Run controller");
                await WaitUntil(() => !bgActor.HasActiveSkillState && Near(bgPlayer.OutputWeight, 1f), "Legacy Mecanim finishes and restores Run");

                // Fix 1: Independent AnimatorState that auto-exits to Idle must re-enter when requested again
                int autoExitHash = Animator.StringToHash("Base Layer.AutoExit");
                var bgAutoExit = new SkillMotion
                {
                    source = SkillMotion.Source.AnimatorState,
                    isBaseAnimation = true,
                    keepBaseStatePlaying = true,
                    layer = "Base Layer",
                    state = "AutoExit",
                    transitionSeconds = 0f
                };
                Require(Play(bgAutoExit), "Start auto-exiting independent state");
                Require(bgPlayer.BaseStateInfo.fullPathHash == autoExitHash, "AutoExit is immediately active on frame 0");
                await WaitUntil(() => bgPlayer.BaseStateInfo.fullPathHash == idleHash, "AutoExit transitions automatically to Idle");
                Require(Play(bgAutoExit), "Re-request AutoExit after automatic exit to Idle");
                Require(bgPlayer.BaseStateInfo.fullPathHash == autoExitHash, "Re-requesting AutoExit re-enters AutoExit instead of staying stuck in Idle");
                Require(Play(bgRun), "Restore bgRun after AutoExit check");
                await WaitUntil(() => bgPlayer.BaseStateInfo.fullPathHash == runHash && bgPlayer.BaseOutgoingClipCount == 0, "bgRun restored");

                Require(Play(baseStateRun), "Switch off background playback for same Run");
                await WaitUntil(() => !bgPlayer.enabled && bgAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash, "Native Run restored");

                await VerifyLegacyMecanimWithBases(ctrl, baseStateRun, bgRun, baseMotionA, runHash, skillHash);
                await VerifyDelayedModelLoadResolution(ctrl, bgRun, runHash, skillHash);
                await VerifyHitReactionPathResolution(ctrl, bgRun, runHash, skillHash);
                Require(Play(bgRun), "Restore independent state before disabling actor");
                bgActor.gameObject.SetActive(false);
                Require(!bgPlayer.HasBaseController && !bgPlayer.isActiveAndEnabled && bgPlayer.BaseOutgoingClipCount == 0,
                    "Disable releases independent controller and outgoing motions");
                bgActor.gameObject.SetActive(true);
                await NextFrames(2);
                Require(!bgPlayer.enabled && !bgPlayer.HasBaseController, "Reactivation does not resume a discarded controller");

                var hySkill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/幻影剑诀/幻影剑诀.asset");
                var clSkill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/沧浪剑法/沧浪剑法.asset");
                var hyMotionAsset = SkillMotion.For(hySkill.RootSet.Actions.First(SkillMotion.UsesBinding), hySkill);
                var clMotionAsset = SkillMotion.For(clSkill.RootSet.Actions.First(SkillMotion.UsesBinding), clSkill);

                // ==================== CASE 5: HitReaction + Base Clip ====================
                Require(actor1.PlaySkillMotion(baseMotionB, MakeCastState(actor1), out _), "Set Base Clip B before HitReaction");
                await WaitUntil(() => player1.HasBaseClip && Near(player1.OutputWeight, 1f), "Base Clip B ready for HitReaction");
                var hitGraph = ScriptableObject.CreateInstance<HitReactionGraph>();
                cleanup.Add(hitGraph);
                hitGraph.name = "BaseAnimHitReaction";
                hitGraph.entry.interruptCastOnEnter = false;
                hitGraph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var hitAnimNode = SkillWorkbench.AddConfiguredAction(hitGraph.RootSet, "Animation", 0, 0f, isHitReaction: true);
                hitAnimNode.motion = new SkillMotion { source = SkillMotion.Source.AnimatorState, layer = "Base Layer", state = "Hit", transitionSeconds = 0f };
                var hitCtx = new HitReactionContext
                {
                    VictimRuntimeId = actor1.mData.RuntimeId,
                    HitDirection = Vector3.back,
                    HitPoint = actor1.transform.position,
                    DamageAmount = 10f,
                    CombatEventSeed = 42,
                    HitSegment = 1,
                    SourceCastVersion = 1
                };
                int skippedBeforeHit = HitReactionClipPlayer.TotalSkippedDueToActiveCastCount;
                Require(HitReactionRunner.TryStart(hitGraph, hitCtx, out ulong hitRun) && hitRun != 0, "HitReactionRunner starts HitReaction over Base Clip B");
                await WaitUntil(() => actor1.GetComponent<HitReactionClipPlayer>()?.HasMatchedMotion == true,
                    "HitReaction enters HasMatchedMotion without being skipped by Base Clip B");
                var hitPlayer = actor1.GetComponent<HitReactionClipPlayer>();
                Require(HitReactionClipPlayer.TotalSkippedDueToActiveCastCount == skippedBeforeHit,
                    "Base Clip B must NOT increment TotalSkippedDueToActiveCastCount");
                Require(Near(player1.OutputWeight, 0f), $"Base Clip B immediately ducks to weight 0 for HitReaction (got {player1.OutputWeight:0.###})");
                await WaitUntil(() => !hitPlayer.IsPlayingOrLoading, "HitReaction finishes");
                await WaitUntil(() => player1.HasBaseClip && Near(player1.OutputWeight, 1f), "Base Clip B restores after HitReaction");

                var restartOnHit = baseMotionB.Copy();
                restartOnHit.KeepBasePlaying = false;
                Require(actor1.PlaySkillMotion(restartOnHit, MakeCastState(actor1), out _), "Change same base to restart on return");
                await WaitUntil(() => player1.BaseCurrentTime > 0.15d, "Base advanced before hit");
                Require(HitReactionRunner.TryStart(hitGraph, hitCtx, out _), "Hit over restartable base clip");
                await WaitUntil(() => hitPlayer.HasMatchedMotion && Near(player1.OutputWeight, 0f), "Hit hides restartable base");
                await WaitUntil(() => !hitPlayer.IsPlayingOrLoading && Near(player1.OutputWeight, 1f), "Base visible again after hit");
                Require(player1.BaseCurrentTime < 0.12d, "Hit reaction restarts opted-out base clip");

                Require(actor1.PlaySkillMotion(bgRun, MakeCastState(actor1), out _), "Independent Run before HitReaction");
                await WaitUntil(() => player1.BaseStateInfo.fullPathHash == runHash && player1.BaseOutgoingClipCount == 0, "Independent Run ready for HitReaction");
                float beforeHit = player1.BaseStateInfo.normalizedTime;
                Require(HitReactionRunner.TryStart(hitGraph, hitCtx, out _), "HitReaction over independent Run");
                await WaitUntil(() => hitPlayer.HasMatchedMotion && Near(player1.OutputWeight, 0f)
                    && anim1.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Hit"), "Hit covers independent Run");
                await WaitUntil(() => !hitPlayer.IsPlayingOrLoading && Near(player1.OutputWeight, 1f), "Independent Run restores after hit");
                Require(player1.BaseStateInfo.fullPathHash == runHash && player1.BaseStateInfo.normalizedTime > beforeHit + 0.1f,
                    "Hit and return commands leave the background controller running");

                // ==================== CASE 6: Buff DesignGraph (WaitTime==0) Base Animation (Restore=false default & Restore=true) ====================

                var addedIdKeys = new List<IdKey>();
                var oteDicField = typeof(OverTimeEffectObject).GetField("OverTimeEffectDic", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var oteInitedField = typeof(OverTimeEffectObject).GetField("runtimeInited", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var idInitedField = typeof(StringIdManager).GetField("runtimeInited", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                void ResetOverTimeCaches()
                {
                    idInitedField?.SetValue(db.IdManager, false);
                    (oteDicField?.GetValue(db) as IDictionary)?.Clear();
                    oteInitedField?.SetValue(null, false);
                }

                OverTimeEffect RegisterBaseBuff(string uid, SkillMotion m)
                {
                    var bg = ScriptableObject.CreateInstance<GraphObject>();
                    cleanup.Add(bg);
                    bg.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                    var an = SkillWorkbench.AddConfiguredAction(bg.RootSet, "Animation", 0, 0f);
                    var te = bg.RootSet.Entities.First(e => an.inputPort[1].uid.Contains(e.Uid + "#0"));
                    te.Type = EntityType.Target;
                    an.motion = m.Copy();
                    var idKey = new IdKey(db.IdManager.AvaliableId, uid);
                    db.IdManager.idToKey.Add(idKey);
                    addedIdKeys.Add(idKey);
                    var entry = new OverTimeEffect { uid = uid, name = uid, duration = 4f, DesignGraph = bg };
                    db.overTimeEffects.Add(entry);
                    addedBuffs.Add(entry);
                    ResetOverTimeCaches();
                    return entry;
                }

                // 6A: restoreBaseOnBuffEnd == false (default) -> stays after Buff removal
                var buffMotionNoRestore = clMotionAsset.Copy();
                buffMotionNoRestore.isBaseAnimation = true;
                buffMotionNoRestore.restoreBaseOnBuffEnd = false;
                buffMotionNoRestore.enableClipBlend = true;
                buffMotionNoRestore.clipBlendInSeconds = 0.02f;
                buffMotionNoRestore.clipCrossfadeSeconds = 0.05f;
                string buffUid = "test.base_anim.buff_no_restore";
                RegisterBaseBuff(buffUid, buffMotionNoRestore);

                var (buffActor, buffAnim, buffBone) = SpawnAnimatedActor("BuffBaseActor", ctrl);
                cleanup.Add(buffActor.gameObject);
                await NextFrames(1);
                buffActor.mData.AddOverTimeEffect(buffUid, buffActor.mData);
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "Buff tick 1 finishes");
                var buffPlayer = buffAnim.GetComponent<SkillClipPlayer>();
                Require(buffPlayer != null && buffPlayer.HasBaseClip, "Buff tick with WaitTime=0 Animation activates base clip");
                await NextFrames(4);
                double buffT1 = buffPlayer.BaseCurrentTime;
                Require(buffT1 > 0.01d, "Buff base clip advances time");

                // Tick 2 with same base clip must be idempotent
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "Buff tick 2 finishes");
                await NextFrames(1);
                Require(buffPlayer.BaseCurrentTime >= buffT1, "Buff tick 2 keeps base clip playing without reset");

                // Remove buff -> default restore=false keeps base clip active
                buffActor.mData.RemoveOverTimeEffect(buffUid);
                await NextFrames(2);
                Require(buffPlayer.HasBaseClip, "Default restoreBaseOnBuffEnd=false: Removing Buff keeps base animation active");
                buffActor.ClearBaseAnimation();
                buffPlayer.StopClip();
                await NextFrames(2);

                // 6B: restoreBaseOnBuffEnd == true on Controller Idle -> Clip Buff -> Restores Controller Idle
                var buffMotionRestoreClip = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    isBaseAnimation = true,
                    restoreBaseOnBuffEnd = true,
                    transientClip = runClip,
                    enableClipBlend = true,
                    clipBlendInSeconds = 0.02f,
                    clipCrossfadeSeconds = 0.04f
                };
                var buffMotionRestoreClip2 = new SkillMotion
                {
                    source = SkillMotion.Source.AnimationClip,
                    isBaseAnimation = true,
                    restoreBaseOnBuffEnd = true,
                    transientClip = altBaseClip,
                    enableClipBlend = true,
                    clipBlendInSeconds = 0.02f,
                    clipCrossfadeSeconds = 0.04f
                };
                string restoreBuff1 = "test.base_anim.restore_clip_1";
                string restoreBuff2 = "test.base_anim.restore_clip_2";
                RegisterBaseBuff(restoreBuff1, buffMotionRestoreClip);
                RegisterBaseBuff(restoreBuff2, buffMotionRestoreClip2);

                buffActor.mData.AddOverTimeEffect(restoreBuff1, buffActor.mData);
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "Restore buff 1 tick");
                await WaitUntil(() => buffPlayer.HasBaseClip && Near(buffPlayer.OutputWeight, 1f), "Restore buff 1 clip active");
                await NextFrames(2);
                Require(Quaternion.Angle(buffBone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f, "Restore buff 1 pose 60deg");

                // Stack second restore buff (120deg)
                buffActor.mData.AddOverTimeEffect(restoreBuff2, buffActor.mData);
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "Restore buff 2 tick");
                await WaitUntil(() => buffPlayer.BaseOutgoingClipCount == 0, "Restore buff 2 crossfade done");
                await NextFrames(2);
                Require(Quaternion.Angle(buffBone.localRotation, Quaternion.Euler(0f, 120f, 0f)) < 5f, "Restore buff 2 pose 120deg");

                // Remove buff 2 -> must fall back to buff 1 (60deg)
                buffActor.mData.RemoveOverTimeEffect(restoreBuff2);
                await WaitUntil(() => buffPlayer.HasBaseClip && buffPlayer.BaseOutgoingClipCount == 0, "Fallback to buff 1 crossfade done");
                await NextFrames(2);
                Require(Quaternion.Angle(buffBone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f, "Removing buff 2 restores buff 1 pose 60deg");

                // Remove buff 1 WHILE an upper skill clip is playing -> must NOT interrupt upper clip, and land on Controller Idle (0deg)
                Require(buffActor.PlaySkillMotion(upperMotion, MakeCastState(buffActor), out _), "Play upper clip during restore buff 1");
                await WaitUntil(() => buffPlayer.HasOverlayClip && Near(buffPlayer.OverlayRootWeight, 1f), "Upper clip full weight during restore buff 1");
                double upperDuringBuffRemove = buffPlayer.CurrentTime;
                buffActor.mData.RemoveOverTimeEffect(restoreBuff1);
                await NextFrames(2);
                Require(buffPlayer.HasOverlayClip && buffPlayer.CurrentTime > upperDuringBuffRemove, "Restore buff expiry mid-upper MUST NOT interrupt upper clip");
                await WaitUntil(() => !buffPlayer.HasOverlayClip && !buffPlayer.HasBaseClipOrPending && !buffPlayer.enabled, "Upper clip finishes onto restored Controller Idle");
                await NextFrames(2);
                Require(Quaternion.Angle(buffBone.localRotation, Quaternion.Euler(0f, 0f, 0f)) < 5f, "Restored back to initial Controller Idle 0deg");

                // 6C: restoreBaseOnBuffEnd == true with AnimatorState Buff (Idle -> Run -> Remove -> Idle)
                var buffMotionRestoreState = new SkillMotion
                {
                    source = SkillMotion.Source.AnimatorState,
                    isBaseAnimation = true,
                    restoreBaseOnBuffEnd = true,
                    layer = "Base Layer",
                    state = "Run",
                    transitionSeconds = 0.02f
                };
                string restoreStateBuff = "test.base_anim.restore_state";
                RegisterBaseBuff(restoreStateBuff, buffMotionRestoreState);
                buffActor.mData.AddOverTimeEffect(restoreStateBuff, buffActor.mData);
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "Restore state buff tick");
                await WaitUntil(() => buffAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash, "Restore state buff entered Run");
                buffActor.mData.RemoveOverTimeEffect(restoreStateBuff);
                await WaitUntil(() => buffAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == idleHash, "Removing state buff restores initial Idle state");

                var independentBuff = bgRun.Copy();
                independentBuff.restoreBaseOnBuffEnd = true;
                const string independentUid = "test.base_anim.independent";
                RegisterBaseBuff(independentUid, independentBuff);
                buffActor.mData.AddOverTimeEffect(independentUid, buffActor.mData);
                buffActor.mData.UpdateOverTimeEffect(1f);
                await WaitUntil(() => buffPlayer.BaseStateInfo.fullPathHash == runHash && Near(buffPlayer.OutputWeight, 1f), "Buff starts independent Run");
                buffActor.mData.RemoveOverTimeEffect(independentUid);
                await WaitUntil(() => !buffPlayer.enabled && buffAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == idleHash, "Buff removal restores Idle");
                Require(!buffPlayer.HasBaseController, "Buff removal frees independent controller");

                // ==================== CASE 7: Async Concurrent Base + Upper Load & RefCount == 0 ====================
                AssetCacheManager.Instance.ClearUnUsed();
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                try
                {
                    var asyncBaseA = clMotionAsset.Copy();
                    asyncBaseA.isBaseAnimation = true;
                    asyncBaseA.clipBlendInSeconds = 0.02f;
                    asyncBaseA.clipCrossfadeSeconds = 0.04f;
                    var asyncBaseB = hyMotionAsset.Copy();
                    asyncBaseB.isBaseAnimation = true;
                    asyncBaseB.clipBlendInSeconds = 0.02f;
                    asyncBaseB.clipCrossfadeSeconds = 0.04f;
                    var asyncUpper = hyMotionAsset.Copy();
                    asyncUpper.isBaseAnimation = false;
                    asyncUpper.clipBlendInSeconds = 0.02f;
                    asyncUpper.clipBlendOutSeconds = 0.05f;

                    var (asyncActor, asyncAnim, _) = SpawnAnimatedActor("AsyncBaseActor", ctrl);
                    cleanup.Add(asyncActor.gameObject);
                    await NextFrames(1);

                    // Fire base async load and upper async load concurrently on same loader!
                    Require(asyncActor.PlaySkillMotion(asyncBaseA, MakeCastState(asyncActor), out _), "Async base A start");
                    Require(asyncActor.PlaySkillMotion(asyncUpper, MakeCastState(asyncActor), out _), "Async upper start concurrently");
                    var asyncPlayer = asyncAnim.GetComponent<SkillClipPlayer>();
                    await WaitUntil(() => !asyncPlayer.IsLoadingBaseClip && !asyncPlayer.IsLoadingClip && asyncPlayer.HasBaseClip && asyncPlayer.HasOverlayClip,
                        "Both concurrent async base and upper loads complete without canceling each other");

                    // Swap base async A -> B while upper is playing
                    Require(asyncActor.PlaySkillMotion(asyncBaseB, MakeCastState(asyncActor), out _), "Async base B swap mid-upper");
                    await WaitUntil(() => !asyncPlayer.IsLoadingBaseClip && asyncPlayer.BaseOutgoingClipCount == 0, "Async base B loaded");
                    asyncPlayer.StopOverlayClip();
                    asyncPlayer.ClearBaseClip(0f);
                    await NextFrames(2);
                    Require(!asyncPlayer.enabled, "Async player disables cleanly when both layers cleared");
                    Require(asyncBaseA.clipBinding?.HasValue == true && !asyncBaseA.transientClip && asyncBaseA.KeepBasePlaying,
                        "Exercise an existing skill's clip through its saved address");
                    foreach (var mode in new[] { SkillPresentationLoadMode.Sync, SkillPresentationLoadMode.Async })
                    {
                        GameSkillPaths.SetPresentationLoadModeOverride(mode);
                        var addressed = asyncBaseA.Copy();
                        addressed.KeepBasePlaying = false;
                        Require(asyncActor.PlaySkillMotion(addressed, MakeCastState(asyncActor), out _), "Load restartable base by address");
                        await WaitUntil(() => asyncPlayer.HasBaseClip && asyncPlayer.BaseCurrentTime > 0.14d, "Addressed base advances");
                        Require(asyncActor.PlaySkillMotion(upperMotion, MakeCastState(asyncActor), out _), "Overlay over addressed base");
                        await WaitUntil(() => asyncPlayer.OverlayRootWeight >= 0.9999f, "Overlay hides addressed base");
                        asyncPlayer.StopOverlayClip();
                        double resetTime = asyncPlayer.BaseCurrentTime;
                        Require(resetTime < 0.001d, "Addressed clip seeks to zero immediately on stop");
                        Require(asyncActor.PlaySkillMotion(asyncBaseA, MakeCastState(asyncActor), out _), "Change same address to continuous");
                        Require(asyncActor.PlaySkillMotion(upperMotion, MakeCastState(asyncActor), out _), "Repeat overlay on addressed base");
                        await WaitUntil(() => Near(asyncPlayer.OverlayRootWeight, 1f), "Second overlay active");
                        await WaitSeconds(0.1f);
                        asyncPlayer.StopOverlayClip();
                        Debug.Log($"BASE_CLIP mode={mode} clip={addressed.clipBinding.ClipName} restart={resetTime:F3} continuous={asyncPlayer.BaseCurrentTime:F3}");
                        Require(asyncPlayer.BaseCurrentTime > 0.05d && asyncPlayer.BaseOutgoingClipCount == 0,
                            "Same address follows latest playback setting without creating a second base");
                        asyncPlayer.ClearBaseClip(0f);
                    }
                    Require(asyncActor.PlaySkillMotion(asyncBaseA, MakeCastState(asyncActor), out _), "Start loading a base clip again");
                    Require(asyncActor.PlaySkillMotion(bgRun, MakeCastState(asyncActor), out _), "Replace loading clip with independent state");
                    // A cache hit can start the clip immediately. Let its outgoing slot finish blending.
                    await WaitUntil(() => asyncPlayer.BaseStateInfo.fullPathHash == runHash && Near(asyncPlayer.OutputWeight, 1f)
                        && asyncPlayer.BaseOutgoingClipCount == 0, "Independent Run supersedes async clip");
                    Require(!asyncPlayer.HasBaseClipOrPending && asyncPlayer.BaseOutgoingClipCount == 0, "Superseded clip leaves no pending slot");
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }

                // Cleanup actors and verify RefCount == 0 for both asset clips & LegacyCoroutineLaunchCount == 0
                foreach (var obj in cleanup)
                    if (obj is GameObject go && go) Object.Destroy(go);
                await NextFrames(3);

                foreach (var m in new[] { clMotionAsset, hyMotionAsset })
                {
                    var clipAsset = SkillAnimationClipField.Resolve(m);
                    int rc = AssetCacheManager.Instance.FindOrgObjCache(clipAsset)?.RefCount ?? 0;
                    Require(rc == 0, $"Clip {clipAsset.name} leaked RefCount={rc}");
                }
                Require(SkillPlayback.LegacyCoroutineLaunchCount == 0, $"LegacyCoroutineLaunchCount must be 0 (got {SkillPlayback.LegacyCoroutineLaunchCount})");

                Debug.Log($"BASE_ANIMATION_REGRESSION PASS assertions={assertions} legacyCoroutines={SkillPlayback.LegacyCoroutineLaunchCount}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                if (db)
                {
                    foreach (var b in addedBuffs)
                    {
                        db.overTimeEffects.Remove(b);
                        db.IdManager.idToKey.RemoveAll(k => k.key == b.uid);
                    }
                    typeof(StringIdManager).GetField("runtimeInited", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(db.IdManager, false);
                    (typeof(OverTimeEffectObject).GetField("OverTimeEffectDic", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(db) as IDictionary)?.Clear();
                    typeof(OverTimeEffectObject).GetField("runtimeInited", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.SetValue(null, false);
                }
                foreach (var obj in cleanup)
                    if (obj) Object.Destroy(obj);
            }
        }

        private static async Task VerifyBaseClipPlayback(EntityComponent actor, Animator animator, Transform bone,
            SkillMotion run, SkillMotion upper, SkillMotion nonLoop)
        {
            bool Play(SkillMotion motion) => actor.PlaySkillMotion(motion, MakeCastState(actor), out _);
            Require(run.KeepBasePlaying && Play(run), "Base Clip keeps playing by default");
            var player = animator.GetComponent<SkillClipPlayer>();
            await WaitUntil(() => player.BaseCurrentTime > 0.15d, "Run advances before first overlay");
            Require(Play(upper), "Overlay on default base");
            await WaitUntil(() => Near(player.OverlayRootWeight, 1f), "Default base covered");
            double covered = player.BaseCurrentTime;
            await WaitSeconds(0.10f);
            double advanced = player.BaseCurrentTime;
            Require(advanced > covered + 0.05d && Near(player.BaseRootWeight, 0f), "Default base advances at zero weight");
            await WaitUntil(() => !player.HasOverlayClip, "Overlay fades back to continuing base");
            Require(player.BaseCurrentTime > advanced && Near(bone.localPosition.x, Mathf.Repeat((float)player.BaseCurrentTime, 1f), 0.04f),
                "Default clip blends back to its running pose");
            Debug.Log($"BASE_CLIP continuous hidden={covered:F3}->{advanced:F3} returned={player.BaseCurrentTime:F3} boneX={bone.localPosition.x:F3}");

            var restart = run.Copy();
            restart.KeepBasePlaying = false;
            Require(Play(restart) && player.BaseCurrentTime > advanced, "Changing the option on an active clip does not restart it");

            // Fix 3: During blend-in while base clip is still visible, base clip must NOT freeze prematurely
            var slowBlendUpper = upper.Copy();
            slowBlendUpper.clipBlendInSeconds = 0.20f;
            slowBlendUpper.clipBlendOutSeconds = 0.12f;
            Require(Play(slowBlendUpper), "Overlay with blend-in on restartable base");
            await WaitUntil(() => player.OverlayRootWeight > 0.08f && player.OverlayRootWeight < 0.75f, "Enter mid blend-in");
            double midBlendStart = player.BaseCurrentTime;
            await WaitSeconds(0.05f);
            Require(player.BaseCurrentTime > midBlendStart + 0.01d,
                $"Restartable base must stay fluid during visible blend-in (before={midBlendStart:0.###}, now={player.BaseCurrentTime:0.###}, ovW={player.OverlayRootWeight:0.###})");

            await WaitUntil(() => player.OverlayRootWeight >= 0.9999f, "Restartable base fully covered");
            double held = player.BaseCurrentTime;
            player.SetPlaySpeed(0f);
            player.SetPlaySpeed(1f);
            await WaitSeconds(0.1f);
            Require(Math.Abs(player.BaseCurrentTime - held) < 0.001d && Near(player.BaseRootWeight, 0f), "Covered clip stays paused through hit lag");
            await WaitUntil(() => player.IsFadingOut, "Begin blending back to restarted base");
            double first = player.BaseCurrentTime;
            Require(first < 0.05d, "Base restarts at beginning of return blend");
            await WaitUntil(() => !player.HasOverlayClip, "Return blend completed");
            Debug.Log($"BASE_CLIP restart held={held:F3} fadeStart={first:F3} returned={player.BaseCurrentTime:F3} boneX={bone.localPosition.x:F3}");
            Require(player.BaseCurrentTime > 0.08d && player.BaseCurrentTime < 0.22d && Near(bone.localPosition.x, (float)player.BaseCurrentTime, 0.04f),
                "Base advances during blend without restarting a second time");

            var strike = new SkillMotion { state = "Skill", transitionSeconds = 0.02f };
            Require(Play(strike), "Animator State overlay on restartable clip");
            await WaitUntil(() => actor.HasActiveSkillState && player.OutputWeight <= 0.0001f, "State hides clip");
            actor.InterruptCast();
            await WaitUntil(() => Near(player.OutputWeight, 1f), "Interrupted state returns to clip");
            Require(player.BaseCurrentTime < 0.09d, "Interrupting foreground state restarts clip");
            var tail = nonLoop.Copy();
            tail.KeepBasePlaying = false;
            Require(!tail.enableClipBlend && Play(tail), "Non-loop restart without blending");
            await WaitUntil(() => player.BaseCurrentTime >= 0.2d, "Non-loop clip reached last frame");
            Require(Play(upper), "Cover held last frame");
            await WaitUntil(() => player.OverlayRootWeight >= 0.9999f, "Held frame hidden");
            player.StopOverlayClip();
            Require(player.BaseCurrentTime < 0.001d, "Non-loop clip restarts from first frame with blending off");
            await WaitUntil(() => player.BaseCurrentTime > 0.1d, "Restarted non-loop clip plays again");
            Require(Play(run) && Play(upper), "Switch back to continuous playback");
            await WaitUntil(() => player.OverlayRootWeight >= 0.9999f, "Continuous base hidden again");
            await WaitSeconds(0.1f);
            player.StopOverlayClip();
            Require(player.BaseCurrentTime > 0.05d, "Switching clip clears prior restart setting");
        }

        private static void ExecuteLegacyMecanim(EntityComponent actor, string stateName)
        {
            var root = SkillWorkbench.CreateSkillRoot(0, false);
            var node = SkillWorkbench.AddAction(root, "Animation", 0f);
            node.IntValues[0] = (int)AnimationAction.AnimTypes.Mecanim;
            while (node.StringValues.Count <= 1) node.StringValues.Add("");
            node.StringValues[1] = stateName;
            var ent = root.Entities.First(e => node.inputPort[1].uid.Contains(e.Uid + "#0"));
            ent.Type = EntityType.Dealer;
            var compiled = new CombatRoot().InitRoot(root);
            var rt = new GraphRuntimeState();
            compiled.InitRuntimeState(ref rt);
            rt.RootState.SetInvolvedEntity("Dealer", actor.mData);
            rt = rt.ForCast(actor.mData);
            compiled.ExecuteAction(compiled.NodeDic[node.Uid], rt);
        }

        private static async Task VerifyLegacyMecanimWithBases(
            RuntimeAnimatorController ctrl,
            SkillMotion nativeRun,
            SkillMotion bgRun,
            SkillMotion clipRunKeep,
            int runHash,
            int skillHash)
        {
            var clipRunRestart = clipRunKeep.Copy();
            clipRunRestart.KeepBasePlaying = false;
            int stabHash = Animator.StringToHash("Base Layer.Sub.Stab");
            int dup1Hash = Animator.StringToHash("Base Layer.Sub.Dup");
            int dup2Hash = Animator.StringToHash("Base Layer.Sub2.Dup");

            async Task CheckTwice(string label, SkillMotion baseMotion, string mecanimState, int expectedHash, bool usesPlayableBase, bool expectKeepPlaying, float expectedYAngle = -120f)
            {
                var (actor, anim, bone) = SpawnAnimatedActor("MecanimCompat_" + label, ctrl);
                try
                {
                    await NextFrames(2);
                    Require(actor.PlaySkillMotion(baseMotion, MakeCastState(actor), out string err) && err == null, $"{label}: start base ({err})");
                    var player = anim.GetComponent<SkillClipPlayer>();
                    if (usesPlayableBase)
                    {
                        Require(player != null, $"{label}: SkillClipPlayer exists");
                        await WaitUntil(() => Near(player.OutputWeight, 1f), $"{label}: playable base ready");
                        await WaitSeconds(0.16f);
                    }
                    else
                    {
                        await WaitUntil(() => !anim.IsInTransition(0) && anim.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash, $"{label}: native Run ready");
                        await WaitSeconds(0.16f);
                    }

                    for (int round = 1; round <= 2; ++round)
                    {
                        double baseBefore = usesPlayableBase
                            ? (baseMotion.source == SkillMotion.Source.AnimatorState ? player.BaseStateInfo.normalizedTime : player.BaseCurrentTime)
                            : 0d;

                        ExecuteLegacyMecanim(actor, mecanimState);
                        await WaitSeconds(0.12f);
                        var fgInfo = anim.GetCurrentAnimatorStateInfo(0);
                        float strikeAngleDiff = Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, expectedYAngle, 0f));
                        Require(actor.HasActiveSkillState && fgInfo.fullPathHash == expectedHash && fgInfo.normalizedTime < 1f,
                            $"{label} round {round}: foreground active (active={actor.HasActiveSkillState}, hash={fgInfo.fullPathHash}, expected={expectedHash}, norm={fgInfo.normalizedTime:0.###})");
                        if (usesPlayableBase)
                            Require(Near(player.OutputWeight, 0f), $"{label} round {round}: playable base ducked to 0 (got {player.OutputWeight:0.###})");
                        Require(strikeAngleDiff < 5f, $"{label} round {round}: expected pose {expectedYAngle}deg visible (diff={strikeAngleDiff:0.1})");

                        await WaitUntil(() => !actor.HasActiveSkillState, $"{label} round {round}: strike completes");
                        if (usesPlayableBase)
                            await WaitUntil(() => Near(player.OutputWeight, 1f), $"{label} round {round}: playable base weight restores to 1");
                        else
                            await WaitUntil(() => !anim.IsInTransition(0) && anim.GetCurrentAnimatorStateInfo(0).fullPathHash == runHash,
                                $"{label} round {round}: native Run state restores");
                        await NextFrames(2);
                        float runAngleDiff = Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f));
                        Require(runAngleDiff < 5f, $"{label} round {round}: Run pose 60deg restored (diff={runAngleDiff:0.1})");

                        if (usesPlayableBase && baseMotion.source == SkillMotion.Source.AnimatorState && expectKeepPlaying)
                        {
                            float after = player.BaseStateInfo.normalizedTime;
                            Require(player.BaseStateInfo.fullPathHash == runHash && after > baseBefore + 0.35f,
                                $"{label} round {round}: bg Run continued ({baseBefore:0.###} -> {after:0.###})");
                        }
                        else if (usesPlayableBase && baseMotion.source == SkillMotion.Source.AnimationClip)
                        {
                            double after = player.BaseCurrentTime;
                            if (expectKeepPlaying)
                                Require(after > baseBefore + 0.35d, $"{label} round {round}: clip Run continued ({baseBefore:0.###} -> {after:0.###})");
                            else
                                Require(after < 0.25d, $"{label} round {round}: clip Run restarted from 0 (after={after:0.###})");
                        }
                    }
                    Debug.Log($"MECANIM_COMPAT PASS case={label} state={mecanimState}");
                }
                finally
                {
                    if (actor) Object.Destroy(actor.gameObject);
                    await NextFrames(1);
                }
            }

            // Issue 1 + Issue 2: Consecutive 1st & 2nd Mecanim attacks across all 4 base configurations
            await CheckTwice("BgState_Skill", bgRun, "Skill", skillHash, usesPlayableBase: true, expectKeepPlaying: true);
            await CheckTwice("NativeState_Skill", nativeRun, "Skill", skillHash, usesPlayableBase: false, expectKeepPlaying: false);
            await CheckTwice("ClipKeep_Skill", clipRunKeep, "Skill", skillHash, usesPlayableBase: true, expectKeepPlaying: true);
            await CheckTwice("ClipRestart_Skill", clipRunRestart, "Skill", skillHash, usesPlayableBase: true, expectKeepPlaying: false);

            // Relative sub-state path ("Sub.Stab") and explicit full path ("Base Layer.Sub.Stab") across base modes
            await CheckTwice("BgState_SubRel", bgRun, "Sub.Stab", stabHash, usesPlayableBase: true, expectKeepPlaying: true);
            await CheckTwice("ClipKeep_SubRel", clipRunKeep, "Sub.Stab", stabHash, usesPlayableBase: true, expectKeepPlaying: true);
            await CheckTwice("NativeState_SubRel", nativeRun, "Sub.Stab", stabHash, usesPlayableBase: false, expectKeepPlaying: false);
            await CheckTwice("BgState_SubFull", bgRun, "Base Layer.Sub.Stab", stabHash, usesPlayableBase: true, expectKeepPlaying: true);

            // Explicit full/relative paths disambiguate same-layer duplicate sub-states ("Sub.Dup" 240deg vs "Sub2.Dup" 300deg)
            await CheckTwice("BgState_SubDup1", bgRun, "Base Layer.Sub.Dup", dup1Hash, usesPlayableBase: true, expectKeepPlaying: true, expectedYAngle: -120f);
            await CheckTwice("BgState_SubDup2", bgRun, "Base Layer.Sub2.Dup", dup2Hash, usesPlayableBase: true, expectKeepPlaying: true, expectedYAngle: -60f);
            await CheckTwice("BgState_Sub2DupRel", bgRun, "Sub2.Dup", dup2Hash, usesPlayableBase: true, expectKeepPlaying: true, expectedYAngle: -60f);

            // Unified strict resolution: bare sub-state short names ("Dup" and "Stab") are rejected identically without Editor/Player divergence
            var (dupActor, dupAnim, dupBone) = SpawnAnimatedActor("MecanimCompat_BareShortReject", ctrl);
            var warnings = new List<string>();
            void OnLog(string condition, string stack, LogType type)
            {
                if (type == LogType.Warning) warnings.Add(condition);
            }
            Application.logMessageReceived += OnLog;
            try
            {
                await NextFrames(2);
                // Direct StatePath / Check consistency assertions (no double-prefixing of "Base Layer.")
                var fullPathBinding = new SkillMotion { source = SkillMotion.Source.AnimatorState, layer = "Base Layer", state = "Base Layer.Sub.Stab" };
                Require(fullPathBinding.StatePath == "Base Layer.Sub.Stab", $"StatePath must not double-prefix layer (got {fullPathBinding.StatePath})");
                Require(fullPathBinding.Check(dupAnim) == null, "Binding with explicit full path must pass Check");
                Require(SkillMotion.ForLegacyMecanim("Skill").Check(dupAnim) == null, "Legacy Skill passes Check");
                Require(SkillMotion.ForLegacyMecanim("Sub.Stab").Check(dupAnim) == null, "Legacy Sub.Stab passes Check");
                Require(SkillMotion.ForLegacyMecanim("Base Layer.Sub.Stab").Check(dupAnim) == null, "Legacy Base Layer.Sub.Stab passes Check");
                Require(SkillMotion.ForLegacyMecanim("Dup").Check(dupAnim) != null, "Bare duplicate short name Dup must fail Check");
                Require(SkillMotion.ForLegacyMecanim("Stab").Check(dupAnim) != null, "Bare sub-state short name Stab must fail Check");
                Require(new SkillMotion { source = SkillMotion.Source.AnimatorState, layer = "Base Layer", state = "Stab" }.Check(dupAnim) != null,
                    "Binding with bare sub-state short name Stab must fail Check");

                // Custom non-default layer name ("UpperBody") resolves dynamically without hardcoding "Base Layer"
                Require(SkillMotion.ForLegacyMecanim("UpperOnly").TryResolveAnimatorState(dupAnim, out int upperLayer, out int upperHash, out string upperPath, out string upperErr) &&
                        upperLayer == 1 && upperPath == "UpperBody.UpperOnly" && upperHash == Animator.StringToHash("UpperBody.UpperOnly") && upperErr == null,
                    $"Custom layer state UpperOnly resolves dynamically to layer 1 (layer={upperLayer}, path={upperPath}, err={upperErr})");
                Require(SkillMotion.ForLegacyMecanim("UpperBody.SharedTop").TryResolveAnimatorState(dupAnim, out int sharedUpperLayer, out int sharedUpperHash, out string sharedUpperPath, out string sharedUpperErr) &&
                        sharedUpperLayer == 1 && sharedUpperPath == "UpperBody.SharedTop" && sharedUpperHash == Animator.StringToHash("UpperBody.SharedTop") && sharedUpperErr == null,
                    $"Explicit custom layer path UpperBody.SharedTop resolves to layer 1 (layer={sharedUpperLayer}, path={sharedUpperPath}, err={sharedUpperErr})");
                Require(!SkillMotion.ForLegacyMecanim("SharedTop").TryResolveAnimatorState(dupAnim, out _, out _, out _, out string crossErr, out bool crossAmbiguous) &&
                        crossAmbiguous && crossErr != null && crossErr.Contains("Base Layer.SharedTop") && crossErr.Contains("UpperBody.SharedTop"),
                    $"Cross-layer duplicate SharedTop must fail with both layer paths (err={crossErr})");
                Require(new SkillMotion { source = SkillMotion.Source.AnimatorState, layer = "Base Layer", state = "UpperBody.UpperOnly" }
                        .TryResolveAnimatorState(dupAnim, out int explicitCrossLayer, out _, out string explicitCrossPath, out _) &&
                        explicitCrossLayer == 1 && explicitCrossPath == "UpperBody.UpperOnly",
                    "Explicit custom layer prefix in binding resolves to UpperBody without double-prefixing");

                Require(dupActor.PlaySkillMotion(bgRun, MakeCastState(dupActor), out _), "BareShortReject: start bgRun");
                var dupPlayer = dupAnim.GetComponent<SkillClipPlayer>();
                await WaitUntil(() => Near(dupPlayer.OutputWeight, 1f), "BareShortReject: bgRun active");

                var nested = new SkillMotion { layer = "Base Layer", state = "UpperBody.SharedTop", transitionSeconds = 0f };
                int expected = Animator.StringToHash("Base Layer.UpperBody.SharedTop");
                Require(nested.TryResolveAnimatorState(dupAnim, out int selectedLayer, out int selectedHash, out var selectedPath, out _) &&
                        selectedLayer == 0 && selectedHash == expected && selectedPath == nested.StatePath,
                    $"Configured layer must win over another layer's prefix (display={nested.StatePath}, resolved={selectedPath})");
                Require(dupActor.PlaySkillMotion(nested, MakeCastState(dupActor), out _), "Play layer-relative state with colliding prefix");
                await WaitSeconds(0.08f);
                Require(dupAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == expected &&
                        dupAnim.GetCurrentAnimatorStateInfo(1).fullPathHash != sharedUpperHash &&
                        Quaternion.Angle(dupBone.localRotation, Quaternion.Euler(0f, -120f, 0f)) < 5f,
                    $"Selected layer must show the strike without touching UpperBody (bone={dupBone.localEulerAngles.y:F1})");
                Debug.Log($"LAYER_PATH PASS selected={selectedPath} boneY={dupBone.localEulerAngles.y:F1}");
                await WaitUntil(() => !dupActor.HasActiveSkillState && Near(dupPlayer.OutputWeight, 1f), "Run resumes after nested strike");
                await NextFrames(2);

                warnings.Clear();
                ExecuteLegacyMecanim(dupActor, "Dup");
                await NextFrames(2);
                Require(warnings.Any(w => w.Contains("Base Layer.Sub.Dup") && w.Contains("Base Layer.Sub2.Dup")),
                    "Duplicate sub-state short name Dup must warn with conflicting full paths");
                Require(!dupActor.HasActiveSkillState && Near(dupPlayer.OutputWeight, 1f) &&
                        Quaternion.Angle(dupBone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                    "Ambiguous duplicate short name Dup must keep active Run base intact");

                warnings.Clear();
                ExecuteLegacyMecanim(dupActor, "Stab");
                await NextFrames(2);
                Require(warnings.Any(w => w.Contains("Stab") && w.Contains("Base Layer.Sub.Stab")),
                    "Bare sub-state short name Stab must warn with required sub-state path");
                Require(!dupActor.HasActiveSkillState && Near(dupPlayer.OutputWeight, 1f) &&
                        Quaternion.Angle(dupBone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                    "Bare sub-state short name Stab must keep active Run base intact");
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                if (dupActor) Object.Destroy(dupActor.gameObject);
                await NextFrames(1);
            }
        }

        private static (EntityComponent actor, SkillOwnedPrefabSlot pendingSlot) SpawnPendingModelActor(string name)
        {
            const System.Reflection.BindingFlags Fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var go = new GameObject(name);
            go.SetActive(false);
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = ResolveTemplateUid();
            var slotGo = new GameObject("PendingModelSlot");
            slotGo.transform.SetParent(go.transform, false);
            var slot = slotGo.AddComponent<SkillOwnedPrefabSlot>();
            slot.enabled = false;
            var stateField = typeof(SkillOwnedPrefabSlot).GetField("state", Fields);
            stateField.SetValue(slot, Enum.Parse(stateField.FieldType, "Loading"));
            typeof(EntityComponent).GetField("modelSlot", Fields).SetValue(actor, slot);
            go.SetActive(true);
            actor.AvailableForInteraction = true;
            return (actor, slot);
        }

        private static (Animator animator, Transform bone) AttachLoadedModelAndReplay(EntityComponent actor, SkillOwnedPrefabSlot pendingSlot, RuntimeAnimatorController ctrl)
        {
            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            if (pendingSlot) Object.DestroyImmediate(pendingSlot.gameObject);
            typeof(EntityComponent).GetField("modelSlot", Flags).SetValue(actor, null);
            var boneGo = new GameObject("Bone");
            boneGo.transform.SetParent(actor.transform, false);
            var anim = actor.gameObject.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            typeof(EntityComponent).GetField("skillAnimator", Flags).SetValue(actor, null);
            typeof(EntityComponent).GetMethod("ReplayPendingMotion", Flags).Invoke(actor, null);
            if (actor.TryGetComponent<HitReactionClipPlayer>(out var reaction))
                reaction.ResumeWithModel();
            return (anim, boneGo.transform);
        }

        private static async Task VerifyDelayedModelLoadResolution(
            RuntimeAnimatorController ctrl,
            SkillMotion bgRun,
            int runHash,
            int skillHash)
        {
            int stabHash = Animator.StringToHash("Base Layer.Sub.Stab");
            int dup2Hash = Animator.StringToHash("Base Layer.Sub2.Dup");

            async Task CheckDelayedPlay(string label, string stateInput, int expectedHash, float expectedYAngle, bool useBinding = false)
            {
                var (actor, slot) = SpawnPendingModelActor("DelayedModel_" + label);
                try
                {
                    await NextFrames(1);
                    Require(actor.IsModelLoading && !actor.SkillAnimator, $"{label}: actor begins in IsModelLoading state");
                    Require(actor.PlaySkillMotion(bgRun, MakeCastState(actor), out string baseErr) && baseErr == null, $"{label}: queue pending base ({baseErr})");
                    if (useBinding)
                    {
                        var binding = new SkillMotion { source = SkillMotion.Source.AnimatorState, layer = "Base Layer", state = stateInput, transitionSeconds = 0f };
                        Require(actor.PlaySkillMotion(binding, MakeCastState(actor), out string err) && err == null, $"{label}: queue pending binding ({err})");
                    }
                    else
                    {
                        ExecuteLegacyMecanim(actor, stateInput);
                    }
                    Require(actor.HasPendingMotion, $"{label}: overlay motion queued while model loading");

                    await WaitSeconds(0.14f);
                    var (anim, bone) = AttachLoadedModelAndReplay(actor, slot, ctrl);
                    await NextFrames(1);

                    var fgInfo = anim.GetCurrentAnimatorStateInfo(0);
                    var player = anim.GetComponent<SkillClipPlayer>();
                    Require(actor.HasActiveSkillState && fgInfo.fullPathHash == expectedHash,
                        $"{label}: delayed replay resolved exact state (active={actor.HasActiveSkillState}, hash={fgInfo.fullPathHash}, expected={expectedHash})");
                    Require(fgInfo.normalizedTime >= 0.18f && fgInfo.normalizedTime < 1f,
                        $"{label}: delayed replay caught up elapsed time (norm={fgInfo.normalizedTime:0.###})");
                    Require(player != null && Near(player.OutputWeight, 0f), $"{label}: bgRun ducked during caught-up foreground");
                    float poseDiff = Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, expectedYAngle, 0f));
                    Require(poseDiff < 5f, $"{label}: expected pose {expectedYAngle}deg visible (diff={poseDiff:0.1})");

                    await WaitUntil(() => !actor.HasActiveSkillState && Near(player.OutputWeight, 1f), $"{label}: completes and restores bgRun");
                    await NextFrames(2);
                    Require(Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f, $"{label}: Run pose 60deg restored");
                    Debug.Log($"DELAYED_MODEL PASS case={label} input={stateInput} norm={fgInfo.normalizedTime:0.###}");
                }
                finally
                {
                    if (actor) Object.Destroy(actor.gameObject);
                    await NextFrames(1);
                }
            }

            await CheckDelayedPlay("Legacy_Skill", "Skill", skillHash, -120f);
            await CheckDelayedPlay("Legacy_SubRel", "Sub.Stab", stabHash, -120f);
            await CheckDelayedPlay("Legacy_SubFull", "Base Layer.Sub.Stab", stabHash, -120f);
            await CheckDelayedPlay("Legacy_Sub2DupFull", "Base Layer.Sub2.Dup", dup2Hash, -60f);
            await CheckDelayedPlay("Binding_SubFull", "Base Layer.Sub.Stab", stabHash, -120f, useBinding: true);
            await CheckDelayedPlay("Binding_LayerCollision", "UpperBody.SharedTop",
                Animator.StringToHash("Base Layer.UpperBody.SharedTop"), -120f, useBinding: true);

            // Bare sub-state short names fail identically on delayed model replay with warning and preserve bgRun
            foreach (var bare in new[] { ("Stab", "Base Layer.Sub.Stab"), ("Dup", "Base Layer.Sub2.Dup") })
            {
                var (actor, slot) = SpawnPendingModelActor("DelayedModel_Reject_" + bare.Item1);
                var warnings = new List<string>();
                void OnLog(string condition, string stack, LogType type)
                {
                    if (type == LogType.Warning) warnings.Add(condition);
                }
                Application.logMessageReceived += OnLog;
                try
                {
                    await NextFrames(1);
                    Require(actor.PlaySkillMotion(bgRun, MakeCastState(actor), out _), $"DelayedReject_{bare.Item1}: queue bgRun");
                    ExecuteLegacyMecanim(actor, bare.Item1);
                    await WaitSeconds(0.05f);
                    var (anim, bone) = AttachLoadedModelAndReplay(actor, slot, ctrl);
                    var player = anim.GetComponent<SkillClipPlayer>();
                    Require(player != null, $"DelayedReject_{bare.Item1}: SkillClipPlayer created for bgRun");
                    await WaitUntil(() => Near(player.OutputWeight, 1f), $"DelayedReject_{bare.Item1}: bgRun finishes blending in");
                    await NextFrames(2);
                    Require(warnings.Any(w => w.Contains(bare.Item2)),
                        $"DelayedReject_{bare.Item1}: warning must mention candidate path {bare.Item2}");
                    Require(!actor.HasActiveSkillState && Near(player.OutputWeight, 1f) &&
                            player.BaseStateInfo.fullPathHash == runHash &&
                            Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                        $"DelayedReject_{bare.Item1}: rejected short name must keep bgRun intact (active={actor.HasActiveSkillState}, outW={player.OutputWeight:0.###}, baseHash={player.BaseStateInfo.fullPathHash}, boneY={bone.localEulerAngles.y:0.1})");
                }
                finally
                {
                    Application.logMessageReceived -= OnLog;
                    if (actor) Object.Destroy(actor.gameObject);
                    await NextFrames(1);
                }
            }

            // InterruptCast before model loads must cancel pending replay
            var (intActor, intSlot) = SpawnPendingModelActor("DelayedModel_Interrupted");
            try
            {
                await NextFrames(1);
                Require(intActor.PlaySkillMotion(bgRun, MakeCastState(intActor), out _), "DelayedInterrupt: queue bgRun");
                ExecuteLegacyMecanim(intActor, "Base Layer.Sub.Stab");
                Require(intActor.HasPendingMotion, "DelayedInterrupt: motion queued before interrupt");
                intActor.InterruptCast();
                Require(!intActor.HasPendingMotion, "DelayedInterrupt: InterruptCast clears pending overlay motion");
                await WaitSeconds(0.08f);
                var (anim, bone) = AttachLoadedModelAndReplay(intActor, intSlot, ctrl);
                var player = anim.GetComponent<SkillClipPlayer>();
                Require(player != null, "DelayedInterrupt: SkillClipPlayer created for bgRun");
                await WaitUntil(() => Near(player.OutputWeight, 1f), "DelayedInterrupt: bgRun active");
                await NextFrames(2);
                Require(!intActor.HasActiveSkillState && Near(player.OutputWeight, 1f) &&
                        Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                    "DelayedInterrupt: interrupted cast must NOT replay after model loads");
            }
            finally
            {
                if (intActor) Object.Destroy(intActor.gameObject);
                await NextFrames(1);
            }
        }

        private static async Task VerifyHitReactionPathResolution(
            RuntimeAnimatorController ctrl,
            SkillMotion bgRun,
            int runHash,
            int skillHash)
        {
            int stabHash = Animator.StringToHash("Base Layer.Sub.Stab");
            int dup2Hash = Animator.StringToHash("Base Layer.Sub2.Dup");

            HitReactionGraph MakeHitGraph(string name, string stateInput, bool legacyMecanim)
            {
                var graph = ScriptableObject.CreateInstance<HitReactionGraph>();
                graph.name = name;
                graph.entry.interruptCastOnEnter = false;
                graph.entry.minTriggerInterval = 0f;
                graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var node = SkillWorkbench.AddConfiguredAction(graph.RootSet, "Animation", 0, 0f, isHitReaction: true);
                if (legacyMecanim)
                {
                    node.IntValues[0] = (int)AnimationAction.AnimTypes.Mecanim;
                    while (node.StringValues.Count <= 1) node.StringValues.Add("");
                    node.StringValues[1] = stateInput;
                    node.motion = null;
                }
                else
                {
                    node.motion = new SkillMotion
                    {
                        source = SkillMotion.Source.AnimatorState,
                        layer = "Base Layer",
                        state = stateInput,
                        transitionSeconds = 0f
                    };
                }
                return graph;
            }

            HitReactionContext MakeHitCtx(EntityComponent victim, int seed) => new HitReactionContext
            {
                VictimRuntimeId = victim.mData.RuntimeId,
                HitDirection = Vector3.back,
                HitPoint = victim.transform.position,
                DamageAmount = 10f,
                CombatEventSeed = (ulong)seed,
                HitSegment = 1,
                SourceCastVersion = 1
            };

            var (actor, anim, bone) = SpawnAnimatedActor("HitReactionPathActor", ctrl);
            var createdGraphs = new List<HitReactionGraph>();
            var warnings = new List<string>();
            void OnLog(string condition, string stack, LogType type)
            {
                if (type == LogType.Warning) warnings.Add(condition);
            }
            Application.logMessageReceived += OnLog;
            try
            {
                await NextFrames(2);
                Require(actor.PlaySkillMotion(bgRun, MakeCastState(actor), out _), "HitPath: start bgRun");
                var clipPlayer = anim.GetComponent<SkillClipPlayer>();
                await WaitUntil(() => Near(clipPlayer.OutputWeight, 1f), "HitPath: bgRun active");

                var validCases = new (string label, string input, bool legacy, int hash, float angle)[]
                {
                    ("Binding_Skill", "Skill", false, skillHash, -120f),
                    ("Binding_SubRel", "Sub.Stab", false, stabHash, -120f),
                    ("Binding_SubFull", "Base Layer.Sub.Stab", false, stabHash, -120f),
                    ("Binding_LayerCollision", "UpperBody.SharedTop", false, Animator.StringToHash("Base Layer.UpperBody.SharedTop"), -120f),
                    ("Legacy_SubRel", "Sub.Stab", true, stabHash, -120f),
                    ("Legacy_Sub2DupFull", "Base Layer.Sub2.Dup", true, dup2Hash, -60f),
                };

                int seed = 100;
                foreach (var c in validCases)
                {
                    var g = MakeHitGraph("HitPath_" + c.label, c.input, c.legacy);
                    createdGraphs.Add(g);
                    Require(HitReactionRunner.TryStart(g, MakeHitCtx(actor, ++seed), out ulong runId) && runId != 0,
                        $"HitPath_{c.label}: runner starts");
                    await WaitUntil(() => actor.GetComponent<HitReactionClipPlayer>()?.HasMatchedMotion == true,
                        $"HitPath_{c.label}: matched motion");
                    var hp = actor.GetComponent<HitReactionClipPlayer>();
                    await WaitSeconds(0.08f);
                    var info = anim.GetCurrentAnimatorStateInfo(0);
                    Require(info.fullPathHash == c.hash && Near(clipPlayer.OutputWeight, 0f),
                        $"HitPath_{c.label}: exact state active & bgRun ducked (hash={info.fullPathHash}, expected={c.hash}, outW={clipPlayer.OutputWeight:0.###})");
                    Require(Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, c.angle, 0f)) < 5f,
                        $"HitPath_{c.label}: expected pose {c.angle}deg visible");
                    await WaitUntil(() => !hp.IsPlayingOrLoading && Near(clipPlayer.OutputWeight, 1f),
                        $"HitPath_{c.label}: finishes and restores bgRun");
                    await NextFrames(2);
                    Require(Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                        $"HitPath_{c.label}: Run 60deg restored");
                    Debug.Log($"HIT_PATH PASS case={c.label} input={c.input}");
                }

                // Bare sub-state short names rejected cleanly in HitReaction too, keeping bgRun intact
                foreach (var bare in new[] { ("Dup", "Base Layer.Sub.Dup", true), ("Stab", "Base Layer.Sub.Stab", false) })
                {
                    warnings.Clear();
                    var g = MakeHitGraph("HitPath_Reject_" + bare.Item1, bare.Item1, bare.Item3);
                    createdGraphs.Add(g);
                    Require(HitReactionRunner.TryStart(g, MakeHitCtx(actor, ++seed), out ulong rejectRunId) && rejectRunId != 0,
                        $"HitPath_Reject_{bare.Item1}: runner enters to evaluate motion node");
                    await NextFrames(2);
                    var hp = actor.GetComponent<HitReactionClipPlayer>();
                    Require(hp == null || !hp.HasMatchedMotion, $"HitPath_Reject_{bare.Item1}: bare short name must not match");
                    Require(warnings.Any(w => w.Contains(bare.Item2)),
                        $"HitPath_Reject_{bare.Item1}: warning must mention candidate path {bare.Item2}");
                    Require(Near(clipPlayer.OutputWeight, 1f) &&
                            Quaternion.Angle(bone.localRotation, Quaternion.Euler(0f, 60f, 0f)) < 5f,
                        $"HitPath_Reject_{bare.Item1}: bgRun must stay intact");
                }

                // Delayed model load during HitReaction with explicit full path ("Base Layer.Sub.Stab")
                var (pendingHitActor, pendingHitSlot) = SpawnPendingModelActor("HitPath_DelayedModel");
                try
                {
                    await NextFrames(1);
                    Require(pendingHitActor.PlaySkillMotion(bgRun, MakeCastState(pendingHitActor), out _), "HitDelayed: queue bgRun");
                    var g = MakeHitGraph("HitPath_DelayedFull", "Base Layer.Sub.Stab", legacyMecanim: true);
                    createdGraphs.Add(g);
                    Require(HitReactionRunner.TryStart(g, MakeHitCtx(pendingHitActor, ++seed), out ulong runId) && runId != 0,
                        "HitDelayed: runner starts while model loading");
                    await WaitUntil(() => pendingHitActor.GetComponent<HitReactionClipPlayer>()?.IsWaitingForModel == true,
                        "HitDelayed: HitReactionClipPlayer waits for model");
                    await WaitSeconds(0.08f);
                    var (delayedAnim, delayedBone) = AttachLoadedModelAndReplay(pendingHitActor, pendingHitSlot, ctrl);
                    await WaitUntil(() => pendingHitActor.GetComponent<HitReactionClipPlayer>()?.HasMatchedMotion == true,
                        "HitDelayed: resumes into matched sub-state when model arrives");
                    await NextFrames(2);
                    Require(delayedAnim.GetCurrentAnimatorStateInfo(0).fullPathHash == stabHash,
                        "HitDelayed: exact Base Layer.Sub.Stab playing after model load");
                    Require(Quaternion.Angle(delayedBone.localRotation, Quaternion.Euler(0f, -120f, 0f)) < 5f,
                        "HitDelayed: 240deg pose visible after model load");
                    var delayedHp = pendingHitActor.GetComponent<HitReactionClipPlayer>();
                    var delayedClipPlayer = delayedAnim.GetComponent<SkillClipPlayer>();
                    await WaitUntil(() => !delayedHp.IsPlayingOrLoading && delayedClipPlayer != null && Near(delayedClipPlayer.OutputWeight, 1f),
                        "HitDelayed: finishes and restores bgRun");
                    Debug.Log("HIT_PATH PASS case=DelayedModel_SubFull");
                }
                finally
                {
                    if (pendingHitActor) Object.Destroy(pendingHitActor.gameObject);
                    await NextFrames(1);
                }
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                foreach (var g in createdGraphs)
                    if (g) Object.Destroy(g);
                if (actor) Object.Destroy(actor.gameObject);
                await NextFrames(1);
            }
        }

        private static async Task NextFrames(int count)
        {
            for (int i = 0; i < count; i++) await Task.Yield();
        }

        private static async Task WaitSeconds(float seconds)
        {
            double target = EditorApplication.timeSinceStartup + seconds;
            while (EditorApplication.timeSinceStartup < target)
                await Task.Yield();
        }

        private static async Task WaitUntil(Func<bool> predicate, string detail, double timeoutSeconds = 8d)
        {
            double deadline = EditorApplication.timeSinceStartup + timeoutSeconds;
            while (!predicate())
            {
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new TimeoutException("等待超时：" + detail);
                await Task.Yield();
            }
        }
    }
}
