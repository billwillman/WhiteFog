using UnityEngine;

namespace SoftKitty
{
    public sealed class OriginalSkillGraph : GraphObject
    {
        [System.Serializable]
        public sealed class EffectCue
        {
            public SkillPrefabBinding prefabBinding;
            public string bone;
            public bool onTarget, followBone, followRotation, triggerHit;
            public float duration, hitDelay;
            public Vector3 hitBoxSize = new Vector3(1.3f, 1.3f, 1.3f);

            public EffectCue Copy()
            {
                var copy = (EffectCue)MemberwiseClone();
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
        internal AnimationClip legacyCastMotion;
#endif
        [System.NonSerialized] internal AnimationClip transientCastMotion;
        public SkillPrefabBinding castEffectBinding, weaponEffectBinding, projectileBinding, tailBinding, impactBinding;
        public string weaponBone;
        public float weaponSeconds, projectileSpeed, projectileAcceleration, tailSeconds;
        public Vector3 launchOffset, impactOffset;
    }
}
