using UnityEngine;

namespace SoftKitty
{
    [DefaultExecutionOrder(-10000)]
    public sealed class SkillPreviewResources : MonoBehaviour
    {
        public enum ConfigLoadState
        {
            Uninitialized = 0,
            Loading = 1,
            Ready = 2,
        }

        [AddComponentMenu("")]
        private sealed class WebConfigCoroutineHost : MonoBehaviour { }

        private static ConfigLoadState state;
        private static WebConfigCoroutineHost webHost;

        public static ConfigLoadState State => state;
        public static bool IsReady => state == ConfigLoadState.Ready;
        public static bool IsLoading => state == ConfigLoadState.Loading;

#if SKILL_CINEMACHINE_3
        [SerializeField, InspectorName("默认虚拟相机")] private Unity.Cinemachine.CinemachineCamera defaultCamera;
#elif SKILL_CINEMACHINE
        [SerializeField, InspectorName("默认虚拟相机")] private Cinemachine.CinemachineVirtualCamera defaultCamera;
#endif

        // 仅在试放重新取景时同步。技能镜头结束后回到本次距离、模型对应的画面。
        internal static void SetDefaultCameraSize(Camera output, float size, bool syncPose = false)
        {
            output.orthographicSize = size;
#if SKILL_CINEMACHINE
            var stage = FindObjectOfType<SkillPreviewResources>();
            if (!stage || !stage.defaultCamera || stage.gameObject.scene != output.gameObject.scene) return;
            if (syncPose)
                stage.defaultCamera.transform.SetPositionAndRotation(output.transform.position, output.transform.rotation);
#if SKILL_CINEMACHINE_3
            stage.defaultCamera.Lens.OrthographicSize = size;
#else
            stage.defaultCamera.m_Lens.OrthographicSize = size;
#endif
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            state = ConfigLoadState.Uninitialized;
            webHost = null;
        }

        private void Awake() => EnsureInitialized();

        public static void EnsureInitialized()
        {
            ResourceManagerFramePump.EnsureRunning();
            var manager = ResourceMgr.Instance;
            if (state == ConfigLoadState.Loading || state == ConfigLoadState.Ready) return;

            if (!(manager.AssetLoader is NsLib.ResMgr.AssetLoader abLoader) || abLoader.LoadConfigProcess >= 1f)
            {
                state = ConfigLoadState.Ready;
                return;
            }

#if UNITY_EDITOR || UNITY_STANDALONE
            const string index = "AssetBundles.xml";
            string packaged = System.IO.Path.Combine(WWWFileLoadTask.GetStreamingAssetsPath(true, true), index);
            string downloaded = System.IO.Path.Combine(Utils.FilePathMgr.Instance.WritePath, index);
            if (!System.IO.File.Exists(downloaded) && !System.IO.File.Exists(packaged))
            {
                state = ConfigLoadState.Ready;
                Debug.Log($"[技能资源] 未部署 AB 索引，使用 Resources 和场景绑定资源。索引位置：{downloaded} 或 {packaged}");
                return;
            }
#endif
            state = ConfigLoadState.Loading;
#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR
            var host = GetOrCreateWebHost();
            if (!host)
            {
                state = ConfigLoadState.Uninitialized;
                Debug.LogWarning("[技能 Preview] 无法创建小游戏 AB 索引加载协程宿主。");
                return;
            }
            manager.WebLoadConfigs(OnConfigsLoaded, host);
#else
            manager.LoadConfigs(OnConfigsLoaded);
#endif
        }

        private static void OnConfigsLoaded(bool ok)
        {
            state = ok ? ConfigLoadState.Ready : ConfigLoadState.Uninitialized;
            if (ok) Debug.Log("[技能 Preview] 已加载 AB 资源索引。");
            else Debug.LogWarning("[技能 Preview] AB 资源索引加载失败，请检查资源包；场景绑定资源仍可试放。");
        }

        private static WebConfigCoroutineHost GetOrCreateWebHost()
        {
            if (!Application.isPlaying) return null;
            if (webHost) return webHost;
            var go = new GameObject("SkillConfigLoaderHost") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
            DontDestroyOnLoad(go);
            webHost = go.AddComponent<WebConfigCoroutineHost>();
            return webHost;
        }
    }
}
