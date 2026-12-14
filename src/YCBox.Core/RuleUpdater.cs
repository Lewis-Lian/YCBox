using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FluentCleaner.Services;

namespace YCBox.Core
{
    public sealed class RuleUpdateResult
    {
        public string Version { get; internal set; }
        public int EntryCount { get; internal set; }
    }

    /// <summary>在线更新 Winapp2 规则库（来源同 FluentCleaner）。下载并校验通过后才替换，失败时保留原规则。</summary>
    public static class RuleUpdater
    {
        /// <summary>少于这么多条规则，视为下载内容不完整或不是规则库。</summary>
        public const int MinimumEntries = 1000;

        public static async Task<RuleUpdateResult> UpdateWinapp2Async(CancellationToken token = default)
        {
            // Win7 / .NET 4.8 默认可能不启用 TLS 1.2，GitHub 要求 TLS 1.2
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            string content;
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("YCBox");
                using (var response = await client.GetAsync(RuleFiles.Winapp2UpdateUrl, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }

            var count = Validate(content);

            Directory.CreateDirectory(RuleFiles.UserDir);
            var target = Path.Combine(RuleFiles.UserDir, RuleFiles.Winapp2FileName);
            var temp = target + ".download";
            File.WriteAllText(temp, content);
            if (File.Exists(target))
                File.Replace(temp, target, null);
            else
                File.Move(temp, target);

            return new RuleUpdateResult { Version = RuleFiles.ReadVersion(target), EntryCount = count };
        }

        /// <summary>校验下载内容是有效的规则库，返回规则条数。</summary>
        public static int Validate(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidDataException("下载的规则库为空。");

            var count = new Winapp2Parser().Parse(content).Count;
            if (count < MinimumEntries)
                throw new InvalidDataException("下载的规则库不完整（只有 " + count + " 条规则）。");

            return count;
        }
    }
}
