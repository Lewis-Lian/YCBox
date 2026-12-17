using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.Uninstall
{
    /// <summary>官网上最新的便携版。</summary>
    public sealed class HiBitRelease
    {
        public string Version { get; internal set; }
        public Uri ZipUrl { get; internal set; }
    }

    /// <summary>
    /// HiBit Uninstaller（HiBitSoft 的闭源免费软件）。YCBox 不附带它：用户点按钮并确认后，
    /// 才从官网下载便携版到 %LocalAppData%\YCBox\Tools\HiBitUninstaller，再运行它。
    /// 便携版的 zip 名字里带版本号（HiBitUninstaller-Portable-4.0.10.zip），所以每次都先读官网页面找到最新的链接。
    /// 它的 exe 没有数字签名，只能靠：固定的官网域名 + 只走 HTTPS + 检查 zip 内容和 exe 文件头。
    /// </summary>
    public static class HiBitTool
    {
        public const string Host = "www.hibitsoft.ir";
        public const string PageUrl = "https://" + Host + "/Uninstaller.html";
        public const string ExeName = "HiBitUninstaller-Portable.exe";

        /// <summary>zip 比这个大就不是我们要的文件（4.0.10 约 6 MB）。</summary>
        internal const long MaxZipBytes = 64L * 1024 * 1024;

        /// <summary>exe 比这个小就不完整（4.0.10 约 15 MB）。</summary>
        internal const long MinExeBytes = 1024 * 1024;

        private static readonly Regex PortableLink = new Regex(
            @"href\s*=\s*[""'](?<path>[^""']*HiBitUninstaller-Portable-(?<ver>\d+(?:\.\d+){1,3})\.zip)[""']",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string ToolDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "Tools", "HiBitUninstaller");

        public static string ExePath => Path.Combine(ToolDir, ExeName);

        private static string VersionFile => Path.Combine(ToolDir, "version.txt");

        public static bool IsDownloaded => InstalledApp.SafeExists(ExePath);

        /// <summary>已下载的版本号，不知道时为 null。</summary>
        public static string DownloadedVersion
        {
            get
            {
                try
                {
                    return File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Split('\n')[0].Trim() : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        /// <summary>从官网页面里找便携版的链接。只接受官网域名下的 HTTPS 地址，找不到返回 null。</summary>
        internal static HiBitRelease ParseRelease(string html, Uri page)
        {
            if (string.IsNullOrEmpty(html))
                return null;
            foreach (Match match in PortableLink.Matches(html))
            {
                if (!Uri.TryCreate(page, WebUtility.HtmlDecode(match.Groups["path"].Value), out var url))
                    continue;
                if (url.Scheme != Uri.UriSchemeHttps || !string.Equals(url.Host, Host, StringComparison.OrdinalIgnoreCase))
                    continue;
                return new HiBitRelease { Version = match.Groups["ver"].Value, ZipUrl = url };
            }
            return null;
        }

        /// <summary>下载并解压最新的便携版，返回版本号。progress 报告 0–100。</summary>
        public static async Task<string> DownloadAsync(IProgress<int> progress, CancellationToken token = default)
        {
            // Win7 / .NET 4.8 默认可能不启用 TLS 1.2
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            Directory.CreateDirectory(ToolDir);
            var zip = Path.Combine(ToolDir, "download.zip");
            HiBitRelease release;
            using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) YCBox");
                release = await FetchReleaseAsync(client, token).ConfigureAwait(false);

                using (var response = await client.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    EnsureOfficial(response);
                    var total = response.Content.Headers.ContentLength ?? 0;
                    if (total > MaxZipBytes)
                        throw new InvalidDataException("下载的文件太大，不像是 HiBit Uninstaller 便携版。");
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = File.Create(zip))
                    {
                        var buffer = new byte[81920];
                        long done = 0;
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                        {
                            done += read;
                            if (done > MaxZipBytes)
                                throw new InvalidDataException("下载的文件太大，不像是 HiBit Uninstaller 便携版。");
                            await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                            if (total > 0)
                                progress?.Report((int)(done * 100 / total));
                        }
                    }
                }
            }

            try
            {
                var sha256 = ExtractExe(zip, ToolDir);
                File.WriteAllText(VersionFile, release.Version + "\n" + release.ZipUrl + "\nSHA256 " + sha256 + "\n");
            }
            finally
            {
                TryDelete(zip);
            }
            progress?.Report(100);
            return release.Version;
        }

        /// <summary>读官网页面，找到最新便携版的版本号和下载地址。</summary>
        internal static async Task<HiBitRelease> FetchReleaseAsync(HttpClient client, CancellationToken token)
        {
            var page = new Uri(PageUrl);
            string html;
            using (var response = await client.GetAsync(page, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                EnsureOfficial(response);
                html = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            return ParseRelease(html, page)
                   ?? throw new InvalidDataException("官网页面上没找到便携版的下载链接，可能是官网改版了。");
        }

        /// <summary>重定向到别处（或降为 HTTP）都不接受。</summary>
        private static void EnsureOfficial(HttpResponseMessage response)
        {
            var final = response.RequestMessage?.RequestUri;
            if (final == null || final.Scheme != Uri.UriSchemeHttps || !string.Equals(final.Host, Host, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("下载地址被转到了官网以外的地方（" + final + "），已停止下载。");
        }

        /// <summary>
        /// 从 zip 里取出 HiBitUninstaller-Portable.exe（只取这一个文件，不管 zip 里写的目录），检查是 Windows 程序后替换旧版。
        /// 返回 exe 的 SHA256。
        /// </summary>
        internal static string ExtractExe(string zipPath, string targetDir)
        {
            var target = Path.Combine(targetDir, ExeName);
            var temp = target + ".new";
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry entry = null;
                foreach (var e in archive.Entries)
                {
                    if (string.Equals(e.Name, ExeName, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = e;
                        break;
                    }
                }
                if (entry == null)
                    throw new InvalidDataException("下载的压缩包里没有 " + ExeName + "，可能是官网改版了。");
                if (entry.Length < MinExeBytes || entry.Length > MaxZipBytes * 4)
                    throw new InvalidDataException("压缩包里的 " + ExeName + " 大小不对，已停止。");
                entry.ExtractToFile(temp, true);
            }

            try
            {
                if (!LooksLikeWindowsProgram(temp))
                    throw new InvalidDataException("下载的 " + ExeName + " 不是有效的 Windows 程序，已停止。");
                var hash = Sha256(temp);
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(temp, target);
                return hash;
            }
            finally
            {
                TryDelete(temp);
            }
        }

        /// <summary>MZ 头 + PE 签名。</summary>
        internal static bool LooksLikeWindowsProgram(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D)
                        return false;
                    stream.Position = 0x3C;
                    var pe = reader.ReadInt32();
                    if (pe <= 0 || pe > stream.Length - 4)
                        return false;
                    stream.Position = pe;
                    return reader.ReadUInt32() == 0x00004550;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        /// <summary>运行已下载的 HiBit Uninstaller，返回它的进程（拿不到时为 null）。</summary>
        public static Process Start()
        {
            return Process.Start(new ProcessStartInfo(ExePath)
            {
                UseShellExecute = true,
                WorkingDirectory = ToolDir,
            });
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception)
            {
            }
        }
    }
}
