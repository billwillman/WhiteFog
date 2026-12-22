using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    public enum HitReactionReentryPolicy
    {
        [InspectorName("按优先级覆盖")] ByPriority = 0,
        [InspectorName("播放期间忽略新受击")] IgnoreWhilePlaying = 1,
        [InspectorName("叠加并存（纯表现层）")] AdditiveOverlay = 2
    }
    public enum HitReactionEndReason { Completed, InterruptedByHigherReaction, CancelledByEntityExit }

    [Serializable]
    public sealed class HitReactionEntrySettings
    {
        public HitReactionReentryPolicy reentryPolicy = HitReactionReentryPolicy.ByPriority;
        public int priority;
        [Min(0)] public float minTriggerInterval = .08f;
        public bool interruptCastOnEnter;
        public string scopedReactionTag = "";
        public HitReactionConditionAsset conditionAsset;
        public bool overrideDuration;
        [Min(0)] public float manualDuration = .35f;
        [Min(0)] public float cachedAutoDuration = .35f;
    }

    [CreateAssetMenu(menuName = "Soft Kitty/受击图")]
    public sealed class HitReactionGraph : GraphObject
    {
        public HitReactionEntrySettings entry = new HitReactionEntrySettings();

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            UnityEditor.EditorApplication.delayCall -= RefreshCachedEstimate;
            UnityEditor.EditorApplication.delayCall += RefreshCachedEstimate;
        }

        private void RefreshCachedEstimate()
        {
            if (!this || entry == null || RootSet == null) return;
            float estimate = ComputeAutoDuration();
            if (entry.cachedAutoDuration == estimate) return;
            entry.cachedAutoDuration = estimate;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        public void RefreshAutoDuration() => entry.cachedAutoDuration = ComputeAutoDuration();

        public float ResolveDuration() => entry.overrideDuration
            ? Mathf.Max(0f, entry.manualDuration) : ComputeAutoDuration(false);

        // A wall branch contributes to the editor estimate. At runtime it extends the run only on contact.
        public float ComputeAutoDuration(bool includeWallBranches = true)
        {
            if (RootSet == null || RootSet.outputPort.Count == 0) return entry.cachedAutoDuration;
            return DurationFrom(RootSet.outputPort[0], includeWallBranches, false);
        }

        // At contact start the same duration walk at the wall port, with a fresh clock.
        internal float DurationFrom(PortSetting startPort, bool includeWallBranches, bool wallBranch)
        {
            var nodes = new Dictionary<string, NodeBase>();
            // Camera timing is independent of the victim's reaction lock.
            foreach (var a in RootSet.Actions) if (a.ClassName is not ("CinemachineTrack" or "LinkEffect")) nodes[a.Uid] = a;
            foreach (var b in RootSet.Branchs) nodes[b.Uid] = b;
            var path = new HashSet<string>();
            float latest = 0f;
            void Visit(PortSetting port, float start, bool wall)
            {
                foreach (var link in port.uid)
                {
                    string uid = NodeUid(link);
                    if (!nodes.TryGetValue(uid, out var node) || !path.Add(uid)) continue;
                    float end = start;
                    if (node is Action action)
                    {
                        end += ActionDuration(action, RootSet);
                        if (!wall || (includeWallBranches && action.includeInReactionDuration && TargetsVictim(action)))
                            latest = Mathf.Max(latest, end);
                    }
                    bool isWallOutput = node is Action knockback && knockback.ClassName == "HitKnockback";
                    bool afterWall = wall || isWallOutput;
                    if (!isWallOutput || includeWallBranches && !wallBranch && ((Action)node).knockback?.enableWallCheck == true)
                        foreach (var output in node.outputPort) Visit(output, end, afterWall);
                    path.Remove(uid);
                }
            }
            Visit(startPort, 0f, wallBranch);
            return latest;
        }

        private static string NodeUid(string link)
        {
            int port = link.IndexOf('#');
            return port < 0 ? link : link.Substring(0, port);
        }

        internal bool TargetsVictim(Action action) => TargetsRole(action, EntityType.Dealer);

        internal bool TargetsRole(Action action, EntityType role)
        {
            if (SkillPresentationTargets.UsesRule(action)) return false;
            if (action.ClassName == "HitLag") return role == EntityType.Dealer;
            if (action.ClassName is "HitKnockback" or "HitBoneTilt" or "InterruptHitReaction" &&
                (action.inputPort.Count <= 1 || action.inputPort[1].uid.Count == 0)) return role == EntityType.Dealer;
            int port = action.ClassName == "FormulaImpact" || action.ClassName == "SkillImpact" ||
                (action.ClassName == "OriginalSkillVisual" && action.visualEffect?.onTarget == true) ? 2 : 1;
            if (action.inputPort.Count <= port || action.inputPort[port].uid.Count != 1) return false;
            string uid = NodeUid(action.inputPort[port].uid[0]);
            return RootSet.Entities.Exists(entity => entity.Uid == uid && entity.Type == role);
        }

        public static float ActionDuration(Action action, Root fallbackRoot = null)
        {
            float lifetime = 0f;
            if (SkillMotion.UsesBinding(action) && action.motion?.source == SkillMotion.Source.AnimationClip)
                lifetime = action.motion.transientClip ? action.motion.transientClip.length : action.motion.clipBinding?.clipLength ?? 0f;
            else if (action.ClassName == "OriginalSkillVisual") lifetime = action.visualEffect?.duration ?? 0f;
            else if (action.ClassName == "PlaySound") lifetime = action.audioBinding?.clipLength ?? 0f;
            else if (action.ClassName == "BoneHitbox") lifetime = action.boneHitbox?.seconds ?? 0f;
            else if (action.ClassName == "HitKnockback") lifetime = action.knockback?.duration ?? .25f;
            else if (action.ClassName == "HitBoneTilt") lifetime = action.tilt?.duration ?? .5f;
            else if (action.ClassName == "HitLag") lifetime = action.lag?.Duration ?? .10f;
            else if (action.ClassName == "Flash") lifetime = action.FloatValues.Count > 0 && action.FloatValues[0] > 0 ? action.FloatValues[0] : .15f;
            else if (action.ClassName == "SkillSignal" && action.FloatValues.Count > 0) lifetime = action.FloatValues[0];
            else if (action.ClassName == "AreaWarning") lifetime = AreaWarningAction.DurationFor(action);
            else if (action.ClassName == "SampleAreaPoints") lifetime = SampleAreaPointsAction.EstimateEmissionSpan(action, fallbackRoot);
            return Mathf.Max(0f, action.WaitTime) + (FormulaImpactAction.SegmentCount(action) - 1) * Mathf.Max(.01f, action.Interval)
                + Mathf.Max(0f, lifetime);
        }
    }
}
