using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ResourceBuildGraph
{
    // Editor-only, per-publish fingerprints. No global cache or asset path exceptions.
    internal static class ABCopySnapshot
    {
        internal static ProjectCopyFile Describe(string source, string relative, string reason)
        {
            ABProjectPublisher.NoLinks(source);
            var info = new FileInfo(source);
            if (!info.Exists) throw new FileNotFoundException("发布输入不存在：" + relative, source);
            return new ProjectCopyFile { source = info.FullName, relative = relative, reason = reason,
                bytes = info.Length, modifiedUtc = info.LastWriteTimeUtc.Ticks, snapshotModifiedUtc = info.LastWriteTimeUtc.Ticks };
        }

        internal static void Fingerprint(ProjectCopyFile file, CancellationToken token)
        {
            var captured = Capture(file.source, file.relative, file.reason, token);
            if (captured.bytes != file.bytes || captured.modifiedUtc != file.modifiedUtc)
                throw new InvalidOperationException("收集发布清单期间文件变化，请重新预检：" + file.relative);
            file.contentSha256 = captured.contentSha256;
        }

        internal static ProjectCopyFile Capture(string source, string relative, string reason, CancellationToken token = default)
        {
            ABProjectPublisher.NoLinks(source);
            using (var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
            using (var sha = SHA256.Create())
            {
                var before = new FileInfo(source);
                long bytes = before.Length, modified = before.LastWriteTimeUtc.Ticks;
                var buffer = ArrayPool<byte>.Shared.Rent(65536);
                try
                {
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    { token.ThrowIfCancellationRequested(); sha.TransformBlock(buffer, 0, read, buffer, 0); }
                    token.ThrowIfCancellationRequested(); sha.TransformFinalBlock(buffer, 0, 0);
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
                string hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                var after = new FileInfo(source);
                if (!after.Exists || after.Length != bytes || after.LastWriteTimeUtc.Ticks != modified)
                    throw new InvalidOperationException("读取发布快照期间文件变化，请等待写入完成后重试：" + relative);
                return new ProjectCopyFile { source = before.FullName, relative = relative, reason = reason,
                    bytes = bytes, modifiedUtc = modified, snapshotModifiedUtc = modified, contentSha256 = hash };
            }
        }

        internal static void Validate(ProjectCopyFile file, bool verifyContent = false, CancellationToken token = default)
        {
            ABProjectPublisher.NoLinks(file.source);
            var info = new FileInfo(file.source);
            if (!info.Exists) throw new InvalidOperationException("发布输入已不存在，请保存源资源后重新发布：" + file.relative);
            if (string.IsNullOrEmpty(file.contentSha256)) throw new InvalidOperationException("复制计划缺少内容快照，请重新预检：" + file.relative);
            if (info.Length != file.bytes)
                throw new InvalidOperationException("预检后源文件大小已变化，请保存源资源后重新发布：" + file.relative + "\n字节数：" + file.bytes + " → " + info.Length);
            if (!verifyContent && info.LastWriteTimeUtc.Ticks == file.modifiedUtc) return;
            var current = Capture(file.source, file.relative, file.reason, token);
            if (current.bytes != file.bytes || current.contentSha256 != file.contentSha256)
                throw new InvalidOperationException("预检后源文件内容已变化，请保存源资源后重新发布：" + file.relative +
                    "\nSHA-256（预检）：" + file.contentSha256 + "\nSHA-256（当前）：" + current.contentSha256 +
                    "\n时间 UTC：" + new DateTime(file.snapshotModifiedUtc, DateTimeKind.Utc).ToString("O") + " → " + new DateTime(current.modifiedUtc, DateTimeKind.Utc).ToString("O"));
            // Keep the original content and timestamp for audit, update only the
            // accepted metadata so later guards needn't hash the same bytes again.
            if (file.modifiedUtc != current.modifiedUtc) file.metadataRefreshes++;
            file.modifiedUtc = current.modifiedUtc;
        }

        internal static void VerifyCopy(ProjectCopyFile file, string target, CancellationToken token = default)
        {
            var copied = Capture(target, file.relative, file.reason, token);
            if (copied.bytes != file.bytes || copied.contentSha256 != file.contentSha256)
                throw new InvalidOperationException("复制内容与预检快照不符，已停止发布：" + file.relative + "\n预检 SHA-256：" + file.contentSha256 + "\n复制 SHA-256：" + copied.contentSha256);
        }

        internal static void WriteReport(string directory, ProjectCopyPlan plan)
        {
            File.WriteAllLines(Path.Combine(directory, "SourceSnapshot.tsv"),
                new[] { "path\tbytes\tsha256\tsnapshotUtcTicks\tacceptedUtcTicks\tmetadataOnlyRefreshes" }.Concat(plan.files.Select(f =>
                    f.relative.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ') + "\t" + f.bytes + "\t" + f.contentSha256 + "\t" + f.snapshotModifiedUtc + "\t" + f.modifiedUtc + "\t" + f.metadataRefreshes)), new UTF8Encoding(false));
        }
    }
}
