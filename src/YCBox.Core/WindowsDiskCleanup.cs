using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using FluentCleaner.Models;
using Microsoft.Win32;

namespace YCBox.Core
{
    /// <summary>
    /// Windows 自带“磁盘清理”的全部项目。
    /// 读取本机注册的磁盘清理处理程序（HKLM\...\Explorer\VolumeCaches），每个处理程序生成一条规则；
    /// 大小计算和删除由 Windows 自己完成（FluentCleaner 的 WinSysCleaner 负责调用）。
    /// </summary>
    public static class WindowsDiskCleanup
    {
        public const string Section = "Storage (by Windows)";
        private const string HandlersKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";

        private sealed class Known
        {
            public Known(string name, string description, string warning = null)
            {
                Name = name;
                Description = description;
                Warning = warning;
            }

            public string Name { get; }
            public string Description { get; }
            /// <summary>有风险提示的项目默认不勾选。</summary>
            public string Warning { get; }
        }

        /// <summary>永远不显示的处理程序：会删除用户文件或改动系统设置，不是“垃圾”。</summary>
        private static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DownloadsFolder",          // 会删除用户的“下载”文件夹
            "Compress old files",       // Win7/XP：压缩旧文件，不是删除
            "Hibernation File Cleaner", // 会关闭休眠功能
        };

        /// <summary>
        /// 与 Winapp2 规则重复的处理程序 → 对应的 Winapp2 规则名。
        /// Winapp2 那条扫到了东西时只保留 Winapp2 的（能看到具体删哪些文件），避免大小算两遍。
        /// </summary>
        internal static readonly Dictionary<string, string> OverlapsWinapp2 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Recycle Bin"] = "Windows Recycle Bin",
            ["Temporary Files"] = "Windows Temporary Files",
            ["D3D Shader Cache"] = "Microsoft DirectX Shader Cache",
            ["Windows Error Reporting Files"] = "Windows Error Reporting",
            ["Windows Error Reporting Archive Files"] = "Windows Error Reporting",
            ["Windows Error Reporting Queue Files"] = "Windows Error Reporting",
            ["Windows Error Reporting System Archive Files"] = "Windows Error Reporting",
            ["Windows Error Reporting System Queue Files"] = "Windows Error Reporting",
            ["Windows Error Reporting Temp Files"] = "Windows Error Reporting",
        };

        private static readonly Dictionary<string, Known> KnownHandlers = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase)
        {
            // ---- 安全：删除后会自动重建或本来就没用，默认勾选 ----
            ["Active Setup Temp Folders"] = new Known("安装程序临时文件夹", "旧的安装程序留下的临时文件夹。"),
            ["BranchCache"] = new Known("BranchCache 缓存", "企业网络的分支缓存，家庭电脑一般用不到。"),
            ["Content Indexer Cleaner"] = new Known("搜索索引残留文件", "Windows 搜索索引留下的旧文件。"),
            ["D3D Shader Cache"] = new Known("DirectX 着色器缓存", "游戏和程序下次运行时会自动重新生成。"),
            ["Delivery Optimization Files"] = new Known("传递优化文件", "Windows 更新与其他电脑互传时留下的缓存。"),
            ["Diagnostic Data Viewer database files"] = new Known("诊断数据查看器数据库", "诊断数据查看器保存的数据。"),
            ["Downloaded Program Files"] = new Known("已下载的程序文件", "旧网页控件（ActiveX、Java 小程序）的缓存。"),
            ["Feedback Hub Archive log files"] = new Known("反馈中心存档日志", "反馈中心的诊断日志存档。"),
            ["GameNewsFiles"] = new Known("游戏资讯缓存", "Windows 游戏管理器的资讯缓存。"),
            ["GameStatisticsFiles"] = new Known("游戏统计缓存", "Windows 游戏管理器的统计缓存。"),
            ["GameUpdateFiles"] = new Known("游戏更新缓存", "Windows 游戏管理器的更新缓存。"),
            ["Internet Cache Files"] = new Known("Internet 临时文件", "IE 和旧版 Edge 的网页缓存。"),
            ["Memory Dump Files"] = new Known("系统错误内存转储文件", "蓝屏时生成，用于排查问题，一般用户可以删除。"),
            ["System error memory dump files"] = new Known("系统错误内存转储文件", "蓝屏时生成，用于排查问题，一般用户可以删除。"),
            ["System error minidump files"] = new Known("系统错误小型转储文件", "蓝屏时生成的小型记录文件。"),
            ["Offline Pages Files"] = new Known("脱机网页", "IE 保存的脱机网页。"),
            ["Old ChkDsk Files"] = new Known("旧的磁盘检查文件", "磁盘检查（chkdsk）留下的文件碎片。"),
            ["RetailDemo Offline Content"] = new Known("零售演示内容", "商店展示机用的演示内容。"),
            ["Setup Log Files"] = new Known("安装日志文件", "Windows 安装过程留下的日志。"),
            ["Temporary Files"] = new Known("临时文件", "程序留下的、超过 7 天没用的临时文件。"),
            ["Temporary Sync Files"] = new Known("临时同步文件", "同步功能留下的临时文件。"),
            ["Thumbnail Cache"] = new Known("缩略图缓存", "图片和视频的缩略图，资源管理器会自动重新生成。"),
            ["Upgrade Discarded Files"] = new Known("Windows 升级丢弃的文件", "系统升级过程中丢弃的文件。"),
            ["Windows Defender"] = new Known("Windows Defender 临时文件", "Windows Defender 使用的非关键文件。"),
            ["Windows Error Reporting Files"] = new Known("Windows 错误报告文件", "程序崩溃时生成的报告。"),
            ["Windows Error Reporting Archive Files"] = new Known("Windows 错误报告存档", "已发送的错误报告。"),
            ["Windows Error Reporting Queue Files"] = new Known("Windows 错误报告队列", "等待发送的错误报告。"),
            ["Windows Error Reporting System Archive Files"] = new Known("系统错误报告存档", "已发送的系统错误报告。"),
            ["Windows Error Reporting System Queue Files"] = new Known("系统错误报告队列", "等待发送的系统错误报告。"),
            ["Windows Error Reporting Temp Files"] = new Known("Windows 错误报告临时文件", "错误报告的临时文件。"),
            ["Windows Reset Log Files"] = new Known("Windows 重置日志", "“重置此电脑”留下的日志。"),
            ["Windows Upgrade Log Files"] = new Known("Windows 升级日志", "系统升级的日志文件。"),

            // ---- 有风险：删除后不能回退或需要重新下载，默认不勾选 ----
            ["Previous Installations"] = new Known("以前的 Windows 安装（Windows.old）", "升级系统前的旧版本 Windows。",
                "删除后将无法回退到以前的 Windows 版本。"),
            ["Temporary Setup Files"] = new Known("Windows 安装临时文件", "系统升级时留下的文件。",
                "请不要在系统升级过程中清理。"),
            ["Update Cleanup"] = new Known("Windows 更新清理", "已被新版本替代的旧更新。",
                "之后无法卸载已安装的更新；扫描和清理都可能需要几分钟。"),
            ["Device Driver Packages"] = new Known("旧版驱动程序包", "已被新版本替代的驱动。",
                "删除后无法回退到旧版驱动。"),
            ["Language Pack"] = new Known("未使用的语言资源", "没在使用的语言和键盘资源。",
                "以后要切换到这些语言时需要重新下载。"),
            ["Windows ESD installation files"] = new Known("Windows ESD 安装文件", "“重置此电脑”用到的系统安装文件。",
                "删除后“重置此电脑”需要重新下载系统。"),
            ["Service Pack Cleanup"] = new Known("服务包备份文件", "安装服务包时备份的旧文件（Win7）。",
                "删除后无法卸载已安装的服务包。"),
            ["Recycle Bin"] = new Known("回收站", "回收站里的文件。", DisplayNames.RecycleBinWarning),
            ["User file versions"] = new Known("文件历史记录的旧版本", "“文件历史记录”保存的旧版本文件。",
                "删除后无法再恢复这些文件的旧版本。"),
        };

        private const string UnknownWarning = "这是系统提供的清理项目，YCBox 还不认识它，默认不勾选，请看说明再决定。";

        /// <summary>读取本机注册的全部磁盘清理处理程序，转成规则。没有权限或注册表不可读时返回空列表。</summary>
        public static List<CleanerEntry> LoadEntries()
        {
            var entries = new List<CleanerEntry>();
            try
            {
                using (var handlers = Registry.LocalMachine.OpenSubKey(HandlersKey))
                {
                    if (handlers == null)
                        return entries;
                    foreach (var key in handlers.GetSubKeyNames())
                    {
                        if (Skipped.Contains(key))
                            continue;
                        using (var handler = handlers.OpenSubKey(key))
                        {
                            if (!(handler?.GetValue(null) is string clsid) || !Guid.TryParse(clsid, out _))
                                continue;
                            entries.Add(CreateEntry(key, ReadText(handler, "Display"), ReadText(handler, "Description")));
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 读不到就当没有，Winapp2 部分照常扫描
            }
            return entries;
        }

        /// <summary>把一个处理程序变成一条规则：已知的用中文名和安全等级，不认识的默认不勾选。</summary>
        internal static CleanerEntry CreateEntry(string key, string windowsName, string windowsDescription)
        {
            if (KnownHandlers.TryGetValue(key, out var known))
            {
                return new CleanerEntry
                {
                    Name = known.Name,
                    Section = Section,
                    VolumeCache = key,
                    Default = known.Warning == null,
                    Warning = known.Warning,
                    RawText = known.Description,
                };
            }

            // Windows 自己提供的名称（中文系统上就是中文）
            var name = string.IsNullOrWhiteSpace(windowsName) ? key : windowsName.Trim();
            return new CleanerEntry
            {
                Name = name,
                Section = Section,
                VolumeCache = key,
                Default = false,
                Warning = UnknownWarning,
                RawText = string.IsNullOrWhiteSpace(windowsDescription) ? "由 Windows 磁盘清理执行。" : windowsDescription.Trim(),
            };
        }

        /// <summary>说明文字（列表第二行用）。</summary>
        public static string Description(CleanerEntry entry) =>
            entry.VolumeCache != null && !string.IsNullOrWhiteSpace(entry.RawText) ? entry.RawText : null;

        internal static bool IsKnown(string key) => KnownHandlers.ContainsKey(key);
        internal static bool IsSkipped(string key) => Skipped.Contains(key);

        // ---- 注册表里的名称常是 "@%SystemRoot%\system32\xxx.dll,-1234" 形式，需要系统帮忙取出本地化文字 ----

        private static string ReadText(RegistryKey key, string valueName)
        {
            if (!(key.GetValue(valueName) is string raw) || string.IsNullOrWhiteSpace(raw))
                return null;
            if (!raw.StartsWith("@", StringComparison.Ordinal))
                return raw;
            try
            {
                var buffer = new StringBuilder(512);
                return SHLoadIndirectString(raw, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, int outputSize, IntPtr reserved);
    }
}
