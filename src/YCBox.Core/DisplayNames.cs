using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FluentCleaner.Models;
using FluentCleaner.Services;

namespace YCBox.Core
{
    /// <summary>
    /// 把 Winapp2 的英文规则名、分类名、风险提示翻译成中文。
    /// 顺序：精确翻译 → 按“品牌 + 标准后缀”拆分翻译 → 兜底“{软件名} 缓存与记录”。
    /// 规则库在线更新后出现的新规则也能走后两步，不会显示成英文。
    /// </summary>
    public static class DisplayNames
    {
        private const string FallbackSuffix = "缓存与记录";

        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Windows"] = "Windows 系统",
            ["Storage (by Windows)"] = "Windows 磁盘清理",
            ["Applications"] = "应用程序",
            ["Internet"] = "网络与通讯",
            ["Multimedia"] = "多媒体",
            ["Utilities"] = "实用工具",
            ["Games"] = "游戏",
            ["Microsoft Store"] = "应用商店",
            ["Other Applications"] = "其他应用",
            ["Developer Tools"] = "开发工具",
            ["AI"] = "AI 工具",
            ["Google Chrome"] = "Chrome 浏览器",
            ["Microsoft Edge"] = "Edge 浏览器",
            ["Mozilla Firefox"] = "Firefox 浏览器",
            ["Opera"] = "Opera 浏览器",
            ["Opera GX"] = "Opera GX 浏览器",
            ["Safari"] = "Safari 浏览器",
            ["Vivaldi"] = "Vivaldi 浏览器",
            ["Brave"] = "Brave 浏览器",
            ["Arc"] = "Arc 浏览器",
            ["Thunderbird"] = "Thunderbird 邮件",
            ["Spotify"] = "Spotify 音乐",
            ["SeaMonkey Internet Suite"] = "SeaMonkey 浏览器套件",
        };

        /// <summary>这些 LangSecRef 分类里的规则都是“浏览器名 + 标准后缀”。</summary>
        private static readonly HashSet<int> BrowserLangSecRefs = new HashSet<int>
        {
            3006, 3026, 3027, 3028, 3029, 3030, 3032, 3033, 3034, 3035, 3037, 3038, 3039, 3043, 3044,
        };

        // 品牌名：整段前缀匹配
        private static readonly Dictionary<string, string> Brands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Google Chrome"] = "Chrome",
            ["Microsoft Edge"] = "Edge",
            ["Mozilla Firefox"] = "Firefox",
            ["QQBrowser"] = "QQ 浏览器",
            ["Tencent QQBrowser"] = "QQ 浏览器",
            ["Tencent WeChat"] = "微信",
            ["Tencent WeChat Work"] = "企业微信",
            ["WeChat"] = "微信",
            ["Tencent QQ"] = "QQ",
            ["Kingsoft Office"] = "WPS Office",
            ["Microsoft PowerToys"] = "PowerToys",
        };

        // 浏览器规则的标准后缀。浏览器分类里只显示后缀，更短。
        private static readonly Dictionary<string, string> BrowserSuffixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Autofill Data & Search Engine Preferences"] = "自动填充与搜索引擎设置",
            ["Autoplay Preferences"] = "自动播放设置",
            ["Bookmark Backups"] = "书签备份",
            ["Bookmark Favicons"] = "书签图标",
            ["Caches"] = "缓存",
            ["Default App Handlers"] = "默认应用关联",
            ["Download History"] = "下载记录",
            ["DRM Data"] = "DRM 版权数据",
            ["Extension Cookies"] = "扩展 Cookie",
            ["Pinned Tabs"] = "固定的标签页",
            ["Privacy Sandbox"] = "隐私沙盒数据",
            ["Progressive Web Apps"] = "网页应用（PWA）",
            ["Saved Usernames & Passwords"] = "保存的账号和密码",
            ["Security & Threat Detection"] = "安全与威胁检测数据",
            ["Shopping Insights"] = "购物助手数据",
            ["Storage Quota Manager"] = "网站存储配额",
            ["Sync Data"] = "同步数据",
            ["Telemetry"] = "遥测数据",
            ["Web Browsing Cookies"] = "网站 Cookie",
            ["Web Browsing History"] = "浏览记录",
            ["Web Browsing History Backups"] = "浏览记录备份",
            ["Web Browsing Session"] = "上次打开的标签页",
            ["Web Browsing Session Backups"] = "标签页会话备份",
            ["Web Storage"] = "网站本地存储",
            ["PDF Restore Data"] = "PDF 恢复数据",
            ["Autocomplete History"] = "表单自动完成记录",
            ["Autofill Data"] = "自动填充数据",
            ["Synced Tabs"] = "已同步的标签页",
            ["Website Permissions"] = "网站权限",
        };

        // 其他软件常见的后缀
        private static readonly Dictionary<string, string> GeneralSuffixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cache"] = "缓存",
            ["Caches"] = "缓存",
            ["Shader Cache"] = "着色器缓存",
            ["Download Cache"] = "下载缓存",
            ["Binary Cache"] = "二进制缓存",
            ["Build Cache"] = "编译缓存",
            ["Package Cache"] = "安装包缓存",
            ["Typings Cache"] = "类型定义缓存",
            ["Logs"] = "日志",
            ["Log Files"] = "日志",
            ["Chat Logs"] = "聊天记录",
            ["Chat History"] = "聊天记录",
            ["Chat/File History"] = "聊天与文件记录",
            ["File History"] = "文件历史版本",
            ["Temporary Files"] = "临时文件",
            ["Temp Files"] = "临时文件",
            ["Junk Files"] = "垃圾文件",
            ["Unsaved Files"] = "未保存的文件",
            ["Installation Files"] = "安装文件",
            ["Setup Files"] = "安装文件",
            ["Update Files"] = "更新文件",
            ["Installers"] = "安装包",
            ["Backups"] = "备份",
            ["AutoBackups"] = "自动备份",
            ["Session"] = "会话记录",
            ["Sessions"] = "会话记录",
            ["Snapshots"] = "快照",
            ["Shell Snapshots"] = "终端环境快照",
            ["Downloaded Songs"] = "已下载的歌曲",
            ["Crash Reports"] = "崩溃报告",
            ["Crash Dumps"] = "崩溃转储",
            ["Thumbnails"] = "缩略图",
            ["Recent Files"] = "最近使用的文件",
            ["Packages"] = "包",
        };

        // Windows 自带组件：精确翻译。值为 null 结尾的条目会自动补“缓存与记录”。
        private static readonly Dictionary<string, string> WindowsData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft DirectX Shader Cache"] = "DirectX 着色器缓存",
            ["System Driver Installation Files"] = "驱动安装文件",
            ["Windows Activity History"] = "活动历史记录",
            ["Windows AutoPlay Devices"] = "自动播放设备记录",
            ["Windows CD Burning Queue"] = "光盘刻录队列",
            ["Windows Credential Manager Saved Credentials"] = "凭据管理器中保存的凭据",
            ["Windows Error Reporting"] = "Windows 错误报告",
            ["Windows Event Logs"] = "Windows 事件日志",
            ["Windows Font Cache"] = "字体缓存",
            ["Windows Game Statistics"] = "游戏统计数据",
            ["Windows Logs"] = "Windows 日志",
            ["Windows Power Efficiency Diagnostics"] = "电源效率诊断报告",
            ["Windows Recent Documents"] = "最近使用的文档记录",
            ["Windows Recent Wallpaper Locations"] = "最近使用的壁纸记录",
            ["Windows Recycle Bin"] = "回收站",
            ["Windows Remote Desktop Saved Connections"] = "远程桌面连接记录",
            ["Windows Shell - Folder/Dialog Box View Settings"] = "文件夹与对话框视图设置",
            ["Windows Shell - Theme Colors History"] = "主题颜色历史",
            ["Windows Temporary Files"] = "Windows 临时文件",
            ["Windows Recall Snapshots"] = "Recall 快照",
            ["Spotify"] = "Spotify 缓存",
        };

        private static readonly Dictionary<string, string> WindowsProducts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".NET Framework"] = ".NET Framework",
            [".NET Platform"] = ".NET 平台",
            ["Cortana"] = "Cortana 小娜",
            ["Microsoft Copilot"] = "Copilot",
            ["Microsoft Diagnostics and Recovery Toolkit"] = "诊断和恢复工具包",
            ["Microsoft DirectX"] = "DirectX",
            ["Microsoft HTML Help"] = "HTML 帮助",
            ["Microsoft Management Console"] = "管理控制台（MMC）",
            ["Microsoft News"] = "微软资讯",
            ["Microsoft PlayReady"] = "PlayReady",
            ["Microsoft Robocopy GUI"] = "Robocopy GUI",
            ["Microsoft Sticky Notes"] = "便笺",
            ["Microsoft Store"] = "应用商店",
            ["Microsoft Tips"] = "使用技巧",
            ["Microsoft Web Platform Installer"] = "Web 平台安装程序",
            ["Universal Windows Platform"] = "UWP 应用",
            ["Windows Calculator"] = "计算器",
            ["Windows Camera"] = "相机",
            ["Windows Clock"] = "时钟",
            ["Windows Cryptographic Services"] = "加密服务",
            ["Windows Device Manager"] = "设备管理器",
            ["Windows Event Viewer"] = "事件查看器",
            ["Windows Feedback Hub"] = "反馈中心",
            ["Windows Get Help"] = "获取帮助",
            ["Windows Image Acquisition"] = "图像采集服务",
            ["Windows Installer"] = "Windows Installer",
            ["Windows Language Libraries"] = "语言库",
            ["Windows Lock Screen"] = "锁屏界面",
            ["Windows Mail and Calendar"] = "邮件和日历",
            ["Windows Media Extensions"] = "媒体扩展",
            ["Windows Notepad"] = "记事本",
            ["Windows Notifications"] = "通知中心",
            ["Windows Package Manager"] = "包管理器（winget）",
            ["Windows Photo Viewer"] = "照片查看器",
            ["Windows Photos"] = "照片",
            ["Windows PowerShell"] = "PowerShell",
            ["Windows Printing"] = "打印",
            ["Windows Program Compatibility Assistant"] = "程序兼容性助手",
            ["Windows Registry Editor"] = "注册表编辑器",
            ["Windows Retail Demo"] = "零售演示模式",
            ["Windows Scan"] = "扫描仪",
            ["Windows Search"] = "Windows 搜索",
            ["Windows Settings"] = "设置",
            ["Windows Shell"] = "资源管理器",
            ["Windows Signature Verification"] = "签名验证",
            ["Windows Snipping Tool"] = "截图工具",
            ["Windows Start Menu"] = "开始菜单",
            ["Windows Subsystems"] = "Windows 子系统",
            ["Windows System Assessment Tool"] = "系统评估工具（WinSAT）",
            ["Windows Task Scheduler"] = "任务计划程序",
            ["Windows Taskbar"] = "任务栏",
            ["Windows Update"] = "Windows 更新",
            ["Windows Voice Recorder"] = "录音机",
            ["Windows Volume Mixer"] = "音量合成器",
            ["Windows Widgets"] = "小组件",
        };

        // Winsys.ini：Windows 磁盘清理处理程序
        private static readonly Dictionary<string, (string Name, string Warning)> WindowsCleanup =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Previous Windows Installation"] = ("以前的 Windows 安装（Windows.old）", "删除后将无法回退到以前的 Windows 版本。"),
                ["Windows Setup Temporary Files"] = ("Windows 安装临时文件", "系统升级留下的文件，请不要在升级过程中清理。"),
                ["Windows Update Cleanup"] = ("Windows 更新清理", "删除已被替代的旧更新，之后无法卸载已安装的更新，耗时可能较长。"),
                ["Windows Device Driver Packages"] = ("旧版驱动程序包", "删除旧版本驱动，之后无法回退驱动。"),
                ["Windows Upgrade Log Files"] = ("Windows 升级日志", "系统升级的日志文件，排查升级问题时可能有用。"),
                ["Windows Upgrade Discarded Files"] = ("Windows 升级丢弃的文件", "系统升级过程中丢弃的文件。"),
                ["Windows Unused Language Resources"] = ("未使用的语言资源", "删除后如需切换到这些语言，需要重新下载。"),
                ["Windows ESD Installation Files"] = ("Windows ESD 安装文件", "删除后“重置此电脑”需要重新下载系统。"),
                ["Windows Defender Files"] = ("Windows Defender 临时文件", "Windows Defender 使用的非关键文件。"),
                ["Windows Feedback Hub Archive"] = ("反馈中心存档日志", "反馈中心的诊断日志存档。"),
                ["Windows Diagnostic Data Viewer Database"] = ("诊断数据查看器数据库", "诊断数据查看器保存的数据。"),
                ["Windows Old ChkDsk Files"] = ("旧的磁盘检查文件", "磁盘检查（chkdsk）留下的文件碎片。"),
                ["Windows Reset Log Files"] = ("Windows 重置日志", "“重置此电脑”留下的日志。"),
                ["Windows Temporary Sync Files"] = ("临时同步文件", "同步功能留下的临时文件。"),
                ["Windows BranchCache"] = ("BranchCache 缓存", "企业网络分支缓存。"),
            };

        // Winapp2 的风险提示（共 40 种），逐条翻译
        private static readonly Dictionary<string, string> Warnings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Signs you out of most websites and clears data that extensions keep. Close the browser first."] = "会退出大部分网站的登录，并清除扩展保存的数据。请先关闭浏览器。",
            ["Removes the local file history used to restore earlier versions of edited files."] = "会删除本地文件历史，之后无法恢复已编辑文件的旧版本。",
            ["Every dependency is downloaded again on the next build. That can take a while and needs a connection."] = "下次编译时会重新下载所有依赖，需要联网，可能较慢。",
            ["You need to run this in Windows Safe Mode. Or stop services \"Connected Devices Platform Service\" and \"Connected Devices Platform User Service_xxxxx\" prior to cleaning and restart after cleaning."] = "需要在安全模式下清理，或先停止“连接设备平台服务”和“连接设备平台用户服务”，清理后再重启。",
            ["This will cause you to redownload the Paramount Dynamic RSS file."] = "清理后需要重新下载 Paramount 的 RSS 文件。",
            ["This will also delete all app-specific settings."] = "会同时删除这个应用的所有设置。",
            ["This entry should only be enabled after you have launched each of your installed Steam games at least once. Deleting these files before then may cause Steam to think the game's installation is broken. After the first launch, these files become useless."] = "请先把已安装的 Steam 游戏都启动过一次再清理，否则 Steam 可能认为游戏损坏。首次启动后这些文件就没用了。",
            ["Sites lose the storage limits Edge granted them. Offline data of web apps may have to be downloaded again."] = "网站的存储配额会被重置，网页应用的离线数据可能需要重新下载。",
            ["Resets the Start Menu program cache. The Start Menu may take a moment to rebuild on next login."] = "会重置开始菜单缓存，下次登录时开始菜单需要一点时间重建。",
            ["Resets all Explorer folder view preferences (icon/details/column layouts), window sizes, positions, and File Open/Save dialog history. All custom folder layouts will be lost permanently."] = "会重置所有文件夹的视图（图标、详细信息、列布局）、窗口大小位置和打开/保存对话框记录，自定义布局会永久丢失。",
            ["Removes the login state Firefox keeps per site. You may have to sign in again on some sites."] = "会清除 Firefox 保存的网站登录状态，部分网站需要重新登录。",
            ["Removes pre-edit snapshots used by the /restore command."] = "会删除 /restore 命令使用的编辑前快照。",
            ["Removes every permission you gave sites (camera, microphone, notifications, location) and per-site zoom. Firefox asks again."] = "会清除给网站的所有权限（摄像头、麦克风、通知、位置）和网页缩放设置，之后 Firefox 会重新询问。",
            ["Removes conversation history. Resume, continue and rewind will no longer work for past sessions."] = "会删除对话历史，之前的会话将无法继续或回退。",
            ["Removes Claude Code backup files."] = "会删除 Claude Code 的备份文件。",
            ["Removes captured shell environments used by Claude Code."] = "会删除 Claude Code 保存的终端环境快照。",
            ["Playwright tests won't run until you download the browsers again with npx playwright install."] = "清理后需要运行 npx playwright install 重新下载浏览器，Playwright 测试才能运行。",
            ["Packages are built from source again on the next install. That can take a long time."] = "下次安装时需要从源码重新编译这些包，可能很慢。",
            ["Make sure to launch all of your installed UPlay games at least once before running this, or they may not launch properly."] = "请先把已安装的 Uplay 游戏都启动过一次再清理，否则游戏可能无法启动。",
            ["Heads up: this also clears your pinned/favorite files in Word, Excel and PowerPoint. Office stores pinned items in the same \"recent files\" list, so they get wiped along with the recent-documents history. Leave this unchecked if you rely on Office favorites."] = "会同时清除 Word、Excel、PowerPoint 中固定的文件。如果你依赖 Office 的固定列表，请不要勾选。",
            ["Every package is downloaded again on the next restore. That can take a while and needs a connection."] = "下次还原时会重新下载所有包，需要联网，可能较慢。",
            ["Every package is downloaded again on the next install. That can take a while and needs a connection."] = "下次安装时会重新下载所有包，需要联网，可能较慢。",
            ["Every package is downloaded again on the next flutter pub get, and tools you installed with dart pub global activate have to be activated again."] = "下次 flutter pub get 时会重新下载所有包，用 dart pub global activate 安装的工具需要重新激活。",
            ["Edge has to set up sync again. Synced data stays in your account, but the first sync can take a while."] = "Edge 需要重新设置同步。账号里的数据不会丢，但首次同步可能较慢。",
            ["Deletes Explorer\\FileExts which stores your custom file type associations (e.g. which app opens .jpg or .png). After cleaning, Windows will no longer remember your chosen default apps for file types until you reassign them manually."] = "会删除文件类型关联（例如用哪个程序打开 .jpg、.png），清理后需要重新设置默认程序。",
            ["Deletes all Recall screenshots and semantic index data. Recall will start fresh after cleaning."] = "会删除 Recall 的所有截图和索引，清理后 Recall 从头开始记录。",
            ["Cypress is downloaded again on the next npm install, or run npx cypress install."] = "下次 npm install 时会重新下载 Cypress（或运行 npx cypress install）。",
            ["Close the IDE first. It indexes your projects again on the next start, which can take a while."] = "请先关闭 IDE。下次启动时会重新索引项目，可能较慢。",
            ["Clears the recent documents list for all user accounts on this machine, not just the current user."] = "会清除这台电脑上所有用户（不只是当前用户）的最近文档列表。",
            ["Clears Jump Lists (recently used files shown per app on the taskbar). Pinned items are safe, but all recent file history will be removed."] = "会清除任务栏跳转列表中的最近文件，已固定的项目不受影响。",
        };

        private static readonly Regex CloseBeforeCleaning = new Regex(@"^Close (?<app>.+?) before cleaning\.?$", RegexOptions.IgnoreCase);

        public static CategoryResolver.CategoryInfo Category(CleanerEntry entry, out string displayName)
        {
            var info = CategoryResolver.TryMapLangSecRef(entry);
            displayName = CategoryName(info.Name);
            return info;
        }

        internal static string CategoryName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "其他应用";
            if (Categories.TryGetValue(name, out var zh))
                return zh;

            // Winapp2 用前导“.”控制排序，例如“.360 Secure Browser Web Browser”
            var trimmed = name.Trim().TrimStart('.');
            if (Categories.TryGetValue(trimmed, out zh))
                return zh;

            var browser = Regex.Match(trimmed, @"^(?<brand>.+?)\s+Web\s+Browser$", RegexOptions.IgnoreCase);
            if (browser.Success)
            {
                var brand = Brand(browser.Groups["brand"].Value);
                return brand.EndsWith("浏览器", StringComparison.Ordinal) ? brand : Join(brand, "浏览器");
            }
            return Brand(trimmed);
        }

        internal static bool IsBrowserCategory(CleanerEntry entry)
        {
            if (entry.LangSecRef is int code && BrowserLangSecRefs.Contains(code))
                return true;
            var section = entry.Section ?? string.Empty;
            return section.IndexOf("Browser", StringComparison.OrdinalIgnoreCase) >= 0
                   || section.IndexOf("Internet Suite", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>完整中文名，用于确认对话框、进度提示。</summary>
        public static string EntryName(CleanerEntry entry)
        {
            if (entry.VolumeCache != null && WindowsCleanup.TryGetValue(entry.Name, out var zh))
                return zh.Name;
            return Translate(entry.Name).Full;
        }

        /// <summary>列表里显示的名称：浏览器分类下省掉浏览器名，只留“缓存”“浏览记录”等。</summary>
        public static string ShortName(CleanerEntry entry)
        {
            if (entry.VolumeCache != null)
                return EntryName(entry);
            var parts = Translate(entry.Name);
            return parts.IsBrowserSuffix && IsBrowserCategory(entry) ? parts.Suffix : parts.Full;
        }

        public static string Warning(CleanerEntry entry)
        {
            if (entry.VolumeCache != null && WindowsCleanup.TryGetValue(entry.Name, out var zh))
                return zh.Warning;
            return TranslateWarning(entry.Warning);
        }

        internal static string TranslateWarning(string warning)
        {
            if (string.IsNullOrWhiteSpace(warning))
                return string.Empty;
            var text = warning.Trim();
            if (Warnings.TryGetValue(text, out var zh))
                return zh;
            var close = CloseBeforeCleaning.Match(text);
            if (close.Success)
                return "清理前请先关闭 " + Brand(close.Groups["app"].Value) + "。";
            // 规则库更新后出现的新提示：保留原文，前面加中文说明
            return "此项有风险提示（英文原文）：" + text;
        }

        internal readonly struct NameParts
        {
            public NameParts(string full, string suffix, bool isBrowserSuffix)
            {
                Full = full;
                Suffix = suffix;
                IsBrowserSuffix = isBrowserSuffix;
            }

            public string Full { get; }
            public string Suffix { get; }
            public bool IsBrowserSuffix { get; }
        }

        internal static NameParts Translate(string name)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0)
                return new NameParts("未命名项目", null, false);

            if (WindowsData.TryGetValue(name, out var data))
                return new NameParts(data, null, false);
            if (WindowsProducts.TryGetValue(name, out var product))
                return new NameParts(Join(product, FallbackSuffix), null, false);

            if (TrySplit(name, BrowserSuffixes, out var prefix, out var suffix))
                return new NameParts(Join(Brand(prefix), suffix), suffix, true);
            if (TrySplit(name, GeneralSuffixes, out prefix, out suffix))
                return new NameParts(Join(Brand(prefix), suffix), suffix, false);

            return new NameParts(Join(Brand(name), FallbackSuffix), null, false);
        }

        /// <summary>按最长后缀拆分，例如“Google Chrome Web Browsing History” → “Google Chrome” + “浏览记录”。</summary>
        private static bool TrySplit(string name, Dictionary<string, string> suffixes, out string prefix, out string suffix)
        {
            foreach (var pair in suffixes.OrderByDescending(p => p.Key.Length))
            {
                if (name.Length <= pair.Key.Length + 1 || !name.EndsWith(pair.Key, StringComparison.OrdinalIgnoreCase))
                    continue;
                var head = name.Substring(0, name.Length - pair.Key.Length);
                if (!char.IsWhiteSpace(head[head.Length - 1]))
                    continue; // 必须是独立的词，避免把“Webcache”之类拆开
                head = head.TrimEnd().TrimEnd('-').TrimEnd();
                if (head.Length == 0)
                    continue;
                prefix = head;
                suffix = pair.Value;
                return true;
            }
            prefix = null;
            suffix = null;
            return false;
        }

        internal static string Brand(string name)
        {
            name = (name ?? string.Empty).Trim();
            if (Brands.TryGetValue(name, out var zh))
                return zh;
            // “Avast Secure Browser” → “Avast 安全浏览器”，“UC Browser” → “UC 浏览器”
            var secure = Regex.Match(name, @"^(?<brand>.+?)\s+Secure\s+Browser$", RegexOptions.IgnoreCase);
            if (secure.Success)
                return Join(secure.Groups["brand"].Value, "安全浏览器");
            var browser = Regex.Match(name, @"^(?<brand>.+?)\s+(Web\s+)?Browser$", RegexOptions.IgnoreCase);
            if (browser.Success)
                return Join(Brand(browser.Groups["brand"].Value), "浏览器");
            return name;
        }

        /// <summary>英文/数字结尾时加空格（“Chrome 缓存”），中文结尾直接相连（“记事本缓存与记录”）。</summary>
        internal static string Join(string head, string tail)
        {
            if (string.IsNullOrEmpty(head))
                return tail;
            var last = head[head.Length - 1];
            return last < 0x2E80 ? head + " " + tail : head + tail;
        }
    }
}
