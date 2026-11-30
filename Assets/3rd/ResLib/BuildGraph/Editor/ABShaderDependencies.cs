using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Per-preview source graph, not a directory whitelist. Engine includes are
    // supplied by the selected Editor; package paths remain package paths.
    internal sealed class ABShaderDependencies
    {
        internal sealed class Issue { public string source, message; public bool conditional; }
        readonly Func<string, bool> exists, builtin;
        readonly Func<string, string> read;
        readonly HashSet<string> includes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string[]> cache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<Issue> issues = new List<Issue>();
        internal readonly List<string> report = new List<string>();
        internal bool IsInclude(string path) => includes.Contains(path);

        internal ABShaderDependencies(Func<string, bool> exists, Func<string, string> read, Func<string, bool> builtin)
        { this.exists = exists; this.read = read; this.builtin = builtin; }

        internal static ABShaderDependencies Create()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().ToDictionary(p => p.name, p => p.resolvedPath, StringComparer.Ordinal);
            string Physical(string asset)
            {
                if (asset.StartsWith("Assets/", StringComparison.Ordinal)) return Path.Combine(project, asset);
                string[] parts = asset.Split(new[] { '/' }, 3);
                return parts.Length == 3 && parts[0] == "Packages" && packages.TryGetValue(parts[1], out string root) ? Path.Combine(root, parts[2]) : null;
            }
            string engine = Path.Combine(EditorApplication.applicationContentsPath, "CGIncludes");
            return new ABShaderDependencies(p => { string f = Physical(p); return f != null && File.Exists(f); },
                p => { string f = Physical(p); ABProjectPublisher.NoLinks(f); return File.ReadAllText(f); },
                p => !Path.IsPathRooted(p) && !p.Split('/').Any(s => s == "..") && File.Exists(Path.Combine(engine, p)));
        }

        static bool Source(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".shader": case ".compute": case ".hlsl": case ".hlsli":
                case ".cginc": case ".glslinc": case ".cg": case ".glsl": return true;
                default: return false;
            }
        }

        // Normalize virtual asset paths, rejecting absolute paths and escape from
        // Assets / Packages. Never copy a coincidentally same-named file elsewhere.
        static string Normalize(string path)
        {
            if (path.StartsWith("/", StringComparison.Ordinal) || path.Contains(":")) return null;
            var parts = new List<string>();
            foreach (string part in path.Split('/'))
            {
                if (part == "" || part == ".") continue;
                if (part == "..") { if (parts.Count <= 1) return null; parts.RemoveAt(parts.Count - 1); }
                else parts.Add(part);
            }
            return parts.Count > 1 && (parts[0] == "Assets" || parts[0] == "Packages") ? string.Join("/", parts) : null;
        }

        internal IEnumerable<string> Direct(string path)
        {
            if (cache.TryGetValue(path, out var cached)) return cached;
            if ((!Source(path) && !includes.Contains(path)) || !exists(path)) return Array.Empty<string>();
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Line splicing precedes comment removal, matching preprocessor order.
            var sourceLines = new List<int>();
            string[] rows = StripComments(SpliceLines(read(path), sourceLines)).Split('\n');
            var conditions = new List<string>();
            for (int rowIndex = 0; rowIndex < sourceLines.Count; rowIndex++)
            {
                string row = rows[rowIndex];
                int line = sourceLines[rowIndex];
                var branch = Regex.Match(row, @"^\s*#\s*(if|ifdef|ifndef|elif|else|endif)\b(.*)$");
                if (branch.Success)
                {
                    string kind = branch.Groups[1].Value;
                    if (kind == "endif") { if (conditions.Count > 0) conditions.RemoveAt(conditions.Count - 1); }
                    else if (kind == "else" || kind == "elif") { if (conditions.Count > 0) conditions[conditions.Count - 1] += " / #" + kind + branch.Groups[2].Value; }
                    else conditions.Add("#" + kind + branch.Groups[2].Value);
                    continue;
                }
                var directive = Regex.Match(row, @"^\s*#\s*(include|include_with_pragmas)\b(.*)$");
                if (!directive.Success) continue;
                string operand = directive.Groups[2].Value.Trim();
                var literal = Regex.Match(operand, "^(?:\"([^\"]+)\"|<([^>]+)>)\\s*$");
                string location = path + ":" + line;
                if (!literal.Success)
                {
                    Unresolved(path, location, operand, "不能静态解析 Shader include", conditions);
                    continue;
                }
                string name = (literal.Groups[1].Success ? literal.Groups[1].Value : literal.Groups[2].Value).Replace('\\', '/');
                if (name.StartsWith("/", StringComparison.Ordinal) || name.Contains(":"))
                { Unresolved(path, location, name, "Shader include 不支持工程外绝对路径", conditions); continue; }
                bool rooted = name.StartsWith("Assets/", StringComparison.Ordinal) || name.StartsWith("Packages/", StringComparison.Ordinal);
                string relative = rooted ? null : Normalize(path.Substring(0, path.LastIndexOf('/') + 1) + name);
                string project = Normalize(name);
                string resolved = relative != null && exists(relative) ? relative : project != null && exists(project) ? project : null;
                if (resolved != null)
                {
                    includes.Add(resolved); result.Add(resolved);
                    report.Add(location + "\t" + directive.Groups[1].Value + "\t" + name + "\t" + resolved);
                }
                else if (!rooted && builtin(name)) report.Add(location + "\tengine\t" + name + "\tEditor/CGIncludes (not copied)");
                else Unresolved(path, location, name, "Shader include 缺失或不在 Assets / Packages / 当前引擎 include 中", conditions);
            }
            return cache[path] = result.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        static string SpliceLines(string source, List<int> origins)
        {
            var output = new StringBuilder(source.Length);
            string[] physical = source.Split('\n');
            int start = 1;
            for (int i = 0; i < physical.Length; i++)
            {
                string row = physical[i].TrimEnd('\r');
                bool continued = i + 1 < physical.Length && row.EndsWith("\\", StringComparison.Ordinal);
                output.Append(continued ? row.Substring(0, row.Length - 1) : row);
                if (!continued) { output.Append('\n'); origins.Add(start); start = i + 2; }
            }
            return output.ToString();
        }

        void Unresolved(string source, string location, string operand, string reason, List<string> conditions)
        {
            // Do not invent the compiler's platform/keyword macros. Optional SDKs
            // in inactive branches are legitimate. Keep these diagnostics visible
            // and require a real target build; unconditional failures block preview.
            bool conditional = conditions.Count > 0;
            string context = conditional ? "；条件未静态求值（须目标平台实际编译）：" + string.Join(" → ", conditions) : "";
            issues.Add(new Issue { source = source, conditional = conditional, message = reason + "：" + location + " → " + operand + context });
            report.Add(location + "\t" + (conditional ? "conditional-unresolved" : "unresolved") + "\t" + operand + "\t" + context);
        }

        // Keep strings and newlines, so commented includes are ignored without
        // damaging quoted paths or line diagnostics. No regex stripping of strings.
        static string StripComments(string text)
        {
            var output = new StringBuilder(text.Length);
            bool block = false, single = false, quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (single) { if (c == '\n') single = false; output.Append(c == '\n' ? '\n' : ' '); continue; }
                if (block) { if (c == '*' && next == '/') { block = false; output.Append("  "); i++; } else output.Append(c == '\n' ? '\n' : ' '); continue; }
                if (!quoted && c == '/' && (next == '/' || next == '*')) { single = next == '/'; block = next == '*'; output.Append("  "); i++; continue; }
                output.Append(c);
                if (quoted && c == '\\' && next == '"') { output.Append(next); i++; continue; }
                if (c == '"') quoted = !quoted;
            }
            return output.ToString();
        }
    }
}
