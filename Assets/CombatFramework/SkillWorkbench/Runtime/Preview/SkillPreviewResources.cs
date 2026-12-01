using UnityEngine;

namespace SoftKitty
{
    [DefaultExecutionOrder(-10000)]
    public sealed class SkillPreviewResources : MonoBehaviour
    {
        private static bool loadingOrLoaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession() => loadingOrLoaded = false;

        private void Awake() => EnsureInitialized();

        internal static void EnsureInitialized()
        {
            ResourceManagerFramePump.EnsureRunning();
            var manager = ResourceMgr.Instance;
            if (loadingOrLoaded) return;
#if UNITY_EDITOR || UNITY_STANDALONE
            const string index = "AssetBundles.xml";
            string packaged = System.IO.Path.Combine(WWWFileLoadTask.GetStreamingAssetsPath(true, true), index);
            string downloaded = System.IO.Path.Combine(Utils.FilePathMgr.Instance.WritePath, index);
            if (!System.IO.File.Exists(downloaded) && !System.IO.File.Exists(packaged))
            {
                loadingOrLoaded = true;
                Debug.Log($"[技能资源] 未部署 AB 索引，使用 Resources 和场景绑定资源。索引位置：{downloaded} 或 {packaged}");
                return;
            }
#endif
            loadingOrLoaded = true;
            manager.LoadConfigs(ok =>
            {
                loadingOrLoaded = ok;
                if (ok) Debug.Log("[技能 Preview] 已加载 AB 资源索引。");
                else Debug.LogWarning("[技能 Preview] AB 资源索引加载失败，请检查资源包；场景绑定资源仍可试放。");
            });
        }
    }
}
