using System;
#if (UNITY_WEIXINMINIGAME || WEIXINMINIGAME) && !UNITY_EDITOR
using System.Runtime.InteropServices;
using UnityEngine.Networking;
using WeChatWASM;
#endif

namespace NsLib.Preloading
{
    public sealed class WxLoadingPlatform : IResumableLoadingPlatform
    {
#if (UNITY_WEIXINMINIGAME || WEIXINMINIGAME) && !UNITY_EDITOR
        public static readonly IResumableLoadingPlatform Instance = new WxLoadingPlatform();
        public void InitializeLoading(Action<string> ready) => WX.InitSDK(code => ready("WXSDK 已就绪"));

        [DllImport("__Internal")] static extern void WxPreload_Prune(string keys);
        public void PrunePartials(System.Collections.Generic.HashSet<string> validKeys) =>
            WxPreload_Prune(string.Join("\n", validKeys));

        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file) =>
            OpenTransfer(url, file, null);
        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file, Action storageFull)
        {
            string cached = WX.GetCachePath(url);
            if (!file.IsRawFile && (!string.IsNullOrEmpty(cached) || file.fileSize <= 0))
                return new Bundle(url, !string.IsNullOrEmpty(cached), file.fileSize);
            return new RangedFile(url, file, cached, storageFull);
        }

        // Keep AB downloads in the SDK cache. Never open a second raw HTTP request for an AB.
        sealed class Bundle : IPreloadTransfer
        {
            readonly string url;
            readonly long length;
            UnityWebRequest request;
            public bool Cached { get; }
            public bool Succeeded { get; private set; }
            public bool Retryable { get; private set; } = true;
            public long Bytes { get; private set; }

            internal Bundle(string url, bool cached, long length)
            {
                this.url = url;
                this.length = length;
                Cached = cached;
            }

            public bool Tick()
            {
                if (Cached) return Succeeded = true;
                if (request == null)
                {
                    request = WXAssetBundle.GetAssetBundle(url);
                    request.SendWebRequest();
                }
                Bytes = (long)request.downloadedBytes;
                if (!request.isDone) return false;
                long code = request.responseCode;
                Retryable = code < 400 || code == 408 || code == 429 || code >= 500;
                Succeeded = request.result == UnityWebRequest.Result.Success &&
                    (request.downloadHandler as DownloadHandlerWXAssetBundle)?.assetBundle != null;
                if (Succeeded && length > 0) Bytes = length;
                return true;
            }

            public void Dispose()
            {
                var current = request;
                request = null;
                if (current == null) return;
                using (current)
                {
                    if (!current.isDone) current.Abort();
                    else if (current.result == UnityWebRequest.Result.Success)
                    {
                        var bundle = (current.downloadHandler as DownloadHandlerWXAssetBundle)?.assetBundle;
                        if (bundle != null) bundle.WXUnload(true);
                    }
                }
            }
        }

        // SDK bundles must be visible through WX.GetCachePath before ResLib loads the index.
        sealed class RangedFile : IPreloadTransfer
        {
            [DllImport("__Internal")] static extern int WxPreload_Open(string url, string name, double size, string cache, int bundle);
            [DllImport("__Internal")] static extern double WxPreload_Bytes(int id);
            [DllImport("__Internal")] static extern int WxPreload_State(int id);
            [DllImport("__Internal")] static extern void WxPreload_Close(int id);
            readonly Action storageFull;
            readonly string url;
            readonly long length;
            readonly bool bundle;
            Bundle sdk;
            int handle, state;
            public bool Cached => sdk?.Cached ?? state == 2;
            public bool Succeeded => sdk?.Succeeded ?? state > 0;
            public bool Retryable => sdk?.Retryable ?? (state != -2 && state != -3);
            public long Bytes => sdk?.Bytes ?? bytes;
            long bytes;

            internal RangedFile(string url, FileListDataLoader.FileEntry file, string cache, Action storageFull)
            {
                this.storageFull = storageFull;
                this.url = url;
                length = file.fileSize;
                bundle = !file.IsRawFile;
                handle = WxPreload_Open(url, file.contentMd5, length, cache ?? string.Empty, bundle ? 1 : 0);
            }

            public bool Tick()
            {
                if (sdk != null) return sdk.Tick();
                if (handle == 0) return true;
                state = WxPreload_State(handle);
                bytes = (long)WxPreload_Bytes(handle);
                if (state == -3) storageFull?.Invoke();
                if (bundle && (state == -4 || state > 0 && string.IsNullOrEmpty(WX.GetCachePath(url))))
                {
                    Close();
                    sdk = new Bundle(url, false, length);
                    return sdk.Tick();
                }
                return state != 0;
            }

            void Close()
            {
                int id = handle;
                handle = 0;
                if (id != 0) WxPreload_Close(id);
            }

            public void Dispose()
            {
                Close();
                sdk?.Dispose();
            }
        }
#else
        public static IResumableLoadingPlatform Instance => UnityLoadingPlatform.Instance;
        public void PrunePartials(System.Collections.Generic.HashSet<string> validKeys) => Instance.PrunePartials(validKeys);
        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file, Action full) =>
            Instance.OpenTransfer(url, file, full);
        public void InitializeLoading(Action<string> ready) => Instance.InitializeLoading(ready);
        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file) => Instance.OpenTransfer(url, file);
#endif
    }
}
