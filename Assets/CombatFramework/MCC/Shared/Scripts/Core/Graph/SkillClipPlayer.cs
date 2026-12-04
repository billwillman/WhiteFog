using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    public sealed class SkillClipPlayer : MonoBehaviour, ICustomLoaderEvent
    {
        private enum State { Idle, Loading, Playing }

        private PlayableGraph playback;
        private AnimationClipPlayable motion;
        private GraphRuntimeState cast;
        private Animator target;
        private State state;
        private BaseResLoaderAsyncMono ownerLoader;
        private string activeSlotKey;
        private string activeAddress;
        private bool hasLoadedRef;
        private double startedAt, initialLag;
        private ulong animationOwnerId;
        private float loadingElapsed;
        private static int nextSlotSequence;

        public MonoBehaviour CustomLoaderBehaviour => this;
        public double CurrentTime => playback.IsValid() ? motion.GetTime() : 0d;
        public bool IsPlayingOrLoading => state == State.Loading || state == State.Playing;
        public void SetPlaySpeed(float speed)
        {
            if (motion.IsValid()) motion.SetSpeed(Mathf.Max(0f, speed));
        }
        public bool IsLoadingClip => state == State.Loading;

        public static int TotalPlayedCount { get; private set; }
        public static int TotalSkippedCount { get; private set; }

        public static void ResetDiagnostics()
        {
            TotalPlayedCount = 0;
            TotalSkippedCount = 0;
        }

        internal static void RecordPreExpiredSkip() => TotalSkippedCount++;

        public void Play(Animator animator, AnimationClip clip, GraphRuntimeState owner, double initialTime = 0d)
        {
            ReleaseCurrent();
            if (!animator || !clip || owner.CastInterrupted)
            {
                enabled = false;
                return;
            }
            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;
            cast = owner;
            StartGraph(animator, clip, initialTime);
            state = State.Playing;
            enabled = true;
            TotalPlayedCount++;
        }

        public bool PlayAddress(Animator animator, BaseResLoaderAsyncMono loader, string address, GraphRuntimeState owner, double initialTime = 0d)
        {
            ReleaseCurrent();
            if (!animator || !loader || string.IsNullOrEmpty(address) || owner.CastInterrupted)
            {
                enabled = false;
                return false;
            }

            SkillPreviewResources.EnsureInitialized();
            target = animator;
            animationOwnerId = animator.GetComponentInParent<EntityComponent>()?.RegisteredRuntimeId ?? 0;
            ownerLoader = loader;
            cast = owner;
            activeAddress = address;
            activeSlotKey = "clip_" + (++nextSlotSequence).ToString();
            startedAt = CombatClock.Now() - Math.Max(0d, initialTime);
            initialLag = UnitHitLagDriver.AccumulatedDelay(animationOwnerId);
            loadingElapsed = 0f;

            if (GameSkillPaths.UseAsyncPresentation)
            {
                state = State.Loading;
                enabled = true;
                if (!ownerLoader.LoadAnimationClipAsync(address, this, activeSlotKey))
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载失败：" + address, animator);
                    ReleaseCurrent();
                    enabled = false;
                    return false;
                }
                return true;
            }

            var clip = ownerLoader.LoadAnimationClip(this, address, activeSlotKey);
            if (!clip)
            {
                Debug.LogWarning("技能动作 AnimationClip 同步加载失败：" + address, animator);
                ReleaseCurrent();
                enabled = false;
                return false;
            }
            hasLoadedRef = true;
            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, animator);
                ReleaseCurrent();
                enabled = false;
                return false;
            }
            if (initialTime > 0d)
            {
                if (!clip.isLooping && initialTime >= clip.length)
                {
                    TotalSkippedCount++;
                    ReleaseCurrent();
                    enabled = false;
                    return true;
                }
                if (clip.isLooping && clip.length > 0.0001f)
                    initialTime %= clip.length;
            }
            StartGraph(animator, clip, initialTime);
            state = State.Playing;
            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (state != State.Loading || asyncType != BaseResLoaderAsyncType.AnimationClipAsset ||
                resName != activeSlotKey || !(targetRes is AnimationClip clip) ||
                !this || !target || !target.isActiveAndEnabled || cast.CastInterrupted)
            {
                if (resName == activeSlotKey)
                {
                    state = State.Idle;
                    ownerLoader = null;
                    activeSlotKey = null;
                    activeAddress = null;
                    cast = default;
                    target = null;
                    enabled = false;
                }
                return false;
            }

            if (clip.legacy)
            {
                Debug.LogWarning("Animator 无法播放 Legacy 片段 " + clip.name, target);
                state = State.Idle;
                ownerLoader = null;
                activeSlotKey = null;
                activeAddress = null;
                cast = default;
                target = null;
                enabled = false;
                return false;
            }

            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt - (UnitHitLagDriver.AccumulatedDelay(animationOwnerId) - initialLag));
            if (!clip.isLooping && elapsed >= clip.length)
            {
                TotalSkippedCount++;
                state = State.Idle;
                ownerLoader = null;
                activeSlotKey = null;
                activeAddress = null;
                cast = default;
                target = null;
                enabled = false;
                return false;
            }
            if (clip.isLooping && clip.length > 0.0001f && elapsed > 0d)
                elapsed %= clip.length;

            try
            {
                StartGraph(target, clip, elapsed > 0.0001d ? elapsed : 0d);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                state = State.Idle;
                ownerLoader = null;
                activeSlotKey = null;
                activeAddress = null;
                cast = default;
                target = null;
                enabled = false;
                return false;
            }

            hasLoadedRef = true;
            state = State.Playing;
            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        private void StartGraph(Animator animator, AnimationClip clip, double initialTime)
        {
            motion = AnimationPlayableUtilities.PlayClip(animator, clip, out playback);
            float scale = UnitHitLagDriver.GetTimeScale(animationOwnerId);
            if (scale != 1f) SetPlaySpeed(scale);
            if (!clip.isLooping)
                motion.SetDuration(clip.length);
            if (initialTime > 0d)
            {
                motion.SetTime(initialTime);
                playback.Evaluate(0f);
            }
        }

        private void Update()
        {
            if (state == State.Loading)
            {
                if (!target || !target.isActiveAndEnabled || cast.CastInterrupted)
                {
                    StopClip();
                    return;
                }
                if (!ownerLoader || !ownerLoader.HasLoadingAsync(this, BaseResLoaderAsyncType.AnimationClipAsset, activeSlotKey))
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载中途失败，已取消：" + activeAddress, this);
                    StopClip();
                    return;
                }
                loadingElapsed += Time.unscaledDeltaTime;
                if (loadingElapsed > 30f)
                {
                    Debug.LogWarning("技能动作 AnimationClip 异步加载超时（>30s），已取消：" + activeAddress, this);
                    StopClip();
                }
                return;
            }

            if (state != State.Playing || !target || !target.isActiveAndEnabled || cast.CastInterrupted || !playback.IsValid() ||
                (!double.IsInfinity(motion.GetDuration()) && motion.GetTime() >= motion.GetDuration()))
            {
                StopClip();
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

        private void ReleaseCurrent()
        {
            if (playback.IsValid()) playback.Destroy();
            playback = default;
            motion = default;

            var loader = ownerLoader;
            string slotKey = activeSlotKey;
            bool wasLoading = state == State.Loading;
            bool hadRef = hasLoadedRef;

            state = State.Idle;
            hasLoadedRef = false;
            ownerLoader = null;
            activeSlotKey = null;
            activeAddress = null;
            cast = default;
            target = null;

            if (loader)
            {
                if (wasLoading)
                    loader.OnDestroyObj(this);
                if (hadRef && !string.IsNullOrEmpty(slotKey))
                    loader.ClearAnimationClip(this, slotKey);
            }
        }
    }
}
