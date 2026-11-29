using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Taco.Gameplay;
using UnityEngine;

namespace SoftKitty
{
    [Serializable]
    public struct UnitTagQuery
    {
        public string guid;
        public bool exclude, includeChildren;
        public bool Matches(Entity unit) => UnitGameplayTags.Matches(unit, this);
    }

    public static class UnitGameplayTags
    {
        // MCC supplies the runtime Entity (including the copy for each multi-instance Unit).
        private static ConditionalWeakTable<Entity, HashSet<string>> held = new ConditionalWeakTable<Entity, HashSet<string>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState() => held = new ConditionalWeakTable<Entity, HashSet<string>>();

        public static void Set(Entity unit, string guid, bool remove)
        {
            if (unit == null || GameplayTagData.Shared?.Find(guid) == null) return;
            if (remove)
            {
                if (held.TryGetValue(unit, out var tags)) tags.Remove(guid);
            }
            else held.GetOrCreateValue(unit).Add(guid);
        }

        public static bool Matches(Entity unit, UnitTagQuery query)
        {
            var library = GameplayTagData.Shared;
            var wanted = library ? library.Find(query.guid) : null;
            if (unit == null || wanted == null) return false;
            bool found = false;
            if (held.TryGetValue(unit, out var tags))
            {
                found = tags.Contains(query.guid);
                if (!found && query.includeChildren)
                    foreach (var id in tags)
                        if (library.Find(id) is GameplayTagInfo t && GameplayTagData.IsAtOrBelow(t.Name, wanted.Name))
                        {
                            found = true;
                            break;
                        }
            }
            return query.exclude ? !found : found;
        }
    }

    [Serializable]
    public sealed class TargetUnitTag : TargetFilter
    {
        [InspectorName("Unit Tag")] public UnitTagQuery query;
        public override string Label => "候选 Unit 标签判断";
        public override bool Matches(TargetCandidate c) => query.Matches(c.Actor ? c.Actor.mData : null);
    }
}
