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
            batch = proxy.OpenPreload(entries, file => platform.OpenTransfer(proxy.BuildBundleUrl(file.contentMd5), file));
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
