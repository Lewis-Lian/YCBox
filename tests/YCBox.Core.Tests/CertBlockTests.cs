using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;
using YCBox.Core.CertBlock;

namespace YCBox.Core.Tests
{
    /// <summary>
    /// 软件拦截：厂商证书名单、按签名认出软件、拦截 / 取消拦截。
    /// 存储读写只在当前用户的 Disallowed 存储里用临时自签名证书做，不会拦截任何真实厂商。
    /// </summary>
    public class CertBlockTests
    {
        private static string CatalogDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, CertCatalog.FolderName);

        [Fact]
        public void BundledCatalogLoads()
        {
            var vendors = CertCatalog.LoadFiles(CatalogDir);

            Assert.True(vendors.Count >= 30, "厂商数：" + vendors.Count);
            Assert.True(vendors.Sum(v => v.Certificates.Count) >= 200, "证书数：" + vendors.Sum(v => v.Certificates.Count));
            Assert.All(vendors, v => Assert.NotEmpty(v.Certificates));
            Assert.Equal("腾讯", vendors.Single(v => v.Id == "Tencent").Name);
            // 名单里不能出现微软：拦截它会让 Windows 自己的程序都没法提权
            Assert.DoesNotContain(vendors.SelectMany(v => v.Certificates), c => c.Subject.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void EveryMappedCertificateExists()
        {
            var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(
                File.ReadAllText(Path.Combine(CatalogDir, "certificate-map.json")));
            var missing = map.SelectMany(p => p.Value).Where(f => !File.Exists(Path.Combine(CatalogDir, "Certificates", f))).ToList();
            Assert.Empty(missing);
        }

        [Fact]
        public void MissingCatalogIsEmpty()
        {
            using (var temp = new TempDirectory())
                Assert.Empty(CertCatalog.LoadFiles(temp.Path));
        }

        [Fact]
        public void NormalizesCompanyNames()
        {
            Assert.Equal(CertIdentity.NormalizeSubject("Tencent Technology(Shenzhen) Company Limited"),
                CertIdentity.NormalizeSubject("TENCENT TECHNOLOGY (SHENZHEN) COMPANY LIMITED"));
            Assert.Equal("", CertIdentity.NormalizeSubject(null));
        }

        [Fact]
        public void MatchesListedCertificate()
        {
            var vendors = CertCatalog.LoadFiles(CatalogDir);
            var tencent = vendors.Single(v => v.Id == "Tencent");
            var cert = tencent.Certificates[0].Certificate;

            var match = VendorMatcher.Match("qq.exe", new X509Certificate2(cert), vendors);

            Assert.NotNull(match);
            Assert.Same(tencent, match.Vendor);
            Assert.True(match.SameCertificate);
        }

        [Fact]
        public void MatchesSameCompanyWithNewCertificate()
        {
            var vendors = CertCatalog.LoadFiles(CatalogDir);
            using (var cert = SelfSigned("TENCENT TECHNOLOGY (SHENZHEN) COMPANY LIMITED"))
            {
                var match = VendorMatcher.Match("qq.exe", cert, vendors);
                Assert.NotNull(match);
                Assert.Equal("Tencent", match.Vendor.Id);
                Assert.False(match.SameCertificate);
            }
        }

        [Fact]
        public void SharedCertificateGoesToMainVendor()
        {
            // 名单里“起点”有一张腾讯的证书：腾讯签名的程序要算到腾讯头上，并提示两家共用证书
            var vendors = CertCatalog.LoadFiles(CatalogDir);
            var qidian = vendors.Single(v => v.Id == "Qidian");
            var tencent = vendors.Single(v => v.Id == "Tencent");
            var shared = qidian.Certificates.First(c => tencent.Certificates.Any(t => t.Identity.Equals(c.Identity)));

            Assert.Same(tencent, VendorMatcher.Match("qq.exe", new X509Certificate2(shared.Certificate), vendors).Vendor);
            Assert.Contains(tencent, qidian.SharesCertificatesWith);
            Assert.Contains(qidian, tencent.SharesCertificatesWith);
        }

        [Fact]
        public void IgnoresOtherSigners()
        {
            var vendors = CertCatalog.LoadFiles(CatalogDir);
            using (var cert = SelfSigned("Ycbtest Unrelated Software"))
                Assert.Null(VendorMatcher.Match("app.exe", cert, vendors));
        }

        [Fact]
        public void FirstSignedFileDecides()
        {
            // 软件自己的程序是别家签名的：不会因为文件夹里附带了名单厂商的组件就算到名单厂商头上
            var vendors = CertCatalog.LoadFiles(CatalogDir);
            var tencent = vendors.Single(v => v.Id == "Tencent").Certificates[0].Certificate;
            var signers = new Dictionary<string, Func<X509Certificate2>>
            {
                ["unsigned.exe"] = () => null,
                ["game.exe"] = () => SelfSigned("Ycbtest Game Studio"),
                ["anticheat.exe"] = () => new X509Certificate2(tencent),
            };
            Assert.Null(VendorMatcher.Match(signers.Keys, vendors, f => signers[f]()));

            signers.Remove("game.exe");
            Assert.Equal("Tencent", VendorMatcher.Match(signers.Keys, vendors, f => signers[f]()).Vendor.Id);
        }

        [Fact]
        public void BlocksAndUnblocksInStore()
        {
            using (var cert = SelfSigned("Ycbtest Block " + Guid.NewGuid().ToString("N").Substring(0, 8)))
            {
                var vendor = new BlockVendor("Ycbtest", "测试厂商", new List<VendorCertificate> { new VendorCertificate("test.cer", new X509Certificate2(cert.RawData)) });
                try
                {
                    CertBlocker.RefreshState(new[] { vendor }, StoreLocation.CurrentUser);
                    Assert.Equal(BlockState.None, vendor.State);

                    CertBlocker.Block(vendor, StoreLocation.CurrentUser);
                    CertBlocker.Block(vendor, StoreLocation.CurrentUser); // 重复拦截不报错
                    vendor.Certificates[0].IsBlocked = false;
                    CertBlocker.RefreshState(new[] { vendor }, StoreLocation.CurrentUser);
                    Assert.Equal(BlockState.All, vendor.State);

                    CertBlocker.Unblock(vendor, StoreLocation.CurrentUser);
                    CertBlocker.RefreshState(new[] { vendor }, StoreLocation.CurrentUser);
                    Assert.Equal(BlockState.None, vendor.State);
                }
                finally
                {
                    CertBlocker.Unblock(vendor, StoreLocation.CurrentUser);
                }
            }
        }

        internal static X509Certificate2 SelfSigned(string commonName)
        {
            using (var rsa = new RSACryptoServiceProvider(2048))
            {
                var request = new CertificateRequest("CN=" + commonName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (var cert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1)))
                    return new X509Certificate2(cert.RawData);
            }
        }
    }
}
