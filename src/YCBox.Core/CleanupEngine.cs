using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentCleaner.Models;
using FluentCleaner.Services;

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
        public bool DefaultSelected { get; internal set; }
        public long Bytes => Result.TotalBytes;
        public int FileCount => Result.FilesToDelete.Count;
        public int RegistryCount => Result.RegistryToDelete.Count;
        public bool IsWindowsCleanup => Entry.VolumeCache != null;
    }

    public sealed class CleanupSummary
    {
        public int Items { get; internal set; }
        public long FreedBytes { get; internal set; }
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>把 FluentCleaner 引擎串起来：加载规则 → 检测已安装软件 → 只读分析 → 清理。</summary>
    public sealed class CleanupEngine
    {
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

        /// <summary>加载规则：Winapp2 规则库；以管理员身份运行时再加上 Windows 磁盘清理项目。</summary>
        public static async Task<List<CleanerEntry>> LoadRulesAsync()
        {
            var parser = new Winapp2Parser();
            var entries = await parser.ParseFileAsync(RuleFiles.ResolveWinapp2()).ConfigureAwait(false);

            var winsys = RuleFiles.ResolveWinsys();
            if (WinSysCleaner.IsElevated && File.Exists(winsys))
                entries.AddRange(await parser.ParseFileAsync(winsys).ConfigureAwait(false));

            return entries;
        }

        public async Task<List<CleanupItem>> ScanAsync(IProgress<string> progress = null, CancellationToken token = default)
        {
            progress?.Report("正在加载规则库…");
            var entries = await LoadRulesAsync().ConfigureAwait(false);

            progress?.Report("正在检测已安装的软件…");
            var detection = new DetectionService();
            var detected = await Task.Run(() => entries.Where(detection.IsInstalled).ToList(), token).ConfigureAwait(false);

            var items = new List<CleanupItem>();
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var index = 0;

            foreach (var entry in detected)
            {
                token.ThrowIfCancellationRequested();
                index++;
                progress?.Report(string.Format("正在扫描（{0}/{1}）：{2}", index, detected.Count, DisplayNames.EntryName(entry)));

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

                RemoveAlreadyClaimed(result, claimed);
                if (result.TotalBytes <= 0 && result.FilesToDelete.Count == 0 && result.RegistryToDelete.Count == 0)
                    continue;

                var category = DisplayNames.Category(entry, out var categoryName);
                var warning = DisplayNames.Warning(entry);
                items.Add(new CleanupItem
                {
                    Entry = entry,
                    Result = result,
                    Name = DisplayNames.EntryName(entry),
                    ShortName = DisplayNames.ShortName(entry),
                    Category = categoryName,
                    CategoryOrder = category.Order,
                    Warning = warning,
                    DefaultSelected = IsDefaultSelected(entry, warning),
                });
            }

            return items
                .OrderBy(i => i.CategoryOrder)
                .ThenBy(i => i.Category, StringComparer.CurrentCulture)
                .ThenByDescending(i => i.Bytes)
                .ToList();
        }

        public async Task<CleanupSummary> CleanAsync(IEnumerable<CleanupItem> items, IProgress<string> progress = null, CancellationToken token = default)
        {
            var summary = new CleanupSummary();
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report("正在清理：" + item.Name);
                try
                {
                    var (count, bytes) = await _cleaner.CleanAsync(item.Result, progress, token).ConfigureAwait(false);
                    summary.Items += count;
                    summary.FreedBytes += bytes;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    summary.Errors.Add(item.Name + "：" + ex.Message);
                }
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
