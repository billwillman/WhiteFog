using System;
#if (UNITY_WEIXINMINIGAME || WEIXINMINIGAME) && !UNITY_EDITOR
using System.Runtime.InteropServices;
using UnityEngine.Networking;
using WeChatWASM;
#endif

namespace NsLib.Preloading
{
    public sealed class WxLoadingPlatform : ILoadingPlatform
    {
#if (UNITY_WEIXINMINIGAME || WEIXINMINIGAME) && !UNITY_EDITOR
        public static readonly ILoadingPlatform Instance = new WxLoadingPlatform();
        public void InitializeLoading(Action<string> ready) => WX.InitSDK(code => ready("WXSDK 已就绪"));

        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file)
        {
            string cached = WX.GetCachePath(url);
            if (file.IsRawFile) return new AudioFile(url, file.contentMd5, file.fileSize, cached);
            return new Bundle(url, !string.IsNullOrEmpty(cached), file.fileSize);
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

        sealed class AudioFile : IPreloadTransfer
        {
            [DllImport("__Internal")] static extern int WxPreload_Open(string url, string name, double size, string cache);
            [DllImport("__Internal")] static extern double WxPreload_Bytes(int id);
            [DllImport("__Internal")] static extern int WxPreload_State(int id);
            [DllImport("__Internal")] static extern void WxPreload_Close(int id);
            int handle, state;
            public bool Cached => state == 2;
            public bool Succeeded => state > 0;
            public bool Retryable => state != -2;
            public long Bytes { get; private set; }

            internal AudioFile(string url, string name, long length, string cache)
            {
                handle = WxPreload_Open(url, name, length, cache ?? string.Empty);
            }

            public bool Tick()
            {
                if (handle == 0) return true;
                state = WxPreload_State(handle);
                Bytes = (long)WxPreload_Bytes(handle);
                return state != 0;
            }

            public void Dispose()
            {
                int id = handle;
                handle = 0;
                if (id != 0) WxPreload_Close(id);
            }
        }
#else
        public static ILoadingPlatform Instance => UnityLoadingPlatform.Instance;
        public void InitializeLoading(Action<string> ready) => Instance.InitializeLoading(ready);
        public IPreloadTransfer OpenTransfer(string url, FileListDataLoader.FileEntry file) => Instance.OpenTransfer(url, file);
#endif
    }
}
