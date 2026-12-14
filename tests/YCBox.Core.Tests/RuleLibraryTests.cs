using System.IO;
using System.Linq;
using FluentCleaner.Models;
using FluentCleaner.Services;
using Xunit;

namespace YCBox.Core.Tests
{
    public class RuleLibraryTests
    {
        private static string Bundled(string name) => Path.Combine(RuleFiles.BundledDir, name);

        [Fact]
        public void BundledWinapp2_ParsesThousandsOfEntries()
        {
            var entries = new Winapp2Parser().Parse(File.ReadAllText(Bundled(RuleFiles.Winapp2FileName)));
            Assert.True(entries.Count > 4000, "规则数：" + entries.Count);
        }

        [Fact]
        public void BundledWinapp2_HasVersion()
        {
            Assert.NotEqual("未知", RuleFiles.ReadVersion(Bundled(RuleFiles.Winapp2FileName)));
        }

        [Fact]
        public void BundledWinsys_EntriesAreWindowsCleanupHandlersWithChineseNames()
        {
            var entries = new Winapp2Parser().Parse(File.ReadAllText(Bundled(RuleFiles.WinsysFileName)));

            Assert.NotEmpty(entries);
            Assert.All(entries, e =>
            {
                Assert.NotNull(e.VolumeCache);
                Assert.False(e.Default);
                Assert.NotEqual(e.Name, DisplayNames.EntryName(e)); // 都有中文名
                Assert.False(string.IsNullOrWhiteSpace(DisplayNames.Warning(e)));
            });
        }

        [Fact]
        public void RiskyBrowserEntries_AreNotDefaultSelected()
        {
            var entries = new Winapp2Parser().Parse(File.ReadAllText(Bundled(RuleFiles.Winapp2FileName)));
            var passwords = entries.Where(e => e.Name.IndexOf("Passwords", System.StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            Assert.NotEmpty(passwords);
            Assert.All(passwords, e => Assert.False(CleanupEngine.IsDefaultSelected(e, DisplayNames.Warning(e))));
        }

        [Fact]
        public void Validate_AcceptsBundledRules()
        {
            var count = RuleUpdater.Validate(File.ReadAllText(Bundled(RuleFiles.Winapp2FileName)));
            Assert.True(count >= RuleUpdater.MinimumEntries);
        }

        [Theory]
        [InlineData("")]
        [InlineData("<html>404 Not Found</html>")]
        [InlineData("[Only One *]\nDetectFile=%Temp%\nFileKey1=%Temp%|*.tmp")]
        public void Validate_RejectsInvalidContent(string content)
        {
            Assert.Throws<InvalidDataException>(() => RuleUpdater.Validate(content));
        }

        [Theory]
        [InlineData(true, "", true)]
        [InlineData(true, "会删除设置", false)]
        [InlineData(false, "", false)]
        public void DefaultSelection_RequiresDefaultAndNoWarning(bool isDefault, string warning, bool expected)
        {
            var entry = new CleanerEntry { Name = "x", Default = isDefault };
            Assert.Equal(expected, CleanupEngine.IsDefaultSelected(entry, warning));
        }

        [Fact]
        public void CategoryNames_AreChinese()
        {
            var entry = new CleanerEntry { Name = "x", LangSecRef = 3025 };
            DisplayNames.Category(entry, out var name);
            Assert.Equal("Windows 系统", name);
        }
    }
}
