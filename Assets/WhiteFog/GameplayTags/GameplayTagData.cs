using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Taco.Gameplay
{
    [Serializable]
    public sealed class GameplayTagInfo
    {
        public string Name, Guid, Description;
        // Existing MCC data and native filters refer to these literal keys.
        public string MccKey;
        public string StorageKey => string.IsNullOrEmpty(MccKey) ? Guid : MccKey;
    }

    public sealed class GameplayTagData : ScriptableObject
    {
        public const string ResourceKey = "GameplayTagData";
        [SerializeField] private List<GameplayTagInfo> m_GameplayTagInfos = new List<GameplayTagInfo>();
        public IReadOnlyList<GameplayTagInfo> Definitions => m_GameplayTagInfos;
        private Dictionary<string, GameplayTagInfo> byId;
        private Dictionary<string, GameplayTagInfo> byStorage;
        private static GameplayTagData shared;
        public static GameplayTagData Shared => shared ? shared : shared = Resources.Load<GameplayTagData>(ResourceKey);

        private void OnValidate() => byId = null;
        private void Index()
        {
            if (byId != null) return;
            byId = m_GameplayTagInfos.ToDictionary(tag => tag.Guid, StringComparer.Ordinal);
            byStorage = m_GameplayTagInfos.ToDictionary(tag => tag.StorageKey, StringComparer.Ordinal);
        }

        public GameplayTagInfo Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            Index();
            return byId.TryGetValue(id, out var tag) ? tag : null;
        }

        public GameplayTagInfo FromStorage(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            Index();
            return byStorage.TryGetValue(key, out var tag) ? tag : null;
        }

        public static bool IsAtOrBelow(string path, string parent) =>
            path == parent || path.StartsWith(parent + ".", StringComparison.Ordinal);

#if UNITY_EDITOR
        public static bool ValidPath(string path) => !string.IsNullOrWhiteSpace(path) &&
            path.Split('.').All(part => part.Length > 0 && part.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-'));

        public GameplayTagInfo AddPath(string path, string mccKey = null)
        {
            if (!ValidPath(path)) throw new ArgumentException("路径每段请使用文字、数字、下划线或连字符，用点分隔层级。");
            if (!string.IsNullOrEmpty(mccKey) && (FromStorage(mccKey) != null || m_GameplayTagInfos.Exists(t => t.Name == path)))
                throw new ArgumentException("该 MCC 键或标签路径已登记。");
            string prefix = "";
            GameplayTagInfo tag = null;
            foreach (string segment in path.Split('.'))
            {
                prefix = prefix.Length == 0 ? segment : prefix + "." + segment;
                tag = m_GameplayTagInfos.Find(t => t.Name == prefix);
                if (tag != null) continue;
                tag = new GameplayTagInfo { Name = prefix, Guid = System.Guid.NewGuid().ToString(), Description = "", MccKey = prefix == path ? mccKey : null };
                m_GameplayTagInfos.Add(tag);
            }
            byId = null;
            return tag;
        }

        public void Edit(string id, string path, string description)
        {
            var tag = Find(id) ?? throw new ArgumentException("所选标签已不存在。");
            string old = tag.Name;
            if (!ValidPath(path) || (old != path && IsAtOrBelow(path, old)))
                throw new ArgumentException("路径无效，或试图将标签移到自己的子级。");
            if (old != path && m_GameplayTagInfos.Exists(t => t.Name == path))
                throw new ArgumentException("这个路径已有标签。");
            if (old != path)
            {
                int dot = path.LastIndexOf('.');
                if (dot >= 0) AddPath(path.Substring(0, dot));
                foreach (var item in m_GameplayTagInfos.Where(t => IsAtOrBelow(t.Name, old)))
                    item.Name = path + item.Name.Substring(old.Length);
            }
            tag.Description = description;
            byId = null;
        }

        public void RemoveTree(string path)
        {
            m_GameplayTagInfos.RemoveAll(t => IsAtOrBelow(t.Name, path));
            byId = null;
        }
#endif
    }
}
