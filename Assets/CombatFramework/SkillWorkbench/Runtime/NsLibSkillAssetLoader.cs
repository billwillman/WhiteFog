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
    public sealed class NsLibSkillAssetLoader : AssetLoader
    {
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

        private static void Release(Object asset)
        {
            if (asset && AssetCacheManager.Instance.FindOrgObjCache(asset) != null)
                ResourceMgr.Instance.DestroyObject(asset);
        }

        public override void ReleaseAllLoadedAsset()
        {
            SkillTargetRule.ReleaseDefault(this);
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
