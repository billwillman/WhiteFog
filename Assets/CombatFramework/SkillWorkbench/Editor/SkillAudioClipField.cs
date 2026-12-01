using System;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillAudioClipField
    {
        private const string Help = "选择或拖入 AudioClip。节点保存音频路径。Resources 中的音频可直接播放；使用资源包里的音频时，请在播放前载入该包。";

        internal static string Draw(string savedPath)
        {
            AudioClip current = Resolve(savedPath);
            var picked = (AudioClip)SkillFieldHelp.ObjectField("音频片段", current, typeof(AudioClip), false, Help);
            if (picked != current)
            {
                if (!picked) return "";
                if (TryGetPath(picked, out string path, out string error)) return path;
                EditorWindow.focusedWindow?.ShowNotification(new GUIContent(error));
            }
            if (!current && !string.IsNullOrEmpty(savedPath))
            {
                EditorGUILayout.HelpBox("找不到音频：" + savedPath, MessageType.Warning);
                if (GUILayout.Button("清除失效路径")) return "";
            }
            return savedPath;
        }

        internal static AudioClip Resolve(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        internal static bool TryGetPath(AudioClip clip, out string path, out string error)
        {
            path = AssetDatabase.GetAssetPath(clip);
            if (!AssetDatabase.IsMainAsset(clip) || path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "请选择可在运行时加载的独立音频资产。";
                return false;
            }
            error = null;
            return true;
        }
    }
}
