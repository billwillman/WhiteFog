using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    public sealed class HitReactionClipPlayer : MonoBehaviour, ICustomLoaderEvent
    {
        private enum State { Idle, WaitingForModel, Loading, PlayingClip, PlayingState }
        private State state;
        private ulong actorId, victimId, runId;
        private int layer, hitState, resumeState, animatorId;
        private static ulong nextSlot;
        private string slot, address;
        private bool ownsClip, extendForMotion;
        private int issuedFrame;
        private double startedAt, initialLag;
        private float loadingElapsed;
        private SkillMotion pending;
        private PlayableGraph graph;
        private AnimationClipPlayable motion;

        public MonoBehaviour CustomLoaderBehaviour => this;
        public static int TotalSkippedDueToActiveCastCount { get; private set; }
        public bool IsPlayingOrLoading => state != State.Idle;
        private BaseResLoaderAsyncMono OwnerLoader => GetComponent<BaseResLoaderAsyncMono>();
        private double Elapsed => Math.Max(0d, CombatClock.Now() - startedAt -
            (UnitHitLagDriver.AccumulatedDelay(actorId) - initialLag));

        internal static void InterruptActiveCast(EntityComponent actor)
        {
            actor.LeaveSkillStateForReaction();
            actor.InterruptCast();
            foreach (var player in actor.GetComponentsInChildren<SkillClipPlayer>(true)) player.StopClip();
        }

        internal static bool YieldToCast(EntityComponent actor)
        {
            if (!HasCastMotion(actor)) return false;
            TotalSkippedDueToActiveCastCount++;
            return true;
        }

        internal static bool HasCastMotion(EntityComponent actor)
        {
            if (actor.HasPendingMotion || actor.HasActiveSkillState) return true;
            foreach (var player in actor.GetComponentsInChildren<SkillClipPlayer>(true))
                if (player.IsPlayingOrLoading) return true;
            return false;
        }

        public bool Play(ulong actorRuntimeId, ulong victimRuntimeId, ulong reactionRunId, SkillMotion binding, bool countDuration = true)
        {
            StopClip();
            var actor = GameManager.FindEntityInstance(actorRuntimeId);
            if (!actor || actor.gameObject != gameObject || binding == null || binding.CheckConfigOnly() != null ||
                HitReactionRunner.IsReactionInterrupted(victimRuntimeId, reactionRunId)) return false;
            // Cast interruption, if requested, already happened once at entry. A later cast owns its animation.
            if (YieldToCast(actor)) return true;
            HitReactionRunner.TrackMotion(victimRuntimeId, reactionRunId, actorRuntimeId);
            actorId = actorRuntimeId;
            victimId = victimRuntimeId;
            runId = reactionRunId;
            startedAt = CombatClock.Now();
            initialLag = UnitHitLagDriver.AccumulatedDelay(actorId);
            pending = binding;
            extendForMotion = countDuration && actorId == victimId;
            state = State.WaitingForModel;
            enabled = true;
            if (actor.SkillAnimator) return TryStartOn(actor.SkillAnimator);
            if (actor.IsModelLoading) return true;
            StopClip();
            return false;
        }

        public bool Play(ulong victimRuntimeId, ulong reactionRunId, AnimationClip clip) =>
            Play(victimRuntimeId, victimRuntimeId, reactionRunId,
                new SkillMotion { source = SkillMotion.Source.AnimationClip, transientClip = clip });

        public bool PlayAddress(ulong victimRuntimeId, ulong reactionRunId, string path) =>
            Play(victimRuntimeId, victimRuntimeId, reactionRunId, new SkillMotion {
                source = SkillMotion.Source.AnimationClip, clipBinding = new SkillAnimationClipBinding { path = path }
            });

        private bool TryStartOn(Animator animator)
        {
            try { return StartOn(animator); }
            catch (Exception error)
            {
                StopClip();
                Debug.LogException(error, this);
                return false;
            }
        }

        private bool StartOn(Animator animator)
        {
            var binding = pending;
            pending = null;
            if (binding.Check(animator) != null) { StopClip(); return false; }
            animatorId = animator.GetInstanceID();
            if (binding.source == SkillMotion.Source.AnimatorState)
            {
                layer = animator.GetLayerIndex(binding.layer);
                hitState = Animator.StringToHash(binding.StatePath);
                resumeState = animator.GetCurrentAnimatorStateInfo(layer).fullPathHash;
                issuedFrame = Time.frameCount;
                animator.CrossFadeInFixedTime(hitState, Mathf.Max(0f, binding.transitionSeconds), layer, (float)Elapsed);
                state = State.PlayingState;
                return true;
            }
            var clip = binding.transientClip;
#if UNITY_EDITOR
            if (!clip && binding.clipBinding?.HasValue != true) clip = binding.legacyClip;
#endif
            if (clip) return StartClip(animator, clip);
            var loader = OwnerLoader;
            if (!loader || binding.clipBinding == null || !binding.clipBinding.TryGetAddress(out address))
            {
                StopClip();
                return false;
            }
            SkillPreviewResources.EnsureInitialized();
            slot = "reaction_" + (++nextSlot).ToString();
            if (GameSkillPaths.UseAsyncPresentation)
            {
                state = State.Loading;
                if (loader.LoadAnimationClipAsync(address, this, slot)) return true;
            }
            else
            {
                clip = loader.LoadAnimationClip(this, address, slot);
                ownsClip = clip;
                if (clip) return StartClip(animator, clip);
            }
            StopClip();
            return false;
        }

        private bool StartClip(Animator animator, AnimationClip clip)
        {
            double elapsed = Elapsed;
            if (clip.legacy || (!clip.isLooping && elapsed >= clip.length))
            {
                StopClip();
                return false;
            }
            motion = AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
            if (!clip.isLooping) motion.SetDuration(clip.length);
            motion.SetTime(clip.isLooping && clip.length > 0f ? elapsed % clip.length : elapsed);
            SetPlaySpeed(UnitHitLagDriver.GetTimeScale(actorId));
            graph.Evaluate(0f);
            state = State.PlayingClip;
            if (!clip.isLooping) ExtendForMotion((float)(clip.length - elapsed));
            return true;
        }

        public bool OnLoaded(UnityEngine.Object asset, BaseResLoaderAsyncType type, string resName, string tag)
        {
            if (state != State.Loading || resName != slot || type != BaseResLoaderAsyncType.AnimationClipAsset) return false;
            // Returning false lets the loader dispose the delivery. No accepted reference exists yet.
            state = State.Idle;
            var actor = GameManager.FindEntityInstance(actorId);
            if (asset is AnimationClip clip && actor && actor.SkillAnimator && actor.SkillAnimator.GetInstanceID() == animatorId &&
                !HitReactionRunner.IsReactionInterrupted(victimId, runId) && !YieldToCast(actor))
            {
                try
                {
                    if (StartClip(actor.SkillAnimator, clip)) { ownsClip = true; return true; }
                }
                catch (Exception ex) { Debug.LogException(ex, this); }
            }
            StopClip();
            return false;
        }

        public void SetPlaySpeed(float speed)
        {
            if (motion.IsValid()) motion.SetSpeed(Mathf.Max(0f, speed));
        }

        private void ExtendForMotion(float remaining)
        {
            if (extendForMotion)
                HitReactionRunner.ExtendActiveReactionDuration(victimId, runId, remaining);
            extendForMotion = false;
        }

        private void LateUpdate()
        {
            if (!extendForMotion || state != State.PlayingState) return;
            var actor = GameManager.FindEntityInstance(actorId);
            var animator = actor ? actor.SkillAnimator : null;
            if (!animator || animator.GetInstanceID() != animatorId) return;
            var info = animator.IsInTransition(layer) ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer);
            if (info.fullPathHash == hitState && !info.loop)
                ExtendForMotion(info.length * Mathf.Clamp01(1f - info.normalizedTime));
        }

        internal void ResumeWithModel()
        {
            if (state == State.WaitingForModel) Update();
        }

        private void Update()
        {
            var actor = GameManager.FindEntityInstance(actorId);
            if (!actor || HitReactionRunner.IsReactionInterrupted(victimId, runId)) { StopClip(); return; }
            if (YieldToCast(actor)) { StopClip(); return; }
            var animator = actor.SkillAnimator;
            if (state == State.WaitingForModel)
            {
                if (animator) TryStartOn(animator);
                else if (!actor.IsModelLoading) StopClip();
                return;
            }
            if (!animator || !animator.isActiveAndEnabled || animator.GetInstanceID() != animatorId) { StopClip(); return; }
            if (state == State.Loading)
            {
                loadingElapsed += Time.unscaledDeltaTime;
                var loader = OwnerLoader;
                if (!loader || !loader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, slot) || loadingElapsed > 30f) StopClip();
            }
            if (state == State.PlayingClip && (!motion.IsValid() || motion.GetTime() >= motion.GetDuration())) StopClip();
            if (state == State.PlayingState && Time.frameCount != issuedFrame && !animator.IsInTransition(layer))
            {
                var info = animator.GetCurrentAnimatorStateInfo(layer);
                if (info.fullPathHash != hitState || (!info.loop && info.normalizedTime >= 1f)) StopClip();
            }
        }

        internal void OnActorExit(ulong id)
        {
            if (actorId == id) StopClip(false);
        }

        internal void EndRun(ulong owner, ulong id, HitReactionEndReason reason)
        {
            if (victimId == owner && runId == id) StopClip(reason == HitReactionEndReason.Completed);
        }

        public void StopClip() => StopClip(true);

        private void StopClip(bool resume)
        {
            if (resume && state == State.PlayingState)
            {
                var actor = GameManager.FindEntityInstance(actorId);
                var animator = actor ? actor.SkillAnimator : null;
                if (animator && animator.GetInstanceID() == animatorId && animator.isActiveAndEnabled &&
                    !HasCastMotion(actor) && resumeState != hitState && animator.HasState(layer, resumeState) &&
                    animator.GetCurrentAnimatorStateInfo(layer).fullPathHash == hitState &&
                    !animator.IsInTransition(layer))
                    animator.CrossFadeInFixedTime(resumeState, .04f, layer);
            }
            if (graph.IsValid()) graph.Destroy();
            graph = default;
            motion = default;
            var loader = OwnerLoader;
            if (loader && state == State.Loading) loader.OnDestroyObj(this);
            if (loader && ownsClip) loader.ClearAnimationClip(this, slot);
            ownsClip = false;
            actorId = victimId = runId = 0;
            loadingElapsed = 0f;
            pending = null;
            slot = address = null;
            state = State.Idle;
            enabled = false;
        }

        private void Awake() => enabled = false;

        private void OnDisable()
        {
            if (state != State.Idle || ownsClip || graph.IsValid()) StopClip(false);
        }
        private void OnDestroy() => StopClip(false);
    }
}
