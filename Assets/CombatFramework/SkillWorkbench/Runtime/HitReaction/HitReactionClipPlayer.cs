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
        private int layer, hitState, animatorId;
        private int baselineAnimatorId, baselineLayer, baselineResumeState, lastHitState;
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
        internal bool IsWaitingForModel => state == State.WaitingForModel;
        internal bool HasMatchedMotion => state == State.Loading || state == State.PlayingClip || state == State.PlayingState;
        internal bool IsWaitingForDuration(ulong owner, ulong id) => victimId == owner && runId == id && extendForMotion &&
            (IsWaitingForModel || state == State.Loading || state == State.PlayingState);
        private BaseResLoaderAsyncMono ownerLoader;
        private double Elapsed => Math.Max(0d, CombatClock.Now() - startedAt -
            (UnitHitLagDriver.AccumulatedDelay(actorId) - initialLag));

        internal static void InterruptActiveCast(EntityComponent actor)
        {
            actor.LeaveSkillStateForReaction();
            actor.InterruptCast();
            foreach (var player in actor.GetComponentsInChildren<SkillClipPlayer>(true)) player.StopOverlayClip();
        }

        internal static bool IsPlayingOn(EntityComponent actor)
        {
            var reaction = actor ? SkillActorBindings.For(actor).Reaction : null;
            return reaction && reaction.HasMatchedMotion;
        }

        internal static bool IsPlayingStateOn(EntityComponent actor, int targetLayer)
        {
            var reaction = actor ? SkillActorBindings.For(actor).Reaction : null;
            return reaction && reaction.state == State.PlayingState && reaction.layer == targetLayer;
        }

        internal static void UpdateBaselineResumeState(EntityComponent actor, Animator animator, int targetLayer, int stateHash)
        {
            if (!actor || !animator || !actor.TryGetComponent<HitReactionClipPlayer>(out var reaction)) return;
            if (reaction.state != State.PlayingState || reaction.baselineLayer != targetLayer) return;
            if (reaction.baselineAnimatorId != animator.GetInstanceID()) return;
            reaction.baselineResumeState = stateHash != reaction.hitState ? stateHash : 0;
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
            return SkillActorBindings.For(actor).HasCastClip();
        }

        public bool Play(ulong actorRuntimeId, ulong victimRuntimeId, ulong reactionRunId, SkillMotion binding, bool countDuration = true)
        {
            if (GameSkillPaths.PresentationDisabled) return false;
            StopClip();
            var actor = GameManager.FindEntityInstance(actorRuntimeId);
            if (!actor || actor.gameObject != gameObject || binding == null || binding.CheckConfigOnly() != null ||
                HitReactionRunner.IsReactionInterrupted(victimRuntimeId, reactionRunId)) return false;
            // Cast interruption, if requested, already happened once at entry. A later cast owns its animation.
            if (YieldToCast(actor)) return true;
            SkillActorBindings.For(actor).Reaction = this;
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
            animatorId = animator.GetInstanceID();
            if (binding.source == SkillMotion.Source.AnimatorState)
            {
                if (!binding.TryResolveAnimatorState(animator, out layer, out hitState, out _, out string resolveError, out bool isPathAmbiguity))
                {
                    if (isPathAmbiguity && !string.IsNullOrEmpty(resolveError))
                        Debug.LogWarning("受击动作 · " + resolveError, this);
                    StopClip();
                    return false;
                }
                int current = animator.GetCurrentAnimatorStateInfo(layer).fullPathHash;
                var ownerActor = GameManager.FindEntityInstance(actorId);
                if (ownerActor && ownerActor.TryGetBaseAnimatorState(animator, layer, out int baseHash))
                {
                    baselineAnimatorId = animatorId;
                    baselineLayer = layer;
                    baselineResumeState = baseHash != hitState ? baseHash : 0;
                }
                else if (baselineAnimatorId != animatorId || baselineLayer != layer || current != lastHitState)
                {
                    baselineAnimatorId = animatorId;
                    baselineLayer = layer;
                    baselineResumeState = current != hitState ? current : 0;
                }
                lastHitState = hitState;
                issuedFrame = Time.frameCount;
                state = State.PlayingState;
                if (animator.TryGetComponent<SkillClipPlayer>(out var clipPlayer))
                    clipPlayer.SetBaseSuppressedByHitReaction(true);
                bool alreadyOnHit = current == hitState ||
                    (animator.IsInTransition(layer) && animator.GetNextAnimatorStateInfo(layer).fullPathHash == hitState);
                if (alreadyOnHit)
                    SkillClipPlayer.PlayForegroundState(animator, hitState, layer, (float)Elapsed);
                else
                    SkillClipPlayer.PlayForegroundState(animator, hitState, layer, (float)Elapsed, Mathf.Max(0f, binding.transitionSeconds));
                return true;
            }
            var clip = binding.transientClip;
#if UNITY_EDITOR
            if (!clip && binding.clipBinding?.HasValue != true) clip = binding.legacyClip;
#endif
            if (clip) return StartClip(animator, clip);
            var loader = ownerLoader = GetComponent<BaseResLoaderAsyncMono>();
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
            if (animator.TryGetComponent<SkillClipPlayer>(out var clipPlayer))
                clipPlayer.SetBaseSuppressedByHitReaction(true);
            motion = AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
            if (!clip.isLooping) motion.SetDuration(clip.length);
            motion.SetTime(clip.isLooping && clip.length > 0f ? elapsed % clip.length : elapsed);
            SetPlaySpeed(UnitHitLagDriver.GetTimeScale(actorId));
            graph.Evaluate(0f);
            state = State.PlayingClip;
            ExtendForMotion(clip.isLooping ? 0f : (float)(clip.length - elapsed));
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
            if (state != State.PlayingState || Time.frameCount == issuedFrame) return;
            var actor = GameManager.FindEntityInstance(actorId);
            var animator = actor ? actor.SkillAnimator : null;
            if (!animator || animator.GetInstanceID() != animatorId) return;
            bool inTransition = animator.IsInTransition(layer);
            var info = inTransition ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer);
            if (!inTransition && (info.fullPathHash != hitState || (!info.loop && info.normalizedTime >= 1f)))
                StopClip();
            else if (extendForMotion && info.fullPathHash == hitState)
                ExtendForMotion(info.loop ? 0f : info.length * Mathf.Clamp01(1f - info.normalizedTime));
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
                var loader = ownerLoader;
                if (!loader || !loader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, slot) || loadingElapsed > 30f) StopClip();
            }
            if (state == State.PlayingClip && (!motion.IsValid() || motion.GetTime() >= motion.GetDuration())) StopClip();
        }

        internal void OnActorExit(ulong id)
        {
            if (actorId == id) StopClip(false);
            baselineAnimatorId = baselineLayer = baselineResumeState = lastHitState = 0;
        }

        internal void EndRun(ulong owner, ulong id, HitReactionEndReason reason)
        {
            if (victimId == owner && runId == id) StopClip(reason == HitReactionEndReason.Completed);
        }

        public void StopClip() => StopClip(true);

        private void StopClip(bool resume)
        {
            var actor = actorId != 0 ? GameManager.FindEntityInstance(actorId) : null;
            var animator = actor ? actor.SkillAnimator : null;
            if (animator && animator.TryGetComponent<SkillClipPlayer>(out var clipPlayer))
                clipPlayer.SetBaseSuppressedByHitReaction(false);
            if (resume && state == State.PlayingState)
            {
                if (animator && animator.isActiveAndEnabled && !HasCastMotion(actor))
                {
                    int targetResume = actor.TryGetBaseAnimatorState(animator, layer, out int activeBaseHash)
                        ? activeBaseHash
                        : (animator.GetInstanceID() == baselineAnimatorId && baselineLayer == layer ? baselineResumeState : 0);
                    if (targetResume != 0 && targetResume != hitState && animator.HasState(layer, targetResume))
                    {
                        var next = animator.IsInTransition(layer) ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer);
                        if (next.fullPathHash == hitState) SkillClipPlayer.PlayForegroundState(animator, targetResume, layer, 0f, .04f);
                    }
                }
            }
            if (graph.IsValid()) graph.Destroy();
            graph = default;
            motion = default;
            var loader = ownerLoader;
            ownerLoader = null;
            if (loader && state == State.Loading) loader.OnDestroyObj(this);
            if (loader && ownsClip) loader.ClearAnimationClip(this, slot);
            ownsClip = false;
            extendForMotion = false;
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
