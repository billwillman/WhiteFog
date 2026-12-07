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
        private SkillTargetRoster(ulong[] runtimeIds) => ids = runtimeIds;
        private SkillTargetRoster(IReadOnlyList<Entity> targets)
        {
            ids = new ulong[targets.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = targets[i]?.RuntimeId ?? 0;
        }

        internal static SkillTargetRoster Capture(IReadOnlyList<Entity> targets) =>
            targets == null ? null : targets as SkillTargetRoster ?? new SkillTargetRoster(targets);
        internal static SkillTargetRoster CaptureIds(IReadOnlyList<ulong> runtimeIds)
        {
            if (runtimeIds == null) return null;
            var copy = new ulong[runtimeIds.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = runtimeIds[i];
            return new SkillTargetRoster(copy);
        }
        internal ulong IdAt(int index) => ids[index];
        internal bool ContainsId(ulong runtimeId)
        {
            if (runtimeId == 0) return false;
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] == runtimeId) return true;
            return false;
        }
        public int Count => ids.Length;
        public Entity this[int index] => GameManager.GetEntityByRuntimeId(ids[index]);
        public IEnumerator<Entity> GetEnumerator()
        {
            for (int i = 0; i < ids.Length; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// 外部传入目标的附加描述信息（纯值类型/标识，不持有 Entity 引用）。
    /// </summary>
    public readonly struct SkillExternalTargetInfo
    {
        public readonly int ExternalIndex;
        public readonly int GroupOrCampId;
        public readonly int SlotIndex;
        public readonly string Tag;
        public readonly float CustomValue;

        public SkillExternalTargetInfo(int externalIndex, int groupOrCampId = 0, int slotIndex = -1, string tag = null, float customValue = 0f)
        {
            ExternalIndex = externalIndex;
            GroupOrCampId = groupOrCampId;
            SlotIndex = slotIndex;
            Tag = tag;
            CustomValue = customValue;
        }
    }

    /// <summary>
    /// 外部战斗/逻辑模块向技能系统提供候选目标总范围的接口。
    /// 外部模块实现此接口并传给技能系统即可，无需负责分配 Entity.RuntimeId；
    /// 技能系统读取目标时会自动为尚未分配 RuntimeId 的 Entity 分配并登记 RuntimeId。
    /// 未传入此接口（为 null）时，技能系统自动走默认逻辑（在当前场景实体中选取）。
    /// </summary>
    public interface ISkillExternalTargetProvider
    {
        int TargetCount { get; }
        Entity GetTarget(int index);
        bool TryGetTargetInfo(int index, Entity target, out SkillExternalTargetInfo info);
    }

    /// <summary>
    /// 外部目标列表的默认轻量包装器（内部仅保存 ulong RuntimeId 与值信息，不延长 Entity 生命周期）。
    /// </summary>
    public sealed class SkillExternalTargetList : ISkillExternalTargetProvider
    {
        private readonly ulong[] runtimeIds;
        private readonly SkillExternalTargetInfo[] infos;

        public SkillExternalTargetList(IReadOnlyList<Entity> targets, IReadOnlyList<SkillExternalTargetInfo> targetInfos = null)
        {
            if (targets == null || targets.Count == 0)
            {
                runtimeIds = System.Array.Empty<ulong>();
                infos = System.Array.Empty<SkillExternalTargetInfo>();
                return;
            }
            var ids = new List<ulong>(targets.Count);
            var meta = new List<SkillExternalTargetInfo>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                var entity = targets[i];
                if (entity == null) continue;
                ulong id = SkillExternalTargetScope.EnsureRuntimeId(entity);
                if (id == 0) continue;
                ids.Add(id);
                meta.Add(targetInfos != null && i < targetInfos.Count ? targetInfos[i] : new SkillExternalTargetInfo(i));
            }
            runtimeIds = ids.ToArray();
            infos = meta.ToArray();
        }

        public int TargetCount => runtimeIds.Length;
        public Entity GetTarget(int index) => index >= 0 && index < runtimeIds.Length ? GameManager.GetEntityByRuntimeId(runtimeIds[index]) : null;
        public bool TryGetTargetInfo(int index, Entity target, out SkillExternalTargetInfo info)
        {
            if (index >= 0 && index < infos.Length)
            {
                info = infos[index];
                return true;
            }
            info = default;
            return false;
        }
    }

    internal sealed class SkillExternalTargetScope
    {
        internal readonly ISkillExternalTargetProvider Provider;

        private SkillExternalTargetScope(ISkillExternalTargetProvider provider) => Provider = provider;

        internal static ulong EnsureRuntimeId(Entity entity)
        {
            if (entity == null) return 0;
            ulong id = entity.RegisteredId;
            if (id == 0) return entity.RuntimeId;
            if (GameManager.GetEntityByRuntimeId(id) == entity) return id;
            return entity.AvailableForInteraction ? entity.RegisterForScene() : id;
        }

        internal static SkillExternalTargetScope From(ISkillExternalTargetProvider provider, Entity dealer = null)
        {
            if (dealer != null) EnsureRuntimeId(dealer);
            if (provider == null) return null;
            int total = provider.TargetCount;
            for (int i = 0; i < total; i++)
            {
                var entity = provider.GetTarget(i);
                if (entity != null) EnsureRuntimeId(entity);
            }
            return new SkillExternalTargetScope(provider);
        }

        internal int Count
        {
            get
            {
                if (Provider == null) return 0;
                int valid = 0;
                int raw = Provider.TargetCount;
                var seen = new HashSet<ulong>();
                for (int i = 0; i < raw; i++)
                {
                    var entity = Provider.GetTarget(i);
                    if (entity == null) continue;
                    ulong id = EnsureRuntimeId(entity);
                    if (id != 0 && GameManager.GetEntityByRuntimeId(id) == entity && seen.Add(id))
                        valid++;
                }
                return valid;
            }
        }

        internal List<ulong> CollectRuntimeIds()
        {
            var result = new List<ulong>();
            if (Provider == null) return result;
            int raw = Provider.TargetCount;
            var seen = new HashSet<ulong>();
            for (int i = 0; i < raw; i++)
            {
                var entity = Provider.GetTarget(i);
                if (entity == null) continue;
                ulong id = EnsureRuntimeId(entity);
                if (id != 0 && GameManager.GetEntityByRuntimeId(id) == entity && seen.Add(id))
                    result.Add(id);
            }
            return result;
        }

        internal bool ContainsId(ulong runtimeId)
        {
            if (runtimeId == 0 || Provider == null) return false;
            int raw = Provider.TargetCount;
            for (int i = 0; i < raw; i++)
            {
                var entity = Provider.GetTarget(i);
                if (entity != null && EnsureRuntimeId(entity) == runtimeId)
                    return true;
            }
            return false;
        }

        internal bool TryGetInfo(ulong runtimeId, out SkillExternalTargetInfo info)
        {
            info = default;
            if (runtimeId == 0 || Provider == null) return false;
            int raw = Provider.TargetCount;
            for (int i = 0; i < raw; i++)
            {
                var entity = Provider.GetTarget(i);
                if (entity == null || EnsureRuntimeId(entity) != runtimeId) continue;
                if (Provider.TryGetTargetInfo(i, entity, out info)) return true;
                info = new SkillExternalTargetInfo(i);
                return true;
            }
            return false;
        }
    }

    // Resolve once before entry conditions. The workbench validates and observes the same actors that the cast uses.
    public readonly struct SkillCastTargets
    {
        public readonly GraphObject Skill;
        public readonly ulong DealerId, PrimaryId;
        public Entity Dealer => GameManager.GetEntityByRuntimeId(DealerId);
        public Entity Primary => GameManager.GetEntityByRuntimeId(PrimaryId);
        public readonly IReadOnlyList<Entity> Ordered;
        public readonly float PrimaryDistance;
        public readonly float[] Distances;
        internal readonly SkillExternalTargetScope ExternalTargets;
        public bool HasExternalTargets => ExternalTargets != null;
        public int ExternalTargetCount => ExternalTargets?.Count ?? 0;

        public bool TryGetExternalTargetInfo(Entity target, out SkillExternalTargetInfo info) =>
            TryGetExternalTargetInfo(target != null ? SkillExternalTargetScope.EnsureRuntimeId(target) : 0, out info);

        public bool TryGetExternalTargetInfo(ulong runtimeId, out SkillExternalTargetInfo info)
        {
            if (ExternalTargets != null) return ExternalTargets.TryGetInfo(runtimeId, out info);
            info = default;
            return false;
        }

        private SkillCastTargets(GraphObject skill, ulong dealerId, ulong primaryId, SkillTargetRoster ordered,
            float primaryDistance, float[] distances, SkillExternalTargetScope externalTargets = null)
        {
            Skill = skill;
            DealerId = dealerId;
            PrimaryId = primaryId;
            Ordered = ordered;
            PrimaryDistance = primaryDistance;
            Distances = distances;
            ExternalTargets = externalTargets;
        }

        internal static float ComputeActorDistance(ulong fromId, ulong toId)
        {
            if (fromId == 0 || toId == 0) return -1f;
            var a = GameManager.GetEntityByRuntimeId(fromId);
            var b = GameManager.GetEntityByRuntimeId(toId);
            if (a == null || b == null) return -1f;
            var actorA = SkillPlayback.FindActor(a);
            var actorB = SkillPlayback.FindActor(b);
            Vector3 posA = actorA ? actorA.transform.position : a.Position;
            Vector3 posB = actorB ? actorB.transform.position : b.Position;
            return Vector3.Distance(posA, posB);
        }

        internal static SkillCastTargets Direct(GraphObject skill, Entity dealer, Entity target, SkillExternalTargetScope externalScope = null)
        {
            if (!skill || dealer == null) return default;
            ulong dealerId = SkillExternalTargetScope.EnsureRuntimeId(dealer);
            if (skill.castWithoutTarget)
                return new SkillCastTargets(skill, dealerId, 0, SkillTargetRoster.CaptureIds(System.Array.Empty<ulong>()), -1f, System.Array.Empty<float>(), externalScope);
            if (target != null && (externalScope == null || externalScope.ContainsId(SkillExternalTargetScope.EnsureRuntimeId(target))))
            {
                ulong targetId = SkillExternalTargetScope.EnsureRuntimeId(target);
                float dist = ComputeActorDistance(dealerId, targetId);
                return new SkillCastTargets(skill, dealerId, targetId, SkillTargetRoster.CaptureIds(new[] { targetId }), dist, new[] { dist }, externalScope);
            }
            return ResolveCore(skill, dealer, null, null, externalScope);
        }

        public static SkillCastTargets ResolveFromProvider(GraphObject skill, Entity dealer, ISkillExternalTargetProvider externalTargets) =>
            ResolveCore(skill, dealer, null, null, SkillExternalTargetScope.From(externalTargets, dealer));

        public static SkillCastTargets ResolveWithExternalTargets(GraphObject skill, Entity dealer, IReadOnlyList<Entity> externalTargets) =>
            ResolveFromProvider(skill, dealer, externalTargets != null ? new SkillExternalTargetList(externalTargets) : null);

        public static SkillCastTargets Resolve(GraphObject skill, Entity dealer, Entity supplied, IReadOnlyList<Entity> additional = null,
            ISkillExternalTargetProvider externalTargets = null) =>
            ResolveCore(skill, dealer, supplied, additional, SkillExternalTargetScope.From(externalTargets, dealer));

        private static SkillCastTargets ResolveCore(GraphObject skill, Entity dealer, Entity supplied, IReadOnlyList<Entity> additional,
            SkillExternalTargetScope externalScope)
        {
            if (!skill || dealer == null) return default;
            ulong dealerId = SkillExternalTargetScope.EnsureRuntimeId(dealer);
            if (skill.castWithoutTarget)
                return new SkillCastTargets(skill, dealerId, 0, SkillTargetRoster.CaptureIds(System.Array.Empty<ulong>()), -1f, System.Array.Empty<float>(), externalScope);
            var rule = skill.CastSelection;
            if (rule == null) return default;
            var roster = new List<Entity>();
            if (supplied != null) roster.Add(supplied);
            if (additional != null)
                foreach (var candidate in additional)
                    if (candidate != null && !roster.Contains(candidate)) roster.Add(candidate);
            int limit = (skill.useLocalCastRule || skill.primaryTargetRule) && rule.unlimitedTargets ? int.MaxValue : skill.CastTargetLimit;
            var candidates = rule.PickCandidatesForCast(dealer, roster, limit, externalScope);
            if (candidates == null || candidates.Count == 0) return default;
            var ids = new ulong[candidates.Count];
            var distances = new float[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                ids[i] = candidates[i].RuntimeId;
                distances[i] = candidates[i].Distance;
            }
            return new SkillCastTargets(skill, dealerId, ids[0], SkillTargetRoster.CaptureIds(ids), distances[0], distances, externalScope);
        }
    }
}
