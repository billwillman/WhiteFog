using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty
{
    [CreateAssetMenu(fileName = "GraphObject", menuName = "Soft Kitty/技能图")]
    public class GraphObject : GraphBase
    {
        public SkillLevelTable skillLevelTable;
        public Root RootSet;

        // Keep the public MCC cache bounded even if callers continually create transient graph assets.
        private const int MaxCachedGraphs = 128;
        [System.NonSerialized] private Root compiledFrom;
        [System.NonSerialized] private int lastUsedFrame;
#if UNITY_EDITOR
        [System.NonSerialized] private int compiledDirtyCount;
#endif

        internal bool IsCompiledGraphCurrent()
        {
            lastUsedFrame = Time.frameCount;
#if UNITY_EDITOR
            if (compiledDirtyCount != UnityEditor.EditorUtility.GetDirtyCount(this)) return false;
#endif
            return ReferenceEquals(compiledFrom, RootSet);
        }

        internal void CacheCompiledGraph(Root compiled)
        {
            var cache = GraphInstance.runtimeInitializedGraph;
            if (cache.Count >= MaxCachedGraphs && !cache.ContainsKey(this))
            {
                GraphObject oldest = null;
                foreach (var graph in cache.Keys)
                    if (ReferenceEquals(oldest, null) || graph.lastUsedFrame < oldest.lastUsedFrame) oldest = graph;
                cache.Remove(oldest);
            }
            cache[this] = compiled;
            compiledFrom = RootSet;
            lastUsedFrame = Time.frameCount;
#if UNITY_EDITOR
            compiledDirtyCount = UnityEditor.EditorUtility.GetDirtyCount(this);
#endif
        }

        public virtual void InvalidateCompiledGraph() => compiledFrom = null;

        protected virtual void OnEnable() => RootSet?.BindNodeRoots();

        protected virtual void OnValidate()
        {
            RootSet?.BindNodeRoots();
            InvalidateCompiledGraph();
        }

        protected virtual void OnDisable() => GraphInstance.runtimeInitializedGraph.Remove(this);

        [Tooltip("Stable skill ID for combat rolls. Set this when assets share a name or must survive renaming.")]
        public string combatRandomId;
        public string CombatRandomId => string.IsNullOrEmpty(combatRandomId) ? name : combatRandomId;
        public SkillLibraryCharacter libraryCharacter;
        public List<SkillDynamicVariableDef> dynamicVariables = new List<SkillDynamicVariableDef>();
        public SkillTagRuleSet tagRules = new SkillTagRuleSet();
        public bool overrideActiveDuration;
        [Min(0)] public float manualActiveDuration = .5f;
        [HideInInspector] public bool previewAsOpponent;
        [Min(1)] public int castTargetLimit = 1;
        public SkillTargetRule primaryTargetRule;
        [HideInInspector] public bool useLocalCastRule;
        [HideInInspector, SerializeReference] public SkillTargetSelection localCastRule;
        public bool castWithoutTarget;
        public SkillTargetRule EffectiveTargetRule => castWithoutTarget || useLocalCastRule ? null : primaryTargetRule ? primaryTargetRule : SkillTargetRule.DistanceDefault;
        public SkillTargetSelection CastSelection => castWithoutTarget ? null : useLocalCastRule ? localCastRule : EffectiveTargetRule?.settings;
        public string CastSelectionName => useLocalCastRule ? "本技能规则" : EffectiveTargetRule ? EffectiveTargetRule.name : "缺少选目标规则";
        public int CastTargetLimit => castWithoutTarget ? 0 : useLocalCastRule || primaryTargetRule ? CastSelection?.Limit ?? 1 : Mathf.Max(1, castTargetLimit);
        public bool autoSave = false;
        [HideInInspector]
        public List<Sprite> NodeIconSprites = new List<Sprite>();//0-Root 1-Node 2-Logic 3-Math 4-Variable 5-Entity
        [HideInInspector]
        public List<string> ActionClassNames = new List<string>();
        [HideInInspector]
        public List<string> HandlerClassNames = new List<string>();
        [HideInInspector]
        public List<string> RootClassNames = new List<string>();
        [HideInInspector]
        public bool pendingSave = false;
        [HideInInspector]
        public string summaryNoteId = "";

        [HideInInspector]
        public string GetSummary
        {
            get
            {
                if (RootSet == null || string.IsNullOrEmpty(summaryNoteId)) return "";
                foreach (var obj in RootSet.Notes) {
                    if (obj.Uid == summaryNoteId) return obj.Text;
                }
                return "";
            }
        }

        public float ResolveActiveCastDuration() => overrideActiveDuration
            ? Mathf.Max(0f, manualActiveDuration) : ComputeAutoCastDuration();

        public float ComputeAutoCastDuration()
        {
            float latest = this is OriginalSkillGraph orig && orig.castSeconds > 0f ? orig.castSeconds : 0f;
            if (RootSet == null || RootSet.outputPort == null || RootSet.outputPort.Count == 0)
                return latest;

            var nodes = new Dictionary<string, NodeBase>();
            // Standalone camera and link effects never extend the character's active cast.
            foreach (var a in RootSet.Actions) if (a.ClassName is not ("CinemachineTrack" or "LinkEffect")) nodes[a.Uid] = a;
            foreach (var b in RootSet.Branchs) nodes[b.Uid] = b;
            var path = new HashSet<string>();

            void Visit(PortSetting port, float start)
            {
                if (port?.uid == null) return;
                for (int i = 0; i < port.uid.Count; i++)
                {
                    string link = port.uid[i];
                    int sep = link.IndexOf('#');
                    string uid = sep < 0 ? link : link.Substring(0, sep);
                    if (!nodes.TryGetValue(uid, out var node) || !path.Add(uid)) continue;
                    float end = start;
                    if (node is Action action)
                    {
                        end += EstimateCastActionSpan(action, RootSet);
                        if (end > latest) latest = end;
                        if (IsCastPhaseEmitter(action))
                        {
                            for (int p = 0; p < action.outputPort.Count; p++)
                                Visit(action.outputPort[p], end);
                        }
                    }
                    else if (node is Branch branch)
                    {
                        for (int p = 0; p < branch.outputPort.Count; p++)
                            Visit(branch.outputPort[p], end);
                    }
                    path.Remove(uid);
                }
            }

            Visit(RootSet.outputPort[0], 0f);
            return latest;
        }

        private static bool IsCastPhaseEmitter(Action action) =>
            action != null && action.ClassName is "SelectTarget" or "CountTargets" or "SampleAreaPoints";

        private static float EstimateCastActionSpan(Action action, Root root)
        {
            if (action == null) return 0f;
            float wait = Mathf.Max(0f, action.WaitTime);
            float repeat = action.Type == ActionType.Multiple_Time && action.Count > 1
                ? (action.Count - 1) * Mathf.Max(.01f, action.Interval) : 0f;
            if (SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action))
                return wait + repeat;

            float span = 0f;
            if (SkillMotion.UsesBinding(action) && action.motion?.source == SkillMotion.Source.AnimationClip)
                span = action.motion.transientClip ? action.motion.transientClip.length : action.motion.clipBinding?.clipLength ?? 0f;
            else if (action.ClassName == "BoneHitbox")
                span = action.boneHitbox?.seconds ?? 0f;
            else if (action.ClassName == "SampleAreaPoints")
                span = SampleAreaPointsAction.EstimateEmissionSpan(action, root);
            else if (action.ClassName == "FormulaImpact")
                repeat = (FormulaImpactAction.SegmentCount(action) - 1) * Mathf.Max(.01f, action.Interval);

            return wait + repeat + Mathf.Max(0f, span);
        }

    }
}
