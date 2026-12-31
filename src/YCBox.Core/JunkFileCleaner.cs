using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using FluentCleaner.Models;
using FluentCleaner.Services;
using YCBox.Core.DeepClean;

namespace YCBox.Core
{
    /// <summary>
    /// 删除 Winapp2 规则扫出来的文件。引擎自己的删除只认路径，扫描后文件夹被换成联接时会删到别处；
    /// 这里在扫描时记下每个文件夹的实际位置，删除时按句柄确认文件还在那里才删（见 <see cref="SafeDelete"/>）。
    /// 用户自己用联接搬到其他盘的缓存，扫描时就在那里，照常能清。
    /// </summary>
    internal static class JunkFileCleaner
    {
        /// <summary>扫描时调用：文件所在的文件夹 → 实际位置。查不到实际位置的不记。</summary>
        public static Dictionary<string, string> Locate(IEnumerable<string> files)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in files.Select(FolderOf).Where(f => f != null).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var real = SafeDelete.RealPath(folder);
                if (real != null)
                    map[folder] = real;
            }
            return map;
        }

        /// <summary>
        /// 删文件并清掉空文件夹，返回删掉的数量和大小。正在使用的跳过。
        /// 中途停止时，把还没处理的文件留在 result 里（大小跟着改），再抛出 OperationCanceledException；
        /// 已删掉的通过 deleted 逐个报出去，不会漏算。
        /// globalExclusions 是规则之外的排除项（ExcludeKey 写法），清空文件夹时和规则自己的排除项一起算。
        /// </summary>
        public static void Clean(ScanResult result, IDictionary<string, string> locations, IEnumerable<string> globalExclusions,
            Action<string, long> deleted, CancellationToken token)
        {
            var files = result.FilesToDelete;
            // 没有扫描时的记录就从严：路径上有联接的不删
            var trusted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    KeepRemaining(result, i);
                    token.ThrowIfCancellationRequested();
                }
                var file = files[i];
                var folder = FolderOf(file);
                if (folder == null)
                    continue;
                if (!trusted.TryGetValue(folder, out var root))
                {
                    if (locations == null || !locations.TryGetValue(folder, out root))
                        root = SafeDelete.TrustedRoot(folder);
                    trusted[folder] = root;
                }
                if (root == null)
                    continue;
                long size;
                try
                {
                    size = new FileInfo(file).Length;
                }
                catch (Exception)
                {
                    continue; // 已经不在了
                }
                if (SafeDelete.Delete(file, root))
                    deleted(file, size);
            }

            // 文件都处理过了：之后（清注册表时）再停止，清单里不能还算着它们
            KeepRemaining(result, files.Count);

            var removeSelf = result.Entry.FileKeys.Where(k => k.Flag == FileKeyFlag.RemoveSelf).ToList();
            if (removeSelf.Count > 0)
            {
                var expander = new PathExpander();
                var kept = KeptFolders(expander, result.Entry, globalExclusions);
                foreach (var key in removeSelf)
                    foreach (var dir in expander.ResolvePaths(key.Path))
                        Prune(dir, kept);
            }

            // 不通知的话，桌面上的回收站图标要打开一次才会变空
            if (files.Any(f => f.IndexOf(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) >= 0))
                SHUpdateRecycleBinIcon();
        }

        private static void KeepRemaining(ScanResult result, int done)
        {
            var rest = result.FilesToDelete.Skip(done).ToList();
            result.FilesToDelete = rest;
            result.TotalBytes = rest.Sum(f => result.FileSizes.TryGetValue(f, out var size) ? size : 0);
        }

        /// <summary>排除项涉及的文件夹（以“\”结尾）：它们和里面的文件夹空了也留着，和上游引擎一致。</summary>
        private static List<string> KeptFolders(PathExpander expander, CleanerEntry entry, IEnumerable<string> globalExclusions)
        {
            return entry.ExcludeKeys.Concat((globalExclusions ?? Enumerable.Empty<string>()).Select(ExcludeKeyEntry.Parse))
                .Where(e => e.Type != ExcludeType.Reg && !string.IsNullOrWhiteSpace(e.Path))
                .SelectMany(e => expander.ResolvePaths(e.Path))
                .Select(WithSlash)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>化简掉路径里的“..”（%LocalLowAppData% 展开后带有），再以“\”结尾，方便比较。</summary>
        private static string WithSlash(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                // 写法不规范的按原样比较
            }
            return path.TrimEnd('\\') + "\\";
        }

        /// <summary>不能动的文件夹：排除项里的，和正在运行的单文件 .NET 程序用的 “.net”。</summary>
        private static bool IsKept(string dir, List<string> kept)
        {
            var path = WithSlash(dir);
            return RuntimeCache.IsInside(path) || kept.Any(k => path.StartsWith(k, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>规则要求连文件夹一起删的：删掉里面和它本身的空文件夹，不进入联接。</summary>
        private static void Prune(string dir, List<string> kept)
        {
            try
            {
                if (!Directory.Exists(dir) || OldVersions.IsReparse(dir))
                    return;
                var trusted = SafeDelete.TrustedRoot(Path.GetDirectoryName(Path.GetFullPath(dir).TrimEnd('\\')));
                if (trusted != null)
                    PruneTree(dir, trusted, kept);
            }
            catch (Exception)
            {
            }
        }

        private static void PruneTree(string dir, string trusted, List<string> kept)
        {
            if (IsKept(dir, kept))
                return;
            string[] subs;
            try
            {
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception)
            {
                return;
            }
            foreach (var sub in subs)
                if (!OldVersions.IsReparse(sub))
                    PruneTree(sub, trusted, kept);
            SafeDelete.Delete(dir, trusted); // 空了才删得掉
        }

        private static string FolderOf(string file)
        {
            try
            {
                return Path.GetDirectoryName(file);
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("shell32.dll")]
        private static extern void SHUpdateRecycleBinIcon();
    }
}
