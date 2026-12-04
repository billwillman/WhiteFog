using System;
using UnityEngine;

namespace SoftKitty
{
    public abstract class PassiveConditionAssetBase : ScriptableObject
    {
        public abstract bool Evaluate(in PassiveTriggerContext context, Entity owner, Entity target);
    }

    [CreateAssetMenu(menuName = "Soft Kitty/被动条件")]
    public sealed class PassiveConditionAsset : PassiveConditionAssetBase
    {
        public bool includeParentTags;
        public UnitTagQuery[] ownerRequireTags = Array.Empty<UnitTagQuery>();
        public bool ownerRequireAny;
        public UnitTagQuery[] ownerForbidTags = Array.Empty<UnitTagQuery>();
        public bool checkTargetTags;
        public UnitTagQuery[] targetRequireTags = Array.Empty<UnitTagQuery>();
        public bool targetRequireAny;
        public UnitTagQuery[] targetForbidTags = Array.Empty<UnitTagQuery>();
        public bool enableHpRatioCheck;
        [Range(0, 1)] public float minHpRatio, maxHpRatio = 1f;
        public HitShieldRequirement shieldRequirement;
        public HitCritRequirement critRequirement;
        [Min(0)] public float minValueAmount;
        public bool filterSourceSkills;
        public SkillGraphBinding[] allowedSkills = Array.Empty<SkillGraphBinding>();
        public string[] requiredCooldownTags = Array.Empty<string>();

        private bool TagsMatch(Entity unit, UnitTagQuery[] queries, bool any, bool forbid)
        {
            if (queries == null || queries.Length == 0) return true;
            foreach (var stored in queries)
            {
                var query = stored;
                query.includeChildren |= includeParentTags;
                query.exclude = false;
                bool match = query.Matches(unit);
                if (forbid && match) return false;
                if (!forbid && match == any) return any;
            }
            return forbid || !any;
        }

        public override bool Evaluate(in PassiveTriggerContext context, Entity owner, Entity target)
        {
            if (owner == null || Mathf.Abs(context.Value) < minValueAmount ||
                critRequirement == HitCritRequirement.CriticalOnly && !context.IsCritical ||
                critRequirement == HitCritRequirement.NonCriticalOnly && context.IsCritical) return false;
            if (!TagsMatch(owner, ownerRequireTags, ownerRequireAny, false) || !TagsMatch(owner, ownerForbidTags, false, true)) return false;
            if (checkTargetTags && (target == null || !TagsMatch(target, targetRequireTags, targetRequireAny, false) ||
                !TagsMatch(target, targetForbidTags, false, true))) return false;
            if (enableHpRatioCheck && (context.HpRatio < minHpRatio || context.HpRatio > maxHpRatio)) return false;
            if (shieldRequirement != HitShieldRequirement.Any)
            {
                var subject = GameManager.GetEntityByRuntimeId(context.SubjectRuntimeId);
                float shield = HitReactionConditionAsset.Attribute(subject, "shield");
                if (subject != null) shield = Mathf.Max(shield, SkillDefence.ShieldAbsorption(subject.GetAttributeData("chp"), float.MaxValue));
                if (subject == null && context.TargetSnapshot?.DealerId == context.SubjectRuntimeId)
                    context.TargetSnapshot.TryGetAttribute("shield", out shield);
                else if (subject == null && context.SourceSnapshot?.DealerId == context.SubjectRuntimeId)
                    context.SourceSnapshot.TryGetAttribute("shield", out shield);
                if ((shield > 0f) != (shieldRequirement == HitShieldRequirement.HasShield)) return false;
            }
            if (filterSourceSkills && (allowedSkills?.Length > 0 || !(requiredCooldownTags?.Length > 0)) &&
                !TriggerSkillFilterSettings.MatchesAny(allowedSkills, context)) return false;
            if (requiredCooldownTags?.Length > 0)
            {
                var tags = context.CatalogSkill()?.tags;
                foreach (var tag in requiredCooldownTags)
                    if (tags == null || !tags.Contains(tag)) return false;
            }
            return true;
        }
    }
}
