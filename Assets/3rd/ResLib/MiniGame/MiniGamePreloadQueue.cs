using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using Entry = FileListDataLoader.FileEntry;

// The platform owns the transport and staging file. Dispose must abort an unfinished transfer.
public interface IPreloadTransfer : IDisposable
{
    bool Tick(); // true when terminal
    bool Succeeded { get; }
    bool Cached { get; }
    bool Retryable { get; }
    long Bytes { get; }
}

public interface IPreloadBatch : IDisposable
{
    bool Tick();
    bool Succeeded { get; }
    long ReceivedBytes { get; }
    long ExpectedBytes { get; } // -1 when a file has no declared length
}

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

    internal Batch Begin(List<Entry> entries, bool coroutine,
        Func<Entry, IPreloadTransfer> open = null)
    {
        var batch = new Batch(this, entries, coroutine, open);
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
        internal bool Cached;
        internal Func<Entry, IPreloadTransfer> Open;
        internal IPreloadTransfer Transfer;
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
            var transfer = item.Transfer;
            item.Transfer = null;
            try { (work as IDisposable)?.Dispose(); }
            finally { transfer?.Dispose(); }
        }
    }

    void Step(Download item, double now)
    {
        if (item.Done || now < item.RetryAt) return;
        if (Application.isPlaying && item.LastStep == Time.frameCount) return;
        if (item.Work == null && item.Transfer == null)
        {
            if (active >= limit || (item.Large && activeLarge >= largeLimit)) return;
            active++;
            if (item.Large) activeLarge++;
        }

        item.LastStep = Time.frameCount;
        bool retryable = true;
        try
        {
            if (item.Open != null)
            {
                if (item.Transfer == null)
                {
                    item.LastProgress = now;
                    item.Bytes = 0;
                    item.Transfer = item.Open(item.Entry) ?? throw new InvalidOperationException("No transfer");
                }
                var transfer = item.Transfer;
                bool finished = transfer.Tick();
                if (transfer.Bytes != item.Bytes) item.LastProgress = now;
                item.Bytes = Math.Max(0, transfer.Bytes);
                item.Cached = transfer.Cached;
                if (!finished)
                {
                    if (now - item.LastProgress < idleTimeoutSec) return;
                    throw new TimeoutException("No download progress");
                }
                item.Ok = transfer.Succeeded;
                retryable = transfer.Retryable;
            }
            else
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
        }
        catch (Exception e)
        {
            item.Ok = false;
            if (e is System.IO.IOException) retryable = false;
            Debug.LogWarning($"[Preload] {item.Entry.contentMd5}: {e.Message}");
        }

        try { ReleaseSlot(item); }
        catch (Exception e) { Debug.LogException(e); }
        if (item.Ok || !retryable || ++item.Failures > retries) item.Done = true;
        else
        {
            item.Bytes = 0;
            item.RetryAt = now + 0.25 * (1 << Math.Min(4, item.Failures - 1));
        }
    }

    internal sealed class Batch : IPreloadBatch
    {
        readonly MiniGamePreloadQueue owner;
        readonly List<Download> items = new List<Download>();
        readonly bool coroutine, failFast;
        int frame;
        bool disposed;
        internal long Total { get; }
        internal long Loaded { get; private set; }
        internal bool Success { get; private set; }

        public long ExpectedBytes { get; private set; }
        public long ReceivedBytes { get; private set; }
        public bool Succeeded => Success;
        public bool Tick() => Step();
        internal Action<Batch> OnClosed;

        internal Batch(MiniGamePreloadQueue owner, List<Entry> entries, bool coroutine,
            Func<Entry, IPreloadTransfer> open)
        {
            this.owner = owner;
            this.coroutine = coroutine;
            failFast = open != null;
            frame = Time.frameCount;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                string key = entry.contentMd5;
                if (string.IsNullOrEmpty(key) || !seen.Add(key)) continue;
                if (!owner.shared.TryGetValue(key, out var item))
                {
                    item = new Download { Entry = entry, Open = open, Large = entry.fileSize >= owner.largeBytes };
                    owner.shared.Add(key, item);
                }
                ++item.Users;
                items.Add(item);
                Total += Math.Max(1L, item.Entry.fileSize);
                Include(item);
            }
        }

        void Include(Download item)
        {
            if (item.Cached && item.Ok) return;
            long size = item.Entry.fileSize;
            if (size <= 0) ExpectedBytes = -1;
            else if (ExpectedBytes >= 0) ExpectedBytes += size;
            ReceivedBytes += size > 0 ? (item.Ok && item.Done ? size : Math.Min(size, item.Bytes)) : item.Bytes;
        }

        internal bool IsStopped(int currentFrame) => coroutine && currentFrame - frame > 1;

        internal bool Step()
        {
            if (disposed) return true;
            frame = Time.frameCount;
            double now = Time.realtimeSinceStartupAsDouble;
            Loaded = ReceivedBytes = ExpectedBytes = 0;
            bool done = true, ok = true;
            foreach (var item in items)
            {
                owner.Step(item, now);
                Include(item);
                if (failFast && item.Done && !item.Ok) return true;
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
                owner.shared.Remove(item.Entry.contentMd5);
                if (item.Work != null || item.Transfer != null)
                {
                    try { owner.ReleaseSlot(item); }
                    catch (Exception ex) { Debug.LogException(ex); }
                }
            }
            try { OnClosed?.Invoke(this); }
            catch (Exception ex) { Debug.LogWarning("[Preload] Cache index: " + ex.Message); }
            finally { OnClosed = null; items.Clear(); }
        }
    }
}
