using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using YCBox.Core.Models;

namespace YCBox.Core.Engine
{
    /// <summary>按规则扫描可清理文件。只读，不做任何修改。</summary>
    public sealed class Scanner
    {
        private readonly Func<DateTime> _utcNow;

        public Scanner(Func<DateTime> utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public RuleScanResult Scan(CleanRule rule, CancellationToken cancellationToken = default)
        {
            if (rule == null)
                throw new ArgumentNullException(nameof(rule));

            var result = new RuleScanResult(rule);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;

            foreach (var target in rule.Targets)
            {
                foreach (var root in PathExpander.Expand(target.Path))
                {
                    if (!FileSystemSafety.IsAllowedCleanRoot(root))
                        continue;

                    if (target.Recursive)
                        result.RecursiveRoots.Add(root);

                    var cutoff = target.TotalMinAgeHours > 0
                        ? _utcNow().AddHours(-target.TotalMinAgeHours)
                        : DateTime.MaxValue;

                    ScanDirectory(root, target, cutoff, result, seen, ref total, cancellationToken);
                }
            }

            result.TotalBytes = total;
            return result;
        }

        /// <summary>规则对应的软件/目录是否存在于本机（用于隐藏没装的软件）。</summary>
        public static bool IsDetected(CleanRule rule)
        {
            if (rule == null)
                return false;

            foreach (var target in rule.Targets)
            {
                foreach (var root in PathExpander.Expand(target.Path))
                {
                    if (FileSystemSafety.IsAllowedCleanRoot(root))
                        return true;
                }
            }

            return false;
        }

        private static void ScanDirectory(
            string root,
            CleanTarget target,
            DateTime cutoffUtc,
            RuleScanResult result,
            HashSet<string> seen,
            ref long total,
            CancellationToken cancellationToken)
        {
            var excludes = new WildcardMatcher(target.Excludes);
            var rootPrefixLength = root.TrimEnd('\\').Length + 1;
            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dir = pending.Pop();
                DirectoryInfo info;
                try
                {
                    info = new DirectoryInfo(dir);
                }
                catch (Exception ex) when (IsIgnorable(ex))
                {
                    continue;
                }

                foreach (var file in SafeEnumerateFiles(info, string.IsNullOrEmpty(target.Pattern) ? "*" : target.Pattern))
                {
                    try
                    {
                        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                            continue;
                        if (file.LastWriteTimeUtc > cutoffUtc)
                            continue;
                        if (!excludes.IsEmpty && excludes.IsMatch(Relative(file.FullName, rootPrefixLength)))
                            continue;
                        if (!seen.Add(file.FullName))
                            continue;

                        result.Files.Add(new FileEntry(file.FullName, file.Length));
                        total += file.Length;
                    }
                    catch (Exception ex) when (IsIgnorable(ex))
                    {
                    }
                }

                if (!target.Recursive)
                    continue;

                foreach (var sub in SafeEnumerateDirectories(info))
                {
                    // 不进入符号链接 / 目录联接，防止跳出目标目录
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    if (!excludes.IsEmpty && excludes.IsMatch(Relative(sub.FullName, rootPrefixLength)))
                        continue;
                    pending.Push(sub.FullName);
                }
            }
        }

        private static string Relative(string fullPath, int rootPrefixLength)
        {
            return fullPath.Length > rootPrefixLength ? fullPath.Substring(rootPrefixLength) : string.Empty;
        }

        private static IEnumerable<FileInfo> SafeEnumerateFiles(DirectoryInfo dir, string pattern)
        {
            try
            {
                return dir.GetFiles(pattern, SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (IsIgnorable(ex))
            {
                return Array.Empty<FileInfo>();
            }
        }

        private static IEnumerable<DirectoryInfo> SafeEnumerateDirectories(DirectoryInfo dir)
        {
            try
            {
                return dir.GetDirectories();
            }
            catch (Exception ex) when (IsIgnorable(ex))
            {
                return Array.Empty<DirectoryInfo>();
            }
        }

        internal static bool IsIgnorable(Exception ex)
        {
            return ex is IOException
                || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException
                || ex is ArgumentException
                || ex is NotSupportedException;
        }
    }
}
