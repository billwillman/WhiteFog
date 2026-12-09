using Taco.Gameplay;

namespace SoftKitty
{
    internal static class PassiveEventMatch
    {
        private static PassiveActorScopeFlags Relation(Entity owner, ulong other)
        {
            if (other == 0) return PassiveActorScopeFlags.None;
            if (owner.RuntimeId == other) return PassiveActorScopeFlags.Self;
            var unit = GameManager.GetEntityByRuntimeId(other);
            string enemy = SkillTargetSelection.EnemyTag(owner);
            if (unit == null || enemy == null) return PassiveActorScopeFlags.None;
            if (unit.hasMatchingTag(enemy)) return PassiveActorScopeFlags.Enemy;
            return SkillTargetSelection.EnemyTag(unit) == enemy ? PassiveActorScopeFlags.Ally : PassiveActorScopeFlags.None;
        }

        internal static bool Matches(PassiveTriggerEntrySettings entry, Entity owner, in PassiveTriggerContext c, out ulong target)
        {
            target = c.SubjectRuntimeId;
            var subject = Relation(owner, c.SubjectRuntimeId);
            switch (entry.eventType)
            {
                case PassiveTriggerEvent.OnCombatStage:
                    if (entry.stageMode == PassiveStageMode.Contact && !c.IsContact) return false;
                    if (entry.stageMode == PassiveStageMode.CustomStageTag &&
                        (string.IsNullOrEmpty(c.CustomStageTag) || c.CustomStageTag != entry.customStageTag)) return false;
                    if (entry.stageMode == PassiveStageMode.DamageFlowStage && (c.IsContact || c.CustomStageTag != null ||
                        entry.stageTiming != c.StageTiming || (string.IsNullOrEmpty(entry.stageId) ?
                        c.StageTiming != HitReactionSubTiming.HealthLost : c.StageId != entry.stageId))) return false;
                    switch (entry.stagePerspective)
                    {
                        case PassiveStagePerspective.AttackerSelf:
                        case PassiveStagePerspective.AttackerAlly:
                            if (c.IsDerivedFromPassive && !(entry.overrideDerivedDamageRule ? entry.allowDerivedDamageTrigger :
                                !GameSkillPaths.BlockPassiveDamageSelfTriggerByDefault)) return false;
                            target = c.VictimRuntimeId;
                            return Relation(owner, c.AttackerRuntimeId) == (entry.stagePerspective == PassiveStagePerspective.AttackerSelf ?
                                PassiveActorScopeFlags.Self : PassiveActorScopeFlags.Ally);
                        case PassiveStagePerspective.VictimSelf:
                            target = c.AttackerRuntimeId;
                            return c.VictimRuntimeId == owner.RuntimeId;
                        default:
                            target = entry.allyVictimTargetMode == PassiveTargetBindingMode.Attacker ? c.AttackerRuntimeId : c.VictimRuntimeId;
                            return subject == PassiveActorScopeFlags.Ally ||
                                entry.stagePerspective == PassiveStagePerspective.VictimAnyAlly && subject == PassiveActorScopeFlags.Self;
                    }
                case PassiveTriggerEvent.OnBattleEnter:
                case PassiveTriggerEvent.OnPeriodicTimer:
                    target = c.CounterpartRuntimeId;
                    return subject == PassiveActorScopeFlags.Self;
                case PassiveTriggerEvent.OnSkillCast:
                    if (subject == PassiveActorScopeFlags.Self || entry.otherCastTargetMode == PassiveTargetBindingMode.CastPrimaryTarget)
                        target = c.CounterpartRuntimeId;
                    return (subject & entry.castScope) != 0;
                case PassiveTriggerEvent.OnAttributeChanged:
                    if (subject == PassiveActorScopeFlags.Self) target = c.CounterpartRuntimeId;
                    return (subject & entry.attributeScope) != 0 && entry.attributeUid == c.AttributeUid &&
                        (entry.changeDirection == PassiveValueChangeDirection.Any ||
                         (entry.changeDirection == PassiveValueChangeDirection.Decrease) == (c.Value < 0f));
                case PassiveTriggerEvent.OnBuffChanged:
                    return (subject & entry.buffScope) != 0 && (string.IsNullOrEmpty(entry.buffUid) || entry.buffUid == c.BuffUid) &&
                        entry.buffTiming == c.BuffTiming &&
                        (entry.buffTiming != PassiveBuffChangeTiming.Removed || ((entry.buffRemoveReasons & PassiveBuffRemoveReasonFlags.All) & c.BuffRemoveReason) != 0);
                case PassiveTriggerEvent.OnUnitTagChanged:
                    return (subject & entry.tagScope) != 0 && entry.onTagRemoved == c.BoolFlag &&
                        MatchesUnitTagChange(entry.unitTagGuid, c.TagStorageKey, entry.unitTagExactMatchOnly, GameplayTagData.Shared);
                case PassiveTriggerEvent.OnCustomEvent:
                    target = c.CounterpartRuntimeId;
                    return !string.IsNullOrEmpty(entry.customEventUid) && entry.customEventUid == c.CustomEventUid &&
                        (subject == PassiveActorScopeFlags.Self || entry.acceptSameCampBroadcast && subject == PassiveActorScopeFlags.Ally);
                case PassiveTriggerEvent.OnDeathOrKill:
                    if (entry.deathScope == PassiveDeathScope.SelfLethalOrDeath || entry.deathScope == PassiveDeathScope.AllyDeath)
                    {
                        if (entry.deathTargetMode == PassiveTargetBindingMode.Attacker) target = c.AttackerRuntimeId;
                        return subject == (entry.deathScope == PassiveDeathScope.AllyDeath ? PassiveActorScopeFlags.Ally : PassiveActorScopeFlags.Self);
                    }
                    return subject == PassiveActorScopeFlags.Enemy && (entry.deathScope == PassiveDeathScope.AnyEnemyDeath ||
                        Relation(owner, c.AttackerRuntimeId) == (entry.deathScope == PassiveDeathScope.SelfKillEnemy ?
                        PassiveActorScopeFlags.Self : PassiveActorScopeFlags.Ally));
                default: return false;
            }
        }

        internal static bool MatchesUnitTagChange(
            string watchedGuidOrKey,
            string changedStorageKey,
            bool exactMatchOnly,
            GameplayTagData library)
        {
            if (string.IsNullOrEmpty(watchedGuidOrKey)) return true;
            if (string.IsNullOrEmpty(changedStorageKey)) return false;
            if (watchedGuidOrKey == changedStorageKey) return true;

            var wanted = library ? (library.Find(watchedGuidOrKey) ?? library.FromStorage(watchedGuidOrKey)) : null;
            if (wanted != null && wanted.StorageKey == changedStorageKey) return true;
            if (exactMatchOnly || wanted == null || !library) return false;

            var changed = library.FromStorage(changedStorageKey) ?? library.Find(changedStorageKey);
            return changed != null && GameplayTagData.IsAtOrBelow(changed.Name, wanted.Name);
        }
    }
}
