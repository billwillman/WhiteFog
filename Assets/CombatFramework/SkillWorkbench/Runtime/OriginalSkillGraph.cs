using UnityEngine;

namespace SoftKitty
{
    public sealed class OriginalSkillGraph : GraphObject
    {
        [System.Serializable]
        [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp", "OriginalSkillGraph/EffectCue")]
        public sealed class EffectCue
        {
            public SkillPrefabBinding prefabBinding;
            public string bone;
            public bool onTarget, followBone, followRotation, triggerHit;
            public float duration, hitDelay;
            public Vector3 offset;
            public Vector3 rotation;
            public float scale = 1f;
            public Vector3 hitBoxSize = new Vector3(1.3f, 1.3f, 1.3f);

            public bool HasOffset => offset != Vector3.zero;
            public bool HasRotation => rotation != Vector3.zero;
            public float EffectiveScale => scale <= 0f ? 1f : Mathf.Max(0.01f, scale);
            public bool HasScale => Mathf.Abs(EffectiveScale - 1f) > 1e-4f;
            public Vector3 EffectiveHitBoxSize => HasScale ? Vector3.Max(Vector3.one * 0.01f, hitBoxSize * EffectiveScale) : hitBoxSize;

            public EffectCue Copy()
            {
                var copy = (EffectCue)MemberwiseClone();
                if (copy.scale <= 0f) copy.scale = 1f;
                copy.prefabBinding = prefabBinding?.Copy();
                return copy;
            }
        }

        public EffectCue[] effects = new EffectCue[0];
        public SkillPrefabBinding previewEnemyBinding;
        public string projectileBone;
        public float impactScale = 1f;
        public float impactDuration;
        public float castSeconds;
        public int sourceId;
        public string sourceVersion;
        public SkillAnimationClipBinding castMotionBinding;
#if UNITY_EDITOR
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("castMotion"), HideInInspector]
        public AnimationClip legacyCastMotion;
#endif
        [System.NonSerialized] public AnimationClip transientCastMotion;
        public SkillPrefabBinding castEffectBinding, weaponEffectBinding, projectileBinding, tailBinding, impactBinding;
        public string weaponBone;
        public float weaponSeconds, projectileSpeed, projectileAcceleration, tailSeconds;
        public Vector3 launchOffset, impactOffset;
    }
}
