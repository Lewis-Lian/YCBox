using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace YCBox.Core.CertBlock
{
    /// <summary>名单里的一个厂商证书。</summary>
    public sealed class VendorCertificate
    {
        internal VendorCertificate(string fileName, X509Certificate2 certificate)
        {
            FileName = fileName;
            Certificate = certificate;
            Subject = CertIdentity.DisplayName(certificate);
            Identity = CertIdentity.Of(certificate);
        }

        public string FileName { get; }
        public X509Certificate2 Certificate { get; }

        /// <summary>证书持有者（公司名）。</summary>
        public string Subject { get; }

        internal CertIdentity Identity { get; }

        public string SerialNumber => Certificate.SerialNumber;
        public string Thumbprint => Certificate.Thumbprint;
        public DateTime NotAfter => Certificate.NotAfter;

        /// <summary>已在系统的“不信任的证书”里。</summary>
        public bool IsBlocked { get; internal set; }
    }

    public enum BlockState
    {
        None,
        Partial,
        All,
    }

    /// <summary>名单里的一个厂商（一个厂商有多张证书：不同产品、不同年份、SHA1/SHA256 各一张）。</summary>
    public sealed class BlockVendor
    {
        internal BlockVendor(string id, string name, List<VendorCertificate> certificates)
        {
            Id = id;
            Name = name;
            Certificates = certificates;
            Subjects = new HashSet<string>(certificates.Select(c => CertIdentity.NormalizeSubject(c.Subject)).Where(s => s.Length > 0));
        }

        public string Id { get; }

        /// <summary>中文名（360、腾讯、金山……）。</summary>
        public string Name { get; }

        public IReadOnlyList<VendorCertificate> Certificates { get; }

        /// <summary>这些证书的持有者（规范化后），用来认出同一家公司换了新证书签的程序。</summary>
        internal HashSet<string> Subjects { get; }

        /// <summary>
        /// 和这家共用证书的其他厂商（名单里“起点”有一张腾讯的证书）：拦截这家，那家用同一张证书签名的程序也会被拦。
        /// </summary>
        public IReadOnlyList<BlockVendor> SharesCertificatesWith { get; internal set; } = new BlockVendor[0];

        /// <summary>名单里有几张证书的持有者是这个公司（规范化后的名字）。</summary>
        internal int CountSubject(string normalized) =>
            Certificates.Count(c => CertIdentity.NormalizeSubject(c.Subject) == normalized);

        public int BlockedCount => Certificates.Count(c => c.IsBlocked);

        public BlockState State => BlockedCount == 0 ? BlockState.None : BlockedCount == Certificates.Count ? BlockState.All : BlockState.Partial;

        public override string ToString() => Name;
    }

    /// <summary>名单的来源：随程序发布的，或用户点“更新名单”下载的。</summary>
    public sealed class CatalogSource
    {
        public string Dir { get; internal set; }

        /// <summary>Malware-Patch 的提交。</summary>
        public string Commit { get; internal set; }

        /// <summary>这个提交的时间。</summary>
        public DateTimeOffset Date { get; internal set; }

        public bool IsDownloaded { get; internal set; }
    }

    /// <summary>
    /// 读取厂商证书名单（数据来自 Malware-Patch，MIT，见 third_party/Malware-Patch）。
    /// 目录结构：certificate-map.json、display-names.json、Certificates\*.cer。
    /// 下载过更新、并且比随程序发布的新，就用 %LocalAppData%\YCBox\CertBlock 里的；否则用程序目录里的。
    /// </summary>
    public static class CertCatalog
    {
        public const string FolderName = "CertBlock";
        public const string SourceFile = "source.txt";

        /// <summary>随程序发布的名单对应的上游提交（更新 third_party/Malware-Patch 时一起改）。</summary>
        public const string BundledCommit = "b390e8b";
        public static readonly DateTimeOffset BundledDate = new DateTimeOffset(2026, 11, 17, 13, 25, 11, TimeSpan.Zero);

        public static string BundledDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FolderName);

        public static string DownloadedDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", FolderName);

        public static string DefaultDir => CurrentSource().Dir;

        /// <summary>现在用的是哪份名单。</summary>
        public static CatalogSource CurrentSource()
        {
            var downloaded = ReadSource(DownloadedDir);
            if (downloaded != null && downloaded.Date > BundledDate && File.Exists(Path.Combine(DownloadedDir, "certificate-map.json")))
                return downloaded;
            return new CatalogSource { Dir = BundledDir, Commit = BundledCommit, Date = BundledDate };
        }

        /// <summary>读 source.txt（第一行提交，第二行时间）；没有或看不懂返回 null。</summary>
        internal static CatalogSource ReadSource(string dir)
        {
            try
            {
                var file = Path.Combine(dir, SourceFile);
                if (!File.Exists(file))
                    return null;
                var lines = File.ReadAllLines(file);
                if (lines.Length < 2 || !DateTimeOffset.TryParse(lines[1], System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var date))
                    return null;
                return new CatalogSource { Dir = dir, Commit = lines[0].Trim(), Date = date, IsDownloaded = true };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>读取名单，并标出哪些证书已经拦截。名单文件缺失时返回空列表。</summary>
        public static List<BlockVendor> Load(string dir = null)
        {
            var vendors = LoadFiles(dir ?? DefaultDir);
            CertBlocker.RefreshState(vendors);
            return vendors;
        }

        /// <summary>只读文件，不碰系统证书存储。</summary>
        internal static List<BlockVendor> LoadFiles(string dir)
        {
            var result = new List<BlockVendor>();
            var mapFile = Path.Combine(dir, "certificate-map.json");
            if (!File.Exists(mapFile))
                return result;

            var map = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(mapFile, Encoding.UTF8));
            Dictionary<string, string> names = null;
            var namesFile = Path.Combine(dir, "display-names.json");
            if (File.Exists(namesFile))
            {
                var all = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(namesFile, Encoding.UTF8));
                all?.TryGetValue("zh-CN", out names);
            }

            var certDir = Path.Combine(dir, "Certificates");
            foreach (var pair in map ?? new Dictionary<string, List<string>>())
            {
                var certificates = new List<VendorCertificate>();
                var seen = new HashSet<CertIdentity>();
                foreach (var file in pair.Value ?? new List<string>())
                {
                    // 文件名只能是名单目录下的文件
                    if (string.IsNullOrEmpty(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        continue;
                    var path = Path.Combine(certDir, file);
                    if (!File.Exists(path))
                        continue;
                    try
                    {
                        var cert = new X509Certificate2(File.ReadAllBytes(path));
                        var entry = new VendorCertificate(file, cert);
                        if (seen.Add(entry.Identity))
                            certificates.Add(entry);
                        else
                            cert.Dispose();
                    }
                    catch (Exception)
                    {
                        // 读不出的证书跳过
                    }
                }
                if (certificates.Count == 0)
                    continue;
                string name = null;
                names?.TryGetValue(pair.Key, out name);
                result.Add(new BlockVendor(pair.Key, string.IsNullOrWhiteSpace(name) ? pair.Key : name, certificates));
            }

            foreach (var vendor in result)
            {
                var mine = new HashSet<CertIdentity>(vendor.Certificates.Select(c => c.Identity));
                vendor.SharesCertificatesWith = result.Where(o => o != vendor && o.Certificates.Any(c => mine.Contains(c.Identity))).ToList();
            }
            return result;
        }
    }
}
