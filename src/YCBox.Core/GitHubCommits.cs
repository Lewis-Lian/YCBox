using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using YCBox.Core.CertBlock;

namespace YCBox.Core
{
    /// <summary>
    /// 查 GitHub 仓库某个分支的最新提交（规则更新用）。
    /// 先读网页自带的提交记录订阅 github.com/仓库/commits/分支.atom：
    /// GitHub 的 API 不登录时每个 IP 每小时只给 60 次，国内很多人共用一个出口 IP，经常被拒（403“访问太频繁”），订阅没有这个限制。
    /// 订阅读不到或者看不懂时再退回 API。
    /// </summary>
    public static class GitHubCommits
    {
        internal const int MaxFeedBytes = 1024 * 1024;

        public static string FeedUrl(string repository, string branch) => "https://github.com/" + repository + "/commits/" + branch + ".atom";

        public static string ApiUrl(string repository, string branch) => "https://api.github.com/repos/" + repository + "/commits/" + branch;

        /// <summary>返回最新提交的完整 SHA（小写）和提交时间。都查不到时抛异常（消息可直接给用户看）。</summary>
        public static async Task<(string Sha, DateTimeOffset Date)> LatestAsync(HttpClient client, string repository, string branch, CancellationToken token)
        {
            Exception feedError;
            try
            {
                return await FromFeedAsync(client, repository, branch, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                feedError = ex;
            }

            try
            {
                return await FromApiAsync(client, repository, branch, token).ConfigureAwait(false);
            }
            catch (Exception) when (!token.IsCancellationRequested && !(feedError is InvalidDataException))
            {
                // 两条路都不通：报订阅那边的原因（网络问题），API 的“访问太频繁”反而会误导
                throw feedError;
            }
        }

        private static async Task<(string, DateTimeOffset)> FromFeedAsync(HttpClient client, string repository, string branch, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, FeedUrl(repository, branch)))
            {
                request.Headers.Accept.ParseAdd("application/atom+xml");
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaxFeedBytes)
                        throw new InvalidDataException("GitHub 返回的提交记录大小不对。");
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (bytes.Length > MaxFeedBytes)
                        throw new InvalidDataException("GitHub 返回的提交记录大小不对。");
                    using (var stream = new MemoryStream(bytes))
                        return ParseFeed(stream) ?? throw new InvalidDataException("GitHub 返回的提交记录看不懂。");
                }
            }
        }

        private static async Task<(string, DateTimeOffset)> FromApiAsync(HttpClient client, string repository, string branch, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl(repository, branch)))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                        throw new InvalidDataException("GitHub 暂时拒绝了请求（访问太频繁），请过一会儿再试。");
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return CertCatalogUpdater.ParseCommit(json) ?? throw new InvalidDataException("GitHub 返回的提交信息看不懂。");
                }
            }
        }

        /// <summary>
        /// 解析 commits/分支.atom：第一个 entry 就是最新提交。
        /// id 形如 tag:github.com,2008:Grit::Commit/40 位 SHA，updated 是提交时间（和 API 的 committer.date 一致）。看不懂返回 null。
        /// </summary>
        internal static (string Sha, DateTimeOffset Date)? ParseFeed(Stream stream)
        {
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (var reader = XmlReader.Create(stream, settings))
                {
                    XNamespace atom = "http://www.w3.org/2005/Atom";
                    var entry = XDocument.Load(reader).Root?.Elements(atom + "entry").FirstOrDefault();
                    if (entry == null)
                        return null;
                    var id = ((string)entry.Element(atom + "id") ?? "").Trim();
                    var slash = id.LastIndexOf('/');
                    var sha = slash < 0 ? "" : id.Substring(slash + 1);
                    if (!id.StartsWith("tag:github.com,", StringComparison.Ordinal) || sha.Length != 40 || !sha.All(Uri.IsHexDigit))
                        return null;
                    if (!DateTimeOffset.TryParse(((string)entry.Element(atom + "updated") ?? "").Trim(), CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal, out var when))
                        return null;
                    return (sha.ToLowerInvariant(), when);
                }
            }
            catch (XmlException)
            {
                return null;
            }
        }
    }
}
