using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace YCBox.Core.Space
{
    /// <summary>
    /// 快速扫描：直接读取 NTFS 的主文件表（$MFT）。
    /// NTFS 把每个文件的名字、所在文件夹和大小都记在 $MFT 里，顺序读一遍这张表，
    /// 比逐个文件夹询问系统快一个数量级。只读，需要管理员权限；不是 NTFS 或读不了时返回 null，由调用方改用普通扫描。
    /// 硬链接（同一个文件有多个名字，例如 WinSxS 和 System32）只算一次，和磁盘实际占用一致。
    /// </summary>
    public static class NtfsMftScanner
    {
        private const int RootRecord = 5;
        private const uint CloudOnlyMask = 0x1000 | 0x40000 | 0x400000;

        public static SpaceScanResult TryScan(string folder, IProgress<SpaceScanProgress> progress, CancellationToken token,
            SpaceScanOptions options = null)
        {
            options = options ?? new SpaceScanOptions();
            string root;
            try
            {
                folder = Path.GetFullPath(folder.Length == 2 && folder[1] == ':' ? folder + "\\" : folder);
                root = Path.GetPathRoot(folder);
                if (root == null || root.Length != 3 || root[1] != ':')
                    return null; // 只支持本机盘符
                var drive = new DriveInfo(root);
                if (!drive.IsReady || !string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                    return null;
            }
            catch (Exception)
            {
                return null;
            }

            var started = DateTime.UtcNow;
            MftTable table;
            try
            {
                table = ReadTable(root.Substring(0, 2), progress, token, options);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return null; // 没有权限、格式意外等：改用普通扫描
            }
            if (table == null)
                return null;

            token.ThrowIfCancellationRequested();
            var start = FindRecord(table, root, folder);
            if (start < 0)
                return null;

            var log = new List<string>();
            var links = 0;
            var displayPath = start == RootRecord ? root : folder.TrimEnd('\\');
            var node = Build(table, start, displayPath, options.SmallFileThreshold, token, log, ref links);
            if (start == RootRecord)
                node.Name = root.TrimEnd('\\');
            return new SpaceScanResult
            {
                Root = node,
                Files = node.FileCount,
                Folders = node.FolderCount,
                Skipped = links,
                Log = log,
                Elapsed = DateTime.UtcNow - started,
                UsedMft = true,
            };
        }

        // ---- 读取 $MFT ----

        /// <summary>按记录号索引的文件表。</summary>
        internal sealed class MftTable
        {
            public int Count;
            public int[] Parent;
            public long[] Size;
            /// <summary>备用数据流的大小（选项打开时才统计）。</summary>
            public long[] Streams;
            public long[] Modified;
            /// <summary>重解析类型（目录联接、符号链接等）；0 表示没有。</summary>
            public uint[] ReparseTag;
            public bool CountStreams;
            public uint[] Attributes;
            public string[] Name;
            /// <summary>bit0 使用中的基本记录；bit1 文件夹。</summary>
            public byte[] Flags;
            public int[] FirstChild;
            public int[] NextSibling;

            public bool IsBase(int r) => (Flags[r] & 1) != 0;
            public bool IsDir(int r) => (Flags[r] & 2) != 0;
        }

        private static MftTable ReadTable(string driveLetter, IProgress<SpaceScanProgress> progress, CancellationToken token, SpaceScanOptions options)
        {
            using (var volume = Native.CreateFileW(@"\\.\" + driveLetter, Native.GENERIC_READ,
                       Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (volume.IsInvalid)
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                var data = new Native.NTFS_VOLUME_DATA_BUFFER();
                if (!Native.DeviceIoControl(volume, Native.FSCTL_GET_NTFS_VOLUME_DATA, IntPtr.Zero, 0, out data,
                        Marshal.SizeOf(typeof(Native.NTFS_VOLUME_DATA_BUFFER)), out _, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                var recordSize = (int)data.BytesPerFileRecordSegment;
                var cluster = (long)data.BytesPerCluster;
                var sector = (int)Math.Max(512, data.BytesPerSector);
                if (recordSize < 256 || recordSize > 64 * 1024 || cluster <= 0)
                    return null;

                // 第 0 号记录就是 $MFT 自己，从它的 $DATA 得到整张表在磁盘上的位置
                var first = new byte[Align(recordSize, sector)];
                ReadAt(volume, data.MftStartLcn * cluster, first, first.Length);
                if (!Fixup(first, 0, recordSize))
                    return null;
                var runs = MftRuns(first, recordSize);
                if (runs == null)
                    return null;

                var totalBytes = data.MftValidDataLength;
                long runBytes = 0;
                foreach (var run in runs)
                    runBytes += run.Clusters * cluster;
                if (runBytes < totalBytes)
                    return null; // $MFT 碎片太多、位置记在别的记录里：少见，交给普通扫描

                var count = (int)Math.Min(int.MaxValue - 1, totalBytes / recordSize);
                var table = new MftTable
                {
                    Count = count,
                    Parent = new int[count],
                    Size = new long[count],
                    Streams = new long[count],
                    Modified = new long[count],
                    ReparseTag = new uint[count],
                    CountStreams = options.AlternateStreams,
                    Attributes = new uint[count],
                    Name = new string[count],
                    Flags = new byte[count],
                };

                const int chunkBytes = 4 * 1024 * 1024;
                var chunk = new byte[chunkBytes];
                var work = new byte[chunkBytes + recordSize];
                var filled = 0;
                var record = 0;
                var lastReport = DateTime.UtcNow;

                foreach (var run in runs)
                {
                    var remaining = run.Clusters * cluster;
                    var position = run.Lcn * cluster;
                    while (remaining > 0 && record < count)
                    {
                        token.ThrowIfCancellationRequested();
                        if (options.Pause?.IsPaused == true)
                        {
                            progress?.Report(new SpaceScanProgress { Files = record, Current = "已暂停", Fraction = (double)record / Math.Max(1, count) });
                            options.Pause.Wait(token);
                        }
                        var take = (int)Math.Min(chunkBytes, remaining);
                        if (run.Sparse)
                            Array.Clear(work, filled, take);
                        else
                        {
                            ReadAt(volume, position, chunk, take);
                            Buffer.BlockCopy(chunk, 0, work, filled, take);
                        }
                        filled += take;
                        position += take;
                        remaining -= take;

                        var offset = 0;
                        while (filled - offset >= recordSize && record < count)
                        {
                            ParseRecord(work, offset, recordSize, record, table);
                            offset += recordSize;
                            record++;
                        }
                        // 跨越两段的半条记录留到下一轮
                        if (offset < filled)
                            Buffer.BlockCopy(work, offset, work, 0, filled - offset);
                        filled -= offset;

                        if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 200)
                        {
                            lastReport = DateTime.UtcNow;
                            progress.Report(new SpaceScanProgress
                            {
                                Files = record,
                                Bytes = 0,
                                Current = "正在读取文件总表 " + (record * 100L / Math.Max(1, count)) + "%",
                                Fraction = (double)record / Math.Max(1, count),
                            });
                        }
                    }
                }

                if (!table.IsDir(RootRecord))
                    return null;
                Link(table);
                return table;
            }
        }

        private struct Run
        {
            public long Lcn;
            public long Clusters;
            public bool Sparse;
        }

        /// <summary>解析 $MFT 记录里未命名 $DATA 的数据运行表。</summary>
        private static List<Run> MftRuns(byte[] rec, int recordSize)
        {
            var off = U16(rec, 0x14);
            while (off + 16 <= recordSize)
            {
                var type = U32(rec, off);
                if (type == 0xFFFFFFFF || type == 0)
                    break;
                var len = (int)U32(rec, off + 4);
                if (len <= 0 || off + len > recordSize)
                    break;
                if (type == 0x80 && rec[off + 8] != 0 && rec[off + 9] == 0 && I64(rec, off + 0x10) == 0)
                {
                    var runs = new List<Run>();
                    var p = off + U16(rec, off + 0x20);
                    long lcn = 0;
                    while (p < off + len && rec[p] != 0)
                    {
                        var header = rec[p];
                        var lenBytes = header & 0x0F;
                        var offBytes = header >> 4;
                        p++;
                        if (lenBytes == 0 || lenBytes > 8 || offBytes > 8 || p + lenBytes + offBytes > off + len)
                            return null;
                        long clusters = 0;
                        for (var i = 0; i < lenBytes; i++)
                            clusters |= (long)rec[p + i] << (8 * i);
                        p += lenBytes;
                        if (offBytes == 0)
                        {
                            runs.Add(new Run { Clusters = clusters, Sparse = true });
                            continue;
                        }
                        long delta = 0;
                        for (var i = 0; i < offBytes; i++)
                            delta |= (long)rec[p + i] << (8 * i);
                        // 有符号数：最高字节的最高位是符号
                        if ((rec[p + offBytes - 1] & 0x80) != 0)
                            delta |= -1L << (8 * offBytes);
                        p += offBytes;
                        lcn += delta;
                        runs.Add(new Run { Lcn = lcn, Clusters = clusters });
                    }
                    return runs;
                }
                off += len;
            }
            return null;
        }

        /// <summary>每个扇区末尾两字节在磁盘上被换成了校验号，校验并还原。</summary>
        internal static bool Fixup(byte[] buf, int start, int recordSize)
        {
            if (U32(buf, start) != 0x454C4946) // "FILE"
                return false;
            var usaOffset = U16(buf, start + 4);
            var usaCount = U16(buf, start + 6);
            if (usaCount < 2 || usaOffset + usaCount * 2 > recordSize)
                return false;
            var stride = recordSize / (usaCount - 1);
            if (stride < 256)
                return false;
            var usn = U16(buf, start + usaOffset);
            for (var i = 1; i < usaCount; i++)
            {
                var pos = start + i * stride - 2;
                if (U16(buf, pos) != usn)
                    return false;
                buf[pos] = buf[start + usaOffset + i * 2];
                buf[pos + 1] = buf[start + usaOffset + i * 2 + 1];
            }
            return true;
        }

        internal static void ParseRecord(byte[] buf, int start, int recordSize, int index, MftTable table)
        {
            if (!Fixup(buf, start, recordSize))
                return;
            var flags = U16(buf, start + 0x16);
            if ((flags & 1) == 0)
                return; // 已删除的记录
            var baseRef = (long)(U64(buf, start + 0x20) & 0xFFFFFFFFFFFF);
            // 扩展记录（文件属性太多时用）里的属性归到它的基本记录
            var target = baseRef != 0 ? baseRef : index;
            if (target < 0 || target >= table.Count)
                return;
            var t = (int)target;
            if (baseRef == 0)
                table.Flags[t] = (byte)(1 | ((flags & 2) != 0 ? 2 : 0));

            var off = start + U16(buf, start + 0x14);
            var end = start + recordSize;
            while (off + 16 <= end)
            {
                var type = U32(buf, off);
                if (type == 0xFFFFFFFF || type == 0)
                    break;
                var len = (int)U32(buf, off + 4);
                if (len < 16 || off + len > end)
                    break;
                var resident = buf[off + 8] == 0;
                var nameLength = buf[off + 9];

                if (type == 0x10 && resident)
                {
                    // $STANDARD_INFORMATION：文件属性（判断是否只在云端）
                    var v = off + U16(buf, off + 0x14);
                    if (v + 0x24 <= off + len)
                    {
                        table.Attributes[t] = U32(buf, v + 0x20);
                        if (table.Modified != null)
                            table.Modified[t] = I64(buf, v + 0x08);
                    }
                }
                else if (type == 0x30 && resident)
                {
                    // $FILE_NAME：名字和所在文件夹。跳过 8.3 短名；硬链接只取第一个名字
                    var v = off + U16(buf, off + 0x14);
                    if (v + 0x42 <= off + len)
                    {
                        var length = buf[v + 0x40];
                        var space = buf[v + 0x41];
                        if (space != 2 && table.Name[t] == null && v + 0x42 + length * 2 <= off + len)
                        {
                            table.Name[t] = Encoding.Unicode.GetString(buf, v + 0x42, length * 2);
                            table.Parent[t] = (int)Math.Min(int.MaxValue, (long)(U64(buf, v) & 0xFFFFFFFFFFFF));
                        }
                    }
                }
                else if (type == 0xC0 && resident && table.ReparseTag != null)
                {
                    // $REPARSE_POINT：前 4 字节是类型
                    var v = off + U16(buf, off + 0x14);
                    if (v + 4 <= off + len)
                        table.ReparseTag[t] = U32(buf, v);
                }
                else if (type == 0x80)
                {
                    long size = -1;
                    if (resident)
                        size = U32(buf, off + 0x10);
                    else if (I64(buf, off + 0x10) == 0)
                        size = I64(buf, off + 0x30);
                    if (size >= 0)
                    {
                        if (nameLength == 0)
                            table.Size[t] = size; // 未命名的 $DATA：文件内容
                        else if (table.CountStreams && table.Streams != null && off + U16(buf, off + 0x0A) + 2 <= off + len
                                 && !(buf[off + U16(buf, off + 0x0A)] == (byte)'$' && buf[off + U16(buf, off + 0x0A) + 1] == 0))
                            table.Streams[t] += size; // 备用数据流（跳过 NTFS 自己以 $ 开头的流）
                    }
                }
                off += len;
            }
        }

        /// <summary>按父文件夹串起子项链表。</summary>
        private static void Link(MftTable table)
        {
            var n = table.Count;
            table.FirstChild = new int[n];
            table.NextSibling = new int[n];
            for (var i = 0; i < n; i++)
                table.FirstChild[i] = -1;
            for (var r = n - 1; r >= 0; r--)
            {
                if (r == RootRecord || !table.IsBase(r) || table.Name[r] == null)
                    continue;
                var p = table.Parent[r];
                if (p < 0 || p >= n || p == r || !table.IsBase(p) || !table.IsDir(p))
                    continue;
                table.NextSibling[r] = table.FirstChild[p];
                table.FirstChild[p] = r;
            }
        }

        private static int FindRecord(MftTable table, string root, string folder)
        {
            var relative = folder.Substring(root.Length).TrimEnd('\\');
            var r = RootRecord;
            if (relative.Length == 0)
                return r;
            foreach (var part in relative.Split('\\'))
            {
                var found = -1;
                for (var c = table.FirstChild[r]; c >= 0; c = table.NextSibling[c])
                {
                    if (string.Equals(table.Name[c], part, StringComparison.OrdinalIgnoreCase))
                    {
                        found = c;
                        break;
                    }
                }
                if (found < 0 || !table.IsDir(found))
                    return -1;
                r = found;
            }
            return r;
        }

        // ---- 组装成和普通扫描一样的树 ----

        private static SpaceNode Build(MftTable table, int start, string path, long threshold, CancellationToken token,
            List<string> log, ref int links)
        {
            var root = new SpaceNode { Name = path, FullPath = path, IsDirectory = true, Children = new List<SpaceNode>(), Modified = Date(table, start) };
            var order = new List<KeyValuePair<SpaceNode, long[]>>(); // 文件夹 + 它的小文件合计（大小、个数）
            var stack = new Stack<KeyValuePair<int, SpaceNode>>();
            stack.Push(new KeyValuePair<int, SpaceNode>(start, root));
            var visited = 0;

            while (stack.Count > 0)
            {
                var item = stack.Pop();
                var dir = item.Value;
                var small = new long[2];
                order.Add(new KeyValuePair<SpaceNode, long[]>(dir, small));
                if ((++visited & 0x3FF) == 0)
                    token.ThrowIfCancellationRequested();

                for (var c = table.FirstChild[item.Key]; c >= 0; c = table.NextSibling[c])
                {
                    var name = table.Name[c];
                    var modified = Date(table, c);
                    if (table.IsDir(c))
                    {
                        var sub = new SpaceNode { Name = name, IsDirectory = true, Parent = dir, Children = new List<SpaceNode>(), Modified = modified };
                        dir.Children.Add(sub);
                        if ((table.Attributes[c] & ReparsePoint) != 0 && SpaceLinks.IsLinkTag(table.ReparseTag?[c] ?? 0))
                        {
                            // 目录联接 / 符号链接：在文件总表里没有子项，标出来即可
                            sub.IsLink = true;
                            links++;
                            if (log.Count < SpaceScanner.MaxLog)
                                log.Add("目录链接，未展开：" + sub.FullPath);
                            continue;
                        }
                        stack.Push(new KeyValuePair<int, SpaceNode>(c, sub));
                        continue;
                    }
                    var size = (table.Attributes[c] & CloudOnlyMask) != 0 ? 0 : table.Size[c] + (table.Streams?[c] ?? 0);
                    if (size >= threshold)
                        dir.Children.Add(new SpaceNode { Name = name, Size = size, FileCount = 1, Parent = dir, Modified = modified });
                    else
                    {
                        small[0] += size;
                        small[1]++;
                    }
                }
            }

            // 倒序处理：子文件夹总在父文件夹之前算完
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var dir = order[i].Key;
                var small = order[i].Value;
                if (small[1] > 0)
                {
                    dir.Children.Add(new SpaceNode
                    {
                        Name = small[1] + " 个小文件",
                        IsSmallFiles = true,
                        Size = small[0],
                        FileCount = small[1],
                        Parent = dir,
                    });
                }
                SpaceScanner.Finish(dir, dir.Children);
            }
            return root;
        }

        private const uint ReparsePoint = 0x400;

        private static DateTime Date(MftTable table, int record)
        {
            var ticks = table.Modified?[record] ?? 0;
            try
            {
                return ticks <= 0 ? DateTime.MinValue : DateTime.FromFileTime(ticks);
            }
            catch (ArgumentOutOfRangeException)
            {
                return DateTime.MinValue;
            }
        }

        // ---- 工具 ----

        private static int Align(int value, int to) => (value + to - 1) / to * to;

        private static void ReadAt(SafeFileHandle handle, long position, byte[] buffer, int count)
        {
            if (!Native.SetFilePointerEx(handle, position, out _, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!Native.ReadFile(handle, buffer, count, out var read, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (read != count)
                throw new IOException("读取文件总表时数据不完整。");
        }

        private static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        private static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        private static ulong U64(byte[] b, int o) => U32(b, o) | ((ulong)U32(b, o + 4) << 32);
        private static long I64(byte[] b, int o) => (long)U64(b, o);

        private static class Native
        {
            public const uint GENERIC_READ = 0x80000000;
            public const uint FILE_SHARE_READ = 1;
            public const uint FILE_SHARE_WRITE = 2;
            public const uint FILE_SHARE_DELETE = 4;
            public const uint OPEN_EXISTING = 3;
            public const uint FSCTL_GET_NTFS_VOLUME_DATA = 0x00090064;

            [StructLayout(LayoutKind.Sequential)]
            public struct NTFS_VOLUME_DATA_BUFFER
            {
                public long VolumeSerialNumber;
                public long NumberSectors;
                public long TotalClusters;
                public long FreeClusters;
                public long TotalReserved;
                public uint BytesPerSector;
                public uint BytesPerCluster;
                public uint BytesPerFileRecordSegment;
                public uint ClustersPerFileRecordSegment;
                public long MftValidDataLength;
                public long MftStartLcn;
                public long Mft2StartLcn;
                public long MftZoneStart;
                public long MftZoneEnd;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation,
                uint flags, IntPtr template);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize,
                out NTFS_VOLUME_DATA_BUFFER outBuffer, int outSize, out int returned, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool SetFilePointerEx(SafeFileHandle file, long distance, out long newPosition, uint method);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool ReadFile(SafeFileHandle file, byte[] buffer, int count, out int read, IntPtr overlapped);
        }
    }
}
