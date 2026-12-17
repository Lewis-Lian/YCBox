using System;
using System.IO;
using Microsoft.Win32;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// 一个已安装的软件：“程序和功能”里的（读自注册表的 Uninstall 键），
    /// 或者 Win10/11 的商店应用（Windows 预装应用，<see cref="IsStoreApp"/>）。
    /// </summary>
    public sealed class InstalledApp
    {
        internal const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        public string Name { get; internal set; }
        public string Publisher { get; internal set; }
        public string Version { get; internal set; }
        public DateTime? InstallDate { get; internal set; }

        /// <summary>软件自己登记的大小（字节），没登记时为 0。</summary>
        public long SizeBytes { get; internal set; }

        /// <summary>安装位置（已确认是文件夹路径；没登记或无效时为 null）。</summary>
        public string InstallLocation { get; internal set; }

        public string UninstallString { get; internal set; }
        public string QuietUninstallString { get; internal set; }

        /// <summary>显示图标用的文件（已去掉引号和 ",0" 图标序号），可能为 null。</summary>
        public string IconFile { get; internal set; }

        /// <summary>Windows Installer（MSI）安装的软件，用 msiexec /x 卸载。</summary>
        public bool IsMsi { get; internal set; }

        /// <summary>商店应用（AppX 包），用 Remove-AppxPackage 卸载，没有卸载程序和注册表登记。</summary>
        public bool IsStoreApp => PackageFullName != null;

        /// <summary>商店应用的包全名，如 Microsoft.BingWeather_4.53.0.0_x64__8wekyb3d8bbwe；普通软件为 null。</summary>
        public string PackageFullName { get; internal set; }

        /// <summary>商店应用的包名，如 Microsoft.BingWeather。</summary>
        public string PackageName { get; internal set; }

        /// <summary>一句话说明它是做什么的（YCBox 认识的商店应用才有）。</summary>
        public string Description { get; internal set; }

        /// <summary>建议保留的原因（卸载了会影响别的功能）；没有时为 null。</summary>
        public string KeepReason { get; internal set; }

        /// <summary>只给当前用户安装（注册在 HKCU）。</summary>
        public bool CurrentUserOnly => !IsStoreApp && Hive == RegistryHive.CurrentUser;

        /// <summary>64 位系统上的 32 位软件。</summary>
        public bool Is32BitOn64 => !IsStoreApp && View == RegistryView.Registry32 && Environment.Is64BitOperatingSystem;

        internal RegistryHive Hive { get; set; }
        internal RegistryView View { get; set; }

        /// <summary>Uninstall 下的子键名（MSI 软件是产品代码 {GUID}）。</summary>
        public string KeyName { get; internal set; }

        /// <summary>同一个软件在列表里的唯一标识。</summary>
        public string Key => IsStoreApp ? "Store|" + PackageFullName : Hive + "|" + View + "|" + KeyName;

        /// <summary>注册表编辑器里看到的完整路径。</summary>
        public string RegistryPath =>
            (Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER") + "\\" +
            (Is32BitOn64 ? @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" : UninstallPath) + "\\" + KeyName;

        /// <summary>卸载程序文件（解析自卸载命令；MSI 软件为 null）。</summary>
        public string UninstallerFile { get; internal set; }

        /// <summary>卸载程序文件已经不在了（常见于手动删过文件夹的软件）。</summary>
        public bool UninstallerMissing => !IsMsi && !IsStoreApp && (UninstallerFile == null || !SafeExists(UninstallerFile));

        /// <summary>注册表里还登记着这个软件（卸载完成后这个键通常会被删掉）。</summary>
        public bool StillRegistered()
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(Hive, View))
                using (var key = root.OpenSubKey(UninstallPath + "\\" + KeyName))
                    return key != null;
            }
            catch (Exception)
            {
                return true;
            }
        }

        internal static bool SafeExists(string file)
        {
            try
            {
                return File.Exists(file);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public override string ToString() => Name;
    }
}
