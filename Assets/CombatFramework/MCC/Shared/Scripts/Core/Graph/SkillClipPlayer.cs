using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    public sealed class SkillClipPlayer : MonoBehaviour, ICustomLoaderEvent
    {
        private struct OutgoingSlot
        {
            public Playable playable;
            public BaseResLoaderAsyncMono loader;
            public string slotKey;
            public bool hasLoadedRef;
            public float startWeight;
            public int portIndex;
        }

        private const float DefaultBaseRestoreSeconds = 0.08f;

        private PlayableGraph playback;
        private AnimationPlayableOutput output;
        private AnimationMixerPlayable rootMixer;
        private AnimationMixerPlayable baseMixer;
        private AnimationMixerPlayable mixer;
        private Playable baseMotion;
        private AnimationClipPlayable motion;
        private readonly List<OutgoingSlot> outgoingClips = new List<OutgoingSlot>();
        private readonly List<OutgoingSlot> baseOutgoingClips = new List<OutgoingSlot>();

        private Animator target;
        private ulong animationOwnerId;
        private float playSpeed = 1f;

        // Active upper (overlay) clip state (mixer input 0)
        private bool hasActiveClip;
        private GraphRuntimeState cast;
        private BaseResLoaderAsyncMono ownerLoader;
        private string activeSlotKey;
        private bool hasLoadedRef;
        private bool activeClipLooping;
        private double fadeOutStartClipTime;
        private float outputWeight;

        private bool isBlendingIn;
        private float blendInDuration;
        private float blendInElapsed;
        private float blendInStartWeight;

        private bool isCrossfading;
        private float crossfadeDuration;
        private float crossfadeElapsed;

        private bool isFadingOut;
        private float blendOutDuration;
        private float fadeOutElapsed;
        private float fadeOutStartWeight;

        // Pending async upper (overlay) clip request
        private bool hasPendingLoad;
        private BaseResLoaderAsyncMono pendingLoader;
        private string pendingSlotKey;
        private string pendingAddress;
        private GraphRuntimeState pendingCast;
        private SkillClipBlendSettings pendingBlend;
        private double startedAt, initialLag;
        private float loadingElapsed;

        // The first input of baseMixer is either a clip or an independently ticking controller.
        private bool hasBaseMotion;
        private RuntimeAnimatorController baseController;
        private int baseLayer, baseStateHash;
        private BaseResLoaderAsyncMono baseOwnerLoader;
        private string baseActiveSlotKey;
        private bool baseHasLoadedRef;
        private AnimationClip baseClipRef;
        private string baseAddress;
        private bool baseClipLooping;
        private bool restartBaseClipOnReturn, baseClipSuspended;
        private float baseOutputWeight;
        private float baseDuckFactor = 1f;
        private float baseDuckOutDuration;
        private float baseRestoreDuration = DefaultBaseRestoreSeconds;
        private bool suppressedByHitReaction;

        private bool isBaseBlendingIn;
        private float baseBlendInDuration;
        private float baseBlendInElapsed;
        private float baseBlendInStartWeight;

        private bool isBaseCrossfading;
        private float baseCrossfadeDuration;
        private float baseCrossfadeElapsed;

        private bool isClearingBase;
        private float baseClearDuration;
        private float baseClearElapsed;
        private float baseClearStartWeight;

        // Pending async base clip request
        private bool hasPendingBaseLoad;
        private BaseResLoaderAsyncMono pendingBaseLoader;
        private string pendingBaseSlotKey;
        private string pendingBaseAddress;
        private SkillClipBlendSettings pendingBaseBlend;
        private double baseStartedAt, baseInitialLag;
        private float baseLoadingElapsed;

        private static int nextSlotSequence;

        public MonoBehaviour CustomLoaderBehaviour => this;
        public double CurrentTime => playback.IsValid() && motion.IsValid() ? motion.GetTime() : 0d;
        public double BaseCurrentTime => playback.IsValid() && baseMotion.IsValid() ? baseMotion.GetTime() : 0d;
        public bool IsPlayingOrLoading => hasPendingLoad || (hasActiveClip && !isFadingOut);
        public bool IsFadingOut => hasActiveClip && isFadingOut;
        public bool IsLoadingClip => hasPendingLoad;
        public bool HasOverlayClip => hasActiveClip;
        public bool HasBaseClip => hasBaseMotion && baseClipRef && !isClearingBase;
        public bool HasBaseClipOrPending => hasPendingBaseLoad || (hasBaseMotion && baseClipRef);
        internal bool HasBaseMotionOrPending => hasPendingBaseLoad || hasBaseMotion;
        internal bool HasBaseController => baseController && baseMotion.IsValid() && !isClearingBase;
        internal AnimatorStateInfo BaseStateInfo => HasBaseController
            ? ((AnimatorControllerPlayable)baseMotion).GetCurrentAnimatorStateInfo(baseLayer) : default;
        public bool IsLoadingBaseClip => hasPendingBaseLoad;
        public float OverlayWeight => hasActiveClip ? outputWeight : 0f;
        public float BaseWeight => hasBaseMotion ? baseOutputWeight * baseDuckFactor : 0f;
        public float BaseRootWeight => playback.IsValid() && rootMixer.IsValid() ? rootMixer.GetInputWeight(0) : 0f;
        public float OverlayRootWeight => playback.IsValid() && rootMixer.IsValid() ? rootMixer.GetInputWeight(1) : 0f;
        internal bool IsPlayingForCast(uint sourceCastVersion) =>
            sourceCastVersion != 0 &&
            ((hasPendingLoad && pendingCast.sourceCastVersion == sourceCastVersion) ||
             (hasActiveClip && !isFadingOut && !activeClipLooping && cast.sourceCastVersion == sourceCastVersion));
        public float OutputWeight => playback.IsValid() && output.IsOutputValid() ? output.GetWeight() : 0f;
        public int OutgoingClipCount => outgoingClips.Count;
        public int BaseOutgoingClipCount => baseOutgoingClips.Count;

        public void SetPlaySpeed(float speed)
        {
            playSpeed = Mathf.Max(0f, speed);
            if (motion.IsValid()) motion.SetSpeed(playSpeed);
            if (baseMotion.IsValid() && !baseClipSuspended) baseMotion.SetSpeed(playSpeed);
            for (int i = 0; i < outgoingClips.Count; i++)
            {
                if (outgoingClips[i].playable.IsValid())
                    outgoingClips[i].playable.SetSpeed(playSpeed);
            }
            for (int i = 0; i < baseOutgoingClips.Count; i++)
            {
                if (baseOutgoingClips[i].playable.IsValid())
                    baseOutgoingClips[i].playable.SetSpeed(playSpeed);
            }
        }

        public static int TotalPlayedCount { get; private set; }
        public static int TotalSkippedCount { get; private set; }

        public static void ResetDiagnostics()
        {
            TotalPlayedCount = 0;
            TotalSkippedCount = 0;
        }

        internal static void RecordPreExpiredSkip() => TotalSkippedCount++;

        internal void NotifyUpperAnimatorStateStarted(float transitionSeconds)
        {
            if (!hasBaseMotion && !hasPendingBaseLoad) return;
            baseDuckOutDuration = Mathf.Max(0f, transitionSeconds);
            if (hasBaseMotion && !hasActiveClip && baseDuckOutDuration <= 0.0001f)
            {
                baseDuckFactor = 0f;
                ApplyRootWeights();
            }
        }

        internal void SetBaseSuppressedByHitReaction(bool suppressed)
        {
            suppressedByHitReaction = suppressed;
            if (suppressed && hasBaseMotion && !hasActiveClip)
            {
                baseDuckFactor = 0f;
                ApplyRootWeights();
            }
        }

        public void Play(Animator animator, AnimationClip clip, GraphRuntimeState owner, double initialTime = 0d, SkillClipBlendSettings blend = default)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            CancelPendingLoad();
            if (!animator || !clip || owner.CastInterrupted)
            {
                StopOverlayClip();
                return;
            }
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                StopOverlayClip();
                return;
            }
            if (initialTime > 0d)
            {
                if (!clip.isLooping && initialTime >= clip.length)
                {
                    TotalSkippedCount++;
                    StopOverlayClip();
                    return;
                }
                if (clip.isLooping && clip.length > 0.0001f)
                    initialTime %= clip.length;
            }

            StartOrCrossfadeClip(animator, clip, owner, null, null, false, initialTime, blend);
            enabled = true;
            TotalPlayedCount++;
        }

        public bool PlayAddress(Animator animator, BaseResLoaderAsyncMono loader, string address, GraphRuntimeState owner, double initialTime = 0d, SkillClipBlendSettings blend = default)
        {
            if (GameSkillPaths.PresentationDisabled) return false;
            CancelPendingLoad();
            if (!animator || !loader || string.IsNullOrEmpty(address) || owner.CastInterrupted)
            {
                StopOverlayClip();
                return false;
            }

            if (target && target != animator)
                ReleaseCurrent();

            SkillPreviewResources.EnsureInitialized();
            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;

            string slotKey = "clip_" + (++nextSlotSequence).ToString();
            if (GameSkillPaths.UseAsyncPresentation)
            {
                hasPendingLoad = true;
                pendingLoader = loader;
                pendingSlotKey = slotKey;
                pendingAddress = address;
                pendingCast = owner;
                pendingBlend = blend;
                startedAt = CombatClock.Now() - Math.Max(0d, initialTime);
                initialLag = UnitHitLagDriver.AccumulatedDelay(animationOwnerId);
                loadingElapsed = 0f;
                enabled = true;

                if (!loader.LoadAnimationClipAsync(address, this, slotKey))
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载失败：" + address, animator);
                    ClearPendingFieldsOnly();
                    StopOverlayClip();
                    return false;
                }
                return true;
            }

            var clip = loader.LoadAnimationClip(this, address, slotKey);
            if (!clip)
            {
                Debug.LogWarning("技能动作 AnimationClip 同步加载失败：" + address, animator);
                StopOverlayClip();
                return false;
            }
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                loader.ClearAnimationClip(this, slotKey);
                StopOverlayClip();
                return false;
            }
            if (initialTime > 0d)
            {
                if (!clip.isLooping && initialTime >= clip.length)
                {
                    TotalSkippedCount++;
                    loader.ClearAnimationClip(this, slotKey);
                    StopOverlayClip();
                    return true;
                }
                if (clip.isLooping && clip.length > 0.0001f)
                    initialTime %= clip.length;
            }

            StartOrCrossfadeClip(animator, clip, owner, loader, slotKey, true, initialTime, blend);
            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        public void PlayBase(Animator animator, AnimationClip clip, double initialTime = 0d, SkillClipBlendSettings blend = default)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            if (!animator || !clip) return;
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                return;
            }

            if (target && target != animator)
                ReleaseCurrent();

            if (!hasPendingBaseLoad && hasBaseMotion && baseClipRef == clip && target == animator)
            {
                SetBaseClipPlayback(blend);
                if (isClearingBase)
                    ResumeClearingBase(blend);
                return;
            }

            CancelPendingBaseLoad();
            if (initialTime > 0d)
            {
                if (clip.isLooping && clip.length > 0.0001f)
                    initialTime %= clip.length;
                else
                    initialTime = Math.Min(initialTime, clip.length);
            }

            StartOrCrossfadeBaseClip(animator, clip, null, null, null, false, initialTime, blend);
            enabled = true;
            TotalPlayedCount++;
        }

        public bool PlayBaseAddress(Animator animator, BaseResLoaderAsyncMono loader, string address, double initialTime = 0d, SkillClipBlendSettings blend = default)
        {
            if (GameSkillPaths.PresentationDisabled) return false;
            if (!animator || !loader || string.IsNullOrEmpty(address)) return false;

            if (target && target != animator)
                ReleaseCurrent();

            if (hasPendingBaseLoad && string.Equals(pendingBaseAddress, address, StringComparison.Ordinal) && target == animator)
            {
                pendingBaseBlend = blend;
                return true;
            }
            if (!hasPendingBaseLoad && hasBaseMotion && string.Equals(baseAddress, address, StringComparison.Ordinal) && target == animator)
            {
                SetBaseClipPlayback(blend);
                if (isClearingBase)
                    ResumeClearingBase(blend);
                return true;
            }

            CancelPendingBaseLoad();
            SkillPreviewResources.EnsureInitialized();
            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;

            string slotKey = "base_" + (++nextSlotSequence).ToString();
            if (GameSkillPaths.UseAsyncPresentation)
            {
                hasPendingBaseLoad = true;
                pendingBaseLoader = loader;
                pendingBaseSlotKey = slotKey;
                pendingBaseAddress = address;
                pendingBaseBlend = blend;
                baseStartedAt = CombatClock.Now() - Math.Max(0d, initialTime);
                baseInitialLag = UnitHitLagDriver.AccumulatedDelay(animationOwnerId);
                baseLoadingElapsed = 0f;
                enabled = true;

                if (!loader.LoadAnimationClipAsync(address, this, slotKey))
                {
                    Debug.LogWarning("基底动作 AnimationClip 异步加载失败：" + address, animator);
                    ClearPendingBaseFieldsOnly();
                    ShutdownPlaybackIfIdle();
                    return false;
                }
                return true;
            }

            var clip = loader.LoadAnimationClip(this, address, slotKey);
            if (!clip)
            {
                Debug.LogWarning("基底动作 AnimationClip 同步加载失败：" + address, animator);
                ShutdownPlaybackIfIdle();
                return false;
            }
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                loader.ClearAnimationClip(this, slotKey);
                ShutdownPlaybackIfIdle();
                return false;
            }
            if (initialTime > 0d)
            {
                if (clip.isLooping && clip.length > 0.0001f)
                    initialTime %= clip.length;
                else
                    initialTime = Math.Min(initialTime, clip.length);
            }

            StartOrCrossfadeBaseClip(animator, clip, address, loader, slotKey, true, initialTime, blend);
            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        public void ClearBaseClip(float fadeOutSeconds = 0f)
        {
            CancelPendingBaseLoad();
            if (!hasBaseMotion)
            {
                ShutdownPlaybackIfIdle();
                return;
            }

            float duration = Mathf.Max(0f, fadeOutSeconds);
            bool hidden = (hasActiveClip && outputWeight >= 0.9999f) || baseDuckFactor <= 0.0001f;
            if (duration <= 0.0001f || hidden || !target || !target.runtimeAnimatorController)
            {
                DestroyBaseMotionOnly();
                ApplyRootWeights();
                ShutdownPlaybackIfIdle();
                return;
            }

            isClearingBase = true;
            isBaseBlendingIn = false;
            baseClearDuration = duration;
            baseClearElapsed = 0f;
            baseClearStartWeight = baseOutputWeight;
        }

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (asyncType != BaseResLoaderAsyncType.AnimationClipAsset)
                return false;

            if (hasPendingLoad && resName == pendingSlotKey)
                return OnOverlayLoaded(targetRes);

            if (hasPendingBaseLoad && resName == pendingBaseSlotKey)
                return OnBaseLoaded(targetRes);

            return false;
        }

        private bool OnOverlayLoaded(UnityEngine.Object targetRes)
        {
            var loader = pendingLoader;
            string slotKey = pendingSlotKey;
            var owner = pendingCast;
            var blend = pendingBlend;
            ClearPendingFieldsOnly();

            if (!(targetRes is AnimationClip clip) || !this || !target || !target.isActiveAndEnabled || owner.CastInterrupted)
            {
                if (!hasActiveClip) ShutdownPlaybackIfIdle();
                return false;
            }

            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, target);
                if (!hasActiveClip) ShutdownPlaybackIfIdle();
                return false;
            }

            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt - (UnitHitLagDriver.AccumulatedDelay(animationOwnerId) - initialLag));
            if (!clip.isLooping && elapsed >= clip.length)
            {
                TotalSkippedCount++;
                StopOverlayClip();
                return false;
            }
            if (clip.isLooping && clip.length > 0.0001f && elapsed > 0d)
                elapsed %= clip.length;

            try
            {
                StartOrCrossfadeClip(target, clip, owner, loader, slotKey, true, elapsed > 0.0001d ? elapsed : 0d, blend);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                StopOverlayClip();
                return false;
            }

            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        private bool OnBaseLoaded(UnityEngine.Object targetRes)
        {
            var loader = pendingBaseLoader;
            string slotKey = pendingBaseSlotKey;
            string address = pendingBaseAddress;
            var blend = pendingBaseBlend;
            ClearPendingBaseFieldsOnly();

            if (!(targetRes is AnimationClip clip) || !this || !target || !target.isActiveAndEnabled)
            {
                ShutdownPlaybackIfIdle();
                return false;
            }

            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, target);
                ShutdownPlaybackIfIdle();
                return false;
            }

            double elapsed = Math.Max(0d, CombatClock.Now() - baseStartedAt - (UnitHitLagDriver.AccumulatedDelay(animationOwnerId) - baseInitialLag));
            if (clip.isLooping && clip.length > 0.0001f && elapsed > 0d)
                elapsed %= clip.length;
            else if (!clip.isLooping)
                elapsed = Math.Min(elapsed, clip.length);

            try
            {
                StartOrCrossfadeBaseClip(target, clip, address, loader, slotKey, true, elapsed > 0.0001d ? elapsed : 0d, blend);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                DestroyBaseMotionOnly();
                ApplyRootWeights();
                ShutdownPlaybackIfIdle();
                return false;
            }

            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        private void EnsureGraphCreated(Animator animator)
        {
            if (playback.IsValid()) return;
            playback = PlayableGraph.Create("SkillClipPlayer");
            playback.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            output = AnimationPlayableOutput.Create(playback, "SkillClip", animator);
            rootMixer = AnimationMixerPlayable.Create(playback, 2);
            baseMixer = AnimationMixerPlayable.Create(playback, 1);
            mixer = AnimationMixerPlayable.Create(playback, 1);
            playback.Connect(baseMixer, 0, rootMixer, 0);
            playback.Connect(mixer, 0, rootMixer, 1);
            rootMixer.SetInputWeight(0, 0f);
            rootMixer.SetInputWeight(1, 0f);
            output.SetSourcePlayable(rootMixer);
            output.SetWeight(0f);
            playback.Play();
        }

        private void StartOrCrossfadeClip(
            Animator animator,
            AnimationClip clip,
            GraphRuntimeState owner,
            BaseResLoaderAsyncMono newLoader,
            string newSlotKey,
            bool newHasLoadedRef,
            double initialTime,
            SkillClipBlendSettings blend)
        {
            if (target && target != animator)
                ReleaseCurrent();

            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;
            playSpeed = Mathf.Max(0f, UnitHitLagDriver.GetTimeScale(animationOwnerId));

            bool hasController = animator.runtimeAnimatorController != null;
            bool hasUnderlyingBase = hasController || hasBaseMotion;
            bool useBlend = hasUnderlyingBase && blend.enabled;
            float effectiveBlendIn = useBlend ? Mathf.Max(0f, blend.blendInSeconds) : 0f;
            float effectiveCrossfade = useBlend ? Mathf.Max(0f, blend.crossfadeSeconds) : 0f;
            float effectiveBlendOut = useBlend && !clip.isLooping ? Mathf.Max(0f, blend.blendOutSeconds) : 0f;
            float effectiveEarlyExit = effectiveBlendOut > 0f ? Mathf.Clamp(blend.earlyExitSeconds, 0f, clip.length) : 0f;

            bool canCrossfadeFromCurrent = hasActiveClip && playback.IsValid() && mixer.IsValid() && motion.IsValid();
            if (canCrossfadeFromCurrent && effectiveCrossfade > 0.0001f)
            {
                float currentPrimaryWeight = mixer.GetInputWeight(0);
                playback.Disconnect(mixer, 0);
                int outPort = mixer.AddInput(motion, 0, currentPrimaryWeight);
                outgoingClips.Add(new OutgoingSlot
                {
                    playable = motion,
                    loader = ownerLoader,
                    slotKey = activeSlotKey,
                    hasLoadedRef = hasLoadedRef,
                    startWeight = currentPrimaryWeight,
                    portIndex = outPort
                });

                NormalizeOutgoingStartWeights(mixer, outgoingClips);

                motion = CreateClipPlayable(clip, initialTime, holdLastFrame: false);
                playback.Connect(motion, 0, mixer, 0);

                crossfadeDuration = effectiveCrossfade;
                crossfadeElapsed = Mathf.Min((float)initialTime, crossfadeDuration);
                float p = Mathf.Clamp01(crossfadeElapsed / crossfadeDuration);
                if (p >= 1f)
                {
                    isCrossfading = false;
                    mixer.SetInputWeight(0, 1f);
                    ReleaseOutgoingClips();
                }
                else
                {
                    isCrossfading = true;
                    ApplyCrossfadeWeights(mixer, outgoingClips, p);
                }

                // If previous clip was mid-fade with underlying base, ramp smoothly back up to 1 without dipping to 0.
                if (outputWeight < 0.9999f)
                {
                    float rampSeconds = Mathf.Max(effectiveCrossfade, effectiveBlendIn);
                    if (rampSeconds > 0.0001f)
                    {
                        isBlendingIn = true;
                        blendInDuration = rampSeconds;
                        blendInElapsed = 0f;
                        blendInStartWeight = outputWeight;
                    }
                    else
                    {
                        isBlendingIn = false;
                        outputWeight = 1f;
                    }
                }
                else
                {
                    isBlendingIn = false;
                    outputWeight = 1f;
                }
            }
            else
            {
                if (hasActiveClip || outgoingClips.Count > 0)
                    DestroyOverlayClipOnly(allowShutdown: false);

                EnsureGraphCreated(animator);

                motion = CreateClipPlayable(clip, initialTime, holdLastFrame: false);
                playback.Connect(motion, 0, mixer, 0);
                mixer.SetInputWeight(0, 1f);
                isCrossfading = false;

                if (effectiveBlendIn > 0.0001f && initialTime < effectiveBlendIn)
                {
                    isBlendingIn = true;
                    blendInDuration = effectiveBlendIn;
                    blendInElapsed = (float)Math.Max(0d, initialTime);
                    blendInStartWeight = 0f;
                    outputWeight = Mathf.Clamp01(blendInElapsed / blendInDuration);
                }
                else
                {
                    isBlendingIn = false;
                    outputWeight = 1f;
                }
            }

            hasActiveClip = true;
            cast = owner;
            ownerLoader = newLoader;
            activeSlotKey = newSlotKey;
            hasLoadedRef = newHasLoadedRef;
            activeClipLooping = clip.isLooping;
            blendOutDuration = effectiveBlendOut;
            fadeOutStartClipTime = clip.isLooping ? double.PositiveInfinity : Math.Max(0d, (double)clip.length - effectiveEarlyExit);

            if (!clip.isLooping && initialTime >= fadeOutStartClipTime && blendOutDuration > 0.0001f)
            {
                isFadingOut = true;
                isBlendingIn = false;
                fadeOutElapsed = Mathf.Min((float)(initialTime - fadeOutStartClipTime), blendOutDuration);
                fadeOutStartWeight = outputWeight > 0.0001f ? outputWeight : 1f;
                outputWeight = fadeOutStartWeight * (1f - Mathf.Clamp01(fadeOutElapsed / blendOutDuration));
            }
            else
            {
                isFadingOut = false;
                fadeOutElapsed = 0f;
            }

            ApplyRootWeights();
            if (initialTime > 0d)
                playback.Evaluate(0f);
        }

        // Animator.Play/CrossFade also reaches controllers on other outputs bound to this Animator.
        // While a base controller is connected, address only the Animator's own controller.
        private static bool TryGetForegroundController(Animator animator, out AnimatorControllerPlayable controller)
        {
            controller = default;
            if (!animator.TryGetComponent<SkillClipPlayer>(out var player) || !player.HasConnectedController())
                return false;
            var graph = animator.playableGraph;
            if (!graph.IsValid()) return false;
            for (int i = 0; i < graph.GetRootPlayableCount(); ++i)
            {
                var root = graph.GetRootPlayable(i);
                if (!root.IsPlayableOfType<AnimatorControllerPlayable>()) continue;
                controller = (AnimatorControllerPlayable)root;
                return true;
            }
            return false;
        }

        private bool HasConnectedController()
        {
            if (baseController) return true;
            foreach (var slot in baseOutgoingClips)
                if (slot.playable.IsValid() && slot.playable.IsPlayableOfType<AnimatorControllerPlayable>()) return true;
            return false;
        }

        internal static void PlayForegroundState(Animator animator, int hash, int layer, float offset, float? fadeSeconds = null)
        {
            if (TryGetForegroundController(animator, out var controller))
            {
                if (fadeSeconds.HasValue) controller.CrossFadeInFixedTime(hash, fadeSeconds.Value, layer, offset);
                else controller.PlayInFixedTime(hash, layer, offset);
                return;
            }
            if (fadeSeconds.HasValue) animator.CrossFadeInFixedTime(hash, fadeSeconds.Value, layer, offset);
            else animator.PlayInFixedTime(hash, layer, offset);
        }

        internal static int PlayForegroundStateAndResolveHash(Animator animator, string stateName, int layer, float normalizedTime = 0f)
        {
            if (!animator || string.IsNullOrEmpty(stateName)) return 0;
            if (TryGetForegroundController(animator, out var controller))
            {
                controller.Play(stateName, layer, normalizedTime);
                if (animator.playableGraph.IsValid()) animator.playableGraph.Evaluate(0f);
                return layer >= 0 && layer < controller.GetLayerCount()
                    ? controller.GetCurrentAnimatorStateInfo(layer).fullPathHash
                    : 0;
            }
            animator.Play(stateName, layer, normalizedTime);
            animator.Update(0f);
            return layer >= 0 && layer < animator.layerCount
                ? animator.GetCurrentAnimatorStateInfo(layer).fullPathHash
                : 0;
        }

        private static bool IsControllerOnOrHeadingTo(AnimatorControllerPlayable controller, int layer, int stateHash)
        {
            if (!controller.IsValid() || layer < 0 || layer >= controller.GetLayerCount())
                return false;
            if (controller.IsInTransition(layer))
                return controller.GetNextAnimatorStateInfo(layer).fullPathHash == stateHash;
            return controller.GetCurrentAnimatorStateInfo(layer).fullPathHash == stateHash;
        }

        internal void PlayBaseState(Animator animator, int stateHash, int layer, float transition, double initialTime)
        {
            if (target && target != animator) ReleaseCurrent();
            CancelPendingBaseLoad();
            var controller = animator.runtimeAnimatorController;
            float seconds = Mathf.Max(0f, transition);
            if (baseController == controller && baseLayer == layer && baseMotion.IsValid() &&
                baseMotion.IsPlayableOfType<AnimatorControllerPlayable>() &&
                IsControllerOnOrHeadingTo((AnimatorControllerPlayable)baseMotion, layer, stateHash))
            {
                baseStateHash = stateHash;
                if (isClearingBase) ResumeClearingBase(seconds);
                return;
            }

            PrepareBaseGraph(animator);
            var state = AnimatorControllerPlayable.Create(playback, controller);
            state.SetSpeed(playSpeed);
            for (int i = 1; i < state.GetLayerCount(); ++i)
                state.SetLayerWeight(i, animator.GetLayerWeight(i));
            state.PlayInFixedTime(stateHash, layer, (float)initialTime);
            StartOrCrossfadeBaseMotion(state, initialTime, seconds, seconds);
            baseController = controller;
            baseLayer = layer;
            baseStateHash = stateHash;
            baseRestoreDuration = seconds;
            if (initialTime <= 0d && playback.IsValid())
                playback.Evaluate(0f);
            enabled = true;
        }

        private void PrepareBaseGraph(Animator animator)
        {
            if (target && target != animator) ReleaseCurrent();
            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;
            playSpeed = Mathf.Max(0f, UnitHitLagDriver.GetTimeScale(animationOwnerId));
            EnsureGraphCreated(animator);
        }

        private void StartOrCrossfadeBaseClip(
            Animator animator,
            AnimationClip clip,
            string newAddress,
            BaseResLoaderAsyncMono newLoader,
            string newSlotKey,
            bool newHasLoadedRef,
            double initialTime,
            SkillClipBlendSettings blend)
        {
            PrepareBaseGraph(animator);
            var playable = CreateClipPlayable(clip, initialTime, holdLastFrame: true);
            StartOrCrossfadeBaseMotion(playable, initialTime,
                animator.runtimeAnimatorController && blend.enabled ? Mathf.Max(0f, blend.blendInSeconds) : 0f,
                blend.enabled ? Mathf.Max(0f, blend.crossfadeSeconds) : 0f);
            baseOwnerLoader = newLoader;
            baseActiveSlotKey = newSlotKey;
            baseHasLoadedRef = newHasLoadedRef;
            baseClipRef = clip;
            baseAddress = newAddress;
            baseClipLooping = clip.isLooping;
            SetBaseClipPlayback(blend);
            baseRestoreDuration = blend.enabled && blend.blendInSeconds > 0.0001f ? blend.blendInSeconds : DefaultBaseRestoreSeconds;
        }

        private void StartOrCrossfadeBaseMotion(Playable incoming, double initialTime, float effectiveBlendIn, float effectiveCrossfade)
        {
            bool canCrossfadeBase = hasBaseMotion && baseMotion.IsValid();
            bool hiddenByOverlay = hasActiveClip && outputWeight >= 0.9999f;

            if (canCrossfadeBase && effectiveCrossfade > 0.0001f && !hiddenByOverlay)
            {
                float currentBaseWeight = baseMixer.GetInputWeight(0);
                playback.Disconnect(baseMixer, 0);
                int outPort = baseMixer.AddInput(baseMotion, 0, currentBaseWeight);
                baseOutgoingClips.Add(new OutgoingSlot
                {
                    playable = baseMotion,
                    loader = baseOwnerLoader,
                    slotKey = baseActiveSlotKey,
                    hasLoadedRef = baseHasLoadedRef,
                    startWeight = currentBaseWeight,
                    portIndex = outPort
                });

                NormalizeOutgoingStartWeights(baseMixer, baseOutgoingClips);

                baseMotion = incoming;
                playback.Connect(baseMotion, 0, baseMixer, 0);

                baseCrossfadeDuration = effectiveCrossfade;
                baseCrossfadeElapsed = Mathf.Min((float)initialTime, baseCrossfadeDuration);
                float p = Mathf.Clamp01(baseCrossfadeElapsed / baseCrossfadeDuration);
                if (p >= 1f)
                {
                    isBaseCrossfading = false;
                    baseMixer.SetInputWeight(0, 1f);
                    ReleaseBaseOutgoingClips();
                }
                else
                {
                    isBaseCrossfading = true;
                    ApplyCrossfadeWeights(baseMixer, baseOutgoingClips, p);
                }

                isClearingBase = false;
                if (baseOutputWeight < 0.9999f)
                {
                    float rampSeconds = Mathf.Max(effectiveCrossfade, effectiveBlendIn);
                    if (rampSeconds > 0.0001f)
                    {
                        isBaseBlendingIn = true;
                        baseBlendInDuration = rampSeconds;
                        baseBlendInElapsed = 0f;
                        baseBlendInStartWeight = baseOutputWeight;
                    }
                    else
                    {
                        isBaseBlendingIn = false;
                        baseOutputWeight = 1f;
                    }
                }
                else
                {
                    isBaseBlendingIn = false;
                    baseOutputWeight = 1f;
                }
            }
            else
            {
                bool preserveDuck = hasBaseMotion;
                float prevDuck = baseDuckFactor;
                if (hasBaseMotion || baseOutgoingClips.Count > 0)
                    DestroyBaseMotionOnly(allowShutdown: false);

                baseMotion = incoming;
                playback.Connect(baseMotion, 0, baseMixer, 0);
                baseMixer.SetInputWeight(0, 1f);
                isBaseCrossfading = false;
                isClearingBase = false;

                if (preserveDuck)
                    baseDuckFactor = prevDuck;
                else if (ShouldDuckBaseForActor())
                    baseDuckFactor = 0f;
                else
                    baseDuckFactor = 1f;

                if (!hiddenByOverlay && effectiveBlendIn > 0.0001f && initialTime < effectiveBlendIn && !ShouldDuckBaseForActor())
                {
                    isBaseBlendingIn = true;
                    baseBlendInDuration = effectiveBlendIn;
                    baseBlendInElapsed = (float)Math.Max(0d, initialTime);
                    baseBlendInStartWeight = 0f;
                    baseOutputWeight = Mathf.Clamp01(baseBlendInElapsed / baseBlendInDuration);
                }
                else
                {
                    isBaseBlendingIn = false;
                    baseOutputWeight = 1f;
                }
            }

            ClearBaseBinding();
            hasBaseMotion = true;

            ApplyRootWeights();
            if (initialTime > 0d)
                playback.Evaluate(0f);
        }

        private void ResumeClearingBase(SkillClipBlendSettings blend)
            => ResumeClearingBase(blend.enabled ? Mathf.Max(blend.blendInSeconds, blend.crossfadeSeconds) : 0f);

        private void ResumeClearingBase(float ramp)
        {
            isClearingBase = false;
            if (ramp > 0.0001f && baseOutputWeight < 0.9999f)
            {
                isBaseBlendingIn = true;
                baseBlendInDuration = ramp;
                baseBlendInElapsed = 0f;
                baseBlendInStartWeight = baseOutputWeight;
            }
            else
            {
                isBaseBlendingIn = false;
                baseOutputWeight = 1f;
            }
            ApplyRootWeights();
        }

        private AnimationClipPlayable CreateClipPlayable(AnimationClip clip, double initialTime, bool holdLastFrame)
        {
            var playable = AnimationClipPlayable.Create(playback, clip);
            playable.SetSpeed(playSpeed);
            if (!clip.isLooping && !holdLastFrame)
                playable.SetDuration(clip.length);
            if (initialTime > 0d)
                playable.SetTime(initialTime);
            return playable;
        }

        private static void NormalizeOutgoingStartWeights(AnimationMixerPlayable targetMixer, List<OutgoingSlot> slots)
        {
            float totalStart = 0f;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                slot.startWeight = Mathf.Max(0f, targetMixer.GetInputWeight(slot.portIndex));
                totalStart += slot.startWeight;
                slots[i] = slot;
            }
            if (totalStart > 0.0001f && Mathf.Abs(totalStart - 1f) > 0.001f)
            {
                float inv = 1f / totalStart;
                for (int i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i];
                    slot.startWeight *= inv;
                    slots[i] = slot;
                }
            }
        }

        private static void ApplyCrossfadeWeights(AnimationMixerPlayable targetMixer, List<OutgoingSlot> slots, float progress)
        {
            float p = Mathf.Clamp01(progress);
            targetMixer.SetInputWeight(0, p);
            float remain = 1f - p;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot.portIndex < targetMixer.GetInputCount())
                    targetMixer.SetInputWeight(slot.portIndex, slot.startWeight * remain);
            }
        }

        private void SetBaseClipPlayback(SkillClipBlendSettings blend)
        {
            if (restartBaseClipOnReturn == blend.restartBaseClipOnReturn) return;
            restartBaseClipOnReturn = blend.restartBaseClipOnReturn;
            UpdateBaseClipPlayback();
        }

        private void UpdateBaseClipPlayback(bool? ducking = null)
        {
            if ((!restartBaseClipOnReturn && !baseClipSuspended) || !baseMotion.IsValid()) return;
            // Only pause once the base clip is fully hidden (weight == 0) so blend-in does not freeze visibly.
            // Start the clip as soon as blending back begins. Do not rewind again at full weight.
            bool covered = hasActiveClip
                ? (!isFadingOut && outputWeight >= 0.9999f)
                : ((ducking ?? ShouldDuckBaseForActor()) && baseDuckFactor <= 0.0001f);
            bool suspend = restartBaseClipOnReturn && covered;
            if (suspend == baseClipSuspended) return;
            baseClipSuspended = suspend;
            if (!suspend && restartBaseClipOnReturn) baseMotion.SetTime(0d);
            baseMotion.SetSpeed(suspend ? 0d : playSpeed);
        }

        private void ApplyRootWeights(bool? ducking = null)
        {
            if (!playback.IsValid() || !output.IsOutputValid() || !rootMixer.IsValid())
                return;

            UpdateBaseClipPlayback(ducking);
            float o = hasActiveClip ? Mathf.Clamp01(outputWeight) : 0f;
            float b = hasBaseMotion ? Mathf.Clamp01(baseOutputWeight * baseDuckFactor) : 0f;
            float total = o + (1f - o) * b;

            if (total <= 0.00001f)
            {
                output.SetWeight(0f);
                rootMixer.SetInputWeight(0, 0f);
                rootMixer.SetInputWeight(1, 0f);
                return;
            }

            output.SetWeight(total);
            rootMixer.SetInputWeight(0, ((1f - o) * b) / total);
            rootMixer.SetInputWeight(1, o / total);
        }

        private EntityComponent ResolveOwnerActor()
        {
            if (animationOwnerId != 0)
            {
                var byId = GameManager.FindEntityInstance(animationOwnerId);
                if (byId) return byId;
            }
            return target ? target.GetComponentInParent<EntityComponent>() : null;
        }

        private bool ShouldDuckBaseForActor()
        {
            if (hasActiveClip) return false;
            if (suppressedByHitReaction) return true;
            var actor = ResolveOwnerActor();
            if (!actor) return false;
            return actor.HasActiveSkillState || HitReactionClipPlayer.IsPlayingOn(actor);
        }

        private void Update()
        {
            if (hasPendingLoad)
            {
                if (!target || !target.isActiveAndEnabled || pendingCast.CastInterrupted)
                {
                    CancelPendingLoad();
                }
                else if (!pendingLoader || !pendingLoader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, pendingSlotKey))
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载中途失败，已取消：" + pendingAddress, this);
                    ClearPendingFieldsOnly();
                }
                else
                {
                    loadingElapsed += Time.unscaledDeltaTime;
                    if (loadingElapsed > 30f)
                    {
                        Debug.LogWarning("技能动作 AnimationClip 异步加载超时（>30s），已取消：" + pendingAddress, this);
                        CancelPendingLoad();
                    }
                }
            }

            if (hasPendingBaseLoad)
            {
                if (!target || !target.isActiveAndEnabled)
                {
                    CancelPendingBaseLoad();
                }
                else if (!pendingBaseLoader || !pendingBaseLoader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, pendingBaseSlotKey))
                {
                    Debug.LogWarning("基底动作 AnimationClip 异步加载中途失败，已取消：" + pendingBaseAddress, this);
                    ClearPendingBaseFieldsOnly();
                }
                else
                {
                    baseLoadingElapsed += Time.unscaledDeltaTime;
                    if (baseLoadingElapsed > 30f)
                    {
                        Debug.LogWarning("基底动作 AnimationClip 异步加载超时（>30s），已取消：" + pendingBaseAddress, this);
                        CancelPendingBaseLoad();
                    }
                }
            }

            if (!target || !target.isActiveAndEnabled)
            {
                StopClip();
                return;
            }

            if (!hasActiveClip && !hasBaseMotion)
            {
                ShutdownPlaybackIfIdle();
                return;
            }

            if (!playback.IsValid())
            {
                StopClip();
                return;
            }

            float dt = Time.deltaTime * playSpeed;
            bool duckNow = hasBaseMotion && ShouldDuckBaseForActor();
            UpdateBaseLayer(dt, duckNow);
            UpdateOverlayLayer(dt);

            if (playback.IsValid())
                ApplyRootWeights(duckNow);

            ShutdownPlaybackIfIdle();
        }

        private void UpdateBaseLayer(float dt, bool duckNow)
        {
            if (!hasBaseMotion) return;
            if (!baseMotion.IsValid())
            {
                DestroyBaseMotionOnly(allowShutdown: false);
                return;
            }

            if (!baseClipLooping && baseClipRef != null && baseMotion.GetTime() > baseClipRef.length)
                baseMotion.SetTime(baseClipRef.length);

            if (isBaseCrossfading)
            {
                baseCrossfadeElapsed += dt;
                float p = baseCrossfadeDuration > 0.0001f ? Mathf.Clamp01(baseCrossfadeElapsed / baseCrossfadeDuration) : 1f;
                if (p >= 1f)
                {
                    isBaseCrossfading = false;
                    baseMixer.SetInputWeight(0, 1f);
                    ReleaseBaseOutgoingClips();
                }
                else
                {
                    ApplyCrossfadeWeights(baseMixer, baseOutgoingClips, p);
                }
            }

            if (isClearingBase)
            {
                baseClearElapsed += dt;
                float q = baseClearDuration > 0.0001f ? Mathf.Clamp01(baseClearElapsed / baseClearDuration) : 1f;
                baseOutputWeight = baseClearStartWeight * (1f - q);
                if (q >= 1f || baseOutputWeight <= 0.0001f)
                {
                    DestroyBaseMotionOnly(allowShutdown: false);
                    return;
                }
            }
            else if (isBaseBlendingIn)
            {
                baseBlendInElapsed += dt;
                float r = baseBlendInDuration > 0.0001f ? Mathf.Clamp01(baseBlendInElapsed / baseBlendInDuration) : 1f;
                baseOutputWeight = Mathf.Lerp(baseBlendInStartWeight, 1f, r);
                if (r >= 1f)
                    isBaseBlendingIn = false;
            }

            if (duckNow)
            {
                if (suppressedByHitReaction || baseDuckOutDuration <= 0.0001f)
                    baseDuckFactor = 0f;
                else
                    baseDuckFactor = Mathf.MoveTowards(baseDuckFactor, 0f, dt / baseDuckOutDuration);
            }
            else if (baseDuckFactor < 0.9999f)
            {
                if ((hasActiveClip && outputWeight >= 0.9999f) || baseRestoreDuration <= 0.0001f || !target.runtimeAnimatorController)
                    baseDuckFactor = 1f;
                else
                    baseDuckFactor = Mathf.MoveTowards(baseDuckFactor, 1f, dt / baseRestoreDuration);
            }
        }

        private void UpdateOverlayLayer(float dt)
        {
            if (!hasActiveClip) return;
            if (cast.CastInterrupted || !motion.IsValid())
            {
                DestroyOverlayClipOnly(allowShutdown: false);
                return;
            }

            if (isCrossfading)
            {
                crossfadeElapsed += dt;
                float p = crossfadeDuration > 0.0001f ? Mathf.Clamp01(crossfadeElapsed / crossfadeDuration) : 1f;
                if (p >= 1f)
                {
                    isCrossfading = false;
                    mixer.SetInputWeight(0, 1f);
                    ReleaseOutgoingClips();
                }
                else
                {
                    ApplyCrossfadeWeights(mixer, outgoingClips, p);
                }
            }

            if (!activeClipLooping)
            {
                double clipTime = motion.GetTime();
                if (!isFadingOut && clipTime >= fadeOutStartClipTime)
                {
                    if (blendOutDuration <= 0.0001f)
                    {
                        DestroyOverlayClipOnly(allowShutdown: false);
                        return;
                    }
                    isFadingOut = true;
                    isBlendingIn = false;
                    fadeOutElapsed = (float)Math.Max(0d, clipTime - fadeOutStartClipTime);
                    fadeOutStartWeight = outputWeight;
                }
                else if (isFadingOut)
                {
                    fadeOutElapsed += dt;
                }

                if (isFadingOut)
                {
                    float q = blendOutDuration > 0.0001f ? Mathf.Clamp01(fadeOutElapsed / blendOutDuration) : 1f;
                    outputWeight = fadeOutStartWeight * (1f - q);
                    if (q >= 1f || outputWeight <= 0.0001f)
                    {
                        DestroyOverlayClipOnly(allowShutdown: false);
                        return;
                    }
                    return;
                }
            }

            if (isBlendingIn)
            {
                blendInElapsed += dt;
                float r = blendInDuration > 0.0001f ? Mathf.Clamp01(blendInElapsed / blendInDuration) : 1f;
                outputWeight = Mathf.Lerp(blendInStartWeight, 1f, r);
                if (r >= 1f)
                    isBlendingIn = false;
            }
        }

        public void StopOverlayClip()
        {
            CancelPendingLoad();
            DestroyOverlayClipOnly(allowShutdown: true);
        }

        public void StopClip()
        {
            ReleaseCurrent();
            enabled = false;
        }

        private void OnDisable()
        {
            ReleaseCurrent();
        }

        private void OnDestroy()
        {
            ReleaseCurrent();
        }

        private void ClearPendingFieldsOnly()
        {
            hasPendingLoad = false;
            pendingLoader = null;
            pendingSlotKey = null;
            pendingAddress = null;
            pendingCast = default;
            pendingBlend = default;
            loadingElapsed = 0f;
        }

        private void ClearPendingBaseFieldsOnly()
        {
            hasPendingBaseLoad = false;
            pendingBaseLoader = null;
            pendingBaseSlotKey = null;
            pendingBaseAddress = null;
            pendingBaseBlend = default;
            baseLoadingElapsed = 0f;
        }

        private void CancelPendingLoad()
        {
            var loader = pendingLoader;
            bool wasPending = hasPendingLoad;
            ClearPendingFieldsOnly();
            if (wasPending && loader && (!hasPendingBaseLoad || pendingBaseLoader != loader))
                loader.OnDestroyObj(this);
        }

        private void CancelPendingBaseLoad()
        {
            var loader = pendingBaseLoader;
            bool wasPending = hasPendingBaseLoad;
            ClearPendingBaseFieldsOnly();
            if (wasPending && loader && (!hasPendingLoad || pendingLoader != loader))
                loader.OnDestroyObj(this);
        }

        private void ReleaseOutgoingClipsFrom(AnimationMixerPlayable targetMixer, List<OutgoingSlot> slots)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (playback.IsValid())
                {
                    if (targetMixer.IsValid() && slot.portIndex < targetMixer.GetInputCount())
                    {
                        targetMixer.SetInputWeight(slot.portIndex, 0f);
                        playback.Disconnect(targetMixer, slot.portIndex);
                    }
                    if (slot.playable.IsValid())
                        slot.playable.Destroy();
                }
                if (slot.loader && slot.hasLoadedRef && !string.IsNullOrEmpty(slot.slotKey))
                    slot.loader.ClearAnimationClip(this, slot.slotKey);
            }
            slots.Clear();
            if (playback.IsValid() && targetMixer.IsValid() && targetMixer.GetInputCount() > 1)
                targetMixer.SetInputCount(1);
        }

        private void ReleaseOutgoingClips() => ReleaseOutgoingClipsFrom(mixer, outgoingClips);

        private void ReleaseBaseOutgoingClips() => ReleaseOutgoingClipsFrom(baseMixer, baseOutgoingClips);

        private void DestroyOverlayClipOnly(bool allowShutdown)
        {
            ReleaseOutgoingClips();

            if (playback.IsValid())
            {
                if (mixer.IsValid() && mixer.GetInputCount() > 0)
                {
                    mixer.SetInputWeight(0, 0f);
                    if (mixer.GetInput(0).IsValid())
                        playback.Disconnect(mixer, 0);
                }
                if (motion.IsValid())
                    motion.Destroy();
            }
            motion = default;

            var loader = ownerLoader;
            string slotKey = activeSlotKey;
            bool hadRef = hasLoadedRef;

            hasActiveClip = false;
            hasLoadedRef = false;
            ownerLoader = null;
            activeSlotKey = null;
            cast = default;
            activeClipLooping = false;
            isBlendingIn = false;
            isCrossfading = false;
            isFadingOut = false;
            outputWeight = 0f;

            if (loader && hadRef && !string.IsNullOrEmpty(slotKey))
                loader.ClearAnimationClip(this, slotKey);

            ApplyRootWeights();
            if (allowShutdown)
                ShutdownPlaybackIfIdle();
        }

        private void ClearBaseBinding()
        {
            baseController = null;
            baseLayer = baseStateHash = 0;
            baseHasLoadedRef = false;
            baseOwnerLoader = null;
            baseActiveSlotKey = null;
            baseClipRef = null;
            baseAddress = null;
            baseClipLooping = false;
            restartBaseClipOnReturn = baseClipSuspended = false;
        }

        private void DestroyBaseMotionOnly(bool allowShutdown = true)
        {
            ReleaseBaseOutgoingClips();

            if (playback.IsValid())
            {
                if (baseMixer.IsValid() && baseMixer.GetInputCount() > 0)
                {
                    baseMixer.SetInputWeight(0, 0f);
                    if (baseMixer.GetInput(0).IsValid())
                        playback.Disconnect(baseMixer, 0);
                }
                if (baseMotion.IsValid())
                    baseMotion.Destroy();
            }
            baseMotion = default;

            var loader = baseOwnerLoader;
            string slotKey = baseActiveSlotKey;
            bool hadRef = baseHasLoadedRef;

            hasBaseMotion = false;
            ClearBaseBinding();
            isBaseBlendingIn = false;
            isBaseCrossfading = false;
            isClearingBase = false;
            baseOutputWeight = 0f;
            baseDuckFactor = 1f;
            baseDuckOutDuration = 0f;

            if (loader && hadRef && !string.IsNullOrEmpty(slotKey))
                loader.ClearAnimationClip(this, slotKey);

            ApplyRootWeights();
            if (allowShutdown)
                ShutdownPlaybackIfIdle();
        }

        private void ShutdownPlaybackIfIdle()
        {
            if (hasActiveClip || hasBaseMotion) return;
            if (playback.IsValid())
                playback.Destroy();
            playback = default;
            output = default;
            rootMixer = default;
            baseMixer = default;
            mixer = default;
            baseMotion = default;
            motion = default;
            if (!hasPendingLoad && !hasPendingBaseLoad)
                enabled = false;
        }

        private void ReleaseCurrent()
        {
            var overlayLoader = pendingLoader;
            var bLoader = pendingBaseLoader;
            bool hadOverlayPending = hasPendingLoad;
            bool hadBasePending = hasPendingBaseLoad;
            ClearPendingFieldsOnly();
            ClearPendingBaseFieldsOnly();
            if (hadOverlayPending && overlayLoader)
                overlayLoader.OnDestroyObj(this);
            if (hadBasePending && bLoader && bLoader != overlayLoader)
                bLoader.OnDestroyObj(this);

            DestroyOverlayClipOnly(allowShutdown: false);
            DestroyBaseMotionOnly(allowShutdown: false);
            if (playback.IsValid()) playback.Destroy();
            playback = default;
            output = default;
            rootMixer = default;
            baseMixer = default;
            mixer = default;
            baseMotion = default;
            motion = default;
            suppressedByHitReaction = false;
            target = null;
            animationOwnerId = 0;
            playSpeed = 1f;
        }
    }
}
