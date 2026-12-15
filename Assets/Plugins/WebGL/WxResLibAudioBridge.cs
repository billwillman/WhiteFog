#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using WeChatWASM;

namespace SoftKitty.Platform
{
    // Only raw entries opt in. The regular AudioClip and spatial skill loaders keep their own lifetimes.
    internal sealed class WxResLibAudioBridge : IPreparedDirectAudioPlayback
    {
        private static bool? supportsOgg;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            supportsOgg = null;
            AudioManager.ConfigureDirectStreams(Resolve, Open);
            MiniGame_ResProxyMgr.RestorePreloadedAudio = Restore;
            DirectAudioLeaseRegistry.PlaybackHandler = new WxResLibAudioBridge();
        }

        [DllImport("__Internal")] private static extern int WxWebAudio_Init();
        [DllImport("__Internal")] private static extern int WxWebAudio_PlayDirect(
            string key, string url, string content, float volume, float pitch, int loop);
        [DllImport("__Internal")] private static extern void WxWebAudio_StopDirect(int token);
        [DllImport("__Internal")] private static extern void WxWebAudio_UnloadSeBank(string bank);

        [DllImport("__Internal")] private static extern int WxWebAudio_PrepareDirect(string key, string url, string content);
        [DllImport("__Internal")] private static extern float WxWebAudio_DirectDuration(int token);
        [DllImport("__Internal")] private static extern int WxWebAudio_StartDirect(int token, float volume, float pitch, float offset);

        public int PrepareDirectAudio(ResDirectAudioAsset asset) =>
            asset && !string.IsNullOrEmpty(asset.EffectiveUrl)
                ? WxWebAudio_PrepareDirect(asset.LogicalPath, asset.EffectiveUrl, asset.ContentMd5WithExt) : 0;

        public float GetDirectDuration(int token) => WxWebAudio_DirectDuration(token);

        public bool StartPreparedAudio(int token, float volume, float pitch, float offset) =>
            WxWebAudio_StartDirect(token, volume, pitch, offset) > 0;

        public int PlayDirectAudio(ResDirectAudioAsset asset, float volume, float pitch, bool loop)
        {
            if (!asset || string.IsNullOrEmpty(asset.EffectiveUrl)) return 0;
            // Defer context creation until an actual direct sound. Keep ResLib's built-in
            // InnerAudio fallback on devices where WebAudio cannot be initialized.
            if (WxWebAudio_Init() == 0)
            {
                if (!ReferenceEquals(DirectAudioLeaseRegistry.PlaybackHandler, this)) return 0;
                DirectAudioLeaseRegistry.PlaybackHandler = null;
                return DirectAudioLeaseRegistry.Play(asset, volume, pitch, loop);
            }
            return WxWebAudio_PlayDirect(asset.LogicalPath, asset.EffectiveUrl,
                asset.ContentMd5WithExt, volume, pitch, loop ? 1 : 0);
        }

        public void StopDirectAudioVoice(int voiceToken) => WxWebAudio_StopDirect(voiceToken);

        public void UnloadDirectAudioBuffer(ResDirectAudioAsset asset)
        {
            if (asset && !string.IsNullOrEmpty(asset.LogicalPath))
                WxWebAudio_UnloadSeBank(asset.LogicalPath);
        }

        private static string Resolve(string path)
        {
            var proxy = MiniGame_ResProxyMgr.Instance;
            if (proxy == null || !proxy.TryResolveDirectAudio(path, out _, out _, out var key)) return null;
            if ((!IsOgg(path) && !IsOgg(key)) || (supportsOgg ??= QueryOggSupport())) return path;

            // Keep the lease on the actual mapped variant. Without a safe sibling use Unity decoding.
            string Variant(string extension)
            {
                var sibling = Path.ChangeExtension(path, extension);
                return proxy.TryResolveDirectAudio(sibling, out _, out _, out var file) && !IsOgg(file)
                    ? sibling : null;
            }
            return Variant(".m4a") ?? Variant(".wav");
        }

        private static bool IsOgg(string path) => path?.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) == true;

        private static AudioManager.IDirectStream Open(string url, float volume, bool loop, float offset)
        {
            var player = WX.CreateInnerAudioContext(new InnerAudioContextParam
            {
                src = url, loop = loop, autoplay = true, volume = Mathf.Clamp01(volume),
                startTime = Mathf.Max(0, offset), needDownload = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            });
            if (player == null) return null;
            var stream = new Stream(player);
            try
            {
                player.Play();
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private sealed class Stream : AudioManager.IDirectStream
        {
            private WXInnerAudioContext player;
            internal Stream(WXInnerAudioContext player) => this.player = player;
            public bool IsPlaying => player != null && player.isPlaying;
            public void Dispose()
            {
                var context = player;
                player = null;
                if (context == null) return;
                try { context.Stop(); }
                finally { context.Destroy(); }
            }
        }

        // Copy from the launcher cache, or save downloaded bytes. Publish only verified content.
        private static System.Collections.IEnumerator Restore(string url, string destination, long size, byte[] download)
        {
            string source = download == null ? WX.GetCachePath(url) : null;
            if (download == null && string.IsNullOrEmpty(source)) yield break;
            int slash = destination.LastIndexOf('/');
            string name = destination.Substring(slash + 1);
            if (name.Length <= 33 || name[32] != '.') yield break;

            var fs = WX.GetFileSystemManager();
            string dir = destination.Substring(0, slash);
            if (fs.AccessSync(dir) != "access:ok") fs.MkdirSync(dir, true);
            string temp = destination + ".part-" + Guid.NewGuid().ToString("N");
            bool cancelled = false, copied = false, finished = false;
            void Cleanup()
            {
                try { if (fs.AccessSync(temp) == "access:ok") fs.UnlinkSync(temp); }
                catch (Exception e) { Debug.LogWarning($"[Preload] Temporary audio cleanup: {e.Message}"); }
            }

            try
            {
                void Saved(WXTextResponse _) { copied = true; finished = true; if (cancelled) Cleanup(); }
                void Failed(WXTextResponse _) { finished = true; if (cancelled) Cleanup(); }
                if (download == null)
                    fs.CopyFile(new CopyFileParam { srcPath = source, destPath = temp, success = Saved, fail = Failed });
                else
                    fs.WriteFile(new WriteFileParam
                    {
                        filePath = temp, data = download, encoding = "binary", success = Saved, fail = Failed
                    });
                double deadline = Time.realtimeSinceStartupAsDouble + 5;
                while (!finished && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                if (!copied) yield break;

                // Cache names alone cannot prove that an interrupted write has valid contents.
                byte[] bytes = download;
                if (bytes == null)
                {
                    finished = false;
                    fs.ReadFile(new ReadFileParam
                    {
                        filePath = temp,
                        success = result => { bytes = result.binData; finished = true; },
                        fail = _ => finished = true
                    });
                    while (!finished && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                }
                if (bytes == null || bytes.LongLength != size) yield break;
                using (var hash = System.Security.Cryptography.MD5.Create())
                {
                    const int chunk = 256 * 1024;
                    int offset = 0;
                    while (bytes.Length - offset > chunk)
                    {
                        hash.TransformBlock(bytes, offset, chunk, null, 0);
                        offset += chunk;
                        yield return null;
                    }
                    hash.TransformFinalBlock(bytes, offset, bytes.Length - offset);
                    string digest = BitConverter.ToString(hash.Hash).Replace("-", "");
                    if (!name.StartsWith(digest, StringComparison.OrdinalIgnoreCase)) yield break;
                }
                if (fs.AccessSync(destination) != "access:ok") fs.RenameSync(temp, destination);
            }
            finally
            {
                cancelled = true;
                Cleanup();
            }
        }

        private static bool QueryOggSupport()
        {
            try
            {
                var platform = WX.GetSystemInfoSync()?.platform;
                return !string.IsNullOrEmpty(platform) &&
                    !platform.Equals("ios", StringComparison.OrdinalIgnoreCase) &&
                    !platform.Equals("mac", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}
#endif
