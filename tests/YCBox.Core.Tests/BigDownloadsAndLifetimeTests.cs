using System;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using YCBox.Core.DeepClean;

namespace YCBox.Core.Tests
{
    public class BigDownloadsAndLifetimeTests
    {
        private const long Big = 300L * 1024 * 1024;

        private static string Make(string path, long size, DateTime touched)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var s = new FileStream(path, FileMode.Create))
                s.SetLength(size);
            File.SetCreationTime(path, touched);
            File.SetLastWriteTime(path, touched);
            File.SetLastAccessTime(path, touched);
            return path;
        }

        [Fact]
        public void ListsOnlyBigUntouchedNonInstallerDownloads()
        {
            using (var temp = new TempDirectory())
            {
                var now = DateTime.Now;
                var old = now.AddDays(-60);
                var dl = Path.Combine(temp.Path, "Downloads");
                var iso = Make(Path.Combine(dl, "Win10.iso"), Big, old);
                var video = Make(Path.Combine(dl, @"会议\录像.mp4"), Big + 1, old);
                Make(Path.Combine(dl, "setup.exe"), Big, old);          // 安装程序另算
                Make(Path.Combine(dl, "small.zip"), 10 * 1024 * 1024, old); // 太小
                Make(Path.Combine(dl, "recent.zip"), Big, now.AddDays(-3)); // 最近还用过
                Make(Path.Combine(temp.Path, @"Desktop\big.iso"), Big, old); // 不在下载文件夹

                var profile = new UserProfile("S-1-5-21-77", "test", temp.Path, now, false);
                var t = Assert.Single(DownloadInstallers.BigFileTargets(new[] { profile }, now));
                Assert.False(t.CheckedByDefault);
                Assert.Equal(new[] { video, iso }, t.FilePaths); // 大的在前
                Assert.Contains("录像.mp4", t.Description);

                DeepCleaner.Measure(new[] { t }, now, CancellationToken.None);
                Assert.Equal(Big * 2 + 1, t.Bytes);

                // 扫完之后又打开过：删的时候再查一次，不删
                File.SetLastAccessTime(iso, now);
                var result = DeepCleaner.Clean(new[] { t }, now, CancellationToken.None);
                Assert.Equal(1, result.DeletedFiles);
                Assert.False(File.Exists(video));
                Assert.True(File.Exists(iso));
            }
        }

        [Fact]
        public void LifetimeTotalAddsUpAndSurvivesBadFiles()
        {
            using (var temp = new TempDirectory())
            {
                var file = Path.Combine(temp.Path, "Data", LifetimeStats.FileName);
                Assert.Equal(0, LifetimeStats.Read(file));
                Assert.Equal(100, LifetimeStats.Add(file, 100));
                Assert.Equal(350, LifetimeStats.Add(file, 250));
                Assert.Equal(350, LifetimeStats.Add(file, 0));
                Assert.Equal(350, LifetimeStats.Add(file, -5));
                Assert.Equal(350, LifetimeStats.Read(file));
                Assert.False(File.Exists(file + ".tmp"));

                File.WriteAllText(file, "坏掉的内容");
                Assert.Equal(0, LifetimeStats.Read(file));
                Assert.Equal(7, LifetimeStats.Add(file, 7));
            }
        }
    }
}
