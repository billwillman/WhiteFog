using System.Collections.Generic;

namespace SoftKitty
{
    public static class SkillPresentationTargets
    {
        // Boolean indices belong to each MCC action's interface. Reserve the first unused index.
        private static int ModeSlot(Action action) => action?.ClassName switch
        {
            "Flash" or "Animation" or "OriginalSkillVisual" or "SampleAreaPoints" => 0,
            "PlaySound" or "SkillSignal" or "AreaWarning" => 1,
            "Instantiate" => 6,
            _ => -1
        };

        public static int Input(Action action)
        {
            if (ModeSlot(action) < 0) return -1;
            if (action.ClassName == "SampleAreaPoints" && action.areaPointSample?.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint)
                return -1;
            if (action.ClassName == "OriginalSkillVisual")
                return action.IntValues.Count > 0 && action.IntValues[0] is 0 or 1 or 2 or 6 ? 2 : -1;
            if ((action.ClassName == "PlaySound" || action.ClassName == "Instantiate") &&
                (action.BoolValues.Count == 0 || !action.BoolValues[0])) return -1;
            if (SendsPrefabMessage(action)) return -1;
            return 1;
        }

        public static bool SendsPrefabMessage(Action action) => action?.ClassName == "Instantiate" &&
            action.BoolValues.Count > 5 && action.BoolValues[5];

        public static bool UsesRule(Action action) => Input(action) >= 0 &&
            action.BoolValues.Count > ModeSlot(action) && action.BoolValues[ModeSlot(action)];

        public static bool UsesRule(Action action, int port) => action?.ClassName == "LinkEffect"
            ? action.linkEffect?.At(port)?.byRule == true : UsesRule(action);

        public static void SetRuleMode(Action action, int port, bool enabled, bool isHitReaction = false, bool afterProjectileContact = false)
        {
            if (action.ClassName != "LinkEffect")
            {
                SetRuleMode(action, enabled, isHitReaction, afterProjectileContact);
                return;
            }
            var endpoint = (action.linkEffect ??= new SkillLinkEffectSettings()).At(port);
            endpoint.byRule = enabled;
            if (enabled && !endpoint.ruleAsset && endpoint.rules == null)
                endpoint.rules = isHitReaction ? SkillTargetSelection.CreateForHitReaction(afterProjectileContact) :
                    new SkillTargetSelection { sceneEnemies = true };
        }

        public static void SetRuleMode(Action action, bool enabled, bool isHitReaction = false, bool afterProjectileContact = false)
        {
            if (Input(action) < 0 || UsesRule(action) == enabled) return;
            int slot = ModeSlot(action);
            while (action.BoolValues.Count <= slot) action.BoolValues.Add(false);
            action.BoolValues[slot] = enabled;
            if (enabled && !action.selectionRuleAsset && action.selectionRules == null)
                action.selectionRules = isHitReaction ? SkillTargetSelection.CreateForHitReaction(afterProjectileContact) :
                    new SkillTargetSelection { sceneEnemies = true };
        }

        public static IEnumerable<EntityComponent> Select(Action action, GraphRuntimeState state)
        {
            var rule = action.EffectiveSelection;
            if (rule == null) yield break;
            foreach (var candidate in rule.PickMany(state))
                if (candidate.Actor && candidate.Actor.isActiveAndEnabled) yield return candidate.Actor;
        }
    }
}
