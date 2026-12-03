using System.Collections.Generic;
using Kind = SoftKitty.SkillDamageFlow.Kind;
using Stage = SoftKitty.SkillDamageFlow.Stage;
using Timing = SoftKitty.HitReactionSubTiming;

namespace SoftKitty
{
    // One observer per damage segment. The generated program advances Stage only after
    // the preceding formula has returned, so a failed modifier never emits completion.
    internal sealed class HitReactionStageDispatch
    {
        internal struct Notice
        {
            internal string stageId;
            internal Timing timing;
            internal float raw, absorbed, lost;
            internal bool critical, lethal;
        }

        private readonly IReadOnlyList<Stage> stages;
        private readonly Dictionary<string, float> variables;
        private readonly System.Action<Notice> dispatch;
        private List<Notice> pending;
        private Stage stage;
        private int cursor;
        private bool confirmed, applied, critical;

        internal HitReactionStageDispatch(IReadOnlyList<Stage> stages, Dictionary<string, float> variables, System.Action<Notice> dispatch)
        {
            this.stages = stages;
            this.variables = variables;
            this.dispatch = dispatch;
            // BaseDamage itself can read these inputs. Reset before either calculator evaluates it.
            variables["hit.isCrit"] = variables["hit.critical"] = 0f;
        }

        internal void Begin()
        {
            stage = stages[0];
            cursor = 1;
        }

        internal void Enter(string id, float raw, float absorbed)
        {
            if (stage?.kind == Kind.ModifyDamage && (applied || !stage.conditionChance))
                Emit(applied ? Timing.ModifyChanceTriggered : Timing.ModifyCompleted, raw, absorbed);
            stage = null;
            while (cursor < stages.Count)
            {
                var candidate = stages[cursor++];
                if (candidate.id == id) { stage = candidate; break; }
            }
            applied = false;
        }

        internal void ModifierRoll(bool pass)
        {
            applied = pass;
            if (pass && stage?.markCritical == true)
            {
                critical = true;
                variables["hit.isCrit"] = variables["hit.critical"] = 1f;
            }
        }

        internal void HitRoll(bool pass, float damage, float absorbed)
        {
            if (pass) Emit(Timing.HitChancePass, damage, absorbed);
        }

        internal void Miss(float damage)
        {
            pending?.Clear();
            confirmed = true;
            Emit(Timing.HitChanceMiss, damage, 0f);
        }

        internal void Confirm()
        {
            confirmed = true;
            if (pending == null) return;
            foreach (var notice in pending) dispatch(notice);
            pending.Clear();
        }

        internal void Vulnerability(float damage, float absorbed) => Emit(Timing.VulnerabilityApplied, damage, absorbed);

        internal void Shield(float incoming, float absorbed)
        {
            if (absorbed <= 0f) return;
            // ShieldAbsorption returns min(available shield, incoming). Any excess exhausts it.
            float remaining = incoming - absorbed;
            Emit(remaining <= .0001f ? Timing.ShieldAbsorbedAll : Timing.ShieldBroken, remaining, absorbed);
        }

        internal void Health(float damage, float absorbed, float lost, bool lethal)
        {
            Emit(lost > 0f ? Timing.HealthLost : Timing.ZeroHealthLoss, damage, absorbed, lost, lethal);
            if (lethal) Emit(Timing.LethalHit, damage, absorbed, lost, true);
        }

        private void Emit(Timing timing, float raw, float absorbed, float lost = 0f, bool lethal = false)
        {
            if (stage == null || dispatch == null) return;
            var notice = new Notice { stageId = stage.id, timing = timing, raw = raw, absorbed = absorbed,
                lost = lost, critical = critical, lethal = lethal };
            if (confirmed) dispatch(notice);
            else (pending ??= new List<Notice>()).Add(notice);
        }
    }
}
