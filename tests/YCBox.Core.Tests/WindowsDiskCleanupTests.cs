using System.Collections.Generic;
using FluentCleaner.Models;
using Xunit;

namespace YCBox.Core.Tests
{
    public class WindowsDiskCleanupTests
    {
        [Fact]
        public void KnownSafeHandler_IsChineseAndSelectedByDefault()
        {
            var entry = WindowsDiskCleanup.CreateEntry("Delivery Optimization Files", "Delivery Optimization Files", null);
            Assert.Equal("传递优化文件", DisplayNames.EntryName(entry));
            Assert.Equal("Delivery Optimization Files", entry.VolumeCache);
            Assert.True(CleanupEngine.IsDefaultSelected(entry, DisplayNames.Warning(entry)));
            DisplayNames.Category(entry, out var category);
            Assert.Equal("Windows 磁盘清理", category);
        }

        [Theory]
        [InlineData("Update Cleanup")]
        [InlineData("Previous Installations")]
        [InlineData("Device Driver Packages")]
        [InlineData("Windows ESD installation files")]
        [InlineData("User file versions")]
        [InlineData("Recycle Bin")]
        public void RiskyHandler_IsNotSelectedByDefault(string key)
        {
            var entry = WindowsDiskCleanup.CreateEntry(key, null, null);
            Assert.False(string.IsNullOrEmpty(DisplayNames.Warning(entry)));
            Assert.False(CleanupEngine.IsDefaultSelected(entry, DisplayNames.Warning(entry)));
        }

        [Fact]
        public void UnknownHandler_UsesWindowsNameAndIsNotSelected()
        {
            var entry = WindowsDiskCleanup.CreateEntry("Some New Handler", "某个新的清理项目", "系统提供的说明");
            Assert.Equal("某个新的清理项目", DisplayNames.EntryName(entry));
            Assert.Equal("系统提供的说明", WindowsDiskCleanup.Description(entry));
            Assert.False(CleanupEngine.IsDefaultSelected(entry, DisplayNames.Warning(entry)));
        }

        [Fact]
        public void Winapp2RecycleBin_IsNotSelectedByDefault()
        {
            var entry = new CleanerEntry { Name = "Windows Recycle Bin", LangSecRef = 3025, Default = true };
            Assert.Equal(DisplayNames.RecycleBinWarning, DisplayNames.Warning(entry));
            Assert.False(CleanupEngine.IsDefaultSelected(entry, DisplayNames.Warning(entry)));
        }

        [Fact]
        public void DangerousHandlers_AreSkipped()
        {
            Assert.True(WindowsDiskCleanup.IsSkipped("DownloadsFolder"));
            Assert.True(WindowsDiskCleanup.IsSkipped("Compress old files"));
        }

        private static CleanupItem Item(CleanerEntry entry) =>
            new CleanupItem { Entry = entry, Result = new ScanResult { Entry = entry, TotalBytes = 1 }, Name = entry.Name };

        [Fact]
        public void Merge_DropsDiskCleanupTwinWhenWinapp2FoundIt()
        {
            var rules = new List<CleanupItem> { Item(new CleanerEntry { Name = "Windows Recycle Bin" }) };
            var system = new List<CleanupItem>
            {
                Item(WindowsDiskCleanup.CreateEntry("Recycle Bin", null, null)),
                Item(WindowsDiskCleanup.CreateEntry("Delivery Optimization Files", null, null)),
            };

            var merged = CleanupEngine.Merge(rules, system);

            Assert.Equal(2, merged.Count);
            Assert.DoesNotContain(merged, i => i.Entry.VolumeCache == "Recycle Bin");
        }

        [Fact]
        public void Merge_KeepsDiskCleanupTwinWhenWinapp2FoundNothing()
        {
            var system = new List<CleanupItem> { Item(WindowsDiskCleanup.CreateEntry("Recycle Bin", null, null)) };
            var merged = CleanupEngine.Merge(new List<CleanupItem>(), system);
            Assert.Single(merged);
        }
    }
}
