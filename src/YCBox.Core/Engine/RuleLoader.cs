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
        private const string BuiltInResource = "YCBox.Core.Rules.builtin-rules.json";

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
            MissingMemberHandling = MissingMemberHandling.Ignore
        };

        public static IReadOnlyList<CleanRule> LoadBuiltIn()
        {
            var assembly = typeof(RuleLoader).Assembly;
            using (var stream = assembly.GetManifestResourceStream(BuiltInResource))
            {
                if (stream == null)
                    throw new InvalidOperationException("找不到内置规则资源：" + BuiltInResource);
                using (var reader = new StreamReader(stream))
                    return LoadFromJson(reader.ReadToEnd());
            }
        }

        public static IReadOnlyList<CleanRule> LoadFromJson(string json)
        {
            var rules = JsonConvert.DeserializeObject<List<CleanRule>>(json, Settings) ?? new List<CleanRule>();
            Validate(rules);
            return rules;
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
                if (rule.Targets.Any(t => string.IsNullOrWhiteSpace(t.Path)))
                    throw new InvalidDataException("规则存在空路径：" + rule.Id);
            }
        }
    }
}
