using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty
{
    [System.Serializable]
    public class GraphBase : ScriptableObject
    {
    }

    public sealed class OverTimeEffectLayer
    {
        internal ulong layerId;
        internal float timer;
        internal ulong casterRuntimeId;
        internal string dealerUid;
        internal SkillAttributeSnapshot casterSnapshot;
        internal PassiveTriggerContext passiveSource;
        internal Dictionary<string, float> variables;

        internal OverTimeEffectLayer Copy() => new OverTimeEffectLayer
        {
            layerId = layerId,
            timer = timer,
            casterRuntimeId = casterRuntimeId,
            dealerUid = dealerUid,
            casterSnapshot = casterSnapshot,
            passiveSource = passiveSource,
            variables = variables != null ? new Dictionary<string, float>(variables, System.StringComparer.Ordinal) : null
        };
    }

    /// <summary>
    /// OverTimeEffect represents the setting data for an over-time effect (e.g., DoT, buffs, debuffs) applied to entities during combat.
    /// </summary>
    [System.Serializable]
    public class OverTimeEffect
    {
        #region Variables
        public string uid;
        public int id
        {
            get
            {
                return GameManager.OverTimeEffectData.GetId(uid);
            }
        }
        public string name;
        public string chineseDescription;
        public string iconPath;
        public string category;
        public List<string> tags = new List<string>();

        public bool HasTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return false;
            string key = tag.Trim();
            if (string.Equals(category?.Trim(), key, System.StringComparison.Ordinal)) return true;
            return tags != null && tags.Exists(value =>
                string.Equals(value?.Trim(), key, System.StringComparison.Ordinal));
        }
        public Texture icon
        {
            get
            {
                if (Application.isPlaying && GameSkillPaths.PresentationDisabled) return null;
                if (iconLoadMethod == LoadMethod.DirectReference) return directRefIcon;
                if (Application.isPlaying && SGD_Settings.Instance && SGD_Settings.Instance.CustomLoader is NsLibSkillAssetLoader)
                {
                    Debug.LogError($"[OverTimeEffect] Runtime sync access to OverTimeEffect.icon ({uid}: {iconPath}) is blocked; load via host BaseResLoaderAsyncMono instead.");
                    return null;
                }
                return CustomField.ReadVisual<Texture>(iconPath, iconLoadMethod);
            }
        }
        public Texture directRefIcon;
        public LoadMethod iconLoadMethod;

        public bool TryGetIconAddress(out string address) =>
            SkillResourceAddresses.TryGetFileName(iconPath, out address);

        public bool permanent = false;
        public float duration = 1F;
        public string durationVariableUid = "";
        public bool interruptCastOnEnter;
        public bool layered = false;
        public BuffStackingMode stackingMode = BuffStackingMode.SharedCounter;
        public int maxLayer = 99;
        public bool canBeExtended = false;
        public bool canBeRefreshed = true;
        public bool canBeDispelled = true;
        public Color backGroundColor;
        public Color frameColor;

        public GraphBase DesignGraph;
        public List<DynamicFloat> DynamicVariables = new List<DynamicFloat>();
        public List<SkillDynamicVariableDef> DeclaredVariables = new List<SkillDynamicVariableDef>();
        public List<BuffAttributeModifier> attributeModifiers = new List<BuffAttributeModifier>();
        public SkillTagRuleSet tagRules = new SkillTagRuleSet();

        public List<CustomField> mCustomField = new List<CustomField>();
        public bool fold = false;

        public bool UsesIndependentLayers => layered && stackingMode == BuffStackingMode.IndependentInstances;
        #endregion

        #region Methods
        public OverTimeEffect Copy()
        {
            OverTimeEffect _copy = new OverTimeEffect();
            _copy.uid = uid;
            _copy.name = name;
            _copy.chineseDescription = chineseDescription;
            _copy.iconPath = iconPath;
            _copy.category = category;
            _copy.tags = tags == null ? new List<string>() : new List<string>(tags);
            _copy.directRefIcon = directRefIcon;
            _copy.iconLoadMethod = iconLoadMethod;
            _copy.permanent = permanent;
            _copy.duration = duration;
            _copy.durationVariableUid = durationVariableUid;
            _copy.interruptCastOnEnter = interruptCastOnEnter;
            _copy.layered = layered;
            _copy.stackingMode = stackingMode;
            _copy.maxLayer = maxLayer;
            _copy.canBeExtended = canBeExtended;
            _copy.canBeRefreshed = canBeRefreshed;
            _copy.canBeDispelled = canBeDispelled;
            _copy.backGroundColor = backGroundColor;
            _copy.frameColor = frameColor;
#if MASTER_COMBAT_CORE
            _copy.DesignGraph = DesignGraph;
            _copy.DynamicVariables = new List<DynamicFloat>();
            for (int i = 0; i < DynamicVariables.Count; i++)
            {
                _copy.DynamicVariables.Add(DynamicVariables[i].Copy());
            }
            _copy.DeclaredVariables = new List<SkillDynamicVariableDef>();
            if (DeclaredVariables != null)
                for (int i = 0; i < DeclaredVariables.Count; i++)
                    if (DeclaredVariables[i] != null) _copy.DeclaredVariables.Add(DeclaredVariables[i].Copy());
            _copy.attributeModifiers = new List<BuffAttributeModifier>();
            if (attributeModifiers != null)
                for (int i = 0; i < attributeModifiers.Count; i++)
                    if (attributeModifiers[i] != null) _copy.attributeModifiers.Add(attributeModifiers[i].Copy());
#endif
            _copy.tagRules = tagRules != null ? tagRules.Copy() : new SkillTagRuleSet();
            _copy.mCustomField = new List<CustomField>();
            for (int i = 0; i < mCustomField.Count; i++)
            {
                _copy.mCustomField.Add(mCustomField[i].Copy());
            }
            _copy.fold = fold;
            return _copy;
        }

        public T GetCustomObject<T>(string key) where T : UnityEngine.Object
        {
            foreach (var obj in mCustomField)
            {
                if (obj.key == key) return obj.GetObject<T>();
            }
            return null;
        }

        public CustomField FindCustomField(string key)
        {
            foreach (var obj in mCustomField)
                if (obj != null && obj.key == key) return obj;
            return null;
        }
        #endregion
    }

    /// <summary>
    /// OverTimeEffectData represents the runtime data for an over-time effect (e.g., DoT, buffs, debuffs) currently active on an entity during combat.
    /// </summary>
    [System.Serializable]
    public class OverTimeEffectData
    {
        public string uid;
        public float timer = 0F;
        public int layer = 0;
        public string dealer;
        [System.NonSerialized] internal SkillAttributeSnapshot casterSnapshot;
        [System.NonSerialized] internal PassiveTriggerContext passiveSource;
        [System.NonSerialized] internal Dictionary<string, float> sharedVariables;
        [System.NonSerialized] internal List<OverTimeEffectLayer> independentLayers;

        public int IndependentLayerCount => independentLayers?.Count ?? 0;

        public bool TryGetLayerVariable(int layerIndex, string key, out float value)
        {
            if (independentLayers != null && layerIndex >= 0 && layerIndex < independentLayers.Count &&
                independentLayers[layerIndex].variables != null)
                return independentLayers[layerIndex].variables.TryGetValue(key, out value);
            if (sharedVariables != null)
                return sharedVariables.TryGetValue(key, out value);
            value = 0f;
            return false;
        }

        public OverTimeEffectData Copy()
        {
            OverTimeEffectData _copy = new OverTimeEffectData();
            _copy.uid = uid;
            _copy.timer = timer;
            _copy.layer = layer;
            _copy.dealer = dealer;
            _copy.casterSnapshot = casterSnapshot;
            _copy.passiveSource = passiveSource;
            if (sharedVariables != null)
                _copy.sharedVariables = new Dictionary<string, float>(sharedVariables, System.StringComparer.Ordinal);
            if (independentLayers != null)
            {
                _copy.independentLayers = new List<OverTimeEffectLayer>(independentLayers.Count);
                for (int i = 0; i < independentLayers.Count; i++)
                    _copy.independentLayers.Add(independentLayers[i].Copy());
            }
            return _copy;
        }

        public OverTimeEffectData() { }

        public OverTimeEffectData(string _uid, float _timer, string _dealer)
        {
            uid = _uid;
            timer = _timer;
            dealer = _dealer;
            layer = 1;
        }
    }
}