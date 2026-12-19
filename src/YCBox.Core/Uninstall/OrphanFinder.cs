using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using YCBox.Core.Startup;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// 不知道卸了什么时的残留查找（垃圾清理用）：把 AppData、ProgramData、Program Files 下的文件夹
    /// 和所有已装软件比，名字和位置都对不上、很久没动过、又够大的，才列出来让用户确认。
    /// 思路参考 Roomy（MIT，krezio/roomy）的 LeftoverFinder；名字匹配和安全规则用本项目卸载残留的那一套。
    /// 腾讯、金山这种厂商文件夹本身不算，往里看一层找具体软件的文件夹。
    /// </summary>
    public static class OrphanFinder
    {
        /// <summary>多久没改动才算（3 个月）。</summary>
        public static readonly TimeSpan MinIdle = TimeSpan.FromDays(90);

        /// <summary>多大才列出（50 MB），太小的删了也腾不出空间。</summary>
        public const long MinSize = 50L * 1024 * 1024;

        /// <summary>
        /// 国内常见的厂商文件夹：不管装没装这家的软件，都只往里看，不把整个文件夹当残留。
        /// （装着这家任何一个软件时，按厂商名也会往里看。）
        /// </summary>
        internal static readonly HashSet<string> VendorFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Tencent", "Kingsoft", "Baidu", "Alibaba", "AliWangWang", "360", "360se6", "360Chrome", "NetEase", "Netease", "ByteDance",
            "Thunder Network", "Youdao", "Sogou", "SogouExplorer", "iQIYI", "Youku", "kugou", "KuGou8", "Lenovo", "Huawei", "Xiaomi",
            "DingTalk", "Feishu", "ZhuDongFangYu", "2345Soft", "Ludashi", "Glodon", "Gstarsoft", "Autodesk",
        };

        /// <summary>这些文件夹永远不列出：本软件自己的、系统组件、开发工具和运行库。</summary>
        internal static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "YCBox", "Microsoft", "Windows", "Packages", "Programs", "Publishers", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps",
            "IsolatedStorage", "VirtualStore", "PlaceholderTileLogoFolder", "Package Cache", "Microsoft Help", "Microsoft_Corporation",
            "MicrosoftEdge", "ElevatedDiagnostics", "Downloaded Installations", "SquirrelTemp", "Temp", "Low", "LocalLow",
            "NVIDIA", "NVIDIA Corporation", "AMD", "ATI", "Intel", "Realtek", "Synaptics", "Dolby", "Waves", "Conexant",
            "npm", "npm-cache", "pip", "Yarn", "NuGet", "pnpm", "pnpm-cache", "node-gyp", "Python", "Java", "Sun", "Oracle", "JetBrains",
            "Docker", "Git", "GitHub Desktop", "Anaconda3", "Miniconda3", "WindowsPowerShell", "PowerShell", "Reference Assemblies",
            "regid.1991-06.com.microsoft", "ssh", "USOShared", "USOPrivate", "SoftwareDistribution", "Comms", "Windows Defender",
            "Windows Defender Advanced Threat Protection", "Microsoft OneDrive", "OneDrive", "ModifiableWindowsApps", "WindowsApps",
            "Common Files", "Internet Explorer", "Windows Mail", "Windows Media Player", "Windows NT", "Windows Photo Viewer",
            "Windows Portable Devices", "Windows Security", "Windows Sidebar", "Uninstall Information", "dotnet", "MSBuild",
            "Mozilla", "Google", "Adobe", "Steam", "Chromium", "BraveSoftware", "Opera Software", "Vivaldi",
        };

        /// <summary>一个找到的候选。</summary>
        internal sealed class Candidate
        {
            public string Path;
            public string Parent;
            public long Size;
            public DateTime LastChange;
        }

        /// <summary>当前账户的查找位置：AppData 三处、ProgramData、两个 Program Files。</summary>
        public static IEnumerable<string> DefaultRoots()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var list = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                local,
                string.IsNullOrEmpty(local) ? null : Path.Combine(Path.GetDirectoryName(local) ?? "", "LocalLow"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                LeftoverRules.ProgramFilesX86(),
            };
            return list.Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)).Select(LeftoverRules.Full)
                .Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>扫描本机：已装软件、正在运行的程序、快捷方式指向的位置都算“有人在用”。</summary>
        public static List<Leftover> Find(CancellationToken cancel = default(CancellationToken))
        {
            List<InstalledApp> apps;
            try
            {
                apps = AppScanner.Scan();
            }
            catch (Exception)
            {
                return new List<Leftover>(); // 读不到已装软件就没法判断，宁可不列
            }
            var inUse = DeepClean.OldVersions.RunningPaths().Concat(ShortcutTargets()).ToList();
            return Find(DefaultRoots(), apps, inUse, DateTime.UtcNow, cancel);
        }

        internal static List<Leftover> Find(IEnumerable<string> roots, IList<InstalledApp> apps, IEnumerable<string> inUsePaths, DateTime nowUtc,
            CancellationToken cancel = default(CancellationToken))
        {
            var known = new Known(apps, inUsePaths);
            var programFiles = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), LeftoverRules.ProgramFilesX86() }
                .Where(p => !string.IsNullOrEmpty(p)).Select(LeftoverRules.Full).Where(p => p != null).ToList();
            var found = new List<Candidate>();
            foreach (var root in roots)
            {
                cancel.ThrowIfCancellationRequested();
                var full = LeftoverRules.Full(root);
                if (full == null)
                    continue;
                var inProgramFiles = programFiles.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
                foreach (var dir in Children(full))
                {
                    cancel.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(dir);
                    if (Skip(name) || !IsPlainFolder(dir))
                        continue;
                    if (known.IsVendor(name))
                    {
                        // 厂商文件夹：本身不动，看里面每个软件自己的文件夹
                        foreach (var child in Children(dir))
                        {
                            cancel.ThrowIfCancellationRequested();
                            var childName = Path.GetFileName(child);
                            if (!Skip(childName) && IsPlainFolder(child) && !known.Owns(child, childName, name))
                                Check(child, name, inProgramFiles, nowUtc, found, cancel);
                        }
                        continue;
                    }
                    if (!known.Owns(dir, name, null))
                        Check(dir, null, inProgramFiles, nowUtc, found, cancel);
                }
            }
            return found.OrderByDescending(c => c.Size).Select(c => new Leftover
            {
                Kind = LeftoverKind.Folder,
                Path = c.Path,
                SizeBytes = c.Size,
                Score = LeftoverScanner.LikelyScore - 2, // 把握不够：一律要用户自己确认
                Reason = "没有对应的已装软件，" + Idle(nowUtc - c.LastChange) + "没改动过。",
            }).ToList();
        }

        private static void Check(string dir, string parent, bool inProgramFiles, DateTime nowUtc, List<Candidate> found, CancellationToken cancel)
        {
            if (!LeftoverRules.IsDeletableFolder(dir))
                return;
            var cutoff = nowUtc - MinIdle;
            if (!Measure(dir, cutoff, inProgramFiles, cancel, out var size, out var newest))
                return;
            if (size >= MinSize)
                found.Add(new Candidate { Path = dir, Parent = parent, Size = size, LastChange = newest });
        }

        /// <summary>
        /// 统计大小和最后改动时间，不进联接。遇到最近改过的文件就停（不是残留）；
        /// Program Files 里有 .exe 的也停：可能是直接拷进去用的绿色软件，没有安装登记。
        /// </summary>
        internal static bool Measure(string dir, DateTime cutoffUtc, bool rejectPrograms, CancellationToken cancel, out long size, out DateTime newestUtc)
        {
            size = 0;
            newestUtc = DateTime.MinValue;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                var current = stack.Pop();
                DirectoryInfo info;
                FileSystemInfo[] entries;
                try
                {
                    info = new DirectoryInfo(current);
                    entries = info.GetFileSystemInfos();
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var e in entries)
                {
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var time = e.LastWriteTimeUtc;
                    if (e is FileInfo f)
                    {
                        if (f.CreationTimeUtc > time)
                            time = f.CreationTimeUtc; // 复制过来的文件保留原来的修改时间，创建时间才是放进来的时间
                        if (rejectPrograms && string.Equals(f.Extension, ".exe", StringComparison.OrdinalIgnoreCase))
                            return false;
                        size += f.Length;
                    }
                    else
                        stack.Push(e.FullName);
                    if (time > newestUtc)
                        newestUtc = time;
                    if (time > cutoffUtc)
                        return false;
                }
            }
            return true;
        }

        private static string Idle(TimeSpan span)
        {
            var months = (int)(span.TotalDays / 30);
            return months >= 12 ? months / 12 + " 年多" : months + " 个月";
        }

        private static bool Skip(string name) =>
            string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal) || name.StartsWith("{", StringComparison.Ordinal)
            || Never.Contains(name) || LeftoverRules.NameBlacklist.Contains(name) && !VendorFolders.Contains(name);

        private static string[] Children(string dir)
        {
            try
            {
                return Directory.GetDirectories(dir);
            }
            catch (Exception)
            {
                return new string[0];
            }
        }

        private static bool IsPlainFolder(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & FileAttributes.ReparsePoint) == 0 && (attributes & FileAttributes.System) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>桌面、开始菜单、启动文件夹里快捷方式指向的程序。</summary>
        private static IEnumerable<string> ShortcutTargets()
        {
            var places = new[]
            {
                Tuple.Create(Environment.SpecialFolder.DesktopDirectory, false),
                Tuple.Create(Environment.SpecialFolder.CommonDesktopDirectory, false),
                Tuple.Create(Environment.SpecialFolder.Programs, true),
                Tuple.Create(Environment.SpecialFolder.CommonPrograms, true),
                Tuple.Create(Environment.SpecialFolder.Startup, false),
                Tuple.Create(Environment.SpecialFolder.CommonStartup, false),
            };
            var targets = new List<string>();
            foreach (var place in places)
            {
                var dir = Environment.GetFolderPath(place.Item1);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    continue;
                List<string> files;
                try
                {
                    files = Directory.EnumerateFiles(dir, "*.lnk", place.Item2 ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Take(5000).ToList();
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var file in files)
                {
                    if (ShellLink.TryRead(file, out var target, out _) && !string.IsNullOrEmpty(target) && Path.IsPathRooted(target))
                        targets.Add(target);
                }
            }
            return targets;
        }

        /// <summary>已装软件的名字、厂商名、位置，以及正在用的程序位置。</summary>
        private sealed class Known
        {
            private readonly List<string> _products = new List<string>();
            private readonly List<string> _publishers = new List<string>();
            private readonly List<string> _paths = new List<string>();

            public Known(IEnumerable<InstalledApp> apps, IEnumerable<string> inUsePaths)
            {
                foreach (var app in apps ?? Enumerable.Empty<InstalledApp>())
                {
                    if (app == null)
                        continue;
                    _products.AddRange(LeftoverScanner.ProductNamesOf(app));
                    _publishers.AddRange(LeftoverScanner.PublisherNamesOf(app));
                    // 卸载程序和图标在哪，软件就在哪
                    foreach (var p in new[] { app.InstallLocation, DirOf(app.UninstallerFile), DirOf(app.IconFile) })
                        AddPath(p);
                }
                foreach (var p in inUsePaths ?? Enumerable.Empty<string>())
                    AddPath(DirOf(p));
            }

            private void AddPath(string p)
            {
                var full = LeftoverRules.Full(p);
                if (full != null && !LeftoverRules.IsSharedRoot(full))
                    _paths.Add(full);
            }

            public bool IsVendor(string name) =>
                !LeftoverRules.NoDescend.Contains(name) && (VendorFolders.Contains(name) || LeftoverRules.Match(name, _publishers) == 0);

            /// <summary>
            /// 这个文件夹属于某个已装软件或正在用的程序：位置有包含关系，或者名字对得上（包括只是相近、互相包含）。
            /// 名字太短判断不了的，也当成有主。
            /// </summary>
            public bool Owns(string path, string name, string vendor)
            {
                if (_paths.Any(p => AppScanner.IsUnder(p, path) || AppScanner.IsUnder(path, p)))
                    return true;
                var compact = LeftoverRules.Compact(LeftoverRules.Normalize(name));
                if (LeftoverRules.HasCjk(compact) ? compact.Length < 2 : compact.Length < 4)
                    return true;
                if (LeftoverRules.Match(name, _products) >= 0 || LeftoverRules.Match(name, _publishers) >= 0)
                    return true;
                // 比 Match 更宽：名字里含有已装软件的名字（或反过来），例如 “QQMusicCache” 和 “QQMusic”
                foreach (var raw in _products)
                {
                    var product = LeftoverRules.Compact(raw);
                    if (product.Length < (LeftoverRules.HasCjk(product) ? 2 : 4))
                        continue;
                    if (compact.Contains(product) || product.Contains(compact))
                        return true;
                }
                // 不在厂商文件夹里、名字就是某个厂商：是厂商的公共文件夹
                return vendor == null && _publishers.Any(p => compact == LeftoverRules.Compact(p));
            }

            private static string DirOf(string file)
            {
                if (string.IsNullOrEmpty(file))
                    return null;
                try
                {
                    var trimmed = file.Trim().Trim('"');
                    var comma = trimmed.LastIndexOf(',');
                    if (comma > 2 && !File.Exists(trimmed))
                        trimmed = trimmed.Substring(0, comma);
                    if (!Path.IsPathRooted(trimmed))
                        return null;
                    return Directory.Exists(trimmed) ? trimmed : Path.GetDirectoryName(trimmed);
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }
    }
}
