using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    public enum SkillDynamicVariableType
    {
        Float = 0,
        Int = 1,
        Bool = 2
    }

    public enum BuffStackingMode
    {
        SharedCounter = 0,
        IndependentInstances = 1
    }

    [Serializable]
    public sealed class SkillDynamicVariableDef
    {
        public const int MaxExactFloatInt = 16777216;
        public string uid = "";
        public SkillDynamicVariableType type = SkillDynamicVariableType.Float;
        public float defaultValue;

        public SkillDynamicVariableDef Copy() => new SkillDynamicVariableDef
        {
            uid = uid,
            type = type,
            defaultValue = Normalize(type, defaultValue)
        };

        public static float Normalize(SkillDynamicVariableType type, float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return 0f;
            return type switch
            {
                SkillDynamicVariableType.Int => Mathf.RoundToInt(Mathf.Clamp(raw, -MaxExactFloatInt, MaxExactFloatInt)),
                SkillDynamicVariableType.Bool => raw != 0f ? 1f : 0f,
                _ => raw
            };
        }
    }

    [Serializable]
    public sealed class SkillDynamicVariableOverride
    {
        public string uid = "";
        public bool enabled = true;
        public float value;
        public string sourceVariableUid = "";
        [SerializeField] internal string savedSourceVariableUid = "";

        public SkillDynamicVariableOverride Copy() => new SkillDynamicVariableOverride
        {
            uid = uid,
            enabled = enabled,
            value = value,
            sourceVariableUid = sourceVariableUid,
            savedSourceVariableUid = savedSourceVariableUid
        };
    }

    [Serializable]
    public sealed class BuffAttributeModifier
    {
        public string attributeUid = "";
        public BasicMathFunction operation = BasicMathFunction.Multiply;
        public bool readVariable = true;
        public string variableUid = "";
        public float constantValue = 1f;

        public BuffAttributeModifier Copy() => new BuffAttributeModifier
        {
            attributeUid = attributeUid,
            operation = operation,
            readVariable = readVariable,
            variableUid = variableUid,
            constantValue = constantValue
        };
    }

    public static class SkillDynamicVariables
    {
        public const string RemovedStatusLayersKey = "status.removedLayers";
        public const string RemovedStatusCountKey = "status.removedCount";
        public const string CastTargetCountKey = "cast.targetCount";
        public const string CastTargetDistanceKey = "cast.targetDistance";
        public const string SelectedTargetCountKey = "select.count";
        public const string SelectedTargetDistanceKey = "select.distance";
        public const string SelectedNearestDistanceKey = "select.nearestDistance";
        public const string CountedTargetCountKey = "target.count";
        public const string CountedNearestDistanceKey = "target.nearestDistance";
        public const string SamplePointIndexKey = "sample.index";
        public const string SamplePointCountKey = "sample.count";
        public const string SamplePointDistanceKey = "sample.distance";
        public const string ExternalTargetCountKey = "external.targetCount";

        public static bool IsReservedKey(string key, bool isPassive)
        {
            if (string.IsNullOrWhiteSpace(key)) return true;
            string k = key.Trim();
            if (k == "skill.level" || k.StartsWith("level.", StringComparison.Ordinal) ||
                k.StartsWith("hit.", StringComparison.Ordinal) ||
                k == RemovedStatusLayersKey || k == RemovedStatusCountKey ||
                k == CastTargetCountKey || k == CastTargetDistanceKey ||
                k == SelectedTargetCountKey || k == SelectedTargetDistanceKey || k == SelectedNearestDistanceKey ||
                k == CountedTargetCountKey || k == CountedNearestDistanceKey ||
                k == SamplePointIndexKey || k == SamplePointCountKey || k == SamplePointDistanceKey ||
                k == ExternalTargetCountKey)
                return true;
            return k == "Layer" || k == "TotalLayers" || k.StartsWith("passive.", StringComparison.Ordinal);
        }

        public static Dictionary<string, float> BuildEffectiveMap(
            IReadOnlyList<DynamicFloat> legacyDefaults,
            IReadOnlyList<SkillDynamicVariableDef> declarations,
            IReadOnlyList<SkillDynamicVariableOverride> overrides = null,
            IDictionary<string, float> runtimeOverrides = null,
            bool isPassive = false, IDictionary<string, float> contextVariables = null)
        {
            bool hasLegacy = legacyDefaults != null && legacyDefaults.Count > 0;
            bool hasDecl = declarations != null && declarations.Count > 0;
            bool hasOverrides = overrides != null && overrides.Count > 0;
            bool hasRuntime = runtimeOverrides != null && runtimeOverrides.Count > 0;
            if (!hasLegacy && !hasDecl && !hasOverrides && !hasRuntime) return null;

            Dictionary<string, SkillDynamicVariableType> types = null;
            if (hasDecl)
            {
                types = new Dictionary<string, SkillDynamicVariableType>(StringComparer.Ordinal);
                for (int i = 0; i < declarations.Count; i++)
                {
                    var d = declarations[i];
                    if (d != null && !string.IsNullOrWhiteSpace(d.uid) && !IsReservedKey(d.uid, isPassive))
                        types[d.uid] = d.type;
                }
            }

            Dictionary<string, float> map = null;
            void Set(string key, float value) => (map ??= new Dictionary<string, float>(StringComparer.Ordinal))[key] = value;
            if (hasLegacy)
            {
                for (int i = 0; i < legacyDefaults.Count; i++)
                {
                    var f = legacyDefaults[i];
                    if (f != null && !string.IsNullOrWhiteSpace(f.uid) && !IsReservedKey(f.uid, isPassive))
                        Set(f.uid, f.value);
                }
            }
            if (hasDecl)
            {
                for (int i = 0; i < declarations.Count; i++)
                {
                    var d = declarations[i];
                    if (d != null && !string.IsNullOrWhiteSpace(d.uid) && !IsReservedKey(d.uid, isPassive))
                        Set(d.uid, SkillDynamicVariableDef.Normalize(d.type, d.defaultValue));
                }
            }
            if (hasOverrides)
            {
                for (int i = 0; i < overrides.Count; i++)
                {
                    var o = overrides[i];
                    if (o == null || !o.enabled || string.IsNullOrWhiteSpace(o.uid) || IsReservedKey(o.uid, isPassive))
                        continue;
                    var type = types != null && types.TryGetValue(o.uid, out var t) ? t : SkillDynamicVariableType.Float;
                    float raw = o.value;
                    if (!string.IsNullOrWhiteSpace(o.sourceVariableUid) && contextVariables != null &&
                        contextVariables.TryGetValue(o.sourceVariableUid.Trim(), out float resolved))
                        raw = resolved;
                    Set(o.uid, SkillDynamicVariableDef.Normalize(type, raw));
                }
            }
            if (hasRuntime)
            {
                foreach (var pair in runtimeOverrides)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || IsReservedKey(pair.Key, isPassive)) continue;
                    var type = types != null && types.TryGetValue(pair.Key, out var t) ? t : SkillDynamicVariableType.Float;
                    Set(pair.Key, SkillDynamicVariableDef.Normalize(type, pair.Value));
                }
            }
            return map;
        }
    }
}
