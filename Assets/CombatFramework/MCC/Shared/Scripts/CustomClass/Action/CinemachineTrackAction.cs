using UnityEngine.Scripting;

namespace SoftKitty
{
    // MCC discovers actions by class name. Keep old graphs readable without the optional package.
    [Preserve]
    public sealed class CinemachineTrackAction : Action
    {
        public CinemachineTrackAction() { }
        private CinemachineTrackAction(Action source) : base(source) { }

        [Preserve]
        public CinemachineTrackAction InitAction(Action source) => new CinemachineTrackAction(source);

        public static string PriorityId(Action action) => action.StringValues.Count > 0 ? action.StringValues[0] ?? "" : "";
        public static float Duration(Action action) => action.FloatValues.Count > 0 ? action.FloatValues[0] : 1f;

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
#if SKILL_CINEMACHINE
            state.NodeStates[NodeIndex].lastBool = true;
            SkillScheduler.ScheduleGraphAction(instance, mRoot, WaitTime,
                Type == ActionType.Multiple_Time ? Count : 1, Type == ActionType.For_X_Seconds ? KeepTime : 0f,
                Type == ActionType.Only_Once ? .01f : Interval, this, state, null, null);
#endif
        }

        public override void Execute(GraphRuntimeState state)
        {
#if SKILL_CINEMACHINE
            var root = state.RootState.RootInstance;
            var paths = GameSkillPaths.Current;
            if (!paths || !paths.CameraPriorities || !paths.CameraPriorities.TryGetById(PriorityId(this), out var priority)) return;
            var scene = root ? root.scene : default;
            if (!scene.IsValid())
            {
                var actor = SkillPlayback.FindActor(state.RootState.GetInvolvedEntity("Dealer"));
                if (!actor) actor = SkillPlayback.FindActor(state.RootState.GetInvolvedEntity("Target"));
                if (!actor) return;
                scene = actor.gameObject.scene;
            }
            CinemachineTrackNode.TryPlay(scene, priority, prefabBinding, Duration(this));
#endif
        }
    }
}
