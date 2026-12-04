using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty.MasterCombatCore
{
    public class CombatManager : MonoBehaviour
    {
        private static Dictionary<string, OverTimeEffectInstance> OverTimeEffectDic = new Dictionary<string, OverTimeEffectInstance>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRandomSession()
        {
            CombatRandom.BeginBattle(0);
            OverTimeEffectDic.Clear();
            OverTimeEffectInstance.runtimeInitializedGraph.Clear();
            RegisterBuffTicks();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void OnBeforeSceneLoad() => RegisterBuffTicks();

        private static void RegisterBuffTicks()
        {
            Entity.UnRegisterOverTimeTickCallback(ExecuteOverTimeEffect);
            Entity.RegisterOverTimeTickCallback(ExecuteOverTimeEffect);
            Entity.RegisterOverTimeLayerTickCallback(ExecuteOverTimeEffectLayer);
        }

   

        public static void ExecuteOverTimeEffect(string _uid, int _layer, Entity _dealer, Entity _target)
            => ExecuteOverTimeEffect(_uid, _layer, _dealer, _target, null);

        public static void ExecuteOverTimeEffect(string _uid, int _layer, Entity _dealer, Entity _target, ulong? eventId)
        {
            GetEffect(_uid)?.Execute(_uid, _layer, _dealer, _target, eventId);
        }

        internal static void ExecuteOverTimeEffectLayer(string uid, OverTimeEffectLayer layer, Entity target)
            => GetEffect(uid)?.Execute(uid, 1, GameManager.GetEntityByRuntimeId(layer.casterRuntimeId), target, null, layer);

        private static OverTimeEffectInstance GetEffect(string uid)
        {
            var setting = GameManager.GetOverTimeEffect(uid);
            if (!(setting?.DesignGraph is GraphObject graph) || !graph || graph.RootSet == null) return null;
            if (!OverTimeEffectDic.TryGetValue(uid, out var effect) || !effect.Matches(setting, graph))
                OverTimeEffectDic[uid] = effect = new OverTimeEffectInstance(setting);
            return effect;
        }
    }
}
