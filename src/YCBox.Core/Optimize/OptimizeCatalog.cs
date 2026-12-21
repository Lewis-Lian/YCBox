using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace YCBox.Core.Optimize
{
    /// <summary>
    /// 系统优化项清单。只收改注册表就能做到、改了能原样还原、确实有用的设置；
    /// 不关杀毒、防火墙、UAC、内存完整性、系统更新这类会降低安全性的东西，也不停打印、搜索这类日常要用的服务。
    /// 分两级：基础优化对绝大多数人只有好处（推荐项都在这里）；进阶优化各有取舍，一律不标推荐。
    /// 每一项都用 From(...) 写明依据：微软官方文档（组策略、Policy CSP、Edge 策略、Win32 API 文档）、
    /// 系统设置界面背后的值，或社区整理的值。社区整理的值和 Winhance 等开源工具对照过，但只核对取值，没有搬它们的清单或代码。
    /// </summary>
    public static class OptimizeCatalog
    {
        public static readonly Version Win7 = new Version(6, 1);
        public static readonly Version Win8 = new Version(6, 2);
        public static readonly Version Win10 = new Version(10, 0);
        public static readonly Version Win10V2004 = new Version(10, 0, 19041);
        public static readonly Version Win11 = new Version(10, 0, 22000);
        public static readonly Version Win11V22H2 = new Version(10, 0, 22621);
        public static readonly Version Win11V23H2 = new Version(10, 0, 22631);
        public static readonly Version Win11V24H2 = new Version(10, 0, 26100);

        public const string Privacy = "隐私与广告";
        public const string Taskbar = "任务栏";
        public const string Explorer = "资源管理器";
        public const string Performance = "视觉效果与性能";
        public const string Input = "键盘与鼠标";
        public const string SystemUpdate = "系统与更新";
        public const string Edge = "Edge 浏览器";

        // 进阶优化
        public const string Updates = "更新与驱动";
        public const string Telemetry = "隐私与遥测";
        public const string Maintenance = "系统与维护";

        /// <summary>基础优化的分类，按显示顺序。</summary>
        public static readonly IReadOnlyList<string> BasicCategories = new[] { Privacy, Taskbar, Explorer, Performance, Input, SystemUpdate, Edge };

        /// <summary>进阶优化的分类，按显示顺序。</summary>
        public static readonly IReadOnlyList<string> AdvancedCategories = new[] { Updates, Telemetry, Maintenance };

        /// <summary>全部分类。</summary>
        public static readonly IReadOnlyList<string> Categories = BasicCategories.Concat(AdvancedCategories).ToList();

        public static IReadOnlyList<string> CategoriesFor(OptimizeLevel level) => level == OptimizeLevel.Advanced ? AdvancedCategories : BasicCategories;

        /// <summary>选中某个分类时显示的一句话说明。</summary>
        public static string CategoryHint(string category)
        {
            switch (category)
            {
                case Privacy: return "关闭广告和推广，减少数据上传。";
                case Taskbar: return "精简任务栏。";
                case Explorer: return "资源管理器设置。";
                case Performance: return "减少动画和后台开销。";
                case Input: return "键盘、鼠标和辅助功能设置。";
                case SystemUpdate: return "更新和系统行为设置。";
                case Updates: return "控制更新的安装时间和内容。新装系统缺驱动时请勿修改。";
                case Telemetry: return "进一步减少诊断数据上传。";
                case Maintenance: return "启动和蓝屏相关设置。";
                case Edge: return "修改后 Edge 会显示“由你的组织管理”，属正常现象。";
                default: return null;
            }
        }

        private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string EdgePolicy = @"SOFTWARE\Policies\Microsoft\Edge";
        private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

        /// <summary>“右键菜单恢复经典样式”这一项的编号（右键菜单页要查它开没开、跳过来）。</summary>
        public const string ClassicMenuId = "explorer-classic-menu";

        /// <summary>
        /// 当前账号是否已经恢复了经典右键菜单（只看注册表，改完要重启资源管理器才生效）。
        /// 和系统优化写入的位置一致：HKCU 的 64 位视图。不是 Win11 一律 false。
        /// </summary>
        public static bool IsClassicMenuOn(Version os)
        {
            if (os == null || os < Win11)
                return false;
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                using (var key = root.OpenSubKey(ClassicMenu + @"\InprocServer32"))
                    return key != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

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

        /// <summary>
        /// 用文字存的标志位值（粘滞键、筛选键的 Flags）：只清掉 mask 这几位，用户自己开的其他功能不动。
        /// Optimized 只用来显示（Windows 默认值去掉这几位）。
        /// </summary>
        private static OptimizeSetting UserFlagsOff(string path, string name, int mask, int def) => new OptimizeSetting
        {
            Hive = RegistryHive.CurrentUser, Path = path, Name = name, Kind = OptimizeValueKind.String, FlagsOff = mask,
            Optimized = (def & ~mask).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Default = def.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        /// <summary>登录界面用的默认用户（HKEY_USERS\.DEFAULT）。</summary>
        private static OptimizeSetting LogonText(string path, string name, string value, string def) => new OptimizeSetting
        {
            Hive = RegistryHive.Users, Path = @".DEFAULT\" + path, Name = name, Kind = OptimizeValueKind.String, Optimized = value, Default = def,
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

        /// <summary>写明这一项的依据。</summary>
        private static OptimizeItem From(this OptimizeItem item, OptimizeSourceKind kind, string source)
        {
            item.SourceKind = kind;
            item.Source = source;
            return item;
        }

        private static OptimizeItem With(this OptimizeItem item, string note = null, Version max = null)
        {
            item.Note = note;
            item.MaxVersion = max;
            return item;
        }

        /// <summary>开关休眠交给 powercfg：它会马上删掉或重新生成休眠文件。</summary>
        private static OptimizeItem Hibernate(this OptimizeItem item)
        {
            item.ApplyCommand = "/hibernate off";
            item.RestoreCommand = "/hibernate on";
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
                    User(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“设置 → 隐私 → 常规 → 允许应用使用广告 ID”开关背后的值。同一功能的组策略：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy"),
                Item("privacy-tailored", Privacy, "关闭“定制体验”", "微软不再根据诊断数据给你推送提示、广告和推荐。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“设置 → 隐私 → 诊断和反馈 → 定制体验”开关背后的值。"),
                Item("privacy-tips", Privacy, "关闭 Windows 提示和建议", "不再弹出“使用 Windows 时获取提示和建议”的通知。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338389Enabled", 0, 1),
                    User(Cdm, "SoftLandingEnabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；338389 对应“通知 → 获取提示和建议”，SoftLanding 对应 Windows 提示气泡。"),
                Item("privacy-lockscreen", Privacy, "锁屏不显示趣闻和广告", "锁屏界面不再显示“趣味知识、提示”之类的推广文字。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1),
                    User(Cdm, "SubscribedContent-338387Enabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；338387 和 RotatingLockScreenOverlay 对应“锁屏界面 → 在锁屏上获取花絮、提示等”。"),
                Item("privacy-silent-install", Privacy, "禁止自动安装推广应用", "Windows 不再悄悄装上推广的游戏和应用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SilentInstalledAppsEnabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；SilentInstalledAppsEnabled 控制自动安装推广应用。"),
                Item("privacy-start-suggestions", Privacy, "开始菜单不显示推荐应用", "开始菜单里不再出现推荐安装的应用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338388Enabled", 0, 1),
                    User(Cdm, "SystemPaneSuggestionsEnabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；338388 和 SystemPaneSuggestions 对应 Win10“开始 → 偶尔在开始菜单中显示建议”。"),
                Item("privacy-settings-ads", Privacy, "“设置”里不显示推荐内容", "“设置”应用里不再显示推荐的内容和广告。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-338393Enabled", 0, 1),
                    User(Cdm, "SubscribedContent-353694Enabled", 0, 1),
                    User(Cdm, "SubscribedContent-353696Enabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；338393、353694、353696 对应“隐私 → 常规 → 在设置应用中显示建议的内容”。"),
                Item("privacy-welcome", Privacy, "更新后不显示“欢迎使用”页", "大版本更新后不再弹出介绍新功能的欢迎页。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Cdm, "SubscribedContent-310093Enabled", 0, 1))
                    .From(OptimizeSourceKind.Community, "ContentDeliveryManager 下的值微软没有公开说明，编号含义是社区对照“设置”开关整理的（Winhance 等开源工具用的是同一批值）；310093 对应“通知 → 更新后显示 Windows 欢迎体验”。"),
                Item("privacy-feedback", Privacy, "不再弹出反馈请求", "不再时不时弹出“你对 Windows 满意吗”之类的反馈问卷。",
                    OptimizeEffect.Immediate, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1, null),
                    User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, null))
                    .With("“设置 → 隐私”里会显示“某些设置由你的组织管理”，这是正常的。")
                    .From(OptimizeSourceKind.Official, "Policy CSP - Experience/DoNotShowFeedbackNotifications；NumberOfSIUFInPeriod 是“设置 → 诊断和反馈 → 反馈频率”选“从不”时写的值：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-experience"),
                Item("privacy-search-highlights", Privacy, "搜索框不显示“搜索要点”", "搜索框和搜索页不再显示每日热点、节日图案这类必应推送的内容。",
                    OptimizeEffect.Explorer, Win10V2004, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 隐私和安全性 → 搜索权限 → 显示搜索要点”开关背后的值；搜索要点从 Win10 2004 起才有。"),
                Item("privacy-start-iris", Privacy, "开始菜单不推荐提示和新应用", "Win11 开始菜单的“推荐”区不再出现提示、推广应用。",
                    OptimizeEffect.Explorer, Win11V22H2, true,
                    User(Advanced, "Start_IrisRecommendations", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 个性化 → 开始 → 显示有关提示、快捷方式、新应用等的建议”开关背后的值。"),
                Item("privacy-start-account", Privacy, "开始菜单不提示微软账户", "开始菜单里不再提示“登录微软账户”“备份你的文件”这类账户通知。",
                    OptimizeEffect.Explorer, Win11V23H2, true,
                    User(Advanced, "Start_AccountNotifications", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 个性化 → 开始 → 显示与帐户相关的通知”开关背后的值。"),
                Item("privacy-finish-setup", Privacy, "不再提示“完成设备设置”", "不再反复弹出“让我们完成设备设置”，推销微软账号、OneDrive 和 Microsoft 365。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 系统 → 通知 → 建议我可以完成设备设置的方式”开关背后的值（社区对照整理）。"),
                Item("privacy-activity", Privacy, "关闭活动历史记录", "不记录你打开过的文件和网页，也不上传到微软。",
                    OptimizeEffect.Immediate, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null),
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null))
                    .From(OptimizeSourceKind.Official, "Policy CSP - Privacy/PublishUserActivities、UploadUserActivities：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy"),
                Item("privacy-web-search", Privacy, "开始菜单搜索不搜网页", "搜索只找电脑里的东西，不再显示必应网页结果，也更快。",
                    OptimizeEffect.Explorer, Win10, true,
                    User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null),
                    User(@"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null))
                    .From(OptimizeSourceKind.Community, "DisableSearchBoxSuggestions 是当前用户的组策略值，Win10 2004 起会去掉开始菜单搜索里的网页结果（社区验证，有用户反映个别 Win11 版本无效）；BingSearchEnabled 是 Win10 搜索设置背后的值。"),
                Item("privacy-telemetry", Telemetry, "诊断数据只发必需的", "把发给微软的诊断数据降到最少（家庭版、专业版最低就是“必需”级别）。",
                    OptimizeEffect.Immediate, Win10, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null))
                    .With("“设置 → 隐私”里会显示“某些设置由你的组织管理”，这是正常的。")
                    .From(OptimizeSourceKind.Official, "Policy CSP - System/AllowTelemetry（家庭版、专业版设 0 按“必需”级别处理）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-system"),
                Item("telemetry-service", Telemetry, "停用“已连接用户体验和遥测”服务", "这个服务负责把诊断数据发给微软，停用后基本不再上传。",
                    OptimizeEffect.Reboot, Win10, false,
                    Machine(@"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", 4, 2))
                    .With("“设置 → 诊断和反馈”里的部分选项会失效；用 Windows 预览体验计划的电脑别开。")
                    .From(OptimizeSourceKind.Settings, "“服务”管理器里 Connected User Experiences and Telemetry（DiagTrack）的启动类型（2 自动，4 禁用）。"),
                Item("telemetry-error-reporting", Telemetry, "关闭 Windows 错误报告", "程序崩溃后不再收集崩溃信息、发给微软。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, null))
                    .With("以后排查程序崩溃时会少一份记录。")
                    .From(OptimizeSourceKind.Official, "组策略“禁用 Windows 错误报告”：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-windowserrorreporting"),
                Item("telemetry-app", Telemetry, "关闭应用程序遥测", "不再收集“哪些程序用过、怎么用的”这类兼容性数据。",
                    OptimizeEffect.Reboot, Win7, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\AppCompat", "AITEnable", 0, null))
                    .From(OptimizeSourceKind.Official, "组策略“关闭应用程序遥测”（Policy CSP - ADMX_AppCompat）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-appcompat"),
                Item("privacy-ceip", Privacy, "退出客户体验改善计划", "不再参加微软的客户体验改善计划（CEIP），Win7 也适用。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0, null))
                    .From(OptimizeSourceKind.Official, "组策略“关闭 Windows 客户体验改善计划”，策略值写在 Policies\\Microsoft\\SQMClient\\Windows\\CEIPEnable：https://learn.microsoft.com/windows/win32/devnotes/ceipenable"),
                Item("privacy-copilot", Privacy, "关闭 Copilot 侧边栏", "关掉任务栏上的 Copilot 按钮和侧边栏。",
                    OptimizeEffect.Explorer, Win11V22H2, false,
                    User(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null))
                    .With("新版 Copilot 是单独的应用，不受这项影响，可以在“软件卸载 → Windows 应用”里卸载。", Win11V24H2)
                    .From(OptimizeSourceKind.Official, "Policy CSP - WindowsAI/TurnOffWindowsCopilot（微软已标为弃用，对新版 Copilot 应用无效）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-windowsai"),

                // ---- 任务栏与开始菜单 ----
                Item("taskbar-widgets", Taskbar, "关闭小组件", "任务栏不再显示天气和资讯面板，也不在后台刷新。",
                    OptimizeEffect.Explorer, Win11, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null))
                    .From(OptimizeSourceKind.Official, "Policy CSP - NewsAndInterests/AllowNewsAndInterests（组策略“允许小组件”）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-newsandinterests"),
                Item("taskbar-news", Taskbar, "关闭“资讯和兴趣”", "任务栏右边不再显示天气和新闻，也不在后台刷新。",
                    OptimizeEffect.Explorer, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0, null))
                    .With(max: Win11)
                    .From(OptimizeSourceKind.Official, "Policy CSP - Feeds/FeedsEnabled（组策略“在任务栏上启用资讯和兴趣”）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-feeds"),
                Item("taskbar-meet-now", Taskbar, "隐藏“立即开会”图标", "任务栏右下角不再显示 Skype 的“立即开会”图标。",
                    OptimizeEffect.Explorer, Win10, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "HideSCAMeetNow", 1, null))
                    .With(max: Win11)
                    .From(OptimizeSourceKind.Official, "组策略“删除‘立即开会’图标”（用户配置 → 管理模板 → “开始”菜单和任务栏）对应的值。"),
                Item("taskbar-chat", Taskbar, "隐藏“聊天”按钮", "任务栏上不再显示 Teams 聊天按钮。",
                    OptimizeEffect.Explorer, Win11, false,
                    User(Advanced, "TaskbarMn", 0, null))
                    .With(max: Win11V23H2)
                    .From(OptimizeSourceKind.Settings, "“设置 → 个性化 → 任务栏 → 聊天”开关背后的值；微软的说明：https://learn.microsoft.com/troubleshoot/windows-client/application-management/managing-teams-chat-icon-windows-11"),
                Item("taskbar-task-view", Taskbar, "隐藏“任务视图”按钮", "任务栏上不再显示“任务视图”按钮，用 Win+Tab 一样能打开。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(Advanced, "ShowTaskViewButton", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 个性化 → 任务栏 → 任务视图”开关背后的值。"),
                Item("taskbar-search-icon", Taskbar, "搜索框只显示图标", "任务栏上的搜索框缩成一个放大镜图标，给程序按钮腾出地方。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1, null))
                    .From(OptimizeSourceKind.Settings, "任务栏搜索显示方式背后的值（0 隐藏、1 只显示图标、2 搜索框）。"),
                Item("taskbar-seconds", Taskbar, "时钟显示秒", "任务栏右下角的时间精确到秒。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(Advanced, "ShowSecondsInSystemClock", 1, null))
                    .Skip(Win11, Win11V22H2)
                    .NoteOnly("Win11 22H2 要装过 2023 年 5 月以后的更新（版本 22621.1928 起）才有效。", Win11V22H2, Win11V23H2)
                    .From(OptimizeSourceKind.Settings, "“任务栏行为 → 在系统托盘时钟中显示秒数”背后的值；Win10 用同一个值（社区验证）。"),
                Item("taskbar-end-task", Taskbar, "任务栏右键可以“结束任务”", "程序卡死时，在任务栏上右键它就能直接结束，不用打开任务管理器。",
                    OptimizeEffect.Immediate, Win11V23H2, false,
                    User(Advanced + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 系统 → 开发者选项 → 结束任务”开关背后的值。"),
                Item("taskbar-combine-when-full", Taskbar, "任务栏占满时才合并按钮", "每个窗口单独一个按钮、显示标题，任务栏放不下了才合并，切换窗口更直观。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(Advanced, "TaskbarGlomLevel", 1, null))
                    .Skip(Win11, Win11V23H2)
                    .From(OptimizeSourceKind.Settings, "“任务栏设置 → 合并任务栏按钮 → 任务栏已满时”背后的值（0 始终合并，1 占满时，2 从不）；Win11 23H2 以前没有这个选项，不显示。"),
                Item("taskbar-all-tray-icons", Taskbar, "通知区域显示所有图标", "右下角的程序图标全部显示出来，不再折叠到小箭头里。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "EnableAutoTray", 0, null))
                    .With(max: Win11)
                    .From(OptimizeSourceKind.Settings, "“通知区域图标 → 始终在任务栏上显示所有图标和通知”背后的值（Win11 已经没有这个选项）。"),

                // ---- 资源管理器 ----
                Item("explorer-extensions", Explorer, "显示文件扩展名", "能看出文件是 .exe 还是 .jpg，更容易识破伪装成文档的病毒。",
                    OptimizeEffect.Explorer, Win7, true,
                    User(Advanced, "HideFileExt", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 查看 → 隐藏已知文件类型的扩展名”背后的值。"),
                Item("explorer-this-pc", Explorer, "打开资源管理器时显示“此电脑”", "直接看到各个磁盘，不用先进“快速访问”或“主文件夹”。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(Advanced, "LaunchTo", 1, null))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 打开文件资源管理器时打开”背后的值（1 = 此电脑）。"),
                Item("explorer-autoplay", Explorer, "关闭自动播放", "插入 U 盘、光盘时不自动打开或运行，防 U 盘病毒。",
                    OptimizeEffect.Immediate, Win7, true,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 设备 → 自动播放 → 在所有媒体和设备上使用自动播放”背后的值，Win7 的控制面板里也是它。"),
                Item("explorer-hidden", Explorer, "显示隐藏的文件", "能看到 AppData 这类隐藏文件夹（系统保护的文件仍然隐藏）。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(Advanced, "Hidden", 1, 2))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 查看 → 隐藏文件和文件夹”背后的值（1 显示，2 不显示）。"),
                Item("explorer-recent", Explorer, "快速访问不显示最近用过的文件", "别人用你的电脑时，看不到你最近打开过哪些文件和文件夹。",
                    OptimizeEffect.Explorer, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowRecent", 0, null),
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowFrequent", 0, null))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 常规 → 隐私”里两个复选框背后的值。"),
                Item("explorer-full-path", Explorer, "标题栏显示完整路径", "窗口标题显示完整的文件夹路径，不只是文件夹名。",
                    OptimizeEffect.Explorer, Win8, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 1, null))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 查看 → 在标题栏中显示完整路径”背后的值。"),
                Item("explorer-sync-ads", Explorer, "资源管理器不显示 OneDrive 等推广", "资源管理器顶部不再弹出 OneDrive、Microsoft 365 的推广横幅。",
                    OptimizeEffect.Explorer, Win10, true,
                    User(Advanced, "ShowSyncProviderNotifications", 0, null))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 查看 → 显示同步提供程序通知”背后的值。"),
                Item("explorer-office-files", Explorer, "主页不显示 Office.com 的云文件", "资源管理器主页只显示本机的最近文件，不再混进网上的 Office 文档。",
                    OptimizeEffect.Explorer, Win11, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowCloudFilesInQuickAccess", 0, null))
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 常规 → 隐私 → 显示来自 Office.com 的文件”背后的值。"),
                Item("explorer-shortcut-suffix", Explorer, "新建快捷方式不加“- 快捷方式”", "发送到桌面的快捷方式直接用程序名，不再带“- 快捷方式”后缀。",
                    OptimizeEffect.Explorer, Win10, false,
                    UserText(@"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate", "%s.lnk", null))
                    .NoteOnly("部分 Win11 新版本上可能不生效。", Win11, null)
                    .From(OptimizeSourceKind.Community, "社区整理的命名模板（默认是“%s - 快捷方式.lnk”）；有用户反映 2024 年 10 月以后的部分 Win11 更新上不生效。"),
                new OptimizeItem
                {
                    Id = ClassicMenuId, Category = Explorer, Title = "右键菜单恢复经典样式",
                    Description = "Win11 右键直接显示完整菜单（和 Win10 一样），不用再点“显示更多选项”。还原后回到 Win11 新菜单。",
                    Effect = OptimizeEffect.Explorer, MinVersion = Win11, Recommended = true,
                    Settings = new[]
                    {
                        new OptimizeSetting
                        {
                            Hive = RegistryHive.CurrentUser, Path = ClassicMenu + @"\InprocServer32", Kind = OptimizeValueKind.Key, DeleteKeyPath = ClassicMenu,
                        },
                    },
                }
                    .From(OptimizeSourceKind.Community, "社区发现的方法：给 Win11 新右键菜单的组件注册一个空的 InprocServer32，让它加载失败、退回经典菜单。微软没有正式支持。"),

                // ---- 视觉效果与性能 ----
                Item("perf-menu-delay", Performance, "菜单弹出更快", "鼠标停在菜单上时子菜单马上展开（默认要等 0.4 秒）。",
                    OptimizeEffect.SignOut, Win7, true,
                    UserText(@"Control Panel\Desktop", "MenuShowDelay", "100", "400"))
                    .From(OptimizeSourceKind.Official, "SystemParametersInfo 的 SPI_SETMENUSHOWDELAY（默认 400 毫秒）：https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfow"),
                Item("perf-game-dvr", Performance, "关闭游戏后台录制", "玩游戏时不再在后台录屏，减少卡顿。Win+G 的游戏栏还能用。",
                    OptimizeEffect.Immediate, Win10, true,
                    User(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                    User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, null))
                    .From(OptimizeSourceKind.Settings, "“设置 → 游戏 → 摄像（屏幕截图）→ 在玩游戏时在后台录制”开关背后的值。"),
                Item("perf-min-animate", Performance, "关闭窗口最小化和最大化动画", "窗口直接出现和消失，老电脑上感觉更快。",
                    OptimizeEffect.SignOut, Win7, false,
                    UserText(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"))
                    .From(OptimizeSourceKind.Official, "SystemParametersInfo 的 SPI_SETANIMATION（ANIMATIONINFO.iMinAnimate），即“性能选项 → 在最大化和最小化时显示窗口动画”：https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfow"),
                Item("perf-transparency", Performance, "关闭透明效果", "任务栏、开始菜单不再半透明，省一点显卡资源。",
                    OptimizeEffect.Immediate, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“设置 → 个性化 → 颜色 → 透明效果”开关背后的值。"),
                Item("perf-aero-peek", Performance, "关闭“速览桌面”", "鼠标停在任务栏最右端时，窗口不再变透明，避免误碰。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(@"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“性能选项 → 启用速览”和任务栏“速览桌面”开关背后的值。"),
                Item("perf-startup-delay", Maintenance, "取消启动项的延迟", "Windows 登录后默认要等几秒才运行启动项，取消后马上运行。",
                    OptimizeEffect.SignOut, Win8, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null))
                    .With("启动项多的电脑，刚登录时会更忙。")
                    .From(OptimizeSourceKind.Community, "社区整理的值（Win8 起登录后会先等一会儿再运行启动项），Winhance 等开源工具也用它。"),
                Item("perf-background-apps", Maintenance, "禁止商店应用在后台运行", "商店应用关掉后不再在后台运行，省电省内存。",
                    OptimizeEffect.Immediate, Win10, false,
                    User(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, null))
                    .With("闹钟、邮件这类应用关掉后就收不到通知了。", Win11)
                    .From(OptimizeSourceKind.Settings, "Win10“设置 → 隐私 → 后台应用 → 允许应用在后台运行”开关背后的值。"),

                // ---- 系统与更新 ----
                Item("system-no-auto-reboot", Updates, "有人在用时不自动重启装更新", "更新装好后等你自己重启，不会在你做事时自动重启。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, null))
                    .NoteOnly("微软说明这条旧策略不一定完全按描述生效，Win11 上可能被更新期限策略覆盖。", Win10, null)
                    .From(OptimizeSourceKind.Official, "组策略“对于有已登录用户的计算机，计划的自动更新安装不执行重启”；微软说明它不一定完全按描述工作，在 Win11 上属于旧策略：https://learn.microsoft.com/windows/deployment/update/waas-restart"),
                Item("system-delivery-optimization", SystemUpdate, "更新不再上传给别人", "关掉“传递优化”的 P2P 分享，不再占用你的上传带宽帮别人下载更新。",
                    OptimizeEffect.Immediate, Win10, true,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null))
                    .From(OptimizeSourceKind.Official, "传递优化策略 DODownloadMode = 0（仅 HTTP，不与其他电脑互传）：https://learn.microsoft.com/windows/deployment/do/waas-delivery-optimization-reference"),
                Item("system-sticky-keys", Input, "连按 5 次 Shift 不弹粘滞键", "打游戏、打字时不会误弹“粘滞键”窗口。",
                    OptimizeEffect.SignOut, Win7, true,
                    UserFlagsOff(@"Control Panel\Accessibility\StickyKeys", "Flags", 0x4, 510))
                    .From(OptimizeSourceKind.Official, "STICKYKEYS 结构：只清掉 SKF_HOTKEYACTIVE（0x4）这一位（默认 510 → 506），用户自己开着的粘滞键等其他设置不变：https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-stickykeys"),
                Item("input-filter-keys", Input, "按住右 Shift 8 秒不弹筛选键", "打游戏时长按 Shift 不会突然弹出“筛选键”窗口、让键盘变迟钝。",
                    OptimizeEffect.SignOut, Win7, true,
                    UserFlagsOff(@"Control Panel\Accessibility\Keyboard Response", "Flags", 0x4, 126))
                    .From(OptimizeSourceKind.Official, "FILTERKEYS 结构：只清掉 FKF_HOTKEYACTIVE（0x4）这一位（默认 126 → 122），用户自己开着的筛选键等其他设置不变：https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-filterkeys"),
                Item("input-numlock", Input, "开机自动打开数字小键盘", "登录界面和桌面上 NumLock 默认是开的，输密码时直接用小键盘。",
                    OptimizeEffect.SignOut, Win7, false,
                    UserText(@"Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "0"),
                    LogonText(@"Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "0"))
                    .With("没有独立小键盘、字母键兼做数字键的老笔记本别开，否则打出来的是数字。")
                    .From(OptimizeSourceKind.Community, "InitialKeyboardIndicators = 2 表示开机时打开 NumLock，登录界面读 HKEY_USERS\\.DEFAULT，桌面读当前用户；Windows 默认值随版本不同，还原时按备份写回。"),
                Item("input-mouse-accel", Input, "关闭“提高指针精确度”", "鼠标移动距离只看手移多远、不看移多快，打枪类游戏瞄准更稳。",
                    OptimizeEffect.SignOut, Win7, false,
                    UserText(@"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                    UserText(@"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                    UserText(@"Control Panel\Mouse", "MouseThreshold2", "0", "10"))
                    .With("办公时小幅度移动会觉得鼠标慢一点，可以在鼠标设置里把指针速度调高。")
                    .From(OptimizeSourceKind.Settings, "“鼠标属性 → 指针选项 → 提高指针精确度”复选框背后的三个值（默认 1、6、10）。"),
                Item("system-no-driver-updates", Updates, "Windows 更新不自动装驱动", "防止 Windows 更新把正常的驱动换成不合适的版本。",
                    OptimizeEffect.Immediate, Win10, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, null))
                    .With("刚装好的系统还缺驱动时先别开，驱动要自己去官网下载。")
                    .From(OptimizeSourceKind.Official, "Policy CSP - Update/ExcludeWUDriversInQualityUpdate：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-update"),
                Item("update-no-mrt", Updates, "更新不再附带恶意软件删除工具", "Windows 更新不再每月下载并运行“恶意软件删除工具”（MRT）扫描。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\MRT", "DontOfferThroughWUAU", 1, null))
                    .With("MRT 只能查杀少数常见病毒。确定装着正常工作的杀毒软件（含 Windows 安全中心）再关。")
                    .From(OptimizeSourceKind.Community, "社区整理的策略值（Winaero 等），微软没有单独的文档页；Win10/11 上实测设了以后更新不再提供 MRT。"),
                Item("system-fast-startup", Maintenance, "关闭快速启动", "“关机”变成真正关机，能解决开机后驱动异常、双系统读不了硬盘等问题。",
                    OptimizeEffect.Reboot, Win8, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1))
                    .With("开机会慢几秒。")
                    .From(OptimizeSourceKind.Settings, "“控制面板 → 电源选项 → 启用快速启动”背后的值。"),
                Item("system-hibernate-off", Maintenance, "关闭休眠", "删掉 C 盘根目录的休眠文件 hiberfil.sys，一般有几 GB（和内存差不多大）。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 0, 1))
                    .Hibernate()
                    .With("关闭后不能休眠，开始菜单里没有“休眠”，快速启动也一起失效。笔记本合盖改成睡眠，不影响使用。还原后休眠文件会重新生成。")
                    .From(OptimizeSourceKind.Official, "微软文档 powercfg /hibernate：https://learn.microsoft.com/windows-hardware/design/device-experiences/powercfg-command-line-options"),
                Item("system-no-pca", Maintenance, "关闭“程序兼容性助手”", "装完或运行老程序后，不再弹出“这个程序可能没有正确安装”的提示。",
                    OptimizeEffect.Reboot, Win7, false,
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\AppCompat", "DisablePCA", 1, null))
                    .With("老程序真有兼容问题时，Windows 不会再提示用兼容模式重试。")
                    .From(OptimizeSourceKind.Official, "组策略“关闭程序兼容性助手”（Policy CSP - ADMX_pca）：https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-pca"),
                Item("system-crash-no-reboot", Maintenance, "蓝屏后不自动重启", "蓝屏时停在蓝屏界面，能看清、拍下错误代码，再自己重启。",
                    OptimizeEffect.Reboot, Win7, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\CrashControl", "AutoReboot", 0, 1))
                    .With("没人看着的电脑（挂机下载、当服务器用）蓝屏后不会自己重启。")
                    .From(OptimizeSourceKind.Official, "“系统属性 → 高级 → 启动和故障恢复 → 自动重新启动”，微软文档：https://learn.microsoft.com/troubleshoot/windows-client/performance/configure-system-failure-and-recovery-options"),
                Item("system-separate-explorer", Maintenance, "文件夹窗口单独运行", "某个文件夹窗口卡死或崩溃时，不会连任务栏和桌面一起没反应。",
                    OptimizeEffect.Explorer, Win7, false,
                    User(Advanced, "SeparateProcess", 1, 0))
                    .With("会多占一点内存。")
                    .From(OptimizeSourceKind.Settings, "“文件夹选项 → 查看 → 在单独的进程中打开文件夹窗口”背后的值。"),
                Item("system-long-paths", SystemUpdate, "允许超长文件路径", "允许程序使用超过 260 个字符的路径，解压很深的文件夹不再报错（要程序本身支持）。",
                    OptimizeEffect.Reboot, Win10, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0))
                    .From(OptimizeSourceKind.Official, "微软文档“最大路径长度限制”里的 LongPathsEnabled：https://learn.microsoft.com/windows/win32/fileio/maximum-file-path-limitation"),
                Item("system-remote-assistance", SystemUpdate, "关闭远程协助", "别人不能再通过“远程协助”邀请连接你的电脑，“快速助手”不受影响。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0, 1))
                    .From(OptimizeSourceKind.Settings, "“系统属性 → 远程 → 允许远程协助连接这台计算机”背后的值。"),

                // ---- Edge 浏览器 ----
                Item("edge-first-run", Edge, "首次打开不弹设置向导", "第一次打开 Edge 时直接进浏览器，不再一步步引导登录和导入数据。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "HideFirstRunExperience", 1, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 HideFirstRunExperience：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/hidefirstrunexperience"),
                Item("edge-startup-boost", Edge, "开机不预先启动 Edge", "Edge 不再随开机在后台启动，开机更轻快。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "StartupBoostEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 StartupBoostEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/startupboostenabled"),
                Item("edge-background", Edge, "关掉 Edge 后不在后台运行", "关闭所有 Edge 窗口后，它的进程也跟着退出。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "BackgroundModeEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 BackgroundModeEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/backgroundmodeenabled"),
                Item("edge-recommendations", Edge, "不弹推荐和功能介绍", "Edge 不再弹出推荐功能、推广通知。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "ShowRecommendationsEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 ShowRecommendationsEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/showrecommendationsenabled"),
                Item("edge-shopping", Edge, "关闭购物助手", "购物网站上不再弹出比价和优惠券提示。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "EdgeShoppingAssistantEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 EdgeShoppingAssistantEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/edgeshoppingassistantenabled"),
                Item("edge-newtab-content", Edge, "新标签页不显示资讯", "新标签页不再显示新闻、广告，只留搜索框和常用网站。",
                    OptimizeEffect.Immediate, Win7, true,
                    Machine(EdgePolicy, "NewTabPageContentEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 NewTabPageContentEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/newtabpagecontentenabled"),
                Item("edge-sidebar", Edge, "隐藏右侧边栏", "隐藏 Edge 右边的边栏（Copilot、工具等）。",
                    OptimizeEffect.Immediate, Win7, false,
                    Machine(EdgePolicy, "HubsSidebarEnabled", 0, null))
                    .From(OptimizeSourceKind.Official, "Edge 策略 HubsSidebarEnabled：https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/hubssidebarenabled"),
            };
            foreach (var item in list)
            {
                item.NeedsEdge = item.Category == Edge;
                item.Level = AdvancedCategories.Contains(item.Category) ? OptimizeLevel.Advanced : OptimizeLevel.Basic;
            }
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
