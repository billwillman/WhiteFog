using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
using WeChatWASM;
#endif

/// <summary>
/// 小游戏首包启动入口（Assets/Main.scene）：
/// 1. 真机启动时初始化微信 WASM SDK（同时确保 Wx 运行时程序集不被裁剪）；
/// 2. 驱动 MiniGame_ResProxyMgr 拉取远端顶层 version.txt 与 ab/&lt;清单内容MD5&gt;.txt 权威总表，预热首包必需 AB（Tier 1）；
/// 3. 加载 ab/ 目录内的 AssetBundles.xml 依赖索引（WebLoadConfigs / LoadConfigs）并按需淘汰过期缓存；
/// 4. 首包就绪后可按配置自动跳转下一业务场景（nextSceneName）。
/// （小游戏 AB 热更部署 CDN 只需要上传顶层 version.txt + ab/ 目录，无需 &lt;版本号&gt;/ 子目录。）
/// </summary>
public sealed class MiniGameBootEntry : MonoBehaviour
{
    [AddComponentMenu("")]
    private sealed class ConfigCoroutineHost : MonoBehaviour { }

    [Header("CDN 与三段式首包初始化")]
    [Tooltip("小游戏 CDN 根地址（默认对应构建图内置本地联调测试服 http://127.0.0.1:8188；正式提审改为线上 CDN 根路径。CDN 只需托管顶层 version.txt + ab/ 目录）")]
    public string cdnRootUrl = "http://127.0.0.1:8188";

    [Tooltip("可选版本覆盖（小游戏共享 ab/ 模式下留空即可，直接读取顶层 <cdnRootUrl>/version.txt 与 <cdnRootUrl>/ab/<清单MD5>.txt）")]
    public string appResVersion = "";

    [Tooltip("勾选后在编辑器 PlayMode 下也通过 CDNRoot 模拟小游戏三段式拉取（同样走顶层 version.txt + ab/）；不勾选则在编辑器直接走本地快速启动")]
    public bool useCdnInEditor = false;

    [Tooltip("微信小游戏模式下 AB、AssetBundles.xml 与 <清单MD5>.txt 统一走固定公共目录 <cdnRootUrl>/ab/，无需 <版本号>/ 目录")]
    public bool useSharedAbDirectoryOnWX = true;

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
    private bool booting;
    private bool bootCompleted;

    public bool IsBootCompleted => bootCompleted;

    private void Awake()
    {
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

#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
        SetProgress(0.03f, "正在初始化微信小游戏 SDK...");
        WX.InitSDK(code =>
        {
            UpdateVersionFooter("WXSDK 已就绪");
            BeginResourceBoot();
        });
#else
        UpdateVersionFooter(Application.platform.ToString());
        BeginResourceBoot();
#endif
    }

    private void BeginResourceBoot()
    {
        bool shouldUseCdn = (!Application.isEditor || useCdnInEditor) && !string.IsNullOrWhiteSpace(cdnRootUrl);
        if (!shouldUseCdn)
        {
            BootLocalMode();
            return;
        }

        MiniGame_ResProxyMgr proxy = MiniGame_ResProxyMgr.EnsureHost();
        proxy.CDNRoot = cdnRootUrl.Trim().TrimEnd('/');
        proxy.AppResVersion = string.IsNullOrWhiteSpace(appResVersion) ? string.Empty : appResVersion.Trim();
        proxy.UseCDNMapper = true;
        proxy.UseSharedAbDirectoryOnWX = useSharedAbDirectoryOnWX;
        proxy.ForceSharedAbFolderForBridge = useSharedAbDirectoryOnWX;

        SetProgress(0.08f, "正在获取远端版本与资源清单...");
        proxy.RequestStart(ok =>
        {
            if (!ok || proxy.CurrentMapper == null)
            {
                FailBoot("拉取远端版本或资源清单失败：" + proxy.CDNRoot);
                return;
            }

            UpdateVersionFooter("Res v" + proxy.ResVersion);
            if (preloadFirstPackageOnBoot)
            {
                SetProgress(0.15f, "正在加载首包必需资源...");
                proxy.PreloadFirstPackageAsync(
                    p => SetProgress(0.15f + Mathf.Clamp01(p) * 0.60f, "正在加载首包必需资源..."),
                    preloadOk =>
                    {
                        if (!preloadOk)
                        {
                            FailBoot("首包必需资源下载失败，请检查网络或本地联调 CDN。");
                            return;
                        }
                        LoadAbIndexFromCdn(proxy);
                    });
            }
            else
            {
                LoadAbIndexFromCdn(proxy);
            }
        }, () =>
        {
            FailBoot("连接资源服中断：" + proxy.CDNRoot);
        });
    }

    private void LoadAbIndexFromCdn(MiniGame_ResProxyMgr proxy)
    {
        if (!loadAssetBundleIndex)
        {
            CleanCacheAndFinish(proxy);
            return;
        }

        SetProgress(0.80f, "正在加载资源依赖索引...");
        ResourceMgr.Instance.WebLoadConfigs(ok =>
        {
            if (!ok)
            {
                FailBoot("加载 AssetBundles.xml 索引失败，请确认 CDN ab/ 目录已生成。");
                return;
            }
            CleanCacheAndFinish(proxy);
        }, EnsureConfigHost());
    }

    private void CleanCacheAndFinish(MiniGame_ResProxyMgr proxy)
    {
        if (cleanObsoleteCacheOnBoot && proxy != null && proxy.CurrentMapper != null)
        {
            SetProgress(0.92f, "正在校验本地缓存...");
            proxy.CleanObsoleteMiniGameCacheAsync(
                p => SetProgress(0.92f + Mathf.Clamp01(p) * 0.08f, "正在清理过期缓存..."),
                cleaned => CompleteBoot("首包资源就绪（Res v" + proxy.ResVersion + "）"));
            return;
        }

        CompleteBoot("首包资源就绪" + (proxy != null && !string.IsNullOrEmpty(proxy.ResVersion) ? "（Res v" + proxy.ResVersion + "）" : ""));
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
            ResourceMgr.Instance.LoadConfigs(ok =>
            {
                CompleteBoot(ok ? "本地 AB 资源已就绪" : "本地开发模式就绪（索引未生效，回退 Resources）");
            });
            return;
        }
#endif
        CompleteBoot("本地开发模式就绪（未开启编辑器 CDN 模拟）");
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
            percentText.text = Mathf.RoundToInt(clamped * 100f) + "%";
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
