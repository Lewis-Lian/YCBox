using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// 残留扫描的范围和名字匹配。思路参考 Bulk Crap Uninstaller（Apache 2.0）：
    /// 按软件名 / 厂商名在常见位置找同名文件夹和注册表键，每条线索加减分，分数够高才默认勾选。
    /// 这里的规则更保守：被别的软件用着的位置直接不列出，系统和公共目录永远不碰。
    /// </summary>
    internal static class LeftoverRules
    {
        /// <summary>这些名字的文件夹 / 注册表键是公共的，绝不当成某个软件的残留。</summary>
        internal static readonly HashSet<string> NameBlacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Microsoft Games", "Microsoft Shared", "Temp", "Tmp", "Programs", "Common", "Common Files", "Clients", "Downloads",
            "Desktop", "Documents", "Internet Explorer", "Windows", "Windows NT", "Windows Photo Viewer", "Windows Mail", "Windows Defender",
            "Windows Media Player", "Windows Sidebar", "Windows Portable Devices", "Windows Security", "Uninstall Information",
            "Reference Assemblies", "InstallShield Installation Information", "Installer", "winsxs", "WindowsApps", "WindowsPowerShell",
            "DirectX", "DirectXRedist", "Package Cache", "Packages", "Start Menu", "Startup", "Administrative Tools", "Accessories",
            "Maintenance", "System Tools", "Accessibility", "Crashpad", "CrashDumps", "Cache", "Caches", "Logs", "Log",
            "Wow6432Node", "Classes", "RegisteredApplications", "Policies", "ODBC", "Intel", "Khronos", "Ssl", "Mozilla", "Google",
            "Apple Inc.", "Apple Computer, Inc.", "NVIDIA Corporation", "AMD", "ATI", "Realtek", "Oracle", "Java", "Python",
            "dotnet", ".NET", "NuGet", "Application Data", "History", "Local Settings", "VirtualStore", "ProgramData", "Users",
            "Public", "Default", "All Users", "Program Files", "Program Files (x86)", "Games", "Software", "Tools", "Apps", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "PeerDistRepub", "PlaceholderTileLogoFolder",
            "Publishers", "IsolatedStorage", "SquirrelTemp", "pip", "npm", "npm-cache", "Adobe", "Steam", "Tencent", "Baidu", "Alibaba",
        };

        /// <summary>即使是厂商名，也不进去找（里面全是系统和公共的东西）。</summary>
        internal static readonly HashSet<string> NoDescend = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Windows", "Windows NT", "Classes", "Wow6432Node", "Policies", "Clients", "RegisteredApplications", "Programs",
        };

        /// <summary>装软件用的普通容器文件夹名，不能当厂商名。</summary>
        internal static readonly HashSet<string> GenericContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "program files", "program files (x86)", "programs", "games", "software", "tools", "apps", "application", "applications", "soft", "软件",
        };

        /// <summary>名字太笼统，即使和软件名对上也要减分。</summary>
        internal static readonly HashSet<string> QuestionableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "install", "settings", "config", "configuration", "users", "data", "update", "updater", "app", "bin", "plugins", "resources",
        };

        private static List<string> _roots;
        private static List<string> _knownFolders;

        /// <summary>找残留文件夹的位置：Program Files、ProgramData、AppData（Roaming / Local / LocalLow）、开始菜单。</summary>
        internal static IReadOnlyList<string> FolderRoots
        {
            get
            {
                if (_roots != null)
                    return _roots;
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var list = new List<string>
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    ProgramFilesX86(),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    local,
                    string.IsNullOrEmpty(local) ? null : Path.Combine(Path.GetDirectoryName(local) ?? "", "LocalLow"),
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                };
                _roots = list.Where(p => !string.IsNullOrEmpty(p)).Select(Full).Where(p => p != null && Directory.Exists(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return _roots;
            }
        }

        internal static string ProgramFilesX86()
        {
            var x86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            return string.IsNullOrEmpty(x86) ? null : x86;
        }

        /// <summary>系统的特殊文件夹（桌面、文档、AppData 本身……）：它们自己永远不是残留。</summary>
        private static List<string> KnownFolders
        {
            get
            {
                if (_knownFolders != null)
                    return _knownFolders;
                var list = new List<string>();
                foreach (Environment.SpecialFolder f in Enum.GetValues(typeof(Environment.SpecialFolder)))
                {
                    try
                    {
                        var p = Environment.GetFolderPath(f);
                        if (!string.IsNullOrEmpty(p))
                            list.Add(Full(p));
                    }
                    catch (Exception)
                    {
                    }
                }
                list.Add(Full(Environment.GetEnvironmentVariable("CommonProgramFiles")));
                list.Add(Full(Environment.GetEnvironmentVariable("CommonProgramFiles(x86)")));
                list.Add(Full(Environment.GetEnvironmentVariable("CommonProgramW6432")));
                list.Add(Full(ProgramFilesX86()));
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    list.Add(Full(Path.Combine(profile, "AppData")));
                    list.Add(Full(Path.Combine(profile, "Downloads")));
                }
                _knownFolders = list.Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return _knownFolders;
            }
        }

        internal static string Full(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            try
            {
                return Path.GetFullPath(path).TrimEnd('\\');
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>系统目录、特殊文件夹、找残留的根目录本身：整个都不能当残留。</summary>
        internal static bool IsSharedRoot(string path)
        {
            var full = Full(path);
            if (full == null || full.Length <= 3)
                return true;
            var windows = Full(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (windows != null && AppScanner.IsUnder(full, windows))
                return true;
            return KnownFolders.Any(k => string.Equals(k, full, StringComparison.OrdinalIgnoreCase))
                   || FolderRoots.Any(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 文件夹能不能作为残留删除：必须在某个查找位置的里面（不能是位置本身），不在系统目录里，
        /// 不是公共名字，也不是目录联接（联接指向别处，删了会误伤）。
        /// </summary>
        /// <param name="installLocation">
        /// 软件自己登记的安装位置：它可能不在常见位置（例如 D:\Games\xxx），也允许删除，
        /// 但仍然不能是盘符根目录、系统或公共目录。
        /// </param>
        internal static bool IsDeletableFolder(string path, bool installLocation = false)
        {
            var full = Full(path);
            if (full == null || IsSharedRoot(full))
                return false;
            if (!installLocation && !FolderRoots.Any(r => AppScanner.IsUnder(full, r)))
                return false;
            if (NameBlacklist.Contains(Path.GetFileName(full)))
                return false;
            try
            {
                var attributes = File.GetAttributes(full);
                if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.System) != 0)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }
            return true;
        }

        // ---- 名字匹配 ----

        private static readonly Regex VersionToken = new Regex(@"\bv?\d+(\.\d+)+[a-z]?\b|\((x64|x86|64[- ]?bit|32[- ]?bit|remove only|only remove)\)|\b(x64|x86|64[- ]?bit|32[- ]?bit|amd64)\b",
            RegexOptions.IgnoreCase);

        private static readonly Regex CompanySuffix = new Regex(
            @"[,，]?\s*\b(co\.?,?\s*ltd|corporation|corp|inc|incorporated|limited|ltd|llc|gmbh|technology|technologies|software)\b\.?|（[^）]*）|\([^)]*\)|股份有限公司|有限责任公司|有限公司|集团|科技|网络|信息技术|软件",
            RegexOptions.IgnoreCase);

        /// <summary>统一大小写、去掉版本号和位数，用于比较。</summary>
        internal static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            var s = VersionToken.Replace(text, " ");
            s = s.Replace('_', ' ').Replace('-', ' ').ToLowerInvariant();
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        internal static string NormalizeCompany(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            var s = CompanySuffix.Replace(text, " ");
            return Normalize(s);
        }

        internal static string Compact(string normalized) => normalized.Replace(" ", "");

        internal static bool HasCjk(string s) => s.Any(c => c >= 0x4E00 && c <= 0x9FFF);

        /// <summary>
        /// 一个名字和一组软件名的接近程度：0 完全一致，1 差一个字符，2 互相包含（可疑），-1 对不上。
        /// 太短的名字（英文少于 4 个字符）不参与，避免 “app”“data” 这种误中。
        /// </summary>
        internal static int Match(string itemName, IEnumerable<string> names)
        {
            var item = Compact(Normalize(itemName));
            if (!LongEnough(item))
                return -1;
            var best = -1;
            foreach (var raw in names)
            {
                var name = Compact(raw);
                if (!LongEnough(name))
                    continue;
                int score;
                if (item == name)
                    score = 0;
                else if (Math.Min(item.Length, name.Length) >= 5 && Distance(item, name, 2) <= 1)
                    score = 1;
                else if ((item.Contains(name) || name.Contains(item)) && Math.Min(item.Length, name.Length) * 2 >= Math.Max(item.Length, name.Length))
                    score = 2;
                else
                    continue;
                if (best < 0 || score < best)
                    best = score;
                if (best == 0)
                    break;
            }
            return best;
        }

        private static bool LongEnough(string compact) => HasCjk(compact) ? compact.Length >= 2 : compact.Length >= 4;

        /// <summary>编辑距离，超过 limit 就提前返回 limit+1。</summary>
        internal static int Distance(string a, string b, int limit)
        {
            if (Math.Abs(a.Length - b.Length) > limit)
                return limit + 1;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++)
                prev[j] = j;
            for (var i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                var rowMin = cur[0];
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                    rowMin = Math.Min(rowMin, cur[j]);
                }
                if (rowMin > limit)
                    return limit + 1;
                var t = prev;
                prev = cur;
                cur = t;
            }
            return prev[b.Length];
        }
    }
}
