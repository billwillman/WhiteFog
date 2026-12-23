using System.Collections.Generic;

namespace SoftKitty
{
    // Each contact owns its own decision. A delayed branch from an earlier contact cannot steer a later leg.
    internal sealed class ProjectileContact
    {
        private readonly ulong candidateId;
        private readonly HashSet<ulong> visited;
        private int pending;
        private ulong destinationId;
        internal System.Action<Entity, UnityEngine.Vector3, ProjectileContact> OnNextHit { get; private set; }
        internal string RedirectNode { get; private set; }
        internal string RedirectTrigger { get; private set; }
        internal string ArrivedVia, ArrivedViaTrigger;
        internal readonly int Number;
        internal SkillProjectile NextTrajectory { get; private set; }
        internal int RollNumber;
        internal UnityEngine.Vector3 Direction;
        private readonly SkillTargetRoster targets;
        internal ProjectileContact(ulong candidateId, HashSet<ulong> visited, SkillTargetRoster targets, int number)
        {
            Number = number;
            this.candidateId = candidateId;
            this.visited = visited;
            this.targets = targets;
        }
        internal bool HasHit(Entity entity) => visited != null && entity != null && visited.Contains(entity.RuntimeId);
        internal Entity NextTarget
        {
            get
            {
                var candidate = GameManager.GetEntityByRuntimeId(candidateId);
                return targets != null && Eligible(candidate) ? candidate : null;
            }
        }
        internal bool CanRedirect => targets != null && visited.Count < targets.Count;
        internal bool Waiting => destinationId == 0 && pending > 0;
        internal void Hold() => pending++;
        internal void Release() => pending--;
        internal bool Redirect(Entity to, bool ruleSelected, SkillProjectile trajectory = null)
        {
            if (destinationId != 0 || !Eligible(to)) return false;
            if (!ruleSelected && (targets == null || !System.Linq.Enumerable.Contains(targets, to))) return false;
            destinationId = to.RuntimeId;
            NextTrajectory = trajectory;
            return true;
        }

        internal void BindArrival(string node, string trigger, System.Action<Entity, UnityEngine.Vector3, ProjectileContact> handler)
        {
            RedirectNode = node;
            RedirectTrigger = trigger;
            OnNextHit = handler;
        }
        private bool Eligible(Entity to) => to != null && !HasHit(to) &&
            SkillProjectile.IsLive(SkillPlayback.FindActor(to));
        internal EntityComponent TakeTarget()
        {
            var target = GameManager.GetEntityByRuntimeId(destinationId);
            return Eligible(target) ? SkillPlayback.FindActor(target) : null;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class RedirectProjectileAction : Action
    {
        // Only the curve is replaceable. The live shot owns its speed, collision, visuals and caster snapshot.
        public const SkillProjectile.Field TrajectoryFields = SkillProjectile.Field.Trajectory |
            SkillProjectile.Field.SineAmplitude | SkillProjectile.Field.SineHalfWaves |
            SkillProjectile.Field.TrajectoryBake | SkillProjectile.Field.PathPoints |
            SkillProjectile.Field.TrajectoryRoll | SkillProjectile.Field.PathFacing;

        public static SkillProjectile TrajectoryOverride(Action node) =>
            node.OverridesProjectileField(SkillProjectile.Field.Trajectory) ? node.projectileOverrides : null;

        public RedirectProjectileAction() { }
        private RedirectProjectileAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public RedirectProjectileAction InitAction(Action data) => new RedirectProjectileAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            var contact = state.projectileHit;
            if (contact == null || (!contact.CanRedirect && state.selectedTarget == null && !state.HasSelectedTargets)) return;
            contact.Hold();
            RunTimed(instance, state, contact.Release);
        }

        public override void Execute(GraphRuntimeState state)
        {
            var target = SkillPlayback.ReadEntity(this, 1, state);
            var contact = state.projectileHit;
            bool ruleSelected = target != null && (target == state.selectedTarget || state.ContainsSelectedTarget(target));
            if (contact == null || !contact.Redirect(target, ruleSelected, TrajectoryOverride(this))) return;
            if (outputPort.Count == 0 || outputPort[0].connectedNodes.Count == 0)
            {
                if (state.trace != null) contact.BindArrival(Uid, state.traceTrigger, null);
                return;
            }
            var instance = state.RootState.RootInstance.GetComponent<GraphInstance>();
            var host = SkillPlayback.On(instance).ProjectileHost();
            contact.BindArrival(Uid, state.traceTrigger, ProjectileAction.BuildContactHandler(this, instance.mGraph,
                host, state, state.RootState.GetInvolvedEntity("Dealer"), null));
        }
    }
}
