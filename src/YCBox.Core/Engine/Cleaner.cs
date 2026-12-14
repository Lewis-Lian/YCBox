using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using YCBox.Core.Models;

namespace YCBox.Core.Engine
{
    /// <summary>删除扫描结果中的文件。正在使用或无权限的文件直接跳过。</summary>
    public sealed class Cleaner
    {
        public CleanReport Clean(IEnumerable<RuleScanResult> results, CancellationToken cancellationToken = default)
        {
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            var report = new CleanReport();
            var roots = new List<string>();

            foreach (var result in results)
            {
                roots.AddRange(result.RecursiveRoots);

                foreach (var entry in result.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryDelete(entry, report))
                    {
                        report.DeletedFiles++;
                        report.FreedBytes += entry.Size;
                    }
                    else
                    {
                        report.SkippedFiles++;
                    }
                }
            }

            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                RemoveEmptySubdirectories(root);
            }

            return report;
        }

        private static bool TryDelete(FileEntry entry, CleanReport report)
        {
            try
            {
                var info = new FileInfo(entry.Path);
                if (!info.Exists)
                    return false;

                // 扫描后到清理前，文件可能被替换成链接，再检查一次
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;

                if ((info.Attributes & FileAttributes.ReadOnly) != 0)
                    info.Attributes &= ~FileAttributes.ReadOnly;

                info.Delete();
                return true;
            }
            catch (Exception ex) when (Scanner.IsIgnorable(ex))
            {
                if (report.Errors.Count < 200)
                    report.Errors.Add(entry.Path + "：" + ex.Message);
                return false;
            }
        }

        /// <summary>自底向上删除空子目录，保留根目录本身。</summary>
        private static void RemoveEmptySubdirectories(string root)
        {
            if (!FileSystemSafety.IsAllowedCleanRoot(root))
                return;

            DirectoryInfo[] subs;
            try
            {
                subs = new DirectoryInfo(root).GetDirectories();
            }
            catch (Exception ex) when (Scanner.IsIgnorable(ex))
            {
                return;
            }

            foreach (var sub in subs)
            {
                if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                RemoveEmptySubdirectories(sub.FullName);

                try
                {
                    if (!sub.EnumerateFileSystemInfos().Any())
                        sub.Delete(false);
                }
                catch (Exception ex) when (Scanner.IsIgnorable(ex))
                {
                }
            }
        }
    }
}
