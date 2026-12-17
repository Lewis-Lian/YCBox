using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using YCBox.Core.Space;

namespace YCBox.Core.Tests
{
    public class SpaceFeatureTests
    {
        private static SpaceNode FileNode(string name, long size, DateTime? modified = null, int tag = 0) =>
            new SpaceNode { Name = name, Size = size, FileCount = 1, Modified = modified ?? new DateTime(2025, 6, 1), Tag = tag };

        private static SpaceNode Dir(string name, params SpaceNode[] children)
        {
            var node = new SpaceNode { Name = name, IsDirectory = true };
            foreach (var c in children)
                c.Parent = node;
            SpaceScanner.Finish(node, children.ToList());
            return node;
        }

        private static SpaceNode Sample()
        {
            var root = Dir("root",
                Dir("downloads", FileNode("movie.mp4", 3000), FileNode("setup.zip", 500), FileNode("Big Report.pdf", 200, new DateTime(2026, 3, 1))),
                Dir("system", FileNode("a.dll", 800), FileNode("b.dll", 700)),
                FileNode("notes.txt", 10, tag: 1));
            root.FullPath = @"X:\root";
            return root;
        }

        private static bool Match(string filter, SpaceNode node) => SpaceFilter.Parse(filter).Matches(node);

        [Fact]
        public void Filter_Syntax()
        {
            var root = Sample();
            var mp4 = root.Descendants().First(n => n.Name == "movie.mp4");
            var zip = root.Descendants().First(n => n.Name == "setup.zip");
            var pdf = root.Descendants().First(n => n.Name == "Big Report.pdf");
            var dll = root.Descendants().First(n => n.Name == "a.dll");
            var notes = root.Descendants().First(n => n.Name == "notes.txt");

            Assert.True(Match("*.zip", zip));
            Assert.False(Match("*.zip", mp4));
            Assert.True(Match("*.zip;*.mp4", mp4));        // 分号：或者
            Assert.True(Match(">1kb", mp4));
            Assert.False(Match(">1kb", zip));
            Assert.True(Match("<=500b", zip));
            Assert.False(Match("!*.dll", dll));             // 排除
            Assert.True(Match("!*.dll", zip));
            Assert.True(Match(">100 !*.dll", zip));         // 空格：并且
            Assert.False(Match(">100 !*.dll", dll));
            Assert.True(Match("\"big report\"", pdf));      // 引号里的空格
            Assert.True(Match("date>2026-01-01", pdf));
            Assert.False(Match("date>2026-01-01", zip));
            Assert.True(Match("tag:red", notes));
            Assert.True(Match("tag:1", notes));
            Assert.False(Match("tag:red", zip));
            Assert.True(Match("MOVIE", mp4));               // 名称包含，不分大小写
        }

        [Fact]
        public void Filter_ReportsBadSyntax()
        {
            Assert.NotNull(SpaceFilter.Parse(">lots").Error);
            Assert.NotNull(SpaceFilter.Parse("date>yesterday").Error);
            Assert.NotNull(SpaceFilter.Parse("tag:purple").Error);
            Assert.Null(SpaceFilter.Parse("*.zip >1mb").Error);
            Assert.True(SpaceFilter.Parse("  ").IsEmpty);
        }

        [Fact]
        public void Filter_TagIsInheritedFromFolder()
        {
            var root = Sample();
            var downloads = root.Children.First(c => c.Name == "downloads");
            downloads.Tag = 4;
            Assert.True(Match("tag:blue", downloads.Children[0]));
        }

        [Fact]
        public void Sizes_OnlyCountMatchingFiles()
        {
            var root = Sample();
            var sizes = new SpaceSizes(SpaceFilter.Parse("*.dll;*.zip"));
            Assert.Equal(800 + 700 + 500, sizes.Of(root));
            Assert.Equal(500, sizes.Of(root.Children.First(c => c.Name == "downloads")));
            Assert.False(sizes.Visible(root.Children.First(c => c.Name == "notes.txt")));

            var all = new SpaceSizes(SpaceFilter.Empty);
            Assert.Equal(root.Size, all.Of(root));
        }

        [Fact]
        public void Layout_UsesFilteredSizes()
        {
            var root = Sample();
            var sizes = new SpaceSizes(SpaceFilter.Parse("*.dll"));
            var tiles = TreemapLayout.Layout(root, new MapRect(0, 0, 400, 300), 1, 20, 1, sizes.Of);
            var only = Assert.Single(tiles);
            Assert.Equal("system", only.Node.Name);
        }

        [Theory]
        [InlineData("a.MP4", SpaceFileKind.Media)]
        [InlineData("b.jpeg", SpaceFileKind.Image)]
        [InlineData("c.iso", SpaceFileKind.Archive)]
        [InlineData("d.dll", SpaceFileKind.System)]
        [InlineData("e.msi", SpaceFileKind.Program)]
        [InlineData("f.docx", SpaceFileKind.Document)]
        [InlineData("g.xyz", SpaceFileKind.Other)]
        [InlineData("noext", SpaceFileKind.Other)]
        public void FileTypes_ByExtension(string name, SpaceFileKind kind)
        {
            Assert.Equal(kind, SpaceFileTypes.Kind(FileNode(name, 1)));
        }

        [Fact]
        public void Report_WritesCsvWithFilter()
        {
            var root = Sample();
            var writer = new StringWriter();
            var rows = SpaceReport.WriteCsv(writer, root, SpaceFilter.Parse("*.zip"));
            var lines = writer.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("路径,大小（字节）,文件数,类型,修改时间,标记", lines[0]);
            Assert.Equal(3, rows); // root、downloads、setup.zip
            Assert.Contains(lines, l => l.StartsWith(@"X:\root\downloads\setup.zip,500,1,文件,2025-06-01"));

            writer = new StringWriter();
            SpaceReport.WriteCsv(writer, root, SpaceFilter.Empty);
            Assert.Contains(@"X:\root\downloads\Big Report.pdf,200,1,文件,2026-03-01", writer.ToString());
            Assert.Contains(",红色", writer.ToString());
        }

        [Fact]
        public void Replace_KeepsTagsByPath()
        {
            var root = Sample();
            var downloads = root.Children.First(c => c.Name == "downloads");
            downloads.Children.First(c => c.Name == "movie.mp4").Tag = 2;
            var fresh = Dir("x", FileNode("movie.mp4", 3000), FileNode("new.bin", 5));
            SpaceTree.Replace(downloads, fresh);
            Assert.Equal(2, fresh.Children.First(c => c.Name == "movie.mp4").Tag);
            Assert.Equal(0, fresh.Children.First(c => c.Name == "new.bin").Tag);
            Assert.Equal(3000 + 5 + 800 + 700 + 10, root.Size);
        }

        [Fact]
        public void Scan_RecordsLinksAndDatesAndFolders()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"real\data.bin", 5000);
                var file = temp.CreateFile("top.txt", 10);
                File.SetLastWriteTime(file, new DateTime(2024, 2, 3, 4, 5, 6));
                var link = Path.Combine(temp.Path, "link");
                var mklink = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + Path.Combine(temp.Path, "real") + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
                mklink.WaitForExit();

                var result = SpaceScanner.Scan(temp.Path, null, CancellationToken.None, 0);
                var root = result.Root;

                Assert.Equal(5010, root.Size);                    // 链接里的文件不重复计算
                var linkNode = root.Children.Single(c => c.Name == "link");
                Assert.True(linkNode.IsLink);
                Assert.Equal(0, linkNode.Size);
                Assert.Equal(1, result.Skipped);
                Assert.Contains(result.Log, l => l.Contains("link"));
                Assert.Equal(2, root.FolderCount);                // real 和 link
                Assert.Equal(new DateTime(2024, 2, 3, 4, 5, 6), root.Children.Single(c => c.Name == "top.txt").Modified);
                Assert.Equal(2, root.FileCount);
            }
        }

        [Fact]
        public void Links_OnlyJunctionsAndSymlinks()
        {
            Assert.True(SpaceLinks.IsLinkTag(SpaceLinks.MountPoint));
            Assert.True(SpaceLinks.IsLinkTag(SpaceLinks.Symlink));
            Assert.False(SpaceLinks.IsLinkTag(0x9000601A)); // OneDrive 等云文件
            Assert.False(SpaceLinks.IsLinkTag(0xA000001D)); // WSL 文件
        }

        [Fact]
        public void Pause_BlocksUntilResumed()
        {
            using (var temp = new TempDirectory())
            using (var gate = new SpacePauseGate())
            {
                temp.CreateFile(@"a\b.bin", 10);
                gate.Pause();
                // 独立线程：别的测试（流氓软件扫描）占满线程池时，Task.Run 可能排不上队
                var task = System.Threading.Tasks.Task.Factory.StartNew(() =>
                    SpaceScanner.Scan(temp.Path, null, CancellationToken.None, new SpaceScanOptions { Pause = gate, SmallFileThreshold = 0 }),
                    System.Threading.Tasks.TaskCreationOptions.LongRunning);
                Assert.False(task.Wait(300));
                gate.Resume();
                Assert.True(task.Wait(20000));
                Assert.Equal(10, task.Result.Root.Size);
            }
        }
    }
}
