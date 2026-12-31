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
        /// </summary>
        public static void Clean(ScanResult result, IDictionary<string, string> locations, Action<string, long> deleted, CancellationToken token)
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

            var expander = new PathExpander();
            foreach (var key in result.Entry.FileKeys.Where(k => k.Flag == FileKeyFlag.RemoveSelf))
                foreach (var dir in expander.ResolvePaths(key.Path))
                    Prune(dir);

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

        /// <summary>规则要求连文件夹一起删的：删掉里面和它本身的空文件夹，不进入联接。</summary>
        private static void Prune(string dir)
        {
            try
            {
                if (!Directory.Exists(dir) || OldVersions.IsReparse(dir))
                    return;
                var trusted = SafeDelete.TrustedRoot(Path.GetDirectoryName(Path.GetFullPath(dir).TrimEnd('\\')));
                if (trusted != null)
                    PruneTree(dir, trusted);
            }
            catch (Exception)
            {
            }
        }

        private static void PruneTree(string dir, string trusted)
        {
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
                if (!OldVersions.IsReparse(sub) && !RuntimeCache.IsRuntimeFolder(Path.GetFileName(sub)))
                    PruneTree(sub, trusted);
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
