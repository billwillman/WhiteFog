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
            _newObj.clipName = _baseClass.StringValues.Count > 0 ? _baseClass.StringValues[0] : null;
            _newObj.stateName = _baseClass.StringValues.Count > 1 ? _baseClass.StringValues[1] : null;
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
            var direct = SkillPlayback.FindActor(bound)
                ?? (AnimType == AnimTypes.SkillMotionBinding || _runtime.detachedDerived || _runtime.RootState.isHitReaction
                    ? null
                    : bound != null ? GameManager.GetEntityInstance(bound.uid) : null);
            PlayOn(direct, _runtime);
        }

        private void PlayOn(EntityComponent actor, GraphRuntimeState _runtime)
        {
            bool isBaseMotion = AnimType == AnimTypes.SkillMotionBinding && motion != null && motion.isBaseAnimation;
            if (!isBaseMotion && _runtime.detachedDerived && actor && actor.RegisteredRuntimeId == _runtime.CasterSnapshot?.DealerId &&
                HitReactionClipPlayer.HasCastMotion(actor))
            {
                _runtime.RecordSocketMotion(actor.mData, Uid, virtualClock: true);
                return;
            }
            if (GameSkillPaths.PresentationDisabled && AnimType != AnimTypes.SkillMotionBinding) return;
            if (AnimType == AnimTypes.SkillMotionBinding)
            {
                if (actor)
                {
                    var rootInstance = _runtime.RootState.RootInstance;
                    var graph = rootInstance ? rootInstance.GetComponent<GraphInstance>()?.mGraph : null;
                    var binding = motion ?? SkillMotion.For(this, graph as OriginalSkillGraph);
                    if (!binding.isBaseAnimation || _runtime.socketMotions == null || !_runtime.socketMotions.ContainsKey(actor.RegisteredRuntimeId))
                        _runtime.RecordSocketMotion(actor.mData, Uid);
                    string context = (graph ? graph.name : _runtime.RootState.instanceUid ?? "Animation") + " · " + Uid;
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
                {
                    if (!string.IsNullOrEmpty(stateName) && animator.runtimeAnimatorController &&
                        animator.TryGetComponent<SkillClipPlayer>(out var clipPlayer) && clipPlayer.HasBaseMotionOrPending)
                    {
                        int directHash = Animator.StringToHash(stateName);
                        int resolvedHash = 0;
                        int resolvedLayer = -1;
                        for (int l = 0; l < animator.layerCount; ++l)
                        {
                            int fullHash = Animator.StringToHash(animator.GetLayerName(l) + "." + stateName);
                            if (animator.HasState(l, fullHash))
                            {
                                resolvedHash = fullHash;
                                resolvedLayer = l;
                                break;
                            }
                            if (animator.HasState(l, directHash))
                            {
                                resolvedHash = directHash;
                                resolvedLayer = l;
                                break;
                            }
                        }
                        if (resolvedLayer >= 0)
                        {
                            actor.RecordSkillState(animator, resolvedHash, resolvedLayer);
                            clipPlayer.StopOverlayClip();
                            clipPlayer.NotifyUpperAnimatorStateStarted(0f);
                        }
                    }
                    SkillClipPlayer.PlayForegroundState(animator, stateName);
                }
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
