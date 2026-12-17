using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tests
{
    /// <summary>软件卸载页的分类、Windows 预装应用的读取和卸载命令、批量卸载后的残留合并。</summary>
    public class AppManagerTests
    {
        private static InstalledApp Desktop(string name, string publisher = null, long mb = 0, DateTime? date = null, bool missing = false) => new InstalledApp
        {
            Name = name,
            Publisher = publisher,
            SizeBytes = mb * 1024 * 1024,
            InstallDate = date,
            KeyName = name,
            UninstallString = missing ? @"""Z:\不存在\uninst.exe""" : @"""C:\Windows\System32\notepad.exe""",
            UninstallerFile = missing ? @"Z:\不存在\uninst.exe" : Path.Combine(Environment.SystemDirectory, "notepad.exe"),
        };

        private static InstalledApp Store(string package) => new InstalledApp
        {
            Name = package,
            PackageName = package,
            PackageFullName = package + "_1.0.0.0_x64__8wekyb3d8bbwe",
            KeyName = package,
        };

        [Fact]
        public void RecentMeansWithinThirtyDays()
        {
            var today = new DateTime(2025, 12, 10);
            Assert.True(AppCategories.IsRecent(Desktop("a", date: new DateTime(2025, 12, 10)), today));
            Assert.True(AppCategories.IsRecent(Desktop("a", date: new DateTime(2025, 11, 11)), today));
            Assert.False(AppCategories.IsRecent(Desktop("a", date: new DateTime(2025, 11, 10)), today));
            Assert.False(AppCategories.IsRecent(Desktop("a", date: new DateTime(2025, 12, 11)), today));
            Assert.False(AppCategories.IsRecent(Desktop("a"), today));
        }

        [Fact]
        public void LargeMeansFiveHundredMegabytes()
        {
            Assert.True(AppCategories.IsLarge(Desktop("a", mb: 500)));
            Assert.False(AppCategories.IsLarge(Desktop("a", mb: 499)));
        }

        [Theory]
        [InlineData("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.42.34433", null)]
        [InlineData("Microsoft .NET Runtime - 8.0.11 (x64)", "Microsoft Corporation")]
        [InlineData("Microsoft Edge WebView2 Runtime", "Microsoft Corporation")]
        [InlineData("NVIDIA 图形驱动程序 566.36", "NVIDIA Corporation")]
        [InlineData("NVIDIA PhysX 系统软件 9.23.1019", "NVIDIA Corporation")]
        [InlineData("Intel(R) Management Engine Components", "Intel Corporation")]
        [InlineData("Realtek Audio Console", "Realtek Semiconductor Corp.")]
        [InlineData("Java 8 Update 431", "Oracle Corporation")]
        [InlineData("DirectX 9.0c 运行库", null)]
        public void RecognizesDriversAndRuntimes(string name, string publisher)
        {
            Assert.True(AppCategories.IsDriverOrRuntime(Desktop(name, publisher)));
        }

        [Theory]
        [InlineData("微信", "腾讯科技(深圳)有限公司")]
        [InlineData("NVIDIA GeForce Experience", "NVIDIA Corporation")]
        [InlineData("7-Zip 24.08 (x64)", "Igor Pavlov")]
        [InlineData("Steam", "Valve Corporation")]
        [InlineData("Intellij IDEA", "JetBrains s.r.o.")]
        public void LeavesOrdinaryAppsOutOfDriverCategory(string name, string publisher)
        {
            Assert.False(AppCategories.IsDriverOrRuntime(Desktop(name, publisher)));
        }

        [Fact]
        public void StoreAppsOnlyInStoreCategory()
        {
            var today = new DateTime(2025, 12, 10);
            var store = Store("Microsoft.BingWeather");
            Assert.True(AppCategories.Contains(AppCategory.Store, store, today));
            Assert.False(AppCategories.Contains(AppCategory.All, store, today));
            Assert.False(AppCategories.Contains(AppCategory.Broken, store, today));
            Assert.False(store.UninstallerMissing);
            Assert.False(store.CurrentUserOnly);
            Assert.StartsWith("Store|", store.Key);

            var desktop = Desktop("微信");
            Assert.True(AppCategories.Contains(AppCategory.All, desktop, today));
            Assert.False(AppCategories.Contains(AppCategory.Store, desktop, today));
        }

        [Fact]
        public void BrokenCategoryIsMissingUninstaller()
        {
            var today = DateTime.Today;
            Assert.True(AppCategories.Contains(AppCategory.Broken, Desktop("迅雷", missing: true), today));
        }

        [Fact]
        public void CatalogKnowsCommonStoreApps()
        {
            Assert.Equal("天气", StoreAppCatalog.Find("Microsoft.BingWeather").Name);
            Assert.Null(StoreAppCatalog.Find("Microsoft.BingWeather").KeepReason);
            Assert.NotNull(StoreAppCatalog.Find("Microsoft.WindowsStore").KeepReason);
            Assert.NotNull(StoreAppCatalog.Find("microsoft.windowsstore"));
            Assert.Equal("语言包", StoreAppCatalog.Find("Microsoft.LanguageExperiencePackzh-CN").Name);
            Assert.Null(StoreAppCatalog.Find("SomeVendor.SomeApp"));
            Assert.Null(StoreAppCatalog.Find(null));
        }

        [Fact]
        public void ParsesPowerShellPackageList()
        {
            const string json = "\uFEFF[{\"Name\":\"Microsoft.BingWeather\",\"FullName\":\"Microsoft.BingWeather_4.53.61981.0_x64__8wekyb3d8bbwe\",\"Version\":\"4.53.61981.0\",\"Location\":\"C:\\\\Program Files\\\\WindowsApps\\\\Microsoft.BingWeather_4.53.61981.0_x64__8wekyb3d8bbwe\"}," +
                                "{\"Name\":\"Evil\",\"FullName\":\"Evil'; Remove-Item C:\\\\ -Recurse; '\",\"Version\":\"1\",\"Location\":null}," +
                                "{\"Name\":null,\"FullName\":\"x\"}]";
            var list = StoreApps.ParseList(json);
            var p = Assert.Single(list);
            Assert.Equal("Microsoft.BingWeather", p.Name);
            Assert.Equal("4.53.61981.0", p.Version);
            Assert.EndsWith("8wekyb3d8bbwe", p.Location);
        }

        [Fact]
        public void ParsesSinglePackageAndEmptyOutput()
        {
            Assert.Single(StoreApps.ParseList("{\"Name\":\"A.B\",\"FullName\":\"A.B_1.0.0.0_x64__abc\"}"));
            Assert.Empty(StoreApps.ParseList("[]"));
            Assert.Empty(StoreApps.ParseList(""));
            Assert.Empty(StoreApps.ParseList(null));
        }

        [Fact]
        public void RemoveScriptOnlyAcceptsPackageNames()
        {
            var script = StoreApps.RemoveScript("Microsoft.BingWeather_4.53.61981.0_x64__8wekyb3d8bbwe");
            Assert.Contains("Remove-AppxPackage -Package 'Microsoft.BingWeather_4.53.61981.0_x64__8wekyb3d8bbwe'", script);
            Assert.Throws<UninstallException>(() => StoreApps.RemoveScript("a'; Remove-Item C:\\ -Recurse; 'b"));
            Assert.Throws<UninstallException>(() => StoreApps.RemoveScript("a b"));
            Assert.Throws<UninstallException>(() => StoreApps.RemoveScript(null));
        }

        [Fact]
        public void ReadsManifestPropertiesWhateverTheNamespace()
        {
            const string xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                               "<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\" xmlns:uap=\"http://schemas.microsoft.com/appx/manifest/uap/windows10\">" +
                               "<Identity Name=\"Microsoft.BingWeather\" Publisher=\"CN=Microsoft Corporation\" Version=\"4.53.61981.0\" />" +
                               "<Properties><DisplayName>ms-resource:ApplicationTitleWithBranding</DisplayName>" +
                               "<PublisherDisplayName>Microsoft Corporation</PublisherDisplayName><Logo>Assets\\StoreLogo.png</Logo></Properties>" +
                               "</Package>";
            var m = StoreApps.ParseManifest(xml);
            Assert.Equal("ms-resource:ApplicationTitleWithBranding", m.DisplayName);
            Assert.Equal("Microsoft Corporation", m.PublisherDisplayName);
            Assert.Equal(@"Assets\StoreLogo.png", m.Logo);
            Assert.Null(StoreApps.ParseManifest("<Package />"));
        }

        [Fact]
        public void BuildsResourceLookups()
        {
            const string full = "Microsoft.BingWeather_4.53.61981.0_x64__8wekyb3d8bbwe";
            Assert.Equal(new[]
            {
                "@{" + full + "?ms-resource://Microsoft.BingWeather/resources/AppTitle}",
                "@{" + full + "?ms-resource://Microsoft.BingWeather/AppTitle}",
            }, StoreApps.ResourceSources(full, "Microsoft.BingWeather", "ms-resource:AppTitle").ToArray());
            Assert.Equal(new[] { "@{" + full + "?ms-resource://Microsoft.BingWeather/Strings/AppTitle}" },
                StoreApps.ResourceSources(full, "Microsoft.BingWeather", "ms-resource:/Strings/AppTitle").ToArray());
            Assert.Equal(new[] { "@{" + full + "?ms-resource://Other/resources/Title}" },
                StoreApps.ResourceSources(full, "Microsoft.BingWeather", "ms-resource://Other/resources/Title").ToArray());
            Assert.Equal("@{" + full + "?ms-resource://Microsoft.BingWeather/Strings/AppTitle}",
                StoreApps.ResourceSources(full, "Microsoft.BingWeather", "ms-resource:Strings/AppTitle").First());
        }

        [Fact]
        public void FindsScaledLogoAndSkipsHighContrast()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"Assets\StoreLogo.contrast-black_scale-100.png");
                temp.CreateFile(@"Assets\StoreLogo.scale-200.png");
                var scale100 = temp.CreateFile(@"Assets\StoreLogo.scale-100.png");
                Assert.Equal(scale100, StoreApps.ResolveLogo(temp.Path, @"Assets\StoreLogo.png"));

                var exact = temp.CreateFile(@"Images\Logo.png");
                Assert.Equal(exact, StoreApps.ResolveLogo(temp.Path, @"Images\Logo.png"));

                var only = temp.CreateFile(@"Other\Icon.scale-400.png");
                Assert.Equal(only, StoreApps.ResolveLogo(temp.Path, @"Other\Icon.png"));

                Assert.Null(StoreApps.ResolveLogo(temp.Path, @"Missing\Logo.png"));
                Assert.Null(StoreApps.ResolveLogo(temp.Path, @"..\outside.png"));
                Assert.Null(StoreApps.ResolveLogo(temp.Path, @"C:\Windows\logo.png"));
            }
        }

        [Fact]
        public void MergesLeftoversOfSeveralAppsWithoutDuplicates()
        {
            var a = Desktop("百度网盘");
            var b = Desktop("百度输入法");
            Leftover L(LeftoverKind kind, string path, int score) => new Leftover { Kind = kind, Path = path, Score = score };
            var merged = LeftoverScanner.Merge(new[]
            {
                new KeyValuePair<InstalledApp, List<Leftover>>(a, new List<Leftover>
                {
                    L(LeftoverKind.Folder, @"C:\Users\U\AppData\Roaming\baidu\BaiduNetdisk", 8),
                    L(LeftoverKind.RegistryKey, @"HKEY_CURRENT_USER\Software\Baidu", 2),
                }),
                new KeyValuePair<InstalledApp, List<Leftover>>(b, new List<Leftover>
                {
                    L(LeftoverKind.RegistryKey, @"HKEY_CURRENT_USER\Software\baidu\", 5),
                    L(LeftoverKind.Folder, @"C:\Users\U\AppData\Roaming\baidu\BaiduPinyin", 6),
                }),
            });
            Assert.Equal(3, merged.Count);
            Assert.Same(a, merged[0].App);
            var shared = merged[1];
            Assert.Equal(5, shared.Score);
            Assert.Same(b, shared.App);
            Assert.Same(b, merged[2].App);
        }
    }
}
