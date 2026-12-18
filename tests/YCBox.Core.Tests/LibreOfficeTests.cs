using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Xunit;
using YCBox.Core.Tools;

namespace YCBox.Core.Tests
{
    /// <summary>LibreOffice 按需下载：找版本、解包后的目录整理；联网时用几 MB 的帮助包验证签名和 msiexec 解包。</summary>
    public class LibreOfficeTests
    {
        [Fact]
        public void ReadsVersionFoldersNewestFirst()
        {
            const string html = @"<a href=""../"">../</a>
<a href=""25.8.7/"">25.8.7/</a>  <a href=""26.2.7/"">26.2.7/</a>
<a href=""26.8.10/"">26.8.10/</a> <a href=""26.8.3/"">26.8.3/</a> <a href=""md5sum.txt"">md5sum.txt</a>";
            Assert.Equal(new[] { "26.8.10", "26.8.3", "26.2.7", "25.8.7" }, ToolCatalog.LibreOfficeVersions(html));
            Assert.Empty(ToolCatalog.LibreOfficeVersions(null));
        }

        [Fact]
        public void LibreOfficeIsInCatalogWithChineseMirrors()
        {
            var tool = ToolCatalog.LibreOffice;
            Assert.Equal("The Document Foundation", tool.Signer);
            Assert.EndsWith(@"program\soffice.exe", tool.ExePath);
            Assert.All(ToolCatalog.LibreOfficeMirrors, m => Assert.StartsWith("https://mirrors.", m));
        }

        [Fact]
        public void HoistsProgramFolderFromAdminInstallLayout()
        {
            using (var dir = new TempDirectory())
            {
                var staging = Path.Combine(dir.Path, "LibreOffice.new");
                var program = Path.Combine(staging, "PFiles", "LibreOffice", "program");
                Directory.CreateDirectory(program);
                File.WriteAllText(Path.Combine(program, "soffice.exe"), "x");
                Directory.CreateDirectory(Path.Combine(staging, "PFiles", "LibreOffice", "share"));
                File.WriteAllText(Path.Combine(staging, "LibreOffice.msi"), "x");

                ToolInstaller.HoistProgram(staging, @"program\soffice.exe");

                Assert.True(File.Exists(Path.Combine(staging, "program", "soffice.exe")));
                Assert.True(Directory.Exists(Path.Combine(staging, "share")));
                Assert.False(Directory.Exists(Path.Combine(staging, "PFiles")));
            }
        }

        /// <summary>
        /// 真实下载一个帮助包（和主安装包同一套签名和打包方式，只有几 MB）：签名者对不对、msiexec /a 能不能解开。
        /// 连不上镜像站时跳过（不算失败）。解出来的目录结构写到截图目录，方便核对。
        /// </summary>
        [Fact]
        public void HelpPackIsSignedAndExtractsWithMsiexec()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return;
            using (var dir = new TempDirectory())
            using (var client = new WebClient())
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                client.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 YCBox-tests";
                string msi = null;
                foreach (var mirror in ToolCatalog.LibreOfficeMirrors)
                {
                    try
                    {
                        var v = ToolCatalog.LibreOfficeVersions(client.DownloadString(mirror)).First();
                        var url = mirror + v + "/win/x86_64/LibreOffice_" + v + "_Win_x86-64_helppack_zh-CN.msi";
                        msi = Path.Combine(dir.Path, "help.msi");
                        client.DownloadFile(url, msi);
                        break;
                    }
                    catch (Exception ex) when (ex is WebException || ex is InvalidOperationException)
                    {
                        msi = null;
                    }
                }
                if (msi == null)
                    return;

                Assert.Null(Authenticode.Check(msi, "The Document Foundation"));

                var target = Path.Combine(dir.Path, "out");
                Directory.CreateDirectory(target);
                ToolInstaller.ExtractMsi(msi, target);
                var files = Directory.GetFiles(target, "*", SearchOption.AllDirectories);
                Assert.NotEmpty(files);

                var notes = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
                if (!string.IsNullOrEmpty(notes))
                {
                    var tree = new StringBuilder();
                    foreach (var d in Directory.GetDirectories(target, "*", SearchOption.AllDirectories).Take(60))
                        tree.AppendLine(d.Substring(target.Length));
                    tree.AppendLine("files: " + files.Length);
                    foreach (var f in files.Take(20))
                        tree.AppendLine(f.Substring(target.Length));
                    var outDir = Path.Combine(notes, "ui-captures");
                    Directory.CreateDirectory(outDir);
                    File.WriteAllText(Path.Combine(outDir, "libreoffice-msi-tree.txt"), tree.ToString());
                }
            }
        }
    }
}
