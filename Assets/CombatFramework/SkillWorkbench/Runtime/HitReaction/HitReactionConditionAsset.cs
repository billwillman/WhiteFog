using System;
using UnityEngine;

namespace SoftKitty
{
    public enum HitShieldRequirement { Any, HasShield, NoShield }
    public enum HitCritRequirement { Any, CriticalOnly, NonCriticalOnly }

    [CreateAssetMenu(menuName = "Soft Kitty/受击条件")]
    public sealed class HitReactionConditionAsset : ScriptableObject
    {
        public UnitTagQuery[] victimRequireTags = Array.Empty<UnitTagQuery>();
        public bool victimRequireAny;
        public UnitTagQuery[] victimForbidTags = Array.Empty<UnitTagQuery>();
        public bool includeParentTags;
        [Tooltip("启用后要求打击者仍已登记。")] public bool checkAttackerTags;
        public UnitTagQuery[] attackerRequireTags = Array.Empty<UnitTagQuery>();
        public bool attackerRequireAny;
        public UnitTagQuery[] attackerForbidTags = Array.Empty<UnitTagQuery>();
        public bool enableHpRatioCheck;
        [Range(0, 1)] public float minHpRatio;
        [Range(0, 1)] public float maxHpRatio = 1f;
        public HitShieldRequirement shieldRequirement;
        public HitCritRequirement critRequirement;
        [Min(0)] public float minDamageHpRatio;
        [Min(0)] public float minDamageAmount;

        private bool Matches(Entity entity, UnitTagQuery[] queries, bool any, bool forbidden)
        {
            if (queries == null || queries.Length == 0) return true;
            foreach (var stored in queries)
            {
                var query = stored;
                query.exclude = false;
                query.includeChildren |= includeParentTags;
                bool match = query.Matches(entity);
                if (forbidden)
                {
                    if (match) return false;
                }
                else if (any && match) return true;
                else if (!any && !match) return false;
            }
            return forbidden || !any;
        }

        internal static float Attribute(Entity entity, string uid) =>
            entity != null && GameManager.AttributeData && GameManager.AttributeData.IndexOfAttributes(uid) >= 0
                ? entity.GetAttributeFloat(uid) : 0f;

        internal static float MaxHp(Entity victim)
        {
            // Stock MCC calls the maximum "hp". Profiles defining "mhp" take precedence, including a maximum of zero.
            return Attribute(victim, GameManager.AttributeData && GameManager.AttributeData.IndexOfAttributes("mhp") >= 0 ? "mhp" : "hp");
        }

        internal static float HpRatio(Entity victim)
        {
            float max = MaxHp(victim);
            return max > 0f ? Mathf.Clamp01(Attribute(victim, "chp") / max) : 0f;
        }

        public bool Evaluate(in HitReactionContext context, Entity victim, Entity attacker)
        {
            if (victim == null || context.DamageAmount < minDamageAmount ||
                (critRequirement == HitCritRequirement.CriticalOnly && !context.IsCritical) ||
                (critRequirement == HitCritRequirement.NonCriticalOnly && context.IsCritical)) return false;
            if (!Matches(victim, victimRequireTags, victimRequireAny, false) || !Matches(victim, victimForbidTags, false, true)) return false;
            if (checkAttackerTags && (attacker == null || !Matches(attacker, attackerRequireTags, attackerRequireAny, false) ||
                !Matches(attacker, attackerForbidTags, false, true))) return false;
            if (enableHpRatioCheck)
            {
                float ratio = HpRatio(victim);
                if (ratio < minHpRatio || ratio > maxHpRatio) return false;
            }
            if (shieldRequirement != HitShieldRequirement.Any &&
                (Attribute(victim, "shield") > 0f) != (shieldRequirement == HitShieldRequirement.HasShield)) return false;
            if (minDamageHpRatio <= 0f) return true;
            float maxHp = MaxHp(victim);
            return maxHp > 0f && context.DamageAmount / maxHp >= minDamageHpRatio;
        }
    }
}
