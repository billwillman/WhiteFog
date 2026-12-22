using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // Keep serialized definitions available when Cinemachine is temporarily removed.
    public sealed class SkillCameraPriorityCatalog : ScriptableObject
    {
        public enum SameKeyPolicy { Ignore, Replace }

        [Serializable]
        public struct Entry
        {
            public string id;
            public string key;
            public string displayName;
            public int priority;
            public SameKeyPolicy sameKey;

            public bool CanReplace(Entry current) => id == current.id
                ? sameKey == SameKeyPolicy.Replace
                : priority > current.priority;
        }

        [SerializeField, HideInInspector] private List<Entry> entries = new List<Entry>();
        public IReadOnlyList<Entry> Entries => entries;

        public bool TryGetById(string id, out Entry entry)
        {
            if (!string.IsNullOrEmpty(id))
                foreach (var item in entries)
                    if (item.id == id) { entry = item; return true; }
            entry = default;
            return false;
        }

        public bool TryGetByKey(string key, out Entry entry)
        {
            foreach (var item in entries)
                if (string.Equals(item.key, key, StringComparison.OrdinalIgnoreCase)) { entry = item; return true; }
            entry = default;
            return false;
        }

#if UNITY_EDITOR
        internal string ValidationError(Entry value)
        {
            if (string.IsNullOrWhiteSpace(value.key)) return "请填写 KEY。";
            if (string.IsNullOrWhiteSpace(value.displayName)) return "请填写中文名称。";
            foreach (var item in entries)
            {
                if (item.id == value.id) continue;
                if (string.Equals(item.key, value.key.Trim(), StringComparison.OrdinalIgnoreCase))
                    return "KEY 已存在，大小写视为相同。";
                if (item.priority == value.priority) return $"优先级 {item.priority} 已由 {item.key} 使用。";
            }
            return null;
        }

        internal void SaveEntry(Entry value)
        {
            if (ValidationError(value) is string error) throw new ArgumentException(error);
            value.key = value.key.Trim();
            value.displayName = value.displayName.Trim();
            if (string.IsNullOrEmpty(value.id))
            {
                value.id = Guid.NewGuid().ToString("N");
                entries.Add(value);
                return;
            }
            int index = entries.FindIndex(item => item.id == value.id);
            if (index >= 0) entries[index] = value;
        }

        internal void RemoveEntry(string id) => entries.RemoveAll(item => item.id == id);
#endif
    }
}
