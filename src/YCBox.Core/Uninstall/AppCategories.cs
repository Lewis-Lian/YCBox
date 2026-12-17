using System;
using System.Text.RegularExpressions;

namespace YCBox.Core.Uninstall
{
    /// <summary>软件卸载页左侧的分类（“拦截名单厂商”要读数字签名，在界面层判断）。</summary>
    public enum AppCategory
    {
        /// <summary>“程序和功能”里的全部软件（不含商店应用）。</summary>
        All,
        Recent,
        Large,
        Vendor,
        DriverOrRuntime,
        Broken,
        /// <summary>Windows 预装应用（商店应用）。</summary>
        Store,
    }

    public static class AppCategories
    {
        /// <summary>“最近安装”：30 天内。</summary>
        public const int RecentDays = 30;

        /// <summary>“占用较大”：软件自己登记 500 MB 以上。</summary>
        public const long LargeBytes = 500L * 1024 * 1024;

        /// <summary>按名字认出驱动、运行库和系统组件：别的软件可能要用到，卸载要小心。</summary>
        private static readonly Regex DriverOrRuntimeName = new Regex(
            @"visual c\+\+|redistributable|\.net (framework|runtime|desktop runtime|sdk)|asp\.net core|windows desktop runtime|\bruntime\b|运行库|运行时|驱动|\bdrivers?\b|" +
            @"directx|chipset|芯片组|webview2|physx|vulkan|windows sdk|windows software development kit|java(\(tm\))? ?\d|java se|" +
            @"management engine|rapid storage|serial io|bluetooth|蓝牙|无线网卡|声卡|显卡|触控板|touchpad|update health tools",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>硬件厂商：它们装的东西基本都是驱动和配套组件。</summary>
        private static readonly Regex HardwarePublisher = new Regex(
            @"^(realtek|intel|advanced micro devices|amd|synaptics|elan|conexant|qualcomm|mediatek|broadcom|dolby|waves|cirrus logic|alps)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsRecent(InstalledApp app, DateTime today) =>
            app.InstallDate.HasValue && app.InstallDate.Value.Date <= today.Date && (today.Date - app.InstallDate.Value.Date).TotalDays < RecentDays;

        public static bool IsLarge(InstalledApp app) => app.SizeBytes >= LargeBytes;

        public static bool IsDriverOrRuntime(InstalledApp app)
        {
            if (app.IsStoreApp)
                return false;
            return DriverOrRuntimeName.IsMatch(app.Name ?? "") || HardwarePublisher.IsMatch((app.Publisher ?? "").Trim());
        }

        /// <summary>除“拦截名单厂商”外，一个软件属不属于某个分类。</summary>
        public static bool Contains(AppCategory category, InstalledApp app, DateTime today)
        {
            if (category == AppCategory.Store)
                return app.IsStoreApp;
            if (app.IsStoreApp)
                return false;
            switch (category)
            {
                case AppCategory.All:
                    return true;
                case AppCategory.Recent:
                    return IsRecent(app, today);
                case AppCategory.Large:
                    return IsLarge(app);
                case AppCategory.DriverOrRuntime:
                    return IsDriverOrRuntime(app);
                case AppCategory.Broken:
                    return app.UninstallerMissing;
                default:
                    return false;
            }
        }
    }
}
