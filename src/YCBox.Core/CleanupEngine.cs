using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentCleaner.Models;
using FluentCleaner.Services;
using YCBox.Core.Uninstall;

namespace YCBox.Core
{
    /// <summary>扫描结果中的一项（一条规则）。</summary>
    public sealed class CleanupItem
    {
        public CleanerEntry Entry { get; internal set; }
        public ScanResult Result { get; internal set; }
        /// <summary>完整中文名（确认框、进度提示用）。</summary>
        public string Name { get; internal set; }
        /// <summary>列表用的短名称：浏览器分类下省掉浏览器名。</summary>
        public string ShortName { get; internal set; }
        public string Category { get; internal set; }
        public int CategoryOrder { get; internal set; }
        public string Warning { get; internal set; }
        /// <summary>说明（Windows 磁盘清理项目有；Winapp2 规则没有）。</summary>
        public string Description { get; internal set; }
        public bool DefaultSelected { get; internal set; }
        public long Bytes => Result.TotalBytes;
        public int FileCount => Result.FilesToDelete.Count;
        public int RegistryCount => Result.RegistryToDelete.Count;
        public bool IsWindowsCleanup => Entry.VolumeCache != null;

        /// <summary>软件残留（已卸载软件留下的文件夹）；其他项目为 null。整个文件夹移到回收站。</summary>
        public Leftover Leftover { get; internal set; }
        public bool IsLeftover => Leftover != null;

        /// <summary>扫描时各文件夹的实际位置，删除时核对（见 <see cref="JunkFileCleaner"/>）。</summary>
        internal Dictionary<string, string> Locations { get; set; }
    }

    public sealed class CleanupSummary
    {
        public int Items { get; internal set; }
        public long FreedBytes { get; internal set; }
        /// <summary>移到回收站的大小（软件残留），不计入 FreedBytes：清空回收站后才真正腾出来。</summary>
        public long RecycledBytes { get; internal set; }
        public List<string> Errors { get; } = new List<string>();

        /// <summary>用户中途停止了；没处理完的项目不在 Finished 里。</summary>
        public bool Cancelled { get; internal set; }

        /// <summary>处理完的项目（包括出错跳过的）。</summary>
        public HashSet<CleanupItem> Finished { get; } = new HashSet<CleanupItem>();
    }

    /// <summary>把 FluentCleaner 引擎串起来：加载规则 → 检测已安装软件 → 只读分析 → 清理。</summary>
    public sealed class CleanupEngine
    {
        /// <summary>垃圾清理里软件残留的分类名。</summary>
        public const string LeftoverCategory = "软件残留";

        private readonly ICleanerHost _host;
        private readonly CleaningService _cleaner;

        public CleanupEngine(ICleanerHost host = null)
        {
            _host = host ?? new YCBoxCleanerHost();
            _cleaner = new CleaningService(_host);
        }

        /// <summary>只有规则明确要求默认勾选、且没有风险提示的项目才默认勾选。</summary>
        public static bool IsDefaultSelected(CleanerEntry entry, string warning)
        {
            return entry.Default && string.IsNullOrWhiteSpace(warning);
        }

        /// <summary>加载 Winapp2 规则库。</summary>
        public static async Task<List<CleanerEntry>> LoadRulesAsync()
        {
            var parser = new Winapp2Parser();
            var entries = await parser.ParseFileAsync(RuleFiles.ResolveWinapp2()).ConfigureAwait(false);
            ExpandLocalLow(entries);
            return entries;
        }

        /// <summary>
        /// 引擎把 %LocalLowAppData% 展开成“Local\..\LocalLow”，但扫子文件夹时得到的路径没有“..”，
        /// 两种写法对不上：排除项会失效，同一个文件会算两遍。这里先换成没有“..”的完整路径。
        /// </summary>
        internal static void ExpandLocalLow(IEnumerable<CleanerEntry> entries)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local))
                return;
            var full = Path.GetFullPath(Path.Combine(local, "..", "LocalLow"));
            string Expand(string path) => Regex.Replace(path, "%LocalLowAppData%", _ => full, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var entry in entries)
            {
                foreach (var key in entry.FileKeys)
                    key.Path = Expand(key.Path);
                foreach (var key in entry.ExcludeKeys)
                    key.Path = Expand(key.Path);
            }
        }

        /// <summary>
        /// 扫描：Winapp2 规则（FluentCleaner）和 Windows 磁盘清理同时进行，全部只读。
        /// 两边都扫完后去重合并，按分类和大小排序。
        /// </summary>
        public async Task<List<CleanupItem>> ScanAsync(IProgress<string> progress = null, CancellationToken token = default)
        {
            var status = new ScanStatus(progress);
            var rules = Task.Run(() => ScanWinapp2Async(status, token), token);
            var system = Task.Run(() => ScanDiskCleanup(status, token), token);
            var leftovers = Task.Run(() => ScanLeftovers(status, token), token);
            await Task.WhenAll(rules, system, leftovers).ConfigureAwait(false);

            var items = Merge(rules.Result, system.Result);
            items.AddRange(WithoutRuleFiles(leftovers.Result, rules.Result));
            return items
                .OrderBy(i => i.CategoryOrder)
                .ThenBy(i => i.Category, StringComparer.CurrentCulture)
                .ThenByDescending(i => i.Bytes)
                .ToList();
        }

        /// <summary>合并两路结果：与 Winapp2 重复的磁盘清理项目，在 Winapp2 那条有结果时去掉。</summary>
        internal static List<CleanupItem> Merge(List<CleanupItem> rules, List<CleanupItem> system)
        {
            var found = new HashSet<string>(rules.Select(i => i.Entry.Name), StringComparer.OrdinalIgnoreCase);
            var merged = new List<CleanupItem>(rules);
            foreach (var item in system)
            {
                if (WindowsDiskCleanup.OverlapsWinapp2.TryGetValue(item.Entry.VolumeCache, out var twin) && found.Contains(twin))
                    continue;
                merged.Add(item);
            }
            return merged;
        }

        private async Task<List<CleanupItem>> ScanWinapp2Async(ScanStatus status, CancellationToken token)
        {
            status.Rules("正在加载规则库…");
            var entries = await LoadRulesAsync().ConfigureAwait(false);

            status.Rules("正在检测已安装的软件…");
            var detection = new DetectionService();
            var detected = entries.Where(detection.IsInstalled).ToList();

            var items = new List<CleanupItem>();
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var index = 0;
            foreach (var entry in detected)
            {
                token.ThrowIfCancellationRequested();
                index++;
                status.Rules(string.Format("软件规则 {0}/{1}：{2}", index, detected.Count, DisplayNames.EntryName(entry)));

                ScanResult result;
                try
                {
                    result = await _cleaner.AnalyzeAsync(entry, null, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    continue; // 单条规则出错不影响其他规则
                }

                RuntimeCache.Exclude(result);
                RemoveAlreadyClaimed(result, claimed);
                var item = ToItem(entry, result);
                if (item != null)
                {
                    item.Locations = JunkFileCleaner.Locate(result.FilesToDelete);
                    items.Add(item);
                }
            }
            status.Rules("软件规则扫描完成");
            return items;
        }

        private List<CleanupItem> ScanDiskCleanup(ScanStatus status, CancellationToken token)
        {
            var items = new List<CleanupItem>();
            var entries = WindowsDiskCleanup.LoadEntries();
            var index = 0;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                index++;
                status.System(string.Format("Windows 磁盘清理 {0}/{1}：{2}", index, entries.Count, entry.Name));
                try
                {
                    var item = ToItem(entry, WinSysCleaner.Analyze(entry, token));
                    if (item != null)
                        items.Add(item);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // 个别处理程序出错就跳过
                }
            }
            status.System("Windows 磁盘清理扫描完成");
            return items;
        }

        private List<CleanupItem> ScanLeftovers(ScanStatus status, CancellationToken token)
        {
            status.Leftovers("正在找已卸载软件的残留…");
            List<Leftover> found;
            try
            {
                found = OrphanFinder.Find(token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                found = new List<Leftover>();
            }
            status.Leftovers(found.Count == 0 ? "没有找到软件残留" : "找到 " + found.Count + " 个软件残留");
            return found.Select(ToItem).ToList();
        }

        /// <summary>
        /// 软件规则扫到了里面的文件，说明规则库认得这个软件（多半还装着），这种文件夹不当残留；
        /// 也避免同一批文件算两遍。
        /// </summary>
        internal static IEnumerable<CleanupItem> WithoutRuleFiles(IEnumerable<CleanupItem> leftovers, List<CleanupItem> rules)
        {
            var files = rules.SelectMany(r => r.Result.FilesToDelete).ToList();
            return leftovers.Where(l => !files.Any(f => Uninstall.AppScanner.IsUnder(f, l.Leftover.Path)));
        }

        /// <summary>查找位置本身的名字：直接在这些文件夹下的残留，列表里只显示自己的名字。</summary>
        private static readonly HashSet<string> TopLevel = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Roaming", "Local", "LocalLow", "ProgramData", "Program Files", "Program Files (x86)",
        };

        internal static CleanupItem ToItem(Leftover leftover)
        {
            var name = Path.GetFileName(leftover.Path);
            var parent = Path.GetFileName(Path.GetDirectoryName(leftover.Path) ?? "");
            var entry = new CleanerEntry { Name = name, Default = false };
            return new CleanupItem
            {
                Entry = entry,
                Result = new ScanResult { Entry = entry, TotalBytes = leftover.SizeBytes },
                Name = "软件残留 · " + name,
                ShortName = TopLevel.Contains(parent) ? name : parent + "\\" + name,
                Category = LeftoverCategory,
                CategoryOrder = 1500,
                Warning = "请确认这个软件确实不用了，删除时移到回收站。",
                Description = leftover.Reason + " " + leftover.Path,
                DefaultSelected = false,
                Leftover = leftover,
            };
        }

        private static CleanupItem ToItem(CleanerEntry entry, ScanResult result)
        {
            if (result.TotalBytes <= 0 && result.FilesToDelete.Count == 0 && result.RegistryToDelete.Count == 0)
                return null;
            var category = DisplayNames.Category(entry, out var categoryName);
            var warning = DisplayNames.Warning(entry);
            return new CleanupItem
            {
                Entry = entry,
                Result = result,
                Name = DisplayNames.EntryName(entry),
                ShortName = DisplayNames.ShortName(entry),
                Category = categoryName,
                CategoryOrder = category.Order,
                Warning = warning,
                Description = WindowsDiskCleanup.Description(entry),
                DefaultSelected = IsDefaultSelected(entry, warning),
            };
        }

        /// <summary>两路扫描同时汇报进度，合成一行显示。</summary>
        private sealed class ScanStatus
        {
            private readonly IProgress<string> _progress;
            private readonly object _gate = new object();
            private string _rules = "软件规则：等待中";
            private string _system = "Windows 磁盘清理：等待中";
            private string _leftovers = "软件残留：等待中";

            public ScanStatus(IProgress<string> progress) => _progress = progress;

            public void Rules(string text) => Update(ref _rules, text);
            public void System(string text) => Update(ref _system, text);
            public void Leftovers(string text) => Update(ref _leftovers, "软件残留：" + text);

            private void Update(ref string field, string text)
            {
                string line;
                lock (_gate)
                {
                    field = text;
                    line = _rules + "\n" + _system + "\n" + _leftovers;
                }
                _progress?.Report(line);
            }
        }

        /// <summary>清理。中途停止时不抛异常，返回已经清理的部分（Cancelled 为 true）。</summary>
        public async Task<CleanupSummary> CleanAsync(IEnumerable<CleanupItem> items, IProgress<string> progress = null, CancellationToken token = default)
        {
            var summary = new CleanupSummary();
            var perFile = new ThrottledProgress(progress);
            foreach (var item in items)
            {
                if (token.IsCancellationRequested)
                {
                    summary.Cancelled = true;
                    break;
                }
                progress?.Report("正在清理：" + item.Name);
                try
                {
                    if (item.IsLeftover)
                    {
                        var r = await LeftoverCleaner.DeleteAsync(new[] { item.Leftover }, item.Name).ConfigureAwait(false);
                        summary.Items += r.Removed;
                        summary.RecycledBytes += r.RecycledBytes;
                        summary.Errors.AddRange(r.Errors);
                        summary.Finished.Add(item);
                        continue;
                    }
                    var rest = item.Result;
                    if (!item.IsWindowsCleanup)
                    {
                        await Task.Run(() => JunkFileCleaner.Clean(item.Result, item.Locations, _host.GlobalExclusions, (file, size) =>
                        {
                            summary.Items++;
                            summary.FreedBytes += size;
                            perFile.Report(_host.DeletedFile(file));
                        }, token)).ConfigureAwait(false);
                        // 文件已经删完，注册表仍交给引擎（它负责注册表的排除规则）
                        rest = new ScanResult
                        {
                            Entry = new CleanerEntry { Name = item.Entry.Name, ExcludeKeys = item.Entry.ExcludeKeys },
                            RegistryToDelete = item.Result.RegistryToDelete,
                        };
                    }
                    if (item.IsWindowsCleanup || rest.RegistryToDelete.Count > 0)
                    {
                        var (count, bytes) = await _cleaner.CleanAsync(rest, perFile, token).ConfigureAwait(false);
                        summary.Items += count;
                        summary.FreedBytes += bytes;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    summary.Cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    summary.Errors.Add(item.Name + "：" + ex.Message);
                }
                summary.Finished.Add(item);
            }

            return summary;
        }

        /// <summary>多条规则可能命中同一个文件，只算在第一条里，避免重复统计大小。</summary>
        internal static void RemoveAlreadyClaimed(ScanResult result, HashSet<string> claimed)
        {
            if (result.Entry?.VolumeCache != null)
                return; // Windows 磁盘清理项目的大小由系统统计，没有文件列表

            var kept = new List<string>(result.FilesToDelete.Count);
            long total = 0;
            foreach (var file in result.FilesToDelete)
            {
                if (!claimed.Add(file))
                    continue;
                kept.Add(file);
                if (result.FileSizes.TryGetValue(file, out var size))
                    total += size;
            }

            result.FilesToDelete = kept;
            result.TotalBytes = total;
        }
    }
}
