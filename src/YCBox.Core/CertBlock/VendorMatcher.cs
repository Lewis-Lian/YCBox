using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using YCBox.Core.Uninstall;

namespace YCBox.Core.CertBlock
{
    /// <summary>一个已安装软件属于名单里的哪个厂商。</summary>
    public sealed class VendorMatch
    {
        public BlockVendor Vendor { get; internal set; }

        /// <summary>看了哪个文件的签名。</summary>
        public string SignedFile { get; internal set; }

        /// <summary>签名上的公司名。</summary>
        public string Signer { get; internal set; }

        /// <summary>签名用的就是名单里的那张证书（拦截后它就拿不到管理员权限）；false 表示同一家公司换了新证书。</summary>
        public bool SameCertificate { get; internal set; }
    }

    /// <summary>
    /// 看已安装软件的数字签名，认出名单里厂商的软件。只看软件自己的文件：卸载程序、图标所在的程序，
    /// 都没有签名时再看安装文件夹第一层的程序；按这个顺序找到第一个有签名的文件就以它为准，
    /// 不会因为软件里附带了别家签名的组件（比如游戏里的腾讯反作弊）就把整个软件算到别家头上。
    /// </summary>
    public static class VendorMatcher
    {
        private const int MaxFolderExes = 8;

        public static VendorMatch Match(InstalledApp app, IReadOnlyList<BlockVendor> vendors) =>
            Match(CandidateFiles(app), vendors, ReadSigner);

        internal static VendorMatch Match(IEnumerable<string> files, IReadOnlyList<BlockVendor> vendors, Func<string, X509Certificate2> readSigner)
        {
            if (vendors == null || vendors.Count == 0)
                return null;
            foreach (var file in files)
            {
                var signer = readSigner(file);
                if (signer == null)
                    continue;
                using (signer)
                    return Match(file, signer, vendors);
            }
            return null;
        }

        internal static VendorMatch Match(string file, X509Certificate2 signer, IReadOnlyList<BlockVendor> vendors)
        {
            var identity = CertIdentity.Of(signer);
            var subject = CertIdentity.DisplayName(signer);
            var normalized = CertIdentity.NormalizeSubject(subject);
            // 同一张证书 / 同一家公司可能出现在几个厂商名下（“起点”里有腾讯的证书）：归到这家公司证书最多的那个厂商
            BlockVendor Best(IEnumerable<BlockVendor> candidates) =>
                candidates.OrderByDescending(v => v.CountSubject(normalized)).ThenByDescending(v => v.Certificates.Count).FirstOrDefault();

            var exact = Best(vendors.Where(v => v.Certificates.Any(c => c.Identity.Equals(identity))));
            if (exact != null)
                return new VendorMatch { Vendor = exact, SignedFile = file, Signer = subject, SameCertificate = true };
            if (normalized.Length == 0)
                return null;
            var company = Best(vendors.Where(v => v.Subjects.Contains(normalized)));
            return company == null ? null : new VendorMatch { Vendor = company, SignedFile = file, Signer = subject, SameCertificate = false };
        }

        /// <summary>要看签名的文件，按可信程度排序，已去重。</summary>
        internal static IEnumerable<string> CandidateFiles(InstalledApp app)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 系统文件（比如借用 msiexec.exe、shell32.dll 的图标）是微软签名的，不代表软件本身
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var file in new[] { app.UninstallerFile, app.IconFile })
                if (IsProgram(file) && !AppScanner.IsUnder(file, windows) && InstalledApp.SafeExists(file) && seen.Add(file))
                    yield return file;

            if (app.InstallLocation == null)
                yield break;
            string[] exes;
            try
            {
                exes = Directory.GetFiles(app.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly);
            }
            catch (Exception)
            {
                yield break;
            }
            foreach (var file in exes.Where(f => seen.Add(f)).OrderByDescending(SafeLength).Take(MaxFolderExes))
                yield return file;
        }

        private static bool IsProgram(string file)
        {
            if (string.IsNullOrEmpty(file))
                return false;
            var ext = Path.GetExtension(file);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase);
        }

        private static long SafeLength(string file)
        {
            try
            {
                return new FileInfo(file).Length;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>读出文件的签名证书（只读证书，不验证签名是否有效）；没有签名返回 null。</summary>
        internal static X509Certificate2 ReadSigner(string file)
        {
            try
            {
                using (var cert = X509Certificate.CreateFromSignedFile(file))
                    return new X509Certificate2(cert);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
