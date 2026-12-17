using System;
using System.IO;
using System.IO.Compression;
using Xunit;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tests
{
    /// <summary>HiBit Uninstaller 按需下载：解析官网链接、解压校验（不联网）。</summary>
    public class HiBitToolTests
    {
        private static readonly Uri Page = new Uri(HiBitTool.PageUrl);

        [Fact]
        public void ParsesRelativePortableLink()
        {
            // 和官网 2026-12 的写法一样
            var html = "<a href=\"HiBitUninstaller/HiBitUninstaller-setup-4.0.10.exe\" class=\"btn\">Installable version</a>" +
                       "<a href=\"HiBitUninstaller/HiBitUninstaller-Portable-4.0.10.zip\" class=\"btn\">Portable version</a>";
            var release = HiBitTool.ParseRelease(html, Page);
            Assert.NotNull(release);
            Assert.Equal("4.0.10", release.Version);
            Assert.Equal("https://www.hibitsoft.ir/HiBitUninstaller/HiBitUninstaller-Portable-4.0.10.zip", release.ZipUrl.ToString());
        }

        [Theory]
        [InlineData("<a href=\"https://evil.example/HiBitUninstaller-Portable-4.0.10.zip\">x</a>")]
        [InlineData("<a href=\"http://www.hibitsoft.ir/HiBitUninstaller/HiBitUninstaller-Portable-4.0.10.zip\">x</a>")]
        [InlineData("<a href=\"HiBitUninstaller/HiBitUninstaller-setup-4.0.10.exe\">x</a>")]
        [InlineData("")]
        public void RejectsOtherLinks(string html)
        {
            Assert.Null(HiBitTool.ParseRelease(html, Page));
        }

        [Fact]
        public void ExtractsOnlyTheExe()
        {
            using (var temp = new TempDirectory())
            {
                var zip = Path.Combine(temp.Path, "p.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    WriteEntry(archive, "readme.txt", new byte[10]);
                    WriteEntry(archive, "sub/" + HiBitTool.ExeName, FakeExe((int)HiBitTool.MinExeBytes + 10));
                }
                var target = Path.Combine(temp.Path, "out");
                Directory.CreateDirectory(target);

                var hash = HiBitTool.ExtractExe(zip, target);

                Assert.Equal(64, hash.Length);
                Assert.True(File.Exists(Path.Combine(target, HiBitTool.ExeName)));
                Assert.Single(Directory.GetFiles(target));
            }
        }

        [Fact]
        public void RefusesNonProgram()
        {
            using (var temp = new TempDirectory())
            {
                var zip = Path.Combine(temp.Path, "p.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                    WriteEntry(archive, HiBitTool.ExeName, new byte[HiBitTool.MinExeBytes + 10]);
                var target = Path.Combine(temp.Path, "out");
                Directory.CreateDirectory(target);

                Assert.Throws<InvalidDataException>(() => HiBitTool.ExtractExe(zip, target));
                Assert.Empty(Directory.GetFiles(target));
            }
        }

        [Fact]
        public void RefusesZipWithoutExe()
        {
            using (var temp = new TempDirectory())
            {
                var zip = Path.Combine(temp.Path, "p.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                    WriteEntry(archive, "other.exe", FakeExe((int)HiBitTool.MinExeBytes + 10));
                Assert.Throws<InvalidDataException>(() => HiBitTool.ExtractExe(zip, temp.Path));
            }
        }

        internal static byte[] FakeExe(int size)
        {
            var bytes = new byte[size];
            bytes[0] = (byte)'M';
            bytes[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3C);
            bytes[0x80] = (byte)'P';
            bytes[0x81] = (byte)'E';
            return bytes;
        }

        internal static void WriteEntry(ZipArchive archive, string name, byte[] data)
        {
            using (var stream = archive.CreateEntry(name).Open())
                stream.Write(data, 0, data.Length);
        }
    }
}
