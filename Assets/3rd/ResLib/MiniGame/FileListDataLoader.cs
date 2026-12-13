using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class FileListDataLoader: IWebAssetBundleMapper
{
    public const string RawEntryPrefix = "raw:";
    private static readonly char[] InvalidContentNameChars = { '/', '\\', ':', '?', '#', '%', '\0' };

    internal static bool IsRawContentFileName(string name)
    {
        // A manifest or persisted cache index supplies a single filename under raw_audio.
        return !string.IsNullOrEmpty(name) && name != "." && name != ".." && name.IndexOfAny(InvalidContentNameChars) < 0;
    }

    public struct FileEntry
    {
        public const string RawEntryPrefix = FileListDataLoader.RawEntryPrefix;
        public bool IsRawFile => runtimeName != null && runtimeName.StartsWith(RawEntryPrefix, StringComparison.OrdinalIgnoreCase);
        public string runtimeName;
        public string contentMd5;
        public long fileSize;
        public bool isFirstDown;
        public byte deliveryTier;
        public string downloadGroups;
    }

    public FileListDataLoader(string fileListStr) {
        string[] lines = string.IsNullOrEmpty(fileListStr) ? new string[0] : fileListStr.Split('\n');
        LoadLines(lines);
    }

    public static string NormalizeRawLogicalKey(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return string.Empty;

        string path = fileName.Trim().Replace('\\', '/');
        while (path.Contains("//"))
            path = path.Replace("//", "/");
        path = TrimRawPathStart(path);
        if (path.StartsWith(RawEntryPrefix, StringComparison.OrdinalIgnoreCase))
            path = TrimRawPathStart(path.Substring(RawEntryPrefix.Length));
        if (path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            path = TrimRawPathStart(path.Substring("assets/".Length));
        return path.Length == 0 ? string.Empty : RawEntryPrefix + path.ToLowerInvariant();
    }

    private static string TrimRawPathStart(string path)
    {
        path = path.Trim().TrimStart('/');
        while (path.StartsWith("./", StringComparison.Ordinal))
            path = path.Substring(2).TrimStart('/');
        return path;
    }

    public bool TryGetRawEntry(string logicalFileName, out FileEntry entry)
    {
        string key = NormalizeRawLogicalKey(logicalFileName);
        if (key.Length != 0)
        {
            if (m_EntryMap.TryGetValue(key, out entry))
                return true;
            if (!key.StartsWith("raw:resources/", StringComparison.Ordinal) &&
                m_EntryMap.TryGetValue("raw:resources/" + key.Substring(RawEntryPrefix.Length), out entry))
                return true;
        }
        entry = default(FileEntry);
        return false;
    }

    protected void LoadLines(string[] lines) {
        m_FileListMap.Clear();
        m_EntryMap.Clear();
        foreach (var rawLine in lines) {
            if (string.IsNullOrEmpty(rawLine))
                continue;
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
                continue;
            var data = line.Split('=');
            if (data.Length < 2)
                continue;
            var key = data[0].Trim();
            var values = data[1].Trim().Split(';');
            var value = values[0].Trim();
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
                continue;

            if (key.StartsWith(RawEntryPrefix, StringComparison.OrdinalIgnoreCase)) {
                key = NormalizeRawLogicalKey(key);
                if (key.Length == 0 || !IsRawContentFileName(value))
                    continue;
            }
            FileEntry entry = new FileEntry();
            entry.runtimeName = key;
            entry.contentMd5 = value;
            if (values.Length > 1)
                long.TryParse(values[1].Trim(), out entry.fileSize);
            if (values.Length > 2)
                bool.TryParse(values[2].Trim(), out entry.isFirstDown);
            if (values.Length > 3 && !string.IsNullOrEmpty(values[3]))
                ResListFile.ParseTierColumn(values[3], entry.isFirstDown, out entry.deliveryTier, out entry.downloadGroups);
            else
            {
                entry.deliveryTier = entry.isFirstDown ? ResListFile.TierFirstPackage : ResListFile.TierSecondary;
                entry.downloadGroups = "base";
            }

            m_FileListMap[key] = value;
            m_EntryMap[key] = entry;
        }
    }

    public string GetCDNFileName(string oriFileName) {
        if (string.IsNullOrEmpty(oriFileName))
            return string.Empty;
        string ret;
        if (m_FileListMap.TryGetValue(oriFileName, out ret))
            return ret;
        return string.Empty;
    }

    public bool TryGetEntry(string oriFileName, out FileEntry entry) {
        if (string.IsNullOrEmpty(oriFileName)) {
            entry = default(FileEntry);
            return false;
        }
        return m_EntryMap.TryGetValue(oriFileName, out entry);
    }

    public int Count {
        get { return m_EntryMap.Count; }
    }

    // 按阶段与已激活章节筛选需要预热下载的条目（例如：首包 min=1,max=1；二次下载 min=2,max=2 + activatedGroups）
    public List<FileEntry> GetEntriesForStage(byte minTier, byte maxTier, HashSet<string> activatedGroups = null) {
        var result = new List<FileEntry>();
        var iter = m_EntryMap.GetEnumerator();
        while (iter.MoveNext()) {
            FileEntry entry = iter.Current.Value;
            if (entry.deliveryTier < minTier || entry.deliveryTier > maxTier)
                continue;
            if (entry.deliveryTier == ResListFile.TierSecondary) {
                ResListFile.ResInfo temp = new ResListFile.ResInfo {
                    fileContentMd5 = entry.contentMd5,
                    fileSize = entry.fileSize,
                    isFirstDown = entry.isFirstDown,
                    deliveryTier = entry.deliveryTier,
                    downloadGroups = entry.downloadGroups
                };
                if (!ResListFile.ShouldDownloadForScope(temp, maxTier, activatedGroups))
                    continue;
            }
            result.Add(entry);
        }
        iter.Dispose();
        return result;
    }

    // 获取某个特定章节分组下的所有二次下载条目
    public List<FileEntry> GetEntriesForChapterGroup(string groupName) {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(groupName))
            set.Add(groupName.Trim().ToLowerInvariant());
        var result = new List<FileEntry>();
        var iter = m_EntryMap.GetEnumerator();
        while (iter.MoveNext()) {
            FileEntry entry = iter.Current.Value;
            if (entry.deliveryTier != ResListFile.TierSecondary)
                continue;
            string[] parts = (entry.downloadGroups ?? "base").Split('|');
            for (int i = 0; i < parts.Length; ++i) {
                if (set.Contains(parts[i].Trim().ToLowerInvariant())) {
                    result.Add(entry);
                    break;
                }
            }
        }
        iter.Dispose();
        return result;
    }

    // 获取当前权威总表（含首包+二次下载+边玩边下全部三层）中所有仍然有效的 ContentMD5 集合，用于淘汰过期微信本地缓存
    public HashSet<string> GetAllValidContentMd5Set() {
        var valid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var iter = m_EntryMap.GetEnumerator();
        while (iter.MoveNext()) {
            if (!string.IsNullOrEmpty(iter.Current.Value.contentMd5))
                valid.Add(iter.Current.Value.contentMd5);
        }
        iter.Dispose();
        return valid;
    }

    private Dictionary<string, string> m_FileListMap = new Dictionary<string, string>();
    private Dictionary<string, FileEntry> m_EntryMap = new Dictionary<string, FileEntry>();
}
