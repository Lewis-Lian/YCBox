using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.Space
{
    /// <summary>空间分析树上的一个节点：文件夹、文件、目录链接，或“若干小文件”的合计。</summary>
    public sealed class SpaceNode
    {
        private string _rootPath;

        public string Name { get; internal set; }

        /// <summary>完整路径。只有根节点保存路径，其余由父节点拼出来（省内存）。</summary>
        public string FullPath
        {
            get
            {
                if (Parent == null)
                    return _rootPath ?? Name;
                var parent = Parent.FullPath;
                if (IsSmallFiles)
                    return parent;
                return parent.EndsWith("\\", StringComparison.Ordinal) ? parent + Name : parent + "\\" + Name;
            }
            internal set => _rootPath = value;
        }

        public bool IsDirectory { get; internal set; }
        /// <summary>“N 个小文件”合计节点（32 位系统上为省内存才用）。</summary>
        public bool IsSmallFiles { get; internal set; }
        /// <summary>目录联接 / 符号链接：指向别处，不展开、不计大小。</summary>
        public bool IsLink { get; internal set; }
        public long Size { get; internal set; }
        public long FileCount { get; internal set; }
        public long FolderCount { get; internal set; }
        /// <summary>没有权限读取（大小不计入）。</summary>
        public bool Denied { get; internal set; }
        public DateTime Modified { get; internal set; }
        /// <summary>颜色标记：0 无，1 红，2 橙，3 绿，4 蓝。</summary>
        public int Tag { get; set; }
        public SpaceNode Parent { get; internal set; }
        /// <summary>按大小从大到小排好；文件为 null。</summary>
        public List<SpaceNode> Children { get; internal set; }

        public bool HasChildren => Children != null && Children.Count > 0;

        /// <summary>小写扩展名（含点），文件夹为空。</summary>
        public string Extension
        {
            get
            {
                if (IsDirectory || IsSmallFiles || Name == null)
                    return "";
                var dot = Name.LastIndexOf('.');
                return dot <= 0 || dot == Name.Length - 1 ? "" : Name.Substring(dot).ToLowerInvariant();
            }
        }

        public IEnumerable<SpaceNode> Ancestors()
        {
            for (var n = this; n != null; n = n.Parent)
                yield return n;
        }

        /// <summary>自己和所有下级（先序）。</summary>
        public IEnumerable<SpaceNode> Descendants()
        {
            var stack = new Stack<SpaceNode>();
            stack.Push(this);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                yield return node;
                if (node.Children == null)
                    continue;
                for (var i = node.Children.Count - 1; i >= 0; i--)
                    stack.Push(node.Children[i]);
            }
        }

        public bool IsUnder(SpaceNode ancestor)
        {
            for (var n = this; n != null; n = n.Parent)
            {
                if (n == ancestor)
                    return true;
            }
            return false;
        }
    }

    public sealed class SpaceScanProgress
    {
        public long Files { get; internal set; }
        public long Folders { get; internal set; }
        public long Bytes { get; internal set; }
        public string Current { get; internal set; }
        /// <summary>快速扫描时的进度（0~1）；普通扫描不知道总量，为 null。</summary>
        public double? Fraction { get; internal set; }
    }

    public sealed class SpaceScanResult
    {
        public SpaceNode Root { get; internal set; }
        public long Files { get; internal set; }
        public long Folders { get; internal set; }
        public int DeniedFolders { get; internal set; }
        /// <summary>跳过的项目：没有权限的文件夹、目录链接。</summary>
        public int Skipped { get; internal set; }
        /// <summary>扫描日志（最多 200 条）。</summary>
        public List<string> Log { get; internal set; } = new List<string>();
        public TimeSpan Elapsed { get; internal set; }
        /// <summary>用快速方式（直接读 NTFS 文件总表）扫描的。</summary>
        public bool UsedMft { get; internal set; }
        public string Method => UsedMft ? "快速模式（NTFS 文件总表）" : "逐个文件夹读取";
    }

    /// <summary>暂停 / 继续扫描。</summary>
    public sealed class SpacePauseGate : IDisposable
    {
        private readonly ManualResetEventSlim _open = new ManualResetEventSlim(true);

        public bool IsPaused => !_open.IsSet;
        public void Pause() => _open.Reset();
        public void Resume() => _open.Set();
        public void Wait(CancellationToken token) => _open.Wait(token);
        public void Dispose() => _open.Dispose();
    }

    public sealed class SpaceScanOptions
    {
        /// <summary>小于这个大小的文件只合计不单独保存；0 表示全部保存。</summary>
        public long SmallFileThreshold { get; set; } = SpaceScanner.DefaultSmallFileThreshold;
        /// <summary>把 NTFS 备用数据流（例如下载来源标记）也算进文件大小。</summary>
        public bool AlternateStreams { get; set; }
        /// <summary>允许快速扫描（NTFS 文件总表）。</summary>
        public bool AllowFast { get; set; } = true;
        public SpacePauseGate Pause { get; set; }
    }

    /// <summary>
    /// 扫描一个磁盘或文件夹的占用。只读取文件信息，不打开、不修改文件。
    /// 用 FindFirstFileEx（基本信息 + 大批量读取，Win7 起支持），顶层几级目录并行。
    /// 不进入目录联接/符号链接，避免重复计算；只在云端的文件（OneDrive 占位符）按 0 计。
    /// </summary>
    public static class SpaceScanner
    {
        /// <summary>64 位进程保留全部文件（筛选时能找到小文件）；32 位进程内存有限，小于 1 MB 的合计。</summary>
        public static long DefaultSmallFileThreshold => Environment.Is64BitProcess ? 0 : 1024 * 1024;

        internal const int MaxLog = 200;

        /// <summary>先试快速扫描（NTFS 文件总表），不行再逐个文件夹扫描。</summary>
        public static Task<SpaceScanResult> ScanAsync(string root, IProgress<SpaceScanProgress> progress, CancellationToken token,
            SpaceScanOptions options = null)
        {
            options = options ?? new SpaceScanOptions();
            return Task.Run(() =>
            {
                if (options.AllowFast)
                {
                    var fast = NtfsMftScanner.TryScan(root, progress, token, options);
                    if (fast != null)
                        return fast;
                }
                return Scan(root, progress, token, options);
            }, token);
        }

        /// <summary>普通扫描；smallFileThreshold 为负数时用默认值。</summary>
        public static SpaceScanResult Scan(string root, IProgress<SpaceScanProgress> progress, CancellationToken token,
            long smallFileThreshold = -1)
        {
            return Scan(root, progress, token, new SpaceScanOptions
            {
                SmallFileThreshold = smallFileThreshold < 0 ? DefaultSmallFileThreshold : smallFileThreshold,
            });
        }

        public static SpaceScanResult Scan(string root, IProgress<SpaceScanProgress> progress, CancellationToken token, SpaceScanOptions options)
        {
            // 传入 "C:\" 或完整文件夹路径；"C:" 这种不带斜杠的写法会被系统当成“C 盘当前目录”
            var full = Path.GetFullPath(root.Length == 2 && root[1] == ':' ? root + "\\" : root);
            if (full.Length > 3)
                full = full.TrimEnd('\\');
            var state = new ScanState(token, options ?? new SpaceScanOptions());
            var started = DateTime.UtcNow;

            var node = new SpaceNode
            {
                Name = full,
                FullPath = full,
                IsDirectory = true,
            };
            try
            {
                node.Modified = Directory.GetLastWriteTime(full);
            }
            catch (Exception)
            {
                // 读不到修改时间不影响扫描
            }

            using (var timer = progress == null ? null : new Timer(_ => progress.Report(state.Snapshot()), null, 200, 250))
            {
                ScanDirectory(node, full, state, depth: 0);
            }
            token.ThrowIfCancellationRequested();
            progress?.Report(state.Snapshot());

            return new SpaceScanResult
            {
                Root = node,
                Files = node.FileCount,
                Folders = node.FolderCount,
                DeniedFolders = state.Denied,
                Skipped = state.Denied + state.Links,
                Log = state.Log,
                Elapsed = DateTime.UtcNow - started,
            };
        }

        private sealed class ScanState
        {
            public ScanState(CancellationToken token, SpaceScanOptions options)
            {
                Token = token;
                Options = options;
            }

            public readonly CancellationToken Token;
            public readonly SpaceScanOptions Options;
            public long Files;
            public long Folders;
            public long Bytes;
            public int Denied;
            public int Links;
            public volatile string Current;
            public readonly List<string> Log = new List<string>();

            public void Write(string line)
            {
                lock (Log)
                {
                    if (Log.Count < MaxLog)
                        Log.Add(line);
                }
            }

            public SpaceScanProgress Snapshot() => new SpaceScanProgress
            {
                Files = Interlocked.Read(ref Files),
                Folders = Interlocked.Read(ref Folders),
                Bytes = Interlocked.Read(ref Bytes),
                Current = Options.Pause?.IsPaused == true ? "已暂停" : Current,
            };
        }

        // 顶层两级目录并行（磁盘根下的 Windows、Users、Program Files 等，以及它们的下一级）
        private const int ParallelDepth = 2;

        private static void ScanDirectory(SpaceNode dir, string dirPath, ScanState state, int depth)
        {
            state.Token.ThrowIfCancellationRequested();
            state.Options.Pause?.Wait(state.Token);
            state.Current = dirPath;
            Interlocked.Increment(ref state.Folders);

            var children = new List<SpaceNode>();
            var subdirs = new List<KeyValuePair<SpaceNode, string>>();
            long smallBytes = 0, smallCount = 0, fileCount = 0, fileBytes = 0;
            var threshold = state.Options.SmallFileThreshold;

            var pattern = LongPath(dirPath) + (dirPath.EndsWith("\\", StringComparison.Ordinal) ? "*" : "\\*");
            var handle = Native.FindFirstFileExW(pattern, Native.FindExInfoBasic, out var data, Native.FindExSearchNameMatch,
                IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (handle == Native.InvalidHandle)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != Native.ERROR_FILE_NOT_FOUND)
                {
                    dir.Denied = true;
                    Interlocked.Increment(ref state.Denied);
                    state.Write("无法读取：" + dirPath + "（" + new System.ComponentModel.Win32Exception(error).Message + "）");
                }
                dir.Children = children;
                return;
            }

            try
            {
                do
                {
                    var name = data.cFileName;
                    if (name == "." || name == "..")
                        continue;
                    var attributes = data.dwFileAttributes;
                    var modified = ToDate(data.ftLastWriteTime);
                    var path = Combine(dirPath, name);

                    if ((attributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        var sub = new SpaceNode { Name = name, IsDirectory = true, Parent = dir, Modified = modified };
                        // 目录联接、符号链接指向别处，进入就会重复计算（例如 Documents and Settings）
                        // dwReserved0 是重解析类型；OneDrive 等云文件夹也带重解析标记，但不是链接，照常扫描
                        if ((attributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0 && SpaceLinks.IsLinkTag(data.dwReserved0))
                        {
                            sub.IsLink = true;
                            sub.Children = new List<SpaceNode>();
                            children.Add(sub);
                            Interlocked.Increment(ref state.Links);
                            state.Write("目录链接，未展开：" + path);
                            continue;
                        }
                        subdirs.Add(new KeyValuePair<SpaceNode, string>(sub, path));
                        continue;
                    }

                    // 只在云端、没下载到本机的文件不占本地空间
                    long size = (attributes & Native.CloudOnlyMask) != 0 ? 0 : ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow;
                    if (state.Options.AlternateStreams && size > 0)
                        size += AlternateStreamBytes(path);
                    fileCount++;
                    fileBytes += size;
                    if (size >= threshold)
                        children.Add(new SpaceNode { Name = name, Size = size, FileCount = 1, Parent = dir, Modified = modified });
                    else
                    {
                        smallBytes += size;
                        smallCount++;
                    }
                }
                while (Native.FindNextFileW(handle, out data));
            }
            finally
            {
                Native.FindClose(handle);
            }

            Interlocked.Add(ref state.Files, fileCount);
            Interlocked.Add(ref state.Bytes, fileBytes);

            if (depth < ParallelDepth && subdirs.Count > 1)
            {
                var options = new ParallelOptions
                {
                    CancellationToken = state.Token,
                    MaxDegreeOfParallelism = Math.Max(2, Math.Min(4, Environment.ProcessorCount)),
                };
                try
                {
                    Parallel.ForEach(subdirs, options, sub => ScanDirectory(sub.Key, sub.Value, state, depth + 1));
                }
                catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
                {
                    throw new OperationCanceledException(state.Token);
                }
            }
            else
            {
                foreach (var sub in subdirs)
                    ScanDirectory(sub.Key, sub.Value, state, depth + 1);
            }

            children.AddRange(subdirs.Select(s => s.Key));
            if (smallCount > 0)
            {
                children.Add(new SpaceNode
                {
                    Name = smallCount + " 个小文件",
                    IsSmallFiles = true,
                    Size = smallBytes,
                    FileCount = smallCount,
                    Parent = dir,
                });
            }

            Finish(dir, children);
        }

        /// <summary>挂上子项，按大小排序并汇总。</summary>
        internal static void Finish(SpaceNode dir, List<SpaceNode> children)
        {
            children.Sort((a, b) => b.Size.CompareTo(a.Size));
            dir.Children = children;
            long size = 0, files = 0, folders = 0;
            foreach (var c in children)
            {
                size += c.Size;
                files += c.FileCount;
                if (c.IsDirectory)
                    folders += 1 + c.FolderCount;
            }
            dir.Size = size;
            dir.FileCount = files;
            dir.FolderCount = folders;
        }

        /// <summary>整棵树里最大的文件（只含单独保存的文件）。</summary>
        public static List<SpaceNode> LargestFiles(SpaceNode root, int count)
        {
            var files = new List<SpaceNode>();
            foreach (var node in root.Descendants())
            {
                if (!node.IsDirectory && !node.IsSmallFiles)
                    files.Add(node);
            }
            return files.OrderByDescending(f => f.Size).Take(count).ToList();
        }

        private static long AlternateStreamBytes(string path)
        {
            long total = 0;
            var handle = Native.FindFirstStreamW(LongPath(path), 0, out var stream, 0);
            if (handle == Native.InvalidHandle)
                return 0;
            try
            {
                do
                {
                    if (!string.Equals(stream.cStreamName, "::$DATA", StringComparison.Ordinal))
                        total += stream.StreamSize;
                }
                while (Native.FindNextStreamW(handle, out stream));
            }
            finally
            {
                Native.FindClose(handle);
            }
            return total;
        }

        private static DateTime ToDate(System.Runtime.InteropServices.ComTypes.FILETIME time)
        {
            var ticks = ((long)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
            try
            {
                return ticks <= 0 ? DateTime.MinValue : DateTime.FromFileTime(ticks);
            }
            catch (ArgumentOutOfRangeException)
            {
                return DateTime.MinValue;
            }
        }

        private static string Combine(string dir, string name) =>
            dir.EndsWith("\\", StringComparison.Ordinal) ? dir + name : dir + "\\" + name;

        /// <summary>加 \\?\ 前缀，支持超过 260 个字符的路径。</summary>
        internal static string LongPath(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        private static class Native
        {
            public static readonly IntPtr InvalidHandle = new IntPtr(-1);
            public const int FindExInfoBasic = 1;
            public const int FindExSearchNameMatch = 0;
            public const int FIND_FIRST_EX_LARGE_FETCH = 2;
            public const int ERROR_FILE_NOT_FOUND = 2;
            public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
            public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
            // FILE_ATTRIBUTE_OFFLINE | RECALL_ON_OPEN | RECALL_ON_DATA_ACCESS
            public const uint CloudOnlyMask = 0x1000 | 0x40000 | 0x400000;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct WIN32_FIND_DATAW
            {
                public uint dwFileAttributes;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
                public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
                public uint nFileSizeHigh;
                public uint nFileSizeLow;
                public uint dwReserved0;
                public uint dwReserved1;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
            }

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct WIN32_FIND_STREAM_DATA
            {
                public long StreamSize;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)] public string cStreamName;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr FindFirstFileExW(string fileName, int infoLevel, out WIN32_FIND_DATAW data,
                int searchOp, IntPtr searchFilter, int additionalFlags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool FindNextFileW(IntPtr handle, out WIN32_FIND_DATAW data);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr FindFirstStreamW(string fileName, int infoLevel, out WIN32_FIND_STREAM_DATA data, int flags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool FindNextStreamW(IntPtr handle, out WIN32_FIND_STREAM_DATA data);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool FindClose(IntPtr handle);
        }
    }
}
