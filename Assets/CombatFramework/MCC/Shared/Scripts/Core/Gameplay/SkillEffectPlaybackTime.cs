using UnityEngine;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class SkillEffectPlaybackTime : MonoBehaviour
    {
        public double StartedAt { get; private set; }
        public double ElapsedSeconds => System.Math.Max(0d, CombatClock.Now() - StartedAt);

        internal static void Bind(GameObject effect, double startedAt)
        {
            if (!effect.TryGetComponent<SkillEffectPlaybackTime>(out var timing))
                timing = effect.AddComponent<SkillEffectPlaybackTime>();
            timing.StartedAt = startedAt;
        }
    }
}
