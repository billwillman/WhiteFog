using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Read/replace only the root "dependencies" object; preserve scopedRegistries
    // and every other manifest field verbatim. Not a navigation-data serializer.
    public sealed class ABPackageManifest
    {
        [Serializable] sealed class StringValue { public string value = ""; }
        readonly string text;
        int start = -1, end;
        public readonly SortedDictionary<string, string> dependencies = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public ABPackageManifest(string text)
        {
            this.text = text;
            int depth = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '{') { depth++; continue; }
                if (text[i] == '}') { depth--; continue; }
                if (text[i] != '"') continue;
                string key = ReadString(text, ref i);
                if (depth != 1 || key != "dependencies") continue;
                int cursor = i + 1; White(text, ref cursor);
                if (cursor >= text.Length || text[cursor] != ':') continue;
                cursor++; White(text, ref cursor);
                if (text[cursor] != '{') throw new FormatException("Package dependencies 必须是对象。");
                start = cursor++;
                while (true)
                {
                    White(text, ref cursor);
                    if (text[cursor] == '}') { end = cursor + 1; return; }
                    string name = ReadString(text, ref cursor); cursor++; White(text, ref cursor);
                    if (text[cursor++] != ':') throw new FormatException("Package dependency 缺少冒号。");
                    White(text, ref cursor); string value = ReadString(text, ref cursor); cursor++;
                    dependencies.Add(name, value); White(text, ref cursor);
                    if (text[cursor] == ',') { cursor++; continue; }
                    if (text[cursor] != '}') throw new FormatException("Package dependency 缺少逗号。");
                }
            }
        }
        static void White(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static string ReadString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("Package dependency 必须使用字符串。");
            int begin = i++;
            while (i < s.Length)
            {
                if (s[i] == '\\') { i += 2; continue; }
                if (s[i] == '"') return JsonUtility.FromJson<StringValue>("{\"value\":" + s.Substring(begin, i - begin + 1) + "}").value;
                i++;
            }
            throw new FormatException("未闭合的 Package 字符串。");
        }
        static string Quote(string value)
        {
            string wrapper = JsonUtility.ToJson(new StringValue { value = value });
            return wrapper.Substring(wrapper.IndexOf(':') + 1).TrimEnd('}');
        }
        public string Render()
        {
            if (start < 0) throw new FormatException("发布工程 manifest 缺少 dependencies。");
            var json = new StringBuilder("{\n"); bool first = true;
            foreach (var dep in dependencies)
            { if (!first) json.Append(",\n"); first = false; json.Append("    ").Append(Quote(dep.Key)).Append(": ").Append(Quote(dep.Value)); }
            json.Append("\n  }");
            return text.Substring(0, start) + json + text.Substring(end);
        }
    }
}
