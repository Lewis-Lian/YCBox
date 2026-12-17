using System;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Tools;
using YCBox.Core.Update;

namespace YCBox.Core.Tests
{
    /// <summary>数据放在程序文件夹（搬家、改写备份清单里的路径）、国内镜像下载地址、更新不覆盖用户文件夹。</summary>
    public class PortableTests
    {
        [Fact]
        public void UsesPreferredDataRootWhenWritable()
        {
            using (var temp = new TempDirectory())
            {
                var preferred = Path.Combine(temp.Path, "app", "Data");
                Assert.Equal(preferred, AppPaths.ResolveDataRoot(preferred, Path.Combine(temp.Path, "fallback")));
                Assert.True(Directory.Exists(preferred));
                Assert.Empty(Directory.GetFileSystemEntries(preferred));
            }
        }

        [Fact]
        public void FallsBackWhenDataRootCannotBeCreated()
        {
            using (var temp = new TempDirectory())
            {
                // 同名文件挡住了文件夹
                var blocker = temp.CreateFile("app");
                var fallback = Path.Combine(temp.Path, "fallback");
                Assert.Equal(fallback, AppPaths.ResolveDataRoot(Path.Combine(blocker, "Data"), fallback));
            }
        }

        [Fact]
        public void MovesLegacyDataAndRewritesBackupPaths()
        {
            using (var temp = new TempDirectory())
            {
                var old = Path.Combine(temp.Path, "Local", "YCBox");
                var data = Path.Combine(temp.Path, "app", "Data");
                Directory.CreateDirectory(Path.Combine(old, "流氓软件克星数据", "backups", "b1"));
                File.WriteAllText(Path.Combine(old, "settings.json"), "{\"StartPage\": 3}");
                File.WriteAllText(Path.Combine(old, "PrinterFix.txt"), "old");
                var batchPath = Path.Combine(old, "流氓软件克星数据", "backups", "b1");
                var manifest = Path.Combine(batchPath, "manifest.json");
                File.WriteAllText(manifest, "{\"Path\":\"" + batchPath.Replace("\\", "\\\\") + "\",\"Other\":\"C:\\\\Windows\"}");
                Directory.CreateDirectory(Path.Combine(old, "Tools", "Rufus"));
                File.WriteAllText(Path.Combine(old, "Tools", "Rufus", "rufus.exe"), "exe");

                // 新位置已有的文件不覆盖
                Directory.CreateDirectory(data);
                File.WriteAllText(Path.Combine(data, "PrinterFix.txt"), "new");

                AppPaths.MigrateData(old, data);

                Assert.Equal("{\"StartPage\": 3}", File.ReadAllText(Path.Combine(data, "settings.json")));
                Assert.Equal("new", File.ReadAllText(Path.Combine(data, "PrinterFix.txt")));
                Assert.True(File.Exists(Path.Combine(old, "PrinterFix.txt")));
                Assert.False(File.Exists(Path.Combine(old, "settings.json")));

                var moved = File.ReadAllText(Path.Combine(data, "流氓软件克星数据", "backups", "b1", "manifest.json"));
                var newBatch = Path.Combine(data, "流氓软件克星数据", "backups", "b1");
                Assert.Contains(newBatch.Replace("\\", "\\\\"), moved);
                Assert.DoesNotContain(old.Replace("\\", "\\\\"), moved);
                Assert.Contains("C:\\\\Windows", moved);

                // 下载的工具由 ToolCatalog 自己搬
                Assert.True(Directory.Exists(Path.Combine(old, "Tools", "Rufus")));
                Assert.False(Directory.Exists(Path.Combine(data, "Tools")));
            }
        }

        [Fact]
        public void MigrationIsNoOpWithoutLegacyData()
        {
            using (var temp = new TempDirectory())
            {
                var data = Path.Combine(temp.Path, "Data");
                AppPaths.MigrateData(Path.Combine(temp.Path, "missing"), data);
                Assert.False(Directory.Exists(data));
            }
        }

        [Fact]
        public void ParsesMirrorTagFolders()
        {
            const string html =
                "<a href=\"../\">..</a><a href=\"./v4.15/\">v4.15/</a><a href=\"./v4.16/\">v4.16/</a>" +
                "<a href=\"./v4.9/\">v4.9/</a><a href=\"./latest/\">latest/</a><a href=\"v11.10.32.0/\">x</a>";
            Assert.Equal("v11.10.32.0", ToolCatalog.ParseMirrorTags(html));
            Assert.Equal("v4.16", ToolCatalog.ParseMirrorTags(html.Replace("<a href=\"v11.10.32.0/\">x</a>", "")));
            Assert.Null(ToolCatalog.ParseMirrorTags("<a href=\"../\">..</a>"));
            Assert.Null(ToolCatalog.ParseMirrorTags(null));
        }

        [Fact]
        public void BuildsMirrorUrlsAndOrdersSources()
        {
            var rufus = ToolCatalog.RufusRelease("v4.16", "x64");
            Assert.Equal(new[]
            {
                "https://mirrors.sdu.edu.cn/github-release/pbatard_rufus/v4.16/rufus-4.16p.exe",
                "https://mirror.nju.edu.cn/github-release/pbatard/rufus/LatestRelease/rufus-4.16p.exe",
            }, rufus.Mirrors.Select(u => u.AbsoluteUri));
            Assert.Equal(rufus.Mirrors.Concat(new[] { rufus.Url }), rufus.Sources(true));
            Assert.Equal(new[] { rufus.Url }.Concat(rufus.Mirrors), rufus.Sources(false));

            // 镜像站只有最新版，Win7 用的 3.22 只走官方
            Assert.Empty(ToolCatalog.RufusRelease("v3.22", "x86").Mirrors);

            var otp = ToolCatalog.OfficeToolRelease("v11.10.32.0", "x64");
            Assert.Equal("https://mirrors.sdu.edu.cn/github-release/YerongAI_Office-Tool/v11.10.32.0/Office_Tool_with_runtime_v11.10.32.0_x64.zip", otp.Mirrors[0].AbsoluteUri);

            // 镜像地址都在允许的下载域名里
            foreach (var id in new[] { "rufus", "officetoolplus" })
            {
                var tool = ToolCatalog.All.Single(t => t.Id == id);
                var release = id == "rufus" ? rufus : otp;
                Assert.All(release.Sources(true), u => Assert.True(ToolInstaller.IsAllowed(u, tool.Hosts), u.ToString()));
            }
        }

        [Fact]
        public void UpdateNeverOverwritesUserFolders()
        {
            Assert.True(UpdateInstaller.IsUserFolder(@"Data\settings.json"));
            Assert.True(UpdateInstaller.IsUserFolder(@"tools\Rufus\rufus.exe"));
            Assert.True(UpdateInstaller.IsUserFolder(@"_update\1.0.0\x.zip"));
            Assert.False(UpdateInstaller.IsUserFolder("YCBox.exe"));
            Assert.False(UpdateInstaller.IsUserFolder(@"Rules\Winapp2.ini"));

            using (var temp = new TempDirectory())
            {
                var payload = Path.Combine(temp.Path, "payload");
                var target = Path.Combine(temp.Path, "app");
                Directory.CreateDirectory(Path.Combine(payload, "Data"));
                File.WriteAllText(Path.Combine(payload, "YCBox.exe"), "new");
                File.WriteAllText(Path.Combine(payload, "Data", "settings.json"), "{}");
                Directory.CreateDirectory(Path.Combine(target, "Data"));
                File.WriteAllText(Path.Combine(target, "YCBox.exe"), "old");
                File.WriteAllText(Path.Combine(target, "Data", "settings.json"), "mine");

                Assert.Equal(1, UpdateInstaller.Apply(payload, target, Path.Combine(temp.Path, "backup")));
                Assert.Equal("new", File.ReadAllText(Path.Combine(target, "YCBox.exe")));
                Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "Data", "settings.json")));
            }
        }

        [Fact]
        public void PortableBuildIsNotInstalled()
        {
            using (var temp = new TempDirectory())
            {
                Assert.False(InstallRegistration.IsInstalled(temp.Path));
                temp.CreateFile("unins000.exe");
                Assert.True(InstallRegistration.IsInstalled(temp.Path));
                Assert.True(InstallRegistration.SameDir(temp.Path + "\\", temp.Path));
                Assert.False(InstallRegistration.SameDir(null, temp.Path));
            }
        }
    }
}
