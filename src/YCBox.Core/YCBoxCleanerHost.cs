using System.Collections.Generic;
using System.Linq;
using FluentCleaner.Services;

namespace YCBox.Core
{
    /// <summary>
    /// 提供给 FluentCleaner 引擎的宿主设置。
    /// 在规则库之外再加一层保护：系统组件存储、安装包缓存和系统可执行文件永远不删。
    /// </summary>
    public sealed class YCBoxCleanerHost : ICleanerHost
    {
        /// <summary>格式同 Winapp2 的 ExcludeKey：PATH|目录\|文件名模式（模式对整个子目录生效）。</summary>
        public static readonly IReadOnlyList<string> SafetyExclusions = new[]
        {
            @"PATH|%WinDir%\WinSxS\",
            @"PATH|%WinDir%\servicing\",
            @"PATH|%WinDir%\Installer\|*.msi",
            @"PATH|%WinDir%\Installer\|*.msp",
            @"PATH|%WinDir%\Installer\|*.mst",
            @"PATH|%WinDir%\System32\|*.sys",
            @"PATH|%WinDir%\System32\|*.dll",
            @"PATH|%WinDir%\System32\|*.exe",
            @"PATH|%WinDir%\SysWOW64\|*.sys",
            @"PATH|%WinDir%\SysWOW64\|*.dll",
            @"PATH|%WinDir%\SysWOW64\|*.exe",
        };

        private readonly List<string> _extraExclusions;

        public YCBoxCleanerHost(IEnumerable<string> extraExclusions = null)
        {
            _extraExclusions = extraExclusions?.ToList() ?? new List<string>();
        }

        public IEnumerable<string> GlobalExclusions => SafetyExclusions.Concat(_extraExclusions);

        // 不保留任何 Cookie 域名：引擎就不会调用依赖 winsqlite3.dll（仅 Win10+）的 Cookie 精细清理
        public IEnumerable<string> CookieDomainsToKeep => Enumerable.Empty<string>();

        public string DeletedFile(string path) => "已删除 " + path;

        public string DeletedRegistry(string item) => "已清理注册表 " + item;

        public string CleanedCookies(int count, string path) => "已清理 " + count + " 个 Cookie：" + path;
    }
}
