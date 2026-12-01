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
            if ((caster == null && !runtime.HasDetachedDealer(this)) || (target == null && !(SkillProjectile.IsImpactLaunch(this) && SkillProjectile.CanFindOwnTarget(this)))) return;
            try
            {
                if (calculation == null || inputPort[3].connectedNodes.Count != 1)
                    throw new InvalidOperationException("缺少公式配置或技能等级输入。");
                int level = Mathf.RoundToInt(GetVariableValue(inputPort[3].connectedNodes[0], runtime));
                if (caster != null && runtime.CasterSnapshot != null && runtime.CasterSnapshot.DealerId != caster.RuntimeId)
                    runtime.CasterSnapshot = SkillAttributeSnapshot.Capture(caster);
                var context = calculation.Capture(runtime.RootState, caster, target, level);
                int count = SegmentCount(this);
                GraphObject nativeGraph = calculation.EffectiveMode == SkillCalculation.Mode.NativeGraph ? calculation.nativeGraph : null;
                IReadOnlyList<Stage> stages = null;
                GeneratedDamageProgram program = null;
                float[] weights = null;
                var style = (SkillPlayback.Style)IntValues[0];
                if (nativeGraph)
                {
                    if (nativeGraph == instance.mGraph || runtime.nativeGraphPath?.Contains(nativeGraph) == true)
                        throw new InvalidOperationException("检测到 MCC 伤害图循环调用：" + nativeGraph.name);
                    runtime.nativeGraphPath = runtime.nativeGraphPath == null ? new HashSet<GraphObject>() :
                        new HashSet<GraphObject>(runtime.nativeGraphPath);
                    runtime.nativeGraphPath.Add(instance.mGraph);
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
                runtime.NodeStates[NodeIndex].lastBool = true;
                var dealer = new SkillEntityHandle(caster);
                var aimed = new SkillEntityHandle(target);
                playback.ScheduleReleases(runtime, caster, WaitTime, 1, 0, () =>
                {
                    if (style != SkillPlayback.Style.Direct && !ConditionsMet(ref runtime)) return;
                    var host = style == SkillPlayback.Style.Direct ? playback : playback.ProjectileHost();
                    if (style != SkillPlayback.Style.Direct) runtime.BeginTracedFlight(Uid);
                    if (style == SkillPlayback.Style.Projectile)
                    {
                        var flight = runtime;
                        flight.RootState = context;
                        flight = flight.ForFlight();
                        ProjectileAction.LaunchImpact(this, skill, host, runtime, dealer.Value, aimed.Value,
                            OnArrival(host, dealer, flight, stages, count, weights, nativeGraph, program));
                        return;
                    }
                    var confirmed = EmitsSettledHit ? ProjectileAction.ContactHandler(this, skill, host, runtime, dealer.Value, null) : null;
                    host.Schedule(Strike(host, dealer, aimed, context, stages, count, weights, runtime, nativeGraph, program, confirmed: confirmed));
                });
            }
            catch (Exception e) { Debug.LogError(instance.mGraph.name + " · " + Uid + "：" + e.Message, instance); }
        }

        private System.Action<Entity, Vector3, int> OnArrival(SkillPlayback host, SkillEntityHandle dealer, GraphRuntimeState flight,
            IReadOnlyList<Stage> stages, int count, float[] weights, GraphObject nativeGraph, GeneratedDamageProgram program)
        {
            return (hit, point, ordinal) =>
            {
                var arrival = flight.ForCast(null);
                arrival.projectileContact = true;
                arrival.RootState.RootInstance = host.gameObject;
                arrival.RootState.SetInvolvedEntity("Target", hit);
                if (ordinal > 0) arrival.SetContactKey(hit.CombatRandomId, ordinal);
                host.Schedule(Strike(host, dealer, new SkillEntityHandle(hit), arrival.RootState, stages, count, weights,
                    arrival, nativeGraph, program, point));
            };
        }

        private IEnumerator Strike(SkillPlayback host, SkillEntityHandle dealer, SkillEntityHandle victim, RootRuntimeState context,
            IReadOnlyList<Stage> stages, int count, float[] weights, GraphRuntimeState cast, GraphObject nativeGraph,
            GeneratedDamageProgram program, Vector3? contactPoint = null, System.Action<Entity, Vector3> confirmed = null)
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
            void Commit(AttributeData hp, float damage, float shield, int segmentIndex)
            {
                var target = victim.Value;
                if (target == null || hp == null) return;
                var point = victim.Position;
                float before = cast.trace == null && cast.onDamageSettled == null ? 0 : target.GetAttributeFloat("chp");
                SkillDefence.SpendShield(hp, shield);
                SkillPlayback.ApplySettledDamage(dealer.Value, target, hp, damage);
                cast.TraceLoss(Uid, target, before, segmentIndex);
                cast.onDamageSettled?.Invoke(segmentIndex, target, before - target.GetAttributeFloat("chp"), shield);
                if (victim.Value != null) confirmed?.Invoke(target, point);
                host.Signal(victim.Actor, point, "命中", .18f, new Color(1f,.55f,.22f));
            }
            var vars = context.DynamicVariableDic;
            var targetKey = TargetRoll(cast, victim.Value);
            int firstConfirmedStage = 1;
            bool vulnerabilityEnabled = false;
            for (int s = 1; stages != null && s < stages.Count; s++)
            {
                if (stages[s].kind == Kind.HitChance) firstConfirmedStage = s + 1;
                if (stages[s].kind == Kind.Vulnerability) vulnerabilityEnabled = true;
            }
            IReadOnlyList<SkillDamageReport.Entry> records = null;
            if (stages != null && stages[0].kind == Kind.ReportedResult)
            {
                if (!victim.CanSettle(style) || cast.replay == null) yield break;
                if (style == SkillPlayback.Style.Direct && (cast.CastInterrupted || !ConditionsMet(ref cast))) yield break;
                records = cast.replay.Take(calculation.logicIndex, victim.Value.CombatRandomId);
                count = records.Count;
            }
            for (int i = 0; i < count; i++)
            {
                if (records == null && i > 0) yield return new WaitForSeconds(Mathf.Max(.01f, Interval));
                if (!victim.CanSettle(style)) yield break;
                if (style == SkillPlayback.Style.Direct && cast.CastInterrupted) yield break;
                if (records == null && style == SkillPlayback.Style.Direct && !ConditionsMet(ref cast, (uint)i)) continue;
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
                vars["hit.share"] = 1;
                if (program != null)
                {
                    if (victim.Health == null) yield break;
                    var input = new GeneratedDamageProgram.Inputs(calculation, context, cast.CasterSnapshot, victim.Health, targetKey, i,
                        weights == null ? 100 : weights[i]);
                    using var execution = program.Calculate(input);
                    bool failed;
                    while (GeneratedDamageProgram.Advance(execution, host, out var checkpoint, out failed))
                    {
                        if (checkpoint == GeneratedDamageProgram.Checkpoint.Confirmed)
                        {
                            ApplyFirstWeakness(victim.Health, vulnerabilityEnabled);
                            if (i == 0 && FloatValues[5] > 0) yield return new WaitForSeconds(FloatValues[5]);
                            if (!victim.CanSettle(style) || (style == SkillPlayback.Style.Direct && cast.CastInterrupted)) yield break;
                        }
                        else if (checkpoint == GeneratedDamageProgram.Checkpoint.Miss)
                            host.Signal(victim.Actor, victim.Position, "未命中", .18f, Color.gray);
                        else Commit(victim.Health, input.Damage, input.Absorbed, index);
                    }
                    if (failed) yield break;
                    continue;
                }
                float value;
                if (records != null) value = records[i].healthBefore - records[i].healthAfter;
                else
                {
                    context.RandomKey = targetKey.With("damage");
                    if (!TryEvaluate(stages[0].formula, context, host, out value, cast.CasterSnapshot)) yield break;
                    vars["hit.total"] = value = Mathf.Max(0, value);
                }
                var segment = targetKey.With((uint)i);
                if (victim.Health == null) yield break;
                float absorbed = records != null ? records[i].shieldSpent : 0;
                for (int s = 1; s < stages.Count; s++)
                {
                    if (s == firstConfirmedStage)
                    {
                        ApplyFirstWeakness(victim.Health, vulnerabilityEnabled);
                        if (i == 0 && FloatValues[5] > 0) yield return new WaitForSeconds(FloatValues[5]);
                        if (!victim.CanSettle(style)) yield break;
                        if (style == SkillPlayback.Style.Direct && cast.CastInterrupted) yield break;
                    }

                    var stage = stages[s];
                    vars["hit.raw"] = vars["hit.value"] = value;
                    context.RandomKey = segment.With(stage.id);
                    if (stage.kind == Kind.HitChance)
                    {
                        if (!TryEvaluate(stage.formula, context, host, out var chance, cast.CasterSnapshot)) yield break;
                        if (chance <= 0 || (chance < 1 && segment.With("hit").Unit >= chance))
                        {
                            host.Signal(victim.Actor, victim.Position, "未命中", .18f, Color.gray);
                            break;
                        }
                    }
                    else if (stage.kind == Kind.SegmentShare)
                    {
                        vars["hit.share"] = weights[i] * .01f;
                        value *= vars["hit.share"];
                    }
                    else if (stage.kind == Kind.ModifyDamage)
                    {
                        if (stage.conditionChance)
                        {
                            var modifierKey = context.RandomKey;
                            context.RandomKey = modifierKey.With("condition");
                            if (!TryEvaluate(stage.conditionChance, context, host, out var probability, cast.CasterSnapshot)) yield break;
                            if (probability <= 0 || (probability < 1 && modifierKey.With("apply").Unit >= probability)) continue;
                            context.RandomKey = modifierKey;
                        }
                        if (!TryEvaluate(stage.formula, context, host, out value, cast.CasterSnapshot)) yield break;
                    }
                    else if (stage.kind == Kind.Vulnerability)
                        value = SkillDefence.ApplyVulnerability(victim.Health, Mathf.Max(0, value));
                    else if (stage.kind == Kind.Shield)
                    {
                        // Commit shield consumption only after all downstream formulas succeed.
                        absorbed = SkillDefence.ShieldAbsorption(victim.Health, value);
                        value -= absorbed;
                    }
                    else if (stage.kind == Kind.ApplyHealth)
                    {
                        Commit(victim.Health, value, absorbed, index);
                    }
                }
            }
        }

        private bool TryEvaluate(SkillFormula formula, RootRuntimeState context, SkillPlayback host, out float value, SkillAttributeSnapshot casterSnapshot)
        {
            try { value = formula.EvaluateWithAttributes(context, casterSnapshot); return true; }
            catch (Exception e)
            {
                Debug.LogError((formula ? formula.name : "缺少公式") + " · " + Uid + "：" + e.Message, host);
                value = 0;
                return false;
            }
        }
    }
}
