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
            var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var result in results)
            {
                var roots = result.RecursiveRoots.Select(r => r.TrimEnd('\\')).ToList();

                foreach (var entry in result.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryDelete(entry, report))
                    {
                        report.DeletedFiles++;
                        report.FreedBytes += entry.Size;
                        CollectParents(entry.Path, roots, touchedDirs);
                    }
                    else
                    {
                        report.SkippedFiles++;
                    }
                }
            }

            // 只删除“因为删了文件才变空”的目录，从最深的开始，目标根目录本身保留
            foreach (var dir in touchedDirs.OrderByDescending(d => d.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                TryRemoveEmptyDirectory(dir);
            }

            return report;
        }

        private static void CollectParents(string filePath, List<string> roots, HashSet<string> touchedDirs)
        {
            var root = roots.FirstOrDefault(r => filePath.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
            if (root == null)
                return;

            var dir = Path.GetDirectoryName(filePath);
            while (dir != null && dir.Length > root.Length &&
                   dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            {
                touchedDirs.Add(dir);
                dir = Path.GetDirectoryName(dir);
            }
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

        private static void TryRemoveEmptyDirectory(string dir)
        {
            try
            {
                var info = new DirectoryInfo(dir);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return;
                if (!info.EnumerateFileSystemInfos().Any())
                    info.Delete(false);
            }
            catch (Exception ex) when (Scanner.IsIgnorable(ex))
            {
            }
        }
    }
}
