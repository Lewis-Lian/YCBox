using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentCleaner.Models;
using YCBox.App.ViewModels;
using YCBox.Core;

namespace YCBox.App.Capture
{
    /// <summary>
    /// 截图模式：用【示例数据】摆出每个界面状态并保存为 PNG，供 CI 检查界面。
    /// 不扫描、不删除任何文件。数据是虚构的，仅用于看布局。
    /// </summary>
    internal static class CaptureMode
    {
        private const long GB = 1024L * 1024 * 1024;
        private const long MB = 1024L * 1024;

        public static async void Run(string outDir)
        {
            var exit = 0;
            try
            {
                Directory.CreateDirectory(outDir);
                await CaptureAll(outDir);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                exit = 1;
            }
            Application.Current.Shutdown(exit);
        }

        private static async Task CaptureAll(string outDir)
        {
            var window = new MainWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                ShowActivated = false,
            };
            var vm = (MainViewModel)window.DataContext;
            window.Show();

            var total = 119 * GB;
            var free = (long)(6.8 * GB);
            var all = SampleItems();
            var rest = all.Where(i => !i.DefaultSelected).ToList();

            async Task Shot(string name, double w, double h, Action arrange)
            {
                window.Width = w;
                window.Height = h;
                arrange();
                await Task.Delay(700); // 等布局和印章动画结束
                ((FrameworkElement)window.Content).InvalidateMeasure();
                window.UpdateLayout();
                await Task.Delay(100);
                Save(window, Path.Combine(outDir, name + ".png"));
            }

            const string found = "发现 18 项，共 7.9 GB。安全的项目已勾选，其余在高级视图里逐项确认。";
            await Shot("idle", 1000, 680, () => vm.ShowPreview(false, Phase.Idle, new CleanupItem[0], total, free, free, 0,
                "扫描只读取信息，不会删除任何东西。", null, false));
            await Shot("scanning", 1000, 680, () => vm.ShowPreview(false, Phase.Scanning, new CleanupItem[0], total, free, free, 0,
                "正在扫描：软件规则和 Windows 磁盘清理同时进行。", null, false));
            await Shot("simple", 1000, 680, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("simple-min", 860, 540, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("advanced", 1000, 680, () => vm.ShowPreview(true, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("advanced-min", 860, 540, () => vm.ShowPreview(true, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("update-failed", 1000, 680, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0,
                "规则库没有更新，继续使用当前版本。", "规则库没有更新，继续使用当前版本（无法连接到远程服务器）。请检查网络后再试。", false));
            await Shot("empty", 1000, 680, () => vm.ShowPreview(false, Phase.Empty, new CleanupItem[0], total, free, free, 0,
                "没有发现可以清理的项目。", null, false));
            await Shot("done-simple", 1000, 680, () => vm.ShowPreview(false, Phase.Done, rest, total, free + (long)(5.1 * GB), free, (long)(5.1 * GB),
                "已释放 5.1 GB。正在使用的文件已自动跳过，关闭相关软件后可以再扫一次。", null, false));
            await Shot("done-advanced", 1000, 680, () => vm.ShowPreview(true, Phase.Done, rest, total, free + (long)(5.1 * GB), free, (long)(5.1 * GB),
                "已释放 5.1 GB。正在使用的文件已自动跳过，关闭相关软件后可以再扫一次。", null, false));

            window.Close();
        }

        private static void Save(Window window, string path)
        {
            var root = (FrameworkElement)window.Content;
            var dpi = VisualTreeHelper.GetDpi(root);
            var bmp = new RenderTargetBitmap(
                (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);

            // 窗口背景不属于 Content，先铺一层，再直接渲染当前布局
            var background = new DrawingVisual();
            using (var dc = background.RenderOpen())
                dc.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(background);
            bmp.Render(root);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var stream = File.Create(path))
                encoder.Save(stream);
        }

        private static List<CleanupItem> SampleItems()
        {
            CleanupItem Item(string name, int? langSecRef, string section, long bytes, int files, bool isDefault = true, string warning = null)
            {
                var entry = new CleanerEntry { Name = name, LangSecRef = langSecRef, Section = section, Default = isDefault, Warning = warning };
                var result = new ScanResult { Entry = entry, TotalBytes = bytes };
                for (var i = 0; i < files; i++)
                    result.FilesToDelete.Add("sample-" + i);
                var category = DisplayNames.Category(entry, out var categoryName);
                var zhWarning = DisplayNames.Warning(entry);
                return new CleanupItem
                {
                    Description = WindowsDiskCleanup.Description(entry),
                    Entry = entry,
                    Result = result,
                    Name = DisplayNames.EntryName(entry),
                    ShortName = DisplayNames.ShortName(entry),
                    Category = categoryName,
                    CategoryOrder = category.Order,
                    Warning = zhWarning,
                    DefaultSelected = CleanupEngine.IsDefaultSelected(entry, zhWarning),
                };
            }

            const string cookies = "Signs you out of most websites and clears data that extensions keep. Close the browser first.";
            var list = new List<CleanupItem>
            {
                Item("Windows Temporary Files", 3025, null, (long)(1.84 * GB), 2318),
                Item("Windows Recycle Bin", 3025, null, 612 * MB, 146),
                Item("Windows Update", 3025, null, 438 * MB, 38),
                Item("Windows Error Reporting", 3025, null, 96 * MB, 51),
                Item("Windows Event Logs", 3025, null, 22 * MB, 12, false),
                Item("Google Chrome Caches", 3029, null, (long)(1.12 * GB), 9402),
                Item("Google Chrome Web Browsing Cookies", 3029, null, 18 * MB, 4, false, cookies),
                Item("Google Chrome Web Browsing History", 3029, null, 42 * MB, 3, false),
                Item("Microsoft Edge Caches", 3006, null, 486 * MB, 3077),
                Item("Microsoft Edge Saved Usernames & Passwords", 3006, null, 1 * MB, 2, false),
                Item("Tencent WeChat", 3022, null, 64 * MB, 211),
                Item("Kingsoft Office", 3021, null, 120 * MB, 430),
                Item("Steam Shader Cache Files With A Very Long Name That Should Trim Before The Tag", 3023, null, 310 * MB, 822, true,
                    "This will also delete all app-specific settings."),
                Item("Microsoft DirectX Shader Cache", 3025, null, 205 * MB, 640),
            };
            // Windows 磁盘清理（示例）
            CleanupItem Disk(string key, long bytes)
            {
                var entry = WindowsDiskCleanup.CreateEntry(key, null, null);
                var result = new ScanResult { Entry = entry, TotalBytes = bytes };
                result.FilesToDelete.Add(key);
                var category = DisplayNames.Category(entry, out var categoryName);
                var zhWarning = DisplayNames.Warning(entry);
                return new CleanupItem
                {
                    Entry = entry,
                    Result = result,
                    Name = DisplayNames.EntryName(entry),
                    ShortName = DisplayNames.ShortName(entry),
                    Category = categoryName,
                    CategoryOrder = category.Order,
                    Warning = zhWarning,
                    Description = WindowsDiskCleanup.Description(entry),
                    DefaultSelected = CleanupEngine.IsDefaultSelected(entry, zhWarning),
                };
            }
            list.Add(Disk("Delivery Optimization Files", (long)(1.36 * GB)));
            list.Add(Disk("Thumbnail Cache", 182 * MB));
            list.Add(Disk("System error memory dump files", 820 * MB));
            list.Add(Disk("Update Cleanup", (long)(2.31 * GB)));
            return list;
        }
    }
}
