using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Kind = SoftKitty.SkillDamageFlow.Kind;
using Stage = SoftKitty.SkillDamageFlow.Stage;

namespace SoftKitty
{
    public sealed class FormulaImpactAction : Action
    {
        public FormulaImpactAction() { }
        private FormulaImpactAction(Action data) : base(data) { }
        public FormulaImpactAction InitAction(Action data) => new FormulaImpactAction(data);

        internal CombatRoll TargetRoll(GraphRuntimeState cast, Entity target)
            => cast.EventKey.With("formulaImpact").With(Uid).With(target.CombatRandomId);

        public static int SegmentCount(Action action)
        {
            if (action.Type == ActionType.Multiple_Time) return Mathf.Max(1, action.Count);
            if (action.Type == ActionType.For_X_Seconds)
                return 1 + Mathf.FloorToInt(Mathf.Max(0, action.KeepTime) / Mathf.Max(.01f, action.Interval));
            return 1;
        }

        public override void Run(GraphInstance instance, GraphRuntimeState runtime)
        {
            Entity caster = SkillPlayback.ReadEntity(this, 1, runtime);
            Entity target = SkillPlayback.ReadEntity(this, 2, runtime);
            bool isReaction = runtime.RootState.isHitReaction;
            if (target == null && !(SkillProjectile.IsImpactLaunch(this) && SkillProjectile.CanFindOwnTarget(this))) return;
            try
            {
                if (!runtime.TryPrepareImpact(this, caster, target, out var impact)) return;
                if (calculation == null || inputPort[3].connectedNodes.Count != 1)
                    throw new InvalidOperationException("缺少公式配置或技能等级输入。");
                int level = Mathf.RoundToInt(GetVariableValue(inputPort[3].connectedNodes[0], runtime));
                if (caster != null && impact.CasterSnapshot != null && impact.CasterSnapshot.DealerId != caster.RuntimeId)
                    impact.CasterSnapshot = SkillAttributeSnapshot.Capture(caster);
                var context = calculation.Capture(impact.RootState, caster, target, level);
                if (caster == null && (isReaction || runtime.isPassiveHost || runtime.isBuffTick) && impact.CasterSnapshot != null)
                    context.InvolvedEntityDic["Dealer"] = impact.CasterSnapshot.DealerId;
                int count = SegmentCount(this);
                GraphObject nativeGraph = calculation.EffectiveMode == SkillCalculation.Mode.NativeGraph ? calculation.nativeGraph : null;
                IReadOnlyList<Stage> stages = null;
                GeneratedDamageProgram program = null;
                float[] weights = null;
                var style = (SkillPlayback.Style)IntValues[0];
                if (nativeGraph)
                {
                    if (nativeGraph == instance.mGraph || impact.nativeGraphPath?.Contains(nativeGraph) == true)
                        throw new InvalidOperationException("检测到 MCC 伤害图循环调用：" + nativeGraph.name);
                    impact.nativeGraphPath = impact.nativeGraphPath == null ? new HashSet<GraphObject>() :
                        new HashSet<GraphObject>(impact.nativeGraphPath);
                    impact.nativeGraphPath.Add(instance.mGraph);
                    calculation.ValidateShares(count);
                    weights = calculation.segmentPercent.ToArray();
                }
                else
                {
                    stages = calculation.ActiveStages();
                    if (!calculation.ReadsDamageReport)
                    {
                        program = calculation.ActiveFlow ? calculation.ActiveFlow.GetProgram() : null;
#if !UNITY_EDITOR
                        if (program == null) throw new InvalidOperationException("请先在工作台为实战伤害流程生成 C#。");
#endif
                    }
                    foreach (var stage in stages)
                        if (stage.kind == Kind.SegmentShare)
                        {
                            calculation.ValidateShares(count);
                            weights = calculation.segmentPercent.ToArray();
                            break;
                        }
                }
                var playback = SkillPlayback.On(instance);
                var skill = instance.mGraph;
                impact.sourceGraphInstanceId = instance.gameObject.GetInstanceID();
                runtime.NodeStates[NodeIndex].lastBool = true;
                var dealer = new SkillEntityHandle(caster);
                var aimed = new SkillEntityHandle(target);
                if (!isReaction) runtime = impact;
                playback.ScheduleReleases(runtime, isReaction ? runtime.ReactionContext.Victim : caster, WaitTime, 1, 0, () =>
                {
                    if (style != SkillPlayback.Style.Direct && !ConditionsMet(ref runtime)) return;
                    impact.Hash = runtime.Hash;
                    var host = style == SkillPlayback.Style.Direct ? playback : playback.ProjectileHost();
                    if (style != SkillPlayback.Style.Direct) impact.BeginTracedFlight(Uid);
                    if ((isReaction || impact.RootState.isPassiveDerivedCast) && style != SkillPlayback.Style.Direct && style != SkillPlayback.Style.Projectile)
                    {
                        if (impact.passiveGraphAddress != null)
                            host = PassiveGraphReference.ForSettlement(host, impact.passiveGraphAddress, playback.transform.position);
                        impact = impact.ForFlight();
                        context.RootInstance = host.gameObject;
                    }
                    if (style == SkillPlayback.Style.Projectile)
                    {
                        var flight = impact;
                        flight.RootState = context;
                        flight = flight.ForFlight();
                        if (dealer.Value != null) flight.hitOrigin = dealer.Position;
                        ProjectileAction.LaunchImpact(this, skill, host, impact, dealer.Value, aimed.Value,
                            OnArrival(host, dealer, flight, stages, count, weights, nativeGraph, program));
                        return;
                    }
                    var settledState = impact;
                    settledState.RootState = context;
                    var confirmed = EmitsSettledHit
                        ? ProjectileAction.ContactHandler(this, skill, host, settledState, dealer.Value, null, readSettlementVariables: true)
                        : null;
                    host.ScheduleImpact(Strike(host, dealer, aimed, context, stages, count, weights, impact, nativeGraph, program, confirmed: confirmed,
                        reactionInputs: style == SkillPlayback.Style.Direct && isReaction ? runtime.RootState : (RootRuntimeState?)null), runtime.isPassiveHost && style == SkillPlayback.Style.Direct);
                });
            }
            catch (Exception e) { Debug.LogError(instance.mGraph.name + " · " + Uid + "：" + e.Message, instance); }
        }

        private System.Action<Entity, Vector3, ProjectileContact> OnArrival(SkillPlayback host, SkillEntityHandle dealer, GraphRuntimeState flight,
            IReadOnlyList<Stage> stages, int count, float[] weights, GraphObject nativeGraph, GeneratedDamageProgram program)
        {
            return (hit, point, contact) =>
            {
                var arrival = flight.ForCast(null);
                arrival.projectileContact = true;
                var settlement = PassiveGraphReference.ForSettlement(host, arrival.passiveGraphAddress, point);
                arrival.RootState.RootInstance = settlement.gameObject;
                arrival.RootState.SetInvolvedEntity("Target", hit);
                arrival.hitPoint = point;
                arrival.contactDirection = contact.Direction;
                arrival.contactNumber = contact.Number;
                if (contact.RollNumber > 0) arrival.SetContactKey(hit.CombatRandomId, contact.RollNumber);
                settlement.ScheduleImpact(Strike(settlement, dealer, new SkillEntityHandle(hit), arrival.RootState, stages, count, weights,
                    arrival, nativeGraph, program, point), false);
            };
        }

        private IEnumerator Strike(SkillPlayback host, SkillEntityHandle dealer, SkillEntityHandle victim, RootRuntimeState context,
            IReadOnlyList<Stage> stages, int count, float[] weights, GraphRuntimeState cast, GraphObject nativeGraph,
            GeneratedDamageProgram program, Vector3? contactPoint = null, System.Action<Entity, Vector3> confirmed = null,
            RootRuntimeState? reactionInputs = null)
        {
            if (victim.Value?.AvailableForInteraction != true) yield break;
            var origin = dealer.Value != null ? dealer.Position : contactPoint ?? host.transform.position;
            float distance = Vector3.Distance(origin, victim.Position);
            if (!contactPoint.HasValue && FloatValues[0] > 0 && distance > FloatValues[0])
            {
                if (BoolValues[0]) host.Signal(dealer.Actor, origin, "超出射程", .35f, Color.gray);
                yield break;
            }
            var style = (SkillPlayback.Style)IntValues[0];
            if (!contactPoint.HasValue && style != SkillPlayback.Style.Direct)
            {
                SkillEntityHandle struck = default;
                yield return host.Flight(style, origin, victim.Value, victim.Actor, distance / Mathf.Max(.1f, FloatValues[1]), FloatValues[2], projectile ?? new SkillProjectile(), dealer.Value, hit => struck = new SkillEntityHandle(hit));
                if (struck.Value == null) yield break;
                if (PassiveSkillRunner.HasActivePassives)
                    CombatPassiveEventBus.NotifyCombatContact(cast, dealer.Id, struck.Value, struck.Position, 1);
                cast.trace?.Add(SkillCastTrace.Event.Contact, Uid, struck.Value, cast);
                victim = struck;
                context.SetInvolvedEntity("Target", victim.Value);
            }

            bool appliedWeakness = false;
            void ApplyFirstWeakness(AttributeData hp, bool enabled)
            {
                if (!enabled || !BoolValues[1] || appliedWeakness) return;
                SkillDefence.Weaken(hp, FloatValues[3], FloatValues[4]);
                host.Signal(victim.Actor, victim.Position, "易伤", FloatValues[4], new Color(.9f,.3f,.85f));
                appliedWeakness = true;
            }
            void Commit(AttributeData hp, GeneratedDamageProgram.Inputs input, int segmentIndex)
            {
                var target = victim.Value;
                if (hp == null || !victim.CanSettle(style)) return;
                var point = victim.Position;
                float before = target.GetAttributeFloat("chp");
                using var scope = PassiveSkillRunner.HasActivePassives ? CombatPassiveEventBus.Enter(cast, victim.Id) : default;
                SkillDefence.SpendShield(hp, input.Absorbed);
                SkillPlayback.ApplySettledDamage(dealer.Value, target, hp, input.Damage);
                float after = target.GetAttributeFloat("chp");
                float lost = Mathf.Max(0f, before - after);
                input.Reactions?.Health(input.Damage, input.Absorbed, lost, after <= 0f);
                if (PassiveSkillRunner.HasActivePassives && before > 0 && after <= 0 && target.GetAttributeFloat("chp") <= 0)
                    CombatPassiveEventBus.NotifyDeath(target, dealer.Id != 0 ? dealer.Id : cast.CasterSnapshot?.DealerId ?? 0);
                cast.TraceLoss(Uid, target, before, segmentIndex);
                cast.onDamageSettled?.Invoke(segmentIndex, target, lost, input.Absorbed);
                if (victim.Value != null) confirmed?.Invoke(target, point);
                host.Signal(victim.Actor, point, "命中", .18f, new Color(1f,.55f,.22f));
            }
            var vars = context.DynamicVariableDic;
            var targetKey = TargetRoll(cast, victim.Value);
            bool observe = (outputPort.Count > 0 && outputPort[0].connectedNodes.Exists(n => n is TriggerHitReactionAction)) || PassiveSkillRunner.HasActivePassives;
            bool vulnerabilityEnabled = false;
            for (int s = 1; stages != null && s < stages.Count; s++)
            {
                observe |= stages[s].kind == Kind.ModifyDamage && stages[s].markCritical;
                if (stages[s].kind == Kind.Vulnerability) vulnerabilityEnabled = true;
            }
            IReadOnlyList<SkillDamageReport.Entry> records = null;
            if (stages != null && stages[0].kind == Kind.ReportedResult)
            {
                if (!victim.CanSettle(style) || cast.replay == null) yield break;
                if (style == SkillPlayback.Style.Direct && (cast.CastInterrupted || !ImpactConditionsMet(ref cast, reactionInputs))) yield break;
                records = cast.replay.Take(calculation.logicIndex, victim.Value.CombatRandomId);
                count = records.Count;
            }
            for (int i = 0; i < count; i++)
            {
                if (records == null && i > 0) yield return SkillPlayback.WaitSeconds(Mathf.Max(.01f, Interval));
                if (!victim.CanSettle(style)) yield break;
                if (style == SkillPlayback.Style.Direct && cast.CastInterrupted) yield break;
                if (records == null && style == SkillPlayback.Style.Direct && !ImpactConditionsMet(ref cast, reactionInputs, (uint)i)) continue;
                int index = calculation.independentSegment ? calculation.logicIndex + i : i + 1;
                vars["hit.index"] = index;
                if (nativeGraph)
                {
                    vars["hit.share"] = weights[i] * .01f;
                    var point = contactPoint ?? victim.Position;
                    if (style == SkillPlayback.Style.Direct && cast.projectileContact && cast.RootState.RootInstance)
                        point = cast.RootState.RootInstance.transform.position;
                    var nativeCast = cast;
                    if (nativeCast.trace != null && nativeCast.traceOwner == null)
                    {
                        nativeCast.traceOwner = Uid;
                        nativeCast.traceSegment = index;
                    }
                    CombatDamage.RunImpactGraph(nativeGraph, nativeCast, context, host, point, dealer.Value, victim.Value,
                        targetKey.With((uint)i).With("mcc"), style != SkillPlayback.Style.Direct);
                    continue;
                }
                if (victim.Health == null) yield break;
                var input = new GeneratedDamageProgram.Inputs(calculation, context, cast.CasterSnapshot, victim.Health, targetKey, i,
                    weights == null ? 100 : weights[i]);
                if (observe)
                {
                    var state = cast;
                    state.RootState = context;
                    state.hitPoint = contactPoint ?? cast.hitPoint ?? victim.Position;
                    state.hitOrigin = cast.hitOrigin ?? origin;
                    var recipientId = victim.Id;
                    var attackerId = dealer.Id != 0 ? dealer.Id : cast.CasterSnapshot?.DealerId ?? 0;
                    input.Reactions = new HitReactionStageDispatch(stages, vars,
                        notice => NotifyStage(state, recipientId, attackerId, index, notice));
                }
                using var execution = program != null ? program.Calculate(input) :
                    Interpret(input, stages, context, cast.CasterSnapshot, records == null ? null : records[i]);
                bool failed;
                while (GeneratedDamageProgram.Advance(execution, host, out var checkpoint, out failed))
                {
                    if (checkpoint == GeneratedDamageProgram.Checkpoint.Confirmed)
                    {
                        ApplyFirstWeakness(victim.Health, vulnerabilityEnabled);
                        if (i == 0 && FloatValues[5] > 0) yield return SkillPlayback.WaitSeconds(FloatValues[5]);
                        if (!victim.CanSettle(style) || (style == SkillPlayback.Style.Direct && cast.CastInterrupted)) yield break;
                        input.Reactions?.Confirm();
                    }
                    else if (checkpoint == GeneratedDamageProgram.Checkpoint.Miss)
                    {
                        input.Reactions?.Miss(input.Damage);
                        host.Signal(victim.Actor, victim.Position, "未命中", .18f, Color.gray);
                    }
                    else Commit(victim.Health, input, index);
                }
                if (failed) yield break;
            }
        }

        private void NotifyStage(GraphRuntimeState state, ulong victimId, ulong attackerId, int index, HitReactionStageDispatch.Notice notice)
        {
            if (PassiveSkillRunner.HasActivePassives)
                CombatPassiveEventBus.NotifyCombatStage(state, victimId, attackerId, index, notice);
            if (outputPort.Count == 0) return;
            foreach (var next in outputPort[0].connectedNodes)
            {
                if (!(next is TriggerHitReactionAction action) ||
                    !action.MatchesStage(notice.stageId, notice.timing, state.contactNumber) || !action.ConditionsMet(ref state)) continue;
                var hit = action.Context(state, victimId, attackerId, notice.stageId, index);
                hit.DamageAmount = notice.lost;
                hit.RawDamage = notice.raw;
                hit.ShieldAbsorbed = notice.absorbed;
                hit.IsCritical = notice.critical;
                hit.IsLethal = notice.lethal;
                HitReactionRunner.TryStartByKey(action.hitReactionKey, in hit, action.SourceLabel(state), out _);
            }
        }

        private IEnumerator<GeneratedDamageProgram.Checkpoint> Interpret(GeneratedDamageProgram.Inputs input,
            IReadOnlyList<Stage> stages, RootRuntimeState context, SkillAttributeSnapshot snapshot, SkillDamageReport.Entry? record)
        {
            float Evaluate(SkillFormula formula)
            {
                context.RandomKey = input.Key;
                try { return formula.EvaluateWithAttributes(context, snapshot); }
                catch (Exception error)
                {
                    throw new InvalidOperationException((formula ? formula.name : "缺少公式") + " · " + Uid + "：" + error.Message, error);
                }
            }

            if (record != null)
            {
                input.Reactions?.Begin();
                input.Damage = record.Value.healthBefore - record.Value.healthAfter;
                input.Absorbed = record.Value.shieldSpent;
            }
            else input.Base(Evaluate(stages[0].formula));
            bool hasHitChance = false;
            for (int i = 1; i < stages.Count; i++) hasHitChance |= stages[i].kind == Kind.HitChance;
            if (!hasHitChance) yield return GeneratedDamageProgram.Checkpoint.Confirmed;
            for (int s = 1; s < stages.Count; s++)
            {
                var stage = stages[s];
                input.Stage(stage.id);
                switch (stage.kind)
                {
                    case Kind.HitChance:
                        if (!input.Hits(Evaluate(stage.formula)))
                        {
                            yield return GeneratedDamageProgram.Checkpoint.Miss;
                            yield break;
                        }
                        yield return GeneratedDamageProgram.Checkpoint.Confirmed;
                        break;
                    case Kind.SegmentShare:
                        input.Damage *= input.SetShare();
                        break;
                    case Kind.ModifyDamage:
                        if (stage.conditionChance)
                        {
                            var key = input.Key;
                            input.Key = key.With("condition");
                            bool applies = input.Applies(Evaluate(stage.conditionChance), key);
                            input.Key = key;
                            if (!applies) break;
                        }
                        input.Damage = Evaluate(stage.formula);
                        break;
                    case Kind.Vulnerability:
                        input.Damage = input.Vulnerability();
                        break;
                    case Kind.Shield:
                        input.Absorbed = input.Shield();
                        input.Damage -= input.Absorbed;
                        break;
                    case Kind.ApplyHealth:
                        yield return GeneratedDamageProgram.Checkpoint.Commit;
                        break;
                }
            }
        }
    }
}
