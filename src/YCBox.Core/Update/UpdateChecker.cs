using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YCBox.Core.Update
{
    /// <summary>发行版里的便携版压缩包。</summary>
    public sealed class ReleasePackage
    {
        public string Name { get; internal set; }
        public Uri Url { get; internal set; }
        public long Size { get; internal set; }

        /// <summary>GitHub 给这个文件算的 SHA-256（大写十六进制）。</summary>
        public string Sha256 { get; internal set; }
    }

    /// <summary>GitHub 上最新的正式版。</summary>
    public sealed class ReleaseInfo
    {
        public Version Version { get; internal set; }
        public string Tag { get; internal set; }
        public string Notes { get; internal set; }
        public Uri PageUrl { get; internal set; }
        public DateTimeOffset PublishedAt { get; internal set; }

        /// <summary>便携版压缩包；发行版里没有（或没有 SHA-256）时为 null，只能到发布页手动下载。</summary>
        public ReleasePackage Package { get; internal set; }
    }

    /// <summary>
    /// 检查 GitHub Releases 上有没有新版本。
    /// 只认本仓库的正式版（releases/latest 本身就跳过草稿和预发布版），
    /// 压缩包必须叫 YCBox-版本号.zip，并带 SHA-256，下载后用它校验。
    ///
    /// 先读最新正式版附带的 latest.json（发布流程生成，走 github.com 的下载地址）：
    /// GitHub 的 API 不登录时每个 IP 每小时只给 60 次，国内很多人共用一个出口 IP，经常被拒（403“访问太频繁”）；
    /// 下载地址没有这个限制。旧版本的发布里没有 latest.json，读不到时再退回 API。
    /// </summary>
    public static class UpdateChecker
    {
        public const string Repository = "Lewis-Lian/YCBox";
        public const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
        public const string ManifestName = "latest.json";
        public const string ManifestUrl = "https://github.com/" + Repository + "/releases/latest/download/" + ManifestName;

        /// <summary>latest.json 的大小上限（正常不到 2 KB，主要是更新内容）。</summary>
        internal const int MaxManifestBytes = 256 * 1024;

        /// <summary>正在运行的版本（只取前三段）。</summary>
        public static Version CurrentVersion
        {
            get
            {
                var v = (Assembly.GetEntryAssembly() ?? typeof(UpdateChecker).Assembly).GetName().Version;
                return Normalize(v) ?? new Version(0, 0, 0);
            }
        }

        public static string PackageName(Version version) => "YCBox-" + Format(version) + ".zip";

        /// <summary>显示用的版本号：0.2.0、1.0.3。</summary>
        public static string Format(Version version) =>
            version == null ? "" : version.Major + "." + version.Minor + "." + Math.Max(0, version.Build);

        /// <summary>v1.2 / 1.2.3 / V1.2.3.4 → 1.2.3（第四段不比较）。格式不对返回 null。</summary>
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return null;
            var text = tag.Trim().TrimStart('v', 'V');
            return Version.TryParse(text, out var v) ? Normalize(v) : null;
        }

        private static Version Normalize(Version v) =>
            v == null ? null : new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        public static bool IsNewer(ReleaseInfo release, Version current) =>
            release?.Version != null && current != null && release.Version > current;

        /// <summary>查最新正式版。网络不通、GitHub 限流等都会抛异常（消息可直接给用户看）。</summary>
        public static async Task<ReleaseInfo> CheckAsync(CancellationToken token = default)
        {
            // Win7 / .NET 4.8 默认可能不启用 TLS 1.2
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("YCBox-Updater");
                Exception manifestError;
                try
                {
                    return await CheckManifestAsync(client, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    manifestError = ex;
                }

                try
                {
                    return await CheckApiAsync(client, token).ConfigureAwait(false);
                }
                catch (Exception) when (!(manifestError is ManifestMissingException) && !token.IsCancellationRequested)
                {
                    // 两条路都不通：报 latest.json 那边的原因（它不受限流影响，更说明问题）
                    throw manifestError;
                }
            }
        }

        /// <summary>最新正式版里没有 latest.json（旧版本的发布），或者内容不对。</summary>
        private sealed class ManifestMissingException : Exception
        {
        }

        private static async Task<ReleaseInfo> CheckManifestAsync(HttpClient client, CancellationToken token)
        {
            using (var response = await client.GetAsync(ManifestUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new ManifestMissingException();
                response.EnsureSuccessStatusCode();
                // 下载地址会转到 GitHub 自己的文件服务器，只要求仍是 HTTPS
                if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidDataException("版本信息被转到了不安全的连接，已停止。");
                if (response.Content.Headers.ContentLength > MaxManifestBytes)
                    throw new ManifestMissingException();
                var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (bytes.Length > MaxManifestBytes)
                    throw new ManifestMissingException();
                return ParseManifest(Encoding.UTF8.GetString(bytes)) ?? throw new ManifestMissingException();
            }
        }

        private static async Task<ReleaseInfo> CheckApiAsync(HttpClient client, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, LatestApi))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                        throw new InvalidDataException("还没有发布过正式版。");
                    if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                        throw new InvalidDataException("GitHub 暂时拒绝了请求（访问太频繁），请过一会儿再试。");
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return ParseRelease(json) ?? throw new InvalidDataException("GitHub 返回的版本信息看不懂。");
                }
            }
        }

        /// <summary>
        /// 解析发布流程生成的 latest.json：
        /// {"version":"1.2.3","tag":"v1.2.3","published_at":"…","notes":"…","package":{"name":"YCBox-1.2.3.zip","size":123,"sha256":"…"}}。
        /// 下载地址不从文件里读，按 tag 和文件名拼成本仓库的固定地址。格式不对返回 null。
        /// </summary>
        internal static ReleaseInfo ParseManifest(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                using (var doc = JsonDocument.Parse(json.TrimStart('\uFEFF')))
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                        return null;
                    var tag = Text(root, "tag");
                    var version = ParseVersion(tag);
                    if (version == null || version != ParseVersion(Text(root, "version")))
                        return null;

                    var release = new ReleaseInfo
                    {
                        Version = version,
                        Tag = tag,
                        Notes = (Text(root, "notes") ?? "").Trim(),
                        PageUrl = OfficialPage(ReleasesPage + "/tag/" + Uri.EscapeDataString(tag)) ?? new Uri(ReleasesPage),
                    };
                    if (DateTimeOffset.TryParse(Text(root, "published_at"), out var published))
                        release.PublishedAt = published;

                    if (root.TryGetProperty("package", out var package) && package.ValueKind == JsonValueKind.Object)
                    {
                        var wanted = PackageName(version);
                        var sha = ParseDigest("sha256:" + Text(package, "sha256"));
                        var url = OfficialDownload("https://github.com/" + Repository + "/releases/download/" + Uri.EscapeDataString(tag) + "/" + wanted, tag);
                        if (string.Equals(Text(package, "name"), wanted, StringComparison.OrdinalIgnoreCase) && sha != null && url != null)
                        {
                            release.Package = new ReleasePackage
                            {
                                Name = wanted,
                                Url = url,
                                Size = package.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                                Sha256 = sha,
                            };
                        }
                    }
                    return release;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>解析 releases/latest 的 JSON。草稿、预发布版、版本号不对时返回 null。</summary>
        internal static ReleaseInfo ParseRelease(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || Bool(root, "draft") || Bool(root, "prerelease"))
                        return null;
                    var tag = Text(root, "tag_name");
                    var version = ParseVersion(tag);
                    if (version == null)
                        return null;

                    var release = new ReleaseInfo
                    {
                        Version = version,
                        Tag = tag,
                        Notes = (Text(root, "body") ?? "").Trim(),
                        PageUrl = OfficialPage(Text(root, "html_url")) ?? new Uri(ReleasesPage),
                    };
                    if (DateTimeOffset.TryParse(Text(root, "published_at"), out var published))
                        release.PublishedAt = published;

                    if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                    {
                        var wanted = PackageName(version);
                        foreach (var asset in assets.EnumerateArray())
                        {
                            if (!string.Equals(Text(asset, "name"), wanted, StringComparison.OrdinalIgnoreCase))
                                continue;
                            var url = OfficialDownload(Text(asset, "browser_download_url"), tag);
                            var sha = ParseDigest(Text(asset, "digest"));
                            if (url == null || sha == null)
                                break;
                            release.Package = new ReleasePackage
                            {
                                Name = wanted,
                                Url = url,
                                Size = asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                                Sha256 = sha,
                            };
                            break;
                        }
                    }
                    return release;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>"sha256:abcd…"（64 位十六进制）→ 大写十六进制；其他格式返回 null。</summary>
        internal static string ParseDigest(string digest)
        {
            if (string.IsNullOrEmpty(digest) || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                return null;
            var hex = digest.Substring(7);
            if (hex.Length != 64)
                return null;
            foreach (var c in hex)
            {
                if (!Uri.IsHexDigit(c))
                    return null;
            }
            return hex.ToUpperInvariant();
        }

        /// <summary>只接受本仓库这个 tag 下的下载地址。</summary>
        internal static Uri OfficialDownload(string url, string tag)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
                return null;
            var prefix = "/" + Repository + "/releases/download/" + tag + "/";
            return uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? uri : null;
        }

        /// <summary>“更新内容”按钮只打开本仓库的发布页。</summary>
        internal static Uri OfficialPage(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
                return null;
            return uri.AbsolutePath.StartsWith("/" + Repository + "/releases", StringComparison.OrdinalIgnoreCase) ? uri : null;
        }

        private static string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }
}
