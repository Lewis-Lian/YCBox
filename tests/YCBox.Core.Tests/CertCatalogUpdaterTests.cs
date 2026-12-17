using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using YCBox.Core.CertBlock;

namespace YCBox.Core.Tests
{
    /// <summary>“更新名单”：解析上游提交、检查证书、拼新名单（不联网）。</summary>
    public class CertCatalogUpdaterTests
    {
        private static string BundledDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, CertCatalog.FolderName);
        private const string Sha = "0123456789abcdef0123456789abcdef01234567";
        private static readonly DateTimeOffset Date = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

        [Fact]
        public void ParsesCommit()
        {
            var commit = CertCatalogUpdater.ParseCommit(
                "{\"sha\":\"" + Sha.ToUpperInvariant() + "\",\"commit\":{\"committer\":{\"date\":\"2026-12-10T08:00:00Z\"}}}");
            Assert.NotNull(commit);
            Assert.Equal(Sha, commit.Value.Sha);
            Assert.Equal(Date, commit.Value.Date);
            Assert.Null(CertCatalogUpdater.ParseCommit("{\"sha\":\"abc\",\"commit\":{\"committer\":{\"date\":\"2026-12-10T08:00:00Z\"}}}"));
            Assert.Null(CertCatalogUpdater.ParseCommit("{}"));
            Assert.Null(CertCatalogUpdater.ParseCommit("oops"));
        }

        private static (string Sha, DateTimeOffset Date)? Feed(string xml) =>
            GitHubCommits.ParseFeed(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

        [Fact]
        public void ParsesCommitFeed()
        {
            // 和 github.com/仓库/commits/分支.atom 的格式一样：第一个 entry 是最新提交
            const string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<feed xmlns=\"http://www.w3.org/2005/Atom\" xmlns:media=\"http://search.yahoo.com/mrss/\" xml:lang=\"en-US\">\n" +
                "  <id>tag:github.com,2008:/the1812/Malware-Patch/commits/master</id>\n" +
                "  <updated>2026-12-10T08:00:00Z</updated>\n" +
                "  <entry>\n" +
                "    <id>tag:github.com,2008:Grit::Commit/0123456789ABCDEF0123456789abcdef01234567</id>\n" +
                "    <title>\n        Update certificates\n    </title>\n" +
                "    <updated>2026-12-10T08:00:00Z</updated>\n" +
                "  </entry>\n" +
                "  <entry>\n" +
                "    <id>tag:github.com,2008:Grit::Commit/fedcba9876543210fedcba9876543210fedcba98</id>\n" +
                "    <updated>2026-11-01T00:00:00Z</updated>\n" +
                "  </entry>\n" +
                "</feed>";
            var commit = Feed(xml);
            Assert.NotNull(commit);
            Assert.Equal(Sha, commit.Value.Sha);
            Assert.Equal(Date, commit.Value.Date);

            Assert.Null(Feed("<feed xmlns=\"http://www.w3.org/2005/Atom\"></feed>"));
            Assert.Null(Feed("<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><id>tag:github.com,2008:Grit::Commit/abc</id><updated>2026-12-10T08:00:00Z</updated></entry></feed>"));
            Assert.Null(Feed("<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><id>tag:github.com,2008:Grit::Commit/" + Sha + "</id></entry></feed>"));
            Assert.Null(Feed("<html><body>Rate limited</body></html>"));
            Assert.Null(Feed("not xml"));
            // 不处理 DTD（防止实体展开）
            Assert.Null(Feed("<!DOCTYPE feed [<!ENTITY x \"y\">]><feed xmlns=\"http://www.w3.org/2005/Atom\"></feed>"));
        }

        [Theory]
        [InlineData("360 256.2026.05.cer", true)]
        [InlineData("../evil.cer", false)]
        [InlineData("sub\\a.cer", false)]
        [InlineData("a.exe", false)]
        [InlineData("", false)]
        public void ChecksFileNames(string name, bool ok)
        {
            Assert.Equal(ok, CertCatalogUpdater.IsSafeFileName(name));
        }

        [Fact]
        public void BundledCertificatesPassChecks()
        {
            foreach (var file in Directory.GetFiles(Path.Combine(BundledDir, "Certificates"), "*.cer"))
                CertCatalogUpdater.Check(Path.GetFileName(file), File.ReadAllBytes(file));
        }

        [Theory]
        [InlineData("CN=Microsoft Windows\nO=Microsoft Corporation", true)]
        [InlineData("CN=Something\nO=Microsoft Corporation", true)]
        [InlineData("CN=YY Inc.\nOU=Digital ID Class 3 - Microsoft Software Validation v2\nO=YY Inc.", false)]
        public void MicrosoftMeansCompanyName(string subject, bool expected)
        {
            Assert.Equal(expected, CertCatalogUpdater.IsMicrosoft(subject));
        }

        [Fact]
        public void RefusesBadCertificates()
        {
            Assert.Throws<InvalidDataException>(() => CertCatalogUpdater.Check("x.cer", new byte[] { 1, 2, 3 }));
            using (var ms = CertBlockTests.SelfSigned("Microsoft Windows Ycbtest"))
                Assert.Throws<InvalidDataException>(() => CertCatalogUpdater.Check("ms.cer", ms.RawData));
        }

        [Fact]
        public async Task BuildsNewCatalog()
        {
            using (var temp = new TempDirectory())
            using (var extra = CertBlockTests.SelfSigned("Ycbtest Example Co"))
            {
                var current = CertCatalog.LoadFiles(BundledDir);
                var map = Map(BundledDir);
                // 上游删掉了一张本机已拦截的证书
                var removed = current[0].Certificates[0];
                removed.IsBlocked = true;
                map[current[0].Id].Remove(removed.FileName);
                map["Ycbtest"] = new List<string> { "ycbtest 2026.12.cer" };

                var requested = new List<string>();
                var files = Files(map, name =>
                {
                    requested.Add(name);
                    return extra.RawData;
                });
                var target = Path.Combine(temp.Path, "CertBlock");

                var result = await CertCatalogUpdater.InstallAsync(files, Sha, Date, BundledDir, target, current, null);

                Assert.Equal(new[] { "ycbtest 2026.12.cer" }, requested); // 已有的证书不重复下载
                Assert.Equal(1, result.AddedCertificates);
                Assert.Contains("Ycbtest", result.AddedVendors);
                Assert.Equal(1, result.KeptBlocked);
                Assert.Equal(Sha, result.Source.Commit);
                Assert.Equal(Date, result.Source.Date);
                Assert.False(Directory.Exists(target + ".new"));

                var loaded = CertCatalog.LoadFiles(target);
                Assert.Equal(current.Count + 1, loaded.Count);
                Assert.Contains(loaded.First(v => v.Id == current[0].Id).Certificates, c => c.FileName == removed.FileName);
            }
        }

        [Fact]
        public async Task RefusesUnsafeFileNameAndKeepsOldCatalog()
        {
            using (var temp = new TempDirectory())
            {
                var target = Path.Combine(temp.Path, "CertBlock");
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(target, "marker.txt"), "old");
                var map = Map(BundledDir);
                map["Evil"] = new List<string> { "..\\..\\evil.cer" };

                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    CertCatalogUpdater.InstallAsync(Files(map, _ => new byte[0]), Sha, Date, BundledDir, target, new List<BlockVendor>(), null));

                Assert.True(File.Exists(Path.Combine(target, "marker.txt")));
            }
        }

        [Fact]
        public async Task RefusesTooSmallList()
        {
            using (var temp = new TempDirectory())
            {
                var map = Map(BundledDir).Take(3).ToDictionary(p => p.Key, p => p.Value);
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    CertCatalogUpdater.InstallAsync(Files(map, _ => new byte[0]), Sha, Date, BundledDir, Path.Combine(temp.Path, "c"), new List<BlockVendor>(), null));
            }
        }

        private static Dictionary<string, List<string>> Map(string dir) =>
            JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(Path.Combine(dir, "certificate-map.json"), Encoding.UTF8));

        private static CertCatalogUpdater.UpstreamFiles Files(Dictionary<string, List<string>> map, Func<string, byte[]> certificate) =>
            new CertCatalogUpdater.UpstreamFiles
            {
                Map = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(map)),
                Names = File.ReadAllBytes(Path.Combine(BundledDir, "display-names.json")),
                License = File.ReadAllBytes(Path.Combine(BundledDir, "LICENSE")),
                Certificate = name => Task.FromResult(certificate(name)),
            };
    }
}
