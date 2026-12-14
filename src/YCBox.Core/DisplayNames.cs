using System.Collections.Generic;
using FluentCleaner.Models;
using FluentCleaner.Services;

namespace YCBox.Core
{
    /// <summary>界面显示用的中文名称。规则本身（软件名）保持 Winapp2 原文。</summary>
    public static class DisplayNames
    {
        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>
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
        };

        // Winsys.ini：Windows 磁盘清理处理程序
        private static readonly Dictionary<string, (string Name, string Warning)> WindowsCleanup =
            new Dictionary<string, (string, string)>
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

        public static CategoryResolver.CategoryInfo Category(CleanerEntry entry, out string displayName)
        {
            var info = CategoryResolver.TryMapLangSecRef(entry);
            displayName = Categories.TryGetValue(info.Name, out var zh) ? zh : info.Name;
            return info;
        }

        public static string EntryName(CleanerEntry entry)
        {
            return entry.VolumeCache != null && WindowsCleanup.TryGetValue(entry.Name, out var zh) ? zh.Name : entry.Name;
        }

        public static string Warning(CleanerEntry entry)
        {
            if (entry.VolumeCache != null && WindowsCleanup.TryGetValue(entry.Name, out var zh))
                return zh.Warning;
            return entry.Warning ?? string.Empty;
        }
    }
}
