using UnityEngine;

namespace SoftKitty
{
    public struct HitReactionContext
    {
        public ulong VictimRuntimeId, AttackerRuntimeId;
        public SkillAttributeSnapshot AttackerSnapshot;
        public ISkillExternalTargetProvider ExternalTargets;
        public Vector3 HitPoint;
        private Vector3 direction;
        public float DamageAmount, RawDamage, ShieldAbsorbed, WallRemainingDistance;
        public bool IsCritical, IsLethal;
        public int HitSegment, ReactionDepth, SourceGraphInstanceId;
        public uint SourceCastVersion;
        public string TriggerStageUid;
        public ulong CombatEventSeed;
        internal PassiveTriggerContext passiveSource;

        public Entity Victim => GameManager.GetEntityByRuntimeId(VictimRuntimeId);
        public Entity Attacker => GameManager.GetEntityByRuntimeId(AttackerRuntimeId);

        internal void FreezeDirection() => direction = HitDirection;

        public Vector3 HitDirection
        {
            get
            {
                if (direction.sqrMagnitude > 0f) return direction;
                var victim = GameManager.FindEntityInstance(Victim);
                if (!victim) return Vector3.forward;
                var attacker = GameManager.FindEntityInstance(Attacker);
                var flat = Vector3.ProjectOnPlane(victim.transform.position -
                    (attacker ? attacker.transform.position : HitPoint), Vector3.up).normalized;
                if (flat.sqrMagnitude > 0f) return flat;
                flat = Vector3.ProjectOnPlane(-victim.transform.forward, Vector3.up).normalized;
                return flat.sqrMagnitude > 0f ? flat : Vector3.forward;
            }
            set => direction = Vector3.ProjectOnPlane(value, Vector3.up).normalized;
        }
    }
}
