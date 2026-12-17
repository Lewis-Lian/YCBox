using System;
using System.IO;
using System.IO.Compression;
using Xunit;
using YCBox.Core.Update;

namespace YCBox.Core.Tests
{
    /// <summary>检测更新：解析 GitHub 发行版、解压校验、覆盖与还原（不联网）。</summary>
    public class UpdateTests
    {
        private const string Digest = "sha256:e89c9fa4438104f97b0f176047fcc724a91f66b863901ddde63078a46940f4f7";

        private static string ReleaseJson(string tag = "v0.2.0", string asset = "YCBox-0.2.0.zip", string digest = Digest,
            string url = null, bool prerelease = false, bool draft = false)
        {
            url = url ?? "https://github.com/" + UpdateChecker.Repository + "/releases/download/" + tag + "/" + asset;
            var digestJson = digest == null ? "null" : "\"" + digest + "\"";
            return "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false") + ",\"prerelease\":" + (prerelease ? "true" : "false") +
                   ",\"html_url\":\"https://github.com/" + UpdateChecker.Repository + "/releases/tag/" + tag + "\"" +
                   ",\"body\":\"修复若干问题\",\"published_at\":\"2026-12-20T02:00:00Z\",\"assets\":[" +
                   "{\"name\":\"other.txt\",\"browser_download_url\":\"https://github.com/x/y/releases/download/v1/other.txt\",\"size\":1,\"digest\":\"" + Digest + "\"}," +
                   "{\"name\":\"" + asset + "\",\"browser_download_url\":\"" + url + "\",\"size\":6291456,\"digest\":" + digestJson + "}]}";
        }

        [Fact]
        public void ParsesLatestRelease()
        {
            var release = UpdateChecker.ParseRelease(ReleaseJson());
            Assert.NotNull(release);
            Assert.Equal(new Version(0, 2, 0), release.Version);
            Assert.Equal("修复若干问题", release.Notes);
            Assert.Equal("https://github.com/Lewis-Lian/YCBox/releases/tag/v0.2.0", release.PageUrl.ToString());
            Assert.NotNull(release.Package);
            Assert.Equal("YCBox-0.2.0.zip", release.Package.Name);
            Assert.Equal(6291456, release.Package.Size);
            Assert.Equal(Digest.Substring(7).ToUpperInvariant(), release.Package.Sha256);
        }

        [Fact]
        public void IgnoresPrereleaseAndDraft()
        {
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(prerelease: true)));
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(draft: true)));
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(tag: "nightly")));
            Assert.Null(UpdateChecker.ParseRelease("not json"));
        }

        [Theory]
        [InlineData(null, null)]                                                                          // 没有 SHA-256
        [InlineData("md5:0123", null)]                                                                    // 不是 SHA-256
        [InlineData(Digest, "https://github.com/someone/YCBox/releases/download/v0.2.0/YCBox-0.2.0.zip")] // 别人的仓库
        [InlineData(Digest, "http://github.com/Lewis-Lian/YCBox/releases/download/v0.2.0/YCBox-0.2.0.zip")] // 不是 HTTPS
        [InlineData(Digest, "https://evil.example/Lewis-Lian/YCBox/releases/download/v0.2.0/YCBox-0.2.0.zip")]
        [InlineData(Digest, "https://github.com/Lewis-Lian/YCBox/releases/download/v0.1.0/YCBox-0.2.0.zip")] // 别的 tag
        public void PackageNeedsDigestAndOfficialUrl(string digest, string url)
        {
            var release = UpdateChecker.ParseRelease(ReleaseJson(digest: digest, url: url));
            Assert.NotNull(release);
            Assert.Null(release.Package);
        }

        [Fact]
        public void PackageNameMustMatchVersion()
        {
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(asset: "YCBox-0.1.9.zip")).Package);
        }

        private static string ManifestJson(string version = "0.2.0", string tag = "v0.2.0", string name = "YCBox-0.2.0.zip",
            string sha = "e89c9fa4438104f97b0f176047fcc724a91f66b863901ddde63078a46940f4f7") =>
            "\uFEFF{\"version\":\"" + version + "\",\"tag\":\"" + tag + "\",\"published_at\":\"2026-12-20T02:00:00Z\",\"notes\":\"修复若干问题\\n加了快速开始\"," +
            "\"package\":{\"name\":\"" + name + "\",\"size\":6291456,\"sha256\":\"" + sha + "\"}}";

        [Fact]
        public void ParsesManifest()
        {
            var release = UpdateChecker.ParseManifest(ManifestJson());
            Assert.NotNull(release);
            Assert.Equal(new Version(0, 2, 0), release.Version);
            Assert.Equal("修复若干问题\n加了快速开始", release.Notes);
            Assert.Equal("https://github.com/Lewis-Lian/YCBox/releases/tag/v0.2.0", release.PageUrl.ToString());
            Assert.Equal(new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero), release.PublishedAt);
            Assert.NotNull(release.Package);
            Assert.Equal("https://github.com/Lewis-Lian/YCBox/releases/download/v0.2.0/YCBox-0.2.0.zip", release.Package.Url.ToString());
            Assert.Equal(6291456, release.Package.Size);
            Assert.Equal(Digest.Substring(7).ToUpperInvariant(), release.Package.Sha256);
        }

        [Fact]
        public void ManifestMustBeConsistent()
        {
            Assert.Null(UpdateChecker.ParseManifest("not json"));
            Assert.Null(UpdateChecker.ParseManifest("[]"));
            Assert.Null(UpdateChecker.ParseManifest(ManifestJson(version: "0.2.1")));   // 版本号和 tag 对不上
            Assert.Null(UpdateChecker.ParseManifest(ManifestJson(tag: "nightly")));
            Assert.Null(UpdateChecker.ParseManifest(ManifestJson(name: "YCBox-0.1.9.zip")).Package);
            Assert.Null(UpdateChecker.ParseManifest(ManifestJson(sha: "1234")).Package);
            Assert.Null(UpdateChecker.ParseManifest(ManifestJson(sha: null)).Package);
        }

        [Fact]
        public void ComparesVersions()
        {
            Assert.Equal(new Version(1, 2, 0), UpdateChecker.ParseVersion("v1.2"));
            Assert.Equal(new Version(1, 2, 3), UpdateChecker.ParseVersion("V1.2.3.9"));
            Assert.Null(UpdateChecker.ParseVersion("latest"));
            Assert.Equal("1.2.0", UpdateChecker.Format(new Version(1, 2)));

            var release = UpdateChecker.ParseRelease(ReleaseJson());
            Assert.True(UpdateChecker.IsNewer(release, new Version(0, 1, 0)));
            Assert.False(UpdateChecker.IsNewer(release, new Version(0, 2, 0)));
            Assert.False(UpdateChecker.IsNewer(release, new Version(0, 10, 0)));
        }

        [Fact]
        public void ExtractFindsNestedAppFolder()
        {
            using (var temp = new TempDirectory())
            {
                var zip = MakeZip(temp.Path, ("YCBox/YCBox.exe", HiBitToolTests.FakeExe(256)), ("YCBox/CertBlock/a.json", new byte[3]));
                var root = UpdateInstaller.Extract(zip, Path.Combine(temp.Path, "payload"));
                Assert.Equal(Path.Combine(temp.Path, "payload", "YCBox"), root);
                Assert.True(File.Exists(Path.Combine(root, "CertBlock", "a.json")));
            }
        }

        [Fact]
        public void ExtractRefusesPathOutsidePayload()
        {
            using (var temp = new TempDirectory())
            {
                var zip = MakeZip(temp.Path, ("YCBox.exe", HiBitToolTests.FakeExe(256)), ("../evil.txt", new byte[3]));
                Assert.Throws<InvalidDataException>(() => UpdateInstaller.Extract(zip, Path.Combine(temp.Path, "payload")));
                Assert.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
            }
        }

        [Fact]
        public void ExtractRefusesMissingOrFakeExe()
        {
            using (var temp = new TempDirectory())
            {
                var noExe = MakeZip(temp.Path, ("readme.txt", new byte[3]));
                Assert.Throws<InvalidDataException>(() => UpdateInstaller.Extract(noExe, Path.Combine(temp.Path, "p1")));

                File.Delete(noExe);
                var fake = MakeZip(temp.Path, ("YCBox.exe", new byte[256]));
                Assert.Throws<InvalidDataException>(() => UpdateInstaller.Extract(fake, Path.Combine(temp.Path, "p2")));
            }
        }

        [Fact]
        public void ApplyReplacesFilesAndKeepsOthers()
        {
            using (var temp = new TempDirectory())
            {
                var target = Dir(temp.Path, "app");
                File.WriteAllText(Path.Combine(target, "YCBox.exe"), "old");
                File.WriteAllText(Path.Combine(target, "keep.txt"), "mine");
                var payload = Dir(temp.Path, "payload");
                File.WriteAllText(Path.Combine(payload, "YCBox.exe"), "new");
                Directory.CreateDirectory(Path.Combine(payload, "sub"));
                File.WriteAllText(Path.Combine(payload, "sub", "lib.dll"), "lib");
                var backup = Path.Combine(temp.Path, "backup");

                Assert.Equal(2, UpdateInstaller.Apply(payload, target, backup));

                Assert.Equal("new", File.ReadAllText(Path.Combine(target, "YCBox.exe")));
                Assert.Equal("lib", File.ReadAllText(Path.Combine(target, "sub", "lib.dll")));
                Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "keep.txt")));
                Assert.Equal("old", File.ReadAllText(Path.Combine(backup, "YCBox.exe")));
            }
        }

        [Fact]
        public void ApplyRestoresOldFilesOnFailure()
        {
            var attempts = UpdateInstaller.RetryAttempts;
            UpdateInstaller.RetryAttempts = 0;
            try
            {
                using (var temp = new TempDirectory())
                {
                    var target = Dir(temp.Path, "app");
                    File.WriteAllText(Path.Combine(target, "a.txt"), "old-a");
                    File.WriteAllText(Path.Combine(target, "m.txt"), "old-m");
                    Directory.CreateDirectory(Path.Combine(target, "z.txt")); // 同名的是文件夹：复制一定失败
                    var payload = Dir(temp.Path, "payload");
                    File.WriteAllText(Path.Combine(payload, "a.txt"), "new-a");
                    File.WriteAllText(Path.Combine(payload, "m.txt"), "new-m");
                    File.WriteAllText(Path.Combine(payload, "z.txt"), "new-z");

                    Assert.ThrowsAny<Exception>(() => UpdateInstaller.Apply(payload, target, Path.Combine(temp.Path, "backup")));

                    Assert.Equal("old-a", File.ReadAllText(Path.Combine(target, "a.txt")));
                    Assert.Equal("old-m", File.ReadAllText(Path.Combine(target, "m.txt")));
                    Assert.True(Directory.Exists(Path.Combine(target, "z.txt")));
                }
            }
            finally
            {
                UpdateInstaller.RetryAttempts = attempts;
            }
        }

        [Fact]
        public void RunApplyOnlyFromStagingFolder()
        {
            using (var temp = new TempDirectory())
            {
                var target = Dir(temp.Path, "app");
                File.WriteAllText(Path.Combine(target, "YCBox.exe"), "old");
                var elsewhere = Dir(temp.Path, "elsewhere");
                File.WriteAllText(Path.Combine(elsewhere, "YCBox.exe"), "evil");

                var error = UpdateInstaller.RunApply(new[] { UpdateInstaller.ApplyArg, "0", target }, elsewhere);

                Assert.NotNull(error);
                Assert.Equal("old", File.ReadAllText(Path.Combine(target, "YCBox.exe")));
                Assert.NotNull(UpdateInstaller.RunApply(new[] { UpdateInstaller.ApplyArg, "0", elsewhere + "-missing" },
                    Path.Combine(target, UpdateInstaller.StagingFolder, "0.2.0", "payload")));
            }
        }

        private static string Dir(string parent, string name)
        {
            var path = Path.Combine(parent, name);
            Directory.CreateDirectory(path);
            return path;
        }

        private static string MakeZip(string dir, params (string Name, byte[] Data)[] entries)
        {
            var zip = Path.Combine(dir, "p.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var (name, data) in entries)
                    HiBitToolTests.WriteEntry(archive, name, data);
            }
            return zip;
        }
    }
}
