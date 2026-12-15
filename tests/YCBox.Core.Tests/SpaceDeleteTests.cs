using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Xunit;
using YCBox.Core.Space;

namespace YCBox.Core.Tests
{
    public class SpaceDeleteTests
    {
        public SpaceDeleteTests()
        {
            SpaceProtection.SystemRoot = @"C:\";
        }

        [Theory]
        [InlineData(@"C:\")]
        [InlineData(@"D:\")]
        [InlineData(@"C:\Windows")]
        [InlineData(@"C:\Windows\Temp\abc.log")]
        [InlineData(@"C:\Program Files\Foo")]
        [InlineData(@"C:\Program Files (x86)")]
        [InlineData(@"C:\ProgramData")]
        [InlineData(@"C:\ProgramData\Package Cache\{123}")]
        [InlineData(@"C:\Users")]
        [InlineData(@"C:\Users\Lewis")]
        [InlineData(@"C:\Users\Lewis\AppData")]
        [InlineData(@"C:\Users\Lewis\AppData\Local")]
        [InlineData(@"C:\Users\Lewis\Downloads")]
        [InlineData(@"C:\Users\Lewis\Desktop")]
        [InlineData(@"C:\pagefile.sys")]
        [InlineData(@"C:\hiberfil.sys")]
        [InlineData(@"C:\$MFT")]
        [InlineData(@"C:\System Volume Information")]
        [InlineData(@"D:\$Recycle.Bin\S-1-5")]
        [InlineData(@"C:\Windows.old")]
        public void Protection_BlocksSystemAndUserRoots(string path)
        {
            Assert.NotNull(SpaceProtection.BlockReason(path));
        }

        [Theory]
        [InlineData(@"C:\Users\Lewis\Downloads\Windows11.iso")]
        [InlineData(@"C:\Users\Lewis\AppData\Local\JianyingPro")]
        [InlineData(@"C:\Users\Lewis\Documents\WeChat Files")]
        [InlineData(@"C:\Games")]
        [InlineData(@"D:\Movies")]
        [InlineData(@"D:\Windows")] // 别的盘上同名文件夹不是系统
        public void Protection_AllowsOrdinaryFiles(string path)
        {
            SpaceProtection.AppDirectory = @"E:\YCBox\";
            Assert.Null(SpaceProtection.BlockReason(path));
        }

        [Fact]
        public void Protection_BlocksOwnFolder()
        {
            SpaceProtection.AppDirectory = @"D:\Tools\YCBox\";
            Assert.NotNull(SpaceProtection.BlockReason(@"D:\Tools"));
            Assert.NotNull(SpaceProtection.BlockReason(@"D:\Tools\YCBox"));
            Assert.Null(SpaceProtection.BlockReason(@"D:\Tools\Other"));
        }

        private static SpaceNode Dir(string name, params SpaceNode[] children)
        {
            var node = new SpaceNode { Name = name, IsDirectory = true, Children = children.ToList() };
            foreach (var c in children)
                c.Parent = node;
            node.Size = children.Sum(c => c.Size);
            node.FileCount = children.Sum(c => c.FileCount);
            return node;
        }

        private static SpaceNode FileNode(string name, long size) => new SpaceNode { Name = name, Size = size, FileCount = 1 };

        [Fact]
        public void Tree_ReplaceUpdatesAncestors()
        {
            var big = FileNode("big.iso", 700);
            var inner = Dir("inner", big, FileNode("a", 100));
            var root = Dir("root", inner, FileNode("b", 500));
            root.FullPath = @"X:\root";
            inner.FullPath = @"X:\root\inner";

            SpaceTree.Replace(big, null);
            Assert.Equal(100, inner.Size);
            Assert.Equal(600, root.Size);
            Assert.Equal(2, root.FileCount);
            Assert.Equal("b", root.Children[0].Name); // 重新排序

            var rescanned = Dir("ignored", FileNode("a", 40));
            SpaceTree.Replace(inner, rescanned);
            Assert.Equal(540, root.Size);
            Assert.Equal("inner", rescanned.Name);
            Assert.Same(root, rescanned.Parent);
            Assert.Same(rescanned, SpaceTree.Find(root, @"X:\root\INNER"));
        }

        [Fact]
        public void DeletePermanently_RemovesTreeAndReadOnlyFiles()
        {
            using (var temp = new TempDirectory())
            {
                var target = Path.Combine(temp.Path, "junk");
                temp.CreateFile(@"junk\a.bin", 1000);
                var ro = temp.CreateFile(@"junk\sub\readonly.txt", 10);
                File.SetAttributes(ro, FileAttributes.ReadOnly | FileAttributes.Hidden);

                var result = SpaceDeleter.DeleteAsync(target, toRecycleBin: false).Result;

                Assert.True(result.Completed);
                Assert.Equal(0, result.Failed);
                Assert.False(Directory.Exists(target));
            }
        }

        [Fact]
        public void DeletePermanently_DoesNotFollowJunctions()
        {
            using (var temp = new TempDirectory())
            {
                var outside = temp.CreateFile(@"keep\important.txt", 10);
                var target = Path.Combine(temp.Path, "junk");
                Directory.CreateDirectory(target);
                var link = Path.Combine(target, "link");
                var mklink = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + Path.Combine(temp.Path, "keep") + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
                mklink.WaitForExit();
                Assert.True(Directory.Exists(link));

                var result = SpaceDeleter.DeleteAsync(target, toRecycleBin: false).Result;

                Assert.True(result.Completed);
                Assert.True(File.Exists(outside)); // 链接指向的文件还在
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task DeleteAsync_RefusesProtectedPaths()
        {
            SpaceProtection.SystemRoot = Path.GetPathRoot(Environment.SystemDirectory);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            await Assert.ThrowsAsync<InvalidOperationException>(() => SpaceDeleter.DeleteAsync(windows, toRecycleBin: false));
            Assert.True(Directory.Exists(windows));
        }
    }

    public class NtfsMftTests
    {
        /// <summary>按 NTFS 格式拼一条 1024 字节的文件记录：一个 $FILE_NAME 和一个非常驻 $DATA。</summary>
        private static byte[] Record(string name, long parent, long size, bool directory, ushort usn = 7)
        {
            var b = new byte[1024];
            Encoding.ASCII.GetBytes("FILE").CopyTo(b, 0);
            W16(b, 0x04, 0x30); // 更新序列数组位置
            W16(b, 0x06, 3);    // 1 个校验号 + 2 个扇区
            W16(b, 0x14, 0x38); // 第一个属性
            W16(b, 0x16, (ushort)(directory ? 3 : 1));
            var off = 0x38;

            // $FILE_NAME（常驻）
            var nameBytes = Encoding.Unicode.GetBytes(name);
            var valueLength = 0x42 + nameBytes.Length;
            var fnLength = (0x18 + valueLength + 7) / 8 * 8;
            W32(b, off, 0x30);
            W32(b, off + 4, (uint)fnLength);
            W32(b, off + 0x10, (uint)valueLength);
            W16(b, off + 0x14, 0x18);
            var v = off + 0x18;
            W64(b, v, (ulong)parent | (1UL << 48));
            b[v + 0x40] = (byte)name.Length;
            b[v + 0x41] = 1; // Win32 名
            nameBytes.CopyTo(b, v + 0x42);
            off += fnLength;

            if (!directory)
            {
                // $DATA（非常驻）
                W32(b, off, 0x80);
                W32(b, off + 4, 0x48);
                b[off + 8] = 1;
                W16(b, off + 0x20, 0x40);
                W64(b, off + 0x30, (ulong)size);
                off += 0x48;
            }
            W32(b, off, 0xFFFFFFFF);

            // 模拟磁盘上的样子：每 512 字节末尾换成校验号，原值存进数组
            W16(b, 0x30, usn);
            for (var i = 1; i <= 2; i++)
            {
                var pos = i * 512 - 2;
                b[0x30 + i * 2] = b[pos];
                b[0x30 + i * 2 + 1] = b[pos + 1];
                W16(b, pos, usn);
            }
            return b;
        }

        private static void W16(byte[] b, int o, ushort v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        private static void W32(byte[] b, int o, uint v) { for (var i = 0; i < 4; i++) b[o + i] = (byte)(v >> (8 * i)); }
        private static void W64(byte[] b, int o, ulong v) { for (var i = 0; i < 8; i++) b[o + i] = (byte)(v >> (8 * i)); }

        private static NtfsMftScanner.MftTable Table(int count) => new NtfsMftScanner.MftTable
        {
            Count = count,
            Parent = new int[count],
            Size = new long[count],
            Attributes = new uint[count],
            Name = new string[count],
            Flags = new byte[count],
        };

        [Fact]
        public void ParseRecord_ReadsNameParentAndSize()
        {
            var table = Table(64);
            NtfsMftScanner.ParseRecord(Record("视频.mp4", 40, 123456789012, false), 0, 1024, 50, table);
            NtfsMftScanner.ParseRecord(Record("Games", 5, 0, true), 0, 1024, 40, table);

            Assert.Equal("视频.mp4", table.Name[50]);
            Assert.Equal(40, table.Parent[50]);
            Assert.Equal(123456789012, table.Size[50]);
            Assert.True(table.IsBase(50));
            Assert.False(table.IsDir(50));
            Assert.True(table.IsDir(40));
        }

        [Fact]
        public void ParseRecord_RejectsTornRecords()
        {
            var bytes = Record("a.txt", 5, 10, false);
            bytes[1022] ^= 0xFF; // 第二个扇区没写完整
            var table = Table(8);
            NtfsMftScanner.ParseRecord(bytes, 0, 1024, 6, table);
            Assert.Null(table.Name[6]);
            Assert.False(table.IsBase(6));
        }

        /// <summary>真实磁盘上：快速扫描和普通扫描对同一个文件夹的结果要一致。</summary>
        [Fact]
        public void FastScan_MatchesNormalScan()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            var folder = Path.Combine(dir.FullName, "src");

            var fast = NtfsMftScanner.TryScan(folder, null, CancellationToken.None, new SpaceScanOptions { SmallFileThreshold = 1000 });
            Assert.True(fast != null, "快速扫描不可用（不是 NTFS 或没有管理员权限）：" + folder);
            var normal = SpaceScanner.Scan(folder, null, CancellationToken.None, 1000);

            Assert.True(fast.UsedMft);
            Assert.Equal(normal.Root.FileCount, fast.Root.FileCount);
            Assert.Equal(normal.Root.Size, fast.Root.Size);
            var a = normal.Root.Children.Where(c => c.IsDirectory).ToDictionary(c => c.Name, c => c.Size);
            var b = fast.Root.Children.Where(c => c.IsDirectory).ToDictionary(c => c.Name, c => c.Size);
            Assert.Equal(a.OrderBy(p => p.Key), b.OrderBy(p => p.Key));
            Assert.Equal(normal.Root.FolderCount, fast.Root.FolderCount);

            // 修改时间也要读对（两种方式读到的应一致）
            var normalFiles = normal.Root.Descendants().Where(n => !n.IsDirectory && !n.IsSmallFiles).ToDictionary(n => n.FullPath, n => n.Modified);
            foreach (var f in fast.Root.Descendants().Where(n => !n.IsDirectory && !n.IsSmallFiles))
                Assert.True(Math.Abs((normalFiles[f.FullPath] - f.Modified).TotalSeconds) < 2, f.FullPath);
        }
    }
}
