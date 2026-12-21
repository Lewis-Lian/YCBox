using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentCleaner.Models;
using YCBox.App.Apps;
using YCBox.App.ViewModels;
using YCBox.Core;
using YCBox.Core.CertBlock;
using YCBox.Core.Optimize;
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

        /// <summary>正在截图（不要在后台加载真实数据覆盖示例）。</summary>
        public static bool IsActive { get; private set; }

        public static async void Run(string outDir)
        {
            IsActive = true;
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
            YCBox.App.Infrastructure.Dialog.HostReady = true; // 截图时绝不弹系统对话框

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
            await Shot("idle", 1100, 720, () => vm.ShowPreview(false, Phase.Idle, new CleanupItem[0], total, free, free, 0,
                "扫描只读取信息，不会删除任何东西。", null, false));
            await Shot("scanning", 1100, 720, () => vm.ShowPreview(false, Phase.Scanning, new CleanupItem[0], total, free, free, 0,
                "正在扫描：软件规则和 Windows 磁盘清理同时进行。", null, false));
            await Shot("simple", 1100, 720, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("simple-min", 860, 540, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("advanced", 1100, 720, () => vm.ShowPreview(true, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("advanced-min", 860, 540, () => vm.ShowPreview(true, Phase.Results, all, total, free, free, 0, found, null, false));
            await Shot("update-failed", 1100, 720, () => vm.ShowPreview(false, Phase.Results, all, total, free, free, 0,
                "规则库没有更新，继续使用当前版本。", "规则库没有更新，继续使用当前版本（无法连接到远程服务器）。请检查网络后再试。", false));
            await Shot("empty", 1100, 720, () => vm.ShowPreview(false, Phase.Empty, new CleanupItem[0], total, free, free, 0,
                "没有发现可以清理的项目。", null, false));
            await Shot("done-simple", 1100, 720, () => vm.ShowPreview(false, Phase.Done, rest, total, free + (long)(5.1 * GB), free, (long)(5.1 * GB),
                "已释放 5.1 GB。正在使用的文件已自动跳过，关闭相关软件后可以再扫一次。", null, false));
            await Shot("done-advanced", 1100, 720, () => vm.ShowPreview(true, Phase.Done, rest, total, free + (long)(5.1 * GB), free, (long)(5.1 * GB),
                "已释放 5.1 GB。正在使用的文件已自动跳过，关闭相关软件后可以再扫一次。", null, false));

            // ---- 首页 + 快速优化对话框 ----
            var quick = vm.QuickStart;
            vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false);
            await Shot("home", 1100, 720, () =>
            {
                vm.Home.ShowPreview(SampleSpecs(), (long)(23.6 * GB));
                vm.IsHomeTab = true;
                quick.ShowPreview(QuickStartViewModel.WelcomeStep);
            });
            await Shot("home-min", 860, 540, () => { });
            await Shot("quickstart-junk", 1100, 720, () => quick.ShowPreview(QuickStartViewModel.JunkStep));
            await Shot("quickstart-junk-min", 860, 540, () => { });
            await Shot("quickstart-junk-done", 1100, 720, () =>
            {
                vm.ShowPreview(false, Phase.Done, rest, total, free + (long)(5.1 * GB), free, (long)(5.1 * GB), "已释放 5.1 GB。", null, false);
                quick.ShowPreview(QuickStartViewModel.JunkStep, junkResult: "释放了 5.10 GB 空间");
            });
            var quickFindings = QuickStartFindings();
            foreach (var f in quickFindings.Where(RogueViewModel.IsQuickStartSafe))
                f.Selected = true;
            await Shot("quickstart-rogue", 1100, 720, () =>
            {
                vm.Rogue.ShowPreview(RoguePhase.Results, quickFindings, "扫描完成，用时 6.4 秒，发现 6 项。");
                quick.ShowPreview(QuickStartViewModel.RogueStep, rogueScanned: true, junkResult: "释放了 5.10 GB 空间");
            });
            await Shot("quickstart-rogue-min", 860, 540, () => { });
            await Shot("quickstart-finish", 1100, 720, () => quick.ShowPreview(QuickStartViewModel.FinishStep, rogueScanned: true,
                junkResult: "释放了 5.10 GB 空间", rogueResult: "已处理 3 项。已自动重新扫描，可在恢复中心还原。",
                certResult: "拦截了 12 个厂商", optResult: "优化了 9 项设置"));
            await Shot("quickstart-finish-min", 860, 540, () => { });
            // 关掉对话框后首页显示上次的结果
            await Shot("home-done", 1100, 720, () => quick.ShowPreview(QuickStartViewModel.FinishStep, rogueScanned: true,
                junkResult: "释放了 5.10 GB 空间", rogueResult: "已处理 3 项", certResult: "拦截了 12 个厂商", optResult: "优化了 9 项设置", open: false));
            // 做到一半关掉：按钮变成“继续快速优化”
            await Shot("home-paused", 1100, 720, () => quick.ShowPreview(QuickStartViewModel.RogueStep, open: false, junkResult: "释放了 5.10 GB 空间"));
            quick.ShowPreview(QuickStartViewModel.WelcomeStep);
            vm.Rogue.ShowPreview(RoguePhase.Idle, null, "扫描只读取注册表、服务和计划任务，不会改动任何东西。");

            // ---- 系统优化（假注册表，不碰本机设置；按 Win11 显示） ----
            var optimize = vm.Optimize;
            await Shot("optimize-load-failed", 1100, 720, () => { optimize.ShowLoadFailedPreview("对注册表项的访问被拒绝。"); vm.IsOptimizeTab = true; });
            var backupFile = Path.Combine(Path.GetTempPath(), "YCBox-capture-optimize-" + Guid.NewGuid().ToString("N") + ".json");
            await optimize.ShowPreviewAsync(SampleRegistry(backupFile), new Version(10, 0, 22631), backupFile, SampleUser);
            await Shot("optimize", 1100, 720, () => { });
            await Shot("optimize-min", 860, 540, () => { });
            await Shot("optimize-checked", 1100, 720, () => optimize.ShowCheckedPreview(OptimizeCatalog.All.Where(i => i.Recommended).Select(i => i.Id).ToArray()));
            await Shot("optimize-checked-min", 860, 540, () => { });
            await Shot("optimize-taskbar", 1100, 720, () =>
            {
                optimize.ShowCheckedPreview();
                optimize.ShowCategoryPreview(OptimizeCatalog.Taskbar);
                optimize.ShowEffectPreview(true, false);
            });
            await Shot("optimize-edge", 1100, 720, () => { optimize.ShowEffectPreview(false, false); optimize.ShowCategoryPreview(OptimizeCatalog.Edge); });
            await Shot("optimize-system", 1100, 720, () => optimize.ShowCategoryPreview(OptimizeCatalog.SystemUpdate));
            await Shot("optimize-remaining", 1100, 720, () => { optimize.ShowCategoryPreview(null); optimize.FilterIndex = 1; });
            await Shot("optimize-search-empty", 1100, 720, () => { optimize.FilterIndex = 0; optimize.SearchText = "找不到的东西"; });
            optimize.SearchText = null;
            await Shot("optimize-advanced", 1100, 720, () => { optimize.ShowCategoryPreview(null); optimize.LevelIndex = 1; });
            await Shot("optimize-advanced-min", 860, 540, () => { });
            await Shot("optimize-advanced-maintenance", 1100, 720, () => optimize.ShowCategoryPreview(OptimizeCatalog.Maintenance));
            await Shot("optimize-input", 1100, 720, () => optimize.ShowCategoryPreview(OptimizeCatalog.Input));
            await Shot("optimize-explorer", 1100, 720, () => { optimize.NoticeText = null; optimize.ShowCategoryPreview(OptimizeCatalog.Explorer); });
            await Shot("optimize-user-warning", 1100, 720, () =>
            {
                optimize.ShowCategoryPreview(OptimizeCatalog.Privacy);
                optimize.ShowUserWarningPreview(@"DESKTOP-PC\Admin", @"DESKTOP-PC\小明");
            });
            await Shot("optimize-user-warning-min", 860, 540, () => { });
            await Shot("optimize-all-done", 1100, 720, () =>
            {
                optimize.ShowUserWarningPreview(null, null);
                optimize.InfoText = "推荐的项都已经优化好了。";
            });
            optimize.InfoText = null;

            // 软件自己的对话框（代替系统 MessageBox）
            await Shot("dialog-confirm", 1100, 720, () => _ = YCBox.App.Infrastructure.Dialog.ConfirmAsync("优化 9 项设置",
                "改之前会记下原来的设置，以后可以随时到“系统优化”页还原。", "优化", kind: YCBox.App.Infrastructure.DialogKind.Warning,
                detail: "请留意：\n· 隐藏文件扩展名：显示后改文件名时要注意别改掉扩展名\n· 关闭粘滞键快捷键：连按 5 次 Shift 不会再弹出提示"));
            await Shot("dialog-confirm-min", 860, 540, () => { });
            YCBox.App.Infrastructure.Dialog.Current.CancelCommand.Execute(null);
            await Shot("dialog-danger", 1100, 720, () => _ = YCBox.App.Infrastructure.Dialog.ConfirmAsync("删除失效的启动项",
                "“示例更新助手”要运行的程序已经不存在了，这条记录留着没有用。删除后不能恢复。", "删除", kind: YCBox.App.Infrastructure.DialogKind.Warning,
                danger: true, detail: @"C:\Program Files (x86)\Example\UpdateHelper.exe"));
            YCBox.App.Infrastructure.Dialog.Current.CancelCommand.Execute(null);

            // 快速优化第 2 步：系统设置（用上面的假注册表）
            await Shot("quickstart-optimize", 1100, 720, () =>
            {
                vm.IsHomeTab = true;
                quick.ShowPreview(QuickStartViewModel.OptimizeStep, optLoaded: true, junkResult: "释放了 5.10 GB 空间");
            });
            await Shot("quickstart-optimize-min", 860, 540, () => { });
            await Shot("quickstart-optimize-done", 1100, 720, () =>
                quick.ShowPreview(QuickStartViewModel.OptimizeStep, junkResult: "释放了 5.10 GB 空间", optResult: "优化了 9 项设置"));
            quick.ShowPreview(QuickStartViewModel.WelcomeStep);

            // 系统优化向导（同一份假注册表；最后真的“优化”一次，看完成页）
            var wizard = optimize.Wizard;
            var answers = new[] { OptimizeProfile.Gamer, OptimizeProfile.PowerUser };
            await Shot("optimize-wizard", 1100, 720, () => { vm.IsOptimizeTab = true; optimize.LevelIndex = 0; wizard.OpenCommand.Execute(null); wizard.ShowPreview(0, answers); });
            await Shot("optimize-wizard-min", 860, 540, () => { });
            await Shot("optimize-wizard-ads", 1100, 720, () => wizard.ShowPreview(1, answers));
            await Shot("optimize-wizard-privacy", 1100, 720, () => wizard.ShowPreview(2, answers));
            await Shot("optimize-wizard-habits", 1100, 720, () => wizard.ShowPreview(3, answers));
            await Shot("optimize-wizard-speed", 1100, 720, () => wizard.ShowPreview(4, answers));
            await Shot("optimize-wizard-system", 1100, 720, () => wizard.ShowPreview(5, answers));
            await Shot("optimize-wizard-system-min", 860, 540, () => { });
            await Shot("optimize-wizard-confirm", 1100, 720, () => wizard.ShowPreview(6, answers));
            await wizard.ApplyForPreviewAsync();
            await Shot("optimize-wizard-done", 1100, 720, () => { });
            wizard.CloseCommand.Execute(null);
            try
            {
                File.Delete(backupFile);
            }
            catch (IOException)
            {
            }

            // ---- 空间分析（示例目录树） ----
            var space = vm.Space;
            vm.ShowPreview(false, Phase.Results, all, total, free, free, 0, found, null, false);
            vm.IsSpaceTab = true;
            await Shot("space-idle", 1100, 720, () => { });
            await Shot("space-scanning", 1100, 720, () => space.ShowPreview(null, null, null, false, true,
                "已找到 312,408 个文件，共 61.4 GB\nC:\\Users\\Lewis\\AppData\\Local\\Google\\Chrome\\User Data"));
            var tree = SampleTree();
            await Shot("space-root", 1100, 720, () => space.ShowPreview(tree, tree.Root, null, false, false, null));
            var appData = Find(tree.Root, "Users", "Lewis", "AppData");
            var local = Find(appData, "Local");
            await Shot("space-drill", 1100, 720, () => space.ShowPreview(null, appData, local, false, false, null));
            await Shot("space-largest", 1100, 720, () => space.ShowPreview(null, tree.Root, null, true, false, null));
            await Shot("space-fast-scanning", 1100, 720, () => space.ShowPreview(null, null, null, false, true,
                "快速模式：正在读取文件总表 62%\n已读到 1,204,551 条记录", fraction: 0.62));
            var jianying = Find(local, "JianyingPro");
            await Shot("space-confirm", 1100, 720, () => space.ShowPreview(null, local, jianying, false, false, null, confirm: true));
            await Shot("space-confirm-min", 860, 540, () => space.ShowPreview(null, local, jianying, false, false, null, confirm: true));
            await Shot("space-blocked", 1100, 720, () => space.ShowPreview(null, tree.Root, Find(tree.Root, "Program Files"), false, false, null));
            await Shot("space-min", 860, 540, () => { space.ShowLargest = false; space.ShowPreview(null, tree.Root, Find(tree.Root, "Windows"), false, false, null); });

            // 按文件类型配色 + 图例
            await Shot("space-types", 1100, 720, () => { space.ColorByType = true; space.ShowPreview(null, tree.Root, null, false, false, null); });
            space.ColorByType = false;
            // 筛选：只看压缩包、镜像和视频
            await Shot("space-filter", 1100, 720, () => { space.FilterText = "*.iso;*.zip;*.mp4"; space.ShowPreview(null, tree.Root, null, false, false, null); });
            await Shot("space-filter-empty", 1100, 720, () => { space.FilterText = ">50gb"; space.ShowPreview(null, tree.Root, null, false, false, null); });
            space.FilterText = "";
            // 文件树逐级展开到深处的文件；带颜色标记
            var users = Find(tree.Root, "Users");
            var downloads = Find(users, "Lewis", "Downloads");
            var iso = Find(downloads, "Windows11_23H2.iso");
            iso.Tag = 1;
            Find(users, "Lewis", "Documents", "WeChat Files").Tag = 3;
            await Shot("space-tree", 1100, 720, () => space.ShowPreview(null, users, iso, false, false, null));
            // 右键菜单（文件，带颜色标记）和受保护文件夹的右键菜单
            await Shot("space-menu", 1100, 720, () => space.ShowPreview(null, downloads, null, false, false, null),
                () => window.OpenNodeMenuForCapture(iso));
            await Shot("space-menu-blocked", 1100, 720, () => space.ShowPreview(null, tree.Root, null, false, false, null),
                () => window.OpenNodeMenuForCapture(Find(tree.Root, "Windows")));
            // “视图”菜单
            await Shot("space-viewmenu", 1100, 720, () => space.ShowPreview(null, tree.Root, null, false, false, null),
                () => window.OpenViewMenuForCapture());
            // 多个视图
            await Shot("space-views", 1100, 720, () =>
            {
                space.ShowPreview(null, tree.Root, null, false, false, null);
                space.NewView();
                space.Enter(appData);
            });
            // 扫描日志
            await Shot("space-log", 1100, 720, () =>
            {
                space.ShowPreview(tree, tree.Root, null, false, false, null);
                space.PreviewLog("无法读取：C:\\System Volume Information（拒绝访问。）");
                space.PreviewLog("目录链接，未展开：C:\\Users\\Lewis\\Application Data");
                space.PreviewLog("目录链接，未展开：C:\\Documents and Settings");
                space.IsLogOpen = true;
            });
            space.IsLogOpen = false;

            // 全屏：按钮变成“退出全屏”
            await Shot("space-fullscreen", 1100, 720, () =>
            {
                space.ShowPreview(null, tree.Root, null, false, false, null);
                space.IsFullscreen = true;
            });
            space.IsFullscreen = false;
            await Task.Delay(300);

            // ---- 启动项 ----
            var startup = vm.Startup;
            var samples = SampleStartup();
            // 先摆好数据再切页签，避免切过去时真的去读本机启动项
            startup.ShowPreview(samples, null, null, loading: true);
            await Shot("startup-loading", 1100, 720, () => vm.IsStartupTab = true);
            await Shot("startup", 1100, 720, () => startup.ShowPreview(samples, "38", null, loading: false));
            await Shot("startup-min", 860, 540, () => { });
            await Shot("startup-services", 1100, 720, () => startup.SelectedGroup = startup.Groups.Last());
            await Shot("startup-error", 1100, 720, () =>
            {
                startup.SelectedGroup = startup.Groups[1];
                startup.ShowPreview(samples, null, "“火绒安全”受到保护，不能修改（通常是安全软件的服务，请在它自己的设置里调整）。", loading: false);
            });
            await Shot("startup-menu", 1100, 720, () => startup.SelectedGroup = startup.Groups[0],
                () => window.OpenStartupMenuForCapture(1));

            // ---- 软件卸载 ----
            var uninstall = vm.Uninstall;
            var apps = SampleApps();
            // 先摆好数据再切页签，避免切过去时真的去读本机软件列表
            var storeApps = SampleStoreApps();
            uninstall.ShowListPreview(apps, storeApps);
            // 软件拦截名单：用随程序发布的真实名单（只读文件，不碰系统证书存储），拦截状态是示例
            var vendors = CertCatalog.LoadFiles(CertCatalog.DefaultDir);
            foreach (var v in vendors.Where(v => v.Id == "360" || v.Id == "2345"))
                foreach (var c in v.Certificates)
                    c.IsBlocked = true;
            foreach (var c in vendors.Where(v => v.Id == "Baidu").SelectMany(v => v.Certificates).Take(3))
                c.IsBlocked = true;
            var matches = SampleMatches(apps, vendors);
            uninstall.ShowVendorPreview(matches);
            await Shot("uninstall", 1100, 720, () => vm.IsUninstallTab = true);
            await Shot("uninstall-min", 860, 540, () => { });
            await Shot("uninstall-search", 1100, 720, () => { uninstall.SortIndex = 1; uninstall.SearchText = "tencent"; });
            await Shot("uninstall-search-empty", 1100, 720, () => uninstall.SearchText = "没有这个软件");
            uninstall.SearchText = null;
            uninstall.SortIndex = 0;
            await Shot("uninstall-recent", 1100, 720, () => uninstall.ShowCategoryPreview(YCBox.Core.Uninstall.AppCategory.Recent));
            await Shot("uninstall-vendor", 1100, 720, () => uninstall.ShowCategoryPreview(YCBox.Core.Uninstall.AppCategory.Vendor));
            await Shot("uninstall-runtime", 1100, 720, () => uninstall.ShowCategoryPreview(YCBox.Core.Uninstall.AppCategory.DriverOrRuntime));
            await Shot("uninstall-store", 1100, 720, () => uninstall.ShowCategoryPreview(YCBox.Core.Uninstall.AppCategory.Store));
            await Shot("uninstall-store-checked", 1100, 720, () => uninstall.ShowCheckedPreview("天气", "资讯", "纸牌游戏", "微软商店"));
            await Shot("uninstall-checked", 1100, 720, () =>
            {
                uninstall.ShowCategoryPreview(YCBox.Core.Uninstall.AppCategory.All);
                uninstall.ShowCheckedPreview("百度网盘", "剪映", "QQ音乐");
            });
            await Shot("uninstall-checked-min", 860, 540, () => { });
            uninstall.ShowCheckedPreview();
            var target = apps.First(a => a.Name.StartsWith("剪映", StringComparison.Ordinal));
            var baidu = apps.First(a => a.Name == "百度网盘");
            await Shot("uninstall-waiting", 1100, 720, () => uninstall.ShowWaitingPreview(target, false));
            await Shot("uninstall-waiting-registered", 1100, 720, () => uninstall.ShowWaitingPreview(target, true));
            await Shot("uninstall-batch-waiting", 1100, 720, () => uninstall.ShowWaitingPreview(target, false, 1, 3));
            await Shot("uninstall-store-waiting", 1100, 720, () => uninstall.ShowWaitingPreview(storeApps[0], false, 2, 3));
            await Shot("uninstall-leftovers", 1100, 720, () => uninstall.ShowLeftoversPreview(new[] { target }, SampleLeftovers(target)));
            await Shot("uninstall-leftovers-min", 860, 540, () => { });
            await Shot("uninstall-leftovers-batch", 1100, 720, () =>
                uninstall.ShowLeftoversPreview(new[] { target, baidu }, SampleLeftovers(target).Take(5).Concat(SampleBaiduLeftovers(baidu)).ToList(), notDone: 1));
            await Shot("uninstall-done", 1100, 720, () => uninstall.ShowDonePreview("已清理 6 项残留",
                "文件夹已移到回收站（1.84 GB），清空回收站后才会腾出空间。\n删掉的注册表项已备份，双击备份文件就能恢复。",
                @"C:\Users\User\AppData\Local\YCBox\Backups\注册表备份.reg"));
            var baiduApp = apps.First(a => a.Name == "百度网盘");
            await Shot("uninstall-done-suggest", 1100, 720, () =>
            {
                uninstall.ShowDonePreview("“百度网盘”已卸载干净", "没有发现它留下的文件夹、注册表或快捷方式。", null);
                uninstall.ShowSuggestPreview(baiduApp, vendors.First(v => v.Id == "Baidu"));
            });
            uninstall.ShowSuggestPreview(baiduApp, null);

            // ---- 软件拦截 ----
            var certBlock = vm.CertBlock;
            certBlock.ShowPreview(vendors, matches, null, loading: true);
            await Shot("certblock-loading", 1100, 720, () => vm.IsCertBlockTab = true);
            await Shot("certblock", 1100, 720, () => certBlock.ShowPreview(vendors, matches, null, loading: false));
            await Shot("certblock-min", 860, 540, () => { });
            await Shot("certblock-updated", 1100, 720, () =>
            {
                certBlock.ShowPreview(vendors, matches, null, loading: false);
                certBlock.StatusText = CertBlockViewModel.DescribeUpdate(new CatalogUpdateResult
                {
                    Source = new CatalogSource { Commit = "0123456789abcdef0123456789abcdef01234567", Date = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), IsDownloaded = true },
                    VendorCount = 37,
                    CertificateCount = 248,
                    AddedCertificates = 7,
                    AddedVendors = new[] { "示例厂商" },
                });
            });
            await Shot("certblock-empty", 1100, 720, () => certBlock.ShowPreview(vendors, new Dictionary<YCBox.Core.Uninstall.InstalledApp, VendorMatch>(),
                "没能拦截：腾讯（拒绝访问。）。YCBox 需要以管理员身份运行。", loading: false));

            // ---- 流氓软件 / 右键菜单（示例数据）----
            var rogue = vm.Rogue;
            await Shot("rogue-idle", 1100, 720, () => vm.IsRogueTab = true);
            await Shot("rogue-scanning", 1100, 720, () => rogue.ShowPreview(RoguePhase.Scanning, null, null, "正在扫描：计划任务"));
            await Shot("rogue", 1100, 720, () => rogue.ShowPreview(RoguePhase.Results, SampleFindings(),
                "扫描完成，用时 6.4 秒，发现 7 项；2 个受保护的位置读不了。"));
            await Shot("rogue-min", 860, 540, () => { });
            await Shot("rogue-startup", 1100, 720, () => rogue.FilterIndex = 1);
            await Shot("rogue-recovery", 1100, 720, () => { rogue.FilterIndex = 0; rogue.ShowRecoveryPreview(SampleBatches(),
                "每次清理、右键菜单的显示/隐藏/删除都会生成一个批次。恢复成功的批次会自动删除。"); });
            await Shot("rogue-recovery-empty", 1100, 720, () => rogue.ShowRecoveryPreview(new List<RogueCleanerV2.CleanupBatch>(),
                "每次清理、右键菜单的显示/隐藏/删除都会生成一个批次。恢复成功的批次会自动删除。"));

            var menus = vm.ContextMenu;
            await Shot("contextmenu", 1100, 720, () =>
            {
                vm.IsContextMenuTab = true;
                menus.ShowPreview(MenuSection.Special, SampleSpecialMenus(), null, typeNames: SampleTypeNames());
                menus.ShowPreview(MenuSection.Shell, SampleShellIcons(), "另有 9 个 Windows 自带的图标，不能处理，没有列出。");
                menus.ShowPreview(MenuSection.Advanced, SampleAdvancedMenus(), null);
                menus.ShowPreview(MenuSection.ThirdParty, SampleMenus(), "另有 63 项 Windows 自带的菜单没有列出。", place: "file");
            });
            await Shot("contextmenu-min", 860, 540, () => { });
            await Shot("contextmenu-folder", 1100, 720, () => menus.ShowPlaceForPreview("folder"));
            await Shot("contextmenu-classic-on", 1100, 720, () => menus.SetClassicMenuForPreview(true));
            menus.SetClassicMenuForPreview(false);
            await Shot("contextmenu-background", 1100, 720, () => menus.ShowPlaceForPreview("background"));
            await Shot("contextmenu-drag", 1100, 720, () => menus.ShowPlaceForPreview("drag"));
            await Shot("contextmenu-new", 1100, 720, () => menus.ShowPlaceForPreview("new"));
            await Shot("contextmenu-sendto", 1100, 720, () => menus.ShowPlaceForPreview("sendto"));
            await Shot("contextmenu-advanced", 1100, 720, () => menus.ShowPlaceForPreview("advanced"));
            await Shot("contextmenu-shell", 1100, 720, () => menus.ShowPlaceForPreview("shell"));
            await Shot("contextmenu-shell-min", 860, 540, () => { });
            await Shot("contextmenu-search", 1100, 720, () => menus.ShowPlaceForPreview("file", "示例网盘"));
            menus.ShowPlaceForPreview("file");

            // 快速优化第 4、5 步（用上面软件拦截和右键菜单的示例数据）
            await Shot("quickstart-cert", 1100, 720, () =>
            {
                certBlock.ShowPreview(vendors, matches, null, loading: false);
                vm.IsHomeTab = true;
                quick.ShowPreview(QuickStartViewModel.CertStep, certLoaded: true);
            });
            await Shot("quickstart-cert-min", 860, 540, () => { });
            await Shot("quickstart-menu", 1100, 720, () =>
            {
                menus.ShowPreview(MenuSection.ThirdParty, SampleMenus(), null);
                menus.ShowPreview(MenuSection.Shell, SampleShellIcons(), null);
                quick.ShowPreview(QuickStartViewModel.MenuStep, menuLoaded: true);
            });
            await Shot("quickstart-menu-min", 860, 540, () => { });
            quick.ShowPreview(QuickStartViewModel.WelcomeStep);
            vm.IsContextMenuTab = true;
            menus.ShowPreview(MenuSection.Shell, SampleShellIcons(), "已隐藏 9 个 Windows 自带的图标（不能处理）。");

            var rules = RogueRulesViewModel.Shared;
            var updated = new YCBox.Core.Rogue.RogueRuleSource
            {
                Commit = "9f3c2a1", Date = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), Version = "2.0.18", IsDownloaded = true,
            };
            await Shot("contextmenu-rules-failed", 1100, 720, () => rules.ShowPreview(null,
                "没能更新规则：新规则没通过检查，仍用原来的规则：正规软件 Google Chrome 被认成了“国产浏览器/导航”。", true));
            await Shot("contextmenu-rules-min", 860, 540, () => { });
            await Shot("rogue-rules-updated", 1100, 720, () =>
            {
                vm.IsRogueTab = true;
                rogue.ShowPreview(RoguePhase.Results, SampleFindings(), "规则已更新，点“重新扫描”用新规则再查一遍。");
                rules.ShowPreview(updated, "规则已更新到 v2.0.18（2026-12-10）：22 类厂商、1486 个关键词，新增 37 个关键词（新厂商：示例厂商）。重新扫描后生效。", false);
            });
            await Shot("rogue-rules-min", 860, 540, () => { });
            rules.ShowPreview(null, null, false);
            vm.IsContextMenuTab = true;

            await Shot("contextmenu-loading", 1100, 720, () => menus.ShowPreview(MenuSection.ThirdParty, new List<object>(), "正在读取当前用户、所有用户以及 32/64 位的右键菜单…", loading: true, place: "file"));

            // ---- 设置 ----
            await Shot("tools", 1100, 720, () => { vm.Tools.ShowPreview(); vm.IsToolsTab = true; });
            await Shot("tools-min", 860, 540, () => { });
            await Shot("tools-end", 1100, 720, () => window.ToolsScroll.ScrollToEnd());
            await Shot("apps", 1100, 720, () => vm.IsAppsTab = true);
            await Shot("apps-min", 860, 540, () => { });
            await Shot("apps-search", 1100, 720, () => vm.MyApps.SearchText = "转");
            vm.MyApps.SearchText = "";
            await CapturePdfTool(outDir);
            await CaptureIdPhoto(outDir);
            await CaptureSmallApps(outDir);
            await Shot("deepclean", 1100, 720, () => { vm.DeepClean.ShowPreview(); vm.IsDeepCleanTab = true; });
            await Shot("deepclean-min", 860, 540, () => { });
            await Shot("deepclean-bottom", 1100, 720, () => window.DeepCleanScroll.ScrollToEnd());
            await Shot("printer", 1100, 720, () => { vm.Printer.ShowPreview(); vm.IsPrinterTab = true; });
            await Shot("printer-min", 860, 540, () => { });
            await Shot("printer-end", 1100, 720, () => window.PrinterScroll.ScrollToEnd());
            await Shot("printer-done", 1100, 720, () => { vm.Printer.ShowPreview("已完成 2 项。再试一次连接或打印；还不行的话重启一下电脑，并确认两台电脑都做了各自那一侧的修复。"); window.PrinterScroll.ScrollToHome(); });
            await Shot("settings", 1100, 720, () => vm.IsSettingsTab = true);
            await Shot("settings-min", 860, 540, () => { });
            await Shot("settings-rules", 1100, 720, () => { menus.ShowPreview(MenuSection.ThirdParty, SampleMenus(), null); vm.IsSettingsTab = true; window.SettingsScroll.ScrollToVerticalOffset(380); });
            await Shot("settings-data", 1100, 720, () => window.SettingsScroll.ScrollToVerticalOffset(820));
            await Shot("settings-about", 1100, 720, () => window.SettingsScroll.ScrollToEnd());

            // ---- 检测更新（示例版本号）----
            var update = vm.Update;
            var release = new YCBox.Core.Update.ReleaseInfo
            {
                Version = new Version(0, 2, 0),
                Tag = "v0.2.0",
                Notes = "· 新增检测更新\n· 软件拦截页可以直接跳到卸载",
                PageUrl = new Uri(YCBox.Core.Update.UpdateChecker.ReleasesPage + "/tag/v0.2.0"),
                PublishedAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8)),
                Package = new YCBox.Core.Update.ReleasePackage { Name = "YCBox-0.2.0.zip", Size = 6 * MB, Sha256 = new string('A', 64) },
            };
            vm.IsJunkTab = true;
            await Shot("app-update-available", 1100, 720, () => update.ShowPreview(UpdatePhase.Available, release));
            await Shot("app-update-available-min", 860, 540, () => { });
            await Shot("app-update-downloading", 1100, 720, () => update.ShowPreview(UpdatePhase.Downloading, release, 37));
            await Shot("app-update-ready", 1100, 720, () => update.ShowPreview(UpdatePhase.Ready, release, 100));
            await Shot("app-update-failed", 1100, 720, () => update.ShowPreview(UpdatePhase.Failed, release,
                error: "下载的更新包和 GitHub 上公布的校验值（SHA-256）不一致，已删除。请重试。"));
            await Shot("app-update-latest", 1100, 720, () => update.ShowPreview(UpdatePhase.UpToDate, null));

            window.Close();
        }

        // ---- 办公应用 → PDF 工具（示例文件，不处理）----

        private static async Task CapturePdfTool(string outDir)
        {
            var vm = new YCBox.App.Apps.PdfToolViewModel();
            var window = new YCBox.App.Apps.PdfToolWindow(vm, detectOffice: false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                ShowActivated = false,
            };
            window.Show();

            var office = new YCBox.Core.Pdf.OfficeInfo { HasWord = true, WordVersion = 16, HasExcel = true, HasPowerPoint = true };
            var none = new YCBox.Core.Pdf.OfficeInfo();
            var W = PdfFileState.Waiting;

            async Task Shot(string name, double w, double h, Action arrange)
            {
                window.Width = w;
                window.Height = h;
                arrange();
                await Task.Delay(500);
                ((FrameworkElement)window.Content).InvalidateMeasure();
                window.UpdateLayout();
                await Task.Delay(100);
                Save(window, Path.Combine(outDir, name + ".png"));
            }

            await Shot("pdf-home", 1040, 700, () => vm.ShowPreview(null, office));
            await Shot("pdf-home-min", 860, 560, () => { });
            await Shot("pdf-home-no-office", 1040, 700, () => vm.ShowPreview(null, none));
            await Shot("pdf-toword-empty", 1040, 700, () => vm.ShowPreview(PdfFunctionKind.ToWord, office));
            await Shot("pdf-toword-no-word", 1040, 700, () => vm.ShowPreview(PdfFunctionKind.ToWord, none));
            await Shot("pdf-merge", 1040, 700, () => vm.ShowPreview(PdfFunctionKind.Merge, office, new[]
            {
                ("一季度报告.pdf", "12 页", W, "等待中"),
                ("二季度报告.pdf", "9 页", W, "等待中"),
                ("附件：发票扫描件.pdf", "3 页", W, "等待中"),
            }, notice: "跳过了 1 个不是 .pdf 的文件。"));
            await Shot("pdf-merge-min", 860, 560, () => { });
            await Shot("pdf-split-running", 1040, 700, () => vm.ShowPreview(PdfFunctionKind.Split, office, new[]
            {
                ("合同.pdf", "24 页", PdfFileState.Done, "拆成了 24 个文件"),
                ("季度报告.pdf", "12 页", PdfFileState.Working, "第 5/12 页"),
                ("说明书.pdf", "60 页", W, "等待中"),
            }, progress: 0.45));
            await Shot("pdf-split-ranges", 1040, 700, () =>
            {
                vm.ShowPreview(PdfFunctionKind.Split, office, new[] { ("合同.pdf", "24 页", W, null as string) });
                vm.SplitModeIndex = 1;
                vm.RangesText = "1-3, 5, 8-";
            });
            await Shot("pdf-images-done", 1040, 700, () =>
            {
                vm.SplitModeIndex = 0;
                vm.ShowPreview(PdfFunctionKind.ToImages, office, new[]
                {
                    ("产品手册.pdf", "18 页", PdfFileState.Done, "已转成图片"),
                    ("海报.pdf", "1 页", PdfFileState.Done, "已转成图片"),
                }, result: "转换好了，每个 PDF 的图片放在各自的新文件夹里。");
            });
            await Shot("pdf-word-failed", 1040, 700, () => vm.ShowPreview(PdfFunctionKind.WordToPdf, office, new[]
            {
                ("年终总结.docx", null as string, PdfFileState.Done, "已完成 → 年终总结.pdf"),
                ("工资表（加密）.docx", null as string, PdfFileState.Failed, "文档有密码保护，请先在 Word 里去掉密码再转换。"),
            }, result: "完成 1 个，1 个没有成功（原因写在文件后面）。", resultOk: false));
            await Shot("pdf-word-failed-min", 860, 560, () => { });
            window.Close();
        }

        // ---- 办公应用 → 图片压缩、图片转文字、批量重命名、二维码 ----

        private static async Task ShotWindow(Window window, string name, double w, double h, Action arrange, string outDir)
        {
            window.Width = w;
            window.Height = h;
            arrange();
            await Task.Delay(400);
            ((FrameworkElement)window.Content).InvalidateMeasure();
            window.UpdateLayout();
            await Task.Delay(100);
            Save(window, Path.Combine(outDir, name + ".png"));
        }

        private static T Place<T>(T window) where T : Window
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = 0;
            window.Top = 0;
            window.ShowActivated = false;
            window.Show();
            return window;
        }

        private static async Task CaptureSmallApps(string outDir)
        {
            var image = new ImageToolViewModel();
            var imageWindow = Place(new ImageToolWindow(image));
            await ShotWindow(imageWindow, "image-empty", 960, 700, () => image.ShowPreview(false), outDir);
            await ShotWindow(imageWindow, "image-done", 960, 700, () => image.ShowPreview(true, done: true), outDir);
            await ShotWindow(imageWindow, "image-done-min", 780, 560, () => { }, outDir);
            imageWindow.Close();

            var ocr = new OcrViewModel();
            var ocrWindow = Place(new OcrWindow(ocr, loadLanguages: false));
            await ShotWindow(ocrWindow, "ocr-empty", 1040, 700, () => ocr.ShowPreview(true), outDir);
            await ShotWindow(ocrWindow, "ocr-done", 1040, 700, () => ocr.ShowPreview(true, SampleDocument(),
                "关于年终总结会的通知\r\n各部门：\r\n定于 12 月 26 日（周五）下午 2 点在三楼会议室召开年终总结会，请各部门负责人准备 10 分钟发言。\r\n行政部\r\n2026 年 12 月 18 日",
                "认出 78 个字。可以直接在右边修改，再复制。"), outDir);
            await ShotWindow(ocrWindow, "ocr-win7", 1040, 700, () => ocr.ShowPreview(false), outDir);
            await ShotWindow(ocrWindow, "ocr-done-min", 840, 560, () => ocr.ShowPreview(true, SampleDocument(), "关于年终总结会的通知", null), outDir);
            ocrWindow.Close();

            var rename = new RenameViewModel();
            var renameWindow = Place(new RenameWindow(rename));
            await ShotWindow(renameWindow, "rename-empty", 1040, 700, () => rename.ShowPreview(0, "", new (string, string)[0]), outDir);
            var photos = new[]
            {
                ("IMG_20261201_093012.jpg", (string)null), ("IMG_20261201_093745.jpg", null), ("IMG_20261201_101530.jpg", null),
                ("IMG_20261201_102204.jpg", null), ("IMG_20261202_081500.jpg", "文件夹里已经有叫这个名字的文件"), ("VID_20261202_090011.mp4", null),
            };
            await ShotWindow(renameWindow, "rename-number", 1040, 700, () => rename.ShowPreview(2, "大理旅行_", photos), outDir);
            await ShotWindow(renameWindow, "rename-done", 1040, 700, () => rename.ShowPreview(2, "大理旅行_", photos, "改好了 5 个文件。改错了可以点“撤销”。", canUndo: true), outDir);
            await ShotWindow(renameWindow, "rename-number-min", 860, 560, () => rename.ShowPreview(2, "大理旅行_", photos), outDir);
            renameWindow.Close();

            var qr = new QrCodeViewModel();
            var qrWindow = Place(new QrCodeWindow(qr));
            await ShotWindow(qrWindow, "qr-empty", 920, 640, () => qr.ShowPreview(0), outDir);
            await ShotWindow(qrWindow, "qr-text", 920, 640, () => qr.ShowPreview(0, "https://github.com/"), outDir);
            await ShotWindow(qrWindow, "qr-wifi", 920, 640, () => qr.ShowPreview(1, wifi: "家里的Wi-Fi", password: "12345678", result: "已复制，可以直接粘贴到微信、QQ、Word 里。"), outDir);
            await ShotWindow(qrWindow, "qr-wifi-min", 780, 540, () => { }, outDir);
            qrWindow.Close();
        }

        /// <summary>图片转文字的示例：画一张通知的“截图”。</summary>
        private static System.Windows.Media.Imaging.BitmapSource SampleDocument()
        {
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, 640, 480));
                var face = new System.Windows.Media.Typeface("Microsoft YaHei");
                void Line(string text, double x, double y, double size, bool bold = false)
                {
                    var ft = new System.Windows.Media.FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        bold ? new System.Windows.Media.Typeface(face.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : face,
                        size, System.Windows.Media.Brushes.Black, 1.0) { MaxTextWidth = 560 };
                    dc.DrawText(ft, new Point(x, y));
                }
                Line("关于年终总结会的通知", 200, 40, 24, true);
                Line("各部门：", 40, 110, 18);
                Line("　　定于 12 月 26 日（周五）下午 2 点在三楼会议室召开年终总结会，请各部门负责人准备 10 分钟发言。", 40, 150, 18);
                Line("行政部", 520, 340, 18);
                Line("2026 年 12 月 18 日", 440, 375, 18);
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 480, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        // ---- 办公应用 → 证件照（画出来的示例人像）----

        private static async Task CaptureIdPhoto(string outDir)
        {
            var vm = new IdPhotoViewModel();
            var window = new IdPhotoWindow(vm)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                ShowActivated = false,
            };
            window.Show();

            async Task Shot(string name, double w, double h, Action arrange)
            {
                window.Width = w;
                window.Height = h;
                arrange();
                await Task.Delay(500);
                ((FrameworkElement)window.Content).InvalidateMeasure();
                window.UpdateLayout();
                await Task.Delay(100);
                Save(window, Path.Combine(outDir, name + ".png"));
            }

            using (var sample = SamplePortrait())
            {
                await Shot("idphoto-empty", 1040, 720, () => vm.ShowPreview(null));
                await Shot("idphoto-edit", 1040, 720, () => vm.ShowPreview(sample, colorIndex: 1));
                await Shot("idphoto-edit-min", 880, 600, () => { });
                await Shot("idphoto-saved", 1040, 720, () => vm.ShowPreview(sample, colorIndex: 2, specIndex: 1,
                    result: "已保存 6 寸排版（4 张）。冲印时选“6 寸”“不裁切 / 原尺寸”。"));
            }
            window.Close();
        }

        /// <summary>示例人像：浅灰墙前，深色头发、肤色的脸、深蓝衣服（不是真人照片）。</summary>
        private static System.Drawing.Bitmap SamplePortrait()
        {
            var bmp = new System.Drawing.Bitmap(600, 800);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.FromArgb(236, 238, 240));
                using (var shirt = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(38, 52, 84)))
                    g.FillPolygon(shirt, new[] { new System.Drawing.Point(90, 800), new System.Drawing.Point(140, 600), new System.Drawing.Point(300, 560),
                        new System.Drawing.Point(460, 600), new System.Drawing.Point(510, 800) });
                using (var skin = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(232, 192, 165)))
                {
                    g.FillRectangle(skin, 262, 470, 76, 110);
                    g.FillEllipse(skin, 205, 230, 190, 250);
                }
                using (var hair = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(40, 32, 30)))
                {
                    g.FillPie(hair, 195, 200, 210, 200, 180, 180);
                    g.FillRectangle(hair, 195, 298, 22, 60);
                    g.FillRectangle(hair, 383, 298, 22, 60);
                }
                using (var collar = new System.Drawing.SolidBrush(System.Drawing.Color.White))
                    g.FillPolygon(collar, new[] { new System.Drawing.Point(255, 565), new System.Drawing.Point(300, 640), new System.Drawing.Point(345, 565) });
            }
            return bmp;
        }

        // ---- 流氓软件示例数据 ----

        private static List<RogueCleanerV2.Finding> SampleFindings()
        {
            RogueCleanerV2.Finding F(string category, string risk, string vendor, string software, string title, string impact, string action) => new RogueCleanerV2.Finding
            {
                Category = category,
                Risk = risk,
                Vendor = vendor,
                SoftwareName = software,
                SoftwareIcon = RogueCleanerV2.SoftwarePresentationResolver.PlaceholderIcon,
                UserVisibleName = title,
                UserImpact = impact,
                ActionKind = action,
                Target = new RogueCleanerV2.ActionTarget { Kind = action },
                TechnicalLocation = @"HKCU\Software\Classes\*\shellex\ContextMenuHandlers\Example",
                Evidence = "示例数据",
            };
            return new List<RogueCleanerV2.Finding>
            {
                F("第三方右键插件", "高", "示例网盘", "示例网盘", "普通文件右键：会出现“上传到示例网盘”", "右键任何文件都会出现上传入口", "DisableShellExtension"),
                F("开机启动", "中", "示例看图", "示例看图", "开机启动：示例看图托盘助手", "开机后会自动启动：示例看图托盘助手", "DeleteRegistryValue"),
                F("后台服务", "高", "示例安全", "示例安全卫士", "后台服务：示例安全热点推送服务", "开机后在后台常驻，定时弹出资讯窗口", "DisableService"),
                F("计划任务", "低", "示例输入法", "示例输入法", "计划任务：示例输入法云词库更新", "每天定时运行一次", "DisableScheduledTask"),
                F("此电脑/资源管理器入口", "中", "示例网盘", "示例网盘", "此电脑里的“示例网盘”图标", "会在“此电脑”和导航栏里显示入口", "DeleteRegistryKey"),
                F("弹窗/捆绑组件", "高", "示例下载器", "示例下载器", "附带产品：示例浏览器助手", "安装下载器时捆绑安装，会弹出广告", "InvokeUninstaller"),
                F("默认打开程序", "低", "示例看图", "示例看图", "文件关联：.jpg 用示例看图打开", "双击图片会用示例看图打开", "ReportOnly"),
            };
        }

        /// <summary>首页的示例配置（截图里不出现跑截图那台机器的配置）。</summary>
        private static List<YCBox.Core.Machine.MachineSpec> SampleSpecs() => new List<YCBox.Core.Machine.MachineSpec>
        {
            new YCBox.Core.Machine.MachineSpec("电脑型号", "Lenovo ThinkBook 14 G4+ IAP"),
            new YCBox.Core.Machine.MachineSpec("操作系统", "Windows 11 专业版", "23H2 · 64 位 · 版本号 22631.4602"),
            new YCBox.Core.Machine.MachineSpec("处理器", "12th Gen Intel Core i5-12500H", "12 核 16 线程"),
            new YCBox.Core.Machine.MachineSpec("主板", "Lenovo LNVNB161216", "BIOS J6CN50WW（2024-03-18）"),
            new YCBox.Core.Machine.MachineSpec("内存", "16 GB LPDDR5 4800 MHz", "2 × 8 GB · 三星"),
            new YCBox.Core.Machine.MachineSpec("显卡", "Intel Iris Xe Graphics（2 GB）\nNVIDIA GeForce RTX 2050（4 GB）"),
            new YCBox.Core.Machine.MachineSpec("硬盘", "WDC PC SN740 SDDPNQD-512G（512 GB · NVMe 固态）"),
            new YCBox.Core.Machine.MachineSpec("显示器", "LEN 14 inch", "2880 × 1800 · 90 Hz"),
        };

        /// <summary>快速优化第 3 步：3 项低风险（默认勾选），另有中、高风险和只能提示的各一项。</summary>
        private static List<RogueCleanerV2.Finding> QuickStartFindings()
        {
            RogueCleanerV2.Finding F(string category, string risk, string vendor, string title, string impact, string action) => new RogueCleanerV2.Finding
            {
                Category = category,
                Risk = risk,
                Vendor = vendor,
                SoftwareName = vendor,
                SoftwareIcon = RogueCleanerV2.SoftwarePresentationResolver.PlaceholderIcon,
                UserVisibleName = title,
                UserImpact = impact,
                ActionKind = action,
                Target = new RogueCleanerV2.ActionTarget { Kind = action },
                TechnicalLocation = @"HKCU\Software\Example",
                Evidence = "示例数据",
            };
            return new List<RogueCleanerV2.Finding>
            {
                F("计划任务", "低", "示例输入法", "计划任务：示例输入法云词库更新", "每天定时运行一次", "DisableScheduledTask"),
                F("开机启动", "低", "示例看图", "开机启动：示例看图托盘助手", "开机后会自动启动", "DeleteRegistryValue"),
                F("右键菜单", "低", "示例压缩", "右键菜单：用示例压缩打开", "右键文件时会多出一项", "DisableShellExtension"),
                F("后台服务", "高", "示例安全", "后台服务：示例安全热点推送服务", "开机后在后台常驻，定时弹出资讯窗口", "DisableService"),
                F("此电脑/资源管理器入口", "中", "示例网盘", "此电脑里的“示例网盘”图标", "会在“此电脑”和导航栏里显示入口", "DeleteRegistryKey"),
                F("默认打开程序", "低", "示例看图", "文件关联：.jpg 用示例看图打开", "双击图片会用示例看图打开", "ReportOnly"),
            };
        }

        private static List<RogueCleanerV2.CleanupBatch> SampleBatches()
        {
            RogueCleanerV2.CleanupResult R(string title, string vendor, string category, string status) => new RogueCleanerV2.CleanupResult
            {
                Title = title, Vendor = vendor, Category = category, Status = status, Message = "示例数据", TechnicalLocation = @"HKCU\Software\Example",
            };
            return new List<RogueCleanerV2.CleanupBatch>
            {
                new RogueCleanerV2.CleanupBatch
                {
                    Id = "20261217-101500", CreatedAt = "2026-12-17 10:15:00", Path = @"C:\Users\示例\AppData\Local\YCBox\流氓软件克星数据\backups\20261217-101500",
                    Results = new List<RogueCleanerV2.CleanupResult>
                    {
                        R("上传到示例网盘", "示例网盘", "第三方右键插件", "Done"),
                        R("示例看图托盘助手", "示例看图", "开机启动", "Done"),
                        R("示例安全热点推送服务", "示例安全", "后台服务", "Failed"),
                    },
                },
                new RogueCleanerV2.CleanupBatch
                {
                    Id = "20261216-203000", CreatedAt = "2026-12-16 20:30:00", Path = @"C:\Users\示例\AppData\Local\YCBox\流氓软件克星数据\backups\20261216-203000",
                    Results = new List<RogueCleanerV2.CleanupResult> { R("用示例压缩打开", "示例压缩", "右键菜单显示/隐藏", "Done") },
                },
            };
        }

        private static List<object> SampleMenus()
        {
            RogueCleanerV2.ContextMenuEntry M(string scene, string name, string software, bool enabled, bool readOnly = false) => new RogueCleanerV2.ContextMenuEntry
            {
                Id = scene + name, Scene = scene, Name = name, RawName = name, Type = "Shell 扩展", Scope = "当前用户 / 64 位", Enabled = enabled,
                ReadOnly = readOnly, ReadOnlyReason = readOnly ? "没有读取到 CLSID，不能安全启停。" : "", SoftwareName = software,
                SoftwareIcon = RogueCleanerV2.SoftwarePresentationResolver.PlaceholderIcon, Hive = "HKCU", View = "Registry64", SubKey = @"Software\Classes\*\shellex\ContextMenuHandlers\Example",
                PresentationResolved = true, IsThirdParty = true,
            };
            return new List<object>
            {
                M("所有文件", "上传到示例网盘", "示例网盘", true),
                M("所有文件", "用示例压缩解压到当前文件夹", "示例压缩", true),
                M("所有文件", "使用示例安全扫描", "示例安全卫士", false),
                M("所有文件系统对象", "添加到压缩文件…", "示例压缩", true),
                M("所有文件系统对象", "用示例编辑器打开", "示例编辑器", true),
                M("文件夹", "示例网盘同步此文件夹", "示例网盘", true),
                M("桌面背景", "示例壁纸：换一张", "示例壁纸", true),
                M("文件夹背景", "示例看图：新建相册", "示例看图", true, readOnly: true),
                M("快捷方式", "示例安全：强力删除", "示例安全卫士", false),
                M("可执行文件", "示例安全：沙箱运行", "示例安全卫士", true),
                M("磁盘", "示例安全：强力粉碎", "示例安全卫士", false),
                M("磁盘拖放", "用示例压缩压缩到这里", "示例压缩", true),
            };
        }

        private static List<object> SampleSpecialMenus()
        {
            RogueCleanerV2.SpecialMenuEntry S(string module, string name, string detail, bool enabled) => new RogueCleanerV2.SpecialMenuEntry
            {
                Id = module + name, Module = module, Name = name, Detail = detail, Scope = "所有用户", Enabled = enabled, Hive = "HKLM", SubKey = @"Software\Classes\.docx\ShellNew",
                SoftwareIcon = RogueCleanerV2.SoftwarePresentationResolver.PlaceholderIcon,
            };
            return new List<object>
            {
                S("ShellNew 新建菜单", ".docx", "Word 文档", true),
                S("ShellNew 新建菜单", ".xlsx", "Excel 工作表", true),
                S("ShellNew 新建菜单", ".pptx", "PowerPoint 演示文稿", true),
                S("ShellNew 新建菜单", ".txt", "空白文件", true),
                S("ShellNew 新建菜单", ".bmp", "空白文件", false),
                S("ShellNew 新建菜单", ".wps", "示例办公文字文档", false),
                S("SendTo 发送到", "压缩(zipped)文件夹", @"C:\Users\示例\AppData\Roaming\Microsoft\Windows\SendTo\Compressed (zipped) Folder.ZFSendToTarget", true),
                S("SendTo 发送到", "桌面快捷方式", @"C:\Users\示例\AppData\Roaming\Microsoft\Windows\SendTo\Desktop (create shortcut).DeskLink", true),
                S("SendTo 发送到", "文档", @"C:\Users\示例\AppData\Roaming\Microsoft\Windows\SendTo\Documents.mydocs", true),
                S("SendTo 发送到", "示例网盘", @"C:\Program Files\示例网盘\upload.exe", true),
                S("OpenWith 打开方式", ".jpg → 示例看图", "ExampleViewer.jpg", true),
                S("GUID 屏蔽", "{0A1B2C3D-0000-0000-0000-000000000000}", "已屏蔽的右键组件", true),
            };
        }

        private static Dictionary<string, string> SampleTypeNames() => new Dictionary<string, string>
        {
            [".docx"] = "Microsoft Word 文档",
            [".xlsx"] = "Microsoft Excel 工作表",
            [".pptx"] = "Microsoft PowerPoint 演示文稿",
            [".txt"] = "文本文档",
            [".bmp"] = "BMP 图像",
            [".wps"] = "示例办公文字文档",
        };

        private static List<object> SampleShellIcons()
        {
            YCBox.Core.ShellIcons.ShellIconEntry E(YCBox.Core.ShellIcons.ShellIconPlace place, string hive, string name, string vendor, string path,
                string folder = null, bool broken = false, bool hidden = false) => new YCBox.Core.ShellIcons.ShellIconEntry
            {
                Place = place, Hive = hive, View = "64", Clsid = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}", Name = name, Vendor = vendor,
                ComponentPath = path, TargetFolder = folder, IsBroken = broken, IsHidden = hidden,
            };
            var thisPc = YCBox.Core.ShellIcons.ShellIconPlace.ThisPC;
            var nav = YCBox.Core.ShellIcons.ShellIconPlace.NavigationPane;
            return new List<object>
            {
                E(thisPc, "HKCU", "示例网盘", "示例网盘", @"C:\Program Files\示例网盘\YunShellExt64.dll"),
                E(thisPc, "HKLM", "示例云文档", "示例办公", @"C:\Program Files (x86)\示例办公\office6\kcloudfiles.dll"),
                E(thisPc, "HKCU", "示例手机助手", null, @"C:\Program Files\示例手机助手\PhoneShell.dll", broken: true),
                E(thisPc, "HKCU", "示例影音库", "示例影音", null, hidden: true),
                E(nav, "HKCU", "示例网盘同步空间", "示例网盘", @"C:\Windows\System32\shell32.dll", folder: @"D:\示例网盘\同步空间"),
                E(nav, "HKCU", "示例云盘", null, @"C:\Windows\System32\shell32.dll", folder: @"D:\示例云盘"),
            };
        }

        private static List<object> SampleAdvancedMenus()
        {
            RogueCleanerV2.AdvancedMenuEntry A(string module, string group, string name, string detail, bool enabled) => new RogueCleanerV2.AdvancedMenuEntry
            {
                Id = module + name, Module = module, Group = group, Name = name, Detail = detail, Scope = "当前用户", Enabled = enabled,
                SoftwareIcon = RogueCleanerV2.SoftwarePresentationResolver.PlaceholderIcon,
            };
            return new List<object>
            {
                A("WinX 快捷菜单", "Group2", "任务管理器", "%windir%\\system32\\taskmgr.exe", true),
                A("WinX 快捷菜单", "Group2", "设置", "ms-settings:", true),
                A("现代 / UWP 菜单", null, "用示例编辑器打开", "示例编辑器（应用商店）", true),
                A("安全增强菜单", null, "管理员取得所有权", "在文件和文件夹右键加上“管理员取得所有权”", false),
            };
        }

        // ---- 系统优化示例数据：几项已经优化、一项只改了一半 ----
        private const string SampleUser = "S-1-5-21-sample";

        private static IRegistryAccess SampleRegistry(string backupFile)
        {
            var reg = new MemoryRegistryAccess();
            foreach (var id in new[] { "explorer-extensions", "privacy-ad-id", "taskbar-widgets", "perf-game-dvr", "edge-first-run", "system-sticky-keys", "privacy-ceip" })
                Apply(reg, id);
            var tips = OptimizeCatalog.All.First(i => i.Id == "privacy-tips").Settings[0];
            reg.SetValue(tips.Hive, tips.Path, tips.Name, 0, Microsoft.Win32.RegistryValueKind.DWord);

            // “显示隐藏的文件”：YCBox 优化过，后来又被改回去了
            var hidden = OptimizeCatalog.All.First(i => i.Id == "explorer-hidden");
            new Optimizer(reg, backupFile, SampleUser).Apply(hidden);
            var h = hidden.Settings[0];
            reg.SetValue(h.Hive, h.Path, h.Name, 2, Microsoft.Win32.RegistryValueKind.DWord);
            return reg;
        }

        private static void Apply(IRegistryAccess reg, string id)
        {
            foreach (var s in OptimizeCatalog.All.First(i => i.Id == id).Settings)
            {
                if (s.Kind == OptimizeValueKind.DWord)
                    reg.SetValue(s.Hive, s.Path, s.Name, (int)s.Optimized, Microsoft.Win32.RegistryValueKind.DWord);
                else if (s.Kind == OptimizeValueKind.String)
                    reg.SetValue(s.Hive, s.Path, s.Name, (string)s.Optimized, Microsoft.Win32.RegistryValueKind.String);
                else
                    reg.SetValue(s.Hive, s.Path, "", "", Microsoft.Win32.RegistryValueKind.String);
            }
        }

        // ---- 启动项示例数据 ----

        private static List<YCBox.Core.Startup.StartupItem> SampleStartup()
        {
            YCBox.Core.Startup.StartupItem Item(YCBox.Core.Startup.StartupKind kind, string name, string publisher, string location, bool enabled,
                string file, string keep = null, bool updater = false, bool missing = false) => new YCBox.Core.Startup.StartupItem
            {
                Kind = kind,
                Name = name,
                DisplayName = name,
                Publisher = publisher,
                LocationText = location,
                Enabled = enabled,
                FilePath = file,
                Command = "\"" + file + "\" /autorun",
                KeepAdvice = keep,
                IsUpdater = updater,
                FileMissing = missing,
            };

            const YCBox.Core.Startup.StartupKind run = YCBox.Core.Startup.StartupKind.Run;
            const YCBox.Core.Startup.StartupKind task = YCBox.Core.Startup.StartupKind.Task;
            const YCBox.Core.Startup.StartupKind svc = YCBox.Core.Startup.StartupKind.Service;
            return new List<YCBox.Core.Startup.StartupItem>
            {
                Item(run, "微信", "Tencent", "注册表 · 当前用户", true, @"C:\Program Files\Tencent\WeChat\WeChat.exe"),
                Item(run, "百度网盘", "北京百度网讯科技有限公司", "注册表 · 当前用户", true, @"C:\Users\Lewis\AppData\Roaming\baidu\BaiduNetdisk\BaiduNetdisk.exe"),
                Item(run, "Steam", "Valve Corporation", "注册表 · 当前用户", false, @"C:\Program Files (x86)\Steam\steam.exe"),
                Item(run, "火绒安全", "北京火绒网络科技有限公司", "注册表 · 所有用户", true, @"C:\Program Files\Huorong\Sysdiag\bin\HipsTray.exe",
                    keep: "安全软件，禁用后电脑会失去实时防护。"),
                Item(run, "Realtek HD Audio Universal Service", "Realtek Semiconductor", "注册表 · 所有用户", true,
                    @"C:\Windows\System32\RtkAudUService64.exe", keep: "声卡程序，禁用后插拔耳机可能不会自动切换。"),
                Item(run, "QQ音乐", "Tencent", "启动文件夹 · 当前用户", true, @"C:\Program Files (x86)\Tencent\QQMusic\QQMusic.exe"),
                Item(run, "ThunderHelper", null, "注册表 · 当前用户", true, @"D:\Program Files\Thunder\ThunderHelper.exe", missing: true),
                Item(task, "Google Update", "Google LLC", "计划任务 · \\GoogleUpdateTaskMachineCore", true, @"C:\Program Files (x86)\Google\Update\GoogleUpdate.exe", updater: true),
                Item(task, "Adobe Acrobat Update Task", "Adobe Inc.", "计划任务 · \\Adobe Acrobat Update Task", true,
                    @"C:\Program Files (x86)\Common Files\Adobe\ARM\1.0\AdobeARM.exe", updater: true),
                Item(task, "WPS Office 自动升级", "Zhuhai Kingsoft Office Software Co.,Ltd", "计划任务 · \\WpsUpdateTask_Lewis", false,
                    @"C:\Users\Lewis\AppData\Local\Kingsoft\WPS Office\wpsupdate.exe", updater: true),
                Item(svc, "NVIDIA Display Container LS", "NVIDIA Corporation", "服务 · NVDisplay.ContainerLocalSystem", true,
                    @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf_amd64\Display.NvContainer\NVDisplay.Container.exe",
                    keep: "显卡驱动的服务，禁用后显卡控制面板可能打不开。"),
                Item(svc, "VMware Authorization Service", "VMware, Inc.", "服务 · VMAuthdService", true, @"C:\Program Files (x86)\VMware\VMware Workstation\vmware-authd.exe"),
                Item(svc, "向日葵远程控制服务", "上海贝锐信息科技股份有限公司", "服务 · SunloginService（延迟启动）", false,
                    @"C:\Program Files\Oray\SunLogin\SunloginClient\SunloginClient.exe"),
            };
        }

        // ---- 软件卸载示例数据 ----

        private static List<YCBox.Core.Uninstall.InstalledApp> SampleApps()
        {
            YCBox.Core.Uninstall.InstalledApp App(string name, string publisher, string version, double mb, string date, string location,
                bool missing = false, bool user = false) => new YCBox.Core.Uninstall.InstalledApp
            {
                Name = name,
                Publisher = publisher,
                Version = version,
                SizeBytes = (long)(mb * 1024 * 1024),
                InstallDate = date == null ? (DateTime?)null : DateTime.ParseExact(date, "yyyyMMdd", null),
                InstallLocation = location,
                KeyName = name,
                UninstallString = missing ? @"""D:\Program Files\Thunder\uninst.exe""" : @"""C:\Windows\System32\notepad.exe""",
                UninstallerFile = missing ? @"D:\Program Files\Thunder\uninst.exe" : @"C:\Windows\System32\notepad.exe",
                Hive = user ? Microsoft.Win32.RegistryHive.CurrentUser : Microsoft.Win32.RegistryHive.LocalMachine,
                View = Microsoft.Win32.RegistryView.Registry64,
            };
            return new List<YCBox.Core.Uninstall.InstalledApp>
            {
                App("7-Zip 24.08 (x64)", "Igor Pavlov", "24.08", 5.9, "20250114", @"C:\Program Files\7-Zip"),
                App("百度网盘", "北京百度网讯科技有限公司", "7.46.0", 512, "20250902", null, user: true),
                App("剪映专业版", "深圳市脸萌科技有限公司", "6.8.0", 1880, "20251020", @"C:\Users\User\AppData\Local\JianyingPro", user: true),
                App("Microsoft Edge", "Microsoft Corporation", "131.0.2903.112", 620, "20251201", @"C:\Program Files (x86)\Microsoft\Edge\Application"),
                App("网易云音乐", "网易公司", "3.0.18", 420, null, @"C:\Program Files\NetEase\CloudMusic"),
                App("QQ音乐", "Tencent", "21.12", 310, "20250607", @"C:\Program Files (x86)\Tencent\QQMusic"),
                App("Steam", "Valve Corporation", "2.10.91.91", 0, null, @"C:\Program Files (x86)\Steam"),
                App("迅雷", null, "11.4.5", 0, "20230311", null, missing: true),
                App("微信", "腾讯科技(深圳)有限公司", "3.9.12.51", 890, "20251118", @"C:\Program Files\Tencent\WeChat"),
                App("WPS Office (12.1.0.18276)", "Kingsoft Corp.", "12.1.0.18276", 1240, "20250820", @"C:\Users\User\AppData\Local\Kingsoft\WPS Office", user: true),
                App("火绒安全软件", "北京火绒网络科技有限公司", "6.0.5.6", 96, "20250405", @"C:\Program Files\Huorong\Sysdiag"),
                App("NVIDIA 图形驱动程序 566.36", "NVIDIA Corporation", "566.36", 0, null, null),
                App("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.42.34433", "Microsoft Corporation", "14.42.34433.0", 20.5, "20251203", null),
                App("Realtek High Definition Audio Driver", "Realtek Semiconductor Corp.", "6.0.9549.1", 0, "20240316", null),
            };
        }

        private static Dictionary<YCBox.Core.Uninstall.InstalledApp, VendorMatch> SampleMatches(
            List<YCBox.Core.Uninstall.InstalledApp> apps, List<BlockVendor> vendors)
        {
            var result = new Dictionary<YCBox.Core.Uninstall.InstalledApp, VendorMatch>();
            void Add(string app, string vendor, string signer, bool same)
            {
                var a = apps.FirstOrDefault(x => x.Name.StartsWith(app, StringComparison.Ordinal));
                var v = vendors.FirstOrDefault(x => x.Id == vendor);
                if (a != null && v != null)
                    result[a] = new VendorMatch { Vendor = v, Signer = signer, SignedFile = (a.InstallLocation ?? @"C:\Program Files") + @"\uninst.exe", SameCertificate = same };
            }
            Add("百度网盘", "Baidu", "Beijing Baidu Netcom Science and Technology Co., Ltd.", true);
            Add("QQ音乐", "Tencent", "Tencent Technology (Shenzhen) Company Limited", false);
            Add("微信", "Tencent", "Tencent Technology (Shenzhen) Company Limited", true);
            Add("WPS Office", "Kingsoft", "Zhuhai Kingsoft Office Software Co., Ltd.", true);
            Add("迅雷", "Thunder", "Shenzhen Xunlei Network Technology Co., Ltd.", true);
            return result;
        }

        private static List<YCBox.Core.Uninstall.InstalledApp> SampleStoreApps()
        {
            YCBox.Core.Uninstall.InstalledApp Store(string package, string version)
            {
                var known = YCBox.Core.Uninstall.StoreAppCatalog.Find(package);
                var full = package + "_" + version + "_x64__8wekyb3d8bbwe";
                return new YCBox.Core.Uninstall.InstalledApp
                {
                    Name = known?.Name ?? package,
                    Publisher = "Microsoft Corporation",
                    Version = version,
                    PackageName = package,
                    PackageFullName = full,
                    KeyName = full,
                    Description = known?.Description,
                    KeepReason = known?.KeepReason,
                };
            }
            return new List<YCBox.Core.Uninstall.InstalledApp>
            {
                Store("Microsoft.BingWeather", "4.53.61981.0"),
                Store("Microsoft.BingNews", "4.55.62231.0"),
                Store("Microsoft.Copilot", "1.25034.133.0"),
                Store("Microsoft.MicrosoftSolitaireCollection", "4.22.3200.0"),
                Store("Microsoft.WindowsStore", "22503.1401.4.0"),
                Store("Microsoft.Windows.Photos", "2025.11040.9001.0"),
                Store("Microsoft.HEIFImageExtension", "1.2.3.0"),
                Store("Microsoft.XboxGamingOverlay", "7.325.5191.0"),
                Store("Microsoft.YourPhone", "1.25032.76.0"),
                Store("Microsoft.ZuneMusic", "11.2502.6.0"),
                Store("Microsoft.WindowsCalculator", "11.2502.2.0"),
            };
        }

        private static List<YCBox.Core.Uninstall.Leftover> SampleBaiduLeftovers(YCBox.Core.Uninstall.InstalledApp app)
        {
            YCBox.Core.Uninstall.Leftover Item(YCBox.Core.Uninstall.LeftoverKind kind, string path, int score, string reason, double mb = 0) =>
                new YCBox.Core.Uninstall.Leftover { Kind = kind, Path = path, Score = score, Reason = reason, SizeBytes = (long)(mb * 1024 * 1024), App = app };
            return new List<YCBox.Core.Uninstall.Leftover>
            {
                Item(YCBox.Core.Uninstall.LeftoverKind.Folder, @"C:\Users\User\AppData\Roaming\baidu\BaiduNetdisk", 8, "这是软件登记的安装文件夹，卸载后还留着。", 342),
                Item(YCBox.Core.Uninstall.LeftoverKind.Shortcut, @"C:\Users\User\Desktop\百度网盘.lnk", 8, "快捷方式指向这个软件的安装文件夹。"),
                Item(YCBox.Core.Uninstall.LeftoverKind.RegistryKey, @"HKEY_CURRENT_USER\Software\Baidu\BaiduYunGuanjia", 6, "在“Baidu”文件夹下，名字和软件相近。"),
            };
        }

        private static List<YCBox.Core.Uninstall.Leftover> SampleLeftovers(YCBox.Core.Uninstall.InstalledApp app)
        {
            YCBox.Core.Uninstall.Leftover Item(YCBox.Core.Uninstall.LeftoverKind kind, string path, int score, string reason, double mb = 0) =>
                new YCBox.Core.Uninstall.Leftover { Kind = kind, Path = path, Score = score, Reason = reason, SizeBytes = (long)(mb * 1024 * 1024), App = app };
            const YCBox.Core.Uninstall.LeftoverKind folder = YCBox.Core.Uninstall.LeftoverKind.Folder;
            const YCBox.Core.Uninstall.LeftoverKind link = YCBox.Core.Uninstall.LeftoverKind.Shortcut;
            const YCBox.Core.Uninstall.LeftoverKind reg = YCBox.Core.Uninstall.LeftoverKind.RegistryKey;
            return new List<YCBox.Core.Uninstall.Leftover>
            {
                Item(folder, @"C:\Users\User\AppData\Local\JianyingPro", 8, "这是软件登记的安装文件夹，卸载后还留着。", 1260),
                Item(folder, @"C:\Users\User\AppData\Roaming\JianyingPro", 4, "名字和软件一致。", 588),
                Item(folder, @"C:\ProgramData\Bytedance\JianyingPro", 6, "在“Bytedance”文件夹下，名字和软件一致。", 37),
                Item(folder, @"C:\Users\User\AppData\Local\JianyingProDrafts", -1, "名字和软件相近，请确认。", 2310),
                Item(link, @"C:\Users\Public\Desktop\剪映专业版.lnk", 8, "快捷方式指向这个软件的安装文件夹。"),
                Item(link, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\剪映专业版\剪映专业版.lnk", 8, "快捷方式指向这个软件的安装文件夹。"),
                Item(reg, @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\JianyingPro", 20, "软件在“程序和功能”里的登记还在，删掉后列表里就不会再出现它。"),
                Item(reg, @"HKEY_CURRENT_USER\Software\Bytedance\JianyingPro", 10, "在“Bytedance”文件夹下，名字和软件一致。里面还记录着它的安装位置。"),
                Item(reg, @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\JianyingProHelper", 2, "名字和软件相近，请确认。"),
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
            // 软件残留（示例）
            list.Add(CleanupEngine.ToItem(new YCBox.Core.Uninstall.Leftover
            {
                Kind = YCBox.Core.Uninstall.LeftoverKind.Folder, Path = @"C:\Users\zhang\AppData\Roaming\Tencent\QQPet", SizeBytes = 386 * MB,
                Reason = "没有对应的已装软件，2 年多没改动过。",
            }));
            list.Add(CleanupEngine.ToItem(new YCBox.Core.Uninstall.Leftover
            {
                Kind = YCBox.Core.Uninstall.LeftoverKind.Folder, Path = @"C:\ProgramData\SogouInput", SizeBytes = 152 * MB,
                Reason = "没有对应的已装软件，8 个月没改动过。",
            }));
            return list;
        }
    }
}
