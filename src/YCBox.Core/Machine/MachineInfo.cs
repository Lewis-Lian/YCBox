using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace YCBox.Core.Machine
{
    /// <summary>首页“电脑配置”的一行：名称、主要内容、补充说明（可以没有）。</summary>
    public sealed class MachineSpec
    {
        public MachineSpec(string label, string value, string detail = null)
        {
            Label = label;
            Value = value;
            Detail = detail;
        }

        public string Label { get; }

        /// <summary>主要内容；有几样东西（几块硬盘、几张显卡）时一样一行。</summary>
        public string Value { get; }

        public string Detail { get; }
    }

    /// <summary>
    /// 读本机配置：用 WMI（Win7 起都有）和注册表，只读不改。每一样单独读，读不到的写“没有读到”，不影响其他几样。
    /// </summary>
    public static class MachineInfo
    {
        public const string Unknown = "没有读到";

        public static List<MachineSpec> Read()
        {
            return new List<MachineSpec>
            {
                Safe("电脑型号", ReadModel),
                Safe("操作系统", ReadOs),
                Safe("处理器", ReadCpu),
                Safe("主板", ReadBoard),
                Safe("内存", ReadMemory),
                Safe("显卡", ReadGpu),
                Safe("硬盘", ReadDisks),
                Safe("显示器", ReadMonitors),
            };
        }

        /// <summary>复制到剪贴板的文字：一行一项。</summary>
        public static string ToText(IEnumerable<MachineSpec> specs) =>
            string.Join(Environment.NewLine, specs.Select(s =>
                s.Label + "：" + (s.Value ?? "").Replace("\n", "；") + (string.IsNullOrEmpty(s.Detail) ? "" : "（" + s.Detail + "）")));

        private static MachineSpec Safe(string label, Func<MachineSpec> read)
        {
            try
            {
                var spec = read();
                return spec == null || string.IsNullOrWhiteSpace(spec.Value) ? new MachineSpec(label, Unknown) : spec;
            }
            catch (Exception)
            {
                return new MachineSpec(label, Unknown);
            }
        }

        private static List<ManagementObject> Query(string wql, string scope = null)
        {
            using (var searcher = scope == null ? new ManagementObjectSearcher(wql) : new ManagementObjectSearcher(scope, wql))
            {
                searcher.Options.Timeout = TimeSpan.FromSeconds(10);
                return searcher.Get().Cast<ManagementObject>().ToList();
            }
        }

        private static string Str(ManagementBaseObject o, string name)
        {
            try
            {
                return Clean(Convert.ToString(o[name], CultureInfo.InvariantCulture));
            }
            catch (ManagementException)
            {
                return null; // 旧系统上没有这个属性
            }
        }

        private static long Num(ManagementBaseObject o, string name)
        {
            try
            {
                var v = o[name];
                return v == null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        // ---- 各项 ----

        private static MachineSpec ReadModel()
        {
            var cs = Query("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
            if (cs == null)
                return null;
            return new MachineSpec("电脑型号", JoinVendor(Str(cs, "Manufacturer"), Str(cs, "Model")));
        }

        private static MachineSpec ReadOs()
        {
            var os = Query("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem").FirstOrDefault();
            if (os == null)
                return null;
            var caption = Str(os, "Caption")?.Replace("Microsoft ", "");
            var arch = Str(os, "OSArchitecture");
            var bits = arch != null && arch.Contains("64") ? "64 位" : arch != null ? "32 位" : null;
            string display = null;
            int ubr = 0;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (key != null)
                {
                    display = Clean(key.GetValue("DisplayVersion") as string) ?? Clean(key.GetValue("ReleaseId") as string);
                    if (key.GetValue("UBR") is int u)
                        ubr = u;
                }
            }
            var build = Str(os, "BuildNumber");
            var detail = string.Join(" · ", new[]
            {
                display,
                bits,
                build == null ? null : "版本号 " + build + (ubr > 0 ? "." + ubr : ""),
            }.Where(s => !string.IsNullOrEmpty(s)));
            return new MachineSpec("操作系统", caption, detail);
        }

        private static MachineSpec ReadCpu()
        {
            var cpus = Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            if (cpus.Count == 0)
                return null;
            var name = CleanCpuName(Str(cpus[0], "Name"));
            var cores = cpus.Sum(c => Num(c, "NumberOfCores"));
            var threads = cpus.Sum(c => Num(c, "NumberOfLogicalProcessors"));
            var value = cpus.Count > 1 ? name + " × " + cpus.Count : name;
            return new MachineSpec("处理器", value, CoreText(cores, threads));
        }

        private static MachineSpec ReadBoard()
        {
            var board = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
            if (board == null)
                return null;
            string bios = null;
            try
            {
                var b = Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
                if (b != null)
                {
                    var date = Str(b, "ReleaseDate");
                    bios = "BIOS " + Str(b, "SMBIOSBIOSVersion") + (date != null && date.Length >= 8 ? "（" + date.Substring(0, 4) + "-" + date.Substring(4, 2) + "-" + date.Substring(6, 2) + "）" : "");
                }
            }
            catch (Exception)
            {
            }
            return new MachineSpec("主板", JoinVendor(Str(board, "Manufacturer"), Str(board, "Product")), bios);
        }

        private static MachineSpec ReadMemory()
        {
            var sticks = Query("SELECT * FROM Win32_PhysicalMemory");
            var total = sticks.Sum(s => Num(s, "Capacity"));
            if (total <= 0)
            {
                var cs = Query("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem").FirstOrDefault();
                total = cs == null ? 0 : Num(cs, "TotalPhysicalMemory");
                return total <= 0 ? null : new MachineSpec("内存", FormatMemory(total));
            }
            var type = sticks.Select(s => MemoryTypeName((int)Num(s, "SMBIOSMemoryType"), (int)Num(s, "MemoryType"))).FirstOrDefault(t => t != null);
            var speed = sticks.Select(s => Num(s, "ConfiguredClockSpeed")).Where(v => v > 0).DefaultIfEmpty(0).Max();
            if (speed <= 0)
                speed = sticks.Select(s => Num(s, "Speed")).Where(v => v > 0).DefaultIfEmpty(0).Max();
            var value = FormatMemory(total) + (type == null ? "" : " " + type) + (speed > 0 ? " " + speed + " MHz" : "");
            var groups = sticks.GroupBy(s => Num(s, "Capacity")).Where(g => g.Key > 0)
                .Select(g => g.Count() + " × " + FormatMemory(g.Key));
            var makers = sticks.Select(s => MemoryMaker(Str(s, "Manufacturer"))).Where(m => m != null).Distinct().ToList();
            var detail = string.Join("、", groups) + (makers.Count > 0 ? " · " + string.Join("、", makers) : "");
            return new MachineSpec("内存", value, detail);
        }

        private static MachineSpec ReadGpu()
        {
            var cards = Query("SELECT Name, AdapterRAM, PNPDeviceID, CurrentHorizontalResolution, CurrentVerticalResolution FROM Win32_VideoController")
                .Where(c => !string.IsNullOrEmpty(Str(c, "Name")))
                .ToList();
            // 远程桌面、虚拟显示器之类的软件“显卡”，有真显卡时不列
            var real = cards.Where(c => !IsVirtualAdapter(Str(c, "Name"), Str(c, "PNPDeviceID"))).ToList();
            if (real.Count > 0)
                cards = real;
            if (cards.Count == 0)
                return null;
            var memory = AdapterMemoryFromRegistry();
            var lines = cards.Select(c =>
            {
                var name = Str(c, "Name");
                memory.TryGetValue(name, out var bytes);
                if (bytes <= 0)
                {
                    var ram = Num(c, "AdapterRAM") & 0xFFFFFFFFL; // WMI 里是 32 位，超过 4 GB 不准，只在注册表读不到时用
                    bytes = ram >= 4L * 1024 * 1024 * 1024 - 1024 * 1024 ? 0 : ram;
                }
                return name + (bytes >= 256L * 1024 * 1024 ? "（" + FormatMemory(bytes) + "）" : "");
            }).Distinct();
            return new MachineSpec("显卡", string.Join("\n", lines));
        }

        private static MachineSpec ReadDisks()
        {
            List<string> lines = null;
            try
            {
                // Win8 起有存储管理 API，能分出固态硬盘和机械硬盘
                lines = Query("SELECT FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk", @"\\.\root\Microsoft\Windows\Storage")
                    .Where(d => Num(d, "Size") > 0)
                    .Select(d => DiskLine(Str(d, "FriendlyName"), Num(d, "Size"), DiskKind((int)Num(d, "MediaType"), (int)Num(d, "BusType"))))
                    .ToList();
            }
            catch (Exception)
            {
            }
            if (lines == null || lines.Count == 0)
            {
                lines = Query("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive")
                    .Where(d => Num(d, "Size") > 0)
                    .Select(d => DiskLine(Str(d, "Model"), Num(d, "Size"), string.Equals(Str(d, "InterfaceType"), "USB", StringComparison.OrdinalIgnoreCase) ? "USB" : null))
                    .ToList();
            }
            return lines.Count == 0 ? null : new MachineSpec("硬盘", string.Join("\n", lines));
        }

        private static MachineSpec ReadMonitors()
        {
            var names = new List<string>();
            try
            {
                foreach (var m in Query("SELECT UserFriendlyName, ManufacturerName FROM WmiMonitorID", @"\\.\root\wmi"))
                {
                    var name = DecodeEdid(m["UserFriendlyName"] as ushort[]);
                    var maker = DecodeEdid(m["ManufacturerName"] as ushort[]);
                    var text = name ?? maker;
                    if (name != null && maker != null && !name.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
                        text = maker + " " + name;
                    if (text != null)
                        names.Add(text);
                }
            }
            catch (Exception)
            {
            }
            string resolution = null;
            try
            {
                var c = Query("SELECT CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController")
                    .FirstOrDefault(v => Num(v, "CurrentHorizontalResolution") > 0);
                if (c != null)
                {
                    var hz = Num(c, "CurrentRefreshRate");
                    resolution = Num(c, "CurrentHorizontalResolution") + " × " + Num(c, "CurrentVerticalResolution") + (hz > 1 ? " · " + hz + " Hz" : "");
                }
            }
            catch (Exception)
            {
            }
            if (names.Count == 0 && resolution == null)
                return null;
            return new MachineSpec("显示器", names.Count > 0 ? string.Join("\n", names) : resolution, names.Count > 0 ? resolution : null);
        }

        // ---- 注册表里的显存（WMI 的 AdapterRAM 最多 4 GB） ----

        private static Dictionary<string, long> AdapterMemoryFromRegistry()
        {
            var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null)
                        return result;
                    foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
                    {
                        try
                        {
                            using (var key = cls.OpenSubKey(sub))
                            {
                                var desc = key?.GetValue("DriverDesc") as string;
                                if (string.IsNullOrEmpty(desc))
                                    continue;
                                var bytes = RegistryBytes(key.GetValue("HardwareInformation.qwMemorySize")) ?? RegistryBytes(key.GetValue("HardwareInformation.MemorySize"));
                                if (bytes > 0 && (!result.TryGetValue(desc, out var old) || bytes > old))
                                    result[desc] = bytes.Value;
                            }
                        }
                        catch (Exception)
                        {
                            // 有的子键没有读取权限（如 Properties），跳过
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return result;
        }

        private static long? RegistryBytes(object value)
        {
            switch (value)
            {
                case long l: return l;
                case int i: return (uint)i;
                case byte[] b when b.Length >= 8: return BitConverter.ToInt64(b, 0);
                case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                default: return null;
            }
        }

        // ---- 格式化（单元测试覆盖） ----

        private static readonly Regex Spaces = new Regex(@"\s+");

        internal static string Clean(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
                return null;
            s = Spaces.Replace(s.Trim(), " ");
            // 厂商没填的占位文字
            var lower = s.ToLowerInvariant();
            if (lower == "to be filled by o.e.m." || lower == "default string" || lower == "system product name" || lower == "system manufacturer"
                || lower == "not applicable" || lower == "none" || lower == "unknown" || lower == "o.e.m." || lower == "oem")
                return null;
            return s;
        }

        /// <summary>去掉 (R)、(TM)、“CPU @ 2.90GHz”里多余的部分和多余空格。</summary>
        internal static string CleanCpuName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;
            name = Regex.Replace(name, @"\((R|TM|tm|r)\)|®|™", "");
            name = Regex.Replace(name, @"\s+CPU\s+@", " @");
            name = Regex.Replace(name, @"\s+\d+-Core Processor\s*$", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\s+Processor\s*$", "", RegexOptions.IgnoreCase);
            return Spaces.Replace(name, " ").Trim();
        }

        internal static string CoreText(long cores, long threads)
        {
            if (cores <= 0)
                return null;
            return cores + " 核" + (threads > 0 && threads != cores ? " " + threads + " 线程" : "");
        }

        /// <summary>内存、显存：按 1024 进位，整数 GB 不带小数。</summary>
        internal static string FormatMemory(long bytes)
        {
            const double gb = 1024.0 * 1024 * 1024;
            if (bytes < gb)
                return Math.Round(bytes / 1024.0 / 1024) + " MB";
            var v = bytes / gb;
            return (Math.Abs(v - Math.Round(v)) < 0.05 ? Math.Round(v).ToString(CultureInfo.InvariantCulture) : v.ToString("0.#", CultureInfo.InvariantCulture)) + " GB";
        }

        /// <summary>硬盘：按厂商的 1000 进位（512 GB、1 TB），和盒子上写的一致。</summary>
        internal static string FormatDiskSize(long bytes)
        {
            var gb = bytes / 1e9;
            if (gb >= 1000)
            {
                var tb = gb / 1000;
                return (tb >= 10 ? Math.Round(tb).ToString(CultureInfo.InvariantCulture) : tb.ToString("0.#", CultureInfo.InvariantCulture)) + " TB";
            }
            return Math.Round(gb).ToString(CultureInfo.InvariantCulture) + " GB";
        }

        /// <summary>SMBIOS 内存类型（Win10 起 SMBIOSMemoryType 才准），读不到再看老的 MemoryType。</summary>
        internal static string MemoryTypeName(int smbios, int legacy)
        {
            switch (smbios)
            {
                case 18: return "DDR";
                case 19: return "DDR2";
                case 24: return "DDR3";
                case 26: return "DDR4";
                case 27: return "LPDDR";
                case 28: return "LPDDR2";
                case 29: return "LPDDR3";
                case 30: return "LPDDR4";
                case 34: return "DDR5";
                case 35: return "LPDDR5";
            }
            switch (legacy)
            {
                case 20: return "DDR";
                case 21: return "DDR2";
                case 24: return "DDR3";
                case 26: return "DDR4";
            }
            return null;
        }

        /// <summary>MSFT_PhysicalDisk：MediaType 3 机械、4 固态；BusType 17 NVMe、7 USB。</summary>
        internal static string DiskKind(int mediaType, int busType)
        {
            if (busType == 7)
                return "USB";
            if (busType == 17)
                return "NVMe 固态";
            if (mediaType == 4)
                return "固态";
            if (mediaType == 3)
                return "机械";
            return null;
        }

        private static string DiskLine(string model, long size, string kind) =>
            (model ?? "硬盘") + "（" + FormatDiskSize(size) + (kind == null ? "" : " · " + kind) + "）";

        internal static string JoinVendor(string maker, string model)
        {
            if (model == null)
                return maker;
            if (maker == null || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
                return model;
            // “LENOVO”“ASUSTeK COMPUTER INC.” 这类全称只留第一个词
            var shortMaker = maker.Split(' ')[0].TrimEnd(',', '.');
            if (model.StartsWith(shortMaker, StringComparison.OrdinalIgnoreCase))
                return model;
            return shortMaker + " " + model;
        }

        /// <summary>内存条厂商：WMI 里常是 JEDEC 编号或空，认不出就不显示。</summary>
        internal static string MemoryMaker(string raw)
        {
            raw = Clean(raw);
            if (raw == null || Regex.IsMatch(raw, @"^[0-9A-Fa-f]{4,}$") || raw.StartsWith("Manufacturer", StringComparison.OrdinalIgnoreCase))
            {
                switch (raw?.ToUpperInvariant())
                {
                    case "80CE": case "CE00": case "80CE000080CE": return "三星";
                    case "80AD": case "AD00": case "80AD000080AD": return "SK 海力士";
                    case "802C": case "2C00": case "802C0000802C": return "美光";
                    case "859B": return "英睿达";
                    case "0198": case "9801": return "金士顿";
                }
                return null;
            }
            return raw;
        }

        internal static bool IsVirtualAdapter(string name, string pnp)
        {
            if (pnp != null && pnp.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase))
                return true;
            var n = name ?? "";
            return n.IndexOf("Remote Display", StringComparison.OrdinalIgnoreCase) >= 0
                   || n.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0
                   || n.IndexOf("Mirage", StringComparison.OrdinalIgnoreCase) >= 0
                   || n.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static string DecodeEdid(ushort[] chars)
        {
            if (chars == null)
                return null;
            var s = new string(chars.TakeWhile(c => c != 0).Select(c => (char)c).ToArray());
            return Clean(s);
        }
    }
}
