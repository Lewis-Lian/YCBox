using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentCleaner.Models;
using FluentCleaner.Services;
using Xunit;

namespace YCBox.Core.Tests
{
    public class EngineTests
    {
        private static CleanerEntry Entry(string fileKey) => new CleanerEntry
        {
            Name = "测试",
            FileKeys = { FileKeyEntry.Parse(fileKey) }
        };

        [Fact]
        public async Task Analyze_FindsFilesAndHonorsExtraExclusions()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"cache\a.tmp", 10);
                temp.CreateFile(@"keep\b.tmp", 20);

                var host = new YCBoxCleanerHost(new[] { "PATH|" + Path.Combine(temp.Path, "keep") + "\\" });
                var result = await new CleaningService(host).AnalyzeAsync(Entry(temp.Path + "|*|RECURSE"));

                Assert.Single(result.FilesToDelete);
                Assert.EndsWith(@"cache\a.tmp", result.FilesToDelete[0]);
                Assert.Equal(10, result.TotalBytes);
            }
        }

        [Fact]
        public async Task LocalLow_ExclusionsMatchInSubfolders()
        {
            var name = "YCBox-Test-" + Guid.NewGuid().ToString("N");
            var root = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "..", "LocalLow", name));
            try
            {
                foreach (var dir in new[] { @"a\cache", @"a\keep" })
                {
                    Directory.CreateDirectory(Path.Combine(root, dir));
                    File.WriteAllText(Path.Combine(root, dir, "x.tmp"), "x");
                }
                var entry = Entry(@"%LocalLowAppData%\" + name + "|*|RECURSE");
                entry.ExcludeKeys.Add(ExcludeKeyEntry.Parse(@"PATH|%locallowappdata%\" + name + @"\a\keep\"));
                CleanupEngine.ExpandLocalLow(new[] { entry });

                var result = await new CleaningService(new YCBoxCleanerHost()).AnalyzeAsync(entry);

                Assert.Equal(new[] { Path.Combine(root, @"a\cache\x.tmp") }, result.FilesToDelete);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task SafetyExclusions_ProtectSystemBinaries()
        {
            // 即使规则写错，要删 System32 下的 dll，也会被安全排除拦下（只读分析，不会真删）
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var result = await new CleaningService(new YCBoxCleanerHost()).AnalyzeAsync(Entry(system32 + "|*.dll"));

            Assert.Empty(result.FilesToDelete);
        }

        [Fact]
        public async Task Clean_DeletesAnalyzedFiles()
        {
            using (var temp = new TempDirectory())
            {
                var file = temp.CreateFile("junk.log", 50);
                var engine = new CleanupEngine();
                var result = await new CleaningService(new YCBoxCleanerHost()).AnalyzeAsync(Entry(temp.Path + "|*.log"));
                var item = new CleanupItem { Entry = result.Entry, Result = result, Name = "测试" };

                var summary = await engine.CleanAsync(new[] { item });

                Assert.Equal(50, summary.FreedBytes);
                Assert.False(File.Exists(file));
            }
        }

        [Fact]
        public void RemoveAlreadyClaimed_DoesNotCountSameFileTwice()
        {
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ScanResult Make(params string[] files)
            {
                var r = new ScanResult { Entry = new CleanerEntry { Name = "x" } };
                foreach (var f in files)
                {
                    r.FilesToDelete.Add(f);
                    r.FileSizes[f] = 100;
                    r.TotalBytes += 100;
                }
                return r;
            }

            var first = Make(@"C:\a", @"C:\b");
            var second = Make(@"C:\B", @"C:\c");
            CleanupEngine.RemoveAlreadyClaimed(first, claimed);
            CleanupEngine.RemoveAlreadyClaimed(second, claimed);

            Assert.Equal(200, first.TotalBytes);
            Assert.Equal(new[] { @"C:\c" }, second.FilesToDelete.ToArray());
            Assert.Equal(100, second.TotalBytes);
        }
    }
}
