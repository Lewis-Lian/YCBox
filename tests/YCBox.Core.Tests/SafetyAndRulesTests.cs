using System;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Engine;
using YCBox.Core.Models;

namespace YCBox.Core.Tests
{
    public class SafetyAndRulesTests
    {
        [Theory]
        [InlineData(@"C:\")]
        [InlineData(@"C:\Users")]
        public void ProtectedPaths_AreRejected(string path)
        {
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(path));
        }

        [Fact]
        public void WindowsAndProgramFiles_AreRejected()
        {
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(Environment.GetFolderPath(Environment.SpecialFolder.System)));
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            Assert.False(FileSystemSafety.IsAllowedCleanRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        }

        [Fact]
        public void TempDirectories_AreAllowed()
        {
            Assert.True(FileSystemSafety.IsAllowedCleanRoot(Path.GetTempPath()));
            Assert.True(FileSystemSafety.IsAllowedCleanRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")));
        }

        [Fact]
        public void BuiltInRules_LoadAndAreValid()
        {
            var rules = RuleLoader.LoadBuiltIn();

            Assert.NotEmpty(rules);
            Assert.All(rules, r =>
            {
                Assert.False(string.IsNullOrWhiteSpace(r.Name));
                Assert.False(string.IsNullOrWhiteSpace(r.Category));
                Assert.False(string.IsNullOrWhiteSpace(r.Description));
                Assert.NotEmpty(r.Targets);
            });
            Assert.Equal(rules.Count, rules.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Fact]
        public void BuiltInRules_NoTargetIsProtectedDirectory()
        {
            foreach (var rule in RuleLoader.LoadBuiltIn())
            foreach (var target in rule.Targets)
            foreach (var dir in PathExpander.Expand(target.Path))
                Assert.True(FileSystemSafety.IsAllowedCleanRoot(dir), rule.Id + " → " + dir);
        }

        [Fact]
        public void DuplicateRuleIds_AreRejected()
        {
            const string json = "[{\"id\":\"a\",\"name\":\"A\",\"targets\":[{\"path\":\"%TEMP%\"}]}," +
                                "{\"id\":\"A\",\"name\":\"B\",\"targets\":[{\"path\":\"%TEMP%\"}]}]";
            Assert.Throws<InvalidDataException>(() => RuleLoader.LoadFromJson(json));
        }

        [Fact]
        public void RiskLevel_ParsesFromString()
        {
            const string json = "[{\"id\":\"a\",\"name\":\"A\",\"risk\":\"Caution\",\"targets\":[{\"path\":\"%TEMP%\"}]}]";
            Assert.Equal(RiskLevel.Caution, RuleLoader.LoadFromJson(json)[0].Risk);
        }

        [Theory]
        [InlineData(0, "0 B")]
        [InlineData(1023, "1023 B")]
        [InlineData(1536, "1.5 KB")]
        [InlineData(1073741824, "1.0 GB")]
        public void ByteFormatter_Formats(long bytes, string expected)
        {
            Assert.Equal(expected, ByteFormatter.Format(bytes));
        }
    }
}
