using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // Custom rules only implement a predicate or a sort key. The editor discovers serializable subclasses.
    [Serializable] public abstract class TargetRule
    {
        public abstract string Label { get; }
        public virtual TargetRule Clone() => (TargetRule)MemberwiseClone();
    }

    [Serializable] public abstract class TargetFilter : TargetRule
    {
        public abstract bool Matches(TargetCandidate candidate);
    }

    [Serializable] public abstract class TargetPriority : TargetRule
    {
        [HideInInspector] public bool descending;
        public virtual bool SupportsDirection => true;
        public virtual string MetricLabel => Label;
        public virtual string AscLabel => "从小到大";
        public virtual string DescLabel => "从大到小";
        public abstract float Key(TargetCandidate candidate);
    }

    public struct TargetCandidate
    {
        public ulong RuntimeId;
        internal Vector3 referencePosition;
        internal Vector3 referenceForward;
        internal bool hasReference;
        internal bool fromExternalScope;
        public float DistanceSquared;
        public float Distance => Mathf.Sqrt(Mathf.Max(0f, DistanceSquared));
        public int ListIndex;
        internal int encounterOrder;
        public bool AlreadyHit;
        public bool HitDuringCast;

        public Entity Entity => GameManager.GetEntityByRuntimeId(RuntimeId);
        public EntityComponent Actor => SkillPlayback.FindActor(Entity);
        internal bool HasValidTarget => Actor is EntityComponent a ? (a && a.isActiveAndEnabled && a.mData != null) : (fromExternalScope && Entity != null);
        internal bool IsLiveCandidate => Actor is EntityComponent a ? SkillProjectile.IsLive(a) : (fromExternalScope && SkillProjectile.IsLive(Entity));

        public float Health => Entity is Entity e ? e.GetAttributeFloat("chp") : 0f;
        public float HealthPercent
        {
            get
            {
                var entity = Entity;
                float maximum = entity != null ? entity.GetAttributeFloat("hp") : 0f;
                return maximum > 0 ? 100f * Health / maximum : float.PositiveInfinity;
            }
        }
    }

    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetAlive : TargetFilter
    {
        public override string Label => "目标存活";
        public override bool Matches(TargetCandidate c) => c.IsLiveCandidate;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetUnhit : TargetFilter
    {
        public override string Label => "本枚投射物尚未接触";
        public override bool Matches(TargetCandidate c) => !c.AlreadyHit;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetUnhitDuringCast : TargetFilter
    {
        public override string Label => "本次施法的投射物均未接触";
        public override bool Matches(TargetCandidate c) => !c.HitDuringCast;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetInRadius : TargetFilter
    {
        [Min(0), InspectorName("半径（米）")] public float radius = 8;
        public override string Label => "在指定半径内";
        public override bool Matches(TargetCandidate c) => c.DistanceSquared <= radius * radius;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetInSector : TargetFilter
    {
        [Min(0), InspectorName("水平半径（米）")] public float radius = 8;
        [Range(-180, 180), InspectorName("朝向偏角（度）"), Tooltip("相对中心点当前正前方，正数向右，负数向左。")]
        public float yawOffset;
        [Range(0, 360), InspectorName("总张角（度）"), Tooltip("以配置朝向为中心，左右各占一半。")]
        public float angle = 90;
        public override string Label => "在扇形范围内";
        public string Description => $"以参考中心为圆心，水平半径 {radius:0.##} 米，朝向偏角 {yawOffset:0.##}°，总张角 {angle:0.##}°";

        public override bool Matches(TargetCandidate c)
        {
            var actor = c.Actor;
            var entity = actor ? actor.mData : (c.fromExternalScope ? c.Entity : null);
            if (!c.hasReference || entity == null) return false;
            Vector3 candidatePos = actor ? actor.transform.position : entity.Position;
            var delta = candidatePos - c.referencePosition;
            float distanceSquared = delta.x * delta.x + delta.z * delta.z;
            if (radius < 0 || distanceSquared > radius * radius) return false;
            if (distanceSquared == 0 || angle >= 360) return true;
            var forward = c.referenceForward;
            if (forward.x * forward.x + forward.z * forward.z < 1e-10f) return false;
            float bearing = Mathf.Atan2(forward.z * delta.x - forward.x * delta.z,
                forward.x * delta.x + forward.z * delta.z) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(yawOffset, bearing)) <= Mathf.Max(0, angle) * 0.5f + 0.0001f;
        }
    }

    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetLowHealth : TargetFilter
    {
        [Range(0,100), InspectorName("生命比例上限（%）")] public float percent = 50;
        public override string Label => "生命比例不超过";
        public override bool Matches(TargetCandidate c) => c.HealthPercent <= percent;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetListOrder : TargetPriority
    {
        public override bool SupportsDirection => false;
        public override string Label => "按施法名单顺序";
        public override float Key(TargetCandidate c) => c.ListIndex;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetNearest : TargetPriority
    {
        public override string MetricLabel => "离中心距离";
        public override string AscLabel => "从小到大（由近到远）";
        public override string DescLabel => "从大到小（由远到近）";
        public override string Label => descending ? "离参考点最远（从大到小）" : "离参考点最近";
        public override float Key(TargetCandidate c) => c.DistanceSquared;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetLeastHealth : TargetPriority
    {
        public override string MetricLabel => "当前生命值";
        public override string AscLabel => "从小到大（由低到高）";
        public override string DescLabel => "从大到小（由高到低）";
        public override string Label => descending ? "当前生命值最高（从大到小）" : "当前生命值最低";
        public override float Key(TargetCandidate c) => c.Health;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetLeastHealthPercent : TargetPriority
    {
        public override string MetricLabel => "生命百分比";
        public override string AscLabel => "从小到大（由低到高）";
        public override string DescLabel => "从大到小（由高到低）";
        public override string Label => descending ? "生命比例最高（从大到小）" : "生命比例最低";
        public override float Key(TargetCandidate c) => c.HealthPercent;
    }
    [Serializable, UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")] public sealed class TargetAttributePriority : TargetPriority
    {
        [InspectorName("属性标识")] public string attributeUid = "atk";
        public override string MetricLabel => "角色属性";
        public override string AscLabel => "从小到大（由低到高）";
        public override string DescLabel => "从大到小（由高到低）";
        public override string Label
        {
            get
            {
                string attrName = string.IsNullOrEmpty(attributeUid) ? "未选属性" : attributeUid;
                var list = GameManager.AttributeData?.AttributeList;
                if (list != null)
                {
                    var found = list.Find(a => a != null && a.uid == attributeUid);
                    if (found != null && !string.IsNullOrEmpty(found.name)) attrName = found.name;
                }
                return attrName + (descending ? "最高（从大到小）" : "最低（从小到大）");
            }
        }
        public override float Key(TargetCandidate c)
        {
            var entity = c.Entity;
            if (entity == null || string.IsNullOrEmpty(attributeUid) || entity.GetAttributeData(attributeUid) == null)
                return 0f;
            return entity.GetAttributeFloat(attributeUid);
        }
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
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
                CandidatePool.SceneEnemies => "敌方目标" + suffix,
                CandidatePool.SceneAlliesIncludeSelf => "本方目标·含自身" + suffix,
                CandidatePool.SceneAlliesExcludeSelf => "本方其他友方·不含自身" + suffix,
                CandidatePool.SceneAllEntities => "全部目标·敌我双方",
                _ => castEntry ? "敌方目标" + suffix : "本次施法已锁目标名单"
            };
        }

        public enum CenterReference
        {
            Default = 0,
            Owner = 1,
            CurrentTarget = 2,
            SelectedTarget = 3,
            SampledPoint = 4
        }

        public enum SelectionExecutionMode
        {
            PerSelectedTarget = 0,
            PassOrderedList = 1
        }

        [Min(1)] public int maxTargets = 1;
        public bool unlimitedTargets;
        public int Limit => Mathf.Max(1, maxTargets);
        public int EffectiveLimit => unlimitedTargets ? int.MaxValue : Limit;

        public CenterReference centerReference;
        public bool excludeCenterTarget;
        [Min(0)] public float centerMaxDistance;
        public SelectionExecutionMode executionMode;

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

        public SkillTargetSelection Clone()
        {
            var copy = new SkillTargetSelection
            {
                sceneEnemies = sceneEnemies,
                candidatePool = candidatePool,
                maxTargets = maxTargets,
                unlimitedTargets = unlimitedTargets,
                centerReference = centerReference,
                excludeCenterTarget = excludeCenterTarget,
                centerMaxDistance = centerMaxDistance,
                executionMode = executionMode,
                filters = new List<TargetFilter>(filters?.Count ?? 0),
                priorities = new List<TargetPriority>(priorities?.Count ?? 0)
            };
            if (filters != null)
                for (int i = 0; i < filters.Count; i++)
                    if (filters[i] != null) copy.filters.Add((TargetFilter)filters[i].Clone());
            if (priorities != null)
                for (int i = 0; i < priorities.Count; i++)
                    if (priorities[i] != null) copy.priorities.Add((TargetPriority)priorities[i].Clone());
            return copy;
        }

        internal Entity Pick(GraphRuntimeState state) => Collect(state, null);

        internal List<TargetCandidate> PickMany(GraphRuntimeState state) =>
            PickMany(state.RootState.GetInvolvedEntity("Dealer"), state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, EffectiveLimit, externalScope: state.EffectiveExternalTargets);

        internal int CountMatches(GraphRuntimeState state) => CountMatchesWithDistance(state).count;

        internal (int count, float nearestDistance) CountMatchesWithDistance(GraphRuntimeState state)
        {
            var matches = PickMany(state);
            int count = 0;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < matches.Count; i++)
            {
                if (matches[i].HasValidTarget)
                {
                    count++;
                    float d = matches[i].Distance;
                    if (d < nearest) nearest = d;
                }
            }
            return (count, count > 0 ? nearest : -1f);
        }

        internal List<TargetCandidate> PickCandidatesForCast(Entity dealer, IReadOnlyList<Entity> roster, int limit, SkillExternalTargetScope externalScope = null) =>
            PickMany(dealer, roster, null, default, limit, castEntry: true, externalScope: externalScope);

        internal List<Entity> PickForCast(Entity dealer, IReadOnlyList<Entity> roster, int limit, SkillExternalTargetScope externalScope = null) =>
            PickCandidatesForCast(dealer, roster, limit, externalScope).ConvertAll(candidate => candidate.Entity);

        internal List<Entity> PickForProjectile(Entity dealer, GraphRuntimeState state, Predicate<TargetCandidate> extra = null) =>
            PickMany(dealer, state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, EffectiveLimit, extra, externalScope: state.EffectiveExternalTargets)
                .ConvertAll(candidate => candidate.Entity);

        private List<TargetCandidate> PickMany(Entity dealer, IReadOnlyList<Entity> roster, Entity single, GraphRuntimeState state, int limit,
            Predicate<TargetCandidate> extra = null, bool castEntry = false, SkillExternalTargetScope externalScope = null)
        {
            var matches = new List<TargetCandidate>();
            Collect(dealer, roster, single, state, matches, extra, castEntry, externalScope ?? state.EffectiveExternalTargets);
            matches.Sort(Compare);
            if (limit < int.MaxValue && matches.Count > limit) matches.RemoveRange(limit, matches.Count - limit);
            return matches;
        }

        private Entity Collect(GraphRuntimeState state, List<TargetCandidate> matches) =>
            Collect(state.RootState.GetInvolvedEntity("Dealer"), state.orderedTargets, state.RootState.GetInvolvedEntity("Target"), state, matches, externalScope: state.EffectiveExternalTargets);

        private static Vector3 EntityForwardOrDefault(Entity entity) =>
            entity != null && entity.Forward.sqrMagnitude > 1e-6f ? entity.Forward.normalized : Vector3.forward;

        private bool TryResolveCenter(Entity dealer, Entity single, GraphRuntimeState state, bool castEntry, bool hasExternalScope,
            out UnityEngine.SceneManagement.Scene scene, out Vector3 origin, out Vector3 forward, out ulong excludedCenterId)
        {
            scene = default;
            origin = Vector3.zero;
            forward = Vector3.forward;
            excludedCenterId = 0;
            var caster = SkillPlayback.FindActor(dealer);
            var effectiveCenter = castEntry ? CenterReference.Owner : centerReference;
            switch (effectiveCenter)
            {
                case CenterReference.Owner:
                    if (caster)
                    {
                        scene = caster.gameObject.scene;
                        origin = caster.transform.position;
                        forward = caster.transform.forward;
                        return true;
                    }
                    if (hasExternalScope && dealer != null)
                    {
                        origin = dealer.Position;
                        forward = EntityForwardOrDefault(dealer);
                        return true;
                    }
                    return false;
                case CenterReference.CurrentTarget:
                {
                    var targetEntity = single ?? state.RootState.GetInvolvedEntity("Target");
                    if (excludeCenterTarget && targetEntity != null) excludedCenterId = targetEntity.RuntimeId;
                    var targetActor = SkillPlayback.FindActor(targetEntity);
                    if (targetActor)
                    {
                        scene = targetActor.gameObject.scene;
                        origin = targetActor.transform.position;
                        forward = targetActor.transform.forward;
                        return true;
                    }
                    if (hasExternalScope && targetEntity != null)
                    {
                        origin = targetEntity.Position;
                        forward = EntityForwardOrDefault(targetEntity);
                        return true;
                    }
                    if (state.hitPoint.HasValue || state.RootState.isHitReaction)
                    {
                        var hostGo = caster ? caster.gameObject : state.RootState.RootInstance;
                        if (!hostGo && !hasExternalScope) return false;
                        if (hostGo) scene = hostGo.scene;
                        origin = state.hitPoint ?? state.ReactionContext.HitPoint;
                        forward = caster ? caster.transform.forward : (hostGo ? hostGo.transform.forward : Vector3.forward);
                        return true;
                    }
                    return false;
                }
                case CenterReference.SelectedTarget:
                {
                    var selEntity = state.selectedTarget;
                    if (excludeCenterTarget && selEntity != null) excludedCenterId = selEntity.RuntimeId;
                    var selActor = SkillPlayback.FindActor(selEntity);
                    if (selActor)
                    {
                        scene = selActor.gameObject.scene;
                        origin = selActor.transform.position;
                        forward = selActor.transform.forward;
                        return true;
                    }
                    if (hasExternalScope && selEntity != null)
                    {
                        origin = selEntity.Position;
                        forward = EntityForwardOrDefault(selEntity);
                        return true;
                    }
                    return false;
                }
                case CenterReference.SampledPoint:
                {
                    if (state.sampledPoint.hasValue)
                    {
                        var hostGo = caster ? caster.gameObject : state.RootState.RootInstance;
                        if (!hostGo && !hasExternalScope) return false;
                        if (hostGo) scene = hostGo.scene;
                        origin = state.sampledPoint.position;
                        Vector3 ptFwd = state.sampledPoint.rotation * Vector3.forward;
                        ptFwd.y = 0f;
                        forward = ptFwd.sqrMagnitude > 1e-6f ? ptFwd.normalized : Vector3.forward;
                        return true;
                    }
                    return false;
                }
                default:
                    if (state.sampledPoint.hasValue && !state.projectileContact)
                    {
                        var hostGo = caster ? caster.gameObject : state.RootState.RootInstance;
                        if (hostGo || hasExternalScope)
                        {
                            if (hostGo) scene = hostGo.scene;
                            origin = state.sampledPoint.position;
                            Vector3 ptFwd = state.sampledPoint.rotation * Vector3.forward;
                            ptFwd.y = 0f;
                            forward = ptFwd.sqrMagnitude > 1e-6f ? ptFwd.normalized : Vector3.forward;
                            return true;
                        }
                    }
                    if (state.projectileContact && state.RootState.RootInstance)
                    {
                        var hostTransform = state.RootState.RootInstance.transform;
                        scene = hostTransform.gameObject.scene;
                        origin = hostTransform.position;
                        forward = caster ? caster.transform.forward : hostTransform.forward;
                        return true;
                    }
                    if (caster)
                    {
                        scene = caster.gameObject.scene;
                        forward = caster.transform.forward;
                        origin = caster.transform.position;
                        return true;
                    }
                    if (hasExternalScope && dealer != null)
                    {
                        origin = dealer.Position;
                        forward = EntityForwardOrDefault(dealer);
                        return true;
                    }
                    return false;
            }
        }

        private Entity Collect(Entity dealer, IReadOnlyList<Entity> roster, Entity single, GraphRuntimeState state, List<TargetCandidate> matches,
            Predicate<TargetCandidate> extra = null, bool castEntry = false, SkillExternalTargetScope externalScope = null)
        {
            bool hasExternal = externalScope != null;
            if (!TryResolveCenter(dealer, single, state, castEntry, hasExternal, out var scene, out var origin, out var refForward, out ulong excludedCenterId))
                return null;
            ulong selfId = dealer != null ? SkillExternalTargetScope.EnsureRuntimeId(dealer) : (state.CasterSnapshot?.DealerId ?? 0);
            string enemyTag = EnemyTag(dealer) ?? state.CasterSnapshot?.EnemyTag;
            var seen = matches == null ? null : new HashSet<ulong>();
            TargetCandidate best = default;

            void ConsiderEntity(Entity entity, EntityComponent actor, int index, bool fromExternal)
            {
                if (entity == null) return;
                if (!fromExternal)
                {
                    if (!actor || !actor.isActiveAndEnabled || actor.mData == null || actor.gameObject.scene != scene) return;
                }
                else if (actor && !actor.isActiveAndEnabled)
                {
                    return;
                }
                ulong candidateId = SkillExternalTargetScope.EnsureRuntimeId(entity);
                if (candidateId == 0 || (excludedCenterId != 0 && candidateId == excludedCenterId)) return;
                Vector3 candidatePos = actor ? actor.transform.position : entity.Position;
                float distSq = (candidatePos - origin).sqrMagnitude;
                if (centerMaxDistance > 0f && distSq > centerMaxDistance * centerMaxDistance) return;
                var candidate = new TargetCandidate
                {
                    RuntimeId = candidateId,
                    referencePosition = origin,
                    referenceForward = refForward,
                    hasReference = true,
                    fromExternalScope = fromExternal,
                    ListIndex = index,
                    DistanceSquared = distSq,
                    AlreadyHit = state.projectileHit?.HasHit(entity) == true,
                    HitDuringCast = state.castProjectileHits?.Contains(candidateId) == true
                };
                foreach (var filter in filters)
                    if (filter == null || !filter.Matches(candidate)) return;
                if (extra != null && !extra(candidate)) return;
                if (matches == null)
                {
                    if (best.RuntimeId == 0 || Compare(candidate, best) < 0) best = candidate;
                }
                else if (seen.Add(candidateId))
                {
                    candidate.encounterOrder = matches.Count;
                    matches.Add(candidate);
                }
            }

            var pool = EffectivePool;
            if (hasExternal)
            {
                // When external targets are passed in, ALL selection types restrict strictly to the external target scope.
                if (pool == CandidatePool.CastRoster && !castEntry && (roster != null || single != null))
                {
                    if (roster != null)
                    {
                        for (int i = 0; i < roster.Count; i++)
                        {
                            var r = roster[i];
                            if (r != null && externalScope.ContainsId(SkillExternalTargetScope.EnsureRuntimeId(r)))
                                ConsiderEntity(r, SkillPlayback.FindActor(r), i, true);
                        }
                    }
                    else if (single != null && externalScope.ContainsId(SkillExternalTargetScope.EnsureRuntimeId(single)))
                    {
                        ConsiderEntity(single, SkillPlayback.FindActor(single), 0, true);
                    }
                    return best.RuntimeId != 0 ? best.Entity : null;
                }

                var effectiveExternalPool = pool == CandidatePool.CastRoster
                    ? (enemyTag != null ? CandidatePool.SceneEnemies : CandidatePool.SceneAllEntities)
                    : pool;
                if (effectiveExternalPool != CandidatePool.SceneAllEntities && enemyTag == null) return null;
                var externalIds = externalScope.CollectRuntimeIds();
                for (int k = 0; k < externalIds.Count; k++)
                {
                    var entity = GameManager.GetEntityByRuntimeId(externalIds[k]);
                    if (entity == null) continue;
                    bool isSelf = selfId != 0 && externalIds[k] == selfId;
                    bool match = effectiveExternalPool switch
                    {
                        CandidatePool.SceneEnemies => !isSelf && entity.hasMatchingTag(enemyTag),
                        CandidatePool.SceneAlliesIncludeSelf => EnemyTag(entity) == enemyTag,
                        CandidatePool.SceneAlliesExcludeSelf => !isSelf && EnemyTag(entity) == enemyTag,
                        CandidatePool.SceneAllEntities => true,
                        _ => false
                    };
                    if (!match) continue;
                    int index = k;
                    if (roster != null && roster.Count > 0)
                    {
                        index = int.MaxValue;
                        for (int i = 0; i < roster.Count; i++)
                            if (roster[i]?.RuntimeId == externalIds[k]) { index = i; break; }
                    }
                    ConsiderEntity(entity, SkillPlayback.FindActor(entity), index, true);
                }
                return best.RuntimeId != 0 ? best.Entity : null;
            }

            if (pool != CandidatePool.CastRoster)
            {
                if (pool != CandidatePool.SceneAllEntities && enemyTag == null) return null;
                foreach (var actor in GameManager.GetEntityInstanceList())
                {
                    if (!actor || actor.mData == null) continue;
                    bool isSelf = selfId != 0 && actor.mData.RuntimeId == selfId;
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
                            if (roster[i]?.RuntimeId == actor.mData.RuntimeId) { index = i; break; }
                    ConsiderEntity(actor.mData, actor, index, false);
                }
            }
            else if (roster != null)
            {
                for (int i = 0; i < roster.Count; i++)
                {
                    var actor = SkillPlayback.FindActor(roster[i]);
                    ConsiderEntity(roster[i], actor, i, false);
                }
            }
            else
            {
                var actor = SkillPlayback.FindActor(single);
                ConsiderEntity(single, actor, 0, false);
            }
            return best.RuntimeId != 0 ? best.Entity : null;
        }

        private int Compare(TargetCandidate a, TargetCandidate b)
        {
            foreach (var priority in priorities)
            {
                if (priority == null) continue;
                int result = priority.Key(a).CompareTo(priority.Key(b));
                if (result != 0) return priority.SupportsDirection && priority.descending ? -result : result;
            }
            var entityA = a.Entity;
            var entityB = b.Entity;
            int byId = string.CompareOrdinal(entityA?.CombatRandomId, entityB?.CombatRandomId);
            return byId != 0 ? byId : a.encounterOrder.CompareTo(b.encounterOrder);
        }
    }
}
