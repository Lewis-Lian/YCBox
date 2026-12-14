using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Engine;
using YCBox.Core.Models;

namespace YCBox.Core.Tests
{
    public class ScannerAndCleanerTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        private static CleanRule Rule(params CleanTarget[] targets) => new CleanRule
        {
            Id = "test",
            Name = "测试",
            Targets = targets.ToList()
        };

        [Fact]
        public void Scan_FindsFilesRecursively()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("a.tmp", 10);
                temp.CreateFile(@"sub\b.tmp", 20);
                temp.CreateFile(@"sub\deep\c.tmp", 30);

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path }));

                Assert.Equal(3, result.FileCount);
                Assert.Equal(60, result.TotalBytes);
            }
        }

        [Fact]
        public void Scan_NonRecursive_IgnoresSubdirectories()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("a.tmp");
                temp.CreateFile(@"sub\b.tmp");

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path, Recursive = false }));

                Assert.Equal(1, result.FileCount);
            }
        }

        [Fact]
        public void Scan_RespectsPattern()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("thumbcache_32.db");
                temp.CreateFile("other.db");

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path, Pattern = "thumbcache_*.db" }));

                Assert.Single(result.Files);
                Assert.EndsWith("thumbcache_32.db", result.Files[0].Path);
            }
        }

        [Fact]
        public void Scan_RespectsMinAge()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("old.tmp", lastWriteUtc: Now.AddHours(-48));
                temp.CreateFile("new.tmp", lastWriteUtc: Now.AddHours(-1));

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path, MinAgeHours = 24 }));

                Assert.Single(result.Files);
                Assert.EndsWith("old.tmp", result.Files[0].Path);
            }
        }

        [Fact]
        public void Scan_ExpandsWildcardDirectories()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"User Data\Default\Cache\f1", 5);
                temp.CreateFile(@"User Data\Profile 1\Cache\f2", 5);
                temp.CreateFile(@"User Data\Default\Bookmarks", 5);

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = Path.Combine(temp.Path, @"User Data\*\Cache") }));

                Assert.Equal(2, result.FileCount);
                Assert.DoesNotContain(result.Files, f => f.Path.EndsWith("Bookmarks"));
            }
        }

        [Fact]
        public void Scan_MissingDirectory_ReturnsEmpty()
        {
            var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = @"C:\YCBox-does-not-exist-" + Guid.NewGuid() }));
            Assert.Equal(0, result.FileCount);
        }

        [Fact]
        public void Scan_UnresolvedEnvironmentVariable_ReturnsEmpty()
        {
            var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = @"%YCBOX_NOT_DEFINED%\Temp" }));
            Assert.Equal(0, result.FileCount);
        }

        [Fact]
        public void Clean_DeletesFilesAndEmptySubdirectoriesButKeepsRoot()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("a.tmp", 10);
                var readOnly = temp.CreateFile(@"sub\b.tmp", 20);
                File.SetAttributes(readOnly, FileAttributes.ReadOnly);

                var scan = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path }));
                var report = new Cleaner().Clean(new List<RuleScanResult> { scan });

                Assert.Equal(2, report.DeletedFiles);
                Assert.Equal(30, report.FreedBytes);
                Assert.True(Directory.Exists(temp.Path));
                Assert.False(Directory.Exists(Path.Combine(temp.Path, "sub")));
            }
        }

        [Fact]
        public void Clean_LockedFile_IsSkipped()
        {
            using (var temp = new TempDirectory())
            {
                var locked = temp.CreateFile("locked.tmp");
                temp.CreateFile("free.tmp");

                var scan = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path }));
                CleanReport report;
                using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    report = new Cleaner().Clean(new List<RuleScanResult> { scan });
                }

                Assert.Equal(1, report.DeletedFiles);
                Assert.Equal(1, report.SkippedFiles);
                Assert.True(File.Exists(locked));
            }
        }
    }
}
