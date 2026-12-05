using System;
using UnityEngine;

namespace SoftKitty
{
    public static class CombatPassiveEventBus
    {
        // Only synchronous calls inherit this scope. Delayed actions reconstruct it from their own graph state.
        internal static PassiveTriggerContext Current { get; private set; }
        private static ulong deferredDeath;
        internal readonly struct Scope : IDisposable
        {
            private readonly PassiveTriggerContext previous;
            private readonly ulong previousDeferred;
            private readonly bool active;
            internal Scope(PassiveTriggerContext next, ulong defer)
            {
                active = true;
                previous = Current;
                previousDeferred = deferredDeath;
                Current = next;
                deferredDeath = defer;
            }
            public void Dispose()
            {
                if (!active) return;
                Current = previous;
                deferredDeath = previousDeferred;
            }
        }

        internal static Scope Enter(in GraphRuntimeState state, ulong deferDeath = 0) => new Scope(Source(state), deferDeath);

        internal static PassiveTriggerContext Source(in GraphRuntimeState state)
        {
            var source = state.passiveContext.SourceOnly();
            source.SourceSnapshot = state.CasterSnapshot;
            if (source.SourceSkillInstanceId == 0 && state.RootState.RootInstance &&
                state.RootState.RootInstance.TryGetComponent<GraphInstance>(out var instance)) source.SetSource(instance.mGraph);
            source.IsDerivedFromPassive = state.RootState.isPassiveDerivedCast;
            source.PassiveChainDepth = state.RootState.passiveChainDepth;
            source.SourceCastVersion = state.sourceCastVersion;
            source.CombatEventSeed = (uint)state.EventKey.Key;
            return source;
        }

        internal static PassiveTriggerContext Create(PassiveTriggerEvent type, Entity subject, ulong other)
        {
            var source = Current;
            var actor = GameManager.FindEntityInstance(subject);
            return new PassiveTriggerContext {
                EventType = type, SubjectRuntimeId = subject.RegisteredId, CounterpartRuntimeId = other,
                SourcePassiveSlotId = source.SourcePassiveSlotId,
                SourceSnapshot = source.SourceSnapshot,
                EventPoint = actor ? actor.transform.position : subject.Position, HpRatio = HitReactionConditionAsset.HpRatio(subject),
                IsDerivedFromPassive = source.IsDerivedFromPassive, PassiveChainDepth = source.PassiveChainDepth,
                SourceCastVersion = source.SourceCastVersion, SourceSkillGuid = source.SourceSkillGuid, SourceSkillPath = source.SourceSkillPath,
                SourceSkillSourceId = source.SourceSkillSourceId, SourceSkillInstanceId = source.SourceSkillInstanceId,
                CombatEventSeed = (uint)new CombatRoll(source.CombatEventSeed != 0 ? source.CombatEventSeed : CombatRandom.Seed).With((uint)type).With(subject.CombatRandomId).Key
            };
        }

        internal static void NotifyBattleEnter(ulong owner, UnityEngine.SceneManagement.Scene scene)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            PassiveSkillRunner.OnBattleEnter(owner, scene);
        }

        public static void NotifySkillCast(Entity owner, Entity target, GraphObject graph, uint version)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (owner == null || owner.RegisteredId == 0) return;
            var c = Create(PassiveTriggerEvent.OnSkillCast, owner, target?.RegisteredId ?? 0);
            c.SetSource(graph);
            c.SourceCastVersion = version;
            PassiveSkillRunner.Dispatch(c);
        }

        internal static void NotifyCombatContact(in GraphRuntimeState state, ulong attacker, Entity victim, Vector3 point, int segment)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (victim == null) return;
            using var scope = Enter(state);
            var c = Create(PassiveTriggerEvent.OnCombatStage, victim, attacker);
            c.VictimRuntimeId = victim.RegisteredId;
            c.AttackerRuntimeId = attacker;
            c.IsContact = true;
            c.EventPoint = point;
            c.HitSegment = segment;
            PassiveSkillRunner.Dispatch(c);
        }

        internal static void NotifyCombatStage(in GraphRuntimeState state, ulong victimId, ulong attacker, int segment,
            HitReactionStageDispatch.Notice notice, string customTag = null)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            var victim = GameManager.GetEntityByRuntimeId(victimId);
            if (victim == null) return;
            using var scope = Enter(state);
            var c = Create(PassiveTriggerEvent.OnCombatStage, victim, attacker);
            c.VictimRuntimeId = victimId;
            c.AttackerRuntimeId = attacker;
            c.EventPoint = state.hitPoint ?? c.EventPoint;
            c.StageId = notice.stageId;
            c.CustomStageTag = customTag;
            c.StageTiming = notice.timing;
            c.RawDamage = notice.raw;
            c.Value = customTag != null || notice.timing is HitReactionSubTiming.HealthLost or HitReactionSubTiming.LethalHit or
                HitReactionSubTiming.ZeroHealthLoss ? notice.lost : notice.raw;
            c.ShieldAbsorbed = notice.absorbed;
            c.IsCritical = notice.critical;
            c.IsLethal = notice.lethal;
            c.HitSegment = segment;
            c.CombatEventSeed = (uint)new CombatRoll(c.CombatEventSeed).With(c.StageId).With((uint)c.StageTiming).With((uint)segment).Key;
            PassiveSkillRunner.Dispatch(c);
        }

        public static void NotifyAttributeChanged(Entity unit, string uid, float oldValue, float newValue, Entity changer)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (unit == null || unit.RegisteredId == 0 || oldValue == newValue) return;
            PassiveSkillRunner.RearmLatched();
            var c = Create(PassiveTriggerEvent.OnAttributeChanged, unit, changer?.RegisteredId ?? 0);
            c.AttributeUid = uid;
            c.Value = newValue - oldValue;
            PassiveSkillRunner.Dispatch(c);
            if (uid == "chp" && deferredDeath != unit.RegisteredId && oldValue > 0 && newValue <= 0)
                NotifyDeath(unit, c.CounterpartRuntimeId);
        }

        internal static void NotifyDeath(Entity victim, ulong killer)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (victim == null || victim.GetAttributeFloat("chp") > 0f) return;
            var c = Create(PassiveTriggerEvent.OnDeathOrKill, victim, killer);
            c.AttackerRuntimeId = killer;
            c.VictimRuntimeId = victim.RegisteredId;
            c.IsLethal = true;
            c.TargetSnapshot = SkillAttributeSnapshot.Capture(victim);
            PassiveSkillRunner.Dispatch(c, selfDeath: true);
            if (victim.GetAttributeFloat("chp") <= 0f) PassiveSkillRunner.Dispatch(c);
        }

        public static void NotifyBuffChanged(Entity unit, string uid, int layers, PassiveBuffChangeTiming timing, ulong caster,
            SkillAttributeSnapshot casterSnapshot = null) =>
            NotifyBuffChanged(unit, uid, layers, timing, caster, casterSnapshot, 0,
                timing == PassiveBuffChangeTiming.Removed ? PassiveBuffRemoveReasonFlags.Cleared : PassiveBuffRemoveReasonFlags.None);

        public static void NotifyBuffChanged(Entity unit, string uid, int layers, PassiveBuffChangeTiming timing, ulong caster,
            SkillAttributeSnapshot casterSnapshot, int removedLayers, PassiveBuffRemoveReasonFlags removeReason)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (unit == null || unit.RegisteredId == 0) return;
            var c = Create(PassiveTriggerEvent.OnBuffChanged, unit, caster);
            if (casterSnapshot != null) c.SourceSnapshot = casterSnapshot;
            PassiveSkillRunner.RearmLatched();
            c.BuffUid = uid;
            c.BuffLayers = layers;
            c.BuffRemovedLayers = Mathf.Max(0, removedLayers);
            c.BuffTiming = timing;
            c.BuffRemoveReason = removeReason;
            PassiveSkillRunner.Dispatch(c);
        }

        public static void NotifyUnitTagChanged(Entity unit, string storageKey, bool removed)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (unit == null || unit.RegisteredId == 0) return;
            var c = Create(PassiveTriggerEvent.OnUnitTagChanged, unit, 0);
            PassiveSkillRunner.RearmLatched();
            c.TagStorageKey = storageKey;
            c.BoolFlag = removed;
            PassiveSkillRunner.Dispatch(c);
        }

        public static void NotifyCustomEvent(Entity unit, string uid, float value, Entity other, bool flag)
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            if (unit == null || unit.RegisteredId == 0 || string.IsNullOrEmpty(uid)) return;
            var c = Create(PassiveTriggerEvent.OnCustomEvent, unit, other?.RegisteredId ?? 0);
            c.CustomEventUid = uid;
            c.Value = value;
            c.BoolFlag = flag;
            PassiveSkillRunner.Dispatch(c);
        }
    }
}
