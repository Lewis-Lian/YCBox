using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentCleaner.Models;
using Xunit;
using YCBox.Core.DeepClean;
using YCBox.Core.Update;

namespace YCBox.Core.Tests
{
    /// <summary>垃圾清理按实际位置删除、中途停止、进度限流、更新下载卡住。</summary>
    public class StopAndSafetyTests
    {
        private static void Junction(string link, string target)
        {
            using (var mk = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { CreateNoWindow = true, UseShellExecute = false }))
                mk.WaitForExit();
            Assert.True(Directory.Exists(link));
        }

        private static CleanupItem Item(params string[] files)
        {
            var entry = new CleanerEntry { Name = "测试" };
            var result = new ScanResult { Entry = entry };
            foreach (var f in files)
            {
                result.FilesToDelete.Add(f);
                result.FileSizes[f] = new FileInfo(f).Length;
                result.TotalBytes += result.FileSizes[f];
            }
            return new CleanupItem { Entry = entry, Result = result, Name = "测试", Locations = JunkFileCleaner.Locate(files) };
        }

        /// <summary>收到以指定文字开头的进度时执行一个动作（同步，不经过界面线程）。</summary>
        private sealed class OnReport : IProgress<string>
        {
            private readonly string _prefix;
            private readonly Action _action;

            public OnReport(string prefix, Action action)
            {
                _prefix = prefix;
                _action = action;
            }

            public void Report(string value)
            {
                if (value.StartsWith(_prefix, StringComparison.Ordinal))
                    _action();
            }
        }

        [Fact]
        public async Task JunkClean_FolderSwappedForJunctionAfterScan_KeepsFilesElsewhere()
        {
            using (var temp = new TempDirectory())
            {
                var scanned = temp.CreateFile(@"cache\a.log", 10);
                var victim = temp.CreateFile(@"documents\a.log", 20);
                var item = Item(scanned);

                var cache = Path.Combine(temp.Path, "cache");
                Directory.Delete(cache, true);
                Junction(cache, Path.Combine(temp.Path, "documents"));
                try
                {
                    var summary = await new CleanupEngine().CleanAsync(new[] { item });
                    Assert.Equal(0, summary.FreedBytes);
                    Assert.True(File.Exists(victim));
                }
                finally
                {
                    Directory.Delete(cache);
                }
            }
        }

        [Fact]
        public async Task JunkClean_CacheMovedByUserWithJunction_StillCleaned()
        {
            using (var temp = new TempDirectory())
            {
                var moved = temp.CreateFile(@"other-disk\a.log", 10);
                var cache = Path.Combine(temp.Path, "cache");
                Junction(cache, Path.Combine(temp.Path, "other-disk"));
                try
                {
                    var summary = await new CleanupEngine().CleanAsync(new[] { Item(Path.Combine(cache, "a.log")) });
                    Assert.Equal(10, summary.FreedBytes);
                    Assert.False(File.Exists(moved));
                }
                finally
                {
                    Directory.Delete(cache);
                }
            }
        }

        [Fact]
        public async Task JunkClean_RemoveSelf_DeletesEmptyFoldersOnly()
        {
            using (var temp = new TempDirectory())
            {
                var item = Item(temp.CreateFile(@"app\sub\a.log", 10));
                temp.CreateFile(@"app\keep\b.txt");
                item.Entry.FileKeys.Add(new FileKeyEntry { Path = Path.Combine(temp.Path, "app"), Pattern = "*.log", Flag = FileKeyFlag.RemoveSelf });

                await new CleanupEngine().CleanAsync(new[] { item });

                Assert.False(Directory.Exists(Path.Combine(temp.Path, @"app\sub")));
                Assert.True(File.Exists(Path.Combine(temp.Path, @"app\keep\b.txt")));
            }
        }

        [Fact]
        public async Task JunkClean_RemoveSelf_KeepsExcludedEmptyFolders()
        {
            using (var temp = new TempDirectory())
            {
                var item = Item(temp.CreateFile(@"app\sub\a.log", 10));
                foreach (var dir in new[] { @"app\rule\inner", @"app\rule-other", @"app\global" })
                    Directory.CreateDirectory(Path.Combine(temp.Path, dir));
                item.Entry.FileKeys.Add(new FileKeyEntry { Path = Path.Combine(temp.Path, "app"), Pattern = "*.log", Flag = FileKeyFlag.RemoveSelf });
                item.Entry.ExcludeKeys.Add(ExcludeKeyEntry.Parse("PATH|" + Path.Combine(temp.Path, @"other\..\app\rule") + "\\"));
                var host = new YCBoxCleanerHost(new[] { "PATH|" + Path.Combine(temp.Path, @"app\global") + "\\" });

                await new CleanupEngine(host).CleanAsync(new[] { item });

                Assert.True(Directory.Exists(Path.Combine(temp.Path, @"app\rule\inner")));
                Assert.True(Directory.Exists(Path.Combine(temp.Path, @"app\global")));
                Assert.False(Directory.Exists(Path.Combine(temp.Path, @"app\sub")));
                Assert.False(Directory.Exists(Path.Combine(temp.Path, @"app\rule-other"))); // 只是名字开头一样
            }
        }

        [Fact]
        public async Task JunkClean_RemoveSelf_LeavesRuntimeFolderAlone()
        {
            using (var temp = new TempDirectory())
            {
                var item = Item(temp.CreateFile(@"tool\a.log", 10));
                Directory.CreateDirectory(Path.Combine(temp.Path, @".net\Tool\empty"));
                // 和规则库的“%Temp%\*|*|REMOVESELF”一样，通配符直接匹配到 .net
                item.Entry.FileKeys.Add(new FileKeyEntry { Path = Path.Combine(temp.Path, "*"), Pattern = "*", Flag = FileKeyFlag.RemoveSelf });

                await new CleanupEngine().CleanAsync(new[] { item });

                Assert.True(Directory.Exists(Path.Combine(temp.Path, @".net\Tool\empty")));
                Assert.False(Directory.Exists(Path.Combine(temp.Path, "tool")));
            }
        }

        [Fact]
        public async Task JunkClean_StopAfterFilesAreGone_DoesNotCountThemAgain()
        {
            using (var temp = new TempDirectory())
            using (var cts = new CancellationTokenSource())
            {
                var item = Item(temp.CreateFile("1.log", 10));
                item.Result.RegistryToDelete.Add(new RegistryItemToDelete { KeyPath = @"HKCU\Software\YCBox-Test-" + Guid.NewGuid().ToString("N") });

                // 删完唯一的文件就停止：注册表还没清，项目留在清单里，但文件不能再算
                var summary = await new CleanupEngine().CleanAsync(new[] { item }, new OnReport("已删除", cts.Cancel), cts.Token);

                Assert.True(summary.Cancelled);
                Assert.Empty(summary.Finished);
                Assert.Equal(10, summary.FreedBytes);
                Assert.Equal(0, item.Bytes);
                Assert.Equal(0, item.FileCount);
                Assert.Equal(1, item.RegistryCount);
            }
        }

        [Fact]
        public void DeepClean_KeepsEmptyFoldersInsideRuntimeFolder()
        {
            var root = Path.Combine(Path.GetTempPath(), "ycbox-deepclean-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, @".net\Tool\empty"));
                Directory.CreateDirectory(Path.Combine(root, "old"));

                // 截止时间放在将来，刚建的文件夹也算旧的
                DeepCleaner.CleanFolder(root, DateTime.Now.AddDays(1), new DeepCleanResult(), CancellationToken.None);

                Assert.True(Directory.Exists(Path.Combine(root, @".net\Tool\empty")));
                Assert.False(Directory.Exists(Path.Combine(root, "old")));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task JunkClean_Stop_CountsDeletedAndKeepsTheRest()
        {
            using (var temp = new TempDirectory())
            using (var cts = new CancellationTokenSource())
            {
                var first = Item(temp.CreateFile("1.log", 10), temp.CreateFile("2.log", 20), temp.CreateFile("3.log", 30));
                var second = Item(temp.CreateFile("4.log", 40));

                var summary = await new CleanupEngine().CleanAsync(new[] { first, second }, new OnReport("已删除", cts.Cancel), cts.Token);

                Assert.True(summary.Cancelled);
                Assert.Empty(summary.Finished);
                Assert.Equal(10, summary.FreedBytes);
                Assert.Equal(1, summary.Items);
                Assert.Equal(50, first.Bytes);
                Assert.Equal(2, first.FileCount);
                Assert.True(File.Exists(Path.Combine(temp.Path, "2.log")));
                Assert.True(File.Exists(Path.Combine(temp.Path, "4.log")));
            }
        }

        [Fact]
        public void DeepClean_Stop_ReturnsWhatWasDone()
        {
            var root = Path.Combine(Path.GetTempPath(), "ycbox-deepclean-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var targets = new List<DeepCleanTarget>();
                foreach (var name in new[] { "a", "b" })
                {
                    var dir = Path.Combine(root + name);
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, "x.tmp");
                    File.WriteAllBytes(file, new byte[100]);
                    File.SetLastWriteTime(file, DateTime.Now.AddDays(-5));
                    targets.Add(new DeepCleanTarget(name, name, "", dir, DeepCleanKind.OldFiles, TimeSpan.FromDays(1)));
                }
                using (var cts = new CancellationTokenSource())
                {
                    // 开始第二项时停止：第一项的结果要保留
                    var result = DeepCleaner.Clean(targets, DateTime.Now, cts.Token, new OnReport("正在清理b", cts.Cancel));
                    Assert.True(result.Cancelled);
                    Assert.Equal(100, result.FreedBytes);
                    Assert.True(File.Exists(Path.Combine(root + "b", "x.tmp")));
                }
            }
            finally
            {
                foreach (var name in new[] { "a", "b" })
                    if (Directory.Exists(root + name))
                        Directory.Delete(root + name, true);
            }
        }

        [Fact]
        public void ThrottledProgress_DropsReportsThatComeTooFast()
        {
            var seen = new List<string>();
            var now = int.MaxValue - 50; // 顺便经过计时器从头来的位置
            var progress = new ThrottledProgress(new Collect(seen), 100, () => now);
            progress.Report("1");
            now = unchecked(now + 99);
            progress.Report("2");
            now = unchecked(now + 1);
            progress.Report("3");
            Assert.Equal(new[] { "1", "3" }, seen);
        }

        private sealed class Collect : IProgress<string>
        {
            private readonly List<string> _to;
            public Collect(List<string> to) => _to = to;
            public void Report(string value) => _to.Add(value);
        }

        /// <summary>先给一段数据，然后一直不动，也不理会取消；只有被关掉才结束。</summary>
        private sealed class StalledStream : MemoryStream
        {
            private readonly TaskCompletionSource<int> _closed = new TaskCompletionSource<int>();
            private bool _sent;

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                if (_sent)
                    return _closed.Task;
                _sent = true;
                return Task.FromResult(10);
            }

            protected override void Dispose(bool disposing)
            {
                _closed.TrySetException(new ObjectDisposedException("stream"));
                base.Dispose(disposing);
            }
        }

        [Fact]
        public async Task UpdateDownload_StopsWhenNoDataArrives()
        {
            using (var stall = new CancellationTokenSource())
            {
                var copy = UpdateInstaller.CopyAsync(new StalledStream(), new MemoryStream(), 100, null, stall, TimeSpan.FromMilliseconds(200));
                Assert.Same(copy, await Task.WhenAny(copy, Task.Delay(TimeSpan.FromSeconds(20))));
                await Assert.ThrowsAnyAsync<Exception>(() => copy);
                Assert.True(stall.IsCancellationRequested);
            }
        }

        [Fact]
        public void RulesUpdate_FailedAttemptRetriesNextDay()
        {
            var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var settings = new AppSettings { AutoUpdateRules = true, LastRulesUpdate = now.AddDays(-8), LastRulesAttempt = now.AddHours(-2) };
            Assert.False(settings.RulesUpdateDue(now));
            Assert.True(settings.RulesUpdateDue(now.AddDays(1)));
        }
    }
}
