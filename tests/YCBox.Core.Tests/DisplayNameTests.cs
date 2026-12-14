using System.IO;
using System.Linq;
using FluentCleaner.Models;
using FluentCleaner.Services;
using Xunit;

namespace YCBox.Core.Tests
{
    public class DisplayNameTests
    {
        private static bool HasChinese(string s) => s.Any(c => c >= 0x4E00 && c <= 0x9FFF);

        private static System.Collections.Generic.List<CleanerEntry> Bundled() =>
            new Winapp2Parser().Parse(File.ReadAllText(Path.Combine(RuleFiles.BundledDir, RuleFiles.Winapp2FileName)));

        [Fact]
        public void EveryBundledRule_HasChineseName()
        {
            var untranslated = Bundled().Where(e => !HasChinese(DisplayNames.EntryName(e)) || !HasChinese(DisplayNames.ShortName(e)))
                .Select(e => e.Name).ToList();
            Assert.True(untranslated.Count == 0, "未翻译：" + string.Join(", ", untranslated.Take(20)));
        }

        [Fact]
        public void EveryBundledWarning_IsTranslated()
        {
            var untranslated = Bundled().Where(e => !string.IsNullOrWhiteSpace(e.Warning))
                .Select(e => DisplayNames.Warning(e))
                .Where(w => w.StartsWith("此项有风险提示") || !HasChinese(w))
                .Distinct().ToList();
            Assert.True(untranslated.Count == 0, "未翻译：" + string.Join(" | ", untranslated));
        }

        [Fact]
        public void BrowserRule_ShowsShortNameInsideItsCategory()
        {
            var entry = new CleanerEntry { Name = "Google Chrome Caches", LangSecRef = 3029 };
            Assert.Equal("Chrome 缓存", DisplayNames.EntryName(entry));
            Assert.Equal("缓存", DisplayNames.ShortName(entry));
            DisplayNames.Category(entry, out var category);
            Assert.Equal("Chrome 浏览器", category);
        }

        [Fact]
        public void SectionBrowser_UsesChineseBrand()
        {
            var entry = new CleanerEntry { Name = "QQBrowser Web Browsing History", Section = "Tencent QQBrowser Web Browser" };
            Assert.Equal("QQ 浏览器浏览记录", DisplayNames.EntryName(entry));
            Assert.Equal("浏览记录", DisplayNames.ShortName(entry));
            DisplayNames.Category(entry, out var category);
            Assert.Equal("QQ 浏览器", category);
        }

        [Theory]
        [InlineData("Windows Recycle Bin", "回收站")]
        [InlineData("Windows Calculator", "计算器缓存与记录")]
        [InlineData("Tencent WeChat", "微信缓存与记录")]
        [InlineData("Spotify - Downloaded Songs", "Spotify 已下载的歌曲")]
        [InlineData("360 Secure Browser Caches", "360 安全浏览器缓存")]
        [InlineData("Cursor Logs", "Cursor 日志")]
        [InlineData("Some Unknown App", "Some Unknown App 缓存与记录")]
        public void Translate_Examples(string english, string chinese)
        {
            Assert.Equal(chinese, DisplayNames.Translate(english).Full);
        }

        [Theory]
        [InlineData(".360 Secure Browser Web Browser", "360 安全浏览器")]
        [InlineData("Yandex Web Browser", "Yandex 浏览器")]
        [InlineData("Games", "游戏")]
        [InlineData("Developer Tools", "开发工具")]
        public void CategoryName_Examples(string english, string chinese)
        {
            Assert.Equal(chinese, DisplayNames.CategoryName(english));
        }

        [Fact]
        public void Warning_CloseBeforeCleaning_IsTranslatedByPattern()
        {
            Assert.Equal("清理前请先关闭 Zed。", DisplayNames.TranslateWarning("Close Zed before cleaning."));
        }

        [Fact]
        public void Warning_Unknown_KeepsOriginalWithChineseNote()
        {
            var text = DisplayNames.TranslateWarning("Something new.");
            Assert.StartsWith("此项有风险提示", text);
            Assert.Contains("Something new.", text);
        }
    }
}
