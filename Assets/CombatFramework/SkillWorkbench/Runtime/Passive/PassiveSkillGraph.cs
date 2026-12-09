using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    public enum PassiveTriggerEvent
    {
        [InspectorName("命中 / 受击结算步骤")] OnCombatStage = 0,
        [InspectorName("主动出招时")] OnSkillCast = 1,
        [InspectorName("进入战斗 / 登场时")] OnBattleEnter = 2,
        [InspectorName("独立周期计时")] OnPeriodicTimer = 3,
        [InspectorName("生命 / 属性变化时")] OnAttributeChanged = 4,
        [InspectorName("Buff 状态变化时")] OnBuffChanged = 5,
        [InspectorName("Unit 标签增删时")] OnUnitTagChanged = 6,
        [InspectorName("单位阵亡 / 击杀时")] OnDeathOrKill = 7,
        [InspectorName("监听自定义事件")] OnCustomEvent = 8
    }
    public enum PassiveStagePerspective { AttackerSelf, AttackerAlly, VictimSelf, VictimOtherAlly, VictimAnyAlly }
    public enum PassiveStageMode { DamageFlowStage, Contact, CustomStageTag }
    public enum PassiveTargetBindingMode { Default, DamagedAlly, Attacker, CastActor, CastPrimaryTarget }
    [Flags] public enum PassiveActorScopeFlags { None = 0, Self = 1, Ally = 2, Enemy = 4 }
    public enum PassiveValueChangeDirection { Any, Decrease, Increase }
    public enum PassiveBuffChangeTiming { AddedOrRefreshed, LayerChanged, Removed }
    [Flags]
    public enum PassiveBuffRemoveReasonFlags
    {
        None = 0,
        Expired = 1 << 0,
        Dispelled = 1 << 1,
        Cleared = 1 << 2,
        All = Expired | Dispelled | Cleared
    }
    public enum PassiveDeathScope { SelfKillEnemy, AllyKillEnemy, AnyEnemyDeath, AllyDeath, SelfLethalOrDeath }
    public enum PassiveConcurrencyMode { AllowConcurrent, IgnoreWhileRunning, RestartCurrent }

    [Serializable]
    public sealed class PassiveTriggerEntrySettings
    {
        public PassiveTriggerEvent eventType = PassiveTriggerEvent.OnCombatStage;
        public PassiveStagePerspective stagePerspective = PassiveStagePerspective.AttackerSelf;
        public PassiveStageMode stageMode = PassiveStageMode.DamageFlowStage;
        public SkillDamageFlow referenceDamageFlow;
#if UNITY_EDITOR
        public SkillDamageFlow ReferenceDamageFlow => referenceDamageFlow ? referenceDamageFlow : GameSkillPaths.Current?.defaultDamageFlow;
#endif
        public string stageId = "";
        public HitReactionSubTiming stageTiming = HitReactionSubTiming.HealthLost;
        public string customStageTag = "";
        public PassiveTargetBindingMode allyVictimTargetMode = PassiveTargetBindingMode.DamagedAlly;
        public bool overrideDerivedDamageRule, allowDerivedDamageTrigger;
        public PassiveActorScopeFlags castScope = PassiveActorScopeFlags.Self;
        public PassiveTargetBindingMode otherCastTargetMode = PassiveTargetBindingMode.CastActor;
        [Min(0)] public float battleEnterDelay;
        [Min(.05f)] public float periodicInterval = 1f;
        public PassiveActorScopeFlags attributeScope = PassiveActorScopeFlags.Self;
        public string attributeUid = "chp";
        public PassiveValueChangeDirection changeDirection = PassiveValueChangeDirection.Decrease;
        public PassiveActorScopeFlags buffScope = PassiveActorScopeFlags.Self;
        public string buffUid = "";
        public PassiveBuffChangeTiming buffTiming;
        public PassiveBuffRemoveReasonFlags buffRemoveReasons = PassiveBuffRemoveReasonFlags.All;
        public PassiveActorScopeFlags tagScope = PassiveActorScopeFlags.Self;
        public string unitTagGuid = "";
        [Tooltip("false（默认）= 包含子标签（监听父标签时，子标签增删同样触发）；true = 仅精确匹配当前所选标签本身。")]
        public bool unitTagExactMatchOnly;
        public bool onTagRemoved;
        public PassiveDeathScope deathScope;
        public PassiveTargetBindingMode deathTargetMode;
        public string customEventUid = "";
        public bool acceptSameCampBroadcast;
        public int priority;
        [Min(1)] public int triggerEveryN = 1;
        [Range(0, 1)] public float procChance = 1f;
        [Min(0)] public float cooldownSeconds, perTargetCooldownSeconds;
        [Min(0)] public int maxTriggersPerCast, maxTriggersPerBattle;
        public PassiveConcurrencyMode concurrencyMode;
        public PassiveConditionAssetBase conditionAsset;
        [Tooltip("装备期常驻赋予标签（EquippedActiveTags）：被动装备在角色身上期间全程常驻赋予的 Unit Tags，卸载或退场时按引用计数自动回收。")]
        public List<string> equippedActiveTags = new List<string>();
    }

    [CreateAssetMenu(menuName = "Soft Kitty/被动技能")]
    public sealed class PassiveSkillGraph : GraphObject
    {
        public SkillLevelTable levels;
        public PassiveTriggerEntrySettings entry = new PassiveTriggerEntrySettings();

        public static bool IsAllowedActionClass(string key) => key is "ModifySkillCooldown" or "TriggerDerivedSkill"
            or "OverTimeEffect" or "SkillVital" or "AttributeChange" or "TempAttributeChange" or "SetUnitTag"
            or "FormulaImpact" or "SkillImpact" or "SelectTarget" or "CountTargets" or "SampleAreaPoints" or "Event";

        public static bool EventCanCarrySourceSnapshot(PassiveTriggerEvent type) =>
            type is not (PassiveTriggerEvent.OnBattleEnter or PassiveTriggerEvent.OnPeriodicTimer);

        public static PassiveSnapshotMode DefaultActionSnapshotMode(PassiveTriggerEntrySettings entry, string className) =>
            className is "FormulaImpact" or "OverTimeEffect" or "ModifySkillCooldown" &&
            entry != null && entry.eventType == PassiveTriggerEvent.OnCombatStage &&
            entry.stagePerspective == PassiveStagePerspective.AttackerSelf
                ? PassiveSnapshotMode.SourceSnapshotOrLive
                : PassiveSnapshotMode.CurrentLive;
    }
}
