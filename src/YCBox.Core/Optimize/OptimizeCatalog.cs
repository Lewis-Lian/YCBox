using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace YCBox.Core.Optimize
{
    /// <summary>
    /// 系统优化项清单。只收改注册表就能做到、改了能原样还原、对日常使用没有坏处的设置；
    /// 不关杀毒、防火墙、UAC、系统更新这类会降低安全性的东西，也不停系统服务。
    /// 值都来自微软公开的组策略和设置说明。
    /// </summary>
    public static class OptimizeCatalog
    {
        public static readonly Version Win7 = new Version(6, 1);
        public static readonly Version Win8 = new Version(6, 2);
        public static readonly Version Win10 = new Version(10, 0);
        public static readonly Version Win11 = new Version(10, 0, 22000);
        public static readonly Version Win11V22H2 = new Version(10, 0, 22621);
        public static readonly Version Win11V23H2 = new Version(10, 0, 22631);

        public const string Privacy = "隐私与广告";
        public const string Taskbar = "任务栏";
        public const string Explorer = "资源管理器";
        public const string Performance = "视觉效果与性能";
        public const string SystemUpdate = "系统与更新";
        public const string Edge = "Edge 浏览器";

        /// <summary>分类，按显示顺序。</summary>
        public static readonly IReadOnlyList<string> Categories = new[] { Privacy, Taskbar, Explorer, Performance, SystemUpdate, Edge };

        /// <summary>选中某个分类时显示的一句话说明。</summary>
        public static string CategoryHint(string category)
        {
            switch (category)
            {
                case Privacy: return "少发数据给微软，关掉系统里的推广和广告。";
                case Taskbar: return "让任务栏更清爽，只留下常用的按钮。";
                case Explorer: return "让资源管理器更顺手。";
                case Performance: return "减少动画和后台开销，老电脑更明显。";
                case SystemUpdate: return "更新和系统行为的调整，看清说明再选。";
                case Edge: return "Edge 设置页会显示“由你的组织管理”，这是正常的。";
                default: return null;
            }
        }

        private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string EdgePolicy = @"SOFTWARE\Policies\Microsoft\Edge";
        private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

        private static OptimizeSetting User(string path, string name, int value, int? def) => Dword(RegistryHive.CurrentUser, path, name, value, def);
        private static OptimizeSetting Machine(string path, string name, int value, int? def) => Dword(RegistryHive.LocalMachine, path, name, value, def);

        private static OptimizeSetting Dword(RegistryHive hive, string path, string name, int value, int? def) => new OptimizeSetting
        {
            Hive = hive, Path = path, Name = name, Kind = OptimizeValueKind.DWord, Optimized = value, Default = def,
        };

        private static OptimizeSetting UserText(string path, string name, string value, string def) => new OptimizeSetting
        {
            Hive = RegistryHive.CurrentUser, Path = path, Name = name, Kind = OptimizeValueKind.String, Optimized = value, Default = def,
        };

        private static OptimizeItem Item(string id, string category, string title, string description, OptimizeEffect effect, Version min,
            bool recommended, params OptimizeSetting[] settings) => new OptimizeItem
        {
            Id = id, Category = category, Title = title, Description = description, Effect = effect, MinVersion = min,
            Recommended = recommended, Settings = settings,
        };

        /// <summary>这一段版本不适用（含 from，不含 to）。</summary>
        private static OptimizeItem Skip(this OptimizeItem item, Version from, Version to)
        {
            item.SkipFrom = from;
            item.SkipTo = to;
            return item;
        }

        /// <summary>只在这一段版本里显示的注意事项。</summary>
        private static OptimizeItem NoteOnly(this OptimizeItem item, string note, Version from, Version to)
        {
            item.Note = note;
            item.NoteFrom = from;
            item.NoteTo = to;
            return item;
        }

        private static OptimizeItem With(this OptimizeItem item, string note = null, Version max = null)
        {
            item.Note = note;
            item.MaxVersion = max;
            return item;
        }

        public static IReadOnlyList<OptimizeItem> All { get; } = Build();

        private static List<OptimizeItem> Build()
        {
            var list = new List<OptimizeItem>
            {
                // ---- 隐私与广告 ----
                Item("privacy-ad-id", Privacy, "关闭广告 ID", "应用不能再用广告 ID 给你推个性化广告。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)),
                Item("privacy-tailored", Privacy, "关闭“定制体验”", "微软不再根据诊断数据给你推送提示、广告和推荐。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)),
                Item("privacy-tips", Privacy, "关闭 Windows 提示和建议", "不再弹出“使用 Windows 时获取提示和建议”的通知。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338389Enabled", 0, 1),
                    User(Cdm, "SoftLandingEnabled", 0, 1)),
                Item("privacy-lockscreen", Privacy, "锁屏不显示趣闻和广告", "锁屏界面不再显示“趣味知识、提示”之类的推广文字。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1),
                    User(Cdm, "SubscribedContent-338387Enabled", 0, 1)),
                Item("privacy-silent-install", Privacy, "禁止自动安装推广应用", "Windows 不再悄悄装上推广的游戏和应用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SilentInstalledAppsEnabled", 0, 1)),
                Item("privacy-start-suggestions", Privacy, "开始菜单不显示推荐应用", "开始菜单里不再出现推荐安装的应用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338388Enabled", 0, 1),
                    User(Cdm, "SystemPaneSuggestionsEnabled", 0, 1)),
                Item("privacy-settings-ads", Privacy, "“设置”里不显示推荐内容", "“设置”应用里不再显示推荐的内容和广告。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338393Enabled", 0, 1),
                    User(Cdm, "SubscribedContent-353694Enabled", 0, 1),
                    User(Cdm, "SubscribedContent-353696Enabled", 0, 1)),
                Item("privacy-welcome", Privacy, "更新后不显示“欢迎使用”页", "大版本更新后不再弹出介绍新功能的欢迎页。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-310093Enabled", 0, 1)),
                Item("privacy-finish-setup", Privacy, "不再提示“完成设备设置”", "不再反复弹出“让我们完成设备设置”，推销微软账号、OneDrive 和 Microsoft 365。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, null)),
                Item("privacy-activity", Privacy, "关闭活动历史记录", "不记录你打开过的文件和网页，也不上传到微软。",
                    OptimizeEffect.Immediate, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null),
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null)),
                Item("privacy-web-search", Privacy, "开始菜单搜索不搜网页", "搜索只找电脑里的东西，不再显示必应网页结果，也更快。",
                    OptimizeEffect.Explorer, Win10, true,
                    User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null),
                    User(@"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null)),
                Item("privacy-telemetry", Privacy, "诊断数据只发必需的", "把发给微软的诊断数据降到最少（家庭版、专业版最低就是“必需”级别）。",
                    OptimizeEffect.Immediate, Win10, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null))
                    .With("“设置 → 隐私”里会显示“某些设置由你的组织管理”，这是正常的。"),
                Item("privacy-ceip", Privacy, "退出客户体验改善计划", "不再参加微软的客户体验改善计划（CEIP），Win7 也适用。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0, null)),
                Item("privacy-copilot", Privacy, "关闭 Copilot", "关掉 Windows 自带的 Copilot 助手入口。",
                    OptimizeEffect.Explorer, Win11, false,
                    User(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null)),

                // ---- 任务栏与开始菜单 ----
                Item("taskbar-widgets", Taskbar, "关闭小组件", "任务栏不再显示天气和资讯面板，也不在后台刷新。",
                    OptimizeEffect.Explorer, Win11, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)),
                Item("taskbar-news", Taskbar, "关闭“资讯和兴趣”", "任务栏右边不再显示天气和新闻，也不在后台刷新。",
                    OptimizeEffect.Explorer, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0, null))
                    .With(max: Win11),
                Item("taskbar-meet-now", Taskbar, "隐藏“立即开会”图标", "任务栏右下角不再显示 Skype 的“立即开会”图标。",
                    OptimizeEffect.Explorer, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "HideSCAMeetNow", 1, null))
                    .With(max: Win11),
                Item("taskbar-chat", Taskbar, "隐藏“聊天”按钮", "任务栏上不再显示 Teams 聊天按钮。",
                    OptimizeEffect.Explorer, Win11, false,
                    User(Advanced, "TaskbarMn", 0, null)),
                Item("taskbar-task-view", Taskbar, "隐藏“任务视图”按钮", "任务栏上不再显示“任务视图”按钮，用 Win+Tab 一样能打开。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(Advanced, "ShowTaskViewButton", 0, null)),
                Item("taskbar-search-icon", Taskbar, "搜索框只显示图标", "任务栏上的搜索框缩成一个放大镜图标，给程序按钮腾出地方。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1, null)),
                Item("taskbar-seconds", Taskbar, "时钟显示秒", "任务栏右下角的时间精确到秒。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(Advanced, "ShowSecondsInSystemClock", 1, null))
                    .Skip(Win11, Win11V22H2)
                    .NoteOnly("Win11 22H2 要装过 2023 年 4 月以后的累积更新才有效。", Win11V22H2, Win11V23H2),

                // ---- 资源管理器 ----
                Item("explorer-extensions", Explorer, "显示文件扩展名", "能看出文件是 .exe 还是 .jpg，更容易识破伪装成文档的病毒。",
                    OptimizeEffect.Explorer, Win7, true,
                    User(Advanced, "HideFileExt", 0, 1)),
                Item("explorer-this-pc", Explorer, "打开资源管理器时显示“此电脑”", "直接看到各个磁盘，不用先进“快速访问”或“主文件夹”。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Advanced, "LaunchTo", 1, null)),
                Item("explorer-autoplay", Explorer, "关闭自动播放", "插入 U 盘、光盘时不自动打开或运行，防 U 盘病毒。",
                    OptimizeEffect.Immediate, Win7, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1, null)),
                Item("explorer-hidden", Explorer, "显示隐藏的文件", "能看到 AppData 这类隐藏文件夹（系统保护的文件仍然隐藏）。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(Advanced, "Hidden", 1, 2)),
                Item("explorer-recent", Explorer, "快速访问不显示最近用过的文件", "别人用你的电脑时，看不到你最近打开过哪些文件和文件夹。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowRecent", 0, null),
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowFrequent", 0, null)),
                Item("explorer-full-path", Explorer, "标题栏显示完整路径", "窗口标题显示完整的文件夹路径，不只是文件夹名。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 1, null)),
                Item("explorer-shortcut-suffix", Explorer, "新建快捷方式不加“- 快捷方式”", "发送到桌面的快捷方式直接用程序名，不再带“- 快捷方式”后缀。",
                    OptimizeEffect.Explorer, Win10, false,
                    UserText(@"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate", "%s.lnk", null)),
                new OptimizeItem
                {
                    Id = "explorer-classic-menu", Category = Explorer, Title = "右键菜单恢复经典样式",
                    Description = "Win11 右键直接显示完整菜单，不用再点“显示更多选项”。",
                    Effect = OptimizeEffect.Explorer, MinVersion = Win11, Recommended = false,
                    Settings = new[]
                    {
                        new OptimizeSetting
                        {
                            Hive = RegistryHive.CurrentUser, Path = ClassicMenu + @"\InprocServer32", Kind = OptimizeValueKind.Key, DeleteKeyPath = ClassicMenu,
                        },
                    },
                },

                // ---- 视觉效果与性能 ----
                Item("perf-menu-delay", Performance, "菜单弹出更快", "鼠标停在菜单上时子菜单马上展开（默认要等 0.4 秒）。",
                    OptimizeEffect.SignOut, Win7, true,
                    UserText(@"Control Panel\Desktop", "MenuShowDelay", "100", "400")),
                Item("perf-game-dvr", Performance, "关闭游戏后台录制", "玩游戏时不再在后台录屏，减少卡顿。Win+G 的游戏栏还能用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                    User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, null)),
                Item("perf-min-animate", Performance, "关闭窗口最小化和最大化动画", "窗口直接出现和消失，老电脑上感觉更快。",
                    OptimizeEffect.SignOut, Win7, false,
                    UserText(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1")),
                Item("perf-transparency", Performance, "关闭透明效果", "任务栏、开始菜单不再半透明，省一点显卡资源。",
                    OptimizeEffect.Immediate, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1)),
                Item("perf-startup-delay", Performance, "取消启动项的延迟", "Windows 登录后默认要等几秒才运行启动项，取消后马上运行。",
                    OptimizeEffect.SignOut, Win8, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null))
                    .With("启动项多的电脑，刚登录时会更忙。"),
                Item("perf-background-apps", Performance, "禁止商店应用在后台运行", "商店应用关掉后不再在后台运行，省电省内存。",
                    OptimizeEffect.Immediate, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, null))
                    .With("闹钟、邮件这类应用关掉后就收不到通知了。", Win11),

                // ---- 系统与更新 ----
                Item("system-no-auto-reboot", SystemUpdate, "有人在用时不自动重启装更新", "更新装好后等你自己重启，不会在你做事时自动重启。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, null)),
                Item("system-delivery-optimization", SystemUpdate, "更新不再上传给别人", "关掉“传递优化”的 P2P 分享，不再占用你的上传带宽帮别人下载更新。",
                    OptimizeEffect.Immediate, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null)),
                Item("system-sticky-keys", SystemUpdate, "连按 5 次 Shift 不弹粘滞键", "打游戏、打字时不会误弹“粘滞键”窗口。",
                    OptimizeEffect.SignOut, Win7, true,
                    UserText(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510")),
                Item("system-no-driver-updates", SystemUpdate, "Windows 更新不自动装驱动", "防止 Windows 更新把正常的驱动换成不合适的版本。",
                    OptimizeEffect.Immediate, Win10, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, null))
                    .With("刚装好的系统还缺驱动时先别开，驱动要自己去官网下载。"),
                Item("system-fast-startup", SystemUpdate, "关闭快速启动", "“关机”变成真正关机，能解决开机后驱动异常、双系统读不了硬盘等问题。",
                    OptimizeEffect.Reboot, Win8, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1))
                    .With("开机会慢几秒。"),
                Item("system-long-paths", SystemUpdate, "允许超长文件路径", "允许程序使用超过 260 个字符的路径，解压很深的文件夹不再报错（要程序本身支持）。",
                    OptimizeEffect.Reboot, Win10, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0)),
                Item("system-remote-assistance", SystemUpdate, "关闭远程协助", "别人不能再通过“远程协助”邀请连接你的电脑，“快速助手”不受影响。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0, 1)),

                // ---- Edge 浏览器 ----
                Item("edge-first-run", Edge, "首次打开不弹设置向导", "第一次打开 Edge 时直接进浏览器，不再一步步引导登录和导入数据。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "HideFirstRunExperience", 1, null)),
                Item("edge-startup-boost", Edge, "开机不预先启动 Edge", "Edge 不再随开机在后台启动，开机更轻快。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "StartupBoostEnabled", 0, null)),
                Item("edge-background", Edge, "关掉 Edge 后不在后台运行", "关闭所有 Edge 窗口后，它的进程也跟着退出。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "BackgroundModeEnabled", 0, null)),
                Item("edge-recommendations", Edge, "不弹推荐和功能介绍", "Edge 不再弹出推荐功能、推广通知。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "ShowRecommendationsEnabled", 0, null)),
                Item("edge-shopping", Edge, "关闭购物助手", "购物网站上不再弹出比价和优惠券提示。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "EdgeShoppingAssistantEnabled", 0, null)),
                Item("edge-sidebar", Edge, "隐藏右侧边栏", "隐藏 Edge 右边的边栏（Copilot、工具等）。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(EdgePolicy, "HubsSidebarEnabled", 0, null)),
            };
            foreach (var item in list.Where(i => i.Category == Edge))
                item.NeedsEdge = true;
            return list;
        }

        /// <summary>适用于这个系统的优化项；没装 Edge 时不列 Edge 的项。</summary>
        public static List<OptimizeItem> For(Version os, bool hasEdge = true) =>
            All.Where(i => i.AppliesTo(os) && (hasEdge || !i.NeedsEdge)).ToList();

        /// <summary>装了 Edge（正式版）没有。</summary>
        public static bool EdgeInstalled()
        {
            foreach (var root in new[]
                     {
                         Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramW6432"),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     })
            {
                try
                {
                    if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe")))
                        return true;
                }
                catch (Exception)
                {
                }
            }
            return false;
        }
    }
}
