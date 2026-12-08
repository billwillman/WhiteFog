using System.Collections;
using UnityEngine;

namespace SoftKitty
{
    // MCC resolves InitAction by the class name serialized in the graph.
    public sealed class SkillImpactAction : Action
    {
        public SkillImpactAction() { }
        private SkillImpactAction(Action data) : base(data) { }
        public SkillImpactAction InitAction(Action data) => new SkillImpactAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState runtime)
        {
            // Resolve per-cast inputs before yielding. One emitter may be used again next frame.
            var source = SkillPlayback.ReadEntity(this, 1, runtime);
            var recipient = SkillPlayback.ReadEntity(this, 2, runtime);
            bool isReaction = runtime.RootState.isHitReaction;
            if (inputPort[3].connectedNodes.Count == 0 ||
                recipient == null && !(SkillProjectile.IsImpactLaunch(this) && SkillProjectile.CanFindOwnTarget(this)) ||
                !runtime.TryPrepareImpact(this, source, recipient, out var impact)) return;
            runtime.NodeStates[NodeIndex].lastBool = true;
            var host = SkillPlayback.On(instance);
            var skill = instance.mGraph;
            var style = (SkillPlayback.Style)IntValues[0];
            var dealer = new SkillEntityHandle(source);
            var aimed = new SkillEntityHandle(recipient);
            host.ScheduleReleases(runtime, isReaction ? runtime.ReactionContext.Victim : source, WaitTime, 1, 0, () =>
            {
                if (style != SkillPlayback.Style.Direct && !ConditionsMet(ref runtime)) return;
                impact.Hash = runtime.Hash;
                var playback = style == SkillPlayback.Style.Direct ? host : host.ProjectileHost();
                if (style != SkillPlayback.Style.Direct)
                {
                    impact.BeginTracedFlight(Uid);
                    if ((isReaction || impact.RootState.isPassiveDerivedCast) && !SkillProjectile.IsImpactLaunch(this))
                    {
                        if (impact.passiveGraphAddress != null)
                            playback = PassiveGraphReference.ForSettlement(playback, impact.passiveGraphAddress, host.transform.position);
                        impact = impact.ForFlight();
                        impact.RootState.RootInstance = playback.gameObject;
                    }
                }
                if (SkillProjectile.IsImpactLaunch(this))
                {
                    ProjectileAction.LaunchImpact(this, skill, playback, impact, dealer.Value, aimed.Value,
                        OnArrival(playback, dealer, impact.ForFlight()));
                    return;
                }
                var confirmed = EmitsSettledHit ? ProjectileAction.ContactHandler(this, skill, playback, impact, dealer.Value, null) : null;
                playback.ScheduleImpact(Strike(playback, dealer, aimed, impact, confirmed: confirmed,
                    reactionInputs: style == SkillPlayback.Style.Direct && isReaction ? runtime.RootState : (RootRuntimeState?)null), runtime.isPassiveHost && style == SkillPlayback.Style.Direct);
            });
        }

        private System.Action<Entity, Vector3, ProjectileContact> OnArrival(SkillPlayback host, SkillEntityHandle dealer, GraphRuntimeState flight)
        {
            return (hit, point, contact) =>
            {
                var arrival = flight.ForCast(null);
                arrival.projectileContact = true;
                var settlement = PassiveGraphReference.ForSettlement(host, arrival.passiveGraphAddress, point);
                arrival.RootState.RootInstance = settlement.gameObject;
                arrival.RootState.SetInvolvedEntity("Target", hit);
                if (contact.RollNumber > 0) arrival.SetContactKey(hit.CombatRandomId, contact.RollNumber);
                settlement.ScheduleImpact(Strike(settlement, dealer, new SkillEntityHandle(hit), arrival, true), false);
            };
        }

        private IEnumerator Strike(SkillPlayback host, SkillEntityHandle dealer, SkillEntityHandle victim, GraphRuntimeState cast, bool contacted = false,
            System.Action<Entity, Vector3> confirmed = null, RootRuntimeState? reactionInputs = null)
        {
            if (victim.Value?.AvailableForInteraction != true) yield break;
            Vector3 start = dealer.Value != null ? dealer.Position : host.transform.position;
            float distance = Vector3.Distance(start, victim.Position);
            if (!contacted && FloatValues[0] > 0 && distance > FloatValues[0])
            {
                if (BoolValues[0]) host.Signal(dealer.Actor, start, "超出射程", .35f, Color.gray);
                yield break;
            }

            var style = (SkillPlayback.Style)IntValues[0];
            if (!contacted && style != SkillPlayback.Style.Direct)
            {
                SkillEntityHandle struck = default;
                yield return host.Flight(style, start, victim.Value, victim.Actor, distance / Mathf.Max(.1f, FloatValues[1]), FloatValues[2], projectile ?? new SkillProjectile(), dealer.Value, hit => struck = new SkillEntityHandle(hit));
                if (struck.Value == null) yield break;
                if (PassiveSkillRunner.HasActivePassives)
                    CombatPassiveEventBus.NotifyCombatContact(cast, dealer.Id, struck.Value, struck.Position, 1);
                cast.trace?.Add(SkillCastTrace.Event.Contact, Uid, struck.Value, cast);
                victim = struck;
                cast.RootState = cast.ForCast(null).RootState;
                cast.RootState.SetInvolvedEntity("Target", victim.Value);
            }
            if (!victim.CanSettle(style)) yield break;
            if (victim.Health == null) yield break;
            if (BoolValues[1])
            {
                SkillDefence.Weaken(victim.Health, FloatValues[3], FloatValues[4]);
                host.Signal(victim.Actor, victim.Position, "易伤", FloatValues[4], new Color(.9f,.3f,.85f));
            }
            if (FloatValues[5] > 0) yield return SkillPlayback.WaitSeconds(FloatValues[5]);
            float interval = Mathf.Max(.01f, Interval);
            int count = FormulaImpactAction.SegmentCount(this);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) yield return SkillPlayback.WaitSeconds(interval);
                if (!victim.CanSettle(style)) yield break;
                if (style == SkillPlayback.Style.Direct && cast.CastInterrupted) yield break;
                if (style == SkillPlayback.Style.Direct && !ImpactConditionsMet(ref cast, reactionInputs, (uint)i)) continue;
                cast.Hash = NextExecutionHash();
                float amount = GetVariableValue(inputPort[3].connectedNodes[0], cast);
                SettleSegment(host, dealer, victim, cast, i + 1, amount, confirmed);
            }
        }

        private void SettleSegment(SkillPlayback host, SkillEntityHandle dealer, SkillEntityHandle victim,
            GraphRuntimeState cast, int segment, float amount, System.Action<Entity, Vector3> confirmed)
        {
            var target = victim.Value;
            if (target == null) return;
            var point = victim.Position;
            float before = cast.trace == null ? 0 : target.GetAttributeFloat("chp");
            using var scope = PassiveSkillRunner.HasActivePassives ? CombatPassiveEventBus.Enter(cast) : default;
            SkillPlayback.ApplyIncomingDamage(dealer.Value, target, Mathf.Max(0, amount));
            cast.TraceLoss(Uid, target, before, segment);
            if (victim.Value != null) confirmed?.Invoke(target, point);
            host.Signal(victim.Actor, point, "命中", .18f, new Color(1f,.55f,.22f));
        }
    }
}
