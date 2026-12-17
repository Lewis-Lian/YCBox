using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RogueCleanerV2;
using Xunit;
using YCBox.Core.Rogue;

namespace YCBox.Core.Tests
{
    /// <summary>流氓软件克星规则更新：解析上游源码、检查、换上、保存。会改全局规则表，测试结束都换回随程序发布的规则。</summary>
    [Collection("RogueRules")]
    public class RogueRulesTests : IDisposable
    {
        public void Dispose() => RogueRules.ResetForTests();

        internal static string RepoFile(params string[] parts)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "YCBox.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
        }

        private static string BundledSource() =>
            File.ReadAllText(RepoFile("third_party", "RogueCleaner", "src", "RogueCleanerV2.cs"), Encoding.UTF8);

        private static byte[] MitLicense() => File.ReadAllBytes(RepoFile("third_party", "RogueCleaner", "LICENSE"));

        private const string ExtraRule =
            "new VendorRule { Name = \"YCBox 测试厂商\", Snark = \"测试\", Boost = 10, Patterns = new [] { \"YCBoxTestVendorQwz\", @\"YCBox\\TestVendorQwz\" }, BadComponents = new [] { \"YCBoxTestVendorQwzPop\" } },\n            ";

        private static string WithExtraRule(string source)
        {
            var at = source.IndexOf("new VendorRule {", StringComparison.Ordinal);
            return source.Substring(0, at) + ExtraRule + source.Substring(at);
        }

        [Fact]
        public void ParsesBundledSourceExactly()
        {
            var parsed = RogueRuleParser.Parse(BundledSource());
            var bundled = RogueRules.BundledRules();
            Assert.Equal("2.0.16", parsed.Version);
            Assert.Equal(RogueRules.BundledVersion, parsed.Version);
            Assert.Equal(bundled.Count, parsed.Rules.Count);
            for (var i = 0; i < bundled.Count; i++)
            {
                Assert.Equal(bundled[i].Name, parsed.Rules[i].Name);
                Assert.Equal(bundled[i].Snark, parsed.Rules[i].Snark);
                Assert.Equal(bundled[i].Boost, parsed.Rules[i].Boost);
                Assert.Equal(bundled[i].BehaviorOnly, parsed.Rules[i].BehaviorOnly);
                Assert.Equal(bundled[i].Patterns, parsed.Rules[i].Patterns);
                Assert.Equal(bundled[i].BadComponents, parsed.Rules[i].BadComponents);
            }
        }

        [Fact]
        public void ParsesCSharpStringForms()
        {
            const string source = @"
                public const string Version = ""9.1.0"";
                private static readonly VendorRule[] Vendors = new VendorRule[]
                {
                    // 注释
                    new VendorRule { Name = ""A \""引号\"" \u4E2D"", Snark = ""x"" + ""y"", Boost = 3, BehaviorOnly = true,
                        Patterns = new string[] { @""C:\Path\""""q"""""", ""tab\tend"", }, BadComponents = new string[0] }, /* 块注释 */
                };";
            var parsed = RogueRuleParser.Parse(source);
            Assert.Equal("9.1.0", parsed.Version);
            var rule = Assert.Single(parsed.Rules);
            Assert.Equal("A \"引号\" 中", rule.Name);
            Assert.Equal("xy", rule.Snark);
            Assert.True(rule.BehaviorOnly);
            Assert.Equal(new[] { "C:\\Path\\\"q\"", "tab\tend" }, rule.Patterns);
            Assert.Empty(rule.BadComponents);
        }

        [Theory]
        [InlineData("new VendorRule { Name = \"a\", Patterns = new [] { \"bb\" }, Weight = 3 },", "新字段 Weight")]
        [InlineData("new VendorRule { Name = \"a\", Patterns = SomeList },", "格式看不懂")]
        [InlineData("new VendorRule { Name = \"a\", Boost = Compute() },", "格式看不懂")]
        [InlineData("new VendorRule { Patterns = new [] { \"bb\" } },", "没有名字")]
        public void RejectsUnknownSyntax(string rule, string message)
        {
            var source = "VendorRule[] Vendors = new VendorRule[] { " + rule + " };";
            var ex = Assert.Throws<InvalidDataException>(() => RogueRuleParser.Parse(source));
            Assert.Contains(message, ex.Message);
        }

        [Fact]
        public void RejectsMissingTable()
        {
            Assert.Throws<InvalidDataException>(() => RogueRuleParser.Parse("class X { }"));
        }

        [Fact]
        public void BundledRulesPassChecks()
        {
            Assert.Empty(RogueRules.TryApply(RogueRules.BundledRules()));
        }

        [Fact]
        public void NewRuleTakesEffect()
        {
            var evidence = new Func<VendorEvidence>(() => new VendorEvidence()
                .AddHuman("YCBoxTestVendorQwz 助手").AddPublisher("YCBoxTestVendorQwz Ltd").AddProduct("YCBoxTestVendorQwz"));
            Assert.False(RuleCatalog.ResolveIdentity(evidence()).Confirmed);

            var rules = RogueRuleParser.Parse(WithExtraRule(BundledSource())).Rules;
            Assert.Empty(RogueRules.TryApply(rules));
            var identity = RuleCatalog.ResolveIdentity(evidence());
            Assert.True(identity.Confirmed);
            Assert.Equal("YCBox 测试厂商", identity.Vendor);

            RogueRules.ResetForTests();
            Assert.False(RuleCatalog.ResolveIdentity(evidence()).Confirmed);
        }

        [Fact]
        public void RuleMatchingLegitSoftwareIsRejectedAndRolledBack()
        {
            var rules = RogueRules.BundledRules();
            rules[0].Patterns = rules[0].Patterns.Concat(new[] { "Google Chrome", "Google LLC" }).ToArray();
            var failures = RogueRules.TryApply(rules);
            Assert.Contains(failures, f => f.Contains("Google Chrome"));
            var now = RogueRules.Snapshot();
            Assert.Equal(RogueRules.BundledRules()[0].Patterns, now[0].Patterns);
        }

        [Fact]
        public void ShapeChecks()
        {
            var few = RogueRules.BundledRules().Take(3).ToList();
            Assert.NotEmpty(RogueRules.TryApply(few));

            var rules = RogueRules.BundledRules();
            rules[1].Patterns = rules[1].Patterns.Concat(new[] { "a" }).ToArray();
            Assert.Contains(RogueRules.CheckShape(rules), f => f.Contains("关键词不对"));

            rules = RogueRules.BundledRules();
            rules[2].Name = rules[3].Name;
            Assert.Contains(RogueRules.CheckShape(rules), f => f.Contains("名字不对"));
        }

        [Fact]
        public void InstallSavesAndReports()
        {
            using (var temp = new TempDirectory())
            {
                var date = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
                var sha = new string('a', 40);
                var result = RogueRuleUpdater.Install(Encoding.UTF8.GetBytes(WithExtraRule(BundledSource())), MitLicense(), sha, date, temp.Path);
                Assert.False(result.UpToDate);
                Assert.Equal(RogueRules.BundledRules().Count + 1, result.RuleCount);
                Assert.Equal(new[] { "YCBox 测试厂商" }, result.AddedVendors);
                Assert.Equal(3, result.AddedPatterns);
                Assert.Equal(sha, RogueRules.Current.Commit);
                Assert.True(RogueRules.Current.IsDownloaded);

                var source = RogueRules.ReadSource(temp.Path);
                Assert.Equal(sha, source.Commit);
                Assert.Equal(date, source.Date);
                Assert.Equal("2.0.16", source.Version);
                var saved = RogueRules.ReadRules(Path.Combine(temp.Path, RogueRules.RulesFile));
                Assert.Equal(result.RuleCount, saved.Count);
                Assert.Equal(new[] { "YCBoxTestVendorQwz", "YCBox\\TestVendorQwz" }, saved[0].Patterns);
                Assert.True(File.Exists(Path.Combine(temp.Path, "LICENSE")));
                Assert.Contains("RogueCleaner", File.ReadAllText(Path.Combine(temp.Path, RogueRules.SourceFile)));
            }
        }

        [Fact]
        public void InstallRefusesNonMitLicense()
        {
            using (var temp = new TempDirectory())
            {
                var ex = Assert.Throws<InvalidDataException>(() => RogueRuleUpdater.Install(Encoding.UTF8.GetBytes(BundledSource()),
                    Encoding.UTF8.GetBytes("GNU GENERAL PUBLIC LICENSE Version 3"), new string('b', 40), DateTimeOffset.UtcNow, temp.Path));
                Assert.Contains("MIT", ex.Message);
                Assert.False(File.Exists(Path.Combine(temp.Path, RogueRules.RulesFile)));
            }
        }

        [Fact]
        public void InstallRefusesBadRulesAndKeepsOld()
        {
            using (var temp = new TempDirectory())
            {
                var source = BundledSource().Replace("\"Qihoo\",", "\"Qihoo\", \"Microsoft\",");
                var ex = Assert.Throws<InvalidDataException>(() => RogueRuleUpdater.Install(Encoding.UTF8.GetBytes(source), MitLicense(),
                    new string('c', 40), DateTimeOffset.UtcNow, temp.Path));
                Assert.Contains("没通过检查", ex.Message);
                Assert.Equal(RogueRules.BundledRules()[0].Patterns, RogueRules.Snapshot()[0].Patterns);
                Assert.False(File.Exists(Path.Combine(temp.Path, RogueRules.SourceFile)));
            }
        }
    }
}
