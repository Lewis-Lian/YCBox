using System;
using System.IO;
using System.Linq;
using System.Threading;
using FluentCleaner.Models;
using Xunit;
using YCBox.Core.DeepClean;

namespace YCBox.Core.Tests
{
    public class RuntimeCacheAndCrashLogTests
    {
        [Fact]
        public void RuleResultsNeverIncludeDotNetRuntimeFolders()
        {
            var result = new ScanResult { Entry = new CleanerEntry { Name = "Windows Temporary Files" } };
            foreach (var (file, size) in new[] { (@"C:\Users\a\AppData\Local\Temp\x.tmp", 10L), (@"C:\Users\a\AppData\Local\Temp\.net\Tool\abc\Tool.dll", 90L), (@"C:\Users\a\AppData\Local\Temp\my.net\a.tmp", 5L) })
            {
                result.FilesToDelete.Add(file);
                result.FileSizes[file] = size;
                result.TotalBytes += size;
            }
            RuntimeCache.Exclude(result);
            Assert.Equal(2, result.FilesToDelete.Count);
            Assert.DoesNotContain(result.FilesToDelete, f => f.Contains(@"\.net\"));
            Assert.Equal(15, result.TotalBytes);
        }

        [Fact]
        public void DeepCleanWalkSkipsDotNetRuntimeFolders()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"old.tmp");
                temp.CreateFile(@".net\Tool\abc\Tool.dll");
                temp.CreateFile(@".NET\other.dll");
                var files = DeepCleaner.Walk(temp.Path, DateTime.Now.AddDays(1), null, CancellationToken.None).Select(f => f.Name).ToList();
                Assert.Equal(new[] { "old.tmp" }, files);
            }
        }

        [Fact]
        public void CrashLogKeepsWholeEntriesWhenTrimmed()
        {
            using (var temp = new TempDirectory())
            {
                var file = Path.Combine(temp.Path, "Data", CrashLog.FileName);
                var big = new InvalidOperationException(new string('x', 4000));
                var now = new DateTime(2026, 12, 20, 9, 30, 0);
                for (var i = 0; i < 200; i++)
                    Assert.True(CrashLog.Write(file, big, "测试 " + i, now));
                var text = File.ReadAllText(file);
                Assert.True(new FileInfo(file).Length <= CrashLog.MaxBytes + 10000);
                Assert.StartsWith(CrashLog.EntryMark + "2026-12-20 09:30:00", text);
                Assert.Contains("测试 199", text);
                Assert.DoesNotContain("测试 0\r", text);
                Assert.Contains("InvalidOperationException", text);
            }
        }

        [Fact]
        public void CrashLogNeverThrows()
        {
            Assert.False(CrashLog.Write(@"Z:\\<>|bad\crash.log", new Exception("x"), "测试", DateTime.Now));
            using (var temp = new TempDirectory())
                Assert.True(CrashLog.Write(Path.Combine(temp.Path, CrashLog.FileName), null, null, DateTime.Now));
        }
    }
}
