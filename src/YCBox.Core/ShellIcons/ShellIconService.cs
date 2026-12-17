using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using YCBox.Core.Rogue;

namespace YCBox.Core.ShellIcons
{
    public enum ShellIconPlace
    {
        /// <summary>“此电脑”里的图标（Explorer\MyComputer\NameSpace）。</summary>
        ThisPC,

        /// <summary>资源管理器左侧导航栏里固定的图标（Explorer\Desktop\NameSpace + System.IsPinnedToNameSpaceTree）。</summary>
        NavigationPane,
    }

    /// <summary>一个外壳图标。</summary>
    public sealed class ShellIconEntry
    {
        public ShellIconPlace Place { get; internal set; }

        /// <summary>HKCU 或 HKLM。</summary>
        public string Hive { get; internal set; }

        /// <summary>64 或 32（HKCU 不分，记作 64）。</summary>
        public string View { get; internal set; }

        public string Clsid { get; internal set; }
        public string Name { get; internal set; }

        /// <summary>注册的组件（InprocServer32），可能为空。</summary>
        public string ComponentPath { get; internal set; }

        /// <summary>网盘这类“代理文件夹”指向的文件夹（Instance\InitPropertyBag\TargetFolderPath），可能为空。</summary>
        public string TargetFolder { get; internal set; }

        /// <summary>图标资源（DefaultIcon），可能为空。</summary>
        public string IconValue { get; internal set; }

        /// <summary>按厂商规则认出的厂商（流氓软件克星规则）；认不出是 null。</summary>
        public string Vendor { get; internal set; }

        /// <summary>注册的程序已经不在了（软件卸载后留下的空图标）。</summary>
        public bool IsBroken { get; internal set; }

        /// <summary>已被 YCBox 隐藏（有备份，可以恢复）。</summary>
        public bool IsHidden { get; internal set; }

        /// <summary>隐藏时的备份目录。</summary>
        internal string BackupDir { get; set; }

        public string Location =>
            Hive + "\\" + (Place == ShellIconPlace.ThisPC ? ShellIconService.ThisPcPath : ShellIconService.DesktopPath) + "\\" + Clsid;

        public string ScopeText => Hive == "HKCU" ? "当前用户" : "所有用户 · " + View + " 位";

        public string Id => Place + "|" + Hive + "|" + View + "|" + Clsid.ToUpperInvariant();
    }

    /// <summary>
    /// 外壳图标：软件加到“此电脑”和资源管理器左侧导航栏里的图标（网盘、云文档等）。
    /// 按微软公开的注册表机制自己实现：
    /// “此电脑”的图标是 MyComputer\NameSpace 下的一个 CLSID 子项，隐藏 = 整个子项备份后删除，恢复 = 按备份重建；
    /// 导航栏的图标靠 CLSID 上的 System.IsPinnedToNameSpaceTree=1 固定，隐藏 = 改成 0，恢复 = 改回原值。
    /// Windows 自己的图标（公开的系统 CLSID，或组件在 Windows 目录且认不出第三方厂商）不列出，也不能处理。
    /// </summary>
    public sealed class ShellIconService
    {
        internal const string ThisPcPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace";
        internal const string DesktopPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace";
        internal const string ClassesPath = @"Software\Classes\CLSID";
        internal const string PinValue = "System.IsPinnedToNameSpaceTree";

        /// <summary>Windows 自带的外壳文件夹（微软文档公开的 CLSID）：此电脑里的用户文件夹、导航栏里的主文件夹/图库/OneDrive/库/网络等。</summary>
        internal static readonly HashSet<string> WindowsClsids = new HashSet<string>(new[]
        {
            "{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}", // 3D 对象
            "{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", // 桌面
            "{D3162B92-9365-467A-956B-92703ACA08AF}", // 文档
            "{A8CDFF1C-4878-43BE-B5FD-F8091C1C60D0}", // 文档（旧）
            "{088E3905-0323-4B02-9826-5D99428E115F}", // 下载
            "{374DE290-123F-4565-9164-39C4925E467B}", // 下载（旧）
            "{3DFDF296-DBEC-4FB4-81D1-6A3438BCF4DE}", // 音乐
            "{1CF1260C-4DD0-4EBB-811F-33C572699FDE}", // 音乐（旧）
            "{24AD3AD4-A569-4530-98E1-AB02F9417AA8}", // 图片
            "{3ADD1653-EB32-4CB0-BBD7-DFA0ABB5ACCA}", // 图片（旧）
            "{F86FA3AB-70D2-4FC7-9C99-FCBF05467F3A}", // 视频
            "{A0953C92-50DC-43BF-BE83-3742FED03C9C}", // 视频（旧）
            "{018D5C66-4533-4307-9B53-224DE2ED1FE6}", // OneDrive
            "{F874310E-B6B7-47DC-BC84-B9E6B38F5903}", // 主文件夹
            "{E88865EA-0E1C-4E20-9AA6-EDCD0212C87C}", // 图库
            "{031E4825-7B94-4DC3-B131-E946B44C8DD5}", // 库
            "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", // 网络
            "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", // 此电脑
            "{26EE0668-A00A-44D7-9371-BEB064C98683}", // 控制面板
            "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", // 控制面板（类别视图）
            "{21EC2020-3AEA-1069-A2DD-08002B30309D}", // 控制面板项
            "{645FF040-5081-101B-9F08-00AA002F954E}", // 回收站
            "{59031A47-3F72-44A7-89C5-5595FE6B30EE}", // 用户文件
            "{B4FB3F98-C1EA-428D-A78A-D1F5659CBA93}", // 家庭组
            "{D20EA4E1-3957-11D2-A40B-0C5020524153}", // 管理工具
            "{2227A280-3AEA-1069-A2DE-08002B30309D}", // 打印机
            "{1F4DE370-D627-11D1-BA4F-00A0C91EEDBA}", // 网络计算机
            "{208D2C60-3AEA-1069-A2D7-08002B30309D}", // 网上邻居（旧）
        }, StringComparer.OrdinalIgnoreCase);

        private readonly Func<string, string, RegistryKey> _openRoot;
        private readonly string _backupRoot;
        private readonly string _windowsDir;

        /// <summary>真实注册表，备份放在 %LocalAppData%\YCBox\ShellIcons。</summary>
        public ShellIconService()
            : this(OpenRealRoot, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "ShellIcons"),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows))
        {
        }

        /// <summary>openRoot(hive, view) 返回对应的注册表根（测试里换成 HKCU 下的临时项）。</summary>
        internal ShellIconService(Func<string, string, RegistryKey> openRoot, string backupRoot, string windowsDir)
        {
            _openRoot = openRoot;
            _backupRoot = backupRoot;
            _windowsDir = windowsDir;
        }

        public string BackupRoot => _backupRoot;

        private static RegistryKey OpenRealRoot(string hive, string view) =>
            RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
                view == "32" ? RegistryView.Registry32 : RegistryView.Registry64);

        /// <summary>要看的位置：当前用户（不分 32/64 位），所有用户的 64 位和 32 位（32 位系统只有一份）。</summary>
        private IEnumerable<(string Hive, string View)> Roots()
        {
            yield return ("HKCU", "64");
            yield return ("HKLM", "64");
            if (Environment.Is64BitOperatingSystem)
                yield return ("HKLM", "32");
        }

        // ---- 列出 ----

        /// <summary>列出第三方的外壳图标（含已被 YCBox 隐藏、可以恢复的）。systemCount 是不列出的 Windows 自带图标数。</summary>
        public List<ShellIconEntry> Enumerate(out int systemCount)
        {
            var list = new List<ShellIconEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            systemCount = 0;
            foreach (var (hive, view) in Roots())
            {
                foreach (var place in new[] { ShellIconPlace.ThisPC, ShellIconPlace.NavigationPane })
                {
                    foreach (var clsid in ListClsids(hive, view, place == ShellIconPlace.ThisPC ? ThisPcPath : DesktopPath))
                    {
                        var entry = Read(place, hive, view, clsid);
                        if (entry == null || !seen.Add(entry.Id))
                            continue;
                        if (IsWindows(entry))
                        {
                            systemCount++;
                            continue;
                        }
                        list.Add(entry);
                    }
                }
            }

            // 已隐藏的：“此电脑”的子项已经删了，导航栏的已经取消固定，要从备份里找回来
            foreach (var backup in LoadBackups())
            {
                var entry = backup.ToEntry();
                if (seen.Contains(entry.Id))
                {
                    // 图标又出现了（软件重新加了回来，或在别处恢复了）：按显示处理，旧备份没用了
                    DeleteBackup(backup.Dir);
                    continue;
                }
                seen.Add(entry.Id);
                list.Add(entry);
            }
            return list.OrderBy(e => e.Place).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private IEnumerable<string> ListClsids(string hive, string view, string path)
        {
            try
            {
                using (var root = _openRoot(hive, view))
                using (var key = root.OpenSubKey(path))
                {
                    if (key == null)
                        return new string[0];
                    return key.GetSubKeyNames().Select(NormalizeClsid).Where(c => c != null).ToList();
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return new string[0];
            }
        }

        internal static string NormalizeClsid(string text) =>
            Guid.TryParseExact((text ?? "").Trim(), "B", out var guid) ? guid.ToString("B").ToUpperInvariant() : null;

        private ShellIconEntry Read(ShellIconPlace place, string hive, string view, string clsid)
        {
            try
            {
                using (var root = _openRoot(hive, view))
                using (var item = root.OpenSubKey((place == ShellIconPlace.ThisPC ? ThisPcPath : DesktopPath) + "\\" + clsid))
                {
                    if (item == null)
                        return null;
                    var entry = new ShellIconEntry { Place = place, Hive = hive, View = view, Clsid = clsid };
                    var name = item.GetValue("") as string;
                    var classKey = FindClass(hive, view, clsid, out var classHive, out var classView);
                    using (classKey)
                    {
                        if (place == ShellIconPlace.NavigationPane)
                        {
                            // 导航栏只看固定了的；取消固定的只有 YCBox 自己隐藏的才列出（从备份里来）
                            var pinned = FindPin(hive, view, clsid, out _, out _, out var pin) && pin != 0;
                            if (!pinned)
                                return null;
                        }
                        if (classKey != null)
                        {
                            if (string.IsNullOrWhiteSpace(name))
                                name = classKey.GetValue("") as string;
                            var localized = classKey.GetValue("LocalizedString") as string;
                            if (!string.IsNullOrWhiteSpace(localized))
                                name = localized;
                            entry.ComponentPath = ReadDefault(classKey, "InprocServer32") ?? ReadDefault(classKey, "LocalServer32");
                            entry.IconValue = ReadDefault(classKey, "DefaultIcon");
                            using (var bag = classKey.OpenSubKey(@"Instance\InitPropertyBag"))
                                entry.TargetFolder = Expand(bag?.GetValue("TargetFolderPath") as string);
                        }
                    }
                    entry.Name = string.IsNullOrWhiteSpace(name) ? clsid : ResolveIndirect(name.Trim());
                    entry.IsBroken = classKey == null || IsMissingFile(entry.ComponentPath);
                    entry.Vendor = RogueRules.MatchVendor(entry.Name, entry.ComponentPath, entry.TargetFolder, IconPath(entry.IconValue), CompanyOf(entry.ComponentPath));
                    return entry;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// Windows 自带：公开的系统 CLSID；或组件在 Windows 目录、又认不出第三方厂商、也没指向 Windows 目录外的文件夹或图标。
        /// （有的网盘借用 Windows 目录里的系统组件当宿主，所以不能只看组件路径。）
        /// </summary>
        internal bool IsWindows(ShellIconEntry entry)
        {
            if (WindowsClsids.Contains(entry.Clsid))
                return true;
            if (entry.Vendor != null)
                return false;
            var company = CompanyOf(entry.ComponentPath);
            if (company != null && company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 && !InWindows(entry.ComponentPath))
                return true;
            if (!InWindows(entry.ComponentPath))
                return false;
            var icon = IconPath(entry.IconValue);
            var outsideIcon = !string.IsNullOrEmpty(icon) && !InWindows(icon);
            // 网盘的代理文件夹指向自己的同步目录；OneDrive（含工作或学校账户，CLSID 不固定）是 Windows 自带的
            var folder = entry.TargetFolder?.TrimEnd('\\');
            var outsideFolder = !string.IsNullOrEmpty(folder) && !InWindows(folder) &&
                                !Path.GetFileName(folder).StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase);
            return !outsideIcon && !outsideFolder;
        }

        private bool InWindows(string path) =>
            !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(_windowsDir) &&
            path.StartsWith(_windowsDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        /// <summary>找 CLSID 的注册信息：先同一位置，再当前用户、所有用户 64/32 位。</summary>
        private RegistryKey FindClass(string hive, string view, string clsid, out string foundHive, out string foundView)
        {
            foreach (var (h, v) in new[] { (hive, view) }.Concat(Roots()))
            {
                try
                {
                    using (var root = _openRoot(h, v))
                    {
                        var key = root.OpenSubKey(ClassesPath + "\\" + clsid);
                        if (key != null)
                        {
                            foundHive = h;
                            foundView = v;
                            return key;
                        }
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
                {
                }
            }
            foundHive = foundView = null;
            return null;
        }

        /// <summary>找写着 System.IsPinnedToNameSpaceTree 的 CLSID 注册信息（当前用户的优先，和资源管理器读取顺序一致）。</summary>
        private bool FindPin(string hive, string view, string clsid, out string pinHive, out string pinView, out int pin)
        {
            foreach (var (h, v) in new[] { ("HKCU", "64"), (hive, view) }.Concat(Roots()).Distinct())
            {
                try
                {
                    using (var root = _openRoot(h, v))
                    using (var key = root.OpenSubKey(ClassesPath + "\\" + clsid))
                    {
                        var value = key?.GetValue(PinValue);
                        if (value is int number)
                        {
                            pinHive = h;
                            pinView = v;
                            pin = number;
                            return true;
                        }
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
                {
                }
            }
            pinHive = pinView = null;
            pin = 0;
            return false;
        }

        private static string ReadDefault(RegistryKey parent, string sub)
        {
            using (var key = parent.OpenSubKey(sub))
            {
                var value = key?.GetValue("") as string;
                return string.IsNullOrWhiteSpace(value) ? null : Expand(value.Trim().Trim('"'));
            }
        }

        private static string Expand(string value) => string.IsNullOrWhiteSpace(value) ? null : Environment.ExpandEnvironmentVariables(value.Trim());

        /// <summary>DefaultIcon 的“路径,序号”里取出路径。</summary>
        internal static string IconPath(string iconValue)
        {
            if (string.IsNullOrWhiteSpace(iconValue))
                return null;
            var text = iconValue.Trim();
            var comma = text.LastIndexOf(',');
            if (comma > 0 && int.TryParse(text.Substring(comma + 1).Trim(), out _))
                text = text.Substring(0, comma);
            return Expand(text.Trim().Trim('"'));
        }

        /// <summary>只认完整路径：没写目录的（如 shell32.dll）由系统去找，不算失效。</summary>
        private static bool IsMissingFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
                return false;
            try
            {
                return !File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string CompanyOf(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !File.Exists(path))
                    return null;
                var company = FileVersionInfo.GetVersionInfo(path).CompanyName;
                return string.IsNullOrWhiteSpace(company) ? null : company.Trim();
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);

        /// <summary>“@shell32.dll,-1234” 这种写法换成真正的文字。</summary>
        internal static string ResolveIndirect(string name)
        {
            if (!name.StartsWith("@", StringComparison.Ordinal))
                return name;
            try
            {
                var sb = new StringBuilder(512);
                if (SHLoadIndirectString(name, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0)
                    return sb.ToString();
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
            }
            return name;
        }

        // ---- 隐藏 / 恢复 ----

        /// <summary>备份后隐藏。失败抛 InvalidOperationException（消息给用户看），注册表保持原样。</summary>
        public void Hide(ShellIconEntry entry)
        {
            if (entry.IsHidden)
                return;
            if (IsWindows(entry))
                throw new InvalidOperationException("这是 Windows 自带的图标，不能处理。");
            var backup = new ShellIconBackup
            {
                Place = entry.Place.ToString(), Hive = entry.Hive, View = entry.View, Clsid = entry.Clsid, Name = entry.Name,
                Vendor = entry.Vendor, ComponentPath = entry.ComponentPath, IconValue = entry.IconValue,
                CreatedAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            };
            Run(() =>
            {
                using (var root = _openRoot(entry.Hive, entry.View))
                {
                    if (entry.Place == ShellIconPlace.ThisPC)
                    {
                        using (var parent = root.OpenSubKey(ThisPcPath, true))
                        using (var item = parent?.OpenSubKey(entry.Clsid))
                        {
                            if (item == null)
                                throw new InvalidOperationException("这个图标已经不在了，请刷新。");
                            backup.Tree = RegistryTreeNode.Capture(item, entry.Clsid);
                        }
                        backup.Dir = SaveBackup(backup);
                        using (var parent = root.OpenSubKey(ThisPcPath, true))
                            parent.DeleteSubKeyTree(entry.Clsid, false);
                    }
                    else
                    {
                        if (!FindPin(entry.Hive, entry.View, entry.Clsid, out var pinHive, out var pinView, out var pin) || pin == 0)
                            throw new InvalidOperationException("这个图标已经不在导航栏里了，请刷新。");
                        backup.PinHive = pinHive;
                        backup.PinView = pinView;
                        backup.PinValue = pin;
                        backup.Dir = SaveBackup(backup);
                        using (var pinRoot = _openRoot(pinHive, pinView))
                        using (var key = pinRoot.OpenSubKey(ClassesPath + "\\" + entry.Clsid, true))
                            key.SetValue(PinValue, 0, RegistryValueKind.DWord);
                    }
                }
            });
            entry.IsHidden = true;
            entry.BackupDir = backup.Dir;
            NotifyExplorer();
        }

        /// <summary>按备份恢复，成功后删掉备份。</summary>
        public void Restore(ShellIconEntry entry)
        {
            if (!entry.IsHidden || string.IsNullOrEmpty(entry.BackupDir))
                return;
            var backup = ReadBackup(entry.BackupDir) ?? throw new InvalidOperationException("找不到这个图标的备份，没法恢复。");
            Run(() =>
            {
                if (entry.Place == ShellIconPlace.ThisPC)
                {
                    if (backup.Tree == null)
                        throw new InvalidOperationException("备份是空的，没法恢复。");
                    using (var root = _openRoot(entry.Hive, entry.View))
                    using (var parent = root.CreateSubKey(ThisPcPath, true))
                        backup.Tree.Restore(parent);
                }
                else
                {
                    using (var root = _openRoot(backup.PinHive, backup.PinView))
                    using (var key = root.CreateSubKey(ClassesPath + "\\" + entry.Clsid, true))
                        key.SetValue(PinValue, backup.PinValue, RegistryValueKind.DWord);
                }
            });
            DeleteBackup(entry.BackupDir);
            entry.IsHidden = false;
            entry.BackupDir = null;
            NotifyExplorer();
        }

        private static void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
            {
                throw new InvalidOperationException("没有权限修改这个图标（可能被安全软件保护了）。");
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException("修改注册表失败：" + ex.Message);
            }
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        /// <summary>通知资源管理器刷新（此电脑窗口按 F5 或重新打开就能看到变化；导航栏有时要重启资源管理器）。</summary>
        private static void NotifyExplorer()
        {
            try
            {
                const int SHCNE_ASSOCCHANGED = 0x08000000;
                SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
            }
        }

        // ---- 备份文件 ----

        public sealed class ShellIconBackup
        {
            public string Place { get; set; }
            public string Hive { get; set; }
            public string View { get; set; }
            public string Clsid { get; set; }
            public string Name { get; set; }
            public string Vendor { get; set; }
            public string ComponentPath { get; set; }
            public string IconValue { get; set; }
            public string CreatedAt { get; set; }
            public RegistryTreeNode Tree { get; set; }
            public string PinHive { get; set; }
            public string PinView { get; set; }
            public int PinValue { get; set; }

            [System.Text.Json.Serialization.JsonIgnore]
            public string Dir { get; set; }

            internal ShellIconEntry ToEntry() => new ShellIconEntry
            {
                Place = string.Equals(Place, nameof(ShellIconPlace.NavigationPane), StringComparison.Ordinal) ? ShellIconPlace.NavigationPane : ShellIconPlace.ThisPC,
                Hive = Hive, View = View, Clsid = NormalizeClsid(Clsid) ?? Clsid, Name = Name, Vendor = Vendor,
                ComponentPath = ComponentPath, IconValue = IconValue, IsHidden = true, BackupDir = Dir,
            };
        }

        private const string BackupFile = "backup.json";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private string SaveBackup(ShellIconBackup backup)
        {
            var dir = Path.Combine(_backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, BackupFile), JsonSerializer.SerializeToUtf8Bytes(backup, JsonOptions));
            return dir;
        }

        private static ShellIconBackup ReadBackup(string dir)
        {
            try
            {
                var backup = JsonSerializer.Deserialize<ShellIconBackup>(File.ReadAllBytes(Path.Combine(dir, BackupFile)));
                if (backup == null || NormalizeClsid(backup.Clsid) == null || (backup.Hive != "HKCU" && backup.Hive != "HKLM"))
                    return null;
                backup.Dir = dir;
                return backup;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                return null;
            }
        }

        private IEnumerable<ShellIconBackup> LoadBackups()
        {
            if (!Directory.Exists(_backupRoot))
                return new ShellIconBackup[0];
            return Directory.GetDirectories(_backupRoot).OrderBy(d => d, StringComparer.Ordinal).Select(ReadBackup).Where(b => b != null).ToList();
        }

        private static void DeleteBackup(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
    }
}
