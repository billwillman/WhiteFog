using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [DefaultExecutionOrder(-90)]
    public sealed class UnitHitLagDriver : MonoBehaviour
    {
        private sealed class Lag
        {
            public int scene;
            public float remaining, recover, minimum, scale = 1f;
            public double accumulatedDelay;
            // An asynchronously replaced model can have a different baseline from the old model.
            public readonly Dictionary<int, float> animatorSpeeds = new();
            public readonly HashSet<(ulong attacker, uint cast, string action)> applied = new();
        }

        private static readonly Dictionary<ulong, Lag> states = new();
        private readonly List<ulong> active = new();

        internal static bool HasLagHistory => states.Count != 0;

        public static float GetTimeScale(ulong entityRuntimeId) =>
            states.TryGetValue(entityRuntimeId, out var lag) ? lag.scale : 1f;
        public static float EffectiveDeltaTime(ulong entityRuntimeId) => Time.deltaTime * GetTimeScale(entityRuntimeId);
        internal static double AccumulatedDelay(ulong id) => states.TryGetValue(id, out var lag) ? lag.accumulatedDelay : 0d;

        public static void Apply(ulong entityRuntimeId, float holdSeconds, float recoverSeconds, float minSpeedScale = .1f,
            bool oncePerCast = false, ulong attackerRuntimeId = 0, uint sourceCastVersion = 0, string actionUid = "")
        {
            var actor = GameManager.FindEntityInstance(entityRuntimeId);
            if (!actor) return;
            float hold = Mathf.Clamp(holdSeconds, 0f, .4f);
            float recover = Mathf.Clamp(recoverSeconds, 0f, .4f - hold);
            if (hold + recover <= 0f) return;
            if (!states.TryGetValue(entityRuntimeId, out var lag))
                states.Add(entityRuntimeId, lag = new Lag { scene = actor.gameObject.scene.handle });
            if (oncePerCast && !lag.applied.Add((attackerRuntimeId, sourceCastVersion, actionUid))) return;
            var runner = HitReactionRunner.For(actor.gameObject.scene);
            if (!runner.TryGetComponent<UnitHitLagDriver>(out var driver)) driver = runner.gameObject.AddComponent<UnitHitLagDriver>();
            driver.enabled = true;
            if (!driver.active.Contains(entityRuntimeId)) driver.active.Add(entityRuntimeId);
            lag.remaining = hold + recover;
            lag.recover = recover;
            lag.scale = lag.minimum = Mathf.Clamp01(minSpeedScale);
            ApplyAnimationSpeed(actor, lag, lag.scale);
        }

        private static void ApplyAnimationSpeed(EntityComponent actor, Lag lag, float scale)
        {
            foreach (var animator in actor.GetComponentsInChildren<Animator>(true))
            {
                if (animator.GetComponentInParent<EntityComponent>() != actor) continue;
                int id = animator.GetInstanceID();
                if (!lag.animatorSpeeds.TryGetValue(id, out var baseline))
                {
                    baseline = animator.speed;
                    lag.animatorSpeeds.Add(id, baseline);
                }
                animator.speed = baseline * scale;
                if (animator.TryGetComponent<SkillClipPlayer>(out var clip)) clip.SetPlaySpeed(scale);
            }
            if (actor.TryGetComponent<HitReactionClipPlayer>(out var reaction)) reaction.SetPlaySpeed(scale);
        }

        private void Update()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                ulong id = active[i];
                if (!states.TryGetValue(id, out var lag)) { active.RemoveAt(i); continue; }
                var actor = GameManager.FindEntityInstance(id);
                if (!actor || lag.remaining <= 0f)
                {
                    Restore(actor, id, lag);
                    if (!actor) states.Remove(id);
                    active.RemoveAt(i);
                    continue;
                }
                lag.scale = lag.recover > 0f ? Mathf.Lerp(1f, lag.minimum, lag.remaining / lag.recover) : lag.minimum;
                lag.remaining -= Time.unscaledDeltaTime;
                lag.accumulatedDelay += Time.deltaTime - EffectiveDeltaTime(id);
            }
            if (active.Count == 0) enabled = false;
        }

        // Run after ordinary character-controller Updates and before Animator evaluation.
        internal void SyncAnimationSpeeds()
        {
            foreach (var id in active)
            {
                var actor = GameManager.FindEntityInstance(id);
                if (actor && states.TryGetValue(id, out var lag)) ApplyAnimationSpeed(actor, lag, lag.scale);
            }
        }

        private static void Restore(EntityComponent actor, ulong id, Lag lag)
        {
            if (lag.scale == 1f && lag.animatorSpeeds.Count == 0) return;
            if (actor && lag.animatorSpeeds.Count != 0) ApplyAnimationSpeed(actor, lag, 1f);
            lag.animatorSpeeds.Clear();
            lag.scale = 1f;
            SkillOwnedPrefabSlot.RestoreLag(id);
        }

        internal static void Clear(ulong id, EntityComponent actor)
        {
            if (!states.TryGetValue(id, out var lag)) return;
            Restore(actor, id, lag);
            states.Remove(id);
        }

        public static void ClearAll()
        {
            foreach (var id in new List<ulong>(states.Keys)) Clear(id, GameManager.FindEntityInstance(id));
        }

        private void OnDestroy()
        {
            int scene = gameObject.scene.handle;
            foreach (var id in new List<ulong>(states.Keys))
                if (states[id].scene == scene) Clear(id, GameManager.FindEntityInstance(id));
        }
    }
}
