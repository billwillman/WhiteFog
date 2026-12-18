using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using NsLib.Preloading;

/// <summary>
/// 小游戏首包启动入口（Assets/Main.scene），直接继承 MiniGame_ResProxyMgr：
/// 1. 作为全局唯一的 MiniGame_ResProxyMgr.Instance 跨场景常驻，复用基类 CDNRoot / AppResVersion / UseCDNMapper；
/// 2. 真机启动时初始化微信 WASM SDK（同时确保 Wx 运行时程序集不被裁剪）；
/// 3. 拉取远端顶层 version.txt 与 ab/&lt;清单内容MD5&gt;.txt 权威总表，预热首包必需 AB（Tier 1）；
/// 4. 加载 ab/ 目录内的 AssetBundles.xml 依赖索引（WebLoadConfigs / LoadConfigs）并按需淘汰过期缓存；
/// 5. 首包就绪后可按配置自动跳转下一业务场景（nextSceneName），Main.scene 过渡 LoadingCanvas 随切场景自动卸载。
/// </summary>
public sealed class MiniGameBootEntry : MiniGame_ResProxyMgr
{
    [AddComponentMenu("")]
    private sealed class ConfigCoroutineHost : MonoBehaviour { }

    [Header("三段式首包流程开关")]
    [Tooltip("启动时预下载首包必需资源（Tier 1 首包输出）")]
    public bool preloadFirstPackageOnBoot = true;

    [Tooltip("首包预热后立即加载 AssetBundles.xml 资源依赖索引")]
    public bool loadAssetBundleIndex = true;

    [Tooltip("首包索引就绪后自动分帧清理不在最新总表中的旧版缓存文件")]
    public bool cleanObsoleteCacheOnBoot = true;

    [Tooltip("首包初始化完成后自动切换的目标场景短名（留空则停留在当前首包就绪界面）")]
    public string nextSceneName = "";

    [Header("首包 Loading UI 绑定")]
    public Text titleText;
    public Text statusText;
    public Text percentText;
    public Text versionText;
    public RectTransform progressFill;
    public Button retryButton;

    private ConfigCoroutineHost configHost;
    private LoadingPreloader firstPackage;
    private IDisposable indexRequest;
    private DownloadBytes shown;
    private int generation;
    private bool booting;
    private bool bootCompleted;

    public bool IsBootCompleted => bootCompleted;

    private void Reset()
    {
        CDNRoot = "http://127.0.0.1:8188";
        AppResVersion = string.Empty;
        UseCDNMapper = false;
    }

    protected override void Awake()
    {
        base.Awake();
        ResourceManagerFramePump.EnsureRunning();
        if (retryButton != null)
        {
            retryButton.gameObject.SetActive(false);
            retryButton.onClick.RemoveListener(RestartBoot);
            retryButton.onClick.AddListener(RestartBoot);
        }
        SetProgress(0f, "正在初始化启动环境...");
    }

    private void Start()
    {
        RestartBoot();
    }

    public void RestartBoot()
    {
        if (booting) return;
        booting = true;
        bootCompleted = false;
        if (retryButton != null)
            retryButton.gameObject.SetActive(false);

        int ticket = ++generation;
        shown = default;
        SetProgress(0f, "正在初始化启动环境...");
        LoadingPreloader.Platform.InitializeLoading(info =>
        {
            if (ticket != generation || !booting) return;
            UpdateVersionFooter(info);
            BeginResourceBoot();
        });
    }

    protected override void OnDisable()
    {
        ++generation;
        indexRequest?.Dispose();
        indexRequest = null;
        firstPackage?.Dispose();
        firstPackage = null;
        booting = false;
        base.OnDisable();
    }

    private void LateUpdate()
    {
        if (firstPackage == null) return;
        bool done = firstPackage.Tick();
        var bytes = firstPackage.Progress;
        if (bytes.Total != shown.Total || bytes.Received != shown.Received)
        {
            shown = bytes;
            SetProgress(bytes.Fraction, bytes.Received > 0 ? "正在下载首包  " + bytes.Label : "正在检查本地缓存...");
            if (percentText && (bytes.Total <= 0 || bytes.Received == 0)) percentText.text = string.Empty;
        }
        if (!done) return;
        bool success = firstPackage.Succeeded;
        bool storageFull = firstPackage.StorageFull;
        firstPackage = null;
        if (!success) { FailBoot(storageFull ? LoadingPreloader.StorageMessage : "首包必需资源下载失败，请检查网络后重试。"); return; }
        LoadAbIndexFromCdn();
    }

    private void BeginResourceBoot()
    {
        CDNRoot = string.IsNullOrWhiteSpace(CDNRoot) ? string.Empty : CDNRoot.Trim().TrimEnd('/');
        AppResVersion = string.IsNullOrWhiteSpace(AppResVersion) ? string.Empty : AppResVersion.Trim();
        if (!Application.isEditor && !string.IsNullOrEmpty(CDNRoot))
            UseCDNMapper = true;

        bool shouldUseCdn = UseCDNMapper && !string.IsNullOrEmpty(CDNRoot);
        if (!shouldUseCdn)
        {
            RequestStart(_ => BootLocalMode(), null);
            return;
        }

        SetProgress(0f, "正在获取远端版本与资源清单...");
        int ticket = generation;
        RequestStart(ok =>
        {
            if (ticket != generation) return;
            if (!ok || CurrentMapper == null)
            {
                FailBoot("拉取远端版本或资源清单失败：" + CDNRoot);
                return;
            }

            UpdateVersionFooter("Res v" + ResVersion);
            LoadingPreloader.PrepareCache(LoadingPreloader.Platform, CurrentMapper);
            if (preloadFirstPackageOnBoot)
            {
                SetProgress(0, "正在检查本地缓存...");
                firstPackage = LoadingPreloader.FirstPackage(this, LoadingPreloader.Platform);
            }
            else
            {
                LoadAbIndexFromCdn();
            }
        }, () =>
        {
            if (ticket == generation) FailBoot("连接资源服中断：" + CDNRoot);
        });
    }

    private void LoadAbIndexFromCdn()
    {
        if (!loadAssetBundleIndex)
        {
            CleanCacheAndFinish();
            return;
        }

        SetProgress(1f, "正在加载资源依赖索引...");
        int ticket = generation;
        var loader = (NsLib.ResMgr.AssetLoader)ResourceMgr.Instance.AssetLoader;
        indexRequest = loader.OpenWebIndex(ok =>
        {
            if (ticket != generation) return;
            if (!ok)
            {
                FailBoot("加载 AssetBundles.xml 索引失败，请确认 CDN ab/ 目录已生成。");
                return;
            }
            CleanCacheAndFinish();
        }, EnsureConfigHost());
    }

    private void CleanCacheAndFinish()
    {
        if (cleanObsoleteCacheOnBoot && CurrentMapper != null)
        {
            SetProgress(1f, "正在校验本地缓存...");
            int ticket = generation;
            CleanObsoleteMiniGameCacheAsync(
                p => { if (ticket == generation) SetProgress(1, "正在清理过期缓存..."); },
                cleaned => { if (ticket == generation) CompleteBoot("首包资源就绪（Res v" + ResVersion + "）"); });
            return;
        }

        CompleteBoot("首包资源就绪" + (!string.IsNullOrEmpty(ResVersion) ? "（Res v" + ResVersion + "）" : ""));
    }

    private void BootLocalMode()
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        const string indexName = "AssetBundles.xml";
        string packaged = System.IO.Path.Combine(WWWFileLoadTask.GetStreamingAssetsPath(true, true), indexName);
        string downloaded = System.IO.Path.Combine(Utils.FilePathMgr.Instance.WritePath, indexName);
        if (loadAssetBundleIndex && (System.IO.File.Exists(downloaded) || System.IO.File.Exists(packaged)))
        {
            SetProgress(0.50f, "正在加载本地 AssetBundles.xml 索引...");
            int ticket = generation;
            ResourceMgr.Instance.LoadConfigs(ok =>
            {
                if (ticket != generation) return;
                CompleteBoot(ok ? "本地 AB 资源已就绪" : "本地开发模式就绪（索引未生效，回退 Resources）");
            });
            return;
        }
#endif
        CompleteBoot("本地开发模式就绪（未勾选 UseCDNMapper）");
    }

    private void CompleteBoot(string readyMessage)
    {
        booting = false;
        bootCompleted = true;
        SetProgress(1f, readyMessage);

        if (!string.IsNullOrWhiteSpace(nextSceneName))
        {
            string target = nextSceneName.Trim();
            SetProgress(1f, "正在进入场景：" + target + " ...");
            bool started = ResourceMgr.Instance.LoadSceneAsync(target, false, (opt, done) =>
            {
                if (!done && opt != null)
                    SetProgress(Mathf.Clamp01(opt.progress), "正在进入场景：" + target + " ...");
            });
            if (!started && Application.CanStreamedLevelBeLoaded(target))
                SceneManager.LoadSceneAsync(target, LoadSceneMode.Single);
        }
    }

    private void FailBoot(string errorMessage)
    {
        booting = false;
        bootCompleted = false;
        Debug.LogWarning("[MiniGameBoot] " + errorMessage);
        if (statusText != null)
            statusText.text = errorMessage;
        if (retryButton != null)
            retryButton.gameObject.SetActive(true);
    }

    private void SetProgress(float normalized, string status)
    {
        float clamped = Mathf.Clamp01(normalized);
        if (progressFill != null)
        {
            progressFill.anchorMin = Vector2.zero;
            progressFill.anchorMax = new Vector2(clamped, 1f);
            progressFill.offsetMin = Vector2.zero;
            progressFill.offsetMax = Vector2.zero;
        }
        if (percentText != null)
            percentText.text = clamped > 0 ? Mathf.FloorToInt(clamped * 100f) + "%" : string.Empty;
        if (statusText != null && !string.IsNullOrEmpty(status))
            statusText.text = status;
    }

    private void UpdateVersionFooter(string info)
    {
        if (versionText != null)
            versionText.text = info ?? string.Empty;
    }

    private ConfigCoroutineHost EnsureConfigHost()
    {
        if (configHost != null) return configHost;
        var go = new GameObject("MiniGameConfigLoaderHost") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
        go.transform.SetParent(transform, false);
        configHost = go.AddComponent<ConfigCoroutineHost>();
        return configHost;
    }
}
