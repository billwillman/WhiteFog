using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SoftKitty
{
    // A project-side cast gate. MCC's physical contact cooldown is independent of this ledger.
    public static class SkillCooldownService
    {
        private sealed class ActorState
        {
            internal SkillCooldownCatalog catalog;
            internal readonly Dictionary<SkillCooldownCatalog.Skill, float> expires = new Dictionary<SkillCooldownCatalog.Skill, float>();

            internal ActorState(Entity actor)
            {
                actor.RegisterEntityEventCallback(OnEvent);
            }

            internal void Use(SkillCooldownCatalog next)
            {
                if (catalog == next) return;
                catalog = next;
                expires.Clear();
            }

            internal float Remaining(SkillCooldownCatalog.Skill skill, float now)
                => skill != null && expires.TryGetValue(skill, out var end) ? Mathf.Max(0, end - now) : 0;

            private void OnEvent(string uid, float seconds, Entity entity, bool flag)
            {
                var rule = catalog ? catalog.FindEvent(uid) : null;
                if (rule == null || seconds <= 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
                float now = Time.time;
                foreach (var skill in catalog.skills)
                {
                    if (!SkillCooldownCatalog.Matches(skill, rule)) continue;
                    float left = Remaining(skill, now);
                    if (left <= 0) continue;
                    expires[skill] = now + Mathf.Max(0, left - seconds);
                }
            }
        }

        private static ConditionalWeakTable<Entity, ActorState> actors = new ConditionalWeakTable<Entity, ActorState>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => actors = new ConditionalWeakTable<Entity, ActorState>();

        public static int ModifyCooldown(SkillCooldownCatalog catalog, Entity actor, SkillCooldownModifySettings settings,
            float amount, CombatRoll roll)
        {
            if (!catalog || actor == null || settings == null || float.IsNaN(amount) || float.IsInfinity(amount)) return 0;
            amount = Mathf.Max(0f, amount);
            var state = actors.GetValue(actor, key => new ActorState(key));
            state.Use(catalog);
            float now = Time.time;
            var matches = new List<SkillCooldownCatalog.Skill>();
            SkillCooldownCatalog.Skill specific = null;
            bool release = false;
            try
            {
                if (settings.scope == SkillCooldownModifySettings.Scope.SpecificSkill && settings.targetSkill?.HasValue == true)
                    specific = catalog.Find(settings.targetSkill.LoadGraph(out release));
                foreach (var skill in catalog.skills)
                {
                    if (skill == null) continue;
                    if (settings.scope == SkillCooldownModifySettings.Scope.SpecificSkill &&
                        specific != skill &&
                        !(settings.targetSourceId > 0 && (skill.sourceId == settings.targetSourceId ||
                          skill.graph is OriginalSkillGraph original && original.sourceId == settings.targetSourceId))) continue;
                    if (settings.scope == SkillCooldownModifySettings.Scope.ByCooldownTag &&
                        (string.IsNullOrEmpty(settings.cooldownTag) || skill.tags?.Contains(settings.cooldownTag) != true)) continue;
                    if (state.Remaining(skill, now) <= 0f && (settings.mode != SkillCooldownModifySettings.Mode.ExtendFlatSeconds ||
                        settings.scope == SkillCooldownModifySettings.Scope.RandomCoolingSkill)) continue;
                    matches.Add(skill);
                }
            }
            finally { settings.targetSkill?.ReleaseGraph(release); }
            if (settings.scope == SkillCooldownModifySettings.Scope.RandomCoolingSkill && matches.Count > 1)
            {
                var selected = matches[roll.Index(matches.Count)];
                matches.Clear();
                matches.Add(selected);
            }
            float ratio = Mathf.Clamp(amount, 0f, 100f) * .01f;
            int changed = 0;
            foreach (var skill in matches)
            {
                float left = state.Remaining(skill, now);
                float next = settings.mode switch {
                    SkillCooldownModifySettings.Mode.ReduceFlatSeconds => left - amount,
                    SkillCooldownModifySettings.Mode.ReduceBasePercent => left - Mathf.Max(0f, skill.baseSeconds) * ratio,
                    SkillCooldownModifySettings.Mode.ReduceRemainingPercent => left * (1f - ratio),
                    SkillCooldownModifySettings.Mode.ResetCooldown => 0f,
                    SkillCooldownModifySettings.Mode.ExtendFlatSeconds => left + amount,
                    _ => left
                };
                next = Mathf.Max(0f, next);
                if (next == left) continue;
                state.expires[skill] = now + next;
                changed++;
            }
            return changed;
        }

        public static float Remaining(SkillCooldownCatalog catalog, Entity actor, GraphObject graph)
        {
            var entry = catalog ? catalog.Find(graph) : null;
            if (actor == null || entry == null) return 0;
            return actors.GetValue(actor, key => new ActorState(key)).Remaining(entry, Time.time);
        }

        public static bool TryCast(SkillCooldownCatalog catalog, CombatDamage damage, SkillCastTargets targets,
            Action<int, Entity, float, float> onSettled = null, SkillCastTrace trace = null)
        {
            if (!damage || targets.Dealer == null || targets.Skill != damage.mGraph) return false;
            var entry = catalog ? catalog.Find(targets.Skill) : null;
            var state = actors.GetValue(targets.Dealer, key => new ActorState(key));
            state.Use(catalog);
            if (state.Remaining(entry, Time.time) > 0) return false;
            // A synchronous cast passive can modify this cooldown in its own cast notification.
            if (PassiveSkillRunner.HasActivePassives && entry != null && entry.baseSeconds > 0)
            {
                bool accepted = false;
                state.expires[entry] = Time.time + entry.baseSeconds;
                try
                {
                    accepted = damage.TryCastSkill(targets, onSettled, trace);
                    return accepted;
                }
                finally { if (!accepted) state.expires.Remove(entry); }
            }
            if (!damage.TryCastSkill(targets, onSettled, trace)) return false;
            if (entry != null && entry.baseSeconds > 0)
                state.expires[entry] = Time.time + entry.baseSeconds;
            return true;
        }

        public static bool TryCast(SkillCooldownCatalog catalog, CombatDamage damage, Entity caster, Entity target,
            Action<int, Entity, float, float> onSettled = null, IReadOnlyList<Entity> extraTargets = null)
            => damage && TryCast(catalog, damage, SkillCastTargets.Resolve(damage.mGraph, caster, target, extraTargets), onSettled);
    }
}
