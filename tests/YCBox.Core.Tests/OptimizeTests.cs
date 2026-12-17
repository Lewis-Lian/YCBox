using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Xunit;
using YCBox.Core.Optimize;

namespace YCBox.Core.Tests
{
    public class OptimizeTests
    {
        private static OptimizeItem ById(string id) => OptimizeCatalog.All.Single(i => i.Id == id);

        [Fact]
        public void Catalog_ids_are_unique_and_every_item_is_complete()
        {
            var all = OptimizeCatalog.All;
            Assert.Equal(all.Count, all.Select(i => i.Id).Distinct().Count());
            foreach (var item in all)
            {
                Assert.Contains(item.Category, OptimizeCatalog.Categories);
                Assert.False(string.IsNullOrWhiteSpace(item.Title), item.Id);
                Assert.False(string.IsNullOrWhiteSpace(item.Description), item.Id);
                Assert.NotEmpty(item.Settings);
                foreach (var s in item.Settings)
                {
                    Assert.False(string.IsNullOrWhiteSpace(s.Path), item.Id);
                    Assert.False(s.Path.StartsWith("HKEY", StringComparison.OrdinalIgnoreCase), item.Id);
                    if (s.Kind == OptimizeValueKind.DWord)
                    {
                        Assert.IsType<int>(s.Optimized);
                        Assert.True(s.Default == null || s.Default is int, item.Id);
                        Assert.NotEqual(s.Default, s.Optimized);
                    }
                    else if (s.Kind == OptimizeValueKind.String)
                    {
                        Assert.IsType<string>(s.Optimized);
                        Assert.True(s.Default == null || s.Default is string, item.Id);
                        Assert.NotEqual(s.Default, s.Optimized);
                    }
                    else
                    {
                        Assert.False(string.IsNullOrEmpty(s.DeleteKeyPath), item.Id);
                        Assert.StartsWith(s.DeleteKeyPath, s.Path);
                    }
                }
            }
        }

        [Fact]
        public void Advanced_items_are_never_recommended_and_every_category_has_items()
        {
            Assert.All(OptimizeCatalog.All.Where(i => i.Level == OptimizeLevel.Advanced), i => Assert.False(i.Recommended, i.Id));
            foreach (var c in OptimizeCatalog.Categories)
                Assert.Contains(OptimizeCatalog.All, i => i.Category == c);
            Assert.All(OptimizeCatalog.All, i => Assert.Equal(
                OptimizeCatalog.AdvancedCategories.Contains(i.Category) ? OptimizeLevel.Advanced : OptimizeLevel.Basic, i.Level));
            Assert.Empty(OptimizeCatalog.BasicCategories.Intersect(OptimizeCatalog.AdvancedCategories));
        }

        [Fact]
        public void No_two_items_change_the_same_value()
        {
            var keys = OptimizeCatalog.All.SelectMany(i => i.Settings.Select(s => s.Hive + "\\" + s.Path.ToLowerInvariant() + "\\" + (s.Name ?? "").ToLowerInvariant())).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }

        [Fact]
        public void Numlock_item_writes_both_the_user_and_the_logon_screen()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("input-numlock");
                foreach (var s in item.Settings)
                    reg.SetValue(s.Hive, s.Path, s.Name, "2147483648", RegistryValueKind.String);
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"), "S-A");
                optimizer.Apply(item);
                Assert.Equal(OptimizeState.Optimized, optimizer.Detect(item));
                Assert.Contains(item.Settings, s => s.Hive == RegistryHive.Users && s.Path.StartsWith(".DEFAULT\\"));
                optimizer.Restore(item);
                foreach (var s in item.Settings)
                {
                    Assert.True(reg.TryGetValue(s.Hive, s.Path, s.Name, out var value, out _));
                    Assert.Equal("2147483648", value);
                }
            }
        }

        [Fact]
        public void Every_item_states_where_it_comes_from()
        {
            foreach (var item in OptimizeCatalog.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Source), item.Id);
                // 官方文档类要么带微软文档链接，要么写明是哪条组策略
                if (item.SourceKind == OptimizeSourceKind.Official)
                    Assert.True(item.Source.Contains("https://learn.microsoft.com/") || item.Source.Contains("组策略"), item.Id);
                Assert.DoesNotContain("http://", item.Source);
            }
        }

        [Theory]
        [InlineData("privacy-copilot", "10.0.22000", false)]
        [InlineData("privacy-copilot", "10.0.22631", true)]
        [InlineData("privacy-copilot", "10.0.26100", false)]
        [InlineData("taskbar-chat", "10.0.22621", true)]
        [InlineData("taskbar-chat", "10.0.22631", false)]
        [InlineData("explorer-full-path", "6.1.7601", false)]
        [InlineData("explorer-full-path", "6.2.9200", true)]
        public void Items_only_show_where_they_still_work(string id, string version, bool applies)
        {
            Assert.Equal(applies, ById(id).AppliesTo(new Version(version)));
        }

        [Fact]
        public void Catalog_filters_by_windows_version()
        {
            var win7 = OptimizeCatalog.For(new Version(6, 1, 7601)).Select(i => i.Id).ToList();
            var win10 = OptimizeCatalog.For(new Version(10, 0, 19045)).Select(i => i.Id).ToList();
            var win11 = OptimizeCatalog.For(new Version(10, 0, 22631)).Select(i => i.Id).ToList();

            Assert.Contains("explorer-extensions", win7);
            Assert.DoesNotContain("privacy-ad-id", win7);
            Assert.Contains("taskbar-news", win10);
            Assert.DoesNotContain("taskbar-news", win11);
            Assert.Contains("taskbar-widgets", win11);
            Assert.DoesNotContain("taskbar-widgets", win10);
            Assert.Contains("explorer-classic-menu", win11);
            Assert.DoesNotContain("explorer-classic-menu", win10);
        }

        [Fact]
        public void Apply_then_restore_puts_back_the_original_value()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("explorer-extensions");
                var s = item.Settings[0];
                reg.SetValue(s.Hive, s.Path, s.Name, 1, RegistryValueKind.DWord);
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));

                Assert.Equal(OptimizeState.NotOptimized, optimizer.Detect(item));
                optimizer.Apply(item);
                Assert.Equal(OptimizeState.Optimized, optimizer.Detect(item));
                Assert.True(optimizer.HasBackup(item));

                optimizer.Restore(item);
                Assert.True(reg.TryGetValue(s.Hive, s.Path, s.Name, out var value, out var kind));
                Assert.Equal(1, value);
                Assert.Equal(RegistryValueKind.DWord, kind);
                Assert.False(optimizer.HasBackup(item));
            }
        }

        [Fact]
        public void Restore_deletes_values_that_did_not_exist_before()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("edge-startup-boost");
                var s = item.Settings[0];
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));

                optimizer.Apply(item);
                Assert.True(reg.TryGetValue(s.Hive, s.Path, s.Name, out _, out _));
                optimizer.Restore(item);
                Assert.False(reg.TryGetValue(s.Hive, s.Path, s.Name, out _, out _));
            }
        }

        [Fact]
        public void Backup_survives_a_restart_and_keeps_the_first_original()
        {
            using (var temp = new TempDirectory())
            {
                var file = Path.Combine(temp.Path, "Optimize", "backup.json");
                var reg = new MemoryRegistryAccess();
                var item = ById("perf-menu-delay");
                var s = item.Settings[0];
                reg.SetValue(s.Hive, s.Path, s.Name, "250", RegistryValueKind.String);

                var first = new Optimizer(reg, file);
                first.Apply(item);
                first.Apply(item); // 再点一次不能把“优化后的值”当成原值记下
                Assert.True(File.Exists(file));

                var second = new Optimizer(reg, file);
                Assert.True(second.HasBackup(item));
                second.Restore(item);
                Assert.True(reg.TryGetValue(s.Hive, s.Path, s.Name, out var value, out _));
                Assert.Equal("250", value);
            }
        }

        [Fact]
        public void Restore_without_backup_uses_windows_defaults()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("explorer-hidden");
                var s = item.Settings[0];
                reg.SetValue(s.Hive, s.Path, s.Name, 1, RegistryValueKind.DWord);
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));

                Assert.Equal(OptimizeState.Optimized, optimizer.Detect(item));
                optimizer.Restore(item);
                Assert.True(reg.TryGetValue(s.Hive, s.Path, s.Name, out var value, out _));
                Assert.Equal(2, value);
            }
        }

        [Fact]
        public void Detect_reports_partial_when_only_some_values_match()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("privacy-tips");
                var s = item.Settings[0];
                reg.SetValue(s.Hive, s.Path, s.Name, 0, RegistryValueKind.DWord);
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));
                Assert.Equal(OptimizeState.Partial, optimizer.Detect(item));
            }
        }

        [Fact]
        public void Detect_does_not_accept_a_value_of_the_wrong_type()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("explorer-extensions");
                var s = item.Settings[0];
                reg.SetValue(s.Hive, s.Path, s.Name, "0", RegistryValueKind.String);
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));
                Assert.Equal(OptimizeState.NotOptimized, optimizer.Detect(item));
            }
        }

        [Fact]
        public void Key_item_creates_and_removes_the_whole_key()
        {
            using (var temp = new TempDirectory())
            {
                var reg = new MemoryRegistryAccess();
                var item = ById("explorer-classic-menu");
                var s = item.Settings[0];
                var optimizer = new Optimizer(reg, Path.Combine(temp.Path, "backup.json"));

                optimizer.Apply(item);
                Assert.True(reg.KeyExists(s.Hive, s.Path));
                Assert.Equal(OptimizeState.Optimized, optimizer.Detect(item));

                optimizer.Restore(item);
                Assert.False(reg.KeyExists(s.Hive, s.Path));
                Assert.False(reg.KeyExists(s.Hive, s.DeleteKeyPath));
            }
        }

        [Fact]
        public void Each_windows_account_keeps_its_own_backup_of_user_settings()
        {
            using (var temp = new TempDirectory())
            {
                var file = Path.Combine(temp.Path, "backup.json");
                var item = ById("perf-menu-delay");
                var s = item.Settings[0];
                var regA = new MemoryRegistryAccess();
                var regB = new MemoryRegistryAccess();
                regA.SetValue(s.Hive, s.Path, s.Name, "250", RegistryValueKind.String);
                regB.SetValue(s.Hive, s.Path, s.Name, "300", RegistryValueKind.String);

                // 两个账号同时开着 YCBox（快速切换用户），共用程序目录里的一个备份文件
                var a = new Optimizer(regA, file, "S-A");
                var b = new Optimizer(regB, file, "S-B");
                a.Apply(item);
                b.Apply(item);
                Assert.True(a.HasBackup(item));
                Assert.True(b.HasBackup(item));

                b.Restore(item);
                Assert.True(regB.TryGetValue(s.Hive, s.Path, s.Name, out var valueB, out _));
                Assert.Equal("300", valueB);

                a.Restore(item);
                Assert.True(regA.TryGetValue(s.Hive, s.Path, s.Name, out var valueA, out _));
                Assert.Equal("250", valueA);
            }
        }

        [Fact]
        public void Machine_settings_share_one_backup_between_accounts()
        {
            using (var temp = new TempDirectory())
            {
                var file = Path.Combine(temp.Path, "backup.json");
                var item = ById("edge-startup-boost");
                var reg = new MemoryRegistryAccess();
                new Optimizer(reg, file, "S-A").Apply(item);
                var b = new Optimizer(reg, file, "S-B");
                Assert.True(b.HasBackup(item));
                b.Restore(item);
                Assert.False(reg.TryGetValue(item.Settings[0].Hive, item.Settings[0].Path, item.Settings[0].Name, out _, out _));
            }
        }

        [Fact]
        public void Edge_items_are_hidden_when_edge_is_not_installed()
        {
            var os = new Version(10, 0, 19045);
            Assert.Contains(OptimizeCatalog.For(os, true), i => i.Category == OptimizeCatalog.Edge);
            Assert.DoesNotContain(OptimizeCatalog.For(os, false), i => i.Category == OptimizeCatalog.Edge);
            Assert.All(OptimizeCatalog.All.Where(i => i.Category == OptimizeCatalog.Edge), i => Assert.True(i.NeedsEdge));
        }

        [Theory]
        [InlineData("10.0.19045", true, false)]
        [InlineData("10.0.22000", false, false)]
        [InlineData("10.0.22621", true, true)]
        [InlineData("10.0.22631", true, false)]
        [InlineData("10.0.26100", true, false)]
        public void Clock_seconds_only_where_windows_supports_it(string version, bool applies, bool hasNote)
        {
            var item = ById("taskbar-seconds");
            var os = new Version(version);
            Assert.Equal(applies, item.AppliesTo(os));
            Assert.Equal(hasNote, item.NoteFor(os) != null);
        }

        [Fact]
        public void Session_user_mismatch_is_reported_only_for_a_different_account()
        {
            Assert.Null(SessionUser.MismatchWarning(@"PC\Lewis", @"pc\lewis"));
            Assert.Null(SessionUser.MismatchWarning(@"PC\Lewis", null));
            var warning = SessionUser.MismatchWarning(@"PC\Admin", @"PC\小明");
            Assert.Contains("Admin", warning);
            Assert.Contains("小明", warning);
            Assert.DoesNotContain("PC\\", warning);
        }

        [Theory]
        [InlineData(RegistryValueKind.DWord)]
        [InlineData(RegistryValueKind.QWord)]
        [InlineData(RegistryValueKind.Binary)]
        [InlineData(RegistryValueKind.MultiString)]
        [InlineData(RegistryValueKind.ExpandString)]
        public void Saved_values_round_trip(RegistryValueKind kind)
        {
            object value;
            switch (kind)
            {
                case RegistryValueKind.DWord: value = -5; break;
                case RegistryValueKind.QWord: value = 1L << 40; break;
                case RegistryValueKind.Binary: value = new byte[] { 1, 2, 255 }; break;
                case RegistryValueKind.MultiString: value = new[] { "a", "b c" }; break;
                default: value = "%SystemRoot%\\x"; break;
            }
            Assert.Equal(value, Optimizer.Decode(Optimizer.Encode(value, kind), kind));
        }
    }
}
