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
using YCBox.Core.Moving;
using YCBox.Core.Space;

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

            async Task Shot(string name, double w, double h, Action arrange, Func<FrameworkElement> popup = null)
            {
                window.Width = w;
                window.Height = h;
                arrange();
                await Task.Delay(700); // 等布局和印章动画结束
                ((FrameworkElement)window.Content).InvalidateMeasure();
                window.UpdateLayout();
                await Task.Delay(100);
                var menu = popup?.Invoke();
                if (menu != null)
                {
                    await Task.Delay(400); // 等菜单弹出并排好
                    menu.UpdateLayout();
                }
                Save(window, Path.Combine(outDir, name + ".png"), menu);
                if (menu is System.Windows.Controls.ContextMenu open)
                    open.IsOpen = false;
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

            // ---- 空间分析（示例目录树） ----
            var space = vm.Space;
            vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false);
            vm.IsSpaceTab = true;
            await Shot("space-idle", 1000, 680, () => { });
            await Shot("space-scanning", 1000, 680, () => space.ShowPreview(null, null, null, false, true,
                "已找到 312,408 个文件，共 61.4 GB\nC:\\Users\\Lewis\\AppData\\Local\\Google\\Chrome\\User Data"));
            var tree = SampleTree();
            await Shot("space-root", 1000, 680, () => space.ShowPreview(tree, tree.Root, null, false, false, null));
            var appData = Find(tree.Root, "Users", "Lewis", "AppData");
            var local = Find(appData, "Local");
            await Shot("space-drill", 1000, 680, () => space.ShowPreview(null, appData, local, false, false, null));
            await Shot("space-largest", 1000, 680, () => space.ShowPreview(null, tree.Root, null, true, false, null));
            await Shot("space-fast-scanning", 1000, 680, () => space.ShowPreview(null, null, null, false, true,
                "快速模式：正在读取文件总表 62%\n已读到 1,204,551 条记录", fraction: 0.62));
            var jianying = Find(local, "JianyingPro");
            await Shot("space-confirm", 1000, 680, () => space.ShowPreview(null, local, jianying, false, false, null, confirm: true));
            await Shot("space-confirm-min", 860, 540, () => space.ShowPreview(null, local, jianying, false, false, null, confirm: true));
            await Shot("space-blocked", 1000, 680, () => space.ShowPreview(null, tree.Root, Find(tree.Root, "Program Files"), false, false, null));
            await Shot("space-min", 860, 540, () => { space.ShowLargest = false; space.ShowPreview(null, tree.Root, Find(tree.Root, "Windows"), false, false, null); });

            // 按文件类型配色 + 图例
            await Shot("space-types", 1000, 680, () => { space.ColorByType = true; space.ShowPreview(null, tree.Root, null, false, false, null); });
            space.ColorByType = false;
            // 筛选：只看压缩包、镜像和视频
            await Shot("space-filter", 1000, 680, () => { space.FilterText = "*.iso;*.zip;*.mp4"; space.ShowPreview(null, tree.Root, null, false, false, null); });
            await Shot("space-filter-empty", 1000, 680, () => { space.FilterText = ">50gb"; space.ShowPreview(null, tree.Root, null, false, false, null); });
            space.FilterText = "";
            // 文件树逐级展开到深处的文件；带颜色标记
            var users = Find(tree.Root, "Users");
            var downloads = Find(users, "Lewis", "Downloads");
            var iso = Find(downloads, "Windows11_23H2.iso");
            iso.Tag = 1;
            Find(users, "Lewis", "Documents", "WeChat Files").Tag = 3;
            await Shot("space-tree", 1000, 680, () => space.ShowPreview(null, users, iso, false, false, null));
            // 右键菜单（文件，带颜色标记）和受保护文件夹的右键菜单
            await Shot("space-menu", 1000, 680, () => space.ShowPreview(null, downloads, null, false, false, null),
                () => window.OpenNodeMenuForCapture(iso));
            await Shot("space-menu-blocked", 1000, 680, () => space.ShowPreview(null, tree.Root, null, false, false, null),
                () => window.OpenNodeMenuForCapture(Find(tree.Root, "Windows")));
            // “视图”菜单
            await Shot("space-viewmenu", 1000, 680, () => space.ShowPreview(null, tree.Root, null, false, false, null),
                () => window.OpenViewMenuForCapture());
            // 多个视图
            await Shot("space-views", 1000, 680, () =>
            {
                space.ShowPreview(null, tree.Root, null, false, false, null);
                space.NewView();
                space.Enter(appData);
            });
            // 扫描日志
            await Shot("space-log", 1000, 680, () =>
            {
                space.ShowPreview(tree, tree.Root, null, false, false, null);
                space.PreviewLog("无法读取：C:\\System Volume Information（拒绝访问。）");
                space.PreviewLog("目录链接，未展开：C:\\Users\\Lewis\\Application Data");
                space.PreviewLog("目录链接，未展开：C:\\Documents and Settings");
                space.IsLogOpen = true;
            });
            space.IsLogOpen = false;

            // 全屏：按钮变成“退出全屏”
            await Shot("space-fullscreen", 1000, 680, () =>
            {
                space.ShowPreview(null, tree.Root, null, false, false, null);
                space.IsFullscreen = true;
            });
            space.IsFullscreen = false;
            await Task.Delay(300);
            // 右键菜单里的“搬到其他盘…”
            await Shot("space-menu-move", 1000, 680, () => space.ShowPreview(null, local, null, false, false, null),
                () => window.OpenNodeMenuForCapture(jianying));

            // ---- 搬家 ----
            var moving = vm.Moving;
            moving.ShowPreview(SamplePersonal(), SampleMoves());
            await Shot("move-tab", 1000, 680, () => vm.IsMoveTab = true);
            await Shot("move-records", 1000, 680, () => { });
            await Shot("move-records", 1000, 680, () => window.MoveScroll.ScrollToEnd());
            await Shot("move-tab-min", 860, 540, () => window.MoveScroll.ScrollToHome());
            await Shot("move-plan", 1000, 680, () => moving.PreviewConfirm("把“JianyingPro”搬到 D 盘？",
                @"C:\Users\Lewis\AppData\Local\JianyingPro", @"D:\YCBoxMoving\C\Users\Lewis\AppData\Local\JianyingPro",
                "5.60 GB，4,300 个文件", MoveKind.Data, "更稳的做法：在剪映“全局设置”里修改草稿位置和缓存位置。"));
            await Shot("move-plan-personal", 1000, 680, () => moving.PreviewConfirm("把“下载”搬到 D 盘？",
                @"C:\Users\Lewis\Downloads", @"D:\YCBoxMoving\C\Users\Lewis\Downloads", "11.20 GB，312 个文件", MoveKind.Personal, null));
            await Shot("move-plan-blocked", 1000, 680, () => moving.PreviewConfirm("把“Chrome”搬到 D 盘？",
                @"C:\Users\Lewis\AppData\Local\Google\Chrome", @"D:\YCBoxMoving\C\Users\Lewis\AppData\Local\Google\Chrome",
                "4.20 GB", MoveKind.Cache, null, "D 盘空间不够：需要约 4.20 GB，只剩 1.10 GB。"));
            await Shot("move-working", 1000, 680, () => moving.PreviewWorking("正在搬“JianyingPro”", "正在复制 3.20 GB / 5.60 GB", 0.57));
            await Shot("move-result", 1000, 680, () => moving.PreviewResult("搬好了",
                "“JianyingPro”已经搬到 D:\\YCBoxMoving\\C\\Users\\Lewis\\AppData\\Local\\JianyingPro。\n原来的文件改名留在原位置作为备份（5.60 GB）。确认软件用着正常后，到“搬家”页删除备份，C 盘才会腾出空间。", false));
            await Shot("move-error", 1000, 680, () => moving.PreviewResult("没有完成",
                "这些程序正在使用这个文件夹：剪映专业版。请先关闭它们（包括右下角托盘里的图标）再搬。文件没有变化。", true));
            moving.ClosePreviewDialog();
            // 设置
            await Shot("settings", 1000, 680, () => vm.Settings.IsOpen = true);
            vm.Settings.IsOpen = false;

            window.Close();
        }

        // ---- 搬家示例数据 ----

        private static List<PersonalFolderItem> SamplePersonal()
        {
            PersonalFolderItem Item(KnownFolder folder, string path, string size, string status = null)
            {
                return new PersonalFolderItem(folder, path)
                {
                    SizeText = size,
                    StatusText = status,
                    CanMove = status == null,
                    ActionText = "搬到 D 盘",
                };
            }

            return new List<PersonalFolderItem>
            {
                Item(KnownFolders.Desktop, @"C:\Users\Lewis\Desktop", "2.70 GB"),
                Item(KnownFolders.Documents, @"D:\YCBoxMoving\C\Users\Lewis\Documents", "", "已搬到 D:\\YCBoxMoving\\C\\Users\\Lewis\\Documents，在下方“搬家记录”里管理。"),
                Item(KnownFolders.Downloads, @"C:\Users\Lewis\Downloads", "11.20 GB"),
                Item(KnownFolders.Pictures, @"C:\Users\Lewis\Pictures", "5.40 GB"),
                Item(KnownFolders.Videos, @"E:\视频", "", "已经在 E 盘，不占系统盘。"),
                Item(KnownFolders.Music, @"C:\Users\Lewis\Music", "820 MB"),
            };
        }

        private static List<MoveRecordItem> SampleMoves()
        {
            MoveRecord Record(string source, MoveKind kind, long gb, int daysAgo, string known = null) => new MoveRecord
            {
                Source = source,
                Target = @"D:\YCBoxMoving\" + source.Replace(":", ""),
                Root = @"D:\YCBoxMoving",
                Backup = source + MoveEngine.BackupSuffix,
                Kind = kind,
                KnownFolderId = known,
                Bytes = gb * 1024L * 1024 * 1024 / 10,
                MovedAt = new DateTime(2026, 12, 15, 10, 20, 0).AddDays(-daysAgo),
            };

            return new List<MoveRecordItem>
            {
                new MoveRecordItem(Record(@"C:\Users\Lewis\AppData\Local\JianyingPro", MoveKind.Data, 56, 0), MoveHealth.Ok, true),
                new MoveRecordItem(Record(@"C:\Users\Lewis\.gradle", MoveKind.Cache, 38, 12), MoveHealth.LinkReplaced, false),
                new MoveRecordItem(Record(@"C:\Users\Lewis\Documents", MoveKind.Personal, 131, 30, KnownFolders.Documents.Id.ToString()), MoveHealth.Ok, false),
                new MoveRecordItem(Record(@"C:\Users\Lewis\AppData\Roaming\CloudMusic", MoveKind.Cache, 21, 45), MoveHealth.TargetMissing, true),
            };
        }

        // ---- 空间分析示例数据 ----

        private static SpaceNode Dir(string name, params SpaceNode[] children) =>
            new SpaceNode { Name = name, IsDirectory = true, Children = children.ToList() };

        private static SpaceNode FileNode(string name, double gb) =>
            new SpaceNode { Name = name, Size = (long)(gb * GB), FileCount = 1 };

        private static SpaceNode Small(int count, double gb) =>
            new SpaceNode { Name = count + " 个小文件", IsSmallFiles = true, Size = (long)(gb * GB), FileCount = count };

        /// <summary>补上父节点、完整路径、文件夹合计，并按大小排序。</summary>
        private static void Finish(SpaceNode node, SpaceNode parent, string path)
        {
            node.Parent = parent;
            node.FullPath = node.IsSmallFiles ? path : parent == null ? path : (path.EndsWith("\\") ? path : path + "\\") + node.Name;
            if (node.Children == null)
                return;
            foreach (var child in node.Children)
                Finish(child, node, node.FullPath);
            SpaceScanner.Finish(node, node.Children); // 排序并汇总大小、文件数、文件夹数
        }

        private static SpaceNode Find(SpaceNode from, params string[] names)
        {
            var node = from;
            foreach (var name in names)
                node = node.Children.First(c => c.Name == name);
            return node;
        }

        private static SpaceScanResult SampleTree()
        {
            var root = Dir("C:",
                Dir("Windows",
                    Dir("WinSxS", Small(48210, 9.6)),
                    Dir("System32", Dir("DriverStore", Small(9120, 3.1)), Small(21400, 3.4)),
                    Dir("Installer", FileNode("4e1f2a.msi", 0.6), Small(1830, 3.6)),
                    Dir("SoftwareDistribution", Small(640, 2.2)),
                    Dir("SysWOW64", Small(11200, 1.9)),
                    Dir("Temp", Small(980, 0.7)),
                    Small(5200, 1.1)),
                Dir("Users",
                    Dir("Lewis",
                        Dir("AppData",
                            Dir("Local",
                                Dir("Tencent", Small(8800, 6.1)),
                                Dir("Google", Dir("Chrome", Small(15100, 4.2))),
                                Dir("Temp", Small(23000, 3.3)),
                                Dir("Microsoft", Small(9400, 2.6)),
                                Dir("JianyingPro", FileNode("draft_cache.bin", 1.4), Small(800, 0.9)),
                                Small(4300, 0.5)),
                            Dir("Roaming", Dir("Tencent", Small(3200, 2.8)), Dir("Code", Small(2100, 1.1)), Small(1800, 0.8)),
                            Dir("LocalLow", Small(600, 0.4))),
                        Dir("Documents", Dir("WeChat Files", Small(31000, 11.8)), Small(1200, 1.3)),
                        Dir("Downloads", FileNode("Windows11_23H2.iso", 6.2), FileNode("office2021.zip", 3.4), Small(310, 1.6)),
                        Dir("Desktop", FileNode("家庭视频合集.mp4", 2.4), Small(90, 0.3)),
                        Dir("Pictures", Small(5400, 1.9))),
                    Dir("Public", Small(120, 0.2))),
                Dir("Program Files", Dir("Microsoft Office", Small(6100, 3.9)), Dir("NVIDIA Corporation", Small(2100, 2.1)), Small(18000, 6.8)),
                Dir("Program Files (x86)", Dir("Steam", FileNode("pak01.vpk", 3.8), Small(4200, 2.5)), Small(9000, 3.1)),
                Dir("ProgramData", Dir("Package Cache", Small(800, 2.4)), Small(7600, 2.6)),
                FileNode("pagefile.sys", 8.0),
                FileNode("hiberfil.sys", 6.4),
                Dir("$Recycle.Bin", Small(240, 1.2)),
                Small(40, 0.1));
            Finish(root, null, "C:\\");
            root.Name = "C:";
            return new SpaceScanResult { Root = root, Files = 312408, Elapsed = TimeSpan.FromSeconds(41.7) };
        }

        private static void Save(Window window, string path, FrameworkElement popup = null)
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

            // 弹出菜单在单独的窗口里，按它在屏幕上的位置叠上去
            if (popup != null && popup.IsVisible && popup.ActualWidth > 0)
            {
                var offset = popup.PointToScreen(new Point(0, 0)) - root.PointToScreen(new Point(0, 0));
                var layer = new DrawingVisual();
                using (var dc = layer.RenderOpen())
                {
                    dc.PushTransform(new TranslateTransform(offset.X / dpi.DpiScaleX, offset.Y / dpi.DpiScaleY));
                    dc.DrawRectangle(new VisualBrush(popup), null, new Rect(0, 0, popup.ActualWidth, popup.ActualHeight));
                    dc.Pop();
                }
                bmp.Render(layer);
            }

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
