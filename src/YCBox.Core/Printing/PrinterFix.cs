using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace YCBox.Core.Printing
{
    /// <summary>在哪台电脑上做。</summary>
    public enum PrinterSide
    {
        /// <summary>两台都可以。</summary>
        Any,

        /// <summary>共享打印机的电脑（打印机接在它上面）。</summary>
        Host,

        /// <summary>连接共享打印机的电脑。</summary>
        Client,
    }

    /// <summary>共享打印修复里的一项。</summary>
    public sealed class PrinterFix
    {
        /// <summary>对应的报错代码，给用户对照用；没有时为 null。</summary>
        public string Code { get; internal set; }

        public PrinterSide Side { get; internal set; }

        public string Id { get; internal set; }
        public string Title { get; internal set; }

        /// <summary>改什么、为什么。</summary>
        public string Description { get; internal set; }

        /// <summary>安全上的代价，没有时为 null。</summary>
        public string Risk { get; internal set; }

        /// <summary>本机用不上时的原因（比如系统版本不需要）。</summary>
        public string NotApplicable { get; internal set; }

        /// <summary>改的注册表值；null 表示不是改注册表（重启打印服务）。</summary>
        internal RegistrySetting Setting { get; set; }

        public bool IsApplicable => NotApplicable == null;

        /// <summary>本机已经是修复后的设置。</summary>
        public bool IsApplied => Setting != null && Setting.Read() == Setting.Value;
    }

    internal sealed class RegistrySetting
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public int Value { get; set; }

        public string Id => Key + "\\" + Name;

        public int? Read()
        {
            using (var key = PrinterFixes.Hklm().OpenSubKey(Key))
                return key?.GetValue(Name) is int v ? v : (int?)null;
        }

        public void Write(int? value)
        {
            if (value.HasValue)
            {
                using (var key = PrinterFixes.Hklm().CreateSubKey(Key))
                    key.SetValue(Name, value.Value, RegistryValueKind.DWord);
            }
            else
            {
                using (var key = PrinterFixes.Hklm().OpenSubKey(Key, true))
                    key?.DeleteValue(Name, false);
            }
        }
    }

    /// <summary>
    /// 共享打印常见报错的修复。按微软公开的资料改：
    /// KB4599464（RpcAuthnLevelPrivacyEnabled）、“Windows 11 打印的 RPC 连接更新”（RpcUseNamedPipeProtocol、RpcProtocols）、
    /// KB5005652（RestrictDriverInstallationToAdministrators）。
    /// 改之前把原来的值记在 %LocalAppData%\YCBox\PrinterFix\backup.txt，可以一键还原。
    /// </summary>
    public static class PrinterFixes
    {
        private const string PrintKey = @"SYSTEM\CurrentControlSet\Control\Print";
        private const string RpcPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC";
        private const string PointAndPrintKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint";
        private const string SpoolerKey = @"SYSTEM\CurrentControlSet\Services\Spooler";

        public const string SpoolerId = "spooler";

        public static string BackupFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "PrinterFix", "backup.txt");

        internal static RegistryKey Hklm() =>
            RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);

        /// <summary>Windows 11 22H2 是 22621。</summary>
        private static bool IsWin11_22H2OrLater
        {
            get
            {
                try
                {
                    using (var key = Hklm().OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        return int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out var build) && build >= 22621;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        public static IReadOnlyList<PrinterFix> All()
        {
            var win11 = IsWin11_22H2OrLater;
            const string onlyWin11 = "只有 Windows 11 22H2 及以上需要，本机不用改";
            return new[]
            {
                new PrinterFix
                {
                    Id = SpoolerId, Side = PrinterSide.Any,
                    Title = "重启打印服务，清空卡住的打印任务",
                    Description = "打印没反应、任务一直排队、共享打印机突然连不上时先试这个。打印服务被别的软件禁用了的话，同时改回自动启动。",
                },
                new PrinterFix
                {
                    Id = "rpc-privacy", Side = PrinterSide.Host, Code = "0x0000011b",
                    Title = "放宽共享打印的连接验证",
                    Description = "2021 年 9 月以后的 Windows 更新提高了共享打印的验证级别，别的电脑连过来会报 0x0000011b。把 RpcAuthnLevelPrivacyEnabled 设为 0，恢复以前的做法。",
                    Risk = "微软不推荐：这台电脑的打印服务会接受验证级别较低的连接。只建议在家里或公司的局域网里用。",
                    Setting = new RegistrySetting { Key = PrintKey, Name = "RpcAuthnLevelPrivacyEnabled", Value = 0 },
                },
                new PrinterFix
                {
                    Id = "rpc-pipe-server", Side = PrinterSide.Host, Code = "0x00000709",
                    Title = "接受旧方式（命名管道）的连接",
                    Description = "Windows 11 22H2 起打印服务默认只接受 RPC over TCP 连接。设置 RpcProtocols = 7 后也接受命名管道，旧系统的电脑才连得上。",
                    Risk = "微软说这是 TCP 方式用不了时的备选做法，安全上不如默认方式。",
                    NotApplicable = win11 ? null : onlyWin11,
                    Setting = new RegistrySetting { Key = RpcPolicyKey, Name = "RpcProtocols", Value = 7 },
                },
                new PrinterFix
                {
                    Id = "rpc-pipe-client", Side = PrinterSide.Client, Code = "0x00000709",
                    Title = "连接时改用旧方式（命名管道）",
                    Description = "Windows 11 22H2 起连接共享打印机默认走 RPC over TCP，旧系统共享的打印机常因此连不上（常见 0x00000709、0x0000011b）。设置 RpcUseNamedPipeProtocol = 1 改用以前的命名管道方式。",
                    Risk = "微软说这是 TCP 方式用不了时的备选做法，安全上不如默认方式。",
                    NotApplicable = win11 ? null : onlyWin11,
                    Setting = new RegistrySetting { Key = RpcPolicyKey, Name = "RpcUseNamedPipeProtocol", Value = 1 },
                },
                new PrinterFix
                {
                    Id = "driver-admin", Side = PrinterSide.Client, Code = "0x00000bcb",
                    Title = "允许普通用户安装打印机驱动",
                    Description = "2021 年 8 月以后的 Windows 更新规定只有管理员能从共享打印机装驱动，连接时会报 0x00000bcb 或一直要管理员密码。设置 RestrictDriverInstallationToAdministrators = 0 取消这个限制。",
                    Risk = "有安全风险：微软提醒这会让电脑容易被利用打印漏洞（PrintNightmare）攻击。只在可信的局域网里用，装好打印机后建议点“还原”。",
                    Setting = new RegistrySetting { Key = PointAndPrintKey, Name = "RestrictDriverInstallationToAdministrators", Value = 0 },
                },
            };
        }

        public static bool HasBackup => File.Exists(BackupFile) && ReadBackup().Count > 0;

        /// <summary>做选中的几项，返回每一项的结果（成功时为 null，失败时为原因）。最后重启一次打印服务。</summary>
        public static IReadOnlyList<KeyValuePair<PrinterFix, string>> Apply(IEnumerable<PrinterFix> fixes)
        {
            fixes = fixes.ToList();
            var results = new List<KeyValuePair<PrinterFix, string>>();
            var backup = ReadBackup();
            var restartSpooler = false;
            foreach (var fix in fixes)
            {
                if (fix.Id == SpoolerId)
                {
                    restartSpooler = true;
                    continue;
                }
                try
                {
                    var setting = fix.Setting;
                    if (!backup.ContainsKey(setting.Id))
                    {
                        backup[setting.Id] = setting.Read();
                        WriteBackup(backup);
                    }
                    setting.Write(setting.Value);
                    results.Add(new KeyValuePair<PrinterFix, string>(fix, null));
                    restartSpooler = true;
                }
                catch (Exception ex)
                {
                    results.Add(new KeyValuePair<PrinterFix, string>(fix, ex.Message));
                }
            }

            if (restartSpooler)
            {
                var spooler = fixes.FirstOrDefault(f => f.Id == SpoolerId);
                var clear = spooler != null;
                string error = null;
                try
                {
                    RestartSpooler(clear, backup);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                if (spooler != null)
                    results.Insert(0, new KeyValuePair<PrinterFix, string>(spooler, error));
                else if (error != null)
                    results.Add(new KeyValuePair<PrinterFix, string>(
                        new PrinterFix { Id = SpoolerId, Title = "重启打印服务" }, error + "（改动要重启电脑后才生效）"));
            }
            return results;
        }

        /// <summary>把改过的值全部改回去，再重启打印服务。返回没能还原的原因，全部成功时为 null。</summary>
        public static string Restore()
        {
            var backup = ReadBackup();
            var errors = new List<string>();
            foreach (var pair in backup.ToList())
            {
                var slash = pair.Key.LastIndexOf('\\');
                var setting = new RegistrySetting { Key = pair.Key.Substring(0, slash), Name = pair.Key.Substring(slash + 1) };
                try
                {
                    setting.Write(pair.Value);
                    backup.Remove(pair.Key);
                }
                catch (Exception ex)
                {
                    errors.Add(setting.Name + "：" + ex.Message);
                }
            }
            WriteBackup(backup);
            try
            {
                RestartSpooler(false, null);
            }
            catch (Exception ex)
            {
                errors.Add("重启打印服务：" + ex.Message);
            }
            return errors.Count == 0 ? null : string.Join("\n", errors);
        }

        /// <summary>停掉打印服务 →（清空排队的任务）→ 再启动。服务被禁用时改回自动启动，原来的值记进备份。</summary>
        private static void RestartSpooler(bool clearQueue, Dictionary<string, int?> backup)
        {
            if (backup != null)
            {
                var start = new RegistrySetting { Key = SpoolerKey, Name = "Start", Value = 2 };
                if (start.Read() == 4)
                {
                    if (!backup.ContainsKey(start.Id))
                    {
                        backup[start.Id] = 4;
                        WriteBackup(backup);
                    }
                    start.Write(2);
                }
            }

            using (var service = new ServiceController("Spooler"))
            {
                var timeout = TimeSpan.FromSeconds(30);
                if (service.Status != ServiceControllerStatus.Stopped)
                {
                    if (service.Status != ServiceControllerStatus.StopPending)
                        service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
                }
                if (clearQueue)
                    ClearQueue();
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, timeout);
            }
        }

        private static void ClearQueue()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool", "PRINTERS");
            if (!Directory.Exists(dir))
                return;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        // ---- 备份：每行“注册表路径\值名<TAB>原来的值（没有这个值时为 -）” ----

        internal static Dictionary<string, int?> ReadBackup()
        {
            try
            {
                return File.Exists(BackupFile) ? ParseBackup(File.ReadAllText(BackupFile)) : new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static void WriteBackup(Dictionary<string, int?> backup)
        {
            if (backup.Count == 0)
            {
                if (File.Exists(BackupFile))
                    File.Delete(BackupFile);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(BackupFile));
            File.WriteAllText(BackupFile, FormatBackup(backup));
        }

        internal static Dictionary<string, int?> ParseBackup(string text)
        {
            var result = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab <= 0)
                    continue;
                var id = line.Substring(0, tab);
                var value = line.Substring(tab + 1).Trim();
                // 只认这几个键，备份文件被改了也不会去动别的注册表
                if (!IsKnown(id))
                    continue;
                if (value == "-")
                    result[id] = null;
                else if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    result[id] = number;
            }
            return result;
        }

        internal static string FormatBackup(Dictionary<string, int?> backup) =>
            string.Concat(backup.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Key + "\t" + (p.Value?.ToString(CultureInfo.InvariantCulture) ?? "-") + "\r\n"));

        private static bool IsKnown(string id)
        {
            var known = new[]
            {
                PrintKey + @"\RpcAuthnLevelPrivacyEnabled",
                RpcPolicyKey + @"\RpcUseNamedPipeProtocol",
                RpcPolicyKey + @"\RpcProtocols",
                PointAndPrintKey + @"\RestrictDriverInstallationToAdministrators",
                SpoolerKey + @"\Start",
            };
            return known.Contains(id, StringComparer.OrdinalIgnoreCase);
        }
    }
}
