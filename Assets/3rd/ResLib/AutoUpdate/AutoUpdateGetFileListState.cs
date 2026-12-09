using System;
using System.IO;
using NsHttpClient;

namespace AutoUpdate
{
	public class AutoUpdateFileListState: AutoUpdateBaseState
	{

		void ToNextState()
		{
			AutoUpdateMgr.Instance.ChangeState(AutoUpdateState.auUpdateFileProcess);
		}

		void DoFileListTxt(string fileList)
		{
			if (string.IsNullOrEmpty(fileList))
			{
				AutoUpdateMgr.Instance.EndAutoUpdate();
				return;
			}

			var mgr = AutoUpdateMgr.Instance;
			ResListFile dstListFile = mgr.ServerResListFile;
			dstListFile.Load(fileList);

			if (mgr.IsRepairMode)
			{
				mgr.ChangeState(AutoUpdateState.auVerifyLocal);
				return;
			}

			string writePath = mgr.WritePath;
			string srcFileName = StringHelper.Format("{0}/{1}", writePath, AutoUpdateMgr._cFileListTxt);
			ResListFile srcListFile = mgr.LocalResListFile;
			if (!File.Exists(srcFileName))
			{
				srcListFile.Clear();
			}

			ResListFile.ResDiffInfo[] diffInfos = srcListFile.GetScopedDiffInfos(
				dstListFile, mgr.MaxAutoUpdateTier, mgr.ActivatedGroups);

			mgr.UpdateToUpdateTxt(diffInfos);
			mgr.UpdateTotalDownloadBytes(diffInfos);
			ToNextState();
		}

		void OnReadEvent(HttpClientResponse response, long totalReadBytes)
		{
			if (totalReadBytes >= response.MaxReadBytes)
			{
				HttpClientStrResponse r = response as HttpClientStrResponse;
				string fileList = r.Txt;
				DoFileListTxt(fileList);
			}
		}
		
		void OnError(HttpClientResponse response, int status)
		{
			AutoUpdateMgr.Instance.Error(AutoUpdateErrorType.auError_NoGetFileList, status);
		}

		void OnEnd(HttpClient client, HttpListenerStatus status)
		{
			switch (status)
			{
			case HttpListenerStatus.hsDone:
				{
					HttpClientStrResponse r = client.Listener as HttpClientStrResponse;
					string fileList = r.Txt;
					DoFileListTxt(fileList);
					break;
				}
			case HttpListenerStatus.hsError:
				AutoUpdateMgr.Instance.Error(AutoUpdateErrorType.auError_NoGetFileList, -1);
				break;
			}
		}
		
		void DoGetServerFileList()
		{
			string resAddr = AutoUpdateMgr.Instance.ResServerAddr;
			string ver = AutoUpdateMgr.Instance.CurrServeResrVersion;
			// use fileList ContentMD5
			string serverFileListMd5 = AutoUpdateMgr.Instance.ServerFileListContentMd5;
			string url = StringHelper.Format("{0}/{1}/{2}.txt", resAddr, ver, serverFileListMd5);
			//AutoUpdateMgr.Instance.CreateHttpTxt(url, OnReadEvent, OnError);
			AutoUpdateMgr.Instance.CreateHttpTxt(url, OnEnd); 
		}
		
		public override  void Enter(AutoUpdateMgr target)
		{
			string ver = target.CurrServeResrVersion;
			if (string.IsNullOrEmpty(ver))
			{
				target.EndAutoUpdate();
				return;
			}
			
			string writePath = target.WritePath;
			if (string.IsNullOrEmpty(writePath))
			{
				target.EndAutoUpdate();
				return;
			}

			target.TotalDownM = 0;
			target.CurDownM = 0;
			DoGetServerFileList();
		}
	}
}

