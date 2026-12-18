using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;
using YCBox.Core.Printing;
using YCBox.Core.Tools;

namespace YCBox.Core.Tests
{
    /// <summary>常用工具：找下载地址、解压、保留设置文件；共享打印修复的备份格式（不联网、不改注册表）。</summary>
    public class ToolsTests
    {
        private static readonly Uri EverythingPage = new Uri("https://www.voidtools.com/downloads/");

        [Fact]
        public void FindsEverythingPortableZip()
        {
            const string html =
                "<a href=\"/Everything-1.4.1.1032.x86-Setup.exe\">安装版</a>" +
                "<a href=\"/Everything-1.4.1.1032.x64-Setup.exe\">安装版</a>" +
                "<a href=\"/Everything-1.4.1.1032.x86.zip\">x86</a>" +
                "<a href=\"/Everything-1.4.1.1032.x64.zip\">x64</a>";

            var x64 = ToolCatalog.ParseEverything(html, EverythingPage, "x64");
            Assert.Equal("1.4.1.1032", x64.Version);
            Assert.Equal("https://www.voidtools.com/Everything-1.4.1.1032.x64.zip", x64.Url.AbsoluteUri);
            Assert.Equal(PackageKind.Zip, x64.Kind);

            Assert.EndsWith(".x86.zip", ToolCatalog.ParseEverything(html, EverythingPage, "x86").Url.AbsoluteUri);
            // ARM64 没有对应版本时用 x64 版
            Assert.EndsWith(".x64.zip", ToolCatalog.ParseEverything(html, EverythingPage, "arm64").Url.AbsoluteUri);

            // 别的网站、HTTP 都不接受
            Assert.Null(ToolCatalog.ParseEverything("<a href=\"https://evil.example/Everything-1.4.1.1032.x64.zip\">", EverythingPage, "x64"));
            Assert.Null(ToolCatalog.ParseEverything("<a href=\"http://www.voidtools.com/Everything-1.4.1.1032.x64.zip\">", EverythingPage, "x64"));
            Assert.Null(ToolCatalog.ParseEverything("<html>改版了</html>", EverythingPage, "x64"));
            Assert.Null(ToolCatalog.ParseEverything(null, EverythingPage, "x64"));
        }

        [Fact]
        public void ParsesLatestTagFromRedirect()
        {
            Assert.Equal("v4.16", ToolCatalog.ParseLatestTag(new Uri("https://github.com/pbatard/rufus/releases/tag/v4.16"), "pbatard/rufus"));
            Assert.Equal("v11.10.32.0", ToolCatalog.ParseLatestTag(new Uri("/YerongAI/Office-Tool/releases/tag/v11.10.32.0", UriKind.Relative), "YerongAI/Office-Tool"));

            Assert.Null(ToolCatalog.ParseLatestTag(new Uri("https://github.com/someone/rufus/releases/tag/v4.16"), "pbatard/rufus"));
            Assert.Null(ToolCatalog.ParseLatestTag(new Uri("https://evil.example/pbatard/rufus/releases/tag/v4.16"), "pbatard/rufus"));
            Assert.Null(ToolCatalog.ParseLatestTag(new Uri("http://github.com/pbatard/rufus/releases/tag/v4.16"), "pbatard/rufus"));
            Assert.Null(ToolCatalog.ParseLatestTag(new Uri("https://github.com/pbatard/rufus/releases"), "pbatard/rufus"));
            Assert.Null(ToolCatalog.ParseLatestTag(new Uri("https://github.com/pbatard/rufus/releases/tag/v4.16%2F..%2Fx"), "pbatard/rufus"));
            Assert.Null(ToolCatalog.ParseLatestTag(null, "pbatard/rufus"));
        }

        [Fact]
        public void BuildsGitHubDownloadUrls()
        {
            Assert.Equal("https://github.com/pbatard/rufus/releases/download/v4.16/rufus-4.16p.exe", ToolCatalog.RufusRelease("v4.16", "x64").Url.AbsoluteUri);
            Assert.Equal("https://github.com/pbatard/rufus/releases/download/v4.16/rufus-4.16_x86.exe", ToolCatalog.RufusRelease("v4.16", "x86").Url.AbsoluteUri);
            Assert.Equal("https://github.com/pbatard/rufus/releases/download/v4.16/rufus-4.16_arm64.exe", ToolCatalog.RufusRelease("v4.16", "arm64").Url.AbsoluteUri);
            var win7 = ToolCatalog.RufusRelease("v3.22", "x86");
            Assert.Equal("3.22", win7.Version);
            Assert.Equal("https://github.com/pbatard/rufus/releases/download/v3.22/rufus-3.22p.exe", win7.Url.AbsoluteUri);
            Assert.Equal(PackageKind.Exe, win7.Kind);

            var otp = ToolCatalog.OfficeToolRelease("v11.10.32.0", "x64");
            Assert.Equal("11.10.32.0", otp.Version);
            Assert.Equal("https://github.com/YerongAI/Office-Tool/releases/download/v11.10.32.0/Office_Tool_with_runtime_v11.10.32.0_x64.zip", otp.Url.AbsoluteUri);
            Assert.EndsWith("_arm64.zip", ToolCatalog.OfficeToolRelease("v11.10.32.0", "arm64").Url.AbsoluteUri);
        }

        [Fact]
        public void ComparesVersions()
        {
            Assert.True(ToolCatalog.IsNewer("4.16", "4.15"));
            Assert.True(ToolCatalog.IsNewer("1.4.1.1032", null));
            Assert.False(ToolCatalog.IsNewer("4.16", "4.16"));
            Assert.False(ToolCatalog.IsNewer("4.9", "4.16"));
            Assert.False(ToolCatalog.IsNewer(null, "4.16"));
            Assert.True(ToolCatalog.IsNewer("beta", "alpha"));
        }

        [Fact]
        public void CatalogIsComplete()
        {
            var ids = ToolCatalog.All.Select(t => t.Id).ToArray();
            Assert.Equal(new[] { "everything", "rufus", "officetoolplus", "hibit", "libreoffice" }, ids);
            foreach (var tool in ToolCatalog.All)
            {
                Assert.StartsWith("https://", tool.Homepage);
                Assert.False(string.IsNullOrEmpty(tool.Summary));
                Assert.StartsWith(ToolCatalog.Root, tool.ExePath);
            }
            // 只有 HiBit Uninstaller 没有数字签名
            Assert.Equal(new[] { "hibit" }, ToolCatalog.All.Where(t => t.Signer == null).Select(t => t.Id).ToArray());
            Assert.Equal(Uninstall.HiBitTool.ExePath, ToolCatalog.All.Single(t => t.Id == "hibit").ExePath);
        }

        [Fact]
        public void ExtractsZipAndFlattensSingleFolder()
        {
            using (var temp = new TempDirectory())
            {
                var zip = Path.Combine(temp.Path, "otp.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    archive.CreateEntry("Office Tool/");
                    Write(archive, "Office Tool/Office Tool Plus.exe", "exe");
                    Write(archive, "Office Tool/shared/a.dll", "dll");
                }
                var target = Path.Combine(temp.Path, "out");
                Directory.CreateDirectory(target);
                ToolInstaller.ExtractZip(zip, target);
                Assert.True(File.Exists(Path.Combine(target, "Office Tool Plus.exe")));
                Assert.True(File.Exists(Path.Combine(target, "shared", "a.dll")));

                // 两个文件在顶层：原样解压
                var flat = Path.Combine(temp.Path, "ev.zip");
                using (var archive = ZipFile.Open(flat, ZipArchiveMode.Create))
                {
                    Write(archive, "everything.exe", "exe");
                    Write(archive, "Everything.lng", "lng");
                }
                var target2 = Path.Combine(temp.Path, "out2");
                Directory.CreateDirectory(target2);
                ToolInstaller.ExtractZip(flat, target2);
                Assert.True(File.Exists(Path.Combine(target2, "everything.exe")));
                Assert.True(File.Exists(Path.Combine(target2, "Everything.lng")));
            }
        }

        [Fact]
        public void RejectsZipSlip()
        {
            using (var temp = new TempDirectory())
            {
                var zip = Path.Combine(temp.Path, "bad.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    Write(archive, "ok.txt", "ok");
                    Write(archive, "../escape.txt", "bad");
                }
                var target = Path.Combine(temp.Path, "out");
                Directory.CreateDirectory(target);
                Assert.Throws<InvalidDataException>(() => ToolInstaller.ExtractZip(zip, target));
                Assert.False(File.Exists(Path.Combine(temp.Path, "escape.txt")));
            }
        }

        [Fact]
        public void FindsCommonTopFolder()
        {
            Assert.Equal("A/", ToolInstaller.CommonTopFolder(new[] { "A/", "A/x.exe", "A/b/c.dll" }));
            Assert.Null(ToolInstaller.CommonTopFolder(new[] { "A/x.exe", "B/y.exe" }));
            Assert.Null(ToolInstaller.CommonTopFolder(new[] { "x.exe", "A/y.exe" }));
            Assert.Null(ToolInstaller.CommonTopFolder(new string[0]));
        }

        [Fact]
        public void KeepsToolSettingsOnUpdate()
        {
            using (var temp = new TempDirectory())
            {
                var oldDir = Path.Combine(temp.Path, "old");
                var newDir = Path.Combine(temp.Path, "new");
                File.WriteAllText(temp.CreateFile(@"old\everything.exe"), "old exe");
                File.WriteAllText(temp.CreateFile(@"old\Everything.ini"), "settings");
                File.WriteAllText(temp.CreateFile(@"old\data\Everything.db"), "index");
                File.WriteAllText(temp.CreateFile(@"old\version.txt"), "1.0");
                File.WriteAllText(temp.CreateFile(@"new\everything.exe"), "new exe");
                File.WriteAllText(temp.CreateFile(@"new\version.txt"), "2.0");

                ToolInstaller.KeepUserFiles(oldDir, newDir);

                Assert.Equal("new exe", File.ReadAllText(Path.Combine(newDir, "everything.exe")));
                Assert.Equal("2.0", File.ReadAllText(Path.Combine(newDir, "version.txt")));
                Assert.Equal("settings", File.ReadAllText(Path.Combine(newDir, "Everything.ini")));
                Assert.Equal("index", File.ReadAllText(Path.Combine(newDir, "data", "Everything.db")));
            }
        }

        [Fact]
        public void ChecksHosts()
        {
            var hosts = new[] { "github.com", "release-assets.githubusercontent.com" };
            Assert.True(ToolInstaller.IsAllowed(new Uri("https://release-assets.githubusercontent.com/x"), hosts));
            Assert.True(ToolInstaller.IsAllowed(new Uri("https://GitHub.com/x"), hosts));
            Assert.False(ToolInstaller.IsAllowed(new Uri("https://github.com.evil.example/x"), hosts));
            Assert.False(ToolInstaller.IsAllowed(null, hosts));
        }

        [Fact]
        public void SignerMustMatch()
        {
            Assert.True(Authenticode.SignerMatches("voidtools PTY LTD", "voidtools PTY LTD"));
            Assert.True(Authenticode.SignerMatches("Akeo Consulting ", "akeo consulting"));
            Assert.False(Authenticode.SignerMatches("Akeo Consulting Fake", "Akeo Consulting"));
            Assert.False(Authenticode.SignerMatches(null, "Akeo Consulting"));
            Assert.False(Authenticode.SignerMatches("", ""));
        }

        [Fact]
        public void UnsignedFileIsRejected()
        {
            using (var temp = new TempDirectory())
            {
                var file = temp.CreateFile("fake.exe", 4096);
                Assert.NotNull(Authenticode.Check(file, "Akeo Consulting"));
            }
        }

        [Fact]
        public void PrinterFixBackupRoundTrips()
        {
            var backup = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase)
            {
                [@"SYSTEM\CurrentControlSet\Control\Print\RpcAuthnLevelPrivacyEnabled"] = 1,
                [@"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC\RpcUseNamedPipeProtocol"] = null,
                [@"SYSTEM\CurrentControlSet\Services\Spooler\Start"] = 4,
            };
            var parsed = PrinterFixes.ParseBackup(PrinterFixes.FormatBackup(backup));
            Assert.Equal(3, parsed.Count);
            Assert.Equal(1, parsed[@"SYSTEM\CurrentControlSet\Control\Print\RpcAuthnLevelPrivacyEnabled"]);
            Assert.Null(parsed[@"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC\RpcUseNamedPipeProtocol"]);
            Assert.Equal(4, parsed[@"SYSTEM\CurrentControlSet\Services\Spooler\Start"]);

            // 备份文件被改成别的注册表位置时不认
            var tampered = PrinterFixes.ParseBackup("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run\\x\t1\r\nbroken line\r\n" +
                                                    "SYSTEM\\CurrentControlSet\\Control\\Print\\RpcAuthnLevelPrivacyEnabled\tabc\r\n");
            Assert.Empty(tampered);
            Assert.Empty(PrinterFixes.ParseBackup(null));
        }

        [Fact]
        public void PrinterFixesAreDescribed()
        {
            var fixes = PrinterFixes.All();
            Assert.Equal(PrinterFixes.SpoolerId, fixes[0].Id);
            Assert.True(fixes[0].IsApplicable);
            Assert.Null(fixes[0].Risk);
            Assert.Equal(PrinterSide.Any, fixes[0].Side);
            foreach (var fix in fixes.Skip(1))
            {
                Assert.NotNull(fix.Risk);
                Assert.NotNull(fix.Code);
                Assert.NotEqual(PrinterSide.Any, fix.Side);
            }
            Assert.Equal(fixes.Count, fixes.Select(f => f.Id).Distinct().Count());
        }

        private static void Write(ZipArchive archive, string name, string text)
        {
            using (var writer = new StreamWriter(archive.CreateEntry(name).Open()))
                writer.Write(text);
        }
    }
}
