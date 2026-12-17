using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YCBox.Core.CertBlock;

namespace YCBox.Core.Rogue
{
    /// <summary>“更新规则”的结果。</summary>
    public sealed class RogueRuleUpdateResult
    {
        /// <summary>上游没有新提交，什么都没变。</summary>
        public bool UpToDate { get; internal set; }

        public RogueRuleSource Source { get; internal set; }
        public int RuleCount { get; internal set; }
        public int PatternCount { get; internal set; }

        /// <summary>和更新前相比：新增的厂商、新增的关键词数。</summary>
        public IReadOnlyList<string> AddedVendors { get; internal set; } = new string[0];
        public int AddedPatterns { get; internal set; }
    }

    /// <summary>
    /// 从流氓软件克星的 GitHub 仓库获取最新的厂商规则：查 main 分支最新提交，下载这个提交的 src/v2/RogueCleanerV2.cs，
    /// 只把里面的规则表读成数据（不执行下载的代码），检查通过后换上，并存到 %LocalAppData%\YCBox\RogueRules。
    /// 上游许可证不再是 MIT 就不用。
    /// </summary>
    public static class RogueRuleUpdater
    {
        public const string Repository = "aakk007/RogueCleaner";
        public const string Branch = "main";
        public const string SourcePath = "src/v2/RogueCleanerV2.cs";
        private const string CommitApi = "https://api.github.com/repos/" + Repository + "/commits/" + Branch;
        private const string RawBase = "https://raw.githubusercontent.com/" + Repository + "/";
        internal const int MaxSourceBytes = 8 * 1024 * 1024;
        internal const int MaxLicenseBytes = 64 * 1024;

        public static async Task<RogueRuleUpdateResult> UpdateAsync(CancellationToken token = default)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var current = RogueRules.Current;
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("YCBox-RogueRules");

                string sha;
                DateTimeOffset date;
                using (var request = new HttpRequestMessage(HttpMethod.Get, CommitApi))
                {
                    request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                            throw new InvalidDataException("GitHub 暂时拒绝了请求（访问太频繁），请过一会儿再试。");
                        response.EnsureSuccessStatusCode();
                        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        (sha, date) = CertCatalogUpdater.ParseCommit(json) ?? throw new InvalidDataException("GitHub 返回的提交信息看不懂。");
                    }
                }

                if (sha.StartsWith(current.Commit, StringComparison.OrdinalIgnoreCase) || date <= current.Date)
                    return new RogueRuleUpdateResult
                    {
                        UpToDate = true,
                        Source = current,
                        RuleCount = current.RuleCount,
                    };

                async Task<byte[]> Download(string path, int limit)
                {
                    using (var response = await client.GetAsync(RawBase + sha + "/" + path, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        if (response.StatusCode == HttpStatusCode.NotFound)
                            throw new InvalidDataException("上游仓库里找不到 " + path + "，可能改了目录结构，需要等 YCBox 更新。");
                        response.EnsureSuccessStatusCode();
                        if (response.Content.Headers.ContentLength > limit)
                            throw new InvalidDataException("下载的文件大小不对（" + path + "），已停止更新。");
                        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (bytes.Length > limit)
                            throw new InvalidDataException("下载的文件大小不对（" + path + "），已停止更新。");
                        return bytes;
                    }
                }

                var license = await Download("LICENSE", MaxLicenseBytes).ConfigureAwait(false);
                var source = await Download(SourcePath, MaxSourceBytes).ConfigureAwait(false);
                return Install(source, license, sha, date, RogueRules.DownloadedDir);
            }
        }

        /// <summary>解析、检查、换上并保存。不通过时抛 InvalidDataException，规则保持原样。</summary>
        internal static RogueRuleUpdateResult Install(byte[] sourceBytes, byte[] license, string sha, DateTimeOffset date, string dir)
        {
            var licenseText = Encoding.UTF8.GetString(license);
            if (licenseText.IndexOf("MIT License", StringComparison.OrdinalIgnoreCase) < 0
                || licenseText.IndexOf("Permission is hereby granted, free of charge", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidDataException("流氓软件克星的许可证不再是 MIT，YCBox 不能直接使用新规则。");

            var parsed = RogueRuleParser.Parse(Encoding.UTF8.GetString(sourceBytes));
            var before = RogueRules.Snapshot();
            var failures = RogueRules.TryApply(parsed.Rules);
            if (failures.Count > 0)
                throw new InvalidDataException("新规则没通过检查，仍用原来的规则：" + string.Join("；", failures.Take(3)) +
                                               (failures.Count > 3 ? " 等 " + failures.Count + " 处" : "") + "。");

            var source = new RogueRuleSource
            {
                Commit = sha, Date = date, Version = parsed.Version, IsDownloaded = true, RuleCount = parsed.Rules.Count,
            };
            try
            {
                RogueRules.Save(dir, parsed.Rules, parsed.Version, sha, date, license);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 这次已经换上了，只是下次启动还会用旧规则
                RogueRules.MarkCurrent(source);
                throw new InvalidDataException("新规则这次已经生效，但没能保存（" + ex.Message + "），下次打开 YCBox 还要再更新一次。");
            }
            RogueRules.MarkCurrent(source);

            var oldPatterns = new HashSet<string>(before.SelectMany(r => r.Patterns.Concat(r.BadComponents)), StringComparer.OrdinalIgnoreCase);
            var oldNames = new HashSet<string>(before.Select(r => r.Name));
            return new RogueRuleUpdateResult
            {
                Source = source,
                RuleCount = parsed.Rules.Count,
                PatternCount = parsed.Rules.Sum(r => r.Patterns.Length + r.BadComponents.Length),
                AddedVendors = parsed.Rules.Where(r => !oldNames.Contains(r.Name)).Select(r => r.Name).ToList(),
                AddedPatterns = parsed.Rules.SelectMany(r => r.Patterns.Concat(r.BadComponents))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count(p => !oldPatterns.Contains(p)),
            };
        }
    }
}
