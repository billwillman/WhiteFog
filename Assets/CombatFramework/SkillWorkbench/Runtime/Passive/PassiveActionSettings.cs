using System;

namespace SoftKitty
{
    public enum PassiveSnapshotMode
    {
        CurrentLive = 0,
        SourceSnapshotOrLive = 1
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillCooldownModifySettings
    {
        public enum Scope { SpecificSkill, ByCooldownTag, AllCoolingSkills, RandomCoolingSkill }
        public enum Mode { ReduceFlatSeconds, ReduceBasePercent, ReduceRemainingPercent, ResetCooldown, ExtendFlatSeconds }
        public Scope scope;
        public Mode mode;
        public SkillGraphBinding targetSkill = new SkillGraphBinding();
        public int targetSourceId;
        public string cooldownTag = "";
        public SkillFormula amountFormula;
        public SkillCooldownModifySettings Copy() => new SkillCooldownModifySettings {
            scope = scope, mode = mode, targetSkill = targetSkill?.Copy(), targetSourceId = targetSourceId, cooldownTag = cooldownTag, amountFormula = amountFormula
        };
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class DerivedSkillSettings
    {
        public SkillGraphBinding skillBinding = new SkillGraphBinding();
        public bool useNormalCastGate;
        public bool reselectTargetsWithSkillRule;
        public DerivedSkillSettings Copy() => new DerivedSkillSettings {
            skillBinding = skillBinding?.Copy(), useNormalCastGate = useNormalCastGate,
            reselectTargetsWithSkillRule = reselectTargetsWithSkillRule
        };
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class TriggerSkillFilterSettings
    {
        public enum MatchMode { SpecificSkills, ByCooldownTag }
        public MatchMode matchMode;
        public SkillGraphBinding[] skills = Array.Empty<SkillGraphBinding>();
        public string cooldownTag = "";
        public TriggerSkillFilterSettings Copy() => new TriggerSkillFilterSettings {
            matchMode = matchMode, cooldownTag = cooldownTag,
            skills = skills == null ? null : Array.ConvertAll(skills, binding => binding?.Copy())
        };
        internal static bool MatchesAny(SkillGraphBinding[] skills, in PassiveTriggerContext source)
        {
            if (skills != null)
                foreach (var binding in skills)
                    if (binding != null && binding.Matches(source)) return true;
            return false;
        }
        internal bool Matches(in PassiveTriggerContext source) => matchMode == MatchMode.SpecificSkills ?
            MatchesAny(skills, source) : !string.IsNullOrEmpty(cooldownTag) && source.CatalogSkill()?.tags?.Contains(cooldownTag) == true;
    }
}
