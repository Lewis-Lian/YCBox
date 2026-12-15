using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;
using YCBox.Core.Space;

namespace YCBox.Core.Tests
{
    public class SpaceAnalysisTests
    {
        [Fact]
        public void Scan_SumsSizesAndGroupsSmallFiles()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"a\big.bin", 5000);
                temp.CreateFile(@"a\small1.txt", 100);
                temp.CreateFile(@"a\small2.txt", 200);
                temp.CreateFile(@"b\c\deep.bin", 3000);
                temp.CreateFile("root.txt", 10);

                var result = SpaceScanner.Scan(temp.Path, null, CancellationToken.None, smallFileThreshold: 1000);
                var root = result.Root;

                Assert.Equal(5000 + 100 + 200 + 3000 + 10, root.Size);
                Assert.Equal(5, result.Files);
                Assert.Equal(5, root.FileCount);

                // 子项按大小降序
                Assert.Equal("a", root.Children[0].Name);
                Assert.Equal("b", root.Children[1].Name);

                var a = root.Children[0];
                Assert.Equal(5300, a.Size);
                Assert.Contains(a.Children, c => c.Name == "big.bin" && c.Size == 5000 && !c.IsDirectory);
                var small = Assert.Single(a.Children, c => c.IsSmallFiles);
                Assert.Equal(300, small.Size);
                Assert.Equal(2, small.FileCount);

                Assert.Same(root, a.Parent);
                Assert.Equal(System.IO.Path.Combine(temp.Path, "a"), a.FullPath);
            }
        }

        [Fact]
        public void LargestFiles_ReturnsBiggestFirst()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"x\one.bin", 2000);
                temp.CreateFile(@"y\two.bin", 4000);
                temp.CreateFile(@"y\z\three.bin", 3000);

                var root = SpaceScanner.Scan(temp.Path, null, CancellationToken.None, smallFileThreshold: 1000).Root;
                var largest = SpaceScanner.LargestFiles(root, 2);

                Assert.Equal(new[] { "two.bin", "three.bin" }, largest.Select(f => f.Name));
            }
        }

        [Fact]
        public void Scan_CanBeCancelled()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"a\f.bin", 10);
                var cts = new CancellationTokenSource();
                cts.Cancel();
                Assert.ThrowsAny<System.OperationCanceledException>(() => SpaceScanner.Scan(temp.Path, null, cts.Token));
            }
        }

        private static SpaceNode Node(long size) => new SpaceNode { Name = size.ToString(), Size = size };

        [Fact]
        public void Squarify_FillsTheAreaProportionally()
        {
            var nodes = new List<SpaceNode> { Node(600), Node(300), Node(60), Node(30), Node(10) };
            var area = new MapRect(0, 0, 400, 250);

            var rects = TreemapLayout.Squarify(nodes, area);

            Assert.Equal(5, rects.Count);
            Assert.Equal(area.Area, rects.Sum(r => r.Value.Area), 3);
            foreach (var pair in rects)
            {
                Assert.Equal(pair.Key.Size / 1000.0 * area.Area, pair.Value.Area, 3);
                Assert.True(pair.Value.X >= -0.001 && pair.Value.Y >= -0.001);
                Assert.True(pair.Value.X + pair.Value.Width <= 400.001 && pair.Value.Y + pair.Value.Height <= 250.001);
            }
        }

        [Fact]
        public void Squarify_SkipsEmptyNodes()
        {
            var rects = TreemapLayout.Squarify(new List<SpaceNode> { Node(100), Node(0) }, new MapRect(0, 0, 10, 10));
            Assert.Single(rects);
        }

        [Theory]
        [InlineData(@"C:\Windows\WinSxS", HintKind.Keep)]
        [InlineData(@"C:\Windows\Installer", HintKind.Keep)]
        [InlineData(@"C:\Windows\SoftwareDistribution", HintKind.Cleanable)]
        [InlineData(@"C:\Users\Lewis\AppData\Local\Temp", HintKind.Cleanable)]
        [InlineData(@"C:\Users\Lewis\AppData", HintKind.Info)]
        [InlineData(@"C:\pagefile.sys", HintKind.Keep)]
        [InlineData(@"C:\hiberfil.sys", HintKind.Info)]
        public void Hints_RecognizeCommonLocations(string path, HintKind kind)
        {
            SpaceHints.SystemRoot = @"C:\";
            var hint = SpaceHints.For(path);
            Assert.NotNull(hint);
            Assert.Equal(kind, hint.Kind);
        }

        [Fact]
        public void Hints_IgnoreOtherDrivesAndUnknownFolders()
        {
            SpaceHints.SystemRoot = @"C:\";
            Assert.Null(SpaceHints.For(@"D:\Windows"));
            Assert.Null(SpaceHints.For(@"C:\Users\Lewis\AppData\Local\SomeApp"));
        }
    }
}
