using System;
using System.Collections.Generic;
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

        // ---------- 第二步：旧版本 ----------

        [Fact]
        public void ComparesVersionNames()
        {
            Assert.True(OldVersions.IsVersionName("2.0.10436.6"));
            Assert.True(OldVersions.IsVersionName("9.7.12-197"));
            Assert.True(OldVersions.IsVersionName("91.20230808.1"));
            Assert.False(OldVersions.IsVersionName("userdata"));
            Assert.False(OldVersions.IsVersionName("2023"));
            Assert.False(OldVersions.IsVersionName("v1.2"));
            Assert.True(OldVersions.Compare("2.0.10436.6", "2.0.10396.3") > 0);
            Assert.True(OldVersions.Compare("1.9.10270.2", "2.0.10356.3") < 0);
            Assert.True(OldVersions.Compare("11.1.0.14309", "11.1.0.14036") > 0);
            Assert.Equal(0, OldVersions.Compare("1.2", "1.2.0"));
        }

        [Fact]
        public void KeepsNewestAndRunningVersions()
        {
            var parent = @"C:\Users\li\AppData\Roaming\Tencent\WXWork\wmpf_Applet";
            var dirs = new[] { "1.9.10184.2", "2.0.10436.6", "2.0.10396.3", "readme" }.Select(n => Path.Combine(parent, n)).ToList();
            var remove = OldVersions.Pick(dirs, null, new List<string>(), out var kept);
            Assert.Equal("2.0.10436.6", kept);
            Assert.Equal(new[] { "2.0.10396.3", "1.9.10184.2" }, remove.Select(Path.GetFileName));

            var running = new List<string> { Path.Combine(parent, @"2.0.10396.3\wmpf_Applet\WeChatAppEx.exe") };
            remove = OldVersions.Pick(dirs, null, running, out kept);
            Assert.Equal(new[] { "1.9.10184.2" }, remove.Select(Path.GetFileName));
        }

        [Fact]
        public void UpgradePackagesGoOnceInstalled()
        {
            var parent = @"C:\Users\li\AppData\Roaming\Tencent\WXWork\upgrade";
            var dirs = new[] { "4.1.9.6012", "5.0.6.6028" }.Select(n => Path.Combine(parent, n)).ToList();
            Assert.Equal(2, OldVersions.Pick(dirs, "5.0.76.5473", new List<string>(), out _).Count);
            // 升级包比已安装的新：还没装，留着
            var remove = OldVersions.Pick(dirs, "5.0.0.1", new List<string>(), out var kept);
            Assert.Equal(new[] { "4.1.9.6012" }, remove.Select(Path.GetFileName));
            Assert.Equal("5.0.6.6028", kept);
        }

        [Fact]
        public void OnlyDeletesVersionFoldersUnderRules()
        {
            var profile = @"C:\Users\li";
            Assert.True(OldVersions.IsDeletable(profile + @"\AppData\Local\Kingsoft\WPS Office\11.1.0.14036", profile));
            Assert.True(OldVersions.IsDeletable(profile + @"\AppData\Roaming\Tencent\xwechat\XPlugin\Plugins\RadiumWMPF\1.0.12345", profile));
            Assert.False(OldVersions.IsDeletable(profile + @"\AppData\Roaming\Tencent\xwechat\XPlugin\Plugins\RadiumWMPF\12345", profile));
            Assert.False(OldVersions.IsDeletable(profile + @"\AppData\Local\Kingsoft\WPS Office\11.1.0.14036\office6", profile));
            Assert.False(OldVersions.IsDeletable(profile + @"\Documents\1.0.0", profile));
            Assert.False(OldVersions.IsDeletable(@"C:\Users\other\AppData\Local\Kingsoft\WPS Office\11.1.0.14036", profile));
        }

        [Fact]
        public void FindsAndDeletesOldVersionsInAProfile()
        {
            var profile = MakeRoot();
            try
            {
                var wps = Path.Combine(profile, @"AppData\Local\Kingsoft\WPS Office");
                Write(Path.Combine(wps, @"11.1.0.14036\office6\wps.exe"), 4000, DateTime.Now.AddYears(-1));
                Write(Path.Combine(wps, @"11.1.0.14309\office6\wps.exe"), 5000, DateTime.Now);
                Write(Path.Combine(wps, "ksolaunch.exe"), 10, DateTime.Now);
                var plugins = Path.Combine(profile, @"AppData\Roaming\Tencent\xwechat\XPlugin\Plugins");
                Write(Path.Combine(plugins, @"RadiumWMPF\1.0.1\a.dll"), 300, DateTime.Now);
                Write(Path.Combine(plugins, @"RadiumWMPF\1.0.2\a.dll"), 300, DateTime.Now);
                Write(Path.Combine(plugins, @"WeChatOcr\2.0.1\b.dll"), 200, DateTime.Now);

                var user = new UserProfile("S-1-5-21-9", "test", profile, DateTime.Now, false);
                var targets = OldVersions.Targets(new[] { user }, new Dictionary<string, string>(), new List<string>());
                Assert.Equal(2, targets.Count);
                DeepCleaner.Measure(targets, DateTime.Now, CancellationToken.None);
                Assert.Equal(4000, targets.Single(t => t.Id.StartsWith("old:wps:")).Bytes);
                Assert.Equal(300, targets.Single(t => t.Id.StartsWith("old:wechat4-plugins:")).Bytes);

                var result = DeepCleaner.Clean(targets, DateTime.Now, CancellationToken.None);
                Assert.Equal(4300, result.FreedBytes);
                Assert.False(Directory.Exists(Path.Combine(wps, "11.1.0.14036")));
                Assert.True(File.Exists(Path.Combine(wps, @"11.1.0.14309\office6\wps.exe")));
                Assert.True(File.Exists(Path.Combine(wps, "ksolaunch.exe")));
                Assert.False(Directory.Exists(Path.Combine(plugins, @"RadiumWMPF\1.0.1")));
                Assert.True(Directory.Exists(Path.Combine(plugins, @"RadiumWMPF\1.0.2")));
                Assert.True(Directory.Exists(Path.Combine(plugins, @"WeChatOcr\2.0.1")));
            }
            finally
            {
                Directory.Delete(profile, true);
            }
        }

        // ---------- 第三步：系统组件 ----------

        private const string AnalyzeOutput = @"
Deployment Image Servicing and Management tool
Version: 10.0.17763.1

Image Version: 10.0.17763.5329

[===========================100.0%==========================]

Component Store (WinSxS) information:

Windows Explorer Reported Size of Component Store : 17.92 GB

Actual Size of Component Store : 17.80 GB

    Shared with Windows : 6.98 GB
    Backups and Disabled Features : 10.67 GB
    Cache and Temporary Data : 147.52 MB

Date of Last Cleanup : 2023-05-10 03:12:44

Number of Reclaimable Packages : 2
Component Store Cleanup Recommended : Yes

The operation completed successfully.
";

        [Fact]
        public void ParsesComponentStoreAnalysis()
        {
            var info = ComponentStore.ParseAnalysis(AnalyzeOutput);
            Assert.NotNull(info);
            Assert.Equal((long)(17.80 * (1L << 30)), info.ActualBytes);
            Assert.Equal((long)(10.67 * (1L << 30)), info.BackupBytes);
            Assert.Equal(2, info.ReclaimablePackages);
            Assert.True(info.CleanupRecommended);
            Assert.True(info.WorthCleaning);

            var target = DeepCleaner.ComponentTarget(info);
            Assert.Equal("2 个旧组件包", target.SizeNote);
            Assert.False(target.CheckedByDefault);
            Assert.True(target.HasContent);

            var clean = ComponentStore.ParseAnalysis(AnalyzeOutput.Replace("Packages : 2", "Packages : 0").Replace("Recommended : Yes", "Recommended : No"));
            Assert.False(clean.WorthCleaning);
            Assert.Null(DeepCleaner.ComponentTarget(clean));
            Assert.Null(ComponentStore.ParseAnalysis("Error: 87\r\n\r\nThe analyzecomponentstore option is unknown."));
        }

        [Fact]
        public void ParsesDismSizesAndProgress()
        {
            Assert.Equal(147L << 20, ComponentStore.ParseSize("147.00 MB"));
            Assert.Equal(512, ComponentStore.ParseSize("512 bytes"));
            Assert.Equal((long)(1.5 * (1L << 30)), ComponentStore.ParseSize("1,50 GB"));
            Assert.Equal(0, ComponentStore.ParseSize("n/a"));
            Assert.Equal(42, ComponentStore.LastPercent("\r[====     10.0%   ]\r[=======    42.3%    ]"));
            Assert.Null(ComponentStore.LastPercent("Image Version: 10.0"));
        }

        [Fact]
        public void UsesSixtyFourBitDism()
        {
            var path = ComponentStore.DismPath();
            Assert.EndsWith(@"\dism.exe", path, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(path));
        }
    }
}
