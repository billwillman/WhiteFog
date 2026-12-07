using System.Collections.Generic;
using UnityEngine;
namespace SoftKitty{
    public class OverTimeEffectAction:Action{
        public Entity entity(GraphRuntimeState _runtime) { //The target entity.
            return inputPort[1].connectedNodes.Count == 0 ? null : GetEntity(inputPort[1].connectedNodes[0], _runtime);
        }
        public float id(GraphRuntimeState _runtime) { //The index of the over time effect.
            return inputPort[2].connectedNodes.Count == 0 ? -1f : GetVariableValue(inputPort[2].connectedNodes[0], _runtime);
        }
        public enum actions{
          Add_Effect,
          Dispell_Effect,
          Remove_Effect
        }
        public actions action; //The type of the action.
 
        public OverTimeEffectAction(){}
 
        public OverTimeEffectAction(Action _baseClass) : base(_baseClass){}
 
        public OverTimeEffectAction InitAction(Action _baseClass){
            OverTimeEffectAction  _newObj =new OverTimeEffectAction(_baseClass);
            _newObj.action = (actions)_baseClass.IntValues[0];
            return _newObj;
        }
 
        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            if (!state.isPassiveHost) state.selectionInstance = instance;
            var contact = state.projectileHit;
            if (contact == null || !SelectTargetAction.CanSteer(this, new HashSet<NodeBase>()))
            {
                base.Run(instance, state);
                return;
            }
            contact.Hold();
            RunTimed(instance, state, contact.Release);
        }

        public override void Execute(GraphRuntimeState _runtime)
        {
            var target = entity(_runtime);
            if (target == null)
            {
                if (SGD_Settings.Instance.DebugLevel >= 1)
                    Debug.LogError($"<OverTimeEffectAction> [Node:{Uid}] Entity is null.");
                return;
            }

            var variables = _runtime.RootState.DynamicVariableDic;
            if (action == actions.Add_Effect)
            {
                float idValue = id(_runtime);
                if (idValue < 0) return;
                int effectId = Mathf.FloorToInt(idValue);
                var setting = GameManager.OverTimeEffectData?.GetOverTimeEffect(effectId);
                if (setting == null) return;
                int layers = 1;
                if (setting.layered)
                {
                    layers = Mathf.Max(1, buffAddLayers);
                    if (!string.IsNullOrWhiteSpace(buffAddLayersVariableUid) &&
                        variables.TryGetValue(buffAddLayersVariableUid.Trim(), out float value))
                        layers = Mathf.Max(1, Mathf.RoundToInt(value));
                }
                var dealer = _runtime.RootState.GetInvolvedEntity("Dealer");
                var snapshot = _runtime.isPassiveHost
                    ? _runtime.ResolvePassiveActionSnapshot(passiveSnapshotMode, dealer?.RuntimeId ?? 0, dealer)
                    : _runtime.CasterSnapshot;
                for (int i = 0; i < layers; i++)
                    target.AddOverTimeEffect(effectId, dealer, snapshot, buffVariableOverrides, contextVariables: variables);
                return;
            }

            bool dispel = action == actions.Dispell_Effect;
            if (!dispel && action != actions.Remove_Effect) return;
            int removedLayers, affected;
            if (buffByTag)
            {
                removedLayers = dispel ? target.DispellOverTimeEffectsByTag(buffTag, out affected)
                    : target.RemoveOverTimeEffectsByTag(buffTag, out affected);
            }
            else
            {
                float idValue = id(_runtime);
                if (idValue < 0) return;
                int effectId = Mathf.FloorToInt(idValue);
                int before = target.GetOverTimeEffectLayer(effectId);
                if (dispel) target.DispellOverTimeEffect(effectId);
                else target.RemoveOverTimeEffect(effectId);
                removedLayers = Mathf.Max(0, before - target.GetOverTimeEffectLayer(effectId));
                affected = removedLayers > 0 ? 1 : 0;
            }
            variables[SkillDynamicVariables.RemovedStatusLayersKey] = removedLayers;
            variables[SkillDynamicVariables.RemovedStatusCountKey] = affected;
            if (outputPort.Count == 0 || outputPort[0].connectedNodes.Count == 0) return;

            var branch = _runtime;
            branch.RootState.DynamicVariableDic = new Dictionary<string, float>(variables);
            var instance = branch.selectionInstance ? branch.selectionInstance : branch.ExecutionHost;
            foreach (var next in outputPort[0].connectedNodes)
            {
                if (instance != null) next.Run(instance, branch);
                else ExecuteChecked(next, branch);
            }
        }
 
    }
}
