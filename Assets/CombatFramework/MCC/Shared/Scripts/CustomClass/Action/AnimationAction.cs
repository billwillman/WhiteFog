using UnityEngine;
namespace SoftKitty{
    public class AnimationAction : Action{
        public Entity entity(GraphRuntimeState _runtime) { //The entity to play this animation.
            return GetEntity(inputPort[1].connectedNodes[0],_runtime);
        }
        public enum AnimTypes{
          Legacy,
          Mecanim,
          SkillMotionBinding,
          CharacterHitSlot
        }
        public AnimTypes AnimType; //Whether using Legacy Animation component or Mecanim component.
        public string clipName; //The name of the animation clip(Legacy) .
        public string stateName; //The name of the animation state.
        public string hitSlotId;
 
        public AnimationAction(){}
 
        public AnimationAction(Action _baseClass) : base(_baseClass){}
 
        public AnimationAction InitAction(Action _baseClass){
            AnimationAction  _newObj =new AnimationAction(_baseClass);
            _newObj.AnimType = (AnimTypes)_baseClass.IntValues[0];
            _newObj.clipName = _baseClass.StringValues.Count > 0 ? _baseClass.StringValues[0] : null;
            _newObj.stateName = _baseClass.StringValues.Count > 1 ? _baseClass.StringValues[1] : null;
            _newObj.hitSlotId = _baseClass.StringValues.Count > 2 ? _baseClass.StringValues[2] : null;
            return _newObj;
        }
 
        public override void Execute(GraphRuntimeState _runtime){ //Execute this action once
            _runtime.includeWallMotionDuration = _runtime.CountsWallMotion(this);
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var actor in SkillPresentationTargets.Select(this, _runtime)) PlayOn(actor, _runtime);
                return;
            }
            var bound = SkillPlayback.ReadEntity(this, 1, _runtime);
            var direct = AnimType == AnimTypes.SkillMotionBinding || AnimType == AnimTypes.CharacterHitSlot || (_runtime.detachedDerived || _runtime.RootState.isHitReaction) ? SkillPlayback.FindActor(bound) :
                bound != null ? GameManager.GetEntityInstance(bound.uid) : null;
            PlayOn(direct, _runtime);
        }

        private void PlayOn(EntityComponent actor, GraphRuntimeState _runtime)
        {
            if (_runtime.detachedDerived && actor && actor.RegisteredRuntimeId == _runtime.CasterSnapshot?.DealerId &&
                HitReactionClipPlayer.HasCastMotion(actor))
            {
                _runtime.RecordSocketMotion(actor.mData, Uid, virtualClock: true);
                return;
            }
            if (AnimType == AnimTypes.SkillMotionBinding || AnimType == AnimTypes.CharacterHitSlot)
            {
                if (actor)
                {
                    var graph = _runtime.RootState.RootInstance.GetComponent<GraphInstance>().mGraph;
                    SkillMotion binding;
                    if (AnimType == AnimTypes.CharacterHitSlot)
                    {
                        var character = GameSkillPaths.Current?.FindCharacter(actor.mData.uid);
                        binding = motion;
                        if (character && character.TryGetHitMotion(hitSlotId, out var slotMotion) &&
                            slotMotion.CheckConfigOnly() == null && (!actor.SkillAnimator || slotMotion.Check(actor.SkillAnimator) == null))
                            binding = slotMotion;
                        if (binding == null || binding.CheckConfigOnly() != null) return;
                    }
                    else binding = motion ?? SkillMotion.For(this, graph as OriginalSkillGraph);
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
            if (AnimType == AnimTypes.Legacy && _runtime.RootState.isHitReaction && HitReactionClipPlayer.YieldToCast(actor)) return;
            if (AnimType == AnimTypes.Legacy && actor.GetComponentInChildren<Animation>() is Animation legacy)
                legacy.Play(clipName);
            else if (AnimType == AnimTypes.Mecanim)
            {
                if (_runtime.RootState.isHitReaction)
                    actor.PlaySkillMotion(new SkillMotion { state = stateName, transitionSeconds = 0f }, _runtime, out _);
                else if (actor.SkillAnimator is Animator animator)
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
