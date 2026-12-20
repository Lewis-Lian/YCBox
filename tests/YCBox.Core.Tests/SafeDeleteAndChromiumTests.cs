using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using YCBox.Core.DeepClean;

namespace YCBox.Core.Tests
{
    public class SafeDeleteAndChromiumTests
    {
        private static void Junction(string link, string target)
        {
            using (var mk = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { CreateNoWindow = true, UseShellExecute = false }))
                mk.WaitForExit();
        }

        [Fact]
        public void DeletesOnlyInsideTheTrustedRoot()
        {
            using (var temp = new TempDirectory())
            {
                var inside = temp.CreateFile(@"root\a\x.tmp");
                var readOnly = temp.CreateFile(@"root\ro.tmp");
                File.SetAttributes(readOnly, FileAttributes.ReadOnly);
                var outside = temp.CreateFile(@"other\keep.txt");
                var root = SafeDelete.TrustedRoot(Path.Combine(temp.Path, "root"));
                Assert.NotNull(root);

                Assert.True(SafeDelete.Delete(inside, root));
                Assert.False(File.Exists(inside));
                Assert.True(SafeDelete.Delete(readOnly, root));
                Assert.False(File.Exists(readOnly));
                Assert.False(SafeDelete.Delete(outside, root));
                Assert.True(File.Exists(outside));
                Assert.False(SafeDelete.Delete(Path.Combine(temp.Path, "root"), root)); // 根本身不删
                Assert.True(SafeDelete.Delete(Path.Combine(temp.Path, @"root\a"), root)); // 空文件夹可以删
            }
        }

        [Fact]
        public void NeverReachesThroughJunctions()
        {
            using (var temp = new TempDirectory())
            {
                var keep = temp.CreateFile(@"outside\keep.txt");
                Directory.CreateDirectory(Path.Combine(temp.Path, "root"));
                var link = Path.Combine(temp.Path, @"root\link");
                Junction(link, Path.Combine(temp.Path, "outside"));
                var root = SafeDelete.TrustedRoot(Path.Combine(temp.Path, "root"));

                // 经过联接的路径：实际位置在 root 外面，不删
                Assert.False(SafeDelete.Delete(Path.Combine(link, "keep.txt"), root));
                Assert.True(File.Exists(keep));
                // 路径本身经过联接的文件夹不被信任
                Assert.Null(SafeDelete.TrustedRoot(link));
                // 联接本身可以删，指向的内容不动
                Assert.True(SafeDelete.Delete(link, root));
                Assert.False(Directory.Exists(link));
                Assert.True(File.Exists(keep));
            }
        }

        [Fact]
        public void FindsChromiumCacheLayoutsOnly()
        {
            using (var temp = new TempDirectory())
            {
                var profile = temp.Path;
                temp.CreateFile(@"AppData\Roaming\Feishu\Cache\Cache_Data\data_1");
                temp.CreateFile(@"AppData\Roaming\Feishu\Code Cache\js\a");
                temp.CreateFile(@"AppData\Roaming\Feishu\GPUCache\data_0");
                temp.CreateFile(@"AppData\Roaming\Feishu\Local Storage\leveldb\000003.log");
                temp.CreateFile(@"AppData\Local\NetEase\CloudMusic\webdata\User Data\Default\Code Cache\js\b");
                temp.CreateFile(@"AppData\Local\NetEase\CloudMusic\webdata\User Data\Default\Cache\f_000001");
                // 软件自己叫 Cache 的数据（没有 Chromium 布局）不算
                temp.CreateFile(@"AppData\Local\PhotoTool\Cache\thumbs.db");
                // 浏览器本身不在这里找
                temp.CreateFile(@"AppData\Local\Google\Chrome\User Data\Default\Code Cache\js\c");
                temp.CreateFile(@"AppData\Local\Google\Chrome\User Data\Default\Cache\x");

                var found = ChromiumCaches.Find(profile, CancellationToken.None).Select(f => f.Substring(profile.Length + 1)).OrderBy(f => f).ToList();
                Assert.Equal(new[]
                {
                    @"AppData\Local\NetEase\CloudMusic\webdata\User Data\Default\Cache",
                    @"AppData\Local\NetEase\CloudMusic\webdata\User Data\Default\Code Cache",
                    @"AppData\Roaming\Feishu\Cache",
                    @"AppData\Roaming\Feishu\Code Cache",
                    @"AppData\Roaming\Feishu\GPUCache",
                }, found);

                Assert.True(ChromiumCaches.IsCacheFolder(Path.Combine(profile, @"AppData\Roaming\Feishu\GPUCache"), profile));
                Assert.False(ChromiumCaches.IsCacheFolder(Path.Combine(profile, @"AppData\Local\PhotoTool\Cache"), profile));
                Assert.False(ChromiumCaches.IsCacheFolder(Path.Combine(profile, @"AppData\Roaming\Feishu\Local Storage"), profile));
                Assert.False(ChromiumCaches.IsCacheFolder(Path.Combine(profile, @"AppData\Local\Google\Chrome\User Data\Default\Cache"), profile));
                Assert.Equal("Feishu", ChromiumCaches.AppName(Path.Combine(profile, @"AppData\Roaming\Feishu\Cache"), profile));
            }
        }

        [Fact]
        public void CleaningChromiumCachesKeepsEverythingElse()
        {
            using (var temp = new TempDirectory())
            {
                var profilePath = temp.Path;
                temp.CreateFile(@"AppData\Roaming\Feishu\Cache\Cache_Data\data_1", 1000);
                temp.CreateFile(@"AppData\Roaming\Feishu\Code Cache\js\a", 500);
                var keep = temp.CreateFile(@"AppData\Roaming\Feishu\Local Storage\leveldb\000003.log", 200);
                var profile = new UserProfile("S-1-5-21-999-test", "test", profilePath, DateTime.Now, false);
                var targets = ChromiumCaches.Targets(new[] { profile }, new List<string>());
                var t = Assert.Single(targets);
                Assert.True(t.CheckedByDefault);
                Assert.Contains("Feishu", t.Description);

                DeepCleaner.Measure(targets, DateTime.Now.AddSeconds(5), CancellationToken.None);
                Assert.Equal(1500, t.Bytes);
                var result = DeepCleaner.Clean(targets, DateTime.Now.AddSeconds(5), CancellationToken.None);
                Assert.Equal(2, result.DeletedFiles);
                Assert.True(File.Exists(keep));
                Assert.True(Directory.Exists(Path.Combine(profilePath, @"AppData\Roaming\Feishu\Cache"))); // 缓存文件夹本身留着

                // 软件在运行：跳过
                Assert.True(ChromiumCaches.IsRunning("Feishu", new[] { @"C:\Users\a\AppData\Local\Feishu\app\Feishu.exe" }));
                Assert.False(ChromiumCaches.IsRunning("Feishu", new[] { @"C:\Program Files\FeishuHelper.exe" }));
            }
        }
    }
}
