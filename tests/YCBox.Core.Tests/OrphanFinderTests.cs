using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tests
{
    /// <summary>垃圾清理里的软件残留：只列出对不上已装软件、很久没动、够大的文件夹。</summary>
    public class OrphanFinderTests
    {
        private const long Big = 60L * 1024 * 1024;

        /// <summary>
        /// 测试目录放在真正的 AppData\Local 下（不用 %TEMP%：CI 上它是 8.3 短路径，和查找位置对不上）。
        /// </summary>
        private sealed class Root : IDisposable
        {
            public Root()
            {
                Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ycbox-orphan-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

            public string File(string relative, long size)
            {
                var full = System.IO.Path.Combine(Path, relative);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
                using (var stream = new FileStream(full, FileMode.Create))
                    stream.SetLength(size);
                return full;
            }

            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, true);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>“现在”放到一年后：刚建的文件就都算很久没动了。</summary>
        private static readonly DateTime Later = DateTime.UtcNow.AddYears(1);

        private static List<Leftover> Find(Root root, IList<InstalledApp> apps = null, IEnumerable<string> inUse = null, DateTime? now = null) =>
            OrphanFinder.Find(new[] { root.Path }, apps ?? new List<InstalledApp>(), inUse ?? new string[0], now ?? Later);

        [Fact]
        public void BigIdleFolderWithoutOwnerIsListedButNeverChecked()
        {
            using (var root = new Root())
            {
                root.File(@"OldPhotoTool\cache\a.bin", Big);
                var found = Find(root);
                var item = Assert.Single(found);
                Assert.Equal(Path.Combine(root.Path, "OldPhotoTool"), item.Path);
                Assert.Equal(Big, item.SizeBytes);
                Assert.False(item.Likely);
                Assert.Contains("没有对应的已装软件", item.Reason);

                var cleanup = CleanupEngine.ToItem(item);
                Assert.False(cleanup.DefaultSelected);
                Assert.True(cleanup.IsLeftover);
                Assert.Equal(CleanupEngine.LeftoverCategory, cleanup.Category);
            }
        }

        [Fact]
        public void SmallOrRecentFoldersAreNotListed()
        {
            using (var root = new Root())
            {
                root.File(@"TinyTool\a.bin", 1024 * 1024);
                root.File(@"BusyTool\a.bin", Big);
                Assert.Single(Find(root)); // 一年后看：只有 BusyTool 够大
                Assert.Empty(Find(root, now: DateTime.UtcNow)); // 现在看：刚改过
            }
        }

        [Fact]
        public void FoldersOfInstalledOrRunningAppsAreNotListed()
        {
            using (var root = new Root())
            {
                root.File(@"PhotoMaster Data\a.bin", Big);
                root.File(@"Elsewhere\a.bin", Big);
                root.File(@"PortableEditor\editor.exe", Big);
                var apps = new List<InstalledApp>
                {
                    new InstalledApp { Name = "PhotoMaster 5.2", Publisher = "Example Soft" },
                    new InstalledApp { Name = "某某工具", InstallLocation = Path.Combine(root.Path, "Elsewhere") },
                };
                var running = new[] { Path.Combine(root.Path, @"PortableEditor\editor.exe") };
                Assert.Empty(Find(root, apps, running));
            }
        }

        [Fact]
        public void VendorFoldersAreOpenedNotListed()
        {
            using (var root = new Root())
            {
                root.File(@"Tencent\QQPet\a.bin", Big);
                root.File(@"Tencent\WeChat\a.bin", Big);
                root.File(@"Tencent\QQ\a.bin", Big); // 名字太短，判断不了，不列
                var apps = new List<InstalledApp>
                {
                    new InstalledApp { Name = "微信", Publisher = "腾讯科技(深圳)有限公司", InstallLocation = @"C:\Program Files\Tencent\WeChat" },
                };
                var item = Assert.Single(Find(root, apps));
                Assert.Equal(Path.Combine(root.Path, @"Tencent\QQPet"), item.Path);
                Assert.Equal(@"Tencent\QQPet", CleanupEngine.ToItem(item).ShortName);
            }
        }

        [Fact]
        public void ProgramsInProgramFilesAreNeverTreatedAsLeftovers()
        {
            using (var root = new Root())
            {
                root.File(@"GreenApp\bin\app.exe", 1024);
                root.File(@"GreenApp\data.bin", Big);
                var dir = Path.Combine(root.Path, "GreenApp");
                Assert.False(OrphanFinder.Measure(dir, Later.AddDays(-90), true, default(System.Threading.CancellationToken), out _, out _));
                Assert.True(OrphanFinder.Measure(dir, Later.AddDays(-90), false, default(System.Threading.CancellationToken), out var size, out _));
                Assert.Equal(Big + 1024, size);
            }
        }

        [Fact]
        public void SystemAndToolFoldersAreNeverListed()
        {
            using (var root = new Root())
            {
                root.File(@"Microsoft\a.bin", Big);
                root.File(@"npm-cache\a.bin", Big);
                root.File(@"YCBox\a.bin", Big);
                root.File(@"{1A2B3C4D}\a.bin", Big);
                Assert.Empty(Find(root));
            }
        }
    }
}
