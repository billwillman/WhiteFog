using System.Linq;
using UnityEngine;
namespace SoftKitty{
    public class OverTimeEffectHandler : Handler{
        public Entity entity(GraphRuntimeState _runtime)
        { //Entity to check OverTimeEffect state,
            return inputPort[0].connectedNodes.Count == 0 ? null : GetEntity(inputPort[0].connectedNodes[0], _runtime);
        }
        public string uid;
        public string tag;
        public BuffValueScope matchMode;
        public BuffValueMetric metric;
        public enum logics { Exist, Nonexist, Layer_Greater_Than, Layer_Less_Than }
        public logics logic;
        public int layerGreater;
        public int layerLess;

        public OverTimeEffectHandler() {}
        public OverTimeEffectHandler(Handler source) : base(source) {}

        public OverTimeEffectHandler InitHandler(Handler source) => new OverTimeEffectHandler(source)
        {
            uid = source.StringValues.ElementAtOrDefault(0),
            tag = source.StringValues.ElementAtOrDefault(1),
            logic = (logics)source.IntValues.ElementAtOrDefault(0),
            layerGreater = source.IntValues.ElementAtOrDefault(1),
            layerLess = source.IntValues.ElementAtOrDefault(2),
            matchMode = (BuffValueScope)source.IntValues.ElementAtOrDefault(3),
            metric = (BuffValueMetric)source.IntValues.ElementAtOrDefault(4)
        };

        public override void Update(GraphRuntimeState runtime)
        {
            var target = entity(runtime);
            bool byTag = matchMode == BuffValueScope.ByTag;
            string key = byTag ? tag : uid;
            if (target == null || GameManager.OverTimeEffectData == null ||
                (byTag ? string.IsNullOrWhiteSpace(tag) : GameManager.GetOverTimeEffect(uid) == null))
            {
                if (SGD_Settings.Instance.DebugLevel >= 1)
                    Debug.LogError($"<OverTimeEffectHandler> [Node:{Uid}] Missing entity, status data or status key '{key}'.");
                return;
            }

            int count;
            if (byTag)
                count = metric == BuffValueMetric.EffectCount ? target.GetOverTimeEffectCountByTag(tag)
                    : target.GetOverTimeEffectLayersByTag(tag);
            else
            {
                count = target.GetOverTimeEffectLayer(uid);
                if (metric == BuffValueMetric.EffectCount) count = count > 0 ? 1 : 0;
            }
            bool result = logic switch
            {
                logics.Exist => count > 0,
                logics.Nonexist => count <= 0,
                logics.Layer_Greater_Than => count > layerGreater,
                logics.Layer_Less_Than => count < layerLess,
                _ => false
            };
            SetActive(runtime, result);
            if (SGD_Settings.Instance.DebugLevel >= 3)
                Debug.Log($"<OverTimeEffectHandler> [Node:{Uid}] {key}: {count}, {logic}: {result}");
        }
 
    }
}
