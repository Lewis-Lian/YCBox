using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using YCBox.Core.Models;

namespace YCBox.Core.Engine
{
    public static class RuleLoader
    {
        private const string BuiltInPrefix = "YCBox.Core.Rules.";

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
            MissingMemberHandling = MissingMemberHandling.Ignore
        };

        /// <summary>加载内置规则：Rules 目录下所有 json，按文件名顺序（10-system、20-browsers…）。</summary>
        public static IReadOnlyList<CleanRule> LoadBuiltIn()
        {
            var assembly = typeof(RuleLoader).Assembly;
            var resources = assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(BuiltInPrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            if (resources.Count == 0)
                throw new InvalidOperationException("找不到内置规则资源");

            var rules = new List<CleanRule>();
            foreach (var name in resources)
            {
                using (var stream = assembly.GetManifestResourceStream(name))
                using (var reader = new StreamReader(stream))
                    rules.AddRange(Deserialize(reader.ReadToEnd()));
            }

            Validate(rules);
            return rules;
        }

        public static IReadOnlyList<CleanRule> LoadFromJson(string json)
        {
            var rules = Deserialize(json);
            Validate(rules);
            return rules;
        }

        private static List<CleanRule> Deserialize(string json)
        {
            return JsonConvert.DeserializeObject<List<CleanRule>>(json, Settings) ?? new List<CleanRule>();
        }

        private static void Validate(List<CleanRule> rules)
        {
            var duplicate = rules.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new InvalidDataException("规则 ID 重复：" + duplicate.Key);

            foreach (var rule in rules)
            {
                if (string.IsNullOrWhiteSpace(rule.Id) || string.IsNullOrWhiteSpace(rule.Name))
                    throw new InvalidDataException("规则缺少 id 或 name");
                if (rule.Targets == null || rule.Targets.Count == 0)
                    throw new InvalidDataException("规则没有清理目标：" + rule.Id);
                if (rule.Targets.Any(t => t == null || string.IsNullOrWhiteSpace(t.Path)))
                    throw new InvalidDataException("规则存在空路径：" + rule.Id);
                if (rule.Targets.Any(t => t.MinAgeHours < 0 || t.MinAgeDays < 0))
                    throw new InvalidDataException("规则的时间条件不能为负数：" + rule.Id);
            }
        }
    }
}
