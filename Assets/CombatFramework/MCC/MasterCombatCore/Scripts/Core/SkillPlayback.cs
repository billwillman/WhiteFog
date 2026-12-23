using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace SoftKitty
{
    public sealed class SkillPlayback : MonoBehaviour
    {
        // Capture this handler per launch so an in-flight projectile keeps its own cast result.
        public System.Action<Entity, Entity> OriginalProjectileImpact { get; set; }

        public static void ApplyIncomingDamage(Entity source, Entity target, float amount)
        {
            if (target == null || !target.AvailableForInteraction || amount <= 0) return;
            var health = target.GetAttributeData("chp");
            if (health == null) return;
            ApplySettledDamage(source, target, health, SkillDefence.Incoming(health, amount));
        }

        internal static void ApplySettledDamage(Entity source, Entity target, AttributeData health, float amount)
        {
            float hp = target.GetAttributeFloat("chp");
            float loss = Mathf.Clamp(amount, 0, Mathf.Max(0, hp));
            if (loss <= 0) return;
            health.SetValue(hp - loss, source);
            target.OnEntityEvent("Damage", loss, source, false);
        }

        // Preserve the values used by previously authored graphs.
        public enum Style { Direct = 0, Sword = 1, Orb = 2, Mist = 3, Projectile = 4 }
        private int running;
        private int scheduled;
        private double retireAt = double.PositiveInfinity;
        private List<IEnumerator> afterAnimation;
        public bool Busy => running > 0 || scheduled > 0 || afterAnimation?.Count > 0;

        public static int LegacyCoroutineLaunchCount { get; private set; }
        internal static void CountLegacyCoroutine() => LegacyCoroutineLaunchCount++;
        internal static void ResetDiagnosticCounters() => LegacyCoroutineLaunchCount = 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticDiagnostics()
        {
            LegacyCoroutineLaunchCount = 0;
            projectileHosts.Clear();
        }

        internal void RetainScheduled() => scheduled++;
        internal void ReleaseScheduled() => scheduled = Mathf.Max(0, scheduled - 1);

        internal static object WaitSeconds(float seconds)
            => GameSkillPaths.UseCoroutineFreeScheduler ? (object)new SkillWaitSeconds(seconds) : new WaitForSeconds(seconds);

        internal void SampleAfterAnimation(IEnumerator window)
        {
            (afterAnimation ??= new List<IEnumerator>()).Add(window);
        }

        public static SkillPlayback On(GraphInstance instance)
        {
            var host = instance.GetComponent<SkillPlayback>();
            return host ? host : instance.gameObject.AddComponent<SkillPlayback>();
        }

        internal static void EnsureResourceLoader(GameObject owner)
        {
            if (!owner.TryGetComponent<BaseResLoaderAsyncMono>(out _))
                owner.AddComponent<BaseResLoaderAsyncMono>();
        }

        private static readonly Dictionary<Scene, SkillPlayback> projectileHosts = new Dictionary<Scene, SkillPlayback>();
        private Scene projectileScene;

#if UNITY_EDITOR
        public static event System.Action<GameObject> TemporaryObjectCreated;
#endif
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        public static void TrackTemporaryObject(GameObject obj)
        {
#if UNITY_EDITOR
            TemporaryObjectCreated?.Invoke(obj);
#endif
        }

        // A launched projectile lives in its scene, independently of the graph or actor that fired it.
        public SkillPlayback ProjectileHost()
        {
            var scene = gameObject.scene;
            if (projectileHosts.TryGetValue(scene, out var host) && host && host.isActiveAndEnabled) return host;
            var go = new GameObject("在途技能投射物");
            SceneManager.MoveGameObjectToScene(go, scene);
            host = go.AddComponent<SkillPlayback>();
            host.projectileScene = scene;
            projectileHosts[scene] = host;
            TrackTemporaryObject(go);
            return host;
        }

        private void OnDestroy()
        {
            if (projectileHosts.TryGetValue(projectileScene, out var host) && host == this)
                projectileHosts.Remove(projectileScene);
        }

        public void ScheduleReleases(GraphRuntimeState cast, Entity caster, float wait, int count, float interval, System.Action release)
        {
            if ((cast.isPassiveHost || cast.deathrattleCast) && wait <= 0f && count == 1)
            {
                if (!cast.CastInterrupted) release();
                return;
            }
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleReleases(this, cast, caster?.RuntimeId ?? 0, wait, count, interval, release);
                return;
            }
            Schedule(WaitForRelease(cast, caster?.RuntimeId ?? 0, wait, count, interval, release));
        }

        private static IEnumerator WaitForRelease(GraphRuntimeState cast, ulong casterId, float wait, int count,
            float interval, System.Action release)
        {
            float due = Time.time + Mathf.Max(0f, wait);
            for (int i = 0; i < count; i++)
            {
                // Keep the initial frame boundary of the graph's action scheduler.
                do
                {
                    yield return null;
                    bool released = (cast.projectileContact || cast.deathrattleCast || cast.isPassiveHost || cast.isBuffTick) &&
                        cast.CasterSnapshot != null &&
                        (casterId == 0 || casterId == cast.CasterSnapshot.DealerId);
                    if (cast.CastInterrupted || (!released && GameManager.GetEntityByRuntimeId(casterId)?.AvailableForInteraction != true &&
                        !cast.AllowsPresentation(casterId))) yield break;
                    if (cast.TimingOwnerId != 0)
                        due += Time.deltaTime - UnitHitLagDriver.EffectiveDeltaTime(cast.TimingOwnerId);
                } while (Time.time < due);
                release();
                due = Time.time + Mathf.Max(.01f, interval);
            }
        }

        public static Entity ReadEntity(Action action, int port, GraphRuntimeState state)
        {
            var sources = action.inputPort[port].connectedNodes;
            return sources.Count == 0 ? null : sources[0].GetEntity(state);
        }

        public static EntityComponent FindActor(Entity entity)
            => GameManager.FindEntityInstance(entity);

        public static Vector3 Position(Entity entity, EntityComponent actor)
            => (actor ? actor.transform.position : entity.Position) + Vector3.up * 1.1f;

        public void RetireAfter(float seconds)
        {
            retireAt = CombatClock.Now() + seconds;
            TrackTemporaryObject(gameObject);
        }

        public static float EstimateMaxChainSeconds(Root root)
        {
            if (root == null) return 0f;
            var nodes = new Dictionary<string, NodeBase>();
            if (root.Actions != null)
                foreach (var a in root.Actions)
                    if (a != null && !string.IsNullOrEmpty(a.Uid)) nodes[a.Uid] = a;
            if (root.Branchs != null)
                foreach (var b in root.Branchs)
                    if (b != null && !string.IsNullOrEmpty(b.Uid)) nodes[b.Uid] = b;

            static float NodeOwnSpan(Action a)
            {
                if (a.ClassName == "BoneHitbox" && a.boneHitbox != null)
                    return Mathf.Max(0f, a.boneHitbox.seconds) + (FormulaImpactAction.SegmentCount(a) - 1) * Mathf.Max(.01f, a.Interval);
                if (a.ClassName == "SampleAreaPoints")
                    return SampleAreaPointsAction.EstimateEmissionSpan(a) +
                        (a.Type == ActionType.For_X_Seconds ? Mathf.Max(0f, a.KeepTime) :
                         a.Type == ActionType.Multiple_Time ? Mathf.Max(0, a.Count - 1) * Mathf.Max(.01f, a.Interval) : 0f);
                if (a.Type == ActionType.For_X_Seconds) return Mathf.Max(0f, a.KeepTime);
                if (a.Type == ActionType.Multiple_Time) return Mathf.Max(0, a.Count - 1) * Mathf.Max(.01f, a.Interval);
                return 0f;
            }

            var memo = new Dictionary<string, float>();
            var visiting = new HashSet<string>();

            float Measure(NodeBase node)
            {
                if (node == null) return 0f;
                string key = node.Uid ?? "";
                if (key.Length > 0 && memo.TryGetValue(key, out float cached)) return cached;
                if (key.Length > 0 && !visiting.Add(key)) return 0f;

                float own = node is Action act ? Mathf.Max(0f, act.WaitTime) + NodeOwnSpan(act) : 0f;
                float maxChild = 0f;
                if (node.outputPort != null)
                {
                    foreach (var port in node.outputPort)
                    {
                        if (port == null || (port.Type != "RootOut" && port.Type != "BranchOutAction") || port.uid == null) continue;
                        foreach (var link in port.uid)
                        {
                            if (string.IsNullOrEmpty(link)) continue;
                            int hash = link.IndexOf('#');
                            string childUid = hash >= 0 ? link.Substring(0, hash) : link;
                            if (nodes.TryGetValue(childUid, out var child))
                                maxChild = Mathf.Max(maxChild, Measure(child));
                        }
                    }
                }

                float total = own + maxChild;
                if (key.Length > 0)
                {
                    visiting.Remove(key);
                    memo[key] = total;
                }
                return total;
            }

            float max = Measure(root);
            if (root.Actions != null)
                foreach (var a in root.Actions)
                    if (a != null) max = Mathf.Max(max, Measure(a));
            return max;
        }
        private void LateUpdate()
        {
            // Animator has written this frame's bone transforms. Keep simultaneous swings in release order.
            int count = afterAnimation?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                try { if (afterAnimation[i].MoveNext()) continue; }
                catch (System.Exception error) { Debug.LogException(error, this); }
                (afterAnimation[i] as System.IDisposable)?.Dispose();
                afterAnimation.RemoveAt(i--);
                count--;
            }
            if (!Busy && CombatClock.Now() >= retireAt) Destroy(gameObject);
        }

        // Commit an immediate passive impact up to its first authored wait in the caller's stack.
        internal void ScheduleImpact(IEnumerator routine, bool synchronous)
        {
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleRoutine(this, routine, synchronous);
                return;
            }
            if (!synchronous) { Schedule(routine); return; }
            if (routine.MoveNext()) Schedule(ResumeImpact(routine));
            else (routine as System.IDisposable)?.Dispose();
        }

        private static IEnumerator ResumeImpact(IEnumerator routine)
        {
            try { do { yield return routine.Current; } while (routine.MoveNext()); }
            finally { (routine as System.IDisposable)?.Dispose(); }
        }

        public void Schedule(IEnumerator routine)
        {
            LegacyCoroutineLaunchCount++;
            StartCoroutine(Track(routine));
        }
        private IEnumerator Track(IEnumerator routine)
        {
            running++;
            try { yield return routine; }
            finally { running--; }
        }

        private const string TraceMaterialAddress = "Resources/表现资源/Common/MccSkillTrace.mat";

        private LineRenderer Trace(string label, Color color, float width, bool loop)
        {
            var go = new GameObject(label, typeof(BaseResLoaderAsyncMono));
            go.transform.SetParent(transform, false);
            var loader = go.GetComponent<BaseResLoaderAsyncMono>();
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = loop;
            line.widthMultiplier = width;
            if (GameSkillPaths.UseAsyncPresentation)
                loader.LoadMaterialAsync(TraceMaterialAddress, line);
            else
                loader.LoadMaterial(line, TraceMaterialAddress);
            line.enabled = line.sharedMaterial != null;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            line.SetPropertyBlock(properties);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private static Vector3[] Ring(float radius, bool vertical)
        {
            var points = new Vector3[40];
            for (int i = 0; i < points.Length; i++)
            {
                float angle = i * Mathf.PI * 2 / points.Length;
                float a = Mathf.Cos(angle) * radius, b = Mathf.Sin(angle) * radius;
                points[i] = vertical ? new Vector3(a, b, 0) : new Vector3(a, 0, b);
            }
            return points;
        }

        internal LineRenderer CreateTraceLine(string label, Color color, float width, bool loop) => Trace(label, color, width, loop);
        internal static Vector3[] BuildRingShape(float radius, bool vertical) => Ring(radius, vertical);
        internal static Vector3 ComputeSignalPosition(EntityComponent actor, Vector3 fallback, bool shield) => SignalPosition(actor, fallback, shield);

        public void Signal(EntityComponent actor, Vector3 point, string label, float seconds, Color color)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.SchedulePulse(this, new SkillEntityHandle(actor), point, label, Mathf.Max(.05f, seconds), color);
                return;
            }
            Schedule(Pulse(new SkillEntityHandle(actor), point, label, Mathf.Max(.05f, seconds), color));
        }

        private IEnumerator Pulse(SkillEntityHandle owner, Vector3 point, string label, float seconds, Color color)
        {
            var line = Trace(label, color, .06f, true);
            bool shield = label == "护盾";
            var shape = Ring(shield ? 1f : .75f, shield);
            line.positionCount = shape.Length;
            line.SetPositions(shape);
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                if (!line.enabled && line.sharedMaterial) line.enabled = true;
                line.transform.position = SignalPosition(owner.Actor, point, shield);
                line.transform.localScale = Vector3.one * (shield ? 1 : .65f + t / seconds);
                if (shield) line.transform.rotation = Quaternion.Euler(0, t * 170, 0);
                yield return null;
            }
            Destroy(line.gameObject);
        }

        private static Vector3 SignalPosition(EntityComponent actor, Vector3 fallback, bool shield)
            => actor ? actor.transform.position + Vector3.up * (shield ? 1f : .22f) : fallback;

        internal static bool CanSettle(Style style, Entity recipient, EntityComponent actor)
        {
            if (recipient == null || GameManager.GetEntityByRuntimeId(recipient.RuntimeId) != recipient || !recipient.AvailableForInteraction)
                return false;
            if (actor) return actor.mData == recipient && SkillProjectile.IsLive(actor);
            return style == Style.Direct && (!recipient.Attributes.Exists(a => a.uid == "chp") || recipient.GetAttributeFloat("chp") > 0);
        }

        public IEnumerator Flight(Style style, Vector3 start, Entity target, EntityComponent actor, float seconds, float arc)
            => Flight(style, start, target, actor, seconds, arc, new SkillProjectile(), null, null);

        internal IEnumerator Flight(Style style, Vector3 start, Entity target, EntityComponent actor, float seconds, float arc,
            SkillProjectile hitBox, Entity source, System.Action<EntityComponent> onContact)
            => Flight(style, start, new SkillEntityHandle(target), new SkillEntityHandle(actor), seconds, arc, hitBox,
                new ProjectileSource(source), onContact);

        private IEnumerator Flight(Style style, Vector3 start, SkillEntityHandle target, SkillEntityHandle aim, float seconds, float arc,
            SkillProjectile hitBox, ProjectileSource source, System.Action<EntityComponent> onContact)
        {
            Color color = style switch
            {
                Style.Sword => Color.cyan,
                Style.Orb => new Color(1,.55f,.12f),
                Style.Projectile => Color.white,
                _ => new Color(.55f,1,.25f)
            };
            if (target.Value == null) yield break;
            LineRenderer line = null;
            if (!GameSkillPaths.PresentationDisabled)
            {
                line = Trace(style.ToString(), color, style == Style.Mist ? .17f : .09f, true);
                var shape = style == Style.Sword
                    ? new[] { new Vector3(0,0,.75f), new Vector3(.12f,0,-.24f), new Vector3(.22f,0,-.31f), new Vector3(0,0,-.5f), new Vector3(-.22f,0,-.31f), new Vector3(-.12f,0,-.24f) }
                    : Ring(style == Style.Mist ? .36f : .25f, true);
                line.positionCount = shape.Length;
                line.SetPositions(shape);
                line.transform.position = start;
            }
            Vector3 point = start;
            Quaternion facing = transform.rotation;
            float time = 0;
            var physics = gameObject.scene.GetPhysicsScene();
            var query = new SkillProjectile.HitQuery(hitBox, source, aim, physics, null);
            SkillEntityHandle contact = default;
            Vector3 end = Position(target.Value, aim.Actor);
            try
            {
                while (!query.designated || query.AimIsLive)
                {
                    float nextTime = Mathf.Min(seconds, time + CombatClock.DeltaTime);
                    float u = seconds > 0 ? nextTime / seconds : 1;
                    if (query.AimIsLive) end = Position(target.Value, aim.Actor);
                    var next = Vector3.Lerp(start, end, u) + Vector3.up * (4 * arc * u * (1 - u));
                    Vector3 direction = next - point;
                    if (direction.sqrMagnitude > .000001f) facing = Quaternion.LookRotation(direction);
                    contact = new SkillEntityHandle(hitBox.Contact(query, point, next, facing, time, nextTime, out var hitPoint));
                    point = contact.Id != 0 ? hitPoint : next;
                    if (style != Style.Sword && style != Style.Projectile)
                        facing *= Quaternion.AngleAxis(nextTime * 260, Vector3.up);
                    if (line)
                    {
                        if (!line.enabled && line.sharedMaterial) line.enabled = true;
                        line.transform.SetPositionAndRotation(point, facing);
                    }
                    if (contact.Id != 0 || nextTime >= seconds) break;
                    time = nextTime;
                    yield return null;
                }
                onContact?.Invoke(contact.Actor);
            }
            finally { if (line) Destroy(line.gameObject); }
        }
    }
}
