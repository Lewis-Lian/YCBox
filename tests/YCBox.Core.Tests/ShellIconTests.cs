using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Xunit;
using YCBox.Core.ShellIcons;

namespace YCBox.Core.Tests
{
    /// <summary>外壳图标：在 HKCU\Software\YCBoxTests 下模拟 HKCU / HKLM 的注册表，不碰真实的此电脑和导航栏。</summary>
    [Collection("RogueRules")]
    public class ShellIconTests : IDisposable
    {
        private readonly string _root = @"Software\YCBoxTests\ShellIcons-" + Guid.NewGuid().ToString("N");
        private readonly TempDirectory _temp = new TempDirectory();
        private const string Windows = @"C:\Windows";

        public void Dispose()
        {
            Registry.CurrentUser.DeleteSubKeyTree(_root, false);
            _temp.Dispose();
        }

        private ShellIconService Service() =>
            new ShellIconService((hive, view) => Registry.CurrentUser.CreateSubKey(_root + "\\" + hive + view, true), _temp.Path, Windows);

        private RegistryKey Key(string hive, string path) => Registry.CurrentUser.CreateSubKey(_root + "\\" + hive + "64\\" + path, true);

        private const string ThisPc = @"Software\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace";
        private const string Desktop = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace";
        private const string Classes = @"Software\Classes\CLSID";

        private const string Netdisk = "{11111111-2222-3333-4444-555555555555}";
        private const string SystemDocs = "{D3162B92-9365-467A-956B-92703ACA08AF}";
        private const string SystemHosted = "{22222222-3333-4444-5555-666666666666}";
        private const string NavCloud = "{33333333-4444-5555-6666-777777777777}";
        private const string Unpinned = "{44444444-5555-6666-7777-888888888888}";

        private void Arrange()
        {
            // 此电脑：一个第三方网盘、一个系统“文档”、一个用系统组件又认不出厂商的
            using (var k = Key("HKCU", ThisPc + "\\" + Netdisk))
            {
                k.SetValue("", "示例网盘");
                k.SetValue("Extra", new byte[] { 1, 2, 3 }, RegistryValueKind.Binary);
                using (var sub = k.CreateSubKey("Sub"))
                    sub.SetValue("Count", 7, RegistryValueKind.DWord);
            }
            using (var k = Key("HKCU", Classes + "\\" + Netdisk + "\\InprocServer32"))
                k.SetValue("", @"C:\Program Files\Example Netdisk\shellext.dll");
            using (Key("HKLM", ThisPc + "\\" + SystemDocs)) { }
            using (Key("HKLM", ThisPc + "\\DelegateFolders")) { }
            using (Key("HKLM", ThisPc + "\\" + SystemHosted)) { }
            using (var k = Key("HKLM", Classes + "\\" + SystemHosted + "\\InprocServer32"))
                k.SetValue("", @"C:\Windows\System32\shdocvw.dll");

            // 导航栏：一个固定了的网盘文件夹（系统组件宿主 + 指向 D 盘的同步目录），一个没固定的
            using (Key("HKCU", Desktop + "\\" + NavCloud)) { }
            using (var k = Key("HKCU", Classes + "\\" + NavCloud))
            {
                k.SetValue("", "示例云盘");
                k.SetValue("System.IsPinnedToNameSpaceTree", 1, RegistryValueKind.DWord);
                using (var server = k.CreateSubKey("InprocServer32"))
                    server.SetValue("", @"%SystemRoot%\System32\shell32.dll", RegistryValueKind.ExpandString);
                using (var bag = k.CreateSubKey(@"Instance\InitPropertyBag"))
                    bag.SetValue("TargetFolderPath", @"D:\Example Cloud");
            }
            using (Key("HKCU", Desktop + "\\" + Unpinned)) { }
            using (var k = Key("HKCU", Classes + "\\" + Unpinned))
                k.SetValue("System.IsPinnedToNameSpaceTree", 0, RegistryValueKind.DWord);
        }

        [Fact]
        public void ListsOnlyThirdPartyIcons()
        {
            Arrange();
            var list = Service().Enumerate(out var system);
            Assert.Equal(new[] { Netdisk, NavCloud }, list.Select(e => e.Clsid).OrderBy(c => c).ToArray());
            Assert.Equal(2, system); // 系统“文档”和系统组件宿主；DelegateFolders 不是 CLSID
            var netdisk = list.Single(e => e.Clsid == Netdisk);
            Assert.Equal(ShellIconPlace.ThisPC, netdisk.Place);
            Assert.Equal("示例网盘", netdisk.Name);
            Assert.True(netdisk.IsBroken); // 组件文件不存在
            var cloud = list.Single(e => e.Clsid == NavCloud);
            Assert.Equal(ShellIconPlace.NavigationPane, cloud.Place);
            Assert.Equal(@"D:\Example Cloud", cloud.TargetFolder);
            Assert.Equal("当前用户", cloud.ScopeText);
        }

        [Fact]
        public void KnownVendorIsNeverTreatedAsSystem()
        {
            Arrange();
            using (var k = Key("HKLM", ThisPc + "\\" + SystemHosted))
                k.SetValue("", "百度网盘");
            var list = Service().Enumerate(out _);
            var entry = list.Single(e => e.Clsid == SystemHosted);
            Assert.Equal("百度 / 百度网盘", entry.Vendor);
            Assert.Equal("所有用户 · 64 位", entry.ScopeText);
        }

        [Fact]
        public void HideAndRestoreThisPcIcon()
        {
            Arrange();
            var service = Service();
            var entry = service.Enumerate(out _).Single(e => e.Clsid == Netdisk);
            service.Hide(entry);
            Assert.True(entry.IsHidden);
            using (var k = Registry.CurrentUser.OpenSubKey(_root + "\\HKCU64\\" + ThisPc + "\\" + Netdisk))
                Assert.Null(k);

            // 隐藏后仍然列出（来自备份），可以恢复
            var again = service.Enumerate(out _).Single(e => e.Clsid == Netdisk);
            Assert.True(again.IsHidden);
            service.Restore(again);
            using (var k = Registry.CurrentUser.OpenSubKey(_root + "\\HKCU64\\" + ThisPc + "\\" + Netdisk))
            {
                Assert.Equal("示例网盘", k.GetValue(""));
                Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])k.GetValue("Extra"));
                using (var sub = k.OpenSubKey("Sub"))
                    Assert.Equal(7, sub.GetValue("Count"));
            }
            Assert.Empty(Directory.GetDirectories(_temp.Path));
            Assert.False(service.Enumerate(out _).Single(e => e.Clsid == Netdisk).IsHidden);
        }

        [Fact]
        public void HideAndRestoreNavigationIcon()
        {
            Arrange();
            var service = Service();
            var entry = service.Enumerate(out _).Single(e => e.Clsid == NavCloud);
            service.Hide(entry);
            using (var k = Key("HKCU", Classes + "\\" + NavCloud))
                Assert.Equal(0, k.GetValue("System.IsPinnedToNameSpaceTree"));
            // Desktop\NameSpace 的子项不动
            using (var k = Registry.CurrentUser.OpenSubKey(_root + "\\HKCU64\\" + Desktop + "\\" + NavCloud))
                Assert.NotNull(k);

            var hidden = service.Enumerate(out _).Single(e => e.Clsid == NavCloud);
            Assert.True(hidden.IsHidden);
            service.Restore(hidden);
            using (var k = Key("HKCU", Classes + "\\" + NavCloud))
                Assert.Equal(1, k.GetValue("System.IsPinnedToNameSpaceTree"));
        }

        [Fact]
        public void IconAddedBackDropsOldBackup()
        {
            Arrange();
            var service = Service();
            service.Hide(service.Enumerate(out _).Single(e => e.Clsid == Netdisk));
            // 软件又把图标加了回来
            using (var k = Key("HKCU", ThisPc + "\\" + Netdisk))
                k.SetValue("", "示例网盘");
            var entry = service.Enumerate(out _).Single(e => e.Clsid == Netdisk);
            Assert.False(entry.IsHidden);
            Assert.Empty(Directory.GetDirectories(_temp.Path));
        }

        [Fact]
        public void RefusesWindowsIcons()
        {
            Arrange();
            var service = Service();
            var entry = new ShellIconEntry { Place = ShellIconPlace.ThisPC, Hive = "HKLM", View = "64", Clsid = SystemDocs, Name = "文档" };
            Assert.Throws<InvalidOperationException>(() => service.Hide(entry));
            using (var k = Registry.CurrentUser.OpenSubKey(_root + "\\HKLM64\\" + ThisPc + "\\" + SystemDocs))
                Assert.NotNull(k);
        }

        [Fact]
        public void HelperParsing()
        {
            Assert.Equal(@"C:\x\a.dll", ShellIconService.IconPath(@"""C:\x\a.dll"",-101"));
            Assert.Equal(@"C:\x\a.ico", ShellIconService.IconPath(@"C:\x\a.ico"));
            Assert.Equal("{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}", ShellIconService.NormalizeClsid("{0db7e03f-fc29-4dc6-9020-ff41b59e513a}"));
            Assert.Null(ShellIconService.NormalizeClsid("DelegateFolders"));
            Assert.True(YCBox.Core.Rogue.RogueRules.ContainsPattern("115网盘", "115"));
            Assert.False(YCBox.Core.Rogue.RogueRules.ContainsPattern(@"C:\x\e1150.dll", "115"));
        }

        [Fact]
        public void RealRegistryEnumerates()
        {
            // 真实注册表只读：不抛异常，Windows 自带的“文档”等不会列出来
            var list = new ShellIconService().Enumerate(out var system);
            Assert.DoesNotContain(list, e => ShellIconService.WindowsClsids.Contains(e.Clsid) && !e.IsHidden);
            Assert.True(system >= 0);
        }
    }
}
