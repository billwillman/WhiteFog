using System;
using UnityEngine;

namespace SoftKitty
{
    [System.Serializable]
    public sealed class HitReactionSlot
    {
        public string key = "";
        public string displayName = "";
        public bool ignore;
        public SkillHitReactionBinding binding = new SkillHitReactionBinding();
    }

    [System.Serializable]
    public sealed class HitTiltBoneEntry
    {
        public string boneName = "";
        [Min(0)] public float weight = 1f;
        public HumanBodyBones humanBone = HumanBodyBones.LastBone;
    }

    [CreateAssetMenu(fileName = "新角色", menuName = "Soft Kitty/技能库角色")]
    public sealed class SkillLibraryCharacter : ScriptableObject
    {
        public HitReactionSlot[] hitReactionSlots = Array.Empty<HitReactionSlot>();
        public HitTiltBoneEntry[] hitTiltBones = System.Array.Empty<HitTiltBoneEntry>();

        public bool TryFindHitReactionSlot(string key, out HitReactionSlot slot)
        {
            slot = null;
            if (string.IsNullOrWhiteSpace(key) || hitReactionSlots == null) return false;
            foreach (var candidate in hitReactionSlots)
                if (candidate != null && string.Equals(candidate.key, key, StringComparison.Ordinal))
                {
                    slot = candidate;
                    return true;
                }
            return false;
        }

        public enum Camp { [InspectorName("友方")] Friendly, [InspectorName("敌方")] Enemy }
        [InspectorName("阵营")] public Camp camp;
        [InspectorName("MCC 实体 UID")] public string entityUid;
        [InspectorName("阵营默认试放角色")] public bool defaultForPreview;
        [InspectorName("敌位预览模型")] public SkillPrefabBinding enemyPreviewModelBinding;
    }
}
