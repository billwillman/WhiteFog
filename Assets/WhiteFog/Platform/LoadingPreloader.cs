using System;
using System.Collections.Generic;
using UnityEngine;
using Entry = FileListDataLoader.FileEntry;

namespace NsLib.Preloading
{
    // Receives only manifest metadata. No UI object, song, scene or audio clock crosses the adapter.
    public interface ILoadingPlatform
    {
        void InitializeLoading(Action<string> ready);
        IPreloadTransfer OpenTransfer(string url, Entry file);
    }

    public interface IResumableLoadingPlatform : ILoadingPlatform
    {
        void PrunePartials(HashSet<string> validKeys);
        IPreloadTransfer OpenTransfer(string url, Entry file, Action storageFull);
    }

    public readonly struct DownloadBytes
    {
        public readonly long Received, Total;
        public DownloadBytes(long received, long total)
        {
            Total = total;
            Received = Math.Max(0, total < 0 ? received : Math.Min(total, received));
        }
        public float Fraction => Total > 0 ? (float)((double)Received / Total) : 0;
        public string Label => Total < 0 ? Size(Received) : Size(Received) + " / " + Size(Total);
        static string Size(long n) => n >= 1048576 ? (n / 1048576d).ToString("0.00") + " MiB" :
            n >= 1024 ? (n / 1024d).ToString("0.0") + " KiB" : n + " B";
    }

    public sealed class LoadingPreloader : IDisposable
    {
        public static ILoadingPlatform Platform =>
            WxLoadingPlatform.Instance;

        // The mapper is replaced only when a manifest is applied. Never enumerate it per frame.
        static WeakReference<FileListDataLoader> cleaned;
        public static void PrepareCache(ILoadingPlatform platform, FileListDataLoader map)
        {
            if (!Application.isPlaying || map == null || !(platform is IResumableLoadingPlatform storage) ||
                (cleaned != null && cleaned.TryGetTarget(out var previous) && previous == map)) return;
            try
            {
                var valid = map.GetAllValidContentMd5Set();
                if (valid.Count == 0) return;
                storage.PrunePartials(valid);
                cleaned = new WeakReference<FileListDataLoader>(map);
            }
            catch (Exception ex) { Debug.LogWarning("[Preload] Partial cleanup: " + ex.Message); }
        }

        public const string StorageMessage = "存储空间不足，请释放空间后重试";
        public bool StorageFull { get; private set; }
        IPreloadBatch batch;
        public DownloadBytes Progress { get; private set; }
        public bool Succeeded { get; private set; }

        public static LoadingPreloader FirstPackage(MiniGame_ResProxyMgr proxy, ILoadingPlatform platform)
        {
            var entries = proxy.CurrentMapper.GetEntriesForStage(ResListFile.TierFirstPackage,
                ResListFile.TierFirstPackage);
            return new LoadingPreloader(proxy, platform, entries);
        }

        public LoadingPreloader(MiniGame_ResProxyMgr proxy, ILoadingPlatform platform, List<Entry> entries)
        {
            if (!proxy || platform == null || entries == null) throw new ArgumentException("Missing preload inputs");
            PrepareCache(platform, proxy.CurrentMapper);
            Action full = () => StorageFull = true;
            batch = proxy.OpenPreload(entries, file =>
            {
                string url = proxy.BuildBundleUrl(file.contentMd5);
                return platform is IResumableLoadingPlatform storage
                    ? storage.OpenTransfer(url, file, full) : platform.OpenTransfer(url, file);
            });
            Progress = new DownloadBytes(batch.ReceivedBytes, batch.ExpectedBytes);
        }

        // Driven solely by the owner. No background coroutine can outlive Return/Retry.
        public bool Tick()
        {
            if (batch == null) return true;
            bool done = batch.Tick();
            Progress = new DownloadBytes(batch.ReceivedBytes, batch.ExpectedBytes);
            if (done)
            {
                Succeeded = batch.Succeeded;
                Dispose();
            }
            return done;
        }

        public void Dispose()
        {
            var active = batch;
            batch = null;
            active?.Dispose();
        }
    }
}
