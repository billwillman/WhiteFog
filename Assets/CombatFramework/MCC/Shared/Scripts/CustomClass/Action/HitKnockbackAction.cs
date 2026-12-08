using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class HitKnockbackAction : Action
    {
        private const float Skin = .025f;
        private static RaycastHit[] hits = new RaycastHit[16];

        public HitKnockbackAction() { }
        private HitKnockbackAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public HitKnockbackAction InitAction(Action data) => new HitKnockbackAction(data);

        public override void Execute(GraphRuntimeState runtime)
        {
            if (!runtime.RootState.isHitReaction || runtime.CastInterrupted) return;
            ulong id = BoundEntityId(1, runtime, "Dealer");
            var actor = GameManager.FindEntityInstance(id);
            if (!actor) return;
            var settings = knockback ?? new HitKnockbackSettings();
            float scale = 1f;
            if (settings.distanceMode == HitKnockbackSettings.DistanceMode.FixedDistance && inputPort.Count > 2 &&
                inputPort[2].Type == "CustomVariable" && inputPort[2].connectedNodes.Count > 0)
                scale = GetVariableValue(inputPort[2].connectedNodes[0], runtime, 1f);
            var hit = runtime.ReactionContext;
            float distance = settings.Distance(hit, HitReactionConditionAsset.MaxHp(hit.Victim), scale);
            if (distance <= 0f) return;
            var host = runtime.RootState.RootInstance.GetComponent<GraphInstance>();
            uint wall = settings.enableWallCheck && outputPort.Count > 0 && outputPort[0].connectedNodes.Count > 0
                ? HitReactionRunner.RegisterWallOutput(runtime, outputPort[0]) : 0;
            var playback = SkillPlayback.On(host);
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleKnockback(playback, id, runtime.ReactionOwnerId, runtime.ReactionRunId, wall,
                    hit.HitDirection, distance, settings.duration, settings.curveMode, settings.stickToGround,
                    settings.enableWallCheck, settings.obstacleLayers);
                return;
            }
            playback.Schedule(Move(id, runtime.ReactionOwnerId, runtime.ReactionRunId, wall,
                hit.HitDirection, distance, settings.duration, settings.curveMode, settings.stickToGround,
                settings.enableWallCheck, settings.obstacleLayers));
        }

        internal static bool ExecuteStep(ulong actorId, Vector3 dir, float step, bool ground, bool checkWall, int layers,
            ref float moved, out Vector3 point, out Vector3 normal)
            => Step(actorId, dir, step, ground, checkWall, layers, ref moved, out point, out normal);

        private static IEnumerator Move(ulong actorId, ulong owner, ulong run, uint wall, Vector3 dir, float distance,
            float duration, HitKnockbackSettings.CurveMode curve, bool ground, bool checkWall, int layers)
        {
            float elapsed = 0f, moved = 0f;
            while (!HitReactionRunner.IsReactionInterrupted(owner, run) && GameManager.FindEntityInstance(actorId))
            {
                elapsed = Mathf.Min(duration, elapsed + UnitHitLagDriver.EffectiveDeltaTime(actorId));
                float planned = distance * HitKnockbackSettings.Progress(curve, elapsed, duration);
                float step = Mathf.Max(0f, planned - moved);
                if (step > 0f && Step(actorId, dir, step, ground, checkWall, layers, ref moved, out var point, out var normal))
                {
                    HitReactionRunner.CompleteWallOutput(owner, run, wall, point, normal, Mathf.Max(0f, distance - moved));
                    yield break;
                }
                if (elapsed >= duration) break;
                yield return null;
            }
            HitReactionRunner.CompleteWallOutput(owner, run, wall);
        }

        private static bool Step(ulong actorId, Vector3 dir, float step, bool ground, bool checkWall, int layers,
            ref float moved, out Vector3 point, out Vector3 normal)
        {
            var actor = GameManager.FindEntityInstance(actorId);
            // Transform-driven actors and obstacles can move several render frames between physics ticks.
            if (checkWall || ground) Physics.SyncTransforms();
            var scene = actor.gameObject.scene.GetPhysicsScene();
            var controller = actor.GetComponent<CharacterController>();
            var body = actor.GetComponent<Rigidbody>();
            var collider = controller && controller.enabled ? controller : actor.GetComponent<Collider>();
            var start = body && !(controller && controller.enabled) ? body.position : actor.transform.position;
            var bounds = collider && collider.enabled ? collider.bounds : new Bounds(start + Vector3.up * .85f, new Vector3(.5f, 1.7f, .5f));
            float radius = Mathf.Max(.02f, Mathf.Max(bounds.extents.x, bounds.extents.z));
            point = normal = default;
            bool blocked = false;
            if (checkWall)
            {
                // Back up by the skin so a flush wall is also visible to the sweep.
                int count = Query(scene, bounds.center - dir * Skin, radius, dir, step + Skin * 2f, layers);
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    var hit = hits[i];
                    if (hit.distance >= nearest || !Solid(hit, actor) || Mathf.Abs(hit.normal.y) > .7f) continue;
                    var flat = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
                    if (Vector3.Dot(flat, -dir) < .5f) continue;
                    blocked = true;
                    nearest = hit.distance;
                    point = hit.point;
                    normal = flat;
                }
                if (blocked) step = SafeTravel(step, nearest);
            }

            var delta = dir * step;
            if (ground)
            {
                var foot = bounds.center + delta;
                foot.y = bounds.min.y;
                const float snap = .35f;
                int count = Query(scene, foot + Vector3.up * snap, 0f, Vector3.down, 2f * snap, SGD_Settings.Instance.GroundLayer);
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    var hit = hits[i];
                    if (hit.distance >= nearest || hit.normal.y < .5f || !Solid(hit, actor)) continue;
                    nearest = hit.distance;
                    delta.y = hit.point.y - foot.y;
                }
            }
            if (controller && controller.enabled)
            {
                float minimum = controller.minMoveDistance;
                controller.minMoveDistance = 0f;
                try { controller.Move(delta); }
                finally { if (controller) controller.minMoveDistance = minimum; }
                moved += Mathf.Max(0f, Vector3.Dot(actor.transform.position - start, dir));
            }
            else
            {
                // MovePosition queues a physics tick and can discard earlier render-frame steps.
                if (body) body.position = start + delta;
                else actor.transform.position = start + delta;
                moved += step;
            }
            return blocked;
        }

        internal static float SafeTravel(float step, float sweepDistance) => Mathf.Clamp(sweepDistance - 2f * Skin, 0f, step);

        private static bool Solid(RaycastHit hit, EntityComponent actor) =>
            hit.collider && !hit.collider.transform.IsChildOf(actor.transform) &&
            !hit.collider.GetComponentInParent<EntityComponent>() && !hit.collider.GetComponentInParent<SoftKitty.MasterCombatCore.DamageReciever>();

        private static int Query(PhysicsScene scene, Vector3 origin, float radius, Vector3 dir, float distance, int layers)
        {
            while (true)
            {
                int count = radius > 0f
                    ? scene.SphereCast(origin, radius, dir, hits, distance, layers, QueryTriggerInteraction.Ignore)
                    : scene.Raycast(origin, dir, hits, distance, layers, QueryTriggerInteraction.Ignore);
                if (count < hits.Length) return count;
                System.Array.Resize(ref hits, hits.Length * 2);
            }
        }
    }
}
