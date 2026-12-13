using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
using WeChatWASM;
#endif

public interface IDirectAudioLoaderSupport
{
    bool PreferDirectAudioUrl { get; }
}

public interface IDirectAudioPlaybackHandler
{
    /// <summary>Preload/decode and play a direct-copy audio URL/local cache path, returning a positive voice token if playing.</summary>
    int PlayDirectAudio(ResDirectAudioAsset asset, float volume, float pitch, bool loop);
    void StopDirectAudioVoice(int voiceToken);
    void UnloadDirectAudioBuffer(ResDirectAudioAsset asset);
}

public sealed class ResDirectAudioAsset : ScriptableObject
{
    public string LogicalPath { get; internal set; }
    public string ResolvedUrl { get; internal set; }
    public string LocalCachePath { get; internal set; }
    public string ContentMd5WithExt { get; internal set; }
    public string EffectiveUrl => !string.IsNullOrEmpty(LocalCachePath) ? LocalCachePath : ResolvedUrl;
    public int RefCount { get; internal set; }
}

public static class DirectAudioLeaseRegistry
{
    private static readonly Dictionary<string, ResDirectAudioAsset> leases = new Dictionary<string, ResDirectAudioAsset>();
    public static event Action<ResDirectAudioAsset> OnDirectAudioReleasedAtZeroRef;
    public static IDirectAudioPlaybackHandler PlaybackHandler { get; set; }
    public static int ActiveLeaseCount => leases.Count;

    public static bool TryGetActiveLease(string logicalPath, out ResDirectAudioAsset asset)
    {
        return leases.TryGetValue(FileListDataLoader.NormalizeRawLogicalKey(logicalPath), out asset);
    }

    public static ResDirectAudioAsset Retain(string logicalPath, string resolvedUrl, string localCachePath, string contentMd5WithExt)
    {
        string key = FileListDataLoader.NormalizeRawLogicalKey(logicalPath);
        if (key.Length == 0)
            return null;
        if (!leases.TryGetValue(key, out var asset))
        {
            asset = ScriptableObject.CreateInstance<ResDirectAudioAsset>();
            asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
            asset.LogicalPath = key.Substring(FileListDataLoader.RawEntryPrefix.Length);
            leases.Add(key, asset);
        }
        if (!string.IsNullOrEmpty(contentMd5WithExt) && asset.ContentMd5WithExt != contentMd5WithExt)
        {
            asset.ContentMd5WithExt = contentMd5WithExt;
            asset.LocalCachePath = string.Empty;
        }
        if (!string.IsNullOrEmpty(resolvedUrl))
            asset.ResolvedUrl = resolvedUrl;
        if (!string.IsNullOrEmpty(localCachePath))
            asset.LocalCachePath = localCachePath;
        asset.RefCount++;
        return asset;
    }

    public static void Release(ResDirectAudioAsset asset)
    {
        if (object.ReferenceEquals(asset, null) || asset.RefCount <= 0)
            return;
        asset.RefCount--;
        if (asset.RefCount != 0)
            return;

        leases.Remove(FileListDataLoader.RawEntryPrefix + asset.LogicalPath);
        try
        {
            try
            {
                PlaybackHandler?.UnloadDirectAudioBuffer(asset);
            }
            finally
            {
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
                StopFallbackVoices(asset);
#endif
                OnDirectAudioReleasedAtZeroRef?.Invoke(asset);
            }
        }
        finally
        {
            DestroyAsset(asset);
        }
    }

    private static void DestroyAsset(ResDirectAudioAsset asset)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(asset);
        else
            UnityEngine.Object.DestroyImmediate(asset);
    }

    public static int Play(ResDirectAudioAsset asset, float volume = 1f, float pitch = 1f, bool loop = false)
    {
        if (asset == null)
            return 0;
        if (PlaybackHandler != null)
            return PlaybackHandler.PlayDirectAudio(asset, volume, pitch, loop);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        var ctx = WX.CreateInnerAudioContext(new InnerAudioContextParam {
            src = asset.EffectiveUrl, autoplay = true, loop = loop, volume = Mathf.Clamp01(volume),
            playbackRate = Mathf.Clamp(pitch, 0.5f, 2f), needDownload = string.IsNullOrEmpty(asset.LocalCachePath)
        });
        if (ctx == null)
            return 0;
        do {
            nextVoice = nextVoice == int.MaxValue ? 1 : nextVoice + 1;
        } while (voices.ContainsKey(nextVoice));
        int token = nextVoice;
        voices.Add(token, (ctx, asset));
        if (!loop)
            ctx.OnEnded(() => StopFallbackVoice(token));
        ctx.OnError(_ => StopFallbackVoice(token));
        return token;
#else
        return 0;
#endif
    }

    public static void StopVoice(int voiceToken)
    {
        if (voiceToken <= 0)
            return;
        PlaybackHandler?.StopDirectAudioVoice(voiceToken);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        StopFallbackVoice(voiceToken);
#endif
    }

#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
    private static int nextVoice;
    private static readonly Dictionary<int, (WXInnerAudioContext context, ResDirectAudioAsset asset)> voices =
        new Dictionary<int, (WXInnerAudioContext, ResDirectAudioAsset)>();

    private static void StopFallbackVoice(int token)
    {
        if (voices.TryGetValue(token, out var voice))
        {
            voices.Remove(token);
            try { voice.context.Stop(); }
            finally { voice.context.Destroy(); }
        }
    }

    private static void StopFallbackVoices(ResDirectAudioAsset asset)
    {
        if (voices.Count == 0)
            return;
        foreach (int token in new List<int>(voices.Keys))
            if (voices.TryGetValue(token, out var voice) && (asset == null || ReferenceEquals(voice.asset, asset)))
                StopFallbackVoice(token);
    }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        StopFallbackVoices(null);
#endif
        foreach (var asset in leases.Values)
        {
            asset.RefCount = 0;
            DestroyAsset(asset);
        }
        leases.Clear();
        PlaybackHandler = null;
        OnDirectAudioReleasedAtZeroRef = null;
    }

    public static void ResetForTest() => ResetStaticState();
}
