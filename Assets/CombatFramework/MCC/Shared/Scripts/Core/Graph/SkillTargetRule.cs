using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [CreateAssetMenu(fileName = "选目标规则", menuName = "Soft Kitty/选目标规则")]
    public sealed class SkillTargetRule : ScriptableObject
    {
        private const string DefaultKey = "逻辑资源/Common/选目标规则/最近的存活敌人";
        private const string NsLibDefaultAddress = "Resources/" + DefaultKey + ".asset";
#pragma warning disable CS0618
        private static string DefaultPath(AssetLoader owner) =>
            owner is NsLibSkillAssetLoader ? NsLibDefaultAddress : DefaultKey;
        private static SkillTargetRule distanceDefault;
        private static AssetLoader defaultOwner;

        internal static void ReleaseDefault(AssetLoader owner)
        {
            if (!owner || defaultOwner != owner) return;
            defaultOwner = null;
            distanceDefault = null;
            owner.ReleaseAsset(DefaultPath(owner));
        }

        public static SkillTargetRule DistanceDefault
        {
            get
            {
                var profile = GameSkillPaths.Current;
                if (profile && profile.defaultTargetRule)
                {
                    ReleaseDefault(defaultOwner);
                    return profile.defaultTargetRule;
                }
                var owner = NsLibSkillAssetLoader.IsConfigured
                    ? (AssetLoader)NsLibSkillAssetLoader.GetOrCreateInstance()
                    : AssetLoader.instance;
                if (!owner) return null;
                if (!Application.isPlaying) return owner.LoadResource<SkillTargetRule>(DefaultPath(owner));
                if (owner != defaultOwner || !distanceDefault)
                {
                    ReleaseDefault(defaultOwner);
                    distanceDefault = owner.LoadResource<SkillTargetRule>(DefaultPath(owner));
                    defaultOwner = distanceDefault ? owner : null;
                }
                return distanceDefault;
            }
        }
#pragma warning restore CS0618

        public SkillTargetSelection settings = new SkillTargetSelection {
            sceneEnemies = true, filters = new List<TargetFilter> { new TargetAlive() },
            priorities = new List<TargetPriority> { new TargetNearest() }
        };
    }

    // Capturing a roster fixes its ordinal slots without extending any actor's lifetime.
    internal sealed class SkillTargetRoster : IReadOnlyList<Entity>
    {
        private readonly ulong[] ids;
        private SkillTargetRoster(IReadOnlyList<Entity> targets)
        {
            ids = new ulong[targets.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = targets[i]?.RuntimeId ?? 0;
        }

        internal static SkillTargetRoster Capture(IReadOnlyList<Entity> targets) =>
            targets == null ? null : targets as SkillTargetRoster ?? new SkillTargetRoster(targets);
        internal ulong IdAt(int index) => ids[index];
        public int Count => ids.Length;
        public Entity this[int index] => GameManager.GetEntityByRuntimeId(ids[index]);
        public IEnumerator<Entity> GetEnumerator()
        {
            for (int i = 0; i < ids.Length; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Resolve once before entry conditions. The workbench validates and observes the same actors that the cast uses.
    public readonly struct SkillCastTargets
    {
        public readonly GraphObject Skill;
        public readonly ulong DealerId, PrimaryId;
        public Entity Dealer => GameManager.GetEntityByRuntimeId(DealerId);
        public Entity Primary => GameManager.GetEntityByRuntimeId(PrimaryId);
        public readonly IReadOnlyList<Entity> Ordered;

        private SkillCastTargets(GraphObject skill, Entity dealer, Entity primary, List<Entity> ordered)
        {
            Skill = skill;
            DealerId = dealer?.RuntimeId ?? 0;
            PrimaryId = primary?.RuntimeId ?? 0;
            Ordered = SkillTargetRoster.Capture(ordered);
        }

        internal static SkillCastTargets Direct(GraphObject skill, Entity dealer, Entity target)
        {
            if (!skill || dealer == null) return default;
            if (skill.castWithoutTarget) return new SkillCastTargets(skill, dealer, null, new List<Entity>());
            if (target != null) return new SkillCastTargets(skill, dealer, target, new List<Entity> { target });
            return Resolve(skill, dealer, null, null);
        }

        public static SkillCastTargets Resolve(GraphObject skill, Entity dealer, Entity supplied, IReadOnlyList<Entity> additional = null)
        {
            if (!skill || dealer == null) return default;
            if (skill.castWithoutTarget) return new SkillCastTargets(skill, dealer, null, new List<Entity>());
            var rule = skill.CastSelection;
            if (rule == null) return default;
            var roster = new List<Entity>();
            if (supplied != null) roster.Add(supplied);
            if (additional != null)
                foreach (var candidate in additional)
                    if (candidate != null && !roster.Contains(candidate)) roster.Add(candidate);
            var chosen = rule.PickForCast(dealer, roster, skill.CastTargetLimit);
            return chosen != null && chosen.Count > 0 ? new SkillCastTargets(skill, dealer, chosen[0], chosen) : default;
        }
    }
}
