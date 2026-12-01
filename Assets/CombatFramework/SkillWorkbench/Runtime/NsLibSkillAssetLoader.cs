using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoftKitty
{
    /// <summary>
    /// 仅供战斗逻辑模块同步读取共享配置，例如技能图、伤害公式和选目标规则。
    /// 表现资源由播放或显示它们的对象持有；旧音效入口保留现有播放行为。
    /// </summary>
    /// <remarks>每次成功取得一份逻辑资产引用，调用方用完即调用 ReleaseAsset 归还自己的这一份。</remarks>
    public sealed class NsLibSkillAssetLoader : AssetLoader
    {
        // MCC stores extensionless Resources keys. NsLib's bundle index uses full filenames.
        [SerializeField, HideInInspector] private string[] resourcePaths = Array.Empty<string>();
        private SkillResourceAddresses addresses;
        internal SkillResourceAddresses AddressCatalog => addresses ??= new SkillResourceAddresses(resourcePaths);
        private readonly Dictionary<string, PreloadedAsset> preloadedAssets = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<PreloadedAsset> PreloadedAssets => preloadedAssets.Values;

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

        private void Awake() => SkillPreviewResources.EnsureInitialized();

#if UNITY_EDITOR
        public static string[] CollectResourcePaths() => SkillResourceAddresses.CollectResourcePaths();
        private void OnEnable() => UnityEditor.EditorApplication.projectChanged += InvalidateAddresses;
        private void OnDisable()
        {
            UnityEditor.EditorApplication.projectChanged -= InvalidateAddresses;
            if (!Application.isPlaying) ReleaseAllBundles(false);
        }
        private void InvalidateAddresses() => addresses = null;
#endif

        /// <summary>按 Resources 地址取得逻辑配置，与 Load 共用 NsLib 引用计数。每次持有对应一次 ReleaseAsset。</summary>
        public override T LoadResource<T>(string path)
        {
            // 旧 MCC 音效节点会在每次 PlayOneShot 前借用音频，没有逐次归还协议。
            // 保留旧入口原有的一份持有；重读仍由 NsLib 自己解析缓存。
            if (typeof(T) == typeof(AudioClip) && Application.isPlaying)
            {
                var audioAddress = AddressCatalog.Resolve(path);
                if (audioAddress == null) return null;
                if (!TryGetComponent<SkillPresentationResources>(out var compatibility))
                    compatibility = gameObject.AddComponent<SkillPresentationResources>();
                return compatibility.ReadHeld<T>(audioAddress);
            }
            return Load<T>(path);
        }

        private static class LoadPolicy<T> where T : Object
        {
            // 显式读取文本和按 Object 读取未知类型时，都要保留文本的读取策略。
            internal static readonly bool CanReturnTextAsset = typeof(T).IsAssignableFrom(typeof(TextAsset));
        }

        /// <summary>同步取得逻辑配置。每次成功获取均由 NsLib 增加一份引用，调用方用完即归还。普通文本读取采用 rctNone。</summary>
        public override T Load<T>(string path)
        {
            string address = AddressCatalog.Resolve(path);
            if (address == null) return null;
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
            var address = AddressCatalog.Resolve(path);
            if (address == null || !Application.isPlaying) return;
            var manager = ResourceMgr.Instance;
            if (manager.FindLoadedObjectFromPath(address) is TextAsset) return;
            if (TryGetComponent<SkillPresentationResources>(out var compatibility) && compatibility.ReleaseAudio(address)) return;
            manager.DestroyObjectFromPath(address);
        }

        private static void Release(Object asset)
        {
            if (asset && AssetCacheManager.Instance.FindOrgObjCache(asset) != null)
                ResourceMgr.Instance.DestroyObject(asset);
        }

        public override void ReleaseAllLoadedAsset()
        {
            SkillTargetRule.ReleaseDefault(this);
            if (TryGetComponent<SkillPresentationResources>(out var compatibility)) compatibility.ClearAllResources();
            ReleaseAllBundles(false);
            base.ReleaseAllLoadedAsset();
        }

        public override void ReleaseAllBundles(bool unloadAllLoadedObjects)
        {
            foreach (var entry in preloadedAssets.Values) Release(entry.Asset);
            preloadedAssets.Clear();
        }
        private void OnDestroy() => ReleaseAllLoadedAsset();
    }
}
