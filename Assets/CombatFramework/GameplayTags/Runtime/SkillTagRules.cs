using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Taco.Gameplay;
using UnityEngine;

namespace SoftKitty
{
    public enum SkillTagLeaseKind
    {
        ActiveSkill = 0,
        PassiveEquip = 1,
        PassiveRun = 2,
        Buff = 3,
        HitReaction = 4
    }

    [Serializable]
    public sealed class SkillTagRuleSet
    {
        [Tooltip("自身标签（AbilityTags）：本项自身的分类标识标签，供其他项的 Cancel / Block 规则匹配，不会写入角色 Entity.Tags。")]
        public List<string> abilityTags = new List<string>();

        [Tooltip("启动必须标签（RequiredTags）：目标角色当前 Entity.Tags 中必须全部包含这些标签（持有子标签也可满足父标签要求）才允许启动或挂载。")]
        public List<string> requiredTags = new List<string>();

        [Tooltip("角色禁止/免疫标签（BlockedByTags）：目标角色当前 Entity.Tags 中持有任意一个这些标签（含子标签）时，禁止启动或免疫挂载。")]
        public List<string> blockedByTags = new List<string>();

        [Tooltip("激活期封锁标签（BlockAbilitiesWithTag）：本项处于激活/存续期间，封锁该角色启动或挂载自身标签（AbilityTags）命中此列表（含子标签）的项。")]
        public List<string> blockAbilitiesWithTag = new List<string>();

        [Tooltip("启动时取消标签（CancelAbilitiesWithTag）：本项确认启动或挂载瞬间，取消该角色身上所有正在运行且自身标签（AbilityTags）命中此列表（含子标签）的实例。")]
        public List<string> cancelAbilitiesWithTag = new List<string>();

        [Tooltip("激活期赋予标签（ActiveTags）：本项激活/存续期间自动向角色 Entity.Tags 添加的临时标签，结束时按引用计数自动回收，绝不误删角色固有标签。")]
        public List<string> activeTags = new List<string>();

        public bool HasAnyRule =>
            HasNonEmpty(abilityTags) ||
            HasNonEmpty(requiredTags) ||
            HasNonEmpty(blockedByTags) ||
            HasNonEmpty(blockAbilitiesWithTag) ||
            HasNonEmpty(cancelAbilitiesWithTag) ||
            HasNonEmpty(activeTags);

        public bool RequiresActiveLease =>
            HasNonEmpty(abilityTags) ||
            HasNonEmpty(blockAbilitiesWithTag) ||
            HasNonEmpty(activeTags);

        public SkillTagRuleSet Copy() => new SkillTagRuleSet
        {
            abilityTags = CloneList(abilityTags),
            requiredTags = CloneList(requiredTags),
            blockedByTags = CloneList(blockedByTags),
            blockAbilitiesWithTag = CloneList(blockAbilitiesWithTag),
            cancelAbilitiesWithTag = CloneList(cancelAbilitiesWithTag),
            activeTags = CloneList(activeTags)
        };

        private static List<string> CloneList(List<string> source) =>
            source == null ? new List<string>() : new List<string>(source);

        internal static bool HasNonEmpty(List<string> tags)
        {
            if (tags == null) return false;
            for (int i = 0; i < tags.Count; i++)
                if (!string.IsNullOrWhiteSpace(tags[i])) return true;
            return false;
        }
    }

    public static class SkillTagRuntime
    {
        private sealed class ActiveLease
        {
            public ulong leaseId;
            public SkillTagLeaseKind kind;
            public ulong handle;
            public uint castVersion;
            public uint sourceCastVersion;
            public bool cancelling;
            public bool released;
            public string[] abilityPaths;
            public string[] blockPaths;
            public string[] grantedKeys;
        }

        private sealed class EntityLedger
        {
            public readonly Dictionary<ulong, ActiveLease> leases = new Dictionary<ulong, ActiveLease>();
            public readonly Dictionary<string, int> scopedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly HashSet<string> baselineKeys = new HashSet<string>(StringComparer.Ordinal);
        }

        private sealed class ActiveCastLeaseTask : ISkillScheduledTask
        {
            private readonly Entity caster;
            private readonly ulong casterRuntimeId;
            private readonly ulong leaseId;
            private readonly uint castVersion;
            private readonly uint sourceCastVersion;
            private readonly bool manualDuration;
            private readonly double endTime;
            private bool timedPhaseDone;
            private bool finished;

            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; }
            public bool IsTimedWait => !timedPhaseDone;
            public double WakeTime => endTime;
            public ulong WakeSequence { get; }

            public ActiveCastLeaseTask(MonoBehaviour owner, Entity caster, ulong leaseId, uint castVersion,
                uint sourceCastVersion, double endTime, bool manualDuration)
            {
                Owner = owner;
                this.caster = caster;
                casterRuntimeId = caster != null ? caster.RuntimeId : 0UL;
                this.leaseId = leaseId;
                this.castVersion = castVersion;
                this.sourceCastVersion = sourceCastVersion;
                this.endTime = endTime;
                this.manualDuration = manualDuration;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = SkillScheduler.NextSequence();
            }

            public bool PreTick()
            {
                if (finished) return false;
                var unit = ResolveCaster();
                if (unit == null || unit.CastInterruptionVersion != castVersion || !IsLeaseAlive(unit, leaseId))
                {
                    ReleaseNow();
                    return false;
                }
                return true;
            }

            public bool Step()
            {
                if (!PreTick()) return false;
                if (CombatClock.Now() < endTime) return true;
                timedPhaseDone = true;

                var unit = ResolveCaster();
                if (!manualDuration && unit != null && HasActiveCastAnimation(unit, sourceCastVersion))
                    return true;

                ReleaseNow();
                return false;
            }

            public void OnDisposed() => ReleaseNow();

            private Entity ResolveCaster()
            {
                if (casterRuntimeId != 0)
                    return GameManager.GetEntityByRuntimeId(casterRuntimeId) ?? caster;
                return caster;
            }

            private void ReleaseNow()
            {
                if (finished) return;
                finished = true;
                var unit = ResolveCaster();
                if (unit != null) EndLease(unit, leaseId);
            }
        }

        private static ConditionalWeakTable<Entity, EntityLedger> ledgers = new ConditionalWeakTable<Entity, EntityLedger>();
        private static readonly Dictionary<ulong, Entity> trackedByRuntimeId = new Dictionary<ulong, Entity>();
        private static ulong nextLeaseId;
        private static bool exitSubscribed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            ledgers = new ConditionalWeakTable<Entity, EntityLedger>();
            trackedByRuntimeId.Clear();
            nextLeaseId = 0;
            exitSubscribed = false;
        }

        private static void EnsureExitHook()
        {
            if (exitSubscribed) return;
            exitSubscribed = true;
            GameManager.RuntimeEntityUnregistering -= OnEntityUnregistering;
            GameManager.RuntimeEntityUnregistering += OnEntityUnregistering;
        }

        private static void OnEntityUnregistering(ulong runtimeId, EntityComponent actor)
        {
            if (runtimeId == 0) return;
            var entity = GameManager.GetEntityByRuntimeId(runtimeId);
            if (entity == null && trackedByRuntimeId.TryGetValue(runtimeId, out var cached))
                entity = cached;
            trackedByRuntimeId.Remove(runtimeId);
            if (entity != null) ClearEntityLeases(entity, removeScopedTagsFromEntity: true);
        }

        private static ulong NextLeaseId()
        {
            if (unchecked(++nextLeaseId) == 0) ++nextLeaseId;
            return nextLeaseId;
        }

        internal static bool HasLedger(Entity unit) => unit != null && ledgers.TryGetValue(unit, out _);

        private static EntityLedger GetOrCreateLedger(Entity unit)
        {
            EnsureExitHook();
            if (!ledgers.TryGetValue(unit, out var ledger))
            {
                ledger = new EntityLedger();
                ledgers.Add(unit, ledger);
            }
            if (unit.RuntimeId != 0) trackedByRuntimeId[unit.RuntimeId] = unit;
            return ledger;
        }

        internal static int GetScopedCount(Entity unit, string storageKey)
        {
            if (unit == null || string.IsNullOrEmpty(storageKey)) return 0;
            return ledgers.TryGetValue(unit, out var ledger) && ledger.scopedCounts.TryGetValue(storageKey, out int count) ? count : 0;
        }

        internal static void SetBaselineTag(Entity unit, string storageKey, bool present)
        {
            if (unit == null || string.IsNullOrEmpty(storageKey)) return;
            if (!present && !ledgers.TryGetValue(unit, out _)) return;
            var ledger = GetOrCreateLedger(unit);
            if (present) ledger.baselineKeys.Add(storageKey);
            else ledger.baselineKeys.Remove(storageKey);
        }

        public static void ClearEntityLeases(Entity unit, bool removeScopedTagsFromEntity = true)
        {
            if (unit == null || !ledgers.TryGetValue(unit, out var ledger)) return;
            if (ledger.leases.Count > 0)
            {
                var ids = new List<ulong>(ledger.leases.Keys);
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!ledger.leases.TryGetValue(ids[i], out var lease)) continue;
                    ledger.leases.Remove(ids[i]);
                    lease.released = true;
                    if (removeScopedTagsFromEntity) ReleaseGrantedKeys(unit, ledger, lease.grantedKeys);
                }
            }
            ledger.leases.Clear();
            ledger.scopedCounts.Clear();
            ledger.baselineKeys.Clear();
            if (unit.RuntimeId != 0) trackedByRuntimeId.Remove(unit.RuntimeId);
        }

        public static void ResetAllForTesting()
        {
            var units = new List<Entity>(trackedByRuntimeId.Values);
            for (int i = 0; i < units.Count; i++)
                if (units[i] != null) ClearEntityLeases(units[i], removeScopedTagsFromEntity: true);
            trackedByRuntimeId.Clear();
            ledgers = new ConditionalWeakTable<Entity, EntityLedger>();
        }

        public static bool CanActivate(Entity unit, SkillTagRuleSet rules, int? ignoreBuffId = null)
        {
            if (unit == null) return false;
            if (rules == null) return true;

            var library = GameplayTagData.Shared;

            // 1. RequiredTags: every required tag must be satisfied by at least one held Entity.Tag (child satisfies parent).
            if (SkillTagRuleSet.HasNonEmpty(rules.requiredTags))
            {
                for (int i = 0; i < rules.requiredTags.Count; i++)
                {
                    string reqRaw = rules.requiredTags[i];
                    if (string.IsNullOrWhiteSpace(reqRaw)) continue;
                    if (!UnitHoldsTagOrChild(unit, library, reqRaw)) return false;
                }
            }

            // 2. BlockedByTags: if unit currently holds any tag at or below a blockedBy tag, block activation.
            if (SkillTagRuleSet.HasNonEmpty(rules.blockedByTags))
            {
                for (int i = 0; i < rules.blockedByTags.Count; i++)
                {
                    string forbidRaw = rules.blockedByTags[i];
                    if (string.IsNullOrWhiteSpace(forbidRaw)) continue;
                    if (UnitHoldsTagOrChild(unit, library, forbidRaw)) return false;
                }
            }

            // 3. BlockAbilitiesWithTag on currently active leases vs candidate's AbilityTags.
            if (SkillTagRuleSet.HasNonEmpty(rules.abilityTags) && ledgers.TryGetValue(unit, out var ledger) && ledger.leases.Count > 0)
            {
                for (int i = 0; i < rules.abilityTags.Count; i++)
                {
                    string ownPath = ResolveTagPath(library, rules.abilityTags[i]);
                    if (string.IsNullOrEmpty(ownPath)) continue;
                    foreach (var pair in ledger.leases)
                    {
                        var active = pair.Value;
                        if (active.released || active.blockPaths == null || active.blockPaths.Length == 0) continue;
                        if (ignoreBuffId.HasValue && active.kind == SkillTagLeaseKind.Buff && active.handle == (ulong)ignoreBuffId.Value)
                            continue;
                        for (int b = 0; b < active.blockPaths.Length; b++)
                        {
                            if (GameplayTagData.IsAtOrBelow(ownPath, active.blockPaths[b]))
                                return false;
                        }
                    }
                }
            }

            return true;
        }

        public static int CancelMatching(Entity unit, SkillTagRuleSet rules,
            int? excludeBuffId = null, ulong excludePassiveRunId = 0, ulong excludeHitReactionRunId = 0)
        {
            if (unit == null || rules == null || !SkillTagRuleSet.HasNonEmpty(rules.cancelAbilitiesWithTag)) return 0;
            if (!ledgers.TryGetValue(unit, out var ledger) || ledger.leases.Count == 0) return 0;

            var library = GameplayTagData.Shared;
            var cancelPaths = BuildTagPaths(library, rules.cancelAbilitiesWithTag);
            if (cancelPaths.Length == 0) return 0;

            List<ActiveLease> matched = null;
            foreach (var pair in ledger.leases)
            {
                var lease = pair.Value;
                if (lease.released || lease.cancelling || lease.kind == SkillTagLeaseKind.PassiveEquip) continue;
                if (excludeBuffId.HasValue && lease.kind == SkillTagLeaseKind.Buff && lease.handle == (ulong)excludeBuffId.Value) continue;
                if (excludePassiveRunId != 0 && lease.kind == SkillTagLeaseKind.PassiveRun && lease.handle == excludePassiveRunId) continue;
                if (excludeHitReactionRunId != 0 && lease.kind == SkillTagLeaseKind.HitReaction && lease.handle == excludeHitReactionRunId) continue;
                if (!MatchesAnyParent(lease.abilityPaths, cancelPaths)) continue;
                (matched ??= new List<ActiveLease>(4)).Add(lease);
            }

            if (matched == null) return 0;
            int cancelledCount = 0;
            for (int i = 0; i < matched.Count; i++)
            {
                var lease = matched[i];
                if (lease.released || lease.cancelling) continue;
                lease.cancelling = true;
                try
                {
                    cancelledCount++;
                    switch (lease.kind)
                    {
                        case SkillTagLeaseKind.ActiveSkill:
                            EndLease(unit, lease.leaseId);
                            if (unit.CastInterruptionVersion == lease.castVersion)
                                unit.InterruptCast();
                            break;

                        case SkillTagLeaseKind.PassiveRun:
                            EndLease(unit, lease.leaseId);
                            PassiveSkillRunner.CancelRun(lease.handle);
                            break;

                        case SkillTagLeaseKind.Buff:
                            unit.RemoveOverTimeEffect((int)lease.handle);
                            EndLease(unit, lease.leaseId);
                            break;

                        case SkillTagLeaseKind.HitReaction:
                            if (unit.RuntimeId != 0)
                                HitReactionRunner.Cancel(unit.RuntimeId, lease.handle, HitReactionEndReason.InterruptedByHigherReaction);
                            EndLease(unit, lease.leaseId);
                            break;
                    }
                }
                finally
                {
                    lease.cancelling = false;
                }
            }

            return cancelledCount;
        }

        public static ulong BeginActiveSkillLease(Entity caster, MonoBehaviour fallbackHost, GraphObject graph,
            uint castVersion, uint sourceCastVersion)
        {
            if (caster == null || graph == null || graph.tagRules == null || !graph.tagRules.RequiresActiveLease)
                return 0;

            var lease = CreateAndRegisterLease(caster, SkillTagLeaseKind.ActiveSkill, 0, graph.tagRules, null);
            lease.castVersion = castVersion;
            lease.sourceCastVersion = sourceCastVersion;

            var actor = caster.RuntimeId != 0 ? GameManager.FindEntityInstance(caster.RuntimeId) : null;
            MonoBehaviour scheduleOwner = actor ? (MonoBehaviour)actor : fallbackHost;
            float duration = graph.ResolveActiveCastDuration();
            double endTime = CombatClock.Now() + Mathf.Max(0f, duration);

            if (scheduleOwner && scheduleOwner.gameObject.activeInHierarchy)
            {
                SkillScheduler.EnqueueUpdateTask(new ActiveCastLeaseTask(
                    scheduleOwner, caster, lease.leaseId, castVersion, sourceCastVersion, endTime, graph.overrideActiveDuration));
            }
            else if (duration <= 0f)
            {
                EndLease(caster, lease.leaseId);
                return 0;
            }

            return lease.leaseId;
        }

        internal static void OnEntityCastInterrupted(Entity caster)
        {
            if (caster == null || !ledgers.TryGetValue(caster, out var ledger) || ledger.leases.Count == 0) return;
            List<ulong> toEnd = null;
            foreach (var pair in ledger.leases)
            {
                var lease = pair.Value;
                if (lease.kind == SkillTagLeaseKind.ActiveSkill && !lease.released && lease.castVersion != caster.CastInterruptionVersion)
                    (toEnd ??= new List<ulong>(2)).Add(pair.Key);
            }
            if (toEnd == null) return;
            for (int i = 0; i < toEnd.Count; i++)
                EndLease(caster, toEnd[i]);
        }

        public static ulong BeginPassiveEquipLease(Entity owner, ulong slotId, List<string> equippedActiveTags)
        {
            if (owner == null || slotId == 0 || !SkillTagRuleSet.HasNonEmpty(equippedActiveTags)) return 0;
            var rules = new SkillTagRuleSet { activeTags = equippedActiveTags };
            return CreateAndRegisterLease(owner, SkillTagLeaseKind.PassiveEquip, slotId, rules, null).leaseId;
        }

        public static void EndPassiveEquipLease(Entity owner, ulong slotId)
        {
            if (owner == null || slotId == 0) return;
            EndLeaseByKindAndHandle(owner, SkillTagLeaseKind.PassiveEquip, slotId);
        }

        public static ulong BeginPassiveRunLease(Entity owner, ulong runId, SkillTagRuleSet rules)
        {
            if (owner == null || runId == 0 || rules == null || !rules.RequiresActiveLease) return 0;
            return CreateAndRegisterLease(owner, SkillTagLeaseKind.PassiveRun, runId, rules, null).leaseId;
        }

        public static void EndPassiveRunLease(Entity owner, ulong runId)
        {
            if (owner == null || runId == 0) return;
            EndLeaseByKindAndHandle(owner, SkillTagLeaseKind.PassiveRun, runId);
        }

        public static ulong EnsureBuffLease(Entity target, int buffId, SkillTagRuleSet rules)
        {
            if (target == null || rules == null || !rules.RequiresActiveLease) return 0;
            if (ledgers.TryGetValue(target, out var ledger))
            {
                foreach (var pair in ledger.leases)
                {
                    if (pair.Value.kind == SkillTagLeaseKind.Buff && pair.Value.handle == (ulong)buffId && !pair.Value.released)
                        return pair.Key;
                }
            }
            return CreateAndRegisterLease(target, SkillTagLeaseKind.Buff, (ulong)buffId, rules, null).leaseId;
        }

        public static void EndBuffLease(Entity target, int buffId)
        {
            if (target == null) return;
            EndLeaseByKindAndHandle(target, SkillTagLeaseKind.Buff, (ulong)buffId);
        }

        public static ulong BeginHitReactionLease(Entity victim, ulong runId, SkillTagRuleSet rules, string legacyScopedTag)
        {
            bool hasLegacy = !string.IsNullOrWhiteSpace(legacyScopedTag);
            if (victim == null || runId == 0 || ((rules == null || !rules.RequiresActiveLease) && !hasLegacy)) return 0;
            return CreateAndRegisterLease(victim, SkillTagLeaseKind.HitReaction, runId, rules, legacyScopedTag).leaseId;
        }

        public static void EndHitReactionLease(ulong victimRuntimeId, ulong runId)
        {
            if (victimRuntimeId == 0 || runId == 0) return;
            var victim = GameManager.GetEntityByRuntimeId(victimRuntimeId);
            if (victim == null && trackedByRuntimeId.TryGetValue(victimRuntimeId, out var cached))
                victim = cached;
            if (victim != null) EndLeaseByKindAndHandle(victim, SkillTagLeaseKind.HitReaction, runId);
        }

        public static void EndLease(Entity unit, ulong leaseId)
        {
            if (unit == null || leaseId == 0 || !ledgers.TryGetValue(unit, out var ledger)) return;
            if (!ledger.leases.TryGetValue(leaseId, out var lease)) return;
            ledger.leases.Remove(leaseId);
            if (lease.released) return;
            lease.released = true;
            ReleaseGrantedKeys(unit, ledger, lease.grantedKeys);
        }

        private static bool IsLeaseAlive(Entity unit, ulong leaseId) =>
            unit != null && leaseId != 0 && ledgers.TryGetValue(unit, out var ledger) && ledger.leases.ContainsKey(leaseId);

        private static void EndLeaseByKindAndHandle(Entity unit, SkillTagLeaseKind kind, ulong handle)
        {
            if (!ledgers.TryGetValue(unit, out var ledger) || ledger.leases.Count == 0) return;
            ulong found = 0;
            foreach (var pair in ledger.leases)
            {
                if (pair.Value.kind == kind && pair.Value.handle == handle)
                {
                    found = pair.Key;
                    break;
                }
            }
            if (found != 0) EndLease(unit, found);
        }

        private static ActiveLease CreateAndRegisterLease(Entity unit, SkillTagLeaseKind kind, ulong handle,
            SkillTagRuleSet rules, string extraActiveTag)
        {
            var library = GameplayTagData.Shared;
            var ledger = GetOrCreateLedger(unit);
            var grantedKeys = BuildGrantedStorageKeys(library, rules?.activeTags, extraActiveTag);
            var lease = new ActiveLease
            {
                leaseId = NextLeaseId(),
                kind = kind,
                handle = handle,
                abilityPaths = BuildTagPaths(library, rules?.abilityTags),
                blockPaths = BuildTagPaths(library, rules?.blockAbilitiesWithTag),
                grantedKeys = grantedKeys
            };
            ledger.leases.Add(lease.leaseId, lease);
            AcquireGrantedKeys(unit, ledger, grantedKeys);
            return lease;
        }

        private static void AcquireGrantedKeys(Entity unit, EntityLedger ledger, string[] keys)
        {
            if (keys == null || keys.Length == 0) return;
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                if (string.IsNullOrEmpty(key)) continue;
                ledger.scopedCounts.TryGetValue(key, out int current);
                if (current == 0)
                {
                    if (unit.hasMatchingTag(key))
                        ledger.baselineKeys.Add(key);
                    else
                        UnitGameplayTags.AddScopedSlot(unit, key);
                }
                ledger.scopedCounts[key] = current + 1;
            }
        }

        private static void ReleaseGrantedKeys(Entity unit, EntityLedger ledger, string[] keys)
        {
            if (keys == null || keys.Length == 0) return;
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                if (string.IsNullOrEmpty(key) || !ledger.scopedCounts.TryGetValue(key, out int current)) continue;
                if (current > 1)
                {
                    ledger.scopedCounts[key] = current - 1;
                    continue;
                }
                ledger.scopedCounts.Remove(key);
                if (!ledger.baselineKeys.Contains(key))
                    UnitGameplayTags.RemoveScopedSlot(unit, key);
            }
        }

        private static bool HasActiveCastAnimation(Entity caster, uint sourceCastVersion)
        {
            if (caster == null || caster.RuntimeId == 0) return false;
            var actor = GameManager.FindEntityInstance(caster.RuntimeId);
            return actor && actor.HasActiveCastAnimation(sourceCastVersion);
        }

        private static bool MatchesAnyParent(string[] candidatePaths, string[] parentPaths)
        {
            if (candidatePaths == null || candidatePaths.Length == 0 || parentPaths == null || parentPaths.Length == 0)
                return false;
            for (int i = 0; i < candidatePaths.Length; i++)
            {
                string candidate = candidatePaths[i];
                for (int j = 0; j < parentPaths.Length; j++)
                {
                    if (GameplayTagData.IsAtOrBelow(candidate, parentPaths[j]))
                        return true;
                }
            }
            return false;
        }

        private static bool UnitHoldsTagOrChild(Entity unit, GameplayTagData library, string rawTag)
        {
            var wanted = ResolveDefinition(library, rawTag);
            string wantedPath = wanted != null ? wanted.Name : rawTag?.Trim();
            if (string.IsNullOrEmpty(wantedPath)) return true;

            if (wanted != null && unit.hasMatchingTag(wanted.StorageKey)) return true;
            if (wanted == null && unit.hasMatchingTag(wantedPath)) return true;

            for (int i = 0; i < unit.Tags.Count; i++)
            {
                string key = unit.Tags[i];
                if (string.IsNullOrEmpty(key) || UnitGameplayTags.IsVacant(key)) continue;
                var heldDef = library != null ? library.FromStorage(key) : null;
                string heldPath = heldDef != null ? heldDef.Name : key;
                if (GameplayTagData.IsAtOrBelow(heldPath, wantedPath))
                    return true;
            }
            return false;
        }

        internal static GameplayTagInfo ResolveDefinition(GameplayTagData library, string raw)
        {
            if (library == null || string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            var info = library.Find(trimmed) ?? library.FromStorage(trimmed);
            if (info != null) return info;
            var defs = library.Definitions;
            for (int i = 0; i < defs.Count; i++)
                if (string.Equals(defs[i].Name, trimmed, StringComparison.Ordinal))
                    return defs[i];
            return null;
        }

        private static string ResolveTagPath(GameplayTagData library, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var info = ResolveDefinition(library, raw);
            return info != null ? info.Name : raw.Trim();
        }

        private static string ResolveStorageKey(GameplayTagData library, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var info = ResolveDefinition(library, raw);
            return info != null ? info.StorageKey : raw.Trim();
        }

        private static string[] BuildTagPaths(GameplayTagData library, List<string> rawList)
        {
            if (!SkillTagRuleSet.HasNonEmpty(rawList)) return Array.Empty<string>();
            var set = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>(rawList.Count);
            for (int i = 0; i < rawList.Count; i++)
            {
                string path = ResolveTagPath(library, rawList[i]);
                if (!string.IsNullOrEmpty(path) && set.Add(path))
                    list.Add(path);
            }
            return list.Count == 0 ? Array.Empty<string>() : list.ToArray();
        }

        private static string[] BuildGrantedStorageKeys(GameplayTagData library, List<string> activeTags, string extraTag)
        {
            bool hasList = SkillTagRuleSet.HasNonEmpty(activeTags);
            bool hasExtra = !string.IsNullOrWhiteSpace(extraTag);
            if (!hasList && !hasExtra) return Array.Empty<string>();

            var set = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>((activeTags?.Count ?? 0) + (hasExtra ? 1 : 0));
            if (hasList)
            {
                for (int i = 0; i < activeTags.Count; i++)
                {
                    string key = ResolveStorageKey(library, activeTags[i]);
                    if (!string.IsNullOrEmpty(key) && set.Add(key))
                        list.Add(key);
                }
            }
            if (hasExtra)
            {
                string key = ResolveStorageKey(library, extraTag);
                if (!string.IsNullOrEmpty(key) && set.Add(key))
                    list.Add(key);
            }
            return list.Count == 0 ? Array.Empty<string>() : list.ToArray();
        }
    }
}
