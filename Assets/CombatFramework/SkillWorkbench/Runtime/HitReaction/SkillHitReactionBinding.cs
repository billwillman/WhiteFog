using System;
using UnityEngine;

namespace SoftKitty
{
    [Serializable]
    public sealed class SkillHitReactionBinding
    {
        public string path = "";
        public string guid = "";
        public bool HasValue => !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(guid);
        public SkillHitReactionBinding Copy() => new SkillHitReactionBinding { path = path, guid = guid };
        public static bool Same(SkillHitReactionBinding a, SkillHitReactionBinding b) =>
            (a?.path ?? "") == (b?.path ?? "") && (a?.guid ?? "") == (b?.guid ?? "");
        public bool TryGetAddress(out string address) => SkillResourceAddresses.TryGetFileName(path, out address);

        public HitReactionGraph LoadGraph(out bool shouldRelease)
        {
            shouldRelease = false;
            if (!TryGetAddress(out var address)) return null;
#if UNITY_EDITOR
            // Project-window replacements must also be rejected by an in-editor preview before the next build.
            if (string.IsNullOrEmpty(guid) || !string.Equals(UnityEditor.AssetDatabase.AssetPathToGUID("Assets/" + address,
                UnityEditor.AssetPathToGUIDOptions.OnlyExistingAssets), guid, StringComparison.OrdinalIgnoreCase)) return null;
#endif
            if (Application.isPlaying && NsLibSkillAssetLoader.IsConfigured)
            {
                var graph = NsLibSkillAssetLoader.GetOrCreateInstance()?.Load<HitReactionGraph>(address);
                shouldRelease = graph;
                return graph;
            }
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<HitReactionGraph>("Assets/" + address);
#else
            return null;
#endif
        }

        public void ReleaseGraph(bool shouldRelease)
        {
            if (shouldRelease && TryGetAddress(out var address)) NsLibSkillAssetLoader.ReleaseLoadedAsset(address);
        }
    }
}
