using UnityEngine;

namespace SoftKitty
{
    [System.Serializable]
    public sealed class HitMotionSlot
    {
        public string slotId = "";
        public string displayName = "";
        public SkillMotion motion = new SkillMotion();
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
        public HitMotionSlot[] hitMotionSlots = System.Array.Empty<HitMotionSlot>();
        public HitTiltBoneEntry[] hitTiltBones = System.Array.Empty<HitTiltBoneEntry>();

        public bool TryGetHitMotion(string slotId, out SkillMotion motion)
        {
            motion = null;
            if (string.IsNullOrEmpty(slotId) || hitMotionSlots == null) return false;
            foreach (var slot in hitMotionSlots)
                if (slot != null && slot.slotId == slotId)
                {
                    motion = slot.motion;
                    return motion != null;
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
