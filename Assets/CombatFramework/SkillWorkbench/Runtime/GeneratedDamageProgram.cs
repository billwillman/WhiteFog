using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // The generated iterator suspends before confirmed-hit side effects. The skill host owns time and commits HP.
    public abstract class GeneratedDamageProgram
    {
        // Generated programs are stateless. Every hit supplies its own Inputs to Calculate.
        private static readonly Dictionary<string, Lazy<GeneratedDamageProgram>> programs =
            new Dictionary<string, Lazy<GeneratedDamageProgram>>(StringComparer.Ordinal);

        protected static void RegisterFactory(string id, Func<GeneratedDamageProgram> create)
        {
            // Editor load and entering Play Mode can both register the same module in one domain.
            if (!programs.ContainsKey(id))
                programs.Add(id, new Lazy<GeneratedDamageProgram>(create));
        }

        public static GeneratedDamageProgram Resolve(string id)
        {
            if (!string.IsNullOrEmpty(id) && programs.TryGetValue(id, out var program)) return program.Value;
            throw new InvalidOperationException("结算模块未注册，请在工作台重新生成结算 C# 并等待编译：" + id);
        }

        public enum Checkpoint { Confirmed, Miss, Commit }
        public abstract string Revision { get; }
        public abstract IEnumerator<Checkpoint> Calculate(Inputs input);

        public sealed class Inputs
        {
            private GraphRuntimeState state;
            private readonly SkillCalculation calculation;
            private readonly WeakReference<AttributeData> standaloneHealth;
            private AttributeData Health => state.RootState.GetInvolvedEntity("Target")?.GetAttributeData("chp") ??
                (standaloneHealth != null && standaloneHealth.TryGetTarget(out var value) ? value : null);
            private readonly CombatRoll segment;
            private readonly float segmentPercent;
            public float Damage, Absorbed;
            public CombatRoll Key;
            internal HitReactionStageDispatch Reactions;

            public Inputs(SkillCalculation calculation, RootRuntimeState root, SkillAttributeSnapshot snapshot,
                AttributeData health, CombatRoll targetKey, int ordinal, float segmentPercent)
            {
                this.calculation = calculation;
                if (health != null && !root.HasEntityBinding("Target"))
                    standaloneHealth = new WeakReference<AttributeData>(health);
                this.segmentPercent = segmentPercent;
                state.RootState = root;
                state.CasterSnapshot = snapshot;
                segment = targetKey.With((uint)ordinal);
                Key = targetKey.With("damage");
                root.DynamicVariableDic["hit.share"] = 1f;
            }

            public bool Enabled(string id) => calculation.IsStageEnabled(id);
            public void Base(float value)
            {
                Reactions?.Begin();
                state.RootState.DynamicVariableDic["hit.total"] = Damage = Mathf.Max(0f, Finite(value));
            }
            public void Stage(string id)
            {
                Reactions?.Enter(id, Damage, Absorbed);
                var vars = state.RootState.DynamicVariableDic;
                vars["hit.raw"] = vars["hit.value"] = Damage;
                Key = segment.With(id);
            }
            public float SetShare() => state.RootState.DynamicVariableDic["hit.share"] = segmentPercent * .01f;
            public bool Hits(float probability)
            {
                bool pass = Pass(Finite(probability), segment.With("hit"));
                Reactions?.HitRoll(pass, Damage, Absorbed);
                return pass;
            }

            public bool Applies(float probability, CombatRoll stageKey)
            {
                bool pass = Pass(Finite(probability), stageKey.With("apply"));
                Reactions?.ModifierRoll(pass);
                return pass;
            }
            private static bool Pass(float p, CombatRoll roll) => p > 0f && (p >= 1f || roll.Unit < p);
            public float Vulnerability()
            {
                float value = SkillDefence.ApplyVulnerability(Health, Mathf.Max(0f, Damage), out bool active);
                if (active) Reactions?.Vulnerability(value, Absorbed);
                return value;
            }
            public float Shield()
            {
                float amount = SkillDefence.ShieldAbsorption(Health, Damage);
                Reactions?.Shield(Damage, amount);
                return amount;
            }

            public float Attribute(EntityClass selector, string key)
            {
                var entity = selector.GetEntity(state);
                if (entity == null && !state.RootState.isHitReaction && !state.HasSnapshotFor(null, selector))
                    throw new InvalidOperationException("无法读取实体属性 " + key);
                return state.ReadAttribute(entity, selector, key);
            }
            public float BuffState(EntityClass selector, BuffValueScope scope, BuffValueMetric metric,
                string key, string variableUid, float fallback) =>
                Entity.EvaluateBuffState(selector.GetEntity(state), scope, metric, key, variableUid, fallback);

            public float Parameter(string key, float fallback)
            {
                if (state.RootState.DynamicVariableDic.TryGetValue(key, out var value)) return value;
                if (key.StartsWith("level.", StringComparison.Ordinal) || key.StartsWith("hit.", StringComparison.Ordinal))
                    throw new InvalidOperationException("缺少输入 " + key);
                return fallback;
            }
            public float Random(string uid, float min, float max) => Key.With("variable").With(uid).Range(min, max);
            public static float Finite(float value) => float.IsNaN(value) || float.IsInfinity(value)
                ? throw new InvalidOperationException("公式结果不是有限数值。") : value;
        }

        internal static bool Advance(IEnumerator<Checkpoint> execution, SkillPlayback host, out Checkpoint checkpoint, out bool failed)
        {
            failed = false;
            try
            {
                if (execution.MoveNext()) { checkpoint = execution.Current; return true; }
            }
            catch (Exception e) { failed = true; Debug.LogError(host.name + " · 伤害流程：" + e.Message, host); }
            checkpoint = default;
            return false;
        }
    }
}
