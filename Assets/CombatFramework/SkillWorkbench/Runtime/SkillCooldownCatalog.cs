using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [CreateAssetMenu(fileName = "技能冷却配置", menuName = "Soft Kitty/技能冷却配置")]
    public sealed class SkillCooldownCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Skill
        {
            public GraphObject graph;
            [Tooltip("原作技能编号。图尚未制作时也可先登记；制作后按编号自动匹配。")] public int sourceId;
            [Min(0)] public float baseSeconds;
            [Tooltip("供事件规则筛选的稳定标签，例如品质、流派。由游戏内容配置。")] public List<string> tags = new List<string>();
        }

        [Serializable]
        public sealed class EventRule
        {
            [Tooltip("发出事件的技能图；原作还原图也可只填技能编号。")] public GraphObject emitterGraph;
            [Tooltip("发出事件的原作技能编号。仅用于绑定技能图，不参与受影响技能筛选。")] public int emitterSourceId;
            [Tooltip("技能图 EventAction 发给施法者的事件 UID。")] public string eventUid;
            [Min(0), Tooltip("EventAction 的浮点参数，单位秒。")] public float amountSeconds;
            [Tooltip("不调整事件来源技能；填写来源图的原作编号。")] public int excludeSourceId;
            [Tooltip("目标技能必须包含全部标签。")] public List<string> requiredTags = new List<string>();

            public bool AppliesTo(GraphObject graph) => graph &&
                (emitterGraph == graph || (graph is OriginalSkillGraph original &&
                 emitterSourceId > 0 && original.sourceId == emitterSourceId));
        }

        public List<Skill> skills = new List<Skill>();
        public List<EventRule> eventRules = new List<EventRule>();

        public Skill Find(GraphObject graph)
        {
            if (!graph) return null;
            foreach (var entry in skills)
                if (entry != null && entry.graph == graph) return entry;
            if (graph is OriginalSkillGraph original && original.sourceId > 0)
                foreach (var entry in skills)
                    if (entry != null && entry.sourceId == original.sourceId) return entry;
            return null;
        }

        public EventRule FindEvent(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            foreach (var rule in eventRules)
                if (rule != null && rule.eventUid == uid) return rule;
            return null;
        }

        public static bool Matches(Skill skill, EventRule rule)
        {
            if (skill == null || rule == null ||
                (rule.excludeSourceId > 0 && skill.sourceId == rule.excludeSourceId)) return false;
            if (rule.requiredTags == null) return true;
            foreach (var tag in rule.requiredTags)
                if (string.IsNullOrEmpty(tag) || skill.tags == null || !skill.tags.Contains(tag)) return false;
            return true;
        }
    }
}
