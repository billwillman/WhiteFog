using System;

namespace AutoUpdate
{
	public class AutoUpdateFinishState: AutoUpdateBaseState
	{

		void ToNextState()
		{
			AutoUpdateMgr.Instance.ChangeState(AutoUpdateState.auEnd);
		}

		public override void Enter(AutoUpdateMgr target)
		{
			target.PreparePostDownloadCleanup();
			if (target.PendingCleanFilePaths.Count > 0)
			{
				AutoUpdateMgr.Instance.ChangeState(AutoUpdateState.auCleanObsolete);
				return;
			}
			target.CommitClientManifestAndVersion();
			ToNextState();
		}
	}
}

