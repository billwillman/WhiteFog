using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    public struct PassiveTriggerContext
    {
        public PassiveTriggerEvent EventType;
        public ulong SubjectRuntimeId, CounterpartRuntimeId, AttackerRuntimeId, VictimRuntimeId;
        public SkillAttributeSnapshot SourceSnapshot, OwnerSnapshot, TargetSnapshot;
        public Vector3 EventPoint;
        public string StageId, CustomStageTag, AttributeUid, BuffUid, TagStorageKey, CustomEventUid;
        public HitReactionSubTiming StageTiming;
        public bool IsContact, IsCritical, IsLethal, BoolFlag, IsDerivedFromPassive;
        public float Value, RawDamage, ShieldAbsorbed, HpRatio;
        public int BuffLayers, BuffRemovedLayers, HitSegment, PassiveChainDepth;
        public uint SourceCastVersion;
        public ulong SourcePassiveSlotId;
        public string SourceSkillGuid, SourceSkillPath;
        public int SourceSkillInstanceId, SourceSkillSourceId;
        public uint CombatEventSeed;
        internal PassiveBuffChangeTiming BuffTiming;
        public PassiveBuffRemoveReasonFlags BuffRemoveReason;

        internal IReadOnlyDictionary<string, float> SlotVariables;

        public bool TryGetVariable(string key, out float value)
        {
            value = 0f;
            return key != null && SlotVariables != null && SlotVariables.TryGetValue(key, out value);
        }

        internal void SetSource(GraphObject graph)
        {
            SourceSkillInstanceId = graph ? graph.GetInstanceID() : 0;
            SourceSkillSourceId = graph is OriginalSkillGraph original ? original.sourceId : 0;
            SourceSkillGuid = SourceSkillPath = null;
#if UNITY_EDITOR
            if (graph && UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(graph, out string guid, out long _))
            {
                SourceSkillGuid = guid;
                SourceSkillPath = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            }
#else
            if (graph)
            {
                var cache = AssetCacheManager.Instance.FindOrgObjCache(graph);
                if (cache is AssetBundleCache bundle) SourceSkillPath = bundle.Target?.GetOrgAssetFileName(graph);
                else if (cache is ResourceAssetCache resource) SourceSkillPath = resource.FileName;
            }
#endif
        }

        internal PassiveTriggerContext SourceOnly() => new PassiveTriggerContext {
            SourcePassiveSlotId = SourcePassiveSlotId,
            SourceSnapshot = SourceSnapshot,
            IsDerivedFromPassive = IsDerivedFromPassive, PassiveChainDepth = PassiveChainDepth, SourceCastVersion = SourceCastVersion,
            SourceSkillGuid = SourceSkillGuid, SourceSkillPath = SourceSkillPath, SourceSkillInstanceId = SourceSkillInstanceId,
            SourceSkillSourceId = SourceSkillSourceId, CombatEventSeed = CombatEventSeed
        };

        internal bool Matches(GraphObject graph) => graph && (SourceSkillInstanceId == graph.GetInstanceID() ||
            SourceSkillSourceId > 0 && graph is OriginalSkillGraph original && original.sourceId == SourceSkillSourceId);

        internal SkillCooldownCatalog.Skill CatalogSkill()
        {
            var catalog = GameSkillPaths.Current?.cooldownCatalog;
            if (catalog && catalog.skills != null)
                foreach (var skill in catalog.skills)
                    if (skill != null && (Matches(skill.graph) || SourceSkillSourceId > 0 && SourceSkillSourceId == skill.sourceId))
                        return skill;
            return null;
        }
    }
}
