using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace YCBox.Core.Startup
{
    /// <summary>启用、禁用、删除启动项时给用户看的错误。</summary>
    public class StartupException : Exception
    {
        public StartupException(string message) : base(message)
        {
        }
    }

    /// <summary>计划任务登记的运行账户在这台电脑上找不到（多半是已删除或改名的用户账户），系统不允许修改。</summary>
    public sealed class StartupAccountException : StartupException
    {
        public StartupAccountException(string account)
            : base("这个计划任务登记的运行账户“" + account + "”在这台电脑上找不到了（可能是已删除或改名的用户账户），系统不允许直接修改它。")
        {
            Account = account;
        }

        public string Account { get; }
    }

    /// <summary>
    /// 开机启动项：注册表 Run 键、“启动”文件夹、开机/登录时触发的计划任务、自动启动的服务。
    /// <para>
    /// 禁用方式都可以随时撤销：
    /// Win8 及以上的 Run 键和启动文件夹写 StartupApproved（和任务管理器“启动”页一样，软件更新时重写 Run 值也仍然保持禁用）；
    /// Win7 没有 StartupApproved，把值或文件挪到同一位置的 AutorunsDisabled 里（和 Sysinternals Autoruns 的做法一致，互相认得）；
    /// 计划任务用任务计划程序自己的“禁用”；服务改为“手动”启动，软件需要时还能启动它。
    /// </para>
    /// </summary>
    public static class StartupManager
    {
        internal const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
        internal const string DisabledStore = "AutorunsDisabled";

        /// <summary>Win8 起才有 StartupApproved。测试可以改成 false 来走 Win7 的做法。</summary>
        internal static bool UseApproved { get; set; } = Environment.OSVersion.Version >= new Version(6, 2);

        /// <summary>只扫描这些类别（测试用，平时全部扫描）。</summary>
        public static List<StartupItem> Scan(bool runAndFolders = true, bool tasks = true, bool services = true)
        {
            var items = new List<StartupItem>();
            if (runAndFolders)
            {
                foreach (var source in RunSources())
                    Safe(() => ScanRun(source, items));
                Safe(() => ScanFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), false, items));
                Safe(() => ScanFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true, items));
            }
            if (tasks)
                Safe(() => items.AddRange(StartupTasks.Scan()));
            if (services)
                Safe(() => items.AddRange(StartupServices.Scan()));

            foreach (var item in items)
                StartupAdvice.Apply(item);
            return items;
        }

        /// <summary>启用或禁用。失败时抛出 <see cref="StartupException"/>，说明原因。</summary>
        public static void SetEnabled(StartupItem item, bool enabled, bool fixTaskAccount = false)
        {
            try
            {
                switch (item.Kind)
                {
                    case StartupKind.Run:
                        SetRunEnabled(item, enabled);
                        break;
                    case StartupKind.Folder:
                        SetFolderEnabled(item, enabled);
                        break;
                    case StartupKind.Task:
                        StartupTasks.SetEnabled(item, enabled, fixTaskAccount);
                        break;
                    case StartupKind.Service:
                        StartupServices.SetEnabled(item, enabled);
                        break;
                }
                item.Enabled = enabled;
            }
            catch (StartupException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                throw new StartupException("没有权限修改“" + item.DisplayName + "”，可能被安全软件保护了。");
            }
            catch (System.Security.SecurityException)
            {
                throw new StartupException("没有权限修改“" + item.DisplayName + "”，可能被安全软件保护了。");
            }
            catch (Exception ex)
            {
                throw new StartupException("“" + item.DisplayName + "”没有改成功：" + ex.Message);
            }
        }

        /// <summary>删除程序已经不存在的注册表项或启动文件夹里的文件。</summary>
        public static void Delete(StartupItem item)
        {
            if (!item.CanDelete)
                throw new StartupException("只能删除程序已经不存在的启动项。");
            try
            {
                if (item.Kind == StartupKind.Run)
                {
                    using (var key = OpenRun(item, item.InDisabledStore, true))
                        key?.DeleteValue(item.Name, false);
                    using (var approved = OpenApproved(item.Hive, item.ApprovedKey, true))
                        approved?.DeleteValue(item.Name, false);
                }
                else
                {
                    if (File.Exists(item.EntryPath))
                        File.Delete(item.EntryPath);
                    using (var approved = OpenApproved(item.Hive, item.ApprovedKey, true))
                        approved?.DeleteValue(Path.GetFileName(item.EntryPath), false);
                }
            }
            catch (UnauthorizedAccessException)
            {
                throw new StartupException("没有权限删除“" + item.DisplayName + "”。");
            }
            catch (IOException ex)
            {
                throw new StartupException("“" + item.DisplayName + "”没有删掉：" + ex.Message);
            }
        }

        // ---- 注册表 Run ----

        internal sealed class RunSource
        {
            public RegistryHive Hive;
            public RegistryView View;
            public string ApprovedKey;
            public string Location;
        }

        internal static IEnumerable<RunSource> RunSources()
        {
            yield return new RunSource { Hive = RegistryHive.CurrentUser, View = RegistryView.Default, ApprovedKey = "Run", Location = "注册表 · 当前用户" };
            if (Environment.Is64BitOperatingSystem)
            {
                yield return new RunSource { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry64, ApprovedKey = "Run", Location = "注册表 · 所有用户" };
                yield return new RunSource { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32, ApprovedKey = "Run32", Location = "注册表 · 所有用户（32 位）" };
            }
            else
            {
                yield return new RunSource { Hive = RegistryHive.LocalMachine, View = RegistryView.Default, ApprovedKey = "Run", Location = "注册表 · 所有用户" };
            }
        }

        private static void ScanRun(RunSource source, List<StartupItem> items)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var root = RegistryKey.OpenBaseKey(source.Hive, source.View))
            using (var run = root.OpenSubKey(RunPath, false))
            {
                if (run == null)
                    return;
                using (var approved = OpenApproved(source.Hive, source.ApprovedKey, false))
                {
                    foreach (var name in run.GetValueNames())
                    {
                        var command = Convert.ToString(run.GetValue(name, ""));
                        if (string.IsNullOrWhiteSpace(command) || string.IsNullOrEmpty(name))
                            continue;
                        seen.Add(name);
                        items.Add(Describe(new StartupItem
                        {
                            Kind = StartupKind.Run,
                            Name = name,
                            Command = command,
                            Enabled = !UseApproved || !IsApprovedDisabled(approved, name),
                            AllUsers = source.Hive == RegistryHive.LocalMachine,
                            LocationText = source.Location,
                            Hive = source.Hive,
                            View = source.View,
                            KeyPath = RunPath,
                            ApprovedKey = source.ApprovedKey,
                        }, name));
                    }
                }

                using (var store = run.OpenSubKey(DisabledStore, false))
                {
                    if (store == null)
                        return;
                    foreach (var name in store.GetValueNames())
                    {
                        var command = Convert.ToString(store.GetValue(name, ""));
                        if (string.IsNullOrWhiteSpace(command) || string.IsNullOrEmpty(name) || seen.Contains(name))
                            continue;
                        items.Add(Describe(new StartupItem
                        {
                            Kind = StartupKind.Run,
                            Name = name,
                            Command = command,
                            Enabled = false,
                            InDisabledStore = true,
                            AllUsers = source.Hive == RegistryHive.LocalMachine,
                            LocationText = source.Location,
                            Hive = source.Hive,
                            View = source.View,
                            KeyPath = RunPath,
                            ApprovedKey = source.ApprovedKey,
                        }, name));
                    }
                }
            }
        }

        private static void SetRunEnabled(StartupItem item, bool enabled)
        {
            if (enabled)
            {
                if (item.InDisabledStore)
                {
                    MoveValue(item, fromStore: true);
                    item.InDisabledStore = false;
                }
                if (UseApproved)
                    WriteApproved(item.Hive, item.ApprovedKey, item.Name, true);
                return;
            }

            if (UseApproved && !item.InDisabledStore)
            {
                WriteApproved(item.Hive, item.ApprovedKey, item.Name, false);
            }
            else if (!item.InDisabledStore)
            {
                MoveValue(item, fromStore: false);
                item.InDisabledStore = true;
            }
        }

        /// <summary>在 Run 和 Run\AutorunsDisabled 之间挪动一个值，保留原来的类型（REG_EXPAND_SZ 等）。</summary>
        private static void MoveValue(StartupItem item, bool fromStore)
        {
            using (var run = OpenRun(item, false, true))
            using (var store = run.CreateSubKey(DisabledStore))
            {
                var from = fromStore ? store : run;
                var to = fromStore ? run : store;
                var value = from.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value == null)
                    throw new StartupException("“" + item.DisplayName + "”已经不在原来的位置了，请刷新列表。");
                if (to.GetValue(item.Name) != null)
                    throw new StartupException("已经有一个同名的启动项“" + item.Name + "”，请先处理它。");
                to.SetValue(item.Name, value, from.GetValueKind(item.Name));
                from.DeleteValue(item.Name);
            }
        }

        private static RegistryKey OpenRun(StartupItem item, bool store, bool writable)
        {
            var root = RegistryKey.OpenBaseKey(item.Hive, item.View);
            try
            {
                var key = root.OpenSubKey(store ? item.KeyPath + "\\" + DisabledStore : item.KeyPath, writable);
                if (key == null && !store)
                    throw new StartupException("“" + item.DisplayName + "”已经不在原来的位置了，请刷新列表。");
                return key;
            }
            finally
            {
                root.Dispose();
            }
        }

        // ---- 启动文件夹 ----

        private static void ScanFolder(string folder, bool common, List<StartupItem> items)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return;
            var hive = common ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            var location = common ? "启动文件夹 · 所有用户" : "启动文件夹 · 当前用户";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var approved = OpenApproved(hive, "StartupFolder", false))
            {
                foreach (var file in Directory.GetFiles(folder))
                {
                    if (IsIgnoredFile(file))
                        continue;
                    var name = Path.GetFileName(file);
                    seen.Add(name);
                    items.Add(FolderItem(file, folder, hive, location, common,
                        !UseApproved || !IsApprovedDisabled(approved, name), false));
                }
            }

            var store = Path.Combine(folder, DisabledStore);
            if (!Directory.Exists(store))
                return;
            foreach (var file in Directory.GetFiles(store))
            {
                if (IsIgnoredFile(file) || seen.Contains(Path.GetFileName(file)))
                    continue;
                items.Add(FolderItem(file, folder, hive, location, common, false, true));
            }
        }

        private static bool IsIgnoredFile(string file)
        {
            var name = Path.GetFileName(file);
            return name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.StartsWith("~", StringComparison.Ordinal);
        }

        private static StartupItem FolderItem(string file, string folder, RegistryHive hive, string location, bool common, bool enabled, bool inStore)
        {
            string command;
            if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && ShellLink.TryRead(file, out var target, out var args))
                command = Quote(target) + (string.IsNullOrWhiteSpace(args) ? "" : " " + args);
            else
                command = Quote(file);

            return Describe(new StartupItem
            {
                Kind = StartupKind.Folder,
                Name = Path.GetFileName(file),
                Command = command,
                Enabled = enabled,
                InDisabledStore = inStore,
                AllUsers = common,
                LocationText = location,
                Hive = hive,
                View = RegistryView.Default,
                ApprovedKey = "StartupFolder",
                Folder = folder,
                EntryPath = file,
            }, Path.GetFileNameWithoutExtension(file));
        }

        private static void SetFolderEnabled(StartupItem item, bool enabled)
        {
            var name = Path.GetFileName(item.EntryPath);
            if (enabled)
            {
                if (item.InDisabledStore)
                {
                    var back = Path.Combine(item.Folder, name);
                    if (File.Exists(back))
                        throw new StartupException("启动文件夹里已经有同名文件“" + name + "”，请先处理它。");
                    File.Move(item.EntryPath, back);
                    item.EntryPath = back;
                    item.InDisabledStore = false;
                }
                if (UseApproved)
                    WriteApproved(item.Hive, item.ApprovedKey, name, true);
                return;
            }

            if (UseApproved && !item.InDisabledStore)
            {
                WriteApproved(item.Hive, item.ApprovedKey, name, false);
            }
            else if (!item.InDisabledStore)
            {
                var store = Path.Combine(item.Folder, DisabledStore);
                Directory.CreateDirectory(store);
                var to = Path.Combine(store, name);
                if (File.Exists(to))
                    throw new StartupException("已经禁用过一个同名的启动项“" + name + "”，请先处理它。");
                File.Move(item.EntryPath, to);
                item.EntryPath = to;
                item.InDisabledStore = true;
            }
        }

        // ---- StartupApproved（Win8 起，任务管理器“启动”页用的开关） ----

        private static RegistryKey OpenApproved(RegistryHive hive, string sub, bool writable)
        {
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            using (var root = RegistryKey.OpenBaseKey(hive, view))
                return writable ? root.CreateSubKey(ApprovedPath + "\\" + sub) : root.OpenSubKey(ApprovedPath + "\\" + sub, false);
        }

        /// <summary>值的第一个字节为奇数（常见 03）表示禁用，偶数（02、06）表示启用；没有这个值也是启用。</summary>
        internal static bool IsApprovedDisabled(RegistryKey approved, string name)
        {
            var data = approved?.GetValue(name) as byte[];
            return data != null && data.Length > 0 && (data[0] & 1) == 1;
        }

        internal static void WriteApproved(RegistryHive hive, string sub, string name, bool enabled)
        {
            using (var key = OpenApproved(hive, sub, true))
            {
                if (enabled && key.GetValue(name) == null)
                    return; // 本来就没有记录，等同启用
                var data = new byte[12];
                data[0] = enabled ? (byte)2 : (byte)3;
                if (!enabled)
                    BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
                key.SetValue(name, data, RegistryValueKind.Binary);
            }
        }

        // ---- 公共 ----

        /// <summary>补上程序文件、公司名、说明和是否失效。</summary>
        internal static StartupItem Describe(StartupItem item, string fallbackName)
        {
            item.DisplayName = fallbackName;
            try
            {
                item.FilePath = CommandLine.ResolveFile(item.Command);
                // 只写了文件名、哪里都找不到的，不知道它原本在哪，不算“失效”
                if (item.FilePath != null && !Path.IsPathRooted(item.FilePath))
                    item.FilePath = null;
            }
            catch (ArgumentException)
            {
                item.FilePath = null; // 命令行里有路径不允许的字符
            }
            if (item.FilePath == null)
                return item;
            if (!File.Exists(item.FilePath))
            {
                item.FileMissing = true;
                return item;
            }
            try
            {
                var info = FileVersionInfo.GetVersionInfo(item.FilePath);
                item.Publisher = Clean(info.CompanyName);
                var description = Clean(info.FileDescription);
                if (!string.IsNullOrEmpty(description) && !description.Equals(Path.GetFileName(item.FilePath), StringComparison.OrdinalIgnoreCase))
                    item.DisplayName = description;
            }
            catch (Exception)
            {
                // 读不到版本信息就用登记名
            }
            return item;
        }

        private static string Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        internal static string Quote(string path) => path.IndexOf(' ') >= 0 && !path.StartsWith("\"", StringComparison.Ordinal) ? "\"" + path + "\"" : path;

        private static void Safe(Action action)
        {
            try
            {
                action();
            }
            catch (Exception)
            {
                // 某一类读不到（权限、组件损坏）时，其余照常列出
            }
        }
    }
}
