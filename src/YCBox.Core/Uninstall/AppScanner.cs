using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using YCBox.Core.Startup;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// 读取已安装的软件：和“控制面板 → 程序和功能”同一份数据（HKLM 64/32 位、HKCU 的 Uninstall 键），
    /// 并按同样的规则去掉系统组件和补丁。
    /// </summary>
    public static class AppScanner
    {
        private static readonly Regex HotfixKey = new Regex(@"^KB\d{5,}", RegexOptions.IgnoreCase);
        private static readonly Regex MsiProductCode = new Regex(@"\{[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}", RegexOptions.IgnoreCase);

        public static List<InstalledApp> Scan()
        {
            var sources = new List<KeyValuePair<RegistryHive, RegistryView>>
            {
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32),
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.CurrentUser, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32),
            };
            if (Environment.Is64BitOperatingSystem)
                sources.Add(new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, RegistryView.Registry32));

            var apps = new List<InstalledApp>();
            foreach (var source in sources)
                apps.AddRange(ScanHive(source.Key, source.Value));

            // 同一个软件同时登记在 64 位和 32 位位置（少数安装包会这样）：只留一个
            return apps
                .GroupBy(a => (a.Name + "|" + a.Version + "|" + a.UninstallString).ToLowerInvariant())
                .Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        internal static IEnumerable<InstalledApp> ScanHive(RegistryHive hive, RegistryView view, string path = InstalledApp.UninstallPath)
        {
            var found = new List<InstalledApp>();
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var uninstall = root.OpenSubKey(path))
                {
                    if (uninstall == null)
                        return found;
                    foreach (var name in uninstall.GetSubKeyNames())
                    {
                        try
                        {
                            using (var key = uninstall.OpenSubKey(name))
                            {
                                var app = key == null ? null : Read(key, name);
                                if (app == null)
                                    continue;
                                app.Hive = hive;
                                app.View = view;
                                found.Add(app);
                            }
                        }
                        catch (Exception)
                        {
                            // 个别键没有读取权限：跳过
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return found;
        }

        /// <summary>读一个 Uninstall 子键；系统组件、补丁、没有名字或没法卸载的返回 null。</summary>
        internal static InstalledApp Read(RegistryKey key, string keyName)
        {
            var name = Text(key, "DisplayName");
            if (string.IsNullOrWhiteSpace(name))
                return null;
            if (Number(key, "SystemComponent") == 1)
                return null;
            if (!string.IsNullOrEmpty(Text(key, "ParentKeyName")) || HotfixKey.IsMatch(keyName))
                return null;
            var release = Text(key, "ReleaseType") ?? "";
            if (release.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || release.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0)
                return null;

            var uninstall = Text(key, "UninstallString");
            var isMsi = Number(key, "WindowsInstaller") == 1 && MsiProductCode.IsMatch(keyName);
            if (string.IsNullOrWhiteSpace(uninstall) && !isMsi)
                return null;

            var app = new InstalledApp
            {
                KeyName = keyName,
                Name = name.Trim(),
                Publisher = Clean(Text(key, "Publisher")),
                Version = Clean(Text(key, "DisplayVersion")),
                InstallDate = ParseDate(Text(key, "InstallDate")),
                SizeBytes = Math.Max(0, Number(key, "EstimatedSize")) * 1024L,
                UninstallString = uninstall?.Trim(),
                QuietUninstallString = Text(key, "QuietUninstallString")?.Trim(),
                IsMsi = isMsi || (uninstall != null && uninstall.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0 && MsiProductCode.IsMatch(uninstall)),
            };
            if (!app.IsMsi && app.UninstallString != null)
                app.UninstallerFile = CommandLine.ResolveFile(app.UninstallString);
            app.InstallLocation = ValidFolder(Text(key, "InstallLocation"));
            app.IconFile = IconFile(Text(key, "DisplayIcon")) ?? (app.UninstallerFile != null && InstalledApp.SafeExists(app.UninstallerFile) ? app.UninstallerFile : null);
            if (app.InstallLocation == null && app.IconFile != null && !IsUnder(app.IconFile, Environment.GetFolderPath(Environment.SpecialFolder.Windows)))
            {
                // 没登记安装位置：用图标或卸载程序所在的文件夹推断（只在它不是系统目录、公共目录时）
                var dir = Path.GetDirectoryName(app.IconFile);
                if (dir != null && !LeftoverRules.IsSharedRoot(dir))
                    app.InstallLocation = ValidFolder(dir);
            }
            return app;
        }

        /// <summary>MSI 产品代码 {GUID}，没有时为 null。</summary>
        public static string ProductCode(InstalledApp app)
        {
            var match = MsiProductCode.Match(app.KeyName ?? "");
            if (!match.Success && app.UninstallString != null)
                match = MsiProductCode.Match(app.UninstallString);
            return match.Success ? match.Value.ToUpperInvariant() : null;
        }

        private static string Text(RegistryKey key, string name)
        {
            try
            {
                var value = key.GetValue(name);
                return value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static long Number(RegistryKey key, string name)
        {
            try
            {
                var value = key.GetValue(name);
                if (value is int i)
                    return (uint)i;
                if (value is long l)
                    return l;
                if (value is string s && long.TryParse(s.Trim(), out var parsed))
                    return parsed;
            }
            catch (Exception)
            {
            }
            return 0;
        }

        private static string Clean(string text)
        {
            text = text?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        internal static DateTime? ParseDate(string text)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text))
                return null;
            if (DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date;
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) && date.Year > 1990)
                return date.Date;
            return null;
        }

        /// <summary>DisplayIcon 形如 "C:\x\app.exe,0" 或带引号；返回存在的文件。</summary>
        internal static string IconFile(string displayIcon)
        {
            if (string.IsNullOrWhiteSpace(displayIcon))
                return null;
            var text = Environment.ExpandEnvironmentVariables(displayIcon.Trim());
            var comma = text.LastIndexOf(',');
            if (comma > 2 && int.TryParse(text.Substring(comma + 1).Trim(), out _))
                text = text.Substring(0, comma);
            text = text.Trim().Trim('"').Trim();
            return InstalledApp.SafeExists(text) ? text : null;
        }

        internal static string ValidFolder(string text)
        {
            text = text?.Trim().Trim('"').Trim();
            if (string.IsNullOrEmpty(text))
                return null;
            try
            {
                text = Environment.ExpandEnvironmentVariables(text);
                if (!Path.IsPathRooted(text))
                    return null;
                var full = Path.GetFullPath(text).TrimEnd('\\');
                if (full.Length <= 3 || !Directory.Exists(full))
                    return null;
                return full;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder))
                return false;
            var f = folder.TrimEnd('\\') + "\\";
            return path.StartsWith(f, StringComparison.OrdinalIgnoreCase) || string.Equals(path.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
    }
}
