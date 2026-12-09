using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public class ResListFile
{
	public const byte TierFirstPackage = 1;
	public const byte TierSecondary = 2;
	public const byte TierOnDemand = 3;

	public struct ResDiffInfo
	{
		public string fileName;
		public string fileContentMd5;
		public long fileSize;
	}

	public struct ResInfo
	{
		public string fileContentMd5;
        // 文件大小
        public long fileSize;
        public bool isFirstDown;
		// 1=首包, 2=二次下载, 3=边玩边下载（0 表示未带第 4 列的旧清单）
		public byte deliveryTier;
		// 二次下载分组，如 "base" 或 "chapter2|chapter3"
		public string downloadGroups;
	}

	public void Load(ResListFile other)
	{
		Clear();
		var iter = other.GetIter();
		while (iter.MoveNext())
		{
			m_FileMd5Map.Add(iter.Current.Key, iter.Current.Value);
			m_ContentMd5ToNameMd5Map[iter.Current.Value.fileContentMd5] = iter.Current.Key;
		}
		iter.Dispose();
	}

	public bool TryGetInfo(string key, out ResInfo info)
	{
		if (string.IsNullOrEmpty(key))
		{
			info = default(ResInfo);
			return false;
		}
		return m_FileMd5Map.TryGetValue(key, out info);
	}

	public int Count
	{
		get { return m_FileMd5Map.Count; }
	}

	public List<string> FindAllFileNamesByContentMd5(string contentMd5)
	{
		var list = new List<string>();
		if (string.IsNullOrEmpty(contentMd5))
			return list;
		var iter = m_FileMd5Map.GetEnumerator();
		while (iter.MoveNext())
		{
			if (string.Compare(iter.Current.Value.fileContentMd5, contentMd5, StringComparison.CurrentCultureIgnoreCase) == 0)
				list.Add(iter.Current.Key);
		}
		iter.Dispose();
		return list;
	}

	public string FindFileNameMd5(string contentMd5)
	{
		string ret;
		if (!m_ContentMd5ToNameMd5Map.TryGetValue(contentMd5, out ret))
			ret = string.Empty;
		return ret;
	}

	public void RemoveKey(string key)
	{
		if (string.IsNullOrEmpty(key))
			return;
		ResInfo info;
		if (m_FileMd5Map.TryGetValue(key, out info))
		{
			m_FileMd5Map.Remove(key);
			if (!string.IsNullOrEmpty(info.fileContentMd5))
				m_ContentMd5ToNameMd5Map.Remove(info.fileContentMd5);
		}
	}

	public bool LoadFromFile(string fileName)
	{
		Clear();
		if (string.IsNullOrEmpty(fileName))
			return false;
		if (!File.Exists(fileName))
			return false;
		FileStream stream = new FileStream(fileName, FileMode.Open, FileAccess.Read);
		try
		{
			if (stream.Length > 0)
			{
				byte[] bytes = new byte[stream.Length];
				stream.Read(bytes, 0, bytes.Length);
				string str = System.Text.Encoding.ASCII.GetString(bytes);
				Load(str);
			}
		} finally
		{
			stream.Close();
			stream.Dispose();
			stream = null;
		}
		return true;
	}

	public void Load(string src)
	{
		Clear();
		if (string.IsNullOrEmpty(src))
			return;
		char[] splits = new char[1];
		splits[0] = '\n';
		string[] srcList = src.Split(splits, StringSplitOptions.RemoveEmptyEntries);
		if (srcList == null || srcList.Length <= 0)
			return;
		for (int i = 0; i < srcList.Length; ++i)
		{
			string item = srcList[i].Trim();
			if (string.IsNullOrEmpty(item))
				continue;
			splits[0] = '=';
			string[] keyValue = item.Split(splits, StringSplitOptions.RemoveEmptyEntries);
			if (keyValue == null || keyValue.Length < 2)
				continue;
			string key = keyValue[0].Trim();
			string value = keyValue[1].Trim();
			if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
				continue;
			if (m_FileMd5Map.ContainsKey(key))
			{
				Debug.LogErrorFormat("【ResListFile Load】File {0} is exists!", key);
				continue;
			}

            string[] values = value.Split(';');
            
			ResInfo info = new ResInfo();
			if (values == null || values.Length <= 1)
			{
				info.fileContentMd5 = value;
				info.isFirstDown = false;
				info.fileSize = 0;
			}
			else
			{
                info.fileContentMd5 = values[0];
				if (!long.TryParse(values[1], out info.fileSize))
					info.fileSize = 0;
				
				if (values.Length > 2)
				{
					string s = values[2];
					if (!bool.TryParse(s, out info.isFirstDown))
						info.isFirstDown = false;
				} else
					info.isFirstDown = false;

				if (values.Length > 3 && !string.IsNullOrEmpty(values[3]))
				{
					ParseTierColumn(values[3], info.isFirstDown, out info.deliveryTier, out info.downloadGroups);
				}
				else
				{
					info.deliveryTier = 0;
					info.downloadGroups = string.Empty;
				}
            }


			m_FileMd5Map.Add(key, info);
			m_ContentMd5ToNameMd5Map[info.fileContentMd5] = key;
		}
	}

	public static void ParseTierColumn(string raw, bool isFirstDownFallback, out byte tier, out string groups)
	{
		tier = isFirstDownFallback ? TierFirstPackage : TierSecondary;
		groups = "base";
		if (string.IsNullOrEmpty(raw))
			return;
		string trimmed = raw.Trim();
		int colon = trimmed.IndexOf(':');
		string tierPart = colon >= 0 ? trimmed.Substring(0, colon).Trim() : trimmed;
		string groupPart = colon >= 0 ? trimmed.Substring(colon + 1).Trim() : string.Empty;
		byte parsed;
		if (byte.TryParse(tierPart, out parsed) && parsed >= TierFirstPackage && parsed <= TierOnDemand)
			tier = parsed;
		if (tier == TierFirstPackage)
			groups = "base";
		else if (tier == TierOnDemand)
			groups = string.IsNullOrEmpty(groupPart) ? "ondemand" : groupPart.ToLowerInvariant();
		else
			groups = string.IsNullOrEmpty(groupPart) ? "base" : groupPart.ToLowerInvariant();
	}

	public static bool ShouldDownloadForScope(ResInfo info, byte maxTier, HashSet<string> activatedGroups)
	{
		byte effectiveTier = info.deliveryTier == 0
			? (info.isFirstDown ? TierFirstPackage : TierSecondary)
			: info.deliveryTier;
		if (effectiveTier > maxTier)
			return false;
		if (effectiveTier == TierSecondary)
		{
			string grpStr = string.IsNullOrEmpty(info.downloadGroups) ? "base" : info.downloadGroups;
			if (string.Equals(grpStr, "base", StringComparison.OrdinalIgnoreCase))
				return true;
			if (activatedGroups == null || activatedGroups.Count == 0)
				return false;
			string[] parts = grpStr.Split('|');
			for (int i = 0; i < parts.Length; ++i)
			{
				string g = parts[i].Trim();
				if (string.Equals(g, "base", StringComparison.OrdinalIgnoreCase) || activatedGroups.Contains(g.ToLowerInvariant()))
					return true;
			}
			return false;
		}
		return true;
	}

	public bool AddFile(string key, string contentMd5, bool isFirstDown, long fileSize, byte deliveryTier = 0, string downloadGroups = "")
	{
		if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(contentMd5))
			return false;
		key = key.Trim();
		contentMd5 = contentMd5.Trim();
		if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(contentMd5))
			return false;
		if (m_FileMd5Map.ContainsKey(key))
		{
			ResInfo info = m_FileMd5Map[key];
			m_ContentMd5ToNameMd5Map.Remove(info.fileContentMd5);
			info.fileContentMd5 = contentMd5;
			info.isFirstDown = isFirstDown;
			info.fileSize = fileSize;
			info.deliveryTier = deliveryTier;
			info.downloadGroups = downloadGroups ?? string.Empty;
			m_FileMd5Map[key] = info;
			m_ContentMd5ToNameMd5Map[info.fileContentMd5] = key;

		} else
		{
			ResInfo info = new ResInfo();
			info.fileContentMd5 = contentMd5;
			info.isFirstDown = isFirstDown;
			info.fileSize = fileSize;
			info.deliveryTier = deliveryTier;
			info.downloadGroups = downloadGroups ?? string.Empty;
			m_FileMd5Map.Add(key, info);
			m_ContentMd5ToNameMd5Map[info.fileContentMd5] = key;
		}
		return true;
	}

	public static bool SaveToUpdateTxt(ResDiffInfo[] infos, string fileName)
	{
		if (string.IsNullOrEmpty(fileName) || infos == null || infos.Length <= 0)
			return false;

		FileStream stream = new FileStream(fileName, FileMode.Create, FileAccess.Write);
		try
		{
			int writeBytes = 0;
			for (int i = 0; i < infos.Length; ++i)
			{
				string s = StringHelper.Format("{0}=0;false\r\n", infos[i].fileContentMd5);
				byte[] bytes = System.Text.Encoding.ASCII.GetBytes(s);
				if (bytes != null)
				{
					stream.Write(bytes, 0, bytes.Length);
					writeBytes += bytes.Length;
					if (writeBytes > 2048)
					{
						writeBytes = 0;
						stream.Flush();
					}
				}
			}
		} finally
		{
			stream.Close();
			stream.Dispose();
			stream = null;
		}

		return true;
	}

	public bool SaveToUpdateTxt(string fileName)
	{
		if (string.IsNullOrEmpty(fileName))
			return false;
		FileStream stream = new FileStream(fileName, FileMode.Create, FileAccess.Write);
		try
		{
			Dictionary<string, ResInfo>.Enumerator iter = m_FileMd5Map.GetEnumerator();

			int writeBytes = 0;
			while (iter.MoveNext())
			{
				string s = StringHelper.Format("{0}=0;false\r\n", iter.Current.Value.fileContentMd5);
				byte[] dst = System.Text.Encoding.ASCII.GetBytes(s);
				stream.Write(dst, 0, dst.Length);
				writeBytes += dst.Length;
				if (writeBytes > 2048)
				{
					writeBytes = 0;
					stream.Flush();
				}
			}

			iter.Dispose();
		} finally
		{
			stream.Close();
			stream.Dispose();
			stream = null;
		}

		return true;
	}

	public bool SaveToFile(string fileName)
	{
		if (string.IsNullOrEmpty(fileName))
			return false;
		FileStream stream = new FileStream(fileName, FileMode.Create, FileAccess.Write);
		try
		{
			Dictionary<string, ResInfo>.Enumerator iter = m_FileMd5Map.GetEnumerator();

			int writeBytes = 0;
			while (iter.MoveNext())
			{
				ResInfo val = iter.Current.Value;
				string keyValue;
				if (val.deliveryTier > 0)
				{
					string grp = string.IsNullOrEmpty(val.downloadGroups)
						? (val.deliveryTier == TierOnDemand ? "ondemand" : "base")
						: val.downloadGroups;
					keyValue = StringHelper.Format("{0}={1};{2};{3};{4}:{5}\r\n", iter.Current.Key,
						val.fileContentMd5,
						val.fileSize.ToString(),
						val.isFirstDown.ToString(),
						val.deliveryTier.ToString(),
						grp);
				}
				else
				{
					keyValue = StringHelper.Format("{0}={1};{2};{3}\r\n", iter.Current.Key, 
						val.fileContentMd5,
						val.fileSize.ToString(),
						val.isFirstDown.ToString());
				}
				byte[] dst = System.Text.Encoding.ASCII.GetBytes(keyValue);
				stream.Write(dst, 0, dst.Length);
				writeBytes += dst.Length;
				if (writeBytes > 2048)
				{
					writeBytes = 0;
					stream.Flush();
				}
			}

			iter.Dispose();
		}
		finally
		{
			stream.Close();
			stream.Dispose();
		}

		return true;
	}

	public void Clear()
	{
		m_FileMd5Map.Clear();
		m_ContentMd5ToNameMd5Map.Clear();
	}

	public Dictionary<string, ResInfo>.Enumerator GetIter()
	{
		return m_FileMd5Map.GetEnumerator();
	}

	public string GetFileContentMd5(string key)
	{
		string ret;
		ResInfo info;
		if (!m_FileMd5Map.TryGetValue(key, out info))
			ret = string.Empty;
		else
			ret = info.fileContentMd5;
		return ret;
	}

	public void WritePathChangeDstDiffFiles(ResDiffInfo[] diffList)
	{
		if (diffList == null || diffList.Length <= 0)
			return;
		string writePath = Utils.FilePathMgr.Instance.WritePath;
		if (string.IsNullOrEmpty(writePath))
			return;

		for (int i = 0; i < diffList.Length; ++i)
		{
			string fileName = StringHelper.Format("{0}/{1}", writePath, diffList[i].fileContentMd5);
			string srcFileName = StringHelper.Format("{0}/{1}", writePath, diffList[i].fileName);
			if (File.Exists(fileName))
			{
				// change fileName
				File.Move(fileName, srcFileName);
			}
		}
	}

	public void WritePathRemoveSrcDiffFiles(ResDiffInfo[] diffList)
	{
		if (diffList == null || diffList.Length <= 0)
			return;
		string writePath = Utils.FilePathMgr.Instance.WritePath;
		if (string.IsNullOrEmpty(writePath))
			return;

		for (int i = 0; i < diffList.Length; ++i)
		{
			string fileName = StringHelper.Format("{0}/{1}", writePath, diffList[i].fileName);
			if (File.Exists(fileName))
				File.Delete(fileName);
		}
	}

	public void DeleteAllFiles()
	{
		string writePath = Utils.FilePathMgr.Instance.WritePath;
		if (string.IsNullOrEmpty(writePath))
			return;
		
		var iter = m_ContentMd5ToNameMd5Map.GetEnumerator();
		while (iter.MoveNext())
		{
			string fileName = StringHelper.Format("{0}/{1}", writePath, iter.Current.Key);
			if (File.Exists(fileName))
				File.Delete(fileName);
			fileName = StringHelper.Format("{0}/{1}", writePath, iter.Current.Value);
			if (File.Exists(fileName))
				File.Delete(fileName);
		}
		iter.Dispose();
		Clear();
	}

	public ResDiffInfo[] AllToDiffInfos()
	{
		List<ResDiffInfo> list = new List<ResDiffInfo>();
		var iter = m_FileMd5Map.GetEnumerator();
		while (iter.MoveNext())
		{
			ResDiffInfo info = new ResDiffInfo();
			info.fileContentMd5 = iter.Current.Value.fileContentMd5;
			info.fileName = iter.Current.Key;
			info.fileSize = iter.Current.Value.fileSize;
			list.Add(info);
		}
		iter.Dispose();
		return list.ToArray();
	}

	public bool FileToDiffInfo(string fileName, out ResDiffInfo[] diff)
	{
		diff = null;
		if (string.IsNullOrEmpty(fileName))
		{
			return false;
		}

		ResInfo info;
		if (!m_FileMd5Map.TryGetValue(fileName, out info))
		{
			return false;
		}

		diff = new ResDiffInfo[1];
		diff[0] = new ResDiffInfo();
		diff[0].fileContentMd5 = info.fileContentMd5;
		diff[0].fileName = fileName;
		diff[0].fileSize = info.fileSize;

		return true;
	}

    public Dictionary<string, string>.Enumerator GetFileContentMd5Iter() {
        return m_ContentMd5ToNameMd5Map.GetEnumerator();
    }

    public Dictionary<string, ResInfo>.Enumerator GetFileNameMd5Iter() {
        return m_FileMd5Map.GetEnumerator();
    }

    public ResDiffInfo[] GetDiffInfos(ResListFile otherFile)
	{
		ResDiffInfo[] ret = null;

		if (otherFile != null)
		{
			/*
			string writePath = Utils.FilePathMgr.Instance.WritePath;
			if (string.IsNullOrEmpty(writePath))
				return ret;
			*/

			Dictionary<string, ResInfo>.Enumerator otherIter = otherFile.GetIter();
			List<ResDiffInfo> diffList = new List<ResDiffInfo>();
			while (otherIter.MoveNext())
			{
				bool isDiff = false;
				string srcMd5 = GetFileContentMd5(otherIter.Current.Key);
				if (!string.IsNullOrEmpty(srcMd5))
				{
					if (string.Compare(srcMd5, otherIter.Current.Value.fileContentMd5, StringComparison.CurrentCultureIgnoreCase) != 0)
					{
						isDiff = true;
					}
                    /*
					else
					{
						string fileName = StringHelper.Format("{0}/{1}", writePath, otherIter.Current.Key);
						if (!File.Exists(fileName))
						{
							isDiff = true;
						}
					}*/
                } else
					isDiff = true;

				if (isDiff)
				{
					ResDiffInfo diffInfo = new ResDiffInfo();
					diffInfo.fileName = otherIter.Current.Key;
					diffInfo.fileContentMd5 = otherIter.Current.Value.fileContentMd5;
					diffInfo.fileSize = otherIter.Current.Value.fileSize;
					diffList.Add(diffInfo);
				}
			}
			otherIter.Dispose();
			ret = diffList.ToArray();
		}

		return ret;
	}

	public ResDiffInfo[] GetScopedDiffInfos(ResListFile serverFile, byte maxTier, HashSet<string> activatedGroups)
	{
		if (serverFile == null)
			return new ResDiffInfo[0];

		var diffList = new List<ResDiffInfo>();
		var otherIter = serverFile.GetIter();
		while (otherIter.MoveNext())
		{
			ResInfo dstInfo = otherIter.Current.Value;
			if (!ShouldDownloadForScope(dstInfo, maxTier, activatedGroups))
				continue;

			string srcMd5 = GetFileContentMd5(otherIter.Current.Key);
			if (string.IsNullOrEmpty(srcMd5) ||
				string.Compare(srcMd5, dstInfo.fileContentMd5, StringComparison.CurrentCultureIgnoreCase) != 0)
			{
				ResDiffInfo diffInfo = new ResDiffInfo();
				diffInfo.fileName = otherIter.Current.Key;
				diffInfo.fileContentMd5 = dstInfo.fileContentMd5;
				diffInfo.fileSize = dstInfo.fileSize;
				diffList.Add(diffInfo);
			}
		}
		otherIter.Dispose();
		return diffList.ToArray();
	}

	// 返回本地已失效、需要在淘汰阶段清理的 Key：
	// 1. 远端权威总表中已删除的 Key；
	// 2. 本地记录为旧版 V1、远端已变为 V2，但因挪到了边玩边下(Tier 3)或未激活章节组而本次不预下载的过期脏文件（若 V1==V1 未改内容则保留复用！）。
	public List<string> GetObsoleteLocalKeys(ResListFile serverFile, byte maxTier, HashSet<string> activatedGroups)
	{
		var obsolete = new List<string>();
		if (serverFile == null)
			return obsolete;

		var localIter = m_FileMd5Map.GetEnumerator();
		while (localIter.MoveNext())
		{
			string key = localIter.Current.Key;
			ResInfo localInfo = localIter.Current.Value;
			ResInfo serverInfo;
			if (!serverFile.TryGetInfo(key, out serverInfo))
			{
				obsolete.Add(key);
				continue;
			}
			if (string.Compare(localInfo.fileContentMd5, serverInfo.fileContentMd5, StringComparison.CurrentCultureIgnoreCase) != 0)
			{
				if (!ShouldDownloadForScope(serverInfo, maxTier, activatedGroups))
					obsolete.Add(key);
			}
		}
		localIter.Dispose();
		return obsolete;
	}

	private Dictionary<string, ResInfo> m_FileMd5Map = new Dictionary<string, ResInfo>();
	private Dictionary<string, string> m_ContentMd5ToNameMd5Map = new Dictionary<string, string>();
}

