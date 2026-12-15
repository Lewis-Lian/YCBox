using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace YCBox.Core.Startup
{
    /// <summary>
    /// 开机自动启动的第三方服务。Windows 自带的（微软的程序、svchost 里跑的）不列出。
    /// “禁用”是改成手动启动：开机不再自己运行，软件需要时还能启动它；改过的服务记在本地文件里，方便恢复。
    /// </summary>
    internal static class StartupServices
    {
        private const string ServicesPath = @"SYSTEM\CurrentControlSet\Services";

        /// <summary>记录被 YCBox 改成手动的服务（每行一个服务名）。</summary>
        internal static string RecordFile { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "startup-services.txt");

        public static List<StartupItem> Scan()
        {
            var items = new List<StartupItem>();
            var record = LoadRecord();
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var service in ServiceController.GetServices())
            {
                using (service)
                {
                    try
                    {
                        var start = service.StartType;
                        var ours = record.Contains(service.ServiceName);
                        if (start == ServiceStartMode.Manual && ours)
                            keep.Add(service.ServiceName);
                        else if (start != ServiceStartMode.Automatic)
                            continue;
                        var item = FromService(service, start == ServiceStartMode.Automatic);
                        if (item != null)
                            items.Add(item);
                    }
                    catch (Exception)
                    {
                        // 读不到的服务跳过
                    }
                }
            }
            // 已经恢复成自动或被卸载的服务从记录里去掉
            if (!keep.SetEquals(record))
                SaveRecord(keep);
            return items;
        }

        private static StartupItem FromService(ServiceController service, bool enabled)
        {
            string imagePath, description;
            var delayed = false;
            using (var key = Registry.LocalMachine.OpenSubKey(ServicesPath + "\\" + service.ServiceName, false))
            {
                if (key == null)
                    return null;
                imagePath = Convert.ToString(key.GetValue("ImagePath", ""));
                description = Resolve(Convert.ToString(key.GetValue("Description", "")));
                delayed = Convert.ToInt32(key.GetValue("DelayedAutostart", 0)) == 1;
            }
            if (string.IsNullOrWhiteSpace(imagePath))
                return null;

            var item = StartupManager.Describe(new StartupItem
            {
                Kind = StartupKind.Service,
                Name = service.ServiceName,
                Command = imagePath,
                Enabled = enabled,
                AllUsers = true,
                LocationText = "服务 · " + service.ServiceName + (delayed ? "（延迟启动）" : ""),
                Description = description,
            }, service.DisplayName);
            // 服务自己的显示名比程序的文件说明更好认
            item.DisplayName = string.IsNullOrWhiteSpace(service.DisplayName) ? service.ServiceName : service.DisplayName;
            return IsWindows(item) ? null : item;
        }

        /// <summary>微软的程序、svchost 里跑的服务算 Windows 自带。</summary>
        internal static bool IsWindows(StartupItem item)
        {
            if (item.Publisher != null && item.Publisher.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            var file = item.FilePath == null ? "" : Path.GetFileName(item.FilePath);
            return file.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) || file.Equals("lsass.exe", StringComparison.OrdinalIgnoreCase);
        }

        public static void SetEnabled(StartupItem item, bool enabled)
        {
            ChangeStart(item.Name, enabled ? SERVICE_AUTO_START : SERVICE_DEMAND_START, item.DisplayName);
            var record = LoadRecord();
            if (enabled)
                record.Remove(item.Name);
            else
                record.Add(item.Name);
            SaveRecord(record);
        }

        internal static void ChangeStart(string name, uint startType, string displayName)
        {
            var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (manager == IntPtr.Zero)
                throw new StartupException("打不开服务管理器：" + new Win32Exception().Message);
            try
            {
                var service = OpenServiceW(manager, name, SERVICE_CHANGE_CONFIG);
                if (service == IntPtr.Zero)
                    throw Explain(Marshal.GetLastWin32Error(), displayName);
                try
                {
                    if (!ChangeServiceConfigW(service, SERVICE_NO_CHANGE, startType, SERVICE_NO_CHANGE, null, null, IntPtr.Zero, null, null, null, null))
                        throw Explain(Marshal.GetLastWin32Error(), displayName);
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }
            finally
            {
                CloseServiceHandle(manager);
            }
        }

        private static StartupException Explain(int error, string displayName)
        {
            switch (error)
            {
                case 5:
                    return new StartupException("“" + displayName + "”受到保护，不能修改（通常是安全软件的服务，请在它自己的设置里调整）。");
                case 1060:
                    return new StartupException("找不到服务“" + displayName + "”，可能已经卸载，请刷新列表。");
                default:
                    return new StartupException("“" + displayName + "”没有改成功：" + new Win32Exception(error).Message);
            }
        }

        private static HashSet<string> LoadRecord()
        {
            try
            {
                if (File.Exists(RecordFile))
                {
                    return new HashSet<string>(File.ReadAllLines(RecordFile, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0),
                        StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
            }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static void SaveRecord(IEnumerable<string> names)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RecordFile));
                File.WriteAllLines(RecordFile, names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), Encoding.UTF8);
            }
            catch (Exception)
            {
                // 记录写不进去只影响“恢复”时能不能在列表里找到它，不影响服务本身
            }
        }

        /// <summary>“@%SystemRoot%\x.dll,-101” 这样的资源引用换成文字。</summary>
        private static string Resolve(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            if (!text.StartsWith("@", StringComparison.Ordinal))
                return text.Trim();
            var sb = new StringBuilder(1024);
            return SHLoadIndirectString(text, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString().Trim() : null;
        }

        internal const uint SERVICE_AUTO_START = 2;
        internal const uint SERVICE_DEMAND_START = 3;
        private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
        private const uint SC_MANAGER_CONNECT = 0x0001;
        private const uint SERVICE_CHANGE_CONFIG = 0x0002;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManagerW(string machine, string database, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ChangeServiceConfigW(IntPtr service, uint serviceType, uint startType, uint errorControl,
            string binaryPath, string loadOrderGroup, IntPtr tagId, string dependencies, string startName, string password, string displayName);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);
    }
}
