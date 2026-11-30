using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [CreateAssetMenu(fileName = "选目标规则", menuName = "Soft Kitty/选目标规则")]
    public sealed class SkillTargetRule : ScriptableObject
    {
        private static SkillTargetRule distanceDefault;
        public static SkillTargetRule DistanceDefault
        {
            get
            {
                if (GameSkillPaths.Current && GameSkillPaths.Current.defaultTargetRule) return GameSkillPaths.Current.defaultTargetRule;
                if (!distanceDefault) distanceDefault = AssetLoader.instance.LoadResource<SkillTargetRule>("选目标规则/最近的存活敌人");
                return distanceDefault;
            }
        }

        public SkillTargetSelection settings = new SkillTargetSelection {
            sceneEnemies = true, filters = new List<TargetFilter> { new TargetAlive() },
            priorities = new List<TargetPriority> { new TargetNearest() }
        };
    }

    // Resolve once before entry conditions. The workbench validates and observes the same actors that the cast uses.
    public readonly struct SkillCastTargets
    {
        public readonly GraphObject Skill;
        public readonly Entity Dealer, Primary;
        public readonly IReadOnlyList<Entity> Ordered;

        private SkillCastTargets(GraphObject skill, Entity dealer, Entity primary, List<Entity> ordered)
        {
            Skill = skill;
            Dealer = dealer;
            Primary = primary;
            Ordered = ordered?.AsReadOnly();
        }

        public static SkillCastTargets Resolve(GraphObject skill, Entity dealer, Entity supplied, IReadOnlyList<Entity> additional = null)
        {
            if (!skill || dealer == null) return default;
            if (skill.castWithoutTarget) return new SkillCastTargets(skill, dealer, null, new List<Entity>());
            var rule = skill.EffectiveTargetRule;
            if (!rule || rule.settings == null) return default;
            var roster = new List<Entity>();
            if (supplied != null) roster.Add(supplied);
            if (additional != null)
                foreach (var candidate in additional)
                    if (candidate != null && !roster.Contains(candidate)) roster.Add(candidate);
            var chosen = rule.settings.PickForCast(dealer, roster, skill.CastTargetLimit);
            return chosen != null && chosen.Count > 0 ? new SkillCastTargets(skill, dealer, chosen[0], chosen) : default;
        }
    }
}
