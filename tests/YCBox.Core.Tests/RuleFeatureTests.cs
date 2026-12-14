using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Engine;
using YCBox.Core.Models;

namespace YCBox.Core.Tests
{
    public class RuleFeatureTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        private static CleanRule Rule(params CleanTarget[] targets) => new CleanRule
        {
            Id = "test",
            Name = "测试",
            Targets = targets.ToList()
        };

        [Fact]
        public void Excludes_SkipMatchingDirectoriesAndFiles()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"cache\a.tmp");
                temp.CreateFile(@"Msg\chat.db");
                temp.CreateFile(@"keep.db");
                temp.CreateFile(@"deep\x\keep2.db");

                var target = new CleanTarget { Path = temp.Path, Excludes = new List<string> { "Msg", "*.db" } };
                var result = new Scanner(() => Now).Scan(Rule(target));

                Assert.Single(result.Files);
                Assert.EndsWith(@"cache\a.tmp", result.Files[0].Path);
            }
        }

        [Fact]
        public void MinAgeDays_IsRespected()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile("old.jpg", lastWriteUtc: Now.AddDays(-200));
                temp.CreateFile("recent.jpg", lastWriteUtc: Now.AddDays(-30));

                var result = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path, MinAgeDays = 180 }));

                Assert.Single(result.Files);
                Assert.EndsWith("old.jpg", result.Files[0].Path);
            }
        }

        [Fact]
        public void Clean_KeepsDirectoriesItDidNotEmpty()
        {
            using (var temp = new TempDirectory())
            {
                temp.CreateFile(@"sub\a.tmp");
                var preExistingEmpty = Path.Combine(temp.Path, "empty-before");
                Directory.CreateDirectory(preExistingEmpty);

                var scan = new Scanner(() => Now).Scan(Rule(new CleanTarget { Path = temp.Path }));
                new Cleaner().Clean(new List<RuleScanResult> { scan });

                Assert.False(Directory.Exists(Path.Combine(temp.Path, "sub")));
                Assert.True(Directory.Exists(preExistingEmpty));
            }
        }

        [Fact]
        public void IsDetected_DependsOnPathExistence()
        {
            using (var temp = new TempDirectory())
            {
                Assert.True(Scanner.IsDetected(Rule(new CleanTarget { Path = temp.Path })));
                Assert.False(Scanner.IsDetected(Rule(new CleanTarget { Path = Path.Combine(temp.Path, "not-installed") })));
            }
        }

        [Fact]
        public void DocumentsToken_ExpandsToDocumentsFolder()
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!Directory.Exists(documents))
                return;

            var expanded = PathExpander.Expand("%DOCUMENTS%");

            Assert.Single(expanded);
            Assert.Equal(documents.TrimEnd('\\'), expanded[0].TrimEnd('\\'), ignoreCase: true);
        }

        [Fact]
        public void ProcessChecker_FindsCurrentProcess()
        {
            string current;
            using (var p = Process.GetCurrentProcess())
                current = p.ProcessName;

            var running = ProcessChecker.FindRunning(new[] { current + ".exe", "ycbox-no-such-process.exe" });

            Assert.Equal(new[] { current }, running);
        }

        [Fact]
        public void BuiltInRules_UseKnownCategories()
        {
            var known = new HashSet<string> { "系统垃圾", "浏览器", "聊天软件", "常用软件", "显卡缓存", "开发工具" };
            foreach (var rule in RuleLoader.LoadBuiltIn())
                Assert.True(known.Contains(rule.Category), rule.Id + " 的分类未知：" + rule.Category);
        }

        [Fact]
        public void BuiltInRules_ChatMediaAndDevCachesAreCaution()
        {
            var rules = RuleLoader.LoadBuiltIn().ToDictionary(r => r.Id);

            Assert.Equal(RiskLevel.Caution, rules["wechat-media"].Risk);
            Assert.Equal(RiskLevel.Caution, rules["wechat-files"].Risk);
            Assert.Equal(RiskLevel.Caution, rules["qq-media"].Risk);
            Assert.All(rules.Values.Where(r => r.Category == "开发工具"), r => Assert.Equal(RiskLevel.Caution, r.Risk));
        }

        [Fact]
        public void BuiltInRules_PathsOnlyUseKnownVariables()
        {
            var allowed = new[] { "%TEMP%", "%WINDIR%", "%LOCALAPPDATA%", "%APPDATA%", "%PROGRAMDATA%", "%USERPROFILE%", "%DOCUMENTS%", "%LOCALLOW%" };
            foreach (var rule in RuleLoader.LoadBuiltIn())
            foreach (var target in rule.Targets)
            {
                Assert.StartsWith("%", target.Path);
                var variable = target.Path.Substring(0, target.Path.IndexOf('%', 1) + 1).ToUpperInvariant();
                Assert.True(allowed.Contains(variable), rule.Id + " 使用了未知变量：" + variable);
            }
        }
    }
}
