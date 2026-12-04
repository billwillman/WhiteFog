using System;
using UnityEngine;

namespace SoftKitty
{
    [Serializable]
    public abstract class SkillAssetBinding
    {
        public string path = "", guid = "";
        public bool HasValue => !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(guid);
        public bool TryGetAddress(out string address) => SkillResourceAddresses.TryGetFileName(path, out address);
        public static bool Same(SkillAssetBinding a, SkillAssetBinding b) =>
            (a?.path ?? "") == (b?.path ?? "") && (a?.guid ?? "") == (b?.guid ?? "");

        protected T Load<T>(out bool shouldRelease) where T : GraphObject
        {
            shouldRelease = false;
            if (!TryGetAddress(out var address)) return null;
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(guid) || !string.Equals(UnityEditor.AssetDatabase.AssetPathToGUID("Assets/" + address,
                UnityEditor.AssetPathToGUIDOptions.OnlyExistingAssets), guid, StringComparison.OrdinalIgnoreCase)) return null;
#endif
            if (Application.isPlaying && NsLibSkillAssetLoader.IsConfigured)
            {
                var asset = NsLibSkillAssetLoader.GetOrCreateInstance()?.Load<T>(address);
                shouldRelease = asset;
                return asset;
            }
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<T>("Assets/" + address);
#else
            return null;
#endif
        }

        public void ReleaseGraph(bool shouldRelease)
        {
            if (shouldRelease && TryGetAddress(out var address)) NsLibSkillAssetLoader.ReleaseLoadedAsset(address);
        }
    }

    [Serializable]
    public sealed class SkillGraphBinding : SkillAssetBinding
    {
        public SkillGraphBinding Copy() => new SkillGraphBinding { path = path, guid = guid };
        public GraphObject LoadGraph(out bool shouldRelease) => LoadGraph<GraphObject>(out shouldRelease);
        public T LoadGraph<T>(out bool shouldRelease) where T : GraphObject
        {
            var graph = Load<T>(out shouldRelease);
            if (!(graph is HitReactionGraph || graph is PassiveSkillGraph)) return graph;
            ReleaseGraph(shouldRelease);
            shouldRelease = false;
            return null;
        }

        internal bool Matches(in PassiveTriggerContext source)
        {
            if (!HasValue) return false;
            if (!string.IsNullOrEmpty(source.SourceSkillGuid) && !string.IsNullOrEmpty(guid))
            {
                if (string.Equals(guid, source.SourceSkillGuid, StringComparison.OrdinalIgnoreCase)) return true;
                if (source.SourceSkillSourceId <= 0) return false;
            }
            else if (TryGetAddress(out var address) && SkillResourceAddresses.TryGetFileName(source.SourceSkillPath, out var other) &&
                string.Equals(address, other, StringComparison.OrdinalIgnoreCase)) return true;
            if (source.SourceSkillInstanceId == 0 && source.SourceSkillSourceId <= 0) return false;
            var graph = LoadGraph(out var release);
            try { return source.Matches(graph); }
            finally { ReleaseGraph(release); }
        }
    }
}
