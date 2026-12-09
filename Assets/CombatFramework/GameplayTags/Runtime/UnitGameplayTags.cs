using System;
using Taco.Gameplay;
using UnityEngine;

namespace SoftKitty
{
    [Serializable]
    public struct UnitTagQuery
    {
        public string guid;
        // Retains an exact pre-library collision filter if there is no matching definition.
        public string legacyKey;
        public bool exclude, includeChildren;
        public bool Matches(Entity unit) => UnitGameplayTags.Matches(unit, this);
    }

    public static class UnitGameplayTags
    {
        // Native TagCompare reads by index. Removing an interior tag must not shift later slots.
        private const string VacantPrefix = "@unit-tag-empty/";
        public static bool IsVacant(string value) => value != null && value.StartsWith(VacantPrefix, StringComparison.Ordinal);
        private static string VacantSlot(string key)
        {
            // Native faction comparisons read a fixed slot even if the unit switches sides.
            string slot = key == "friendly" || key == "hostile" ? "faction" : "tag/" + Uri.EscapeDataString(key ?? "");
            return VacantPrefix + slot + "/";
        }

        public static void RemoveAt(Entity unit, int index)
        {
            string key = unit.Tags[index];
            if (!IsVacant(key)) SkillTagRuntime.SetBaselineTag(unit, key, false);
            if (!IsVacant(key) && SkillTagRuntime.GetScopedCount(unit, key) > 0) return;
            string removed = PassiveSkillRunner.HasActivePassives ? key : null;
            RemoveSlot(unit, index);
            if (removed != null && !IsVacant(removed) && !unit.Tags.Contains(removed))
                CombatPassiveEventBus.NotifyUnitTagChanged(unit, removed, true);
        }

        private static void RemoveSlot(Entity unit, int index)
        {
            if (index == unit.Tags.Count - 1) unit.Tags.RemoveAt(index);
            else unit.Tags[index] = VacantSlot(unit.Tags[index]) + Guid.NewGuid().ToString("N");
            while (unit.Tags.Count > 0 && IsVacant(unit.Tags[unit.Tags.Count - 1])) unit.Tags.RemoveAt(unit.Tags.Count - 1);
        }

        internal static void AddScopedSlot(Entity unit, string key)
        {
            if (unit == null || string.IsNullOrEmpty(key) || unit.Tags.Contains(key)) return;
            string prefix = VacantSlot(key);
            int vacant = unit.Tags.FindIndex(tag => tag != null && tag.StartsWith(prefix, StringComparison.Ordinal));
            if (vacant < 0) unit.Tags.Add(key);
            else unit.Tags[vacant] = key;
            if (PassiveSkillRunner.HasActivePassives) CombatPassiveEventBus.NotifyUnitTagChanged(unit, key, false);
        }

        internal static void RemoveScopedSlot(Entity unit, string key)
        {
            if (unit == null || string.IsNullOrEmpty(key)) return;
            int index = unit.Tags.LastIndexOf(key);
            if (index < 0) return;
            do
            {
                RemoveSlot(unit, index);
                index = unit.Tags.LastIndexOf(key);
            } while (index >= 0);
            if (PassiveSkillRunner.HasActivePassives) CombatPassiveEventBus.NotifyUnitTagChanged(unit, key, true);
        }

        public static void Set(Entity unit, string guid, bool remove)
        {
            var definition = GameplayTagData.Shared?.Find(guid);
            if (unit == null || definition == null) return;
            var key = definition.StorageKey;
            if (remove)
            {
                SkillTagRuntime.SetBaselineTag(unit, key, false);
                if (SkillTagRuntime.GetScopedCount(unit, key) > 0) return;
                RemoveScopedSlot(unit, key);
            }
            else
            {
                SkillTagRuntime.SetBaselineTag(unit, key, true);
                AddScopedSlot(unit, key);
            }
        }

        public static bool Matches(Entity unit, UnitTagQuery query)
        {
            if (unit == null) return false;
            if (string.IsNullOrEmpty(query.guid) && !string.IsNullOrEmpty(query.legacyKey))
                return query.exclude != unit.hasMatchingTag(query.legacyKey);
            var library = GameplayTagData.Shared;
            var wanted = library ? library.Find(query.guid) : null;
            if (wanted == null) return false;
            bool found = unit.hasMatchingTag(wanted.StorageKey);
            if (!found && query.includeChildren)
            {
                foreach (var key in unit.Tags)
                    if (library.FromStorage(key) is GameplayTagInfo t && GameplayTagData.IsAtOrBelow(t.Name, wanted.Name))
                    {
                        found = true;
                        break;
                    }
            }
            return query.exclude ? !found : found;
        }
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class TargetUnitTag : TargetFilter
    {
        [InspectorName("Unit Tag")] public UnitTagQuery query;
        public override string Label => "候选 Unit 标签判断";
        public override bool Matches(TargetCandidate c) => query.Matches(c.Entity);
    }
}
