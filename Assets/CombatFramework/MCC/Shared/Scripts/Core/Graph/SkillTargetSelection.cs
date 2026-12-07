using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // Custom rules only implement a predicate or a sort key. The editor discovers serializable subclasses.
    [Serializable] public abstract class TargetRule
    {
        public abstract string Label { get; }
    }

    [Serializable] public abstract class TargetFilter : TargetRule
    {
        public abstract bool Matches(TargetCandidate candidate);
    }

    [Serializable] public abstract class TargetPriority : TargetRule
    {
        public abstract float Key(TargetCandidate candidate);
    }

    public struct TargetCandidate
    {
        public EntityComponent Actor;
        public Transform Caster;
        public float DistanceSquared;
        public int ListIndex;
        internal int encounterOrder;
        public bool AlreadyHit;
        public bool HitDuringCast;
        public float Health => Actor.mData.GetAttributeFloat("chp");
        public float HealthPercent
        {
            get
            {
                float maximum = Actor.mData.GetAttributeFloat("hp");
                return maximum > 0 ? 100f * Health / maximum : float.PositiveInfinity;
            }
        }
    }

    [Serializable] public sealed class TargetAlive : TargetFilter
    {
        public override string Label => "目标存活";
        public override bool Matches(TargetCandidate c) => SkillProjectile.IsLive(c.Actor);
    }
    [Serializable] public sealed class TargetUnhit : TargetFilter
    {
        public override string Label => "本枚投射物尚未接触";
        public override bool Matches(TargetCandidate c) => !c.AlreadyHit;
    }
    [Serializable] public sealed class TargetUnhitDuringCast : TargetFilter
    {
        public override string Label => "本次施法的投射物均未接触";
        public override bool Matches(TargetCandidate c) => !c.HitDuringCast;
    }
    [Serializable] public sealed class TargetInRadius : TargetFilter
    {
        [Min(0), InspectorName("半径（米）")] public float radius = 8;
        public override string Label => "在指定半径内";
        public override bool Matches(TargetCandidate c) => c.DistanceSquared <= radius * radius;
    }
    [Serializable] public sealed class TargetInSector : TargetFilter
    {
        [Min(0), InspectorName("水平半径（米）")] public float radius = 8;
        [Range(-180, 180), InspectorName("朝向偏角（度）"), Tooltip("相对施法者当前正前方，正数向右，负数向左。")]
        public float yawOffset;
        [Range(0, 360), InspectorName("总张角（度）"), Tooltip("以配置朝向为中心，左右各占一半。")]
        public float angle = 90;
        public override string Label => "在扇形范围内";
        public string Description => $"以施法者为圆心，水平半径 {radius:0.##} 米，朝向偏角 {yawOffset:0.##}°，总张角 {angle:0.##}°";

        public override bool Matches(TargetCandidate c)
        {
            if (!c.Caster || !c.Actor) return false;
            var delta = c.Actor.transform.position - c.Caster.position;
            float distanceSquared = delta.x * delta.x + delta.z * delta.z;
            if (radius < 0 || distanceSquared > radius * radius) return false;
            if (distanceSquared == 0 || angle >= 360) return true;
            var forward = c.Caster.forward;
            if (forward.x * forward.x + forward.z * forward.z < 1e-10f) return false;
            float bearing = Mathf.Atan2(forward.z * delta.x - forward.x * delta.z,
                forward.x * delta.x + forward.z * delta.z) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(yawOffset, bearing)) <= Mathf.Max(0, angle) * 0.5f + 0.0001f;
        }
    }

    [Serializable] public sealed class TargetLowHealth : TargetFilter
    {
        [Range(0,100), InspectorName("生命比例上限（%）")] public float percent = 50;
        public override string Label => "生命比例不超过";
        public override bool Matches(TargetCandidate c) => c.HealthPercent <= percent;
    }
    [Serializable] public sealed class TargetListOrder : TargetPriority
    {
        public override string Label => "按施法名单顺序";
        public override float Key(TargetCandidate c) => c.ListIndex;
    }
    [Serializable] public sealed class TargetNearest : TargetPriority
    {
        public override string Label => "离参考点最近";
        public override float Key(TargetCandidate c) => c.DistanceSquared;
    }
    [Serializable] public sealed class TargetLeastHealth : TargetPriority
    {
        public override string Label => "当前生命值最低";
        public override float Key(TargetCandidate c) => c.Health;
    }
    [Serializable] public sealed class TargetLeastHealthPercent : TargetPriority
    {
        public override string Label => "生命比例最低";
        public override float Key(TargetCandidate c) => c.HealthPercent;
    }

    [Serializable]
    public sealed class SkillTargetSelection
    {
        public enum CandidatePool
        {
            CastRoster = 0,
            SceneEnemies = 1,
            SceneAlliesIncludeSelf = 2,
            SceneAlliesExcludeSelf = 3,
            SceneAllEntities = 4
        }

        internal static string EnemyTag(Entity source) => source == null ? null : source.hasMatchingTag("friendly") ? "hostile" :
            source.hasMatchingTag("hostile") ? "friendly" : null;

        internal static bool IsSameFaction(Entity source, Entity candidate) =>
            EnemyTag(source) is string enemy && EnemyTag(candidate) == enemy;

        public bool sceneEnemies;
        public CandidatePool candidatePool;

        public CandidatePool EffectivePool =>
            candidatePool != CandidatePool.CastRoster ? candidatePool :
            sceneEnemies ? CandidatePool.SceneEnemies : CandidatePool.CastRoster;

        public bool UsesScenePool => EffectivePool != CandidatePool.CastRoster;

        public void SetPool(CandidatePool pool)
        {
            if (pool == CandidatePool.CastRoster || pool == CandidatePool.SceneEnemies)
            {
                candidatePool = CandidatePool.CastRoster;
                sceneEnemies = pool == CandidatePool.SceneEnemies;
            }
            else
            {
                candidatePool = pool;
                sceneEnemies = false;
            }
        }

        public static string PoolLabel(CandidatePool pool, bool castEntry = false, string relativeTo = null)
        {
            string suffix = string.IsNullOrEmpty(relativeTo) ? "" : $"（相对{relativeTo}）";
            return pool switch
            {
                CandidatePool.SceneEnemies => "当前场景敌方实体" + suffix,
                CandidatePool.SceneAlliesIncludeSelf => "当前场景本方实体（含自身）" + suffix,
                CandidatePool.SceneAlliesExcludeSelf => "当前场景本方其他友方（不含自身）" + suffix,
                CandidatePool.SceneAllEntities => "当前场景全部实体（敌我双方）",
                _ => castEntry ? "战斗传入的目标名单" : "本次施法目标名单"
            };
        }

        [Min(1)] public int maxTargets = 1;
        public int Limit => Mathf.Max(1, maxTargets);
        [SerializeReference] public List<TargetFilter> filters = new List<TargetFilter> { new TargetAlive(), new TargetUnhit() };
        [SerializeReference] public List<TargetPriority> priorities = new List<TargetPriority> { new TargetListOrder() };

        public static SkillTargetSelection CreateForHitReaction(bool afterProjectileContact = false)
        {
            var rules = new SkillTargetSelection {
                sceneEnemies = true, maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };
            if (afterProjectileContact) rules.filters.Add(new TargetUnhit());
            return rules;
        }

        internal Entity Pick(GraphRuntimeState state) => Collect(state, null);

        internal List<TargetCandidate> PickMany(GraphRuntimeState state) =>
            PickMany(state.RootState.GetInvolvedEntity("Dealer"), state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, Limit);

        internal int CountMatches(GraphRuntimeState state)
        {
            var matches = PickMany(state);
            int count = 0;
            for (int i = 0; i < matches.Count; i++)
                if (matches[i].Actor && matches[i].Actor.isActiveAndEnabled && matches[i].Actor.mData != null)
                    count++;
            return count;
        }

        internal List<Entity> PickForCast(Entity dealer, IReadOnlyList<Entity> roster, int limit)
        {
            return PickMany(dealer, roster, null, default, limit).ConvertAll(candidate => candidate.Actor.mData);
        }

        internal List<Entity> PickForProjectile(Entity dealer, GraphRuntimeState state, Predicate<TargetCandidate> extra = null) =>
            PickMany(dealer, state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, Limit, extra)
                .ConvertAll(candidate => candidate.Actor.mData);

        private List<TargetCandidate> PickMany(Entity dealer, IReadOnlyList<Entity> roster, Entity single, GraphRuntimeState state, int limit, Predicate<TargetCandidate> extra = null)
        {
            var matches = new List<TargetCandidate>();
            Collect(dealer, roster, single, state, matches, extra);
            matches.Sort(Compare);
            if (matches.Count > limit) matches.RemoveRange(limit, matches.Count - limit);
            return matches;
        }

        private Entity Collect(GraphRuntimeState state, List<TargetCandidate> matches) =>
            Collect(state.RootState.GetInvolvedEntity("Dealer"), state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, matches);

        private Entity Collect(Entity dealer, IReadOnlyList<Entity> roster, Entity single, GraphRuntimeState state, List<TargetCandidate> matches, Predicate<TargetCandidate> extra = null)
        {
            var caster = SkillPlayback.FindActor(dealer);
            if (!caster) return null;
            var casterTransform = caster.transform;
            var origin = state.projectileContact && state.RootState.RootInstance
                ? state.RootState.RootInstance.transform.position : casterTransform.position;
            var seen = matches == null ? null : new HashSet<Entity>();
            TargetCandidate best = default;
            void Consider(EntityComponent actor, int index)
            {
                if (!actor || !actor.isActiveAndEnabled || actor.mData == null || actor.gameObject.scene != caster.gameObject.scene) return;
                var candidate = new TargetCandidate {
                    Actor = actor, Caster = casterTransform, ListIndex = index, DistanceSquared = (actor.transform.position - origin).sqrMagnitude,
                    AlreadyHit = state.projectileHit?.HasHit(actor.mData) == true,
                    HitDuringCast = state.castProjectileHits?.Contains(actor.mData.RuntimeId) == true
                };
                foreach (var filter in filters)
                    if (filter == null || !filter.Matches(candidate)) return;
                if (extra != null && !extra(candidate)) return;
                if (matches == null)
                {
                    if (!best.Actor || Compare(candidate, best) < 0) best = candidate;
                }
                else if (seen.Add(actor.mData))
                {
                    candidate.encounterOrder = matches.Count;
                    matches.Add(candidate);
                }
            }
            var pool = EffectivePool;
            if (pool != CandidatePool.CastRoster)
            {
                string enemyTag = EnemyTag(caster.mData);
                if (pool != CandidatePool.SceneAllEntities && enemyTag == null) return null;
                foreach (var actor in GameManager.GetEntityInstanceList())
                {
                    if (!actor || actor.mData == null) continue;
                    bool isSelf = actor == caster || actor.mData.RuntimeId == caster.mData.RuntimeId;
                    bool match = pool switch
                    {
                        CandidatePool.SceneEnemies => !isSelf && actor.mData.hasMatchingTag(enemyTag),
                        CandidatePool.SceneAlliesIncludeSelf => EnemyTag(actor.mData) == enemyTag,
                        CandidatePool.SceneAlliesExcludeSelf => !isSelf && EnemyTag(actor.mData) == enemyTag,
                        CandidatePool.SceneAllEntities => true,
                        _ => false
                    };
                    if (!match) continue;
                    int index = int.MaxValue;
                    if (roster != null)
                        for (int i = 0; i < roster.Count; i++)
                            if (roster[i] == actor.mData) { index = i; break; }
                    Consider(actor, index);
                }
            }
            else if (roster != null)
            {
                for (int i = 0; i < roster.Count; i++) Consider(SkillPlayback.FindActor(roster[i]), i);
            }
            else Consider(SkillPlayback.FindActor(single), 0);
            return best.Actor ? best.Actor.mData : null;
        }

        private int Compare(TargetCandidate a, TargetCandidate b)
        {
            foreach (var priority in priorities)
            {
                if (priority == null) continue;
                int result = priority.Key(a).CompareTo(priority.Key(b));
                if (result != 0) return result;
            }
            int byId = string.CompareOrdinal(a.Actor.mData.CombatRandomId, b.Actor.mData.CombatRandomId);
            return byId != 0 ? byId : a.encounterOrder.CompareTo(b.encounterOrder);
        }
    }
}
