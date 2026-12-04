using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoftKitty
{
    /// <summary>
    /// 仅供战斗逻辑模块同步读取共享配置，例如技能图、伤害公式和选目标规则。
    /// 表现资源由播放或显示它们的对象持有。
    /// </summary>
    /// <remarks>Load 和 ReleaseAsset 均使用 Assets/Resources/ 或 Resources/ 开头、带扩展名的文件路径。
    /// 运行时每次取得非文本资产后，调用方用完即归还自己的这一份引用。</remarks>
#pragma warning disable CS0618
    public sealed class NsLibSkillAssetLoader : AssetLoader
#pragma warning restore CS0618
    {
        private static NsLibSkillAssetLoader activeInstance;
        private readonly Dictionary<string, PreloadedAsset> preloadedAssets = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Object> sharedCustomFieldAssets = new(StringComparer.OrdinalIgnoreCase);

        internal static event System.Action BeforeInstanceDestroyed;

        public static bool IsConfigured =>
            SGD_Settings.Instance && SGD_Settings.Instance.CustomLoader is NsLibSkillAssetLoader;

        public static NsLibSkillAssetLoader GetOrCreateInstance()
        {
            if (!IsConfigured) return null;
#pragma warning disable CS0618
            return AssetLoader.instance as NsLibSkillAssetLoader;
#pragma warning restore CS0618
        }

        public IReadOnlyCollection<PreloadedAsset> PreloadedAssets => preloadedAssets.Values;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticInstance() => activeInstance = null;

        /// <summary>
        /// 释放当前存活逻辑加载器持有的全部共享配置、兜底选目标规则与整包预加载引用。
        /// 若当前尚未创建加载器实例则直接返回，不会触发实例化。
        /// </summary>
        public static void ReleaseAll()
        {
            if (activeInstance) activeInstance.ReleaseAllLoadedAsset();
        }

        /// <summary>
        /// 仅释放当前存活逻辑加载器通过 PreloadBundle 持有的整包预加载引用，保留共享字段与兜底规则。
        /// 若当前尚未创建加载器实例则直接返回，不会触发实例化。
        /// </summary>
        public static void ReleasePreloadedBundles()
        {
            if (activeInstance) activeInstance.ReleaseAllBundles(false);
        }

        public static void ReleaseLoadedAsset(string path)
        {
            if (activeInstance) activeInstance.ReleaseAsset(path);
        }

        public readonly struct PreloadedAsset
        {
            public readonly string BundlePath;
            public readonly string Address;
            public readonly Object Asset;

            internal PreloadedAsset(string bundlePath, string address, Object asset)
            {
                BundlePath = bundlePath;
                Address = address;
                Asset = asset;
            }
        }

        private void Awake()
        {
            if (Application.isPlaying)
            {
                activeInstance = this;
                if (GameSkillPaths.PersistLogicLoaderAcrossScenes && !transform.parent)
                    DontDestroyOnLoad(gameObject);
            }
            SkillPreviewResources.EnsureInitialized();
        }

#if UNITY_EDITOR
        private void OnDisable()
        {
            if (!Application.isPlaying) ReleaseAllBundles(false);
        }
#endif

        /// <summary>按顶层 Resources 下的完整文件地址读取逻辑配置，加载与释放规则同 Load。</summary>
        public override T LoadResource<T>(string path) => Load<T>(path);

        private static class LoadPolicy<T> where T : Object
        {
            // 显式读取文本和按 Object 读取未知类型时，都要保留文本的读取策略。
            internal static readonly bool CanReturnTextAsset = typeof(T).IsAssignableFrom(typeof(TextAsset));
        }

        /// <summary>同步取得逻辑配置。每次成功获取均由 NsLib 增加一份引用，调用方用完即归还。普通文本读取采用 rctNone。</summary>
        public override T Load<T>(string path)
        {
            if (!SkillResourceAddresses.TryGetFileName(path, out var address)) return null;
            if (!Application.isPlaying)
                return ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);

            if (LoadPolicy<T>.CanReturnTextAsset)
            {
                var candidate = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
                if (!candidate || candidate is TextAsset) return candidate;
            }
            return ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctRefAdd);
        }

        /// <summary>预加载逻辑资源包。每份成功加载的资源由预加载记录独立持有，使用 ReleaseAllBundles 释放。</summary>
        public override void PreloadBundle(string path)
        {
            var info = SkillResourceAddresses.Bundle(path);
            if (info == null || !info.HasChildFiles()) return;
            var files = info.GetSubFilesIter();
            while (files.MoveNext())
            {
                string address = files.Current;
                if (preloadedAssets.TryGetValue(address, out var existing) && existing.Asset) continue;
                var asset = ResourceMgr.Instance.Load<Object>(address, ResourceCacheType.rctRefAdd);
                if (asset) preloadedAssets[address] = new PreloadedAsset(info.FileName, address, asset);
            }
        }

        /// <summary>归还调用方对该地址的一次持有。其他调用方和预加载的引用继续有效。</summary>
        public override void ReleaseAsset(string path)
        {
            if (!Application.isPlaying || !SkillResourceAddresses.TryGetFileName(path, out var address)) return;
            var manager = ResourceMgr.Instance;
            if (manager.FindLoadedObjectFromPath(address) is TextAsset) return;
            manager.DestroyObjectFromPath(address);
        }

        private static readonly HashSet<string> PresentationExtensions = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
        {
            ".prefab", ".fbx", ".obj", ".dae",
            ".png", ".jpg", ".jpeg", ".tga", ".psd", ".webp", ".exr", ".hdr", ".dds", ".bmp", ".gif", ".rendertexture", ".cubemap",
            ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".xm", ".mod", ".it", ".s3m",
            ".mat", ".anim", ".controller", ".overridecontroller", ".shader", ".compute"
        };

        private static bool HasPresentationExtension(string address)
        {
            if (string.IsNullOrEmpty(address)) return false;
            string ext = System.IO.Path.GetExtension(address);
            return !string.IsNullOrEmpty(ext) && PresentationExtensions.Contains(ext);
        }

        internal T LoadSharedForCustomField<T>(string path, out bool blockedPresentation) where T : Object
        {
            blockedPresentation = false;
            if (!SkillResourceAddresses.TryGetFileName(path, out var address)) return null;
            if (HasPresentationExtension(address))
            {
                blockedPresentation = true;
                return null;
            }
            if (!Application.isPlaying)
            {
                var editorAsset = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
                if (editorAsset && CustomField.IsPresentationType(editorAsset.GetType()))
                {
                    blockedPresentation = true;
                    return null;
                }
                return editorAsset;
            }

            if (sharedCustomFieldAssets.TryGetValue(address, out var cached) && cached)
            {
                if (CustomField.IsPresentationType(cached.GetType()))
                {
                    blockedPresentation = true;
                    return null;
                }
                return cached as T;
            }

            if (LoadPolicy<T>.CanReturnTextAsset)
            {
                var candidate = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctNone);
                if (!candidate) return null;
                if (candidate is TextAsset) return candidate;
                if (CustomField.IsPresentationType(candidate.GetType()))
                {
                    blockedPresentation = true;
                    return null;
                }
            }

            var loaded = ResourceMgr.Instance.Load<T>(address, ResourceCacheType.rctRefAdd);
            if (!loaded) return null;
            if (CustomField.IsPresentationType(loaded.GetType()))
            {
                Release(loaded);
                blockedPresentation = true;
                return null;
            }
            sharedCustomFieldAssets[address] = loaded;
            return loaded;
        }

        private static void Release(Object asset)
        {
            if (asset && AssetCacheManager.Instance.FindOrgObjCache(asset) != null)
                ResourceMgr.Instance.DestroyObject(asset);
        }

        private void ReleaseSharedCustomFieldAssets()
        {
            foreach (var asset in sharedCustomFieldAssets.Values) Release(asset);
            sharedCustomFieldAssets.Clear();
        }

        public override void ReleaseAllLoadedAsset()
        {
            SkillTargetRule.ReleaseDefault(this);
            ReleaseSharedCustomFieldAssets();
            ReleaseAllBundles(false);
            base.ReleaseAllLoadedAsset();
        }

        public override void ReleaseAllBundles(bool unloadAllLoadedObjects)
        {
            foreach (var entry in preloadedAssets.Values) Release(entry.Asset);
            preloadedAssets.Clear();
        }
        private void OnDestroy()
        {
            if (activeInstance == this)
            {
                BeforeInstanceDestroyed?.Invoke();
                activeInstance = null;
            }
            ReleaseAllLoadedAsset();
        }
    }
}
