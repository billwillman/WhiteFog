using UnityEngine;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class TriggerHitReactionAction : Action
    {
        public TriggerHitReactionAction() { }
        private TriggerHitReactionAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public TriggerHitReactionAction InitAction(Action data) => new TriggerHitReactionAction(data);

        internal bool MatchesContact(Action parent, bool projectile)
        {
            if (parent.ClassName == "FormulaImpact")
                return projectile && SkillProjectile.IsImpactLaunch(parent) &&
                    parent.calculation?.EffectiveMode == SkillCalculation.Mode.SharedFlow &&
                    hitReactionMode == HitReactionTriggerMode.ProjectileContact;
            bool contactPort = projectile || parent.ClassName == "BoneHitbox" || parent.ClassName == "OriginalSkillVisual";
            return contactPort && (hitReactionMode == HitReactionTriggerMode.Contact || hitReactionMode == HitReactionTriggerMode.Automatic);
        }

        internal bool MatchesStage(string id, HitReactionSubTiming timing, int number) =>
            (hitReactionMode == HitReactionTriggerMode.Stage || hitReactionMode == HitReactionTriggerMode.Automatic) &&
            hitReactionTiming == timing && (projectileHitNumber == 0 || projectileHitNumber == number) &&
            (hitReactionStageId == id || hitReactionMode == HitReactionTriggerMode.Automatic &&
                string.IsNullOrEmpty(hitReactionStageId) && timing == HitReactionSubTiming.HealthLost);

        public override void Run(GraphInstance instance, GraphRuntimeState state) => ExecuteChecked(this, state);

        public override void Execute(GraphRuntimeState state)
        {
            if (hitReactionMode != HitReactionTriggerMode.Automatic && hitReactionMode != HitReactionTriggerMode.DirectBranch &&
                hitReactionMode != HitReactionTriggerMode.Contact) return;
            bool direct = hitReactionMode == HitReactionTriggerMode.DirectBranch ||
                hitReactionMode == HitReactionTriggerMode.Automatic && !state.projectileContact;
            var vars = state.RootState.DynamicVariableDic;
            float Read(string key, float fallback = 0f) => vars.TryGetValue(key, out float value) ? value : fallback;
            var context = Context(state, BoundEntityId(2, state, "Target"), AttackerId(state),
                direct ? (string.IsNullOrEmpty(customStageTag) ? "DirectBranch" : customStageTag) : "Contact", (int)Read("hit.index", 1));
            if (direct)
            {
                context.DamageAmount = Read("hit.damage", Read("hit.value"));
                context.RawDamage = Read("hit.raw", Read("hit.value"));
                context.ShieldAbsorbed = Read("hit.shieldAbsorbed", Read("hit.shield"));
                context.IsCritical = markCritical || Read("hit.critical", Read("hit.isCrit")) > 0f;
                context.IsLethal = Read("hit.isLethal") > 0f || context.Victim?.GetAttributeFloat("chp") <= 0f;
                if (markCritical) vars["hit.isCrit"] = vars["hit.critical"] = 1f;
                if (PassiveSkillRunner.HasActivePassives && !string.IsNullOrEmpty(customStageTag))
                    CombatPassiveEventBus.NotifyCombatStage(state, context.VictimRuntimeId, context.AttackerRuntimeId, context.HitSegment,
                        new HitReactionStageDispatch.Notice { raw = context.RawDamage, absorbed = context.ShieldAbsorbed,
                            lost = context.DamageAmount, critical = context.IsCritical, lethal = context.IsLethal }, customStageTag);
            }
            HitReactionRunner.TryStartByKey(hitReactionKey, in context, SourceLabel(state), out _);
        }

        internal void Contact(GraphRuntimeState state, bool fromFormula)
        {
            if (!ConditionsMet(ref state)) return;
            var roles = state.RootState.InvolvedEntityDic;
            ulong attacker = roles["Dealer"];
            var context = Context(state, roles["Target"], attacker != 0 ? attacker : state.CasterSnapshot?.DealerId ?? 0,
                fromFormula ? "ProjectileContact" : "Contact", 1);
            HitReactionRunner.TryStartByKey(hitReactionKey, in context, SourceLabel(state), out _);
        }

        internal string SourceLabel(GraphRuntimeState state)
        {
            var graph = state.RootState.RootInstance?.GetComponent<GraphInstance>()?.mGraph;
            return graph ? $"{graph.name} · {Uid}" : Uid;
        }

        private ulong AttackerId(GraphRuntimeState state)
        {
            ulong id = BoundEntityId(1, state, "Dealer");
            if (id != 0) return id;
            var links = inputPort.Count > 1 ? inputPort[1].connectedNodes : null;
            bool dealer = links == null || links.Count == 0 ||
                state.AttributeSelector(links[0]) is EntityClass role && role.Type == EntityType.Dealer;
            return dealer ? state.CasterSnapshot?.DealerId ?? 0 : 0;
        }

        internal HitReactionContext Context(GraphRuntimeState state, ulong victimId, ulong attackerId, string stage, int segment)
        {
            var victim = GameManager.FindEntityInstance(victimId);
            var attacker = GameManager.FindEntityInstance(attackerId);
            var point = state.hitPoint ?? (victim ? victim.transform.position : Vector3.zero);
            var direction = Vector3.ProjectOnPlane(state.contactDirection, Vector3.up).normalized;
            if (direction == Vector3.zero && victim)
            {
                var origin = state.hitOrigin ?? (attacker ? attacker.transform.position : point);
                direction = Vector3.ProjectOnPlane(victim.transform.position - origin, Vector3.up).normalized;
            }
            if (direction == Vector3.zero && attacker)
                direction = Vector3.ProjectOnPlane(attacker.transform.forward, Vector3.up).normalized;
            if (direction == Vector3.zero && victim)
                direction = Vector3.ProjectOnPlane(-victim.transform.forward, Vector3.up).normalized;
            return new HitReactionContext {
                VictimRuntimeId = victimId, AttackerRuntimeId = attackerId, AttackerSnapshot = state.CasterSnapshot,
                HitPoint = point, HitDirection = direction == Vector3.zero ? Vector3.forward : direction,
                HitSegment = segment, TriggerStageUid = stage, SourceCastVersion = state.sourceCastVersion,
                SourceGraphInstanceId = state.sourceGraphInstanceId,
                ReactionDepth = state.RootState.hitReactionDepth + (state.RootState.isHitReaction ? 1 : 0),
                passiveSource = state.RootState.isPassiveDerivedCast ? CombatPassiveEventBus.Source(state) : default,
                CombatEventSeed = state.EventKey.With("hitReaction").With(Uid).With(stage).With((uint)segment)
                    .With(victim ? victim.mData.CombatRandomId : null).With((uint)state.contactNumber).Key
            };
        }
    }
}
