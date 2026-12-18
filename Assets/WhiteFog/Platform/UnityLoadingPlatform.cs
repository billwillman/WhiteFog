using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Networking;
using Entry = FileListDataLoader.FileEntry;

namespace NsLib.Preloading
{
    // Stream to disk (the virtual filesystem in a browser) using one bounded receive buffer.
    // Only verified files become visible to ResLib. Never overwrite packaged or updater-owned ABs.
    public sealed class UnityLoadingPlatform : ILoadingPlatform
    {
        public static readonly UnityLoadingPlatform Instance = new UnityLoadingPlatform();
        public void InitializeLoading(Action<string> ready) => ready(Application.platform.ToString());
        public IPreloadTransfer OpenTransfer(string url, Entry file) => new FileTransfer(url, file);

        static readonly Dictionary<string, string> verified = new Dictionary<string, string>(StringComparer.Ordinal);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() => verified.Clear();

        static string CacheRoot => Path.Combine(Application.platform == RuntimePlatform.WebGLPlayer
            ? Application.persistentDataPath : Application.temporaryCachePath, "reslib-preload");

        static void RemoveObsolete(string url, string key)
        {
            verified.Remove(url);
            if (string.IsNullOrEmpty(key) || key.Length < 32 || Path.GetFileName(key) != key ||
                !Guid.TryParseExact(key.Substring(0, 32), "N", out _)) return;
            string path = Path.Combine(CacheRoot, key);
            if (File.Exists(path)) File.Delete(path);
        }

        static string Resolve(string url)
        {
            if (!verified.TryGetValue(url, out string path)) return null;
            if (File.Exists(path)) return new Uri(path).AbsoluteUri;
            verified.Remove(url);
            return null;
        }

        // Published paths are content-addressed and are only exposed after successful verification.
        sealed class FileTransfer : IPreloadTransfer
        {
            readonly Entry file;
            readonly string url, path, temp;
            UnityWebRequest request;
            Receiver sink;
            FileStream existing;
            readonly string[] candidates;
            int next;
            MD5 verifier;
            byte[] scratch;
            public long Bytes { get; private set; }
            public bool Cached { get; private set; }
            public bool Succeeded { get; private set; }
            public bool Retryable { get; private set; } = true;

            public FileTransfer(string url, Entry file)
            {
                this.url = url;
                this.file = file;
                string key = file.contentMd5;
                if (string.IsNullOrEmpty(key) || key.Length < 32 || key.IndexOfAny(new[] {'/', '\\', ':', '?', '#', '%', '\0'}) >= 0 ||
                    (key.Length != 32 && key[32] != '.') || !Guid.TryParseExact(key.Substring(0, 32), "N", out _))
                    throw new IOException("Invalid manifest content key");
                WebAsseetBundleAsyncTask.ResolvePreloadedUrl = Resolve;
                MiniGame_ResProxyMgr.RemovePreloadedFile = RemoveObsolete;
                var root = CacheRoot;
                Directory.CreateDirectory(root);
                path = Path.Combine(root, key);
                temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
                string packaged = WWWFileLoadTask.GetStreamingAssetsPath(true, true);
                string name = file.IsRawFile ? key : file.runtimeName;
                if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name) name = key;
                candidates = new[] { path, Path.Combine(Utils.FilePathMgr.Instance.WritePath, name),
                    Path.Combine(packaged, name), Path.Combine(packaged, key),
                    Path.Combine(Application.streamingAssetsPath, "ab", key) };
            }

            bool Matches(byte[] digest) => string.Equals(BitConverter.ToString(digest).Replace("-", ""),
                file.contentMd5.Substring(0, 32), StringComparison.OrdinalIgnoreCase);

            public bool Tick()
            {
                if (request == null)
                {
                    while (next < candidates.Length)
                    {
                        string candidate = candidates[next];
                        if (existing == null)
                        {
                            if (!File.Exists(candidate)) { next++; continue; }
                            existing = File.OpenRead(candidate);
                            verifier = MD5.Create();
                            scratch = new byte[65536];
                        }
                        // Never trust just a file name or a PlayerPrefs hit, even for a packaged AB.
                        for (int i = 0; i < 4; ++i)
                        {
                            int count = existing.Read(scratch, 0, scratch.Length);
                            if (count == 0) break;
                            verifier.TransformBlock(scratch, 0, count, null, 0);
                            if (i == 3) return false;
                        }
                        verifier.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                        bool valid = (file.fileSize <= 0 || existing.Length == file.fileSize) && Matches(verifier.Hash);
                        existing.Dispose();
                        existing = null;
                        verifier.Dispose();
                        verifier = null;
                        scratch = null;
                        if (valid)
                        {
                            verified[url] = candidate;
                            Cached = Succeeded = true;
                            return true;
                        }
                        verified.Remove(url);
                        if (candidate == path) File.Delete(path);
                        ++next;
                    }
                    sink = new Receiver(temp);
                    request = new UnityWebRequest(url, "GET", sink, null);
                    request.SendWebRequest();
                }
                Bytes = Math.Max(sink.Count, (long)request.downloadedBytes);
                if (!request.isDone) return false;
                long code = request.responseCode;
                Retryable = code < 400 || code == 408 || code == 429 || code >= 500;
                if (request.result != UnityWebRequest.Result.Success || sink.Count == 0 ||
                    (file.fileSize > 0 && sink.Count != file.fileSize) || !Matches(sink.Finish())) return true;
                Bytes = sink.Count;
                File.Move(temp, path);
                verified[url] = path;
                Succeeded = true;
                return true;
            }

            public void Dispose()
            {
                try
                {
                    if (request != null && !request.isDone) request.Abort();
                }
                finally
                {
                    request?.Dispose();
                    request = null;
                    sink?.Close();
                    existing?.Dispose();
                    verifier?.Dispose();
                    if (temp != null && File.Exists(temp)) File.Delete(temp);
                }
            }
        }

        sealed class Receiver : DownloadHandlerScript
        {
            readonly MD5 hash = MD5.Create();
            readonly FileStream output;
            public long Count { get; private set; }
            public Receiver(string temp) : base(new byte[65536])
            {
                output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            protected override bool ReceiveData(byte[] data, int length)
            {
                if (data == null || length < 0 || length > data.Length) return false;
                try
                {
                    output.Write(data, 0, length);
                    hash.TransformBlock(data, 0, length, null, 0);
                    Count += length;
                    return true;
                }
                catch (IOException) { return false; }
                catch (ObjectDisposedException) { return false; }
            }
            public byte[] Finish()
            {
                output?.Dispose();
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return hash.Hash;
            }
            public void Close()
            {
                output?.Dispose();
                hash.Dispose();
            }
        }
    }
}
