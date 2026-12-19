using System;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using YCBox.Core.DeepClean;

namespace YCBox.Core.Tests
{
    /// <summary>深度清理：所有账户、只删旧文件、不跟随联接。</summary>
    public class DeepCleanTests
    {
        private static string MakeRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "ycbox-deepclean-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }

        private static string Write(string path, int bytes, DateTime written)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[bytes]);
            File.SetLastWriteTime(path, written);
            return path;
        }

        [Fact]
        public void DeletesOnlyOldFilesAndEmptyFolders()
        {
            var root = MakeRoot();
            try
            {
                var now = DateTime.Now;
                var old = now.AddDays(-10);
                Write(Path.Combine(root, "old.tmp"), 1000, old);
                Write(Path.Combine(root, @"a\b\old2.tmp"), 500, old);
                var fresh = Write(Path.Combine(root, @"c\new.tmp"), 300, now.AddMinutes(-5));
                Directory.SetCreationTime(Path.Combine(root, "a"), old);
                Directory.SetCreationTime(Path.Combine(root, @"a\b"), old);

                var target = new DeepCleanTarget("t", "临时文件", "", root, DeepCleanKind.OldFiles, DeepCleaner.TempMinAge);
                DeepCleaner.Measure(new[] { target }, now, CancellationToken.None);
                Assert.Equal(1500, target.Bytes);
                Assert.Equal(2, target.Files);

                var result = new DeepCleanResult();
                DeepCleaner.CleanFolder(root, now - DeepCleaner.TempMinAge, result, CancellationToken.None);
                Assert.Equal(1500, result.FreedBytes);
                Assert.Equal(2, result.DeletedFiles);
                Assert.True(File.Exists(fresh));
                Assert.False(Directory.Exists(Path.Combine(root, "a")));
                Assert.True(Directory.Exists(root));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void SkipsFilesInUse()
        {
            var root = MakeRoot();
            try
            {
                var old = DateTime.Now.AddDays(-3);
                var locked = Write(Path.Combine(root, "locked.tmp"), 100, old);
                Write(Path.Combine(root, "free.tmp"), 100, old);
                var result = new DeepCleanResult();
                using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                    DeepCleaner.CleanFolder(root, DateTime.Now.AddDays(-1), result, CancellationToken.None);
                Assert.Equal(1, result.DeletedFiles);
                Assert.Equal(1, result.SkippedFiles);
                Assert.True(File.Exists(locked));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void DoesNotFollowJunctions()
        {
            var root = MakeRoot();
            var outside = MakeRoot();
            try
            {
                var old = DateTime.Now.AddDays(-5);
                var keep = Write(Path.Combine(outside, "keep.txt"), 100, old);
                var link = Path.Combine(root, "link");
                var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"")
                    { CreateNoWindow = true, UseShellExecute = false });
                mk.WaitForExit();
                Assert.True(Directory.Exists(link));

                var result = new DeepCleanResult();
                DeepCleaner.CleanFolder(root, DateTime.Now.AddDays(-1), result, CancellationToken.None);
                Assert.True(File.Exists(keep));
                Assert.Equal(0, result.DeletedFiles);
            }
            finally
            {
                var link = Path.Combine(root, "link");
                if (Directory.Exists(link))
                    Directory.Delete(link);
                Directory.Delete(root, true);
                Directory.Delete(outside, true);
            }
        }

        [Fact]
        public void RefusesUnknownFolders()
        {
            Assert.False(DeepCleaner.IsSafeRoot(@"C:\"));
            Assert.False(DeepCleaner.IsSafeRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
            Assert.False(DeepCleaner.IsSafeRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
            Assert.True(DeepCleaner.IsSafeRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")));
        }

        [Fact]
        public void ListsTempForEveryAccountPlusSystemItems()
        {
            var profiles = UserProfiles.Load();
            Assert.NotEmpty(profiles);
            Assert.Contains(profiles, p => p.IsCurrent);
            var targets = DeepCleaner.Targets(profiles);
            Assert.Equal(profiles.Count + 2, targets.Count);
            Assert.All(targets.Where(t => t.Owner != null), t => Assert.EndsWith(@"\AppData\Local\Temp", t.Root));
            Assert.Contains(targets, t => t.Kind == DeepCleanKind.UpdateCache);
        }

        [Fact]
        public void DormantAccountsAreMarked()
        {
            var now = new DateTime(2026, 12, 19);
            var old = new UserProfile("S-1-5-21-2", "li", @"C:\Users\li", new DateTime(2023, 8, 30), false);
            var recent = new UserProfile("S-1-5-21-3", "wang", @"C:\Users\wang", now.AddDays(-20), false);
            var me = new UserProfile("S-1-5-21-1", "me", @"C:\Users\me", new DateTime(2020, 1, 1), true);
            Assert.True(old.IsDormant(now));
            Assert.False(recent.IsDormant(now));
            Assert.False(me.IsDormant(now));
            Assert.Equal("3 年没登录", UserProfiles.IdleText(old.LastUse.Value, now));
            Assert.Equal("7 个月没登录", UserProfiles.IdleText(now.AddDays(-215), now));
        }

        [Fact]
        public void ReadsProfileLoadTime()
        {
            var t = new DateTime(2023, 8, 30, 9, 0, 0);
            var ft = t.ToFileTime();
            var read = UserProfiles.FileTime((int)(ft >> 32), (int)(ft & 0xFFFFFFFF));
            Assert.Equal(t, read);
            Assert.Null(UserProfiles.FileTime(null, 0));
            Assert.Equal(t, UserProfiles.Latest(null, new DateTime(1601, 1, 1), t, t.AddYears(-1)));
        }
    }
}
