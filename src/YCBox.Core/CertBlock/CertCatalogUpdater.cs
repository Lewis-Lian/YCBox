using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.CertBlock
{
    /// <summary>“更新名单”的结果。</summary>
    public sealed class CatalogUpdateResult
    {
        /// <summary>上游没有新提交，什么都没变。</summary>
        public bool UpToDate { get; internal set; }

        public CatalogSource Source { get; internal set; }
        public int VendorCount { get; internal set; }
        public int CertificateCount { get; internal set; }

        /// <summary>和更新前相比新增的证书数、新增的厂商（中文名）。</summary>
        public int AddedCertificates { get; internal set; }
        public IReadOnlyList<string> AddedVendors { get; internal set; } = new string[0];

        /// <summary>上游删掉了、但本机已拦截的证书：保留在名单里，方便以后取消拦截。</summary>
        public int KeptBlocked { get; internal set; }
    }

    /// <summary>
    /// 从 Malware-Patch 的 GitHub 仓库获取最新的厂商证书名单，存到 %LocalAppData%\YCBox\CertBlock。
    /// 先查 master 分支最新提交，再从这个提交下载 certificate-map.json、display-names.json、LICENSE 和用到的证书。
    /// 已有的同名证书直接复用（上游证书文件名带年份，换证书会用新名字），只下载新增的。
    /// 每张证书都要能读出来、不带私钥、不是微软的证书（拦了微软的证书会让 Windows 自己的程序出问题），否则整次更新作废。
    /// </summary>
    public static class CertCatalogUpdater
    {
        public const string Repository = "the1812/Malware-Patch";
        public const string Branch = "master";
        private const string CommitApi = "https://api.github.com/repos/" + Repository + "/commits/" + Branch;
        private const string RawBase = "https://raw.githubusercontent.com/" + Repository + "/";

        /// <summary>名单至少要有这么多厂商，少了说明上游出了问题，不用它。</summary>
        internal const int MinVendors = 20;
        internal const int MaxCertificateBytes = 64 * 1024;
        internal const int MaxJsonBytes = 1024 * 1024;

        /// <summary>
        /// 检查并下载最新名单。current 是现在的名单（带拦截状态），用来算新增了什么、保留已拦截的证书。
        /// progress 报告 0–100。网络或数据有问题时抛异常（消息可直接给用户看）。
        /// </summary>
        public static async Task<CatalogUpdateResult> UpdateAsync(IReadOnlyList<BlockVendor> current, IProgress<int> progress,
            CancellationToken token = default)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("YCBox-CertBlock");

                var (sha, date) = await LatestCommitAsync(client, token).ConfigureAwait(false);
                var source = CertCatalog.CurrentSource();
                if (string.Equals(source.Commit, sha, StringComparison.OrdinalIgnoreCase)
                    || sha.StartsWith(source.Commit, StringComparison.OrdinalIgnoreCase) || date <= source.Date)
                {
                    return new CatalogUpdateResult
                    {
                        UpToDate = true,
                        Source = source,
                        VendorCount = current.Count,
                        CertificateCount = current.Sum(v => v.Certificates.Count),
                    };
                }

                async Task<byte[]> Download(string path, int limit)
                {
                    var url = RawBase + sha + "/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
                    using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        if (response.Content.Headers.ContentLength > limit)
                            throw new InvalidDataException("名单里的文件大小不对（" + path + "），已停止更新。");
                        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (bytes.Length > limit)
                            throw new InvalidDataException("名单里的文件大小不对（" + path + "），已停止更新。");
                        return bytes;
                    }
                }

                var files = new UpstreamFiles
                {
                    Map = await Download("src/MalwarePatch/Assets/certificate-map.json", MaxJsonBytes).ConfigureAwait(false),
                    Names = await Download("src/MalwarePatch/Assets/display-names.json", MaxJsonBytes).ConfigureAwait(false),
                    License = await Download("LICENSE", MaxJsonBytes).ConfigureAwait(false),
                    Certificate = name => Download("src/MalwarePatch/Certificates/" + name, MaxCertificateBytes),
                };
                return await InstallAsync(files, sha, date, source.Dir, CertCatalog.DownloadedDir, current, progress).ConfigureAwait(false);
            }
        }

        private static async Task<(string Sha, DateTimeOffset Date)> LatestCommitAsync(HttpClient client, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, CommitApi))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                        throw new InvalidDataException("GitHub 暂时拒绝了请求（访问太频繁），请过一会儿再试。");
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return ParseCommit(json) ?? throw new InvalidDataException("GitHub 返回的提交信息看不懂。");
                }
            }
        }

        internal static (string Sha, DateTimeOffset Date)? ParseCommit(string json)
        {
            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;
                    var sha = root.GetProperty("sha").GetString();
                    var date = root.GetProperty("commit").GetProperty("committer").GetProperty("date").GetString();
                    if (string.IsNullOrEmpty(sha) || sha.Length != 40 || !sha.All(Uri.IsHexDigit))
                        return null;
                    if (!DateTimeOffset.TryParse(date, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AssumeUniversal, out var when))
                        return null;
                    return (sha.ToLowerInvariant(), when);
                }
            }
            catch (Exception ex) when (ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>上游的文件（测试里用假的）。</summary>
        internal sealed class UpstreamFiles
        {
            public byte[] Map;
            public byte[] Names;
            public byte[] License;
            public Func<string, Task<byte[]>> Certificate;
        }

        /// <summary>
        /// 在 target 旁边的临时目录里拼好新名单，全部检查通过后替换 target。
        /// currentDir 里已有的同名证书直接复用。
        /// </summary>
        internal static async Task<CatalogUpdateResult> InstallAsync(UpstreamFiles files, string sha, DateTimeOffset date, string currentDir,
            string target, IReadOnlyList<BlockVendor> current, IProgress<int> progress)
        {
            Dictionary<string, List<string>> map;
            try
            {
                map = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(Encoding.UTF8.GetString(files.Map).TrimStart('\uFEFF'));
                JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(Encoding.UTF8.GetString(files.Names).TrimStart('\uFEFF'));
            }
            catch (JsonException)
            {
                throw new InvalidDataException("上游的名单文件格式变了，YCBox 读不懂，已停止更新。");
            }
            if (map == null || map.Count < MinVendors)
                throw new InvalidDataException("上游名单里的厂商太少（" + (map?.Count ?? 0) + " 个），可能出了问题，已停止更新。");

            var names = map.Values.Where(v => v != null).SelectMany(v => v).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var name in names)
            {
                if (!IsSafeFileName(name))
                    throw new InvalidDataException("上游名单里有不合法的文件名（" + name + "），已停止更新。");
            }

            var staging = target + ".new";
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            var certDir = Path.Combine(staging, "Certificates");
            Directory.CreateDirectory(certDir);
            try
            {
                var oldCertDir = Path.Combine(currentDir, "Certificates");
                for (var i = 0; i < names.Count; i++)
                {
                    var existing = Path.Combine(oldCertDir, names[i]);
                    var bytes = File.Exists(existing) ? File.ReadAllBytes(existing) : await files.Certificate(names[i]).ConfigureAwait(false);
                    Check(names[i], bytes);
                    File.WriteAllBytes(Path.Combine(certDir, names[i]), bytes);
                    progress?.Report((i + 1) * 95 / names.Count);
                }

                // 上游删掉了、但本机已拦截的证书：留在名单里，不然界面上就没法取消拦截了
                var kept = 0;
                var listed = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
                foreach (var vendor in current)
                {
                    foreach (var cert in vendor.Certificates.Where(c => c.IsBlocked && !listed.Contains(c.FileName)))
                    {
                        var from = Path.Combine(oldCertDir, cert.FileName);
                        if (!File.Exists(from))
                            continue;
                        File.Copy(from, Path.Combine(certDir, cert.FileName), true);
                        if (!map.TryGetValue(vendor.Id, out var list) || list == null)
                            map[vendor.Id] = list = new List<string>();
                        list.Add(cert.FileName);
                        listed.Add(cert.FileName);
                        kept++;
                    }
                }

                File.WriteAllText(Path.Combine(staging, "certificate-map.json"),
                    kept == 0 ? Encoding.UTF8.GetString(files.Map) : JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(staging, "display-names.json"), files.Names);
                File.WriteAllBytes(Path.Combine(staging, "LICENSE"), files.License);
                File.WriteAllText(Path.Combine(staging, CertCatalog.SourceFile),
                    sha + "\n" + date.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\nhttps://github.com/" + Repository + "\n");

                var vendors = CertCatalog.LoadFiles(staging);
                if (vendors.Count < MinVendors)
                    throw new InvalidDataException("新名单只读出 " + vendors.Count + " 个厂商，可能出了问题，已停止更新。");

                if (Directory.Exists(target))
                    Directory.Delete(target, true);
                Directory.Move(staging, target);
                progress?.Report(100);

                var oldIds = new HashSet<string>(current.Select(v => v.Id));
                var oldFiles = new HashSet<string>(current.SelectMany(v => v.Certificates).Select(c => c.FileName), StringComparer.OrdinalIgnoreCase);
                return new CatalogUpdateResult
                {
                    Source = CertCatalog.ReadSource(target),
                    VendorCount = vendors.Count,
                    CertificateCount = vendors.Sum(v => v.Certificates.Count),
                    AddedCertificates = vendors.SelectMany(v => v.Certificates).Select(c => c.FileName).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Count(f => !oldFiles.Contains(f)),
                    AddedVendors = vendors.Where(v => !oldIds.Contains(v.Id)).Select(v => v.Name).ToList(),
                    KeptBlocked = kept,
                };
            }
            catch
            {
                try
                {
                    if (Directory.Exists(staging))
                        Directory.Delete(staging, true);
                }
                catch (Exception)
                {
                }
                throw;
            }
        }

        internal static bool IsSafeFileName(string name) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && name.EndsWith(".cer", StringComparison.OrdinalIgnoreCase)
            && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim('.', ' ').Length > 4;

        /// <summary>证书要能读出来、不带私钥、不是微软的。</summary>
        internal static void Check(string name, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxCertificateBytes)
                throw new InvalidDataException("证书 " + name + " 大小不对，已停止更新。");
            X509Certificate2 cert;
            try
            {
                cert = new X509Certificate2(bytes);
            }
            catch (Exception)
            {
                throw new InvalidDataException("证书 " + name + " 读不出来，已停止更新。");
            }
            using (cert)
            {
                if (cert.HasPrivateKey)
                    throw new InvalidDataException("证书 " + name + " 带有私钥，不像是公开的厂商证书，已停止更新。");
                if (IsMicrosoft(cert.SubjectName.Decode(X500DistinguishedNameFlags.UseNewLines)))
                    throw new InvalidDataException("证书 " + name + " 是微软的证书，拦截会影响 Windows 本身，已停止更新。");
            }
        }

        /// <summary>
        /// 只看公司名（CN、O）。不看 OU：VeriSign 发的证书 OU 里常有“Digital ID Class 3 - Microsoft Software Validation v2”，
        /// 名单里 360、YY 的证书就是这样。subject 每行一个字段（UseNewLines）。
        /// </summary>
        internal static bool IsMicrosoft(string subject)
        {
            if (subject == null)
                return false;
            foreach (var raw in subject.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if ((line.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) || line.StartsWith("O=", StringComparison.OrdinalIgnoreCase))
                    && line.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
