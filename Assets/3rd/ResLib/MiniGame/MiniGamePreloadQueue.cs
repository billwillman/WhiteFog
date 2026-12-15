using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using Entry = FileListDataLoader.FileEntry;

// One queue per proxy. Only the caller's coroutine owns the batch. No detached worker coroutines.
internal sealed class MiniGamePreloadQueue
{
    readonly Dictionary<string, Download> shared = new Dictionary<string, Download>(StringComparer.OrdinalIgnoreCase);
    readonly List<Batch> batches = new List<Batch>();
    readonly Func<Entry, Action<bool>, IEnumerator> start;
    readonly int limit, largeLimit, retries, idleTimeoutSec;
    readonly long largeBytes;
    int active, activeLarge;

    internal MiniGamePreloadQueue(Func<Entry, Action<bool>, IEnumerator> start, int limit, int largeLimit,
        long largeBytes, int retries, int idleTimeoutSec)
    {
        this.start = start;
        this.limit = Math.Max(1, limit);
        this.largeLimit = Math.Max(1, largeLimit);
        this.largeBytes = largeBytes;
        this.retries = Math.Max(0, retries);
        this.idleTimeoutSec = Math.Max(1, idleTimeoutSec);
    }

    internal Batch Begin(List<Entry> entries, bool coroutine)
    {
        var batch = new Batch(this, entries, coroutine);
        batches.Add(batch);
        return batch;
    }

    // Unity can stop an external coroutine without disposing its iterator.
    internal void ReleaseStopped(int frame)
    {
        for (int i = batches.Count - 1; i >= 0; --i)
            if (batches[i].IsStopped(frame)) batches[i].Dispose();
    }

    internal void CancelAll()
    {
        while (batches.Count > 0) batches[batches.Count - 1].Dispose();
    }

    sealed class Download
    {
        internal Entry Entry;
        internal int Users, Failures, LastStep = -1;
        internal bool Large, Done, Ok;
        internal double RetryAt, LastProgress;
        internal ulong LastReceived;
        internal IEnumerator Work;
        internal UnityWebRequestAsyncOperation Pending;
        internal long Bytes;
        internal void Complete(bool success) => Ok = success;
    }

    void ReleaseSlot(Download item)
    {
        try
        {
            if (item.Pending != null && !item.Pending.isDone) item.Pending.webRequest.Abort();
        }
        finally
        {
            item.Pending = null;
            var work = item.Work;
            item.Work = null;
            active--;
            if (item.Large) activeLarge--;
            (work as IDisposable)?.Dispose();
        }
    }

    void Step(Download item, double now)
    {
        if (item.Done || now < item.RetryAt) return;
        if (Application.isPlaying && item.LastStep == Time.frameCount) return;
        if (item.Work == null)
        {
            if (active >= limit || (item.Large && activeLarge >= largeLimit)) return;
            active++;
            if (item.Large) activeLarge++;
        }

        item.LastStep = Time.frameCount;
        bool retryable = true;
        try
        {
            if (item.Pending != null && !item.Pending.isDone)
            {
                ulong bytes = item.Pending.webRequest.downloadedBytes;
                if (bytes != item.LastReceived)
                {
                    item.LastReceived = bytes;
                    item.LastProgress = now;
                    item.Bytes = Math.Max(item.Bytes, Math.Min((long)bytes, item.Entry.fileSize - 1));
                }
                if (now - item.LastProgress < idleTimeoutSec) return;
                throw new TimeoutException("No download progress");
            }
            if (item.Pending != null)
            {
                long status = item.Pending.webRequest.responseCode;
                retryable = status < 400 || status >= 500 || status == 408 || status == 429;
                item.Pending = null;
            }
            item.Work ??= start(item.Entry, item.Complete);
            if (item.Work.MoveNext())
            {
                // PreloadEntry yields one request or a frame while a local cache read is pending.
                item.Pending = item.Work.Current as UnityWebRequestAsyncOperation;
                item.LastProgress = now;
                item.LastReceived = 0;
                return;
            }
        }
        catch (Exception e)
        {
            item.Ok = false;
            if (e is System.IO.IOException) retryable = false;
            Debug.LogWarning($"[Preload] {item.Entry.contentMd5}: {e.Message}");
        }

        ReleaseSlot(item);
        if (item.Ok || !retryable || ++item.Failures > retries) item.Done = true;
        else item.RetryAt = now + 0.25 * (1 << Math.Min(4, item.Failures - 1));
    }

    internal sealed class Batch : IDisposable
    {
        readonly MiniGamePreloadQueue owner;
        readonly List<Download> items = new List<Download>();
        readonly bool coroutine;
        int frame;
        bool disposed;
        internal long Total { get; }
        internal long Loaded { get; private set; }
        internal bool Success { get; private set; }

        internal Batch(MiniGamePreloadQueue owner, List<Entry> entries, bool coroutine)
        {
            this.owner = owner;
            this.coroutine = coroutine;
            frame = Time.frameCount;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                string key = entry.contentMd5;
                if (string.IsNullOrEmpty(key) || !seen.Add(key)) continue;
                if (!owner.shared.TryGetValue(key, out var item))
                {
                    item = new Download { Entry = entry, Large = entry.fileSize >= owner.largeBytes };
                    owner.shared.Add(key, item);
                }
                ++item.Users;
                items.Add(item);
                Total += Math.Max(1L, item.Entry.fileSize);
            }
        }

        internal bool IsStopped(int currentFrame) => coroutine && currentFrame - frame > 1;

        internal bool Step()
        {
            if (disposed) return true;
            frame = Time.frameCount;
            double now = Time.realtimeSinceStartupAsDouble;
            Loaded = 0;
            bool done = true, ok = true;
            foreach (var item in items)
            {
                owner.Step(item, now);
                done &= item.Done;
                ok &= item.Done && item.Ok;
                Loaded += item.Ok && item.Done ? Math.Max(1L, item.Entry.fileSize) : item.Bytes;
            }
            Success = ok;
            return done;
        }

        internal void AddCompletedTo(HashSet<string> known)
        {
            foreach (var item in items)
                if (item.Done && item.Ok) known.Add(item.Entry.contentMd5);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.batches.Remove(this);
            foreach (var item in items)
            {
                if (--item.Users != 0) continue;
                if (item.Work != null) owner.ReleaseSlot(item);
                owner.shared.Remove(item.Entry.contentMd5);
            }
        }
    }
}
