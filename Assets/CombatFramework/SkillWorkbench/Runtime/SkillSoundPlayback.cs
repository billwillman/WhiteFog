using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillAudioBinding
    {
        public string path = "";
        public string guid = "";
        public float clipLength;
        public bool preferDirectPlayback;

        public SkillAudioBinding Copy() => new SkillAudioBinding
        {
            path = path,
            guid = guid,
            clipLength = clipLength,
            preferDirectPlayback = preferDirectPlayback
        };
    }

    // Preparation never starts a sound. Only the skill clock decides whether it is still timely.
    public interface IPreparedDirectAudioPlayback : IDirectAudioPlaybackHandler
    {
        int PrepareDirectAudio(ResDirectAudioAsset asset);
        // Zero while loading, negative on failure or completion, otherwise the decoded length in seconds.
        float GetDirectDuration(int token);
        bool StartPreparedAudio(int token, float volume, float pitch, float offset);
    }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(BaseResLoaderAsyncMono), typeof(AudioSource))]
    public sealed class SkillSoundPlayback : MonoBehaviour, ICustomLoaderEvent
    {
        private enum NodeState { Idle, Loading, PreparingDirect, Playing }

        private sealed class ScenePool : MonoBehaviour
        {
            private const int MaxIdleNodes = 8;
            private static readonly Dictionary<Scene, ScenePool> pools = new Dictionary<Scene, ScenePool>();
            private readonly Stack<SkillSoundPlayback> idle = new Stack<SkillSoundPlayback>();
            private Scene poolScene;

            internal static ScenePool For(Scene scene)
            {
                if (!scene.IsValid() || !scene.isLoaded) return null;
                SkillPreviewResources.EnsureInitialized();
                if (pools.TryGetValue(scene, out var existing) && existing && existing.gameObject)
                    return existing;

                var root = new GameObject("技能音效池");
                SceneManager.MoveGameObjectToScene(root, scene);
                var pool = root.AddComponent<ScenePool>();
                pool.poolScene = scene;
                pools[scene] = pool;
                SkillPlayback.TrackTemporaryObject(root);
                return pool;
            }

            internal static ScenePool TryGet(Scene scene) =>
                pools.TryGetValue(scene, out var existing) && existing && existing.gameObject ? existing : null;

            internal int IdleCount => idle.Count;

            internal SkillSoundPlayback Rent()
            {
                while (idle.Count > 0)
                {
                    var cached = idle.Pop();
                    if (cached && cached.gameObject) return cached;
                }

                var go = new GameObject("技能音效节点", typeof(BaseResLoaderAsyncMono), typeof(AudioSource), typeof(SkillSoundPlayback));
                go.transform.SetParent(transform, false);
                return go.GetComponent<SkillSoundPlayback>();
            }

            internal void Return(SkillSoundPlayback node)
            {
                if (!node || !node.gameObject) return;
                if (!this || !gameObject || idle.Count >= MaxIdleNodes)
                {
                    Destroy(node.gameObject);
                    return;
                }
                idle.Push(node);
            }

            private void OnDestroy()
            {
                if (pools.TryGetValue(poolScene, out var registered) && registered == this)
                    pools.Remove(poolScene);
                idle.Clear();
            }
        }

        internal static int TotalPlayedCount { get; private set; }
        internal static int TotalSkippedCount { get; private set; }

        internal static void ResetDiagnostics()
        {
            TotalPlayedCount = 0;
            TotalSkippedCount = 0;
        }

        private BaseResLoaderAsyncMono loader;
        private AudioSource source;
        private ScenePool pool;
        private NodeState state;
        private string address;
        private AudioClip syncClip;
        private IPreparedDirectAudioPlayback directPlayer;
        private int directVoice;
        private bool loadedViaAsync;
        private double startedAt;
        private float duration;
        private bool spatial;
        private SkillEntityHandle targetHandle;
        private Vector3 lastPosition;
        private float volume;
        private bool engineStartedPlaying;
        private float playElapsed;
        private float playDuration;
        private float loadingElapsed;

        public MonoBehaviour CustomLoaderBehaviour => this;

        internal bool IsPlaying => state == NodeState.Playing;
        internal bool IsSpatial => spatial;
        internal string CurrentAddress => address;
        internal float LastStartOffset { get; private set; }
        internal float CurrentPlayDuration => playDuration;

        private void Awake()
        {
            loader = GetComponent<BaseResLoaderAsyncMono>();
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            enabled = false;
        }

        internal static void Play2D(Scene scene, string address, double startedAt, float duration, float volume)
            => Play2D(scene, address, startedAt, duration, volume, false);

        internal static void Play2D(Scene scene, string address, double startedAt, float duration, float volume,
            bool preferDirectPlayback)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            var ownerPool = ScenePool.For(scene);
            if (!ownerPool) return;
            ownerPool.Rent().Begin(ownerPool, address, startedAt, duration, false, default, Vector3.zero, volume, preferDirectPlayback);
        }

        internal static void Play3D(Scene scene, string address, double startedAt, float duration,
            SkillEntityHandle target, Vector3 fallbackPosition, float volume)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            var ownerPool = ScenePool.For(scene);
            if (!ownerPool) return;
            ownerPool.Rent().Begin(ownerPool, address, startedAt, duration, true, target, fallbackPosition, volume);
        }

        internal static int ActiveNodeCount(Scene scene)
        {
            var ownerPool = ScenePool.TryGet(scene);
            return ownerPool ? ownerPool.transform.childCount - ownerPool.IdleCount : 0;
        }

        private void Begin(ScenePool ownerPool, string clipAddress, double triggerTime, float configuredDuration,
            bool is3d, SkillEntityHandle target, Vector3 fallbackPos, float soundVolume, bool preferDirectPlayback = false)
        {
            pool = ownerPool;
            address = clipAddress;
            startedAt = triggerTime;
            duration = configuredDuration;
            spatial = is3d;
            targetHandle = target;
            lastPosition = fallbackPos;
            volume = soundVolume;
            loadingElapsed = 0f;
            loadedViaAsync = GameSkillPaths.UseAsyncPresentation;

            if (spatial)
            {
                var actor = targetHandle.Actor;
                if (actor) lastPosition = actor.transform.position;
                transform.position = lastPosition;
            }

            else if (preferDirectPlayback && DirectAudioLeaseRegistry.PlaybackHandler is IPreparedDirectAudioPlayback player)
            {
                var mapped = loader.LoadDirectAudioIfMapped(this, address, address);
                if (mapped)
                {
                    // Even with synchronous AB loading, a mapped file needs an asynchronous decoder.
                    loadedViaAsync = true;
                    directPlayer = player;
                    directVoice = player.PrepareDirectAudio(mapped);
                    state = NodeState.PreparingDirect;
                    enabled = true;
                    UpdateDirectLoad();
                    return;
                }
            }

            LoadClip();
        }

        private void LoadClip()
        {
            if (loadedViaAsync)
            {
                state = NodeState.Loading;
                enabled = true;
                if (!loader.LoadAudioClipAsync(address, this, address))
                {
                    Debug.LogWarning("技能音效异步加载失败：" + address, this);
                    Recycle(clearLoaded: false);
                }
                return;
            }

            if (!loader.LoadAudioClip(ref syncClip, address) || !syncClip)
            {
                Debug.LogWarning("技能音效同步加载失败：" + address, this);
                Recycle(clearLoaded: false);
                return;
            }
            StartPlayback(syncClip, 0f);
        }

        private void UpdateDirectLoad()
        {
            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt);
            if (duration > 0f && elapsed >= duration)
            {
                TotalSkippedCount++;
                Recycle(clearLoaded: true);
                return;
            }

            float length = directVoice > 0 ? directPlayer.GetDirectDuration(directVoice) : -1f;
            if (length < 0f)
            {
                // No context or decoding failed. Return the URL lease before requesting a Unity clip.
                FallbackToClip();
                return;
            }
            if (length == 0f || AudioListener.pause)
            {
                if (loadingElapsed > LoadingTimeout) Recycle(clearLoaded: true);
                return;
            }

            if (!TryStartOffset(length, out var offset))
            {
                TotalSkippedCount++;
                Recycle(clearLoaded: true);
                return;
            }
            if (!directPlayer.StartPreparedAudio(directVoice, PlaybackVolume(SGD_Settings.Instance), source.pitch, offset))
            {
                FallbackToClip();
                return;
            }
            MarkPlaying(length, offset);
        }

        private void FallbackToClip()
        {
            StopDirect();
            loader.ClearAudioClip(this, address);
            LoadClip();
        }

        private void StopDirect()
        {
            if (directVoice > 0) directPlayer.StopDirectAudioVoice(directVoice);
            directVoice = 0;
            directPlayer = null;
        }

        private bool TryStartOffset(float length, out float offset)
        {
            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt);
            float limit = duration > 0f ? Mathf.Min(duration, length) : length;
            offset = elapsed > 0.02d ? (float)elapsed : 0f;
            return elapsed < limit && elapsed < length - 0.01f;
        }

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (state != NodeState.Loading || asyncType != BaseResLoaderAsyncType.AudioClipAsset || !(targetRes is AudioClip clip))
                return false;

            if (!TryStartOffset(clip.length, out var offset))
            {
                TotalSkippedCount++;
                Recycle(clearLoaded: false);
                return false;
            }

            try
            {
                StartPlayback(clip, offset);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                Recycle(clearLoaded: false);
                return false;
            }
            return true;
        }

        private float PlaybackVolume(SGD_Settings settings) =>
            Mathf.Clamp01(volume * (settings ? settings.VolumeMultiplier : 1f));

        private void StartPlayback(AudioClip clip, float startOffset)
        {
            if (spatial)
            {
                var actor = targetHandle.Actor;
                if (actor) lastPosition = actor.transform.position;
                transform.position = lastPosition;
            }

            var settings = SGD_Settings.Instance;
            source.Stop();
            source.clip = clip;
            source.loop = false;
            source.spatialBlend = spatial ? 1f : 0f;
            source.priority = settings ? settings.AudioPriority : 128;
            source.volume = PlaybackVolume(settings);

            float appliedOffset = 0f;
            if (startOffset > 0.02f && clip.length > 0.04f && startOffset < clip.length - 0.01f &&
                (clip.loadType != AudioClipLoadType.Streaming || clip.loadState == AudioDataLoadState.Loaded))
            {
                appliedOffset = Mathf.Clamp(startOffset, 0f, Mathf.Max(0f, clip.length - 0.01f));
                try
                {
                    source.time = appliedOffset;
                }
                catch
                {
                    appliedOffset = 0f;
                    source.time = 0f;
                }
            }
            else
            {
                source.time = 0f;
            }
            source.Play();

            engineStartedPlaying = source.isPlaying;
            MarkPlaying(clip.length, appliedOffset);
        }

        private void MarkPlaying(float length, float appliedOffset)
        {
            LastStartOffset = appliedOffset;
            playElapsed = 0f;
            float remainingLength = Mathf.Max(0.01f, length - appliedOffset);
            playDuration = Mathf.Max(0.01f, remainingLength / Mathf.Max(0.01f, Mathf.Abs(source.pitch)));
            state = NodeState.Playing;
            enabled = true;
            TotalPlayedCount++;
        }

        private const float LoadingTimeout = 30f;

        private void Update()
        {
            if (state == NodeState.PreparingDirect)
            {
                loadingElapsed += Time.unscaledDeltaTime;
                UpdateDirectLoad();
                return;
            }
            if (state == NodeState.Loading)
            {
                if (!loader || !loader.HasLoadingAsync(this, BaseResLoaderAsyncType.AudioClipAsset, address))
                {
                    Debug.LogWarning("技能音效异步加载中途失败，已取消：" + address, this);
                    Recycle(clearLoaded: false);
                    return;
                }
                loadingElapsed += Time.unscaledDeltaTime;
                if (loadingElapsed > LoadingTimeout)
                {
                    Debug.LogWarning("技能音效异步加载超时（>30s），已取消：" + address, this);
                    loader.OnDestroyObj(this);
                    Recycle(clearLoaded: false);
                }
                return;
            }

            if (state != NodeState.Playing)
            {
                enabled = false;
                return;
            }

            if (spatial)
            {
                var actor = targetHandle.Actor;
                if (actor) lastPosition = actor.transform.position;
                transform.position = lastPosition;
            }

            if (AudioListener.pause)
            {
                if (Time.deltaTime <= 0f) return;
                playElapsed += Time.deltaTime;
                if (playElapsed >= playDuration + 0.25f)
                    Recycle(clearLoaded: true);
                return;
            }
            playElapsed += Time.unscaledDeltaTime;

            if (directPlayer != null)
            {
                if (directPlayer.GetDirectDuration(directVoice) <= 0f || playElapsed >= playDuration + 0.25f)
                    Recycle(clearLoaded: true);
                return;
            }

            bool finished = engineStartedPlaying
                ? ((!source.isPlaying && (Application.isFocused || Application.runInBackground)) || playElapsed >= playDuration + 0.25f)
                : playElapsed >= playDuration;

            if (finished) Recycle(clearLoaded: true);
        }

        private void OnDestroy()
        {
            StopDirect();
            if (state == NodeState.Loading && loader)
                loader.OnDestroyObj(this);
            else if ((state == NodeState.Playing || state == NodeState.PreparingDirect) && loader)
            {
                if (loadedViaAsync && !string.IsNullOrEmpty(address))
                    loader.ClearAudioClip(this, address);
                else if (syncClip)
                    loader.ClearAudioClip(ref syncClip);
            }
            if (source)
            {
                source.Stop();
                source.clip = null;
            }
            address = null;
            syncClip = null;
            pool = null;
            state = NodeState.Idle;
        }

        private void Recycle(bool clearLoaded)
        {
            StopDirect();
            string loadedAddress = address;
            state = NodeState.Idle;
            enabled = false;
            address = null;
            targetHandle = default;

            if (source)
            {
                source.Stop();
                source.clip = null;
            }

            if (clearLoaded && loader)
            {
                if (loadedViaAsync && !string.IsNullOrEmpty(loadedAddress))
                    loader.ClearAudioClip(this, loadedAddress);
                else if (syncClip)
                    loader.ClearAudioClip(ref syncClip);
            }
            syncClip = null;

            var ownerPool = pool;
            pool = null;
            if (ownerPool) ownerPool.Return(this);
            else if (gameObject) Destroy(gameObject);
        }
    }
}
