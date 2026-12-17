using System;
using System.IO;
using Microsoft.Win32;

namespace YCBox.Core.Update
{
    /// <summary>
    /// 安装版（Inno Setup 装的）在“应用和功能”里有一条登记。YCBox 在线更新时直接覆盖程序文件，
    /// 登记里的版本号不会跟着变，所以启动时对一下：程序文件夹里有卸载程序、登记的位置就是这里，才改版本号。
    /// 便携版没有登记，什么都不做。
    /// </summary>
    public static class InstallRegistration
    {
        /// <summary>和 installer/YCBox.iss 里的 AppId 一致（Inno Setup 在后面加 _is1）。</summary>
        public const string UninstallKeyName = "{6C1D8F7A-2B4E-4E8B-9C35-7A1F0D2E5B93}_is1";

        private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

        /// <summary>程序文件夹里有 Inno Setup 的卸载程序，就是安装版。</summary>
        public static bool IsInstalled(string appDir) => File.Exists(Path.Combine(appDir, "unins000.exe"));

        public static void SyncVersion(string appDir, string version)
        {
            if (!IsInstalled(appDir))
                return;
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = hive.OpenSubKey(UninstallRoot + UninstallKeyName, true))
                    {
                        if (key == null || !SameDir(key.GetValue("InstallLocation") as string, appDir))
                            continue;
                        if (!string.Equals(key.GetValue("DisplayVersion") as string, version, StringComparison.Ordinal))
                            key.SetValue("DisplayVersion", version, RegistryValueKind.String);
                        return;
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
                {
                }
            }
        }

        internal static bool SameDir(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                return false;
            return AppPaths.SamePath(a, b);
        }
    }
}
