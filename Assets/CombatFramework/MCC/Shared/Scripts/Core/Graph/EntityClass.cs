using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty
{

    [System.Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public class EntityClass : NodeBase
    {
        public EntityType Type = EntityType.Player;
        public string EntityUid = "";
        public int selectedListIndex;
        public Action.RosterShortfall selectedListShortfall;


        public EntityClass()
        {

        }
        public EntityClass(Root _root)
        {
            mRoot = _root;
            minimized = false;
            Name = "Entity (Player)";
            Uid = _root != null ? "Node" + _root.GetAvailableUid().ToString() : "Node0";
            Position = Vector2.zero;
            Type = EntityType.Player;
            EntityUid = "";
            selectedListIndex = 0;
            selectedListShortfall = Action.RosterShortfall.Skip;

            inputPort.Clear();
            outputPort.Clear();
            outputPort.Add(new PortSetting("Entity", "EntityOut", new string[2] { "EntityIn", "BranchInEntity" }, true));
        }

        public EntityClass Copy(bool _runtime = false)
        {
            EntityClass _copy = new EntityClass(mRoot);
            _copy.Name = Name;
            _copy.Uid = Uid;
            _copy.Position = Position;
            _copy.minimized = minimized;
            _copy.inputPort.Clear();
            for (int i = 0; i < inputPort.Count; i++)
            {
                _copy.inputPort.Add(inputPort[i].Copy());
            }
            _copy.outputPort.Clear();
            for (int i = 0; i < outputPort.Count; i++)
            {
                _copy.outputPort.Add(outputPort[i].Copy());
            }
            _copy.Type = Type;
            _copy.EntityUid = EntityUid;
            _copy.selectedListIndex = selectedListIndex;
            _copy.selectedListShortfall = selectedListShortfall;
            if (_runtime) _copy.InitRuntimeNodeName();
            _copy.mType = NodeType.Entity;
            return _copy;
        }

        public override Entity GetEntity(GraphRuntimeState _runtime)
        {
            if (Type == EntityType.SelectedTarget)
            {
                return selectedListIndex <= 0
                    ? _runtime.selectedTarget
                    : _runtime.GetSelectedTargetAt(selectedListIndex, selectedListShortfall, Uid);
            }
            if (Type == EntityType.NextCastTarget) return _runtime.projectileHit?.NextTarget;
            if (Type == EntityType.Player)
            {
                return GameManager.GetPlayer();
            }
            else if (Type == EntityType.Specified)
            {
                return GameManager.GetEntity(EntityUid);
            }
            else if (Type == EntityType.Target)
            {
                return _runtime.RootState.GetInvolvedEntity("Target");
            }
            else if (Type == EntityType.Dealer)
            {
                return _runtime.RootState.GetInvolvedEntity("Dealer");
            }
            else if (Type == EntityType.Instance)
            {
                return _runtime.RootState.GetInvolvedEntity("Instance");
            }
            return null;
        }
    }
 

 
}
