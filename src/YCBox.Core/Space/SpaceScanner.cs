using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.Space
{
    /// <summary>空间分析树上的一个节点：文件夹、文件，或“若干小文件”的合计。</summary>
    public sealed class SpaceNode
    {
        public string Name { get; internal set; }
        public string FullPath { get; internal set; }
        public bool IsDirectory { get; internal set; }
        /// <summary>“N 个小文件”合计节点（小文件不逐个保存，省内存）。</summary>
        public bool IsSmallFiles { get; internal set; }
        public long Size { get; internal set; }
        public long FileCount { get; internal set; }
        /// <summary>没有权限读取（大小不计入）。</summary>
        public bool Denied { get; internal set; }
        public SpaceNode Parent { get; internal set; }
        /// <summary>按大小从大到小排好；文件为 null。</summary>
        public List<SpaceNode> Children { get; internal set; }

        public bool HasChildren => Children != null && Children.Count > 0;

        public IEnumerable<SpaceNode> Ancestors()
        {
            for (var n = this; n != null; n = n.Parent)
                yield return n;
        }
    }

    public sealed class SpaceScanProgress
    {
        public long Files { get; internal set; }
        public long Bytes { get; internal set; }
        public string Current { get; internal set; }
        /// <summary>快速扫描时的进度（0~1）；普通扫描不知道总量，为 null。</summary>
        public double? Fraction { get; internal set; }
    }

    public sealed class SpaceScanResult
    {
        public SpaceNode Root { get; internal set; }
        public long Files { get; internal set; }
        public int DeniedFolders { get; internal set; }
        public TimeSpan Elapsed { get; internal set; }
        /// <summary>用快速方式（直接读 NTFS 文件总表）扫描的。</summary>
        public bool UsedMft { get; internal set; }
    }

    /// <summary>
    /// 扫描一个磁盘或文件夹的占用。只读取文件信息，不打开、不修改文件。
    /// 用 FindFirstFileEx（基本信息 + 大批量读取，Win7 起支持），顶层几级目录并行。
    /// 不进入目录联接/符号链接，避免重复计算；只在云端的文件（OneDrive 占位符）按 0 计。
    /// </summary>
    public static class SpaceScanner
    {
        /// <summary>小于这个大小的文件只合计，不单独保存。</summary>
        public const long DefaultSmallFileThreshold = 1024 * 1024;

        /// <summary>先试快速扫描（NTFS 文件总表），不行再逐个文件夹扫描。</summary>
        public static Task<SpaceScanResult> ScanAsync(string root, IProgress<SpaceScanProgress> progress, CancellationToken token,
            long smallFileThreshold = DefaultSmallFileThreshold, bool allowFast = true)
        {
            return Task.Run(() =>
            {
                if (allowFast)
                {
                    var fast = NtfsMftScanner.TryScan(root, progress, token, smallFileThreshold);
                    if (fast != null)
                        return fast;
                }
                return Scan(root, progress, token, smallFileThreshold);
            }, token);
        }

        public static SpaceScanResult Scan(string root, IProgress<SpaceScanProgress> progress, CancellationToken token,
            long smallFileThreshold = DefaultSmallFileThreshold)
        {
            // 传入 "C:\\" 或完整文件夹路径；"C:" 这种不带斜杠的写法会被系统当成“C 盘当前目录”
            var full = Path.GetFullPath(root.Length == 2 && root[1] == ':' ? root + "\\" : root);
            var state = new ScanState(token, smallFileThreshold);
            var started = DateTime.UtcNow;

            var node = new SpaceNode
            {
                Name = full,
                FullPath = full,
                IsDirectory = true,
            };

            using (var timer = progress == null ? null : new Timer(_ => progress.Report(state.Snapshot()), null, 200, 250))
            {
                ScanDirectory(node, state, depth: 0);
            }
            token.ThrowIfCancellationRequested();
            progress?.Report(state.Snapshot());

            return new SpaceScanResult
            {
                Root = node,
                Files = Interlocked.Read(ref state.Files),
                DeniedFolders = state.Denied,
                Elapsed = DateTime.UtcNow - started,
            };
        }

        private sealed class ScanState
        {
            public ScanState(CancellationToken token, long threshold)
            {
                Token = token;
                Threshold = threshold;
            }

            public readonly CancellationToken Token;
            public readonly long Threshold;
            public long Files;
            public long Bytes;
            public int Denied;
            public volatile string Current;

            public SpaceScanProgress Snapshot() => new SpaceScanProgress
            {
                Files = Interlocked.Read(ref Files),
                Bytes = Interlocked.Read(ref Bytes),
                Current = Current,
            };
        }

        // 顶层两级目录并行（磁盘根下的 Windows、Users、Program Files 等，以及它们的下一级）
        private const int ParallelDepth = 2;

        private static void ScanDirectory(SpaceNode dir, ScanState state, int depth)
        {
            state.Token.ThrowIfCancellationRequested();
            state.Current = dir.FullPath;

            var children = new List<SpaceNode>();
            var subdirs = new List<SpaceNode>();
            long smallBytes = 0, smallCount = 0, fileCount = 0, fileBytes = 0;

            var pattern = LongPath(dir.FullPath) + (dir.FullPath.EndsWith("\\", StringComparison.Ordinal) ? "*" : "\\*");
            var handle = Native.FindFirstFileExW(pattern, Native.FindExInfoBasic, out var data, Native.FindExSearchNameMatch,
                IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (handle == Native.InvalidHandle)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != Native.ERROR_FILE_NOT_FOUND)
                {
                    dir.Denied = true;
                    Interlocked.Increment(ref state.Denied);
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
                    var path = Combine(dir.FullPath, name);

                    if ((attributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        // 目录联接、符号链接指向别处，进入就会重复计算（例如 Documents and Settings）
                        if ((attributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                            continue;
                        subdirs.Add(new SpaceNode { Name = name, FullPath = path, IsDirectory = true, Parent = dir });
                        continue;
                    }

                    // 只在云端、没下载到本机的文件不占本地空间
                    long size = (attributes & Native.CloudOnlyMask) != 0 ? 0 : ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow;
                    fileCount++;
                    fileBytes += size;
                    if (size >= state.Threshold)
                        children.Add(new SpaceNode { Name = name, FullPath = path, Size = size, FileCount = 1, Parent = dir });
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
                    Parallel.ForEach(subdirs, options, sub => ScanDirectory(sub, state, depth + 1));
                }
                catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
                {
                    throw new OperationCanceledException(state.Token);
                }
            }
            else
            {
                foreach (var sub in subdirs)
                    ScanDirectory(sub, state, depth + 1);
            }

            children.AddRange(subdirs);
            if (smallCount > 0)
            {
                children.Add(new SpaceNode
                {
                    Name = smallCount + " 个小文件",
                    FullPath = dir.FullPath,
                    IsSmallFiles = true,
                    Size = smallBytes,
                    FileCount = smallCount,
                    Parent = dir,
                });
            }

            children.Sort((a, b) => b.Size.CompareTo(a.Size));
            dir.Children = children;
            dir.Size = children.Sum(c => c.Size);
            dir.FileCount = children.Sum(c => c.FileCount);
        }

        /// <summary>整棵树里最大的文件（只含单独保存的文件，即不小于阈值的）。</summary>
        public static List<SpaceNode> LargestFiles(SpaceNode root, int count)
        {
            var files = new List<SpaceNode>();
            var stack = new Stack<SpaceNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node.Children == null)
                {
                    if (!node.IsDirectory && !node.IsSmallFiles)
                        files.Add(node);
                    continue;
                }
                foreach (var child in node.Children)
                    stack.Push(child);
            }
            return files.OrderByDescending(f => f.Size).Take(count).ToList();
        }

        private static string Combine(string dir, string name) =>
            dir.EndsWith("\\", StringComparison.Ordinal) ? dir + name : dir + "\\" + name;

        /// <summary>加 \\?\ 前缀，支持超过 260 个字符的路径。</summary>
        private static string LongPath(string path)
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

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr FindFirstFileExW(string fileName, int infoLevel, out WIN32_FIND_DATAW data,
                int searchOp, IntPtr searchFilter, int additionalFlags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool FindNextFileW(IntPtr handle, out WIN32_FIND_DATAW data);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool FindClose(IntPtr handle);
        }
    }
}
