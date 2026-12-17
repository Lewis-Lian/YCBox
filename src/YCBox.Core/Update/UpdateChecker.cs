using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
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
    /// 压缩包必须叫 YCBox-版本号.zip，并带 GitHub 算好的 SHA-256，下载后用它校验。
    /// </summary>
    public static class UpdateChecker
    {
        public const string Repository = "Lewis-Lian/YCBox";
        public const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repository + "/releases";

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
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await client.GetAsync(LatestApi, token).ConfigureAwait(false))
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
