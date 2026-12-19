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
            Assert.Equal(profiles.Count + 2, targets.Count); // Targets() 只含临时文件和两项系统项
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
            // 升级包默认不勾，其他旧版本默认勾
            Assert.False(OldVersions.Rules.Single(r => r.Id == "wxwork-upgrade").CheckedByDefault);
            Assert.All(OldVersions.Rules.Where(r => r.InstalledName == null), r => Assert.True(r.CheckedByDefault, r.Id));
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

        // ---------- 第四步：软件数据 ----------

        private static AppDataRule RuleOf(string id) => AppDataRules.Rules.Single(r => r.Id == id);

        [Fact]
        public void AppRuleFoldersMustMatchExactly()
        {
            var profile = @"C:\Users\li";
            var browser = RuleOf("qqbrowser-cache");
            Assert.True(AppDataRules.IsRuleFolder(profile + @"\AppData\Local\Tencent\QQBrowser\User Data\Default\Cache", browser, profile));
            Assert.True(AppDataRules.IsRuleFolder(profile + @"\AppData\Local\Tencent\QQBrowser\User Data\Profile 1\Service Worker\CacheStorage", browser, profile));
            // * 只匹配一级；书签所在的配置文件夹本身不行
            Assert.False(AppDataRules.IsRuleFolder(profile + @"\AppData\Local\Tencent\QQBrowser\User Data\Default", browser, profile));
            Assert.False(AppDataRules.IsRuleFolder(profile + @"\AppData\Local\Tencent\QQBrowser\User Data\a\b\Cache", browser, profile));
            Assert.False(AppDataRules.IsRuleFolder(profile + @"\AppData\Local\Tencent\QQBrowser\User Data\..\Cache", browser, profile));
            Assert.False(AppDataRules.IsRuleFolder(@"C:\Users\other\AppData\Local\Tencent\QQBrowser\User Data\Default\Cache", browser, profile));
            Assert.False(AppDataRules.IsRuleFolder(profile + @"\AppData\Roaming\Tencent\QQ\Logs", browser, profile));
            Assert.True(AppDataRules.IsRuleFolder(profile + @"\AppData\Roaming\Tencent\QQ\Logs", RuleOf("qq-logs"), profile));
        }

        [Fact]
        public void UserContentIsNeverCheckedByDefault()
        {
            foreach (var id in new[] { "qq-group-images", "wps-backup", "qqbrowser-idb", "wechat-radium", "dingtalk-eapp", "wemeet-res", "qq-skins" })
                Assert.False(RuleOf(id).CheckedByDefault, id);
            Assert.All(AppDataRules.Rules.Where(r => r.CheckedByDefault).SelectMany(r => r.Paths),
                p => Assert.DoesNotContain("Documents", p));
        }

        [Fact]
        public void CleansAppCachesInAProfile()
        {
            var profile = MakeRoot();
            try
            {
                var old = DateTime.Now.AddDays(-30);
                var ud = Path.Combine(profile, @"AppData\Local\Tencent\QQBrowser\User Data");
                Write(Path.Combine(ud, @"Default\Cache\data_1"), 1000, old);
                Write(Path.Combine(ud, @"Default\Cache\index\f_0001"), 500, old);
                Write(Path.Combine(ud, @"Profile 1\Code Cache\js\a"), 200, old);
                var bookmarks = Write(Path.Combine(ud, @"Default\Bookmarks"), 50, old);
                var idb = Write(Path.Combine(ud, @"Default\IndexedDB\x.ldb"), 70, old);
                var logs = Path.Combine(profile, @"AppData\Roaming\Tencent\QQ\Logs");
                Write(Path.Combine(logs, "QQ.log.1"), 300, old);
                var today = Write(Path.Combine(logs, "QQ.log"), 40, DateTime.Now);
                var explorer = Path.Combine(profile, @"AppData\Local\Microsoft\Windows\Explorer");
                Write(Path.Combine(explorer, "thumbcache_256.db"), 80, old);
                var other = Write(Path.Combine(explorer, "iconcache_16.db"), 60, old);

                var user = new UserProfile("S-1-5-21-0-0-0-9999", "test", profile, old, false);
                var targets = AppDataRules.Targets(new[] { user }, new Dictionary<string, string>(), new List<string>());
                var ids = targets.Select(t => t.Id.Split(':')[1]).ToList();
                Assert.Contains("qqbrowser-cache", ids);
                Assert.Contains("qqbrowser-idb", ids);
                Assert.Contains("qq-logs", ids);
                Assert.Contains("thumbcache", ids);
                Assert.False(targets.Single(t => t.Rule.Id == "qqbrowser-idb").CheckedByDefault);

                DeepCleaner.Measure(targets, DateTime.Now, CancellationToken.None);
                Assert.Equal(1700, targets.Single(t => t.Rule.Id == "qqbrowser-cache").Bytes);
                Assert.Equal(300, targets.Single(t => t.Rule.Id == "qq-logs").Bytes);
                Assert.Equal(80, targets.Single(t => t.Rule.Id == "thumbcache").Bytes);

                var chosen = targets.Where(t => t.CheckedByDefault).ToList();
                var result = DeepCleaner.Clean(chosen, DateTime.Now, CancellationToken.None);
                Assert.Equal(1700 + 300 + 80, result.FreedBytes);
                Assert.True(File.Exists(bookmarks));
                Assert.True(File.Exists(idb));
                Assert.True(File.Exists(today));
                Assert.True(File.Exists(other));
                Assert.True(Directory.Exists(Path.Combine(ud, @"Default\Cache")));
            }
            finally
            {
                Directory.Delete(profile, true);
            }
        }

        [Fact]
        public void WeChat3LeftoverOnlyAfterUpgrade()
        {
            var profile = MakeRoot();
            try
            {
                var old = DateTime.Now.AddYears(-2);
                Write(Path.Combine(profile, @"AppData\Roaming\Tencent\WeChat\XPlugin\Plugins\XWeb\1.0.1\x.dll"), 900, old);
                Write(Path.Combine(profile, @"AppData\Roaming\Tencent\WeChat\XPlugin\Plugins\XWeb\1.0.2\x.dll"), 900, old);
                var user = new UserProfile("S-1-5-21-0-0-0-9998", "test", profile, old, false);
                var none = new Dictionary<string, string>();

                // 还没装微信 4：不算残留
                Assert.DoesNotContain(AppDataRules.Targets(new[] { user }, none, new List<string>()), t => t.Rule.Id == "wechat3-leftover");

                Directory.CreateDirectory(Path.Combine(profile, @"AppData\Roaming\Tencent\xwechat"));
                Assert.Contains(AppDataRules.Targets(new[] { user }, none, new List<string>()), t => t.Rule.Id == "wechat3-leftover");
                // 还装着 3.x：不动
                Assert.DoesNotContain(AppDataRules.Targets(new[] { user }, new Dictionary<string, string> { ["微信"] = "3.9.12.51" }, new List<string>()),
                    t => t.Rule.Id == "wechat3-leftover");
            }
            finally
            {
                Directory.Delete(profile, true);
            }
        }

        // ---------- 第五步：下载的安装程序、只供参考 ----------

        [Fact]
        public void ListsOldInstallersInDownloads()
        {
            var profile = MakeRoot();
            try
            {
                var now = DateTime.Now;
                var dl = Path.Combine(profile, "Downloads");
                var setup = Write(Path.Combine(dl, "WeCom_5.0.exe"), 5000, now.AddDays(-30));
                var msi = Write(Path.Combine(dl, "tool.MSI"), 300, now.AddDays(-10));
                var fresh = Write(Path.Combine(dl, "new.exe"), 100, now.AddDays(-1));
                var doc = Write(Path.Combine(dl, "合同.docx"), 100, now.AddDays(-30));
                var deep = Write(Path.Combine(dl, @"sub\inner.exe"), 100, now.AddDays(-30));

                Assert.True(DownloadInstallers.IsInstaller(setup, profile));
                Assert.False(DownloadInstallers.IsInstaller(doc, profile));
                Assert.False(DownloadInstallers.IsInstaller(deep, profile));
                Assert.False(DownloadInstallers.IsInstaller(Path.Combine(profile, @"Desktop\a.exe"), profile));

                var user = new UserProfile("S-1-5-21-0-0-0-9997", "test", profile, now, false);
                var t = DownloadInstallers.Targets(new[] { user }, now).Single();
                Assert.False(t.CheckedByDefault);
                Assert.Equal(2, t.FilePaths.Count);
                DeepCleaner.Measure(new[] { t }, now, CancellationToken.None);
                Assert.Equal(5300, t.Bytes);

                var result = DeepCleaner.Clean(new[] { t }, now, CancellationToken.None);
                Assert.Equal(5300, result.FreedBytes);
                Assert.False(File.Exists(setup));
                Assert.False(File.Exists(msi));
                Assert.True(File.Exists(fresh));
                Assert.True(File.Exists(doc));
                Assert.True(File.Exists(deep));
            }
            finally
            {
                Directory.Delete(profile, true);
            }
        }

        [Fact]
        public void HintsAreMeasuredButNeverCleaned()
        {
            var root = MakeRoot();
            try
            {
                var file = Write(Path.Combine(root, "a.bin"), 700, DateTime.Now.AddYears(-1));
                var folderHint = new DeepCleanTarget("hint-test", "测试", "", root, DeepCleanKind.Info, TimeSpan.Zero);
                var fileHint = new DeepCleanTarget("hint-file", "测试", "", file, DeepCleanKind.Info, TimeSpan.Zero);
                DeepCleaner.Measure(new[] { folderHint, fileHint }, DateTime.Now, CancellationToken.None);
                Assert.Equal(700, folderHint.Bytes);
                Assert.Equal(700, fileHint.Bytes);

                var result = DeepCleaner.Clean(new[] { folderHint, fileHint }, DateTime.Now, CancellationToken.None);
                Assert.Equal(0, result.DeletedFiles);
                Assert.True(File.Exists(file));

                Assert.All(SystemHints.Targets(), h => Assert.True(h.IsInfo));
                Assert.All(SystemHints.Targets(), h => Assert.False(h.CheckedByDefault));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
