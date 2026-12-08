using System;
using UnityEngine;

namespace SoftKitty
{
    public enum HitReactionTriggerMode { Automatic, Stage, Contact, ProjectileContact, DirectBranch }
    public enum HitReactionSubTiming
    {
        HealthLost, LethalHit, ZeroHealthLoss, HitChancePass, HitChanceMiss,
        ModifyChanceTriggered, ModifyCompleted, VulnerabilityApplied, ShieldAbsorbedAll, ShieldBroken
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class HitKnockbackSettings
    {
        public enum DistanceMode { ByMaxHpDamageRatio, FixedDistance }
        public enum CurveMode { ImpulseDecay, Linear }
        public DistanceMode distanceMode;
        public CurveMode curveMode;
        [Min(.0001f)] public float fullDamageHpRatio = .10f;
        [Min(0)] public float maxDistance = .75f, minDistance, fixedDistance = .5f;
        public bool includeShieldInRatio;
        [Min(0)] public float duration = .25f;
        public bool stickToGround = true, enableWallCheck;
        public LayerMask obstacleLayers = Physics.DefaultRaycastLayers;
        internal HitKnockbackSettings Copy() => (HitKnockbackSettings)MemberwiseClone();

        internal float Distance(in HitReactionContext hit, float maxHp, float multiplier)
        {
            if (distanceMode == DistanceMode.FixedDistance) return Mathf.Max(0f, fixedDistance * multiplier);
            float damage = hit.DamageAmount + (includeShieldInRatio ? hit.ShieldAbsorbed : 0f);
            float max = Mathf.Max(0f, maxDistance);
            float ratio = maxHp > 0f ? damage / maxHp : 0f;
            return Mathf.Clamp(max * ratio / Mathf.Max(.0001f, fullDamageHpRatio), Mathf.Clamp(minDistance, 0f, max), max);
        }

        internal static float Progress(CurveMode mode, float elapsed, float duration)
        {
            if (elapsed >= duration) return 1f;
            if (mode == CurveMode.Linear || duration < .0001f) return elapsed / duration;
            return (1f - Mathf.Exp(-20f * elapsed)) / (1f - Mathf.Exp(-20f * duration));
        }
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class HitBoneTiltSettings
    {
        public enum Coexistence { WhenBodyAnimSkippedOrAbsent, AlwaysAdditive }
        public enum AngleMode { FixedAngle, ByMaxHpDamageRatio }
        public Coexistence coexistence;
        public AngleMode angleMode;
        [Range(0, 55)] public float fixedAngle = 32f, minAngle = 10f, maxAngle = 40f;
        [Min(.0001f)] public float fullRatio = .15f;
        public bool amplifyCritical;
        [Min(0)] public float critMultiplier = 1.25f;
        [Min(0)] public float duration = .50f;
        internal HitBoneTiltSettings Copy() => (HitBoneTiltSettings)MemberwiseClone();
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class HitLagSettings
    {
        public enum Scope { VictimOnly, VictimAndAttacker }
        public Scope scope;
        [Min(0)] public float maxAttackerDistance = 3f;
        [Range(0, 1)] public float minSpeedScale = .10f;
        [Min(0)] public float holdSeconds = .06f, recoverSeconds = .04f;
        public bool oncePerCast;
        internal float Duration => Mathf.Min(.4f, Mathf.Max(0f, holdSeconds) + Mathf.Max(0f, recoverSeconds));
        internal HitLagSettings Copy() => (HitLagSettings)MemberwiseClone();
    }
}
