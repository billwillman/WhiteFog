#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
    #define _USE_WX
#endif

using System;
using System.Collections;
using System.Collections.Generic;
using AutoUpdate;
using UnityEngine;
using UnityEngine.Networking;
using AssetLoader = NsLib.ResMgr.AssetLoader;
#if UNITY_WEIXINMINIGAME
using WeChatWASM;
#endif

// 文件代理管理（小游戏 / WebGL 三段式资源映射、预下载、过期淘汰与资源修复，全程使用 UnityWebRequest / WXAssetBundle，绝不使用 HttpWebRequest）
public class MiniGame_ResProxyMgr: SingetonMono<MiniGame_ResProxyMgr> 
{
    public string CDNRoot = string.Empty;
    public string AppResVersion = string.Empty;
    [Tooltip("编辑模式下使用CDN的Mapper")]
    public bool UseCDNMapper = false;
    public string ResVersion {
        get;
        set;
    }

    public FileListDataLoader CurrentMapper {
        get;
        private set;
    }

    [SerializeField, Range(1, 10)] int maxConcurrentPreloads = 6;
    [SerializeField, Range(1, 10)] int maxConcurrentLargePreloads = 2;
    [SerializeField, Min(1)] int largePreloadKiB = 1024;
    [SerializeField, Range(0, 3)] int preloadRetries = 3;
    [SerializeField, Min(1)] int preloadIdleTimeoutSec = 30;

    // Optional adapter for the launcher's URL cache. A miss always uses the normal download.
    public static Func<string, string, long, byte[], IEnumerator> RestorePreloadedAudio { private get; set; }

    public static Action<string, string> RemovePreloadedFile { private get; set; }
    MiniGamePreloadQueue preloadQueue;
    MiniGamePreloadQueue Preloads => preloadQueue ??= new MiniGamePreloadQueue(PreloadEntry,
        Mathf.Clamp(maxConcurrentPreloads, 1, 10), Mathf.Clamp(maxConcurrentLargePreloads, 1, 10),
        Math.Max(1, largePreloadKiB) * 1024L, Mathf.Clamp(preloadRetries, 0, 3), preloadIdleTimeoutSec);

    public float StageDownloadProcess { get; private set; }
    public float VerifyProcess { get; private set; }
    public float CleanProcess { get; private set; }

    const string PrefKeyActivatedGroups = "MiniGame_ResProxy.ActivatedGroups";
    const string PrefKeyKnownCachedMd5s = "MiniGame_ResProxy.KnownCachedMd5s";

    readonly Stack<IEnumerator> m_BridgeStack = new Stack<IEnumerator>();
    int m_LastBridgeStepFrame = -1;

    public static MiniGame_ResProxyMgr EnsureHost()
    {
        if (Instance != null)
            return Instance;
        var go = new GameObject("[MiniGame_ResProxyMgr]");
        if (Application.isPlaying)
            DontDestroyOnLoad(go);
        return go.AddComponent<MiniGame_ResProxyMgr>();
    }

    protected virtual void OnDisable()
    {
        CancelManifestRequests();
        if (!gameObject.activeInHierarchy) preloadQueue?.CancelAll();
    }

    void Update()
    {
        preloadQueue?.ReleaseStopped(Time.frameCount);
        if (m_BridgeStack.Count > 0 && Application.isPlaying)
            StepBridgeInternal(true);
    }

    internal bool IsBridgeRunning
    {
        get { return m_BridgeStack.Count > 0; }
    }

    internal void CancelBridge()
    {
        while (m_BridgeStack.Count > 0)
            (m_BridgeStack.Pop() as IDisposable)?.Dispose();
    }

    internal void StepBridgeFromAutoUpdate()
    {
        StepBridgeInternal(Application.isPlaying);
    }

    void StepBridgeInternal(bool guardSamePlayFrame)
    {
        if (m_BridgeStack.Count == 0)
            return;
        if (guardSamePlayFrame)
        {
            int frame = Time.frameCount;
            if (m_LastBridgeStepFrame == frame)
                return;
            m_LastBridgeStepFrame = frame;
        }

        var top = m_BridgeStack.Peek();
        if (top.Current is AsyncOperation pendingOp && !pendingOp.isDone)
            return;

        if (!top.MoveNext())
        {
            m_BridgeStack.Pop();
            return;
        }

        if (top.Current is IEnumerator nested)
            m_BridgeStack.Push(nested);
    }

    static string AppendTimestamp(string url)
    {
        string timeStr = DateTime.UtcNow.Ticks.ToString();
        return url.IndexOf('?') > 0
            ? StringHelper.Concat(url, StringHelper.Format("&t={0}", timeStr))
            : StringHelper.Concat(url, StringHelper.Format("?t={0}", timeStr));
    }

    // The manifest is small and must be refreshed independently of the immutable payload cache.
    // Own the actual request even when Unity stops the hosting coroutine without disposing it.
    readonly HashSet<UnityWebRequest> manifestRequests = new HashSet<UnityWebRequest>();

    void CancelManifestRequests()
    {
        foreach (var request in manifestRequests)
        {
            if (!request.isDone) request.Abort();
            request.Dispose();
        }
        manifestRequests.Clear();
    }

    IEnumerator DoRequestFile(string url, Action<WebGame_HttpRequest, bool> onFinish, Action<WebGame_HttpRequest> onAbort)
    {
        var req = new WebGame_HttpRequest(url, false) { OnAbort = onAbort, OnResult = onFinish };
        var work = req.Get();
        if (!work.MoveNext()) yield break;
        var pending = (UnityWebRequestAsyncOperation)work.Current;
        var request = pending.webRequest;
        manifestRequests.Add(request);
        yield return pending;
        if (!manifestRequests.Remove(request)) yield break;
        using (request) work.MoveNext();
    }

    protected Coroutine RequestFile(string url, Action<WebGame_HttpRequest, bool> onFinish, Action<WebGame_HttpRequest> onAbort) {
        if (string.IsNullOrEmpty(url))
            return null;
        return StartCoroutine(DoRequestFile(url, onFinish, onAbort));
    }

    protected string GenerateCDN_AppResVersion_Url(string fileName, bool isAddTimer = false) {
        string trimmedRoot = string.IsNullOrEmpty(CDNRoot) ? string.Empty : CDNRoot.TrimEnd('/');
        string verFolder = !string.IsNullOrEmpty(ResVersion) ? ResVersion : AppResVersion;
        string ret = string.IsNullOrEmpty(verFolder)
            ? string.Format("{0}/{1}", trimmedRoot, fileName)
            : string.Format("{0}/{1}/{2}", trimmedRoot, verFolder, fileName);
        if (isAddTimer)
            ret = AppendTimestamp(ret);
        return ret;
    }

    protected void Dispose() {
        CancelManifestRequests();
        CancelBridge();
        preloadQueue?.CancelAll();
        preloadQueue = null;
        ResVersion = string.Empty;
        CurrentMapper = null;
        if (Application.isPlaying)
            StopAllCoroutines(); // 禁用所有Coroutines
        AssetLoader.UseCDNMapper = false;
        WebAsseetBundleAsyncTask.CDN_RootDir = string.Empty;
        WebAsseetBundleAsyncTask.Mapper = null;
#if _USE_WX
        WXAssetBundleAsyncTask.CDN_RootDir = string.Empty;
        WXAssetBundleAsyncTask.Mapper = null;
#endif
    }

    public string ResolveBundleRootUrl()
    {
        string trimmedRoot = string.IsNullOrEmpty(CDNRoot) ? string.Empty : CDNRoot.TrimEnd('/');
        return string.IsNullOrEmpty(trimmedRoot) ? "ab" : string.Format("{0}/ab", trimmedRoot);
    }

    public string ResolveFileListUrl(string fileListFileName)
    {
        string baseUrl = ResolveBundleRootUrl();
        return string.Format("{0}/{1}", baseUrl.TrimEnd('/'), fileListFileName);
    }

    void ApplyCurrentMapperToTasks(FileListDataLoader mapper)
    {
        CurrentMapper = mapper;
        AssetLoader.UseCDNMapper = true;
        string bundleBaseUrl = ResolveBundleRootUrl();
#if _USE_WX
        WXAssetBundleAsyncTask.CDN_RootDir = bundleBaseUrl;
        WXAssetBundleAsyncTask.Mapper = CurrentMapper;
#else
        WebAsseetBundleAsyncTask.CDN_RootDir = bundleBaseUrl;
        WebAsseetBundleAsyncTask.Mapper = CurrentMapper;
#endif
    }

    public void ApplyMapper(FileListDataLoader mapper, bool enableCdnMapper = false)
    {
        CurrentMapper = mapper;
        if (enableCdnMapper)
        {
            UseCDNMapper = true;
            ApplyCurrentMapperToTasks(mapper);
        }
    }

    public bool TryResolveDirectAudio(string logicalFileName, out string remoteOrStreamingUrl,
        out string localCachedPath, out string contentMd5WithExt)
    {
        remoteOrStreamingUrl = localCachedPath = contentMd5WithExt = string.Empty;
        if (CurrentMapper == null || !CurrentMapper.TryGetRawEntry(logicalFileName, out var entry) ||
            string.IsNullOrEmpty(entry.contentMd5))
            return false;

        contentMd5WithExt = entry.contentMd5;
        remoteOrStreamingUrl = GetRawAudioUrl(contentMd5WithExt);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        string path = RawAudioDirectory + "/" + contentMd5WithExt;
        if (WxPathExists(path))
            localCachedPath = path;
#else
        var local = WebAsseetBundleAsyncTask.ResolvePreloadedUrl?.Invoke(remoteOrStreamingUrl);
        if (!string.IsNullOrEmpty(local)) localCachedPath = new Uri(local).LocalPath;
#endif
        return true;
    }

    private string GetRawAudioUrl(string contentName)
    {
        return UseCDNMapper && !string.IsNullOrEmpty(CDNRoot)
            ? BuildBundleUrl(contentName) : BuildLocalStreamingAudioUrl(contentName);
    }

    private static string BuildLocalStreamingAudioUrl(string contentName)
    {
        string root = Application.streamingAssetsPath.Replace('\\', '/').TrimEnd('/');
        string abPath = root + "/ab/" + contentName;
        if (root.Contains("://"))
            return abPath;
        string platformPath = WWWFileLoadTask.GetStreamingAssetsPath(true).Replace('\\', '/').TrimEnd('/') + "/" + contentName;
        if (System.IO.File.Exists(platformPath))
            return platformPath;
        if (System.IO.File.Exists(abPath))
            return abPath;
        string flatPath = root + "/" + contentName;
        return System.IO.File.Exists(flatPath) ? flatPath : abPath;
    }

#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
    private static string RawAudioDirectory => WX.env.USER_DATA_PATH.TrimEnd('/') + "/raw_audio";

    private static bool WxPathExists(string path)
    {
        return string.Equals(WX.GetFileSystemManager().AccessSync(path), "access:ok", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWxEntryCached(FileListDataLoader.FileEntry entry)
    {
        return entry.IsRawFile ? WxPathExists(RawAudioDirectory + "/" + entry.contentMd5)
            : !string.IsNullOrEmpty(WX.GetCachePath(BuildBundleUrl(entry.contentMd5)));
    }

    private static void ClearWxRawAudioDirectory()
    {
        string dir = RawAudioDirectory;
        if (WxPathExists(dir))
            WX.GetFileSystemManager().RmdirSync(dir, true);
    }

    private void RemoveObsoleteWxFile(string oldMd5)
    {
        string cachePath = WX.GetCachePath(BuildBundleUrl(oldMd5));
        if (!string.IsNullOrEmpty(cachePath))
            WX.RemoveFile(cachePath);
        if (!FileListDataLoader.IsRawContentFileName(oldMd5))
            return;
        string rawPath = RawAudioDirectory + "/" + oldMd5;
        if (WxPathExists(rawPath))
            WX.GetFileSystemManager().UnlinkSync(rawPath);
    }
#endif

    // The cache is optional. An unsupported SDK operation must never block the CDN fallback.
    sealed class CachedAudioRead : IDisposable
    {
        IEnumerator operation;
        public bool Step(string url, string path, long size)
        {
            try
            {
                operation ??= RestorePreloadedAudio(url, path, size, null);
                return operation != null && operation.MoveNext();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Preload] Audio cache unavailable, using original URL: {e.Message}");
                return false;
            }
        }
        public void Dispose() => (operation as IDisposable)?.Dispose();
    }

    private IEnumerator PreloadEntry(FileListDataLoader.FileEntry entry, Action<bool> complete)
    {
        if (entry.IsRawFile)
        {
            string uri = GetRawAudioUrl(entry.contentMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
            string rawDir = RawAudioDirectory;
            string rawPath = rawDir + "/" + entry.contentMd5;
            if (WxPathExists(rawPath))
            {
                complete(true);
                yield break;
            }

            bool useCache = RestorePreloadedAudio != null && UseCDNMapper && entry.fileSize > 0 &&
                entry.contentMd5.Length > 33 && entry.contentMd5[32] == '.';
            if (useCache)
            {
                using (var restore = new CachedAudioRead())
                {
                    while (restore.Step(uri, rawPath, entry.fileSize)) yield return null;
                }
                if (WxPathExists(rawPath))
                {
                    complete(true);
                    yield break;
                }
            }
#endif
            if (!uri.Contains("://"))
                uri = new Uri(System.IO.Path.GetFullPath(uri)).AbsoluteUri;
            using (var request = UnityWebRequest.Get(uri))
            {
                yield return request.SendWebRequest();
                bool ok = request.result == UnityWebRequest.Result.Success;
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
                byte[] data = ok ? request.downloadHandler.data : null;
                ok = data != null && data.Length > 0 && (entry.fileSize <= 0 || data.LongLength == entry.fileSize);
                if (ok && useCache)
                {
                    var save = RestorePreloadedAudio(uri, rawPath, entry.fileSize, data);
                    if (save != null)
                    {
                        try { while (save.MoveNext()) yield return null; }
                        finally { (save as IDisposable)?.Dispose(); }
                        if (!WxPathExists(rawPath))
                            throw new System.IO.IOException("Cannot verify or save downloaded audio");
                        complete(true);
                        yield break;
                    }
                }
                if (ok)
                {
                    var fs = WX.GetFileSystemManager();
                    if (!WxPathExists(rawDir))
                        fs.MkdirSync(rawDir, true);
                    string result = fs.WriteFileSync(rawPath, data, "binary");
                    ok = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(result, "writeFile:ok", StringComparison.OrdinalIgnoreCase);
                }
#endif
                complete(ok);
            }
            yield break;
        }

        string url = BuildBundleUrl(entry.contentMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        // The launcher may have finished a queued bundle since the manifest was checked.
        if (IsWxEntryCached(entry))
        {
            complete(true);
            yield break;
        }
        using (var request = WXAssetBundle.GetAssetBundle(url))
        {
            yield return request.SendWebRequest();
            bool ok = request.result == UnityWebRequest.Result.Success;
            var bundle = ok ? (request.downloadHandler as DownloadHandlerWXAssetBundle)?.assetBundle : null;
            bool loaded = bundle != null;
            if (loaded) bundle.WXUnload(true);
            complete(loaded);
        }
#else
        using (var request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();
            complete(request.result == UnityWebRequest.Result.Success &&
                (entry.fileSize <= 0 || request.downloadedBytes > 0));
        }
#endif
    }

    public bool RequestStart(Action<bool> onFinish, Action onAbort)
    {
        Dispose();
        return RequestManifest(onFinish, onAbort);
    }

    private bool RequestManifest(Action<bool> onFinish, Action onAbort)
    {
        if (!UseCDNMapper || string.IsNullOrEmpty(CDNRoot))
        {
            AssetLoader.UseCDNMapper = UseCDNMapper;
            onFinish(true); // 认为是本地读取
            return true;
        }
        AssetLoader.UseCDNMapper = UseCDNMapper;
        string trimmedRoot = CDNRoot.TrimEnd('/');
        string versionUrl = AppendTimestamp(string.Format("{0}/version.txt", trimmedRoot));
        Debug.Log("[RequestStart] versionUrl: " + versionUrl);
        RequestFile(versionUrl, (WebGame_HttpRequest req, bool isResult) =>
        {
            if (!isResult)
            {
                if (onFinish != null)
                    onFinish(false);
                return;
            }
            string versionData = req.ResponeText;
            if (string.IsNullOrEmpty(versionData))
            {
                if (onFinish != null)
                    onFinish(false);
                return;
            }
            VersionDataLoader versionDataLoader;
            try { versionDataLoader = new VersionDataLoader(versionData); }
            catch (IndexOutOfRangeException) { onFinish?.Invoke(false); return; }
            string name = versionDataLoader.FileListFileName;
            if (string.IsNullOrWhiteSpace(versionDataLoader.Version) || name.Length <= 4 ||
                name.IndexOfAny(new[] { '/', '\\', '?', '#', ':' }) >= 0)
            {
                onFinish?.Invoke(false);
                return;
            }
            ResVersion = versionDataLoader.Version; // 资源版本号
            string fileListUrl = ResolveFileListUrl(versionDataLoader.FileListFileName);
            Debug.Log("[RequestStart] fileListUrl: " + fileListUrl);
            RequestFile(fileListUrl, (WebGame_HttpRequest listReq, bool listOk) =>
            {
                if (!listOk || string.IsNullOrEmpty(listReq.ResponeText))
                {
                    if (onFinish != null)
                        onFinish(false);
                    return;
                }
                var map = new FileListDataLoader(listReq.ResponeText);
                if (map.Count == 0) { onFinish?.Invoke(false); return; }
                ApplyCurrentMapperToTasks(map);
                onFinish(true);
            }, (WebGame_HttpRequest _) =>
            {
                if (onAbort != null)
                    onAbort();
            });
        }, (WebGame_HttpRequest _) =>
        {
            if (onAbort != null)
                onAbort();
        });
        return true;
    }

    public HashSet<string> GetActivatedGroups()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base" };
        string raw = PlayerPrefs.GetString(PrefKeyActivatedGroups, "base");
        if (!string.IsNullOrEmpty(raw))
        {
            string[] parts = raw.Split('|');
            for (int i = 0; i < parts.Length; ++i)
            {
                string g = parts[i].Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(g)) set.Add(g);
            }
        }
        return set;
    }

    public void ActivateDownloadGroup(string groupName)
    {
        if (string.IsNullOrEmpty(groupName)) return;
        var set = GetActivatedGroups();
        if (set.Add(groupName.Trim().ToLowerInvariant()))
        {
            PlayerPrefs.SetString(PrefKeyActivatedGroups, string.Join("|", new List<string>(set).ToArray()));
            PlayerPrefs.Save();
        }
    }

    public void ClearCacheTrackingForTest()
    {
        PlayerPrefs.DeleteKey(PrefKeyActivatedGroups);
        PlayerPrefs.DeleteKey(PrefKeyKnownCachedMd5s);
        PlayerPrefs.Save();
    }

    public HashSet<string> GetKnownCachedMd5s()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string raw = PlayerPrefs.GetString(PrefKeyKnownCachedMd5s, string.Empty);
        if (!string.IsNullOrEmpty(raw))
        {
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; ++i)
                if (!string.IsNullOrEmpty(parts[i])) set.Add(parts[i]);
        }
        return set;
    }

    private void SaveKnownCachedMd5s(HashSet<string> md5s)
    {
        PlayerPrefs.SetString(PrefKeyKnownCachedMd5s, md5s == null || md5s.Count == 0 ? string.Empty : string.Join(";", new List<string>(md5s).ToArray()));
        PlayerPrefs.Save();
    }

    public string BuildBundleUrl(string contentMd5)
    {
        string root = ResolveBundleRootUrl();
        return string.IsNullOrEmpty(root) ? contentMd5 : string.Format("{0}/{1}", root.TrimEnd('/'), contentMd5);
    }

    // 供 AutoUpdateMgr 在微信小游戏 / WebGL 环境下透明桥接调用（0 HttpWebRequest / 0 FileStream）
    internal void StartAutoUpdateBridge(
        string cdnRootUrl,
        byte maxTier,
        string specificGroup,
        IEnumerable<string> syncedActivatedGroups,
        bool isRepair,
        bool fullReset,
        int cleanFilesPerFrame,
        Action<string, string> onServerVerLoaded,
        Action<AutoUpdateState> onState,
        Action<float, int, int, int> onVerifyProgress,
        Action<float, int, int> onCleanProgress,
        Action<float, double, double> onDownloadProgress,
        Action<AutoUpdateErrorType, int> onError)
    {
        CancelBridge();
        if (syncedActivatedGroups != null)
        {
            foreach (string g in syncedActivatedGroups)
                ActivateDownloadGroup(g);
        }
        m_BridgeStack.Push(RunAutoUpdateBridgeEnumerator(
            cdnRootUrl, maxTier, specificGroup, isRepair, fullReset, Math.Max(1, cleanFilesPerFrame),
            onServerVerLoaded, onState, onVerifyProgress, onCleanProgress, onDownloadProgress, onError));
    }

    private IEnumerator RunAutoUpdateBridgeEnumerator(
        string cdnRootUrl,
        byte maxTier,
        string specificGroup,
        bool isRepair,
        bool fullReset,
        int cleanFilesPerFrame,
        Action<string, string> onServerVerLoaded,
        Action<AutoUpdateState> onState,
        Action<float, int, int, int> onVerifyProgress,
        Action<float, int, int> onCleanProgress,
        Action<float, double, double> onDownloadProgress,
        Action<AutoUpdateErrorType, int> onError)
    {
        if (string.IsNullOrEmpty(cdnRootUrl))
        {
            if (onState != null) onState(AutoUpdateState.auEnd);
            yield break;
        }

        CDNRoot = cdnRootUrl.TrimEnd('/');
        UseCDNMapper = true;

        // 1. 拉取远端 version.txt（全程 UnityWebRequest）
        if (onState != null) onState(AutoUpdateState.auCheckVersionReq);
        string verUrl = AppendTimestamp(string.Format("{0}/version.txt", CDNRoot));
        WebGame_HttpRequest verReq = new WebGame_HttpRequest(verUrl, false);
        bool verOk = false;
        verReq.OnResult = (_, ok) => verOk = ok;
        yield return verReq.Get();
        if (!verOk || string.IsNullOrEmpty(verReq.ResponeText))
        {
            if (onError != null) onError(AutoUpdateErrorType.auError_NoGetVersion, -1);
            yield break;
        }

        VersionDataLoader verLoader = new VersionDataLoader(verReq.ResponeText);
        ResVersion = verLoader.Version;
        if (string.IsNullOrEmpty(ResVersion) || string.IsNullOrEmpty(verLoader.FileListFileName))
        {
            if (onState != null) onState(AutoUpdateState.auEnd);
            yield break;
        }
        string fileListMd5 = verLoader.FileListFileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            ? verLoader.FileListFileName.Substring(0, verLoader.FileListFileName.Length - 4)
            : verLoader.FileListFileName;
        if (onServerVerLoaded != null)
            onServerVerLoaded(ResVersion, fileListMd5);

        // 2. 拉取单张权威总表（小游戏共享 ab 模式下为 <CDNRoot>/ab/<masterFileListMd5>.txt）
        if (onState != null) onState(AutoUpdateState.auGetResListReq);
        string listUrl = ResolveFileListUrl(verLoader.FileListFileName);
        WebGame_HttpRequest listReq = new WebGame_HttpRequest(listUrl, false);
        bool listOk = false;
        listReq.OnResult = (_, ok) => listOk = ok;
        yield return listReq.Get();
        if (!listOk || string.IsNullOrEmpty(listReq.ResponeText))
        {
            if (onError != null) onError(AutoUpdateErrorType.auError_NoGetFileList, -1);
            yield break;
        }

        ApplyCurrentMapperToTasks(new FileListDataLoader(listReq.ResponeText));
        HashSet<string> known = GetKnownCachedMd5s();

        // 3. 若为资源修复模式：带进度条校验本地微信缓存
        if (isRepair)
        {
            if (onState != null) onState(AutoUpdateState.auVerifyLocal);
            if (fullReset)
            {
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
                bool cleanAllDone = false;
                WX.CleanAllFileCache(_ => cleanAllDone = true);
                while (!cleanAllDone) yield return null;
                ClearWxRawAudioDirectory();
#endif
                known.Clear();
                SaveKnownCachedMd5s(known);
                VerifyProcess = 1f;
                if (onVerifyProgress != null) onVerifyProgress(1f, 0, 0, 0);
            }
            else
            {
                var scopeEntries = CurrentMapper.GetEntriesForStage(ResListFile.TierFirstPackage, maxTier, GetActivatedGroups());
                int totalVerify = scopeEntries.Count;
                int brokenCount = 0;
                if (totalVerify == 0)
                {
                    VerifyProcess = 1f;
                    if (onVerifyProgress != null) onVerifyProgress(1f, 0, 0, 0);
                }
                else
                {
                    for (int i = 0; i < totalVerify; ++i)
                    {
                        var e = scopeEntries[i];
                        bool cachedOk = known.Contains(e.contentMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
                        cachedOk = IsWxEntryCached(e);
#endif
                        if (!cachedOk)
                        {
                            known.Remove(e.contentMd5);
                            brokenCount++;
                        }
                        VerifyProcess = (float)(i + 1) / totalVerify;
                        if (onVerifyProgress != null) onVerifyProgress(VerifyProcess, i + 1, totalVerify, brokenCount);
                        if ((i + 1) % Math.Max(1, cleanFilesPerFrame * 2) == 0)
                            yield return null;
                    }
                    SaveKnownCachedMd5s(known);
                }
            }
        }

        // 4. 对比权威总表全部三层有效 MD5，带进度条淘汰过期缓存（挪到边玩边下但 MD5 未变的包保留本地 0 流量复用；MD5 已变或删除的包淘汰旧缓存）
        HashSet<string> validMd5s = CurrentMapper.GetAllValidContentMd5Set();
        var obsolete = new List<string>();
        foreach (string md5 in known)
        {
            if (!validMd5s.Contains(md5))
                obsolete.Add(md5);
        }
        if (obsolete.Count > 0)
        {
            if (onState != null) onState(AutoUpdateState.auCleanObsolete);
            CleanProcess = 0f;
            for (int i = 0; i < obsolete.Count; ++i)
            {
                string oldMd5 = obsolete[i];
                known.Remove(oldMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
                RemoveObsoleteWxFile(oldMd5);
#endif
                CleanProcess = (float)(i + 1) / obsolete.Count;
                if (onCleanProgress != null) onCleanProgress(CleanProcess, i + 1, obsolete.Count);
                if ((i + 1) % cleanFilesPerFrame == 0)
                    yield return null;
            }
            SaveKnownCachedMd5s(known);
        }
        else
        {
            CleanProcess = 1f;
        }

        // 5. 计算本次阶段需要下载但尚未命中缓存的条目
        List<FileListDataLoader.FileEntry> candidateEntries = !string.IsNullOrEmpty(specificGroup)
            ? CurrentMapper.GetEntriesForChapterGroup(specificGroup)
            : CurrentMapper.GetEntriesForStage(ResListFile.TierFirstPackage, maxTier, GetActivatedGroups());

        var missingEntries = new List<FileListDataLoader.FileEntry>();
        var seenContentMd5 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        for (int i = 0; i < candidateEntries.Count; ++i)
        {
            var entry = candidateEntries[i];
            if (string.IsNullOrEmpty(entry.contentMd5) || !seenContentMd5.Add(entry.contentMd5))
                continue;
            bool hitCache = !fullReset && known.Contains(entry.contentMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
            hitCache = IsWxEntryCached(entry);
            if (hitCache) known.Add(entry.contentMd5);
#endif
            if (!hitCache)
            {
                missingEntries.Add(entry);
                totalBytes += Math.Max(0L, entry.fileSize);
            }
        }

        double totalMB = totalBytes / (1024.0 * 1024.0);
        if (missingEntries.Count > 0)
        {
            if (onState != null) onState(AutoUpdateState.auUpdateFileProcess);
            if (onDownloadProgress != null) onDownloadProgress(0f, 0.0, totalMB);
            using (var batch = Preloads.Begin(missingEntries, false))
            {
                long previous = 0;
                while (!batch.Step())
                {
                    if (batch.Loaded == previous) { yield return null; continue; }
                    previous = batch.Loaded;
                    StageDownloadProcess = (float)((double)batch.Loaded / batch.Total);
                    onDownloadProgress?.Invoke(StageDownloadProcess, batch.Loaded / (1024.0 * 1024.0), totalMB);
                    yield return null;
                }
                known.UnionWith(GetKnownCachedMd5s());
                batch.AddCompletedTo(known);
                SaveKnownCachedMd5s(known);
                if (!batch.Success)
                {
                    onError?.Invoke(AutoUpdateErrorType.auError_FileDown, -1);
                    yield break;
                }
                StageDownloadProcess = 1f;
                onDownloadProgress?.Invoke(1f, totalMB, totalMB);
            }
        }
        else
        {
            SaveKnownCachedMd5s(known);
            StageDownloadProcess = 1f;
            if (onDownloadProgress != null) onDownloadProgress(1f, 0.0, 0.0);
        }

        if (onState != null) onState(AutoUpdateState.auFinished);
        if (onState != null) onState(AutoUpdateState.auEnd);
    }

    // Tick and dispose on the owning page. The existing queue shares content and enforces both limits.
    public IPreloadBatch OpenPreload(List<FileListDataLoader.FileEntry> entries,
        Func<FileListDataLoader.FileEntry, IPreloadTransfer> open)
    {
        if (open == null) throw new ArgumentNullException(nameof(open));
        var batch = Preloads.Begin(entries, false, open);
        batch.OnClosed = completed =>
        {
            var known = GetKnownCachedMd5s();
            int before = known.Count;
            completed.AddCompletedTo(known);
            if (known.Count != before) SaveKnownCachedMd5s(known);
        };
        return batch;
    }

    // 小游戏第 1 段：启动首包 Loading 预下载（仅拉取 Tier 1 首包输出）
    public Coroutine PreloadFirstPackageAsync(Action<float> onProgress, Action<bool> onFinish)
    {
        var list = CurrentMapper != null
            ? CurrentMapper.GetEntriesForStage(ResListFile.TierFirstPackage, ResListFile.TierFirstPackage, null)
            : new List<FileListDataLoader.FileEntry>();
        return StartCoroutine(DoPreloadEntriesCoroutine(list, onProgress, onFinish));
    }

    // 小游戏第 2 段：登录完二次下载（拉取 Tier 2 base + 所有已激活章节分组，自动跳过 Tier 3 边玩边下）
    public Coroutine PreloadSecondaryAsync(Action<float> onProgress, Action<bool> onFinish)
    {
        var list = CurrentMapper != null
            ? CurrentMapper.GetEntriesForStage(ResListFile.TierSecondary, ResListFile.TierSecondary, GetActivatedGroups())
            : new List<FileListDataLoader.FileEntry>();
        return StartCoroutine(DoPreloadEntriesCoroutine(list, onProgress, onFinish));
    }

    // 小游戏外部时机按章节触发二次分包下载（触发即持久化激活，下次版本热更登录时自动并入差异二次下载）
    public Coroutine PreloadChapterGroupAsync(string groupName, Action<float> onProgress, Action<bool> onFinish)
    {
        ActivateDownloadGroup(groupName);
        var list = CurrentMapper != null
            ? CurrentMapper.GetEntriesForChapterGroup(groupName)
            : new List<FileListDataLoader.FileEntry>();
        return StartCoroutine(DoPreloadEntriesCoroutine(list, onProgress, onFinish));
    }

    private IEnumerator DoPreloadEntriesCoroutine(List<FileListDataLoader.FileEntry> entries, Action<float> onProgress, Action<bool> onFinish)
    {
        StageDownloadProcess = 0f;
        if (entries == null || entries.Count == 0)
        {
            StageDownloadProcess = 1f;
            if (onProgress != null) onProgress(1f);
            if (onFinish != null) onFinish(true);
            yield break;
        }

        bool success;
        using (var batch = Preloads.Begin(entries, true))
        {
            long previous = -1;
            while (!batch.Step())
            {
                if (batch.Loaded == previous) { yield return null; continue; }
                previous = batch.Loaded;
                StageDownloadProcess = (float)((double)batch.Loaded / batch.Total);
                onProgress?.Invoke(StageDownloadProcess);
                yield return null;
            }
            // Other batches may have completed while this caller was waiting.
            var known = GetKnownCachedMd5s();
            batch.AddCompletedTo(known);
            SaveKnownCachedMd5s(known);
            success = batch.Success;
            StageDownloadProcess = batch.Total == 0 ? 1f : (float)((double)batch.Loaded / batch.Total);
        }
        onProgress?.Invoke(StageDownloadProcess);
        onFinish?.Invoke(success);
    }

    // 小游戏带进度条的过期缓存淘汰：对比单张权威总表全部三层有效 MD5，分帧清理已不在最新总表中的旧版缓存文件
    public Coroutine CleanObsoleteMiniGameCacheAsync(Action<float> onCleanProgress, Action<int> onFinish, int filesPerFrame = 6)
    {
        return StartCoroutine(DoCleanObsoleteCacheCoroutine(onCleanProgress, onFinish, filesPerFrame));
    }

    private IEnumerator DoCleanObsoleteCacheCoroutine(Action<float> onCleanProgress, Action<int> onFinish, int filesPerFrame)
    {
        CleanProcess = 0f;
        if (CurrentMapper == null)
        {
            CleanProcess = 1f;
            if (onCleanProgress != null) onCleanProgress(1f);
            if (onFinish != null) onFinish(0);
            yield break;
        }

        HashSet<string> validMd5s = CurrentMapper.GetAllValidContentMd5Set();
        HashSet<string> known = GetKnownCachedMd5s();
        var obsolete = new List<string>();
        foreach (string md5 in known)
        {
            if (!validMd5s.Contains(md5))
                obsolete.Add(md5);
        }

        if (obsolete.Count == 0)
        {
            CleanProcess = 1f;
            if (onCleanProgress != null) onCleanProgress(1f);
            if (onFinish != null) onFinish(0);
            yield break;
        }

        int batch = Math.Max(1, filesPerFrame);
        for (int i = 0; i < obsolete.Count; ++i)
        {
            string oldMd5 = obsolete[i];
            known.Remove(oldMd5);
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
            RemoveObsoleteWxFile(oldMd5);
#else
            try { RemovePreloadedFile?.Invoke(BuildBundleUrl(oldMd5), oldMd5); }
            catch (Exception e) { Debug.LogWarning("[Preload] " + e.Message); }
#endif
            CleanProcess = (float)(i + 1) / obsolete.Count;
            if (onCleanProgress != null) onCleanProgress(CleanProcess);
            if ((i + 1) % batch == 0)
                yield return null;
        }

        SaveKnownCachedMd5s(known);
        CleanProcess = 1f;
        if (onCleanProgress != null) onCleanProgress(1f);
        if (onFinish != null) onFinish(obsolete.Count);
    }

    // 小游戏带进度条的资源修复：校验或全清微信本地 __GAME_FILE_CACHE -> 重新拉取最新总表并预热首包 + 已激活二次下载包
    public Coroutine RepairMiniGameCacheAsync(bool fullCleanAllCache, Action<float> onVerifyAndCleanProgress, Action<float> onDownloadProgress, Action<bool> onFinish)
    {
        return StartCoroutine(DoRepairMiniGameCacheCoroutine(fullCleanAllCache, onVerifyAndCleanProgress, onDownloadProgress, onFinish));
    }

    private IEnumerator DoRepairMiniGameCacheCoroutine(bool fullCleanAllCache, Action<float> onVerifyAndCleanProgress, Action<float> onDownloadProgress, Action<bool> onFinish)
    {
        VerifyProcess = 0f;
        CleanProcess = 0f;

        if (fullCleanAllCache)
        {
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
            bool cleanDone = false;
            WX.CleanAllFileCache(_ => cleanDone = true);
            while (!cleanDone) yield return null;
            ClearWxRawAudioDirectory();
#endif
            SaveKnownCachedMd5s(new HashSet<string>());
            VerifyProcess = 1f;
            CleanProcess = 1f;
            if (onVerifyAndCleanProgress != null) onVerifyAndCleanProgress(1f);
        }
        else
        {
            yield return DoCleanObsoleteCacheCoroutine(p =>
            {
                VerifyProcess = p;
                if (onVerifyAndCleanProgress != null) onVerifyAndCleanProgress(p);
            }, null, 6);
        }

        bool manifestOk = false;
        bool manifestDone = false;
        // RequestStart stops every coroutine on this host, including this repair.
        RequestManifest(ok => { manifestOk = ok; manifestDone = true; }, () => { manifestOk = false; manifestDone = true; });
        while (!manifestDone) yield return null;
        if (!manifestOk || CurrentMapper == null)
        {
            if (onFinish != null) onFinish(false);
            yield break;
        }

        var required = CurrentMapper.GetEntriesForStage(ResListFile.TierFirstPackage, ResListFile.TierSecondary, GetActivatedGroups());
        bool dlOk = true;
        yield return DoPreloadEntriesCoroutine(required, onDownloadProgress, ok => dlOk = ok);
        if (onFinish != null) onFinish(dlOk);
    }
}
