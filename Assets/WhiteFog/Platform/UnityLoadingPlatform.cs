using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Networking;
using Entry = FileListDataLoader.FileEntry;

namespace NsLib.Preloading
{
    public sealed class UnityLoadingPlatform : IResumableLoadingPlatform
    {
        public static readonly IResumableLoadingPlatform Instance = new UnityLoadingPlatform();
        public void InitializeLoading(Action<string> ready) => ready(Application.platform.ToString());
        public IPreloadTransfer OpenTransfer(string url, Entry file) => OpenTransfer(url, file, null);
        public IPreloadTransfer OpenTransfer(string url, Entry file, Action storageFull) =>
            new FileTransfer(url, file, storageFull);

        static readonly Dictionary<string, string> verified = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { verified.Clear(); active.Clear(); }

#if UNITY_EDITOR
        internal static string CacheOverride { get; set; }
#endif
        static string CacheRoot =>
#if UNITY_EDITOR
            CacheOverride ??
#endif
            Path.Combine(Application.platform == RuntimePlatform.WebGLPlayer
            ? Application.persistentDataPath : Application.temporaryCachePath, "reslib-preload");

        static bool ValidKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length < 32 ||
                !Guid.TryParseExact(key.Substring(0, 32), "N", out _)) return false;
            if (key.Length == 32) return true;
            if (key.Length < 34 || key[32] != '.') return false;
            for (int i = 33; i < key.Length; i++)
                if (!char.IsLetterOrDigit(key[i])) return false;
            return true;
        }

        public void PrunePartials(HashSet<string> validKeys)
        {
            string root = CacheRoot;
            if (!Directory.Exists(root)) return;
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var part in new DirectoryInfo(root).EnumerateFiles("*.part"))
            {
                string key = Path.GetFileNameWithoutExtension(part.Name);
                if (active.Contains(key)) continue;
                try
                {
                    // Also discard orphaned <key>.<random-id>.part files from pre-resume builds.
                    if (key.Length >= 32 && Guid.TryParseExact(key.Substring(0, 32), "N", out _) &&
                        (!validKeys.Contains(key) || part.Length == 0 || part.LastWriteTimeUtc < cutoff))
                        part.Delete();
                }
                catch (IOException) { /* In use by another instance. */ }
            }
        }

        static void RemoveObsolete(string url, string key)
        {
            verified.Remove(url);
            if (!ValidKey(key) || !Directory.Exists(CacheRoot)) return;
            string path = Path.Combine(CacheRoot, key);
            File.Delete(path);
            if (!active.Contains(key)) File.Delete(path + ".part");
        }

        static string Resolve(string url)
        {
            if (!verified.TryGetValue(url, out string path)) return null;
            if (File.Exists(path)) return new Uri(path).AbsoluteUri;
            verified.Remove(url);
            return null;
        }

        // Only the content key, never a logical name or a URL, identifies a reusable prefix.
        sealed class FileTransfer : IPreloadTransfer
        {
            readonly Entry file;
            readonly string url, path, part;
            readonly string[] candidates;
            readonly Action storageFull;
            readonly byte[] scratch = new byte[65536];
            UnityWebRequest request;
            Receiver sink;
            FileStream existing;
            MD5 verifier;
            int next;
            bool disposed, fallback;
            long offset;
            public long Bytes { get; private set; }
            public bool Cached { get; private set; }
            public bool Succeeded { get; private set; }
            public bool Retryable { get; private set; } = true;

            public FileTransfer(string url, Entry file, Action storageFull)
            {
                this.url = url;
                this.file = file;
                this.storageFull = storageFull;
                string key = file.contentMd5;
                if (!ValidKey(key)) throw new IOException("Invalid manifest content key");
                WebAsseetBundleAsyncTask.ResolvePreloadedUrl = Resolve;
                MiniGame_ResProxyMgr.RemovePreloadedFile = RemoveObsolete;
                path = Path.Combine(CacheRoot, key);
                part = path + ".part";
                string packaged = WWWFileLoadTask.GetStreamingAssetsPath(true, true);
                string name = file.IsRawFile ? key : file.runtimeName;
                if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name) name = key;
                candidates = new[] { path, Path.Combine(Utils.FilePathMgr.Instance.WritePath, name),
                    Path.Combine(packaged, name), Path.Combine(packaged, key),
                    Path.Combine(Application.streamingAssetsPath, "ab", key), part };
                if (!active.Add(key)) throw new IOException("Another transfer owns this partial file");
            }

            bool Matches()
            {
                verifier.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return string.Equals(BitConverter.ToString(verifier.Hash).Replace("-", ""),
                    file.contentMd5.Substring(0, 32), StringComparison.OrdinalIgnoreCase);
            }

            // Hash the existing prefix once, in bounded steps. Never expose it to the AB loader.
            bool ReadLocal()
            {
                while (next < candidates.Length)
                {
                    string candidate = candidates[next];
                    bool partial = candidate == part;
                    if (existing == null)
                    {
                        if (!File.Exists(candidate)) { ++next; continue; }
                        existing = File.OpenRead(candidate);
                        long size = existing.Length;
                        if (size == 0 || (partial && file.fileSize <= 0) ||
                            (file.fileSize > 0 && (partial ? size > file.fileSize : size != file.fileSize)))
                        {
                            Reject(candidate);
                            continue;
                        }
                        verifier = MD5.Create();
                    }
                    for (int i = 0; i < 8; ++i)
                    {
                        int count = existing.Read(scratch, 0, scratch.Length);
                        if (count == 0) break;
                        verifier.TransformBlock(scratch, 0, count, null, 0);
                        if (i == 7) return false;
                    }
                    long length = existing.Length;
                    existing.Dispose();
                    existing = null;
                    if (partial && length < file.fileSize)
                    {
                        offset = Bytes = length;
                        ++next;
                        break;
                    }
                    if (!Matches()) { Reject(candidate); continue; }
                    if (partial) File.Move(part, path);
                    else if (File.Exists(part)) File.Delete(part);
                    verified[url] = partial ? path : candidate;
                    Cached = Succeeded = true;
                    return true;
                }
                return true;
            }

            void Reject(string candidate)
            {
                existing?.Dispose();
                existing = null;
                verifier?.Dispose();
                verifier = null;
                verified.Remove(url);
                if (candidate == path || candidate == part) File.Delete(candidate);
                ++next;
            }

            bool FullDisk()
            {
                Retryable = false;
                storageFull?.Invoke();
                return true;
            }

            public bool Tick()
            {
                if (disposed || Succeeded) return true;
                try { return Advance(); }
                catch (IOException e) when (DiskFull(e)) { return FullDisk(); }
            }

            static bool DiskFull(IOException e)
            {
                int code = e.HResult & 0xffff;
                return code == 112 || code == 39 || code == 28 ||
                    e.Message.IndexOf("no space", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            bool Advance()
            {
                if (request == null)
                {
                    if (!ReadLocal()) return false;
                    if (Succeeded) return true;
                    Directory.CreateDirectory(CacheRoot);
                    if (file.fileSize > 0 && Application.platform != RuntimePlatform.WebGLPlayer)
                    {
                        // Sandboxed runtimes may not expose a drive or quota. Writes remain guarded.
                        try
                        {
                            var drive = new DriveInfo(Path.GetPathRoot(path));
                            if (drive.IsReady && drive.AvailableFreeSpace < file.fileSize - offset) return FullDisk();
                        }
                        catch (Exception e) when (e is IOException || e is ArgumentException ||
                            e is UnauthorizedAccessException || e is NotSupportedException) { }
                    }
                    verifier ??= MD5.Create();
                    sink = new Receiver(this, scratch);
                    request = new UnityWebRequest(url, "GET", sink, null);
                    if (offset > 0) request.SetRequestHeader("Range", "bytes=" + offset + "-");
                    request.SendWebRequest();
                }
                if (!request.isDone) return false;
                long code = request.responseCode;
                sink.Close();
                if (sink.Error != null)
                {
                    if (DiskFull(sink.Error)) return FullDisk();
                    throw sink.Error;
                }
                bool invalidRange = code == 416 || code == 400 || code == 405 || code == 501 ||
                    (code == 206 && !sink.Accepted);
                if (offset > 0 && invalidRange && !fallback) return RestartFull();
                Retryable = code < 400 || code == 408 || code == 429 || code >= 500;
                if (request.result != UnityWebRequest.Result.Success || !sink.Accepted || Bytes == 0 ||
                    (file.fileSize > 0 && Bytes != file.fileSize)) return true;
                if (!Matches())
                {
                    if (offset > 0 && !fallback) return RestartFull();
                    File.Delete(part);
                    return true;
                }
                File.Move(part, path);
                verified[url] = path;
                Succeeded = true;
                return true;
            }

            bool RestartFull()
            {
                request.Dispose();
                request = null;
                sink = null;
                verifier.Dispose();
                verifier = null;
                File.Delete(part);
                offset = Bytes = 0;
                fallback = true;
                return false;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try
                {
                    if (request != null && !request.isDone) request.Abort();
                }
                finally
                {
                    try
                    {
                        request?.Dispose();
                        sink?.Close();
                        existing?.Dispose();
                        verifier?.Dispose();
                    }
                    finally { active.Remove(file.contentMd5); }
                }
            }

            sealed class Receiver : DownloadHandlerScript
            {
                readonly FileTransfer owner;
                FileStream output;
                public bool Accepted { get; private set; }
                public IOException Error { get; private set; }
                public Receiver(FileTransfer owner, byte[] buffer) : base(buffer) => this.owner = owner;

                bool Accept()
                {
                    long code = owner.request.responseCode;
                    long length = owner.file.fileSize;
                    if (code == 206 && owner.offset > 0)
                    {
                        string range = owner.request.GetResponseHeader("Content-Range");
                        string expected = $"bytes {owner.offset}-{length - 1}/{length}";
                        if (!string.Equals(range?.Trim(), expected, StringComparison.OrdinalIgnoreCase)) return false;
                        output = new FileStream(owner.part, FileMode.Append, FileAccess.Write, FileShare.Read);
                        if (output.Length != owner.offset) throw new IOException("Partial length changed");
                    }
                    else if (code == 200)
                    {
                        // A server ignoring Range already sent the entire body. Do not issue another GET.
                        if (owner.offset > 0)
                        {
                            owner.verifier.Initialize();
                            owner.offset = owner.Bytes = 0;
                        }
                        output = new FileStream(owner.part, FileMode.Create, FileAccess.Write, FileShare.Read);
                    }
                    else return false;
                    return Accepted = true;
                }

                protected override bool ReceiveData(byte[] data, int length)
                {
                    if (owner.disposed || data == null || length < 0 || length > data.Length) return false;
                    if (length == 0) return true;
                    try
                    {
                        if (!Accepted && !Accept()) return false;
                        if (owner.file.fileSize > 0 && length > owner.file.fileSize - owner.Bytes) return false;
                        output.Write(data, 0, length);
                        owner.verifier.TransformBlock(data, 0, length, null, 0);
                        owner.Bytes += length;
                        return true;
                    }
                    catch (IOException e) { Error = e; return false; }
                    catch (UnauthorizedAccessException e) { Error = new IOException(e.Message, e); return false; }
                }

                public void Close()
                {
                    try { output?.Dispose(); }
                    catch (IOException e) { Error = e; }
                    output = null;
                }
            }
        }
    }
}
