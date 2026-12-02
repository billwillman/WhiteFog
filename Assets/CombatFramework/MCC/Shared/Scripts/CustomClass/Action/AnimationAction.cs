using UnityEngine;
namespace SoftKitty{
    public class AnimationAction : Action{
        public Entity entity(GraphRuntimeState _runtime) { //The entity to play this animation.
            return GetEntity(inputPort[1].connectedNodes[0],_runtime);
        }
        public enum AnimTypes{
          Legacy,
          Mecanim,
          SkillMotionBinding
        }
        public AnimTypes AnimType; //Whether using Legacy Animation component or Mecanim component.
        public string clipName; //The name of the animation clip(Legacy) .
        public string stateName; //The name of the animation state.
 
        public AnimationAction(){}
 
        public AnimationAction(Action _baseClass) : base(_baseClass){}
 
        public AnimationAction InitAction(Action _baseClass){
            AnimationAction  _newObj =new AnimationAction(_baseClass);
            _newObj.AnimType = (AnimTypes)_baseClass.IntValues[0];
            _newObj.clipName = _baseClass.StringValues[0];
            _newObj.stateName = _baseClass.StringValues[1];
            return _newObj;
        }
 
        public override void Execute(GraphRuntimeState _runtime){ //Execute this action once
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, _runtime)) PlayOn(actor, _runtime);
                return;
            }
            var bound = SkillPlayback.ReadEntity(this, 1, _runtime);
            var direct = AnimType == AnimTypes.SkillMotionBinding ? SkillPlayback.FindActor(bound) :
                bound != null ? GameManager.GetEntityInstance(bound.uid) : null;
            PlayOn(direct, _runtime);
        }

        private void PlayOn(EntityComponent actor, GraphRuntimeState _runtime)
        {
            if (AnimType == AnimTypes.SkillMotionBinding)
            {
                if (actor)
                {
                    var graph = _runtime.RootState.RootInstance.GetComponent<GraphInstance>().mGraph;
                    var binding = motion ?? SkillMotion.For(this, graph as OriginalSkillGraph);
                    _runtime.RecordSocketMotion(actor.mData, Uid);
                    string context = graph.name + " · " + Uid;
                    if (!actor.PlaySkillMotion(binding, _runtime, out var error, context) && error != null)
                        Debug.LogWarning(context + " · " + error, actor);
                }
                return;
            }
            if (!actor)
            {
                if (SGD_Settings.Instance.DebugLevel >= 1) Debug.LogError("<AnimationAction> [" + Uid + "] 找不到播放角色。");
                return;
            }
            if (AnimType == AnimTypes.Legacy && actor.GetComponentInChildren<Animation>() is Animation legacy)
                legacy.Play(clipName);
            else if (AnimType == AnimTypes.Mecanim)
            {
                if (actor.SkillAnimator is Animator animator)
                    animator.Play(stateName);
                else if (actor.IsModelLoading && !string.IsNullOrEmpty(stateName))
                    actor.PlaySkillMotion(new SkillMotion { source = SkillMotion.Source.AnimatorState, state = stateName, transitionSeconds = 0f }, _runtime, out _, "<AnimationAction> [" + Uid + "]");
                else if (SGD_Settings.Instance.DebugLevel >= 1)
                    Debug.LogError("<AnimationAction> [" + Uid + "] 找不到相应的动画组件。", actor);
            }
            else if (SGD_Settings.Instance.DebugLevel >= 1)
                Debug.LogError("<AnimationAction> [" + Uid + "] 找不到相应的动画组件。", actor);
        }
 
    }
}
