using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Xunit;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tests
{
    /// <summary>
    /// 软件卸载和残留扫描。端到端测试会在当前用户下登记一个假软件（随机名字），
    /// 造出它的安装文件夹、AppData 文件夹、注册表键和快捷方式，再扫描、清理，结束时把剩下的都删掉。
    /// </summary>
    [Collection("Startup")]
    public class UninstallTests : IDisposable
    {
        private static readonly RegistryView View = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;

        private readonly string _name = "Ycbtest" + RandomLetters(8);
        private readonly string _publisher = "Ycbpub" + RandomLetters(6);
        private readonly string _install;
        private readonly string _roaming;
        private readonly string _publisherDir;
        private readonly string _shortcut;
        private readonly string _keyName;

        public UninstallTests()
        {
            _install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", _name);
            _roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), _name);
            _publisherDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), _publisher);
            _shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), _name + ".lnk");
            _keyName = _name + "_is1";
        }

        public void Dispose()
        {
            foreach (var dir in new[] { _install, _roaming, _publisherDir })
            {
                try
                {
                    if (Directory.Exists(dir))
                        Directory.Delete(dir, true);
                }
                catch (Exception)
                {
                }
            }
            try
            {
                File.Delete(_shortcut);
            }
            catch (Exception)
            {
            }
            using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View))
            {
                hkcu.DeleteSubKeyTree(InstalledApp.UninstallPath + "\\" + _keyName, false);
                hkcu.DeleteSubKeyTree("Software\\" + _name, false);
                hkcu.DeleteSubKeyTree("Software\\" + _publisher, false);
            }
        }

        private static string RandomLetters(int count)
        {
            var hex = Guid.NewGuid().ToString("N");
            return new string(hex.Take(count).Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16) % 26)).ToArray());
        }

        // ---- 名字匹配 ----

        [Theory]
        [InlineData("Foo Editor", "Foo Editor", 0)]
        [InlineData("foo_editor", "Foo Editor", 0)]
        [InlineData("Foo Editor 2.3.1 (x64)", "foo editor", 0)]
        [InlineData("FooEditer", "Foo Editor", 1)]
        [InlineData("Foo Editor Data", "Foo Editor", 2)]
        [InlineData("Data", "Data", -1)]       // 太短
        [InlineData("Barcode", "Foo Editor", -1)]
        [InlineData("Foo", "Foo Editor Professional Suite", -1)] // 只是很长名字的一小段
        [InlineData("网易云音乐", "网易云音乐", 0)]
        public void Match_ComparesNames(string item, string product, int expected)
        {
            Assert.Equal(expected, LeftoverRules.Match(item, new[] { LeftoverRules.Normalize(product) }));
        }

        [Fact]
        public void NormalizeCompany_DropsSuffixes()
        {
            Assert.Equal("contoso", LeftoverRules.NormalizeCompany("Contoso Ltd."));
            Assert.Equal("contoso", LeftoverRules.NormalizeCompany("Contoso, Inc."));
            Assert.Equal("深圳市某某", LeftoverRules.NormalizeCompany("深圳市某某科技有限公司"));
        }

        [Fact]
        public void ParseDate_ReadsRegistryFormat()
        {
            Assert.Equal(new DateTime(2025, 3, 7), AppScanner.ParseDate("20250307"));
            Assert.Null(AppScanner.ParseDate("garbage"));
            Assert.Null(AppScanner.ParseDate(""));
        }

        [Fact]
        public void IconFile_StripsIndexAndQuotes()
        {
            var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            Assert.Equal(notepad, AppScanner.IconFile("\"" + notepad + "\",0"), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(notepad, AppScanner.IconFile(notepad + ",-101"), StringComparer.OrdinalIgnoreCase);
            Assert.Null(AppScanner.IconFile(@"C:\nope\missing.exe,0"));
        }

        // ---- 卸载命令 ----

        [Fact]
        public void Msi_UsesUninstallSwitch()
        {
            var app = new InstalledApp
            {
                Name = "Test",
                KeyName = "{12345678-ABCD-ABCD-ABCD-1234567890AB}",
                UninstallString = "MsiExec.exe /I{12345678-ABCD-ABCD-ABCD-1234567890AB}",
                IsMsi = true,
            };
            var info = UninstallLauncher.BuildStartInfo(app);
            Assert.EndsWith("msiexec.exe", info.FileName, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("/x{12345678-ABCD-ABCD-ABCD-1234567890AB}", info.Arguments);
        }

        [Fact]
        public void MissingUninstaller_IsReported()
        {
            var app = new InstalledApp { Name = "Test", KeyName = "Test", UninstallString = "\"C:\\nope\\" + _name + "\\unins000.exe\" /x" };
            var ex = Assert.Throws<UninstallException>(() => UninstallLauncher.BuildStartInfo(app));
            Assert.Contains("不存在", ex.Message);
        }

        [Fact]
        public void PlainCommand_KeepsArguments()
        {
            var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            var app = new InstalledApp { Name = "Test", KeyName = "Test", UninstallString = "\"" + notepad + "\" /uninstall /log" };
            var info = UninstallLauncher.BuildStartInfo(app);
            Assert.Equal(notepad, info.FileName, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("/uninstall /log", info.Arguments);
        }

        // ---- 保护规则 ----

        [Fact]
        public void SystemAndSharedFolders_AreNeverDeletable()
        {
            Assert.False(LeftoverRules.IsDeletableFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
            Assert.False(LeftoverRules.IsDeletableFolder(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
            Assert.False(LeftoverRules.IsDeletableFolder(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
            Assert.False(LeftoverRules.IsDeletableFolder(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), installLocation: true));
            Assert.False(LeftoverRules.IsDeletableFolder(Path.GetPathRoot(Environment.SystemDirectory), installLocation: true));
            Assert.False(LeftoverRules.IsDeletableFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft")));
            Assert.False(LeftoverRules.IsDeletableFolder(Path.Combine(Path.GetTempPath(), "anything"))); // 不在查找范围内
        }

        [Theory]
        [InlineData(@"Software\Microsoft\Office", false)]
        [InlineData(@"Software\Classes\foo", false)]
        [InlineData(@"Software", false)]
        [InlineData(@"Software\Wow6432Node", false)]
        [InlineData(@"Software\Tencent", false)]      // 公共厂商键本身不删
        [InlineData(@"Software\Tencent\QQ", true)]
        [InlineData(@"Software\FooApp", true)]
        [InlineData(@"Software\Wow6432Node\FooApp", true)]
        [InlineData(@"System\CurrentControlSet\Services\x", false)]
        public void RegistryKeys_OnlyUnderSoftware(string subKey, bool expected)
        {
            Assert.Equal(expected, LeftoverCleaner.IsDeletableKey(new Leftover { Kind = LeftoverKind.RegistryKey, SubKey = subKey }));
        }

        // ---- 端到端 ----

        private InstalledApp RegisterFakeApp(bool withUninstaller)
        {
            Directory.CreateDirectory(_install);
            var uninstaller = Path.Combine(_install, "unins000.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), uninstaller);
            File.WriteAllText(Path.Combine(_install, "settings.ini"), "x");
            Directory.CreateDirectory(_roaming);
            File.WriteAllText(Path.Combine(_roaming, "user.json"), "{}");
            Directory.CreateDirectory(Path.Combine(_publisherDir, _name));
            File.WriteAllText(Path.Combine(_publisherDir, _name, "cache.bin"), "x");
            Directory.CreateDirectory(Path.GetDirectoryName(_shortcut));
            YCBox.Core.Startup.ShellLink.Create(_shortcut, Path.Combine(_install, "app.exe"), "");

            using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View))
            {
                using (var key = hkcu.CreateSubKey(InstalledApp.UninstallPath + "\\" + _keyName))
                {
                    key.SetValue("DisplayName", _name + " 1.2.3");
                    key.SetValue("DisplayVersion", "1.2.3");
                    key.SetValue("Publisher", _publisher + " Ltd.");
                    key.SetValue("InstallDate", "20250307");
                    key.SetValue("EstimatedSize", 2048, RegistryValueKind.DWord);
                    key.SetValue("InstallLocation", _install + "\\");
                    key.SetValue("UninstallString", withUninstaller ? "\"" + uninstaller + "\" /SILENT" : "\"C:\\nope\\unins000.exe\"");
                }
                using (var key = hkcu.CreateSubKey("Software\\" + _name))
                    key.SetValue("Path", _install);
                using (var key = hkcu.CreateSubKey("Software\\" + _publisher + "\\" + _name))
                    key.SetValue("Theme", "dark");
                using (var key = hkcu.CreateSubKey("Software\\" + _publisher + "\\Shared"))
                    key.SetValue("Theme", "dark");
            }

            var app = AppScanner.ScanHive(RegistryHive.CurrentUser, View).Single(a => a.KeyName == _keyName);
            return app;
        }

        [Fact]
        public void AppScanner_ReadsTheEntry()
        {
            var app = RegisterFakeApp(withUninstaller: true);
            Assert.Equal(_name + " 1.2.3", app.Name);
            Assert.Equal("1.2.3", app.Version);
            Assert.Equal(new DateTime(2025, 3, 7), app.InstallDate);
            Assert.Equal(2048L * 1024, app.SizeBytes);
            Assert.Equal(_install, app.InstallLocation, StringComparer.OrdinalIgnoreCase);
            Assert.True(app.CurrentUserOnly);
            Assert.False(app.UninstallerMissing);
            Assert.True(app.StillRegistered());
            Assert.Contains(AppScanner.Scan(), a => a.KeyName == _keyName);
        }

        [Fact]
        public void AppScanner_SkipsSystemComponents()
        {
            using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View))
            using (var key = hkcu.CreateSubKey(InstalledApp.UninstallPath + "\\" + _keyName))
            {
                key.SetValue("DisplayName", _name);
                key.SetValue("UninstallString", "x.exe");
                key.SetValue("SystemComponent", 1, RegistryValueKind.DWord);
            }
            Assert.DoesNotContain(AppScanner.ScanHive(RegistryHive.CurrentUser, View), a => a.KeyName == _keyName);
        }

        [Fact]
        public void Leftovers_AreFoundScoredAndCleaned()
        {
            var app = RegisterFakeApp(withUninstaller: false);
            Assert.True(app.UninstallerMissing);
            var all = AppScanner.Scan();
            var found = LeftoverScanner.Scan(app, all);

            Leftover Find(LeftoverKind kind, string path) =>
                found.SingleOrDefault(f => f.Kind == kind && string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

            var root = "HKEY_CURRENT_USER\\";
            var entry = Find(LeftoverKind.RegistryKey, root + InstalledApp.UninstallPath + "\\" + _keyName);
            var install = Find(LeftoverKind.Folder, _install);
            var roaming = Find(LeftoverKind.Folder, _roaming);
            var underPublisher = Find(LeftoverKind.Folder, Path.Combine(_publisherDir, _name));
            var softwareKey = Find(LeftoverKind.RegistryKey, root + "Software\\" + _name);
            var publisherKey = Find(LeftoverKind.RegistryKey, root + "Software\\" + _publisher + "\\" + _name);
            var shortcut = Find(LeftoverKind.Shortcut, _shortcut);
            var dump = string.Join("\n", found);

            Assert.True(entry != null && entry.Likely, dump);
            Assert.True(install != null && install.Likely, dump);
            Assert.True(roaming != null && roaming.Likely, dump);
            Assert.True(underPublisher != null && underPublisher.Likely, dump);
            Assert.True(softwareKey != null && softwareKey.Likely, dump);
            Assert.True(publisherKey != null && publisherKey.Likely, dump);
            Assert.True(shortcut != null && shortcut.Likely, dump);
            // 厂商的公共文件夹 / 键本身、里面别的东西不算
            Assert.Null(Find(LeftoverKind.Folder, _publisherDir));
            Assert.Null(Find(LeftoverKind.RegistryKey, root + "Software\\" + _publisher));
            Assert.Null(Find(LeftoverKind.RegistryKey, root + "Software\\" + _publisher + "\\Shared"));
            Assert.True(install.SizeBytes > 0);

            var result = LeftoverCleaner.DeleteAsync(new[] { entry, softwareKey, publisherKey, roaming, shortcut, install }, app.Name).Result;
            Assert.True(result.Failed == 0, string.Join("\n", result.Errors));
            Assert.Equal(6, result.Removed);
            Assert.False(app.StillRegistered());
            Assert.False(Directory.Exists(_install));
            Assert.False(Directory.Exists(_roaming));
            Assert.False(File.Exists(_shortcut));
            Assert.True(Directory.Exists(Path.Combine(_publisherDir, _name))); // 没选的不动
            using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, View))
            {
                Assert.Null(hkcu.OpenSubKey("Software\\" + _name));
                Assert.NotNull(hkcu.OpenSubKey("Software\\" + _publisher + "\\Shared"));
            }

            // 备份里有删掉的键，可以导回去
            Assert.NotNull(result.RegistryBackup);
            var backup = File.ReadAllText(result.RegistryBackup);
            Assert.StartsWith("Windows Registry Editor Version 5.00", backup);
            Assert.Contains(_keyName, backup);
            Assert.Contains("Software\\" + _name, backup);
            File.Delete(result.RegistryBackup);
        }

        [Fact]
        public void Leftovers_SkipFoldersOfOtherApps()
        {
            var app = RegisterFakeApp(withUninstaller: true);
            // 另一个软件装在同名文件夹里：不能当残留
            var other = new InstalledApp { Name = "Other thing", KeyName = "Other", InstallLocation = _roaming, Hive = RegistryHive.CurrentUser, View = View };
            var found = LeftoverScanner.Scan(app, new[] { app, other });
            Assert.DoesNotContain(found, f => string.Equals(f.Path, _roaming, StringComparison.OrdinalIgnoreCase));
        }
    }
}
