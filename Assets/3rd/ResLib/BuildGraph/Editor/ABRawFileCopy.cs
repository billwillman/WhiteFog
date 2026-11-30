using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Explicit raw payload, independent of AssetDatabase dependency inference.
    // No navigation/map names, parsers, extension allowlists or runtime changes.
    internal sealed class ABRawFileCopy
    {
        internal const string Prefix = "Assets/StreamingAssets/";
        internal sealed class Entry { internal string source, relative; }
        readonly string project;
        readonly ABRawCopyRule[] rules;
        internal readonly List<Entry> entries;

        ABRawFileCopy(string project, ABRawCopyRule[] rules)
        { this.project = Path.GetFullPath(project); this.rules = rules; entries = Scan(); }

        internal static ABRawFileCopy Capture(string project, IEnumerable<ABRawCopyRule> rules)
        {
            var snapshot = (rules ?? Enumerable.Empty<ABRawCopyRule>()).Select(r => r == null
                ? throw new InvalidOperationException("原始文件复制规则为空，请移除无效条目。")
                : JsonUtility.FromJson<ABRawCopyRule>(JsonUtility.ToJson(r))).ToArray();
            return new ABRawFileCopy(project, snapshot);
        }

        internal static string Relative(string value, bool allowEmpty = false)
        {
            string path = (value ?? "").Replace('\\', '/');
            if (allowEmpty && path.Length == 0) return path;
            if (path.Length == 0 || path.Split('/').Any(p =>
                p.Length == 0 || p == "." || p == ".." || p.EndsWith(".", StringComparison.Ordinal) || p.Trim() != p ||
                p.Any(c => char.IsControl(c) || "<>:\"|?*".Contains(c)) ||
                System.Text.RegularExpressions.Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                throw new InvalidOperationException("原始文件路径必须是无越界的相对路径：" + value);
            return path;
        }

        internal static bool Reserved(string relative)
        {
            string first = relative.Split('/')[0];
            return new[] { "Windows", "Android", "IOS", "Mac", "Linux", "WebGL", "MiniGame" }
                .Contains(first, StringComparer.OrdinalIgnoreCase);
        }

        static IEnumerable<string> Walk(string directory, bool recursive)
        {
            ABProjectPublisher.NoLinks(directory);
            foreach (string file in Directory.EnumerateFiles(directory).OrderBy(p => p, StringComparer.Ordinal))
            { ABProjectPublisher.NoLinks(file); yield return file; }
            if (!recursive) yield break;
            foreach (string dir in Directory.EnumerateDirectories(directory).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (Path.GetFileName(dir).StartsWith(".", StringComparison.Ordinal)) continue;
                foreach (string file in Walk(dir, true)) yield return file;
            }
        }

        List<Entry> Scan()
        {
            var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules.Where(r => r.enabled))
            {
                string source = Relative(rule.sourcePath), target = Relative(rule.targetDirectory, true);
                if (!source.StartsWith("Assets/", StringComparison.Ordinal) || source.Equals("Assets/StreamingAssets", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("原始文件源必须是 Assets 下明确的文件或子目录，不能选择整个 StreamingAssets：" + source);
                if (Reserved(target) || (source.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && Reserved(source.Substring(Prefix.Length))))
                    throw new InvalidOperationException("原始文件规则不能复制或覆盖平台 AB 目录：" + source + " → " + target);
                string full = Path.GetFullPath(Path.Combine(project, source));
                ABProjectPublisher.NoLinks(full);
                bool folder = Directory.Exists(full);
                if (!folder && !File.Exists(full)) throw new FileNotFoundException("原始文件源不存在：" + source);
                string basePath = folder ? full : Path.GetDirectoryName(full);
                var excluded = ABGraphAnalysis.CreateExclusionFilter("", rule.includePattern, rule.excludePattern);
                var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in folder ? Walk(full, rule.recursive) : new[] { full })
                {
                    string local = Relative(file.Substring(basePath.Length + 1).Replace('\\', '/'));
                    if (local.Split('/').Any(p => p.StartsWith(".", StringComparison.Ordinal)) || local.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || excluded(local)) continue;
                    string dest = target.Length == 0 ? local : target + "/" + local;
                    if (Reserved(dest)) throw new InvalidOperationException("原始文件目标占用平台 AB 目录：" + dest);
                    matched.Add(local);
                    string relative = Prefix + dest;
                    if (result.TryGetValue(relative, out var old))
                    {
                        if (old.source != file || old.relative != relative)
                            throw new InvalidOperationException("原始文件目标重复（含大小写冲突）：" + relative);
                    }
                    else result.Add(relative, new Entry { source = file, relative = relative });
                }
                if (matched.Count == 0) throw new InvalidOperationException("原始文件规则没有匹配任何文件：" + source);
                foreach (string required in (rule.requiredFiles ?? "").Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    if (!matched.Contains(Relative(required.Trim())))
                        throw new InvalidOperationException("原始文件规则缺少必需文件（或被过滤）：" + source + "/" + required.Trim());
            }
            return result.Values.OrderBy(e => e.relative, StringComparer.Ordinal).ToList();
        }

        internal void ValidateInventory()
        {
            var current = Scan();
            if (current.Count != entries.Count || current.Where((e, i) => e.relative != entries[i].relative || e.source != entries[i].source).Any())
                throw new InvalidOperationException("预检后原始文件集合发生变化，请重新预检发布。不会静默漏掉新增文件。");
        }

        internal void AppendTo(ProjectCopyPlan plan, HashSet<string> destinations, bool deferFingerprint = false)
        {
            var existing = plan.files.ToDictionary(f => f.relative, StringComparer.OrdinalIgnoreCase);
            var targets = new HashSet<string>(entries.Select(e => e.relative), StringComparer.OrdinalIgnoreCase);
            // Reject collisions before adding any raw entry, including file/dir conflicts.
            foreach (var entry in entries)
            {
                if (existing.TryGetValue(entry.relative, out var same) && (same.source != entry.source || same.relative != entry.relative))
                    throw new InvalidOperationException("原始文件与已有复制目标冲突：" + entry.relative);
                for (string p = entry.relative; p.Contains('/');)
                {
                    p = p.Substring(0, p.LastIndexOf('/'));
                    if (destinations.Contains(p) || targets.Contains(p))
                        throw new InvalidOperationException("原始文件目标存在文件/目录冲突：" + p);
                }
                if (existing.Keys.Any(p => p.StartsWith(entry.relative + "/", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("原始文件目标覆盖已有目录：" + entry.relative);
            }
            foreach (var entry in entries)
            {
                if (!existing.TryGetValue(entry.relative, out var file))
                {
                    ABGraphBuilder.ReportProgress("读取原始文件快照：" + entry.relative);
                    file = deferFingerprint ? ABCopySnapshot.Describe(entry.source, entry.relative, "raw file (explicit rule)")
                        : ABCopySnapshot.Capture(entry.source, entry.relative, "raw file (explicit rule)");
                    plan.files.Add(file); destinations.Add(entry.relative);
                }
                file.rawFile = true;
                plan.rawFileCount++; plan.rawFileBytes += file.bytes;
            }
            plan.rawFiles = this;
        }

        internal static void WriteManifest(string destination, ProjectCopyPlan plan)
        {
            var rows = plan.files.Where(f => f.rawFile).OrderBy(f => f.relative, StringComparer.Ordinal).ToArray();
            if (rows.Length != plan.rawFileCount) throw new InvalidOperationException("原始文件清单计数不一致。");
            File.WriteAllLines(Path.Combine(destination, ABPlayerBuildEntry.RawManifestName), new[] { "ABRAW1" }.Concat(rows.Select(f =>
                f.relative.Substring(Prefix.Length) + "\t" + f.bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t" + f.contentSha256)));
        }
    }
}
