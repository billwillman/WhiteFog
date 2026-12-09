// 是否允许版本回退
#define _CanBackVer

using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using Utils;
using NsHttpClient;

// 更新模块
namespace AutoUpdate
{
	public enum AutoUpdateState
	{
		// 准备阶段
		auPrepare,
		// 请求检查版本
		auCheckVersionReq,
		// Zip版本信息
		auGetZipVerReq,
		// Zip下载
		auGetResZipReq,
		// 请求资源列表
		auGetResListReq,
		// 解压
		auUnZipRes,
		// 获得某个更新文件
		auUpdateFileProcess,
		// 完成
		auFinished,
		auEnd,
		// 本地文件完整性校验（资源修复）
		auVerifyLocal,
		// 带进度条的过期/损坏缓存淘汰
		auCleanObsolete
	}

	public enum AutoUpdateErrorType
	{
		auError_None = 0,
		auError_NoGetVersion = 1,
		auError_NoGetFileList = 2,
		auError_FileDown = 3,
		auError_ResZipReq = 4,
		auError_ResZipVerReq = 5,
		auError_UnZipError = 6
	}

	public class AutoUpdateMgr: Singleton<AutoUpdateMgr>
	{
		// 是否需要更新Version.txt
		internal bool IsVersionTxtNoUpdate ()
		{
			int ret = string.Compare (LocalResVersion, CurrServeResrVersion, StringComparison.CurrentCultureIgnoreCase);

			// 是否允许版本回退
			#if _CanBackVer
			return ret == 0;
			#else
			return ret >= 0;
			#endif
		}

		internal bool IsFileListNoUpdate()
		{
			return string.Compare (LocalFileListContentMd5, ServerFileListContentMd5, StringComparison.CurrentCultureIgnoreCase) == 0;
		}

		internal bool IsVersionNoUpdate ()
		{
			if (m_ForceCheckFileList || HasUnsyncedActivatedGroups ())
				return false;
			return IsVersionTxtNoUpdate () && IsFileListNoUpdate();
		}

		public AutoUpdateMgr ()
		{
			DownProcess = 0;
			VerifyProcess = 0;
			CleanProcess = 0;
			m_WritePath = FilePathMgr.Instance.WritePath;
			m_StateMgr = new AutoUpdateStateMgr (this);
			m_UpdateFile = new AutoUpdateCfgFile ();
			if (!string.IsNullOrEmpty (m_WritePath)) {
				m_UpdateFile.SaveFileName = StringHelper.Format ("{0}/{1}", m_WritePath, _cUpdateTxt);
			}
			LoadActivatedGroups ();
			RegisterStates ();
		}

		public void SetWritePath (string customWritePath)
		{
			m_WritePath = string.IsNullOrEmpty (customWritePath) ? FilePathMgr.Instance.WritePath : customWritePath;
			if (m_UpdateFile != null && !string.IsNullOrEmpty (m_WritePath)) {
				m_UpdateFile.SaveFileName = StringHelper.Format ("{0}/{1}", m_WritePath, _cUpdateTxt);
			}
			LoadActivatedGroups ();
		}

		internal string WritePath {
			get {
				return m_WritePath;
			}
		}

		private void RegisterStates ()
		{
			AutoUpdateStateMgr.Register (AutoUpdateState.auPrepare,
				new AutoUpdatePrepareState ());

			AutoUpdateStateMgr.Register (AutoUpdateState.auCheckVersionReq, 
				new AutoUpdateCheckVersionState ());
			AutoUpdateStateMgr.Register (AutoUpdateState.auGetResListReq,
				new AutoUpdateFileListState ());

			AutoUpdateStateMgr.Register (AutoUpdateState.auUpdateFileProcess, 
				new AutoUpdateFileDownloadState ());

			AutoUpdateStateMgr.Register (AutoUpdateState.auFinished,
				new AutoUpdateFinishState ());

			AutoUpdateStateMgr.Register (AutoUpdateState.auEnd,
				new AutoUpdateStateEnd ());

			AutoUpdateStateMgr.Register(AutoUpdateState.auGetResZipReq,
				new AutoUpdateResZipReqState());

			AutoUpdateStateMgr.Register(AutoUpdateState.auGetZipVerReq,
				new AutoUpdateGetZipVerReqState());

			AutoUpdateStateMgr.Register(AutoUpdateState.auUnZipRes,
				new AutoUpdateUnZipState());

			AutoUpdateStateMgr.Register(AutoUpdateState.auVerifyLocal,
				new AutoUpdateVerifyState());

			AutoUpdateStateMgr.Register(AutoUpdateState.auCleanObsolete,
				new AutoUpdateCleanState());
		}

		internal void HttpRelease ()
		{
			lock (m_Lock) {
				if (m_HttpClient != null) {
					m_HttpClient.Dispose ();
					m_HttpClient = null;
				}
			}
		}

		private void TasksRelease ()
		{
			lock (m_Lock) {
				if (m_TaskList != null) {
					m_TaskList.Clear ();
				}
			}
		}

		internal void Release ()
		{
			HttpRelease ();
			TasksRelease ();
		}

		public void Clear ()
		{
			m_MiniGameBridgeActive = false;
			if (MiniGame_ResProxyMgr.Instance != null)
				MiniGame_ResProxyMgr.Instance.CancelBridge ();
			lock (m_Lock)
			{
				m_StateMsgList.Clear ();
			}
			Release ();
		}

		public Action<AutoUpdateState> OnStateChanged {
			get;
			set;
		}

		private void CallStateChanged (AutoUpdateState state)
		{
			if (OnStateChanged != null)
				OnStateChanged (state);
		}

		public void ChangeState (AutoUpdateState state)
		{
			//Release ();
			AddChgState (state);
		}

		internal void RemoveLocalFilesFromDiffServerFileList()
		{
			if (m_ServerResListFile == null || m_LocalResListFile == null || string.IsNullOrEmpty(m_WritePath))
				return;

			List<string> removeKeys = null;
			var iter = m_LocalResListFile.GetIter();
			while (iter.MoveNext())
			{
				string newKey = m_ServerResListFile.GetFileContentMd5(iter.Current.Key);
				if (string.IsNullOrEmpty(newKey))
				{
					if (removeKeys == null)
						removeKeys = new List<string>();
					removeKeys.Add(iter.Current.Key);
				}
			}
			iter.Dispose();

			if (removeKeys != null && removeKeys.Count > 0)
			{
				for (int i = 0; i < removeKeys.Count; ++i)
				{
					string key = removeKeys[i];
					m_LocalResListFile.RemoveKey(key);
					string fileName = StringHelper.Format("{0}/{1}", m_WritePath, key);
					if (File.Exists(fileName))
						File.Delete(fileName);
				}
			}
		}

		internal void ServerFileListToClientFileList ()
		{
			if (!string.IsNullOrEmpty (m_WritePath)) {
				m_LocalResListFile.Load (m_ServerResListFile);
				m_ServerResListFile.Clear ();
				string fileName = StringHelper.Format ("{0}/{1}", m_WritePath, AutoUpdateMgr._cFileListTxt);
				m_LocalResListFile.SaveToFile (fileName);
			}
		}

		internal void ServerResVerToClientResVer ()
		{
			if (IsVersionNoUpdate ())
				return;

			if (string.IsNullOrEmpty (m_WritePath))
				return;
			string fileName = StringHelper.Format ("{0}/{1}", m_WritePath, _cVersionTxt);
			LocalResVersion = CurrServeResrVersion;
			LocalFileListContentMd5 = ServerFileListContentMd5;

			FileStream stream = new FileStream (fileName, FileMode.Create, FileAccess.Write);
			try {
				string s = StringHelper.Format ("res={0}\r\nfileList={1}", LocalResVersion, LocalFileListContentMd5);
				byte[] bytes = System.Text.Encoding.ASCII.GetBytes (s);
				stream.Write (bytes, 0, bytes.Length);
			} finally {
				stream.Close ();
				stream.Dispose ();
				stream = null;
			}
		}

		internal void ChangeUpdateFileNames ()
		{
			if (string.IsNullOrEmpty (m_WritePath))
				return;

			ResListFile lookupList = (m_ServerResListFile != null && m_ServerResListFile.Count > 0)
				? m_ServerResListFile
				: m_LocalResListFile;

			var iter = m_UpdateFile.GetIter ();
			while (iter.MoveNext ()) {
				string contentMd5 = iter.Current.Key;
				string fileName = StringHelper.Format ("{0}/{1}", m_WritePath, contentMd5);
				if (File.Exists (fileName)) {
					List<string> targetNames = lookupList.FindAllFileNamesByContentMd5 (contentMd5);
					if (targetNames.Count == 0) {
						string fallback = m_LocalResListFile.FindFileNameMd5 (contentMd5);
						if (!string.IsNullOrEmpty (fallback))
							targetNames.Add (fallback);
					}
					for (int i = 0; i < targetNames.Count; ++i) {
						string fileNameMd5 = targetNames [i];
						string newFileName = StringHelper.Format ("{0}/{1}", m_WritePath, fileNameMd5);
						if (File.Exists (newFileName))
							File.Delete (newFileName);
						if (i == targetNames.Count - 1)
							File.Move (fileName, newFileName);
						else
							File.Copy (fileName, newFileName, true);

						ResListFile.ResInfo sInfo;
						if (m_ServerResListFile != null && m_ServerResListFile.TryGetInfo (fileNameMd5, out sInfo)) {
							m_LocalResListFile.AddFile (fileNameMd5, sInfo.fileContentMd5, sInfo.isFirstDown, sInfo.fileSize, sInfo.deliveryTier, sInfo.downloadGroups);
						}
					}
					if (File.Exists (fileName))
						File.Delete (fileName);
				}
			}
			iter.Dispose ();

			m_UpdateFile.Clear ();
			string updateFileName = StringHelper.Format ("{0}/{1}", m_WritePath, _cUpdateTxt);
			if (File.Exists (updateFileName))
				File.Delete (updateFileName);
		}

		internal void PreparePostDownloadCleanup ()
		{
			ChangeUpdateFileNames ();

			// 同步本地已拥有且未改 MD5 条目的最新阶段/章节元数据（绝不虚报未下载的边玩边下或未激活章节包）
			if (m_ServerResListFile != null && m_ServerResListFile.Count > 0) {
				var existingKeys = new List<string> ();
				var iter = m_LocalResListFile.GetIter ();
				while (iter.MoveNext ())
					existingKeys.Add (iter.Current.Key);
				iter.Dispose ();

				for (int i = 0; i < existingKeys.Count; ++i) {
					string key = existingKeys [i];
					ResListFile.ResInfo localInfo;
					ResListFile.ResInfo serverInfo;
					if (m_LocalResListFile.TryGetInfo (key, out localInfo) &&
						m_ServerResListFile.TryGetInfo (key, out serverInfo) &&
						string.Compare (localInfo.fileContentMd5, serverInfo.fileContentMd5, StringComparison.CurrentCultureIgnoreCase) == 0) {
						m_LocalResListFile.AddFile (key, serverInfo.fileContentMd5, serverInfo.isFirstDown, serverInfo.fileSize, serverInfo.deliveryTier, serverInfo.downloadGroups);
					}
				}
			}

			PendingCleanFilePaths.Clear ();
			PendingRemoveManifestKeys.Clear ();
			if (m_ServerResListFile != null && m_ServerResListFile.Count > 0 && !string.IsNullOrEmpty (m_WritePath)) {
				List<string> obsoleteKeys = m_LocalResListFile.GetObsoleteLocalKeys (m_ServerResListFile, m_MaxAutoUpdateTier, m_ActivatedGroups);
				for (int i = 0; i < obsoleteKeys.Count; ++i) {
					string key = obsoleteKeys [i];
					PendingRemoveManifestKeys.Add (key);
					string fullPath = StringHelper.Format ("{0}/{1}", m_WritePath, key);
					if (File.Exists (fullPath))
						PendingCleanFilePaths.Add (fullPath);
				}
			}

			CleanedFileCount = 0;
			TotalCleanFileCount = PendingCleanFilePaths.Count;
			CleanProcess = TotalCleanFileCount == 0 ? 1.0f : 0.0f;
			NextStateAfterClean = AutoUpdateState.auEnd;
			CommitAfterClean = true;
		}

		internal void CommitClientManifestAndVersion ()
		{
			for (int i = 0; i < PendingRemoveManifestKeys.Count; ++i)
				m_LocalResListFile.RemoveKey (PendingRemoveManifestKeys [i]);
			PendingRemoveManifestKeys.Clear ();
			PendingCleanFilePaths.Clear ();

			if (!string.IsNullOrEmpty (m_WritePath)) {
				string listPath = StringHelper.Format ("{0}/{1}", m_WritePath, _cFileListTxt);
				m_LocalResListFile.SaveToFile (listPath);

				if (!string.IsNullOrEmpty (CurrServeResrVersion) && !string.IsNullOrEmpty (ServerFileListContentMd5)) {
					LocalResVersion = CurrServeResrVersion;
					LocalFileListContentMd5 = ServerFileListContentMd5;
					string verPath = StringHelper.Format ("{0}/{1}", m_WritePath, _cVersionTxt);
					FileStream stream = new FileStream (verPath, FileMode.Create, FileAccess.Write);
					try {
						string s = StringHelper.Format ("res={0}\r\nfileList={1}", LocalResVersion, LocalFileListContentMd5);
						byte[] bytes = System.Text.Encoding.ASCII.GetBytes (s);
						stream.Write (bytes, 0, bytes.Length);
					} finally {
						stream.Close ();
						stream.Dispose ();
					}
				}
			}

			m_SyncedGroups.Clear ();
			foreach (string g in m_ActivatedGroups)
				m_SyncedGroups.Add (g);
			SaveActivatedGroups ();

			if (m_ServerResListFile != null)
				m_ServerResListFile.Clear ();
			m_ForceCheckFileList = false;
			m_IsRepairMode = false;
			m_RepairFullReset = false;
			CommitAfterClean = false;
		}

		private void AddChgState (AutoUpdateState state)
		{
			AutoUpdateMsgNode node = AutoUpdateMsgNode.Create ();
			node.autoUpdateState = (int)state;
			lock (m_Lock) {
				m_StateMsgList.AddLast (node);
			}
		}

		private void AddErrMsg (AutoUpdateErrorType errType, int errStatus)
		{
			AutoUpdateMsgNode node = AutoUpdateMsgNode.Create ();
			node.errType = (int)errType;
			node.errStatus = errStatus;
			lock (m_Lock) {
				m_StateMsgList.AddLast (node);
			}
		}

		public int ThreadCount
		{
			get
			{
				lock (m_Lock)
				{
					return m_ThreadCount;
				}
			}

			protected set
			{
				lock (m_Lock)
				{
					m_ThreadCount = value;
				}
			}
		}

		// 小游戏第 1 段启动首包 Loading 条入口（仅拉取最新总表 + Tier 1 首包输出；App 原生端首包已在 StreamingAssets 内，调用后直接安全完成 auEnd）
		public void StartFirstPackageAutoUpdate (string url, float connectTimeOut = 5.0f)
		{
			if (UseMiniGameProxyBridge) {
				StartInternalAutoUpdate (url, 1, connectTimeOut, 1024 * 64, false, false, ResListFile.TierFirstPackage, null);
				return;
			}
			Clear ();
			m_ResServerAddr = url;
			DownProcess = 1f;
			AddChgState (AutoUpdateState.auEnd);
		}

		// 全平台通用：进入游戏登录完的【二次下载】多线程入口（App 走差量持久化热更，微信小游戏自动桥接 MiniGame_ResProxyMgr 走 UnityWebRequest + WXAssetBundle）
		public void StartMultAutoUpdate(string url, int threadCnt = 5, float connectTimeOut = 5.0f, int httpFileBufSize = 1024 * 64)
		{
			StartInternalAutoUpdate (url, threadCnt, connectTimeOut, httpFileBufSize, false, false, m_MaxAutoUpdateTier, null);
		}


		// 全平台通用：进入游戏登录完的【二次下载】标准入口
		public void StartAutoUpdate (string url, float connectTimeOut = 5.0f, int httpFileBufSize = 1024 * 64)
		{
			StartMultAutoUpdate(url, 1, connectTimeOut, httpFileBufSize);
		}

		// 外部按章节/阶段触发二次分包下载；激活后会持久化记录，后续版本登录例行 AutoUpdate 将自动纳入该章节差异热更
		public void StartGroupAutoUpdate (string groupName, string url, int threadCnt = 5, float connectTimeOut = 5.0f, int httpFileBufSize = 1024 * 64)
		{
			ActivateDownloadGroup (groupName);
			m_ForceCheckFileList = true;
			StartInternalAutoUpdate (url, threadCnt, connectTimeOut, httpFileBufSize, false, false, m_MaxAutoUpdateTier, NormalizeGroup (groupName));
		}

		// 资源修复入口：带进度条校验本地文件完整性 -> 带进度条清理损坏/过期/孤儿残留 -> 精准重下缺失与损坏文件（fullReset=true 时清空可写缓存全量重下）
		public void StartRepairAutoUpdate (string url, bool fullReset = false, int threadCnt = 5, float connectTimeOut = 5.0f, int httpFileBufSize = 1024 * 64)
		{
			m_ForceCheckFileList = true;
			StartInternalAutoUpdate (url, threadCnt, connectTimeOut, httpFileBufSize, true, fullReset, m_MaxAutoUpdateTier, null);
		}

		public bool UseMiniGameProxyBridge {
			get { return m_UseMiniGameProxyBridge; }
			set { m_UseMiniGameProxyBridge = value; }
		}

		private void StartInternalAutoUpdate (string url, int threadCnt, float connectTimeOut, int httpFileBufSize, bool repairMode, bool repairFullReset, byte effectiveMaxTier, string specificGroup)
		{
			Clear ();
			m_ResServerAddr = url;
			m_IsRepairMode = repairMode;
			m_RepairFullReset = repairFullReset;
			if (repairMode)
				m_ForceCheckFileList = true;

			DownProcess = 0;
			VerifyProcess = 0;
			CleanProcess = 0;
			VerifiedFileCount = 0;
			TotalVerifyFileCount = 0;
			CorruptedFileCount = 0;
			CleanedFileCount = 0;
			TotalCleanFileCount = 0;
			PendingCleanFilePaths.Clear ();
			PendingRemoveManifestKeys.Clear ();
			CommitAfterClean = false;

			TotalDownM = 0;
			CurDownM = 0;
			ThreadCount = threadCnt;
			m_HttpConnectTimeOut = connectTimeOut;
			m_HttpFileBufSize = httpFileBufSize;

			if (m_UseMiniGameProxyBridge) {
				m_MiniGameBridgeActive = true;
				AddChgState (AutoUpdateState.auPrepare);
				MiniGame_ResProxyMgr proxy = MiniGame_ResProxyMgr.EnsureHost ();
				proxy.StartAutoUpdateBridge (
					url,
					effectiveMaxTier,
					specificGroup,
					m_ActivatedGroups,
					repairMode,
					repairFullReset,
					m_CleanFilesPerFrame,
					(serverVer, listMd5) => {
						CurrServeResrVersion = serverVer;
						ServerFileListContentMd5 = listMd5;
					},
					state => {
						if (state == AutoUpdateState.auEnd) {
							LocalResVersion = CurrServeResrVersion;
							LocalFileListContentMd5 = ServerFileListContentMd5;
							m_SyncedGroups.Clear ();
							foreach (string g in m_ActivatedGroups)
								m_SyncedGroups.Add (g);
							m_ForceCheckFileList = false;
							m_IsRepairMode = false;
							m_RepairFullReset = false;
						}
						AddChgState (state);
					},
					(verifyP, verifiedCnt, totalVerifyCnt, brokenCnt) => {
						VerifyProcess = verifyP;
						VerifiedFileCount = verifiedCnt;
						TotalVerifyFileCount = totalVerifyCnt;
						CorruptedFileCount = brokenCnt;
					},
					(cleanP, cleanedCnt, totalCleanCnt) => {
						CleanProcess = cleanP;
						CleanedFileCount = cleanedCnt;
						TotalCleanFileCount = totalCleanCnt;
					},
					(downP, curMB, totalMB) => {
						DownProcess = downP;
						CurDownM = curMB;
						TotalDownM = totalMB;
					},
					(errType, errCode) => {
						AddErrMsg (errType, errCode);
					});
				return;
			}

			AddChgState (AutoUpdateState.auPrepare);
		}

		public bool ActivateDownloadGroup (string groupName)
		{
			string norm = NormalizeGroup (groupName);
			bool added = m_ActivatedGroups.Add (norm);
			if (added || !m_SyncedGroups.Contains (norm)) {
				m_ForceCheckFileList = true;
				SaveActivatedGroups ();
			}
			return added;
		}

		public bool IsDownloadGroupActivated (string groupName)
		{
			return m_ActivatedGroups.Contains (NormalizeGroup (groupName));
		}

		public string[] GetActivatedDownloadGroups ()
		{
			string[] arr = new string[m_ActivatedGroups.Count];
			m_ActivatedGroups.CopyTo (arr);
			return arr;
		}

		internal HashSet<string> ActivatedGroups {
			get { return m_ActivatedGroups; }
		}

		public byte MaxAutoUpdateTier {
			get { return m_MaxAutoUpdateTier; }
			set { m_MaxAutoUpdateTier = value < ResListFile.TierFirstPackage ? ResListFile.TierFirstPackage : value; }
		}

		internal bool IsRepairMode {
			get { return m_IsRepairMode; }
		}

		internal bool IsRepairFullReset {
			get { return m_RepairFullReset; }
		}

		public float VerifyProcess {
			get { lock (m_Lock) { return m_VerifyProcess; } }
			internal set { lock (m_Lock) { m_VerifyProcess = value; } }
		}

		public float CleanProcess {
			get { lock (m_Lock) { return m_CleanProcess; } }
			internal set { lock (m_Lock) { m_CleanProcess = value; } }
		}

		public int VerifiedFileCount { get; internal set; }
		public int TotalVerifyFileCount { get; internal set; }
		public int CorruptedFileCount { get; internal set; }
		public int CleanedFileCount { get; internal set; }
		public int TotalCleanFileCount { get; internal set; }
		public int CleanFilesPerFrame { get { return m_CleanFilesPerFrame; } set { m_CleanFilesPerFrame = value > 0 ? value : 1; } }
		public long VerifyBytesPerFrame { get { return m_VerifyBytesPerFrame; } set { m_VerifyBytesPerFrame = value > 65536 ? value : 65536; } }

		private static string NormalizeGroup (string raw)
		{
			if (string.IsNullOrEmpty (raw))
				return "base";
			string trimmed = raw.Trim ().ToLowerInvariant ();
			return string.IsNullOrEmpty (trimmed) ? "base" : trimmed;
		}

		private bool HasUnsyncedActivatedGroups ()
		{
			foreach (string g in m_ActivatedGroups) {
				if (!m_SyncedGroups.Contains (g))
					return true;
			}
			return false;
		}

		private void LoadActivatedGroups ()
		{
			m_ActivatedGroups.Clear ();
			m_SyncedGroups.Clear ();
			m_ActivatedGroups.Add ("base");
			m_SyncedGroups.Add ("base");
			if (string.IsNullOrEmpty (m_WritePath))
				return;
			string path = StringHelper.Format ("{0}/{1}", m_WritePath, _cActivatedGroupsTxt);
			if (!File.Exists (path))
				return;
			try {
				string[] lines = File.ReadAllLines (path, System.Text.Encoding.ASCII);
				for (int i = 0; i < lines.Length; ++i) {
					string line = lines [i].Trim ();
					if (line.StartsWith ("active=", StringComparison.OrdinalIgnoreCase)) {
						string[] parts = line.Substring (7).Split ('|');
						for (int j = 0; j < parts.Length; ++j)
							m_ActivatedGroups.Add (NormalizeGroup (parts [j]));
					} else if (line.StartsWith ("synced=", StringComparison.OrdinalIgnoreCase)) {
						m_SyncedGroups.Clear ();
						string[] parts = line.Substring (7).Split ('|');
						for (int j = 0; j < parts.Length; ++j)
							if (!string.IsNullOrEmpty (parts [j].Trim ()))
								m_SyncedGroups.Add (NormalizeGroup (parts [j]));
					}
				}
			} catch (Exception) { }
		}

		private void SaveActivatedGroups ()
		{
			if (string.IsNullOrEmpty (m_WritePath))
				return;
			try {
				if (!Directory.Exists (m_WritePath))
					Directory.CreateDirectory (m_WritePath);
				string path = StringHelper.Format ("{0}/{1}", m_WritePath, _cActivatedGroupsTxt);
				string activeStr = string.Join ("|", new List<string> (m_ActivatedGroups).ToArray ());
				string syncedStr = string.Join ("|", new List<string> (m_SyncedGroups).ToArray ());
				File.WriteAllText (path, "active=" + activeStr + "\r\nsynced=" + syncedStr + "\r\n", System.Text.Encoding.ASCII);
			} catch (Exception) { }
		}

		public float HttpConnectTimeOut {
			get {
				return m_HttpConnectTimeOut;
			}
		}

		public int HttpFileBufSize {
			get {
				return m_HttpFileBufSize;
			}
		}

		internal void EndAutoUpdate ()
		{
			//Release ();
			AddChgState (AutoUpdateState.auEnd);
		}

		// 新的HTTP框架文本请求
		internal void CreateHttpTxt(string url, Action<HttpClient, HttpListenerStatus> onEnd, Action<HttpClient> onProcess = null)
		{
			if (string.IsNullOrEmpty(url))
				return;

			HttpRelease ();
			HttpClientStrResponse response = new HttpClientStrResponse (4 * 1024);
			lock (m_Lock)
			{
				m_HttpClient = HttpHelper.OpenUrl<HttpClientStrResponse>(url, response, onEnd, onProcess, m_HttpConnectTimeOut);   
			}
		}

		internal HttpClient CreateHttpTxt (string url, Action<HttpClientResponse, long> OnReadEvt, 
		                                  Action<HttpClientResponse, int> OnErrorEvt)
		{
			HttpRelease ();
			HttpClientStrResponse response = new HttpClientStrResponse (4 * 1024);
			response.OnReadEvt = OnReadEvt;
			response.OnErrorEvt = OnErrorEvt;
			lock (m_Lock)
			{
				m_HttpClient = new HttpClient (url, response, m_HttpConnectTimeOut);
			}
			return m_HttpClient;
		}

		// 新的下载文件接口
		internal void CreateHttpFile(string url, long process, Action<HttpClient, HttpListenerStatus> onEnd, Action<HttpClient> onProcess)
		{
			if (string.IsNullOrEmpty(m_WritePath) || string.IsNullOrEmpty(url))
				return;
			string fileName = Path.GetFileName (url);
			string dstFileName = StringHelper.Format ("{0}/{1}", m_WritePath, fileName);
			HttpRelease ();
			HttpClientFileStream response = new HttpClientFileStream (dstFileName, process, m_HttpFileBufSize);
			lock (m_Lock)
			{
				m_HttpClient = HttpHelper.OpenUrl<HttpClientFileStream>(url, response, onEnd, onProcess, m_HttpConnectTimeOut);
			}
		}

		internal HttpClient CreateHttpFile (string url, long process, Action<HttpClientResponse, long> OnReadEvt,
		                                   Action<HttpClientResponse, int> OnErrorEvt)
		{
			if (string.IsNullOrEmpty (m_WritePath))
				return null;
			string fileName = Path.GetFileName (url);
			string dstFileName = StringHelper.Format ("{0}/{1}", m_WritePath, fileName);
			HttpRelease ();
			HttpClientFileStream response = new HttpClientFileStream (dstFileName, process, m_HttpFileBufSize);
			response.OnReadEvt = OnReadEvt;
			response.OnErrorEvt = OnErrorEvt;
			lock (m_Lock)
			{
				m_HttpClient = new HttpClient (url, response, process, m_HttpConnectTimeOut, 5.0f);
			}
			return m_HttpClient;
		}

		internal WWWFileLoadTask CreateWWWStreamAssets (string fileName, bool usePlatform)
		{
			WWWFileLoadTask ret = WWWFileLoadTask.LoadFileAtStreamingAssetsPath (fileName, usePlatform);
			lock (m_Lock) {
				m_TaskList.AddTask (ret, true);
			}
			return ret;
		}

		public string ResServerAddr {
			get {
				return m_ResServerAddr;

			}
		}

		internal string CurrServeResrVersion {
			get;
			set;
		}

		internal string ServerFileListContentMd5 {
			get;
			set;
		}

		// 当前要下载的Zip文件名
		internal string CurrUpdateZipFileMd5
		{
			get;
			set;
		}

		internal string ServerZipVerMd5
		{
			get;
			set;
		}

		internal string LocalResVersion {
			get;
			set;
		}

		internal string LocalFileListContentMd5 {
			get;
			set;
		}

		public Action<AutoUpdateErrorType, int> OnError {
			get;
			set;
		}

		internal void Error (AutoUpdateErrorType errType, int status)
		{
			AddErrMsg (errType, status);
		}

		public void Update ()
		{
			if (m_MiniGameBridgeActive) {
				if (MiniGame_ResProxyMgr.Instance != null)
					MiniGame_ResProxyMgr.Instance.StepBridgeFromAutoUpdate ();
				StateMsgUpdate ();
				return;
			}
			TasksUpdate ();
			StateUpdate ();
			StateMsgUpdate ();
		}

		// 需要下载的兆
		public double TotalDownM
		{
			get
			{
				lock (m_Lock)
				{
					return m_TotalDownM;
				}
			}

			internal set
			{
				lock (m_Lock)
				{
					m_TotalDownM = value;
				}
			}
		}

		// 已经下载的兆数
		public double CurDownM
		{
			get
			{
				lock (m_Lock)
				{
					return m_CurDownM;
				}
			}

			internal set
			{
				lock (m_Lock)
				{
					m_CurDownM = value;
				}
			}
		}

		void StateMsgUpdate ()
		{
			do {
				LinkedListNode<AutoUpdateMsgNode> node;
				lock (m_Lock) {
					node = m_StateMsgList.First;
					if (node == null)
						break;
					m_StateMsgList.RemoveFirst ();
				}

				if (node.Value.autoUpdateState >= 0) {
					AutoUpdateState state = (AutoUpdateState)node.Value.autoUpdateState;
					if (m_MiniGameBridgeActive) {
						if (state == AutoUpdateState.auEnd)
							m_MiniGameBridgeActive = false;
						CallStateChanged (state);
					} else {
						Release();
						if (m_StateMgr.ChangeState (state))
							CallStateChanged (state);
					}
				} else if (node.Value.errType >= 0) {
					m_MiniGameBridgeActive = false;
					AutoUpdateErrorType errType = (AutoUpdateErrorType)node.Value.errType; 
					if (OnError != null)
						OnError (errType, node.Value.errStatus);
				}
			} while (true);
		}

		void TasksUpdate ()
		{
			lock (m_Lock) {
				if (m_TaskList != null)
					m_TaskList.Process ();
			}
		}

		void StateUpdate ()
		{
			if (m_StateMgr != null)
				m_StateMgr.Process (this);
		}

		/*
		public Action<int, long, bool> OnDownloadFileEvt
		{
			get;
			set;
		}*/

		public float DownProcess {
			get {
				float ret;
				lock (m_Lock) {
					ret = m_DownProcess;
				}
				
				return ret;
			}
			
			internal set {
				lock (m_Lock) {
					m_DownProcess = value;
				}
			}
		}

		/*
		internal void CallDownloadFileEvt(int idx, long readBytes, bool isDone)
		{
			if (OnDownloadFileEvt != null)
				OnDownloadFileEvt(idx, readBytes, isDone);
		}*/

		// 获得Zip的MD5
		internal void GetResZipFileMd5(string content, out string zipMd5)
		{
			zipMd5 = string.Empty;
			if (string.IsNullOrEmpty(content))
				return;
			string[] lines = content.Split('\n');
			if (lines == null || lines.Length <= 0)
				return;
			for (int i = 0; i < lines.Length; ++i) {
				string line = lines [i].Trim();
				if (string.IsNullOrEmpty (line))
					continue;
				if (line.StartsWith("zip=", StringComparison.CurrentCultureIgnoreCase))
				{
					string str = line.Substring(4);
					zipMd5 = str.Trim();
					break;
				}
			}
		}

		public static bool GetResVerByFileName(string fileName, out string ver, out string fileListMd5, out string zipMd5)
		{
			ver = string.Empty;
			fileListMd5 = string.Empty;
			zipMd5 = string.Empty;
			if (string.IsNullOrEmpty(fileName) || !File.Exists(fileName))
				return false;
			FileStream stream = new FileStream(fileName, FileMode.Open, FileAccess.Read);
			try
			{
				if (stream.Length > 0)
				{
					byte[] buf = new byte[stream.Length];
					stream.Read(buf, 0, buf.Length);
					string content = System.Text.Encoding.ASCII.GetString(buf);
					return GetResVer(content, out ver, out fileListMd5, out zipMd5);
				}
			} finally
			{
				stream.Close();
				stream.Dispose();
			}

			return false;
		}

		public static bool GetResVer (string content, out string ver, out string fileListMd5, out string zipMd5)
		{
			ver = string.Empty;
			fileListMd5 = string.Empty;
			zipMd5 = string.Empty;
			if (string.IsNullOrEmpty (content))
				return false;
			char[] split = new char[1];
			split [0] = '\n';
			string[] lines = content.Split (split, StringSplitOptions.RemoveEmptyEntries);
			if (lines == null || lines.Length <= 0)
				return false;
			for (int i = 0; i < lines.Length; ++i) {
				string line = lines [i].Trim ();
				if (string.IsNullOrEmpty (line))
					continue;
				int idx = line.IndexOf ('=');
				if (idx >= 0) {
					string preStr = line.Substring (0, idx);
					string valueStr = line.Substring (idx + 1);
					if (string.Compare (preStr, "res", StringComparison.CurrentCultureIgnoreCase) == 0) {
						ver = valueStr.Trim ();
					} else if (string.Compare (preStr, "fileList", StringComparison.CurrentCultureIgnoreCase) == 0) {
						fileListMd5 = valueStr.Trim ();
					} else if (string.Compare(preStr, "zip", StringComparison.CurrentCultureIgnoreCase) == 0)
					{
						zipMd5 = valueStr.Trim();
					}
				}
			}

			return true;
		}

		internal void DownloadUpdateToUpdateTxt (AutoUpdateCfgItem item)
		{
			if (m_UpdateFile == null)
				return;
			if (m_UpdateFile.DownloadUpdate (item))
				m_UpdateFile.SaveToLastFile ();
		}

		// 需要更新的文件大小
		internal void UpdateTotalDownloadBytes(ResListFile.ResDiffInfo[] newInfos)
		{
			double downBytes = 0;
			double M = 1024 * 1024;
			if (newInfos != null && newInfos.Length > 0)
			{
				for (int i = 0; i < newInfos.Length; ++i)
				{
					ResListFile.ResDiffInfo info = newInfos[i];
					downBytes += ((double)info.fileSize)/M;
				}
			}
				
			TotalDownM = downBytes;
		}

		internal void UpdateToUpdateTxt (ResListFile.ResDiffInfo[] newInfos)
		{
			if (newInfos == null || m_UpdateFile == null)
				return;
			if (newInfos.Length <= 0) {
				m_UpdateFile.RemoveAllDowningFiles ();
				m_UpdateFile.Clear ();
				m_UpdateFile.SaveToLastFile ();
				return;
			}

			if (m_UpdateFile.UpdateToRemoveFiles (newInfos))
				m_UpdateFile.SaveToLastFile ();
		}

		internal void LoadServerResVer (string ver)
		{
			if (string.IsNullOrEmpty (ver))
				return;

			string v;
			string fileListMd5;
			string zipMd5;
			if (GetResVer (ver, out v, out fileListMd5, out zipMd5)) {
				CurrServeResrVersion = v;
				ServerFileListContentMd5 = fileListMd5;
				ServerZipVerMd5 = zipMd5;
			}
		}

		internal ResListFile LocalResListFile {
			get {
				return m_LocalResListFile;
			}
		}

		internal ResListFile ServerResListFile {
			get {
				return m_ServerResListFile;
			}
		}

		internal AutoUpdateCfgFile LocalUpdateFile {
			get {
				return m_UpdateFile;
			}
		}

		private struct AutoUpdateMsgNode
		{
			public static AutoUpdateMsgNode Create ()
			{
				AutoUpdateMsgNode ret = new AutoUpdateMsgNode ();
				ret.autoUpdateState = -1;
				ret.errType = -1;
				ret.errStatus = 0;
				return ret;
			}

			public int autoUpdateState;
			public int errType;
			public int errStatus;
		}

		internal static readonly string _cVersionTxt = "version.txt";
		internal static readonly string _cFileListTxt = "fileList.txt";
		internal static readonly string _cUpdateTxt = "update.txt";
		internal static readonly string _cActivatedGroupsTxt = "activated_groups.txt";

		internal readonly List<string> PendingCleanFilePaths = new List<string> ();
		internal readonly List<string> PendingRemoveManifestKeys = new List<string> ();
		internal AutoUpdateState NextStateAfterClean = AutoUpdateState.auEnd;
		internal bool CommitAfterClean = false;

		private byte m_MaxAutoUpdateTier = ResListFile.TierSecondary;
		private readonly HashSet<string> m_ActivatedGroups = new HashSet<string> (StringComparer.OrdinalIgnoreCase) { "base" };
		private readonly HashSet<string> m_SyncedGroups = new HashSet<string> (StringComparer.OrdinalIgnoreCase) { "base" };
		private bool m_ForceCheckFileList = false;
		private bool m_IsRepairMode = false;
		private bool m_RepairFullReset = false;
		private float m_VerifyProcess = 0f;
		private float m_CleanProcess = 0f;
		private int m_CleanFilesPerFrame = 8;
		private long m_VerifyBytesPerFrame = 4 * 1024 * 1024;
		private bool m_MiniGameBridgeActive = false;
		private bool m_UseMiniGameProxyBridge =
#if (UNITY_WEIXINMINIGAME || UNITY_WEBGL) && !UNITY_EDITOR
			true;
#else
			false;
#endif
		
		private AutoUpdateStateMgr m_StateMgr = null;
		private HttpClient m_HttpClient = null;
		private string m_WritePath = string.Empty;
		private TaskList m_TaskList = new TaskList ();
		private ResListFile m_LocalResListFile = new ResListFile ();
		private ResListFile m_ServerResListFile = new ResListFile ();
		private AutoUpdateCfgFile m_UpdateFile = null;
		private double m_TotalDownM = 0;
		private double m_CurDownM = 0;
		private float m_DownProcess = 0;
		private object m_Lock = new object ();
		// 资源服务器地址 例如：http://192.168.199.147:1983
		private string m_ResServerAddr = string.Empty;
		private LinkedList<AutoUpdateMsgNode> m_StateMsgList = new LinkedList<AutoUpdateMsgNode> ();
		private float m_HttpConnectTimeOut = 5.0f;
		private int m_HttpFileBufSize = 1024 * 64;
		private int m_ThreadCount = 1;
	}
}