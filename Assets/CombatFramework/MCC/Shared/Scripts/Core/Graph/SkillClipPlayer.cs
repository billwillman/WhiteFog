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
            public AnimationClipPlayable playable;
            public BaseResLoaderAsyncMono loader;
            public string slotKey;
            public bool hasLoadedRef;
            public float startWeight;
            public int portIndex;
        }

        private PlayableGraph playback;
        private AnimationPlayableOutput output;
        private AnimationMixerPlayable mixer;
        private AnimationClipPlayable motion;
        private readonly List<OutgoingSlot> outgoingClips = new List<OutgoingSlot>();

        private Animator target;
        private ulong animationOwnerId;
        private float playSpeed = 1f;

        // Active primary clip state (mixer input 0)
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

        // Pending async clip request (kept separate so active clip continues smoothly until OnLoaded)
        private bool hasPendingLoad;
        private BaseResLoaderAsyncMono pendingLoader;
        private string pendingSlotKey;
        private string pendingAddress;
        private GraphRuntimeState pendingCast;
        private SkillClipBlendSettings pendingBlend;
        private double startedAt, initialLag;
        private float loadingElapsed;
        private static int nextSlotSequence;

        public MonoBehaviour CustomLoaderBehaviour => this;
        public double CurrentTime => playback.IsValid() && motion.IsValid() ? motion.GetTime() : 0d;
        public bool IsPlayingOrLoading => hasPendingLoad || (hasActiveClip && !isFadingOut);
        public bool IsFadingOut => hasActiveClip && isFadingOut;
        public bool IsLoadingClip => hasPendingLoad;
        internal bool IsPlayingForCast(uint sourceCastVersion) =>
            sourceCastVersion != 0 &&
            ((hasPendingLoad && pendingCast.sourceCastVersion == sourceCastVersion) ||
             (hasActiveClip && !isFadingOut && !activeClipLooping && cast.sourceCastVersion == sourceCastVersion));
        public float OutputWeight => playback.IsValid() && output.IsOutputValid() ? output.GetWeight() : 0f;
        public int OutgoingClipCount => outgoingClips.Count;

        public void SetPlaySpeed(float speed)
        {
            playSpeed = Mathf.Max(0f, speed);
            if (motion.IsValid()) motion.SetSpeed(playSpeed);
            for (int i = 0; i < outgoingClips.Count; i++)
            {
                if (outgoingClips[i].playable.IsValid())
                    outgoingClips[i].playable.SetSpeed(playSpeed);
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

        public void Play(Animator animator, AnimationClip clip, GraphRuntimeState owner, double initialTime = 0d, SkillClipBlendSettings blend = default)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            CancelPendingLoad();
            if (!animator || !clip || owner.CastInterrupted)
            {
                StopClip();
                return;
            }
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                StopClip();
                return;
            }
            if (initialTime > 0d)
            {
                if (!clip.isLooping && initialTime >= clip.length)
                {
                    TotalSkippedCount++;
                    StopClip();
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
                StopClip();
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
                    StopClip();
                    return false;
                }
                return true;
            }

            var clip = loader.LoadAnimationClip(this, address, slotKey);
            if (!clip)
            {
                Debug.LogWarning("技能动作 AnimationClip 同步加载失败：" + address, animator);
                StopClip();
                return false;
            }
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                loader.ClearAnimationClip(this, slotKey);
                StopClip();
                return false;
            }
            if (initialTime > 0d)
            {
                if (!clip.isLooping && initialTime >= clip.length)
                {
                    TotalSkippedCount++;
                    loader.ClearAnimationClip(this, slotKey);
                    StopClip();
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

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (!hasPendingLoad || asyncType != BaseResLoaderAsyncType.AnimationClipAsset || resName != pendingSlotKey)
                return false;

            var loader = pendingLoader;
            string slotKey = pendingSlotKey;
            var owner = pendingCast;
            var blend = pendingBlend;
            ClearPendingFieldsOnly();

            if (!(targetRes is AnimationClip clip) || !this || !target || !target.isActiveAndEnabled || owner.CastInterrupted)
            {
                if (!hasActiveClip) StopClip();
                return false;
            }

            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, target);
                if (!hasActiveClip) StopClip();
                return false;
            }

            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt - (UnitHitLagDriver.AccumulatedDelay(animationOwnerId) - initialLag));
            if (!clip.isLooping && elapsed >= clip.length)
            {
                TotalSkippedCount++;
                StopClip();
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
                StopClip();
                return false;
            }

            enabled = true;
            TotalPlayedCount++;
            return true;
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
            bool useBlend = hasController && blend.enabled;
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

                float totalStart = 0f;
                for (int i = 0; i < outgoingClips.Count; i++)
                {
                    var slot = outgoingClips[i];
                    slot.startWeight = Mathf.Max(0f, mixer.GetInputWeight(slot.portIndex));
                    totalStart += slot.startWeight;
                    outgoingClips[i] = slot;
                }
                if (totalStart > 0.0001f && Mathf.Abs(totalStart - 1f) > 0.001f)
                {
                    float inv = 1f / totalStart;
                    for (int i = 0; i < outgoingClips.Count; i++)
                    {
                        var slot = outgoingClips[i];
                        slot.startWeight *= inv;
                        outgoingClips[i] = slot;
                    }
                }

                motion = CreateClipPlayable(clip, initialTime);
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
                    ApplyCrossfadeWeights(p);
                }

                // If previous clip was mid-fade with underlying Animator, ramp smoothly back up to 1 without dipping to 0.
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
                if (playback.IsValid() || hasActiveClip || outgoingClips.Count > 0)
                    DestroyPlaybackAndLoadedClips();

                playback = PlayableGraph.Create("SkillClipPlayer");
                playback.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
                output = AnimationPlayableOutput.Create(playback, "SkillClip", animator);
                mixer = AnimationMixerPlayable.Create(playback, 1);
                output.SetSourcePlayable(mixer);

                motion = CreateClipPlayable(clip, initialTime);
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
                playback.Play();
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

            output.SetWeight(outputWeight);
            if (initialTime > 0d)
                playback.Evaluate(0f);
        }

        private AnimationClipPlayable CreateClipPlayable(AnimationClip clip, double initialTime)
        {
            var playable = AnimationClipPlayable.Create(playback, clip);
            playable.SetSpeed(playSpeed);
            if (!clip.isLooping)
                playable.SetDuration(clip.length);
            if (initialTime > 0d)
                playable.SetTime(initialTime);
            return playable;
        }

        private void ApplyCrossfadeWeights(float progress)
        {
            float p = Mathf.Clamp01(progress);
            mixer.SetInputWeight(0, p);
            float remain = 1f - p;
            for (int i = 0; i < outgoingClips.Count; i++)
            {
                var slot = outgoingClips[i];
                if (slot.portIndex < mixer.GetInputCount())
                    mixer.SetInputWeight(slot.portIndex, slot.startWeight * remain);
            }
        }

        private void Update()
        {
            if (hasPendingLoad)
            {
                if (!target || !target.isActiveAndEnabled || pendingCast.CastInterrupted)
                {
                    CancelPendingLoad();
                    if (!hasActiveClip) { StopClip(); return; }
                }
                else if (!pendingLoader || !pendingLoader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, pendingSlotKey))
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载中途失败，已取消：" + pendingAddress, this);
                    ClearPendingFieldsOnly();
                    if (!hasActiveClip) { StopClip(); return; }
                }
                else
                {
                    loadingElapsed += Time.unscaledDeltaTime;
                    if (loadingElapsed > 30f)
                    {
                        Debug.LogWarning("技能动作 AnimationClip 异步加载超时（>30s），已取消：" + pendingAddress, this);
                        CancelPendingLoad();
                        if (!hasActiveClip) { StopClip(); return; }
                    }
                }
            }

            if (!hasActiveClip)
            {
                if (!hasPendingLoad) StopClip();
                return;
            }

            if (!target || !target.isActiveAndEnabled || cast.CastInterrupted || !playback.IsValid() || !motion.IsValid())
            {
                StopClip();
                return;
            }

            float dt = Time.deltaTime * playSpeed;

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
                    ApplyCrossfadeWeights(p);
                }
            }

            if (!activeClipLooping)
            {
                double clipTime = motion.GetTime();
                if (!isFadingOut && clipTime >= fadeOutStartClipTime)
                {
                    if (blendOutDuration <= 0.0001f)
                    {
                        if (!hasPendingLoad) StopClip();
                        else DestroyPlaybackAndLoadedClips();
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
                    output.SetWeight(outputWeight);
                    if (q >= 1f || outputWeight <= 0.0001f)
                    {
                        if (!hasPendingLoad) StopClip();
                        else DestroyPlaybackAndLoadedClips();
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
                output.SetWeight(outputWeight);
                if (r >= 1f)
                    isBlendingIn = false;
            }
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

        private void CancelPendingLoad()
        {
            var loader = pendingLoader;
            bool wasPending = hasPendingLoad;
            ClearPendingFieldsOnly();
            if (wasPending && loader)
                loader.OnDestroyObj(this);
        }

        private void ReleaseOutgoingClips()
        {
            for (int i = 0; i < outgoingClips.Count; i++)
            {
                var slot = outgoingClips[i];
                if (playback.IsValid())
                {
                    if (mixer.IsValid() && slot.portIndex < mixer.GetInputCount())
                    {
                        mixer.SetInputWeight(slot.portIndex, 0f);
                        playback.Disconnect(mixer, slot.portIndex);
                    }
                    if (slot.playable.IsValid())
                        slot.playable.Destroy();
                }
                if (slot.loader && slot.hasLoadedRef && !string.IsNullOrEmpty(slot.slotKey))
                    slot.loader.ClearAnimationClip(this, slot.slotKey);
            }
            outgoingClips.Clear();
            if (playback.IsValid() && mixer.IsValid() && mixer.GetInputCount() > 1)
                mixer.SetInputCount(1);
        }

        private void DestroyPlaybackAndLoadedClips()
        {
            ReleaseOutgoingClips();

            if (playback.IsValid()) playback.Destroy();
            playback = default;
            output = default;
            mixer = default;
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
        }

        private void ReleaseCurrent()
        {
            CancelPendingLoad();
            DestroyPlaybackAndLoadedClips();
            target = null;
            animationOwnerId = 0;
            playSpeed = 1f;
        }
    }
}
