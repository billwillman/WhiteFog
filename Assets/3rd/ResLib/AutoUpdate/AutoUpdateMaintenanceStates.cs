using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Utils;

namespace AutoUpdate
{
	// 资源修复：分帧校验本地可写目录文件完整性（存在性 + 字节大小 + 内容 MD5，并识别孤儿残留与只读 StreamingAssets 首包基线），实时更新 VerifyProcess (0..1)
	public class AutoUpdateVerifyState : AutoUpdateBaseState
	{
		private struct VerifyEntry
		{
			public string key;
			public ResListFile.ResInfo serverInfo;
			public bool shouldExistInScope;
		}

		private readonly ResListFile m_StreamingBaseline = new ResListFile();
		private readonly ResListFile m_VerifiedLocal = new ResListFile();
		private readonly List<VerifyEntry> m_Entries = new List<VerifyEntry>();
		private readonly List<ResListFile.ResDiffInfo> m_Redownloads = new List<ResListFile.ResDiffInfo>();
		private readonly List<string> m_CorruptOrOrphanFiles = new List<string>();
		private bool m_WaitingStreamingList;
		private int m_Cursor;

		public override void Enter(AutoUpdateMgr target)
		{
			m_StreamingBaseline.Clear();
			m_VerifiedLocal.Clear();
			m_Entries.Clear();
			m_Redownloads.Clear();
			m_CorruptOrOrphanFiles.Clear();
			m_Cursor = 0;
			target.VerifyProcess = 0f;
			target.VerifiedFileCount = 0;
			target.TotalVerifyFileCount = 0;
			target.CorruptedFileCount = 0;

			m_WaitingStreamingList = true;
			WWWFileLoadTask task = target.CreateWWWStreamAssets(AutoUpdateMgr._cFileListTxt, true);
			task.AddResultEvent(t =>
			{
				WWWFileLoadTask www = t as WWWFileLoadTask;
				if (t != null && t.IsOk && www != null && !string.IsNullOrEmpty(www.Text))
					m_StreamingBaseline.Load(www.Text);
				m_WaitingStreamingList = false;
				PrepareVerifyPlan(AutoUpdateMgr.Instance);
			});
		}

		private void PrepareVerifyPlan(AutoUpdateMgr target)
		{
			string writePath = target.WritePath;
			ResListFile server = target.ServerResListFile;
			if (string.IsNullOrEmpty(writePath) || server == null || server.Count == 0)
			{
				target.VerifyProcess = 1f;
				target.EndAutoUpdate();
				return;
			}

			var serverKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var iter = server.GetIter();
			while (iter.MoveNext())
			{
				serverKeys.Add(iter.Current.Key);
				VerifyEntry entry = new VerifyEntry();
				entry.key = iter.Current.Key;
				entry.serverInfo = iter.Current.Value;
				entry.shouldExistInScope = ResListFile.ShouldDownloadForScope(entry.serverInfo, target.MaxAutoUpdateTier, target.ActivatedGroups);
				m_Entries.Add(entry);
			}
			iter.Dispose();

			// 扫描可写目录中不在最新权威总表内的孤儿/临时残留文件
			if (Directory.Exists(writePath))
			{
				string[] diskFiles = Directory.GetFiles(writePath, "*", SearchOption.TopDirectoryOnly);
				for (int i = 0; i < diskFiles.Length; ++i)
				{
					string name = Path.GetFileName(diskFiles[i]);
					if (IsMetaControlFile(name))
						continue;
					if (target.IsRepairFullReset || !serverKeys.Contains(name))
						m_CorruptOrOrphanFiles.Add(diskFiles[i]);
				}
			}

			target.TotalVerifyFileCount = m_Entries.Count;
			if (m_Entries.Count == 0)
				FinishVerification(target);
		}

		private static bool IsMetaControlFile(string name)
		{
			return string.Equals(name, AutoUpdateMgr._cVersionTxt, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(name, AutoUpdateMgr._cFileListTxt, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(name, AutoUpdateMgr._cUpdateTxt, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(name, AutoUpdateMgr._cActivatedGroupsTxt, StringComparison.OrdinalIgnoreCase);
		}

		public override void Process(AutoUpdateMgr target)
		{
			if (m_WaitingStreamingList || m_Entries.Count == 0)
				return;

			string writePath = target.WritePath;
			long budget = target.VerifyBytesPerFrame;
			long consumed = 0;

			while (m_Cursor < m_Entries.Count)
			{
				VerifyEntry entry = m_Entries[m_Cursor++];
				string diskPath = StringHelper.Format("{0}/{1}", writePath, entry.key);
				string streamingMd5 = m_StreamingBaseline.GetFileContentMd5(entry.key);
				bool baselineMatchesServer = !string.IsNullOrEmpty(streamingMd5) &&
					string.Compare(streamingMd5, entry.serverInfo.fileContentMd5, StringComparison.OrdinalIgnoreCase) == 0;

				if (target.IsRepairFullReset)
				{
					if (baselineMatchesServer)
					{
						m_VerifiedLocal.AddFile(entry.key, entry.serverInfo.fileContentMd5, entry.serverInfo.isFirstDown,
							entry.serverInfo.fileSize, entry.serverInfo.deliveryTier, entry.serverInfo.downloadGroups);
					}
					else if (entry.shouldExistInScope)
					{
						QueueRedownload(entry);
					}
				}
				else if (File.Exists(diskPath))
				{
					FileInfo fi = new FileInfo(diskPath);
					consumed += Math.Max(4096L, fi.Length);
					bool sizeOk = entry.serverInfo.fileSize <= 0 || fi.Length == entry.serverInfo.fileSize;
					bool hashOk = sizeOk && string.Compare(ComputeFileMd5(diskPath), entry.serverInfo.fileContentMd5, StringComparison.OrdinalIgnoreCase) == 0;
					if (hashOk)
					{
						m_VerifiedLocal.AddFile(entry.key, entry.serverInfo.fileContentMd5, entry.serverInfo.isFirstDown,
							entry.serverInfo.fileSize, entry.serverInfo.deliveryTier, entry.serverInfo.downloadGroups);
					}
					else
					{
						target.CorruptedFileCount++;
						m_CorruptOrOrphanFiles.Add(diskPath);
						if (baselineMatchesServer)
						{
							// 删掉可写目录损坏覆盖件后即可安全回退读取只读 StreamingAssets 内置完好首包
							m_VerifiedLocal.AddFile(entry.key, entry.serverInfo.fileContentMd5, entry.serverInfo.isFirstDown,
								entry.serverInfo.fileSize, entry.serverInfo.deliveryTier, entry.serverInfo.downloadGroups);
						}
						else if (entry.shouldExistInScope)
						{
							QueueRedownload(entry);
						}
					}
				}
				else
				{
					consumed += 2048L;
					if (baselineMatchesServer)
					{
						m_VerifiedLocal.AddFile(entry.key, entry.serverInfo.fileContentMd5, entry.serverInfo.isFirstDown,
							entry.serverInfo.fileSize, entry.serverInfo.deliveryTier, entry.serverInfo.downloadGroups);
					}
					else if (entry.shouldExistInScope)
					{
						target.CorruptedFileCount++;
						QueueRedownload(entry);
					}
				}

				target.VerifiedFileCount = m_Cursor;
				target.VerifyProcess = (float)m_Cursor / (float)m_Entries.Count;
				if (consumed >= budget && m_Cursor < m_Entries.Count)
					break;
			}

			if (m_Cursor >= m_Entries.Count)
				FinishVerification(target);
		}

		private void QueueRedownload(VerifyEntry entry)
		{
			ResListFile.ResDiffInfo diff = new ResListFile.ResDiffInfo();
			diff.fileName = entry.key;
			diff.fileContentMd5 = entry.serverInfo.fileContentMd5;
			diff.fileSize = entry.serverInfo.fileSize;
			m_Redownloads.Add(diff);
		}

		private void FinishVerification(AutoUpdateMgr target)
		{
			target.VerifyProcess = 1.0f;
			target.LocalResListFile.Load(m_VerifiedLocal);

			ResListFile.ResDiffInfo[] diffs = m_Redownloads.ToArray();
			target.UpdateToUpdateTxt(diffs);
			target.UpdateTotalDownloadBytes(diffs);

			target.PendingCleanFilePaths.Clear();
			target.PendingRemoveManifestKeys.Clear();
			var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < m_CorruptOrOrphanFiles.Count; ++i)
			{
				if (uniquePaths.Add(m_CorruptOrOrphanFiles[i]))
					target.PendingCleanFilePaths.Add(m_CorruptOrOrphanFiles[i]);
			}

			target.CleanedFileCount = 0;
			target.TotalCleanFileCount = target.PendingCleanFilePaths.Count;
			target.CleanProcess = target.TotalCleanFileCount == 0 ? 1.0f : 0.0f;
			target.CommitAfterClean = false;
			target.NextStateAfterClean = AutoUpdateState.auUpdateFileProcess;

			if (target.PendingCleanFilePaths.Count > 0)
				target.ChangeState(AutoUpdateState.auCleanObsolete);
			else
				target.ChangeState(AutoUpdateState.auUpdateFileProcess);
		}

		private static string ComputeFileMd5(string filePath)
		{
			using (var md5 = MD5.Create())
			using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
			{
				byte[] hash = md5.ComputeHash(stream);
				return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
			}
		}
	}

	// 带进度条的分帧过期/损坏缓存淘汰状态（实时推进 CleanProcess 0..1、CleanedFileCount / TotalCleanFileCount）
	public class AutoUpdateCleanState : AutoUpdateBaseState
	{
		private int m_Cursor;

		public override void Enter(AutoUpdateMgr target)
		{
			m_Cursor = 0;
			target.CleanedFileCount = 0;
			target.TotalCleanFileCount = target.PendingCleanFilePaths.Count;
			if (target.TotalCleanFileCount <= 0)
			{
				target.CleanProcess = 1.0f;
				CompleteClean(target);
			}
			else
			{
				target.CleanProcess = 0.0f;
			}
		}

		public override void Process(AutoUpdateMgr target)
		{
			int total = target.PendingCleanFilePaths.Count;
			if (m_Cursor >= total)
			{
				CompleteClean(target);
				return;
			}

			int batch = Math.Max(1, target.CleanFilesPerFrame);
			int end = Math.Min(total, m_Cursor + batch);
			while (m_Cursor < end)
			{
				string path = target.PendingCleanFilePaths[m_Cursor++];
				try
				{
					if (!string.IsNullOrEmpty(path) && File.Exists(path))
						File.Delete(path);
				}
				catch (Exception ex)
				{
					UnityEngine.Debug.LogWarningFormat("[AutoUpdateCleanState] delete {0} failed: {1}", path, ex.Message);
				}
			}

			target.CleanedFileCount = m_Cursor;
			target.CleanProcess = total > 0 ? (float)m_Cursor / (float)total : 1.0f;

			if (m_Cursor >= total)
				CompleteClean(target);
		}

		private void CompleteClean(AutoUpdateMgr target)
		{
			target.CleanProcess = 1.0f;
			AutoUpdateState next = target.NextStateAfterClean;
			if (target.CommitAfterClean)
				target.CommitClientManifestAndVersion();
			else
				target.PendingCleanFilePaths.Clear();
			target.ChangeState(next);
		}
	}
}
