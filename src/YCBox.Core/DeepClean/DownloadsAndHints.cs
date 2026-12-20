using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace YCBox.Core.DeepClean
{
    /// <summary>下载文件夹里的安装程序：装完以后通常就没用了，但可能还要留着重装，默认不勾。</summary>
    public static class DownloadInstallers
    {
        private static readonly string[] Extensions = { ".exe", ".msi" };

        /// <summary>刚下载的可能还没装，不动。</summary>
        internal static readonly TimeSpan MinAge = TimeSpan.FromDays(7);

        public static List<DeepCleanTarget> Targets(IEnumerable<UserProfile> profiles, DateTime now)
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                var dir = Path.Combine(p.Path, "Downloads");
                if (!Directory.Exists(dir) || OldVersions.IsReparse(dir))
                    continue;
                var files = new List<string>();
                try
                {
                    foreach (var f in new DirectoryInfo(dir).GetFiles())
                    {
                        if (IsInstaller(f.FullName, p.Path) && f.LastWriteTime < now - MinAge)
                            files.Add(f.FullName);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    continue;
                }
                if (files.Count == 0)
                    continue;
                var t = new DeepCleanTarget("downloads:" + p.Sid, "下载文件夹里的安装程序",
                    "下载文件夹里一周前的 " + files.Count + " 个安装程序（.exe、.msi），已经装好的软件不受影响。以后重装要重新下载。",
                    dir, DeepCleanKind.Downloads, MinAge, p) { CheckedByDefault = false };
                t.FilePaths.AddRange(files);
                list.Add(t);
            }
            return list;
        }

        /// <summary>大文件一项的 Id 前缀。</summary>
        internal const string BigPrefix = "bigdownloads:";

        /// <summary>多大算大文件（250 MB）。</summary>
        internal const long BigMinSize = 250L * 1024 * 1024;

        /// <summary>多久没打开过才列出（30 天）。</summary>
        internal static readonly TimeSpan BigMinIdle = TimeSpan.FromDays(30);

        /// <summary>列出的大文件最多几个（再多的留给下次）。</summary>
        private const int BigMaxFiles = 200;

        /// <summary>
        /// 下载文件夹（含子文件夹）里超过 250 MB、一个月没打开过的文件：多半是看完的视频、解压过的压缩包、装过的系统镜像。
        /// 这是用户自己的文件，默认不勾。安装程序不算在这里（另有一项）。思路参考 Roomy（MIT，krezio/roomy）。
        /// </summary>
        public static List<DeepCleanTarget> BigFileTargets(IEnumerable<UserProfile> profiles, DateTime now)
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                var dir = Path.Combine(p.Path, "Downloads");
                if (!Directory.Exists(dir) || OldVersions.IsReparse(dir))
                    continue;
                var files = new List<FileInfo>();
                var stack = new Stack<DirectoryInfo>();
                stack.Push(new DirectoryInfo(dir));
                while (stack.Count > 0 && files.Count < BigMaxFiles)
                {
                    var current = stack.Pop();
                    try
                    {
                        foreach (var f in current.GetFiles())
                        {
                            if (IsBigDownload(f, p.Path, now))
                                files.Add(f);
                        }
                        foreach (var d in current.GetDirectories())
                        {
                            if ((d.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0)
                                stack.Push(d);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                    {
                    }
                }
                if (files.Count == 0)
                    continue;
                files = files.OrderByDescending(f => f.Length).ToList();
                var examples = string.Join("、", files.Take(3).Select(f => f.Name)) + (files.Count > 3 ? " 等" : "");
                var t = new DeepCleanTarget(BigPrefix + p.Sid, "下载文件夹里的大文件",
                    "下载文件夹里 " + files.Count + " 个超过 250 MB、一个月没打开过的文件：" + examples + "。这是自己下载的文件，删前请确认不再需要，删除后不能恢复。",
                    dir, DeepCleanKind.Downloads, BigMinIdle, p) { CheckedByDefault = false };
                t.FilePaths.AddRange(files.Select(f => f.FullName));
                list.Add(t);
            }
            return list;
        }

        /// <summary>最后一次碰过的时间：创建（复制、下载完成）、修改、打开中最晚的一个。</summary>
        internal static DateTime LastTouched(FileInfo f)
        {
            var t = f.LastWriteTime;
            if (f.CreationTime > t)
                t = f.CreationTime;
            if (f.LastAccessTime > t)
                t = f.LastAccessTime;
            return t;
        }

        /// <summary>在这个账户的下载文件夹里（任意一层）、够大、够久没碰、不是安装程序、不是联接。</summary>
        internal static bool IsBigDownload(FileInfo f, string profile, DateTime now)
        {
            try
            {
                if (f == null || string.IsNullOrEmpty(profile) || !f.Exists || f.FullName.Contains(".."))
                    return false;
                var root = Path.Combine(profile.TrimEnd('\\'), "Downloads") + "\\";
                if (!f.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return false;
                if ((f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                    return false;
                if (Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) || BigExcluded.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                    return false;
                return f.Length >= BigMinSize && LastTouched(f) < now - BigMinIdle;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>这些也是安装包，不当成“大文件”（和安装程序一样另算或不动）。</summary>
        private static readonly string[] BigExcluded = { ".msix", ".msixbundle", ".appx", ".appxbundle" };

        /// <summary>这一项允许删这个文件吗（扫描时和删除前都查）。</summary>
        internal static bool IsAllowed(DeepCleanTarget t, string path, DateTime now)
        {
            if (t.Id.StartsWith(BigPrefix, StringComparison.Ordinal))
                return IsBigDownload(new FileInfo(path), t.Owner?.Path, now);
            return IsInstaller(path, t.Owner?.Path);
        }

        /// <summary>只认用户文件夹下 Downloads 里第一层的 .exe、.msi 文件。</summary>
        internal static bool IsInstaller(string file, string profile)
        {
            if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(profile))
                return false;
            if (!string.Equals(Path.GetDirectoryName(file), Path.Combine(profile.TrimEnd('\\'), "Downloads"), StringComparison.OrdinalIgnoreCase))
                return false;
            return Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
        }

        internal static void Clean(DeepCleanTarget t, DateTime now, DeepCleanResult result, CancellationToken token)
        {
            var trusted = SafeDelete.TrustedRoot(t.Root);
            if (trusted == null)
            {
                result.Errors.Add(t.Title + "：下载文件夹的路径经过联接或无法确认实际位置，已跳过");
                return;
            }
            foreach (var path in t.FilePaths)
            {
                token.ThrowIfCancellationRequested();
                if (!IsAllowed(t, path, now))
                    continue;
                try
                {
                    var f = new FileInfo(path);
                    if (!f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var size = f.Length;
                    if (!SafeDelete.Delete(f.FullName, trusted))
                    {
                        result.SkippedFiles++;
                        continue;
                    }
                    result.FreedBytes += size;
                    result.DeletedFiles++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    result.SkippedFiles++;
                }
            }
        }
    }

    /// <summary>
    /// 只供参考的大文件夹：删错会让软件无法修复、更新和卸载，或者让设备要重装驱动。只显示大小和后果，不提供删除。
    /// </summary>
    public static class SystemHints
    {
        public static List<DeepCleanTarget> Targets()
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var drive = Path.GetPathRoot(windows);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new List<DeepCleanTarget>
            {
                Hint("hint-installer", "Windows Installer 缓存", "已装软件的安装信息。删了以后这些软件可能无法修复、更新和卸载。",
                    Path.Combine(windows, "Installer")),
                Hint("hint-driverstore", "驱动库", "系统保存的驱动安装包，插上设备时从这里安装。删错了设备要重装驱动。",
                    Path.Combine(windows, @"System32\DriverStore\FileRepository")),
                Hint("hint-packagecache", "软件安装缓存", "Visual Studio、SQL Server、运行库等的安装包，删了以后这些软件无法修复和卸载。",
                    Path.Combine(programData, "Package Cache")),
                Hint("hint-msocache", "Office 安装源", "旧版 Office 的安装文件，删了以后修复 Office 需要安装盘。",
                    Path.Combine(drive, "MSOCache")),
                Hint("hint-hiberfil", "休眠文件", "休眠时保存内存内容。不用休眠的话，可以在“系统优化 → 系统与维护 → 关闭休眠”里关掉，文件会自动删除。",
                    Path.Combine(drive, "hiberfil.sys")),
            };
        }

        private static DeepCleanTarget Hint(string id, string title, string description, string path) =>
            new DeepCleanTarget(id, title, description, path, DeepCleanKind.Info, TimeSpan.Zero) { CheckedByDefault = false };

        /// <summary>算大小（只读）：文件夹算全部文件，休眠文件读目录项里的大小（直接打开会被拒绝）。</summary>
        internal static void Measure(DeepCleanTarget t, CancellationToken token)
        {
            long bytes = 0;
            var files = 0;
            try
            {
                if (Directory.Exists(t.Root))
                {
                    foreach (var f in DeepCleaner.AllFiles(t.Root, token))
                    {
                        try
                        {
                            bytes += f.Length;
                            files++;
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                else
                {
                    var dir = Path.GetDirectoryName(t.Root);
                    var found = new DirectoryInfo(dir).GetFiles(Path.GetFileName(t.Root)).FirstOrDefault();
                    if (found != null)
                    {
                        bytes = found.Length;
                        files = 1;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
            }
            t.Bytes = bytes;
            t.Files = files;
        }
    }
}
