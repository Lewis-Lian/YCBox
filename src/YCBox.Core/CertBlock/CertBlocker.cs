using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace YCBox.Core.CertBlock
{
    /// <summary>
    /// 认证书的方式和 Malware-Patch 一致：序列号 + 签名算法（SHA1 / SHA256）。
    /// 同一张证书的 SHA1、SHA256 版本序列号可能相同，所以要连算法一起比。
    /// </summary>
    internal readonly struct CertIdentity : IEquatable<CertIdentity>
    {
        private CertIdentity(string serial, bool sha256)
        {
            Serial = serial ?? "";
            Sha256 = sha256;
        }

        public string Serial { get; }
        public bool Sha256 { get; }

        public static CertIdentity Of(X509Certificate2 cert) =>
            new CertIdentity((cert.SerialNumber ?? "").ToUpperInvariant(),
                (cert.SignatureAlgorithm?.FriendlyName ?? "").IndexOf("256", StringComparison.OrdinalIgnoreCase) >= 0);

        public bool Equals(CertIdentity other) => Serial == other.Serial && Sha256 == other.Sha256;
        public override bool Equals(object obj) => obj is CertIdentity other && Equals(other);
        public override int GetHashCode() => (Serial.GetHashCode() * 397) ^ Sha256.GetHashCode();

        /// <summary>证书上的公司名（CN），没有时用整个 Subject。</summary>
        public static string DisplayName(X509Certificate2 cert)
        {
            var name = cert.GetNameInfo(X509NameType.SimpleName, false);
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();
            var match = Regex.Match(cert.Subject ?? "", "(^|,\\s*)CN=(\"(?<q>([^\"]|\"\")*)\"|(?<p>[^,]*))");
            if (match.Success)
                return (match.Groups["q"].Success ? match.Groups["q"].Value.Replace("\"\"", "\"") : match.Groups["p"].Value).Trim();
            return cert.Subject ?? "";
        }

        /// <summary>
        /// 只留字母和数字并转小写：“Tencent Technology(Shenzhen) Company Limited”和
        /// “Tencent Technology (Shenzhen) Company Limited”视为同一家。
        /// </summary>
        public static string NormalizeSubject(string subject)
        {
            if (string.IsNullOrEmpty(subject))
                return "";
            var sb = new StringBuilder(subject.Length);
            foreach (var ch in subject)
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }
    }

    /// <summary>
    /// 把厂商证书放进 / 移出系统的“不信任的证书”（本地计算机 Disallowed 存储，certlm.msc 里能看到）。
    /// 放进去以后，用这些证书签名的程序会被 Windows 当成不可信：拿不到管理员权限，安装程序和提权运行都会被拦下。
    /// 需要管理员权限（YCBox 本身以管理员运行）。
    /// </summary>
    public static class CertBlocker
    {
        /// <summary>重新读取系统存储，更新每张证书的 IsBlocked。</summary>
        public static void RefreshState(IEnumerable<BlockVendor> vendors) => RefreshState(vendors, StoreLocation.LocalMachine);

        public static void Block(BlockVendor vendor) => Block(vendor, StoreLocation.LocalMachine);

        public static void Unblock(BlockVendor vendor) => Unblock(vendor, StoreLocation.LocalMachine);

        internal static void RefreshState(IEnumerable<BlockVendor> vendors, StoreLocation location)
        {
            HashSet<CertIdentity> blocked;
            try
            {
                blocked = BlockedIdentities(location);
            }
            catch (Exception)
            {
                blocked = new HashSet<CertIdentity>();
            }
            foreach (var vendor in vendors)
                foreach (var cert in vendor.Certificates)
                    cert.IsBlocked = blocked.Contains(cert.Identity);
        }

        internal static void Block(BlockVendor vendor, StoreLocation location)
        {
            using (var store = Open(location))
            {
                var blocked = Identities(store);
                foreach (var cert in vendor.Certificates)
                {
                    if (!blocked.Contains(cert.Identity))
                        store.Add(cert.Certificate);
                    cert.IsBlocked = true;
                }
            }
        }

        /// <summary>删掉存储里和名单证书相同的条目（按序列号 + 算法比，不要求是同一个对象）。</summary>
        internal static void Unblock(BlockVendor vendor, StoreLocation location)
        {
            using (var store = Open(location))
            {
                var mine = new HashSet<CertIdentity>(vendor.Certificates.Select(c => c.Identity));
                var remove = store.Certificates.Cast<X509Certificate2>().Where(c => mine.Contains(CertIdentity.Of(c))).ToList();
                foreach (var cert in remove)
                    store.Remove(cert);
                foreach (var cert in vendor.Certificates)
                    cert.IsBlocked = false;
            }
        }

        private static HashSet<CertIdentity> BlockedIdentities(StoreLocation location)
        {
            using (var store = new X509Store(StoreName.Disallowed, location))
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                return Identities(store);
            }
        }

        private static HashSet<CertIdentity> Identities(X509Store store) =>
            new HashSet<CertIdentity>(store.Certificates.Cast<X509Certificate2>().Select(CertIdentity.Of));

        private static X509Store Open(StoreLocation location)
        {
            var store = new X509Store(StoreName.Disallowed, location);
            store.Open(OpenFlags.ReadWrite);
            return store;
        }
    }
}
