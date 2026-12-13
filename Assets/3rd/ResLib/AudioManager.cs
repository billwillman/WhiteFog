using System;
using System.IO;
using UnityEngine;

public enum AudioUsage { SE, BGM, Preview }

/// <summary>Main-thread resource audio. The gameplay clock owns its own music backend.</summary>
[AddComponentMenu("")]
[RequireComponent(typeof(BaseResLoaderAsyncMono))]
public sealed class AudioManager : MonoBehaviour, ICustomLoaderEvent, IDirectAudioLoaderSupport
{
    public enum PlaybackState { Stopped, Loading, Playing, Failed }

    // The host owns the platform player. ResLib retains its URL lease until Dispose.
    public interface IDirectStream : IDisposable
    {
        bool IsPlaying { get; }
    }

    private sealed class Channel
    {
        public readonly string Slot;
        public string Tag;
        public PlaybackState State;
        public float Volume, Offset, Deadline;
        public bool Loop;
        public AudioSource Source;
        public IDirectStream Stream;

        public Channel(string slot) => Slot = slot;
    }

    private const float LoadTimeout = 12f;
    private static AudioManager instance;
    private static Func<string, string> resolveStreamPath;
    private static Func<string, float, bool, float, IDirectStream> openStream;
    private readonly Channel bgm = new Channel(nameof(AudioUsage.BGM));
    private readonly Channel preview = new Channel(nameof(AudioUsage.Preview));
    private BaseResLoaderAsyncMono loader;
    private uint sequence;
    private bool preferStream;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        ConfigureDirectStreams(null, null);
    }

    /// <summary>Return a mapped logical path for streaming, or null to use the AudioClip loader.</summary>
    public static void ConfigureDirectStreams(Func<string, string> resolve,
        Func<string, float, bool, float, IDirectStream> open)
    {
        resolveStreamPath = resolve;
        openStream = open;
    }

    private static AudioManager GetOrCreate()
    {
        if (instance) return instance;
        ResourceManagerFramePump.EnsureRunning();
        var host = new GameObject(nameof(AudioManager));
        DontDestroyOnLoad(host);
        instance = host.AddComponent<AudioManager>();
        instance.loader = host.GetComponent<BaseResLoaderAsyncMono>();
        return instance;
    }

    public static PlaybackState BGMState => instance ? instance.bgm.State : PlaybackState.Stopped;
    public static PlaybackState PreviewState => instance ? instance.preview.State : PlaybackState.Stopped;
    public static bool IsBGMPlaying => BGMState == PlaybackState.Playing;
    public static bool IsPreviewPlaying => PreviewState == PlaybackState.Playing;

    public static bool PlaySE(string path, float volume = 1f, float pitch = 1f) =>
        Play(path, AudioUsage.SE, volume, pitch: pitch);

    public static bool PlayBGM(string path, float volume = 1f, bool loop = true, float startTimeSec = 0f) =>
        Play(path, AudioUsage.BGM, volume, startTimeSec, loop);

    public static bool PlayPreview(string path, float volume = 1f, float startTimeSec = 0f) =>
        Play(path, AudioUsage.Preview, volume, startTimeSec);

    /// <summary>True means accepted, including pending loads. Only BGM loops by default. Pitch is for SE.</summary>
    public static bool Play(string path, AudioUsage usage, float volume = 1f, float startTimeSec = 0f,
        bool? loop = null, float pitch = 1f)
    {
        if (string.IsNullOrWhiteSpace(path) || !Application.isPlaying) return false;
        if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) path = path.Substring(7);
        if (!path.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase) || !Path.HasExtension(path)
            || path.Contains('#') || path.Contains('\\') || path.Contains("//") || path.Contains("/../")
            || path.Contains("/./")) return false;

        volume = Mathf.Clamp01(volume);
        switch (usage)
        {
            case AudioUsage.SE:
                return GetOrCreate().loader.PlayAudioAsync(path, volume, pitch);
            case AudioUsage.BGM:
            case AudioUsage.Preview:
                var owner = GetOrCreate();
                return owner.Begin(usage == AudioUsage.BGM ? owner.bgm : owner.preview, path, volume,
                    Mathf.Max(0, startTimeSec), loop ?? (usage == AudioUsage.BGM));
            default:
                return false;
        }
    }

    public static void StopSE() => Stop(AudioUsage.SE);
    public static void StopBGM() => Stop(AudioUsage.BGM);
    public static void StopPreview() => Stop(AudioUsage.Preview);

    public static void Stop(AudioUsage usage)
    {
        if (!instance) return;
        switch (usage)
        {
            case AudioUsage.SE: instance.loader.StopAudio(); break;
            case AudioUsage.BGM: instance.Release(instance.bgm); break;
            case AudioUsage.Preview: instance.Release(instance.preview); break;
        }
    }

    private bool Begin(Channel channel, string path, float volume, float offset, bool loop)
    {
        Release(channel);
        channel.Volume = volume;
        channel.Offset = offset;
        channel.Loop = loop;
        channel.Deadline = Time.unscaledTime + LoadTimeout;
        channel.State = PlaybackState.Loading;
        channel.Tag = (++sequence).ToString();
        try
        {
            // The loader checks this flag and can deliver a URL synchronously inside LoadAudioClipAsync.
            var mapped = openStream == null ? null : resolveStreamPath?.Invoke(path);
            preferStream = !string.IsNullOrEmpty(mapped);
            if (loader.LoadAudioClipAsync(preferStream ? mapped : path, this, channel.Slot, channel.Tag))
                return channel.State != PlaybackState.Failed;
        }
        catch (Exception ex) { Debug.LogException(ex); }
        finally { preferStream = false; }
        Release(channel, PlaybackState.Failed);
        return false;
    }

    MonoBehaviour ICustomLoaderEvent.CustomLoaderBehaviour => this;
    bool IDirectAudioLoaderSupport.PreferDirectAudioUrl => preferStream;

    bool ICustomLoaderEvent.OnLoaded(UnityEngine.Object resource, BaseResLoaderAsyncType type, string slot, string tag)
    {
        var channel = slot == bgm.Slot ? bgm : preview;
        if (type != BaseResLoaderAsyncType.AudioClipAsset || channel.Slot != slot ||
            channel.State != PlaybackState.Loading || channel.Tag != tag) return false;

        try
        {
            if (resource is ResDirectAudioAsset direct && !string.IsNullOrEmpty(direct.EffectiveUrl))
            {
                channel.Stream = openStream?.Invoke(direct.EffectiveUrl, channel.Volume, channel.Loop, channel.Offset);
                if (channel.Stream != null) return true;
            }
            else if (resource is AudioClip clip && channel.Offset < clip.length)
            {
                if (!channel.Source) channel.Source = gameObject.AddComponent<AudioSource>();
                var source = channel.Source;
                source.playOnAwake = false;
                source.clip = clip;
                source.loop = channel.Loop;
                source.volume = channel.Volume;
                source.time = channel.Offset;
                source.Play();
                return true;
            }
        }
        catch (Exception ex) { Debug.LogException(ex); }
        // Returning false declines ownership. The loader releases this result after the callback.
        if (channel.Source) channel.Source.clip = null;
        channel.State = PlaybackState.Failed;
        return false;
    }

    private void Update()
    {
        Tick(bgm);
        Tick(preview);
    }

    private void Tick(Channel channel)
    {
        if (channel.State != PlaybackState.Loading && channel.State != PlaybackState.Playing) return;
        bool hasClip = channel.Source && channel.Source.clip;
        if (channel.Stream != null ? channel.Stream.IsPlaying : hasClip && channel.Source.isPlaying)
            channel.State = PlaybackState.Playing;
        else if (channel.State == PlaybackState.Playing)
            Release(channel);
        else if (Time.unscaledTime >= channel.Deadline ||
                 (hasClip && channel.Source.clip.loadState == AudioDataLoadState.Failed) ||
                 (!hasClip && channel.Stream == null &&
                  !loader.HasLoadingAsync(this, BaseResLoaderAsyncType.AudioClipAsset, channel.Slot)))
            Release(channel, PlaybackState.Failed);
    }

    private void Release(Channel channel, PlaybackState state = PlaybackState.Stopped)
    {
        channel.Tag = null;
        channel.State = state;
        if (channel.Source)
        {
            channel.Source.Stop();
            channel.Source.clip = null;
        }
        try { channel.Stream?.Dispose(); }
        catch (Exception ex) { Debug.LogException(ex); }
        channel.Stream = null;
        if (loader) loader.ClearAudioClip(this, channel.Slot);
    }

    private void OnDestroy()
    {
        Release(preview);
        Release(bgm);
        if (instance == this) instance = null;
    }
}
