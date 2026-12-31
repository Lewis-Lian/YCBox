using System;
using System.IO;
using System.Linq;
using Xunit;

namespace YCBox.Core.Tests
{
    public class AppSettingsTests
    {
        [Fact]
        public void DefaultsWhenMissingOrBroken()
        {
            using (var temp = new TempDirectory())
            {
                var path = Path.Combine(temp.Path, "settings.json");
                var missing = AppSettings.Load(path);
                Assert.Equal(AppSettings.HomePage, missing.StartPage);
                Assert.True(missing.RememberWindow);
                Assert.True(missing.AutoCheckUpdate);
                Assert.False(missing.AutoUpdateRules);

                File.WriteAllText(path, "{ 这不是 json");
                Assert.True(AppSettings.Load(path).AutoCheckUpdate);
            }
        }

        [Fact]
        public void SavesAndLoads()
        {
            using (var temp = new TempDirectory())
            {
                var path = Path.Combine(temp.Path, "sub", "settings.json");
                var settings = new AppSettings
                {
                    StartPage = 5, RememberWindow = false, AutoCheckUpdate = false, AutoUpdateRules = true,
                    WindowLeft = 10, WindowTop = 20, WindowWidth = 1200, WindowHeight = 800, WindowScale = 1.5, WindowMaximized = true,
                    LastRulesUpdate = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                };
                Assert.True(settings.Save(path));
                settings.StartPage = 6;
                Assert.True(settings.Save(path)); // 覆盖已有文件
                var loaded = AppSettings.Load(path);
                Assert.Equal(6, loaded.StartPage);
                Assert.False(loaded.RememberWindow);
                Assert.False(loaded.AutoCheckUpdate);
                Assert.True(loaded.AutoUpdateRules);
                Assert.Equal(1200, loaded.WindowWidth);
                Assert.Equal(1.5, loaded.WindowScale);
                Assert.True(loaded.WindowMaximized);
                Assert.Equal(settings.LastRulesUpdate, loaded.LastRulesUpdate);
                Assert.False(File.Exists(path + ".tmp"));
            }
        }

        [Fact]
        public void NormalizesBadValues()
        {
            using (var temp = new TempDirectory())
            {
                var path = Path.Combine(temp.Path, "settings.json");
                File.WriteAllText(path, "{\"StartPage\": 42, \"WindowLeft\": 1, \"WindowTop\": 2, \"WindowWidth\": -5, \"WindowHeight\": 300, \"WindowScale\": 0}");
                var loaded = AppSettings.Load(path);
                Assert.Equal(AppSettings.HomePage, loaded.StartPage);
                Assert.Null(loaded.WindowWidth);
                Assert.Null(loaded.WindowLeft);
                Assert.Null(loaded.WindowScale);
            }
        }

        [Fact]
        public void RulesUpdateDueWeekly()
        {
            var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
            var settings = new AppSettings();
            Assert.False(settings.RulesUpdateDue(now)); // 默认关
            settings.AutoUpdateRules = true;
            Assert.True(settings.RulesUpdateDue(now)); // 从没更新过
            settings.LastRulesUpdate = now.AddDays(-3);
            Assert.False(settings.RulesUpdateDue(now));
            settings.LastRulesUpdate = now.AddDays(-7);
            Assert.True(settings.RulesUpdateDue(now));
            settings.LastRulesUpdate = now.AddDays(30); // 系统时间被往回调过
            Assert.True(settings.RulesUpdateDue(now));
        }

        [Fact]
        public void DataFoldersSizeAndClear()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"ShellIcons\a\backup.json", 100);
                temp.CreateFile(@"流氓软件克星数据\backups\b\manifest.json", 50);
                temp.CreateFile(@"流氓软件克星数据\logs\x.log", 30);
                temp.CreateFile(@"update.log", 20);
                temp.CreateFile(@"CertBlock\certificate-map.json", 10);
                var all = DataFolders.All(temp.Path);

                var shell = all.Single(f => f.Key == "shell-icons");
                var rogue = all.Single(f => f.Key == "rogue-backups");
                var logs = all.Single(f => f.Key == "logs");
                var cert = all.Single(f => f.Key == "certblock");
                Assert.Equal(100, DataFolders.Size(shell));
                Assert.Equal(50, DataFolders.Size(rogue));
                Assert.Equal(50, DataFolders.Size(logs)); // 目录 + 单个文件
                Assert.Equal(0, DataFolders.Size(all.Single(f => f.Key == "tools")));

                Assert.Equal(0, DataFolders.Clear(logs));
                Assert.Equal(0, DataFolders.Size(logs));
                Assert.False(File.Exists(Path.Combine(temp.Path, "update.log")));

                // 恢复中心的备份、软件拦截名单不能在这里清除
                Assert.False(rogue.CanClear);
                Assert.False(cert.CanClear);
                DataFolders.Clear(rogue);
                DataFolders.Clear(cert);
                Assert.Equal(50, DataFolders.Size(rogue));
                Assert.Equal(10, DataFolders.Size(cert));
                Assert.All(all.Where(f => f.CanClear && f.Key != "logs"), f => Assert.False(string.IsNullOrEmpty(f.ClearWarning) && f.Key != "hibit"));
            }
        }
    }
}
